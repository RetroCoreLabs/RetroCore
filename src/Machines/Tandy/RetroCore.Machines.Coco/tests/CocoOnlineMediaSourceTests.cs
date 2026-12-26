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

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// Every catalogue entry in this package says where its software lives online. The shipped list
    /// (<c>Sources/online-sources.json</c> in the catalogue package) names each machine by its
    /// <c>[Machine]</c> id, so each class needs its own entry; this test fails the moment a new
    /// variant is added without one, or an entry loses a source.
    /// </summary>
    /// <remarks>
    /// World of Dragon's CoCo section, two Internet Archive collections measured 2026-10-31:
    /// softwarelibrary_coco2 (120 .ccc cartridges, 26 .dsk) and basic-games-coco (163 .dsk), and
    /// the Color Computer Archive's disk games (2 872 zips).
    /// </remarks>
    [TestFixture]
    public sealed class CocoOnlineMediaSourceTests
    {
        private static readonly string[] s_expected =
        {
            "worldofdragon:downloads/Software/CoCo",
            "internetarchive:collection:softwarelibrary_coco2",
            "internetarchive:collection:basic-games-coco",
            "folderindex:https://colorcomputerarchive.com/repo/Disks/Games/",
        };

        [Test]
        public void EveryMachineClass_DeclaresItsWebArchives()
        {
            Type[] types = typeof(Coco3Machine).Assembly.GetTypes();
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
            Assert.That(checkedCount, Is.EqualTo(3), "the catalogue entries in this package on 2026-10-31");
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
