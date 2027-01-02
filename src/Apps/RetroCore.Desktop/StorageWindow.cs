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
        /// The rows on show that have a "New disk" button, for <see cref="MakeNewDisk(string, int, StorageImageSize, string)"/>.
        /// </summary>
        private readonly List<NewDiskRow> _newDiskRows = new List<NewDiskRow>();

        /// <summary>
        /// The cassette rows on show, refreshed by <see cref="_tapeTimer"/>.
        /// </summary>
        private readonly List<TapeRow> _tapeCounters = new List<TapeRow>();

        /// <summary>
        /// Refreshes the cassette rows twice a second.
        /// </summary>
        private readonly DispatcherTimer _tapeTimer;

        /// <summary>
        /// One cassette row on show: the deck it reads and the controls it keeps up to date.
        /// </summary>
        private sealed class TapeRow
        {
            /// <summary>
            /// The deck.
            /// </summary>
            public ITapeTransport Deck = null!;

            /// <summary>
            /// The line under the bar: the time, what the deck is doing, and the name of the place on the tape.
            /// </summary>
            public TextBlock Text = null!;

            /// <summary>
            /// The deck's own note, under the line; hidden while the deck has nothing to say.
            /// </summary>
            public TextBlock Note = null!;

            /// <summary>
            /// The position bar, in seconds; dragging it moves the tape.
            /// </summary>
            public Slider Bar = null!;

            /// <summary>
            /// The play key.
            /// </summary>
            public Button Play = null!;

            /// <summary>
            /// The record key; shown only while the deck has one.
            /// </summary>
            public Button Record = null!;

            /// <summary>
            /// The list of the named places of the tape; shown only while the tape has some.
            /// </summary>
            public ComboBox Places = null!;

            /// <summary>
            /// The number of named places the list was filled for.
            /// </summary>
            public int PlacesShown = -1;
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
            _newDiskRows.Clear();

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

                    // A cassette deck gets its keys and its counter on the row under the drive.
                    if (_mountable is ITapeDeckMachine tapes)
                    {
                        ITapeTransport? deck = tapes.GetTapeTransport(slot.SlotId, u);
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
        /// <param name="deviceType">
        /// The kind of device chosen for the mount, or <c>null</c> when the machine picked it from the file.
        /// </param>
        /// <returns>
        /// The machine's own reason when it gives one; otherwise one sentence naming the file and
        /// the drive, pointing at the log for the reason.
        /// </returns>
        private string RefusedMountNote(StorageSlotDescriptor slot, int unit, string path, string? deviceType)
        {
            // The machine's own reason when it has one (a disk its drive cannot read); otherwise
            // the mount failed for a reason only the log has.
            string? problem = _mountable?.MediaProblem(slot.SlotId, unit, path, deviceType);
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
            // A slot that takes no file has only the folder button below.
            if (!slot.SupportsFolderMount || slot.FileExtensions.Length != 0) Place(mountButton, row, ColumnMount, 1);

            // Folder-as-disk slots (the C64 drive) get a folder picker alongside the file
            // picker: point the drive at a host folder and its files appear in the disk
            // directory. The column exists on every row either way, so a slot without folder
            // mounting does not pull its Eject button left.
            IReadOnlyList<StorageImageSize> sizes = _mountable != null && !slot.AllowsNewFile
                ? _mountable.GetImageSizes(slot.SlotId, unit)
                : System.Array.Empty<StorageImageSize>();
            if (slot.SupportsFolderMount && sizes.Count == 0)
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

            // A drive that offers kinds of new disk (the PC/AT hard disks: one per BIOS drive type; a floppy
            // drive: formatted and unformatted) gets a button that lists them, formatted first. The file
            // is created as exactly that kind and never grows afterwards.
            // It uses the folder column, which a hard disk does not need.
            if (sizes.Count > 0)
            {
                Place(BuildNewDiskButton(slot, readOnly, sizes), row, ColumnFolder, 1);
            }

            Button ejectButton = BuildActionButton("Eject");
            ejectButton.IsEnabled = mounted;
            ejectButton.Tag = MakeTag(slot.SlotId, unit);
            ejectButton.Click += OnEjectClicked;
            Place(ejectButton, row, ColumnEject, 1);
        }

        /// <summary>
        /// Adds the cassette row under a cassette drive: the position bar, the time, what the deck is doing and the
        /// name of the place on the tape; a box and a list to move the tape; and the round keys rewind, play, stop,
        /// record and wind to the end.
        /// </summary>
        /// <remarks>
        /// The row is the same for every machine with a deck, because it only uses <see cref="ITapeTransport"/>.
        /// Every key is also a command (<c>tape.play</c>, <c>tape.stop</c>, <c>tape.record</c>, <c>tape.rewind</c>,
        /// <c>tape.end</c>, <c>tape.seek</c>), so the console and a script can do what the row does. A key changes
        /// the tape the machine is playing, so it runs on the machine's thread (<see cref="RunMount"/>); the row
        /// reads the state, the time and the texts twice a second from the window's thread, which the contract
        /// allows.
        /// </remarks>
        /// <param name="deck">
        /// The cassette deck.
        /// </param>
        private void AddTapeRow(ITapeTransport deck)
        {
            // The bar and the texts sit under the media name, the box and the list under read-only, and the keys under
            // the buttons of the drive row.
            int row = NewRow();
            TapeRow entry = new TapeRow { Deck = deck };

            StackPanel media = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Spacing = 2,
                Margin = new Thickness(0, 2, 16, 6),
            };

            Slider bar = new Slider
            {
                Name = "TapeBar",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Minimum = 0,
                Maximum = System.Math.Max(1.0, deck.LengthSeconds),
                VerticalAlignment = VerticalAlignment.Center,
            };
            ToolTip.SetTip(bar, "Drag to move the tape. The bar is the playing time of the tape.");
            bar.PropertyChanged += (_, e) =>
            {
                if (e.Property != RangeBase.ValueProperty || _updatingTapeBars)
                {
                    return;
                }

                double seconds = bar.Value;
                TapeKey(delegate { deck.SeekSeconds(seconds); });
            };
            entry.Bar = bar;
            media.Children.Add(bar);

            entry.Text = new TextBlock
            {
                Name = "TapeState",
                Foreground = MutedBrush,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
            };
            media.Children.Add(entry.Text);

            entry.Note = new TextBlock
            {
                Name = "TapeNote",
                Foreground = MutedBrush,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                IsVisible = false,
            };
            media.Children.Add(entry.Note);
            Place(media, row, ColumnMedia, 1);

            StackPanel move = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Spacing = 4,
                Margin = new Thickness(0, 3, 8, 3),
                VerticalAlignment = VerticalAlignment.Top,
            };
            TextBox position = new TextBox
            {
                Name = "TapeGoTo",
                PlaceholderText = "go to 1:30",
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            ToolTip.SetTip(position, "Type a time (90 or 1:30) or the name of a program on the tape, then press Enter to move the tape there.");
            position.KeyDown += (_, e) =>
            {
                if (e.Key != Avalonia.Input.Key.Enter)
                {
                    return;
                }

                e.Handled = true;
                string typed = position.Text ?? string.Empty;
                if (GoToTypedPlace(deck, typed))
                {
                    position.Text = string.Empty;
                }
            };
            move.Children.Add(position);

            ComboBox places = new ComboBox
            {
                Name = "TapePlaces",
                PlaceholderText = "Programs on the tape",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                IsVisible = false,
            };
            ToolTip.SetTip(places, "The named places of the tape, with the time each starts at. Pick one to move the tape there.");
            places.SelectionChanged += (_, _) =>
            {
                int picked = places.SelectedIndex;
                if (picked < 0 || _updatingTapeBars)
                {
                    return;
                }

                TapeKey(delegate
                {
                    if (picked < deck.BlockCount)
                    {
                        deck.SeekBlock(picked);
                    }
                });

                // Back to no choice, so that the same place can be picked again.
                places.SelectedIndex = -1;
            };
            entry.Places = places;
            move.Children.Add(places);
            Place(move, row, ColumnAccess, 1);

            StackPanel keys = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
            };

            Button rewind = BuildTapeIconButton("TapeRewind", RewindIcon, "Rewind to the start");
            rewind.Click += (_, _) => TapeKey(deck.Rewind);
            keys.Children.Add(rewind);

            Button play = BuildTapeIconButton("TapePlay", PlayIcon, deck.MotorControlled
                ? "Play. The tape runs while the computer has the motor of the recorder on."
                : "Play");
            play.Click += (_, _) => TapeKey(deck.Play);
            entry.Play = play;
            keys.Children.Add(play);

            Button stop = BuildTapeIconButton("TapeStop", StopIcon, "Stop. The tape stands still until Play is pressed.");
            stop.Click += (_, _) => TapeKey(deck.Stop);
            keys.Children.Add(stop);

            Button record = BuildTapeIconButton("TapeRecord", RecordIcon, deck.MotorControlled
                ? "Record. What the computer saves goes onto the tape from where it stands, while the computer has the motor on."
                : "Record");
            record.Click += (_, _) => TapeKey(deck.Record);
            entry.Record = record;
            keys.Children.Add(record);

            Button toEnd = BuildTapeIconButton("TapeEnd", ForwardIcon, "Wind to the end");
            toEnd.Click += (_, _) => TapeKey(deck.WindToEnd);
            keys.Children.Add(toEnd);

            Place(keys, row, ColumnMount, ColumnEject - ColumnMount + 1);

            _tapeCounters.Add(entry);
            RefreshTapeCounters();
            _tapeTimer.Start();
        }

        /// <summary>
        /// One press of a key of the cassette deck.
        /// </summary>
        private delegate void TapeAction();

        /// <summary>
        /// Presses a key of a cassette deck on the machine's thread and shows at once what it did.
        /// </summary>
        /// <param name="action">
        /// The key.
        /// </param>
        private void TapeKey(TapeAction action)
        {
            RunMount(() =>
            {
                action();
                return true;
            });
            RefreshTapeCounters();
        }

        /// <summary>
        /// Moves a tape to what was typed in the box of its row: a time, or the name of a named place.
        /// </summary>
        /// <param name="deck">
        /// The cassette deck.
        /// </param>
        /// <param name="typed">
        /// The text of the box.
        /// </param>
        /// <returns>
        /// True when the tape was moved; false when the text names no time and no place of this tape.
        /// </returns>
        private bool GoToTypedPlace(ITapeTransport deck, string typed)
        {
            bool moved = RunMount(() =>
            {
                string wanted = typed.Trim();
                if (wanted.Length == 0)
                {
                    return false;
                }

                if (TapeDecks.TryReadTime(wanted, out double seconds))
                {
                    deck.SeekSeconds(seconds);
                    return true;
                }

                if (!TapeDecks.TryFindBlock(deck, wanted, out int index))
                {
                    return false;
                }

                deck.SeekBlock(index);
                return true;
            });
            RefreshTapeCounters();
            return moved;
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
        /// One right-pointing triangle, the play sign, in the middle of an 18 by 12 box.
        /// </summary>
        private const string PlayIcon = "M 5,0 L 15,6 L 5,12 Z";

        /// <summary>
        /// A square, the stop sign, in the middle of an 18 by 12 box.
        /// </summary>
        private const string StopIcon = "M 4,1 L 14,1 L 14,11 L 4,11 Z";

        /// <summary>
        /// A filled circle, the record sign, in the middle of an 18 by 12 box.
        /// </summary>
        private const string RecordIcon = "M 3,6 A 6,6 0 1 1 15,6 A 6,6 0 1 1 3,6 Z";

        /// <summary>
        /// Builds a round button with a drawn tape-deck sign in it, like the keys on a cassette player.
        /// </summary>
        /// <param name="name">
        /// The name of the button, by which a test finds it.
        /// </param>
        /// <param name="pathData">
        /// The sign as path geometry text.
        /// </param>
        /// <param name="tip">
        /// The tooltip, which says what the button does.
        /// </param>
        /// <returns>
        /// The button, not yet wired to a handler.
        /// </returns>
        private static Button BuildTapeIconButton(string name, string pathData, string tip)
        {
            Button button = new Button
            {
                Name = name,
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
        /// Gives a key of the cassette deck the colour of a key that is doing its work, or the plain colour.
        /// </summary>
        /// <param name="key">
        /// The key.
        /// </param>
        /// <param name="lit">
        /// The brush of the key while it works; null for the plain colour.
        /// </param>
        private static void LightTapeKey(Button key, IBrush? lit)
        {
            IBrush brush = lit ?? PrimaryBrush;
            key.BorderBrush = brush;
            if (key.Content is Avalonia.Controls.Shapes.Path sign)
            {
                sign.Fill = brush;
            }
        }

        /// <summary>
        /// Updates every cassette row on show: the bar, the time, what the deck is doing, its note, which keys there
        /// are and the list of named places.
        /// </summary>
        private void RefreshTapeCounters()
        {
            _updatingTapeBars = true;
            try
            {
                for (int i = 0; i < _tapeCounters.Count; i++)
                {
                    TapeRow entry = _tapeCounters[i];
                    ITapeTransport deck = entry.Deck;
                    TapeDeckState state = deck.State;

                    entry.Text.Text = FormatTapeLine(deck);
                    string note = deck.Note;
                    entry.Note.Text = note;
                    entry.Note.IsVisible = note.Length > 0;

                    entry.Bar.Maximum = System.Math.Max(1.0, deck.LengthSeconds);
                    entry.Bar.Value = deck.PositionSeconds;
                    entry.Bar.IsEnabled = state != TapeDeckState.NoTape;

                    entry.Record.IsVisible = deck.RecordMode == TapeRecordMode.Key;
                    LightTapeKey(entry.Play, state == TapeDeckState.Playing ? AccentBrush : null);
                    LightTapeKey(entry.Record, state == TapeDeckState.Recording ? Themes.ThemeBrushes.Error : null);

                    int places = deck.BlockCount;
                    if (places != entry.PlacesShown)
                    {
                        FillTapePlaces(entry);
                    }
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
        /// Fills the list of named places of a cassette row from its deck. The places are read on the machine's
        /// thread, because a recording can change them.
        /// </summary>
        /// <param name="entry">
        /// The row.
        /// </param>
        private void FillTapePlaces(TapeRow entry)
        {
            ITapeTransport deck = entry.Deck;
            List<string> lines = new List<string>();
            RunMount(() =>
            {
                int count = deck.BlockCount;
                for (int i = 0; i < count; i++)
                {
                    TapeBlockInfo place = deck.GetBlock(i);
                    lines.Add(TapeDecks.TimeText(place.StartSeconds) + "  " + place.Name);
                }

                return true;
            });
            entry.Places.ItemsSource = lines;
            entry.Places.SelectedIndex = -1;
            entry.Places.IsVisible = lines.Count > 0;
            entry.PlacesShown = lines.Count;
        }

        /// <summary>
        /// The line under the position bar: where the tape stands and how long it is, what the deck is doing, and the
        /// name of the place on the tape.
        /// </summary>
        /// <param name="deck">
        /// The cassette deck.
        /// </param>
        /// <returns>
        /// For example <c>0:08 / 0:37   Playing   MANIC</c>; with no tape only <c>No tape</c>.
        /// </returns>
        private static string FormatTapeLine(ITapeTransport deck)
        {
            TapeDeckState state = deck.State;
            if (state == TapeDeckState.NoTape)
            {
                return TapeDecks.StateText(state);
            }

            string name = deck.CurrentBlockName;
            return TapeDecks.CounterText(deck) + "   " + TapeDecks.StateText(state) + (name.Length > 0 ? "   " + name : string.Empty);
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
                _mountNote = RefusedMountNote(slot, target.Unit, path, deviceType);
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
            ToolTip.SetTip(button, "Create a new, empty disk as exactly one of the kinds this drive takes, and mount it."
                + (sizes[0].HasGeometry ? " A name ending in .vhd makes a fixed VHD file, any other name a raw image." : string.Empty));
            button.Flyout = NewDiskMenu.Build(sizes, size => OnNewDiskSizeChosen(slot, readOnly, size));
            _newDiskRows.Add(new NewDiskRow(slot, readOnly));
            return button;
        }

        /// <summary>
        /// Asks where to save a new disk of the chosen kind, then makes and mounts it
        /// (<see cref="MakeNewDisk(StorageSlotDescriptor, SlotUnit, bool, StorageImageSize, string)"/>).
        /// </summary>
        /// <remarks>
        /// The save dialog starts in the machine's own folder for this kind of drive.
        /// </remarks>
        /// <param name="slot">
        /// The slot.
        /// </param>
        /// <param name="readOnly">
        /// The row's read-only checkbox; its <c>Tag</c> is the slot and unit.
        /// </param>
        /// <param name="size">
        /// The chosen kind.
        /// </param>
        private async void OnNewDiskSizeChosen(StorageSlotDescriptor slot, CheckBox readOnly, StorageImageSize size)
        {
            if (_mountable == null || readOnly.Tag is not SlotUnit target)
            {
                return;
            }

            string title = "New disk for " + slot.SlotId + " unit " + target.Unit + ": " + size.DisplayName;
            string? path = await NewDiskMenu.AskPathAsync(StorageProvider, _mountable, slot.SlotId, title, size);
            if (path == null)
            {
                return;
            }

            MakeNewDisk(slot, target, readOnly.IsChecked ?? false, size, path);
        }

        /// <summary>
        /// Makes a new, empty disk file for a drive that has a "New disk" button, as a click on one
        /// of the button's kinds does once the file name is known: the file is made, mounted with
        /// the row's read-only choice and device type, and the row shows how it went.
        /// </summary>
        /// <param name="slotId">
        /// The drive's storage slot.
        /// </param>
        /// <param name="unit">
        /// The unit within the slot.
        /// </param>
        /// <param name="size">
        /// One of the kinds the unit offers.
        /// </param>
        /// <param name="path">
        /// The file to make; an existing one is never overwritten.
        /// </param>
        /// <returns>
        /// <c>true</c> when the drive has the button; what happened then is shown under the table.
        /// </returns>
        public bool MakeNewDisk(string slotId, int unit, StorageImageSize size, string path)
        {
            for (int i = 0; i < _newDiskRows.Count; i++)
            {
                NewDiskRow row = _newDiskRows[i];
                if (row.ReadOnly.Tag is SlotUnit target && target.SlotId == slotId && target.Unit == unit)
                {
                    MakeNewDisk(row.Slot, target, row.ReadOnly.IsChecked ?? false, size, path);
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Makes a new, empty disk file as exactly the chosen kind, mounts it, and shows how it went
        /// under the table.
        /// </summary>
        /// <remarks>
        /// An existing file is never overwritten, and a hard disk is not created in the floppy folder;
        /// both refusals are shown under the table in plain words.
        /// </remarks>
        /// <param name="slot">
        /// The slot.
        /// </param>
        /// <param name="target">
        /// The row's slot and unit, with the row's device type and drive model boxes.
        /// </param>
        /// <param name="readOnly">
        /// Whether the new disk is mounted read-only.
        /// </param>
        /// <param name="size">
        /// One of the kinds the unit offers.
        /// </param>
        /// <param name="path">
        /// The file to make.
        /// </param>
        private void MakeNewDisk(StorageSlotDescriptor slot, SlotUnit target, bool readOnly, StorageImageSize size, string path)
        {
            if (_mountable == null)
            {
                return;
            }

            string? problem = NewDiskMenu.Create(_mountable, slot.SlotId, target.Unit, size, path);
            if (problem != null)
            {
                _mountNote = problem;
                BuildRows();
                return;
            }

            string? deviceType = ChosenDeviceType(slot, target);
            string? driveModel = ChosenDriveModel(slot, target);
            if (RunMount(() => _mountable.MountFile(slot.SlotId, target.Unit, path, readOnly, deviceType, driveModel)))
            {
                _mountNote = _mountable.MountNote(slot.SlotId, target.Unit);
                MediaChanged?.Invoke(slot.SlotId, target.Unit, path, readOnly, MountedDeviceType(slot.SlotId, target.Unit), MountedDriveModel(slot.SlotId, target.Unit));
            }
            else
            {
                _mountNote = RefusedMountNote(slot, target.Unit, path, deviceType);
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
            // On a SCSI target the kind chosen on the row decides which folder and which files it
            // offers. The row's choices are read once, here: the picker does not block this window,
            // and a kind changed meanwhile must not be used for a file listed for another.
            string? deviceType = ChosenDeviceType(slot, target);
            string? driveModel = ChosenDriveModel(slot, target);
            MediaPickRequest request = MediaPickRequest.ForSlot(_mountable, slot, target.Unit, deviceType);
            MediaPickerWindow picker = MediaPickerWindow.ForMachine(_mountable.GetType(), request);
            IStorageMountable mountable = _mountable;
            picker.Picked += path =>
            {
                bool ro = readOnly.IsChecked ?? false;
                // A zip or a gzip is opened into a mountable image first; a plain file comes back as it is.
                string toMount = picker.Service.PrepareForMount(path, request.CategoryOf(path), ro);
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
                    _mountNote = RefusedMountNote(slot, target.Unit, toMount, deviceType);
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
        private bool RunMount(System.Func<bool> mutation) => MachineChange.Run(_invoke, mutation);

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
        /// A row with a "New disk" button: its slot and its read-only checkbox, whose <c>Tag</c> is the row's slot and unit.
        /// </summary>
        private readonly struct NewDiskRow
        {
            /// <summary>
            /// The slot.
            /// </summary>
            public readonly StorageSlotDescriptor Slot;

            /// <summary>
            /// The row's read-only checkbox.
            /// </summary>
            public readonly CheckBox ReadOnly;

            /// <summary>
            /// Creates the row.
            /// </summary>
            /// <param name="slot">
            /// The slot.
            /// </param>
            /// <param name="readOnly">
            /// The row's read-only checkbox.
            /// </param>
            public NewDiskRow(StorageSlotDescriptor slot, CheckBox readOnly)
            {
                Slot = slot;
                ReadOnly = readOnly;
            }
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
