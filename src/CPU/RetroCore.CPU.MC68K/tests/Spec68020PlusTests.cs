// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Specification-driven tests for 68020+ integer instructions.
    /// Tests based on M68000 Programmer's Reference Manual behavior.
    /// Failing tests indicate bugs in the instruction implementation.
    /// </summary>
    [TestFixture]
    [Timeout(5000)]
    public class Spec68020PlusTests
    {
        private const uint ILLEGAL_HANDLER = 0x00002000;
        private const uint LINEF_HANDLER = 0x00002100;
        private const uint CHK_HANDLER = 0x00004000;

        private MockSystemBus _bus = null!;
        private MC68KCpu _cpu = null!;

        [SetUp]
        public void SetUp()
        {
            _bus = new MockSystemBus();
            _bus.WriteLong(0x000000, 0x00010000); // SSP
            _bus.WriteLong(0x000004, 0x00001000); // PC
            _bus.WriteLong(0x000010, ILLEGAL_HANDLER);
            _bus.WriteLong(0x000018, CHK_HANDLER); // CHK vector
            _bus.WriteLong(0x00002C, LINEF_HANDLER);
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

        private int Execute(ushort opcode, ushort ext1, ushort ext2)
        {
            uint pc = _cpu.State.PC;
            _bus.WriteWord(pc, opcode);
            _bus.WriteWord(pc + 2, ext1);
            _bus.WriteWord(pc + 4, ext2);
            return _cpu.ExecuteOneSafe();
        }

        private int Execute(ushort opcode)
        {
            _bus.WriteWord(_cpu.State.PC, opcode);
            return _cpu.ExecuteOneSafe();
        }

        /// <summary>
        /// Build bitfield extension word.
        /// dn: destination/source register (bits 14:12)
        /// offset: immediate offset or register number (bits 10:6)
        /// width: immediate width or register number (bits 4:0), 0 = 32 bits
        /// doReg: true if offset comes from a register (bit 11)
        /// dwReg: true if width comes from a register (bit 5)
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

        /// <summary>
        /// Build FPU extension word for register-to-register operations.
        /// type=000 in bits 15:13, src in bits 12:10, dst in bits 9:7, opcode in bits 6:0
        /// </summary>
        private static ushort FpuRR(int src, int dst, int op)
        {
            return (ushort)((0 << 13) | ((src & 7) << 10) | ((dst & 7) << 7) | (op & 0x7F));
        }

        // ================================================================
        // SECTION A: CAS.B — Per M68000PRM Section 4-38
        //
        // CAS.B Dc,Du,(An): opcode 0x0AD0 | An_reg
        // Extension word: (Du << 6) | Dc
        //
        // Per spec:
        // 1. Compare Dc with destination (byte at EA)
        // 2. If equal: write Du to destination, set Z flag
        // 3. If not equal: load destination byte into low byte of Dc, clear Z
        // 4. Flags set from (destination - Dc) subtraction
        // 5. Upper 24 bits of Dc preserved on mismatch
        // ================================================================

        /// <summary>
        /// Build CAS extension word: Du in bits 8:6, Dc in bits 2:0.
        /// </summary>
        private static ushort CasExt(int du, int dc)
        {
            return (ushort)(((du & 7) << 6) | (dc & 7));
        }

        [Test]
        public void CAS_Byte_Equal_SwapsDestination()
        {
            // mem[A0]=0x42, Dc(D0)=0x42, Du(D1)=0xAB
            // After: mem[A0]=0xAB (Du written to destination)
            _cpu.State.A0 = 0x2000;
            _bus.WriteMemory(0x2000, 0x42);
            _cpu.State.D0 = 0x42; // Dc
            _cpu.State.D1 = 0xAB; // Du

            // CAS.B D0,D1,(A0): opcode = 0x0AD0, ext = (1 << 6) | 0 = 0x0040
            Execute(0x0AD0, CasExt(1, 0));

            Assert.That(_bus.ReadMemory(0x2000), Is.EqualTo((byte)0xAB),
                "When Dc == dest, Du should be written to destination");
        }

        [Test]
        public void CAS_Byte_NotEqual_LoadsDc()
        {
            // mem[A0]=0x42, Dc(D0)=0x11
            // After: D0 low byte = 0x42 (destination loaded into Dc)
            _cpu.State.A0 = 0x2000;
            _bus.WriteMemory(0x2000, 0x42);
            _cpu.State.D0 = 0x11; // Dc (mismatches dest)
            _cpu.State.D1 = 0xAB; // Du (should NOT be written)

            Execute(0x0AD0, CasExt(1, 0));

            uint d0Low = _cpu.State.D0 & 0xFF;
            Assert.That(d0Low, Is.EqualTo(0x42u),
                "When Dc != dest, destination byte should be loaded into low byte of Dc");
            Assert.That(_bus.ReadMemory(0x2000), Is.EqualTo((byte)0x42),
                "When Dc != dest, memory should be unchanged");
        }

        [Test]
        public void CAS_Byte_NotEqual_PreservesUpperBytes()
        {
            // D0 = 0xFFFF0011, mismatch → D0 = 0xFFFF0042 (upper 24 bits preserved)
            _cpu.State.A0 = 0x2000;
            _bus.WriteMemory(0x2000, 0x42);
            _cpu.State.D0 = 0xFFFF0011; // Dc with upper bytes set
            _cpu.State.D1 = 0xAB; // Du

            Execute(0x0AD0, CasExt(1, 0));

            Assert.That(_cpu.State.D0, Is.EqualTo(0xFFFF0042u),
                "Upper 24 bits of Dc must be preserved on mismatch");
        }

        [Test]
        public void CAS_Byte_Equal_SetsZFlag()
        {
            _cpu.State.A0 = 0x2000;
            _bus.WriteMemory(0x2000, 0x42);
            _cpu.State.D0 = 0x42; // Dc matches dest
            _cpu.State.D1 = 0xAB; // Du

            Execute(0x0AD0, CasExt(1, 0));

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x04, Is.EqualTo(0x04),
                "Z flag should be set when Dc == destination (subtraction result is zero)");
        }

        [Test]
        public void CAS_Byte_NotEqual_SetsNFlag()
        {
            // mem = 0x01, Dc = 0x80 → (0x01 - 0x80) = 0x81 → bit 7 set → N flag set
            _cpu.State.A0 = 0x2000;
            _bus.WriteMemory(0x2000, 0x01);
            _cpu.State.D0 = 0x80; // Dc
            _cpu.State.D1 = 0xAB; // Du

            Execute(0x0AD0, CasExt(1, 0));

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x08, Is.EqualTo(0x08),
                "N flag should be set when (dest - Dc) result is negative (0x01 - 0x80 = 0x81)");
            Assert.That(sr & 0x04, Is.EqualTo(0x00),
                "Z flag should be clear on mismatch");
        }

        // ================================================================
        // SECTION B: PACK/UNPK Memory Form — Per M68000PRM Section 4-149
        //
        // PACK -(Ay),-(Ax),#adj: opcode = 0x8148 | (Ax << 9) | Ay
        // UNPK -(Ay),-(Ax),#adj: opcode = 0x8188 | (Ax << 9) | Ay
        //
        // PACK memory: read word from -(Ay), add adjustment, pack nibbles
        //   3 and 0 into byte, write byte to -(Ax)
        // UNPK memory: read byte from -(Ay), split into nibbles, expand to
        //   word, add adjustment, write word to -(Ax)
        // ================================================================

        [Test]
        public void PACK_Memory_BasicPack()
        {
            // Source word 0x0309 at -(A1), adj=0 → packed byte = 0x39 at -(A0)
            // A1 points past the word data (predecrement reads 2 bytes)
            _cpu.State.A1 = 0x3002; // Points past the word
            _bus.WriteMemory(0x3000, 0x03); // High byte of source word
            _bus.WriteMemory(0x3001, 0x09); // Low byte of source word

            _cpu.State.A0 = 0x4001; // Points past result location (predecrement writes 1 byte)

            // PACK -(A1),-(A0),#0: Ax=A0(0), Ay=A1(1)
            // opcode = 0x8148 | (0 << 9) | 1 = 0x8149
            Execute(0x8149, 0x0000); // adj = 0

            Assert.That(_bus.ReadMemory(0x4000), Is.EqualTo((byte)0x39),
                "PACK should combine nibble 3 (0x3) and nibble 0 (0x9) into byte 0x39");
        }

        [Test]
        public void PACK_Memory_WithAdjustment()
        {
            // Source word 0x0309, adj=0x3030
            // Step 1: 0x0309 + 0x3030 = 0x3339
            // Step 2: Pack nibbles 3 and 0: high nibble = 3, low nibble = 9 → 0x39
            // Wait — after adjustment the value is 0x3339:
            //   nibble 3 = (0x3339 >> 12) & 0xF = 3
            //   nibble 0 = 0x3339 & 0xF = 9
            //   packed = 0x39
            _cpu.State.A1 = 0x3002;
            _bus.WriteMemory(0x3000, 0x03);
            _bus.WriteMemory(0x3001, 0x09);

            _cpu.State.A0 = 0x4001;

            Execute(0x8149, 0x3030); // adj = 0x3030

            byte result = _bus.ReadMemory(0x4000);
            // 0x0309 + 0x3030 = 0x3339 → pack nibbles 3,0 → (3 << 4) | 9 = 0x39
            Assert.That(result, Is.EqualTo((byte)0x39),
                "PACK with adjustment 0x3030: (0x0309+0x3030)=0x3339, pack nibbles 3,0 → 0x39");
        }

        [Test]
        public void PACK_Memory_RegisterUpdates()
        {
            // After PACK -(Ay),-(Ax): A0 decremented by 1 (byte write), A1 decremented by 2 (word read)
            _cpu.State.A1 = 0x3002;
            _bus.WriteMemory(0x3000, 0x03);
            _bus.WriteMemory(0x3001, 0x09);
            _cpu.State.A0 = 0x4001;

            Execute(0x8149, 0x0000);

            Assert.That(_cpu.State.A1, Is.EqualTo(0x3000u),
                "A1 (source) should be decremented by 2 (word read)");
            Assert.That(_cpu.State.A0, Is.EqualTo(0x4000u),
                "A0 (destination) should be decremented by 1 (byte write)");
        }

        [Test]
        public void UNPK_Memory_BasicUnpack()
        {
            // Source byte 0x39 at -(A1), adj=0 → unpacked word = 0x0309 at -(A0)
            _cpu.State.A1 = 0x3001; // Points past the byte
            _bus.WriteMemory(0x3000, 0x39); // Source byte

            _cpu.State.A0 = 0x4002; // Points past result location (predecrement writes 2 bytes)

            // UNPK -(A1),-(A0),#0: Ax=A0(0), Ay=A1(1)
            // opcode = 0x8188 | (0 << 9) | 1 = 0x8189
            Execute(0x8189, 0x0000); // adj = 0

            ushort result = _bus.ReadMemory16(0x4000);
            Assert.That(result, Is.EqualTo((ushort)0x0309),
                "UNPK should expand byte 0x39 to word 0x0309 (high nibble→bits 11:8, low nibble→bits 3:0)");
        }

        [Test]
        public void UNPK_Memory_WithAdjustment()
        {
            // Source byte 0x39, adj=0x3030
            // Step 1: Expand 0x39 → 0x0309
            // Step 2: 0x0309 + 0x3030 = 0x3339
            _cpu.State.A1 = 0x3001;
            _bus.WriteMemory(0x3000, 0x39);
            _cpu.State.A0 = 0x4002;

            Execute(0x8189, 0x3030); // adj = 0x3030

            ushort result = _bus.ReadMemory16(0x4000);
            Assert.That(result, Is.EqualTo((ushort)0x3339),
                "UNPK with adjustment: 0x39 → 0x0309 + 0x3030 = 0x3339");
        }

        [Test]
        public void UNPK_Memory_RegisterUpdates()
        {
            // After UNPK -(Ay),-(Ax): A0 decremented by 2 (word write), A1 decremented by 1 (byte read)
            _cpu.State.A1 = 0x3001;
            _bus.WriteMemory(0x3000, 0x39);
            _cpu.State.A0 = 0x4002;

            Execute(0x8189, 0x0000);

            Assert.That(_cpu.State.A1, Is.EqualTo(0x3000u),
                "A1 (source) should be decremented by 1 (byte read)");
            Assert.That(_cpu.State.A0, Is.EqualTo(0x4000u),
                "A0 (destination) should be decremented by 2 (word write)");
        }

        // ================================================================
        // SECTION C: Bitfield with Register Offset/Width
        // Per M68000PRM Section 2-10
        //
        // Extension word:
        //   Bit 11: 0=immediate offset, 1=register offset (Dn in bits 8:6)
        //   Bits 10:6: immediate offset (if bit 11=0)
        //   Bit 5: 0=immediate width, 1=register width (Dn in bits 2:0)
        //   Bits 4:0: immediate width (if bit 5=0), 0 = 32 bits
        //
        // Opcode encodings (register form, EA = D0):
        //   BFTST D0:  0xE8C0    BFCHG D0:  0xEAC0
        //   BFCLR D0:  0xECC0    BFSET D0:  0xEEC0
        //   BFEXTU D0: 0xE9C0    BFEXTS D0: 0xEBC0
        //   BFFFO D0:  0xEDC0    BFINS D0:  0xEFC0
        // ================================================================

        [Test]
        public void BFTST_RegisterOffset()
        {
            // D0 = 0x00FF0000, D1 = 8 (offset), BFTST D0{D1:8}
            // Field at offset 8, width 8 → bits 23:16 = 0xFF → N set, Z clear
            _cpu.State.D0 = 0x00FF0000;
            _cpu.State.D1 = 8; // Register offset

            // BFTST D0{D1:8}: doReg=true, offset_reg=D1(1), width=8
            // ext = (0 << 12) | (1 << 11) | (1 << 6) | (0 << 5) | 8 = 0x0848
            Execute(0xE8C0, BfExt(0, 1, 8, true, false));

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x08, Is.EqualTo(0x08), "N should be set (field MSB = 1, field = 0xFF)");
            Assert.That(sr & 0x04, Is.EqualTo(0x00), "Z should be clear (field is non-zero)");
        }

        [Test]
        public void BFEXTU_RegisterOffset()
        {
            // D0 = 0xABCD1234, D2 = 4 (offset), BFEXTU D0{D2:8},D3
            // Field at offset 4, width 8 → bits 27:20 = 0xBC
            _cpu.State.D0 = 0xABCD1234;
            _cpu.State.D2 = 4; // Register offset

            // BFEXTU D0{D2:8},D3: dn=3, doReg=true, offset_reg=D2(2), width=8
            Execute(0xE9C0, BfExt(3, 2, 8, true, false));

            Assert.That(_cpu.State.D3, Is.EqualTo(0x000000BCu),
                "BFEXTU D0{D2:8},D3 with D2=4 should extract 0xBC from 0xABCD1234");
        }

        [Test]
        public void BFEXTS_RegisterOffset()
        {
            // D0 = 0x00F00000, D2 = 4 (offset), BFEXTS D0{D2:8},D3
            // Field at offset 4, width 8 → bits 27:20 = 0x0F
            // 0x0F is positive in 8-bit signed → sign-extends to 0x0000000F
            _cpu.State.D0 = 0x00F00000;
            _cpu.State.D2 = 4; // Register offset

            Execute(0xEBC0, BfExt(3, 2, 8, true, false));

            Assert.That(_cpu.State.D3, Is.EqualTo(0x0000000Fu),
                "BFEXTS D0{D2:8},D3 with D2=4: field=0x0F, positive, sign-extends to 0x0F");
        }

        [Test]
        public void BFEXTU_RegisterWidth()
        {
            // D0 = 0xFF000000, D1 = 4 (width), BFEXTU D0{0:D1},D2
            // Field at offset 0, width 4 → bits 31:28 = 0xF
            _cpu.State.D0 = 0xFF000000;
            _cpu.State.D1 = 4; // Register width

            // BFEXTU D0{0:D1},D2: dn=2, doReg=false, offset=0, dwReg=true, width_reg=D1(1)
            Execute(0xE9C0, BfExt(2, 0, 1, false, true));

            Assert.That(_cpu.State.D2, Is.EqualTo(0x0000000Fu),
                "BFEXTU D0{0:D1},D2 with D1=4 should extract top 4 bits = 0xF");
        }

        [Test]
        public void BFEXTU_RegisterWidth_ZeroMeans32()
        {
            // D1 = 0 (width), BFEXTU D0{0:D1} extracts all 32 bits
            _cpu.State.D0 = 0xDEADBEEF;
            _cpu.State.D1 = 0; // Width 0 = 32 bits

            Execute(0xE9C0, BfExt(2, 0, 1, false, true));

            Assert.That(_cpu.State.D2, Is.EqualTo(0xDEADBEEFu),
                "Register width 0 should mean 32 bits, extracting the entire register");
        }

        [Test]
        public void BFEXTU_BothRegisterOffsetAndWidth()
        {
            // D0 = 0xABCD1234, D1 = 8 (offset), D2 = 16 (width)
            // Field at offset 8, width 16 → bits 23:8 = 0xCD12
            _cpu.State.D0 = 0xABCD1234;
            _cpu.State.D1 = 8;  // Register offset
            _cpu.State.D2 = 16; // Register width

            // BFEXTU D0{D1:D2},D3: dn=3, doReg=true, offset_reg=D1(1), dwReg=true, width_reg=D2(2)
            Execute(0xE9C0, BfExt(3, 1, 2, true, true));

            Assert.That(_cpu.State.D3, Is.EqualTo(0x0000CD12u),
                "BFEXTU with both register offset(8) and width(16) should extract 0xCD12");
        }

        [Test]
        public void BFINS_RegisterOffset()
        {
            // BFINS D3,D0{D2:8}: insert low 8 bits of D3 into D0 at register-specified offset
            _cpu.State.D0 = 0x00000000;
            _cpu.State.D2 = 8;    // Register offset
            _cpu.State.D3 = 0x42; // Value to insert

            // BFINS D3,D0{D2:8}: opcode for D0 = 0xEFC0, dn=3, doReg=true, offset_reg=D2(2), width=8
            Execute(0xEFC0, BfExt(3, 2, 8, true, false));

            Assert.That(_cpu.State.D0, Is.EqualTo(0x00420000u),
                "BFINS should insert 0x42 at offset 8 (bits 23:16)");
        }

        [Test]
        public void BFCLR_RegisterOffset()
        {
            // BFCLR D0{D1:8}: clear 8 bits at register-specified offset
            _cpu.State.D0 = 0xFFFFFFFF;
            _cpu.State.D1 = 8; // Register offset

            // BFCLR D0{D1:8}: opcode = 0xECC0, doReg=true, offset_reg=D1(1), width=8
            Execute(0xECC0, BfExt(0, 1, 8, true, false));

            Assert.That(_cpu.State.D0, Is.EqualTo(0xFF00FFFFu),
                "BFCLR D0{D1:8} with D1=8 should clear bits 23:16");
        }

        [Test]
        public void BFSET_RegisterOffset()
        {
            // BFSET D0{D1:8}: set 8 bits at register-specified offset
            _cpu.State.D0 = 0x00000000;
            _cpu.State.D1 = 8; // Register offset

            Execute(0xEEC0, BfExt(0, 1, 8, true, false));

            Assert.That(_cpu.State.D0, Is.EqualTo(0x00FF0000u),
                "BFSET D0{D1:8} with D1=8 should set bits 23:16");
        }

        [Test]
        public void BFCHG_RegisterOffset()
        {
            // BFCHG D0{D1:8}: toggle 8 bits at register-specified offset
            _cpu.State.D0 = 0xFF00FFFF;
            _cpu.State.D1 = 8; // Register offset

            Execute(0xEAC0, BfExt(0, 1, 8, true, false));

            Assert.That(_cpu.State.D0, Is.EqualTo(0xFFFFFFFFu),
                "BFCHG D0{D1:8} with D1=8 should toggle bits 23:16 (00→FF)");
        }

        [Test]
        public void BFFFO_RegisterOffset()
        {
            // BFFFO D0{D1:8},D2: find first one in field at register offset
            // D0 = 0x000F0000, D1 = 8 → field at offset 8, width 8 → bits 23:16 = 0x0F
            // First '1' bit in 0x0F (= 00001111) is at bit position 4 within the field
            // BFFFO returns offset + position = 8 + 4 = 12
            _cpu.State.D0 = 0x000F0000;
            _cpu.State.D1 = 8; // Register offset

            // BFFFO D0{D1:8},D2: opcode = 0xEDC0, dn=2, doReg=true, offset_reg=D1(1), width=8
            Execute(0xEDC0, BfExt(2, 1, 8, true, false));

            Assert.That(_cpu.State.D2, Is.EqualTo(12u),
                "BFFFO D0{D1:8},D2 with D1=8: field=0x0F, first 1 at bit 4 within field, result=8+4=12");
        }

        // ================================================================
        // SECTION D: LINK.L — Per M68000PRM Section 4-107
        //
        // LINK.L An,#d32: opcode 0x4808 | reg
        // Followed by 32-bit displacement (two words: high, low).
        //
        // Per spec: push An, An=SP, SP+=displacement.
        //
        // NOTE: This instruction may not be implemented. If it triggers
        // an illegal instruction exception, it means LINK.L is missing.
        // ================================================================

        [Test]
        public void LINKL_CreatesStackFrame()
        {
            // LINK.L A6,#-256
            // Before: A6 = some value, SP = initial SP
            uint oldA6 = 0x12345678;
            _cpu.State.A6 = oldA6;
            uint oldSP = _cpu.State.SSP; // In supervisor mode, A7 = SSP

            // opcode = 0x4808 | 6 = 0x480E
            // displacement = -256 = 0xFFFFFF00 → high = 0xFFFF, low = 0xFF00
            uint pc = _cpu.State.PC;
            _bus.WriteWord(pc, 0x480E);           // LINK.L A6
            _bus.WriteWord(pc + 2, 0xFFFF);       // displacement high
            _bus.WriteWord(pc + 4, 0xFF00);       // displacement low
            _cpu.ExecuteOneSafe();

            // Expected: SP pushes old A6 (SP -= 4), then A6 = new SP, then SP += displacement
            uint expectedFramePtr = oldSP - 4;
            uint expectedSP = expectedFramePtr + unchecked((uint)-256);

            // Verify old A6 was pushed onto the stack
            uint pushedValue = _bus.ReadMemory32(expectedFramePtr);
            Assert.That(pushedValue, Is.EqualTo(oldA6),
                "Old A6 value should be pushed onto the stack");

            // Verify A6 now points to the frame
            Assert.That(_cpu.State.A6, Is.EqualTo(expectedFramePtr),
                "A6 should point to the saved frame pointer");

            // Verify SP was adjusted by the displacement
            Assert.That(_cpu.State.SSP, Is.EqualTo(expectedSP),
                "SP should be A6 + displacement (-256)");
        }

        [Test]
        public void LINKL_LargeDisplacement()
        {
            // LINK.L A6,#-0x10000 (large displacement requiring 32-bit)
            uint oldA6 = 0xAAAAAAAA;
            _cpu.State.A6 = oldA6;
            uint oldSP = _cpu.State.SSP;

            uint pc = _cpu.State.PC;
            _bus.WriteWord(pc, 0x480E);           // LINK.L A6
            // -0x10000 = 0xFFFF0000 → high = 0xFFFF, low = 0x0000
            _bus.WriteWord(pc + 2, 0xFFFF);       // displacement high
            _bus.WriteWord(pc + 4, 0x0000);       // displacement low
            _cpu.ExecuteOneSafe();

            uint expectedFramePtr = oldSP - 4;
            uint expectedSP = expectedFramePtr + unchecked((uint)-0x10000);

            Assert.That(_cpu.State.A6, Is.EqualTo(expectedFramePtr),
                "A6 should point to saved frame pointer");
            Assert.That(_cpu.State.SSP, Is.EqualTo(expectedSP),
                "SP should be frame pointer - 0x10000");
        }

        [Test]
        public void LINKL_IsIllegalOn68000()
        {
            // LINK.L is 68020+ only. On 68000 it must trigger illegal instruction.
            MockSystemBus bus68k = new MockSystemBus();
            bus68k.WriteLong(0x000000, 0x00010000);
            bus68k.WriteLong(0x000004, 0x00001000);
            bus68k.WriteLong(0x000010, ILLEGAL_HANDLER);

            MC68KCpu cpu68k = new MC68KCpu(bus68k, CpuLevel.M68000);
            cpu68k.Reset();

            uint pc = cpu68k.State.PC;
            bus68k.WriteWord(pc, 0x480E);         // LINK.L A6
            bus68k.WriteWord(pc + 2, 0xFFFF);
            bus68k.WriteWord(pc + 4, 0xFF00);
            cpu68k.ExecuteOneSafe();

            Assert.That(cpu68k.State.PC, Is.EqualTo(ILLEGAL_HANDLER),
                "LINK.L on 68000 should trigger illegal instruction exception");
        }

        // ================================================================
        // SECTION E: 68040 FPU Precision Variants
        // Per 68040 User's Manual
        //
        // FPU R-R operations with single/double precision rounding.
        // Opcode 0xF200, ext = FpuRR(src, dst, opcode).
        //
        // 68040 precision opcodes:
        //   0x40=FSMOVE, 0x44=FDMOVE
        //   0x62=FSADD,  0x66=FDADD
        //   0x68=FSSUB,  0x6C=FDSUB
        //   0x63=FSMUL,  0x67=FDMUL
        //   0x60=FSDIV,  0x64=FDDIV
        //
        // These must be tested on a 68040 CPU instance (integrated FPU).
        // ================================================================

        [Test]
        public void FSMOVE_RoundsToSingle()
        {
            // Create a 68040 CPU for FPU precision tests
            MockSystemBus fpuBus = new MockSystemBus();
            fpuBus.WriteLong(0x000000, 0x00010000);
            fpuBus.WriteLong(0x000004, 0x00001000);
            fpuBus.WriteLong(0x000010, ILLEGAL_HANDLER);
            fpuBus.WriteLong(0x00002C, LINEF_HANDLER);

            MC68KCpu fpuCpu = new MC68KCpu(fpuBus, CpuLevel.M68040);
            fpuCpu.Reset();

            // Set FP0 to 1.0/3.0 (has infinite precision in double, gets truncated in single)
            fpuCpu.State.Fpu.FP0 = 1.0 / 3.0;

            // FSMOVE FP0,FP1: opcode=0xF200, ext=FpuRR(0, 1, 0x40)
            uint pc = fpuCpu.State.PC;
            fpuBus.WriteWord(pc, 0xF200);
            fpuBus.WriteWord(pc + 2, FpuRR(0, 1, 0x40));
            fpuCpu.ExecuteOneSafe();

            // Result should be rounded to single precision (float)
            float singleResult = (float)(1.0 / 3.0);
            double expected = singleResult;
            Assert.That(fpuCpu.State.Fpu.FP1, Is.EqualTo(expected).Within(1e-15),
                "FSMOVE should round result to single precision");
        }

        [Test]
        public void FDMOVE_KeepsDoublePrecision()
        {
            MockSystemBus fpuBus = new MockSystemBus();
            fpuBus.WriteLong(0x000000, 0x00010000);
            fpuBus.WriteLong(0x000004, 0x00001000);
            fpuBus.WriteLong(0x000010, ILLEGAL_HANDLER);
            fpuBus.WriteLong(0x00002C, LINEF_HANDLER);

            MC68KCpu fpuCpu = new MC68KCpu(fpuBus, CpuLevel.M68040);
            fpuCpu.Reset();

            double value = 1.0 / 3.0;
            fpuCpu.State.Fpu.FP0 = value;

            // FDMOVE FP0,FP1: ext=FpuRR(0, 1, 0x44)
            uint pc = fpuCpu.State.PC;
            fpuBus.WriteWord(pc, 0xF200);
            fpuBus.WriteWord(pc + 2, FpuRR(0, 1, 0x44));
            fpuCpu.ExecuteOneSafe();

            Assert.That(fpuCpu.State.Fpu.FP1, Is.EqualTo(value).Within(1e-15),
                "FDMOVE should keep double precision");
        }

        [Test]
        public void FSADD_SinglePrecision()
        {
            MockSystemBus fpuBus = new MockSystemBus();
            fpuBus.WriteLong(0x000000, 0x00010000);
            fpuBus.WriteLong(0x000004, 0x00001000);
            fpuBus.WriteLong(0x000010, ILLEGAL_HANDLER);
            fpuBus.WriteLong(0x00002C, LINEF_HANDLER);

            MC68KCpu fpuCpu = new MC68KCpu(fpuBus, CpuLevel.M68040);
            fpuCpu.Reset();

            // FP0 = 1e-7, FP1 = 1.0
            fpuCpu.State.Fpu.FP0 = 1e-7;
            fpuCpu.State.Fpu.FP1 = 1.0;

            // FSADD FP0,FP1: ext=FpuRR(0, 1, 0x62)
            uint pc = fpuCpu.State.PC;
            fpuBus.WriteWord(pc, 0xF200);
            fpuBus.WriteWord(pc + 2, FpuRR(0, 1, 0x62));
            fpuCpu.ExecuteOneSafe();

            // Result should be rounded to single precision
            float singleResult = (float)(1.0 + 1e-7);
            double expected = singleResult;
            Assert.That(fpuCpu.State.Fpu.FP1, Is.EqualTo(expected).Within(1e-15),
                "FSADD should round result to single precision");
        }

        [Test]
        public void FDADD_DoublePrecision()
        {
            MockSystemBus fpuBus = new MockSystemBus();
            fpuBus.WriteLong(0x000000, 0x00010000);
            fpuBus.WriteLong(0x000004, 0x00001000);
            fpuBus.WriteLong(0x000010, ILLEGAL_HANDLER);
            fpuBus.WriteLong(0x00002C, LINEF_HANDLER);

            MC68KCpu fpuCpu = new MC68KCpu(fpuBus, CpuLevel.M68040);
            fpuCpu.Reset();

            fpuCpu.State.Fpu.FP0 = 1e-7;
            fpuCpu.State.Fpu.FP1 = 1.0;

            // FDADD FP0,FP1: ext=FpuRR(0, 1, 0x66)
            uint pc = fpuCpu.State.PC;
            fpuBus.WriteWord(pc, 0xF200);
            fpuBus.WriteWord(pc + 2, FpuRR(0, 1, 0x66));
            fpuCpu.ExecuteOneSafe();

            double expected = 1.0 + 1e-7;
            Assert.That(fpuCpu.State.Fpu.FP1, Is.EqualTo(expected).Within(1e-15),
                "FDADD should keep double precision");
        }

        [Test]
        public void FSMUL_SinglePrecision()
        {
            MockSystemBus fpuBus = new MockSystemBus();
            fpuBus.WriteLong(0x000000, 0x00010000);
            fpuBus.WriteLong(0x000004, 0x00001000);
            fpuBus.WriteLong(0x000010, ILLEGAL_HANDLER);
            fpuBus.WriteLong(0x00002C, LINEF_HANDLER);

            MC68KCpu fpuCpu = new MC68KCpu(fpuBus, CpuLevel.M68040);
            fpuCpu.Reset();

            // Use values that produce different results in single vs double
            fpuCpu.State.Fpu.FP0 = 1.0 / 3.0;
            fpuCpu.State.Fpu.FP1 = 7.0;

            // FSMUL FP0,FP1: ext=FpuRR(0, 1, 0x63)
            uint pc = fpuCpu.State.PC;
            fpuBus.WriteWord(pc, 0xF200);
            fpuBus.WriteWord(pc + 2, FpuRR(0, 1, 0x63));
            fpuCpu.ExecuteOneSafe();

            float singleResult = (float)((1.0 / 3.0) * 7.0);
            double expected = singleResult;
            Assert.That(fpuCpu.State.Fpu.FP1, Is.EqualTo(expected).Within(1e-15),
                "FSMUL should round result to single precision");
        }

        [Test]
        public void FSDIV_SinglePrecision()
        {
            MockSystemBus fpuBus = new MockSystemBus();
            fpuBus.WriteLong(0x000000, 0x00010000);
            fpuBus.WriteLong(0x000004, 0x00001000);
            fpuBus.WriteLong(0x000010, ILLEGAL_HANDLER);
            fpuBus.WriteLong(0x00002C, LINEF_HANDLER);

            MC68KCpu fpuCpu = new MC68KCpu(fpuBus, CpuLevel.M68040);
            fpuCpu.Reset();

            fpuCpu.State.Fpu.FP0 = 3.0;
            fpuCpu.State.Fpu.FP1 = 1.0;

            // FSDIV FP0,FP1: ext=FpuRR(0, 1, 0x60) → FP1 = FP1 / FP0 = 1/3
            uint pc = fpuCpu.State.PC;
            fpuBus.WriteWord(pc, 0xF200);
            fpuBus.WriteWord(pc + 2, FpuRR(0, 1, 0x60));
            fpuCpu.ExecuteOneSafe();

            float singleResult = (float)(1.0 / 3.0);
            double expected = singleResult;
            Assert.That(fpuCpu.State.Fpu.FP1, Is.EqualTo(expected).Within(1e-15),
                "FSDIV should round result to single precision");
        }
    }
}
