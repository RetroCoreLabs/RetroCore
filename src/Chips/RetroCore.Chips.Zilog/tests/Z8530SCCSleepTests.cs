//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Zilog.SCC;
using RetroCore.Chips.Zilog.SCC.Z8530;
using NUnit.Framework;

namespace RetroCore.Chips.Zilog.Tests
{
    /// <summary>
    /// The SCC sleeps between the clocks that do work, and does exactly what a chip clocked
    /// once per clock does.
    /// </summary>
    /// <remarks>
    /// A clock does work only when a running baud-rate generator reaches zero, or when the
    /// receive check every thousand clocks has something to look at. The scheduler asks
    /// <see cref="Z8530SCC.ClocksUntilWork"/> after each call and skips that many clocks; a
    /// register access, a received byte or an interrupt acknowledge first brings the chip up
    /// to the present with one call for the clocks it slept through.
    /// </remarks>
    [TestFixture]
    public class Z8530SCCSleepTests
    {
        // Default address-pin wiring (channelPin=0 = A0, dataCommandPin=1 = A1).
        private const uint AddrChBControl = 0;
        private const uint AddrChAControl = 1;

        private const byte WR9_MIE = 0x08;
        private const byte WR0_ResetExtStatus = 0x10;
        private const byte WR1_RxIntOnAllChars = 0x10;

        // The clock the chip has reached in RunScript, and the log it writes into.
        private long _now;
        private List<string> _log = new();

        // What a scripted step does to the chip.
        private delegate void ScriptAction(Z8530SCC chip);

        [Test]
        public void AfterReset_WithNoGeneratorRunning_HasNoWork()
        {
            Z8530SCC chip = new Z8530SCC("scc-test");
            chip.Reset();

            Assert.That(chip.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken));
        }

        [Test]
        public void RunningGenerator_AnswersTheClocksBeforeItsZeroCount()
        {
            Z8530SCC chip = new Z8530SCC("scc-test");
            chip.Reset();
            // TC = 10 -> the zero count comes on the 12th clock.
            StartGenerator(chip, AddrChAControl, 10);

            Assert.That(chip.ClocksUntilWork(), Is.EqualTo(11));
        }

        [Test]
        public void ByteWaitingInTheReceiveQueue_KeepsTheReceiveCheck()
        {
            Z8530SCC chip = new Z8530SCC("scc-test");
            chip.Reset();
            chip.QueueReceiveData(channelA: true, data: 0x41);

            // Nothing enables the receive interrupt, so the byte only waits; the check every
            // 1001 clocks still looks at it.
            Assert.That(chip.ClocksUntilWork(), Is.EqualTo(1000));
        }

        // Two generators with different periods, interrupt acknowledges, Reset Ext/Status,
        // received bytes and the receive check, all driven once clock by clock and once the
        // way the scheduler drives a sleeping chip: every interrupt edge and every register
        // read must come on the same clock with the same value.
        [Test]
        public void Sleeping_DoesExactlyWhatClockByClockDoes()
        {
            List<string> reference = RunScript(sleeping: false, out int referenceCalls);
            List<string> sleeping = RunScript(sleeping: true, out int sleepingCalls);

            Assert.That(reference.Count, Is.GreaterThan(30), "the script must keep the chip busy");
            Assert.That(sleeping, Is.EqualTo(reference));
            Assert.That(sleepingCalls, Is.LessThan(referenceCalls / 20), "the chip sleeps between events");
        }

        // A chip with nothing to do sleeps through many receive checks in one call. A byte
        // that arrives with its interrupt off is then picked up by the next check once the
        // interrupt is on, so that check must come on the same clock as clock by clock.
        [Test]
        public void Sleeping_ThroughIdleReceiveChecks_KeepsTheirClock()
        {
            List<string> reference = RunIdleThenReceive(sleeping: false);
            List<string> sleeping = RunIdleThenReceive(sleeping: true);

            Assert.That(reference, Has.Some.StartsWith("/INT on"), "the receive check must raise /INT");
            Assert.That(sleeping, Is.EqualTo(reference));
        }

        private List<string> RunIdleThenReceive(bool sleeping)
        {
            _now = 0;
            _log = new List<string>();
            Z8530SCC chip = new Z8530SCC("scc-test");
            chip.Reset();
            chip.OnInterruptChanged += asserted => _log.Add($"/INT {(asserted ? "on" : "off")} at {_now}");

            RunTo(chip, 2_537, sleeping);
            chip.QueueReceiveData(channelA: true, data: 0x5A);
            RunTo(chip, 2_600, sleeping);
            WriteReg(chip, AddrChAControl, 9, WR9_MIE);
            WriteReg(chip, AddrChAControl, 1, WR1_RxIntOnAllChars);
            RunTo(chip, 5_000, sleeping);
            _log.Add($"RR3 {chip.PeekIndirectRegister(0, 3):X2} at {_now}");
            return _log;
        }

        private List<string> RunScript(bool sleeping, out int calls)
        {
            _now = 0;
            _log = new List<string>();
            Z8530SCC chip = new Z8530SCC("scc-test");
            chip.Reset();
            chip.OnInterruptChanged += asserted => _log.Add($"/INT {(asserted ? "on" : "off")} at {_now}");

            WriteReg(chip, AddrChAControl, 9, WR9_MIE);
            StartGenerator(chip, AddrChAControl, 100);   // zero count every 102 clocks
            StartGenerator(chip, AddrChBControl, 37);    // every 39 clocks

            // Each step runs at its clock, after the chip has been brought up to it.
            long[] at = { 250, 400, 900, 1300, 1310, 2600, 3000, 4200, 6100, 6105, 9000, 12000 };
            ScriptAction[] actions =
            {
                c => Acknowledge(c),
                c => c.WriteByte(AddrChAControl, WR0_ResetExtStatus),
                c => { WriteReg(c, AddrChAControl, 1, (byte)Z8530InterruptModeBits.ExternalInterruptEnable | WR1_RxIntOnAllChars); c.QueueReceiveData(true, 0x55); },
                c => Acknowledge(c),
                c => c.QueueReceiveData(false, 0x66),
                c => { _log.Add($"RR8A {ReadReg(c, AddrChAControl, 8):X2} at {_now}"); Acknowledge(c); },
                c => { WriteReg(c, AddrChBControl, 14, 0); Acknowledge(c); },
                c => { WriteReg(c, AddrChAControl, 9, 0); c.QueueReceiveData(true, 0x77); },
                c => { WriteReg(c, AddrChAControl, 9, WR9_MIE); },
                c => Acknowledge(c),
                c => { _log.Add($"RR8A {ReadReg(c, AddrChAControl, 8):X2} at {_now}"); Acknowledge(c); },
                c => Acknowledge(c),
            };

            calls = 0;
            for (int i = 0; i < at.Length; i++)
            {
                calls += RunTo(chip, at[i], sleeping);
                actions[i](chip);
                _log.Add($"RR3 {chip.PeekIndirectRegister(0, 3):X2} RR0A {chip.PeekIndirectRegister(0, 0):X2} RR0B {chip.PeekIndirectRegister(1, 0):X2} at {_now}");
            }
            calls += RunTo(chip, 15000, sleeping);
            _log.Add($"rises {chip.IrqRiseTotalCount} falls {chip.IrqFallTotalCount} already {chip.DiagCheckIrqAlreadyAssertedCount}");
            return _log;
        }

        // Brings the chip to clock target: one Tick per clock, or calls as long as the chip
        // says it can sleep, the last one cut short at the target the way a wake cuts a sleep.
        private int RunTo(Z8530SCC chip, long target, bool sleeping)
        {
            int calls = 0;
            while (_now < target)
            {
                long run = 1;
                if (sleeping)
                {
                    long idle = chip.ClocksUntilWork();
                    run = idle >= target - _now ? target - _now : idle + 1;
                }
                _now += run;
                if (sleeping)
                {
                    chip.Clock(new SchedulerTick(0, _now, run));
                }
                else
                {
                    chip.Tick();
                }
                calls++;
            }
            return calls;
        }

        private void Acknowledge(Z8530SCC chip)
        {
            chip.InterruptAck(0);
        }

        // Runs a channel's baud-rate generator with the zero-count interrupt on.
        private static void StartGenerator(Z8530SCC chip, uint controlAddr, byte timeConstant)
        {
            WriteReg(chip, controlAddr, 12, timeConstant);
            WriteReg(chip, controlAddr, 13, 0x00);
            WriteReg(chip, controlAddr, 14, (byte)Z8530GeneratorBits.BaudRateGeneratorEnable);
            WriteReg(chip, controlAddr, 15, (byte)Z8530ExternalEnableBits.ZeroCount);
            WriteReg(chip, controlAddr, 1, (byte)Z8530InterruptModeBits.ExternalInterruptEnable);
        }

        private static void PointAt(Z8530SCC chip, uint controlAddr, byte regIndex)
        {
            byte wr0 = (byte)(regIndex & 0x07);
            if (regIndex >= 8)
            {
                wr0 |= (1 << 3);
            }
            chip.WriteByte(controlAddr, wr0);
        }

        private static void WriteReg(Z8530SCC chip, uint controlAddr, byte regIndex, byte value)
        {
            PointAt(chip, controlAddr, regIndex);
            chip.WriteByte(controlAddr, value);
        }

        private static byte ReadReg(Z8530SCC chip, uint controlAddr, byte regIndex)
        {
            PointAt(chip, controlAddr, regIndex);
            return chip.ReadByte(controlAddr);
        }
    }
}
