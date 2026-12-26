//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// The shared Hayes modem on the IIci's serial ports (Nuget/TODO.md item 18, 2026-11-23): both
    /// ports offer the modem and the modems to the emulated ISP, the phone book setting fills the
    /// machine's book, and releasing the machine closes the modem's telephone line. The clocks the
    /// modem works the speed out from are the Guide to the Macintosh Family Hardware's Figure 10-5
    /// (page 369); the adapter tests cover the dialling itself.
    /// </summary>
    [TestFixture]
    public class MacIIciModemPortTests
    {
        [Test]
        public void BothPorts_TakeTheModem_AndThePhoneBookFillsTheMachinesBook()
        {
            IReadOnlyList<MachineOptionAttribute> options = MachineOptionParser.GetOptionAttributes(typeof(MacIIciMachine));
            int found = 0;
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Name == "modem-port" || options[i].Name == "printer-port")
                {
                    Assert.That(options[i].Values, Is.EqualTo("terminal|shared|printer|modem|isp|isp-slip"), options[i].Name);
                    Assert.That(options[i].ValueParameters, Does.StartWith("modem=port:"), options[i].Name);
                    found++;
                }
                if (options[i].Name == "modem-phonebook")
                {
                    Assert.That(options[i].Kind, Is.EqualTo(MachineOptionKind.PhoneBook));
                    found++;
                }
            }
            Assert.That(found, Is.EqualTo(3), "modem-port, printer-port and modem-phonebook");

            MacIIciMachine machine = new MacIIciMachine();
            machine.ConfigureFromArgs(new[] { "--modem-port=modem", "--modem-phonebook=5551234=127.0.0.1:2323" });
            Assert.That(machine.SerialPorts.ModemPort.Modem, Is.Not.Null);
            Assert.That(machine.SerialPorts.PrinterPort.Modem, Is.Null);
            Assert.That(machine.CharacterDevices.ModemPhoneBook.ToString(), Is.EqualTo("5551234=127.0.0.1:2323"));
            machine.Dispose();
        }
    }
}
