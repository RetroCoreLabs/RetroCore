//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;

using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Hosting.Abstractions;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Machines.Base;

namespace RetroCore.Debugger.Dap.Cli
{
    /// <summary>
    /// Cli command module for MULTI-CPU debugging. Two related command groups:
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>dap.cpu.*</c> — manage a separate DAP TCP server per non-primary CPU.
    /// <c>dap.cpu.list</c> shows every debuggable CPU and its per-CPU port,
    /// <c>dap.cpu.enable &lt;name&gt; [--port N]</c> spins up a listener bound
    /// to that CPU, <c>dap.cpu.disable &lt;name&gt;</c> tears it down. The
    /// primary CPU keeps the default session (port 4711 with <c>--dap</c>).
    /// </para>
    /// <para>
    /// <c>cpu.list</c> / <c>cpu.info</c> / <c>cpu.switch</c> — control which CPU
    /// the built-in CLI <c>cpu.*</c> commands (cpu.pc, cpu.reg, cpu.step, …)
    /// operate on. Those commands route through the primary DAP session; a
    /// switch re-binds that session onto the chosen CPU, so afterwards
    /// <c>cpu.pc</c> reports the selected CPU's PC.
    /// </para>
    /// </remarks>
    [CommandModule(Name = "dapcpu", Category = CommandCategories.Debugger, Description = "Per-CPU DAP servers (dap.cpu.*) and CLI CPU selection (cpu.list/info/switch).")]
    public sealed class DapCpuCommandModule
    {
        private readonly IMachineSession _session;
        private readonly DapDebugSession _primary;
        private readonly MultiCpuDapCoordinator _coordinator;

        /// <summary>Construct the module from host-registered services.</summary>
        /// <param name="session">The machine session (source of the current machine).</param>
        /// <param name="primary">The primary DAP session — the one the CLI cpu.* commands drive.</param>
        /// <param name="coordinator">Owner of the per-CPU DAP sessions.</param>
        public DapCpuCommandModule(IMachineSession session, DapDebugSession primary, MultiCpuDapCoordinator coordinator)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _primary = primary ?? throw new ArgumentNullException(nameof(primary));
            _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        }

        // ── dap.cpu.* : per-CPU DAP servers ──────────────────────────────────

        /// <summary>List every debuggable CPU and its per-CPU DAP port (when enabled).</summary>
        /// <param name="ctx">Context.</param>
        [Command("dap.cpu.list", Description = "List the machine's debuggable CPUs and their per-CPU DAP ports.")]
        public void DapCpuList(ICommandContext ctx)
        {
            if (!TryGetMachine(ctx, out MachineBase machine)) return;
            System.Collections.Generic.IReadOnlyList<DebuggableCpu>? cpus = GetCpus(machine);
            if (cpus == null)
            {
                ctx.Output.WriteLine(machine.GetType().Name + " has a single CPU only (no secondary CPUs to debug).");
                return;
            }

            TableModel table = new TableModel("CPU", "Type", "Role", "DAP port");
            for (int i = 0; i < cpus.Count; i++)
            {
                DebuggableCpu c = cpus[i];
                string role = c.IsPrimary ? "primary" : "secondary";
                string port;
                if (c.IsPrimary)
                {
                    // The primary CPU is served by the default session (if bound).
                    port = _primary.TcpPort > 0
                        ? _primary.TcpPort.ToString(CultureInfo.InvariantCulture) + " (default)"
                        : "(off)";
                }
                else if (_coordinator.TryGetPort(c.Name, out int p))
                {
                    port = p.ToString(CultureInfo.InvariantCulture);
                }
                else
                {
                    port = "(off)";
                }
                table.AddRow(c.Name, DescribeCpuType(c.Cpu), role, port);
            }
            ctx.Output.WriteTable(table);
        }

        /// <summary>Enable a per-CPU DAP server for a non-primary CPU.</summary>
        /// <param name="name">CPU name (e.g. z80, drive8).</param>
        /// <param name="port">TCP port; 0 = OS-assigned.</param>
        /// <param name="ctx">Context.</param>
        [Command("dap.cpu.enable", Description = "Start a DAP TCP server bound to a non-primary CPU (e.g. dap.cpu.enable z80 --port 4712).")]
        public void DapCpuEnable(
            [Arg(Name = "name", Description = "CPU name, e.g. z80 or drive8.")] string name,
            [Opt(Name = "port", Description = "TCP port. 0 = OS-assigned.", DefaultValue = 0)] int port,
            ICommandContext ctx)
        {
            if (!TryGetMachine(ctx, out MachineBase machine)) return;
            try
            {
                int actual = _coordinator.EnableCpu(machine, name, port);
                ctx.Output.WriteLine("DAP server for CPU '" + name + "' listening on port "
                    + actual.ToString(CultureInfo.InvariantCulture) + ".");
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError("dap.cpu.enable failed: " + ex.Message);
            }
        }

        /// <summary>Disable (tear down) a per-CPU DAP server.</summary>
        /// <param name="name">CPU name.</param>
        /// <param name="ctx">Context.</param>
        [Command("dap.cpu.disable", Description = "Stop the per-CPU DAP server for a non-primary CPU.")]
        public void DapCpuDisable(
            [Arg(Name = "name", Description = "CPU name, e.g. z80 or drive8.")] string name,
            ICommandContext ctx)
        {
            if (_coordinator.DisableCpu(name))
            {
                ctx.Output.WriteLine("DAP server for CPU '" + name + "' stopped.");
            }
            else
            {
                ctx.Output.WriteLine("No per-CPU DAP server is enabled for '" + name + "'.");
            }
        }

        // ── cpu.list / cpu.info / cpu.switch : CLI target selection ───────────

        /// <summary>List the machine's CPUs and mark the one the CLI cpu.* commands target.</summary>
        /// <param name="ctx">Context.</param>
        [Command("cpu.list", Description = "List the machine's debuggable CPUs; marks the one the CLI cpu.* commands currently target.", RequiresMachineThread = true)]
        public void CpuList(ICommandContext ctx)
        {
            if (!TryGetMachine(ctx, out MachineBase machine)) return;
            System.Collections.Generic.IReadOnlyList<DebuggableCpu>? cpus = GetCpus(machine);

            CpuBase? target = _primary.DebugCpu;
            TableModel table = new TableModel("Target", "CPU", "Type", "Role", "DAP port");

            if (cpus == null)
            {
                // Single-CPU machine — show just the primary.
                CpuBase only = machine.Cpu;
                string marker = ReferenceEquals(only, target) ? "*" : "";
                table.AddRow(marker, "cpu", DescribeCpuType(only), "primary",
                    _primary.TcpPort > 0 ? _primary.TcpPort.ToString(CultureInfo.InvariantCulture) : "(off)");
                ctx.Output.WriteTable(table);
                return;
            }

            for (int i = 0; i < cpus.Count; i++)
            {
                DebuggableCpu c = cpus[i];
                string marker = ReferenceEquals(c.Cpu, target) ? "*" : "";
                string role = c.IsPrimary ? "primary" : "secondary";
                string port;
                if (c.IsPrimary)
                {
                    port = _primary.TcpPort > 0
                        ? _primary.TcpPort.ToString(CultureInfo.InvariantCulture) + " (default)"
                        : "(off)";
                }
                else if (_coordinator.TryGetPort(c.Name, out int p))
                {
                    port = p.ToString(CultureInfo.InvariantCulture);
                }
                else
                {
                    port = "(off)";
                }
                table.AddRow(marker, c.Name, DescribeCpuType(c.Cpu), role, port);
            }
            ctx.Output.WriteTable(table);
        }

        /// <summary>Show metadata for the CPU the CLI cpu.* commands currently target.</summary>
        /// <param name="ctx">Context.</param>
        [Command("cpu.info", Description = "Show name / type / clock / state / PC of the CPU the CLI cpu.* commands currently target.", RequiresMachineThread = true)]
        public void CpuInfo(ICommandContext ctx)
        {
            if (!TryGetMachine(ctx, out MachineBase machine)) return;
            CpuBase? target = _primary.DebugCpu ?? machine.Cpu;
            if (target == null)
            {
                ctx.Output.WriteError("No CPU is currently targeted.");
                return;
            }

            // Resolve the CPU's friendly name + clock from the machine's list
            // (falls back to the class name / CPU clock for single-CPU machines).
            string name = "cpu";
            double clockHz = target.ClockSpeed;
            System.Collections.Generic.IReadOnlyList<DebuggableCpu>? cpus = GetCpus(machine);
            if (cpus != null)
            {
                for (int i = 0; i < cpus.Count; i++)
                {
                    if (ReferenceEquals(cpus[i].Cpu, target))
                    {
                        name = cpus[i].Name;
                        clockHz = cpus[i].ClockHz;
                        break;
                    }
                }
            }

            // State: NONE stop mode == running/active; anything else == halted/stopped.
            bool running = target.StopMode == StopMode.NONE;
            uint pc = target.CpuRegisters != null ? target.CpuRegisters.PC : target.LastFaultingPC;

            TableModel table = new TableModel("Property", "Value");
            table.AddRow("name", name);
            table.AddRow("type", DescribeCpuType(target));
            table.AddRow("clock", clockHz > 0
                ? (clockHz.ToString("0", CultureInfo.InvariantCulture) + " Hz")
                : "(unknown)");
            table.AddRow("state", running ? "running" : ("halted (" + target.StopMode + ")"));
            table.AddRow("pc", "0x" + pc.ToString("X"));
            // Why it stands still, as the older debugger's STATUS showed.
            if (!running)
            {
                if (target.LastFaultingPC != 0) table.AddRow("faulting pc", "0x" + target.LastFaultingPC.ToString("X"));
                table.AddRow("reason", string.IsNullOrEmpty(target.LastStopReason) ? "(not recorded)" : target.LastStopReason);
            }
            // The program that runs now, as break.set and watch.set take it (#context:3).
            Protocol.Types.ProcessorInfo? described = Describe(name);
            for (int i = 0; described != null && i < described.Programs.Count; i++)
            {
                Protocol.Types.ProgramKindInfo kind = described.Programs[i];
                table.AddRow("program", (kind.Current ?? kind.Kind + ": address translation is off") + " (" + kind.Description + ")");
            }
            table.AddRow("instructions", target.TotalInstructionsExecuted.ToString(CultureInfo.InvariantCulture));
            ctx.Output.WriteTable(table);
        }

        /// <summary>Switch which CPU the CLI cpu.* commands operate on.</summary>
        /// <param name="name">CPU name to switch to (e.g. z80).</param>
        /// <param name="ctx">Context.</param>
        [Command("cpu.switch", Description = "Point the CLI cpu.* commands at a different CPU (e.g. cpu.switch z80). Afterwards cpu.pc reports that CPU.", RequiresMachineThread = true)]
        public void CpuSwitch(
            [Arg(Name = "name", Description = "CPU name to target, e.g. 8502, z80, drive8.")] string name,
            ICommandContext ctx)
        {
            if (!TryGetMachine(ctx, out MachineBase machine)) return;
            System.Collections.Generic.IReadOnlyList<DebuggableCpu>? cpus = GetCpus(machine);
            if (cpus == null)
            {
                ctx.Output.WriteError(machine.GetType().Name + " has a single CPU only — nothing to switch to.");
                return;
            }

            for (int i = 0; i < cpus.Count; i++)
            {
                if (string.Equals(cpus[i].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        _primary.RebindCpu(cpus[i].Cpu);
                    }
                    catch (Exception ex)
                    {
                        ctx.Output.WriteError("cpu.switch failed: " + ex.Message);
                        return;
                    }
                    ctx.Output.WriteLine("CLI cpu.* commands now target '" + cpus[i].Name + "'.");
                    return;
                }
            }
            ctx.Output.WriteError("No debuggable CPU named '" + name + "'. Try cpu.list.");
        }

        // ── helpers ──────────────────────────────────────────────────────────

        // What the debugger says about one processor, or null when it knows none by that name.
        private Protocol.Types.ProcessorInfo? Describe(string name)
        {
            Protocol.Messages.DapResponse answer = _primary.SendRequest(new Protocol.Messages.DapRequest { Command = Protocol.Constants.DapCommands.ListProcessors });
            if (answer.Body is not Protocol.Responses.ListProcessorsResponseBody body) return null;
            for (int i = 0; i < body.Processors.Count; i++)
            {
                if (string.Equals(body.Processors[i].Name, name, StringComparison.OrdinalIgnoreCase)) return body.Processors[i];
            }
            return null;
        }

        // Resolve the current machine, writing an error and returning false when
        // none is attached.
        private bool TryGetMachine(ICommandContext ctx, out MachineBase machine)
        {
            if (_session.IsAttached && _session.Current is MachineBase m)
            {
                machine = m;
                return true;
            }
            machine = null!;
            ctx.Output.WriteError("No machine is running. Start one with machine.start first.");
            return false;
        }

        // Return the machine's debuggable-CPU list, or null when it is single-CPU.
        private static System.Collections.Generic.IReadOnlyList<DebuggableCpu>? GetCpus(MachineBase machine)
        {
            if (machine is IMultiCpuDebugMachine multi) return multi.GetDebuggableCpus();
            return null;
        }

        // Friendly CPU type from the concrete class name (e.g. CpuMOS6502 -> MOS6502).
        private static string DescribeCpuType(CpuBase cpu)
        {
            string t = cpu.GetType().Name;
            if (t.StartsWith("Cpu", StringComparison.Ordinal) && t.Length > 3) return t.Substring(3);
            return t;
        }
    }
}
