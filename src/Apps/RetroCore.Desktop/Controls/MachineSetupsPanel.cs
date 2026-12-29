//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

using RetroCore.Hosting.Machines.Config;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The Setups page of the machine settings window: the saved setups of the running machine's
    /// board, with Load, Save over, Save as, Rename and Delete, and what the selected setup holds.
    /// </summary>
    /// <remarks>
    /// <para>A setup is a saved, named version of one machine: board and BIOS ROM, memory, cards,
    /// ports, printers, controllers, which disk images go in which drive, and its own BIOS settings
    /// and network card address (<c>src/docs/architecture/machine-setups-design.md</c>,
    /// with Ronny's decisions of 2026-11-18). The page works on the shared
    /// <see cref="MachineConfigStore"/>, so it does the same as the commands.</para>
    /// <para>Load only fills the settings window with the chosen setup; the window stays open and
    /// nothing restarts. Save + reboot then puts the setup in use and restarts the machine (only
    /// when something a restart picks up differs); Cancel leaves everything as it was (Ronny,
    /// 2026-11-18, after trying the first version, which restarted at once).</para>
    /// <para>Questions are asked on the page itself, in a bar above the buttons, with the answers as
    /// buttons: "Setup X has changes. Save them / Throw them away / Cancel" (before Load), "Delete
    /// setup X? This cannot be undone."</para>
    /// <para>Control names, for tests and automation: the list <c>setups-list</c>; the buttons
    /// <c>setups-load</c>, <c>setups-save-over</c>, <c>setups-save-as</c>, <c>setups-rename</c>,
    /// <c>setups-delete</c>; the name box <c>setups-name</c> (for Save as and Rename); the
    /// question bar <c>setups-question</c> with its text <c>setups-question-text</c> and answers
    /// <c>setups-answer-0</c>, <c>setups-answer-1</c>, <c>setups-answer-2</c>; the status line
    /// <c>setups-status</c>; the summary of the selected setup <c>setups-summary</c>.</para>
    /// </remarks>
    public sealed class MachineSetupsPanel : StackPanel
    {
        // ── Fields ──

        /// <summary>The settings of every model, with their setups.</summary>
        private readonly MachineConfigStore _store;

        /// <summary>The running machine's model.</summary>
        private readonly MachineConfigKey _machine;

        /// <summary>Has the running machine write its battery-backed memory now.</summary>
        private readonly FlushHandler _flush;

        /// <summary>Fills the settings window with a setup (Load).</summary>
        private readonly SetupPickedHandler _picked;

        /// <summary>The setups, one line each.</summary>
        private readonly ListBox _list = new ListBox { Name = "setups-list", MinHeight = 140, MaxHeight = 240 };

        /// <summary>The name for Save as and Rename.</summary>
        private readonly TextBox _name = new TextBox { Name = "setups-name", Width = 260, PlaceholderText = "Name of the setup" };

        /// <summary>The bar that asks a question.</summary>
        private readonly Border _question;

        /// <summary>The question asked.</summary>
        private readonly TextBlock _questionText = new TextBlock { Name = "setups-question-text", TextWrapping = TextWrapping.Wrap };

        /// <summary>The answer buttons of the question bar.</summary>
        private readonly Button[] _answers = new Button[3];

        /// <summary>The status line.</summary>
        private readonly TextBlock _status = new TextBlock { Name = "setups-status", TextWrapping = TextWrapping.Wrap };

        /// <summary>What the selected setup holds.</summary>
        private readonly TextBlock _summary = new TextBlock { Name = "setups-summary", TextWrapping = TextWrapping.Wrap, FontFamily = UiParts.MonoFont };

        /// <summary>The setups shown, in the list's order.</summary>
        private List<MachineSetupInfo> _shown = new List<MachineSetupInfo>();

        /// <summary>What each answer of the open question does.</summary>
        private AnswerHandler?[] _onAnswer = new AnswerHandler?[3];

        // ── Delegates ──

        /// <summary>
        /// Has the running machine write its battery-backed memory (BIOS settings) to its file now.
        /// </summary>
        public delegate void FlushHandler();

        /// <summary>
        /// Fills the settings window with a saved setup, without applying it.
        /// </summary>
        /// <param name="name">The setup's name.</param>
        public delegate void SetupPickedHandler(string name);

        /// <summary>
        /// What one answer to a question does.
        /// </summary>
        private delegate void AnswerHandler();

        // ── Constructors ──

        /// <summary>
        /// Gets or sets what runs before a setup is saved: it puts what the machine runs with into the
        /// running settings.
        /// </summary>
        public FlushHandler? BeforeSave { get; set; }

        /// <summary>
        /// Builds the page.
        /// </summary>
        /// <param name="store">The settings of every model, with their setups.</param>
        /// <param name="machine">The running machine's model.</param>
        /// <param name="displayName">The machine's name, for the heading.</param>
        /// <param name="flush">Has the running machine write its battery-backed memory now.</param>
        /// <param name="picked">Fills the settings window with a setup (Load).</param>
        public MachineSetupsPanel(MachineConfigStore store, MachineConfigKey machine, string displayName, FlushHandler flush, SetupPickedHandler picked)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _machine = machine;
            _flush = flush ?? throw new ArgumentNullException(nameof(flush));
            _picked = picked ?? throw new ArgumentNullException(nameof(picked));
            Spacing = 10;

            Children.Add(new TextBlock
            {
                Text = "Setups for: " + displayName + " (" + machine.MachineId + ")",
                FontWeight = FontWeight.SemiBold,
                Foreground = Themes.ThemeBrushes.PrimaryText,
            });
            Children.Add(new TextBlock
            {
                Text = "A setup is a saved version of this machine: its options, cards, ports, printers, controllers, "
                     + "disk images and its own BIOS settings and network address. Changes are kept while the program "
                     + "runs and go into a setup only with Save over or Save as; BIOS settings are saved by themselves. Disk images stay where they are; a setup only names them.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = Themes.ThemeBrushes.SecondaryText,
            });

            Button load = MakeButton("setups-load", "Load", OnLoadClicked);
            Button saveOver = MakeButton("setups-save-over", "Save over", OnSaveOverClicked);
            Button saveAs = MakeButton("setups-save-as", "Save as", OnSaveAsClicked);
            Button rename = MakeButton("setups-rename", "Rename", OnRenameClicked);
            Button delete = MakeButton("setups-delete", "Delete", OnDeleteClicked);
            StackPanel buttons = new StackPanel { Orientation = Orientation.Vertical, Spacing = 6, Margin = new Thickness(10, 0, 0, 0) };
            buttons.Children.Add(load);
            buttons.Children.Add(saveOver);
            buttons.Children.Add(saveAs);
            buttons.Children.Add(rename);
            buttons.Children.Add(delete);

            Grid row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            Grid.SetColumn(_list, 0);
            Grid.SetColumn(buttons, 1);
            row.Children.Add(_list);
            row.Children.Add(buttons);
            Children.Add(row);

            StackPanel nameRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            nameRow.Children.Add(new TextBlock { Text = "Name for Save as / Rename:", VerticalAlignment = VerticalAlignment.Center, Foreground = Themes.ThemeBrushes.PrimaryText });
            nameRow.Children.Add(_name);
            Children.Add(nameRow);

            StackPanel answers = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            for (int i = 0; i < _answers.Length; i++)
            {
                int index = i;
                _answers[i] = new Button { Name = "setups-answer-" + i };
                _answers[i].Click += (_, _) => OnAnswer(index);
                answers.Children.Add(_answers[i]);
            }
            StackPanel questionBody = new StackPanel { Spacing = 8 };
            questionBody.Children.Add(_questionText);
            questionBody.Children.Add(answers);
            _question = new Border
            {
                Name = "setups-question",
                IsVisible = false,
                Background = Themes.ThemeBrushes.SectionBackground,
                BorderBrush = Themes.ThemeBrushes.Warning,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10),
                Child = questionBody,
            };
            _questionText.Foreground = Themes.ThemeBrushes.PrimaryText;
            Children.Add(_question);

            _status.Foreground = Themes.ThemeBrushes.SecondaryText;
            Children.Add(_status);

            Children.Add(new Border
            {
                Background = Themes.ThemeBrushes.SectionBackground,
                BorderBrush = Themes.ThemeBrushes.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10),
                Child = _summary,
            });
            _summary.Foreground = Themes.ThemeBrushes.PrimaryText;

            _list.SelectionChanged += (_, _) => ShowSummary();
            Refresh();
        }

        // ── Properties ──

        /// <summary>
        /// Gets the lines the list shows, in order (name, then "(in use)" and "image missing" when so).
        /// </summary>
        public IReadOnlyList<string> Lines
        {
            get
            {
                List<string> lines = new List<string>(_shown.Count);
                for (int i = 0; i < _shown.Count; i++)
                {
                    lines.Add(LineOf(_shown[i]));
                }
                return lines;
            }
        }

        // ── Public methods ──

        /// <summary>
        /// Reads the setups again and selects the one in use (or the one named).
        /// </summary>
        /// <param name="select">The setup to select, or null for the one in use.</param>
        public void Refresh(string? select = null)
        {
            _shown = _store.Setups.List(_machine);
            List<string> lines = new List<string>(_shown.Count);
            int selected = -1;
            for (int i = 0; i < _shown.Count; i++)
            {
                lines.Add(LineOf(_shown[i]));
                bool wanted = select != null
                    ? string.Equals(_shown[i].Name, select, StringComparison.OrdinalIgnoreCase)
                    : _shown[i].IsCurrent;
                if (wanted)
                {
                    selected = i;
                }
            }
            _list.ItemsSource = lines;
            _list.SelectedIndex = selected;
            ShowSummary();
        }

        /// <summary>
        /// Selects a setup by name.
        /// </summary>
        /// <param name="name">The setup's name.</param>
        /// <returns>True when there is such a setup.</returns>
        public bool Select(string name)
        {
            for (int i = 0; i < _shown.Count; i++)
            {
                if (string.Equals(_shown[i].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    _list.SelectedIndex = i;
                    return true;
                }
            }
            return false;
        }

        // ── Private methods ──

        /// <summary>
        /// The line a setup has in the list.
        /// </summary>
        private static string LineOf(MachineSetupInfo setup)
        {
            string line = setup.Name;
            if (setup.IsCurrent) line += "   (in use)";
            if (setup.MissingImages.Count > 0) line += "   image missing";
            return line;
        }

        /// <summary>
        /// A button that does something when pressed.
        /// </summary>
        private static Button MakeButton(string name, string text, AnswerHandler onClick)
        {
            Button b = new Button { Name = name, Content = text, HorizontalAlignment = HorizontalAlignment.Stretch };
            b.Click += (_, _) => onClick();
            return b;
        }

        /// <summary>
        /// The selected setup, or null (says so in the status line).
        /// </summary>
        private MachineSetupInfo? Selected()
        {
            int i = _list.SelectedIndex;
            if (i < 0 || i >= _shown.Count)
            {
                Say("Pick a setup in the list first.", true);
                return null;
            }
            return _shown[i];
        }

        /// <summary>
        /// Load: asks to save unsaved changes first, then fills the settings window with the
        /// setup. Nothing is applied and nothing restarts.
        /// </summary>
        private void OnLoadClicked()
        {
            MachineSetupInfo? setup = Selected();
            if (setup == null) return;
            string name = setup.Name;
            _flush();
            if (_store.HasUnsavedChanges(_machine))
            {
                string current = _store.CurrentSetupName(_machine);
                Ask("The setup '" + current + "' has changes that are not saved.",
                    new[] { "Save them, then load", "Throw them away, then load", "Cancel" },
                    new AnswerHandler?[]
                    {
                        () =>
                        {
                            if (_store.SaveSetup(_machine, out string? problem))
                            {
                                Refresh(name);
                                ShowInWindow(name);
                            }
                            else
                            {
                                Say(problem ?? "The setup could not be saved.", true);
                            }
                        },
                        () => { _store.ThrowAwayChanges(_machine); ShowInWindow(name); },
                        null,
                    });
                return;
            }
            ShowInWindow(name);
        }

        /// <summary>
        /// Fills the settings window with a setup.
        /// </summary>
        private void ShowInWindow(string name)
        {
            _picked(name);
            Say("'" + name + "' is shown on the other pages. Save + reboot starts the machine with it; Cancel keeps the setup in use.", false);
        }

        /// <summary>
        /// Save over: saves the running settings and BIOS settings into the selected setup (asks
        /// first when it is not the setup in use).
        /// </summary>
        private void OnSaveOverClicked()
        {
            MachineSetupInfo? setup = Selected();
            if (setup == null) return;
            string name = setup.Name;
            if (setup.IsCurrent)
            {
                SaveOver(name);
                return;
            }
            Ask("Save the running settings over the setup '" + name + "'? What it holds now is replaced, and it becomes the setup in use.",
                new[] { "Yes", "Cancel" },
                new AnswerHandler?[] { () => SaveOver(name), null });
        }

        /// <summary>
        /// Saves the running settings over a setup.
        /// </summary>
        private void SaveOver(string name)
        {
            _flush();
            BeforeSave?.Invoke();
            if (_store.SaveSetupOver(_machine, name, out string? problem))
            {
                Refresh(name);
                Say("Saved the running settings into '" + name + "'.", false);
            }
            else
            {
                Say(problem ?? "The setup could not be saved.", true);
            }
        }

        /// <summary>
        /// Save as: saves the running settings and BIOS settings as a new setup named in the box.
        /// </summary>
        private void OnSaveAsClicked()
        {
            string name = (_name.Text ?? string.Empty).Trim();
            _flush();
            BeforeSave?.Invoke();
            if (_store.SaveSetupAs(_machine, name, out string? problem))
            {
                _name.Text = string.Empty;
                Refresh(name);
                Say("Saved the running settings as the new setup '" + name + "', now in use.", false);
            }
            else
            {
                Say(problem ?? "The setup could not be saved.", true);
            }
        }

        /// <summary>
        /// Rename: gives the selected setup the name in the box.
        /// </summary>
        private void OnRenameClicked()
        {
            MachineSetupInfo? setup = Selected();
            if (setup == null) return;
            string name = (_name.Text ?? string.Empty).Trim();
            if (_store.Setups.Rename(_machine, setup.Name, name, out string? problem))
            {
                _name.Text = string.Empty;
                Refresh(name);
                Say("Renamed '" + setup.Name + "' to '" + name + "'.", false);
            }
            else
            {
                Say(problem ?? "The setup could not be renamed.", true);
            }
        }

        /// <summary>
        /// Delete: asks, then removes the selected setup (never the one in use, never an image).
        /// </summary>
        private void OnDeleteClicked()
        {
            MachineSetupInfo? setup = Selected();
            if (setup == null) return;
            string name = setup.Name;
            if (setup.IsCurrent)
            {
                Say("'" + name + "' is the setup in use; load another setup before deleting it.", true);
                return;
            }
            Ask("Delete setup '" + name + "'? This cannot be undone. Disk images are not touched.",
                new[] { "Delete", "Cancel" },
                new AnswerHandler?[]
                {
                    () =>
                    {
                        if (_store.Setups.Delete(_machine, name, out string? problem))
                        {
                            Refresh();
                            Say("Deleted '" + name + "'.", false);
                        }
                        else
                        {
                            Say(problem ?? "The setup could not be deleted.", true);
                        }
                    },
                    null,
                });
        }

        /// <summary>
        /// Shows a question with its answers; the last answer must change nothing.
        /// </summary>
        private void Ask(string question, string[] answers, AnswerHandler?[] actions)
        {
            _questionText.Text = question;
            for (int i = 0; i < _answers.Length; i++)
            {
                bool used = i < answers.Length;
                _answers[i].IsVisible = used;
                _answers[i].Content = used ? answers[i] : string.Empty;
            }
            _onAnswer = actions;
            _question.IsVisible = true;
        }

        /// <summary>
        /// Acts on an answer and closes the question.
        /// </summary>
        private void OnAnswer(int index)
        {
            AnswerHandler? action = index < _onAnswer.Length ? _onAnswer[index] : null;
            _question.IsVisible = false;
            _onAnswer = new AnswerHandler?[3];
            action?.Invoke();
        }

        /// <summary>
        /// Writes the status line.
        /// </summary>
        private void Say(string text, bool problem)
        {
            _status.Text = text;
            _status.Foreground = problem ? Themes.ThemeBrushes.Error : Themes.ThemeBrushes.SecondaryText;
        }

        /// <summary>
        /// Shows what the selected setup holds, read from its file (the machine need not run).
        /// </summary>
        private void ShowSummary()
        {
            int i = _list.SelectedIndex;
            if (i < 0 || i >= _shown.Count)
            {
                _summary.Text = "No setup selected.";
                return;
            }
            MachineSetupInfo setup = _shown[i];
            MachineConfig? config = _store.Setups.ReadSetup(_machine, setup.Name);
            StringBuilder sb = new StringBuilder();
            sb.Append("Selected: ").Append(setup.Name).Append(setup.IsCurrent ? "  (in use)" : string.Empty).Append('\n');
            if (config == null)
            {
                sb.Append("Its settings file cannot be read.");
                _summary.Text = sb.ToString();
                return;
            }
            if (!string.IsNullOrEmpty(config.Description)) sb.Append(config.Description).Append('\n');
            sb.Append("BIOS / ROM: ");
            if (config.Roms == null || config.Roms.Count == 0)
            {
                sb.Append("the machine's normal choice");
            }
            else
            {
                AppendPairs(sb, config.Roms);
            }
            sb.Append('\n');
            if (config.Options != null && config.Options.Count > 0)
            {
                sb.Append("Options: ");
                AppendPairs(sb, config.Options);
                sb.Append('\n');
            }
            if (config.IsaSlots != null && config.IsaSlots.Count > 0)
            {
                sb.Append("Cards: ");
                for (int k = 0; k < config.IsaSlots.Count; k++)
                {
                    if (k > 0) sb.Append("  ");
                    sb.Append(config.IsaSlots[k].Slot).Append(' ').Append(config.IsaSlots[k].Card);
                }
                sb.Append('\n');
            }
            MountedImage[]? disks = config.Storage?.Disks;
            if (disks == null || disks.Length == 0)
            {
                sb.Append("Disks: none\n");
            }
            else
            {
                for (int k = 0; k < disks.Length; k++)
                {
                    bool there = File.Exists(disks[k].Path) || Directory.Exists(disks[k].Path);
                    sb.Append("Disk ").Append(disks[k].SlotId).Append(' ').Append(disks[k].Unit).Append(": ")
                      .Append(Path.GetFileName(disks[k].Path))
                      .Append(there ? string.Empty : "   NOT FOUND in " + Path.GetDirectoryName(disks[k].Path) + "; the drive is empty")
                      .Append('\n');
                }
            }
            if (!string.IsNullOrEmpty(config.Cartridge))
            {
                sb.Append("Cartridge: ").Append(Path.GetFileName(config.Cartridge)).Append('\n');
            }
            string nvram = Path.Combine(_store.Setups.ModelFolder(_machine), setup.FolderName, MachineSetupStore.NvramFolderName);
            List<string> files = MachineSetupStore.NvramFilesIn(nvram);
            sb.Append("Saved BIOS settings and addresses: ");
            if (files.Count == 0)
            {
                sb.Append("none yet");
            }
            for (int k = 0; k < files.Count; k++)
            {
                if (k > 0) sb.Append(", ");
                sb.Append(Path.GetFileName(files[k]));
            }
            _summary.Text = sb.ToString();
        }

        /// <summary>
        /// Appends <c>key=value</c> pairs separated by two spaces.
        /// </summary>
        private static void AppendPairs(StringBuilder sb, Dictionary<string, string> pairs)
        {
            bool first = true;
            Dictionary<string, string>.Enumerator e = pairs.GetEnumerator();
            while (e.MoveNext())
            {
                if (!first) sb.Append("  ");
                first = false;
                sb.Append(e.Current.Key).Append('=').Append(e.Current.Value.Replace('\n', ','));
            }
        }
    }
}
