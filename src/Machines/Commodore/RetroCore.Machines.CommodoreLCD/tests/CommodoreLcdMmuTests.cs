//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.CommodoreLCD.Roms;
using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Validation of the custom MMU gate array against the documented banking model: the four
    /// modes (KERN / APPL / RAM / TEST), the five offset registers, the fixed low RAM and KERNAL
    /// windows, and the read-ROM / write-register split at <c>$FA00-$FFFF</c>.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdMmuTests
    {
        // Distinct marker bytes written to the top of each ROM socket so we can prove which
        // physical bank a CPU address resolves to.
        private static CommodoreLcdMmu BuildMmu()
        {
            byte[] u105 = (byte[])CommodoreLcdTestRoms.SpreadsheetU105.Clone();
            byte[] u104 = (byte[])CommodoreLcdTestRoms.WordProcessorU104.Clone();
            byte[] u103 = (byte[])CommodoreLcdTestRoms.ApplicationsU103.Clone();
            byte[] u102 = (byte[])CommodoreLcdTestRoms.KernalU102.Clone();

            // Tag the first byte of each socket → physical $20000/$28000/$30000/$38000.
            u105[0] = 0xA5; // $20000
            u104[0] = 0xA4; // $28000
            u103[0] = 0xA3; // $30000
            u102[0] = 0xA2; // $38000

            byte[] rom = CommodoreLcdMmu.AssembleRom(u105, u104, u103, u102);
            return new CommodoreLcdMmu(rom, 0x20000);
        }

        [Test]
        public void Reset_DefaultsToKernMode()
        {
            CommodoreLcdMmu mmu = BuildMmu();
            Assert.That(mmu.Mode, Is.EqualTo(0), "Power-on mode must be KERN.");
        }

        [Test]
        public void KernMode_MapsKernalRom_AtWindow3And4()
        {
            CommodoreLcdMmu mmu = BuildMmu();

            // KERN: $8000 → physical $38000 (KERNAL/U102 top byte = marker $A2).
            Assert.That(mmu.ReadByte(0x8000), Is.EqualTo(0xA2));
        }

        [Test]
        public void FixedTop_ReadsKernalRomVectors()
        {
            CommodoreLcdMmu mmu = BuildMmu();

            // $FA00-$FFFF always reads the top 1.5 KB of KERNAL (physical $3FA00 + offset),
            // regardless of mode — write a vector into U102 and read it back through the window.
            byte[] u102 = (byte[])CommodoreLcdTestRoms.KernalU102.Clone();
            u102[0x7FFC] = 0x34; // physical $3FFFC → CPU $FFFC (reset vector low)
            u102[0x7FFD] = 0x12; // physical $3FFFD → CPU $FFFD (reset vector high)
            byte[] rom = CommodoreLcdMmu.AssembleRom(
                CommodoreLcdTestRoms.SpreadsheetU105, CommodoreLcdTestRoms.WordProcessorU104,
                CommodoreLcdTestRoms.ApplicationsU103, u102);
            CommodoreLcdMmu m2 = new CommodoreLcdMmu(rom, 0x20000);

            Assert.That(m2.ReadByte(0xFFFC), Is.EqualTo(0x34));
            Assert.That(m2.ReadByte(0xFFFD), Is.EqualTo(0x12));
        }

        [Test]
        public void FixedLowRam_IsAlwaysReadWrite()
        {
            CommodoreLcdMmu mmu = BuildMmu();
            mmu.WriteByte(0x0200, 0x5A);
            Assert.That(mmu.ReadByte(0x0200), Is.EqualTo(0x5A));
        }

        [Test]
        public void RamMode_IdentityMapsLowRam()
        {
            CommodoreLcdMmu mmu = BuildMmu();
            mmu.WriteByte(0xFB00, 0); // select RAM mode

            // $8000 now identity-maps to physical $08000 (RAM), not KERNAL ROM.
            mmu.WriteByte(0x8000, 0x77);
            Assert.That(mmu.ReadByte(0x8000), Is.EqualTo(0x77));
            Assert.That(mmu.Ram[0x8000], Is.EqualTo(0x77));
        }

        [Test]
        public void ApplMode_Offset3_BanksWindow3()
        {
            CommodoreLcdMmu mmu = BuildMmu();

            // Seed RAM at physical $10000 so we can prove window 3 lands there.
            mmu.Ram[0x10000] = 0x99;

            mmu.WriteByte(0xFA80, 0);     // select APPL mode
            // Window 3 default bank = $20; offset3 brings base to ($20 + offset3) * $400.
            // Need base = $10000 → bank $40 → offset3 = $40 - $20 = $20.
            mmu.WriteByte(0xFE00, 0x20);  // offset3 = $20

            Assert.That(mmu.ReadByte(0x8000), Is.EqualTo(0x99));
        }

        [Test]
        public void SaveRecall_RestoresMode()
        {
            CommodoreLcdMmu mmu = BuildMmu();
            mmu.WriteByte(0xFB00, 0);  // RAM mode
            mmu.WriteByte(0xFC00, 0);  // save (saves RAM)
            mmu.WriteByte(0xFA00, 0);  // KERN mode
            Assert.That(mmu.Mode, Is.EqualTo(0));
            mmu.WriteByte(0xFB80, 0);  // recall → back to RAM
            Assert.That(mmu.Mode, Is.EqualTo(2));
        }

        [Test]
        public void TestMode_ReadsBackOffsetRegisters()
        {
            CommodoreLcdMmu mmu = BuildMmu();
            mmu.WriteByte(0xFD00, 0x11); // offset1
            mmu.WriteByte(0xFC80, 0);    // select TEST mode

            // Window 1 ($1000-$3FFF) now reads offset1 from the diagnostic region.
            Assert.That(mmu.ReadByte(0x1000), Is.EqualTo(0x11));
        }

        [Test]
        public void LcdRegisterWrite_FiresEvent()
        {
            CommodoreLcdMmu mmu = BuildMmu();
            int reg = -1;
            byte val = 0;
            mmu.OnLcdRegisterWrite += (r, v) => { reg = r; val = v; };

            mmu.WriteByte(0xFF82, 0x03); // LCD mode register
            Assert.That(reg, Is.EqualTo(2));
            Assert.That(val, Is.EqualTo(0x03));
        }

        /// <summary>
        /// A look at the I/O window asks the chip behind it for its look, and memory shows the same
        /// byte to a look and to a read.
        /// </summary>
        [Test]
        public void ALookAtTheIoWindow_ReadsNoChip()
        {
            CommodoreLcdMmu mmu = BuildMmu();
            CountingChip via0 = new CountingChip();
            CountingChip via1 = new CountingChip();
            CountingChip acia = new CountingChip();
            mmu.AttachIo(via0, via1, acia);
            RetroCore.Abstractions.Chips.IMemoryDevice window = mmu;

            Assert.That(window.PeekByte(0xF800), Is.EqualTo(0x40));
            Assert.That(window.PeekByte(0xF880), Is.EqualTo(0x40));
            Assert.That(window.PeekByte(0xF980), Is.EqualTo(0x40));
            Assert.That(via0.Reads + via1.Reads + acia.Reads, Is.Zero, "a look reads no chip");
            Assert.That(window.PeekByte(0x8000), Is.EqualTo(0xA2), "the KERNAL ROM");
            Assert.That(window.ReadByte(0xF800), Is.EqualTo(0x80));
        }

        /// <summary>
        /// A chip that counts its reads and tells a look from a read by the value.
        /// </summary>
        private sealed class CountingChip : RetroCore.Abstractions.Chips.IMemoryDevice
        {
            public int Reads;

            public string Name => "counting chip";
            public string ChipType => "counting chip";
            public bool IsEnabled { get; set; } = true;
            public uint StartAddress => 0;
            public uint EndAddress => 0xFFFF;
            public uint Size => 0x10000;
            public ushort MemoryType { get; set; }
            public bool IsMappedAddress(uint address) => true;
            public byte ReadByte(uint address) { Reads++; return 0x80; }
            public byte PeekByte(uint address) => 0x40;
            public void WriteByte(uint address, byte value) { }
            public void Reset() { }
        }
    }
}
