//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Shared check for every machine with a debugger. A test project takes it in with a Compile line in its project file,
// together with AccessLoop.cs and MachineState.cs, and needs references to the DAP client and the DAP server.

#nullable enable

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Machines.Base;

namespace RetroCore.Testing
{
    /// <summary>
    /// Checks that whatever break point hits, the whole machine stands still: the processors, the chips, the picture, the
    /// timers, the cards and the drives. And that the machine then goes on as if it had never stopped.
    /// </summary>
    internal static class WholeMachineStopsCheck
    {
        // Far more than once round the loop, and several pictures for the access of a video chip.
        private const int Enough = 200_000;
        private const int WarmUp = 3_000;
        // A clock of the host that a chip follows would have moved on by then.
        private const int HostMilliseconds = 30;
        // One or two chips, not the machine.
        private const int MostOfItsOwn = 20;
        // The register that changes at every instruction, under the names the processors have for it.
        private const string ProgramCounter = "reg:";
        private static readonly string[] s_programCounters = { "PC", "IP", "EIP", "P", "IA" };

        /// <summary>
        /// Stops the machine at each kind of break point and looks at everything in it, twice: at the stop, and after a
        /// while in which the host has asked it to run on.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="cpu">
        /// The processor that runs. One other than the machine's first one gets a session of its own.
        /// </param>
        /// <param name="loop">
        /// The program for it. It is written to memory here.
        /// </param>
        /// <param name="toPhysical">
        /// Gives the physical address of an address of the program, or null when the two are the same.
        /// </param>
        /// <param name="more">
        /// Data break points of the machine besides: of its chips ("VIC-II/phys:0x400"), on a port ("io:0x40").
        /// </param>
        public static void Run(MachineBase machine, CpuBase cpu, AccessLoop loop, Func<uint, uint>? toPhysical = null, params string[] more)
        {
            Write(cpu, loop);
            using Session session = new Session(machine, cpu);
            machine.Run(WarmUp);
            List<string> wrong = new List<string>();
            foreach (Kind kind in Kinds(loop, toPhysical, more))
            {
                if (!session.RunTo(kind, loop, wrong)) continue;
                long clock = Clock(machine);
                int values = StandsStill(machine, kind.Name, wrong);
                TestContext.Out.WriteLine($"{kind.Name}: hit at clock {session.HitAt - session.StartedAt}, stands {clock - session.HitAt} clocks later, {values} values looked at");
                session.GoOn();
            }
            Assert.That(wrong, Is.Empty, string.Join(Environment.NewLine, wrong));
        }

        /// <summary>
        /// Runs two of the same machine as long as each other, one with stops and one without, and compares everything
        /// in them.
        /// </summary>
        /// <param name="make">
        /// Makes the machine, ready for the program.
        /// </param>
        /// <param name="loop">
        /// The program for its first processor.
        /// </param>
        /// <param name="toPhysical">
        /// Gives the physical address of an address of the program, or null when the two are the same.
        /// </param>
        /// <param name="more">
        /// Data break points of the machine besides, as for <see cref="Run"/>.
        /// </param>
        public static void LosesNothing(Func<MachineBase> make, AccessLoop loop, Func<uint, uint>? toPhysical = null, params string[] more)
        {
            MachineBase stopped = make();
            MachineBase whole = make();
            try
            {
                // What the machine takes from the host when it is made: the time of day, a random address of a network card.
                HashSet<string> own = Names(MachineState.Of(stopped).DifferencesFrom(MachineState.Of(whole)));
                TestContext.Out.WriteLine($"not the same in two new machines, not compared: {string.Join(", ", own)}");
                Assert.That(own, Has.Count.LessThan(MostOfItsOwn));
                foreach (MachineBase machine in new[] { stopped, whole })
                {
                    Write(machine.Cpu, loop);
                    machine.Run(WarmUp);
                }
                List<string> wrong = new List<string>();
                using (Session session = new Session(stopped, stopped.Cpu))
                {
                    foreach (Kind kind in Kinds(loop, toPhysical, more))
                    {
                        if (!session.RunTo(kind, null, wrong)) continue;
                        stopped.Run(Enough);
                        session.GoOn();
                        stopped.Run(1);
                    }
                }
                Assert.That(wrong, Is.Empty, string.Join(Environment.NewLine, wrong));
                stopped.Run(100);
                while (whole.Cpu.TotalCycles < stopped.Cpu.TotalCycles) whole.Run(1);
                List<string> other = MachineState.Of(stopped).DifferencesFrom(MachineState.Of(whole));
                other.RemoveAll(difference => own.Contains(NameIn(difference)));
                Assert.That(other, Is.Empty, $"{other.Count} not as in the machine that never stopped: {First(other)}");
            }
            finally
            {
                (stopped as IDisposable)?.Dispose();
                (whole as IDisposable)?.Dispose();
            }
        }

        /// <summary>
        /// A processor that waits for an interrupt is not held: its chips go on. When the debugger holds it, they stand.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="address">
        /// Address for the instruction that waits. No interrupt may come.
        /// </param>
        /// <param name="wait">
        /// That instruction.
        /// </param>
        public static void WaitingIsNotHeld(MachineBase machine, uint address, params byte[] wait)
        {
            CpuBase cpu = machine.Cpu;
            for (int i = 0; i < wait.Length; i++) cpu.WriteByteForDebugger(address + (uint)i, wait[i]);
            GoTo(cpu, address);
            machine.Run(10);
            AssertGoesOn(machine, "waits");

            cpu.EnterStopMode(StopMode.PAUSED, "pause");
            long clock = Clock(machine), instructions = cpu.TotalInstructionsExecuted;
            Assert.That(machine.Run(1000), Is.Zero);
            Assert.That(Clock(machine), Is.EqualTo(clock));
            Assert.That(cpu.TotalInstructionsExecuted, Is.EqualTo(instructions));
            MachineState before = MachineState.Of(machine);
            Assert.That(machine.Run(1000), Is.Zero);
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Paused));
            Assert.That(MachineState.Of(machine).DifferencesFrom(before), Is.Empty, "held while it waits");

            cpu.ClearStopMode();
            AssertGoesOn(machine, "let go");
        }

        private static void AssertGoesOn(MachineBase machine, string when)
        {
            long before = Clock(machine);
            for (int i = 0; i < 5; i++) machine.Run(1000);
            Assert.That(Clock(machine), Is.GreaterThan(before), when);
            Assert.That(machine.RunState, Is.Not.EqualTo(MachineRunState.Paused), when);
        }

        /// <summary>
        /// Checks a machine that stands at a stop now, however it came there.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        public static void StandsStill(MachineBase machine)
        {
            List<string> wrong = new List<string>();
            StandsStill(machine, "stop", wrong);
            Assert.That(wrong, Is.Empty, string.Join(Environment.NewLine, wrong));
        }

        private static int StandsStill(MachineBase machine, string stop, List<string> wrong)
        {
            MachineState before = MachineState.Of(machine);
            System.Threading.Thread.Sleep(HostMilliseconds);
            List<string> moved = MachineState.Of(machine).DifferencesFrom(before);
            if (moved.Count != 0) wrong.Add($"{stop}: {moved.Count} of {before.Count} moved while time went by: {First(moved)}");
            for (int i = 0; i < 3; i++)
            {
                long ran = machine.Run(Enough);
                if (ran != 0) wrong.Add($"{stop}: {ran} instructions counted at the stop");
            }
            moved = MachineState.Of(machine).DifferencesFrom(before);
            if (moved.Count != 0) wrong.Add($"{stop}: {moved.Count} of {before.Count} moved when asked to run: {First(moved)}");
            if (machine.RunState != MachineRunState.Paused) wrong.Add($"{stop}: the machine says it is {machine.RunState}");
            return before.Count;
        }

        // "field (value and value)"
        private static string NameIn(string difference) => difference.Substring(0, difference.LastIndexOf(" (", StringComparison.Ordinal));

        private static HashSet<string> Names(List<string> differences)
        {
            HashSet<string> names = new HashSet<string>();
            foreach (string difference in differences) names.Add(NameIn(difference));
            return names;
        }

        private static List<Kind> Kinds(AccessLoop loop, Func<uint, uint>? toPhysical, string[] more)
        {
            LoopAccess store = Find(loop, isWrite: true, isChip: false), load = Find(loop, isWrite: false, isChip: false);
            uint physical = toPhysical?.Invoke(load.Address) ?? load.Address;
            List<Kind> all = new List<Kind>
            {
                new Kind("instruction", null, DapDataAccessType.Read, loop.Code),
                new Kind("data, virtual", "0x" + store.Address.ToString("X"), DapDataAccessType.Write),
                new Kind("data, physical", "phys:0x" + physical.ToString("X"), DapDataAccessType.Read),
                new Kind("register", ProgramCounter, DapDataAccessType.Write),
            };
            foreach (LoopAccess access in loop.Accesses)
            {
                if (!access.IsChip || !access.IsWrite) continue;
                all.Add(new Kind("register of a chip", "0x" + access.Address.ToString("X"), DapDataAccessType.Write));
                break;
            }
            foreach (string id in more) all.Add(new Kind(id, id, DapDataAccessType.ReadWrite));
            return all;
        }

        private static LoopAccess Find(AccessLoop loop, bool isWrite, bool isChip)
        {
            foreach (LoopAccess access in loop.Accesses)
            {
                if (access.IsWrite == isWrite && access.IsChip == isChip) return access;
            }
            throw new ArgumentException("the program has no such access", nameof(loop));
        }

        private static void Write(CpuBase cpu, AccessLoop loop)
        {
            byte[] code = loop.Bytes;
            for (int i = 0; i < code.Length; i++) cpu.WriteByteForDebugger(loop.Code + (uint)i, code[i]);
            GoTo(cpu, loop.Code);
        }

        private static void GoTo(CpuBase cpu, uint address)
            => Assert.That(cpu.TryGotoAddress(address, out string? error), Is.True, error);

        private static long Clock(MachineBase machine) => machine.DeviceScheduler?.CurrentTick ?? machine.Cpu.TotalCycles;

        private static string First(List<string> all)
            => Environment.NewLine + "  " + string.Join(Environment.NewLine + "  ", all.Count > 25 ? all.GetRange(0, 25) : all);

        private readonly record struct Kind(string Name, string? DataId, DapDataAccessType Access, uint Instruction = 0);

        // A debugger on the machine.
        private sealed class Session : IDisposable
        {
            private readonly MachineBase _machine;
            private readonly CpuBase _cpu;
            private readonly DapDebugSession _session = new DapDebugSession();
            private readonly InProcessTransport _transport;
            private readonly DapClient _client;

            public Session(MachineBase machine, CpuBase cpu)
            {
                _machine = machine;
                _cpu = cpu;
                if (ReferenceEquals(cpu, machine.Cpu)) _session.Attach(machine);
                else _session.AttachToCpu(machine, cpu);
                _transport = new InProcessTransport(_session);
                _client = new DapClient(_transport);
                _transport.Open();
                cpu.StopModeChanged += OnStopMode;
            }

            public long StartedAt { get; private set; }

            public long HitAt { get; private set; }

            // Without a program the machine goes on from where it is.
            public bool RunTo(Kind kind, AccessLoop? restart, List<string> wrong)
            {
                if (restart != null) GoTo(_cpu, restart.Code);
                Breakpoint answer = kind.DataId == null
                    ? _client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "0x" + kind.Instruction.ToString("X") }).Breakpoints[0]
                    : SetData(kind);
                if (!answer.Verified)
                {
                    wrong.Add($"{kind.Name}: refused: {answer.Message}");
                    return false;
                }
                StartedAt = Clock(_machine);
                HitAt = 0;
                _machine.Run(Enough);
                if (_cpu.StopMode == StopMode.PAUSED) return true;
                wrong.Add($"{kind.Name}: did not stop");
                GoOn();
                return false;
            }

            private Breakpoint SetData(Kind kind)
            {
                string[] names = kind.DataId == ProgramCounter ? s_programCounters : new[] { "" };
                Breakpoint answer = new Breakpoint();
                foreach (string name in names)
                {
                    answer = _client.SetDataBreakpoints(new DataBreakpoint { DataId = kind.DataId + name, AccessType = kind.Access }).Breakpoints[0];
                    if (answer.Verified) break;
                }
                return answer;
            }

            public void GoOn()
            {
                _client.SetInstructionBreakpoints();
                _client.SetDataBreakpoints();
                _client.Continue();
            }

            public void Dispose()
            {
                _cpu.StopModeChanged -= OnStopMode;
                _client.Dispose();
                _transport.Dispose();
                _session.Dispose();
            }

            private void OnStopMode(StopMode before, StopMode now, string reason)
            {
                if (now == StopMode.PAUSED) HitAt = Clock(_machine);
            }
        }
    }
}
