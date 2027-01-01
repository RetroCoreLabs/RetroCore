//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia.Controls;

using RetroCore.Debugger.Dap.Protocol.Enums;

using RetroCore.Desktop.Debugger.Models;
using RetroCore.Desktop.Debugger.Services;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>Asks where a breakpoint has to stop, and when. It closes when the debugger has set it.</summary>
    public sealed class BreakpointDialog : DebuggerDialog
    {
        private static readonly DapDataAccessType[] s_accesses = { DapDataAccessType.Write, DapDataAccessType.Read, DapDataAccessType.ReadWrite };
        private static readonly string[] s_accessWords = { "write", "read", "read or write" };

        private readonly DapSession _session;
        private readonly BreakpointKind _kind;
        private readonly BreakpointItem? _old;

        /// <summary>Builds the window.</summary>
        /// <param name="session">Sets the breakpoint.</param>
        /// <param name="kind">Which list it is for.</param>
        /// <param name="old">The breakpoint to change, or null for a new one.</param>
        public BreakpointDialog(DapSession session, BreakpointKind kind, BreakpointItem? old)
            : base(TitleOf(kind, old != null))
        {
            _session = session;
            _kind = kind;
            _old = old;
            string place = old == null ? string.Empty
                : kind == BreakpointKind.Line ? old.SourcePath + ":" + DapReader.Number(old.Line)
                : kind == BreakpointKind.Data ? old.Listed?.DataBreakpoint?.DataId ?? old.Location
                : old.Listed?.InstructionBreakpoint?.InstructionReference ?? old.Location;
            PlaceBox = Box(kind == BreakpointKind.Line ? "boot.s:12" : "0xE5CD", place);
            ConditionBox = Box("A == 0x10", old?.Condition ?? string.Empty);
            CountBox = Box("3, or >= 3", old?.HitCondition ?? string.Empty);
            MessageBox = Box("A is {A}", old?.LogMessage ?? string.Empty);
            AccessBox = new ComboBox { ItemsSource = s_accessWords, SelectedIndex = 0 };

            AddRow(kind == BreakpointKind.Line ? "File and line" : "Address", PlaceBox);
            if (kind == BreakpointKind.Data)
            {
                AddRow("Stop on a", AccessBox);
                DapDataAccessType access = old?.Listed?.DataBreakpoint?.AccessType ?? DapDataAccessType.Write;
                for (int i = 0; i < s_accesses.Length; i++)
                {
                    if (s_accesses[i] == access) AccessBox.SelectedIndex = i;
                }
            }
            AddRow("Only when", ConditionBox);
            AddRow("At count", CountBox);
            AddRow("Write a text", MessageBox);
            AddWords((kind == BreakpointKind.Line ? string.Empty : "An address is hexadecimal. ")
                + "A condition names registers, numbers such as 0x10 and memory as [0x400]. With a text to write, the machine does not stop.");
            MainButton = AddButtons(old == null ? "Add" : "Save", Send);
            Opened += (_, _) => PlaceBox.Focus();
        }

        /// <summary>Gets the box for the place.</summary>
        public TextBox PlaceBox { get; }

        /// <summary>Gets the box for the condition.</summary>
        public TextBox ConditionBox { get; }

        /// <summary>Gets the box for the count.</summary>
        public TextBox CountBox { get; }

        /// <summary>Gets the box for the text it writes.</summary>
        public TextBox MessageBox { get; }

        /// <summary>Gets the choice of read, write or both.</summary>
        public ComboBox AccessBox { get; }

        /// <summary>Gets the button that sets it.</summary>
        public Button MainButton { get; }

        private static string TitleOf(BreakpointKind kind, bool change)
        {
            return (change ? "Change " : "Add ") + (kind == BreakpointKind.Data ? "watchpoint" : "breakpoint");
        }

        private void Send()
        {
            BreakpointWish wish = new BreakpointWish
            {
                Kind = _kind,
                Place = PlaceBox.Text ?? string.Empty,
                Condition = ConditionBox.Text ?? string.Empty,
                HitCondition = CountBox.Text ?? string.Empty,
                LogMessage = MessageBox.Text ?? string.Empty,
                Access = s_accesses[AccessBox.SelectedIndex < 0 ? 0 : AccessBox.SelectedIndex],
                Replaces = _old,
            };
            MainButton.IsEnabled = false;
            _session.SetBreakpoint(wish, problem =>
            {
                MainButton.IsEnabled = true;
                if (problem.Length == 0) Close();
                else Problem.Show(problem);
            });
        }
    }
}
