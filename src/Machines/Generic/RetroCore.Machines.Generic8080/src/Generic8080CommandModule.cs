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
using RetroCore.CPU.Intel8080;

namespace RetroCore.Machines.Generic8080
{
    /// <summary>
    /// Machine-scoped Cli commands for <see cref="Generic8080Machine"/>. The
    /// <see cref="CommandModuleAttribute.RequireContextType"/> predicate gates
    /// activation on an attached Generic8080 — when a different machine (or
    /// nothing) is attached, the commands below are invisible to <c>help</c>
    /// and tab completion, and the dispatcher returns
    /// <see cref="CommandResultKind.Inactive"/> if they're invoked directly.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Canonical pattern for per-machine command modules:
    /// </para>
    /// <list type="number">
    ///   <item><description>Decorate with
    ///     <c>[CommandModule(Name = "MACHINE-ID", RequireContextType = typeof(MyMachine))]</c>.</description></item>
    ///   <item><description>Inject <see cref="IMachineSession"/> (always available
    ///     in the service container). Cast <c>session.Current</c> to the concrete
    ///     machine type inside each handler — the <c>RequireContextType</c>
    ///     guard guarantees it succeeds.</description></item>
    ///   <item><description>Command names use a <c>MACHINE-ID.VERB</c>
    ///     prefix so they don't collide with other machines or with built-ins.</description></item>
    /// </list>
    /// </remarks>
    [CommandModule(
        Name = "generic8080",
        Category = CommandCategories.ThisMachine,
        Description = "Generic8080 machine commands (active only when the generic8080 machine is attached).",
        RequireContextType = typeof(Generic8080Machine))]
    public sealed class Generic8080CommandModule
    {
        private readonly IMachineSession _session;

        /// <summary>Construct the module. The Cli bootstrap wires the session via the service container.</summary>
        /// <param name="session">Host's machine session.</param>
        public Generic8080CommandModule(IMachineSession session)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
        }

        /// <summary>Parameterless constructor for reflection-discovery tests.</summary>
        public Generic8080CommandModule() { _session = null!; }

        /// <summary>Show the 8080 CPU state — PC, SP, flags, register pairs, and run state.</summary>
        /// <param name="ctx">Context.</param>
        [Command("generic8080.info", Description = "Show 8080 CPU state: PC, SP, flags, registers, run state.")]
        public void Info(ICommandContext ctx)
        {
            Generic8080Machine? m = _session?.Current as Generic8080Machine;
            if (m == null)
            {
                ctx.Output.WriteError("generic8080 machine is not attached.");
                return;
            }

            Intel8080Registers regs = (Intel8080Registers)m.Intel8080.Registers;
            TableModel table = new TableModel("Property", "Value");
            table.AddRow("RunState", m.RunState.ToString());
            table.AddRow("PC", Hex16(regs.PC));
            table.AddRow("SP", Hex16(regs.SP));
            table.AddRow("A", Hex8(regs.A));
            table.AddRow("BC", Hex8(regs.B) + Hex8(regs.C).Substring(2));
            table.AddRow("DE", Hex8(regs.D) + Hex8(regs.E).Substring(2));
            table.AddRow("HL", Hex8(regs.H) + Hex8(regs.L).Substring(2));
            table.AddRow("Flags", FlagString(regs));
            ctx.Output.WriteTable(table);
        }

        /// <summary>Reset the attached Generic8080 machine — clears RAM and CPU state.</summary>
        /// <param name="ctx">Context.</param>
        [Command("generic8080.reset", Description = "Reset CPU + RAM on the attached generic8080 machine.")]
        public void Reset(ICommandContext ctx)
        {
            Generic8080Machine? m = _session?.Current as Generic8080Machine;
            if (m == null)
            {
                ctx.Output.WriteError("generic8080 machine is not attached.");
                return;
            }
            m.Reset();
            ctx.Output.WriteLine("generic8080: reset.");
        }

        /// <summary>Run up to <paramref name="count"/> instructions on the attached machine.</summary>
        /// <param name="count">Maximum instructions to retire.</param>
        /// <param name="ctx">Context.</param>
        [Command("generic8080.step", Description = "Run up to <count> instructions.")]
        public void Step(
            [Arg(Name = "count", Description = "Maximum instructions to retire.")] int count,
            ICommandContext ctx)
        {
            Generic8080Machine? m = _session?.Current as Generic8080Machine;
            if (m == null)
            {
                ctx.Output.WriteError("generic8080 machine is not attached.");
                return;
            }
            if (count <= 0)
            {
                ctx.Output.WriteError("count must be positive.");
                return;
            }

            long retired = m.Run(count);
            ctx.Output.WriteLine("generic8080: retired " +
                retired.ToString("N0", CultureInfo.InvariantCulture) +
                " instruction(s); RunState = " + m.RunState.ToString());
        }

        private static string Hex8(byte v) => "0x" + v.ToString("X2", CultureInfo.InvariantCulture);
        private static string Hex16(ushort v) => "0x" + v.ToString("X4", CultureInfo.InvariantCulture);
        private static string Hex16(uint v) => "0x" + ((ushort)v).ToString("X4", CultureInfo.InvariantCulture);

        private static string FlagString(Intel8080Registers r)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append(r.SF ? 'S' : '-');
            sb.Append(r.ZF ? 'Z' : '-');
            sb.Append(r.VF ? 'V' : '-');
            sb.Append(r.PF ? 'P' : '-');
            sb.Append(r.CF ? 'C' : '-');
            return sb.ToString();
        }
    }
}
