//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.Sinclair;
using RetroCore.CPU.Z80;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// Z80 programs that change border, attributes and screen while the beam draws, run on the whole machine.
    /// </summary>
    /// <remarks>
    /// Every program waits for the interrupt with HALT, waits until the beam is where it wants to be, and makes its changes
    /// while the beam goes back to the left. They lie at $8000, which is never contended, and use interrupt mode 2, so no
    /// ROM is needed.
    /// </remarks>
    [TestFixture]
    public class ZXSpectrumBeamTests
    {
        private const ushort Program = 0x8000;
        private const ushort Handler = 0xBDBD;
        private const ushort VectorTable = 0xBE00;
        private const int Border = UlaConstants.DefaultBorder;

        private ushort _at;

        /// <summary>
        /// An OUT in every line gives the border a stripe for every line, from the top of the picture to its bottom.
        /// </summary>
        /// <param name="model">
        /// Machine model.
        /// </param>
        [TestCase("48k")]
        [TestCase("128k")]
        [TestCase("+2")]
        public void AnOutInEveryLine_StripesTheBorder(string model)
        {
            ZXSpectrumMachine machine = Start(model, out UlaTiming timing);
            const int Lines = UlaConstants.ScreenHeight + (2 * Border);
            WaitForLine(machine, timing, -Border);
            Put(machine, 0xAF);                              // XOR A
            for (int i = 0; i < Lines; i++)
            {
                Put(machine, 0xD3, 0xFE, 0x3C, 0xE6, 0x07);  // OUT (254),A / INC A / AND 7: 22 T-states
                FillLine(machine, timing, 22);
            }
            Repeat(machine);
            RunFrames(machine, 3);

            for (int i = 0; i < Lines; i++)
            {
                int y = i - Border;
                uint expected = UlaPalette.Argb(i % 8, false);
                Assert.That(Pixel(machine, -Border, y), Is.EqualTo(expected), $"left, line {y}");
                Assert.That(Pixel(machine, UlaConstants.ScreenWidth + Border - 1, y), Is.EqualTo(expected), $"right, line {y}");
            }
        }

        /// <summary>
        /// Multicolour: a program that changes an attribute byte in every line gives the 8 lines of its cell 8 colours.
        /// </summary>
        /// <param name="model">
        /// Machine model.
        /// </param>
        [TestCase("48k")]
        [TestCase("128k")]
        [TestCase("+2")]
        public void AnAttributeWrittenInEveryLine_GivesEachLineItsColour(string model)
        {
            ZXSpectrumMachine machine = Start(model, out UlaTiming timing);
            WaitForLine(machine, timing, 0);
            Put(machine, 0xAF);                                    // XOR A
            for (int y = 0; y < 8; y++)
            {
                Put(machine, 0x32, 0x00, 0x58, 0xC6, 0x08, 0xE6, 0x3F);  // LD ($5800),A / ADD A,8 / AND $3F: 27 T-states
                FillLine(machine, timing, 27);
            }
            Repeat(machine);
            RunFrames(machine, 3);

            for (int y = 0; y < 8; y++)
            {
                Assert.That(Pixel(machine, 0, y), Is.EqualTo(UlaPalette.Argb(y, false)), $"line {y}");
            }
        }

        /// <summary>
        /// A 128K that shows bank 5 above line 96 and bank 7 from there on, switched by port $7FFD in every frame.
        /// </summary>
        /// <param name="model">
        /// Machine model.
        /// </param>
        [TestCase("128k")]
        [TestCase("+2")]
        public void TheScreenSwitchInTheMiddle_ShowsBothBanks(string model)
        {
            ZXSpectrumMachine machine = Start(model, out UlaTiming timing);
            machine.Bus.WriteIO(0x7FFD, 7);
            for (uint i = 0; i < UlaConstants.AttributeBytes; i++)
            {
                machine.Bus.WriteMemory(0x5800 + i, 2 << 3);
                machine.Bus.WriteMemory(0xD800 + i, 4 << 3);
            }

            Put(machine, 0x01, 0xFD, 0x7F);                  // LD BC,$7FFD
            Put(machine, 0x3E, 0x07, 0xED, 0x79);            // LD A,7 / OUT (C),A: bank 5 is shown
            WaitForLine(machine, timing, 96);
            Put(machine, 0x01, 0xFD, 0x7F);
            Put(machine, 0x3E, 0x0F, 0xED, 0x79);            // LD A,15 / OUT (C),A: bank 7 is shown
            Repeat(machine);
            RunFrames(machine, 3);

            for (int y = 0; y < UlaConstants.ScreenHeight; y++)
            {
                uint expected = UlaPalette.Argb(y < 96 ? 2 : 4, false);
                Assert.That(Pixel(machine, 0, y), Is.EqualTo(expected), $"left, line {y}");
                Assert.That(Pixel(machine, UlaConstants.ScreenWidth - 1, y), Is.EqualTo(expected), $"right, line {y}");
            }
        }

        /// <summary>
        /// Makes a machine whose program starts after every interrupt.
        /// </summary>
        private ZXSpectrumMachine Start(string model, out UlaTiming timing)
        {
            ZXSpectrumMachine machine = new ZXSpectrumMachine(model);
            machine.Reset();
            timing = UlaTiming.For(model == "48k" ? UlaVariant.Ula48K : UlaVariant.Ula128K);

            // Nothing drives the bus when the Z80 asks for the vector, so every entry of the table is the same.
            for (uint i = 0; i < 257; i++) machine.Bus.WriteMemory(VectorTable + i, Handler & 0xFF);
            _at = Handler;
            Put(machine, 0xFB, 0xC9);                        // EI / RET
            _at = Program;
            Put(machine, 0xFB, 0x76);                        // EI / HALT

            Z80Registers registers = machine.Z80.Registers;
            registers.PC = Program;
            registers.SP = 0xBD00;
            registers.I = VectorTable >> 8;
            registers.InterruptMode = InterruptMode.Mode2;
            return machine;
        }

        private void Put(ZXSpectrumMachine machine, params byte[] code)
        {
            for (int i = 0; i < code.Length; i++) machine.Bus.WriteMemory(_at++, code[i]);
        }

        /// <summary>
        /// Waits until the beam is on its way back before a picture line.
        /// </summary>
        /// <remarks>
        /// Interrupt, handler and the program up to the loop take about 50 T-states (19 for the interrupt, 14 for the
        /// handler, 10 to 40 before the loop); one round of the loop takes 26. The part of a line that is not shown is 76
        /// T-states long or longer, so an error of one round does no harm.
        /// </remarks>
        private void WaitForLine(ZXSpectrumMachine machine, UlaTiming timing, int y)
        {
            const int SoFar = 50;
            const int Round = 26;
            const int BeforeFetch = 40;
            int rounds = (timing.FirstFetch + (y * timing.TStatesPerLine) - BeforeFetch - SoFar) / Round;
            Put(machine, 0x01, (byte)rounds, (byte)(rounds >> 8));   // LD BC,rounds
            Put(machine, 0x0B, 0x78, 0xB1, 0x20, 0xFB);              // DEC BC / LD A,B / OR C / JR NZ,-5
        }

        /// <summary>
        /// Waits for the rest of a line: LD B,14 and DJNZ take 184 T-states, INC DE takes 6, NOP takes 4, LD C,0 takes 7.
        /// </summary>
        private void FillLine(ZXSpectrumMachine machine, UlaTiming timing, int used)
        {
            Put(machine, 0x06, 0x0E, 0x10, 0xFE);
            int left = timing.TStatesPerLine - used - 184;
            while (left > 0)
            {
                int step = left % 4 == 0 ? 4 : left % 4 == 2 ? 6 : 7;
                if (step == 4) Put(machine, 0x00);
                else if (step == 6) Put(machine, 0x13);
                else Put(machine, 0x0E, 0x00);
                left -= step;
            }
            Assert.That(left, Is.Zero, "the line comes out even");
        }

        private void Repeat(ZXSpectrumMachine machine) => Put(machine, 0xC3, Program & 0xFF, Program >> 8);

        private static void RunFrames(ZXSpectrumMachine machine, int frames)
        {
            int left = frames;
            machine.Ula.OnInterruptRaised += () => left--;
            while (left > 0) machine.Run(1);
        }

        private static uint Pixel(ZXSpectrumMachine machine, int x, int y)
        {
            int width = machine.Ula.Capabilities.Width;
            return machine.Ula.GetDisplayBuffer()![((Border + y) * width) + Border + x];
        }
    }
}
