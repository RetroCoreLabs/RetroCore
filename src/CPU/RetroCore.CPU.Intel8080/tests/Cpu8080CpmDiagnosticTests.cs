//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.Machines.Generic8080;
using NUnit.Framework;

namespace RetroCore.CPU.Intel8080.Tests
{
    /// <summary>
    /// Industry-standard 8080 CPU correctness diagnostics, ported from the legacy
    /// <c>Emulated.Tests/I8080/cpu_tests</c> directory.
    /// <list type="bullet">
    /// <item><description><b>TST8080.COM</b> — quick smoke (≈3 seconds). Microcosm's original test, prints "CPU IS OPERATIONAL".</description></item>
    /// <item><description><b>8080PRE.COM</b> — preliminary exerciser, ≈1 KB, very fast. Bartholomew Furrow's pre-flight.</description></item>
    /// <item><description><b>CPUTEST.COM</b> — SuperSoft Associates' extensive diagnostic, prints "CPU TESTS OK" on success.</description></item>
    /// <item><description><b>8080EXM.COM</b> — Ian Bartholomew's full instruction exerciser. ≈30+ seconds. The 8080 equivalent of zexall.</description></item>
    /// </list>
    /// The four files are not kept in the source code: each test reads its file from
    /// <c>&lt;data folder&gt;/TestData/CpmPrograms</c> and fails when it is not there.
    /// All four run as standard CP/M <c>.COM</c> programs loaded at <c>$0100</c>.
    /// A tiny BDOS shim at <c>$0005</c> intercepts function 2 (print char in E)
    /// and function 9 (print $-terminated string at DE) — enough to capture all
    /// diagnostic output. Function 0 (warm boot / exit) terminates the run.
    /// </summary>
    [TestFixture]
    [Category("CpmDiagnostics")]
    public class Cpu8080CpmDiagnosticTests
    {
        // CP/M memory map for .COM:
        //   $0000        — JMP to warm-boot (BIOS) — we trap as program exit.
        //   $0005        — JMP to BDOS — we intercept (CALL 5 lands here).
        //   $0100        — .COM program load address (CP/M TPA start).
        //
        // We don't emulate full CP/M. The harness watches for the CPU to fetch
        // an instruction at $0005 (BDOS entry) or $0000 (warm boot / exit) and
        // services the BDOS call in C# from the register state, then forces a RET.

        private const ushort CpmTpaStart = 0x0100;
        private const ushort BdosEntry = 0x0005;
        private const ushort WarmBoot = 0x0000;
        private const byte BdosExit = 0x00;
        private const byte BdosPrintChar = 0x02;
        private const byte BdosPrintString = 0x09;
        private const byte StringTerminator = (byte)'$';

        // Most instructions a program may take. 8080EXM needs 2,919,050,143, CPUTEST 33,970,946,
        // 8080PRE 1,058 and TST8080 646 (measured). A program that is cut off fails its test.
        private const long MaxInstructions = 3_000_000_000L;

        /// <summary>
        /// The folder of the CP/M test programs under <c>TestData</c> in the data folder
        /// (<c>&lt;data folder&gt;/TestData/CpmPrograms</c>). The Z80 and CPM80 tests use the same one.
        /// </summary>
        private const string CpmProgramsArea = "CpmPrograms";

        [Test]
        [Category("Quick")]
        public void TST8080_RunsToCompletion_AndPrintsCpuIsOperational()
        {
            string output = RunDiagnostic("TST8080.COM");
            Assert.That(output, Does.Contain("CPU IS OPERATIONAL"),
                "TST8080 expected CPU IS OPERATIONAL banner. Got:\n" + output);
        }

        [Test]
        [Category("Quick")]
        public void Pre8080_RunsToCompletion_NoFailureBanner()
        {
            string output = RunDiagnostic("8080PRE.COM");
            Assert.That(output, Does.Not.Contain("FAILED").IgnoreCase,
                "8080PRE printed FAILED. Output:\n" + output);
            Assert.That(output, Does.Contain("8080 Preliminary tests complete"), "8080PRE did not print its last line. Output:\n" + output);
        }

        [Test]
        [Category("Quick")]
        public void CpuTest_RunsToCompletion_AndPrintsCpuTestsOk()
        {
            string output = RunDiagnostic("CPUTEST.COM");
            Assert.That(output, Does.Contain("CPU TESTS OK"),
                "CPUTEST expected 'CPU TESTS OK'. Got:\n" + output);
        }

        [Test]
        [Category("LongRunning")]
        [Explicit("Full 8080 instruction exerciser — runs several minutes. Run explicitly.")]
        public void Cpu8080Exerciser_AllInstructionGroups_Pass()
        {
            string output = RunDiagnostic("8080EXM.COM");
            Assert.That(output, Does.Not.Contain("ERROR").IgnoreCase.And.Not.Contain("FAILED").IgnoreCase,
                "8080EXM reported a failing instruction group. Output:\n" + output);
            Assert.That(output, Does.Contain("Tests complete"), "8080EXM did not print its last line. Output:\n" + output);
        }

        // ── Harness ───────────────────────────────────────────────────────────

        private static string RunDiagnostic(string comFileName)
        {
            // The diagnostic programs are other people's work and are not kept in the source
            // code. They are read from <data folder>/TestData/CpmPrograms; a missing file fails
            // the test with a text that names that folder and the file.
            byte[] com = RetroCore.Testing.TestDataFiles.Bytes(CpmProgramsArea, comFileName);

            Generic8080Machine machine = new Generic8080Machine();
            byte[] memory = machine.Ram.Memory;

            // Plant safety bytes at the BDOS/warm-boot addresses (intercepted before fetch).
            memory[BdosEntry] = 0xC9; // RET
            memory[WarmBoot] = 0x76;  // HLT

            // Load .COM at $0100.
            for (int i = 0; i < com.Length; i++) memory[CpmTpaStart + i] = com[i];

            machine.Intel8080.Registers.State.PC = CpmTpaStart;
            machine.Intel8080.Registers.State.SP = 0xFFFF;
            machine.Cpu.ClearStopMode();

            StringBuilder output = new StringBuilder();
            long executed = 0;
            bool ended = false;

            while (!ended && executed < MaxInstructions)
            {
                ushort pc = (ushort)machine.Intel8080.Registers.State.PC;

                if (pc == WarmBoot)
                {
                    ended = true;
                    continue;
                }

                if (pc == BdosEntry)
                {
                    byte fn = machine.Intel8080.Registers.State.C;
                    if (fn == BdosExit)
                    {
                        ended = true;
                        continue;
                    }
                    if (fn == BdosPrintChar)
                    {
                        output.Append((char)machine.Intel8080.Registers.State.E);
                    }
                    else if (fn == BdosPrintString)
                    {
                        ushort de = (ushort)((machine.Intel8080.Registers.State.D << 8)
                                           | machine.Intel8080.Registers.State.E);
                        for (int i = 0; i < 0x10000; i++)
                        {
                            byte b = memory[(ushort)(de + i)];
                            if (b == StringTerminator) break;
                            output.Append((char)b);
                        }
                    }

                    // Force RET — pop return PC from stack.
                    ushort sp = machine.Intel8080.Registers.State.SP;
                    byte lo = memory[sp];
                    byte hi = memory[(ushort)(sp + 1)];
                    machine.Intel8080.Registers.State.SP = (ushort)(sp + 2);
                    machine.Intel8080.Registers.State.PC = (ushort)(lo | (hi << 8));
                    continue;
                }

                machine.Intel8080.ExecuteOne();
                executed++;
            }

            string captured = output.ToString();
            Assert.That(ended, Is.True, comFileName + " did not come to its end within " + MaxInstructions.ToString("N0")
                + " instructions. Output so far:\n" + captured);

            // Mirror the diagnostic ROM's print buffer to the NUnit test
            // log so `dotnet test --logger "console;verbosity=detailed"` shows
            // the actual banner text (e.g. "MICROCOSM ASSOCIATES 8080/8085 CPU
            // DIAGNOSTIC ... CPU IS OPERATIONAL") instead of just pass/fail.
            TestContext.Out.WriteLine("=== " + comFileName + " — " + executed + " instructions executed ===");
            TestContext.Out.WriteLine(captured);
            TestContext.Out.WriteLine("=== end of " + comFileName + " ===");

            return captured;
        }
    }
}
