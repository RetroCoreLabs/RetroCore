//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#nullable enable

using NUnit.Framework;
using RetroCore.Common;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Session;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// A machine that sets the number base of the program, as the ND-100 sets octal, takes it away with it.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class MachineSessionNumberBaseTests
    {
        private Numeric.NumericPresentation _before;
        private MachineSession _session = null!;

        [SetUp]
        public void SetUp()
        {
            _before = Numeric.currentNumericPresentation;
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Hex;
            _session = new MachineSession(Make);
        }

        [TearDown]
        public void TearDown() => Numeric.currentNumericPresentation = _before;

        [Test]
        public void TheNextMachine_DoesNotGetTheBaseOfTheOneBefore()
        {
            _session.Attach(Entry("octal"));
            Assert.That(Numeric.currentNumericPresentation, Is.EqualTo(Numeric.NumericPresentation.Octal));

            _session.Switch(Entry("plain"));
            Assert.That(Numeric.currentNumericPresentation, Is.EqualTo(Numeric.NumericPresentation.Hex));

            _session.Switch(Entry("octal"));
            _session.Detach();
            Assert.That(Numeric.currentNumericPresentation, Is.EqualTo(Numeric.NumericPresentation.Hex));
        }

        [Test]
        public void ABaseTheUserChose_Stays()
        {
            _session.Attach(Entry("octal"));
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Decimal;
            _session.Switch(Entry("plain"));
            Assert.That(Numeric.currentNumericPresentation, Is.EqualTo(Numeric.NumericPresentation.Decimal));

            _session.Detach();
            Assert.That(Numeric.currentNumericPresentation, Is.EqualTo(Numeric.NumericPresentation.Decimal));
        }

        private static object Make(MachineCatalogueEntry entry)
        {
            if (entry.Id == "octal") Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            return new object();
        }

        private static MachineCatalogueEntry Entry(string id) => new MachineCatalogueEntry { Id = id };
    }
}
