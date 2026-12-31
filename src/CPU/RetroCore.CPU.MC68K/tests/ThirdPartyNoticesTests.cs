// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.IO;
using System.Reflection;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// The licences of the code this package is based on ask for their notices in every copy. A program
    /// shipped as one file has no folder beside it, so the DLL itself must carry them.
    /// </summary>
    [TestFixture]
    public class ThirdPartyNoticesTests
    {
        [Test]
        public void TheDll_CarriesTheNoticesOfMusashiAndMame()
        {
            Assembly assembly = typeof(MC68KCpu).Assembly;
            using Stream? stream = assembly.GetManifestResourceStream("RetroCore.CPU.MC68K.THIRD-PARTY-NOTICES.txt");
            Assert.That(stream, Is.Not.Null, "THIRD-PARTY-NOTICES.txt is not embedded in the DLL.");

            using StreamReader reader = new StreamReader(stream!);
            string text = reader.ReadToEnd();
            Assert.Multiple(() =>
            {
                Assert.That(text, Does.Contain("Copyright © 1998-2001 Karl Stenerud"));
                Assert.That(text, Does.Contain("The above copyright notice and this permission notice shall be included in"));
                Assert.That(text, Does.Contain("Copyright R. Belmont, Hans Ostermeyer, Sven Schnelle"));
                Assert.That(text, Does.Contain("2. Redistributions in binary form must reproduce the above copyright"));
            });
        }
    }
}
