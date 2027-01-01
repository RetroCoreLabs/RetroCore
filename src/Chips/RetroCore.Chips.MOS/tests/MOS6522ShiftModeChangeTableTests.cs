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
    /// The shift register mode of the 6522 changed in the middle of a transfer and after its end.
    /// </summary>
    /// <remarks>
    /// The marks are explained at <see cref="ViaRig"/>.
    /// </remarks>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public sealed class MOS6522ShiftModeChangeTableTests
    {
        private const int Data = 0xB1;
        private const int Input = 0xD2;

        private static bool IsOut(int shiftMode)
        {
            return shiftMode >= 4;
        }

        /// <summary>
        /// Starts a transfer and stops the clock at a moment at which the given number of bits is done
        /// and no shift is under way. Timer 2 runs with low latch 7.
        /// </summary>
        private static MOS6522VIA Started(int shiftMode, int bits)
        {
            MOS6522VIA via = ViaRig.NewChip();
            via.SetCb1(true);
            via.Tick();
            int asked = 0;
            via.OnShiftInClock += () =>
            {
                via.SetCb2Input(((Input >> (7 - (asked & 7))) & 1) != 0);
                asked++;
            };
            ViaRig.Put(via, ViaRig.Auxiliary, shiftMode << 2);
            Begin(via, shiftMode);
            Advance(via, shiftMode, bits);
            return via;
        }

        /// <summary>
        /// Writes the byte, with timer 2 at a known place for the modes that use it.
        /// </summary>
        private static void Begin(MOS6522VIA via, int shiftMode)
        {
            if (shiftMode == 1 || shiftMode == 4 || shiftMode == 5)
            {
                ViaRig.Put(via, ViaRig.Timer2Low, 7);
                ViaRig.Put(via, ViaRig.Timer2High, 0xFF);
            }

            via.WriteByte(ViaRig.Shift, Data);
        }

        private static void Advance(MOS6522VIA via, int shiftMode, int bits)
        {
            switch (shiftMode)
            {
                case 2:
                    ViaRig.Run(via, (2 * bits) + 1); // k shifts are seen from clock 2k + 1 on
                    break;
                case 6:
                    ViaRig.Run(via, 2 * bits); // from clock 2k on
                    break;
                case 3:
                case 7:
                    via.Tick();
                    for (int i = 0; i < bits; i++)
                    {
                        via.SetCb2Input(((Input >> (7 - i)) & 1) != 0);
                        via.SetCb1(false);
                        ViaRig.Run(via, 3);
                        via.SetCb1(true);
                        ViaRig.Run(via, 3);
                    }

                    break;
                default:
                    // The write was one clock after the counter was loaded: CB1 changes every 9 clocks
                    // from clock 9 after it on. Four clocks past a change nothing moves.
                    ViaRig.Run(via, (18 * bits) + 4);
                    break;
            }
        }

        private static int After(int shiftMode, int bits)
        {
            return IsOut(shiftMode) ? ViaRig.Turned(Data, bits) : ViaRig.TakenIn(Data, Input, bits);
        }

        /// <summary>
        /// Mode 0 written after each number of bits: the byte stays as it is, and no flag comes. [D 19,
        /// 20, 22].
        /// </summary>
        [Test]
        public void Mode0InTheMiddle_TheByteStays_AndNoFlagComes([Range(1, 7)] int shiftMode)
        {
            Comparison all = new Comparison();
            for (int bits = 0; bits < 8; bits++)
            {
                MOS6522VIA via = Started(shiftMode, bits);
                all.Same("before the change, {0} bits", After(shiftMode, bits), via.PeekByte(ViaRig.Shift), bits);
                via.WriteByte(ViaRig.Auxiliary, 0);
                for (int clock = 0; clock < 300; clock++)
                {
                    via.Tick();
                    all.Same("{0} bits done, register {1} clocks later", After(shiftMode, bits), via.PeekByte(ViaRig.Shift), bits, clock);
                    all.Same("{0} bits done, flag {1} clocks later", 0, ViaRig.Flag(via, ViaRig.FlagShift), bits, clock);
                }
            }

            all.AssertAllSame(8 * 601);
        }

        /// <summary>
        /// The count of bits is thrown away with it: the mode set again and a new byte written, the
        /// flag comes after eight whole bits. [D 19, 20, 22].
        /// </summary>
        [Test]
        public void Mode0InTheMiddle_ThrowsTheCountAway([Values(1, 2, 3, 5, 6, 7)] int shiftMode)
        {
            Comparison all = new Comparison();
            for (int bits = 1; bits < 8; bits++)
            {
                MOS6522VIA via = Started(shiftMode, bits);
                ViaRig.Put(via, ViaRig.Auxiliary, 0);
                ViaRig.Run(via, 20);
                ViaRig.Put(via, ViaRig.Auxiliary, shiftMode << 2);
                Begin(via, shiftMode);
                Advance(via, shiftMode, 7);
                all.Same("stopped after {0} bits: flag after 7 new ones", 0, ViaRig.Flag(via, ViaRig.FlagShift), bits);
                if (IsOut(shiftMode))
                {
                    all.Same("stopped after {0} bits: register after 7 new ones", ViaRig.Turned(Data, 7), via.PeekByte(ViaRig.Shift), bits);
                }

                if (shiftMode == 3 || shiftMode == 7)
                {
                    Advance(via, shiftMode, 1);
                }
                else
                {
                    ViaRig.Run(via, 40);
                }

                all.Same("stopped after {0} bits: flag after 8 new ones", 1, ViaRig.Flag(via, ViaRig.FlagShift), bits);
            }

            all.AssertAllSame(14);
        }

        /// <summary>
        /// Mode 0 holds the shift flag at 0: a flag that was set goes away, and no interrupt stays. [R]
        /// SR Mode 0, [M] p.9, [W] 2.12.1.
        /// </summary>
        [Test]
        public void Mode0AfterTheEnd_TakesTheFlagAway([Values(1, 2, 3, 5, 6, 7)] int shiftMode)
        {
            MOS6522VIA via = Started(shiftMode, 8);
            ViaRig.Run(via, 20);
            Assert.That(ViaRig.Flag(via, ViaRig.FlagShift), Is.EqualTo(1), "flag after eight bits");
            ViaRig.Put(via, ViaRig.Enables, 0x80 | ViaRig.FlagShift);

            ViaRig.Put(via, ViaRig.Auxiliary, 0);

            Assert.That(ViaRig.Flag(via, ViaRig.FlagShift), Is.Zero, "flag");
            Assert.That(via.PeekByte(ViaRig.Flags) & 0x80, Is.Zero, "interrupt");
        }

        /// <summary>
        /// Another shift mode set while the flag is set: the flag stays and stops the new mode too; the
        /// next access to register 10 clears it and starts the new mode. [D 12, 22]. Modes 3 and 7 are
        /// left out as the new mode: they go on shifting with the flag set.
        /// </summary>
        [Test]
        public void AnotherModeAfterTheEnd_WaitsForAnAccess(
            [Values(1, 2, 3, 5, 6, 7)] int firstMode, [Values(1, 2, 5, 6)] int secondMode)
        {
            MOS6522VIA via = Started(firstMode, 8);
            ViaRig.Run(via, 20);
            ViaRig.Put(via, ViaRig.Timer2Low, 3);
            ViaRig.Put(via, ViaRig.Timer2High, 0xFF);
            int held = via.PeekByte(ViaRig.Shift);

            ViaRig.Put(via, ViaRig.Auxiliary, secondMode << 2);
            ViaRig.Run(via, 200);
            Assert.That(ViaRig.Flag(via, ViaRig.FlagShift), Is.EqualTo(1), "the flag stays");
            Assert.That(via.PeekByte(ViaRig.Shift), Is.EqualTo((byte)held), "nothing moves");

            ViaRig.Put(via, ViaRig.Shift, 0x35);
            Assert.That(ViaRig.Flag(via, ViaRig.FlagShift), Is.Zero, "the access clears it");
            ViaRig.Run(via, 200);
            Assert.That(ViaRig.Flag(via, ViaRig.FlagShift), Is.EqualTo(1), "eight more bits");
            if (IsOut(secondMode))
            {
                Assert.That(via.PeekByte(ViaRig.Shift), Is.EqualTo((byte)0x35), "the byte has gone round");
            }
        }

        /// <summary>
        /// The bits of register 11 that do not belong to the shift register, changed in the middle of a
        /// transfer, do not disturb it. [R] Figure 12.
        /// </summary>
        [Test]
        public void OtherBitsOfRegister11_DoNotDisturbATransfer([Values(2, 6)] int shiftMode, [Values(0x01, 0x02, 0x20, 0x40, 0x80, 0xE3)] int others)
        {
            Comparison all = new Comparison();
            for (int bits = 0; bits < 8; bits++)
            {
                MOS6522VIA via = Started(shiftMode, bits);
                via.WriteByte(ViaRig.Auxiliary, (byte)((shiftMode << 2) | others));
                for (int more = bits; more <= 8; more++)
                {
                    all.Same("changed after {0} bits, register after {1}", After(shiftMode, more), via.PeekByte(ViaRig.Shift), bits, more);
                    ViaRig.Run(via, 2);
                }

                all.Same("changed after {0} bits, flag", 1, ViaRig.Flag(via, ViaRig.FlagShift), bits);
            }

            all.AssertAllSame(44);
        }
    }
}
