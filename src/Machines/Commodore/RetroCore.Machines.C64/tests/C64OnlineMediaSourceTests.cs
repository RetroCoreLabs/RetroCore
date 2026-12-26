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

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// Every catalogue entry in this package says where its software lives online. The shipped list
    /// (<c>Sources/online-sources.json</c> in the catalogue package) names each machine by its
    /// <c>[Machine]</c> id, so each class needs its own entry; this test fails the moment a new
    /// variant is added without one, or an entry loses a source.
    /// </summary>
    /// <remarks>
    /// The Internet Archive C64 library and its eight sub-collections (each gives a category), the
    /// Ultimate Tape Archive for .tap, and Demozoo demos and intros; counts measured 2026-10-31
    /// are in the shipped list's descriptions.
    /// Demozoo needs the user's own key from 1 November 2026 (apikey in online-sources.json).
    /// Added 2026-11-01: the c64 tree of a zimmers mirror, read from its ALLFILES index.
    /// </remarks>
    [TestFixture]
    public sealed class C64OnlineMediaSourceTests
    {
        private static readonly string[] s_expected =
        {
            "internetarchive:collection:softwarelibrary_c64",
            "internetarchive:collection:softwarelibrary_c64_games",
            "internetarchive:collection:softwarelibrary_c64_demos",
            "internetarchive:collection:softwarelibrary_c64_musicdisks",
            "internetarchive:collection:softwarelibrary_c64_cracktros",
            "internetarchive:collection:softwarelibrary_c64_diskmags_scene",
            "internetarchive:collection:softwarelibrary_c64_cracks",
            "internetarchive:collection:softwarelibrary_c64_educational",
            "internetarchive:collection:softwarelibrary_c64_applications",
            "internetarchive:collection:ultimatetapearchive",
            "demozoo:platform=3&production_type=1",
            "demozoo:platform=3&production_type=4",
            "folderindex:https://retro-bobbel.de/zimmers/cbm/c64/",
        };

        [Test]
        public void EveryMachineClass_DeclaresItsWebArchives()
        {
            Type[] types = typeof(C64Machine).Assembly.GetTypes();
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
            Assert.That(checkedCount, Is.EqualTo(1), "the catalogue entries in this package on 2026-10-31");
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
