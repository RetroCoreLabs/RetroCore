//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Terminal.Decoder;
using NUnit.Framework;

namespace RetroCore.Chips.Terminal.Tests
{
    /// <summary>Smoke tests for the termcap parser.</summary>
    [TestFixture]
    public class TermcapTests
    {
        [Test]
        public void Load_ParsesBooleanAndNumericCapabilities()
        {
            Termcap tc = new Termcap();
            int count = tc.LoadTermcapDefinition(":co#80:li#25:am:pt:");

            Assert.That(count, Is.GreaterThanOrEqualTo(2));
            Assert.That(tc.GetCapability("co"), Is.EqualTo("80"));
            Assert.That(tc.GetCapability("li"), Is.EqualTo("25"));
            Assert.That(tc.GetCapability("am"), Is.EqualTo("true"));
            Assert.That(tc.GetCapability("pt"), Is.EqualTo("true"));
        }

        [Test]
        public void GetCapability_Unknown_ReturnsNull()
        {
            Termcap tc = new Termcap();
            tc.LoadTermcapDefinition(":co#80:");
            Assert.That(tc.GetCapability("zz"), Is.Null);
        }
    }
}
