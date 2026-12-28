//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// Phase D2 verification of the C128's 2 MHz "turbo" (FAST) mode.
    /// </summary>
    /// <remarks>
    /// In native C128 mode the 8502 runs at ~1 MHz normally and at ~2 MHz when bit 0
    /// of the VIC-IIe <c>$D030</c> register is set. Only the CPU speeds up — the
    /// φ2-clocked chips (SID / CIA timers / VDC / VIC) keep their 1 MHz cadence, which
    /// the machine models with two accesses of the 8502 in one tick of the device scheduler.
    ///
    /// These tests need NO ROM images: they drive a deterministic NOP sled placed in
    /// low RAM (plain RAM, never ROM-banked) and count scheduler ticks.
    ///
    /// At 2 MHz the 8502 gets 121 clocks in a raster line of 63, not 126: in the five clocks in which the VIC
    /// refreshes the memory it has one access, not two. Source: the timing-change0 program of the
    /// public C128 test collection, whose loops of 121 clocks stand still against the beam. These tests
    /// asked for exactly two to one before 2026-12-27.
    /// </remarks>
    [TestFixture]
    public class C128TurboTests
    {
        // VIC-IIe system-control register: bit 0 = FAST (2 MHz).
        private const uint D030 = 0xD030;

        // NOP opcode ($EA, 2 cycles) — used to build a deterministic execution sled.
        private const byte Nop = 0xEA;

        private const int ClocksPerLine = 63;
        private const int FastCyclesPerLine = (2 * ClocksPerLine) - RefreshClocks;
        private const int RefreshClocks = 5;

        // A patch of low RAM that is always plain RAM (never ROM-banked), safe to run.
        private const ushort ProgramBase = 0x1000;

        /// <summary>
        /// Writing <c>$D030</c> bit 0 toggles FAST mode, and reads of <c>$D030</c>
        /// reflect bit 0 (bits 2-7 float high on a real VIC-IIe, so the read is masked
        /// with <c>$FC</c>).
        /// </summary>
        [Test]
        public void D030_Bit0_TogglesFastAndReadsBack()
        {
            C128Machine c128 = new C128Machine();

            // Power-on: slow.
            Assert.That(c128.Fast, Is.False, "C128 should boot at 1 MHz (FAST clear).");

            // Set FAST.
            c128.Poke(D030, 0x01);
            Assert.That(c128.Fast, Is.True, "Writing $D030 bit 0 must set FAST mode.");
            // Read-back: bit 0 set; bits 2-7 read as 1 (VIC-IIe open-bus high mask).
            Assert.That((byte)(c128.Peek(D030) & 0x01), Is.EqualTo(0x01),
                "Read of $D030 must reflect the FAST bit.");

            // Clear FAST.
            c128.Poke(D030, 0x00);
            Assert.That(c128.Fast, Is.False, "Clearing $D030 bit 0 must clear FAST mode.");
            Assert.That((byte)(c128.Peek(D030) & 0x01), Is.EqualTo(0x00),
                "Read of $D030 must reflect the cleared FAST bit.");
        }

        /// <summary>
        /// The effective CPU clock doubles in FAST mode (so the host paces twice as
        /// many instructions per wall-second), and returns to the PAL φ2 rate when
        /// FAST is cleared.
        /// </summary>
        [Test]
        public void D030_Fast_DoublesTheCpuClock()
        {
            C128Machine c128 = new C128Machine();

            float slowClock = c128.Cpu.ClockSpeed;
            Assert.That(slowClock, Is.GreaterThan(0.0f), "Slow-mode clock should be the PAL φ2 rate.");

            c128.Poke(D030, 0x01);
            float fastClock = c128.Cpu.ClockSpeed;

            Assert.That(fastClock, Is.EqualTo(slowClock * 2.0f).Within(1.0f),
                "FAST mode must double the CPU throttle clock (≈2 MHz on PAL).");

            c128.Poke(D030, 0x00);
            Assert.That(c128.Cpu.ClockSpeed, Is.EqualTo(slowClock).Within(1.0f),
                "Clearing FAST must restore the 1 MHz φ2 clock.");
        }

        /// <summary>
        /// Bus records and the CPU trace carry machine time. In FAST mode the CPU makes two cycles in
        /// one of the bus clock, and stamping those cycles made every time in the bus windows and
        /// commands read twice as long.
        /// </summary>
        /// <param name="fast">Whether FAST mode is on.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void TraceTimes_AreMachineTime_InBothSpeeds(bool fast)
        {
            C128Machine c128 = NopSledMachine(fast);
            long startNs = c128.DeviceScheduler!.CurrentTime.Nanoseconds;
            ulong start = c128.DebugBuses.Clock!();
            long startCycles = c128.Cpu.TotalCycles;

            c128.Run(100);

            double seconds = (c128.DeviceScheduler.CurrentTime.Nanoseconds - startNs) / 1e9;
            Assert.That((c128.DebugBuses.Clock() - start) / c128.CpuClockHz, Is.EqualTo(seconds).Within(1.5 / c128.CpuClockHz));
            Assert.That(c128.Cpu.TotalCycles - startCycles, Is.EqualTo(200), "precondition: 100 NOPs of two cycles");
            Assert.That(c128.DebugBuses.Clock() - start, Is.EqualTo(fast ? 200UL * ClocksPerLine / FastCyclesPerLine : 200UL).Within(fast ? (ulong)RefreshClocks / 2 : 1UL),
                "at 2 MHz the run may take in up to five refresh clocks more or less than its share, each worth half a tick");
            Assert.That(c128.Cpu.TraceClock, Is.Not.Null, "the CPU trace takes the same time");
        }

        /// <summary>
        /// The device scheduler (and therefore every φ2-clocked chip) advances at the
        /// full CPU-cycle rate in slow mode but at about HALF the CPU-cycle rate (63 to 121) in FAST
        /// mode — i.e. the chips do NOT speed up when the 8502 doubles. This is the
        /// exact timing invariant that keeps SID / CIA timers / VDC at the same
        /// real-time cadence regardless of CPU speed. It is proved per-run against the
        /// CPU's own cycle counter, so it is immune to how many badline / IRQ cycles a
        /// placeholder-ROM run happens to take.
        /// </summary>
        [Test]
        public void Fast_HalvesSchedulerTicks_ChipsDoNotSpeedUp()
        {
            const int InstructionBudget = 5000;

            int slowTicks = RunNopSledAndCountTicks(fast: false, instructions: InstructionBudget,
                out long slowCycles);
            int fastTicks = RunNopSledAndCountTicks(fast: true, instructions: InstructionBudget,
                out long fastCycles);

            Assert.That(slowTicks, Is.GreaterThan(0));
            Assert.That(fastTicks, Is.GreaterThan(0));

            // SLOW: one scheduler tick per CPU cycle (today's exact behaviour).
            Assert.That((long)slowTicks, Is.EqualTo(slowCycles),
                $"Slow mode must tick chips once per CPU cycle. slowTicks={slowTicks}, slowCycles={slowCycles}");

            // FAST: 63 scheduler ticks per 121 CPU cycles (chips stay at 1 MHz). The run ends inside a
            // line, with up to five refresh clocks more or less than its share, each worth half a tick.
            long expectedFastTicks = fastCycles * ClocksPerLine / FastCyclesPerLine;
            Assert.That((long)fastTicks, Is.EqualTo(expectedFastTicks).Within((RefreshClocks / 2) + 1),
                $"Fast mode must tick chips 63 times per 121 CPU cycles (chips do NOT speed up). "
                + $"fastTicks={fastTicks}, fastCycles={fastCycles}, expected≈{expectedFastTicks}");
        }

        // A machine about to run a sled of NOPs, with nothing that steals cycles, not held to real time.
        private static C128Machine NopSledMachine(bool fast)
        {
            C128Machine c128 = new C128Machine();

            // Lay down a NOP sled that wraps with a JMP back to the start, so execution
            // never wanders out of plain RAM no matter how many instructions we run.
            for (int i = 0; i < 0x100; i++)
            {
                c128.Poke((uint)(ProgramBase + i), Nop);
            }
            // JMP $1000 at $10FD: 4C 00 10.
            c128.Poke(ProgramBase + 0xFD, 0x4C);
            c128.Poke(ProgramBase + 0xFE, 0x00);
            c128.Poke(ProgramBase + 0xFF, 0x10);

            // Disable real-time throttling so the test runs instantly and the tick
            // count is purely a function of the FAST/slow tick-rate model.
            c128.Cpu.TurboMode = true;

            // Blank the VIC (DEN = 0 via $D011 bit 4) so it never asserts BA / steals
            // CPU cycles on a Bad Line. That makes the slow run free of RDY stalls, so
            // scheduler ticks == CPU cycles == TotalCycles, giving a clean, deterministic
            // comparison of the FAST/slow tick-rate model that is not perturbed by
            // badline timing. (FAST already suppresses badline stalls.)
            c128.Poke(0xD011, 0x00);

            // Construction left a pending RESET on the CPU. The FIRST ExecuteOne just
            // services the reset (loads PC from the reset vector — it does NOT execute
            // an opcode, so it cannot crash on placeholder ROM). Run exactly one step to
            // consume it, THEN point the CPU at our NOP sled. (Running more than one
            // would execute placeholder $00 bytes and could jam the CPU.)
            c128.Run(1);
            c128.Cpu.Registers.State.PC = ProgramBase;

            if (fast)
            {
                c128.Poke(D030, 0x01);
                Assert.That(c128.Fast, Is.True);
            }
            return c128;
        }

        /// <summary>
        /// Builds a NOP sled in low RAM, points the CPU at it, optionally enables FAST,
        /// runs a fixed instruction budget with throttling disabled (TurboMode) and
        /// returns how many device-scheduler ticks elapsed.
        /// </summary>
        /// <param name="fast">Whether to set the VIC-IIe $D030 FAST bit first.</param>
        /// <param name="instructions">Number of instructions to execute.</param>
        /// <param name="cycles">Out: the number of CPU cycles consumed during the timed run.</param>
        /// <returns>The number of scheduler ticks that elapsed during the run.</returns>
        private static int RunNopSledAndCountTicks(bool fast, int instructions, out long cycles)
        {
            C128Machine c128 = NopSledMachine(fast);

            long startTick = c128.DeviceScheduler!.CurrentTick;
            long startCycles = c128.Cpu.TotalCycles;
            c128.Run(instructions);
            long endTick = c128.DeviceScheduler!.CurrentTick;
            cycles = c128.Cpu.TotalCycles - startCycles;

            return (int)(endTick - startTick);
        }
    }
}
