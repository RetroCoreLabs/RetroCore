//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd110InstructionVerifyHarnessTests.cs
// PURPOSE: Boot the REAL TPE floppy as an ND-110CX and run the TPE "INSTRUCTION"
//          verify program headless. That program auto-identifies the CPU and
//          tests EVERY instruction - including the ND-110/CX-specific ones (the
//          S3SEG / bit-byte / bank group implemented in Instructions.ND110Specific.cs).
//          This is the end-to-end validation vehicle for Phase 4 (variant/CPU
//          identity) + Phase 5 (the ~25 stubbed instructions): a stub that traps
//          or computes the wrong result shows up as a reported test failure.
//
//   CRITICAL: the ND-110/CX instruction group is only registered when the CPU
//   presents as ND110CX (Instructions.cs). We therefore configure ND110CX BEFORE
//   attaching devices (SetCpuConfigValue + ApplyCpuConfig), like the CLI's
//   `cpu config --cpu=ND110CX` path.
//
// REGRESSION GATE: this fixture carries [Category("RegressionGate")] - it is the main
// ND-100/110 CPU regression gate. Besides the completion anchor it asserts that the SET
// of operations reporting "*** ERROR ***" matches the known-good baseline, so a new CPU
// defect cannot pass as green. See DOCS\ND100_REGRESSION_GATE.md.
//
// LONG-RUNNING integration test - [Explicit]. Run with:
//   dotnet test --filter "FullyQualifiedName~Nd110InstructionVerifyHarnessTests"
//
// Modeled on Nd100PagingTpeBootHarnessTests.cs (same boot/drive plumbing).
// ============================================================================

using System;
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
    [NonParallelizable]
    // REGRESSION GATE: this fixture is part of the ND-100/110 CPU regression gate. Run it (see
    // DOCS\ND100_REGRESSION_GATE.md) BEFORE and AFTER every CPU semantic change - the real ND
    // diagnostics catch flag/jump/byte defects that the C# unit tests do not.
    //   dotnet test Emulated.Tests\Emulated.Tests.csproj --filter "TestCategory=RegressionGate"
    [Category("RegressionGate")]
    // NOTE: run the two tests INDIVIDUALLY - each boots a full ND-100 machine and multiple full boots in
    // one test-host process interfere (same known limitation as Nd100PagingTpeBootHarnessTests; the second
    // boot comes up with an empty console). Both pass on their own; a combined run fails the second.
    [Explicit("Long-running full-system boot: boots TPE from floppy as ND-110CX/ND-120CX and runs the INSTRUCTION verify. Run tests individually.")]
    public class Nd110InstructionVerifyHarnessTests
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
                Assert.Ignore($"TPE floppy image '{FloppyImageName}' not found - skipping the INSTRUCTION harness.");

            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);

            // A still-stubbed instruction has Debug.Assert(false); the default trace listener FailFast-
            // crashes the test host (uncatchable) instead of surfacing WHICH instruction. Swap in a
            // listener that THROWS so the drive-loop's try/catch reports the trapping opcode + disasm.
            System.Diagnostics.Trace.Listeners.Clear();
            System.Diagnostics.Trace.Listeners.Add(new ThrowingTraceListener());

            // NUnit reuses ONE fixture instance for all tests, so clear the shared console per test. Without
            // this the ND-110 test's output stayed in `_console`, and by the time the ND-120 test ran the
            // per-iteration ConsoleText()/Contains() over the bloated buffer starved the wall-clock drive
            // loop, so ND-120 saw an EMPTY window and failed "expected ND-120/CX" - the batch-only flake.
            lock (_consoleLock) _console.Clear();

            _img = img!;
        }

        // Build + boot the machine as the given CPU variant. Called per-test so ND-110CX and
        // ND-120CX each get their own fixture. The CPU config must be applied BEFORE devices are
        // attached because ApplyCpuConfig rebuilds cpu+memory (this is what registers the S3SEG /
        // bit-byte / bank instruction group that the INSTRUCTION program exercises).
        private void BootMachine(string cpuType)
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            Assert.That(_machine.SetCpuConfigValue("cpu", cpuType), Is.True, $"set cpu={cpuType}");
            Assert.That(_machine.ApplyCpuConfig(), Is.True, $"apply {cpuType} config");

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

        // Turns Debug.Assert(false) / Trace.Fail (used by unimplemented instruction stubs) into a
        // catchable exception instead of a FailFast that crashes the whole test host.
        private sealed class ThrowingTraceListener : System.Diagnostics.TraceListener
        {
            public override void Fail(string? message) => throw new Exception("Debug.Assert/Trace.Fail: " + message);
            public override void Fail(string? message, string? detail) => throw new Exception("Debug.Assert/Trace.Fail: " + message + " / " + detail);
            public override void Write(string? message) { }
            public override void WriteLine(string? message) { }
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

        private void Type(string text, bool enter = true)
        {
            for (int i = 0; i < text.Length; i++)
                _machine.SerialDataOutput(text[i]);
            if (enter) _machine.SerialDataOutput('\r');
        }

        // ─────────────────────────────────────────────────────────────────────
        // Boot the TPE floppy as ND-110CX / ND-120CX and run the INSTRUCTION verify
        // program (it auto-identifies the CPU and tests every instruction group).
        // The CPU must be identified as the expected variant and the suite must run
        // all 9 levels to completion with no error, no abort, and no stub trap.
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void InstructionVerify_Nd110Cx_AllGroupsPass()
        {
            BootMachine("ND110CX");
            RunInstructionVerify("ND-110/CX");
        }

        [Test]
        public void InstructionVerify_Nd120Cx_AllGroupsPass()
        {
            BootMachine("ND120CX");
            RunInstructionVerify("ND-120/CX");
        }

        // ─────────────────────────────────────────────────────────────────────
        // DIAGNOSTIC (not a gate): boot TPE, run INSTRUCTION, and capture EVERY ADDD/SUBD the
        // real diagnostic executes - descriptors (D1/D2 for both operands, decoded), the operand
        // FIELD WORDS before execution, the resulting op1 field, and whether the instruction took
        // the skip (P+2) or the error (P+1) return. The BCD subtest builds its descriptors at run
        // time from a parameter block, so this is the only way to see what it actually tests.
        // Correlates each invocation with the console position so the *** ERROR *** lines can be
        // matched to the invocation that produced them.
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void Dump_Bcd_AddSub_Invocations()
        {
            BootMachine("ND110CX");

            var log = new StringBuilder();
            int captured = 0;
            // Pre-execution snapshot of the two operand fields, filled by phase 0 and printed by phase 1.
            string preText = null;

            RetroCore.CPU.ND100.Instructions.DecimalOpTrace =
                (mnemonic, cpu, a, d, x, t, phase, skipped) =>
                {
                    if (captured > 4000) return;
                    if (phase == 0)
                    {
                        preText = mnemonic + " @cons=" + ConsoleLength()
                                + "  op1 D1=" + a.ToString("X4") + " D2=" + d.ToString("X4") + " " + Describe(d)
                                + " [" + FieldWords(cpu, a, d) + "]"
                                + "  op2 D1=" + x.ToString("X4") + " D2=" + t.ToString("X4") + " " + Describe(t)
                                + " [" + FieldWords(cpu, x, t) + "]";
                    }
                    else
                    {
                        log.Append(preText);
                        log.Append("  => op1=[").Append(FieldWords(cpu, a, d)).Append("] ")
                           .Append(skipped ? "SKIP(P+2)" : "ERR(P+1)").Append('\n');
                        captured++;
                    }
                };

            try
            {
                Assert.That(RunUntil("TPE>", 60_000), Is.True, "boot: reached the TPE> prompt");
                Type("INSTRUCTION");
                var sw0 = System.Diagnostics.Stopwatch.StartNew();
                while (sw0.ElapsedMilliseconds < 15_000)
                {
                    _machine.Run(0u, BatchCycles);
                    Thread.Sleep(1);
                    if (ConsoleText().Contains("Version")) break;
                }
                Thread.Sleep(5);
                Type("run");

                var sw = System.Diagnostics.Stopwatch.StartNew();
                int lastLen = ConsoleLength();
                int idleTicks = 0;
                while (sw.ElapsedMilliseconds < 180_000)
                {
                    _machine.Run(0u, BatchCycles);
                    Thread.Sleep(1);
                    int len = ConsoleLength();
                    if (len == lastLen) { if (++idleTicks >= 60) { _machine.SerialDataOutput('\r'); idleTicks = 0; } }
                    else { lastLen = len; idleTicks = 0; }
                    string cur = ConsoleText();
                    if (cur.Contains("ABORTED") || cur.Contains("The tests are now looping")) break;
                }
            }
            finally
            {
                RetroCore.CPU.ND100.Instructions.DecimalOpTrace = null;
            }

            string outp = ConsoleText();
            string dump = Environment.GetEnvironmentVariable("BCD_DUMP");
            string body = "===== ADDD/SUBD invocations (" + captured + ") =====\n" + log.ToString()
                        + "\n===== CONSOLE =====\n" + outp + "\n";
            if (dump != null) File.WriteAllText(dump, body);
            TestContext.Out.WriteLine(body);
            Assert.Pass("captured " + captured + " ADDD/SUBD invocations");
        }

        /// <summary>Decodes a packed-decimal descriptor word D2 into a readable field list.</summary>
        /// <param name="d2">The descriptor second word.</param>
        /// <returns>A short human-readable decode of D2.</returns>
        private static string Describe(ushort d2)
        {
            int len = d2 & 0x1F;
            int dp = (d2 >> 5) & 0x1F;
            int round = (d2 >> 10) & 1;
            int sf = (d2 >> 11) & 7;
            int lr = (d2 >> 15) & 1;
            return "(L=" + len + " dp=" + dp + " r=" + round + " sf=" + sf + " lr=" + lr + ")";
        }

        /// <summary>Reads the packed-BCD field words of an operand and formats them as hex.</summary>
        /// <param name="cpu">The CPU whose alternative page table addresses the operand.</param>
        /// <param name="d1">The operand word address.</param>
        /// <param name="d2">The operand descriptor.</param>
        /// <returns>Space-separated hex words covering the byte-aligned field.</returns>
        private static string FieldWords(RetroCore.CPU.ND100.CpuND100 cpu, ushort d1, ushort d2)
        {
            int len = d2 & 0x1F;
            if (len == 0) return "L0";
            int lr = (d2 >> 15) & 1;
            int m = len + (len & 1);              // byte-aligned nibble extent
            int words = (m + (lr != 0 ? 2 : 0) + 3) >> 2;
            if (words <= 0) words = 1;
            var sb = new StringBuilder();
            for (int i = 0; i < words; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(((ushort)cpu.ReadVirtualMemory((uint)(d1 + i),
                    RetroCore.CPU.ND100.CpuND100.PageTable.AlternativePageTable)).ToString("X4"));
            }
            return sb.ToString();
        }

        private void RunInstructionVerify(string expectedId)
        {
            Assert.That(RunUntil("TPE>", 60_000), Is.True, "boot: reached the TPE> prompt");

            string prog = Environment.GetEnvironmentVariable("TPE_PROG");
            if (string.IsNullOrWhiteSpace(prog)) prog = "INSTRUCTION";

            int at = ConsoleLength();
            Type(prog);
            // give it time to load + print its banner
            var sw0 = System.Diagnostics.Stopwatch.StartNew();
            while (sw0.ElapsedMilliseconds < 15_000)
            {
                _machine.Run(0u, BatchCycles);
                Thread.Sleep(1);
                string t = ConsoleText();
                if (t.Length > at && (t.Substring(at).Contains("Version") || t.Substring(at).Contains("No such") || t.Substring(at).Contains("NO SUCH")))
                    break;
            }

            // Try to RUN it (TPE test programs run via "run").
            Thread.Sleep(5);
            Type("run");

            // Drive the FULL suite, nudging any prompt with CR, capturing all output.
            // "End of test" prints PER instruction group (not at the very end), so it is NOT a
            // stop marker. We run to a fixed budget or "ABORTED". A stubbed instruction still has
            // Debug.Assert(false); in a Debug build that THROWS when the program reaches it - catch
            // it and report the CPU P + disassembly so we know exactly which stub to implement next.
            // TPE_DUMP: incrementally write the growing console to this file so an UNCATCHABLE crash
            // (StackOverflow / native) still leaves the last-seen state on disk for diagnosis.
            string dumpPath = Environment.GetEnvironmentVariable("TPE_DUMP");

            var sw = System.Diagnostics.Stopwatch.StartNew();
            int lastLen = ConsoleLength();
            int idleTicks = 0;
            string trapInfo = null;
            int dumpCounter = 0;
            while (sw.ElapsedMilliseconds < 180_000)
            {
                if (dumpPath != null && (++dumpCounter % 5 == 0))
                    try { File.WriteAllText(dumpPath, ConsoleText()); } catch { }
                try
                {
                    _machine.Run(0u, BatchCycles);
                }
                catch (Exception ex)
                {
                    var r = _machine.cpu.CpuRegisters;
                    ushort p = 0;
                    try { p = (ushort)((RetroCore.CPU.ND100.Registers)r).currentRegisters.P; } catch { }
                    string diss = "";
                    try { var d = _machine.Dbg_Cpu.Disassemble(p, (uint)(p + 1)); foreach (var kv in d) { diss = kv.Value; break; } } catch { }
                    trapInfo = $"TRAP/exception at P={Numeric.Num2Str(p)}: {ex.GetType().Name}: {ex.Message}\n  disasm: {diss}";
                    break;
                }
                Thread.Sleep(1);

                int len = ConsoleLength();
                if (len == lastLen)
                {
                    if (++idleTicks >= 60) { _machine.SerialDataOutput('\r'); idleTicks = 0; }
                }
                else { lastLen = len; idleTicks = 0; }

                // "The tests are now looping" prints once all 9 levels finish and the program restarts -
                // our clean-completion anchor. Stop there instead of driving a full 180s of re-looping
                // (which needlessly stresses the test host).
                string cur = ConsoleText();
                if (cur.Contains("ABORTED") || cur.Contains("The tests are now looping"))
                    break;
            }

            string output = ConsoleText();
            TestContext.Out.WriteLine("===== INSTRUCTION verify captured console =====");
            TestContext.Out.WriteLine(output);
            TestContext.Out.WriteLine("==============================================");
            if (trapInfo != null)
                TestContext.Out.WriteLine("[TRAP] " + trapInfo);

            // The program must have IDENTIFIED the CPU as ND-110/CX (proves the variant/CPU-identity
            // path presents correctly) and run its instruction-group suite to completion with NO error,
            // NO abort, and NO stub trap. "The tests are now looping" is printed once all 9 test levels
            // finish and the program restarts - our clean-completion anchor.
            // expectedId is passed by the caller: ND-120/CX sets VERSN's T bit 15 (§7a.1) so the
            // program prints "ND-120/CX"; ND-110CX prints "ND-110/CX".
            Assert.That(trapInfo, Is.Null, "an instruction stub trapped during the verify run: " + trapInfo);
            Assert.That(output, Does.Contain(expectedId), $"INSTRUCTION identified the CPU as {expectedId}");
            Assert.That(output, Does.Not.Contain("ABORTED"), "INSTRUCTION verify must not abort");
            Assert.That(output, Does.Contain("The tests are now looping").IgnoreCase
                .Or.Contain("Running Tests on Level 9"),
                "INSTRUCTION verify ran all levels to completion (looping/Level 9 reached)");

            // REGRESSION GATE: reaching "looping" is not enough - TPE prints
            //   *** ERROR ***  Operation was: <OP>  Time: ...
            // for every instruction whose result diverges. Those lines do NOT abort the program, so
            // without this check a CPU regression would sail through as a green test. We therefore
            // compare the SET of failing operation names against the known-good baseline recorded in
            // DOCS\ND100_REGRESSION_GATE.md. Any operation outside the baseline = a NEW regression.
            // Do NOT extend the baseline to silence a failure - fix the CPU (or, if the baseline
            // genuinely improved, SHRINK it and update the doc).
            AssertNoNewTpeErrors(output);
        }

        /// <summary>
        /// Known-good TPE INSTRUCTION baseline: the only operations allowed to report
        /// <c>*** ERROR ***</c>. NOW EMPTY - the run is completely clean on both ND-110/CX and
        /// ND-120/CX.
        /// <para>
        /// History: the baseline used to be <c>{ "ADDD", "SUBD" }</c> (verified 2026-07-20 at commit
        /// 508385c0b). That was a REAL defect, found by capturing TPE's runtime descriptors with
        /// <see cref="Dump_Bcd_AddSub_Invocations"/>: TPE issues ADDD/SUBD with BOTH operand fields
        /// EMPTY (descriptor length 0), and the decimal engine unconditionally took the error return
        /// (P+1) for any empty first operand instead of skipping (P+2) when the result is zero. Fixed
        /// in Instructions.DecimalInstructions.cs (empty op1 = zero-digit capacity, so only a NONZERO
        /// result overflows), and the baseline SHRUNK accordingly. NEVER grow this list to silence a
        /// failure - see DOCS\ND100_REGRESSION_GATE.md.
        /// </para>
        /// </summary>
        private static readonly string[] BaselineErrorOperations = { };

        /// <summary>
        /// Scans the captured TPE console for <c>*** ERROR ***  Operation was: OP</c> lines and
        /// fails if any operation outside <see cref="BaselineErrorOperations"/> appears.
        /// </summary>
        /// <param name="output">The full captured console text of the INSTRUCTION run.</param>
        private static void AssertNoNewTpeErrors(string output)
        {
            const string Marker = "Operation was:";
            var unexpected = new System.Collections.Generic.List<string>();
            int idx = output.IndexOf(Marker, StringComparison.Ordinal);
            while (idx >= 0)
            {
                int start = idx + Marker.Length;
                // Skip the separating spaces, then take the operation token up to the next space.
                while (start < output.Length && (output[start] == ' ' || output[start] == '\t')) start++;
                int end = start;
                while (end < output.Length && output[end] != ' ' && output[end] != '\t'
                       && output[end] != '\r' && output[end] != '\n') end++;
                if (end > start)
                {
                    string op = output.Substring(start, end - start);
                    bool known = false;
                    for (int i = 0; i < BaselineErrorOperations.Length; i++)
                        if (string.Equals(op, BaselineErrorOperations[i], StringComparison.Ordinal)) { known = true; break; }
                    // Record each NEW failing operation only once, so the message stays readable.
                    if (!known && !unexpected.Contains(op)) unexpected.Add(op);
                }
                idx = output.IndexOf(Marker, end, StringComparison.Ordinal);
            }

            Assert.That(unexpected, Is.Empty,
                "TPE INSTRUCTION reported *** ERROR *** for operation(s) outside the known-good baseline ("
                + string.Join(", ", BaselineErrorOperations) + "): " + string.Join(", ", unexpected)
                + " - this is a REAL CPU regression. See DOCS\\ND100_REGRESSION_GATE.md.");
        }
    }
}
