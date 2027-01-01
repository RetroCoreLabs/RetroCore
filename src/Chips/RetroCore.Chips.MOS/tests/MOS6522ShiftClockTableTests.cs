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
    /// The shift register of the 6522 with a clock of its own: modes 2 and 6 (system clock) and modes
    /// 1, 4 and 5 (timer 2), clock by clock.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Modes 2 and 6, register 10 used in clock 0: in mode 6 a read shows k shifts from clock 2k on,
    /// in mode 2 from clock 2k + 1 on [T: via_sr]. The flag of mode 6 comes with the 8th rising edge
    /// of CB1, in clock 16 ([R] Figure 27, [W] Figure 2-11).
    /// </para>
    /// <para>
    /// Modes 1, 4 and 5: CB1 changes level in each clock in which the low byte of timer 2 shows the
    /// reloaded latch, one clock after it showed $FF; the first change after the access is a falling
    /// edge [T: PET mode 1 and 5 recordings]. A bit takes twice (low latch + 2) clocks ([R] Figures 22
    /// and 26). Out, the register shifts after each falling edge; in, CB2 is taken at each rising edge.
    /// </para>
    /// <para>The marks are explained at <see cref="ViaRig"/>.</para>
    /// </remarks>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public sealed class MOS6522ShiftClockTableTests
    {
        private const int InTimer2 = 1;
        private const int InClock = 2;
        private const int OutForEver = 4;
        private const int OutTimer2 = 5;
        private const int OutClock = 6;

        private static MOS6522VIA NewChip(int shiftMode)
        {
            MOS6522VIA via = ViaRig.NewChip();
            ViaRig.Put(via, ViaRig.Auxiliary, shiftMode << 2);
            return via;
        }

        /// <summary>
        /// A chip whose register 10 already holds a byte, put there in mode 0, for a transfer that is
        /// started by a read.
        /// </summary>
        private static MOS6522VIA NewChipWith(int shiftMode, int data)
        {
            MOS6522VIA via = ViaRig.NewChip();
            ViaRig.Put(via, ViaRig.Shift, data);
            ViaRig.Put(via, ViaRig.Auxiliary, shiftMode << 2);
            return via;
        }

        /// <summary>
        /// The access that starts a transfer: a write of the byte, or a read that leaves it.
        /// </summary>
        private static void Start(MOS6522VIA via, int data, bool isStartedByRead)
        {
            if (isStartedByRead)
            {
                via.ReadByte(ViaRig.Shift);
            }
            else
            {
                via.WriteByte(ViaRig.Shift, (byte)data);
            }
        }

        private static int Limit(int value, int highest)
        {
            return value < 0 ? 0 : value > highest ? highest : value;
        }

        /// <summary>
        /// Gives the bits of a byte to CB2, highest first, when the chip asks for them.
        /// </summary>
        private sealed class Sender
        {
            private readonly MOS6522VIA _via;
            private readonly int _data;

            /// <summary>
            /// Connects it to a chip.
            /// </summary>
            /// <param name="via">
            /// The chip.
            /// </param>
            /// <param name="data">
            /// The byte.
            /// </param>
            public Sender(MOS6522VIA via, int data)
            {
                _via = via;
                _data = data;
                via.OnShiftInClock += Next;
            }

            /// <summary>
            /// Bits asked for so far.
            /// </summary>
            public int Asked { get; private set; }

            private void Next()
            {
                _via.SetCb2Input(((_data >> (7 - (Asked & 7))) & 1) != 0);
                Asked++;
            }
        }

        // ---- Mode 6, out with the system clock ---------------------------------------------

        /// <summary>
        /// Mode 6 for every byte: the register in each clock, the flag from clock 16 on, and nothing
        /// more after it. Bit 7 goes out first and comes back in at bit 0, so the register ends with
        /// the byte that was written. [R] Shift Register Operation, Figures 20 and 27; [T: via_sr].
        /// </summary>
        /// <param name="isStartedByRead">
        /// True: the byte was put there before and a read of register 10 sends it. [R] SR Mode 6 ("read
        /// or write").
        /// </param>
        [Test]
        public void Mode6_ClockByClock_EveryByte([Values] bool isStartedByRead)
        {
            Comparison all = new Comparison();
            for (int data = 0; data < 256; data++)
            {
                MOS6522VIA via = NewChip(0);
                if (isStartedByRead)
                {
                    ViaRig.Put(via, ViaRig.Shift, data);
                }

                ViaRig.Put(via, ViaRig.Auxiliary, OutClock << 2);
                if (isStartedByRead)
                {
                    all.Same("byte {0} read back", data, via.ReadByte(ViaRig.Shift), data);
                }
                else
                {
                    via.WriteByte(ViaRig.Shift, (byte)data);
                }

                for (int clock = 1; clock < 60; clock++)
                {
                    via.Tick();
                    all.Same("byte {0}, register in clock {1}", ViaRig.Turned(data, Limit(clock / 2, 8)), via.PeekByte(ViaRig.Shift), data, clock);
                    all.Same("byte {0}, flag in clock {1}", clock >= 16 ? 1 : 0, ViaRig.Flag(via, ViaRig.FlagShift), data, clock);
                }
            }

            all.AssertAllSame(256 * 59 * 2);
        }

        /// <summary>
        /// Register 10 read in each clock of a transfer gives the half-shifted byte and does not
        /// restart the count: the shifts and the flag come when they would have come. [D 22],
        /// [T: via_sr].
        /// </summary>
        [Test]
        public void Mode6_ReadInEachClock()
        {
            Comparison all = new Comparison();
            const int data = 0xA3;
            for (int readIn = 1; readIn < 16; readIn++)
            {
                MOS6522VIA via = NewChip(OutClock);
                via.WriteByte(ViaRig.Shift, data);
                for (int clock = 1; clock < 40; clock++)
                {
                    via.Tick();
                    int expected = ViaRig.Turned(data, Limit(clock / 2, 8));
                    all.Same("read in clock {0}: register in clock {1}", expected, via.PeekByte(ViaRig.Shift), readIn, clock);
                    all.Same("read in clock {0}: flag in clock {1}", clock >= 16 ? 1 : 0, ViaRig.Flag(via, ViaRig.FlagShift), readIn, clock);
                    if (clock == readIn)
                    {
                        all.Same("byte read in clock {0}", expected, via.ReadByte(ViaRig.Shift), readIn);
                    }
                }
            }

            all.AssertAllSame(15 * 79);
        }

        /// <summary>
        /// Register 10 written in each clock of a transfer: the flag still comes in clock 16, and the
        /// shifts that are left go on with the new byte. Where the write and a shift fall together
        /// (odd clocks) only the flag is checked. [D 22].
        /// </summary>
        [Test]
        public void Mode6_WrittenInEachClock()
        {
            Comparison all = new Comparison();
            const int second = 0x2D;
            for (int writtenIn = 1; writtenIn < 16; writtenIn++)
            {
                MOS6522VIA via = NewChip(OutClock);
                via.WriteByte(ViaRig.Shift, 0xF0);
                ViaRig.Run(via, writtenIn);
                via.WriteByte(ViaRig.Shift, second);
                for (int clock = writtenIn + 1; clock < 40; clock++)
                {
                    via.Tick();
                    all.Same("written in clock {0}: flag in clock {1}", clock >= 16 ? 1 : 0, ViaRig.Flag(via, ViaRig.FlagShift), writtenIn, clock);
                    if (writtenIn % 2 == 0)
                    {
                        int shifts = Limit(clock / 2, 8) - (writtenIn / 2);
                        all.Same("written in clock {0}: register in clock {1}", ViaRig.Turned(second, shifts), via.PeekByte(ViaRig.Shift), writtenIn, clock);
                    }
                }
            }

            all.AssertAllSame(400);
        }

        // ---- Mode 2, in with the system clock ----------------------------------------------

        /// <summary>
        /// Mode 2 for every byte, with CB2 set by hand to each bit before the clock in which CB1 rises
        /// and until after it: the register in each clock, first bit at last in bit 7. The flag comes
        /// after the 8th shift. [R] Figures 20 and 23, [T: via_sr]. The exact clock of the flag is
        /// tested with the undocumented cases.
        /// </summary>
        /// <param name="isStartedByRead">
        /// Started by a read of register 10, or by a write. [S] p.8 (5.3).
        /// </param>
        [Test]
        public void Mode2_ClockByClock_EveryByte([Values] bool isStartedByRead)
        {
            Comparison all = new Comparison();
            for (int data = 0; data < 256; data++)
            {
                int before = (data * 91) & 0xFF;
                for (int last = 1; last < 30; last++)
                {
                    MOS6522VIA via = NewChipWith(InClock, before);
                    Start(via, before, isStartedByRead);
                    for (int clock = 1; clock <= last; clock++)
                    {
                        via.Tick();
                        if (clock % 2 == 1)
                        {
                            int bit = clock / 2; // taken in the next clock
                            via.SetCb2Input(bit < 8 ? ((data >> (7 - bit)) & 1) != 0 : (data & 1) == 0);
                        }
                    }

                    // One look for each run: that a look disturbs nothing is a test of its own.
                    all.Same("byte {0}, register in clock {1}", ViaRig.TakenIn(before, data, Limit((last - 1) / 2, 8)), via.PeekByte(ViaRig.Shift), data, last);
                    if (last != 17)
                    {
                        all.Same("byte {0}, flag in clock {1}", last >= 18 ? 1 : 0, ViaRig.Flag(via, ViaRig.FlagShift), data, last);
                    }
                }
            }

            all.AssertAllSame(256 * 57);
        }

        /// <summary>
        /// The same with the bits given when the chip asks for them: eight questions for eight bits.
        /// [R] Figures 20 and 23.
        /// </summary>
        /// <param name="isStartedByRead">
        /// Started by a read of register 10, or by a write.
        /// </param>
        [Test]
        public void Mode2_BitsAreAskedForEightTimes([Values] bool isStartedByRead)
        {
            Comparison all = new Comparison();
            for (int data = 0; data < 256; data++)
            {
                MOS6522VIA via = NewChip(InClock);
                Sender sender = new Sender(via, data);
                if (isStartedByRead)
                {
                    via.ReadByte(ViaRig.Shift);
                }
                else
                {
                    via.WriteByte(ViaRig.Shift, 0);
                }

                ViaRig.Run(via, 60);
                all.Same("byte {0}, bits asked for", 8, sender.Asked, data);
                all.Same("byte {0}, flag", 1, ViaRig.Flag(via, ViaRig.FlagShift), data);
                all.Same("byte {0}", data, via.ReadByte(ViaRig.Shift), data);
                ViaRig.Run(via, 60);
                all.Same("byte {0}, the read starts the next eight", 16, sender.Asked, data);
                all.Same("byte {0} again", data, via.PeekByte(ViaRig.Shift), data);
            }

            all.AssertAllSame(256 * 5);
        }

        /// <summary>
        /// Register 10 read in each clock of an in transfer gives the half-taken byte and restarts
        /// nothing. [D 22], [T: via_sr].
        /// </summary>
        [Test]
        public void Mode2_ReadInEachClock([Values] bool isStartedByRead)
        {
            Comparison all = new Comparison();
            const int data = 0x9A;
            for (int readIn = 1; readIn < 17; readIn++)
            {
                for (int last = readIn; last < 40; last++)
                {
                    MOS6522VIA via = NewChipWith(InClock, 0x55);
                    Sender sender = new Sender(via, data);
                    Start(via, 0x55, isStartedByRead);
                    ViaRig.Run(via, readIn);
                    int read = via.ReadByte(ViaRig.Shift);
                    ViaRig.Run(via, last - readIn);
                    if (last == readIn)
                    {
                        all.Same("byte read in clock {0}", ViaRig.TakenIn(0x55, data, Limit((readIn - 1) / 2, 8)), read, readIn);
                        continue;
                    }

                    all.Same("read in clock {0}: register in clock {1}", ViaRig.TakenIn(0x55, data, Limit((last - 1) / 2, 8)), via.PeekByte(ViaRig.Shift), readIn, last);
                    if (last == 39)
                    {
                        all.Same("read in clock {0}: flag at the end", 1, ViaRig.Flag(via, ViaRig.FlagShift), readIn);
                        all.Same("read in clock {0}: bits asked for", 8, sender.Asked, readIn);
                    }
                }
            }

            all.AssertAllSame(400);
        }

        /// <summary>
        /// Register 10 written in the middle of an in transfer, in a clock in which no shift falls
        /// together with it: the bits that are left push the new byte up. [D 22].
        /// </summary>
        [Test]
        public void Mode2_WrittenInTheMiddle([Values] bool isStartedByRead)
        {
            Comparison all = new Comparison();
            const int data = 0x9A;
            const int second = 0xC5;
            for (int taken = 0; taken < 8; taken++)
            {
                MOS6522VIA via = NewChipWith(InClock, 0x55);
                Sender sender = new Sender(via, data);
                Start(via, 0x55, isStartedByRead);
                ViaRig.Run(via, (2 * taken) + 1);
                via.WriteByte(ViaRig.Shift, second);
                ViaRig.Run(via, 60);
                int left = 8 - taken;
                all.Same("written after {0} bits", ((second << left) | (data & ((1 << left) - 1))) & 0xFF, via.PeekByte(ViaRig.Shift), taken);
                all.Same("written after {0} bits: bits asked for", 8, sender.Asked, taken);
            }

            all.AssertAllSame(16);
        }

        // ---- CB1 as the chip makes it, seen through its own flag ---------------------------

        /// <summary>
        /// The CB1 edges the chip makes set the CB1 flag, as register 12 bit 4 chooses the edge ([M]
        /// p.15). Counted that way: mode 6 gives eight falling and eight rising edges, mode 2 gives
        /// nine of each ([S] p.7: nine pulses in mode 010 on all chips but the corrected Synertek one;
        /// [R] Figure 23 draws eight). One bit takes two clocks ([R] Figures 23 and 27).
        /// </summary>
        /// <param name="shiftMode">
        /// Mode 2 or 6.
        /// </param>
        /// <param name="isRising">
        /// Which edges are counted.
        /// </param>
        /// <param name="isStartedByRead">
        /// Started by a read of register 10, or by a write.
        /// </param>
        [Test]
        public void SystemClock_EdgesOnCb1([Values(InClock, OutClock)] int shiftMode, [Values] bool isRising, [Values] bool isStartedByRead)
        {
            MOS6522VIA via = NewChip(shiftMode);
            ViaRig.Put(via, ViaRig.Peripheral, isRising ? 0x10 : 0x00);
            ViaRig.Put(via, ViaRig.Flags, 0x7F);
            Start(via, 0x5A, isStartedByRead);
            int edges = 0;
            int last = 0;
            int wrongDistance = 0;
            for (int clock = 1; clock < 60; clock++)
            {
                via.Tick();
                if (ViaRig.Flag(via, ViaRig.FlagCb1) == 0)
                {
                    continue;
                }

                wrongDistance += edges > 0 && clock - last != 2 ? 1 : 0;
                last = clock;
                edges++;
                via.WriteByte(ViaRig.Flags, ViaRig.FlagCb1);
            }

            Assert.That(edges, Is.EqualTo(shiftMode == InClock ? 9 : 8), "edges");
            Assert.That(wrongDistance, Is.Zero, "edges that are not two clocks after the one before");
        }

        /// <summary>
        /// The same with the clock from timer 2: eight edges of each kind in modes 1 and 5, the falling
        /// ones first, each kind twice (low latch + 2) clocks apart, in the clocks that show the
        /// reloaded latch. [M] p.15; [R] Figures 22 and 26; [T: PET mode 1 and 5 recordings].
        /// </summary>
        [Test]
        public void Timer2Clock_EdgesOnCb1([Values(InTimer2, OutTimer2)] int shiftMode, [Values] bool isRising, [Values] bool isStartedByRead, [Values(0, 1, 2, 7, 20)] int low)
        {
            Comparison all = new Comparison();
            int half = low + 2;
            int access = half + 1; // the clock of a change, so the first falling edge is a whole half bit later
            MOS6522VIA via = NewChip(shiftMode);
            ViaRig.Put(via, ViaRig.Peripheral, isRising ? 0x10 : 0x00);
            ViaRig.Put(via, ViaRig.Flags, 0x7F);
            ViaRig.StartTimer2(via, 0xFF00 | low);
            ViaRig.Run(via, access);
            Start(via, 0x5A, isStartedByRead);
            int edges = 0;
            for (int clock = access + 1; clock < access + (30 * half); clock++)
            {
                via.Tick();
                int number = (2 * edges) + (isRising ? 2 : 1);
                int expected = edges < 8 && clock == Change(number, access, half) ? 1 : 0;
                all.Same("edge in clock {0}, after {1} edges", expected, ViaRig.Flag(via, ViaRig.FlagCb1), clock, edges);
                edges += expected;
                if (ViaRig.Flag(via, ViaRig.FlagCb1) != 0)
                {
                    via.WriteByte(ViaRig.Flags, ViaRig.FlagCb1);
                }
            }

            Assert.That(edges, Is.EqualTo(8), "edges looked for");
            all.AssertAllSame(half);
        }

        // ---- Modes 1, 4 and 5, timer 2 -----------------------------------------------------

        /// <summary>
        /// Clock of the k-th change of CB1 after an access, when register 9 was written in clock 0 and
        /// the access came in clock <paramref name="access"/>.
        /// </summary>
        private static int Change(int number, int access, int half)
        {
            // The low byte shows the reloaded latch in clocks half + 1, 2 half + 1, and so on.
            int turns = access < half + 1 ? 1 : ((access - 1) / half) + 1;
            return ((turns + number - 1) * half) + 1;
        }

        /// <summary>
        /// Mode 5 (out), low latch 0 to 20, with the access in each clock of a turn of the timer: the
        /// timer is not restarted by it, so the wait for the first edge differs. The register shows
        /// the k-th shift after the k-th falling edge, the flag comes with the 8th rising edge, and
        /// nothing moves after it. The clock of a falling edge itself is not looked at: the data
        /// sheets draw the change shortly after the edge. [R] SR Mode 5, Figure 26; [W] Figure 2-10;
        /// [T: PET mode 5].
        /// </summary>
        /// <param name="data">
        /// The byte.
        /// </param>
        /// <param name="isStartedByRead">
        /// Started by a read of register 10, or by a write. [R] SR Mode 5.
        /// </param>
        [Test]
        public void Mode5_ClockByClock([Values(0x00, 0x55, 0xAA, 0x81, 0xE3)] int data, [Values] bool isStartedByRead)
        {
            Comparison all = new Comparison();
            for (int low = 0; low <= 20; low++)
            {
                int half = low + 2;
                for (int access = half + 1; access < (2 * half) + 1; access++)
                {
                    if (access % half == 0)
                    {
                        continue; // the clock that shows $FF, tested with the undocumented cases
                    }

                    MOS6522VIA via = NewChipWith(OutTimer2, data);
                    ViaRig.StartTimer2(via, 0xFF00 | low);
                    ViaRig.Run(via, access);
                    Start(via, data, isStartedByRead);
                    int shifts = 0;
                    for (int clock = access + 1; clock < access + (19 * half); clock++)
                    {
                        via.Tick();
                        bool isEdge = shifts < 8 && clock == Change((2 * shifts) + 1, access, half);
                        if (isEdge)
                        {
                            shifts++;
                        }
                        else
                        {
                            all.Same("latch {0}, access in clock {1}: register in clock {2}", ViaRig.Turned(data, shifts), via.PeekByte(ViaRig.Shift), low, access, clock);
                        }

                        all.Same("latch {0}, access in clock {1}: flag in clock {2}", clock >= Change(16, access, half) ? 1 : 0, ViaRig.Flag(via, ViaRig.FlagShift), low, access, clock);
                    }
                }
            }

            all.AssertAllSame(50000);
        }

        /// <summary>
        /// Mode 1 (in), the same: the k-th bit is taken at the k-th rising edge and the flag comes a
        /// little after the 8th, at most one clock. Low latch 0 to 8. CB2 has the bit from one falling edge to the next,
        /// set by hand. [R] SR Mode 1, Figure 22; [T: PET mode 1].
        /// </summary>
        /// <param name="data">
        /// The byte.
        /// </param>
        /// <param name="isStartedByRead">
        /// Started by a read of register 10, or by a write. [S] p.8 (5.3).
        /// </param>
        [Test]
        public void Mode1_ClockByClock([Values(0x00, 0x55, 0xAA, 0x81, 0xE3)] int data, [Values] bool isStartedByRead)
        {
            const int before = 0x3C;
            Comparison all = new Comparison();
            for (int low = 0; low <= 8; low++)
            {
                int half = low + 2;
                for (int access = half + 1; access < (2 * half) + 1; access++)
                {
                    if (access % half == 0)
                    {
                        continue;
                    }

                    int end = Change(16, access, half);
                    for (int last = access + 1; last < end + 5; last++)
                    {
                        MOS6522VIA via = NewChipWith(InTimer2, before);
                        ViaRig.StartTimer2(via, 0xFF00 | low);
                        ViaRig.Run(via, access);
                        Start(via, before, isStartedByRead);
                        int taken = 0;
                        bool isEdge = false;
                        for (int clock = access + 1; clock <= last; clock++)
                        {
                            via.Tick();
                            isEdge = false;
                            if (taken < 8 && clock == Change((2 * taken) + 1, access, half))
                            {
                                via.SetCb2Input(((data >> (7 - taken)) & 1) != 0);
                            }

                            if (taken < 8 && clock == Change((2 * taken) + 2, access, half))
                            {
                                taken++;
                                isEdge = true; // in the clock of the edge the shift may be done or not
                            }
                        }

                        // One look for each run: that a look disturbs nothing is a test of its own.
                        if (!isEdge)
                        {
                            all.Same("latch {0}, access in clock {1}: register in clock {2}", ViaRig.TakenIn(before, data, taken), via.PeekByte(ViaRig.Shift), low, access, last);
                        }

                        if (last != end)
                        {
                            all.Same("latch {0}, access in clock {1}: flag in clock {2}", last > end ? 1 : 0, ViaRig.Flag(via, ViaRig.FlagShift), low, access, last);
                        }
                    }
                }
            }

            all.AssertAllSame(10000);
        }

        /// <summary>
        /// Mode 1: the chip asks for eight bits, not for more, for every byte value. [R] SR Mode 1.
        /// </summary>
        [Test]
        public void Mode1_BitsAreAskedForEightTimes()
        {
            Comparison all = new Comparison();
            for (int data = 0; data < 256; data++)
            {
                MOS6522VIA via = NewChip(InTimer2);
                Sender sender = new Sender(via, data);
                ViaRig.Put(via, ViaRig.Timer2Low, 1);
                ViaRig.Put(via, ViaRig.Timer2High, 0);
                via.ReadByte(ViaRig.Shift);
                ViaRig.Run(via, 100);
                all.Same("byte {0}, bits asked for", 8, sender.Asked, data);
                all.Same("byte {0}", data, via.PeekByte(ViaRig.Shift), data);
                all.Same("byte {0}, flag", 1, ViaRig.Flag(via, ViaRig.FlagShift), data);
            }

            all.AssertAllSame(256 * 3);
        }

        /// <summary>
        /// Mode 4 goes round and round, one shift for each two turns of the low byte, without a flag
        /// and without an end. [R] SR Mode 4, Figure 25.
        /// </summary>
        [Test]
        public void Mode4_ClockByClock([Values(0x01, 0x55, 0xE3)] int data)
        {
            Comparison all = new Comparison();
            for (int low = 0; low <= 20; low++)
            {
                int half = low + 2;
                int access = half + 1;
                MOS6522VIA via = NewChip(OutForEver);
                ViaRig.StartTimer2(via, 0xFF00 | low);
                ViaRig.Run(via, access);
                via.WriteByte(ViaRig.Shift, (byte)data);
                int shifts = 0;
                for (int clock = access + 1; clock < access + (70 * half); clock++)
                {
                    via.Tick();
                    if (clock == Change((2 * shifts) + 1, access, half))
                    {
                        shifts++;
                    }
                    else
                    {
                        all.Same("latch {0}, register in clock {1}", ViaRig.Turned(data, shifts), via.PeekByte(ViaRig.Shift), low, clock);
                    }

                    all.Same("latch {0}, flag in clock {1}", 0, ViaRig.Flag(via, ViaRig.FlagShift), low, clock);
                }
            }

            all.AssertAllSame(20000);
        }

        /// <summary>
        /// Mode 4, register 10 written while it runs: the new byte takes the place of the old one at
        /// once and the clock goes on as before. Reading it changes nothing. [D 22].
        /// </summary>
        [Test]
        public void Mode4_AccessWhileItRuns([Values] bool isWrite)
        {
            const int half = 6;
            const int first = 0x11;
            const int second = 0x47;
            Comparison all = new Comparison();
            int access = half + 1;
            for (int secondAccess = access + 1; secondAccess < access + (6 * half); secondAccess++)
            {
                if ((secondAccess - 1) % half == 0)
                {
                    continue; // together with an edge
                }

                MOS6522VIA via = NewChip(OutForEver);
                ViaRig.StartTimer2(via, 0xFF00 | (half - 2));
                ViaRig.Run(via, access);
                via.WriteByte(ViaRig.Shift, first);
                int shifts = 0;
                int shiftsAtWrite = 0;
                int data = first;
                for (int clock = access + 1; clock < access + (40 * half); clock++)
                {
                    via.Tick();
                    if (clock == Change((2 * shifts) + 1, access, half))
                    {
                        shifts++;
                    }
                    else
                    {
                        all.Same("access in clock {0}: register in clock {1}", ViaRig.Turned(data, shifts - shiftsAtWrite), via.PeekByte(ViaRig.Shift), secondAccess, clock);
                    }

                    if (clock == secondAccess && isWrite)
                    {
                        via.WriteByte(ViaRig.Shift, second);
                        data = second;
                        shiftsAtWrite = shifts;
                    }
                    else if (clock == secondAccess)
                    {
                        via.ReadByte(ViaRig.Shift);
                    }
                }
            }

            all.AssertAllSame(5000);
        }

        /// <summary>
        /// Modes 1 and 5, register 10 used after each number of edges, away from an edge: a read gives
        /// the half-shifted byte; a write puts the new byte there for the shifts that are left; the
        /// flag comes when it would have come. [D 22], [T: via_sr].
        /// </summary>
        [Test]
        public void Timer2Clock_AccessInTheMiddle([Values(InTimer2, OutTimer2)] int shiftMode, [Values] bool isWrite, [Values] bool isStartedByRead)
        {
            const int half = 9;
            const int first = 0xA7;
            const int second = 0x39;
            const int input = 0xD2;
            Comparison all = new Comparison();
            int access = half + 1;
            for (int edges = 0; edges < 16; edges++)
            {
                MOS6522VIA via = NewChipWith(shiftMode, first);
                Sender sender = new Sender(via, input);
                ViaRig.StartTimer2(via, 0xFF00 | (half - 2));
                ViaRig.Run(via, access);
                Start(via, first, isStartedByRead);
                int middle = (edges * half) + 4;
                ViaRig.Run(via, middle);
                int shifts = shiftMode == OutTimer2 ? (edges + 1) / 2 : edges / 2;
                int now = shiftMode == OutTimer2 ? ViaRig.Turned(first, shifts) : ViaRig.TakenIn(first, input, shifts);
                all.Same("after {0} edges", now, via.PeekByte(ViaRig.Shift), edges);
                if (isWrite)
                {
                    via.WriteByte(ViaRig.Shift, second);
                    now = second;
                }
                else
                {
                    all.Same("byte read after {0} edges", now, via.ReadByte(ViaRig.Shift), edges);
                }

                int left = 8 - shifts;
                ViaRig.Run(via, (16 * half) - middle - 1);
                all.Same("access after {0} edges: no flag before the 16th", 0, ViaRig.Flag(via, ViaRig.FlagShift), edges);
                ViaRig.Run(via, 2);
                all.Same("access after {0} edges: flag", 1, ViaRig.Flag(via, ViaRig.FlagShift), edges);
                int end = shiftMode == OutTimer2 ? ViaRig.Turned(now, left)
                    : ((now << left) | (input & ((1 << left) - 1))) & 0xFF;
                ViaRig.Run(via, 100);
                all.Same("access after {0} edges: the byte at the end", end, via.PeekByte(ViaRig.Shift), edges);
                all.Same("access after {0} edges: bits asked for", shiftMode == InTimer2 ? 8 : 0, sender.Asked, edges);
            }

            all.AssertAllSame(16 * 5);
        }

        /// <summary>
        /// Low pulses on PB6 clock the shift register through timer 2 when register 11 bit 5 is 1 too:
        /// without pulses nothing moves, with them the byte goes out and the flag comes. [S] 4.3, which
        /// says it is in no data sheet.
        /// </summary>
        [Test]
        public void Mode5_ClockedByPulsesOnPb6()
        {
            MOS6522VIA via = NewChip(OutTimer2);
            ViaRig.Put(via, ViaRig.Auxiliary, (OutTimer2 << 2) | 0x20);
            ViaRig.Run(via, 2);
            ViaRig.StartTimer2(via, 0xFF01);
            ViaRig.Run(via, 2);
            ViaRig.Put(via, ViaRig.Shift, 0x93);
            ViaRig.Run(via, 500);
            Assert.That(via.PeekByte(ViaRig.Shift), Is.EqualTo((byte)0x93), "no pulses, no shifts");
            Assert.That(ViaRig.Flag(via, ViaRig.FlagShift), Is.Zero, "and no flag");

            int moves = 0;
            int before = 0x93;
            for (int pulse = 0; pulse < 60; pulse++)
            {
                via.PulsePb6Negative();
                ViaRig.Run(via, 3);
                int now = via.PeekByte(ViaRig.Shift);
                moves += now != before ? 1 : 0;
                before = now;
            }

            Assert.That(ViaRig.Flag(via, ViaRig.FlagShift), Is.EqualTo(1), "flag after the pulses");
            Assert.That(via.PeekByte(ViaRig.Shift), Is.EqualTo((byte)0x93), "the byte has gone round once");
            Assert.That(moves, Is.EqualTo(8), "shifts seen (no shift of this byte gives the same byte)");
        }

        // ---- After the end -----------------------------------------------------------------

        /// <summary>
        /// With the flag set the shifting stops in modes 1, 2, 5 and 6, and clearing the flag through
        /// register 13 does not start it again; a read or write of register 10 clears it and starts
        /// eight more. [R] SR Mode 5 and 6; [D 22].
        /// </summary>
        [Test]
        public void AfterTheFlag_OnlyRegister10StartsAgain(
            [Values(InTimer2, InClock, OutTimer2, OutClock)] int shiftMode, [Values] bool isStartedByRead)
        {
            const int data = 0x4B;
            MOS6522VIA via = NewChip(shiftMode);
            ViaRig.Put(via, ViaRig.Timer2Low, 3);
            ViaRig.Put(via, ViaRig.Timer2High, 0xFF);
            via.SetCb2Input(false);
            ViaRig.Put(via, ViaRig.Shift, data);
            ViaRig.Run(via, 200);
            int end = shiftMode >= OutForEver ? data : 0;
            Assert.That(ViaRig.Flag(via, ViaRig.FlagShift), Is.EqualTo(1), "flag after the first eight");
            Assert.That(via.PeekByte(ViaRig.Shift), Is.EqualTo((byte)end), "register after the first eight");

            via.SetCb2Input(true);
            ViaRig.Run(via, 200);
            Assert.That(via.PeekByte(ViaRig.Shift), Is.EqualTo((byte)end), "nothing moves while the flag is set");

            ViaRig.Put(via, ViaRig.Flags, ViaRig.FlagShift);
            ViaRig.Run(via, 200);
            Assert.That(via.PeekByte(ViaRig.Shift), Is.EqualTo((byte)end), "nothing moves after register 13 cleared it");
            Assert.That(ViaRig.Flag(via, ViaRig.FlagShift), Is.Zero, "and no flag comes");

            if (isStartedByRead)
            {
                ViaRig.Get(via, ViaRig.Shift);
            }
            else
            {
                ViaRig.Put(via, ViaRig.Shift, end);
            }

            Assert.That(ViaRig.Flag(via, ViaRig.FlagShift), Is.Zero, "no flag at the start");
            ViaRig.Run(via, 200);
            Assert.That(ViaRig.Flag(via, ViaRig.FlagShift), Is.EqualTo(1), "flag after the second eight");
            Assert.That(via.PeekByte(ViaRig.Shift), Is.EqualTo((byte)(shiftMode >= OutForEver ? data : 0xFF)), "register after the second eight");
        }

        /// <summary>
        /// Two bytes one after the other: the access that clears the flag starts the second transfer,
        /// in each clock after the flag, with the same times as the first. [R] SR Mode 6, Figure 27;
        /// [T: via_sr].
        /// </summary>
        [Test]
        public void Mode6_SecondByte_StartsWithTheAccess()
        {
            Comparison all = new Comparison();
            for (int wait = 17; wait < 30; wait++)
            {
                MOS6522VIA via = NewChip(OutClock);
                via.WriteByte(ViaRig.Shift, 0x0F);
                ViaRig.Run(via, wait);
                via.WriteByte(ViaRig.Shift, 0x1D);
                for (int clock = 1; clock < 30; clock++)
                {
                    via.Tick();
                    all.Same("second byte in clock {0}: register {1} clocks later", ViaRig.Turned(0x1D, Limit(clock / 2, 8)), via.PeekByte(ViaRig.Shift), wait, clock);
                    all.Same("second byte in clock {0}: flag {1} clocks later", clock >= 16 ? 1 : 0, ViaRig.Flag(via, ViaRig.FlagShift), wait, clock);
                }
            }

            all.AssertAllSame(13 * 58);
        }
    }
}
