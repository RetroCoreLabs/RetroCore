//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.ND100.Diagnostics
{
    /// <summary>
    /// Which lane an instrument can actually produce output on.
    /// </summary>
    /// <remarks>
    /// THIS FIELD IS THE POINT OF THE WHOLE REGISTRY. Twice in one month an instrument was
    /// armed on a lane it cannot serve and reported SILENCE, which reads exactly like a
    /// measurement:
    /// <list type="bullet">
    /// <item>the ND-100 PC-watch dump sat inside <c>if (_nd500cpu != null)</c> - the FUNCTIONAL
    /// CPU, null on the microword lane - so an armed watch printed nothing, which reads like
    /// "that address never executed" (fixed in <c>e4d986a9a</c>);</item>
    /// <item><c>[PFCENSUS]</c>/<c>[PFRING]</c> had the same bug behind the same guard, although
    /// both read servicer state that exists on BOTH lanes (fixed in <c>3d410d50b</c>).</item>
    /// </list>
    /// A third case cost a run outright: <c>ND500_SEGDESC_PSN</c> lives in the FUNCTIONAL
    /// bridge, and the microword lane prints "(microword lane: no functional bridge)" - so
    /// aiming it there would have produced a descriptor dump of pure silence.
    /// </remarks>
    [Flags]
    public enum InstrumentLane
    {
        /// <summary>Nothing - a knob that is not an instrument (a path, a budget, a selector).</summary>
        None = 0,

        /// <summary>The functional CpuND500 lane (<c>ND500UC_BOOT_REALCPU=1</c>).</summary>
        Functional = 1,

        /// <summary>The microword CpuND500UC lane (<c>RETROCORE_ND500_MICROWORD_CS=...</c>).</summary>
        Microword = 2,

        /// <summary>The ND-5000 / octobus lane.</summary>
        Octobus = 4,

        /// <summary>ND-100 side state - available whichever ND-500 lane is running.</summary>
        Nd100 = 8,

        /// <summary>Both ND-500 lanes.</summary>
        BothNd500 = Functional | Microword,

        /// <summary>Every lane.</summary>
        Any = Functional | Microword | Octobus | Nd100,
    }

    /// <summary>One diagnostic instrument: how to arm it, where it prints, and what it answers.</summary>
    /// <param name="Env">The environment variable that arms it.</param>
    /// <param name="Tag">The tag its output carries in the transcript, or "" if it has none.</param>
    /// <param name="Lanes">The lanes it can actually produce output on - see <see cref="InstrumentLane"/>.</param>
    /// <param name="DeclaringFile">
    /// Repo-relative path of the file that reads <paramref name="Env"/>. This is the ANTI-DECAY
    /// field: <c>InstrumentRegistryTests</c> fails if the variable is no longer read there, so a
    /// renamed, moved or deleted instrument breaks the build instead of rotting in a document.
    /// </param>
    /// <param name="Question">The question it answers, in the words someone would search for.</param>
    public readonly record struct Instrument(
        string Env,
        string Tag,
        InstrumentLane Lanes,
        string DeclaringFile,
        string Question);

    /// <summary>
    /// The catalogue of ND-500 diagnostic instruments, indexed by the thing you actually need:
    /// the environment variable that arms one, and the lane it works on.
    /// </summary>
    /// <remarks>
    /// <para>WHY THIS IS CODE AND NOT A MARKDOWN FILE. The 2026-08-29 friction review asked for
    /// an instrument catalogue; <c>ND500UC/DIAGNOSTICS.md</c> was written two days later and then
    /// never updated again. Measured on 2026-09-21: 112 instrument environment variables exist in
    /// this tree and NONE of them is named in that file, which indexes about thirty instruments by
    /// their LOG TAG - the wrong key, because what a caller has is a question and what a caller
    /// needs to produce is the variable. A hand-maintained catalogue decayed inside two days of
    /// active work.</para>
    ///
    /// <para>So this one is checked by a test, and <c>DIAGNOSTICS.md</c> should eventually be
    /// GENERATED from it. The registry is deliberately INCOMPLETE and grows as instruments are
    /// used and their lane is actually established: a wrong lane here would be worse than a
    /// missing entry, since the entire purpose is to stop people trusting silence. Every entry
    /// below was verified on 2026-09-20/21 by running it or by reading the file that reads it.</para>
    ///
    /// <para>To add one: arm it, confirm on which lanes it produces output, then add a row. Do
    /// NOT add a row from reading a name.</para>
    /// </remarks>
    public static class InstrumentRegistry
    {
        /// <summary>The registered instruments. See the class remarks before adding a row.</summary>
        public static readonly Instrument[] All =
        {
            // ---- microword engine (CpuND500UC) -------------------------------------------
            new Instrument("ND500UC_TRAPREC", "TRAPREC", InstrumentLane.Microword,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "the 46B trap record as SINTRAN receives it, plus the faulting segment's swapper "
                + "descriptor; the ONLY way to see link.0o22 bit 9 (the write flag) on this lane, "
                + "because the microcode writes the record and the servicer posts none"),

            new Instrument("ND500UC_STATEDUMP", "STATEDUMP", InstrumentLane.Microword,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "ONE state dump to its own file - the whole control store with LARG decoded, the "
                + "AM/AL registers and the table regions - with NO behaviour log. State that does "
                + "not change during a run belongs in a file you can grep: `grep '^CS 007771'` "
                + "gives the PST base in a second, where it used to cost a 4-minute boot. About "
                + "700 KB, against hundreds of megabytes for ND500UC_LOADLOG"),

            new Instrument("ND500UC_ITRACE_WINDOW", "ITRACE", InstrumentLane.Microword,
                "CPU/RetroCore.CPU.Microcode.ND500UC/src/CpuND500UC.Diagnostics.cs",
                "macro-instruction trace inside a P window (`lo-hi`, hex) - the MICROWORD "
                + "counterpart of the functional lane's ND500_ITRACE_WINDOW, added because lane "
                + "comparison at instruction level previously only worked in one direction. "
                + "SAMPLES AT `jmpmapFamily && PRF,EOP`, the condition the engine already uses to "
                + "mean 'instruction boundary', so a row's P is the NEXT instruction and its "
                + "registers are the state AFTER the one that just completed - THE SAME POINT the "
                + "functional lane samples. Sampling one boundary either side would shift every row "
                + "by one instruction and make a lane diff meaningless while still looking "
                + "plausible. 4096-row ring; the printer reports the total too, so a wrapped ring "
                + "says so instead of passing as complete. "
                + "TWO LIMITATIONS, MEASURED 2026-09-27, READ BEFORE TRUSTING A ROW: (1) P is the "
                + "HARDWARE P and can TRAIL the next instruction's start by the operand bytes not "
                + "yet consumed, because only AD,PC moves P - a 6-byte instruction at 0x08000624 "
                + "gave a row P of 0x08000627. Register values are right and rows are ordered, but "
                + "a row's P is NOT always an instruction address. (2) A P WINDOW CANNOT TELL "
                + "PROCESSES APART: NC and the SWAPPER both live at 0x0800xxxx in their own "
                + "segments, and a window there returned 5082 rows of which EVERY ONE was the other "
                + "process (B in segment 1) while NC's own frame never appeared. Filter on B, or on "
                + "L - which is on every row precisely so a routine's entry names its real CALLER. "
                + "Needed because an ADDRESS WATCH CANNOT "
                + "FOLLOW A FRAME SLOT: the slot is on the stack and its physical address is reused "
                + "by every frame at that depth (measured 2026-09-26 - a watch on one caught 19 "
                + "writes from all over the program and none from the routine under study)"),

            new Instrument("ND500UC_ITRACE_KEEPFIRST", "ITRACE", InstrumentLane.Microword,
                "CPU/RetroCore.CPU.Microcode.ND500UC/src/CpuND500UC.Diagnostics.cs",
                "set to 1 and the ring holds the EARLIEST rows then stops, instead of the latest. "
                + "PAIR IT WITH ND500UC_ITRACE_ARM: armed at the last event two lanes agree on, the "
                + "instructions that matter are the NEXT few hundred, and a last-N ring throws exactly "
                + "those away - measured 2026-09-27, an armed trace recorded 23935 rows and discarded "
                + "the first 19839, which were the ones containing the divergence. Same name and "
                + "meaning as the functional lane's ND500_ITRACE_KEEPFIRST. Note the opposite trap: "
                + "keep-first WITHOUT a trigger fills with startup and never reaches the event"),

            new Instrument("ND500UC_TRAP_ADDRS", "TRAPADDRS", InstrumentLane.Microword,
                "Buses/RetroCore.Buses.NDBus/src/CpuND500UCAdapter.cs",
                "comma-separated hex LOGICAL addresses dumped at each trap, 8 bytes each, WITH the "
                + "physical address beside the value. The physical address is the point: a GLOBAL can "
                + "then be aimed at with ND500UC_PHYSWATCH, whereas a stack slot cannot (its physical "
                + "address is shared by every frame at that depth). Requires ND500UC_TRAPREC. "
                + "READ IT AT THE RIGHT MOMENT: a trap is a DIFFERENT moment from the instruction "
                + "under study, with a different mapping - measured 2026-09-27, a global that the "
                + "program demonstrably loads read as `----Fault` in 286 of 287 traps, and I briefly "
                + "withdrew a correct decode on the strength of it"),

            new Instrument("ND500UC_ITRACE_ARM", "ITRACE", InstrumentLane.Microword,
                "CPU/RetroCore.CPU.Microcode.ND500UC/src/CpuND500UC.Diagnostics.cs",
                "`hexPc:count` - hold ND500UC_ITRACE_WINDOW recording until that PC has been seen "
                + "`count` times, then record normally. The trigger is counted BEFORE the window "
                + "test, so it can arm on one address and watch a DIFFERENT range. ADDED because "
                + "neither ring mode could reach the NC-A06 divergence: it is at the 58th allocation "
                + "of 848, so a last-N ring loses it behind millions of later instructions and a "
                + "keep-first ring fills with startup long before it. Arming on the allocator's entry "
                + "at hit 57 puts the ring exactly on the fork. An unparsable value records from the "
                + "START rather than never, so a typo cannot masquerade as 'the trigger never fired'"),

            new Instrument("ND500UC_ITRACE_FRAMEWORDS", "ITRACE", InstrumentLane.Microword,
                "CPU/RetroCore.CPU.Microcode.ND500UC/src/CpuND500UC.Diagnostics.cs",
                "comma-separated HEX byte offsets from B whose words are captured on each "
                + "ND500UC_ITRACE_WINDOW row - same name and meaning as the functional lane's knob, "
                + "so the two traces diff line for line. A slot that cannot be translated prints "
                + "dashes and the reason, never a zero, because zero is a real value in the "
                + "structures this was built to inspect"),

            new Instrument("ND500UC_TRAPREC_FILE", "", InstrumentLane.Microword,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "writes EVERY trap record, raw and IN ORDER, to the named file - the tally on the "
                + "console is deduped and therefore destroys order, which is what shows whether a "
                + "fault address marches or repeats. NEEDED BECAUSE THE CONSOLE DUMP IS LOSSY: "
                + "measured 2026-09-26, a run whose header said '905 total, 899 distinct' delivered "
                + "only 296 of those rows to the terminal, and not as a tail truncation - the last "
                + "fault was there - so a census taken from the console contradicted the count "
                + "printed directly above it while looking entirely plausible. Same reason "
                + "ND500UC_LOADLOG is file-backed"),

            new Instrument("ND500UC_PT_DUMP", "PTWALK", InstrumentLane.Microword,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "walks the classic segment and page tables at every process RESTART, for "
                + "`psn:hexAddress` targets given in the value (e.g. `13:0802D58C`), and prints "
                + "beside each walk what this lane's own translation buffer answers for the same "
                + "address. THE TWO SIDES ARE THE POINT (plan item X5): MmsChannel never reads the "
                + "tables - the microcode owns them - so a table entry that is live while the "
                + "buffer misses means the lane's translation is at fault, and a table with nothing "
                + "in it means the page was never installed where this walk looks. One side alone "
                + "cannot tell those apart. TARGETS ARE EXPLICIT, NOT INFERRED from the last fault: "
                + "a probe aimed by inference at the wrong window reports true and irrelevant "
                + "things forever (measured 2026-08-28, PSTWATCH on a table the walk never read). "
                + "An unreadable cell prints `??` and never a zero, because zero is a REAL table "
                + "value here - it is how 'no mapping' is encoded"),

            new Instrument("ND500UC_WALKTRAIL", "", InstrumentLane.Microword,
                "CPU/RetroCore.CPU.Microcode.ND500UC/src/CpuND500UC.Diagnostics.cs",
                "per-word trail of the MMS walker's decision words - operands, condition, both "
                + "candidate successors and the one taken"),

            new Instrument("ND500UC_CAPTRAIL_FILE", "", InstrumentLane.Microword,
                "CPU/RetroCore.CPU.Microcode.ND500UC/src/CpuND500UC.Diagnostics.cs",
                "capability-table access trail to a file"),

            // ---- functional CPU (CpuND500) ------------------------------------------------
            // NOTE the declaring file: the HARNESS reads these, and CpuND500.Execute.cs only
            // DOCUMENTS them. The anti-decay test caught that assumption immediately when this
            // registry was seeded - which is the point of the field.
            new Instrument("ND500_ITRACE_WINDOW", "ITRACE", InstrumentLane.Functional,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "retired instructions inside a P window, with registers - the instrument that "
                + "decoded LINKER's scan loop and NC's faulting pointer load"),

            new Instrument("ND500_ITRACE_FRAMEWORDS", "ITRACE", InstrumentLane.Functional,
                "CPU/RetroCore.CPU.ND500/src/CpuND500.Execute.cs",
                "frame locals captured per traced row (comma-separated hex offsets from B), so a "
                + "loop's bound check can be read without a separate watch"),

            // ---- functional-lane knobs surfaced 2026-09-24 when the coverage scan stopped being
            // blind to the plain ND500_ prefix. Lane is established, not assumed: each is read
            // inside a `CpuND500` partial or inside `Instructionset`, and `Instructionset` is
            // constructed ONLY by CpuND500.cs - nothing in the microword package builds one.
            new Instrument("ND500_FRAMEPROBE", "", InstrumentLane.Functional,
                "CPU/RetroCore.CPU.ND500/src/CpuND500.Execute.cs",
                "frame offsets to probe per instruction, comma-separated (0x hex or plain "
                + "decimal). Parsed once before the run; a null result means the probe is off and "
                + "the per-instruction path is never reached, so an unset variable costs nothing"),

            new Instrument("ND500_MONTRACE", "", InstrumentLane.Functional,
                "CPU/RetroCore.CPU.ND500/src/CpuND500.MonTrace.cs",
                "arms the MON-call tracer - ANY value, including an empty string, arms it, since "
                + "presence is the test. Tags the ND-500-side physical reads and writes from a MON "
                + "dispatch until the next one, so the answer read back is visible beside the "
                + "message sent. Read-only: it never changes behaviour"),

            new Instrument("ND500_FRAME_LOG", "", InstrumentLane.Functional,
                "CPU/RetroCore.CPU.ND500/src/Instructions/CALL/FrameLog.cs",
                "names a FILE for one line per ENTS/RET - a boot is ~50,000 lines, so it writes to "
                + "disk rather than the log. For a frame chain going wrong, where a wrong B "
                + "poisons every operand the frame addresses. The caller owns the file, deletion "
                + "included; off unless the path is set"),

            new Instrument("ND500_HEAPLOG", "", InstrumentLane.Functional,
                "CPU/RetroCore.CPU.ND500/src/Instructionset.BuddySystem.cs",
                "names a FILE for one line per GETB carrying the WHOLE heap descriptor the buddy "
                + "allocator actually read - for 'no heap blocks available', where the question is "
                + "what the allocator saw, not what we think was there"),

            new Instrument("ND500_DEMANDTRAIL_SEG", "DEMAND-TRAIL", InstrumentLane.Functional,
                "CPU/RetroCore.CPU.ND500/tests/nd500if/Nd500UCSintranBootTests.cs",
                "demand-built data segments and capability clears; -1 records every segment. Its "
                + "counters are valid even when the ring is off"),

            new Instrument("RETROCORE_ND500_PHYSWATCH_ADDRS", "", InstrumentLane.Functional,
                "CPU/RetroCore.CPU.ND500/src/CpuND500.Memory.cs",
                "ND-500 PHYSICAL-address write watch. FUNCTIONAL LANE ONLY - it hooks CpuND500's "
                + "memory path, so on the microword lane it is armed and silent, exactly like "
                + "ND500_SEGDESC_PSN. Registered 2026-09-21 after it was reached for to find who "
                + "fills a swapper segment descriptor on a microword-lane run; ND500UC_TRAPREC is "
                + "the microword lane's way at that descriptor. SINCE 2026-09-22 the microword "
                + "lane has its own: ND500UC_PHYSWATCH"),

            new Instrument("ND500UC_PHYSWATCH_SPAN", "", InstrumentLane.Microword,
                "CPU/RetroCore.CPU.Microcode.ND500UC/src/CpuND500UC.Diagnostics.cs",
                "how many bytes on each side of an address in ND500UC_PHYSWATCH also count as a hit "
                + "(decimal, 0 when not given); does nothing without ND500UC_PHYSWATCH"),

            new Instrument("ND500UC_PHYSWATCH", "", InstrumentLane.Microword,
                "CPU/RetroCore.CPU.Microcode.ND500UC/src/CpuND500UC.Diagnostics.cs",
                "ND-500 PHYSICAL-address write watch for the MICROWORD lane - the other half of "
                + "RETROCORE_ND500_PHYSWATCH_ADDRS, which only ever hooked the functional lane. "
                + "Comma/space/semicolon-separated HEX physical BYTE addresses; ND500UC_PHYSWATCH_SPAN "
                + "(decimal, default 0) widens each to a range. Read CpuND500UC.PhysWatchLog for the "
                + "rows and PhysWatchHits for the TOTAL, which keeps counting past the row cap. "
                + "Each row names the store path it came through (paging-off / translated / "
                + "page-crossing) plus the macro instruction, P, opcode and CS address of the writer. "
                + "A write WIDER than one byte counts as a hit when the watched byte falls anywhere "
                + "inside it. Added because the SINTRAN 'who writes descriptor byte 0o24' question "
                + "was parked for want of exactly this - the microword lane had only a LOGICAL "
                + "address watch, which cannot ask about a physical byte"),

            // ---- ND-100 side (available whichever ND-500 lane runs) -----------------------
            new Instrument("RETROCORE_ND100_OFTWATCH_ADDR", "OFTWATCH", InstrumentLane.Nd100,
                "CPU/RetroCore.CPU.ND100/src/CpuND100.OftWatch.cs",
                "open-file-table accesses with a decoded indexed= flag; OPTAB is 147515B and "
                + "BPOOL 147715B, so a window that stops short of BPOOL sees only the boot clear"),

            new Instrument("RETROCORE_ND100_OFTWATCH_SPAN", "OFTWATCH", InstrumentLane.Nd100,
                "CPU/RetroCore.CPU.ND100/src/CpuND100.OftWatch.cs",
                "how many words of the OFT to watch - needs ~640 to cover OPTAB and BPOOL together"),

            // ---- the ND-100/ND-500 shared message RAM (a THIRD memory) --------------------
            new Instrument("ND100_MPMWATCH", "MPMWATCH", InstrumentLane.BothNd500,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "who wrote a cell of the shared ND-100/ND-500 message RAM, with the writer's PC. "
                + "Window is an ND-100 PHYSICAL BYTE address, writes only unless ':R'. This is "
                + "the ONLY instrument that can answer it across the bridge: the message lives "
                + "in the interface's own device RAM, which CpuND100.DiagMemWatchAddr (ND-100 "
                + "MAIN memory, words) and the ND-500 physical watch both cannot see. VERIFIED "
                + "2026-09-21 - it shows 0x420DB6 (SWPST) being written 178 times. Aim it TIGHT: "
                + "a wide window wrapped the ring at 8192 of 36454 records. "
                + "ALSO STAMPS X/B/A/L per row (2026-09-22), because the PC answers 'who wrote "
                + "this cell' and not 'where did the value come from' - a block-copy loop like "
                + "ENT0 writes a whole record from one PC without deciding any byte of it, and "
                + "the copy source is in X or B. Registers print in OCTAL; a row with no X= was "
                + "NOT captured and does not mean the register held zero"),

            new Instrument("ND100_CODEDUMP", "CODEDUMP", InstrumentLane.Nd100,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "read ND-100 CODE out of the running machine and disassemble it. "
                + "ND100_CODEDUMP=<octalWordAddr>[:<octalWords>][,<more>] - logical word addresses, "
                + "translated through the CURRENT page table, printed in octal and written as a raw "
                + ".bin for nd100-dis. ALWAYS PASS A REGION YOU ALREADY KNOW as a control: ENT0 at "
                + "0o11302 must disassemble as a five-word loop ending JMP -4. Three traps, each of "
                + "which yields a plausible WRONG listing rather than an error - the .bin is LOW "
                + "BYTE FIRST; nd100-dis -s is a file OFFSET not an address; and translation is "
                + "PER-LEVEL, so a region belonging to another level reads as convincing nonsense "
                + "(measured 2026-09-23: ENT0 came out right and 0o34320 did not, in the same dump)"),

            new Instrument("RETROCORE_ND100_PCWATCH", "ND100-PCWATCH", InstrumentLane.Nd100,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "hits on up to 32 ND-100 logical PCs (comma-separated hex) with A/D/T/X/B/L at "
                + "each hit - the instrument that caught the segment STATE in register A and the "
                + "psn in T. PAIR IT WITH RETROCORE_ND100_PCWATCH_PIL: a logical PC is shared "
                + "between overlays and interrupt levels, and an unfiltered watch fills the log "
                + "with a driver's PIL-14 hits before the one you want"),

            new Instrument("RETROCORE_ND100_PCWATCH_PIL", "ND100-PCWATCH", InstrumentLane.Nd100,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "PIL filter for the PC watch; -1 = any level. Not optional in practice"),

            new Instrument("ND100_LOGWATCH", "", InstrumentLane.Nd100,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "writes to one ND-100 LOGICAL address with PC, PIL and value "
                + "(<logicalOctal>[:<pil>[:<maxRows>]]). Use this rather than the PHYSICAL "
                + "DiagMemWatchAddr when the cell exists only as a logical address on one "
                + "interrupt level - the physical sibling's own remarks say it cannot name such "
                + "a cell, because background levels map the same logical word elsewhere"),

            new Instrument("ND100_LOGWATCH_VAL", "", InstrumentLane.Nd100,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "value filter for ND100_LOGWATCH - <octal> for that exact word, 'nz' for non-zero "
                + "only. The row cap is FIRST-N, not a ring, so a cell the boot zero-fills spends "
                + "the whole budget before anything interesting happens: watching 0o177104 took "
                + "5151 hits and kept 200 boot-clear zeros. Filter first, then read the banner's "
                + "hits= as the real denominator"),

            // ---- the ND-100 instruction trace and its window/budget controls. All ND-100 side,
            // so they serve whichever ND-500 lane runs.
            new Instrument("ND100_TRACE_AT_MON", "", InstrumentLane.Nd100,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "OCTAL monitor number whose next call opens a one-call ND-100 trace window. Armed "
                + "at the RUN step deliberately, so the PLACE-DOMAIN phase's own calls of that "
                + "number do not open it - arm it earlier and you trace the wrong call"),

            new Instrument("ND100_TRACE_AT_MON_HOLD", "", InstrumentLane.Nd100,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "keeps that window open across n monitor-call restarts, default 1. Needed because "
                + "the interesting write can land AFTER the call's own answer: measured 2026-09-23, "
                + "the install word `0xEB28` appears between the 412B's restart and the swapper's "
                + "next 377B, so a 1-restart window closes before it"),

            new Instrument("ND100_TRACE_AT_RUN", "", InstrumentLane.Nd100,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "a PC window armed at the RUN step. **SILENTLY IGNORED unless the value contains a "
                + "colon** - the parser requires the `lo:hi` form, so a single address sets nothing "
                + "and reports nothing"),

            new Instrument("ND100_TRACE_CAP", "", InstrumentLane.Nd100,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "instruction budget for an armed trace, default 400000. An NC compile is millions "
                + "of ND-100 instructions, so a long capture needs this raised. Read into a "
                + "`static readonly`, i.e. FROZEN AT TYPE INIT - in a multi-test process the first "
                + "test to touch the type fixes it for every test after it"),

            new Instrument("ND100_TRACE_NOCLAMP", "", InstrumentLane.Nd100,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "=1 keeps the full batch size while the trace is armed. **THE CLAMP IT DISABLES "
                + "CHANGES THE RUN**: measured 2026-09-23, with the 100k clamp the LINKER run HANGS "
                + "on 'SPECIAL-LOAD USLIB3' (runs 11 and 13) while the same run without the trace "
                + "passes (run 12), and with the trace armed and the clamp off it passes. So an "
                + "armed ND-100 trace can hang a run all by itself - suspect the instrument before "
                + "the machine"),

            // ---- the MMS shadow page-table tracer. ND-100 MMU state, so it serves whichever
            // ND-500 lane runs. Declared in the ND-100 CPU tree, not in the harness.
            new Instrument("ND100_PT_TRACE", "", InstrumentLane.Nd100,
                "CPU/RetroCore.CPU.ND100/src/Nd100PageTableTrace.cs",
                "names an OUTPUT FILE and thereby enables tracing of every write into the MMS "
                + "shadow page-table window, with the writing PC - built for 'the guest faults "
                + "forever on a page-table entry that was never written'. Setting it to anything "
                + "non-empty turns it ON, since the value IS the path; inert otherwise, costing "
                + "one static bool test on the shadow-write path"),

            new Instrument("ND100_PT_TRACE_LO", "", InstrumentLane.Nd100,
                "CPU/RetroCore.CPU.ND100/src/Nd100PageTableTrace.cs",
                "first shadow address of the traced window, default 0. **A LEADING ZERO MEANS "
                + "OCTAL**, matching ND convention - `0176200` is octal, `176200` is decimal and a "
                + "different cell entirely. Pairs with ND100_PT_TRACE_HI to select one page table"),

            new Instrument("ND100_PT_TRACE_HI", "", InstrumentLane.Nd100,
                "CPU/RetroCore.CPU.ND100/src/Nd100PageTableTrace.cs",
                "last shadow address of the traced window, default 0177777. Same octal rule as "
                + "ND100_PT_TRACE_LO. `0176200`-`0176377` selects page table 9 in the 16-table "
                + "MMS-2 extended layout"),

            new Instrument("ND100_PT_TRACE_MAX", "", InstrumentLane.Nd100,
                "CPU/RetroCore.CPU.ND100/src/Nd100PageTableTrace.cs",
                "line cap, default 2000000. A FIRST-N cap, not a ring, so a busy window spends it "
                + "on the earliest writes - narrow the address window rather than raising this if "
                + "the interesting writes come late"),

            new Instrument("ND100_MON_TRACE_ALL", "MONALL", InstrumentLane.Nd100,
                "CPU/RetroCore.CPU.ND100/src/Sintran/SintranLayer.cs",
                "=1 collects EVERY ND-100 monitor call, not just the DataCommunication ones, with "
                + "P/A/B/X/T and PIL. Two gates had to come off for it to work at all - the "
                + "DataCommunication filter AND the harness's log level - so it collects into a "
                + "list the harness prints, not into the log. It reads A on ENTRY, so it names "
                + "WHICH calls happened and NEVER which one failed. Its dump sat behind the "
                + "functional-lane guard until 2026-09-25 and was microword-blind: 4301 calls on "
                + "one lane, nothing on the other. Registered so the guard test can see it"),

            new Instrument("ND100_LOGWATCH2", "", InstrumentLane.Nd100,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "a SECOND logical cell for the same watch, sharing ND100_LOGWATCH's log, pil and "
                + "cap (it sets DiagLogWatchAddr2). Same lane and same blind spots as its sibling; "
                + "the shared cap means two busy cells can starve each other"),

            new Instrument("ND100_LOGWATCH_AT_RUN", "", InstrumentLane.Nd100,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "=1 defers arming ND100_LOGWATCH until the RUN step. Pure timing, not a different "
                + "probe - for a cell the boot writes heavily before the interesting work starts, "
                + "so the FIRST-N row cap is not spent on setup traffic"),

            new Instrument("ND100_VALFIND", "VALFIND", InstrumentLane.Nd100,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "every write of one VALUE to ANY ND-100 address - for 'where does this number "
                + "come from', when the cell is not known up front. BLIND SPOT: it hooks the "
                + "ND-100 write path only and can NEVER see ND-500 memory, so it says nothing "
                + "about the swapper descriptors at 0x08038000 - a null there is not evidence"),

            // ---- ND-100 entry watch and its filters (added 2026-09-24) --------------------
            // All of these read the ND-100 side only, so they serve whichever ND-500 lane runs;
            // their dump sits well before the harness's `if (_nd500cpu != null)` block, which the
            // guard test re-checks on every run rather than taking this comment's word for it.
            new Instrument("ND100_ENTRYWATCH", "ENTRYWATCH", InstrumentLane.Nd100,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "records where control came FROM each time the ND-100 PC enters <octalLo>-<octalHi>, "
                + "with A/D/T/X/B/L and the level. READ THE 'from' PC CAREFULLY: it is the previous "
                + "instruction, which is a RETURN as often as a call - L equal to the landing "
                + "address is the tell"),

            new Instrument("ND100_ENTRYWATCH_WORD", "ENTRYWATCH", InstrumentLane.Nd100,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "also records the raw instruction word AT the landing PC, through the page table "
                + "live at that moment. This is the only honest way to check a carved listing "
                + "against the machine: an end-of-run ND100_CODEDUMP translates through whatever "
                + "table is current when the run ENDS, which is a different overlay"),

            new Instrument("ND100_ENTRYWATCH_FROMPC", "ENTRYWATCH", InstrumentLane.Nd100,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "keeps only hits arriving from this <octal> PC. With a wide range this NAMES THE "
                + "LIVE TARGET of one call, which no carved literal pool can be trusted for. It "
                + "also REPLACES the came-from-outside-the-range test, because a range wide enough "
                + "to hold an unknown target contains the source too"),

            new Instrument("ND100_ENTRYWATCH_B", "ENTRYWATCH", InstrumentLane.Nd100,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "keeps only hits whose B matches. One logical address belongs to several overlays "
                + "at once here, and the busy ones wrap the ring past the rows that matter - a "
                + "watch on 0o75604 took 1466 hits where 2 were wanted"),

            new Instrument("ND100_ENTRYWATCH_INSTR", "ENTRYWATCH", InstrumentLane.Nd100,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "keeps only hits in a <from>-<to> instruction window. WEAKEST of the three filters "
                + "and it produced a FALSE NEGATIVE that was published: this fixture's counts move "
                + "~500k between runs, so a window tight enough to isolate an event cannot be aimed "
                + "in advance. Prefer the frame or source filter"),

            new Instrument("ND100_ENTRYWATCH_TRACE", "ENTRYTRACE", InstrumentLane.Nd100,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "the next <n> PCs executed after a hit, for the first few hits - one run walks a "
                + "routine through the LIVE overlay instead of one 2.5-minute run per instruction. "
                + "PCs only, so unlike a memory probe it cannot disturb the run"),

            new Instrument("ND100_ENTRYWATCH_PRETRACE", "ENTRYPRE", InstrumentLane.Nd100,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "the <n> PCs executed BEFORE a hit - 'how did control get here', which is "
                + "unanswerable from a listing when the caller is in resident SINTRAN, where every "
                + "carved .dis we hold starts at the segment base 0o40000. Snapshots the existing "
                + "PC ring, so it costs nothing in the instruction loop"),

            new Instrument("ND100_ENTRYWATCH_FRAMEWORD", "ENTRYWATCH", InstrumentLane.Nd100,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "reads [B+<signed decimal>] at each hit. **DO NOT USE - IT CHANGES THE RUN.** "
                + "MEASURED: armed, the NC-A06 fixture FAILED twice at ~1m36s; not armed it PASSED "
                + "at ~2m23s, same pack and build. A translate that FAILS leaves fault state the "
                + "guest's next access inherits. Measure the CONSEQUENCE instead - watch the PC "
                + "after a load and read A"),

            // ---- the ND-500-side MPM window. The trace lives on the bus interface, which exists
            // whichever engine runs, so it serves BOTH ND-500 lanes - same as ND100_MPMWATCH.
            new Instrument("ND500_MPMWATCH", "gate5R", InstrumentLane.BothNd500,
                "CPU/RetroCore.CPU.ND500/tests/nd500if/Nd500UCSintranBootTests.cs",
                "MPM window as \"<baseHex>,<lenDec>\". **IT DOES NOT SWITCH THE TRACE ON - THE "
                + "TRACE IS ALWAYS ON.** EnableWindow runs unconditionally with a default window "
                + "of 0x00420D30 +512, so an unset variable means you are watching the mailbox "
                + "blocks, not nothing. A value that fails to parse ALSO falls back to that "
                + "default, with one printed warning that is easy to miss"),

            new Instrument("ND500_MPMWATCH_CAP", "gate5R", InstrumentLane.BothNd500,
                "CPU/RetroCore.CPU.ND500/tests/nd500if/Nd500UCSintranBootTests.cs",
                "ring size in entries. The trace is BYTE-granular, so a window spanning a 2048-byte "
                + "page frame fills 8192 slots in one pass and rolls the interesting tail away - "
                + "raise this before widening the window, or the widening loses what it was for"),

            new Instrument("ND500_MPMWATCH_READS", "gate5R", InstrumentLane.BothNd500,
                "CPU/RetroCore.CPU.ND500/tests/nd500if/Nd500UCSintranBootTests.cs",
                "=1 records READS as well as writes. This is the window's POSITIVE CONTROL: "
                + "writes-only cannot tell 'nothing wrote here' from 'the window is aimed at the "
                + "wrong address', because both print zero lines. With reads on, a silence that "
                + "sits beside demonstrable reads is a fact about the machine, not about the knob"),

            // ---- boot-fixture selectors surfaced 2026-09-24 (NOT probes - lane None) ------
            // These CONFIGURE the run rather than observe it, so they have no lane. Each row
            // records its DEFAULT, because the dangerous ones are the variables that still do
            // something when unset - "I did not set it, so it is off" is wrong for two of these.
            new Instrument("ND500_DOMAIN", "", InstrumentLane.None,
                "CPU/RetroCore.CPU.ND500/tests/nd500if/Nd500UCSintranBootTests.cs",
                "which domain the fixture places. **DEFAULTS TO CPU-STAT when unset** - an unset "
                + "variable does not mean 'no domain', it means you ran CPU-STAT"),

            new Instrument("ND500_EXPECT", "", InstrumentLane.None,
                "CPU/RetroCore.CPU.ND500/tests/nd500if/Nd500UCSintranBootTests.cs",
                "the string the run output must contain. **DEFAULTS TO 'Sintran III' when unset**, "
                + "so the assertion is always live - leaving it unset does not disable the check, "
                + "it checks something weak instead"),

            new Instrument("ND500_FLOPPY", "", InstrumentLane.None,
                "CPU/RetroCore.CPU.ND500/tests/nd500if/Nd500UCSintranBootTests.cs",
                "path to a floppy image to mount. SILENTLY IGNORED when the path does not exist "
                + "(the guard tests File.Exists), so a typo mounts nothing and the run continues "
                + "as if the variable had not been set"),

            new Instrument("ND500_INPUT", "", InstrumentLane.None,
                "CPU/RetroCore.CPU.ND500/tests/nd500if/Nd500UCSintranBootTests.cs",
                "text typed to the domain once it is running. Off when unset or blank"),

            new Instrument("ND500_PROMPT", "", InstrumentLane.None,
                "CPU/RetroCore.CPU.ND500/tests/nd500if/Nd500UCSintranBootTests.cs",
                "when set, the fixture WAITS FOR THIS STRING instead of polling for a stall - a "
                + "different completion rule, not just a different message. Sequence on the "
                + "rendered output, never on a stall, whenever the prompt is known"),

            new Instrument("ND500_CREATE_FILE", "", InstrumentLane.None,
                "CPU/RetroCore.CPU.ND500/tests/nd500if/Nd500UCSintranBootTests.cs",
                "a file to create on the pack before the run. Off when unset or blank"),

            // ---- harness selectors and budgets (NOT probes - lane None) -------------------
            new Instrument("RETROCORE_ND500_MICROWORD_CS", "MICROWORD", InstrumentLane.None,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "LANE SELECTOR: names a 147456-byte CONT-STORE-10611.DATA and switches the ND-500 "
                + "harness to the microword engine"),

            new Instrument("ND500UC_BOOT_REALCPU", "", InstrumentLane.None,
                "CPU/RetroCore.CPU.ND500/tests/nd500if/Nd500UCSintranBootTests.cs",
                "LANE SELECTOR, and its polarity is BACKWARDS: 1 = the FUNCTIONAL CpuND500"),

            new Instrument("RETROCORE_BIGDISK0L_DOMS", "", InstrumentLane.None,
                "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs",
                "which pack image the domain fixtures boot; several investigations need a "
                + "specific pack and fail on the default one"),
        };

        /// <summary>The instruments that can produce output on <paramref name="lane"/>.</summary>
        public static System.Collections.Generic.IEnumerable<Instrument> ForLane(InstrumentLane lane)
        {
            foreach (Instrument i in All)
            {
                if (i.Lanes != InstrumentLane.None && (i.Lanes & lane) != 0)
                {
                    yield return i;
                }
            }
        }

        /// <summary>Looks up an instrument by its environment variable, or null.</summary>
        public static Instrument? Find(string env)
        {
            foreach (Instrument i in All)
            {
                if (string.Equals(i.Env, env, StringComparison.Ordinal))
                {
                    return i;
                }
            }
            return null;
        }

        /// <summary>
        /// One line per environment variable that is SET but cannot produce output on
        /// <paramref name="lane"/>. Print this at run start: it converts the worst failure mode -
        /// an armed instrument answering with silence - into a visible statement.
        /// </summary>
        public static System.Collections.Generic.List<string> ArmedButUnavailable(InstrumentLane lane)
        {
            var bad = new System.Collections.Generic.List<string>();
            foreach (Instrument i in All)
            {
                if (i.Lanes == InstrumentLane.None)
                {
                    continue;                       // selectors and budgets are not probes
                }
                if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(i.Env)))
                {
                    continue;                       // not armed, so not a problem
                }
                if ((i.Lanes & InstrumentLane.Nd100) != 0)
                {
                    // AN ND-100 PROBE IS NEVER UNAVAILABLE FOR A LANE REASON. `lane` names which
                    // ND-500 is running; the ND-100 is running either way, so `Nd100` must not be
                    // bit-tested against it. It is a separate flag (8), so the old
                    // `(i.Lanes & lane) == 0` test made every ND-100 instrument look dead.
                    //
                    // Measured 2026-09-21: with RETROCORE_ND100_OFTWATCH_ADDR armed on the
                    // microword lane the harness printed "INSTRUMENT WILL BE SILENT ... produces
                    // NOTHING on Microword" AND THEN PRINTED 154 HITS. That is the mirror of the
                    // silence this registry exists to prevent - a warning declaring a working
                    // instrument dead - and it is just as likely to be believed.
                    continue;
                }
                if ((i.Lanes & lane) == 0)
                {
                    bad.Add($"{i.Env} is SET but produces NOTHING on {lane} (it serves {i.Lanes}) "
                        + $"- {i.Question}");
                }
            }
            return bad;
        }
    }
}
