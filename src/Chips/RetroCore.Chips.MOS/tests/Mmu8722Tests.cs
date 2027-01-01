//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.MMU.MOS8722;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// Validation of the MOS 8722 MMU against the documented register behaviour
    /// (Commodore 128 PRG / oxyron MMU map): the dual-window configuration
    /// register, load-configuration transfers, the P0H/P1H commit-on-P0L/P1L
    /// latch, the MCR hardware-line merge, the version register, reset defaults,
    /// and the configuration-changed notification.
    /// </summary>
    [TestFixture]
    public class Mmu8722Tests
    {
        // ── Configuration register: one register, two addresses ──

        /// <summary>The configuration register is visible at both $D500 and $FF00.</summary>
        [Test]
        public void ConfigRegister_MirroredAtD500AndFF00()
        {
            MOS8722 mmu = new MOS8722();
            mmu.Reset();

            mmu.Write(0xD500, 0x3F);
            Assert.That(mmu.Read(0xFF00), Is.EqualTo(0x3F), "write $D500 visible at $FF00");

            mmu.Write(0xFF00, 0x7E);
            Assert.That(mmu.Read(0xD500), Is.EqualTo(0x7E), "write $FF00 visible at $D500");
        }

        /// <summary>
        /// Storing to a load-configuration register $FF01-$FF04 copies the matching
        /// preconfiguration register $D501-$D504 into the configuration register;
        /// the stored value is irrelevant.
        /// </summary>
        [Test]
        public void LoadConfig_TransfersPreconfigIntoConfig()
        {
            MOS8722 mmu = new MOS8722();
            mmu.Reset();

            mmu.Write(0xD501, 0x11); // preconfig A
            mmu.Write(0xD502, 0x22); // preconfig B
            mmu.Write(0xD503, 0x33); // preconfig C
            mmu.Write(0xD504, 0x44); // preconfig D

            mmu.Write(0xFF01, 0x00); // store value irrelevant
            Assert.That(mmu.Read(0xD500), Is.EqualTo(0x11), "LCRA loaded preconfig A");

            mmu.Write(0xFF02, 0xFF);
            Assert.That(mmu.Read(0xD500), Is.EqualTo(0x22), "LCRB loaded preconfig B");

            mmu.Write(0xFF03, 0x5A);
            Assert.That(mmu.Read(0xD500), Is.EqualTo(0x33), "LCRC loaded preconfig C");

            mmu.Write(0xFF04, 0xA5);
            Assert.That(mmu.Read(0xD500), Is.EqualTo(0x44), "LCRD loaded preconfig D");
        }

        /// <summary>Reading $FF01-$FF04 returns the preconfiguration register values.</summary>
        [Test]
        public void LoadConfig_ReadReturnsPreconfig()
        {
            MOS8722 mmu = new MOS8722();
            mmu.Reset();
            mmu.Write(0xD501, 0x12);
            Assert.That(mmu.Read(0xFF01), Is.EqualTo(0x12));
        }

        // ── Page pointers: P0H/P1H commit-on-P0L/P1L latch ──

        /// <summary>
        /// Writing P0H ($D508) only latches; the value commits when P0L ($D507) is
        /// written. (Reference gotcha: store the block pointer before the page
        /// pointer.)
        /// </summary>
        [Test]
        public void PagePointer_P0H_CommitsOnP0LWrite()
        {
            MOS8722 mmu = new MOS8722();
            mmu.Reset();

            mmu.Write(0xD508, 0x05);  // latch P0H, not committed yet
            Assert.That(mmu.Page0BlockPointer(), Is.EqualTo(0x00), "P0H not yet committed");

            mmu.Write(0xD507, 0x13);  // commit P0H, store P0L
            Assert.That(mmu.Page0BlockPointer(), Is.EqualTo(0x05), "P0H committed on P0L write");
            Assert.That(mmu.Page0PagePointer(), Is.EqualTo(0x13));
        }

        /// <summary>The P1H latch commits when P1L ($D509) is written.</summary>
        [Test]
        public void PagePointer_P1H_CommitsOnP1LWrite()
        {
            MOS8722 mmu = new MOS8722();
            mmu.Reset();

            mmu.Write(0xD50A, 0x01);  // latch P1H (block 1)
            Assert.That(mmu.Page1BlockPointer(), Is.EqualTo(0x00), "P1H not yet committed");

            mmu.Write(0xD509, 0x15);  // commit P1H, store P1L
            Assert.That(mmu.Page1BlockPointer(), Is.EqualTo(0x01));
            Assert.That(mmu.Page1PagePointer(), Is.EqualTo(0x15));
        }

        /// <summary>The block-pointer registers ($D508/$D50A) read with bits 4-7 set high.</summary>
        [Test]
        public void BlockPointers_Bits4To7ReadHigh()
        {
            MOS8722 mmu = new MOS8722();
            mmu.Reset();
            // Commit a known low nibble into P0H.
            mmu.Write(0xD508, 0x01);
            mmu.Write(0xD507, 0x00);
            Assert.That(mmu.Read(0xD508), Is.EqualTo(0xF1), "P0H reads (value | $F0)");
            Assert.That(mmu.Read(0xD50A), Is.EqualTo(0xF0), "P1H reads (0 | $F0)");
        }

        // ── Mode configuration register: live hardware-line merge ──

        /// <summary>
        /// MCR ($D505) reads GAME/EXROM high only when the register bit is set AND
        /// no cartridge pulls the line low.
        /// </summary>
        [Test]
        public void Mcr_GameExromLineMerge()
        {
            MOS8722 mmu = new MOS8722();
            mmu.Reset();

            // Enable GAME + EXROM as inputs (bits 4,5 = 1), no cartridge.
            mmu.Write(0xD505, 0x30);
            byte mcr = mmu.Read(0xD505);
            Assert.That(mcr & 0x10, Is.EqualTo(0x10), "GAME high when no cartridge");
            Assert.That(mcr & 0x20, Is.EqualTo(0x20), "EXROM high when no cartridge");

            // A cartridge pulls GAME low.
            mmu.SetGameLine(true);
            mcr = mmu.Read(0xD505);
            Assert.That(mcr & 0x10, Is.EqualTo(0x00), "GAME pulled low by cartridge");
            Assert.That(mcr & 0x20, Is.EqualTo(0x20), "EXROM still high");
        }

        /// <summary>MCR bit 7 reflects the 40/80 DISPLAY key (1 = 40-column / released).</summary>
        [Test]
        public void Mcr_4080KeyBit()
        {
            MOS8722 mmu = new MOS8722();
            mmu.Reset();

            mmu.SetColumn4080Key(true); // released → 40-column
            Assert.That(mmu.Read(0xD505) & 0x80, Is.EqualTo(0x80));

            mmu.SetColumn4080Key(false); // pressed → 80-column
            Assert.That(mmu.Read(0xD505) & 0x80, Is.EqualTo(0x00));
        }

        /// <summary><see cref="MOS8722.ModeConfigurationRegister"/> returns the raw stored value (no line merge).</summary>
        [Test]
        public void Mcr_AccessorReturnsStoredValue()
        {
            MOS8722 mmu = new MOS8722();
            mmu.Reset();
            mmu.Write(0xD505, 0x0B);
            Assert.That(mmu.ModeConfigurationRegister(), Is.EqualTo(0x0B));
        }

        // ── Version register ──

        /// <summary>The version register encodes the RAM-block count in bits 4-7.</summary>
        [Test]
        public void VersionRegister_EncodesBankCount()
        {
            MOS8722 mmu = new MOS8722();
            mmu.Reset();
            Assert.That(mmu.Read(0xD50B), Is.EqualTo(0x20), "2 banks → $20");

            mmu.SetMemBanks(4);
            Assert.That(mmu.Read(0xD50B), Is.EqualTo(0x40), "4 banks → $40");
            Assert.That(mmu.VersionRegister(), Is.EqualTo(0x40));
        }

        /// <summary>On a 2-bank machine the configuration accessor masks the meaningless block-high bit 7.</summary>
        [Test]
        public void ConfigAccessor_MasksBit7OnTwoBankMachine()
        {
            MOS8722 mmu = new MOS8722();
            mmu.Reset();
            mmu.Write(0xD500, 0xFF);
            Assert.That(mmu.ConfigurationRegister(), Is.EqualTo(0x7F), "bit 7 ignored with 2 banks");

            mmu.SetMemBanks(4);
            Assert.That(mmu.ConfigurationRegister(), Is.EqualTo(0xFF), "bit 7 honoured with 4 banks");
        }

        // ── Unused regions ──

        /// <summary>Unused MMU locations read $FF.</summary>
        [Test]
        public void UnusedLocations_ReadFF()
        {
            MOS8722 mmu = new MOS8722();
            mmu.Reset();
            Assert.That(mmu.Read(0xD50C), Is.EqualTo(0xFF), "$D50C unused");
            Assert.That(mmu.Read(0xD5FF), Is.EqualTo(0xFF), "$D5FF unused");
            Assert.That(mmu.Read(0xFF05), Is.EqualTo(0xFF), "$FF05 unused");
        }

        // ── Reset ──

        /// <summary>Reset clears the registers and defaults the page-1 pointer to page 1.</summary>
        [Test]
        public void Reset_DefaultsPage1PointerToOne()
        {
            MOS8722 mmu = new MOS8722();
            mmu.Write(0xD500, 0x55);
            mmu.Write(0xD509, 0x77);

            mmu.Reset();

            Assert.That(mmu.ConfigurationRegister(), Is.EqualTo(0x00), "config cleared");
            Assert.That(mmu.Page1PagePointer(), Is.EqualTo(0x01), "page-1 pointer defaults to 1");
            Assert.That(mmu.GetGameLine(), Is.False);
            Assert.That(mmu.GetExromLine(), Is.False);
        }

        // ── Notification ──

        /// <summary>A configuration-affecting write fires <see cref="MOS8722.OnConfigurationChanged"/>.</summary>
        [Test]
        public void ConfigWrite_FiresChangeEvent()
        {
            MOS8722 mmu = new MOS8722();
            mmu.Reset();

            int fired = 0;
            mmu.OnConfigurationChanged += () => fired++;

            mmu.Write(0xD500, 0x0E);
            mmu.Write(0xFF01, 0x00);
            Assert.That(fired, Is.EqualTo(2), "both config writes notify");
        }

        // ── IBankController region decode (ROM-or-RAM) ──

        /// <summary>
        /// The MMU decodes the configuration register into ROM (bank 0) vs RAM
        /// (bank 1) for the three ROM-or-RAM regions: BASIC-LO (bit 1), BASIC-HI
        /// (bits 2-3), KERNAL (bits 4-5). $00 selects all three ROMs.
        /// </summary>
        [Test]
        public void BankController_DecodesRomOrRam_PerConfigBits()
        {
            MOS8722 mmu = new MOS8722();
            mmu.Reset();

            // CR = $00 → all ROMs banked in (bank 0).
            mmu.Write(0xD500, 0x00);
            Assert.That(mmu.GetActiveBankForRegion(MOS8722.RegionBasicLo), Is.EqualTo(0), "BASIC-LO ROM when bit1=0");
            Assert.That(mmu.GetActiveBankForRegion(MOS8722.RegionBasicHi), Is.EqualTo(0), "BASIC-HI ROM when bits2-3=00");
            Assert.That(mmu.GetActiveBankForRegion(MOS8722.RegionKernal), Is.EqualTo(0), "KERNAL ROM when bits4-5=00");

            // bit 1 set → BASIC-LO becomes RAM, others unaffected.
            mmu.Write(0xD500, 0x02);
            Assert.That(mmu.GetActiveBankForRegion(MOS8722.RegionBasicLo), Is.EqualTo(1), "BASIC-LO RAM when bit1=1");
            Assert.That(mmu.GetActiveBankForRegion(MOS8722.RegionBasicHi), Is.EqualTo(0));
            Assert.That(mmu.GetActiveBankForRegion(MOS8722.RegionKernal), Is.EqualTo(0));

            // bits 2-3 non-zero → BASIC-HI RAM.
            mmu.Write(0xD500, 0x04);
            Assert.That(mmu.GetActiveBankForRegion(MOS8722.RegionBasicHi), Is.EqualTo(1), "BASIC-HI RAM when bits2-3!=00");

            // bits 4-5 non-zero → KERNAL RAM.
            mmu.Write(0xD500, 0x10);
            Assert.That(mmu.GetActiveBankForRegion(MOS8722.RegionKernal), Is.EqualTo(1), "KERNAL RAM when bits4-5!=00");
        }

        /// <summary>The debugger override <see cref="MOS8722.SetActiveBankForRegion"/> flips the matching config bits.</summary>
        [Test]
        public void BankController_SetActiveBank_FlipsConfigBits()
        {
            MOS8722 mmu = new MOS8722();
            mmu.Reset();
            mmu.Write(0xD500, 0x00); // all ROM

            mmu.SetActiveBankForRegion(MOS8722.RegionBasicLo, 1); // force RAM
            Assert.That(mmu.GetActiveBankForRegion(MOS8722.RegionBasicLo), Is.EqualTo(1));

            mmu.SetActiveBankForRegion(MOS8722.RegionBasicLo, 0); // force ROM
            Assert.That(mmu.GetActiveBankForRegion(MOS8722.RegionBasicLo), Is.EqualTo(0));
        }

        // ── IIoVisibilityController ($D000-$DFFF gate) ──

        /// <summary>The $D000-$DFFF I/O window is visible when configuration bit 0 is clear.</summary>
        [Test]
        public void IoVisibility_DrivenByConfigBit0()
        {
            MOS8722 mmu = new MOS8722();
            mmu.Reset();

            mmu.Write(0xD500, 0x00);
            Assert.That(mmu.IsIoVisible(MOS8722.RegionIo), Is.True, "I/O visible when bit0=0");

            mmu.Write(0xD500, 0x01);
            Assert.That(mmu.IsIoVisible(MOS8722.RegionIo), Is.False, "I/O hidden when bit0=1");
        }

        // ── IPageTranslator (zero-page / stack relocation) ──

        /// <summary>
        /// The identity pointers (page 0 → P0L=0, page 1 → P1L=1, bank 0) request
        /// no relocation — the access reads its original address.
        /// </summary>
        [Test]
        public void PageTranslator_IdentityPointers_NoRelocation()
        {
            MOS8722 mmu = new MOS8722();
            mmu.Reset();   // P0L=0, P1L=1

            Assert.That(mmu.TryTranslatePage(MOS8722.RegionPage0, 0x0042, out _), Is.False, "zero page identity → no relocation");
            Assert.That(mmu.TryTranslatePage(MOS8722.RegionPage1, 0x0142, out _), Is.False, "stack identity → no relocation");
        }

        /// <summary>
        /// Relocating page 0 via P0L ($D507) redirects a $00xx access to the chosen
        /// physical RAM page (page = pointer&lt;&lt;8; C128 Programmer's Reference Guide, page 470).
        /// </summary>
        [Test]
        public void PageTranslator_RelocatesPage0_ToPhysicalPage()
        {
            MOS8722 mmu = new MOS8722();
            mmu.Reset();

            // Relocate zero page to physical page $10 (block 0).
            mmu.Write(0xD508, 0x00);   // P0H (block) latch
            mmu.Write(0xD507, 0x10);   // P0L commits → page 0 maps to $1000

            bool hit = mmu.TryTranslatePage(MOS8722.RegionPage0, 0x0042, out uint physical);
            Assert.That(hit, Is.True, "non-identity P0L relocates");
            Assert.That(physical, Is.EqualTo(0x1042u), "$0042 → physical $1042");

            // The on-chip port at $00/$01 is never relocated.
            Assert.That(mmu.TryTranslatePage(MOS8722.RegionPage0, 0x0000, out _), Is.False, "$00 bypasses relocation");
            Assert.That(mmu.TryTranslatePage(MOS8722.RegionPage1, 0x0001, out _), Is.False, "$01 bypasses relocation");
        }

        /// <summary>Relocating page 1 via P1L ($D509) redirects a $01xx access.</summary>
        [Test]
        public void PageTranslator_RelocatesPage1_ToPhysicalPage()
        {
            MOS8722 mmu = new MOS8722();
            mmu.Reset();

            mmu.Write(0xD50A, 0x00);   // P1H (block) latch
            mmu.Write(0xD509, 0x20);   // P1L commits → page 1 maps to $2000

            bool hit = mmu.TryTranslatePage(MOS8722.RegionPage1, 0x01A0, out uint physical);
            Assert.That(hit, Is.True);
            Assert.That(physical, Is.EqualTo(0x20A0u), "$01A0 → physical $20A0");
        }

        // ── Video / DMA RAM block ($D506 bits 6-7) ──

        /// <summary>
        /// The block the VIC and DMA devices see follows $D506 bits 6-7 and is not the
        /// processor's block from $FF00 bits 6-7 ("Mapping the Commodore 128" p.418-419).
        /// </summary>
        [Test]
        public void VideoRamBlock_FollowsRamConfigBits6And7_NotTheProcessorBlock()
        {
            MOS8722 mmu = new MOS8722();
            mmu.Reset();
            Assert.That(mmu.VideoRamBlock(), Is.EqualTo(0), "after reset the VIC sees block 0");

            // Processor to block 1: the VIC must stay in block 0.
            mmu.Write(0xFF00, 0x7F);
            Assert.That(mmu.ActiveRamBank(), Is.EqualTo(1));
            Assert.That(mmu.VideoRamBlock(), Is.EqualTo(0), "the processor's block does not move the VIC");

            // The value GEOS 128 writes (start128.s: LoadB mmu+6, %01000000): VIC to block 1.
            mmu.Write(0xD506, 0x40);
            Assert.That(mmu.VideoRamBlock(), Is.EqualTo(1));
            Assert.That(mmu.MapVideoRamAddress(0xD000), Is.EqualTo(0x1D000u));

            // Processor back to block 0: the VIC stays in block 1.
            mmu.Write(0xFF00, 0x3F);
            Assert.That(mmu.ActiveRamBank(), Is.EqualTo(0));
            Assert.That(mmu.VideoRamBlock(), Is.EqualTo(1));
        }

        /// <summary>
        /// With two blocks fitted (128 KB) bit 7 of $D506 chooses nothing; with four it does.
        /// (Programmer's Reference Guide p.469: "At the present time, bit 7 is ignored.")
        /// </summary>
        [Test]
        public void VideoRamBlock_IsMaskedToTheInstalledBlocks()
        {
            MOS8722 mmu = new MOS8722();
            mmu.Reset();

            mmu.Write(0xD506, 0x80);
            Assert.That(mmu.VideoRamBlock(), Is.EqualTo(0), "two blocks: bit 7 is ignored");
            mmu.Write(0xD506, 0xC0);
            Assert.That(mmu.VideoRamBlock(), Is.EqualTo(1), "two blocks: only bit 6 counts");

            mmu.SetMemBanks(4);
            Assert.That(mmu.VideoRamBlock(), Is.EqualTo(3), "four blocks: bits 6-7 both count");
            Assert.That(mmu.MapVideoRamAddress(0x1234), Is.EqualTo(0x31234u));
        }

        /// <summary>
        /// The common RAM areas (bits 0-3 of $D506) are for the processor only: the VIC sees its
        /// whole block ("Mapping the Commodore 128" p.415).
        /// </summary>
        [Test]
        public void VideoRamAddress_IgnoresCommonRam()
        {
            MOS8722 mmu = new MOS8722();
            mmu.Reset();

            // VIC block 1, processor block 1, 16 KB common RAM at the bottom and at the top.
            mmu.Write(0xD506, 0x4F);
            mmu.Write(0xFF00, 0x7F);

            Assert.That(mmu.MapRamAddress(0x0400), Is.EqualTo(0x0400u), "the processor sees common RAM (block 0)");
            Assert.That(mmu.MapVideoRamAddress(0x0400), Is.EqualTo(0x10400u), "the VIC sees block 1");
            Assert.That(mmu.MapRamAddress(0xF000), Is.EqualTo(0xF000u));
            Assert.That(mmu.MapVideoRamAddress(0xF000), Is.EqualTo(0x1F000u));
        }
    }
}
