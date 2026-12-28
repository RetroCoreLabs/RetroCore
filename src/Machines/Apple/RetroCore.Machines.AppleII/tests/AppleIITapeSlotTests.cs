//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Base.Cassette;
using RetroCore.Machines.Base;

using NUnit.Framework;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// The Apple II cassette port is a storage slot in the shared registry. Before 2026-10-31 the
    /// machine had a working cassette (<see cref="AppleCassette"/>) and a Tapes folder, but no slot,
    /// so the Storage window showed only the Disk II drive and a tape went in only through the
    /// <c>--tape</c> flag or a dropped <c>.wav</c>.
    /// </summary>
    [TestFixture]
    public sealed class AppleIITapeSlotTests
    {
        private const string TapeSlot = "tape";

        [Test]
        public void TapeSlot_IsListed_BesideTheDiskDrive()
        {
            MachineBase machine = new AppleIIMachine();

            IReadOnlyList<StorageSlotDescriptor> slots = machine.GetStorageSlots();

            int tapes = 0;
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].SlotId == TapeSlot)
                {
                    tapes++;
                    Assert.That(slots[i].MediaCategory, Is.EqualTo(MachineMediaType.Tapes));
                    Assert.That(slots[i].FileExtensions, Is.EqualTo(new[] { ".wav", ".cas" }));
                }
            }
            Assert.That(tapes, Is.EqualTo(1));
        }

        [Test]
        public void MountFile_RawPayload_PutsATapeIn_UnmountTakesItOut()
        {
            string path = Path.Combine(Path.GetTempPath(), "RetroCoreA2TapeSlot-" + Guid.NewGuid().ToString("N") + ".cas");
            File.WriteAllBytes(path, new byte[] { 0xA9, 0x01, 0x60 });
            try
            {
                AppleIIMachine apple = new AppleIIMachine();
                MachineBase machine = apple;

                Assert.That(machine.IsMounted(TapeSlot, 0), Is.False, "no tape at power-on");
                Assert.That(machine.MountFile(TapeSlot, 0, path, false, null), Is.True);
                Assert.That(apple.Cassette.IsMounted, Is.True);
                Assert.That(apple.Cassette.IsPlaying, Is.True, "a payload tape starts playing, as with --tape");

                Assert.That(machine.Unmount(TapeSlot, 0), Is.True);
                Assert.That(apple.Cassette.IsMounted, Is.False);
                Assert.That(machine.IsMounted(TapeSlot, 0), Is.False);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Test]
        public void Eject_KeepsWhatTheGuestRecorded()
        {
            AppleCassette cassette = new AppleCassette(1_022_727);
            long cycles = 0;
            cassette.SetCpuCycleSource(() => cycles);
            cassette.MountPayload(new byte[] { 0x00 });
            cycles = 100;
            cassette.ToggleOutput();
            cycles = 400;
            cassette.ToggleOutput();
            int recorded = cassette.RecordedHalfCycles.Count;
            Assert.That(recorded, Is.GreaterThan(0), "the TAPEOUT toggles were recorded");

            Assert.That(cassette.Eject(), Is.True);
            Assert.That(cassette.IsMounted, Is.False);
            Assert.That(cassette.RecordedHalfCycles.Count, Is.EqualTo(recorded), "ejecting the tape does not wipe the record side");
            Assert.That(cassette.Eject(), Is.False, "nothing left to eject");
        }
    }
}
