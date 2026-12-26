// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Tests for 68010-specific instructions (MOVEC, RTD, BKPT)
    /// and 68010 exception frame differences (Format 0, MOVE from SR privilege).
    /// </summary>
    [TestFixture]
    [Timeout(5000)]
    public class Instruction68010Tests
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

            // Exception vectors
            _bus.WriteLong(0x000010, 0x00002000); // Illegal instruction handler
            _bus.WriteLong(0x000020, 0x00003000); // Privilege violation handler

            _cpu = new MC68KCpu(_bus, CpuLevel.M68010);
            _cpu.Reset();
        }

        private int Execute(ushort opcode)
        {
            _bus.WriteWord(_cpu.State.PC, opcode);
            return _cpu.ExecuteOneSafe();
        }

        private int Execute(ushort opcode, ushort ext1)
        {
            uint pc = _cpu.State.PC;
            _bus.WriteWord(pc, opcode);
            _bus.WriteWord(pc + 2, ext1);
            return _cpu.ExecuteOneSafe();
        }

        // ================================================================
        // MOVEC — Move Control Register
        // ================================================================

        [Test]
        public void MOVEC_WriteVBR()
        {
            // MOVEC D0,VBR: 0x4E7B + ext (D0=0, VBR=0x801) = 0x0801
            _cpu.State.D0 = 0x00FF0000;
            Execute(0x4E7B, 0x0801);
            Assert.That(_cpu.State.VBR, Is.EqualTo(0x00FF0000u));
        }

        [Test]
        public void MOVEC_ReadVBR()
        {
            // MOVEC VBR,D1: 0x4E7A + ext (D1=1, VBR=0x801) = 0x1801
            _cpu.State.VBR = 0x12340000;
            Execute(0x4E7A, 0x1801);
            Assert.That(_cpu.State.D1, Is.EqualTo(0x12340000u));
        }

        [Test]
        public void MOVEC_WriteSFC_MaskedTo3Bits()
        {
            // MOVEC D0,SFC: 0x4E7B + ext (D0=0, SFC=0x000) = 0x0000
            _cpu.State.D0 = 0xFFFFFFFF;
            Execute(0x4E7B, 0x0000);
            Assert.That(_cpu.State.SFC, Is.EqualTo(7u), "SFC should be masked to 3 bits");
        }

        [Test]
        public void MOVEC_WriteDFC_MaskedTo3Bits()
        {
            // MOVEC D2,DFC: 0x4E7B + ext (D2=2, DFC=0x001) = 0x2001
            _cpu.State.D2 = 0x00000005;
            Execute(0x4E7B, 0x2001);
            Assert.That(_cpu.State.DFC, Is.EqualTo(5u));
        }

        [Test]
        public void MOVEC_ReadSFC()
        {
            // MOVEC SFC,D3: 0x4E7A + ext (D3=3, SFC=0x000) = 0x3000
            _cpu.State.SFC = 5;
            Execute(0x4E7A, 0x3000);
            Assert.That(_cpu.State.D3, Is.EqualTo(5u));
        }

        [Test]
        public void MOVEC_WriteUSP()
        {
            // MOVEC A0,USP: 0x4E7B + ext (A0=8, USP=0x800) = 0x8800
            _cpu.State.A0 = 0x00ABCDEF;
            Execute(0x4E7B, 0x8800);
            Assert.That(_cpu.State.USP, Is.EqualTo(0x00ABCDEFu));
        }

        [Test]
        public void MOVEC_ReadUSP()
        {
            // MOVEC USP,A1: 0x4E7A + ext (A1=9, USP=0x800) = 0x9800
            _cpu.State.USP = 0x00123456;
            Execute(0x4E7A, 0x9800);
            Assert.That(_cpu.State.A1, Is.EqualTo(0x00123456u));
        }

        [Test]
        public void MOVEC_PrivilegeViolation_InUserMode()
        {
            // Switch to user mode
            _cpu.State.SupervisorFlag = 0;
            _cpu.State.USP = 0x00020000;
            RegisterAccess.WriteA(ref _cpu.State, 7, 0x00020000);

            uint pcBefore = _cpu.State.PC;
            Execute(0x4E7B, 0x0801); // MOVEC D0,VBR

            // Should have vectored to privilege violation handler
            Assert.That(_cpu.State.PC, Is.EqualTo(0x00003000u),
                "MOVEC in user mode should trigger privilege violation");
        }

        [Test]
        public void MOVEC_InvalidCR_IllegalInstruction()
        {
            // MOVEC D0,cr=0x999: invalid control register
            // ext word: (D0=0, cr=0x999) = 0x0999
            Execute(0x4E7B, 0x0999);

            Assert.That(_cpu.State.PC, Is.EqualTo(0x00002000u),
                "Invalid control register should trigger illegal instruction");
        }

        [Test]
        public void MOVEC_CACR_IllegalOn68010()
        {
            // CACR (0x002) is 68020+ only — should be illegal on 68010
            Execute(0x4E7A, 0x0002); // MOVEC CACR,D0

            Assert.That(_cpu.State.PC, Is.EqualTo(0x00002000u),
                "CACR access on 68010 should trigger illegal instruction");
        }

        [Test]
        public void MOVEC_NoFlagsAffected()
        {
            _cpu.State.NFlag = 0x80;
            _cpu.State.NotZFlag = 1;
            _cpu.State.VFlag = 0x80;
            _cpu.State.CFlag = 0x100;
            _cpu.State.XFlag = 0x100;

            _cpu.State.D0 = 0x00100000;
            Execute(0x4E7B, 0x0801); // MOVEC D0,VBR

            Assert.That(_cpu.State.NFlag, Is.EqualTo(0x80), "N flag should be unchanged");
            Assert.That(_cpu.State.NotZFlag, Is.EqualTo(1), "Z flag should be unchanged");
            Assert.That(_cpu.State.VFlag, Is.EqualTo(0x80), "V flag should be unchanged");
            Assert.That(_cpu.State.CFlag, Is.EqualTo(0x100), "C flag should be unchanged");
            Assert.That(_cpu.State.XFlag, Is.EqualTo(0x100), "X flag should be unchanged");
        }

        // ================================================================
        // RTD — Return and Deallocate
        // ================================================================

        [Test]
        public void RTD_PopsPCAndAdjustsSP()
        {
            // Set up stack: push return address 0x00002000
            uint sp = RegisterAccess.ReadA(ref _cpu.State, 7);
            sp -= 4;
            _bus.WriteLong(sp, 0x00002000); // return address on stack
            RegisterAccess.WriteA(ref _cpu.State, 7, sp);

            // RTD #8: 0x4E74 + displacement 0x0008
            Execute(0x4E74, 0x0008);

            Assert.That(_cpu.State.PC, Is.EqualTo(0x00002000u), "RTD should set PC to popped value");
            // SP should be original - 4 (push) + 4 (pop) + 8 (displacement) = original + 8
            Assert.That(RegisterAccess.ReadA(ref _cpu.State, 7), Is.EqualTo(sp + 4 + 8));
        }

        [Test]
        public void RTD_NegativeDisplacement()
        {
            uint sp = RegisterAccess.ReadA(ref _cpu.State, 7);
            sp -= 4;
            _bus.WriteLong(sp, 0x00005000);
            RegisterAccess.WriteA(ref _cpu.State, 7, sp);

            // RTD #-4: 0x4E74 + displacement 0xFFFC
            Execute(0x4E74, 0xFFFC);

            Assert.That(_cpu.State.PC, Is.EqualTo(0x00005000u));
            // SP = sp + 4 (pop) + (-4) = sp
            Assert.That(RegisterAccess.ReadA(ref _cpu.State, 7), Is.EqualTo(sp));
        }

        // ================================================================
        // BKPT — Breakpoint
        // ================================================================

        [Test]
        public void BKPT_TriggersIllegalInstruction()
        {
            // BKPT #3: 0x484B
            Execute(0x484B);

            Assert.That(_cpu.State.PC, Is.EqualTo(0x00002000u),
                "BKPT should trigger illegal instruction exception");
        }

        // ================================================================
        // MOVE from SR — Privilege check on 68010+
        // ================================================================

        [Test]
        public void MOVE_FromSR_PrivilegedOn68010()
        {
            // Switch to user mode
            _cpu.State.SupervisorFlag = 0;
            _cpu.State.USP = 0x00020000;
            RegisterAccess.WriteA(ref _cpu.State, 7, 0x00020000);

            // MOVE SR,D0: 0x40C0
            Execute(0x40C0);

            Assert.That(_cpu.State.PC, Is.EqualTo(0x00003000u),
                "MOVE from SR should trigger privilege violation on 68010 in user mode");
        }

        [Test]
        public void MOVE_FromSR_AllowedInSupervisor68010()
        {
            // In supervisor mode (default after reset)
            _cpu.State.D0 = 0;
            Execute(0x40C0); // MOVE SR,D0

            // Should not trap — D0 should contain SR value
            Assert.That(_cpu.State.PC, Is.Not.EqualTo(0x00003000u),
                "MOVE from SR should work in supervisor mode on 68010");
            Assert.That(_cpu.State.D0, Is.Not.EqualTo(0u),
                "D0 should contain SR value (supervisor bit set at minimum)");
        }

        // ================================================================
        // MOVE from CCR — 68010+ only, unprivileged
        // ================================================================

        [Test]
        public void MOVE_FromCCR_WorksInUserMode()
        {
            // Set some CCR flags
            _cpu.State.NFlag = 0x80;       // N=1
            _cpu.State.NotZFlag = 0;       // Z=1
            _cpu.State.VFlag = 0;          // V=0
            _cpu.State.CFlag = 0x100;      // C=1
            _cpu.State.XFlag = 0x100;      // X=1

            // Switch to user mode
            _cpu.State.SupervisorFlag = 0;
            _cpu.State.USP = 0x00020000;
            RegisterAccess.WriteA(ref _cpu.State, 7, 0x00020000);

            // MOVE CCR,D0: 0x42C0
            Execute(0x42C0);

            // Should NOT trap — this is the unprivileged 68010+ instruction
            Assert.That(_cpu.State.PC, Is.Not.EqualTo(0x00003000u),
                "MOVE from CCR should NOT trigger privilege violation");

            // D0 should have CCR value (lower byte of SR: X=1,N=1,Z=1,V=0,C=1 = 0x1B)
            ushort expectedCCR = (ushort)(SRHelpers.GetSR(ref _cpu.State) & 0xFF);
            Assert.That(_cpu.State.D0 & 0xFFFF, Is.EqualTo((uint)expectedCCR),
                "D0 should contain CCR (lower byte of SR)");
        }

        // ================================================================
        // 68010 Exception Stack Frames
        // ================================================================

        [Test]
        public void ExceptionFrame_68010_Format0_HasFormatVectorWord()
        {
            // Execute an illegal instruction to trigger exception
            uint spBefore = RegisterAccess.ReadA(ref _cpu.State, 7);
            Execute(0x4AFC); // ILLEGAL opcode

            uint spAfter = RegisterAccess.ReadA(ref _cpu.State, 7);

            // 68010 Format 0 frame: SR (2) + PC (4) + Format/Vector word (2) = 8 bytes
            Assert.That(spBefore - spAfter, Is.EqualTo(8u),
                "68010 exception frame should be 8 bytes (Format 0)");

            // Read format/vector word (at SP+6, after SR and PC)
            ushort formatVector = _bus.ReadMemory16((spAfter + 6) & 0x00FFFFFF);
            int format = (formatVector >> 12) & 0xF;
            Assert.That(format, Is.EqualTo(0), "Format should be 0 for normal exception");

            // Vector offset = vector * 4; illegal instruction = vector 4 = offset 16
            int vectorOffset = formatVector & 0xFFF;
            Assert.That(vectorOffset, Is.EqualTo(4 * 4), "Vector offset should be 16 (vector 4 * 4)");
        }

        [Test]
        public void ExceptionFrame_68010_VBR_UsedForVectors()
        {
            // Set VBR to 0x00080000
            _cpu.State.VBR = 0x00080000;

            // Write illegal instruction handler at VBR + vector*4
            _bus.WriteLong(0x00080000 + 0x10, 0x00009000); // Illegal vector at VBR+0x10

            Execute(0x4AFC); // ILLEGAL opcode

            Assert.That(_cpu.State.PC, Is.EqualTo(0x00009000u),
                "68010 should use VBR for exception vectors");
        }

        [Test]
        public void ExceptionFrame_68010_RTE_PopsFormatWord()
        {
            // Build a Format 0 exception frame on the stack
            uint sp = RegisterAccess.ReadA(ref _cpu.State, 7);

            // Push Format 0 frame: format/vector word, PC, SR
            sp -= 2;
            _bus.WriteMemory16(sp & 0x00FFFFFF, 0x0000); // Format 0, vector 0
            sp -= 4;
            _bus.WriteMemory32(sp & 0x00FFFFFF, 0x00005000); // Return PC
            sp -= 2;
            _bus.WriteMemory16(sp & 0x00FFFFFF, 0x2700); // SR: supervisor, IPL=7

            RegisterAccess.WriteA(ref _cpu.State, 7, sp);

            // Execute RTE
            Execute(0x4E73);

            Assert.That(_cpu.State.PC, Is.EqualTo(0x00005000u), "RTE should restore PC");
            Assert.That(_cpu.State.SupervisorFlag, Is.Not.EqualTo(0), "RTE should restore supervisor mode");
            Assert.That(_cpu.State.InterruptMask, Is.EqualTo(7), "RTE should restore interrupt mask");
        }

        [Test]
        public void DispatchTable_68010_Inherits68000Instructions()
        {
            // A 68010 CPU should be able to execute basic 68000 instructions
            _cpu.State.D0 = 0;
            Execute(0x7042); // MOVEQ #$42,D0
            Assert.That(_cpu.State.D0, Is.EqualTo(0x42u),
                "68010 should execute MOVEQ (inherited from 68000)");
        }

        [Test]
        public void DispatchTable_68010_HasNewInstructions()
        {
            // MOVEC should be legal on 68010 (not trigger illegal instruction)
            _cpu.State.D0 = 0x00100000;
            uint pcBefore = _cpu.State.PC;
            Execute(0x4E7B, 0x0801); // MOVEC D0,VBR

            Assert.That(_cpu.State.VBR, Is.EqualTo(0x00100000u),
                "68010 should support MOVEC instruction");
            Assert.That(_cpu.State.PC, Is.Not.EqualTo(0x00002000u),
                "MOVEC should not trigger illegal instruction on 68010");
        }

        // ================================================================
        // MOVES — Move Address Space
        // ================================================================

        [Test]
        public void MOVES_WriteByteToMemory()
        {
            // MOVES.B D0,(A0): Write D0 byte to (A0) using DFC
            // Opcode: 0x0E10 (byte, mode=010, reg=0)
            // Ext word: D0=reg 0, dir=1 (to EA), A/D=0 → 0x0800
            _cpu.State.D0 = 0x000000AB;
            _cpu.State.A0 = 0x00004000;
            _cpu.State.DFC = 3; // CPU space

            Execute(0x0E10, 0x0800);

            Assert.That(_bus.ReadMemory(0x00004000), Is.EqualTo(0xAB));
        }

        [Test]
        public void MOVES_ReadWordFromMemory()
        {
            // MOVES.W (A1),D2: Read word from (A1) using SFC
            // Opcode: 0x0E51 (word, mode=010, reg=1)
            // Ext word: D2=reg 2, dir=0 (from EA), A/D=0 → 0x2000
            _bus.WriteMemory16(0x00005000, 0x1234);
            _cpu.State.A1 = 0x00005000;
            _cpu.State.SFC = 5;

            Execute(0x0E51, 0x2000);

            Assert.That(_cpu.State.D2 & 0xFFFF, Is.EqualTo(0x1234u));
        }

        [Test]
        public void MOVES_ReadToAddrReg_SignExtends()
        {
            // MOVES.W (A0),A2: Read word from (A0) and sign-extend to A2
            // Opcode: 0x0E50 (word, mode=010, reg=0)
            // Ext word: A2=reg 10 (A/D=1, reg=2), dir=0 → 0xA000
            _bus.WriteMemory16(0x00006000, 0xFF00); // Negative word
            _cpu.State.A0 = 0x00006000;
            _cpu.State.SFC = 1;

            Execute(0x0E50, 0xA000);

            Assert.That(_cpu.State.A2, Is.EqualTo(0xFFFFFF00u),
                "MOVES to address register should sign-extend word");
        }

        [Test]
        public void MOVES_PrivilegeViolation_InUserMode()
        {
            // Switch to user mode
            _cpu.State.SupervisorFlag = 0;
            _cpu.State.USP = 0x00020000;
            RegisterAccess.WriteA(ref _cpu.State, 7, 0x00020000);

            Execute(0x0E10, 0x0800); // MOVES.B D0,(A0)

            Assert.That(_cpu.State.PC, Is.EqualTo(0x00003000u),
                "MOVES in user mode should trigger privilege violation");
        }

        [Test]
        public void MOVES_SetsFunctionCodeForWrite()
        {
            // MOVES.L D0,(A0): should set FunctionCode to DFC during write
            _cpu.State.D0 = 0x12345678;
            _cpu.State.A0 = 0x00007000;
            _cpu.State.DFC = 3;

            Execute(0x0E90, 0x0800); // MOVES.L D0,(A0)

            // After instruction, HasFunctionCodeOverride should be reset to 0 (no override)
            Assert.That(_cpu.State.HasFunctionCodeOverride, Is.EqualTo(0),
                "HasFunctionCodeOverride should be reset to 0 after MOVES");

            // Data should have been written
            Assert.That(_bus.ReadMemory32(0x00007000), Is.EqualTo(0x12345678u));
        }

        [Test]
        public void MOVES_NoFlagsAffected()
        {
            _cpu.State.NFlag = 0x80;
            _cpu.State.NotZFlag = 1;
            _cpu.State.VFlag = 0x80;
            _cpu.State.CFlag = 0x100;
            _cpu.State.XFlag = 0x100;

            _cpu.State.D0 = 0x42;
            _cpu.State.A0 = 0x00008000;
            _cpu.State.DFC = 1;

            Execute(0x0E10, 0x0800); // MOVES.B D0,(A0)

            Assert.That(_cpu.State.NFlag, Is.EqualTo(0x80), "N flag should be unchanged");
            Assert.That(_cpu.State.NotZFlag, Is.EqualTo(1), "Z flag should be unchanged");
            Assert.That(_cpu.State.VFlag, Is.EqualTo(0x80), "V flag should be unchanged");
            Assert.That(_cpu.State.CFlag, Is.EqualTo(0x100), "C flag should be unchanged");
            Assert.That(_cpu.State.XFlag, Is.EqualTo(0x100), "X flag should be unchanged");
        }
    }
}
