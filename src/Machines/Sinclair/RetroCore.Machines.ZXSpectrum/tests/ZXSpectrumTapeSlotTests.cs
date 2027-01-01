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
using RetroCore.Machines.Base;
using RetroCore.Machines.ZXSpectrum.Tape;

using NUnit.Framework;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// The Spectrum cassette is a storage slot in the shared registry, reached through a
    /// <see cref="MachineBase"/> reference like every other machine's media. Before 2026-10-31 the
    /// machine declared a Tapes folder but registered no slot, so the Storage window had no
    /// cassette row and a tape could only go in by drag-and-drop.
    /// </summary>
    [TestFixture]
    public sealed class ZXSpectrumTapeSlotTests
    {
        [Test]
        public void TapeSlot_IsListed_ThroughMachineBase()
        {
            MachineBase machine = new ZXSpectrumMachine();

            IReadOnlyList<StorageSlotDescriptor> slots = machine.GetStorageSlots();

            Assert.That(slots.Count, Is.EqualTo(1));
            Assert.That(slots[0].SlotId, Is.EqualTo(ZXSpectrumMachine.TapeSlotId));
            Assert.That(slots[0].MediaCategory, Is.EqualTo(MachineMediaType.Tapes));
            Assert.That(slots[0].FileExtensions, Is.EqualTo(new[] { ".tap", ".tzx", ".pzx", ".csw" }), "the four kinds of tape file this machine reads");
        }

        [Test]
        public void MountFile_InsertsAndPlaysTheTape_UnmountTakesItOut()
        {
            string path = Path.Combine(Path.GetTempPath(), "RetroCoreZxTapeSlot-" + Guid.NewGuid().ToString("N") + ".tap");
            File.WriteAllBytes(path, TapFile.Write(new[] { TapFile.MakeBlock(0xFF, new byte[16]) }));
            try
            {
                ZXSpectrumMachine spectrum = new ZXSpectrumMachine();
                MachineBase machine = spectrum;

                Assert.That(machine.IsMounted(ZXSpectrumMachine.TapeSlotId, 0), Is.False, "no tape at power-on");
                Assert.That(machine.MountFile(ZXSpectrumMachine.TapeSlotId, 0, path, false, null), Is.True);
                Assert.That(machine.IsMounted(ZXSpectrumMachine.TapeSlotId, 0), Is.True);
                Assert.That(spectrum.HasTape, Is.True);
                Assert.That(spectrum.TapeDeck.IsPlaying, Is.True, "inserted the same way as a dropped .tap, which starts playing");
                Assert.That(machine.GetMountInfo(ZXSpectrumMachine.TapeSlotId, 0), Is.Not.Null);

                Assert.That(machine.Unmount(ZXSpectrumMachine.TapeSlotId, 0), Is.True);
                Assert.That(machine.IsMounted(ZXSpectrumMachine.TapeSlotId, 0), Is.False);
                Assert.That(spectrum.HasTape, Is.False);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Test]
        public void MountFile_RefusesAFileThatIsNotATape()
        {
            string path = Path.Combine(Path.GetTempPath(), "RetroCoreZxTapeSlot-" + Guid.NewGuid().ToString("N") + ".tap");
            // A one-byte file has no two-byte length prefix, so it parses into no tape block.
            File.WriteAllBytes(path, new byte[] { 0x01 });
            try
            {
                MachineBase machine = new ZXSpectrumMachine();

                Assert.That(machine.MountFile(ZXSpectrumMachine.TapeSlotId, 0, path, false, null), Is.False);
                Assert.That(machine.IsMounted(ZXSpectrumMachine.TapeSlotId, 0), Is.False);
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
