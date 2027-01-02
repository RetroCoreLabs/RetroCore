//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Machines;
using RetroCore.Chips.Motorola.Video.MC6847;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// The video chip of the Color Computers, from a program's write to $FF22 to the picture.
    /// </summary>
    /// <remarks>
    /// Sources: Radio Shack Technical Bulletin CC:28, 1984 (which models have which chip); Color Computer 2 Service
    /// Manual, 26-3026/3027 (port B of the second PIA: bit 3 CSS, 4 to 6 GM0 to GM2, 7 A/G); Motorola MC6847T1 data
    /// sheet, ADI-1048, 1985.
    /// </remarks>
    [TestFixture]
    [Category("VDG")]
    public class Coco2VideoChipTests
    {
        private const uint Rgb = 0x00FFFFFF;
        private const uint Black = 0x000000;
        private const uint Green = 0x1BFF00;
        private const uint Yellow = 0xFFFF1F;
        private const uint Blue = 0x3C12FF;
        private const uint Red = 0xB9003C;
        private const uint Orange = 0xFF8300;

        private const int CyclesInTwoFields = 2 * 262 * 57;

        // The program writes to the PIA as BASIC does: all of port B's high bits are outputs.
        private static void Poke(Coco12MachineBase machine, byte portB)
        {
            machine.Bus.WriteMemory(0xFF23, 0x00);
            machine.Bus.WriteMemory(0xFF22, 0xF8);
            machine.Bus.WriteMemory(0xFF23, 0x04);
            machine.Bus.WriteMemory(0xFF22, portB);
        }

        // The first cell of the picture, with a dot for every element that is not black.
        private static string Cell(Coco12MachineBase machine, uint bright)
        {
            machine.Vdg.Tick(CyclesInTwoFields);
            uint[] picture = machine.Vdg.DisplayMemory;
            char[] cell = new char[8 * 12];
            for (int i = 0; i < cell.Length; i++)
            {
                uint colour = picture[i / 8 * 256 + i % 8] & Rgb;
                Assert.That(colour, Is.EqualTo(bright).Or.EqualTo(Black));
                cell[i] = colour == bright ? '#' : '.';
            }
            return new string(cell);
        }

        private static string Turned(string cell)
        {
            char[] turned = cell.ToCharArray();
            for (int i = 0; i < turned.Length; i++) turned[i] = turned[i] == '#' ? '.' : '#';
            return new string(turned);
        }

        // MC6847T1 data sheet, figure 24.
        private const string CapitalA =
            "........" + "....#..." + "...#.#.." + "..#...#." + "..#...#." + "..#####." +
            "..#...#." + "..#...#." + "........" + "........" + "........" + "........";

        private const string SmallA =
            "........" + "........" + "........" + "...###.." + "......#." + "...####." +
            "..#...#." + "...####." + "........" + "........" + "........" + "........";

        /// <summary>
        /// Code 01 with every setting of bits 3 to 6 of $FF22 (figure 20 of the data sheet).
        /// </summary>
        /// <param name="setting">
        /// Bits 3 to 6 of $FF22, moved down to bits 0 to 3: CSS, GM0, GM1 and GM2.
        /// </param>
        [Test]
        public void Coco2_PortBPicksLettersInverseColourAndBorder([Range(0, 15)] int setting)
        {
            Coco2Machine machine = new Coco2Machine();
            machine.Bus.WriteMemory(0x0400, 0x01);
            Poke(machine, (byte)(setting << 3));

            bool css = (setting & 1) != 0, gm0 = (setting & 2) != 0, gm1 = (setting & 4) != 0, gm2 = (setting & 8) != 0;
            // With GM0 low the letter is bright on black; the small letter is black on bright. GM1 turns both round.
            string expected = gm0 ? Turned(SmallA) : CapitalA;
            if (gm1) expected = Turned(expected);
            Assert.That(Cell(machine, css ? Orange : Green), Is.EqualTo(expected));

            uint border = gm2 && !gm1 ? (css ? Orange : Green) : Black;
            Assert.That(machine.Vdg.BorderColor & Rgb, Is.EqualTo(border));
        }

        /// <summary>
        /// The first CoCo 2s and the CoCo 1 have the MC6847: bits 4 to 6 change no letter.
        /// </summary>
        /// <param name="model">
        /// The model, <c>coco1</c> or <c>coco2</c>.
        /// </param>
        /// <param name="gm">
        /// GM0 to GM2, bits 4 to 6 of $FF22.
        /// </param>
        [Test]
        public void Mc6847_HasNoSmallLetters([Values("coco1", "coco2")] string model, [Range(0, 7)] int gm)
        {
            Coco12MachineBase machine = model == "coco1" ? new Coco1Machine() : new Coco2Machine();
            if (model == "coco2") machine.ConfigureFromArgs(new[] { "--vdg=mc6847" });
            Assert.That(machine.Vdg.Part, Is.EqualTo(VdgPart.MC6847));

            machine.Bus.WriteMemory(0x0400, 0x01);
            Poke(machine, (byte)(gm << 4));
            // Two lines lower than on the MC6847T1 (its data sheet, page 13).
            Assert.That(Cell(machine, Green), Is.EqualTo(new string('.', 16) + CapitalA.Substring(0, 80)));
            Assert.That(machine.Vdg.BorderColor & Rgb, Is.EqualTo(Black));
        }

        /// <summary>
        /// Bit 7 of $FF22 is the A/G pin and bit 4 is GM0: with E0 the screen is a four-colour one (PMODE 3).
        /// </summary>
        /// <param name="model">
        /// The model, <c>coco1</c> or <c>coco2</c>.
        /// </param>
        [Test]
        public void PortB_GraphicsModeReachesTheChip([Values("coco1", "coco2")] string model)
        {
            Coco12MachineBase machine = model == "coco1" ? new Coco1Machine() : new Coco2Machine();
            Poke(machine, 0xE0);
            CheckFourColours(machine.Vdg, machine.Bus);
        }

        /// <summary>
        /// The same on the CoCo 3, in the screens it takes from the older models.
        /// </summary>
        [Test]
        public void Coco3_PortBGraphicsModeReachesTheChip()
        {
            Coco3Machine machine = new Coco3Machine();
            machine.Bus.WriteMemory(0xFF23, 0x00);
            machine.Bus.WriteMemory(0xFF22, 0xF8);
            machine.Bus.WriteMemory(0xFF23, 0x04);
            machine.Bus.WriteMemory(0xFF22, 0xE0);
            Assert.That(machine.Vdg.BorderColor & Rgb, Is.EqualTo(Green), "green border: a graphics mode with CSS low");
        }

        private static void CheckFourColours(MC6847VDG vdg, RetroCore.Abstractions.ISystemBus bus)
        {
            for (uint a = 0x0400; a < 0x2000; a++) bus.WriteMemory(a, 0x1B);
            vdg.Tick(CyclesInTwoFields);
            uint[] picture = vdg.DisplayMemory;
            Assert.That(picture[0] & Rgb, Is.EqualTo(Green));
            Assert.That(picture[2] & Rgb, Is.EqualTo(Yellow));
            Assert.That(picture[4] & Rgb, Is.EqualTo(Blue));
            Assert.That(picture[6] & Rgb, Is.EqualTo(Red));
        }

        /// <summary>
        /// The option: the MC6847T1 when nothing is said, and only the CoCo 2 has a choice.
        /// </summary>
        [Test]
        public void VdgOption_PicksTheChip()
        {
            Coco2Machine machine = new Coco2Machine();
            Assert.That(machine.Vdg.Part, Is.EqualTo(VdgPart.MC6847T1));
            machine.ConfigureFromArgs(new[] { "--vdg=mc6847" });
            Assert.That(machine.Vdg.Part, Is.EqualTo(VdgPart.MC6847));
            machine.ConfigureFromArgs(new[] { "--vdg=MC6847T1" });
            Assert.That(machine.Vdg.Part, Is.EqualTo(VdgPart.MC6847T1));
            Assert.That(() => machine.ConfigureFromArgs(new[] { "--vdg=mc6845" }), Throws.ArgumentException);
            Assert.That(() => new Coco1Machine().ConfigureFromArgs(new[] { "--vdg=mc6847t1" }), Throws.ArgumentException);

            Assert.That(OptionDefault(typeof(Coco2Machine)), Is.EqualTo("mc6847t1"));
            Assert.That(OptionDefault(typeof(Coco1Machine)), Is.Null);
        }

        private static string? OptionDefault(Type machine)
        {
            System.Collections.Generic.IReadOnlyList<MachineOptionAttribute> options = MachineOptionParser.GetOptionAttributes(machine);
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Name == "vdg") return options[i].Default;
            }
            return null;
        }

        /// <summary>
        /// From the keyboard with Color BASIC: the two POKEs of the machine's page turn the small letters on, they
        /// stay on while BASIC prints, and the capitals stay capitals.
        /// </summary>
        [Test]
        public void Basic_PokeTurnsSmallLettersOn()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Coco2Machine));
            Coco2Machine machine = new Coco2Machine();
            machine.ColdReset();
            RunUntil(machine, "OK");
            Type(machine, "POKE 359,57: POKE 65314,PEEK(65314) OR 16\r");
            Type(machine, "PRINT \"Q\"+CHR$(97)+CHR$(98)+CHR$(122)\r");
            RunUntil(machine, "\nQabz ");
        }

        private static void Type(Coco2Machine machine, string text)
        {
            for (int i = 0; i < text.Length; i++) machine.Keyboard.QueueChar(text[i]);
        }

        private static void RunUntil(Coco2Machine machine, string text)
        {
            string screen = string.Empty;
            for (int i = 0; i < 3000; i++)
            {
                machine.Run(10_000);
                screen = "\n" + string.Join('\n', machine.ReadScreenText());
                if (screen.Contains(text, StringComparison.Ordinal)) return;
            }
            Assert.Fail("Not on the screen: " + text + "\n" + screen);
        }
    }
}
