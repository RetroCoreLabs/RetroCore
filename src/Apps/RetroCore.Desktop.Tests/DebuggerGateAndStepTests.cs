//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base;
using RetroCore.Desktop.Hosting;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Covers the gated-debugger substance the DebuggerWindow drives: the debug gate is off until a
    /// panel opens, and single-step advances exactly one instruction while paused.
    /// </summary>
    [TestFixture]
    public sealed class DebuggerGateAndStepTests
    {
        // Every host a test makes. A host runs its machine on its own thread until Shutdown, so a
        // host left running keeps a machine going for the rest of the test run: on 2026-11-23 the
        // ten machines this kind of test left behind starved the Sun-4c start-up tests that ran
        // after them (no instructions in 10 s, the SS1+ PROM stuck at its keyboard reset).
        private readonly System.Collections.Generic.List<RetroCoreHost> _hosts = new System.Collections.Generic.List<RetroCoreHost>();

        /// <summary>Shuts down every host the test made.</summary>
        [TearDown]
        public void ShutDownTheHosts()
        {
            for (int i = 0; i < _hosts.Count; i++)
            {
                _hosts[i].Shutdown();
            }
            _hosts.Clear();
        }

        // Makes a host and remembers it, so the teardown shuts it down.
        private RetroCoreHost NewTrackedHost()
        {
            RetroCoreHost host = new RetroCoreHost();
            _hosts.Add(host);
            return host;
        }

        /// <summary>
        /// The debug gate is disabled until a panel enables it, and disabling it returns to ungated.
        /// </summary>
        [Test]
        public void DebugGate_OffUntilPanelOpens_ThenOffAgain()
        {
            RetroCoreHost host = NewTrackedHost();
            host.BootMachine("appleiiplus");

            Assert.That(host.Engine.Debug.IsEnabled, Is.False, "gate should be off with no panel open");

            host.Engine.Debug.EnableForPanel();
            Assert.That(host.Engine.Debug.IsEnabled, Is.True, "gate should engage when a panel opens");
            Assert.That(host.Engine.Debug.Session, Is.Not.Null, "a DAP session should be attached while gated");

            host.Engine.Debug.DisableForPanel();
            Assert.That(host.Engine.Debug.IsEnabled, Is.False, "gate should disengage when the last panel closes");
        }

        /// <summary>
        /// Single-stepping while paused runs exactly one instruction (the PC moves).
        /// </summary>
        [Test]
        public void SingleStep_WhilePaused_AdvancesProgramCounter()
        {
            RetroCoreHost host = NewTrackedHost();
            host.BootMachine("appleiiplus");

            host.Engine.SetAutoRun(false);

            uint before = 0;
            uint after = 0;
            host.Engine.Invoke(() =>
            {
                MachineBase? machine = host.Engine.CurrentMachine;
                if (machine == null)
                {
                    return;
                }

                before = machine.Cpu.CpuRegisters!.PC;
                machine.Run(1);
                after = machine.Cpu.CpuRegisters!.PC;
            });

            Assert.That(after, Is.Not.EqualTo(before), "PC should advance after a single step");
        }

        /// <summary>
        /// A breakpoint at the current PC pauses auto-run when the engine resumes, stopping AT it.
        /// </summary>
        [Test]
        public void Breakpoint_AtCurrentPc_PausesEngineWhenRun()
        {
            RetroCoreHost host = NewTrackedHost();
            host.BootMachine("appleiiplus");

            host.Engine.Debug.EnableForPanel();
            host.Engine.SetAutoRun(false);

            uint pc = 0;
            host.Engine.Invoke(() => pc = host.Engine.CurrentMachine!.Cpu.CpuRegisters!.PC);
            host.Engine.Invoke(() => host.Engine.Debug.Session!.Breakpoints.Add(pc));

            // Resume — the per-instruction breakpoint check should fire before executing the PC,
            // which pauses auto-run via the session's PauseRequested → gate → SetAutoRun(false).
            host.Engine.SetAutoRun(true);

            bool paused = false;
            for (int i = 0; i < 40 && !paused; i++)
            {
                System.Threading.Thread.Sleep(25);
                paused = !host.Engine.AutoRun;
            }

            Assert.That(paused, Is.True, "the breakpoint did not pause the engine");

            uint pcAfter = 0;
            host.Engine.Invoke(() => pcAfter = host.Engine.CurrentMachine!.Cpu.CpuRegisters!.PC);
            Assert.That(pcAfter, Is.EqualTo(pc), "engine should be stopped AT the breakpoint address");

            host.Engine.Debug.DisableForPanel();
        }

        /// <summary>
        /// Enabling DAP over TCP binds a port and attaches the shared session; disabling releases it.
        /// </summary>
        [Test]
        public void DapTcp_EnableBindsPort_DisableReleases()
        {
            RetroCoreHost host = NewTrackedHost();
            host.BootMachine("appleiiplus");

            Assert.That(host.Engine.Debug.TcpPort, Is.EqualTo(0), "no TCP listener before enable");

            host.Engine.Debug.EnableTcp(0);   // port 0 = let the OS pick a free port
            Assert.That(host.Engine.Debug.TcpPort, Is.GreaterThan(0), "TCP listener should be bound");
            Assert.That(host.Engine.Debug.IsEnabled, Is.True, "the shared session is attached while TCP is on");

            host.Engine.Debug.DisableTcp();
            Assert.That(host.Engine.Debug.TcpPort, Is.EqualTo(0), "TCP listener should be released");
        }
    }
}
