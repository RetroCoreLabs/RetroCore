//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.MOS.VIA.MOS6522;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// What boards rely on when they are connected to the 6522: the order of the notices of one
    /// access, calls back into the chip from inside a notice, and the members that stand for whole
    /// bytes or single bits of the shift register.
    /// </summary>
    /// <remarks>
    /// These members are RetroCore's own. No data sheet describes them; the expected values are the
    /// written description of the interface.
    /// </remarks>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public sealed class MOS6522ConnectionTests
    {
        private static List<string> Listen(MOS6522VIA via)
        {
            List<string> notices = new List<string>();
            via.OnPortAOutput += (data, mask) => notices.Add("A output");
            via.OnPortAWrite += (data, mask) => notices.Add("A written");
            via.OnPortARead += value => notices.Add("A read");
            via.OnPortBOutput += (data, mask) => notices.Add("B output");
            via.OnPortBDirection += (data, mask) => notices.Add("B direction " + data.ToString("X2") + "/" + mask.ToString("X2"));
            via.OnPortBRead += value => notices.Add("B read");
            via.OnCa2Output += level => notices.Add(level ? "CA2 high" : "CA2 low");
            via.OnCb2Output += level => notices.Add(level ? "CB2 high" : "CB2 low");
            via.OnInterruptChanged += isActive => notices.Add(isActive ? "IRQ on" : "IRQ off");
            return notices;
        }

        /// <summary>
        /// The interrupt notice is the last one of an access, and comes in the access itself.
        /// </summary>
        [Test]
        public void InterruptNotice_IsTheLastOfAnAccess([Values] bool isPortB, [Values] bool isWrite)
        {
            MOS6522VIA via = ViaRig.NewChip();
            ViaRig.Put(via, ViaRig.Enables, 0xFF);
            ViaRig.Put(via, ViaRig.Peripheral, 0x88); // both in handshake mode
            via.TriggerIrq(isPortB ? IrqFlags.CB1 : IrqFlags.CA1);
            via.Tick();
            List<string> notices = Listen(via);

            if (isWrite)
            {
                via.WriteByte(isPortB ? ViaRig.PortB : ViaRig.PortA, 0x5A);
            }
            else
            {
                via.ReadByte(isPortB ? ViaRig.PortB : ViaRig.PortA);
            }

            Assert.That(notices.Count, Is.GreaterThanOrEqualTo(2), "a port notice and the interrupt notice");
            Assert.That(notices[notices.Count - 1], Is.EqualTo("IRQ off"));
        }

        /// <summary>
        /// A write of register 2 is told with the output register and the new direction; a write of
        /// register 3 gives no notice.
        /// </summary>
        [Test]
        public void DirectionWrites_PortBIsTold_PortAIsNot()
        {
            MOS6522VIA via = ViaRig.NewChip();
            ViaRig.Put(via, ViaRig.PortB, 0xA7);
            List<string> notices = Listen(via);

            via.WriteByte(ViaRig.DirectionB, 0x3C);
            via.WriteByte(ViaRig.DirectionA, 0x3C);

            Assert.That(notices, Is.EqualTo(new string[] { "B direction A7/3C" }));
        }


        /// <summary>
        /// Calls back into the chip from inside a notice act as they do outside: the pins set in a port
        /// notice are read by the next read, a line moved there sets its flag, and the interrupt that
        /// follows from it is told.
        /// </summary>
        [Test]
        public void CallsFromInsideANotice_Work()
        {
            MOS6522VIA via = ViaRig.NewChip();
            via.SetCa2Input(true);
            via.Tick();
            ViaRig.Put(via, ViaRig.Enables, 0x80 | ViaRig.FlagCa2);
            bool isActive = false;
            via.OnInterruptChanged += level => isActive = level;
            byte seen = 0;
            via.OnPortBOutput += (data, mask) =>
            {
                seen = via.PortBOutputRegister;
                via.SetPortAInput((byte)~data);
                via.SetCa2Input(false);
            };

            via.WriteByte(ViaRig.PortB, 0x35);
            via.Tick();

            Assert.That(seen, Is.EqualTo((byte)0x35), "the new byte is in the register at the notice");
            Assert.That(ViaRig.Flag(via, ViaRig.FlagCa2), Is.EqualTo(1), "flag of the line moved in the notice");
            Assert.That(isActive, Is.True, "interrupt");
            Assert.That(via.ReadByte(ViaRig.PortAPlain), Is.EqualTo((byte)0xCA), "pins set in the notice");
        }

        /// <summary>
        /// Every real access of every register counts one; a look counts none.
        /// </summary>
        [Test]
        public void AccessCount_CountsReadsAndWrites()
        {
            Comparison all = new Comparison();
            MOS6522VIA via = ViaRig.NewChip();
            for (uint register = 0; register < 16; register++)
            {
                ulong before = via.AccessCount;
                via.PeekByte(register);
                all.Same("register {0}, look", 0, (int)(via.AccessCount - before), (int)register);
                via.ReadByte(register);
                all.Same("register {0}, read", 1, (int)(via.AccessCount - before), (int)register);
                via.WriteByte(register, 0x00);
                all.Same("register {0}, write", 2, (int)(via.AccessCount - before), (int)register);
                via.Tick();
                all.Same("register {0}, clock", 2, (int)(via.AccessCount - before), (int)register);
            }

            all.AssertAllSame(64);
        }

        /// <summary>
        /// Asking for the interrupt output tells its level and clears nothing.
        /// </summary>
        [Test]
        public void InterruptAck_ClearsNothing([Values((byte)0x00, (byte)0xFF)] byte value)
        {
            MOS6522VIA via = ViaRig.NewChip();
            Assert.That(via.InterruptAck(value), Is.False, "nothing is set");
            via.TriggerIrq(IrqFlags.AllSources);
            via.Tick();
            Assert.That(via.InterruptAck(value), Is.False, "nothing is enabled");
            ViaRig.Put(via, ViaRig.Enables, 0x82);

            Assert.That(via.InterruptAck(value), Is.True);
            Assert.That(via.InterruptAck(value), Is.True, "asked again");
            Assert.That(via.PeekByte(ViaRig.Flags), Is.EqualTo((byte)0xFF));
        }


        /// <summary>
        /// PB7 as an output without the timer output: the output bit, whatever the outside does.
        /// </summary>
        [Test]
        public void PortBPin7_AsAnOutput_IsTheOutputBit([Values] bool output, [Values] bool pin)
        {
            MOS6522VIA via = ViaRig.NewChip();
            via.SetPortBInput(pin ? (byte)0x80 : (byte)0x7F);
            ViaRig.Put(via, ViaRig.PortB, output ? 0x80 : 0x7F);
            ViaRig.Put(via, ViaRig.DirectionB, 0x80);

            Assert.That(via.PortBPin7, Is.EqualTo(output));
        }

        /// <summary>
        /// A call of <see cref="MOS6522VIA.Clock"/> with several clocks does the same as that many calls
        /// of <see cref="MOS6522VIA.Tick"/>, with timers, PB7 and shift register at work.
        /// </summary>
        [Test]
        public void ClockWithManyClocks_IsTheSameAsManyTicks([Range(0, 7)] int shiftMode)
        {
            Comparison all = new Comparison();
            MOS6522VIA one = ViaRig.NewChip();
            MOS6522VIA many = ViaRig.NewChip();
            MOS6522VIA[] both = { one, many };
            for (int i = 0; i < 2; i++)
            {
                ViaRig.Put(both[i], ViaRig.Auxiliary, 0xC0 | (shiftMode << 2));
                ViaRig.StartTimer1(both[i], 23);
                both[i].Tick();
                ViaRig.StartTimer2(both[i], 0x0105);
                both[i].Tick();
                ViaRig.Put(both[i], ViaRig.Shift, 0x9B);
            }

            long now = 0;
            for (int step = 0; step < 400; step++)
            {
                int clocks = 1 + ((step * 37) % 29);
                ViaRig.Run(one, clocks);
                now += clocks;
                many.Clock(new SchedulerTick(now * 1000, now, clocks));
                for (uint register = 0; register < 16; register++)
                {
                    all.Same("step {0}, register {1}", one.PeekByte(register), many.PeekByte(register), step, (int)register);
                }

                all.Same("step {0}, PB7", one.PortBPin7 ? 1 : 0, many.PortBPin7 ? 1 : 0, step);
            }

            all.AssertAllSame(400 * 17);
        }

        /// <summary>
        /// All 16 registers looked at in every clock while timers and shift register work, in every
        /// shift mode: the chip does the same as one that is looked at only at the end. A look has no
        /// side effect: no flag, no line, no start of a transfer.
        /// </summary>
        [Test]
        public void Look_InEveryClockOfATransfer_ChangesNothing([Range(0, 7)] int shiftMode, [Values] bool isStartedByRead)
        {
            MOS6522VIA lookedAt = ViaRig.NewChip();
            MOS6522VIA leftAlone = ViaRig.NewChip();
            MOS6522VIA[] both = { lookedAt, leftAlone };
            int[] asked = new int[2];
            for (int i = 0; i < 2; i++)
            {
                int number = i;
                MOS6522VIA via = both[i];
                via.OnShiftInClock += () =>
                {
                    via.SetCb2Input((asked[number] & 1) == 0);
                    asked[number]++;
                };
                via.SetCb1(true);
                via.Tick();
                ViaRig.Put(via, ViaRig.Shift, 0x4D);
                ViaRig.Put(via, ViaRig.Auxiliary, 0x40 | (shiftMode << 2));
                ViaRig.StartTimer1(via, 9);
                via.Tick();
                ViaRig.StartTimer2(via, 0x0002);
                via.Tick();
                if (isStartedByRead)
                {
                    via.ReadByte(ViaRig.Shift);
                }
                else
                {
                    via.WriteByte(ViaRig.Shift, 0x4D);
                }

                for (int clock = 0; clock < 100; clock++)
                {
                    via.SetCb1((clock & 4) == 0);
                    via.Tick();
                    for (uint register = 0; register < 16 && i == 0; register++)
                    {
                        via.PeekByte(register);
                    }
                }
            }

            Assert.That(asked[0], Is.EqualTo(asked[1]), "bits asked for");
            for (uint register = 0; register < 16; register++)
            {
                Assert.That(lookedAt.PeekByte(register), Is.EqualTo(leftAlone.PeekByte(register)), "register " + register);
            }
        }

        // ---- Shift register side -----------------------------------------------------------


        /// <summary>
        /// The mode question is answered with yes in mode 7 only.
        /// </summary>
        [Test]
        public void SrModeIsShiftOut_OnlyInMode7([Range(0, 7)] int shiftMode)
        {
            MOS6522VIA via = ViaRig.NewChip();
            ViaRig.Put(via, ViaRig.Auxiliary, (shiftMode << 2) | 0xC3);

            Assert.That(via.SrModeIsShiftOut, Is.EqualTo(shiftMode == 7));
        }





    }
}
