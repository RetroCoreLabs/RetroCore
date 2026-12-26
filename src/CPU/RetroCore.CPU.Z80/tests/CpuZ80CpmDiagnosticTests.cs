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
    /// The Z80 instruction exerciser (zexall/zexdoc), the industry-standard
    /// Z80 correctness benchmark by Frank Cringle, ported from the legacy
    /// <c>Emulated.Tests/Z80/cpu_tests</c> directory.
    /// <list type="bullet">
    /// <item><description><b>zexdoc.com</b> — documented Z80 instructions only. Faster (≈few minutes).</description></item>
    /// <item><description><b>zexall.com</b> — all Z80 instructions including undocumented behaviors. Full ≈10+ minutes.</description></item>
    /// </list>
    /// Both run as standard CP/M <c>.COM</c> programs loaded at <c>$0100</c>;
    /// the same minimal BDOS shim from <c>Cpu8080CpmDiagnosticTests</c> applies.
    /// zexall/zexdoc print one line per sub-test ending with "OK" (success)
    /// or "ERROR" (mismatch against the hardware reference table).
    /// </summary>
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
        private const long MaxInstructions = 5_000_000_000L;   // zexall is heavy

        [Test]
        [Category("LongRunning")]
        [Explicit("zexdoc takes ~minutes to run. Run explicitly.")]
        public void Zexdoc_DocumentedInstructions_AllOk()
        {
            string output = RunDiagnostic("zexdoc.com");
            Assert.That(output, Does.Not.Contain("ERROR").IgnoreCase,
                "zexdoc reported a failing sub-test. Output:\n" + output);
            Assert.That(output, Does.Contain("OK"),
                "zexdoc produced no OK lines. Output:\n" + output);
        }

        [Test]
        [Category("LongRunning")]
        [Explicit("zexall takes ~10+ minutes — full Z80 instruction exerciser including undocumented behaviors. Run explicitly.")]
        public void Zexall_AllInstructionsIncludingUndocumented_AllOk()
        {
            string output = RunDiagnostic("zexall.com");
            Assert.That(output, Does.Not.Contain("ERROR").IgnoreCase,
                "zexall reported a failing sub-test. Output:\n" + output);
            Assert.That(output, Does.Contain("OK"),
                "zexall produced no OK lines. Output:\n" + output);
        }

        // ── Harness ───────────────────────────────────────────────────────────

        private static string RunDiagnostic(string comFileName)
        {
            string testDir = TestContext.CurrentContext.TestDirectory;
            string path = Path.Combine(testDir, "CpmDiagnostics", comFileName);
            if (!File.Exists(path))
            {
                Assert.Ignore("Diagnostic ROM not present in test output: " + path);
                return string.Empty;
            }

            byte[] com = File.ReadAllBytes(path);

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

                if (pc == WarmBoot) break;

                if (pc == BdosEntry)
                {
                    byte fn = machine.Z80.Registers.C;
                    if (fn == BdosExit) break;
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

            return output.ToString();
        }
    }
}
