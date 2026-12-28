//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;
using RetroCore.Chips.Motorola.SAM.MC6883;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// DragonDOS floppy disks on the Dragon 32: the same DragonDOS controller cartridge as the Dragon 64, in the same port.
    /// </summary>
    /// <remarks>
    /// The disk test does what a person at a real Dragon 32 does: power on with DragonDOS plugged in and a disk in drive 0,
    /// wait for OK, type DIR and read the file list off the screen. The screen is read from the RAM page the SAM shows.
    ///
    /// The disk image is not in the repository. It is looked up in the folder named by RETROIO_DRAGON_TEST_IMAGES, or else in
    /// the RetroFS test-image folder under the user's OneDrive Documents, and the test skips when it is missing.
    /// </remarks>
    [TestFixture]
    [Category("Dragon32")]
    [Category("DragonDOS")]
    public class Dragon32DragonDosDiskTests
    {
        /// <summary>
        /// Every test here builds a Dragon, which holds no ROM bytes of its own: fail them with the
        /// standard text when a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon32Machine));
            DragonTestRoms.DragonDos(typeof(Dragon32Machine));
        }

        // One emulated video field of MC6809 instructions, the same cadence the other Dragon boot tests use.
        private const int FrameInstructions = 17_000;

        /// <summary>
        /// The Dragon 32 has a disk slot with one unit per DragonDOS drive, and offers DragonDOS as a built-in cartridge.
        /// </summary>
        [Test]
        public void Dragon32_HasDiskSlot_AndDragonDosBuiltIn()
        {
            Dragon32Machine machine = new Dragon32Machine();

            bool found = false;
            System.Collections.Generic.IReadOnlyList<StorageSlotDescriptor> slots = machine.Storage.GetSlots();
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].SlotId == "disk")
                {
                    found = true;
                    Assert.That(slots[i].MediaCategory, Is.EqualTo(MachineMediaType.Disks));
                    Assert.That(slots[i].MaxUnits, Is.EqualTo(4), "DragonDOS drives 0-3");
                }
            }

            Assert.That(found, Is.True, "the Dragon 32 has no disk slot");

            ICartridgeMachine cart = machine;
            Assert.That(cart.InsertBuiltInCartridge("dragondos"), Is.True, "DragonDOS built-in missing");
            Assert.That(cart.CurrentCartridge!.IsBuiltIn, Is.True);
        }

        /// <summary>
        /// DSKINIT formats a disk full of other bytes, and a program can be saved on it.
        /// </summary>
        [Test]
        public void DskInit_FormatsTheWholeDisk()
        {
            // One side of 40 tracks of 18 sectors of 256 bytes.
            byte[] used = new byte[40 * 18 * 256];
            Array.Fill(used, (byte)0x55);
            string path = Path.Combine(Path.GetTempPath(), "dragon-" + Guid.NewGuid().ToString("N") + ".dsk");
            File.WriteAllBytes(path, used);
            try
            {
                Dragon32Machine machine = new Dragon32Machine();
                machine.Cpu6809.TurboMode = true;
                Assert.That(machine.MountFile("disk", 0, path, false), Is.True);
                machine.ColdReset();
                Assert.That(RunUntilScreenContains(machine, "OK", 0, 200), Is.GreaterThanOrEqualTo(0));

                TypeText(machine, "DSKINIT\r");
                int frames = RunUntilPromptAfter(machine, "DSKINIT", 6000);
                Assert.That(frames, Is.GreaterThanOrEqualTo(0), "DSKINIT never came back to OK:\n" + ScreenText(machine));
                TestContext.Out.WriteLine("Screen after DSKINIT (" + frames.ToString() + " fields):\n" + ScreenText(machine));
                Assert.That(ScreenText(machine), Does.Not.Contain("ERROR"));
                // Looked at before the save: the header of a DragonDOS file begins with 55h.
                Assert.That(ReadShared(path).AsSpan().IndexOf((byte)0x55), Is.EqualTo(-1), "every sector is written");

                TypeText(machine, "10 A=1\r");
                TypeText(machine, "SAVE \"PROG\"\r");
                Assert.That(RunUntilPromptAfter(machine, "SAVE \"PROG\"", 1500), Is.GreaterThanOrEqualTo(0));
                Assert.That(ScreenText(machine), Does.Not.Contain("ERROR"));

                Assert.That(machine.Unmount("disk", 0), Is.True);
                Assert.That(File.ReadAllBytes(path).AsSpan().IndexOf("PROG"u8), Is.GreaterThan(0), "a program is saved on it");
            }
            finally
            {
                File.Delete(path);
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
        /// Boots WALKABOU.DSK under DragonDOS on a Dragon 32 and runs DIR.
        /// </summary>
        /// <remarks>
        /// WALKABOU.DSK is a 40-track single-sided DragonDOS disk with no header. Its file names were read from the image's
        /// directory track (track 20, sectors 3-18, 25-byte entries) apart from the emulator: CWALKER.BIN, STRUCTUR.UTY,
        /// ICON.UTY, ICONDRAW.BAS, ARTIST.BAS, ARTIST.ICO, ARTIST.WIN, DOS.BIN, MOUSEDOS.BIN, DUNGEON.BIN.
        /// </remarks>
        [Test]
        public void Boot_DragonDos_FromDrive0_RunsDir()
        {
            string? diskPath = FindImage(Path.Combine("dsk", "WALKABOU.DSK"));
            if (diskPath == null)
            {
                Assert.Ignore("WALKABOU.DSK not found: set RETROIO_DRAGON_TEST_IMAGES to the folder that holds the dsk folder.");
                return;
            }

            Dragon32Machine machine = new Dragon32Machine();
            // Run as fast as the host allows; the emulated time is still counted in CPU cycles.
            machine.Cpu6809.TurboMode = true;

            Assert.That(machine.MountDisk(0, diskPath, writeProtected: true), Is.True, "mounting the disk in drive 0 failed");
            // Power on with the cartridge already plugged in, so the cold start finds DragonDOS.
            machine.ColdReset();

            int frames = RunUntilScreenContains(machine, "OK", 0, 200);
            string screen = ScreenText(machine);
            TestContext.Out.WriteLine("Screen at the DragonDOS prompt after " + frames.ToString() + " fields:");
            TestContext.Out.WriteLine(screen);
            Assert.That(frames, Is.GreaterThanOrEqualTo(0), "DragonDOS never showed its OK prompt");
            Assert.That(screen.IndexOf("DOS", StringComparison.Ordinal), Is.GreaterThanOrEqualTo(0),
                "the DragonDOS sign-on is not on the screen");

            TypeText(machine, "DIR\r");

            // DIR is done when OK shows again below the line that echoed it.
            frames = RunUntilPromptAfter(machine, "DIR", 1500);
            screen = ScreenText(machine);
            TestContext.Out.WriteLine("Screen after DIR (" + frames.ToString() + " fields):");
            TestContext.Out.WriteLine(screen);
            Assert.That(frames, Is.GreaterThanOrEqualTo(0), "DIR never came back to OK");

            // DIR shows each name padded to 8 characters, a dot and the extension.
            string[] names =
            {
                "CWALKER .BIN", "STRUCTUR.UTY", "ICON    .UTY", "ICONDRAW.BAS", "ARTIST  .BAS",
                "ARTIST  .ICO", "ARTIST  .WIN", "DOS     .BIN", "MOUSEDOS.BIN", "DUNGEON .BIN",
            };
            int dir = screen.LastIndexOf("DIR", StringComparison.Ordinal);
            for (int i = 0; i < names.Length; i++)
            {
                Assert.That(screen.IndexOf(names[i], dir, StringComparison.Ordinal), Is.GreaterThanOrEqualTo(0),
                    "DIR did not list " + names[i]);
            }

            Assert.That(screen.IndexOf("FREE BYTES", dir, StringComparison.Ordinal), Is.GreaterThanOrEqualTo(0),
                "DIR did not print the free space");
        }

        private static string? FindImage(string relativePath)
        {
            string? fromEnvironment = Environment.GetEnvironmentVariable("RETROIO_DRAGON_TEST_IMAGES");
            string root = !string.IsNullOrEmpty(fromEnvironment)
                ? fromEnvironment
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OneDrive", "Documents", "RetroFS", "test-images");
            string path = Path.Combine(root, relativePath);
            return File.Exists(path) ? path : null;
        }

        /// <summary>
        /// Runs whole fields until the screen shows the text, or the field limit is reached.
        /// </summary>
        /// <returns>
        /// The number of fields run, or -1 when the text never appeared.
        /// </returns>
        private static int RunUntilScreenContains(Dragon32Machine machine, string text, int from, int maxFrames)
        {
            for (int frame = 0; frame < maxFrames; frame++)
            {
                machine.Run(FrameInstructions);
                if ((frame & 7) != 7)
                {
                    continue;
                }

                if (ScreenText(machine).IndexOf(text, from, StringComparison.Ordinal) >= 0)
                {
                    return frame + 1;
                }
            }

            return -1;
        }

        /// <summary>
        /// Runs whole fields until OK shows below the last line that echoed the command.
        /// </summary>
        /// <returns>
        /// The number of fields run, or -1 when that never happened.
        /// </returns>
        private static int RunUntilPromptAfter(Dragon32Machine machine, string command, int maxFrames)
        {
            for (int frame = 0; frame < maxFrames; frame++)
            {
                machine.Run(FrameInstructions);
                if ((frame & 7) != 7)
                {
                    continue;
                }

                string screen = ScreenText(machine);
                int at = screen.LastIndexOf(command + "\n", StringComparison.Ordinal);
                if (at < 0)
                {
                    // The command line is padded with spaces to 32 columns before the line break.
                    at = screen.LastIndexOf(command + " ", StringComparison.Ordinal);
                }

                if (at >= 0 && screen.IndexOf("OK", at + command.Length, StringComparison.Ordinal) >= 0)
                {
                    return frame + 1;
                }
            }

            return -1;
        }

        /// <summary>
        /// Types text through the keyboard matrix, giving the scan loop a few fields per key.
        /// </summary>
        private static void TypeText(Dragon32Machine machine, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\r')
                {
                    // Let every queued character reach the program first, or ENTER would be held down together with them.
                    int wait = 0;
                    while (machine.Keyboard.QueuedCount > 0 && wait < 500)
                    {
                        machine.Run(FrameInstructions);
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

        /// <summary>
        /// Reads the 32 by 16 MC6847 text screen at the SAM display offset.
        /// </summary>
        /// <remarks>
        /// The MC6847 internal character set has codes $00-$1F for @ A-Z [ \ ] and arrows, and $20-$3F for space, digits and
        /// punctuation; bit 7 set is a semigraphics block, which is how the cursor shows.
        /// </remarks>
        /// <returns>
        /// Sixteen lines of 32 characters.
        /// </returns>
        private static string ScreenText(Dragon32Machine machine)
        {
            SAMRegisters registers = machine.Sam.GetRegisters();
            uint baseAddress = registers.GetDisplayAddress();
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            StringBuilder all = new StringBuilder(16 * 33);
            for (int row = 0; row < 16; row++)
            {
                for (int col = 0; col < 32; col++)
                {
                    byte value = bus.ReadVideoMemory((uint)(baseAddress + row * 32 + col));
                    int code = value & 0x3F;
                    char ch = code < 0x20 ? (char)('@' + code) : (char)(' ' + (code - 0x20));
                    if ((value & 0x80) != 0)
                    {
                        ch = ' ';
                    }

                    all.Append(ch);
                }

                all.Append('\n');
            }

            return all.ToString();
        }
    }
}
