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
    /// Loads the Juxtaposition tape on the Dragon 32 and checks the title picture the way a host shows it.
    /// </summary>
    /// <remarks>
    /// Juxtaposition: Barons of Ceti V (Wintersoft, 1985). Reference screenshots:
    /// https://archive.worldofdragon.org/index.php?title=Juxtaposition:_Barons_of_Ceti_V
    ///
    /// The title is a 4-colour picture: the SAM is in V = 6 (32 bytes on each of 192 lines, display at $0400) and the PIA
    /// drives the VDG pins A/G = 1, GM2-GM0 = 100, CSS = 0. That state, and the video RAM bytes below, were read from a
    /// second emulator at the same title screen and are identical in this one.
    ///
    /// The tape is not in the repository. Its path comes from DRAGON_JUXTAPOSITION_CAS and the test skips when that is not
    /// set. The ROM is the one built into the Dragon package.
    /// </remarks>
    [TestFixture]
    [Category("Dragon32")]
    [Category("Cassette")]
    [Category("VDG")]
    public class Dragon32JuxtapositionScreenTests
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

        // One emulated video field of MC6809 instructions, the same cadence the other Dragon boot tests use.
        private const int FrameInstructions = 17_000;

        // Lines of the title picture and their 32 video RAM bytes: the top of the "JUXTA" logo, the "POSITION" logo,
        // the "BARONS OF CETI V" box, "By John F." and "(c) 1985".
        private static readonly int[] ReferenceLines = { 12, 30, 70, 165, 186 };

        private static readonly string[] ReferenceBytes =
        {
            "00000DFC00000000003D5557F5557F57D5FF55FFFFF0000000000000DFC00000",
            "00000DF0EAAAC000FFFFC1403F003FF3FFFF3FE007FFFF003AAB0EAC37C00000",
            "00000DFFFFFFFFD7D5D7D7F775F557F7F555D7F7F7F55775FFFFFFFF7FC00000",
            "00000355555555570FFD5D7D77D7D5D575F557575FD5FFF3CD555555575D75D6",
            "04100000000000030000000C0000000D777D777577755D577D5D800000000000",
        };

        /// <summary>
        /// The title picture must show every line in full detail, as the host shows it.
        /// </summary>
        /// <remarks>
        /// The pixels are read the way the host reads them: it copies Capabilities.Width times Capabilities.Height pixels
        /// out of the framebuffer and stretches that picture over the screen. Each reference line is decoded as 128
        /// two-bit colour elements, two dots wide, and every element must show the same colour as every other element with
        /// the same value, with a different colour for each value. When the VDG reported 128 by 96 for SAM V = 6 the host
        /// showed each 256-wide line as two 128-wide rows and the picture came out as bands.
        /// </remarks>
        [Test]
        public void TitlePicture_FromTape_ShowsEveryLine()
        {
            string? tape = Environment.GetEnvironmentVariable("DRAGON_JUXTAPOSITION_CAS");
            if (string.IsNullOrEmpty(tape) || !File.Exists(tape))
            {
                Assert.Ignore("Juxtaposition tape not found: set DRAGON_JUXTAPOSITION_CAS to the path of ju-cas.cas.");
                return;
            }

            Dragon32Machine machine = new Dragon32Machine();
            // Run as fast as the host allows; the emulated time is still counted in CPU cycles.
            machine.Cpu6809.TurboMode = true;
            machine.ColdReset();
            RunFrames(machine, 150);

            Assert.That(machine.Storage.Mount("tape", 0, new MemoryStream(File.ReadAllBytes(tape)), "ju-cas.cas", true), Is.True,
                "mounting the tape failed");

            // The first file on the tape is a machine-code loader, so BASIC loads it with CLOADM; it starts by itself.
            TypeText(machine, "CLOADM\r");

            string failure = "";
            for (int frame = 0; frame < 2000; frame++)
            {
                machine.Run(FrameInstructions);
                if ((frame & 7) != 7)
                {
                    continue;
                }

                failure = CheckTitle(machine);
                if (failure.Length == 0)
                {
                    TestContext.Out.WriteLine("Title picture matched " + frame.ToString() + " fields after CLOADM.");
                    return;
                }
            }

            Assert.Fail("The title picture never showed in full detail. Last mismatch: " + failure);
        }

        /// <summary>
        /// At the game's "What now?" prompt the Left arrow deletes the last typed character, and
        /// on an empty line it does nothing; the turn keys are typed as Right, Down, Up and @.
        /// </summary>
        /// <remarks>
        /// Read from the game's own code: its line editor at $4AF0 takes each key from the ROM's
        /// keyboard routine (JSR $8006). With the line empty ($6B59 = 0) a key code 8 (Left) goes
        /// straight back to waiting; with text on the line it removes one character. So the Left
        /// arrow never acts as a direction key in this game, on the real machine either. The key is
        /// pressed the way the desktop host presses a physical key.
        /// </remarks>
        [Test]
        public void LeftArrow_AtCommandPrompt_DeletesTheLastCharacter()
        {
            string? tape = Environment.GetEnvironmentVariable("DRAGON_JUXTAPOSITION_CAS");
            if (string.IsNullOrEmpty(tape) || !File.Exists(tape))
            {
                Assert.Ignore("Juxtaposition tape not found: set DRAGON_JUXTAPOSITION_CAS to the path of ju-cas.cas.");
                return;
            }

            Dragon32Machine machine = new Dragon32Machine();
            machine.Cpu6809.TurboMode = true;
            machine.ColdReset();
            RunFrames(machine, 150);
            Assert.That(machine.Storage.Mount("tape", 0, new MemoryStream(File.ReadAllBytes(tape)), "ju-cas.cas", true), Is.True,
                "mounting the tape failed");
            TypeText(machine, "CLOADM\r");

            // The title waits for any key, then the game shows its first "What now?" prompt.
            RunFrames(machine, 3000);
            machine.Keyboard.KeyDown(HostKey.Space);
            RunFrames(machine, 5);
            machine.Keyboard.KeyUp(HostKey.Space);
            RunFrames(machine, 400);

            // Empty the command line with Left, one press at a time.
            const ushort lineLength = 0x6B59;
            for (int i = 0; i < 8 && machine.Bus.ReadMemory(lineLength) != 0; i++)
            {
                PressLeft(machine);
            }

            Assert.That(machine.Bus.ReadMemory(lineLength), Is.EqualTo(0), "the command line did not empty");

            machine.Keyboard.QueueText("AB");
            RunFrames(machine, 60);
            Assert.That(machine.Bus.ReadMemory(lineLength), Is.EqualTo(2), "typing AB");

            PressLeft(machine);
            Assert.That(machine.Bus.ReadMemory(lineLength), Is.EqualTo(1), "Left after AB");

            PressLeft(machine);
            PressLeft(machine);
            Assert.That(machine.Bus.ReadMemory(lineLength), Is.EqualTo(0), "Left on an empty line");
        }

        private static void PressLeft(Dragon32Machine machine)
        {
            ((RetroCore.Machines.Base.IInputMachine)machine).KeyDown(HostKey.Left);
            RunFrames(machine, 4);
            ((RetroCore.Machines.Base.IInputMachine)machine).KeyUp(HostKey.Left);
            RunFrames(machine, 60);
        }

        /// <summary>
        /// Compares the reference lines with what the host would show.
        /// </summary>
        /// <returns>
        /// An empty string when every reference line matches, otherwise what differs.
        /// </returns>
        private static string CheckTitle(Dragon32Machine machine)
        {
            int width = machine.Vdg.Capabilities.Width;
            int height = machine.Vdg.Capabilities.Height;
            uint[] frame = machine.Vdg.DisplayMemory;
            if (width < 1 || height < 1 || frame.Length < width * height)
            {
                return "no picture: " + width.ToString() + " x " + height.ToString();
            }

            Span<uint> colours = stackalloc uint[4];
            Span<bool> seen = stackalloc bool[4];
            for (int line = 0; line < ReferenceLines.Length; line++)
            {
                int y = ReferenceLines[line];
                string hex = ReferenceBytes[line];
                seen.Clear();

                // The host stretches its Width x Height picture over the 256 x 192 screen.
                int hostY = y * height / 192;
                for (int element = 0; element < 128; element++)
                {
                    int value = (Convert.ToInt32(hex.Substring((element / 4) * 2, 2), 16) >> (2 * (3 - (element & 3)))) & 3;
                    for (int dot = 0; dot < 2; dot++)
                    {
                        int x = (element * 2) + dot;
                        int hostX = x * width / 256;
                        uint shown = frame[(hostY * width) + hostX];
                        if (!seen[value])
                        {
                            for (int other = 0; other < 4; other++)
                            {
                                if (seen[other] && colours[other] == shown)
                                {
                                    return "line " + y.ToString() + " dot " + x.ToString() + ": values " + other.ToString() + " and "
                                        + value.ToString() + " show the same colour " + shown.ToString("X8");
                                }
                            }

                            seen[value] = true;
                            colours[value] = shown;
                        }
                        else if (colours[value] != shown)
                        {
                            return "line " + y.ToString() + " dot " + x.ToString() + ": value " + value.ToString() + " shows "
                                + shown.ToString("X8") + ", earlier " + colours[value].ToString("X8");
                        }
                    }
                }
            }

            return "";
        }

        /// <summary>
        /// Types text through the keyboard matrix, giving the scan loop a few fields per key.
        /// </summary>
        /// <remarks>
        /// ENTER is pressed and released after a fixed time, the same way the Dragon 64 boot tests do it.
        /// </remarks>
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
