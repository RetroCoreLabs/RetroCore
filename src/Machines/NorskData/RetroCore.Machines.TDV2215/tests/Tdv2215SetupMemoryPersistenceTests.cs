//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Chips.GeneralInstruments;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// The setup memory has to reach the disk and come back. The owner's report: a setting made in the
    /// terminal's own setup menu was gone the next time the machine was started.
    /// </summary>
    /// <remarks>
    /// <para>Three things had to go wrong together for that, and each one has a test here:</para>
    /// <list type="bullet">
    ///   <item><description>The Avalonia host only flushed battery-backed memory for a machine that
    ///   implements <c>IPersistentSessionMachine</c>. The TDV-2215 does not, and
    ///   <c>EmulationEngine.Stop()</c> never calls <c>MachineBase.Stop()</c>, so closing the window
    ///   wrote nothing at all. Covered here at the machine level: stop and reset both flush.</description></item>
    ///   <item><description>The periodic autosave counts CPU cycles, and the base default of 25 million
    ///   is more than ten seconds on a 2.4576 MHz 8085 — a long time to hold an unsaved change.</description></item>
    ///   <item><description>The whole test suite used to read and write the owner's real setup file,
    ///   because a machine with no <c>NvramDirectoryOverride</c> resolves the real machine home. See
    ///   <see cref="TestMachine"/>.</description></item>
    /// </list>
    /// <para>Every machine here is pointed at a scratch folder, so nothing in this file can touch the
    /// owner's saved setup.</para>
    /// </remarks>
    [TestFixture]
    public class Tdv2215SetupMemoryPersistenceTests
    {
        /// <summary>
        /// I/O port of control port 1, the latch that carries NVSEL (74LS377 U29).
        /// </summary>
        private const uint ControlPort1 = 0x50;

        /// <summary>
        /// Control port 1 with NVSEL set and nothing else: what the firmware's EAROM routines write
        /// (ROM 0x11F9 and 0x126B, "ORI 04h / OUT 50h"). C0 and C1 stay clear, so the mapper PROM keeps
        /// selecting CNVD for the 0x6000 window.
        /// </summary>
        private const byte NvselOnly = 0x04;

        /// <summary>
        /// Base of the EAROM window as the firmware addresses it: A10 clear, so a write is a write.
        /// </summary>
        private const uint EaromWriteWindow = 0x6000;

        /// <summary>
        /// The same window with A10 set: a write there is a word erase (ROM 0x127F, after four INR H).
        /// </summary>
        private const uint EaromEraseWindow = 0x6400;

        /// <summary>
        /// Scratch folder for this test's setup-memory file; a fresh one per test.
        /// </summary>
        private string _nvramDirectory = string.Empty;

        /// <summary>
        /// Makes the scratch folder this test's machines save into.
        /// </summary>
        [SetUp]
        public void CreateScratchDirectory()
        {
            _nvramDirectory = Path.Combine(Path.GetTempPath(), "RetroCore.TDV2215.Persistence", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_nvramDirectory);
        }

        /// <summary>
        /// Removes the scratch folder again.
        /// </summary>
        [TearDown]
        public void DeleteScratchDirectory()
        {
            try
            {
                if (Directory.Exists(_nvramDirectory)) Directory.Delete(_nvramDirectory, recursive: true);
            }
            catch (IOException)
            {
                // A leftover temp folder is not worth failing a test over.
            }
        }

        /// <summary>
        /// The setup-memory file the machine writes: <c>er3400.bin</c> in the scratch folder.
        /// </summary>
        private string NvramFile => Path.Combine(_nvramDirectory, "er3400.bin");

        /// <summary>
        /// A machine whose setup memory is saved into, and restored from, this test's scratch folder.
        /// </summary>
        /// <returns>
        /// The machine, holding the factory setup unless the scratch folder already has a saved file.
        /// </returns>
        private TDV2215Machine NewMachine()
        {
            // TestMachine.New already put the factory contents in the chip and cut it off from the real
            // machine home; point it at this test's folder and pick up whatever an earlier machine saved.
            TDV2215Machine machine = TestMachine.New();
            machine.NvramDirectoryOverride = _nvramDirectory;
            machine.LoadNonVolatileMemory();
            return machine;
        }

        /// <summary>
        /// Writes one 4-bit word exactly the way the firmware's routine at ROM 0x1269 does: a bus write
        /// with A10 set to erase the word, then a bus write with A10 clear to store the nibble.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="wordAddress">
        /// Word address 0..1023.
        /// </param>
        /// <param name="nibble">
        /// The value to store, 0..15.
        /// </param>
        private static void FirmwareWriteWord(TDV2215Machine machine, int wordAddress, byte nibble)
        {
            machine.Ports.WritePort(ControlPort1, NvselOnly);
            uint offset = (uint)(wordAddress & 0x3FF);
            machine.MemoryMap.WriteByte(EaromEraseWindow | offset, 0x00);   // A10 set: word erase
            machine.MemoryMap.WriteByte(EaromWriteWindow | offset, nibble); // A10 clear: write nibble
            machine.Ports.WritePort(ControlPort1, 0x00);
        }

        /// <summary>
        /// A setup image nobody could mistake for the factory one: a counting pattern in the parameter
        /// bytes, put in through the chip's programmer path so no dirty flag is involved.
        /// </summary>
        /// <param name="machine">
        /// The machine to program.
        /// </param>
        private static void ProgramDistinctiveSetup(TDV2215Machine machine)
        {
            for (int i = 0; i < 12; i++)
            {
                machine.Earom.ProgramPackedByte(i, (byte)(0xA0 + i));
            }
        }

        [Test]
        public void AFirmwareWriteThroughTheEaromWindow_MarksTheChipDirty()
        {
            TDV2215Machine machine = NewMachine();
            Assert.That(machine.MemoryMap.Decode(EaromWriteWindow), Is.EqualTo(TdvMemoryMap.ChipSelect.Cnvd),
                "the 0x6000 window must decode to CNVD with C0 and C1 clear, or this test is not writing to the EAROM");
            Assert.That(machine.Earom.NvramDirty, Is.False, "a freshly built machine must not look dirty");

            FirmwareWriteWord(machine, 0x12, 0x0A);

            Assert.That(machine.Earom.ReadWord(0x12), Is.EqualTo((byte)0x0A), "the nibble must be in the chip");
            Assert.That(machine.Earom.NvramDirty, Is.True, "the firmware's erase-then-write must mark the chip dirty");
        }

        [Test]
        public void AWordEraseAlone_MarksTheChipDirty()
        {
            TDV2215Machine machine = NewMachine();
            // Factory parameter byte 0 is 0x00, so word 0 holds 0x0 and erasing it to 0xF is a real change.
            Assert.That(machine.Earom.ReadWord(0), Is.Not.EqualTo(Er3400.ErasedWord));

            machine.Earom.EraseWord(0);

            Assert.That(machine.Earom.ReadWord(0), Is.EqualTo(Er3400.ErasedWord));
            Assert.That(machine.Earom.NvramDirty, Is.True, "a word erase must mark the chip dirty");
        }

        [Test]
        public void SavingADirtyChip_WritesTheFileAndClearsTheDirtyFlag()
        {
            TDV2215Machine machine = NewMachine();
            FirmwareWriteWord(machine, 0x12, 0x0A);

            int written = machine.SaveNonVolatileMemory();

            Assert.That(written, Is.EqualTo(1), "the dirty setup memory must be written once");
            Assert.That(File.Exists(NvramFile), Is.True, "the setup memory must land in " + NvramFile);
            Assert.That(new FileInfo(NvramFile).Length, Is.EqualTo(Er3400.PackedByteCount),
                "the image is 1024 four-bit words packed two per byte");
            Assert.That(machine.Earom.NvramDirty, Is.False, "a saved chip is no longer dirty");
            Assert.That(machine.SaveNonVolatileMemory(), Is.EqualTo(0), "a clean chip must not be written again");
        }

        [Test]
        public void ASecondMachine_ReadsTheSavedSetupBackByteForByte()
        {
            TDV2215Machine first = NewMachine();
            ProgramDistinctiveSetup(first);
            FirmwareWriteWord(first, 0x1FF, 0x05);   // and one word through the firmware path, to mark it dirty
            Assert.That(first.SaveNonVolatileMemory(), Is.EqualTo(1));
            byte[] saved = first.Earom.GetNvramSnapshot();

            TDV2215Machine second = NewMachine();

            Assert.That(second.Earom.GetNvramSnapshot(), Is.EqualTo(saved),
                "a new machine must come up with the setup memory the last one saved");
            for (int word = 0; word < Er3400.WordCount; word++)
            {
                Assert.That(second.Earom.ReadWord(word), Is.EqualTo(first.Earom.ReadWord(word)), "word 0x" + word.ToString("X3"));
            }
        }

        [Test]
        public void StoppingTheMachine_FlushesAChangeThatHasNotAutosavedYet()
        {
            TDV2215Machine machine = NewMachine();
            FirmwareWriteWord(machine, 0x12, 0x0A);
            Assert.That(File.Exists(NvramFile), Is.False, "nothing should be on disk before the flush");

            machine.Stop();

            Assert.That(File.Exists(NvramFile), Is.True, "an orderly stop must write the pending change");
            byte[] onDisk = File.ReadAllBytes(NvramFile);
            Assert.That(onDisk, Is.EqualTo(machine.Earom.GetNvramSnapshot()));
        }

        [Test]
        public void ResettingTheMachine_FlushesAChangeThatHasNotAutosavedYet()
        {
            TDV2215Machine machine = NewMachine();
            FirmwareWriteWord(machine, 0x12, 0x0A);
            Assert.That(File.Exists(NvramFile), Is.False, "nothing should be on disk before the flush");

            machine.Reset();

            Assert.That(File.Exists(NvramFile), Is.True, "a reset must write the pending change");
            Assert.That(machine.Earom.ReadWord(0x12), Is.EqualTo((byte)0x0A), "a reset must not disturb the setup memory itself");
            Assert.That(File.ReadAllBytes(NvramFile), Is.EqualTo(machine.Earom.GetNvramSnapshot()));
        }

        [Test]
        public void TheAutosaveInterval_IsOneSecondOfThisMachinesOwnClock()
        {
            TDV2215Machine machine = NewMachine();
            Assert.That(machine.NvramAutoSaveTickInterval, Is.EqualTo((long)TDV2215Machine.CpuHz),
                "the base default of 25 million cycles is over ten seconds on a 2.4576 MHz 8085");

            FirmwareWriteWord(machine, 0x12, 0x0A);
            Assert.That(machine.ServiceNonVolatileMemory(machine.NvramAutoSaveTickInterval - 1), Is.EqualTo(0),
                "the autosave must not fire before its interval is up");
            Assert.That(machine.ServiceNonVolatileMemory(1), Is.EqualTo(1),
                "one second of emulated time after the change, it must be on disk");
            Assert.That(File.Exists(NvramFile), Is.True);
        }

        [Test]
        public void AFreshMachine_NeverWritesTheFactorySetupOverASavedFile()
        {
            // A machine saves a setup that is plainly not the factory one.
            TDV2215Machine first = NewMachine();
            ProgramDistinctiveSetup(first);
            first.Earom.WriteWord(0x3FF, 0x05);                  // an erased word is 0xF, so this is a real change and marks it dirty
            Assert.That(first.SaveNonVolatileMemory(), Is.EqualTo(1));
            byte[] saved = File.ReadAllBytes(NvramFile);

            // Prove the test can fail: the saved image must differ from the factory one.
            TDV2215Machine factory = TestMachine.New();
            Assert.That(saved, Is.Not.EqualTo(factory.Earom.GetNvramSnapshot()), "the saved image must differ from the factory image");

            // Now build a machine the way a host does — its constructor programs the factory contents
            // before it loads the file — and put it through everything that writes.
            TDV2215Machine second = NewMachine();
            Assert.That(second.Earom.NvramDirty, Is.False, "the factory contents must not leave the chip dirty after a load");
            Assert.That(second.SaveNonVolatileMemory(), Is.EqualTo(0), "a machine that only loaded must write nothing");
            second.Reset();
            second.Run(200_000);
            second.Stop();

            Assert.That(File.ReadAllBytes(NvramFile), Is.EqualTo(saved),
                "booting a fresh machine must leave the saved setup memory exactly as it was");
        }
    }
}
