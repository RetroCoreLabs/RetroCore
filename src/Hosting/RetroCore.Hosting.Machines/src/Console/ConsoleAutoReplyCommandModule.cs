//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;
using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Console;

namespace RetroCore.Hosting.Machines.Console
{
    /// <summary>
    /// The <c>console.auto-reply</c> command: rules that wait for a text on one of the attached
    /// machine's consoles and then type a reply into it, for unattended boots (an MVS IPL that
    /// asks for system parameters, a SINTRAN login, a boot loader prompt).
    /// </summary>
    /// <remarks>
    /// The same for every machine and both hosts: the rules live on the machine
    /// (<see cref="MachineBase.AutoReplies"/>, <see cref="ConsoleAutoReply"/>), the console is
    /// found by its <c>console.list</c> name, and the command is registered by the shared
    /// bootstrap. Rules last until the machine is stopped, so a machine that should always have
    /// them puts the lines in its startup script. Design note:
    /// <c>src/docs/architecture/console-auto-reply-design.md</c>.
    /// </remarks>
    [CommandModule(Name = ModuleName, Category = CommandCategories.Console, Description = "Console auto-reply: wait for a text on a machine console and type a reply into it (unattended boots and logins).")]
    public sealed class ConsoleAutoReplyCommandModule
    {
        private readonly IMachineSession? _session;

        /// <summary>
        /// The module's name; the bootstrap skips it in the reflection scan because it registers
        /// it itself, with the session.
        /// </summary>
        public const string ModuleName = "console.auto-reply";

        /// <summary>
        /// The command's help line.
        /// </summary>
        public const string HelpText =
            "Type a reply into a machine console when it prints a text, as an operator would. "
            + "Usage: console.auto-reply add <console> \"<text to wait for>\" \"<reply>\" [once|always] [delay=<ms>] [eol=cr|lf|crlf|none]"
            + " | console.auto-reply list | console.auto-reply remove <number> | console.auto-reply clear. "
            + "<console> is a name from console.list. The text is matched exactly (case included), also when it arrives in pieces. "
            + "The reply is typed as written, then the Enter key: eol=cr (default, what a terminal's Enter sends), lf, crlf or none; \"\" types only Enter. "
            + "once (default) answers the first time only, always every time. delay=<ms> waits that much machine time before typing (only on machines with a machine clock). "
            + "Nothing is set until you add a rule; rules end when the machine stops, so put the lines in the machine's startup script to have them at every start.";

        /// <summary>
        /// Initializes a new instance of the <see cref="ConsoleAutoReplyCommandModule"/> class
        /// without a session; every command then answers that no machine is attached.
        /// </summary>
        public ConsoleAutoReplyCommandModule()
        {
            _session = null;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="ConsoleAutoReplyCommandModule"/> class.
        /// </summary>
        /// <param name="session">
        /// The shared machine session; its <c>Current</c> is the attached machine.
        /// </param>
        public ConsoleAutoReplyCommandModule(IMachineSession session)
        {
            _session = session;
        }

        /// <summary>
        /// Adds, lists or removes console auto-reply rules.
        /// </summary>
        /// <param name="action">
        /// <c>add</c>, <c>list</c>, <c>remove</c> or <c>clear</c>.
        /// </param>
        /// <param name="first">
        /// add: the console name; remove: the rule number.
        /// </param>
        /// <param name="text">
        /// add: the text to wait for.
        /// </param>
        /// <param name="reply">
        /// add: the text to type (may be empty).
        /// </param>
        /// <param name="option1">
        /// add: <c>once</c>, <c>always</c>, <c>delay=ms</c> or <c>eol=...</c>.
        /// </param>
        /// <param name="option2">
        /// add: a second option.
        /// </param>
        /// <param name="option3">
        /// add: a third option.
        /// </param>
        /// <param name="ctx">
        /// Cli context.
        /// </param>
        [Command("console.auto-reply", Description = HelpText)]
        public void AutoReply(
            [Arg(Name = "action", Description = "add, list, remove or clear.", Required = true)] string action,
            [Arg(Name = "console", Description = "add: console name from console.list. remove: rule number from list.", Required = false)] string? first,
            [Arg(Name = "text", Description = "add: the text to wait for, in quotes.", Required = false)] string? text,
            [Arg(Name = "reply", Description = "add: the reply to type, in quotes (\"\" for an empty reply).", Required = false)] string? reply,
            [Arg(Name = "option1", Description = "add: once (default) or always, delay=<ms>, eol=cr|lf|crlf|none.", Required = false)] string? option1,
            [Arg(Name = "option2", Description = "add: another option.", Required = false)] string? option2,
            [Arg(Name = "option3", Description = "add: another option.", Required = false)] string? option3,
            ICommandContext ctx)
        {
            MachineBase? machine = _session?.Current as MachineBase;
            if (machine == null)
            {
                ctx.Output.WriteError("No machine attached.");
                return;
            }

            string verb = (action ?? string.Empty).Trim();
            if (string.Equals(verb, "add", System.StringComparison.OrdinalIgnoreCase))
            {
                Add(machine, first, text, reply, option1, option2, option3, ctx);
            }
            else if (string.Equals(verb, "list", System.StringComparison.OrdinalIgnoreCase))
            {
                List(machine, ctx);
            }
            else if (string.Equals(verb, "remove", System.StringComparison.OrdinalIgnoreCase))
            {
                Remove(machine, first, ctx);
            }
            else if (string.Equals(verb, "clear", System.StringComparison.OrdinalIgnoreCase))
            {
                int removed = machine.AutoReplies.Clear();
                ctx.Output.WriteLine("Removed " + removed.ToString(CultureInfo.InvariantCulture) + " auto-reply rule(s).");
            }
            else
            {
                ctx.Output.WriteError("'" + verb + "' is not add, list, remove or clear. " + HelpText);
            }
        }

        // console.auto-reply add <console> "<text>" "<reply>" [options]
        private static void Add(MachineBase machine, string? consoleName, string? text, string? reply, string? option1, string? option2, string? option3, ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(consoleName) || string.IsNullOrEmpty(text) || reply == null)
            {
                ctx.Output.WriteError("Usage: console.auto-reply add <console> \"<text to wait for>\" \"<reply>\" [once|always] [delay=<ms>] [eol=cr|lf|crlf|none]");
                return;
            }

            IMachineConsole? console = FindConsole(machine, consoleName.Trim());
            if (console == null)
            {
                ctx.Output.WriteError("No console named '" + consoleName + "'. Try console.list.");
                return;
            }

            bool always = false;
            long delayNanoseconds = 0;
            ConsoleAutoReplyLineEnd lineEnd = ConsoleAutoReplyLineEnd.CarriageReturn;
            string?[] options = { option1, option2, option3 };
            for (int i = 0; i < options.Length; i++)
            {
                if (!ApplyOption(options[i], ref always, ref delayNanoseconds, ref lineEnd, out string? problem))
                {
                    ctx.Output.WriteError(problem!);
                    return;
                }
            }

            ConsoleAutoReplyRule rule;
            try
            {
                rule = machine.AutoReplies.Add(console, text, reply, always, delayNanoseconds, lineEnd);
            }
            catch (System.ArgumentException ex)
            {
                // The rule's own checks (no clock for a delay, a console that cannot be watched).
                ctx.Output.WriteError("Not added: " + FirstSentence(ex.Message));
                return;
            }
            ctx.Output.WriteLine("Auto-reply " + rule.Id.ToString(CultureInfo.InvariantCulture) + ": " + Describe(rule));
        }

        // The console with this console.list name: the character device the desktop host registers
        // (the machine's history-buffered port), else the machine's own port of that name. retrocore-cli
        // does not run MachineBase.InitializeActivity, so there the character devices can be empty
        // while the machine's ports are there; both objects announce the same output.
        internal static IMachineConsole? FindConsole(MachineBase machine, string name)
        {
            IMachineConsole? device = machine.CharacterDevices.FindDevice(name);
            if (device != null) return device;
            if (machine is not IConsoleHost host) return null;
            System.Collections.Generic.IReadOnlyList<IMachineConsole> ports = host.Consoles;
            for (int i = 0; i < ports.Count; i++)
            {
                if (string.Equals(ports[i].Name, name, System.StringComparison.OrdinalIgnoreCase)) return ports[i];
            }
            return null;
        }

        // One option of add. An empty one is skipped.
        private static bool ApplyOption(string? option, ref bool always, ref long delayNanoseconds, ref ConsoleAutoReplyLineEnd lineEnd, out string? problem)
        {
            problem = null;
            if (string.IsNullOrWhiteSpace(option)) return true;
            string o = option.Trim();
            if (string.Equals(o, "once", System.StringComparison.OrdinalIgnoreCase))
            {
                always = false;
                return true;
            }
            if (string.Equals(o, "always", System.StringComparison.OrdinalIgnoreCase))
            {
                always = true;
                return true;
            }
            if (o.StartsWith("delay=", System.StringComparison.OrdinalIgnoreCase))
            {
                string value = o.Substring("delay=".Length);
                if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long ms) || ms > long.MaxValue / 1_000_000L)
                {
                    problem = "delay=" + value + " is not a number of milliseconds.";
                    return false;
                }
                delayNanoseconds = ms * 1_000_000L;
                return true;
            }
            if (o.StartsWith("eol=", System.StringComparison.OrdinalIgnoreCase))
            {
                string value = o.Substring("eol=".Length);
                if (!ConsoleAutoReplyRule.TryParseLineEnd(value, out lineEnd))
                {
                    problem = "eol=" + value + " is not cr, lf, crlf or none.";
                    return false;
                }
                return true;
            }
            problem = "'" + o + "' is not once, always, delay=<ms> or eol=cr|lf|crlf|none.";
            return false;
        }

        // console.auto-reply list
        private static void List(MachineBase machine, ICommandContext ctx)
        {
            ConsoleAutoReplyRule[] rules = machine.AutoReplies.Snapshot();
            if (rules.Length == 0)
            {
                ctx.Output.WriteLine("No auto-reply rules. Add one with console.auto-reply add <console> \"<text>\" \"<reply>\".");
                return;
            }
            ctx.Output.WriteLine("Auto-reply rules:");
            for (int i = 0; i < rules.Length; i++)
            {
                ctx.Output.WriteLine("  " + rules[i].Id.ToString(CultureInfo.InvariantCulture) + ". " + Describe(rules[i]));
            }
        }

        // console.auto-reply remove <number>
        private static void Remove(MachineBase machine, string? number, ICommandContext ctx)
        {
            if (!int.TryParse((number ?? string.Empty).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int id))
            {
                ctx.Output.WriteError("Usage: console.auto-reply remove <number> (the number from console.auto-reply list).");
                return;
            }
            if (!machine.AutoReplies.Remove(id))
            {
                ctx.Output.WriteError("No auto-reply rule " + id.ToString(CultureInfo.InvariantCulture) + ". Try console.auto-reply list.");
                return;
            }
            ctx.Output.WriteLine("Removed auto-reply " + id.ToString(CultureInfo.InvariantCulture) + ".");
        }

        // One rule as list and add show it, close to the line that makes it.
        private static string Describe(ConsoleAutoReplyRule rule)
        {
            string delay = rule.DelayNanoseconds > 0
                ? " delay=" + (rule.DelayNanoseconds / 1_000_000L).ToString(CultureInfo.InvariantCulture)
                : string.Empty;
            string state = rule.Always
                ? "seen " + rule.FiredCount.ToString(CultureInfo.InvariantCulture) + " time(s)"
                : (rule.Done ? "done" : "waiting");
            return rule.ConsoleName + " \"" + rule.WaitFor + "\" -> \"" + rule.Reply + "\" "
                + (rule.Always ? "always" : "once") + delay + " eol=" + ConsoleAutoReplyRule.LineEndText(rule.LineEnd)
                + "  (" + state + ")";
        }

        // The user-facing part of an ArgumentException message (without the parameter-name suffix).
        private static string FirstSentence(string message)
        {
            int at = message.IndexOf(" (Parameter", System.StringComparison.Ordinal);
            return at < 0 ? message : message.Substring(0, at);
        }
    }
}
