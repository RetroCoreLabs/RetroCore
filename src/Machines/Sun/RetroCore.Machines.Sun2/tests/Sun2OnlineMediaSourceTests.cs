//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Sun2.Tests.Fixtures;
using RetroCore.Media.Catalogue;

using NUnit.Framework;

namespace RetroCore.Machines.Sun2.Tests
{
    /// <summary>
    /// The Sun-2/120 says where its software lives online and can mount what that place serves;
    /// the Sun-2/50, which has no slot to mount it on, is given nothing.
    /// </summary>
    /// <remarks>
    /// The shipped list (<c>Sources/online-sources.json</c> in the catalogue package) names each
    /// machine by its <c>[Machine]</c> id. Both sources, added 2026-11-01, are on the UK Mirror
    /// Service: the NetBSD 5.1 disk image for a Sun-2/120, a gzipped <c>.img</c> that the catalogue
    /// unpacks after the download, and the bitsavers SunOS 3.5 install tapes as SIMH <c>.tap</c>.
    /// When the Sun-2/50 gets a SCSI slot, the last test fails, and the sources should be given to
    /// it too.
    /// </remarks>
    [TestFixture]
    public sealed class Sun2OnlineMediaSourceTests
    {
        private const string NetBsdRoot = "https://www.mirrorservice.org/pub/NetBSD/arch/sun2/tme/";

        private const string BitsaversRoot = "https://www.mirrorservice.org/sites/www.bitsavers.org/bits/Sun/sun2/";

        [Test]
        public void TheSun2_120_DeclaresTheNetBsdDiskAndTheSunOsTapes_AndTheSun2_50_Nothing()
        {
            ShippedOnlineSources shipped = ShippedOnlineSources.LoadShipped();

            MediaSourceDeclaration[] sources = shipped.ForMachine(MediaCatalogueRegistry.MachineIdOf(typeof(Sun2Machine)));
            MediaSourceDeclaration[] model50 = shipped.ForMachine(MediaCatalogueRegistry.MachineIdOf(typeof(Sun2Model50Machine)));

            Assert.That(sources.Length, Is.EqualTo(2), "the Sun-2/120 declares the NetBSD disk and the SunOS tapes");
            Assert.That(sources[0].SiteId, Is.EqualTo("folderindex"));
            Assert.That(sources[0].Root, Is.EqualTo(NetBsdRoot));
            Assert.That(sources[1].SiteId, Is.EqualTo("folderindex"));
            Assert.That(sources[1].Root, Is.EqualTo(BitsaversRoot));
            Assert.That(model50, Is.Empty, "the Sun-2/50 has nothing to mount a disk on");
        }

        [Test]
        public void TheSun2_120_TakesWhatTheSourcesServe()
        {
            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");

            string[] accepted = MediaSlotMatcher.AcceptedExtensions(machine);

            Assert.That(accepted, Does.Contain("img"), "the SCSI slot takes the unpacked NetBSD disk");
            Assert.That(accepted, Does.Contain("tap"), "the SCSI slot takes the SIMH tapes");
        }

        [Test]
        public void TheSun2_50_HasNoSlot_SoNoSourceIsGivenToIt()
        {
            Sun2Machine machine = Sun2TestFixtureFactory.Create("50");

            Assert.That(MediaSlotMatcher.AcceptedExtensions(machine), Is.Empty, "a disk slot on the Sun-2/50 means the NetBSD source should be given to it too");
        }
    }
}
