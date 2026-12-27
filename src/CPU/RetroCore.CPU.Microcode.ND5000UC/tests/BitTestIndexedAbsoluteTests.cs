//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// <c>BI TEST $abs+</c> - a bit test on an ABSOLUTE address post-indexed by a W register
    /// (descriptor 0xE3 = octal 343 = absolute + W4). The swapper's fn-30B worker uses it right
    /// after it accepts a segment slot:
    /// <code>
    /// 1000006312  w4 getbf r3.(4),$32,$4          bit index into W4
    /// 1000006324  bi test $1000224770+            bytes 101 343 010 001 051 370
    /// 1000006332  if = go $4
    /// </code>
    /// On the octobus ladder (ND5000UC run655, 2026-09-08) the microword CPU sat at
    /// P=0x08000CDA (the instruction after that <c>bi test</c>) with Mpc=0o246 (TESTBI, the
    /// operand-read word) for the rest of the run - no fault logged, no MON call, no progress -
    /// while the macro CpuND500 runs the same worker through to its next MON call. This fixture
    /// runs the instruction on its own with a tick cap so a spin shows as a failure, not a hang.
    /// </summary>
    [TestFixture]
    public class BitTestIndexedAbsoluteTests
    {
        private const int NoopEntry = 130;      // octal 000202 - the lone G,OOPS prologue microword
        private const uint Program = 0x5000;
        private const uint Table = 0x6000;      // the absolute base the bit index is applied to

        private static (CpuND5000UC cpu, ArrayMicroMemory mem, int ticks) RunBounded(byte[] code, Action<CpuND5000UC, ArrayMicroMemory> seed, int maxTicks)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            cpu.State.Mpc = NoopEntry;
            MicroSrfConstants.Seed(cpu);
            seed(cpu, mem);
            cpu.Regs.P = Program;
            for (uint i = 0; i < code.Length; i++)
            {
                mem.Write(Program + i, 1, code[i]);
            }
            for (uint i = 0; i < 16; i++)
            {
                mem.Write(Program + (uint)code.Length + i, 1, 0x03);   // NOOP terminators
            }
            cpu.StepOneMacroInstruction();   // prime: fetch instruction 1
            // Retire instruction 1 by ticking with a cap: StepOneMacroInstruction would spin
            // forever if the operand access never completes, which is the very thing under test.
            uint endP = Program + (uint)code.Length;
            int ticks = 0;
            while (ticks < maxTicks && !(cpu.Regs.P > endP && cpu.State.Mpc == NoopEntry))
            {
                cpu.Tick();
                ticks++;
            }
            return (cpu, mem, ticks);
        }

        private static byte[] BiTestAbsIndexedW4(uint address)
            => new byte[] { 0x41, 0xE3, (byte)(address >> 24), (byte)(address >> 16), (byte)(address >> 8), (byte)address };

        [TestCase(0u, true, TestName = "BI TEST $abs+ W4=0: bit 0 of the table set -> Z clear")]
        [TestCase(5u, true, TestName = "BI TEST $abs+ W4=5: bit 5 set -> Z clear")]
        [TestCase(9u, false, TestName = "BI TEST $abs+ W4=9: bit 9 clear -> Z set")]
        [TestCase(17u, true, TestName = "BI TEST $abs+ W4=17: bit 17 set (third byte) -> Z clear")]
        public void BiTest_AbsolutePostIndexedByW4_CompletesAndSetsZ(uint bitIndex, bool bitIsSet)
        {
            // Table bytes (big-endian bit numbering within the ND-500 byte: bit 0 = MSB is the
            // convention the functional CpuND500 uses for BI operands; this test pins only that the
            // instruction COMPLETES and that Z follows the bit, whichever numbering the ROM applies -
            // the bit is placed under both numberings for the "set" cases).
            var (cpu, _, ticks) = RunBounded(BiTestAbsIndexedW4(Table), (c, m) =>
            {
                for (uint i = 0; i < 8; i++) m.Write(Table + i, 1, 0);
                if (bitIsSet)
                {
                    uint byteIx = bitIndex / 8;
                    int bitInByte = (int)(bitIndex % 8);
                    uint v = (uint)((1 << bitInByte) | (0x80 >> bitInByte));
                    m.Write(Table + byteIx, 1, v);
                }
                c.Regs.Wrf[3] = bitIndex;   // W4 = the bit index
            }, maxTicks: 4000);

            Assert.That(ticks, Is.LessThan(4000),
                $"bi test $abs+ did not complete within 4000 microwords: P=0x{cpu.Regs.P:X8} Mpc=0o{Convert.ToString(cpu.State.Mpc, 8)} stopped={cpu.State.Stopped} (run655 sat at Mpc=0o246 TESTBI)");
            Assert.That(cpu.Regs.P, Is.EqualTo(Program + 6u + 1u).Or.EqualTo(Program + 6u), "P after the 6-byte instruction (plus the primed NOOP)");
            Assert.That(cpu.Regs.Zro == 0, Is.EqualTo(bitIsSet), $"Z after testing bit {bitIndex} (set={bitIsSet}): Zro={cpu.Regs.Zro}");
        }
    }
}
