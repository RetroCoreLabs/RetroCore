//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>What the window program says when a Linux system library is missing.</summary>
    [TestFixture]
    public sealed class MissingLibrariesTests
    {
        /// <summary>The missing library and its package are named, and only those.</summary>
        [Test]
        public void WithoutFontconfig_TheLibraryAndThePackageAreNamed()
        {
            IReadOnlyList<string> problems = MissingLibraries.Problems(name => name != "libfontconfig.so.1");

            string text = string.Join("\n", problems);
            Assert.That(text, Does.Contain("libfontconfig.so.1").And.Contain("sudo apt install libfontconfig1\n"));
            Assert.That(text, Does.Not.Contain("libX11"));
        }

        /// <summary>One command installs all that is missing.</summary>
        [Test]
        public void WithoutAny_OneCommandInstallsThemAll()
        {
            IReadOnlyList<string> problems = MissingLibraries.Problems(_ => false);

            Assert.That(problems, Has.Some.EqualTo("Debian and Ubuntu: sudo apt install libfontconfig1 libx11-6 libice6 libsm6"));
        }

        /// <summary>Nothing is said when nothing is missing.</summary>
        [Test]
        public void WithAll_NothingIsSaid()
        {
            Assert.That(MissingLibraries.Problems(_ => true), Is.Empty);
        }
    }
}
