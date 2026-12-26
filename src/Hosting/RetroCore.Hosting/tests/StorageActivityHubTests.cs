//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Machines.Base.Storage;

using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// Verifies the storage activity hub pulses on block access, decays over time, and clears
    /// its slots on detach.
    /// </summary>
    [TestFixture]
    public sealed class StorageActivityHubTests
    {
        /// <summary>
        /// Reading a mounted in-memory device drives that drive's LED to full activity.
        /// </summary>
        [Test]
        public void BlockRead_PulsesActivityForThatDrive()
        {
            MachineStorageManager manager = new MachineStorageManager(new FileSystemStorageBackend());
            manager.MountFromData("floppy0", 0, "disk.img", new byte[1024], readOnly: false);

            StorageActivityHub hub = new StorageActivityHub();
            hub.Attach(manager);

            // ReadBlockInto is the zero-copy read path real controllers use; it is the one that
            // raises BlockActivity (the allocating ReadBlock overload does not).
            manager.ReadBlockInto("floppy0", 0, 0, new byte[256], 0, 256);

            List<StorageActivitySample> samples = new List<StorageActivitySample>();
            hub.Snapshot(samples);

            Assert.That(samples.Count, Is.EqualTo(1));
            Assert.That(samples[0].ControllerId, Is.EqualTo("floppy0"));
            Assert.That(samples[0].Unit, Is.Zero);
            Assert.That(samples[0].Level, Is.EqualTo(1.0f));
            Assert.That(samples[0].LastWasWrite, Is.False);
        }

        /// <summary>
        /// A write marks the most recent access as a write.
        /// </summary>
        [Test]
        public void BlockWrite_MarksLastAccessAsWrite()
        {
            MachineStorageManager manager = new MachineStorageManager(new FileSystemStorageBackend());
            manager.MountFromData("scsi0", 1, "hd.img", new byte[2048], readOnly: false);

            StorageActivityHub hub = new StorageActivityHub();
            hub.Attach(manager);

            manager.WriteBlock("scsi0", 1, 0, new byte[256]);

            List<StorageActivitySample> samples = new List<StorageActivitySample>();
            hub.Snapshot(samples);

            Assert.That(samples.Count, Is.EqualTo(1));
            Assert.That(samples[0].LastWasWrite, Is.True);
        }

        /// <summary>
        /// Decay fades activity toward zero and snaps small levels to exactly zero.
        /// </summary>
        [Test]
        public void Decay_FadesActivityToZero()
        {
            MachineStorageManager manager = new MachineStorageManager(new FileSystemStorageBackend());
            manager.MountFromData("floppy0", 0, "disk.img", new byte[1024], readOnly: false);

            StorageActivityHub hub = new StorageActivityHub();
            hub.Attach(manager);
            manager.ReadBlockInto("floppy0", 0, 0, new byte[64], 0, 64);

            // Many decay ticks must drive the level to a hard zero (snap threshold).
            for (int i = 0; i < 50; i++)
            {
                hub.Decay(0.5f);
            }

            List<StorageActivitySample> samples = new List<StorageActivitySample>();
            hub.Snapshot(samples);

            Assert.That(samples.Count, Is.EqualTo(1));
            Assert.That(samples[0].Level, Is.EqualTo(0.0f));
        }

        /// <summary>
        /// Detaching the hub clears its known drives so stale LEDs do not linger.
        /// </summary>
        [Test]
        public void Detach_ClearsSlots()
        {
            MachineStorageManager manager = new MachineStorageManager(new FileSystemStorageBackend());
            manager.MountFromData("floppy0", 0, "disk.img", new byte[1024], readOnly: false);

            StorageActivityHub hub = new StorageActivityHub();
            hub.Attach(manager);
            manager.ReadBlockInto("floppy0", 0, 0, new byte[64], 0, 64);

            hub.Detach();

            List<StorageActivitySample> samples = new List<StorageActivitySample>();
            hub.Snapshot(samples);
            Assert.That(samples.Count, Is.Zero);

            // Activity after detach must not be recorded.
            manager.ReadBlockInto("floppy0", 0, 0, new byte[64], 0, 64);
            hub.Snapshot(samples);
            Assert.That(samples.Count, Is.Zero);
        }
    }
}
