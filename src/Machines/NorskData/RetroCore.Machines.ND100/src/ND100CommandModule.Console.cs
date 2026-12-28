//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Machines.ND100
{
    /// <content>
    /// The <c>console</c> commands: type at the machine's OPERATOR CONSOLE, wait for what it
    /// prints back, show the last of it, copy it to a file.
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
            ctx.Output.WriteLine("console send TEXT      - type TEXT at the operator console (backslash r = CR, backslash e = ESC)");
            ctx.Output.WriteLine("console wait TEXT [ms] - wait for TEXT to appear (default 60000 ms)");
            ctx.Output.WriteLine("console autologin [U]  - arm boot-time login + SET-AVAILABLE (put this BEFORE boot)");
            ctx.Output.WriteLine("console tail [n]       - show the last n characters of console output");
            ctx.Output.WriteLine("console log FILE       - copy all console output to FILE, each line stamped with host time");
            ctx.Output.WriteLine("console log off        - stop the console log");
        }

        /// <summary>Types a text at the operator console.</summary>
        /// <param name="text">The text. Backslash r, n, t, e (ESC) and a doubled backslash are taken as those characters.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd100.console-send", Description = "Type a text at the operator console. Backslash r is CR, backslash e is ESC.", Aliases = new[] { "console.send" }, RequiresMachineThread = true)]
        public void ConsoleSend(
            [Arg(Name = "text", Description = "The text to type.", Rest = true)] string? text,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;
            ConsoleRecorderOf(machine);

            string typed = ExpandConsoleEscapes(Unquote(text));
            if (typed.Length == 0)
            {
                ctx.Output.WriteError("console send: nothing to send.");
                return;
            }

            for (int i = 0; i < typed.Length; i++)
            {
                machine.SerialDataOutput(typed[i]);
            }

            ctx.Output.WriteLine("console send: " + typed.Length.ToString(CultureInfo.InvariantCulture) + " character(s) typed at the console.");
        }

        /// <summary>Waits until a text shows in the console's output, or the time is up.</summary>
        /// <param name="text">The text, and as an optional last word the longest wait in milliseconds.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd100.console-wait", Description = "Wait until a text shows in the console's output. A number as the last word is the longest wait in milliseconds of real time (default 60000).", Aliases = new[] { "console.wait" })]
        public void ConsoleWait(
            [Arg(Name = "text", Description = "The text to wait for, then optionally the longest wait in milliseconds.", Rest = true)] string? text,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            string want = Unquote(text);
            if (want.Length == 0)
            {
                ctx.Output.WriteError("console wait: no text to wait for.");
                return;
            }

            // The last word may be a timeout rather than part of the pattern.
            int timeoutMs = 60000;
            int sp = want.LastIndexOf(' ');
            if (sp > 0 && int.TryParse(want.AsSpan(sp + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int parsedTimeout) && parsedTimeout > 0)
            {
                timeoutMs = parsedTimeout;
                want = Unquote(want.Substring(0, sp));
            }

            if (ctx.IsOnMachineThread)
            {
                ctx.Output.WriteError("console wait cannot wait here: the machine stands still until this command is done.");
                return;
            }

            ND100ConsoleRecorder? recorder = null;
            ctx.InvokeOnMachineThread(() => recorder = ConsoleRecorderOf(machine));
            if (recorder!.WaitForText(want, timeoutMs))
            {
                ctx.Output.WriteLine("console wait: saw " + want);
                return;
            }

            // Say what WAS on the console. A bare "timed out" cannot tell "the machine printed
            // nothing" from "it printed something else", and those have different causes.
            ctx.Output.WriteError("console wait: TIMED OUT after " + timeoutMs.ToString(CultureInfo.InvariantCulture) + " ms waiting for " + want);
            ctx.Output.WriteLine("console tail: " + recorder.Tail(200).Replace("\r", "<CR>", StringComparison.Ordinal));
        }

        /// <summary>Shows the last characters the console printed.</summary>
        /// <param name="count">How many characters; 400 when left out.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd100.console-tail", Description = "Show the last characters the console printed (400 when no number is given).", Aliases = new[] { "console.tail" }, RequiresMachineThread = true)]
        public void ConsoleTail(
            [Arg(Name = "count", Description = "How many characters.")] string? count,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            int n = 400;
            if (!string.IsNullOrWhiteSpace(count) && int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out int parsedCount) && parsedCount > 0)
            {
                n = parsedCount;
            }

            string tail = ConsoleRecorderOf(machine).Tail(n);
            ctx.Output.WriteLine(tail.Length == 0
                ? "console tail: nothing recorded yet (recording starts at the first console command)."
                : tail);
        }

        /// <summary>Starts or stops the copy of console output to a file, or tells whether it is on.</summary>
        /// <param name="file">The file, or <c>off</c>; nothing to ask.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd100.console-log", Description = "Copy all console output to a file, each line stamped with the host's time. 'off' stops it; no word tells whether it is on.", Aliases = new[] { "console.log" }, RequiresMachineThread = true)]
        public void ConsoleLog(
            [Arg(Name = "file", Description = "The file to add to, or 'off'.", Rest = true)] string? file,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;
            ND100ConsoleRecorder recorder = ConsoleRecorderOf(machine);

            string arg = Unquote(file);
            if (arg.Length == 0)
            {
                string? now = recorder.LogPath;
                ctx.Output.WriteLine(now == null
                    ? "console log: off. Use 'console log FILE' to start."
                    : "console log: writing to " + now);
                return;
            }

            if (arg.Equals("off", StringComparison.OrdinalIgnoreCase))
            {
                string? was = recorder.StopLog();
                ctx.Output.WriteLine(was == null ? "console log: was not on." : "console log: closed " + was);
                return;
            }

            try
            {
                string full = recorder.StartLog(arg);
                ctx.Output.WriteLine("console log: writing console output to " + full);
            }
            catch (IOException ex)
            {
                ctx.Output.WriteError("console log: cannot open " + arg + ": " + ex.Message);
            }
            catch (UnauthorizedAccessException ex)
            {
                ctx.Output.WriteError("console log: cannot open " + arg + ": " + ex.Message);
            }
            catch (ArgumentException ex)
            {
                ctx.Output.WriteError("console log: cannot open " + arg + ": " + ex.Message);
            }
            catch (NotSupportedException ex)
            {
                ctx.Output.WriteError("console log: cannot open " + arg + ": " + ex.Message);
            }
        }

        /// <summary>Arms the login at the console for when SINTRAN comes up, and comes back at once.</summary>
        /// <param name="user">The SINTRAN user; SYSTEM when left out. The password is taken to be empty.</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// The login runs on a thread of its own while the machine comes up, so the line can
        /// stand before the boot line of a set-up file.
        /// </remarks>
        [Command("nd100.console-autologin", Description = "Arm a login at the operator console for when SINTRAN comes up: logs in (user SYSTEM when none is given, empty password) and runs SET-AVAILABLE.", Aliases = new[] { "console.autologin" }, RequiresMachineThread = true)]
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

        // Puts the characters in for the backslash forms that "console send" takes.
        private static string ExpandConsoleEscapes(string text)
        {
            StringBuilder sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] != '\\' || i + 1 >= text.Length)
                {
                    sb.Append(text[i]);
                    continue;
                }

                i++;
                switch (text[i])
                {
                    case 'r': sb.Append('\r'); break;
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'e': sb.Append('\x1B'); break;
                    case '\\': sb.Append('\\'); break;
                    default: sb.Append('\\').Append(text[i]); break;
                }
            }

            return sb.ToString();
        }
    }
}
