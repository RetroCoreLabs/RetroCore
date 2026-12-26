//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// Declares one jumper or switch of an ISA card: its real choices, taken from the card's
    /// manual, and the factory setting.
    /// </summary>
    /// <remarks>
    /// A card's settings are only these choices, so a configuration window shows every jumper as
    /// a dropdown. <see cref="IsaJumperSettings"/> holds the values of one fitted card and
    /// refuses a value that is not one of the choices.
    /// </remarks>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
    public sealed class IsaJumperAttribute : Attribute
    {
        /// <summary>
        /// Declares a jumper.
        /// </summary>
        /// <param name="name">
        /// The jumper's short name, unique on the card (for example <c>io</c> or <c>irq</c>).
        /// </param>
        /// <param name="label">
        /// What the jumper sets, in plain words (for example <c>I/O address</c>).
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="name"/> is empty.
        /// </exception>
        public IsaJumperAttribute(string name, string label)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("A jumper needs a name.", nameof(name));
            }
            Name = name;
            Label = label ?? string.Empty;
        }

        /// <summary>
        /// Gets the jumper's short name.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets what the jumper sets, in plain words.
        /// </summary>
        public string Label { get; }

        /// <summary>
        /// Gets or sets the jumper's choices, separated by <c>|</c> (for example
        /// <c>220|240</c>).
        /// </summary>
        public string Choices { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the factory setting; it must be one of <see cref="Choices"/>.
        /// </summary>
        public string Default { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets whether the choices are hexadecimal numbers (an I/O or memory address).
        /// </summary>
        public bool Hex { get; set; }

        /// <summary>
        /// Gets or sets an optional plain-words text for each choice, as
        /// <c>choice=text</c> pairs separated by <c>|</c>; a choice without one is shown as it is.
        /// </summary>
        public string Labels { get; set; } = string.Empty;

        /// <summary>
        /// Splits <see cref="Choices"/> into its values.
        /// </summary>
        /// <returns>
        /// The choices in the order the card declares them; empty when there are none.
        /// </returns>
        public string[] GetChoices()
        {
            return SplitPipes(Choices);
        }

        /// <summary>
        /// Gets the plain-words text of one choice.
        /// </summary>
        /// <param name="choice">
        /// One of the jumper's choices.
        /// </param>
        /// <returns>
        /// The text from <see cref="Labels"/>, or <paramref name="choice"/> itself when it has none.
        /// </returns>
        public string GetChoiceLabel(string choice)
        {
            string[] pairs = SplitPipes(Labels);
            for (int i = 0; i < pairs.Length; i++)
            {
                int eq = pairs[i].IndexOf('=');
                if (eq > 0 && string.Equals(pairs[i].Substring(0, eq), choice, StringComparison.OrdinalIgnoreCase))
                {
                    return pairs[i].Substring(eq + 1);
                }
            }
            return choice;
        }

        // Splits a "a|b|c" list; empty parts are dropped.
        private static string[] SplitPipes(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return Array.Empty<string>();
            }
            string[] parts = text.Split('|');
            List<string> kept = new List<string>(parts.Length);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (part.Length > 0)
                {
                    kept.Add(part);
                }
            }
            return kept.ToArray();
        }
    }
}
