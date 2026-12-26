//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Input;
using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// CSAVE to a <c>.cas</c> file through the tape slot, and the tape counter.
    /// </summary>
    /// <remarks>
    /// The file layout checked is the cassette format at
    /// https://archive.worldofdragon.org/index.php?title=Tape%5CDisk_Preservation: leader of $55 bytes, then blocks of
    /// $3C, type, length, data and checksum (byte sum of type, length and data); a name block (type 0, length 15:
    /// eight name characters, file type, ASCII flag, gap flag, exec and load address), data blocks (type 1) and an end
    /// block (type $FF). The BASIC program lies from the address in $19-$1A to the address in $1B-$1C (Dragon ROM
    /// disassembly, https://github.com/prime6809/DragonRom).
    /// </remarks>
    [TestFixture]
    [Category("Dragon32")]
    [Category("Cassette")]
    public class DragonCassetteSaveTests
    {
        /// <summary>
        /// Every test here builds a Dragon, which holds no ROM bytes of its own: fail them with the
        /// standard text when a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon32Machine));
        }

        private const int FrameInstructions = 17_000;

        private string _folder = "";

        /// <summary>
        /// A fresh folder for the tape files of one test.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "dragon-csave-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        /// <summary>
        /// Removes the test's folder.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            try
            {
                Directory.Delete(_folder, true);
            }
            catch (IOException)
            {
                // A file still held open is reported by the test itself; the folder is in the temp area.
            }
        }

        /// <summary>
        /// CSAVE onto a new file writes a valid tape, and CLOAD on a fresh machine gets the same program back.
        /// </summary>
        [Test]
        public void Csave_ToNewFile_ThenCload_GivesSameProgram()
        {
            string path = Path.Combine(_folder, "new.cas");
            Assert.That(File.Exists(path), Is.False);

            Dragon32Machine saver = Booted();
            Assert.That(saver.Storage.MountFile("tape", 0, path, false), Is.True, "a new file must attach");
            TypeText(saver, "10 A=1\r20 PRINT A\r");
            byte[] saved = Program(saver);
            TypeText(saver, "CSAVE \"PROG\"\r");
            WaitForTape(saver);

            Assert.That(File.Exists(path), Is.True, "CSAVE must create the file");
            byte[] file = File.ReadAllBytes(path);
            CheckFile(file, "PROG");

            Dragon32Machine loader = Booted();
            Assert.That(loader.Storage.MountFile("tape", 0, path, true), Is.True);
            TypeText(loader, "CLOAD\r");
            WaitForTape(loader);
            Assert.That(Program(loader), Is.EqualTo(saved), "the program CLOAD gets back");
        }

        /// <summary>
        /// A second program saved after the first goes at the tape position, and each loads from its own position.
        /// </summary>
        [Test]
        public void Csave_AtPosition_BothProgramsLoadFromTheirPositions()
        {
            string path = Path.Combine(_folder, "two.cas");
            Dragon32Machine saver = Booted();
            Assert.That(saver.Storage.MountFile("tape", 0, path, false), Is.True);

            TypeText(saver, "10 A=1\r");
            byte[] first = Program(saver);
            TypeText(saver, "CSAVE \"ONE\"\r");
            WaitForTape(saver);
            long second = saver.Cassette.Position;
            Assert.That(second, Is.EqualTo(saver.Cassette.Length), "after the first save the tape stands at its end");

            TypeText(saver, "NEW\r");
            TypeText(saver, "10 B=2\r20 C=3\r");
            byte[] secondProgram = Program(saver);
            TypeText(saver, "CSAVE \"TWO\"\r");
            WaitForTape(saver);
            Assert.That(saver.Cassette.Length, Is.GreaterThan(second), "the second save makes the tape longer");

            Dragon32Machine loader = Booted();
            Assert.That(loader.Storage.MountFile("tape", 0, path, true), Is.True);
            loader.Cassette.Position = second;
            TypeText(loader, "CLOAD\r");
            WaitForTape(loader);
            Assert.That(Program(loader), Is.EqualTo(secondProgram), "CLOAD at the second position");

            loader.Cassette.Rewind();
            TypeText(loader, "CLOAD\r");
            WaitForTape(loader);
            Assert.That(Program(loader), Is.EqualTo(first), "CLOAD after rewinding");
        }

        /// <summary>
        /// Setting the tape position clamps it to 0 through the tape length.
        /// </summary>
        [Test]
        public void Position_IsClampedToTheTape()
        {
            Dragon32Machine machine = Booted();
            Assert.That(machine.Storage.Mount("tape", 0, new MemoryStream(new byte[100]), "t.cas", true), Is.True);
            machine.Cassette.Position = -5;
            Assert.That(machine.Cassette.Position, Is.EqualTo(0));
            machine.Cassette.Position = 40;
            Assert.That(machine.Cassette.Position, Is.EqualTo(40));
            machine.Cassette.Position = 200;
            Assert.That(machine.Cassette.Position, Is.EqualTo(100));
            machine.Cassette.Rewind();
            Assert.That(machine.Cassette.Position, Is.EqualTo(0));
            Assert.That(((RetroCore.Abstractions.Storage.ITapeDeckMachine)machine).GetTapeDeck("tape", 0),
                Is.SameAs(machine.Cassette), "the tape slot exposes its deck");
        }

        /// <summary>
        /// Walks the file: leader, then each block with a good checksum, a name block first and an end block last.
        /// </summary>
        private static void CheckFile(byte[] file, string name)
        {
            int at = 0;
            while (at < file.Length && file[at] == 0x55)
            {
                at++;
            }

            Assert.That(at, Is.GreaterThanOrEqualTo(64), "leader of $55 bytes");
            int blocks = 0;
            int lastType = -1;
            while (at < file.Length)
            {
                if (file[at] == 0x55)
                {
                    at++;
                    continue;
                }

                Assert.That(file[at], Is.EqualTo(0x3C), "block start at offset " + at.ToString());
                Assert.That(at + 3, Is.LessThan(file.Length), "block header");
                int type = file[at + 1];
                int length = file[at + 2];
                Assert.That(at + 3 + length, Is.LessThan(file.Length), "block data");
                int sum = type + length;
                for (int i = 0; i < length; i++)
                {
                    sum += file[at + 3 + i];
                }

                Assert.That(file[at + 3 + length], Is.EqualTo((byte)sum), "checksum of block " + blocks.ToString());
                if (blocks == 0)
                {
                    Assert.That(type, Is.EqualTo(0), "first block is the name block");
                    Assert.That(length, Is.EqualTo(15), "name block length");
                    for (int i = 0; i < 8; i++)
                    {
                        char expected = i < name.Length ? name[i] : ' ';
                        Assert.That((char)file[at + 3 + i], Is.EqualTo(expected), "name character " + i.ToString());
                    }
                }

                lastType = type;
                blocks++;
                at += 4 + length;
            }

            Assert.That(blocks, Is.GreaterThanOrEqualTo(3), "name, data and end blocks");
            Assert.That(lastType, Is.EqualTo(0xFF), "the last block is the end block");
        }

        /// <summary>
        /// The BASIC program bytes, from the address in $19-$1A to the address in $1B-$1C.
        /// </summary>
        private static byte[] Program(Dragon32Machine machine)
        {
            int start = (machine.Bus.ReadMemory(0x19) << 8) | machine.Bus.ReadMemory(0x1A);
            int end = (machine.Bus.ReadMemory(0x1B) << 8) | machine.Bus.ReadMemory(0x1C);
            Assert.That(end, Is.GreaterThan(start), "program pointers");
            byte[] bytes = new byte[end - start];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = machine.Bus.ReadMemory((uint)(start + i));
            }

            return bytes;
        }

        /// <summary>
        /// Runs until the tape motor has run and stopped for good, so the command has finished with the tape.
        /// </summary>
        private static void WaitForTape(Dragon32Machine machine)
        {
            bool started = machine.Cassette.MotorRunning;
            int stoppedFor = 0;
            for (int frame = 0; frame < 3000; frame++)
            {
                machine.Run(FrameInstructions);
                if (machine.Cassette.MotorRunning)
                {
                    started = true;
                    stoppedFor = 0;
                    continue;
                }

                if (started)
                {
                    stoppedFor++;
                    if (stoppedFor == 100)
                    {
                        return;
                    }
                }
            }

            Assert.Fail("the tape command did not finish");
        }

        private static Dragon32Machine Booted()
        {
            Dragon32Machine machine = new Dragon32Machine();
            machine.Cpu6809.TurboMode = true;
            machine.ColdReset();
            RunFrames(machine, 150);
            return machine;
        }

        /// <summary>
        /// Types text through the keyboard matrix, the same way the Juxtaposition screen test does.
        /// </summary>
        private static void TypeText(Dragon32Machine machine, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\r')
                {
                    int wait = 0;
                    while (machine.Keyboard.QueuedCount > 0 && wait < 500)
                    {
                        RunFrames(machine, 1);
                        wait++;
                    }

                    RunFrames(machine, 2);
                    machine.Keyboard.KeyDown(HostKey.Return);
                    RunFrames(machine, 5);
                    machine.Keyboard.KeyUp(HostKey.Return);
                    RunFrames(machine, 3);
                    continue;
                }

                machine.Keyboard.QueueChar(text[i]);
                RunFrames(machine, 3);
            }
        }

        private static void RunFrames(Dragon32Machine machine, int frames)
        {
            for (int f = 0; f < frames; f++)
            {
                machine.Run(FrameInstructions);
            }
        }
    }
}
