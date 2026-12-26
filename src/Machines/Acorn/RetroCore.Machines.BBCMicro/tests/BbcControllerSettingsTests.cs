//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Controllers;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// Controller settings saved before the BBC Micro's ports were renamed (joystick0 and
    /// joystick1 until 2026-11-18, joystick1 and joystick2 now): they still reach the same
    /// stick, and are written back with the new names.
    /// </summary>
    [TestFixture]
    public class BbcControllerSettingsTests
    {
        /// <summary>
        /// An old saved list (first stick on pad 2, second on pad 1, the other way round from the
        /// default mapping) sets up the same sticks under their new names.
        /// </summary>
        [Test]
        public void OldSavedList_ReachesTheSameSticks()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            List<ControllerPortSettings> saved = new List<ControllerPortSettings>
            {
                new ControllerPortSettings { Port = "joystick0", Pad = 2 },
                new ControllerPortSettings { Port = "joystick1", Pad = 1 },
            };
            List<string> problems = new List<string>();

            ControllerPortSettings.ApplyAll(m, saved, problems);

            Assert.That(problems, Is.Empty);
            Assert.That(ControllerPortSettings.FromPort(m.ControllerPorts.Find("joystick1")!).Pad, Is.EqualTo(2), "old joystick0 is joystick 1");
            Assert.That(ControllerPortSettings.FromPort(m.ControllerPorts.Find("joystick2")!).Pad, Is.EqualTo(1), "old joystick1 is joystick 2");
        }

        /// <summary>
        /// The old list read for saving gets the new names, so it is written back with them.
        /// </summary>
        [Test]
        public void OldSavedList_GetsTheNewNames()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            List<ControllerPortSettings> saved = new List<ControllerPortSettings>
            {
                new ControllerPortSettings { Port = "joystick0", Pad = 2 },
                new ControllerPortSettings { Port = "joystick1", Pad = 1 },
            };

            List<ControllerPortSettings> current = m.ControllerPorts.WithCurrentIds(saved)!;

            Assert.That(current.Count, Is.EqualTo(2));
            Assert.That(current[0].Port, Is.EqualTo("joystick1"));
            Assert.That(current[0].Pad, Is.EqualTo(2));
            Assert.That(current[1].Port, Is.EqualTo("joystick2"));
            Assert.That(current[1].Pad, Is.EqualTo(1));
            Assert.That(saved[0].Port, Is.EqualTo("joystick0"), "the saved list itself is not changed");
        }

        /// <summary>
        /// A list with the new names is kept as it is: joystick1 is the first stick.
        /// </summary>
        [Test]
        public void NewSavedList_IsKept()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            List<ControllerPortSettings> saved = new List<ControllerPortSettings>
            {
                new ControllerPortSettings { Port = "joystick1", Pad = 2 },
                new ControllerPortSettings { Port = "joystick2", Pad = 1 },
            };
            List<string> problems = new List<string>();

            ControllerPortSettings.ApplyAll(m, saved, problems);

            Assert.That(problems, Is.Empty);
            Assert.That(ControllerPortSettings.FromPort(m.ControllerPorts.Find("joystick1")!).Pad, Is.EqualTo(2));
            Assert.That(ControllerPortSettings.FromPort(m.ControllerPorts.Find("joystick2")!).Pad, Is.EqualTo(1));
        }

        /// <summary>
        /// A list the settings window saved between the rename and this fix: the two new names
        /// from the window and the old joystick0 entry kept from before. The new names win; the
        /// stale entry does not move onto joystick 1.
        /// </summary>
        [Test]
        public void MixedSavedList_NewNamesWin()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            List<ControllerPortSettings> saved = new List<ControllerPortSettings>
            {
                new ControllerPortSettings { Port = "joystick1", Pad = 2 },
                new ControllerPortSettings { Port = "joystick2", Pad = 1 },
                new ControllerPortSettings { Port = "joystick0", Pad = 3 },
            };
            List<string> problems = new List<string>();

            List<ControllerPortSettings> current = m.ControllerPorts.WithCurrentIds(saved)!;
            ControllerPortSettings.ApplyAll(m, saved, problems);

            Assert.That(current[0].Port, Is.EqualTo("joystick1"));
            Assert.That(current[1].Port, Is.EqualTo("joystick2"));
            Assert.That(current[2].Port, Is.EqualTo("joystick0"));
            Assert.That(ControllerPortSettings.FromPort(m.ControllerPorts.Find("joystick1")!).Pad, Is.EqualTo(2));
            Assert.That(ControllerPortSettings.FromPort(m.ControllerPorts.Find("joystick2")!).Pad, Is.EqualTo(1));
        }

        /// <summary>
        /// One name: joystick0 (only an old name) is the first stick; joystick1 is the first stick
        /// too, because a port's own name wins over another port's old name.
        /// </summary>
        [Test]
        public void Find_OldNameAlone()
        {
            BBCMicroMachine m = new BBCMicroMachine();

            Assert.That(m.ControllerPorts.Find("joystick0"), Is.SameAs(m.ControllerPorts.Ports[0]));
            Assert.That(m.ControllerPorts.Find("JOYSTICK1"), Is.SameAs(m.ControllerPorts.Ports[0]));
            Assert.That(m.ControllerPorts.Find("joystick2"), Is.SameAs(m.ControllerPorts.Ports[1]));
            Assert.That(m.ControllerPorts.Find("joystick3"), Is.Null);
        }
    }
}
