//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using RetroCore.CPU.Base;
using RetroCore.Machines.Base;

namespace RetroCore.Debugger.Dap.Server
{
    /// <summary>
    /// Owns the set of PER-CPU DAP sessions for a multi-CPU machine. The
    /// machine's PRIMARY CPU keeps the default session (owned elsewhere — the
    /// host's <c>--dap</c> session on port 4711); this coordinator manages the
    /// additional secondary CPUs (the C128's Z80, an attached LLE-1571 drive's
    /// 6502), each on its own TCP port, off by default and enabled on demand.
    /// </summary>
    /// <remarks>
    /// Each secondary session is an independent <see cref="DapDebugSession"/>
    /// bound to one CPU via <see cref="DapDebugSession.AttachToCpu"/>, so its
    /// breakpoints, watchpoints and stop state are entirely its own. Enabling a
    /// CPU spins up a session + TCP listener; disabling tears it down. The
    /// coordinator holds no LINQ / foreach hot paths — the session list is tiny
    /// (at most a handful of CPUs) and walked with index loops.
    /// </remarks>
    public sealed class MultiCpuDapCoordinator : IDisposable
    {
        /// <summary>One enabled per-CPU DAP session: its CPU name and bound TCP port.</summary>
        public readonly struct CpuSessionInfo
        {
            /// <summary>The debuggable-CPU name (e.g. <c>"z80"</c>, <c>"drive8"</c>).</summary>
            public string Name { get; }

            /// <summary>The TCP port the per-CPU DAP listener is bound to.</summary>
            public int Port { get; }

            /// <summary>Create a descriptor.</summary>
            /// <param name="name">CPU name.</param>
            /// <param name="port">Bound TCP port.</param>
            public CpuSessionInfo(string name, int port)
            {
                Name = name;
                Port = port;
            }
        }

        // Parallel bookkeeping: the enabled per-CPU sessions in enable order.
        // A List (not a Dictionary) keeps enumeration foreach-free and preserves
        // a stable display order; N is tiny so linear name lookup is fine.
        private readonly List<string> _names = new List<string>();
        private readonly List<DapDebugSession> _sessions = new List<DapDebugSession>();

        private bool _disposed;

        /// <summary>Number of per-CPU sessions currently enabled.</summary>
        public int Count => _sessions.Count;

        /// <summary>
        /// True when a per-CPU session for <paramref name="name"/> is currently
        /// enabled. Case-insensitive.
        /// </summary>
        /// <param name="name">CPU name.</param>
        /// <returns>True when a session is enabled for that CPU.</returns>
        public bool IsEnabled(string name)
        {
            return IndexOf(name) >= 0;
        }

        /// <summary>
        /// Get the TCP port of the per-CPU session for <paramref name="name"/>.
        /// </summary>
        /// <param name="name">CPU name.</param>
        /// <param name="port">On success, the bound TCP port.</param>
        /// <returns>True when a session is enabled for that CPU.</returns>
        public bool TryGetPort(string name, out int port)
        {
            int i = IndexOf(name);
            if (i < 0)
            {
                port = 0;
                return false;
            }
            port = _sessions[i].TcpPort;
            return true;
        }

        /// <summary>Snapshot of every enabled per-CPU session (name + port).</summary>
        /// <returns>A fresh list, safe to enumerate.</returns>
        public List<CpuSessionInfo> GetActiveSessions()
        {
            List<CpuSessionInfo> result = new List<CpuSessionInfo>(_sessions.Count);
            for (int i = 0; i < _sessions.Count; i++)
            {
                result.Add(new CpuSessionInfo(_names[i], _sessions[i].TcpPort));
            }
            return result;
        }

        /// <summary>
        /// Enable a per-CPU DAP session for the named CPU of
        /// <paramref name="machine"/>, binding a TCP listener on
        /// <paramref name="port"/> (<c>0</c> = OS-assigned). Returns the actual
        /// bound port.
        /// </summary>
        /// <param name="machine">The multi-CPU machine (must implement <see cref="IMultiCpuDebugMachine"/>).</param>
        /// <param name="name">The CPU name to enable (case-insensitive). Must NOT be the primary CPU.</param>
        /// <param name="port">TCP port; <c>0</c> lets the OS pick.</param>
        /// <returns>The TCP port the new session's listener is bound to.</returns>
        /// <exception cref="InvalidOperationException">The machine is not multi-CPU, the CPU is the primary, or a session is already enabled for that CPU.</exception>
        /// <exception cref="ArgumentException">No CPU by that name exists.</exception>
        public int EnableCpu(MachineBase machine, string name, int port)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(MultiCpuDapCoordinator));
            if (machine == null) throw new ArgumentNullException(nameof(machine));
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("CPU name is required.", nameof(name));

            DebuggableCpu cpu = ResolveOrThrow(machine, name);
            if (cpu.IsPrimary)
            {
                throw new InvalidOperationException(
                    "'" + cpu.Name + "' is the primary CPU — it is debugged on the default DAP session (port 4711 with --dap), not a per-CPU session.");
            }
            if (IndexOf(cpu.Name) >= 0)
            {
                throw new InvalidOperationException(
                    "A per-CPU DAP session is already enabled for '" + cpu.Name + "'.");
            }

            DapDebugSession session = new DapDebugSession();
            // The same program runs both CPUs: pausing one holds the machine for the other too.
            session.MachineHost = HostOf((IMultiCpuDebugMachine)machine);
            session.AttachToCpu(machine, cpu.Cpu);
            session.StartTcp(port);

            _names.Add(cpu.Name);
            _sessions.Add(session);
            return session.TcpPort;
        }

        /// <summary>
        /// Disable (tear down) the per-CPU DAP session for <paramref name="name"/>.
        /// </summary>
        /// <param name="name">CPU name (case-insensitive).</param>
        /// <returns>True when a session was found and torn down; false when none was enabled.</returns>
        public bool DisableCpu(string name)
        {
            int i = IndexOf(name);
            if (i < 0) return false;

            DapDebugSession session = _sessions[i];
            _names.RemoveAt(i);
            _sessions.RemoveAt(i);
            TearDown(session);
            return true;
        }

        /// <summary>Tear down every per-CPU session (does not touch the primary session).</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            for (int i = 0; i < _sessions.Count; i++)
            {
                TearDown(_sessions[i]);
            }
            _names.Clear();
            _sessions.Clear();
        }

        // The host of the session that is there already. That one may look at another processor than the first
        // (cpu.switch).
        private static Hosting.IDapMachineHost? HostOf(IMultiCpuDebugMachine machine)
        {
            IReadOnlyList<DebuggableCpu> cpus = machine.GetDebuggableCpus();
            for (int i = 0; i < cpus.Count; i++)
            {
                if (cpus[i].Cpu.Debugger is DapDebugSession session && session.MachineHost != null) return session.MachineHost;
            }
            return null;
        }

        // Resolve a CPU name against the machine's debuggable-CPU list. Throws a
        // helpful message when the machine is single-CPU or the name is unknown.
        private static DebuggableCpu ResolveOrThrow(MachineBase machine, string name)
        {
            if (!(machine is IMultiCpuDebugMachine multi))
            {
                throw new InvalidOperationException(
                    machine.GetType().Name + " exposes only its primary CPU (does not implement IMultiCpuDebugMachine).");
            }
            IReadOnlyList<DebuggableCpu> cpus = multi.GetDebuggableCpus();
            for (int i = 0; i < cpus.Count; i++)
            {
                if (string.Equals(cpus[i].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return cpus[i];
                }
            }
            throw new ArgumentException("No debuggable CPU named '" + name + "' on " + machine.GetType().Name + ".", nameof(name));
        }

        // Case-insensitive linear lookup by CPU name. Returns -1 when not enabled.
        private int IndexOf(string name)
        {
            if (name == null) return -1;
            for (int i = 0; i < _names.Count; i++)
            {
                if (string.Equals(_names[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
            return -1;
        }

        // Detach + stop transports + dispose a session, swallowing best-effort errors.
        private static void TearDown(DapDebugSession session)
        {
            try { session.Detach(); } catch { /* best-effort */ }
            try { session.StopTransports(); } catch { /* best-effort */ }
            try { session.Dispose(); } catch { /* best-effort */ }
        }
    }
}
