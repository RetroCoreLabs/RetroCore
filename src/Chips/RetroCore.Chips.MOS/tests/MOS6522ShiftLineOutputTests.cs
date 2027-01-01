//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.MOS.VIA.MOS6522;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// CB1 and CB2 of the 6522 as a device on the other end of the shift register sees them.
    /// </summary>
    /// <remarks>
    /// Sources: [R] Shift Register Operation, Figures 20 and 22 to 28; [M] p.9 to 12, 15; [S] p.7;
    /// [D 19, 20, 22]. The marks are explained at <see cref="ViaRig"/>.
    /// </remarks>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public sealed class MOS6522ShiftLineOutputTests
    {
        /// <summary>
        /// A device that takes the level of CB2 at each rising edge of CB1.
        /// </summary>
        private sealed class Receiver
        {
            private bool _cb1 = true;

            /// <summary>
            /// Connects it.
            /// </summary>
            /// <param name="via">
            /// The chip.
            /// </param>
            public Receiver(MOS6522VIA via)
            {
                via.OnCb2Output += level =>
                {
                    Cb2 = level;
                    Cb2ChangesWhileHigh += _cb1 && Falling > 0 ? 1 : 0;
                };
                via.OnCb1Output += level =>
                {
                    if (level == _cb1)
                    {
                        SameLevel++;
                    }

                    _cb1 = level;
                    if (level)
                    {
                        Bits.Add(Cb2 ? 1 : 0);
                    }
                    else
                    {
                        Falling++;
                    }
                };
            }

            /// <summary>
            /// Level of CB2 now.
            /// </summary>
            public bool Cb2 { get; private set; } = true;

            /// <summary>
            /// Level of CB1 now.
            /// </summary>
            public bool Cb1 => _cb1;

            /// <summary>
            /// Falling edges of CB1.
            /// </summary>
            public int Falling { get; private set; }

            /// <summary>
            /// Notices of CB1 that changed nothing.
            /// </summary>
            public int SameLevel { get; private set; }

            /// <summary>
            /// Changes of CB2 while CB1 was high, after the first falling edge.
            /// </summary>
            public int Cb2ChangesWhileHigh { get; private set; }

            /// <summary>
            /// Levels of CB2 at the rising edges.
            /// </summary>
            public List<int> Bits { get; } = new List<int>();

            /// <summary>
            /// The last eight bits as a byte, the first one highest.
            /// </summary>
            /// <returns>
            /// The byte.
            /// </returns>
            public int LastByte()
            {
                int value = 0;
                for (int i = Bits.Count - 8; i < Bits.Count; i++)
                {
                    value = (value << 1) | (i < 0 ? 0 : Bits[i]);
                }

                return value;
            }
        }

        private static MOS6522VIA NewChip(int shiftMode)
        {
            MOS6522VIA via = ViaRig.NewChip();
            ViaRig.Put(via, ViaRig.Timer2Low, 1);
            ViaRig.Put(via, ViaRig.Timer2High, 0xFF);
            ViaRig.Put(via, ViaRig.Auxiliary, shiftMode << 2);
            return via;
        }

        /// <summary>
        /// Modes 5 and 6, every byte: a device that takes CB2 at the rising edge of CB1 gets the byte,
        /// highest bit first, with eight pulses; CB2 changes only while CB1 is low; CB1 is high at rest
        /// and CB2 keeps the last bit. [R] Figures 26 and 27; [D 19].
        /// </summary>
        [Test]
        public void ByteSent_ArrivesAtTheOtherEnd([Values(5, 6)] int shiftMode)
        {
            Comparison all = new Comparison();
            MOS6522VIA via = NewChip(shiftMode);
            Receiver receiver = new Receiver(via);
            for (int data = 0; data < 256; data++)
            {
                ViaRig.Put(via, ViaRig.Shift, data);
                ViaRig.Run(via, 80);
                all.Same("pulses after byte {0}", 8 * (data + 1), receiver.Falling, data);
                all.Same("byte {0}", data, receiver.LastByte(), data);
                all.Same("byte {0}, CB1 at rest", 1, receiver.Cb1 ? 1 : 0, data);
                all.Same("byte {0}, CB2 keeps the last bit", data & 1, receiver.Cb2 ? 1 : 0, data);
            }

            all.Same("changes of CB2 while CB1 is high", 0, receiver.Cb2ChangesWhileHigh);
            all.Same("notices without a change", 0, receiver.SameLevel);
            all.AssertAllSame(1026);
        }

        /// <summary>
        /// Mode 4 sends the byte again and again. [R] SR Mode 4, Figure 25.
        /// </summary>
        [Test]
        public void Mode4_SendsTheByteAgainAndAgain([Values(0x35, 0x80, 0xFE)] int data)
        {
            Comparison all = new Comparison();
            MOS6522VIA via = NewChip(4);
            Receiver receiver = new Receiver(via);
            ViaRig.Put(via, ViaRig.Shift, data);
            ViaRig.Run(via, 6 * 8 * 10);
            for (int i = 0; i < receiver.Bits.Count; i++)
            {
                all.Same("bit {0}", (data >> (7 - (i & 7))) & 1, receiver.Bits[i], i);
            }

            all.AssertAllSame(70);
        }

        /// <summary>
        /// Pulses on CB1 when a byte comes in: eight in mode 1, nine in mode 2. [R] Figure 22; [S] p.7
        /// (nine pulses in mode 010 on all chips but the corrected Synertek one).
        /// </summary>
        [Test]
        public void ByteTakenIn_PulsesOnCb1([Values(1, 2)] int shiftMode)
        {
            MOS6522VIA via = NewChip(shiftMode);
            Receiver receiver = new Receiver(via);
            ViaRig.Get(via, ViaRig.Shift);
            ViaRig.Run(via, 200);

            Assert.That(receiver.Falling, Is.EqualTo(shiftMode == 2 ? 9 : 8), "falling edges");
            Assert.That(receiver.Bits.Count, Is.EqualTo(receiver.Falling), "rising edges");
            Assert.That(receiver.Cb1, Is.True, "high at rest");
        }

        /// <summary>
        /// Mode 7: CB2 keeps the old last bit until the first falling edge from outside, then shows bit
        /// 7. [R] Figure 28. The chip drives no clock itself.
        /// </summary>
        [Test]
        public void Mode7_FirstBitComesWithTheFirstFallingEdge()
        {
            Comparison all = new Comparison();
            MOS6522VIA via = ViaRig.NewChip();
            via.SetCb1(true);
            via.Tick();
            ViaRig.Put(via, ViaRig.Auxiliary, 0x1C);
            Receiver receiver = new Receiver(via);
            int last = -1;
            for (int data = 0; data < 256; data++)
            {
                ViaRig.Put(via, ViaRig.Shift, data);
                ViaRig.Run(via, 10);
                if (last >= 0)
                {
                    all.Same("byte {0}, before the first edge", last, receiver.Cb2 ? 1 : 0, data);
                }

                for (int number = 0; number < 8; number++)
                {
                    via.SetCb1(false);
                    ViaRig.Run(via, 3);
                    last = (data >> (7 - number)) & 1;
                    all.Same("byte {0}, bit {1}", last, receiver.Cb2 ? 1 : 0, data, number);
                    via.SetCb1(true);
                    ViaRig.Run(via, 3);
                    all.Same("byte {0}, bit {1} after the rising edge", last, receiver.Cb2 ? 1 : 0, data, number);
                }
            }

            all.Same("edges the chip made on CB1", 0, receiver.Falling);
            all.AssertAllSame(256 * 16);
        }

        /// <summary>
        /// Register 12 has CB2 only with the shift register off: "always low" does not show in mode 6,
        /// and shows as soon as mode 0 is set, also in the middle of a byte; CB1 is let go. [M] p.15,
        /// [D 19, 20].
        /// </summary>
        [Test]
        public void Mode0_GivesTheLinesBack([Range(1, 15)] int clocks)
        {
            MOS6522VIA via = NewChip(6);
            Receiver receiver = new Receiver(via);
            ViaRig.Put(via, ViaRig.Shift, 0xFF);
            ViaRig.Run(via, 40);
            ViaRig.Put(via, ViaRig.Peripheral, 0xC0);
            Assert.That(receiver.Cb2, Is.True, "the last bit, not register 12");

            via.WriteByte(ViaRig.Shift, 0xFF);
            ViaRig.Run(via, clocks);
            Assert.That(receiver.Cb2, Is.True, "a bit of the byte, not register 12");

            ViaRig.Put(via, ViaRig.Auxiliary, 0x00);
            Assert.That(receiver.Cb2, Is.False, "register 12 again");
            Assert.That(receiver.Cb1, Is.True, "CB1 let go");
        }
    }
}
