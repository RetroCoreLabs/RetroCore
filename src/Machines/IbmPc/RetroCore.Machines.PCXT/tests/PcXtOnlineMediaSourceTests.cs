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

namespace RetroCore.Machines.PCXT.Tests
{
    /// <summary>
    /// The generic 8086 (PC/XT) says where its software lives online.
    /// </summary>
    /// <remarks>
    /// The shipped list (<c>Sources/online-sources.json</c> in the catalogue package) names each
    /// machine by its <c>[Machine]</c> id. This test fails the moment the machine loses one of its
    /// two folder sources, or a second machine class appears in this package without an entry.
    /// </remarks>
    [TestFixture]
    public sealed class PcXtOnlineMediaSourceTests
    {
        private const string SiteId = "folderindex";

        // Added 2026-11-01: raw IBM PC floppies, the same folder the PC/AT models use. No robots.txt.
        private const string IrataRoot = "https://apps.irata.online/IBM_PC/";

        // Added 2026-11-01: DOS boot floppies; robots.txt asks for Crawl-delay: 60.
        private const string VtdaRoot = "https://vtda.org/bits/floppy_images/PC/Bootdisks/allbootdisks/";

        [Test]
        public void EveryMachineClass_DeclaresTheIrataAndVtdaFolders()
        {
            Type[] types = typeof(PcXtMachine).Assembly.GetTypes();
            int checkedCount = 0;
            for (int i = 0; i < types.Length; i++)
            {
                Type t = types[i];
                if (t.IsAbstract || t.GetCustomAttributes(typeof(MachineAttribute), inherit: false).Length == 0)
                {
                    continue;
                }
                MediaSourceDeclaration[] sources = ShippedOnlineSources.LoadShipped().ForMachine(MediaCatalogueRegistry.MachineIdOf(t));
                Assert.That(sources.Length, Is.EqualTo(2), t.Name + " declares IRATA and VTDA");
                bool irata = false;
                bool vtda = false;
                for (int j = 0; j < sources.Length; j++)
                {
                    MediaSourceDeclaration source = sources[j];
                    Assert.That(source.SiteId, Is.EqualTo(SiteId), t.Name);
                    irata |= source.Root == IrataRoot;
                    vtda |= source.Root == VtdaRoot;
                }
                Assert.That(irata, Is.True, t.Name + " lacks the IRATA floppies");
                Assert.That(vtda, Is.True, t.Name + " lacks the VTDA boot disks");
                checkedCount++;
            }
            Assert.That(checkedCount, Is.EqualTo(1), "the catalogue entries in this package on 2026-11-01");
        }
    }
}
