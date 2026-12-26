//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// Edits a machine's startup script: the CLI command file RetroCore runs every time the machine
    /// starts. Load, edit, save, put the template in, and run it now.
    /// </summary>
    /// <remarks>
    /// The window owns nothing but the text box and the file. Where the file lives and what a new one
    /// says come from the shared <c>MachineStartupScript</c> in Cli.Hosts; running it goes through the
    /// host's script runner, the same path the File menu's Run Script uses. The title carries a star
    /// while there are unsaved changes, and Ctrl+S saves. This replaces the legacy Script Editor
    /// window, which edited the same kind of file under its old name.
    /// </remarks>
    public sealed class ScriptEditorWindow : Window
    {
        /// <summary>
        /// Runs a saved script file and says whether it ran without a command error.
        /// </summary>
        /// <param name="path">
        /// The script file to run.
        /// </param>
        /// <returns>
        /// <c>true</c> when every command succeeded.
        /// </returns>
        public delegate bool ScriptRunner(string path);

        private readonly string _path;
        private readonly string _template;
        private readonly ScriptRunner? _runner;
        private readonly TextBox _editor;
        private readonly TextBlock _status;
        private bool _dirty;
        private bool _loading;

        /// <summary>
        /// Builds the editor for the script at <paramref name="path"/>.
        /// </summary>
        /// <param name="path">
        /// The script file; it need not exist yet.
        /// </param>
        /// <param name="template">
        /// The text "Insert template" puts at the caret.
        /// </param>
        /// <param name="machineDisplayName">
        /// The machine's name, for the title.
        /// </param>
        /// <param name="runner">
        /// Runs the saved file for "Save and run", or <c>null</c> when nothing can run it.
        /// </param>
        public ScriptEditorWindow(string path, string template, string machineDisplayName, ScriptRunner? runner)
        {
            _path = path;
            _template = template;
            _runner = runner;

            Width = 760;
            Height = 560;
            MinWidth = 420;
            MinHeight = 300;
            Background = Themes.ThemeBrushes.WindowBackground;

            _editor = new TextBox
            {
                AcceptsReturn = true,
                AcceptsTab = true,
                TextWrapping = TextWrapping.NoWrap,
                FontFamily = UiParts.MonoFont,
                VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            // The Text property change, not TextChanged: the latter is raised only for edits made
            // through the text box's own input path, so a programmatic Text set would not mark dirty.
            _editor.PropertyChanged += OnEditorPropertyChanged;

            _status = new TextBlock
            {
                Foreground = Themes.ThemeBrushes.SecondaryText,
                VerticalAlignment = VerticalAlignment.Center,
            };

            Button save = new Button { Content = "Save" };
            save.Click += OnSaveClicked;
            Button reload = new Button { Content = "Reload" };
            reload.Click += OnReloadClicked;
            Button insert = new Button { Content = "Insert template" };
            insert.Click += OnInsertTemplateClicked;
            Button run = new Button { Content = "Save and run", IsEnabled = runner != null };
            run.Click += OnSaveAndRunClicked;
            Button close = new Button { Content = "Close" };
            close.Click += OnCloseClicked;

            StackPanel toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            toolbar.Children.Add(save);
            toolbar.Children.Add(reload);
            toolbar.Children.Add(insert);
            toolbar.Children.Add(run);
            toolbar.Children.Add(close);
            toolbar.Children.Add(_status);

            StackPanel header = new StackPanel { Spacing = 4 };
            header.Children.Add(UiParts.Caption(
                "RetroCore runs this file every time " + machineDisplayName + " starts, after its saved options, "
                + "ports and disks are applied. One CLI command per line; # starts a comment."));
            header.Children.Add(UiParts.MonoCaption(path));

            Grid root = new Grid { Margin = new Thickness(12), RowSpacing = 10 };
            root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            root.RowDefinitions.Add(new RowDefinition(GridLength.Star));
            root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(header, 0);
            Grid.SetRow(_editor, 1);
            Grid.SetRow(toolbar, 2);
            root.Children.Add(header);
            root.Children.Add(_editor);
            root.Children.Add(toolbar);
            Content = root;

            KeyDown += OnWindowKeyDown;
            Reload();
        }

        /// <summary>
        /// Gets the script file the editor edits.
        /// </summary>
        public string Path
        {
            get { return _path; }
        }

        /// <summary>
        /// Gets or sets the text in the editor.
        /// </summary>
        public string Text
        {
            get { return _editor.Text ?? string.Empty; }
            set { _editor.Text = value; }
        }

        /// <summary>
        /// Gets whether the editor holds changes that are not on disk.
        /// </summary>
        public bool IsDirty
        {
            get { return _dirty; }
        }

        /// <summary>
        /// Gets the status line's text.
        /// </summary>
        public string StatusText
        {
            get { return _status.Text ?? string.Empty; }
        }

        /// <summary>
        /// Writes the editor text to the script file, creating its folder when needed.
        /// </summary>
        /// <returns>
        /// <c>true</c> when the file was written.
        /// </returns>
        public bool Save()
        {
            try
            {
                string? folder = System.IO.Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(folder))
                {
                    Directory.CreateDirectory(folder);
                }
                File.WriteAllText(_path, Text);
                SetDirty(false);
                _status.Text = "Saved.";
                return true;
            }
            catch (Exception ex)
            {
                _status.Text = "Could not save: " + ex.Message;
                return false;
            }
        }

        /// <summary>
        /// Replaces the editor text with the file on disk, or empties it when there is no file yet.
        /// </summary>
        public void Reload()
        {
            _loading = true;
            try
            {
                if (File.Exists(_path))
                {
                    _editor.Text = File.ReadAllText(_path);
                    _status.Text = "Loaded.";
                }
                else
                {
                    _editor.Text = string.Empty;
                    _status.Text = "New script, not saved yet. Insert the template to start.";
                }
            }
            catch (Exception ex)
            {
                _editor.Text = string.Empty;
                _status.Text = "Could not read: " + ex.Message;
            }
            finally
            {
                _loading = false;
            }
            SetDirty(false);
        }

        /// <summary>
        /// Puts the template at the caret.
        /// </summary>
        public void InsertTemplate()
        {
            string existing = Text;
            int caret = _editor.CaretIndex;
            if (caret < 0 || caret > existing.Length)
            {
                caret = existing.Length;
            }
            _editor.Text = existing.Insert(caret, _template);
            _editor.CaretIndex = caret + _template.Length;
            _status.Text = "Template inserted.";
        }

        // ── Private methods ──

        private void SetDirty(bool dirty)
        {
            _dirty = dirty;
            Title = dirty ? "Startup Script *" : "Startup Script";
        }

        private void OnEditorPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == TextBox.TextProperty && !_loading && !_dirty)
            {
                SetDirty(true);
                _status.Text = "Modified.";
            }
        }

        private void OnSaveClicked(object? sender, RoutedEventArgs e)
        {
            Save();
        }

        private void OnReloadClicked(object? sender, RoutedEventArgs e)
        {
            Reload();
        }

        private void OnInsertTemplateClicked(object? sender, RoutedEventArgs e)
        {
            InsertTemplate();
        }

        /// <summary>
        /// Saves, then runs the file through the host.
        /// </summary>
        /// <param name="sender">
        /// The "Save and run" button.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private void OnSaveAndRunClicked(object? sender, RoutedEventArgs e)
        {
            if (_runner == null || !Save())
            {
                return;
            }
            bool ok = _runner(_path);
            _status.Text = ok ? "Saved and ran." : "Saved; the script reported errors — see the console.";
        }

        private void OnCloseClicked(object? sender, RoutedEventArgs e)
        {
            Close();
        }

        private void OnWindowKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.S && (e.KeyModifiers & KeyModifiers.Control) != 0)
            {
                Save();
                e.Handled = true;
            }
        }
    }
}
