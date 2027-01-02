//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// D FCONR and F AXI end in the FPU's double-to-single convert with rounding (EX,DTOFR in
    /// CONT-STORE-10611), as ND-05.009.4 7.2.7 and the ND-500 course NEC-01 page 69 say. The same
    /// checks as nd500x test/test_fconr_axi.c (commit 48da050).
    /// </summary>
    /// <remarks>
    /// <para>The rule (7.2.7): L the last kept mantissa bit, G the next bit, St the OR of all bits
    /// below G; "if G=1 and (St=1 or L=1) then add one to the least significant bit of
    /// mantissa".</para>
    /// <para>Layout (7.2.5/7.2.6): single = sign(1) exponent(9) mantissa(22), double = sign(1)
    /// exponent(9) mantissa(54); the same exponent, so a double turns into a single by keeping the
    /// top 22 of its 54 mantissa bits: L is bit 32, G is bit 31, St is bits 0-30. The reference
    /// below works on those bit fields directly and shares no code with ND500ExactFloat.</para>
    /// <para>The instructions run through the decoder and the dispatch table, with operands in
    /// memory (absolute addresses, address code C4), so the test covers the path a guest program
    /// takes.</para>
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    [Category("Float")]
    public class TestND500_FconrAxiRounding
    {
        private const uint CodeAddr = 0x1000;
        private const uint SrcAddr = 0x2000;
        private const uint DstAddr = 0x2100;
        private const uint IntAddr = 0x2200;

        private static ulong D(uint sign, uint exp, ulong mant) => ((ulong)sign << 63) | ((ulong)exp << 54) | mant;

        private static uint F(uint sign, uint exp, uint mant) => (sign << 31) | (exp << 22) | mant;

        /// <summary>7.2.7 on the bit fields: double to single, no overflow handling.</summary>
        private static uint RefDToF(ulong d)
        {
            if (((d >> 54) & 0x1FF) == 0)
            {
                return 0;                                    // 7.2.6: exactly zero
            }

            uint sign = (uint)(d >> 63);
            uint exponent = (uint)((d >> 54) & 0x1FF);
            ulong mant = d & ((1UL << 54) - 1);
            uint kept = (uint)(mant >> 32);                  // 22 bits
            bool l = (kept & 1u) != 0;
            bool g = ((mant >> 31) & 1) != 0;
            bool st = (mant & 0x7FFFFFFFUL) != 0;
            if (g && (st || l))
            {
                kept++;
                if (kept == (1u << 22))
                {
                    kept = 0;                                // the mantissa carried out
                    exponent++;
                }
            }

            return (sign << 31) | (exponent << 22) | kept;
        }

        /// <summary>
        /// F AXI with n = 2: the microcode squares in double (exact: 23 + 23 bits fit in 55) and
        /// then converts with rounding, so the result is a*a rounded once by 7.2.7.
        /// </summary>
        private static uint RefSquare(uint a)
        {
            uint exponent = (a >> 22) & 0x1FF;
            if (exponent == 0)
            {
                return 0;
            }

            ulong s = (1UL << 22) | (a & 0x3FFFFF);          // 23 bits
            ulong p = s * s;                                 // 45 or 46 bits
            int e = 2 * ((int)exponent - 256);
            int bits = (p >> 45) != 0 ? 46 : 45;
            if (bits == 45)
            {
                e -= 1;                                      // 0.5 <= M < 1 again
            }

            int drop = bits - 23;
            ulong kept = p >> drop;
            bool l = (kept & 1) != 0;
            bool g = ((p >> (drop - 1)) & 1) != 0;
            bool st = (p & ((1UL << (drop - 1)) - 1)) != 0;
            if (g && (st || l))
            {
                kept++;
                if ((kept >> 23) != 0)
                {
                    kept >>= 1;
                    e++;
                }
            }

            return ((uint)(e + 256) << 22) | (uint)(kept & 0x3FFFFF);
        }

        private static void Write32(RetroCore.SystemBus.SystemBus mem, uint addr, uint v)
        {
            mem.WriteMemory(addr, (byte)(v >> 24));
            mem.WriteMemory(addr + 1, (byte)(v >> 16));
            mem.WriteMemory(addr + 2, (byte)(v >> 8));
            mem.WriteMemory(addr + 3, (byte)v);
        }

        private static uint Read32(RetroCore.SystemBus.SystemBus mem, uint addr)
        {
            return ((uint)mem.ReadMemory(addr) << 24) | ((uint)mem.ReadMemory(addr + 1) << 16)
                | ((uint)mem.ReadMemory(addr + 2) << 8) | mem.ReadMemory(addr + 3);
        }

        private static CpuND500 NewCpu(out RetroCore.SystemBus.SystemBus mem)
        {
            mem = TestMemory.Create(512 * 1024);
            var cpu = new CpuND500(new Registers(), mem);
            cpu.regs.ST1 = 0;
            return cpu;
        }

        private static void Run(CpuND500 cpu, RetroCore.SystemBus.SystemBus mem, byte[] code)
        {
            for (int i = 0; i < code.Length; i++)
            {
                mem.WriteMemory(CodeAddr + (uint)i, code[i]);
            }

            cpu.regs.PC = CodeAddr;
            int guard = 0;
            do
            {
                cpu.ExecuteOne();
                guard++;
                Assert.That(guard, Is.LessThan(10000), "instruction did not finish");
            }
            while (false);

            Assert.That(cpu.regs.PC, Is.EqualTo(CodeAddr + (uint)code.Length), "the instruction did not complete");
        }

        /// <summary>D FCONR $SRC,$DST: FE 84, then two absolute operands (C4 + 32-bit address).</summary>
        private static uint DoFconr(ulong d, out uint st1)
        {
            CpuND500 cpu = NewCpu(out RetroCore.SystemBus.SystemBus mem);
            Write32(mem, SrcAddr, (uint)(d >> 32));          // high word first
            Write32(mem, SrcAddr + 4, (uint)d);
            Write32(mem, DstAddr, 0xDEADBEEF);
            byte[] code =
            {
                0xFE, 0x84,
                0xC4, 0x00, 0x00, (byte)(SrcAddr >> 8), (byte)(SrcAddr & 0xFF),
                0xC4, 0x00, 0x00, (byte)(DstAddr >> 8), (byte)(DstAddr & 0xFF),
            };
            Run(cpu, mem, code);
            st1 = cpu.regs.ST1;
            return Read32(mem, DstAddr);
        }

        /// <summary>F1 AXI $SRC,$INT: FC C0, a single in memory, n a word in memory; result in F1.</summary>
        private static uint DoFAxi(uint a, int n, out uint st1, out Registers regs)
        {
            CpuND500 cpu = NewCpu(out RetroCore.SystemBus.SystemBus mem);
            Write32(mem, SrcAddr, a);
            Write32(mem, IntAddr, (uint)n);
            cpu.regs.A1 = 0xDEADBEEF;
            byte[] code =
            {
                0xFC, 0xC0,
                0xC4, 0x00, 0x00, (byte)(SrcAddr >> 8), (byte)(SrcAddr & 0xFF),
                0xC4, 0x00, 0x00, (byte)(IntAddr >> 8), (byte)(IntAddr & 0xFF),
            };
            Run(cpu, mem, code);
            st1 = cpu.regs.ST1;
            regs = cpu.regs;
            return cpu.regs.A1;
        }

        private static uint DoFAxi(uint a, int n, out uint st1) => DoFAxi(a, n, out st1, out _);

        private static bool Fo(Registers regs) => regs.ST.FO;

        // ---- D FCONR: the rounding rule of 7.2.7

        private static readonly object[] FconrRows =
        {
            new object[] { D(0, 257, 0), "1.0 exact" },
            new object[] { D(0, 257, 0x0000000080000000UL), "G=1 St=0 L=0: half, stays (tie to even)" },
            new object[] { D(0, 257, 0x0000000180000000UL), "G=1 St=0 L=1: half, up (tie to even)" },
            new object[] { D(1, 257, 0x0000000180000000UL), "negative, G=1 St=0 L=1: up in magnitude" },
            new object[] { D(0, 257, 0x0000000080000001UL), "G=1 St=1 L=0: up" },
            new object[] { D(0, 257, 0x000000007FFFFFFFUL), "G=0 St=1: cut" },
            new object[] { D(0, 257, 0x0000000100000000UL), "only L set: exact" },
            new object[] { D(0, 255, 0x15555555555555UL), "1/3 as the double 7.2.7 gives" },
            new object[] { D(0, 247, 0x0189374BC6A7EFUL), "about 1.0E-3" },
            new object[] { D(0, 300, 0x3FFFFF80000000UL), "all 22 ones and G=1: carries into the exponent" },
            new object[] { D(1, 300, 0x3FFFFF80000000UL), "negative carry into the exponent" },
            new object[] { D(0, 1, 0x00000040000000UL), "smallest exponent" },
        };

        [TestCaseSource(nameof(FconrRows))]
        public void DFconr_rounds_once_by_7_2_7(ulong d, string what)
        {
            uint got = DoFconr(d, out _);
            Assert.That(got, Is.EqualTo(RefDToF(d)), what + ": got 0x" + got.ToString("X8"));
        }

        [Test]
        public void DFconr_no_FO_on_ordinary_values()
        {
            for (int i = 0; i < FconrRows.Length; i++)
            {
                ulong d = (ulong)((object[])FconrRows[i])[0];
                CpuND500 cpu = NewCpu(out RetroCore.SystemBus.SystemBus mem);
                Write32(mem, SrcAddr, (uint)(d >> 32));
                Write32(mem, SrcAddr + 4, (uint)d);
                byte[] code =
                {
                    0xFE, 0x84,
                    0xC4, 0x00, 0x00, (byte)(SrcAddr >> 8), (byte)(SrcAddr & 0xFF),
                    0xC4, 0x00, 0x00, (byte)(DstAddr >> 8), (byte)(DstAddr & 0xFF),
                };
                Run(cpu, mem, code);
                Assert.That(cpu.regs.ST.FO, Is.False, "no FO for row " + i);
            }
        }

        [Test]
        public void DFconr_by_hand()
        {
            // By hand, so the reference itself is checked too.
            Assert.That(DoFconr(D(0, 257, 0x0000000080000000UL), out _), Is.EqualTo(F(0, 257, 0)), "tie, L=0");
            Assert.That(DoFconr(D(0, 257, 0x0000000180000000UL), out _), Is.EqualTo(F(0, 257, 2)), "tie, L=1");
            Assert.That(DoFconr(D(0, 255, 0x15555555555555UL), out _), Is.EqualTo(0x3FD55555u), "1/3 (G=0: cut)");
            Assert.That(DoFconr(D(0, 300, 0x3FFFFF80000000UL), out _), Is.EqualTo(F(0, 301, 0)), "carry");
        }

        [Test]
        public void DFconr_exponent_zero_gives_zero_and_Z()
        {
            // Exponent field 0 is exactly zero, whatever the sign and mantissa (7.2.6). That is the ND-5000. The ND-500 has such a number as too small, see
            // TestND500_NorskDataTestProgram.
            CpuND500 cpu = NewCpu(out RetroCore.SystemBus.SystemBus mem);
            cpu.Generation = Servicer.Nd500Generation.ND5000;
            ulong d = D(1, 0, 0x123456789ABCDUL);
            Write32(mem, SrcAddr, (uint)(d >> 32));
            Write32(mem, SrcAddr + 4, (uint)d);
            Write32(mem, DstAddr, 0xDEADBEEF);
            byte[] code =
            {
                0xFE, 0x84,
                0xC4, 0x00, 0x00, (byte)(SrcAddr >> 8), (byte)(SrcAddr & 0xFF),
                0xC4, 0x00, 0x00, (byte)(DstAddr >> 8), (byte)(DstAddr & 0xFF),
            };
            Run(cpu, mem, code);
            Assert.That(Read32(mem, DstAddr), Is.EqualTo(0u));
            Assert.That(cpu.regs.ST.Z, Is.True, "exponent 0 sets Z");
        }

        [TestCase(0u, 0x7FFFFFFFu)]
        [TestCase(1u, 0xFFFFFFFFu)]
        public void DFconr_round_out_of_the_largest_single_gives_largest_and_FO(uint sign, uint expected)
        {
            // Exponent 511, all mantissa ones and G=1: the round carries out of the format, so the
            // result is the largest value with the sign and FO (6.5.1).
            CpuND500 cpu = NewCpu(out RetroCore.SystemBus.SystemBus mem);
            ulong d = D(sign, 511, 0x3FFFFF80000000UL);
            Write32(mem, SrcAddr, (uint)(d >> 32));
            Write32(mem, SrcAddr + 4, (uint)d);
            Write32(mem, DstAddr, 0xDEADBEEF);
            byte[] code =
            {
                0xFE, 0x84,
                0xC4, 0x00, 0x00, (byte)(SrcAddr >> 8), (byte)(SrcAddr & 0xFF),
                0xC4, 0x00, 0x00, (byte)(DstAddr >> 8), (byte)(DstAddr & 0xFF),
            };
            Run(cpu, mem, code);
            Assert.That(Read32(mem, DstAddr), Is.EqualTo(expected));
            Assert.That(cpu.regs.ST.FO, Is.True, "FO set");
        }

        [Test]
        public void DFconr_largest_double_with_G0_stays_in_range()
        {
            uint got = DoFconr(D(0, 511, 0x3FFFFF7FFFFFFFUL), out _);
            Assert.That(got, Is.EqualTo(0x7FFFFFFFu), "largest single, cut");
        }

        // ---- F AXI: the end of the loop is the double-to-single convert with rounding

        [TestCase(0x40600000u)]   // F(0,257,0x200000) = 1.5
        [TestCase(0x40400001u)]   // 1 + 2**-22
        [TestCase(0x407FFFFFu)]   // just under 2
        [TestCase(0x405A2B3Cu)]
        [TestCase(0x3EAF0F0Fu)]   // F(0,250,0x2F0F0F)
        [TestCase(0x404B5000u)]   // s = 2**11 * odd: a*a is a tie
        [TestCase(0x4056A800u)]
        [TestCase(0x41BA5A5Au)]   // F(0,262,0x3A5A5A)
        public void FAxi_square_is_rounded_once(uint a)
        {
            uint got = DoFAxi(a, 2, out _);
            Assert.That(got, Is.EqualTo(RefSquare(a)), "a=0x" + a.ToString("X8") + " ** 2, got 0x" + got.ToString("X8"));
        }

        [Test]
        public void FAxi_encodings_of_the_cases_are_right()
        {
            // The TestCase constants above were written as hex; prove they are the F() rows of the
            // C test, so the cases are the same ones.
            Assert.That(F(0, 257, 0x200000), Is.EqualTo(0x40600000u));
            Assert.That(F(0, 257, 0x000001), Is.EqualTo(0x40400001u));
            Assert.That(F(0, 257, 0x3FFFFF), Is.EqualTo(0x407FFFFFu));
            Assert.That(F(0, 257, 0x1A2B3C), Is.EqualTo(0x405A2B3Cu));
            Assert.That(F(0, 250, 0x2F0F0F), Is.EqualTo(0x3EAF0F0Fu));
            Assert.That(F(0, 257, 0x0B5000), Is.EqualTo(0x404B5000u));
            Assert.That(F(0, 257, 0x16A800), Is.EqualTo(0x4056A800u));
            Assert.That(F(0, 262, 0x3A5A5A), Is.EqualTo(0x41BA5A5Au));
        }

        [Test]
        public void FAxi_special_cases()
        {
            Assert.That(DoFAxi(F(1, 257, 0x200000), 2, out _), Is.EqualTo(RefSquare(F(0, 257, 0x200000))), "(-1.5) ** 2 is positive");
            Assert.That(DoFAxi(F(0, 257, 0x200000), 1, out _), Is.EqualTo(F(0, 257, 0x200000)), "a ** 1 = a");
            Assert.That(DoFAxi(F(0, 257, 0x200000), 0, out _), Is.EqualTo(F(0, 257, 0)), "a ** 0 = 1.0");
            Assert.That(DoFAxi(F(0, 258, 0), -1, out _), Is.EqualTo(F(0, 256, 0)), "2.0 ** -1 = 0.5");

            // 3.0 ** -1: the double divide gives 1/3 rounded at 55 bits; its top 23 bits are
            // 0.10101...01 and G is 0, so the single is cut.
            Assert.That(DoFAxi(F(0, 258, 0x200000), -1, out _), Is.EqualTo(0x3FD55555u), "3.0 ** -1");
            Assert.That(DoFAxi(0, 3, out _), Is.EqualTo(0u), "0 ** 3 = 0");
        }

        [Test]
        public void FAxi_overflow_gives_largest_with_sign_and_FO()
        {
            // A large power overflows: the largest value with the sign, FO.
            uint got = DoFAxi(F(1, 400, 0), 3, out _, out Registers regs);
            Assert.That(got, Is.EqualTo(0xFFFFFFFFu), "(-big) ** 3 overflows negative");
            Assert.That(Fo(regs), Is.True, "FO set");
        }
    }
}
