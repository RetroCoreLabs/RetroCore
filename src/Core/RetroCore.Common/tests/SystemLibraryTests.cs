//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Reflection;
using NUnit.Framework;

namespace RetroCore.Common.Tests
{
    /// <summary>A system library is found by the name with the version, as Linux packages have it.</summary>
    [TestFixture]
    public class SystemLibraryTests
    {
        private const string NoSuchLibrary = "retrocore-no-such-library";

        /// <summary>The C library stands in for SDL: every Linux with the GNU C library has it.</summary>
        [Test]
        [Platform("Linux")]
        public void TryLoad_FallsBackToTheNameWithTheVersion()
        {
            bool found = SystemLibrary.TryLoad(Assembly.GetExecutingAssembly(), NoSuchLibrary, null, "libc.so.6", out IntPtr handle);

            Assert.That(found, Is.True);
            Assert.That(handle, Is.Not.EqualTo(IntPtr.Zero));
        }

        /// <summary>A library that is not there is reported as not found, without an exception.</summary>
        [Test]
        public void TryLoad_NeitherName_IsFalse()
        {
            Assert.That(SystemLibrary.TryLoad(Assembly.GetExecutingAssembly(), NoSuchLibrary, null, "libretrocore-no-such.so.0", out _), Is.False);
        }
    }
}
