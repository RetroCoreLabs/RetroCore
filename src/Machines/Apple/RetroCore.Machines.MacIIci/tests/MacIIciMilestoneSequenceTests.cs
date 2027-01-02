//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Apple.ADB;
using RetroCore.Chips.Apple.FDD.SWIM;
using RetroCore.CPU.PIC16C5x;
using RetroCore.Debugger.Abstractions.Symbols;
using NUnit.Framework;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// Milestone-sequence boot tracking: drives the real Mac IIci ROM and checks the boot
    /// passes the expected cold-boot waypoints (<see cref="MacIIciRom.ExpectedBootSequence"/>)
    /// IN ORDER, reporting the FIRST milestone it fails to reach and the actual PC the CPU
    /// ended up at — so a boot regression is identified immediately and precisely.
    /// </summary>
    /// <remarks>
    /// <para>Two entry points:</para>
    ///  - <see cref="MilestoneSequence_GreenPrefixGate"/> — a fast regression gate (NOT
    ///    [Explicit]) that asserts only the currently-passing milestone PREFIX, so CI stays
    ///    green; tighten <see cref="AssertedPrefixCount"/> as the boot improves.
    ///  - <see cref="MilestoneSequence_FullDiagnostic"/> — an [Explicit] full-sequence dump
    ///    of every milestone's reached/step status plus the single FIRST-DEVIATION line.
    /// <para>Both skip when the real ROM is absent.</para>
    /// </remarks>
    [TestFixture]
    public class MacIIciMilestoneSequenceTests
    {
        // Same known-good ROM directory the other IIci boot tests use.
        private static readonly string RomRoot = RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineHome(typeof(MacIIciMachine));

        // ROM mirror window the 68030 executes from: 0x40000000-0x4FFFFFFF (16 MB of 512 KB mirror).
        private const uint RomMirrorLow = 0x40000000u;
        private const uint RomMirrorHigh = 0x4FFFFFFFu;

        // Diagnostic exception machinery — from STATIC ROM analysis (Ghidra, 2026-06-11):
        //  - The gauntlet installs its own 68030 exception vector table at ROM+0x432B0 (loaded
        //    via `movec A0,VBR` at ROM+0x434F0). Each CPU exception vector points to a tiny stub
        //    at ROM+0x433B0..0x433FA that does `ori.w #(excType<<8),D7w` then `bra 0x434D6`:
        //      0x100=BusError 0x200=AddressError 0x300=IllegalInstr 0x400=ZeroDivide
        //      0x500=CHK 0x600=TRAPV 0x700=Privilege 0x800=Trace.
        //  - The common funnel ROM+0x434D6 (`bset #24,D7; move.l SP,D6`) falls straight into the
        //    gauntlet re-entry ROM+0x434E4. So a HIT on 0x434D6 means a CPU exception fired during
        //    the gauntlet (whereas 0x434E4 alone is the clean reset entry).
        //  - DiagMon (ROM+0x43D94) is the SCC diagnostic monitor; reached either after exceptions
        //    or via the `D0==3` dispatch at ROM+0x43A8A.
        // This is the "where does the code fall off the rails" instrument: catch the FIRST of
        // {exception funnel, DiagMon} and dump the last distinct PCs + the faulting stack frame.
        private const uint OffExceptionFunnel = 0x434D6u;
        private const uint OffDiagMonEntry = 0x43D94u;

        // How many leading milestones the GREEN gate asserts. History:
        //  - The 68030 PMMU page-frame split bug (ExtractPageAddress masked the frame by the
        //    accumulated index-bit count instead of TC.PS) collapsed the slot-0xB framebuffer
        //    early-termination descriptor to physical 0; its VRAM fill overwrote live code and
        //    the boot derailed to 0x55555555 just after PMMU-enable. Fixed in MmuTranslator/
        //    Mc68030Pmmu (matches MAME m68kmmu.h:441-442 + MC68030 manual Fig 5-20).
        //  - POST-FIX (2026-06-11): the garbage derail is GONE. The boot now runs with correct
        //    translation and ends cleanly in the DiagMon monitor (ROM+0x442D8) — the separate,
        //    documented classifier/box-ID routing issue — WITHOUT corruption. With correct
        //    translation the path changed and 0x4B86 (the old buggy-path MMU reload) is no
        //    longer hit. The deterministic, genuinely-reached prefix is index 0..8 (through
        //    VmBuild_WritePageDescriptor @ step ~7.7M). Raise this as the classifier routing is
        //    fixed and the boot reaches Boot_AttemptBoot / Happy Mac.
        private const int AssertedPrefixCount = 9;

        // Single-step budgets.
        private const long GateMaxSteps = 25_000_000L;       // margin over Boot_MountStartupVolume (~19.94M)
        private const long DiagnosticMaxSteps = 60_000_000L; // enough to reach late boot if it gets there
        private const long StallSettleSteps = 500_000L;      // same PC this long ⇒ treat as stalled/derailed

        /// <summary>
        /// Fast regression gate: asserts the boot reaches the currently-passing milestone
        /// prefix and reports the first milestone it misses (only failing if the miss is
        /// inside the asserted prefix, so CI stays green while the boot is incomplete).
        /// </summary>
        [Test]
        [Timeout(120_000)]
        public void MilestoneSequence_GreenPrefixGate()
        {
            if (!RomAvailable())
            {
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");
            }

            MilestoneRun run = RunMilestones(new MacIIciMachineConfig(), GateMaxSteps);
            TestContext.Out.WriteLine(run.Report);

            // Assert each milestone in the green prefix was reached; report which phase
            // regressed if one was not.
            for (int i = 0; i < AssertedPrefixCount && i < MacIIciRom.ExpectedBootSequence.Length; i++)
            {
                MacIIciRom.BootMilestone m = MacIIciRom.ExpectedBootSequence[i];
                Assert.That(run.ReachedStep[i], Is.GreaterThanOrEqualTo(0L),
                    $"Boot regressed: milestone [{i}] {m.Phase}/{m.Name} (ROM+0x{m.Offset:X5}) was never reached. " +
                    $"First deviation: {run.FirstDeviationSummary}");
            }
        }

        /// <summary>
        /// Full-sequence diagnostic: dumps every expected milestone's reached/step status, any
        /// failure-sink hits, and the single FIRST-DEVIATION line with the actual CPU PC.
        /// </summary>
        [Test]
        [Explicit("Full milestone-sequence boot diagnostic; runs the real ROM for tens of millions of instructions.")]
        [Timeout(900_000)]
        public void MilestoneSequence_FullDiagnostic()
        {
            if (!RomAvailable())
            {
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");
            }

            MilestoneRun run = RunMilestones(new MacIIciMachineConfig(), DiagnosticMaxSteps);
            TestContext.Out.WriteLine(run.Report);
            Assert.Pass("Milestone-sequence diagnostic captured.");
        }

        /// <summary>
        /// Captures the exact path into the diagnostic monitor: single-steps the real boot while
        /// keeping a ring of the most recent distinct PCs, and the instant it first reaches the
        /// exception funnel (ROM+0x434D6) or DiagMon (ROM+0x43D94) it dumps the ring, the
        /// exception type (D7 high byte), the dispatch code (D0), and the decoded CPU exception
        /// stack frame (the faulting PC + fault address).
        /// </summary>
        /// <remarks>
        /// <para>
        /// This is the "where does the boot fall off the rails" probe. If the funnel is reached
        /// via a BUS ERROR (D7 high byte = <c>0x01</c>) on an address MAME treats as open bus
        /// (returns 0), the printed fault address pins the offending unmapped access exactly.
        /// </para>
        /// <para>
        /// Stack reads use the physical bus (no MMU translation); on the IIci the diagnostic
        /// stack at <c>0x2000</c> is in identity-mapped low RAM, so the decoded frame is reliable.
        /// </para>
        /// </remarks>
        [Test]
        [Explicit("Captures the distinct-PC trail + faulting stack frame at the first exception funnel / DiagMon hit.")]
        [Timeout(900_000)]
        public void ExceptionFunnel_CapturePathIntoDiagMon()
        {
            if (!RomAvailable())
            {
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");
            }

            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig());
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True,
                $"loader must locate the IIci ROM under {RomRoot}\\ROMs.");
            machine.Reset();
            ISymbolProvider? sp = machine.Cpu68030.SymbolProvider;

            // Ring of the most recent DISTINCT PCs (the "last known good" trail into the trigger).
            const int RingSize = 96;
            uint[] ring = new uint[RingSize];
            int ringHead = 0;
            int ringCount = 0;
            uint lastRingPc = 0xFFFFFFFFu;

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=== Mac IIci exception-funnel / DiagMon path capture ===");

            long step = 0;
            bool triggered = false;
            while (step < DiagnosticMaxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                bool inRomMirror = pc >= RomMirrorLow && pc <= RomMirrorHigh;
                uint off = (pc - RomMirrorLow) & 0x7FFFFu;

                // Record each distinct PC (collapse tight same-PC spins to one entry).
                if (pc != lastRingPc)
                {
                    ring[ringHead] = pc;
                    ringHead = (ringHead + 1) % RingSize;
                    if (ringCount < RingSize)
                    {
                        ringCount++;
                    }
                    lastRingPc = pc;
                }

                bool atFunnel = inRomMirror && off == OffExceptionFunnel;
                bool atDiagMon = inRomMirror && off == OffDiagMonEntry;
                if (atFunnel || atDiagMon)
                {
                    triggered = true;
                    string trig = atFunnel ? "ExceptionFunnel (ROM+0x434D6 — a CPU exception fired)"
                                           : "DiagMonEntry (ROM+0x43D94 — diagnostic monitor)";
                    uint d7 = machine.Cpu68030.State.D7;
                    uint d0 = machine.Cpu68030.State.D0;
                    uint excType = (d7 >> 8) & 0xFFu;
                    uint sptr = ActiveA7(machine);

                    sb.AppendLine($"TRIGGER: {trig} at step {step:N0}");
                    sb.AppendLine($"  D0=0x{d0:X8}  D7=0x{d7:X8}  PPC(prev instr)={LabelPc(machine.Cpu68030.State.PPC, sp)}");
                    sb.AppendLine($"  exception type (D7 high byte) = 0x{excType:X2} -> {DecodeExcType(excType)}");
                    sb.AppendLine($"  active A7 (SP) = 0x{sptr:X8}  — CPU exception stack frame (physical reads):");
                    for (int k = 0; k < 12; k++)
                    {
                        uint a = sptr + (uint)(k * 4);
                        sb.AppendLine($"    [SP+0x{(k * 4),-2:X2}] @0x{a:X8} = 0x{ReadLongBE(machine, a):X8}");
                    }
                    // 68030 short exception frame: +0 SR(word), +2 PC(long), +6 vector/format word.
                    // (Bus/Address-error frames are longer; the +2 PC is still the resumed PC.)
                    ushort frmSr = ReadWordBE(machine, sptr);
                    uint frmPc = ReadLongBE(machine, sptr + 2);
                    ushort frmFmtVec = ReadWordBE(machine, sptr + 6);
                    sb.AppendLine($"  decoded short frame: SR=0x{frmSr:X4}  resumePC={LabelPc(frmPc, sp)}  " +
                                  $"format/vec=0x{frmFmtVec:X4} (vector#=0x{(frmFmtVec >> 2) & 0xFFu:X2})");
                    break;
                }

                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0)
                {
                    break;
                }
                step++;
            }

            // Dump the distinct-PC trail oldest -> newest (the last known-good ROM addresses).
            sb.AppendLine($"--- last {ringCount} distinct PCs before trigger (oldest -> newest) ---");
            int start = ringCount < RingSize ? 0 : ringHead;
            for (int i = 0; i < ringCount; i++)
            {
                int idx = (start + i) % RingSize;
                uint pc = ring[idx];
                sb.AppendLine($"  {LabelPc(pc, sp)} [{Region(pc)}]");
            }
            if (!triggered)
            {
                sb.AppendLine("NOTE: neither the exception funnel nor DiagMon was reached within the step budget.");
            }

            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("Exception-funnel path capture complete.");
        }

        // 68030 PMMU-enable return points. MAME 0.244 (full boot trace) runs the TWIN routine at
        // ROM+0x4BD8..0x4C1E (NOT 0x4B86) and its terminating `rts` at ROM+0x4C1E returns to live
        // 0x40809A0A → rts → 0x408001F4 (_InitZone, Memory Manager) → normal Mac boot. MAME NEVER
        // executes any diagnostic code (0x42930 DIAG_GATE / 0x43D94 DiagMon appear 0× in its trace).
        // So the IIci boot divergence is: after MMU-enable, MAME → Memory Manager; ours → classifier
        // → DIAG_GATE → DiagMon. These offsets let us trigger right at the MMU-enable rts and diff
        // our subsequent branch path against MAME's (9A0A, 01F4, 04B0, 04D4, 99F0, 9A00, CF08, …).
        private static readonly uint[] MmuEnableRtsOffsets = { 0x4C1Eu, 0x4BD6u, 0x4B86u };

        /// <summary>
        /// Captures our post-MMU-enable branch path to pin where it diverges from MAME's normal
        /// (Memory Manager) boot. Triggers at the first MMU-enable <c>rts</c>
        /// (<see cref="MmuEnableRtsOffsets"/>), prints the <c>rts</c> return address, then records
        /// the next distinct PCs so they can be diffed against MAME's reference sequence
        /// (<c>9A0A, 01F4, 04B0, 04D4, 99F0, 9A00, CF08, …</c>).
        /// </summary>
        /// <remarks>
        /// <para>
        /// MAME's <c>rts</c> returns to ROM+0x9A0A and proceeds into <c>_InitZone</c> at ROM+0x1F4.
        /// If our return address or subsequent path differs, the first divergent PC is the bug — the
        /// point at which our boot leaves the normal track and heads toward the diagnostic monitor.
        /// </para>
        /// </remarks>
        [Test]
        [Explicit("Captures our post-MMU-enable branch path to diff against MAME's normal boot.")]
        [Timeout(900_000)]
        public void Capture_PostMmuEnableDivergence()
        {
            if (!RomAvailable())
            {
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");
            }

            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig());
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True,
                $"loader must locate the IIci ROM under {RomRoot}\\ROMs.");
            machine.Reset();
            ISymbolProvider? sp = machine.Cpu68030.SymbolProvider;

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=== Mac IIci post-MMU-enable path capture (diff vs MAME normal boot) ===");

            // 1) Run until the PMMU actually turns on (MmuEnabled flips 0 -> 1). Our boot does NOT
            //    hit MAME's twin routine (0x4C1E/0x4BD6/0x4B86), so detect the real enable site by
            //    the flag transition and report the PC of the enabling pmove + a short PC trail.
            long step = 0;
            bool reached = false;
            uint hitOffset = 0;
            int prevMmu = machine.Cpu68030.State.MmuEnabled;
            const int Trail = 8;
            uint[] preTrail = new uint[Trail];
            int preHead = 0;
            uint preLast = 0xFFFFFFFFu;
            while (step < DiagnosticMaxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc != preLast)
                {
                    preTrail[preHead] = pc;
                    preHead = (preHead + 1) % Trail;
                    preLast = pc;
                }

                int mmu = machine.Cpu68030.State.MmuEnabled;
                if (prevMmu == 0 && mmu != 0)
                {
                    reached = true;
                    hitOffset = (pc - RomMirrorLow) & 0x7FFFFu;
                    break;
                }
                prevMmu = mmu;

                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0)
                {
                    break;
                }
                step++;
            }

            if (!reached)
            {
                sb.AppendLine($"PMMU never enabled (MmuEnabled stayed 0) within {step:N0} steps.");
                TestContext.Out.WriteLine(sb.ToString());
                Assert.Pass("capture done (MMU never enabled)");
                return;
            }

            // Show the few PCs leading into the enable (the enabling routine).
            sb.AppendLine("--- PCs leading into PMMU-enable (oldest -> newest) ---");
            for (int i = 0; i < Trail; i++)
            {
                int idx = (preHead + i) % Trail;
                if (preTrail[idx] != 0)
                {
                    sb.AppendLine($"    {LabelPc(preTrail[idx], sp)}");
                }
            }
            sb.AppendLine($"  MAME enables via pmove at ROM+0x4C06 (twin routine 0x4BD8..0x4C1E); rts at ROM+0x4C1E");

            uint sptr = ActiveA7(machine);
            uint retAddr = ReadLongBE(machine, sptr);
            // Full stack-pointer + mode dump — tests the "rts popped from the WRONG A7" hypothesis.
            // The 68030 selects A7 by SR bits S (supervisor) and M (master): S=0 -> USP; S=1,M=0 ->
            // ISP/SSP; S=1,M=1 -> MSP. If our active A7 (or its value) differs from MAME's, the rts
            // returns to the wrong place. Also show what the OTHER two stacks would have returned.
            uint usp = machine.Cpu68030.State.USP;
            uint ssp = machine.Cpu68030.State.SSP;
            uint msp = machine.Cpu68030.State.MSP;
            int sFlag = machine.Cpu68030.State.SupervisorFlag;
            int mFlag = machine.Cpu68030.State.MasterFlag;
            sb.AppendLine($"MMU-enable rts at ROM+0x{hitOffset:X5} reached @ step {step:N0}");
            sb.AppendLine($"  mode: SupervisorFlag={sFlag} MasterFlag={mFlag} " +
                          $"(active A7 = {(sFlag == 0 ? "USP" : (mFlag != 0 ? "MSP" : "SSP/ISP"))})");
            sb.AppendLine($"  USP=0x{usp:X8} SSP/ISP=0x{ssp:X8} MSP=0x{msp:X8}");
            sb.AppendLine($"  active SP=0x{sptr:X8}  rts return (top of active stack) = {LabelPc(retAddr, sp)}");
            sb.AppendLine($"  if popped from USP: {LabelPc(ReadLongBE(machine, usp), sp)}");
            sb.AppendLine($"  if popped from SSP/ISP: {LabelPc(ReadLongBE(machine, ssp), sp)}");
            sb.AppendLine($"  if popped from MSP: {LabelPc(ReadLongBE(machine, msp), sp)}");
            sb.AppendLine($"  MAME reference: rts return = 0x40809A0A (ROM+0x09A0A) → _InitZone ROM+0x001F4, SP=0x000D7C34");
            sb.AppendLine("--- our next distinct PCs after the rts (oldest -> newest) ---");

            // 2) Record the next N distinct PCs (the post-MMU path).
            const int Want = 140;
            uint last = 0xFFFFFFFFu;
            int got = 0;
            bool hitDiag = false;
            while (step < DiagnosticMaxSteps && got < Want)
            {
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0)
                {
                    break;
                }
                step++;
                uint pc = machine.Cpu68030.State.PC;
                if (pc == last)
                {
                    continue;
                }
                last = pc;
                uint off = (pc - RomMirrorLow) & 0x7FFFFu;
                bool inRom = pc >= RomMirrorLow && pc <= RomMirrorHigh;
                sb.AppendLine($"  [{got,3}] {LabelPc(pc, sp)} [{Region(pc)}]");
                got++;
                if (inRom && (off == OffDiagMonEntry || off == OffExceptionFunnel || off == 0x42930u))
                {
                    sb.AppendLine($"  >>> reached diagnostic routing (ROM+0x{off:X5}) — STOP");
                    hitDiag = true;
                    break;
                }
            }
            sb.AppendLine(hitDiag
                ? "RESULT: our path entered the diagnostic routing on this segment — diverged from MAME above."
                : "RESULT: captured the first post-MMU segment; compare against MAME 9A0A/01F4/04B0/04D4/99F0/9A00/CF08.");

            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("Post-MMU-enable path capture complete.");
        }

        /// <summary>
        /// Dumps our distinct-PC execution sequence through the diagnostic gauntlet (from the
        /// gauntlet entry ROM+0x434E4 until DIAG_GATE / DiagMon or a cap), one ROM offset per line
        /// prefixed with <c>GP:</c>, so it can be diffed position-by-position against MAME's trace
        /// to find the FIRST instruction where our boot diverges from MAME's (the root-cause branch).
        /// </summary>
        [Test]
        [Explicit("Dumps our gauntlet distinct-PC sequence (GP: offset) for diffing against MAME's trace.")]
        [Timeout(900_000)]
        public void Capture_GauntletPathSequence()
        {
            if (!RomAvailable())
            {
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");
            }

            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig());
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True,
                $"loader must locate the IIci ROM under {RomRoot}\\ROMs.");
            machine.Reset();

            const uint GauntletEntry = 0x434E4u;
            const int MaxEntries = 40000;

            // 1) Run to the gauntlet entry.
            long step = 0;
            bool atEntry = false;
            while (step < DiagnosticMaxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc >= RomMirrorLow && pc <= RomMirrorHigh && ((pc - RomMirrorLow) & 0x7FFFFu) == GauntletEntry)
                {
                    atEntry = true;
                    break;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0)
                {
                    break;
                }
                step++;
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"=== gauntlet path sequence (entry reached={atEntry} @ step {step:N0}) ===");

            // 2) Record GLOBALLY-distinct PC offsets (first-seen order) until DIAG_GATE/DiagMon or
            //    the cap. Globally-distinct collapses tight loops (the ROM-checksum / RAM-walk loops
            //    run hundreds of thousands of iterations) to one entry each, giving the control-flow
            //    coverage to diff against MAME's distinct-PC gauntlet set.
            System.Collections.Generic.HashSet<uint> seen = new System.Collections.Generic.HashSet<uint>();
            int n = 0;
            while (step < DiagnosticMaxSteps && n < MaxEntries)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc >= RomMirrorLow && pc <= RomMirrorHigh)
                {
                    uint off = (pc - RomMirrorLow) & 0x7FFFFu;
                    if (seen.Add(off))
                    {
                        sb.Append("GP:").Append(off.ToString("X5")).Append('\n');
                        n++;
                        if (off == 0x42930u || off == OffDiagMonEntry)
                        {
                            sb.AppendLine($"GP-STOP: reached ROM+0x{off:X5} after {n} distinct PCs");
                            break;
                        }
                    }
                }
                else if (seen.Add(pc | 0x80000000u))
                {
                    sb.Append("GP:").Append("NONROM-").Append(pc.ToString("X8")).Append('\n');
                    n++;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0)
                {
                    break;
                }
                step++;
            }
            sb.AppendLine($"GP-END: {n} distinct PCs recorded");

            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("gauntlet path sequence captured");
        }

        /// <summary>
        /// Runs the boot to an arbitrary ROM offset and dumps the full register file plus a peek
        /// of the addresses in A0/A1/A2 — used to identify which device a POST check reads and
        /// what value it returns (e.g. the ROM+0x0B2B4 `cmpi.b #0xA8,D2` probe). The target offset
        /// is taken from the environment variable <c>IICI_CAPTURE_OFFSET</c> (hex), default 0x0B2B4.
        /// </summary>
        [Test]
        [Explicit("Dumps CPU registers + A0/A1/A2 device peeks at a chosen ROM offset (IICI_CAPTURE_OFFSET).")]
        [Timeout(900_000)]
        public void Capture_RegistersAtOffset()
        {
            if (!RomAvailable())
            {
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");
            }

            uint target = 0x0B2B4u;
            string? env = Environment.GetEnvironmentVariable("IICI_CAPTURE_OFFSET");
            if (!string.IsNullOrEmpty(env))
            {
                target = Convert.ToUInt32(env, 16);
            }

            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig());
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();
            ISymbolProvider? sp = machine.Cpu68030.SymbolProvider;

            long step = 0;
            bool reached = false;
            while (step < DiagnosticMaxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc >= RomMirrorLow && pc <= RomMirrorHigh && ((pc - RomMirrorLow) & 0x7FFFFu) == target)
                {
                    reached = true;
                    break;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0)
                {
                    break;
                }
                step++;
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"=== register capture at ROM+0x{target:X5} (reached={reached} @ step {step:N0}) ===");
            if (reached)
            {
                RetroCore.CPU.MC68K.CpuState s = machine.Cpu68030.State;
                sb.AppendLine($"  D0={s.D0:X8} D1={s.D1:X8} D2={s.D2:X8} D3={s.D3:X8} D4={s.D4:X8} D5={s.D5:X8} D6={s.D6:X8} D7={s.D7:X8}");
                sb.AppendLine($"  A0={s.A0:X8} A1={s.A1:X8} A2={s.A2:X8} A3={s.A3:X8} A4={s.A4:X8} A5={s.A5:X8} A6={s.A6:X8} A7={ActiveA7(machine):X8}");
                // Peek the device pointed to by A0/A1/A2 (and a few stride offsets) to identify the chip.
                uint[] ptrs = { s.A0, s.A1, s.A2 };
                string[] names = { "A0", "A1", "A2" };
                for (int i = 0; i < ptrs.Length; i++)
                {
                    uint p = ptrs[i];
                    if (p >= 0x50000000u && p < 0x60000000u)
                    {
                        sb.AppendLine($"  {names[i]}=0x{p:X8} -> [+0]=0x{ReadWordBE(machine, p):X4} " +
                                      $"[+0x200]=0x{ReadWordBE(machine, p + 0x200):X4} " +
                                      $"[+0x1E00]=0x{ReadWordBE(machine, p + 0x1E00):X4}");
                    }
                }
            }
            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("register capture complete");
        }

        /// <summary>
        /// Logs every RTC register read our boot performs up to the ROM+0x0B2B4 probe, to see
        /// which register the POST selects and what byte our RTC returns (MAME returns 0xA8).
        /// </summary>
        [Test]
        [Explicit("Dumps RTC register reads up to the ROM+0x0B2B4 0xA8 probe.")]
        [Timeout(900_000)]
        public void Capture_RtcRegisterReads()
        {
            if (!RomAvailable())
            {
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");
            }

            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig());
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=== RTC register reads up to ROM+0x0B2B4 ===");
            long stepAtRead = 0;
            machine.Rtc.OnRegisterRead += (reg, val) =>
            {
                sb.Append("RTCRD: step ").Append(stepAtRead.ToString("N0"))
                  .Append("  reg=0x").Append(reg.ToString("X2"))
                  .Append("  value=0x").Append(val.ToString("X2")).Append('\n');
            };
            // Every command/data byte the host shifts INTO the RTC (command stream).
            machine.Rtc.OnByteReceived += (b) =>
            {
                sb.Append("RTCBYTE: step ").Append(stepAtRead.ToString("N0"))
                  .Append("  in=0x").Append(b.ToString("X2")).Append('\n');
            };
            machine.Rtc.OnByteSent += (b) =>
            {
                sb.Append("RTCSENT: step ").Append(stepAtRead.ToString("N0"))
                  .Append("  out=0x").Append(b.ToString("X2")).Append('\n');
            };

            long step = 0;
            while (step < DiagnosticMaxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc >= RomMirrorLow && pc <= RomMirrorHigh && ((pc - RomMirrorLow) & 0x7FFFFu) == 0x0B2B4u)
                {
                    break;
                }
                stepAtRead = step;
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0)
                {
                    break;
                }
                step++;
            }
            sb.AppendLine($"(stopped at step {step:N0})");
            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("RTC reads captured");
        }

        /// <summary>
        /// Logs every CPU exception (bus error, address error, F-line, privilege, trap, ...) our
        /// boot takes from reset up to the MMU-build derail — to find a spurious exception that
        /// MAME does not take (the prime suspect for the ~0xFA supervisor-stack drift that leaves a
        /// bad return address on the stack).
        /// </summary>
        [Test]
        [Explicit("Logs all CPU exceptions during the boot up to the MMU-build derail.")]
        [Timeout(900_000)]
        public void Capture_Exceptions()
        {
            if (!RomAvailable())
            {
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");
            }

            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig());
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();
            ISymbolProvider? sp = machine.Cpu68030.SymbolProvider;

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=== CPU exceptions during boot ===");
            long step = 0;
            int count = 0;
            machine.Cpu68030.OnException += (vector, pc, accessAddress, isRead) =>
            {
                count++;
                if (count <= 200)
                {
                    sb.Append("EXC step ").Append(step.ToString("N0"))
                      .Append("  vec=").Append(vector.ToString())
                      .Append("  pc=").Append(LabelPc(pc, sp))
                      .Append("  addr=0x").Append(accessAddress.ToString("X8"))
                      .Append(isRead ? " R" : " W").Append('\n');
                }
            };

            while (step < DiagnosticMaxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                bool validPc = (pc >= RomMirrorLow && pc <= RomMirrorHigh) || pc < 0x00400000u;
                if (!validPc)
                {
                    sb.AppendLine($"(derailed at step {step:N0}, PC=0x{pc:X8})");
                    break;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0)
                {
                    break;
                }
                step++;
            }
            sb.AppendLine($"total exceptions: {count}");
            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("exception capture complete");
        }

        /// <summary>
        /// Traces the provenance of the wild dispatch base in <c>A2</c> at the ROM+0x0B69A
        /// derail (`jsr (A2,D1)` jumps to garbage above 2 MB). Records a ring of the last
        /// instruction PCs and, separately, every instruction that WRITES <c>A2</c> (the PC
        /// that executed, the old value, the new value).
        /// </summary>
        /// <remarks>
        /// When the target offset is reached the rings are dumped — the last <c>A2</c>-write entry
        /// names the exact ROM PC that loaded the bad pointer, which can then be disassembled to
        /// learn the addressing mode and source operand. The target offset defaults to
        /// <c>0x0B69A</c> and is overridable via the <c>IICI_CAPTURE_OFFSET</c> environment
        /// variable (hex).
        /// </remarks>
        [Test]
        [Explicit("Traces the last writer of A2 + a PC ring at the ROM+0x0B69A wild-dispatch derail.")]
        [Timeout(900_000)]
        public void Capture_A2WriteHistory()
        {
            if (!RomAvailable())
            {
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");
            }

            uint target = 0x0B69Au;
            string? env = Environment.GetEnvironmentVariable("IICI_CAPTURE_OFFSET");
            if (!string.IsNullOrEmpty(env))
            {
                target = Convert.ToUInt32(env, 16);
            }

            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig());
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();
            ISymbolProvider? sp = machine.Cpu68030.SymbolProvider;

            // Ring of the last executed instruction PCs (offset form) — gives the control flow
            // leading into the derail.
            const int PcRingSize = 64;
            uint[] pcRing = new uint[PcRingSize];
            long[] pcStep = new long[PcRingSize];
            int pcHead = 0;

            // Ring of A2-write events: the PC that executed (= the writer), old A2, new A2,
            // plus A0/A1/D0 at that instant (A1 is the handle whose master pointer we read).
            const int A2RingSize = 32;
            uint[] a2WriterPc = new uint[A2RingSize];
            uint[] a2OldVal = new uint[A2RingSize];
            uint[] a2NewVal = new uint[A2RingSize];
            uint[] a2A0 = new uint[A2RingSize];
            uint[] a2A1 = new uint[A2RingSize];
            uint[] a2D0 = new uint[A2RingSize];
            long[] a2Step = new long[A2RingSize];
            int a2Head = 0;
            int a2Count = 0;

            long step = 0;
            bool reached = false;
            uint prevA2 = machine.Cpu68030.State.A2;
            while (step < DiagnosticMaxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc >= RomMirrorLow && pc <= RomMirrorHigh && ((pc - RomMirrorLow) & 0x7FFFFu) == target)
                {
                    reached = true;
                    break;
                }

                // Record the PC we are about to execute.
                pcRing[pcHead] = pc;
                pcStep[pcHead] = step;
                pcHead = (pcHead + 1) % PcRingSize;

                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0)
                {
                    break;
                }

                // Did this instruction change A2? If so, `pc` (captured above) is the writer.
                uint nowA2 = machine.Cpu68030.State.A2;
                if (nowA2 != prevA2)
                {
                    a2WriterPc[a2Head] = pc;
                    a2OldVal[a2Head] = prevA2;
                    a2NewVal[a2Head] = nowA2;
                    a2A0[a2Head] = machine.Cpu68030.State.A0;
                    a2A1[a2Head] = machine.Cpu68030.State.A1;
                    a2D0[a2Head] = machine.Cpu68030.State.D0;
                    a2Step[a2Head] = step;
                    a2Head = (a2Head + 1) % A2RingSize;
                    a2Count++;
                    prevA2 = nowA2;
                }
                step++;
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"=== A2-write history at ROM+0x{target:X5} (reached={reached} @ step {step:N0}) ===");
            if (reached)
            {
                RetroCore.CPU.MC68K.CpuState s = machine.Cpu68030.State;
                sb.AppendLine($"  D0={s.D0:X8} D1={s.D1:X8} D2={s.D2:X8} D3={s.D3:X8} A2={s.A2:X8} A3={s.A3:X8} A6={s.A6:X8} A7={ActiveA7(machine):X8}");
                sb.AppendLine($"  jsr target = A2+D1 = 0x{(s.A2 + s.D1):X8}");
                sb.AppendLine();

                // Dump the A2-write ring oldest-to-newest. The LAST entry is the writer of the bad pointer.
                sb.AppendLine($"--- last {Math.Min(a2Count, A2RingSize)} writes to A2 (oldest first; LAST = culprit) ---");
                int writes = Math.Min(a2Count, A2RingSize);
                for (int i = 0; i < writes; i++)
                {
                    int idx = (a2Head - writes + i + A2RingSize * 2) % A2RingSize;
                    sb.AppendLine($"  [step {a2Step[idx]:N0}] {LabelPc(a2WriterPc[idx], sp)}  A2: 0x{a2OldVal[idx]:X8} -> 0x{a2NewVal[idx]:X8}" +
                                  $"   (A0={a2A0[idx]:X8} A1={a2A1[idx]:X8} D0={a2D0[idx]:X8})");
                }
                sb.AppendLine();

                // Dump the last instruction PCs leading into the derail.
                sb.AppendLine($"--- last {PcRingSize} PCs into the derail (oldest first) ---");
                for (int i = 0; i < PcRingSize; i++)
                {
                    int idx = (pcHead + i) % PcRingSize;
                    sb.AppendLine($"  [step {pcStep[idx]:N0}] {LabelPc(pcRing[idx], sp)}");
                }
            }
            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("A2-write history captured");
        }

        /// <summary>
        /// Steps the boot to the ROM+0x0B69A `jsr (A2,D1)` that targets the <c>.Sony</c> floppy
        /// driver via its 24-bit ROM-window address (logical <c>0x0086C3E0</c> = ROM offset
        /// <c>0x6C3E0</c> mapped at the 24-bit ROM base <c>0x00800000</c>), then continues a
        /// bounded number of further instructions and records the PC trajectory plus any CPU
        /// exceptions. This decides whether our MMU actually maps the 24-bit ROM window: if the
        /// CPU executes valid driver code at <c>0x0086C3xx</c> and returns, the boot is fine and
        /// the milestone gate's PC-validity range is simply too narrow; if it bus-errors, the
        /// 24-bit ROM mapping is missing from our page table / memory map.
        /// </summary>
        [Test]
        [Explicit("Steps past the .Sony-open jsr to see whether the 24-bit ROM window (0x008xxxxx) is mapped.")]
        [Timeout(900_000)]
        public void Continue_PastSonyOpen()
        {
            if (!RomAvailable())
            {
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");
            }

            uint target = 0x0B69Au;
            string? env = Environment.GetEnvironmentVariable("IICI_CAPTURE_OFFSET");
            if (!string.IsNullOrEmpty(env))
            {
                target = Convert.ToUInt32(env, 16);
            }

            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig());
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();
            ISymbolProvider? sp = machine.Cpu68030.SymbolProvider;

            StringBuilder sb = new StringBuilder();
            int excCount = 0;
            machine.Cpu68030.OnException += (vector, pc, accessAddress, isRead) =>
            {
                excCount++;
                if (excCount <= 40)
                {
                    sb.Append("  EXC vec=").Append(vector.ToString())
                      .Append(" pc=").Append(LabelPc(pc, sp))
                      .Append(" addr=0x").Append(accessAddress.ToString("X8"))
                      .Append(isRead ? " R" : " W").Append('\n');
                }
            };

            long step = 0;
            bool reached = false;
            while (step < DiagnosticMaxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc >= RomMirrorLow && pc <= RomMirrorHigh && ((pc - RomMirrorLow) & 0x7FFFFu) == target)
                {
                    reached = true;
                    break;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0)
                {
                    break;
                }
                step++;
            }

            sb.Insert(0, $"=== continue past ROM+0x{target:X5} (reached={reached} @ step {step:N0}) ===\n");
            if (reached)
            {
                RetroCore.CPU.MC68K.CpuState s0 = machine.Cpu68030.State;
                sb.AppendLine($"  at jsr: A2={s0.A2:X8} D1={s0.D1:X8} target=0x{(s0.A2 + s0.D1):X8} MmuEnabled={s0.MmuEnabled} AddrMask=0x{s0.AddressMask:X8}");
                // Probe the bus directly at the 24-bit ROM-window byte the jsr targets and at the
                // matching 32-bit ROM-window byte, to show whether the page maps to ROM bytes.
                uint t24 = s0.A2 + s0.D1;
                sb.AppendLine($"  bus[0x{t24:X8}] (physical) = 0x{ReadWordBE(machine, t24):X4}  (ROM offset 0x6C3F8 byte = 0x0838 expected)");
                sb.AppendLine($"  bus[0x{(t24 + 0x40000000u):X8}] = 0x{ReadWordBE(machine, t24 + 0x40000000u):X4}");

                // Now step forward and log a compressed PC trajectory (only when the function changes).
                sb.AppendLine("  --- PC trajectory after the jsr (function-level, max 60 changes) ---");
                uint lastOff = 0xFFFFFFFFu;
                int changes = 0;
                for (int i = 0; i < 4000 && changes < 60; i++)
                {
                    if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0)
                    {
                        sb.AppendLine($"  [halted/stopped after {i} steps]");
                        break;
                    }
                    uint pc = machine.Cpu68030.State.PC;
                    uint bucket = pc & 0xFFFFFF00u;
                    if (bucket != lastOff)
                    {
                        sb.AppendLine($"    +{i,-4} pc={LabelPc(pc, sp)}");
                        lastOff = bucket;
                        changes++;
                    }
                }
                sb.AppendLine($"  total exceptions during continuation: {excCount}");
            }
            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("continuation probe complete");
        }

        /// <summary>
        /// Characterises the LATE-boot steady state. Runs a large instruction budget, then over the
        /// final window records the distinct 256-byte PC buckets, the PC range, the region mix, and
        /// whether <c>Boot_DrawSadMacIcon</c> / <c>HAPPYMAC</c> were ever hit — to decide whether the
        /// boot is still progressing, is parked in a bounded wait loop (e.g. the no-boot-disk poll),
        /// or has wandered into garbage.
        /// </summary>
        /// <remarks>
        /// Diagnostic only; never fails.
        /// </remarks>
        [Test]
        [Explicit("Characterises the late-boot steady state (tail working set + region mix).")]
        [Timeout(900_000)]
        public void Characterize_LateBootSteadyState()
        {
            if (!RomAvailable())
            {
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");
            }

            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig());
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();
            ISymbolProvider? sp = machine.Cpu68030.SymbolProvider;

            const long Budget = 60_000_000L;
            const long TailWindow = 4_000_000L; // record the working set over the final N steps
            HashSet<uint> tailBuckets = new HashSet<uint>();
            HashSet<uint> tailPcs = new HashSet<uint>();
            uint tailMin = 0xFFFFFFFFu;
            uint tailMax = 0;
            long inRom = 0, in24Rom = 0, inLowRam = 0, in24Other = 0, inOther = 0;
            int happyMacHits = 0, sadMacHits = 0;

            long step = 0;
            while (step < Budget)
            {
                uint pc = machine.Cpu68030.State.PC;
                uint off = (pc - RomMirrorLow) & 0x7FFFFu;
                if (off == BootDrawWelcomeIconOff)
                {
                    happyMacHits++;
                }
                if (off == SadMacOff)
                {
                    sadMacHits++;
                }

                if (step >= Budget - TailWindow)
                {
                    tailBuckets.Add(pc & 0xFFFFFF00u);
                    if (tailPcs.Count < 4000)
                    {
                        tailPcs.Add(pc);
                    }
                    if (pc < tailMin) { tailMin = pc; }
                    if (pc > tailMax) { tailMax = pc; }
                    if (pc >= RomMirrorLow && pc <= RomMirrorHigh) { inRom++; }
                    else if (pc >= 0x00800000u && pc < 0x00900000u) { in24Rom++; }
                    else if (pc < 0x00400000u) { inLowRam++; }
                    else if (pc < 0x01000000u) { in24Other++; }
                    else { inOther++; }
                }

                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0)
                {
                    break;
                }
                step++;
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"=== late-boot steady state after {step:N0} steps ===");
            sb.AppendLine($"  final PC = {LabelPc(machine.Cpu68030.State.PC, sp)} [{Region(machine.Cpu68030.State.PC)}]");
            sb.AppendLine($"  HAPPYMAC hits = {happyMacHits}   SadMac hits = {sadMacHits}");
            sb.AppendLine($"  tail window = last {TailWindow:N0} steps:");
            sb.AppendLine($"    distinct 256-byte PC buckets = {tailBuckets.Count}  (small => bounded wait loop; large => progressing)");
            sb.AppendLine($"    PC range = 0x{tailMin:X8} .. 0x{tailMax:X8}");
            sb.AppendLine($"    region mix: ROM-mirror={inRom:N0}  24bitROM={in24Rom:N0}  lowRAM={inLowRam:N0}  24bitOther={in24Other:N0}  other={inOther:N0}");

            // Dump the tail buckets sorted, so a bounded loop is human-readable.
            uint[] arr = new uint[tailBuckets.Count];
            tailBuckets.CopyTo(arr);
            Array.Sort(arr);
            sb.AppendLine($"  --- tail PC buckets (sorted, {arr.Length}) ---");
            for (int i = 0; i < arr.Length && i < 120; i++)
            {
                sb.AppendLine($"    {LabelPc(arr[i], sp)} [{Region(arr[i])}]");
            }
            // Full distinct PCs in the tail (sorted) — reveals the actual loop body / poll routine.
            uint[] pcArr = new uint[tailPcs.Count];
            tailPcs.CopyTo(pcArr);
            Array.Sort(pcArr);
            sb.AppendLine($"  --- tail distinct PCs (sorted, {pcArr.Length}) ---");
            for (int i = 0; i < pcArr.Length && i < 200; i++)
            {
                sb.AppendLine($"    {LabelPc(pcArr[i], sp)} [{Region(pcArr[i])}]");
            }
            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("steady-state characterization complete");
        }

        /// <summary>
        /// Captures the RAM <c>0x56D6</c> wait loop the late boot parks in: the loop body bytes,
        /// the register file, the distinct-PC trail into the loop, and a peek of the memory cells
        /// the loop most likely polls — to identify what hardware/event the boot is waiting on.
        /// </summary>
        [Test]
        [Explicit("Captures the RAM 0x56D6 late-boot wait loop body + entry trail + polled memory.")]
        [Timeout(900_000)]
        public void Capture_WaitLoopEntry()
        {
            if (!RomAvailable())
            {
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");
            }

            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig());
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();
            ISymbolProvider? sp = machine.Cpu68030.SymbolProvider;

            const int RingSize = 120;
            uint[] ring = new uint[RingSize];
            int ringHead = 0, ringCount = 0;
            uint lastRingPc = 0xFFFFFFFFu;

            long step = 0;
            bool triggered = false;
            long lastNonLoopStep = -1;
            uint lastNonLoopPc = 0;
            long loopStreak = 0;
            while (step < 60_000_000L)
            {
                uint pc = machine.Cpu68030.State.PC;
                bool inLoopPage = pc >= 0x00005600u && pc < 0x00005700u;

                // Ring records only the APPROACH (distinct PCs OUTSIDE the loop page), so the trail
                // shows the code path that led into the loop rather than the loop spinning on itself.
                if (!inLoopPage)
                {
                    if (pc != lastRingPc)
                    {
                        ring[ringHead] = pc;
                        ringHead = (ringHead + 1) % RingSize;
                        if (ringCount < RingSize) { ringCount++; }
                        lastRingPc = pc;
                    }
                    lastNonLoopStep = step;
                    lastNonLoopPc = pc;
                    loopStreak = 0;
                }
                else
                {
                    loopStreak++;
                }

                // Trigger once we have been parked in the loop page continuously for a good while
                // (so lastNonLoopStep/Pc captures the final entry into the loop).
                if (loopStreak >= 2_000_000L)
                {
                    triggered = true;
                    break;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0)
                {
                    break;
                }
                step++;
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"=== RAM 0x56xx wait-loop capture (triggered={triggered} @ step {step:N0}) ===");
            sb.AppendLine($"  last PC OUTSIDE the loop page: {LabelPc(lastNonLoopPc, sp)} [{Region(lastNonLoopPc)}] at step {lastNonLoopStep:N0}");
            if (triggered)
            {
                RetroCore.CPU.MC68K.CpuState s = machine.Cpu68030.State;
                sb.AppendLine($"  PC={s.PC:X8}  D0={s.D0:X8} D1={s.D1:X8} D2={s.D2:X8} D3={s.D3:X8} D4={s.D4:X8} D5={s.D5:X8} D6={s.D6:X8} D7={s.D7:X8}");
                sb.AppendLine($"  A0={s.A0:X8} A1={s.A1:X8} A2={s.A2:X8} A3={s.A3:X8} A4={s.A4:X8} A5={s.A5:X8} A6={s.A6:X8} A7={ActiveA7(machine):X8}");
                sb.AppendLine($"  SR: S={s.SupervisorFlag} IMask={s.InterruptMask}  MmuEnabled={s.MmuEnabled}");
                // Read CPU-VISIBLE (MMU-translated) memory — low logical RAM is NOT identity-mapped
                // here, so a raw physical read shows leftover memtest fill (0xAAAA/0x5555), not code.
                sb.AppendLine("  --- loop body bytes 0x56C0..0x56F0 (MMU-translated, CPU-visible) ---");
                for (uint a = 0x56C0u; a < 0x56F0u; a += 2)
                {
                    if (machine.Cpu68030.TryTranslateLogicalToPhysical(a, true, out uint phys))
                    {
                        sb.AppendLine($"    log 0x{a:X8} -> phys 0x{phys:X8}: {ReadWordBE(machine, phys):X4}");
                    }
                    else
                    {
                        sb.AppendLine($"    log 0x{a:X8} -> <translation FAULT>");
                    }
                }
                // Translate A0 (RBV pointer) and peek the RBV register the loop polls.
                if (machine.Cpu68030.TryTranslateLogicalToPhysical(s.A0, true, out uint a0phys))
                {
                    sb.AppendLine($"  A0 log 0x{s.A0:X8} -> phys 0x{a0phys:X8}");
                }
                // Peek the cells the loop most likely polls (the address registers' targets).
                sb.AppendLine("  --- peek [A0..A5] (long, physical) ---");
                uint[] aregs = { s.A0, s.A1, s.A2, s.A3, s.A4, s.A5 };
                for (int i = 0; i < aregs.Length; i++)
                {
                    uint p = aregs[i];
                    sb.AppendLine($"    A{i}=0x{p:X8} -> [A{i}]=0x{ReadLongBE(machine, p):X8}");
                }
                sb.AppendLine("  --- distinct-PC trail into the loop (oldest -> newest) ---");
                int start = ringCount < RingSize ? 0 : ringHead;
                for (int i = 0; i < ringCount; i++)
                {
                    int idx = (start + i) % RingSize;
                    sb.AppendLine($"    {LabelPc(ring[idx], sp)} [{Region(ring[idx])}]");
                }
            }
            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("wait-loop capture complete");
        }

        /// <summary>
        /// Runs the boot to the late steady state, then inspects the ACTUAL rendered display:
        /// the ScrnBase low-memory global, the RBV framebuffer offset, and the ARGB pixel buffer
        /// the RBV scans out of VRAM. Reports whether the screen has real content (a gray desktop
        /// + blinking "?" disk icon would be the diskless boot screen) or is still black — i.e.
        /// whether we actually have something on the display, not just forward PC progress.
        /// </summary>
        [Test]
        [Explicit("Inspects the rendered Mac IIci framebuffer at the late-boot steady state.")]
        [Timeout(900_000)]
        public void Inspect_DisplayContent()
        {
            if (!RomAvailable())
            {
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");
            }

            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig());
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            long step = 0;
            while (step < 30_000_000L)
            {
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0)
                {
                    break;
                }
                step++;
            }

            // The RBV scanout base is fixed at main-RAM offset 0 (MAME-aligned). This
            // diagnostic still reads ScrnBase below for information, but does not chase it.
            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"=== display content after {step:N0} steps ===");
            // Read ScrnBase MMU-TRANSLATED — low logical RAM is not identity-mapped, so a raw
            // physical read of 0x0824 returns leftover memtest fill, not the real screen base.
            uint scrn32 = ReadLongCpuVisible(machine, 0x0824u);
            uint scrn24 = ReadLongCpuVisible(machine, 0x02F4u);
            uint scrn32phys = ReadLongBE(machine, 0x0824u);
            sb.AppendLine($"  ScrnBase logical 0x0824 (32-bit, MMU-translated) = 0x{scrn32:X8}  (raw phys = 0x{scrn32phys:X8})");
            sb.AppendLine($"  ScrnBase logical 0x02F4 (24-bit, MMU-translated) = 0x{scrn24:X8}");
            // If ScrnBase points into RAM, translate it and render from there too.
            if (scrn32 != 0 && scrn32 < 0x00FFFFFFu && machine.Cpu68030.TryTranslateLogicalToPhysical(scrn32, true, out uint scrnPhys))
            {
                sb.AppendLine($"  ScrnBase -> physical 0x{scrnPhys:X8}; setting RBV framebuffer offset there");
                machine.Rbv.FramebufferOffset = (int)scrnPhys;
            }
            sb.AppendLine($"  RBV FramebufferOffset = 0x{machine.Rbv.FramebufferOffset:X8}");
            sb.AppendLine($"  RBV VideoConfig = 0x{machine.Rbv.VideoConfig:X2} (disabled={machine.Rbv.VideoDisabled} depth={machine.Rbv.Depth})");

            uint[]? fb = machine.Rbv.GetDisplayBuffer();
            if (fb == null)
            {
                sb.AppendLine("  GetDisplayBuffer() returned null (no VRAM configured).");
            }
            else
            {
                // Count distinct colours + non-black pixels — a black screen is all 0xFF000000.
                int nonBlack = 0;
                uint firstColor = 0;
                uint secondColor = 0;
                int distinct = 0;
                HashSet<uint> colors = new HashSet<uint>();
                for (int i = 0; i < fb.Length; i++)
                {
                    uint px = fb[i];
                    if ((px & 0x00FFFFFFu) != 0u)
                    {
                        nonBlack++;
                    }
                    if (colors.Count < 64)
                    {
                        colors.Add(px);
                    }
                }
                distinct = colors.Count;
                uint[] cArr = new uint[colors.Count];
                colors.CopyTo(cArr);
                if (cArr.Length > 0) { firstColor = cArr[0]; }
                if (cArr.Length > 1) { secondColor = cArr[1]; }

                double pct = 100.0 * nonBlack / fb.Length;
                sb.AppendLine($"  framebuffer = {fb.Length} pixels ({machine.Rbv.Depth})");
                sb.AppendLine($"  non-black pixels = {nonBlack:N0} ({pct:F1}%)");
                sb.AppendLine($"  distinct colours (capped 64) = {distinct}");
                sb.AppendLine($"  sample colours: 0x{firstColor:X8} 0x{secondColor:X8}");
                // Dump the first 16 pixels so a uniform gray fill (50% dither) is recognisable.
                sb.Append("  first 16 px:");
                for (int i = 0; i < 16 && i < fb.Length; i++)
                {
                    sb.Append($" {fb[i]:X8}");
                }
                sb.AppendLine();
                if (nonBlack == 0)
                {
                    sb.AppendLine("  => SCREEN IS BLACK (no framebuffer content).");
                }
                else if (distinct <= 2)
                {
                    sb.AppendLine("  => uniform/2-colour fill (gray desktop?) — content present.");
                }
                else
                {
                    sb.AppendLine("  => multi-colour content present (icon/text?).");
                }
            }
            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("display inspection complete");
        }

        /// <summary>
        /// Boots with the System 7.0 800K floppy wired directly to the SWIM and reports the SWIM
        /// read-access counters — the decisive datapoint for whether the ROM <c>.Sony</c> driver
        /// actually reaches the floppy read (and in which mode/register) or never gets there at all.
        /// </summary>
        [Test]
        [Explicit("Boots with the System 7 floppy on the SWIM and reports whether the .Sony driver reads it.")]
        [Timeout(900_000)]
        public void Diag_FloppyReadAttempt()
        {
            if (!RomAvailable())
            {
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");
            }
            string imgPath = Path.Combine(RomRoot, "Media", "Disks", "System 7.0 Install 1.img");
            if (!System.IO.File.Exists(imgPath))
            {
                Assert.Ignore($"floppy image not present: {imgPath}");
            }
            byte[] img = System.IO.File.ReadAllBytes(imgPath);

            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig());
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            machine.Reset();

            // Wire the SWIM to serve the raw image (mirrors WireFloppyDrive's StorageManager hookup).
            SWIM1Controller sw = machine.Iwm;
            sw.ControllerId = "floppy0";
            sw.IsMountedCallback = (cid, unit) => true;
            sw.BlockReadCallback = (cid, unit, pos, count) =>
            {
                byte[] b = new byte[count];
                long avail = img.Length - pos;
                int n = (int)Math.Min(count, Math.Max(0L, avail));
                if (n > 0)
                {
                    Array.Copy(img, pos, b, 0, n);
                }
                return b;
            };

            ISymbolProvider? sp = machine.Cpu68030.SymbolProvider;
            // Record the (step, PC) of each IWM data-register read so we can see whether the
            // reads are a tight sector-read loop or scattered probe reads, and which driver PC
            // issues them.
            const int MaxEvents = 200;
            long[] evStep = new long[MaxEvents];
            uint[] evPc = new uint[MaxEvents];
            int evCount = 0;
            long lastIwm = sw.DiagIwmDataReads;
            long step = 0;
            while (step < 30_000_000L)
            {
                uint pcBefore = machine.Cpu68030.State.PC;
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0)
                {
                    break;
                }
                if (sw.DiagIwmDataReads != lastIwm)
                {
                    lastIwm = sw.DiagIwmDataReads;
                    if (evCount < MaxEvents)
                    {
                        evStep[evCount] = step;
                        evPc[evCount] = pcBefore;
                        evCount++;
                    }
                }
                step++;
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"=== floppy read attempt after {step:N0} steps ===");
            sb.AppendLine($"  final PC = {LabelPc(machine.Cpu68030.State.PC, sp)}");

            // Stage-0 probe for the 0xA8E6 wait loop: btst #5,(0x15D,A3); bne loop.
            // Capture A3 and the flag byte the loop spins on so we can name the device
            // whose completion interrupt never clears bit 5.
            uint a3 = machine.Cpu68030.State.A3;
            uint flagAddr = a3 + 0x15Du;
            uint flagAligned = flagAddr & ~3u;
            uint flagWord = ReadLongCpuVisible(machine, flagAligned);
            uint flagWordPhys = ReadLongBE(machine, flagAligned);
            int byteSel = (int)(flagAddr - flagAligned);
            byte flagByte = (byte)((flagWord >> (8 * (3 - byteSel))) & 0xFF);
            sb.AppendLine($"  A3 = 0x{a3:X8}; flag@(A3+0x15D)=0x{flagAddr:X8}  byte=0x{flagByte:X2} (bit5={(flagByte & 0x20) != 0})");
            sb.AppendLine($"    long@0x{flagAligned:X8} MMU-translated=0x{flagWord:X8}  raw-phys=0x{flagWordPhys:X8}");

            // MEASURED display state (not inferred from the PC): count the actual rendered
            // pixels so any claim about what is on screen is backed by the framebuffer.
            uint[]? dispFb = machine.Rbv.GetDisplayBuffer();
            if (dispFb == null)
            {
                sb.AppendLine("  display: GetDisplayBuffer() returned null (no VRAM).");
            }
            else
            {
                int dispNonBlack = 0;
                HashSet<uint> dispColors = new HashSet<uint>();
                for (int i = 0; i < dispFb.Length; i++)
                {
                    uint px = dispFb[i];
                    if ((px & 0x00FFFFFFu) != 0u) { dispNonBlack++; }
                    if (dispColors.Count < 64) { dispColors.Add(px); }
                }
                double dispPct = 100.0 * dispNonBlack / dispFb.Length;
                sb.AppendLine($"  display: {dispFb.Length} px ({machine.Rbv.Depth}); non-black {dispNonBlack:N0} ({dispPct:F2}%); distinct colours {dispColors.Count}");
                // Exactly 50.00% over a 2-colour buffer = a pure gray dither (no icon).
                // Anything off exact-50% or >2 colours means non-uniform content (icon/text).
            }

            sb.AppendLine($"  SWIM total reads          = {sw.DiagReadCount:N0}");
            sb.AppendLine($"  knocked into ISM mode     = {sw.DiagInIsmMode}");
            sb.AppendLine($"  ISM reads                 = {sw.DiagIsmReads:N0}");
            sb.AppendLine($"    ISM data-register reads = {sw.DiagIsmDataReads:N0}   (actual sector bytes)");
            sb.AppendLine($"    ISM handshake reads     = {sw.DiagIsmHandshakeReads:N0}   (data-ready poll)");
            sb.AppendLine($"  IWM data-register reads   = {sw.DiagIwmDataReads:N0}");
            sb.AppendLine($"  stepper phases            = 0x{sw.DiagPhases:X2}");
            if (sw.DiagReadCount == 0)
            {
                sb.AppendLine("  => the .Sony driver NEVER touched the SWIM — the read is not even attempted (trigger/insertion is upstream).");
            }
            else if (!sw.DiagInIsmMode && sw.DiagIwmDataReads == 0 && sw.DiagIsmDataReads == 0)
            {
                sb.AppendLine("  => SWIM touched but NO data reads — driver probed status/sense only, never read sector bytes.");
            }
            else
            {
                // NOTE: IWM data-register reads > 0 does NOT prove a real sector read —
                // the driver interleaves a few data-register reads with heavy status
                // probing while hunting the address-field sync. The Sony-probe
                // histogram + the D5AA96/D5AAAD sync counts below tell the real story.
                sb.AppendLine($"  => driver consumed {sw.DiagIwmDataReads:N0} data-register bytes (see sync counts + Sony-probe histogram for whether a sector was actually located).");
            }

            // Dump the GCR bytes we actually served, and scan for the Apple sync marks the
            // .Sony driver hunts for: address-field D5 AA 96, data-field D5 AA AD.
            int served = (int)Math.Min(sw.DiagServedCount, sw.DiagServedRing.Length);
            sb.AppendLine($"  --- {served} GCR bytes served (hex) ---");
            StringBuilder hex = new StringBuilder();
            int addrSync = 0, dataSync = 0, validGcr = 0;
            for (int i = 0; i < served; i++)
            {
                byte b = sw.DiagServedRing[i];
                hex.Append(b.ToString("X2")).Append(' ');
                if ((i % 32) == 31) { hex.Append('\n'); }
                if (b >= 0x96) { validGcr++; }
                if (i >= 2 && sw.DiagServedRing[i - 2] == 0xD5 && sw.DiagServedRing[i - 1] == 0xAA && b == 0x96) { addrSync++; }
                if (i >= 2 && sw.DiagServedRing[i - 2] == 0xD5 && sw.DiagServedRing[i - 1] == 0xAA && b == 0xAD) { dataSync++; }
            }
            sb.AppendLine(hex.ToString());
            sb.AppendLine($"  valid-GCR bytes (>=0x96) = {validGcr}/{served};  D5AA96 addr-sync = {addrSync};  D5AAAD data-sync = {dataSync}");

            // ── Sony disk-register probe histogram ───────────────────────────────
            // Which drive sense registers did the .Sony driver actually poll, and
            // what did we answer? This is the ground truth for the drive-probe loop:
            // a register the driver reads MANY times is almost certainly the one
            // whose sense value it is rejecting. Register names mirror
            // SonyDiskStatusRegister with the (phases&7)|(SEL<<3) index.
            string[] regNames = new string[16]
            {
                "Dir", "Step", "Motor", "DskChg", "Index0", "Superdrv", "DblSided", "DrvExists",
                "CSTIN", "WrProt", "NotTk0", "Tach", "Index1", "MfmMode", "Ready", "HighDens"
            };
            int probes = (int)Math.Min(sw.DiagSonyProbeCount, sw.DiagSonyProbeRing.Length);
            int[] regHitCount = new int[16];
            int[] regSenseHi = new int[16];
            for (int i = 0; i < probes; i++)
            {
                byte rec = sw.DiagSonyProbeRing[i];
                int reg = (rec >> 4) & 0x0F;
                int sense = rec & 0x01;
                regHitCount[reg]++;
                if (sense != 0) { regSenseHi[reg]++; }
            }
            sb.AppendLine($"  --- Sony register probe histogram (last {probes} status reads of {sw.DiagSonyProbeCount:N0} total) ---");
            for (int r = 0; r < 16; r++)
            {
                if (regHitCount[r] == 0) { continue; }
                sb.AppendLine($"    reg 0x{r:X1} {regNames[r],-8} hits={regHitCount[r],-5} sense=1 in {regSenseHi[r]}/{regHitCount[r]} reads");
            }
            // Timeline of IWM data reads: step delta + driver PC. Tight clusters (small deltas)
            // = a real read loop; large deltas = scattered probe reads.
            sb.AppendLine($"  --- IWM data-read timeline (first {evCount}) ---");
            for (int i = 0; i < evCount; i++)
            {
                long delta = i == 0 ? 0 : evStep[i] - evStep[i - 1];
                sb.AppendLine($"    #{i,-3} step={evStep[i],-12:N0} d+{delta,-10:N0} pc={LabelPc(evPc[i], sp)}");
            }
            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("floppy read-attempt diagnostic complete");
        }

        /// <summary>
        /// ROM offset of the Happy Mac draw (Boot_DrawWelcomeIcon).
        /// </summary>
        private const uint BootDrawWelcomeIconOff = 0x017DAu;

        /// <summary>
        /// ROM offset of the Sad Mac draw (Boot_DrawSadMacIcon).
        /// </summary>
        private const uint SadMacOff = 0x02240u;

        /// <summary>
        /// Decodes the diagnostic exception-type byte (D7 high byte, set by the ROM+0x433B0 stubs)
        /// into a human-readable 68030 exception name.
        /// </summary>
        /// <param name="excType">
        /// The exception-type byte (<c>1</c>=bus error … <c>8</c>=trace).
        /// </param>
        /// <returns>
        /// A human-readable exception name.
        /// </returns>
        private static string DecodeExcType(uint excType)
        {
            switch (excType)
            {
                case 0x00: return "(none — not entered via an exception stub)";
                case 0x01: return "BUS ERROR (unmapped/unresponsive access — MAME may return open-bus 0 here!)";
                case 0x02: return "ADDRESS ERROR (odd-address word/long access)";
                case 0x03: return "ILLEGAL INSTRUCTION";
                case 0x04: return "ZERO DIVIDE";
                case 0x05: return "CHK";
                case 0x06: return "TRAPV";
                case 0x07: return "PRIVILEGE VIOLATION";
                case 0x08: return "TRACE";
                default: return $"unknown (0x{excType:X2})";
            }
        }

        /// <summary>
        /// Reads a big-endian 32-bit value from the address the CPU would see — translating the
        /// logical address through the active MMU first. Low logical RAM on the IIci is NOT
        /// identity-mapped, so a raw physical read returns leftover memtest fill, not real data.
        /// </summary>
        /// <param name="m">
        /// The machine whose CPU MMU + bus to use.
        /// </param>
        /// <param name="logical">
        /// The logical address to read.
        /// </param>
        /// <returns>
        /// The big-endian longword at the translated physical address, or 0 on fault.
        /// </returns>
        private static uint ReadLongCpuVisible(MacIIciMachine m, uint logical)
        {
            if (m.Cpu68030.TryTranslateLogicalToPhysical(logical, true, out uint phys))
            {
                return ReadLongBE(m, phys);
            }
            return 0;
        }

        /// <summary>
        /// Reads a big-endian 32-bit value from the physical bus, returning 0 on any access fault.
        /// </summary>
        /// <param name="m">
        /// The machine whose bus to read.
        /// </param>
        /// <param name="addr">
        /// The physical address to read.
        /// </param>
        /// <returns>
        /// The big-endian longword, or 0 if the read faults.
        /// </returns>
        private static uint ReadLongBE(MacIIciMachine m, uint addr)
        {
            try
            {
                uint b0 = m.Bus.ReadMemory(addr);
                uint b1 = m.Bus.ReadMemory(addr + 1);
                uint b2 = m.Bus.ReadMemory(addr + 2);
                uint b3 = m.Bus.ReadMemory(addr + 3);
                return (b0 << 24) | (b1 << 16) | (b2 << 8) | b3;
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>
        /// Reads a big-endian 16-bit value from the physical bus, returning 0 on any access fault.
        /// </summary>
        /// <param name="m">
        /// The machine whose bus to read.
        /// </param>
        /// <param name="addr">
        /// The physical address to read.
        /// </param>
        /// <returns>
        /// The big-endian word, or 0 if the read faults.
        /// </returns>
        private static ushort ReadWordBE(MacIIciMachine m, uint addr)
        {
            try
            {
                uint b0 = m.Bus.ReadMemory(addr);
                uint b1 = m.Bus.ReadMemory(addr + 1);
                return (ushort)((b0 << 8) | b1);
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>
        /// Full-sequence milestone diagnostic with a configurable RAM size (default test below uses
        /// 8 MB) — used to check whether the ROM's PMMU page-table build takes the 32-bit / banked
        /// path with more RAM and clears the Phase-4 MMU-build derail seen with 2 MB.
        /// </summary>
        [Test]
        [Explicit("8 MB RAM milestone diagnostic — tests the larger-RAM PMMU page-table path.")]
        [Timeout(900_000)]
        public void MilestoneSequence_8MB_Diagnostic()
        {
            if (!RomAvailable())
            {
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");
            }

            MilestoneRun run = RunMilestones(new MacIIciMachineConfig { RamBytes = 8u * 1024u * 1024u }, DiagnosticMaxSteps);
            TestContext.Out.WriteLine(run.Report);
            Assert.Pass("8 MB milestone diagnostic captured.");
        }

        /// <summary>
        /// Sweeps RAM sizes and reports where each one stops, to find the exact threshold at which
        /// the larger-RAM boot derails.
        /// </summary>
        /// <remarks>
        /// <para><b>Why a sweep rather than one size</b></para>
        /// 2 MB boots and 8 MB does not, stopping after the ROM has written PMMU page descriptors
        /// but before it loads CRP/TC and switches translation on. "Somewhere between 2 and 8" is
        /// not a cause; the exact boundary usually names one. A break just above 4 MB points at a
        /// page-table or descriptor-count limit, a break at any size above 2 MB points at the
        /// build itself, and a break above 8 MB would point at the 24-bit addressing edge.
        ///
        /// <para>Sizes are taken from MAME's own IIci options — default 2M with
        /// 4M/8M/16M/32M/48M/64M/128M offered — so this asks the question against the
        /// configurations the hardware is documented to accept.</para>
        /// </remarks>
        [Test]
        [Explicit("RAM sweep — reports the boot milestone reached at each supported RAM size.")]
        [Timeout(1_800_000)]
        public void MilestoneSequence_RamSweep_Diagnostic()
        {
            if (!RomAvailable())
            {
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");
            }

            uint[] sizesMb = { 2u, 3u, 4u, 5u, 6u, 8u, 16u, 32u, 128u };


            System.Text.StringBuilder report = new System.Text.StringBuilder();
            report.Append(Environment.NewLine)
                  .Append("Mac IIci RAM sweep — where each size stops")
                  .Append(Environment.NewLine);

            for (int i = 0; i < sizesMb.Length; i++)
            {
                uint bytes = sizesMb[i] * 1024u * 1024u;
                MilestoneRun run = RunMilestones(
                    new MacIIciMachineConfig { RamBytes = bytes }, DiagnosticMaxSteps);

                report.Append("  ").Append(sizesMb[i].ToString().PadLeft(4)).Append(" MB : ");
                if (run.FirstDeviationIndex < 0)
                {
                    report.Append("ALL MILESTONES REACHED");
                }
                else
                {
                    report.Append("stopped before milestone [")
                          .Append(run.FirstDeviationIndex).Append("]  ")
                          .Append(run.FirstDeviationSummary);
                }
                report.Append(Environment.NewLine);
                TestContext.Progress.WriteLine(
                    sizesMb[i] + " MB -> " + (run.FirstDeviationIndex < 0
                        ? "all reached"
                        : "[" + run.FirstDeviationIndex + "] " + run.FirstDeviationSummary));
            }

            TestContext.Out.WriteLine(report.ToString());
            Assert.Pass(report.ToString());
        }

        /// <summary>
        /// Single-step the machine to the budget (or until it stalls), recording the first step
        /// at which each expected milestone and each failure marker is reached.
        /// </summary>
        /// <param name="config">
        /// Machine configuration.
        /// </param>
        /// <param name="maxSteps">
        /// Single-step budget.
        /// </param>
        /// <returns>
        /// The captured milestone run.
        /// </returns>
        private static MilestoneRun RunMilestones(MacIIciMachineConfig config, long maxSteps)
        {
            MacIIciMachine machine = new MacIIciMachine(config);
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True,
                $"loader must locate the IIci ROM under {RomRoot}\\ROMs.");
            machine.Reset();

            MacIIciRom.BootMilestone[] seq = MacIIciRom.ExpectedBootSequence;
            MacIIciRom.BootMilestone[] fails = MacIIciRom.FailureMarkers;

            long[] reached = new long[seq.Length];
            long[] failReached = new long[fails.Length];
            for (int i = 0; i < reached.Length; i++)
            {
                reached[i] = -1L;
            }
            for (int i = 0; i < failReached.Length; i++)
            {
                failReached[i] = -1L;
            }

            ISymbolProvider? sp = machine.Cpu68030.SymbolProvider;
            long step = 0;
            uint lastPc = 0xFFFFFFFFu;       // previous DISTINCT valid PC (the derail "from" candidate)
            long sameePcStreak = 0;
            uint finalPc = machine.Cpu68030.State.PC;
            string? firstFailureSnapshot = null;
            uint derailFromPc = 0;           // last valid PC before the jump to unmapped space
            uint derailToPc = 0;             // the unmapped PC it jumped to
            long derailStep = -1;            // step at which the derail happened (-1 = none)
            string? mmuSnapshot = null;      // 68030 PMMU register state captured at the derail

            while (step < maxSteps)
            {
                uint pc = machine.Cpu68030.State.PC;
                finalPc = pc;
                uint off = (pc - RomMirrorLow) & 0x7FFFFu;

                // Derail detection: PC left both the ROM mirror and the 24-bit address space into
                // unmapped high garbage (e.g. the old 0x55555555). Record the instruction it came
                // from and stop.
                //
                // IMPORTANT: a PC anywhere in the 24-bit space (0x00000000-0x00FFFFFF) is LEGAL.
                // Once the IIci boot runs in 24-bit mode the 68030 PMMU maps the ROM into the
                // 24-bit ROM window at logical 0x00800000 (ROM offset N -> logical 0x00800000+N),
                // so the Device/Memory Manager legitimately executes ROM code at logical
                // 0x0086xxxx etc. (verified: ROM offset 0x6C3E0 = the ".Sony" DRVR, reached via
                // `jsr (A2,D1)` with A2=0x0086C3E0). Treating 0x008xxxxx as a derail was a FALSE
                // positive that masked ~12M instructions of healthy late boot. Genuine garbage
                // jumps (0x55555555, wild >16 MB pointers) are still > 0x01000000 and outside the
                // ROM mirror, so they are still caught here; tight infinite loops are caught by the
                // same-PC stall detector below.
                bool validPc = (pc >= RomMirrorLow && pc <= RomMirrorHigh) || pc < 0x01000000u;
                if (!validPc && derailStep < 0)
                {
                    derailFromPc = lastPc;
                    derailToPc = pc;
                    derailStep = step;
                    // Capture 68030 PMMU state at the derail — is translation actually live, and
                    // what root pointer / TC did the ROM load? (CRP low = table addr, CRPLimit =
                    // limit+DT; TC bit 31 = E enable.)
                    mmuSnapshot =
                        $"MmuEnabled={machine.Cpu68030.State.MmuEnabled} " +
                        $"TC={machine.Cpu68030.State.TC:X8} " +
                        $"CRP={machine.Cpu68030.State.CRP:X8} CRPLimit={machine.Cpu68030.State.CRPLimit:X8} " +
                        $"SRP={machine.Cpu68030.State.SRP:X8} SRPLimit={machine.Cpu68030.State.SRPLimit:X8} " +
                        $"ITT0={machine.Cpu68030.State.ITT0:X8} ITT1={machine.Cpu68030.State.ITT1:X8}";
                    break;
                }

                // Mark expected milestones (first reach only).
                for (int j = 0; j < seq.Length; j++)
                {
                    if (reached[j] < 0 && off == seq[j].Offset)
                    {
                        reached[j] = step;
                    }
                }
                // Mark failure markers, snapshotting CPU registers at the FIRST one hit
                // (the Sad Mac error code lives in the D-registers — tells us why the boot failed).
                for (int j = 0; j < fails.Length; j++)
                {
                    if (failReached[j] < 0 && off == fails[j].Offset)
                    {
                        failReached[j] = step;
                        if (firstFailureSnapshot == null)
                        {
                            firstFailureSnapshot =
                                $"at {fails[j].Name} (ROM+0x{fails[j].Offset:X5}) step {step:N0}: " +
                                $"D0={machine.Cpu68030.State.D0:X8} D1={machine.Cpu68030.State.D1:X8} " +
                                $"D2={machine.Cpu68030.State.D2:X8} D3={machine.Cpu68030.State.D3:X8} " +
                                $"D4={machine.Cpu68030.State.D4:X8} D5={machine.Cpu68030.State.D5:X8} " +
                                $"D6={machine.Cpu68030.State.D6:X8} D7={machine.Cpu68030.State.D7:X8} | " +
                                $"A0={machine.Cpu68030.State.A0:X8} A1={machine.Cpu68030.State.A1:X8} " +
                                $"A6={machine.Cpu68030.State.A6:X8} A7={ActiveA7(machine):X8}";
                        }
                    }
                }

                // Stall / derail detection: same PC for a long run ⇒ stop.
                if (pc == lastPc)
                {
                    sameePcStreak++;
                    if (sameePcStreak >= StallSettleSteps)
                    {
                        break;
                    }
                }
                else
                {
                    sameePcStreak = 0;
                    lastPc = pc;
                }

                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0)
                {
                    break;
                }
                step++;
            }

            return BuildResult(seq, fails, reached, failReached, step, finalPc, sp,
                firstFailureSnapshot, derailFromPc, derailToPc, derailStep, mmuSnapshot);
        }

        /// <summary>
        /// Assemble the human-readable report + first-deviation summary from a run's reached
        /// arrays.
        /// </summary>
        /// <param name="seq">
        /// The milestones of a good boot, in order.
        /// </param>
        /// <param name="fails">
        /// The failure milestones.
        /// </param>
        /// <param name="reached">
        /// For each entry of <paramref name="seq"/> the step it was reached at, or -1.
        /// </param>
        /// <param name="failReached">
        /// For each entry of <paramref name="fails"/> the step it was reached at, or -1.
        /// </param>
        /// <param name="steps">
        /// How many steps the run took.
        /// </param>
        /// <param name="finalPc">
        /// The PC at the end of the run.
        /// </param>
        /// <param name="sp">
        /// The ROM symbols, or <c>null</c> when there are none.
        /// </param>
        /// <param name="failureSnapshot">
        /// The machine state at the first failure milestone, or <c>null</c>.
        /// </param>
        /// <param name="derailFromPc">
        /// The last valid PC before a jump to unmapped space.
        /// </param>
        /// <param name="derailToPc">
        /// The unmapped PC that was jumped to.
        /// </param>
        /// <param name="derailStep">
        /// The step of that jump, or -1 when there was none.
        /// </param>
        /// <param name="mmuSnapshot">
        /// The PMMU registers at that jump, or <c>null</c>.
        /// </param>
        /// <returns>
        /// The report and the summary of the run.
        /// </returns>
        private static MilestoneRun BuildResult(MacIIciRom.BootMilestone[] seq,
            MacIIciRom.BootMilestone[] fails, long[] reached, long[] failReached,
            long steps, uint finalPc, ISymbolProvider? sp,
            string? failureSnapshot, uint derailFromPc, uint derailToPc, long derailStep,
            string? mmuSnapshot)
        {
            int firstMissed = -1;
            for (int i = 0; i < seq.Length; i++)
            {
                if (reached[i] < 0)
                {
                    firstMissed = i;
                    break;
                }
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=== Mac IIci milestone-sequence boot tracking ===");
            sb.AppendLine($"steps executed: {steps:N0}   final PC: {LabelPc(finalPc, sp)}   region: {Region(finalPc)}");
            sb.AppendLine("--- expected cold-boot sequence ---");
            for (int i = 0; i < seq.Length; i++)
            {
                MacIIciRom.BootMilestone m = seq[i];
                string status = reached[i] >= 0 ? $"reached @ step {reached[i]:N0}" : "NOT REACHED";
                sb.AppendLine($"  [{i,2}] {m.Phase,-6} ROM+0x{m.Offset:X5} {m.Name,-26} {status}");
            }

            sb.AppendLine("--- failure sinks ---");
            for (int i = 0; i < fails.Length; i++)
            {
                MacIIciRom.BootMilestone m = fails[i];
                string status = failReached[i] >= 0 ? $"HIT @ step {failReached[i]:N0}" : "not hit";
                sb.AppendLine($"        {m.Phase,-6} ROM+0x{m.Offset:X5} {m.Name,-26} {status}");
            }

            string summary;
            if (firstMissed < 0)
            {
                summary = "no deviation — every expected milestone was reached.";
            }
            else
            {
                MacIIciRom.BootMilestone m = seq[firstMissed];
                int lastGood = firstMissed - 1;
                string lastGoodName = lastGood >= 0 ? $"{seq[lastGood].Name} (ROM+0x{seq[lastGood].Offset:X5})" : "(none)";
                summary = $"FIRST DEVIATION: milestone [{firstMissed}] {m.Phase}/{m.Name} (ROM+0x{m.Offset:X5}) " +
                          $"never reached. Last good: {lastGoodName}. CPU ended at {LabelPc(finalPc, sp)} [{Region(finalPc)}].";
            }
            if (failureSnapshot != null)
            {
                sb.AppendLine("--- CPU registers at first failure marker ---");
                sb.AppendLine("  " + failureSnapshot);
            }
            if (derailStep >= 0)
            {
                sb.AppendLine("--- derail point (PC left ROM+RAM into unmapped space) ---");
                sb.AppendLine($"  step {derailStep:N0}: {LabelPc(derailFromPc, sp)} [{Region(derailFromPc)}] " +
                              $"--> {LabelPc(derailToPc, sp)} [{Region(derailToPc)}]");
                if (mmuSnapshot != null)
                {
                    sb.AppendLine($"  MMU @ derail: {mmuSnapshot}");
                }
            }
            sb.AppendLine("--- result ---");
            sb.AppendLine("  " + summary);

            return new MilestoneRun
            {
                ReachedStep = reached,
                FirstDeviationIndex = firstMissed,
                FirstDeviationSummary = summary,
                Report = sb.ToString(),
            };
        }

        /// <summary>
        /// The active A7 stack pointer, resolved to USP/SSP/MSP by the CPU's supervisor and
        /// master flags (A7 is not a stored field on the 68030 — it aliases one of these).
        /// </summary>
        /// <param name="m">
        /// The machine whose CPU stack pointer to resolve.
        /// </param>
        /// <returns>
        /// The currently-active A7 value.
        /// </returns>
        private static uint ActiveA7(MacIIciMachine m)
        {
            if (m.Cpu68030.State.SupervisorFlag != 0)
            {
                return m.Cpu68030.State.MasterFlag != 0 ? m.Cpu68030.State.MSP : m.Cpu68030.State.SSP;
            }
            return m.Cpu68030.State.USP;
        }

        /// <summary>
        /// Classify a PC as ROM-mirror, low RAM/overlay, or other address space.
        /// </summary>
        /// <param name="pc">
        /// The address to name.
        /// </param>
        /// <returns>
        /// The name of the part of the address space, with the ROM offset where there is one.
        /// </returns>
        private static string Region(uint pc)
        {
            if (pc >= RomMirrorLow && pc <= RomMirrorHigh)
            {
                return $"ROM-mirror, ROM+0x{(pc - RomMirrorLow) & 0x7FFFFu:X5}";
            }
            // 24-bit ROM window: in 24-bit mode the PMMU maps ROM to logical 0x00800000, so a PC
            // here is ROM code reached via the 24-bit alias (ROM offset = pc - 0x00800000).
            if (pc >= 0x00800000u && pc < 0x00900000u)
            {
                return $"24-bit ROM window, ROM+0x{(pc - 0x00800000u) & 0x7FFFFu:X5}";
            }
            if (pc < 0x00400000u)
            {
                return "low RAM / boot overlay";
            }
            if (pc < 0x01000000u)
            {
                return "24-bit space (RAM/IO/alias)";
            }
            return "other / unmapped";
        }

        /// <summary>
        /// Render a PC with the nearest preceding ROM symbol when one resolves.
        /// </summary>
        /// <param name="pc">
        /// The address to show.
        /// </param>
        /// <param name="sp">
        /// The ROM symbols, or <c>null</c> when there are none.
        /// </param>
        /// <returns>
        /// The address in hexadecimal, with the symbol when there is one.
        /// </returns>
        private static string LabelPc(uint pc, ISymbolProvider? sp)
        {
            if (sp != null && sp.HasSymbols && sp.TryResolveAddress(pc, out SymbolEntry e))
            {
                uint offFromSym = pc - e.Address;
                return offFromSym == 0 ? $"0x{pc:X8} ({e.Name})" : $"0x{pc:X8} ({e.Name}+0x{offFromSym:X})";
            }
            return $"0x{pc:X8}";
        }

        /// <summary>
        /// Validates the IN-PLACE PIC-firmware swap (TryEnablePicFirmware) that the live host uses:
        /// build with the DEFAULT config (HLE modem), swap to the firmware-backed PIC modem after
        /// construction, and confirm the boot leaves the ADB-init wait loop at ROM+0xA8E6 — i.e.
        /// the modem re-wiring (host→modem auto-routes via the field; modem→VIA1 re-subscribed) works.
        /// </summary>
        // Explicit since 2026-11-22: a minutes-long boot (up to 450 M instructions, 4 min 47 s alone on
        // this box) runs only by name. It counts emulated instructions, so its result does not depend on
        // host speed, but in a plain full `dotnet test` it ran past the 300 s Timeout under load and
        // failed at "[5 m]" (also seen 2026-09-30, docs/NET10-TEST-FAILS-2026-09-30.md).
        [Test]
        // No [Timeout]: a host-time limit made pass/fail depend on how fast or busy the PC is. The limit
        // is the instruction budget below (450 M). Run by name 2026-11-23: passed in 7 m 23 s, last step in the
        // ADB-init wait loop 94,269,637 (DOCS/ADB-REALRATE-HANDOFF.md recorded about 319 M earlier).
        // With the early end below it passed in 1 m 1 s, leaving the loop at step 94,269,638 (PC 0x4080A8EE).
        [Explicit("Minutes-long IIci boot with the real ADB PIC firmware; run by name.")]
        public void AdbPicFirmware_InPlaceSwap_ClearsAdbStall()
        {
            if (!RomAvailable())
            {
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");
            }
            string FwPath = Path.Combine(RetroCore.Testing.RepoFolders.Package("RetroCore.Chips.Apple"), "tests", "Harness", "Firmware", "342s0440-b.bin");
            if (!File.Exists(FwPath))
            {
                Assert.Ignore($"ADB PIC firmware not found at {FwPath}.");
            }
            byte[] firmware = File.ReadAllBytes(FwPath);

            // DEFAULT config → HLE modem (the catalogue/Activator path). Then swap in place.
            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig());
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True);
            Assert.That(machine.TryEnablePicFirmware(firmware), Is.True, "swap to PIC modem must succeed");
            machine.Reset();

            const uint AdbWaitBtst = 0x4080A8E6u;
            const uint AdbWaitBne = 0x4080A8ECu;
            // Budget note: with the ADB device response now read correctly (CalTltTicks calibrated to the
            // firmware rate), InitADB performs the REAL device enumeration — the keyboard/mouse respond, the
            // scan assigns addresses and services them — instead of the old buggy fast-but-false drain where an
            // uncalibrated Tlt made every device read as EMPTY (which cleared the wait loop in <60M only because
            // no real ADB traffic happened). Correct enumeration is slower in PIC-step time, so the wait loop
            // clears later; the full boot still reaches the desktop (Diag_FullBoot: 2462 SCSI reads, non-gray at
            // ≈400M, 0 F-Line). 450M gives headroom past the measured clear point while staying inside Timeout.
            long step = 0;
            long lastAdbSpinStep = -1;
            // The run ends as soon as the loop is left: the test asserts nothing after that (changed
            // 2026-11-23; before, it always ran all 450 M steps). Left = the instruction after the bne
            // at ROM+0xA8EC runs, i.e. the bne fell through. That address is checked as 2 to 6 bytes
            // past the bne (bne.b / bne.w / bne.l), so an interrupt taken inside the loop does not count.
            bool leftLoop = false;
            while (step < 450_000_000L)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc == AdbWaitBtst || pc == AdbWaitBne) { lastAdbSpinStep = step; }
                if (lastAdbSpinStep >= 0 && pc > AdbWaitBne && pc <= AdbWaitBne + 6)
                {
                    leftLoop = true;
                    break;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) { break; }
                step++;
            }
            TestContext.Out.WriteLine($"in-place-swap boot: left the ADB-init wait loop={leftLoop} at step {step:N0}");
            uint finalPc = machine.Cpu68030.State.PC;
            TestContext.Out.WriteLine($"in-place-swap boot: final PC=0x{finalPc:X8}, last ADB-wait step={(lastAdbSpinStep < 0 ? "never" : lastAdbSpinStep.ToString("N0"))}");
            Assert.That(leftLoop, Is.True,
                $"the in-place PIC swap must clear the ADB-init wait loop within the 450 M instruction budget (host uses this path); last ADB-wait step {lastAdbSpinStep:N0}, steps run {step:N0}");
        }

        /// <summary>
        /// Boots the IIci with the REAL 342S0440-B PIC ADB-modem firmware (LLE) instead of the
        /// default HLE modem, and reports whether the boot clears the ADB-init wait loop at
        /// ROM+0xA8E6 (which the HLE modem never does — the PIC firmware faithfully drives the
        /// VIA1 CB1/CB2 shift handshake the ROM's InitADB waits on).
        /// </summary>
        [Test]
        [Explicit("Boots the IIci with the real PIC ADB firmware and reports whether it clears the ADB-init stall at ROM+0xA8E6.")]
        [Timeout(900_000)]
        public void Diag_AdbPicFirmware_BootProgress()
        {
            if (!RomAvailable())
            {
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");
            }

            string FwPath = Path.Combine(RetroCore.Testing.RepoFolders.Package("RetroCore.Chips.Apple"), "tests", "Harness", "Firmware", "342s0440-b.bin");
            if (!File.Exists(FwPath))
            {
                Assert.Ignore($"ADB PIC firmware not found at {FwPath}.");
            }
            byte[] firmware = File.ReadAllBytes(FwPath);

            MacIIciMachineConfig config = new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = firmware,
            };
            MacIIciMachine machine = new MacIIciMachine(config);
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();

            // The ADB-init wait loop spins at ROM+0xA8E6 (btst) / 0xA8EC (bne). Track the last
            // step we saw either, plus whether we ever reach a PC clearly PAST it.
            const uint AdbWaitBtst = 0x4080A8E6u;
            const uint AdbWaitBne = 0x4080A8ECu;
            long step = 0;
            long lastAdbSpinStep = -1;
            long firstPastAdbStep = -1;
            // Track the highest ROM offset (mirror) reached, and sample the PC periodically so a
            // long timeout poll (vs. real progress) is visible in the trajectory.
            uint maxRomOffset = 0;
            StringBuilder trail = new StringBuilder();
            long nextSample = 25_000_000L;
            // Capture the device-poll context the FIRST time we hit the 0x786A timeout poll
            // (btst #6,(0x40,A3)) so we can identify what device bit 6 of (A3+0x40) is.
            const uint PollPc = 0x4080786Au;
            uint pollA3 = 0;
            uint pollFlagAddr = 0;
            uint pollFlagWord = 0;
            bool pollCaptured = false;
            while (step < 70_000_000L)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (!pollCaptured && pc == PollPc)
                {
                    pollA3 = machine.Cpu68030.State.A3;
                    pollFlagAddr = pollA3 + 0x40u;
                    pollFlagWord = ReadLongCpuVisible(machine, pollFlagAddr & ~3u);
                    pollCaptured = true;
                }
                if (pc == AdbWaitBtst || pc == AdbWaitBne)
                {
                    lastAdbSpinStep = step;
                }
                else if (lastAdbSpinStep >= 0 && firstPastAdbStep < 0 && pc != AdbWaitBtst && pc != AdbWaitBne
                         && (pc < 0x4080A800u || pc > 0x4080A900u))
                {
                    firstPastAdbStep = step;
                }
                if (pc >= 0x40800000u && pc < 0x40880000u)
                {
                    uint off = pc & 0x7FFFFu;
                    if (off > maxRomOffset) { maxRomOffset = off; }
                }
                if (step >= nextSample)
                {
                    trail.Append($"    @{step / 1_000_000}M: PC=0x{pc:X8}\n");
                    nextSample += 25_000_000L;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0)
                {
                    break;
                }
                step++;
            }

            uint finalPc = machine.Cpu68030.State.PC;
            bool stillStalled = finalPc == AdbWaitBtst || finalPc == AdbWaitBne;

            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"=== ADB PIC-firmware boot after {step:N0} steps ===");
            sb.AppendLine($"  firmware bytes        = {firmware.Length}");
            sb.AppendLine($"  final PC              = 0x{finalPc:X8}");
            sb.AppendLine($"  last in ADB wait loop = {(lastAdbSpinStep < 0 ? "never reached it" : lastAdbSpinStep.ToString("N0"))}");
            sb.AppendLine($"  first past ADB region = {(firstPastAdbStep < 0 ? "never" : firstPastAdbStep.ToString("N0"))}");
            sb.AppendLine($"  max ROM offset reached= ROM+0x{maxRomOffset:X5}");
            sb.AppendLine($"  0x786A poll: A3=0x{pollA3:X8} flag@(A3+0x40)=0x{pollFlagAddr:X8} long=0x{pollFlagWord:X8} (bit6 of the addressed byte is what it waits for)");
            sb.AppendLine("  PC trajectory:");
            sb.Append(trail.ToString());
            sb.AppendLine(stillStalled
                ? "  => STILL parked in the ADB-init wait loop at ROM+0xA8E6 (PIC firmware did NOT complete the ADB scan)."
                : "  => boot is NOT parked in the ADB-init wait loop — PIC firmware advanced the boot past ADB init.");
            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("ADB PIC-firmware boot inspection complete");
        }

        /// <summary>
        /// Full-boot attempt: REAL PIC ADB firmware (clears ADB init) + the bootable System 7
        /// floppy wired to the SWIM (our GCR/SWIM path). Reports how far the boot gets — does it
        /// pass the SCSI scan, reach the floppy .Sony read, and read boot blocks / a Happy-Mac
        /// landmark — or loop in the SCSI device scan.
        /// </summary>
        [Test]
        [Explicit("Full IIci boot: PIC ADB firmware + bootable System 7 floppy; reports furthest progress.")]
        [Timeout(1_800_000)]
        public void Diag_FullBoot_PicFirmware_WithFloppy()
        {
            if (!RomAvailable())
            {
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");
            }
            string FwPath = Path.Combine(RetroCore.Testing.RepoFolders.Package("RetroCore.Chips.Apple"), "tests", "Harness", "Firmware", "342s0440-b.bin");
            string imgPath = Path.Combine(RomRoot, "Media", "Disks", "System 7.0 Install 1.img");
            if (!File.Exists(FwPath))
            {
                Assert.Ignore($"ADB PIC firmware not found at {FwPath}.");
            }
            if (!File.Exists(imgPath))
            {
                Assert.Ignore($"floppy image not present: {imgPath}");
            }
            byte[] firmware = File.ReadAllBytes(FwPath);
            byte[] img = File.ReadAllBytes(imgPath);

            MacIIciMachineConfig config = new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = firmware,
            };
            MacIIciMachine machine = new MacIIciMachine(config);
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();

            // Wire the SWIM to serve the raw bootable image.
            SWIM1Controller sw = machine.Iwm;
            sw.ControllerId = "floppy0";
            sw.IsMountedCallback = (cid, unit) => true;
            sw.BlockReadCallback = (cid, unit, pos, count) =>
            {
                byte[] b = new byte[count];
                long avail = img.Length - pos;
                int n = (int)Math.Min(count, Math.Max(0L, avail));
                if (n > 0) { Array.Copy(img, pos, b, 0, n); }
                return b;
            };

            // Capture CPU exceptions during boot — especially the F-Line (vector 11) trap that
            // produces the "bad F-Line instruction" bomb. A-line (vector 10) is the normal
            // toolbox-trap path and fires constantly, so only count it.
            int[] vecCount = new int[16];
            uint firstFlinePc = 0, firstFlineOpAtTrap = 0, firstFlinePpc = 0, firstFlinePpcOp = 0;
            bool flineCaptured = false;
            machine.Cpu68030.OnException += (vector, pc, addr, isRead) =>
            {
                if (vector < 16) { vecCount[vector]++; }
                if (vector == 11 && !flineCaptured)
                {
                    flineCaptured = true;
                    firstFlinePc = pc;
                    firstFlinePpc = machine.Cpu68030.State.PPC;
                    // Capture the opcode words at trap time (not stale end-of-run memory).
                    firstFlineOpAtTrap = ReadLongCpuVisible(machine, pc & ~1u);
                    firstFlinePpcOp = ReadLongCpuVisible(machine, machine.Cpu68030.State.PPC & ~1u);
                }
            };

            uint maxRomOffset = 0;
            StringBuilder trail = new StringBuilder();
            long nextSample = 100_000_000L;
            long step = 0;
            long firstNonGrayStep = -1;
            // Ring of the last 48 PCs so we can see what jumped to low-memory 0x100 (the derail).
            uint[] pcRing = new uint[48];
            int pcRingPos = 0;
            // Richer ring: (PC, SSP) per step so we can see how the stack pointer evolves into the
            // bad region — steady run-down (runaway pushes/recursion) vs a sudden switch.
            const int SspRingLen = 120;
            uint[] sspRingPc = new uint[SspRingLen];
            uint[] sspRingSp = new uint[SspRingLen];
            ushort[] sspRingIr = new ushort[SspRingLen]; // IR captured at loop top = opcode of the PREVIOUS pc
            int sspRingPos = 0;
            uint minSsp = 0xFFFFFFFFu;
            long minSspStep = 0;
            uint[] sspTrailPc = Array.Empty<uint>();
            uint[] sspTrailSp = Array.Empty<uint>();
            ushort[] sspTrailIr = Array.Empty<ushort>();
            uint[] derailTrail = Array.Empty<uint>();
            uint derailLastRamPc = 0, derailInsnWord0 = 0, derailInsnWord1 = 0;
            string derailRegs = string.Empty, derailStack = string.Empty, derailCode = string.Empty;
            bool derailCaptured = false;
            while (step < 850_000_000L)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (!derailCaptured && pc != 0 && pc < 0x1000u)
                {
                    // First time the CPU executes in low memory (< 0x1000) — snapshot the ring.
                    derailTrail = new uint[48];
                    for (int i = 0; i < 48; i++)
                    {
                        derailTrail[i] = pcRing[(pcRingPos + i) % 48];
                    }
                    // The last RAM PC before the derail = newest ring entry that is >= 0x1000.
                    derailLastRamPc = 0;
                    for (int i = 0; i < 48; i++)
                    {
                        uint p = derailTrail[i];
                        if (p >= 0x1000u) { derailLastRamPc = p; }
                    }
                    // Capture the registers at the derail and the instruction bytes at the last RAM PC.
                    RetroCore.CPU.MC68K.CpuState st = machine.Cpu68030.State;
                    derailRegs = $"D0={st.D0:X8} D1={st.D1:X8} A0={st.A0:X8} A1={st.A1:X8} A2={st.A2:X8} A3={st.A3:X8} A4={st.A4:X8} A5={st.A5:X8} A6={st.A6:X8} SSP={st.SSP:X8}";
                    derailInsnWord0 = ReadLongCpuVisible(machine, derailLastRamPc & ~1u);
                    derailInsnWord1 = ReadLongCpuVisible(machine, (derailLastRamPc & ~1u) + 4u);
                    // Stack dump around SSP (the return-address area) — the call chain.
                    StringBuilder stk = new StringBuilder();
                    uint sp0 = st.SSP & ~3u;
                    for (int i = -2; i <= 8; i++)
                    {
                        uint a = (uint)(sp0 + i * 4);
                        stk.Append($"\n       [SSP{(i * 4):+0;-0;+0}] 0x{a:X8} = 0x{ReadLongCpuVisible(machine, a):X8}");
                    }
                    derailStack = stk.ToString();
                    // Code bytes 0x20 before the RTS through it.
                    StringBuilder cod = new StringBuilder();
                    uint c0 = (derailLastRamPc & ~1u) - 0x18u;
                    for (int i = 0; i < 8; i++)
                    {
                        cod.Append($" {ReadLongCpuVisible(machine, c0 + (uint)(i * 4)):X8}");
                    }
                    derailCode = cod.ToString();
                    derailCaptured = true;
                }
                pcRing[pcRingPos] = pc;
                pcRingPos = (pcRingPos + 1) % 48;
                // (PC, SSP) ring + min-SSP tracking.
                uint ssp = machine.Cpu68030.State.SSP;
                if (!derailCaptured)
                {
                    sspRingPc[sspRingPos] = pc;
                    sspRingSp[sspRingPos] = ssp;
                    sspRingIr[sspRingPos] = (ushort)machine.Cpu68030.State.IR; // opcode of the previous pc
                    sspRingPos = (sspRingPos + 1) % SspRingLen;
                    if (ssp < minSsp) { minSsp = ssp; minSspStep = step; }
                }
                else if (sspTrailPc.Length == 0)
                {
                    // Snapshot the (PC, SSP, IR) ring once, right at the derail.
                    sspTrailPc = new uint[SspRingLen];
                    sspTrailSp = new uint[SspRingLen];
                    sspTrailIr = new ushort[SspRingLen];
                    for (int i = 0; i < SspRingLen; i++)
                    {
                        int idx = (sspRingPos + i) % SspRingLen;
                        sspTrailPc[i] = sspRingPc[idx];
                        sspTrailSp[i] = sspRingSp[idx];
                        sspTrailIr[i] = sspRingIr[idx];
                    }
                }
                if (pc >= 0x40800000u && pc < 0x40880000u)
                {
                    uint off = pc & 0x7FFFFu;
                    if (off > maxRomOffset) { maxRomOffset = off; }
                }
                if (step >= nextSample)
                {
                    // Sample the display: a Happy Mac / boot icon breaks the uniform 50% 2-colour gray.
                    uint[]? s = machine.Rbv.GetDisplayBuffer();
                    int nb = 0; HashSet<uint> cc = new HashSet<uint>();
                    if (s != null)
                    {
                        for (int i = 0; i < s.Length; i++)
                        {
                            if ((s[i] & 0x00FFFFFFu) != 0u) { nb++; }
                            if (cc.Count < 8) { cc.Add(s[i]); }
                        }
                    }
                    double pct = s != null ? 100.0 * nb / s.Length : 0.0;
                    bool gray = cc.Count <= 2 && Math.Abs(pct - 50.0) < 0.5;
                    if (!gray && firstNonGrayStep < 0 && s != null) { firstNonGrayStep = step; }
                    trail.Append($"    @{step / 1_000_000}M: PC=0x{pc:X8} swim={sw.DiagReadCount} iwm={sw.DiagIwmDataReads} disp({pct:F2}%,{cc.Count}c){(gray ? "" : " <-- NON-GRAY")}\n");
                    nextSample += 100_000_000L;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0)
                {
                    break;
                }
                step++;
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"=== full boot (PIC firmware + floppy) after {step:N0} steps ===");
            sb.AppendLine($"  final PC               = 0x{machine.Cpu68030.State.PC:X8}");
            sb.AppendLine($"  max ROM offset reached = ROM+0x{maxRomOffset:X5}");
            sb.AppendLine($"  SWIM total reads       = {sw.DiagReadCount:N0}");
            sb.AppendLine($"  IWM data-reg reads     = {sw.DiagIwmDataReads:N0}");
            uint[]? fb = machine.Rbv.GetDisplayBuffer();
            if (fb != null)
            {
                int nonBlack = 0; HashSet<uint> colors = new HashSet<uint>();
                for (int i = 0; i < fb.Length; i++)
                {
                    if ((fb[i] & 0x00FFFFFFu) != 0u) { nonBlack++; }
                    if (colors.Count < 64) { colors.Add(fb[i]); }
                }
                sb.AppendLine($"  display: {fb.Length} px, non-black {100.0 * nonBlack / fb.Length:F2}%, distinct colours {colors.Count}");
            }
            sb.AppendLine($"  first NON-GRAY display  = {(firstNonGrayStep < 0 ? "never (still blank gray)" : firstNonGrayStep.ToString("N0") + " steps — a boot icon / content appeared!")}");
            sb.Append("  CPU exception counts by vector:");
            for (int v = 0; v < 16; v++)
            {
                if (vecCount[v] > 0) { sb.Append($" v{v}={vecCount[v]}"); }
            }
            sb.AppendLine();
            if (flineCaptured)
            {
                ushort op = (firstFlinePc & 1u) == 0 ? (ushort)(firstFlineOpAtTrap >> 16) : (ushort)(firstFlineOpAtTrap & 0xFFFF);
                ushort ppcOp = (firstFlinePpc & 1u) == 0 ? (ushort)(firstFlinePpcOp >> 16) : (ushort)(firstFlinePpcOp & 0xFFFF);
                sb.AppendLine($"  FIRST F-Line (v11) trap (trap-time read):");
                sb.AppendLine($"     faulting PC =0x{firstFlinePc:X8}  opcode=0x{op:X4}  (cp-id={(op >> 9) & 7})");
                sb.AppendLine($"     previous PPC=0x{firstFlinePpc:X8}  opcode=0x{ppcOp:X4}  (the instruction that led here)");
            }
            else
            {
                sb.AppendLine("  no F-Line (v11) trap captured.");
            }

            // Save the framebuffer as a viewable 24-bit BMP so the boot screen can be inspected.
            uint[]? shot = machine.Rbv.GetDisplayBuffer();
            if (shot != null && shot.Length == 307200)
            {
                const int W = 640, H = 480;
                string BmpPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "_maciici_boot.bmp");
                int rowBytes = W * 3; // 1920, already 4-aligned
                int pixBytes = rowBytes * H;
                byte[] bmp = new byte[54 + pixBytes];
                // BITMAPFILEHEADER
                bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
                int fileSize = bmp.Length;
                bmp[2] = (byte)fileSize; bmp[3] = (byte)(fileSize >> 8); bmp[4] = (byte)(fileSize >> 16); bmp[5] = (byte)(fileSize >> 24);
                bmp[10] = 54; // pixel data offset
                // BITMAPINFOHEADER
                bmp[14] = 40;
                bmp[18] = (byte)(W & 0xFF); bmp[19] = (byte)(W >> 8);
                bmp[22] = (byte)(H & 0xFF); bmp[23] = (byte)(H >> 8);
                bmp[26] = 1;  // planes
                bmp[28] = 24; // bpp
                for (int y = 0; y < H; y++)
                {
                    int srcRow = y * W;            // top-down source
                    int dstRow = 54 + (H - 1 - y) * rowBytes; // BMP is bottom-up
                    for (int x = 0; x < W; x++)
                    {
                        uint px = shot[srcRow + x];
                        int di = dstRow + x * 3;
                        bmp[di] = (byte)(px);         // B
                        bmp[di + 1] = (byte)(px >> 8);  // G
                        bmp[di + 2] = (byte)(px >> 16); // R
                    }
                }
                File.WriteAllBytes(BmpPath, bmp);
                sb.AppendLine($"  framebuffer saved      = {BmpPath}");
            }

            if (derailCaptured)
            {
                sb.AppendLine($"  DERAIL: last RAM PC before null jump = 0x{derailLastRamPc:X8}");
                sb.AppendLine($"     bytes there: word0=0x{(ushort)((derailLastRamPc & 1u) == 0 ? derailInsnWord0 >> 16 : derailInsnWord0 & 0xFFFF):X4} (next longs 0x{derailInsnWord0:X8} 0x{derailInsnWord1:X8})");
                sb.AppendLine($"     regs at derail: {derailRegs}");
                sb.AppendLine($"     code @ (RTS-0x18..): {derailCode}");
                sb.AppendLine($"     stack near SSP: {derailStack}");
                sb.AppendLine($"  min SSP during boot = 0x{minSsp:X8} at step {minSspStep:N0}  (frame base A6=0x{0:X8} region was ~0xD88xx)");
                if (sspTrailPc.Length > 0)
                {
                    sb.AppendLine("  (PC, SSP, dSSP, op) leading into the derail:");
                    uint prevSp = 0;
                    for (int i = 0; i < sspTrailPc.Length; i++)
                    {
                        uint p = sspTrailPc[i];
                        uint s = sspTrailSp[i];
                        if (p == 0 && s == 0) { continue; }
                        long d = i == 0 ? 0 : (long)s - (long)prevSp;
                        prevSp = s;
                        // Execution-time opcode: IR captured at the NEXT loop top is the opcode
                        // that just executed at THIS pc (not stale end-of-run memory).
                        ushort op = (i + 1 < sspTrailIr.Length) ? sspTrailIr[i + 1] : sspTrailIr[i];
                        string cls =
                            op == 0x4E75 ? "RTS" :
                            op == 0x4E73 ? "RTE" :
                            op == 0x4E77 ? "RTR" :
                            (op & 0xFFC0) == 0x4E80 ? "JSR" :
                            (op & 0xFF00) == 0x6100 ? "BSR" :
                            (op & 0xFFC0) == 0x4EC0 ? "JMP" :
                            (op & 0xFFF8) == 0x4E50 ? "LINK" :
                            (op & 0xFFF8) == 0x4E58 ? "UNLK" :
                            (op & 0xF1C0) == 0x41C0 && ((op >> 9) & 7) == 7 ? "LEA->A7" :
                            "";
                        sb.AppendLine($"     PC=0x{p:X8} SSP=0x{s:X8} dSSP={d,+5} op=0x{op:X4} {cls}");
                    }
                }
                sb.AppendLine("  last 48 PCs before first PC<0x1000:");
                StringBuilder dt = new StringBuilder("    ");
                for (int i = 0; i < derailTrail.Length; i++)
                {
                    dt.Append($"{derailTrail[i]:X8} ");
                    if ((i % 6) == 5) { dt.Append("\n    "); }
                }
                sb.AppendLine(dt.ToString());
            }
            else
            {
                sb.AppendLine("  no low-memory derail captured (PC stayed >= 0x1000).");
            }
            sb.AppendLine("  PC/SWIM trajectory:");
            sb.Append(trail.ToString());
            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("full-boot inspection complete");
        }

        /// <summary>
        /// Full-boot attempt from the SCSI hard disk (hd1.img) with the REAL PIC ADB firmware. After
        /// the pseudo-DMA DACK fix the IIci accepts the disk's Driver Descriptor Record and reads the
        /// driver partition; this reports how far the driver-load boot then gets — Happy Mac / a boot
        /// icon, a low-memory derail, an F-Line bomb, or a stall — and saves the framebuffer.
        /// </summary>
        [Test]
        [Explicit("Full IIci boot from SCSI hd1.img + PIC ADB firmware; reports furthest progress after the DDR fix.")]
        [Timeout(1_800_000)]
        public void Diag_FullBoot_PicFirmware_WithScsi()
        {
            if (!RomAvailable())
            {
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");
            }
            string FwPath = Path.Combine(RetroCore.Testing.RepoFolders.Package("RetroCore.Chips.Apple"), "tests", "Harness", "Firmware", "342s0440-b.bin");
            string scsiImg = Path.Combine(RomRoot, "Media", "HardDisks", "hd1.img");
            if (!File.Exists(FwPath))
            {
                Assert.Ignore($"ADB PIC firmware not found at {FwPath}.");
            }
            if (!File.Exists(scsiImg))
            {
                Assert.Ignore($"SCSI image not present: {scsiImg}");
            }
            byte[] firmware = File.ReadAllBytes(FwPath);

            MacIIciMachineConfig config = new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = firmware,
            };
            MacIIciMachine machine = new MacIIciMachine(config);
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();

            // Mount the Apple-partitioned image as SCSI ID 0 (the internal-drive ID the ROM scans
            // first). No floppy is mounted, so SCSI is the only boot candidate.
            Assert.That(machine.Storage.MountFile(MacIIciMachine.ScsiSlotId, 0, scsiImg, readOnly: true), Is.True, "SCSI image must mount at ID 0");

            // Count ROM-driven SCSI block reads + track the highest LBA the driver/System load reaches.
            long scsiReads = 0;
            long maxScsiPos = -1;
            SCSIFullDevice? target = machine.GetMountedScsiTargetForTest(0);
            Assert.That(target, Is.Not.Null, "a SCSI target must be wired at ID 0 after mount");
            BlockReadDelegate? innerCb = target!.BlockReadCallback;
            target.BlockReadCallback = (cid, unit, pos, count) =>
            {
                scsiReads++;
                if (pos > maxScsiPos) { maxScsiPos = pos; }
                return innerCb!(cid, unit, pos, count);
            };

            // Capture CPU exceptions during boot — especially the F-Line (vector 11) trap that
            // produces the "bad F-Line instruction" bomb. A-line (vector 10) is the normal
            // toolbox-trap path and fires constantly, so only count it.
            int[] vecCount = new int[16];
            uint firstFlinePc = 0, firstFlineOpAtTrap = 0, firstFlinePpc = 0, firstFlinePpcOp = 0;
            bool flineCaptured = false;
            machine.Cpu68030.OnException += (vector, pc, addr, isRead) =>
            {
                if (vector < 16) { vecCount[vector]++; }
                if (vector == 11 && !flineCaptured)
                {
                    flineCaptured = true;
                    firstFlinePc = pc;
                    firstFlinePpc = machine.Cpu68030.State.PPC;
                    firstFlineOpAtTrap = ReadLongCpuVisible(machine, pc & ~1u);
                    firstFlinePpcOp = ReadLongCpuVisible(machine, machine.Cpu68030.State.PPC & ~1u);
                }
            };

            uint maxRomOffset = 0;
            StringBuilder trail = new StringBuilder();
            long nextSample = 100_000_000L;
            long step = 0;
            long firstNonGrayStep = -1;
            uint[] pcRing = new uint[48];
            int pcRingPos = 0;
            uint derailLastRamPc = 0;
            uint[] derailTrail = Array.Empty<uint>();
            bool derailCaptured = false;
            while (step < 850_000_000L)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (!derailCaptured && pc != 0 && pc < 0x1000u)
                {
                    derailTrail = new uint[48];
                    for (int i = 0; i < 48; i++) { derailTrail[i] = pcRing[(pcRingPos + i) % 48]; }
                    derailLastRamPc = 0;
                    for (int i = 0; i < 48; i++) { uint p = derailTrail[i]; if (p >= 0x1000u) { derailLastRamPc = p; } }
                    derailCaptured = true;
                }
                pcRing[pcRingPos] = pc;
                pcRingPos = (pcRingPos + 1) % 48;
                if (pc >= 0x40800000u && pc < 0x40880000u)
                {
                    uint off = pc & 0x7FFFFu;
                    if (off > maxRomOffset) { maxRomOffset = off; }
                }
                if (step >= nextSample)
                {
                    uint[]? s = machine.Rbv.GetDisplayBuffer();
                    int nb = 0; HashSet<uint> cc = new HashSet<uint>();
                    if (s != null)
                    {
                        for (int i = 0; i < s.Length; i++)
                        {
                            if ((s[i] & 0x00FFFFFFu) != 0u) { nb++; }
                            if (cc.Count < 8) { cc.Add(s[i]); }
                        }
                    }
                    double pct = s != null ? 100.0 * nb / s.Length : 0.0;
                    bool gray = cc.Count <= 2 && Math.Abs(pct - 50.0) < 0.5;
                    if (!gray && firstNonGrayStep < 0 && s != null) { firstNonGrayStep = step; }
                    trail.Append($"    @{step / 1_000_000}M: PC=0x{pc:X8} scsiReads={scsiReads} maxLBA=0x{maxScsiPos:X} disp({pct:F2}%,{cc.Count}c){(gray ? "" : " <-- NON-GRAY")}\n");
                    nextSample += 100_000_000L;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0)
                {
                    break;
                }
                step++;
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"=== full boot (PIC firmware + SCSI hd1.img) after {step:N0} steps ===");
            sb.AppendLine($"  final PC               = 0x{machine.Cpu68030.State.PC:X8}");
            sb.AppendLine($"  max ROM offset reached = ROM+0x{maxRomOffset:X5}");
            sb.AppendLine($"  SCSI block reads       = {scsiReads:N0}");
            sb.AppendLine($"  highest LBA byte offset= 0x{maxScsiPos:X}  (block {(maxScsiPos < 0 ? -1 : maxScsiPos / 512)})");
            uint[]? fb = machine.Rbv.GetDisplayBuffer();
            if (fb != null)
            {
                int nonBlack = 0; HashSet<uint> colors = new HashSet<uint>();
                for (int i = 0; i < fb.Length; i++)
                {
                    if ((fb[i] & 0x00FFFFFFu) != 0u) { nonBlack++; }
                    if (colors.Count < 64) { colors.Add(fb[i]); }
                }
                sb.AppendLine($"  display: {fb.Length} px, non-black {100.0 * nonBlack / fb.Length:F2}%, distinct colours {colors.Count}");
            }
            sb.AppendLine($"  first NON-GRAY display  = {(firstNonGrayStep < 0 ? "never (still blank gray)" : firstNonGrayStep.ToString("N0") + " steps — a boot icon / content appeared!")}");
            sb.Append("  CPU exception counts by vector:");
            for (int v = 0; v < 16; v++)
            {
                if (vecCount[v] > 0) { sb.Append($" v{v}={vecCount[v]}"); }
            }
            sb.AppendLine();
            if (flineCaptured)
            {
                ushort op = (firstFlinePc & 1u) == 0 ? (ushort)(firstFlineOpAtTrap >> 16) : (ushort)(firstFlineOpAtTrap & 0xFFFF);
                ushort ppcOp = (firstFlinePpc & 1u) == 0 ? (ushort)(firstFlinePpcOp >> 16) : (ushort)(firstFlinePpcOp & 0xFFFF);
                sb.AppendLine($"  FIRST F-Line (v11) trap (trap-time read):");
                sb.AppendLine($"     faulting PC =0x{firstFlinePc:X8}  opcode=0x{op:X4}");
                sb.AppendLine($"     previous PPC=0x{firstFlinePpc:X8}  opcode=0x{ppcOp:X4}");
            }
            else
            {
                sb.AppendLine("  no F-Line (v11) trap captured.");
            }
            if (derailCaptured)
            {
                sb.AppendLine($"  DERAIL: last RAM PC before first PC<0x1000 = 0x{derailLastRamPc:X8}");
                sb.AppendLine("  last 48 PCs before the derail:");
                StringBuilder dt = new StringBuilder("    ");
                for (int i = 0; i < derailTrail.Length; i++)
                {
                    dt.Append($"{derailTrail[i]:X8} ");
                    if ((i % 6) == 5) { dt.Append("\n    "); }
                }
                sb.AppendLine(dt.ToString());
            }
            else
            {
                sb.AppendLine("  no low-memory derail captured (PC stayed >= 0x1000).");
            }

            // Save the framebuffer as a viewable 24-bit BMP so the boot screen can be inspected.
            uint[]? shot = machine.Rbv.GetDisplayBuffer();
            if (shot != null && shot.Length == 307200)
            {
                const int W = 640, H = 480;
                string BmpPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "_maciici_scsi_boot.bmp");
                int rowBytes = W * 3;
                int pixBytes = rowBytes * H;
                byte[] bmp = new byte[54 + pixBytes];
                bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
                int fileSize = bmp.Length;
                bmp[2] = (byte)fileSize; bmp[3] = (byte)(fileSize >> 8); bmp[4] = (byte)(fileSize >> 16); bmp[5] = (byte)(fileSize >> 24);
                bmp[10] = 54;
                bmp[14] = 40;
                bmp[18] = (byte)(W & 0xFF); bmp[19] = (byte)(W >> 8);
                bmp[22] = (byte)(H & 0xFF); bmp[23] = (byte)(H >> 8);
                bmp[26] = 1;
                bmp[28] = 24;
                for (int y = 0; y < H; y++)
                {
                    int srcRow = y * W;
                    int dstRow = 54 + (H - 1 - y) * rowBytes;
                    for (int x = 0; x < W; x++)
                    {
                        uint px = shot[srcRow + x];
                        int di = dstRow + x * 3;
                        bmp[di] = (byte)(px);
                        bmp[di + 1] = (byte)(px >> 8);
                        bmp[di + 2] = (byte)(px >> 16);
                    }
                }
                File.WriteAllBytes(BmpPath, bmp);
                sb.AppendLine($"  framebuffer saved      = {BmpPath}");
            }

            sb.AppendLine("  PC/SCSI trajectory:");
            sb.Append(trail.ToString());
            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("full SCSI-boot inspection complete");
        }

        /// <summary>
        /// Full IIci SCSI boot with the PIC ADB firmware running at its TRUE silicon rate of 459 kHz (NOT the
        /// over-tick band-aid). This is the real-time-accurate boot that the ADB real-rate fix unblocked: with
        /// the host VIA shift-out window held open until the firmware reads each command (the deferred SR
        /// interrupt), InitADB completes at the real rate.
        /// </summary>
        /// <remarks>
        /// Reports SCSI reads + first non-gray display + any F-Line trap, exactly like
        /// <see cref="Diag_FullBoot_PicFirmware_WithScsi"/> — the boot should reach a non-gray Finder/boot
        /// screen just as the over-tick run does.
        /// </remarks>
        [Test]
        [Explicit("Full IIci SCSI boot with the PIC ADB firmware at the REAL rate of 459 kHz (the real-rate fix).")]
        [Timeout(1_800_000)]
        public void Diag_FullBoot_PicFirmware_WithScsi_RealRate()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            string FwPath = Path.Combine(RetroCore.Testing.RepoFolders.Package("RetroCore.Chips.Apple"), "tests", "Harness", "Firmware", "342s0440-b.bin");
            string scsiImg = Path.Combine(RomRoot, "Media", "HardDisks", "hd1.img");
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            if (!File.Exists(scsiImg)) { Assert.Ignore($"SCSI image not present: {scsiImg}"); }
            byte[] firmware = File.ReadAllBytes(FwPath);

            const double RealPicInstrPerHostTick = AppleADBModemPic.InstructionCycleHz / 25_000_000.0; // 459 kHz / 25 MHz
            MacIIciMachineConfig config = new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = firmware,
                AdbPicInstrPerHostTick = RealPicInstrPerHostTick,
            };
            MacIIciMachine machine = new MacIIciMachine(config);
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();
            Assert.That(machine.Storage.MountFile(MacIIciMachine.ScsiSlotId, 0, scsiImg, readOnly: true), Is.True, "SCSI image must mount at ID 0");

            long scsiReads = 0; long maxScsiPos = -1;
            SCSIFullDevice? target = machine.GetMountedScsiTargetForTest(0);
            Assert.That(target, Is.Not.Null, "a SCSI target must be wired at ID 0 after mount");
            BlockReadDelegate? innerCb = target!.BlockReadCallback;
            target.BlockReadCallback = (cid, unit, pos, count) =>
            {
                scsiReads++;
                if (pos > maxScsiPos) { maxScsiPos = pos; }
                return innerCb!(cid, unit, pos, count);
            };

            int[] vecCount = new int[16];
            machine.Cpu68030.OnException += (vector, pc, addr, isRead) => { if (vector < 16) { vecCount[vector]++; } };

            long step = 0; long firstNonGrayStep = -1; long nextSample = 100_000_000L;
            while (step < 850_000_000L)
            {
                if (step >= nextSample)
                {
                    uint[]? s = machine.Rbv.GetDisplayBuffer();
                    int nb = 0; HashSet<uint> cc = new HashSet<uint>();
                    if (s != null)
                    {
                        for (int i = 0; i < s.Length; i++)
                        {
                            if ((s[i] & 0x00FFFFFFu) != 0u) { nb++; }
                            if (cc.Count < 8) { cc.Add(s[i]); }
                        }
                    }
                    double pct = s != null ? 100.0 * nb / s.Length : 0.0;
                    bool gray = cc.Count <= 2 && Math.Abs(pct - 50.0) < 0.5;
                    if (!gray && firstNonGrayStep < 0 && s != null) { firstNonGrayStep = step; }
                    TestContext.Out.WriteLine($"    @{step / 1_000_000}M: PC=0x{machine.Cpu68030.State.PC:X8} scsiReads={scsiReads} maxLBA=0x{maxScsiPos:X} disp({pct:F2}%,{cc.Count}c){(gray ? "" : " <-- NON-GRAY")}");
                    nextSample += 100_000_000L;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) { break; }
                step++;
            }

            TestContext.Out.WriteLine($"=== REAL-RATE full boot after {step:N0} steps ===");
            TestContext.Out.WriteLine($"  SCSI block reads      = {scsiReads:N0}  (highest LBA byte 0x{maxScsiPos:X})");
            TestContext.Out.WriteLine($"  first NON-GRAY display = {(firstNonGrayStep < 0 ? "never (blank gray)" : firstNonGrayStep.ToString("N0") + " steps — content appeared!")}");
            TestContext.Out.WriteLine($"  F-Line (v11) traps    = {vecCount[11]}");
            Assert.Pass("real-rate full SCSI-boot inspection complete");
        }

        /// <summary>
        /// EXPLORATORY: does the injected ADB mouse actually move the OS cursor? Boots to the Finder desktop
        /// at the real PIC rate, then injects mouse motion the way the SDL host / mouse.* CLI does, and dumps
        /// the classic-Mac low-memory mouse globals each window: MTemp (0x0828), RawMouse (0x082C), Mouse
        /// (0x0830 — the processed cursor Point {v,h}).
        /// </summary>
        /// <remarks>
        /// Whichever one tracks the injected motion is the cursor position the System drew; that
        /// address then anchors the regression assertion.
        /// </remarks>
        [Test]
        [Explicit("Real-rate: inject mouse after booting to desktop and dump the low-mem mouse globals to see the cursor track.")]
        [Timeout(1_800_000)]
        public void Diag_LiveMouse_MovesCursorGlobal_RealRate()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            string FwPath = Path.Combine(RetroCore.Testing.RepoFolders.Package("RetroCore.Chips.Apple"), "tests", "Harness", "Firmware", "342s0440-b.bin");
            string scsiImg = Path.Combine(RomRoot, "Media", "HardDisks", "hd1.img");
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            if (!File.Exists(scsiImg)) { Assert.Ignore($"SCSI image not present: {scsiImg}"); }
            byte[] firmware = File.ReadAllBytes(FwPath);

            const double RealPicInstrPerHostTick = AppleADBModemPic.InstructionCycleHz / 25_000_000.0;
            MacIIciMachineConfig config = new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = firmware,
                AdbPicInstrPerHostTick = RealPicInstrPerHostTick,
            };
            MacIIciMachine machine = new MacIIciMachine(config);
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();
            Assert.That(machine.Storage.MountFile(MacIIciMachine.ScsiSlotId, 0, scsiImg, readOnly: true), Is.True, "SCSI image must mount at ID 0");

            long step = 0; long nextInject = 250_000_000L; long nextDump = 100_000_000L; int toggle = 0;
            while (step < 850_000_000L)
            {
                // Inject mouse motion once the System is up (past the desktop appearing ~100M). Vary the delta
                // so HandleMouseTalk's last-packet dedup never coalesces it away, with a net +x/+y drift.
                if (step >= nextInject)
                {
                    int n = toggle++;
                    int dx = 3 + (n % 5);
                    int dy = 2 + (n % 3);
                    machine.MovePointer(dx, dy, button1: false, button2: false);
                    nextInject += 50_000L;
                }
                if (step >= nextDump)
                {
                    uint mtemp = ReadLongCpuVisible(machine, 0x0828u);
                    uint rawm = ReadLongCpuVisible(machine, 0x082Cu);
                    uint mouse = ReadLongCpuVisible(machine, 0x0830u);
                    ADBBus adb = machine.AdbBus;
                    AppleADBModemPic? picm = machine.AdbModem as RetroCore.Chips.Apple.ADB.AppleADBModemPic;
                    TestContext.Out.WriteLine($"  @{step / 1_000_000}M  Mouse(0830)=0x{mouse:X8} ({(short)(mouse >> 16)},{(short)mouse})  " +
                        $"RawMouse=0x{rawm:X8} | ADB-bus MouseTalks={adb.DbgMouseTalks} RespBits={adb.DbgResponseBits} " +
                        $"| fw->HOST bytes={picm?.DbgHostBytesOut} newactions={picm?.DbgNewActionChanges}");
                    nextDump += 100_000_000L;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) { break; }
                step++;
            }
            Assert.Pass("low-mem mouse-global trajectory captured");
        }

        /// <summary>
        /// EXPLORATORY (cursor-tracking root cause): boots to the desktop at the real PIC rate, injects mouse
        /// motion, and compares the TWO independent fw→host byte assemblers on the reply path:
        ///  - the MODEM's own assembler (<c>AppleADBModemPic.DbgHostBytesOut</c>) — what the previous session
        ///    cited as proof "the host received the bytes".
        ///  - the VIA shift register — the byte the 68030 actually reads.
        /// </summary>
        /// <remarks>
        /// When the two counts differ, the VIA misses bits or takes too many: a fault on the wires. When they
        /// agree and the last 16 bytes are clean mouse packets, the fault is behind the VIA.
        /// </remarks>
        [Test]
        [Explicit("Real-rate: compare modem-side vs host-VIA byte assemblers on the ADB reply path to localize the cursor-tracking bug.")]
        [Timeout(1_800_000)]
        public void Diag_LiveMouse_ReplyByteFraming_RealRate()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            string FwPath = Path.Combine(RetroCore.Testing.RepoFolders.Package("RetroCore.Chips.Apple"), "tests", "Harness", "Firmware", "342s0440-b.bin");
            string scsiImg = Path.Combine(RomRoot, "Media", "HardDisks", "hd1.img");
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            if (!File.Exists(scsiImg)) { Assert.Ignore($"SCSI image not present: {scsiImg}"); }
            byte[] firmware = File.ReadAllBytes(FwPath);

            const double RealPicInstrPerHostTick = AppleADBModemPic.InstructionCycleHz / 25_000_000.0;
            MacIIciMachineConfig config = new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = firmware,
                AdbPicInstrPerHostTick = RealPicInstrPerHostTick,
            };
            MacIIciMachine machine = new MacIIciMachine(config);
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();
            Assert.That(machine.Storage.MountFile(MacIIciMachine.ScsiSlotId, 0, scsiImg, readOnly: true), Is.True, "SCSI image must mount at ID 0");

            // The stop-to-start (Tlt) delay before the device drives its response was the only SEND timing NOT
            // recalibrated to the firmware rate (it had stayed at the 2 MHz-era 324/4 = 81, which lands just
            // past the firmware's RA3 poll window → 0xFF forwarded → all-FF ring). The shipping calibration now
            // sets it to 50 (see MacIIciMachine.ApplyFirmwareRateAdbCalibration). Leave the shipping value in
            // place by default; the MACIICI_TLT env var can override it to re-characterize the working window.
            string? tltEnv = Environment.GetEnvironmentVariable("MACIICI_TLT");
            if (!string.IsNullOrEmpty(tltEnv) && int.TryParse(tltEnv, out int tltParsed))
            {
                machine.AdbBus.CalTltTicks = tltParsed;
            }
            TestContext.Out.WriteLine($"=== CalTltTicks = {machine.AdbBus.CalTltTicks} (MACIICI_TLT env overrides) ===");

            // Boot to the desktop (~100M), then inject mouse motion and watch both assemblers. Capped well
            // below the 850M of the trajectory test so this run is shorter while still covering a wide
            // injection window.
            long step = 0; long nextInject = 150_000_000L; long nextDump = 25_000_000L; int toggle = 0;
            byte[] ring = new byte[16]; // the last bytes that came into the VIA's shift register
            int ringNext = 0;
            long bytesIn = 0;
            bool wasFull = false;
            while (step < 450_000_000L)
            {
                if (step >= nextInject)
                {
                    int n = toggle++;
                    int dx = 3 + (n % 5);
                    int dy = 2 + (n % 3);
                    machine.MovePointer(dx, dy, button1: false, button2: false);
                    nextInject += 50_000L;
                }
                if (step >= nextDump)
                {
                    uint rawm = ReadLongCpuVisible(machine, 0x082Cu);
                    uint mouse = ReadLongCpuVisible(machine, 0x0830u);
                    ADBBus adb = machine.AdbBus;
                    AppleADBModemPic? picm = machine.AdbModem as AppleADBModemPic;
                    System.Text.StringBuilder ringHex = new System.Text.StringBuilder(48);
                    for (int i = 0; i < ring.Length; i++) { ringHex.Append(ring[(ringNext + i) % ring.Length].ToString("X2")); ringHex.Append(' '); }
                    TestContext.Out.WriteLine(
                        $"@{step / 1_000_000}M Mouse=({(short)(mouse >> 16)},{(short)mouse}) RawMouse=0x{rawm:X8} | " +
                        $"MouseTalks={adb.DbgMouseTalks} RespBits={adb.DbgResponseBits} | " +
                        $"modem fw->HOST bytes={picm?.DbgHostBytesOut} | bytes in the VIA={bytesIn} | " +
                        $"last16=[{ringHex}]");
                    nextDump += 25_000_000L;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) { break; }
                step++;
                bool isFull = !machine.Via1.SrModeIsShiftOut && (machine.Via1.PeekByte(13) & 0x04) != 0;
                if (isFull && !wasFull)
                {
                    ring[ringNext] = machine.Via1.PeekByte(10);
                    ringNext = (ringNext + 1) % ring.Length;
                    bytesIn++;
                }
                wasFull = isFull;
            }
            Assert.Pass("reply-byte framing comparison captured");
        }

        /// <summary>
        /// Diagnoses the post-"Welcome to Macintosh" stall: histograms which 512-byte logical
        /// blocks the ROM <c>.Sony</c> driver actually requests from the floppy across the whole
        /// boot, so we can tell a retry-storm (the same block read millions of times because the
        /// returned data is wrong/unaccepted) from genuine broad progress (a spread of blocks).
        /// </summary>
        [Test]
        [Explicit("Histograms floppy block reads to classify the post-Welcome stall as retry-storm vs progress.")]
        [Timeout(900_000)]
        public void Diag_FloppyReadHistogram_PostWelcomeStall()
        {
            if (!RomAvailable())
            {
                Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs.");
            }
            string FwPath = Path.Combine(RetroCore.Testing.RepoFolders.Package("RetroCore.Chips.Apple"), "tests", "Harness", "Firmware", "342s0440-b.bin");
            string imgPath = Path.Combine(RomRoot, "Media", "Disks", "System 7.0 Install 1.img");
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            if (!File.Exists(imgPath)) { Assert.Ignore($"floppy image not present: {imgPath}"); }
            byte[] firmware = File.ReadAllBytes(FwPath);
            byte[] img = File.ReadAllBytes(imgPath);

            MacIIciMachineConfig config = new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = firmware,
            };
            MacIIciMachine machine = new MacIIciMachine(config);
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();

            // Histogram: logical block (offset / 512) -> request count. A retry-storm shows a few
            // blocks with millions of hits; real progress shows a broad spread with low counts.
            Dictionary<int, int> blockHits = new Dictionary<int, int>();
            long totalReads = 0;
            int maxBlockRequested = -1;
            int lastBlock = -1;
            long consecutiveSameBlock = 0;
            long maxConsecutiveSameBlock = 0;
            int stuckBlock = -1;

            SWIM1Controller sw = machine.Iwm;
            sw.ControllerId = "floppy0";
            sw.IsMountedCallback = (cid, unit) => true;
            sw.BlockReadCallback = (cid, unit, pos, count) =>
            {
                int blk = (int)(pos / 512);
                totalReads++;
                if (blockHits.TryGetValue(blk, out int c)) { blockHits[blk] = c + 1; }
                else { blockHits[blk] = 1; }
                if (blk > maxBlockRequested) { maxBlockRequested = blk; }
                // Track the longest run of the SAME block being re-requested back-to-back.
                if (blk == lastBlock)
                {
                    consecutiveSameBlock++;
                    if (consecutiveSameBlock > maxConsecutiveSameBlock)
                    {
                        maxConsecutiveSameBlock = consecutiveSameBlock;
                        stuckBlock = blk;
                    }
                }
                else { consecutiveSameBlock = 1; lastBlock = blk; }

                byte[] b = new byte[count];
                long avail = img.Length - pos;
                int n = (int)Math.Min(count, Math.Max(0L, avail));
                if (n > 0) { Array.Copy(img, pos, b, 0, n); }
                return b;
            };

            // Time-sample (step, distinct-blocks-so-far, highest-block, PC, display non-black%) so we
            // can see whether block-loading PLATEAUS (real stall) or keeps climbing (just slow).
            StringBuilder timeline = new StringBuilder();
            long nextSample = 200_000_000L;
            long step = 0;
            while (step < 2_500_000_000L)
            {
                if (step >= nextSample)
                {
                    uint[]? s = machine.Rbv.GetDisplayBuffer();
                    int nb = 0;
                    if (s != null) { for (int i = 0; i < s.Length; i++) { if ((s[i] & 0x00FFFFFFu) != 0u) { nb++; } } }
                    double dpct = s != null ? 100.0 * nb / s.Length : 0.0;
                    timeline.Append($"    @{step / 1_000_000}M: PC=0x{machine.Cpu68030.State.PC:X8} distinctBlocks={blockHits.Count} maxBlk={maxBlockRequested} reads={totalReads} disp={dpct:F2}%\n");
                    nextSample += 200_000_000L;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) { break; }
                step++;
            }

            // Find the top-5 most-requested blocks (no LINQ — manual selection passes).
            int distinct = blockHits.Count;
            int[] topBlk = new int[5];
            int[] topCnt = new int[5];
            for (int i = 0; i < 5; i++) { topBlk[i] = -1; topCnt[i] = 0; }
            int[] hitBlocks = new int[blockHits.Count];
            blockHits.Keys.CopyTo(hitBlocks, 0);
            for (int h = 0; h < hitBlocks.Length; h++)
            {
                int blk = hitBlocks[h], cnt = blockHits[blk];
                // Insertion into the descending top-5.
                for (int i = 0; i < 5; i++)
                {
                    if (cnt > topCnt[i])
                    {
                        for (int j = 4; j > i; j--) { topCnt[j] = topCnt[j - 1]; topBlk[j] = topBlk[j - 1]; }
                        topCnt[i] = cnt; topBlk[i] = blk;
                        break;
                    }
                }
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"=== floppy block-read histogram after {step:N0} steps ===");
            sb.AppendLine($"  final PC                 = 0x{machine.Cpu68030.State.PC:X8}");
            sb.AppendLine($"  total block reads        = {totalReads:N0}");
            sb.AppendLine($"  DISTINCT blocks read     = {distinct:N0}  (image has {img.Length / 512:N0} blocks)");
            sb.AppendLine($"  highest block requested  = {maxBlockRequested} (of {img.Length / 512 - 1})");
            sb.AppendLine($"  longest same-block run   = {maxConsecutiveSameBlock:N0} consecutive on block {stuckBlock}");
            sb.AppendLine("  top-5 most-requested blocks (block = count):");
            for (int i = 0; i < 5; i++)
            {
                if (topBlk[i] >= 0)
                {
                    sb.AppendLine($"     block {topBlk[i],5} = {topCnt[i]:N0} reads");
                }
            }
            // Interpretation guard rails.
            if (distinct <= 8)
            {
                sb.AppendLine("  => VERY FEW distinct blocks — the driver never gets past the boot blocks (stalled on track 0).");
            }
            else if (maxConsecutiveSameBlock > 10_000)
            {
                sb.AppendLine($"  => RETRY-STORM on block {stuckBlock} — the driver keeps re-reading one block (bad/unaccepted data).");
            }
            else
            {
                sb.AppendLine("  => broad spread — the driver IS making progress across the disk (may just need more steps).");
            }
            sb.AppendLine("  timeline (distinctBlocks climbing = progress; flat = stalled):");
            sb.Append(timeline.ToString());
            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("floppy read-histogram captured");
        }

        /// <summary>
        /// Saves the current RBV framebuffer (expected 640x480 ARGB) as a 24-bit BMP at
        /// <paramref name="path"/> so a boot screen can be inspected visually.
        /// </summary>
        /// <param name="machine">
        /// The machine whose picture is saved.
        /// </param>
        /// <param name="path">
        /// The file to write.
        /// </param>
        private static void SaveFramebufferBmp(MacIIciMachine machine, string path)
        {
            uint[]? shot = machine.Rbv.GetDisplayBuffer();
            if (shot == null || shot.Length != 307200) { return; }
            const int W = 640, H = 480;
            int rowBytes = W * 3;
            byte[] bmp = new byte[54 + rowBytes * H];
            bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
            int fileSize = bmp.Length;
            bmp[2] = (byte)fileSize; bmp[3] = (byte)(fileSize >> 8); bmp[4] = (byte)(fileSize >> 16); bmp[5] = (byte)(fileSize >> 24);
            bmp[10] = 54; bmp[14] = 40;
            bmp[18] = (byte)(W & 0xFF); bmp[19] = (byte)(W >> 8);
            bmp[22] = (byte)(H & 0xFF); bmp[23] = (byte)(H >> 8);
            bmp[26] = 1; bmp[28] = 24;
            for (int y = 0; y < H; y++)
            {
                int srcRow = y * W;
                int dstRow = 54 + (H - 1 - y) * rowBytes;
                for (int x = 0; x < W; x++)
                {
                    uint px = shot[srcRow + x];
                    int di = dstRow + x * 3;
                    bmp[di] = (byte)px; bmp[di + 1] = (byte)(px >> 8); bmp[di + 2] = (byte)(px >> 16);
                }
            }
            File.WriteAllBytes(path, bmp);
        }

        /// <summary>
        /// Counts non-black pixels in the current framebuffer (percentage).
        /// </summary>
        /// <param name="machine">
        /// The machine whose picture is counted.
        /// </param>
        /// <returns>
        /// The part of the pixels that is not black, 0 to 100.
        /// </returns>
        private static double NonBlackPct(MacIIciMachine machine)
        {
            uint[]? s = machine.Rbv.GetDisplayBuffer();
            if (s == null) { return 0.0; }
            int nb = 0;
            for (int i = 0; i < s.Length; i++) { if ((s[i] & 0x00FFFFFFu) != 0u) { nb++; } }
            return 100.0 * nb / s.Length;
        }

        /// <summary>
        /// Confirms the NCR5380 SCSI controller path end-to-end under ROM control: with a SCSI
        /// image mounted at ID 0 and NO floppy, boot the real ROM and observe whether its
        /// boot-device scan actually SELECTs the target and issues a READ for block 0.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This is the "confirm the controller first" probe. It wraps the mounted target's
        /// <see cref="SCSIFullDevice.BlockReadCallback"/> to count ROM-driven reads and capture
        /// the bytes of the first block served.
        /// </para>
        /// <para>
        /// Expected with a BARE-HFS image (no Apple partition map — block 0 = <c>0x4C4B 'LK'</c>
        /// HFS boot-block signature, not <c>0x4552 'ER'</c> Driver Descriptor Record):
        /// </para>
        ///  - reads > 0 — the controller + bus + target + storage path delivers blocks under
        ///    ROM control, i.e. the controller is GOOD.
        ///  - first block begins with <c>0x4C 0x4B</c> — the ROM read the HFS boot block; the
        ///    absence of an <c>'ER'</c> Driver Descriptor Record is why the IIci SCSI Manager
        ///    then rejects the volume and the boot parks in the device-scan loop (ROM+0x786A).
        /// <para>
        /// If reads are 0, the SELECT/READ handshake is the real blocker (NCR5380 or bus) — a
        /// very different repair than "the image needs an Apple partition map".
        /// </para>
        /// </remarks>
        [Test]
        [Explicit("Boots the IIci ROM with a SCSI image mounted; confirms the ROM SELECTs the target and reads block 0.")]
        [Timeout(900_000)]
        public void Diag_ScsiBoot_TargetReadProbe()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }

            // Apple-partitioned 20 MB SCSI image from archive.org "MacOS System 7.0.1 Compilation"
            // (pce-macplus hd1.img): block 0 is a real Driver Descriptor Record ('ER' = 0x4552)
            // followed by an Apple Partition Map ('PM' = 0x504D) — the structure the IIci SCSI
            // Manager requires for a hard-disk startup volume.
            string scsiImg = Path.Combine(RomRoot, "Media", "HardDisks", "hd1.img");
            if (!File.Exists(scsiImg)) { Assert.Ignore($"SCSI image not present: {scsiImg}"); }

            string FwPath = Path.Combine(RetroCore.Testing.RepoFolders.Package("RetroCore.Chips.Apple"), "tests", "Harness", "Firmware", "342s0440-b.bin");
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            byte[] firmware = File.ReadAllBytes(FwPath);

            MacIIciMachineConfig config = new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = firmware,
            };
            MacIIciMachine machine = new MacIIciMachine(config);
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();

            // Mount the image as SCSI ID 0 (the internal-drive ID the ROM scans first). No floppy
            // is mounted, so SCSI is the only boot candidate the scan can find.
            bool mounted = machine.Storage.MountFile(MacIIciMachine.ScsiSlotId, 0, scsiImg, readOnly: true);
            Assert.That(mounted, Is.True, "SCSI image must mount at ID 0");

            // Grab the live target and WRAP its block-read callback so we can see exactly what the
            // ROM asks for. The inner callback (StorageManager.ReadBlock) still serves the bytes.
            SCSIFullDevice? target = machine.GetMountedScsiTargetForTest(0);
            Assert.That(target, Is.Not.Null, "a SCSI target must be wired at ID 0 after mount");
            BlockReadDelegate? inner = target!.BlockReadCallback;
            Assert.That(inner, Is.Not.Null, "mounted target must have a block-read callback wired to storage");

            long readCount = 0;          // total ROM-driven block reads on this target
            long firstPos = -1;          // byte offset of the first read (block 0 => 0)
            byte[]? firstBlock = null;   // bytes the controller served for the first read
            const int PosRingLen = 16;
            long[] posRing = new long[PosRingLen];
            int[] cntRing = new int[PosRingLen];
            int posRingFill = 0;

            target.BlockReadCallback = (cid, unit, pos, count) =>
            {
                byte[] data = inner!(cid, unit, pos, count);
                readCount++;
                if (firstPos < 0)
                {
                    firstPos = pos;
                    int keep = Math.Min(data.Length, 16);
                    firstBlock = new byte[keep];
                    Array.Copy(data, 0, firstBlock, 0, keep);
                }
                if (posRingFill < PosRingLen)
                {
                    posRing[posRingFill] = pos;
                    cntRing[posRingFill] = count;
                    posRingFill++;
                }
                return data;
            };

            // Boot until the device-scan loop parks (PC settles in the 0x786x scan window) or we
            // hit the instruction budget. The scan loop oscillates around ROM+0x786A/0x7870.
            const uint ScanLoLive = 0x40807860u;
            const uint ScanHiLive = 0x40807880u;
            const long Budget = 120_000_000L;
            long step = 0;
            int parkRun = 0;
            bool parked = false;
            while (step < Budget)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc >= ScanLoLive && pc <= ScanHiLive)
                {
                    parkRun++;
                    if (parkRun >= 200_000) { parked = true; break; }
                }
                else { parkRun = 0; }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) { break; }
                step++;
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=== IIci SCSI boot read-probe (controller confirmation) ===");
            sb.AppendLine($"  image                 : {scsiImg}");
            sb.AppendLine($"  instructions executed : {step:N0}  (budget {Budget:N0})");
            sb.AppendLine($"  reached scan-loop park: {parked}  final PC=0x{machine.Cpu68030.State.PC:X8}");
            sb.AppendLine($"  ROM-driven SCSI reads : {readCount}");
            sb.AppendLine($"  first read byte offset: {(firstPos < 0 ? "(none)" : "0x" + firstPos.ToString("X"))}");
            if (firstBlock != null)
            {
                StringBuilder hex = new StringBuilder();
                for (int i = 0; i < firstBlock.Length; i++) { hex.Append(firstBlock[i].ToString("X2")); hex.Append(' '); }
                string sig = firstBlock.Length >= 2 ? $"0x{firstBlock[0]:X2}{firstBlock[1]:X2}" : "??";
                string sigName = sig == "0x4C4B" ? "'LK' HFS boot block (bare HFS, no partition map)"
                               : sig == "0x4552" ? "'ER' Apple Driver Descriptor Record (partitioned disk)"
                               : "unrecognised";
                sb.AppendLine($"  first block bytes     : {hex}");
                sb.AppendLine($"  first block signature : {sig} = {sigName}");
            }
            if (posRingFill > 0)
            {
                sb.Append("  read positions        :");
                for (int i = 0; i < posRingFill; i++) { sb.Append($" 0x{posRing[i]:X}({cntRing[i]})"); }
                sb.AppendLine();
            }
            sb.AppendLine();
            sb.AppendLine(readCount > 0
                ? "  VERDICT: controller GOOD — the ROM SELECTed the target and read block 0. The"
                + "\n           NCR5380 SELECT/READ handshake works once the SCSI bus is clocked by the"
                + "\n           scheduler (host adapter -> SCSIBus.Clock() -> target bus-settle timer ->"
                + "\n           target asserts BSY). Whether the boot proceeds depends on the image's"
                + "\n           partition map / driver content."
                : "  VERDICT: NO reads served — the SELECT/READ handshake (NCR5380 or bus) is the"
                + "\n           blocker, NOT the image format. Investigate the controller next.");
            TestContext.Out.WriteLine(sb.ToString());

            // Diagnostic, not a gate (matches the other Diag_* probes): the VERDICT line above is
            // the deliverable. As measured 2026-06-13 the controller serves ZERO ROM-driven reads —
            // the SELECT/READ handshake, not the image format, is the SCSI-boot blocker.
            Assert.Pass(readCount > 0
                ? $"controller served {readCount} ROM-driven SCSI read(s); see output for block-0 signature"
                : "controller served NO ROM-driven reads — SELECT/READ handshake is the blocker (see output)");
        }

        /// <summary>
        /// Disassembles the IIci ROM's code path immediately after it reads the SCSI Driver
        /// Descriptor Record (block 0) — from the read site at ROM+0x077A2 through the DDR
        /// validation / rejection branch that sends the boot back to the device-scan loop — to
        /// reveal the criterion by which it declines the disk before reading the partition map.
        /// </summary>
        [Test]
        [Explicit("Disassembles the ROM path after the SCSI block-0 (DDR) read to find why the disk is rejected.")]
        [Timeout(900_000)]
        public void Diag_ScsiBoot_DisassembleRejectPath()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            string scsiImg = Path.Combine(RomRoot, "Media", "HardDisks", "hd1.img");
            if (!File.Exists(scsiImg)) { Assert.Ignore($"SCSI image not present: {scsiImg}"); }
            string FwPath = Path.Combine(RetroCore.Testing.RepoFolders.Package("RetroCore.Chips.Apple"), "tests", "Harness", "Firmware", "342s0440-b.bin");
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            byte[] firmware = File.ReadAllBytes(FwPath);

            MacIIciMachineConfig config = new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = firmware,
            };
            MacIIciMachine machine = new MacIIciMachine(config);
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();
            Assert.That(machine.Storage.MountFile(MacIIciMachine.ScsiSlotId, 0, scsiImg, readOnly: true), Is.True, "SCSI image must mount");

            SCSIFullDevice? target = machine.GetMountedScsiTargetForTest(0);
            BlockReadDelegate? inner = target!.BlockReadCallback;
            bool sawBlock0 = false;
            target.BlockReadCallback = (cid, unit, pos, count) =>
            {
                byte[] data = inner!(cid, unit, pos, count);
                if (pos == 0) { sawBlock0 = true; }
                return data;
            };

            // Phase 1: run until the FIRST block-0 read has happened.
            const long Budget = 160_000_000L;
            long step = 0;
            while (step < Budget && !sawBlock0)
            {
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) { break; }
                step++;
            }
            Assert.That(sawBlock0, Is.True, "the ROM must read block 0 before we can trace the reject path");

            // Phase 2: record the distinct-consecutive PC trail until the boot parks back in the
            // device-scan loop (PC in 0x7860..0x7880 for 4000 consecutive instructions).
            const uint ScanLo = 0x40807860u, ScanHi = 0x40807880u;
            const int Cap = 1400;
            uint[] trail = new uint[Cap];
            int trailN = 0;
            uint prevPc = 0xFFFFFFFFu;
            int parkRun = 0;
            long traced = 0;
            while (step < Budget && traced < 6_000_000L)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc != prevPc)
                {
                    if (trailN < Cap) { trail[trailN++] = pc; }
                    prevPc = pc;
                }
                if (pc >= ScanLo && pc <= ScanHi) { parkRun++; if (parkRun >= 4000) { break; } }
                else { parkRun = 0; }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) { break; }
                step++; traced++;
            }

            // Disassemble the distinct ROM PCs visited on the path (dedupe repeats, keep first-seen order).
            RetroCore.CPU.Base.DisassemblerBase? disasm = machine.Cpu68030.DebuggerDisassembler;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=== ROM path after SCSI block-0 (DDR) read ===");
            sb.AppendLine($"  trail length (distinct-consecutive PCs): {trailN}{(trailN >= Cap ? " (capped)" : "")}");
            sb.AppendLine($"  final PC: 0x{machine.Cpu68030.State.PC:X8}");
            sb.AppendLine();
            // Static window around the read site for reference (range disasm handles 68k lengths).
            sb.AppendLine("  --- static disasm around the read site (ROM+0x07760..0x077F0) ---");
            if (disasm != null)
            {
                System.Collections.Generic.Dictionary<uint, string> win = disasm.Disassemble(0x40807760u, 0x408077F0u);
                System.Collections.Generic.List<uint> keys = new System.Collections.Generic.List<uint>(win.Keys);
                keys.Sort();
                for (int i = 0; i < keys.Count; i++)
                {
                    uint off = (keys[i] - 0x40000000u) & 0x7FFFFu;
                    sb.AppendLine($"    ROM+0x{off:X5}: {win[keys[i]]}");
                }
            }
            sb.AppendLine();
            sb.AppendLine($"  --- executed path IN ORDER, LAST 120 of {trailN} (just before park = the reject branch) ---");
            if (disasm != null)
            {
                int startTail = trailN > 120 ? trailN - 120 : 0;
                for (int i = startTail; i < trailN; i++)
                {
                    uint pc = trail[i];
                    uint off2 = (pc - 0x40000000u) & 0x7FFFFu;
                    string l2 = (pc >= 0x40000000u && pc <= 0x4FFFFFFFu) ? disasm.DisassembleSingleInstruction(pc) : "(non-ROM)";
                    string n2 = "";
                    if (l2.Contains("ILLEGAL") && pc >= 0x40000000u && pc <= 0x4FFFFFFFu)
                    {
                        ushort op2 = machine.Cpu68030.Bus.ReadMemory16(pc);
                        if ((op2 & 0xF000) == 0xA000) { n2 = $"  ; A-trap 0x{op2:X4}"; }
                    }
                    sb.AppendLine($"    ROM+0x{off2:X5}: {l2}{n2}");
                }
            }
            sb.AppendLine();
            sb.AppendLine("  --- executed path IN ORDER (consecutive-dedup), first 200 ---");
            if (disasm != null)
            {
                int shown = 0;
                for (int i = 0; i < trailN && shown < 200; i++)
                {
                    uint pc = trail[i];
                    uint off = (pc - 0x40000000u) & 0x7FFFFu;
                    string line = (pc >= 0x40000000u && pc <= 0x4FFFFFFFu) ? disasm.DisassembleSingleInstruction(pc) : "(non-ROM)";
                    // Decode A-line traps the disassembler renders as ILLEGAL: read the opcode word.
                    string note = "";
                    if (line.Contains("ILLEGAL") && pc >= 0x40000000u && pc <= 0x4FFFFFFFu)
                    {
                        ushort op = machine.Cpu68030.Bus.ReadMemory16(pc);
                        if ((op & 0xF000) == 0xA000) { note = $"  ; A-trap 0x{op:X4}"; }
                        else if ((op & 0xF000) == 0xF000) { note = $"  ; F-trap 0x{op:X4}"; }
                    }
                    sb.AppendLine($"    ROM+0x{off:X5}: {line}{note}");
                    shown++;
                }
            }
            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("reject-path disassembly captured (see output)");
        }

        /// <summary>
        /// Captures the operands of the IIci ROM's driver-descriptor type compare (ROM+0x07264:
        /// <c>cmp.w (0x6,A0),D1</c> inside FUN_40007224) when booting hd1.img. D1 is the driver
        /// ddType the ROM is searching for; (A0+6) is the on-disk ddType in the Driver Descriptor
        /// Record.
        /// </summary>
        /// <remarks>
        /// If they differ, the ROM rejects the disk — this shows the exact values.
        /// </remarks>
        [Test]
        [Explicit("Captures the ROM's ddType compare (ROM+0x07264) operands to see why the SCSI disk is rejected.")]
        [Timeout(900_000)]
        public void Diag_ScsiBoot_DdrTypeCompare()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            string scsiImg = Path.Combine(RomRoot, "Media", "HardDisks", "hd1.img");
            if (!File.Exists(scsiImg)) { Assert.Ignore($"SCSI image not present: {scsiImg}"); }
            string FwPath = Path.Combine(RetroCore.Testing.RepoFolders.Package("RetroCore.Chips.Apple"), "tests", "Harness", "Firmware", "342s0440-b.bin");
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            byte[] firmware = File.ReadAllBytes(FwPath);

            MacIIciMachineConfig config = new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = firmware,
            };
            MacIIciMachine machine = new MacIIciMachine(config);
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();
            Assert.That(machine.Storage.MountFile(MacIIciMachine.ScsiSlotId, 0, scsiImg, readOnly: true), Is.True, "SCSI image must mount");

            // Hook the ID-0 target's block read: only the id-0 disk delivers block 0 (empty ids time
            // out in selection and never call this). That lets us trace the validator pass that
            // actually reads our disk, not an empty-id timeout.
            SCSIFullDevice? tgt = machine.GetMountedScsiTargetForTest(0);
            Assert.That(tgt, Is.Not.Null, "id-0 target must be mounted");
            BlockReadDelegate? innerCb = tgt!.BlockReadCallback;
            bool id0ReadDone = false;
            tgt.BlockReadCallback = (cid, unit, pos, count) =>
            {
                byte[] d = innerCb!(cid, unit, pos, count);
                if (pos == 0) { id0ReadDone = true; }
                return d;
            };

            const long Budget = 240_000_000L;
            long step = 0;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=== BootScsi_ReadAndValidateDDR pass for the ID-0 disk (hd1.img) ===");
            sb.AppendLine("  branch map: 0x7246 'ER' check; 0x7252 drvrCount; 0x7264 ddType cmp;");
            sb.AppendLine("              0x7272 DRIVER MATCHED (boot proceeds); 0x72CE ret0; 0x72D6 ret-1 (REJECT)");
            sb.AppendLine();

            // 1) Run until the id-0 block-0 read has actually been delivered.
            while (step < Budget && !id0ReadDone)
            {
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) { break; }
                step++;
            }
            sb.AppendLine($"  id-0 block-0 delivered={id0ReadDone} at step {step:N0}");
            // 2) Run until that read returns into the validator at 0x7242, sampling the NCR chip
            //    registers so we can see the DATA-IN transfer setup (Mode DMA bit, Target Command
            //    phase, Current SCSI Bus Status phase/REQ) — the data must move via these.
            System.Collections.Generic.Dictionary<byte, long> modeSeen = new System.Collections.Generic.Dictionary<byte, long>();
            System.Collections.Generic.Dictionary<byte, long> tcrSeen = new System.Collections.Generic.Dictionary<byte, long>();
            System.Collections.Generic.Dictionary<byte, long> statSeen = new System.Collections.Generic.Dictionary<byte, long>();
            long sub = 0;
            while (step < Budget && machine.Cpu68030.State.PC != 0x40807242u)
            {
                if ((sub++ & 0xFF) == 0)
                {
                    byte mode = machine.Scsi.ReadRegister(2, peek: true);
                    byte tcr = machine.Scsi.ReadRegister(3, peek: true);
                    byte stat = machine.Scsi.ReadRegister(4, peek: true);
                    modeSeen.TryGetValue(mode, out long mc); modeSeen[mode] = mc + 1;
                    tcrSeen.TryGetValue((byte)(tcr & 0x07), out long tc); tcrSeen[(byte)(tcr & 0x07)] = tc + 1;
                    statSeen.TryGetValue((byte)(stat & 0x27), out long sc); statSeen[(byte)(stat & 0x27)] = sc + 1; // REQ + phase(MSG/CD/IO)
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) { break; }
                step++;
            }
            sb.Append("  Mode reg (bit1=DMA): ");
            byte[] modeValues = new byte[modeSeen.Count];
            modeSeen.Keys.CopyTo(modeValues, 0);
            for (int i = 0; i < modeValues.Length; i++) { sb.Append($"0x{modeValues[i]:X2}={modeSeen[modeValues[i]]} "); }
            sb.AppendLine();
            sb.Append("  TCR phase bits (TC_IO=1,CD=2,MSG=4): ");
            byte[] tcrValues = new byte[tcrSeen.Count];
            tcrSeen.Keys.CopyTo(tcrValues, 0);
            for (int i = 0; i < tcrValues.Length; i++) { sb.Append($"0x{tcrValues[i]:X1}={tcrSeen[tcrValues[i]]} "); }
            sb.AppendLine();
            sb.Append("  Bus status REQ+phase (bit5 REQ, bit2 I/O, bit1 CD, bit0... ): ");
            byte[] statValues = new byte[statSeen.Count];
            statSeen.Keys.CopyTo(statValues, 0);
            for (int i = 0; i < statValues.Length; i++) { sb.Append($"0x{statValues[i]:X2}={statSeen[statValues[i]]} "); }
            sb.AppendLine();
            sb.AppendLine($"  validator resumed at 0x7242 (step {step:N0}); D3=0x{machine.Cpu68030.State.D3:X8}");

            // 3) Trace the validator branch to its return, capturing the DDR fields it checks.
            uint prev = 0;
            for (int i = 0; i < 400_000 && step < Budget; i++)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc != prev && pc >= 0x40807224u && pc <= 0x408072E0u)
                {
                    uint off = (pc - 0x40000000u) & 0x7FFFFu;
                    string note = pc == 0x40807246u ? $"  buffer(SP)[0..15] = {ReadLongCpuVisible(machine, machine.Cpu68030.State.SSP):X8} {ReadLongCpuVisible(machine, machine.Cpu68030.State.SSP + 4u):X8} {ReadLongCpuVisible(machine, machine.Cpu68030.State.SSP + 8u):X8} {ReadLongCpuVisible(machine, machine.Cpu68030.State.SSP + 12u):X8}  (A2={machine.Cpu68030.State.A2:X8} SP={machine.Cpu68030.State.SSP:X8}; want 4552...)"
                                : pc == 0x40807252u ? $"  drvrCount=0x{ReadLongCpuVisible(machine, machine.Cpu68030.State.A2 + 0x10u) >> 16:X4}"
                                : pc == 0x40807264u ? $"  wantType(D1)=0x{machine.Cpu68030.State.D1 & 0xFFFF:X4}  ddType(A0+6)=0x{ReadLongCpuVisible(machine, machine.Cpu68030.State.A0 + 4u) & 0xFFFF:X4}"
                                : pc == 0x40807272u ? "  <- DRIVER MATCHED -> loads driver, boot SHOULD proceed"
                                : pc == 0x408072CEu ? "  <- RET 0"
                                : pc == 0x408072D6u ? "  <- RET -1 (DDR REJECTED)"
                                : "";
                    sb.AppendLine($"    ROM+0x{off:X5}{note}");
                    prev = pc;
                    if (pc == 0x408072CEu || pc == 0x408072D6u) { break; }
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) { break; }
                step++;
            }
            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("ID-0 DDR validation pass captured (see output)");
        }

        /// <summary>
        /// Traces the full SCSI read sequence the IIci ROM issues against a mounted Apple-partitioned
        /// image: each read's LBA + byte count + the ROM PC that drove it, whether it ever reads past
        /// block 0 (the partition map / driver), and where the boot ends. Pinpoints exactly where the
        /// SCSI boot stops after reading the Driver Descriptor Record.
        /// </summary>
        [Test]
        [Explicit("Traces the IIci ROM's SCSI read sequence (LBAs + driving PC) against hd1.img to find where the boot stops after block 0.")]
        [Timeout(900_000)]
        public void Diag_ScsiBoot_ReadSequence()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            string scsiImg = Path.Combine(RomRoot, "Media", "HardDisks", "hd1.img");
            if (!File.Exists(scsiImg)) { Assert.Ignore($"SCSI image not present: {scsiImg}"); }
            string FwPath = Path.Combine(RetroCore.Testing.RepoFolders.Package("RetroCore.Chips.Apple"), "tests", "Harness", "Firmware", "342s0440-b.bin");
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            byte[] firmware = File.ReadAllBytes(FwPath);

            MacIIciMachineConfig config = new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = firmware,
            };
            MacIIciMachine machine = new MacIIciMachine(config);
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();
            Assert.That(machine.Storage.MountFile(MacIIciMachine.ScsiSlotId, 0, scsiImg, readOnly: true), Is.True, "SCSI image must mount at ID 0");

            SCSIFullDevice? target = machine.GetMountedScsiTargetForTest(0);
            Assert.That(target, Is.Not.Null, "target must be wired");
            BlockReadDelegate? inner = target!.BlockReadCallback;

            const int Cap = 120;
            long[] lba = new long[Cap];
            int[] cnt = new int[Cap];
            uint[] drivePc = new uint[Cap];
            long[] atStep = new long[Cap];
            int reads = 0;
            byte[]? block0 = null;
            long curStep = 0;

            target.BlockReadCallback = (cid, unit, pos, count) =>
            {
                byte[] data = inner!(cid, unit, pos, count);
                if (reads < Cap)
                {
                    lba[reads] = pos / 512;
                    cnt[reads] = count;
                    drivePc[reads] = machine.Cpu68030.State.PC;
                    atStep[reads] = curStep;
                }
                if (pos == 0 && block0 == null) { block0 = (byte[])data.Clone(); }
                reads++;
                return data;
            };

            const long Budget = 160_000_000L;
            long maxLba = 0;
            while (curStep < Budget)
            {
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) { break; }
                curStep++;
            }
            for (int i = 0; i < reads && i < Cap; i++) { if (lba[i] > maxLba) { maxLba = lba[i]; } }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=== IIci SCSI read sequence (hd1.img) ===");
            sb.AppendLine($"  instructions      : {curStep:N0}");
            sb.AppendLine($"  final CPU PC      : 0x{machine.Cpu68030.State.PC:X8}");
            sb.AppendLine($"  total reads       : {reads}");
            sb.AppendLine($"  highest LBA read  : {maxLba}  ({(maxLba == 0 ? "ONLY block 0 — never reached the partition map" : "read past block 0")})");
            if (block0 != null && block0.Length >= 18)
            {
                // Apple Driver Descriptor Record (big-endian): sbSig(2) sbBlkSize(2) sbBlkCount(4)
                // sbDevType(2) sbDevId(2) sbData(4) sbDrvrCount(2) ...
                int sig = (block0[0] << 8) | block0[1];
                int blkSize = (block0[2] << 8) | block0[3];
                long blkCount = ((long)block0[4] << 24) | ((long)block0[5] << 16) | ((long)block0[6] << 8) | block0[7];
                int drvrCount = (block0[16] << 8) | block0[17];
                sb.AppendLine($"  DDR sig=0x{sig:X4} blkSize={blkSize} blkCount={blkCount} drvrCount={drvrCount}");
            }
            int show = reads < Cap ? reads : Cap;
            sb.AppendLine($"  --- first {show} reads (LBA x count @ romPC, step) ---");
            for (int i = 0; i < show; i++)
            {
                uint off = (drivePc[i] - 0x40000000u) & 0x7FFFFu;
                sb.AppendLine($"    #{i,-3} LBA {lba[i],-6} x{cnt[i],-4} @ 0x{drivePc[i]:X8} (ROM+0x{off:X5})  step {atStep[i]:N0}");
            }
            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass($"captured {reads} SCSI reads, highest LBA {maxLba}");
        }

        /// <summary>
        /// Localises the ADB-PIC clock-timing coupling by booting the SAME real ROM + firmware
        /// twice — once with the modem in per-instruction lockstep (config.AdbModemSchedulerHz = 0,
        /// the working cadence) and once on the scheduler at the real PIC rate (C7M/4 = 1.9584 MHz,
        /// the rate that stalls InitADB at ROM+0xA8E6) — and dumps, for each, where the boot ends,
        /// how many modem→host bytes / IRQ transitions / host newaction transitions occurred, and
        /// the PIC PC range while the CPU sits in the InitADB wait. The difference shows whether the
        /// PIC stops producing bytes (PIC-side starvation) or produces them but the host never
        /// advances (host/VIA-side), and whether the PIC is stuck in a tight wait loop.
        /// </summary>
        [Test]
        [Explicit("Compares the ADB-PIC InitADB handshake at per-instruction lockstep vs the real PIC rate to localise the clock-timing coupling.")]
        [Timeout(900_000)]
        public void Diag_AdbHandshake_LockstepVsRealRate()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            string FwPath = Path.Combine(RetroCore.Testing.RepoFolders.Package("RetroCore.Chips.Apple"), "tests", "Harness", "Firmware", "342s0440-b.bin");
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            byte[] firmware = File.ReadAllBytes(FwPath);

            // Test ticking the PIC at the CPU CLOCK speed (25 MHz) — the idea being: lockstep
            // (per-instruction) works, so a scheduler tick at the CPU's own clock should reproduce
            // a working cadence. Compare lockstep vs CpuClockHz vs CpuClockHz/4 (~per-instruction
            // average) vs the real PIC rate (known-bad).
            double cpuHz = 25_000_000.0;
            double realPicHz = 31_334_400.0 / 4.0 / 4.0; // 1.9584 MHz (real, known to stall)
            double[] rates = { 0.0, cpuHz, cpuHz / 4.0, realPicHz };
            string[] names = { "lockstep (Hz=0)", "CPU clock (25 MHz)", "CpuClk/4 (6.25 MHz)", "real PIC (1.9584 MHz)" };
            // Modest budget per rate — enough to see whether each clears InitADB or dwells there.
            long[] budgets = { 120_000_000L, 120_000_000L, 120_000_000L, 120_000_000L };

            // CPU window that brackets the InitADB VIA1 shift-in wait (ROM+0xA8E6).
            const uint InitAdbLo = 0x4080A8C0u;
            const uint InitAdbHi = 0x4080A920u;

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=== ADB-PIC handshake: lockstep vs real rate ===");

            for (int r = 0; r < rates.Length; r++)
            {
                MacIIciMachineConfig config = new MacIIciMachineConfig
                {
                    AdbModem = AdbModemImplementation.PicFirmware,
                    AdbPicFirmware = firmware,
                    AdbModemSchedulerHz = rates[r],
                };
                MacIIciMachine machine = new MacIIciMachine(config);
                Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
                machine.Reset();

                int dataToHost = 0;     // modem → host bytes (OnDataToHost)
                int irqChanges = 0;     // ADB IRQ line transitions
                machine.AdbModem.OnDataToHost += b => dataToHost++;
                machine.AdbModem.OnIrqChanged += a => irqChanges++;
                AppleADBModemPic pic = (AppleADBModemPic)machine.AdbModem;

                long budget = budgets[r];
                long step = 0;
                long firstAtInitAdb = -1, lastAtInitAdb = -1, instrInWait = 0;
                int newactionChanges = 0;
                byte prevNewaction = 0xFF;
                // Dwell histogram over the LAST stretch of the run: where does the CPU end up?
                long lastWindowStart = budget - 2_000_000L;
                long inWaitLate = 0, totalLate = 0;

                while (step < budget)
                {
                    uint pc = machine.Cpu68030.State.PC;
                    bool inWait = pc >= InitAdbLo && pc <= InitAdbHi;
                    if (inWait)
                    {
                        if (firstAtInitAdb < 0) { firstAtInitAdb = step; }
                        lastAtInitAdb = step;
                        instrInWait++;
                    }
                    if (step >= lastWindowStart)
                    {
                        totalLate++;
                        if (inWait) { inWaitLate++; }
                    }
                    byte na = machine.AdbModem.Newaction;
                    if (na != prevNewaction) { newactionChanges++; prevNewaction = na; }

                    if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) { break; }
                    step++;
                }

                double lateInWaitPct = totalLate > 0 ? 100.0 * inWaitLate / totalLate : 0.0;
                sb.AppendLine();
                sb.AppendLine($"--- {names[r]} ---");
                sb.AppendLine($"  instructions run        : {step:N0} (budget {budget:N0})");
                sb.AppendLine($"  final CPU PC            : 0x{machine.Cpu68030.State.PC:X8}");
                sb.AppendLine($"  instrs in InitADB wait  : {instrInWait:N0}  (first {firstAtInitAdb:N0}, last {lastAtInitAdb:N0})");
                sb.AppendLine($"  last-2M-instr in wait   : {lateInWaitPct:F1}%  ({inWaitLate:N0}/{totalLate:N0}) -> {(lateInWaitPct > 50.0 ? "STUCK in InitADB" : "progressed past")}" );
                sb.AppendLine($"  modem->host bytes       : {dataToHost}");
                sb.AppendLine($"  ADB IRQ transitions     : {irqChanges}");
                sb.AppendLine($"  host newaction changes  : {newactionChanges}");
                sb.AppendLine($"  final newaction (RA0/1) : 0x{machine.AdbModem.Newaction:X2}");
                _ = pic;
            }

            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("ADB handshake lockstep-vs-real comparison captured (see output)");
        }

        /// <summary>
        /// Captures the ADB byte sequences in BOTH directions (modem→host via OnDataToHost,
        /// host→modem as the transceiver sees them) around the InitADB window at lockstep vs the real PIC
        /// rate, and reports the FIRST index where the two rates' sequences diverge. That index
        /// localises whether the rate-dependent corruption is in the host command stream, the modem
        /// response stream, or earlier — so the bit-level fix can target the right spot.
        /// </summary>
        [Test]
        [Explicit("Captures ADB byte sequences at lockstep vs real PIC rate and reports the first divergence index.")]
        [Timeout(900_000)]
        public void Diag_AdbHandshake_ByteValues()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            string FwPath = Path.Combine(RetroCore.Testing.RepoFolders.Package("RetroCore.Chips.Apple"), "tests", "Harness", "Firmware", "342s0440-b.bin");
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            byte[] firmware = File.ReadAllBytes(FwPath);

            double realPicHz = 31_334_400.0 / 4.0 / 4.0;
            double[] rates = { 0.0, realPicHz };
            string[] names = { "lockstep", "real-rate" };

            const int N = 96;
            const long RecordFromStep = 28_000_000L; // just before InitADB (entered ~28.45M)
            const long Budget = 70_000_000L;

            byte[][] m2hAll = { new byte[N], new byte[N] };
            byte[][] h2mAll = { new byte[N], new byte[N] };
            int[] m2hCnt = { 0, 0 };
            int[] h2mCnt = { 0, 0 };

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=== ADB byte sequences around InitADB: lockstep vs real rate ===");

            for (int r = 0; r < rates.Length; r++)
            {
                MacIIciMachineConfig config = new MacIIciMachineConfig
                {
                    AdbModem = AdbModemImplementation.PicFirmware,
                    AdbPicFirmware = firmware,
                    AdbModemSchedulerHz = rates[r],
                };
                MacIIciMachine machine = new MacIIciMachine(config);
                Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
                machine.Reset();

                byte[] m2h = m2hAll[r];
                byte[] h2m = h2mAll[r];
                int rr = r; // capture index for the lambdas
                bool recording = false;
                machine.AdbModem.OnDataToHost += b => { if (recording && m2hCnt[rr] < N) { m2h[m2hCnt[rr]++] = b; } };
                AppleADBModemPic picModem = (AppleADBModemPic)machine.AdbModem;
                long hostBytes = 0;

                long step = 0;
                while (step < Budget)
                {
                    recording = step >= RecordFromStep;
                    if (recording && m2hCnt[rr] >= N && h2mCnt[rr] >= N) { break; }
                    if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) { break; }
                    if (picModem.DbgHostBytes != hostBytes)
                    {
                        hostBytes = picModem.DbgHostBytes;
                        if (recording && h2mCnt[rr] < N) { h2m[h2mCnt[rr]++] = picModem.DbgLastHostCommand; }
                    }
                    step++;
                }

                sb.AppendLine();
                sb.AppendLine($"--- {names[r]} (from step {RecordFromStep:N0}) ---");
                sb.AppendLine($"  host->modem ({h2mCnt[rr]}): {BytesHex(h2m, h2mCnt[rr])}");
                sb.AppendLine($"  modem->host ({m2hCnt[rr]}): {BytesHex(m2h, m2hCnt[rr])}");
            }

            // First divergence index per direction.
            int h2mDiv = FirstDiff(h2mAll[0], h2mCnt[0], h2mAll[1], h2mCnt[1]);
            int m2hDiv = FirstDiff(m2hAll[0], m2hCnt[0], m2hAll[1], m2hCnt[1]);
            sb.AppendLine();
            sb.AppendLine($"  FIRST DIVERGENCE host->modem : {(h2mDiv < 0 ? "none (identical prefix)" : "index " + h2mDiv)}");
            sb.AppendLine($"  FIRST DIVERGENCE modem->host : {(m2hDiv < 0 ? "none (identical prefix)" : "index " + m2hDiv)}");
            sb.AppendLine();
            sb.AppendLine("  Interpretation: host->modem divergence => the ROM's commands corrupt at the");
            sb.AppendLine("  real rate (host/VIA-side timing); modem->host-only divergence => the modem's");
            sb.AppendLine("  responses differ (PIC/ADB-bus-side); neither => divergence is past this window.");
            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("ADB byte-sequence comparison captured (see output)");
        }

        /// <summary>
        /// Checks the byte FRAMING of the modem→host stream: counts CB1 rising edges, RB3-TRIS
        /// (CB2 direction) flips, and emitted bytes over the InitADB window at lockstep vs the real
        /// PIC rate. The bridge emits one byte per 8 CB1 rising edges while RB3 is an output, so
        /// edges-per-byte should be exactly 8.
        /// </summary>
        /// <remarks>
        /// If the real rate is NOT 8.0 (or shows TRIS flips mid-frame), the byte framing is
        /// corrupted by a direction change interleaving with the shift clock — explaining the lost
        /// 0x60 status byte.
        /// </remarks>
        [Test]
        [Explicit("Counts CB1 edges / TRIS flips / emitted bytes to check ADB modem→host byte framing at lockstep vs real rate.")]
        [Timeout(900_000)]
        public void Diag_AdbHandshake_Framing()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            string FwPath = Path.Combine(RetroCore.Testing.RepoFolders.Package("RetroCore.Chips.Apple"), "tests", "Harness", "Firmware", "342s0440-b.bin");
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            byte[] firmware = File.ReadAllBytes(FwPath);

            double realPicHz = 31_334_400.0 / 4.0 / 4.0;
            double[] rates = { 0.0, realPicHz };
            string[] names = { "lockstep", "real-rate" };
            const long RecordFromStep = 28_000_000L;
            const long Budget = 70_000_000L;

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=== ADB modem→host byte FRAMING: lockstep vs real rate ===");

            for (int r = 0; r < rates.Length; r++)
            {
                MacIIciMachineConfig config = new MacIIciMachineConfig
                {
                    AdbModem = AdbModemImplementation.PicFirmware,
                    AdbPicFirmware = firmware,
                    AdbModemSchedulerHz = rates[r],
                };
                MacIIciMachine machine = new MacIIciMachine(config);
                Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
                machine.Reset();
                AppleADBModemPic pic = (AppleADBModemPic)machine.AdbModem;

                bool recording = false;
                long cb1RisingEdges = 0;     // RB2 low→high transitions
                long trisFlips = 0;          // RB3 (CB2) direction changes
                long edgesWhileOutput = 0;   // CB1 rising edges while RB3 is an output (these frame bytes)
                long bytesEmitted = 0;
                bool prevCb1 = false, havePb = false;
                bool prevTrisOut = false, haveTris = false;

                pic.Pic.OnPortWrite += (port, value, trisMask) =>
                {
                    if (!recording || port != Pic16C5xPort.PortB) { return; }
                    bool cb1 = (value & 0x04) != 0;
                    bool trisOut = (trisMask & 0x08) == 0; // RB3 TRIS 0 = output
                    if (haveTris && trisOut != prevTrisOut) { trisFlips++; }
                    prevTrisOut = trisOut; haveTris = true;
                    if (havePb && !prevCb1 && cb1)
                    {
                        cb1RisingEdges++;
                        if (trisOut) { edgesWhileOutput++; }
                    }
                    prevCb1 = cb1; havePb = true;
                };
                machine.AdbModem.OnDataToHost += b => { if (recording) { bytesEmitted++; } };

                long step = 0;
                while (step < Budget)
                {
                    recording = step >= RecordFromStep;
                    if (recording && bytesEmitted >= 200) { break; }
                    if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) { break; }
                    step++;
                }

                double edgesPerByte = bytesEmitted > 0 ? (double)edgesWhileOutput / bytesEmitted : 0.0;
                sb.AppendLine();
                sb.AppendLine($"--- {names[r]} ---");
                sb.AppendLine($"  CB1 rising edges (total): {cb1RisingEdges:N0}");
                sb.AppendLine($"  CB1 edges while RB3=out : {edgesWhileOutput:N0}");
                sb.AppendLine($"  RB3-TRIS direction flips: {trisFlips:N0}");
                sb.AppendLine($"  bytes emitted           : {bytesEmitted:N0}");
                sb.AppendLine($"  edges-per-byte (RB3=out): {edgesPerByte:F3}  ({(System.Math.Abs(edgesPerByte - 8.0) < 0.001 ? "clean 8/byte" : "FRAMING OFF")})");
            }

            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("ADB framing comparison captured (see output)");
        }

        /// <summary>
        /// Formats the first <paramref name="count"/> bytes of <paramref name="b"/> as spaced hex.
        /// </summary>
        /// <param name="b">
        /// The bytes.
        /// </param>
        /// <param name="count">
        /// How many of them to show.
        /// </param>
        /// <returns>
        /// Two hexadecimal digits and a space for each byte.
        /// </returns>
        private static string BytesHex(byte[] b, int count)
        {
            StringBuilder h = new StringBuilder();
            for (int i = 0; i < count; i++) { h.Append(b[i].ToString("X2")); h.Append(' '); }
            return h.ToString();
        }

        /// <summary>
        /// Returns the first index where two byte prefixes differ (or -1 if the shorter is a prefix of the longer).
        /// </summary>
        /// <param name="a">
        /// The first bytes.
        /// </param>
        /// <param name="aCount">
        /// How many of <paramref name="a"/> count.
        /// </param>
        /// <param name="b">
        /// The second bytes.
        /// </param>
        /// <param name="bCount">
        /// How many of <paramref name="b"/> count.
        /// </param>
        /// <returns>
        /// The index of the first difference, or -1.
        /// </returns>
        private static int FirstDiff(byte[] a, int aCount, byte[] b, int bCount)
        {
            int n = Math.Min(aCount, bCount);
            for (int i = 0; i < n; i++) { if (a[i] != b[i]) { return i; } }
            return -1;
        }

        /// <summary>
        /// Tests the "boot stalls waiting for a mouse click" hypothesis: the boot reaches a tight
        /// loop at ROM+0x2A38 (<c>TST.B (MBState=0x0172).W; BNE</c>) — show-cursor-then-wait-for-
        /// button. We boot to that stall, dump the screen, INJECT a mouse-button press through the
        /// ADB mouse, and check whether the loop releases (PC leaves 0x2A38, the screen advances).
        /// </summary>
        [Test]
        [Explicit("Boots to the ROM+0x2A38 MBState wait loop, injects a mouse click, checks whether boot advances.")]
        [Timeout(900_000)]
        public void Diag_MouseClick_ReleasesStall()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            string FwPath = Path.Combine(RetroCore.Testing.RepoFolders.Package("RetroCore.Chips.Apple"), "tests", "Harness", "Firmware", "342s0440-b.bin");
            string imgPath = Path.Combine(RomRoot, "Media", "Disks", "System 7.0 Install 1.img");
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            if (!File.Exists(imgPath)) { Assert.Ignore($"floppy image not present: {imgPath}"); }
            byte[] firmware = File.ReadAllBytes(FwPath);
            byte[] img = File.ReadAllBytes(imgPath);

            MacIIciMachineConfig config = new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = firmware,
            };
            MacIIciMachine machine = new MacIIciMachine(config);
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();

            SWIM1Controller sw = machine.Iwm;
            sw.ControllerId = "floppy0";
            sw.IsMountedCallback = (cid, unit) => true;
            sw.BlockReadCallback = (cid, unit, pos, count) =>
            {
                byte[] b = new byte[count];
                long avail = img.Length - pos;
                int n = (int)Math.Min(count, Math.Max(0L, avail));
                if (n > 0) { Array.Copy(img, pos, b, 0, n); }
                return b;
            };

            const uint StallPc = 0x40802A38u;
            StringBuilder sb = new StringBuilder();

            // Phase 1: run until the boot reaches the MBState wait loop (PC parks at 0x2A38),
            // detected as 5000 consecutive Run(1) calls observing PC in {0x2A38, 0x2A3C}.
            long step = 0;
            int parkRun = 0;
            bool reachedStall = false;
            while (step < 1_900_000_000L)
            {
                uint pc = machine.Cpu68030.State.PC;
                if (pc == StallPc || pc == StallPc + 4u)
                {
                    parkRun++;
                    if (parkRun >= 5000) { reachedStall = true; break; }
                }
                else { parkRun = 0; }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) { break; }
                step++;
            }

            // MBState (low-mem 0x0172) read MMU-translated — low logical RAM is not identity-mapped.
            uint lm0170 = ReadLongCpuVisible(machine, 0x0170u);
            byte mbStateBefore = (byte)((lm0170 >> 8) & 0xFF); // byte at 0x0172 within the long at 0x0170
            sb.AppendLine($"=== mouse-click stall release test ===");
            sb.AppendLine($"  reached MBState wait loop = {reachedStall} at step {step:N0} (PC=0x{machine.Cpu68030.State.PC:X8})");
            sb.AppendLine($"  MBState (0x0172) before   = 0x{mbStateBefore:X2}  (0x80 = button up, 0x00 = down)");
            sb.AppendLine($"  display before click      = {NonBlackPct(machine):F2}% non-black");
            SaveFramebufferBmp(machine, Path.Combine(TestContext.CurrentContext.WorkDirectory, "_maciici_stall_before.bmp"));

            // Phase 2: INJECT a mouse-button press through the ADB mouse and keep clocking so the ADB
            // ISR can deliver it and update MBState. Hold the button down across many frames.
            for (int i = 0; i < 40_000_000 && step < 2_300_000_000L; i++)
            {
                machine.MovePointer(0, 0, true, false); // button1 = DOWN
                if (machine.Run(1) == 0) { break; }
                step++;
            }
            uint lm0170b = ReadLongCpuVisible(machine, 0x0170u);
            byte mbStateDown = (byte)((lm0170b >> 8) & 0xFF);
            uint pcAfterDown = machine.Cpu68030.State.PC;

            // Phase 3: release the button and run more so the click is fully processed.
            for (int i = 0; i < 60_000_000 && step < 2_300_000_000L; i++)
            {
                machine.MovePointer(0, 0, false, false); // button1 = UP
                if (machine.Run(1) == 0) { break; }
                step++;
            }

            sb.AppendLine($"  MBState (0x0172) during press = 0x{mbStateDown:X2}");
            sb.AppendLine($"  PC right after press          = 0x{pcAfterDown:X8}");
            sb.AppendLine($"  PC after release+run          = 0x{machine.Cpu68030.State.PC:X8}");
            sb.AppendLine($"  display after click           = {NonBlackPct(machine):F2}% non-black");
            bool leftStall = machine.Cpu68030.State.PC != StallPc && machine.Cpu68030.State.PC != StallPc + 4u;
            sb.AppendLine($"  => boot LEFT the MBState loop = {leftStall}");
            SaveFramebufferBmp(machine, Path.Combine(TestContext.CurrentContext.WorkDirectory, "_maciici_stall_after.bmp"));
            sb.AppendLine($"  BMPs: _maciici_stall_before.bmp / _maciici_stall_after.bmp");
            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("mouse-click stall-release captured");
        }

        /// <summary>
        /// Captures the Toolbox A-line trap sequence (and PC trail) leading into the Shutdown
        /// Manager dialog at ROM+0x2A38, to identify WHAT invokes shutdown during startup —
        /// a software <c>_Shutdown</c>/<c>_Power</c> call vs an event-driven path. The headless
        /// boot injects no keyboard input, so a spurious Power keypress is ruled out; this finds
        /// the actual trigger.
        /// </summary>
        [Test]
        [Explicit("Logs the A-line trap + PC trail into ROM+0x2A38 to identify the shutdown trigger.")]
        [Timeout(900_000)]
        public void Diag_ShutdownTrigger_TrapTrail()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            string FwPath = Path.Combine(RetroCore.Testing.RepoFolders.Package("RetroCore.Chips.Apple"), "tests", "Harness", "Firmware", "342s0440-b.bin");
            string imgPath = Path.Combine(RomRoot, "Media", "Disks", "System 7.0 Install 1.img");
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            if (!File.Exists(imgPath)) { Assert.Ignore($"floppy image not present: {imgPath}"); }
            byte[] firmware = File.ReadAllBytes(FwPath);
            byte[] img = File.ReadAllBytes(imgPath);

            MacIIciMachineConfig config = new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = firmware,
            };
            MacIIciMachine machine = new MacIIciMachine(config);
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();
            SWIM1Controller sw = machine.Iwm;
            sw.ControllerId = "floppy0";
            sw.IsMountedCallback = (cid, unit) => true;
            sw.BlockReadCallback = (cid, unit, pos, count) =>
            {
                byte[] b = new byte[count];
                long avail = img.Length - pos;
                int n = (int)Math.Min(count, Math.Max(0L, avail));
                if (n > 0) { Array.Copy(img, pos, b, 0, n); }
                return b;
            };

            // Ring of the last A-line (vector 10) Toolbox traps: (issuingPC, trapWord). The trap
            // word 0xAxxx identifies the Toolbox routine; the Shutdown Manager is one of these.
            const int TrapRingLen = 64;
            uint[] trapPc = new uint[TrapRingLen];
            ushort[] trapWord = new ushort[TrapRingLen];
            int trapPos = 0;
            long trapCount = 0;
            machine.Cpu68030.OnException += (vector, pc, addr, isRead) =>
            {
                if (vector != 10) { return; } // A-line only
                uint ppc = machine.Cpu68030.State.PPC;
                // The A-line instruction is at PPC (the faulting instruction); read the trap word.
                uint w = ReadLongCpuVisible(machine, ppc & ~1u);
                ushort tw = (ppc & 1u) == 0 ? (ushort)(w >> 16) : (ushort)(w & 0xFFFF);
                trapPc[trapPos] = ppc;
                trapWord[trapPos] = tw;
                trapPos = (trapPos + 1) % TrapRingLen;
                trapCount++;
            };

            const uint StallPc = 0x40802A38u;
            uint[] pcRing = new uint[64];
            int pcRingPos = 0;
            long step = 0;
            bool reached = false;
            // Snapshot taken the FIRST time the CPU enters the ROM shutdown-alert routine
            // (ROM+0x02900..0x02960, which precedes the modal wait loop): registers + the SSP
            // return-address chain name the loaded-System caller and the condition it tested.
            bool entryCaptured = false;
            long entryStep = 0;
            uint entryPc = 0;
            uint[] entryD = new uint[8];
            uint[] entryA = new uint[7];
            uint entrySsp = 0;
            uint[] entryStack = new uint[20];
            while (step < 1_900_000_000L)
            {
                uint pc = machine.Cpu68030.State.PC;
                pcRing[pcRingPos] = pc;
                pcRingPos = (pcRingPos + 1) % 64;
                if (!entryCaptured && pc >= 0x40802900u && pc <= 0x40802960u)
                {
                    entryCaptured = true;
                    entryStep = step;
                    entryPc = pc;
                    RetroCore.CPU.MC68K.CpuState st = machine.Cpu68030.State;
                    entryD[0] = st.D0; entryD[1] = st.D1; entryD[2] = st.D2; entryD[3] = st.D3;
                    entryD[4] = st.D4; entryD[5] = st.D5; entryD[6] = st.D6; entryD[7] = st.D7;
                    entryA[0] = st.A0; entryA[1] = st.A1; entryA[2] = st.A2; entryA[3] = st.A3;
                    entryA[4] = st.A4; entryA[5] = st.A5; entryA[6] = st.A6;
                    entrySsp = st.SSP;
                    for (int i = 0; i < 20; i++)
                    {
                        entryStack[i] = ReadLongCpuVisible(machine, (st.SSP & ~3u) + (uint)(i * 4));
                    }
                }
                if (pc == StallPc || pc == StallPc + 4u) { reached = true; break; }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) { break; }
                step++;
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=== shutdown-trigger trap trail ===");
            sb.AppendLine($"  reached dialog loop = {reached} at step {step:N0} (PC=0x{machine.Cpu68030.State.PC:X8})");
            sb.AppendLine($"  total A-line traps  = {trapCount:N0}");
            sb.AppendLine($"  shutdown-routine entry captured = {entryCaptured} at step {entryStep:N0} (PC=0x{entryPc:X8})");
            if (entryCaptured)
            {
                sb.AppendLine($"    D0-D7 = {entryD[0]:X8} {entryD[1]:X8} {entryD[2]:X8} {entryD[3]:X8} {entryD[4]:X8} {entryD[5]:X8} {entryD[6]:X8} {entryD[7]:X8}");
                sb.AppendLine($"    A0-A6 = {entryA[0]:X8} {entryA[1]:X8} {entryA[2]:X8} {entryA[3]:X8} {entryA[4]:X8} {entryA[5]:X8} {entryA[6]:X8}");
                sb.AppendLine($"    SSP   = 0x{entrySsp:X8}; return-address chain (SSP[0..19]):");
                for (int i = 0; i < 20; i++)
                {
                    uint v = entryStack[i];
                    string tag = (v >= 0x40800000u && v < 0x40880000u) ? $" (ROM+0x{(v & 0x7FFFFu):X5})" : (v < 0x00800000u ? " (RAM)" : "");
                    sb.AppendLine($"      [SSP+0x{i * 4:X2}] = 0x{v:X8}{tag}");
                }
            }
            sb.AppendLine("  last 40 A-line Toolbox traps (issuingPC -> trapWord), oldest first:");
            for (int i = 0; i < 40; i++)
            {
                int idx = (trapPos - 40 + i + TrapRingLen * 2) % TrapRingLen;
                if (trapWord[idx] == 0) { continue; }
                uint off = (trapPc[idx] >= 0x40000000u && trapPc[idx] < 0x40880000u) ? (trapPc[idx] & 0x7FFFFu) : 0xFFFFFFFFu;
                string offStr = off != 0xFFFFFFFFu ? $"ROM+0x{off:X5}" : "RAM";
                sb.AppendLine($"     0x{trapPc[idx]:X8} ({offStr}) -> trap 0x{trapWord[idx]:X4}");
            }
            sb.AppendLine("  last 48 PCs into the dialog (oldest first):");
            for (int i = 0; i < 48; i++)
            {
                int idx = (pcRingPos - 48 + i + 128) % 64;
                sb.Append($" 0x{pcRing[idx]:X8}");
                if ((i % 6) == 5) { sb.AppendLine(); }
            }
            sb.AppendLine();
            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("shutdown-trigger trap trail captured");
        }

        private static bool RomAvailable()
        {
            try
            {
                string romsDir = Path.Combine(RomRoot, "ROMs");
                return Directory.Exists(romsDir) && Directory.GetFiles(romsDir).Length > 0;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Result of a milestone-sequence run.
        /// </summary>
        private sealed class MilestoneRun
        {
            /// <summary>
            /// First-reach step for each expected milestone (-1 = never reached).
            /// </summary>
            public long[] ReachedStep = Array.Empty<long>();

            /// <summary>
            /// Index of the first unreached expected milestone (-1 = all reached).
            /// </summary>
            public int FirstDeviationIndex;

            /// <summary>
            /// Human-readable first-deviation summary line.
            /// </summary>
            public string FirstDeviationSummary = string.Empty;

            /// <summary>
            /// Full multi-line report.
            /// </summary>
            public string Report = string.Empty;
        }
    }
}
