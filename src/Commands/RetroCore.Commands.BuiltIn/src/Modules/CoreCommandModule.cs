//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Reflection;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Commands.Help;
using RetroCore.Commands.Registry;
using RetroCore.Commands.Parsing;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// Always-active baseline commands: <c>help</c>, <c>exit</c>,
    /// <c>echo</c>, <c>clear</c>, <c>version</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The host supplies the <see cref="CommandRegistry"/> and an
    /// <c>exitRequested</c> callback at construction so <c>help</c> can
    /// render the registry's current catalog and <c>exit</c> can signal the
    /// REPL loop to stop.
    /// </para>
    /// <para>
    /// An optional <see cref="IInteractiveHelp"/> lets <c>help</c> open a
    /// native interactive browser (Spectre selection prompt, Terminal.Gui
    /// dialog, Avalonia palette) instead of the flat-text fallback when the
    /// current terminal can render one.
    /// </para>
    /// </remarks>
    [CommandModule(Name = "core", Category = CommandCategories.Program, Description = "Baseline commands — help, exit, echo, clear, version.")]
    public sealed class CoreCommandModule
    {
        /// <summary>Delegate the host uses to signal that the REPL should stop.</summary>
        public delegate void ExitRequestedHandler();

        private readonly CommandRegistry _registry;
        private readonly ExitRequestedHandler? _exit;
        private readonly IInteractiveHelp? _interactiveHelp;

        /// <summary>Construct the module.</summary>
        /// <param name="registry">Live command registry (for help to enumerate).</param>
        /// <param name="exitRequested">Callback that signals the host REPL to exit.</param>
        /// <param name="interactiveHelp">Optional interactive help UI.</param>
        public CoreCommandModule(
            CommandRegistry registry,
            ExitRequestedHandler? exitRequested = null,
            IInteractiveHelp? interactiveHelp = null)
        {
            _registry = registry;
            _exit = exitRequested;
            _interactiveHelp = interactiveHelp;
        }

        /// <summary>Parameterless constructor for reflection discovery tests (no exit callback).</summary>
        public CoreCommandModule()
        {
            _registry = new CommandRegistry();
            _exit = null;
            _interactiveHelp = null;
        }

        /// <summary>Show help for all active commands, or details for a specific command.</summary>
        /// <param name="command">Optional command path to focus on.</param>
        /// <param name="ctx">Context.</param>
        [Command("help", Description = "Show the groups of commands, the commands of one group (help 2), those that start with a word (help machine), or one command (help machine.run). Typed at the command line, help alone opens a menu.")]
        public void Help(
            [Arg(Name = "command", Description = "A command, the start of one, or the number of a group (optional)", Required = false)] string command,
            ICommandContext ctx)
        {
            HelpIndex index = new HelpIndex(_registry);
            HelpRenderer renderer = new HelpRenderer(index);

            if (string.IsNullOrWhiteSpace(command))
            {
                if (_interactiveHelp != null && _interactiveHelp.IsAvailable)
                {
                    _interactiveHelp.ShowOverview();
                    return;
                }
                ctx.Output.WriteText(renderer.RenderOverview());
                return;
            }

            if (int.TryParse(command, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int groupNumber))
            {
                string? group = renderer.RenderGroup(groupNumber);
                if (group != null) ctx.Output.WriteText(group);
                else ctx.Output.WriteError("help: there is no group " + groupNumber + ". 'help' shows the groups.");
                return;
            }

            CompiledCommand? cmd = _registry.FindCommand(command);
            if (cmd == null)
            {
                // The argument is not an exact command — treat it as a PREFIX FILTER and list every
                // active command whose path starts with it (e.g. "help ma" lists machine.* etc.).
                if (WriteCommandsStartingWith(command.Trim(), ctx)) return;

                // Nothing starts with the filter — fall back to a fuzzy search for suggestions.
                ctx.Output.WriteText(renderer.RenderSearch(command));
                return;
            }

            if (_interactiveHelp != null && _interactiveHelp.IsAvailable)
            {
                _interactiveHelp.ShowCommand(cmd.Descriptor);
                return;
            }
            ctx.Output.WriteText(renderer.RenderCommand(cmd.Descriptor));

            // "console" is a short name of one command and the first word of many others: show those too.
            WriteCommandsStartingWith(command.Trim() + ".", ctx);
        }

        // Lists the active commands that start with a text; false when there are none.
        private bool WriteCommandsStartingWith(string needle, ICommandContext ctx)
        {
            TableModel table = new TableModel("Command", "Description");
            int matches = 0;
            System.Collections.Generic.IReadOnlyList<ICommandDescriptor> active = _registry.GetActiveCommands();
            for (int i = 0; i < active.Count; i++)
            {
                ICommandDescriptor c = active[i];
                if (c.Hidden) continue;
                if (c.Path.StartsWith(needle, System.StringComparison.OrdinalIgnoreCase))
                {
                    table.AddRow(c.Path, HelpText.Short(c.Description, HelpRenderer.NoteWidth));
                    matches++;
                }
            }

            if (matches == 0) return false;
            ctx.Output.WriteLine("Commands starting with '" + needle + "':");
            ctx.Output.WriteTable(table);
            return true;
        }

        /// <summary>Exit the REPL.</summary>
        [Command("exit", Description = "Exit the REPL.")]
        public void Exit(ICommandContext ctx)
        {
            ctx.Output.WriteLine("Goodbye.");
            _exit?.Invoke();
        }

        /// <summary>Echo text back to the output sink.</summary>
        /// <param name="text">Text to echo.</param>
        /// <param name="ctx">Context.</param>
        [Command("echo", Description = "Echo text to the output.")]
        public void Echo(
            [Arg(Name = "text", Description = "Text to echo; all words up to the end of the line.", Rest = true)] string text,
            ICommandContext ctx)
        {
            // The rest of the line comes as typed. One text in quotes is shown without its quotes.
            ParsedLine line = new CommandTextParser().Parse(text ?? string.Empty);
            ctx.Output.WriteLine(line.Tokens.Count == 1 && line.Tokens[0].Kind == TokenKind.Word ? line.Tokens[0].Text : text ?? string.Empty);
        }

        /// <summary>Clear the screen. No-op when output is redirected.</summary>
        [Command("clear", Description = "Clear the screen.", Aliases = new[] { "cls" })]
        public void Clear(ICommandContext ctx)
        {
            try { System.Console.Clear(); }
            catch (System.IO.IOException) { ctx.Output.WriteLine(string.Empty); }
        }

        /// <summary>
        /// Show the version, and the date and time the running program was built, on one line.
        /// </summary>
        [Command("version", Description = "Show the version and the build date and time.")]
        public void Version(ICommandContext ctx)
        {
            Assembly asm = typeof(CoreCommandModule).Assembly;
            AssemblyInformationalVersionAttribute? info =
                (AssemblyInformationalVersionAttribute?)Attribute.GetCustomAttribute(
                    asm, typeof(AssemblyInformationalVersionAttribute));
            string version = info?.InformationalVersion ?? asm.GetName().Version?.ToString() ?? "unknown";

            // ONE line (Ronny, 2026-12-10). The build date and time are the running program's
            // (retrocore-cli, RetroCore): which build is running is what this command is asked for.
            Assembly? program = Assembly.GetEntryAssembly();
            string? built = program == null ? null : BuildStamp(program);
            ctx.Output.WriteLine("RetroCore.Cli " + version + (built == null ? string.Empty : ", built " + built));
        }

        /// <summary>
        /// The date and time a program was built, as its project file wrote them into it.
        /// </summary>
        /// <remarks>
        /// Read from two <see cref="AssemblyMetadataAttribute"/> values in the program's own
        /// assembly, <c>BuildDate</c> (yyyy-MM-dd) and <c>BuildTime</c> (HH:mm:ss, the build
        /// computer's local time). No other date is used in their place: a file's time changes
        /// when the file is copied.
        /// </remarks>
        /// <param name="program">The program's main assembly.</param>
        /// <returns>
        /// The date and time, for example <c>2026-12-10 11:02:33</c>, or <see langword="null"/>
        /// when the program has no build date written into it.
        /// </returns>
        public static string? BuildStamp(Assembly program)
        {
            if (program == null) throw new ArgumentNullException(nameof(program));
            string? date = null;
            string? time = null;
            object[] metadata = program.GetCustomAttributes(typeof(AssemblyMetadataAttribute), false);
            for (int i = 0; i < metadata.Length; i++)
            {
                AssemblyMetadataAttribute entry = (AssemblyMetadataAttribute)metadata[i];
                if (entry.Key == "BuildDate") date = entry.Value;
                else if (entry.Key == "BuildTime") time = entry.Value;
            }

            if (string.IsNullOrEmpty(date)) return null;
            return string.IsNullOrEmpty(time) ? date : date + " " + time;
        }

        /// <summary>
        /// Export every active command to a Markdown reference file, grouped by
        /// module. Self-maintaining — reads the live registry, so it never drifts.
        /// </summary>
        /// <param name="path">Destination <c>.md</c> file path.</param>
        /// <param name="ctx">Context.</param>
        [Command("help.export",
            Description = "Write a Markdown reference of every active command to <path> (grouped by module).",
            DetailedHelp =
                "Walks the live command registry and emits a CLI-COMMAND-REFERENCE.md: for each\n" +
                "command — its path, aliases, description, arguments, options, and detailed help.\n" +
                "Because it reads the registry at runtime it always matches the built binary, so\n" +
                "it can be regenerated in CI (e.g. retrocore-cli --script) to keep docs in sync.\n" +
                "\n" +
                "Example:\n" +
                "  help.export docs/CLI-COMMAND-REFERENCE.md")]
        public void HelpExport(
            [Arg(Name = "path", Description = "Destination .md file path.", Type = ParameterType.File)] string path,
            ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                ctx.Output.WriteError("help.export requires a <path> (e.g. help.export docs/CLI-COMMAND-REFERENCE.md).");
                return;
            }

            // Group the active, non-hidden commands by module, both keyed sorted so the
            // generated document is stable across runs (diff-friendly).
            System.Collections.Generic.SortedDictionary<string, System.Collections.Generic.SortedDictionary<string, ICommandDescriptor>> byModule =
                new System.Collections.Generic.SortedDictionary<string, System.Collections.Generic.SortedDictionary<string, ICommandDescriptor>>(System.StringComparer.OrdinalIgnoreCase);

            System.Collections.Generic.IReadOnlyList<ICommandDescriptor> active = _registry.GetActiveCommands();
            int exported = 0;
            for (int i = 0; i < active.Count; i++)
            {
                ICommandDescriptor c = active[i];
                if (c.Hidden) continue;
                string module = string.IsNullOrEmpty(c.ModuleName) ? "(ungrouped)" : c.ModuleName;
                if (!byModule.TryGetValue(module, out System.Collections.Generic.SortedDictionary<string, ICommandDescriptor>? cmds))
                {
                    cmds = new System.Collections.Generic.SortedDictionary<string, ICommandDescriptor>(System.StringComparer.OrdinalIgnoreCase);
                    byModule[module] = cmds;
                }
                cmds[c.Path] = c;
                exported++;
            }

            System.Text.StringBuilder sb = new System.Text.StringBuilder(8192);
            sb.AppendLine("# CLI Command Reference");
            sb.AppendLine();
            sb.AppendLine("Generated by `help.export` from the live command registry. Do not edit by hand — regenerate.");
            sb.AppendLine();

            System.Collections.Generic.SortedDictionary<string, System.Collections.Generic.SortedDictionary<string, ICommandDescriptor>>.Enumerator me = byModule.GetEnumerator();
            while (me.MoveNext())
            {
                sb.AppendLine("## " + me.Current.Key);
                sb.AppendLine();
                System.Collections.Generic.SortedDictionary<string, ICommandDescriptor>.Enumerator ce = me.Current.Value.GetEnumerator();
                while (ce.MoveNext())
                {
                    AppendCommandMarkdown(sb, ce.Current.Value);
                }
            }

            try
            {
                string full = System.IO.Path.GetFullPath(path);
                string? dir = System.IO.Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir))
                {
                    System.IO.Directory.CreateDirectory(dir);
                }
                System.IO.File.WriteAllText(full, sb.ToString());
                ctx.Output.WriteLine("Exported " + exported + " commands to " + full);
            }
            catch (System.Exception ex)
            {
                ctx.Output.WriteError("Could not write '" + path + "': " + ex.Message);
            }
        }

        /// <summary>Render one command as a Markdown section into <paramref name="sb"/>.</summary>
        /// <param name="sb">Target builder.</param>
        /// <param name="c">The command descriptor to render.</param>
        private static void AppendCommandMarkdown(System.Text.StringBuilder sb, ICommandDescriptor c)
        {
            sb.AppendLine("### `" + c.Path + "`");
            sb.AppendLine();
            if (!string.IsNullOrEmpty(c.Description))
            {
                sb.AppendLine(c.Description);
                sb.AppendLine();
            }
            if (c.Aliases.Count > 0)
            {
                System.Text.StringBuilder al = new System.Text.StringBuilder();
                for (int i = 0; i < c.Aliases.Count; i++)
                {
                    if (i > 0) al.Append(", ");
                    al.Append('`').Append(c.Aliases[i]).Append('`');
                }
                sb.AppendLine("Aliases: " + al);
                sb.AppendLine();
            }
            if (c.Parameters.Count > 0)
            {
                sb.AppendLine("Arguments:");
                sb.AppendLine();
                for (int i = 0; i < c.Parameters.Count; i++)
                {
                    IParameterDescriptor p = c.Parameters[i];
                    string req = p.Required ? "required" : "optional";
                    sb.AppendLine(" - `" + p.Name + "` (" + req + ") — " + p.Description);
                }
                sb.AppendLine();
            }
            if (c.Options.Count > 0)
            {
                sb.AppendLine("Options:");
                sb.AppendLine();
                for (int i = 0; i < c.Options.Count; i++)
                {
                    IOptionDescriptor o = c.Options[i];
                    sb.AppendLine(" - `--" + o.Name + "` — " + o.Description);
                }
                sb.AppendLine();
            }
            if (!string.IsNullOrEmpty(c.DetailedHelp))
            {
                sb.AppendLine("```");
                sb.AppendLine(c.DetailedHelp);
                sb.AppendLine("```");
                sb.AppendLine();
            }
        }

        /// <summary>List all active commands in a table (shortcut for <c>help</c>).</summary>
        [Command("commands", Description = "List all active commands as a table.", Hidden = true)]
        public void Commands(ICommandContext ctx)
        {
            TableModel table = new TableModel("Command", "Module", "Description");
            System.Collections.Generic.IReadOnlyList<ICommandDescriptor> active = _registry.GetActiveCommands();
            for (int i = 0; i < active.Count; i++)
            {
                ICommandDescriptor c = active[i];
                if (c.Hidden) continue;
                table.AddRow(c.Path, c.ModuleName, c.Description);
            }
            ctx.Output.WriteTable(table);
        }

        /// <summary>
        /// Show or change the session-global numeric display radix. Without
        /// an argument, prints the current radix. With an argument
        /// (<c>hex</c>, <c>dec</c>, <c>oct</c>, <c>bin</c>), updates it.
        /// Every command that renders integer values through
        /// <see cref="NumericFormatter"/> honours this preference in lockstep.
        /// </summary>
        /// <param name="radix">New radix (optional). Omit to query.</param>
        /// <param name="ctx">Context.</param>
        [Command("set.radix",
            Description = "Show or set the session-global integer display radix (hex/dec/oct/bin).",
            DetailedHelp = "Examples:\n  set.radix          show current\n  set.radix oct      switch to octal\n  set.radix hex      switch to hex (default)\n\nApplies to chip.read, chip.decode, register.list, memory.dump, and every other command that formats integer values.")]
        public void SetRadix(
            [Arg(Name = "radix", Description = "New radix: hex, dec, oct, bin (optional — omit to query)", Required = false)] string? radix,
            ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(radix))
            {
                NumericRadix current = NumericFormatter.GetRadix(ctx);
                ctx.Output.WriteLine("Current radix: " + current.ToString().ToLowerInvariant());
                return;
            }

            NumericRadix parsed;
            switch (radix.Trim().ToLowerInvariant())
            {
                case "hex": case "h": case "16": parsed = NumericRadix.Hex; break;
                case "dec": case "d": case "10": parsed = NumericRadix.Dec; break;
                case "oct": case "o": case "8": parsed = NumericRadix.Oct; break;
                case "bin": case "b": case "2": parsed = NumericRadix.Bin; break;
                default:
                    ctx.Output.WriteError("Unknown radix '" + radix + "'. Expected one of: hex, dec, oct, bin.");
                    return;
            }

            NumericFormatter.SetRadix(ctx, parsed);
            ctx.Output.WriteLine("Radix set to " + parsed.ToString().ToLowerInvariant() + ".");
        }
    }
}
