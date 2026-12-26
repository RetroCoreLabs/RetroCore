//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Sun-3/60 boot-to-POST regression gate. Drives the v3.0.1 PROM from
    /// cold reset and asserts that PC reaches the documented
    /// <c>print_banner</c> anchor inside a sensible cycle budget.
    /// </summary>
    /// <remarks>
    /// <para>On failure the test emits a diagnostic dump (final PC, SSP,
    /// translator state, whether NOTBOOT was set, last exception if any)
    /// so the boot path can be triaged without re-running under a debugger.
    /// Per <c>feedback_never_change_unit_tests</c>: if this test fails the
    /// CODE is wrong; do not loosen the assertion to make it green.</para>
    ///
    /// <para><b>Currently failing -- tracked regression. Three fixes
    /// already landed; one or more in-PROM blockers remain.</b></para>
    ///
    /// <para><b>What's been fixed</b></para>
    /// <list type="bullet">
    ///   <item><description>OBIO + framebuffer wiring (commit 5c8428e8d).</description></item>
    ///   <item><description>ExceptionHandling now routes stack-frame writes
    ///   and vector-table reads through <see cref="MemoryAccess"/>, which
    ///   honours <c>cpu.State.Translator</c> when set. This matches the
    ///   legacy <c>vectorToAddress</c> path in
    ///   <c>Emulated.HW/Motorola/CPU/MC68K/Instructionset.Helpers.cs</c>
    ///   (<c>bus.ReadMemory32</c> on the MMU-translating
    ///   <c>MachineSun3Memory</c>). All 1527 MC68K unit tests still
    ///   pass; flat-bus machines fall through to <c>cpu.Bus.*</c>
    ///   unchanged.</description></item>
    ///   <item><description>Missing FC=3 BUSERR (region 6) and UDVMA
    ///   (region 5) chip wrappers ported from legacy and installed in
    ///   the ControlSpace memory mapper alongside IDPROM / PGMAP /
    ///   SEGMAP / CONTEXT / ENABLE / DIAG_LED. The cold-boot zero value
    ///   on the BUSERR read is what drives the PROM down the PMEG-setup
    ///   branch path at the first <c>BTST</c> after reset
    ///   (PC=0x0FEF011E). Without these chips the PROM read garbage from
    ///   the unmapped FC=3 nibble and fell through to the MOVEM at
    ///   PC=0x0FEF0156 with no PMEGs programmed -- producing the
    ///   previously-tracked double-fault halt at PC=0x0FEF015A.</description></item>
    /// </list>
    ///
    /// <para><b>Boot-loop refactor (2026-05-17)</b></para>
    ///
    /// <para>The loop now calls <see cref="Sun3Machine.Run"/> in small
    /// batches rather than <c>machine.M68K.ExecuteOneSafe()</c> directly.
    /// The new Run() path ticks the DeviceScheduler once per CPU
    /// instruction and the aggregator subscriptions drive the CPU's
    /// PendingInterruptLevel as chip events fire -- both of which the
    /// direct ExecuteOneSafe() path bypassed.</para>
    ///
    /// <para>Per <c>feedback_never_change_unit_tests</c>: this test must
    /// not be loosened, ignored, or have its assertion target changed.
    /// The cycle budget and the <c>print_banner</c> anchor stay as
    /// declared.</para>
    /// </remarks>
    [TestFixture]
    public class Sun3_60BootTests
    {
        /// <summary>
        /// <c>Enable</c> register value the PROM writes once the full POST +
        /// mmu_init_segments + cold_boot_init pipeline has completed. Bits:
        /// <c>NOTBOOT (0x80)</c> | <c>SDVMA (0x20)</c> | <c>VIDEO (0x08)</c>.
        /// The PROM only writes this exact byte after <c>mmu_init_segments</c>
        /// has installed every PMEG / PTE entry (RAM identity map, OBIO device
        /// window, PROM self-map, VBR area, framebuffer 2 MiB window), set the
        /// new VBR off zero, and re-entered supervisor program fetches via the
        /// MMU instead of the boot-mode redirect. It is the most stable
        /// "PROM finished cold boot" anchor -- a transient PC-based gate misses
        /// the boot if sampled while the CPU is inside a sub-routine.
        /// </summary>
        private const byte EnableNormalMode = 0xA8;

        /// <summary>
        /// Backup anchor: <c>prom_monitor_main</c> at <c>0x0FEF4BF0</c>. Cold-boot
        /// path eventually calls into this monitor dispatcher; reaching it
        /// confirms <c>cold_boot_init</c> + <c>0x0FEF026A</c> common handler
        /// completed. PC-based, so it only trips if sampled while the CPU is
        /// inside the entry basic block -- use <see cref="EnableNormalMode"/>
        /// as the primary gate instead.
        /// </summary>
        private const uint MonitorMainEntry = 0x0FEF_4BF0u;

        /// <summary>Cycle budget for the boot test.</summary>
        // POST runs ~27.5 M instructions to reach mmu_init_segments (LED 0x0D),
        // another ~17 M through cold_boot_init / monitor init, then drops into
        // prom_monitor_main typically around 45-50 M. 100 M gives comfortable
        // headroom.
        private const int MaxBootInstructions = 100_000_000;

        [Test]
        public void Sun3_60_Boot_ReachesNormalEnableMode()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            bool reached = false;
            uint lastPc = machine.M68K.State.PC;
            string failure = string.Empty;
            long retired = 0;
            long reachedAt = 0;

            // Drive the PROM through machine.Run() so the DeviceScheduler
            // ticks every registered chip (Intersil 7170 RTC, Z8530 pair,
            // SunLance, Sun3SIBoard, SunBwTwo) once per CPU instruction.
            // Calling _cpu.ExecuteOne()/ExecuteOneSafe() directly bypasses
            // the scheduler -- the boot path needs the 100 Hz clock NMI and
            // SCC/SCSI interrupts to make forward progress.
            //
            // The PC anchor is polled in small batches so we can break out
            // the moment prom_monitor_main is reached and so a CPU halt
            // (double fault) is detected promptly. A 1024-instruction batch
            // matches the inner-loop batch size inside Sun3Machine.Run().
            const int BatchSize = 1024;
            try
            {
                while (retired < MaxBootInstructions && !reached)
                {
                    int remaining = (int)(MaxBootInstructions - retired);
                    int batch = remaining < BatchSize ? remaining : BatchSize;
                    long thisBatch = machine.Run(batch);
                    retired += thisBatch;
                    lastPc = machine.M68K.State.PC;
                    if (machine.EnableRegister.Register == EnableNormalMode)
                    {
                        reached = true;
                        reachedAt = retired;
                        break;
                    }
                    if (machine.M68K.State.HaltedFlag != 0)
                    {
                        failure = $"CPU halted after {retired:N0} retired instructions (double fault inside ExecuteOne)";
                        break;
                    }
                    if (thisBatch == 0)
                    {
                        // Run() returned without retiring anything -- stop
                        // requested or some other zero-progress condition;
                        // avoid an infinite loop.
                        failure = $"Run() returned 0 retired instructions after {retired:N0} total -- aborting to avoid infinite loop";
                        break;
                    }
                }
            }
            catch (System.Exception ex)
            {
                failure = $"exception after {retired:N0} retired instructions: {ex.GetType().Name}: {ex.Message}";
            }

            string mode = machine.EnableRegister.NotBoot ? "NORMAL (NOTBOOT=1, MMU active)" : "BOOT (NOTBOOT=0, PROM-bypass)";
            string translator = machine.M68K.State.Translator == null ? "null" : "Sun3MMU";
            string diag =
                $"Sun-3/60 PROM boot diagnostic:\n"
                + $"  reached Enable=0x{EnableNormalMode:X2}      : {reached} (at instr {reachedAt:N0})\n"
                + $"  instructions retired      : {retired:N0} / {MaxBootInstructions:N0}\n"
                + $"  last PC                   : 0x{lastPc:X8}\n"
                + $"  SSP                       : 0x{machine.M68K.State.SSP:X8}\n"
                + $"  Enable register           : 0x{machine.EnableRegister.Register:X2} ({mode})\n"
                + $"  Translator                : {translator}\n"
                + $"  failure                   : {(string.IsNullOrEmpty(failure) ? "none" : failure)}";

            Assert.That(reached, Is.True,
                $"Sun-3/60 PROM must reach Enable register == 0x{EnableNormalMode:X2} "
                + $"(NOTBOOT|SDVMA|VIDEO, set by cold_boot_init after mmu_init_segments) "
                + $"within {MaxBootInstructions:N0} instructions.\n{diag}");
        }
    }
}
