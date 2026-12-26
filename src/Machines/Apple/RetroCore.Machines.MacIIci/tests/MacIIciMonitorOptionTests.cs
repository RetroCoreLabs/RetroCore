//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using RetroCore.Abstractions.Machines;
using RetroCore.Chips.Apple.Video;
using RetroCore.Machines.Base;

using NUnit.Framework;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// The monitor on the IIci's built-in video is a machine option: the config window and the
    /// command line pick it, the display takes the monitor's size, and the capabilities the hosts
    /// read follow both the monitor and the depth the System chooses.
    /// </summary>
    [TestFixture]
    public class MacIIciMonitorOptionTests
    {
        /// <summary>
        /// The option is declared with its three values and the 13 inch colour monitor as default.
        /// </summary>
        [Test]
        public void TheMonitorOptionIsDeclared_WithThreeMonitors_DefaultingToThe13InchColour()
        {
            IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(typeof(MacIIciMachine));
            MachineOptionDescriptor? monitor = null;
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Name == MacIIciMachine.MonitorOption) monitor = options[i];
            }
            Assert.That(monitor, Is.Not.Null, "the IIci declares a monitor option");
            Assert.That(monitor!.Default, Is.EqualTo(MacIIciMachine.Monitor13InchColour));
            Assert.That(monitor.Values, Is.EquivalentTo(new[] { MacIIciMachine.Monitor13InchColour, MacIIciMachine.Monitor12InchColour, MacIIciMachine.Monitor15InchPortraitMono }));
            Assert.That(monitor.RequiresReset, Is.True, "the ROM reads the monitor sense once at start-up");
        }

        /// <summary>
        /// Each value sets the monitor, resizes the display and is read back; the default is the
        /// 13 inch colour monitor at 640 x 480.
        /// </summary>
        [Test]
        public void EachValue_SetsTheMonitor_AndTheDisplayTakesItsSize()
        {
            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine.MonitorType, Is.EqualTo(MacMonitorType.Rgb13));
            Assert.That(machine.MonitorOptionValue(), Is.EqualTo(MacIIciMachine.Monitor13InchColour));
            Assert.That(machine.Display.Capabilities.Width, Is.EqualTo(640));
            Assert.That(machine.Display.Capabilities.Height, Is.EqualTo(480));

            machine.ConfigureFromArgs(new[] { "--monitor=" + MacIIciMachine.Monitor15InchPortraitMono });
            Assert.That(machine.MonitorType, Is.EqualTo(MacMonitorType.Portrait15Mono));
            Assert.That(machine.MonitorOptionValue(), Is.EqualTo(MacIIciMachine.Monitor15InchPortraitMono));
            Assert.That(machine.Display.Capabilities.Width, Is.EqualTo(640), "the portrait display is 640 wide");
            Assert.That(machine.Display.Capabilities.Height, Is.EqualTo(870), "and 870 high; the host sizes its window from this");
            Assert.That(machine.Display.Capabilities.VideoMode, Does.Contain("640x870").And.Contain("mono"));
            Assert.That(((IAbsolutePointerMachine)machine).PointerScreenHeight, Is.EqualTo(870), "the pointer is pinned to the new screen");

            machine.ConfigureFromArgs(new[] { "--MONITOR=" + MacIIciMachine.Monitor12InchColour.ToUpperInvariant() });
            Assert.That(machine.MonitorType, Is.EqualTo(MacMonitorType.Rgb12), "the option and its value are read whatever the case");
            Assert.That(machine.Display.Capabilities.Width, Is.EqualTo(512));
            Assert.That(machine.Display.Capabilities.Height, Is.EqualTo(384));
            Assert.That(machine.Display.Capabilities.VideoMode, Does.Contain("512x384").And.Contain("colour"));

            machine.ConfigureFromArgs(new[] { "--monitor=" + MacIIciMachine.Monitor13InchColour });
            Assert.That(machine.Display.Capabilities.Height, Is.EqualTo(480));
        }

        /// <summary>
        /// A value that is not one of the three is refused by name, so the host can report it.
        /// </summary>
        [Test]
        public void AnUnknownMonitor_IsRefused_NamingTheChoices()
        {
            MacIIciMachine machine = new MacIIciMachine();
            ArgumentException ex = Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--monitor=21-inch-colour" }))!;
            Assert.That(ex.Message, Does.Contain("21-inch-colour").And.Contain(MacIIciMachine.Monitor15InchPortraitMono));
            Assert.That(machine.MonitorType, Is.EqualTo(MacMonitorType.Rgb13), "the monitor is unchanged");
        }

        /// <summary>
        /// The capabilities say the depth the System set in the video config register, not a
        /// fixed 8 bits: the chip renders 1, 2, 4 or 8 bits per pixel from that register.
        /// </summary>
        [Test]
        public void TheCapabilities_ReportTheDepthTheSystemSets()
        {
            MacIIciMachine machine = new MacIIciMachine();
            // The video config register is pseudo-VIA register 0x10 of the RBV: the pseudo-VIA
            // bank is byte-addressed at 0x2000 into the chip's window, which starts at 0x50F24000
            // on the IIci, so the register is at 0x50F26010 (bits 2-0 = depth code).
            const uint VideoConfig = 0x50F24000u + 0x2000u + 0x10u;
            RBV rbv = (RBV)machine.Display;
            rbv.Write(VideoConfig, 0x03); // depth code 3 = 8 bits per pixel
            Assert.That(machine.Display.Capabilities.ColorDepth, Is.EqualTo(8));
            Assert.That(machine.Display.Capabilities.VideoMode, Does.Contain("8bpp"));
            rbv.Write(VideoConfig, 0x00); // depth code 0 = 1 bit per pixel
            Assert.That(machine.Display.Capabilities.ColorDepth, Is.EqualTo(1));
            Assert.That(machine.Display.Capabilities.VideoMode, Does.Contain("1bpp"));
        }
    }
}
