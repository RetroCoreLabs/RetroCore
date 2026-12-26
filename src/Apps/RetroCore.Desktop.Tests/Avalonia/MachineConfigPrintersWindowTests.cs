//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Machines.Config;
using System;
using System.Collections.Generic;
using System.IO;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using RetroCore.Abstractions.Printing;
using RetroCore.Machines.PCAT;
using RetroCore.Desktop.Controls;
using RetroCore.Desktop.Hosting.Config;
using NUnit.Framework;
using RetroCore.Buses.Isa;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The Printers section of the machine configuration window, on a PC/AT 386 with a parallel
    /// printer card: the port shows its model and outputs, what the user sets is saved with the
    /// machine's settings, and a window opened again from the saved file shows the same settings.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class MachineConfigPrintersWindowTests
    {
        /// <summary>
        /// Ticks both outputs and types a raw file name, saves, writes the settings to disk through
        /// the config service, reads them back with a second service and opens the window again.
        /// </summary>
        [AvaloniaTest]
        public void PrinterSettings_AreSaved_AndShownAgainWhenTheWindowReopens()
        {
            string root = Path.Combine(Path.GetTempPath(), "RetroCorePrinterWindowTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            PcAt386Machine machine = new PcAt386Machine();
            try
            {
                machine.ConfigureFromArgs(new[] { "--isa3=parallel" });
                List<PrinterPortSettings>? saved = null;
                MachineConfigWindow window = Open(machine, null, list => saved = list);
                List<Control> found = Controls(window);

                Assert.That(Find<TextBlock>(found, "printer-parallel1-title").Text, Is.EqualTo("Parallel printer 1 (parallel1)"));
                ComboBox model = Find<ComboBox>(found, "printer-parallel1-model");
                Assert.That(OptionChoiceCombo.ReadValue(model), Is.EqualTo("text"));
                Assert.That(model.IsEnabled, Is.True);
                Assert.That(Find<CheckBox>(found, "printer-parallel1-raw").IsChecked, Is.False);
                Assert.That(Find<CheckBox>(found, "printer-parallel1-pdf").IsChecked, Is.False);
                Assert.That(Find<SelectableTextBlock>(found, "printer-ini-line").Text,
                    Is.EqualTo("machine.print.setup parallel1 model=text raw=off pdf=off"));

                Find<CheckBox>(found, "printer-parallel1-raw").IsChecked = true;
                Find<TextBox>(found, "printer-parallel1-raw-file").Text = "listing.prn";
                Find<CheckBox>(found, "printer-parallel1-pdf").IsChecked = true;
                Assert.That(Find<SelectableTextBlock>(found, "printer-ini-line").Text,
                    Is.EqualTo("machine.print.setup parallel1 model=text raw=listing.prn pdf=on"));
                Click(found, "Save + reboot");

                Assert.That(saved, Is.Not.Null, "Save hands the printer settings to the host");
                MachineConfigKey key = new MachineConfigKey("PCAT", "pcat386");
                RetroCoreConfigService saver = new RetroCoreConfigService(root);
            saver.Machines.SetMachinePrinters(key, saved);
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            Assert.That(saver.Machines.SaveSetup(key, out string? problem), Is.True, problem);
                List<PrinterPortSettings>? read = new RetroCoreConfigService(root).Machines.GetMachinePrinters(key);
                Assert.That(read, Is.Not.Null);
                Assert.That(read!.Count, Is.EqualTo(1));
                Assert.That(read[0].Port, Is.EqualTo("parallel1"));
                Assert.That(read[0].Model, Is.EqualTo("text"));
                Assert.That(read[0].Raw, Is.True);
                Assert.That(read[0].RawFile, Is.EqualTo("listing.prn"));
                Assert.That(read[0].Pdf, Is.True);
                Assert.That(read[0].PdfFolder, Is.EqualTo(""));

                MachineConfigWindow again = Open(machine, read, list => { });
                List<Control> shown = Controls(again);
                Assert.That(Find<CheckBox>(shown, "printer-parallel1-raw").IsChecked, Is.True);
                Assert.That(Find<TextBox>(shown, "printer-parallel1-raw-file").Text, Is.EqualTo("listing.prn"));
                Assert.That(Find<CheckBox>(shown, "printer-parallel1-pdf").IsChecked, Is.True);
                Assert.That(Find<SelectableTextBlock>(shown, "printer-ini-line").Text,
                    Is.EqualTo("machine.print.setup parallel1 model=text raw=listing.prn pdf=on"));
                again.Close();
            }
            finally
            {
                machine.Dispose();
                Directory.Delete(root, true);
            }
        }

        /// <summary>
        /// The ports built 2026-11-17 show in the Printers section of their machine's window: the
        /// TDV-2215 printer line and a PC/AT COM port set to printer are serial cables, so the
        /// model list has no IEC-only model; the Dragon and BBC parallel ports offer the parallel
        /// models. A change shows at once as the port's <c>.ini</c> line, and Save hands it over.
        /// </summary>
        [AvaloniaTest]
        public void NewPorts_ShowInThePrintersSection_WithTheModelsTheirCableTakes()
        {
            PcAt386Machine pcat = new PcAt386Machine();
            try
            {
                pcat.ConfigureFromArgs(new[] { "--tty0=printer" });
                CheckPort(pcat, typeof(PcAt386Machine), "tty0", "Serial printer on COM1 (tty0)", serial: true);
                CheckPort(new RetroCore.Machines.TDV2215.TDV2215Machine(), typeof(RetroCore.Machines.TDV2215.TDV2215Machine),
                    "printer", "Printer line (connector E2) (printer)", serial: true);
                CheckPort(new RetroCore.Machines.Dragon.Dragon64Machine(), typeof(RetroCore.Machines.Dragon.Dragon64Machine),
                    "parallel", "Printer port (Centronics) (parallel)", serial: false);
                CheckPort(new RetroCore.Machines.BBCMicro.BBCMicroMachine("b"), typeof(RetroCore.Machines.BBCMicro.BBCMicroMachine),
                    "parallel", "Printer port (Centronics) (parallel)", serial: false);
            }
            finally
            {
                pcat.Dispose();
            }
        }

        private static void CheckPort(IPrinterPortMachine machine, Type machineType, string port, string title, bool serial)
        {
            List<PrinterPortSettings>? saved = null;
            MachineConfigWindow window = new MachineConfigWindow(machineType, new Dictionary<string, string>(), machineType.Name, null);
            window.AddPrinters(machine, null, list => saved = list);
            window.Show();
            List<Control> found = Controls(window);

            Assert.That(Find<TextBlock>(found, "printer-" + port + "-title").Text, Is.EqualTo(title));
            ComboBox model = Find<ComboBox>(found, "printer-" + port + "-model");
            List<string> values = new List<string>();
            for (int i = 0; i < model.ItemCount; i++)
            {
                values.Add(((OptionChoiceCombo.OptionChoice)model.Items[i]!).Value);
            }
            Assert.That(values, Does.Contain("text").And.Contain("fx80").And.Contain("laserjet2"), machineType.Name);
            Assert.That(values, Does.Not.Contain("mps803"), machineType.Name + ": the MPS-803 is IEC only");
            // The ImageWriter II has a serial cable only (Technical Reference Manual p.191-193).
            Assert.That(values.Contains("imagewriter2"), Is.EqualTo(serial), machineType.Name + ": the ImageWriter II is on serial ports only");

            Find<CheckBox>(found, "printer-" + port + "-pdf").IsChecked = true;
            // One line per port; the PC/AT also lists its parallel card's printer.
            Assert.That(Find<SelectableTextBlock>(found, "printer-ini-line").Text,
                Does.Contain("machine.print.setup " + port + " model=text raw=off pdf=on"));
            Click(found, "Save + reboot");
            Assert.That(saved, Is.Not.Null);
            Assert.That(saved![saved.Count - 1].Port, Is.EqualTo(port));
            Assert.That(saved[saved.Count - 1].Pdf, Is.True);
            Assert.That(machine.PrinterPorts[machine.PrinterPorts.Count - 1].Connection,
                Is.EqualTo(serial ? PrinterConnection.Serial : PrinterConnection.Parallel));
            window.Close();
        }
        private static MachineConfigWindow Open(PcAt386Machine machine, List<PrinterPortSettings>? saved, MachineConfigWindow.PrintersSavedHandler onPrinters)
        {
            MachineConfigWindow window = new MachineConfigWindow(
                typeof(PcAt386Machine), new Dictionary<string, string>(), "PC/AT 386", "pcat386", machine, null, (values, cards) => { });
            window.AddPrinters(machine, saved, onPrinters);
            window.Show();
            return window;
        }

        private static List<Control> Controls(Window window)
        {
            List<Control> found = new List<Control>();
            LogicalTreeSearch.Collect(window, found);
            return found;
        }

        private static T Find<T>(List<Control> found, string name)
            where T : Control
        {
            for (int i = 0; i < found.Count; i++)
            {
                if (found[i] is T match && match.Name == name)
                {
                    return match;
                }
            }
            Assert.Fail("no " + typeof(T).Name + " named " + name + " in the window");
            return null!;
        }

        private static void Click(List<Control> found, string content)
        {
            for (int i = 0; i < found.Count; i++)
            {
                if (found[i] is Button button && (button.Content as string) == content)
                {
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    return;
                }
            }
            Assert.Fail("no button '" + content + "'");
        }
    }
}
