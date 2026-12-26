//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Input;
using RetroCore.Chips.Motorola.SAM.MC6883;
using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// Boots a real NitrOS-9 Level 1 Dragon floppy on the Dragon 64 and drives the shell.
    /// </summary>
    /// <remarks>
    /// The test does what a person at a real Dragon 64 does: power on with the DragonDOS cartridge and the boot disk in drive 0,
    /// type BOOT at the BASIC prompt, wait for the NitrOS-9 shell prompt, then type a command and read its output off the screen.
    /// Everything is read from the screen the VDG shows (the SAM display offset picks the 512-byte text page), not from guessed
    /// RAM addresses.
    ///
    /// The disk image is not in the repository. It is looked up in the folder named by RETROIO_DRAGON_TEST_IMAGES, or else in
    /// the RetroFS test-image folder under the user's OneDrive Documents (the same rule the RetroIO tests use), and the test
    /// skips when it is missing. The ROMs are the ones built into the Dragon package.
    /// </remarks>
    [TestFixture]
    [Category("Dragon64")]
    [Category("DragonDOS")]
    [Category("Boot")]
    public class Dragon64NitrOS9FloppyBootTests
    {
        /// <summary>
        /// Every test here builds a Dragon, which holds no ROM bytes of its own: fail them with the
        /// standard text when a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon64Machine));
            DragonTestRoms.DragonDos(typeof(Dragon64Machine));
        }

        // One emulated video field of MC6809 instructions, the same cadence the other Dragon boot tests use.
        internal const int FrameInstructions = 17_000;

        /// <summary>
        /// Boots NITR09.DSK, waits for the shell prompt and runs one command.
        /// </summary>
        /// <remarks>
        /// NITR09.DSK is NitrOS-9 Level 1 V03.02.05 (2004) for the Dragon, 40 tracks on two sides with no JVC header, and uses
        /// the 32 by 16 VDG text console. After the time is typed its setime prints "Clock Initialization Errors". That is the
        /// software on the disk, not the emulator: F$STime came back with the carry set and B = 0, because this Clock module
        /// jumps to the soft Clock2 SetTime entry (a bare RTS) without clearing the carry that the kernel's system-call
        /// dispatch left set. The later NitrOS-9 Clock module clears the carry first (level1/modules/clock.asm, FSTime:
        /// "clra clear carry"). The time is still set, which the date line after it shows.
        /// </remarks>
        [Test]
        public void Boot_NITR09_FromDrive0_ReachesShellPrompt_AndRunsDir()
        {
            string? diskPath = FindImage(Path.Combine("dsk", "NITR09.DSK"));
            if (diskPath == null)
            {
                Assert.Ignore("NITR09.DSK not found: set RETROIO_DRAGON_TEST_IMAGES to the folder that holds the dsk folder.");
                return;
            }

            // The root directory, read from the image with a separate OS-9 file system reader.
            BootAndRunDir(diskPath, new[] { "OS9Boot", "CMDS", "SYS", "DEFS", "startup" });
        }

        /// <summary>
        /// Boots a NitrOS-9 3.3.0 Dragon 64 boot disk from the NitrOS-9 snapshot builds, waits for the shell prompt and runs one
        /// command.
        /// </summary>
        /// <remarks>
        /// The three Dragon 64 boot disks of the snapshot (https://nitros9.sourceforge.io/snapshot/): 40 tracks on one side,
        /// 40 tracks on two sides and 80 tracks on two sides, all headerless. They use the Co42 42 by 24 graphics console. The
        /// image is looked up in the os9 folder of the RetroFS test images, then in the folder named by NITROS9_SNAPSHOT_IMAGES.
        /// </remarks>
        /// <param name="fileName">
        /// The image file name.
        /// </param>
        /// <param name="rootNames">
        /// The root directory of the image, read from it with a separate OS-9 file system reader.
        /// </param>
        [TestCase("NOS9_6809_L1_v030300_d64_40s_1.dsk", new[] { "OS9Boot", "CMDS", "SYS", "startup" })]
        [TestCase("NOS9_6809_L1_v030300_d64_40d_1.dsk", new[] { "OS9Boot", "CMDS", "SYS", "DEFS", "startup" })]
        [TestCase("NOS9_6809_L1_v030300_d64_80d.dsk", new[] { "OS9Boot", "CMDS", "SYS", "DEFS", "startup", "NITROS9" })]
        public void Boot_NitrOS9Snapshot_FromDrive0_ReachesShellPrompt_AndRunsDir(string fileName, string[] rootNames)
        {
            string? diskPath = FindImage(Path.Combine("os9", fileName));
            if (diskPath == null)
            {
                string? snapshot = Environment.GetEnvironmentVariable("NITROS9_SNAPSHOT_IMAGES");
                if (!string.IsNullOrEmpty(snapshot) && File.Exists(Path.Combine(snapshot, fileName)))
                {
                    diskPath = Path.Combine(snapshot, fileName);
                }
            }

            if (diskPath == null)
            {
                Assert.Ignore(fileName + " not found: put it in the os9 folder of RETROIO_DRAGON_TEST_IMAGES, or set NITROS9_SNAPSHOT_IMAGES to the folder that holds it.");
                return;
            }

            BootAndRunDir(diskPath, rootNames);
        }

        private static void BootAndRunDir(string diskPath, string[] expectedNames)
        {
            Dragon64Machine machine = new Dragon64Machine();
            // Run as fast as the host allows; the emulated time is still counted in CPU cycles.
            machine.Cpu6809.TurboMode = true;

            Assert.That(machine.MountDisk(0, diskPath, writeProtected: true), Is.True, "mounting the disk in drive 0 failed");
            // Power on with the cartridge already plugged in, so the cold start finds DragonDOS.
            machine.ColdReset();

            int frames = RunUntilScreenContains(machine, new[] { "OK" }, 200);
            TestContext.Out.WriteLine("Screen at the DragonDOS prompt after " + frames.ToString() + " fields:");
            TestContext.Out.WriteLine(ScreenText(machine));
            Assert.That(frames, Is.GreaterThanOrEqualTo(0), "DragonDOS never showed its OK prompt");

            TypeText(machine, "BOOT\r");

            // The shell prompt of NitrOS-9 Level 1 is "OS9:". A startup file that runs setime first asks "Time ? "
            // (NitrOS-9 cmds/setime.asm) and waits for an answer typed in yyyy/mm/dd hh:mm:ss form.
            frames = RunUntilScreenContains(machine, new[] { "OS9:", "Time ?" }, 6000);
            string screen = ScreenText(machine);
            TestContext.Out.WriteLine("Screen after BOOT (" + frames.ToString() + " fields, PC $" + machine.Cpu6809.Registers.PC.ToString("X4") + "):");
            TestContext.Out.WriteLine(screen);
            if (frames >= 0 && screen.IndexOf("OS9:", StringComparison.OrdinalIgnoreCase) < 0)
            {
                TypeText(machine, "2026/10/21 12:00:00\r");
                frames = RunUntilScreenContains(machine, new[] { "OS9:" }, 3000);
                screen = ScreenText(machine);
                TestContext.Out.WriteLine("Screen after the time was typed (" + frames.ToString() + " fields):");
                TestContext.Out.WriteLine(screen);
            }

            Assert.That(frames, Is.GreaterThanOrEqualTo(0), "NitrOS-9 never showed its OS9: shell prompt");
            Assert.That(screen.IndexOf("NITROS", StringComparison.OrdinalIgnoreCase), Is.GreaterThanOrEqualTo(0),
                "the NitrOS-9 banner is not on the screen");
            // The startup file runs "date -t" after setime, so the typed time must come back as a date.
            Assert.That(screen.IndexOf("October 21, 2026", StringComparison.OrdinalIgnoreCase), Is.GreaterThanOrEqualTo(0),
                "the time typed at the setime prompt did not come back from date");

            TypeText(machine, "dir\r");
            frames = RunUntilPromptAfter(machine, "OS9:dir", 3000);
            screen = ScreenText(machine);
            TestContext.Out.WriteLine("Screen after dir (" + frames.ToString() + " fields):");
            TestContext.Out.WriteLine(screen);
            Assert.That(frames, Is.GreaterThanOrEqualTo(0), "dir never returned to the shell prompt");
            int command = screen.LastIndexOf("OS9:dir", StringComparison.OrdinalIgnoreCase);
            string output = screen.Substring(command);
            Assert.That(output.IndexOf("Directory of .", StringComparison.OrdinalIgnoreCase), Is.GreaterThanOrEqualTo(0),
                "dir did not print its 'Directory of .' heading");
            for (int i = 0; i < expectedNames.Length; i++)
            {
                Assert.That(output.IndexOf(expectedNames[i], StringComparison.OrdinalIgnoreCase), Is.GreaterThanOrEqualTo(0),
                    "dir did not list " + expectedNames[i]);
            }
        }

        /// <summary>
        /// Finds a test image under the RetroFS test-image folder.
        /// </summary>
        /// <param name="relativePath">
        /// The image path below the test-image folder.
        /// </param>
        /// <returns>
        /// The full path, or null when the image is not there.
        /// </returns>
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
        internal static int RunUntilScreenContains(Dragon64Machine machine, string[] texts, int maxFrames)
        {
            for (int frame = 0; frame < maxFrames; frame++)
            {
                machine.Run(FrameInstructions);
                if ((frame & 7) != 7)
                {
                    continue;
                }

                string screen = ScreenText(machine);
                for (int i = 0; i < texts.Length; i++)
                {
                    if (screen.IndexOf(texts[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return frame + 1;
                    }
                }
            }

            return -1;
        }

        /// <summary>
        /// Runs whole fields until a new shell prompt shows below the line that echoed the command.
        /// </summary>
        /// <returns>
        /// The number of fields run, or -1 when that never happened.
        /// </returns>
        internal static int RunUntilPromptAfter(Dragon64Machine machine, string commandLine, int maxFrames)
        {
            for (int frame = 0; frame < maxFrames; frame++)
            {
                machine.Run(FrameInstructions);
                if ((frame & 7) != 7)
                {
                    continue;
                }

                string screen = ScreenText(machine);
                int command = screen.LastIndexOf(commandLine, StringComparison.OrdinalIgnoreCase);
                if (command >= 0 && screen.IndexOf("OS9:", command + commandLine.Length, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return frame + 1;
                }
            }

            return -1;
        }

        /// <summary>
        /// Types text through the keyboard matrix, giving the scan loop a few fields per key.
        /// </summary>
        /// <remarks>
        /// Characters go through the keyboard queue. ENTER is pressed and released after a fixed time instead, the way a person
        /// does: the queue holds a key down until the program has scanned its column several times, and after BOOT the
        /// DragonDOS loader stops scanning, so a queued ENTER would stay down until NitrOS-9 scanned it and read it as a second
        /// ENTER.
        /// </remarks>
        internal static void TypeText(Dragon64Machine machine, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\r')
                {
                    // Let every queued character reach the program first, or ENTER would be held down together with them.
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

        internal static void RunFrames(Dragon64Machine machine, int frames)
        {
            for (int f = 0; f < frames; f++)
            {
                machine.Run(FrameInstructions);
            }
        }

        /// <summary>
        /// Reads the text the VDG is showing, from either the 32 by 16 text screen or the NitrOS-9 Co42 graphics console.
        /// </summary>
        /// <remarks>
        /// The SAM display offset (F0-F6) times 512 is the start of the memory the VDG fetches, and the SAM V0-V2 bits say
        /// whether the VDG is in a text mode (all zero) or a graphics mode. The bytes are read from DRAM the way the video fetch
        /// reads them, past any ROM that sits over the same CPU addresses.
        /// </remarks>
        /// <returns>
        /// The screen as lines of text.
        /// </returns>
        internal static string ScreenText(Dragon64Machine machine)
        {
            SAMRegisters registers = machine.Sam.GetRegisters();
            uint baseAddress = registers.GetDisplayAddress();
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            if (registers.VdgMode != VdgMode.AlphaSemigraphics4)
            {
                return GraphicsConsoleText(bus, baseAddress);
            }

            return VdgTextScreen(bus, baseAddress);
        }

        /// <summary>
        /// Decodes the 42 by 24 console that the NitrOS-9 Co42 module draws on the 256 by 192 two-colour graphics screen.
        /// </summary>
        /// <remarks>
        /// Co42 draws each character as a 5 by 8 pixel shape in a 6 pixel wide cell: column c starts at pixel 6c, and text row
        /// y starts at screen byte 256y, with 32 bytes to each pixel line. Its shape table packs each shape into 5 bytes, the 8
        /// rows of 5 bits one after the other from the top bit down, for the characters $20 to $7E. The table is the last 485
        /// bytes of the Co42 module before its 3-byte CRC (NitrOS-9 level1/coco1/modules/co42.asm, CharacterShapes). The test
        /// reads that table out of the module NitrOS-9 loaded into RAM, so the shapes come from the running system itself.
        /// A cell that matches no shape, either way round (a reversed character), reads as '?'.
        /// </remarks>
        /// <returns>
        /// 24 lines of 42 characters, or a note when the Co42 module is not in memory.
        /// </returns>
        private static string GraphicsConsoleText(SystemBus.SystemBus bus, uint baseAddress)
        {
            uint module = FindModule(bus, "CO42");
            if (module == 0)
            {
                return "(graphics screen, and no Co42 module in memory)\n";
            }

            uint size = (uint)((bus.ReadMemory(module + 2) << 8) | bus.ReadMemory(module + 3));
            const int shapeCount = 0x7F - 0x20;
            uint table = module + size - 3 - (uint)((shapeCount + 1) * 5);
            System.Collections.Generic.Dictionary<long, char> shapes = new System.Collections.Generic.Dictionary<long, char>(shapeCount);
            for (int i = 0; i < shapeCount; i++)
            {
                long key = 0;
                for (int b = 0; b < 5; b++)
                {
                    key = (key << 8) | bus.ReadMemory(table + (uint)(i * 5 + b));
                }

                shapes.TryAdd(key, (char)(0x20 + i));
            }

            const long allBits = 0xFF_FFFF_FFFFL;
            StringBuilder all = new StringBuilder(24 * 43);
            for (int row = 0; row < 24; row++)
            {
                for (int col = 0; col < 42; col++)
                {
                    int pixel = col * 6;
                    long key = 0;
                    for (int line = 0; line < 8; line++)
                    {
                        uint address = baseAddress + (uint)(row * 256 + line * 32 + (pixel >> 3));
                        int pair = (bus.ReadVideoMemory(address) << 8) | bus.ReadVideoMemory(address + 1);
                        int bits = (pair >> (11 - (pixel & 7))) & 0x1F;
                        key = (key << 5) | (long)bits;
                    }

                    char ch;
                    if (!shapes.TryGetValue(key, out ch) && !shapes.TryGetValue(key ^ allBits, out ch))
                    {
                        ch = '?';
                    }

                    all.Append(ch);
                }

                all.Append('\n');
            }

            return all.ToString();
        }

        /// <summary>
        /// Finds an OS-9 module in RAM by name.
        /// </summary>
        /// <remarks>
        /// An OS-9 module starts with the sync bytes $87 $CD, then the module size and the offset of its name, and its first
        /// nine bytes XOR to $FF (the header parity). The name is stored with the top bit set on its last character.
        /// </remarks>
        /// <returns>
        /// The module address, or 0 when there is none.
        /// </returns>
        private static uint FindModule(SystemBus.SystemBus bus, string upperCaseName)
        {
            for (uint a = 0x0100; a < 0xFE00; a++)
            {
                if (bus.ReadMemory(a) != 0x87 || bus.ReadMemory(a + 1) != 0xCD)
                {
                    continue;
                }

                int parity = 0;
                for (uint i = 0; i < 9; i++)
                {
                    parity ^= bus.ReadMemory(a + i);
                }

                if (parity != 0xFF)
                {
                    continue;
                }

                uint name = a + (uint)((bus.ReadMemory(a + 4) << 8) | bus.ReadMemory(a + 5));
                int n = 0;
                bool same = true;
                while (n < 32)
                {
                    byte c = bus.ReadMemory(name + (uint)n);
                    char upper = char.ToUpperInvariant((char)(c & 0x7F));
                    if (n >= upperCaseName.Length || upper != upperCaseName[n])
                    {
                        same = false;
                        break;
                    }

                    n++;
                    if ((c & 0x80) != 0)
                    {
                        break;
                    }
                }

                if (same && n == upperCaseName.Length)
                {
                    return a;
                }
            }

            return 0;
        }

        /// <summary>
        /// Reads the 32 by 16 MC6847 text screen.
        /// </summary>
        /// <remarks>
        /// The MC6847 internal character set has codes $00-$1F for @ A-Z [ \ ] and arrows, and $20-$3F for space, digits and
        /// punctuation. With bit 6 set the character shows normally, with it clear in inverse video. The NitrOS-9 CoVDG module
        /// stores upper case and punctuation with bit 6 set and shows lower case letters as inverse upper case ($61-$7A become
        /// $01-$1A; NitrOS-9 level1/coco1/modules/covdg.asm), so an inverse letter is decoded as lower case. DragonDOS and
        /// BASIC only write normal characters.
        /// </remarks>
        /// <returns>
        /// Sixteen lines of 32 characters.
        /// </returns>
        private static string VdgTextScreen(SystemBus.SystemBus bus, uint baseAddress)
        {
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
                        // A semigraphics block, which is how the cursor shows; not text.
                        ch = ' ';
                    }
                    else if ((value & 0x40) == 0 && code >= 1 && code <= 26)
                    {
                        ch = (char)('a' + code - 1);
                    }

                    all.Append(ch);
                }

                all.Append('\n');
            }

            return all.ToString();
        }
    }
}
