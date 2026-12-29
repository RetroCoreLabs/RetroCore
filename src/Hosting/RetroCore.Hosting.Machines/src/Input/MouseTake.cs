//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Hosting.Machines.Input
{
    /// <summary>
    /// When the running machine takes the mouse of the computer: the program-wide choice in Settings,
    /// the same in both programs.
    /// </summary>
    public enum MouseTake
    {
        /// <summary>On a click in the machine's picture. What a user has who never chose.</summary>
        Click,

        /// <summary>As soon as the pointer moves into the machine's picture.</summary>
        Move,

        /// <summary>Never.</summary>
        Never,
    }

    /// <summary>
    /// The words and texts of <see cref="MouseTake"/>: one place for the command, the saved line and
    /// the Settings page.
    /// </summary>
    public static class MouseTakes
    {
        /// <summary>The key of the saved choice in preferences.txt.</summary>
        public const string PreferenceKey = "mouse-capture";

        /// <summary>The choices, in the order the Settings page shows them.</summary>
        private static readonly MouseTake[] Choices = { MouseTake.Click, MouseTake.Move, MouseTake.Never };

        /// <summary>Gets how many choices there are.</summary>
        public static int Count => Choices.Length;

        /// <summary>
        /// Gets a choice by its place in the list.
        /// </summary>
        /// <param name="index">The place, from 0.</param>
        /// <returns>The choice.</returns>
        public static MouseTake At(int index)
        {
            return Choices[index];
        }

        /// <summary>
        /// Gets the word of a choice, as typed after <c>mouse.capture</c> and as saved.
        /// </summary>
        /// <param name="take">The choice.</param>
        /// <returns><c>click</c>, <c>move</c> or <c>never</c>.</returns>
        public static string Word(MouseTake take)
        {
            return take switch
            {
                MouseTake.Move => "move",
                MouseTake.Never => "never",
                _ => "click",
            };
        }

        /// <summary>
        /// Gets the text of a choice in the Settings page.
        /// </summary>
        /// <param name="take">The choice.</param>
        /// <returns>The text.</returns>
        public static string Label(MouseTake take)
        {
            return take switch
            {
                MouseTake.Move => "When the pointer moves into the picture",
                MouseTake.Never => "Never",
                _ => "On a click in the picture",
            };
        }

        /// <summary>
        /// Gets one line on what a choice does and how to get the mouse back.
        /// </summary>
        /// <param name="take">The choice.</param>
        /// <returns>The line.</returns>
        public static string Explanation(MouseTake take)
        {
            return take switch
            {
                MouseTake.Move => "The machine takes the mouse as soon as the pointer is over its picture. Ctrl+Alt+G gives it back.",
                MouseTake.Never => "The mouse stays free. A machine with a mouse follows it only while it is over the picture, so the two arrows can drift apart.",
                _ => "The mouse stays free until a click in the machine's picture; the machine does not see that click. Ctrl+Alt+G gives the mouse back.",
            };
        }

        /// <summary>
        /// Reads a word.
        /// </summary>
        /// <param name="text">The text, or null.</param>
        /// <param name="take">The choice; <see cref="MouseTake.Click"/> when the text is no word of it.</param>
        /// <returns>True when the text is one of the three words.</returns>
        public static bool TryParse(string? text, out MouseTake take)
        {
            string word = (text ?? string.Empty).Trim();
            for (int i = 0; i < Choices.Length; i++)
            {
                if (string.Equals(word, Word(Choices[i]), StringComparison.OrdinalIgnoreCase))
                {
                    take = Choices[i];
                    return true;
                }
            }
            take = MouseTake.Click;
            return false;
        }
    }
}
