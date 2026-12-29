//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using RetroCore.Commands.Abstractions;

namespace RetroCore.Commands.Help
{
    /// <summary>Which page of the help menu is shown.</summary>
    public enum HelpMenuPage
    {
        /// <summary>The list of groups.</summary>
        Groups,

        /// <summary>The commands of one group.</summary>
        Commands,

        /// <summary>The help text of one command.</summary>
        Command,
    }

    /// <summary>A key of the help menu.</summary>
    public enum HelpMenuKey
    {
        /// <summary>One line up; from the first line to the last.</summary>
        Up,

        /// <summary>One line down; from the last line to the first.</summary>
        Down,

        /// <summary>One screen up.</summary>
        PageUp,

        /// <summary>One screen down.</summary>
        PageDown,

        /// <summary>To the first line.</summary>
        First,

        /// <summary>To the last line.</summary>
        Last,

        /// <summary>Open the marked line; on a command's text, take the command.</summary>
        Enter,

        /// <summary>One page back; from the groups, leave the help.</summary>
        Back,

        /// <summary>Leave the help from any page.</summary>
        Close,
    }

    /// <summary>What a key did to the help menu.</summary>
    public enum HelpMenuStep
    {
        /// <summary>Nothing the menu knows; on a command's text the arrows move the text, which the window does.</summary>
        None,

        /// <summary>Another line or another page: draw again.</summary>
        Changed,

        /// <summary>The help is left.</summary>
        Closed,

        /// <summary>The command shown is wanted on the command line.</summary>
        Taken,
    }

    /// <summary>One line of a list in the help menu.</summary>
    public sealed class HelpMenuItem
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="HelpMenuItem"/> class.
        /// </summary>
        /// <param name="number">The number that chooses the line.</param>
        /// <param name="text">The group or the command.</param>
        /// <param name="note">What it is, the whole text.</param>
        public HelpMenuItem(int number, string text, string note)
        {
            Number = number;
            Text = text;
            Note = note;
        }

        /// <summary>Gets the number that chooses the line.</summary>
        public int Number { get; }

        /// <summary>Gets the group or the command.</summary>
        public string Text { get; }

        /// <summary>Gets what it is.</summary>
        public string Note { get; }
    }

    /// <summary>
    /// The help menu: the groups, the commands of a group, the text of a command. It draws nothing.
    /// </summary>
    /// <remarks>
    /// <para>The same menu is drawn on a terminal, in the command line over the picture, and in a window, so the
    /// keys are the same in all three.</para>
    /// <para>A line is opened with Enter or with its number. While a number can still get another digit (4 in a
    /// list of 46) the line is only marked, and Enter opens it or the next digit goes on.</para>
    /// </remarks>
    public sealed class HelpMenu
    {
        private readonly List<HelpGroup> _groups;
        private readonly List<HelpMenuItem> _items = new List<HelpMenuItem>();
        private int _group;
        private int _command;
        private int _typed;

        /// <summary>
        /// Initializes a new instance of the <see cref="HelpMenu"/> class on the page with the groups.
        /// </summary>
        /// <param name="index">The commands there are now.</param>
        public HelpMenu(HelpIndex index)
        {
            ArgumentNullException.ThrowIfNull(index);
            _groups = index.Groups();
            Show(HelpMenuPage.Groups, 0);
        }

        /// <summary>Gets the page shown.</summary>
        public HelpMenuPage Page { get; private set; }

        /// <summary>Gets the heading of the page.</summary>
        public string Title { get; private set; } = string.Empty;

        /// <summary>Gets the lines of the list; empty on a command's text.</summary>
        public IReadOnlyList<HelpMenuItem> Items => _items;

        /// <summary>Gets the marked line of the list, counted from 0.</summary>
        public int Selected { get; private set; }

        /// <summary>Gets the command whose text is shown, or null on a list.</summary>
        public ICommandDescriptor? Command => Page == HelpMenuPage.Command ? _groups[_group].Commands[_command] : null;

        /// <summary>Gets the help text of the command shown; empty on a list.</summary>
        public string Text => Command == null ? string.Empty : HelpRenderer.CommandText(Command);

        /// <summary>Gets the line that says what the keys do on this page.</summary>
        public string Keys
        {
            get
            {
                switch (Page)
                {
                    case HelpMenuPage.Groups: return "Up/Down or number, Enter = open, Esc = leave the help";
                    case HelpMenuPage.Commands: return "Up/Down or number, Enter = open, Esc = back to the groups";
                    default: return "Enter = put it on the command line, Up/Down = move the text, Esc = back";
                }
            }
        }

        /// <summary>
        /// Handles one key.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <param name="pageSize">How many lines a screen of the list has.</param>
        /// <returns>What the key did.</returns>
        public HelpMenuStep Handle(HelpMenuKey key, int pageSize)
        {
            _typed = 0;
            int last = _items.Count - 1;
            switch (key)
            {
                case HelpMenuKey.Enter: return Open();
                case HelpMenuKey.Back: return Back();
                case HelpMenuKey.Close: return HelpMenuStep.Closed;
            }

            if (last < 0) return HelpMenuStep.None;
            switch (key)
            {
                case HelpMenuKey.Up: Selected = Selected == 0 ? last : Selected - 1; break;
                case HelpMenuKey.Down: Selected = Selected == last ? 0 : Selected + 1; break;
                case HelpMenuKey.PageUp: Selected = Math.Max(0, Selected - pageSize); break;
                case HelpMenuKey.PageDown: Selected = Math.Min(last, Selected + pageSize); break;
                case HelpMenuKey.First: Selected = 0; break;
                case HelpMenuKey.Last: Selected = last; break;
            }

            return HelpMenuStep.Changed;
        }

        /// <summary>
        /// Handles a typed digit of a line's number.
        /// </summary>
        /// <param name="digit">0 to 9.</param>
        /// <returns>What it did: the line is marked, or opened when no longer number starts like this.</returns>
        public HelpMenuStep HandleDigit(int digit)
        {
            if (_items.Count == 0 || digit < 0 || digit > 9) return HelpMenuStep.None;
            int number = (_typed * 10) + digit;
            if (number > _items.Count) number = digit;
            _typed = 0;
            if (number == 0 || number > _items.Count) return HelpMenuStep.None;
            Selected = number - 1;
            if (number * 10 > _items.Count) return Open();
            _typed = number;
            return HelpMenuStep.Changed;
        }

        /// <summary>
        /// Marks a line, as a click on it does.
        /// </summary>
        /// <param name="line">The line, counted from 0.</param>
        public void Select(int line)
        {
            _typed = 0;
            if (line >= 0 && line < _items.Count) Selected = line;
        }

        /// <summary>
        /// Goes straight to the text of one command.
        /// </summary>
        /// <param name="path">The command, such as <c>device.boot</c>.</param>
        /// <returns><see langword="false"/> when there is no such command now; the page is unchanged.</returns>
        public bool ShowCommand(string path)
        {
            for (int g = 0; g < _groups.Count; g++)
            {
                IReadOnlyList<ICommandDescriptor> commands = _groups[g].Commands;
                for (int c = 0; c < commands.Count; c++)
                {
                    if (!string.Equals(commands[c].Path, path, StringComparison.OrdinalIgnoreCase)) continue;
                    _group = g;
                    _command = c;
                    Show(HelpMenuPage.Command, 0);
                    return true;
                }
            }

            return false;
        }

        private HelpMenuStep Open()
        {
            if (Page == HelpMenuPage.Command) return HelpMenuStep.Taken;
            if (_items.Count == 0) return HelpMenuStep.None;
            if (Page == HelpMenuPage.Groups)
            {
                _group = Selected;
                Show(HelpMenuPage.Commands, 0);
            }
            else
            {
                _command = Selected;
                Show(HelpMenuPage.Command, 0);
            }

            return HelpMenuStep.Changed;
        }

        // Back to the page before, with the line it came from marked.
        private HelpMenuStep Back()
        {
            if (Page == HelpMenuPage.Groups) return HelpMenuStep.Closed;
            if (Page == HelpMenuPage.Commands) Show(HelpMenuPage.Groups, _group);
            else Show(HelpMenuPage.Commands, _command);
            return HelpMenuStep.Changed;
        }

        private void Show(HelpMenuPage page, int selected)
        {
            Page = page;
            Selected = selected;
            _typed = 0;
            _items.Clear();
            switch (page)
            {
                case HelpMenuPage.Groups:
                    Title = "Help";
                    for (int i = 0; i < _groups.Count; i++)
                    {
                        _items.Add(new HelpMenuItem(i + 1, _groups[i].Title, _groups[i].Words));
                    }

                    break;

                case HelpMenuPage.Commands:
                    Title = "Help > " + _groups[_group].Title;
                    IReadOnlyList<ICommandDescriptor> commands = _groups[_group].Commands;
                    for (int i = 0; i < commands.Count; i++)
                    {
                        _items.Add(new HelpMenuItem(i + 1, commands[i].Path, commands[i].Description));
                    }

                    break;

                default:
                    Title = "Help > " + _groups[_group].Title + " > " + _groups[_group].Commands[_command].Path;
                    break;
            }
        }
    }
}
