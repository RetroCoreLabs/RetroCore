//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// Phase 2 disk-image mount tests — mounting a real CoCo / NitrOS-9 <c>.dsk</c>
    /// into the WD179x through the StorageManager block-device path. Ignored when
    /// no disk image is present in the machine's Disks media folder.
    /// </summary>
    [TestFixture]
    [Category("Coco")]
    [Category("Floppy")]
    public class CocoDiskMountTests
    {
        private static string? FindDisk()
        {
            string dir = RetroCorePaths.GetMediaPath("Coco", MachineMediaType.Disks);
            if (!Directory.Exists(dir)) return null;
            // Prefer a NitrOS-9 40-track image; otherwise any .dsk.
            foreach (string pattern in new[] { "*40d_1*.dsk", "*coco3*.dsk", "*.dsk" })
            {
                string[] hits = Directory.GetFiles(dir, pattern);
                if (hits.Length > 0) return hits[0];
            }
            return null;
        }

        [Test]
        public void MountsRealDiskImage_IntoDrive0()
        {
            string? disk = FindDisk();
            if (disk == null)
                Assert.Ignore("No .dsk image in the Coco Disks media folder.");

            Coco3Machine machine = new Coco3Machine();
            byte[] bytes = File.ReadAllBytes(disk!);

            bool mounted = machine.MountDisk(0, Path.GetFileName(disk!), bytes, writeProtected: true);
            Assert.That(mounted, Is.True,
                $"the WD179x should auto-identify and mount {Path.GetFileName(disk!)} ({bytes.Length} bytes)");
        }
    }
}
