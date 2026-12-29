//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// One open question window, with what another thread may know of it (see
    /// <see cref="OpenQuestions"/>). Its text and buttons do not change while it is open.
    /// </summary>
    internal sealed class OpenQuestion
    {
        // ── Fields ──

        private readonly string[] _buttons;

        // ── Constructors ──

        /// <summary>
        /// Reads a question window. On the window's thread.
        /// </summary>
        /// <param name="window">
        /// The window.
        /// </param>
        public OpenQuestion(DialogWindow window)
        {
            Window = window;
            IReadOnlyList<string> words = window.ButtonWords;
            _buttons = new string[words.Count];
            string line = window.Heading;
            for (int i = 0; i < words.Count; i++)
            {
                _buttons[i] = words[i];
                line += " [" + words[i] + "]";
            }
            Line = line;
        }

        // ── Properties ──

        /// <summary>
        /// Gets the window. Only the window's thread may use it.
        /// </summary>
        public DialogWindow Window { get; }

        /// <summary>
        /// Gets the question and its buttons as one line.
        /// </summary>
        public string Line { get; }

        // ── Public methods ──

        /// <summary>
        /// Tells whether the question has a button.
        /// </summary>
        /// <param name="words">
        /// The words on the button; upper and lower case are the same.
        /// </param>
        /// <returns>
        /// True when it has one.
        /// </returns>
        public bool HasButton(string words)
        {
            for (int i = 0; i < _buttons.Length; i++)
            {
                if (string.Equals(_buttons[i], words, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
