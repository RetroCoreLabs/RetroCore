//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Interactivity;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// The question windows open now, ready to read on any thread without waiting for the window.
    /// </summary>
    /// <remarks>
    /// <para>The <c>ui.dialog.*</c> commands come from other threads and may hold the machine lock,
    /// which the window's thread may be waiting for. If they waited for that thread to look at its
    /// windows, neither would ever go on. So the window's thread keeps this list up to date as a
    /// question opens and closes, and a command only reads it.</para>
    /// <para>The list is never changed, only replaced by a new one, so a reader needs no lock.</para>
    /// </remarks>
    internal static class OpenQuestions
    {
        // ── Fields ──

        private static volatile OpenQuestion[] s_open = Array.Empty<OpenQuestion>();

        private static bool s_watching;

        // ── Properties ──

        /// <summary>
        /// Gets the open questions, oldest first.
        /// </summary>
        public static IReadOnlyList<OpenQuestion> All => s_open;

        // ── Public methods ──

        /// <summary>
        /// Starts keeping the list; a second call does nothing. On the window's thread.
        /// </summary>
        public static void Watch()
        {
            if (s_watching)
            {
                return;
            }
            s_watching = true;
            Window.WindowOpenedEvent.AddClassHandler<DialogWindow>(OnOpened);
            Window.WindowClosedEvent.AddClassHandler<DialogWindow>(OnClosed);
            for (int i = 0; i < Dialogs.Open.Count; i++)
            {
                Add(Dialogs.Open[i]);
            }
        }

        /// <summary>
        /// Tells whether a question is still open.
        /// </summary>
        /// <param name="question">
        /// The question.
        /// </param>
        /// <returns>
        /// True while its window is open.
        /// </returns>
        public static bool IsOpen(OpenQuestion question)
        {
            return IndexOf(question.Window) >= 0;
        }

        // ── Private methods ──

        private static void OnOpened(DialogWindow window, RoutedEventArgs e)
        {
            Add(window);
        }

        private static void OnClosed(DialogWindow window, RoutedEventArgs e)
        {
            int at = IndexOf(window);
            if (at < 0)
            {
                return;
            }
            OpenQuestion[] old = s_open;
            OpenQuestion[] left = new OpenQuestion[old.Length - 1];
            Array.Copy(old, 0, left, 0, at);
            Array.Copy(old, at + 1, left, at, left.Length - at);
            s_open = left;
        }

        private static void Add(DialogWindow window)
        {
            if (IndexOf(window) >= 0)
            {
                return;
            }
            OpenQuestion[] old = s_open;
            OpenQuestion[] more = new OpenQuestion[old.Length + 1];
            Array.Copy(old, more, old.Length);
            more[old.Length] = new OpenQuestion(window);
            s_open = more;
        }

        private static int IndexOf(DialogWindow window)
        {
            OpenQuestion[] open = s_open;
            for (int i = 0; i < open.Length; i++)
            {
                if (ReferenceEquals(open[i].Window, window))
                {
                    return i;
                }
            }
            return -1;
        }
    }
}
