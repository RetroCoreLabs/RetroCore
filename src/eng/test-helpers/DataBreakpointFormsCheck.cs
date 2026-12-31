//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Shared check for every machine with a debugger. A test project takes it in with a Compile line in its project file,
// together with AccessLoop.cs, and needs references to the DAP client and the DAP server.

#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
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
    /// Checks a data breakpoint in both forms, on the program's address and on the physical one ("phys:"), for each load
    /// and store of an <see cref="AccessLoop"/>: set before the machine starts, and set by another thread while the
    /// program goes round, when the CPU has already got used to it.
    /// </summary>
    internal static class DataBreakpointFormsCheck
    {
        // Long enough for generated code and remembered addresses to come into use.
        private const int WarmUp = 20_000;
        // Far more than once round the loop.
        private const int Enough = 2_000;

        /// <summary>
        /// Runs the program once for each breakpoint. Every one that does not stop as it has to is named in the failure.
        /// </summary>
        /// <param name="machine">
        /// The machine, with memory at the program's addresses.
        /// </param>
        /// <param name="cpu">
        /// The CPU that runs. One other than the machine's own first CPU gets a session of its own.
        /// </param>
        /// <param name="loop">
        /// The program for that CPU. It is written to memory here.
        /// </param>
        /// <param name="toPhysical">
        /// Gives the physical address of an address of the program, or null when the two are the same.
        /// </param>
        public static void Run(MachineBase machine, CpuBase cpu, AccessLoop loop, Func<uint, uint>? toPhysical = null)
        {
            byte[] code = loop.Bytes;
            for (int i = 0; i < code.Length; i++) cpu.WriteByteForDebugger(loop.Code + (uint)i, code[i]);
            using DapDebugSession session = new DapDebugSession();
            if (ReferenceEquals(cpu, machine.Cpu)) session.Attach(machine);
            else session.AttachToCpu(machine, cpu);
            using InProcessTransport transport = new InProcessTransport(session);
            using DapClient client = new DapClient(transport);
            transport.Open();
            int stops = 0;
            string said = string.Empty;
            client.Stopped += body =>
            {
                if (body.Reason != DapStopReason.DataBreakpoint) return;
                stops++;
                said = body.Description ?? string.Empty;
            };

            GoTo(cpu, loop.Code);
            machine.Run(WarmUp);
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE), "the program runs without a breakpoint");
            Assert.That(cpu.CpuRegisters!.PC, Is.InRange(loop.Code, loop.Code + (uint)code.Length), "the program goes round");

            List<string> wrong = new List<string>();
            foreach (LoopAccess access in loop.Accesses)
            {
                // The first and the last byte of a wide access.
                for (int offset = 0; offset < access.Bytes; offset += Math.Max(access.Bytes - 1, 1))
                {
                    uint address = access.Address + (uint)offset;
                    foreach (bool isPhysical in new[] { false, true })
                    {
                        uint watched = isPhysical && toPhysical != null ? toPhysical(address) : address;
                        DataBreakpoint breakpoint = new DataBreakpoint
                        {
                            DataId = (isPhysical ? "phys:0x" : "0x") + watched.ToString("X"),
                            AccessType = access.IsWrite ? DapDataAccessType.Write : DapDataAccessType.Read,
                        };
                        foreach (bool isRunning in new[] { false, true })
                        {
                            string? fault = isRunning
                                ? SetWhileItRuns(machine, cpu, loop, client, breakpoint)
                                : SetBeforeTheStart(machine, cpu, loop, client, breakpoint);
                            string start = $"Watchpoint at 0x{watched:X}: {(access.IsWrite ? "write" : "read")} 0x";
                            fault ??= cpu.StopMode != StopMode.PAUSED ? "did not stop"
                                : stops != 1 ? $"{stops} stops"
                                : !said.StartsWith(start, StringComparison.Ordinal) ? $"said '{said}'"
                                : !StandsBehind(loop, access, address, cpu.CpuRegisters.PC) ? $"stopped at 0x{cpu.CpuRegisters.PC:X}"
                                : null;
                            if (fault != null)
                            {
                                wrong.Add($"{breakpoint.DataId} {(access.IsWrite ? "write" : "read")} {8 * access.Bytes} bit"
                                    + $"{(access.IsChip ? " chip" : string.Empty)}{(isRunning ? ", set while it runs" : string.Empty)}: {fault}");
                            }
                            client.SetDataBreakpoints();
                            cpu.ClearStopMode();
                            stops = 0;
                            said = string.Empty;
                        }
                    }
                }
            }
            Assert.That(wrong, Is.Empty, string.Join(Environment.NewLine, wrong));
        }

        private static string? SetBeforeTheStart(MachineBase machine, CpuBase cpu, AccessLoop loop, DapClient client, DataBreakpoint breakpoint)
        {
            GoTo(cpu, loop.Code);
            string? refused = Set(client, breakpoint);
            if (refused == null) machine.Run(Enough);
            return refused;
        }

        private static string? SetWhileItRuns(MachineBase machine, CpuBase cpu, AccessLoop loop, DapClient client, DataBreakpoint breakpoint)
        {
            GoTo(cpu, loop.Code);
            bool isSet = false;
            using ManualResetEventSlim running = new ManualResetEventSlim();
            System.Threading.Thread runner = new System.Threading.Thread(() =>
            {
                machine.Run(Enough);
                running.Set();
                bool last;
                do
                {
                    last = Volatile.Read(ref isSet);
                    machine.Run(Enough);
                }
                while (!last && cpu.StopMode == StopMode.NONE);
            });
            runner.IsBackground = true;
            runner.Start();
            running.Wait();
            string? refused = Set(client, breakpoint);
            Volatile.Write(ref isSet, true);
            runner.Join();
            return refused;
        }

        private static string? Set(DapClient client, DataBreakpoint breakpoint)
        {
            Breakpoint answer = client.SetDataBreakpoints(breakpoint).Breakpoints[0];
            return answer.Verified ? null : "refused: " + answer.Message;
        }

        // The byte is touched by an access of each width that covers it. Before the start it is the first of them that
        // stops, in a running program whichever comes next.
        private static bool StandsBehind(AccessLoop loop, LoopAccess wanted, uint address, uint pc)
        {
            foreach (LoopAccess access in loop.Accesses)
            {
                if (access.After == pc && access.IsWrite == wanted.IsWrite && address - access.Address < (uint)access.Bytes) return true;
            }
            return false;
        }

        private static void GoTo(CpuBase cpu, uint address)
            => Assert.That(cpu.TryGotoAddress(address, out string? error), Is.True, error);
    }
}
