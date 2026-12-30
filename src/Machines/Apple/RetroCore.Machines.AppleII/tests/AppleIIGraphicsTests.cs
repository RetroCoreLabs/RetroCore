//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// What the picture shows in every display mode. The tests look at the drawn dots, not at the
    /// soft switches. Expected values: Apple IIe Technical Reference Manual, chapter 2 (modes, pages,
    /// Tables 2-6, 2-7 and 2-8) and chapter 7 (the half-dot delay); the colour values are those of
    /// Apple IIgs Technical Note 63.
    /// </summary>
    [TestFixture]
    public class AppleIIGraphicsTests
    {
        private const uint Black = 0xFF000000;
        private const uint White = 0xFFFFFFFF;
        private const uint Purple = 0xFFDD22DD;
        private const uint Blue = 0xFF2222FF;
        private const uint Green = 0xFF11DD00;
        private const uint Orange = 0xFFFF6600;

        // Table 2-6, in the order of the nibble.
        private static readonly uint[] LowResColors =
        {
            Black, 0xFFDD0033, 0xFF000099, Purple, 0xFF007722, 0xFF555555, Blue, 0xFF66AAFF,
            0xFF885500, Orange, 0xFFAAAAAA, 0xFFFF9988, Green, 0xFFFFFF00, 0xFF44FF99, White,
        };

        // The colour at one of the 560 dot positions of a line.
        private static uint Dot(AppleIIMachine machine, int x, int y)
        {
            int width = machine.Video.Capabilities.Width;
            return machine.Video.GetDisplayBuffer()![(y * width) + (x * width / 560)];
        }

        // Touches soft switches, the way a program does it, and draws one picture.
        private static void Show(AppleIIMachine machine, params uint[] switches)
        {
            for (int i = 0; i < switches.Length; i++) machine.Bus.ReadMemory(switches[i]);
            machine.Video.RenderFrame();
        }

        // A machine whose text page is all spaces, so no text is drawn.
        private static T Clear<T>(T machine) where T : AppleIIMachine
        {
            Array.Fill(machine.Memory.MainRam, (byte)0xA0, 0x0400, 0x0800);
            return machine;
        }

        [Test]
        public void LowRes_ShowsTheSixteenColors_LowNibbleOnTop()
        {
            AppleIIMachine machine = Clear(new AppleIIPlusMachine());
            for (int color = 0; color < 16; color++)
            {
                machine.Memory.MainRam[0x0400 + color] = (byte)(color | ((15 - color) << 4));
            }

            Show(machine, 0xC050, 0xC052, 0xC054, 0xC056);

            Assert.Multiple(() =>
            {
                for (int color = 0; color < 16; color++)
                {
                    int left = color * 14;
                    Assert.That(Dot(machine, left, 0), Is.EqualTo(LowResColors[color]), "top left of block " + color);
                    Assert.That(Dot(machine, left + 13, 3), Is.EqualTo(LowResColors[color]), "bottom right of block " + color);
                    Assert.That(Dot(machine, left, 4), Is.EqualTo(LowResColors[15 - color]), "the block below " + color);
                    Assert.That(Dot(machine, left + 13, 7), Is.EqualTo(LowResColors[15 - color]), "the end of the block below " + color);
                }
            });
        }

        [Test]
        public void HighRes_LoneDots_HaveTheColorsOfTable27()
        {
            AppleIIMachine machine = Clear(new AppleIIPlusMachine());
            byte[] ram = machine.Memory.MainRam;
            ram[0x2000] = 0x04;                 // line 0, dot 2: even
            ram[0x2400] = 0x08;                 // line 1, dot 3: odd
            ram[0x2800] = 0x84;                 // line 2, dot 2 with bit 7 on
            ram[0x2C00] = 0x88;                 // line 3, dot 3 with bit 7 on
            ram[0x3000] = 0x0C;                 // line 4, dots 2 and 3

            Show(machine, 0xC050, 0xC052, 0xC054, 0xC057);

            Assert.Multiple(() =>
            {
                Assert.That(Dot(machine, 3, 0), Is.Not.EqualTo(Purple), "nothing left of dot 2");
                Assert.That(Dot(machine, 4, 0), Is.EqualTo(Purple));
                Assert.That(Dot(machine, 5, 0), Is.EqualTo(Purple));
                Assert.That(Dot(machine, 6, 0), Is.EqualTo(Black));
                Assert.That(Dot(machine, 6, 1), Is.EqualTo(Green));
                Assert.That(Dot(machine, 5, 2), Is.EqualTo(Blue));
                Assert.That(Dot(machine, 7, 3), Is.EqualTo(Orange));
                Assert.That(Dot(machine, 4, 4), Is.EqualTo(White));
                Assert.That(Dot(machine, 7, 4), Is.EqualTo(White));
                Assert.That(Dot(machine, 8, 4), Is.EqualTo(Black));
            });
        }

        /// <summary>Bit 7 delays the dots of its byte by half a dot, one of the 560 positions.</summary>
        [Test]
        public void HighRes_Bit7_MovesTheDotsHalfADotRight()
        {
            AppleIIMachine machine = Clear(new AppleIIPlusMachine());
            byte[] ram = machine.Memory.MainRam;
            ram[0x2000] = 0x06;
            ram[0x2400] = 0x86;

            Show(machine, 0xC050, 0xC052, 0xC054, 0xC057);

            Assert.Multiple(() =>
            {
                Assert.That(Dot(machine, 1, 0), Is.EqualTo(Black));
                Assert.That(Dot(machine, 2, 0), Is.EqualTo(White));
                Assert.That(Dot(machine, 5, 0), Is.EqualTo(White));
                Assert.That(Dot(machine, 6, 0), Is.EqualTo(Black));
                Assert.That(Dot(machine, 2, 1), Is.EqualTo(Black));
                Assert.That(Dot(machine, 3, 1), Is.EqualTo(White));
                Assert.That(Dot(machine, 6, 1), Is.EqualTo(White));
                Assert.That(Dot(machine, 7, 1), Is.EqualTo(Black));
            });
        }

        /// <summary>Every second dot on is a solid colour, also over the edge between two bytes.</summary>
        [Test]
        public void HighRes_EverySecondDotOn_IsASolidColor()
        {
            AppleIIMachine machine = Clear(new AppleIIPlusMachine());
            for (int column = 0; column < 40; column++)
            {
                machine.Memory.MainRam[0x2000 + column] = (byte)((column & 1) == 0 ? 0x55 : 0x2A);
                machine.Memory.MainRam[0x2400 + column] = (byte)((column & 1) == 0 ? 0xAA : 0xD5);
            }

            Show(machine, 0xC050, 0xC052, 0xC054, 0xC057);

            Assert.Multiple(() =>
            {
                for (int x = 4; x < 556; x++)
                {
                    Assert.That(Dot(machine, x, 0), Is.EqualTo(Purple), "dot position " + x);
                    Assert.That(Dot(machine, x, 1), Is.EqualTo(Orange), "dot position " + x + " with bit 7 on");
                }
            });
        }

        /// <summary>
        /// The lines of the high-resolution page follow the text page in steps of 8, with the line in
        /// the group of 8 on address bits 10 to 12.
        /// </summary>
        [TestCase(0, 0x2000)]
        [TestCase(1, 0x2400)]
        [TestCase(8, 0x2080)]
        [TestCase(64, 0x2028)]
        [TestCase(191, 0x3FD0)]
        public void HighRes_EveryLineIsAtItsAddress(int y, int address)
        {
            AppleIIMachine machine = Clear(new AppleIIPlusMachine());
            machine.Memory.MainRam[address] = 0x7F;

            Show(machine, 0xC050, 0xC052, 0xC054, 0xC057);

            Assert.That(Dot(machine, 6, y), Is.EqualTo(White));
            Assert.That(Dot(machine, 6, (y + 1) % 192), Is.EqualTo(Black));
        }

        [TestCase(0xC056u, TestName = "Mixed_LowRes_LastFourLinesAreText")]
        [TestCase(0xC057u, TestName = "Mixed_HighRes_LastFourLinesAreText")]
        public void Mixed_LastFourLinesAreText(uint resolution)
        {
            AppleIIMachine machine = Clear(new AppleIIPlusMachine());
            byte[] ram = machine.Memory.MainRam;
            Array.Fill(ram, (byte)0x7F, 0x2000, 0x2000);
            ram[0x05D0] = 0x99;                 // row 19: the last row of graphics
            ram[0x0650] = 0x20;                 // row 20: an inverse space, a white cell

            Show(machine, 0xC050, 0xC053, 0xC054, resolution);

            Assert.Multiple(() =>
            {
                uint graphics = resolution == 0xC056u ? Orange : White;
                Assert.That(Dot(machine, 5, 159), Is.EqualTo(graphics), "the last line of graphics");
                Assert.That(Dot(machine, 5, 160), Is.EqualTo(White), "the first line of text");
                Assert.That(Dot(machine, 20, 160), Is.EqualTo(Black), "a space beside it");
                Assert.That(Dot(machine, 20, 191), Is.EqualTo(Black), "the last line of text");
            });
        }

        [Test]
        public void Page2_ShowsTheSecondPageOfEveryMode()
        {
            AppleIIMachine machine = Clear(new AppleIIPlusMachine());
            byte[] ram = machine.Memory.MainRam;
            ram[0x4000] = 0x7F;
            ram[0x0800] = 0x99;

            Show(machine, 0xC050, 0xC052, 0xC055, 0xC057);
            uint highRes = Dot(machine, 6, 0);
            Show(machine, 0xC056);
            uint lowRes = Dot(machine, 6, 0);
            ram[0x0800] = 0x20;
            Show(machine, 0xC051);
            uint text = Dot(machine, 6, 0);

            Assert.Multiple(() =>
            {
                Assert.That(highRes, Is.EqualTo(White));
                Assert.That(lowRes, Is.EqualTo(Orange));
                Assert.That(text, Is.EqualTo(White));
            });
        }

        /// <summary>
        /// With 80STORE on, PAGE2 picks the memory the processor sees and not the page shown; and the
        /// display does not follow RAMRD either: it reads main memory in a 40-column mode.
        /// </summary>
        [Test]
        public void IIe_MemorySwitchesOfTheProcessor_DoNotChangeThePicture()
        {
            AppleIIMachine machine = Clear(new AppleIIeMachine());
            machine.Memory.MainRam[0x2000] = 0x7F;
            machine.Memory.MainRam[0x0400] = 0x20;

            machine.Bus.WriteMemory(0xC001, 0);     // 80STORE on
            machine.Bus.WriteMemory(0xC003, 0);     // RAMRD on: the processor reads auxiliary memory
            Show(machine, 0xC050, 0xC052, 0xC055, 0xC057);
            uint highRes = Dot(machine, 6, 0);
            Show(machine, 0xC051);
            uint text = Dot(machine, 6, 0);

            Assert.That(highRes, Is.EqualTo(White), "high resolution");
            Assert.That(text, Is.EqualTo(White), "text");
        }

        /// <summary>
        /// A write to $C000 turns 80STORE off (Table 2-10). The keyboard answers a read of the same
        /// address, so the write must reach the soft switches from there. The IIe ROM turns 80STORE on
        /// and off when it scrolls; with it left on, HGR2 went on showing page 1.
        /// </summary>
        [Test]
        public void IIe_WriteToTheKeyboardAddress_Turns80StoreOff()
        {
            AppleIIMachine machine = Clear(new AppleIIeMachine());
            machine.Memory.MainRam[0x4000] = 0x7F;
            machine.Keyboard.SetKeyboardInput((byte)'A');

            machine.Bus.WriteMemory(0xC001, 0);
            machine.Bus.WriteMemory(0xC000, 0);
            Show(machine, 0xC050, 0xC052, 0xC055, 0xC057);

            Assert.That(machine.SoftSwitches.Store80, Is.False);
            Assert.That(Dot(machine, 6, 0), Is.EqualTo(White), "page 2 is shown");
            Assert.That(machine.Bus.ReadMemory(0xC000), Is.EqualTo(0xC1), "the key is still there");
        }

        /// <summary>80 columns: the even columns come from auxiliary memory, the odd ones from main memory.</summary>
        [Test]
        public void IIe_Text80_ShowsAuxiliaryThenMainMemory()
        {
            AppleIIMachine machine = Clear(new AppleIIeMachine());
            Array.Fill(machine.Memory.AuxRam, (byte)0xA0, 0x0400, 0x0400);
            machine.Memory.AuxRam[0x0400] = 0x20;       // column 0
            machine.Memory.MainRam[0x0401] = 0x20;      // column 3
            machine.Memory.AuxRam[0x0402] = 0xC1;       // column 4: A
            machine.Memory.MainRam[0x0402] = 0xC2;      // column 5: B

            machine.Bus.WriteMemory(0xC00D, 0);
            Show(machine, 0xC051);

            Assert.Multiple(() =>
            {
                Assert.That(Dot(machine, 0, 0), Is.EqualTo(White));
                Assert.That(Dot(machine, 6, 0), Is.EqualTo(White));
                Assert.That(Dot(machine, 7, 0), Is.EqualTo(Black));
                Assert.That(Dot(machine, 20, 0), Is.EqualTo(Black));
                Assert.That(Dot(machine, 21, 0), Is.EqualTo(White));
                Assert.That(Dot(machine, 27, 0), Is.EqualTo(White));
                Assert.That(Dot(machine, 42, 0), Is.EqualTo(Black));
                string row = machine.ReadScreenText()[0];
                Assert.That(row.Length, Is.EqualTo(80));
                Assert.That(row.Substring(0, 6), Is.EqualTo("    AB"));
            });
        }

        /// <summary>
        /// Double high resolution (80COL and HIRES on, $C05E touched): seven dots from auxiliary and
        /// seven from main memory, coloured by any four dots beside each other (Table 2-8).
        /// </summary>
        [TestCase(0x08, 0x11, 0x22, 0x44, 1)]
        [TestCase(0x44, 0x08, 0x11, 0x22, 8)]
        [TestCase(0x4C, 0x19, 0x33, 0x66, 9)]
        [TestCase(0x22, 0x44, 0x08, 0x11, 4)]
        [TestCase(0x66, 0x4C, 0x19, 0x33, 12)]
        [TestCase(0x6E, 0x5D, 0x3B, 0x77, 13)]
        [TestCase(0x11, 0x22, 0x44, 0x08, 2)]
        [TestCase(0x19, 0x33, 0x66, 0x4C, 3)]
        [TestCase(0x5D, 0x3B, 0x77, 0x6E, 11)]
        [TestCase(0x33, 0x66, 0x4C, 0x19, 6)]
        [TestCase(0x3B, 0x77, 0x6E, 0x5D, 7)]
        [TestCase(0x77, 0x6E, 0x5D, 0x3B, 14)]
        [TestCase(0x7F, 0x7F, 0x7F, 0x7F, 15)]
        public void IIe_DoubleHighRes_HasTheColorsOfTable28(int aux0, int main1, int aux2, int main3, int color)
        {
            AppleIIMachine machine = Clear(new AppleIIeMachine());
            for (int column = 0; column < 40; column += 2)
            {
                machine.Memory.AuxRam[0x2000 + column] = (byte)aux0;
                machine.Memory.MainRam[0x2000 + column] = (byte)main1;
                machine.Memory.AuxRam[0x2001 + column] = (byte)aux2;
                machine.Memory.MainRam[0x2001 + column] = (byte)main3;
            }

            machine.Bus.WriteMemory(0xC00D, 0);
            Show(machine, 0xC050, 0xC052, 0xC054, 0xC057, 0xC05E);

            Assert.Multiple(() =>
            {
                for (int x = 4; x < 556; x++)
                {
                    Assert.That(Dot(machine, x, 0), Is.EqualTo(LowResColors[color]), "dot position " + x);
                }
            });
        }

        /// <summary>With $C05F touched last, 80COL on and HIRES on show the plain high-resolution page.</summary>
        [Test]
        public void IIe_DoubleHighResOff_ShowsPlainHighRes()
        {
            AppleIIMachine machine = Clear(new AppleIIeMachine());
            machine.Memory.MainRam[0x2000] = 0x04;
            machine.Memory.AuxRam[0x2000] = 0x7F;

            machine.Bus.WriteMemory(0xC00D, 0);
            Show(machine, 0xC050, 0xC052, 0xC054, 0xC057, 0xC05F);

            Assert.That(Dot(machine, 0, 0), Is.EqualTo(Black));
            Assert.That(Dot(machine, 4, 0), Is.EqualTo(Purple));
        }

        /// <summary>Only the text that is on the screen reads back as text.</summary>
        [Test]
        public void ReadScreenText_ReadsOnlyWhatIsShown()
        {
            AppleIIMachine machine = Clear(new AppleIIPlusMachine());
            machine.Memory.MainRam[0x0400] = 0xC1;      // A in row 0
            machine.Memory.MainRam[0x0650] = 0xC2;      // B in row 20

            Show(machine, 0xC050, 0xC053, 0xC054, 0xC057);
            string[] mixed = machine.ReadScreenText();
            Show(machine, 0xC052);
            string[] graphics = machine.ReadScreenText();

            Assert.That(mixed.Length, Is.EqualTo(24));
            Assert.That(mixed[0].Trim(), Is.Empty, "row 0 is under the graphics");
            Assert.That(mixed[20][0], Is.EqualTo('B'));
            Assert.That(graphics, Is.Empty);
        }
    }

    /// <summary>
    /// The graphics of the BASIC in ROM, on every model: the program is typed on the keyboard and the
    /// picture is looked at. Applesoft: GR and HGR leave four lines of text at the bottom, HGR2 shows
    /// page 2 on the full screen. The original ][ has Integer BASIC, which has GR only.
    /// </summary>
    [TestFixture]
    public class AppleIIBasicGraphicsTests
    {
        private static readonly Type[] ApplesoftModels =
        {
            typeof(AppleIIMachine), typeof(AppleIIPlusMachine), typeof(AppleIIJPlusMachine),
            typeof(AppleIIeMachine), typeof(AppleIIeEnhancedMachine), typeof(AppleIICloneMachine),
        };

        [TestCaseSource(nameof(ApplesoftModels))]
        public void Applesoft_Gr_DrawsColoredBlocks(Type model)
        {
            AppleIIMachine machine = Start(model);
            Type(machine, "10 GR\r20 COLOR=9\r30 HLIN 0,39 AT 10\r40 COLOR=6\r50 VLIN 0,39 AT 20\rRUN\r");

            AssertColor(machine, 100, 41, 0xFFFF6600, "the orange line across");
            AssertColor(machine, 285, 100, 0xFF2222FF, "the blue line down");
            AssertColor(machine, 100, 60, 0xFF000000, "an empty block");
            Assert.That(WhiteDotsUnderTheGraphics(machine), Is.GreaterThan(0), "BASIC writes under the graphics");
        }

        [TestCaseSource(nameof(ApplesoftModels))]
        public void Applesoft_Hgr_DrawsColoredLines(Type model)
        {
            AppleIIMachine machine = Start(model);
            Type(machine, HighResProgram("HGR"));

            AssertHighResColors(machine);
            Assert.That(WhiteDotsUnderTheGraphics(machine), Is.GreaterThan(0), "BASIC writes under the graphics");
        }

        [TestCaseSource(nameof(ApplesoftModels))]
        public void Applesoft_Hgr2_DrawsOnTheFullScreen(Type model)
        {
            AppleIIMachine machine = Start(model);
            Type(machine, HighResProgram("HGR2"));

            AssertHighResColors(machine);
            AssertColor(machine, 300, 190, 0xFFFFFFFF, "a line in the last rows, where HGR has text");
        }

        [Test]
        public void IntegerBasic_Gr_DrawsColoredBlocks()
        {
            AppleIIMachine machine = Start(typeof(AppleIIOriginalMachine));
            // The first Monitor starts with its own prompt; Control-B starts BASIC.
            Type(machine, "\u0002\r10 GR\r20 COLOR=9\r30 HLIN 0,39 AT 10\r40 END\rRUN\r");

            AssertColor(machine, 100, 41, 0xFFFF6600, "the orange line across");
            AssertColor(machine, 100, 60, 0xFF000000, "an empty block");
        }

        // One line per HCOLOR value, 1 to 7, at y = 20, 40 ... 140, and a white one at y = 190 (page 2 only).
        private static string HighResProgram(string mode)
            => "10 " + mode + "\r20 FOR C=1 TO 7\r30 HCOLOR=C\r40 HPLOT 10,C*20 TO 269,C*20\r50 NEXT\r"
                + (mode == "HGR2" ? "60 HCOLOR=3\r70 HPLOT 10,190 TO 269,190\r80 GOTO 80\r" : "60 VTAB 22\r70 PRINT C\r") + "RUN\r";

        // HCOLOR 1 to 7: green, purple and white with bit 7 off; black, orange, blue and white with it on.
        private static void AssertHighResColors(AppleIIMachine machine)
        {
            uint[] colors = { 0xFF11DD00, 0xFFDD22DD, 0xFFFFFFFF, 0xFF000000, 0xFFFF6600, 0xFF2222FF, 0xFFFFFFFF };
            for (int i = 0; i < colors.Length; i++)
            {
                AssertColor(machine, 300, (i + 1) * 20, colors[i], "HCOLOR " + (i + 1));
            }
            AssertColor(machine, 300, 30, 0xFF000000, "between the lines");
        }

        // The dots that are on in the last four rows, the text window of GR and HGR.
        private static int WhiteDotsUnderTheGraphics(AppleIIMachine machine)
        {
            uint[] picture = machine.Video.GetDisplayBuffer()!;
            int count = 0;
            for (int i = 160 * machine.Video.Capabilities.Width; i < picture.Length; i++)
            {
                if (picture[i] == 0xFFFFFFFF) count++;
            }
            return count;
        }

        private static void AssertColor(AppleIIMachine machine, int x, int y, uint color, string what)
        {
            machine.Video.RenderFrame();
            int width = machine.Video.Capabilities.Width;
            uint shown = machine.Video.GetDisplayBuffer()![(y * width) + (x * width / 560)];
            Assert.That(shown.ToString("X8"), Is.EqualTo(color.ToString("X8")), what);
        }

        private static AppleIIMachine Start(Type model)
        {
            AppleIIMachine machine = (AppleIIMachine)Activator.CreateInstance(model)!;
            for (int i = 0; i < machine.RomReport.Count; i++)
            {
                if (machine.RomReport[i].Slot == "system" && !machine.RomReport[i].IsSatisfied)
                {
                    Assert.Ignore(AppleIIFiles.Missing(AppleIIFiles.Rom("the system ROM of the " + model.Name)));
                }
            }
            machine.Cpu.TurboMode = true;
            machine.Run(2_000_000);
            return machine;
        }

        // Types on the keyboard: the next key comes when the machine has taken the last one ($C010).
        private static void Type(AppleIIMachine machine, string keys)
        {
            for (int i = 0; i < keys.Length; i++)
            {
                machine.Keyboard.SetKeyboardInput((byte)keys[i]);
                for (int wait = 0; wait < 2000 && (machine.Keyboard.KeyboardRegister & 0x80) != 0; wait++)
                {
                    machine.Run(1000);
                }
                Assert.That(machine.Keyboard.KeyboardRegister & 0x80, Is.Zero,
                    "key " + i + " was not taken\n" + string.Join("\n", machine.ReadScreenText()));
            }
            machine.Run(6_000_000);
        }
    }
}
