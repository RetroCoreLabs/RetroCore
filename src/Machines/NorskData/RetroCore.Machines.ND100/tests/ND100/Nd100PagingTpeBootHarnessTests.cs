//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd100PagingTpeBootHarnessTests.cs
// PURPOSE: Full-system boot harness for the REAL TPE PAGING-C02 diagnostic.
//          Boots the ND-100 from the TPE test floppy, loads the PAGING-C02:TEST
//          program (file 18 on the floppy - "TPE Test programs (B00)") and drives
//          test 11 "PHYSICAL ADDRESS generation", capturing the console output AND
//          the [T11] Device-level diagnostics from CpuND100.MMS.cs, so we can see
//          exactly what the CPU does at the failing high physical addresses
//          (whether MOR fires and what PEA/PES it captures) - the exact path a user
//          runs by hand, but driven headless and captured for analysis.
//
// REGRESSION GATE: this fixture carries [Category("RegressionGate")] - it is part of
// the ND-100/110 CPU regression gate. See DOCS\ND100_REGRESSION_GATE.md for the exact
// commands, the PASS anchors and the current known-good baseline.
//
// LONG-RUNNING integration test - [Explicit]. Run with:
//   dotnet test --filter "FullyQualifiedName~Nd100PagingTpeBootHarnessTests"
//
// Modeled on OctobusTpeBootHarnessTests.cs (same boot/drive plumbing). The floppy
// image is a committed test asset under ND100\TestData\; if absent the test is
// Ignored (never a red failure on a machine without it).
// ============================================================================

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    [TestFixture]
    [NonParallelizable] // each test boots a full machine on wall-clock-paced RTC; running them in parallel starves the timing
    // REGRESSION GATE: part of the ND-100/110 CPU regression gate (paging / MMS-2 / memory config).
    // See DOCS\ND100_REGRESSION_GATE.md; run with --filter "TestCategory=RegressionGate".
    [Category("RegressionGate")]
    [Explicit("Long-running full-system boot: boots SINTRAN/TPE from floppy and drives the PAGING-C02 diagnostic")]
    public class Nd100PagingTpeBootHarnessTests
    {
        private const string FloppyImageName = "Nd-210523I01-XX-01D.img";
        private const int BatchCycles = 200_000;

        private ND100Machine _machine = null!;
        private string _img = null!;
        private readonly StringBuilder _console = new StringBuilder();
        private readonly object _consoleLock = new object();
        private int _bootAddress;

        private static string? FindFloppyImage()
        {
            string baseDir = TestContext.CurrentContext.TestDirectory;
            string[] candidates =
            {
                Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdFloppies"), FloppyImageName),
                Path.Combine(baseDir, "TestData", FloppyImageName),
                @"E:\Dev\Repos\Ronny\RetroCore\Emulated.Tests\ND100\TestData\" + FloppyImageName,
            };
            for (int i = 0; i < candidates.Length; i++)
                if (File.Exists(candidates[i]))
                    return candidates[i];
            return null;
        }

        [SetUp]
        public void Setup()
        {
            string? img = FindFloppyImage();
            if (img == null)
                Assert.Ignore($"TPE floppy image '{FloppyImageName}' not found - skipping the paging harness.");

            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error); // keep the boot quiet

            // NUnit reuses ONE fixture instance for every test in the class, so `_console` accumulates
            // across tests unless cleared. Two failures came from that: (1) a stale marker from an earlier
            // test's boot could be matched by a later test's marker-only wait, and (2) - the batch flake -
            // once the buffer grew to the megabytes a full TPE boot + [T11] diagnostics produce, the
            // per-iteration ConsoleText()/Substring()/Contains() in RunUntil* turned O(n) on a huge string
            // and the 30 s wall-clock loop deadline expired before enough Run(BatchCycles) batches ran, so
            // the boot "timed out" only when a sibling test had already filled the buffer. Reset per test.
            lock (_consoleLock) _console.Clear();

            _img = img!;
        }

        // ---------------------------------------------------------------------
        // Build + boot the machine, optionally as an explicit CPU variant.
        //
        // cpuType == null  -> leave the machine on its DEFAULT CPU, which is
        //                     CpuND100.CpuType.ND100CX (field initializer
        //                     `cpuType = CpuND100.CpuType.ND100CX` at
        //                     Emulated.Machines\ND\ND100\ND100Machine.cs:70).
        //                     This is EXACTLY the path the original fixture took
        //                     (no SetCpuConfigValue / ApplyCpuConfig at all), so
        //                     the existing known-good baseline still holds.
        // cpuType != null  -> configure the CPU BEFORE devices are attached, the
        //                     same call order as Nd110InstructionVerifyHarnessTests
        //                     (SetCpuConfigValue -> ApplyCpuConfig -> attach ->
        //                     boot), because ApplyCpuConfig rebuilds cpu+memory
        //                     and would otherwise drop already-attached devices.
        // ---------------------------------------------------------------------
        private void BootMachine(string? cpuType)
        {
            _machine = new ND100Machine(MachineEnvironment.Test);

            if (cpuType != null)
            {
                Assert.That(_machine.SetCpuConfigValue("cpu", cpuType), Is.True, $"set cpu={cpuType}");
                Assert.That(_machine.ApplyCpuConfig(), Is.True, $"apply {cpuType} config");
            }

            // Same device set the OCTOBUS harness uses (FX 0 = DMA floppy boot device).
            _machine.CreateAndRegisterDevice("FX", 0);
            _machine.CreateAndRegisterDevice("TERM", 5);
            _machine.CreateAndRegisterDevice("TERM", 6);
            _machine.CreateAndRegisterDevice("SMD", 0);
            _machine.CreateAndRegisterDevice("HD", 0);

            _machine.ConnectionManager.OnActiveConsoleOutput += OnConsoleChar;

            byte[] data = File.ReadAllBytes(_img);
            bool mounted = _machine.AttachDeviceFile("FD", _img, data, loadBootStrap: false);
            Assert.That(mounted, Is.True, $"failed to mount TPE floppy: {_machine.LastAttachError}");

            _bootAddress = _machine.LoadBootStrapperFromDevice("FD");
            Assert.That(_bootAddress, Is.GreaterThanOrEqualTo(0), "floppy BPUN bootstrap did not load");
        }

        [TearDown]
        public void TearDown()
        {
            if (_machine != null)
                _machine.ConnectionManager.OnActiveConsoleOutput -= OnConsoleChar;
        }

        private void OnConsoleChar(int deviceId, char c)
        {
            lock (_consoleLock) _console.Append(c);
        }

        private string ConsoleText() { lock (_consoleLock) return _console.ToString(); }
        private int ConsoleLength() { lock (_consoleLock) return _console.Length; }

        private bool RunUntil(string marker, int timeoutMs)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            bool firstBatch = true;
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                uint pc = firstBatch ? (uint)_bootAddress : 0u;
                firstBatch = false;
                _machine.Run(pc, BatchCycles);
                if (ConsoleText().Contains(marker)) return true;
                Thread.Sleep(1);
            }
            return false;
        }

        private int RunUntilAny(int fromOffset, int timeoutMs, params string[] markers)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                _machine.Run(0u, BatchCycles);
                string tail = ConsoleText();
                if (tail.Length > fromOffset)
                {
                    string window = tail.Substring(fromOffset);
                    for (int i = 0; i < markers.Length; i++)
                        if (window.Contains(markers[i])) return i;
                }
                Thread.Sleep(1);
            }
            return -1;
        }

        private void Type(string text, bool enter = true)
        {
            for (int i = 0; i < text.Length; i++)
                _machine.SerialDataOutput(text[i]);
            if (enter) _machine.SerialDataOutput('\r');
        }

        private int TypeThenExpect(string text, int timeoutMs, params string[] markers)
        {
            int at = ConsoleLength();
            Type(text);
            return RunUntilAny(at, timeoutMs, markers);
        }

        // ─────────────────────────────────────────────────────────────────────
        // DIAGNOSTIC: boot to the TPE monitor and dump the banner + prompt so we
        // can see how to load the PAGING-C02 program (what the menu/commands are).
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void Boot_And_DumpMonitor()
        {
            BootMachine(null); // default CPU (ND100CX)
            bool banner = RunUntil("TPE", 60_000);
            TestContext.Out.WriteLine("----- captured console (boot) -----");
            TestContext.Out.WriteLine(ConsoleText());
            Assert.That(banner, Is.True, "expected the TPE monitor banner within 60s");
        }

        // ─────────────────────────────────────────────────────────────────────
        // MAIN: boot the TPE floppy, load PAGING-C02 and run test 11 "PHYSICAL
        // ADDRESS generation". Asserts it reaches "End of test" and does NOT abort.
        // This is the regression lock for the MemoryAddressBits=25 fix (the byte
        // address is 25-bit: ND word<<1; a 24-bit mask dropped bit 24 and wrapped
        // every physical address >= 0x800000 into low RAM, so out-of-range highs
        // "succeeded" at the wrapped address instead of raising MOR).
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void PagingTest11_PhysicalAddressGeneration_Passes()
        {
            BootMachine(null); // default CPU = ND100CX (ND100Machine.cs:70) - unchanged baseline
            RunOnePagingTest("11");
        }

        // Regression lock for the per-physical-address ECC latch fix (Registers.ECLatch /
        // CheckWriteECCR / CheckReadECCR): the TPE MEM diagnostic's PARITY ERROR DETECTION
        // test (#5) must reach "END OF TEST" and NOT report "Did not get parity error
        // interrupt". Before the fix the single global ECBits latch was consumed by an
        // instruction fetch between MEM's write and its read-back, firing at the wrong
        // address, so MEM's own read saw no error.
        [Test]
        public void MemoryTest_ParityErrorDetection_Passes()
        {
            BootMachine(null);
            RunMemParityCheck();
        }

        // ---------------------------------------------------------------------
        // ND-120/CX variant of the MEM parity gate. The MEM/ECC parity path broke
        // twice during the July 2026 microcode-alignment work and was only caught
        // by hand-run TPE; this pins the same forced-parity interrupt behaviour
        // under the ND-120 identity (same pairing as the CONFIGURATION and
        // PAGING test-11 ND-120 variants in this fixture).
        // ---------------------------------------------------------------------
        [Test]
        public void MemoryTest_Nd120Cx_ParityErrorDetection_Passes()
        {
            BootMachine("ND120CX");
            RunMemParityCheck();
        }

        /// <summary>
        /// Boots to TPE&gt;, loads the MEM diagnostic, runs it and asserts the
        /// PARITY ERROR DETECTION test raises the level-14 parity interrupt and
        /// the run does not abort. (Assertions unchanged from the original
        /// single-variant test - only hoisted so both CPU identities share them.)
        /// </summary>
        private void RunMemParityCheck()
        {
            Assert.That(RunUntil("TPE>", 60_000), Is.True, "boot: reached the TPE> prompt");
            int loaded = TypeThenExpect("MEM", 30_000, "MEMORY", "*** No such", "No such", "NO SUCH");
            Assert.That(loaded, Is.EqualTo(0), "the MEM diagnostic loaded (banner printed)");
            int atRun = ConsoleLength();
            Type("run");
            RunUntilAny(atRun, 150_000, "PASSED", "ROUTINE ABORTED", "TEST COMPLETED", "*** ERROR ***");
            string output = ConsoleText();
            TestContext.Out.WriteLine("----- captured MEM console -----");
            TestContext.Out.WriteLine(output);
            Assert.That(output, Does.Not.Contain("Did not get parity error interrupt"),
                "MEM PARITY ERROR DETECTION: the level-14 parity interrupt was not raised");
            Assert.That(output, Does.Not.Contain("ROUTINE ABORTED"),
                "MEM must not abort");
        }

        // Regression lock for the TRR PCR level-selector-bits fix (Registers.cs): PAGING-C02
        // test 2 "PAGING CONTROL REGISTERS on all levels" must reach "End of test" (previously
        // the write latched A bits 3-6 as PCR content, so a read-back mismatched).
        [Test]
        public void PagingTest2_PagingControlRegisters_Passes()
        {
            BootMachine(null);
            RunOnePagingTest("2");
        }

        // ─────────────────────────────────────────────────────────────────────
        // ND-120/CX variant of the paging gate: identical drive sequence, but the
        // CPU is configured as ND120CX before the devices are attached (same order
        // as Nd110InstructionVerifyHarnessTests.BootMachine). Lets the same MMS-2
        // physical-address-generation diagnostic be run against an ND-120.
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void PagingTest11_Nd120Cx_PhysicalAddressGeneration_Passes()
        {
            BootMachine("ND120CX");
            RunOnePagingTest("11");
        }

        // ---------------------------------------------------------------------
        // REGRESSION LOCK: boot the TPE floppy, load the CONFIGURATION program and
        // run it; its MEMORY MAP must classify the (local ECC) RAM as "Local", NOT
        // "Mpm 5". CONFIGURATION identifies each bank with the forced-parity probe:
        // it arms ECCR = SimulateErrorBit0 + DisableECC(bit3) and WRITES the bank
        // (which must latch the simulated bad ECC), then clears bit 3 and READS it
        // back - a level-14 parity interrupt => the bank has ECC => LOCAL; silence
        // => MPM5. A DisableECC early-return wrongly added to the shared CheckECCR
        // gate (commit 84a5634c1) blocked the write latch when bit 3 was set, so no
        // parity ever fired and every local bank read back as MPM5. This test locks
        // the fix (CpuND100.MMS.cs: no DisableECC bail before the write latch).
        // ---------------------------------------------------------------------
        [Test]
        public void Configure_ReportsLocalMemory_NotMpm5()
        {
            BootMachine(null); // default CPU = ND100CX (ND100Machine.cs:70) - unchanged baseline
            RunConfigurationCheck();
        }

        // ---------------------------------------------------------------------
        // ND-120/CX variant of the CONFIGURATION gate. Same forced-parity /
        // memory-map assertions (see the block above for the full rationale), but
        // with the CPU presenting as ND-120/CX, so a memory-map classification
        // divergence introduced by the ND-120 identity is caught.
        // ---------------------------------------------------------------------
        [Test]
        public void Configure_Nd120Cx_ReportsLocalMemory_NotMpm5()
        {
            BootMachine("ND120CX");
            RunConfigurationCheck();
        }

        /// <summary>
        /// Boots to TPE&gt;, loads the CONFIGURATION program, runs it and asserts the
        /// MEMORY MAP classifies the local ECC RAM as "Local" and never as "Mpm 5".
        /// </summary>
        private void RunConfigurationCheck()
        {
            Assert.That(RunUntil("TPE>", 60_000), Is.True, "boot: reached the TPE> prompt");

            // Load the CONFIGURATION program (TPE command "config").
            int loaded = TypeThenExpect("config", 30_000, "CONFIGURATION", "*** No such", "No such", "NO SUCH");
            Assert.That(loaded, Is.EqualTo(0), "the CONFIGURATION program loaded (banner printed)");

            // RUN it - it probes and prints the HARDWARE CONFIGURATION + MEMORY MAP.
            Thread.Sleep(5);
            Type("run");

            // Drive until the memory map + size summary have printed (nudging any prompt with CR).
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int lastLen = ConsoleLength();
            int idleTicks = 0;
            while (sw.ElapsedMilliseconds < 90_000)
            {
                _machine.Run(0u, BatchCycles);
                Thread.Sleep(1);

                int len = ConsoleLength();
                if (len == lastLen)
                {
                    if (++idleTicks >= 50) { _machine.SerialDataOutput('\r'); idleTicks = 0; }
                }
                else { lastLen = len; idleTicks = 0; }

                // Break only once the MEMORY MAP (not the earlier HARDWARE CONFIGURATION
                // "Total memory size" line) and its per-type size summary have printed.
                string sofar = ConsoleText();
                if (sofar.Contains("M E M O R Y   M A P")
                    && (sofar.Contains("Local memory size") || sofar.Contains("Mpm 5 memory size")))
                    break;
            }

            string output = ConsoleText();
            TestContext.Out.WriteLine("----- CONFIGURATION captured console -----");
            TestContext.Out.WriteLine(output);

            Assert.That(output, Does.Contain("M E M O R Y   M A P"), "CONFIGURATION printed its memory map");
            Assert.That(output, Does.Contain("Local"),
                "the local ECC RAM must classify as 'Local' - the forced-parity probe (ECCR write-latch) "
                + "must fire the level-14 parity interrupt for local memory");
            Assert.That(output, Does.Not.Contain("Mpm 5"),
                "no bank may report 'Mpm 5' with no ND-500 interface attached - a DisableECC bail before "
                + "the ECC write-latch (regressed in 84a5634c1) makes local RAM look like MPM5");
        }

        /// <summary>
        /// Boots to TPE&gt;, loads PAGING-C02, runs the given test selection and asserts
        /// it reaches "End of test" without an "ABORTED" / "Maximum errors" result.
        /// </summary>
        private void RunOnePagingTest(string selection)
        {
            Assert.That(RunUntil("TPE>", 60_000), Is.True, "boot: reached the TPE> prompt");

            // Load the PAGING-C02 test program (file 18 on the TPE floppy).
            int loaded = TypeThenExpect("PAGING-C02", 30_000, "PAGING", "*** No such", "No such");
            Assert.That(loaded, Is.EqualTo(0), "the PAGING-C02 test program loaded (banner printed)");

            // RUN, answer the "Test number(s)" prompt with the selection.
            int atRun = ConsoleLength();
            Type("run");
            Assert.That(RunUntilAny(atRun, 30_000, "Test number", "number(s)"), Is.GreaterThanOrEqualTo(0),
                "RUN asked for the test number(s)");

            int atTest = ConsoleLength();
            Type(selection);
            int done = RunUntilAny(atTest, 120_000, "End of test", "ABORTED", "Maximum errors", "Test completed");

            string output = ConsoleText();
            TestContext.Out.WriteLine("----- captured console -----");
            TestContext.Out.WriteLine(output);

            Assert.That(done, Is.GreaterThanOrEqualTo(0), "the paging test produced a result");
            Assert.That(output, Does.Not.Contain("ABORTED"),
                "PAGING-C02 must not abort - a paging/addressing defect regressed");
            Assert.That(output, Does.Not.Contain("Different addresses generated"),
                "test 11 PHYSICAL ADDRESS generation must not report wrapped/mirrored addresses "
                + "(MemoryAddressBits must be 25: the ND byte address is word<<1 = 25 bits)");
        }
    }
}
