//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Common;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The ND-100's cards get their I/O port numbers from tables written in octal ("300" for
    /// the console terminal). The tables are read with the number base the program shows
    /// numbers in at that moment, so the machine must have set that base to octal before it
    /// builds its cards - as the machine in the old repository did.
    /// </summary>
    /// <remarks>
    /// The terminal card's table is read once, the first time a terminal card is made in the
    /// program. So this test can only show the fault when it is the first test that builds an
    /// ND-100 (run alone it failed before the machine set the base first); after another test
    /// has built one, the table is already read and the test passes either way.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class ND100MachineCardAddressTests
    {
        private Numeric.NumericPresentation _before;

        [SetUp]
        public void SetUp()
        {
            _before = Numeric.currentNumericPresentation;
        }

        [TearDown]
        public void TearDown()
        {
            Numeric.currentNumericPresentation = _before;
        }

        [Test]
        public void AMachineBuiltWhileNumbersAreShownInHex_HasItsConsoleOnPort300Octal()
        {
            // What a program is in when no ND-100 has been built in it yet.
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Hex;

            ND100Machine machine = new ND100Machine(MachineEnvironment.Test);

            // 305 octal (0xC5) is the console's output data port.
            Assert.That(machine.Bus.WriteIOWord(0xC5, 0x41), Is.True, "the console card answers port 305 octal");
            Assert.That(machine.Bus.WriteIOWord(0x305, 0x41), Is.False, "and nothing answers port 305 read as hex");
        }
    }
}
