//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using RetroCore.Abstractions.Persistence;
using RetroCore.Machines.Base;

using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>
    /// How <see cref="MachineBase"/> writes battery-backed memory to its files while the machine
    /// runs: soon after a change on a slow machine too, and never leaving half a file.
    /// </summary>
    [TestFixture]
    public sealed class BatteryFileWritingTests
    {
        private string _folder = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "RetroCoreBatteryTests_" + Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        /// <summary>
        /// A save puts a whole new file in place of the old one. A program that has the old file
        /// open still reads the old contents: they were not written over, so there is no moment
        /// when the file is half old and half new, and nothing else is left in the folder.
        /// </summary>
        [Test]
        public void ASave_ReplacesTheFile_AndNeverWritesOverIt()
        {
            SlowMachine machine = new SlowMachine { NvramDirectoryOverride = _folder };
            machine.Memory.Write(1);
            machine.SaveNonVolatileMemory();
            string file = Path.Combine(_folder, "four.bin");

            using (FileStream open = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                machine.Memory.Write(2);
                machine.SaveNonVolatileMemory();
                byte[] seen = new byte[4];
                open.ReadExactly(seen);
                Assert.That(seen, Is.EqualTo(new byte[] { 1, 1, 1, 1 }), "the old file, whole");
            }

            Assert.That(File.ReadAllBytes(file), Is.EqualTo(new byte[] { 2, 2, 2, 2 }));
            Assert.That(Directory.GetFileSystemEntries(_folder), Is.EqualTo(new[] { file }));
        }

        /// <summary>
        /// The delay is about one second of the machine's time, also on a machine that needs far
        /// more than a second for <see cref="MachineBase.NvramAutoSaveTickInterval"/> instructions
        /// (a 1 MHz board would need over 25 seconds).
        /// </summary>
        [Test]
        public void ASlowMachine_SavesAboutASecondAfterTheChange()
        {
            SlowMachine machine = new SlowMachine { NvramDirectoryOverride = _folder };
            machine.Memory.Write(3);

            machine.Pass(900_000);
            Assert.That(Directory.Exists(_folder), Is.False, "0.9 s: not at every change");
            machine.Pass(200_000);

            Assert.That(File.ReadAllBytes(Path.Combine(_folder, "four.bin")), Is.EqualTo(new byte[] { 3, 3, 3, 3 }), "1.1 s");
        }

        /// <summary>A 1 MHz machine with four bytes of battery-backed memory.</summary>
        private sealed class SlowMachine : MachineBaseTests.LoaderMarkerMachine
        {
            public SlowMachine()
            {
                EnableDeviceScheduler(1_000_000);
                RegisterNonVolatileMemory(Memory);
            }

            public FourBytes Memory { get; } = new FourBytes();

            /// <summary>Lets clocks pass as a Run of two-clock instructions does.</summary>
            public void Pass(int clocks)
            {
                DeviceScheduler!.ProcessTicks(clocks);
                ServiceNonVolatileMemory(clocks / 2);
            }
        }

        /// <summary>The memory: four bytes, all the same.</summary>
        private sealed class FourBytes : IBatteryBackedMemory
        {
            private byte _value;

            public string NvramId => "four";

            public int NvramSize => 4;

            public bool NvramDirty { get; private set; }

            public void Write(byte value)
            {
                _value = value;
                NvramDirty = true;
            }

            public byte[] GetNvramSnapshot() => new[] { _value, _value, _value, _value };

            public void LoadNvramSnapshot(ReadOnlySpan<byte> data) => _value = data[0];

            public void ClearNvramDirty() => NvramDirty = false;
        }
    }
}
