//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Buses.NDBus;
using RetroCore.CPU.Microcode.ND500UC;

using RetroCore.CPU.ND500; namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Plugs the microword <see cref="CpuND500UC"/> (the real CONT-STORE-10611
    /// engine) in behind the emulated 3022 bus interface
    /// (<see cref="NDBusND500IF"/>), so the ND-100 side's register traffic
    /// (LMAR5/LCON5 ACT50 activates, RSTA5 polls, MCLR5, RETG5) drives the REAL
    /// microcode instead of the C# <c>Nd500MicrocodeServicer</c>.
    /// </summary>
    /// <remarks>
    /// <para><b>What this is (milestone 4 of the UC package plan).</b> The UC
    /// package's own <c>Nd3022Model</c> is a test seam; THIS class is the
    /// production counterpart: it implements the package's
    /// <see cref="ITagOutSink"/> dataway against the real 3022's MAR / STATUS /
    /// CONTROL registers and its ND-100 memory path (the shared-MPM window plus
    /// the DMA fallback), with the carved TAG-OUT semantics of
    /// <c>ND500-5015-MICROCODE-INTEGRATION.md</c> section 3:</para>
    /// <list type="bullet">
    /// <item>TAG 0/200B, 1/201B: read/write the 24-bit MAR halves (bit 7 = MOST);</item>
    /// <item>TAG 2/3: read/write STATUS (a TAG 3 that RAISES the finished bit
    ///   latches the level-12 request on the interface - the completion edge);</item>
    /// <item>TAG 4: read CONTROL;</item>
    /// <item>TAG 5: reset-activate - drops the CONTROL activate bit ONLY. It does
    ///   NOT touch the interface lock (2026-08-11 carve; NOTE this deliberately
    ///   DIFFERS from <c>NDBusND500IF.ProcessTagOut</c>'s legacy TAG 5, which the
    ///   carve refuted - that path stays as-is for the SimulatedND500);</item>
    /// <item>TAG 6/7: DMA read/write ONE 16-bit ND-100 word at MAR, with MAR
    ///   auto-increment (pinned by the back-to-back header reads 007624-007631).</item>
    /// </list>
    /// <para><b>Clock</b></para>
    /// <para>The activate (LCON5) only sets the activate trap. The engine then runs in the time that each clock of the card stands for,
    /// on the thread of the ND-100, until the microprogram is back in the IDLE loop (011014-011021 octal). MCLR5 and
    /// the RETG5 micro-start rerun the init path from control-store address 0.
    /// There is no run thread and no doorbell - <c>INd500ProcessCpu</c> (the
    /// octobus/ND-5000 lifecycle seam the <c>CpuND5000Adapter</c> implements) is
    /// deliberately NOT implemented here, because nothing in the ND500 3022
    /// world calls it.</para>
    /// <para><b>Activate gating.</b> The activate is ignored while STATUS bit 9
    /// (5CLOST, micro clock stopped) is set - SINTRAN's WRTAG helper wraps EVERY
    /// TAG strobe of the control-store load in LCON5:=44B activates with the
    /// clock stopped (live trace 2026-07-16), and running the engine there would
    /// be wrong twice over (clock stopped + MAR holding CS-load garbage). A
    /// MAR = 0 activate is also skipped (bare activate, same rule as the
    /// servicer's ProcessMailboxMessage).</para>
    /// <para><b>What stays stubbed</b></para>
    /// <para>The 5015
    /// CS-load path (TAG-IN -> ND500ControlII) is not connected to the engine's
    /// control store - the engine executes its own preloaded image.</para>
    /// <para><b>Memory.</b> The engine's <see cref="IMicroMemory"/> seam is
    /// backed by the interface's shared MPM RAM: ND-500 byte address 0 = the MPM
    /// window start, exactly the <c>IServicerHost.Nd500AddressBase</c> convention
    /// the servicer world uses (RESIRD/RESIWR 13B/14B mapping).</para>
    /// </remarks>
    public sealed class CpuND500UCAdapter : ITagOutSink
    {
        /// <summary>First word of the IDLE loop, 011014 octal.</summary>
        /// <remarks>
        /// <para>The window is not arbitrary - it is the microcode's activate poll:</para>
        ///  - <c>011014</c> turns the trap system on (<c>D,TRAPONOFF</c>) and is the loop head.
        ///  - <c>011015</c> tests S2 and carries <c>F,JMP ADDR=011014</c> - the BACK-EDGE that
        ///    makes this a loop at all.
        ///  - <c>011016</c>/<c>011017</c>/<c>011020</c> are the escapes. Their branches read the
        ///    PRIOR word's flags (the delayed-condition rule), which is why S2 bit 5 - the
        ///    activate bit tested at <c>011016</c> - leaves via <c>011017</c>'s
        ///    <c>F,JMP ADDR=007570</c>, the activate handler.
        /// <para>Verify with <see cref="IdleWindowMatchesImage"/> rather than trusting the
        /// constants: they describe CONT-STORE-10611, and a different control-store image puts
        /// something else here, which would silently make every activate look like a hang or make
        /// an unrelated PC range read as idle.</para>
        /// </remarks>
        public const int IdleLow = 0x120C;

        /// <summary>Last word of the IDLE loop, 011021 octal.</summary>
        public const int IdleHigh = 0x1211;

        /// <summary>
        /// Whether the loaded control store actually carries the IDLE loop that
        /// <see cref="IdleLow"/> and <see cref="IdleHigh"/> name.
        /// </summary>
        /// <remarks>
        /// <para>Checks the one structural fact that makes the window a loop: the word at
        /// <see cref="IdleLow"/>+1 must branch back to <see cref="IdleLow"/>. In
        /// CONT-STORE-10611 that is <c>011015</c>'s <c>F,JMP ADDR=011014</c>.</para>
        /// <para>This does not prove the image is CONT-STORE-10611 - it proves the window is a
        /// loop whose head is where the constants say. That is the property every use of the
        /// window depends on, and it is what a wrong image breaks. False also when no image is
        /// loaded, since an empty store cannot be idle either.</para>
        /// <para>Deliberately a property and not a throw at attach time: the ND-5800 pack carries
        /// a different (B30) control-store image, and refusing to attach would turn a reportable
        /// mismatch into a dead boot lane. A caller that needs the guarantee asserts on this.</para>
        /// </remarks>
        public bool IdleWindowMatchesImage =>
            ControlStoreLoaded && _cpu.Cache.Words[IdleLow + 1].CsaAddress == IdleLow;

        /// <summary>
        /// S2 bit 5 = the activate trap bit (NEC-01 §3.17.3) - what the 3022's
        /// activate line sets on the CPU, making the IDLE dispatch take the
        /// activate handler at 007570.
        /// </summary>
        private const uint S2ActivateBit = 1u << 5;

        /// <summary>
        /// S2 bit 6 = the terminate trap bit: the line TERM of the 3022 (sheet 6, flip-flop 15H).
        /// </summary>
        private const uint S2TerminateBit = 1u << 6;

        /// <summary>
        /// Tick budget for the init path (61 ticks on the real image - the
        /// budget is generous so a future image change surfaces as a failed
        /// idle-check, not a hang).
        /// </summary>
        private const long InitTickBudget = 10_000;

        /// <summary>
        /// How many words the IDLE loop may take to see the activate trap: the loop has six (011014 to 011021).
        /// </summary>
        private const int LeaveIdleWords = 20;

        private readonly CpuND500UC _cpu;
        private readonly NDBusND500IF _iface;

        private long _timeGiven;        // up to here the CPU may run, in its own nanoseconds
        private uint _messageByte;      // the message of the last activate, in the shared memory
        private int _wordsInIdle;       // since the activate

        /// <summary>The microword engine this adapter drives.</summary>
        public CpuND500UC Cpu => _cpu;

        /// <summary>The 3022 this adapter is attached to.</summary>
        public NDBusND500IF Interface => _iface;

        /// <summary>True while the microprogram counter sits in the IDLE loop.</summary>
        public bool EngineIdle => _cpu.State.Mpc >= IdleLow && _cpu.State.Mpc <= IdleHigh;

        /// <summary>
        /// True when the engine's control store holds microcode.
        /// </summary>
        /// <remarks>
        /// <para>Guards MicroStart/OnActivate - the real machine's micro clock cannot meaningfully
        /// run on an empty 5401 store (5CLOST stays set until the ND-100's CS load + RETG5
        /// micro-start; integration doc §5).</para>
        /// <para><b>It now asks the store whether it was LOADED, not what it CONTAINS</b> (plan item
        /// 10.3). This used to probe word 0 - <c>(Hi[0] | Mid[0] | Arg[0]) != 0</c> - on the ground
        /// that every real image carries the assembler identifier there (24563B on
        /// CONT-STORE-10611) and the init path starts at word 0. That reasoning holds for the images
        /// we have, but it is a guess about an image rather than a fact about a load: a
        /// legitimately loaded image whose word 0 happened to be zero would have read as empty, and
        /// the engine would have refused to start with no explanation.
        /// <see cref="ControlStore.HasContent"/> records the load itself, by either route - the file
        /// load, and SINTRAN's word-by-word TAG path - so it cannot be fooled by contents.</para>
        /// </remarks>
        public bool ControlStoreLoaded => _cpu.Cs.HasContent;

        /// <summary>
        /// True from an activate until the microprogram is back in the IDLE loop. Only then does the CPU need time: the IDLE loop does
        /// nothing but look for a trap.
        /// </summary>
        public bool Running { get; internal set; }

        /// <summary>
        /// Outcome of the last engine run (init or activate): true when the
        /// microprogram is back in IDLE. False while it runs.
        /// </summary>
        public bool LastRunReachedIdle { get; private set; }

        /// <summary>
        /// True when the last activate never woke the engine out of the IDLE spin at all.
        /// </summary>
        /// <remarks>
        /// <para>Plan item 10.1. Being parked at IDLE having never woken is NOT the same as having run
        /// and come back, and <see cref="LastRunReachedIdle"/> alone cannot tell them apart - it used
        /// to report true for both, so a harness could read a non-event as a serviced message on the
        /// lane that is supposed to be ground truth.</para>
        /// <para>With S2 bit 5 up the dispatch should always leave IDLE within a few words
        /// (011015-011017 -> the activate handler 007570), so this staying false is the normal case.
        /// It going true means the activate trap bit did not take, which is worth knowing loudly
        /// rather than silently passing as success.</para>
        /// </remarks>
        public bool LastActivateNeverWoke { get; private set; }

        /// <summary>STOPR (message word 11B) of the last STOP the engine answered
        /// (1 = monitor call, 2 = trap); answers with STOPR 0 do not change it.
        /// Diagnostic/harness use.</summary>
        public ushort LastStopStopr { get; private set; }

        /// <summary>MCNO (message word 13B) of that last stop - the monitor-call
        /// number when <see cref="LastStopStopr"/> is 1 (e.g. 1 = MON 1B INBT).
        /// Diagnostic/harness use.</summary>
        public ushort LastStopMcno { get; private set; }

        /// <summary>OPT-IN log of every stop the engine answered, one line each
        /// (null = off, zero cost). Diagnostic/harness use.</summary>
        public List<string>? StopLog;

        /// <summary>
        /// Opt-in sink (null = off) for the 46B trap record as the ND-100 reads it - see the
        /// TRAPREC block in the stop handler. Separate from <see cref="StopLog"/> because the
        /// stop log is a SEQUENCE (one line per stop, cheap) while this is per-trap DETAIL, and
        /// a run that refaults on one instruction posts thousands. Give it a list only when a
        /// question needs the record's fields; the servicer's page-fault census cannot answer
        /// on this lane, because the microcode writes the record and the servicer posts none.
        /// </summary>
        public System.Collections.Generic.List<string> TrapRecordLog;

        /// <summary>
        /// Opt-in sink (null = off) for the page-table walk taken at each process RESTART; armed by
        /// <see cref="ArmPageTableDump"/>.
        /// </summary>
        /// <remarks>
        /// <para><b>What question this answers (plan item X5)</b></para>
        /// At the restart the swapper has finished serving a fault and is handing the process back.
        /// So this is the moment that separates two things a refaulting run cannot otherwise tell
        /// apart: the tables carry a live entry and this lane's translation misses it, or the
        /// tables carry nothing and the page was never installed where the walk looks. Both sides
        /// are reported on one line - the table walk and, for the same address, what the lane's own
        /// translation buffer answers.
        /// <para><b>It is sampled BEFORE the resume</b></para>
        /// The emit sits ahead of the S2 activate bit going up, so the state reported is what the
        /// swapper left behind, not what the resumed process then did to it.
        /// </remarks>
        public List<string> PageTableLog;

        // Targets for the restart-time walk: which segment, and which address in it. Empty or null
        // means the instrument is off. Explicit rather than guessed from the last fault, because a
        // probe aimed by inference at the wrong window reports true and irrelevant things forever.
        private (int Psn, uint La)[] _pageTableTargets;

        // The physical segment number of the last trap record, waiting for a swapper stop at
        // which its descriptor can actually be translated. -1 = nothing pending.
        private int _pendingDescPsn = -1;

        /// <summary>
        /// Last install-record row printed, so the reused RIOM intake buffer at 0x080240BC
        /// prints once per DISTINCT install instead of once per swapper stop.
        /// </summary>
        private string _lastSwmsgRow;

        /// <summary>
        /// Control-store word holding the PST base in its long-argument field.
        /// </summary>
        /// <remarks>
        /// Sub <c>007771B</c> is <c>DP := LARG + AL#20</c> with <c>AL#20</c> the segment number
        /// doubled, so its LARG is the base of the halfword physical segment table. The base is
        /// PATCHED IN BY SINTRAN at control-store load time and is not the value carried in the
        /// file, which is why it is read from the live store rather than written here as a literal -
        /// the same lesson as the context-block base, which reads 0 in the file and 0x25000 on the
        /// running machine.
        /// </remarks>
        private const int PstBaseCsWord = 0xFF9;       // 007771B

        /// <summary>
        /// Arms the restart-time page-table walk from a knob value.
        /// </summary>
        /// <param name="spec">
        /// Comma-separated <c>psn:address</c> pairs, the address in hex with or without an
        /// <c>0x</c> prefix, for example <c>13:0802D58C</c>. Null, empty or wholly unparsable
        /// leaves the instrument off.
        /// </param>
        /// <remarks>
        /// A malformed pair is skipped and the rest are kept, but the instrument reports what it
        /// actually armed on its first line, so a typo shows up as a missing target rather than as
        /// silence that reads like a measurement.
        /// </remarks>
        public void ArmPageTableDump(string spec)
        {
            if (string.IsNullOrWhiteSpace(spec))
            {
                return;
            }

            string[] parts = spec.Split(',', StringSplitOptions.RemoveEmptyEntries);
            List<(int, uint)> targets = new List<(int, uint)>();
            for (int i = 0; i < parts.Length; i++)
            {
                string[] kv = parts[i].Split(':');
                if (kv.Length != 2)
                {
                    continue;
                }
                string psnText = kv[0].Trim();
                string laText = kv[1].Trim();
                if (laText.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                {
                    laText = laText.Substring(2);
                }
                if (int.TryParse(psnText, out int psn)
                    && uint.TryParse(laText, System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture, out uint la))
                {
                    targets.Add((psn, la));
                }
            }

            if (targets.Count == 0)
            {
                return;
            }

            _pageTableTargets = targets.ToArray();
            PageTableLog = new List<string>();
            PageTableLog.Add($"PTWALK armed with {targets.Count} target(s) from '{spec}'");
        }

        /// <summary>
        /// Reads one physical value for the page-table walk, or null when the address cannot be
        /// read.
        /// </summary>
        /// <param name="byteAddress">
        /// Physical byte address.
        /// </param>
        /// <param name="byteWidth">
        /// Width in bytes.
        /// </param>
        /// <returns>
        /// The value, or null if memory is absent or the address is out of range.
        /// </returns>
        /// <remarks>
        /// The microword memory RAISES on an out-of-range read, and a probe that faults the run it
        /// is measuring is worse than no probe - so the throw is turned into a null the walk prints
        /// as unreadable, which is distinct from a zero it would otherwise read as "no mapping".
        /// </remarks>
        private uint? ReadPhysicalForWalk(uint byteAddress, int byteWidth)
        {
            if (_cpu.Memory == null)
            {
                return null;
            }
            try
            {
                return _cpu.Memory.Read(byteAddress, byteWidth);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Appends one labelled word of the faulting process's own data, read without disturbing it.
        /// </summary>
        /// <param name="sb">
        /// Line being built.
        /// </param>
        /// <param name="label">
        /// Name for the slot, such as <c>b+0x18</c>.
        /// </param>
        /// <param name="logicalAddress">
        /// The process's logical address to read.
        /// </param>
        /// <param name="value">
        /// Receives the word read, or 0 when it could not be read - callers must treat 0 as "no
        /// value", never as data, which is why the printed form says dashes instead.
        /// </param>
        private void AppendFrameWord(
            System.Text.StringBuilder sb,
            string label,
            uint logicalAddress,
            out uint value)
        {
            value = 0;
            sb.Append(' ').Append(label).Append("@0x").Append(logicalAddress.ToString("X8")).Append('=');

            if (_cpu.Memory == null)
            {
                sb.Append("--------");
                return;
            }

            MmsResult mr = _cpu.Regs.Dmm.TranslateForInspection(logicalAddress, false, out uint phys);
            if (mr != MmsResult.Hit && mr != MmsResult.Bypass)
            {
                // Say WHY it is absent. "Not resident" and "no such mapping" are different facts and
                // the difference matters when the question is whether a pointer was ever valid.
                sb.Append("----").Append(mr.ToString());
                return;
            }

            try
            {
                value = _cpu.Memory.Read(phys, 4);
                // THE PHYSICAL ADDRESS IS PRINTED, NOT JUST THE VALUE. Two logical segments resolving
                // to the SAME physical frame is the difference between "the fill corrupted this data"
                // and "this data legitimately contains the fill pattern", and no amount of staring at
                // the values can tell those apart - only the frame can.
                sb.Append("0x").Append(value.ToString("X8"))
                  .Append("(p=0x").Append(phys.ToString("X8")).Append(')');
            }
            catch (Exception)
            {
                value = 0;
                sb.Append("--------");
            }
        }

        /// <summary>
        /// Writes one page-table walk per armed target into <see cref="PageTableLog"/>.
        /// </summary>
        /// <param name="why">
        /// Short label for what prompted the walk, such as the restart's micro-function.
        /// </param>
        private void DumpPageTableTargets(string why)
        {
            if (PageTableLog == null || _pageTableTargets == null || _cpu.Memory == null)
            {
                return;
            }

            uint pstBase;
            try
            {
                Microword w = new Microword(
                    _cpu.Cs.Hi[PstBaseCsWord], _cpu.Cs.Mid[PstBaseCsWord], _cpu.Cs.Arg[PstBaseCsWord]);
                pstBase = w.Larg;
            }
            catch (Exception)
            {
                PageTableLog.Add($"PTWALK [{why}] could not read control-store word 007771B");
                return;
            }

            if (pstBase == 0)
            {
                // Say it rather than walking from zero, which would report a tidy no-mapping for
                // every segment and look like an answer about the swapper.
                PageTableLog.Add(
                    $"PTWALK [{why}] PST base in CS 007771B is ZERO - SINTRAN has not patched it yet, "
                    + "so no walk is possible and this is NOT evidence about any segment");
                return;
            }

            for (int i = 0; i < _pageTableTargets.Length; i++)
            {
                (int psn, uint la) = _pageTableTargets[i];
                string walk = Nd500ClassicPageTableProbe.Describe(ReadPhysicalForWalk, pstBase, psn, la);

                // The lane's OWN answer for the same address, so the table and the buffer are on one
                // line. MmsChannel never reads the tables, so this is genuinely a second source and
                // not a restatement of the walk above.
                string tsb;
                MmsResult mr = _cpu.Regs.Dmm.TranslateForInspection(la, false, out uint tsbPhys);
                if (mr == MmsResult.Hit || mr == MmsResult.Bypass)
                {
                    tsb = $"{mr}=0x{tsbPhys:X8}";
                }
                else
                {
                    tsb = mr.ToString();
                }

                PageTableLog.Add($"[{why}] {walk} | TSB {tsb}");
            }
        }

        /// <summary>
        /// OPT-IN chronological TAG-OUT strobe trace (null = zero cost). Uses the
        /// UC package's own trace entry type so tests can assert the carved
        /// protocol ORDER (busy before reset-activate, the two separate exit
        /// STATUS writes, ...) exactly like the package's Nd3022Model tests do.
        /// </summary>
        public List<Nd3022TraceEntry>? StrobeTrace;

        /// <summary>
        /// Wires the engine to the interface: TAG-OUT dataway (this object) and
        /// the MPM-backed macro memory. Created via
        /// <see cref="NDBusND500IF.AttachMicrowordCpu"/> - not directly.
        /// </summary>
        internal CpuND500UCAdapter(CpuND500UC cpu, NDBusND500IF iface)
        {
            _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));
            _iface = iface ?? throw new ArgumentNullException(nameof(iface));
            _cpu.IoSink = this;
            _cpu.Memory = new MpmMicroMemory(iface);
        }

        /// <summary>
        /// MICRO-START: reset the engine to control-store address 0 and run the
        /// real init path until the IDLE loop (61 ticks on CONT-STORE-10611).
        /// Called at attach, at the MCLR5 master-clear strobe ("restart
        /// microcode CS 0"), at CONTROL bit 4 (programmed clear) and at the
        /// RETG5 micro-start (stop bit clear). Whether RETG5 restart resumes or
        /// restarts at 0 is NOT doc-settled - CS 0 is the only defined entry
        /// point and matches the MCLR5 documentation, so it is used for both
        /// (INFERRED; flag if a trace contradicts it).
        /// </summary>
        public void MicroStart()
        {
            Running = false;
            if (!ControlStoreLoaded)
            {
                // No microcode to run - stay parked (the interface keeps 5CLOST
                // up; see NDBusND500IF.MicrowordMicroStart). Running the init
                // budget over 10k all-zero words would be noise, not fidelity.
                LastRunReachedIdle = false;
                return;
            }
            _cpu.Reset();
            LastRunReachedIdle = _cpu.RunUntil(IdleLow, IdleHigh, InitTickBudget);
        }

        /// <summary>
        /// The 3022 activate line (LCON5 bit 2 with a message staged in MAR): sets the activate trap in status register 2. The
        /// microprogram runs in the time the card gives it afterwards (<see cref="GiveTime"/>).
        /// </summary>
        internal void OnActivate()
        {
            // Per-activate, so a previous activate's verdict cannot be read as this one's -
            // the sticky-diagnostic shape that plan item 0.5 removed from the engine.
            LastActivateNeverWoke = false;

            // CS-load window: SINTRAN's WRTAG helper wraps every TAG strobe in a
            // LCON5 activate while the micro clock is STOPPED (5CLOST set) - the
            // engine must not run there (live trace 2026-07-16).
            if (_iface.MicrowordClockStopped)
            {
                return;
            }

            // Belt-and-braces twin of the MicroStart guard: never clock an
            // empty store (5CLOST should already be up in that state).
            if (!ControlStoreLoaded)
            {
                return;
            }

            // Bare activate without a message pointer - same skip rule the
            // servicer path has always applied (ProcessMailboxMessage).
            if (_iface.MicrowordMar == 0)
            {
                return;
            }

            // ── THE MESSAGE, INTO THE LOAD LOG (2026-08-23) ──────────────────
            // Domain loading, process start and scheduling all arrive as MAILBOX
            // MESSAGES, so a transcript of executed microwords alone cannot be
            // replayed on the functional CPU - it has to show what the engine was
            // ASKED to do, interleaved in the same ordered stream. MAR holds the
            // message's ND-100 WORD address, so the byte base is MAR*2 (bus-ref
            // section 6). The 5MPM header words are read straight out of shared
            // memory: N5STA=2, SENDE=3, X5CPU=4, X5ACT=5, MICFU=6 (octal WORD
            // offsets from the message base).
            // MAR holds the ND-100 WORD address, so the ND-100 BYTE address is
            // MAR*2 - but ReadSharedMemoryWord takes an OFFSET INTO THE MPM WINDOW,
            // not an absolute ND-100 address. Passing the absolute address made
            // every field read as 0000 (measured 2026-08-23) - a logging defect
            // that would have been mistaken for an empty message. Subtract the
            // window base to get the ND-500 physical offset, which is also exactly
            // what the ND-500 side sees (ND-500 address 0 = the MPM window start).
            uint msgWordAddr = _iface.MicrowordMar & 0xFFFFFF;
            uint msgByteAbs = msgWordAddr << 1;
            uint msgByteBase = msgByteAbs >= _iface.SharedMemoryStart
                ? msgByteAbs - _iface.SharedMemoryStart
                : msgByteAbs;
            _cpu.LoadLogEvent(
                $"ACTIVATE MAR={_iface.MicrowordMar:X8} msgWord={msgWordAddr:X6} msgByte={msgByteBase:X8} "
                + $"N5STA={_iface.ReadSharedMemoryWord(msgByteBase + 2 * 2):X4} "
                + $"SENDE={_iface.ReadSharedMemoryWord(msgByteBase + 3 * 2):X4} "
                + $"X5CPU={_iface.ReadSharedMemoryWord(msgByteBase + 4 * 2):X4} "
                + $"X5ACT={_iface.ReadSharedMemoryWord(msgByteBase + 5 * 2):X4} "
                + $"MICFU={_iface.ReadSharedMemoryWord(msgByteBase + 6 * 2):X4} "
                + $"STOPR={_iface.ReadSharedMemoryWord(msgByteBase + 9 * 2):X4}");

            // The monitor-call CONTINUE (MICFU 24B 3MONCO) carries SINTRAN's answer: KFLIP (the
            // K flag the program sees), the write-back mask and FUNCV at words 11B/12B/13B -
            // the same three fields the functional bridge logs as "RESTART K= mask= FUNCV=".
            if (StopLog != null && _iface.ReadSharedMemoryWord(msgByteBase + 6 * 2) == 0x14)
            {
                StopLog.Add($"X5CPU={_iface.ReadSharedMemoryWord(msgByteBase + 4 * 2)}   continue "
                    + $"kflip={_iface.ReadSharedMemoryWord(msgByteBase + 9 * 2):X4} "
                    + $"mask={_iface.ReadSharedMemoryWord(msgByteBase + 10 * 2):X4} "
                    + $"funcvHi={_iface.ReadSharedMemoryWord(msgByteBase + 11 * 2):X4}");
            }

            // ── THE PAGE TABLES AS THE SWAPPER LEFT THEM (plan item X5) ──────
            // Deliberately its OWN `if`, not folded into the StopLog branch above. A dump that sits
            // behind another instrument's brace is armed only when that other instrument is, and it
            // then prints silence that reads as a measurement - which is exactly how the MONALL
            // trail came to be blind on this lane (fixed 2026-09-25). Sampled here, ahead of the
            // activate bit, so it reports what the swapper left rather than what the resumed
            // process did next.
            if (PageTableLog != null)
            {
                ushort micfu = _iface.ReadSharedMemoryWord(msgByteBase + 6 * 2);
                if (micfu == 0x14 || micfu == 0x1A)
                {
                    // 24B 3MONCO and 26B 3WMONCO are both resumes of a stopped process.
                    DumpPageTableTargets($"restart MICFU={micfu:X2}");
                }
            }

            _cpu.Regs.S2 |= S2ActivateBit;      // the activate trap bit (NEC-01 §3.17.3)

            _messageByte = msgByteBase;
            Wake();
        }

        /// <summary>
        /// The write TERMINATE of the ND-100: it raises the terminate line and changes nothing on the card. The microprogram reads the
        /// control register, which drops the line, and unlocks the card (007576 to 011404); SINTRAN waits for that.
        /// </summary>
        internal void OnTerminate()
        {
            LastActivateNeverWoke = false;
            if (!ControlStoreLoaded)
            {
                return;
            }

            _cpu.Regs.S2 |= S2TerminateBit;
            Wake();
        }

        private void Wake()
        {
            _wordsInIdle = 0;
            LastRunReachedIdle = false;
            if (!Running)
            {
                // The CPU stood still: its time goes on from here.
                _timeGiven = _cpu.State.Nanoseconds;
                Running = true;
            }
        }

        /// <summary>
        /// Gives the CPU time. It runs whole words until its own time has come as far, or until it is back in IDLE.
        /// </summary>
        /// <param name="nanoseconds">
        /// The time that has passed for the card.
        /// </param>
        internal void GiveTime(int nanoseconds)
        {
            _timeGiven += nanoseconds;
            while (_cpu.State.Nanoseconds < _timeGiven)
            {
                _cpu.Tick();
                if (_cpu.State.ClockStopped)
                {
                    // W,XD holds the clock until the start pulse: this time is gone.
                    _timeGiven = _cpu.State.Nanoseconds;
                    return;
                }

                if (!EngineIdle)
                {
                    continue;
                }

                if ((_cpu.Regs.S2 & (S2ActivateBit | S2TerminateBit)) == 0)
                {
                    Running = false;
                    LastRunReachedIdle = true;
                    NoteAnswer(_messageByte);
                    return;
                }

                _wordsInIdle++;
                if (_wordsInIdle > LeaveIdleWords)
                {
                    // The trap is on and the loop does not take it. Not the same as an answered message.
                    Running = false;
                    LastActivateNeverWoke = true;
                    return;
                }
            }
        }

        /// <summary>
        /// Notes what the microprogram wrote in the message, when it is back in IDLE: the reason of a stop, and the logs that are on.
        /// </summary>
        /// <param name="msgByteBase">
        /// Where the message is in the shared memory.
        /// </param>
        private void NoteAnswer(uint msgByteBase)
        {
            // Kept for "is the program waiting for terminal input?" (the harness's
            // prod rule): the stop reason and monitor-call number the microcode
            // just wrote into this message. STOPR 1 = MOCALL, MCNO = the MON number
            // (message words 11B/13B; ND500-MAILBOX-MESSAGE-CATALOG 7d step 4).
            // Only a real STOP updates them: SINTRAN's 1B 3RMICV watchdog polls come
            // on their own message with STOPR 0 and would otherwise overwrite the
            // stop the program is parked on (measured on LINKER-B01's MON 1B wait).
            ushort stopr = _iface.ReadSharedMemoryWord(msgByteBase + 9 * 2);
            if (stopr != 0)
            {
                LastStopStopr = stopr;
                LastStopMcno = _iface.ReadSharedMemoryWord(msgByteBase + 11 * 2);
                // Opt-in stop log (null = off): the microword lane's counterpart of the
                // functional bridge's MON-call log, so the two lanes' call sequences can be
                // compared line for line. STOPR 1 = monitor call (MCNO = MON number,
                // NUMPA = argument count), 2 = trap (TRAPN word 16B).
                // ── THE SWAPPER'S DESCRIPTOR FOR THE LAST FAULTING SEGMENT.
                // Dumped at a SWAPPER stop (X5CPU 0), because only there is the swapper's own
                // data space loaded and translatable - see the latch in the trap branch below.
                // The fork this exists to read is descriptor byte 0o24 bit 1, tested by the
                // swapper at 1000021533: clear sends the access to the file-index lookup, which
                // answers 22B for a hole, so no allocation ever happens.
                if (TrapRecordLog != null && _pendingDescPsn >= 0 && _cpu.Memory != null
                    && _iface.ReadSharedMemoryWord(msgByteBase + 4 * 2) == 0)
                {
                    uint descLa = 0x08038000u + (uint)_pendingDescPsn * 100u;
                    var dsb = new System.Text.StringBuilder("SEGDESC psn=");
                    dsb.Append(_pendingDescPsn).Append(" @0x").Append(descLa.ToString("X8")).Append(':');
                    bool anyResident = false;
                    // THE WHOLE 0o144-BYTE RECORD, not the first 32 bytes.
                    //
                    // The window used to stop at 32 and that was too short to answer the question
                    // this dump exists for. The fork at 1000021533 hands out TWO structures by
                    // address - `by2 laddr r.66` on the allocate-on-touch arm and `by1 laddr r.36`
                    // on the file-index arm - and r.66 is byte 54 decimal, r.112 byte 74, both
                    // past the old edge. Comparing a working segment against a failing one meant
                    // comparing the halves that happen to be visible. 0o144 = 100 decimal, the
                    // same length the swapper's own installer bmoves from its template.
                    //
                    // Rows are labelled with the OCTAL byte offset because every field in the
                    // swapper listing is named in octal (r.24, r.36, r.66, r.112), so a row that
                    // counts in decimal has to be converted by hand at every reading.
                    for (uint off = 0; off < 100; off += 4)
                    {
                        if ((off % 32) == 0)
                        {
                            dsb.Append("\n            +0o").Append(System.Convert.ToString((int)off, 8).PadLeft(3, '0')).Append(':');
                        }
                        MmsResult mr = _cpu.Regs.Dmm.TranslateForInspection(descLa + off, false, out uint phys);
                        if (mr == MmsResult.Hit || mr == MmsResult.Bypass)
                        {
                            dsb.Append(' ').Append(_cpu.Memory.Read(phys, 4).ToString("X8"));
                            anyResident = true;
                        }
                        else
                        {
                            dsb.Append(" --------");   // not resident - say so, never print a zero
                        }
                    }
                    if (anyResident)
                    {
                        TrapRecordLog.Add(dsb.ToString());
                        _pendingDescPsn = -1;          // one dump per fault, not per swapper stop
                    }
                }

                // ── THE INSTALL RECORD THE DESCRIPTOR IS BUILT FROM (the RIOM intake).
                //
                // The descriptor above is a COPY. `SintranSwmsgDecode` documents the source:
                // the install record at ND-500 logical 0x080240BC, which the swapper fills with
                // `riom` at 1000101356 - it arrives over the ND-100 interface channel, so NO
                // memory-write watch on either machine can ever see it being filled.
                //
                // Fields (byte offsets, from SintranSwmsgDecode and the swapper's own installer):
                //   0o20 PSN            0o34 open-file number (the FILE BACKING)
                //   0o36 packed STATE   0o40.. the FILE INDEX, bmove'd to descriptor 0o36
                //                              by the installer at 1000006566
                //
                // An ND500UC_ALLOCGATE probe used to sample this record and was removed
                // 2026-09-18 when the write-bit root cause was fixed. The capability is needed
                // again: psn 13 reaches the file-index arm of the 1000021533 fork with an EMPTY
                // file index, and this record is where that emptiness comes from.
                //
                // Deduped on content, so a reused buffer prints one row per DISTINCT install
                // rather than one per swapper stop.
                if (TrapRecordLog != null && _cpu.Memory != null)
                {
                    // START 8 BYTES BELOW THE RECORD, because the FUNCTION CODE lives there.
                    // The dispatcher right after the riom tests `$1000440270` against 5 and then
                    // 3 (1000101504 / 1000101515) before falling through to a jumpg table, and
                    // 0o1000440270 is record base MINUS 4; the riom's own first operand is
                    // 0o1000440264, base minus 8. A window that started at the record itself
                    // could not see which function a message was, which is exactly the question
                    // when the same segment is installed twice with everything else identical.
                    // THE RIOM TRANSFER LENGTH, because the record is only as real as the copy.
                    // ND-05.009.4: `H RIOM <ND-100 addr/r/W>,<buffer/w/H>,<no of halfwords>`, and
                    // the swapper's riom at 1000101356 takes its count from $1000440074 - a
                    // RUNTIME value, not a literal. Words of the record BEYOND that count were
                    // never transferred and are whatever the previous message left behind.
                    // Measured 2026-09-21: nothing on either machine ever writes the shared byte
                    // that record byte 0o54 would map to, yet the record holds a value there -
                    // which is what residue looks like.
                    // INDEXED BY THE FUNCTION CODE. `$1000440074+` is not one cell: DispatchMap500's
                    // RIOM row records the byte-fact anchor - "the swapper's per-fn count table at
                    // 0x0802403C (29 words, fn*4 indexing)". Reading index 0 gave 13 halfwords,
                    // which cannot reach the STATE field, while the STATE demonstrably transfers -
                    // because 13 is fn 0's count, not the count for the function that ran.
                    string riomLen = "--";
                    uint fnCode = 0;
                    if (_cpu.Regs.Dmm.TranslateForInspection(0x080240B8u, false, out uint fphys)
                            is MmsResult.Hit or MmsResult.Bypass)
                    {
                        fnCode = _cpu.Memory.Read(fphys, 4);
                    }
                    if (fnCode < 29
                        && _cpu.Regs.Dmm.TranslateForInspection(0x0802403Cu + fnCode * 4, false, out uint lphys)
                            is MmsResult.Hit or MmsResult.Bypass)
                    {
                        uint hw = _cpu.Memory.Read(lphys, 4);
                        riomLen = $"fn{fnCode}:{hw}hw=0o{System.Convert.ToString((int)(hw * 2), 8)}B";
                    }
                    var isb = new System.Text.StringBuilder(
                        $"SWMSG @0x080240B4 (base-8, fn code at +4) riomLen={riomLen}:");
                    bool anyIn = false;
                    for (uint off = 0; off < 0x38; off += 4)
                    {
                        MmsResult mr = _cpu.Regs.Dmm.TranslateForInspection(0x080240B4u + off, false, out uint phys);
                        if (mr == MmsResult.Hit || mr == MmsResult.Bypass)
                        {
                            isb.Append(' ').Append(_cpu.Memory.Read(phys, 4).ToString("X8"));
                            anyIn = true;
                        }
                        else
                        {
                            isb.Append(" --------");
                        }
                    }
                    string inRow = isb.ToString();
                    if (anyIn && inRow != _lastSwmsgRow)
                    {
                        _lastSwmsgRow = inRow;
                        TrapRecordLog.Add(inRow);

                        // ── THE SWAPPER'S OWN PER-FUNCTION COUNTERS, so the rows above have a
                        // DENOMINATOR.
                        //
                        // The dump above is a SAMPLER: it reads the message buffer at swapper
                        // stops, so any request that arrives and is overwritten between two
                        // stops is never seen. That is not a small caveat - it made it look as
                        // though the working segments never received a function-15 request,
                        // when descriptor byte 0o14 (whose ONLY writer in the whole swapper is
                        // function 15) is set on every segment, working ones included.
                        //
                        // A PER-FUNCTION COUNTER DUMP WAS TRIED HERE AND REMOVED 2026-09-21.
                        // swapper-k01-deep-analysis describes a per-request stats block with
                        // "per-code" counters, but the swapper's own instructions do not support
                        // that reading: EVERY `incr` in the listing targets a FIXED address -
                        // $1000461154, ...160, ...164, ...170, ...174 and the total at ...200,
                        // six named counters four bytes apart - and there is NO indexed bump
                        // anywhere. So there is no array indexed by function code to read, which
                        // is why dumping that region returned values far too large to be counts.
                        //
                        // The denominator this dump needs has to come from the ND-100 side
                        // instead: the message is written into shared RAM at 0x420E30 (the
                        // record's own header word gives it) before the riom pulls it across, so
                        // an MPM watch there sees EVERY message rather than the ones that happen
                        // to survive until a swapper stop.
                    }
                }

                // ── THE STOP LINE. TRAPN IS PRINTED ONLY FOR A TRAP STOP (fixed 2026-09-27).
                //
                // WHY: this used to print `TRAPN=<word 14>` for EVERY stop reason except 1, but word
                // 14 is only written on a TRAP stop (STOPR 2). On any other stop it holds whatever the
                // previous message left there, and the log presented that residue as a trap number.
                // The peer session read those rows and reported "a stale TRAPN 46B then a garbage
                // 75304B" on LED-FORTRAN - my diagnostic, not their machine.
                //
                // AND WORD 9 IS AN OVERLAY, SO A "STOPR" VALUE CAN BE SOMETHING ELSE ENTIRELY.
                // `LED-MON50B-STALL-STATE-2026-08-25.md` records six overlays/unions sharing this
                // message block (STOPR/ACPRO/N100A among them) and warns that the overlay must be
                // decided BEFORE the word is read; `MON422-RETURN-PATH-MEASURED-2026-08-20.md` already
                // recorded `STOPR = 0x0021` (33) as "not a documented STOPR value". So the number is
                // printed raw and flagged rather than dressed up as a stop reason we recognise.
                if (StopLog != null)
                {
                    uint x5cpu = _iface.ReadSharedMemoryWord(msgByteBase + 4 * 2);
                    if (stopr == 1)
                    {
                        StopLog.Add($"X5CPU={x5cpu} MON {Convert.ToString(LastStopMcno, 8)}B "
                            + $"argc={_iface.ReadSharedMemoryWord(msgByteBase + 10 * 2)} P=0x{_cpu.Regs.P:X8}");
                    }
                    else if (stopr == 2)
                    {
                        StopLog.Add($"X5CPU={x5cpu} STOPR=2 "
                            + $"TRAPN={Convert.ToString(_iface.ReadSharedMemoryWord(msgByteBase + 14 * 2), 8)}B "
                            + $"P=0x{_cpu.Regs.P:X8}");
                    }
                    else
                    {
                        // No TRAPN: it is not written for this stop and printing it would invent one.
                        StopLog.Add($"X5CPU={x5cpu} STOPR={stopr} (word 9 is an overlay - not "
                            + $"necessarily a stop reason; no TRAPN, word 14 not written here) "
                            + $"P=0x{_cpu.Regs.P:X8}");
                    }
                }

                // ── THE 46B PAGE-FAULT RECORD, AS THE ND-100 WILL READ IT.
                // WHY THIS LIVES HERE AND NOT IN THE SERVICER'S CENSUS. On the MICROWORD lane
                // the RECORD IS WRITTEN BY THE MICROCODE ITSELF (writer CS 011314-011316), so
                // the servicer never posts one and PageFaultCensusReport honestly reports
                // "records posted: 0". That zero is structural, not a switched-off instrument -
                // measured 2026-09-21 on an NC-A06 run that page-faulted continuously. So the
                // only way to see what SINTRAN is actually handed on this lane is to read the
                // message back out of shared memory, which is what this does.
                //
                // LAYOUT (halfword offsets, the link.NN numbering of ND-05.012.01 13.16 and
                // CARVE-ANSWER-TRAP-RECORD-OFFSETS-AND-MMS-BITS): for TRAPN 46B the ND500
                // writer fills 0o17-0o20 = failing logical address, 0o21 = physical segment,
                // 0o22 = the composed status halfword (high byte TRAPINF, low byte subtype).
                // Bit 9 of 0o22 is THE WRITE FLAG the swapper reads at 1000044377 to decide
                // whether to ask SINTRAN for an allocation - a read of a hole cannot allocate,
                // which is the whole of the CONVERT-DOM fix and the T1.8/T2.2a question.
                // 0o23 upward is NOT written by this generation, so anything there is stale and
                // must not be read as data.
                //
                // Printed for EVERY trap stop, decimal words 15-23, so a failing lane and a
                // working one can be diffed line for line.
                //
                // THE RANGE USED TO START AT 17 AND THAT LEFT OUT THE ONE FIELD THE PAGE-TABLE
                // QUESTION NEEDS (fixed 2026-09-26). The octal-to-decimal step is the whole trap:
                // the layout above is in OCTAL offsets, so 0o17-0o20 - the failing logical address -
                // is decimal words 15 and 16, BELOW where the loop began. Everything printed was
                // correct and the address was simply absent, which read as "the record does not
                // carry it". It does. w17 = 0o21 = physical segment and w18 = 0o22 = the status
                // halfword, which is why those two matched the carve and nothing looked wrong.
                // Without the address, a page-table walk has no target and X5 cannot be aimed.
                if (stopr == 2 && TrapRecordLog != null)
                {
                    var rec = new System.Text.StringBuilder("TRAPREC");
                    rec.Append(" TRAPN=").Append(Convert.ToString(
                        _iface.ReadSharedMemoryWord(msgByteBase + 14 * 2), 8)).Append('B');
                    rec.Append(" P=0x").Append(_cpu.Regs.P.ToString("X8"));

                    // The failing logical address, joined BOTH WAYS.
                    // WHICH HALF COMES FIRST IS NOT CARVED. The carve gives the field as 0o17-0o20
                    // without fixing the halfword order, so picking one and printing a single
                    // 32-bit number would publish a guess as a measurement. Printed both ways, one
                    // of them is an ND-500 logical address of the right shape (segment in the top
                    // bits) and the other is obvious nonsense - so the RUN settles it, and whichever
                    // it is gets written down here rather than assumed again.
                    uint la15 = _iface.ReadSharedMemoryWord(msgByteBase + 15 * 2);
                    uint la16 = _iface.ReadSharedMemoryWord(msgByteBase + 16 * 2);
                    rec.Append(" LA[15hi]=0x").Append(((la15 << 16) | la16).ToString("X8"));
                    rec.Append(" LA[16hi]=0x").Append(((la16 << 16) | la15).ToString("X8"));

                    for (int w = 15; w <= 23; w++)
                    {
                        rec.Append(" w").Append(w).Append('=')
                           .Append(_iface.ReadSharedMemoryWord((uint)(msgByteBase + w * 2)).ToString("X4"));
                    }
                    // ── THE FRAME THE FAULTING INSTRUCTION IS READING THROUGH.
                    //
                    // WHY: NC-A06's fault at P=0x080251BD is `w2 := r1.(0x0)`, a dereference of a
                    // pointer that `w1 := @b.0x18` loaded INDIRECTLY through frame slot 0x18 one
                    // instruction earlier. The oracle proved that load correct on both lanes, so the
                    // bad address (0x00591000) is a real value the program held - and the cell it
                    // came from is `the word AT the address in B+0x18`, which nothing prints. Static
                    // disassembly cannot reach it; it is runtime data.
                    //
                    // THIS CAN TRANSLATE HERE, unlike the swapper descriptor below. At a TRAP stop the
                    // loaded process IS the faulting program, so its own data MMS resolves its own
                    // frame. The descriptor needed deferring to a swapper stop precisely because it
                    // lives in the SWAPPER's space instead.
                    //
                    // Slots 0x14 and 0x18 are BOTH printed because the routine uses them as a pair
                    // with DIFFERENT shapes - 0x14 holds a pointer, 0x18 a pointer to a pointer - and
                    // the one that works is the control for the one that does not. A non-resident or
                    // unreadable word prints dashes, never a zero: zero is the value the program's own
                    // null-test looks for, so a failed read printing 0 would imply a branch the
                    // program did not take.
                    // ── NAMED ABSOLUTE ADDRESSES (ND500UC_TRAP_ADDRS), with their PHYSICAL address.
                    //
                    // WHY: NC-A06's chain head is loaded as an 8-byte double from the GLOBAL at
                    // 0x080001D8 (`080004A7: d1 := $0x80001D8`, absolute mode 0xC4) and stored to the
                    // stack by the next instruction. A global, unlike a stack slot, CAN be watched
                    // reliably by physical address - the stack watch failed precisely because its
                    // physical address is shared by every frame at that depth. So the physical
                    // address is printed here to aim ND500UC_PHYSWATCH at it, rather than guessing a
                    // translation.
                    // Comma-separated hex logical addresses; 8 bytes are shown for each, because the
                    // value of interest here is a two-word descriptor and its low half matters too.
                    string trapAddrs = Environment.GetEnvironmentVariable("ND500UC_TRAP_ADDRS");
                    if (!string.IsNullOrWhiteSpace(trapAddrs))
                    {
                        var asb = new System.Text.StringBuilder("TRAPADDRS:");
                        string[] specs = trapAddrs.Split(',', StringSplitOptions.RemoveEmptyEntries);
                        for (int i = 0; i < specs.Length; i++)
                        {
                            string spec = specs[i].Trim();
                            if (spec.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                            {
                                spec = spec.Substring(2);
                            }
                            if (!uint.TryParse(spec, System.Globalization.NumberStyles.HexNumber,
                                    System.Globalization.CultureInfo.InvariantCulture, out uint la))
                            {
                                asb.Append(" [unparsable:").Append(specs[i].Trim()).Append(']');
                                continue;
                            }
                            asb.Append("\n              @0x").Append(la.ToString("X8")).Append(": ");
                            AppendFrameWord(asb, "hi", la, out uint _);
                            AppendFrameWord(asb, "lo", la + 4, out uint _);
                        }
                        TrapRecordLog.Add(asb.ToString());
                    }

                    uint frameBase = _cpu.Regs.B;
                    var fsb = new System.Text.StringBuilder();
                    fsb.Append(" | B=0x").Append(frameBase.ToString("X8"));
                    fsb.Append(" R1=0x").Append(_cpu.Regs.X[0].ToString("X8"));
                    AppendFrameWord(fsb, "b+0x14", frameBase + 0x14, out uint _);
                    AppendFrameWord(fsb, "b+0x18", frameBase + 0x18, out uint slot18);
                    if (slot18 != 0)
                    {
                        // One level down: this is the cell that produced R1, and therefore the cell
                        // whose write history is the next question.
                        AppendFrameWord(fsb, "[b+0x18]", slot18, out uint _);

                        // ── THE NEIGHBOURS OF THAT CELL, AS A CONTROL.
                        // Measured 2026-09-26: slot 0x18 holds 0x10003E30, which carries segment 2 in
                        // bits 31-27, while the word it points at is 0x00591000 with NO segment bits -
                        // exactly 0x10591000 with the segment field cleared. That is a RESEMBLANCE and
                        // not yet a finding, so print the neighbouring words: if the pointers around it
                        // carry 0x1xxxxxxx and this one alone does not, the lost-segment reading has
                        // support; if they are all bare, the value means something else and the
                        // resemblance was a coincidence. Either way the window answers it, and a
                        // bit-pattern hunch on its own has misled this project before.
                        fsb.Append("\n            neighbours of 0x").Append(slot18.ToString("X8")).Append(':');
                        uint windowStart = slot18 >= 0x10 ? slot18 - 0x10 : 0;
                        for (uint off = 0; off < 0x28; off += 4)
                        {
                            AppendFrameWord(fsb, "+" + off.ToString("X2"), windowStart + off, out uint _);
                        }

                        // ── THE CHAIN ITSELF, FOLLOWED FROM THIS SLOT.
                        //
                        // WHY A WALK AND NOT A WATCH (2026-09-26). The routine at 0x08025195 is a
                        // RECURSIVE loop walking a linked chain: `w1 := b.0x18 ; w1 := r1.(0x6) ;
                        // w1 =: b.0x18`, so the link is at +6. Tracking the slot with a physical write
                        // watch FAILED: the slot lives on the stack at logical 0x15C, whose physical
                        // address is reused by every frame reaching that depth, so the watch caught 19
                        // writes from all over the program and not one from the chain loop at
                        // 0x0802523F. An address watch cannot isolate one invocation's frame slot.
                        // Walking the chain at the trap needs no watch at all.
                        //
                        // WHAT TO COMPARE IT AGAINST: the functional lane's 51-link sequence, where
                        // every [link] is a genuine pointer. Here [link] is 0x00591000, which is not.
                        // Printing each record's +0, +2 and +6 shows whether this lane walks the SAME
                        // links with different record contents, or a different chain entirely.
                        //
                        // Bounded and cycle-guarded: a corrupt chain can loop or run away, and a dump
                        // that hangs the run destroys the evidence it was added to collect.
                        fsb.Append("\n            chain from 0x").Append(slot18.ToString("X8"))
                           .Append(" (link at +6):");
                        uint link = slot18;
                        uint firstLink = slot18;
                        for (int hop = 0; hop < 12 && link != 0; hop++)
                        {
                            fsb.Append("\n              [").Append(hop).Append("] @0x").Append(link.ToString("X8"));
                            AppendFrameWord(fsb, " +0", link, out uint _);
                            AppendFrameWord(fsb, " +2", link + 2, out uint _);
                            AppendFrameWord(fsb, " +6", link + 6, out uint next);
                            if (next == 0)
                            {
                                fsb.Append("  END");
                                break;
                            }
                            if (hop > 0 && next == firstLink)
                            {
                                fsb.Append("  CYCLE back to the head");
                                break;
                            }
                            link = next;
                        }
                    }
                    rec.Append(fsb);

                    TrapRecordLog.Add(rec.ToString());

                    // ── REMEMBER WHICH SEGMENT FAULTED; READ ITS DESCRIPTOR LATER.
                    // The record's w17 IS the physical segment number, so the fault picks the
                    // descriptor - no env var and no guessing which psn to aim at.
                    // BUT IT CANNOT BE READ HERE. The descriptor table lives in the SWAPPER's
                    // address space (0x08038000+), and at a TRAP stop the loaded process is the
                    // faulting program, so its data MMS cannot translate the swapper's data.
                    // MEASURED 2026-09-21: reading it at the trap gave `--------` for every
                    // word of psn 13 AND psn 14. That is why the dump prints dashes for a
                    // non-resident word and never a zero - zeros here would have read as
                    // "byte 0o24 bit 1 is clear", which is the exact conclusion the T1.8 chain
                    // turns on, and it would have been wrong.
                    // So latch the psn and dump it at the next SWAPPER stop, below.
                    _pendingDescPsn = _iface.ReadSharedMemoryWord((uint)(msgByteBase + 17 * 2));
                }
            }

            // The ANSWER, in the same stream: what the microcode wrote back into
            // the message and where it parked. Replaying a message on the
            // functional CPU means reproducing this, not just the request.
            _cpu.LoadLogEvent(
                $"ANSWER   msgByte={msgByteBase:X8} "
                + $"N5STA={_iface.ReadSharedMemoryWord(msgByteBase + 2 * 2):X4} "
                + $"MICFU={_iface.ReadSharedMemoryWord(msgByteBase + 6 * 2):X4} "
                + $"STOPR={_iface.ReadSharedMemoryWord(msgByteBase + 9 * 2):X4} "
                + $"NUMPA={_iface.ReadSharedMemoryWord(msgByteBase + 10 * 2):X4} "
                + $"MCNO={_iface.ReadSharedMemoryWord(msgByteBase + 11 * 2):X4} "
                + $"TRAPN={_iface.ReadSharedMemoryWord(msgByteBase + 14 * 2):X4} "
                + $"reachedIdle={LastRunReachedIdle} "
                + (LastActivateNeverWoke ? "NEVER-WOKE " : "")
                + $"Mpc={Convert.ToString(_cpu.State.Mpc, 8)}B P={_cpu.Regs.P:X8} S2={_cpu.Regs.S2:X}");
        }

        /// <summary>
        /// Runs the engine without the clock of the card. Test/diagnostic hook.
        /// </summary>
        /// <param name="maxTicks">The tick budget.</param>
        /// <returns>True when the engine reached IDLE.</returns>
        public bool RunToIdle(long maxTicks)
        {
            LastRunReachedIdle = _cpu.RunUntil(IdleLow, IdleHigh, maxTicks);
            return LastRunReachedIdle;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The carved TAG-OUT semantics against the REAL 3022 registers - the
        /// production twin of <c>Nd3022Model.TagStrobe</c>. All register access
        /// goes through the interface's internal microword seams so the ND-100
        /// side (RSTA5 polls, level-12 latch) sees exactly what the microcode
        /// wrote.
        /// </remarks>
        public bool TagStrobe(int tag, ushort dataOut, out ushort dataIn)
        {
            if ((tag & 0x08) != 0)
            {
                // Bit 3 = "ND-100 interface if 0" (carve 10.2). No other unit
                // exists on this 3022 - surface it instead of guessing.
                throw new NotImplementedException(
                    $"TAG-OUT value {Convert.ToString(tag, 8)}B addresses a non-ND-100 unit (bit 3 set) - not modeled");
            }

            bool most = (tag & 0x80) != 0;
            int code = tag & 0x07;
            dataIn = 0;

            switch (code)
            {
                case 0:
                {
                    // Read MAR half (LS, or MS bits 23-16 with +200B).
                    uint mar = _iface.MicrowordMar;
                    dataIn = most ? (ushort)(mar >> 16) : (ushort)mar;
                    Record(most ? Nd3022Op.ReadMarMs : Nd3022Op.ReadMarLs, tag, mar, dataIn);
                    return true;
                }

                case 1:
                {
                    // Write MAR half (24-bit register - the MS half carries 8 bits).
                    uint mar = _iface.MicrowordMar;
                    if (most)
                    {
                        mar = (mar & 0x00FFFFu) | ((uint)(dataOut & 0xFF) << 16);
                    }
                    else
                    {
                        mar = (mar & 0xFF0000u) | dataOut;
                    }
                    _iface.MicrowordMar = mar;
                    Record(most ? Nd3022Op.WriteMarMs : Nd3022Op.WriteMarLs, tag, mar, dataOut);
                    return false;
                }

                case 2:
                    dataIn = _iface.MicrowordReadStatus();
                    Record(Nd3022Op.ReadStatus, tag, 0, dataIn);
                    return true;

                case 3:
                    // STATUS write - the seam detects the finished rising edge
                    // and latches the level-12 request (completion signalling).
                    _iface.MicrowordWriteStatus(dataOut);
                    Record(Nd3022Op.WriteStatus, tag, 0, dataOut);
                    return false;

                case 4:
                    dataIn = _iface.MicrowordReadControl();
                    Record(Nd3022Op.ReadControl, tag, 0, dataIn);
                    return true;

                case 5:
                    // Reset-activate: drop the CONTROL activate condition ONLY.
                    // The interface lock is NOT touched (2026-08-11 carve: the
                    // lock survives the whole queue walk; it drops via
                    // TERM5/UNLC5 or the UNLOCK discrete on terminate/power-fail).
                    _iface.MicrowordResetActivate();
                    Record(Nd3022Op.ResetActivate, tag, 0, 0);
                    return false;

                case 6:
                {
                    // DMA read of ONE ND-100 word at MAR; MAR auto-increments
                    // (pinned by the back-to-back header reads 007624-007631).
                    uint address = _iface.MicrowordMar;
                    dataIn = _iface.MicrowordDmaReadWord(address);
                    Record(Nd3022Op.DmaRead, tag, address, dataIn);
                    _iface.MicrowordMar = (address + 1) & 0xFFFFFF;
                    return true;
                }

                default:
                {
                    // Code 7: DMA write of ONE ND-100 word at MAR; MAR auto-increments.
                    uint address = _iface.MicrowordMar;
                    _iface.MicrowordDmaWriteWord(address, dataOut);
                    Record(Nd3022Op.DmaWrite, tag, address, dataOut);
                    _iface.MicrowordMar = (address + 1) & 0xFFFFFF;
                    return false;
                }
            }
        }

        /// <inheritdoc/>
        public void Unlock()
        {
            _iface.MicrowordUnlock();
        }

        /// <summary>Append one strobe to the opt-in trace (no-op when disabled).</summary>
        private void Record(Nd3022Op op, int tag, uint address, ushort value)
        {
            List<Nd3022TraceEntry>? trace = StrobeTrace;
            if (trace == null)
            {
                return;
            }
            Nd3022TraceEntry e;
            e.Op = op;
            e.Tag = tag;
            e.Address = address;
            e.Value = value;
            trace.Add(e);
        }

        /// <summary>
        /// The engine's macro/data memory, backed by the 3022's shared MPM RAM:
        /// ND-500 byte address 0 = the MPM window start (the
        /// <c>IServicerHost.Nd500AddressBase</c> convention - RESIRD/RESIWR
        /// 13B/14B mapping). Multi-byte accesses are big-endian, matching both
        /// the ND-500 memory order and the interface's word helpers.
        /// </summary>
        private sealed class MpmMicroMemory : IMicroMemory
        {
            private readonly NDBusND500IF _iface;

            public MpmMicroMemory(NDBusND500IF iface)
            {
                _iface = iface;
            }

            /// <inheritdoc/>
            public uint Read(uint byteAddress, int byteWidth)
            {
                uint value = 0;
                for (int i = 0; i < byteWidth; i++)
                {
                    value = (value << 8) | _iface.ReadSharedMemoryByte(byteAddress + (uint)i);
                }
                return value;
            }

            /// <inheritdoc/>
            public void Write(uint byteAddress, int byteWidth, uint value)
            {
                for (int i = byteWidth - 1; i >= 0; i--)
                {
                    _iface.WriteSharedMemoryByte(byteAddress + (uint)i, (byte)value);
                    value >>= 8;
                }
            }
        }
    }
}
