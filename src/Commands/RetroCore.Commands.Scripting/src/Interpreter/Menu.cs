//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Commands.Scripting.Interpreter
{
    /// <summary>
    /// One menu registered by the script. Built by the <c>MENUSTART</c>
    /// through <c>MENUEND</c> block and rendered on <c>SHOWMENU</c> /
    /// <c>MENU</c> via <see cref="RetroCore.Commands.Abstractions.ICommandPrompter"/>.
    /// </summary>
    public sealed class Menu
    {
        /// <summary>Construct an empty menu with a name.</summary>
        /// <param name="name">Menu name (case-insensitive lookup).</param>
        public Menu(string name)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Title = string.Empty;
            Choices = new List<MenuChoice>();
            Variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Menu name (the LABEL it was defined under).</summary>
        public string Name { get; }

        /// <summary>Menu title text.</summary>
        public string Title { get; set; }

        /// <summary>Default choice key (matches a <see cref="MenuChoice.Key"/>).</summary>
        public string DefaultKey { get; set; } = string.Empty;

        /// <summary>
        /// Optional timeout in seconds. <c>0</c> means no timeout — wait
        /// indefinitely.
        /// </summary>
        public int TimeoutSeconds { get; set; }

        /// <summary>Menu entries in display order.</summary>
        public List<MenuChoice> Choices { get; }

        /// <summary>Menu-scoped variables set by <c>MENUVAR</c>.</summary>
        public Dictionary<string, string> Variables { get; }
    }

    /// <summary>
    /// One menu entry. The <see cref="Key"/> is what the user presses; the
    /// <see cref="Label"/> text is the jump target (typically a label).
    /// </summary>
    public sealed class MenuChoice
    {
        /// <summary>Construct a menu choice.</summary>
        /// <param name="key">Key the user presses (for example <c>1</c>, <c>A</c>).</param>
        /// <param name="label">Jump target label, or any identifier the caller can act on.</param>
        /// <param name="description">Description text shown next to the choice.</param>
        public MenuChoice(string key, string label, string description)
        {
            Key = key ?? string.Empty;
            Label = label ?? string.Empty;
            Description = description ?? string.Empty;
        }

        /// <summary>Key the user presses.</summary>
        public string Key { get; }

        /// <summary>Jump target or chosen identifier.</summary>
        public string Label { get; }

        /// <summary>Description shown alongside.</summary>
        public string Description { get; }

        /// <summary>
        /// Gets the variable a cycling choice (old form of MENUVAR) sets, or an empty string for an
        /// ordinary choice.
        /// </summary>
        /// <remarks>
        /// Taking a cycling choice does not leave the menu: the variable moves to its next value and
        /// the menu is shown again, as in the old RetroCore menu.
        /// </remarks>
        public string CycleVariable { get; init; } = string.Empty;

        /// <summary>
        /// Gets the values a cycling choice moves through, in order.
        /// </summary>
        public string[] CycleValues { get; init; } = System.Array.Empty<string>();

        /// <summary>
        /// Gets the text shown for each of <see cref="CycleValues"/>.
        /// </summary>
        public string[] CycleLabels { get; init; } = System.Array.Empty<string>();

        /// <summary>
        /// Gets a value indicating whether this is a cycling choice.
        /// </summary>
        public bool IsCycling => CycleVariable.Length > 0 && CycleValues.Length > 0;
    }
}
