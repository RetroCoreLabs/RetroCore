//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests
{
    /// <summary>
    /// Single-step tests for the Z80 load, transfer, exchange, stack and unconditional control group.
    /// </summary>
    /// <remarks>
    /// Each test sets values in registers and memory, executes one instruction, and asserts register values, memory and
    /// cycle count against the Zilog programmer's manual and the cycle table of pastraiser.com. The instructions of
    /// this group compute no flags.
    /// </remarks>
    [TestFixture]
    public class CpuZ80LoadInstructionTests : CpuZ80TestFixture
    {
        // ─── Control / system ──────────────────────────────────────────────

        [Test]
        public void NOP_AdvancesPcOne_FourCycles()
        {
            int cycles = LoadAndExecute(0x00);
            Assert.That(Cpu.Registers.PC, Is.EqualTo((uint)1));
            Assert.That(cycles, Is.EqualTo(4));
        }

        [Test]
        public void HALT_SetsIsHalted_AndWaitStopMode()
        {
            int cycles = LoadAndExecute(0x76);
            Assert.That(Cpu.Registers.State.IsHalted, Is.True);
            Assert.That(Cpu.Registers.StopMode.HasFlag(StopMode.WAIT), Is.True);
            Assert.That(cycles, Is.EqualTo(4));
        }

        [Test]
        public void DI_ClearsBothInterruptFlipFlops()
        {
            Cpu.Registers.IFF1 = true;
            Cpu.Registers.IFF2 = true;
            LoadAndExecute(0xF3);
            Assert.That(Cpu.Registers.IFF1, Is.False);
            Assert.That(Cpu.Registers.IFF2, Is.False);
        }

        [Test]
        public void EI_SetsBothInterruptFlipFlops()
        {
            // (Real Z80 defers the enable by one instruction; our impl
            // currently enables immediately — deferred-enable support lands
            // with the interrupt-service pipeline.)
            LoadAndExecute(0xFB);
            Assert.That(Cpu.Registers.IFF1, Is.True);
            Assert.That(Cpu.Registers.IFF2, Is.True);
        }

        // ─── 16-bit immediate loads — LD rp,nn ─────────────────────────────

        [Test]
        public void LD_BC_nn_LoadsLittleEndianImmediate()
        {
            int cycles = LoadAndExecute(0x01, 0x34, 0x12);
            Assert.That(Cpu.Registers.B, Is.EqualTo((byte)0x12), "High byte into B.");
            Assert.That(Cpu.Registers.C, Is.EqualTo((byte)0x34), "Low byte into C.");
            Assert.That(Cpu.Registers.BC, Is.EqualTo((ushort)0x1234));
            Assert.That(cycles, Is.EqualTo(10));
        }

        [Test]
        public void LD_DE_nn_LoadsLittleEndianImmediate()
        {
            int cycles = LoadAndExecute(0x11, 0xCD, 0xAB);
            Assert.That(Cpu.Registers.DE, Is.EqualTo((ushort)0xABCD));
            Assert.That(cycles, Is.EqualTo(10));
        }

        [Test]
        public void LD_HL_nn_LoadsLittleEndianImmediate()
        {
            int cycles = LoadAndExecute(0x21, 0x00, 0x80);
            Assert.That(Cpu.Registers.HL, Is.EqualTo((ushort)0x8000));
            Assert.That(cycles, Is.EqualTo(10));
        }

        [Test]
        public void LD_SP_nn_LoadsLittleEndianImmediate()
        {
            int cycles = LoadAndExecute(0x31, 0xFE, 0xFF);
            Assert.That(Cpu.Registers.SP, Is.EqualTo((ushort)0xFFFE));
            Assert.That(cycles, Is.EqualTo(10));
        }

        // ─── LD r,n immediate-byte loads ───────────────────────────────────

        [TestCase(0x3E, 7)] // LD A,n
        [TestCase(0x06, 0)] // LD B,n
        [TestCase(0x0E, 1)] // LD C,n
        [TestCase(0x16, 2)] // LD D,n
        [TestCase(0x1E, 3)] // LD E,n
        [TestCase(0x26, 4)] // LD H,n
        [TestCase(0x2E, 5)] // LD L,n
        public void LD_r_n_LoadsImmediate(byte opcode, int regIdx)
        {
            int cycles = LoadAndExecute(opcode, 0x42);
            Assert.That(GetReg(regIdx), Is.EqualTo((byte)0x42));
            Assert.That(cycles, Is.EqualTo(7));
            Assert.That(Cpu.Registers.PC, Is.EqualTo((uint)2));
        }

        [Test]
        public void LD_aHL_n_WritesImmediate_ViaHL()
        {
            Cpu.Registers.HL = 0x2000;
            int cycles = LoadAndExecute(0x36, 0x99);
            Assert.That(Bus.Memory[0x2000], Is.EqualTo((byte)0x99));
            Assert.That(cycles, Is.EqualTo(10));
        }

        // ─── LD r,r' register-to-register ──────────────────────────────────

        [TestCase(0x78, 0, 7)] // LD A,B
        [TestCase(0x79, 1, 7)] // LD A,C
        [TestCase(0x47, 7, 0)] // LD B,A
        [TestCase(0x4F, 7, 1)] // LD C,A
        [TestCase(0x57, 7, 2)] // LD D,A
        [TestCase(0x5F, 7, 3)] // LD E,A
        [TestCase(0x67, 7, 4)] // LD H,A
        [TestCase(0x6F, 7, 5)] // LD L,A
        [TestCase(0x40, 0, 0)] // LD B,B  (self-copy — no-op semantically)
        [TestCase(0x7F, 7, 7)] // LD A,A  (self-copy — no-op semantically)
        public void LD_r_r_CopiesRegisterToRegister(byte opcode, int srcIdx, int dstIdx)
        {
            SetReg(srcIdx, 0xAB);
            if (srcIdx != dstIdx) SetReg(dstIdx, 0x11);

            int cycles = LoadAndExecute(opcode);

            Assert.That(GetReg(dstIdx), Is.EqualTo((byte)0xAB));
            Assert.That(cycles, Is.EqualTo(4), "LD r,r' = 4 cycles on Z80.");
        }

        // ─── LD r,(HL) / LD (HL),r ─────────────────────────────────────────

        [TestCase(0x7E, 7)] // LD A,(HL)
        [TestCase(0x46, 0)] // LD B,(HL)
        [TestCase(0x4E, 1)] // LD C,(HL)
        [TestCase(0x56, 2)] // LD D,(HL)
        [TestCase(0x5E, 3)] // LD E,(HL)
        [TestCase(0x66, 4)] // LD H,(HL) — overwrites H; tested with HL=0x2000 before execute
        [TestCase(0x6E, 5)] // LD L,(HL) — overwrites L
        public void LD_r_fromHL_ReadsMemory(byte opcode, int dstIdx)
        {
            Cpu.Registers.HL = 0x2000;
            Bus.Memory[0x2000] = 0x5A;
            int cycles = LoadAndExecute(opcode);
            Assert.That(GetReg(dstIdx), Is.EqualTo((byte)0x5A));
            Assert.That(cycles, Is.EqualTo(7));
        }

        [TestCase(0x77, 7)] // LD (HL),A
        [TestCase(0x70, 0)] // LD (HL),B
        [TestCase(0x71, 1)] // LD (HL),C
        [TestCase(0x72, 2)] // LD (HL),D
        [TestCase(0x73, 3)] // LD (HL),E
        public void LD_toHL_fromRegister_WritesMemory(byte opcode, int srcIdx)
        {
            Cpu.Registers.HL = 0x2000;
            SetReg(srcIdx, 0x77);
            int cycles = LoadAndExecute(opcode);
            Assert.That(Bus.Memory[0x2000], Is.EqualTo((byte)0x77));
            Assert.That(cycles, Is.EqualTo(7));
        }

        // ─── Indirect loads via BC / DE ────────────────────────────────────

        [Test]
        public void LD_A_aBC_LoadsAccumulator_FromMemoryAtBC()
        {
            Cpu.Registers.BC = 0x3000;
            Bus.Memory[0x3000] = 0x7E;
            int cycles = LoadAndExecute(0x0A);
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x7E));
            Assert.That(cycles, Is.EqualTo(7));
        }

        [Test]
        public void LD_A_aDE_LoadsAccumulator_FromMemoryAtDE()
        {
            Cpu.Registers.DE = 0x3000;
            Bus.Memory[0x3000] = 0x7E;
            int cycles = LoadAndExecute(0x1A);
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x7E));
            Assert.That(cycles, Is.EqualTo(7));
        }

        [Test]
        public void LD_aBC_A_StoresAccumulator_AtBC()
        {
            Cpu.Registers.BC = 0x3000;
            Cpu.Registers.A = 0x5A;
            LoadAndExecute(0x02);
            Assert.That(Bus.Memory[0x3000], Is.EqualTo((byte)0x5A));
        }

        [Test]
        public void LD_aDE_A_StoresAccumulator_AtDE()
        {
            Cpu.Registers.DE = 0x3000;
            Cpu.Registers.A = 0x5A;
            LoadAndExecute(0x12);
            Assert.That(Bus.Memory[0x3000], Is.EqualTo((byte)0x5A));
        }

        // ─── Direct-address loads ──────────────────────────────────────────

        [Test]
        public void LD_A_ann_LoadsAccumulator_FromDirectAddress()
        {
            Bus.Memory[0x2000] = 0x77;
            int cycles = LoadAndExecute(0x3A, 0x00, 0x20);
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x77));
            Assert.That(cycles, Is.EqualTo(13));
        }

        [Test]
        public void LD_ann_A_StoresAccumulator_ToDirectAddress()
        {
            Cpu.Registers.A = 0x55;
            int cycles = LoadAndExecute(0x32, 0x00, 0x20);
            Assert.That(Bus.Memory[0x2000], Is.EqualTo((byte)0x55));
            Assert.That(cycles, Is.EqualTo(13));
        }

        [Test]
        public void LD_HL_ann_LoadsHL_FromDirectAddress()
        {
            Bus.Memory[0x2000] = 0x34;
            Bus.Memory[0x2001] = 0x12;
            int cycles = LoadAndExecute(0x2A, 0x00, 0x20);
            Assert.That(Cpu.Registers.HL, Is.EqualTo((ushort)0x1234));
            Assert.That(cycles, Is.EqualTo(16));
        }

        [Test]
        public void LD_ann_HL_StoresHL_AtDirectAddress()
        {
            Cpu.Registers.HL = 0xABCD;
            int cycles = LoadAndExecute(0x22, 0x00, 0x20);
            Assert.That(Bus.Memory[0x2000], Is.EqualTo((byte)0xCD));
            Assert.That(Bus.Memory[0x2001], Is.EqualTo((byte)0xAB));
            Assert.That(cycles, Is.EqualTo(16));
        }

        [Test]
        public void LD_SP_HL_CopiesHL_ToSP()
        {
            Cpu.Registers.HL = 0xFFFE;
            int cycles = LoadAndExecute(0xF9);
            Assert.That(Cpu.Registers.SP, Is.EqualTo((ushort)0xFFFE));
            Assert.That(cycles, Is.EqualTo(6));
        }

        // ─── Z80-specific exchanges ────────────────────────────────────────

        [Test]
        public void EX_AF_AFalt_SwapsAccumulatorAndFlags_WithShadow()
        {
            Cpu.Registers.A = 0x11; Cpu.Registers.F = (Z80Flags)0x22;
            Cpu.Registers.A1 = 0x33; Cpu.Registers.F1 = (Z80Flags)0x44;

            int cycles = LoadAndExecute(0x08);

            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x33));
            Assert.That((byte)Cpu.Registers.F, Is.EqualTo((byte)0x44));
            Assert.That(Cpu.Registers.A1, Is.EqualTo((byte)0x11));
            Assert.That((byte)Cpu.Registers.F1, Is.EqualTo((byte)0x22));
            Assert.That(cycles, Is.EqualTo(4));
        }

        [Test]
        public void EXX_SwapsThreePairs_WithShadows()
        {
            Cpu.Registers.BC = 0x1111; Cpu.Registers.DE = 0x2222; Cpu.Registers.HL = 0x3333;
            Cpu.Registers.BC1 = 0xAAAA; Cpu.Registers.DE1 = 0xBBBB; Cpu.Registers.HL1 = 0xCCCC;

            LoadAndExecute(0xD9);

            Assert.That(Cpu.Registers.BC, Is.EqualTo((ushort)0xAAAA));
            Assert.That(Cpu.Registers.DE, Is.EqualTo((ushort)0xBBBB));
            Assert.That(Cpu.Registers.HL, Is.EqualTo((ushort)0xCCCC));
            Assert.That(Cpu.Registers.BC1, Is.EqualTo((ushort)0x1111));
            Assert.That(Cpu.Registers.DE1, Is.EqualTo((ushort)0x2222));
            Assert.That(Cpu.Registers.HL1, Is.EqualTo((ushort)0x3333));
        }

        [Test]
        public void EX_DE_HL_SwapsTwoPairs()
        {
            Cpu.Registers.DE = 0x1234;
            Cpu.Registers.HL = 0x5678;
            int cycles = LoadAndExecute(0xEB);
            Assert.That(Cpu.Registers.DE, Is.EqualTo((ushort)0x5678));
            Assert.That(Cpu.Registers.HL, Is.EqualTo((ushort)0x1234));
            Assert.That(cycles, Is.EqualTo(4));
        }

        [Test]
        public void EX_SP_HL_SwapsHL_WithTopOfStack()
        {
            Cpu.Registers.SP = 0xFF00;
            Cpu.Registers.HL = 0xBEEF;
            Bus.Memory[0xFF00] = 0x34;      // low byte
            Bus.Memory[0xFF01] = 0x12;      // high byte

            int cycles = LoadAndExecute(0xE3);

            Assert.That(Cpu.Registers.HL, Is.EqualTo((ushort)0x1234), "HL picks up the word from stack (little-endian).");
            Assert.That(Bus.Memory[0xFF00], Is.EqualTo((byte)0xEF));
            Assert.That(Bus.Memory[0xFF01], Is.EqualTo((byte)0xBE));
            Assert.That(cycles, Is.EqualTo(19));
        }

        // ─── PUSH / POP ────────────────────────────────────────────────────

        [Test]
        public void PUSH_BC_Then_POP_HL_RoundTripsThroughStack()
        {
            Cpu.Registers.SP = 0xFF00;
            Cpu.Registers.BC = 0x1234;

            LoadAndExecute(0xC5);      // PUSH BC
            Assert.That(Cpu.Registers.SP, Is.EqualTo((ushort)(0xFF00 - 2)));

            LoadAndExecute(0xE1);      // POP HL (reads what PUSH BC just wrote)
            Assert.That(Cpu.Registers.HL, Is.EqualTo((ushort)0x1234));
            Assert.That(Cpu.Registers.SP, Is.EqualTo((ushort)0xFF00));
        }

        [Test]
        public void PUSH_AF_POP_AF_RoundTripsA_AndFlags()
        {
            Cpu.Registers.SP = 0xFF00;
            Cpu.Registers.A = 0x42;
            Cpu.Registers.F = Z80Flags.Z | Z80Flags.C;

            LoadAndExecute(0xF5);      // PUSH AF
            Cpu.Registers.A = 0;       // clobber
            Cpu.Registers.F = 0;

            LoadAndExecute(0xF1);      // POP AF
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x42));
            Assert.That(Cpu.Registers.F, Is.EqualTo(Z80Flags.Z | Z80Flags.C));
        }

        [Test]
        public void PUSH_RP_DecrementsSP_ByTwo_PushesHighByteFirst()
        {
            Cpu.Registers.SP = 0xFF00;
            Cpu.Registers.DE = 0xABCD;
            LoadAndExecute(0xD5);
            Assert.That(Cpu.Registers.SP, Is.EqualTo((ushort)(0xFF00 - 2)));
            Assert.That(Bus.Memory[0xFEFE], Is.EqualTo((byte)0xCD), "Low byte at SP-2.");
            Assert.That(Bus.Memory[0xFEFF], Is.EqualTo((byte)0xAB), "High byte at SP-1.");
        }

        // ─── Unconditional jumps ───────────────────────────────────────────

        [Test]
        public void JP_nn_SetsPcToAbsoluteAddress()
        {
            int cycles = LoadAndExecute(0xC3, 0x00, 0x90);
            Assert.That(Cpu.Registers.PC, Is.EqualTo((uint)0x9000));
            Assert.That(cycles, Is.EqualTo(10));
        }

        [Test]
        public void JR_e_AddsSignedDisplacement_ToPcAfterInstruction()
        {
            // JR +5 from 0x0000 -> PC = 2 (after instruction) + 5 = 0x0007
            int cycles = LoadAndExecute(0x18, 0x05);
            Assert.That(Cpu.Registers.PC, Is.EqualTo((uint)0x0007));
            Assert.That(cycles, Is.EqualTo(12));
        }

        [Test]
        public void JR_e_NegativeDisplacement_JumpsBackward()
        {
            // From PC=0x100 executing JR -2 should land at PC=0x100 (infinite loop).
            Bus.Memory[0x0100] = 0x18;
            Bus.Memory[0x0101] = 0xFE; // -2 in two's complement
            Cpu.Registers.PC = 0x0100;
            Cpu.ExecuteOne();
            Assert.That(Cpu.Registers.PC, Is.EqualTo((uint)0x0100));
        }

        [Test]
        public void JP_aHL_JumpsToHL()
        {
            Cpu.Registers.HL = 0x8000;
            int cycles = LoadAndExecute(0xE9);
            Assert.That(Cpu.Registers.PC, Is.EqualTo((uint)0x8000));
            Assert.That(cycles, Is.EqualTo(4));
        }
    }
}
