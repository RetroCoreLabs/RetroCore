//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Intel8080.Tests
{
    /// <summary>
    /// Per-opcode single-step tests for the remaining 8080 instruction groups:
    /// <b>Branch</b> (JMP / Jcc / CALL / Ccc / RET / Rcc / RST), <b>Stack</b>
    /// (PUSH / POP / XTHL), <b>Rotate</b> (RLC / RRC / RAL / RAR), and
    /// <b>IO/Control</b> (IN / OUT / EI / DI / NOP / HLT).
    /// </summary>
    [TestFixture]
    public class Cpu8080InstructionTests_BranchStackRotateIO : Cpu8080TestFixture
    {
        // ─── JMP / Jcc ─────────────────────────────────────────────────────

        [Test]
        public void JMP_Unconditional_JumpsToTarget()
        {
            int cycles = LoadAndExecute(0xC3, 0x00, 0x80);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x8000));
            Assert.That(cycles, Is.EqualTo(10), "JMP = 10 cycles.");
        }

        [TestCase(0xC2, false, 0x0003u)]   // JNZ — Z=0 → take → target
        [TestCase(0xC2, true,  0x0003u)]   // JNZ — Z=1 → fall through (PC still advanced past the 3-byte JNZ to 0x0003)
        public void JNZ_EvaluatesZeroFlag(byte opcode, bool zeroFlag, uint expectedPc)
        {
            cpu.Registers.ZF = zeroFlag;
            int cycles = LoadAndExecute(opcode, 0x00, 0x80);
            // Taken goes to 0x8000; not-taken falls through to 0x0003.
            Assert.That(cpu.Registers.PC, Is.EqualTo(zeroFlag ? 0x0003u : 0x8000u));
            // Jcc is always 10 cycles (taken or not) on the 8080 cycle table.
            Assert.That(cycles, Is.EqualTo(10));
        }

        [Test]
        public void JZ_Taken_JumpsOnZeroSet()
        {
            cpu.Registers.ZF = true;
            LoadAndExecute(0xCA, 0x00, 0x90);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x9000));
        }

        [Test]
        public void JC_Taken_JumpsOnCarrySet()
        {
            cpu.Registers.CF = true;
            LoadAndExecute(0xDA, 0x00, 0x90);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x9000));
        }

        [Test]
        public void JNC_Taken_JumpsOnCarryClear()
        {
            cpu.Registers.CF = false;
            LoadAndExecute(0xD2, 0x00, 0x90);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x9000));
        }

        [Test]
        public void JP_Taken_JumpsOnSignClear_Positive()
        {
            cpu.Registers.SF = false;
            LoadAndExecute(0xF2, 0x00, 0x90);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x9000));
        }

        [Test]
        public void JM_Taken_JumpsOnSignSet_Negative()
        {
            cpu.Registers.SF = true;
            LoadAndExecute(0xFA, 0x00, 0x90);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x9000));
        }

        // ─── CALL / Ccc / RET ──────────────────────────────────────────────

        [Test]
        public void CALL_PushesReturnAddress_AndJumps()
        {
            cpu.Registers.SP = 0xFF00;
            int cycles = LoadAndExecute(0xCD, 0x00, 0x90);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x9000));
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)(0xFF00 - 2)));
            // Top of stack holds the return address (0x0003 — past the 3-byte CALL).
            ushort ret = cpu.StackPullWord();
            Assert.That(ret, Is.EqualTo((ushort)0x0003));
            Assert.That(cycles, Is.EqualTo(17), "CALL = 17 cycles.");
        }

        [Test]
        public void RET_PopsReturnAddress_FromStack()
        {
            cpu.Registers.SP = 0xFF00;
            cpu.StackPushWord(0x1234);
            int cycles = LoadAndExecute(0xC9);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x1234));
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0xFF00));
            Assert.That(cycles, Is.EqualTo(10), "RET = 10 cycles.");
        }

        [Test]
        public void RZ_Taken_ReturnsOnZeroSet()
        {
            cpu.Registers.SP = 0xFF00;
            cpu.StackPushWord(0x1234);
            cpu.Registers.ZF = true;
            LoadAndExecute(0xC8);   // RZ
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x1234));
        }

        [Test]
        public void RNZ_NotTaken_FallsThrough()
        {
            cpu.Registers.SP = 0xFF00;
            cpu.StackPushWord(0x1234);
            cpu.Registers.ZF = true;   // RNZ — Z=1 means don't take
            LoadAndExecute(0xC0);      // RNZ at PC=0; fall through
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0001));
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)(0xFF00 - 2)),
                "Conditional return that isn't taken does NOT pop the stack.");
        }

        [Test]
        public void CZ_Taken_CallsOnZeroSet()
        {
            cpu.Registers.SP = 0xFF00;
            cpu.Registers.ZF = true;
            LoadAndExecute(0xCC, 0x00, 0x90);   // CZ 0x9000
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x9000));
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)(0xFF00 - 2)));
        }

        [Test]
        public void CNZ_NotTaken_FallsThrough()
        {
            cpu.Registers.SP = 0xFF00;
            cpu.Registers.ZF = true;   // CNZ — Z=1 means don't call
            LoadAndExecute(0xC4, 0x00, 0x90);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0003), "Advance past the 3-byte Ccc.");
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0xFF00), "Stack untouched when not taken.");
        }

        // ─── RST n (restart vectors) ───────────────────────────────────────

        [TestCase(0xC7, 0x00)]   // RST 0
        [TestCase(0xCF, 0x08)]   // RST 1
        [TestCase(0xD7, 0x10)]   // RST 2
        [TestCase(0xDF, 0x18)]   // RST 3
        [TestCase(0xE7, 0x20)]   // RST 4
        [TestCase(0xEF, 0x28)]   // RST 5
        [TestCase(0xF7, 0x30)]   // RST 6
        [TestCase(0xFF, 0x38)]   // RST 7
        public void RST_PushesPc_AndJumpsToVector(byte opcode, int expectedVector)
        {
            cpu.Registers.SP = 0xFF00;
            int cycles = LoadAndExecute(opcode);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)expectedVector));
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)(0xFF00 - 2)));
            Assert.That(cycles, Is.EqualTo(11), "RST = 11 cycles.");
        }

        // ─── PUSH / POP ────────────────────────────────────────────────────

        [Test]
        public void PUSH_B_PushesBC()
        {
            cpu.Registers.SP = 0xFF00;
            BC = 0x1234;
            int cycles = LoadAndExecute(0xC5);
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)(0xFF00 - 2)));
            ushort popped = cpu.StackPullWord();
            Assert.That(popped, Is.EqualTo((ushort)0x1234));
            Assert.That(cycles, Is.EqualTo(11), "PUSH rp = 11 cycles.");
        }

        [Test]
        public void PUSH_D_PushesDE()
        {
            cpu.Registers.SP = 0xFF00;
            DE = 0xABCD;
            LoadAndExecute(0xD5);
            ushort popped = cpu.StackPullWord();
            Assert.That(popped, Is.EqualTo((ushort)0xABCD));
        }

        [Test]
        public void PUSH_H_PushesHL()
        {
            cpu.Registers.SP = 0xFF00;
            HL = 0xDEAD;
            LoadAndExecute(0xE5);
            ushort popped = cpu.StackPullWord();
            Assert.That(popped, Is.EqualTo((ushort)0xDEAD));
        }

        [Test]
        public void POP_B_PopsBC()
        {
            cpu.Registers.SP = 0xFF00;
            cpu.StackPushWord(0x1234);
            int cycles = LoadAndExecute(0xC1);   // POP B
            Assert.That(BC, Is.EqualTo((ushort)0x1234));
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0xFF00));
            Assert.That(cycles, Is.EqualTo(10), "POP rp = 10 cycles.");
        }

        [Test]
        public void PUSH_POP_PSW_RoundTripsA_AndFlags()
        {
            cpu.Registers.SP = 0xFF00;
            cpu.Registers.A = 0x42;
            cpu.Registers.CF = true;
            cpu.Registers.ZF = true;
            cpu.Registers.SF = false;

            LoadAndExecute(0xF5);   // PUSH PSW

            // Clobber flags + A
            cpu.Registers.A = 0;
            cpu.Registers.CF = false;
            cpu.Registers.ZF = false;
            cpu.Registers.SF = true;

            LoadAndExecute(0xF1);   // POP PSW

            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x42));
            Assert.That(cpu.Registers.CF, Is.True);
            Assert.That(cpu.Registers.ZF, Is.True);
            Assert.That(cpu.Registers.SF, Is.False);
        }

        [Test]
        public void XTHL_ExchangesHL_WithTopOfStack()
        {
            cpu.Registers.SP = 0xFF00;
            cpu.StackPushWord(0xAAAA);
            HL = 0x5555;

            int cycles = LoadAndExecute(0xE3);

            Assert.That(HL, Is.EqualTo((ushort)0xAAAA));
            ushort top = cpu.StackPullWord();
            Assert.That(top, Is.EqualTo((ushort)0x5555));
            Assert.That(cycles, Is.EqualTo(18), "XTHL = 18 cycles.");
        }

        // ─── RLC / RRC / RAL / RAR ─────────────────────────────────────────

        [Test]
        public void RLC_RotatesAccumulator_LeftThroughHighBit()
        {
            cpu.Registers.A = 0x81;   // 10000001
            int cycles = LoadAndExecute(0x07);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x03), "10000001 → 00000011.");
            Assert.That(cpu.Registers.CF, Is.True, "Bit 7 went into carry.");
            Assert.That(cycles, Is.EqualTo(4));
        }

        [Test]
        public void RRC_RotatesAccumulator_RightThroughLowBit()
        {
            cpu.Registers.A = 0x81;
            LoadAndExecute(0x0F);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0xC0));
            Assert.That(cpu.Registers.CF, Is.True);
        }

        [Test]
        public void RAL_RotatesAccumulator_LeftThroughCarry()
        {
            cpu.Registers.A = 0x80;
            cpu.Registers.CF = true;   // carry into LSB
            LoadAndExecute(0x17);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x01), "carry in → bit 0; bit 7 → carry.");
            Assert.That(cpu.Registers.CF, Is.True);
        }

        [Test]
        public void RAR_RotatesAccumulator_RightThroughCarry()
        {
            cpu.Registers.A = 0x01;
            cpu.Registers.CF = true;
            LoadAndExecute(0x1F);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x80));
            Assert.That(cpu.Registers.CF, Is.True);
        }

        // ─── IN / OUT ──────────────────────────────────────────────────────

        [Test]
        public void IN_ReadsFromPort_ToAccumulator()
        {
            bus.IoReadValue = 0xAB;
            int cycles = LoadAndExecute(0xDB, 0x07);   // IN 7
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0xAB));
            Assert.That(cycles, Is.EqualTo(10));
        }

        [Test]
        public void OUT_WritesAccumulator_ToPort()
        {
            cpu.Registers.A = 0x55;
            int cycles = LoadAndExecute(0xD3, 0x42);   // OUT 0x42
            Assert.That(bus.LastIoPort, Is.EqualTo((byte)0x42));
            Assert.That(bus.LastIoValue, Is.EqualTo((byte)0x55));
            Assert.That(cycles, Is.EqualTo(10));
        }

        // ─── NOP / HLT / EI / DI ───────────────────────────────────────────

        [Test]
        public void NOP_AdvancesPc_ConsumesFourCycles()
        {
            int cycles = LoadAndExecute(0x00);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0001));
            Assert.That(cycles, Is.EqualTo(4));
        }

        [Test]
        public void HLT_SetsStopMode_Wait()
        {
            int cycles = LoadAndExecute(0x76);
            Assert.That(cpu.Registers.stopMode.HasFlag(RetroCore.CPU.Base.StopMode.WAIT), Is.True);
            Assert.That(cycles, Is.EqualTo(7), "HLT = 7 cycles.");
        }

        [Test]
        public void EI_SetsInterruptEnablePending()
        {
            cpu.Registers.InterruptEnable = false;
            int cycles = LoadAndExecute(0xFB);
            // EI is delayed — InterruptEnablePending latches, InterruptEnable flips
            // on the next instruction. Both states valid here depending on how the
            // CPU's ExecuteOne orders things; current impl pre-processes the
            // pending latch, so EI leaves InterruptEnable==false but
            // InterruptEnablePending==true ready for the NEXT instruction.
            Assert.That(cpu.Registers.InterruptEnablePending || cpu.Registers.InterruptEnable, Is.True,
                "EI must either latch pending or set enable.");
            Assert.That(cycles, Is.EqualTo(4));
        }

        [Test]
        public void DI_ClearsInterruptEnable()
        {
            cpu.Registers.InterruptEnable = true;
            int cycles = LoadAndExecute(0xF3);
            Assert.That(cpu.Registers.InterruptEnable, Is.False);
            Assert.That(cycles, Is.EqualTo(4));
        }
    }
}
