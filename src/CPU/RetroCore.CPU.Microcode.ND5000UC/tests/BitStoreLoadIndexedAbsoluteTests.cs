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
    /// The swapper keeps a "segment in use" bit table at D-space 0x08023D86 (<c>$1000436606</c>)
    /// and touches it ONLY through post-indexed bit operands:
    /// <code>
    /// 1000006633  w4 := r.36
    /// 1000006636  bi set1 $1000436606+        bytes 374 206 343 ... = BI SET1, absolute + W4   (fn-30B worker tail)
    /// ...
    /// 1000023440  w3 := r.0
    /// 1000023442  bi2 := $1000436606+        bytes 374 005 342 ... = BI2 :=, absolute + W3    (fn-0 pass)
    /// 1000023453  w test r2 ; if >< skip ; w1 := b.114 (0o120) ; call the fatal announcer
    /// </code>
    /// On the octobus ladder (ND5000UC run657, 2026-09-08) the fn-0 pass read that bit as 0 and
    /// raised "Fatal error from Swapper, ERROR CODE 120B". This fixture round-trips the two
    /// instructions on their own: set bit N through W4, read it back through W3, and check the
    /// byte pattern in memory (bit 0 = MSB, the numbering the functional CpuND500 uses).
    /// </summary>
    [TestFixture]
    public class BitStoreLoadIndexedAbsoluteTests
    {
        private const int NoopEntry = 130;      // octal 000202 - the lone G,OOPS prologue microword
        private const uint Program = 0x5000;
        private const uint Table = 0x6000;

        private static (CpuND5000UC cpu, ArrayMicroMemory mem) Prepare(Action<CpuND5000UC, ArrayMicroMemory> seed)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            cpu.State.Mpc = NoopEntry;
            MicroSrfConstants.Seed(cpu);
            seed(cpu, mem);
            return (cpu, mem);
        }

        // Runs the instruction stream at Program with a tick cap; returns ticks used.
        private static int RunStream(CpuND5000UC cpu, ArrayMicroMemory mem, byte[] code, int maxTicks)
        {
            cpu.Regs.P = Program;
            for (uint i = 0; i < code.Length; i++)
            {
                mem.Write(Program + i, 1, code[i]);
            }
            for (uint i = 0; i < 16; i++)
            {
                mem.Write(Program + (uint)code.Length + i, 1, 0x03);   // NOOP terminators
            }
            cpu.StepOneMacroInstruction();   // prime
            uint endP = Program + (uint)code.Length;
            int ticks = 0;
            while (ticks < maxTicks && !(cpu.Regs.P > endP && cpu.State.Mpc == NoopEntry))
            {
                cpu.Tick();
                ticks++;
            }
            return ticks;
        }

        private static byte[] Abs(uint address)
            => new[] { (byte)(address >> 24), (byte)(address >> 16), (byte)(address >> 8), (byte)address };

        // BI SET1 $abs+ (W4): 0xFC 0x86 0xE3 <abs>      (374 206 343 ...)
        private static byte[] BiSet1AbsW4(uint address)
        {
            byte[] a = Abs(address);
            return new byte[] { 0xFC, 0x86, 0xE3, a[0], a[1], a[2], a[3] };
        }

        // BI2 := $abs+ (W3): 0xFC 0x05 0xE2 <abs>       (374 005 342 ...)
        private static byte[] Bi2LoadAbsW3(uint address)
        {
            byte[] a = Abs(address);
            return new byte[] { 0xFC, 0x05, 0xE2, a[0], a[1], a[2], a[3] };
        }

        [TestCase(0u)]
        [TestCase(1u)]
        [TestCase(7u)]
        [TestCase(8u)]
        [TestCase(10u)]
        [TestCase(21u)]
        public void BiSet1_ThenBi2Load_ThroughPostIndexedAbsolute_RoundTrips(uint bitIndex)
        {
            var (cpu, mem) = Prepare((c, m) =>
            {
                for (uint i = 0; i < 8; i++) m.Write(Table + i, 1, 0);
                c.Regs.Wrf[3] = bitIndex;   // W4 = index for the store
                c.Regs.Wrf[2] = bitIndex;   // W3 = index for the load
                c.Regs.Wrf[1] = 0xDEADBEEF; // W2 = load target
            });

            int t1 = RunStream(cpu, mem, BiSet1AbsW4(Table), 4000);
            Assert.That(t1, Is.LessThan(4000), $"bi set1 $abs+ did not complete: P=0x{cpu.Regs.P:X8} Mpc=0o{Convert.ToString(cpu.State.Mpc, 8)}");

            // The byte pattern: bit 0 = MSB of byte 0 (7-(idx&7) is the PABABM position).
            uint byteIx = bitIndex / 8;
            uint expectByte = (uint)(0x80 >> (int)(bitIndex % 8));
            var dump = new System.Text.StringBuilder();
            for (uint i = 0; i < 4; i++) dump.Append($"{mem.Read(Table + i, 1):X2} ");
            Assert.That(mem.Read(Table + byteIx, 1), Is.EqualTo(expectByte), $"byte {byteIx} after bi set1 of bit {bitIndex}; table bytes: {dump}");
            for (uint i = 0; i < 4; i++)
            {
                if (i != byteIx) Assert.That(mem.Read(Table + i, 1), Is.EqualTo(0u), $"byte {i} must be untouched; table bytes: {dump}");
            }

            cpu.State.Mpc = NoopEntry;
            int t2 = RunStream(cpu, mem, Bi2LoadAbsW3(Table), 4000);
            Assert.That(t2, Is.LessThan(4000), $"bi2 := $abs+ did not complete: P=0x{cpu.Regs.P:X8} Mpc=0o{Convert.ToString(cpu.State.Mpc, 8)}");
            Assert.That(cpu.Regs.Wrf[1] & 1u, Is.EqualTo(1u), $"W2 after loading bit {bitIndex} that was just set (W2=0x{cpu.Regs.Wrf[1]:X8}); table bytes: {dump}");
        }

        [Test]
        public void Bi2Load_OfAClearBit_ReadsZero()
        {
            var (cpu, mem) = Prepare((c, m) =>
            {
                for (uint i = 0; i < 8; i++) m.Write(Table + i, 1, 0xFF);
                m.Write(Table + 1, 1, 0xDF);     // bit 10 (byte 1, MSB-numbered bit 2) clear
                c.Regs.Wrf[2] = 10;
                c.Regs.Wrf[1] = 0xDEADBEEF;
            });
            int t = RunStream(cpu, mem, Bi2LoadAbsW3(Table), 4000);
            Assert.That(t, Is.LessThan(4000));
            Assert.That(cpu.Regs.Wrf[1] & 1u, Is.EqualTo(0u), $"W2 after loading clear bit 10 (W2=0x{cpu.Regs.Wrf[1]:X8})");
        }
    }
}
