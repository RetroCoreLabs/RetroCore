//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Machines.ND100
{
    /// <content>
    /// The console commands that are SINTRAN's own: the login at the OPERATOR CONSOLE when the
    /// machine comes up. Typing at a console, waiting for a text, showing the last of it and
    /// copying it to a file are commands for every machine (<c>console.queue</c>,
    /// <c>console.wait</c>, <c>console.tail</c>, <c>console.log</c>).
    /// </content>
    /// <remarks>
    /// <para><b>The login sequence is mandatory - a bare command is discarded</b></para>
    /// SINTRAN does not accept a command from a terminal that is not at its command prompt. The
    /// order is ESC, wait for ENTER, then the user name and TWO carriage returns (the second is
    /// the empty password) as ONE send, then wait for the prompt. Typing SET-AVAILABLE straight
    /// after "SINTRAN III RUNNING" does nothing at all, and looks exactly like a broken input path.
    /// </remarks>
    public sealed partial class ND100CommandModule
    {
        // One recorder for each machine, made at the machine's first console command.
        private static readonly ConditionalWeakTable<ND100Machine, ND100ConsoleRecorder> ConsoleRecorders = new ConditionalWeakTable<ND100Machine, ND100ConsoleRecorder>();

        /// <summary>The recorder of a machine's console; made, and set to listen, at first use.</summary>
        /// <param name="machine">The machine.</param>
        /// <returns>The recorder.</returns>
        public static ND100ConsoleRecorder ConsoleRecorderOf(ND100Machine machine)
        {
            ArgumentNullException.ThrowIfNull(machine);
            ND100ConsoleRecorder recorder = ConsoleRecorders.GetValue(machine, static _ => new ND100ConsoleRecorder());
            recorder.ListenTo(machine.ConnectionManager);
            return recorder;
        }

        /// <summary>Lists the console commands.</summary>
        /// <param name="ctx">Context.</param>
        [Command("nd100.console", Description = "List the commands for the operator console.", Aliases = new[] { "console" })]
        public void Console(ICommandContext ctx)
        {
            ctx.Output.WriteLine("console.queue TEXT     - type TEXT at the console that is shown (backslash r = CR, backslash e = ESC)");
            ctx.Output.WriteLine("console.wait TEXT      - wait for TEXT to appear");
            ctx.Output.WriteLine("nd100.console.autologin [U]  - arm boot-time login + SET-AVAILABLE (put this BEFORE boot)");
            ctx.Output.WriteLine("console.tail [n]       - show the last n characters of console output");
            ctx.Output.WriteLine("console.log FILE       - copy all console output to FILE, each line stamped with host time");
            ctx.Output.WriteLine("console.log off        - stop the console log");
        }

        /// <summary>Arms the login at the console for when SINTRAN comes up, and comes back at once.</summary>
        /// <param name="user">The SINTRAN user; SYSTEM when left out. The password is taken to be empty.</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// The login runs on a thread of its own while the machine comes up, so the line can
        /// stand before the boot line of a set-up file.
        /// </remarks>
        [Command("nd100.console.autologin", Description = "Arm a login at the operator console for when SINTRAN comes up: logs in (user SYSTEM when none is given, empty password) and runs SET-AVAILABLE.", RequiresMachineThread = true)]
        public void ConsoleAutoLogin(
            [Arg(Name = "user", Description = "The SINTRAN user.")] string? user,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            ICommandOutputSink output = ctx.Output;
            ND100ConsoleAutoLogin login = new ND100ConsoleAutoLogin(
                ConsoleRecorderOf(machine),
                text =>
                {
                    for (int i = 0; i < text.Length; i++)
                    {
                        machine.SerialDataOutput(text[i]);
                    }
                },
                line => output.WriteLine(line));
            login.Start(string.IsNullOrWhiteSpace(user) ? "SYSTEM" : user);
        }

        // Takes one layer of quotes off a text.
        private static string Unquote(string? text)
        {
            string s = (text ?? string.Empty).Trim();
            if (s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"')
            {
                s = s.Substring(1, s.Length - 2);
            }

            return s;
        }
    }
}
