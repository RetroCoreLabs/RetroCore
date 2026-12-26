//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using RetroCore.Machines.Base;
using RetroCore.Desktop.Hosting;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The RISC-V course's debug step, run through the app's host: <c>--dap --machine</c> creates
    /// the machine without running it, the lab script loads the program, and the console's
    /// <c>break.set</c> + <c>cpu.continue</c> stop it on the program's first instruction. This is
    /// what lets one lab page give the same command line for the app and for retrocore-cli.
    /// </summary>
    [TestFixture]
    public sealed class LabDebugStartTests
    {
        [Test]
        public void HeldMachine_RunsNothing_UntilContinued_ThenStopsAtTheBreakpoint()
        {
            string elf = FindLabFile(Path.Combine("00-registers", "registers-rv32.elf"));
            string script = Path.Combine(TestContext.CurrentContext.WorkDirectory, "lab00-run.txt");
            File.WriteAllText(script, "machine.load " + elf + Environment.NewLine);

            RetroCoreHost.SuppressBackgroundServices = true;
            RetroCoreHost host = new RetroCoreHost();
            List<string> lines = new List<string>();
            host.Output.LineEmitted += (line, isError) => lines.Add((isError ? "ERR " : string.Empty) + line);
            try
            {
                // What MainWindow does for --dap --machine riscv32-bare --script <run.txt>.
                Assert.That(host.CreateMachine("riscv32-bare"), Is.True, "machine.create failed");
                host.Engine.Debug.EnableTcp(0);
                host.Engine.Debug.Session!.WaitForClient = true;
                Assert.That(host.RunScript(script), Is.True, "the lab script failed: " + string.Join(" | ", lines));

                Thread.Sleep(300);
                long ran = 0;
                host.Engine.Invoke(() => ran = host.Engine.CurrentMachine!.Cpu!.TotalInstructionsExecuted);
                Assert.That(ran, Is.EqualTo(0L), "the held machine ran before anyone continued it");

                // The lab's step 3.1, typed at the console.
                Assert.That(host.RunCommand("break.set 0x80000000"), Is.True, "break.set failed: " + string.Join(" | ", lines));
                Assert.That(host.RunCommand("cpu.continue"), Is.True, "cpu.continue failed: " + string.Join(" | ", lines));

                uint pc = 0;
                bool stopped = false;
                Stopwatch clock = Stopwatch.StartNew();
                while (!stopped && clock.ElapsedMilliseconds < 5000)
                {
                    Thread.Sleep(25);
                    stopped = !host.Engine.AutoRun;
                }
                host.Engine.Invoke(() => pc = host.Engine.CurrentMachine!.Cpu!.CpuRegisters!.PC);
                Assert.That(stopped, Is.True, "the breakpoint never stopped the machine");
                Assert.That(pc, Is.EqualTo(0x80000000u), "stopped somewhere other than the program's first instruction");

                // Step 3.3: three steps run li a0,5 / li a1,-3 / add a2,a0,a1.
                for (int i = 0; i < 3; i++)
                {
                    Assert.That(host.RunCommand("cpu.step"), Is.True, "cpu.step failed: " + string.Join(" | ", lines));
                }
                lines.Clear();
                Assert.That(host.RunCommand("cpu.reg a2"), Is.True);
                Assert.That(string.Join("\n", lines), Does.Contain("a2 = 0x2"), "a2 after three steps");
            }
            finally
            {
                host.Engine.Debug.DisableTcp();
                host.Shutdown();
            }
        }

        // The lab files the RISC-V machine's tests use; the package is found by its name, and a
        // missing file throws.
        private static string FindLabFile(string relative)
        {
            return RetroCore.Testing.RepoFolders.PackagePath("RetroCore.Machines.RiscV", "tests", "assets", "labs", relative);
        }
    }
}
