//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// MILESTONE 6 differential oracle: both CPUs run with EQUIVALENT MMU
    /// configurations - the same logical-to-physical page mapping for data
    /// segment 0, each through its OWN table format (classic 16-bit
    /// capability/PST/index entries for the microword engine, the functional
    /// CpuND500's 32-bit guest-PST + shadow-capability model for the answer
    /// key; the formats genuinely differ - see TICK-MODEL milestone 6). The
    /// microword side takes a REAL TSB-miss micro trap on the first data
    /// access of every case (the sorter + the 012067+ walker + restart run
    /// end to end inside the run budget); the functional side translates
    /// inline. Zero diverge required.
    /// </summary>
    [TestFixture]
    public class DifferentialOracleMmuTests
    {
        // Two mapped logical pages in data segment 0. The physical pages are
        // chosen clear of the tables (PST at 0, index page 1, DIT page 2) and
        // the program (0x5000 = page 10).
        private static readonly OracleRunner.MmuPage[] Map =
        {
            new OracleRunner.MmuPage(4, 16),        // LA 0x2000-0x27FF -> phys 0x8000-0x87FF
            new OracleRunner.MmuPage(5, 20),        // LA 0x2800-0x2FFF -> phys 0xA000-0xA7FF
        };

        private const uint La0 = 4 * 2048 + 0x30;   // logical 0x2030
        private const uint Ph0 = 16 * 2048 + 0x30;  // physical 0x8030
        private const uint La1 = 5 * 2048 + 0x14;   // logical 0x2814
        private const uint Ph1 = 20 * 2048 + 0x14;  // physical 0xA014

        private static void RunCase(OracleRunner.Tally tally, string name, byte[] code,
            OracleState seed, OracleRunner.MemCell[]? memSeed = null, OracleRunner.MemCell[]? memCheck = null)
        {
            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, memSeed, memCheck, Map);
            tally.Count(name, r);
        }

        /// <summary>W loads through translated absolute and local (B-relative)
        /// operands - the value must come from the PHYSICAL page on both sides.</summary>
        [Test]
        public void Oracle_TranslatedLoads()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("MMU W:= loads");
            uint[] values = { 0x00000000u, 0x12345678u, 0xFFFFFFFFu, 0x80000000u, 0x00CAFE01u };
            for (int i = 0; i < values.Length; i++)
            {
                OracleState s = new OracleState { B = La0 - 0x10 };
                // W1 := absolute La0 (memory is seeded at the PHYSICAL address -
                // only a translating CPU finds it).
                RunCase(tally, $"W1:=abs {values[i]:X8}",
                    new byte[] { 0x0C, 0xC4, (byte)(La0 >> 24), (byte)(La0 >> 16), (byte)(La0 >> 8), (byte)(La0 & 0xFF) },
                    s,
                    new[] { new OracleRunner.MemCell(Ph0, 4, values[i]) });

                // W2 := local :B (ea = B + 0x10 = La0).
                RunCase(tally, $"W2:=local:B {values[i]:X8}",
                    new byte[] { 0x0D, 0xC1, 0x10 }, s,
                    new[] { new OracleRunner.MemCell(Ph0, 4, values[i]) });
            }
            tally.AssertAndPrint();
        }

        /// <summary>W stores through translated operands - the bytes must land at
        /// the PHYSICAL page on both sides (checked there).</summary>
        [Test]
        public void Oracle_TranslatedStores()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("MMU =: stores");
            uint[] values = { 0x11223344u, 0xDEADBEEFu, 0x00000001u, 0xFFFF0000u };
            for (int i = 0; i < values.Length; i++)
            {
                OracleState s = new OracleState { B = La1 - 4 };
                s.X[0] = values[i];
                // W1 =: absolute La1 (checked at PHYSICAL Ph1).
                RunCase(tally, $"W1=:abs {values[i]:X8}",
                    new byte[] { 0x20, 0xC4, (byte)(La1 >> 24), (byte)(La1 >> 16), (byte)(La1 >> 8), (byte)(La1 & 0xFF) },
                    s, null,
                    new[] { new OracleRunner.MemCell(Ph1, 4, 0) });

                // W1 =: local :B (ea = B + 4 = La1).
                RunCase(tally, $"W1=:local:B {values[i]:X8}",
                    new byte[] { 0x20, 0xC1, 0x04 }, s, null,
                    new[] { new OracleRunner.MemCell(Ph1, 4, 0) });
            }
            tally.AssertAndPrint();
        }

        /// <summary>Memory-operand arithmetic through translation, spanning BOTH
        /// mapped pages (two walks in one instruction's decode: operand page +
        /// second case's page) - flags compared too.</summary>
        [Test]
        public void Oracle_TranslatedArithmetic()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("MMU W+ memory");
            (uint reg, uint mem)[] cases =
            {
                (5u, 7u),
                (0xFFFFFFFFu, 1u),          // carry + zero
                (0x7FFFFFFFu, 1u),          // overflow
                (0x80000000u, 0x80000000u), // carry + overflow
            };
            for (int i = 0; i < cases.Length; i++)
            {
                OracleState s = new OracleState();
                s.X[1] = cases[i].reg;
                // W2 + absolute La0.
                RunCase(tally, $"W2+abs {cases[i].reg:X8}+{cases[i].mem:X8}",
                    new byte[] { 0x55, 0xC4, (byte)(La0 >> 24), (byte)(La0 >> 16), (byte)(La0 >> 8), (byte)(La0 & 0xFF) },
                    s,
                    new[] { new OracleRunner.MemCell(Ph0, 4, cases[i].mem) });

                // W2 + absolute La1 (the OTHER page - its own walk).
                RunCase(tally, $"W2+abs(p5) {cases[i].reg:X8}+{cases[i].mem:X8}",
                    new byte[] { 0x55, 0xC4, (byte)(La1 >> 24), (byte)(La1 >> 16), (byte)(La1 >> 8), (byte)(La1 & 0xFF) },
                    s,
                    new[] { new OracleRunner.MemCell(Ph1, 4, cases[i].mem) });
            }
            tally.AssertAndPrint();
        }

        /// <summary>Read-modify-write (INCR) through translation: decode probe +
        /// ORMEM read + ORMEM write on the same translated page.</summary>
        [Test]
        public void Oracle_TranslatedIncr()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("MMU W INCR memory");
            uint[] values = { 0u, 41u, 0xFFFFFFFFu, 0x7FFFFFFFu };
            for (int i = 0; i < values.Length; i++)
            {
                OracleState s = new OracleState();
                // W INCR absolute La0 (opcode 117B = 0x4F, operand-destination shape).
                RunCase(tally, $"INCR {values[i]:X8}",
                    new byte[] { 0x4F, 0xC4, (byte)(La0 >> 24), (byte)(La0 >> 16), (byte)(La0 >> 8), (byte)(La0 & 0xFF) },
                    s,
                    new[] { new OracleRunner.MemCell(Ph0, 4, values[i]) },
                    new[] { new OracleRunner.MemCell(Ph0, 4, 0) });
            }
            tally.AssertAndPrint();
        }
    }
}
