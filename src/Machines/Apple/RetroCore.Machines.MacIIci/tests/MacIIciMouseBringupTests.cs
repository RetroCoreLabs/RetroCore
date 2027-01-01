//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Chips.Apple.ADB;
using RetroCore.Machines.MacIIci;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// Bring-up diagnostics for the LLE ADB mouse path (real 342S0440-B PIC firmware bit-banging
    /// the ADB bus on RA2/RA3 ↔ <see cref="ADBBus"/> line-level protocol).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The mouse path is a long funnel:
    /// host VIA CB1/CB2 → firmware assembles an ADB command → firmware bit-bangs RA2 →
    /// <see cref="ADBBus.LineChangeW"/> frames attention + decodes the command → <c>AdbTalk</c> /
    /// <c>HandleMouseTalk</c> builds the movement packet → <c>TimerTick</c> clocks the response back
    /// onto RA3 → firmware → VIA → System. If the mouse doesn't track, exactly ONE of those stages
    /// is the first to read zero. This explicit test boots the real ROM with the PIC firmware,
    /// injects mouse deltas the way the SDL host does (<see cref="MacIIciMachine.MovePointer"/>),
    /// and dumps the per-stage counters so the break point is data, not a guess.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class MacIIciMouseBringupTests
    {
        private static readonly string RomRoot = RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineHome(typeof(MacIIciMachine));
        private static readonly string FwPath = Path.Combine(RetroCore.Testing.RepoFolders.Package("RetroCore.Chips.Apple"), "tests", "Harness", "Firmware", "342s0440-b.bin");

        private static bool RomAvailable() => Directory.Exists(Path.Combine(RomRoot, "ROMs"));

        /// <summary>
        /// LLE-ADB real-rate bring-up: boot with the PIC firmware advanced at its REAL rate of 459 kHz
        /// (the rate that breaks InitADB) and locate where the ADB device-scan chain stalls — does the
        /// firmware drive RA2 at all, does the ROM reach/stick at the InitADB busy-wait (ROM+0xA8E6),
        /// and what do the ADB funnel counters show. This is the data that must drive the LLE fix so the
        /// boot completes InitADB AND the mouse/keyboard work at the accurate PIC rate.
        /// </summary>
        [Test]
        [Explicit("Boots at the REAL PIC rate and locates where the LLE-ADB InitADB device-scan stalls.")]
        [Timeout(300_000)]
        public void RealRom_Boot_LleAdbRealRate_InitAdbStall_Diagnostic()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            byte[] fw = File.ReadAllBytes(FwPath);

            // Run to InitADB at BOTH the over-tick (boot-working) and the real PIC rate, and compare the
            // host↔firmware bridge traffic — this shows WHAT the ROM sends the firmware and where the two
            // diverge (why the firmware polls at the over-tick but idles at the real rate).
            const double RealPicInstrPerHostTick = AppleADBModemPic.InstructionCycleHz / 25_000_000.0; // 459 kHz / 25 MHz
            TestContext.Out.WriteLine("=== over-tick (4.0/cycle, boot WORKS) ===");
            RunToInitAdbAndDump(fw, 4.0);
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== real PIC rate (0.037/cycle, boot HANGS) ===");
            RunToInitAdbAndDump(fw, RealPicInstrPerHostTick);
            Assert.Pass("LLE-ADB host↔firmware bridge comparison captured");
        }

        /// <summary>
        /// Boot diskless to the InitADB window at a given PIC step-rate and dump the host↔firmware bridge
        /// traffic + the ADB funnel + the firmware's RA2 edge widths.
        /// </summary>
        private static void RunToInitAdbAndDump(byte[] fw, double picRate)
        {
            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = fw,
                AdbPicInstrPerHostTick = picRate,
            });
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();

            ADBBus adb = machine.AdbBus;
            AppleADBModemPic? pic = machine.AdbModem as AppleADBModemPic;
            adb.DbgEdgeState = new int[200];
            adb.DbgEdgeDtime = new int[200];
            adb.DbgEdgeCount = 0;

            const uint InitAdbWaitOff = 0x0A8E6u;
            const long Budget = 40_000_000L;
            long step = 0; long firstAtWait = 0; long stuckSteps = 0; uint maxOff = 0;
            while (step < Budget)
            {
                uint off = (machine.Cpu68030.State.PC - 0x40000000u) & 0x7FFFFu;
                if (off > maxOff && off < 0x70000u) maxOff = off;
                if (off == InitAdbWaitOff) { if (firstAtWait == 0) firstAtWait = step; stuckSteps++; }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }

            TestContext.Out.WriteLine($"  maxROMoff=0x{maxOff:X5}  InitADBwait firstReached@{firstAtWait:N0} spin={stuckSteps:N0}");
            TestContext.Out.WriteLine($"  HOST→fw bytes={pic?.DbgHostBytes}  fw→HOST bytes={pic?.DbgHostBytesOut}  " +
                $"CB1edges={pic?.DbgCb1Rising}  newactionChanges={pic?.DbgNewActionChanges} (last={pic?.DbgLastNewAction})");
            TestContext.Out.WriteLine($"  ADB funnel: LineChanges={adb.DbgLineChanges} Attentions={adb.DbgAttentions} " +
                $"Commands={adb.DbgCommands} lastCmd=0x{adb.DbgLastCommand:X2} ResponseBits={adb.DbgResponseBits}");
            int widest = 0;
            for (int i = 0; i < adb.DbgEdgeCount; i++) if (adb.DbgEdgeDtime![i] > widest) widest = adb.DbgEdgeDtime[i];
            System.Text.StringBuilder sb = new System.Text.StringBuilder("  first RA2 edges: ");
            for (int i = 0; i < Math.Min(24, adb.DbgEdgeCount); i++) sb.Append($"{adb.DbgEdgeState![i]}:{adb.DbgEdgeDtime![i]} ");
            TestContext.Out.WriteLine(sb.ToString());
            TestContext.Out.WriteLine($"  widest RA2 dtime={widest} (attention needs ≥1200)");
        }

        /// <summary>
        /// Decisive root-cause probe: while booting at the over-tick rate (which "works"), build a
        /// histogram of the PIC program counter sampled ONLY while the firmware is holding the ADB
        /// line LOW (AdbLineOut == true). The hypothesis under test: the wide "attention" low pulse
        /// the HLE <see cref="ADBBus"/> decodes is NOT a genuine ADB-command send by the firmware,
        /// but the firmware idling in its main newaction-poll loop (function_002/005/006/007,
        /// ROM 0x00E-0x047) with RA2 left low while it waits for the host to advance newaction. If
        /// the histogram is dominated by those low addresses (and never visits the ADB-send routines
        /// function_057/063 at 0x164/0x1A0), the over-tick "attention" is a timing artifact, not real
        /// ADB — which is why mouse/keyboard never work even at the over-tick rate.
        /// </summary>
        [Test]
        [Explicit("Histograms the PIC PC while the ADB line is held low to prove the over-tick 'attention' is the idle loop, not a real ADB send.")]
        [Timeout(300_000)]
        public void RealRom_Boot_PicPcHistogram_WhileLineLow_Diagnostic()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            byte[] fw = File.ReadAllBytes(FwPath);

            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = fw,
                AdbPicInstrPerHostTick = 4.0, // over-tick — the rate that "boots"
            });
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();

            AppleADBModemPic? pic = machine.AdbModem as AppleADBModemPic;
            Assert.That(pic, Is.Not.Null, "PIC firmware modem must be active");

            // 512-word program space → 512-bucket histogram of the PC while the line is held low.
            long[] lowHist = new long[512];
            long lowSamples = 0;
            ulong lastPicSteps = pic!.PicInstructionsExecuted;

            const long Budget = 40_000_000L;
            long step = 0;
            while (step < Budget)
            {
                bool lineLow = pic.AdbLineOut; // true = firmware pulling the open-drain ADB line low
                ushort pc = pic.Pic.Registers.State.PC;
                // Sample only when a PIC instruction actually advanced this outer step AND the line is low,
                // so the histogram counts firmware time-in-routine, not host idle spinning.
                ulong nowSteps = pic.PicInstructionsExecuted;
                if (lineLow && nowSteps != lastPicSteps)
                {
                    if (pc < lowHist.Length) lowHist[pc]++;
                    lowSamples++;
                }
                lastPicSteps = nowSteps;

                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }

            TestContext.Out.WriteLine($"PIC-line-low samples = {lowSamples:N0} (PIC instrs executed while RA2 low)");
            // Print the hottest 20 PCs.
            for (int top = 0; top < 20; top++)
            {
                int bestPc = -1; long best = 0;
                for (int i = 0; i < lowHist.Length; i++) { if (lowHist[i] > best) { best = lowHist[i]; bestPc = i; } }
                if (bestPc < 0) break;
                TestContext.Out.WriteLine($"  PC 0x{bestPc:X3}  count={best:N0}  ({(100.0 * best / Math.Max(1, lowSamples)):F1}%)");
                lowHist[bestPc] = 0; // remove for next pass
            }
            TestContext.Out.WriteLine("Main poll/idle loop = 0x00E-0x047; ADB-send routines = function_057 @0x164, function_063 @0x1A0.");
            Assert.Pass("PIC PC-while-line-low histogram captured");
        }

        /// <summary>
        /// Decides the fix direction: is the real-PIC-rate InitADB a genuine LOGIC deadlock, or merely
        /// ~108× too slow to finish within the normal budget? Runs at the real rate with a LARGE budget
        /// and reports whether the boot ever advances past the InitADB-wait region (maxROMoff climbs above
        /// the wait-loop neighbourhood) — i.e. whether InitADB eventually completes given enough time.
        /// </summary>
        [Test]
        [Explicit("Runs the real PIC rate with a large budget to distinguish a logic deadlock from pure slowness.")]
        [Timeout(600_000)]
        public void RealRom_Boot_LleAdbRealRate_BigBudget_SpeedVsDeadlock()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            byte[] fw = File.ReadAllBytes(FwPath);

            const double RealPicInstrPerHostTick = AppleADBModemPic.InstructionCycleHz / 25_000_000.0;
            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = fw,
                AdbPicInstrPerHostTick = RealPicInstrPerHostTick,
            });
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();

            const uint InitAdbWaitOff = 0x0A8E6u;
            const long Budget = 300_000_000L;
            long step = 0; long spinAtWait = 0; uint maxOff = 0; long lastReportMax = 0;
            while (step < Budget)
            {
                uint off = (machine.Cpu68030.State.PC - 0x40000000u) & 0x7FFFFu;
                if (off < 0x70000u && off > maxOff) maxOff = off;
                if (off == InitAdbWaitOff) spinAtWait++;
                if (step % 50_000_000L == 0 && step != lastReportMax)
                {
                    TestContext.Out.WriteLine($"  @step {step,13:N0}  maxROMoff=0x{maxOff:X5}  spinAtWait={spinAtWait:N0}");
                    lastReportMax = step;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }
            TestContext.Out.WriteLine($"FINAL @step {step:N0}: maxROMoff=0x{maxOff:X5}  spinAtWait={spinAtWait:N0}");
            TestContext.Out.WriteLine("  (over-tick maxROMoff within 40M was 0x6EAF6; if InitADB completes, boot advances FAR past it)");
            Assert.Pass("speed-vs-deadlock captured");
        }

        /// <summary>
        /// Names the ADB Manager state-machine handlers: captures A0 (= *(0x130,A3), the current state
        /// handler) at the jmp (A0) ROM+0xA45C, recording the sequence of distinct handler addresses with
        /// first-hit step + count, at over-tick vs real rate. Where the real-rate sequence stalls (a handler
        /// that's entered but whose successor never appears) is the stuck ADB state.
        /// </summary>
        [Test]
        [Explicit("Captures the ADB Manager state-handler sequence (*(0x130,A3)) at both rates to find the stuck state.")]
        [Timeout(300_000)]
        public void RealRom_Boot_AdbStateMachine_Trajectory_Diagnostic()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            byte[] fw = File.ReadAllBytes(FwPath);
            const double RealPicInstrPerHostTick = AppleADBModemPic.InstructionCycleHz / 25_000_000.0;
            foreach (double rate in new[] { 4.0, RealPicInstrPerHostTick })
            {
                MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig
                {
                    AdbModem = AdbModemImplementation.PicFirmware,
                    AdbPicFirmware = fw,
                    AdbPicInstrPerHostTick = rate,
                });
                Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
                machine.Reset();
                TestContext.Out.WriteLine(rate == 4.0 ? "=== OVER-TICK ===" : "=== REAL RATE ===");

                System.Collections.Generic.List<uint> order = new System.Collections.Generic.List<uint>();
                System.Collections.Generic.Dictionary<uint, long> cnt = new System.Collections.Generic.Dictionary<uint, long>();
                System.Collections.Generic.Dictionary<uint, long> firstAt = new System.Collections.Generic.Dictionary<uint, long>();
                long step = 0; const long Budget = 70_000_000L; long jmpTotal = 0;
                while (step < Budget)
                {
                    uint off = (machine.Cpu68030.State.PC - 0x40000000u) & 0x7FFFFu;
                    if (off == 0x0A45Cu)
                    {
                        uint a0 = machine.Cpu68030.State.A0;
                        jmpTotal++;
                        if (!cnt.ContainsKey(a0)) { cnt[a0] = 0; firstAt[a0] = step; order.Add(a0); }
                        cnt[a0]++;
                    }
                    if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                    step++;
                }
                TestContext.Out.WriteLine($"  jmp(A0)@0xA45C total={jmpTotal:N0}, distinct handlers={order.Count}");
                int shown = 0;
                foreach (uint a0 in order)
                {
                    if (shown++ >= 24) { TestContext.Out.WriteLine("    ..."); break; }
                    uint o = (a0 - 0x40000000u) & 0x7FFFFu;
                    string tag = a0 >= 0x40000000u ? $"ROM+0x{o:X5}" : $"RAM 0x{a0:X8}";
                    TestContext.Out.WriteLine($"    {tag,-16} (A0=0x{a0:X8}) firstStep={firstAt[a0],14:N0} count={cnt[a0]:N0}");
                }
            }
            Assert.Pass("state-machine trajectory captured");
        }

        /// <summary>
        /// Finds the ADB transaction primitive: captures A1 (= *(0x5F0), the primitive entry) at the
        /// jsr (A1) ROM+0xAA48, the raw *(0x5F0) vector, and whether control ever returns (ROM+0xAA4A).
        /// Run at the real rate where the first transaction hangs — this names the routine to disassemble.
        /// </summary>
        [Test]
        [Explicit("Captures *(0x5F0) ADB transaction-primitive address + whether it returns, at the real rate.")]
        [Timeout(300_000)]
        public void RealRom_Boot_AdbTransactionPrimitive_Locate_Diagnostic()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            byte[] fw = File.ReadAllBytes(FwPath);
            const double RealPicInstrPerHostTick = AppleADBModemPic.InstructionCycleHz / 25_000_000.0;
            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = fw,
                AdbPicInstrPerHostTick = RealPicInstrPerHostTick,
            });
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();

            long step = 0; const long Budget = 80_000_000L;
            long jsrCount = 0, retCount = 0; uint firstA1 = 0; long firstJsrStep = -1;
            uint vec5F0 = 0;
            while (step < Budget)
            {
                uint off = (machine.Cpu68030.State.PC - 0x40000000u) & 0x7FFFFu;
                if (off == 0x0AA48u)
                {
                    if (firstJsrStep < 0)
                    {
                        firstJsrStep = step;
                        firstA1 = machine.Cpu68030.State.A1;
                        // *(0x5F0).w — long pointer at low-mem 0x5F0 (CPU-visible).
                        vec5F0 = ((uint)machine.Cpu68030.ReadByteForDebugger(0x5F0u) << 24)
                               | ((uint)machine.Cpu68030.ReadByteForDebugger(0x5F1u) << 16)
                               | ((uint)machine.Cpu68030.ReadByteForDebugger(0x5F2u) << 8)
                               | machine.Cpu68030.ReadByteForDebugger(0x5F3u);
                    }
                    jsrCount++;
                }
                else if (off == 0x0AA4Au) retCount++; // instruction right after jsr (A1) — proves it returned
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }
            TestContext.Out.WriteLine($"jsr(A1)@0xAA48: count={jsrCount}  firstStep={(firstJsrStep < 0 ? "never" : firstJsrStep.ToString("N0"))}");
            TestContext.Out.WriteLine($"  A1 (primitive entry) = 0x{firstA1:X8}   *(0x5F0) = 0x{vec5F0:X8}");
            TestContext.Out.WriteLine($"  returned to 0xAA4A   = {retCount} times {(retCount == 0 ? "<-- PRIMITIVE NEVER RETURNS" : "")}");
            Assert.Pass("primitive located");
        }

        /// <summary>
        /// Clean ORDERED PC trace at the real rate to resolve the contradiction (scan busy-clear @0xA96E
        /// never hit, yet the CPU sits at the post-scan wait @0xA8E6). Records first-hit step + count + the
        /// first full PC (to reveal the 0x40000000 vs 0x40800000 ROM mirror) for the key scan-flow PCs.
        /// </summary>
        [Test]
        [Explicit("Ordered first-hit/count trace of the ADB scan-flow PCs at the real rate.")]
        [Timeout(300_000)]
        public void RealRom_Boot_AdbScanFlow_OrderedTrace_Diagnostic()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            byte[] fw = File.ReadAllBytes(FwPath);
            const double RealPicInstrPerHostTick = AppleADBModemPic.InstructionCycleHz / 25_000_000.0;
            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = fw,
                AdbPicInstrPerHostTick = RealPicInstrPerHostTick,
            });
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();

            // Key scan-flow ROM offsets (masked to 512 KB).
            uint[] targets = { 0x0A8E0u, 0x0A8F8u, 0x0A90Au, 0x0AA22u, 0x0A912u, 0x0A8E6u, 0x0A96Eu, 0x0A97Au, 0x0A988u };
            string[] names = { "0xA8E0 bsr-scan", "0xA8F8 scan-entry", "0xA90A poll-call", "0xAA22 primitive",
                               "0xA912 probe-tst", "0xA8E6 WAIT", "0xA96E busy-clear", "0xA97A retry-pass", "0xA988 FindNext" };
            long[] firstStep = new long[targets.Length];
            long[] count = new long[targets.Length];
            uint[] firstFullPc = new uint[targets.Length];
            for (int i = 0; i < firstStep.Length; i++) firstStep[i] = -1;

            long step = 0; const long Budget = 80_000_000L;
            while (step < Budget)
            {
                uint pc = machine.Cpu68030.State.PC;
                uint off = (pc - 0x40000000u) & 0x7FFFFu;
                for (int i = 0; i < targets.Length; i++)
                {
                    if (off == targets[i])
                    {
                        if (firstStep[i] < 0) { firstStep[i] = step; firstFullPc[i] = pc; }
                        count[i]++;
                        break;
                    }
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }

            TestContext.Out.WriteLine($"REAL RATE ordered scan-flow trace ({step:N0} steps):");
            for (int i = 0; i < targets.Length; i++)
            {
                TestContext.Out.WriteLine($"  {names[i],-20} firstStep={(firstStep[i] < 0 ? "never" : firstStep[i].ToString("N0")),14}  count={count[i],12:N0}  firstPC=0x{firstFullPc[i]:X8}");
            }
            Assert.Pass("ordered scan-flow trace captured");
        }

        /// <summary>
        /// Captures the actual device-poll RESPONSE byte the host evaluates inside ADB_ServiceDeviceScan —
        /// at the initial probe (`tst (A0)+` ROM+0xA912, A0=response buffer) and the service-loop poll
        /// (`tst (A0)` ROM+0xA9A8) — with the polled address (0x16F,A3) and the byte at A0, over-tick vs
        /// real rate. The deadlock is "the poll byte never goes 0 (empty) at the real rate"; this shows the
        /// exact non-empty value and which address(es) keep reporting data.
        /// </summary>
        [Test]
        [Explicit("Captures the ADB poll-response byte (data vs empty) at both PIC rates to expose the deadlock value.")]
        [Timeout(300_000)]
        public void RealRom_Boot_AdbPollResponseByte_Diagnostic()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            byte[] fw = File.ReadAllBytes(FwPath);
            const double RealPicInstrPerHostTick = AppleADBModemPic.InstructionCycleHz / 25_000_000.0;
            foreach (double rate in new[] { 4.0, RealPicInstrPerHostTick })
            {
                MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig
                {
                    AdbModem = AdbModemImplementation.PicFirmware,
                    AdbPicFirmware = fw,
                    AdbPicInstrPerHostTick = rate,
                });
                Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
                machine.Reset();
                TestContext.Out.WriteLine(rate == 4.0 ? "=== OVER-TICK ===" : "=== REAL RATE ===");
                long step = 0; const long Budget = 60_000_000L; int logged = 0;
                while (step < Budget && logged < 40)
                {
                    uint off = (machine.Cpu68030.State.PC - 0x40000000u) & 0x7FFFFu;
                    if (off == 0x0A912u || off == 0x0A9A8u)
                    {
                        var s = machine.Cpu68030.State;
                        byte addr = machine.Cpu68030.ReadByteForDebugger(s.A3 + 0x16Fu);
                        byte resp = machine.Cpu68030.ReadByteForDebugger(s.A0);
                        TestContext.Out.WriteLine($"  @{step,11:N0} {(off == 0x0A912u ? "PROBE " : "SERVICE")} addr=0x{addr:X2} A0=0x{s.A0:X8} resp=0x{resp:X2}{(resp == 0 ? " (EMPTY)" : " (DATA)")}");
                        logged++;
                    }
                    if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                    step++;
                }
                TestContext.Out.WriteLine($"  (logged {logged})");
            }
            Assert.Pass("poll-response bytes captured");
        }

        /// <summary>
        /// Decisive flow probe: counts how often the CPU reaches the ADB scan entry (ROM+0xA8F8) and the
        /// busy-clear (ROM+0xA96E) at over-tick vs real rate. The scan is what clears the InitADB busy bit;
        /// if 0xA96E is hit at over-tick but never at the real rate, the divergence is "the (re-entered)
        /// scan never reaches its completion" — pointing at the ISR that re-invokes it, not the SR path.
        /// </summary>
        [Test]
        [Explicit("Counts ADB scan-entry (0xA8F8) and busy-clear (0xA96E) hits at both PIC rates.")]
        [Timeout(300_000)]
        public void RealRom_Boot_AdbScanCompletionCounters_Diagnostic()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            byte[] fw = File.ReadAllBytes(FwPath);
            const double RealPicInstrPerHostTick = AppleADBModemPic.InstructionCycleHz / 25_000_000.0;
            foreach (double rate in new[] { 4.0, RealPicInstrPerHostTick })
            {
                MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig
                {
                    AdbModem = AdbModemImplementation.PicFirmware,
                    AdbPicFirmware = fw,
                    AdbPicInstrPerHostTick = rate,
                });
                Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
                machine.Reset();
                long scanEntry = 0, busyClear = 0; long step = 0; const long Budget = 60_000_000L;
                while (step < Budget)
                {
                    uint off = (machine.Cpu68030.State.PC - 0x40000000u) & 0x7FFFFu;
                    if (off == 0x0A8F8u) scanEntry++;
                    else if (off == 0x0A96Eu) busyClear++;
                    if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                    step++;
                }
                TestContext.Out.WriteLine($"{(rate == 4.0 ? "OVER-TICK" : "REAL RATE")}: scanEntry(0xA8F8)={scanEntry:N0}  busyClear(0xA96E)={busyClear:N0}");
            }
            Assert.Pass("scan completion counters captured");
        }

        /// <summary>
        /// Histograms the 68030 PC (ROM offset) over the real-rate run to find the ADB interrupt handler /
        /// transaction primitive — the code that actually decides "device present" and drives newaction.
        /// The tight wait at 0xA8E6 dominates; the NEXT-hottest ROM regions are the ISR + primitive to read
        /// in Ghidra. Excludes the 0xA8E6/0xA8EC wait pair so the real work surfaces.
        /// </summary>
        [Test]
        [Explicit("Histograms the 68030 PC at the real PIC rate to locate the ADB ISR / transaction primitive.")]
        [Timeout(300_000)]
        public void RealRom_Boot_Cpu68030PcHistogram_RealRate_Diagnostic()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            byte[] fw = File.ReadAllBytes(FwPath);

            const double RealPicInstrPerHostTick = AppleADBModemPic.InstructionCycleHz / 25_000_000.0;
            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = fw,
                AdbPicInstrPerHostTick = RealPicInstrPerHostTick,
            });
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();

            // Bucket the FULL 68030 PC (RAM + ROM) by 16-byte granularity over the ADB-stall window.
            // The ADB Manager / ISR runs from RAM (PCs ~0x0002xxxx-0x0006xxxx), so a ROM-only filter misses it.
            System.Collections.Generic.Dictionary<uint, long> hist = new System.Collections.Generic.Dictionary<uint, long>();
            long samples = 0;
            const long Budget = 60_000_000L;
            long step = 0; long startWindow = 28_000_000L;
            while (step < Budget)
            {
                if (step >= startWindow)
                {
                    uint bucket = machine.Cpu68030.State.PC & ~0xFu;
                    hist.TryGetValue(bucket, out long c); hist[bucket] = c + 1; samples++;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }

            TestContext.Out.WriteLine($"68030 PC samples = {samples:N0}");
            for (int top = 0; top < 30; top++)
            {
                uint best = 0; long bestC = 0;
                foreach (var kv in hist) { if (kv.Value > bestC) { bestC = kv.Value; best = kv.Key; } }
                if (bestC == 0) break;
                string tag = best >= 0x40000000u ? $"ROM+0x{((best - 0x40000000u) & 0x7FFFFu):X5}" : $"RAM 0x{best:X8}";
                TestContext.Out.WriteLine($"  {tag,-16} (PC=0x{best:X8})  count={bestC:N0}  ({(100.0 * bestC / Math.Max(1, samples)):F1}%)");
                hist[best] = 0;
            }
            Assert.Pass("68030 PC histogram captured");
        }

        /// <summary>
        /// Timeline trace of the host↔firmware newaction handshake at the real PIC rate, windowed around
        /// the InitADB busy-wait (ROM+0xA8E6). Logs each newaction transition with the firmware's response
        /// since the previous transition (PIC PC, bytes shifted to host, IRQ state, attentions/commands),
        /// so the exact step where the handshake freezes (newaction stuck at 1) becomes data, not theory.
        /// </summary>
        [Test]
        [Explicit("Traces the newaction handshake timeline at the real PIC rate to localize the InitADB stall.")]
        [Timeout(300_000)]
        public void RealRom_Boot_NewActionHandshakeTimeline_Diagnostic()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            byte[] fw = File.ReadAllBytes(FwPath);

            const double RealPicInstrPerHostTick = AppleADBModemPic.InstructionCycleHz / 25_000_000.0;
            foreach (double rate in new[] { 4.0, RealPicInstrPerHostTick })
            {
                TestContext.Out.WriteLine(rate == 4.0 ? "=== OVER-TICK (boots) ===" : "=== REAL RATE (hangs) ===");
                MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig
                {
                    AdbModem = AdbModemImplementation.PicFirmware,
                    AdbPicFirmware = fw,
                    AdbPicInstrPerHostTick = rate,
                });
                Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
                machine.Reset();
                AppleADBModemPic pic = (AppleADBModemPic)machine.AdbModem!;
                ADBBus adb = machine.AdbBus;

                const uint InitAdbWaitOff = 0x0A8E6u;
                const long Budget = 40_000_000L;
                long step = 0; long firstAtWait = 0;
                long lastNaChanges = 0; long lastBytesOut = 0; int logged = 0;
                while (step < Budget && logged < 60)
                {
                    uint off = (machine.Cpu68030.State.PC - 0x40000000u) & 0x7FFFFu;
                    if (off == InitAdbWaitOff && firstAtWait == 0) firstAtWait = step;

                    long na = pic.DbgNewActionChanges;
                    if (firstAtWait != 0 && na != lastNaChanges)
                    {
                        long bytesDelta = pic.DbgHostBytesOut - lastBytesOut;
                        TestContext.Out.WriteLine(
                            $"  step={step,11:N0} na→{pic.DbgLastNewAction} (#{na})  picPC=0x{pic.Pic.Registers.State.PC:X3}  " +
                            $"bytesOutΔ={bytesDelta}  totBytesOut={pic.DbgHostBytesOut}  CB1={pic.DbgCb1Rising}  " +
                            $"Att={adb.DbgAttentions} Cmd={adb.DbgCommands} lastCmd=0x{adb.DbgLastCommand:X2}");
                        lastNaChanges = na; lastBytesOut = pic.DbgHostBytesOut; logged++;
                    }

                    if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                    step++;
                }
                TestContext.Out.WriteLine($"  (InitADB wait first reached @ {firstAtWait:N0}; transitions logged={logged})");
                TestContext.Out.WriteLine("");
            }
            Assert.Pass("newaction handshake timeline captured");
        }

        /// <summary>
        /// Boot with the PIC firmware, inject a steady stream of mouse deltas, and report the
        /// LLE-path funnel counters at several checkpoints — locating the first stage that stays zero.
        /// </summary>
        [Test]
        [Explicit("Boots the real ROM and reports the ADB LLE mouse-path funnel counters.")]
        [Timeout(300_000)]
        public void RealRom_Boot_MousePathFunnel_Diagnostic()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }

            MacIIciMachineConfig config = new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = File.ReadAllBytes(FwPath),
            };
            MacIIciMachine machine = new MacIIciMachine(config);
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();

            ADBBus adb = machine.AdbBus;

            // Arm raw-edge capture so we can MEASURE the firmware's actual RA2 pulse widths (in PIC-step
            // units) and calibrate the attention/bit/SRQ thresholds to the firmware instead of guessing.
            adb.DbgEdgeState = new int[400];
            adb.DbgEdgeDtime = new int[400];
            adb.DbgEdgeCount = 0;

            const long Budget = 60_000_000L;
            const long InjectEvery = 50_000L;     // re-inject a delta often so HasPendingMouseData stays true
            const long ReportEvery = 10_000_000L;
            long step = 0;
            long nextInject = 1_000_000L;          // start injecting once the ROM is past early POST
            long nextReport = ReportEvery;
            int injectToggle = 0;

            while (step < Budget)
            {
                if (step >= nextInject)
                {
                    // Wiggle the mouse the way the SDL host does on SDL_MOUSEMOTION: small relative
                    // deltas, alternating direction so the movement is always "fresh" (a constant
                    // position would be coalesced away by HandleMouseTalk's last-packet dedup).
                    int d = (injectToggle++ & 1) == 0 ? 3 : -3;
                    machine.MovePointer(d, d, button1: false, button2: false);
                    nextInject += InjectEvery;
                }

                if (step >= nextReport)
                {
                    DumpFunnel(adb, step);
                    nextReport += ReportEvery;
                }

                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0)
                {
                    TestContext.Out.WriteLine($"  CPU stopped/halted at step {step:N0}");
                    break;
                }
                step++;
            }

            DumpFunnel(adb, step);

            // Dump the measured RA2 edge stream (state, dtime-in-PIC-steps). The widest dtimes are the
            // attention pulses; the bimodal short/long dtimes inside a command are the "1"/"0" bit cells.
            // Calibrate ADBBus AdbShort/AdbLong/AdbSrq + the attention(1200)/Tsync(90)/bit(90) thresholds
            // to THESE numbers — this is the firmware (reference) telling us its real timing.
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine($"RA2 EDGE STREAM (first {adb.DbgEdgeCount} edges, state:dtime in PIC-steps):");
            System.Text.StringBuilder sb = new System.Text.StringBuilder("  ");
            int maxDtime = 0;
            for (int i = 0; i < adb.DbgEdgeCount; i++)
            {
                sb.Append($"{adb.DbgEdgeState![i]}:{adb.DbgEdgeDtime![i]} ");
                if (adb.DbgEdgeDtime[i] > maxDtime) maxDtime = adb.DbgEdgeDtime[i];
                if ((i + 1) % 12 == 0) { TestContext.Out.WriteLine(sb.ToString()); sb.Clear(); sb.Append("  "); }
            }
            if (sb.Length > 2) TestContext.Out.WriteLine(sb.ToString());
            TestContext.Out.WriteLine($"  widest dtime = {maxDtime} PIC-steps (this is the attention pulse width)");

            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("FUNNEL READING:");
            TestContext.Out.WriteLine("  DbgLineChanges == 0  → firmware never drove RA2 (PIC not bit-banging / not clocked / TRIS).");
            TestContext.Out.WriteLine("  Attentions    == 0  → RA2 edges seen but pulse widths never frame an attention (TIMEBASE mismatch — tune _picStepsPerTick or AdbShort/Long/Srq).");
            TestContext.Out.WriteLine("  Commands      == 0  → attention framed but 8 command bits never decode (bit-cell timing off).");
            TestContext.Out.WriteLine("  MouseTalks    == 0  → command decodes but never a mouse TALK reg0 with fresh data (addr/autopoll, or delta dedup).");
            TestContext.Out.WriteLine("  ResponseBits  == 0  → mouse packet built but TimerTick never clocked it back (Clock cadence / SetTimer units).");
            Assert.Pass("mouse-path funnel captured — read the counters above");
        }

        /// <summary>
        /// REAL-RATE engaged ADB-waveform capture: boot at the true PIC rate, arm the RA2 edge capture only
        /// AFTER the firmware starts engaging the host transaction (~28.3M steps, where the InitADB scan is
        /// active and the firmware reaches function_060/061/063), and dump a dtime histogram of the captured
        /// edges. This is the ground truth of the firmware's REAL pulse widths (in PIC-step units) so the
        /// ADBBus attention/Tsync/bit thresholds (currently 2 MHz-tick-derived: attention≥1200, Tsync/bit≥90)
        /// can be calibrated to what the firmware actually emits — the remaining real-rate InitADB blocker
        /// (ADB funnel Attentions=0/Commands=0).
        /// </summary>
        [Test]
        [Explicit("Real-rate: capture the firmware's ENGAGED RA2 pulse widths to calibrate the ADBBus thresholds.")]
        [Timeout(300_000)]
        public void RealRom_Boot_EngagedAdbEdgeWidths_RealRate_Diagnostic()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            byte[] fw = File.ReadAllBytes(FwPath);

            const double RealPicInstrPerHostTick = AppleADBModemPic.InstructionCycleHz / 25_000_000.0;
            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = fw,
                AdbPicInstrPerHostTick = RealPicInstrPerHostTick,
            });
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();
            ADBBus adb = machine.AdbBus;
            AppleADBModemPic pic = (AppleADBModemPic)machine.AdbModem!;

            const long Budget = 45_000_000L;
            const long ArmAt = 28_400_000L;  // just after the InitADB wait/engagement begins
            long step = 0;
            bool armed = false;
            while (step < Budget)
            {
                if (!armed && step >= ArmAt)
                {
                    // Arm a large edge capture now that the firmware is engaging the transaction.
                    adb.DbgEdgeState = new int[2000];
                    adb.DbgEdgeDtime = new int[2000];
                    adb.DbgEdgeCount = 0;
                    armed = true;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
                if (armed && adb.DbgEdgeCount >= adb.DbgEdgeState!.Length) break;
            }

            int n = adb.DbgEdgeCount;
            TestContext.Out.WriteLine($"Captured {n} RA2 edges (real rate, armed @ {ArmAt:N0}). PIC instrs={pic.PicInstructionsExecuted:N0}");
            TestContext.Out.WriteLine($"ADB funnel: Att={adb.DbgAttentions} Cmd={adb.DbgCommands} lastCmd=0x{adb.DbgLastCommand:X2}");

            // Bucket the dtime per state (0=low pulse width, 1=high pulse width) into log-ish bins.
            int[] edges = { 5, 10, 20, 40, 80, 160, 320, 640, 1200, 2400, 5000, 20000, 100000, int.MaxValue };
            long[,] hist = new long[2, edges.Length];
            for (int i = 0; i < n; i++)
            {
                int st = adb.DbgEdgeState![i] != 0 ? 1 : 0;
                int dt = adb.DbgEdgeDtime![i];
                int b = 0; while (b < edges.Length - 1 && dt > edges[b]) b++;
                hist[st, b]++;
            }
            for (int st = 0; st < 2; st++)
            {
                System.Text.StringBuilder sb = new System.Text.StringBuilder($"  state={st} ({(st == 0 ? "LOW/asserted" : "HIGH/idle")}) dtime buckets: ");
                for (int b = 0; b < edges.Length; b++)
                {
                    if (hist[st, b] == 0) continue;
                    string lbl = b == edges.Length - 1 ? $">{edges[b - 1]}" : $"≤{edges[b]}";
                    sb.Append($"{lbl}:{hist[st, b]}  ");
                }
                TestContext.Out.WriteLine(sb.ToString());
            }

            // Print the first 60 edges verbatim so the attention/sync/bit sequence is visible.
            System.Text.StringBuilder raw = new System.Text.StringBuilder("  first edges: ");
            for (int i = 0; i < Math.Min(60, n); i++) raw.Append($"{adb.DbgEdgeState![i]}:{adb.DbgEdgeDtime![i]} ");
            TestContext.Out.WriteLine(raw.ToString());
            Assert.Pass("engaged ADB edge widths captured");
        }

        /// <summary>
        /// REAL-RATE firmware PC histogram over the engaged window: which 342S0440-B routines actually run
        /// while the InitADB scan is active? Key landmarks — main poll 0x00E-0x047, shift-OUT-to-host
        /// function_009 @0x065, shift-IN-from-host function_011 @0x077, host-byte receive function_060/061
        /// @0x18B/0x191, ADB-send function_057 @0x164 / function_063 @0x1A0, ADB bit-bang function_022/023
        /// @0x09C/0x09E, reset @0x1FF. If the histogram never visits 0x164/0x1A0/0x09C the firmware is NOT
        /// dispatching a real ADB command (the reframed real-rate blocker).
        /// </summary>
        [Test]
        [Explicit("Real-rate firmware PC histogram over the engaged window to see if it ever reaches the ADB send.")]
        [Timeout(300_000)]
        public void RealRom_Boot_FirmwarePcHistogram_RealRate_Diagnostic()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            byte[] fw = File.ReadAllBytes(FwPath);

            const double RealPicInstrPerHostTick = AppleADBModemPic.InstructionCycleHz / 25_000_000.0;
            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = fw,
                AdbPicInstrPerHostTick = RealPicInstrPerHostTick,
            });
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();
            AppleADBModemPic pic = (AppleADBModemPic)machine.AdbModem!;

            long[] hist = new long[512];
            long samples = 0;
            ulong lastPicSteps = pic.PicInstructionsExecuted;
            const long Budget = 45_000_000L;
            const long StartWindow = 28_400_000L;
            long step = 0;
            while (step < Budget)
            {
                if (step >= StartWindow)
                {
                    ulong nowSteps = pic.PicInstructionsExecuted;
                    if (nowSteps != lastPicSteps)
                    {
                        ushort pc = pic.Pic.Registers.State.PC;
                        if (pc < hist.Length) hist[pc]++;
                        samples++;
                    }
                    lastPicSteps = nowSteps;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }

            TestContext.Out.WriteLine($"Firmware PC samples (real rate, window @ {StartWindow:N0}) = {samples:N0}");
            // Range coverage: did it reach the ADB-send / bit-bang routines at all?
            long inAdbSend = 0, inBitBang = 0, inMainPoll = 0, inShiftIn = 0, inShiftOut = 0, inRecv = 0, atReset = 0;
            for (int pc = 0; pc < hist.Length; pc++)
            {
                long c = hist[pc];
                if (c == 0) continue;
                if (pc >= 0x00E && pc <= 0x064) inMainPoll += c;
                if (pc >= 0x065 && pc <= 0x076) inShiftOut += c;
                if (pc >= 0x077 && pc <= 0x085) inShiftIn += c;
                if (pc >= 0x09C && pc <= 0x0C4) inBitBang += c;
                if (pc >= 0x0C5 && pc <= 0x136) inRecv += c;       // function_029 ADB-line receive
                if ((pc >= 0x164 && pc <= 0x18A) || (pc >= 0x1A0 && pc <= 0x1FE)) inAdbSend += c;
                if (pc == 0x1FF) atReset += c;
            }
            TestContext.Out.WriteLine($"  mainPoll(0x00E-064)={inMainPoll:N0}  shiftOut(0x065-076)={inShiftOut:N0}  " +
                $"shiftIn(0x077-085)={inShiftIn:N0}  bitBang(0x09C-0C4)={inBitBang:N0}  adbRecv(0x0C5-136)={inRecv:N0}  " +
                $"adbSend(0x164/0x1A0)={inAdbSend:N0}  reset(0x1FF)={atReset:N0}");
            // Top 24 PCs.
            for (int top = 0; top < 24; top++)
            {
                int bestPc = -1; long best = 0;
                for (int i = 0; i < hist.Length; i++) { if (hist[i] > best) { best = hist[i]; bestPc = i; } }
                if (bestPc < 0) break;
                TestContext.Out.WriteLine($"  PC 0x{bestPc:X3}  count={best,10:N0}  ({(100.0 * best / Math.Max(1, samples)):F1}%)");
                hist[bestPc] = 0;
            }
            Assert.Pass("firmware PC histogram captured");
        }

        /// <summary>
        /// REAL-RATE ADB command DECODE trace: lower the ADBBus attention threshold so framing can START at
        /// the firmware's real bit-bang widths (measured: attention-low≈489, sync-high≈247, bit cells≈22/11
        /// PIC-steps — far below the 2 MHz-derived 1200/90 defaults), arm the (state,dtime,lineState,command)
        /// capture at the engaged window, and print the framing progression. This shows whether a real ADB
        /// command (e.g. Talk R3 to addr 2/3) actually decodes and to WHAT value — the data needed to set the
        /// real calibration so the firmware's commands reach the HLE keyboard/mouse and they respond.
        /// </summary>
        [Test]
        [Explicit("Real-rate: lower the ADB attention threshold and trace how the firmware's command frames + decodes.")]
        [Timeout(300_000)]
        public void RealRom_Boot_AdbCommandDecodeTrace_RealRate_Diagnostic()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            byte[] fw = File.ReadAllBytes(FwPath);

            const double RealPicInstrPerHostTick = AppleADBModemPic.InstructionCycleHz / 25_000_000.0;
            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = fw,
                AdbPicInstrPerHostTick = RealPicInstrPerHostTick,
            });
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();
            ADBBus adb = machine.AdbBus;

            // Calibrate the RECEIVE thresholds to the firmware's measured PIC-step widths so framing can start.
            // attention-low≈489 → frame at ≥200; sync/start-high≈247 → ≥60; bit decode threshold guessed at 16
            // (between the ≈11 short-high and whatever the long-high is — the trace will reveal the real split).
            adb.CalResetTicks = 4000;
            adb.CalAttentionTicks = 200;
            adb.CalTsyncTicks = 60;
            adb.CalBitTicks = 16;
            adb.CalT1tTicks = 150;

            const long Budget = 45_000_000L;
            const long ArmAt = 28_400_000L;
            long step = 0;
            bool armed = false;
            while (step < Budget)
            {
                if (!armed && step >= ArmAt)
                {
                    adb.DbgEdgeState = new int[400];
                    adb.DbgEdgeDtime = new int[400];
                    adb.DbgEdgeLineState = new int[400];
                    adb.DbgEdgeCommand = new int[400];
                    adb.DbgEdgeCount = 0;
                    adb.DbgAttentions = 0; adb.DbgCommands = 0;
                    armed = true;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
                if (armed && adb.DbgEdgeCount >= adb.DbgEdgeState!.Length) break;
            }

            int n = adb.DbgEdgeCount;
            TestContext.Out.WriteLine($"Captured {n} edges. Attentions={adb.DbgAttentions} Commands={adb.DbgCommands} lastCmd=0x{adb.DbgLastCommand:X2}");
            // Print edges with the framing state so the attention→sync→8 bits→TStop progression is visible.
            string[] ls = { "Idle", "Att", "B0", "B1", "B2", "B3", "B4", "B5", "B6", "B7", "TStop", "WaitT1T", "RcvSB", "SrqND" };
            for (int i = 0; i < Math.Min(n, 160); i++)
            {
                int st = adb.DbgEdgeState![i];
                int dt = adb.DbgEdgeDtime![i];
                int lsv = adb.DbgEdgeLineState![i];
                int cmd = adb.DbgEdgeCommand![i];
                string lsName = lsv >= 0 && lsv < ls.Length ? ls[lsv] : lsv.ToString();
                TestContext.Out.WriteLine($"  [{i,3}] {(st == 0 ? "LOW " : "HIGH")} dt={dt,7} -> {lsName,-6} cmd=0x{cmd:X2}");
            }
            Assert.Pass("ADB command decode trace captured");
        }

        /// <summary>
        /// Quantify the host shift-out WINDOW vs the firmware read at the real rate: per InitADB cycle, measure
        /// how many host steps the VIA1 SR stays in shift-out mode (the window the firmware has to read the
        /// command on CB1) and whether the firmware reaches function_011 (PC 0x077) INSIDE that window. The
        /// hypothesis: at the real rate the window closes before the 108×-slower firmware gets there
        /// (DbgHostBytes=0). Compares over-tick (reads inside) vs real rate (misses).
        /// </summary>
        [Test]
        [Explicit("Measures the host VIA shift-out window vs when the firmware reaches function_011, both rates.")]
        [Timeout(300_000)]
        public void RealRom_Boot_ShiftOutWindowVsFirmwareRead_Diagnostic()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            byte[] fw = File.ReadAllBytes(FwPath);
            const double RealPicInstrPerHostTick = AppleADBModemPic.InstructionCycleHz / 25_000_000.0;
            foreach (double rate in new[] { 4.0, RealPicInstrPerHostTick })
            {
                MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig
                {
                    AdbModem = AdbModemImplementation.PicFirmware,
                    AdbPicFirmware = fw,
                    AdbPicInstrPerHostTick = rate,
                });
                Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
                machine.Reset();
                AppleADBModemPic pic = (AppleADBModemPic)machine.AdbModem!;
                var via1 = machine.Via1;

                long step = 0; const long Budget = 40_000_000L; const long Window = 28_300_000L;
                long windows = 0, totalWinLen = 0, maxWinLen = 0, curWinLen = 0;
                long fwReadInside = 0, fwReadOutside = 0;
                bool inSo = false; ushort lastPc = 0;
                while (step < Budget)
                {
                    if (step >= Window && via1 != null)
                    {
                        bool so = via1.SrModeIsShiftOut;
                        if (so && !inSo) { inSo = true; curWinLen = 0; }
                        if (so) curWinLen++;
                        if (!so && inSo)
                        {
                            inSo = false; windows++; totalWinLen += curWinLen;
                            if (curWinLen > maxWinLen) maxWinLen = curWinLen;
                        }
                        // Did the firmware enter function_011 (PC 0x077) this step?
                        ushort pc = pic.Pic.Registers.State.PC;
                        if (pc == 0x077 && lastPc != 0x077)
                        {
                            if (so) fwReadInside++;
                            else fwReadOutside++;
                        }
                        lastPc = pc;
                    }
                    if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                    step++;
                    if (windows > 4000) break;
                }
                TestContext.Out.WriteLine($"{(rate == 4.0 ? "OVER-TICK" : "REAL RATE")}: shift-out windows={windows:N0} " +
                    $"avgLen={(windows > 0 ? totalWinLen / windows : 0)} maxLen={maxWinLen} hostSteps  | " +
                    $"fn_011 reads INSIDE window={fwReadInside:N0}  OUTSIDE={fwReadOutside:N0}  HostBytes={pic.DbgHostBytes}");
            }
            Assert.Pass("shift-out window vs firmware read measured");
        }

        /// <summary>
        /// GROUND TRUTH alignment check: at the real rate, capture the sequence of command bytes the HOST
        /// shifts to the firmware (AppleADBModemPic.DbgLastHostCommand — the exact byte off the VIA SR) and the
        /// sequence ADBBus DECODES from the firmware's RA2 bit-bang (adb.DbgLastCommand). If the firmware
        /// relays faithfully and the decode is aligned, the two sequences match. Any consistent transform
        /// (bit-reverse, off-by-one, wrong threshold) shows the exact decode bug to fix so kbd@2 / mouse@3 get
        /// correctly addressed.
        /// </summary>
        [Test]
        [Explicit("Real-rate: compare the host-sent ADB command bytes vs what ADBBus decodes (alignment check).")]
        [Timeout(300_000)]
        public void RealRom_Boot_HostVsDecodedCommand_RealRate_Diagnostic()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            byte[] fw = File.ReadAllBytes(FwPath);
            const double RealPicInstrPerHostTick = AppleADBModemPic.InstructionCycleHz / 25_000_000.0;
            TestContext.Out.WriteLine("(host sends Talk R3 = 0x0F 0x1F 0x2F .. 0xFF — a correct decode reproduces those)");
            // LOW-EDGE decode + SMALL Tsync (the firmware's sync high is only ~22, so a high Tsync misses it
            // and the framing slips). Sweep the Tsync threshold; fresh machine per value.
            foreach (int tsync in new[] { 3, 5, 8, 12, 16 })
            {
                MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig
                {
                    AdbModem = AdbModemImplementation.PicFirmware,
                    AdbPicFirmware = fw,
                    AdbPicInstrPerHostTick = RealPicInstrPerHostTick,
                });
                Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
                machine.Reset();
                ADBBus adb = machine.AdbBus;
                adb.CalBitDecodeOnLowEdge = true;
                adb.CalBitLowTicks = 16;
                adb.CalTsyncTicks = tsync;
                adb.CalAttentionTicks = 200;
                int cal = tsync;

                System.Collections.Generic.List<byte> decodedCmds = new System.Collections.Generic.List<byte>();
                long lastDecodedCount = 0;
                const long Budget = 40_000_000L; long step = 0;
                while (step < Budget)
                {
                    if (adb.DbgCommands != lastDecodedCount)
                    {
                        lastDecodedCount = adb.DbgCommands;
                        if (decodedCmds.Count < 22) decodedCmds.Add((byte)adb.DbgLastCommand);
                    }
                    if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                    step++;
                    if (decodedCmds.Count >= 22) break;
                }

                System.Text.StringBuilder d = new System.Text.StringBuilder($"lowEdge Tsync={cal,2} decoded: ");
                for (int i = 0; i < decodedCmds.Count; i++) d.Append($"0x{decodedCmds[i]:X2} ");
                TestContext.Out.WriteLine(d.ToString());
            }
            Assert.Pass("bit-threshold sweep captured");
        }

        /// <summary>
        /// REGRESSION: the LIVE MOUSE works at the real PIC rate. Boots with the firmware at 459 kHz (the
        /// shipping default), injects mouse deltas the way the SDL host / the new <c>mouse.*</c> CLI commands
        /// do, and asserts the full ADB chain lights up: the host's Talk-R3 scan DECODES correctly (the mouse
        /// at addr 3 is addressed, <c>lastCmd</c> reaches 0x3C = Talk mouse reg0), the mouse RETURNS movement
        /// packets (<c>MouseTalks &gt; 0</c>), and those responses are CLOCKED BACK to the firmware
        /// (<c>ResponseBits &gt; 0</c>). Locks in the ADB line-level decode calibration
        /// (<c>ApplyFirmwareRateAdbCalibration</c>: low-edge bit decode + small Tsync).
        /// </summary>
        /// <remarks>
        /// The mouse is not asked for movement until the ROM has finished looking for devices that share
        /// an address, and that takes long: the ROM sets a counter of $33 at $4080A960
        /// (<c>MOVE.B #$33,$162(A3)</c>), counts it down at $4080A97E, and so moves each device away and back
        /// 50 times. Measured here: the 50 rounds run from 5.6 to 16.7 seconds after power-on, and the first
        /// Talk register 0 comes at 16.8 seconds (62.4 million instructions). The test waits in the machine's
        /// own time, because a number of instructions changes meaning when the processor's clocks change.
        /// </remarks>
        [Test]
        [Explicit("Real-rate live-mouse regression: asserts the mouse is addressed + responds at the true PIC rate.")]
        [Timeout(300_000)]
        public void RealRom_Boot_LiveMouse_RealRate_Works()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            byte[] fw = File.ReadAllBytes(FwPath);

            const double RealPicInstrPerHostTick = AppleADBModemPic.InstructionCycleHz / 25_000_000.0;
            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = fw,
                AdbPicInstrPerHostTick = RealPicInstrPerHostTick,
            });
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();
            ADBBus adb = machine.AdbBus;

            const double LimitSeconds = 25.0;   // machine time; the first mouse poll was measured at 16.8 s
            const long InjectEvery = 50_000L;
            long step = 0; long nextInject = 1_000_000L; int toggle = 0;
            while (machine.DeviceScheduler!.CurrentTime.Nanoseconds < LimitSeconds * 1e9
                && (adb.DbgMouseTalks == 0 || adb.DbgResponseBits == 0))
            {
                if (step >= nextInject)
                {
                    int d = (toggle++ & 1) == 0 ? 4 : -4;   // alternate so HandleMouseTalk never dedups it away
                    machine.MovePointer(d, d, button1: false, button2: false);
                    nextInject += InjectEvery;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }

            TestContext.Out.WriteLine($"Commands={adb.DbgCommands} lastCmd=0x{adb.DbgLastCommand:X2} " +
                $"MouseTalks={adb.DbgMouseTalks} ResponseBits={adb.DbgResponseBits} " +
                $"after {step:N0} instructions, {machine.DeviceScheduler!.CurrentTime.Nanoseconds / 1e9:F3} s");
            // The host's Talk-R3 scan must decode (the mouse address is reached) ...
            Assert.That(adb.DbgCommands, Is.GreaterThan(0), "no ADB commands decoded — the line-level framing is wrong");
            // ... the mouse must be TALKed for movement data (Talk addr 3 reg 0 = 0x3C) and return a packet ...
            Assert.That(adb.DbgMouseTalks, Is.GreaterThan(0), "mouse never returned a movement packet (not addressed / decode wrong)");
            // ... and the response must be clocked back to the firmware on RA3.
            Assert.That(adb.DbgResponseBits, Is.GreaterThan(0), "mouse response never clocked back (send-path timing)");
        }

        /// <summary>
        /// Real-rate END-TO-END mouse regression: boots the IIci to the Finder desktop (real PIC rate, SCSI
        /// disk), injects steady mouse motion, and asserts the System's <c>RawMouse</c> low-memory global
        /// (<c>0x082C</c>) actually MOVES.
        /// </summary>
        /// <remarks>
        /// This guards the bug <see cref="RealRom_Boot_LiveMouse_RealRate_Works"/> could NOT catch: that test
        /// only checks the SEND path (the mouse is addressed and responds), which stayed green even while the
        /// firmware forwarded 0xFF for every poll because the uncalibrated stop-to-start (Tlt) delay fell just
        /// past its RA3 read window — so the host received no movement data and the cursor never tracked. The
        /// fix recalibrated Tlt (ApplyFirmwareRateAdbCalibration: <c>CalTltTicks = 50</c>). With steady positive
        /// deltas the cursor drifts to the screen corner and clamps, so RawMouse settling away from its
        /// post-boot resting value proves real movement data reached the System end-to-end.
        /// </remarks>
        [Test]
        [Explicit("Real-rate end-to-end mouse: boots to desktop with SCSI and asserts RawMouse(0x082C) tracks injected motion.")]
        [Timeout(900_000)]
        public void RealRom_Boot_LiveMouse_MovesCursor_RealRate()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            string scsiImg = Path.Combine(RomRoot, "Media", "HardDisks", "hd1.img");
            if (!File.Exists(scsiImg)) { Assert.Ignore($"SCSI image not present: {scsiImg}"); }
            byte[] fw = File.ReadAllBytes(FwPath);

            const double RealPicInstrPerHostTick = AppleADBModemPic.InstructionCycleHz / 25_000_000.0;
            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = fw,
                AdbPicInstrPerHostTick = RealPicInstrPerHostTick,
            });
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();
            Assert.That(machine.Storage.MountFile(MacIIciMachine.ScsiSlotId, 0, scsiImg, readOnly: true), Is.True, "SCSI image must mount at ID 0");

            // Inject monotonic positive motion once the desktop is up. The autopoll only engages after the
            // Finder is running (measured ≈300M steps), so run a budget comfortably past that.
            long step = 0; long nextInject = 150_000_000L; int toggle = 0;
            uint rawMouseMoved = 0;
            while (step < 450_000_000L)
            {
                if (step >= nextInject)
                {
                    int n = toggle++;
                    machine.MovePointer(3 + (n % 5), 2 + (n % 3), button1: false, button2: false);
                    nextInject += 50_000L;
                }
                if (step >= 320_000_000L && (step % 1_000_000L) == 0)
                {
                    // Once past the engage point, latch the first RawMouse value that has moved off the
                    // post-boot resting position (0 before the System inits it, 0x000F000F = (15,15) after).
                    uint raw = ReadLongCpuVisibleLocal(machine, 0x082Cu);
                    if (raw != 0 && raw != 0x000F000F) { rawMouseMoved = raw; break; }
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) { break; }
                step++;
            }

            TestContext.Out.WriteLine($"RawMouse settled = 0x{rawMouseMoved:X8} after {step:N0} steps " +
                $"(MouseTalks={machine.AdbBus.DbgMouseTalks} ResponseBits={machine.AdbBus.DbgResponseBits})");
            Assert.That(rawMouseMoved, Is.Not.EqualTo(0u).And.Not.EqualTo(0x000F000Fu),
                "RawMouse(0x082C) never moved off its resting value — the firmware is not forwarding real mouse data to the System");
        }

        /// <summary>
        /// Read a big-endian 32-bit value from a CPU-visible (MMU-translated) logical address, returning 0 on
        /// any translation or access fault. Low-memory globals like RawMouse are MMU-mapped on the IIci, so a
        /// raw bus read can hit fill RAM — translate the logical address first.
        /// </summary>
        /// <param name="m">The machine whose CPU/bus to read.</param>
        /// <param name="logical">The logical (CPU-visible) address to read.</param>
        /// <returns>The big-endian long at <paramref name="logical"/>, or 0 on fault.</returns>
        internal static uint ReadLongCpuVisibleLocal(MacIIciMachine m, uint logical)
        {
            if (!m.Cpu68030.TryTranslateLogicalToPhysical(logical, true, out uint phys)) { return 0; }
            try
            {
                uint b0 = m.Bus.ReadMemory(phys);
                uint b1 = m.Bus.ReadMemory(phys + 1);
                uint b2 = m.Bus.ReadMemory(phys + 2);
                uint b3 = m.Bus.ReadMemory(phys + 3);
                return (b0 << 24) | (b1 << 16) | (b2 << 8) | b3;
            }
            catch
            {
                return 0;
            }
        }

        private static void DumpFunnel(ADBBus adb, long step)
        {
            TestContext.Out.WriteLine(
                $"@ step {step,12:N0}  LineChanges={adb.DbgLineChanges,8:N0}  " +
                $"Attentions={adb.DbgAttentions,6:N0}  Commands={adb.DbgCommands,6:N0}  " +
                $"lastCmd=0x{adb.DbgLastCommand:X2}  MouseTalks={adb.DbgMouseTalks,5:N0}  " +
                $"ResponseBits={adb.DbgResponseBits,7:N0}");
        }
    }
}
