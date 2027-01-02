//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// The cassette recorder and the disk drives of the three CoCos, used by BASIC through the storage slots.
    /// </summary>
    [TestFixture]
    [Category("Coco")]
    public sealed class CocoTapeAndDiskTests
    {
        private const int FrameInstructions = 17_000;

        // 35 tracks of 18 sectors of 256 bytes.
        private const int DiskBytes = 35 * 18 * 256;

        // Every machine a test made, so TearDown can take the disk out.
        private readonly System.Collections.Generic.List<CocoMachineBase> _machines = new System.Collections.Generic.List<CocoMachineBase>();

        private string _folder = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "coco-media-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        /// <summary>The disks come out first: Windows does not delete a file that is still in a drive.</summary>
        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < _machines.Count; i++) _machines[i].Unmount("disk", 0);
            _machines.Clear();
            Directory.Delete(_folder, recursive: true);
        }

        /// <summary>
        /// CSAVE writes a tape file, and CLOAD on a fresh machine gets the same program back.
        /// </summary>
        [TestCase(typeof(Coco1Machine))]
        [TestCase(typeof(Coco2Machine))]
        [TestCase(typeof(Coco3Machine))]
        public void ProgramSavedOnTape_LoadsAgain(Type model)
        {
            string path = Path.Combine(_folder, "new.cas");
            CocoMachineBase saver = Create(model);
            Assert.That(saver.MountFile("tape", 0, path, false), Is.True, "a new tape");
            Run(saver, 150);
            Enter(saver, "10 A=1\r20 PRINT A\r");
            byte[] program = Program(saver);
            Enter(saver, "CSAVE \"PROG\"\r");
            WaitForTape(saver);

            byte[] file = File.ReadAllBytes(path);
            Assert.That(file.Length, Is.GreaterThan(256), "two leaders and the blocks");
            Assert.That(file.AsSpan().IndexOf(program), Is.GreaterThan(0), "the program is in the file");

            CocoMachineBase loader = Create(model);
            Assert.That(loader.MountFile("tape", 0, path, true), Is.True);
            Run(loader, 150);
            Enter(loader, "CLOAD\r");
            WaitForTape(loader);
            Assert.That(Program(loader), Is.EqualTo(program));
            Assert.That(loader.GetTapeDeck("tape", 0), Is.SameAs(loader.Cassette), "the tape counter");

            // The keys, the state and the time of the cassette row come from the same deck.
            RetroCore.Abstractions.Storage.ITapeTransport deck = ((RetroCore.Abstractions.Storage.ITapeDeckMachine)loader).GetTapeTransport("tape", 0)!;
            Assert.That(deck, Is.SameAs(loader.Cassette));
            Assert.That(deck.MotorControlled, Is.True);
            Assert.That(deck.PositionSeconds, Is.GreaterThan(1.0), "CLOAD played the tape");
            Assert.That(deck.PositionSeconds, Is.LessThanOrEqualTo(deck.LengthSeconds));
            deck.WindToEnd();
            Assert.That(deck.State, Is.EqualTo(RetroCore.Abstractions.Storage.TapeDeckState.AtEnd));
            Assert.That(deck.PositionSeconds, Is.EqualTo(deck.LengthSeconds));
            Assert.That(deck.BlockCount, Is.EqualTo(1), "one saved program, one name block");
            Assert.That(deck.GetBlock(0).Name, Is.Not.Empty);
            deck.Rewind();
            Assert.That(deck.State, Is.EqualTo(RetroCore.Abstractions.Storage.TapeDeckState.Waiting), "play key down, motor off");
            deck.Stop();
            Assert.That(deck.State, Is.EqualTo(RetroCore.Abstractions.Storage.TapeDeckState.Stopped));
            Enter(loader, "NEW\r");
            Enter(loader, "CLOAD\r");
            Run(loader, 150);
            Assert.That(loader.Cassette.Position, Is.EqualTo(0), "the stop key holds the tape while CLOAD waits");
            deck.Play();
            WaitForTape(loader);
            Assert.That(Program(loader), Is.EqualTo(program), "the play key let CLOAD load it");
            Assert.That(loader.Unmount("tape", 0), Is.True);
            Assert.That(loader.IsMounted("tape", 0), Is.False);
        }

        /// <summary>
        /// SAVE writes into the disk file, and LOAD on a fresh machine gets the same program back.
        /// </summary>
        [TestCase(typeof(Coco1Machine))]
        [TestCase(typeof(Coco2Machine))]
        [TestCase(typeof(Coco3Machine))]
        public void ProgramSavedOnDisk_IsInTheFile_AndLoadsAgain(Type model)
        {
            // All FF: every granule free and every directory entry unused, as DSKINI leaves them.
            byte[] blank = new byte[DiskBytes];
            Array.Fill(blank, (byte)0xFF);
            string path = Path.Combine(_folder, "work.dsk");
            File.WriteAllBytes(path, blank);

            CocoMachineBase saver = Create(model);
            Assert.That(saver.MountFile("disk", 0, path, false), Is.True);
            Assert.That(saver.MountNote("disk", 0), Is.Null);
            Run(saver, 150);
            Enter(saver, "10 A=1\r20 PRINT A\r");
            byte[] program = Program(saver);
            Enter(saver, "SAVE \"PROG\"\r");
            Run(saver, 600);

            Assert.That(saver.Unmount("disk", 0), Is.True);
            Assert.That(saver.IsMounted("disk", 0), Is.False);
            byte[] file = File.ReadAllBytes(path);
            Assert.That(file.AsSpan().IndexOf("PROG    BAS"u8), Is.GreaterThan(0), "the directory entry is in the file");

            CocoMachineBase loader = Create(model);
            Assert.That(loader.MountFile("disk", 0, path, true), Is.True);
            Run(loader, 150);
            Enter(loader, "LOAD \"PROG\"\r");
            Run(loader, 600);
            Assert.That(Program(loader), Is.EqualTo(program));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(file), "a read-only disk is not written");
        }

        /// <summary>
        /// DSKINI formats a disk full of other bytes: every sector gets FFh, and a program can be saved on it.
        /// </summary>
        [TestCase(typeof(Coco1Machine))]
        [TestCase(typeof(Coco2Machine))]
        [TestCase(typeof(Coco3Machine))]
        public void DskIni_FormatsTheWholeDisk(Type model)
        {
            byte[] used = new byte[DiskBytes];
            Array.Fill(used, (byte)0x55);
            string path = Path.Combine(_folder, "used.dsk");
            File.WriteAllBytes(path, used);

            CocoMachineBase machine = Create(model);
            Assert.That(machine.MountFile("disk", 0, path, false), Is.True);
            Run(machine, 150);
            Enter(machine, "DSKINI0\r");
            for (int part = 0; part < 60 && ReadShared(path).AsSpan().IndexOfAnyExcept((byte)0xFF) >= 0; part++) Run(machine, 100);
            Assert.That(ReadShared(path).AsSpan().IndexOfAnyExcept((byte)0xFF), Is.EqualTo(-1), "every sector is written");

            // DSKINI reads all tracks again before it is ready for the next command.
            Run(machine, 3000);
            Enter(machine, "10 A=1\r");
            Enter(machine, "SAVE \"PROG\"\r");
            Run(machine, 600);
            Assert.That(machine.Unmount("disk", 0), Is.True);
            Assert.That(File.ReadAllBytes(path).AsSpan().IndexOf("PROG    BAS"u8), Is.GreaterThan(0), "a program is saved on it");
        }

        /// <summary>
        /// A sector that a program writes through the IDE cartridge is in the file that was mounted through the slot.
        /// </summary>
        [Test]
        public void SectorWrittenToTheIdeDisk_IsInTheFile()
        {
            const int sectorSize = 512;
            const int sector = 3;
            string path = Path.Combine(_folder, "hard.img");
            File.WriteAllBytes(path, new byte[64 * sectorSize]);
            CocoMachineBase machine = Create(typeof(Coco3Machine));
            Assert.That(machine.MountFile("ide", 0, path, false), Is.True);
            Run(machine, 150);

            machine.Bus.WriteMemory(0xFF52, 1);      // one sector
            machine.Bus.WriteMemory(0xFF53, sector);
            machine.Bus.WriteMemory(0xFF54, 0);
            machine.Bus.WriteMemory(0xFF55, 0);
            machine.Bus.WriteMemory(0xFF56, 0x40);   // first drive, sectors counted through
            machine.Bus.WriteMemory(0xFF57, 0x30);   // Write Sectors
            for (int guard = 0; (machine.Bus.ReadMemory(0xFF57) & 0x88) != 0x08; guard++)
            {
                Assert.That(guard, Is.LessThan(100_000), "the drive asks for the data");
                machine.Run(1);
            }
            for (int word = 0; word < sectorSize / 2; word++)
            {
                machine.Bus.WriteMemory(0xFF58, 0xB6);
                machine.Bus.WriteMemory(0xFF50, 0xA7);
            }
            Run(machine, 2);
            Assert.That(machine.Unmount("ide", 0), Is.True);

            byte[] file = File.ReadAllBytes(path);
            for (int i = 0; i < file.Length; i++)
            {
                byte expected = i / sectorSize != sector ? (byte)0 : i % 2 == 0 ? (byte)0xA7 : (byte)0xB6;
                Assert.That(file[i], Is.EqualTo(expected), $"byte {i} of the file");
            }
        }

        // The machine has the file open for writing.
        private static byte[] ReadShared(string path)
        {
            using FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            byte[] bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            return bytes;
        }

        /// <summary>
        /// A CoCo 1 or 2 without a disk has nothing in its cartridge port. The first disk brings the
        /// interface, and when the machine is already running the user is told to start it again.
        /// </summary>
        [TestCase(typeof(Coco1Machine))]
        [TestCase(typeof(Coco2Machine))]
        public void FirstDisk_PutsTheInterfaceIn(Type model)
        {
            Coco12MachineBase machine = (Coco12MachineBase)Create(model);
            Assert.That(machine.HasCartridgeRom, Is.False);
            Assert.That(machine.Bus.ReadMemory(0xFF48), Is.EqualTo(0xFF), "no controller either");
            string path = Path.Combine(_folder, "work.dsk");
            File.WriteAllBytes(path, new byte[DiskBytes]);

            Run(machine, 150);
            Assert.That(machine.MountFile("disk", 0, path, false), Is.True);

            Assert.That(machine.HasCartridgeRom, Is.True);
            Assert.That(machine.Bus.ReadMemory(0xC000), Is.EqualTo((byte)'D'));
            Assert.That(machine.Bus.ReadMemory(0xC001), Is.EqualTo((byte)'K'));
            Assert.That(machine.Fdc.IsEnabled, Is.True);
            Assert.That(machine.MountNote("disk", 0), Does.Contain("off and on"));
            machine.ColdReset();
            Assert.That(machine.MountNote("disk", 0), Is.Null);
        }

        // The ROM files are Tandy's, so the tests need the user's: a missing one fails with the standard text.
        private CocoMachineBase Create(Type model)
        {
            RetroCore.Testing.TestRoms.Require(model);
            RetroCore.Testing.TestRoms.Bytes(model, "disk");
            CocoMachineBase machine = (CocoMachineBase)Activator.CreateInstance(model)!;
            machine.Cpu6809.TurboMode = true;
            _machines.Add(machine);
            return machine;
        }

        // The BASIC program, from the address in $19 to the address in $1B, as on the Dragon.
        private static byte[] Program(CocoMachineBase machine)
        {
            int start = (machine.Bus.ReadMemory(0x19) << 8) | machine.Bus.ReadMemory(0x1A);
            int end = (machine.Bus.ReadMemory(0x1B) << 8) | machine.Bus.ReadMemory(0x1C);
            Assert.That(end, Is.GreaterThan(start + 2), "a program is in memory");
            byte[] bytes = new byte[end - start];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = machine.Bus.ReadMemory((uint)(start + i));
            return bytes;
        }

        private static void WaitForTape(CocoMachineBase machine)
        {
            bool started = false;
            int stoppedFor = 0;
            for (int frame = 0; frame < 3000; frame++)
            {
                Run(machine, 1);
                if (machine.Cassette.MotorRunning)
                {
                    started = true;
                    stoppedFor = 0;
                }
                else if (started && ++stoppedFor == 100)
                {
                    return;
                }
            }
            Assert.Fail("the tape command did not finish");
        }

        private static void Enter(CocoMachineBase machine, string text)
        {
            IMatrixKeyboardMachine queue = (IMatrixKeyboardMachine)machine;
            IInputMachine keys = (IInputMachine)machine;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] != '\r')
                {
                    queue.QueueChar(text[i]);
                    Run(machine, 6);
                    continue;
                }
                Run(machine, 6);
                keys.KeyDown(HostKey.Return);
                Run(machine, 5);
                keys.KeyUp(HostKey.Return);
                Run(machine, 10);
            }
        }

        private static void Run(CocoMachineBase machine, int frames)
        {
            for (int i = 0; i < frames; i++) machine.Run(FrameInstructions);
        }
    }
}
