//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Persistence;
using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Validation of the battery-backed RAM (NVRAM) persistence: the MMU's
    /// <see cref="IBatteryBackedMemory"/> contract, dirty tracking, in-memory snapshot round-trip,
    /// the on-disk save/restore via the framework, and the warm-start cold-format suppression.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdNvramTests
    {
        /// <summary>
        /// The machine holds no ROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when a required ROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(CommodoreLcdMachine));
        }

        [Test]
        public void Mmu_IsBatteryBacked_FullRam()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            IBatteryBackedMemory nv = machine.Mmu;
            Assert.That(nv.NvramId, Is.EqualTo("nvram"));
            Assert.That(nv.NvramSize, Is.EqualTo(0x20000), "The whole 128 KB RAM is battery-backed.");
        }

        [Test]
        public void Machine_RegistersTheNvramRegion()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            IReadOnlyList<IBatteryBackedMemory> regions = machine.GetNonVolatileMemories();
            bool found = false;
            for (int i = 0; i < regions.Count; i++)
                if (ReferenceEquals(regions[i], machine.Mmu)) found = true;
            Assert.That(found, Is.True, "The MMU's RAM must be registered for persistence.");
        }

        [Test]
        public void DirtyFlag_SetByGuestWrite_NotByRestore()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            IBatteryBackedMemory nv = machine.Mmu;
            nv.ClearNvramDirty();

            machine.Bus.WriteMemory(0x0400, 0x42); // guest RAM write
            Assert.That(nv.NvramDirty, Is.True, "A guest RAM write must mark the NVRAM dirty.");

            nv.ClearNvramDirty();
            nv.LoadNvramSnapshot(new byte[0x20000]); // restore must NOT dirty
            Assert.That(nv.NvramDirty, Is.False, "Restoring a snapshot must not mark the NVRAM dirty.");
        }

        [Test]
        public void Snapshot_RoundTrips()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Bus.WriteMemory(0x0500, 0xC3);

            byte[] snap = machine.SaveNvram();
            machine.Bus.WriteMemory(0x0500, 0x00); // clobber
            Assert.That(machine.Bus.ReadMemory(0x0500), Is.EqualTo(0x00));

            machine.Mmu.LoadNvramSnapshot(snap);
            Assert.That(machine.Bus.ReadMemory(0x0500), Is.EqualTo(0xC3), "Snapshot must restore RAM contents.");
        }

        [Test]
        public void SaveNonVolatileMemory_IsNoOp_UnlessPersistenceEnabled()
        {
            // Test-isolation guarantee: a non-persistent machine (the default) must NEVER touch disk, even
            // when asked to force-save. Persistence is an explicit host opt-in (PersistStateAcrossSessions).
            string dir = Path.Combine(Path.GetTempPath(), "clcd-nvram-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                CommodoreLcdMachine machine = new CommodoreLcdMachine { NvramDirectoryOverride = dir };
                machine.Bus.WriteMemory(0x0123, 0xAB);
                int saved = machine.SaveNonVolatileMemory(force: true);
                Assert.That(saved, Is.EqualTo(0), "A non-persistent machine must not write NVRAM.");
                Assert.That(File.Exists(Path.Combine(dir, "nvram.bin")), Is.False, "No NVRAM file may be created.");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            }
        }

        [Test]
        public void LoadNonVolatileMemory_RestoresAFileByteForByte()
        {
            // The framework load plumbing restores a region's bytes verbatim from its file. (The SAVE side
            // is exercised by the suspend/resume tests, which stamp the KERNAL validity marker.)
            string dir = Path.Combine(Path.GetTempPath(), "clcd-nvram-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(dir);
                byte[] image = new byte[0x20000];
                image[0x0123] = 0xAB;
                File.WriteAllBytes(Path.Combine(dir, "nvram.bin"), image);

                CommodoreLcdMachine machine = new CommodoreLcdMachine { NvramDirectoryOverride = dir };
                int restored = machine.LoadNonVolatileMemory();
                Assert.That(restored, Is.GreaterThan(0), "The saved region must be restored.");
                Assert.That(machine.Bus.ReadMemory(0x0123), Is.EqualTo(0xAB), "Restored RAM must match the file.");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            }
        }

        [Test]
        public void ColdStart_ForcesFormat_WarmStartDoesNot()
        {
            // A fresh machine with no NVRAM is a cold start → the keyboard forces the clean-init combo.
            CommodoreLcdMachine cold = new CommodoreLcdMachine();
            Assert.That(cold.Keyboard.ColdStart, Is.True);

            // Restoring an NVRAM image is a warm start → no force-format; the KERNAL restores instead.
            cold.RestoreNvram(new byte[0x20000]);
            Assert.That(cold.Keyboard.ColdStart, Is.False);
        }
    }
}
