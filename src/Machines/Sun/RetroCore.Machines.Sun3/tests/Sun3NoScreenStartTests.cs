//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// A Sun-3 started with no screen and no keyboard (a host with no window asks for it through
    /// <see cref="IScreenOptionalMachine"/>): the PROM finds neither and writes its console on ttya.
    /// </summary>
    [TestFixture]
    public class Sun3NoScreenStartTests
    {
        /// <summary>
        /// The default Sun-3/60 has its bwtwo and its keyboard; after RemoveScreenAndKeyboard it has
        /// neither, the PROM's banner comes out on ttya, and the PROM reports no keyboard type.
        /// </summary>
        [Test]
        [Timeout(120000)]
        public void RemoveScreenAndKeyboard_ThePromWritesItsConsoleOnTtya()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            IScreenOptionalMachine screenOptional = machine;
            Assert.That(screenOptional.HasScreen, Is.True, "the default Sun-3/60 has its bwtwo");
            Assert.That(machine.KeyboardConnected, Is.True);

            screenOptional.RemoveScreenAndKeyboard();
            Assert.That(screenOptional.HasScreen, Is.False);
            Assert.That(machine.KeyboardConnected, Is.False);

            StringBuilder ttya = new StringBuilder();
            machine.SccConsole.OnChannelATransmit += b => ttya.Append((char)b);
            const int batch = 4096;
            long retired = 0;
            while (retired < 150_000_000 && ttya.ToString().IndexOf("Testing", System.StringComparison.Ordinal) < 0)
            {
                long n = machine.Run(batch);
                if (n == 0 || machine.M68K.State.HaltedFlag != 0) break;
                retired += n;
            }

            string text = ttya.ToString();
            TestContext.Out.WriteLine(text);
            Assert.That(text, Does.Contain("Sun Workstation"), "the PROM banner on ttya");
            Assert.That(text, Does.Not.Contain("Type-4 Keyboard"), "no keyboard answered the PROM's probe");
        }

        /// <summary>
        /// Putting a screen back with the display option brings the keyboard back too.
        /// </summary>
        [Test]
        public void AScreenPutBack_BringsItsKeyboardBack()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.RemoveScreenAndKeyboard();
            Assert.That(machine.TryApplyDisplayMode("bw"), Is.True);
            Assert.That(machine.HasScreen, Is.True);
            Assert.That(machine.KeyboardConnected, Is.True);
        }
    }
}
