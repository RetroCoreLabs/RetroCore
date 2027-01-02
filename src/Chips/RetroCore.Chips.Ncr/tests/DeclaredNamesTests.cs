//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// The names in this package and in its tests are written as the C# standard of the repository wants them.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class DeclaredNamesTests
    {
        /// <summary>
        /// No type, member or parameter has an underscore inside its name, a wrong first letter or a wrong prefix.
        /// </summary>
        [Test]
        public void Package_HasOnlyRightNames()
        {
            Assert.That(DeclaredNamesCheck.WrongNames(typeof(RetroCore.Chips.Ncr.SCSI.NCR53C90.NCR53C90).Assembly, "RetroCore.Chips.Ncr"), Is.Empty);
        }

        /// <summary>
        /// The same for the tests; only the test methods themselves may have underscores.
        /// </summary>
        [Test]
        public void Tests_HaveOnlyRightNames()
        {
            Assert.That(DeclaredNamesCheck.WrongNames(typeof(DeclaredNamesTests).Assembly, "RetroCore.Chips.Ncr.Tests"), Is.Empty);
        }
    }
}
