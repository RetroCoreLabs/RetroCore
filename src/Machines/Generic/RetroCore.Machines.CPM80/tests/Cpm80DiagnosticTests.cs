//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.CPM80.Tests
{
    /// <summary>
    /// Integration tests that run the well-known Intel 8080 diagnostic
    /// <c>.COM</c> binaries (<c>8080PRE</c>, <c>TST8080</c>) through the
    /// CPM80 machine end to end. These are the <b>acid test</b> for the
    /// Cpu8080 port — the binaries exercise essentially every documented
    /// opcode and print an unambiguous pass/fail message on completion.
    ///
    /// <para><b>Proof of correctness</b>: the diagnostics print their own
    /// pass message (<c>"8080 Preliminary tests complete"</c> for 8080PRE,
    /// <c>"CPU IS OPERATIONAL"</c> for TST8080). If any single instruction
    /// produced a wrong result, those strings would never appear — the
    /// binaries internally compare computed results against hard-coded
    /// expected values and halt on mismatch.</para>
    ///
    /// <para><b>Instruction-count golden numbers differ from the reference
    /// emulator by a small offset</b>. The reference (superzazu/8080) uses
    /// an OUT-port BDOS shim: CPM-program-CALLs to <c>0x0005</c> execute a
    /// real <c>OUT 1, A</c> followed by a real <c>RET</c>, so each BDOS
    /// round-trip counts as <i>two</i> real instructions on top of the
    /// <c>CALL</c>. CPM80Machine traps the BDOS call in C# and replaces the
    /// <c>OUT</c> with direct handler invocation — saving one instruction
    /// per BDOS call. For 8080PRE that's 2 saved (1061 reference → 1059
    /// CPM80); for TST8080 it's 3 saved (651 → 648). This offset is
    /// deterministic and fully explained.</para>
    ///
    /// <para>The <c>.COM</c> files ship in the monorepo at
    /// <c>Emulated.Tests\I8080\cpu_tests\</c>; the test csproj links them
    /// into this package's output folder. Tests gracefully skip when the
    /// file is not present (external consumers of the NuGet package).</para>
    /// </summary>
    [TestFixture]
    public class Cpm80DiagnosticTests
    {
        [Test]
        public void Test_8080PRE_PrintsPassMessage_AndRetiresExpectedInstructions()
        {
            string path = Path.Combine(TestContext.CurrentContext.TestDirectory, "cpu_tests", "8080PRE.COM");
            if (!File.Exists(path))
            {
                Assert.Ignore($"Diagnostic binary not present: {path}.");
            }

            byte[] com = File.ReadAllBytes(path);
            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.LoadCom(com);

            long retired = m.Run(maxInstructions: 10_000_000);

            TestContext.Out.WriteLine($"8080PRE retired {retired} instructions; cycles={m.Intel8080.TotalCycles}; output=<{m.ConsoleOutput}>");

            // Diagnostic self-check — the binary prints "complete" only on success.
            Assert.That(m.ConsoleOutput, Does.Contain("8080 Preliminary tests complete"),
                "8080PRE prints its success string only when every sub-test matches hard-coded expected values.");
            Assert.That(m.ConsoleOutput, Does.Not.Contain("FAIL"));

            // Instruction-count golden: 1059 for CPM80Machine. See class-level comment for
            // the offset explanation. Deterministic across machines and .NET versions —
            // any drift indicates a semantics regression in the CPU.
            Assert.That(retired, Is.EqualTo(1059),
                "8080PRE retires exactly 1059 instructions through CPM80Machine. Reference: 1061.");

            // Cycle count — tolerant to small per-instruction cycle-table drift. Reference:
            // 7817 cycles. Our ±3% window (7580..8051) catches catastrophic cycle-table
            // corruption without failing on the ~1% sub-instruction drift we currently carry.
            Assert.That(m.Intel8080.TotalCycles, Is.InRange(7580L, 8051L),
                "Cycle drift >3% from reference 7817 indicates the 8080 cycle table has regressed.");

            Assert.That(m.Terminated, Is.True);
            Assert.That(m.RunState, Is.EqualTo(MachineRunState.Halted));
        }

        [Test]
        public void Test_TST8080_PrintsCpuIsOperational_AndRetiresExpectedInstructions()
        {
            string path = Path.Combine(TestContext.CurrentContext.TestDirectory, "cpu_tests", "TST8080.COM");
            if (!File.Exists(path))
            {
                Assert.Ignore($"Diagnostic binary not present: {path}.");
            }

            byte[] com = File.ReadAllBytes(path);
            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.LoadCom(com);

            long retired = m.Run(maxInstructions: 10_000_000);

            TestContext.Out.WriteLine($"TST8080 retired {retired} instructions; cycles={m.Intel8080.TotalCycles}; output=<{m.ConsoleOutput}>");

            // Diagnostic self-check — "CPU IS OPERATIONAL" is printed only after every
            // sub-test inside the binary has produced the expected result.
            Assert.That(m.ConsoleOutput, Does.Contain("CPU IS OPERATIONAL"),
                "TST8080 prints 'CPU IS OPERATIONAL' only when every internal sub-test passes.");

            // CPM80Machine golden: 648 instructions. Reference (superzazu): 651.
            // Offset = 3 BDOS calls × 1 saved OUT per call.
            Assert.That(retired, Is.EqualTo(648),
                "TST8080 retires exactly 648 instructions through CPM80Machine. Reference: 651.");

            // Cycle count tolerance ±3% around the reference 4924.
            Assert.That(m.Intel8080.TotalCycles, Is.InRange(4776L, 5072L),
                "Cycle drift >3% from reference 4924 indicates the 8080 cycle table has regressed.");

            Assert.That(m.Terminated, Is.True);
        }
    }
}
