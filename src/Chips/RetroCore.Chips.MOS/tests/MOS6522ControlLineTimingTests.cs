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
    /// CA2 and CB2 of the 6522 as outputs, in time: how wide the pulse is, how long the handshake line
    /// stays low, and what raises it.
    /// </summary>
    /// <remarks>
    /// Sources: [R] Handshake Control, Figures 9, 10 and 11; [M] Peripheral Control Register. A mode
    /// number is the value of register 12 bits 3-1 (CA2) or 7-5 (CB2): 4 handshake, 5 pulse. The marks
    /// are explained at <see cref="ViaRig"/>.
    /// </remarks>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public sealed class MOS6522ControlLineTimingTests
    {
        private const int Handshake = 4;
        private const int Pulse = 5;

        private static int Control(bool isPortB, int mode, bool isRising)
        {
            return isPortB ? (mode << 5) | (isRising ? 0x10 : 0) : (mode << 1) | (isRising ? 0x01 : 0);
        }

        private static void Line1(MOS6522VIA via, bool isPortB, bool level)
        {
            if (isPortB)
            {
                via.SetCb1(level);
            }
            else
            {
                via.SetCa1(level);
            }
        }

        /// <summary>
        /// Pulse mode: the line is low for one clock. The notices of going low and going high come one
        /// clock apart, for a write of either port and a read of port A. [R] Figure 11 (mode 101), "low
        /// for one cycle"; Handshake Control.
        /// </summary>
        /// <param name="isPortB">
        /// CB2 or CA2.
        /// </param>
        /// <param name="isWrite">
        /// Write or read of the port.
        /// </param>
        [TestCase(false, true)]
        [TestCase(false, false)]
        [TestCase(true, true)]
        public void Pulse_IsOneClockWide(bool isPortB, bool isWrite)
        {
            MOS6522VIA via = ViaRig.NewChip();
            ViaRig.Put(via, ViaRig.Peripheral, Control(isPortB, Pulse, false));
            ViaRig.Run(via, 3);
            int clock = 0;
            int lowIn = -1;
            int highIn = -1;
            int notices = 0;
            void Note(bool level)
            {
                notices++;
                if (level)
                {
                    highIn = clock;
                }
                else
                {
                    lowIn = clock;
                }
            }

            if (isPortB)
            {
                via.OnCb2Output += Note;
            }
            else
            {
                via.OnCa2Output += Note;
            }

            uint port = isPortB ? ViaRig.PortB : ViaRig.PortA;
            if (isWrite)
            {
                via.WriteByte(port, 0x5A);
            }
            else
            {
                via.ReadByte(port);
            }

            for (clock = 1; clock < 20; clock++)
            {
                via.Tick();
            }

            Assert.That(notices, Is.EqualTo(2), "one low and one high");
            Assert.That(lowIn, Is.InRange(0, 1), "low in the clock after the access at the latest");
            Assert.That(highIn - lowIn, Is.EqualTo(1), "clocks from low to high");
        }

        /// <summary>
        /// Pulse mode, one access every four clocks: one whole pulse for each. [R] Figure 11.
        /// </summary>
        [Test]
        public void Pulse_ComesForEachAccess([Values] bool isPortB)
        {
            Comparison all = new Comparison();
            MOS6522VIA via = ViaRig.NewChip();
            ViaRig.Put(via, ViaRig.Peripheral, Control(isPortB, Pulse, false));
            int low = 0;
            int high = 0;
            void Note(bool level)
            {
                low += level ? 0 : 1;
                high += level ? 1 : 0;
            }

            if (isPortB)
            {
                via.OnCb2Output += Note;
            }
            else
            {
                via.OnCa2Output += Note;
            }

            for (int number = 1; number <= 50; number++)
            {
                via.WriteByte(isPortB ? ViaRig.PortB : ViaRig.PortA, 0x5A); // the same byte each time
                ViaRig.Run(via, 4);
                all.Same("low after access {0}", number, low, number);
                all.Same("high after access {0}", number, high, number);
            }

            all.AssertAllSame(100);
        }

        /// <summary>
        /// Handshake mode: the line stays low as long as no active edge comes, whatever else is done to
        /// the chip in the meantime; the active edge raises it at once; it falls only with a new access.
        /// [R] Handshake Control, Figures 9 and 10.
        /// </summary>
        [Test]
        public void Handshake_StaysLowUntilTheActiveEdge([Values] bool isPortB, [Values] bool isRising)
        {
            Comparison all = new Comparison();
            uint port = isPortB ? ViaRig.PortB : ViaRig.PortA;
            int control = Control(isPortB, Handshake, isRising);
            MOS6522VIA via = ViaRig.NewChip();
            ViaRig.Put(via, ViaRig.Peripheral, control);
            Line1(via, isPortB, !isRising);
            via.Tick();
            bool level = true;
            if (isPortB)
            {
                via.OnCb2Output += now => level = now;
            }
            else
            {
                via.OnCa2Output += now => level = now;
            }

            for (int turn = 0; turn < 3; turn++)
            {
                ViaRig.Put(via, port, turn);
                ViaRig.Run(via, 1);
                all.Same("turn {0}, low after the write", 0, level ? 1 : 0, turn);
                for (uint register = 2; register < 16; register++)
                {
                    // Registers 10 to 12 are read only here: they give the line another master or mode.
                    if (register < ViaRig.Shift || register > ViaRig.Peripheral)
                    {
                        ViaRig.Put(via, register, 0x01);
                    }

                    ViaRig.Get(via, register);
                    all.Same("turn {0}, still low after register {1}", 0, level ? 1 : 0, turn, (int)register);
                }

                ViaRig.Run(via, 1000);
                all.Same("turn {0}, still low after 1000 clocks", 0, level ? 1 : 0, turn);
                Line1(via, isPortB, isRising);
                via.Tick();
                all.Same("turn {0}, high after the active edge", 1, level ? 1 : 0, turn);
                Line1(via, isPortB, !isRising);
                via.Tick();
                Line1(via, isPortB, isRising);
                via.Tick();
                Line1(via, isPortB, !isRising);
                ViaRig.Run(via, 20);
                all.Same("turn {0}, high without a new access", 1, level ? 1 : 0, turn);
            }

            all.AssertAllSame(3 * 18);
        }

        /// <summary>
        /// The handshakes of both ports run side by side without touching each other: every order of a
        /// write of either port and an active edge on either line. [R] Handshake Control.
        /// </summary>
        [Test]
        public void Handshake_BothPortsAreIndependent()
        {
            Comparison all = new Comparison();
            for (int order = 0; order < 4096; order++)
            {
                MOS6522VIA via = ViaRig.NewChip();
                ViaRig.Put(via, ViaRig.Peripheral, 0x99); // both in handshake mode, rising edges
                via.SetCa1(false);
                via.SetCb1(false);
                bool ca2 = true;
                bool cb2 = true;
                via.OnCa2Output += level => ca2 = level;
                via.OnCb2Output += level => cb2 = level;
                int expectedA = 1;
                int expectedB = 1;
                for (int step = 0; step < 6; step++)
                {
                    switch ((order >> (2 * step)) & 3)
                    {
                        case 0:
                            ViaRig.Put(via, ViaRig.PortA, step);
                            expectedA = 0;
                            break;
                        case 1:
                            ViaRig.Put(via, ViaRig.PortB, step);
                            expectedB = 0;
                            break;
                        case 2:
                            via.SetCa1(true);
                            via.Tick();
                            via.SetCa1(false);
                            via.Tick();
                            expectedA = 1;
                            break;
                        default:
                            via.SetCb1(true);
                            via.Tick();
                            via.SetCb1(false);
                            via.Tick();
                            expectedB = 1;
                            break;
                    }

                    via.Tick();
                    all.Same("order {0}, step {1}, CA2", expectedA, ca2 ? 1 : 0, order, step);
                    all.Same("order {0}, step {1}, CB2", expectedB, cb2 ? 1 : 0, order, step);
                }
            }

            all.AssertAllSame(4096 * 12);
        }

        /// <summary>
        /// The new byte is in the output register when the line falls, also when the notice comes in a
        /// later clock: a printer strobe or data-ready line must find it there. [R] Handshake Control,
        /// timing table ("peripheral data valid to CA2/CB2 negative transition", not negative).
        /// </summary>
        [Test]
        public void NewByte_IsThereWhenTheLineFalls([Values] bool isPortB, [Values(Handshake, Pulse)] int mode)
        {
            Comparison all = new Comparison();
            MOS6522VIA via = ViaRig.NewChip();
            ViaRig.Put(via, isPortB ? ViaRig.DirectionB : ViaRig.DirectionA, 0xFF);
            ViaRig.Put(via, ViaRig.Peripheral, Control(isPortB, mode, false));
            int value = 0;
            void Note(bool level)
            {
                if (!level)
                {
                    all.Same("byte {0}", value, isPortB ? via.PortBOutputRegister : via.PortAOutputRegister, value);
                }
            }

            if (isPortB)
            {
                via.OnCb2Output += Note;
            }
            else
            {
                via.OnCa2Output += Note;
            }

            for (value = 0; value < 256; value++)
            {
                Line1(via, isPortB, true);
                ViaRig.Put(via, isPortB ? ViaRig.PortB : ViaRig.PortA, value);
                ViaRig.Run(via, 3);
                Line1(via, isPortB, false);
                via.Tick();
            }

            all.AssertAllSame(256);
        }
    }
}
