//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using Avalonia.Controls;
using Avalonia.Platform.Storage;

using RetroCore.Debugger.Dap.Protocol.Requests;

using RetroCore.Desktop.Debugger.Services;

namespace RetroCore.Desktop.Debugger.Views
{
    /// <summary>Asks which program to start in the machine the window looks at.</summary>
    public sealed class LaunchDialog : DebuggerDialog
    {
        private readonly DapSession _session;

        /// <summary>Builds the window.</summary>
        /// <param name="session">Starts the program.</param>
        public LaunchDialog(DapSession session)
            : base("Start a program")
        {
            _session = session;
            ProgramBox = Box("the program's file", string.Empty);
            SourceBox = Box("when the debugger needs one", string.Empty);
            MapBox = Box("when the debugger needs one", string.Empty);
            FolderBox = Box("when the debugger needs one", string.Empty);
            StopBox = new CheckBox { Content = "Do not start it yet" };
            ToolTip.SetTip(StopBox, "Load it and stand still at its first instruction. A C64 program is found by the SYS in its first BASIC line; one without SYS is loaded and has to be told RUN, so set a breakpoint first.");

            Button browse = new Button { Content = "Browse…", Margin = new Avalonia.Thickness(8, 0, 0, 0) };
            browse.Click += OnBrowse;
            // A file of another computer is not found by looking here.
            browse.IsEnabled = !session.IsRemote;
            DockPanel program = new DockPanel();
            DockPanel.SetDock(browse, Avalonia.Controls.Dock.Right);
            program.Children.Add(browse);
            program.Children.Add(ProgramBox);
            AddRow("Program", program);
            if (session.IsRemote)
            {
                // The debugger of this program loads the file and needs nothing else.
                AddRow("Source file", SourceBox);
                AddRow("Map file", MapBox);
                AddRow("Folder", FolderBox);
            }
            AddRow(string.Empty, StopBox);
            MainButton = AddButtons("Start", Send);
            Opened += (_, _) => ProgramBox.Focus();
        }

        /// <summary>Gets the box for the program.</summary>
        public TextBox ProgramBox { get; }

        /// <summary>Gets the box for its source file.</summary>
        public TextBox SourceBox { get; }

        /// <summary>Gets the box for its map file.</summary>
        public TextBox MapBox { get; }

        /// <summary>Gets the box for the folder it works in.</summary>
        public TextBox FolderBox { get; }

        /// <summary>Gets the choice to load the program and stand still.</summary>
        public CheckBox StopBox { get; }

        /// <summary>Gets the button that starts it.</summary>
        public Button MainButton { get; }

        private async void OnBrowse(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            IReadOnlyList<IStorageFile> picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Program to start" });
            string? path = picked.Count == 0 ? null : picked[0].TryGetLocalPath();
            if (path != null) ProgramBox.Text = path;
        }

        private void Send()
        {
            string program = (ProgramBox.Text ?? string.Empty).Trim();
            if (program.Length == 0)
            {
                Problem.Show("Say which program.");
                return;
            }
            LaunchRequest launch = new LaunchRequest
            {
                Program = program,
                SourceFile = OrNull(SourceBox),
                MapFile = OrNull(MapBox),
                Cwd = OrNull(FolderBox),
                StopOnEntry = StopBox.IsChecked == true,
            };
            MainButton.IsEnabled = false;
            _session.Launch(launch, problem =>
            {
                MainButton.IsEnabled = true;
                if (problem.Length == 0) Close();
                else Problem.Show(problem);
            });
        }

        private static string? OrNull(TextBox box) => string.IsNullOrWhiteSpace(box.Text) ? null : box.Text.Trim();
    }
}
