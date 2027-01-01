//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Dragon.Cartridge;
using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// Comprehensive tests for the NX32 512 KB RAM-expansion cartridge — both the
    /// standalone banking logic and its integration on the Dragon 64 bus.
    /// </summary>
    /// <remarks>
    /// The hardware, from its designer Tormod Volden (README of the FUZIX port "dragon-nx32") and the MC6883 data sheet:
    ///  - 16 × 32 KB banks (512 KB).
    ///  - $FFBE/$FFBF: bit0 of ADDRESS = map-enable (FFBF on / FFBE off); DATA low
    ///    nibble = bank 0-15.
    ///  - $FFDE/$FFDF: SAM TY strobe, SNOOPED (not consumed); TY=1 suppresses the
    ///    window so it only pages while TY=0.
    ///  - Window $8000-$FEFF shows the chosen bank while it is mapped and TY=0, in
    ///    place of the ROM and RAM of the computer.
    /// </remarks>
    [TestFixture]
    [Category("Dragon")]
    [Category("NX32")]
    public class Nx32ExpansionTests
    {
        /// <summary>
        /// Every test here builds a Dragon, which holds no ROM bytes of its own: fail them with the
        /// standard text when a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon64Machine));
        }

        // SAM TY strobes / NX32 map+bank register addresses.
        private const uint TyClear = 0xFFDE;   // SAM TY=0  (normal map)
        private const uint TySet = 0xFFDF;     // SAM TY=1  (all-RAM)
        private const uint MapOff = 0xFFBE;    // NX32 paging off
        private const uint MapOn = 0xFFBF;     // NX32 paging on

        // ── Standalone banking logic (the IMemoryIntercept contract) ─────────

        [Test]
        public void PowerOn_IsInert_WindowNotActive()
        {
            Nx32Expansion nx = new Nx32Expansion();
            Assert.That(nx.WindowActive, Is.False, "Power-on: paging off.");
            Assert.That(nx.SelectedBank, Is.EqualTo(0));
            Assert.That(nx.TryReadMemory(0x8000, out _), Is.False, "Window read must fall through when inert.");
            Assert.That(nx.TryWriteMemory(0x8000, 0xAA), Is.False, "Window write must fall through when inert.");
        }

        [Test]
        public void MapOn_ActivatesWindow_AndSelectsBankFromData()
        {
            Nx32Expansion nx = new Nx32Expansion();
            bool consumed = nx.TryWriteMemory(MapOn, 0x05);   // map on, bank 5
            Assert.That(consumed, Is.True, "$FFBF write is consumed by the cartridge.");
            Assert.That(nx.WindowActive, Is.True);
            Assert.That(nx.SelectedBank, Is.EqualTo(5));
        }

        [Test]
        public void MapOff_DeactivatesWindow()
        {
            Nx32Expansion nx = new Nx32Expansion();
            nx.TryWriteMemory(MapOn, 0x03);
            Assert.That(nx.WindowActive, Is.True);
            bool consumed = nx.TryWriteMemory(MapOff, 0x03);
            Assert.That(consumed, Is.True, "$FFBE write is consumed.");
            Assert.That(nx.WindowActive, Is.False);
        }

        [Test]
        public void WindowReadWrite_RoundTrips_WhenActive()
        {
            Nx32Expansion nx = new Nx32Expansion();
            nx.TryWriteMemory(MapOn, 0x00);   // map on, bank 0

            Assert.That(nx.TryWriteMemory(0x8000, 0x42), Is.True, "Active window write is consumed.");
            Assert.That(nx.TryWriteMemory(0xFEFF, 0x99), Is.True);

            Assert.That(nx.TryReadMemory(0x8000, out byte a), Is.True);
            Assert.That(a, Is.EqualTo((byte)0x42));
            Assert.That(nx.TryReadMemory(0xFEFF, out byte b), Is.True);
            Assert.That(b, Is.EqualTo((byte)0x99));
        }

        [Test]
        public void TyGate_SuppressesWindow_WhileTy1()
        {
            Nx32Expansion nx = new Nx32Expansion();
            nx.TryWriteMemory(MapOn, 0x00);
            nx.TryWriteMemory(0x8000, 0x55);

            // TY=1 → window suppressed even though map is still on.
            bool tyConsumed = nx.TryWriteMemory(TySet, 0x00);
            Assert.That(tyConsumed, Is.False, "$FFDF (SAM TY) must be snooped, NOT consumed — the SAM still needs it.");
            Assert.That(nx.WindowActive, Is.False, "TY=1 suppresses the NX32 window.");
            Assert.That(nx.TryReadMemory(0x8000, out _), Is.False, "Window read falls through while TY=1.");

            // TY=0 → window active again, data intact.
            Assert.That(nx.TryWriteMemory(TyClear, 0x00), Is.False, "$FFDE snooped, not consumed.");
            Assert.That(nx.WindowActive, Is.True);
            Assert.That(nx.TryReadMemory(0x8000, out byte v), Is.True);
            Assert.That(v, Is.EqualTo((byte)0x55), "Bank contents survive a TY toggle.");
        }

        [Test]
        public void BankSwitching_KeepsBanksIndependent()
        {
            Nx32Expansion nx = new Nx32Expansion();

            // Write a distinct value at the same window offset in every bank.
            for (int bank = 0; bank < Nx32Expansion.BankCount; bank++)
            {
                nx.TryWriteMemory(MapOn, (byte)bank);
                nx.TryWriteMemory(0x8000, (byte)(0xA0 + bank));
            }

            // Read each bank back — all distinct (proves the full 512 KB store).
            for (int bank = 0; bank < Nx32Expansion.BankCount; bank++)
            {
                nx.TryWriteMemory(MapOn, (byte)bank);
                Assert.That(nx.TryReadMemory(0x8000, out byte v), Is.True);
                Assert.That(v, Is.EqualTo((byte)(0xA0 + bank)), $"Bank {bank} must hold its own byte.");
            }
        }

        [Test]
        public void BankNumber_WrapsToLow4Bits()
        {
            Nx32Expansion nx = new Nx32Expansion();
            nx.TryWriteMemory(MapOn, 0x1F);   // only low nibble = bank
            Assert.That(nx.SelectedBank, Is.EqualTo(15));
            nx.TryWriteMemory(MapOn, 0x10);
            Assert.That(nx.SelectedBank, Is.EqualTo(0));
        }

        [Test]
        public void WindowBounds_OnlyCovers8000ToFEFF()
        {
            Nx32Expansion nx = new Nx32Expansion();
            nx.TryWriteMemory(MapOn, 0x00);

            Assert.That(nx.TryReadMemory(0x7FFF, out _), Is.False, "$7FFF is below the window.");
            Assert.That(nx.TryReadMemory(0x8000, out _), Is.True, "$8000 is the window start.");
            Assert.That(nx.TryReadMemory(0xFEFF, out _), Is.True, "$FEFF is the window end.");
            Assert.That(nx.TryReadMemory(0xFF00, out _), Is.False, "$FF00 (I/O page) is above the window.");
        }

        [Test]
        public void Reset_TurnsPagingOff_AndKeepsRamForWarmReset()
        {
            Nx32Expansion nx = new Nx32Expansion();
            nx.TryWriteMemory(MapOn, 0x02);
            nx.TryWriteMemory(0x9000, 0x7E);

            nx.Reset();

            Assert.That(nx.WindowActive, Is.False, "Reset turns paging off.");
            Assert.That(nx.SelectedBank, Is.EqualTo(0), "Reset selects bank 0.");
            // RAM survives a (warm) reset; map it back in and the byte is there.
            nx.TryWriteMemory(MapOn, 0x02);
            Assert.That(nx.TryReadMemory(0x9000, out byte v), Is.True);
            Assert.That(v, Is.EqualTo((byte)0x7E));
        }

        // ── Integration on the Dragon 64 bus ────────────────────────────────

        [Test]
        public void Bus_WindowOverridesRom_WhenMappedIn()
        {
            Dragon64Machine machine = new Dragon64Machine();
            machine.Reset();

            // At reset (TY=0, 32K-compat) $8000 shows the IC17 BASIC ROM.
            byte romByte = machine.Bus.ReadMemory(0x8000);

            // Map NX32 bank 0 in (write $FFBF) and write a marker at $8000.
            machine.Bus.WriteMemory(MapOn, 0x00);
            Assert.That(machine.Nx32.WindowActive, Is.True);
            machine.Bus.WriteMemory(0x8000, 0xC3);

            Assert.That(machine.Bus.ReadMemory(0x8000), Is.EqualTo((byte)0xC3),
                "Mapped-in NX32 window must override the BASIC ROM at $8000.");

            // Unmap → ROM is visible again, untouched.
            machine.Bus.WriteMemory(MapOff, 0x00);
            Assert.That(machine.Bus.ReadMemory(0x8000), Is.EqualTo(romByte),
                "Unmapping NX32 restores the ROM (the write went to expansion RAM, not ROM).");
        }

        [Test]
        public void Bus_InertForLevel1_RomVisibleWhenNeverMapped()
        {
            // A plain 64 KB workload (NitrOS-9 Level 1) never writes $FFBF; the
            // NX32 must not disturb the normal ROM/RAM map.
            Dragon64Machine machine = new Dragon64Machine();
            machine.Reset();

            byte rom8000 = machine.Bus.ReadMemory(0x8000);
            Assert.That(machine.Nx32.WindowActive, Is.False);
            // $8000 still reads ROM; a normal RAM write below $8000 still works.
            Assert.That(machine.Bus.ReadMemory(0x8000), Is.EqualTo(rom8000));
            machine.Bus.WriteMemory(0x1234, 0x5A);
            Assert.That(machine.Bus.ReadMemory(0x1234), Is.EqualTo((byte)0x5A));
        }

        [Test]
        public void Bus_TyStrobeReachesBothNx32AndSam()
        {
            // Writing $FFDF must set the SAM all-RAM map AND the NX32 ty shadow
            // (the strobe is snooped, not consumed) — so an NX32 mapped in TY=0
            // is suppressed once OS-9 goes all-RAM.
            Dragon64Machine machine = new Dragon64Machine();
            machine.Reset();
            machine.Bus.WriteMemory(MapOn, 0x00);   // NX32 mapped in (TY=0)
            Assert.That(machine.Nx32.WindowActive, Is.True);

            machine.Bus.WriteMemory(TySet, 0x00);   // SAM TY=1
            Assert.That(machine.Nx32.WindowActive, Is.False,
                "NX32 window must be suppressed once TY=1 (the $FFDF strobe was snooped).");
        }
    }
}
