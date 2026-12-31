// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Tests that verify instruction handlers actually execute correctly
    /// through the full dispatch pipeline (fetch → dispatch → execute → flags).
    /// Includes negative tests that verify wrong results are detected.
    /// </summary>
    [TestFixture]
    [Timeout(5000)]
    public class InstructionTests
    {
        private MockSystemBus _bus = null!;
        private MC68KCpu _cpu = null!;

        [SetUp]
        public void SetUp()
        {
            _bus = new MockSystemBus();
            // Set up reset vectors
            _bus.WriteLong(0x000000, 0x00010000); // Initial SSP
            _bus.WriteLong(0x000004, 0x00001000); // Initial PC
            _bus.WriteLong(0x000010, 0x00002000); // Illegal instruction vector

            _cpu = new MC68KCpu(_bus);
            _cpu.Reset();
        }

        // Helper: write opcode at current PC and execute one instruction
        private int Execute(ushort opcode)
        {
            _bus.WriteWord(_cpu.State.PC, opcode);
            return _cpu.ExecuteOneSafe();
        }

        // Helper: write opcode + extension word and execute
        private int Execute(ushort opcode, ushort ext1)
        {
            uint pc = _cpu.State.PC;
            _bus.WriteWord(pc, opcode);
            _bus.WriteWord(pc + 2, ext1);
            return _cpu.ExecuteOneSafe();
        }

        // Helper: write opcode + two extension words and execute
        private int Execute(ushort opcode, ushort ext1, ushort ext2)
        {
            uint pc = _cpu.State.PC;
            _bus.WriteWord(pc, opcode);
            _bus.WriteWord(pc + 2, ext1);
            _bus.WriteWord(pc + 4, ext2);
            return _cpu.ExecuteOneSafe();
        }

        // ================================================================
        // NOP
        // ================================================================

        [Test]
        public void NOP_AdvancesPC()
        {
            uint pcBefore = _cpu.State.PC;
            int cycles = Execute(0x4E71); // NOP
            Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 2), "NOP should advance PC by 2");
            Assert.That(cycles, Is.GreaterThan(0), "NOP should consume cycles");
        }

        [Test]
        public void NOP_DoesNotChangeRegisters()
        {
            _cpu.State.D0 = 0x12345678;
            _cpu.State.A0 = 0xABCD0000;
            ushort srBefore = SRHelpers.GetSR(ref _cpu.State);

            Execute(0x4E71);

            Assert.That(_cpu.State.D0, Is.EqualTo(0x12345678u), "NOP should not change D0");
            Assert.That(_cpu.State.A0, Is.EqualTo(0xABCD0000u), "NOP should not change A0");
            Assert.That(SRHelpers.GetSR(ref _cpu.State), Is.EqualTo(srBefore), "NOP should not change flags");
        }

        // ================================================================
        // MOVEQ — Move Quick
        // ================================================================

        [Test]
        public void MOVEQ_PositiveValue_SetsRegister()
        {
            // MOVEQ #42, D0 = 0111 000 0 00101010 = 0x702A
            Execute(0x702A);
            Assert.That(_cpu.State.D0, Is.EqualTo(42u), "MOVEQ #42 should set D0 to 42");
        }

        [Test]
        public void MOVEQ_NegativeValue_SignExtends()
        {
            // MOVEQ #-1, D3 = 0111 011 0 11111111 = 0x76FF
            Execute(0x76FF);
            uint d3 = RegisterAccess.ReadD(ref _cpu.State, 3);
            Assert.That(d3, Is.EqualTo(0xFFFFFFFFu), "MOVEQ #-1 should sign-extend to 0xFFFFFFFF");
        }

        [Test]
        public void MOVEQ_Zero_SetsZeroFlag()
        {
            // MOVEQ #0, D0 = 0x7000
            Execute(0x7000);
            Assert.That(_cpu.State.D0, Is.EqualTo(0u));
            Assert.That(_cpu.State.NotZFlag, Is.EqualTo(0), "Z flag should be set for zero result");
        }

        [Test]
        public void MOVEQ_Negative_SetsNFlag()
        {
            // MOVEQ #-128, D0 = 0111 000 0 10000000 = 0x7080
            Execute(0x7080);
            Assert.That((_cpu.State.NFlag & 0x80) != 0, Is.True,
                "N flag should be set (high bit of NFlag encodes N for 32-bit)");
            // MOVEQ sets 32-bit value, so NFlag uses bit 31 encoding: NFlag32 = result >> 24
            // -128 sign-extended = 0xFFFFFF80, NFlag32 = 0xFF, bit 7 set → N=1
        }

        [Test]
        public void MOVEQ_ClearsVC()
        {
            // First set V and C flags
            _cpu.State.VFlag = 0x80;
            _cpu.State.CFlag = 0x100;

            Execute(0x702A); // MOVEQ #42, D0

            Assert.That(_cpu.State.VFlag, Is.EqualTo(0), "MOVEQ should clear V flag");
            Assert.That(_cpu.State.CFlag, Is.EqualTo(0), "MOVEQ should clear C flag");
        }

        [Test]
        public void MOVEQ_PreservesXFlag()
        {
            _cpu.State.XFlag = 0x100; // X set
            Execute(0x7000); // MOVEQ #0, D0
            Assert.That(_cpu.State.XFlag, Is.EqualTo(0x100), "MOVEQ should NOT change X flag");
        }

        [Test]
        public void MOVEQ_ToCorrectRegister()
        {
            // MOVEQ #1, D5 = 0111 101 0 00000001 = 0x7A01
            _cpu.State.D5 = 0;
            Execute(0x7A01);
            Assert.That(_cpu.State.D5, Is.EqualTo(1u), "MOVEQ should write to D5");
            Assert.That(_cpu.State.D0, Is.EqualTo(0u), "MOVEQ should NOT change D0");
        }

        // Negative test: prove MOVEQ actually runs (not just passing by coincidence)
        [Test]
        public void MOVEQ_Negative_ActuallyChangesRegister()
        {
            _cpu.State.D0 = 0xDEADBEEF;
            Execute(0x7000); // MOVEQ #0, D0
            Assert.That(_cpu.State.D0, Is.Not.EqualTo(0xDEADBEEFu),
                "MOVEQ MUST change D0 — if unchanged, the instruction didn't execute");
        }

        // ================================================================
        // MOVE (basic tests through dispatch)
        // ================================================================

        [Test]
        public void MOVE_Word_DnToDn()
        {
            // MOVE.W D1, D0 = 0011 000 000 000 001 = 0x3001
            _cpu.State.D1 = 0x00005678;
            _cpu.State.D0 = 0xFFFF0000;

            Execute(0x3001);

            // D0 should have D1's word in the low 16 bits, preserving upper word
            Assert.That(_cpu.State.D0, Is.EqualTo(0xFFFF5678u));
        }

        [Test]
        public void MOVE_Long_DnToDn()
        {
            // MOVE.L D1, D0 = 0010 000 000 000 001 = 0x2001
            _cpu.State.D1 = 0x12345678;
            _cpu.State.D0 = 0;

            Execute(0x2001);

            Assert.That(_cpu.State.D0, Is.EqualTo(0x12345678u));
        }

        [Test]
        public void MOVE_Byte_DnToDn()
        {
            // MOVE.B D1, D0 = 0001 000 000 000 001 = 0x1001
            _cpu.State.D1 = 0x000000AB;
            _cpu.State.D0 = 0xFFFFFF00;

            Execute(0x1001);

            Assert.That(_cpu.State.D0, Is.EqualTo(0xFFFFFFABu));
        }

        [Test]
        public void MOVE_Word_SetsFlags()
        {
            // MOVE.W D1, D0 with negative value
            _cpu.State.D1 = 0x0000FFFF; // -1 as word

            Execute(0x3001);

            Assert.That((_cpu.State.NFlag & 0x80) != 0, Is.True, "N flag should be set for negative word");
            Assert.That(_cpu.State.NotZFlag, Is.Not.EqualTo(0), "Z flag should be clear for non-zero");
            Assert.That(_cpu.State.VFlag, Is.EqualTo(0), "V should be cleared");
            Assert.That(_cpu.State.CFlag, Is.EqualTo(0), "C should be cleared");
        }

        [Test]
        public void MOVE_Word_ZeroResult_SetsZ()
        {
            _cpu.State.D1 = 0;
            _cpu.State.D0 = 0xFFFF0000;

            Execute(0x3001); // MOVE.W D1, D0

            Assert.That(_cpu.State.NotZFlag, Is.EqualTo(0), "Z flag should be set for zero result");
        }

        // Negative test: MOVE actually changes state
        [Test]
        public void MOVE_Negative_ActuallyModifiesDestination()
        {
            _cpu.State.D0 = 0x11111111;
            _cpu.State.D1 = 0x22222222;

            Execute(0x2001); // MOVE.L D1, D0

            Assert.That(_cpu.State.D0, Is.Not.EqualTo(0x11111111u),
                "MOVE MUST change D0 — if unchanged, instruction didn't execute");
            Assert.That(_cpu.State.D0, Is.EqualTo(0x22222222u));
        }

        [Test]
        public void MOVE_Long_ToMemory()
        {
            // MOVE.L D0, (A0) = 0010 000 010 000 000 = 0x2080
            _cpu.State.D0 = 0xCAFEBABE;
            _cpu.State.A0 = 0x2000;

            Execute(0x2080);

            uint memValue = _bus.ReadMemory32(0x2000);
            Assert.That(memValue, Is.EqualTo(0xCAFEBABEu), "MOVE.L should write D0 to (A0)");
        }

        [Test]
        public void MOVE_Long_FromMemory()
        {
            // MOVE.L (A0), D0 = 0010 000 000 010 000 = 0x2010
            _bus.WriteLong(0x2000, 0xDEADC0DE);
            _cpu.State.A0 = 0x2000;

            Execute(0x2010);

            Assert.That(_cpu.State.D0, Is.EqualTo(0xDEADC0DEu));
        }

        [Test]
        public void MOVE_Word_Immediate()
        {
            // MOVE.W #$1234, D0 = 0011 000 000 111 100 = 0x303C, followed by $1234
            Execute(0x303C, 0x1234);

            Assert.That(_cpu.State.D0 & 0xFFFF, Is.EqualTo(0x1234u));
        }

        // ================================================================
        // MOVEA — Move to Address Register
        // ================================================================

        [Test]
        public void MOVEA_Word_SignExtends()
        {
            // MOVEA.W D0, A1 = 0011 001 001 000 000 = 0x3240
            _cpu.State.D0 = 0x0000FF00; // Negative word

            Execute(0x3240);

            Assert.That(RegisterAccess.ReadA(ref _cpu.State, 1), Is.EqualTo(0xFFFFFF00u),
                "MOVEA.W should sign-extend to 32 bits");
        }

        [Test]
        public void MOVEA_Long_DirectCopy()
        {
            // MOVEA.L D0, A1 = 0010 001 001 000 000 = 0x2240
            _cpu.State.D0 = 0x12345678;

            Execute(0x2240);

            Assert.That(RegisterAccess.ReadA(ref _cpu.State, 1), Is.EqualTo(0x12345678u));
        }

        [Test]
        public void MOVEA_DoesNotAffectFlags()
        {
            _cpu.State.NFlag = 0x80;
            _cpu.State.NotZFlag = 0;
            _cpu.State.VFlag = 0x80;
            _cpu.State.CFlag = 0x100;
            _cpu.State.XFlag = 0x100;
            _cpu.State.D0 = 0;

            Execute(0x3240); // MOVEA.W D0, A1

            Assert.That(_cpu.State.NFlag, Is.EqualTo(0x80), "MOVEA should NOT change N");
            Assert.That(_cpu.State.NotZFlag, Is.EqualTo(0), "MOVEA should NOT change Z");
            Assert.That(_cpu.State.VFlag, Is.EqualTo(0x80), "MOVEA should NOT change V");
            Assert.That(_cpu.State.CFlag, Is.EqualTo(0x100), "MOVEA should NOT change C");
            Assert.That(_cpu.State.XFlag, Is.EqualTo(0x100), "MOVEA should NOT change X");
        }

        // ================================================================
        // CLR — Clear
        // ================================================================

        [Test]
        public void CLR_Byte_ClearsLowByte()
        {
            // CLR.B D0 = 0100 0010 0000 0000 = 0x4200
            _cpu.State.D0 = 0xFFFFFFFF;
            Execute(0x4200);
            Assert.That(_cpu.State.D0, Is.EqualTo(0xFFFFFF00u), "CLR.B should clear only low byte");
        }

        [Test]
        public void CLR_Word_ClearsLowWord()
        {
            // CLR.W D0 = 0x4240
            _cpu.State.D0 = 0xFFFFFFFF;
            Execute(0x4240);
            Assert.That(_cpu.State.D0, Is.EqualTo(0xFFFF0000u));
        }

        [Test]
        public void CLR_Long_ClearsAll()
        {
            // CLR.L D0 = 0x4280
            _cpu.State.D0 = 0xFFFFFFFF;
            Execute(0x4280);
            Assert.That(_cpu.State.D0, Is.EqualTo(0u));
        }

        [Test]
        public void CLR_SetsZFlag()
        {
            _cpu.State.D0 = 0xFFFFFFFF;
            Execute(0x4280); // CLR.L D0
            Assert.That(_cpu.State.NotZFlag, Is.EqualTo(0), "Z should be set after CLR");
            Assert.That(_cpu.State.NFlag, Is.EqualTo(0), "N should be clear after CLR");
            Assert.That(_cpu.State.VFlag, Is.EqualTo(0), "V should be clear after CLR");
            Assert.That(_cpu.State.CFlag, Is.EqualTo(0), "C should be clear after CLR");
        }

        [Test]
        public void CLR_ToMemory()
        {
            // CLR.W (A0) = 0100 0010 0101 0000 = 0x4250
            _bus.WriteWord(0x2000, 0xFFFF);
            _cpu.State.A0 = 0x2000;
            Execute(0x4250);
            Assert.That(_bus.ReadMemory16(0x2000), Is.EqualTo((ushort)0));
        }

        // Negative test: CLR actually clears
        [Test]
        public void CLR_Negative_ActuallyClears()
        {
            _cpu.State.D0 = 0xDEADBEEF;
            Execute(0x4280); // CLR.L D0
            Assert.That(_cpu.State.D0, Is.Not.EqualTo(0xDEADBEEFu),
                "CLR MUST zero D0 — if unchanged, instruction didn't execute");
        }

        // ================================================================
        // SWAP — Swap Register Halves
        // ================================================================

        [Test]
        public void SWAP_SwapsHalves()
        {
            // SWAP D0 = 0x4840
            _cpu.State.D0 = 0x12345678;
            Execute(0x4840);
            Assert.That(_cpu.State.D0, Is.EqualTo(0x56781234u));
        }

        [Test]
        public void SWAP_SetsFlags()
        {
            _cpu.State.D0 = 0x0001FFFF;
            Execute(0x4840);
            Assert.That(_cpu.State.D0, Is.EqualTo(0xFFFF0001u));
            Assert.That((_cpu.State.NFlag & 0x80) != 0, Is.True, "N should be set for negative result");
        }

        // ================================================================
        // EXT — Sign Extend
        // ================================================================

        [Test]
        public void EXT_Word_ByteToWord()
        {
            // EXT.W D0 = 0x4880
            _cpu.State.D0 = 0x000000FF; // -1 as byte
            Execute(0x4880);
            Assert.That(_cpu.State.D0 & 0xFFFF, Is.EqualTo(0xFFFFu), "Should sign-extend byte FF to word FFFF");
        }

        [Test]
        public void EXT_Word_PositiveByte()
        {
            _cpu.State.D0 = 0x0000007F; // +127 as byte
            Execute(0x4880);
            Assert.That(_cpu.State.D0 & 0xFFFF, Is.EqualTo(0x007Fu));
        }

        [Test]
        public void EXT_Long_WordToLong()
        {
            // EXT.L D0 = 0x48C0
            _cpu.State.D0 = 0x0000FFFF; // -1 as word
            Execute(0x48C0);
            Assert.That(_cpu.State.D0, Is.EqualTo(0xFFFFFFFFu));
        }

        // ================================================================
        // EXG — Exchange Registers
        // ================================================================

        [Test]
        public void EXG_DataData()
        {
            // EXG D0, D1 = 1100 000 1 01000 001 = 0xC141
            _cpu.State.D0 = 0xAAAAAAAA;
            _cpu.State.D1 = 0x55555555;
            Execute(0xC141);
            Assert.That(_cpu.State.D0, Is.EqualTo(0x55555555u));
            Assert.That(_cpu.State.D1, Is.EqualTo(0xAAAAAAAAu));
        }

        [Test]
        public void EXG_AddrAddr()
        {
            // EXG A0, A1 = 1100 000 1 01001 001 = 0xC149
            _cpu.State.A0 = 0x11111111;
            _cpu.State.A1 = 0x22222222;
            Execute(0xC149);
            Assert.That(_cpu.State.A0, Is.EqualTo(0x22222222u));
            Assert.That(_cpu.State.A1, Is.EqualTo(0x11111111u));
        }

        [Test]
        public void EXG_DataAddr()
        {
            // EXG D0, A0 = 1100 000 1 10001 000 = 0xC188
            _cpu.State.D0 = 0xAAAAAAAA;
            _cpu.State.A0 = 0x55555555;
            Execute(0xC188);
            Assert.That(_cpu.State.D0, Is.EqualTo(0x55555555u));
            Assert.That(_cpu.State.A0, Is.EqualTo(0xAAAAAAAAu));
        }

        // ================================================================
        // LEA — Load Effective Address
        // ================================================================

        [Test]
        public void LEA_Indirect()
        {
            // LEA (A0), A1 = 0100 001 111 010 000 = 0x43D0
            _cpu.State.A0 = 0x00005000;
            Execute(0x43D0);
            Assert.That(RegisterAccess.ReadA(ref _cpu.State, 1), Is.EqualTo(0x5000u));
        }

        [Test]
        public void LEA_Displacement()
        {
            // LEA d16(A0), A1 = 0100 001 111 101 000 = 0x43E8, followed by displacement
            _cpu.State.A0 = 0x00005000;
            Execute(0x43E8, 0x0010); // displacement +16
            Assert.That(RegisterAccess.ReadA(ref _cpu.State, 1), Is.EqualTo(0x5010u));
        }

        // ================================================================
        // PEA — Push Effective Address
        // ================================================================

        [Test]
        public void PEA_PushesAddress()
        {
            // PEA (A0) = 0100 1000 01 010 000 = 0x4850
            _cpu.State.A0 = 0x00003000;
            uint spBefore = _cpu.State.SSP;

            Execute(0x4850);

            uint spAfter = _cpu.State.SSP;
            Assert.That(spAfter, Is.EqualTo(spBefore - 4), "PEA should decrement SP by 4");
            uint pushed = _bus.ReadMemory32(spAfter);
            Assert.That(pushed, Is.EqualTo(0x3000u), "PEA should push the effective address");
        }

        // ================================================================
        // LINK / UNLK
        // ================================================================

        [Test]
        public void LINK_CreatesStackFrame()
        {
            // LINK A6, #-8 = 0x4E56, followed by 0xFFF8 (-8)
            RegisterAccess.WriteA(ref _cpu.State, 6, 0xABCD0000);
            uint spBefore = _cpu.State.SSP;

            Execute(0x4E56, 0xFFF8);

            // A6 should point to saved frame
            uint a6 = RegisterAccess.ReadA(ref _cpu.State, 6);
            Assert.That(a6, Is.EqualTo(spBefore - 4), "A6 should be SP after push");

            // SP should be A6 + displacement (-8)
            uint spAfter = _cpu.State.SSP;
            Assert.That(spAfter, Is.EqualTo(a6 - 8), "SP should be A6 + displacement");

            // Old A6 should be saved on stack
            uint savedA6 = _bus.ReadMemory32(a6);
            Assert.That(savedA6, Is.EqualTo(0xABCD0000u), "Old A6 should be saved on stack");
        }

        [Test]
        public void UNLK_RestoresStackFrame()
        {
            // Set up a frame: A6 points to frame, (A6) = old A6 value
            RegisterAccess.WriteA(ref _cpu.State, 6, 0x00FF00);
            _bus.WriteLong(0x00FF00, 0xBEEF0000); // old A6

            // UNLK A6 = 0x4E5E
            Execute(0x4E5E);

            Assert.That(RegisterAccess.ReadA(ref _cpu.State, 6), Is.EqualTo(0xBEEF0000u),
                "A6 should be restored from stack");
            Assert.That(_cpu.State.SSP, Is.EqualTo(0x00FF04u),
                "SP should be old SP + 4 (after pop)");
        }

        // ================================================================
        // MOVE to/from SR/CCR
        // ================================================================

        [Test]
        public void MOVE_ToCCR_SetsFlags()
        {
            // MOVE.W D0, CCR = 0x44C0 + source EA (D0 = mode 000, reg 000)
            _cpu.State.D0 = 0x001F; // All CCR bits set (XNZVC)
            Execute(0x44C0);

            Assert.That((_cpu.State.XFlag & 0x100) != 0, Is.True, "X should be set");
            Assert.That((_cpu.State.NFlag & 0x80) != 0, Is.True, "N should be set");
            Assert.That(_cpu.State.NotZFlag, Is.EqualTo(0), "Z should be set");
            Assert.That((_cpu.State.VFlag & 0x80) != 0, Is.True, "V should be set");
            Assert.That((_cpu.State.CFlag & 0x100) != 0, Is.True, "C should be set");
        }

        [Test]
        public void MOVE_FromSR_ReadsSR()
        {
            // MOVE SR, D0 = 0x40C0
            _cpu.State.InterruptMask = 5;
            _cpu.State.SupervisorFlag = 1;
            _cpu.State.NFlag = 0x80;
            _cpu.State.CFlag = 0x100;

            Execute(0x40C0);

            ushort expected = SRHelpers.GetSR(ref _cpu.State);
            // D0 should contain the SR
            Assert.That(_cpu.State.D0 & 0xFFFF, Is.EqualTo((uint)expected));
        }

        [Test]
        public void MOVE_ToSR_RequiresSupervisor()
        {
            // Switch to user mode
            _cpu.State.SupervisorFlag = 0;
            _cpu.State.USP = 0x8000;

            // MOVE D0, SR = 0x46C0 — should cause privilege violation
            _bus.WriteWord(_cpu.State.PC, 0x46C0);
            _bus.WriteLong(0x20, 0x00003000); // Privilege violation vector

            int cycles = _cpu.ExecuteOneSafe();
            // Should have taken the privilege violation exception
            Assert.That(cycles, Is.GreaterThan(0));
        }

        // ================================================================
        // MOVEP — Move Peripheral
        // ================================================================

        [Test]
        public void MOVEP_Word_RegToMem_WritesAlternateBytes()
        {
            // MOVEP.W D0, 0(A0) = 0x0188 + ext word 0x0000
            _cpu.State.D0 = 0x0000AABB;
            _cpu.State.A0 = 0x3000;

            Execute(0x0188, 0x0000); // MOVEP.W D0, 0(A0)

            Assert.That(_bus.ReadMemory(0x3000), Is.EqualTo(0xAA), "High byte at addr");
            Assert.That(_bus.ReadMemory(0x3002), Is.EqualTo(0xBB), "Low byte at addr+2");
            // Bytes in between should be untouched
            Assert.That(_bus.ReadMemory(0x3001), Is.EqualTo(0x00), "Odd address should be untouched");
        }

        [Test]
        public void MOVEP_Word_MemToReg_ReadsAlternateBytes()
        {
            // MOVEP.W 0(A0), D0 = 0x0108 + ext word 0x0000
            _bus.WriteMemory(0x3000, 0xCC);
            _bus.WriteMemory(0x3002, 0xDD);
            _cpu.State.A0 = 0x3000;
            _cpu.State.D0 = 0xFFFF0000;

            Execute(0x0108, 0x0000); // MOVEP.W 0(A0), D0

            Assert.That(_cpu.State.D0, Is.EqualTo(0xFFFFCCDDu), "Should read CC,DD into low word");
        }

        // ================================================================
        // MOVEM — Move Multiple
        // ================================================================

        [Test]
        public void MOVEM_Word_RegToMem_SavesRegisters()
        {
            // MOVEM.W D0-D2, (A0) = 0x4890 (addr reg indirect is 010, reg=0)
            // Wait, let me construct this properly.
            // MOVEM.W registers, (A0) = 0100 1000 10 010 000 = 0x4890
            // Register list follows: D0+D1+D2 = 0x0007

            _cpu.State.D0 = 0x00001111;
            _cpu.State.D1 = 0x00002222;
            _cpu.State.D2 = 0x00003333;
            _cpu.State.A0 = 0x4000;

            Execute(0x4890, 0x0007); // MOVEM.W D0-D2, (A0)

            Assert.That(_bus.ReadMemory16(0x4000), Is.EqualTo((ushort)0x1111));
            Assert.That(_bus.ReadMemory16(0x4002), Is.EqualTo((ushort)0x2222));
            Assert.That(_bus.ReadMemory16(0x4004), Is.EqualTo((ushort)0x3333));
        }

        [Test]
        public void MOVEM_Word_MemToReg_RestoresRegisters()
        {
            // MOVEM.W (A0), D0-D2 = 0100 1100 10 010 000 = 0x4C90
            // Register list: D0+D1+D2 = 0x0007
            _bus.WriteWord(0x4000, 0x1111);
            _bus.WriteWord(0x4002, 0x2222);
            _bus.WriteWord(0x4004, 0x3333);
            _cpu.State.A0 = 0x4000;

            Execute(0x4C90, 0x0007);

            // Word values should be sign-extended to 32 bits
            Assert.That(_cpu.State.D0, Is.EqualTo(0x00001111u));
            Assert.That(_cpu.State.D1, Is.EqualTo(0x00002222u));
            Assert.That(_cpu.State.D2, Is.EqualTo(0x00003333u));
        }

        // ================================================================
        // MOVE to/from USP
        // ================================================================

        [Test]
        public void MOVE_ToUSP_InSupervisorMode()
        {
            // MOVE A0, USP = 0x4E60
            _cpu.State.A0 = 0x12340000;
            Execute(0x4E60);
            Assert.That(_cpu.State.USP, Is.EqualTo(0x12340000u));
        }

        [Test]
        public void MOVE_FromUSP_InSupervisorMode()
        {
            // MOVE USP, A0 = 0x4E68
            _cpu.State.USP = 0x56780000;
            Execute(0x4E68);
            Assert.That(_cpu.State.A0, Is.EqualTo(0x56780000u));
        }

        // ================================================================
        // Negative tests — prove instructions are actually dispatched
        // ================================================================

        [Test]
        public void Negative_IllegalOpcode_StillThrows()
        {
            // 0x4AFC is the explicit ILLEGAL opcode — should still throw
            _bus.WriteWord(_cpu.State.PC, 0x4AFC);
            _bus.WriteLong(0x10, 0x00002000); // Illegal instruction handler
            int cycles = _cpu.ExecuteOneSafe();

            // Should have vectored to the illegal instruction handler
            Assert.That(_cpu.State.PC, Is.EqualTo(0x2000u),
                "ILLEGAL should vector to exception handler");
        }

        [Test]
        public void Negative_UndefinedOpcode_CausesException()
        {
            // 0xA000 is an A-line exception — should trap
            _bus.WriteWord(_cpu.State.PC, 0xA000);
            _bus.WriteLong(0x28, 0x00003000); // Line-A vector (vector 10 = offset 0x28)
            int cycles = _cpu.ExecuteOneSafe();

            Assert.That(cycles, Is.GreaterThan(0), "Exception should consume cycles");
        }

        [Test]
        public void Negative_CycleCount_IsNonZero()
        {
            // Every instruction must consume at least some cycles
            int cycles = Execute(0x4E71); // NOP
#if CYCLE_ACCURATE
            Assert.That(cycles, Is.GreaterThanOrEqualTo(4),
                "NOP must consume at least 4 cycles");
#else
            Assert.That(cycles, Is.GreaterThan(0),
                "NOP must return non-zero in fast mode");
#endif

            cycles = Execute(0x7042); // MOVEQ #0x42, D0
#if CYCLE_ACCURATE
            Assert.That(cycles, Is.GreaterThanOrEqualTo(4),
                "MOVEQ must consume at least 4 cycles");
#else
            Assert.That(cycles, Is.GreaterThan(0),
                "MOVEQ must return non-zero in fast mode");
#endif
        }

        [Test]
        public void Negative_PC_Advances_ForAllInstructions()
        {
            uint pc1 = _cpu.State.PC;
            Execute(0x4E71); // NOP (2 bytes)
            uint pc2 = _cpu.State.PC;
            Assert.That(pc2, Is.GreaterThan(pc1), "PC must advance after NOP");

            Execute(0x7042); // MOVEQ #0x42, D0 (2 bytes)
            uint pc3 = _cpu.State.PC;
            Assert.That(pc3, Is.GreaterThan(pc2), "PC must advance after MOVEQ");

            Execute(0x303C, 0x1234); // MOVE.W #$1234, D0 (4 bytes)
            uint pc4 = _cpu.State.PC;
            Assert.That(pc4, Is.GreaterThan(pc3), "PC must advance after MOVE.W #imm");
            Assert.That(pc4 - pc3, Is.EqualTo(4u), "MOVE.W #imm should advance PC by 4");
        }

        // ================================================================
        // ADD — Add Binary
        // ================================================================

        [Test]
        public void ADD_Byte_EaToReg_CorrectResult()
        {
            // ADD.B D1, D0 → D0 = D0.b + D1.b
            // Encoding: 1101 000 000 000 001 = 0xD001 (ADD.B D1, D0)
            _cpu.State.D0 = 0xFF000030; // D0.b = 0x30
            _cpu.State.D1 = 0x00000012;

            Execute(0xD001);

            Assert.That(_cpu.State.D0 & 0xFF, Is.EqualTo(0x42u), "0x30 + 0x12 = 0x42");
            Assert.That(_cpu.State.D0 & 0xFF000000, Is.EqualTo(0xFF000000u), "Upper bytes preserved");
        }

        [Test]
        public void ADD_Word_EaToReg_WithCarry()
        {
            // ADD.W D1, D0: 1101 000 001 000 001 = 0xD041
            _cpu.State.D0 = 0x0000FFFF;
            _cpu.State.D1 = 0x00000001;

            Execute(0xD041);

            Assert.That(_cpu.State.D0 & 0xFFFF, Is.EqualTo(0x0000u), "0xFFFF + 1 = 0x0000 (word)");
            Assert.That((_cpu.State.CFlag & 0x100) != 0, Is.True, "Carry should be set");
            Assert.That((_cpu.State.XFlag & 0x100) != 0, Is.True, "X should be set (same as C for ADD)");
            Assert.That(_cpu.State.NotZFlag, Is.EqualTo(0), "Z should be set for zero result");
        }

        [Test]
        public void ADD_Long_EaToReg_Overflow()
        {
            // ADD.L D1, D0: 1101 000 010 000 001 = 0xD081
            _cpu.State.D0 = 0x7FFFFFFF;
            _cpu.State.D1 = 0x00000001;

            Execute(0xD081);

            Assert.That(_cpu.State.D0, Is.EqualTo(0x80000000u), "0x7FFFFFFF + 1 = 0x80000000");
            Assert.That((_cpu.State.VFlag & 0x80) != 0, Is.True, "V should be set (positive overflow)");
            Assert.That((_cpu.State.NFlag & 0x80) != 0, Is.True, "N should be set (negative result)");
        }

        [Test]
        public void ADD_Negative_ActuallyChangesRegister()
        {
            _cpu.State.D0 = 0;
            _cpu.State.D1 = 0x42;
            Execute(0xD001); // ADD.B D1, D0
            Assert.That(_cpu.State.D0 & 0xFF, Is.Not.EqualTo(0u), "ADD must change D0");
        }

        // ================================================================
        // ADDA — Add Address
        // ================================================================

        [Test]
        public void ADDA_Word_SignExtends()
        {
            // ADDA.W D0, A0: 1101 000 011 000 000 = 0xD0C0
            _cpu.State.D0 = 0x0000FFF0; // -16 as signed word
            _cpu.State.A0 = 0x00001000;

            Execute(0xD0C0);

            // -16 sign-extended to 0xFFFFFFF0, added to 0x1000 = 0x0FF0
            Assert.That(_cpu.State.A0, Is.EqualTo(0x00000FF0u), "ADDA.W should sign-extend word");
        }

        [Test]
        public void ADDA_Long_NoFlags()
        {
            // ADDA.L D0, A0: 1101 000 111 000 000 = 0xD1C0
            _cpu.State.D0 = 0xFFFFFFFF;
            _cpu.State.A0 = 0x00000002;
            _cpu.State.CFlag = 0;
            _cpu.State.NFlag = 0;

            Execute(0xD1C0);

            Assert.That(_cpu.State.A0, Is.EqualTo(0x00000001u), "0x2 + 0xFFFFFFFF = 0x1 (wrap)");
            Assert.That(_cpu.State.CFlag, Is.EqualTo(0), "ADDA must not affect C");
        }

        // ================================================================
        // ADDI — Add Immediate
        // ================================================================

        [Test]
        public void ADDI_Byte_ToDataReg()
        {
            // ADDI.B #$42, D0: 0000 0110 00 000 000 = 0x0600, ext = 0x0042
            _cpu.State.D0 = 0xFF000010;

            Execute(0x0600, 0x0042);

            Assert.That(_cpu.State.D0 & 0xFF, Is.EqualTo(0x52u), "0x10 + 0x42 = 0x52");
            Assert.That(_cpu.State.D0 & 0xFF000000, Is.EqualTo(0xFF000000u), "Upper bytes preserved");
        }

        [Test]
        public void ADDI_Word_SetsFlags()
        {
            // ADDI.W #$8000, D0: 0x0640, ext = 0x8000
            _cpu.State.D0 = 0x00008000;

            Execute(0x0640, 0x8000);

            Assert.That(_cpu.State.D0 & 0xFFFF, Is.EqualTo(0x0000u), "0x8000 + 0x8000 = 0x0000 (word)");
            Assert.That((_cpu.State.CFlag & 0x100) != 0, Is.True, "C should be set");
            Assert.That((_cpu.State.VFlag & 0x80) != 0, Is.True, "V should be set (neg + neg = pos)");
        }

        // ================================================================
        // ADDQ — Add Quick
        // ================================================================

        [Test]
        public void ADDQ_Byte_Data1To8()
        {
            // ADDQ.B #3, D0: 0101 011 0 00 000 000 = 0x5600
            _cpu.State.D0 = 0x000000FD;

            Execute(0x5600);

            Assert.That(_cpu.State.D0 & 0xFF, Is.EqualTo(0x00u), "0xFD + 3 = 0x00 (byte wrap)");
            Assert.That((_cpu.State.CFlag & 0x100) != 0, Is.True, "C should be set (carry)");
        }

        [Test]
        public void ADDQ_Word_ToAddrReg_NoFlags()
        {
            // ADDQ.W #1, A0: 0101 001 0 01 001 000 = 0x5248
            _cpu.State.A0 = 0x00001000;
            _cpu.State.CFlag = 0x100; // pre-set
            _cpu.State.NFlag = 0x80;

            Execute(0x5248);

            Assert.That(_cpu.State.A0, Is.EqualTo(0x00001001u), "A0 should be incremented by 1");
            Assert.That((_cpu.State.CFlag & 0x100) != 0, Is.True, "ADDQ An must not change flags");
            Assert.That((_cpu.State.NFlag & 0x80) != 0, Is.True, "ADDQ An must not change flags");
        }

        [Test]
        public void ADDQ_Long_Data8()
        {
            // ADDQ.L #8, D0: data=0 encodes as 8. 0101 000 0 10 000 000 = 0x5080
            _cpu.State.D0 = 0x00000010;

            Execute(0x5080);

            Assert.That(_cpu.State.D0, Is.EqualTo(0x00000018u), "D0 + 8 = 0x18");
        }

        // ================================================================
        // ADDX — Add Extended
        // ================================================================

        [Test]
        public void ADDX_Byte_RegisterToRegister()
        {
            // ADDX.B D1, D0: 1101 000 1 00 000 001 = 0xD101
            _cpu.State.D0 = 0x00000020;
            _cpu.State.D1 = 0x00000030;
            _cpu.State.XFlag = 0x100; // X set

            Execute(0xD101);

            Assert.That(_cpu.State.D0 & 0xFF, Is.EqualTo(0x51u), "0x20 + 0x30 + 1 = 0x51");
        }

        [Test]
        public void ADDX_ZeroResult_KeepsZClear()
        {
            // ADDX ORs into NotZFlag — if previous NotZFlag is non-zero, Z stays clear
            _cpu.State.D0 = 0;
            _cpu.State.D1 = 0;
            _cpu.State.XFlag = 0; // X clear
            _cpu.State.NotZFlag = 0x42; // Z is currently clear

            Execute(0xD101); // ADDX.B D1, D0

            Assert.That(_cpu.State.NotZFlag, Is.Not.EqualTo(0),
                "NotZFlag should remain non-zero (Z stays clear) because previous NotZFlag was non-zero");
        }

        // ================================================================
        // SUB — Subtract Binary
        // ================================================================

        [Test]
        public void SUB_Byte_EaToReg()
        {
            // SUB.B D1, D0: 1001 000 000 000 001 = 0x9001
            _cpu.State.D0 = 0x00000050;
            _cpu.State.D1 = 0x00000020;

            Execute(0x9001);

            Assert.That(_cpu.State.D0 & 0xFF, Is.EqualTo(0x30u), "0x50 - 0x20 = 0x30");
        }

        [Test]
        public void SUB_Word_WithBorrow()
        {
            // SUB.W D1, D0: 1001 000 001 000 001 = 0x9041
            _cpu.State.D0 = 0x00000000;
            _cpu.State.D1 = 0x00000001;

            Execute(0x9041);

            Assert.That(_cpu.State.D0 & 0xFFFF, Is.EqualTo(0xFFFFu), "0 - 1 = 0xFFFF (word)");
            Assert.That((_cpu.State.CFlag & 0x100) != 0, Is.True, "C should be set (borrow)");
            Assert.That((_cpu.State.NFlag & 0x80) != 0, Is.True, "N should be set (negative)");
        }

        [Test]
        public void SUB_Negative_ActuallyChangesRegister()
        {
            _cpu.State.D0 = 0x42;
            _cpu.State.D1 = 0x42;
            Execute(0x9001); // SUB.B D1, D0
            Assert.That(_cpu.State.D0 & 0xFF, Is.EqualTo(0u), "0x42 - 0x42 = 0");
            Assert.That(_cpu.State.NotZFlag, Is.EqualTo(0), "Z must be set for zero result");
        }

        // ================================================================
        // SUBA — Subtract Address
        // ================================================================

        [Test]
        public void SUBA_Word_SignExtends()
        {
            // SUBA.W D0, A0: 1001 000 011 000 000 = 0x90C0
            _cpu.State.D0 = 0x0000FFF0; // -16 signed word
            _cpu.State.A0 = 0x00001000;

            Execute(0x90C0);

            // sign-extend 0xFFF0 = 0xFFFFFFF0, A0 - 0xFFFFFFF0 = 0x1000 + 16 = 0x1010
            Assert.That(_cpu.State.A0, Is.EqualTo(0x00001010u));
        }

        // ================================================================
        // SUBI — Subtract Immediate
        // ================================================================

        [Test]
        public void SUBI_Word_SetsFlags()
        {
            // SUBI.W #$1234, D0: 0x0440, ext=0x1234
            _cpu.State.D0 = 0x00001234;

            Execute(0x0440, 0x1234);

            Assert.That(_cpu.State.D0 & 0xFFFF, Is.EqualTo(0x0000u), "0x1234 - 0x1234 = 0");
            Assert.That(_cpu.State.NotZFlag, Is.EqualTo(0), "Z should be set");
            Assert.That((_cpu.State.CFlag & 0x100), Is.EqualTo(0), "C should be clear (no borrow)");
        }

        // ================================================================
        // SUBQ — Subtract Quick
        // ================================================================

        [Test]
        public void SUBQ_Word_ToAddrReg_NoFlags()
        {
            // SUBQ.W #1, A0: 0101 001 1 01 001 000 = 0x5348
            _cpu.State.A0 = 0x00001000;

            Execute(0x5348);

            Assert.That(_cpu.State.A0, Is.EqualTo(0x00000FFFu), "A0 - 1 = 0xFFF");
        }

        // ================================================================
        // SUBX — Subtract Extended
        // ================================================================

        [Test]
        public void SUBX_Byte_RegisterToRegister()
        {
            // SUBX.B D1, D0: 1001 000 1 00 000 001 = 0x9101
            _cpu.State.D0 = 0x00000050;
            _cpu.State.D1 = 0x00000020;
            _cpu.State.XFlag = 0x100; // X set

            Execute(0x9101);

            Assert.That(_cpu.State.D0 & 0xFF, Is.EqualTo(0x2Fu), "0x50 - 0x20 - 1 = 0x2F");
        }

        // ================================================================
        // CMP — Compare
        // ================================================================

        [Test]
        public void CMP_Byte_Equal()
        {
            // CMP.B D1, D0: 1011 000 000 000 001 = 0xB001
            _cpu.State.D0 = 0x00000042;
            _cpu.State.D1 = 0x00000042;
            _cpu.State.XFlag = 0;

            Execute(0xB001);

            Assert.That(_cpu.State.NotZFlag, Is.EqualTo(0), "Z should be set (equal)");
            Assert.That((_cpu.State.CFlag & 0x100), Is.EqualTo(0), "C should be clear");
            Assert.That((_cpu.State.VFlag & 0x80), Is.EqualTo(0), "V should be clear");
            Assert.That(_cpu.State.XFlag, Is.EqualTo(0), "CMP must NOT affect X");
            // D0 must NOT change
            Assert.That(_cpu.State.D0, Is.EqualTo(0x00000042u), "CMP must not modify destination");
        }

        [Test]
        public void CMP_Word_LessThan()
        {
            // CMP.W D1, D0: 0xB041
            _cpu.State.D0 = 0x00000010;
            _cpu.State.D1 = 0x00000020;

            Execute(0xB041);

            Assert.That((_cpu.State.CFlag & 0x100) != 0, Is.True, "C should be set (D0 < D1)");
            Assert.That((_cpu.State.NFlag & 0x80) != 0, Is.True, "N should be set (negative result)");
        }

        [Test]
        public void CMP_Negative_DoesNotModifyDest()
        {
            _cpu.State.D0 = 0xDEAD;
            _cpu.State.D1 = 0xBEEF;
            Execute(0xB001); // CMP.B D1, D0
            Assert.That(_cpu.State.D0, Is.EqualTo(0xDEADu), "CMP must NEVER modify destination");
        }

        // ================================================================
        // CMPA — Compare Address
        // ================================================================

        [Test]
        public void CMPA_Word_SignExtends()
        {
            // CMPA.W D0, A0: 1011 000 011 000 000 = 0xB0C0
            _cpu.State.D0 = 0x0000FFFE; // -2 signed word
            _cpu.State.A0 = 0xFFFFFFFF; // -1

            Execute(0xB0C0);

            // -1 - (-2) = 1 → result is positive
            Assert.That(_cpu.State.NotZFlag, Is.Not.EqualTo(0), "Z should be clear (not equal)");
            Assert.That((_cpu.State.NFlag & 0x80), Is.EqualTo(0), "N should be clear (positive result)");
        }

        // ================================================================
        // CMPI — Compare Immediate
        // ================================================================

        [Test]
        public void CMPI_Byte_Equal()
        {
            // CMPI.B #$42, D0: 0x0C00, ext=0x0042
            _cpu.State.D0 = 0x00000042;

            Execute(0x0C00, 0x0042);

            Assert.That(_cpu.State.NotZFlag, Is.EqualTo(0), "Z should be set (equal)");
        }

        [Test]
        public void CMPI_Long_NotEqual()
        {
            // CMPI.L #$12345678, D0: 0x0C80, ext hi=0x1234, ext lo=0x5678
            _cpu.State.D0 = 0x12345679;

            uint pc = _cpu.State.PC;
            _bus.WriteWord(pc, 0x0C80);
            _bus.WriteWord(pc + 2, 0x1234);
            _bus.WriteWord(pc + 4, 0x5678);
            _cpu.ExecuteOneSafe();

            Assert.That(_cpu.State.NotZFlag, Is.Not.EqualTo(0), "Z should be clear (not equal)");
        }

        // ================================================================
        // CMPM — Compare Memory
        // ================================================================

        [Test]
        public void CMPM_Byte_PostIncrement()
        {
            // CMPM.B (A1)+, (A0)+: 1011 000 1 00 001 001 = 0xB109
            _bus.WriteMemory(0x2000, 0x42); // source (A1)
            _bus.WriteMemory(0x3000, 0x42); // dest (A0)
            _cpu.State.A0 = 0x3000;
            _cpu.State.A1 = 0x2000;

            Execute(0xB109);

            Assert.That(_cpu.State.NotZFlag, Is.EqualTo(0), "Z should be set (equal)");
            Assert.That(_cpu.State.A0, Is.EqualTo(0x3001u), "A0 should be incremented");
            Assert.That(_cpu.State.A1, Is.EqualTo(0x2001u), "A1 should be incremented");
        }

        // ================================================================
        // NEG — Negate
        // ================================================================

        [Test]
        public void NEG_Byte_Negate()
        {
            // NEG.B D0: 0100 0100 00 000 000 = 0x4400
            _cpu.State.D0 = 0xFF000001;

            Execute(0x4400);

            Assert.That(_cpu.State.D0 & 0xFF, Is.EqualTo(0xFFu), "0 - 1 = 0xFF (byte)");
            Assert.That(_cpu.State.D0 & 0xFF000000, Is.EqualTo(0xFF000000u), "Upper bytes preserved");
            Assert.That((_cpu.State.CFlag & 0x100) != 0, Is.True, "C set (non-zero source)");
            Assert.That((_cpu.State.NFlag & 0x80) != 0, Is.True, "N set (0xFF has bit 7)");
        }

        [Test]
        public void NEG_Word_Zero()
        {
            // NEG.W D0: 0x4440
            _cpu.State.D0 = 0x00000000;

            Execute(0x4440);

            Assert.That(_cpu.State.D0 & 0xFFFF, Is.EqualTo(0x0000u), "0 - 0 = 0");
            Assert.That(_cpu.State.NotZFlag, Is.EqualTo(0), "Z should be set");
            Assert.That((_cpu.State.CFlag & 0x100), Is.EqualTo(0), "C should be clear (no borrow from zero)");
        }

        // ================================================================
        // NEGX — Negate with Extend
        // ================================================================

        [Test]
        public void NEGX_Byte_WithExtend()
        {
            // NEGX.B D0: 0100 0000 00 000 000 = 0x4000
            _cpu.State.D0 = 0x00000001;
            _cpu.State.XFlag = 0x100; // X set

            Execute(0x4000);

            Assert.That(_cpu.State.D0 & 0xFF, Is.EqualTo(0xFEu), "0 - 1 - 1 = 0xFE");
        }

        // ================================================================
        // MULU — Unsigned Multiply
        // ================================================================

        [Test]
        public void MULU_BasicMultiply()
        {
            // MULU.W D1, D0: 1100 000 011 000 001 = 0xC0C1
            _cpu.State.D0 = 0x00000064; // 100
            _cpu.State.D1 = 0x000000C8; // 200

            Execute(0xC0C1);

            Assert.That(_cpu.State.D0, Is.EqualTo(0x00004E20u), "100 * 200 = 20000 (0x4E20)");
            Assert.That((_cpu.State.NFlag & 0x80), Is.EqualTo(0), "N should be clear");
            Assert.That(_cpu.State.NotZFlag, Is.Not.EqualTo(0), "Z should be clear");
            Assert.That((_cpu.State.VFlag & 0x80), Is.EqualTo(0), "V always clear for MUL");
            Assert.That((_cpu.State.CFlag & 0x100), Is.EqualTo(0), "C always clear for MUL");
        }

        [Test]
        public void MULU_LargeResult()
        {
            // MULU: 0xFFFF * 0xFFFF = 0xFFFE0001
            _cpu.State.D0 = 0x0000FFFF;
            _cpu.State.D1 = 0x0000FFFF;

            Execute(0xC0C1);

            Assert.That(_cpu.State.D0, Is.EqualTo(0xFFFE0001u));
            Assert.That((_cpu.State.NFlag & 0x80) != 0, Is.True, "N should be set (bit 31 set)");
        }

        [Test]
        public void MULU_Zero()
        {
            _cpu.State.D0 = 0x0000FFFF;
            _cpu.State.D1 = 0x00000000;

            Execute(0xC0C1);

            Assert.That(_cpu.State.D0, Is.EqualTo(0u));
            Assert.That(_cpu.State.NotZFlag, Is.EqualTo(0), "Z should be set for zero result");
        }

        // ================================================================
        // MULS — Signed Multiply
        // ================================================================

        [Test]
        public void MULS_SignedMultiply()
        {
            // MULS.W D1, D0: 1100 000 111 000 001 = 0xC1C1
            _cpu.State.D0 = 0x0000000A; // 10
            _cpu.State.D1 = 0x0000FFFC; // -4 (signed word)

            Execute(0xC1C1);

            Assert.That(_cpu.State.D0, Is.EqualTo(0xFFFFFFD8u), "-40 (0xFFFFFFD8)");
            Assert.That((_cpu.State.NFlag & 0x80) != 0, Is.True, "N should be set (negative result)");
        }

        [Test]
        public void MULS_Negative_ActuallyChangesRegister()
        {
            _cpu.State.D0 = 5;
            _cpu.State.D1 = 3;
            Execute(0xC1C1); // MULS.W D1, D0
            Assert.That(_cpu.State.D0, Is.EqualTo(15u), "5 * 3 = 15");
        }

        // ================================================================
        // DIVU — Unsigned Divide
        // ================================================================

        [Test]
        public void DIVU_BasicDivide()
        {
            // DIVU.W D1, D0: 1000 000 011 000 001 = 0x80C1
            _cpu.State.D0 = 0x00001000; // 4096
            _cpu.State.D1 = 0x00000010; // 16

            Execute(0x80C1);

            uint quotient = _cpu.State.D0 & 0xFFFF;
            uint remainder = (_cpu.State.D0 >> 16) & 0xFFFF;
            Assert.That(quotient, Is.EqualTo(0x0100u), "4096 / 16 = 256");
            Assert.That(remainder, Is.EqualTo(0u), "4096 % 16 = 0");
        }

        [Test]
        public void DIVU_WithRemainder()
        {
            _cpu.State.D0 = 0x0000000B; // 11
            _cpu.State.D1 = 0x00000003; // 3

            Execute(0x80C1);

            Assert.That(_cpu.State.D0 & 0xFFFF, Is.EqualTo(3u), "11 / 3 = 3");
            Assert.That((_cpu.State.D0 >> 16) & 0xFFFF, Is.EqualTo(2u), "11 % 3 = 2");
        }

        [Test]
        public void DIVU_DivideByZero_Traps()
        {
            _cpu.State.D0 = 0x00000042;
            _cpu.State.D1 = 0x00000000;

            _bus.WriteLong(0x14, 0x00004000); // Divide by zero vector (vector 5 = offset 0x14)
            _bus.WriteWord(_cpu.State.PC, 0x80C1); // DIVU.W D1, D0

            _cpu.ExecuteOneSafe();

            Assert.That(_cpu.State.PC, Is.EqualTo(0x4000u), "Should vector to divide-by-zero handler");
        }

        [Test]
        public void DIVU_Overflow_SetsV()
        {
            // 0x10000 / 1 = 0x10000 (doesn't fit in 16-bit quotient)
            _cpu.State.D0 = 0x00010000;
            _cpu.State.D1 = 0x00000001;

            Execute(0x80C1);

            Assert.That((_cpu.State.VFlag & 0x80) != 0, Is.True, "V should be set on overflow");
            Assert.That(_cpu.State.D0, Is.EqualTo(0x00010000u), "D0 should be unchanged on overflow");
        }

        // ================================================================
        // DIVS — Signed Divide
        // ================================================================

        [Test]
        public void DIVS_SignedDivide()
        {
            // DIVS.W D1, D0: 1000 000 111 000 001 = 0x81C1
            _cpu.State.D0 = 0xFFFFFFE2; // -30
            _cpu.State.D1 = 0x00000007; // 7

            Execute(0x81C1);

            int quotient = (short)(ushort)(_cpu.State.D0 & 0xFFFF);
            int remainder = (short)(ushort)((_cpu.State.D0 >> 16) & 0xFFFF);
            Assert.That(quotient, Is.EqualTo(-4), "-30 / 7 = -4");
            Assert.That(remainder, Is.EqualTo(-2), "-30 % 7 = -2");
        }

        [Test]
        public void DIVS_SpecialCase_MinInt_DivNeg1()
        {
            // 0x80000000 / -1: quotient is 0x80000000 which overflows signed 16-bit.
            // Per Motorola PRM: overflow — register unchanged, V set.
            _cpu.State.D0 = 0x80000000;
            _cpu.State.D1 = 0x0000FFFF; // -1 as signed word

            Execute(0x81C1);

            Assert.That(_cpu.State.D0, Is.EqualTo(0x80000000u),
                "DIVS overflow: register unchanged per Motorola PRM");
            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x02, Is.Not.EqualTo(0), "V flag should be set on overflow");
        }

        [Test]
        public void DIVS_DivideByZero_Traps()
        {
            _cpu.State.D0 = 0x00000042;
            _cpu.State.D1 = 0x00000000;

            _bus.WriteLong(0x14, 0x00004000);
            _bus.WriteWord(_cpu.State.PC, 0x81C1);

            _cpu.ExecuteOneSafe();

            Assert.That(_cpu.State.PC, Is.EqualTo(0x4000u), "Should vector to divide-by-zero handler");
        }

        // ================================================================
        // Negative tests — arithmetic instructions execute
        // ================================================================

        [Test]
        public void Negative_ADD_CyclesConsumed()
        {
            _cpu.State.D0 = 1;
            _cpu.State.D1 = 2;
            int cycles = Execute(0xD001); // ADD.B D1, D0
#if CYCLE_ACCURATE
            Assert.That(cycles, Is.GreaterThanOrEqualTo(4), "ADD.B must consume cycles");
#else
            Assert.That(cycles, Is.GreaterThan(0), "ADD.B must return non-zero in fast mode");
#endif
        }

        [Test]
        public void Negative_SUB_ResultIsCorrect()
        {
            _cpu.State.D0 = 0x100;
            _cpu.State.D1 = 0x050;
            Execute(0x9041); // SUB.W D1, D0
            Assert.That(_cpu.State.D0 & 0xFFFF, Is.EqualTo(0x00B0u), "0x100 - 0x50 = 0xB0");
        }

        [Test]
        public void Negative_CMP_FlagsActuallyChange()
        {
            _cpu.State.D0 = 0x00;
            _cpu.State.D1 = 0x42;
            _cpu.State.NotZFlag = 0; // Z currently set

            Execute(0xB001); // CMP.B D1, D0

            // 0x00 - 0x42 = non-zero result → Z should be cleared
            Assert.That(_cpu.State.NotZFlag, Is.Not.EqualTo(0), "CMP must change flags");
        }

        [Test]
        public void Negative_NEG_FlagsActuallyChange()
        {
            _cpu.State.D0 = 0x01;
            _cpu.State.CFlag = 0;

            Execute(0x4400); // NEG.B D0

            Assert.That((_cpu.State.CFlag & 0x100) != 0, Is.True, "NEG non-zero must set C");
        }

        // ================================================================
        // ValidEA Filtering — invalid EA opcodes dispatch to OpILLEGAL
        // ================================================================

        // Helper: verify that an opcode dispatches to the illegal instruction vector
        private void AssertIllegal(ushort opcode, string description)
        {
            // Reset PC to start position for each test
            _cpu.State.PC = 0x1000;
            Execute(opcode);
            Assert.That(_cpu.State.PC, Is.EqualTo(0x2000u),
                $"{description} (opcode 0x{opcode:X4}) should trap as illegal instruction");
        }

        [Test]
        public void ValidEA_CLR_Byte_AddressReg_IsIllegal()
        {
            // CLR.B A0 = 0x4200 | mode=001,reg=000 = 0x4208
            // CLR SourceEA = DataAlterable — excludes AddrReg
            _cpu.State.A0 = 0x12345678;
            AssertIllegal(0x4208, "CLR.B A0");
            Assert.That(_cpu.State.A0, Is.EqualTo(0x12345678u), "A0 should be unchanged");
        }

        [Test]
        public void ValidEA_CLR_Word_AddressReg_IsIllegal()
        {
            // CLR.W A1 = 0x4240 | mode=001,reg=001 = 0x4249
            AssertIllegal(0x4249, "CLR.W A1");
        }

        [Test]
        public void ValidEA_CLR_Byte_Immediate_IsIllegal()
        {
            // CLR.B #imm = 0x4200 | mode=111,reg=100 = 0x423C
            // DataAlterable excludes Immediate
            AssertIllegal(0x423C, "CLR.B #imm");
        }

        [Test]
        public void ValidEA_CLR_Byte_DataReg_IsValid()
        {
            // CLR.B D0 = 0x4200 — should NOT be illegal
            _cpu.State.D0 = 0xFF;
            Execute(0x4200);
            Assert.That(_cpu.State.PC, Is.Not.EqualTo(0x2000u), "CLR.B D0 should execute normally");
            Assert.That(_cpu.State.D0 & 0xFF, Is.EqualTo(0u), "CLR.B D0 should clear low byte");
        }

        [Test]
        public void ValidEA_LEA_DataRegDirect_IsIllegal()
        {
            // LEA D0,A0 = 0x41C0 | mode=000,reg=000 = 0x41C0
            // LEA SourceEA = Control — excludes DataReg
            AssertIllegal(0x41C0, "LEA D0,A0");
        }

        [Test]
        public void ValidEA_LEA_PostIncrement_IsIllegal()
        {
            // LEA (A0)+,A0 = 0x41C0 | mode=011,reg=000 = 0x41D8
            // Control excludes PostInc
            AssertIllegal(0x41D8, "LEA (A0)+,A0");
        }

        [Test]
        public void ValidEA_LEA_PreDecrement_IsIllegal()
        {
            // LEA -(A0),A0 = 0x41C0 | mode=100,reg=000 = 0x41E0
            // Control excludes PreDec
            AssertIllegal(0x41E0, "LEA -(A0),A0");
        }

        [Test]
        public void ValidEA_NEG_Byte_AddressReg_IsIllegal()
        {
            // NEG.B A0 = 0x4400 | mode=001,reg=000 = 0x4408
            // NEG SourceEA = DataAlterable — excludes AddrReg
            AssertIllegal(0x4408, "NEG.B A0");
        }

        [Test]
        public void ValidEA_ADD_Byte_AddressRegSource_IsIllegal()
        {
            // ADD.B A0,D0 = 0xD000 | mode=001,reg=000 = 0xD008
            // ADD.B SourceEA = Data — excludes AddrReg
            AssertIllegal(0xD008, "ADD.B A0,D0");
        }

        [Test]
        public void ValidEA_ADD_Word_AddressRegSource_IsValid()
        {
            // ADD.W A0,D0 = 0xD040 | mode=001,reg=000 = 0xD048
            // ADD.W SourceEA = All — includes AddrReg
            _cpu.State.A0 = 0x00001000;
            _cpu.State.D0 = 0x00000234;
            Execute(0xD048);
            Assert.That(_cpu.State.PC, Is.Not.EqualTo(0x2000u), "ADD.W A0,D0 should execute normally");
        }

        [Test]
        public void ValidEA_SUB_Byte_AddressRegSource_IsIllegal()
        {
            // SUB.B A0,D0 = 0x9000 | mode=001,reg=000 = 0x9008
            // SUB.B SourceEA = Data — excludes AddrReg
            AssertIllegal(0x9008, "SUB.B A0,D0");
        }

        [Test]
        public void ValidEA_CMP_Byte_AddressRegSource_IsIllegal()
        {
            // CMP.B A0,D0 = 0xB000 | mode=001,reg=000 = 0xB008
            // CMP.B SourceEA = Data — excludes AddrReg
            AssertIllegal(0xB008, "CMP.B A0,D0");
        }

        [Test]
        public void ValidEA_MOVE_Byte_AddressRegSource_IsIllegal()
        {
            // MOVE.B A0,D0 = 0x1000 | (dst:mode=000,reg=000)<<6 | src:mode=001,reg=000
            //              = 0x1000 | 0x0008 = 0x1008
            // MOVE.B SourceEA = Data — excludes AddrReg for byte size
            AssertIllegal(0x1008, "MOVE.B A0,D0");
        }

        [Test]
        public void ValidEA_MOVE_Word_AddressRegSource_IsValid()
        {
            // MOVE.W A0,D0 = 0x3000 | (dst:mode=000,reg=000)<<6 | src:mode=001,reg=000
            //              = 0x3000 | 0x0008 = 0x3008
            // MOVE.W SourceEA = All — includes AddrReg
            _cpu.State.A0 = 0x00001234;
            Execute(0x3008);
            Assert.That(_cpu.State.PC, Is.Not.EqualTo(0x2000u), "MOVE.W A0,D0 should execute normally");
            Assert.That(_cpu.State.D0 & 0xFFFF, Is.EqualTo(0x1234u), "MOVE.W A0,D0 should copy low word");
        }

        [Test]
        public void ValidEA_MOVE_Word_PCRelativeDest_IsIllegal()
        {
            // MOVE.W D0,(d16,PC) — dest PCDisp is NOT in Alterable
            // Dest: mode=7 (bits 8:6=111), reg=2 (bits 11:9=010)
            // Source: D0 mode=0, reg=0
            // Opcode: 0x3000 | (2<<9) | (7<<6) | 0 = 0x3000 | 0x0400 | 0x01C0 = 0x35C0
            AssertIllegal(0x35C0, "MOVE.W D0,(d16,PC)");
        }

        [Test]
        public void ValidEA_InvalidMode7Reg5_IsIllegal()
        {
            // ADD.W (mode7/reg5),D0 = 0xD040 | mode=111,reg=101 = 0xD07D
            // Mode 7, reg 5 is architecturally invalid — always illegal
            AssertIllegal(0xD07D, "ADD.W mode7/reg5");
        }

        [Test]
        public void ValidEA_InvalidMode7Reg6_IsIllegal()
        {
            // CMP.W (mode7/reg6),D0 = 0xB040 | mode=111,reg=110 = 0xB07E
            AssertIllegal(0xB07E, "CMP.W mode7/reg6");
        }

        [Test]
        public void ValidEA_InvalidMode7Reg7_IsIllegal()
        {
            // SUB.W (mode7/reg7),D0 = 0x9040 | mode=111,reg=111 = 0x907F
            AssertIllegal(0x907F, "SUB.W mode7/reg7");
        }

        // ========================================
        // BCD V-flag: 68000 regression tests
        // 68000 silicon computes V from MSB transitions.
        // These inputs are chosen to produce V=1 on 68000.
        // Ensures the 68020 V=0 fix doesn't break 68000 behavior.
        // ========================================

        [Test]
        public void ABCD_VFlag_Set_68000()
        {
            // ABCD D1,D0: src=0x38, dst=0x43 → BCD 0x81
            // Uncorrected sum = 0x7B (bit 7=0), result = 0x81 (bit 7=1) → V=1
            _cpu.State.D0 = 0x43;
            _cpu.State.D1 = 0x38;
            _cpu.State.XFlag = 0;
            _cpu.State.NotZFlag = 0;
            Execute(0xC101); // ABCD D1,D0
            Assert.That(_cpu.State.D0 & 0xFF, Is.EqualTo(0x81u), "ABCD 0x38+0x43=0x81");
            Assert.That((_cpu.State.VFlag & 0x80) != 0, Is.True, "68000 ABCD: V=1 (bit 7 transition 0→1)");
        }

        [Test]
        public void SBCD_VFlag_Set_68000()
        {
            // SBCD D1,D0: 0x10 - 0x90. The binary difference is 0x80, and the high digit borrowed.
            // The correction takes 0x60 off it: 0x20. Bit 7 went from 1 to 0, so V is set.
            _cpu.State.D0 = 0x10; // destination
            _cpu.State.D1 = 0x90; // source
            _cpu.State.XFlag = 0;
            _cpu.State.NotZFlag = 0;
            Execute(0x8101); // SBCD D1,D0
            Assert.That(_cpu.State.D0 & 0xFF, Is.EqualTo(0x20u), "SBCD 0x10-0x90=0x20 (borrow)");
            Assert.That((_cpu.State.VFlag & 0x80) != 0, Is.True, "68000 SBCD: V=1 (bit 7 transition 1→0)");
        }

        [Test]
        public void NBCD_VFlag_Set_68000()
        {
            // NBCD D0: 0 - 0x50. The binary difference is 0xB0, and the high digit borrowed.
            // The correction takes 0x60 off it: 0x50. Bit 7 went from 1 to 0, so V is set.
            _cpu.State.D0 = 0x50;
            _cpu.State.XFlag = 0;
            _cpu.State.NotZFlag = 0;
            Execute(0x4800); // NBCD D0
            Assert.That(_cpu.State.D0 & 0xFF, Is.EqualTo(0x50u), "NBCD 0-0x50=0x50 (borrow)");
            Assert.That((_cpu.State.VFlag & 0x80) != 0, Is.True, "68000 NBCD: V=1 (bit 7 transition 1→0)");
        }

        /// <summary>
        /// Every pair of two-digit decimal numbers, with and without extend, gives the decimal difference
        /// modulo 100, and a borrow in C and X (M68000 Programmer's Reference Manual, SBCD and NBCD).
        /// </summary>
        [Test]
        public void SBCD_And_NBCD_AllDecimalNumbers_GiveTheDecimalDifference()
        {
            Execute(0x8101);   // once, so the processor has started
            for (int extend = 0; extend < 2; extend++)
            {
                for (int d = 0; d < 100; d++)
                {
                    for (int s = 0; s < 100; s++)
                    {
                        CheckDecimalSubtract(0x8101, d, s, d - s - extend, extend);   // SBCD D1,D0
                    }
                    CheckDecimalSubtract(0x4800, d, 0, -d - extend, extend);          // NBCD D0
                }
            }
        }

        private void CheckDecimalSubtract(ushort opcode, int d0, int d1, int difference, int extend)
        {
            uint expected = Bcd((difference + 200) % 100);
            _cpu.State.PC = 0x1000;
            _cpu.State.D0 = Bcd(d0);
            _cpu.State.D1 = Bcd(d1);
            _cpu.State.XFlag = extend << 8;
            _cpu.State.NotZFlag = 0;
            Execute(opcode);
            if (_cpu.State.D0 != expected || (_cpu.State.CFlag != 0) != (difference < 0)
                || (_cpu.State.XFlag != 0) != (difference < 0) || (_cpu.State.NotZFlag != 0) != (expected != 0))
            {
                Assert.Fail($"opcode {opcode:X4}: D0={d0} D1={d1} X={extend} gave {_cpu.State.D0:X2}, C={_cpu.State.CFlag}, "
                    + $"X={_cpu.State.XFlag}, not-zero={_cpu.State.NotZFlag}; expected {expected:X2}");
            }
        }

        private static uint Bcd(int number) => (uint)(((number / 10) << 4) | (number % 10));
    }
}
