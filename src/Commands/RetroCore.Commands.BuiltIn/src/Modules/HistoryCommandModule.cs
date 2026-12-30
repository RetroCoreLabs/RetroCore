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
using RetroCore.Commands.History;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// The <c>history</c> command: the command lines typed in this program.
    /// </summary>
    [CommandModule(Name = "history", Category = CommandCategories.Program, Description = "The command lines typed in this program.")]
    public sealed class HistoryCommandModule
    {
        private readonly TypedCommandHistory _history;

        /// <summary>
        /// Builds the module with an empty list. Used by the reflection discoverer.
        /// </summary>
        public HistoryCommandModule()
            : this(new TypedCommandHistory())
        {
        }

        /// <summary>
        /// Builds the module on the lines the program keeps.
        /// </summary>
        /// <param name="history">
        /// The typed lines.
        /// </param>
        public HistoryCommandModule(TypedCommandHistory history)
        {
            _history = history ?? throw new ArgumentNullException(nameof(history));
        }

        /// <summary>
        /// Shows the typed lines with their numbers, oldest first.
        /// </summary>
        /// <param name="text">
        /// Shows only the lines with this text in them. Upper and lower case are the same.
        /// </param>
        /// <param name="count">
        /// How many of the newest lines to show; 0 shows all.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("history",
            Description = "Show the commands typed in this program, oldest first, or those with a text in them.",
            DetailedHelp =
                "history                   every typed command that is kept (the newest 500)\n" +
                "history --count 20        the newest 20\n" +
                "history mount             those with 'mount' in them\n" +
                "history mount --count 5   the newest 5 of those\n" +
                "history \"attach bd0\"      more than one word goes in quotes\n" +
                "\n" +
                "Only typed lines are kept, not those of a script. The list starts empty when the program starts.")]
        public void History(
            [Arg(Name = "text", Description = "Show only the lines with this text in them. Put quotes around more than one word.", Required = false)] string? text,
            [Opt(Name = "count", Description = "Show only this many, the newest ones (0 = all).")] int count,
            ICommandContext ctx)
        {
            if (count < 0)
            {
                ctx.Output.WriteError("--count takes 0 or more.");
                return;
            }

            string[] lines = _history.Copy(out long number);
            string wanted = text == null ? string.Empty : text.Trim();

            // Walk back from the newest until enough lines are found; then print forward.
            int first = lines.Length;
            int found = 0;
            for (int i = lines.Length - 1; i >= 0 && (count == 0 || found < count); i--)
            {
                if (!Matches(lines[i], wanted)) continue;
                first = i;
                found++;
            }

            if (found == 0)
            {
                ctx.Output.WriteLine(wanted.Length == 0
                    ? "No commands have been typed yet."
                    : "No typed command has '" + wanted + "' in it.");
                return;
            }

            for (int i = first; i < lines.Length; i++)
            {
                if (!Matches(lines[i], wanted)) continue;
                ctx.Output.WriteLine((number + i).ToString(CultureInfo.InvariantCulture).PadLeft(5) + "  " + lines[i]);
            }
        }

        private static bool Matches(string line, string wanted)
        {
            return wanted.Length == 0 || line.Contains(wanted, StringComparison.OrdinalIgnoreCase);
        }
    }
}
