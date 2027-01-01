//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Chips.MOS.Video.VICII;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The whole VIC-II: the chips with their frames, what the debugger can read, and rules that need more than one part.
    /// </summary>
    [TestFixture]
    public sealed class Vic2ChipTests
    {
        private readonly ushort[] _memory = new ushort[0x4000];

        private const uint ControlY = 0xD011;
        private const uint RasterLow = 0xD012;
        private const uint InterruptFlags = 0xD019;

        /// <summary>
        /// Empties the memory.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            Array.Clear(_memory);
        }

        /// <summary>
        /// Clocks and lines of a frame, and one picture for each ([B] 3.4).
        /// </summary>
        /// <param name="name">
        /// The chip.
        /// </param>
        /// <param name="clocks">
        /// Clocks in a line.
        /// </param>
        /// <param name="lines">
        /// Lines in a frame.
        /// </param>
        /// <param name="height">
        /// Rows of the picture.
        /// </param>
        [TestCase("6569", 63, 312, 272)]
        [TestCase("6567", 65, 263, 235)]
        [TestCase("6567R56A", 64, 262, 235)]
        [TestCase("6572", 65, 312, 272)]
        public void Frame_HasTheClocksOfTheChip(string name, int clocks, int lines, int height)
        {
            Vic2Base chip = NewChip(name);
            Assert.That(chip.Timing.ClocksPerLine, Is.EqualTo(clocks));
            Assert.That(chip.Timing.Lines, Is.EqualTo(lines));
            Assert.That(chip.GetDisplayBuffer()!.Length, Is.EqualTo(392 * height));
            int pictures = 0;
            int pulses = 0;
            chip.OnVsync += on => pictures += on ? 1 : 0;
            chip.OnHsync += on => pulses += on ? 1 : 0;
            int last = 0;
            for (int i = 0; i < 3 * clocks * lines; i++)
            {
                chip.Tick();
                last = Math.Max(last, chip.State.RasterLine);
            }
            Assert.That(pictures, Is.EqualTo(3));
            Assert.That(pulses, Is.EqualTo(3 * lines));
            Assert.That(last, Is.EqualTo(lines - 1));
        }

        /// <summary>
        /// The palette has 16 solid colours; 0 is black and 1 is white.
        /// </summary>
        [Test]
        public void Palette_HasSixteenSolidColours()
        {
            Assert.That(Vic2Palette.Colors.Length, Is.EqualTo(16));
            Assert.That(Vic2Palette.Colors[0], Is.EqualTo(0xFF000000));
            Assert.That(Vic2Palette.Colors[1], Is.EqualTo(0xFFFFFFFF));
            for (int i = 0; i < 16; i++)
            {
                Assert.That(Vic2Palette.Colors[i] & 0xFF000000, Is.EqualTo(0xFF000000), $"colour {i}");
            }
        }

        /// <summary>
        /// The step the debugger shows walks through the table.
        /// </summary>
        [Test]
        public void CurrentStep_WalksThroughTheLine()
        {
            Vic2Base chip = NewChip("6569");
            Assert.That(chip.CurrentStep.Clock, Is.EqualTo(2), "power-on");
            RunTo(chip, 100, 63);
            for (int clock = 1; clock <= 63; clock++)
            {
                chip.Tick();
                Assert.That(chip.CurrentStep.Clock, Is.EqualTo(clock));
                Assert.That(chip.State.RasterLine, Is.EqualTo(101));
            }
        }

        /// <summary>
        /// A chip that is looked at in every clock does the same as one that is not.
        /// </summary>
        [Test]
        public void Debugger_ChangesNothing()
        {
            Random random = new Random(1);
            for (int i = 0; i < _memory.Length; i++)
            {
                _memory[i] = (ushort)random.Next(0x1000);
            }
            Vic2Base seen = NewChip("6569");
            Vic2Base alone = NewChip("6569");
            for (uint register = 0; register < 0x2F; register++)
            {
                byte value = (byte)random.Next(256);
                value = register == 0x11 ? (byte)0x1B : value;
                seen.Write(0xD000 + register, value);
                alone.Write(0xD000 + register, value);
            }
            for (int i = 0; i < 2 * 63 * 312; i++)
            {
                seen.Tick();
                alone.Tick();
                Vic2State state = seen.State;
                Assert.That(state.Step.Clock, Is.EqualTo(alone.CurrentStep.Clock));
                for (uint register = 0; register < 0x40; register++)
                {
                    if (seen.PeekByte(register) != alone.PeekByte(register) || seen.BaActive != alone.BaActive)
                    {
                        Assert.Fail("register " + register + " differs at " + state.Step);
                    }
                }
                seen.FirstHalfByte();
            }
            Assert.That(seen.GetDisplayBuffer(), Is.EqualTo(alone.GetDisplayBuffer()));
            Assert.That(seen.PeekByte(0xD01F), Is.Not.Zero, "there were collisions to lose");
        }

        /// <summary>
        /// A bad line in the debugger: BA low from clock 12, AEC from 15, both up to 54; VC counts in clocks 16 to 55.
        /// </summary>
        [Test]
        public void State_ShowsABadLine()
        {
            Vic2Base chip = NewChip("6569");
            chip.Write(ControlY, 0x1B);
            RunTo(chip, 50, 63);
            for (int clock = 1; clock <= 63; clock++)
            {
                chip.Tick();
                Vic2State state = chip.State;
                Assert.That(state.BadLine, Is.True);
                Assert.That(state.BaLow, Is.EqualTo(clock is >= 12 and <= 54), "BA, clock " + clock);
                Assert.That(state.AecLow, Is.EqualTo(clock is >= 15 and <= 54), "AEC, clock " + clock);
                Assert.That(state.Vc, Is.EqualTo(Math.Clamp(clock - 15, 0, 40)), "VC, clock " + clock);
            }
        }

        /// <summary>
        /// Character pointer reads that have begun go on to clock 54, also when the condition goes away ([B] 3.7.2 rule 3).
        /// </summary>
        /// <param name="written">
        /// The clock in which the condition goes away.
        /// </param>
        /// <param name="lastWithBa">
        /// The last clock with BA low.
        /// </param>
        [TestCase(13, 13)]
        [TestCase(14, 14)]
        [TestCase(15, 54)]
        [TestCase(30, 54)]
        public void CharacterPointers_OnceBegun_AreReadToTheEnd(int written, int lastWithBa)
        {
            Vic2Base chip = NewChip("6569");
            chip.Write(ControlY, 0x1B);
            RunTo(chip, 51, written);
            chip.Write(ControlY, 0x1C);
            for (int clock = written + 1; clock <= 63; clock++)
            {
                chip.Tick();
                Assert.That(chip.BaActive, Is.EqualTo(clock <= lastWithBa), "clock " + clock);
            }
        }

        /// <summary>
        /// The wire on BA is told the level when it is connected, and then in each clock in which BA changes: it always
        /// shows what <see cref="Vic2Base.BaActive"/> shows, also after a reset.
        /// </summary>
        [Test]
        public void BaOutput_FollowsBa_InTheClockItChanges()
        {
            Vic2Base chip = NewChip("6569");
            int calls = 0;
            bool low = true;
            chip.SetBaOutput(level => { calls++; low = level; });
            Assert.That(calls, Is.EqualTo(1), "told at once");
            Assert.That(low, Is.False);

            chip.Write(ControlY, 0x1B);
            int changes = 0;
            bool before = chip.BaActive;
            for (int clock = 0; clock < 63 * 60; clock++)
            {
                chip.Tick();
                if (chip.BaActive != before)
                {
                    changes++;
                }
                before = chip.BaActive;
                Assert.That(low, Is.EqualTo(chip.BaActive), "clock " + clock);
            }
            Assert.That(changes, Is.GreaterThan(2), "BA went low for bad lines");
            Assert.That(calls, Is.EqualTo(1 + changes), "one call for each change, none between");

            RunUntilBaIsLow(chip);
            chip.Reset();
            Assert.That(low, Is.False, "a reset lets BA go");
        }

        /// <summary>
        /// The number of the present line written into $D012 interrupts in the next clock, but not a second time in the same line
        /// ([B] 3.12).
        /// </summary>
        /// <param name="clock">
        /// The clock of the write.
        /// </param>
        [Test]
        public void RasterInterrupt_WrittenInTheLine_ComesOnce([Values(1, 30, 50)] int clock)
        {
            Vic2Base chip = NewChipThatInterruptsInLine(200);
            RunTo(chip, 100, clock);
            chip.Write(RasterLow, 100);
            Assert.That(chip.FlagIrq, Is.False);
            chip.Tick();
            Assert.That(chip.FlagIrq, Is.True);
            chip.Write(InterruptFlags, 1);
            chip.Write(RasterLow, 99);
            chip.Tick();
            chip.Write(RasterLow, 100);
            chip.Tick();
            Assert.That(chip.FlagIrq, Is.False);
        }

        /// <summary>
        /// Written in the last clock of the line, the number is compared with the next line only ([T] rasterirq).
        /// </summary>
        /// <param name="written">
        /// The number written in the last clock of line 100.
        /// </param>
        /// <param name="interrupts">
        /// True if the interrupt comes with the next line.
        /// </param>
        [TestCase(100, false)]
        [TestCase(101, true)]
        public void RasterInterrupt_WrittenInTheLastClock_IsForTheNextLine(int written, bool interrupts)
        {
            Vic2Base chip = NewChipThatInterruptsInLine(200);
            RunTo(chip, 100, 63);
            chip.Write(RasterLow, (byte)written);
            chip.Tick();
            Assert.That(chip.FlagIrq, Is.EqualTo(interrupts));
        }

        /// <summary>
        /// An interrupt line that moves on with the line, in the last clock, stays equal to it and does not interrupt again
        /// ([T] rasterirq).
        /// </summary>
        [Test]
        public void RasterInterrupt_LineMovedAlong_IsHeldOff()
        {
            Vic2Base chip = NewChipThatInterruptsInLine(100);
            RunTo(chip, 100, 10);
            Assert.That(chip.FlagIrq, Is.True);
            chip.Write(InterruptFlags, 1);
            for (int line = 100; line < 110; line++)
            {
                RunTo(chip, line, 63);
                Assert.That(chip.FlagIrq, Is.False, "line " + line);
                chip.Write(RasterLow, (byte)(line + 1));
            }
            chip.Tick();
            Assert.That(chip.FlagIrq, Is.False);
        }

        /// <summary>
        /// A light pen edge in the last clock of a line belongs to the start of the next one, X and Y alike.
        /// </summary>
        [Test]
        public void LightPen_InTheLastClock_KeepsTheNextLine()
        {
            Vic2Base chip = NewChip("6569");
            RunTo(chip, 100, 63);
            chip.SetLightPen(true);
            Assert.That(chip.PeekByte(0xD014), Is.EqualTo(101));
            Assert.That(chip.PeekByte(0xD013), Is.EqualTo(0x194 >> 1 & 0xFF));
        }

        /// <summary>
        /// A sprite switched off between the DMA check and the display check has its DMA and is not shown ([T] spriteenable).
        /// </summary>
        /// <param name="clock">
        /// The clock in which $D015 is cleared.
        /// </param>
        /// <param name="shown">
        /// True if the display goes on.
        /// </param>
        [TestCase(56, false)]
        [TestCase(57, false)]
        [TestCase(58, true)]
        public void Sprite_SwitchedOffBeforeTheDisplayCheck_IsReadOnly(int clock, bool shown)
        {
            Vic2Base chip = NewChip("6569");
            chip.Write(0xD001, 100);
            chip.Write(0xD015, 1);
            RunTo(chip, 100, clock);
            chip.Write(0xD015, 0);
            RunTo(chip, 100, 63);
            Assert.That(chip.State.SpriteDma, Is.EqualTo(1));
            Assert.That(chip.State.SpriteDisplay, Is.EqualTo(shown ? 1 : 0));
        }

        /// <summary>
        /// A sprite with its pointer data in memory is shown one line below its Y, on every chip.
        /// </summary>
        /// <param name="name">
        /// The chip.
        /// </param>
        [Test]
        public void Sprite_IsShownOnEveryChip([Values("6569", "6567", "6567R56A", "6572")] string name)
        {
            const int Line = 100;
            const int X = 100;
            Vic2Base chip = NewChip(name);
            Array.Fill(_memory, (ushort)0xFF, 0x800, 63);
            _memory[0x7F8] = 0x20;
            chip.Write(0xD018, 0x10);
            chip.Write(ControlY, 0x1B);
            chip.Write(0xD016, 0x08);
            chip.Write(0xD000, X);
            chip.Write(0xD001, Line);
            chip.Write(0xD015, 1);
            chip.Write(0xD027, 7);
            for (int i = 0; i < 2 * chip.Timing.ClocksPerFrame; i++)
            {
                chip.Tick();
            }
            uint[] picture = chip.GetDisplayBuffer()!;
            for (int line = Line - 2; line < Line + 25; line++)
            {
                int row = (line - chip.Timing.FirstVisibleLine) * chip.Timing.VisibleWidth;
                bool shown = line > Line && line <= Line + 21;
                Assert.That(picture[row + 8 + X - 1], Is.EqualTo(Vic2Palette.Colors[0]), "line " + line);
                Assert.That(picture[row + 8 + X] == Vic2Palette.Colors[7], Is.EqualTo(shown), "line " + line);
                Assert.That(picture[row + 8 + X + 23] == Vic2Palette.Colors[7], Is.EqualTo(shown), "line " + line);
                Assert.That(picture[row + 8 + X + 24], Is.EqualTo(Vic2Palette.Colors[0]), "line " + line);
            }
        }

        /// <summary>
        /// A look from outside is no read of the chip, and the chip reads by itself with the two read functions only.
        /// </summary>
        [Test]
        public void Look_IsNoReadOfTheChip()
        {
            int reads = 0;
            int looks = 0;
            MOS6569 chip = new MOS6569();
            chip.SetMemoryFetcher(
                address =>
                {
                    reads++;
                    return _memory[address];
                },
                address =>
                {
                    reads++;
                    return _memory[address];
                },
                address =>
                {
                    looks++;
                    return _memory[address];
                },
                address =>
                {
                    looks++;
                    return _memory[address];
                });
            chip.Write(ControlY, 0x1B);
            chip.Write(0xD015, 0xFF);
            for (int i = 0; i < 63 * 312; i++)
            {
                chip.Tick();
            }
            Assert.That(reads, Is.GreaterThan(9000));
            Assert.That(looks, Is.Zero);

            int before = reads;
            int byLooking = 0;
            for (int i = 0; i < 63 * 9; i++)
            {
                chip.Tick();
                int afterTick = reads;
                chip.FirstHalfByte();
                _ = chip.State;
                _ = chip.CurrentStep;
                for (uint register = 0; register < 0x40; register++)
                {
                    chip.PeekByte(register);
                }
                byLooking += reads - afterTick;
            }
            Assert.That(reads, Is.GreaterThan(before));
            Assert.That(byLooking, Is.Zero);
            Assert.That(looks, Is.Not.Zero);

            looks = 0;
            before = reads;
            Assert.That(chip.ReadTextScreen(), Has.Length.EqualTo(25));
            Assert.That(looks, Is.EqualTo(1000));
            Assert.That(reads, Is.EqualTo(before));
        }

        /// <summary>
        /// Without a look function the chip looks with the read function of the same half.
        /// </summary>
        [Test]
        public void Look_WithoutItsOwnFunction_UsesTheReadFunction()
        {
            MOS6569 chip = new MOS6569();
            chip.Write(ControlY, 0x1B);
            chip.SetMemoryFetcher(_ => 1, _ => 2);
            Assert.That(chip.ReadTextScreen()[0][0], Is.EqualTo('B'));
            chip.SetMemoryFetcher(_ => 1);
            Assert.That(chip.ReadTextScreen()[0][0], Is.EqualTo('A'));
            chip.SetMemoryFetcher(_ => 1, _ => 2, _ => 3);
            Assert.That(chip.ReadTextScreen()[0][0], Is.EqualTo('B'));
        }

        /// <summary>
        /// The chip takes no memory while it runs.
        /// </summary>
        [Test]
        public void Tick_AllocatesNothing()
        {
            Vic2Base chip = NewChip("6569");
            chip.Write(ControlY, 0x1B);
            chip.Write(0xD015, 0xFF);
            for (int i = 0; i < 63 * 312; i++)
            {
                chip.Tick();
            }
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 63 * 312; i++)
            {
                chip.Tick();
                chip.Write(0xD020, (byte)i);
            }
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
        }

        // Runs until a clock of a line is done.
        private static void RunTo(Vic2Base chip, int line, int clock)
        {
            do
            {
                chip.Tick();
            }
            while (chip.State.RasterLine != line || chip.CurrentStep.Clock != clock);
        }

        private static void RunUntilBaIsLow(Vic2Base chip)
        {
            for (int clock = 0; clock < 63 * 312 && !chip.BaActive; clock++)
            {
                chip.Tick();
            }
            Assert.That(chip.BaActive, Is.True);
        }

        private Vic2Base NewChip(string name)
        {
            Vic2Base chip = name switch
            {
                "6567" => new MOS6567(),
                "6567R56A" => new MOS6567R56A(),
                "6572" => new MOS6572(),
                _ => new MOS6569(),
            };
            chip.SetMemoryFetcher(address => _memory[address]);
            return chip;
        }

        private Vic2Base NewChipThatInterruptsInLine(int line)
        {
            Vic2Base chip = NewChip("6569");
            chip.Write(ControlY, 0x1B);
            chip.Write(RasterLow, (byte)line);
            chip.Write(0xD01A, 1);
            chip.Tick();
            chip.Write(InterruptFlags, 1);
            return chip;
        }
    }
}
