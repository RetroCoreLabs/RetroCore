//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// Minimal model of the 5018 PREFETCH processor + OR-logic for milestone 3a:
    /// fetches and decodes macro instructions from <see cref="IMicroMemory"/>,
    /// exposes the opcode-map output for JMPMAP, and delivers operand
    /// source/destination selects and data type into the A/B/D/TYP paths when a
    /// microword's OR bits are set.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources.</b> Guide ND-05.012.01 ch.4 (OR-logic: "If a register is
    /// an operand, it is routed to the A-operand. In the case of a general operand
    /// or a constant as operand, routing is to the B-operand. ... The OR-logic will
    /// dominate source and destination select and data-type control specified in a
    /// micro instruction."), ch.11 (PRF commands), ch.16 (instruction groups 1-3);
    /// operand-specifier encoding from ND-05.009.4 ch.8 (address codes, verified
    /// against the functional CpuND500 decoder); the dispatch idiom from the real
    /// microcode (011377-011401: DP:=P, PRF,ISAMP / PRF,START / JMPMAP PRF,PCONT).</para>
    /// <para><b>Macro register file homes - PINNED by the real microcode.</b> The
    /// context save/restore JMPREL tables at 010362-010417 / 010422-010447 in
    /// CONT-STORE-10611 read/write the macro context in slot order P, L, B, R,
    /// X#0-3, AM#0-3, AL#0-3, S1, ...: so the macro integer registers I1-I4 are the
    /// microword index registers <c>X#0-3</c>, the float accumulators A1-A4 are
    /// <c>AM#0-3</c> and the extensions E1-E4 are <c>AL#0-3</c> (consistent with
    /// guide ch.2 "AM#0:AL#0 = D1 register").</para>
    /// <para><b>Modeling shortcut (documented inference).</b> The real OR-logic
    /// ORs hardware select codes onto the ASEL/BSEL/DSEL lines; BSEL has no
    /// Appendix A code for the X registers, so HOW a register-mode general operand
    /// reaches the B bus is not doc-settled. This model delivers the resolved
    /// OPERAND VALUE on the B path instead (reading the live register at ALU
    /// time), which is semantically identical for every instruction shape
    /// milestone 3a executes. Flag loudly if a later carve contradicts it.</para>
    /// <para><b>Pipeline model.</b> The prefetch holds ONE decoded instruction
    /// (the one whose entry microcode is executing; its OR selects and map output
    /// belong to it). PRF,EOP advances: the next instruction (fall-through, or the
    /// branch target armed by PRF,CEOPT/CEOPF) is decoded, P is set to its start
    /// address, and the map output changes - so a JMPMAP in the SAME word (the
    /// canonical `JMPMAP PRF,EOP SLOW2` terminator) dispatches the next
    /// instruction. The real hardware fetches ahead asynchronously; collapsing
    /// that to decode-at-EOP is exact for the executed semantics because nothing
    /// modeled here observes fetch timing.</para>
    /// </remarks>
    public sealed class Prefetch500
    {
        /// <summary>Operand kinds the general-operand decoder supports so far.</summary>
        private enum BOperandKind : byte
        {
            None = 0,
            Register = 1,       // address code 0xD0-0xD3 (Rn)
            Constant = 2,       // short constant 0x00-0x3F (sign-extended) or 0xCD/0xCE/0xCF data-part constant
            Memory = 3,         // any memory addressing mode - effective address resolved at decode (milestone 3b)
        }

        private readonly Registers _regs;

        /// <summary>
        /// The owning engine (milestone 6): instruction fetches go through the
        /// IMM channel and operand accesses through the DMM channel via the
        /// engine's translated helpers. With both channels' paging off the
        /// behavior is byte-identical to the milestone-3b physical model.
        /// </summary>
        private readonly CpuND500UC _engine;

        /// <summary>
        /// Set when a channel FAULT hit during decode (an unmapped instruction
        /// byte or indirection pointer): the decode aborts structurally - the
        /// map output stays valid (the real PROM always outputs something) but
        /// points at the illegal entry, operands are absent, and the armed trap
        /// force preempts the dispatched entry before it executes, so the
        /// microcode walker runs and the instruction is re-decoded on restart.
        /// </summary>
        private bool _decodeFault;

        /// <summary>The program memory the instruction stream is fetched from.</summary>
        public IMicroMemory? Memory;

        // Milestone 14 (item 83): the start address and END (fall-through)
        // of the last JMPMAP/JSRMAP-dispatched instruction - the SPAREBIT
        // exit terminator's "is the fresh decode presenting the completing
        // instruction?" range test (see EndOfOperation). The sentinels never
        // match a real decode.
        private uint _lastDispatchStart = 0xFFFFFFFFu;
        private uint _lastDispatchEnd = 0xFFFFFFFFu;

        // Milestone 14 note: the milestone-12 fault-rollback guard
        // (_restartPending / MarkRestartPending) is RETIRED together with the
        // item-78 PRF,CLEAR P-resync it protected - PRF,CLEAR no longer moves
        // P at all (see Clear), so the walker tail's 011370B CLEAR cannot
        // undo the engine's mid-body rollback anymore.

        /// <summary>
        /// True while the last decode ABORTED on an instruction-channel fault
        /// (milestone 9). The engine defers the S2-bit-8 trap force until the
        /// microcode reaches its JMPMAP synchronization point - on the real
        /// hardware the prefetch fetch is ASYNCHRONOUS: the words between
        /// PRF,START and the dependent JMPMAP still execute (CALL's 002346B
        /// zeroes the AM#37 interlock there - the MON detection at 002356B
        /// depends on it), and the JMPMAP stalls on the missing map output
        /// until the trap takes over. Cleared by the next successful decode.
        /// </summary>
        public bool DecodeFaulted => _decodeFault;

        /// <summary>The live re-parse anchor, for the CALL return-address
        /// diagnostic in CpuND500UC.</summary>
        public uint ReparseAnchorForDiag => _reparseAnchor;

        /// <summary>True while a CALL argument re-parse anchor is armed (D6).</summary>
        public bool ReparsePending => _reparsePending;

        /// <summary>The B register captured when the current re-parse anchor was armed (D6).</summary>
        public uint ReparseCallB => _reparseCallB;

        /// <summary>Diagnostic snapshot of the re-parse state (tests print it
        /// when the MON route misbehaves).</summary>
        public string ReparseDiag =>
            $"pending={_reparsePending} anchor={_reparseAnchor:X} argsStart={_reparseArgsStart:X} " +
            $"mode={_reparseMode} walk={_walkCursor}/{_walkCount} lastStartDp={LastStartDp:X}";

        /// <summary>Diagnostic: the DP value of the most recent PRF,START.</summary>
        public uint LastStartDp;

        /// <summary>Every PRF,START with the state that decides re-parse vs
        /// normal decode, plus the tick so it lines up against the illegal-entry
        /// trail. Bounded prefix - the interesting run is the FIRST few hundred
        /// starts of the user process, and the two illegal hits land early.</summary>
        private readonly System.Collections.Generic.List<string> _startLog = new System.Collections.Generic.List<string>();

        /// <summary>See <see cref="_startLog"/>.</summary>
        public System.Collections.Generic.IReadOnlyList<string> StartLog => _startLog;

        /// <summary>The most recent anchor retire, kept as O(1) state so the rare
        /// start-on-anchor entries can carry the ordering without the frequent
        /// retires flooding the log.</summary>
        private string _lastRetire = "none";

        /// <summary>True once PRF,START has decoded an instruction (JMPMAP is
        /// meaningless before that).</summary>
        public bool HasInstruction;

        /// <summary>How many ORB deliveries a Dn =: store has taken so far (0 = the
        /// most half is next, 1 = the least half). Reset at every decode.</summary>
        private int _storePairDelivered;

        /// <summary>
        /// True from the moment an instruction is decoded until the next process
        /// switch resets the decode state. Unlike <see cref="HasInstruction"/>
        /// this SURVIVES a mid-body <c>PRF,CLEAR</c>: ENTT (011666B) and the
        /// re-parse writers clear the prefetch while their body is still
        /// running, and a page fault raised after that clear must still roll P
        /// back to <see cref="InstructionStart"/> so the instruction restarts.
        /// Found on cpu-stat (2026-09-05): ENTT's program copy faulted after its
        /// own PRF,CLEAR, the rollback was skipped, and the process resumed at
        /// the instruction AFTER ENTT with a half-built frame - the RETT wall.
        /// Pinned by EnttFaultRestartTests.
        /// </summary>
        public bool BodyInFlight;

        /// <summary>
        /// Where an MM failure restarts the program: the start of the
        /// instruction whose execution the fault interrupted. Equal to
        /// <see cref="InstructionStart"/> for every ordinary decode. The ONE
        /// exception is the local trap-handler dispatch (011626B
        /// <c>PRF,START</c> -> 011630B <c>JMPMAP</c>, which decodes the
        /// handler's ENTT): that path writes nothing into P (no <c>AD,PC</c>,
        /// no 010460B/010461B), and ENTT's body only moves P at its very end
        /// (011735B <c>AD,PC</c>), so on the hardware P still names the
        /// ORIGINAL trapping instruction while ENTT builds its frame. A page
        /// fault inside that build therefore restarts the trapping
        /// instruction, which re-raises the trap and re-enters ENTT from the
        /// top - the only order that works, because every process continue
        /// runs 011370B <c>AM#37 := -1</c> and a restarted ENTT would then
        /// take its instruction-sequence-error arm (000330B/011640B).
        /// INFERRED from those three words plus the cpu-stat boot of
        /// 2026-09-05, where restart-at-ENTT produced exactly that ISE.
        /// Pinned by EnttFaultRestartTests.
        /// </summary>
        public uint FaultRestartStart;

        /// <summary>
        /// True once the current instruction has executed <c>AD,PC</c>, which is
        /// the only microword operation that moves the hardware P during a
        /// body (CALL 002344B, ENTT 011735B, the MOCALL writer 010527B, the
        /// system ops' explicit +2). Until then the hardware P still names the
        /// instruction start, whatever the prefetch has consumed, and a trap
        /// forced from inside the body (000627B) must see THAT P - cpu-stat's
        /// STO inside GETB otherwise records GETB+3 and RETT never retries GETB.
        /// Cleared at every decode.
        /// </summary>
        public bool AdPcSeen;

        /// <summary>The decoded opcode (1-byte value, or full 0xFCxx-0xFFxx).</summary>
        public int Opcode;

        /// <summary>Byte address of the current instruction (P tracks this - the
        /// manual: "P holds the address of the current instruction").</summary>
        public uint InstructionStart;

        /// <summary>
        /// Byte address of the instruction decoded BEFORE the current one - i.e. the
        /// one that handed control here (2026-08-23). The macro trail already holds
        /// the whole history, but the illegal-entry record is written from inside the
        /// engine where the trail is not indexed, and on an illegal stop the single
        /// most useful fact is WHICH instruction branched to the bad address. MEASURED
        /// need: cpu-stat's death showed the trail ending "0x4533 -> 0x0", so the
        /// bytes worth dumping are the ones at the PREVIOUS address, not at P.
        /// </summary>
        public uint PreviousInstructionStart;

        /// <summary>
        /// The address a CALL re-parse resumed at (its anchor), or 0 when no
        /// re-parse is in flight. The re-parse arm of <see cref="Start"/>
        /// returns WITHOUT calling <c>Decode</c>, so it is the one PRF,START
        /// path that leaves <see cref="InstructionStart"/> holding the last
        /// decode's address - and that latch is NOT part of the per-process
        /// context (SaveReparseState/RestoreReparseState carry the re-parse
        /// fields, not the live decode), so across a context switch it belongs
        /// to a DIFFERENT process. CpuND500UC's MM-failure rollback prefers
        /// this latch so P cannot be rolled back into another process's code.
        /// <para>MEASURED on the cpu-stat boot, the one rollback out of 300+
        /// whose start did not match its own PRF,START:
        /// <c>ROLLBACK P 0x08000951 -&gt; 0xF80000FF S2=0x100 CS=11401B
        /// lastStartDp=0x08000951 prevStart=0x0800823F</c>. 0xF80000FF is
        /// segment 31 - the previous process's monitor call. P landing there
        /// with no CALL having run leaves AM#37 at -1 instead of the 0 that
        /// 002346B <c>FZRO D,AM#37</c> writes, so the capability gate at
        /// 002357B takes the ISE arm (002353B <c>S2 |= BM#3</c>) and SINTRAN
        /// reports TRAP HANDLER MISSING. Same run: 88 gates preceded by a real
        /// CALL passed, the 2 that were not took the ISE arm.</para>
        /// </summary>
        public uint ReparseResumeStart;

        // ── CROSS-PROCESS DECODE-STATE DETECTOR (2026-08-23) ────────────────
        // Decode() initialises 49 pieces of decode state; the CALL re-parse arm
        // of Start() - the one path that returns WITHOUT decoding - initialises
        // 27. The rest carry over from whatever ran last, and NONE of them are
        // part of the per-process context (SaveReparseState/RestoreReparseState
        // carry only the re-parse fields). One of those carried fields,
        // IsEnterInstruction, feeds COND,ENTER at 002346B - the same ISE arm
        // (002350B-002353B) that the stale-InstructionStart rollback bug fed.
        // That bug was real, so the question "does this state ever cross a
        // process boundary?" has to be MEASURED, not argued. These two ids
        // answer it; nothing here changes behaviour.
        private int _currentProcess = -1;
        private int _decodeStateProcess = -1;

        /// <summary>Context LOAD told us which process is now running (AM#22).
        /// Only the detector uses it.</summary>
        public void NoteProcessSwitch(int process)
        {
            _currentProcess = process & (MaxProcesses - 1);
        }

        /// <summary>True when the live decode state was built by a DIFFERENT
        /// process than the one now running - i.e. a re-parse is about to reuse
        /// another process's Opcode / IsEnterInstruction / ORB cursor.</summary>
        public bool DecodeStateIsCrossProcess =>
            _decodeStateProcess >= 0 && _currentProcess >= 0
            && _decodeStateProcess != _currentProcess;

        /// <summary>The process that last ran a full Decode.</summary>
        public int DecodeStateProcess => _decodeStateProcess;

        /// <summary>The process the context load last named.</summary>
        public int CurrentProcess => _currentProcess;

        // ── The MACRO TRAIL: a ring of the last 256 decoded instruction start
        // addresses (P4/P5 diagnostic, 2026-08-19). When the machine stops on
        // an illegal instruction the only question that matters is HOW IT GOT
        // THERE - a byte that is plainly data means an earlier branch went
        // wrong, and the parked address alone cannot tell that apart from a
        // genuine unmapped opcode. Same lesson as the OracleRunner's CS-path
        // ring: cheap to keep, only formatted when something asks for it.
        // 256 deep because 64 reached back only as far as the last few
        // branches - not to the CALL that built the frame in question.
        // Not readonly: SetMacroTrailDepth reallocates these for a deep windowed
        // capture (2026-09-02).
        private uint[] _macroTrail = new uint[256];
        private uint[] _macroTrailB = new uint[256];
        // The decoded OPCODE of each trail entry (2026-09-02, Ronny: "extend
        // with more logging"): an address alone needs a disassembly to read;
        // with the opcode the trail reads as a program.
        private ushort[] _macroTrailOp = new ushort[256];
        // R and W1 at each decode (2026-09-02): the loader's `W1 =: R.5` at
        // 0xB001D663 zeroed a return address, and R/W1 there on BOTH lanes is the
        // comparison - the functional CPU's InstructionTrace records the same
        // two registers.
        private uint[] _macroTrailR = new uint[256];
        private uint[] _macroTrailW1 = new uint[256];
        private int _macroTrailCount;
        private bool _macroTrailFrozen;

        /// <summary>Freeze the macro trail once an instruction at this P has been
        /// decoded (the trail then holds the run-up to that instruction instead
        /// of the tail of the run). 0xFFFFFFFF = never. Diagnostic only.</summary>
        public uint MacroTrailFreezeAt = 0xFFFFFFFF;

        /// <summary>Freeze the macro trail once register W1 (X[0]) holds
        /// <see cref="MacroTrailFreezeOnW1Value"/> at a decode - the value-anchored
        /// twin of <see cref="MacroTrailFreezeAt"/>. A wrong ADDRESS (e.g. the
        /// LINKER's 0x3B45BD2 seg-0 data address) is a value, not a PC, so freezing
        /// on the value keeps the run-up to WHERE THE VALUE APPEARED instead of the
        /// tail of the run or a PC you would have had to know in advance. An enable
        /// flag (not a sentinel value) so ANY 32-bit value, 0xFFFFFFFF included, can
        /// be the target. Diagnostic only.</summary>
        public bool MacroTrailFreezeOnW1Enabled;

        /// <summary>The W1 value that freezes the trail when
        /// <see cref="MacroTrailFreezeOnW1Enabled"/> is set.</summary>
        public uint MacroTrailFreezeOnW1Value;

        /// <summary>Low bound of the macro-trail P window (2026-09-02): only
        /// instructions with P in [<see cref="MacroTrailWindowLow"/>,
        /// <see cref="MacroTrailWindowHigh"/>] are recorded. Combined with a deep
        /// trail (<see cref="SetMacroTrailDepth"/>) this keeps only the LOADER's
        /// own instructions across the whole run, not the swapper's - the swapper
        /// dominates an unwindowed ring 240:16. Low &gt; High = off.</summary>
        public uint MacroTrailWindowLow = 0xFFFFFFFF;

        /// <summary>High bound of the macro-trail P window (see <see cref="MacroTrailWindowLow"/>).</summary>
        public uint MacroTrailWindowHigh;

        /// <summary>Resizes the macro-trail ring (default 256). Clears it. For the
        /// windowed loader-only capture, a few thousand is enough - the loader runs
        /// far fewer of its own instructions than the swapper runs for it.</summary>
        /// <param name="depth">New ring depth (clamped to at least 1).</param>
        public void SetMacroTrailDepth(int depth)
        {
            int d = depth < 1 ? 1 : depth;
            _macroTrail = new uint[d];
            _macroTrailB = new uint[d];
            _macroTrailR = new uint[d];
            _macroTrailW1 = new uint[d];
            _macroTrailOp = new ushort[d];
            _macroTrailCount = 0;
            _macroTrailFrozen = false;
        }

        // ── USER TRAIL (diagnostic, off unless UserTrailProcess is set). The
        // macro trail above is a RING, so it can only ever show the last 256
        // instructions - which is the wrong end when the question is "what did
        // this program do from its FIRST instruction". cpu-stat's startup
        // routine asks SINTRAN for its stack-heap through MON 422B GSWSP
        // (0x080045BB, and the ND-PASCAL User's Guide records 400000B bytes as
        // the runtime's default request), and whether that call is reached and
        // what it answers decides where the process's B is supposed to come
        // from. So this keeps the FIRST entries instead of the last, and only
        // for one process, so the swapper's traffic stays out of it.
        /// <summary>Process number whose macro instructions are recorded from
        /// the START of the run in <see cref="UserTrail"/>; -1 = off.
        /// Diagnostic only - nothing in the engine reads it.</summary>
        public int UserTrailProcess = -1;

        private readonly System.Collections.Generic.List<string> _userTrail =
            new System.Collections.Generic.List<string>();

        /// <summary>The first macro instructions executed by
        /// <see cref="UserTrailProcess"/>, oldest first. Diagnostic only.</summary>
        public System.Collections.Generic.IReadOnlyList<string> UserTrail => _userTrail;

        /// <summary>
        /// Appends a note to <see cref="UserTrail"/> when the traced process is
        /// the one currently loaded, so the CPU can interleave P CHANGES with
        /// this trail's decodes. A decode line alone says where the machine
        /// went; only the P changes say WHICH MICROWORD sent it there.
        /// Diagnostic only.
        /// </summary>
        public void UserNote(string note)
        {
            if (UserTrailProcess >= 0 && _regs.Am[8] == (uint)UserTrailProcess
                && _userTrail.Count < 900)
            {
                _userTrail.Add(note);
            }
        }

        /// <summary>
        /// The last decoded macro instruction start addresses, oldest first
        /// (at most 256). Diagnostic only - nothing in the engine reads it.
        /// </summary>
        public uint[] MacroTrail()
        {
            return MacroTrail(out _);
        }

        /// <summary>
        /// The macro trail with the LOCAL BASE REGISTER B that was live at each
        /// decode. A return to a garbage address is a broken frame, and the
        /// frame is found through B - so the address alone cannot say whether B
        /// walked somewhere wrong or the cells at a correct B were clobbered.
        /// </summary>
        public uint[] MacroTrail(out uint[] baseRegisters)
        {
            return MacroTrail(out baseRegisters, out _);
        }

        /// <summary>
        /// The macro trail with the live B AND the decoded opcode of each entry
        /// (2026-09-02). The opcode is what makes the trail readable without a
        /// disassembly of the program, and it names the MON trampoline entries
        /// (a CALLG into segment 31) the same way.
        /// </summary>
        /// <param name="baseRegisters">B at each decode.</param>
        /// <param name="opcodes">The decoded opcode at each decode (0 when the
        /// decode did not get that far).</param>
        /// <returns>The instruction start addresses, oldest first.</returns>
        public uint[] MacroTrail(out uint[] baseRegisters, out ushort[] opcodes)
        {
            return MacroTrail(out baseRegisters, out opcodes, out _, out _);
        }

        /// <summary>The macro trail with B, opcode, R and W1 at each decode.</summary>
        /// <param name="baseRegisters">B at each decode.</param>
        /// <param name="opcodes">The decoded opcode at each decode.</param>
        /// <param name="recordRegisters">R at each decode.</param>
        /// <param name="w1">W1 (X#0) at each decode.</param>
        /// <returns>The instruction start addresses, oldest first.</returns>
        public uint[] MacroTrail(out uint[] baseRegisters, out ushort[] opcodes, out uint[] recordRegisters, out uint[] w1)
        {
            int n = _macroTrailCount < _macroTrail.Length ? _macroTrailCount : _macroTrail.Length;
            uint[] outp = new uint[n];
            baseRegisters = new uint[n];
            opcodes = new ushort[n];
            recordRegisters = new uint[n];
            w1 = new uint[n];
            int start = _macroTrailCount - n;
            for (int i = 0; i < n; i++)
            {
                int slot = (start + i) % _macroTrail.Length;
                outp[i] = _macroTrail[slot];
                baseRegisters[i] = _macroTrailB[slot];
                opcodes[i] = _macroTrailOp[slot];
                recordRegisters[i] = _macroTrailR[slot];
                w1[i] = _macroTrailW1[slot];
            }
            return outp;
        }

        /// <summary>Byte address of the next sequential instruction.</summary>
        public uint FallThrough;

        /// <summary>The decoded instruction's raw BYTE end (opcode + operand +
        /// trailing-displacement bytes) - unlike <see cref="FallThrough"/> it is
        /// never overridden by a BranchAtDecode target. Milestone 14 (item 83):
        /// the SPAREBIT exit's advance target.</summary>
        public uint ByteEnd;

        /// <summary>The opcode-map output: control-store entry address for the
        /// current instruction (what JMPMAP jumps to).</summary>
        public ushort MapEntry;

        /// <summary>Evidence grade of the map row that produced <see cref="MapEntry"/> -
        /// diagnostics for the oracle.</summary>
        public MapGrade MapRowGrade;

        /// <summary>Register number 1-4 from the opcode's low 2 bits (0 = the
        /// instruction has no register field).</summary>
        public byte RegisterNumber;

        /// <summary>TYP code (0=W 1=F 2=HW 3=BY) the OR-logic delivers for ORT.</summary>
        public byte OrTyp;

        /// <summary>The instruction's DESTINATION type (MapRow.DestTyp) - the ORD
        /// register routing for a delivering word with no TYP field of its own.
        /// Equal to <see cref="OrTyp"/> except on the type-conversion grid.</summary>
        public byte DestOrTyp;

        /// <summary>Diagnostic hook: every AM#n register write reports itself here
        /// (value, microword address, which route) when a test sets it. Null in
        /// normal operation - a single null check per write.</summary>
        public static System.Action<string>? RegisterWriteTrace;

        /// <summary>
        /// One decoded general operand (milestone 8 widened the prefetch from ONE
        /// general operand to a LIST - COMP2 has two, CALL/CALLG have a target +
        /// argument count + deferred argument operands).
        /// </summary>
        private struct DecodedOperand
        {
            /// <summary>Operand kind.</summary>
            public BOperandKind Kind;

            /// <summary>Register-mode operand: register number 1-4.</summary>
            public byte Reg;

            /// <summary>Constant-mode operand value (sign-extended per Table 13).
            /// For an 8-byte :D constant (address code 0xCC) this is the MOST
            /// word of the pair.</summary>
            public uint Constant;

            /// <summary>The LEAST word of an 8-byte :D constant (address code
            /// 0xCC). Stays 0 for every other constant width - which IS the
            /// Table-13 "32LZ" rule when a :W/:F constant feeds a D-typed
            /// instruction (32 least significant bits zero-filled).</summary>
            public uint ConstantLeast;

            /// <summary>Constant data-part size in BYTES (0 = short 6-bit,
            /// 1/2/4 = :B/:H/:W-or-:F, 8 = :D). Lets the D delivery paths tell
            /// the legal widths (:D NC, :W/:F 32LZ) from the unmodeled
            /// CDF-converting :S/:B/:H rows of ND-05.009.4 Table 13.</summary>
            public byte ConstWidth;

            /// <summary>Memory-mode operand: resolved effective byte address.</summary>
            public uint Address;

            /// <summary>
            /// True when this operand was FABRICATED by the garbage-re-present path and has no
            /// real address.
            /// </summary>
            /// <remarks>
            /// The fresh-start re-decode inside a just-completed instruction hands back a
            /// placeholder operand rather than throwing, because throwing there was measured to
            /// break LINKER-B01. The justification is that the dispatch never uses it - this flag
            /// makes that claim CHECKED instead of asserted, so if anything ever reads or writes
            /// through this operand it fails loudly and names the path. Plan item 3B.1.
            /// </remarks>
            public bool Fabricated;

            /// <summary>Byte address AFTER this operand's specifier bytes - the
            /// PRF,PCONT advance point (see <see cref="PcontStep"/>).</summary>
            public uint End;

            /// <summary>TYP code (0=W 1=F 2=HW 3=BY) this operand was DECODED
            /// with - the row's OR type everywhere except the RIOM shape
            /// (RowFlags.IoWordOperands: ops 1+3 decode as W per ND-05.009.4
            /// §16.23). Sets the ORB memory access width so it always matches
            /// the post-index scale the EA was computed with.</summary>
            public byte Typ;

            /// <summary>
            /// Milestone B3: this operand carried the ALT address-code prefix
            /// (0xC8 = 0310B, ND-05.009.4 §8.14 "Alternative addressing").
            /// Its FINAL data access - the decode-time EA probe, the ORB value
            /// read, the ORMEM / destination write - goes to the alternative
            /// addressing domain (CAD = ADOM), i.e. it translates exactly like
            /// an ALT-mode request through the milestone-6b machinery.
            /// Indirection-pointer cells are NOT affected: §8.14 "If the operand
            /// specifies indirect addressing, the indirect address is taken from
            /// the current addressing domain ... Only the last memory access
            /// which actually fetches the data goes to the alternative
            /// addressing domain."
            /// </summary>
            public bool Alt;

            /// <summary>
            /// BIT (BI) operands only (RowFlags.BitOperand): the bit number
            /// INSIDE the addressed byte, counted from the LSB - the value the
            /// BMR register receives, whose decoded mask is <c>1 &lt;&lt; n</c>.
            /// Post-indexed: <c>7 - (index &amp; 7)</c> (ND-05.009.4 p.133
            /// `bn = 7-REM(index/8)`; microcode `ALU,ANDCB A,XD,SARG(7) B,X#n
            /// D,BMR`). Not post-indexed: 0 - Table 11 "BIT: The rightmost bit
            /// of a byte, specified by the byte address". Stays 0 for every
            /// non-BI operand.
            /// </summary>
            public byte BitNumber;
        }

        // General operands (ORB delivery / ORMEM destination). _ops[0] keeps the
        // milestone-3b single-operand semantics (ORMEM, OperandDest, the public
        // OperandIsMemory/OperandAddress properties); ORB delivers operands IN
        // SEQUENCE (_orbCursor) - the two-operand entries (COMP2 000030B: entry
        // word ORB = first operand, continuation 001130B ORB = second) and the
        // CALL/CALLG operand chain (000317/000320 + 002343) are the pins.
        // 260 entries, not 4, because of POLY (RowFlags.PolyArgs): its operand list is
        // x + a DEGREE BYTE + (degree + 1) coefficients, and the degree is 0-255, so the
        // worst case is 258. The array is allocated once and every loop over it is bounded
        // by _opCount, so the extra entries cost memory and nothing else.
        private readonly DecodedOperand[] _ops = new DecodedOperand[260];
        private int _opCount;
        private int _orbCursor;

        // PRF,PCONT advance index (milestone 8): each PCONT moves P past one more
        // consumed operand - CALL's 000317+002341 PCONT pair leaves P after the
        // argument-count operand, which is what 002345 `A,P D,L` captures as the
        // return address / argument-list pointer (the L the ENTS writes to RETA).
        private int _pcontIndex;

        // The bare inline 4-byte address part of CALL (and ENTM/INIT - deferred):
        // read by the A,XD,DISP source of entry 000317B. NOT a general operand -
        // no address-code byte precedes it (ND-05.009.4 13.8 "direct operand in
        // the four bytes following the instruction code").
        private bool _hasInline;
        private uint _inlineValue;
        private uint _inlineEnd;

        // ----- The CALL argument walk (milestone 8). The CALL instruction's
        // argument operands are NOT consumed by the CALL microcode: 002344 clears
        // the prefetch and redirects it to the subroutine, and the ENTS microcode
        // walks the caller's argument list itself (002435 redirect -> the
        // PRF,FADC/LCDECR loop 002440/002455/002441 -> the PRF,PCONT last-arg
        // fetch 002442), writing each argument's EA into the frame. The list
        // therefore SURVIVES the CALL->ENTS instruction boundary - the microcode
        // equivalent of the functional CPU's PendingCallArgAddresses. -----
        private readonly DecodedOperand[] _walkOps = new DecodedOperand[16];
        private int _walkCount;
        private int _walkCursor;
        private bool _walkArmed;

        // ----- The MON-call ARGUMENT RE-PARSE (milestone 9). A CALL whose
        // target resolves through an INDIRECT capability (capability bit 15 -
        // the seg-31 monitor-call route) never reaches an ENTS: the target
        // fetch faults, the sorter routes through the I-walker's indirect arm
        // (012253B -> 002354B) into the MOCALL writer 010501B+, and THAT code
        // re-points the prefetch at the CALL's own operand area (010503B
        // `B,AM#36 D,DP PRF,CLEAR`; AM#36 = the argument-COUNT operand's
        // address, saved by CALL's 002341B) and RE-PARSES the arguments with
        // PRF,START / PCONT / the FADC loop 010514B-010526B, reading each
        // argument's EA back through A,XD,DLADDR and its VALUE through a
        // MEM,RD1 at EA1. The real 5018 re-reads the instruction stream; the
        // engine re-plays the surviving walk list instead (the same decode-time
        // collapse as the ENTS walk - INFERRED item 52's mechanism). The
        // trigger is exact: PRF,START at the recorded count-operand address
        // while a CALL's walk list is pending. -----
        private bool _reparsePending;               // a CallArgs decode recorded the anchor
        private bool _reparseOwnDispatchDue;        // the CALL's own JMPMAP has not run yet
        private uint _reparseAnchor;                // the count operand's start address (= AM#36)
        private uint _reparseCallB;                 // B at arm time; the target ENTER's frame push moves it (D6 gate)
        private uint _reparseArgsStart;             // after the count operand (= P for 0 args)
        private bool _reparseMode;                  // PRF,START matched the anchor
        private ushort _reparseEntry;               // the CALL's map output (milestone 10: the
                                                    // I-walk CALL restart re-dispatches it)
        private MapGrade _reparseGrade;
        private int _reparsePcontStage;             // 0 = pre-align, 1 = count pending, 2 = done

        /// <summary>
        /// One-shot: the NEXT PRF,PCONT is the re-dispatch preamble's alignment
        /// step and must consume nothing. Set only when the re-parse is armed
        /// from the I-walk CALL restart (011400B), because that route carries an
        /// EXTRA PCONT the MON-writer route does not:
        ///   011400B `PRF,START` -> 011401B `JMPMAP PRF,PCONT` -> the re-dispatched
        ///   CALL entry 000317B `... PRF,PCONT` -> 002341B `... PRF,PCONT`
        /// is THREE PCONTs before 002341B captures `A,P` into AM#36, while
        ///   010504B `PRF,START` -> 010505B `PRF,PCONT` -> 010506B `PRF,PCONT`
        /// is two. On a normal fresh start 011401B is neutralised by the
        /// <see cref="_freshStart"/> alignment rule, but arming a re-parse
        /// clears that flag ("never EOPed in place"), so without this one-shot
        /// the stage machine runs a step early and P is already at argsStart
        /// when 002341B reads it - making AM#36 the RETURN address instead of
        /// the count operand's address.
        /// <para>Measured 2026-08-20, cpu-stat: the entry CALL at 0x08000004
        /// faults, restarts through 011400B, and AM#36 comes out 0x0800000A
        /// instead of 0x08000009. The callee's own page then faults and
        /// 012337B `P := AM#36` lands back in the CALLER - so the whole Pascal
        /// startup routine at 0x0800453A (its MON 422B GSWSP stack-heap request
        /// included) is skipped and the program dies three instructions later
        /// on `w1 =: b.0xC` with B still 0.</para>
        /// </summary>
        private bool _reparseAlignPending;
        // Snapshot of the CALL's decode state (milestone 10): the faulted
        // TARGET decode WIPES _ops/_hasInline, but the restart re-executes the
        // CALL words (A,XD,DISP, the count ORB, COND,CONOP) against the
        // original operand list - so it is saved at the CallArgs decode and
        // restored when the re-parse triggers.
        private readonly DecodedOperand[] _reparseOps = new DecodedOperand[4];
        private int _reparseOpCount;
        private bool _reparseHasInline;
        private uint _reparseInlineValue;
        private uint _reparseInlineEnd;

        // ── PER-PROCESS re-parse state (2026-08-20).
        //
        // A CALL whose target page-faults STOPS the process with P on the
        // mid-instruction anchor - that is the microcode's design, not a defect
        // (011076B/012426B select AM#36 when AM#37 == 0, and 011243B reports it).
        // SINTRAN then switches to another process and comes back thousands of
        // ticks later, restarting at that anchor. Resuming there only works if
        // the CALL's decode state is still available: 011400B PRF,START at the
        // anchor would otherwise decode the argument-COUNT byte as an opcode.
        //
        // The fields above are GLOBAL, so the swapper's own CALLs destroy them
        // while cpu-stat is swapped out. Measured: cpu-stat stops at tick 3609338
        // and resumes at tick 3621127, ~12000 ticks of swapper in between.
        //
        // Tried and rejected: making the anchor a SET. At 8 slots the boot was
        // tick-for-tick identical; at 256 it changed timing but still failed -
        // the swapper arms too many. Size is the wrong axis. The state belongs to
        // the PROCESS, so it is saved and restored with the context switch
        // (010330B save / 010337B load, keyed by AM#10 resident / AM#22 target).
        private const int MaxProcesses = 16;
        private readonly bool[] _procPending = new bool[MaxProcesses];
        private readonly bool[] _procOwnDispatchDue = new bool[MaxProcesses];
        private readonly uint[] _procAnchor = new uint[MaxProcesses];
        private readonly uint[] _procCallB = new uint[MaxProcesses];
        private readonly uint[] _procArgsStart = new uint[MaxProcesses];
        private readonly ushort[] _procEntry = new ushort[MaxProcesses];
        private readonly MapGrade[] _procGrade = new MapGrade[MaxProcesses];
        private readonly DecodedOperand[] _procOps = new DecodedOperand[MaxProcesses * 4];
        private readonly int[] _procOpCount = new int[MaxProcesses];
        private readonly bool[] _procHasInline = new bool[MaxProcesses];
        private readonly uint[] _procInlineValue = new uint[MaxProcesses];
        private readonly uint[] _procInlineEnd = new uint[MaxProcesses];

        /// <summary>Context SAVE (010330B): park this process's pending CALL
        /// re-parse so another process cannot destroy it.</summary>
        public void SaveReparseState(int process)
        {
            int p = process & (MaxProcesses - 1);
            _procPending[p] = _reparsePending;
            _procOwnDispatchDue[p] = _reparseOwnDispatchDue;
            _procAnchor[p] = _reparseAnchor;
            _procCallB[p] = _reparseCallB;
            _procArgsStart[p] = _reparseArgsStart;
            _procEntry[p] = _reparseEntry;
            _procGrade[p] = _reparseGrade;
            for (int k = 0; k < 4; k++)
            {
                _procOps[(p * 4) + k] = _reparseOps[k];
            }
            _procOpCount[p] = _reparseOpCount;
            _procHasInline[p] = _reparseHasInline;
            _procInlineValue[p] = _reparseInlineValue;
            _procInlineEnd[p] = _reparseInlineEnd;
        }

        /// <summary>
        /// Context LOAD (010337B): drop every piece of live decode state, the
        /// way the hardware does.
        /// <para>MICROCODE-FACTS-C section 7 (PROVEN) on the 011370B-011401B
        /// tail that 23B/24B/25B/26B all run: <i>"011370B PRF,CLEAR - the
        /// prefetch queue is thrown away. Everything the decoder held from
        /// before the monitor call is gone."</i> Decode() establishes 49 pieces
        /// of state; the CALL re-parse arm of <see cref="Start"/> - the one path
        /// that returns WITHOUT decoding - establishes 27, so the rest used to
        /// survive into the next process.</para>
        /// <para>MEASURED before this reset, 14 times in one cpu-stat boot:
        /// <c>XPROC-DECODE re-parse at CS 11400B reuses decode state built by
        /// process 1 while process 2 runs: isEnter=False opcode=0B
        /// byteEnd=0x08008255 instrStart=0xF80000FF</c>. The tick of one of
        /// those, 4261048, is exactly the rollback that put P into segment 31
        /// and produced TRAP HANDLER MISSING - so this is not a theoretical
        /// leak, it is the same defect's family.</para>
        /// <para>The re-parse fields are NOT cleared here: they are the
        /// per-process CALL restart and RestoreReparseState loads them
        /// immediately after. Nor are the diagnostic trails.</para>
        /// </summary>
        public void ResetDecodeStateForProcessSwitch()
        {
            HasInstruction = false;
            BodyInFlight = false;
            FaultRestartStart = 0;
            InstructionStart = 0;
            PreviousInstructionStart = 0;
            ReparseResumeStart = 0;
            Opcode = 0;
            MapEntry = 0;
            MapRowGrade = default;
            RegisterNumber = 0;
            OrTyp = 0;
            FallThrough = 0;
            ByteEnd = 0;
            IsEnterInstruction = false;
            StoreShape = false;
            OperandDest = false;

            _decodeFault = false;
            _freshStart = false;
            _opCount = 0;
            _orbCursor = 0;
            _pcontIndex = 0;
            _hasInline = false;
            _inlineValue = 0;
            _inlineEnd = 0;
            _walkCount = 0;
            _walkCursor = 0;
            _walkArmed = false;
            _destFirst = false;
            _registerFieldOrd = false;
            _tableOperandLast = false;
            _probeAddressOnly = false;
            _doublePair = false;
            _orbHalfDone = false;
            _doubleXbl = false;
            _ordPairIndex = 0;
            _storePairDelivered = 0;                    // Dn =: ORB deliveries (most, then least)
            _probeWrite = false;
            _swapShape = false;
            _bitOperand = false;
            _branchTarget = 0;
            _branchArmed = false;
            _branchTake = false;
            _datopWalkOverride = null;
            _datopPresented = 0;
            _datopMemIndex = -1;
            _lastDispatchStart = 0xFFFFFFFFu;
            _lastDispatchEnd = 0xFFFFFFFFu;
            _decodeStateProcess = -1;               // detector: no owner now
        }

        /// <summary>Context LOAD (010337B): bring back the CALL re-parse this
        /// process was stopped in the middle of, so a PRF,START at its anchor
        /// re-parses instead of decoding an operand byte as an opcode.</summary>
        public void RestoreReparseState(int process)
        {
            int p = process & (MaxProcesses - 1);
            NotePending($"RestoreReparseState(proc {p})", _procPending[p]);
            _reparsePending = _procPending[p];
            _reparseOwnDispatchDue = _procOwnDispatchDue[p];
            _reparseAnchor = _procAnchor[p];
            _reparseCallB = _procCallB[p];
            _reparseArgsStart = _procArgsStart[p];
            _reparseEntry = _procEntry[p];
            _reparseGrade = _procGrade[p];
            for (int k = 0; k < 4; k++)
            {
                _reparseOps[k] = _procOps[(p * 4) + k];
            }
            _reparseOpCount = _procOpCount[p];
            _reparseHasInline = _procHasInline[p];
            _reparseInlineValue = _procInlineValue[p];
            _reparseInlineEnd = _procInlineEnd[p];
        }

        /// <summary>
        /// COND,DATOP ("DATA OPERAND", code 7B): true when the operand the
        /// OR-logic has PRESENTED is a data-MEMORY operand.
        /// <para>"Presented" means the last operand handed over by an ORB
        /// delivery or by an address consume (<see cref="ConsumeEa1Read"/>),
        /// and BEFORE anything has been presented it is operand 1 - which is
        /// exactly what the old decode-time latch reported, so every
        /// single-operand user (the LADDR family 000442B-000450B, the stores,
        /// the operand-class arms) is unchanged. The condition is evaluated
        /// AFTER the testing word's own operand read (see CpuND500UC.Tick), so
        /// a word that presents an operand and tests its class in the same
        /// microinstruction sees its own delivery.</para>
        /// <para>Pinned by four executed paths that no single simpler rule
        /// satisfies: 000141B (BI STZ - ORB + conditional ALU in one word,
        /// needs its own delivery), 001426B (BI SET1's body - no delivery, the
        /// class must persist), 003215B (BMOVE - the constant source reads
        /// false) and 003260B (BMOVE's fill arm - its own B,EA2 consume of the
        /// destination must read true, or a legal block fill traps as ILLEGAL
        /// OPERAND SPECIFIER).</para>
        /// <para>Cross-checked with the peer ND-5000 B30 track
        /// (docs\ANSWERS-FROM-PEER-ND5000-2026-08-19.md): there the class is
        /// per-operand too, and BMOVE's illegal-operand trap gates on the
        /// DESTINATION's class, never the source's - a constant source is a
        /// legal fill (ND-05.009.4 ch.15.1).</para>
        /// <para>The CALL-argument walk keeps driving the flag directly
        /// (<see cref="ConsumeWalkOperand"/>) - the walk list is a separate
        /// stream from the ORB cursor.</para>
        /// </summary>
        public bool DatopFlag
        {
            get => Board.Active ? Board.OperandInMemory : _datopWalkOverride
                   ?? (_opCount > 0
                       && _ops[_datopPresented < _opCount ? _datopPresented : _opCount - 1].Kind == BOperandKind.Memory);
            set => _datopWalkOverride = value;
        }

        private bool? _datopWalkOverride;
        private int _datopPresented;

        // D BMOVE const-count fix (PART 1, DATOP class only): the index of a MEMORY
        // operand consumed as an ADDRESS this instruction (003275B `B,EA1` latches
        // the destination). While this is set, a PRF,PCONT that would step DATOP onto
        // a NON-memory operand (003276B's inline constant count) keeps DATOP on the
        // destination instead, so 003277B's delayed dest-test sees memory (the true
        // destination class) and does not fall into 003022B = ILLEGAL OPERAND
        // SPECIFIER. Verified from CONT-STORE-10611.LISTING: 003303B tests PDONE (not
        // the count's class), so const and mem-count take the SAME copy arm - the only
        // const-vs-mem divergence is this trap gate. W-form is untouched: its
        // destination is consumed AFTER its PCONT, so this stays -1 there. Reset to -1
        // each instruction start.
        private int _datopMemIndex = -1;


        /// <summary>
        /// COND,ENTER ("NEXT MACRO INSTR IS ENTER", code 1B): the decoded
        /// instruction is an ENTER-type entry point (map-row flag). CALL tests it
        /// at 002346B after restarting the prefetch at the target (002345B) and
        /// takes the ISE trap arm (002350/002351 -&gt; 002353) otherwise - the
        /// microcode side of the functional CALL's entry-opcode validation.
        /// </summary>
        public bool IsEnterInstruction;

        /// <summary>
        /// COND,CONOP ("CONSTANT OPERAND", code 13B): the next ORB-deliverable
        /// operand is a constant. CALL/CALLG select it at the entry word and test
        /// it at 002343B - the argument COUNT must be a constant (else the S2
        /// bit 2 trap arm 002352B).
        /// </summary>
        // ── CONOP NAMES THE PRESENTED OPERAND, AND ONLY THE POLY IDIOM DIFFERS (2026-09-21).
        // The engine advances _orbCursor on each ORB READ, while the hardware advances the
        // presented operand on PRF,PCONT. That only matters where a word does an ORB WITHOUT
        // a PCONT and the test comes afterwards - and in all 8192 words that is exactly the
        // two POLY entries:
        //   000317/ ... SET COND,CONOP JMP 002341 PRF,PCONT          (CALL, has PCONT)
        //   000320/ ... ORB SET COND,CONOP JMP 002342 PRF,PCONT      (CALLG, has PCONT)
        //   002027/ ... D,LC ORB TYP,BY SET COND,CONOP               (F POLY, NO PCONT)
        //   002051/ ... D,LC ORB TYP,BY SET COND,CONOP               (D POLY, NO PCONT)
        // For the two CALL words the cursor and the presented operand agree, so they are
        // untouched. For POLY the ORB has just consumed the DEGREE and 002030B asks whether
        // THAT operand is a constant - it must be, or the degree would have to be read from
        // memory, and the microcode sends a non-constant degree to 002352B instead. Reading
        // _orbCursor there asked about the first COEFFICIENT, which is normally a memory
        // operand, so every POLY took the illegal-operand arm (measured: the path ran
        // 244 -> 2027 -> 2030 -> 2352).
        public bool NextOperandIsConstant => Board.Active ? Board.OperandIsConstant : _polyArgs
            ? _orbCursor >= 1 && _orbCursor - 1 < _opCount && _ops[_orbCursor - 1].Kind == BOperandKind.Constant
            : _orbCursor < _opCount && _ops[_orbCursor].Kind == BOperandKind.Constant;

        // PRF,START/EOP handshake (milestone 8): a freshly STARTED instruction
        // that has not been dispatched yet is COMPLETED IN PLACE by PRF,EOP -
        // the RET tail does PRF,START (002546B) and then `JMPMAP PRF,EOP`
        // (002221B), and the dispatched instruction must be the one AT the
        // return address, not the one after it. A JMPMAP dispatch clears the
        // flag (MarkDispatched), after which EOP advances normally - the
        // canonical `JMPMAP PRF,EOP` terminator shape.
        private bool _freshStart;

        private readonly System.Collections.Generic.List<string> _reparseLog = new System.Collections.Generic.List<string>();

        /// <summary>Every entry into the CALL re-parse, with the anchor - a ring,
        /// diagnostic only.</summary>
        public System.Collections.Generic.IReadOnlyList<string> ReparseLog => _reparseLog;

        /// <summary>
        /// Low bound of a P-window that pins the re-parse log to one code region
        /// (2026-09-02). When set (<see cref="ReparseLogWindowLow"/> &lt;=
        /// <see cref="ReparseLogWindowHigh"/>), only re-parses whose anchor falls
        /// in the window are recorded, and the 32-entry ring cap is dropped so
        /// nothing in the window is evicted. The default (low &gt; high) keeps the
        /// old whole-run ring. Needed because the loader's re-parse at
        /// 0xB001DD6F is otherwise evicted by the swapper re-parses the crash's
        /// trap handler triggers afterwards.
        /// </summary>
        public uint ReparseLogWindowLow = 0xFFFFFFFF;

        /// <summary>High bound of the re-parse-log P-window (see <see cref="ReparseLogWindowLow"/>).</summary>
        public uint ReparseLogWindowHigh;

        // ── WHO MOVES _reparsePending (2026-08-23) ───────────────────────────
        // cpu-stat dies with "pending=False mode=False" on the THIRD arrival at a
        // CALL anchor: the first two restarts re-parse correctly (L = argsStart both
        // times, ticks 4240815 / 4240987) and the third decodes the argument-count
        // byte as an opcode. Two guesses at WHY have already been wrong - "L is one
        // byte short" (refuted: L is right every time) and "the re-parse dispatch
        // retires the anchor" (a no-op: Start only enters the re-parse block when
        // pending is ALREADY true, so it cannot explain pending being false). So
        // stop guessing and record every transition with its site and tick.
        // A RING keeping the LAST entries - the flag moves constantly during the
        // swapper boot, while the failure is at tick ~4.24M.
        private readonly System.Collections.Generic.List<string> _pendingTrail = new System.Collections.Generic.List<string>();

        /// <summary>Every change of the CALL re-parse pending flag: site, value, anchor, tick.</summary>
        public System.Collections.Generic.IReadOnlyList<string> PendingTrail => _pendingTrail;

        /// <summary>Set by the engine at the first illegal dispatch so the ring stops on the failure.</summary>
        public bool PendingTrailFrozen;

        private void NotePending(string site, bool value)
        {
            if (PendingTrailFrozen)
            {
                return;
            }
            if (_pendingTrail.Count >= 48)
            {
                _pendingTrail.RemoveAt(0);
            }
            _pendingTrail.Add(
                $"{site}: pending {_reparsePending} -> {value} anchor=0x{_reparseAnchor:X8} "
                + $"P=0x{_regs.P:X8} tick={_engine.TickCount}");
        }

        /// <summary>
        /// True when the current instruction is a STORE shape (the map row's
        /// StoreShape): the general operand is the DESTINATION - ORB then delivers
        /// the source REGISTER, ORD delivers nothing, and the ORMEM memory request
        /// targets the operand (see <see cref="MapRow.StoreShape"/>).
        /// </summary>
        public bool StoreShape;

        /// <summary>
        /// True when the current instruction's general operand RECEIVES the
        /// computed result (STZ/SET1/INCR/DECR - the map row's OperandDest):
        /// ORB still reads the operand as a source, ORD writes the operand
        /// register when the operand is register-mode (and nothing otherwise -
        /// the ORMEM write covers memory operands), and the ORMEM request
        /// targets the operand (see <see cref="MapRow.OperandDest"/>).
        /// </summary>
        public bool OperandDest;

        /// <summary>True when the decoded FIRST general operand is a memory operand
        /// (its effective address is <see cref="OperandAddress"/>). The single-
        /// operand shapes (ORMEM, OperandDest) all work on operand 0.</summary>
        public bool OperandIsMemory => _opCount > 0 && _ops[0].Kind == BOperandKind.Memory;

        /// <summary>True when the decoded first general operand is register-mode
        /// (0xD0-0xD3; register number in <see cref="OperandRegisterNumber"/>).</summary>
        public bool OperandIsRegister => _opCount > 0 && _ops[0].Kind == BOperandKind.Register;

        /// <summary>The first memory operand's resolved effective BYTE address (valid
        /// when <see cref="OperandIsMemory"/>).
        /// <para>CORRECTED 2026-09-28 (plan item 3D.7). This used to say the address is used as a
        /// PHYSICAL address with "no MMU (documented simplification)". That was true at milestone 3b
        /// and has not been since milestone 6: operand accesses go through
        /// <c>ChannelRead</c>/<c>ChannelWrite</c> on <c>_regs.Dmm</c>, so this is a LOGICAL address
        /// that the data channel translates, faults and locks on.</para></summary>
        public uint OperandAddress => OperandAddressChecked(in _ops[0], "OperandAddress");

        /// <summary>
        /// How many placeholder operands the garbage-re-present path has handed back.
        /// </summary>
        /// <remarks>
        /// Plan item 3B.1. Non-zero is expected on a run that hits the fresh-start re-decode (it is
        /// what keeps LINKER-B01 alive); what must never happen is an ACCESS through one, which
        /// <see cref="OperandAddressChecked"/> turns into a throw.
        /// </remarks>
        public int FabricatedOperandCount => _fabricatedOperands;

        /// <summary>
        /// Returns an operand's effective address, refusing a fabricated placeholder.
        /// </summary>
        /// <remarks>
        /// The garbage-re-present path hands back <c>Memory @ B</c> so the decode does not throw,
        /// which is measured to be necessary. Its justification is that nothing ever uses the
        /// operand - so using one is a defect, and looks exactly like an ordinary frame-base access
        /// if it is allowed through. Plan item 3B.1.
        /// </remarks>
        /// <param name="op">
        /// The operand whose address is wanted.
        /// </param>
        /// <param name="what">
        /// The consuming path, for the message.
        /// </param>
        /// <returns>
        /// The operand's effective byte address.
        /// </returns>
        /// <exception cref="NotImplementedException">
        /// When the operand was fabricated by the re-present path.
        /// </exception>
        private uint OperandAddressChecked(in DecodedOperand op, string what)
        {
            if (op.Fabricated)
            {
                throw new NotImplementedException(
                    $"{what} used a FABRICATED operand. The fresh-start re-decode inside a "
                    + "just-completed instruction hands back a placeholder (Memory @ B) on the "
                    + "stated ground that the dispatch never uses it - this access proves it does, "
                    + "so the placeholder has been silently reading or writing at the frame base. "
                    + "Plan item 3B.1; the gating range test is a heuristic (3B.6).");
            }
            return op.Address;
        }

        /// <summary>
        /// Placeholder operands handed back across EVERY <see cref="Prefetch500"/> instance.
        /// </summary>
        /// <remarks>
        /// A per-instance count cannot answer "is the re-present path reached at all by a test run",
        /// because the golden sweep builds a fresh CPU per vector and discards it. Without that
        /// answer the guard in <see cref="OperandAddressChecked"/> would be an instrument with no
        /// caller - green because nothing exercises it rather than because nothing misuses it.
        /// Diagnostic only.
        /// </remarks>
        public static int FabricatedOperandCountAllInstances => _fabricatedOperandsAllInstances;

        /// <summary>Clears the cross-instance placeholder-operand count.</summary>
        public static void ResetFabricatedOperandCountAllInstances()
        {
            System.Threading.Interlocked.Exchange(ref _fabricatedOperandsAllInstances, 0);
        }

        private static int _fabricatedOperandsAllInstances;

        private int _fabricatedOperands;

        /// <summary>The first register-mode operand's register number 1-4.</summary>
        public byte OperandRegisterNumber => _ops[0].Reg;

        // Milestone 10: the OperandDest DESTINATION INDEX. STZ/SET1/INCR/DECR
        // are single-operand (dest = op 0); MOVE is `<src> MOVE <dest>` - two
        // operands with the LAST one receiving the result (entry 000020B
        // scratches the ORB source, continuation 001121B ORD+ORMEM-writes it
        // to the second operand). The write-probe at decode follows the same
        // rule (only the DEST operand probes as a write).
        private int DestIndex => OperandDest && _opCount > 1 && !_destFirst ? _opCount - 1 : 0;

        // Milestone 10: RowFlags.DestFirstOperand - PUTBI/SETBI/CLEBI write
        // their FIRST operand (the field), the second is the bit number.
        private bool _destFirst;

        // Milestone 13: RowFlags.RegisterFieldDest - ORD delivers the
        // register FIELD (Rn), not the destination operand's register (UDIV's
        // remainder home; see the flag's remarks in DispatchMap500).
        private bool _registerFieldOrd;
        private bool _tableOperandLast;
        private bool _probeAddressOnly;

        // Milestone 14: RowFlags.DoublePair (D DIV3) - each memory/register
        // D operand delivers on ORB in TWO steps (most, then least at EA+4 /
        // AL#m); _orbHalfDone tracks the half-delivered state. See the flag's
        // remarks in DispatchMap500 (INFERRED item 84).
        private bool _doublePair;
        private bool _orbHalfDone;

        // Milestone 19: RowFlags.DoubleXbl (D MULAD/LOOPI/LOOPD - the XBL
        // entry shape): decode-time EA1 latch, MOST-ONLY ORB delivery with
        // the least half on the XBL latch, inhibit-gated EA advance, and the
        // ordered most/least ORD half writes (_ordPairIndex). See the flag's
        // remarks in DispatchMap500 (INFERRED items 95-99).
        private bool _doubleXbl;
        private int _ordPairIndex;

        // Per-operand write-probe flag for the CURRENT DecodeGeneralOperand
        // call (set by the Decode loop - see DestIndex).
        private bool _probeWrite;

        // The SWAP shape (RowFlags.SwapOperands): BOTH general operands are
        // destinations and the two EA latches must hold one each. See the
        // _swapShape arms in ReadOperandB / Decode / ExecuteSwapWrite.
        private bool _swapShape;

        // The BIT (BI) operand class (P4 - RowFlags.BitOperand): this
        // instruction's general operands are single bits, so post-indexing
        // scales by 1/8 and the bit number goes to BMR. See the flag's remarks
        // in DispatchMap500 for the manual + microcode evidence.
        private bool _bitOperand;

        // The POLY shape (RowFlags.PolyArgs): this instruction's operand list has a
        // run-time length taken from the degree operand, and its PRF,FADC steps are
        // satisfied by the ordinary ORB cursor. See FetchArgOperand and the Decode arm.
        private bool _polyArgs;

        // Conditional branch state: target armed by PRF,CEOPT/CEOPF, consumed by
        // PRF,EOP.
        private uint _branchTarget;
        private bool _branchArmed;
        private bool _branchTake;

        /// <summary>True while the decoded instruction carries the D-twin
        /// XBL-entry shape (RowFlags.DoubleXbl, milestone 19) - the engine's
        /// ORD/AD pair routing consults it (see the flag remarks).</summary>
        public bool DoubleXblShape => HasInstruction && _doubleXbl;

        /// <summary>True while the decoded instruction carries the DoublePair
        /// shape (RowFlags.DoublePair - D operands as 64-bit pairs). A1
        /// 2026-09-02: the D EXP/ALOG family delivers its result with ONE
        /// <c>ORD ... EX,MUL DOUBLE XRES</c> word (006364B), so the engine's
        /// ORD pair routing consults this as well as <see cref="DoubleXblShape"/>.</summary>
        public bool DoublePairShape => HasInstruction && _doublePair;

        /// <summary>Count of instructions completed (EOP/CEOP advances) - trace diagnostics.</summary>
        public long InstructionsCompleted;

        /// <summary>PRF,EOP strobes taken on a CLEARED prefetch (counted no-ops
        /// - the RETT tail's 012020B; milestone 18).</summary>
        public long EopOnClearedPrefetch;

        /// <summary>Creates the prefetch over the register file.</summary>
        /// <param name="regs">The engine's registers (P is maintained here; the
        /// macro registers I1-I4 = X#0-3 are read/written by the OR paths).</param>
        /// <param name="engine">The owning engine - supplies the translated
        /// instruction/data channels (milestone 6).</param>
        public Prefetch500(Registers regs, CpuND500UC engine)
        {
            _regs = regs;
            _engine = engine;
            Board = new PrefetchBoard.PrefetchConnection(regs, engine);
        }

        /// <summary>
        /// The new fetch unit. When its Active is true the instruction being executed is its,
        /// and every OR-selected read and write below goes there.
        /// </summary>
        public PrefetchBoard.PrefetchConnection Board { get; }

        /// <summary>
        /// PRF,CLEAR: clear the prefetch. The map output becomes invalid; a JMPMAP
        /// before the next PRF,START throws.
        /// </summary>
        public void Clear()
        {
            Board.Cleared();
            // ── Milestone 14 REVISION of the milestone-12 item-78 model:
            // PRF,CLEAR does NOT move P. The milestone-12 reading (CLEAR
            // resyncs P to the ORB-consumption boundary) explained the
            // ZPGU/ZWIP exit (`A,P D,DP -> PRF,START 2327B` with a plain P)
            // but left CPGU/CWIP - and the F/D float exits 002253B/002270B -
            // unable to advance at all (no mid-body CLEAR, no PCONT, no
            // explicit +2), which is the TICK-MODEL item-78 anomaly. The
            // listing resolves it at the SHARED exit terminator instead:
            // 002327B `PRF,START` re-decodes at DP = P = the JUST-COMPLETED
            // instruction's start, and 002325B `SPAREBIT JMPMAP PRF,EOP`
            // carries the SPAREBIT (bit 142) that its in-place twin 002221B
            // (the RET tail's dispatcher) does NOT - the EOP advances PAST
            // the re-decoded instruction (see EndOfOperation). With that,
            // a CLEAR-time P advance would make the SPAREBIT exit SKIP the
            // ZPGU successor - the two models are mutually exclusive, and
            // only the SPAREBIT one covers all four exit users. The
            // 0-operand system ops (pctsb/dctsb/dmon... 007530B/010544B)
            // still add their 2-byte opcode length explicitly and leave via
            // the NON-sparebit 2220B/2221B pair - consistent: P stays at the
            // instruction start throughout execution. INFERRED item 83
            // (replacing the retired item-78 resync), pinned by the page-op
            // sequence tests + the CPGU/CWIP completion tests.
            HasInstruction = false;
            _branchArmed = false;
            _walkArmed = false;
            // Milestone 9: PRF,CLEAR ends a re-parse but NOT the pending
            // anchor - the MON writer clears right before its re-parse START
            // (010503B), and the walk list itself survives like it does for
            // the ENTS boundary.
            _reparseMode = false;
        }

        /// <summary>
        /// PRF,START: start the prefetch at the DP register. Milestone 8 moved the
        /// fetch-address source from P to DP (updating INFERRED item 13): the RET
        /// tail (002545B <c>DP := L, PRF,CLEAR</c> -&gt; 002546B <c>PRF,START</c>)
        /// and the CALL redirect (002344B <c>DP := target, PRF,CLEAR</c> -&gt;
        /// 002345B <c>PRF,START</c>) load ONLY DP, never P - and the dispatch
        /// preamble (011377 <c>DP := P</c>, 011400 <c>PRF,START</c>) copies P into
        /// DP first, so every previously executed path is unchanged.
        /// </summary>
        public void Start(int csAddress)
        {
            // Milestone 9: the MON-call writer's argument RE-PARSE (010504B
            // PRF,START with DP = the CALL's count-operand address, see the
            // reparse fields). Do NOT run a normal instruction decode - the
            // count byte is an OPERAND, not an opcode (decoding it would fake
            // an instruction and could probe bogus operand EAs). The pseudo
            // "instruction" is the CALL's own operand area; PCONT/FADC then
            // re-play the surviving walk list.
            LastStartDp = _regs.Dp;

            // ── PRF,START SEQUENCE RING (2026-08-22). The illegal-entry snapshot
            // says WHAT the bad state was (P mid-instruction, pending=False) but
            // not HOW it got there, and that is an ORDERING question: which
            // dispatch retired the anchor before this restart ran.
            //
            // A mid-instruction P is NORMAL during a CALL - 002341B saves "P at
            // that word = the COUNT OPERAND'S ADDRESS" into AM#36 - and the
            // restart preamble 011377B copies P into DP UNCONDITIONALLY. So every
            // restart taken while P sits on a count operand decodes that byte
            // unless the re-parse catches it. Recording every PRF,START with the
            // state that decides the branch, plus the tick, lines this up against
            // the illegal-entry trail (which carries the same tick).
            // FILTERED, not a prefix and not a ring. The first attempt logged the
            // first 400 starts and filled at tick 202744, while the two illegal
            // dispatches happen at 4240857 and 4299125 - near the END of a ~4.3M
            // tick run. A plain ring would have the opposite failure for hit 1.
            //
            // The only starts that can matter are the ones that LAND ON THE
            // ANCHOR: those either take the re-parse (pending) or fall through to
            // a decode of the count byte (retired). Filtering on DP == anchor
            // catches both arms and nothing else, so the log stays short and
            // covers the whole run.
            // ONLY THE FAILING ARM. A start that lands on the anchor is not
            // rare over a whole run (8 in the first 204k ticks, hundreds over
            // 4.3M - a 200 cap filled long before the failures at 4.24M). The
            // start that lands on the anchor with the anchor ALREADY RETIRED
            // is the failure itself, and there are exactly two per boot.
            if (_regs.Dp == _reparseAnchor && !_reparsePending && _startLog.Count < 64)
            {
                _startLog.Add(
                    $"START-ON-ANCHOR CS {Convert.ToString(csAddress, 8)}B DP=0x{_regs.Dp:X8} P=0x{_regs.P:X8} "
                    + $"pending={_reparsePending} ownDue={_reparseOwnDispatchDue} anchor=0x{_reparseAnchor:X8} "
                    + $"walk={_walkCount} match={(_reparsePending && _regs.Dp == _reparseAnchor)} tick={_engine.TickCount}"
                    + $" || lastRetire[{_lastRetire}]");
            }

            // ── D6 double-ENTS gate: once the CALL's target ENTER has pushed its
            // frame, B has advanced past its arm-time value. A re-parse landing on
            // the anchor now is the SPURIOUS callee-page re-dispatch - the
            // microcode's AM#37 latch already read -1 ("call over"), but running
            // the CALL entry again re-runs 002346B (AM#37 := 0) and re-enters the
            // ENTER, double-pushing the frame (measured: B 0x2748 -> 0x27BC ->
            // 0x2820). The legitimate target-page-mapping re-parses of the FIRST
            // entry all run with B unchanged (frame not yet pushed). Retire the
            // stale anchor instead of re-dispatching.
            if (_reparsePending && _regs.Dp == _reparseAnchor && _regs.B != _reparseCallB)
            {
                _reparsePending = false;
            }
            if (_reparsePending && _regs.Dp == _reparseAnchor)
            {
                // ── Milestone 10 upgrade: the re-parse serves TWO carved
                // paths. (a) The MOCALL writer (010503B/010504B) navigates the
                // argument list manually - milestone 9. (b) The I-walk's
                // CALL-pending restart (012335B-012340B: `DP := AM#36` +
                // AD,NPC/AD,PC, then 011370B): after an instruction-side TSB
                // walk with AM#37 == 0 the microcode restarts the prefetch at
                // the CALL's count operand and the 011401B JMPMAP re-dispatches
                // the STALE MAP OUTPUT - the CALL's own entry - so the whole
                // CALL redirect re-executes against the now-mapped page. The
                // engine therefore RESTORES the CALL's map output (recorded at
                // the CallArgs decode), clears the decode fault (the JMPMAP
                // must dispatch, not stall) and re-arms the anchor for a
                // second fault. The operand list, inline part and walk list
                // all survive; the ORB cursor parks on the COUNT operand.
                // INFERRED single mechanism; pinned by the MON milestone tests
                // (unchanged results) + the swapper's CALL into an unmapped
                // PSEG page. NOTE: only the CALL shape restarts this way -
                // CALLG's target operand precedes the anchor and could not be
                // re-read from there (flagged, unexercised). ──
                // When a P-window is armed, keep EVERY re-parse whose anchor is in
                // the window (no eviction); otherwise fall back to the 32-ring.
                bool reparseWindowed = ReparseLogWindowLow <= ReparseLogWindowHigh;
                bool reparseInWindow = !reparseWindowed
                    || (_reparseAnchor >= ReparseLogWindowLow && _reparseAnchor <= ReparseLogWindowHigh);
                if (reparseInWindow)
                {
                    if (!reparseWindowed && _reparseLog.Count >= 32)
                    {
                        _reparseLog.RemoveAt(0);
                    }
                    _reparseLog.Add($"RE-PARSE entered at CS {Convert.ToString(csAddress, 8)}B: "
                        + $"DP=anchor=0x{_reparseAnchor:X8} argsStart=0x{_reparseArgsStart:X8} P was 0x{_regs.P:X8} "
                        + $"walk={_walkCursor}/{_walkCount} entry={Convert.ToString(_reparseEntry, 8)}B tick={_engine.TickCount}");
                }
                if (DecodeStateIsCrossProcess)
                {
                    _engine.LoadLogEvent(
                        $"XPROC-DECODE re-parse at CS {Convert.ToString(csAddress, 8)}B reuses decode state"
                        + $" built by process {_decodeStateProcess} while process {_currentProcess} runs:"
                        + $" isEnter={IsEnterInstruction} opcode={Convert.ToString(Opcode, 8)}B"
                        + $" byteEnd=0x{ByteEnd:X8} instrStart=0x{InstructionStart:X8}"
                        + $" anchor=0x{_reparseAnchor:X8}");
                }
                Board.Release();                    // the re-parsed CALL is on this unit
                _reparseMode = true;
                _reparsePcontStage = 0;
                // 011400B = 0o11400 = 0x1300 is the I-walk CALL restart, whose
                // 011401B `JMPMAP PRF,PCONT` is a dispatch-alignment step. The
                // MON writer's route (010504B) has no such preamble PCONT and
                // must keep consuming from stage 0. See _reparseAlignPending.
                _reparseAlignPending = csAddress == 0x1300;
                _walkCursor = 0;
                _walkArmed = false;
                _branchArmed = false;
                _freshStart = false;                // never EOPed in place
                HasInstruction = true;
                BodyInFlight = true;
                _decodeFault = false;               // the re-dispatch must not stall
                MapEntry = _reparseEntry;           // the CALL's own entry (stale map output)
                MapRowGrade = _reparseGrade;
                // Restore the CALL's decode state (the faulted target decode
                // wiped it - see the snapshot fields).
                for (int k = 0; k < _reparseOpCount; k++)
                {
                    _ops[k] = _reparseOps[k];
                }
                _opCount = _reparseOpCount;
                _hasInline = _reparseHasInline;
                _inlineValue = _reparseInlineValue;
                _inlineEnd = _reparseInlineEnd;

                // ── REBUILD THE ARGUMENT WALK LIST (2026-08-23) ──────────────
                // The CALL's argument decode runs at CALL time and BAILS ON A
                // PAGE FAULT: `for (k = 0; k < n && ... && !_decodeFault; k++)`.
                // A CALL whose callee page is absent is exactly the case that
                // gets here, so the snapshot we are restoring is TRUNCATED.
                // MEASURED: the CALL at 0x08004219 has count byte 05 at
                // 0x0800421E - five arguments, C5 14 / C5 18 / C5 1C / C5 20 /
                // F4 00 - and the engine carried walk=0/4. Four of five.
                //
                // That truncation is the whole failure. With the anchor retired
                // early, the short decode leaves P on the F4 operand byte and it
                // is decoded as an opcode -> 453B illegal stub. With the retire
                // removed, ENTS's 002440B `PRF,FADC` asks for argument 5, the
                // list holds 4, FetchArgOperand throws, and NDBusND500IF parks
                // the engine (Mpc=2440B) which SINTRAN reports as a timeout.
                //
                // The real 5018 does not keep a list at all - the ENTS loop
                // RE-READS each argument from the instruction stream, so a fault
                // there simply pages in and retries. The restart is precisely
                // when that re-read must happen, and the page is present now, so
                // decode the arguments again from argsStart rather than
                // replaying a list built while the page was missing.
                if (_reparseOpCount > 0
                    && _reparseOps[_reparseOpCount - 1].Kind == BOperandKind.Constant)
                {
                    int argCount = (int)(_reparseOps[_reparseOpCount - 1].Constant & 0xFF);
                    uint argAt = _reparseArgsStart;
                    _walkCount = 0;
                    for (int k = 0; k < argCount && k < _walkOps.Length && !_decodeFault; k++)
                    {
                        argAt = DecodeGeneralOperand(argAt, csAddress, 0 /* TYP,W */,
                            out _walkOps[k], isCallArgument: true);
                        _walkOps[k].End = argAt;
                        _walkCount = k + 1;
                    }
                    // A fault here must not stall the re-dispatch (same rule as
                    // the _decodeFault clear above): whatever was readable is
                    // armed, and a still-absent page faults again on its own.
                    _decodeFault = false;
                }

                RegisterNumber = 0;                 // the CALL shape carries no register field
                StoreShape = false;
                OperandDest = false;
                _destFirst = false;
                _registerFieldOrd = false;
            _tableOperandLast = false;
            _probeAddressOnly = false;
                _doubleXbl = false;
                _ordPairIndex = 0;
                OrTyp = 0;                          // TYP,W
                // Next ORB = the argument count for CALL (000317B takes its target
                // as an inline displacement, so the count is the only ORB
                // operand). CALLG (000320B) delivers its DESCRIPTOR operand by ORB
                // first and only then reads the count at 002343B - so its
                // re-dispatch must start one operand earlier, or the entry word
                // gets the count byte as its target, COND,CONOP fires and 002343B
                // takes the illegal-operand arm 002352B. MEASURED 2026-09-06 on
                // AUTOMAKE: a page fault inside the monitor-call writer of
                // `callg b.0x40,$0x1,@b.0x18` at 0800BE6D, resumed through this
                // path, ended in ILLEGAL OPERAND SPECIFIER at the CALLG.
                _orbCursor = _reparseEntry == 0x0D0 && _opCount >= 2
                    ? _opCount - 2                  // CALLG: descriptor, then count
                    : _opCount - 1;                 // CALL: the argument count
                _reparseOwnDispatchDue = true;      // the coming JMPMAP is the CALL's re-dispatch
                _regs.P = _reparseAnchor;
                _regs.NpcLatch = _reparseAnchor;

                // ── THE RESUMED INSTRUCTION'S START (2026-08-23) ────────────
                // This branch returns WITHOUT calling Decode, so it is the one
                // path through PRF,START that leaves InstructionStart holding
                // whatever the last decode set. That latch is NOT part of the
                // per-process context (SaveReparseState/RestoreReparseState
                // carry the re-parse fields, not the live decode), so after a
                // context switch it belongs to a DIFFERENT process - and
                // CpuND500UC's MM-failure rollback trusts it to roll P back.
                //
                // MEASURED on the cpu-stat boot, the one rollback out of 300+
                // whose InstructionStart did not match its own PRF,START:
                //   ROLLBACK P 0x08000951 -> 0xF80000FF S2=0x100 CS=11401B
                //            lastStartDp=0x08000951 prevStart=0x0800823F
                // 0xF80000FF is segment 31 - the PREVIOUS process's monitor
                // call. P landing there with no CALL having run leaves AM#37
                // at -1 instead of the 0 that 002346B `FZRO D,AM#37` writes,
                // so the capability gate at 002357B takes the ISE arm
                // (002353B `S2 |= BM#3`) and SINTRAN reports TRAP HANDLER
                // MISSING. Measured the same run: 88 gates preceded by a real
                // CALL passed, the 2 that were not took the ISE arm.
                //
                // The anchor IS the correct restart address for this path -
                // 012337B `DP := AM#36` + 011400B `PRF,START` restarts the
                // CALL there - so a fault during the re-parsed CALL must roll
                // P back to the anchor, not to a stale instruction.
                //
                // Kept in its OWN latch rather than written into
                // InstructionStart: that field is also the base for branch
                // displacements (`_branchTarget = InstructionStart + d`) and
                // the dispatch extent MarkDispatched records, so moving it to
                // a mid-instruction anchor changes decode behaviour. TRIED
                // that first and it traded TRAP HANDLER MISSING for an
                // illegal decode at 0x0800410C. Only the rollback reads this.
                ReparseResumeStart = _reparseAnchor;
                return;
            }
            // ── T2.3 (2026-09-19): 002327B's PRF,START inside the instruction
            // that just completed. 002327B `JMP 002325 PRF,START` always runs
            // straight into 002325B `SPAREBIT JMPMAP PRF,EOP`, whose item-83
            // step-over (EndOfOperation) moves on to the completed instruction's
            // byte end whenever this start lies inside [_lastDispatchStart,
            // _lastDispatchEnd). So a decode AT DP here is thrown away - and it
            // is harmful: it decodes bytes that are not an instruction (LOOPI's
            // not-taken exit starts at the boundary BEFORE its displacement,
            // 002255B `DP := P`), and if those bytes form an instruction with a
            // memory operand on a missing page, the decode-time operand probe
            // faults before the EOP can step over. LINKER-B01's `W LOOPI:H
            // b.0x80,b.0xA0` (`E1 60 68 FD 17`, B0015B30) decoded `FD 17 ...` into
            // an ALT operand at 0x03B45BD2 and faulted there on every restart.
            // Decoding the byte end directly gives the same result the step-over
            // would (the EOP then completes that successor in place, exactly as
            // for RPGU/ZPGU whose exits already present the successor) without
            // ever presenting the displacement bytes. INFERRED: the real 5018
            // knows which bytes are operands; this is the engine's stand-in.
            // Pinned by Real3Start_LoopiHExit_DoesNotProbeTheDisplacementBytes.
            if (csAddress == SpareExitStartWord
                && _regs.Dp >= _lastDispatchStart && _regs.Dp < _lastDispatchEnd)
            {
                Decode(_lastDispatchEnd, csAddress);
                _freshStart = true;
                return;
            }
            Decode(_regs.Dp, csAddress);
            // A started-but-not-yet-dispatched instruction: the next PRF,EOP
            // completes it IN PLACE (see _freshStart).
            _freshStart = true;
        }

        /// <summary>002327B `JMP 002325 PRF,START` - the PRF,START feeding the
        /// SPAREBIT out-of-line exit terminator 002325B (T2.3).</summary>
        private const int SpareExitStartWord = 0x4D7;

        /// <summary>
        /// The sequencer took a JMPMAP/JSRMAP dispatch: the current instruction is
        /// now EXECUTING - a later PRF,EOP advances past it (clears the
        /// fresh-start state, see <see cref="Start"/>).
        /// </summary>
        public void MarkDispatched()
        {
            _freshStart = false;
            // Milestone 14 (item 83): remember the dispatched instruction's
            // extent - the SPAREBIT out-of-line exit's EOP range-tests the
            // fresh re-decode against it (see EndOfOperation). The END is the
            // plain fall-through (opcode + all operand/displacement bytes);
            // for BranchAtDecode rows FallThrough holds the branch target, so
            // the extent uses the raw byte end kept by the decode.
            if (HasInstruction)
            {
                _lastDispatchStart = InstructionStart;
                _lastDispatchEnd = ByteEnd;
            }
            // Milestone 9: dispatch accounting for the pending MON re-parse
            // anchor. The FIRST JMPMAP after the CALL's decode is the CALL's
            // OWN dispatch (011401B) - the anchor must survive it. The NEXT
            // real dispatch is the target ENTER's (002347B on the normal path)
            // - the CALL completed, so the anchor retires: a later PRF,START
            // that lands on the anchor address by coincidence (e.g. RET's
            // restart at a zero-argument CALL's return address, which EQUALS
            // the anchor) must decode normally. On the MON path 002347B's
            // JMPMAP STALLS on the faulted target decode (never dispatched),
            // so the anchor survives into the MOCALL writer's re-parse.
            if (_reparseOwnDispatchDue)
            {
                _reparseOwnDispatchDue = false;
            }
            else
            {
                // THE RETIRE. Kept as O(1) STATE, not a list entry: retires fire
                // constantly (they filled a 200-entry shared log by tick 204k,
                // while the failures are at 4.24M), whereas a start that LANDS ON
                // the anchor is rare - 8 in that whole window. So the rare event
                // is logged and carries the last retire with it, which is exactly
                // the ordering pair needed and costs no growth.
                // THE DISPATCH-COUNT RETIRE IS GONE (2026-08-23).
                //
                // It used to clear _reparsePending here, reasoning that "the next
                // real dispatch after the CALL's own means the CALL completed".
                // MEASURED, that fires while the CALL is still restartable:
                //   retire          anchor=0x08000017 P=0x08000931 tick=4241144
                //   START-ON-ANCHOR CS 11400B DP=0x08000017 match=False tick=4241314
                //   ILLEGAL 453B    at 0x08000017              tick=4241322
                // P=0x08000931 is inside the CALLEE, and 012337B `DP := AM#36` +
                // 011400B `PRF,START` may still restart the CALL afterwards.
                //
                // Removing it alone previously traded the illegal stop for a
                // PRF,FADC throw, because the restored walk list was truncated by
                // the CALL-time page fault. The re-parse now REBUILDS that list
                // from the instruction stream (see Start), so the two changes go
                // together - neither is correct on its own.
                //
                // No retire is needed: an anchor is superseded when another
                // CallArgs decode records a new one. The microcode distinguishes
                // the two PRF,START-then-JMPMAP shapes by the PRF command, not by
                // any notion of completion - and they are the same ONE word apart,
                // so timing cannot be the discriminator either:
                //   RET      002220 PRF,START -> 002221 JMPMAP PRF,EOP
                //   restart  011400 PRF,START -> 011401 JMPMAP PRF,PCONT
                // EOP starts a NEW instruction; PCONT resumes the CURRENT one.
                //
                // Kept as diagnostic state so the trails still show where the old
                // rule would have fired.
                if (_reparsePending)
                {
                    _lastRetire = $"anchor=0x{_reparseAnchor:X8} P=0x{_regs.P:X8} walk={_walkCount} tick={_engine.TickCount} (dispatch seen - no longer retiring)";
                }
            }
        }

        /// <summary>
        /// PRF,EOP (and the completing half of CEOPT/CEOPF): end of operation.
        /// Advances to the next instruction - the armed branch target when a
        /// conditional end-of-operation took the branch, else the fall-through -
        /// decodes it and updates P and the map output. Interrupt sampling is not
        /// modeled yet (nothing delivers macro-level interrupts).
        /// EXCEPTION (milestone 8): a freshly PRF,STARTed instruction that has
        /// not been dispatched yet is completed in place - the RET / ifkret-taken
        /// tail's `PRF,START ... JMPMAP PRF,EOP` (002546B -&gt; 002221B) must
        /// dispatch the instruction AT the return address, not skip it.
        /// </summary>
        public void EndOfOperation(int csAddress, bool spareBit = false)
        {
            // ── Milestone 18: PRF,EOP on a CLEARED prefetch is a counted
            // no-op. The RETT tail carries a bare `AD,PC NEXT PRF,EOP` at
            // 012020B BETWEEN its PRF,CLEAR (012012B) and the resume's
            // PRF,START (012023B) - a prefetch-pipeline strobe with nothing
            // decoded (the real 5018 has nothing to complete either; the
            // actual resume dispatch is 012024B's fresh-start `JMPMAP
            // PRF,EOP`). Only the NON-dispatching form can land here - a
            // JMPMAP with no map output still throws in Tick's map guard. ──
            if (!HasInstruction && !_freshStart)
            {
                EopOnClearedPrefetch++;
                return;
            }
            RequireInstruction(csAddress);
            // ── Milestone 14 (INFERRED item 83): SPAREBIT on a `JMPMAP
            // PRF,EOP` word marks the out-of-line exit terminator - when the
            // freshly STARTed decode RE-PRESENTS the instruction that just
            // completed (its start equals the last DISPATCHED instruction's
            // start), the EOP advances PAST it and the same-word JMPMAP
            // dispatches its successor. The listing keeps twin terminators
            // apart on exactly this bit:
            //   002325B `SPAREBIT JMPMAP PRF,EOP` - the page-op exit
            //     (010613B `A,P D,DP PRF,CLEAR` -> 002327B PRF,START at
            //     DP = P) and the float exits 002253B/002255B/002270B/
            //     002272B (2326B/2327B, same DP := P shape); 002666B is the
            //     trap-path twin (002664B/002665B).
            //   002221B `JMPMAP PRF,EOP` (NO sparebit) - the RET/ifkret
            //     tail (002546B) and the system-op exits (007530B computes
            //     DP := P + 2 itself): the started instruction is a NEW one
            //     and dispatches IN PLACE (the milestone-8 fresh-start rule).
            // The address compare is what serves BOTH exit populations of
            // 002325B: an operand-less CPGU/CWIP leaves P at its own start
            // (no PCONT, no mid-body CLEAR - the item-78 anomaly), so the
            // re-decode presents CPGU itself and the EOP must step over it;
            // RPGU/ZPGU/ZWIP's mid-body PRF,PCONT already advanced P to the
            // operand boundary, so their exit presents the SUCCESSOR, which
            // must dispatch in place exactly like the non-sparebit twin.
            // (The real 5018's prefetch knows whether the presented
            // instruction is the completing one; the range test against the
            // last dispatched extent is the engine's stand-in.) The test is
            // a RANGE, not a start compare: the exit's `A,P D,DP` can carry
            // P anywhere INSIDE the completing instruction - at its start
            // (operand-less CPGU/CWIP) or at the mid-body consumption
            // boundary (LOOPI's not-taken exit re-decodes at the boundary
            // BEFORE its trailing displacement byte, 002255B) - and the
            // advance target is the COMPLETED instruction's byte end, never
            // the garbage decode's own length. Pinned by the page-op family
            // oracle (both exit shapes), the CPGU/CWIP completion tests and
            // the fn-5 loopi execution; without it CPGU/CWIP re-dispatch
            // forever (the item-78 anomaly).
            if (_freshStart && spareBit
                && InstructionStart >= _lastDispatchStart && InstructionStart < _lastDispatchEnd)
            {
                _freshStart = false;
                _branchArmed = false;
                InstructionsCompleted++;
                Decode(_lastDispatchEnd, csAddress);
                return;
            }
            if (_freshStart)
            {
                _freshStart = false;
                _branchArmed = false;
                InstructionsCompleted++;
                return;
            }
            if (Board.JumpWanted)
            {
                if (_decodeFault)
                {
                    return;
                }

                throw new InvalidOperationException(
                    $"PRF,EOP at CS {Convert.ToString(csAddress, 8)}B before the jump of operation code {Convert.ToString(Opcode, 8)}B");
            }

            uint next = _branchArmed && _branchTake ? _branchTarget : FallThrough;
            _branchArmed = false;
            InstructionsCompleted++;
            Decode(next, csAddress);
        }

        /// <summary>
        /// PRF,PCONT ("next step in prefetch"). Milestone 8 semantics: advances P
        /// past one more CONSUMED operand (the inline address part first, then
        /// each general operand in order) - CALL's two PCONTs (000317B/002341B)
        /// leave P after the argument-count operand, which 002345B captures into
        /// L as the return address / argument-list pointer; the shared dispatch
        /// preamble's PCONT (011401B) and continuation-word PCONTs on
        /// already-exhausted operand lists are no-ops (clamped). While the CALL
        /// argument walk is ARMED (see <see cref="ArmArgWalk"/>), PCONT fetches
        /// the next argument operand instead - the ENTS last-argument fetch
        /// idiom (002442B <c>PRF,PCONT</c> after the FADC loop).
        /// </summary>
        public void PcontStep(int csAddress, bool datopSelected = false, bool ea1Inhibited = false)
        {
            if (!HasInstruction)
            {
                return;                 // nothing decoded - nothing to step
            }
            if (_freshStart && Board.Active)
            {
                // The first command after PRF,START takes the instruction, and Present then gives its first operand: 011401B with a map
                // jump, and 010505B without one, where the trap routine reads a CALL again to find its arguments.
                _freshStart = false;
                return;
            }
            if (_freshStart)
            {
                // ── Milestone 10: the PCONT paired with a fresh PRF,START's
                // dispatch (011401B `JMPMAP PRF,PCONT`) is a pipeline
                // ALIGNMENT step - it consumes NO operand. Without this, the
                // two dispatch routes disagree: a CALL dispatched through the
                // preamble (011401B) got an extra consumption compared to one
                // dispatched by a `JMPMAP PRF,EOP` terminator (000266B), and
                // AM#36 (002341B `A,P` - the MON/restart anchor) came out
                // route-dependent. With the no-op, BOTH routes give AM#36 =
                // the count operand's ADDRESS - which is also what the carved
                // restart (012337B) and MOCALL writer (010503B) expect DP to
                // be. INFERRED; pinned by the intact milestone-8/9 oracles. ──
                return;
            }
            if (Board.Active)
            {
                NextStepOnBoard(ea1Inhibited, false);
                return;
            }

            if (_reparseMode)
            {
                // Re-parse PCONT staging (milestone 10 - serves BOTH re-parse
                // consumers; the anchor is now the COUNT operand's ADDRESS):
                //   stage 0 -> 1: alignment no-op (the MOCALL writer's 010505B
                //     / the restarted CALL entry 000317B's own PCONT - the
                //     inline part is already consumed, P stays at the anchor
                //     so 002341B's A,P re-captures the same AM#36).
                //   stage 1 -> 2: step past the COUNT operand (the writer's
                //     010506B / the restarted CALL's 002341B PCONT) - P then
                //     holds the return address when there are no arguments.
                //   stage 2: further preamble PCONTs consume NOTHING; only a
                //     COND,DATOP-selecting PCONT (the last-argument fetch
                //     010522B) consumes a walk argument (the FADC loop covers
                //     the rest). INFERRED staging, pinned by the MON milestone
                //     records (unchanged) + the CALL-restart execution.
                if (datopSelected && _walkCursor < _walkCount)
                {
                    ConsumeWalkOperand();
                    return;
                }
                // The 011401B dispatch-alignment PCONT of the CALL-restart
                // route consumes nothing - the same role _freshStart plays for
                // a normal fresh start. Without it the stage machine runs one
                // step early and 002341B captures the return address as AM#36.
                if (_reparseAlignPending)
                {
                    _reparseAlignPending = false;
                    return;
                }
                if (_reparsePcontStage == 0)
                {
                    _reparsePcontStage = 1;
                }
                else if (_reparsePcontStage == 1)
                {
                    _regs.P = _reparseArgsStart;
                    _regs.NpcLatch = _reparseArgsStart;
                    _reparsePcontStage = 2;
                }
                return;
            }
            if (_walkArmed && _walkCursor < _walkCount)
            {
                ConsumeWalkOperand();
                return;
            }
            int total = (_hasInline ? 1 : 0) + _opCount;
            if (_pcontIndex >= total)
            {
                return;                 // exhausted - the clamp keeps repeats harmless
            }
            uint end;
            if (_hasInline)
            {
                end = _pcontIndex == 0 ? _inlineEnd : _ops[_pcontIndex - 1].End;
            }
            else
            {
                end = _ops[_pcontIndex].End;
            }
            _regs.P = end;
            _regs.NpcLatch = end;
            _pcontIndex++;
            // PRF,PCONT is literally "next step in prefetch": it moves the
            // prefetch on to the next operand of the list, and COND,DATOP
            // reports the class of the operand the prefetch is positioned on.
            // This is what lets BMOVE's block-fill arm work - 003215B ORBs the
            // constant source as the fill value and carries PRF,PCONT, so by
            // the time 003260B tests the (still selected) DATOP the prefetch
            // has moved on to the DESTINATION, which is memory, and the fill
            // proceeds instead of falling into 003022B/003023B = ILLEGAL
            // OPERAND SPECIFIER. An ORB delivery on its own does NOT move it:
            // BI STZ's 000141B ORBs its single operand and tests DATOP in the
            // same word, and must see that operand's own class.
            //
            // D BMOVE const-count guard (PART 1): if the destination was already
            // consumed as an address this instruction (003275B `B,EA1`, so
            // _datopMemIndex >= 0) and the operand the prefetch now steps onto is
            // NOT memory (003276B's inline constant count), keep DATOP on the
            // destination so 003277B's delayed dest-test sees memory, not the
            // just-stepped constant. Touches DATOP class only, never an address
            // latch. W-form is untouched (its dest is consumed after its PCONT, so
            // _datopMemIndex is still -1 here).
            if (_datopMemIndex >= 0 && _pcontIndex < _opCount
                && _ops[_pcontIndex].Kind != BOperandKind.Memory)
                _datopPresented = _datopMemIndex;
            else
                _datopPresented = _pcontIndex;

            // ── BMR FOLLOWS THE PRESENTED OPERAND (2026-09-21).
            // BMR is written by the OPERAND-PRESENTATION hardware, once per operand, not
            // once per instruction at decode. PROOF, from BI SWAP's own body (entry 000240B):
            //   001775B  ALU,AND A,AM#20 B,BMR            ; operand 1's bit, via BMR
            //   001776B  ALU,ADIR A,XD,BMR D,AM#30 ... PRF,PCONT   ; SAVE BMR, then present op 2
            //   001777B  ... D,AM#21 ORB TYP,BY           ; operand 2's byte
            //   002000B  ALU,AND A,AM#21 B,BMR            ; operand 2's bit, via BMR AGAIN
            //   002011B  ALU,BDIR B,AM#30 D,BMR           ; RESTORE operand 1's BMR
            //   002014B  C,ALU T,ANDCB F,OR A,AM#20 B,BMR ... MEM,WR1  ; write back to operand 1
            // The microcode SAVES BMR across the PCONT and RESTORES it afterwards. You only
            // save what you cannot reconstruct, so presenting operand 2 must CLOBBER BMR -
            // i.e. the hardware reloads it from whichever operand the prefetch steps onto.
            // BI MOVE (entry 000017B -> 001117B/001120B) has the same shape: the entry ANDs
            // operand 1's byte with BMR, and 001120B then uses BMR on operand 2's byte.
            //
            // The decode-time load in Configure() stays - it supplies operand 1's mask, which
            // the entry word reads before this advance happens (the ALU reads at
            // CpuND500UC.cs:1358, the Prf switch runs at :1923).
            //
            // Single-operand BI instructions are untouched: after their one operand the index
            // has reached _opCount and the guard below declines, leaving operand 1's mask in
            // place - which is what BI STZ / BI COMP / BI TEST have always seen.
            if (_bitOperand && _pcontIndex < _opCount)
            {
                _regs.Bmr = _ops[_pcontIndex].BitNumber;
            }
        }

        /// <summary>
        /// A B,EA1 read while the NEXT undelivered operand is a MEMORY operand
        /// consumes that operand as an ADDRESS delivery (milestone 10): RIOM's
        /// carved body never ORBs its second operand - 005417B `ALU,BDIRC
        /// B,EA1` takes its effective address off the operand stream instead,
        /// and the following ORB (005420B) then delivers the THIRD operand
        /// (the count). Returns true with the operand's EA; false leaves the
        /// caller on the plain EA1-register read (every previously executed
        /// B,EA1/B,EA2 consumer). INFERRED single-cursor reconciliation,
        /// pinned by the RIOM execution test and the intact enter-family
        /// oracles (their ORBs stay strictly sequential).
        /// </summary>
        public bool ConsumeEa1Read(out uint effectiveAddress)
        {
            // RowFlags.TableOperandLast (2026-09-04): the translate-table string
            // family takes its LAST operand's address through this very read and
            // never ORBs it, so for those rows the "there must be a later
            // operand" condition below is wrong. Positive control: SCOPT uses the
            // identical word with the table as operand 3 of four and has always
            // worked; SMVTR/SMVTU/SSCAN/SSPAN have it as operand 3 of three and
            // all four returned a stale EA1. See the flag's own remarks.
            if (HasInstruction && !_reparseMode && _orbCursor < _opCount
                && _ops[_orbCursor].Kind == BOperandKind.Memory
                && (_opCount > _orbCursor + 1 || _tableOperandLast))
            {
                // Only mid-list operands are consumed this way (there must be
                // a LATER operand for the ORB stream to continue with - the
                // single/last-operand case is the classic "EA1 register"
                // consumers' territory, e.g. INCR's PASSAA write).
                effectiveAddress = OperandAddressChecked(in _ops[_orbCursor], "ORB source delivery");
                _regs.Ea1 = effectiveAddress;
                // Milestone 14: BOTH EA latches take the consumed address -
                // the BMOVE bodies read the destination's EA back through
                // B,EA2 (003216B/003260B `ALU,BDIRC B,EA2 D,AL#31`), and the
                // constant-source arm's consume happens ON that very read.
                // Every previously executed consumer (RIOM's 005417B B,EA1)
                // never reads EA2 between the consume and its next AA-latch
                // rewrite, so the extra latch is invisible there.
                _regs.Ea2 = effectiveAddress;
                _datopPresented = _orbCursor;   // an ADDRESS delivery presents the operand too
                _datopMemIndex = _orbCursor;    // dest consumed as address: keep DATOP here past a const PCONT (D BMOVE)
                _orbCursor++;
                return true;
            }
            effectiveAddress = 0;
            return false;
        }

        /// <summary>
        /// True when EA1 currently holds the address of an operand this
        /// instruction ALREADY ORB-delivered as a MEMORY operand - the D BMOVE
        /// SOURCE (op0), delivered to EA1 by the 000664B ORB. Distinguishes
        /// 003275B's <c>ALU,BDIRC B,EA1 D,AL#32</c> - where EA1 is the live
        /// SOURCE read pointer and must be SAVED into AL#32, not overwritten by
        /// a destination consume - from RIOM's 005417B B,EA1, whose EA1 holds no
        /// delivered operand (005416B ORBs op0 to AL#20, so EA1 != any consumed
        /// operand address). Data-driven, so it needs no per-instruction table.
        /// </summary>
        public bool Ea1HoldsDeliveredMemOperand()
        {
            if (!HasInstruction || _reparseMode)
                return false;
            // Scan the operands ALREADY consumed (index < _orbCursor) for a
            // memory operand whose delivered address equals the current EA1.
            for (int k = 0; k < _orbCursor && k < _opCount; k++)
            {
                if (_ops[k].Kind == BOperandKind.Memory && _ops[k].Address == _regs.Ea1)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The D BMOVE constant-source companion to <see cref="ConsumeEa1Read"/>:
        /// consumes the mid-list DESTINATION operand into EA2 ONLY, leaving EA1
        /// untouched so 003275B's <c>B,EA1</c> keeps the delivered SOURCE as the
        /// loop read pointer (and D,AL#32 latches the source, not the dest). Sets
        /// the SAME DATOP hooks as ConsumeEa1Read so PART 1's class fix still
        /// applies at the 003277B trap gate. Gated identically to ConsumeEa1Read.
        /// Returns true if a destination operand was consumed.
        /// </summary>
        public bool ConsumeDestEa2Only()
        {
            if (HasInstruction && !_reparseMode && _orbCursor < _opCount
                && _ops[_orbCursor].Kind == BOperandKind.Memory
                && (_opCount > _orbCursor + 1 || _tableOperandLast))
            {
                uint destAddr = OperandAddressChecked(in _ops[_orbCursor], "ORB destination delivery");
                // Destination = the WRITE pointer (EA2). EA1 is deliberately NOT
                // written here - it stays the SOURCE that 000664B delivered.
                _regs.Ea2 = destAddr;
                _datopPresented = _orbCursor;   // dest presented (memory) for the 003277B gate
                _datopMemIndex = _orbCursor;    // PART 1 hook: keep DATOP on the dest past the const-count PCONT
                _orbCursor++;
                return true;
            }
            return false;
        }

        private void NextStepOnBoard(bool ea1Inhibited, bool anotherFollows)
        {
            Board.NextStep(ea1Inhibited, anotherFollows);
            FallThrough = Board.Next;
            ByteEnd = Board.End;
            _regs.NpcLatch = Board.Next;
        }

        /// <summary>
        /// PRF,FADC ("fetch address code"): fetches the next CALL ARGUMENT operand
        /// from the pending walk list - the ENTS argument loop's per-argument step
        /// (002440B <c>PRF,FADC LCDECR</c>). Delivers the argument's effective
        /// address through EA2 (read back complemented - see
        /// <see cref="ConsumeWalkOperand"/>) and sets <see cref="DatopFlag"/>.
        /// </summary>
        /// <param name="csAddress">Address of the microword.</param>
        /// <param name="ea1Inhibited">The word has EA1INH.</param>
        public void FetchArgOperand(int csAddress, bool ea1Inhibited = false)
        {
            if (Board.Active)
            {
                NextStepOnBoard(ea1Inhibited, true);
                return;
            }

            // ── POLY reaches PRF,FADC with no CALL walk armed, and that is correct
            // (2026-09-21). Its coefficients are NOT fetched by FADC - they arrive on the
            // ordinary ORB cursor, one per loop iteration (002035B `ORB TYP,F`), because
            // every operand was already decoded and resolved. What 002034B's FADC does on
            // the real machine is step the argument POINTER over one element; here the
            // cursor does that by itself, so the step is a no-op and throwing would turn a
            // correctly decoded POLY into a spurious "unsupported".
            if (_polyArgs && !_walkArmed)
            {
                return;
            }
            if (_walkCursor >= _walkCount)
            {
                throw new NotImplementedException(
                    $"PRF,FADC at CS {Convert.ToString(csAddress, 8)}B: no pending CALL argument operand (walk {_walkCursor}/{_walkCount})");
            }
            ConsumeWalkOperand();
        }

        /// <summary>
        /// Arms the CALL-argument walk (milestone 8): the ENTS argument path's
        /// redirect word (002435B / the ENTM twin 002403B: <c>SPAREBIT ALU,BDIR
        /// AD,PC B,AM#31 D,DP</c>) points the prefetch back at the caller's
        /// argument list. The engine recognizes the idiom (SPAREBIT + AD,PC +
        /// D,DP in one word) and arms the pre-decoded list instead of re-reading
        /// the instruction stream - the list was decoded (and its EAs resolved)
        /// at CALL decode time, the same decode-time collapse as every other
        /// operand (INFERRED mechanism; the frame contents are the oracle pin).
        /// </summary>
        public void ArmArgWalk()
        {
            _walkArmed = true;
        }

        /// <summary>
        /// Consumes one pending CALL-argument operand: EA2 := its effective
        /// address (the B,EA1/B,EA2 read path delivers EA registers COMPLEMENTED -
        /// the frame writer reads it back with <c>ALU,BDIRC B,EA2</c> at 002455B,
        /// two inversions = the true EA; INFERRED, pinned by the frame argument
        /// slots matching the functional CPU), DATOP := is-memory (002455B's trap
        /// test), and P advances past the argument (after the LAST argument P is
        /// the caller's return address - 002447B writes it to RETA and L).
        /// </summary>
        private void ConsumeWalkOperand()
        {
            ref DecodedOperand op = ref _walkOps[_walkCursor];
            _walkCursor++;
            DatopFlag = op.Kind == BOperandKind.Memory;
            _regs.Ea2 = op.Address;
            _regs.P = op.End;
            _regs.NpcLatch = op.End;
            if (_reparseMode)
            {
                // MON-call re-parse (milestone 9): the writer reads the
                // argument's EA back through A,XD,DLADDR (010515B/010523B) and
                // its VALUE through a same-word MEM,RD1 at EA1 - so the fetch
                // must PRESENT the EA to the DMM (an unlocked presentation
                // latches DLADDR - the milestone-8 rule) and land it in EA1.
                // The ENTS walk deliberately does NOT touch EA1 (its 002441B
                // frame-slot cursor lives there - the milestone-8 pin); on the
                // MON path no frame is built, so EA1 is free. INFERRED split.
                _regs.Ea1 = op.Address;
                _engine.Mem.ProbeData(op.Address, false, op.Alt);
            }
        }

        /// <summary>
        /// A,XD,DISP delivery (ASEL 763B "DISPLACEMENT REG"): the bare inline
        /// 4-byte address part of CALL (entry 000317B reads it into AM#31) -
        /// and of ENTM/INIT when those are carved. Throws when the decoded
        /// instruction has no inline part.
        /// </summary>
        public uint ReadInlineAddress(int csAddress)
        {
            RequireInstruction(csAddress);
            if (Board.Active)
            {
                return Board.ReadDirectAddress();
            }
            if (!_hasInline)
            {
                throw new NotImplementedException(
                    $"A,XD,DISP at CS {Convert.ToString(csAddress, 8)}B: opcode {Convert.ToString(Opcode, 8)}B has no inline address part");
            }
            return _inlineValue;
        }

        /// <summary>
        /// PRF,CEOPT / PRF,CEOPF: "enable prefetch branch if condition is
        /// true/false" (guide ch.11). Arms the branch decision; the following
        /// PRF,EOP (the shared dispatch word 000266B in the real image) completes
        /// the operation using it. The caller evaluates the selected condition
        /// (the branch entry words carry SET COND,&lt;c&gt; in the same microword).
        /// </summary>
        /// <param name="conditionValue">The evaluated test condition.</param>
        /// <param name="branchIfTrue">True for CEOPT, false for CEOPF.</param>
        /// <param name="csAddress">The control-store address, for diagnostics.</param>
        public void ConditionalEndOfOperation(bool conditionValue, bool branchIfTrue, int csAddress)
        {
            RequireInstruction(csAddress);
            if (Board.Active)
            {
                Board.EndWithBranch(conditionValue == branchIfTrue);
                FallThrough = Board.Next;
                _regs.NpcLatch = Board.Next;
                return;
            }

            _branchArmed = true;
            _branchTake = conditionValue == branchIfTrue;
        }

        /// <summary>
        /// PRF,WFIN: "wait for previous prefetch operation to be finished". After the end of a jump that operation is the
        /// start of the next instruction, which loads P with its address.
        /// </summary>
        public void WaitFinished()
        {
            if (Board.Active && Board.JumpEnded)
            {
                _regs.P = Board.Next;
            }
        }

        /// <summary>
        /// ORT delivery: the data type decoded from the macro instruction
        /// (dominates the microword's TYP field - guide ch.4: "Specifying ORT and
        /// TYP,BY will cause data type to be decoded from the macro instruction").
        /// </summary>
        public byte OrTypSelected(int csAddress)
        {
            RequireInstruction(csAddress);
            return OrTyp;
        }

        /// <summary>
        /// ORA delivery: the instruction's register operand on the A bus.
        /// Integer types (BY/HW/W) live in X#0-3 (= macro I1-I4, pinned by the
        /// context-save table 010362+); the ALU masks by TYP. Float register
        /// operands (AM#n) throw until a float-capable milestone needs them.
        /// </summary>
        public uint ReadRegisterA(int csAddress)
        {
            RequireInstruction(csAddress);
            if (Board.Active)
            {
                return Board.ReadA();
            }

            if (RegisterNumber == 0)
            {
                throw new NotImplementedException(
                    $"ORA at CS {Convert.ToString(csAddress, 8)}B: opcode {Convert.ToString(Opcode, 8)}B has no register field");
            }
            if (OrTyp == 1)
            {
                // TYP,F register source: the 32-bit float register AM#n
                // (macro A1-A4 - the context-table pin). REAL since milestone
                // 7: the float entries (F+ 000050B etc.) read the accumulator
                // through ORA.
                return _regs.Am[RegisterNumber - 1];
            }
            return _regs.X[RegisterNumber - 1];
        }

        /// <summary>
        /// ORB delivery: the general operand on the B bus - a register-mode
        /// operand reads the live register (X#m for integer types), a constant
        /// delivers its value (short AND :B/:H data-part constants sign-extended
        /// to the data type per ND-05.009.4 Table 13 - the unsigned-data-part
        /// claim of 3a was an oracle-caught bug), a MEMORY operand reads the value at its resolved
        /// effective address (milestone 3b; the real prefetch fetched it ahead and
        /// the entry's W,PMEM waited for it - reading at ALU time is semantically
        /// identical because decode happens after the previous instruction's
        /// writes). For a STORE shape the general operand is the DESTINATION, so
        /// ORB delivers the source REGISTER instead - INFERRED but semantically
        /// pinned by the store entry 000011B: `ALU,BDIR ORB ... MEM,WR` - only the
        /// B bus reaches the result bus and thence memory, so B MUST carry Rn.
        /// </summary>
        /// <param name="csAddress">Control-store address, for diagnostics.</param>
        /// <param name="ea1Inh">The delivering WORD's EA1INH bit (milestone 19:
        /// gates the DoubleXbl EA1 advance - see the flag remarks).</param>
        /// <param name="ea2Inh">The delivering word's EA2INH bit (same gate for
        /// EA2).</param>
        /// <param name="pcont">True when the delivering word carries PRF,PCONT, i.e. it
        /// steps the operand cursor in the same word. Only then does the SWAP shape look
        /// AHEAD to load the EA latches with the operand about to be presented - see the
        /// <c>_swapShape</c> arm below and the three SWAP entry words quoted there.</param>
        public uint ReadOperandB(int csAddress, bool ea1Inh = false, bool ea2Inh = false,
            bool pcont = false)
        {
            RequireInstruction(csAddress);
            if (Board.Active)
            {
                return Board.ReadB();
            }


            if (StoreShape)
            {
                if (RegisterNumber == 0)
                {
                    throw new NotImplementedException(
                        $"ORB store-shape at CS {Convert.ToString(csAddress, 8)}B: opcode {Convert.ToString(Opcode, 8)}B has no register field");
                }
                if (OrTyp == 1)
                {
                    // FLOAT REGISTER STORE SOURCE (2026-09-06). `An =:` delivers the
                    // float register AM#n through the single store word 000011B;
                    // `Dn =:` (000012B then 000013B `AA+AB AB,DPARG 4`) delivers the
                    // MOST half first and the LEAST half (AL#n) on the second ORB,
                    // four bytes further on. Measured need: LINKER-B01's
                    // `d1 =: $0xB004DB90` at B0041C09 and CAT-CAT5 both parked the
                    // engine on this throw (the activate handler caught it, and
                    // every later activate re-ran the same word once - the
                    // "ND-500 timeout"); the sweep's MOVE_=_ family had 48 NOTFOUND
                    // vectors on the same line.
                    int fr = RegisterNumber - 1;
                    if (_doublePair)
                    {
                        uint half = _storePairDelivered == 0 ? _regs.Am[fr] : _regs.Al[fr];
                        _storePairDelivered++;
                        return half;
                    }
                    return _regs.Am[fr];
                }
                return _regs.X[RegisterNumber - 1];
            }

            // Milestone 8: ORB delivers the general operands IN SEQUENCE - one per
            // delivery request (the COMP2 pair 000030B/001130B and the CALL chain
            // 000320B/002343B are the pins). Repeats past the last operand
            // re-deliver it (clamped) - no executed word does, but a clamp is
            // safer than a throw for continuation words that re-touch ORB.
            // ── Milestone 10 note: ORB delivery is STRICTLY SEQUENTIAL and
            // independent of the PCONT stream (INIT's body proves it: three
            // PCONTs run before the first ORB at 012605B, which still gets
            // operand 0). An operand whose VALUE is never ORB'd is consumed
            // by the B,EA1 address read instead (RIOM - see ConsumeEa1Read). ──
            int idx = _orbCursor < _opCount ? _orbCursor : _opCount - 1;
            if (idx < 0)
            {
                throw new NotImplementedException(
                    $"ORB at CS {Convert.ToString(csAddress, 8)}B: opcode {Convert.ToString(Opcode, 8)}B decoded no B operand");
            }
            if (_doubleXbl)
            {
                // ── Milestone 19 (INFERRED items 96-97): the D-twin XBL entry
                // shape delivers each D operand MOST-ONLY - one ORB per
                // operand, cursor advances immediately. The LEAST half always
                // rides the XBL latch: memory operands got theirs from the
                // explicit `MEM,RD1 at EA+4 MV,DTOXBL` word (the entry word
                // for op1, 002136B/002245B/002262B for op2); a REGISTER
                // operand has no XBL memory source, so the OR-logic drives
                // AL#m onto the float bus's least latch AT the delivery
                // (overwriting whatever the entry word's stale-EA read left
                // there). On completion the EA latches advance to the NEXT
                // remaining memory operand's EA, gated by the delivering
                // word's EA1INH/EA2INH: MULAD's 002135B (no inhibits) moves
                // EA1 to op2 for the 002136B least fetch; LOOPI/LOOPD's
                // 002244B/002261B carry EA1INH so the write-back tail's
                // `PASSAA AA,EA1` still hits the index operand while EA2
                // advances for the limit-least read at `AA,EA2 + 4`. ──
                ref DecodedOperand xop = ref _ops[idx];
                uint mostWord;
                switch (xop.Kind)
                {
                    case BOperandKind.Register:
                        // The OPERAND's own type, not the row's - the same rule the
                        // single-word delivery got on 2026-09-04 and this DOUBLE arm
                        // did not. `Dn AXI` is ND-05.009.4 12.1's
                        // `tn AXI <a/r/t>,<i/r/W>`: the row is D but the exponent is
                        // W, so reading AM#m/AL#m here fetched the integer exponent
                        // out of the FLOAT file. Measured 2026-09-05: all 20 D AXI
                        // vectors should return 1.0 (the manual: "When <i> is zero,
                        // the result is one", and the corpus never seeds i2), yet our
                        // answers VARIED with the seeded float registers a2/a3/a4 -
                        // which is only possible if the float file is being read.
                        if (xop.Typ != 1)
                        {
                            mostWord = _regs.X[xop.Reg - 1];
                            _regs.XblLatch = 0;
                            break;
                        }
                        mostWord = _regs.Am[xop.Reg - 1];
                        _regs.XblLatch = _regs.Al[xop.Reg - 1];
                        break;
                    case BOperandKind.Memory:
                        _engine.Mem.ChannelRead(_regs.Dmm, xop.Address, 4, out mostWord, OperandAlt(in xop));
                        break;
                    case BOperandKind.Constant:
                        // ── Milestone 20 (INFERRED item 100 - the CONSTANT twin
                        // of item 96): a constant D operand has no XBL memory
                        // source either, so the OR-logic drives the constant's
                        // LEAST word onto the float bus's least latch at the
                        // delivery (the body's stale-EA MV,DTOXBL read - e.g.
                        // D LOOPD's 002262B limit-least fetch when the limit is
                        // a constant - is harmlessly overwritten, the same
                        // argument as the register case). Widths per ND-05.009.4
                        // Table 13 row D: :D (8 bytes) = NC, the pair is the
                        // operand; :W/:F (4 bytes) = 32LZ - the least half is
                        // zero-filled, exactly what the decode left in
                        // ConstantLeast. ──
                        // 2026-09-05: the :S/:B/:H rows are CDF - "convert to
                        // double float" (Table 13, row D). They are no longer
                        // unmodeled: 144 golden vectors across 18 families reach
                        // here, so there IS an executed path. The narrow constant
                        // is an INTEGER (sign-extended per the same table's SX
                        // rows), and CDF turns that integer into the 64-bit float
                        // pair - which is exactly Float500.PairFromInt32.
                        if (xop.ConstWidth < 4)
                        {
                            Float500.PairFromInt32(unchecked((int)xop.Constant), out mostWord, out uint cdfLeast);
                            _regs.XblLatch = cdfLeast;
                            break;
                        }
                        mostWord = xop.Constant;
                        _regs.XblLatch = xop.ConstantLeast;
                        break;
                    default:
                        throw new NotImplementedException(
                            $"ORB at CS {Convert.ToString(csAddress, 8)}B: opcode {Convert.ToString(Opcode, 8)}B decoded no B operand");
                }
                _orbCursor = idx + 1;
                for (int n = idx + 1; n < _opCount; n++)
                {
                    if (_ops[n].Kind == BOperandKind.Memory)
                    {
                        if (!ea1Inh)
                        {
                            _regs.Ea1 = _ops[n].Address;
                        }
                        if (!ea2Inh)
                        {
                            _regs.Ea2 = _ops[n].Address;
                        }
                        break;
                    }
                }
                return mostWord;
            }
            if (_doublePair)
            {
                // ── Milestone 14 (INFERRED item 84): a D operand delivers in
                // TWO ORB steps. Step 1 = the MOST word (memory: [EA], EA1 :=
                // EA - the same-word `AA,EA1 + DPARG 4` second-half fetch of
                // 000124B depends on it; register: AM#m). Step 2 = the LEAST
                // word (memory: [EA+4]; register: AL#m), completing the
                // operand - EA1 then ADVANCES to the NEXT memory operand's EA,
                // which is what parks EA1 on operand 2 for D DIV3's 001323B
                // `MEM,RD1 at EA1+4 MV,DTOXBL` (op2's least -> the float-bus
                // B-least latch) BEFORE op2's own most-word ORB (001324B).
                // The microcode never requests op2's least step - its least
                // half rides the XBL latch - so the half-done state simply
                // parks. D constants deliver the same two-step way (milestone
                // 20, item 100 - see the Constant arm below). ──
                ref DecodedOperand dop = ref _ops[idx];
                switch (dop.Kind)
                {
                    case BOperandKind.Register:
                        // Per-operand type, as in the single-step arm above: a
                        // W-typed register under a D row lives in the INTEGER file,
                        // and its "least" half is zero rather than AL#m.
                        if (!_orbHalfDone)
                        {
                            _orbHalfDone = true;
                            return dop.Typ != 1 ? _regs.X[dop.Reg - 1] : _regs.Am[dop.Reg - 1];   // MOST
                        }
                        _orbHalfDone = false;
                        _orbCursor = idx + 1;
                        return dop.Typ != 1 ? 0u : _regs.Al[dop.Reg - 1];                          // LEAST
                    case BOperandKind.Memory:
                    {
                        if (!_orbHalfDone)
                        {
                            _orbHalfDone = true;
                            _regs.Ea1 = dop.Address;
                            _engine.Mem.ChannelRead(_regs.Dmm, dop.Address, 4, out uint most, OperandAlt(in dop));
                            return most;
                        }
                        _orbHalfDone = false;
                        _orbCursor = idx + 1;
                        _engine.Mem.ChannelRead(_regs.Dmm, dop.Address + 4, 4, out uint least, OperandAlt(in dop));
                        // EA1 advance-on-completion: the next MEMORY operand's
                        // EA (skip register/constant operands - they own no EA).
                        for (int n = idx + 1; n < _opCount; n++)
                        {
                            if (_ops[n].Kind == BOperandKind.Memory)
                            {
                                _regs.Ea1 = _ops[n].Address;
                                break;
                            }
                        }
                        return least;
                    }
                    case BOperandKind.Constant:
                        // ── Milestone 20 (item 100, the pair-shape arm): a
                        // constant D operand mirrors the register two-step -
                        // step 1 = the MOST word, step 2 = the LEAST (op1's
                        // 001157B-style second ORB). The OR-logic ALSO parks
                        // the least on the XBL latch at step 1: an op2
                        // constant never gets its second step (the microcode
                        // consumes op2's least from the latch - D ADD3's
                        // 001160B MV,DTOXBL read is stale-EA for a constant
                        // and is overwritten by this delivery, which runs
                        // AFTER it in word order). On completion EA1 advances
                        // to the next MEMORY operand (a constant owns no EA) -
                        // what parks EA1 on a memory op2 for its least fetch
                        // when op1 was the constant. Widths per Table 13 row
                        // D: :D NC, :W/:F 32LZ (ConstantLeast = 0); :S/:B/:H
                        // CDF - convert the sign-extended integer constant to the
                        // 64-bit float pair (2026-09-05, the pair-shape twin of
                        // the fix at the single-step arm above). ──
                        uint dopMost = dop.Constant;
                        uint dopLeast = dop.ConstantLeast;
                        if (dop.ConstWidth < 4)
                        {
                            Float500.PairFromInt32(unchecked((int)dop.Constant), out dopMost, out dopLeast);
                        }
                        if (!_orbHalfDone)
                        {
                            _orbHalfDone = true;
                            _regs.XblLatch = dopLeast;
                            return dopMost;                     // MOST
                        }
                        _orbHalfDone = false;
                        _orbCursor = idx + 1;
                        for (int n = idx + 1; n < _opCount; n++)
                        {
                            if (_ops[n].Kind == BOperandKind.Memory)
                            {
                                _regs.Ea1 = _ops[n].Address;
                                break;
                            }
                        }
                        return dopLeast;                    // LEAST (CDF-converted when narrow)
                    default:
                        throw new NotImplementedException(
                            $"ORB at CS {Convert.ToString(csAddress, 8)}B: opcode {Convert.ToString(Opcode, 8)}B decoded no B operand");
                }
            }
            _orbCursor = idx + 1;
            // ── An ORB DELIVERY ADVANCES THE NPC LATCH to the end of the
            // operand it consumed (2026-08-19). NPC is the prefetch's
            // consumption pointer; P only follows it where a word asks, through
            // AD,PC. This is what makes CALLG's return address come out right,
            // and the CALL family is the only place it is observable:
            //   CALL   000317B PRF,PCONT -> 002341B `A,P D,AM#36` PRF,PCONT
            //   CALLG  000320B ORB PRF,PCONT -> 002342B `A,P D,AM#36` NEXT
            // CALL gets TWO PCONT steps for its two operand-stream parts
            // (inline address + count), CALLG only ONE - its entry word spends
            // its other consumption on the ORB that fetches the TARGET. Both
            // then reach 002344B `AD,PC ... PRF,CLEAR`, which loads the NPC
            // latch into P, and 002345B `A,P D,L` captures it as the return
            // address. Without this the CALLG return address stayed at the
            // COUNT OPERAND'S OWN ADDRESS - MEASURED in the real boot, where
            // SINTRAN's swapper returned to 0x08001431 (the count byte of
            // `b5 48 00` at PSEG 0x142F) instead of 0x08001432, and executed
            // the count byte 00 as an opcode. AM#36 keeps the count operand's
            // address either way: 002341B/002342B read A,P, and P is only
            // moved by the PCONT steps, not by this latch.
            _regs.NpcLatch = _ops[idx].End;
            ref DecodedOperand op = ref _ops[idx];
            switch (op.Kind)
            {
                case BOperandKind.Register:
                    // Use the OPERAND's own decode type, not the row's (2026-09-04).
                    // For most rows these are the same value. They differ exactly
                    // where a row carries a per-operand type rule, and AXI is the
                    // case that exposed it: ND-05.009.4 12.1 types it
                    // `tn AXI <a/r/t>,<i/r/W>`, so on `Fn AXI` the row is F but the
                    // second operand - the integer exponent - is W. The decode
                    // already recorded that in op.Typ (RowFlags.WordOperandsAfterFirst
                    // is on the row); the delivery then read the row's F and fetched
                    // the exponent from the FLOAT file AM#m instead of X#m.
                    if (op.Typ == 1)
                    {
                        // TYP,F register-mode operand: AM#m (milestone 7).
                        return _regs.Am[op.Reg - 1];
                    }
                    return _regs.X[op.Reg - 1];
                case BOperandKind.Constant:
                    if (op.ConstWidth == 8)
                    {
                        // An 8-byte :D constant on a non-D row is Table 13's
                        // IOS (illegal operand specifier) trap - not modeled.
                        throw new NotImplementedException(
                            $"ORB at CS {Convert.ToString(csAddress, 8)}B: :D constant on a non-double row "
                            + "(Table 13 IOS trap not modeled)");
                    }
                    if (op.Typ == 1 && op.ConstWidth < 4)
                    {
                        // ── CF, the single-precision twin of CDF (2026-09-05).
                        // Table 13 row F: a :S/:B/:H constant given to an F-typed
                        // instruction is "convert to float", exactly as row D's is
                        // "convert to double float". The narrow constant is an
                        // integer (the same table's SX rows sign-extend it), so the
                        // conversion is Float500.FromInt32.
                        //
                        // Found by measuring what the microcode's own log routine
                        // does at 1.0: `F1 alog2 $0x40400000` returns EXACTLY zero
                        // with Z set - the routine is exact there - while the
                        // corpus's `F1 alog2 $1` came back -257, which is
                        // log2(2^-257), i.e. the raw bit pattern 0x00000001 read as
                        // a denormal instead of the integer 1 converted to 1.0.
                        return Float500.FromInt32(unchecked((int)op.Constant));
                    }
                    return op.Constant;
                case BOperandKind.Memory:
                {
                    if (Memory == null)
                    {
                        throw new NotImplementedException(
                            $"ORB memory operand at CS {Convert.ToString(csAddress, 8)}B: no IMicroMemory attached");
                    }
                    // Access width from the operand's DECODE type (W/F = 4 bytes,
                    // HW = 2, BY = 1) - the row's OR type everywhere except the
                    // RIOM shape, whose word-typed ops 1+3 read 4 bytes
                    // (RowFlags.IoWordOperands; op.Typ remarks). The value
                    // arrives right-aligned, zero-extended - the
                    // ALU's TYP width mask computes the flags over the same width.
                    // Milestone 11 note: for the STRING instructions the map row's
                    // OR type IS the 32-bit descriptor-count width (their bodies
                    // never read ORT - the element type is baked into each
                    // per-variant body), so this width rule holds for them too.
                    // A first attempt to size this read by the consuming WORD's
                    // TYP instead broke RIOM (whose ORB words are also TYP-less
                    // but need the OR'ed HW width) - reverted; the map row is
                    // the authority. Milestone 6: through the DMM channel. A
                    // fault here can only happen if the TSB changed since the
                    // decode probe - the value is 0 and the latched fault
                    // restarts the instruction anyway.
                    // ── Milestone 11: EA1 tracks the operand being CONSUMED.
                    // The string entries use `AA,EA1 + DPARG 4` in the SAME word
                    // as their ORB to fetch descriptor word 2 (base address) -
                    // op1's at the entry (000665B+), op2's inside the 005101B
                    // sub - so the prefetch must drive EA1 with the delivered
                    // operand's EA at delivery time (the Tick reads B before the
                    // address arithmetic runs). Same rule ConsumeEa1Read already
                    // applied to the B,EA1 address consumption (RIOM). Register/
                    // constant deliveries leave EA1 alone. ──
                    if (_swapShape)
                    {
                        // ── SWAP (RowFlags.SwapOperands): the ONE shape where
                        // the two EA latches must hold DIFFERENT operands at
                        // the same time, because the body writes both of them:
                        //   002016/ ... ORD ORMEM=1 MEMWR=1 ... PASSAA AA,EA2
                        //   002017/ ... ORD ORMEM=1 MEMWR=1 ... PASSAA AA,EA1
                        // So EA1 must still hold operand 1 while EA2 holds
                        // operand 2. That is what the EA1INH bits on the
                        // delivering words buy: the entry (000241B `42015,0`)
                        // and the second-operand word (002015B `40000,0`) both
                        // carry EA1INH, so only EA2 ever advances and EA1 keeps
                        // the decode-time value = operand 1's address. Same
                        // advance-and-inhibit machinery as the D-twin XBL shape
                        // (item 97); the plain "latch the operand being
                        // consumed" rule below would put operand 2 in BOTH.
                        //
                        // ── BUT ONLY ON A WORD THAT ACTUALLY ADVANCES (2026-09-21).
                        // The look-ahead models "the presentation hardware loads the EA
                        // latches with the operand it is about to present", so it is only
                        // right on a word carrying PRF,PCONT. The store's three SWAP
                        // entries say which those are:
                        //   000240/ D,AM#20 ORB TYP,BY JMP 001775 W,PMEM
                        //   000241/ D,AM#20 ORB ORT JMP 002015 PRF,PCONT W,PMEM ST,SAVA EA1INH
                        //   000242/ D,AM#20 ORB     JMP 002015 PRF,PCONT W,PMEM ST,SAVA EA1INH
                        // 000241B/000242B present operand 1 AND step to operand 2 in the
                        // SAME word - which is exactly why they carry EA1INH. BI SWAP's
                        // 000240B only delivers operand 1 and jumps; its advance happens
                        // later at 001776B, which carries its own EA1INH. So on the BI
                        // entry there is nothing to look ahead to, and decode has already
                        // put operand 1 in EA1 and operand 2 in EA2.
                        // MEASURED (BiSwapMicrowordTrailTests): without this gate EA1 read
                        // 060A0 (operand 2) from 001775B onward, so 002014B's
                        // `MEM,WR1 AA,EA1` wrote operand 1's byte into operand 2's address,
                        // and 002007B's aliasing compare (AM#22 against EA1) then matched,
                        // firing 002010B's same-byte fix-up too. Both unexplained BI SWAP
                        // divergences were that one value; the saved conditions were right
                        // all along.
                        for (int n = pcont ? idx + 1 : _opCount; n < _opCount; n++)
                        {
                            if (_ops[n].Kind == BOperandKind.Memory)
                            {
                                if (!ea1Inh)
                                {
                                    _regs.Ea1 = _ops[n].Address;
                                }
                                if (!ea2Inh)
                                {
                                    _regs.Ea2 = _ops[n].Address;
                                }
                                break;
                            }
                        }
                        _engine.Mem.ChannelRead(_regs.Dmm, op.Address, ElementSize(op.Typ), out uint sv, OperandAlt(in op));
                        return sv;
                    }
                    _regs.Ea1 = op.Address;
                    // Milestone 14: EA2 latches too - the BMOVE memory-source
                    // arm ORBs the destination operand (003215B, value unused)
                    // and reads its EA back through B,EA2 on the NEXT word
                    // (003216B), before any AA-latch rewrite. Same
                    // invisibility argument as the ConsumeEa1Read latch.
                    _regs.Ea2 = op.Address;
                    _engine.Mem.ChannelRead(_regs.Dmm, op.Address, ElementSize(op.Typ), out uint v, OperandAlt(in op));
                    return v;
                }
                default:
                    throw new NotImplementedException(
                        $"ORB at CS {Convert.ToString(csAddress, 8)}B: opcode {Convert.ToString(Opcode, 8)}B decoded no B operand");
            }
        }

        /// <summary>
        /// ORD delivery: write the result to the instruction's register
        /// destination. W writes the full 32 bits of X#n. BY/HW register writes
        /// ZERO-FILL the upper part: ND-05.009.4 §7.4 ("When the data type is
        /// BI, BY, or H, the upper part of the register is zero filled" -
        /// repeated per instruction, e.g. 10.21-10.23; the functional CPU's
        /// InstructionHelpers implements the same rule) - the ALU result is
        /// already width-masked by TYP, so a full 32-bit write IS the zero-fill
        /// (ORACLE-CONFIRMED, milestone 3c: BY/H load/add/sub/logical/NEG/INV
        /// match the functional CpuND500). An F-typed ORD writes the float
        /// register AM#n - plain-ALU results (Fn CLR entry 000140B `ALU,FZRO
        /// ORD TYP,F`) and, since milestone 7, the external ARITH unit's XRES
        /// deliveries (F+ - F* F/).
        /// </summary>
        public void WriteRegisterD(uint value, int csAddress)
        {
            WriteRegisterD(value, csAddress, -1);
        }

        /// <summary>
        /// ORD delivery with the delivering WORD's data type (A1, 2026-09-02).
        /// The float-versus-X routing used the ROW type alone, and a convert
        /// row's type is its SOURCE type: D BYCONV's tail 002726B <c>BSEL=700
        /// ORD TYP,BY ... XRES</c> then wrote the byte into AM#n as well as X#n
        /// (measured: A2 = 3 where the functional CPU leaves it 0). An explicit
        /// non-W TYP on the word decides; a word with no TYP field (which reads
        /// as W, 0) falls back to the row type, so the F rows whose collect
        /// words carry no TYP keep their float destination. NOTE the fallback
        /// leaves an F/D-source convert with a W-typed tail (002736B, F WCONV
        /// to a register) still routed by the row type - untested, unchanged.
        /// </summary>
        /// <param name="value">The result to write.</param>
        /// <param name="csAddress">The delivering microword's address (diagnostics).</param>
        /// <param name="wordTyp">The word's resolved TYP (0 = W, 1 = F, 2 = HW,
        /// 3 = BY), or -1 when the caller does not know it.</param>
        public void WriteRegisterD(uint value, int csAddress, int wordTyp)
        {
            RequireInstruction(csAddress);
            if (Board.Active)
            {
                Board.WriteD(value);
                return;
            }

            // An explicit non-W TYP on the delivering word decides; a word with no
            // TYP field routes by the row's DESTINATION type (MapRow.DestTyp).
            // Both halves were measured on 2026-09-02: the F/D->W convert collect
            // 002736B `BSEL=700 ORD MEM,RD1 ...` has no TYP and is a W write (the
            // row-type rule sent it to the float register), and F/'s divide-by-zero
            // arm 001276B has no TYP and is an F write (the word-only rule sent it
            // to X). The destination type is the only thing that separates them.
            bool floatDest = wordTyp > 0 ? wordTyp == 1 : (DestOrTyp == 1 || DestOrTyp == MapRow.DestTypDouble);
            // A DOUBLE destination (MapRow.DestTypDouble): the first ORD write is
            // the most half, the second the least - the convert grid's F DCONV
            // delivers through 002737B `BSEL=700 ORD TYP,F` then 002740B `B,AM#5
            // ORD` (the zero least word), with nothing on the words themselves
            // to tell the halves apart. Same ordering the D LOOPI/LOOPD tails use.
            if (DestOrTyp == MapRow.DestTypDouble && !StoreShape)
            {
                int reg = -1;
                if (OperandDest)
                {
                    int ddi = DestIndex;
                    if (_opCount > ddi && _ops[ddi].Kind == BOperandKind.Register)
                    {
                        reg = _ops[ddi].Reg - 1;
                    }
                }
                else if (RegisterNumber != 0)
                {
                    reg = RegisterNumber - 1;
                }
                if (reg >= 0)
                {
                    if (_ordPairIndex == 0)
                    {
                        _regs.Am[reg] = value; RegisterWriteTrace?.Invoke($"Am[{reg}]:={value:X8} at {Convert.ToString(csAddress, 8)}B (double dest, most)");
                    }
                    else
                    {
                        _regs.Al[reg] = value;
                    }
                    _ordPairIndex++;
                }
                return;
            }
            if (StoreShape)
            {
                // Guide ch.4: ORD = "Select register destination (IF ANY)".
                //
                // CORRECTED 2026-08-22. This used to return unconditionally, on
                // the assumption that "a store instruction has no register
                // destination - the store's actual destination is handled by the
                // ORMEM memory request". That holds only while every store the
                // engine has run had a MEMORY destination, which was true until
                // cpu-stat executed `ote1=: r4` at 0x080047A9.
                //
                // A store's destination is its macro OPERAND, and that operand
                // can be a REGISTER. The `ORD ... MEM,RD1 MEMWR=1` pairing in the
                // store bodies is the hardware's "deliver to the macro
                // destination, whichever kind it is" idiom: the OR-logic routes
                // the value to the register file OR to memory. It never does
                // both, and it must do ONE.
                //
                // With the old unconditional return, a register-destination store
                // wrote NOTHING to the register and still issued its memory
                // cycle - at an EA that was never latched, because EA1/EA2 only
                // latch for MEMORY operands (see the ORB consume path). The stale
                // EA2 from a previous instruction was written instead. That is
                // silent memory corruption: `ote1=: r4` appeared to work purely
                // because the stale address happened to be mapped, and only the
                // next such store four bytes later (`ote2=: r4`) hit an unmapped
                // page and raised the fault that exposed it.
                // The register half is NOT done here: it is routed through
                // ExecuteOrMemRequest from the memory-request site, which already
                // owns the correct register-destination routing (including the
                // TYP,F case that targets AM#m instead of X). See the guard in
                // CpuND500UC.ExecuteMemoryRequest.
                return;
            }
            if (OperandDest)
            {
                if (_registerFieldOrd)
                {
                    // RowFlags.RegisterFieldDest (milestone 13 - UDIV): ORD
                    // delivers Rn even though the row is OperandDest. The
                    // quotient words' ORD lands on Rn TRANSIENTLY and the
                    // remainder word (001420B) overwrites it - the register-
                    // mode destination operand gets its quotient from the
                    // same-word memory-request redirect instead.
                    //
                    // 2026-09-04: route by the DESTINATION TYPE. This arm was
                    // written for Wn UDIV, the only RegisterFieldDest row there
                    // was, and UDIV is an integer instruction - so it wrote X#n
                    // unconditionally. Fn REM (177130B-177133B -> entry 000246B,
                    // whose entry word is character-for-character UDIV's 000134B)
                    // is the same shape with an F destination, and its remainder
                    // was landing in the INTEGER register I<n>, clobbering it,
                    // while A<n> was never written. The 480 ARITHMETIC_rem
                    // goldens hid it because that corpus is degenerate - every
                    // vector divides 0.0 by 0.0, so the value written is 0 and
                    // the golden's i1 is 0 as well, two wrongs agreeing.
                    // UDIV is unaffected: its row is TypW, so floatDest is false.
                    if (floatDest)
                    {
                        _regs.Am[RegisterNumber - 1] = value; RegisterWriteTrace?.Invoke($"Am[{RegisterNumber - 1}]:={value:X8} at {Convert.ToString(csAddress, 8)}B (WriteRegisterD regfield float)");
                    }
                    else
                    {
                        _regs.X[RegisterNumber - 1] = value; RegisterWriteTrace?.Invoke($"X[{RegisterNumber - 1}]:={value:X8} at {Convert.ToString(csAddress, 8)}B (WriteRegisterD regfield int)");
                    }
                    return;
                }
                // Operand-is-destination shape (STZ/SET1/INCR/DECR): the only
                // register destination is a REGISTER-MODE operand; a memory
                // operand's write is the same word's ORMEM request (see
                // MapRow.OperandDest). The ORMEM register redirect writes the
                // same masked value - the double write is harmless and keeps
                // both delivery paths honest.
                int di = DestIndex;
                if (_opCount > di && _ops[di].Kind == BOperandKind.Register)
                {
                    if (_doubleXbl)
                    {
                        // ── Milestone 19 (INFERRED item 99): the LOOPI/LOOPD
                        // write-back tail's TWO plain ORD words deliver the
                        // register-mode D index in halves, in order - 002251B/
                        // 002266B carry the MOST word (B,AM#20) and 002252B/
                        // 002267B the LEAST (B,AL#20), so the first ORD of the
                        // instruction writes AM#m and the second AL#m. ──
                        if (_ordPairIndex == 0)
                        {
                            _regs.Am[_ops[di].Reg - 1] = value; RegisterWriteTrace?.Invoke($"Am[{_ops[di].Reg - 1}]:={value:X8} at {Convert.ToString(csAddress, 8)}B (WriteRegisterD opdest)");
                        }
                        else
                        {
                            _regs.Al[_ops[di].Reg - 1] = value;
                        }
                        _ordPairIndex++;
                        return;
                    }
                    if (floatDest)
                    {
                        _regs.Am[_ops[di].Reg - 1] = value; RegisterWriteTrace?.Invoke($"Am[{_ops[di].Reg - 1}]:={value:X8} at {Convert.ToString(csAddress, 8)}B (WriteRegisterD opdest)");         // F operand register (milestone 7)
                    }
                    else
                    {
                        _regs.X[_ops[di].Reg - 1] = value; RegisterWriteTrace?.Invoke($"X[{_ops[di].Reg - 1}]:={value:X8} at {Convert.ToString(csAddress, 8)}B (WriteRegisterD opdest int)");
                    }
                }
                return;
            }
            if (RegisterNumber == 0)
            {
                throw new NotImplementedException(
                    $"ORD at CS {Convert.ToString(csAddress, 8)}B: opcode {Convert.ToString(Opcode, 8)}B has no register field");
            }
            if (floatDest)
            {
                // TYP,F register destination: the 32-bit float register AM#n
                // (macro A1-A4). Reached by Fn CLR (000140B) - a plain ALU FZRO.
                _regs.Am[RegisterNumber - 1] = value; RegisterWriteTrace?.Invoke($"Am[{RegisterNumber - 1}]:={value:X8} at {Convert.ToString(csAddress, 8)}B (WriteRegisterD regfield)");
                return;
            }
            // TYP W/HW/BY: X#n. The value is width-masked by the ALU, so BY/H
            // writes zero-fill the upper part per §7.4 (see the method remarks).
            _regs.X[RegisterNumber - 1] = value; RegisterWriteTrace?.Invoke($"X[{RegisterNumber - 1}]:={value:X8} at {Convert.ToString(csAddress, 8)}B (WriteRegisterD fallback int)");
        }

        /// <summary>
        /// ORD PAIR delivery (milestone 19 - the D-twin XBL shape): an XRES
        /// DOUBLE result reaching ORD writes the 64-bit D register pair -
        /// AM#n := most, AL#n := least (D MULAD's 002137B `ORB ORD EX,ASUM
        /// DOUBLE XRES` writes Rn := SA + op2 as a pair; the underflow arm
        /// 002141B shares the shape). The macro D registers D1-D4 are the
        /// AM#0-3:AL#0-3 pairs (guide ch.2 "AM#0:AL#0 = D1 register" + the
        /// context-table pin). An OperandDest row's pair lands on the
        /// register-mode destination operand instead (no executed path - the
        /// LOOPI/LOOPD tails use the two half writes - but the routing
        /// mirrors <see cref="WriteRegisterD(uint, int, int)"/> for honesty).
        /// </summary>
        public void WriteRegisterDPair(uint most, uint least, int csAddress)
        {
            WriteRegisterDPairCore(most, least, csAddress);
        }

        /// <summary>
        /// ORD delivery of the LEAST half only (2026-09-02): the type-conversion
        /// grid's ->D cells deliver their pair in TWO words, 002772B <c>BSEL=700
        /// ORD TYP,F ... DOUBLE XRES</c> (most) then 002773B <c>BSEL=704 ORD TYP,F
        /// ... DOUBLE XRES</c> (least) - an F-typed ORD reading the external
        /// result's LEAST register targets AL#n. Before this route existed the
        /// second word overwrote AM#n with the least word (measured: every
        /// ->D convert delivered A2 = 0 for a small integer).
        /// </summary>
        /// <param name="least">The least word.</param>
        /// <param name="csAddress">The delivering microword's address (diagnostics).</param>
        public void WriteRegisterDLeast(uint least, int csAddress)
        {
            RequireInstruction(csAddress);
            if (StoreShape)
            {
                return;
            }
            if (OperandDest)
            {
                int di = DestIndex;
                if (_opCount > di && _ops[di].Kind == BOperandKind.Register)
                {
                    _regs.Al[_ops[di].Reg - 1] = least;
                }
                return;
            }
            if (RegisterNumber == 0)
            {
                throw new NotImplementedException(
                    $"ORD least at CS {Convert.ToString(csAddress, 8)}B: opcode {Convert.ToString(Opcode, 8)}B has no register field");
            }
            _regs.Al[RegisterNumber - 1] = least;
        }

        // The pair write proper; the documented public wrapper sits above the
        // least-half route (a 2026-09-02 insertion put the two out of order).
        private void WriteRegisterDPairCore(uint most, uint least, int csAddress)
        {
            RequireInstruction(csAddress);
            if (StoreShape)
            {
                return;                 // no register destination (see WriteRegisterD)
            }
            if (OperandDest)
            {
                // 2026-09-04: the RegisterFieldDest route, which this method did
                // not have at all. Dn REM (177134B-177137B -> entry 000247B) is
                // an OperandDest row whose REMAINDER goes to the opcode's own
                // register pair, not to the destination operand (002124B), so
                // without this the pair remainder was dropped on the floor.
                // Same reasoning as the single-word arm in WriteRegisterD.
                if (_registerFieldOrd && RegisterNumber != 0)
                {
                    _regs.Am[RegisterNumber - 1] = most; RegisterWriteTrace?.Invoke($"Am[{RegisterNumber - 1}]:={most:X8} at {Convert.ToString(csAddress, 8)}B (pair regfield)");
                    _regs.Al[RegisterNumber - 1] = least;
                    return;
                }
                int di = DestIndex;
                if (_opCount > di && _ops[di].Kind == BOperandKind.Register)
                {
                    _regs.Am[_ops[di].Reg - 1] = most; RegisterWriteTrace?.Invoke($"Am[{_ops[di].Reg - 1}]:={most:X8} at {Convert.ToString(csAddress, 8)}B (pair opdest)");
                    _regs.Al[_ops[di].Reg - 1] = least;
                }
                return;
            }
            if (RegisterNumber == 0)
            {
                throw new NotImplementedException(
                    $"ORD pair at CS {Convert.ToString(csAddress, 8)}B: opcode {Convert.ToString(Opcode, 8)}B has no register field");
            }
            _regs.Am[RegisterNumber - 1] = most; RegisterWriteTrace?.Invoke($"Am[{RegisterNumber - 1}]:={most:X8} at {Convert.ToString(csAddress, 8)}B (pair regfield)");
            _regs.Al[RegisterNumber - 1] = least;
        }

        /// <summary>
        /// ORA PAIR delivery (milestone 19): the instruction's D register
        /// operand as a 64-bit pair for a DOUBLE external operation - D
        /// MULAD's 002135B `ORA ORB EX,MULA DOUBLE` multiplies the Rn pair
        /// by the op1 pair. Most = AM#n, least = AL#n (the same 'A,A#n
        /// double select the explicit A,AM#n reads use - TryReadDoublePairA's
        /// OR-delivered twin).
        /// </summary>
        public void ReadRegisterAPair(int csAddress, out uint most, out uint least)
        {
            if (Board.Active)
            {
                Board.ReadAPair(out most, out least);
                return;
            }

            RequireInstruction(csAddress);
            if (RegisterNumber == 0)
            {
                throw new NotImplementedException(
                    $"ORA pair at CS {Convert.ToString(csAddress, 8)}B: opcode {Convert.ToString(Opcode, 8)}B has no register field");
            }
            most = _regs.Am[RegisterNumber - 1];
            least = _regs.Al[RegisterNumber - 1];
        }

        /// <summary>
        /// Decodes the instruction at <paramref name="address"/>: opcode, map
        /// entry, register field, data type and the operand bytes the map row's
        /// shape declares. Sets P to the instruction start (the ND-500 P register
        /// addresses the CURRENT instruction).
        /// </summary>
        private void Decode(uint address, int csAddress)
        {
            if (Memory == null)
            {
                throw new NotImplementedException(
                    $"Prefetch at CS {Convert.ToString(csAddress, 8)}B: no IMicroMemory attached (program memory required)");
            }

            // Keep the address of the instruction that handed control here BEFORE
            // overwriting it - see PreviousInstructionStart.
            PreviousInstructionStart = InstructionStart;
            InstructionStart = address;
            BodyInFlight = true;                        // ends only at a process switch
            AdPcSeen = false;
            // The trap-handler dispatch (011626B) decodes ENTT without moving
            // P, so the fault-restart point stays on the trapping instruction.
            if (csAddress != 0x1396)
            {
                FaultRestartStart = address;
                // SP, the hardware SAVED-P latch - see the KNOWN GAP note below, now closed.
                _regs.Sp = address;
            }
            // A real decode supersedes any re-parse resume latch: from here on
            // InstructionStart describes THIS prefetch run (see
            // ReparseResumeStart).
            ReparseResumeStart = 0;
            _decodeStateProcess = _currentProcess;      // detector only
            // ── KNOWN GAP, deliberately left unmodelled: SP, the hardware
            // SAVED-P latch (DETAILS at 011074B: `A,SP => SAVED P`). NO
            // microword anywhere in CONT-STORE-10611 writes it - it is loaded
            // by hardware - yet the microcode READS it in five places, every
            // one a resume-address decision:
            //   011074B  A,SP D,DP  -> the "P := DP" sub, i.e. resume AT SP
            //   011103B / 011115B   A,SP D,AM#20  (twice the microcode loads P
            //                       and then deliberately overwrites it with SP)
            //   011121B  A,SP D,AM#21
            //   012417B  A,SP B,AM#36 D,DP C,ALU  -> choose the CALL anchor or SP
            // Regs.Sp is declared and read at A,SP but never written, so all
            // five decisions see 0. That is certainly wrong.
            //
            // TRIED 2026-08-20 and REVERTED: `_regs.Sp = address;` here, i.e.
            // latch at every macro decode. The argument was 012417B, which
            // CHOOSES between SP and AM#36 - and since AM#36 is proven
            // mid-instruction, SP should be the instruction BOUNDARY. The
            // package suite stayed 268/0, but the boot was byte-for-byte
            // unchanged (same ILLEGAL INSTRUCTION, trap 41B) because our fault
            // path goes through 011076B, which reads P, not 011074B. Worse, the
            // context trail then showed SP=0xF80000FF for long stretches - the
            // segment-31 trampoline, latched from a decode that FAULTED, which
            // real hardware would not save as "saved P".
            //
            // So the latch TIMING is unknown and no executed path tests it.
            // Shipping it would be an unverified model that changes nothing
            // observable. Left at 0 until a path actually consumes SP, or until
            // the latch condition is read out of the hardware documentation.
            //
            // CLOSED 2026-09-19 (T2.1): a path now consumes it. With TRAPINF bit 1
            // (DMM locked by a WRITE, Registers.TrapInf) the sorter's 011046 goes
            // to 011102, and 011103 `A,SP D,AM#20` then 011104 `DP := AM#20`, JSR
            // 010460 make SP the restart address. With SP left at 0, 11 package
            // tests restarted a faulted store at P = 0 (illegal entry 000453, 41B).
            // SP is latched here, at the same point and with the same ENTT
            // exception (CS 011626B) as FaultRestartStart - the start of the
            // instruction being executed. Measured: the package suite passes with
            // the latch alone and with the latch plus the write bit. The earlier
            // 0xF80000FF worry (a latch from a decode that faulted) is not
            // answered by this; watch for it in the SINTRAN-lane runs.
            // P-WINDOW (2026-09-02): when armed, record only in-range instructions
            // (the loader's own, not the swapper's - see MacroTrailWindowLow).
            bool inWindow = MacroTrailWindowLow > MacroTrailWindowHigh
                || (address >= MacroTrailWindowLow && address <= MacroTrailWindowHigh);
            if (!_macroTrailFrozen && inWindow)
            {
                _macroTrail[_macroTrailCount % _macroTrail.Length] = address;
                _macroTrailB[_macroTrailCount % _macroTrail.Length] = _regs.B;
                _macroTrailR[_macroTrailCount % _macroTrail.Length] = _regs.R;
                _macroTrailW1[_macroTrailCount % _macroTrail.Length] = _regs.X[0];
                _macroTrailOp[_macroTrailCount % _macroTrail.Length] = 0;     // filled in at the map lookup below
                _macroTrailCount++;
            }
            // AM#10 (Am[8]) is the process the context tables have LOADED -
            // 011500B `AM#10 := AM#22` sets it at the end of every switch.
            if (UserTrailProcess >= 0 && _regs.Am[8] == (uint)UserTrailProcess
                && _userTrail.Count < 900)
            {
                _userTrail.Add($"{address:X8} B={_regs.B:X8} L={_regs.L:X8}");
            }
            _regs.P = address;
            // NPC (the prefetch consumption pointer AD,PC transfers into P) tracks
            // P at every decode/PCONT step; AD,NPC overrides it with the
            // address-arithmetic output (the context-load pair 010460/010461).
            _regs.NpcLatch = address;
            _decodeFault = false;
            Board.Release();
            _reparseMode = false;                   // a real decode ends any re-parse (milestone 9)

            // Opcode: 1 byte below 0xFC, else 2 bytes big-endian (ND-05.009.4).
            // Instruction-stream bytes go through the IMM channel (milestone 6);
            // an unmapped page latches the fault and aborts the decode.
            uint at = address;
            int firstByte = (int)ReadInstr(at, 1);
            at++;
            int opcode = firstByte;
            if (!_decodeFault && firstByte >= 0xFC)
            {
                opcode = (firstByte << 8) | (int)ReadInstr(at, 1);
                at++;
            }
            Opcode = opcode;

            // ── PSTAT's EP FIELD - THE COMPLEMENTED OPERATION CODE (2026-09-22) ──────────
            // NEC-01 3.17.1: PSTAT bits 0-10 = EP. "Bit 10 is 0: short operation code. Bits
            // 8-9 are then both zero. Bits 0-7 contain 252 different operation codes,
            // COMPLEMENTED... Bit 10 is 1: long operation code. Bits 0-9 contain 1024
            // different operation codes, COMPLEMENTED."
            // Until now Regs.Pstat was a latch that nothing ever wrote, so it always read 0.
            // NOTE (2026-09-28): the parenthesis that used to sit here - "that is fine for the
            // MON-call writer at 010506B, which tests bit 1 and wants the normal path" - does not
            // survive this change. Bit 1 is INSIDE EP, so once EP is written 010506B dispatches on
            // the complemented opcode like any other EP reader, and which arm it takes is no longer
            // fixed. It was never a privilege bit; see the A,XD,PSTAT case in CpuND500UC.
            // It silently broke D SFILL: 004266-004271 pick the A/E register
            // pair with a JMPREL whose arm index is `3 AND NOT PSTAT`, so a PSTAT of 0 always
            // chose the SAME arm. With EP complemented, `D1 SFILL` (long opcode 176620B, low
            // ten bits 0x190, complement 0x26F) yields arm 3 -> CAR 4... and D1 needs arm 0.
            // The arm is (3 AND NOT EP) = n, the register index, because the four opcodes
            // 176620B-176623B differ in exactly those two bits. See the D SFILL entry in
            // ND500UC docs/PLAN.md.
            // ONLY EP IS MODELLED. PCD, VLB, OPTYP, REGOP, CONOP, DESC, WR, PFIRST, DX,
            // SXSEL and DXSEL stay zero - nothing on an executed path has been shown to read
            // them, and inventing values for fields no measurement covers is how wrong state
            // gets baked in. Add them when a path is measured to need them, not before.
            _regs.Pstat = (_regs.Pstat & ~0x7FFu)
                | (firstByte >= 0xFC
                    ? (uint)(~opcode & 0x3FF) | (1u << 10)   // long: 10 bits + the long flag
                    : (uint)(~opcode & 0x0FF));              // short: 8 bits, 8-9 zero

            if (_decodeFault)
            {
                AbortDecode(at);
                return;
            }

            MapRow row = DispatchMap500.Lookup(opcode);
            // The trail entry for this decode was appended above, before the
            // opcode bytes were read; fill its opcode in now (2026-09-02) - but
            // ONLY if it was actually recorded (in window, not already frozen).
            // Then freeze here if this is the instruction asked for.
            bool wasRecorded = !_macroTrailFrozen
                && (MacroTrailWindowLow > MacroTrailWindowHigh
                    || (address >= MacroTrailWindowLow && address <= MacroTrailWindowHigh));
            if (wasRecorded)
            {
                _macroTrailOp[(_macroTrailCount - 1 + _macroTrail.Length) % _macroTrail.Length] = (ushort)opcode;
            }
            // Freeze on a PC anchor, or on a VALUE anchor (W1 == target). The value
            // check reads _regs.X[0] as it stands at this decode - the same W1 the
            // trail records above - so the frozen ring ends at the instruction where
            // the target value was live. See MacroTrailFreezeOnW1Enabled.
            if (!_macroTrailFrozen
                && (address == MacroTrailFreezeAt
                    || (MacroTrailFreezeOnW1Enabled && _regs.X[0] == MacroTrailFreezeOnW1Value)))
            {
                _macroTrailFrozen = true;
            }
            MapEntry = row.Entry;
            MapRowGrade = row.Grade;
            OrTyp = row.Typ;
            DestOrTyp = row.DestTyp;
            RegisterNumber = row.HasRegisterField ? (byte)((opcode & 3) + 1) : (byte)0;
            StoreShape = row.StoreShape;
            OperandDest = row.OperandDest;
            _destFirst = (row.Flags & RowFlags.DestFirstOperand) != 0;
            _registerFieldOrd = (row.Flags & RowFlags.RegisterFieldDest) != 0;   // milestone 13 (UDIV)
            _tableOperandLast = (row.Flags & RowFlags.TableOperandLast) != 0;   // 2026-09-04 (translate-table strings)
            _doublePair = (row.Flags & RowFlags.DoublePair) != 0;                // milestone 14 (D DIV3) - see the flag remarks
            _orbHalfDone = false;
            _doubleXbl = (row.Flags & RowFlags.DoubleXbl) != 0;                  // milestone 19 (D MULAD/LOOPI/LOOPD) - see the flag remarks
            _bitOperand = (row.Flags & RowFlags.BitOperand) != 0;                // P4 (BI TEST and the rest of the bit family)
            _swapShape = (row.Flags & RowFlags.SwapOperands) != 0;               // P5 (SWAP - both operands are destinations)
            _polyArgs = (row.Flags & RowFlags.PolyArgs) != 0;                    // POLY - run-time-length operand list
            _ordPairIndex = 0;
            IsEnterInstruction = (row.Flags & RowFlags.IsEnter) != 0;
            _opCount = 0;
            _orbCursor = 0;
            _pcontIndex = 0;
            _hasInline = false;
            _walkArmed = false;
            _branchArmed = false;
            // NOTE: the pending CALL-argument walk list (_walkOps/_walkCount/
            // _walkCursor) deliberately SURVIVES the decode - the CALL decodes it
            // and the ENTS at the target consumes it (the microcode equivalent of
            // the functional PendingCallArgAddresses). A new CallArgs decode
            // replaces it below.

            // The new fetch unit takes the instruction whole, or not at all. The flags of the old
            // unit are cleared then, so that nothing in the engine acts on them.
            if (Board.TryTake(address, opcode, out _decodeFault))
            {
                if (Board.StartsWithRegister)
                {
                    MapEntry = DispatchMap500.EntryForRegister(opcode, in row);
                }

                StoreShape = false;
                OperandDest = false;
                _destFirst = false;
                _registerFieldOrd = false;
                _tableOperandLast = false;
                _doublePair = false;
                _doubleXbl = false;
                _bitOperand = false;
                _swapShape = false;
                _polyArgs = false;
                _probeAddressOnly = false;
                _probeWrite = false;
                _datopWalkOverride = null;
                FallThrough = Board.Next;
                ByteEnd = Board.End;
                _regs.NpcLatch = Board.Next;
                HasInstruction = true;
                return;
            }

            if (_decodeFault)
            {
                AbortDecode(at);
                return;
            }

            switch (row.Shape)
            {
                case OperandShape.None:
                    break;

                case OperandShape.GeneralOperand:
                {
                    if ((row.Flags & RowFlags.InlineAddressFirst) != 0)
                    {
                        // CALL's bare inline 4-byte subroutine address (13.8:
                        // "a direct operand in the four bytes following the
                        // instruction code") - the A,XD,DISP source.
                        _inlineValue = ReadInstr(at, 4);
                        at += 4;
                        _inlineEnd = at;
                        _hasInline = true;
                    }
                    // OperandCount 0 = one operand (backward compatibility) -
                    // EXCEPT with an inline address part (milestone 9): ENTF's
                    // whole operand list IS the inline part (ND-05.009.4 13.10
                    // "ENTF <<address of local data area>>" - no general
                    // operands follow), so an inline row's count is literal.
                    int wanted = row.OperandCount == 0 && (row.Flags & RowFlags.InlineAddressFirst) == 0
                        ? 1 : row.OperandCount;
                    for (int i = 0; i < wanted && !_decodeFault; i++)
                    {
                        // Write-probe only the DESTINATION operand (milestone
                        // 10): op 0 for store/single-op RMW shapes, the LAST
                        // operand for the multi-operand OperandDest shape
                        // (MOVE's second operand) - probing a SOURCE as a
                        // write would raise spurious WRPV on read-only pages.
                        int destAt = (row.Flags & RowFlags.DestFirstOperand) != 0 ? 0 : wanted - 1;
                        // RowFlags.SecondOperandWriteProbe (2026-09-19): BMOVE's
                        // destination is its MIDDLE operand and the row is not
                        // OperandDest, so without this it probed as a read.
                        _probeWrite = (row.StoreShape && i == 0)
                            || (row.OperandDest && i == destAt)
                            || ((row.Flags & RowFlags.SecondOperandWriteProbe) != 0 && i == 1);
                        _probeAddressOnly = (row.Flags & RowFlags.FirstOperandAddressOnly) != 0 && i == 0;
                        // RowFlags.IoWordOperands (RIOM, milestone 11): ops 1+3
                        // decode as TYP,W - the manual types them /W (§16.23),
                        // and the swapper's word-entry count table (0x0802403C)
                        // is the byte-fact pin. Only the buffer operand (i == 1)
                        // follows the instruction's H type.
                        // RowFlags.WordOperandsAfterFirst (FREEB, 2026-09-04):
                        // operands after the first decode as TYP,W.
                        // RowFlags.SecondOperandByte (2026-09-04): SSCAN/SSPAN's
                        // mask is one BYTE - 004547B/004561B say `ORB TYP,BY`
                        // outright - while the row carries TypW for the string
                        // operands, so it was read four bytes wide.
                        int opTyp = ((row.Flags & RowFlags.IoWordOperands) != 0 && i != 1)
                            || ((row.Flags & RowFlags.WordOperandsAfterFirst) != 0 && i != 0)
                            || ((row.Flags & RowFlags.LastOperandWord) != 0 && i == wanted - 1) ? 0
                            : ((row.Flags & RowFlags.SecondOperandByte) != 0 && i == 1) ? 3
                            // RowFlags.ByteOperandsAfterSecond (SMVWH/SMVUN, 2026-09-20):
                            // the <mask> and <test> operands are BY - 003571B/003572B and
                            // 003606B/003607B are all `ORB TYP,BY` - while the row carries
                            // TypW for the two string descriptors.
                            : ((row.Flags & RowFlags.ByteOperandsAfterSecond) != 0 && i > 1) ? 3
                            // POLY's DEGREE operand is a BYTE - 002027B is `D,LC ORB TYP,BY`
                            // - while the row carries the instruction's F/D type for x and
                            // the coefficients.
                            : ((row.Flags & RowFlags.PolyArgs) != 0 && i == 1) ? 3
                            : OrTyp;
                        at = DecodeGeneralOperand(at, csAddress, opTyp, out _ops[i]);
                        _ops[i].End = at;
                        _opCount = i + 1;

                        // ── POLY: the list length is a RUN-TIME VALUE (RowFlags.PolyArgs).
                        // `tn POLY <x>,<m>,<c(m)>...<c(0)>` (ND-05.009.4 ch.12) carries m+1
                        // coefficients after the degree, so the count is only known once
                        // operand 1 has been read. The microcode reads it the same way -
                        // 002027B `D,LC ORB TYP,BY` puts the degree in the loop counter -
                        // and 002030B tests COND,CONOP, branching to 002352B when the degree
                        // is NOT a constant, so a non-constant degree is an illegal operand
                        // rather than something to guess at. We mirror that: only a constant
                        // extends the list.
                        if ((row.Flags & RowFlags.PolyArgs) != 0 && i == 1 && !_decodeFault)
                        {
                            if (_ops[1].Kind == BOperandKind.Constant)
                            {
                                int degree = (int)(_ops[1].Constant & 0xFF);
                                int total = 2 + degree + 1;
                                wanted = total <= _ops.Length ? total : _ops.Length;
                            }
                            // A non-constant degree leaves `wanted` at the row's 2, so the
                            // coefficient operands are never decoded and the microcode's own
                            // CONOP arm (002030B -> 002352B) is what reports it.
                        }
                    }
                    // RowFlags.FirstOperandAddressOnly, second half (2026-09-04).
                    // CHAIN's ENTRY word is `000372B A,XD,DLADDR D,AM#20` - it
                    // reads the DMM's latched logical address as its very first
                    // action, before any ORB. On the real machine only operand 1
                    // has been presented by then; the engine probes ALL operands
                    // at decode time, so the latch held operand 3's address and
                    // the instruction started from B+300 (measured: 0x212C where
                    // the golden has 0x2064). Re-present operand 1 last so the
                    // latch is right at dispatch. Operands 2 and 3 keep their
                    // fault probes - only the latch order changes, and
                    // PresentDataAddress issues no memory request.
                    if ((row.Flags & RowFlags.FirstOperandAddressOnly) != 0
                        && !_decodeFault && _opCount > 0
                        && _ops[0].Kind == BOperandKind.Memory)
                    {
                        _engine.Mem.PresentDataAddress(_ops[0].Address);
                    }
                    // ── RowFlags.DescriptorToData (2026-09-05): the BCD
                    // descriptor fetch, which is IMPLICIT on this machine.
                    // ND-05.009.4 p.340 - "both descriptors and numeric fields are
                    // always found in memory... Descriptor addressing is implicit"
                    // - so no microword asks for it, and the entry word simply
                    // expects it on the bus: 001022B is
                    // `ALU,AND A,XD,SARG SARG=000037 B,DATA`, the low five bits
                    // being the field width (p.339: word 0, bits 15-0; p.340
                    // bounds it 0..31 and makes zero a descriptor-range trap).
                    // Until this existed, B,DATA read a stale Regs.MemData and
                    // every packed instruction took the empty-operand abort
                    // regardless of its descriptor - the right answer for the
                    // wrong reason, and useless as evidence. ──
                    if ((row.Flags & RowFlags.DescriptorToData) != 0
                        && !_decodeFault && _opCount > 0
                        && _ops[0].Kind == BOperandKind.Memory)
                    {
                        _engine.Mem.ChannelRead(_regs.Dmm, _ops[0].Address, 4, out uint descriptor, false);
                        // Staged for the instruction body's B,DATA, so a clobber before it runs is a
                        // defect rather than a discarded read. Plan item 1.5.
                        _regs.StageMemData(descriptor);
                    }
                    // ── P4: the BIT (BI) operand class loads BMR at DECODE.
                    // The entry word is the FIRST microword of the
                    // instruction and it already reads A,BMR (000033B
                    // `ALU,AND A,BMR ORB TYP,BY COND,MZRO`), so nothing in
                    // the dispatched microprogram can have put the bit number
                    // there - the operand-fetch hardware must, exactly as it
                    // resolves the effective address. INFERRED placement,
                    // PROVEN value (see RowFlags.BitOperand).
                    // This is operand 1's mask, which the ENTRY word reads. It is
                    // no longer the whole story: BMR is RELOADED from each operand
                    // as the prefetch presents it - see the PRF,PCONT site above,
                    // where BI SWAP's save/restore around its PCONT proves the
                    // hardware clobbers BMR on presentation. The earlier note here
                    // said a multi-BI-operand instruction (BI MOVE 176013B, BI SWAP
                    // 176275B) "would need the microcode's own per-operand reload
                    // words ... so that case cannot arise yet". That was the wrong
                    // model AND it had become a reason not to map those opcodes.
                    // The microcode does not reload BMR itself; it SAVES and
                    // RESTORES it, which only makes sense if the hardware writes it.
                    if (_bitOperand && _opCount > 0 && !_decodeFault)
                    {
                        _regs.Bmr = _ops[0].BitNumber;
                    }
                    // COND,DATOP baseline: before the OR-logic has presented
                    // anything the class reported is operand 1's - what the
                    // LADDR family (000442B-000450B) and the operand-class arms
                    // (000141B/000457B) test, and identical to the decode-time
                    // latch this replaced. The presented index then follows each
                    // ORB delivery / address consume; the CALL argument walk
                    // overrides the flag outright (ConsumeWalkOperand).
                    _datopPresented = 0;
                    _datopWalkOverride = null;
                    // ── Milestone 19 (INFERRED item 95): the D-twin XBL entry
                    // shape latches EA1 at DECODE with the FIRST memory
                    // operand's EA - the entry words (000260B/000310B/000313B)
                    // read the D operand's LEAST word at `AA,EA1 + 4` BEFORE
                    // any ORB delivery, so EA1 must present it at dispatch.
                    // (SetMemoryOperand left the LAST memory operand's EA
                    // there - re-point it.) With no memory operand at all the
                    // stale EA1 stands: the entry read fetches garbage that
                    // the register-operand ORB delivery overwrites on the XBL
                    // latch (item 96).
                    // ── The SWAP shape needs the SAME decode-time EA1 rule and
                    // for the same reason: every word that could re-clock EA1
                    // carries EA1INH, so operand 1's address has to be there
                    // from the decode or the 002017B `PASSAA AA,EA1` write
                    // lands nowhere. (For SWAP it is not merely the FIRST
                    // memory operand but operand 1 specifically - with a
                    // register operand 1 the model has no address to hold and
                    // ExecuteSwapWrite refuses rather than guess.)
                    if ((_doubleXbl || _swapShape) && !_decodeFault)
                    {
                        for (int i = 0; i < _opCount; i++)
                        {
                            if (_ops[i].Kind == BOperandKind.Memory)
                            {
                                _regs.Ea1 = _ops[i].Address;
                                break;
                            }
                        }
                    }
                    // ── Milestone 14: the LOOPI/LOOPD trailing DIRECT
                    // displacement (RowFlags.TrailingDisp1/2) - a signed
                    // byte/halfword after the general operands, forming the
                    // prefetch branch target relative to the instruction
                    // START (functional Loopi.cs rule; the body's 002254B
                    // PRF,CEOPT arms the take decision and the exit's
                    // PRF,EOP consumes it - the same machinery as the plain
                    // `if` branches). ──
                    if ((row.Flags & RowFlags.TrailingDisp1) != 0 && !_decodeFault)
                    {
                        int d = (sbyte)ReadInstr(at, 1);
                        at++;
                        _branchTarget = (uint)((int)InstructionStart + d);
                    }
                    else if ((row.Flags & RowFlags.TrailingDisp2) != 0 && !_decodeFault)
                    {
                        int d = (short)ReadInstr(at, 2);
                        at += 2;
                        _branchTarget = (uint)((int)InstructionStart + d);
                    }
                    if ((row.Flags & RowFlags.CallArgs) != 0 && !_decodeFault)
                    {
                        // CALL/CALLG: the LAST decoded operand is the argument
                        // count; the argument operands follow and are DEFERRED to
                        // the ENTS walk (see the walk fields). A non-constant
                        // count leaves the list empty - the microcode's CONOP
                        // trap arm (002343 -> 002352) aborts before any walk.
                        // Argument EAs resolve at decode with data type W
                        // ("the arguments are always interpreted as word
                        // integer", ND-05.009.4 13.8 / the functional Call).
                        _walkCount = 0;
                        _walkCursor = 0;
                        // Milestone 9/10: record the re-parse anchor - what
                        // CALL's 002341B saves into AM#36 is P at that word =
                        // the COUNT OPERAND'S ADDRESS (the entry-word PCONT
                        // consumed the inline part; the fresh-start alignment
                        // rule makes this route-independent - see PcontStep).
                        // The MON writer's 010503B and the I-walk CALL restart
                        // 012337B both load it back into DP for the re-parse
                        // PRF,START. Also record the MAP OUTPUT - the restart
                        // re-dispatches it (see Start).
                        NotePending("CallArgs-decode", true);
                        _reparsePending = true;
                        _reparseCallB = _regs.B;   // D6: frame not yet pushed
                        _reparseOwnDispatchDue = true;      // the CALL's own JMPMAP comes first
                        _reparseAnchor = _opCount >= 2
                            ? _ops[_opCount - 2].End
                            : (_hasInline ? _inlineEnd : InstructionStart + 1);
                        _reparseArgsStart = _ops[_opCount - 1].End;
                        _reparseEntry = MapEntry;
                        _reparseGrade = row.Grade;
                        _reparsePcontStage = 0;
                        for (int k = 0; k < _opCount; k++)
                        {
                            _reparseOps[k] = _ops[k];
                        }
                        _reparseOpCount = _opCount;
                        _reparseHasInline = _hasInline;
                        _reparseInlineValue = _inlineValue;
                        _reparseInlineEnd = _inlineEnd;
                        if (_ops[_opCount - 1].Kind == BOperandKind.Constant)
                        {
                            int n = (int)(_ops[_opCount - 1].Constant & 0xFF);
                            for (int k = 0; k < n && k < _walkOps.Length && !_decodeFault; k++)
                            {
                                at = DecodeGeneralOperand(at, csAddress, 0 /* TYP,W */, out _walkOps[k], isCallArgument: true);
                                _walkOps[k].End = at;
                                _walkCount = k + 1;
                            }
                        }
                    }
                    break;
                }

                case OperandShape.BranchDisp1:
                {
                    // Sign-extended byte displacement, relative to the instruction
                    // START address (functional IfEqualGo + the manual's P semantics).
                    int disp = (sbyte)ReadInstr(at, 1);
                    at++;
                    _branchTarget = (uint)((int)InstructionStart + disp);
                    break;
                }

                case OperandShape.BranchDisp2:
                {
                    int disp = (short)ReadInstr(at, 2);
                    at += 2;
                    _branchTarget = (uint)((int)InstructionStart + disp);
                    break;
                }

                default:
                {
                    // BranchDisp4 (the long `go`).
                    int disp = (int)ReadInstr(at, 4);
                    at += 4;
                    _branchTarget = (uint)((int)InstructionStart + disp);
                    break;
                }
            }

            if (_decodeFault)
            {
                AbortDecode(at);
                return;
            }

            FallThrough = at;
            ByteEnd = at;               // the raw byte end (milestone 14, item 83 - see MarkDispatched)

            // Unconditional branch (`go`): the prefetch continues at the target -
            // the instruction the entry's PRF,EOP advances to IS the branch target
            // (no CEOPT/CEOPF arming; the mapped entry is a bare `JMPMAP PRF,EOP`
            // word). Modeled by making the target the fall-through.
            if (row.BranchAtDecode)
            {
                FallThrough = _branchTarget;
            }

            HasInstruction = true;
        }

        /// <summary>
        /// Element/access size in bytes for a TYP code (0=W 1=F 2=HW 3=BY - the
        /// microword TYP encoding): W/F = 4, HW = 2, BY = 1. Used for the memory
        /// operand access width and the post-index scaling factor (ND-05.009.4:
        /// "post-indexed addressing scales by element size"; matches the
        /// functional decoder's scale table).
        /// </summary>
        public static int ElementSize(int typ)
        {
            return typ switch
            {
                2 => 2,     // TYP,HW
                3 => 1,     // TYP,BY
                _ => 4,     // TYP,W / TYP,F
            };
        }

        /// <summary>
        /// Executes an ORMEM memory request (milestone 3b) - a memory request whose
        /// address, width and direction the OR-logic supplies from the decoded
        /// instruction (the MEM,RD / MEM,WR "OR'ed type" composites = MEMRQ +
        /// ORMEM (+ MEMWR), Appendix A rows 653/658):
        /// <list type="bullet">
        /// <item>Memory operand: read latches the operand value (returned for the
        /// engine's DATA register), write stores <paramref name="value"/> at the
        /// operand's effective address; width = the OR'ed data type's element
        /// size.</item>
        /// <item>Register operand + write (a store to a register destination,
        /// `W1 =: W2`): redirected to the operand register - the manual: "If the
        /// destination is a register, the instruction has the same effect as a
        /// load destination register. If the data type is BI, BY, or H, the upper
        /// part of the register is zero filled" (the ALU result is already
        /// width-masked, so the full 32-bit write zero-fills). No memory access.
        /// INFERRED: the OR-logic suppresses the physical request for non-memory
        /// operands - nothing else can make `W1 =: W2` legal.</item>
        /// <item>Register operand + read: the operand already arrived via ORB -
        /// nothing to fetch; counted no-op.</item>
        /// <item>Constant operand + write: illegal ("Constant operands are
        /// illegal" for stores, ND-05.009.4 ch.10.4) - throws until the trap
        /// path is modeled.</item>
        /// </list>
        /// </summary>
        /// <param name="write">True for MEMWR (store direction).</param>
        /// <param name="value">The result-bus value to store (writes only).</param>
        /// <param name="typ">The effective (OR-resolved) TYP code.</param>
        /// <param name="csAddress">Control-store address, for diagnostics.</param>
        /// <param name="data">The read value (reads from memory operands only).</param>
        /// <returns>True when a READ latched <paramref name="data"/>.</returns>
        public bool ExecuteOrMemRequest(bool write, uint value, int typ, int csAddress, out uint data)
        {
            return ExecuteOrMemRequest(write, value, typ, csAddress, out data, false, 0, false);
        }

        /// <summary>
        /// The ORMEM request with the DOUBLE delivery shape (2026-09-02): a
        /// register-destination redirect of a pair delivery writes BOTH halves
        /// (<paramref name="pairAlso"/> with <paramref name="least"/>), and a
        /// least-only delivery (<paramref name="leastOnly"/>, the <c>BSEL=704</c>
        /// collect word) writes AL#n alone. A memory destination gets the least
        /// word at +4 the same way. Found by the type-conversion grid's ->D
        /// cells, whose two collect words both carry <c>ORD MEM,RD1 MEMWR=1
        /// MEMNBY=3</c> and were being redirected as two single writes to AM#n.
        /// </summary>
        /// <param name="write">True for a write request.</param>
        /// <param name="value">The delivered (most) word.</param>
        /// <param name="typ">The delivering word's type.</param>
        /// <param name="csAddress">The delivering microword's address (diagnostics).</param>
        /// <param name="data">The word read, on a read request.</param>
        /// <param name="pairAlso">True when <paramref name="least"/> completes a pair.</param>
        /// <param name="least">The least word of a pair delivery.</param>
        /// <param name="leastOnly">True when <paramref name="value"/> IS the least word.</param>
        /// <returns>True when a read latched data.</returns>
        public bool ExecuteOrMemRequest(bool write, uint value, int typ, int csAddress, out uint data,
            bool pairAlso, uint least, bool leastOnly)
        {
            RequireInstruction(csAddress);
            data = 0;

            // The ORMEM request works on the DESTINATION operand: operand 0
            // for the store/RMW shapes, the LAST operand for the multi-operand
            // OperandDest shape (MOVE - milestone 10, see DestIndex).
            int destIdx = StoreShape ? 0 : DestIndex;
            BOperandKind kind = _opCount > destIdx ? _ops[destIdx].Kind : BOperandKind.None;
            switch (kind)
            {
                case BOperandKind.Memory:
                {
                    if (Memory == null)
                    {
                        throw new NotImplementedException(
                            $"ORMEM request at CS {Convert.ToString(csAddress, 8)}B: no IMicroMemory attached");
                    }
                    int width = ElementSize(typ);
                    if (write)
                    {
                        // Milestone 6: through the DMM channel; a fault leaves
                        // memory untouched (the latched fault restarts the
                        // instruction after the microcode's TSB walk).
                        // 2026-09-02: a D destination's least word lives at +4 -
                        // written alongside the most on a pair delivery, or alone
                        // by the BSEL=704 collect word (see the overload remarks).
                        uint addr = _ops[destIdx].Address;
                        if (leastOnly && typ == 1)
                        {
                            addr += 4;
                        }
                        if (_engine.Mem.ChannelWrite(_regs.Dmm, addr, width, value, OperandAlt(in _ops[destIdx])))
                        {
                            _regs.MemoryWrites++;
                        }
                        if (pairAlso && typ == 1
                            && _engine.Mem.ChannelWrite(_regs.Dmm, addr + 4, width, least, OperandAlt(in _ops[destIdx])))
                        {
                            _regs.MemoryWrites++;
                        }
                        return false;
                    }
                    if (!_engine.Mem.ChannelRead(_regs.Dmm, _ops[destIdx].Address, width, out data, OperandAlt(in _ops[destIdx])))
                    {
                        return false;               // faulted: nothing latched
                    }
                    _regs.MemoryReads++;
                    return true;
                }

                case BOperandKind.Register:
                    if (write && DestOrTyp == MapRow.DestTypDouble)
                    {
                        // A DOUBLE destination's halves are sequenced by the ORD
                        // path (WriteRegisterD / the BSEL=704 route); the redirect
                        // is the same value a second time and would break the
                        // most/least order. Counted, not written.
                        _regs.OrMemRegisterRedirects++;
                        return false;
                    }
                    if (write)
                    {
                        // Store to a register destination: full 32-bit write of the
                        // width-masked result = zero-filled upper part (see remarks).
                        // Milestone 18: an F-typed redirect targets the FLOAT
                        // register AM#m (the F LOOPD index write-back 002324B
                        // with a register-mode index operand - same routing rule
                        // as the TYP,F ORB/ORD paths since milestone 7).
                        if (typ == 1)
                        {
                            // 2026-09-02: the DOUBLE shapes - see the overload remarks.
                            if (leastOnly)
                            {
                                _regs.Al[_ops[destIdx].Reg - 1] = value;
                            }
                            else
                            {
                                _regs.Am[_ops[destIdx].Reg - 1] = value; RegisterWriteTrace?.Invoke($"Am[{_ops[destIdx].Reg - 1}]:={value:X8} at {Convert.ToString(csAddress, 8)}B (ormem redirect)");
                                if (pairAlso)
                                {
                                    _regs.Al[_ops[destIdx].Reg - 1] = least;
                                }
                            }
                        }
                        else
                        {
                            _regs.X[_ops[destIdx].Reg - 1] = value; RegisterWriteTrace?.Invoke($"X[{_ops[destIdx].Reg - 1}]:={value:X8} at {Convert.ToString(csAddress, 8)}B (ormem redirect int)");
                        }
                        _regs.OrMemRegisterRedirects++;
                    }
                    return false;

                default:
                    throw new NotImplementedException(
                        $"ORMEM request at CS {Convert.ToString(csAddress, 8)}B: opcode {Convert.ToString(Opcode, 8)}B has a "
                        + $"{(kind == BOperandKind.Constant ? "CONSTANT" : "missing")} operand "
                        + "(constant store destinations are illegal - the trap path is not modeled yet)");
            }
        }

        /// <summary>
        /// True while the decoded instruction is a SWAP (RowFlags.SwapOperands).
        /// </summary>
        public bool SwapShape => _swapShape;

        /// <summary>
        /// The SWAP write (P5): an ORMEM store whose address the WORD supplies
        /// through <c>PASSAA AA,EA1</c> / <c>AA,EA2</c> rather than the
        /// destination-operand rule every other ORMEM store follows.
        /// <para>SWAP is the only shape where BOTH general operands are
        /// destinations - <c>&lt;op1&gt; ::= &lt;op2&gt;</c>, ND-05.009.4 ch.10.8 -
        /// so "the" destination operand does not exist and the two write words
        /// name their target by EA latch instead:
        /// <c>002016B ... PASSAA AA,EA2</c> stores operand 1's value at operand
        /// 2's address and <c>002017B ... PASSAA AA,EA1</c> stores operand 2's
        /// value at operand 1's address. The address is therefore taken
        /// literally from the word, and the operand it belongs to is found by
        /// matching it - which also supplies that operand's ALT-ness for the
        /// access.</para>
        /// <para>REGISTER or CONSTANT operands are REFUSED, not guessed. A
        /// register operand has no address for the latch to hold, so which
        /// register each ORD word writes cannot be derived from the evidence
        /// carved so far; the executed path (SINTRAN's swapper at PSEG 0x0D6A,
        /// <c>52 8b 8a</c> = W SWAP R.11,R.10) is memory-to-memory. Refusing
        /// surfaces as an honest UNSUPPORTED in the oracle instead of a
        /// silently wrong register write.</para>
        /// </summary>
        public void ExecuteSwapWrite(uint value, int typ, int csAddress, uint address)
        {
            RequireInstruction(csAddress);
            // ── THE TARGET IS NAMED BY THE WORD, NOT BY THE ADDRESS (2026-09-06).
            // 002016B `PASSAA AA,EA2` stores operand 1's old value INTO OPERAND 2
            // and 002017B `PASSAA AA,EA1` stores operand 2's old value INTO
            // OPERAND 1. A REGISTER operand has no address, so the EA2 latch
            // still holds operand 1's address and the address match below sent
            // operand 1's old value straight back into operand 1's own cell -
            // the register was never written, and the refusal never fired.
            // MEASURED on LINKER-B01 (B003597F `w swap $0xB0048FD4,r1`): the cell
            // read 1, was rewritten 1 then 0, W1 stayed 0, and the following
            // `if = go` skipped the init that stores the global pointer LINKER
            // later dereferences. A register target gets the whole register
            // (ND-05.009.4 ch.10.8: the two operands exchange values); the
            // memory-to-memory shape (the swapper's `52 8b 8a`) is unchanged.
            // ── BI SWAP HAS ITS OWN BODY, SO ITS OWN PAIR OF WRITE WORDS (2026-09-21).
            // 000240B jumps to 001775B, not 002015B, and writes from
            //   002006B (0x406) `... ORD TYP,BY MEM,WR1 ... PASSAA AA,EA2` -> OPERAND 2
            //   002014B (0x40C) `C,ALU T,ANDCB F,OR A,AM#20 B,BMR ... MEM,WR1 AA,EA1` -> OPERAND 1
            // exactly as 002016B/002017B do for the W/BY/H/F body. These two rows only
            // became REACHABLE when the caller stopped demanding ORMEM (see the SWAP arm
            // in CpuND500UC) - the BI words are plain MEM,WR1. Before that they went to
            // the destination-operand redirects, which cannot choose between a SWAP's two
            // destinations and put operand 1's byte into operand 2's address. ──
            // The BI body's REGISTER arms come here too. 002003B tests DATOP and sends a
            // MEMORY operand 2 to 002005B/002006B but a REGISTER one to 002004B, and the
            // same fork at 002012B picks 002013B over 002014B for operand 1:
            //   002004B (0x404) `C,ALU T,ADIR F,A+1 A,AM#5/A,ZRO ORD TYP,BY JMP 002011`
            //   002013B (0x40B) `C,ALU T,ADIR F,A+1 A,AM#5/A,ZRO ORD TYP,BY JMPMAP PRF,EOP`
            // Both compute the BIT VALUE (0 or 1) and deliver it with ORD, and they pair
            // with the memory words exactly: 002004B is operand 2's, 002013B is operand 1's.
            // Without these rows the plain ORD rule wrote "the" destination register for
            // BOTH, so operand 1 was never written and operand 2 was written twice -
            // measured as the sweep's `BI SWAP r1, r2: i1=1!=0 i2=0!=1`, i.e. the seed
            // unchanged.
            int target = csAddress == 0x40E || csAddress == 0x406 || csAddress == 0x404 ? 1
                : csAddress == 0x40F || csAddress == 0x40C || csAddress == 0x40B ? 0 : -1;
            if (target >= 0 && target < _opCount)
            {
                if (_ops[target].Kind == BOperandKind.Register && _ops[target].Reg >= 1 && _ops[target].Reg <= 4)
                {
                    // THE BANK COMES FROM THE OPERAND TYPE, NOT FROM "a register is a
                    // register" (2026-09-22). This line wrote the INTEGER bank for every
                    // SWAP, which is right for W/BY/H/BI and wrong for F: `F SWAP r1, r2`
                    // put 1.0f into I1 and left A1/A2 untouched, measured as the sweep's
                    // `MOVE_swap` sample `i1=00000000!=3F800000 a1=3F800000!=00000000
                    // a2=00000000!=3F800000`. F and W share ONE body (002016B/002017B =
                    // 0x40E/0x40F), so the microword cannot tell them apart - the type
                    // carried alongside it is the only thing that can, exactly as the
                    // ORMEM register redirect above already does with `typ == 1`.
                    // The write was invisible to the register-write trace because it is
                    // neither WriteRegisterD nor the ORMEM redirect - it is SWAP's own
                    // second write word, which is why it took a seeded sentinel in I1 to
                    // prove a write had happened at all.
                    if (typ == 1)
                    {
                        _regs.Am[_ops[target].Reg - 1] = value; RegisterWriteTrace?.Invoke($"Am[{_ops[target].Reg - 1}]:={value:X8} at {Convert.ToString(csAddress, 8)}B (swap opdest float)");
                    }
                    else
                    {
                        _regs.X[_ops[target].Reg - 1] = value; RegisterWriteTrace?.Invoke($"X[{_ops[target].Reg - 1}]:={value:X8} at {Convert.ToString(csAddress, 8)}B (swap opdest int)");
                    }
                    return;
                }
                if (_ops[target].Kind == BOperandKind.Memory)
                {
                    if (_engine.Mem.ChannelWrite(_regs.Dmm, _ops[target].Address, ElementSize(typ), value, OperandAlt(in _ops[target])))
                    {
                        _regs.MemoryWrites++;
                    }
                    return;
                }
            }
            for (int i = 0; i < _opCount; i++)
            {
                if (_ops[i].Kind == BOperandKind.Memory && _ops[i].Address == address)
                {
                    if (_engine.Mem.ChannelWrite(_regs.Dmm, address, ElementSize(typ), value, OperandAlt(in _ops[i])))
                    {
                        _regs.MemoryWrites++;
                    }
                    return;
                }
            }
            throw new NotImplementedException(
                $"SWAP write at CS {Convert.ToString(csAddress, 8)}B: the word's address 0x{address:X8} matches no MEMORY "
                + $"operand of opcode {Convert.ToString(Opcode, 8)}B (register/constant SWAP operands are not modeled - "
                + "see ExecuteSwapWrite remarks)");
        }

        /// <summary>
        /// Milestone 14: a PLAIN (non-ORMEM) memory WRITE addressed off EA1
        /// under the OperandDest shape - the float collect words (F INCR/F
        /// DIV3's 001110B/001275B/001276B `MEM,WR ... PASSAA AA,EA1`, the D
        /// collect pair 001106B/001107B with the `AA+AB AB,DPARG 4` least
        /// half) deliver to the DESTINATION operand. EA1 itself holds the
        /// LAST-CONSUMED operand's EA at that point (operand 2 for the
        /// 3-operand divides), so the engine routes the write through the
        /// operand model instead: memory destination = write at its EA +
        /// <paramref name="byteOffset"/>; REGISTER destination = nothing (the
        /// same word's ORD already delivered - F to AM#m via
        /// <see cref="WriteRegisterD(uint, int, int)"/>). For F INCR (dest = the single
        /// operand = what EA1 holds anyway) the route change is invisible.
        /// INFERRED redirect (the same rule as the milestone-10 AA,EA2 WCONV
        /// gate), pinned by the F/D DIV3 oracles. A D-typed REGISTER
        /// destination would need a most/least pair write ORD cannot express -
        /// unmodeled, surfaced here.
        /// </summary>
        public void ExecuteDestOperandWrite(uint value, int typ, int csAddress, uint byteOffset)
        {
            RequireInstruction(csAddress);
            int destIdx = StoreShape ? 0 : DestIndex;
            BOperandKind kind = _opCount > destIdx ? _ops[destIdx].Kind : BOperandKind.None;
            switch (kind)
            {
                case BOperandKind.Memory:
                    if (_engine.Mem.ChannelWrite(_regs.Dmm, _ops[destIdx].Address + byteOffset,
                            ElementSize(typ), value, OperandAlt(in _ops[destIdx])))
                    {
                        _regs.MemoryWrites++;
                    }
                    return;
                case BOperandKind.Register:
                    if (_doublePair)
                    {
                        throw new NotImplementedException(
                            $"D-typed REGISTER destination at CS {Convert.ToString(csAddress, 8)}B: the most/least pair "
                            + "register write is not modeled (no executed path needs it - see ExecuteDestOperandWrite remarks)");
                    }
                    return;             // ORD already delivered
                default:
                    throw new NotImplementedException(
                        $"Dest-operand write at CS {Convert.ToString(csAddress, 8)}B: opcode {Convert.ToString(Opcode, 8)}B has a "
                        + "CONSTANT/missing destination operand (illegal store destination - trap path not modeled)");
            }
        }

        /// <summary>
        /// Decodes one general operand (address code + data part, ND-05.009.4 ch.8;
        /// encoding table cross-checked against ND500-adressing-modes.md and the
        /// functional CpuND500 decoder). Supported since milestone 3b: REGISTER
        /// (0xD0-0xD3), constants (short 0x00-0x3F sign-extended; 0xCD/0xCE/0xCF
        /// data-part, unsigned), and the MEMORY modes - local short (0x40-0x7F,
        /// ea = B + d*4), record short (0x80-0xBF, ea = R + d*4), local :B/:H/:W
        /// (0xC1-0xC3, ea = B + d), absolute (0xC4), local indirect (0xC5-0xC7,
        /// ea = mem32(B + d)), record :B/:H/:W (0xC9-0xCB, ea = R + d), local
        /// post-indexed (0xD4-0xDF), absolute post-indexed (0xE0-0xE3), local
        /// indirect post-indexed (0xE4-0xEF) and pre-indexed (0xF4-0xFF,
        /// ea = Rn + d). Displacements are UNSIGNED (ND-05.009.4 §8.4:
        /// "Displacement values are treated as unsigned"); post-indexing adds
        /// scale * Rn with scale = the data type's element size. The effective
        /// address is resolved here at decode (indirection pointers are read now -
        /// decode happens after the previous instruction's writes, so the value is
        /// current). The 0xCC double constant decodes its 8-byte data part as a
        /// most/least pair (delivery is D-shape-specific - see ReadOperandB's
        /// DoublePair/DoubleXbl constant arms); ALT (0xC8) / DESC (0xF0-0xF3)
        /// prefixes throw.
        /// </summary>
        private uint DecodeGeneralOperand(uint at, int csAddress, int typ, out DecodedOperand op, bool isCallArgument = false)
        {
            op = default;
            op.Typ = (byte)typ;         // decode type - drives the ORB access width (see DecodedOperand.Typ)
            int code = (int)ReadInstr(at, 1);
            at++;
            if (_decodeFault)
            {
                return at;              // the caller aborts the decode
            }

            // ── The ALT address-code PREFIX (milestone B3). 0xC8 = 0310B is not
            // an addressing mode of its own - it is a one-byte prefix in front of
            // the real address code (ND-05.009.4 §8.14 "Alternative addressing":
            // "ALT(<operand>) ... <operand> can be any operand specifier that does
            // not contain a new ALT operand specifier prefix"). The functional
            // CpuND500 decodes it the same way (CpuND500.Fetch.cs:588, a prefix
            // loop in front of the address-code read).
            //
            // WHY the microcode itself shows no ALTMOD word: ALTMOD (microword bit
            // 97) selects MMOD bit 1 for a MICRO-driven request; the prefix drives
            // the OR'ed-type operand request instead, whose ALT-ness rides MMOD
            // bit 0 ("Alternative address area (default)", NEC-01 §3.17.5). MMOD
            // is per-instruction-attempt state re-established at each decode (the
            // restart tail 012544B-012557B clears it) - exactly the lifetime a
            // prefetch-set bit needs. INFERRED item 101; the ALT-ness is carried
            // PER OPERAND here so a two-operand instruction with one prefixed
            // operand behaves correctly.
            while (code == 0xC8)
            {
                if (op.Alt)
                {
                    // A second ALT on the same operand is illegal (§8.14).
                    throw new NotImplementedException(
                        $"Doubled ALT operand prefix (0310B) on opcode {Convert.ToString(Opcode, 8)}B at CS {Convert.ToString(csAddress, 8)}B: ND-05.009.4 §8.14 forbids it (IOS trap - not modeled)");
                }
                op.Alt = true;
                code = (int)ReadInstr(at, 1);
                at++;
                if (_decodeFault)
                {
                    return at;          // the caller aborts the decode
                }
            }
            if (op.Alt && (code <= 0x3F || (code >= 0xCC && code <= 0xD3)))
            {
                // "Alternative addressing is illegal for register addressing and
                // constant operand addressing" (§8.14) -> Illegal Operand
                // Specifier (IOS, status bit 34; §6 trap list). The IOS trap is
                // not modeled in this engine, so surface it instead of silently
                // ignoring the prefix.
                throw new NotImplementedException(
                    $"ALT prefix on a register/constant operand (address code {Convert.ToString(code, 8)}B, opcode {Convert.ToString(Opcode, 8)}B) at CS {Convert.ToString(csAddress, 8)}B: ND-05.009.4 §8.14 makes this an IOS trap - not modeled");
            }

            if (code <= 0x3F)
            {
                // Short constant: 6 bits, SIGN-extended when read (ND-05.009.4
                // Table 13 - the functional decoder note: 0x20-0x3F = -32..-1).
                int v = code < 0x20 ? code : code - 0x40;
                op.Kind = BOperandKind.Constant;
                op.Constant = (uint)v;
                op.ConstWidth = 0;
                return at;
            }
            if (code <= 0x7F)
            {
                // Local short: ea = (B) + d*4, d = the low 6 bits in WORD units.
                SetMemoryOperand(ref op, _regs.B + (uint)((code & 0x3F) * 4), isCallArgument);
                return at;
            }
            if (code <= 0xBF)
            {
                // Record short: ea = (R) + d*4.
                SetMemoryOperand(ref op, _regs.R + (uint)((code & 0x3F) * 4), isCallArgument);
                return at;
            }
            if (code >= 0xC1 && code <= 0xC3)
            {
                // Local: ea = (B) + d, unsigned displacement of 1/2/4 bytes
                // (data-part size code = the address code's low 2 bits: 1=BY 2=HW
                // 3=W - and size code 3 means FOUR bytes, an oracle-caught bug:
                // the first differential run diverged on P for every :W mode).
                int width = DataPartWidth(code & 3);
                SetMemoryOperand(ref op, _regs.B + ReadInstr(at, width), isCallArgument);
                return at + (uint)width;
            }
            if (code == 0xC4)
            {
                // Absolute: ea = a (4-byte address part).
                SetMemoryOperand(ref op, ReadInstr(at, 4), isCallArgument);
                return at + 4;
            }
            if (code >= 0xC5 && code <= 0xC7)
            {
                // Local indirect: ea = mem32((B) + d) - the pointer cell is read
                // at decode (see the method remarks). Data-part size = low 2 bits.
                int width = DataPartWidth(code - 0xC4);
                uint pointerCell = _regs.B + ReadInstr(at, width);
                SetMemoryOperand(ref op, ReadPointer(pointerCell), isCallArgument);
                return at + (uint)width;
            }
            if (code >= 0xC9 && code <= 0xCB)
            {
                // Record: ea = (R) + d.
                int width = DataPartWidth(code - 0xC8);
                SetMemoryOperand(ref op, _regs.R + ReadInstr(at, width), isCallArgument);
                return at + (uint)width;
            }
            if (code == 0xCC)
            {
                // Double constant (:D): EIGHT inline data-part bytes - the D
                // value's MOST word first, then the LEAST word (the same
                // most/least order every D memory pair uses; the functional
                // decoder reads the 8 bytes as one big-endian 64-bit value).
                // Table 13's D row says NC - no conversion; the pair is the
                // operand. Delivery is D-shape-specific (the DoublePair /
                // DoubleXbl arms of ReadOperandB); a plain (non-D) row
                // reaching an 8-byte constant is the Table-13 IOS trap, not
                // modeled - the delivery path throws there.
                op.Kind = BOperandKind.Constant;
                op.Constant = ReadInstr(at, 4);
                op.ConstantLeast = ReadInstr(at + 4, 4);
                op.ConstWidth = 8;
                return at + 8;
            }
            if (code >= 0xCD && code <= 0xCF)
            {
                // Constant with data part: 0xCD byte, 0xCE halfword, 0xCF word.
                // :B and :H constants are SIGN-EXTENDED to the instruction's data
                // type per ND-05.009.4 Table 13 (SX rows); :W constants pass as-is
                // (NC). ORACLE-CAUGHT: the 3a code kept them unsigned, and the
                // first differential run diverged on `W2 + 0xFF:B` (functional
                // 0x10-1=0xF with carry vs unsigned 0x10F) - the functional
                // SignExtendConstant (InstructionHelpers, Table 13 verbatim) is
                // the answer key here. A BY-typed instruction takes :B as-is; the
                // ALU's TYP width mask makes the wider extension harmless.
                int width = code == 0xCD ? 1 : code == 0xCE ? 2 : 4;
                uint raw = ReadInstr(at, width);
                if (width == 1 && typ != 3)
                {
                    raw = (uint)(int)(sbyte)raw;                // :B constant, non-BY type: SX
                }
                else if (width == 2 && (typ == 0 || typ == 1))
                {
                    raw = (uint)(int)(short)raw;                // :H constant, W/F type: SX
                }
                op.Kind = BOperandKind.Constant;
                op.Constant = raw;
                op.ConstWidth = (byte)width;
                return at + (uint)width;
            }
            if (code >= 0xD0 && code <= 0xD3)
            {
                // Register mode: Rm, m = low 2 bits + 1.
                op.Kind = BOperandKind.Register;
                op.Reg = (byte)((code & 3) + 1);
                return at;
            }
            if (code >= 0xD4 && code <= 0xDF)
            {
                // Local post-indexed: ea = (B) + d + scale*(Rn). Data-part size in
                // bits 3-2 (1=BY 2=HW 3=W), index register in bits 1-0.
                int width = DataPartWidth((code >> 2) & 3);
                uint d = ReadInstr(at, width);
                SetMemoryOperand(ref op, _regs.B + d + PostIndex(ref op, code, typ), isCallArgument);
                return at + (uint)width;
            }
            if (code >= 0xE0 && code <= 0xE3)
            {
                // Absolute post-indexed: ea = a + scale*(Rn), 4-byte address part.
                // This is the mode SINTRAN's swapper uses for its BI TEST at
                // PSEG 0x0CD4 (`41 e3 ...` - index register I4).
                uint a = ReadInstr(at, 4);
                SetMemoryOperand(ref op, a + PostIndex(ref op, code, typ), isCallArgument);
                return at + 4;
            }
            if (code >= 0xE4 && code <= 0xEF)
            {
                // Local indirect post-indexed: ea = mem32((B) + d) + scale*(Rn).
                int width = DataPartWidth((code >> 2) & 3);
                uint pointerCell = _regs.B + ReadInstr(at, width);
                uint pointer = ReadPointer(pointerCell);
                SetMemoryOperand(ref op, pointer + PostIndex(ref op, code, typ), isCallArgument);
                return at + (uint)width;
            }
            if (code >= 0xF4)
            {
                // Pre-indexed: ea = (Rn) + d. Data-part size in bits 3-2, index
                // register in bits 1-0.
                int width = DataPartWidth((code >> 2) & 3);
                uint baseReg = _regs.X[code & 3];
                SetMemoryOperand(ref op, baseReg + ReadInstr(at, width), isCallArgument);
                return at + (uint)width;
            }

            // Remaining codes: 0xC0 (unassigned local size 0) and the 0xF0-0xF3
            // DESC prefix. (0xC8 ALT became real in milestone B3 - handled by the
            // prefix loop at the top of this method.)
            //
            // A FRESH-START RE-DECODE INSIDE THE JUST-COMPLETED INSTRUCTION IS
            // GARBAGE BY DESIGN (2026-09-06). The float/loop exit terminator
            // (002272B `A,P D,DP` -> 002326B PRF,CLEAR -> 002327B PRF,START ->
            // 002325B `SPAREBIT JMPMAP PRF,EOP`) re-presents bytes from INSIDE the
            // completed instruction and lets the SPAREBIT EOP step past them (see
            // EndOfOperation). Those bytes are operands, not an opcode, so any
            // operand code can turn up here. Measured on LINKER-B01: the loop body
            // at B0040642 (`FD 25 4D 65 E1 C0 ...`) re-decoded at B0040646 as
            // opcode 0xE1 with operand code 0xC0, this throw fired, the activate
            // handler swallowed it and every later activate re-ran 002327B once -
            // SINTRAN's "ND-500 timeout". Hand back a placeholder operand instead.
            //
            // ── 2026-09-28, plan item 3B.1: "the dispatch never uses it" is now CHECKED.
            // The item said to delete this and let the throw fire, which would restore the
            // LINKER-B01 timeout above - the measurement is right there in this comment. What
            // was actually wrong is that the placeholder was INDISTINGUISHABLE from a real
            // operand: `Memory @ B` reads as a perfectly ordinary frame-base access, so if the
            // gating range test is ever wrong (it is a heuristic - see 3B.6) this silently does
            // a read or write at the frame base. The operand is now MARKED, and any access
            // through a marked operand throws and names this path, so the claim either holds or
            // reports itself.
            // (_freshStart is only raised AFTER Decode returns, so the test is the
            // dispatch extent alone: a decode that STARTS inside the instruction
            // that was just dispatched can only be this re-present.)
            if (InstructionStart > _lastDispatchStart && InstructionStart < _lastDispatchEnd)
            {
                op.Kind = BOperandKind.Memory;
                op.Address = _regs.B;
                op.Fabricated = true;
                _fabricatedOperands++;
                System.Threading.Interlocked.Increment(ref _fabricatedOperandsAllInstances);
                return at;
            }
            throw new NotImplementedException(
                $"Operand address code {Convert.ToString(code, 8)}B (opcode {Convert.ToString(Opcode, 8)}B) at CS {Convert.ToString(csAddress, 8)}B: the DESC prefix is not modeled yet");
        }

        /// <summary>
        /// The POST-INDEX contribution to an effective address, and - for the
        /// BIT (BI) operand class - the bit number the index selects.
        /// <para>Every other data type scales the index register by the element
        /// size ("post-indexed addressing scales by element size"). BI is the
        /// exception: the elements are single bits, so the index counts BITS
        /// and the address advances one byte per eight of them -
        /// <c>ea += INT(index/8)</c> with <c>bn = 7 - REM(index/8)</c>
        /// (ND-05.009.4 p.133's worked example; §7.3 "post-indexing always
        /// counts the elements from the left, even if the data type is bit").
        /// The microcode does the identical pair of sums in ONE word -
        /// <c>AA+AB AB,1/8IX</c> for the address and
        /// <c>ALU,ANDCB A,XD,SARG(7) B,X#n D,BMR</c> for the bit number, and
        /// <c>7 AND NOT(index)</c> IS <c>7 - (index AND 7)</c> over three
        /// bits.</para>
        /// </summary>
        /// <param name="op">The operand being decoded; receives the bit number.</param>
        /// <param name="code">The address code (its low 2 bits select the index
        /// register - the same field in all three post-indexed ranges).</param>
        /// <param name="typ">The operand's TYP code (the element size).</param>
        private uint PostIndex(ref DecodedOperand op, int code, int typ)
        {
            uint idx = _regs.X[code & 3];
            if (_bitOperand)
            {
                op.BitNumber = (byte)(7 - (idx & 7));
                // SIGNED (ND-05.020.01 §9.11: the 1/8 scaler fills its three MSBs
                // with bit 31 of the X register) - see CpuND500UC AB,1/8IX.
                return (uint)((int)idx >> 3);
            }
            return (uint)ElementSize(typ) * idx;
        }

        /// <summary>
        /// Data-part width in BYTES from a 2-bit size code (ND-05.009.4 ch.8 /
        /// the functional GetDataPartSize): 1 = byte, 2 = halfword, 3 = WORD =
        /// FOUR bytes. Oracle-caught: treating the size code itself as the byte
        /// count made every :W displacement 3 bytes and shifted P.
        /// </summary>
        private static int DataPartWidth(int sizeCode)
        {
            return sizeCode == 3 ? 4 : sizeCode;
        }

        /// <summary>
        /// Records a memory operand's resolved effective address, and mirrors it
        /// into the EA1 register. INFERRED: the real prefetch leaves the operand EA
        /// in EA1 - pinned by the read-modify-write entries (e.g. 000154B memory
        /// INCR: `... ORMEM=1 MEMWR=1 ... PASSAA AA,EA1` - re-driving EA1 as the
        /// write address only produces the operand address if the prefetch put it
        /// there). Guide ch.12 assigns EA2 to the prefetch's own calculations;
        /// EA2 is left alone here until a path pins its value.
        /// </summary>
        /// <summary>
        /// ALT-mode selection for ONE operand's final data access (milestone B3):
        /// the machine-wide default area (MMOD bit 0, NEC-01 §3.17.5) OR this
        /// operand's own 0310B ALT prefix (ND-05.009.4 §8.14). Used by every
        /// operand VALUE access; the indirection-pointer read deliberately keeps
        /// the plain default ("the indirect address is taken from the current
        /// addressing domain").
        /// </summary>
        private bool OperandAlt(in DecodedOperand op)
        {
            return _engine.Mem.DataAltDefault || op.Alt;
        }

        private void SetMemoryOperand(ref DecodedOperand op, uint effectiveAddress, bool isCallArgument)
        {
            // ── A FAULTED DECODE HAS NO EFFECTIVE ADDRESS (2026-08-19). When
            // an instruction STRADDLES a page boundary and the second page is
            // not mapped, ReadInstr faults and delivers 0 for the bytes it
            // could not read - so an absolute operand's address part decodes as
            // 0x00000000. Resolving that as a real EA and PROBING it raises a
            // second, entirely fictitious DATA-side fault at logical address 0,
            // on top of the genuine instruction-side one. SINTRAN then sees a
            // data protect violation where it should have seen a program page
            // fault it knows how to service.
            //
            // MEASURED in the boot: the swapper's `78 c4 08 02 3f 28` at PSEG
            // 0x17FE (W1 / <absolute>, six bytes running 0x17FE..0x1803) faulted
            // on 0x1800 and was immediately followed by `DMM LADDR=0x00000000`
            // at the same P and the same microword - reported as PROTECT
            // VIOLATION / "accessing non existing logical segment, capability
            // is 0". The address the machine complained about was never in the
            // instruction; it was the zero ReadInstr returns after a fault.
            //
            // The caller's operand loop and Decode both test _decodeFault and
            // go to AbortDecode, so leaving the operand unresolved here is
            // exactly right: the instruction restarts once the walker (or
            // SINTRAN) has mapped the page.
            if (_decodeFault)
            {
                return;
            }
            op.Kind = BOperandKind.Memory;
            op.Address = effectiveAddress;
            if (isCallArgument)
            {
                // CALL argument operands: only the ADDRESS is taken (the frame
                // stores argument EAs, never values) - probe as a read, and do
                // NOT disturb the EA1 latch (the ENTS frame writer drives EA1
                // itself; arguments are delivered through EA2 by the walk).
                // Milestone B3: an ALT-prefixed argument is an IOS trap
                // (ND-05.009.4 §13.7/13.8 "The arguments may not be prefixed by
                // the operand specifier prefix ALT") - the decoder above already
                // refuses register/constant arguments, and CALL arguments never
                // reach here with op.Alt set in any executed path, so the probe
                // stays a plain (non-ALT) presentation.
                //
                // ADDRESS ONLY, NOT A READ (2026-09-06). The argument walk
                // (002440B-002443B) stores each argument ADDRESS into the frame
                // through AA,EA1 and never issues a memory request at the
                // argument itself - same shape as the LADDR family. Probing it
                // as a read raised PROTECT VIOLATION on PLANC-500 (an indirect
                // argument holding segment-0 address 0xF80) and AUTOMAKE (a null
                // pointer argument, address 0), both at the CALL, both with
                // capability 0 for segment 0; the functional lane reaches the
                // same CALL with the same operands and passes them untouched.
                // A callee that dereferences a bad argument still faults there.
                _engine.Mem.PresentDataAddress(effectiveAddress);
                return;
            }
            _regs.Ea1 = effectiveAddress;
            // ── EA2 LATCHES AT DECODE TOO (2026-08-22, MEASURED). The
            // trap-enable STORE family writes through EA2 and nothing can load
            // it at run time:
            //   012471  ALU,ADIR A,AM#27 ORD MEM,WR4 JMP ADDR=000266 W,MEM
            //           ST,SAVA PASSAA AA,EA2 AB,IX
            // Its shared body 012465B-012471B carries NO ORB (012471B is ORD),
            // and the ORB memory path is the only run-time thing here that
            // loads a latch. Decisive: `D,EA2` occurs ZERO times in all 8192
            // microwords, and so does `D,EA1` - no microword can write an EA
            // latch at all, so the 5018 must load them at DECODE.
            //
            // Blast radius is eight instructions, not one: entry 000500B jumps
            // to 012461B, one of an eight-way fan-in at 012455B-012464B where
            // each word loads a different process-control-block offset and
            // falls into that same body - 164B ote1, 170B ote2, 174B cte1,
            // 200B cte2, 204B mte1, 210B mte2, 214B temm1, 220B temm2 (exactly
            // the NDIX machine/pcb.h group order, so the microcode confirms
            // those offsets independently of the header).
            //
            // Measured before this line existed: decoding `ote1=:` with a
            // local-short operand left EA1 = 0x00010210 (right) and
            // EA2 = 0x00000000 - a four-byte write to a stale address.
            //
            // Setting BOTH here matches what the engine already does at its
            // other two latch sites (the ORB memory delivery and
            // ConsumeEa1Read both write EA1 and EA2), and it cannot regress a
            // reader of the OLD decode-time EA2, because the old value was
            // simply whatever the PREVIOUS instruction left behind - nothing
            // may legitimately depend on that. Multi-operand instructions are
            // unaffected in practice: their ORB deliveries re-point the
            // latches, gated by the EA1INH/EA2INH bits, exactly as before.
            _regs.Ea2 = effectiveAddress;
            // ── ADDRESS-ONLY instructions do NOT probe (2026-08-18). The
            // LADDR / RLADDR / BLADDR family dispatches to the carved entries
            // 000442B-000450B, whose whole body is
            //   000442/ ALU,ADIR A,XD,DLADDR D,AM#20 COND,DATOP JMP SET ...
            // - it reads the DMM's latched logical address and issues NO memory
            // request. ND-05.009.4 §15.4: "The address of the operand is loaded
            // into the specified register. Registers and constants have no
            // address in memory and are illegal as operands" - non-resident is
            // NOT among the illegal cases. Entries: 000442B = the OR-coded
            // BI/BY/H/D LADDR row (177040B-177057B), 000443B-000446B = W/F
            // LADDR (176474B-176477B), 000447B = RLADDR (276B and the two-byte
            // forms), 000450B = BLADDR (176543B and friends) - the same set
            // MapHoleFamilyOracleTests exercises against the functional oracle.
            // Probing them translated a page the instruction never reads and
            // produced a page fault no real ND-500 can produce; it killed the
            // real SINTRAN swapper at its cold-start fn-5 work order, on
            //   08007B0E: W1 := 0003E79C ; 08007B14: BY1 LADDR 08038000(I1)
            // (both operands inline constants), fault LA = data seg 1 0x7679C.
            // PHYLADR is deliberately NOT in this range: it returns a PHYSICAL
            // address and therefore must translate.
            // RowFlags.FirstOperandAddressOnly (2026-09-04): the same
            // address-only presentation, decided PER OPERAND. CHAIN's first
            // operand is access code `aa` and its other two are plain reads, so
            // the instruction-wide range test below cannot express it.
            if (_probeAddressOnly || (MapEntry >= 0x122 && MapEntry <= 0x128))      // 000442B-000450B
            {
                _engine.Mem.PresentDataAddress(effectiveAddress);
                return;
            }
            // Milestone 6: probe the operand EA through the DMM at DECODE time -
            // the real 5018 fetches operands ahead, so an unmapped page faults
            // BEFORE the entry microword executes (the armed trap force preempts
            // the dispatched entry; the instruction restarts after the walk).
            // Milestone 10: the write flag is PER OPERAND (_probeWrite - only
            // the destination operand probes as a write; see the Decode loop).
            // Milestone B3: an ALT-prefixed operand presents in ALT mode, so a
            // miss faults with PAMT = 0 and the real walker takes its ALT arm
            // (012102B-012104B) - the same path the milestone-6b ALTMOD tests
            // drive through injected MMOD bits.
            _engine.Mem.ProbeData(effectiveAddress, _probeWrite, op.Alt);
        }

        /// <summary>
        /// One instruction-stream read through the IMM channel (milestone 6).
        /// A fault sets <see cref="_decodeFault"/> and delivers 0 - the caller
        /// aborts the decode structurally.
        /// </summary>
        private uint ReadInstr(uint at, int width)
        {
            if (!_engine.Mem.InstrRead(at, width, out uint v))
            {
                _decodeFault = true;
            }
            return v;
        }

        /// <summary>
        /// One indirection-pointer cell read through the DMM channel at decode
        /// (milestone 6). A fault aborts the decode like an instruction-byte
        /// fault - the EA cannot be resolved until the walker maps the page.
        /// </summary>
        private uint ReadPointer(uint cell)
        {
            if (!_engine.Mem.ChannelRead(_regs.Dmm, cell, 4, out uint v, _engine.Mem.DataAltDefault))
            {
                _decodeFault = true;
            }
            return v;
        }

        /// <summary>
        /// Aborts a decode that faulted on the instruction channel or an
        /// indirection pointer: the state stays structurally valid (the real
        /// map PROM always outputs SOMETHING and the trap force preempts the
        /// dispatched entry before it executes), operands are absent, and the
        /// map output points at the illegal entry 000453B - never executed.
        /// </summary>
        private void AbortDecode(uint at)
        {
            MapEntry = 0x12B;                   // 000453B - placeholder, preempted by the force
            MapRowGrade = MapGrade.Unmapped;
            RegisterNumber = 0;
            StoreShape = false;
            OperandDest = false;
            _destFirst = false;
            _registerFieldOrd = false;
            _tableOperandLast = false;
            _probeAddressOnly = false;
            _doubleXbl = false;
            _bitOperand = false;
            _swapShape = false;
            _ordPairIndex = 0;
            IsEnterInstruction = false;
            _opCount = 0;
            _orbCursor = 0;
            _pcontIndex = 0;
            _hasInline = false;
            _walkArmed = false;
            _branchArmed = false;
            FallThrough = at;
            HasInstruction = true;
        }

        private void RequireInstruction(int csAddress)
        {
            if (!HasInstruction)
            {
                throw new NotImplementedException(
                    $"Prefetch used at CS {Convert.ToString(csAddress, 8)}B before PRF,START decoded an instruction");
            }
        }
    }
}
