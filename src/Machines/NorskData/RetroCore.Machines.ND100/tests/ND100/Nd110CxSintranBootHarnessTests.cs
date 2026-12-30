//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd110CxSintranBootHarnessTests.cs
// PURPOSE: Regression gate - boots SINTRAN III under ND110CX with an ND100CX control.
//
//   Question being answered: does RetroCore boot SINTRAN III (BIGDISK0-L SMD
//   pack, raw block-0 boot) to the "SINTRAN III RUNNING" banner when the CPU
//   presents as ND110CX - i.e. with the ND-110 instruction group LIVE
//   (ENPT/REPT/CLPT/INSPL/REMPL/WGLOB/RGLOB/...) - or whether it live-locks the
//   way the C-side nd100x does?
//
//   The recipe is the SINTRAN SMD boot from Nd100SintranNd500BootHarnessTests
//   (same image, same devices, same app-like wall-clock RTC timing), combined
//   with the ND110CX configuration recipe from Nd110InstructionVerifyHarnessTests
//   (SetCpuConfigValue + ApplyCpuConfig BEFORE devices are attached, because
//   ApplyCpuConfig rebuilds cpu+memory and that is what registers the group).
//
//   Both variants are provided so the ND100CX run is a true control for the
//   ND110CX run (same file, same code path, only the CPU type differs).
//
//   ORIGINAL FAILING BASELINE (2026-07-20, ledger row B26 - the bug this gate locks in):
//     ND100CX control : reaches "SINTRAN III RUNNING -" in ~25 s.               PASS
//     ND110CX         : FAILED after 600 s with a COMPLETELY EMPTY console.
//                       ND-110 group execution counts at that point were
//                       ENPT ~1038001 and CLPT ~1038001 - i.e. the guest was
//                       live-locked re-entering the page tables, not stuck
//                       before the group was ever reached.
//   That asymmetry proved the B26 defect was SHARED with the C-side nd100x
//   emulator rather than being an nd100x-only bug: both emulators live-locked
//   under the ND-110 identity, both booted fine under ND-100.
//
//   ROOT CAUSE / FIX (2026-07-20): CLPT (140505) in its SAVE mode (bit 15 of A
//   clear) saved the old page-table entry to the core-map node but never CLEARED
//   it, so the ND-110 SINTRAN never released a page-table entry. The RASK save
//   path falls through 004553 -> CLPK4 004554 -> 004555, which is the same
//   `ALUF,ZERO / COMM,WRRQ,APT` clear the bit-15 path uses. Instrumenting every
//   shadow page-table write showed the ND100CX control performing 91 clearing
//   writes into page table 9 while ND110CX performed ZERO. See
//   Instructions.ND110Specific.cs CLPT(). Fixed in RetroCore AND nd100x.
//
//   MEASURED AFTER THE FIX (2026-07-20):
//     ND100CX control : "SINTRAN III RUNNING -" in 23 s.                        PASS
//     ND110CX         : "SINTRAN III RUNNING -" in 23 s.                        PASS
//
//   The page-table write trace that found it is still available and env-gated:
//   set ND100_PT_TRACE=<file> (plus optional ND100_PT_TRACE_LO/_HI/_MAX) - see
//   Emulated.HW\ND\CPU\ND100\Nd100PageTableTrace.cs.
//
//   NOTE: run the tests INDIVIDUALLY - each boots a full machine, and multiple
//   full boots in one test-host process interfere (documented limitation of the
//   other ND boot harnesses).
//
//   dotnet test Emulated.Tests\Emulated.Tests.csproj --filter "FullyQualifiedName~Nd110CxSintranBootHarnessTests.Boot_Nd110Cx"
//
// REGRESSION GATE: this fixture carries [Category("RegressionGate")].
// See DOCS\ND100_REGRESSION_GATE.md.
// ============================================================================

using System;
using System.IO;
using System.Text;
using System.Threading;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    [TestFixture]
    // One instance per test. NUnit otherwise runs every test of the class on ONE instance, and
    // this class keeps per-boot state in instance fields (the console text, _pumpedOnce, the
    // machine): the second test then found the FIRST boot's "SINTRAN III RUNNING" at once,
    // started its machine at address 0 instead of the boot address, and sent ESC to a
    // machine that had not booted - "ESC -> ENTER" failed for every test after the first
    // one in a class run, while each passed alone (measured 2026-11-23).
    [FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
    [NonParallelizable]
    [Explicit("Long-running full-system SINTRAN III SMD boot, ND100CX control vs ND110CX. Run tests individually.")]
    [Category("RegressionGate")]
    public class Nd110CxSintranBootHarnessTests
    {
        // BIGDISK0-L.IMG location. Override with RETROCORE_BIGDISK0L; falls back to the
        // standing D:\ copy (same pattern as Nd100EthernetIIOracleDramDumpTests). The image
        // is only READ here - AttachDeviceFile mounts the in-memory byte copy, so SINTRAN's
        // boot-time pack writes never touch the file. The previous hardcoded path pointed
        // into a deleted session scratchpad, which silently skipped this whole gate.
        private static readonly string ImagePath =
            Environment.GetEnvironmentVariable("RETROCORE_BIGDISK0L") ?? Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdHardDisks"), "BIGDISK0-L.IMG");

        private ND100Machine _machine = null!;
        private readonly StringBuilder _console = new StringBuilder();
        private readonly object _consoleLock = new object();
        private int _bootAddress;
        private bool _pumpedOnce;

        // App-like timing, exactly as Nd100SintranNd500BootHarnessTests uses it.
        private int _batchCycles = 2_000_000;

        [SetUp]
        public void Setup()
        {
            if (!File.Exists(ImagePath))
                Assert.Ignore($"SINTRAN SMD image not found at '{ImagePath}' - skipping.");

            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);

            // NUnit reuses ONE fixture instance for all tests, so clear the shared console per test.
            // Without this, the ND-100 boot leaves "SINTRAN III RUNNING -" in `_console` and the ND-110 /
            // ND-120 tests' marker wait matched that STALE text instantly (a false 1 s pass that never
            // actually booted the variant). Each test now boots its own machine and matches only fresh output.
            lock (_consoleLock) _console.Clear();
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

        /// <summary>Builds + boots the SINTRAN SMD machine with the given CPU variant.
        /// The CPU config is applied BEFORE devices are attached (ApplyCpuConfig rebuilds
        /// cpu+memory), which is what registers the ND-110 instruction group.</summary>
        private void BootMachine(string cpuType)
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            Assert.That(_machine.SetCpuConfigValue("cpu", cpuType), Is.True, $"set cpu={cpuType}");
            Assert.That(_machine.ApplyCpuConfig(), Is.True, $"apply {cpuType} config");

            _machine.CreateAndRegisterDevice("FX", 0);
            _machine.CreateAndRegisterDevice("SMD", 0);   // -> controller bd0
            _machine.CreateAndRegisterDevice("HD", 0);
            _machine.CreateAndRegisterDevice("ND500", 0);
            _machine.CreateAndRegisterDevice("TERM", 5);
            _machine.CreateAndRegisterDevice("TERM", 6);
            _machine.CreateAndRegisterDevice("TERM", 7);

            _machine.ConnectionManager.OnActiveConsoleOutput += OnConsoleChar;

            byte[] data = File.ReadAllBytes(ImagePath);
            bool mounted = _machine.AttachDeviceFile("BD0", ImagePath, data, loadBootStrap: false);
            Assert.That(mounted, Is.True, $"failed to mount BIGDISK0-L on bd0: {_machine.LastAttachError}");

            _bootAddress = _machine.LoadBootStrapperFromDevice("BD0");
            Assert.That(_bootAddress, Is.GreaterThanOrEqualTo(0), "SMD raw block-0 boot did not load");

            // Wall-clock RTC pacing (what RetroCore.exe does), not the deterministic Test RTC.
            var devs = _machine.systemBus?.GetIODevices16();
            int flipped = 0;
            if (devs != null)
            {
                for (int i = 0; i < devs.Count; i++)
                    if (devs[i] is NDBusRTC rtc) { rtc.WallClockPacing = true; flipped++; }
            }
            TestContext.Out.WriteLine($"[{cpuType}] RTC->wall-clock (flipped {flipped}), batch={_batchCycles}");
        }

        private void Pump()
        {
            uint pc = _pumpedOnce ? 0u : (uint)_bootAddress;
            _pumpedOnce = true;
            _machine.Run(pc, _batchCycles);
        }

        /// <summary>Pumps the machine until the banner appears or the timeout expires.
        /// Samples the last N PCs in a ring buffer so a live-lock can be localised.</summary>
        private bool RunUntilBanner(string marker, int timeoutMs, uint[] pcRing, ref int pcRingPos)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                Pump();
                uint pc = _machine.cpu?.CpuRegisters?.PC ?? 0;
                pcRing[pcRingPos] = pc;
                pcRingPos = (pcRingPos + 1) % pcRing.Length;
                if (ConsoleText().Contains(marker)) return true;
                Thread.Yield();
            }
            return false;
        }

        private void RunAndReport(string cpuType, int timeoutMs)
        {
            BootMachine(cpuType);

            uint[] pcRing = new uint[64];
            int pcRingPos = 0;
            bool running = RunUntilBanner("SINTRAN III RUNNING", timeoutMs, pcRing, ref pcRingPos);

            TestContext.Out.WriteLine($"===== [{cpuType}] captured console =====");
            TestContext.Out.WriteLine(ConsoleText());
            TestContext.Out.WriteLine("=======================================");
            // (Page-table build behaviour is no longer instrumented from here: set the
            //  ND100_PT_TRACE environment variable to get the shadow page-table write
            //  trace that root-caused B26 - see Nd100PageTableTrace.cs.)
            TestContext.Out.WriteLine($"[{cpuType}] last {pcRing.Length} sampled PCs (octal):");
            var sb = new StringBuilder();
            for (int i = 0; i < pcRing.Length; i++)
            {
                int idx = (pcRingPos + i) % pcRing.Length;
                sb.Append(Convert.ToString(pcRing[idx], 8)).Append("B ");
            }
            TestContext.Out.WriteLine("  " + sb.ToString());

            Assert.That(running, Is.True, $"[{cpuType}] expected the 'SINTRAN III RUNNING' banner within {timeoutMs} ms");
        }

        // Control run: the CPU type the existing SINTRAN harness uses (ND100Machine default).
        [Test]
        public void Boot_Nd100Cx_To_SintranRunning()
        {
            RunAndReport("ND100CX", 300_000);
        }

        // The question: does the ND-110 instruction group break / live-lock the SINTRAN boot?
        // Timeout = 2x the ND100CX budget, as instructed.
        [Test]
        public void Boot_Nd110Cx_To_SintranRunning()
        {
            RunAndReport("ND110CX", 600_000);
        }

        // ND-120/CX variant. Mirrors the ND110CX test exactly (same image, same devices,
        // same timeout, same "SINTRAN III RUNNING -" anchor); ONLY the CPU type differs.
        //
        // NOTE: this is RetroCore-ONLY coverage. The C-side nd100x emulator CANNOT run
        // ND-120 at all - its CpuType enum (cpu_types.h) is
        // {ND1,ND4,ND10,ND100,ND100CE,ND100CX,ND110,ND110CE,ND110CX,ND110PCX} and
        // cpu_set_type_from_env() (cpu.c ~line 941) accepts only the ND100*/ND110*
        // spellings. There is no ND-120 identity to cross-check against, so this test is
        // its own oracle.
        [Test]
        public void Boot_Nd120Cx_To_SintranRunning()
        {
            RunAndReport("ND120CX", 600_000);
        }
    }
}
