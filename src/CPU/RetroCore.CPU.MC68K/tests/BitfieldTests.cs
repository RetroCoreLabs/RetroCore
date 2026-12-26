// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Tests for 68020 bitfield instructions: BFTST, BFCHG, BFCLR, BFSET,
    /// BFEXTU, BFEXTS, BFFFO, BFINS.
    ///
    /// Extension word format:
    ///   Bits 15:12 = Dn (destination register for BFEXTU/BFEXTS/BFFFO, source for BFINS)
    ///   Bit 11     = Do: 0=immediate offset, 1=register offset
    ///   Bits 10:6  = offset (5-bit immediate, or register number in bits 8:6)
    ///   Bit 5      = Dw: 0=immediate width, 1=register width
    ///   Bits 4:0   = width (5-bit immediate; 0 means 32)
    ///
    /// Opcode encodings (register form uses EA = Dn, mode 000):
    ///   BFTST  = 0xE8C0 | reg    BFCHG  = 0xEAC0 | reg
    ///   BFCLR  = 0xECC0 | reg    BFSET  = 0xEEC0 | reg
    ///   BFEXTU = 0xE9C0 | reg    BFEXTS = 0xEBC0 | reg
    ///   BFFFO  = 0xEDC0 | reg    BFINS  = 0xEFC0 | reg
    /// </summary>
    [TestFixture]
    [Timeout(5000)]
    public class BitfieldTests
    {
        private MockSystemBus _bus = null!;
        private MC68KCpu _cpu = null!;

        [SetUp]
        public void SetUp()
        {
            _bus = new MockSystemBus();
            _bus.WriteLong(0x000000, 0x00010000); // Initial SSP
            _bus.WriteLong(0x000004, 0x00001000); // Initial PC
            _bus.WriteLong(0x000010, 0x00002000); // Illegal instruction vector

            _cpu = new MC68KCpu(_bus, CpuLevel.M68020);
            _cpu.Reset();
        }

        private int Execute(ushort opcode, ushort ext)
        {
            uint pc = _cpu.State.PC;
            _bus.WriteWord(pc, opcode);
            _bus.WriteWord(pc + 2, ext);
            return _cpu.ExecuteOneSafe();
        }

        /// <summary>
        /// Build bitfield extension word.
        /// offset: 0-31 immediate offset (or register number if doReg=true)
        /// width: 0-31 immediate width (0 means 32) (or register number if dwReg=true)
        /// dn: destination/source register (for extract/insert/find)
        /// doReg: true if offset comes from a register
        /// dwReg: true if width comes from a register
        /// </summary>
        private static ushort BfExt(int dn, int offset, int width, bool doReg = false, bool dwReg = false)
        {
            int ext = (dn & 7) << 12;
            if (doReg) ext |= 0x0800;
            ext |= (offset & 31) << 6;
            if (dwReg) ext |= 0x0020;
            ext |= (width & 31);
            return (ushort)ext;
        }

        // ================================================================
        // BFTST — Test Bitfield (0xE8C0)
        // ================================================================

        [Test]
        public void BFTST_ZeroField_SetsZ()
        {
            _cpu.State.D0 = 0x00000000;
            // BFTST D0{0:8} — test bits 31..24 (all zero)
            Execute(0xE8C0, BfExt(0, 0, 8));

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x04, Is.EqualTo(0x04), "Z should be set for zero field");
            Assert.That(sr & 0x08, Is.EqualTo(0x00), "N should be clear");
        }

        [Test]
        public void BFTST_NonZeroField_ClearsZ()
        {
            _cpu.State.D0 = 0x80000000;
            // BFTST D0{0:8} — test bits 31..24 (0x80 = negative)
            Execute(0xE8C0, BfExt(0, 0, 8));

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x04, Is.EqualTo(0x00), "Z should be clear for non-zero field");
            Assert.That(sr & 0x08, Is.EqualTo(0x08), "N should be set (MSB of field is 1)");
        }

        [Test]
        public void BFTST_ClearsVC()
        {
            _cpu.State.VFlag = 0x80;
            _cpu.State.CFlag = 0x100;
            _cpu.State.D0 = 0xFFFFFFFF;
            Execute(0xE8C0, BfExt(0, 0, 8));

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x02, Is.EqualTo(0x00), "V should be cleared");
            Assert.That(sr & 0x01, Is.EqualTo(0x00), "C should be cleared");
        }

        [Test]
        public void BFTST_DoesNotModifyRegister()
        {
            _cpu.State.D0 = 0xDEADBEEF;
            Execute(0xE8C0, BfExt(0, 0, 16));

            Assert.That(_cpu.State.D0, Is.EqualTo(0xDEADBEEFu), "BFTST should not modify the register");
        }

        [Test]
        public void BFTST_OffsetWraps()
        {
            // D0 = 0x000000FF, BFTST D0{24:8} — bits 7..0
            _cpu.State.D0 = 0x000000FF;
            Execute(0xE8C0, BfExt(0, 24, 8));

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x04, Is.EqualTo(0x00), "Z should be clear (bits 7:0 = 0xFF)");
        }

        // ================================================================
        // BFEXTU — Extract Bitfield Unsigned (0xE9C0)
        // ================================================================

        [Test]
        public void BFEXTU_BasicExtract()
        {
            // D0 = 0xABCD1234, BFEXTU D0{0:8},D1 → extract upper byte = 0xAB
            _cpu.State.D0 = 0xABCD1234;
            Execute(0xE9C0, BfExt(1, 0, 8)); // BFEXTU D0{0:8},D1

            Assert.That(_cpu.State.D1, Is.EqualTo(0x000000ABu), "Should extract upper byte unsigned");
        }

        [Test]
        public void BFEXTU_MiddleBits()
        {
            // D0 = 0xABCD1234, BFEXTU D0{8:8},D1 → extract bits 23:16 = 0xCD
            _cpu.State.D0 = 0xABCD1234;
            Execute(0xE9C0, BfExt(1, 8, 8));

            Assert.That(_cpu.State.D1, Is.EqualTo(0x000000CDu), "Should extract second byte");
        }

        [Test]
        public void BFEXTU_Width32()
        {
            // Width 0 means 32 bits
            _cpu.State.D0 = 0xDEADBEEF;
            Execute(0xE9C0, BfExt(1, 0, 0)); // width=0 → 32 bits

            Assert.That(_cpu.State.D1, Is.EqualTo(0xDEADBEEFu), "Width 0 should mean 32 bits");
        }

        [Test]
        public void BFEXTU_Width1()
        {
            _cpu.State.D0 = 0x80000000; // MSB set
            Execute(0xE9C0, BfExt(1, 0, 1)); // Extract 1 bit at offset 0

            Assert.That(_cpu.State.D1, Is.EqualTo(1u), "Should extract single MSB");
        }

        // ================================================================
        // BFEXTS — Extract Bitfield Signed (0xEBC0)
        // ================================================================

        [Test]
        public void BFEXTS_PositiveExtract()
        {
            _cpu.State.D0 = 0x7F000000; // bits 31:24 = 0x7F (positive in 8-bit signed)
            Execute(0xEBC0, BfExt(1, 0, 8)); // BFEXTS D0{0:8},D1

            Assert.That(_cpu.State.D1, Is.EqualTo(0x0000007Fu), "Positive value should zero-extend");
        }

        [Test]
        public void BFEXTS_NegativeExtract()
        {
            _cpu.State.D0 = 0xFF000000; // bits 31:24 = 0xFF (negative in 8-bit signed = -1)
            Execute(0xEBC0, BfExt(1, 0, 8)); // BFEXTS D0{0:8},D1

            Assert.That(_cpu.State.D1, Is.EqualTo(0xFFFFFFFFu), "Negative value should sign-extend to -1");
        }

        [Test]
        public void BFEXTS_NegativeMiddle()
        {
            _cpu.State.D0 = 0x0080_0000; // bits 23:16 = 0x80 (negative in 8-bit signed = -128)
            Execute(0xEBC0, BfExt(1, 8, 8)); // BFEXTS D0{8:8},D1

            Assert.That(_cpu.State.D1, Is.EqualTo(0xFFFFFF80u), "0x80 should sign-extend to -128");
        }

        // ================================================================
        // BFCLR — Clear Bitfield (0xECC0)
        // ================================================================

        [Test]
        public void BFCLR_ClearsField()
        {
            _cpu.State.D0 = 0xFFFFFFFF;
            Execute(0xECC0, BfExt(0, 0, 8)); // BFCLR D0{0:8}

            Assert.That(_cpu.State.D0, Is.EqualTo(0x00FFFFFFu), "Should clear upper 8 bits");
        }

        [Test]
        public void BFCLR_MiddleBits()
        {
            _cpu.State.D0 = 0xFFFFFFFF;
            Execute(0xECC0, BfExt(0, 8, 8)); // BFCLR D0{8:8}

            Assert.That(_cpu.State.D0, Is.EqualTo(0xFF00FFFFu), "Should clear bits 23:16");
        }

        // ================================================================
        // BFSET — Set Bitfield (0xEEC0)
        // ================================================================

        [Test]
        public void BFSET_SetsField()
        {
            _cpu.State.D0 = 0x00000000;
            Execute(0xEEC0, BfExt(0, 0, 8)); // BFSET D0{0:8}

            Assert.That(_cpu.State.D0, Is.EqualTo(0xFF000000u), "Should set upper 8 bits");
        }

        [Test]
        public void BFSET_MiddleBits()
        {
            _cpu.State.D0 = 0x00000000;
            Execute(0xEEC0, BfExt(0, 16, 8)); // BFSET D0{16:8}

            Assert.That(_cpu.State.D0, Is.EqualTo(0x0000FF00u), "Should set bits 15:8");
        }

        // ================================================================
        // BFCHG — Change (toggle) Bitfield (0xEAC0)
        // ================================================================

        [Test]
        public void BFCHG_TogglesField()
        {
            _cpu.State.D0 = 0xFF00FF00;
            Execute(0xEAC0, BfExt(0, 0, 16)); // BFCHG D0{0:16} — toggle upper 16 bits

            Assert.That(_cpu.State.D0, Is.EqualTo(0x00FFFF00u), "Should toggle upper 16 bits");
        }

        // ================================================================
        // BFFFO — Find First One (0xEDC0)
        // ================================================================

        [Test]
        public void BFFFO_FindsFirstBit()
        {
            _cpu.State.D0 = 0x08000000; // bit 27 set (offset 4 from MSB)
            Execute(0xEDC0, BfExt(1, 0, 8)); // BFFFO D0{0:8},D1

            Assert.That(_cpu.State.D1, Is.EqualTo(4u),
                "First '1' bit in upper byte 0x08 is at position 4");
        }

        [Test]
        public void BFFFO_AllZeros()
        {
            _cpu.State.D0 = 0x00000000;
            Execute(0xEDC0, BfExt(1, 0, 8)); // BFFFO D0{0:8},D1

            Assert.That(_cpu.State.D1, Is.EqualTo(8u),
                "No '1' bits found: result should be offset + width = 0 + 8 = 8");
        }

        [Test]
        public void BFFFO_MSBSet()
        {
            _cpu.State.D0 = 0x80000000;
            Execute(0xEDC0, BfExt(1, 0, 8));

            Assert.That(_cpu.State.D1, Is.EqualTo(0u),
                "MSB is set, first '1' is at offset 0");
        }

        // ================================================================
        // BFINS — Insert Bitfield (0xEFC0)
        // ================================================================

        [Test]
        public void BFINS_BasicInsert()
        {
            _cpu.State.D0 = 0x00000000; // Target
            _cpu.State.D1 = 0x000000AB; // Source value
            // BFINS D1,D0{0:8} → insert low 8 bits of D1 into upper 8 bits of D0
            Execute(0xEFC0, BfExt(1, 0, 8));

            Assert.That(_cpu.State.D0, Is.EqualTo(0xAB000000u), "Should insert 0xAB into upper byte");
        }

        [Test]
        public void BFINS_MiddleBits()
        {
            _cpu.State.D0 = 0xFF00FF00;
            _cpu.State.D1 = 0x00000042;
            Execute(0xEFC0, BfExt(1, 8, 8)); // BFINS D1,D0{8:8}

            Assert.That(_cpu.State.D0, Is.EqualTo(0xFF42FF00u), "Should insert 0x42 into bits 23:16");
        }

        [Test]
        public void BFINS_PreservesOutsideBits()
        {
            _cpu.State.D0 = 0xDEADBEEF;
            _cpu.State.D1 = 0x00000000;
            Execute(0xEFC0, BfExt(1, 8, 8)); // BFINS D1,D0{8:8} — insert 0x00

            Assert.That(_cpu.State.D0, Is.EqualTo(0xDE00BEEFu),
                "Bits outside field should be preserved");
        }

        // ================================================================
        // General: All bitfield ops illegal on 68000
        // ================================================================

        [Test]
        public void Bitfield_IsIllegalOn68000()
        {
            MockSystemBus bus68k = new MockSystemBus();
            bus68k.WriteLong(0x000000, 0x00010000);
            bus68k.WriteLong(0x000004, 0x00001000);
            bus68k.WriteLong(0x000010, 0x00002000);

            MC68KCpu cpu68k = new MC68KCpu(bus68k, CpuLevel.M68000);
            cpu68k.Reset();

            uint pc = cpu68k.State.PC;
            bus68k.WriteWord(pc, 0xE8C0); // BFTST D0
            bus68k.WriteWord(pc + 2, 0x0008); // {0:8}
            cpu68k.ExecuteOneSafe();

            Assert.That(cpu68k.State.PC, Is.EqualTo(0x2000u),
                "Bitfield on 68000 should trigger illegal instruction exception");
        }

        // ================================================================
        // Memory operand tests
        // ================================================================

        [Test]
        public void BFEXTU_Memory_BasicExtract()
        {
            // Write test data at address 0x2000
            _bus.WriteMemory(0x2000, 0xAB);
            _bus.WriteMemory(0x2001, 0xCD);

            // A0 = 0x2000
            _cpu.State.A0 = 0x2000;

            // BFEXTU (A0){0:8},D1 — extract first byte
            // Opcode: 0xE9D0 (BFEXTU with EA = (A0), mode 010 reg 000)
            Execute(0xE9D0, BfExt(1, 0, 8));

            Assert.That(_cpu.State.D1, Is.EqualTo(0x000000ABu), "Should extract byte from memory");
        }

        [Test]
        public void BFCLR_Memory_ClearsField()
        {
            _bus.WriteMemory(0x2000, 0xFF);
            _bus.WriteMemory(0x2001, 0xFF);
            _cpu.State.A0 = 0x2000;

            // BFCLR (A0){0:8} — clear first byte
            Execute(0xECD0, BfExt(0, 0, 8));

            Assert.That(_bus.ReadMemory(0x2000), Is.EqualTo((byte)0x00), "First byte should be cleared");
            Assert.That(_bus.ReadMemory(0x2001), Is.EqualTo((byte)0xFF), "Second byte should be unchanged");
        }
    }
}
