//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Printing;
using RetroCore.Chips.Zilog.SCC.Z8530;
using NUnit.Framework;

namespace RetroCore.Machines.Sun2.Tests
{
    /// <summary>
    /// A serial printer on ttyb of the Sun-2 (<c>--ttyb=printer</c>): bytes sent through serial
    /// port B reach the printer model and its outputs instead of the terminal tab, the port is
    /// listed as <c>ttyb</c>, and its settings read back as an <c>.ini</c> line.
    /// </summary>
    /// <remarks>
    /// Sun-2 Architecture Manual (15 December 1983), section 6.6 "Serial Port" (p.15-16): a Zilog 8530 SCC, channel B control at offset 0 and data at offset 2; the machine maps it at OBIO 0x2000. No guest program runs in these tests: a guest store reaches the SCC only through the
    /// machine's MMU, which its PROM sets up, so the bytes are written to the SCC the machine puts
    /// ttyb on, at the addresses the manual gives. WR5 bits 6-5 = 11 select 8 data bits (Zilog ESCC
    /// Technical Manual 1991, Figure 18).
    /// </remarks>
    [TestFixture]
    public sealed class Sun2TtybPrinterTests
    {
        private const uint TtybControl = 0x0000_2000u;
        private const uint TtybData = 0x0000_2002u;

        [Test]
        public void EveryModel_HasTheTtybSetting_TerminalSharedPrinterModemOrIsp()
        {
            Type[] models = { typeof(Sun2Machine), typeof(Sun2Model50Machine) };
            for (int i = 0; i < models.Length; i++)
            {
                MachineOptionAttribute? ttyb = FindOption(models[i], "ttyb");
                Assert.That(ttyb, Is.Not.Null, models[i].Name);
                // "shared" (the machine's shared serial server) joined the list 2026-11-18.
                // "modem" (the shared Hayes modem, Nuget/TODO.md item 18) and "isp" / "isp-slip" (the
                // modem to the emulated ISP) joined the list 2026-11-23.
                Assert.That(ttyb!.Values, Is.EqualTo("terminal|shared|printer|modem|isp|isp-slip"), models[i].Name);
                Assert.That(ttyb.ValueParameters, Does.StartWith("modem=port:"), models[i].Name);
                Assert.That(ttyb.Default, Is.EqualTo("terminal"), models[i].Name);
                Assert.That(ttyb.RequiresReset, Is.False, models[i].Name);
                Assert.That(typeof(IPrinterPortMachine).IsAssignableFrom(models[i]), Is.True, models[i].Name);
                Assert.That(typeof(RetroCore.Machines.Base.IConfigurableMachine).IsAssignableFrom(models[i]), Is.True, models[i].Name);
            }
        }

        /// <summary>
        /// Bytes sent through ttyb reach the printer model, a raw file and one PDF (the form feed
        /// ends the job), and nothing reaches the terminal tab.
        /// </summary>
        [Test]
        public void BytesSentThroughTtyb_ReachThePrinter_TheRawFile_AndOnePdf()
        {
            string folder = TempFolder();
            try
            {
                Sun2Machine machine = new Sun2Machine("120", new byte[0x8000]);
                List<byte> toTerminal = new List<byte>();
                ((IConsoleHost)machine).Consoles[1].OnByteOutput += b => toTerminal.Add(b);
                machine.ConfigureFromArgs(new[] { "--ttyb=printer" });
                PortPrinter printer = machine.PrinterPorts[0];
                PrinterPortSettings settings = new PrinterPortSettings { Port = "ttyb", Model = "text", Raw = true, Pdf = true };
                Assert.That(settings.ApplyTo(printer, folder, "sun2", PrinterModelCatalogue.FromLoadedAssemblies(), out string problem), Is.True, problem);

                Send(machine.SccSerial, "HELLO TTYB\r\n\f");

                Assert.That(printer.GetText(), Does.Contain("HELLO TTYB"));
                Assert.That(toTerminal, Is.Empty, "the printer, not the terminal tab, is on the line");
                string raw = System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(Path.Combine(folder, "Printouts", "sun2-ttyb.prn")));
                Assert.That(raw, Is.EqualTo("HELLO TTYB\r\n\f"));
                string[] pdfs = Directory.GetFiles(Path.Combine(folder, "Printouts"), "*.pdf");
                Assert.That(pdfs.Length, Is.EqualTo(1), "the form feed ended one job: one PDF");
                Assert.That(System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(pdfs[0]), 0, 5), Is.EqualTo("%PDF-"));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Test]
        public void WithTtybATerminal_TheBytesGoToTheTerminalTab()
        {
            Sun2Machine machine = new Sun2Machine("120", new byte[0x8000]);
            List<byte> toTerminal = new List<byte>();
            ((IConsoleHost)machine).Consoles[1].OnByteOutput += b => toTerminal.Add(b);

            Send(machine.SccSerial, "OK");

            Assert.That(toTerminal, Is.EqualTo(new byte[] { 0x4F, 0x4B }));
            Assert.That(machine.PrinterPorts.Count, Is.EqualTo(0));
        }

        /// <summary>
        /// The port is listed while ttyb is a printer, its settings read back as the same
        /// <c>.ini</c> line, and setting it back to a terminal takes it off the list and tells an
        /// open printer window.
        /// </summary>
        [Test]
        public void ThePort_IsListedAsTtyb_ItsSettingsReadBack_AndItLeavesTheList()
        {
            Sun2Machine machine = new Sun2Machine("120", new byte[0x8000]);
            int changes = 0;
            machine.PrintersChanged += () => changes++;
            Assert.That(machine.PrinterPorts.Count, Is.EqualTo(0), "ttyb is a terminal by default");

            machine.ConfigureFromArgs(new[] { "--ttyb=printer" });
            Assert.That(changes, Is.EqualTo(1));
            Assert.That(machine.PrinterPorts.Count, Is.EqualTo(1));
            PortPrinter port = machine.PrinterPorts[0];
            Assert.That(port.PortId, Is.EqualTo("ttyb"));
            Assert.That(port.Connection, Is.EqualTo(PrinterConnection.Serial));
            Assert.That(machine.Printers[0], Is.SameAs(port));

            PrinterModelCatalogue catalogue = PrinterModelCatalogue.FromLoadedAssemblies();
            Assert.That(PrinterPortSettings.TryParse("model=fx80 raw=on pdf=off", PrinterPortSettings.FromPrinter(port, catalogue),
                out PrinterPortSettings settings, out string error), Is.True, error);
            settings.Port = "ttyb";
            List<string> problems = new List<string>();
            PrinterPortSettings.ApplyAll(machine, new List<PrinterPortSettings> { settings }, Path.GetTempPath(), "sun2", catalogue, problems);
            Assert.That(problems, Is.Empty);
            Assert.That(PrinterPortSettings.FromPrinter(port, catalogue).ToIniLine(),
                Is.EqualTo("machine.print.setup ttyb model=fx80 raw=on pdf=off"));

            machine.ConfigureFromArgs(new[] { "--ttyb=terminal" });
            Assert.That(changes, Is.EqualTo(2));
            Assert.That(machine.PrinterPorts.Count, Is.EqualTo(0));
        }

        [Test]
        public void AValueTtybDoesNotTake_IsRefused()
        {
            Sun2Machine machine = new Sun2Machine("120", new byte[0x8000]);
            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--ttyb=mouse" }));
            Assert.That(machine.PrinterPorts.Count, Is.EqualTo(0));
        }

        /// <summary>
        /// A modem on ttyb: its clear to send reaches the SCC's CTS input and its carrier the SCC's
        /// DCD input. The Sun-2/120 CPU Board Theory of Operation (800-1185-01), Table 1-1 "J1 Connector Pins": port B carries CTSB (pin 34) and DCDB (pin 40) as two lines.
        /// </summary>
        [Test]
        public void AModemOnTtyb_DrivesCtsFromItsCts_AndDcdFromItsCarrier()
        {
            var machine = new Sun2Machine("120", new byte[0x8000]);
            try
            {
                machine.ConfigureFromArgs(new[] { "--ttyb=modem" });
                var ttyb = (RetroCore.Adapters.Console.Zilog.Z8530ChannelConsole)((IConsoleHost)machine).Consoles[1];
                Assert.That(ttyb.Modem, Is.Not.Null, "ttyb took no modem");
                Assert.That(ttyb.ModemCable, Is.Not.Null);
                Assert.That(ttyb.ModemCable!.ToCts, Is.EqualTo(RetroCore.Adapters.Console.Zilog.Z8530ModemSignal.ClearToSend));
                Assert.That(ttyb.ModemCable.ToDcd, Is.EqualTo(RetroCore.Adapters.Console.Zilog.Z8530ModemSignal.CarrierDetect));
            }
            finally
            {
                machine.Dispose();
            }
        }

        // Sets channel B to 8 data bits with the transmitter on (WR5 = 0x68), then writes the text
        // to its data port.
        private static void Send(Z8530SCC scc, string text)
        {
            scc.WriteByte(TtybControl, 5);
            scc.WriteByte(TtybControl, 0x68);
            for (int i = 0; i < text.Length; i++)
            {
                scc.WriteByte(TtybData, (byte)text[i]);
            }
        }

        private static MachineOptionAttribute? FindOption(Type machine, string name)
        {
            IReadOnlyList<MachineOptionAttribute> options = MachineOptionParser.GetOptionAttributes(machine);
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Name == name) return options[i];
            }
            return null;
        }

        private static string TempFolder()
        {
            string folder = Path.Combine(Path.GetTempPath(), "RetroCore.Sun2.TtybPrinterTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }
    }
}
