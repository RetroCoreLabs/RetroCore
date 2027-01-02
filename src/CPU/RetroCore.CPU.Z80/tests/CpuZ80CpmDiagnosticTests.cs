//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.Machines.GenericZ80;
using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests
{
    /// <summary>
    /// The Z80 instruction exerciser (zexall and zexdoc) by Frank Cringle, the industry-standard benchmark of Z80
    /// correctness.
    /// </summary>
    /// <remarks>
    /// The two programs:
    ///  - zexdoc.com: documented Z80 instructions only.
    ///  - zexall.com: all Z80 instructions, including undocumented behaviour.
    /// <para>
    /// The two files are not kept in the source code: each test reads its file from <c>TestData/CpmPrograms</c> in the
    /// data folder and fails when it is not there. Both run as standard CP/M <c>.COM</c> programs loaded at
    /// <c>$0100</c>, with the same minimal BDOS as in <c>Cpu8080CpmDiagnosticTests</c>.
    /// </para>
    /// <para>
    /// The programs print one line per sub-test that ends with "OK" (success) or "ERROR" (mismatch against the hardware
    /// reference table).
    /// </para>
    /// </remarks>
    [TestFixture]
    [Category("CpmDiagnostics")]
    public class CpuZ80CpmDiagnosticTests
    {
        private const ushort CpmTpaStart = 0x0100;
        private const ushort BdosEntry = 0x0005;
        private const ushort WarmBoot = 0x0000;
        private const byte BdosExit = 0x00;
        private const byte BdosPrintChar = 0x02;
        private const byte BdosPrintString = 0x09;
        private const byte StringTerminator = (byte)'$';
        private const int InstructionGroups = 67;

        /// <summary>
        /// Stops a program that never ends. Each of the two programs runs about 5,764,200,000
        /// instructions to its own end, so reaching this number means it hangs.
        /// </summary>
        private const long MaxInstructions = 7_000_000_000L;

        /// <summary>
        /// The folder of the CP/M test programs under <c>TestData</c> in the data folder. The 8080 and CPM80 tests use
        /// the same one.
        /// </summary>
        private const string CpmProgramsArea = "CpmPrograms";

        [Test]
        [Category("LongRunning")]
        [Explicit("zexdoc runs 5.8 billion instructions, about 8 minutes. Run explicitly.")]
        public void Zexdoc_DocumentedInstructions_AllOk()
        {
            AssertEveryGroupIsRight("zexdoc.com");
        }

        [Test]
        [Category("LongRunning")]
        [Explicit("zexall runs 5.8 billion instructions, about 8 minutes: all flags, also the undocumented ones. Run explicitly.")]
        public void Zexall_AllInstructionsIncludingUndocumented_AllOk()
        {
            AssertEveryGroupIsRight("zexall.com");
        }

        // ── Harness ───────────────────────────────────────────────────────────

        /// <summary>
        /// Run one of the two programs to its own end and check its text: "Tests complete" is
        /// printed after the last of the 67 instruction groups, and each group ends in OK.
        /// </summary>
        /// <param name="comFileName">
        /// Name of the program file.
        /// </param>
        private static void AssertEveryGroupIsRight(string comFileName)
        {
            string output = RunDiagnostic(comFileName);
            TestContext.Out.WriteLine(output);
            Assert.That(output, Does.Not.Contain("ERROR").IgnoreCase, comFileName + " found a wrong group");
            Assert.That(output, Does.Contain("Tests complete"), comFileName + " ended before its last group");
            Assert.That(output.Split("  OK").Length - 1, Is.EqualTo(InstructionGroups), comFileName + ": groups with OK");
        }

        /// <summary>
        /// Runs a CP/M program until it ends itself (warm boot or BDOS call 0). Running out of
        /// <see cref="MaxInstructions"/> fails the test.
        /// </summary>
        /// <param name="comFileName">
        /// Name of the program file.
        /// </param>
        /// <returns>
        /// What the program printed.
        /// </returns>
        private static string RunDiagnostic(string comFileName)
        {
            // The exerciser programs are other people's work and are not kept in the source
            // code. They are read from <data folder>/TestData/CpmPrograms; a missing file fails
            // the test with a text that names that folder and the file.
            byte[] com = RetroCore.Testing.TestDataFiles.Bytes(CpmProgramsArea, comFileName);

            GenericZ80Machine machine = new GenericZ80Machine();
            // Plant safety + load .COM at $0100.
            machine.Bus.WriteMemory(BdosEntry, 0xC9);   // RET (placeholder)
            machine.Bus.WriteMemory(WarmBoot, 0x76);    // HALT (placeholder)
            for (int i = 0; i < com.Length; i++)
            {
                machine.Bus.WriteMemory((uint)(CpmTpaStart + i), com[i]);
            }

            machine.Z80.Registers.PC = CpmTpaStart;
            machine.Z80.Registers.SP = 0xFFFF;
            machine.Cpu.ClearStopMode();

            StringBuilder output = new StringBuilder();
            long executed = 0;

            while (executed < MaxInstructions)
            {
                ushort pc = (ushort)machine.Z80.Registers.PC;

                if (pc == WarmBoot) return output.ToString();

                if (pc == BdosEntry)
                {
                    byte fn = machine.Z80.Registers.C;
                    if (fn == BdosExit) return output.ToString();
                    if (fn == BdosPrintChar)
                    {
                        output.Append((char)machine.Z80.Registers.E);
                    }
                    else if (fn == BdosPrintString)
                    {
                        ushort de = (ushort)((machine.Z80.Registers.D << 8) | machine.Z80.Registers.E);
                        for (int i = 0; i < 0x10000; i++)
                        {
                            byte b = machine.Bus.ReadMemory((uint)(ushort)(de + i));
                            if (b == StringTerminator) break;
                            output.Append((char)b);
                        }
                    }

                    // Force RET — pop return PC from stack.
                    ushort sp = machine.Z80.Registers.SP;
                    byte lo = machine.Bus.ReadMemory(sp);
                    byte hi = machine.Bus.ReadMemory((uint)(ushort)(sp + 1));
                    machine.Z80.Registers.SP = (ushort)(sp + 2);
                    machine.Z80.Registers.PC = (ushort)(lo | (hi << 8));
                    continue;
                }

                machine.Z80.ExecuteOne();
                executed++;
            }

            Assert.Fail(comFileName + " did not end within " + MaxInstructions + " instructions. Output:\n" + output);
            return string.Empty;
        }
    }
}
