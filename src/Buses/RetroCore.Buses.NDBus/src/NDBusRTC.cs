//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// RTC pacing (wall-clock vs deterministic ticks) is now a RUNTIME choice -
// NDBusRTC.WallClockPacing, set by the machine from its MachineEnvironment
// (Test => tick-based/deterministic). The old compile-time USE_REAL_20MS
// switch is gone.
//#define DEBUG_DETAIL
//#define DEBUG_DETAIL_RTC_TICK
//#define PROGRAMMABLE_CLOCK // If defined, enables functionality found in the 1166 ND-10 Clock (Not yet finished implementation. Does not work 100%)
using System;
using System.Diagnostics;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;


// ND 100 RTC Clock

// Extended with ND-10 functionality (Programmable Clock 1166)
// For more details check page 6-1-6 in "ND-06.019.01 ND-10 device programming instructions-Gandalf-OCR.PDF"

// Sintran startup:
//	Write oct 310 (dec 200) to ClearRealTimeClockCounter (IOX 011)
//
//	Write oct 062001 to WriteControlWord (IOX 013)
//		* Bit 0 = 1 => Enable interrupt on ClockPulse
//		* Bit 10-11 = 01 = SelectedFrequency = 100 uSec (1/1000 of time base)
//		* Bit 12 = 0 =>  Disable External Hold
//		* Bit 13 = 1 => Clear "Ready for Transfer" flag
//		* Bit 14 = 1 => Clear the flip/flop "external hold signal occured" 

//	This to enable 20ms timer ticks (or 20.000 uSec)


namespace RetroCore.Buses.NDBus
{
    [Chip(0,
        Name = "ND real time clock",
        Description = "Real time clock, interrupt level 13",
        Manufacturer = "Norsk Data")]
    [ChipRegisterMap(typeof(NDBusRtcRegister), RegisterWidthBytes = 2)]
    public class NDBusRTC : NDBusDeviceBase
    {
        internal enum Register
        {
            /// <summary>
            /// Return 0
            /// IOX 010
            /// </summary>
            ReadDataRegister,

            /// <summary>
            /// Clear real-time clock counter
            /// This instruction will cause the next clock pulse to occur exactly 20 ms later. If this instruction is executed repeatedly,
            /// the counter will never be incremented, and no clock pulses will occur. This may affect the execution of operator's communication on console terminal.
            ///
            /// IOX 011
            /// </summary>
            ClearRealTimeClockCounter,

            /// <summary>
            /// Read real-time clock status
            ///
            /// IOX 012
            /// </summary>
            ReadStatusRegister,

            /// <summary>
            /// Set real-time clock status
            ///
            /// IOX 013
            /// </summary>
            WriteControlWord,
        }


        /// <summary>
        /// Status Register bits (IOX 012, Read)
        /// Read by CPU to check state of the RTC.
        /// </summary>
        [Flags]
        internal enum StatusBits : ushort
        {
            /// <summary>
            /// Bit 0: Interrupt enabled for clock pulse
            /// </summary>
            InterruptEnabled = 1 << 0,
            /// <summary>
            /// Bit 2: External Hold Pulse has arrived (programmable clock/ND-10 only)
            /// </summary>
            ExternalHoldSignal = 1 << 2,
            /// <summary>
            /// Bit 3: Clock pulse has occurred (ready for transfer)
            /// </summary>
            ReadyForTransfer = 1 << 3,
        }

        /// <summary>
        /// Control Word bits (IOX 013, Write)
        /// Written by CPU to configure the RTC.
        /// </summary>
        [Flags]
        internal enum ControlBits : ushort
        {
            /// <summary>
            /// Bit 0: Enable interrupt on clock pulse
            /// </summary>
            InterruptEnable = 1 << 0,
            /// <summary>
            /// Bit 12: Enable External Hold
            /// </summary>
            ExternalHoldEnable = 1 << 12,
            /// <summary>
            /// Bit 13: Clear "Ready for Transfer" flag (and interrupt bit)
            /// </summary>
            ClearReadyForTransfer = 1 << 13,
            /// <summary>
            /// Bit 14: Clear the external hold signal flip-flop
            /// </summary>
            ClearExternalHold = 1 << 14,
            /// <summary>
            /// Bit 15: Restart the clock (Preset to N-1)
            /// </summary>
            RestartClock = 1 << 15,
        }

        /// <summary>
        /// Enum used for time base
        /// Clock time base is 10 Mhz
        /// </summary>
        internal enum SelectedFrequency
        {
            /// <summary>
            /// Stop
            /// </summary>
            Stop,
            /// <summary>
            /// 100 uSec (1/1000 of time base)
            /// </summary>
            uSec100,
            /// <summary>
            /// 10 uSec (1/100 of time base)
            /// </summary>
            uSec10,
            /// <summary>
            /// 1 usec (1/10 of time base)
            /// </summary>
            uSec1
        }

        StatusBits status;
        int rtc_counter;
        int DivisionNumberN = 0;

        ushort register1 = 0;

        SelectedFrequency selectedFrequency = SelectedFrequency.Stop;

        // Wall-clock mode polls the host Stopwatch every this many CPU ticks (fine
        // granularity so the 20 ms real-time pulse is caught promptly).
        readonly int TICKS_WALLCLOCK_POLL = 5000;
        // Deterministic tick mode fires the 20 ms pulse every this many CPU ticks -
        // the calibrated value from the old non-wall-clock build (RTC.BPUN clock
        // stability ~2620). This is the REAL 20 ms period, not a poll granularity;
        // using the tiny poll value here would fire the RTC ~40x too fast and stall
        // the SINTRAN/TPE boot.
        readonly int TICKS_DETERMINISTIC = TicksPer20Ms;

        /// <summary>
        /// Device ticks (CPU clock-outs) in 20 ms of emulated time - the deterministic RTC period
        /// above. Other cards that need emulated time (bit rates, drive timing) count in the same
        /// ticks, so this is the one place the figure lives: 10150 ticks / 20 ms = 507.5 per ms.
        /// </summary>
        internal const int TicksPer20Ms = 10150;
        // Effective reload period, mode-aware (WallClockPacing set by the machine).
        int TICKS_20ms => WallClockPacing ? TICKS_WALLCLOCK_POLL : TICKS_DETERMINISTIC;
        // On real hardware the RTC counter FREE-RUNS from power-on: it produces a "ready for
        // transfer" pulse (status bit 3) every 20 ms whether or not interrupts are enabled. The
        // boot delay/pacing loops poll bit 3 precisely because they cannot rely on interrupts.
        // The stopwatch was previously only Start()ed in Reset(), but Reset() is NOT called on the
        // normal boot/run path (only via an explicit reset/debugger command). With the stopwatch
        // stopped, ElapsedMilliseconds stays 0, the "< 20" gate in Clock() is always true, bit 3
        // never sets, and the SCSI boot loader (poll loop at 064771) spins forever. StartNew()
        // makes the RTC free-run from power-on, matching the hardware.
        Stopwatch stopwatch = Stopwatch.StartNew();

        /// <summary>The real-time period of one RTC pulse, in milliseconds.</summary>
        const long RTC_PERIOD_MS = 20;

        /// <summary>
        /// Host time (stopwatch milliseconds) at which the NEXT 20 ms pulse is due.
        ///
        /// This replaces the old "elapsed &lt; 20 then Restart()" gate, which LOST TIME. That gate
        /// fired one pulse and restarted the measuring window from the moment it fired, so if the
        /// host had actually been away for 100 ms - a busy emulator, or simply not reaching the
        /// poll, which only happens every TICKS_WALLCLOCK_POLL CPU ticks - the other 80 ms were
        /// thrown away and never made up. The clock could therefore only ever run AT or SLOWER
        /// than real time, never catch up. Measured 2026-08-03: SINTRAN was 12 minutes behind the
        /// host after a few hours, and every SINTRAN timeout built on the RTC was slow by the same
        /// drifting, load-dependent amount.
        ///
        /// Advancing the deadline by a fixed 20 ms instead (rather than restarting from "now")
        /// keeps the remainder, so a late pulse is followed by an immediately-due one until the
        /// clock has caught up. This is the standard fixed-timestep accumulator.
        /// </summary>
        long nextRtcTickMs = RTC_PERIOD_MS;

        /// <summary>
        /// How far behind real time we are willing to catch up, in milliseconds. Beyond this the
        /// debt is abandoned and the deadline is re-seeded from now.
        ///
        /// Without this, a long pause that is NOT the emulator's fault - sitting at a debugger
        /// breakpoint, the host suspending - would leave minutes of accumulated debt, and the RTC
        /// would then fire flat out until it was repaid. Catch-up is already rate-limited to one
        /// pulse per DivisionNumberN CPU ticks (Clock() fires at most once per call), so this is
        /// not an interrupt storm, but repaying ten minutes of debt still means SINTRAN's clock
        /// racing visibly for a long time.
        ///
        /// 200 ms = 10 periods, the same clamp as nd100x (src/devices/rtc/device_rtc.c, "fallen
        /// more than 10 periods behind - host stall, or a guest too slow to service 50 Hz - drop
        /// the backlog and resync"). A short stall is caught up with back-to-back pulses; a
        /// chronic one cannot queue a long burst. Was 1000 ms until 16-OCT-2026.
        /// </summary>
        const long MAX_CATCHUP_MS = 200;

        // ---- Wall-clock pacing counters (diagnostic; they never change when a pulse fires) ----
        //
        // The clock should go off 50 times per second. These count, in wall-clock pacing only,
        // what happened to every pulse that came due on the host-time schedule. Each due pulse
        // lands in exactly one of four counters, so
        //   PulsesDue = PulsesRaised + PulsesLostWhilePending + PulsesWhileInterruptOff
        //             + PulsesDroppedByCatchupLimit
        // PulsesLate and MaxLagMs describe lateness and overlap with the first three.
        //
        // Thread safety: like the other diagnostic counters on NDBus devices (for example
        // NDBusOctobus.InputIrqRaises) these are plain fields written from Clock() only, which
        // runs on the ND-100 CPU thread. GetPacingReport() may be called from any thread and
        // reads them with Interlocked.Read.

        /// <summary>Pulses that came due on the host-time schedule, including the ones skipped
        /// by the MAX_CATCHUP_MS rule.</summary>
        public long PulsesDue;

        /// <summary>Due pulses for which the level 13 interrupt was raised: interrupt enable on
        /// and this device's level 13 interrupt bit not already set.</summary>
        public long PulsesRaised;

        /// <summary>Due pulses that found this device's level 13 interrupt bit still set, that is
        /// the previous pulse had not been identified yet. The interrupt line cannot carry a
        /// second request, so the ND-100 never sees this pulse: it is lost.</summary>
        public long PulsesLostWhilePending;

        /// <summary>Due pulses that found the interrupt enable bit off (and no interrupt pending).
        /// "Ready for transfer" is still set. Normal in SINTRAN; not counted as lost.</summary>
        public long PulsesWhileInterruptOff;

        /// <summary>Pulses thrown away by the MAX_CATCHUP_MS rule: the whole 20 ms periods between
        /// the missed deadline and the moment Clock() got back to it.</summary>
        public long PulsesDroppedByCatchupLimit;

        /// <summary>Pulses that fired more than one full period (20 ms) after they were due and
        /// were still delivered (replayed) rather than dropped.</summary>
        public long PulsesLate;

        /// <summary>Largest lateness seen, in host milliseconds, between a deadline and the
        /// Clock() call that found it reached. Includes stalls that tripped MAX_CATCHUP_MS.</summary>
        public long MaxLagMs;

        /// <summary>How many times the ND-100 has restarted the clock with a control word that
        /// has bit 15 set. Each restart zeroes the counters above; this one is never zeroed.</summary>
        public long ClockRestarts;

        /// <summary>
        /// Test seam: when set, wall-clock pacing reads host time (milliseconds) from here
        /// instead of the Stopwatch. Null (the default) = the Stopwatch.
        /// </summary>
        internal Func<long>? TimeSourceMs;

        /// <summary>Host time in milliseconds for wall-clock pacing.</summary>
        long NowMs()
        {
            Func<long>? source = TimeSourceMs;
            return source != null ? source() : stopwatch.ElapsedMilliseconds;
        }

        /// <summary>Zero the wall-clock pacing counters (not <see cref="ClockRestarts"/>).</summary>
        public void ResetPacingCounters()
        {
            System.Threading.Interlocked.Exchange(ref PulsesDue, 0);
            System.Threading.Interlocked.Exchange(ref PulsesRaised, 0);
            System.Threading.Interlocked.Exchange(ref PulsesLostWhilePending, 0);
            System.Threading.Interlocked.Exchange(ref PulsesWhileInterruptOff, 0);
            System.Threading.Interlocked.Exchange(ref PulsesDroppedByCatchupLimit, 0);
            System.Threading.Interlocked.Exchange(ref PulsesLate, 0);
            System.Threading.Interlocked.Exchange(ref MaxLagMs, 0);
        }

        /// <summary>
        /// One line of text with the wall-clock pacing counters, for a debugger command, a log
        /// or a test to print. Safe to call from any thread.
        /// </summary>
        public string GetPacingReport()
        {
            if (!WallClockPacing)
                return "RTC pacing: clock ticks (one pulse per " + TICKS_DETERMINISTIC
                     + " CPU ticks); the pulse counters are kept in wall-clock pacing only";

            long due = System.Threading.Interlocked.Read(ref PulsesDue);
            long raised = System.Threading.Interlocked.Read(ref PulsesRaised);
            long lost = System.Threading.Interlocked.Read(ref PulsesLostWhilePending);
            long off = System.Threading.Interlocked.Read(ref PulsesWhileInterruptOff);
            long dropped = System.Threading.Interlocked.Read(ref PulsesDroppedByCatchupLimit);
            long late = System.Threading.Interlocked.Read(ref PulsesLate);
            long maxLag = System.Threading.Interlocked.Read(ref MaxLagMs);
            long restarts = System.Threading.Interlocked.Read(ref ClockRestarts);
            return "RTC pacing: wall clock, 50 pulses per second."
                 + (restarts == 0
                     ? " Counted since wall-clock pacing was selected (the ND-100 has not restarted the clock):"
                     : " Counted since the ND-100 restarted the clock (restart no. " + restarts + "):")
                 + " due=" + due
                 + " raised=" + raised
                 + " lostWhilePending=" + lost
                 + " whileInterruptOff=" + off
                 + " droppedByCatchupLimit=" + dropped
                 + " late(over 20 ms, still delivered)=" + late
                 + " maxLagMs=" + maxLag;
        }

        /// <summary>
        /// RTC pacing mode. TRUE (production, GUI/console): the 20 ms tick is gated
        /// on the host WALL CLOCK (Stopwatch), so SINTRAN keeps real time. FALSE
        /// (unit tests, MachineEnvironment.Test): the tick fires on a pure CPU-TICK
        /// period with NO wall-clock gate - DETERMINISTIC and fast, so headless
        /// boot/integration tests (e.g. the TPE OCTOBUS harness) reproduce
        /// bit-for-bit every run instead of racing the wall clock. Set by the
        /// machine from its MachineEnvironment. Default true = unchanged behaviour.
        ///
        /// The setter (re)seeds the division counter: DivisionNumberN starts at 0
        /// and is normally only set in Reset(), which is NOT called on the boot
        /// path. In wall-clock mode a 0 counter is harmless (the 20 ms gate holds
        /// it off), but in tick mode a 0 counter fires the RTC EVERY tick - an
        /// interrupt storm that stalls the SINTRAN/TPE boot before it prints a
        /// single character. Seeding here (the machine sets this right after
        /// construction) guarantees a sane period in both modes.
        /// </summary>
        private bool _wallClockPacing = true;
        public bool WallClockPacing
        {
            get => _wallClockPacing;
            set
            {
                _wallClockPacing = value;
                DivisionNumberN = TICKS_20ms; // mode-aware (reads _wallClockPacing)
                rtc_counter = DivisionNumberN;

                // The host-time schedule starts at the moment wall-clock pacing is selected: the
                // first pulse is due 20 ms from now. Without this a machine switched to wall-clock
                // pacing after it has been up for a while ("Config rtc wall") would find a
                // deadline far in the past and replay or drop the whole time it spent in tick
                // pacing. The pulse counters start from zero with the new schedule.
                if (value)
                    nextRtcTickMs = NowMs() + RTC_PERIOD_MS;
                ResetPacingCounters();
            }
        }

        /// <summary>
        /// Freeze the wall-clock accumulator so real host time that passes while the
        /// ND-100 thread is BLOCKED - specifically inside the synchronous ND-500
        /// microword engine run (ExecuteND500Operation -> CpuND500UCAdapter.OnActivate),
        /// which runs a whole macro program to IDLE on the ND-100's own thread - does
        /// NOT leak into SINTRAN's real-time clock. On real hardware the ND-500 runs
        /// CONCURRENTLY; its execution time never advances the ND-100 RTC for its own
        /// account, so SINTRAN's ND-500 timeout (counted in RTC pulses) is not burned
        /// by the engine's host time. Without this, a sub-second engine run makes
        /// ElapsedMilliseconds jump and the fixed-timestep catch-up in Clock() fires a
        /// BURST of pulses (up to ~50), expiring the timeout (LINKER-B01 / CAT-CAT5,
        /// 2026-09-06). No-op in deterministic (tick) mode, which has no host-time gate.
        /// Stopwatch.Stop/Start preserves accumulated elapsed time, so the accumulator
        /// stays consistent across the pause.
        /// </summary>
        public void PauseWallClock()
        {
            if (!WallClockPacing) return;
            if (stopwatch.IsRunning) stopwatch.Stop();
        }

        /// <summary>Resume the wall-clock accumulator paused by <see cref="PauseWallClock"/>.</summary>
        public void ResumeWallClock()
        {
            if (!WallClockPacing) return;
            if (!stopwatch.IsRunning) stopwatch.Start();
        }


        public NDBusRTC(byte thumbwheel, byte maxunits = 0) : base("RTC", maxunits)
        {
            switch (thumbwheel)
            {
                case 0:
                    base.NDBusAddressBase = Numeric.ParseIntValue("010");
                    base.NDBusAddressLength = 4;
                    base.IdentCode = (ushort)Numeric.ParseIntValue("01"); ;
                    base.InterruptLevel = 13; // RTC
                    break;
                case 1:
                    base.NDBusAddressBase = Numeric.ParseIntValue("014");
                    base.NDBusAddressLength = 4;
                    base.IdentCode = (ushort)Numeric.ParseIntValue("02"); ;
                    base.InterruptLevel = 13; // RTC
                    break;
                case 2:
                    base.NDBusAddressBase = Numeric.ParseIntValue("020");
                    base.NDBusAddressLength = 4;
                    base.IdentCode = (ushort)Numeric.ParseIntValue("06"); ;
                    base.InterruptLevel = 13; // RTC
                    break;

                default:
                    throw new Exception($"Unexpected thumbwheel code {thumbwheel} in {MemoryName}");
            }

            base.SetMemoryName($"RTC {Numeric.Num2Str(thumbwheel + 1, trim: true)}");
        }

        override public void Reset()
        {
            // Clear all
            status = 0;
            rtc_counter = 0;
            DivisionNumberN = TICKS_20ms;
            stopwatch.Start();
            // Re-seed the pulse deadline from wherever the (free-running) stopwatch is now,
            // otherwise a reset after the machine has been up a while leaves a deadline far in
            // the past and the RTC catches up for MAX_CATCHUP_MS before settling.
            nextRtcTickMs = NowMs() + RTC_PERIOD_MS;
        }


        // DETERMINISTIC IDLE FAST-FORWARD (task #55). Fire the RTC's next 20ms pulse in ONE step - set
        // "ready for transfer" + post the level-13 interrupt + reload the counter - so CpuND100's
        // opt-in level-0 idle path can advance directly to it instead of spinning ~DivisionNumberN
        // idle instructions. Do NOT gate on selectedFrequency: Clock() fires purely off rtc_counter/
        // DivisionNumberN and never consults selectedFrequency; SINTRAN uses the free-running default
        // and leaves selectedFrequency==Stop, so gating on it (an earlier bug) blocked EVERY
        // fast-forward (measured 44M idle entries, 0 pulses). Returns false in wall-clock mode (real
        // time must actually pass) or when the pulse interrupt is disabled (firing it would not wake
        // the interrupt-driven idle loop); the caller then falls back to normal execution.
        public bool TryDeterministicIdlePulse()
        {
            if (WallClockPacing) return false;
            if ((status & StatusBits.InterruptEnabled) == 0) return false;
            status |= StatusBits.ReadyForTransfer;
            base.SetInterruptBit(InterruptLevel);
            ClearClockTicks();
            return true;
        }

        public override void Clock()
        {
            // Count the CPU ticks, so we can generate an IRQ every 20 ms

#if DEBUG_DETAIL_RTC_TICK
			Log($"RTC TICK {rtc_counter} InterruptEnabled={(status & StatusBits.InterruptEnabled) != 0}");
#endif

            rtc_counter--;

            if (rtc_counter <= 0)
            {
                // Wall-clock pacing (production): gate the 20 ms tick on real time so
                // SINTRAN keeps wall-clock. In tick mode (unit tests) this gate is
                // skipped entirely, so the tick fires every DivisionNumberN CPU ticks -
                // deterministic, no host-timing dependency (see WallClockPacing).
                if (WallClockPacing)
                {
                    // Defensive: guarantee the wall-clock is running even if this instance was
                    // constructed through a path that left it stopped. Without this, ElapsedMilliseconds
                    // stays 0 and bit 3 never sets (the SCSI-boot hang).
                    if (!stopwatch.IsRunning)
                        stopwatch.Start();

                    // Not due yet - re-arm the CPU-tick poll and come back later.
                    long nowMs = NowMs();
                    if (nowMs < nextRtcTickMs)
                    {
                        rtc_counter = DivisionNumberN;
                        return;
                    }

                    // Due. How late is this Clock() call for the deadline it found reached?
                    long lagMs = nowMs - nextRtcTickMs;
                    if (lagMs > MaxLagMs)
                        MaxLagMs = lagMs;

                    // If we are so far behind that the gap cannot be honest emulator lag
                    // (debugger break, host suspend), abandon the debt rather than replay it.
                    if (lagMs > MAX_CATCHUP_MS)
                    {
                        // Pulses were due at the deadline and every 20 ms after it up to now.
                        // The newest of them fires below; the lagMs / 20 older ones are dropped.
                        long skipped = lagMs / RTC_PERIOD_MS;
                        PulsesDue += skipped;
                        PulsesDroppedByCatchupLimit += skipped;
                        nextRtcTickMs = nowMs;
                    }
                    else if (lagMs > RTC_PERIOD_MS)
                    {
                        // More than one full period late, and still delivered (replayed).
                        PulsesLate++;
                    }

                    // Sort this pulse BEFORE the interrupt bit is touched below. "Pending" is the
                    // same test IDENT() uses: this device's own bit for its interrupt level is
                    // still set, so the previous pulse has not been identified yet.
                    PulsesDue++;
                    if (base.InterruptBits.BIT((ushort)InterruptLevel))
                        PulsesLostWhilePending++;
                    else if ((status & StatusBits.InterruptEnabled) == 0)
                        PulsesWhileInterruptOff++;
                    else
                        PulsesRaised++;
                }

                status |= StatusBits.ReadyForTransfer;
                if ((status & StatusBits.InterruptEnabled) != 0)
                {
#if DEBUG_DETAIL
					Log($"RTC INTERRUPT");
#endif
                    base.SetInterruptBit(InterruptLevel);
                }

                // Wall-clock mode: the pulse train FREE-RUNS. Move the deadline on by exactly one
                // period, here and only here, where the pulse fired. NOT "restart from now" - that
                // discarded however much the pulse was late by, so the clock could never make up
                // lost time. Adding a fixed 20 ms keeps the remainder, so a late pulse leaves the
                // next one already due and SINTRAN catches back up (fixed-timestep accumulator).
                // The IOX 011 clear-counter write, the restart bit and IDENT do NOT touch the
                // deadline (see ClearClockTicks); same rule as nd100x rtc_tick/rtc_clear_clock_ticks.
                if (WallClockPacing)
                    nextRtcTickMs += RTC_PERIOD_MS;

                ClearClockTicks();
            }
            base.Clock();
        }


        /// <summary>
        /// Reload the CPU-tick countdown and nothing else. The host-time deadline of the next
        /// pulse is NOT touched - see <see cref="IDENT"/> for why that matters.
        /// </summary>
        void ReloadTickCounter()
        {
            // Never reload a 0/negative period (would fire every tick in tick mode).
            if (DivisionNumberN <= 0)
                DivisionNumberN = TICKS_20ms;
            rtc_counter = DivisionNumberN;
        }

        /// <summary>
        /// Reload the CPU-tick countdown. Called when a pulse has fired, on the IOX 011
        /// clear-counter write and on the control-word restart bit.
        ///
        /// Wall-clock mode: deliberately does NOT touch nextRtcTickMs. Until 16-OCT-2026 this
        /// method moved the deadline on by 20 ms, so a guest that writes IOX 011 after every
        /// pulse (not SINTRAN, whose ENT13 only does CALL ID13 + IOX 13, MP-P2-2.NPL 070775;
        /// but NORD TSS and stand-alone programs do) paid 20 ms PLUS its own service latency per
        /// period and ran slow. nd100x measured 9.5 Hz instead of 50 Hz on a debugger-loaded TSS
        /// boot before it made the same change (nd100x commit b6a11be, 27-JUL-2026). The pulse
        /// train free-runs in Clock() instead. This knowingly deviates from the documented
        /// IOX 011 "next pulse exactly 20 ms later" phase reset - wall mode trades that fidelity
        /// for a clock that keeps real time. Deterministic tick mode is unchanged: there the
        /// countdown is all there is, and the reload IS the phase reset.
        /// </summary>
        void ClearClockTicks()
        {
            ReloadTickCounter();

#if DEBUG_DETAIL
			Log($"RTC ClearClockTicks: InterruptEnabled={(status & StatusBits.InterruptEnabled) != 0}");
#endif
        }

        /// <inheritdoc/>
        public override ushort Read(int address) => ReadRegister(address, peek: false);

        /// <inheritdoc/>
        public override ushort Peek(int address) => ReadRegister(address, peek: true);

        /// <summary>
        /// The one place where a register number is turned into a word, for a read and for a look.
        /// </summary>
        /// <param name="address">
        /// The register number.
        /// </param>
        /// <param name="peek">
        /// True for a look: nothing in the card changes and nothing is logged.
        /// </param>
        /// <returns>
        /// The word.
        /// </returns>
        private ushort ReadRegister(int address, bool peek)
        {
            Register r = (Register)address;
            ushort value = 0;

            switch (r)
            {
                case Register.ReadDataRegister:
                    value = (ushort)rtc_counter;
                    break; // return 0

                case Register.ReadStatusRegister:
                    value = (ushort)status;
                    break;

                default:
                    break;
            }
#if DEBUG_DETAIL
			if (!peek) Log($"Read from {r} value {Numeric.Num2Str(value)}");
#endif
            return value;
        }
        override public void Write(int address, ushort value)
        {
            Register r = (Register)address;
#if DEBUG_DETAIL
			Log($"Write to {r} value {Numeric.Num2Str(value)}");
#endif

            switch (r)
            {
                case Register.ClearRealTimeClockCounter:
                    // Clear real—time clock counter. This instruction will cause the next clock pulse to occur exactly 20 ms later.
                    // If this instruction is executed repeatedly, the counter will never be incremented, and no clock pulses will occur.
                    // This may affect the execution of operator's communication on console terminal.

                    // Microcode for ND-110 executes
                    // IDBS,ALU COMM,SIOC (F=0200, bit 7 is set)
                    // COMM,CLRTC (Clear RTC flip-flop)
                    //
                    // COMM,SIOC (0)


#if PROGRAMMABLE_CLOCK
					if (value > 0)
						DivisionNumberN = value;
					else
						DivisionNumberN = TICKS_20ms;
					register1 = value;
#else
                    ClearClockTicks();
#endif

                    // Clear "Ready for transfer"
                    status &= ~StatusBits.ReadyForTransfer;

                    SetInterruptBit((status & StatusBits.InterruptEnabled) != 0
                        && (status & StatusBits.ReadyForTransfer) != 0);

                    break;
                case Register.WriteControlWord:
                    // Write real-time clock control
                    //
                    // Bit 0 =  1 : Enable interrupt if ready for transfer occurs,
                    // Bit 1 =  1 : ?? (Seen set under SIII boot) (RETSG, Return address on opcom segment
                    // Bit 10-11  : Select Frequency
                    // Bit 12 = 1 : Enable External Hold if bit = 1, Disable if bit = 0
                    // Bit 13 = 1 : Clear "Ready for Transfer" flag (and interrupt bit!)
                    // Bit 14 = 1 : If this bit is 1, the flip/flop "external hold signal occured" is cleared.
                    // Bit 15 = 1 : Restart the clock (Preset to N-1) if bit=1. Do nothing if bit = 0

                    ControlBits control = (ControlBits)value;

                    // SINTRAN INITIALISES THE CLOCK WITH BIT 15 SET, AND ONLY THEN. Measured on a
                    // SINTRAN III VSX/500 L boot: one control word 162001B during start, followed
                    // by IOX 11 with 310B; all 1348 control words after it were the per-pulse
                    // 62001B from ENT13, without bit 15. (Source: PH-P2-RESTART.NPL 034006
                    // "FREQU+160001", MP-P2-2.NPL 070775 "FREQU+60001".) Every pulse before that
                    // word came due while the boot loader and SINTRAN's start-up ran with the
                    // clock interrupt off - 1023 of them in the measured boot - and says nothing
                    // about pulses lost by the running system. So the pulse counters start from
                    // zero here. Pulse delivery is not touched.
                    if (WallClockPacing && (control & ControlBits.RestartClock) != 0)
                    {
                        ResetPacingCounters();
                        ClockRestarts++;
                    }

                    // Set IE bit in status from control
                    if ((control & ControlBits.InterruptEnable) != 0)
                        status |= StatusBits.InterruptEnabled;
                    else
                    {
                        status &= ~StatusBits.InterruptEnabled;
                        SetInterruptBit(false);
                    }

#if PROGRAMMABLE_CLOCK
					// Bit 10-11 Select frequency
					selectedFrequency = (SelectedFrequency)(value >> 10 & 0x03);

					// Enable External Hold if bit = 1, Disable if bit = 0
					if ((control & ControlBits.ExternalHoldEnable) != 0)
					{
#if DEBUG_DETAIL
						Log($"External hold ENABLED");
#endif
					}
#endif

                    // Bit 13 = 1: Clear ready for transfer
                    if ((control & ControlBits.ClearReadyForTransfer) != 0)
                    {
                        status &= ~StatusBits.ReadyForTransfer;
                        SetInterruptBit(false);
                    }

#if PROGRAMMABLE_CLOCK
					// Bit 14 = 1: Clear External Hold Signal Flip-flop
					if ((control & ControlBits.ClearExternalHold) != 0)
					{
						status &= ~StatusBits.ExternalHoldSignal;
#if DEBUG_DETAIL
						Log($"External hold signal cleared");
#endif
					}

					// Bit 15 = 1: Restart the clock
					if ((control & ControlBits.RestartClock) != 0)
					{
						rtc_counter = DivisionNumberN;
#if DEBUG_DETAIL
						Log($"ClockCounting started. Register1 value {Numeric.Num2Str(register1)}, SelectedFrequency {selectedFrequency}");
#endif
					}
#endif

                    break;
                default:
                    break;
            }

        }


        /// <summary>
        /// Clear "ReadyForTransfer". Called when cpu detects that interrupt level is 13 (RTC)
        /// </summary>
        internal void ClearRTC()
        {
#if DEBUG_DETAIL
			Log($"RTC CLEAR");
#endif

            // Clear "Ready for transfer"
            status &= ~StatusBits.ReadyForTransfer;
        }


        internal override ushort IDENT(ushort level)
        {
            if (base.InterruptBits.BIT(level))
            {
#if DEBUG_DETAIL
				Log($"RTC IDENT {level}");
#endif

                // Restart the tick countdown only. This used to call ClearClockTicks(), which in
                // wall-clock pacing ALSO moves the host-time deadline of the next pulse on by 20 ms.
                // Clock() has already done that once when this pulse fired, so every identified
                // pulse cost 40 ms and the RTC delivered 25 pulses per second instead of 50: SINTRAN's
                // clock ran at half speed and every wait counted in pulses took twice as long in real
                // time. Measured on the ND-5000 octobus boot harness (MonitorFirstStart_WallRtc_Timing_Capture):
                // each one second HOLD in XX5CONOMD took 2.00 s of host time.
                // Held by TestNDBusRTC.WallClock_ClockInterruptIdentifiedEveryPulse_DeliversFiftyPulsesPerSecond.
                // Deterministic tick mode is unchanged: there the countdown is all there is.
                ReloadTickCounter();

                status &= ~StatusBits.InterruptEnabled;
                return base.IDENT(level);
            }
            return 0;
        }
    }
}
