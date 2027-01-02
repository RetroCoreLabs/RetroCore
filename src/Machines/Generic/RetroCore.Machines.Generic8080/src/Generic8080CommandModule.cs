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
    /// The pattern for a command module of one machine:
    ///  - Decorate with <c>[CommandModule(Name = "MACHINE-ID", RequireContextType = typeof(MyMachine))]</c>.
    ///  - Take the running machine from the <see cref="IMachineSession"/> when the module was made with one, and
    ///    from <see cref="ICommandContext.Host"/> when it was made without one, as the start-up of the programs makes it.
    ///  - Command names use a <c>MACHINE-ID.VERB</c> prefix so they don't collide with other machines or with built-ins.
    /// </remarks>
    [CommandModule(
        Name = "generic8080",
        Category = CommandCategories.ThisMachine,
        Description = "Generic8080 machine commands (active only when the generic8080 machine is attached).",
        RequireContextType = typeof(Generic8080Machine))]
    public sealed class Generic8080CommandModule
    {
        // Null when the module was made by the scan of the start-up: the running machine is then the host of the
        // command's context (see Machine).
        private readonly IMachineSession? _session;

        /// <summary>
        /// Makes the module for a host that hands over its machine session.
        /// </summary>
        /// <param name="session">
        /// The host's machine session, from which the running machine is taken.
        /// </param>
        public Generic8080CommandModule(IMachineSession session)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
        }

        /// <summary>
        /// Makes the module with no session. This is the constructor the start-up of the programs uses.
        /// </summary>
        /// <remarks>
        /// The start-up finds the command modules of the machines by a scan, and the scan takes the constructor without
        /// parameters when there is one. The running machine is then taken from the context of each command
        /// (<see cref="ICommandContext.Host"/>), which the start-up ties to its machine session. The command module of
        /// the ZX Spectrum finds its machine the same way.
        /// </remarks>
        public Generic8080CommandModule()
        {
            _session = null;
        }

        /// <summary>Show the 8080 CPU state — PC, SP, flags, register pairs, and run state.</summary>
        /// <param name="ctx">Context.</param>
        [Command("generic8080.info", Description = "Show 8080 CPU state: PC, SP, flags, registers, run state.")]
        public void Info(ICommandContext ctx)
        {
            Generic8080Machine? m = Machine(ctx);
            if (m == null) return;

            Intel8080Registers regs = (Intel8080Registers)m.Intel8080.Registers;
            TableModel table = new TableModel("Property", "Value");
            table.AddRow("RunState", m.RunState.ToString());
            table.AddRow("PC", Hex16(regs.PC));
            table.AddRow("SP", Hex16(regs.SP));
            table.AddRow("A", Hex8(regs.A));
            table.AddRow("BC", Hex8(regs.B) + Hex8(regs.C).Substring(2));
            table.AddRow("DE", Hex8(regs.D) + Hex8(regs.E).Substring(2));
            table.AddRow("HL", Hex8(regs.H) + Hex8(regs.L).Substring(2));
            // The flag letters come from the processor itself, so that there is one text for them: S, Z, A (auxiliary
            // carry), P and C on the 8080, upper case when set.
            table.AddRow("Flags", regs.GetFlagsAsString());
            ctx.Output.WriteTable(table);
        }

        /// <summary>Reset the attached Generic8080 machine — clears RAM and CPU state.</summary>
        /// <param name="ctx">Context.</param>
        [Command("generic8080.reset", Description = "Reset CPU + RAM on the attached generic8080 machine.")]
        public void Reset(ICommandContext ctx)
        {
            Generic8080Machine? m = Machine(ctx);
            if (m == null) return;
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
            Generic8080Machine? m = Machine(ctx);
            if (m == null) return;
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

        // The running generic 8080 machine; without one the error is written and null comes back.
        private Generic8080Machine? Machine(ICommandContext ctx)
        {
            // With a session the machine is the session's; without one (made by the scan of the start-up) it is the
            // host of the context, which is the running machine of the same session. Before, the second case gave
            // no machine at all, and every command answered that the machine is not attached in the real programs.
            object? running = _session != null ? _session.Current : ctx.Host;
            Generic8080Machine? machine = running as Generic8080Machine;
            if (machine == null) ctx.Output.WriteError("generic8080 machine is not attached.");
            return machine;
        }

        private static string Hex8(byte v) => "0x" + v.ToString("X2", CultureInfo.InvariantCulture);
        private static string Hex16(ushort v) => "0x" + v.ToString("X4", CultureInfo.InvariantCulture);
        private static string Hex16(uint v) => "0x" + ((ushort)v).ToString("X4", CultureInfo.InvariantCulture);
    }
}
