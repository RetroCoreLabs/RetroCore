//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Zilog.SCC.Z8530;
using RetroCore.Devices.IEC;
using RetroCore.Machines.Base;
using RetroCore.Machines.PCAT;
using RetroCore.Desktop.Controls;
using NUnit.Framework;
using RetroCore.Devices.Isa;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// One set of checks, run for every machine with a printer port: the port is listed, the
    /// configuration window offers it with the models its cable takes, its settings go through
    /// Save, the reopened window and the <c>.ini</c> line unchanged, the host's start applies them
    /// (also to a port that comes after the start, as an IEC printer does), and bytes sent through
    /// the machine's own port wiring reach the raw file and the PDF folder.
    /// </summary>
    /// <remarks>
    /// <para>The start is the shared start path's (MachineStartSettings, used by every host): the machine is built,
    /// its options applied, then the shared <see cref="PrinterSettingsKeeper"/> attached, and only
    /// then what the machine's saved state restores (an IEC printer).</para>
    /// <para>The bytes go in at chip level, as each machine's own printer test does: no guest
    /// program runs, so no ROM is needed. For the IEC printer the port end is the printer itself
    /// (<c>IECPrinter.AcceptByte</c> hands each byte straight to it), so the bytes go to it there.</para>
    /// <para>The outputs are written to full paths in the temp folder, never into a machine's home
    /// folder.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class PrinterPortsEveryMachineTests
    {
        // ── Delegates ──

        /// <summary>Builds a machine with no printer settings applied.</summary>
        /// <returns>The machine.</returns>
        public delegate object MachineFactory();

        /// <summary>Applies the machine's options, as the host does before the printer settings.</summary>
        /// <param name="machine">The machine.</param>
        public delegate void MachineStep(object machine);

        /// <summary>Sends bytes through the machine's own printer port wiring.</summary>
        /// <param name="machine">The machine.</param>
        /// <param name="bytes">The bytes.</param>
        public delegate void BytesSender(object machine, byte[] bytes);

        // ── Public methods ──

        /// <summary>
        /// Every machine with a printer port, with the port the checks look at.
        /// </summary>
        /// <returns>The cases.</returns>
        public static IEnumerable<PortCase> Cases()
        {
            return new[]
            {
                new PortCase("PC/AT 386 parallel card", "parallel1", PrinterConnection.Parallel,
                    () => new PcAt386Machine(), m => ((PcAtMachineBase)m).ConfigureFromArgs(new[] { "--isa3=parallel" }), null, SendPcAtParallel),
                new PortCase("PC/AT 386 COM1 set to printer", "tty0", PrinterConnection.Serial,
                    () => new PcAt386Machine(), m => ((PcAtMachineBase)m).ConfigureFromArgs(new[] { "--tty0=printer" }), null, SendPcAtSerial),
                new PortCase("Tiki-100", "centronics", PrinterConnection.Parallel,
                    () => new RetroCore.Machines.Tiki100.Tiki100Machine(), null, null, SendTiki),
                new PortCase("TDV-2215", "printer", PrinterConnection.Serial,
                    () => new RetroCore.Machines.TDV2215.TDV2215Machine(), null, null, SendTdv),
                new PortCase("Dragon 32", "parallel", PrinterConnection.Parallel,
                    () => new RetroCore.Machines.Dragon.Dragon32Machine(), null, null, SendDragon),
                new PortCase("Dragon 64", "parallel", PrinterConnection.Parallel,
                    () => new RetroCore.Machines.Dragon.Dragon64Machine(), null, null, SendDragon),
                new PortCase("BBC Model B", "parallel", PrinterConnection.Parallel,
                    () => new RetroCore.Machines.BBCMicro.BBCMicroMachine("b"), null, null, SendBbc),
                new PortCase("BBC Model B+ 128K", "parallel", PrinterConnection.Parallel,
                    () => new RetroCore.Machines.BBCMicro.BbcModelBPlus128Machine(), null, null, SendBbc),
                new PortCase("BBC Master 128", "parallel", PrinterConnection.Parallel,
                    () => new RetroCore.Machines.BBCMicro.BbcMaster128Machine(), null, null, SendBbc),
                new PortCase("Atari ST", "parallel", PrinterConnection.Parallel,
                    () => new RetroCore.Machines.AtariST.AtariSTMachine(), null, null, SendAtariSt),
                new PortCase("C64 with an MPS-803", "iec4", PrinterConnection.CommodoreIec,
                    () => new RetroCore.Machines.C64.C64Machine(), null, AttachIecPrinter, SendIec),
                new PortCase("C128 with an MPS-803", "iec4", PrinterConnection.CommodoreIec,
                    () => new RetroCore.Machines.C128.C128Machine(), null, AttachIecPrinter, SendIec),
                new PortCase("Commodore LCD with an MPS-803", "iec4", PrinterConnection.CommodoreIec,
                    () => new RetroCore.Machines.CommodoreLCD.CommodoreLcdMachine(), null, AttachIecPrinter, SendIec),
                new PortCase("Sun-2 ttyb", "ttyb", PrinterConnection.Serial,
                    () => new RetroCore.Machines.Sun2.Sun2Machine("120", new byte[0x8000]), TtybPrinter, null,
                    (m, b) => SendScc(((RetroCore.Machines.Sun2.Sun2Machine)m).SccSerial, b)),
                new PortCase("Sun-3 ttyb", "ttyb", PrinterConnection.Serial,
                    () => new RetroCore.Machines.Sun3.Sun3Machine("60", new byte[0x10000]), TtybPrinter, null,
                    (m, b) => SendScc(((RetroCore.Machines.Sun3.Sun3Machine)m).SccConsole, b)),
                new PortCase("Sun-4c ttyb", "ttyb", PrinterConnection.Serial,
                    () => new RetroCore.Machines.Sun4c.Sun4cMachine("ss2", Array.Empty<byte>()), TtybPrinter, null,
                    (m, b) => SendScc(((RetroCore.Machines.Sun4c.Sun4cMachine)m).SccConsole, b)),
                new PortCase("Sun-4m SPARCclassic ttyb", "ttyb", PrinterConnection.Serial,
                    () => new RetroCore.Machines.Sun4m.Sun4mClassicMachine(new byte[0x1000]), TtybPrinter, null,
                    (m, b) => SendScc(((RetroCore.Machines.Sun4m.Sun4mClassicMachine)m).SccConsole, b)),
                new PortCase("Sun-4m SPARCstation 5 ttyb", "ttyb", PrinterConnection.Serial,
                    () => new RetroCore.Machines.Sun4m.Sun4mSs5Machine(new byte[0x1000]), TtybPrinter, null,
                    (m, b) => SendScc(((RetroCore.Machines.Sun4m.Sun4mSs5Machine)m).SccConsole, b)),
                new PortCase("Sun-4m SPARCstation LX ttyb", "ttyb", PrinterConnection.Serial,
                    () => new RetroCore.Machines.Sun4m.Sun4mLxMachine(), TtybPrinter, null,
                    (m, b) => SendScc(((RetroCore.Machines.Sun4m.Sun4mLxMachine)m).SccConsole, b)),
                new PortCase("Macintosh Plus printer port", "printer-port", PrinterConnection.Serial,
                    () => new RetroCore.Machines.MacClassic.MacClassicMachine(), MacPrinterPortPrinter, null,
                    (m, b) => SendMacScc(((RetroCore.Machines.MacClassic.MacClassicMachine)m).SCC, b)),
                new PortCase("Macintosh IIci printer port", "printer-port", PrinterConnection.Serial,
                    () => new RetroCore.Machines.MacIIci.MacIIciMachine(), MacPrinterPortPrinter, null,
                    (m, b) => SendMacScc(((RetroCore.Machines.MacIIci.MacIIciMachine)m).Scc, b)),
                new PortCase("Sun-4m SPARCstation LX parallel", "parallel", PrinterConnection.Parallel,
                    () => new RetroCore.Machines.Sun4m.Sun4mLxMachine(), null, null,
                    (m, b) => SendDma2Parallel(((RetroCore.Machines.Sun4m.Sun4mLxMachine)m).ParallelPort, b)),
                new PortCase("Sun-4m SPARCstation 5 parallel", "parallel", PrinterConnection.Parallel,
                    () => new RetroCore.Machines.Sun4m.Sun4mSs5Machine(new byte[0x1000]), null, null,
                    (m, b) => SendDma2Parallel(((RetroCore.Machines.Sun4m.Sun4mSs5Machine)m).ParallelPort, b)),
                new PortCase("Sun-4m SPARCstation 20 parallel", "parallel", PrinterConnection.Parallel,
                    () => new RetroCore.Machines.Sun4m.Sun4mMachine("ss20", new byte[0x1000]), null, null,
                    (m, b) => SendDma2Parallel(((RetroCore.Machines.Sun4m.Sun4mMachine)m).ParallelPort!, b)),
            };
        }

        /// <summary>
        /// The port is in both lists the machine hands out, as the same object, on the cable it
        /// has.
        /// </summary>
        /// <param name="c">The machine and port.</param>
        [TestCaseSource(nameof(Cases))]
        public void ThePort_IsListed_InBothLists(PortCase c)
        {
            object machine = Start(c, null, null);
            try
            {
                IPrinterPortMachine ports = (IPrinterPortMachine)machine;
                int index = IndexOf(ports, c.Port);
                Assert.That(index, Is.GreaterThanOrEqualTo(0), c + ": port " + c.Port + " is listed");
                Assert.That(ports.PrinterPorts[index].Connection, Is.EqualTo(c.Connection));
                Assert.That(((IPrinterMachine)machine).Printers[index], Is.SameAs(ports.PrinterPorts[index]),
                    "the printer window gets the port's printer, so it can draw its pages");
            }
            finally
            {
                Release(machine);
            }
        }

        /// <summary>
        /// The configuration window shows the port with exactly the models its cable takes (and a
        /// fixed model it cannot change), the raw file and PDF folder outputs; what the user sets
        /// is handed over on Save, shows again in a reopened window, and its <c>.ini</c> line sets
        /// the port to the same settings.
        /// </summary>
        /// <param name="c">The machine and port.</param>
        [AvaloniaTest]
        [TestCaseSource(nameof(Cases))]
        public void TheWindow_ShowsThePort_AndItsSettingsRoundTrip_ThroughSave_TheReopenedWindow_AndTheIniLine(PortCase c)
        {
            object machine = Start(c, null, null);
            try
            {
                IPrinterPortMachine ports = (IPrinterPortMachine)machine;
                PortPrinter port = ports.PrinterPorts[IndexOf(ports, c.Port)];
                PrinterModelCatalogue catalogue = PrinterModelCatalogue.FromLoadedAssemblies();
                List<PrinterPortSettings>? saved = null;
                MachineConfigWindow window = Open(machine, null, list => saved = list);
                List<Control> found = Controls(window);
                string prefix = "printer-" + c.Port;

                Assert.That(Find<TextBlock>(found, prefix + "-title").Text, Is.EqualTo(port.Name + " (" + c.Port + ")"));
                ComboBox model = Find<ComboBox>(found, prefix + "-model");
                List<PrinterModelInfo> fits = catalogue.ModelsFor(c.Connection);
                Assert.That(model.ItemCount, Is.EqualTo(fits.Count), "only the models this cable takes");
                for (int i = 0; i < fits.Count; i++)
                {
                    Assert.That(((OptionChoiceCombo.OptionChoice)model.Items[i]!).Value, Is.EqualTo(fits[i].Identity.Id));
                }
                Assert.That(model.IsEnabled, Is.EqualTo(!port.ModelFixed));

                // A model other than the one the port starts with, where the port can change it.
                string wantedModel = OptionChoiceCombo.ReadValue(model);
                if (!port.ModelFixed)
                {
                    wantedModel = c.Connection == PrinterConnection.Serial ? "laserjet2" : "fx80";
                    Select(model, wantedModel);
                }
                Find<CheckBox>(found, prefix + "-raw").IsChecked = true;
                Find<TextBox>(found, prefix + "-raw-file").Text = "listing.prn";
                Find<CheckBox>(found, prefix + "-pdf").IsChecked = true;
                Find<TextBox>(found, prefix + "-pdf-folder").Text = "My printouts";
                // A TextBox tells of a new text through the dispatcher, not at once; let it.
                Dispatcher.UIThread.RunJobs();
                string expectedLine = "machine.print.setup " + c.Port + " model=" + wantedModel + " raw=listing.prn pdf=\"My printouts\"";
                string iniLine = LineFor(Find<SelectableTextBlock>(found, "printer-ini-line").Text ?? "", c.Port);
                Assert.That(iniLine, Is.EqualTo(expectedLine));
                Click(found, "Save + reboot");

                Assert.That(saved, Is.Not.Null, "Save hands the printer settings over");
                PrinterPortSettings mine = SettingsFor(saved!, c.Port);
                Assert.That(mine.ToIniLine(), Is.EqualTo(expectedLine));

                MachineConfigWindow again = Open(machine, saved, list => { });
                List<Control> shown = Controls(again);
                Assert.That(OptionChoiceCombo.ReadValue(Find<ComboBox>(shown, prefix + "-model")), Is.EqualTo(wantedModel));
                Assert.That(Find<CheckBox>(shown, prefix + "-raw").IsChecked, Is.True);
                Assert.That(Find<TextBox>(shown, prefix + "-raw-file").Text, Is.EqualTo("listing.prn"));
                Assert.That(Find<CheckBox>(shown, prefix + "-pdf").IsChecked, Is.True);
                Assert.That(Find<TextBox>(shown, prefix + "-pdf-folder").Text, Is.EqualTo("My printouts"));
                again.Close();

                // The .ini line, read the way machine.print.setup reads it, sets the port to the
                // same settings, which read back as the same line.
                string rest = iniLine.Substring(("machine.print.setup " + c.Port + " ").Length);
                Assert.That(PrinterPortSettings.TryParse(rest, PrinterPortSettings.FromPrinter(port, catalogue), out PrinterPortSettings parsed, out string error),
                    Is.True, error);
                string folder = TempFolder();
                try
                {
                    Assert.That(parsed.ApplyTo(port, folder, "test", catalogue, out string problem), Is.True, problem);
                    Assert.That(PrinterPortSettings.FromPrinter(port, catalogue).ToIniLine(), Is.EqualTo(expectedLine));
                    port.ClearOutputs();
                }
                finally
                {
                    Directory.Delete(folder, true);
                }
            }
            finally
            {
                Release(machine);
            }
        }

        /// <summary>
        /// Saved settings are applied when the machine starts (also to an IEC printer that comes
        /// back after the start), and bytes sent through the machine's own port wiring reach the
        /// raw file exactly and end in one PDF file.
        /// </summary>
        /// <param name="c">The machine and port.</param>
        [TestCaseSource(nameof(Cases))]
        public void SavedSettings_AreAppliedOnStart_AndBytesReachTheRawFileAndThePdfFolder(PortCase c)
        {
            string folder = TempFolder();
            string rawFile = Path.Combine(folder, "raw.prn");
            string pdfFolder = Path.Combine(folder, "pdf");
            List<PrinterPortSettings> saved = new List<PrinterPortSettings>
            {
                new PrinterPortSettings { Port = c.Port, Raw = true, RawFile = rawFile, Pdf = true, PdfFolder = pdfFolder },
            };
            PrinterSettingsKeeper keeper = new PrinterSettingsKeeper();
            List<string> problems = new List<string>();
            object machine = Start(c, keeper, saved, problems);
            try
            {
                Assert.That(problems, Is.Empty);
                IPrinterPortMachine ports = (IPrinterPortMachine)machine;
                PortPrinter port = ports.PrinterPorts[IndexOf(ports, c.Port)];
                Assert.That(port.Settings, Is.Not.Null, "the start set the port up");
                Assert.That(port.Outputs.Count, Is.EqualTo(2), "raw file and PDF folder");

                byte[] bytes = System.Text.Encoding.ASCII.GetBytes("HELLO PRINTER\r\n");
                c.Send(machine, bytes);
                keeper.Detach();

                Assert.That(File.ReadAllBytes(rawFile), Is.EqualTo(bytes), "the raw file holds the bytes as sent");
                string[] pdfs = Directory.GetFiles(pdfFolder, "*.pdf");
                Assert.That(pdfs.Length, Is.EqualTo(1), "stopping ended the one job: one PDF");
                Assert.That(System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(pdfs[0]), 0, 5), Is.EqualTo("%PDF-"));
                Assert.That(port.GetText(), Does.Contain("HELLO PRINTER"));
            }
            finally
            {
                Release(machine);
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// A port the window does not show now keeps its saved settings on Save: Sun-3 ttyb set
        /// back to a terminal, then to a printer again, gets its old settings back.
        /// </summary>
        [AvaloniaTest]
        public void APortNotShownNow_KeepsItsSavedSettings_AndGetsThemBackWhenItComes()
        {
            RetroCore.Machines.Sun3.Sun3Machine machine = new RetroCore.Machines.Sun3.Sun3Machine("60", new byte[0x10000]);
            List<PrinterPortSettings> before = new List<PrinterPortSettings>
            {
                new PrinterPortSettings { Port = "ttyb", Model = "fx80", Raw = true },
            };
            List<PrinterPortSettings>? shown = null;
            MachineConfigWindow window = Open(machine, before, list => shown = list);
            Assert.That(Find<TextBlock>(Controls(window), "printer-none").Text, Is.EqualTo(PrinterPortSettings.NoPortsHelp));
            Click(Controls(window), "Save + reboot");
            Assert.That(shown, Is.Empty, "ttyb is a terminal: the window shows no port");

            List<PrinterPortSettings> kept = PrinterPortSettings.Merge(before, shown!);
            Assert.That(kept.Count, Is.EqualTo(1));
            Assert.That(kept[0].ToIniLine(), Is.EqualTo("machine.print.setup ttyb model=fx80 raw=on pdf=off"));

            PrinterSettingsKeeper keeper = new PrinterSettingsKeeper();
            List<string> problems = new List<string>();
            keeper.Attach(machine, kept, PrinterModelCatalogue.FromLoadedAssemblies(), problems);
            Assert.That(problems, Is.Empty, "a port the machine does not have yet is no problem");
            machine.ConfigureFromArgs(new[] { "--ttyb=printer" });
            Assert.That(machine.PrinterPorts[0].Settings, Is.Not.Null, "ttyb got its saved settings when it came");
            Assert.That(PrinterPortSettings.FromPrinter(machine.PrinterPorts[0], PrinterModelCatalogue.FromLoadedAssemblies()).ToIniLine(),
                Is.EqualTo("machine.print.setup ttyb model=fx80 raw=on pdf=off"));
            machine.PrinterPorts[0].ClearOutputs();
            keeper.Detach();
        }

        // ── Private methods ──

        // The host's start: build, options, the keeper (when given), then what the saved state
        // restores later.
        private static object Start(PortCase c, PrinterSettingsKeeper? keeper, List<PrinterPortSettings>? saved, List<string>? problems = null)
        {
            object machine = c.Build();
            c.Options?.Invoke(machine);
            if (keeper != null)
            {
                keeper.Attach(machine, saved, PrinterModelCatalogue.FromLoadedAssemblies(), problems ?? new List<string>());
            }
            c.Later?.Invoke(machine);
            return machine;
        }

        private static void Release(object machine)
        {
            if (machine is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }

        private static void TtybPrinter(object machine)
        {
            ((IConfigurableMachine)machine).ConfigureFromArgs(new[] { "--ttyb=printer" });
        }

        private static void MacPrinterPortPrinter(object machine)
        {
            ((IConfigurableMachine)machine).ConfigureFromArgs(new[] { "--printer-port=printer" });
        }

        private static void AttachIecPrinter(object machine)
        {
            Assert.That(((IIecBusMachine)machine).AttachIecDevice(4, IecDeviceFactory.KindPrinterMps803), Is.True);
        }

        // The PC/AT parallel card at 378h, as a polling driver does: INIT held low past the 50 us
        // the printer asks for (IBM PC Technical Reference p.2-75), then for each byte the data,
        // STROBE high and low again (control port bit 0, INIT high, SLCT IN), and the machine's
        // own scheduler run until the printer has taken it and BUSY has dropped (about 1 ms).
        private static void SendPcAtParallel(object m, byte[] bytes)
        {
            PcAtMachineBase machine = (PcAtMachineBase)m;
            RunMicroseconds(machine, 60);
            machine.Bus.WriteIO(0x37A, 0x0C);
            for (int i = 0; i < bytes.Length; i++)
            {
                machine.Bus.WriteIO(0x378, bytes[i]);
                machine.Bus.WriteIO(0x37A, 0x0D);
                machine.Bus.WriteIO(0x37A, 0x0C);
                int guard = 0;
                do
                {
                    RunMicroseconds(machine, 50);
                    Assert.That(++guard, Is.LessThan(100), "BUSY never dropped");
                }
                while ((machine.Bus.ReadIO(0x379) & 0x80) == 0);
            }
        }

        // Runs the PC/AT's device scheduler (not the CPU) for a time.
        private static void RunMicroseconds(PcAtMachineBase machine, int microseconds)
        {
            machine.DeviceScheduler!.ProcessTicks((int)(machine.CpuClockHz * microseconds / 1_000_000.0));
        }

        // COM1 at 9600 baud, 8 data bits; each byte written when the transmit register is empty,
        // the line clocked until it is sent.
        private static void SendPcAtSerial(object m, byte[] bytes)
        {
            PcAtMachineBase machine = (PcAtMachineBase)m;
            PcSerialLine line = machine.SerialLine(0);
            machine.Bus.WriteIO(0x3FB, 0x80);
            machine.Bus.WriteIO(0x3F8, 12);
            machine.Bus.WriteIO(0x3F9, 0);
            machine.Bus.WriteIO(0x3FB, 0x03);
            SchedulerTick tick = default;
            for (int i = 0; i < bytes.Length; i++)
            {
                int guard = 0;
                while ((machine.Bus.ReadIO(0x3FD) & 0x20) == 0)
                {
                    line.Clock(in tick);
                    Assert.That(++guard, Is.LessThan(10_000), "THR never emptied");
                }
                machine.Bus.WriteIO(0x3F8, bytes[i]);
            }
            long rest = 2 * (long)line.Uart.CharacterBitClocks + 24;
            for (long i = 0; i < rest; i++)
            {
                line.Clock(in tick);
            }
        }

        // The Tiki-100 PIO: data on port A (08h), STROBE on port B bit 0 (09h), active low.
        private static void SendTiki(object m, byte[] bytes)
        {
            MachineBase machine = (MachineBase)m;
            for (int i = 0; i < bytes.Length; i++)
            {
                machine.Bus.WriteIO(0x08, bytes[i]);
                machine.Bus.WriteIO(0x09, 0x01);
                machine.Bus.WriteIO(0x09, 0x00);
                machine.Bus.WriteIO(0x09, 0x01);
            }
        }

        // The TDV-2215 printer ACIA (18h-19h): master reset, then divide by 1 with 8 data bits and
        // no parity; each byte leaves on the TxCLK edges the 8253 would give.
        private static void SendTdv(object m, byte[] bytes)
        {
            RetroCore.Chips.Motorola.ACIA.MC6850.MC6850ACIA acia =
                ((RetroCore.Machines.TDV2215.TDV2215Machine)m).PrinterAcia;
            acia.WriteByte(0x18, 0x03);
            acia.WriteByte(0x18, 0x14);
            for (int i = 0; i < bytes.Length; i++)
            {
                acia.WriteByte(0x19, bytes[i]);
                for (int edge = 0; edge < 24; edge++)
                {
                    acia.SetExternalClock(false);
                    acia.SetExternalClock(true);
                }
            }
        }

        // The Dragon: PIA0 port B (FF02h) all outputs for the data, PIA1 PA1 (FF20h) an output for
        // the strobe; PA1 from 1 to 0 ends the pulse and prints.
        private static void SendDragon(object m, byte[] bytes)
        {
            MachineBase machine = (MachineBase)m;
            machine.Bus.WriteMemory(0xFF03, 0x00);
            machine.Bus.WriteMemory(0xFF02, 0xFF);
            machine.Bus.WriteMemory(0xFF03, 0x04);
            machine.Bus.WriteMemory(0xFF21, 0x00);
            machine.Bus.WriteMemory(0xFF20, 0x02);
            machine.Bus.WriteMemory(0xFF21, 0x04);
            machine.Bus.WriteMemory(0xFF20, 0x00);
            for (int i = 0; i < bytes.Length; i++)
            {
                machine.Bus.WriteMemory(0xFF02, bytes[i]);
                machine.Bus.WriteMemory(0xFF20, 0x02);
                machine.Bus.WriteMemory(0xFF20, 0x00);
            }
        }

        // The BBC user VIA: port A all outputs, CA2 in handshake mode; each port A write strobes.
        private static void SendBbc(object m, byte[] bytes)
        {
            RetroCore.Chips.MOS.VIA.MOS6522.MOS6522VIA via = ((RetroCore.Machines.BBCMicro.BBCMicroMachine)m).UserVia;
            via.WriteByte(0xFE63, 0xFF);
            via.WriteByte(0xFE6C, 0x08);
            for (int i = 0; i < bytes.Length; i++)
            {
                via.WriteByte(0xFE61, bytes[i]);
            }
        }

        // The ST's YM2149: ports A and B outputs; each byte on port B, then port A bit 5 (the
        // strobe) low and high again.
        private static void SendAtariSt(object m, byte[] bytes)
        {
            RetroCore.Chips.GeneralInstruments.YM2149.YM2149 psg = ((RetroCore.Machines.AtariST.AtariSTMachine)m).PSG;
            // After a reset every register is 0 (YM2149 manual, page 3). Set to 1 before port A becomes an output, the
            // strobe stays high and the printer takes no byte too early.
            psg.WriteByte(0xFF8800, 14);
            psg.WriteByte(0xFF8802, 0x20);
            psg.WriteByte(0xFF8800, 7);
            psg.WriteByte(0xFF8802, 0xC0);
            for (int i = 0; i < bytes.Length; i++)
            {
                psg.WriteByte(0xFF8800, 15);
                psg.WriteByte(0xFF8802, bytes[i]);
                psg.WriteByte(0xFF8800, 14);
                psg.WriteByte(0xFF8802, 0x00);
                psg.WriteByte(0xFF8802, 0x20);
            }
        }

        // The IEC printer: the bytes go where IECPrinter.AcceptByte puts them.
        private static void SendIec(object m, byte[] bytes)
        {
            IPrinterPortMachine machine = (IPrinterPortMachine)m;
            PortPrinter port = machine.PrinterPorts[IndexOf(machine, "iec4")];
            for (int i = 0; i < bytes.Length; i++)
            {
                port.Receive(bytes[i]);
            }
        }

        // SCC channel B (control at the chip's base, data at base + 2): 8 data bits with the
        // transmitter on (WR5 = 68h), then the bytes.
        // The Sun-4m DMA2 parallel port, by programmed I/O: DIR = 0, then for each byte the data
        // register and a pulse on DS (NCR89C100 page 3-55).
        private static void SendDma2Parallel(RetroCore.Chips.Sun.Dma2ParallelPort port, byte[] bytes)
        {
            uint b = port.StartAddress;
            port.WriteByte(b + 0x15, 0);
            for (int i = 0; i < bytes.Length; i++)
            {
                port.WriteByte(b + 0x14, bytes[i]);
                port.WriteByte(b + 0x15, RetroCore.Chips.Sun.Dma2ParallelPort.TCR_DS);
                port.WriteByte(b + 0x15, 0);
            }
        }

        private static void SendScc(Z8530SCC scc, byte[] bytes)
        {
            scc.WriteByte(scc.StartAddress, 5);
            scc.WriteByte(scc.StartAddress, 0x68);
            for (int i = 0; i < bytes.Length; i++)
            {
                scc.WriteByte(scc.StartAddress + 2, bytes[i]);
            }
        }

        // The Macintosh SCC: address bit 1 picks the channel (1 = A), bit 2 the data port, so
        // channel B control is 0 and its data 4. Eight data bits (WR5), then each byte.
        private static void SendMacScc(Z8530SCC scc, byte[] bytes)
        {
            scc.WriteByte(0, 5);
            scc.WriteByte(0, 0x68);
            for (int i = 0; i < bytes.Length; i++)
            {
                scc.WriteByte(4, bytes[i]);
            }
        }

        private static int IndexOf(IPrinterPortMachine machine, string port)
        {
            IReadOnlyList<PortPrinter> ports = machine.PrinterPorts;
            for (int i = 0; i < ports.Count; i++)
            {
                if (ports[i].PortId == port)
                {
                    return i;
                }
            }
            return -1;
        }

        private static PrinterPortSettings SettingsFor(List<PrinterPortSettings> list, string port)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Port == port)
                {
                    return list[i];
                }
            }
            Assert.Fail("no saved settings for " + port);
            return null!;
        }

        // The .ini line of one port among the lines the window shows.
        private static string LineFor(string lines, string port)
        {
            string[] all = lines.Split('\n');
            string start = "machine.print.setup " + port + " ";
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].StartsWith(start, StringComparison.Ordinal))
                {
                    return all[i];
                }
            }
            Assert.Fail("no .ini line for " + port + " in: " + lines);
            return string.Empty;
        }

        private static MachineConfigWindow Open(object machine, List<PrinterPortSettings>? saved, MachineConfigWindow.PrintersSavedHandler onPrinters)
        {
            Type type = machine.GetType();
            MachineConfigWindow window = new MachineConfigWindow(type, new Dictionary<string, string>(), type.Name, null);
            window.AddPrinters((IPrinterPortMachine)machine, saved, onPrinters);
            window.Show();
            return window;
        }

        private static void Select(ComboBox combo, string value)
        {
            for (int i = 0; i < combo.ItemCount; i++)
            {
                if (((OptionChoiceCombo.OptionChoice)combo.Items[i]!).Value == value)
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            Assert.Fail("no model " + value + " in the dropdown");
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

        private static string TempFolder()
        {
            string folder = Path.Combine(Path.GetTempPath(), "RetroCore.PrinterPortsEveryMachine", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }

        // ── Nested types ──

        /// <summary>
        /// One machine and the printer port the checks look at.
        /// </summary>
        public sealed class PortCase
        {
            /// <summary>Builds a case.</summary>
            /// <param name="name">The machine, as the test name shows it.</param>
            /// <param name="port">The port's id.</param>
            /// <param name="connection">The port's cable.</param>
            /// <param name="build">Builds the machine.</param>
            /// <param name="options">Applies the options that put the printer on the port, or null.</param>
            /// <param name="later">Puts on a printer the machine's saved state restores after the start, or null.</param>
            /// <param name="send">Sends bytes through the port's wiring.</param>
            public PortCase(string name, string port, PrinterConnection connection, MachineFactory build, MachineStep? options, MachineStep? later, BytesSender send)
            {
                Name = name;
                Port = port;
                Connection = connection;
                Build = build;
                Options = options;
                Later = later;
                Send = send;
            }

            /// <summary>Gets the machine's name.</summary>
            public string Name { get; }

            /// <summary>Gets the port's id.</summary>
            public string Port { get; }

            /// <summary>Gets the port's cable.</summary>
            public PrinterConnection Connection { get; }

            /// <summary>Gets the machine builder.</summary>
            public MachineFactory Build { get; }

            /// <summary>Gets the options step, or null.</summary>
            public MachineStep? Options { get; }

            /// <summary>Gets the step after the start, or null.</summary>
            public MachineStep? Later { get; }

            /// <summary>Gets the byte sender.</summary>
            public BytesSender Send { get; }

            /// <inheritdoc/>
            public override string ToString() => Name;
        }
    }
}
