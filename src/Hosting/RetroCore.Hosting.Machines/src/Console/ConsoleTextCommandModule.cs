//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Machines.Base;

namespace RetroCore.Hosting.Machines.Console
{
    /// <summary>
    /// What a machine's console has printed, as text: <c>console.wait</c> waits for a text,
    /// <c>console.tail</c> shows the end of it and <c>console.log</c> copies it to a file.
    /// </summary>
    /// <remarks>
    /// The same for every machine with a console and for both hosts. Typing is <c>console.queue</c>;
    /// "wait for this, then type that" in a script is <c>console.auto-reply</c>, because a script's lines
    /// run while the machine stands still.
    /// </remarks>
    [CommandModule(Name = ModuleName, Category = CommandCategories.Console, Description = "What a machine console printed, as text: wait for a text, show the end of it, copy it to a file.")]
    public sealed class ConsoleTextCommandModule
    {
        /// <summary>
        /// The module's name; the bootstrap registers the module itself, with the session, and skips
        /// it in the reflection scan.
        /// </summary>
        public const string ModuleName = "console.text";

        /// <summary>
        /// The longest wait when none is given, in milliseconds of real time.
        /// </summary>
        public const int DefaultWaitMilliseconds = 60_000;

        /// <summary>
        /// The longest wait that can be asked for, in milliseconds of real time.
        /// </summary>
        public const int LongestWaitMilliseconds = 600_000;

        private const int DefaultTailCharacters = 400;

        // How much of the console's text a wait that failed shows.
        private const int TailOfAFailedWait = 200;

        private readonly IMachineSession? _session;

        // The logs that are on, one for each console at most.
        private readonly List<ConsoleTextLog> _logs = new List<ConsoleTextLog>();

        /// <summary>
        /// Initializes a new instance of the <see cref="ConsoleTextCommandModule"/> class without a
        /// session; every command then answers that no machine is attached.
        /// </summary>
        public ConsoleTextCommandModule()
        {
            _session = null;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="ConsoleTextCommandModule"/> class.
        /// </summary>
        /// <param name="session">The shared machine session; its <c>Current</c> is the attached machine.</param>
        public ConsoleTextCommandModule(IMachineSession session)
        {
            _session = session;
            session.OnDetached += OnMachineDetached;
        }

        /// <summary>
        /// Waits until a console prints a text, while the machine runs.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="console">The console's name; the machine's main one when left out.</param>
        /// <param name="timeout">The longest time to wait, in milliseconds.</param>
        /// <param name="fresh">True to count only what is printed from now on.</param>
        /// <param name="run">A command to run once the waiting has begun.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("console.wait", Description = "Wait until a console prints a text: console.wait --timeout 30000 ENTER. The machine runs on. Options go before the text. Upper and lower case count as the same. Text the console printed before counts too, unless --new is given. In a script use console.auto-reply: the machine stands still while a script's line runs.")]
        public void Wait(
            [Arg(Name = "text", Description = "The text to wait for.", Rest = true)] string text,
            [Opt(Name = "console", Description = "The console, a name from console.list (default: the machine's main one).")] string console,
            [Opt(Name = "timeout", Description = "The longest time to wait, in milliseconds of real time (default 60000).")] string timeout,
            [Opt(Name = "new", Description = "Count only what is printed from now on.")] bool fresh,
            [Opt(Name = "run", Description = "A command to run once the waiting has begun, such as typing the line that is answered. For the MCP tool.")] string run,
            ICommandContext ctx)
        {
            string want = Unquote(text);
            if (want.Length == 0)
            {
                ctx.Output.WriteError("console.wait: no text to wait for.");
                return;
            }
            int milliseconds = DefaultWaitMilliseconds;
            if (!string.IsNullOrWhiteSpace(timeout)
                && (!int.TryParse(timeout, NumberStyles.None, CultureInfo.InvariantCulture, out milliseconds) || milliseconds > LongestWaitMilliseconds))
            {
                ctx.Output.WriteError("console.wait: --timeout is a number of milliseconds up to " + LongestWaitMilliseconds.ToString(CultureInfo.InvariantCulture) + ", not '" + timeout + "'.");
                return;
            }
            if (ctx.IsOnMachineThread)
            {
                ctx.Output.WriteError("console.wait cannot wait here: the machine stands still until this command is done. Use the MCP tool console_wait, type it in the window, or in a script use console.auto-reply.");
                return;
            }
            IWaitingCommandContext? caller = ctx as IWaitingCommandContext;
            if (caller == null && !string.IsNullOrWhiteSpace(run))
            {
                ctx.Output.WriteError("console.wait: --run is for the MCP tool; here, type the command after console.wait.");
                return;
            }

            LaterAnswer? later = caller == null ? new LaterAnswer(ctx, want) : null;
            ConsoleTextWait? wait = null;
            IMachineConsole? port = null;
            ctx.InvokeOnMachineThread(() =>
            {
                if (!TryGetWatchable(ctx, "console.wait", console, out port, out IConsoleOutputActivity? output)) return;
                wait = new ConsoleTextWait(port!, output!, want, later != null ? later.Found : null);
                later?.Say(milliseconds);
                wait.Start(!fresh);
            });
            if (wait == null) return;
            if (later != null)
            {
                later.Start(wait, port!, milliseconds);
                return;
            }

            string trouble = string.IsNullOrWhiteSpace(run) ? string.Empty : caller!.RunCommand(run);
            if (trouble.Length > 0)
            {
                ctx.Output.WriteError("console.wait: the command '" + run + "' went wrong: " + trouble);
            }
            else
            {
                wait.Wait(milliseconds);
            }
            string tail = string.Empty;
            ctx.InvokeOnMachineThread(() =>
            {
                wait.Stop();
                tail = TailOf(port!, TailOfAFailedWait);
            });
            if (trouble.Length == 0) WriteAnswer(ctx, want, wait.IsFound, milliseconds, tail);
            wait.Dispose();
        }

        /// <summary>
        /// Shows the last characters a console printed.
        /// </summary>
        /// <param name="count">How many characters.</param>
        /// <param name="console">The console's name; the machine's main one when left out.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("console.tail", Description = "Show the last characters a console printed (400 when no number is given).", RequiresMachineThread = true)]
        public void Tail(
            [Arg(Name = "count", Description = "How many characters.")] string? count,
            [Opt(Name = "console", Description = "The console, a name from console.list (default: the machine's main one).")] string console,
            ICommandContext ctx)
        {
            int wanted = DefaultTailCharacters;
            if (!string.IsNullOrWhiteSpace(count)
                && (!int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out wanted) || wanted < 1))
            {
                ctx.Output.WriteError("console.tail: the number of characters is a number from 1, not '" + count + "'.");
                return;
            }
            if (!TryGetConsole(ctx, "console.tail", console, out IMachineConsole? port)) return;
            if (port is not IConsoleHistory)
            {
                ctx.Output.WriteError("console.tail: console '" + port!.Name + "' keeps nothing of what it printed.");
                return;
            }
            string tail = TailOf(port, wanted);
            ctx.Output.WriteLine(tail.Length == 0 ? "Console '" + port.Name + "' has printed nothing yet." : tail);
        }

        /// <summary>
        /// Starts or stops the copy of a console's text to a file, or tells which are on.
        /// </summary>
        /// <param name="file">The file, or <c>off</c>; nothing to ask.</param>
        /// <param name="console">The console's name; the machine's main one when left out.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("console.log", Description = "Copy what a console prints to a file, each line with the host's time: console.log boot.txt. 'off' stops it; without a file it tells which logs are on. The options go before the file. The log ends when the machine is taken away.", RequiresMachineThread = true)]
        public void Log(
            [Arg(Name = "file", Description = "The file to add to, or 'off'.", Rest = true)] string? file,
            [Opt(Name = "console", Description = "The console, a name from console.list (default: the machine's main one).")] string console,
            ICommandContext ctx)
        {
            string wanted = Unquote(file);
            if (wanted.Length == 0)
            {
                ListLogs(ctx);
                return;
            }
            if (!TryGetWatchable(ctx, "console.log", console, out IMachineConsole? port, out IConsoleOutputActivity? output)) return;

            int at = IndexOfLog(port!.Name);
            if (wanted.Equals("off", StringComparison.OrdinalIgnoreCase))
            {
                if (at < 0)
                {
                    ctx.Output.WriteLine("Console '" + port.Name + "' had no log.");
                    return;
                }
                ConsoleTextLog was = _logs[at];
                was.Stop();
                _logs.RemoveAt(at);
                ctx.Output.WriteLine("Closed the log of console '" + port.Name + "': " + was.FullPath);
                return;
            }
            if (at >= 0)
            {
                ctx.Output.WriteError("console.log: console '" + port.Name + "' already has a log, " + _logs[at].FullPath + ". Stop it with console.log off.");
                return;
            }
            try
            {
                ConsoleTextLog log = new ConsoleTextLog(port, output!, wanted, TimeProvider.System);
                _logs.Add(log);
                ctx.Output.WriteLine("Console '" + port.Name + "' is copied to " + log.FullPath);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            {
                ctx.Output.WriteError("console.log: cannot open " + wanted + ": " + ex.Message);
            }
        }

        private void ListLogs(ICommandContext ctx)
        {
            int shown = 0;
            for (int i = 0; i < _logs.Count; i++)
            {
                if (!_logs[i].IsOpen) continue;
                ctx.Output.WriteLine("Console '" + _logs[i].ConsoleName + "' is copied to " + _logs[i].FullPath);
                shown++;
            }
            if (shown == 0) ctx.Output.WriteLine("No console log is on. Start one with console.log <file>.");
        }

        // The place of a console's log, or -1. A log that ended because its file could not be written is dropped.
        private int IndexOfLog(string name)
        {
            for (int i = _logs.Count - 1; i >= 0; i--)
            {
                if (!_logs[i].IsOpen) _logs.RemoveAt(i);
                else if (string.Equals(_logs[i].ConsoleName, name, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        private void OnMachineDetached(object machine, MachineCatalogueEntry? entry)
        {
            for (int i = 0; i < _logs.Count; i++) _logs[i].Stop();
            _logs.Clear();
        }

        private bool TryGetConsole(ICommandContext ctx, string command, string? name, out IMachineConsole? console)
        {
            console = null;
            MachineBase? machine = _session?.Current as MachineBase;
            if (machine == null)
            {
                ctx.Output.WriteError(command + ": no machine attached.");
                return false;
            }
            string wanted = (name ?? string.Empty).Trim();
            if (wanted.Length == 0)
            {
                IMachineConsole? main = (machine as IConsoleHost)?.PrimaryConsole;
                if (main == null)
                {
                    ctx.Output.WriteError(command + ": the machine has no main console. Name one from console.list with --console.");
                    return false;
                }
                // The port the host registered under that name keeps the history; the machine's own does not.
                console = ConsoleAutoReplyCommandModule.FindConsole(machine, main.Name) ?? main;
                return true;
            }
            console = ConsoleAutoReplyCommandModule.FindConsole(machine, wanted);
            if (console != null) return true;
            ctx.Output.WriteError(command + ": no console named '" + wanted + "'. Try console.list.");
            return false;
        }

        private bool TryGetWatchable(ICommandContext ctx, string command, string? name, out IMachineConsole? console, out IConsoleOutputActivity? output)
        {
            output = null;
            if (!TryGetConsole(ctx, command, name, out console)) return false;
            output = console as IConsoleOutputActivity;
            if (output != null) return true;
            ctx.Output.WriteError(command + ": console '" + console!.Name + "' does not announce what it prints, so it cannot be watched.");
            return false;
        }

        // The end of what a console still holds, as a terminal of its line shows it.
        private static string TailOf(IMachineConsole console, int characters)
        {
            if (console is not IConsoleHistory history || history.HistoryCount == 0) return string.Empty;
            byte[] all = new byte[history.HistoryCount];
            int filled = 0;
            ConsoleLineFormat line = ConsoleLineFormats.Of(console);
            history.ReplayHistory(b =>
            {
                if (filled < all.Length) all[filled++] = line.ToTerminal(b);
            });
            string text = console.Encoding.GetString(all, 0, filled);
            return text.Length <= characters ? text : text.Substring(text.Length - characters);
        }

        private static void WriteAnswer(ICommandContext ctx, string want, bool found, int milliseconds, string tail)
        {
            if (found)
            {
                ctx.Output.WriteLine("It came: " + want);
                return;
            }
            // Say what was printed: "it did not come" alone cannot tell a silent console from one
            // that printed something else.
            ctx.Output.WriteError("console.wait: it did not come within " + SecondsOf(milliseconds) + " s: " + want);
            ctx.Output.WriteLine(tail.Length == 0
                ? "The console printed nothing. A machine that is paused prints nothing."
                : "The console's last text: " + tail.Replace("\r", "<CR>", StringComparison.Ordinal));
        }

        private static string SecondsOf(int milliseconds) => (milliseconds / 1000.0).ToString("0.###", CultureInfo.InvariantCulture);

        // Takes one pair of quotes off a text.
        private static string Unquote(string? text)
        {
            string s = (text ?? string.Empty).Trim();
            return s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"' ? s.Substring(1, s.Length - 2) : s;
        }

        /// <summary>
        /// A console.wait typed in the window: the command is long done when the text comes or the time is
        /// up, and one of the two writes the answer.
        /// </summary>
        private sealed class LaterAnswer
        {
            private readonly ICommandContext _ctx;
            private readonly string _want;
            private Timer? _timer;
            private int _answered;

            public LaterAnswer(ICommandContext ctx, string want)
            {
                _ctx = ctx;
                _want = want;
            }

            public void Say(int milliseconds)
            {
                _ctx.Output.WriteLine("Waiting for " + _want + ", up to " + SecondsOf(milliseconds) + " s.");
            }

            public void Start(ConsoleTextWait wait, IMachineConsole console, int milliseconds)
            {
                _timer = new Timer(_ => TimeIsUp(wait, console, milliseconds), null, milliseconds, Timeout.Infinite);
            }

            // On the machine's thread, right when the text comes.
            public void Found()
            {
                if (Interlocked.Exchange(ref _answered, 1) == 0) WriteAnswer(_ctx, _want, true, 0, string.Empty);
            }

            private void TimeIsUp(ConsoleTextWait wait, IMachineConsole console, int milliseconds)
            {
                string tail = string.Empty;
                _ctx.InvokeOnMachineThread(() =>
                {
                    wait.Stop();
                    tail = TailOf(console, TailOfAFailedWait);
                });
                if (Interlocked.Exchange(ref _answered, 1) == 0) WriteAnswer(_ctx, _want, false, milliseconds, tail);
                _timer?.Dispose();
                wait.Dispose();
            }
        }
    }
}
