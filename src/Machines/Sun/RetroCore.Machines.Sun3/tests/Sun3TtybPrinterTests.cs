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

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// A serial printer on ttyb of the Sun-3 (<c>--ttyb=printer</c>): bytes sent through serial
    /// port B reach the printer model and its outputs instead of the terminal tab, the port is
    /// listed as <c>ttyb</c>, and its settings read back as an <c>.ini</c> line.
    /// </summary>
    /// <remarks>
    /// Sun-3 Architecture Manual Rev 2.0 (May 1985), section 5.10 "Serial Port" (p.29): a Zilog 8530 SCC at device address 0x00020000, channel B control at 0 and data at 2. No guest program runs in these tests: a guest store reaches the SCC only through the
    /// machine's MMU, which its PROM sets up, so the bytes are written to the SCC the machine puts
    /// ttyb on, at the addresses the manual gives. WR5 bits 6-5 = 11 select 8 data bits (Zilog ESCC
    /// Technical Manual 1991, Figure 18).
    /// </remarks>
    [TestFixture]
    public sealed class Sun3TtybPrinterTests
    {
        private const uint TtybControl = 0x0002_0000u;
        private const uint TtybData = 0x0002_0002u;

        [Test]
        public void EveryModel_HasTheTtybSetting_TerminalSharedPrinterOrModem()
        {
            Type[] models = { typeof(Sun3Machine) };
            for (int i = 0; i < models.Length; i++)
            {
                MachineOptionAttribute? ttyb = FindOption(models[i], "ttyb");
                Assert.That(ttyb, Is.Not.Null, models[i].Name);
                // "shared" (the machine's shared serial server) joined the list 2026-11-18, "modem"
                // (the shared Hayes modem, Nuget/TODO.md item 18) and "isp" / "isp-slip" (the modem to the
                // emulated ISP) 2026-11-23.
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
                Sun3Machine machine = new Sun3Machine("60", new byte[0x10000]);
                List<byte> toTerminal = new List<byte>();
                ((IConsoleHost)machine).Consoles[1].OnByteOutput += b => toTerminal.Add(b);
                machine.ConfigureFromArgs(new[] { "--ttyb=printer" });
                PortPrinter printer = machine.PrinterPorts[0];
                PrinterPortSettings settings = new PrinterPortSettings { Port = "ttyb", Model = "text", Raw = true, Pdf = true };
                Assert.That(settings.ApplyTo(printer, folder, "sun3", PrinterModelCatalogue.FromLoadedAssemblies(), out string problem), Is.True, problem);

                Send(machine.SccConsole, "HELLO TTYB\r\n\f");

                Assert.That(printer.GetText(), Does.Contain("HELLO TTYB"));
                Assert.That(toTerminal, Is.Empty, "the printer, not the terminal tab, is on the line");
                string raw = System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(Path.Combine(folder, "Printouts", "sun3-ttyb.prn")));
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
            Sun3Machine machine = new Sun3Machine("60", new byte[0x10000]);
            List<byte> toTerminal = new List<byte>();
            ((IConsoleHost)machine).Consoles[1].OnByteOutput += b => toTerminal.Add(b);

            Send(machine.SccConsole, "OK");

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
            Sun3Machine machine = new Sun3Machine("60", new byte[0x10000]);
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
            PrinterPortSettings.ApplyAll(machine, new List<PrinterPortSettings> { settings }, Path.GetTempPath(), "sun3", catalogue, problems);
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
            Sun3Machine machine = new Sun3Machine("60", new byte[0x10000]);
            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--ttyb=mouse" }));
            Assert.That(machine.PrinterPorts.Count, Is.EqualTo(0));
        }

        /// <summary>
        /// "modem" is a choice for ttyb (2026-11-23): the setting is taken, and releasing the
        /// machine closes the modem's telephone line.
        /// </summary>
        [Test]
        public void TtybTakesAModem_AndReleasingTheMachineClosesItsLine()
        {
            Sun3Machine machine = new Sun3Machine("60", new byte[0x10000]);
            machine.ConfigureFromArgs(new[] { "--ttyb=modem", "--modem-phonebook=5551234=127.0.0.1:2323" });
            Assert.That(machine.PrinterPorts.Count, Is.EqualTo(0));
            Assert.That(machine.CharacterDevices.ModemPhoneBook.ToString(), Is.EqualTo("5551234=127.0.0.1:2323"),
                "the phone book setting fills the book the modem looks numbers up in");
            machine.Dispose();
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
            string folder = Path.Combine(Path.GetTempPath(), "RetroCore.Sun3.TtybPrinterTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }
    }
}
