//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.MOS.Video.VICII;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// The 8502 and the VIC-IIe clock by clock: what the video chip shows while the processor runs at 2 MHz,
    /// which accesses wait there, the test bit, and the shared interrupt line.
    /// </summary>
    /// <remarks>
    /// The programs are made here and need no ROM. The rules come from programs of the public C128 test
    /// collection: 2mhztest, which has photos of a real C128D, and timing-change0, whose lines of 121 clocks
    /// stand still on a real one.
    /// </remarks>
    [TestFixture]
    public class C128TwoMegahertzTests
    {
        private const ushort ProgramBase = 0x1000;
        private const int ClocksPerLine = 63;
        private const byte Nop = 0xEA;

        // A machine at the start of a program, not held to real time. The KERNAL holds only the vectors.
        private static C128Machine MachineWith(List<byte> program, ushort irqHandler = 0)
        {
            byte[] kernal = new byte[0x4000];
            kernal[0x3FFE] = (byte)irqHandler;
            kernal[0x3FFF] = (byte)(irqHandler >> 8);
            C128Machine c128 = new C128Machine(null, null, kernal);
            c128.Cpu.TurboMode = true;
            for (int i = 0; i < program.Count; i++)
            {
                c128.Poke((uint)(ProgramBase + i), program[i]);
            }
            c128.Run(1);   // takes the reset
            c128.Cpu.Registers.State.PC = ProgramBase;
            return c128;
        }

        private static void Add(List<byte> program, int times, params byte[] code)
        {
            for (int i = 0; i < times; i++)
            {
                for (int b = 0; b < code.Length; b++)
                {
                    program.Add(code[b]);
                }
            }
        }

        private static void AddJumpTo(List<byte> program, int offset)
        {
            int target = ProgramBase + offset;
            Add(program, 1, 0x4C, (byte)target, (byte)(target >> 8));
        }

        /// <summary>
        /// A loop of 121 clocks takes exactly one raster line: the five refresh cycles give the processor one
        /// access in place of two. An INC of a chip register counts 8 of them, an INC of RAM 6.
        /// </summary>
        /// <param name="page">High byte of the address the INC works on.</param>
        /// <param name="nops">The NOPs that fill the loop.</param>
        [TestCase((byte)0x0C, 56)]
        [TestCase((byte)0xD0, 55)]
        public void LoopOf121Clocks_TakesOneRasterLine(byte page, int nops)
        {
            const int Rounds = 200;
            List<byte> program = new List<byte>();
            Add(program, 1, 0xA9, 0x01, 0x8D, 0x30, 0xD0);   // LDA #1, STA $D030
            int loop = program.Count;
            Add(program, 1, 0xEE, 0x20, page);
            Add(program, nops, Nop);
            AddJumpTo(program, loop);
            using C128Machine c128 = MachineWith(program);
            c128.Run(2 + (10 * (nops + 2)));

            long start = c128.DeviceScheduler!.CurrentTick;
            c128.Run(Rounds * (nops + 2));

            Assert.That(c128.DeviceScheduler.CurrentTick - start, Is.EqualTo(Rounds * ClocksPerLine));
        }

        /// <summary>
        /// At 2 MHz the picture is made of what the processor has on the bus: the operand of each LDA
        /// as dots, in the colour of the low four bits of its opcode.
        /// </summary>
        [Test]
        public void Picture_ShowsTheProcessorsBytes()
        {
            const int Brown = 9;             // the opcode is $A9
            const int FirstLine = 15;        // of the picture buffer
            const int WindowLeft = 32;
            List<byte> program = new List<byte>();
            Add(program, 1, 0xA9, 0x1B, 0x8D, 0x11, 0xD0);   // screen on
            Add(program, 1, 0xA9, 0x06, 0x8D, 0x21, 0xD0);   // blue background
            Add(program, 1, 0xA9, 0x08, 0x8D, 0x16, 0xD0);
            int wait = program.Count;
            Add(program, 1, 0xAD, 0x12, 0xD0, 0xC9, 0x3C, 0xD0, 0xF9);   // LDA $D012, CMP #60, BNE
            Add(program, 14, Nop);                           // past the refresh cycles of this line
            Add(program, 1, 0xA9, 0x01, 0x8D, 0x30, 0xD0);   // LDA #1, STA $D030
            Add(program, 1, 0x24, 0xEA);                     // three clocks: the operands come in the first halves
            int loop = program.Count;
            Add(program, 59, 0xA9, 0xF0);
            AddJumpTo(program, loop);
            Assert.That(wait, Is.EqualTo(15), "the branch goes back 7 bytes, to here");
            using C128Machine c128 = MachineWith(program);

            long end = c128.DeviceScheduler!.CurrentTick + (3 * 312 * ClocksPerLine);
            const int MostInstructions = 3 * 312 * ClocksPerLine;   // each takes a clock or more, two at 2 MHz
            for (int i = 0; i < MostInstructions && c128.DeviceScheduler.CurrentTick < end; i++)
            {
                c128.Run(1);
            }
            Assert.That(c128.DeviceScheduler.CurrentTick, Is.GreaterThanOrEqualTo(end), "three frames");
            Assert.That(c128.Fast, Is.True);
            uint[] picture = c128.Framebuffer!;
            int width = Vic2Timing.Pal().VisibleWidth;
            uint brown = Vic2Palette.Colors[Brown];
            for (int line = 100; line < 200; line++)
            {
                for (int cell = 8; cell < 20; cell++)
                {
                    int dot = ((line - FirstLine) * width) + WindowLeft + (cell * 8);
                    string where = "line " + line + ", cell " + cell;
                    for (int i = 0; i < 4; i++)
                    {
                        Assert.That(picture[dot + i], Is.EqualTo(brown), where + ", dot " + i);
                        Assert.That(picture[dot + 4 + i], Is.Not.EqualTo(brown), where + ", dot " + (i + 4));
                    }
                }
            }
        }

        /// <summary>
        /// The test bit ($D030 bit 1) on for the four clocks between two stores moves the raster four
        /// lines on.
        /// </summary>
        [Test]
        public void TestBit_CutsOneLineForEachClock()
        {
            List<byte> program = new List<byte>();
            Add(program, 1, 0xA2, 0x02, 0xA0, 0x00);         // LDX #2, LDY #0
            Add(program, 1, 0x8E, 0x30, 0xD0, 0x8C, 0x30, 0xD0);
            Add(program, 1, Nop);
            using C128Machine c128 = MachineWith(program);
            c128.Poke(0xD011, 0);
            c128.Run(2);
            int before = Raster(c128);

            c128.Run(2);

            Assert.That(Raster(c128) - before, Is.EqualTo(4));
        }

        private static int Raster(C128Machine c128)
        {
            return c128.Peek(0xD012) | ((c128.Peek(0xD011) & 0x80) << 1);
        }

        /// <summary>
        /// CIA 1 and the VIC pull one interrupt line. When the handler answers the VIC only, the line stays low and the
        /// processor comes back for the CIA.
        /// </summary>
        [Test]
        public void InterruptLine_StaysLow_UntilBothChipsAreAnswered()
        {
            const ushort Handler = 0x1200;
            const uint Count = 0x1300;
            List<byte> program = new List<byte>();
            Add(program, 1, 0x58);        // CLI
            int loop = program.Count;
            Add(program, 1, Nop);
            AddJumpTo(program, loop);
            using C128Machine c128 = MachineWith(program, Handler);
            byte[] handler = { 0xEE, 0x00, 0x13, 0xA9, 0x0F, 0x8D, 0x19, 0xD0, 0x40 };   // INC $1300, LDA #15, STA $D019, RTI
            for (int i = 0; i < handler.Length; i++)
            {
                c128.Poke((uint)(Handler + i), handler[i]);
            }
            c128.Poke(Count, 0);
            c128.Poke(0xD011, 0);
            c128.Poke(0xD012, 10);
            c128.Poke(0xD01A, 1);         // raster interrupt
            c128.Poke(0xDC0D, 0x7F);
            c128.Poke(0xDC0D, 0x81);      // timer A interrupt
            c128.Poke(0xDC04, 10);
            c128.Poke(0xDC05, 0);
            c128.Poke(0xDC0E, 0x19);      // load, one shot, start
            for (int i = 0; i < 312 * ClocksPerLine; i++)
            {
                c128.DeviceScheduler!.ProcessTick();
            }
            Assert.That(c128.Peek(0xD019) & 1, Is.EqualTo(1), "precondition: the VIC asks");

            c128.Run(100);

            Assert.That(c128.Peek(Count), Is.GreaterThan(5), "calls of the handler, which never answers the CIA");
        }

        /// <summary>
        /// The Z80 has the same line. While CIA 1 holds it low the Z80 comes back after each handler; once the
        /// handler has read the CIA's interrupt register the line is up and the Z80 stays in its program.
        /// </summary>
        /// <param name="handlerAnswers">True when the handler reads the CIA's interrupt register.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void InterruptLine_Z80_ComesBackUntilTheCiaIsAnswered(bool handlerAnswers)
        {
            const ushort Main = 0x3000;   // not $1000: the Z80 has the colour RAM there while I/O is on
            const ushort Handler = 0x2100;
            const uint VectorTable = 0x2000;
            const uint Count = 0x2200;
            using C128Machine c128 = MachineWith(new List<byte> { Nop });
            // LD A,$20 / LD I,A / IM 2 / LD BC,$DC0D / EI / JR to itself
            byte[] main = { 0x3E, 0x20, 0xED, 0x47, 0xED, 0x5E, 0x01, 0x0D, 0xDC, 0xFB, 0x18, 0xFE };
            // LD HL,Count / INC (HL) / IN A,(C), or two NOPs / EI / RETI
            byte[] handler = { 0x21, 0x00, 0x22, 0x34, 0xED, 0x78, 0xFB, 0xED, 0x4D };
            if (!handlerAnswers)
            {
                handler[4] = 0x00;
                handler[5] = 0x00;
            }

            c128.Poke(0xFF00, 0x3E);      // RAM and the I/O chips
            for (int i = 0; i < main.Length; i++)
            {
                c128.Poke((uint)(Main + i), main[i]);
            }
            for (int i = 0; i < handler.Length; i++)
            {
                c128.Poke((uint)(Handler + i), handler[i]);
            }
            c128.Poke(VectorTable, Handler & 0xFF);
            c128.Poke(VectorTable + 1, Handler >> 8);
            c128.Poke(Count, 0);
            c128.Poke(0xDC0D, 0x7F);
            c128.Poke(0xDC0D, 0x81);      // timer A interrupt
            c128.Poke(0xDC04, 10);
            c128.Poke(0xDC05, 0);
            c128.Poke(0xDC0E, 0x19);      // load, one shot, start
            c128.Poke(0xD505, 0x00);      // the Z80 runs
            Assert.That(c128.IsZ80Active, Is.True, "precondition: the Z80 runs");
            c128.Z80.Registers.State.PC = Main;
            c128.Z80.Registers.State.SP = 0x2F00;

            c128.Run(300);

            Assert.That(c128.Peek(Count), handlerAnswers ? Is.EqualTo(1) : Is.GreaterThan(5), "calls of the handler");
        }
    }
}
