//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.OperatorPanel;
using RetroCore.Abstractions.Storage;
using RetroCore.Desktop.Controls;
using RetroCore.Machines.Base;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// Populates a Commodore machine's IEC serial bus: choose a device kind per bus address, attach or
    /// detach it, mount a disk image or a host folder into an attached drive, and pick the IEC transport
    /// (fast KERNAL trap vs authentic bit-level serial bus). The visual tree lives in
    /// <c>IecDevicesWindow.axaml</c> (theme-driven via DynamicResource); this code-behind wires the
    /// handlers, the pickers and the device-row rebuild.
    /// </summary>
    /// <remarks>
    /// Bound to <see cref="IIecBusMachine"/> (kind-per-address), the machine's <see cref="IStorageMountable"/>
    /// (disk mounting) and <see cref="IIecTransportMachine"/> (transport mode); it auto-refreshes on
    /// <see cref="IStorageChangeNotifier.StorageChanged"/>. A machine with no IEC bus shows a note.
    /// </remarks>
    public partial class IecDevicesWindow : Window
    {
        // Picker extensions used when a drive kind advertises none of its own.
        private static readonly string[] DefaultImageExtensions = { ".d64", ".d71", ".d81" };

        // The machine shown, by what the window needs of it; ShowMachine sets them.
        private IIecBusMachine? _iec;
        private IStorageMountable? _mountable;
        private IIecTransportMachine? _transport;
        private IStorageChangeNotifier? _notifier;

        // The lamps of the drives with a front panel, and the timer that draws them again.
        private readonly List<OperatorPanelStrip> _lampStrips = new List<OperatorPanelStrip>();
        private readonly DispatcherTimer _lampTimer = new DispatcherTimer { Interval = System.TimeSpan.FromMilliseconds(LampRefreshMilliseconds) };

        // Fast enough to see the ACTIVITY lamp flicker.
        private const int LampRefreshMilliseconds = 100;

        // The engine's Invoke: every change to the machine goes through it (MachineChange).
        private readonly System.Action<System.Action>? _invoke;

        // Named controls from the XAML (resolved after the loader runs).
        private ComboBox _transportBox = null!;
        private TextBlock _transportFixed = null!;
        private StackPanel _transportRow = null!;
        // The address is a dropdown, not a text box: each kind allows only a small fixed range
        // (a disk drive 8-11, a CMD HD 8-30, a printer 4-7, per IecDeviceFactory), so typing a number could only ever add a wrong one.
        private ComboBox _deviceInput = null!;
        private ComboBox _kindBox = null!;
        private ItemsControl _deviceList = null!;
        private TextBlock _status = null!;
        private ErrorStrip _errorPanel = null!;

        /// <summary>Raised after a disk is mounted/ejected here so the host can persist it (mirrors the Storage window).</summary>
        /// <param name="slotId">The storage slot id.</param>
        /// <param name="unit">The unit within the slot.</param>
        /// <param name="path">The mounted image path, or <c>null</c> when ejected.</param>
        /// <param name="readOnly">Whether the image was mounted read-only.</param>
        public delegate void StorageMediaChanged(string slotId, int unit, string? path, bool readOnly);

        /// <summary>Invoked after each mount/eject so the host can persist the new state.</summary>
        public event StorageMediaChanged? MediaChanged;

        /// <summary>Designer / XAML constructor.</summary>
        public IecDevicesWindow()
        {
            AvaloniaXamlLoader.Load(this);
            _transportBox = this.FindControl<ComboBox>("TransportBox")!;
            _transportFixed = this.FindControl<TextBlock>("TransportFixed")!;
            _transportRow = this.FindControl<StackPanel>("TransportRow")!;
            _deviceInput = this.FindControl<ComboBox>("DeviceInput")!;
            _kindBox = this.FindControl<ComboBox>("KindBox")!;
            _kindBox.SelectionChanged += OnKindChanged;
            _transportBox.Items.Add("Fast — KERNAL trap (default)");
            _transportBox.Items.Add("Bit-level — authentic serial bus");
            _deviceList = this.FindControl<ItemsControl>("DeviceList")!;
            _status = this.FindControl<TextBlock>("Status")!;
            _errorPanel = this.FindControl<ErrorStrip>("ErrorPanel")!;
            this.FindControl<Button>("AttachButton")!.Click += OnAttachClicked;
        }

        /// <summary>Builds the IEC devices window for the given machine.</summary>
        /// <param name="machine">The attached machine (expected to implement <see cref="IIecBusMachine"/>), or <c>null</c>.</param>
        /// <param name="invoke">The engine's Invoke, which makes a change on the machine's thread; <c>null</c> when no engine runs the machine.</param>
        public IecDevicesWindow(object? machine, System.Action<System.Action>? invoke = null)
            : this()
        {
            _invoke = invoke;
            _lampTimer.Tick += (_, _) => RefreshLamps();
            Closed += (_, _) => LetGoOfMachine();
            ShowMachine(machine);
        }

        /// <summary>The machine whose devices are shown, or <c>null</c>.</summary>
        public object? ShownMachine { get; private set; }

        /// <summary>
        /// Shows another machine. Power off, power on and a changed setup build the machine again, and the
        /// buttons of an open window must reach the drives of the one that runs.
        /// </summary>
        /// <param name="machine">The machine now attached, or <c>null</c>.</param>
        public void ShowMachine(object? machine)
        {
            LetGoOfMachine();
            ShownMachine = machine;
            _iec = machine as IIecBusMachine;
            _mountable = machine as IStorageMountable;
            _transport = machine as IIecTransportMachine;
            _notifier = machine as IStorageChangeNotifier;
            if (_notifier != null)
            {
                _notifier.StorageChanged += OnMachineStorageChanged;
            }

            _status.Text = string.Empty;
            _errorPanel.Clear();
            BuildKinds();
            BuildRows();
        }

        private void LetGoOfMachine()
        {
            _lampTimer.Stop();
            if (_notifier != null)
            {
                _notifier.StorageChanged -= OnMachineStorageChanged;
                _notifier = null;
            }
        }

        // ── What the user is told ──

        // Something went well: the line at the bottom, and an error that stood there is over.
        private void ShowStatus(string text)
        {
            _status.Text = text;
            _errorPanel.Clear();
        }

        // Something went wrong: the red strip at the top, never the status line.
        private void ShowError(string text)
        {
            _status.Text = string.Empty;
            _errorPanel.Show(text);
        }

        // ── Transport ──

        // Shows the way the bus works now. Attaching a drive with its real ROM changes it, so this runs with every change of the rows.
        private void ShowTransport()
        {
            _transportBox.SelectionChanged -= OnTransportChanged;
            if (_transport == null)
            {
                _transportRow.IsVisible = false;
                return;
            }
            _transportRow.IsVisible = true;

            _transportBox.IsVisible = _transport.SupportsFastKernalTrap;
            _transportFixed.IsVisible = !_transport.SupportsFastKernalTrap;
            if (!_transport.SupportsFastKernalTrap)
            {
                // Bit-level only (e.g. the Commodore LCD has no KERNAL LOAD trap).
                _transportFixed.Text = "Bit-level (authentic) — this machine has no KERNAL LOAD trap.";
                return;
            }

            _transportBox.SelectedIndex = _transport.IecTransportMode == IecTransportMode.BitLevel ? 1 : 0;
            _transportBox.SelectionChanged += OnTransportChanged;
        }

        private void OnTransportChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (_transport == null)
            {
                return;
            }
            IecTransportMode mode = _transportBox.SelectedIndex == 1 ? IecTransportMode.BitLevel : IecTransportMode.FastKernalTrap;
            MachineChange.Run(_invoke, () =>
            {
                _transport.IecTransportMode = mode;
                return true;
            });
            ShowStatus(mode == IecTransportMode.BitLevel
                ? "IEC transport set to bit-level (authentic — slower, cycle-accurate)."
                : "IEC transport set to fast (KERNAL LOAD trap).");
        }

        // ── Kinds + rows ──

        private void BuildKinds()
        {
            _kindBox.Items.Clear();
            if (_iec == null)
            {
                return;
            }
            IReadOnlyList<IecDeviceKindInfo> kinds = _iec.AvailableIecKinds;
            for (int i = 0; i < kinds.Count; i++)
            {
                _kindBox.Items.Add(new KindItem(kinds[i]));
            }
            if (kinds.Count > 0)
            {
                _kindBox.SelectedIndex = 0;
            }
        }

        /// <summary>Refills the address dropdown with the addresses the newly chosen kind allows.</summary>
        /// <param name="sender">The kind dropdown.</param>
        /// <param name="e">Not used.</param>
        private void OnKindChanged(object? sender, SelectionChangedEventArgs e)
        {
            FillAddresses(_kindBox.SelectedItem is KindItem item ? item.Kind : null);
        }

        /// <summary>
        /// Puts every address <paramref name="kind"/> allows into the address dropdown, keeping the
        /// address that was chosen when the new kind allows it too, and the kind's first one otherwise.
        /// </summary>
        /// <param name="kind">The chosen kind, or <c>null</c> when none is chosen.</param>
        private void FillAddresses(IecDeviceKindInfo? kind)
        {
            int previous = _deviceInput.SelectedItem is int chosen ? chosen : -1;
            _deviceInput.Items.Clear();
            if (kind == null)
            {
                return;
            }
            int select = 0;
            for (int address = kind.MinAddress; address <= kind.MaxAddress; address++)
            {
                if (address == previous)
                {
                    select = address - kind.MinAddress;
                }
                _deviceInput.Items.Add(address);
            }
            _deviceInput.SelectedIndex = _deviceInput.Items.Count > 0 ? select : -1;
        }

        private void BuildRows()
        {
            ShowTransport();
            if (_iec == null)
            {
                _deviceList.ItemsSource = null;
                _status.Text = "The current machine has no IEC serial bus.";
                return;
            }

            _lampStrips.Clear();
            IReadOnlyList<IecDeviceSlotInfo> devices = _iec.IecDevices;
            List<IecRow> rows = new List<IecRow>(devices.Count);
            for (int i = 0; i < devices.Count; i++)
            {
                rows.Add(BuildRow(devices[i]));
            }
            _deviceList.ItemsSource = rows;
            _lampTimer.IsEnabled = _lampStrips.Count > 0;
        }

        /// <summary>Draws the lamps of the drives' front panels as they are now; the window's timer calls it.</summary>
        public void RefreshLamps()
        {
            for (int i = 0; i < _lampStrips.Count; i++)
            {
                _lampStrips[i].RefreshLamps();
            }
        }

        // The buttons in one row and the lamps in the next, with a line about the number the drive answers as.
        private StackPanel BuildFrontPanel(int device, IIecFrontPanel panel)
        {
            OperatorPanelStrip buttons = new OperatorPanelStrip();
            buttons.ShowDevice(panel.FrontPanel, lamps: false);
            buttons.KeyClicked += (key, _) => PressButton(device, key);
            OperatorPanelStrip lamps = new OperatorPanelStrip();
            lamps.ShowDevice(panel.FrontPanel, lamps: true);
            _lampStrips.Add(lamps);
            TextBlock note = UiParts.Caption("The drive answers on the bus with the number kept on its own disk: 30 until its system is on it, "
                + "then 12, until its program HD-TOOLS sets another one. A SWAP button makes it 8 or 9.");
            note.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
            return new StackPanel { Spacing = 6, Children = { buttons, lamps, note } };
        }

        /// <summary>Presses a button on the front of a drive, as <c>machine.iec.press</c> does.</summary>
        /// <param name="device">The number the drive is attached on.</param>
        /// <param name="key">The button.</param>
        public void PressButton(int device, OperatorKey key)
        {
            string answer = string.Empty;
            MachineChange.Run(_invoke, () =>
            {
                answer = key.Press(null);
                return true;
            });
            ShowStatus("Device " + device + ": " + answer);
        }

        private IecRow BuildRow(IecDeviceSlotInfo dev)
        {
            IecDeviceMedia media = IecDeviceMedia.Of(_iec!, _mountable, dev);
            IecDeviceKindInfo? kind = media.Kind;

            // The kind decides the mount action too: a directory-floppy mounts a host folder,
            // a 1541 / 1571 / 1581 mounts a disk image. So the Mount button opens the right picker
            // directly — no disk-vs-folder menu.
            bool mountsFolder = kind != null && kind.SupportsFolderMount;
            string[] extensions = kind != null ? kind.FileExtensions : System.Array.Empty<string>();
            IReadOnlyList<StorageImageSize> sizes = _mountable != null && media.TakesDisk && media.SlotId != null
                ? _mountable.GetImageSizes(media.SlotId, media.Unit)
                : System.Array.Empty<StorageImageSize>();
            IIecFrontPanel? panel = _iec is MachineBase machine ? IecDeviceCard.FrontPanel(machine, dev.DeviceNumber) : null;

            return new IecRow
            {
                NewDiskMenu = sizes.Count > 0
                    ? NewDiskMenu.Build(sizes, size => OnNewDiskSizeChosen(media.SlotId!, media.Unit, dev.DeviceNumber, size))
                    : null,
                FrontPanel = panel != null ? BuildFrontPanel(dev.DeviceNumber, panel) : null,
                Address = "#" + dev.DeviceNumber,
                KindName = dev.DisplayName,
                MediaText = media.Text,
                TakesDisk = media.TakesDisk,
                IsMounted = media.IsMounted,
                MountsFolder = mountsFolder,
                FileExtensions = extensions,
                MountLabel = media.IsMounted ? "Change…" : (mountsFolder ? "Mount folder…" : "Mount image…"),
                DeviceNumber = dev.DeviceNumber,
                SlotId = media.SlotId,
                Unit = media.Unit,
            };
        }

        // ── Attach / detach ──

        private void OnAttachClicked(object? sender, RoutedEventArgs e)
        {
            if (_iec == null || _kindBox.SelectedItem is not KindItem item)
            {
                return;
            }
            if (_deviceInput.SelectedItem is not int dev)
            {
                ShowError("Choose a device address — " + FormatAddressRange(item.Kind) + " for " + item.Kind.DisplayName + ".");
                return;
            }
            if (!item.Kind.AllowsAddress(dev))
            {
                ShowError("Device " + dev + " is not valid for " + item.Kind.DisplayName + " — valid " + FormatAddressRange(item.Kind) + ".");
                return;
            }
            bool attached;
            try
            {
                attached = MachineChange.Run(_invoke, () => _iec.AttachIecDevice(dev, item.Kind.KindId));
            }
            catch (System.IO.FileNotFoundException ex)
            {
                // The kind needs a ROM that is not installed (the genuine-ROM 1571). Nothing on
                // the bus was changed; the message names the folder and the file names.
                ShowError("Could not attach " + item.Kind.DisplayName + " at device " + dev + ". " + ex.Message);
                return;
            }
            if (attached)
            {
                ShowStatus("Attached " + item.Kind.DisplayName + " at device " + dev + ".");
                BuildRows();
            }
            else
            {
                ShowError("Could not attach " + item.Kind.DisplayName + " at device " + dev + " — this kind is not supported on this machine's IEC bus.");
            }
        }

        private static string FormatAddressRange(IecDeviceKindInfo kind)
        {
            if (kind.MinAddress == kind.MaxAddress)
            {
                return "address " + kind.MinAddress;
            }
            return "addresses " + kind.MinAddress + "-" + kind.MaxAddress;
        }

        // Asks first: a program that uses the device loses it at once, and a disk in it comes out.
        private async void OnDetachClicked(object? sender, RoutedEventArgs e)
        {
            IecRow? row = RowOf(sender);
            if (_iec == null || row == null)
            {
                return;
            }
            bool sure = await Dialogs.ConfirmAsync(this, new DialogRequest
            {
                AppName = "RetroCore",
                Kind = DialogKind.Question,
                Heading = "Detach device " + row.DeviceNumber + ", " + row.KindName + "?",
                Text = (row.IsMounted ? "The disk " + row.MediaText + " comes out of it. " : string.Empty)
                    + "A program that calls number " + row.DeviceNumber + " then gets no answer until a device is attached there again.",
                Buttons = new[] { "Detach" },
                Cancel = "Keep",
                Danger = true,
            });
            if (!sure)
            {
                return;
            }
            if (MachineChange.Run(_invoke, () => _iec.DetachIecDevice(row.DeviceNumber)))
            {
                ShowStatus("Detached device " + row.DeviceNumber + ".");
                BuildRows();
            }
            else
            {
                ShowError("Could not detach device " + row.DeviceNumber + ".");
            }
        }

        // ── Mount / eject ──

        /// <summary>
        /// Mounts media into the clicked drive. The device kind decides the picker: a directory-floppy
        /// opens a folder picker, a 1541 / 1571 / 1581 opens a disk-image picker. There is no menu — the
        /// kind is fixed the moment the device was attached.
        /// </summary>
        /// <param name="sender">The clicked Mount button (its DataContext is the row).</param>
        /// <param name="e">The routed-event payload (unused).</param>
        private async void OnMountClicked(object? sender, RoutedEventArgs e)
        {
            IecRow? row = RowOf(sender);
            if (_mountable == null || row?.SlotId == null)
            {
                return;
            }

            if (row.MountsFolder)
            {
                IReadOnlyList<IStorageFolder> pickedFolders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                {
                    Title = "Mount folder as disk into device " + row.DeviceNumber,
                    AllowMultiple = false,
                });
                if (pickedFolders.Count == 0)
                {
                    return;
                }
                string? folderPath = pickedFolders[0].TryGetLocalPath();
                if (string.IsNullOrEmpty(folderPath))
                {
                    return;
                }
                MountInto(row.SlotId, row.Unit, row.DeviceNumber, folderPath, isFolder: true);
                return;
            }

            IReadOnlyList<IStorageFile> pickedFiles = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Mount disk image into device " + row.DeviceNumber,
                AllowMultiple = false,
                FileTypeFilter = FilePickerFilters.Build("Commodore disk images",
                    row.FileExtensions.Length > 0 ? row.FileExtensions : DefaultImageExtensions),
            });
            if (pickedFiles.Count == 0)
            {
                return;
            }
            string? imagePath = pickedFiles[0].TryGetLocalPath();
            if (string.IsNullOrEmpty(imagePath))
            {
                return;
            }
            MountInto(row.SlotId, row.Unit, row.DeviceNumber, imagePath, isFolder: false);
        }

        /// <summary>
        /// Puts a chosen disk image or host folder into a drive and tells the user how it went.
        /// </summary>
        /// <param name="slotId">The drive's storage slot.</param>
        /// <param name="unit">The unit within the slot.</param>
        /// <param name="deviceNumber">The drive's address on the bus, for the message.</param>
        /// <param name="path">The image file or the folder.</param>
        /// <param name="isFolder">Whether <paramref name="path"/> is a folder.</param>
        public void MountInto(string slotId, int unit, int deviceNumber, string path, bool isFolder)
        {
            if (_mountable == null)
            {
                return;
            }
            if (MachineChange.Run(_invoke, () => _mountable.MountFile(slotId, unit, path, false)))
            {
                MediaChanged?.Invoke(slotId, unit, path, false);
                ShowStatus("Mounted " + (isFolder ? "folder " : string.Empty)
                    + System.IO.Path.GetFileName(path.TrimEnd(System.IO.Path.DirectorySeparatorChar)) + " into device " + deviceNumber + ".");
            }
            else
            {
                ShowError("Device " + deviceNumber + " did not take the " + (isFolder ? "folder " : "disk image ") + path + ". "
                    + _mountable.MediaProblem(slotId, unit, path));
            }
            BuildRows();
        }

        // Asks where the new disk goes, then makes it and puts it in.
        private async void OnNewDiskSizeChosen(string slotId, int unit, int deviceNumber, StorageImageSize size)
        {
            string? path = await NewDiskMenu.AskPathAsync(StorageProvider, _mountable!, slotId, "New disk for device " + deviceNumber + ": " + size.DisplayName, size);
            if (path != null)
            {
                MakeNewDisk(slotId, unit, deviceNumber, size, path);
            }
        }

        /// <summary>Makes a new, empty disk file, puts it into a drive and tells the user how it went.</summary>
        /// <param name="slotId">The drive's storage slot.</param>
        /// <param name="unit">The unit within the slot.</param>
        /// <param name="deviceNumber">The drive's address on the bus, for the message.</param>
        /// <param name="size">One of the sizes the drive offers.</param>
        /// <param name="path">The file to make; an existing one is never overwritten.</param>
        public void MakeNewDisk(string slotId, int unit, int deviceNumber, StorageImageSize size, string path)
        {
            if (_mountable == null)
            {
                return;
            }
            string? problem = NewDiskMenu.Create(_mountable, slotId, unit, size, path);
            if (problem != null)
            {
                ShowError(problem);
                return;
            }
            MountInto(slotId, unit, deviceNumber, path, isFolder: false);
        }

        private void OnEjectClicked(object? sender, RoutedEventArgs e)
        {
            IecRow? row = RowOf(sender);
            if (_mountable != null && row?.SlotId != null)
            {
                if (MachineChange.Run(_invoke, () => _mountable.Unmount(row.SlotId, row.Unit)))
                {
                    MediaChanged?.Invoke(row.SlotId, row.Unit, null, false);
                    ShowStatus("Ejected device " + row.DeviceNumber + ".");
                }
                else
                {
                    ShowError("Could not take the disk out of device " + row.DeviceNumber + ".");
                }
                BuildRows();
            }
        }

        // The row model carried on each ItemsControl item's DataContext (inherited by the flyout items).
        private static IecRow? RowOf(object? sender) => (sender as Control)?.DataContext as IecRow;

        private void OnMachineStorageChanged()
        {
            Dispatcher.UIThread.Post(BuildRows);
        }

        /// <summary>Wraps an <see cref="IecDeviceKindInfo"/> for the kind combo box.</summary>
        private sealed class KindItem
        {
            /// <summary>The wrapped kind descriptor.</summary>
            public readonly IecDeviceKindInfo Kind;

            /// <summary>Initializes a new <see cref="KindItem"/>.</summary>
            /// <param name="kind">The kind to wrap.</param>
            public KindItem(IecDeviceKindInfo kind)
            {
                Kind = kind;
            }

            /// <summary>The combo-box label: friendly name plus id.</summary>
            /// <returns>The label.</returns>
            public override string ToString() => Kind.DisplayName + "  (" + Kind.KindId + ")";
        }

        /// <summary>One device row bound by the <c>DeviceList</c> ItemsControl's data template.</summary>
        private sealed class IecRow
        {
            /// <summary>The bus address as "#N".</summary>
            public string Address { get; init; } = string.Empty;

            /// <summary>The device kind display name.</summary>
            public string KindName { get; init; } = string.Empty;

            /// <summary>The mounted disk's name, "(empty)", or in words why there is none.</summary>
            public string MediaText { get; init; } = string.Empty;

            /// <summary>True for a drive a disk can be put into — shows the mount controls.</summary>
            public bool TakesDisk { get; init; }

            /// <summary>True when the drive currently has media — shows the Eject button.</summary>
            public bool IsMounted { get; init; }

            /// <summary>True when this drive's kind mounts a host folder (directory-floppy) instead of a disk image.</summary>
            public bool MountsFolder { get; init; }

            /// <summary>The sizes for a new disk, or <c>null</c> for a drive that offers none.</summary>
            public MenuFlyout? NewDiskMenu { get; init; }

            /// <summary>True when the drive offers sizes for a new disk — shows the New disk button.</summary>
            public bool OffersNewDisk => NewDiskMenu != null;

            /// <summary>The buttons and lamps on the front of the drive, or <c>null</c>.</summary>
            public Control? FrontPanel { get; init; }

            /// <summary>True for a drive with buttons and lamps on its front.</summary>
            public bool HasFrontPanel => FrontPanel != null;

            /// <summary>The disk-image extensions accepted by this drive's kind (for the file picker filter).</summary>
            public string[] FileExtensions { get; init; } = System.Array.Empty<string>();

            /// <summary>The mount button label ("Mount image…" / "Mount folder…" / "Change…").</summary>
            public string MountLabel { get; init; } = "Mount…";

            /// <summary>The IEC device number.</summary>
            public int DeviceNumber { get; init; }

            /// <summary>The storage slot id for a drive, or <c>null</c>.</summary>
            public string? SlotId { get; init; }

            /// <summary>The storage unit for a drive.</summary>
            public int Unit { get; init; }
        }
    }
}
