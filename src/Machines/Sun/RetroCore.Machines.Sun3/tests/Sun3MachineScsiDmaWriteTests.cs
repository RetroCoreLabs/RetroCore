//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Smoke tests for the Sun-3 SCSI DMA write path. Verifies that bytes
    /// delivered through <c>Sun3Machine.ScsiDmaWrite</c> (the callback the
    /// NCR5380 invokes during DATA OUT) actually end up in RAM at the
    /// expected physical address. Catches regressions in the
    /// <c>_typedBus.WritePhysical(pa, SpaceObmem, value)</c> dispatch vs the
    /// legacy <c>_ram.WriteFast(pa, val)</c> direct poke.
    /// </summary>
    /// <remarks>
    /// Symptom this fixture exists to detect: SunOS 4.1.1 boots, mounts root
    /// RW, then immediately corrupts the disk image (fsck finds "UNKNOWN
    /// FILE TYPE I=27456"). If our SCSI DMA writes land in RAM but the
    /// kernel reads back different bytes -- or if our writes silently get
    /// dropped by an overlay shadow -- this catches it.
    /// </remarks>
    [TestFixture]
    public sealed class Sun3MachineScsiDmaWriteTests
    {
        // ScsiDmaWrite is private; we go through the chip-level callback
        // the Sun3SIBoard would normally invoke. The board's DmaWrite
        // delegate IS set by Sun3Machine.ctor (line 545) to the private
        // ScsiDmaWrite method.

        [Test]
        public void ScsiDmaWrite_NoSDVMA_LandsBytesInRamAtFlatPa()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");

            // SDVMA off (default cold reset). Then the dvmaAddr is treated
            // as a direct physical address into OBMEM RAM.
            byte[] expected = new byte[] { 0xDE, 0xAD, 0xBE, 0xEF, 0xCA, 0xFE, 0xBA, 0xBE };
            const uint baseAddr = 0x0010_0000u; // 1 MB into RAM, well clear of vectors

            for (int i = 0; i < expected.Length; i++)
            {
                machine.Scsi.DmaWrite!.Invoke(baseAddr + (uint)i, expected[i]);
            }

            // Verify each byte round-trips via the same physical bus the
            // CPU would use to read from OBMEM.
            var bus = (RetroCore.SystemBus.SystemBus)machine.M68K.Bus!;
            for (int i = 0; i < expected.Length; i++)
            {
                byte got = bus.ReadPhysical(baseAddr + (uint)i, Sun3Machine.SpaceObmem);
                Assert.That(got, Is.EqualTo(expected[i]),
                    "SCSI DMA write byte " + i + " at PA 0x" + (baseAddr + i).ToString("X8")
                    + ": expected 0x" + expected[i].ToString("X2") + ", read back 0x" + got.ToString("X2")
                    + ". Suggests _typedBus.WritePhysical doesn't actually update OBMEM RAM the same way the kernel reads it.");
            }
        }
    }
}
