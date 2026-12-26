//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base.Console;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests.Console
{
    /// <summary>
    /// The words a user writes for what a serial port is connected to (<c>tty0=...</c>), and the
    /// host transport each one asks for.
    /// </summary>
    [TestFixture]
    public class SerialConnectionSettingTests
    {
        [TestCase("terminal", "terminal", "", true, true)]
        [TestCase(" Terminal ", "terminal", "", true, true)]
        [TestCase("none", "none", "", false, false)]
        // Changed 2026-11-07: the modem is a device on the line (HayesSmartmodem2400), not a host
        // transport, so it asks for no transport spec and drives the modem inputs itself; until
        // then this case expected the "modem" host transport and connected = true.
        [TestCase("modem", "modem:0", "", false, false)]
        [TestCase("modem:2323", "modem:2323", "", false, false)]
        [TestCase("mouse", "mouse", "", false, false)]
        [TestCase("printer", "printer", "", true, true)]
        [TestCase(" Printer", "printer", "", true, true)]
        [TestCase("tcp-server:2323", "tcp-server:2323", "tcp:server:2323", true, true)]
        [TestCase("tcp-client:bbs.example.com:23", "tcp-client:bbs.example.com:23", "tcp:client:bbs.example.com:23", true, true)]
        [TestCase("TCP-CLIENT:127.0.0.1:6400", "tcp-client:127.0.0.1:6400", "tcp:client:127.0.0.1:6400", true, true)]
        public void TryParse_ReadsEveryValue(string text, string expectedText, string expectedSpec, bool connected, bool carrier)
        {
            bool ok = SerialConnectionSetting.TryParse(text, out SerialConnectionSetting? setting, out string? error);

            Assert.That(ok, Is.True, error);
            Assert.That(setting, Is.Not.Null);
            Assert.That(setting!.Text, Is.EqualTo(expectedText));
            Assert.That(setting.TransportSpec, Is.EqualTo(expectedSpec));
            Assert.That(setting.Connected, Is.EqualTo(connected));
            Assert.That(setting.Carrier, Is.EqualTo(carrier));
        }

        [TestCase("mouse", true)]
        [TestCase("terminal", false)]
        [TestCase("modem", false)]
        public void IsMouse_OnlyForTheMouse(string text, bool isMouse)
        {
            Assert.That(SerialConnectionSetting.TryParse(text, out SerialConnectionSetting? setting, out _), Is.True);
            Assert.That(setting!.IsMouse, Is.EqualTo(isMouse));
        }

        /// <summary>
        /// Only the printer setting puts a printer on the line; it needs no host transport.
        /// </summary>
        [TestCase("printer", true)]
        [TestCase("terminal", false)]
        [TestCase("mouse", false)]
        [TestCase("modem", false)]
        public void IsPrinter_OnlyForThePrinter(string text, bool isPrinter)
        {
            Assert.That(SerialConnectionSetting.TryParse(text, out SerialConnectionSetting? setting, out _), Is.True);
            Assert.That(setting!.IsPrinter, Is.EqualTo(isPrinter));
            Assert.That(setting.IsMouse && setting.IsPrinter, Is.False);
        }

        /// <summary>
        /// A modem setting says it is a modem and which port rings it; a port above 65535 or not
        /// a number is refused.
        /// </summary>
        [TestCase("modem", true, 0)]
        [TestCase("modem:2323", true, 2323)]
        [TestCase("terminal", false, 0)]
        public void IsModem_AndItsPort(string text, bool isModem, int port)
        {
            Assert.That(SerialConnectionSetting.TryParse(text, out SerialConnectionSetting? setting, out _), Is.True);
            Assert.That(setting!.IsModem, Is.EqualTo(isModem));
            Assert.That(setting.ModemPort, Is.EqualTo(port));
        }

        /// <summary>
        /// isp and isp-slip put a modem on the line whose telephone line is the emulated ISP;
        /// only isp gives the text login first.
        /// </summary>
        [TestCase("isp", true)]
        [TestCase(" ISP-SLIP ", false)]
        public void Isp_IsAModemOnTheIspLine(string text, bool loginPrompt)
        {
            Assert.That(SerialConnectionSetting.TryParse(text, out SerialConnectionSetting? setting, out string? error), Is.True, error);
            Assert.That(setting!.IsModem, Is.True);
            Assert.That(setting.IsIsp, Is.True);
            Assert.That(setting.IspLoginPrompt, Is.EqualTo(loginPrompt));
            Assert.That(setting.ModemPort, Is.EqualTo(0));
            Assert.That(setting.Text, Is.EqualTo(text.Trim().ToLowerInvariant()));
            string help = SerialConnectionSetting.ValuesHelp;
            Assert.That(help, Does.Contain(setting.Text + " ("), "the help names it");
        }

        [TestCase("modem:70000")]
        [TestCase("modem:x")]
        public void ModemPort_OutOfRange_IsRefused(string text)
        {
            Assert.That(SerialConnectionSetting.TryParse(text, out _, out string? error), Is.False);
            Assert.That(error, Does.Contain("incoming calls"));
        }

        /// <summary>A machine with one serial-port option declared from the shared metadata.</summary>
        [MachineOption(Name = "tty0", Default = "terminal",
            Values = SerialConnectionSetting.OptionValues, ValueLabels = SerialConnectionSetting.OptionValueLabels,
            ValueDescriptions = SerialConnectionSetting.OptionValueDescriptions, ValueParameters = SerialConnectionSetting.OptionValueParameters)]
        private sealed class OnePortMachine
        {
        }

        /// <summary>
        /// The dropdown and fields a configuration window draws for a serial port build text this
        /// class reads, for every choice, and the text reads back into the same fields: what is
        /// saved in the settings, the ini file and --machine-args is what the window showed.
        /// </summary>
        [TestCase("terminal", new string[0], "terminal")]
        [TestCase("tcp-server", new[] { "2323" }, "tcp-server:2323")]
        [TestCase("tcp-client", new[] { "bbs.example.org", "23" }, "tcp-client:bbs.example.org:23")]
        [TestCase("modem", new[] { "0" }, "modem:0")]
        [TestCase("modem", new[] { "2323" }, "modem:2323")]
        [TestCase("isp", new string[0], "isp")]
        [TestCase("isp-slip", new string[0], "isp-slip")]
        [TestCase("mouse", new string[0], "mouse")]
        [TestCase("shared", new string[0], "shared")]
        [TestCase("printer", new string[0], "printer")]
        [TestCase("none", new string[0], "none")]
        public void ConfigFields_BuildTextThatReads_AndReadBack(string choice, string[] fields, string text)
        {
            IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(typeof(OnePortMachine));
            MachineOptionDescriptor tty = options[0];
            Assert.That(tty.Kind, Is.EqualTo(MachineOptionKind.Choice), "a dropdown with fields, never a text box");
            int index = -1;
            for (int i = 0; i < tty.Values.Count; i++)
            {
                if (tty.Values[i] == choice)
                {
                    index = i;
                }
            }
            Assert.That(index, Is.GreaterThanOrEqualTo(0), choice + " is a choice");
            Assert.That(tty.ValueLabels[index], Is.Not.EqualTo(choice), "every choice has a plain-words name");

            string built = MachineOptionChoiceText.Compose(tty, index, fields);
            Assert.That(built, Is.EqualTo(text));
            Assert.That(SerialConnectionSetting.TryParse(built, out SerialConnectionSetting? setting, out string? error), Is.True, error);
            Assert.That(setting!.Text, Is.EqualTo(text));

            Assert.That(MachineOptionChoiceText.TryDecompose(tty, setting.Text, out int back, out string[] values, out string why), Is.True, why);
            Assert.That(back, Is.EqualTo(index));
            Assert.That(values, Is.EqualTo(fields));
        }

        /// <summary>The dropdown offers every connection this class reads, and nothing else.</summary>
        [Test]
        public void ConfigChoices_AreExactlyTheConnections()
        {
            // Changed 2026-11-17: "printer" (a serial printer on the line) is a new choice, so the
            // list this test pins grew by one.
            // Changed 2026-11-18: "shared" (the port is offered by the machine's shared serial
            // server, design serial-port-shared-server-design.md) is a new choice.
            // Changed 2026-11-22: "isp" and "isp-slip" (a modem whose telephone line is the
            // emulated ISP, Nuget/TODO.md item 18) are new choices.
            Assert.That(SerialConnectionSetting.OptionValues.Split('|'),
                Is.EqualTo(new[] { "terminal", "tcp-server", "tcp-client", "shared", "modem", "isp", "isp-slip", "mouse", "printer", "none" }));
        }

        /// <summary>
        /// <c>shared</c>: the port is offered by the machine's shared serial server. The setting
        /// asks the device manager for the marker spec (no transport of its own), and nothing is on
        /// the line until a client of the server picks the port.
        /// </summary>
        [Test]
        public void Shared_MarksThePortForTheSharedServer_WithNothingOnTheLineYet()
        {
            Assert.That(SerialConnectionSetting.TryParse(" Shared ", out SerialConnectionSetting? setting, out string? error), Is.True, error);
            Assert.That(setting!.Text, Is.EqualTo("shared"));
            Assert.That(setting.IsShared, Is.True);
            Assert.That(setting.TransportSpec, Is.EqualTo(CharacterDeviceManager.SharedSpec));
            Assert.That(setting.Connected, Is.False, "no client yet: every modem input inactive");
            Assert.That(setting.Carrier, Is.False);
        }

        [TestCase("")]
        [TestCase("telnet")]
        [TestCase("tcp-server:")]
        [TestCase("tcp-server:0")]
        [TestCase("tcp-server:65536")]
        [TestCase("tcp-server:23x")]
        [TestCase("tcp-client:host")]
        [TestCase("tcp-client::23")]
        [TestCase("tcp-client:host:99999")]
        public void TryParse_RefusesAnythingElse_AndSaysWhy(string text)
        {
            bool ok = SerialConnectionSetting.TryParse(text, out SerialConnectionSetting? setting, out string? error);

            Assert.That(ok, Is.False);
            Assert.That(setting, Is.Null);
            Assert.That(error, Is.Not.Null.And.Not.Empty);
        }

        [Test]
        public void TerminalPrinterOrShared_ReadsOnlyThoseThree_WithTheFullListsNamesAndMeaning()
        {
            // The Sun machines' ttyb and the Macintosh ports take a terminal or a serial printer
            // (2026-11-17), and since 2026-11-18 the shared serial server too.
            Assert.That(SerialConnectionSetting.TryParseTerminalPrinterOrShared(" Printer ", out SerialConnectionSetting? printer, out string? error), Is.True, error);
            Assert.That(printer!.IsPrinter, Is.True);
            Assert.That(printer.Text, Is.EqualTo("printer"));
            Assert.That(printer.Connected && printer.Carrier, Is.True);
            Assert.That(SerialConnectionSetting.TryParseTerminalPrinterOrShared("terminal", out SerialConnectionSetting? terminal, out error), Is.True, error);
            Assert.That(terminal!.IsPrinter, Is.False);
            Assert.That(terminal.IsShared, Is.False);
            Assert.That(SerialConnectionSetting.TryParseTerminalPrinterOrShared("SHARED", out SerialConnectionSetting? shared, out error), Is.True, error);
            Assert.That(shared!.IsShared, Is.True);
            Assert.That(shared.TransportSpec, Is.EqualTo("shared"));

            string[] refused = { "modem", "mouse", "none", "tcp-server:2323", "" };
            for (int i = 0; i < refused.Length; i++)
            {
                Assert.That(SerialConnectionSetting.TryParseTerminalPrinterOrShared(refused[i], out SerialConnectionSetting? setting, out error), Is.False, refused[i]);
                Assert.That(setting, Is.Null);
                Assert.That(error, Does.Contain("terminal").And.Contain("printer").And.Contain("shared"));
            }

            // The short list's names are the full list's, word for word; its descriptions too,
            // except that "shared" leaves out the full list's sentence about carrier (on the SCC
            // ports only the inputs the machine's terminal cable reaches follow the client), so it
            // is the start of the full one.
            string values = SerialConnectionSetting.TerminalPrinterOrSharedValues;
            string[] labels = SerialConnectionSetting.TerminalPrinterOrSharedLabels.Split('|');
            string[] descriptions = SerialConnectionSetting.TerminalPrinterOrSharedDescriptions.Split('|');
            string fullLabels = SerialConnectionSetting.OptionValueLabels;
            string fullDescriptions = SerialConnectionSetting.OptionValueDescriptions;
            Assert.That(values, Is.EqualTo("terminal|shared|printer"));
            Assert.That(labels.Length, Is.EqualTo(3));
            Assert.That(descriptions.Length, Is.EqualTo(3));
            for (int i = 0; i < 3; i++)
            {
                Assert.That(fullLabels, Does.Contain(labels[i]));
                Assert.That(fullDescriptions, Does.Contain(descriptions[i]));
            }
        }
    }
}
