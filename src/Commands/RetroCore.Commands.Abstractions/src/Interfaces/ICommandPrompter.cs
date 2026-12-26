//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Commands.Abstractions
{
    /// <summary>
    /// UI-agnostic prompter. Used by the script interpreter's menu directives
    /// and by UI-direct invocation when the caller needs to ask for a
    /// parameter value interactively.
    /// </summary>
    /// <remarks>
    /// Each UI adapter implements this in its native style: the plain console
    /// shows a numbered list and reads a key; Spectre renders a
    /// <c>SelectionPrompt</c>; Terminal.Gui opens a modal dialog; Avalonia and
    /// Blazor render a native form. Every method is synchronous — the
    /// prompter blocks the caller until the user answers (or until a
    /// timeout elapses, for <see cref="Choose"/>).
    /// </remarks>
    public interface ICommandPrompter
    {
        /// <summary>
        /// Prompt the user for a parameter value. The prompter picks an
        /// appropriate control based on
        /// <see cref="IParameterDescriptor.Type"/>.
        /// </summary>
        /// <param name="parameter">Descriptor of the argument being collected.</param>
        /// <param name="ctx">Current context (drives completion and validation).</param>
        /// <returns>The typed value, or <see langword="null"/> when cancelled.</returns>
        object? Prompt(IParameterDescriptor parameter, ICommandContext ctx);

        /// <summary>
        /// Present a menu of options and return the selected index. Used by
        /// the scripting DSL's <c>MENUSTART</c>/<c>SHOWMENU</c> directives.
        /// </summary>
        /// <param name="title">Menu title.</param>
        /// <param name="options">Menu choice labels in display order.</param>
        /// <param name="defaultIndex">
        /// Default selection if the user presses enter without choosing or the
        /// timeout elapses.
        /// </param>
        /// <param name="timeout">
        /// Optional timeout; when it elapses, <paramref name="defaultIndex"/>
        /// is returned. Pass <see langword="null"/> for no timeout.
        /// </param>
        /// <returns>The zero-based chosen index, or <see langword="null"/> when cancelled.</returns>
        int? Choose(
            string title,
            IReadOnlyList<string> options,
            int defaultIndex,
            TimeSpan? timeout);

        /// <summary>
        /// Present a menu in which some lines step a value instead of ending the menu.
        /// </summary>
        /// <remarks>
        /// A value line (a script's MENUVAR line, a setting that steps through its values) is
        /// marked in <paramref name="cycling"/>. A chooser that shows the menu itself takes Space
        /// on a value line as choosing it, so the caller steps the value and shows the menu again,
        /// as the old RetroCore menu did; Space on any other line does nothing. A chooser that
        /// does not care gets the same as <see cref="Choose"/>, which this calls by default.
        /// </remarks>
        /// <param name="title">
        /// Menu title.
        /// </param>
        /// <param name="options">
        /// Menu choice labels in display order.
        /// </param>
        /// <param name="cycling">
        /// For each label in <paramref name="options"/>, true when it is a value line.
        /// </param>
        /// <param name="defaultIndex">
        /// Default selection if the user accepts without choosing or the timeout elapses.
        /// </param>
        /// <param name="timeout">
        /// Optional timeout, or null for none.
        /// </param>
        /// <returns>
        /// The zero-based chosen index, or null when cancelled.
        /// </returns>
        int? ChooseWithValueLines(
            string title,
            IReadOnlyList<string> options,
            IReadOnlyList<bool> cycling,
            int defaultIndex,
            TimeSpan? timeout)
        {
            return Choose(title, options, defaultIndex, timeout);
        }

        /// <summary>
        /// Ask a yes/no question. Convenience entry on top of
        /// <see cref="Choose"/>.
        /// </summary>
        /// <param name="question">The question text.</param>
        /// <param name="defaultAnswer">Default when the user accepts without choosing.</param>
        bool Confirm(string question, bool defaultAnswer);
    }
}
