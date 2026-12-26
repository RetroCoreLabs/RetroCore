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

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Every catalogue entry in this package says where its software lives online. The shipped list
    /// (<c>Sources/online-sources.json</c> in the catalogue package) names each machine by its
    /// <c>[Machine]</c> id, so each class needs its own entry; this test fails the moment a new
    /// variant is added without one, or an entry loses a source.
    /// </summary>
    [TestFixture]
    public sealed class PCATOnlineMediaSourceTests
    {
        private const string SiteId = "internetarchive";

        private const string Root = "collection:softwarelibrary_msdos";

        // Added 2026-10-31: The Good Old Days floppy collection, 3534 titles with a raw disk image
        // each, listed out of their 7z by the archive (InternetArchiveProvider.ParseArchiveListing).
        private const string TgodRoot = "collection:TGODFloppyCollection";

        // Added 2026-11-01: two plain folders of raw PC floppies, robots.txt checked by hand.
        private const string IrataRoot = "https://apps.irata.online/IBM_PC/";

        private const string VtdaRoot = "https://vtda.org/bits/floppy_images/PC/Bootdisks/allbootdisks/";

        // Added 2026-11-02: five archive items with the protected-mode systems the 286 and 386
        // run - MINIX 2.0, IBM PC Xenix 1.00 and 2.00, SCO Xenix 286/386, the QNX 4.0 demo.
        private const string OsRoot = "identifier:(minix-2.0-combo-1440kB OR ibm-pc-xenix-1.00 OR ibm-pc-xenix-2.00 OR sco-xenix-86-286-3860-collection OR qnx-v4.0-demo-disc)";

        [Test]
        public void EveryMachineClass_DeclaresTheInternetArchiveCollection()
        {
            Type[] types = typeof(PcAt286Machine).Assembly.GetTypes();
            int checkedCount = 0;
            for (int i = 0; i < types.Length; i++)
            {
                Type t = types[i];
                if (t.IsAbstract || t.GetCustomAttributes(typeof(MachineAttribute), inherit: false).Length == 0)
                {
                    continue;
                }
                MediaSourceDeclaration[] sources = ShippedOnlineSources.LoadShipped().ForMachine(MediaCatalogueRegistry.MachineIdOf(t));
                Assert.That(sources.Length, Is.EqualTo(5), t.Name + " declares the MS-DOS library, the TGOD floppy collection, IRATA, VTDA and the MINIX/Xenix/QNX items");
                bool msdos = false;
                bool tgod = false;
                bool irata = false;
                bool vtda = false;
                bool os = false;
                for (int j = 0; j < sources.Length; j++)
                {
                    MediaSourceDeclaration source = sources[j];
                    msdos |= source.SiteId == SiteId && source.Root == Root;
                    tgod |= source.SiteId == SiteId && source.Root == TgodRoot;
                    irata |= source.SiteId == "folderindex" && source.Root == IrataRoot;
                    vtda |= source.SiteId == "folderindex" && source.Root == VtdaRoot;
                    os |= source.SiteId == SiteId && source.Root == OsRoot;
                }
                Assert.That(msdos, Is.True, t.Name + " lacks the MS-DOS library");
                Assert.That(tgod, Is.True, t.Name + " lacks the TGOD floppy collection");
                Assert.That(irata, Is.True, t.Name + " lacks the IRATA floppies");
                Assert.That(vtda, Is.True, t.Name + " lacks the VTDA boot disks");
                Assert.That(os, Is.True, t.Name + " lacks the MINIX, Xenix and QNX items");
                checkedCount++;
            }
            // Four machine models: pcat286, pcat386, pcat486 (AMI board) and pcat486-cs4031
            // (the Chips and Technologies CS4031 board, added after 2026-10-31, when this
            // count was 3). Raised to 4 on 2026-11-10 at the owner's decision.
            Assert.That(checkedCount, Is.EqualTo(4), "the catalogue entries in this package on 2026-11-10");
        }
    }
}
