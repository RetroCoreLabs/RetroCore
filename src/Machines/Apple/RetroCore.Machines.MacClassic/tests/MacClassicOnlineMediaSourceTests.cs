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

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// Every catalogue entry in this package says where its software lives online. The shipped list
    /// (<c>Sources/online-sources.json</c> in the catalogue package) names each machine by its
    /// <c>[Machine]</c> id, so each class needs its own entry; this test fails the moment a new
    /// variant is added without one, or an entry loses a source.
    /// </summary>
    [TestFixture]
    public sealed class MacClassicOnlineMediaSourceTests
    {
        private const string SiteId = "internetarchive";

        private const string Root = "collection:softwarelibrary_mac";

        [Test]
        public void EveryMachineClass_DeclaresTheInternetArchiveCollection()
        {
            Type[] types = typeof(MacClassicMachine).Assembly.GetTypes();
            int checkedCount = 0;
            for (int i = 0; i < types.Length; i++)
            {
                Type t = types[i];
                if (t.IsAbstract || t.GetCustomAttributes(typeof(MachineAttribute), inherit: false).Length == 0)
                {
                    continue;
                }
                MediaSourceDeclaration[] sources = ShippedOnlineSources.LoadShipped().ForMachine(MediaCatalogueRegistry.MachineIdOf(t));
                Assert.That(sources.Length, Is.EqualTo(1), t.Name + " declares no online source");
                MediaSourceDeclaration source = sources[0];
                Assert.That(source.SiteId, Is.EqualTo(SiteId), t.Name);
                Assert.That(source.Root, Is.EqualTo(Root), t.Name);
                checkedCount++;
            }
            Assert.That(checkedCount, Is.EqualTo(4), "the catalogue entries in this package on 2026-10-31");
        }
    }
}
