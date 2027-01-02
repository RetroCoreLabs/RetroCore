//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Text;
using RetroCore.Machines.Base;
using RetroCore.Desktop.Controls;
using RetroCore.Media.Catalogue;

namespace RetroCore.Desktop
{
    /// <summary>
    /// Per-machine ROM manager: scans the machine's <c>ROMs</c> folder, shows every file with
    /// metadata (size, MD5, which slots it is valid for), and lets the user pick which file fills
    /// each declared ROM slot via a checkable, reorderable candidate list. The top enabled candidate
    /// in a slot becomes that slot's override; none enabled = Auto.
    /// </summary>
    /// <remarks>
    /// The slot list comes from <see cref="MachineRomAttribute"/> on the machine type; live status
    /// comes from <see cref="RomManager.Resolve(Type, IReadOnlyDictionary{string,string}, string)"/>.
    /// Saving writes <c>roms.override.json</c> ({ slot → absolute path of the top enabled candidate })
    /// in the machine home — read natively by <see cref="RomManager"/> on the next construction. A
    /// slot with nothing enabled writes no key (stays Auto); an all-Auto result deletes the file.
    /// </remarks>
    public sealed class RomConfigWindow : Window
    {
        /// <summary>
        /// Raised after the override file is saved, so the host can re-construct the machine.
        /// </summary>
        public delegate void RomsSavedHandler();

        private static IBrush DimBrush => Themes.ThemeBrushes.SecondaryText;
        private static IBrush AccentBrush => Themes.ThemeBrushes.Accent;
        private static IBrush OkBrush => Themes.ThemeBrushes.Success;
        private static IBrush BadBrush => Themes.ThemeBrushes.Error;

        /// <summary>The running machine (for its reported ROM status).</summary>
        private readonly MachineBase _machine;

        /// <summary>The machine type whose slots are configured.</summary>
        private readonly Type _machineType;

        /// <summary>Callback invoked after a successful save.</summary>
        private readonly RomsSavedHandler? _onSaved;

        /// <summary>Fetches a free ROM for a slot that one is known for.</summary>
        private readonly FreeRomDownloader _freeRoms;

        /// <summary>The machine's ROMs folder.</summary>
        private readonly string _romsRoot;

        /// <summary>The machine home (where <c>roms.override.json</c> lives).</summary>
        private readonly string _machineHome;

        /// <summary>The declared slots.</summary>
        private readonly List<MachineRomAttribute> _slots = new List<MachineRomAttribute>();

        /// <summary>Per-slot interactive panels.</summary>
        private readonly List<SlotPanel> _panels = new List<SlotPanel>();

        /// <summary>The root layout (rebuilt on rescan).</summary>
        private readonly StackPanel _body = new StackPanel { Spacing = 12 };

        /// <summary>Status line.</summary>
        private readonly TextBlock _status;

        /// <summary>
        /// Builds the ROM manager window for a machine.
        /// </summary>
        /// <param name="machine">
        /// The running machine (its type declares the ROM slots; its <c>RomReport</c> is shown for
        /// machines that don't yet declare <c>[MachineRom]</c> slots).
        /// </param>
        /// <param name="onSaved">
        /// Optional callback invoked after the override file is written.
        /// </param>
        /// <param name="freeRoms">
        /// What fetches free ROMs.
        /// </param>
        public RomConfigWindow(MachineBase machine, RomsSavedHandler? onSaved, FreeRomDownloader freeRoms)
        {
            _freeRoms = freeRoms;
            _machine = machine;
            _machineType = machine.GetType();
            _onSaved = onSaved;
            _romsRoot = RetroCorePaths.GetMachineRomsRoot(_machineType);
            _machineHome = RetroCorePaths.GetMachineHome(_machineType);

            object[] slotAttrs = _machineType.GetCustomAttributes(typeof(MachineRomAttribute), inherit: true);
            for (int i = 0; i < slotAttrs.Length; i++)
            {
                if (slotAttrs[i] is MachineRomAttribute slot)
                {
                    _slots.Add(slot);
                }
            }

            Title = "ROM Manager";
            Width = 680;
            Height = 600;
            CanResize = true;

            _status = new TextBlock { Foreground = DimBrush, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

            Button rescan = new Button { Content = "Rescan" };
            rescan.Click += (_, _) => Rebuild();

            Button openFolder = new Button { Content = "Open ROMs folder" };
            openFolder.Click += OnOpenFolderClicked;

            Button save = new Button { Content = "Save + apply" };
            save.Click += OnSaveClicked;

            StackPanel header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            header.Children.Add(new TextBlock { Text = "ROMs: " + _romsRoot, Foreground = DimBrush, FontFamily = UiParts.MonoFont, VerticalAlignment = VerticalAlignment.Center });

            StackPanel footer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            footer.Children.Add(save);
            footer.Children.Add(rescan);
            footer.Children.Add(openFolder);
            footer.Children.Add(_status);

            StackPanel root = new StackPanel { Margin = new Thickness(12), Spacing = 10 };
            root.Children.Add(header);
            root.Children.Add(new ScrollViewer { Content = _body, Height = 470, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            root.Children.Add(footer);
            Content = root;

            Rebuild();
        }

        /// <summary>
        /// (Re)scans the folder and rebuilds the library + slot sections.
        /// </summary>
        private void Rebuild()
        {
            _body.Children.Clear();
            _panels.Clear();

            List<RomFile> files = ScanFolder();
            Dictionary<string, string> overrides = LoadOverrides();
            IReadOnlyList<RomSlotResult> results = RomManager.Resolve(_machineType);

            _body.Children.Add(BuildLibrarySection(files));

            if (_slots.Count == 0)
            {
                // No declarative [MachineRom] slots. Show the machine's own reported ROM status
                // (from SetRomReport) read-only when it has one, so the user still sees what it needs.
                IReadOnlyList<RomSlotResult> report = _machine.RomReport;
                if (report.Count > 0)
                {
                    _body.Children.Add(BuildReportSection(report));
                }
                else
                {
                    _body.Children.Add(new TextBlock
                    {
                        Text = "This machine doesn't expose configurable ROM slots yet.",
                        TextWrapping = TextWrapping.Wrap,
                    });
                }

                return;
            }

            for (int i = 0; i < _slots.Count; i++)
            {
                MachineRomAttribute slot = _slots[i];
                SlotPanel panel = BuildSlotPanel(slot, files, overrides, FindResult(results, slot.Slot));
                _panels.Add(panel);
                // BuildSlotPanel always assigns Card before returning, so it is non-null here.
                _body.Children.Add(panel.Card!);
            }
        }

        /// <summary>
        /// Builds the read-only ROM library list (every file + metadata + matching slots).
        /// </summary>
        /// <param name="files">
        /// The scanned files.
        /// </param>
        /// <returns>
        /// The library card.
        /// </returns>
        private Control BuildLibrarySection(List<RomFile> files)
        {
            StackPanel panel = new StackPanel { Spacing = 3 };
            panel.Children.Add(new TextBlock { Text = "ROM library — " + files.Count + " file(s)", Foreground = AccentBrush, FontWeight = FontWeight.Bold });

            if (files.Count == 0)
            {
                panel.Children.Add(new TextBlock { Text = "No files found. Drop ROM dumps into the folder above and Rescan.", Foreground = DimBrush });
            }

            for (int i = 0; i < files.Count; i++)
            {
                RomFile f = files[i];
                string matches = MatchingSlotSummary(f);

                StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                row.Children.Add(new TextBlock { Text = f.Name, Width = 180, FontFamily = UiParts.MonoFont });
                row.Children.Add(new TextBlock { Text = ByteSizeFormatter.Format(f.Size), Foreground = DimBrush, Width = 80, FontFamily = UiParts.MonoFont, TextAlignment = TextAlignment.Right });
                row.Children.Add(new TextBlock { Text = f.Md5.Length >= 8 ? f.Md5.Substring(0, 8) : f.Md5, Foreground = DimBrush, Width = 80, FontFamily = UiParts.MonoFont });
                row.Children.Add(new TextBlock { Text = matches, Foreground = matches.Length > 0 ? OkBrush : DimBrush, TextWrapping = TextWrapping.Wrap });
                panel.Children.Add(row);
            }

            Border libCard = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(10), Child = panel };
            // Themed card fill so the section follows the app theme variant (Dark/Light/Amber).
            libCard.Bind(Avalonia.Controls.Border.BackgroundProperty, libCard.GetResourceObservable("CardBackgroundFillColorDefaultBrush"));
            return libCard;
        }

        /// <summary>
        /// Builds a read-only ROM-status section from a machine's reported slots (no <c>[MachineRom]</c>).
        /// </summary>
        /// <param name="report">
        /// The machine's reported ROM slot results.
        /// </param>
        /// <returns>
        /// The status card.
        /// </returns>
        private Control BuildReportSection(IReadOnlyList<RomSlotResult> report)
        {
            StackPanel panel = new StackPanel { Spacing = 4 };
            panel.Children.Add(new TextBlock { Text = "Reported ROM status (this machine loads ROMs internally)", Foreground = AccentBrush, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap });

            for (int i = 0; i < report.Count; i++)
            {
                RomSlotResult r = report[i];
                bool critical = r.IsCritical;

                StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                row.Children.Add(new TextBlock { Text = r.Slot, Foreground = AccentBrush, Width = 90, FontFamily = UiParts.MonoFont });
                row.Children.Add(new TextBlock { Text = r.State.ToString(), Foreground = critical ? BadBrush : (r.IsSatisfied ? OkBrush : DimBrush), Width = 110 });
                row.Children.Add(new TextBlock { Text = r.Description + (string.IsNullOrEmpty(r.Message) ? string.Empty : " — " + r.Message), Foreground = critical ? BadBrush : DimBrush, TextWrapping = TextWrapping.Wrap });
                panel.Children.Add(row);
            }

            Border reportCard = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(10), Child = panel };
            // Themed card fill so the section follows the app theme variant (Dark/Light/Amber).
            reportCard.Bind(Avalonia.Controls.Border.BackgroundProperty, reportCard.GetResourceObservable("CardBackgroundFillColorDefaultBrush"));
            return reportCard;
        }

        /// <summary>
        /// Opens the machine's ROMs folder in the OS file manager (creating it if needed).
        /// </summary>
        /// <param name="sender">
        /// The Open-folder button.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private async void OnOpenFolderClicked(object? sender, RoutedEventArgs e)
        {
            try
            {
                Directory.CreateDirectory(_romsRoot);
                await Launcher.LaunchUriAsync(new Uri(_romsRoot));
            }
            catch (Exception ex)
            {
                _status.Text = "Could not open folder: " + ex.Message;
                _status.Foreground = BadBrush;
            }
        }

        /// <summary>
        /// Builds one slot's interactive panel (candidate checklist + reorder).
        /// </summary>
        /// <param name="slot">
        /// The slot.
        /// </param>
        /// <param name="files">
        /// The scanned files.
        /// </param>
        /// <param name="overrides">
        /// The current override map.
        /// </param>
        /// <param name="result">
        /// The slot's current resolution result, or <c>null</c>.
        /// </param>
        /// <returns>
        /// The slot panel.
        /// </returns>
        private SlotPanel BuildSlotPanel(MachineRomAttribute slot, List<RomFile> files, Dictionary<string, string> overrides, RomSlotResult? result)
        {
            SlotPanel sp = new SlotPanel { Slot = slot };

            // Candidate set: every scanned file valid for this slot (by name / size / MD5).
            for (int i = 0; i < files.Count; i++)
            {
                if (IsCandidate(slot, files[i]))
                {
                    sp.Candidates.Add(new Candidate
                    {
                        File = files[i],
                        ValidSize = SizeOk(slot, files[i].Size),
                        ValidMd5 = Md5Ok(slot, files[i].Md5),
                    });
                }
            }

            // Order candidates by the slot's declared Files[] priority (then leftovers).
            sp.Candidates.Sort((a, b) => DeclaredOrder(slot, a.File.Name).CompareTo(DeclaredOrder(slot, b.File.Name)));

            // Seed from the current override: check it + float it to the top.
            if (overrides.TryGetValue(slot.Slot, out string? ovr) && !string.IsNullOrWhiteSpace(ovr))
            {
                int idx = IndexOfPath(sp.Candidates, ovr!);
                if (idx < 0)
                {
                    // Override points outside the folder (or to a non-candidate) — add it explicitly.
                    RomFile f = ReadRomFile(ovr!);
                    sp.Candidates.Insert(0, new Candidate { File = f, ValidSize = SizeOk(slot, f.Size), ValidMd5 = Md5Ok(slot, f.Md5), Checked = true });
                }
                else
                {
                    Candidate c = sp.Candidates[idx];
                    c.Checked = true;
                    sp.Candidates.RemoveAt(idx);
                    sp.Candidates.Insert(0, c);
                }
            }

            // ── Card chrome ──
            StackPanel card = new StackPanel { Spacing = 5 };

            StackPanel head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            head.Children.Add(new TextBlock { Text = slot.Slot, Foreground = AccentBrush, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center });
            head.Children.Add(new TextBlock { Text = slot.Required ? "(required)" : "(optional)", Foreground = DimBrush, VerticalAlignment = VerticalAlignment.Center });
            bool critical = result != null && result.IsCritical;
            head.Children.Add(new TextBlock
            {
                Text = result != null ? result.State.ToString() : "Missing",
                Foreground = critical ? BadBrush : (result != null && result.IsSatisfied ? OkBrush : DimBrush),
                VerticalAlignment = VerticalAlignment.Center,
            });
            card.Children.Add(head);

            if (!string.IsNullOrEmpty(slot.Description))
            {
                card.Children.Add(new TextBlock { Text = slot.Description, TextWrapping = TextWrapping.Wrap, FontSize = 11 });
            }

            sp.ActiveLabel = new TextBlock { Foreground = DimBrush, FontFamily = UiParts.MonoFont, FontSize = 11 };
            card.Children.Add(sp.ActiveLabel);

            sp.RowsHost = new StackPanel { Spacing = 2 };
            card.Children.Add(sp.RowsHost);

            Button browse = new Button { Content = "Browse…", Tag = sp, HorizontalAlignment = HorizontalAlignment.Left };
            browse.Click += OnBrowseClicked;
            card.Children.Add(browse);

            // Offered only where a free file is known and is not in the folder yet.
            MachineFreeRomAttribute? free = MachineFreeRomAttribute.Find(_machineType, slot.Slot);
            if (free != null && !HasFile(files, free.FileName))
            {
                card.Children.Add(new FreeRomOffer(_machineType, FreeRoms.ForSlot(_machineType, slot.Slot), _freeRoms, OnFreeRomFetched));
            }

            sp.Card = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(10), Child = card };
            // Themed card fill so the slot card follows the app theme variant (Dark/Light/Amber).
            sp.Card.Bind(Avalonia.Controls.Border.BackgroundProperty, sp.Card.GetResourceObservable("CardBackgroundFillColorDefaultBrush"));

            RenderSlotRows(sp);
            return sp;
        }

        /// <summary>
        /// Re-renders a slot's candidate rows + active-file label from its current list/checks.
        /// </summary>
        /// <param name="sp">
        /// The slot panel.
        /// </param>
        private void RenderSlotRows(SlotPanel sp)
        {
            sp.RowsHost!.Children.Clear();

            if (sp.Candidates.Count == 0)
            {
                sp.RowsHost.Children.Add(new TextBlock { Text = "No matching ROM file in the folder. Expected one of:", Foreground = DimBrush, FontSize = 11 });

                // Show the slot's accepted filenames + sizes so the user knows what to obtain.
                string expectedNames = sp.Slot!.Files != null && sp.Slot.Files.Length > 0 ? string.Join(", ", sp.Slot.Files) : "(any file — match by size/MD5)";
                sp.RowsHost.Children.Add(new TextBlock { Text = "  " + expectedNames, FontFamily = UiParts.MonoFont, FontSize = 11, TextWrapping = TextWrapping.Wrap });

                if (sp.Slot.Sizes != null && sp.Slot.Sizes.Length > 0)
                {
                    string[] sizes = new string[sp.Slot.Sizes.Length];
                    for (int s = 0; s < sp.Slot.Sizes.Length; s++)
                    {
                        sizes[s] = ByteSizeFormatter.Format(sp.Slot.Sizes[s]);
                    }

                    sp.RowsHost.Children.Add(new TextBlock { Text = "  size: " + string.Join(" / ", sizes), Foreground = DimBrush, FontSize = 11 });
                }
            }

            for (int i = 0; i < sp.Candidates.Count; i++)
            {
                Candidate c = sp.Candidates[i];

                CheckBox check = new CheckBox { IsChecked = c.Checked, Tag = new RowRef { Panel = sp, Cand = c }, VerticalAlignment = VerticalAlignment.Center };
                check.IsCheckedChanged += OnCandidateCheckChanged;

                string note = c.ValidMd5 ? "md5 ok" : (c.ValidSize ? "size ok" : "unverified");
                IBrush noteBrush = c.ValidMd5 ? OkBrush : (c.ValidSize ? DimBrush : BadBrush);

                Button up = new Button { Content = "▲", Tag = new RowRef { Panel = sp, Cand = c }, Padding = new Thickness(6, 0, 6, 0), IsEnabled = i > 0 };
                up.Click += OnMoveUpClicked;
                Button down = new Button { Content = "▼", Tag = new RowRef { Panel = sp, Cand = c }, Padding = new Thickness(6, 0, 6, 0), IsEnabled = i < sp.Candidates.Count - 1 };
                down.Click += OnMoveDownClicked;

                StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                row.Children.Add(check);
                row.Children.Add(new TextBlock { Text = c.File.Name, Width = 180, FontFamily = UiParts.MonoFont, VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(new TextBlock { Text = ByteSizeFormatter.Format(c.File.Size), Foreground = DimBrush, Width = 70, FontFamily = UiParts.MonoFont, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(new TextBlock { Text = note, Foreground = noteBrush, Width = 80, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(up);
                row.Children.Add(down);
                sp.RowsHost.Children.Add(row);
            }

            Candidate? active = FirstChecked(sp);
            sp.ActiveLabel!.Text = active != null ? "Active: " + active.File.Name : "Active: Auto (first present file)";
        }

        /// <summary>
        /// Toggles a candidate's enabled state and refreshes the slot.
        /// </summary>
        /// <param name="sender">
        /// The checkbox.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnCandidateCheckChanged(object? sender, RoutedEventArgs e)
        {
            if (sender is CheckBox cb && cb.Tag is RowRef r)
            {
                r.Cand.Checked = cb.IsChecked ?? false;
                // Only the active-file label needs refreshing (avoid rebuilding while the user clicks).
                Candidate? active = FirstChecked(r.Panel);
                r.Panel.ActiveLabel!.Text = active != null ? "Active: " + active.File.Name : "Active: Auto (first present file)";
            }
        }

        /// <summary>
        /// Moves a candidate up one position.
        /// </summary>
        /// <param name="sender">
        /// The up button.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnMoveUpClicked(object? sender, RoutedEventArgs e)
        {
            if (sender is Button b && b.Tag is RowRef r)
            {
                Move(r.Panel, r.Cand, -1);
            }
        }

        /// <summary>
        /// Moves a candidate down one position.
        /// </summary>
        /// <param name="sender">
        /// The down button.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnMoveDownClicked(object? sender, RoutedEventArgs e)
        {
            if (sender is Button b && b.Tag is RowRef r)
            {
                Move(r.Panel, r.Cand, 1);
            }
        }

        /// <summary>
        /// Reorders a candidate within its slot by a delta, then re-renders.
        /// </summary>
        /// <param name="sp">
        /// The slot panel.
        /// </param>
        /// <param name="cand">
        /// The candidate to move.
        /// </param>
        /// <param name="delta">
        /// -1 to move up, +1 to move down.
        /// </param>
        private void Move(SlotPanel sp, Candidate cand, int delta)
        {
            int idx = sp.Candidates.IndexOf(cand);
            int target = idx + delta;
            if (idx < 0 || target < 0 || target >= sp.Candidates.Count)
            {
                return;
            }

            sp.Candidates.RemoveAt(idx);
            sp.Candidates.Insert(target, cand);
            RenderSlotRows(sp);
        }

        /// <summary>
        /// Adds an arbitrary file (from a picker) to a slot's candidate list, enabled + on top.
        /// </summary>
        /// <param name="sender">
        /// The Browse button (its <c>Tag</c> is the slot panel).
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private async void OnBrowseClicked(object? sender, RoutedEventArgs e)
        {
            if (sender is not Button b || b.Tag is not SlotPanel sp)
            {
                return;
            }

            IReadOnlyList<IStorageFile> picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose a ROM for slot '" + sp.Slot!.Slot + "'",
                AllowMultiple = false,
            });

            if (picked.Count == 0)
            {
                return;
            }

            string? path = picked[0].TryGetLocalPath();
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            RomFile f = ReadRomFile(path!);
            sp.Candidates.Insert(0, new Candidate { File = f, ValidSize = SizeOk(sp.Slot, f.Size), ValidMd5 = Md5Ok(sp.Slot, f.Md5), Checked = true });
            RenderSlotRows(sp);
        }

        /// <summary>
        /// Writes the override file from the top enabled candidate of each slot.
        /// </summary>
        /// <param name="sender">
        /// The Save button.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnSaveClicked(object? sender, RoutedEventArgs e)
        {
            Dictionary<string, string> overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _panels.Count; i++)
            {
                Candidate? active = FirstChecked(_panels[i]);
                if (active != null)
                {
                    overrides[_panels[i].Slot!.Slot] = active.File.Path;
                }
            }

            try
            {
                // Saved into this model's own section: several models can share one machine
                // home (the four PC/AT models do), and a plain line would apply to all of them.
                RomManager.SaveModelOverrides(_machineType, _machineHome, overrides);
            }
            catch (Exception ex)
            {
                _status.Text = "Save failed: " + ex.Message;
                _status.Foreground = BadBrush;
                return;
            }

            _status.Text = "Saved. Applying…";
            _status.Foreground = OkBrush;
            _onSaved?.Invoke();
        }

        /// <summary>
        /// Shows the fetched file in its slot and starts the machine with it.
        /// </summary>
        private void OnFreeRomFetched()
        {
            Rebuild();
            _onSaved?.Invoke();
        }

        // ── Scanning + metadata ──

        /// <summary>
        /// Says whether the scanned folder holds a file of a name.
        /// </summary>
        private static bool HasFile(List<RomFile> files, string name)
        {
            for (int i = 0; i < files.Count; i++)
            {
                if (string.Equals(files[i].Name, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>
        /// Scans the ROMs folder, reading size + MD5 for each file.
        /// </summary>
        /// <returns>
        /// The scanned files (empty when the folder is absent).
        /// </returns>
        private List<RomFile> ScanFolder()
        {
            List<RomFile> files = new List<RomFile>();
            try
            {
                if (Directory.Exists(_romsRoot))
                {
                    string[] paths = Directory.GetFiles(_romsRoot);
                    for (int i = 0; i < paths.Length; i++)
                    {
                        files.Add(ReadRomFile(paths[i]));
                    }
                }
            }
            catch (Exception)
            {
                // Best-effort scan.
            }

            return files;
        }

        /// <summary>
        /// Reads a file's metadata (size + MD5), tolerating read errors.
        /// </summary>
        /// <param name="path">
        /// The file path.
        /// </param>
        /// <returns>
        /// The file metadata.
        /// </returns>
        private static RomFile ReadRomFile(string path)
        {
            long size = 0;
            string md5 = string.Empty;
            try
            {
                byte[] data = File.ReadAllBytes(path);
                size = data.LongLength;
                md5 = RomManager.ComputeMd5(data);
            }
            catch (Exception)
            {
                // Leave size/md5 empty when unreadable.
            }

            return new RomFile { Path = path, Name = Path.GetFileName(path), Size = size, Md5 = md5 };
        }

        /// <summary>
        /// Summarises which declared slots a file is valid for (for the library view).
        /// </summary>
        /// <param name="f">
        /// The file.
        /// </param>
        /// <returns>
        /// A "→ slotA, slotB" string, or empty when it matches no slot.
        /// </returns>
        private string MatchingSlotSummary(RomFile f)
        {
            string list = string.Empty;
            for (int i = 0; i < _slots.Count; i++)
            {
                if (IsCandidate(_slots[i], f))
                {
                    list = list.Length == 0 ? _slots[i].Slot : list + ", " + _slots[i].Slot;
                }
            }

            return list.Length == 0 ? string.Empty : "→ " + list;
        }

        /// <summary>
        /// Whether a file is a candidate for a slot (name OR size OR MD5 match).
        /// </summary>
        /// <param name="slot">
        /// The slot.
        /// </param>
        /// <param name="f">
        /// The file.
        /// </param>
        /// <returns>
        /// <c>true</c> when the file could fill the slot.
        /// </returns>
        private static bool IsCandidate(MachineRomAttribute slot, RomFile f)
        {
            return NameOk(slot, f.Name) || SizeOk(slot, f.Size) || Md5Ok(slot, f.Md5);
        }

        /// <summary>Whether a file name is in the slot's declared Files[] (case-insensitive).</summary>
        private static bool NameOk(MachineRomAttribute slot, string name)
        {
            if (slot.Files == null)
            {
                return false;
            }

            for (int i = 0; i < slot.Files.Length; i++)
            {
                if (string.Equals(slot.Files[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Whether a size is in the slot's declared Sizes[] (true when none declared).</summary>
        private static bool SizeOk(MachineRomAttribute slot, long size)
        {
            if (slot.Sizes == null || slot.Sizes.Length == 0)
            {
                return false;
            }

            for (int i = 0; i < slot.Sizes.Length; i++)
            {
                if (slot.Sizes[i] == size)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Whether an MD5 is in the slot's declared Md5[] (case-insensitive).</summary>
        private static bool Md5Ok(MachineRomAttribute slot, string md5)
        {
            if (slot.Md5 == null || slot.Md5.Length == 0 || string.IsNullOrEmpty(md5))
            {
                return false;
            }

            for (int i = 0; i < slot.Md5.Length; i++)
            {
                if (string.Equals(slot.Md5[i], md5, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Priority of a file name in the slot's declared Files[] (lower = higher priority).</summary>
        private static int DeclaredOrder(MachineRomAttribute slot, string name)
        {
            if (slot.Files != null)
            {
                for (int i = 0; i < slot.Files.Length; i++)
                {
                    if (string.Equals(slot.Files[i], name, StringComparison.OrdinalIgnoreCase))
                    {
                        return i;
                    }
                }
            }

            return int.MaxValue;   // unlisted files sort after declared ones
        }

        /// <summary>The first enabled candidate in list order, or <c>null</c>.</summary>
        private static Candidate? FirstChecked(SlotPanel sp)
        {
            for (int i = 0; i < sp.Candidates.Count; i++)
            {
                if (sp.Candidates[i].Checked)
                {
                    return sp.Candidates[i];
                }
            }

            return null;
        }

        /// <summary>Index of a candidate whose file path matches, or -1.</summary>
        private static int IndexOfPath(List<Candidate> candidates, string path)
        {
            for (int i = 0; i < candidates.Count; i++)
            {
                if (string.Equals(candidates[i].File.Path, path, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>Finds the resolution result for a slot id (case-insensitive), or <c>null</c>.</summary>
        private static RomSlotResult? FindResult(IReadOnlyList<RomSlotResult> results, string slot)
        {
            for (int i = 0; i < results.Count; i++)
            {
                if (string.Equals(results[i].Slot, slot, StringComparison.OrdinalIgnoreCase))
                {
                    return results[i];
                }
            }

            return null;
        }

        /// <summary>
        /// Loads the overrides in <c>roms.override.json</c> that apply to this model (the
        /// shared lines plus the model's own section).
        /// </summary>
        /// <returns>
        /// Slot to path.
        /// </returns>
        private Dictionary<string, string> LoadOverrides()
        {
            return RomManager.LoadOverrides(_machineType, _machineHome);
        }

        // ── Nested state types ──

        /// <summary>A scanned ROM file + its metadata.</summary>
        private sealed class RomFile
        {
            /// <summary>Absolute path.</summary>
            public string Path = string.Empty;

            /// <summary>File name.</summary>
            public string Name = string.Empty;

            /// <summary>Size in bytes.</summary>
            public long Size;

            /// <summary>Lower-case hex MD5.</summary>
            public string Md5 = string.Empty;
        }

        /// <summary>A per-slot candidate file with its enabled flag + verification.</summary>
        private sealed class Candidate
        {
            /// <summary>The file.</summary>
            public RomFile File = new RomFile();

            /// <summary>Whether the user enabled this candidate.</summary>
            public bool Checked;

            /// <summary>Whether the size matches the slot's declared Sizes[].</summary>
            public bool ValidSize;

            /// <summary>Whether the MD5 matches the slot's declared Md5[].</summary>
            public bool ValidMd5;
        }

        /// <summary>Per-slot UI + candidate state.</summary>
        private sealed class SlotPanel
        {
            /// <summary>The declared slot.</summary>
            public MachineRomAttribute? Slot;

            /// <summary>The slot's card control.</summary>
            public Border? Card;

            /// <summary>The container the candidate rows render into.</summary>
            public StackPanel? RowsHost;

            /// <summary>The "Active: …" label.</summary>
            public TextBlock? ActiveLabel;

            /// <summary>The ordered candidate list.</summary>
            public readonly List<Candidate> Candidates = new List<Candidate>();
        }

        /// <summary>Tag payload linking a row control back to its slot + candidate.</summary>
        private sealed class RowRef
        {
            /// <summary>The owning slot panel.</summary>
            public SlotPanel Panel = new SlotPanel();

            /// <summary>The candidate the row represents.</summary>
            public Candidate Cand = new Candidate();
        }
    }
}
