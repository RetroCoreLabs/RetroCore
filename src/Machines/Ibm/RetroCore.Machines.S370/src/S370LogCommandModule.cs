//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Commands.Abstractions;
using RetroCore.Common;
using RetroCore.CPU.S370;

namespace RetroCore.Machines.S370
{
    /// <summary>
    /// The <c>s370.log</c> command: switch the System/360 and System/370 log parts on and off
    /// (machine, cpu, channel, dasd, tape, console, unitrecord, 3270, ctc). The lines go through
    /// the shared emulator log: <c>log.dest</c> and <c>log.file</c> say where, and the window
    /// app's View - Log Messages shows them.
    /// </summary>
    /// <remarks>
    /// A module of its own without a machine requirement, so an .ini line can switch parts on
    /// before <c>machine.start</c> and the power-on and the first reset are logged too. The
    /// switches are process-wide (<see cref="S370Log"/>). Both hosts (retrocore-cli and the
    /// window app) find it when they scan the loaded assemblies.
    /// </remarks>
    [CommandModule(Name = "s370-log", Category = CommandCategories.ThisMachine, Description = "IBM System/360 and System/370 log parts: which parts of the emulator write lines to the emulator log.")]
    public sealed class S370LogCommandModule
    {
        /// <summary>Create the module.</summary>
        public S370LogCommandModule()
        {
        }

        /// <summary>Switch log parts on or off, or show which are on.</summary>
        /// <param name="parts">The part names, comma separated, or all.</param>
        /// <param name="state">on or off.</param>
        /// <param name="ctx">Context.</param>
        [Command("s370.log", Description = "Switch S/360 and S/370 log parts on or off: s370.log channel,dasd on | s370.log all off | s370.log (show). Parts: machine, cpu, channel, dasd, tape, console, unitrecord, 3270, ctc, all. All are off at start. Lines go where log.dest sends the emulator log (and to View - Log Messages).")]
        public void Log(
            [Arg(Name = "parts", Description = "Part names separated by commas: machine, cpu, channel, dasd, tape, console, unitrecord, 3270, ctc, or all.")] string? parts,
            [Arg(Name = "state", Description = "on or off (default on).")] string? state,
            ICommandContext ctx)
        {
            if (!string.IsNullOrWhiteSpace(parts))
            {
                if (!S370Log.TryParse(parts, out S370LogCategory chosen))
                {
                    ctx.Output.WriteError("Unknown S/370 log part in '" + parts + "'. Parts: " + S370Log.NameList + ".");
                    return;
                }

                bool on;
                if (string.IsNullOrWhiteSpace(state) || string.Equals(state, "on", StringComparison.OrdinalIgnoreCase)) on = true;
                else if (string.Equals(state, "off", StringComparison.OrdinalIgnoreCase)) on = false;
                else
                {
                    ctx.Output.WriteError("The state must be on or off, not '" + state + "'.");
                    return;
                }

                S370Log.Set(chosen, on);
            }

            ctx.Output.WriteLine("S/370 log parts on: " + S370Log.Format(S370Log.Enabled));
            if (S370Log.Enabled == S370LogCategory.None) return;

            // The parts write only while the shared log goes somewhere at a level that lets
            // Information through; say so instead of leaving the user to wonder.
            if (Logger.GetDestination() == Logger.LogDestination.Disabled)
            {
                ctx.Output.WriteLine("The emulator log goes nowhere now: use log.dest console (or file, with log.file), or open View - Log Messages in the window app.");
            }
            else if ((int)Logger.GetLogLevel() > (int)S370Log.Level)
            {
                ctx.Output.WriteLine("The log level is " + Logger.GetLogLevel() + ", which hides these lines (they are Information): use log.level Information.");
            }
        }
    }
}
