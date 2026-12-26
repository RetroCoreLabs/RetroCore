//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Threading;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Commands.Console.Prompter
{
    /// <summary>
    /// Plain-console <see cref="ICommandPrompter"/>. Parameter prompts use
    /// <see cref="System.Console.ReadLine"/>; menus render a numbered list
    /// and read a key. Timeouts poll <see cref="System.Console.KeyAvailable"/>
    /// against a deadline.
    /// </summary>
    public sealed class ConsoleCommandPrompter : ICommandPrompter
    {
        /// <summary>Poll interval used when a menu has a timeout (milliseconds).</summary>
        private const int PollIntervalMs = 50;

        /// <inheritdoc/>
        public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx)
        {
            if (parameter == null) throw new ArgumentNullException(nameof(parameter));
            string defaultText = parameter.DefaultValue == null ? string.Empty : parameter.DefaultValue.ToString() ?? string.Empty;
            string prompt = parameter.Name
                + (string.IsNullOrEmpty(parameter.Description) ? string.Empty : " (" + parameter.Description + ")")
                + (defaultText.Length > 0 ? " [" + defaultText + "]" : string.Empty)
                + ": ";
            System.Console.Write(prompt);
            string? input = System.Console.ReadLine();
            if (string.IsNullOrWhiteSpace(input)) return parameter.DefaultValue;
            return input;
        }

        /// <inheritdoc/>
        public int? Choose(
            string title,
            IReadOnlyList<string> options,
            int defaultIndex,
            TimeSpan? timeout)
        {
            if (options == null || options.Count == 0) return null;
            if (!string.IsNullOrEmpty(title)) System.Console.WriteLine(title);
            for (int i = 0; i < options.Count; i++)
            {
                string marker = i == defaultIndex ? "*" : " ";
                System.Console.WriteLine(" " + marker + " " + (i + 1).ToString() + ". " + options[i]);
            }

            if (System.Console.IsInputRedirected)
            {
                // Non-interactive: echo the default and return it.
                System.Console.WriteLine("(default: " + (defaultIndex + 1).ToString() + ")");
                return defaultIndex;
            }

            TimeSpan prompt = timeout ?? Timeout.InfiniteTimeSpan;
            string hint = prompt == Timeout.InfiniteTimeSpan
                ? "Choice: "
                : "Choice (default " + (defaultIndex + 1).ToString()
                    + " in " + ((int)prompt.TotalSeconds).ToString() + "s): ";

            System.Console.Write(hint);

            ConsoleKeyInfo k;
            if (prompt == Timeout.InfiniteTimeSpan)
            {
                k = System.Console.ReadKey(intercept: true);
            }
            else
            {
                long deadlineTicks = DateTime.UtcNow.Ticks + prompt.Ticks;
                while (!System.Console.KeyAvailable)
                {
                    if (DateTime.UtcNow.Ticks >= deadlineTicks)
                    {
                        System.Console.WriteLine("(timeout - using default)");
                        return defaultIndex;
                    }
                    Thread.Sleep(PollIntervalMs);
                }
                k = System.Console.ReadKey(intercept: true);
            }

            System.Console.WriteLine(k.KeyChar);
            if (k.Key == ConsoleKey.Enter) return defaultIndex;
            if (char.IsDigit(k.KeyChar))
            {
                int n = k.KeyChar - '0';
                if (n >= 1 && n <= options.Count) return n - 1;
            }
            // Support letter keys as per MENUCHOICE (1/2/A/B).
            for (int i = 0; i < options.Count; i++)
            {
                string label = options[i];
                if (label.Length > 0
                    && char.ToLowerInvariant(label[0]) == char.ToLowerInvariant(k.KeyChar))
                {
                    return i;
                }
            }
            return defaultIndex;
        }

        /// <inheritdoc/>
        public bool Confirm(string question, bool defaultAnswer)
        {
            string hint = defaultAnswer ? " [Y/n] " : " [y/N] ";
            System.Console.Write((question ?? string.Empty) + hint);
            string? input = System.Console.ReadLine();
            if (string.IsNullOrWhiteSpace(input)) return defaultAnswer;
            string first = input.Trim().ToLowerInvariant();
            if (first.StartsWith("y", StringComparison.Ordinal)) return true;
            if (first.StartsWith("n", StringComparison.Ordinal)) return false;
            return defaultAnswer;
        }
    }
}
