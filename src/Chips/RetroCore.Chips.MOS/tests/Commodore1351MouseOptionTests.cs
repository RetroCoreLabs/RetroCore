//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.CIA.MOS6526;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The <c>mouse</c> setting the C64 and the C128 share: its three values and the control
    /// port each one stands for.
    /// </summary>
    [TestFixture]
    public class Commodore1351MouseOptionTests
    {
        /// <summary>none, port1 and port2 are control port 0 (not plugged in), 1 and 2, in any letter case.</summary>
        [Test]
        public void PortOf_ReadsTheThreeValues()
        {
            Assert.That(Commodore1351MouseOption.PortOf("none"), Is.EqualTo(0));
            Assert.That(Commodore1351MouseOption.PortOf("port1"), Is.EqualTo(1));
            Assert.That(Commodore1351MouseOption.PortOf("port2"), Is.EqualTo(2));
            Assert.That(Commodore1351MouseOption.PortOf("PORT2"), Is.EqualTo(2));
            Assert.That(Commodore1351MouseOption.PortOf(Commodore1351MouseOption.None), Is.EqualTo(0));
            Assert.That(Commodore1351MouseOption.PortOf(Commodore1351MouseOption.Port1), Is.EqualTo(1));
            Assert.That(Commodore1351MouseOption.PortOf(Commodore1351MouseOption.Port2), Is.EqualTo(2));
        }

        /// <summary>Anything else is refused with a message that names the three values and what was given.</summary>
        [Test]
        public void PortOf_RefusesAnUnknownValue()
        {
            System.ArgumentException? error = Assert.Throws<System.ArgumentException>(() => Commodore1351MouseOption.PortOf("port3"));
            Assert.That(error!.Message, Does.Contain("none, port1 or port2"));
            Assert.That(error.Message, Does.Contain("port3"));
            Assert.That(() => Commodore1351MouseOption.PortOf(""), Throws.InstanceOf<System.ArgumentException>());
        }

        /// <summary>The value for a port reads back as that port; the value list holds exactly the three.</summary>
        [Test]
        public void ValueOf_IsTheOppositeOfPortOf_AndTheListHoldsEveryValue()
        {
            for (int port = 0; port <= 2; port++)
            {
                Assert.That(Commodore1351MouseOption.PortOf(Commodore1351MouseOption.ValueOf(port)), Is.EqualTo(port));
            }
            Assert.That(() => Commodore1351MouseOption.ValueOf(3), Throws.InstanceOf<System.ArgumentOutOfRangeException>());
            Assert.That(Commodore1351MouseOption.Values, Is.EqualTo("none|port1|port2"));
        }

        /// <summary>A switch on the command line: "--mouse=port2" is taken, another switch is left alone.</summary>
        [Test]
        public void TryReadArg_TakesOnlyTheMouseSwitch()
        {
            Assert.That(Commodore1351MouseOption.TryReadArg("--mouse=port2", out int port), Is.True);
            Assert.That(port, Is.EqualTo(2));
            Assert.That(Commodore1351MouseOption.TryReadArg("--MOUSE= none ", out port), Is.True);
            Assert.That(port, Is.EqualTo(0));
            Assert.That(Commodore1351MouseOption.TryReadArg("--column=80", out port), Is.False);
            Assert.That(() => Commodore1351MouseOption.TryReadArg("--mouse=com1", out port), Throws.InstanceOf<System.ArgumentException>());
        }
    }
}
