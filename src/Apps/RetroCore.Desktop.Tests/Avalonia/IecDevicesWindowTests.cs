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
        private sealed class ThreeDevices : IIecBusMachine
        {
            private readonly IecDeviceSlotInfo[] _devices =
            {
                Device(4, IecDeviceFactory.KindPrinterMps803),
                Device(8, IecDeviceFactory.Kind1541),
                Device(12, IecDeviceFactory.KindCmdHd),
            };

            public IReadOnlyList<IecDeviceKindInfo> AvailableIecKinds => IecDeviceFactory.Catalogue;

            public IReadOnlyList<IecDeviceSlotInfo> IecDevices => _devices;

            public bool AttachIecDevice(int deviceNumber, string kindId) => false;

            public List<int> Detached { get; } = new List<int>();

            public bool Allows { get; set; }

            public bool DetachIecDevice(int deviceNumber)
            {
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
