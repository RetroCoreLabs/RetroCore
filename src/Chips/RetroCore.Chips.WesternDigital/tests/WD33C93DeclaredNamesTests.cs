//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// The names of the WD33C93A and of its tests are written as the C# standard of the repository wants them.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class WD33C93DeclaredNamesTests
    {
        /// <summary>
        /// No type, member or parameter has an underscore inside its name, a wrong first letter or a wrong prefix.
        /// </summary>
        [Test]
        public void Package_HasOnlyRightNames()
        {
            Assert.That(DeclaredNamesCheck.WrongNames(typeof(RetroCore.Chips.WesternDigital.SCSI.WD33C93.WD33C93A).Assembly, "RetroCore.Chips.WesternDigital.SCSI"), Is.Empty);
        }

        /// <summary>
        /// The same for the tests of the WD33C93A; only the test methods themselves may have underscores.
        /// </summary>
        [Test]
        public void Tests_HaveOnlyRightNames()
        {
            Assert.That(DeclaredNamesCheck.WrongNames(typeof(WD33C93ATests)), Is.Empty);
            Assert.That(DeclaredNamesCheck.WrongNames(typeof(ScriptedTarget)), Is.Empty);
            Assert.That(DeclaredNamesCheck.WrongNames(typeof(ChipBaseClassTests)), Is.Empty);
        }
    }
}
