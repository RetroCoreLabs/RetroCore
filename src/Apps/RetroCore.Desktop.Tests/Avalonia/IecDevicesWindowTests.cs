//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using NUnit.Framework;
using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Storage;
using RetroCore.Desktop.Controls;
using RetroCore.Devices.IEC;
using RetroCore.Devices.IEC.Lle;
using RetroCore.Hosting.Machines.Config;
using RetroCore.Machines.C64;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>What the IEC devices window shows for each device on the bus.</summary>
    [TestFixture]
    [NonParallelizable]
    public class IecDevicesWindowTests
    {
        /// <summary>
        /// A CMD HD on number 12 is a drive, but no storage place goes with that number: no Mount button,
        /// the numbers that have one, and no word of printer output. The 1541 has a Mount button, the
        /// printer has none.
        /// </summary>
        [AvaloniaTest]
        public void ACmdHd_AboveNumber11_IsADrive_WithNothingToMount()
        {
            IecDevicesWindow window = new IecDevicesWindow(new ThreeDevices());
            try
            {
                window.Show();
                window.UpdateLayout();

                List<string> texts = new List<string>();
                int mountButtons = 0;
                using (IEnumerator<Visual> all = global::Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).GetEnumerator())
                {
                    while (all.MoveNext())
                    {
                        if (all.Current is TextBlock text && text.Text != null) texts.Add(text.Text);
                        if (all.Current is Button button && button.IsVisible && Equals(button.Content, "Mount image…")) mountButtons++;
                    }
                }

                int hardDrive = texts.IndexOf("CMD HD hard drive (real boot ROM)");
                Assert.That(hardDrive, Is.GreaterThan(0), string.Join(" | ", texts));
                Assert.That(texts[hardDrive - 1], Is.EqualTo("#12"));
                Assert.That(texts[hardDrive + 1], Is.EqualTo("no disk file on this number; attach the drive on a number from 8 to 11"));
                int printer = texts.IndexOf("Commodore MPS-803 printer");
                Assert.That(texts[printer + 1], Is.EqualTo("captured output"));
                Assert.That(mountButtons, Is.EqualTo(1), "only the 1541 takes a disk");
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// A CMD HD on number 9 of a real machine: the New disk button offers the sizes of the drive, the new
        /// file is made and put in, the host is told so it can save it, and the front panel presses the
        /// drive's buttons and shows its lamps. The same drive and disk are there after the next start.
        /// </summary>
        [AvaloniaTest]
        public void ACmdHd_GetsANewDisk_ItsButtonsWork_AndBothAreKept()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create("RetroCoreIecWindow");
            string roms = System.IO.Path.Combine(root.Path, "Drives", "CMDHD", "ROMs");
            System.IO.Directory.CreateDirectory(roms);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(roms, "cmd_hd_bootrom_v280.bin"), new byte[CmdHdDrive.RomImageSize]);
            string path = System.IO.Path.Combine(root.Path, "hd.dhd");
            MachineConfigStore store = new MachineConfigStore(root.Path);
            using C64Machine machine = StartC64(store);
            IStorageMountable storage = machine;
            Assert.That(((IIecBusMachine)machine).AttachIecDevice(9, IecDeviceFactory.KindCmdHd), Is.True);

            IecDevicesWindow window = new IecDevicesWindow(machine);
            window.MediaChanged += (slot, unit, file, readOnly) => store.RecordMount(MachineStartSettings.KeyFor(machine, null), slot, unit, file, readOnly);
            try
            {
                window.Show();
                window.UpdateLayout();
                MenuFlyout menu = (MenuFlyout)FindButton(window, "New disk…").Flyout!;
                Assert.That(((MenuItem)menu.Items[0]!).Header, Is.EqualTo("CMD HD-20  (19.1 MB)"));

                window.MakeNewDisk("drive", 1, 9, storage.GetImageSizes("drive", 1)[0], path);
                Assert.That(new System.IO.FileInfo(path).Length, Is.EqualTo(CmdHdDiskImage.BytesOf(CmdHdModel.Hd20)));
                Assert.That(window.FindControl<TextBlock>("Status")!.Text, Is.EqualTo("Mounted hd.dhd into device 9."));
                window.MakeNewDisk("drive", 1, 9, storage.GetImageSizes("drive", 1)[0], path);
                Assert.That(window.FindControl<ErrorStrip>("ErrorPanel")!.Text, Does.Contain("never overwritten"));

                CmdHdDrive drive = (CmdHdDrive)machine.IecBus.FrontPanelOf(9)!;
                window.UpdateLayout();
                Click(window, "SWAP 9");
                Assert.That(drive.Swap9Down, Is.True);
                Assert.That(window.FindControl<TextBlock>("Status")!.Text, Is.EqualTo("Device 9: SWAP 9 pressed."));
                OperatorPanelStrip lamps = FindLamps(window);
                drive.Poke(0x8F00, 0xF7);     // latch bit 3 low: SWAP 9
                window.RefreshLamps();
                Assert.That(lamps.IsLampDrawnLit("swap9lamp"), Is.True);
                Assert.That(lamps.IsLampDrawnLit("swap8lamp"), Is.False);
            }
            finally
            {
                window.Close();
            }
            ((IDisposable)machine).Dispose();
            storage.Unmount("drive", 1);     // lets go of the file, as the end of the program does

            using C64Machine next = StartC64(store);
            Assert.That(((IStorageMountable)next).GetMountInfo("drive", 1)?.Name, Is.EqualTo("hd.dhd"));
            Assert.That(next.IecBus.FrontPanelOf(9), Is.InstanceOf<CmdHdDrive>());
        }

        /// <summary>
        /// Power off and on builds the machine again. The open window then shows the new machine's drives, its
        /// buttons press the new drive and not the one that is gone, and the transport box says how the bus works.
        /// </summary>
        [AvaloniaTest]
        public void ANewMachine_IsShownInTheOpenWindow_AndItsButtonsReachIt()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create("RetroCoreIecWindow");
            string roms = System.IO.Path.Combine(root.Path, "Drives", "CMDHD", "ROMs");
            System.IO.Directory.CreateDirectory(roms);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(roms, "cmd_hd_bootrom_v280.bin"), new byte[CmdHdDrive.RomImageSize]);
            using C64Machine first = new C64Machine();
            using C64Machine second = new C64Machine();
            Assert.That(((IIecBusMachine)first).AttachIecDevice(9, IecDeviceFactory.KindCmdHd), Is.True);
            IecDevicesWindow window = new IecDevicesWindow(first);
            try
            {
                window.Show();
                Assert.That(((IIecBusMachine)second).AttachIecDevice(9, IecDeviceFactory.KindCmdHd), Is.True);
                window.ShowMachine(second);
                window.UpdateLayout();
                ComboBox transport = window.FindControl<ComboBox>("TransportBox")!;
                Assert.That(transport.SelectedIndex, Is.EqualTo(((IIecTransportMachine)second).IecTransportMode == IecTransportMode.BitLevel ? 1 : 0));

                Click(window, "SWAP 9");
                Assert.That(((CmdHdDrive)second.IecBus.FrontPanelOf(9)!).Swap9Down, Is.True, "the drive of the machine that runs");
                Assert.That(((CmdHdDrive)first.IecBus.FrontPanelOf(9)!).Swap9Down, Is.False, "the drive that is gone");
            }
            finally
            {
                window.Close();
            }
        }

        // A C64 with the settings of a store, as both programs start it.
        private static C64Machine StartC64(MachineConfigStore store)
        {
            C64Machine machine = new C64Machine();
            MachineStartSettings settings = new MachineStartSettings(
                new RetroCore.Abstractions.Printing.PrinterSettingsKeeper(),
                new RetroCore.Abstractions.Controllers.ControllerSettingsKeeper())
            {
                Store = store,
            };
            List<string> notes = new List<string>();
            settings.ApplyToAttached(machine, null, notes);
            Assert.That(notes, Is.Empty);
            return machine;
        }

        private static OperatorPanelStrip FindLamps(Window window)
        {
            using IEnumerator<Visual> all = global::Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).GetEnumerator();
            while (all.MoveNext())
            {
                if (all.Current is OperatorPanelStrip strip && strip.LampCount > 0) return strip;
            }
            throw new AssertionException("There are no lamps.");
        }

        /// <summary>
        /// Detach asks first. Keep changes nothing; Detach does it, and when the machine refuses the
        /// red strip says so, in the theme's error colours and not in the status line.
        /// </summary>
        [AvaloniaTest]
        public void Detach_AsksFirst_AndAnErrorStandsOut()
        {
            ThreeDevices machine = new ThreeDevices();
            IecDevicesWindow window = new IecDevicesWindow(machine);
            try
            {
                window.Show();
                window.UpdateLayout();
                ErrorStrip panel = window.FindControl<ErrorStrip>("ErrorPanel")!;

                Click(window, "Detach");
                Assert.That(Dialogs.Open, Has.Count.EqualTo(1));
                Assert.That(machine.Detached, Is.Empty);
                Dialogs.Open[0].Press("Keep");
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.That(machine.Detached, Is.Empty);

                Click(window, "Detach");
                Dialogs.Open[0].Press("Detach");
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.That(machine.Detached, Is.EqualTo(new[] { 4 }));
                Assert.That(panel.IsVisible, Is.True);
                Assert.That(panel.Text, Is.EqualTo("Could not detach device 4."));
                Assert.That(panel.TextBrush, Is.EqualTo(RetroCore.Desktop.Themes.ThemeBrushes.Get("ErrorPanelTextBrush", default)));

                machine.Allows = true;
                Click(window, "Detach");
                Dialogs.Open[0].Press("Detach");
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.That(panel.IsVisible, Is.False, "the error is over");
                Assert.That(window.FindControl<TextBlock>("Status")!.Text, Is.EqualTo("Detached device 4."));
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// Everything the window changes in the machine is changed through the engine, not beside the
        /// running machine.
        /// </summary>
        [AvaloniaTest]
        public void EveryChange_GoesThroughTheEngine()
        {
            ThreeDevices machine = new ThreeDevices { Allows = true };
            IecDevicesWindow window = new IecDevicesWindow(machine, change =>
            {
                machine.InEngine = true;
                change();
                machine.InEngine = false;
            });
            try
            {
                window.Show();
                window.UpdateLayout();

                window.MountInto("drive", 0, 8, "game.d64", isFolder: false);
                window.MountInto("drive", 0, 8, "folder", isFolder: true);
                Click(window, "Attach");
                Click(window, "Detach");
                Dialogs.Open[0].Press("Detach");
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                window.FindControl<ComboBox>("TransportBox")!.SelectedIndex = 1;

                Assert.That(machine.Changes, Is.EqualTo(new[] { "mount game.d64", "mount folder", "attach", "detach", "transport" }));
                Assert.That(machine.ChangedOutsideTheEngine, Is.Empty);
            }
            finally
            {
                window.Close();
            }
        }

        // Clicks the first button with these words.
        private static void Click(Window window, string words)
        {
            FindButton(window, words).RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }

        private static Button FindButton(Window window, string words)
        {
            using IEnumerator<Visual> all = global::Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).GetEnumerator();
            while (all.MoveNext())
            {
                if (all.Current is Button button && button.IsVisible && Equals(button.Content, words))
                {
                    return button;
                }
            }
            throw new AssertionException("There is no button '" + words + "'.");
        }

        // A machine with a printer, a 1541 and a CMD HD on its serial bus.
        private sealed class ThreeDevices : IIecBusMachine, IIecTransportMachine, IStorageMountable
        {
            private readonly IecDeviceSlotInfo[] _devices =
            {
                Device(4, IecDeviceFactory.KindPrinterMps803),
                Device(8, IecDeviceFactory.Kind1541),
                Device(12, IecDeviceFactory.KindCmdHd),
            };

            public IReadOnlyList<IecDeviceKindInfo> AvailableIecKinds => IecDeviceFactory.Catalogue;

            public IReadOnlyList<IecDeviceSlotInfo> IecDevices => _devices;

            public bool InEngine { get; set; }

            public List<string> Changes { get; } = new List<string>();

            public List<string> ChangedOutsideTheEngine { get; } = new List<string>();

            public bool SupportsFastKernalTrap => true;

            public IecTransportMode IecTransportMode
            {
                get => IecTransportMode.FastKernalTrap;
                set => Note("transport");
            }

            public bool AttachIecDevice(int deviceNumber, string kindId)
            {
                Note("attach");
                return false;
            }

            public IReadOnlyList<StorageSlotDescriptor> GetStorageSlots() => System.Array.Empty<StorageSlotDescriptor>();

            public bool Mount(string slotId, int unit, System.IO.Stream image, string name, bool readOnly) => false;

            public bool MountFile(string slotId, int unit, string path, bool readOnly)
            {
                Note("mount " + path);
                return true;
            }

            public bool Unmount(string slotId, int unit) => false;

            public bool IsMounted(string slotId, int unit) => false;

            public MountedMediaInfo? GetMountInfo(string slotId, int unit) => null;

            public int AutoMount(string mediaDirectory) => 0;

            private void Note(string change)
            {
                Changes.Add(change);
                if (!InEngine) ChangedOutsideTheEngine.Add(change);
            }

            public List<int> Detached { get; } = new List<int>();

            public bool Allows { get; set; }

            public bool DetachIecDevice(int deviceNumber)
            {
                Note("detach");
                Detached.Add(deviceNumber);
                return Allows;
            }

            private static IecDeviceSlotInfo Device(int number, string kind)
            {
                Assert.That(IecDeviceFactory.TryGetKind(kind, out IecDeviceKindInfo? info), Is.True);
                return new IecDeviceSlotInfo(number, kind, info!.DisplayName);
            }
        }
    }
}
