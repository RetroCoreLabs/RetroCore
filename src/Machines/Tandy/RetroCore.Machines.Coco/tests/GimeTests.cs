//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Coco.Chips;
using NUnit.Framework;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// Phase 3 unit tests for the GIME (TCC1014) core — banking MMU, register
    /// file, programmable timer and interrupt controller. No bus / machine is
    /// involved; the chip core is exercised directly.
    /// </summary>
    [TestFixture]
    [Category("Coco")]
    [Category("Gime")]
    public class GimeTests
    {
        private const int Ram512K = 512 * 1024;
        private const int Block = 0x2000; // 8 KB page

        // ── MMU bank decode ──────────────────────────────────────────────────

        [Test]
        public void StandardMap_MmuOff_MapsTopOfRam()
        {
            // 512 KB → 64 blocks; the standard (MMU-off) map is the top 64 KB =
            // blocks 56-63.
            Gime g = new Gime(Ram512K);
            Assert.That(g.MmuEnabled, Is.False);

            Assert.That(g.MapCpuToPhysical(0x0000), Is.EqualTo(56 * Block));
            Assert.That(g.MapCpuToPhysical(0xE001), Is.EqualTo(63 * Block + 1));
        }

        [Test]
        public void MmuMode_UsesBankRegister()
        {
            Gime g = new Gime(Ram512K);
            g.WriteRegister(0xFFA0, 5);                 // task0 slot0 → block 5
            g.WriteRegister(0xFF90, 0x40);             // INIT0 MMU enable

            Assert.That(g.MmuEnabled, Is.True);
            Assert.That(g.MapCpuToPhysical(0x0000), Is.EqualTo(5 * Block));
            Assert.That(g.MapCpuToPhysical(0x0001), Is.EqualTo(5 * Block + 1));
        }

        [Test]
        public void MmuMode_TaskRegister_SelectsBankSet()
        {
            Gime g = new Gime(Ram512K);
            g.WriteRegister(0xFFA0, 10);               // task0 slot0 → block 10
            g.WriteRegister(0xFFA8, 20);               // task1 slot0 → block 20
            g.WriteRegister(0xFF90, 0x40);             // MMU enable, TR=0

            Assert.That(g.MapCpuToPhysical(0x0000), Is.EqualTo(10 * Block));

            g.WriteRegister(0xFF91, 0x01);            // INIT1 TR=1 → task 1
            Assert.That(g.ActiveTask, Is.EqualTo(1));
            Assert.That(g.MapCpuToPhysical(0x0000), Is.EqualTo(20 * Block));
        }

        [Test]
        public void MmuMode_PageBoundary_CrossesBanks()
        {
            Gime g = new Gime(Ram512K);
            g.WriteRegister(0xFFA0, 2);               // slot0 ($0000-$1FFF) → block 2
            g.WriteRegister(0xFFA1, 9);               // slot1 ($2000-$3FFF) → block 9
            g.WriteRegister(0xFF90, 0x40);            // MMU enable

            Assert.That(g.MapCpuToPhysical(0x1FFF), Is.EqualTo(2 * Block + 0x1FFF), "last byte of slot 0");
            Assert.That(g.MapCpuToPhysical(0x2000), Is.EqualTo(9 * Block), "first byte of slot 1");
        }

        // ── ROM gating ───────────────────────────────────────────────────────

        [Test]
        public void RomGating_ReadsRom_WhenEnabled()
        {
            Gime g = new Gime(Ram512K);
            byte[] rom = new byte[0x8000];
            rom[0x0000] = 0xAA;   // → $8000
            rom[0x2000] = 0xBB;   // → $A000
            g.Rom = rom;

            // INIT0 MC1:MC0 default 00 → ROM enabled.
            Assert.That(g.RomEnabled, Is.True);
            Assert.That(g.ReadCpu(0x8000), Is.EqualTo((byte)0xAA));
            Assert.That(g.ReadCpu(0xA000), Is.EqualTo((byte)0xBB));
        }

        [Test]
        public void RomGating_AllRam_WhenSamTySet()
        {
            // All-RAM (the NitrOS-9 configuration) is selected by the SAM TY bit
            // ($FFDF), NOT by INIT0 MC1:MC0 = 11. In all-RAM mode the top pages are
            // writable RAM (no ROM overlay), so a write to $8000 lands and reads back.
            Gime g = new Gime(Ram512K);
            g.Rom = new byte[0x8000];

            g.SamTyRam = true;                        // TY=1 → all-RAM map first
            Assert.That(g.RomEnabled, Is.False);
            g.WriteCpu(0x8000, 0x42);                 // writable RAM in all-RAM mode
            Assert.That(g.ReadCpu(0x8000), Is.EqualTo((byte)0x42));
        }

        [Test]
        public void Write_UnderRomWindow_IsDiscarded_InRomMode()
        {
            Gime g = new Gime(Ram512K);
            byte[] rom = new byte[0x8000];
            rom[0] = 0xAA;
            g.Rom = rom;

            // ROM mode (TY=0): $8000 maps to a ROM-overlaid top page. The read sees
            // ROM, and a write is DISCARDED — the read-only ROM page protects the RAM
            // physically underneath it (the OS keeps system data there in all-RAM mode).
            g.WriteCpu(0x8000, 0x55);
            Assert.That(g.ReadCpu(0x8000), Is.EqualTo((byte)0xAA), "read sees ROM while enabled");

            g.SamTyRam = true;                        // TY=1 → all-RAM
            Assert.That(g.ReadCpu(0x8000), Is.EqualTo((byte)0x00), "the ROM-mode write was discarded");

            // Now in all-RAM mode the same page is writable RAM.
            g.WriteCpu(0x8000, 0x66);
            Assert.That(g.ReadCpu(0x8000), Is.EqualTo((byte)0x66), "all-RAM write lands");
        }

        // ── Cartridge gating (rom_mode) ──────────────────────────────────────

        [Test]
        public void RomMode0_CartridgeVisibleAtC000_InternalAt8000()
        {
            // rom_mode 0/1 = 16 KB internal ($8000-$BFFF) + 16 KB cartridge
            // ($C000-$FFFF). The XOR-2 page swap pins $C000 to cart offset 0.
            Gime g = new Gime(Ram512K);
            byte[] rom = new byte[0x8000];
            rom[0x0000] = 0x11; // → $8000 (internal)
            g.Rom = rom;

            byte[] cart = new byte[0x2000];
            cart[0x0000] = 0xC0; // → $C000 (cart, XOR-2 page 0)
            g.CartRom = cart;

            // INIT0 = 0 at reset → rom_mode 0, TY clear.
            Assert.That(g.ReadCpu(0x8000), Is.EqualTo((byte)0x11), "$8000 reads internal ROM");
            Assert.That(g.ReadCpu(0xC000), Is.EqualTo((byte)0xC0), "$C000 reads the cartridge");
        }

        [Test]
        public void RomMode3_ReadsCartridge_AcrossWholeWindow()
        {
            // rom_mode 3 = 32 KB all-cartridge: even $8000 reads from the cart.
            Gime g = new Gime(Ram512K);
            g.Rom = new byte[0x8000];

            byte[] cart = new byte[0x8000];
            cart[0x4000] = 0x84; // $8000 → XOR-2 page (0^2)=2 → cart[0x4000]
            g.CartRom = cart;

            g.WriteRegister(0xFF90, 0x03);            // INIT0 rom_mode = 3
            Assert.That(g.ReadCpu(0x8000), Is.EqualTo((byte)0x84));
        }

        [Test]
        public void NoCartLoaded_CartBranchFallsBackToInternalRom()
        {
            // Deliberate deviation from MAME: with the cart branch selected but no
            // cart image, $C000-$FFFF answers from internal ROM so a diskless
            // Super ECB still boots (MAME shows open bus).
            Gime g = new Gime(Ram512K);
            byte[] rom = new byte[0x8000];
            rom[0x4000] = 0xEE; // → $C000 (internal page 2)
            g.Rom = rom;
            // No CartRom set; rom_mode 0 selects cart at $C000.

            Assert.That(g.ReadCpu(0xC000), Is.EqualTo((byte)0xEE));
        }

        [Test]
        public void Mc3_ConstantRamAtFe00_RegardlessOfRom()
        {
            // INIT0 MC3 forces $FE00-$FEFF to constant RAM even with ROM mapped. The
            // constant-RAM vector page is always writable (it bypasses the ROM-overlay
            // write protection), so with MC3 set a write to $FE00 lands and reads back.
            Gime g = new Gime(Ram512K);
            byte[] rom = new byte[0x8000];
            rom[0x7E00] = 0xF0; // the ROM byte at $FE00 when MC3 is clear
            g.Rom = rom;

            // Without MC3, $FE00 reads ROM (a ROM-overlaid top page in ROM mode):
            Assert.That(g.ReadCpu(0xFE00), Is.EqualTo((byte)0xF0));

            g.WriteRegister(0xFF90, 0x08);            // INIT0 MC3 set
            g.WriteCpu(0xFE00, 0x5A);                 // constant RAM — always writable
            Assert.That(g.ReadCpu(0xFE00), Is.EqualTo((byte)0x5A), "MC3 → $FE00 is constant RAM");
        }

        // ── Timer + interrupts ───────────────────────────────────────────────

        [Test]
        public void Timer_Underflow_RaisesIrq_WhenEnabled()
        {
            Gime g = new Gime(Ram512K);
            bool irqLine = false;
            g.OnIrq += a => irqLine = a;

            g.WriteRegister(0xFF92, (byte)GimeInterruptSource.Timer); // IRQ enable: timer
            g.WriteRegister(0xFF90, 0x20);                            // INIT0 IEN (master IRQ)
            g.WriteRegister(0xFF95, 0x03);                            // 3
            g.WriteRegister(0xFF94, 0x00);                            // the write to $FF94 starts it (Lomont, page 62)

            g.TimerTick(2);
            Assert.That(g.IrqAsserted, Is.False, "no underflow yet");
            g.TimerTick(1);                                          // 3rd tick → underflow
            Assert.That(g.IrqAsserted, Is.True);
            Assert.That(irqLine, Is.True, "OnIrq should have fired");
        }

        // C. Lomont, Color Computer 1/2/3 Hardware Programming, version 0.82, page 62: "The timer resets
        // and restarts counting down as soon as a number is written to $FF94. Writing to $FF95 does not
        // restart the timer, but the value does save."
        [Test]
        public void Timer_AWriteToFF95_IsKeptButDoesNotStartTheCountAgain()
        {
            Gime g = new Gime(512 * 1024);
            g.WriteRegister(0xFF90, 0x20);                            // interrupts to the processor
            g.WriteRegister(0xFF92, (byte)GimeInterruptSource.Timer);
            g.WriteRegister(0xFF95, 0x05);
            g.WriteRegister(0xFF94, 0x00);                            // start: 5 to go
            g.TimerTick(3);                                           // 2 to go

            g.WriteRegister(0xFF95, 0x09);                            // the new value waits for the next start
            Assert.That(g.ReadRegister(0xFF95), Is.EqualTo((byte)0x09), "the value is kept");
            g.TimerTick(1);
            Assert.That(g.IrqAsserted, Is.False, "1 to go");
            g.TimerTick(1);
            Assert.That(g.IrqAsserted, Is.True, "the count that was running ends after its own 5");

            g.ReadRegister(0xFF92);                                   // acknowledged
            g.TimerTick(8);
            Assert.That(g.IrqAsserted, Is.False, "the next round has the new 9");
            g.TimerTick(1);
            Assert.That(g.IrqAsserted, Is.True);
        }

        [Test]
        public void Timer_AWriteToFF94_StartsTheCountAgain()
        {
            Gime g = new Gime(512 * 1024);
            g.WriteRegister(0xFF90, 0x20);
            g.WriteRegister(0xFF92, (byte)GimeInterruptSource.Timer);
            g.WriteRegister(0xFF95, 0x05);
            g.WriteRegister(0xFF94, 0x00);
            g.TimerTick(3);

            g.WriteRegister(0xFF94, 0x00);                            // again from 5
            g.TimerTick(4);
            Assert.That(g.IrqAsserted, Is.False);
            g.TimerTick(1);
            Assert.That(g.IrqAsserted, Is.True);
        }

        [Test]
        public void Timer_Underflow_DoesNotAssert_WithoutMasterEnable()
        {
            Gime g = new Gime(Ram512K);
            g.WriteRegister(0xFF92, (byte)GimeInterruptSource.Timer); // source enabled
            // INIT0 IEN left clear → no master enable.
            g.WriteRegister(0xFF95, 0x02);
            g.WriteRegister(0xFF94, 0x00);                            // the write to $FF94 starts it
            g.TimerTick(2);

            Assert.That(g.IrqAsserted, Is.False);
        }

        [Test]
        public void Irq_Read92_AcknowledgesAndClearsLine()
        {
            Gime g = new Gime(Ram512K);
            g.WriteRegister(0xFF92, (byte)GimeInterruptSource.Timer);
            g.WriteRegister(0xFF90, 0x20);
            g.WriteRegister(0xFF95, 0x01);
            g.WriteRegister(0xFF94, 0x00);                            // the write to $FF94 starts it
            g.TimerTick(1);                                          // underflow → IRQ
            Assert.That(g.IrqAsserted, Is.True);

            byte pending = g.ReadRegister(0xFF92);                  // read-to-acknowledge
            Assert.That(pending & (byte)GimeInterruptSource.Timer, Is.Not.Zero);
            Assert.That(g.IrqAsserted, Is.False, "ack must drop the IRQ line");
        }

        [Test]
        public void Firq_Path_IsIndependentOfIrq()
        {
            Gime g = new Gime(Ram512K);
            bool firqLine = false;
            g.OnFirq += a => firqLine = a;

            g.WriteRegister(0xFF93, (byte)GimeInterruptSource.Timer); // FIRQ enable: timer
            g.WriteRegister(0xFF90, 0x10);                           // INIT0 FEN (master FIRQ)
            g.WriteRegister(0xFF95, 0x01);
            g.WriteRegister(0xFF94, 0x00);                            // the write to $FF94 starts it
            g.TimerTick(1);

            Assert.That(g.FirqAsserted, Is.True);
            Assert.That(firqLine, Is.True);
            Assert.That(g.IrqAsserted, Is.False, "IRQ master not enabled");

            byte pending = g.ReadRegister(0xFF93);
            Assert.That(pending & (byte)GimeInterruptSource.Timer, Is.Not.Zero);
            Assert.That(g.FirqAsserted, Is.False);
        }

        [Test]
        public void RaiseInterrupt_Keyboard_DrivesIrq()
        {
            Gime g = new Gime(Ram512K);
            g.WriteRegister(0xFF92, (byte)GimeInterruptSource.Keyboard);
            g.WriteRegister(0xFF90, 0x20);

            Assert.That(g.IrqAsserted, Is.False);
            g.RaiseInterrupt(GimeInterruptSource.Keyboard);
            Assert.That(g.IrqAsserted, Is.True);
        }

        [Test]
        public void DisabledSource_DoesNotAssert()
        {
            Gime g = new Gime(Ram512K);
            g.WriteRegister(0xFF92, (byte)GimeInterruptSource.Keyboard); // only keyboard enabled
            g.WriteRegister(0xFF90, 0x20);

            g.RaiseInterrupt(GimeInterruptSource.Cartridge);             // a different source
            Assert.That(g.IrqAsserted, Is.False);
        }

        // ── Register readback ────────────────────────────────────────────────

        [Test]
        public void BankAndPalette_ReadBackWhatWasWritten()
        {
            Gime g = new Gime(Ram512K);
            g.WriteRegister(0xFFA3, 0x2A);
            g.WriteRegister(0xFFB0, 0xFF);  // palette is 6-bit

            Assert.That(g.ReadRegister(0xFFA3), Is.EqualTo((byte)0x2A));
            Assert.That(g.ReadRegister(0xFFB0), Is.EqualTo((byte)0x3F));
        }

        [Test]
        public void Timer_ReadBack_Is12Bit()
        {
            Gime g = new Gime(Ram512K);
            g.WriteRegister(0xFF94, 0x0A); // MSB nibble
            g.WriteRegister(0xFF95, 0xBC); // LSB

            Assert.That(g.ReadRegister(0xFF94), Is.EqualTo((byte)0x0A));
            Assert.That(g.ReadRegister(0xFF95), Is.EqualTo((byte)0xBC));
        }
    }
}
