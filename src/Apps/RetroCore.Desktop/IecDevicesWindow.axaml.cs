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
using RetroCore.Abstractions.Storage;
using RetroCore.Desktop.Controls;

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

        private readonly IIecBusMachine? _iec;
        private readonly IStorageMountable? _mountable;
        private readonly IIecTransportMachine? _transport;
        private readonly IStorageChangeNotifier? _notifier;

        // Named controls from the XAML (resolved after the loader runs).
        private ComboBox _transportBox = null!;
        private TextBlock _transportFixed = null!;
        private StackPanel _transportRow = null!;
        // The address is a dropdown, not a text box: each kind allows only a small fixed range
        // (a drive 8-11, a printer 4-7, per IecDeviceFactory), so typing a number could only ever add a wrong one.
        private ComboBox _deviceInput = null!;
        private ComboBox _kindBox = null!;
        private ItemsControl _deviceList = null!;
        private TextBlock _status = null!;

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
            _deviceList = this.FindControl<ItemsControl>("DeviceList")!;
            _status = this.FindControl<TextBlock>("Status")!;
            this.FindControl<Button>("AttachButton")!.Click += OnAttachClicked;
        }

        /// <summary>Builds the IEC devices window for the given machine.</summary>
        /// <param name="machine">The attached machine (expected to implement <see cref="IIecBusMachine"/>), or <c>null</c>.</param>
        public IecDevicesWindow(object? machine)
            : this()
        {
            _iec = machine as IIecBusMachine;
            _mountable = machine as IStorageMountable;
            _transport = machine as IIecTransportMachine;
            _notifier = machine as IStorageChangeNotifier;

            BuildTransport();
            BuildKinds();
            BuildRows();

            if (_notifier != null)
            {
                _notifier.StorageChanged += OnMachineStorageChanged;
                Closed += (_, _) => _notifier.StorageChanged -= OnMachineStorageChanged;
            }
        }

        // ── Transport ──

        private void BuildTransport()
        {
            if (_transport == null)
            {
                _transportRow.IsVisible = false;
                return;
            }
            _transportRow.IsVisible = true;

            if (!_transport.SupportsFastKernalTrap)
            {
                // Bit-level only (e.g. the Commodore LCD has no KERNAL LOAD trap).
                _transportBox.IsVisible = false;
                _transportFixed.IsVisible = true;
                _transportFixed.Text = "Bit-level (authentic) — this machine has no KERNAL LOAD trap.";
                return;
            }

            _transportBox.Items.Add("Fast — KERNAL trap (default)");
            _transportBox.Items.Add("Bit-level — authentic serial bus");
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
            _transport.IecTransportMode = mode;
            _status.Text = mode == IecTransportMode.BitLevel
                ? "IEC transport set to bit-level (authentic — slower, cycle-accurate)."
                : "IEC transport set to fast (KERNAL LOAD trap).";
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
            if (_iec == null)
            {
                _deviceList.ItemsSource = null;
                _status.Text = "The current machine has no IEC serial bus.";
                return;
            }

            string? diskSlot = FindDiskSlotId();
            IReadOnlyList<IecDeviceSlotInfo> devices = _iec.IecDevices;
            List<IecRow> rows = new List<IecRow>(devices.Count);
            for (int i = 0; i < devices.Count; i++)
            {
                rows.Add(BuildRow(devices[i], diskSlot));
            }
            _deviceList.ItemsSource = rows;
        }

        private IecRow BuildRow(IecDeviceSlotInfo dev, string? diskSlot)
        {
            bool isDrive = dev.DeviceNumber >= 8 && dev.DeviceNumber <= 11;
            int unit = dev.DeviceNumber - 8;

            bool mounted = false;
            string mediaText = isDrive ? "(empty)" : "captured output";
            if (isDrive && diskSlot != null && _mountable != null)
            {
                MountedMediaInfo? info = _mountable.GetMountInfo(diskSlot, unit);
                mounted = info.HasValue;
                mediaText = mounted ? info!.Value.Name : "(empty)";
            }

            // The device KIND decides the mount action: a directory-floppy mounts a host folder,
            // a 1541 / 1571 / 1581 mounts a disk image. Look the kind up in the catalogue so the
            // Mount button opens the right picker directly — no disk-vs-folder menu.
            IecDeviceKindInfo? kind = FindKind(dev.KindId);
            bool mountsFolder = kind != null && kind.SupportsFolderMount;
            string[] extensions = kind != null ? kind.FileExtensions : System.Array.Empty<string>();

            return new IecRow
            {
                Address = "#" + dev.DeviceNumber,
                KindName = dev.DisplayName,
                MediaText = mediaText,
                IsDrive = isDrive,
                IsMounted = mounted,
                MountsFolder = mountsFolder,
                FileExtensions = extensions,
                MountLabel = mounted ? "Change…" : (mountsFolder ? "Mount folder…" : "Mount image…"),
                DeviceNumber = dev.DeviceNumber,
                SlotId = diskSlot,
                Unit = unit,
            };
        }

        /// <summary>Finds a catalogue kind by id, or <c>null</c> when the machine has no IEC bus / no match.</summary>
        /// <param name="kindId">The kind id to look up.</param>
        /// <returns>The matching <see cref="IecDeviceKindInfo"/>, or <c>null</c>.</returns>
        private IecDeviceKindInfo? FindKind(string kindId)
        {
            if (_iec == null)
            {
                return null;
            }
            IReadOnlyList<IecDeviceKindInfo> kinds = _iec.AvailableIecKinds;
            for (int i = 0; i < kinds.Count; i++)
            {
                if (string.Equals(kinds[i].KindId, kindId, System.StringComparison.Ordinal))
                {
                    return kinds[i];
                }
            }
            return null;
        }

        private string? FindDiskSlotId()
        {
            if (_mountable == null)
            {
                return null;
            }
            IReadOnlyList<StorageSlotDescriptor> slots = _mountable.GetStorageSlots();
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].MediaCategory == MachineMediaType.Disks)
                {
                    return slots[i].SlotId;
                }
            }
            return null;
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
                _status.Text = "Choose a device address — " + FormatAddressRange(item.Kind) + " for " + item.Kind.DisplayName + ".";
                return;
            }
            if (!item.Kind.AllowsAddress(dev))
            {
                _status.Text = "Device " + dev + " is not valid for " + item.Kind.DisplayName + " — valid " + FormatAddressRange(item.Kind) + ".";
                return;
            }
            bool attached;
            try
            {
                attached = _iec.AttachIecDevice(dev, item.Kind.KindId);
            }
            catch (System.IO.FileNotFoundException ex)
            {
                // The kind needs a ROM that is not installed (the genuine-ROM 1571). Nothing on
                // the bus was changed; the message names the folder and the file names.
                _status.Text = "Could not attach " + item.Kind.DisplayName + " at device " + dev + ". " + ex.Message;
                return;
            }
            if (attached)
            {
                _status.Text = "Attached " + item.Kind.DisplayName + " at device " + dev + ".";
                BuildRows();
            }
            else
            {
                _status.Text = "Could not attach " + item.Kind.DisplayName + " at device " + dev + " — this kind is not supported on this machine's IEC bus.";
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

        private void OnDetachClicked(object? sender, RoutedEventArgs e)
        {
            IecRow? row = RowOf(sender);
            if (_iec != null && row != null)
            {
                if (_iec.DetachIecDevice(row.DeviceNumber))
                {
                    _status.Text = "Detached device " + row.DeviceNumber + ".";
                    BuildRows();
                }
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
                if (_mountable.MountFile(row.SlotId, row.Unit, folderPath, false))
                {
                    MediaChanged?.Invoke(row.SlotId, row.Unit, folderPath, false);
                    _status.Text = "Mounted folder " + System.IO.Path.GetFileName(folderPath.TrimEnd(System.IO.Path.DirectorySeparatorChar))
                        + " into device " + row.DeviceNumber + ".";
                }
                BuildRows();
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
            if (_mountable.MountFile(row.SlotId, row.Unit, imagePath, false))
            {
                MediaChanged?.Invoke(row.SlotId, row.Unit, imagePath, false);
                _status.Text = "Mounted " + System.IO.Path.GetFileName(imagePath) + " into device " + row.DeviceNumber + ".";
            }
            BuildRows();
        }

        private void OnEjectClicked(object? sender, RoutedEventArgs e)
        {
            IecRow? row = RowOf(sender);
            if (_mountable != null && row?.SlotId != null)
            {
                if (_mountable.Unmount(row.SlotId, row.Unit))
                {
                    MediaChanged?.Invoke(row.SlotId, row.Unit, null, false);
                    _status.Text = "Ejected device " + row.DeviceNumber + ".";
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

            /// <summary>The mounted media name, or "(empty)" / "captured output".</summary>
            public string MediaText { get; init; } = string.Empty;

            /// <summary>True for a disk drive (devices 8-11) — shows the mount controls.</summary>
            public bool IsDrive { get; init; }

            /// <summary>True when the drive currently has media — shows the Eject button.</summary>
            public bool IsMounted { get; init; }

            /// <summary>True when this drive's kind mounts a host folder (directory-floppy) instead of a disk image.</summary>
            public bool MountsFolder { get; init; }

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
