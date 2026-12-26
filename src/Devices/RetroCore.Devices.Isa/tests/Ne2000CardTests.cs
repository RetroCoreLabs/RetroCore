//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Buses.Isa;

namespace RetroCore.Devices.Isa.Tests
{
    /// <summary>
    /// The NE2000 on its own, in no machine: the card's own factory settings (300h, IRQ 3), as
    /// Ronny decided on 2026-11-16. The machine's defaults and the station address are tested in
    /// the PC/AT package (<c>PcAtNe2000DefaultsTests</c>).
    /// </summary>
    [TestFixture]
    public class Ne2000CardTests
    {
        /// <summary>
        /// The card's factory settings are its own: I/O base 300h and IRQ 3.
        /// </summary>
        [Test]
        public void Card_FactorySettings_Are300hAndIrq3()
        {
            IsaJumperSettings factory = IsaJumperSettings.Defaults(typeof(Ne2000Card));
            Assert.That(factory.Get(Ne2000Card.IoJumper), Is.EqualTo("300"));
            Assert.That(factory.Get(Ne2000Card.IrqJumper), Is.EqualTo("3"));
        }
    }
}
