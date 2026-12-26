//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.CommandLine;

using NUnit.Framework;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// The Mac IIci start options (<see cref="MacIIciStartOptions"/>), shared by the window app and
    /// retrocore-cli: the values are checked before start and applied to the machine before boot.
    /// </summary>
    [TestFixture]
    public sealed class MacIIciStartOptionsTests
    {
        /// <summary>Reads a command line with the Mac table alone, plus a --machine option.</summary>
        private static OptionResult Read(params string[] args)
        {
            OptionTable table = new OptionTable()
                .Add(new OptionSpec { Name = "--machine", Kind = OptionKind.Text })
                .Add(MacIIciStartOptions.Options);
            return table.Parse(args);
        }

        [TestCase("MacIIfx")]
        [TestCase("maciici")]
        [TestCase("0xD3")]
        [TestCase("211")]
        [TestCase("D3")]
        public void TheModel_TakesNamesAndBytes(string model)
        {
            Assert.That(Read("--machine", "macIIci", "--mac-model=" + model).Problems, Is.Empty);
        }

        [TestCase("Rgb13")]
        [TestCase("portrait15mono")]
        [TestCase("6")]
        public void TheMonitor_TakesNamesAndBytes(string monitor)
        {
            Assert.That(Read("--machine", "macIIci", "--mac-monitor", monitor).Problems, Is.Empty);
        }

        [Test]
        public void AWrongValue_NamesTheOptionAndTheValue()
        {
            OptionResult r = Read("--machine", "macIIci", "--mac-model=MacPlusPlus", "--mac-monitor", "0x1FF");

            Assert.That(r.Problems, Has.Count.EqualTo(2));
            Assert.That(r.Problems[0], Does.StartWith("--mac-model=MacPlusPlus: 'MacPlusPlus' is not a Mac model name"));
            Assert.That(r.Problems[1], Does.StartWith("--mac-monitor 0x1FF: '0x1FF' is not a monitor name"));
        }

        [Test]
        public void EachOption_NeedsTheMachine()
        {
            OptionResult r = Read("--force-diagnostic", "--mac-model=MacIIfx", "--mac-monitor=Rgb13");

            Assert.That(r.Problems, Has.Count.EqualTo(3));
            Assert.That(r.Problems[0], Is.EqualTo("--force-diagnostic needs --machine macIIci."));
            Assert.That(MacIIciStartOptions.AnyGiven(r), Is.True);
        }

        [Test]
        public void Apply_SetsTheMonitor_AndSaysWhatItDid()
        {
            MacIIciMachine mac = new MacIIciMachine();

            List<string> notes = MacIIciStartOptions.Apply(mac, Read("--machine", "macIIci", "--mac-model", "MacIIfx", "--mac-monitor=Portrait15Mono", "--force-diagnostic"));

            Assert.That(mac.MonitorType, Is.EqualTo(MacMonitorType.Portrait15Mono));
            Assert.That(notes, Has.Count.EqualTo(3));
            Assert.That(notes[0], Does.Contain("MacIIfx"));
            Assert.That(notes[2], Does.Contain("--force-diagnostic"));
        }

        [Test]
        public void Apply_WithNothingAsked_DoesNothing()
        {
            MacIIciMachine mac = new MacIIciMachine();
            MacMonitorType before = mac.MonitorType;
            OptionResult r = Read("--machine", "macIIci");

            Assert.That(MacIIciStartOptions.AnyGiven(r), Is.False);
            Assert.That(MacIIciStartOptions.Apply(mac, r), Is.Empty);
            Assert.That(mac.MonitorType, Is.EqualTo(before));
        }
    }
}
