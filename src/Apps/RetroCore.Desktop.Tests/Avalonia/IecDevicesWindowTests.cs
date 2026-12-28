//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using NUnit.Framework;
using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Storage;
using RetroCore.Desktop.Controls;
using RetroCore.Devices.IEC;
using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>What the IEC devices window shows for each device on the bus.</summary>
    [TestFixture]
    [NonParallelizable]
    public class IecDevicesWindowTests
    {
        /// <summary>
        /// A CMD HD on number 12 is a drive with a disk of its own: no Mount button and no word of
        /// printer output. The 1541 has a Mount button, the printer has none.
        /// </summary>
        [AvaloniaTest]
        public void ACmdHd_IsADrive_WithNothingToMount()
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
                Assert.That(texts[hardDrive + 1], Is.EqualTo("its own hard disk, nothing to mount"));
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
            using IEnumerator<Visual> all = global::Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).GetEnumerator();
            while (all.MoveNext())
            {
                if (all.Current is Button button && Equals(button.Content, words))
                {
                    button.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    return;
                }
            }
            Assert.Fail("There is no button '" + words + "'.");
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
