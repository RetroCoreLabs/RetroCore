//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Machines;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The PC/AT's mouse setting: a Microsoft serial mouse on COM1 or COM2, or none, offered in
    /// the machine's Configure window. The 486 CS4031 board (the Windows machine) comes with the
    /// mouse on COM1; the other models with none, so their COM1 stays a terminal.
    /// </summary>
    /// <remarks>
    /// Before this setting the mouse could only be had by setting tty0 to mouse, which nothing
    /// in the Configure window called a mouse, and it was off by default, so Windows Setup found
    /// "No mouse or other pointing device" (2026-11-09).
    /// </remarks>
    [TestFixture]
    public class PcAtMouseSettingTests
    {
        [Test]
        public void TheConfigureWindow_OffersAMouseSetting_WithPlainChoices()
        {
            IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(typeof(PcAt486Cs4031Machine));
            MachineOptionDescriptor? mouse = null;
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Name == "mouse") mouse = options[i];
            }

            Assert.That(mouse, Is.Not.Null, "a setting named mouse");
            Assert.That(mouse!.Default, Is.EqualTo("com1"));
            Assert.That(mouse.RequiresReset, Is.False, "it changes at once, without a reboot");
        }

        [Test]
        public void The486Cs4031Board_ComesWithTheMouseOnCom1()
        {
            PcAt486Cs4031Machine board = new PcAt486Cs4031Machine();

            Assert.That(board.SerialConnectionOf(0), Is.EqualTo("mouse"));
            Assert.That(board.SerialConnectionOf(1), Is.EqualTo("terminal"));
        }

        [Test]
        public void The286_ComesWithNoMouse_AndCom1StaysATerminal()
        {
            PcAt286Machine at = new PcAt286Machine();

            Assert.That(at.SerialConnectionOf(0), Is.EqualTo("terminal"));
        }

        [Test]
        public void MovingTheMouseToCom2_GivesCom1ItsTtySettingBack()
        {
            PcAt486Cs4031Machine board = new PcAt486Cs4031Machine();
            board.ConfigureFromArgs(new[] { "--tty0=none", "--mouse=com2" });

            Assert.That(board.SerialConnectionOf(0), Is.EqualTo("none"), "what tty0 asked for while the mouse held it");
            Assert.That(board.SerialConnectionOf(1), Is.EqualTo("mouse"));
        }

        [Test]
        public void ATtySetting_DoesNotPushTheMouseOff_ItsPort()
        {
            PcAt486Cs4031Machine board = new PcAt486Cs4031Machine();
            board.ConfigureFromArgs(new[] { "--mouse=com1", "--tty0=none" });

            Assert.That(board.SerialConnectionOf(0), Is.EqualTo("mouse"), "the mouse wins its port whatever the order");

            board.ConfigureFromArgs(new[] { "--mouse=none" });
            Assert.That(board.SerialConnectionOf(0), Is.EqualTo("none"));
        }

        [Test]
        public void AnUnknownChoice_IsRefused_NotIgnored()
        {
            PcAt286Machine at = new PcAt286Machine();

            ArgumentException? ex = Assert.Throws<ArgumentException>(() => at.ConfigureFromArgs(new[] { "--mouse=com3" }));
            Assert.That(ex!.Message, Does.Contain("com3"));
        }
    }
}
