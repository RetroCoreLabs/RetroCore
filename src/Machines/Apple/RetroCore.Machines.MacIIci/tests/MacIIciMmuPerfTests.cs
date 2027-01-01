//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Machines;
using NUnit.Framework;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// Throughput baseline for the 68030 PMMU under the Mac IIci's real page table.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The IIci enables the 68030 PMMU very early in POST and then runs everything
    /// through it. With NO software TLB/ATC, every instruction fetch and every operand
    /// access triggers a full multi-level page-table walk (1–4 extra <c>Bus.ReadMemory32</c>
    /// calls per translation) — which is the dominant cost of the "insane slow" IIci boot
    /// versus a Mac 128 (68000, no MMU).
    /// </para>
    /// <para>
    /// This test boots the real ROM diskless until the MMU is enabled, warms up, then times
    /// a fixed instruction budget and reports sustained MIPS. It is the BEFORE/AFTER gauge
    /// for the PMMU software-TLB: run it, add the TLB, run it again, compare the MIPS.
    /// </para>
    /// </remarks>
    [TestFixture, Category("Performance")]
    public class MacIIciMmuPerfTests
    {
        private static readonly string RomRoot = RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineHome(typeof(MacIIciMachine));

        /// <summary>Instructions to execute under timing (after the MMU is on and warmed up).</summary>
        private const long MeasureBudget = 30_000_000L;

        /// <summary>Instructions to run after MMU-enable before timing, to settle caches/JIT.</summary>
        private const long WarmupBudget = 5_000_000L;

        /// <summary>Hard cap on the pre-measure boot so a non-booting ROM can't hang the test.</summary>
        private const long BootCap = 60_000_000L;

        [Test]
        [Explicit("Measures IIci 68030-PMMU-enabled execution throughput (MIPS). Baseline for the software-TLB.")]
        [Timeout(900_000)]
        public void Perf_MmuEnabledExecutionThroughput()
        {
            string romsDir = Path.Combine(RomRoot, "ROMs");
            if (!Directory.Exists(romsDir) || Directory.GetFiles(romsDir).Length == 0)
            {
                Assert.Ignore($"ROM directory not present at {romsDir}.");
            }

            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig());
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();

            // 1) Run until the 68030 PMMU is enabled (TC bit 31 -> State.MmuEnabled = 1).
            long step = 0;
            bool mmuOn = false;
            while (step < BootCap)
            {
                if (machine.Cpu68030.State.MmuEnabled != 0) { mmuOn = true; break; }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) { break; }
                step++;
            }
            Assert.That(mmuOn, Is.True, $"MMU must enable within {BootCap:N0} instructions (was at step {step:N0}).");
            long mmuOnStep = step;

            // 2) Warm up a few million instructions WITH the MMU on.
            long warm = 0;
            while (warm < WarmupBudget)
            {
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) { break; }
                warm++;
                step++;
            }

            // 3) Time the measured budget.
            Stopwatch sw = Stopwatch.StartNew();
            long n = 0;
            while (n < MeasureBudget)
            {
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) { break; }
                n++;
            }
            sw.Stop();

            double seconds = sw.Elapsed.TotalSeconds;
            double mips = seconds > 0 ? (n / seconds / 1_000_000.0) : 0.0;

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=== IIci 68030-PMMU execution throughput ===");
            sb.AppendLine($"  MMU enabled at instruction : {mmuOnStep:N0}");
            sb.AppendLine($"  warmup instructions        : {warm:N0}");
            sb.AppendLine($"  measured instructions      : {n:N0}");
            sb.AppendLine($"  elapsed                    : {seconds:F3} s");
            sb.AppendLine($"  THROUGHPUT                 : {mips:F2} MIPS  (MMU-on)");
            sb.AppendLine($"  final PC                   : 0x{machine.Cpu68030.State.PC:X8}");
            TestContext.Out.WriteLine(sb.ToString());

            // No hard assert on MIPS (machine-dependent); this test exists to MEASURE.
            // It only fails if the MMU never turned on (the boot is broken).
            Assert.Pass($"{mips:F2} MIPS (MMU-on)");
        }

        /// <summary>
        /// A/B: measure how much the ADB-PIC scheduler rate costs in throughput, and whether the boot
        /// still reaches MMU-on at each rate. The default rate ticks the ~1 MHz PIC every 68030 cycle
        /// (4 PIC instructions/cycle) — ~100x faster than the real silicon — which is the prime suspect
        /// for the IIci running below real time (and thus the audio under-running). Lowering it should
        /// raise MIPS; if the boot still reaches MMU-on (and, separately, the InitADB handshake still
        /// completes), the live audio gains real-time headroom for free.
        /// </summary>
        [Test]
        [Explicit("Measures IIci throughput vs the ADB-PIC scheduler rate (perf A/B for the audio under-run fix).")]
        [Timeout(900_000)]
        public void Perf_AdbSchedulerRate_ThroughputSweep()
        {
            string romsDir = Path.Combine(RomRoot, "ROMs");
            if (!Directory.Exists(romsDir) || Directory.GetFiles(romsDir).Length == 0)
            {
                Assert.Ignore($"ROM directory not present at {romsDir}.");
            }
            string fw = Path.Combine(RetroCore.Testing.RepoFolders.Package("RetroCore.Chips.Apple"), "tests", "Harness", "Firmware", "342s0440-b.bin");
            if (!File.Exists(fw)) { Assert.Ignore($"ADB PIC firmware not found at {fw}."); }
            byte[] firmware = File.ReadAllBytes(fw);

            // 0.0 = default (CpuClockHz = 25 MHz, every-cycle). Then progressively coarser rates down
            // toward the real PIC instruction clock (~1 MHz).
            double[] rates = { 0.0, 6_250_000.0, 1_562_500.0, 1_000_000.0 };
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=== IIci throughput vs ADB-PIC scheduler rate ===");

            for (int r = 0; r < rates.Length; r++)
            {
                MacIIciMachineConfig cfg = new MacIIciMachineConfig
                {
                    AdbModem = AdbModemImplementation.PicFirmware,
                    AdbPicFirmware = firmware,
                    AdbModemSchedulerHz = rates[r],
                };
                MacIIciMachine machine = new MacIIciMachine(cfg);
                if (!machine.TryLoadRomFromDirectory(RomRoot)) { Assert.Ignore("real IIci ROM must load"); }
                machine.Reset();

                long step = 0; bool mmuOn = false;
                while (step < BootCap)
                {
                    if (machine.Cpu68030.State.MmuEnabled != 0) { mmuOn = true; break; }
                    if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                    step++;
                }

                string label = rates[r] == 0.0 ? "25,000,000 (default, every-cycle)" : $"{rates[r]:N0}";
                if (!mmuOn)
                {
                    sb.AppendLine($"  ADB rate {label,-34}: MMU NEVER ON within {BootCap:N0} (boot broke at this rate)");
                    continue;
                }

                long warm = 0;
                while (warm < WarmupBudget)
                {
                    if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                    warm++;
                }

                Stopwatch sw = Stopwatch.StartNew();
                long n = 0;
                while (n < MeasureBudget)
                {
                    if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                    n++;
                }
                sw.Stop();
                double seconds = sw.Elapsed.TotalSeconds;
                double mips = seconds > 0 ? (n / seconds / 1_000_000.0) : 0.0;

                // Real-time ratio: a 25 MHz 68030 averages ~4 cycles/instr ⇒ ~6.25 MIPS = 1.0x real time.
                // Audio needs >= 1.0x or the ASC under-feeds the 44.1 kHz device.
                double realtimeRatio = mips / 6.25;
                sb.AppendLine($"  ADB rate {label,-34}: {mips,6:F2} MIPS  (~{realtimeRatio:F2}x real-time)  mmuOn@{step:N0}");
            }

            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("ADB-rate throughput sweep complete");
        }

        /// <summary>
        /// REGRESSION (machine-independent): the ADB-PIC firmware must run at its real rate of 459 000
        /// instruction cycles a second, NOT ~100x too fast. This is the gate that was missing — the old code ran 4 PIC
        /// instructions every 68030 cycle (~100 MHz), which silently cost ~half the machine's CPU budget
        /// and dropped it below real time (→ the live audio under-ran / the startup chord was gapped).
        /// </summary>
        /// <remarks>
        /// Asserts in EMULATED time (PIC instructions vs CPU instructions over a fixed run), so it does
        /// not depend on the host's wall-clock speed and is safe on any CI box. The real PIC runs
        /// 459 000 cycles a second while the 68030 retires several million instructions; so PIC instructions
        /// MUST be far fewer than CPU instructions. The over-ticked bug produced ~14x MORE PIC than CPU
        /// instructions.
        /// <para>
        /// The clock: 3.672 MHz on the pin OSC (Apple, "Guide to the Macintosh Family Hardware", second
        /// edition, 1990, page 116 and Figure 8-3, page 294), eight clocks for a cycle (Microchip DS33013A,
        /// "1990 Data Book", page 4-47). The cycles of the PIC are compared with the machine's own time.
        /// </para>
        /// </remarks>
        [Test]
        [Explicit("Regression: the ADB PIC must run at real silicon rate, not ~100x too fast.")]
        [Timeout(900_000)]
        public void PicFirmware_RunsAtRealSiliconRate_NotOverTicked_Regression()
        {
            string romsDir = Path.Combine(RomRoot, "ROMs");
            if (!Directory.Exists(romsDir) || Directory.GetFiles(romsDir).Length == 0)
            {
                Assert.Ignore($"ROM directory not present at {romsDir}.");
            }
            string fw = Path.Combine(RetroCore.Testing.RepoFolders.Package("RetroCore.Chips.Apple"), "tests", "Harness", "Firmware", "342s0440-b.bin");
            if (!File.Exists(fw)) { Assert.Ignore($"ADB PIC firmware not found at {fw}."); }

            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = File.ReadAllBytes(fw),
            });
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();

            RetroCore.Chips.Apple.ADB.AppleADBModemPic? pic =
                machine.AdbModem as RetroCore.Chips.Apple.ADB.AppleADBModemPic;
            Assert.That(pic, Is.Not.Null, "the default IIci config must use the PIC-firmware modem.");

            long cyclesAtStart = pic!.Pic.TotalCycles;
            double secondsAtStart = machine.DeviceScheduler!.CurrentTime.Nanoseconds / 1e9;

            const long CpuInstructions = 4_000_000L;
            long n = 0;
            while (n < CpuInstructions)
            {
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                n++;
            }

            ulong picInstr = pic!.PicInstructionsExecuted;
            double picPerCpu = n > 0 ? (double)picInstr / n : 0.0;
            TestContext.Out.WriteLine(
                $"CPU instr={n:N0}  PIC instr={picInstr:N0}  PIC/CPU ratio={picPerCpu:F3} " +
                $"(the old over-ticked bug was ≈ 14)");

            Assert.That(picInstr, Is.GreaterThan(0uL), "the PIC firmware must actually be running.");
            Assert.That(picPerCpu, Is.LessThan(1.0),
                "ADB PIC over-ticking regression: the PIC must execute FAR FEWER instructions than the " +
                "68030 (it is a 459 kHz part vs a 25 MHz CPU). A ratio >= 1 means it is being ticked " +
                "~100x too fast again, which costs ~half the CPU budget and drops the IIci below real time.");

            long picCycles = pic.Pic.TotalCycles - cyclesAtStart;
            double seconds = machine.DeviceScheduler!.CurrentTime.Nanoseconds / 1e9 - secondsAtStart;
            double wanted = seconds * RetroCore.Chips.Apple.ADB.AppleADBModemPic.InstructionCycleHz;
            TestContext.Out.WriteLine($"PIC cycles={picCycles:N0} in {seconds:F6} s of machine time; 459 000 a second gives {wanted:F1}");
            Assert.That(RetroCore.Chips.Apple.ADB.AppleADBModemPic.InstructionCycleHz, Is.EqualTo(459_000.0),
                "3.672 MHz divided by eight");
            // Two cycles of room: the last instruction may have taken two, and the scheduler calls the
            // transceiver once for a cycle, so the last call may not have come yet.
            Assert.That(picCycles, Is.EqualTo(wanted).Within(2.0),
                "the PIC must run 459 000 instruction cycles in a second of machine time");
        }
    }
}
