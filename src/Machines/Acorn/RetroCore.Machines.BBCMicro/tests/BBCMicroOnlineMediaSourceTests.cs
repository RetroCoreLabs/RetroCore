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

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// Every catalogue entry in this package says where its software lives online. The shipped list
    /// (<c>Sources/online-sources.json</c> in the catalogue package) names each machine by its
    /// <c>[Machine]</c> id, so each class needs its own entry; this test fails the moment a new
    /// variant is added without one, or an entry loses a source.
    /// </summary>
    /// <remarks>
    /// bbcmicro.co.uk, the Complete BBC Micro Games Archive, read through its search page; about
    /// 4600 .ssd disc images. The Internet Archive has no BBC library (measured 2026-10-31).
    /// And Demozoo demos, and Stairway to Hell's list of 1 608 disk zips, each holding one .ssd
    /// (read 2026-11-01). bbcmicro.co.uk's robots.txt forbids every robot, so in the program the
    /// first source is refused; the list page source is the one that works.
    /// Demozoo needs the user's own key from 1 November 2026 (apikey in online-sources.json).
    /// </remarks>
    [TestFixture]
    public sealed class BBCMicroOnlineMediaSourceTests
    {
        private static readonly string[] s_expected =
        {
            "bbcmicro:games",
            "demozoo:platform=66&production_type=1",
            "listpage:https://www.stairwaytohell.com/bbc/archive/diskimages/reclist.php?sort=name&filter=.zip",
        };

        [Test]
        public void EveryMachineClass_DeclaresItsWebArchives()
        {
            Type[] types = typeof(BBCMicroMachine).Assembly.GetTypes();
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
            Assert.That(checkedCount, Is.EqualTo(5), "the catalogue entries in this package on 2026-10-31");
        }

        [Test]
        public void TheBbcMicro_TakesWhatStairwayToHellServes()
        {
            // Each Stairway to Hell zip holds one .ssd disk; the zip is opened after the download.
            BBCMicroMachine machine = new BBCMicroMachine();

            Assert.That(MediaSlotMatcher.AcceptedExtensions(machine), Does.Contain("ssd"));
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
