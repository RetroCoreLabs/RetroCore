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

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// Every catalogue entry in this package says where its software lives online. The shipped list
    /// (<c>Sources/online-sources.json</c> in the catalogue package) names each machine by its
    /// <c>[Machine]</c> id, so each class needs its own entry; this test fails the moment a new
    /// variant is added without one, or an entry loses a source.
    /// </summary>
    /// <remarks>
    /// Internet Archive Atari ST games, measured 2026-10-31: 884 items, every one a .st disk
    /// image; Demozoo demos; and the SidecarTridge floppy database, one CSV per first letter,
    /// every row an .st disk (read 2026-11-01).
    /// Demozoo needs the user's own key from 1 November 2026 (apikey in online-sources.json).
    /// </remarks>
    [TestFixture]
    public sealed class AtariSTOnlineMediaSourceTests
    {
        private static readonly string[] s_expected =
        {
            "internetarchive:collection:softwarelibrary_atari_st_games",
            "demozoo:platform=9&production_type=1",
            "listpage:https://ataristdb.sidecartridge.com/db/a.csv",
        };

        [Test]
        public void EveryMachineClass_DeclaresItsWebArchives()
        {
            Type[] types = typeof(AtariSTMachine).Assembly.GetTypes();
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
            Assert.That(checkedCount, Is.EqualTo(2), "the catalogue entries in this package on 2026-10-31");
        }

        [Test]
        public void TheAtariST_TakesWhatTheSidecarTridgeDatabaseServes()
        {
            AtariSTMachine machine = new AtariSTMachine("1040", null);

            Assert.That(MediaSlotMatcher.AcceptedExtensions(machine), Does.Contain("st"));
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
