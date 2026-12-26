//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

using RetroCore.Abstractions.Storage;
using RetroCore.Abstractions.Text;
using RetroCore.Common;
using RetroCore.Media.Catalogue;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// Lists the attached machine's storage slots and lets the user mount, change, or eject media.
    /// </summary>
    /// <remarks>
    /// <para>Driven entirely by the machine's <see cref="IStorageMountable"/> capability: one row per
    /// drive (slot plus unit), showing the mounted file and size, a read-only toggle, and the Mount,
    /// Folder and Eject buttons. Mounting opens a native file picker filtered to the slot's file
    /// extensions. A machine that does not implement <see cref="IStorageMountable"/> shows a note.</para>
    /// <para><b>Why every drive lives in ONE grid</b></para>
    /// <para>Each drive used to build its own little grid inside a stack panel. A grid only shares
    /// column widths with itself, so a row with a long image name pushed its buttons further right
    /// than the row above it and nothing lined up down the window. All rows now sit in a single
    /// table grid, so the drive, media, access and action columns are one width for the whole
    /// window whatever any single row contains.</para>
    /// <para>Colours come from <see cref="Themes.ThemeBrushes"/>, which resolves the RetroCore theme
    /// brushes on every use. The old code read Fluent's own <c>TextFillColorSecondaryBrush</c> once
    /// in the constructor and kept it in a field, so the window stayed that shade whichever theme
    /// the user picked.</para>
    /// </remarks>
    public sealed class StorageWindow : Window
    {
        /// <summary>Fixed column layout shared by the header row and every drive row.</summary>
        /// <remarks>
        /// Drive label, media (the only stretching column), read-only toggle, then one column per
        /// action button. The action columns stay in the grid even for a slot that has no folder
        /// mount, so a folder-capable slot and a plain one still line their Eject buttons up.
        /// </remarks>
        private const string TableColumns = "Auto,*,Auto,Auto,Auto,Auto";

        /// <summary>Column index of the drive label.</summary>
        private const int ColumnDrive = 0;

        /// <summary>Column index of the mounted media name and size.</summary>
        private const int ColumnMedia = 1;

        /// <summary>Column index of the read-only toggle.</summary>
        private const int ColumnAccess = 2;

        /// <summary>Column index of the Mount / Change button.</summary>
        private const int ColumnMount = 3;

        /// <summary>Column index of the Folder button (left empty for slots without folder mounting).</summary>
        private const int ColumnFolder = 4;

        /// <summary>Column index of the Eject button.</summary>
        private const int ColumnEject = 5;

        /// <summary>Every action button gets the same minimum width so the columns read as one block.</summary>
        private const double ActionButtonMinWidth = 92.0;

        /// <summary>
        /// Runs a machine mutation exclusively with the emulation tick so a mount or eject
        /// never races the running CPU slice. Supplied by the host (the engine's
        /// <c>Invoke</c>); when <c>null</c> the action runs inline on the caller thread.
        /// </summary>
        private readonly System.Action<System.Action>? _invoke;

        /// <summary>The mountable machine, or <c>null</c> when none or not mountable.</summary>
        private readonly IStorageMountable? _mountable;

        /// <summary>
        /// The machine's change-notification surface when it exposes one, so the
        /// window auto-refreshes on any slot or mount change (a dynamically attached
        /// IEC drive, a mount driven from the CLI), not just on the user's own click.
        /// </summary>
        private readonly IStorageChangeNotifier? _changeNotifier;

        /// <summary>
        /// The one table that holds the column header row and every drive row.
        /// </summary>
        /// <remarks>
        /// Rebuilt in full after every mount or eject. Rows are appended to
        /// <see cref="Grid.RowDefinitions"/> as they are built.
        /// </remarks>
        private readonly Grid _table;

        // A note under the table about the last mount: why the machine refused it (the 512K
        // refusing an 800K disk, for one), or, for a mount that worked, the machine's warning about
        // the media (IStorageMountable.MountNote: a PC/AT hard disk file smaller than its drive
        // type). Null when there is nothing to say. Without it the window just rebuilt its rows and
        // the user saw nothing happen.
        private string? _mountNote;

        /// <summary>
        /// The tape counters on show, refreshed by <see cref="_tapeTimer"/> while the tape runs.
        /// </summary>
        private readonly List<TapeCounter> _tapeCounters = new List<TapeCounter>();

        /// <summary>
        /// Refreshes the tape counters twice a second.
        /// </summary>
        private readonly DispatcherTimer _tapeTimer;

        /// <summary>
        /// One tape counter on show: the text it updates and the deck it reads.
        /// </summary>
        private sealed class TapeCounter
        {
            /// <summary>
            /// The counter text.
            /// </summary>
            public TextBlock Text = null!;

            /// <summary>
            /// The position bar; dragging it moves the tape.
            /// </summary>
            public Slider Bar = null!;

            /// <summary>
            /// The deck.
            /// </summary>
            public ITapeDeck Deck = null!;
        }

        /// <summary>
        /// True while the window itself moves a tape position bar, so the move is not sent back to the deck.
        /// </summary>
        private bool _updatingTapeBars;

        /// <summary>
        /// Raised after the user mounts or ejects media, so the host can persist the change.
        /// </summary>
        /// <param name="slotId">
        /// The storage slot id.
        /// </param>
        /// <param name="unit">
        /// The unit within the slot.
        /// </param>
        /// <param name="path">
        /// The mounted image or folder path, or <c>null</c> when ejected.
        /// </param>
        /// <param name="readOnly">
        /// Whether the image was mounted read-only.
        /// </param>
        /// <param name="deviceType">
        /// The device type the unit now holds, on a slot whose units take a device of a chosen type
        /// (a SCSI target); <c>null</c> on other slots and on eject.
        /// </param>
        /// <param name="driveModel">
        /// The drive model the unit is after the change, or <c>null</c> when its device type has no models.
        /// </param>
        public delegate void StorageMediaChanged(string slotId, int unit, string? path, bool readOnly, string? deviceType, string? driveModel);

        /// <summary>Invoked after each mount or eject so the host can persist the new state.</summary>
        public event StorageMediaChanged? MediaChanged;

        /// <summary>
        /// Builds the storage window for the given mountable machine.
        /// </summary>
        /// <param name="mountable">
        /// The attached machine's storage capability, or <c>null</c> when the machine has none.
        /// </param>
        /// <param name="invoke">
        /// Optional serializer that runs a machine mutation exclusively with the emulation
        /// tick (the engine's <c>Invoke</c>). Mounting and ejecting mutate live hardware (ATA
        /// channel, RTC/CMOS, block store); routing it through here avoids racing the CPU
        /// thread. When <c>null</c> the mount runs inline, which is fine for a paused or
        /// headless host.
        /// </param>
        public StorageWindow(IStorageMountable? mountable, System.Action<System.Action>? invoke = null)
        {
            _mountable = mountable;
            _changeNotifier = mountable as IStorageChangeNotifier;
            _invoke = invoke;

            Title = "Storage / Disks";

            // Opens wide enough for a long image name, a size, the read-only box and all three
            // buttons without a horizontal scrollbar. The old 640 by 440 clipped the buttons off
            // the right edge on any machine with more than a couple of drives.
            Width = 980;
            Height = 620;
            MinWidth = 780;
            MinHeight = 360;
            CanResize = true;

            // The window ground follows the RetroCore theme, not merely the Fluent light/dark
            // variant, so the Amber and custom themes paint this window like every other one.
            this.Bind(BackgroundProperty, this.GetResourceObservable("WindowBackgroundBrush"));

            _table = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions(TableColumns),
            };

            Content = BuildLayout();

            _tapeTimer = new DispatcherTimer { Interval = System.TimeSpan.FromMilliseconds(500) };
            _tapeTimer.Tick += (_, _) => RefreshTapeCounters();
            Closed += (_, _) => _tapeTimer.Stop();

            BuildRows();

            // Auto-refresh when the machine's storage surface changes underneath us. The
            // signal can arrive on the emulation thread, so marshal to the UI thread before
            // touching controls. Unsubscribe on close to avoid a leak that would keep this
            // window alive past its lifetime.
            if (_changeNotifier != null)
            {
                _changeNotifier.StorageChanged += OnMachineStorageChanged;
                Closed += (_, _) => _changeNotifier.StorageChanged -= OnMachineStorageChanged;
            }
        }

        /// <summary>How many columns <see cref="TableColumns"/> declares.</summary>
        private static int TableColumnCount => ColumnEject + 1;

        /// <summary>Body text colour, re-resolved on every use so it follows a theme change.</summary>
        private static IBrush PrimaryBrush => Themes.ThemeBrushes.PrimaryText;

        /// <summary>Supporting text colour for hints, units and empty drives.</summary>
        private static IBrush MutedBrush => Themes.ThemeBrushes.SecondaryText;

        /// <summary>Highlight colour used for the slot group headings.</summary>
        private static IBrush AccentBrush => Themes.ThemeBrushes.Accent;

        /// <summary>Hairline colour for the header rule and the table's header underline.</summary>
        private static IBrush LineBrush => Themes.ThemeBrushes.Border;

        /// <summary>Fill for every other drive row, so a wide row is easy to follow across.</summary>
        private static IBrush StripeBrush => Themes.ThemeBrushes.SectionBackground;

        /// <summary>
        /// Builds the window chrome: a title band on top, a hairline, then the scrolling table.
        /// </summary>
        /// <returns>
        /// The window's root control.
        /// </returns>
        private Control BuildLayout()
        {
            StackPanel titleBlock = new StackPanel { Spacing = 4 };
            titleBlock.Children.Add(new TextBlock
            {
                Text = "Storage / Disks",
                FontSize = 18,
                FontWeight = FontWeight.SemiBold,
                Foreground = PrimaryBrush,
            });
            titleBlock.Children.Add(new TextBlock
            {
                // Floppies are re-read by the guest on the next access, but a hard disk is
                // sized once by the BIOS at POST, so a hard disk mounted while the machine is
                // running is not seen until you reset it. Say so up front.
                Text = "A hard disk mounted while the machine is running is only detected after a reset, "
                     + "because the BIOS sizes fixed disks at POST. Floppies are seen immediately.",
                Foreground = MutedBrush,
                TextWrapping = TextWrapping.Wrap,
            });

            Border headerBand = new Border
            {
                Padding = new Thickness(20, 16, 20, 14),
                BorderThickness = new Thickness(0, 0, 0, 1),
                BorderBrush = LineBrush,
                Child = titleBlock,
            };

            ScrollViewer body = new ScrollViewer
            {
                Content = _table,
                Padding = new Thickness(20, 12, 20, 16),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            };

            DockPanel root = new DockPanel();
            DockPanel.SetDock(headerBand, Avalonia.Controls.Dock.Top);
            root.Children.Add(headerBand);
            root.Children.Add(body);
            return root;
        }

        /// <summary>Rebuild the rows when the machine reports a storage change, marshaled to the UI thread.</summary>
        private void OnMachineStorageChanged()
        {
            Dispatcher.UIThread.Post(BuildRows);
        }

        /// <summary>
        /// Rebuilds the table from the machine's current mount state.
        /// </summary>
        private void BuildRows()
        {
            _table.Children.Clear();
            _table.RowDefinitions.Clear();
            _tapeCounters.Clear();

            if (_mountable == null)
            {
                AddNote("The current machine has no mountable storage.");
                return;
            }

            IReadOnlyList<StorageSlotDescriptor> slots = _mountable.GetStorageSlots();
            if (slots.Count == 0)
            {
                AddNote("The current machine exposes no storage slots.");
                return;
            }

            AddColumnHeaderRow();

            int shown = 0;
            int stripe = 0;
            for (int s = 0; s < slots.Count; s++)
            {
                StorageSlotDescriptor slot = slots[s];

                // Cartridges have their own window, because a cartridge remaps hardware
                // rather than just supplying media.
                if (slot.MediaCategory == RetroCore.Abstractions.Machines.MachineMediaType.Cartridges)
                {
                    continue;
                }

                shown++;
                AddSlotHeadingRow(slot);

                int units = slot.MaxUnits > 0 ? slot.MaxUnits : 1;
                for (int u = 0; u < units; u++)
                {
                    AddUnitRow(slot, u, (stripe & 1) == 0);
                    stripe++;

                    // A cassette deck gets its tape counter on the row under the drive.
                    if (_mountable is ITapeDeckMachine tapes)
                    {
                        ITapeDeck? deck = tapes.GetTapeDeck(slot.SlotId, u);
                        if (deck != null)
                        {
                            AddTapeRow(deck);
                        }
                    }
                }
            }

            if (shown == 0)
            {
                // Nothing but cartridges: drop the header row again so the note stands alone.
                _table.Children.Clear();
                _table.RowDefinitions.Clear();
                AddNote("The current machine has no disk or tape storage. Cartridges are in the Cartridge window.");
            }

            if (_mountNote != null)
            {
                AddNote(_mountNote);
            }
        }

        /// <summary>
        /// The note shown when the machine refused a mount.
        /// </summary>
        /// <param name="slot">
        /// The slot the file was meant for.
        /// </param>
        /// <param name="unit">
        /// The unit.
        /// </param>
        /// <param name="path">
        /// The file.
        /// </param>
        /// <returns>
        /// The machine's own reason when it gives one; otherwise one sentence naming the file and
        /// the drive, pointing at the log for the reason.
        /// </returns>
        private string RefusedMountNote(StorageSlotDescriptor slot, int unit, string path)
        {
            // The machine's own reason when it has one (a disk its drive cannot read); otherwise
            // the mount failed for a reason only the log has.
            string? problem = _mountable?.MediaProblem(slot.SlotId, unit, path);
            if (problem != null)
            {
                return problem;
            }
            return "The machine refused '" + System.IO.Path.GetFileName(path) + "' for " + slot.Description + " (unit " + unit + "). The log window has its reason.";
        }

        /// <summary>
        /// Adds a single full-width explanatory line to the table.
        /// </summary>
        /// <param name="text">
        /// The message to show.
        /// </param>
        private void AddNote(string text)
        {
            int row = NewRow();
            TextBlock note = new TextBlock
            {
                Text = text,
                Foreground = MutedBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0),
            };
            Place(note, row, ColumnDrive, TableColumnCount);
        }

        /// <summary>
        /// Adds the table's column header row plus the hairline under it.
        /// </summary>
        private void AddColumnHeaderRow()
        {
            int row = NewRow();

            Place(BuildHeaderCell("Drive"), row, ColumnDrive, 1);
            Place(BuildHeaderCell("Media"), row, ColumnMedia, 1);
            Place(BuildHeaderCell("Access"), row, ColumnAccess, 1);
            Place(BuildHeaderCell("Actions"), row, ColumnMount, ColumnEject - ColumnMount + 1);

            int ruleRow = NewRow();
            Border rule = new Border
            {
                Height = 1,
                Background = LineBrush,
                Margin = new Thickness(0, 2, 0, 6),
            };
            Place(rule, ruleRow, ColumnDrive, TableColumnCount);
        }

        /// <summary>
        /// Builds one column heading.
        /// </summary>
        /// <param name="text">
        /// The heading text.
        /// </param>
        /// <returns>
        /// The heading control.
        /// </returns>
        private static TextBlock BuildHeaderCell(string text)
        {
            return new TextBlock
            {
                Text = text.ToUpperInvariant(),
                FontSize = 11,
                FontWeight = FontWeight.SemiBold,
                Foreground = MutedBrush,
                Margin = new Thickness(0, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
        }

        /// <summary>
        /// Adds the group heading that introduces one slot's drives.
        /// </summary>
        /// <param name="slot">
        /// The slot being introduced.
        /// </param>
        private void AddSlotHeadingRow(StorageSlotDescriptor slot)
        {
            int row = NewRow();

            StackPanel heading = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Margin = new Thickness(0, 12, 0, 4),
            };
            heading.Children.Add(new TextBlock
            {
                Text = slot.Description,
                FontWeight = FontWeight.SemiBold,
                Foreground = AccentBrush,
                VerticalAlignment = VerticalAlignment.Center,
            });
            heading.Children.Add(new TextBlock
            {
                Text = slot.SlotId + " · " + slot.MediaCategory,
                Foreground = MutedBrush,
                VerticalAlignment = VerticalAlignment.Center,
            });

            Place(heading, row, ColumnDrive, TableColumnCount);
        }

        /// <summary>
        /// Adds one drive (slot plus unit) row to the table.
        /// </summary>
        /// <param name="slot">
        /// The owning slot descriptor.
        /// </param>
        /// <param name="unit">
        /// The drive number within the slot.
        /// </param>
        /// <param name="striped">
        /// Whether this row gets the alternating background fill.
        /// </param>
        private void AddUnitRow(StorageSlotDescriptor slot, int unit, bool striped)
        {
            bool mounted = _mountable != null && _mountable.IsMounted(slot.SlotId, unit);
            MountedMediaInfo? info = mounted ? _mountable!.GetMountInfo(slot.SlotId, unit) : null;

            int row = NewRow();

            // The stripe is added first so it sits behind the cells. It spans the whole table
            // width, which is what makes a wide row readable straight across.
            if (striped)
            {
                Border stripe = new Border
                {
                    Background = StripeBrush,
                    CornerRadius = new CornerRadius(4),
                    Margin = new Thickness(-6, 0, -6, 0),
                };
                Place(stripe, row, ColumnDrive, TableColumnCount);
            }

            TextBlock unitLabel = new TextBlock
            {
                Text = slot.LabelForUnit(unit),
                Foreground = PrimaryBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 16, 0),
            };

            // One target object per row, shared by the read-only box and the buttons, so the
            // Mount click can read this row's device-type choice.
            SlotUnit target = MakeTag(slot.SlotId, unit);

            if (slot.HasDeviceTypes)
            {
                // A unit that is a bus address (a SCSI target) can hold any kind of device. The
                // picker chooses the kind for the next Mount or Change; "Auto" lets the machine
                // pick from the file. A mounted unit shows the kind it holds now.
                string? currentType = mounted && info != null ? info.Value.DeviceType : null;
                target.DeviceTypeBox = BuildDeviceTypeBox(slot, currentType);
                StackPanel driveCell = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 0,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                driveCell.Children.Add(unitLabel);
                driveCell.Children.Add(target.DeviceTypeBox);

                // When any of the slot's device types comes in several drive models (a SCSI target
                // can be a Micropolis, a Seagate, the generic Sun disk...), a second picker names the
                // model for the next Mount or Change. It follows the device type picker: the models
                // of the chosen type, the type's default preselected, or the mounted unit's model.
                if (SlotHasDriveModels(slot))
                {
                    target.DriveModelBox = BuildDriveModelBox();
                    FillDriveModels(slot, target, mounted && info != null ? info.Value.DriveModel : null);
                    target.DeviceTypeBox.Tag = target;
                    target.DeviceTypeBox.SelectionChanged += OnDeviceTypeChanged;
                    driveCell.Children.Add(target.DriveModelBox);
                }

                // A mounted unit can tell what it is (the drive's identity, size, sector size);
                // the button shows that in a small popup under it.
                IReadOnlyList<KeyValuePair<string, string>>? details = mounted ? _mountable!.DescribeUnit(slot.SlotId, unit) : null;
                if (details != null && details.Count > 0)
                {
                    driveCell.Children.Add(BuildDetailsButton(slot.LabelForUnit(unit), details));
                }
                Place(driveCell, row, ColumnDrive, 1);
            }
            else
            {
                Place(unitLabel, row, ColumnDrive, 1);
            }

            string mediaText = mounted && info != null
                ? info.Value.Name + "  (" + ByteSizeFormatter.Format(info.Value.SizeBytes) + ")"
                : "(empty)";
            TextBlock media = new TextBlock
            {
                Text = mediaText,
                Foreground = mounted ? PrimaryBrush : MutedBrush,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 16, 0),
                // The full text is on the tooltip, so a trimmed long image name is still readable.
                [ToolTip.TipProperty] = mediaText,
            };
            Place(media, row, ColumnMedia, 1);

            // Read-only toggle. This picks the mode used by the NEXT Mount or Change click, so it
            // is ALWAYS enabled (the old code disabled it once mounted, which is the "cannot turn
            // it off" the user hit). It defaults to unchecked, meaning read-write: a hard disk
            // mounted read-only silently drops FDISK and FORMAT writes. When a drive is already
            // mounted the box shows its current mode; re-mounting via Change applies whatever the
            // box now says.
            CheckBox readOnly = new CheckBox
            {
                Content = "read-only",
                IsChecked = mounted && info != null ? info.Value.IsReadOnly : false,
                IsEnabled = true,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 16, 0),
                Tag = target,
            };
            Place(readOnly, row, ColumnAccess, 1);

            Button mountButton = BuildActionButton(mounted ? "Change…" : "Mount…");
            mountButton.Tag = readOnly;
            // Carry the slot on the mount button so the picker can build its extension filter.
            mountButton.DataContext = slot;
            mountButton.Click += OnMountClicked;
            Place(mountButton, row, ColumnMount, 1);

            // Folder-as-disk slots (the C64 drive) get a folder picker alongside the file
            // picker: point the drive at a host folder and its files appear in the disk
            // directory. The column exists on every row either way, so a slot without folder
            // mounting does not pull its Eject button left.
            if (slot.SupportsFolderMount)
            {
                Button folderButton = BuildActionButton("Folder…");
                folderButton.Tag = MakeTag(slot.SlotId, unit);
                folderButton.Click += OnMountFolderClicked;
                Place(folderButton, row, ColumnFolder, 1);
            }

            // A slot that records (a cassette) can be pointed at a new file: CSAVE creates it. It uses the folder
            // column, which a recording slot does not need.
            if (slot.AllowsNewFile && !slot.SupportsFolderMount)
            {
                Button newButton = BuildActionButton("New…");
                newButton.Tag = readOnly;
                newButton.DataContext = slot;
                newButton.Click += OnNewFileClicked;
                Place(newButton, row, ColumnFolder, 1);
            }

            // A drive that offers sizes for a new disk (the PC/AT hard disks: one per BIOS drive type) gets a
            // button that lists them. The file is created at exactly that size and never grows afterwards.
            // It uses the folder column, which a hard-disk slot does not need.
            if (!slot.SupportsFolderMount && !slot.AllowsNewFile && _mountable != null)
            {
                IReadOnlyList<StorageImageSize> sizes = _mountable.GetImageSizes(slot.SlotId, unit);
                if (sizes.Count > 0)
                {
                    Place(BuildNewDiskButton(slot, readOnly, sizes), row, ColumnFolder, 1);
                }
            }

            Button ejectButton = BuildActionButton("Eject");
            ejectButton.IsEnabled = mounted;
            ejectButton.Tag = MakeTag(slot.SlotId, unit);
            ejectButton.Click += OnEjectClicked;
            Place(ejectButton, row, ColumnEject, 1);
        }

        /// <summary>
        /// Adds the tape counter row under a cassette drive: round rewind and to-end buttons around a position bar
        /// that can be dragged, the position in bytes and as tape time, and a box to type a byte position.
        /// </summary>
        /// <param name="deck">
        /// The cassette deck.
        /// </param>
        private void AddTapeRow(ITapeDeck deck)
        {
            // Each control sits in the same table column as the drive row's controls above it: the position bar and
            // counter under the media name, the byte box under read-only, Set under Change, and the two round tape
            // keys under New and Eject.
            int row = NewRow();
            StackPanel media = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Spacing = 2,
                Margin = new Thickness(0, 2, 16, 6),
            };

            Button rewind = BuildTapeIconButton(RewindIcon, "Rewind to the start");
            rewind.Click += (_, _) =>
            {
                RunMount(() =>
                {
                    deck.Rewind();
                    return true;
                });
                RefreshTapeCounters();
            };
            Place(rewind, row, ColumnFolder, 1);

            Slider bar = new Slider
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Minimum = 0,
                Maximum = System.Math.Max(1, deck.Length),
                VerticalAlignment = VerticalAlignment.Center,
            };
            ToolTip.SetTip(bar, "Drag to move the tape");
            bar.PropertyChanged += (_, e) =>
            {
                if (e.Property != RangeBase.ValueProperty || _updatingTapeBars)
                {
                    return;
                }

                long value = (long)bar.Value;
                RunMount(() =>
                {
                    deck.Position = value;
                    return true;
                });
                RefreshTapeCounters();
            };
            media.Children.Add(bar);

            Button toEnd = BuildTapeIconButton(ForwardIcon, "Wind to the end");
            toEnd.Click += (_, _) =>
            {
                RunMount(() =>
                {
                    deck.Position = deck.Length;
                    return true;
                });
                RefreshTapeCounters();
            };
            Place(toEnd, row, ColumnEject, 1);

            TextBlock counter = new TextBlock
            {
                Foreground = MutedBrush,
                FontSize = 12,
            };
            media.Children.Add(counter);
            Place(media, row, ColumnMedia, 1);

            TextBox position = new TextBox
            {
                PlaceholderText = "byte offset",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 3, 8, 3),
            };
            Place(position, row, ColumnAccess, 1);

            Button set = BuildActionButton("Set");
            set.Click += (_, _) =>
            {
                if (long.TryParse(position.Text, System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out long value))
                {
                    RunMount(() =>
                    {
                        deck.Position = value;
                        return true;
                    });
                }

                RefreshTapeCounters();
            };
            Place(set, row, ColumnMount, 1);

            TapeCounter entry = new TapeCounter { Text = counter, Bar = bar, Deck = deck };
            _tapeCounters.Add(entry);
            RefreshTapeCounters();
            _tapeTimer.Start();
        }

        /// <summary>
        /// Two left-pointing triangles, the rewind sign, in an 18 by 12 box.
        /// </summary>
        private const string RewindIcon = "M 9,0 L 9,12 L 0,6 Z M 18,0 L 18,12 L 9,6 Z";

        /// <summary>
        /// Two right-pointing triangles, the fast-forward sign, in an 18 by 12 box.
        /// </summary>
        private const string ForwardIcon = "M 0,0 L 9,6 L 0,12 Z M 9,0 L 18,6 L 9,12 Z";

        /// <summary>
        /// Builds a round button with a drawn tape-deck sign in it, like the keys on a cassette player.
        /// </summary>
        /// <param name="pathData">
        /// The sign as path geometry text.
        /// </param>
        /// <param name="tip">
        /// The tooltip, which says what the button does.
        /// </param>
        /// <returns>
        /// The button, not yet wired to a handler.
        /// </returns>
        private static Button BuildTapeIconButton(string pathData, string tip)
        {
            Button button = new Button
            {
                Width = 36,
                Height = 36,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(18),
                BorderThickness = new Thickness(2),
                BorderBrush = PrimaryBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 3, 8, 3),
                Content = new Avalonia.Controls.Shapes.Path
                {
                    Data = StreamGeometry.Parse(pathData),
                    Fill = PrimaryBrush,
                    Width = 18,
                    Height = 12,
                },
            };
            ToolTip.SetTip(button, tip);
            return button;
        }

        /// <summary>
        /// Updates every tape counter and position bar on show.
        /// </summary>
        private void RefreshTapeCounters()
        {
            _updatingTapeBars = true;
            try
            {
                for (int i = 0; i < _tapeCounters.Count; i++)
                {
                    TapeCounter entry = _tapeCounters[i];
                    entry.Text.Text = FormatTapeCounter(entry.Deck);
                    entry.Bar.Maximum = System.Math.Max(1, entry.Deck.Length);
                    entry.Bar.Value = entry.Deck.Position;
                }
            }
            finally
            {
                _updatingTapeBars = false;
            }

            if (_tapeCounters.Count == 0)
            {
                _tapeTimer.Stop();
            }
        }

        /// <summary>
        /// The counter text: position and length in bytes, and the same as tape time at the deck's bit rate.
        /// </summary>
        /// <param name="deck">
        /// The cassette deck.
        /// </param>
        /// <returns>
        /// For example <c>Tape 1234 / 5678 bytes  (0:08 / 0:37 at 1200 baud)</c>.
        /// </returns>
        private static string FormatTapeCounter(ITapeDeck deck)
        {
            long position = deck.Position;
            long length = deck.Length;
            int rate = deck.BitsPerSecond > 0 ? deck.BitsPerSecond : 1200;
            return "Tape " + position.ToString(System.Globalization.CultureInfo.InvariantCulture) + " / "
                + length.ToString(System.Globalization.CultureInfo.InvariantCulture) + " bytes  ("
                + FormatTapeTime(position, rate) + " / " + FormatTapeTime(length, rate) + " at "
                + rate.ToString(System.Globalization.CultureInfo.InvariantCulture) + " baud)";
        }

        /// <summary>
        /// The time a number of bytes takes on tape, eight bits to the byte.
        /// </summary>
        /// <param name="bytes">
        /// The byte count.
        /// </param>
        /// <param name="bitsPerSecond">
        /// The tape bit rate.
        /// </param>
        /// <returns>
        /// Minutes and seconds, for example <c>1:05</c>.
        /// </returns>
        private static string FormatTapeTime(long bytes, int bitsPerSecond)
        {
            long seconds = bytes * 8 / bitsPerSecond;
            return (seconds / 60).ToString(System.Globalization.CultureInfo.InvariantCulture) + ":"
                + (seconds % 60).ToString("00", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Opens a save-file picker and attaches the chosen file to a slot that records, whether or not the file
        /// exists yet.
        /// </summary>
        /// <param name="sender">
        /// The New button; its <c>DataContext</c> is the slot, its <c>Tag</c> the read-only checkbox.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private async void OnNewFileClicked(object? sender, RoutedEventArgs e)
        {
            if (_mountable == null
                || sender is not Button button
                || button.DataContext is not StorageSlotDescriptor slot
                || button.Tag is not CheckBox readOnly
                || readOnly.Tag is not SlotUnit target)
            {
                return;
            }

            IStorageFile? file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Tape file to record on (" + slot.SlotId + " unit " + target.Unit + ")",
                DefaultExtension = slot.FileExtensions.Length > 0 ? slot.FileExtensions[0].TrimStart('.') : null,
                FileTypeChoices = FilePickerFilters.Build(slot.MediaCategory + " images", slot.FileExtensions),
                ShowOverwritePrompt = false,
            });

            string? path = file?.TryGetLocalPath();
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            bool ro = readOnly.IsChecked ?? false;
            string? deviceType = ChosenDeviceType(slot, target);
            string? driveModel = ChosenDriveModel(slot, target);
            if (RunMount(() => _mountable.MountFile(slot.SlotId, target.Unit, path, ro, deviceType, driveModel)))
            {
                _mountNote = _mountable.MountNote(slot.SlotId, target.Unit);
                MediaChanged?.Invoke(slot.SlotId, target.Unit, path, ro, MountedDeviceType(slot.SlotId, target.Unit), MountedDriveModel(slot.SlotId, target.Unit));
            }
            else
            {
                _mountNote = RefusedMountNote(slot, target.Unit, path);
            }

            BuildRows();
        }

        /// <summary>
        /// Builds the "New disk" button of a drive that offers sizes for a new disk: a click opens the list
        /// of sizes, and picking one asks where to save the file.
        /// </summary>
        /// <param name="slot">
        /// The slot.
        /// </param>
        /// <param name="readOnly">
        /// The row's read-only checkbox; its <c>Tag</c> is the slot and unit.
        /// </param>
        /// <param name="sizes">
        /// The sizes the unit offers.
        /// </param>
        /// <returns>
        /// The button.
        /// </returns>
        private Button BuildNewDiskButton(StorageSlotDescriptor slot, CheckBox readOnly, IReadOnlyList<StorageImageSize> sizes)
        {
            Button button = BuildActionButton("New disk…");
            ToolTip.SetTip(button, "Create a new, empty disk at exactly one of the sizes this drive takes, and mount it. "
                + "A name ending in .vhd makes a fixed VHD file, any other name a raw image.");
            MenuFlyout menu = new MenuFlyout();
            for (int i = 0; i < sizes.Count; i++)
            {
                StorageImageSize size = sizes[i];
                MenuItem item = new MenuItem
                {
                    Header = size.DisplayName + "  (" + size.Cylinders + " cylinders, " + size.Heads + " heads, "
                        + size.SectorsPerTrack + " sectors, " + FormatMegabytes(size.Bytes) + ")",
                };
                item.Click += (_, _) => OnNewDiskSizeChosen(slot, readOnly, size);
                menu.Items.Add(item);
            }
            button.Flyout = menu;
            return button;
        }

        /// <summary>
        /// Formats a byte count as megabytes with one decimal, for the size list.
        /// </summary>
        /// <param name="bytes">
        /// The byte count.
        /// </param>
        /// <returns>
        /// For example "42.5 MB".
        /// </returns>
        private static string FormatMegabytes(long bytes)
        {
            return (bytes / 1048576.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " MB";
        }

        /// <summary>
        /// Asks where to save a new disk of the chosen size, creates the file at exactly that size, and mounts it.
        /// </summary>
        /// <remarks>
        /// The save dialog starts in the machine's own folder for this kind of drive. An existing file is
        /// never overwritten, and a hard disk is not created in the floppy folder; both refusals are shown
        /// under the table in plain words.
        /// </remarks>
        /// <param name="slot">
        /// The slot.
        /// </param>
        /// <param name="readOnly">
        /// The row's read-only checkbox; its <c>Tag</c> is the slot and unit.
        /// </param>
        /// <param name="size">
        /// The chosen size.
        /// </param>
        private async void OnNewDiskSizeChosen(StorageSlotDescriptor slot, CheckBox readOnly, StorageImageSize size)
        {
            if (_mountable == null || readOnly.Tag is not SlotUnit target)
            {
                return;
            }

            FilePickerSaveOptions options = new FilePickerSaveOptions
            {
                Title = "New disk for " + slot.SlotId + " unit " + target.Unit + ": " + size.DisplayName,
                DefaultExtension = "img",
                FileTypeChoices = FilePickerFilters.Build("Disk images", new[] { ".img", ".vhd" }),
                ShowOverwritePrompt = false,
            };
            try
            {
                string folder = RetroCore.Abstractions.Paths.RetroCorePaths.GetDeclaredMediaPath(_mountable.GetType(), slot.MediaCategory);
                System.IO.Directory.CreateDirectory(folder);
                options.SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(folder);
            }
            catch (System.IO.IOException ex)
            {
                // The dialog still opens, just somewhere else; say why the folder was not offered.
                Logger.Log("[Storage] The machine's disk folder could not be opened for the save dialog: " + ex.Message, Logger.LogLevel.Warning);
            }
            catch (System.UnauthorizedAccessException ex)
            {
                Logger.Log("[Storage] The machine's disk folder could not be opened for the save dialog: " + ex.Message, Logger.LogLevel.Warning);
            }

            IStorageFile? file = await StorageProvider.SaveFilePickerAsync(options);
            string? path = file?.TryGetLocalPath();
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            bool vhd = path.EndsWith(".vhd", System.StringComparison.OrdinalIgnoreCase);
            if (!_mountable.CreateImage(slot.SlotId, target.Unit, size.Id, path, vhd, out string? problem))
            {
                _mountNote = "No new disk was created: " + problem + ".";
                BuildRows();
                return;
            }

            bool ro = readOnly.IsChecked ?? false;
            string? deviceType = ChosenDeviceType(slot, target);
            string? driveModel = ChosenDriveModel(slot, target);
            if (RunMount(() => _mountable.MountFile(slot.SlotId, target.Unit, path, ro, deviceType, driveModel)))
            {
                _mountNote = _mountable.MountNote(slot.SlotId, target.Unit);
                MediaChanged?.Invoke(slot.SlotId, target.Unit, path, ro, MountedDeviceType(slot.SlotId, target.Unit), MountedDriveModel(slot.SlotId, target.Unit));
            }
            else
            {
                _mountNote = RefusedMountNote(slot, target.Unit, path);
            }

            BuildRows();
        }

        /// <summary>
        /// Builds one action button with the shared width and spacing.
        /// </summary>
        /// <param name="caption">
        /// The button caption.
        /// </param>
        /// <returns>
        /// The button, not yet wired to a handler.
        /// </returns>
        private static Button BuildActionButton(string caption)
        {
            return new Button
            {
                Content = caption,
                MinWidth = ActionButtonMinWidth,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 3, 8, 3),
            };
        }

        /// <summary>
        /// Appends an auto-height row to the table.
        /// </summary>
        /// <returns>
        /// The index of the new row.
        /// </returns>
        private int NewRow()
        {
            _table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            return _table.RowDefinitions.Count - 1;
        }

        /// <summary>
        /// Places a control into the table at a row and column.
        /// </summary>
        /// <param name="control">
        /// The control to place.
        /// </param>
        /// <param name="row">
        /// The row index.
        /// </param>
        /// <param name="column">
        /// The first column index.
        /// </param>
        /// <param name="columnSpan">
        /// How many columns the control covers.
        /// </param>
        private void Place(Control control, int row, int column, int columnSpan)
        {
            Grid.SetRow(control, row);
            Grid.SetColumn(control, column);
            Grid.SetColumnSpan(control, columnSpan);
            _table.Children.Add(control);
        }

        /// <summary>
        /// Opens a file picker and mounts the chosen image into the row's drive.
        /// </summary>
        /// <param name="sender">
        /// The Mount button; its <c>DataContext</c> is the slot, its <c>Tag</c> the read-only checkbox.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private void OnMountClicked(object? sender, RoutedEventArgs e)
        {
            if (_mountable == null
                || sender is not Button button
                || button.DataContext is not StorageSlotDescriptor slot
                || button.Tag is not CheckBox readOnly
                || readOnly.Tag is not SlotUnit target)
            {
                return;
            }

            // The picker has two tabs: files on this computer (the machine's media folder,
            // recent files, Browse) and, when the machine declares one, an online archive. It
            // only offers files this row takes, so the slot never has to be asked about.
            // The request carries the machine itself, so the picker can badge each file's kind and
            // ask the machine whether its drive reads each file before offering it.
            MediaPickerWindow picker = MediaPickerWindow.ForMachine(_mountable.GetType(), MediaPickRequest.ForSlot(_mountable, slot, target.Unit));
            IStorageMountable mountable = _mountable;
            picker.Picked += path =>
            {
                bool ro = readOnly.IsChecked ?? false;
                // A zip or a gzip is opened into a mountable image first; a plain file comes back as it is.
                string toMount = picker.Service.PrepareForMount(path, slot.MediaCategory, ro);
                string? deviceType = ChosenDeviceType(slot, target);
                string? driveModel = ChosenDriveModel(slot, target);
                // Run the mount on the emulation thread so it never races the CPU slice; it
                // mutates the ATA channel, the RTC/CMOS and the block store.
                if (RunMount(() => mountable.MountFile(slot.SlotId, target.Unit, toMount, ro, deviceType, driveModel)))
                {
                    _mountNote = mountable.MountNote(slot.SlotId, target.Unit);
                    picker.Service.RememberMounted(toMount);
                    MediaChanged?.Invoke(slot.SlotId, target.Unit, toMount, ro, MountedDeviceType(slot.SlotId, target.Unit), MountedDriveModel(slot.SlotId, target.Unit));
                }
                else
                {
                    _mountNote = RefusedMountNote(slot, target.Unit, toMount);
                }

                // Reflect the new state.
                BuildRows();
            };
            picker.Show(this);
        }

        /// <summary>
        /// Opens a folder picker and mounts the chosen host folder into the row's drive as a
        /// folder-as-disk, which the C64 lists with its directory load.
        /// </summary>
        /// <param name="sender">
        /// The Folder button; its <c>Tag</c> carries the slot id and unit.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private async void OnMountFolderClicked(object? sender, RoutedEventArgs e)
        {
            if (_mountable == null || sender is not Button button || button.Tag is not SlotUnit target)
            {
                return;
            }

            IReadOnlyList<IStorageFolder> picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Mount folder as disk into " + target.SlotId + " unit " + target.Unit,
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

            // The same MountFile call handles a folder path; the machine detects it.
            if (RunMount(() => _mountable.MountFile(target.SlotId, target.Unit, path, false)))
            {
                _mountNote = _mountable.MountNote(target.SlotId, target.Unit);
                MediaChanged?.Invoke(target.SlotId, target.Unit, path, false, null, null);
            }
            else
            {
                _mountNote = _mountable.MediaProblem(target.SlotId, target.Unit, path)
                    ?? "The machine refused '" + System.IO.Path.GetFileName(path) + "' for " + target.SlotId + " unit " + target.Unit + ". The log window has its reason.";
            }
            BuildRows();
        }

        /// <summary>
        /// Ejects the media from the row's drive.
        /// </summary>
        /// <param name="sender">
        /// The Eject button; its <c>Tag</c> carries the slot id and unit.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private void OnEjectClicked(object? sender, RoutedEventArgs e)
        {
            if (_mountable != null && sender is Button button && button.Tag is SlotUnit target)
            {
                // Serialize the eject with the emulation tick, same as mounting.
                if (RunMount(() => _mountable.Unmount(target.SlotId, target.Unit)))
                {
                    MediaChanged?.Invoke(target.SlotId, target.Unit, null, false, null, null);
                }
                BuildRows();
            }
        }

        /// <summary>
        /// Runs a mount or eject mutation on the emulation thread through the host-supplied
        /// serializer and returns its boolean result. When no serializer was supplied the
        /// mutation runs inline on the caller thread.
        /// </summary>
        /// <param name="mutation">
        /// The mount or eject call, returning success.
        /// </param>
        /// <returns>
        /// The mutation's result.
        /// </returns>
        private bool RunMount(System.Func<bool> mutation)
        {
            if (_invoke == null)
            {
                return mutation();
            }

            // Capture the result out of the serialized action. Engine.Invoke runs it
            // synchronously under the tick lock, so the value is set before we return.
            bool result = false;
            _invoke(() => result = mutation());
            return result;
        }

        /// <summary>
        /// Builds the device-type picker for one unit of a slot with device types.
        /// </summary>
        /// <param name="slot">
        /// The slot; its <see cref="StorageSlotDescriptor.DeviceTypes"/> fill the list.
        /// </param>
        /// <param name="current">
        /// The device type the unit holds now, or <c>null</c> to select "Auto".
        /// </param>
        /// <returns>
        /// The picker: item 0 is "Auto", item N is device type N-1.
        /// </returns>
        private static ComboBox BuildDeviceTypeBox(StorageSlotDescriptor slot, string? current)
        {
            StorageDeviceType[] types = slot.DeviceTypes!;
            List<string> items = new List<string>(types.Length + 1) { "Auto (from file)" };
            int selected = 0;
            for (int i = 0; i < types.Length; i++)
            {
                items.Add(types[i].DisplayName);
                if (current != null && string.Equals(types[i].Id, current, System.StringComparison.OrdinalIgnoreCase))
                {
                    selected = i + 1;
                }
            }

            ComboBox box = new ComboBox
            {
                ItemsSource = items,
                SelectedIndex = selected,
                MinWidth = 150,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 3, 16, 3),
            };
            ToolTip.SetTip(box, "Kind of device on this target, used by the next Mount or Change. "
                + "Auto picks it from the file.");
            return box;
        }

        /// <summary>
        /// The device type chosen on a row's picker, or <c>null</c> for "Auto" or a slot without device types.
        /// </summary>
        /// <param name="slot">
        /// The slot.
        /// </param>
        /// <param name="target">
        /// The row's target.
        /// </param>
        /// <returns>
        /// A device type id, or <c>null</c>.
        /// </returns>
        private static string? ChosenDeviceType(StorageSlotDescriptor slot, SlotUnit target)
        {
            if (!slot.HasDeviceTypes || target.DeviceTypeBox == null)
            {
                return null;
            }

            int index = target.DeviceTypeBox.SelectedIndex;
            return index >= 1 && index <= slot.DeviceTypes!.Length ? slot.DeviceTypes[index - 1].Id : null;
        }

        /// <summary>
        /// The device type a unit holds after a mount, read back from the machine so the saved
        /// mount records the type actually used (also when "Auto" chose it).
        /// </summary>
        /// <param name="slotId">
        /// The slot id.
        /// </param>
        /// <param name="unit">
        /// The unit.
        /// </param>
        /// <returns>
        /// The device type id, or <c>null</c>.
        /// </returns>
        private string? MountedDeviceType(string slotId, int unit)
        {
            if (_mountable == null)
            {
                return null;
            }

            MountedMediaInfo? info = _mountable.GetMountInfo(slotId, unit);
            return info?.DeviceType;
        }

        /// <summary>
        /// Whether any of a slot's device types comes in several drive models, so its rows need a
        /// model picker.
        /// </summary>
        /// <param name="slot">
        /// The slot.
        /// </param>
        /// <returns>
        /// <c>true</c> when at least one device type has drive models.
        /// </returns>
        private static bool SlotHasDriveModels(StorageSlotDescriptor slot)
        {
            StorageDeviceType[]? types = slot.DeviceTypes;
            if (types == null)
            {
                return false;
            }

            for (int i = 0; i < types.Length; i++)
            {
                if (types[i].HasModels)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Builds an empty drive model picker; <see cref="FillDriveModels"/> gives it its items.
        /// </summary>
        /// <returns>
        /// The picker.
        /// </returns>
        private static ComboBox BuildDriveModelBox()
        {
            ComboBox box = new ComboBox
            {
                MinWidth = 170,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 3, 8, 3),
            };
            ToolTip.SetTip(box, "Drive model on this target, used by the next Mount or Change: what the "
                + "drive answers when the machine asks what it is. Default is the machine's usual drive.");
            return box;
        }

        /// <summary>
        /// Fills a row's model picker with the models of the device type chosen on the same row.
        /// </summary>
        /// <remarks>
        /// Item 0 is always the type's default model, so a mount that keeps it names no model and
        /// the machine uses its own default. With "Auto" chosen the type is not known until the
        /// file is read, so the picker holds only that default item and is disabled.
        /// </remarks>
        /// <param name="slot">
        /// The slot.
        /// </param>
        /// <param name="target">
        /// The row's target, holding both pickers.
        /// </param>
        /// <param name="current">
        /// The model the unit holds now, to select; <c>null</c> selects the default item.
        /// </param>
        private static void FillDriveModels(StorageSlotDescriptor slot, SlotUnit target, string? current)
        {
            ComboBox? box = target.DriveModelBox;
            if (box == null)
            {
                return;
            }

            List<string> items = new List<string>();
            int typeIndex = target.DeviceTypeBox != null ? target.DeviceTypeBox.SelectedIndex - 1 : -1;
            StorageDeviceType[]? types = slot.DeviceTypes;
            if (types == null || typeIndex < 0 || typeIndex >= types.Length || !types[typeIndex].HasModels)
            {
                items.Add("Default model");
                box.ItemsSource = items;
                box.SelectedIndex = 0;
                box.IsEnabled = false;
                return;
            }

            StorageDeviceType type = types[typeIndex];
            StorageDriveModel[] models = type.Models!;
            string defaultName = type.DefaultModelId ?? "";
            if (type.DefaultModelId != null && type.TryGetModel(type.DefaultModelId, out StorageDriveModel defaultModel))
            {
                defaultName = defaultModel.DisplayName;
            }

            int selected = 0;
            items.Add("Default (" + defaultName + ")");
            for (int i = 0; i < models.Length; i++)
            {
                items.Add(models[i].DisplayName);
                if (current != null && string.Equals(models[i].Id, current, System.StringComparison.OrdinalIgnoreCase))
                {
                    selected = i + 1;
                }
            }

            box.ItemsSource = items;
            box.SelectedIndex = selected;
            box.IsEnabled = true;
        }

        /// <summary>
        /// Refills a row's model picker when the device type picker on the same row changes.
        /// </summary>
        /// <param name="sender">
        /// The device type picker; its <c>Tag</c> is the row's <see cref="SlotUnit"/>.
        /// </param>
        /// <param name="e">
        /// Selection change data.
        /// </param>
        private void OnDeviceTypeChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (_mountable == null || sender is not ComboBox box || box.Tag is not SlotUnit target)
            {
                return;
            }

            IReadOnlyList<StorageSlotDescriptor> slots = _mountable.GetStorageSlots();
            for (int i = 0; i < slots.Count; i++)
            {
                if (string.Equals(slots[i].SlotId, target.SlotId, System.StringComparison.Ordinal))
                {
                    FillDriveModels(slots[i], target, null);
                    return;
                }
            }
        }

        /// <summary>
        /// The drive model chosen on a row's picker, or <c>null</c> for the default item or a row
        /// without a model picker.
        /// </summary>
        /// <param name="slot">
        /// The slot.
        /// </param>
        /// <param name="target">
        /// The row's target.
        /// </param>
        /// <returns>
        /// A drive model id, or <c>null</c> to let the machine use the type's default.
        /// </returns>
        private static string? ChosenDriveModel(StorageSlotDescriptor slot, SlotUnit target)
        {
            if (target.DriveModelBox == null || target.DeviceTypeBox == null || slot.DeviceTypes == null)
            {
                return null;
            }

            int typeIndex = target.DeviceTypeBox.SelectedIndex - 1;
            int modelIndex = target.DriveModelBox.SelectedIndex - 1;
            if (typeIndex < 0 || typeIndex >= slot.DeviceTypes.Length || modelIndex < 0)
            {
                return null;
            }

            StorageDriveModel[]? models = slot.DeviceTypes[typeIndex].Models;
            return models != null && modelIndex < models.Length ? models[modelIndex].Id : null;
        }

        /// <summary>
        /// The drive model a unit holds after a mount, read back from the machine so the saved
        /// mount records the model actually used (also when the default was taken).
        /// </summary>
        /// <param name="slotId">
        /// The slot id.
        /// </param>
        /// <param name="unit">
        /// The unit.
        /// </param>
        /// <returns>
        /// The drive model id, or <c>null</c>.
        /// </returns>
        private string? MountedDriveModel(string slotId, int unit)
        {
            if (_mountable == null)
            {
                return null;
            }

            MountedMediaInfo? info = _mountable.GetMountInfo(slotId, unit);
            return info?.DriveModel;
        }

        /// <summary>
        /// Builds the small button that shows what a mounted unit is, as name and value lines in a
        /// popup under the button.
        /// </summary>
        /// <param name="title">
        /// The unit's label, shown as the popup heading.
        /// </param>
        /// <param name="details">
        /// The name and value pairs the machine reports for the unit.
        /// </param>
        /// <returns>
        /// The button with its popup.
        /// </returns>
        private static Button BuildDetailsButton(string title, IReadOnlyList<KeyValuePair<string, string>> details)
        {
            Grid grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                Margin = new Thickness(0, 6, 0, 0),
            };
            for (int i = 0; i < details.Count; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                TextBlock name = new TextBlock
                {
                    Text = details[i].Key,
                    Foreground = MutedBrush,
                    Margin = new Thickness(0, 1, 12, 1),
                };
                TextBlock value = new TextBlock
                {
                    Text = details[i].Value,
                    Foreground = PrimaryBrush,
                    Margin = new Thickness(0, 1, 0, 1),
                };
                Grid.SetRow(name, i);
                Grid.SetRow(value, i);
                Grid.SetColumn(value, 1);
                grid.Children.Add(name);
                grid.Children.Add(value);
            }

            StackPanel content = new StackPanel { MinWidth = 260 };
            content.Children.Add(new TextBlock
            {
                Text = title,
                FontWeight = FontWeight.SemiBold,
                Foreground = PrimaryBrush,
            });
            content.Children.Add(grid);

            Button button = new Button
            {
                Content = "Details…",
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 3, 16, 3),
                Flyout = new Flyout { Content = content },
            };
            ToolTip.SetTip(button, "What this unit is: the drive model, its identity and size.");
            return button;
        }

        /// <summary>
        /// Boxes a slot id and unit for carrying on a control's <c>Tag</c>.
        /// </summary>
        /// <param name="slotId">
        /// The slot id.
        /// </param>
        /// <param name="unit">
        /// The drive number.
        /// </param>
        /// <returns>
        /// A <see cref="SlotUnit"/> target.
        /// </returns>
        private static SlotUnit MakeTag(string slotId, int unit)
        {
            return new SlotUnit(slotId, unit);
        }

        /// <summary>
        /// Identifies a single drive: a slot id plus a unit number.
        /// </summary>
        private sealed class SlotUnit
        {
            /// <summary>The owning slot id.</summary>
            public readonly string SlotId;

            /// <summary>The drive number within the slot.</summary>
            public readonly int Unit;

            /// <summary>
            /// The device-type picker on this row, for a slot whose units each hold a device of a
            /// chosen type (a SCSI target); <c>null</c> on every other slot. Item 0 is "Auto",
            /// item N is the slot's device type N-1.
            /// </summary>
            public ComboBox? DeviceTypeBox;

            /// <summary>
            /// The drive model picker on this row, for a slot whose device types come in several
            /// drive models; <c>null</c> on every other slot. Item 0 is the chosen type's default,
            /// item N is that type's model N-1.
            /// </summary>
            public ComboBox? DriveModelBox;

            /// <summary>
            /// Initializes a new <see cref="SlotUnit"/>.
            /// </summary>
            /// <param name="slotId">
            /// The slot id.
            /// </param>
            /// <param name="unit">
            /// The drive number.
            /// </param>
            public SlotUnit(string slotId, int unit)
            {
                SlotId = slotId;
                Unit = unit;
            }
        }
    }
}
