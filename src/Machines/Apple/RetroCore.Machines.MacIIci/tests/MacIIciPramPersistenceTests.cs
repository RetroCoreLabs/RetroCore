//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Paths;
using RetroCore.Chips.Apple.RTC;
using RetroCore.Machines.MacIIci;
using RetroCore.Machines.Macintosh.Tests;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// End-to-end tests for the generic battery-backed-memory persistence framework, exercised through
    /// the Mac IIci PRAM: the machine registers its RTC's PRAM, the framework saves it to a file in the
    /// machine's NVRAM folder, and a freshly constructed machine restores it — emulating the coin cell
    /// that keeps PRAM alive across power cycles on real hardware.
    /// </summary>
    [TestFixture]
    public class MacIIciPramPersistenceTests
    {
        private string _tempDir = string.Empty;

        [SetUp]
        public void SetUp()
        {
            // A unique scratch directory per test so the suite never touches the user's real machine home.
            _tempDir = Path.Combine(Path.GetTempPath(), "retrocore-pram-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); }
            catch (IOException) { /* best-effort cleanup */ }
        }

        [Test]
        public void Machine_registers_its_pram_as_battery_backed_memory()
        {
            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig());
            var nvrams = machine.GetNonVolatileMemories();
            Assert.That(nvrams.Count, Is.EqualTo(1), "the IIci must register exactly its PRAM");
            Assert.That(nvrams[0].NvramId, Is.EqualTo("pram"));
            Assert.That(nvrams[0].NvramSize, Is.EqualTo(256));
        }

        [Test]
        public void Save_writes_pram_bin_into_the_nvram_directory()
        {
            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig());
            machine.NvramDirectoryOverride = _tempDir;

            // Seed a recognisable PRAM image and force a save (LoadPramSnapshot does not mark dirty).
            byte[] known = MakePattern();
            machine.Rtc.LoadPramSnapshot(known);

            int saved = machine.SaveNonVolatileMemory(force: true);

            Assert.That(saved, Is.EqualTo(1));
            string path = Path.Combine(_tempDir, "pram.bin");
            Assert.That(File.Exists(path), Is.True, "pram.bin must be written into the NVRAM directory");
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(known), "the file must hold the PRAM image");
        }

        [Test]
        public void Saved_pram_is_restored_into_a_freshly_constructed_machine()
        {
            byte[] known = MakePattern();

            // Machine A — seed + save to the scratch NVRAM directory.
            MacIIciMachine a = new MacIIciMachine(new MacIIciMachineConfig());
            a.NvramDirectoryOverride = _tempDir;
            a.Rtc.LoadPramSnapshot(known);
            Assert.That(a.SaveNonVolatileMemory(force: true), Is.EqualTo(1));

            // Machine B — a brand-new instance restores the saved PRAM from the same directory.
            MacIIciMachine b = new MacIIciMachine(new MacIIciMachineConfig());
            b.NvramDirectoryOverride = _tempDir;
            int loaded = b.LoadNonVolatileMemory();

            Assert.That(loaded, Is.EqualTo(1), "the saved PRAM must be restored");
            Assert.That(b.Rtc.GetPramSnapshot(), Is.EqualTo(known), "B's PRAM must match what A saved");
        }

        [Test]
        public void Save_skips_unchanged_pram_unless_forced()
        {
            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig());
            machine.NvramDirectoryOverride = _tempDir;

            // LoadPramSnapshot seeds content but does NOT mark the region dirty (it's not a guest write).
            machine.Rtc.LoadPramSnapshot(MakePattern());

            Assert.That(machine.SaveNonVolatileMemory(force: false), Is.EqualTo(0),
                "an unchanged (not-dirty) PRAM must not be rewritten");
            Assert.That(File.Exists(Path.Combine(_tempDir, "pram.bin")), Is.False);

            Assert.That(machine.SaveNonVolatileMemory(force: true), Is.EqualTo(1),
                "force must write it regardless of the dirty flag");
        }

        [Test]
        public void Loading_from_an_empty_directory_is_a_harmless_noop()
        {
            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig());
            machine.NvramDirectoryOverride = _tempDir; // empty — no pram.bin yet
            Assert.That(machine.LoadNonVolatileMemory(), Is.EqualTo(0), "no file → nothing restored, no throw");
        }

        [Test]
        public void Autosave_coalesces_writes_and_fires_only_after_the_tick_window()
        {
            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig());
            machine.NvramDirectoryOverride = _tempDir;
            machine.NvramAutoSaveTickInterval = 1000; // small window so the test is fast

            string path = Path.Combine(_tempDir, "pram.bin");

            // Nothing dirty yet → servicing does nothing, no file.
            Assert.That(machine.ServiceNonVolatileMemory(5000), Is.EqualTo(0));
            Assert.That(File.Exists(path), Is.False);

            // A real guest PRAM write (through the RTC serial pins) marks it dirty — but writing the
            // byte must NOT itself save a file (that's the "don't save every byte" requirement).
            WritePramByteSerial(machine.Rtc, regAddr: 16, value: 0x77);
            Assert.That(machine.GetNonVolatileMemories()[0].NvramDirty, Is.True);
            Assert.That(File.Exists(path), Is.False, "a guest byte write must not immediately persist");

            // Before the window elapses, no save.
            Assert.That(machine.ServiceNonVolatileMemory(400), Is.EqualTo(0));
            Assert.That(machine.ServiceNonVolatileMemory(400), Is.EqualTo(0)); // 800 < 1000
            Assert.That(File.Exists(path), Is.False, "must not save before the tick window elapses");

            // Crossing the window persists exactly once and clears the dirty flag.
            Assert.That(machine.ServiceNonVolatileMemory(400), Is.EqualTo(1)); // 1200 >= 1000
            Assert.That(File.Exists(path), Is.True);
            Assert.That(machine.GetNonVolatileMemories()[0].NvramDirty, Is.False, "saved → no longer dirty");

            // Further servicing with no new writes does nothing.
            Assert.That(machine.ServiceNonVolatileMemory(5000), Is.EqualTo(0));
        }

        [Test]
        public void Autosave_interval_zero_disables_periodic_autosave()
        {
            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig());
            machine.NvramDirectoryOverride = _tempDir;
            machine.NvramAutoSaveTickInterval = 0; // disabled

            WritePramByteSerial(machine.Rtc, regAddr: 16, value: 0x77);
            Assert.That(machine.ServiceNonVolatileMemory(10_000_000), Is.EqualTo(0),
                "periodic autosave disabled → ServiceNonVolatileMemory never writes");
            Assert.That(File.Exists(Path.Combine(_tempDir, "pram.bin")), Is.False);
        }

        // The ROM's own routines set the date and the settings, read them back and compare.
        [Test]
        public void TheRom_SetsAndReadsTheDateAndTheSettings()
        {
            MacIIciMachine machine = StartWithRom();

            MacRomClockCalls.SetAndReadTheDateAndTheSettings(machine, machine.Cpu68030, machine.Bus, machine.Rtc);
        }

        // The chip counts, and its one-second line makes the ROM count with it.
        [Test]
        public void TheClockTheDateAndTheTicks_GoAtTheirRate()
        {
            MacIIciMachine machine = StartWithRom();

            MacRomClockCalls.LetTenSecondsPass(machine, machine.Cpu68030, machine.Bus, machine.Rtc);
        }

        private MacIIciMachine StartWithRom()
        {
            string home = RetroCorePaths.GetMachineHome(typeof(MacIIciMachine));
            MacIIciMachine machine = new MacIIciMachine();
            machine.NvramDirectoryOverride = _tempDir;
            if (!machine.TryLoadRomFromDirectory(home))
            {
                Assert.Ignore("The ROM of the Macintosh IIci is not under " + home + ".");
            }
            machine.Reset();
            // 60 million instructions reach the question-mark disk.
            for (int i = 0; i < 60; i++) machine.Run(1_000_000);
            return machine;
        }

        private static byte[] MakePattern()
        {
            byte[] b = new byte[256];
            for (int i = 0; i < b.Length; i++) b[i] = (byte)(i ^ 0x5A);
            return b;
        }

        /// <summary>
        /// Drive the RTC's bit-serial pins (CE/CLK/DATA) to write one classic-PRAM byte, exactly as the
        /// Mac VIA does — the only path that marks the PRAM dirty.
        /// </summary>
        private static void WritePramByteSerial(MacRTC rtc, int regAddr, byte value)
        {
            rtc.SetEnable(true);
            ShiftInByte(rtc, (byte)(((regAddr & 0x1F) << 2) | 0x01)); // write-command byte
            ShiftInByte(rtc, value);
            rtc.SetEnable(false);
        }

        private static void ShiftInByte(MacRTC rtc, byte b)
        {
            for (int i = 7; i >= 0; i--)
            {
                bool bit = ((b >> i) & 1) != 0;
                rtc.SetClock(false);
                rtc.SetDataIn(bit);
                rtc.SetClock(true);
                rtc.SetClock(false);
            }
        }
    }
}
