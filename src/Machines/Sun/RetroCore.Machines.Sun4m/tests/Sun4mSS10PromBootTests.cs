//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// Boots the SPARCstation 10 on its real Sun PROM (<c>ss10_v2.25_rom</c>, OBP 2.25) to the
    /// <c>ok</c> prompt on ttya.
    /// </summary>
    /// <remarks>
    /// The PROM starts a system by itself: with a new NVRAM it goes to the network, and its request
    /// for an address has no end when nobody answers. A person at a real machine without a disk or
    /// a network stops it with L1-A, or, when the console is a terminal on ttya, with a BREAK, and
    /// gets the PROM's prompt. So the BREAK is needed: without one of the two there is no prompt.
    /// </remarks>
    [TestFixture]
    public class Sun4mSS10PromBootTests
    {
        /// <summary>
        /// The network start of <c>ss10_v2.25_rom</c> ends in <c>ok</c> after L1-A, and a second one, with the console on ttya, after a BREAK.
        /// </summary>
        [Test]
        public void SunProm_ReachesOkPrompt_OnTheSs10()
        {
            Sun4mSuperSparcTerminal person = new Sun4mSuperSparcTerminal("ss10", "ss10_v2.25_rom");
            person.StartToTheNetwork();
            person.StopWithL1A();
            person.StopANetworkStartWithBreak();
        }

        /// <summary>
        /// The NVRAM keeps the settings: after <c>setenv</c> a second start does not set its defaults again, and comes to <c>ok</c> too.
        /// </summary>
        /// <remarks>
        /// The first start finds an empty NVRAM and sets <c>diag-switch?</c> to true, with which every
        /// later start runs the whole power-on self test. An owner who does not want to wait for that
        /// turns it off, as here.
        /// </remarks>
        [Test]
        public void ASecondStartWithSavedSettings_ReachesOkPrompt()
        {
            Sun4mSuperSparcTerminal person = new Sun4mSuperSparcTerminal("ss10", "ss10_v2.25_rom");
            person.StartToTheNetwork();
            Assert.That(person.Text, Does.Contain("Setting NVRAM parameters to default values."));
            person.StopWithL1A();
            person.Clear();
            person.TypeLineOnKeyboard("setenv diag-switch? false");
            person.ExpectOk("setenv");

            person.StartToTheNetwork();
            Assert.That(person.Text, Does.Contain("SPARCstation 10 (1 X 390Z50)"));
            Assert.That(person.Text, Does.Not.Contain("Setting NVRAM parameters"));
            person.StopWithL1A();
        }

        /// <summary>
        /// The second start as everybody has it, with <c>diag-switch?</c> true as the first one left it: the whole power-on self test runs without an error, and the machine comes to <c>ok</c>.
        /// </summary>
        [Test]
        public void ASecondStart_PassesTheWholeSelfTest_AndReachesOkPrompt()
        {
            Sun4mSuperSparcTerminal person = new Sun4mSuperSparcTerminal("ss10", "ss10_v2.25_rom");
            person.StartToTheNetwork();
            person.StopWithL1A();

            person.StartToTheNetwork();

            string first = "MMU Context Table Reg Test";
            string last = "TOD Registers Test";
            Assert.That(person.Text, Does.Contain(first).And.Contain(last), "the first and the last test ran");
            Assert.That(person.Text, Does.Not.Contain("ERROR").And.Not.Contain("FAILED").And.Not.Contain("Unexpected"));
            Assert.That(person.Text, Does.Contain("SPARCstation 10 (1 X 390Z50)"));
            person.StopWithL1A();
        }
    }
}
