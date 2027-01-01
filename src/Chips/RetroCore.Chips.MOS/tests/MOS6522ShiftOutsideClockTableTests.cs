//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.VIA.MOS6522;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The shift register of the 6522 with its clock from outside on CB1: mode 3 (in), mode 7 (out)
    /// and mode 0.
    /// </summary>
    /// <remarks>
    /// Mode 3 shifts at the rising edge, mode 7 at the falling edge ([R] Figures 24 and 28). The shift
    /// is done at the latest one and a half clocks after the edge ([D 20, 22]; [M] p.24), so each level
    /// is held for some clocks and the register is looked at after two. The marks are explained at
    /// <see cref="ViaRig"/>.
    /// </remarks>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public sealed class MOS6522ShiftOutsideClockTableTests
    {
        private const int In = 3;
        private const int Out = 7;
        private const int LevelClocks = 3;

        /// <summary>
        /// A chip with CB1 high, in the given mode, after a write of register 10.
        /// </summary>
        private static MOS6522VIA NewChip(int shiftMode, int data)
        {
            MOS6522VIA via = ViaRig.NewChip();
            via.SetCb1(true);
            ViaRig.Run(via, LevelClocks);
            ViaRig.Put(via, ViaRig.Auxiliary, shiftMode << 2);
            ViaRig.Put(via, ViaRig.Shift, data);
            return via;
        }

        private static void Cb1(MOS6522VIA via, bool level)
        {
            via.SetCb1(level);
            ViaRig.Run(via, LevelClocks);
        }

        /// <summary>
        /// One pulse of the outside clock with a data bit for mode 3: the bit stands on CB2 from the
        /// falling to the rising edge, and its opposite while CB1 is high.
        /// </summary>
        private static void Bit(MOS6522VIA via, bool bit)
        {
            via.SetCb2Input(bit);
            Cb1(via, false);
            Cb1(via, true);
            via.SetCb2Input(!bit);
            ViaRig.Run(via, 1);
        }

        private static bool BitOf(int data, int number)
        {
            return ((data >> (7 - (number & 7))) & 1) != 0;
        }

        /// <summary>
        /// Mode 3, every byte: CB2 is taken at each rising edge, the falling edge does nothing, the
        /// flag comes after the 8th rising edge and not before. [R] SR Mode 3, Figure 24; [M] p.10;
        /// [T: PET mode 3].
        /// </summary>
        [Test]
        public void Mode3_EdgeByEdge_EveryByte()
        {
            Comparison all = new Comparison();
            for (int data = 0; data < 256; data++)
            {
                int before = (data * 91) & 0xFF;
                MOS6522VIA via = NewChip(In, before);
                for (int number = 0; number < 8; number++)
                {
                    bool bit = BitOf(data, number);
                    via.SetCb2Input(bit);
                    Cb1(via, false);
                    all.Same("byte {0}, register after falling edge {1}", ViaRig.TakenIn(before, data, number), via.PeekByte(ViaRig.Shift), data, number + 1);
                    all.Same("byte {0}, flag before rising edge {1}", 0, ViaRig.Flag(via, ViaRig.FlagShift), data, number + 1);
                    Cb1(via, true);
                    all.Same("byte {0}, register after rising edge {1}", ViaRig.TakenIn(before, data, number + 1), via.PeekByte(ViaRig.Shift), data, number + 1);
                    via.SetCb2Input(!bit);
                    ViaRig.Run(via, 2);
                    all.Same("byte {0}, CB2 moves while CB1 is high, bit {1}", ViaRig.TakenIn(before, data, number + 1), via.PeekByte(ViaRig.Shift), data, number + 1);
                }

                all.Same("byte {0}, flag after the 8th rising edge", 1, ViaRig.Flag(via, ViaRig.FlagShift), data);
            }

            all.AssertAllSame(256 * 33);
        }

        /// <summary>
        /// Mode 7, every byte: the register turns by one place at each falling edge, the rising edge
        /// does nothing, the flag comes after the 8th falling edge and not before. After it the register
        /// holds the written byte again. [R] SR Mode 7, Figure 28; [M] p.12; [T: PET mode 7].
        /// </summary>
        [Test]
        public void Mode7_EdgeByEdge_EveryByte()
        {
            Comparison all = new Comparison();
            for (int data = 0; data < 256; data++)
            {
                MOS6522VIA via = NewChip(Out, data);
                ViaRig.Run(via, 20);
                all.Same("byte {0}, register before the first edge", data, via.PeekByte(ViaRig.Shift), data);
                for (int number = 1; number <= 8; number++)
                {
                    all.Same("byte {0}, flag before falling edge {1}", 0, ViaRig.Flag(via, ViaRig.FlagShift), data, number);
                    Cb1(via, false);
                    all.Same("byte {0}, register after falling edge {1}", ViaRig.Turned(data, number), via.PeekByte(ViaRig.Shift), data, number);
                    all.Same("byte {0}, flag after falling edge {1}", number == 8 ? 1 : 0, ViaRig.Flag(via, ViaRig.FlagShift), data, number);
                    Cb1(via, true);
                    all.Same("byte {0}, register after rising edge {1}", ViaRig.Turned(data, number), via.PeekByte(ViaRig.Shift), data, number);
                }
            }

            all.AssertAllSame(256 * 33);
        }

        /// <summary>
        /// Without edges on CB1 nothing moves and no flag comes, however long it takes. [R] SR Modes 3
        /// and 7.
        /// </summary>
        [Test]
        public void WithoutEdges_NothingMoves([Values(0, In, Out)] int shiftMode, [Values] bool isStartedByRead)
        {
            MOS6522VIA via = NewChip(shiftMode, 0x6D);
            if (isStartedByRead)
            {
                ViaRig.Get(via, ViaRig.Shift);
            }

            ViaRig.Run(via, 1000);

            Assert.That(via.PeekByte(ViaRig.Shift), Is.EqualTo((byte)0x6D), "register");
            Assert.That(ViaRig.Flag(via, ViaRig.FlagShift), Is.Zero, "flag");
        }

        /// <summary>
        /// Edges after the 8th, with the flag still set: the register goes on shifting. [R] SR Modes 3
        /// and 7, [M] p.10 and p.12, [W] 2.12.4 and 2.13.4.
        /// </summary>
        [Test]
        public void EdgesAfterTheFlag_GoOnShifting([Values(In, Out)] int shiftMode)
        {
            Comparison all = new Comparison();
            const int data = 0x4E;
            MOS6522VIA via = NewChip(shiftMode, shiftMode == In ? 0 : data);
            for (int number = 0; number < 40; number++)
            {
                Bit(via, BitOf(data, number));
                if (number < 7)
                {
                    continue;
                }

                // In mode 3 the register holds the last eight bits, which go round the same byte.
                all.Same("after pulse {0}", ViaRig.Turned(data, number + 1), via.PeekByte(ViaRig.Shift), number + 1);
                all.Same("flag after pulse {0}", 1, ViaRig.Flag(via, ViaRig.FlagShift), number + 1);
            }

            all.AssertAllSame(66);
        }

        /// <summary>
        /// An access after the flag clears it and starts a new count of eight. [R] SR Modes 3 and 7.
        /// </summary>
        [Test]
        public void AccessAfterTheFlag_StartsTheNextEight([Values(In, Out)] int shiftMode, [Values] bool isStartedByRead)
        {
            Comparison all = new Comparison();
            const int data = 0x4E;
            MOS6522VIA via = NewChip(shiftMode, data);
            for (int turn = 0; turn < 4; turn++)
            {
                for (int number = 1; number <= 8; number++)
                {
                    all.Same("byte {0}, flag before pulse {1}", 0, ViaRig.Flag(via, ViaRig.FlagShift), turn, number);
                    Bit(via, BitOf(data, number - 1));
                }

                all.Same("byte {0}, flag after pulse 8", 1, ViaRig.Flag(via, ViaRig.FlagShift), turn);
                all.Same("byte {0}", data, via.PeekByte(ViaRig.Shift), turn);
                if (isStartedByRead)
                {
                    all.Same("byte {0} read", data, ViaRig.Get(via, ViaRig.Shift), turn);
                }
                else
                {
                    ViaRig.Put(via, ViaRig.Shift, data);
                }
            }

            all.AssertAllSame(40);
        }

        /// <summary>
        /// Register 10 used after each number of bits: a read gives the half-shifted byte; a write puts
        /// a new byte there for the shifts that are left; neither starts the count again, so the flag
        /// comes after the 8th edge of the transfer. [D 22], [T: via_sr]. ([R] SR Mode 3 says that the
        /// access resets the counter; the recordings show it does not.)
        /// </summary>
        [Test]
        public void AccessInTheMiddle_DoesNotRestartTheCount([Values(In, Out)] int shiftMode, [Values] bool isWrite)
        {
            const int first = 0xA7;
            const int second = 0x39;
            const int input = 0xD2;
            Comparison all = new Comparison();
            for (int done = 1; done < 8; done++)
            {
                MOS6522VIA via = NewChip(shiftMode, first);
                for (int number = 0; number < done; number++)
                {
                    Bit(via, BitOf(input, number));
                }

                int now = shiftMode == Out ? ViaRig.Turned(first, done) : ViaRig.TakenIn(first, input, done);
                if (isWrite)
                {
                    ViaRig.Put(via, ViaRig.Shift, second);
                    now = second;
                }
                else
                {
                    all.Same("byte read after {0} bits", now, ViaRig.Get(via, ViaRig.Shift), done);
                }

                for (int number = done; number < 8; number++)
                {
                    all.Same("access after {0} bits, flag before bit {1}", 0, ViaRig.Flag(via, ViaRig.FlagShift), done, number + 1);
                    Bit(via, BitOf(input, number));
                }

                int left = 8 - done;
                int end = shiftMode == Out ? ViaRig.Turned(now, left) : ((now << left) | (input & ((1 << left) - 1))) & 0xFF;
                all.Same("access after {0} bits, flag after bit 8", 1, ViaRig.Flag(via, ViaRig.FlagShift), done);
                all.Same("access after {0} bits, byte at the end", end, via.PeekByte(ViaRig.Shift), done);
            }

            all.AssertAllSame(40);
        }

        /// <summary>
        /// Mode 0 of the NMOS chip: the register takes CB2 in at each rising edge of CB1, and the flag
        /// is never set. [R] SR Mode 0; [T: PET, mode 0 check]. [M] p.9 and [W] 2.12.1 say that
        /// shifting is off; the measured NMOS chip shifts.
        /// </summary>
        [Test]
        public void Mode0_TakesBitsInWithoutAFlag()
        {
            Comparison all = new Comparison();
            for (int data = 0; data < 256; data++)
            {
                MOS6522VIA via = NewChip(0, 0);
                for (int number = 0; number < 20; number++)
                {
                    Bit(via, BitOf(data, number));
                    all.Same("byte {0}, flag after bit {1}", 0, ViaRig.Flag(via, ViaRig.FlagShift), data, number + 1);
                    if (number >= 7)
                    {
                        all.Same("byte {0}, register after bit {1}", ViaRig.Turned(data, number + 1), via.PeekByte(ViaRig.Shift), data, number + 1);
                    }
                }
            }

            all.AssertAllSame(256 * 33);
        }

        /// <summary>
        /// Mode 0 with CB1 quiet: register 10 is a place to keep a byte. [R] SR Mode 0.
        /// </summary>
        [Test]
        public void Mode0_KeepsAByte()
        {
            Comparison all = new Comparison();
            MOS6522VIA via = NewChip(0, 0);
            for (int data = 0; data < 256; data++)
            {
                ViaRig.Put(via, ViaRig.Shift, data);
                via.SetCb2Input((data & 1) == 0);
                ViaRig.Run(via, 20);
                all.Same("byte {0}", data, ViaRig.Get(via, ViaRig.Shift), data);
                all.Same("byte {0}, read again", data, ViaRig.Get(via, ViaRig.Shift), data);
                all.Same("byte {0}, flag", 0, ViaRig.Flag(via, ViaRig.FlagShift), data);
            }

            all.AssertAllSame(256 * 3);
        }

        /// <summary>
        /// The edges of the outside clock set the CB1 flag as register 12 bit 4 chooses, also while they
        /// shift. [M] p.15.
        /// </summary>
        [Test]
        public void Cb1Flag_FollowsTheEdgesOfTheOutsideClock([Values(0, In, Out)] int shiftMode, [Values] bool isRising)
        {
            Comparison all = new Comparison();
            MOS6522VIA via = NewChip(shiftMode, 0x55);
            ViaRig.Put(via, ViaRig.Peripheral, isRising ? 0x10 : 0x00);
            ViaRig.Put(via, ViaRig.Flags, 0x7F);
            for (int number = 1; number <= 12; number++)
            {
                Cb1(via, false);
                all.Same("falling edge {0}", isRising ? 0 : 1, ViaRig.Flag(via, ViaRig.FlagCb1), number);
                ViaRig.Put(via, ViaRig.Flags, ViaRig.FlagCb1);
                Cb1(via, true);
                all.Same("rising edge {0}", isRising ? 1 : 0, ViaRig.Flag(via, ViaRig.FlagCb1), number);
                ViaRig.Put(via, ViaRig.Flags, ViaRig.FlagCb1);
            }

            all.AssertAllSame(24);
        }
    }
}
