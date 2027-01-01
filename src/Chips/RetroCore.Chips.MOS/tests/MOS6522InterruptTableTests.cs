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
    /// The flag register, the enable register and the interrupt output of the 6522, with every
    /// combination of flags and enables, and flags cleared in each clock.
    /// </summary>
    /// <remarks>
    /// Sources: [R] Interrupt Operation, Interrupt Request, Figures 29 and 30; [M] p.3, p.13; [S] p.1
    /// notes 1 and 2; [W] 2.14, Tables 2-11 and 2-12; [D 2d, 11, 12]. Bit 7 of the enable register
    /// reads 1 ([R], [S], [W]; [M] p.13 alone says 0). Flags are set with
    /// <see cref="MOS6522VIA.TriggerIrq"/> where only the registers are tested. The marks are explained
    /// at <see cref="ViaRig"/>.
    /// </remarks>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public sealed class MOS6522InterruptTableTests
    {
        private const int Flags7 = 0x7F;

        /// <summary>
        /// All 128 sets of flags with all 128 sets of enables: bit 7 of register 13 is 1 exactly when a
        /// flag is set and enabled, the output is active exactly then, and the other bits show the
        /// flags whether enabled or not. The enables come after the flags, so enabling a waiting flag
        /// makes the output active. [R] Figure 29, Interrupt Operation; [D 12].
        /// </summary>
        [Test]
        public void EveryFlagSet_WithEveryEnableSet()
        {
            Comparison all = new Comparison();
            for (int flags = 0; flags < 128; flags++)
            {
                MOS6522VIA via = ViaRig.NewChip();
                bool level = false;
                int notices = 0;
                via.OnInterruptChanged += isActive =>
                {
                    level = isActive;
                    notices++;
                };
                via.TriggerIrq((IrqFlags)flags);
                via.Tick();
                bool before = false;
                int changes = 0;
                for (int enables = 0; enables < 128; enables++)
                {
                    // First the ones, then the zeros: neither step may show anything it should not.
                    ViaRig.Put(via, ViaRig.Enables, 0x80 | enables);
                    int between = via.PeekByte(ViaRig.Enables) & Flags7;
                    ViaRig.Put(via, ViaRig.Enables, ~enables & Flags7);
                    bool isBetween = (flags & between) != 0;
                    bool isActive = (flags & enables) != 0;
                    changes += isBetween != before ? 1 : 0;
                    changes += isActive != isBetween ? 1 : 0;
                    before = isActive;
                    int expected = flags | (isActive ? 0x80 : 0);
                    all.Same("flags {0}, enables {1}, register 13", expected, ViaRig.Get(via, ViaRig.Flags), flags, enables);
                    all.Same("flags {0}, enables {1}, register 14", 0x80 | enables, ViaRig.Get(via, ViaRig.Enables), flags, enables);
                    all.Same("flags {0}, enables {1}, output by its notice", isActive ? 1 : 0, level ? 1 : 0, flags, enables);
                    all.Same("flags {0}, enables {1}, output asked", isActive ? 1 : 0, via.InterruptAck(0) ? 1 : 0, flags, enables);
                }

                all.Same("flags {0}, one notice for each change", changes, notices, flags);
            }

            all.AssertAllSame(128 * 513);
        }

        /// <summary>
        /// Register 13 written with every byte while every set of flags stands: each 1 in bits 6-0
        /// clears its flag, a 0 leaves it, bit 7 does nothing by itself. [R] Figure 29.
        /// </summary>
        [Test]
        public void FlagRegister_EveryByteWritten()
        {
            Comparison all = new Comparison();
            MOS6522VIA via = ViaRig.NewChip();
            ViaRig.Put(via, ViaRig.Enables, 0xFF);
            for (int flags = 0; flags < 128; flags++)
            {
                for (int written = 0; written < 256; written++)
                {
                    via.TriggerIrq((IrqFlags)flags);
                    via.Tick();
                    ViaRig.Put(via, ViaRig.Flags, written);
                    int left = flags & ~written;
                    all.Same("flags {0}, written {1}", left | (left != 0 ? 0x80 : 0), via.PeekByte(ViaRig.Flags), flags, written);
                    ViaRig.Put(via, ViaRig.Flags, Flags7);
                }
            }

            all.AssertAllSame(128 * 256);
        }

        /// <summary>
        /// Register 14 written with every byte from every set of enables: with bit 7 = 1 the ones are
        /// switched on, with bit 7 = 0 the ones are switched off, zeros change nothing. [R] Figure 30.
        /// </summary>
        [Test]
        public void EnableRegister_EveryByteWritten()
        {
            Comparison all = new Comparison();
            MOS6522VIA via = ViaRig.NewChip();
            for (int enables = 0; enables < 128; enables++)
            {
                for (int written = 0; written < 256; written++)
                {
                    ViaRig.Put(via, ViaRig.Enables, Flags7);
                    ViaRig.Put(via, ViaRig.Enables, 0x80 | enables);
                    ViaRig.Put(via, ViaRig.Enables, written);
                    int expected = (written & 0x80) != 0 ? enables | (written & Flags7) : enables & ~written;
                    all.Same("enables {0}, written {1}", 0x80 | expected, via.PeekByte(ViaRig.Enables), enables, written);
                }
            }

            all.AssertAllSame(128 * 256);
        }

        /// <summary>
        /// The output changes in the clock of the flag for a timer, and in the clock after the write
        /// for an enable. [D 11, 12], [T: via_t1irqack].
        /// </summary>
        [Test]
        public void Output_ChangesWithTheFlag([Values] bool isTimer1, [Range(0, 12)] int value)
        {
            Comparison all = new Comparison();
            MOS6522VIA via = ViaRig.NewChip();
            bool level = false;
            via.OnInterruptChanged += isActive => level = isActive;
            ViaRig.Put(via, ViaRig.Enables, 0x80 | (isTimer1 ? ViaRig.FlagTimer1 : ViaRig.FlagTimer2));
            if (isTimer1)
            {
                ViaRig.StartTimer1(via, value);
            }
            else
            {
                ViaRig.StartTimer2(via, value);
            }

            for (int clock = 1; clock < 40; clock++)
            {
                via.Tick();
                all.Same("clock {0}", clock == value + 2 || clock == value + 3 ? 1 : 0, level ? 1 : 0, clock);
                if (clock == value + 3)
                {
                    via.ReadByte(isTimer1 ? ViaRig.Timer1Low : ViaRig.Timer2Low); // clears the flag
                }
            }

            all.AssertAllSame(39);
        }

        /// <summary>
        /// Register 13 written in each clock around the time-out of a timer. Earlier than one clock
        /// before it: the flag comes all the same. After it: the flag is cleared and stays cleared. The
        /// clock before the time-out is tested with the undocumented cases; the clock of the time-out is
        /// not tested. [R] Figure 29.
        /// </summary>
        [Test]
        public void FlagRegisterWrittenInEachClock([Values] bool isTimer1, [Values(3, 6, 11)] int value)
        {
            Comparison all = new Comparison();
            int flag = isTimer1 ? ViaRig.FlagTimer1 : ViaRig.FlagTimer2;
            int end = value + 2;
            for (int writtenIn = 1; writtenIn < end + 10; writtenIn++)
            {
                if (writtenIn == end || writtenIn == end - 1)
                {
                    continue;
                }

                MOS6522VIA via = ViaRig.NewChip();
                if (isTimer1)
                {
                    ViaRig.StartTimer1(via, value);
                }
                else
                {
                    ViaRig.StartTimer2(via, value);
                }

                for (int clock = 1; clock < 60; clock++)
                {
                    via.Tick();
                    int expected = clock >= end && !(writtenIn > end && clock > writtenIn) ? 1 : 0;
                    all.Same("written in clock {0}, flag in clock {1}", expected, ViaRig.Flag(via, flag), writtenIn, clock);
                    if (clock == writtenIn)
                    {
                        via.WriteByte(ViaRig.Flags, Flags7);
                    }
                }
            }

            all.AssertAllSame(500);
        }

        /// <summary>
        /// The same for the flag of the shift register in mode 6. [R] Figure 29, [D 22].
        /// </summary>
        [Test]
        public void FlagRegisterWrittenInEachClockOfATransfer()
        {
            Comparison all = new Comparison();
            for (int writtenIn = 1; writtenIn < 30; writtenIn++)
            {
                if (writtenIn == 15 || writtenIn == 16)
                {
                    continue;
                }

                MOS6522VIA via = ViaRig.NewChip();
                ViaRig.Put(via, ViaRig.Auxiliary, 0x18);
                via.WriteByte(ViaRig.Shift, 0x81);
                for (int clock = 1; clock < 60; clock++)
                {
                    via.Tick();
                    int expected = clock >= 16 && !(writtenIn > 16 && clock > writtenIn) ? 1 : 0;
                    all.Same("written in clock {0}, flag in clock {1}", expected, ViaRig.Flag(via, ViaRig.FlagShift), writtenIn, clock);
                    if (clock == writtenIn)
                    {
                        via.WriteByte(ViaRig.Flags, Flags7);
                    }
                }
            }

            all.AssertAllSame(1500);
        }

        /// <summary>
        /// Several causes at once: the output stays active until the last enabled flag is cleared, in
        /// any order of clearing, and gives one notice for each change. [R] Interrupt Operation.
        /// </summary>
        [Test]
        public void Output_StaysUntilTheLastEnabledFlagIsCleared()
        {
            Comparison all = new Comparison();
            int[] order = { 0, 1, 2, 3, 4, 5, 6 };
            for (int start = 0; start < 7; start++)
            {
                for (int step = 1; step < 7; step++)
                {
                    MOS6522VIA via = ViaRig.NewChip();
                    int notices = 0;
                    via.OnInterruptChanged += isActive => notices++;
                    ViaRig.Put(via, ViaRig.Enables, 0xFF);
                    via.TriggerIrq((IrqFlags)Flags7);
                    via.Tick();
                    int left = Flags7;
                    for (int i = 0; i < order.Length; i++)
                    {
                        int flag = 1 << ((start + (i * step)) % 7);
                        ViaRig.Put(via, ViaRig.Flags, flag);
                        left &= ~flag;
                        all.Same("start {0}, step {1}, left {2}", left | (left != 0 ? 0x80 : 0), via.PeekByte(ViaRig.Flags), start, step, left);
                        all.Same("start {0}, step {1}, left {2}, notices", left != 0 ? 1 : 2, notices, start, step, left);
                    }
                }
            }

            all.AssertAllSame(7 * 6 * 14);
        }

        /// <summary>
        /// All four control lines moved at once, for every value of register 12, from every set of
        /// levels to every other: each line sets its own flag on its own edge, CA2 and CB2 only when
        /// they are inputs. [R] Figure 11, Interrupt Operation.
        /// </summary>
        [Test]
        public void FourLinesAtOnce_ForEveryControlValue()
        {
            Comparison all = new Comparison();
            for (int control = 0; control < 256; control++)
            {
                MOS6522VIA via = ViaRig.NewChip();
                ViaRig.Put(via, ViaRig.Peripheral, control);
                int ca2Mode = (control >> 1) & 7;
                int cb2Mode = control >> 5;
                for (int change = 0; change < 256; change++)
                {
                    int from = change >> 4;
                    int to = change & 15;
                    Drive(via, from);
                    via.Tick();
                    ViaRig.Put(via, ViaRig.Flags, Flags7);
                    Drive(via, to);
                    via.Tick();
                    int up = to & ~from;
                    int down = from & ~to;
                    int expected = 0;
                    expected |= (((control & 0x01) != 0 ? up : down) & 1) != 0 ? ViaRig.FlagCa1 : 0;
                    expected |= ca2Mode < 4 && ((ca2Mode >= 2 ? up : down) & 2) != 0 ? ViaRig.FlagCa2 : 0;
                    expected |= (((control & 0x10) != 0 ? up : down) & 4) != 0 ? ViaRig.FlagCb1 : 0;
                    expected |= cb2Mode < 4 && ((cb2Mode >= 2 ? up : down) & 8) != 0 ? ViaRig.FlagCb2 : 0;
                    all.Same("control {0}, levels {1} to {2}", expected, ViaRig.FlagsOf(via), control, from, to);
                }
            }

            all.AssertAllSame(65536);
        }

        private static void Drive(MOS6522VIA via, int levels)
        {
            via.SetCa1((levels & 1) != 0);
            via.SetCa2Input((levels & 2) != 0);
            via.SetCb1((levels & 4) != 0);
            via.SetCb2Input((levels & 8) != 0);
        }
    }
}
