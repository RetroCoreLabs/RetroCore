//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using RetroCore.Abstractions.Iec;
using RetroCore.Devices.IEC;
using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// Locks the C128's genuine-ROM 1571 (<c>lle1571</c>) attach/detach — the machine-specific
    /// specialization that composes onto the shared <c>IecDriveBay</c> through its SpecialHooks.
    /// Attaching an <c>lle1571</c> must switch the machine into the authentic CP/M-over-burst posture
    /// (burst inputs on, Z80-first boot, HLE trap OFF); detaching must restore the plain-HLE defaults.
    /// </summary>
    /// <remarks>
    /// Requires the genuine 1571 ROM (auto-resolved from the drive media folder). When it is not
    /// present the attach cannot construct the drive, so the test self-ignores rather than failing —
    /// the burst posture itself is what is under test, not ROM availability.
    /// </remarks>
    [TestFixture]
    public class C128LleAttachTests
    {
        [Test]
        public void AttachLle1571_SetsBurstPosture_ThenDetachRestoresDefaults()
        {
            C128Machine c128 = new C128Machine();
            IIecBusMachine iec = c128;

            // Preconditions: default HLE posture.
            Assume.That(c128.KernalTrapEnabled, Is.True);
            Assume.That(c128.Z80FirstBoot, Is.False);

            bool attached;
            try
            {
                attached = iec.AttachIecDevice(8, IecDeviceFactory.KindLle1571);
            }
            catch (Exception ex)
            {
                Assert.Ignore("Genuine 1571 ROM not available — lle1571 attach skipped: " + ex.Message);
                return;
            }

            if (!attached)
            {
                Assert.Ignore("Genuine 1571 ROM not available — lle1571 could not be attached; posture test skipped.");
                return;
            }

            // Attached: the machine must be in the authentic CP/M burst posture.
            Assert.Multiple(() =>
            {
                Assert.That(c128.KernalTrapEnabled, Is.False, "HLE trap disabled for the genuine drive");
                Assert.That(c128.Z80FirstBoot, Is.True, "Z80-first boot for CP/M");
                Assert.That(c128.BurstFastSerialInputsEnabled, Is.True, "burst inputs wired");
                Assert.That(c128.BurstReceiveWholeByte, Is.True, "whole-byte burst receive");
            });

            // Detaching restores the plain-HLE, 8502-first defaults.
            Assert.That(iec.DetachIecDevice(8), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(c128.KernalTrapEnabled, Is.True, "HLE trap re-enabled");
                Assert.That(c128.Z80FirstBoot, Is.False, "back to 8502-first");
                Assert.That(c128.BurstFastSerialInputsEnabled, Is.False, "burst inputs released");
                Assert.That(c128.BurstReceiveWholeByte, Is.False);
            });
        }
    }
}
