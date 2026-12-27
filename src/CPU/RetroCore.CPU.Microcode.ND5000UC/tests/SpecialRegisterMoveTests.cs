//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Manual-validated per-instruction tests for the special-register MOVE-FROM family that reads
    /// the source register out of the DOMAIN INFORMATION TABLE (DIT == PCB) in guest memory:
    /// <c>hl=:</c> (high limit), <c>ll=:</c> (low limit) and <c>tha=:</c> (trap-handler DIT field).
    ///
    /// These moves copy the DIT cell to a memory operand and set the macro Z/S flags FROM the moved
    /// value (ND-500 Reference Manual section 15 MOVE: Z = value==0, S = bit 31 sign; C/O untouched).
    /// This is confirmed three ways: the functional CpuND500 core, nd500x, and the B30 microcode
    /// (STOR_HL @012237 / STOR_THA @012233 -> CED_TO_DIT reads the DIT cell then ST,SAVA saves Z/S).
    ///
    /// The microword reads the value from the DIT at DPA+offset, where DPA = PcbBase + CED*256 + 0x80.
    /// With PcbBase = 0 and CED (domain) = 0 the absolute cell is 0x80 + fieldOffset - EMPIRICALLY
    /// TRACED: hl -> 0xC4 (DPA+0x44 pcb_hl), ll -> 0xC0 (DPA+0x40 pcb_ll), tha -> 0xB6 (DPA+0x36).
    /// So the test seeds that cell and asserts the microword lands the manual-correct Z/S AND actually
    /// stores the value into the destination memory operand.
    /// </summary>
    [TestFixture]
    public class SpecialRegisterMoveTests
    {
        private const int NoopEntry = 130;      // 000202 - the G,OOPS prologue microword
        private const uint Pc = 0x1000;
        private const uint B = 0x2000;
        private const uint DitDpaBase = 0x80;   // DPA for PcbBase=0, domain=0

        // hl=: / ll=: / tha=: : store the DIT special register to memory[B]. Third byte 0x40 = the
        // B-relative memory destination operand specifier.
        private static readonly byte[] HlBytes = { 0xFD, 0xC1, 0x40 };
        private static readonly byte[] LlBytes = { 0xFD, 0xC2, 0x40 };
        private static readonly byte[] ThaBytes = { 0xFD, 0xCB, 0x40 };

        private static (ControlStore cs, MicrowordCache cache) Store()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(File.ReadAllBytes(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA")));
            return (cs, new MicrowordCache(cs));
        }

        // Runs one special-register move-FROM with the DIT cell at DitDpaBase+ditOffset seeded to
        // 'value', and returns the resulting CPU so the caller can assert flags + the stored word.
        private static CpuND5000UC RunMove(byte[] bytes, uint ditOffset, uint value)
        {
            (ControlStore cs, MicrowordCache cache) = Store();
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            CpuND5000UC cpu = new CpuND5000UC(cs, cache) { Memory = mem };
            cpu.State.Mpc = NoopEntry;
            cpu.Regs.P = Pc;
            cpu.Regs.B = B;

            // Instruction + NOOP terminators (the retire step prefetches the next opcode).
            for (int i = 0; i < bytes.Length; i++) mem.Write(Pc + (uint)i, 1, bytes[i]);
            for (int i = 0; i < 8; i++) mem.Write(Pc + (uint)bytes.Length + (uint)i, 1, 0x03);

            // Seed the DIT source cell (big-endian, 4 bytes) the move-FROM reads.
            mem.Write(DitDpaBase + ditOffset, 4, value);

            cpu.StepOneMacroInstruction();  // prime: fetch the instruction
            cpu.StepOneMacroInstruction();  // retire the move
            return cpu;
        }

        // Manual-derived expectations: Z = (value==0), S = (bit31 set); C/O are not affected.
        [TestCase((uint)0x00000000, 1, 0)]   // zero -> Z=1, S=0
        [TestCase((uint)0x00000005, 0, 0)]   // small positive -> Z=0, S=0
        [TestCase((uint)0xDEADBEEF, 0, 1)]   // negative pattern -> Z=0, S=1
        [TestCase((uint)0x80000000, 0, 1)]   // sign bit only -> Z=0, S=1
        [TestCase((uint)0x7FFFFFFF, 0, 0)]   // max positive -> Z=0, S=0
        public void Hl_MoveFrom_SetsZS_AndStores(uint value, int expZ, int expS)
        {
            CpuND5000UC cpu = RunMove(HlBytes, 0x44, value);
            Assert.That(cpu.Regs.Zro, Is.EqualTo(expZ), "Z from moved HL value");
            Assert.That(cpu.Regs.Sgn, Is.EqualTo(expS), "S from moved HL value");
            Assert.That(((ArrayMicroMemory)cpu.Memory!).Read(B, 4), Is.EqualTo(value), "HL stored to memory[B]");
        }

        [TestCase((uint)0x00000000, 1, 0)]
        [TestCase((uint)0x00000005, 0, 0)]
        [TestCase((uint)0xDEADBEEF, 0, 1)]
        [TestCase((uint)0x80000000, 0, 1)]
        public void Ll_MoveFrom_SetsZS_AndStores(uint value, int expZ, int expS)
        {
            CpuND5000UC cpu = RunMove(LlBytes, 0x40, value);
            Assert.That(cpu.Regs.Zro, Is.EqualTo(expZ), "Z from moved LL value");
            Assert.That(cpu.Regs.Sgn, Is.EqualTo(expS), "S from moved LL value");
            Assert.That(((ArrayMicroMemory)cpu.Memory!).Read(B, 4), Is.EqualTo(value), "LL stored to memory[B]");
        }

        [TestCase((uint)0x00000000, 1, 0)]
        [TestCase((uint)0x00000005, 0, 0)]
        [TestCase((uint)0xDEADBEEF, 0, 1)]
        [TestCase((uint)0x80000000, 0, 1)]
        public void Tha_MoveFrom_SetsZS_AndStores(uint value, int expZ, int expS)
        {
            CpuND5000UC cpu = RunMove(ThaBytes, 0x36, value);
            Assert.That(cpu.Regs.Zro, Is.EqualTo(expZ), "Z from moved THA value");
            Assert.That(cpu.Regs.Sgn, Is.EqualTo(expS), "S from moved THA value");
            Assert.That(((ArrayMicroMemory)cpu.Memory!).Read(B, 4), Is.EqualTo(value), "THA stored to memory[B]");
        }

        // cad:= (0xFDBA): MOVE-TO the CAD register. Unlike the move-FROM family above, cad:= is a
        // control-register / alternative-domain INSTALL (microcode LOACAD 001024-001025 -> LOADCAD1
        // 004610) and carries NO ST,SAVA - so it must leave the macro data-status UNTOUCHED
        // (ND-500 Ref 16.33; nd500x trace note MOVE.md:567 "traced LOACAD cells carry no ST,SAVA").
        // The earlier "moves set Z/S" assumption in BOTH C cores (functional CadSet.cs + nd500x
        // CadSet.c) diverged from the microword on 76 sweep vectors; this pins the corrected all-three-
        // cores-agree behavior. Pre-set Z=S=1, run cad:= with values that WOULD have flipped a flag
        // under the old code (0 -> Z, negative -> S), and assert Z/S are unchanged. [cad:= data-status 2026-07-25]
        private static readonly byte[] CadSetBytes = { 0xFD, 0xBA, 0x40 };

        [TestCase((uint)0x00000000)]   // zero: old code set Z=1 - must NOT change the pre-set flags
        [TestCase((uint)0xDEADBEEF)]   // negative: old code set S=1 - must NOT change the pre-set flags
        [TestCase((uint)0x12345678)]   // positive nonzero
        public void CadSet_MoveTo_LeavesDataStatusUntouched(uint value)
        {
            (ControlStore cs, MicrowordCache cache) = Store();
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            CpuND5000UC cpu = new CpuND5000UC(cs, cache) { Memory = mem };
            cpu.State.Mpc = NoopEntry;
            cpu.Regs.P = Pc;
            cpu.Regs.B = B;
            // Pre-set the macro data-status to a KNOWN non-zero state so "untouched" is observable.
            cpu.Regs.Zro = 1;
            cpu.Regs.Sgn = 1;

            for (int i = 0; i < CadSetBytes.Length; i++) mem.Write(Pc + (uint)i, 1, CadSetBytes[i]);
            for (int i = 0; i < 8; i++) mem.Write(Pc + (uint)CadSetBytes.Length + (uint)i, 1, 0x03);
            mem.Write(B, 4, value);   // cad:= source operand at B+0

            cpu.StepOneMacroInstruction();  // prime: fetch cad:=
            cpu.StepOneMacroInstruction();  // retire cad:=

            Assert.Multiple(() =>
            {
                Assert.That(cpu.Regs.Zro, Is.EqualTo(1), "cad:= must NOT touch Z (control-register install, no ST,SAVA)");
                Assert.That(cpu.Regs.Sgn, Is.EqualTo(1), "cad:= must NOT touch S");
            });
        }
    }
}
