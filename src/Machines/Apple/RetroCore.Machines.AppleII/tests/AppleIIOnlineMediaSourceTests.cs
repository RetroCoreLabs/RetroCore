//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using RetroCore.Abstractions.Machines;
using RetroCore.Media.Catalogue;

using NUnit.Framework;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// Every catalogue entry in this package says where its software lives online. The shipped list
    /// (<c>Sources/online-sources.json</c> in the catalogue package) names each machine by its
    /// <c>[Machine]</c> id, so each class needs its own entry; this test fails the moment a new
    /// variant is added without one, or an entry loses a source.
    /// </summary>
    /// <remarks>
    /// The Internet Archive Apple II library, A Woz-a-day (2 834 .woz, measured 2026-10-31), the
    /// Asimov mirror's games tree read from its site_files.txt index, and Demozoo demos.
    /// Demozoo needs the user's own key from 1 November 2026 (apikey in online-sources.json).
    /// </remarks>
    [TestFixture]
    public sealed class AppleIIOnlineMediaSourceTests
    {
        private static readonly string[] s_expected =
        {
            "internetarchive:collection:softwarelibrary_apple",
            "internetarchive:collection:wozaday",
            "folderindex:https://mirrors.apple2.org.za/ftp.apple.asimov.net/images/games/",
            // Added 2026-11-01: six more branches of the same mirror, read from the same index file.
            "folderindex:https://mirrors.apple2.org.za/ftp.apple.asimov.net/images/masters/",
            "folderindex:https://mirrors.apple2.org.za/ftp.apple.asimov.net/images/educational/",
            "folderindex:https://mirrors.apple2.org.za/ftp.apple.asimov.net/images/productivity/",
            "folderindex:https://mirrors.apple2.org.za/ftp.apple.asimov.net/images/programming/",
            "folderindex:https://mirrors.apple2.org.za/ftp.apple.asimov.net/images/disk_utils/",
            "folderindex:https://mirrors.apple2.org.za/ftp.apple.asimov.net/images/demos/",
            "demozoo:platform=67&production_type=1",
        };

        [Test]
        public void EveryMachineClass_DeclaresItsWebArchives()
        {
            Type[] types = typeof(AppleIIMachine).Assembly.GetTypes();
            int checkedCount = 0;
            for (int i = 0; i < types.Length; i++)
            {
                Type t = types[i];
                if (t.IsAbstract || t.GetCustomAttributes(typeof(MachineAttribute), inherit: false).Length == 0)
                {
                    continue;
                }
                MediaSourceDeclaration[] sources = ShippedOnlineSources.LoadShipped().ForMachine(MediaCatalogueRegistry.MachineIdOf(t));
                Assert.That(sources.Length, Is.EqualTo(s_expected.Length), t.Name + " does not declare every online source");
                for (int j = 0; j < s_expected.Length; j++)
                {
                    Assert.That(Declares(sources, s_expected[j]), Is.True, t.Name + " lacks " + s_expected[j]);
                }
                checkedCount++;
            }
            Assert.That(checkedCount, Is.EqualTo(7), "the catalogue entries in this package on 2026-10-31");
        }

        private static bool Declares(MediaSourceDeclaration[] sources, string siteAndRoot)
        {
            for (int i = 0; i < sources.Length; i++)
            {
                MediaSourceDeclaration a = sources[i];
                if (a.SiteId + ":" + a.Root == siteAndRoot)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
