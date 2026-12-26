//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Machines.Base.Activity;

using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests.Activity
{
    /// <summary>
    /// Tests for the central <see cref="DeviceActivityHub"/>: registration, pulse vs. held-level
    /// behaviour, and the rule that a held (motor-on) lamp does not fade while active.
    /// </summary>
    [TestFixture]
    public class DeviceActivityHubTests
    {
        private static DeviceActivitySample Find(DeviceActivityHub hub, string id)
        {
            List<DeviceActivitySample> dest = new List<DeviceActivitySample>();
            hub.Snapshot(dest);
            for (int i = 0; i < dest.Count; i++)
            {
                if (dest[i].Id == id)
                {
                    return dest[i];
                }
            }

            Assert.Fail("indicator '" + id + "' not found in snapshot");
            return default;
        }

        [Test]
        public void Register_IsIdempotent_AndSnapshotPreservesOrder()
        {
            DeviceActivityHub hub = new DeviceActivityHub();
            hub.Register("floppy:0", "Drive 1", "floppy", DeviceActivityCategory.Floppy, DeviceActivityMode.Pulse);
            hub.Register("floppy:0", "Drive 1", "floppy", DeviceActivityCategory.Floppy, DeviceActivityMode.Pulse); // dup ignored
            hub.Register("serial0:tx", "COM1 TX", "serial0", DeviceActivityCategory.SerialTransmit, DeviceActivityMode.Pulse);

            List<DeviceActivitySample> dest = new List<DeviceActivitySample>();
            hub.Snapshot(dest);

            Assert.That(dest.Count, Is.EqualTo(2));
            Assert.That(dest[0].Id, Is.EqualTo("floppy:0"));
            Assert.That(dest[1].Id, Is.EqualTo("serial0:tx"));
        }

        [Test]
        public void Pulse_LightsThenFadesToZero()
        {
            DeviceActivityHub hub = new DeviceActivityHub();
            hub.Register("floppy:0", "Drive 1", "floppy", DeviceActivityCategory.Floppy, DeviceActivityMode.Pulse);

            hub.Pulse("floppy:0");
            Assert.That(Find(hub, "floppy:0").Level, Is.EqualTo(1.0f));

            // Repeated decay must drive a momentary pulse all the way to dark.
            for (int i = 0; i < 50; i++)
            {
                hub.Decay();
            }

            Assert.That(Find(hub, "floppy:0").Level, Is.EqualTo(0.0f));
        }

        [Test]
        public void HeldLevelLamp_StaysLitThroughDecay_UntilCleared()
        {
            DeviceActivityHub hub = new DeviceActivityHub();
            hub.Register("disk:0", "Drive 1", "disk", DeviceActivityCategory.Floppy, DeviceActivityMode.Pulse);

            hub.SetActive("disk:0", true);   // motor on
            for (int i = 0; i < 20; i++)
            {
                hub.Decay();                 // a motor-on lamp must NOT fade while spinning
            }

            DeviceActivitySample on = Find(hub, "disk:0");
            Assert.That(on.IsActive, Is.True);
            Assert.That(on.Level, Is.EqualTo(1.0f));

            hub.SetActive("disk:0", false);  // motor off → now it may fade
            for (int i = 0; i < 50; i++)
            {
                hub.Decay();
            }

            DeviceActivitySample off = Find(hub, "disk:0");
            Assert.That(off.IsActive, Is.False);
            Assert.That(off.Level, Is.EqualTo(0.0f));
        }

        [Test]
        public void UnknownId_IsIgnored_NoThrow()
        {
            DeviceActivityHub hub = new DeviceActivityHub();
            Assert.DoesNotThrow(() => hub.Pulse("nope:0"));
            Assert.DoesNotThrow(() => hub.SetActive("nope:0", true));

            List<DeviceActivitySample> dest = new List<DeviceActivitySample>();
            hub.Snapshot(dest);
            Assert.That(dest.Count, Is.EqualTo(0));
        }

        // The lock-free pulse handle must give the host the same levels, decay for decay, as
        // Pulse(id): one hub driven each way, read after every step.
        [Test]
        public void PulseHandle_GivesTheSameLevelsAsPulseById()
        {
            DeviceActivityHub byId = new DeviceActivityHub();
            DeviceActivityHub byHandle = new DeviceActivityHub();
            byId.Register("ata0:0", "Disk 1", "ata0", DeviceActivityCategory.HardDisk, DeviceActivityMode.Pulse);
            byHandle.Register("ata0:0", "Disk 1", "ata0", DeviceActivityCategory.HardDisk, DeviceActivityMode.Pulse);
            DeviceActivityPulse? handle = byHandle.FindPulse("ata0:0");
            Assert.That(handle, Is.Not.Null);

            // Pulse on steps 0, 1 and 7; decay on every step, a snapshot between some of them.
            for (int step = 0; step < 30; step++)
            {
                if (step == 0 || step == 1 || step == 7)
                {
                    byId.Pulse("ata0:0");
                    handle!.Pulse();
                }
                if (step % 3 == 0)
                {
                    Assert.That(Find(byHandle, "ata0:0").Level, Is.EqualTo(Find(byId, "ata0:0").Level), "snapshot before decay, step " + step);
                }
                byId.Decay();
                byHandle.Decay();
                Assert.That(Find(byHandle, "ata0:0").Level, Is.EqualTo(Find(byId, "ata0:0").Level), "after decay, step " + step);
            }
        }

        [Test]
        public void FindPulse_UnknownId_IsNull_AndTheVersionMovesOnEveryChange()
        {
            DeviceActivityHub hub = new DeviceActivityHub();
            Assert.That(hub.FindPulse("ata0:0"), Is.Null);

            int v0 = hub.Version;
            hub.Register("ata0:0", "Disk 1", "ata0", DeviceActivityCategory.HardDisk, DeviceActivityMode.Pulse);
            int v1 = hub.Version;
            hub.Register("ata0:0", "Disk 1", "ata0", DeviceActivityCategory.HardDisk, DeviceActivityMode.Pulse);
            Assert.That(hub.Version, Is.EqualTo(v1), "a duplicate registration changes nothing");
            hub.Unregister("ata0:0");
            int v2 = hub.Version;
            hub.Clear();
            Assert.That(v1, Is.Not.EqualTo(v0));
            Assert.That(v2, Is.Not.EqualTo(v1));
            Assert.That(hub.Version, Is.Not.EqualTo(v2));
        }
    }
}
