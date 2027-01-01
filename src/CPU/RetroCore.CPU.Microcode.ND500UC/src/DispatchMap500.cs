//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// Evidence grade of a dispatch-map row, per the graded reconstruction in
    /// <c>ND500-STANDARD-OPCODE-MAP-2026-08-11.md</c>, in the docs folder of the
    /// ND500UC project (a sibling repository, not this one).
    /// The map PROM itself (5004 SEQUENCER card) is NOT preserved; every row here
    /// is a reconstruction and carries its evidence grade so the differential
    /// oracle (functional CpuND500 vs this engine) can grade the inferred ones.
    /// </summary>
    /// <remarks>
    /// <para><b>THE NUMBERS ARE LABELS, NOT A RANK.</b></para>
    /// Nothing in the solution compares one grade against another - every use is an
    /// equality test - and the values must not be read as a ladder with 4 at the top.
    /// They cannot be, because the two strongest-looking names rest on evidence of
    /// opposite quality:
    ///  - <c>SemanticVerified</c> comes from READING THE MICROCODE, which is the spec.
    ///  - <c>OracleVerified</c> comes from agreeing with the functional CpuND500, which
    ///    is another reconstruction of the same machine.
    /// Two implementations agreeing can be two approximations agreeing, so an oracle
    /// confirmation catches REGRESSIONS and never establishes fidelity. Ranked by how
    /// much they actually prove, <c>OracleVerified</c> sits BELOW <c>SemanticVerified</c>,
    /// which is the reverse of the numbering. The numbering was not changed to match,
    /// because a renumber would alter nothing the code does while silently rewriting
    /// every grade recorded in a comment or a document; the ordering claim is corrected
    /// here instead, where every reader of the enum meets it.
    /// </remarks>
    public enum MapGrade : byte
    {
        /// <summary>No row - the reconstruction has nothing for this opcode. Routed
        /// to the illegal entry 000453B, which IS the real PROM behavior for
        /// genuinely undefined codes (guide rule + 69 `JMP 453` stubs in the entry
        /// region), but for a DEFINED opcode this routing is a reconstruction gap,
        /// not verified hardware truth.</summary>
        Unmapped = 0,

        /// <summary>Documented opcode->entry pair from the Micro Program Guide
        /// ch.16 tables (the user-instruction area).
        ///
        /// WARNING - this grade certifies the MAP ROW ONLY. It says nothing about
        /// whether the instruction is IMPLEMENTED in this control store, and for
        /// ch.16 codepoints it usually is not: measured 2026-08-22, 124 of the 130
        /// ManualDocumented rows point at a word holding nothing but
        /// `JMP 000453` - the illegal-instruction stub. That is correct hardware
        /// behaviour (the map slot is real; §16 exists precisely so users can
        /// write their own microcode at that fixed entry), but it means a
        /// ManualDocumented row will TRAP, not execute. Do not read the populated
        /// row count as an implemented-instruction count.</summary>
        ManualDocumented = 1,

        /// <summary>The entry's microword(s) read exactly like the instruction
        /// (ALU function, OR bits, condition selects, constants all match) -
        /// map doc section 5.</summary>
        SemanticVerified = 2,

        /// <summary>The FAMILY is certain from microcode signatures but the
        /// per-entry instruction assignment inside the block follows manual/type
        /// order and is INFERRED - map doc section 6. The differential oracle
        /// must confirm these.</summary>
        FamilyInferred = 3,

        /// <summary>A previously inferred (or opcode-relabeled) row CONFIRMED by
        /// the functional-vs-microword differential oracle: the real microcode
        /// executed from this entry reproduces the functional CpuND500's
        /// architectural result for the opcode (registers, flags, memory, P).
        /// The confirming test is named in the row's comment. Note the GO/NOOP
        /// limit: identical candidate words make the ENTRY pick unobservable -
        /// only the semantics are graded (map doc section 5.6).
        ///
        /// WARNING - this is WEAKER evidence than <see cref="SemanticVerified"/>,
        /// not stronger, whatever the numbers suggest. The functional CpuND500 is
        /// another reconstruction of this machine, not the machine, so agreement
        /// between the two can be two approximations agreeing. It proves the pair
        /// has not drifted apart; it does not prove either one is right. A row
        /// worth trusting is one whose ENTRY MICROWORDS were read.</summary>
        OracleVerified = 4,
    }

    /// <summary>
    /// How the prefetch processor must parse the bytes following the opcode -
    /// the minimal shape model milestone 3a needs (guide ch.16 instruction
    /// groups 1-3 + the conditional-branch displacement idiom).
    /// </summary>
    public enum OperandShape : byte
    {
        /// <summary>No operand bytes follow the opcode (instruction group 1).</summary>
        None = 0,

        /// <summary>One general operand follows: an address-code byte plus its
        /// data part (instruction group 3; ND-05.009.4 ch.8 operand specifiers).</summary>
        GeneralOperand = 1,

        /// <summary>A 1-byte sign-extended displacement follows (conditional
        /// branches, even opcode of each pair; relative to the instruction START
        /// address - pinned by the functional CpuND500 IfEqualGo and the manual's
        /// "P holds the address of the current instruction").</summary>
        BranchDisp1 = 2,

        /// <summary>A 2-byte sign-extended displacement follows (odd opcode of
        /// each branch pair).</summary>
        BranchDisp2 = 3,

        /// <summary>A 4-byte displacement follows (the long `go` variant).</summary>
        BranchDisp4 = 4,
    }

    /// <summary>
    /// Additional decode-shape flags a map row can carry (milestone 8 - the
    /// call/frame instruction cluster).
    /// </summary>
    [Flags]
    public enum RowFlags : uint
    {
        /// <summary>No extra shape.</summary>
        None = 0,

        /// <summary>
        /// A bare inline 4-byte address part follows the opcode BEFORE the general
        /// operands (no address-code byte - ND-05.009.4 13.8 "a direct operand in
        /// the four bytes following the instruction code"). CALL; ENTM/INIT when
        /// carved. Delivered by the A,XD,DISP source (entry 000317B).
        /// </summary>
        InlineAddressFirst = 1,

        /// <summary>
        /// The LAST general operand is a constant ARGUMENT COUNT and that many
        /// argument operands follow (CALL/CALLG). The arguments are decoded into
        /// the pending walk list the target's ENTS consumes (PRF,FADC loop) -
        /// see Prefetch500's walk fields.
        /// </summary>
        CallArgs = 2,

        /// <summary>
        /// The instruction is an ENTER-type entry point - what COND,ENTER tests
        /// after CALL restarts the prefetch at the target (002345/002346).
        /// ENTS/ENTSN/ENTM/ENTD/ENTF/ENTFN/ENTT/ENTB (the functional CALL's
        /// entry-opcode list); only the mapped ones are set so far.
        /// </summary>
        IsEnter = 4,

        /// <summary>
        /// With <see cref="MapRow.OperandDest"/> on a MULTI-operand row: the
        /// destination is the FIRST operand, not the last (milestone 10).
        /// PUTBI/SETBI/CLEBI write the FIELD operand (op 0) - their second
        /// operand is the bit number; the write rides PASSAA AA,EA1 (001474B/
        /// 001502B/001510B), and EA1 still holds the field operand's address
        /// because the bit-number operand is a constant in practice.
        /// </summary>
        DestFirstOperand = 8,

        /// <summary>
        /// The I/O-memory transfer shape (RIOM - and WIOM when it gets mapped):
        /// operands 1 and 3 are WORD-typed regardless of the instruction's H
        /// prefix; only the middle buffer operand follows the instruction type.
        /// The manual's format line (ND-05.009.4 §16.23) types them explicitly:
        /// <c>H RIOM &lt;ND-100 addr/r/W&gt;,&lt;buffer/w/H&gt;,&lt;no of halfwords&gt;</c> -
        /// op 1 carries /W, op 3 (the count) is a plain word (the functional
        /// decoder's OperandDataTypeConstraint.WordOnly rows, corrected there
        /// 2026-07-29). Byte-fact anchors in the live swapper's DSEG: the RIOM
        /// count table at VA 0x0802403C is 29 32-BIT WORDS ending exactly at
        /// the fn cell 0x080240B0 (fn 22B's count 30B sits at +22B*4), and the
        /// cell holding the ND-100 word address (0x080240B4) is a word cell
        /// whose HIGH halfword is zero - an H-width ORB read of either operand
        /// delivers 0. The per-operand type sets BOTH the post-index scale
        /// (x4) and the ORB access width (4 bytes). How the real OR-logic
        /// delivers per-operand types is INFERRED (TICK-MODEL); the operand
        /// TYPES themselves are the manual's.
        /// </summary>
        IoWordOperands = 16,

        /// <summary>
        /// With <see cref="MapRow.OperandDest"/>: ORD delivers the register
        /// FIELD (Rn from the opcode's low 2 bits), NOT the destination
        /// operand's register (milestone 13 - UDIV). UDIV has TWO ORD words:
        /// 001416B writes the quotient (whose real home is the THIRD operand,
        /// served by the same word's memory request / register redirect) and
        /// 001420B writes the REMAINDER - whose only home is Rn ("remainder
        /// -&gt; Rn", ND-05.009.4 ch.11.16). With ORD = Rn both words write
        /// Rn and the remainder lands last - the final state is right on
        /// every path (the DZ arm 001407B/001410B and the zero-dividend arm
        /// 001405B/001406B follow the same two-write shape). INFERRED
        /// OR-logic routing (item 81), pinned by the UDIV oracle.
        /// </summary>
        RegisterFieldDest = 32,

        /// <summary>
        /// The instruction's general operands are 64-bit ND DOUBLES (milestone
        /// 14 - D DIV3, entry 000124B). The microcode consumes a D memory
        /// operand's MOST word by ORB and its LEAST word either by a SECOND
        /// ORB (operand 1: 000124B most + 001322B least) or by an explicit
        /// `MEM,RD1 at AA,EA1 + 4` with MV,DTOXBL (operand 2: 001323B - the
        /// least word goes to the float bus's B-least latch). The prefetch
        /// therefore delivers each memory/register D operand in TWO ORB steps
        /// (most, then least) and advances EA1 to the NEXT operand's EA when
        /// the least step completes - which is what parks EA1 on operand 2
        /// for the 001323B fetch (see Prefetch500.ReadOperandB). D CONSTANT
        /// operands deliver the same two-step way with the least word parked
        /// on the XBL latch at step 1 (milestone 20, INFERRED item 100 -
        /// :D 8-byte NC / :W 32LZ per ND-05.009.4 Table 13; the CDF rows
        /// stay unmodeled). INFERRED delivery model (item 84), pinned by
        /// the D DIV3 host-math oracle + the D ADD3 constant oracle.
        /// </summary>
        DoublePair = 64,

        /// <summary>
        /// A DIRECT signed BYTE displacement follows the general operands -
        /// the LOOPI/LOOPD `:B` forms (milestone 14): the decode arms the
        /// prefetch branch target = instruction START + displacement (the
        /// same base rule as the plain `if` branches; functional Loopi.cs
        /// "relative to instruction START address"), and the body's PRF,CEOPT
        /// (002254B) decides whether the shared exit's PRF,EOP takes it.
        /// </summary>
        TrailingDisp1 = 128,

        /// <summary>The 2-byte flavor of <see cref="TrailingDisp1"/> (the
        /// `:H` loop forms).</summary>
        TrailingDisp2 = 256,

        /// <summary>
        /// The D-twin XBL ENTRY shape (milestone 19 - D MULAD 000260B,
        /// D LOOPI 000310B, D LOOPD 000313B): the ENTRY word reads a D
        /// operand's LEAST word at `AA,EA1 + 4` with MV,DTOXBL BEFORE any ORB
        /// delivery, so:
        /// <list type="bullet">
        /// <item>The prefetch latches EA1 at DECODE time with the FIRST
        /// memory operand's EA (INFERRED item 95) - the entry read needs it
        /// at dispatch.</item>
        /// <item>ORB delivers each D operand MOST-ONLY (one delivery per
        /// operand, cursor advances) - the least half always rides the XBL
        /// latch: a memory operand's least came from the explicit EA+4
        /// MV,DTOXBL read; a REGISTER operand has no XBL memory source, so
        /// the OR-logic drives AL#m onto the float bus's least latch at the
        /// delivery (INFERRED item 96 - the entry word's stale-EA read is
        /// simply overwritten), and a CONSTANT operand's least word rides
        /// the same path (item 100 - :D NC / :W 32LZ per Table 13).
        /// Unlike <see cref="DoublePair"/> there is never a second ORB
        /// step.</item>
        /// <item>On each ORB delivery the EA latches ADVANCE to the next
        /// remaining memory operand's EA, gated by the delivering WORD's
        /// EA1INH/EA2INH bits (item 97): MULAD's op1 word 002135B has no
        /// inhibit - 002136B needs op2's EA in EA1; the LOOPI/LOOPD op1
        /// words 002244B/002261B carry EA1INH so the write-back tail's
        /// `PASSAA AA,EA1` (002251B/002266B) still hits the index operand,
        /// while EA2 is free to advance for the 002245B/002262B limit-least
        /// read.</item>
        /// <item>ORD is PAIR-aware: an XRES DOUBLE delivery writes the
        /// register pair AM#n := most / AL#n := least (MULAD's 002137B);
        /// the LOOPI/LOOPD write-back tail's TWO plain ORD words write
        /// most (002251B AM#20) then least (002252B AL#20) into a
        /// register-mode index operand's halves in order (item 99).</item>
        /// </list>
        /// </summary>
        DoubleXbl = 512,

        /// <summary>
        /// The instruction's general operands are BIT (BI) typed - the bit
        /// operand class (P4, 2026-08-19). A BI operand is a SINGLE BIT inside
        /// the byte at the effective address, so the decode differs from every
        /// other type in two ways:
        /// <list type="bullet">
        /// <item><b>Post-indexing scales by 1/8, not by the element size.</b>
        /// ND-05.009.4 p.133 (worked example, `BI2 := B.BITA(R3):H`):
        /// <c>ea = (B) + d + INT(index/8)</c>, and §7.3 "Note that
        /// post-indexing always counts the elements from the left, even if the
        /// data type is bit". The microcode agrees BIT FOR BIT: the BI operand
        /// words 005037B/005041B/005044B/005046B carry <c>AA+AB AB,1/8IX</c> -
        /// the address adder's B input is the index register divided by 8.</item>
        /// <item><b>The bit number goes to BMR.</b> The same microwords compute
        /// it with <c>ALU,ANDCB A,XD,SARG B,X#n D,BMR</c> and a short argument
        /// of 7 = <c>7 AND NOT(index)</c>, which over the low three bits is
        /// exactly the manual's <c>bn = 7 - REM(index/8)</c> (p.133:
        /// `bn = 7-REM(403B/10B) = 7-3 = 4`). The entry word then ANDs the
        /// fetched byte with the DECODED mask: 000033B (BI TEST) is
        /// <c>ALU,AND A,BMR ORB TYP,BY COND,MZRO JMP SET 1135,0</c>, and
        /// <c>A,BMR</c> presents <c>1 &lt;&lt; BMR</c> (Appendix A: "A,BMR
        /// decoded bit mask from bit mask register").</item>
        /// </list>
        /// With NO post-index the bit number is 0: ND-05.009.4 Table 11 -
        /// "BIT: The rightmost bit of a byte, specified by the byte address" -
        /// which is also what the functional CpuND500 does (BitPosition
        /// defaults to 0 and it reads <c>(byte &gt;&gt; BitPosition) &amp; 1</c>).
        /// The row's TYP stays BY: the byte holding the bit is what the memory
        /// request fetches (entry 000033B says TYP,BY outright).
        /// </summary>
        BitOperand = 1024,

        /// <summary>
        /// Every general operand AFTER the first decodes as TYP,W regardless of
        /// the row's type (2026-09-04, FREEB). <c>FREEB &lt;log size/r/BY&gt;,&lt;element/s/W&gt;</c>
        /// (ND-05.009.4 §15.14) types its first operand BY and its second W; the
        /// microcode only ever uses the second operand's ADDRESS (002646B
        /// `ALU,BDIRC B,EA1`, no ORB), so the type decides the post-index scale
        /// alone. Same per-operand mechanism as <see cref="IoWordOperands"/>.
        /// </summary>
        WordOperandsAfterFirst = 4096,

        /// <summary>
        /// The instruction's LAST general operand is an ADDRESS-ONLY table that
        /// the microcode takes through <c>ALU,BDIRC B,EA1</c> and never ORBs
        /// (2026-09-04 - the translate-table string family).
        /// </summary>
        /// <remarks>
        /// <para><see cref="Prefetch500.ConsumeEa1Read"/> refuses to consume an
        /// operand that is LAST in the list, so a B,EA1 read there returned a
        /// STALE EA1 - the previously delivered operand's address - and every
        /// byte then "translated" through whatever happened to be at it.</para>
        /// <para>The positive control that isolates it: SCOPT reads its table
        /// with the identical word (<c>004437B ALU,BDIRC B,EA1</c>) and works,
        /// 360 of 360 in the golden sweep. Its table is operand 3 of FOUR, so
        /// the mid-list consume fires. SMVTR (003624B), SMVTU (003660B), SSCAN
        /// (004551B) and SSPAN (004563B) use the same word with the table as
        /// operand 3 of THREE, and all four failed. Table mid-list worked;
        /// table last did not.</para>
        /// <para>The consume rule is declared INFERRED where it is written, and
        /// this flag widens it only for the rows that need it rather than for
        /// everything - the last-operand case is otherwise the classic
        /// "EA1 register" consumers' territory (INCR's PASSAA write), and
        /// nothing here should disturb them.</para>
        /// </remarks>
        TableOperandLast = 8192,

        /// <summary>
        /// The instruction's SECOND general operand is a single BYTE whatever
        /// the row's type says (2026-09-04 - SSCAN/SSPAN's mask). The delivering
        /// words type it outright: <c>004547B</c> and <c>004561B</c> are both
        /// <c>ALU,BDIR D,AM#20 ORB TYP,BY</c>, while the rows carry TypW for the
        /// string operands, so the mask was read four bytes wide and picked up
        /// three neighbours. Same per-operand mechanism as
        /// <see cref="IoWordOperands"/> and <see cref="WordOperandsAfterFirst"/>.
        /// </summary>
        SecondOperandByte = 16384,

        /// <summary>
        /// The instruction's FIRST general operand is ADDRESS-ACCESS: its address
        /// IS the value, and no memory reference is made through it
        /// (2026-09-04 - CHAIN).
        /// </summary>
        /// <remarks>
        /// ND-05.009.4 15.7 types CHAIN as
        /// <c>Wn CHAIN &lt;address/aa/W&gt;,&lt;offset/r/W&gt;,&lt;no. of levels/r/W&gt;</c> -
        /// access code <c>aa</c> on operand 1 only, and the section says outright
        /// that a level count of zero "will have the same effect as a LADDR
        /// instruction". The decode-time probe was gated per INSTRUCTION on the
        /// LADDR entry range, so all three CHAIN operands were probed and
        /// translated, and the last one translated left ITS address in DLADDR -
        /// which is what the entry word then read (measured: the engine returned
        /// B+300 = 0x212C where the golden has 0x2064). The gate is now
        /// per-operand for rows carrying this flag; operands 2 and 3 are ordinary
        /// reads and still probe.
        /// </remarks>
        FirstOperandAddressOnly = 32768,

        /// <summary>
        /// The instruction's first operand is a BCD DESCRIPTOR ADDRESS, and its
        /// first word must be on the DATA bus before the entry word runs.
        /// </summary>
        /// <remarks>
        /// <para>ND-05.009.4 p.340: "Decimal operands are never loaded into
        /// registers; both descriptors and numeric fields are always found in
        /// memory... Descriptor addressing is implicit; a DESC prefix is not allowed
        /// in the operand specifier." Implicit means the hardware fetches the
        /// descriptor as part of presenting the operand - there is no microword
        /// asking for it.</para>
        /// <para>The packed entry words rely on that having happened: 001022B is
        /// <c>ALU,AND A,XD,SARG SARG=000037 B,DATA D,AM#20</c>, which takes the low
        /// five bits of the descriptor word as the field width (p.339 puts FW in
        /// word 0, bits 15-0; p.340 bounds it 0..31 and traps on zero). Without this
        /// flag <c>B,DATA</c> reads a stale <c>Regs.MemData</c> and every packed
        /// instruction took the empty-operand abort whatever its descriptor said -
        /// the right answer for the wrong reason.</para>
        /// <para>NOTE: this is the flag that pushed the enum past 16 bits, so its
        /// backing type is now <c>uint</c>. 32768 was the last value a ushort could
        /// hold.</para>
        /// </remarks>
        DescriptorToData = 65536,

        /// <summary>
        /// The LAST operand decodes as TYP,W whatever the row's type: the
        /// BMOVE count (`t BMOVE &lt;src&gt;,&lt;dest&gt;,&lt;count/W&gt;`). The
        /// row's type must be the ELEMENT type so that a post-indexed source
        /// or destination scales by 1/2/4 - BY BMOVE typed W scaled AUTOMAKE's
        /// `by bmove $0x800907C,$0x80074A8+,$0xC` (index 0x624) by 4 and
        /// wrote its 12-byte record 0x1890 bytes past the right place
        /// (2026-09-06).
        /// </summary>
        LastOperandWord = 131072,

        /// <summary>
        /// The SECOND operand is written, so the decode-time operand probe presents
        /// it as a WRITE: BMOVE's destination (<c>t BMOVE &lt;src&gt;,&lt;dest&gt;,
        /// &lt;count/W&gt;</c>, ND-05.009.4). Only the probe changes - the row stays
        /// OperandDest = false because the BMOVE body does its own stores and the
        /// ORD/ORMEM redirect that OperandDest drives must not touch them.
        /// <para>Why (2026-09-19): probed as a READ, a destination on a page that
        /// does not exist yet reached the swapper as a read fault, and SINTRAN only
        /// allocates a fresh page (LALLOPAGE) for a WRITE fault - a read of a
        /// never-written page answers NO SUCH PAGE. CONVERT-DOM's
        /// <c>by bmove @b.0x14,r1.(0x0),$0x800</c> (0x08006293) into its output
        /// segment 9 stopped there on the SINTRAN microcode lane; the functional
        /// lane reports the same fault as a write and converts.</para>
        /// </summary>
        SecondOperandWriteProbe = 262144,

        /// <summary>
        /// Every general operand AFTER the second is a single BYTE whatever the
        /// row's type says (2026-09-20 - SMVWH/SMVUN's &lt;mask&gt; and &lt;test&gt;).
        /// The manual gives the shape as desc, desc, BY, BY (ND-05.009.4 ch.14.4)
        /// and the delivering microwords type both outright:
        /// <code>
        /// 003571/003606  ... D,AM#34 ORB TYP,BY    ; the &lt;mask&gt;
        /// 003572/003607  ... D,AM#33 ORB TYP,BY    ; the &lt;test&gt;
        /// </code>
        /// while the rows carry TypW for the string descriptors, so both were read
        /// four bytes wide. Same per-operand mechanism as
        /// <see cref="SecondOperandByte"/>, which fixed the identical fault in
        /// SSCAN/SSPAN's mask.
        /// <para>Why it went unseen (2026-09-20): the existing SMVWH/SMVUN coverage
        /// passes both operands as instruction CONSTANTS, which carry their own
        /// width, so only a memory operand shows it. LINKER-B01 uses
        /// <c>by smvun b.0x14,b.0x20,$0x7F,b.0x2C</c> - test operand in the frame -
        /// and the engine moved 65 bytes where the functional lane moved one,
        /// which is why OPEN-DOMAIN "A" failed on the microword lane with
        /// (0112:75). See SmvunLinkerOperandOracleTests.</para>
        /// </summary>
        ByteOperandsAfterSecond = 524288,

        /// <summary>
        /// The SWAP shape (P5, 2026-08-19): BOTH general operands are
        /// destinations - <c>&lt;op1&gt; ::= &lt;op2&gt;</c>, ND-05.009.4 ch.10.8.
        /// The carved body (entry 000241B -&gt; 002015B-002017B) writes each
        /// operand through an ORMEM store that names its target by EA LATCH:
        /// <code>
        /// 000241/ ALU,BDIR D,AM#20 ORB ORT JMP PRF,PCONT ST,SAVA 42015,0   ; op1 -> AM#20 (EA1INH)
        /// 002015/ ALU,BDIR D,AM#21 ORB ORT NEXT PRF,PCONT 40000,0          ; op2 -> AM#21 (EA1INH)
        /// 002016/ ALU,ADIR A,AM#20 ORD ORMEM=1 ORT MEM,RD1 MEMWR=1 ... PASSAA AA,EA2
        /// 002017/ ALU,ADIR A,AM#21 ORD ORMEM=1 ORT MEM,RD1 MEMWR=1 ... PASSAA AA,EA1 JMPMAP PRF,EOP
        /// </code>
        /// so EA1 must still hold operand 1 while EA2 holds operand 2 - the
        /// EA1INH bits on both delivering words are exactly what keeps them
        /// apart. This is the shape that finally PINS the EA-latch model the
        /// D-twin work called INFERRED (item 97): "latch the operand being
        /// consumed" would put operand 2 in both latches and send both halves
        /// of the exchange to the same cell.
        /// <para>The status is operand 1's ORIGINAL value (ST,SAVA on the
        /// entry word) - the manual: "original contents of &lt;op1&gt; = 0 -&gt; Z,
        /// original contents of &lt;op1&gt;.signbit -&gt; S".</para>
        /// <para>Only MEMORY operands are modeled - see
        /// Prefetch500.ExecuteSwapWrite for why a register operand is refused
        /// rather than guessed.</para>
        /// </summary>
        SwapOperands = 2048,

        /// <summary>
        /// POLY (entries 000244B F / 000245B D): the operand list has a RUN-TIME LENGTH.
        /// <para>The list is <c>&lt;x&gt;, &lt;degree m&gt;, &lt;c(m)&gt; ... &lt;c(0)&gt;</c> -
        /// ND-05.009.4 ch.12 - so the count of operands is not known until the SECOND one
        /// has been read. The microcode says the same thing: 002027B loads it with
        /// <c>D,LC ORB TYP,BY</c> (the degree is a BYTE, into the loop counter) and
        /// 002030B tests <c>COND,CONOP</c> - "next operand is a constant" - branching to
        /// 002352B when it is not, because a non-constant degree is an illegal operand.</para>
        /// <para>So the decoder reads operands 0 and 1, then takes m from operand 1's
        /// constant value and decodes m+1 more. The coefficients are then delivered by the
        /// ordinary ORB cursor, one per loop iteration (002035B <c>ORB TYP,F</c>), with
        /// PRF,FADC doing the P advance - see FetchArgOperand.</para>
        /// </summary>
        PolyArgs = 1048576,
    }

    /// <summary>
    /// One reconstructed opcode-map row: the control-store entry address the map
    /// PROM would deliver for this opcode, plus the decode shape the prefetch
    /// model needs and the evidence grade.
    /// </summary>
    public readonly struct MapRow
    {
        /// <summary>Control-store entry address (the JMPMAP target).</summary>
        public readonly ushort Entry;

        /// <summary>Evidence grade (see <see cref="MapGrade"/>).</summary>
        public readonly MapGrade Grade;

        /// <summary>Byte shape following the opcode.</summary>
        public readonly OperandShape Shape;

        /// <summary>TYP code the OR-logic delivers for ORT words (0=W 1=F 2=HW
        /// 3=BY - the microword TYP encoding).</summary>
        public readonly byte Typ;

        /// <summary>True when the low 2 opcode bits select the register (R1-R4);
        /// the map ignores those bits and the OR-logic delivers the select.</summary>
        public readonly bool HasRegisterField;

        /// <summary>
        /// True for the STORE instruction shape (`Rn =: &lt;dest&gt;`): the general
        /// operand is the DESTINATION, not a source. The OR-logic then delivers the
        /// REGISTER on the B path (the store entry 000011B is `ALU,BDIR ORB` with
        /// MEM,WR - only B reaches memory, so B must carry Rn; INFERRED, see
        /// Prefetch500), delivers NO register destination for ORD ("select register
        /// destination (if any)" - a store has none), and the ORMEM memory request
        /// targets the operand's effective address (or redirects to the operand
        /// register for a register-mode destination).
        /// </summary>
        public readonly bool StoreShape;

        /// <summary>
        /// True for UNCONDITIONAL branches (`go`): the prefetch itself continues at
        /// the target - the "next" instruction the terminating PRF,EOP advances to
        /// IS the branch target, no CEOPT/CEOPF arming involved (the mapped entry is
        /// a bare `JMPMAP PRF,EOP SLOW2` word with no condition logic).
        /// </summary>
        public readonly bool BranchAtDecode;

        /// <summary>
        /// True for the OPERAND-IS-DESTINATION shape (STZ/SET1/INCR/DECR - the
        /// read-modify-write / write-constant instructions, entries 000142B/
        /// 000147B/000154B/000160B): the general operand receives the computed
        /// result. The entry words carry BOTH ORD and the ORMEM write; per guide
        /// ch.4 ORD is "select register destination (IF ANY)" - the only register
        /// destination such an instruction can have is a REGISTER-MODE operand, so
        /// ORD writes the operand register then and nothing otherwise (a memory
        /// operand's write is the ORMEM request's job). ORB still reads the
        /// operand as a source (INCR/DECR are op+1/op-1).
        /// </summary>
        public readonly bool OperandDest;

        /// <summary>Number of general operands to decode (GeneralOperand shape;
        /// 0 is treated as 1 for backward compatibility). COMP2 = 2, CALLG = 2
        /// (target + argument count).</summary>
        public readonly byte OperandCount;

        /// <summary>Extra decode-shape flags (milestone 8 - see <see cref="RowFlags"/>).</summary>
        public readonly RowFlags Flags;

        /// <summary>Creates a row.</summary>
        public MapRow(ushort entry, MapGrade grade, OperandShape shape, byte typ, bool hasRegisterField)
            : this(entry, grade, shape, typ, hasRegisterField, false, false, false)
        {
        }

        /// <summary>Creates a row with the store/unconditional-branch shape flags.</summary>
        public MapRow(ushort entry, MapGrade grade, OperandShape shape, byte typ, bool hasRegisterField,
            bool storeShape, bool branchAtDecode)
            : this(entry, grade, shape, typ, hasRegisterField, storeShape, branchAtDecode, false)
        {
        }

        /// <summary>Creates a row with all shape flags (see the flag remarks).</summary>
        public MapRow(ushort entry, MapGrade grade, OperandShape shape, byte typ, bool hasRegisterField,
            bool storeShape, bool branchAtDecode, bool operandDest)
            : this(entry, grade, shape, typ, hasRegisterField, storeShape, branchAtDecode, operandDest, 1, RowFlags.None)
        {
        }

        /// <summary>Creates a row with an operand count and the milestone-8 flags.</summary>
        public MapRow(ushort entry, MapGrade grade, OperandShape shape, byte typ, bool hasRegisterField,
            bool storeShape, bool branchAtDecode, bool operandDest, byte operandCount, RowFlags flags)
            : this(entry, grade, shape, typ, hasRegisterField, storeShape, branchAtDecode, operandDest, operandCount, flags, typ)
        {
        }

        /// <summary>Creates a row whose DESTINATION type differs from its operand type
        /// (the type-conversion grid - see <see cref="DestTyp"/>).</summary>
        public MapRow(ushort entry, MapGrade grade, OperandShape shape, byte typ, bool hasRegisterField,
            bool storeShape, bool branchAtDecode, bool operandDest, byte operandCount, RowFlags flags, byte destTyp)
        {
            Entry = entry;
            Grade = grade;
            Shape = shape;
            Typ = typ;
            HasRegisterField = hasRegisterField;
            StoreShape = storeShape;
            BranchAtDecode = branchAtDecode;
            OperandDest = operandDest;
            OperandCount = operandCount;
            Flags = flags;
            DestTyp = destTyp;
        }

        /// <summary>
        /// The type of the instruction's DESTINATION, for ORD register routing
        /// (float register AM#n vs X#n) on a delivering microword that carries
        /// no TYP field of its own. Equal to <see cref="Typ"/> for every row but
        /// the type-conversion grid, whose row type is the SOURCE type: F WCONV's
        /// collect 002736B `BSEL=700 ORD MEM,RD1 ...` has no TYP and writes a W,
        /// while F/'s divide-by-zero arm 001276B has no TYP and writes an F. Only
        /// the destination type tells them apart (2026-09-02, measured both ways
        /// within one evening: the row-type rule misrouted the first, the
        /// word-only rule misrouted the second).
        /// </summary>
        public readonly byte DestTyp;

        /// <summary>
        /// <see cref="DestTyp"/> value for a DOUBLE (64-bit) destination: the
        /// instruction's ORD half writes land in order, AM#n then AL#n, and the
        /// ORMEM register redirect stands down (the ORD path owns the sequence).
        /// The type-conversion grid's ->D cells; F DCONV's 002737B/002740B are
        /// two plain ORD words with no BSEL=704 to tell the halves apart.
        /// </summary>
        public const byte DestTypDouble = 4;

        /// <summary>A copy of this row with <see cref="Grade"/> set - for a grade
        /// raised by a test that runs many rows in one pass.</summary>
        /// <param name="grade">The new grade.</param>
        /// <returns>The copy.</returns>
        public MapRow WithGrade(MapGrade grade)
        {
            return new MapRow(Entry, grade, Shape, Typ, HasRegisterField, StoreShape, BranchAtDecode, OperandDest,
                OperandCount, Flags, DestTyp);
        }

        /// <summary>A copy of this row with <see cref="DestTyp"/> set.</summary>
        /// <param name="destTyp">The destination type (0 = W, 1 = F, 2 = HW, 3 = BY).</param>
        /// <returns>The copy.</returns>
        public MapRow WithDestTyp(byte destTyp)
        {
            return new MapRow(Entry, Grade, Shape, Typ, HasRegisterField, StoreShape, BranchAtDecode, OperandDest,
                OperandCount, Flags, destTyp);
        }
    }

    /// <summary>
    /// The reconstructed ND-500 standard opcode map (the 5004 SEQUENCER's
    /// "Instruction OPCODE MAP" PROM): macro instruction code -> first
    /// microinstruction address in CONT-STORE-10611.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Sources: the graded reconstruction
    /// <c>$RETRO_REPOS\ND500UC\docs\ND500-STANDARD-OPCODE-MAP-2026-08-11.md</c>
    /// (semantic-verified rows quoted against the round-trip-proven
    /// CONT-STORE-10611.uc listing), the Micro Program Guide ch.16 user-area
    /// tables (manual-documented), and opcode octal values from ND-05.009.4.
    /// The PROM dump does not survive and the TST08 verify table was not found -
    /// every row is a reconstruction with its grade attached; family-inferred
    /// rows are UNCONFIRMED until the functional-vs-microword differential
    /// oracle grades them.
    /// </para>
    /// <para>
    /// Opcode space: 1-byte codes 000-373B (first byte &lt; 374B), 2-byte codes
    /// 176000B-177777B (first byte 374B-377B = 0xFC-0xFF) - ND-05.009.4.
    /// Register-coded instructions share one entry per 4 consecutive codes (the
    /// map ignores the low 2 bits; the OR-logic delivers the register select).
    /// </para>
    /// <para>
    /// Codes with no row return the illegal entry <see cref="IllegalEntry"/>
    /// (000453B: `ALU,OR A,XD,S2 B,BM#1 D,S2 REP SLOW1` - set S2 bit 1 "illegal
    /// instruction code" and spin; the guide requires free entries to hold
    /// exactly `JMP 453`, and 69 stub words in the entry region do). For DEFINED
    /// opcodes that simply have no pinned row yet this is a reconstruction gap -
    /// the <see cref="MapGrade.Unmapped"/> grade says so.
    /// </para>
    /// </remarks>
    public static class DispatchMap500
    {
        /// <summary>The common illegal-code entry 000453B.</summary>
        public const ushort IllegalEntry = 0x12B;       // 453 octal

        // TYP field codes (microword bits 100-99).
        private const byte TypW = 0;
        private const byte TypF = 1;
        private const byte TypHw = 2;
        private const byte TypBy = 3;

        // One row per single-byte opcode 0x00-0xFB and one per two-byte opcode
        // 0xFC00-0xFFFF (low 10 bits index). Rows default to Unmapped -> 453.
        private static readonly MapRow[] SingleByte = new MapRow[0x100];
        private static readonly MapRow[] TwoByte = new MapRow[0x400];

        static DispatchMap500()
        {
            FillRegisterBank();

            // ---------------------------------------------------------------
            // Section 5.1 of the map doc - load (semantic-verified entries).
            // Type split per opcode from ND-05.009.4 ch.10.1 ("load" table:
            // BYn := 004B+, Hn := 010B+, Wn := 014B+ - byte-quoted).
            // Entry 000002: ALU,BDIR ORB ORD ORT JMPMAP PRF,EOP SLOW2 W,PMEM ST,SAVA
            // ---------------------------------------------------------------
            AddRange(SingleByte, 0x04, 0x07, new MapRow(0x002, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true));  // BYn :=
            AddRange(SingleByte, 0x08, 0x0B, new MapRow(0x002, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, true));  // Hn :=
            AddRange(SingleByte, 0x0C, 0x0F, new MapRow(0x002, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true));   // Wn :=

            // ---------------------------------------------------------------
            // Section 5.1 - STORE (`Rn =: <dest>`, semantic-verified). Opcode
            // split per ND-05.009.4 ch.10.4 / the functional instruction table:
            // BYn =: 034B+ (0x1C+), Wn =: 040B+ (0x20+), Hn =: 176020B+ (0xFC10+).
            // All share entry 000011B: `ALU,BDIR ORB ORD ORT MEM,WR (=ORMEM+MEMRQ+
            // MEMWR, OR'ed type) JMPMAP PRF,EOP SLOW2 W,MEM ST,SAVA` - the register
            // value passes BDIR onto the result bus and the ORMEM request writes it
            // to the operand's effective address (StoreShape - see MapRow remarks).
            // Fn =: (044B+) and Dn =: (050B+, entry 000012B two-word) are float
            // paths - not mapped yet, the engine surfaces them.
            // ---------------------------------------------------------------
            AddRange(SingleByte, 0x1C, 0x1F, new MapRow(0x009, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true, true, false));  // BYn =: -> 011B
            AddRange(SingleByte, 0x20, 0x23, new MapRow(0x009, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true, true, false));   // Wn =:  -> 011B
            AddRange(TwoByte, 0x10, 0x13, new MapRow(0x009, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, true, true, false));     // Hn =:  (0xFC10) -> 011B

            // ---------------------------------------------------------------
            // Section 5.4 - integer arithmetic (semantic-verified).
            // Wn + = 054H+(n-1) (ND-05.009.4 ch.11.1, byte-quoted table);
            // entry 000047: ALU,A+B ORA ORB ORD ORT JMPMAP PRF,EOP SLOW2 W,PMEM ST,SAVA
            // BY/H share the same entry through ORT (opcodes 176064B+/176070B+).
            // ---------------------------------------------------------------
            AddRange(SingleByte, 0x54, 0x57, new MapRow(0x027, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true));   // Wn +  -> 047B
            AddRange(TwoByte, 0x34, 0x37, new MapRow(0x027, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true));     // BYn + (0xFC34)
            AddRange(TwoByte, 0x38, 0x3B, new MapRow(0x027, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, true));     // Hn +  (0xFC38)
            AddRange(SingleByte, 0x58, 0x5B, new MapRow(0x028, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true));   // Fn +  -> 050B (external unit - engine will surface)

            // ---------------------------------------------------------------
            // Milestone 7 - the SINGLE-float arithmetic family (semantic-
            // verified entry words; opcode split per the functional
            // instructions.json variant order BY,H,W,F,D). The disassembler
            // prints the EXFUNC composites as EX,CTF + an F,* overlay - see
            // ExtArith's inventory. All words carry ST,SAVF (printed
            // "K,ZRO ... ST,SAVA") and TYP,F:
            //   000054B: ORA ORB ORD TYP,F JMPMAP EX,DIFF XRES ST,SAVF (Fn -)
            //   000060B: ORA ORB ORD TYP,F JMPMAP EX,MUL  XRES ST,SAVF (Fn *)
            //   000066B: ORA ORB TYP,F COND,MDZ SET EX,ARMULA JMP 1261  (Fn /)
            //     -> 001261B (EX,BRMULP, DZ arm 1264B) -> 001262B (EX,APIMUL)
            //     -> collect 001105B (ALU,BDIR BSEL=700 ORD XRES ST,SAVF)
            //   000024B: ORA ORB TYP,F JMPMAP EX,DIFF XRES ST,SAVF, NO ORD -
            //     the status-only float compare (Fn COMP).
            // The D twins (000052B/000056B/000062B/000070B, DOUBLE) are NOT
            // mapped - the 64-bit float-bus plumbing is unmodeled (deferred
            // honestly; see ExecuteExternalOp's EXUNIT guard).
            // ---------------------------------------------------------------
            // The DOUBLE rows are mapped FamilyInferred so a D instruction
            // reaches its real entry and SURFACES (the EXUNIT guard throws
            // NotImplementedException when the unmodeled double result would
            // land in a macro destination) instead of spinning at the illegal
            // entry. Execution is DEFERRED - and note the operand decode is
            // only exercised for register-mode operands (the memory form's
            // second-half fetch entries 000051B/000055B/000061B/000067B and
            // the 8-byte operand stride are unmodeled).
            // Entry picks follow the map doc section 6: the D entries are the
            // second-half FETCH words (000051B etc.: MEM,RD1 at EA+4 with
            // MV,DTOXBL, NEXT into the DOUBLE arithmetic word), whose
            // arithmetic word then throws through the EXUNIT guard.
            // B1 (2026-09-04): the 2-operand D arithmetic entries carry the
            // D-twin XBL ENTRY SHAPE (RowFlags.DoubleXbl), the same as Dn
            // INT/INTR and the D MULAD/LOOPI family - the entry word 000051B/
            // 000055B/000061B fetches the operand's LEAST word at EA1+4
            // (MV,DTOXBL) and the ORB delivery in the arithmetic word stashes a
            // register/constant operand's least half onto the XBL latch. Without
            // the flag `_doubleXbl` stayed false, the ORB path never delivered
            // the D operand pair, and the SUM/MUL arm computed against a zero
            // operand (CPU-STAT's `d4 + $1.0` hung, then - once the ORA arm was
            // opened - returned the unchanged accumulator). Grade stays
            // FamilyInferred: the map inference is D-from-F, but the operand
            // plumbing and the SemanticVerified oracle now cover it
            // (DTwoOpArithmeticOracleTests).
            AddRange(SingleByte, 0x5C, 0x5F, new MapRow(0x029, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true, false, false, false, 1, RowFlags.DoubleXbl));      // Dn +    (134B+) -> 051B
            AddRange(SingleByte, 0x68, 0x6B, new MapRow(0x02D, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true, false, false, false, 1, RowFlags.DoubleXbl));      // Dn -    (150B+) -> 055B
            AddRange(SingleByte, 0x74, 0x77, new MapRow(0x031, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true, false, false, false, 1, RowFlags.DoubleXbl));      // Dn *    (164B+) -> 061B
            AddRange(SingleByte, 0x64, 0x67, new MapRow(0x02C, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true));    // Fn -    (144B+) -> 054B
            AddRange(SingleByte, 0x70, 0x73, new MapRow(0x030, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true));    // Fn *    (160B+) -> 060B
            AddRange(SingleByte, 0x7C, 0x7F, new MapRow(0x036, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true));    // Fn /    (174B+) -> 066B
            AddRange(SingleByte, 0x38, 0x3B, new MapRow(0x014, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true));    // Fn COMP (070B+) -> 024B
            // F INCR = opcode 120B (0x50 - the 3c map-doc correction: 116/117B
            // are H/W INCR, 120B is F INCR) -> entry 000155B: `A,AM#6(=+1.0)
            // ORB TYP,F EX,SUM JMP 1110B`; the collect 001110B writes the
            // result back through a plain 4-byte MEMRQ at AA,EA1 (the operand
            // EA) + ORD + ST,SAVF. OperandDest shape like W INCR.
            SingleByte[0x50] = new MapRow(0x06D, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false, false, false, true);  // F INCR (120B) -> 155B

            // Wn - = 140B+(n-1) = 0x60+; entry 000053:
            // ALU,A-B-1 CRY,ONE ORA ORB ORD ORT JMPMAP PRF,EOP SLOW2 W,PMEM ST,SAVA
            AddRange(SingleByte, 0x60, 0x63, new MapRow(0x02B, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true));   // Wn -  -> 053B
            AddRange(TwoByte, 0x3C, 0x3F, new MapRow(0x02B, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true));     // BYn - (176074B)
            AddRange(TwoByte, 0x40, 0x43, new MapRow(0x02B, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, true));     // Hn -  (176100B)

            // ---------------------------------------------------------------
            // Section 5.3 - logical (semantic-verified one-word entries).
            // Wn AND = 344B+ (0xE4+) -> 000165B; Wn OR = 240B+ (0xA0+) -> 000167B;
            // Wn XOR = 244B+ (0xA4+) -> 000171B. All:
            // ALU,<fn> ORA ORB ORD ORT JMPMAP PRF,EOP SLOW2 (ST,SAVA)
            // BY/H variants share the entries through ORT (map doc 5.3:
            // AND 176220-227B, OR 176230-237B, XOR 176240-247B - BY first, then H,
            // per instructions.json variant order and the functional decoder).
            // ---------------------------------------------------------------
            AddRange(SingleByte, 0xE4, 0xE7, new MapRow(0x075, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true));   // Wn AND -> 165B
            AddRange(SingleByte, 0xA0, 0xA3, new MapRow(0x077, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true));   // Wn OR  -> 167B
            AddRange(SingleByte, 0xA4, 0xA7, new MapRow(0x079, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true));   // Wn XOR -> 171B
            AddRange(TwoByte, 0x090, 0x093, new MapRow(0x075, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true));   // BYn AND (176220B)
            AddRange(TwoByte, 0x094, 0x097, new MapRow(0x075, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, true));   // Hn AND  (176224B)
            AddRange(TwoByte, 0x098, 0x09B, new MapRow(0x077, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true));   // BYn OR  (176230B)
            AddRange(TwoByte, 0x09C, 0x09F, new MapRow(0x077, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, true));   // Hn OR   (176234B)
            AddRange(TwoByte, 0x0A0, 0x0A3, new MapRow(0x079, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true));   // BYn XOR (176240B)
            AddRange(TwoByte, 0x0A4, 0x0A7, new MapRow(0x079, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, true));   // Hn XOR  (176244B)

            // Wn INV (one's complement) = 230B+ (0x98+) -> 000043B:
            // ALU,ADIRC ORA ORD ORT JMPMAP PRF,EOP SLOW2 ST,SAVA (no operand read -
            // register-only, group 1). BY/H variants (177024-027B / 177030-033B)
            // share the entry through ORT (map doc 5.2 row "230-233, 177024-033").
            AddRange(SingleByte, 0x98, 0x9B, new MapRow(0x023, MapGrade.SemanticVerified, OperandShape.None, TypW, true));             // Wn INV -> 043B
            // BIn INV (177020-023B) is the ODD ONE OUT of the INV family - it
            // does NOT share the one-word 000043B body, because a BI register
            // holds one bit: entry 000042B is
            //   ALU,AND B,BM#0 D,AM#20 ORA TYP,BY COND,MZRO JMP SET 1145,0
            // = mask the register down to bit 0, then 001145B
            //   ALU_TRUE=17 CRY,ONE A,AM#5 ORD TYP,BY C,ALU JMPMAP PRF,EOP
            //   ST,SAVA F,ADIR
            // delivers the inverted bit (0 or 1) back to Rn. The manual agrees:
            // "When the datatype is BI, BY, or H only the lower part of the
            // register is complemented and the rest of the register is cleared"
            // (ch.10.13). No general operand, so the BI OPERAND class is not
            // involved - the register IS the operand. Reached 2026-08-19: it is
            // the next instruction SINTRAN's swapper executes after the BI TEST
            // at PSEG 0x0CD4 (P = 0x08000D34).
            AddRange(TwoByte, 0x210, 0x213, new MapRow(0x022, MapGrade.SemanticVerified, OperandShape.None, TypBy, true));             // BIn INV  (177020B)
            AddRange(TwoByte, 0x214, 0x217, new MapRow(0x023, MapGrade.SemanticVerified, OperandShape.None, TypBy, true));             // BYn INV (177024B)
            AddRange(TwoByte, 0x218, 0x21B, new MapRow(0x023, MapGrade.SemanticVerified, OperandShape.None, TypHw, true));             // Hn INV  (177030B)

            // ---------------------------------------------------------------
            // SWAP (`t SWAP <op1>,<op2>`, ND-05.009.4 ch.10.8) - carved
            // 2026-08-19 (P5), the third wall SINTRAN's swapper walked into
            // (PSEG 0x0D6A, `52 8b 8a` = W SWAP R.11,R.10). Entries found by
            // following the two ORMEM+PASSAA write words 002016B/002017B back
            // to the only entries that jump there:
            //   000241/ ... ORB ORT JMP PRF,PCONT ST,SAVA 42015,0   -> BY/H/W (ORT)
            //   000242/ ... ORB     JMP PRF,PCONT ST,SAVA 42015,0   -> F (no ORT, 4 bytes)
            //   000243/ ... ORB MEM,RD1 ... AA,EA1 42020,4          -> D (8 bytes)
            // The shared body 002015B-002017B is the exchange itself; ST,SAVA
            // sits on the ENTRY word, which is why the status describes
            // operand 1's ORIGINAL value exactly as the manual says.
            // BI SWAP (176275B -> 000240B, body 001775B-002014B) - MAPPED 2026-09-21.
            // It needs a BMR PER OPERAND: 001776B stashes operand 1's bit number in AM#30
            // with A,XD,BMR and 002011B restores it before the write-back, because
            // presenting the second operand overwrites BMR. That save/restore is the
            // PROOF that the operand-presentation hardware owns BMR - the microcode never
            // reloads it itself. Both halves the engine was missing are now in:
            // BMR follows the presented operand (Prefetch500's PRF,PCONT site) and
            // A,XD,BMR reads the raw bit number (ASEL 724B).
            // Body: 001775B op1's bit -> 002000B op2's bit (new BMR) -> 002005B/002006B
            // set-or-clear and write op2 back (AA,EA2) -> 002007B/002010B handle the
            // SAME-BYTE aliasing case -> 002011B restores op1's BMR -> 002014B writes op1
            // back (AA,EA1). Register destinations take the 002004B / 002013B arms.
            // F/D SWAP: this used to read "rows stay unmapped - separate float entries, no oracle
            // case yet". THAT IS STALE - both are mapped further down (TwoByte[0x0DC]/[0x0DD],
            // entries 242B/243B).
            //
            // ── AND THE PARAGRAPH THAT REPLACED IT WENT STALE IN ITS TURN (corrected 2026-09-28).
            // It said F SWAP "EXECUTES and writes the WRONG REGISTER BANK - seeded A2 = 0x3F800000
            // comes back with A2 still holding it and a copy in I1", and that "nobody has traced
            // it". **That was FIXED on 2026-09-22 in 7b94550cb**, five days before the C# island
            // audit quoted this text and ranked it ninth-worst in the engine. The cause is recorded
            // at the SFILL entries below: SWAP's own register write word took the INTEGER bank for
            // every type regardless of the row's declaration. MOVE_swap went 24 diverge -> 0, and
            // the sweep census still measures it at match=148 diverge=0.
            //
            // What remains true: D SWAP reports Unsupported (its 20 vectors are the D-typed
            // register-pair write gap, Phase 0C.2), and 000241B (W SWAP) carries ORT while 000242B
            // (F SWAP) does not - still a LEAD about the ORT difference, not a live defect.
            // ---------------------------------------------------------------
            SingleByte[0x52] = new MapRow(0x0A1, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, true, 2, RowFlags.SwapOperands);                                                                        // W SWAP  -> 241B
            AddRange(TwoByte, 0x0BE, 0x0BE, new MapRow(0x0A1, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 2, RowFlags.SwapOperands));                                                                       // BY SWAP (176276B)
            AddRange(TwoByte, 0x0BF, 0x0BF, new MapRow(0x0A1, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, true, 2, RowFlags.SwapOperands));                                                                       // H SWAP  (176277B)
            // BI SWAP IS MAPPED AND VERIFIED (2026-09-21, BiSwapOracleTests 3/3 and the
            // golden sweep's MOVE_swap family 112 -> 124 matches with diverge unchanged at 24).
            // Getting here took THREE engine fixes, all the same shape - something resolving
            // "the" destination for an instruction that has TWO - and the first diagnosis
            // (a SAVED-CONDITION bug at 002014B) was wrong. A per-microword trail
            // (BiSwapMicrowordTrailTests) showed the saved conditions were correct and that
            // operand 1's EA was being replaced by operand 2's before the body even started:
            //   240    EA1=00006098 EA2=000060A0    <- decode had both right
            //   1775   EA1=000060A0 EA2=000060A0    <- gone
            // so 002014B's `MEM,WR1 AA,EA1` wrote into operand 2's byte, and 002007B's
            // aliasing compare (AM#22 vs EA1) then matched and fired 002010B's fix-up too.
            // The three fixes, each stated by the microcode itself:
            //  (1) the swap EA look-ahead must only run on a word that ADVANCES the operand
            //      cursor. 000240B carries neither PRF,PCONT nor EA1INH; 000241B/000242B
            //      carry both, which is exactly why THEY need the inhibit and BI does not.
            //  (2) the SWAP store arm must not demand ORMEM - the BI body writes with plain
            //      `MEM,WR1` (002006B AA,EA2, 002014B AA,EA1) where the other body uses the
            //      `MEM,WR` composite, so the BI writes were falling into the
            //      destination-operand redirects.
            //  (3) the ORD register arms 002004B/002013B name one operand each too, and were
            //      writing the destination register twice instead.
            // See Prefetch500.ExecuteSwapWrite for the word-to-operand table all three share.
            AddRange(TwoByte, 0x0BD, 0x0BD, new MapRow(0x0A0, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 2, RowFlags.SwapOperands | RowFlags.BitOperand));             // BI SWAP (176275B) -> 240B

            // ---------------------------------------------------------------
            // Section 5.1 - COMP (`Rn COMP <op>`, ND-05.009.4 ch.10.9) and TEST
            // (`TEST <op>`, ch.10.11) - status-only compares, entry words with
            // ST,SAVAC ("save compare status": S = sign XOR overflow, C = the
            // no-borrow carry, Z; O reset - pinned by the 3c oracle, see
            // CpuND500UC's SAVA switch):
            // 000023B: ALU,A-B-1 CRY,ONE ORA ORB ORT JMPMAP SAVAC PRF,EOP W,PMEM
            // 000034B: ALU,A+B CRY,ONE A,AL#37(=-1) ORB ORT JMPMAP SAVAC PRF,EOP
            //          (= (-1) + op + 1 = op vs 0; AL#37 is the init-path -1)
            // Opcodes per instructions.json + functional Comp/Test: BYn COMP
            // 060-063B, Wn COMP 064-067B, Hn COMP 176034-037B; BY/H/W TEST
            // 102/103/104B. (BIn COMP 176030B+ -> 000022B and F/D COMP/TEST are
            // separate entries - not mapped yet.)
            // ---------------------------------------------------------------
            AddRange(SingleByte, 0x30, 0x33, new MapRow(0x013, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true));  // BYn COMP -> 023B
            AddRange(SingleByte, 0x34, 0x37, new MapRow(0x013, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true));   // Wn COMP  -> 023B
            AddRange(TwoByte, 0x01C, 0x01F, new MapRow(0x013, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, true));   // Hn COMP  (176034B)
            // BI TEST (101B) -> 000033B, the FIRST hole the real machine walked
            // into: SINTRAN's own swapper executes it at PSEG byte 0x0CD4
            // (`41 e3 ...` = BI TEST <absolute post-indexed by I4>) while it
            // services PLACE-DOMAIN. The entry word ANDs the fetched byte with
            // the decoded BMR mask and tests mask-zero:
            //   000033/ CTRL143=1 ALU,AND A,BMR ORB TYP,BY COND,MZRO JMP SET W,PMEM 1135,0
            // so the row MUST carry RowFlags.BitOperand - without the bit-address
            // EA and the BMR load the entry would AND against a stale mask and
            // compute a silently wrong answer (which is why this row was
            // deliberately left out until the operand class existed).
            SingleByte[0x41] = new MapRow(0x01B, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, false, 1, RowFlags.BitOperand);                                                                         // BI TEST -> 033B

            // BIn := <operand> (176004B-176007B, "load bit", ch.10.1) ->
            // entry 000001B, the BI member of the load family whose BY/H/W
            // sibling 000002B has been mapped since milestone 3b:
            //   000001/ ALU,AND A,BMR ORB TYP,BY COND,MZRO JMP SET W,PMEM 1111,0
            //   001111/ ALU,ADIR A,AM#5 ORD TYP,BY C,ALU JMPMAP PRF,EOP ST,SAVA
            // = mask the fetched byte with the decoded BMR bit, then deliver
            // 0 or 1 to Rn. This is the instruction ND-05.009.4 uses for its
            // OWN worked example on page 133 ("Load bit register number 2 with
            // the bit number found in R3 from the bit array BITA",
            // 0FC05H = BI2 := B.BITA(R3):H) - the same example the BI operand
            // class is oracle-tested against. The sixth wall the swapper hit.
            AddRange(TwoByte, 0x004, 0x007, new MapRow(0x001, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true,
                false, false, false, 1, RowFlags.BitOperand));                                                                        // BIn := (176004B)

            // The BI twins of the STZ / SET1 pair (ch.10.20/10.21) - the same
            // read-modify-write shape as their BY/H/W siblings at 000142B/
            // 000147B, but the ALU works on the BMR mask and the type is BY
            // because a bit lives in a byte:
            //   000141/ ALU,ANDCA A,BMR ORB ORD TYP,BY MEM,RD1 MEMWR=1
            //           ... ST,SAVA PASSAA AA,EA1 1424,0        (BI STZ - clear)
            //   000146/ ALU,OR   A,BMR D,AM#20 ORB TYP,BY ... JMP SET 1426,0
            //   001426/ ALU,BDIR A,BM#0 B,AM#20 ORD TYP,BY MEM,RD1 MEMWR=1
            //           ... ST,SAVA PASSAA AA,EA1                (BI SET1 - set)
            // Both write the WHOLE modified byte back at EA1, which is the
            // ordinary OperandDest write path; only the bit address and the
            // mask are new, and those are RowFlags.BitOperand's job. BI SET1
            // is the fourth wall SINTRAN's swapper walked into (P = 0x08000D9E).
            TwoByte[0x085] = new MapRow(0x061, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 1, RowFlags.BitOperand);                                                                          // BI STZ  (176205B)
            TwoByte[0x086] = new MapRow(0x066, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 1, RowFlags.BitOperand);                                                                          // BI SET1 (176206B)
            SingleByte[0x42] = new MapRow(0x01C, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false);                // BY TEST -> 034B
            SingleByte[0x43] = new MapRow(0x01C, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false);                // H TEST  -> 034B
            SingleByte[0x44] = new MapRow(0x01C, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false);                 // W TEST  -> 034B

            // ---------------------------------------------------------------
            // Section 5.2 - register-only unary group (no operand bytes, Rn in
            // the low 2 opcode bits):
            // NEG (ch.10.12): 000040B saves Rn to scratch AM#20, continuation
            //   001142B = `ALU,A-B-1 CRY,ONE A,AM#5(=0) B,AM#20 ORD ORT ST,SAVA`
            //   = 0 - Rn. Opcodes: BYn 177010-013B, Hn 177014-017B, Wn 220-223B
            //   (functional Neg.cs + instructions.json variant order).
            // INVC (ch.10.14): 000044B -> 001146B `ALU,A-B-1 CRY,STAT A,AM#5
            //   B,AM#20` = NOT(Rn) + C. Wn only, 177420-423B.
            // ABS (ch.10.15): 000045B saves Rn to AM#20 + SET COND,MSGN,
            //   continuation 001147B = conditional ALU: negative -> 0 - Rn,
            //   else F,BDIR pass. BYn 177400-403B, Hn 177404-407B, Wn 177410-413B.
            //   (Fn/Dn ABS 177414-417B -> 000046B reads a float register - not
            //   mapped yet.)
            // CLR (ch.10.16): 000137B `ALU,FZRO ORD ORT ST,SAVA` - all integer
            //   types clear the whole register, so BI/BY/H/W CLR share the four
            //   opcodes 204-207B = R1-R4 (functional Clr.cs "0x0084 + (n-1)").
            //   Fn CLR = 210-213B -> 000140B `ALU,FZRO ORD TYP,F` (the float
            //   register write is a plain 32-bit AM#n clear - no external unit).
            // ---------------------------------------------------------------
            AddRange(TwoByte, 0x208, 0x20B, new MapRow(0x020, MapGrade.SemanticVerified, OperandShape.None, TypBy, true));             // BYn NEG (177010B) -> 040B
            AddRange(TwoByte, 0x20C, 0x20F, new MapRow(0x020, MapGrade.SemanticVerified, OperandShape.None, TypHw, true));             // Hn NEG  (177014B)
            AddRange(SingleByte, 0x90, 0x93, new MapRow(0x020, MapGrade.SemanticVerified, OperandShape.None, TypW, true));             // Wn NEG  (220B+)
            AddRange(TwoByte, 0x310, 0x313, new MapRow(0x024, MapGrade.SemanticVerified, OperandShape.None, TypW, true));              // Wn INVC (177420B) -> 044B
            AddRange(TwoByte, 0x300, 0x303, new MapRow(0x025, MapGrade.SemanticVerified, OperandShape.None, TypBy, true));             // BYn ABS (177400B) -> 045B
            AddRange(TwoByte, 0x304, 0x307, new MapRow(0x025, MapGrade.SemanticVerified, OperandShape.None, TypHw, true));             // Hn ABS  (177404B)
            AddRange(TwoByte, 0x308, 0x30B, new MapRow(0x025, MapGrade.SemanticVerified, OperandShape.None, TypW, true));              // Wn ABS  (177410B)
            AddRange(SingleByte, 0x84, 0x87, new MapRow(0x05F, MapGrade.SemanticVerified, OperandShape.None, TypW, true));             // tn CLR (204B+, BI/BY/H/W alias) -> 137B
            AddRange(SingleByte, 0x88, 0x8B, new MapRow(0x060, MapGrade.SemanticVerified, OperandShape.None, TypF, true));             // Fn CLR (210B+) -> 140B

            // ---------------------------------------------------------------
            // Section 5.2 - operand-is-destination group (one general operand
            // that RECEIVES the result; MapRow.OperandDest - see its remarks):
            // STZ (ch.10.17): 000142B `ALU,FZRO ORD MEM,WR(OR'ed) ORT ST,SAVA`
            //   = write zero. BY 110B, H 111B, W 112B (functional Stz.cs).
            // SET1 (ch.10.18): 000147B `ALU,ADIR A,BM#0(=1) ORD MEM,WR ORT` =
            //   write constant 1. BY 176207B, H 176210B, W 115B (Set1.cs).
            // INCR (ch.10.19): 000154B `ALU,A+B A,BM#0(=1) ORB ORD MEM,WR ORT
            //   ST,SAVA PASSAA AA,EA1` = op+1 read-modify-write.
            //   *** OPCODE RELABEL vs the map doc's 5.2 row "116,117,120 BY/H/W":
            //   the functional CPU (Incr.cs) and instructions.json both put
            //   BY INCR at 176212B (0xFC8A), H at 116B, W at 117B - 120B is
            //   F INCR (-> 000155B, float). ORACLE-CONFIRMED relabel. ***
            // DECR (ch.10.20): 000160B `ALU,A+B A,AL#37(=-1) ORB ORD MEM,WR ORT
            //   ST,SAVA PASSAA AA,EA1` = op-1 RMW. W 121B (doc semantic-verified);
            //   BY/H = 176214B/176215B per instructions.json variant order
            //   (the doc's "(+BI/BY/H/F 176214-217)" block) - oracle-graded.
            // ---------------------------------------------------------------
            SingleByte[0x48] = new MapRow(0x062, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false, false, false, true);   // BY STZ (110B) -> 142B
            SingleByte[0x49] = new MapRow(0x062, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false, false, false, true);   // H STZ  (111B)
            SingleByte[0x4A] = new MapRow(0x062, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, true);    // W STZ  (112B)
            TwoByte[0x087] = new MapRow(0x067, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false, false, false, true);     // BY SET1 (176207B) -> 147B
            TwoByte[0x088] = new MapRow(0x067, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false, false, false, true);     // H SET1  (176210B)
            SingleByte[0x4D] = new MapRow(0x067, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, true);    // W SET1  (115B)
            // ORACLE-VERIFIED 2026-08-11 (Oracle_Incr_Decr): the relabeled INCR
            // opcodes and the inferred BY/H DECR opcodes reproduce the
            // functional CpuND500's result (registers, flags incl. the width
            // carry/overflow edges, memory RMW bytes, P) through the real
            // 000154B/000160B microwords.
            TwoByte[0x08A] = new MapRow(0x06C, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypBy, false, false, false, true);       // BY INCR (176212B) -> 154B (relabel - see above)
            SingleByte[0x4E] = new MapRow(0x06C, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypHw, false, false, false, true);     // H INCR  (116B)
            SingleByte[0x4F] = new MapRow(0x06C, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypW, false, false, false, true);      // W INCR  (117B)
            TwoByte[0x08C] = new MapRow(0x070, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypBy, false, false, false, true);       // BY DECR (176214B) -> 160B
            TwoByte[0x08D] = new MapRow(0x070, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypHw, false, false, false, true);       // H DECR  (176215B)
            SingleByte[0x51] = new MapRow(0x070, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, true);    // W DECR  (121B)

            // ---------------------------------------------------------------
            // Section 5.4 - add/subtract with carry (ch.11.17/11.18), the
            // CRY,STAT entries (unique signatures):
            // 000135B `ALU,A+B CRY,STAT ORA ORB ORD ORT ST,SAVA` = Rn + op + C
            // 000136B `ALU,A-B-1 CRY,STAT ...` = Rn - op - 1 + C
            // Wn ADDC 177100-103B, Wn SUBC 177104-107B.
            // ---------------------------------------------------------------
            AddRange(TwoByte, 0x240, 0x243, new MapRow(0x05D, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true));    // Wn ADDC (177100B) -> 135B
            AddRange(TwoByte, 0x244, 0x247, new MapRow(0x05E, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true));    // Wn SUBC (177104B) -> 136B

            // ---------------------------------------------------------------
            // Section 5.6 - conditional branches (the cleanest block; entries
            // 000270B-000303B, all `COND,<c> JMP SET PRF,CEOPT/CEOPF 266`).
            // Even opcode of each pair = 1-byte displacement, odd = 2-byte
            // (pinned by the functional instruction set: directOperandSizes).
            // ---------------------------------------------------------------
            AddBranchPair(0xC4, 0x0B8);     // if=go   304/305B -> 270B (COND,ZRO  CEOPT)
            AddBranchPair(0xC6, 0x0B9);     // if><go  306/307B -> 271B (COND,ZRO  CEOPF)
            AddBranchPair(0xC8, 0x0BA);     // if>go   310/311B -> 272B (COND,SORZ CEOPF)
            AddBranchPair(0xCA, 0x0BB);     // if<go   312/313B -> 273B (COND,SGN  CEOPT)
            AddBranchPair(0xCC, 0x0BC);     // if>=go  314/315B -> 274B (COND,SGN  CEOPF)
            AddBranchPair(0xCE, 0x0BD);     // if<=go  316/317B -> 275B (COND,SORZ CEOPT)
            // ORACLE-VERIFIED 2026-08-11 (Oracle_Ifkgo_IfNotKgo, 10/0/0): the K
            // branches ride S1 bit 8 (Registers.S1K) - taken/not-taken, byte +
            // halfword displacement, backward, flag survival all match the
            // functional CpuND500.
            AddBranchPair(0xD0, 0x0BE, MapGrade.OracleVerified);    // ifkgo   320/321B -> 276B (COND,K CEOPT)
            AddBranchPair(0xD2, 0x0BF, MapGrade.OracleVerified);    // if-kgo  322/323B -> 277B (COND,K CEOPF)
            AddBranchPair(0xD4, 0x0C0);     // if>>go  324/325B -> 300B (COND,CNZ  CEOPT)
            AddBranchPair(0xD6, 0x0C1);     // if>>=go 326/327B -> 301B (COND,CRY  CEOPT)
            AddBranchPair(0xD8, 0x0C2);     // if<<go  330/331B -> 302B (COND,CRY  CEOPF)
            AddBranchPair(0xDA, 0x0C3);     // if<<=go 332/333B -> 303B (COND,CNZ  CEOPF)

            // ---------------------------------------------------------------
            // Milestone 7 - the K-flag write pair (survey doc §2.1 evidence 3).
            // SETK 177002B (0xFE02) -> 000454B `JMPMAP K,ONE PRF,EOP SLOW2` and
            // CLRK 177003B (0xFE03) -> 000455B `JMPMAP K,ZRO PRF,EOP SLOW2` -
            // bare K writes, no ST,SAVA on the words (a genuine K write, not
            // the SAVAC print overlap). Opcodes from the functional
            // instructions.json; entries semantic-verified: an instruction
            // whose whole architectural effect is "status bit 8 := x" is
            // implemented by NOTHING but the K,ONE/K,ZRO microorder.
            // ---------------------------------------------------------------
            // ORACLE-VERIFIED 2026-08-11 (Oracle_Setk_Clrk, 6/0/0): both K
            // states in, flag survival - matches the functional CpuND500.
            TwoByte[0x202] = new MapRow(0x12C, MapGrade.OracleVerified, OperandShape.None, TypW, false);            // setk (177002B) -> 454B
            TwoByte[0x203] = new MapRow(0x12D, MapGrade.OracleVerified, OperandShape.None, TypW, false);            // clrk (177003B) -> 455B

            // GO (unconditional, 300-302B = 0xC0-0xC2, byte/halfword/word
            // displacement) and NOOP (003): almost certainly the two bare
            // `JMPMAP PRF,EOP SLOW2` words 000266B and 000452B, but which is
            // which cannot be told from the words themselves (map doc section
            // 5.6 note). ORACLE-VERIFIED 2026-08-11 (Oracle_Go_And_Noop, 3b/3c
            // corpus): the SEMANTICS - dispatch, all three displacement widths,
            // backward targets, P - match the functional CpuND500; the
            // 266-vs-452 ENTRY PICK stays behaviorally unobservable (identical
            // words), which is exactly what the OracleVerified grade's GO/NOOP
            // limit note says. BranchAtDecode: the prefetch continues at the
            // target unconditionally (no CEOPT/CEOPF arming).
            SingleByte[0xC0] = new MapRow(0x0B6, MapGrade.OracleVerified, OperandShape.BranchDisp1, TypW, false, false, true);   // go:B  -> 266B?
            SingleByte[0xC1] = new MapRow(0x0B6, MapGrade.OracleVerified, OperandShape.BranchDisp2, TypW, false, false, true);   // go:H  -> 266B?
            SingleByte[0xC2] = new MapRow(0x0B6, MapGrade.OracleVerified, OperandShape.BranchDisp4, TypW, false, false, true);   // go:W  -> 266B?
            SingleByte[0x03] = new MapRow(0x12A, MapGrade.OracleVerified, OperandShape.None, TypW, false);          // noop  -> 452B?

            // ---------------------------------------------------------------
            // Guide ch.16 user-instruction area (manual-documented; map doc
            // section 7 / ND500-OPCODE-MAP-EXTRACTION-2026-08-11.md). In THIS
            // 106xx image four of the "user" codepoints carry real AX microcode
            // (177500->772 etc.); the rest are `JMP 453` stubs.
            // Group 1 (no operand): 236,237 -> 534,535; 177004-007 -> 536-541;
            // 177036/037 -> 542/543; 177436/437 -> 544/545.
            // ---------------------------------------------------------------
            SingleByte[0x9E] = new MapRow(0x15C, MapGrade.ManualDocumented, OperandShape.None, TypW, false);        // 236B -> 534B
            SingleByte[0x9F] = new MapRow(0x15D, MapGrade.ManualDocumented, OperandShape.None, TypW, false);        // 237B -> 535B
            for (int i = 0; i < 4; i++)
            {
                // 177004B-177007B (0xFE04+) -> 536B-541B (0x15E+)
                TwoByte[0x204 + i] = new MapRow((ushort)(0x15E + i), MapGrade.ManualDocumented, OperandShape.None, TypW, false);
            }
            TwoByte[0x21E] = new MapRow(0x162, MapGrade.ManualDocumented, OperandShape.None, TypW, false);          // 177036B -> 542B
            TwoByte[0x21F] = new MapRow(0x163, MapGrade.ManualDocumented, OperandShape.None, TypW, false);          // 177037B -> 543B
            TwoByte[0x31E] = new MapRow(0x164, MapGrade.ManualDocumented, OperandShape.None, TypW, false);          // 177436B -> 544B
            TwoByte[0x31F] = new MapRow(0x165, MapGrade.ManualDocumented, OperandShape.None, TypW, false);          // 177437B -> 545B

            // Group 3 (one general operand, register-coded, 4 codes/entry):
            // 177300B-177377B -> 546B,547B,550B,731B-745B (guide ch.16 tables,
            // types BY/H/W/F per 16-code subblock).
            AddUserGroup3(0x2C0, 0x166);    // 177300+ BYn EXT: 546,547,550,731
            AddUserGroup3Second(0x2D0, 0x1DA, TypHw);   // 177320+ Hn EXT: 732-735
            AddUserGroup3Second(0x2E0, 0x1DE, TypW);    // 177340+ Wn EXT: 736-741
            AddUserGroup3Second(0x2F0, 0x1E2, TypF);    // 177360+ Fn EXT: 742-745
            // 177440B-177457B Dn EXT -> 746B-751B
            for (int i = 0; i < 4; i++)
            {
                AddRange(TwoByte, 0x320 + i * 4, 0x323 + i * 4,
                    new MapRow((ushort)(0x1E6 + i), MapGrade.ManualDocumented, OperandShape.GeneralOperand, TypF, true));
            }

            // ---------------------------------------------------------------
            // Milestone 8 - the CALL/frame instruction cluster (entries carved
            // from CONT-STORE-10611: the map doc's 000226-000267 / 000317-000344
            // "call/enter/return" blocks, now resolved word by word):
            //
            // CALL (303B = 0xC3, ND-05.009.4 13.8) -> 000317B:
            //   `A,XD,DISP D,AM#31 COND,CONOP SET PRF,PCONT JMP 2341` - inline
            //   4-byte target to AM#31; 002341 saves P (AM#36), 002343 reads the
            //   argument COUNT into LC via ORB (CONOP arm 002352 = S2 bit 2 trap
            //   when not constant), 002344 `AD,PC B,AM#31 D,DP PRF,CLEAR`
            //   redirects, 002345 `A,P D,L COND,ENTER SET PRF,START` captures
            //   the return-address/argument pointer into L and decodes the
            //   target, 002346 tests ENTER (ISE arm 002350-002353), 002347
            //   `AL#36 := LC, JMPMAP PRF,PCONT` dispatches the entry instruction.
            // CALLG (265B = 0xB5, 13.7) -> 000320B: same body via 002342, the
            //   target is a GENERAL operand (`ALU,BDIR D,AM#31 ORB`).
            // ENTS (270B = 0xB8, 13.10) -> 000324B:
            //   `A,AM#37 COND,MZRO SET PRF,PCONT JMP 2415` - AM#37 is the
            //   CALL interlock (002346 zeroes it, 002450/002453 release it with
            //   -1; init leaves it -1): the ISE arm 002353 fires when ENTS did
            //   not follow CALL. Frame build 002415-002454: AM#34 := stack
            //   demand (ORB), DP := B+8 (002416), read old SP -> newB
            //   (002417 MV,DTODP), newSP := newB+demand (002420), STO check vs
            //   AM#7 = TOS (002421/002422), mem[newB] := oldB (002366 PREVB),
            //   mem[newB+10B] := newSP (002426 SP), mem[newB+20B] := argcount
            //   (002433/002434 N), args -> mem[newB+24B+4k] (the FADC loop
            //   002435-002443 via EA2), B := newB, L := return, mem[newB+4] :=
            //   return (RETA, 002454/002447), AM#37 := -1, JMPMAP PRF,EOP.
            //   NOTE: the microcode NEVER writes the AUX cell (newB+14B) - the
            //   functional Ents writes AUX := 0 (a documented embellishment;
            //   the microcode is the authority, probe-pinned in the tests).
            // RET (200B = 0x80, 13.11) -> 000332B / RETK (201B) -> 000333B:
            //   `A,B D,AM#21 MEM,RD1(4) K,ZRO/K,ONE PASSAB AB,B JMP 2542` -
            //   read PREVB at B, then 002542 (read RETA at EA1+4, PREVB==0
            //   test), 002543 (B := PREVB; ==0 -> the 002554/012615 STU/domain
            //   arm), 002544 (L := RETA), 002545 (DP := L, PRF,CLEAR, L==0
            //   test), 002546 (S1 &= ~STU(bit 34B), PRF,START), 002221
            //   (`JMPMAP PRF,EOP` - dispatch the return-target instruction).
            // IFKRET (235B = 0x9D, 13.12) -> 000340B:
            //   `A,B D,AM#21 COND,K SET JMP 2540`; 002540 `C,SEQ NEXT F,JMP
            //   PRF,CEOPT 266` - K false -> 000266 dispatch (fall through),
            //   K true -> 002541 reads PREVB and JOINS the RET flow at 002542.
            //   K is NOT cleared on the taken return (no K,ZRO anywhere on the
            //   path - matches the functional Ifkret note).
            //
            // Grades: OracleVerified by the milestone-8 CallFrameFamily tests
            // (frame bytes word-by-word vs ND-05.009.4 13.10 AND vs the
            // functional CpuND500; both K polarities for ifkret; multi-arg,
            // one-arg and no-arg CALLs). Entry picks are the carve above.
            // ---------------------------------------------------------------
            SingleByte[0xC3] = new MapRow(0x0CF, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, false, 1, RowFlags.InlineAddressFirst | RowFlags.CallArgs);       // CALL  (303B) -> 317B
            SingleByte[0xB5] = new MapRow(0x0D0, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, false, 2, RowFlags.CallArgs);                                     // CALLG (265B) -> 320B
            SingleByte[0xB8] = new MapRow(0x0D4, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, false, 1, RowFlags.IsEnter);                                      // ENTS  (270B) -> 324B
            // ---------------------------------------------------------------
            // Milestone 9 - the remaining ENTER-family entries, carved from the
            // entry block 000321B-000331B (each entry's BODY was matched word by
            // word against the ND-05.009.4 ch.13 operation lists and the
            // functional CALL-family files; the milestone-8 candidate note
            // "ENTM -> 000325" was WRONG - 000325B's body copies oldB.SP into
            // the new frame's SP cell, which is ENTF's operation list, while
            // 000322B's body (002367B+) saves the old TOS at oldSP and reads
            // stack-demand-main/total operands = ENTM's ch.13.10 list exactly):
            //
            // INIT (334B = 0xDC, ch.13.9) -> 000321B:
            //   `A,XD,DISP D,AM#20 PRF,PCONT JMP 12604` - inline 4-byte bottom-
            //   of-stack to AM#20; body 012604B-012614B: AM#32 := bottom+main
            //   (ORB), AL#30 := bottom+total (ORB) + the STO-spec check sub
            //   002362B (S1 bit 33B set/cleared, TE-gated trap arm), then
            //   mem[bottom] := 0 AND L := 0 (012610B - PREVB + L in one word),
            //   mem[bottom+10B] := SP (012611B), TOS(AM#7) := bottom+total
            //   (012612B), B := bottom (012613B), mem[bottom+4] := 0 (RETA,
            //   012614B `ALU,FZRO ... JMPMAP PRF,EOP`). NOTE: NO interlock test
            //   (INIT runs standalone) and NO N/argument writes - the
            //   functional Init.cs writes N := argc (a discrepancy, probe-
            //   pinned in EnterFamilyOracleTests).
            // ENTM (337B = 0xDF, ch.13.10) -> 000322B:
            //   `A,AM#37 COND,MZRO JMP SET 2367` - interlock test; body
            //   002367B-002377B + 002400B-002402B: AM#33 := inline bottom
            //   (CSAVE arm 2353B = ISE when no CALL), AM#31 := L (return),
            //   AM#32/AL#30 := bottom+main/total (ORB x2) + the same 002362B
            //   STO sub, DP := oldB+8 (002373B), read oldSP + AM#30 := LC
            //   (002374B), mem[oldSP] := AM#7 (the old TOS save, 002376B),
            //   PREVB via 002366B, SP write (002400B), N write (002401B/
            //   002402B), then the ENTS argument walk (002403B arm - the
            //   engine's SPAREBIT+AD,PC+D,DP idiom - loop 002406B/002407B)
            //   and the shared tails: 012452B/012453B set TOS := AL#30 and
            //   join 002444B/002451B (B := newB, RETA/L, AM#37 := -1,
            //   JMPMAP PRF,EOP). NO AUX write - same functional-CPU
            //   embellishment as ENTS (probe-pinned).
            // ENTSN (272B = 0xBA, ch.13.10 "max args") -> 000326B:
            //   interlock entry -> 002467B (AM#34 := demand ORB), 002470B
            //   (AL#35 := max ORB), 002471B-002473B (LC := min(LC, max) - the
            //   MSORZ compare + conditional LC reload), JMP 002416B = joins
            //   the ENTS frame build.
            // ENTD (234B = 0x9C, ch.13.10 "directly") -> 000323B:
            //   `A,XD,LC COND,MZRO JMP SET PRF,PCONT 2412` - the ARGUMENT
            //   COUNT must be zero (the map doc's "loop instruction" note for
            //   000323B was a guess from the XD,LC read - the body is the
            //   enter-family ISE shape); 002412B tests AM#37 (interlock),
            //   002413B routes both failures to 2353B (ISE), 002414B releases
            //   AM#37 := -1 and dispatches (`JMPMAP PRF,EOP`). No frame is
            //   built - L already holds the return address (CALL's 002345B).
            //
            // Grades: OracleVerified by EnterFamilyOracleTests (2026-08-11,
            // milestone 9) - INIT/ENTM/ENTD/ENTSN/ENTF/ENTFN/RETD frame cells
            // word by word vs the functional CpuND500 AND the ch.13 layouts;
            // the INIT-N-cell / ENTM-AUX / INIT-STO-disabled functional-CPU
            // discrepancies are probe-pinned there (microcode is authority).
            // Milestone 17 CORRECTION to the milestone-9 note: ENTB is entry
            // 000331B, NOT 000330B. The entry cluster is OPCODE-LINEAR:
            // ENTT (274B) -> 000330B and ENTB (275B) -> 000331B, both with
            // the AM#37 interlock test. The evidence that flips the old
            // claim: 000331B's body 002502B/002503B reads ONE BY-typed
            // operand (`ALU,BDIR D,AM#32 ORB TYP,BY`) = ENTB's single
            // `<log size/r/BY>` operand (ch.13.10), then calls the buddy
            // ALLOCATOR sub 002572B+; 000330B's body 011640B+ reads TWO
            // W-typed operands (011642B/011643B, no TYP token) = ENTT's
            // `<main demand/r/W>,<total demand/r/W>` pair, and its context-
            // block accesses (the AM#22 := AM#10 staging + the 011527B/
            // 011542B context-word read/write subs at offsets 224B/240B/...)
            // are the THA/domain-information reads only a trap-handler entry
            // needs. 000337B (`A,B D,AM#20 JMP 11737B`) is RETT (203B) - the
            // register-block reload loop lives at 011737B+ next to ENTT's
            // store loops. ENTB/RETB/RETBK are mapped and oracle-verified
            // below; ENTT/RETT are mapped by MILESTONE 18 (next block).
            // ---------------------------------------------------------------
            // Milestone 18 - ENTT (274B = 0xBC, ch.13.10 "enter trap handler")
            // -> 000330B and RETT (203B = 0x83, ch.13.11 "trap handler
            // return") -> 000337B, executed end to end through the REAL local
            // trap-handler invocation (EnttRettMilestoneTests):
            //
            // The INVOCATION (011606B-011636B, reached from the trap writer's
            // 011260B "process running, no message being answered" arm): stop
            // code AL#24 <= 44B (011606B/011607B - traps above PV never go
            // local), ctx[234B] == 0 (011610B/011611B - the trap-handler-
            // ACTIVE flag ENTT sets; nonzero = OTE cleared, propagate),
            // enable word = ctx[164B] for trap numbers < 40B (011613B) or
            // ctx[170B] for stop codes 40B+ (011634B), BMR-decoded bit of
            // AL#24 (5-bit truncate) tested at 011615B/011616B; a pending
            // CALL (AM#37 == 0 at 011617B/011620B) diverts to the 011162B
            // arm. Invocation proper: PSD (S1 bit 4) cleared (011620B/
            // 011621B - "ignorable traps are ignored in SOLO-TUTTI
            // sequences"), AM#33 := AL#24 * 4 (011622B EX,SHL 2), DP :=
            // AL#7 + AM#33 = THA + 4*trapN (011623B - <b>AL#7 = the THA
            // register home</b>, confirming the context slot-23 label),
            // AM#37 := 1 (011624B - the UNIQUE trap-invocation interlock
            // token: ENTT's entry word 000330B carries NO ALU mnemonic, so
            // its implicit A-1 over AM#37 makes COND,MZRO true exactly when
            // AM#37 == 1; a CALL (0) or normal state (-1) takes the ISE arm
            // 2353B), vector read at PASSAA (011624B), DP := handler
            // address + MZRO screen (011625B - a ZERO vector cell takes the
            // 011633B THM arm), PRF,START + COND,ENTER (011626B/011627B -
            // not-an-entry -> 011631B/011632B THM), 011630B `JMPMAP
            // PRF,PCONT` dispatches the handler's ENTT.
            //
            // ENTT BODY (011640B-011736B) builds the ND-05.009.4 fig.41
            // frame at B = THA + 400B (011640B AL#7 + BM#10): the two W
            // demand ORBs (011642B/011643B -> AM#32 = B+main = the SP cell
            // value, AL#32 = B+total = the new TOS), SP write at B+10B
            // (011644B/011645B), trapping P := ctx[224B] (011647B/011650B
            // via the 011527B ctx-read sub), the 29-slot register-block SAVE
            // (011651B -> the 010332B save driver at B+30B = arg2..arg30:
            // P,L,B,R,I1-4,A1-4,E1-4,ST1,ST2,PS,TOS,LL,HL,THA,CED,CAD,mic -
            // Table 5's arg numbering exactly), the true old HL patched into
            // arg23 (011652B/011653B - the 011650B call collapsed HL := LL
            // for the handler), the ctx TE-block copy ctx[164B..230B] ->
            // arg31-40 (011654B-011664B loop), the PROGRAM-MEMORY COPY -
            // 10 words from (trappingP & ~3) - 4 read through the
            // INSTRUCTION channel (011665B-011673B: MMOD bit 5 + AD,ILC +
            // the 007555B sub's A,XD,IDAT/A,XD,CONST read-back) into
            // arg41-50 ("copy of program memory", Table 5), S1/XST1 scrubs
            // (011674B-011700B), PREVB := 0 + RETA := 0 + L := 0 (011701B-
            // 011703B), AUX := ctx[244B] (the trap-information cell) and
            // the N cell := ctx[250B] (011722B-011724B), arg1/arg2 :=
            // trapping P / saved P (011725B/011726B), TOS := B+total
            // (011727B), B := frame (011730B), ctx[234B] := 1 (011731B-
            // 011733B - the handler-active flag = "OTE is cleared by
            // hardware at the ENTT instruction"), ST := ctx[270B] merge
            // cells written (011711B-011714B), AM#37 := -1 (011734B), TE
            // reload (11575B chain) and the 002255B SPAREBIT out-of-line
            // exit dispatches the handler body.
            //
            // RETT BODY (000337B -> 011737B-012024B): AM#36 := B (the
            // frame), the domain registers PARKED (011742B-011746B:
            // AL#17/AM#14/AM#15/AM#16/AM#17), the register block RELOADED
            // from frame arg2.. by the 010340B load driver (011747B) -
            // "the register block is loaded from B.arg2..B.arg40" - then
            // the parked domain registers RESTORED (011750B-011754B: "OTE,
            // TEMM, CED and CAS are loaded from the domain information
            // table", i.e. kept current), ctx[234B] := 0 (011756B/011757B -
            // OTE restored), S2 := ctx[274B] & 7777B (011760B/011761B -
            // the saved pending traps), the ST MERGE (011770B-011776B:
            // frame ST1 & 37757,177740B modifiable mask OR ctx[270B] & ~mask
            // - the manual's "merged with the saved status word"), LL/HL
            // reloaded from frame arg22/23 and written back to ctx[120B/
            // 124B] (011776B-012005B), the TE-enabled before/during traps
            // cleared from the merged ST (012007B-012013B), and the resume:
            // DP := saved P (frame arg2, 012022B), PRF,START (012023B raw
            // 1514B strobe), 012024B `DSEL=1513 JMPMAP PRF,EOP` - the
            // fresh-start EOP completes the instruction AT the saved P
            // ("The P register saved in B.ARG2 holds the address of the
            // instruction to be executed when the trap condition has been
            // taken care of").
            //
            // Grades: SemanticVerified (the bodies read like the ch.13.10/
            // 6.4 text word for word) + executed end to end by
            // EnttRettMilestoneTests (frame bytes asserted cell by cell
            // against fig.41/Table 5; the functional CpuND500's Entt/Rett
            // live in a message-level trap world with no microword-
            // equivalent staging, so the frame test pins against the
            // MANUAL, not the functional CPU).
            // ---------------------------------------------------------------
            SingleByte[0xBC] = new MapRow(0x0D8, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, false, 2, RowFlags.IsEnter);                                        // ENTT  (274B) -> 330B
            SingleByte[0x83] = new MapRow(0x0DF, MapGrade.SemanticVerified, OperandShape.None, TypW, false);      // RETT  (203B) -> 337B
            SingleByte[0xDC] = new MapRow(0x0D1, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, false, 2, RowFlags.InlineAddressFirst);                            // INIT  (334B) -> 321B
            SingleByte[0xDF] = new MapRow(0x0D2, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, false, 2, RowFlags.InlineAddressFirst | RowFlags.IsEnter);         // ENTM  (337B) -> 322B
            SingleByte[0xBA] = new MapRow(0x0D6, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, false, 2, RowFlags.IsEnter);                                       // ENTSN (272B) -> 326B
            SingleByte[0x9C] = new MapRow(0x0D3, MapGrade.OracleVerified, OperandShape.None, TypW, false,
                false, false, false, 0, RowFlags.IsEnter);                                       // ENTD  (234B) -> 323B
            // ENTF (335B = 0xDD, ch.13.10 "fixed data area") -> 000325B: the
            //   milestone-8 "ENTM candidate" - actually ENTF: inline data-area
            //   address ONLY (no general operands - the literal OperandCount 0
            //   with InlineAddressFirst); body 002427B-002432B: AM#33 := inline
            //   (ISE arm), PREVB via 002366B, AM#31 := L, read oldB.SP (the
            //   entry's PASSAB AB,DPARG 10B preloads DP2 = 10B; 002431B reads
            //   B + DP2) and COPY it to the new frame's SP cell (002432B,
            //   EA2INH keeps EA2 = the data area) - "oldB.SP -> B.SP", the SP
            //   is INHERITED; joins the shared N-write/argument-walk tail at
            //   002433B. No TOS change, no STO check.
            // ENTFN (336B = 0xDE, "fixed area with max args") -> 000327B:
            //   inline + ONE general operand (max args); 002474B-002501B clamp
            //   LC := min(LC, max) (the same MSORZ idiom as ENTSN) and join the
            //   ENTF body at 002430B.
            SingleByte[0xDD] = new MapRow(0x0D5, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, false, 0, RowFlags.InlineAddressFirst | RowFlags.IsEnter);         // ENTF  (335B) -> 325B
            SingleByte[0xDE] = new MapRow(0x0D7, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, false, 1, RowFlags.InlineAddressFirst | RowFlags.IsEnter);         // ENTFN (336B) -> 327B
            // RETD (202B = 0x82, ch.13.11) -> 000336B: `A,L D,DP COND,MZRO JMP
            //   SET PRF,CLEAR 2551` - resume at L (DP := L, PRF,CLEAR; 002551B
            //   clears S1 STU bit 34B + PRF,START; 002221B `JMPMAP PRF,EOP`
            //   dispatches). The L==0 arm goes through the 012615B STU sub.
            SingleByte[0x82] = new MapRow(0x0DE, MapGrade.OracleVerified, OperandShape.None, TypW, false);        // RETD  (202B) -> 336B

            SingleByte[0x80] = new MapRow(0x0DA, MapGrade.OracleVerified, OperandShape.None, TypW, false);          // RET    (200B) -> 332B
            SingleByte[0x81] = new MapRow(0x0DB, MapGrade.OracleVerified, OperandShape.None, TypW, false);          // RETK   (201B) -> 333B
            SingleByte[0x9D] = new MapRow(0x0E0, MapGrade.OracleVerified, OperandShape.None, TypW, false);          // IFKRET (235B) -> 340B

            // ---------------------------------------------------------------
            // Milestone 17 - ENTB (275B, ch.13.10 "enter subroutine with
            // buddy allocation") -> 000331B and RETB/RETBK (177034B/177035B,
            // ch.13.11 "buddy subroutine return") -> 000334B/000335B. The
            // buddy HEAP (ND-05.009.4 section 3.3): heap variables at TOS
            // (AM#7) - MAXL@+0, STAH@+4, ENDH@+8, the FLOG freelist-head
            // array from +14B (byte 12), one linked list per log2 block size,
            // first word of a free element = next pointer.
            //
            // ENTB body (002502B-002537B + the allocator sub 002572B-002634B):
            //   002502B C,SEQ on the entry's AM#37 interlock test (ISE arm
            //   2353B) + SET COND,SAVC1; 002503B AM#32 := log size (ORB,
            //   TYP,BY); 002504B DP := AM#7 (TOS), JMPNS 002572B:
            //     002572B clear S1 STO (bit 33B) + read [TOS] = MAXL;
            //     002573B/002574B BMR := MAXL, AL#20 := one-hot 2^MAXL;
            //     002575B/002576B BMR := log, AM#34 := 2^log; 002577B AL#21
            //     := TOS+14B (&FLOG0); 002600B/002601B += log*4 (EXFUNC=12
            //     shift 2) = &FLOG[log]; 002602B AM#35 := that cell;
            //     002603B compare 2^MAXL vs 2^log (MCRY = log <= MAXL);
            //     002604B log > MAXL -> the STO arm 002635B/002636B (S1 bit
            //     33B, TE-gated trap via 627B); 002605B/002606B read the
            //     FLOG head, MZRO SET; 002607B head != 0 -> unlink at
            //     002612B (AM#33 := head, AL#22 := [head] = next, AL#23 :=
            //     &cell, AL#20 := 2^foundlog); empty -> 002610B/002611B step
            //     UP one list (cell += 4, one-hot <<= 1) and loop 002603B -
            //     an empty ladder ends in the same STO arm.
            //     The SPLIT walk (002627B-002634B, entered via the 002624B
            //     FLOG[found] := next write): while cell > target cell, the
            //     one-hot walks DOWN (>> 2 of the byte-half form), buddy =
            //     block + halfBytes gets [buddy] := 0 (002622B, the empty-
            //     ladder invariant) and FLOG[k] := buddy (002633B).
            //   Frame build: [block+14B] := log (002506B/002507B - the
            //   AUX/LOG cell the STACK family never writes), [block+10B] :=
            //   oldB.SP (002513B/002514B), [block+20B] := N (002516B), the
            //   ENTS argument walk (002517B-002525B FADC loop), [block+0] :=
            //   oldB (002531B PREVB), then JMP 002444B = the shared ENTS
            //   tail (RETA write, B := block, L := return, AM#37 := -1).
            //
            // RETB entry 000334B `ALU,ANDCB A,XD,S1 B,BM#10 D,S1 PASSAB AB,B
            // JMP 2560B` clears K (S1 bit 8 - the milestone-7 K home);
            // RETBK 000335B is the OR twin (K := 1). Tail 002560B/002561B:
            // read [B+14B] = LOG, AM#32 := it, read [B+0] = PREVB (EA1-14B),
            // JMPNS the FREE sub 002642B-002650B: AM#20 := PREVB (MZRO =
            // the STU test), AM#35 := TOS+14B (CSAVE), AM#32 := log*4, DP :=
            // &FLOG[log], AL#20 := the released block address (002646B
            // `ALU,BDIRC B,EA1` - B,EA1 delivers the complemented EA, BDIRC
            // undoes it - the BMOVE idiom), [block] := old head (002647B),
            // FLOG[log] := block (002650B, POPRET). Then 002562B reads RETA
            // and JOINS the RET flow at 002543B (B := PREVB, L := RETA,
            // DP := L, PRF,CLEAR/START, 002221B dispatch) - "released to
            // heap + the RET operation", ch.13.11 word for word.
            // Grades: OracleVerified by BuddyFrameFamilyOracleTests
            // (2026-08-18) vs the functional Entb/Retb/Retbk + heap cells.
            // ---------------------------------------------------------------
            SingleByte[0xBD] = new MapRow(0x0D9, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, false, 1, RowFlags.IsEnter);                                       // ENTB  (275B) -> 331B
            TwoByte[0x21C] = new MapRow(0x0DC, MapGrade.OracleVerified, OperandShape.None, TypW, false);            // RETB  (177034B) -> 334B
            TwoByte[0x21D] = new MapRow(0x0DD, MapGrade.OracleVerified, OperandShape.None, TypW, false);            // RETBK (177035B) -> 335B

            // ---------------------------------------------------------------
            // 2026-09-04 - the STANDALONE heap pair: Wn GETB (177114B-177117B)
            // -> 000456B and FREEB (176666B) -> 000457B. Found by the control-
            // flow reconstruction in ND500UC docs/GETB-FREEB-MICROCODE-ENTRY-
            // 2026-09-04.md (the earlier "10611 has no GETB" claim counted
            // callers of 002572B by grepping its address and missed the one-
            // word prologue 002571B that GETB calls).
            //   000456B `JMP 002563B`; 002563B reads the ONE BY operand (ORB
            //   TYP,BY) into AM#32 and `JSR 002571B` (DP := TOS, falling into
            //   ENTB's allocator 002572B: clear STO, walk FLOG from TOS+14B,
            //   unlink the head, split); 002564B `JSR 002624B` (relink the
            //   halves); 002565B `B,AM#33 ORD JMPMAP PRF,EOP` - the block lands
            //   in Rn from the opcode's register field, so this is a plain
            //   HasRegisterField row like `Wn :=` (no operand destination). The
            //   operand is BY; the register write is a W (DestTyp = TypW).
            //   000457B reads operand 1 (BY) into AM#32, SET COND,DATOP, PRF,PCONT
            //   to operand 2, `JMP 002566B` (operand 2 must be a data operand,
            //   else S2 bit 2 = illegal operand specifier + trap 000627B);
            //   002567B `JSR 002643B` = RETB's free routine with EA1 = the
            //   element's ADDRESS ([element] := FLOG[log]; FLOG[log] :=
            //   element); 002570B JMPMAP. Operand 2 is W-typed by the manual
            //   (RowFlags.WordOperandsAfterFirst).
            //   Both entries sit in the manual's catalog-order run NOOP 452B /
            //   SETK 454B / CLRK 455B / GETB 456B / FREEB 457B (Ref. 166-170)
            //   with 453B the illegal slot. Grades: SemanticVerified from the
            //   words; BuddyHeapGetbFreebOracleTests pins the behaviour.
            // ---------------------------------------------------------------
            AddRange(TwoByte, 0x24C, 0x24F, new MapRow(0x12E, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true,
                false, false, false, 1, RowFlags.None, TypW));                                    // Wn GETB (177114B) -> 456B
            TwoByte[0x1B6] = new MapRow(0x12F, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, false, 2, RowFlags.WordOperandsAfterFirst);                         // FREEB   (176666B) -> 457B

            // ---------------------------------------------------------------
            // Milestone 8 - COMP2 (ND-05.009.4 10.10: compare two operands,
            // status only). Map doc 5.1 semantic-verified rows: BY 055B / H
            // 176026B / W 056B -> entry 000030B `ALU,BDIR D,AM#20 ORB ORT JMP
            // PRF,PCONT W,PMEM 1130` (first operand to scratch AM#20), then
            // 001130B `ALU,A-B-1 CRY,ONE A,AM#20 ORB ORT ST,SAVAC JMPMAP
            // PRF,EOP` (compare vs the SECOND ORB delivery - the two-operand
            // sequential ORB cursor). BI (176025B -> 000027B) and F/D
            // (057B/100B -> 000031B/000032B) stay unmapped - bit/float paths.
            // OracleVerified by Oracle_Comp2 (milestone 8).
            // ---------------------------------------------------------------
            SingleByte[0x2D] = new MapRow(0x018, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, false, 2, RowFlags.None);                                         // BY COMP2 (055B) -> 030B
            SingleByte[0x2E] = new MapRow(0x018, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, false, 2, RowFlags.None);                                         // W COMP2  (056B) -> 030B
            TwoByte[0x016] = new MapRow(0x018, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, false, 2, RowFlags.None);                                         // H COMP2  (176026B) -> 030B

            // ---------------------------------------------------------------
            // Milestone 10 - MOVE (ND-05.009.4 10.21: <src> MOVE <dest>, two
            // general operands, swapper demand 587 uses). Map doc 5.1 row
            // "31, 176024, 32 BY/H/W MOVE -> 000020": entry 000020B stores the
            // FIRST (source) operand to scratch (`ALU,BDIR ORB D,AM#20 ... JMP
            // 1121`), continuation 001121B = `A,AM#20 ORD ORMEM MEM,WR ORT
            // W,MEM` writes it to the SECOND operand - the OperandDest shape
            // with the destination = the LAST decoded operand (see
            // Prefetch500's dest-index rule). The destination is never
            // register-mode per the operand template (register destinations
            // are the `:=` family), but ORD's "if any" rule keeps a register
            // dest harmless. BI MOVE (176013B -> 000017B, bit RMW) and F/D
            // MOVE (033B/054B) stay unmapped - bit/float paths.
            // ---------------------------------------------------------------
            SingleByte[0x19] = new MapRow(0x010, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 2, RowFlags.None);                                          // BY MOVE (031B) -> 020B
            SingleByte[0x1A] = new MapRow(0x010, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, true, 2, RowFlags.None);                                          // W MOVE  (032B) -> 020B
            TwoByte[0x014] = new MapRow(0x010, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, true, 2, RowFlags.None);                                          // H MOVE  (176024B) -> 020B
            // BI MOVE (176013B) -> 000017B. MAPPED 2026-09-21, once BMR was fixed to follow the
            // PRESENTED operand (Prefetch500's PRF,PCONT site) instead of being latched once at
            // decode. The body is a two-operand bit copy and needs one BMR per operand:
            //   000017B  ALU,AND A,BMR D,AM#20 ORB TYP,BY SET COND,DATOP JMP 001117 PRF,PCONT
            //            -> AM#20 := operand 1's byte AND BMR   (the SOURCE bit), then present op 2
            //   001117B  ALU,ADIR A,AM#20 SET COND,MZRO C,SEQ T,NEXT F,JMP 001111
            //   001120B  C,ALU T,ANDCB/ANDCA F,OR A,BMR ORB ORD TYP,BY MEM,WR1 ... AA,EA1
            //            -> clear or set the DESTINATION bit and write the one byte back
            // The entry's A,BMR reads operand 1's mask because the ALU is read before the Prf
            // step runs (CpuND500UC.cs:1358 vs :1923); 001120B then sees operand 2's mask.
            TwoByte[0x00B] = new MapRow(0x00F, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 2, RowFlags.BitOperand);                                    // BI MOVE (176013B) -> 017B

            // ---------------------------------------------------------------
            // Milestone 10 - the SWAPPER batch (entries carved 2026-08-11 from
            // the listing; see the milestone-10 TICK-MODEL section):
            //
            // Pointer-register loads/stores. Loads: entry scratches the ORB
            // operand (`ALU,BDIR D,AM#20 ORB ... ST,SAVA`), continuation names
            // the destination literally (001112B D,R / 001113B D,B / 001114B
            // D,L / 012472B via D,AM#7 = TOS). Stores: one-worders `ALU,ADIR
            // A,R/B/L/AM#7 ORD MEM,RD1 MEMWR=1 MEMNBY=3 W,MEM ST,SAVA` - the
            // StoreShape (ORMEM writes the operand, ORD delivers nothing).
            // ---------------------------------------------------------------
            SingleByte[0x18] = new MapRow(0x006, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false);   // r:=   (030B)    -> 006B
            TwoByte[0x008] = new MapRow(0x007, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false);     // b:=   (176010B) -> 007B
            TwoByte[0x1BD] = new MapRow(0x136, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false);     // tos:= (176675B) -> 466B (D,AM#7)
            TwoByte[0x009] = new MapRow(0x00D, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                true, false);                                                                     // r=:  (176011B) -> 015B (StoreShape, source A,R)
            TwoByte[0x00A] = new MapRow(0x00E, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                true, false);                                                                     // b=:  (176012B) -> 016B
            TwoByte[0x1C9] = new MapRow(0x144, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                true, false);                                                                     // tos=: (176711B = 0xFDC9) -> 504B (A,AM#7)
            // tha=: - the THA (trap-handler address) STORE. The listing has the
            // two one-word store bodies ADJACENT and identical in shape:
            //   000504B `ALU,ADIR A,AM#7 ORD MEM,RD1 MEMWR=1 MEMNBY=3 JMPMAP PRF,EOP W,MEM ST,SAVA`
            //   000505B `ALU,ADIR A,AL#7 ORD MEM,RD1 MEMWR=1 MEMNBY=3 JMPMAP PRF,EOP W,MEM ST,SAVA`
            // and AL#7 is THA: the context LOAD table drives slot 22 into AL#7
            // (010451B) and the trap dispatch reads a handler address through it
            // at 011623B (`DP := AL#7 + trapnum*4`), while slot 22 is register 22
            // = THA in the LREGBL numbering. The register pairing is confirmed
            // independently by the functional CPU's own table: 0xFDC9 tos=: /
            // 0xFDCB tha=: are both STORES (odd opcode = store; the even twins
            // 0xFDC8/0xFDCA are the := loads, which go to different entries).
            // Reached by cpu-stat at 0x0800474E `tha=: b.0x14` once its startup
            // routine actually runs.
            TwoByte[0x1CB] = new MapRow(0x145, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                true, false);                                                                     // tha=: (176713B = 0xFDCB) -> 505B (A,AL#7)

            // ═══════════════════════════════════════════════════════════════════
            // THE TRAP-ENABLE REGISTER FAMILY (2026-08-22). cpu-stat traps here:
            // `ote1=: r4` at 0x080047A9 and `ote1:= r4` at 0x080047B2 - the
            // Pascal runtime saving and restoring its own trap enables around
            // writeln. Unmapped, this is the ILLEGAL INSTRUCTION CODE (trap 33)
            // that stops the program before a single character is printed.
            //
            // THE REGISTERS. Eight 32-bit trap-enable registers live consecutively
            // in the process context. The microcode addresses them by BYTE OFFSET
            // through AM#25, and the eight offsets it uses are 164B, 170B, 174B,
            // 200B, 204B, 210B, 214B, 220B - eight 4-byte slots in a row. The
            // NDIX kernel header machine/pcb.h gives that group's order directly:
            //     long pcb_ote1, pcb_ote2;      Own Trap Enable
            //     long pcb_cte1, pcb_cte2;      Child Trap Enable
            //     long pcb_mte1, pcb_mte2;      Mother Trap Enable
            //     long pcb_temm1, pcb_temm2;    Trap Enable Modification Mask
            // so offset 164B = OTE1, 170B = OTE2, 174B/200B = CTE1/CTE2,
            // 204B/210B = MTE1/MTE2, 214B/220B = TEMM1/TEMM2.
            //
            // CONFIRMED INDEPENDENTLY, twice, and not by the pcb order alone:
            //  1. The TRAP MACHINERY uses the same offsets for the same registers
            //     in a different part of the store - 011576B and 011613B fetch
            //     164B (OTE1), 011634B fetches 170B (OTE2), 011600B fetches 204B
            //     (MTE1). Those are the ENTT/RETT paths, nothing to do with these
            //     instruction entries.
            //  2. The two LOAD workers are exact mirrors of each other and each
            //     pairs a register with ITS OWN mask, which only works under this
            //     assignment:
            //       012503B (from entry 000464B): 214B TEMM1 -> 164B OTE1 -> 12533B
            //       012521B (from entry 000465B): 220B TEMM2 -> 170B OTE2 -> 12533B
            //     Reading the mask before the register is the whole point of a
            //     "Trap Enable Modification Mask": a load may only change the bits
            //     TEMM permits, which is why `ote1:=` is not a plain register write.
            //  3. MEASURED 2026-09-22, not just reasoned from the pcb order -
            //     OteLoadIsTemmMaskedTests runs `OTE1:= B.0` with one operand and
            //     varies ONLY the 214B cell: mask 0 leaves 164B at 0, mask all-ones
            //     puts the operand there verbatim. Writing 214B changes what the
            //     instruction produces at 164B, which the layout argument alone
            //     could never establish, and it confirms the context block is based
            //     at 0 in the oracle harness (no SINTRAN to patch 007773B).
            //     That test also explains a golden-sweep result: MOVE_ote1_= and
            //     MOVE_ote2_= diverge 60 of 76, flags-only, because the vectors
            //     never seed TEMM1 and the functional CpuND500 writes the register
            //     verbatim, ignoring the mask. The microword lane is the faithful
            //     side there; the corpus records the unmasked behaviour.
            //
            // THE TWO SHAPES.
            //  * STORES (`xxx=:`) are entries 000474B-000503B, all identical:
            //      `ALU,ADIR A,XD,SARG D,AM#25 JMP 1245xB,<offset>`
            //    -> 012455B-012464B -> the common worker 012465B, which ends at
            //    012471B `A,AM#27 ORD MEM,RD1 MEMWR=1 MEMNBY=3 W,MEM ST,SAVA` -
            //    MEMWR=1, so the register value is WRITTEN to the operand address.
            //    StoreShape, exactly like tos=:/tha=: above.
            //  * LOADS (`xxx:=`) are entries 000464B/000465B:
            //      `ALU,BDIR D,AM#21 ORB JMP W,PMEM 1250xB`
            //    - the general operand is read into AM#21 as the SOURCE, then the
            //    masked merge runs. Ordinary GeneralOperand shape.
            //
            // Only the OTE and MTE members exist in the functional CpuND500's own
            // table (0xFDBB/0xFDBC, 0xFDC5/0xFDC6, 0xFD70/0xFD71), so only those
            // are mapped here; CTE and TEMM have entries but no opcode rows to
            // hang them on yet, and are deliberately left alone rather than
            // guessed at. FamilyInferred: the family and the offsets are certain,
            // the per-entry opcode assignment follows the pcb order and the
            // adjacent-opcode/adjacent-entry pairing (0xFDC5/0xFDC6 -> 500B/501B,
            // 0xFD70/0xFD71 -> 502B/503B) and wants the differential oracle.
            // ═══════════════════════════════════════════════════════════════════
            // ONE FAMILY MEMBER AT A TIME (2026-08-22). The first attempt mapped
            // all six at once. The boot then ran 23 minutes instead of the usual
            // 4-5 and had to be killed - and with six new rows live there was no
            // way to say which one did it.
            //
            // That was a self-inflicted wound worth naming: an UNMAPPED opcode
            // traps cleanly (ILLEGAL INSTRUCTION CODE, and the run ends telling
            // you exactly where). A WRONGLY mapped one executes real microcode
            // against the wrong context offset and corrupts state silently. So
            // adding a speculative row is strictly more dangerous than leaving
            // the hole, and they must go in one at a time with a boot between.
            //
            // ote1=: is the one cpu-stat actually traps on (0x080047A9), and
            // ote1:= is 9 bytes later at 0x080047B2. Those two only. ote2 and the
            // mte pair are NOT on cpu-stat's path - they stay unmapped so they
            // keep trapping honestly until each is confirmed by its own run.
            // ═══════════════════════════════════════════════════════════════
            // THE OTE (Own Trap Enable) REGISTER TRANSFERS. cpu-stat's Pascal
            // runtime saves and restores both halves of its 64-bit Own Trap
            // Enable around writeln, at 0x080047A9-0x080047BE:
            //     47A9: ote1=: r4      47B5: ote2=: r4
            //     47B2: ote1:= r4      47BE: ote2:= r4
            //
            // THE FAMILY IS CERTAIN. "OTE" appears ZERO times in all 8192
            // control-store words - there is no A,XD,OTE source register. OTE
            // lives only in the process context block, reachable solely by BYTE
            // OFFSET through AM#25, which is exactly what entries 000474B-000503B
            // do. There is no other candidate family.
            //
            // THE OFFSETS, three independent ways:
            //  1. The microcode uses eight consecutive 4-byte offsets - 164B,
            //     170B, 174B, 200B, 204B, 210B, 214B, 220B - and the NDIX kernel
            //     header machine/pcb.h gives that group's order directly:
            //       long pcb_ote1, pcb_ote2;   long pcb_cte1, pcb_cte2;
            //       long pcb_mte1, pcb_mte2;   long pcb_temm1, pcb_temm2;
            //     so 164B/170B = OTE1/OTE2 ... 214B/220B = TEMM1/TEMM2.
            //  2. The TRAP MACHINERY, elsewhere in the store and nothing to do
            //     with these entries, uses the same offsets for the same
            //     registers: 011576B/011613B fetch 164B (OTE1), 011634B fetches
            //     170B (OTE2), 011600B fetches 204B (MTE1).
            //  3. The two LOAD workers are exact mirrors, each pairing a register
            //     with ITS OWN mask - which only works under this assignment:
            //       012503B (entry 000464B): 214B TEMM1 -> 164B OTE1 -> 12533B
            //       012521B (entry 000465B): 220B TEMM2 -> 170B OTE2 -> 12533B
            //     Reading the mask before the register is the point of a "Trap
            //     Enable Modification Mask": a load may only change permitted
            //     bits, which is why `ote1:=` is not a plain register write.
            //
            // THESE ROWS WERE ADDED, REVERTED, AND RE-ADDED. The first attempt
            // corrupted memory - not because the rows were wrong, but because the
            // ENGINE could not deliver a store to a REGISTER destination:
            // Prefetch500.WriteRegisterD returned unconditionally for StoreShape
            // ("a store has no register destination"), so the register was never
            // written AND the memory cycle still fired at an EA that is only
            // latched for MEMORY operands - i.e. a stale EA2. `ote1=: r4` looked
            // fine solely because that stale address happened to be mapped;
            // `ote2=: r4` hit an unmapped page and raised the fault that exposed
            // it. Fixed at the memory-request site (see CpuND500UC), and these
            // are the first instructions in the image to exercise it.
            //
            // mte1=:/mte2=: (0xFD70/0xFD71 -> 502B/503B) stay UNMAPPED: off
            // cpu-stat's path, and mapping all six at once previously produced a
            // 23-minute hang. One family at a time, with a boot between.
            // ═══════════════════════════════════════════════════════════════
            TwoByte[0x1C5] = new MapRow(0x140, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                true, false);                                                                     // ote1=: (176705B = 0xFDC5) -> 500B (offset 164B)
            TwoByte[0x1BB] = new MapRow(0x134, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false);  // ote1:= (176673B = 0xFDBB) -> 464B (TEMM1-masked)
            TwoByte[0x1C6] = new MapRow(0x141, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                true, false);                                                                     // ote2=: (176706B = 0xFDC6) -> 501B (offset 170B)
            TwoByte[0x1BC] = new MapRow(0x135, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false);  // ote2:= (176674B = 0xFDBC) -> 465B (TEMM2-masked)

            // p=: (176542B = 0xFD62) -> 000506B. cpu-stat reaches it at
            // 0x080049F2 (`p=: $0x80013BC`), immediately after an ENTD.
            //
            // SEMANTIC match, not an offset guess - the body sources P by name:
            //   000506B `ALU,ADIR A,P ORD MEM,RD1 MEMWR=1 MEMNBY=3
            //            JMPMAP PRF,EOP SLOW2 W,MEM ST,SAVA`
            // and `p=:` stores P. It sits in the one-operand store block beside
            // its already-mapped neighbours 000504B `A,AM#7` = tos=: and 000505B
            // `A,AL#7` = tha=:, and like them it carries NO AA,EA2 - so the
            // operand COUNT fits too. Those are the two checks the wrong ote
            // rows failed and passed respectively; both hold here.
            TwoByte[0x162] = new MapRow(0x146, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                true, false);                                                                     // p=: (176542B = 0xFD62) -> 506B (A,P)

            // l:= (176473B = 0xFD3B) -> 000460B. cpu-stat reaches it at
            // 0x08004BA7.
            //
            // SEMANTIC, and confirmed by an already-mapped sibling. The register
            // LOADS route through a worker that does the actual write, and the
            // three workers are adjacent and explicit:
            //   001112B `ALU,ADIR A,AM#20 D,R JMPMAP PRF,EOP`   <- r:=
            //   001113B `ALU,ADIR A,AM#20 D,B JMPMAP PRF,EOP`   <- b:=
            //   001114B `ALU,ADIR A,AM#20 D,L JMPMAP PRF,EOP`   <- l:=
            // and their entries jump straight to them:
            //   000006B -> 1112B   (r:=, already mapped, SingleByte 030B)
            //   000007B -> 1113B   (b:=, already mapped, 0xFC08)
            //   000460B -> 1114B   (l:=, this row)
            // 000460B is `ALU,BDIR D,AM#20 ORB JMP W,PMEM ST,SAVA 1114,0` - ORB
            // pulls the macro operand into AM#20 and the worker writes L. A LOAD,
            // so no StoreShape.
            TwoByte[0x13B] = new MapRow(0x130, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false);  // l:= (176473B = 0xFD3B) -> 460B (-> 1114B D,L)

            // Wn * (integer multiply, 154B-157B = 0x6C+, ch.11.5): entry
            // 000057B `ORA ORB ORT JMP W,PMEM EX,CTF F,ANDCA 1104B` - the
            // EXFUNC composite issues EX,MUL (30B) into the external unit
            // (integer flavor under the OR'ed type - the ExecuteExternalOp
            // remark documents 000057B by name), collect 001104B delivers the
            // result (BSEL=700 ORD XRES). The swapper's trace routine hits it
            // (`w1 * $40:B` at 0x08009108).
            AddRange(SingleByte, 0x6C, 0x6F, new MapRow(0x02F, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true));   // Wn * (154B) -> 057B

            // ---------------------------------------------------------------
            // Milestone 12 - Wn / (integer divide, 170B-173B, ND-05.009.4
            // 11.6) and ADD2 (123B, ch.11.x "<op1> + <op2> -> <op1>") - the
            // fn-3 worker's arithmetic (PSEG 1000061216 `w2 / $2`, 1000061066
            // `w add2 [0x128EC],b.44`).
            //
            // Wn /: entry triple 000063B/000064B/000065B (`ALU,ADIR D,AM#20
            // ORA ORT JMP W,PMEM 1206/1210/1212B`) = BY/H/W by the divide-by-
            // zero CLAMP widths in the DZ arms (001207B BM#7-1 = 0x7F,
            // 001211B BM#17-1 = 0x7FFF, 001213B BM#37-1 = 0x7FFFFFFF): Rn ->
            // AM#20, body converts both operands to DOUBLE floats (001212B /
            // sub 001217B EX,CTF DOUBLE into AD#20/AD#21), runs the DOUBLE
            // reciprocal pipeline (001220B ARMULA pair-read, 001221B BRMULP
            // with the MDZ POPRET arm, 001222B APIMULA, 001223B -> sub
            // 001421B APIMUL pair delivery + the 001422B/001423B +epsilon
            // rounding), converts back truncated (001224B EX,CTI DOUBLE
            // EXFUNC=5) and collects through 001104B (BSEL 700B ORD). The DZ
            // arm delivers the width clamp (sign-adjusted at 001214B/001215B)
            // and sets S1 bit 14B via 005221B.
            // ---------------------------------------------------------------
            AddRange(SingleByte, 0x78, 0x7B, new MapRow(0x035, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true));  // Wn / (170B) -> 065B
            // ADD2: entry 000071B `ALU,BDIR D,AM#20 ORB ORT JMP PRF,PCONT
            // W,PMEM 1150B` (FIRST operand's VALUE -> AM#20), continuation
            // 001150B `ALU,A+B A,AM#20 ORB ORD ORMEM MEM,WR ORT JMPMAP
            // PRF,EOP W,MEM ST,SAVA PASSAA AA,EA1` - adds the SECOND operand
            // and writes back to the FIRST (DestFirstOperand, the PUTBI
            // shape). BY/H share through ORT; 000072B (no ORT) is the F twin,
            // 000073B the D fetch - unmapped.
            SingleByte[0x53] = new MapRow(0x039, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                               // W ADD2 (123B) -> 071B
            // BY/H ADD2 (176027B/176124B per the functional variant table)
            // share the SAME 071B entry - the width rides ORT. H executed
            // in-swapper (milestone 15: 76133's `h add2 b.40,r1` at
            // 1000076575, the fn-5 completion path).
            TwoByte[0x017] = new MapRow(0x039, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                               // BY ADD2 (176027B) -> 071B
            TwoByte[0x054] = new MapRow(0x039, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                               // H ADD2 (176124B) -> 071B

            // ---------------------------------------------------------------
            // Milestone 17 - the REST of the 000071B-000134B map hole, carved
            // entry by entry (the "~40 entries of paired int/F/D starters"
            // block of the map doc's section 9.2). The region is the ch.11
            // two-/three-operand arithmetic catalog IN MANUAL ORDER (11.5
            // ADD2 ... 11.16 UDIV), one {int, F, D} triple per family; every
            // opcode below is byte-verified against the functional
            // Instructionset.Init.cs variant tables and the ND-05.009.4
            // opcode tables (11.5-11.16):
            //
            //   ADD2 071B/072B/073B (int-ORT / F / D) - milestone 15 rows
            //     above; F = 000072B `ALU,BDIR D,AM#20 ORB JMP 1152B` ->
            //     collect 001110B (EX,SUM "F,NAND"), D = 000073B (the
            //     DoublePair fetch idiom, conts 001154B-001161B -> 001106B).
            //   SUB2 074B/075B/076B: conts 001162B `ALU,A-B-1 CRY,ONE
            //     A,AM#20 ORB ORD ORMEM MEM,WR ... PASSAA AA,EA1` (the ADD2
            //     write-back-to-op1 shape with the subtract ALU), F 001164B
            //     EX,DIFF ("F,NOR"), D 001166B-001173B.
            //   MUL2 077B/100B/101B: conts 001174B EX,MUL ("F,ANDCA") ->
            //     the 001100B int collect, F 001176B -> 001110B, D 001200B-
            //     001205B.
            //   DIV2 102B-106B: the SIGNED divide with dest = op1. The int
            //     triple 102B/103B/104B = BY/H/W by the DZ-clamp widths
            //     (001226B BM#7 / 001230B BM#17 / 001232B LARG 77777,177777)
            //     - the same width evidence as DIV3's 001244B/001246B/001250B
            //     - with the EX,CTF DOUBLE signed staging (`D,AD#20 ORB ORT`
            //     entries), divide sub 001236B-001241B, convert-back 001242B
            //     (EX,CTI) and the ORMEM write-back at AA,EA1 (001234B/
            //     001235B - op1 is the destination). F DIV2 = 000105B (cont
            //     001265B ARMULA single -> the 001270B EA1 write), D DIV2 =
            //     000106B (cont 001307B+, the D pair staging + the 001316B/
            //     001317B 8-byte write-back).
            //   (107B-124B = ADD3/SUB3/MUL3/DIV3 - milestones 13/14 above.)
            //   MUL4 125B/126B/127B (ch.11.13 `tn MUL4 <a>,<b>,<c>`: a*b ->
            //     c, OVERFLOW part -> Rn; opcodes BY 176040B+/H 176044B+/W
            //     176050B+ + Rn): explicit-TYP entries (TYP,BY/TYP,HW/W),
            //     bodies 001335B+/001341B+/001345B+: product via EX,MUL
            //     ("F,ANDCA"; W collects the 64-bit pair through AD#23/
            //     AD#22), low part -> op3 (ORD + plain MEM,WR at AA,EA2,
            //     001336B/001342B/001347B), overflow part (BY/H via the
            //     EXFUNC=12 shift -8/-16: 001337B/001343B) -> Rn (the LAST
            //     ORD word 001340B/001344B/001350B - the UDIV two-ORD
            //     RegisterFieldDest shape).
            //   DIV4 130B/131B/132B (ch.11.14 `tn DIV4 <a>,<b>,<c>`: a/b ->
            //     c SIGNED, REMAINDER -> Rn; opcodes BY 176054B+/H 176060B+/
            //     W 176174B+ + Rn): ORT entries stashing op1 -> AM#30,
            //     conts 001351B/001353B/001355B stash op2 -> AM#31 and call
            //     the signed convert/divide sub 001364B-001371B; DZ clamps
            //     001352B BM#7 / 001354B BM#17 / 001356B BM#37 (the width
            //     evidence), quotient EX,CTI -> AM#23 (001372B), quotient ->
            //     op3 (001373B ORD + ORMEM at AA,EA2), remainder = op1 -
            //     op2*q via EX,MUL (001374B) + `ALU,A-B-1 ... ORD JMPMAP`
            //     (001375B) -> Rn - EXACTLY the UDIV remainder tail shape
            //     (001417B/001420B) with signed staging.
            //   UMUL 133B (ch.11.15, W-only, opcodes 176200B+ + Rn): cont
            //     001376B/001377B = the MUL4-W pair collect through AD#23/
            //     AD#22 but with EX,UMUL ("F,XOR" = EXFUNC 31B, the UNSIGNED
            //     multiply), low -> op3 (001400B), overflow -> Rn (001401B).
            //   UDIV 134B - milestone 13 above. Hole CLOSED: every entry
            //   000063B-000134B now has a named instruction.
            // ---------------------------------------------------------------
            TwoByte[0x056] = new MapRow(0x03A, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                               // F ADD2 (176126B) -> 072B
            TwoByte[0x057] = new MapRow(0x03B, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.DestFirstOperand | RowFlags.DoublePair);         // D ADD2 (176127B) -> 073B
            TwoByte[0x058] = new MapRow(0x03C, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                               // BY SUB2 (176130B) -> 074B
            TwoByte[0x059] = new MapRow(0x03C, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                               // H SUB2  (176131B) -> 074B
            SingleByte[0xE0] = new MapRow(0x03C, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                               // W SUB2  (340B) -> 074B
            TwoByte[0x05B] = new MapRow(0x03D, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                               // F SUB2  (176133B) -> 075B
            TwoByte[0x05C] = new MapRow(0x03E, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.DestFirstOperand | RowFlags.DoublePair);         // D SUB2  (176134B) -> 076B
            TwoByte[0x05D] = new MapRow(0x03F, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                               // BY MUL2 (176135B) -> 077B
            TwoByte[0x05E] = new MapRow(0x03F, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                               // H MUL2  (176136B) -> 077B
            TwoByte[0x05F] = new MapRow(0x03F, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                               // W MUL2  (176137B) -> 077B
            TwoByte[0x060] = new MapRow(0x040, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                               // F MUL2  (176140B) -> 100B
            TwoByte[0x061] = new MapRow(0x041, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.DestFirstOperand | RowFlags.DoublePair);         // D MUL2  (176141B) -> 101B
            TwoByte[0x062] = new MapRow(0x042, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                               // BY DIV2 (176142B) -> 102B
            TwoByte[0x063] = new MapRow(0x043, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                               // H DIV2  (176143B) -> 103B
            TwoByte[0x064] = new MapRow(0x044, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                               // W DIV2  (176144B) -> 104B
            TwoByte[0x065] = new MapRow(0x045, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                               // F DIV2  (176145B) -> 105B
            TwoByte[0x066] = new MapRow(0x046, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.DestFirstOperand | RowFlags.DoublePair);         // D DIV2  (176146B) -> 106B
            AddRange(TwoByte, 0x020, 0x023, new MapRow(0x055, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true,
                false, false, true, 3, RowFlags.RegisterFieldDest));                             // BYn MUL4 (176040B) -> 125B
            AddRange(TwoByte, 0x024, 0x027, new MapRow(0x056, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, true,
                false, false, true, 3, RowFlags.RegisterFieldDest));                             // Hn MUL4  (176044B) -> 126B
            AddRange(TwoByte, 0x028, 0x02B, new MapRow(0x057, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true,
                false, false, true, 3, RowFlags.RegisterFieldDest));                             // Wn MUL4  (176050B) -> 127B
            AddRange(TwoByte, 0x02C, 0x02F, new MapRow(0x058, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true,
                false, false, true, 3, RowFlags.RegisterFieldDest));                             // BYn DIV4 (176054B) -> 130B
            AddRange(TwoByte, 0x030, 0x033, new MapRow(0x059, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, true,
                false, false, true, 3, RowFlags.RegisterFieldDest));                             // Hn DIV4  (176060B) -> 131B
            AddRange(TwoByte, 0x07C, 0x07F, new MapRow(0x05A, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true,
                false, false, true, 3, RowFlags.RegisterFieldDest));                             // Wn DIV4  (176174B) -> 132B
            AddRange(TwoByte, 0x080, 0x083, new MapRow(0x05B, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true,
                false, false, true, 3, RowFlags.RegisterFieldDest));                             // Wn UMUL  (176200B) -> 133B

            // JUMPG (264B, ND-05.009.4 12.4 "jump general"): entry 000267B
            // `ALU,BDIR D,DP ORB` - the operand VALUE becomes the new program
            // address; tail 002217B/002220B/002221B = PRF,CLEAR / PRF,START /
            // JMPMAP PRF,EOP (the canonical restart-at-DP exit). The swapper's
            // 29-way dispatch (`jumpg <table>+` at 0x08008366).
            SingleByte[0xB4] = new MapRow(0x0B7, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false);   // jumpg (264B) -> 267B

            // PUTBI (176724B-176737B = BY/H/W x R1-4, ch.10.28 "put bit"):
            // entry triple 000214B-000216B (`A,BM#3/4/5 D,AM#30` = the per-type
            // max bit number), continuation 001467B: field operand -> AM#20,
            // bit number -> D,BMR (byte, 001511B), range check vs AM#30
            // (001512B), register bit 0 -> condition (001470B/001473B),
            // conditional insert 001474B `C,ALU ANDCB/F,OR A,BMR B,AM#20 ORD
            // ORMEM MEM,WR PASSAA AA,EA1`. DestFirstOperand: the WRITE goes to
            // the FIELD operand (op 0).
            AddRange(TwoByte, 0x1D4, 0x1D7, new MapRow(0x08C, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true,
                false, false, true, 2, RowFlags.DestFirstOperand));                               // BYn PUTBI (176724B) -> 214B
            AddRange(TwoByte, 0x1D8, 0x1DB, new MapRow(0x08D, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, true,
                false, false, true, 2, RowFlags.DestFirstOperand));                               // Hn PUTBI  (176730B) -> 215B
            AddRange(TwoByte, 0x1DC, 0x1DF, new MapRow(0x08E, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true,
                false, false, true, 2, RowFlags.DestFirstOperand));                               // Wn PUTBI  (176734B) -> 216B

            // ── Milestone 12: CLEBI memory forms (177175B-177177B = BY/H/W,
            // ND-05.009.4 10.29 "clear bit") -> the 000211B-000213B triple
            // (continuation 001503B; map doc section 6.3 resolved the four
            // triples: GETBI=001461B / SETBI=001475B / CLEBI=001503B /
            // PUTBI=001467B). Body: field VALUE -> AM#20 (001503B ORB +
            // PCONT), bit number -> BMR (001511B, BY-typed ORB), range check
            // vs AM#30 = the per-type width constant (001512B, the NEXT+POP /
            // POPRET split), clear = `ALU,ANDCA A,BMR B,AM#20 ORD ORMEM
            // MEM,WR PASSAA AA,EA1` (001510B - ~onehot AND value written back
            // to the FIELD operand: the PUTBI DestFirstOperand shape). The
            // fn-3 worker clears Table-C state bits with it (PSEG 1000061040
            // `w clebi r.4,$34`). ──
            // ── P5 (2026-08-19): the SETBI memory forms (177200B-177202B =
            // BY/H/W, ch.10.27 "set bit") - the fifth wall SINTRAN's swapper
            // walked into, at program address 1 54575B. Their entry triple sits
            // IMMEDIATELY BEFORE CLEBI's and has the identical shape: a
            // one-hot WIDTH constant into AM#30 and a jump to the family body,
            //   000206/ A,BM#3 D,AM#30 JMP 1475,0     (8  = BY bit range)
            //   000207/ A,BM#4 D,AM#30 JMP 1475,0     (16 = H)
            //   000210/ A,BM#5 D,AM#30 JMP 1475,0     (32 = W)
            // against CLEBI's 000211B/000212B/000213B -> 1503. 001475B is the
            // SETBI body of the four-triple resolution in map doc section 6.3,
            // and it differs from CLEBI's only in the ALU function (OR the
            // one-hot in rather than AND its complement out). Same operand
            // shape as CLEBI: field operand first and it is the destination
            // (DestFirstOperand), bit number second.
            TwoByte[0x280] = new MapRow(0x086, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                                // BY SETBI (177200B) -> 206B
            TwoByte[0x281] = new MapRow(0x087, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                                // H SETBI  (177201B) -> 207B
            TwoByte[0x282] = new MapRow(0x088, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                                // W SETBI  (177202B) -> 210B

            TwoByte[0x27D] = new MapRow(0x089, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                                // BY CLEBI (177175B) -> 211B
            TwoByte[0x27E] = new MapRow(0x08A, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                                // H CLEBI  (177176B) -> 212B
            TwoByte[0x27F] = new MapRow(0x08B, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                                // W CLEBI  (177177B) -> 213B

            // WCONV (convert to W, ch.10.24; the 000374B-000431B conversion
            // grid = six source-type rows of five dest entries). BY->W 000403B
            // (`ALU,BDIR BYTW` sign-extend), H->W 000410B (`HWTW`) - dest =
            // operand 2 via the continuations 002702B/002711B (ORD register /
            // 4-byte write at AA,EA2 memory). F->W (000423B) maps too so it
            // SURFACES at its real entry. BI->W and D->W stay unmapped
            // (bit/8-byte operand paths).
            //
            // CORRECTED 2026-08-22 (found by DispatchMapStaticTests): this
            // comment used to say 000423B carries "EX,CTF EXFUNC=5". It does
            // not - the word is
            //   000423  ALU,A-1 A,A#0/A,AM#0 ORB JMP ADDR=002736 PRF,PCONT
            //           W,PMEM SINGLE EX,CTI
            // EX,CTI = convert to INTEGER, which is what F->W must do; CTF
            // (convert to float) is what the ->F and ->D cells of every
            // subblock carry (000404B/000405B, 000411B/000412B, 000416B/
            // 000417B). The entry PICK was right; the cited evidence was wrong.
            //
            // Also note 000423B carries NO TYP field (= TYP,W) while its
            // source is F, unlike 000420B/000424B in the same subblock which
            // do state TYP,F. That is legal, not a defect: W and F are both
            // 32-bit with the same post-index scale, so the delivery is
            // identical either way. The row keeps TypF to match its siblings
            // (BY WCONV -> TypBy, H WCONV -> TypHw), which is the source type.
            TwoByte[0x14B] = new MapRow(0x103, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 2, RowFlags.None);                                            // BY WCONV (176513B) -> 403B
            TwoByte[0x150] = new MapRow(0x108, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, true, 2, RowFlags.None);                                            // H WCONV  (176520B) -> 410B
            TwoByte[0x15B] = new MapRow(0x113, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.None);                                            // F WCONV  (176533B) -> 423B

            // ── The W-source ->F and ->D cells of the SAME conversion grid
            // (2026-08-23). cpu-stat executes 176527B at PSEG 0x0800410C and
            // the row was Unmapped, so the decode fell into the illegal entry
            // 453B and SINTRAN printed "illegal instruction code in procedure
            // CPU_STAT". That was the FIRST failure past the monitor-call ISE
            // fix - not a regression from it; the same illegal fires at the
            // same tick (4273227) with and without that change.
            //
            // The entry is arithmetic, not a guess: across all four cells of
            // this grid that were already mapped the opcode-to-entry distance
            // is a CONSTANT 176110B -
            //   BY HCONV 176512B - 402B = 176110B
            //   BY WCONV 176513B - 403B = 176110B
            //   H  WCONV 176520B - 410B = 176110B
            //   F  WCONV 176533B - 423B = 176110B
            // so 176527B - 176110B = 000417B, and 176526B -> 000416B. The
            // grid LAYOUT is proven from the listing (see the HCONV comment
            // above): the W subblock is 000413B-000417B with destinations
            // BI, BY, H, F, D, which puts 416B at ->F and 417B at ->D. The
            // microwords agree exactly with that reading:
            //   000416  ALU,A-1 ORB JMP ADDR=002771 PRF,PCONT W,PMEM SINGLE EX,CTF
            //   000417  ALU,A-1 ORB JMP ADDR=002772 PRF,PCONT W,PMEM DOUBLE EX,CTF
            // SINGLE/DOUBLE is the only difference, matching ->F / ->D, and
            // they are the exact twins of the already-mapped F WCONV 000423B
            // (same word shape, EX,CTI instead of EX,CTF because that one
            // converts the other way). EX,CTF DOUBLE is already implemented
            // (FloatConverter.FromInteger), so no new execution support is needed.
            //
            // Row TYP is the SOURCE type (TypW) and dest = operand 2, exactly
            // like every other cell of the grid.
            // ONLY the cell that was MEASURED goes in. 176526B (W FCONV ->
            // 000416B) is this one's twin and derives the same two ways, but
            // NOTHING exercises it, so it stays out - an unexercised row is a
            // guess wearing a derivation, and DOM/PSEG code does not run on
            // this lane anyway (it runs on the functional CpuND500).
            TwoByte[0x157] = new MapRow(0x10F, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, true, 2, RowFlags.None);                                            // W DCONV  (176527B) -> 417B

            // ── Milestone 21: HCONV (convert to H) - the BY->H cell of the same
            // conversion grid. The grid's LAYOUT is now PROVEN from the listing
            // (CONT-STORE-10611.LISTING.TXT lines 259-291 = entries 000401B-
            // 000441B): five SOURCE-type subblocks of five entries each, the
            // destinations inside a subblock running in the canonical type order
            // BI, BY, H, W, F, D with the SOURCE type removed.
            //
            //   src BY  000401B(->BI, COND,DATOP) 000402B(->H) 000403B(->W, BYTW)
            //           000404B(->F, EX,CTF)      000405B(->D, EX,CTF DOUBLE)
            //   src H   000406B(->BI) 000407B(->BY) 000410B(->W, HWTW)
            //           000411B(->F)  000412B(->D)
            //   src W   000413B-000417B, src F 000420B-000424B, src D 000425B-000431B
            //
            // Two independent anchors fix the layout: the already-mapped
            // BY WCONV = 000403B (`ALU,BDIR BYTW`) is the 3rd cell of the BY
            // subblock and H WCONV = 000410B (`HWTW`) the 3rd of the H subblock,
            // and the opcode side agrees - instructions.json numbers each
            // mnemonic's variants by the SOURCE type in the same canonical order
            // minus the destination, so hconv variant 1 (176512B / 0xFD4A) is
            // BY -> H. The entry word is the exact twin of BY WCONV's:
            //
            //   000402B `ALU,BDIR BSEL=4 D,AM#20 ORB TYP,BY JMP PRF,PCONT SLOW2
            //            W,PMEM 2701,0`
            //   000403B `ALU,BDIR BYTW    D,AM#20 ORB TYP,BY JMP PRF,PCONT SLOW2
            //            W,PMEM 2702,0`
            //
            // - the same "read the source as a BYTE, park it in AM#20" shape with
            // a different B-mux sign-extension code (BSEL=4 = byte->halfword,
            // where BYTW is byte->word and HWTW halfword->word; the extension
            // codes live in the B-select field per the format chart bits
            // 119-118). Its continuation 002701B is likewise 002702B with the
            // width changed:
            //
            //   002701B `ALU,ADIR A,AM#20 ORD TYP,HW MEM,RD1 MEMWR=1 MEMNBY=1
            //            JMPMAP PRF,EOP W,MEM ST,SAVA PASSAA AA,EA2`   (2 bytes)
            //   002702B `ALU,ADIR A,AM#20 ORD     MEM,RD1 MEMWR=1 MEMNBY=3
            //            JMPMAP PRF,EOP W,MEM ST,SAVA PASSAA AA,EA2`   (4 bytes)
            //
            // Row TYP is the SOURCE type (TypBy) exactly like BY WCONV - the
            // entry word's own TYP,BY governs the ORB read; the destination
            // width comes from the continuation's TYP,HW/MEMNBY, not from the
            // row. Dest = operand 2 (OperandDest, 2 operands).
            //
            // Why now: the real SINTRAN swapper executes `BY hconv` at PSEG
            // offset 0x7F88 (bytes FD 4A ...) - a plain coverage hole in the
            // reconstruction, nothing to do with the MMS.
            // Oracle: SwapperFamilyOracleTests.Oracle_Hconv_ByToHalfword,
            // 7 match / 0 diverge (register, memory and constant sources; the
            // negative-byte cases are the tripwire - with the BYTH extension
            // suppressed the same test reports 3 diverges).
            TwoByte[0x14A] = new MapRow(0x102, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 2, RowFlags.None);                                            // BY HCONV (176512B) -> 402B

            // RIOM (177166B, H-only, 3 operands - "read input/output memory",
            // the swapper's ND-100 message intake): entry 000363B (S1 bit 1
            // privilege gate), body 005416B-005425B: op1 VALUE = the ND-100
            // WORD address -> AL#20 -> MAR (007540B, unshifted - the
            // word-vs-byte question is PINNED: no A+A doubling anywhere on the
            // path), op2's EA (B,EA1 at 005417B) = the ND-500 destination, op3
            // VALUE -> LC, then the TAG-6 DMA loop (007544B per halfword, MAR
            // auto-increment) writing halfwords at the EA1-relative cursor.
            // RowFlags.IoWordOperands (milestone 11): ops 1+3 are WORD-typed
            // per the manual's own format line (§16.23 - /W on the ND-100
            // address, plain word count); the swapper's per-fn count table at
            // 0x0802403C (29 words, fn*4 indexing) is the byte-fact anchor -
            // H-scaled indexing put fn 22B's count read at 0x24060 = 0.
            TwoByte[0x276] = new MapRow(0x0F3, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, false, 3, RowFlags.IoWordOperands);                                 // H RIOM (177166B) -> 363B

            // The privileged system batch (all 0-operand). PCTSB/DCTSB
            // (177434B/177435B -> 000364B/000365B): S1-bit-1 gate, PROCC := 0,
            // BM#4 (= 20B) -> ICINHLU/DCINHLU (the MCNTR bit-4 TSB clear), the
            // 010312B cache sweep (literals 140317B/147700B), scratch clear,
            // PROCC reload, full prefetch restart via 007530B -> 002220B.
            // DCC/PCC (177425B/177424B -> 000346B/000345B): D,DCLCACH/ICLCACH
            // literal 17B + DSTS1/ISTS1 poll - NOT privilege-gated (note!).
            // DMON/PMON/DMOF/PMOF (177426B-177431B -> 000347B/000350B/000351B/
            // 000352B): set/clear AL#17 bit 23B (data) / 33B (program) monitor
            // enable + cache sweep + pipe restart.
            TwoByte[0x31C] = new MapRow(0x0F4, MapGrade.SemanticVerified, OperandShape.None, TypW, false);    // pctsb (177434B) -> 364B
            TwoByte[0x31D] = new MapRow(0x0F5, MapGrade.SemanticVerified, OperandShape.None, TypW, false);    // dctsb (177435B) -> 365B
            TwoByte[0x314] = new MapRow(0x0E5, MapGrade.SemanticVerified, OperandShape.None, TypW, false);    // pcc   (177424B) -> 345B
            TwoByte[0x315] = new MapRow(0x0E6, MapGrade.SemanticVerified, OperandShape.None, TypW, false);    // dcc   (177425B) -> 346B
            TwoByte[0x316] = new MapRow(0x0E7, MapGrade.SemanticVerified, OperandShape.None, TypW, false);    // dmon  (177426B) -> 347B
            TwoByte[0x317] = new MapRow(0x0E8, MapGrade.SemanticVerified, OperandShape.None, TypW, false);    // pmon  (177427B) -> 350B
            TwoByte[0x318] = new MapRow(0x0E9, MapGrade.SemanticVerified, OperandShape.None, TypW, false);    // dmof  (177430B) -> 351B
            TwoByte[0x319] = new MapRow(0x0EA, MapGrade.SemanticVerified, OperandShape.None, TypW, false);    // pmof  (177431B) -> 352B

            // ---------------------------------------------------------------
            // Milestone 12 - the WIP/PGU page-op family (the swapper's page
            // bookkeeping; fn 3's zpgu/zwip gap). The entry block 000353B-
            // 000362B (between the monitor ops and RIOM) is EIGHT privilege-
            // gated entries (`ALU,AND A,XD,S1 B,BM#1 COND,MZRO JMP SET SLOW2
            // <body>` - S1 bit 1 clear -> the 005227B S2-bit-1 REP trap).
            // The bodies pair up as PGU/WIP twins differing ONLY in the SARG
            // literal 0 vs 200B - the PROCC bit-7 SWIP table selector of
            // ND-30.013.02 §3.17.8.4/§3.17.8.8 ("If 1, WIP is selected"):
            //   010572/010574 (lit 0/200B): operand -> AM#21, selector ->
            //     I/DPROCC (sub 010570), AM#21 := EX,SHL(bitno, 13B=11) = the
            //     page's physical BYTE address, present via sub 010562
            //     (DP := addr, MMOD bit 5, AD,ILC PASSAA), read IMSTS|DMSTS
            //     (010601/010602) and extract BM#3 (PGU, arm 010604) or BM#4
            //     (WIP, 010603) -> the C,ALU word 010605 delivers 0 or
            //     0+carry=1 through ORD. = the BIT reads RPGU-BI/RWIP-BI.
            //   010614/010616: same but EX,SHL by 17B=15 (group -> byte
            //     address) and the MCNTR bit-9 broadside strobes (010622 D,
            //     010627 I); collect 010623 `IWIPGU OR AM#22 -> ORD` = the
            //     GROUP reads RPGU-H/RWIP-H ("logical OR of the two tables",
            //     ND-05.009.4 §16.20).
            //   010631/010633: BMR := bitno AND 17B, broadside read-modify-
            //     write `ANDCB B,BMR` on BOTH channels' buffers (010642/
            //     010643) = ZPGU/ZWIP ("clear the specified bit in both
            //     tables", §16.18/16.21).
            //   010644/010646: no operand; loop 010651-010656 presents
            //     -100000B+k*100000B (the 32-bit wrap makes the first
            //     iteration group 0) and zero-fills both buffers until byte
            //     address bit 25 (32 MB = the 16 Kbit table) = CPGU/CWIP.
            // Entry assignment: PGU ops in manual order at 000353B-000356B,
            // WIP twins at 000357B-000362B - consistent with per-family
            // linearity (opcodes 177210/177214/177220/177432 then 177224/
            // 177230/177234/177433) and PROVEN by the lit-0/lit-200B twin
            // structure. Operands are /W per ND-05.009.4 §16.16-16.22 format
            // lines (rows carry TypW; no ORT word exists in the bodies).
            // ---------------------------------------------------------------
            AddRange(TwoByte, 0x288, 0x28B, new MapRow(0x0EB, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true));  // BIn RPGU (177210B) -> 353B
            AddRange(TwoByte, 0x28C, 0x28F, new MapRow(0x0EC, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true)); // Hn RPGU  (177214B) -> 354B
            TwoByte[0x290] = new MapRow(0x0ED, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false);                 // BI ZPGU  (177220B) -> 355B
            TwoByte[0x31A] = new MapRow(0x0EE, MapGrade.SemanticVerified, OperandShape.None, TypW, false);                           // CPGU     (177432B) -> 356B
            AddRange(TwoByte, 0x294, 0x297, new MapRow(0x0EF, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true));  // BIn RWIP (177224B) -> 357B
            AddRange(TwoByte, 0x298, 0x29B, new MapRow(0x0F0, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true));  // Hn RWIP  (177230B) -> 360B
            TwoByte[0x29C] = new MapRow(0x0F1, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false);                 // BI ZWIP  (177234B) -> 361B
            TwoByte[0x31B] = new MapRow(0x0F2, MapGrade.SemanticVerified, OperandShape.None, TypW, false);                           // CWIP     (177433B) -> 362B

            // SMOVE (176546B-176553B, string move; the 000665B-000730B string
            // block's 8-byte descriptor-fetch entries). CLOSED milestone 11:
            // all 168 golden vectors match. NOTE the rows' OR type is TypW for
            // EVERY variant: the string operands are 8-byte DESCRIPTORS and the
            // operand VALUE the entries ORB is the 32-bit element COUNT (entry
            // 000665B+ `ALU,BDIR ... ORB MEM,RD1 ... AA,EA1 4` reads count +
            // base). The ELEMENT type never travels through the OR logic - the
            // string bodies contain no ORT word at all; each variant's body
            // bakes its width in (BI 1/8IX+BMR bit engine at 004743B+, BY
            // plain-IX, H 2IX, W/F 4IX, D 8IX).
            TwoByte[0x166] = new MapRow(0x1B5, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, false, 2, RowFlags.None);                                           // BI SMOVE (176546B) -> 665B
            TwoByte[0x167] = new MapRow(0x1B6, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, false, 2, RowFlags.None);                                           // BY SMOVE (176547B) -> 666B
            TwoByte[0x168] = new MapRow(0x1B7, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, false, 2, RowFlags.None);                                           // H SMOVE  (176550B) -> 667B
            TwoByte[0x169] = new MapRow(0x1B8, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, false, 2, RowFlags.None);                                           // W SMOVE  (176551B) -> 670B
            // ── Milestone 11: F/D SMOVE. The string block has only ONE 4-byte-
            // stride body (003507B, AB,4IX) - F elements are 4 bytes like W, so
            // F SMOVE SHARES the W entry 000670B; the 8-byte-stride body
            // (003532B, AB,8IX at 003536B/003537B) is D SMOVE's own entry
            // 000671B. INFERRED from the stride grid (BI=1/8IX, BY=IX, H=2IX,
            // W=4IX, D=8IX), sweep-confirmed against the functional F/D golden
            // vectors (48 of the old "SMOVE OPEN" rows). ──
            TwoByte[0x16A] = new MapRow(0x1B8, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, false, 2, RowFlags.None);                                           // F SMOVE  (176552B) -> 670B (shared 4-byte body)
            TwoByte[0x16B] = new MapRow(0x1B9, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, false, 2, RowFlags.None);                                           // D SMOVE  (176553B) -> 671B (8IX body 003532B)

            // ---------------------------------------------------------------
            // Milestone 8 - the LADDR/RLADDR/BLADDR "load address" family
            // (ND-05.009.4 9.x; swapper-hot: laddr 350 uses, rladdr 233).
            // CARVED entries 000442B-000450B, all the same shape:
            //   `ALU,ADIR A,XD,DLADDR D,AM#20 COND,DATOP SET JMP <tail>` -
            // the operand's EFFECTIVE ADDRESS is read back from the DMM's
            // presented-logical-address latch DLADDR (the prefetch's decode-time
            // operand presentation put it there), then the tail pair
            // (`C,SEQ NEXT F,JMP 5225` + `A,AM#20 <dest> JMPMAP PRF,EOP
            // ST,SAVA`) stores it - via ORD at 002775B (entry 000442B, the
            // register-coded FE2x block), or into the EXPLICIT destinations
            // X#0/X#1/X#2/X#3 (002777B/003001B/003003B/003005B - entries
            // 000443B-000446B = the W/F laddr opcodes 176474B-176477B), R
            // (003007B - entry 000447B = RLADDR) or B (003011B - entry
            // 000450B = BLADDR). A non-memory operand takes the DATOP false
            // arm 005225B (S2 bit 2 -> the trap sorter) - matching the
            // functional family's address-only semantics; ST,SAVA gives
            // Z/S from the address with C=O=0 (the word is W-typed, no ORT).
            // The D-typed variants (laddr 177054B+, rladdr 176262B, bladdr
            // 176470B) stay UNMAPPED: the operand post-index scale is 8 and
            // the decode model has no D stride yet - deferred honestly.
            // BI variants are FamilyInferred (post-indexed BI stride
            // unverified); BY/H/W rows are OracleVerified by
            // MapHoleFamilyOracleTests (2026-08-11).
            // ---------------------------------------------------------------
            AddRange(TwoByte, 0x220, 0x223, new MapRow(0x122, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true));   // BIn LADDR (177040B) -> 442B
            AddRange(TwoByte, 0x224, 0x227, new MapRow(0x122, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypBy, true));   // BYn LADDR (177044B) -> 442B
            AddRange(TwoByte, 0x228, 0x22B, new MapRow(0x122, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypHw, true));   // Hn LADDR  (177050B) -> 442B
            TwoByte[0x13C] = new MapRow(0x123, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypW, false);                   // W1 LADDR (176474B) -> 443B (explicit X#0)
            TwoByte[0x13D] = new MapRow(0x124, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypW, false);                   // W2 LADDR (176475B) -> 444B (X#1)
            TwoByte[0x13E] = new MapRow(0x125, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypW, false);                   // W3 LADDR (176476B) -> 445B (X#2)
            TwoByte[0x13F] = new MapRow(0x126, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypW, false);                   // W4 LADDR (176477B) -> 446B (X#3)
            TwoByte[0x055] = new MapRow(0x127, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false);                  // BI RLADDR (176125B) -> 447B
            TwoByte[0x05A] = new MapRow(0x127, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypBy, false);                  // BY RLADDR (176132B) -> 447B
            TwoByte[0x0B1] = new MapRow(0x127, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypHw, false);                  // H RLADDR  (176261B) -> 447B
            SingleByte[0xBE] = new MapRow(0x127, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypW, false);                 // W/F RLADDR (276B) -> 447B
            TwoByte[0x0B3] = new MapRow(0x128, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false);                  // BI BLADDR (176263B) -> 450B
            TwoByte[0x0BC] = new MapRow(0x128, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypBy, false);                  // BY BLADDR (176274B) -> 450B
            TwoByte[0x137] = new MapRow(0x128, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypHw, false);                  // H BLADDR  (176467B) -> 450B
            TwoByte[0x163] = new MapRow(0x128, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypW, false);                   // W/F BLADDR (176543B) -> 450B

            // ---------------------------------------------------------------
            // Milestone 13 - the GETBF/PUTBF bit-field family (ND-05.009.4
            // ch.10.26/10.27) and UDIV (ch.11.16) - the swapper's per-page
            // release loop (fn 3 worker 1000060473 + leaf 1000023641).
            //
            // GETBF `tn GETBF <field>,<position>,<size>` -> Rn := the field.
            // Entry triple 000217B/000220B/000221B = BY/H/W by the element
            // width constant (`ALU,ADIR A,BM#3/4/5 D,AL#20 JMP 1514B` - 8/16/
            // 32 bits), shared continuation 001514B: field value -> AM#20
            // (ORB), sub 001517B clears the S1 bit-20B trap condition and
            // calls the argument collector 001537B (position -> AM#21,
            // size -> AM#22, both TYP,BY; validity checks - position sign,
            // size sign, size zero, position+size vs the element width - each
            // POP-jump (SEQ 305B) to 001547B on failure, unwinding to the
            // OUTER return 001515B; the mask 2^size - 1 builds in AM#32 via
            // the BMR one-hot + default-ALU A-1 idiom 001544B-001546B), then
            // SHC := 0 - position (001520B), SHCFR EX,SHL shifts the field
            // down (001521B), AM#31 := shifted AND mask (001522B ST,SAVA),
            // sub 001550B rewrites the S flag from the FIELD's top bit
            // (AM#23 = size for GETBF), delivery `A,AM#31 ORD ORT JMPMAP`
            // (001523B). The INVALID unwind delivers 0 with Z (001516B) and
            // sets the S1 bit-20B trap condition via the 005224B tail.
            //
            // PUTBF `tn PUTBF <field>,<position>,<size>` -> field := Rn.
            // Entry triple 000222B/000223B/000224B -> continuation 001524B:
            // old field value -> AM#20 (ORB), the same collector via 001527B,
            // SHC := position (001530B), AM#34 := old AND NOT (mask << pos)
            // (001531B/001532B), AM#33 := Rn AND mask (001533B ORA ST,SAVA),
            // AM#31 := AM#34 OR (AM#33 << pos) (001534B/001535B), S from bit
            // position+size-1 (sub 001550B; AM#23 = pos+size here), write
            // back to the FIELD operand (001536B ORD + OR'ed MEM,WR - the
            // PUTBI DestFirstOperand shape). The INVALID unwind leaves the
            // field UNTOUCHED (001525B/001526B deliver Rn's value to the
            // status tail only).
            //
            // UDIV `Wn UDIV <a>,<b>,<c>`: c := a / b UNSIGNED, remainder ->
            // Rn. Entry 000134B (`ALU,BDIR D,AM#30 ORB JMP PRF,PCONT 1402B`),
            // body 001402B-001420B: divisor -> AM#31 (ORB), BOTH operands
            // through EX,UCTF DOUBLE into the AD#20/AD#21 pairs (001403B/
            // 001404B - the UNSIGNED converts are what makes this UDIV and
            // not a DIV3 twin), the DOUBLE reciprocal pipeline (001411B
            // ARMULA + MDZ latch, 001412B BRMULP, 001413B APIMULA, 001414B
            // PPIMULP, the shared rounding sub 001421B-001423B), quotient
            // truncated EX,CTI DOUBLE -> AM#23 (001415B), quotient delivered
            // to operand 3 (001416B ORD + plain MEM,WR at AA,EA2 - the
            // OperandDest redirect), remainder = AM#30 - AM#31*AM#23 via
            // EX,MUL (001417B) + `ALU,A-B-1 CRY,ONE ... ORD JMPMAP` (001420B)
            // -> Rn (RowFlags.RegisterFieldDest - see the flag remarks).
            // Divide by zero: quotient := all ones, remainder := 0, S1 bit
            // 14B via 005221B (001407B/001410B); zero dividend: both 0
            // (001405B/001406B).
            //
            // *** MAP-DOC/TICK-MODEL CORRECTION: the milestone-12 note placed
            // UDIV at the 000120B/000122B chains. Those entries are the DIV3
            // family (`tn DIV3 <a>,<b>,<c>` - ch.11.8, SIGNED, no remainder):
            // 000120B-000124B = BY/H/W/F/D by the DZ-clamp widths (001244B
            // BM#7 / 001246B BM#17 / 001250B BM#37) and the F/D float bodies
            // (001272B/001322B), with the SIGNED EX,CTF DOUBLE staging
            // (001243B...). UDIV's UNSIGNED converts + remainder tail live at
            // 000134B - carved milestone 13. ***
            //
            // Opcodes from the functional instruction set (Instructionset.
            // Init.cs; the swapper's own encodings confirm them byte-exact:
            // `w1 getbf` = 375 350 = 0xFDE8, `w2 putbf` = 375 365 = 0xFDF5,
            // `w1 udiv` = 376 110 = 0xFE48, leaf 1000023641): GETBF BY/H/W =
            // 176740B/176744B/176750B + Rn, PUTBF = 176754B/176760B/176764B
            // + Rn, UDIV = 177110B + Rn, DIV3 BY/H/W = 176166B/176167B/
            // 176170B (one code each, no register field).
            // ---------------------------------------------------------------
            AddRange(TwoByte, 0x1E0, 0x1E3, new MapRow(0x08F, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true,
                false, false, false, 3, RowFlags.None));                                          // BYn GETBF (176740B) -> 217B
            AddRange(TwoByte, 0x1E4, 0x1E7, new MapRow(0x090, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, true,
                false, false, false, 3, RowFlags.None));                                          // Hn GETBF  (176744B) -> 220B
            AddRange(TwoByte, 0x1E8, 0x1EB, new MapRow(0x091, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true,
                false, false, false, 3, RowFlags.None));                                          // Wn GETBF  (176750B) -> 221B
            AddRange(TwoByte, 0x1EC, 0x1EF, new MapRow(0x092, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true,
                false, false, true, 3, RowFlags.DestFirstOperand));                               // BYn PUTBF (176754B) -> 222B
            AddRange(TwoByte, 0x1F0, 0x1F3, new MapRow(0x093, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, true,
                false, false, true, 3, RowFlags.DestFirstOperand));                               // Hn PUTBF  (176760B) -> 223B
            AddRange(TwoByte, 0x1F4, 0x1F7, new MapRow(0x094, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true,
                false, false, true, 3, RowFlags.DestFirstOperand));                               // Wn PUTBF  (176764B) -> 224B
            AddRange(TwoByte, 0x248, 0x24B, new MapRow(0x05C, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true,
                false, false, true, 3, RowFlags.RegisterFieldDest));                              // Wn UDIV   (177110B) -> 134B
            TwoByte[0x076] = new MapRow(0x050, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 3, RowFlags.None);                                            // BY DIV3 (176166B) -> 120B
            TwoByte[0x077] = new MapRow(0x051, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, true, 3, RowFlags.None);                                            // H DIV3  (176167B) -> 121B
            TwoByte[0x078] = new MapRow(0x052, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, true, 3, RowFlags.None);                                            // W DIV3  (176170B) -> 122B
            // Milestone 14 - F/D DIV3 (176171B/176172B -> 000123B/000124B),
            // the deferred halves of the family. Word-by-word:
            //   F (entry 000123B `ALU,BDIR D,AM#20 ORB JMP PRF,PCONT 1272B`):
            //   op1 -> AM#20; 001272B ARMULA(AM#20, op2 ORB) + COND,MDZ SET
            //   ("EX,CTF F,XNOR" = the composite print); 001273B BRMULP,
            //   C,SEQ on the LATCHED MDZ -> DZ arm 001276B (C,ALU ORCA max
            //   pattern + MEM,WR + 005221B S1 bit 14B), else SET COND,MZRO
            //   (dividend zero); 001274B APIMUL, latched-MZRO -> zero arm
            //   001275B (FZRO store + EOP), else JMP the classic F collect
            //   001110B (BSEL=700 XRES ORD + plain MEM,WR at PASSAA AA,EA1 +
            //   ST,SAVF K,ZRO). The dest write rides the OperandDest
            //   redirect (the plain EA1 write's home is operand 3).
            //   D (entry 000124B): op1 MOST -> AM#20 + `MEM,RD1 AA+AB
            //   AB,DPARG AA,EA1 4` (op1 least); 001322B op1 LEAST -> AL#20
            //   (the second ORB step - RowFlags.DoublePair); 001323B op2
            //   least via EA1+4 with MV,DTOXBL (the float-bus B-least
            //   latch); 001324B ARMULA DOUBLE (A = AM#20:AL#20 pair, B =
            //   op2-most ORB + XBL latch) + COND,MDZ; 001325B-001327B the
            //   DZ/zero splits + the SA/SP fold; 001330B APIMUL DOUBLE ->
            //   the D collect 001106B/001107B (most at dest, least at
            //   dest+4 through BSEL=704 - the ext result LEAST read);
            //   DZ arm 001333B/001334B (pattern + 005221B), zero arm
            //   001331B/001332B. Both rows TypF - the microcode words carry
            //   TYP,F and fetch the second halves explicitly.
            TwoByte[0x079] = new MapRow(0x053, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 3, RowFlags.None);                                            // F DIV3 (176171B) -> 123B
            TwoByte[0x07A] = new MapRow(0x054, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 3, RowFlags.DoublePair);                                      // D DIV3 (176172B) -> 124B

            // ---------------------------------------------------------------
            // Milestone 14 - ADD3/SUB3/MUL3 (the 3-operand arithmetic family
            // BEFORE div3; opcodes from the functional Instructionset.Init.cs
            // variant tables: add3 = 176147B-176153B (0xFC67-0xFC6B), sub3 =
            // 176154B-176160B, mul3 = 176161B-176165B, each BY/H/W/F/D - the
            // swapper's own `w sub3` = 374 156 = 176156B is the byte anchor,
            // fn-5 sub 1000110101). Entries: the
            // three {int-ORT, F, D} triples 000107B-000117B, in opcode order
            // right before DIV3's 000120B - and the FAMILY IDENTITY is proven
            // by the continuations:
            //   ADD3 000107B -> 001151B `ALU,A+B A,AM#20 ORB` + the 001076B
            //     3-op ORMEM store; F 000110B -> 001153B EX,SUM ("F,NAND") ->
            //     collect 001110B; D 000111B -> 001157B (the DoublePair
            //     staging idiom: op1 least ORB, op2 least via EA1+4
            //     MV,DTOXBL 001160B, DOUBLE F,NAND 001161B -> 001106B).
            //   SUB3 000112B -> 001163B `ALU,A-B-1 CRY,ONE`; F 000113B ->
            //     001165B EX,DIFF ("F,NOR"); D 000114B -> 001171B-001173B.
            //   MUL3 000115B -> 001175B EX,MUL ("F,ANDCA") -> 001100B; F
            //     000116B -> 001177B -> 001110B; D 000117B -> 001203B-001205B.
            // ---------------------------------------------------------------
            TwoByte[0x067] = new MapRow(0x047, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 3, RowFlags.None);                                            // BY ADD3 (176147B) -> 107B
            TwoByte[0x068] = new MapRow(0x047, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, true, 3, RowFlags.None);                                            // H ADD3  (176150B) -> 107B
            TwoByte[0x069] = new MapRow(0x047, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, true, 3, RowFlags.None);                                            // W ADD3  (176151B) -> 107B
            TwoByte[0x06A] = new MapRow(0x048, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 3, RowFlags.None);                                            // F ADD3  (176152B) -> 110B
            TwoByte[0x06B] = new MapRow(0x049, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 3, RowFlags.DoublePair);                                      // D ADD3  (176153B) -> 111B
            TwoByte[0x06C] = new MapRow(0x04A, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 3, RowFlags.None);                                            // BY SUB3 (176154B) -> 112B
            TwoByte[0x06D] = new MapRow(0x04A, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, true, 3, RowFlags.None);                                            // H SUB3  (176155B) -> 112B
            TwoByte[0x06E] = new MapRow(0x04A, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, true, 3, RowFlags.None);                                            // W SUB3  (176156B) -> 112B (the fn-5 anchor)
            TwoByte[0x06F] = new MapRow(0x04B, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 3, RowFlags.None);                                            // F SUB3  (176157B) -> 113B
            TwoByte[0x070] = new MapRow(0x04C, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 3, RowFlags.DoublePair);                                      // D SUB3  (176160B) -> 114B
            TwoByte[0x071] = new MapRow(0x04D, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 3, RowFlags.None);                                            // BY MUL3 (176161B) -> 115B
            TwoByte[0x072] = new MapRow(0x04D, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, true, 3, RowFlags.None);                                            // H MUL3  (176162B) -> 115B
            TwoByte[0x073] = new MapRow(0x04D, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, true, 3, RowFlags.None);                                            // W MUL3  (176163B) -> 115B
            TwoByte[0x074] = new MapRow(0x04E, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 3, RowFlags.None);                                            // F MUL3  (176164B) -> 116B
            TwoByte[0x075] = new MapRow(0x04F, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 3, RowFlags.DoublePair);                                      // D MUL3  (176165B) -> 117B

            // ---------------------------------------------------------------
            // Milestone 14 - MULAD (`Tn MULAD <x>,<y>`: Rn := Rn*x + y,
            // ch.11 "multiply and add"; opcodes per Mulad.cs: BY = 176350B+
            // (0xFCE8+n-1), H = 176354B+, W = 250B-253B (0xA8, the swapper's
            // `w2 mulad` = 251B anchor at 1000110110), F = 176360B+, D =
            // 176364B+). Entries:
            //   000256B (int, ORT): `D,AM#20 ORA ORB ORT COND,MFO SET
            //     EX,MUL XRES JMP 2125B` - product Rn*x -> AM#20, then
            //     002125B C,SEQ on the latched MFO: clean -> 002126B
            //     `ALU,A+B A,AM#20 ORB ORD ORT JMPMAP PRF,EOP` (+ y -> Rn),
            //     overflow -> 002127B (same add + the 005220B O-flag tail).
            //   000257B (F): EX,MUL float -> AM#20, 002130B MFUFO split,
            //     002131B EX,SUM(AM#20, y) -> Rn (002133B/002134B the
            //     under/overflow arms).
            //   000260B (D - milestone 19, the XBL-entry shape): the entry
            //     word reads op1's LEAST half at `AA,EA1 + 4` with MV,DTOXBL
            //     BEFORE any ORB (EA1 = op1's EA at DISPATCH - the
            //     RowFlags.DoubleXbl decode-time latch), JMP 002135B:
            //     `ORA ORB EX,MULA DOUBLE` (printed "F,BDIR" = EXFUNC 32B) -
            //     SA := Rn-pair * op1-pair (op1 most on ORB, least off the
            //     XBL latch) + SET COND,MFUFO; 002136B reads op2's least at
            //     EA1+4 MV,DTOXBL (the 002135B ORB completion advanced EA1
            //     to op2 - no EA1INH on that word) + C,SEQ MFUFO split;
            //     002137B `ORB ORD EX,ASUM DOUBLE XRES` (printed "F,ORCA" =
            //     22B) - Rn-pair := SA + op2-pair, ST,SAVF, JMPMAP PRF,EOP.
            //     Underflow arm 002140B->002141B (0.0 + op2 via AM#5, the
            //     5222B FU tail), overflow 002142B (SA + op2, 5223B FO tail).
            // ---------------------------------------------------------------
            AddRange(SingleByte, 0xA8, 0xAB, new MapRow(0x0AE, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true,
                false, false, false, 2, RowFlags.None));                                          // Wn MULAD (250B+) -> 256B
            AddRange(TwoByte, 0x0E8, 0x0EB, new MapRow(0x0AE, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true,
                false, false, false, 2, RowFlags.None));                                          // BYn MULAD (176350B+ = 0xFCE8, index 0E8) -> 256B
            AddRange(TwoByte, 0x0EC, 0x0EF, new MapRow(0x0AE, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, true,
                false, false, false, 2, RowFlags.None));                                          // Hn MULAD (176354B+) -> 256B
            AddRange(TwoByte, 0x0F0, 0x0F3, new MapRow(0x0AF, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                false, false, false, 2, RowFlags.None));                                          // Fn MULAD (176360B+) -> 257B
            AddRange(TwoByte, 0x0F4, 0x0F7, new MapRow(0x0B0, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                false, false, false, 2, RowFlags.DoubleXbl));                                     // Dn MULAD (176364B+) -> 260B (milestone 19)

            // ---------------------------------------------------------------
            // Milestone 14 - the rest of the fn-5 (MSWIN) minimal-path batch.
            //
            // LOOPI `tn LOOPI <index>,<limit>,<<disp>>` (ch.12, BRANCH class;
            // opcodes per Loopi.cs: BY:B 176336B, H:B 176337B - the swapper's
            // `374 337` sites, printed "w loopi" by the ND110Compile
            // disassembler but H per the functional table - W:B 277B, W:H
            // 341B, BY:H 176436B, H:H 176437B). Entry 000306B (integer, ORT):
            // `ALU,A+B A,BM#0 D,AM#20 ORB` (index+1), 002241B `ALU,A-B-1
            // CRY,ONE A,AM#20 ORB COND,MSORZ SET` (index+1 vs limit, the
            // continue condition), 002254B `PRF,CEOPT JMPNS 2323B` (arm the
            // decoded trailing displacement), 002323B ORMEM write-back of the
            // incremented index (DestFirstOperand) + C,SEQ: continue -> JMP
            // 002325B (the SPAREBIT terminator EOPs with the ARMED branch =
            // loop back), done -> F,POPRET -> 002255B `A,P D,DP -> 2326B` =
            // the item-83 out-of-line exit (re-decode + step over). The F
            // twin 000307B is mapped below (milestone 20); the D twin
            // 000310B below it (milestone 19 - the XBL-entry shape).
            // ---------------------------------------------------------------
            SingleByte[0xBF] = new MapRow(0x0C6, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, true, 2, RowFlags.DestFirstOperand | RowFlags.TrailingDisp1);       // W LOOPI:B (277B) -> 306B
            SingleByte[0xE1] = new MapRow(0x0C6, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, true, 2, RowFlags.DestFirstOperand | RowFlags.TrailingDisp2);       // W LOOPI:H (341B) -> 306B
            TwoByte[0x0DE] = new MapRow(0x0C6, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 2, RowFlags.DestFirstOperand | RowFlags.TrailingDisp1);       // BY LOOPI:B (176336B) -> 306B
            TwoByte[0x0DF] = new MapRow(0x0C6, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, true, 2, RowFlags.DestFirstOperand | RowFlags.TrailingDisp1);       // H LOOPI:B (176337B) -> 306B (the fn-5 sites)
            TwoByte[0x11E] = new MapRow(0x0C6, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 2, RowFlags.DestFirstOperand | RowFlags.TrailingDisp2);       // BY LOOPI:H (176436B) -> 306B
            TwoByte[0x11F] = new MapRow(0x0C6, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, true, 2, RowFlags.DestFirstOperand | RowFlags.TrailingDisp2);       // H LOOPI:H (176437B) -> 306B

            // F LOOPI (milestone 20 - the last LOOPI/LOOPD family member):
            // entry 000307B `A,AM#6 D,AM#20 ORB TYP,F EX,CTF XRES F,NAND
            // 42242B` - the exact F LOOPD shape (000312B below) with the
            // INCREMENT constant A,AM#6 (+1.0) in place of A,-1: AM#20 :=
            // index + 1.0 through EX,SUM (EA1INH keeps EA1 on the index for
            // the write-back). Body 002242B `A,AM#20 ORB TYP,F EX,CTF F,NOR`
            // (EX,DIFF of the new index vs the op2 limit) -> 002243B BSEL=700
            // collect into AM#21 + SET COND,MSORZ (continue while index <=
            // limit - the CEOPT mirror of F LOOPD's COND,MSGN) -> the shared
            // integer-LOOPI tail 002254B `PRF,CEOPT JMPNS 42323B` and the
            // 002323B ORMEM write-back (the TYP,F register redirect milestone
            // 18 built for 002324B) into the item-83 exit. Opcodes per the
            // functional variant table: F:B = 0xFD1C (176434B), F:H = 0xFD21
            // (176441B).
            TwoByte[0x11C] = new MapRow(0x0C7, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.DestFirstOperand | RowFlags.TrailingDisp1);       // F LOOPI:B (176434B) -> 307B
            TwoByte[0x121] = new MapRow(0x0C7, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.DestFirstOperand | RowFlags.TrailingDisp2);       // F LOOPI:H (176441B) -> 307B

            // D LOOPI (milestone 19 - the XBL-entry shape, RowFlags.DoubleXbl):
            // entry 000310B reads the index's LEAST at EA1+4 MV,DTOXBL (EA1INH
            // keeps EA1 = the index EA for the write-back), JMP 002244B:
            // `A,AM#6 D,AD#20 ORB EX,SUM DOUBLE XRES` - AD#20 := index-pair +
            // +1.0 (AM#6 pair, the init constant); 002245B limit least at
            // `AA,EA2 + 4` MV,DTOXBL (EA2 advanced to the limit's EA at the
            // 002244B ORB completion); 002246B `A,AM#20 ORB EX,DIFF DOUBLE`
            // (new index - limit); 002247B BSEL=700 collect -> AM#21 + SET
            // COND,MSORZ (continue while index <= limit - the functional
            // Loopi's float rule); 002250B CSAVE + PRF,CEOPT; write-back tail
            // 002251B/002252B (AM#20 at EA1, AL#20 at EA1+4 - the 8-byte
            // pair; register-mode index rides the two ORD half writes) into
            // the shared 002325B exit skeleton. Opcodes per the functional
            // variant table: D:B = 0xFD1D (176435B), D:H = 0xFD22 (176442B).
            TwoByte[0x11D] = new MapRow(0x0C8, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.DestFirstOperand | RowFlags.TrailingDisp1 | RowFlags.DoubleXbl);  // D LOOPI:B (176435B) -> 310B
            TwoByte[0x122] = new MapRow(0x0C8, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.DestFirstOperand | RowFlags.TrailingDisp2 | RowFlags.DoubleXbl);  // D LOOPI:H (176442B) -> 310B

            // LOOPD `tn LOOPD <index>,<limit>,<disp>` (milestone 15 - the
            // fn-5 completion path's 76133 scan `loopd b.50,b.160`): the
            // integer entry 000311B `ALU,A+B A,AL#37 D,AM#20 ORB ORT` =
            // index + (-1) -> AM#20 (the DECREMENT twin of LOOPI's +BM#0),
            // compare 002256B `ALU,A-B-1 CRY,ONE A,AM#20 D,AM#21 COND,MSGN
            // SET` (continue while index-1 >= limit, signed), arm 002271B
            // `PRF,CEOPF JMPNS 42324B` (the CEOPF mirror of LOOPI's 2254B
            // CEOPT) and the same 2323B-family write-back/POPRET tail into
            // the item-83 exit. Widths share 311B through ORT like LOOPI's
            // 306B. Opcodes 176443B-176445B :B / 176450B-176452B :H
            // (0xFD23-0xFD25 / 0xFD28-0xFD2A). The F twin 000312B is mapped
            // below (milestone 18); the D twin 000313B below it (milestone
            // 19 - the XBL-entry shape).
            TwoByte[0x123] = new MapRow(0x0C9, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 2, RowFlags.DestFirstOperand | RowFlags.TrailingDisp1);       // BY LOOPD:B (176443B) -> 311B
            TwoByte[0x124] = new MapRow(0x0C9, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, true, 2, RowFlags.DestFirstOperand | RowFlags.TrailingDisp1);       // H LOOPD:B (176444B) -> 311B
            TwoByte[0x125] = new MapRow(0x0C9, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, true, 2, RowFlags.DestFirstOperand | RowFlags.TrailingDisp1);       // W LOOPD:B (176445B) -> 311B (the 76133/77035 sites)
            TwoByte[0x128] = new MapRow(0x0C9, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 2, RowFlags.DestFirstOperand | RowFlags.TrailingDisp2);       // BY LOOPD:H (176450B) -> 311B
            TwoByte[0x129] = new MapRow(0x0C9, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, true, 2, RowFlags.DestFirstOperand | RowFlags.TrailingDisp2);       // H LOOPD:H (176451B) -> 311B
            TwoByte[0x12A] = new MapRow(0x0C9, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, true, 2, RowFlags.DestFirstOperand | RowFlags.TrailingDisp2);       // W LOOPD:H (176452B) -> 311B

            // F LOOPD (milestone 18): entry 000312B `A,-1 D,AM#20 ORB TYP,F
            // EX,CTF XRES F,NAND 42257B` - the FLOAT decrement twin: AM#20 :=
            // op1 + AM#4 (the init constant -1.0) through EX,SUM, then the
            // 002257B-002260B float compare (EX,DIFF of AM#20 vs the op2
            // limit into AM#21 through the BSEL=700 collect) and the SAME
            // 002271B CEOPF arm / 002324B ORMEM write-back / item-83 exit
            // skeleton as the integer LOOPD (COND,MSGN over the encoded ND
            // float difference = the sign bit, bit 31 - a true float
            // ordering because the ND format is sign+magnitude-ordered).
            // Opcodes 176446B :B / 176453B :H (functional variant table
            // 0xFD26/0xFD2B).
            TwoByte[0x126] = new MapRow(0x0CA, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.DestFirstOperand | RowFlags.TrailingDisp1);       // F LOOPD:B (176446B) -> 312B
            TwoByte[0x12B] = new MapRow(0x0CA, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.DestFirstOperand | RowFlags.TrailingDisp2);       // F LOOPD:H (176453B) -> 312B

            // D LOOPD (milestone 19 - the XBL-entry twin of D LOOPI): entry
            // 000313B reads the index least at EA1+4 MV,DTOXBL (EA1INH), JMP
            // 002261B `A,-1 D,AD#20 ORB EX,SUM XRES` - note NO DOUBLE on the
            // decrement: the SINGLE sum rewrites only the MOST word (index
            // most + (-1.0)) while the AD#20 LEAST half takes the XBL latch
            // = the index's own least word, passed through unchanged
            // (INFERRED item 98 - the float bus's least lines carry the XBL
            // latch on a non-pair XRES delivery into an AD destination).
            // 002262B limit least at EA2+4 MV,DTOXBL; 002263B EX,DIFF DOUBLE
            // (AM#20:AL#20 pair vs limit pair); 002264B BSEL=700 -> AM#21 +
            // SET COND,MSGN (continue while index >= limit - the CEOPF
            // mirror at 002265B); write-back 002266B/002267B (the same
            // 8-byte pair tail) into the 002325B exit. Opcodes: D:B = 0xFD27
            // (176447B), D:H = 0xFD2C (176454B).
            TwoByte[0x127] = new MapRow(0x0CB, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.DestFirstOperand | RowFlags.TrailingDisp1 | RowFlags.DoubleXbl);  // D LOOPD:B (176447B) -> 313B
            TwoByte[0x12C] = new MapRow(0x0CB, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.DestFirstOperand | RowFlags.TrailingDisp2 | RowFlags.DoubleXbl);  // D LOOPD:H (176454B) -> 313B

            // SHL `tn SHL <dest>,<count>` (ch.11 shift family): entry triple
            // 000172B/000173B/000174B = BY/H/W by the width one-hot A,BM#3/4/5
            // -> AM#21, body 001444B (op1 -> AM#20) -> 001453B (SHC := count,
            // COND,MSGN SET; the 001454B/001455B range check sets S1 bit 20B
            // and clamps SHC on out-of-range counts) -> 001445B `SHCFR
            // B,AM#20 EX,SHL` (EXFUNC 12B, count from SHC - signed, negative
            // = right) -> collect 001452B (BSEL=700 XRES ORD + ORMEM RMW
            // write of the FIRST operand).
            TwoByte[0x0A8] = new MapRow(0x07A, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                                // BY SHL (176250B) -> 172B
            TwoByte[0x0A9] = new MapRow(0x07B, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                                // H SHL  (176251B) -> 173B (fn-5 1000077452)
            TwoByte[0x0AA] = new MapRow(0x07C, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                                // W SHL  (176252B) -> 174B (fn-5 1000065651)

            // SHA `tn SHA <dest>,<count>` (milestone 15): entry triple
            // 000175B/000176B/000177B - the SAME width one-hot BM#3/4/5 and
            // the SAME body skeleton as SHL, but through 001446B whose
            // EXFUNC word 001447B is `SHCFR B,AM#20 EX,CTF EXFUNC=10` =
            // EX,SHA (arithmetic: negative count = right shift with sign
            // copy). Opcodes 176253B-176255B per the functional variant
            // table (0xFCAB-0xFCAD). Execution-verified in-swapper: the
            // heap-insert tail 1000006064 `w sha r1,$76` (count -2) sizes
            // the released block, fn-5 completion path.
            TwoByte[0x0AB] = new MapRow(0x07D, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                                // BY SHA (176253B) -> 175B
            TwoByte[0x0AC] = new MapRow(0x07E, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                                // H SHA  (176254B) -> 176B
            TwoByte[0x0AD] = new MapRow(0x07F, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                                // W SHA  (176255B) -> 177B (the 1000006064 site)

            // SHR (rotate) triple 000200B-000202B -> body 001450B, EXFUNC
            // word 001451B `EXFUNC=13` = EX,SHR with its own SHC prep
            // 001457B (`ALU,AND A,AM#21 D,SHC` - count masked to the width).
            // Opcodes 176256B-176260B (0xFCAE-0xFCB0). Mapped by the same
            // one-hot signature; UNEXECUTED so far (no swapper site).
            TwoByte[0x0AE] = new MapRow(0x080, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                                // BY SHR (176256B) -> 200B
            TwoByte[0x0AF] = new MapRow(0x081, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                                // H SHR  (176257B) -> 201B
            TwoByte[0x0B0] = new MapRow(0x082, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, true, 2, RowFlags.DestFirstOperand);                                // W SHR  (176260B) -> 202B

            // Wn GETBI `Wn GETBI <field>,<bit>` -> Rn := the bit (ch.10.27):
            // entry 000205B (`A,BM#5 D,AM#30 TYP,BY JMP 1461B` - the W width
            // constant into the four-triple block's shared continuation; the
            // bit four-triples 000203B-000216B resolved GETBI=203-205B by the
            // 001461B continuation, milestone-12 carve). Opcodes 176720B-
            // 176723B (+Rn) - the fn-5 sub 1000066175's `w3/w4 getbi`.
            AddRange(TwoByte, 0x1D0, 0x1D3, new MapRow(0x085, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true,
                false, false, false, 2, RowFlags.None));                                          // Wn GETBI (176720B) -> 205B
            // The NARROW GETBI twins (P5, 2026-08-19): the same triple, one
            // entry per width, exactly like SETBI/CLEBI -
            //   000203/ A,BM#3 D,AM#30 TYP,BY JMP 1461,0   (8  = BY bit range)
            //   000204/ A,BM#4 D,AM#30 TYP,BY JMP 1461,0   (16 = H)
            //   000205/ A,BM#5 D,AM#30 TYP,BY JMP 1461,0   (32 = W, above)
            // H2 GETBI (176271B) is where the swapper stopped while servicing
            // RUN, at PSEG 0x48FF.
            AddRange(TwoByte, 0x0B4, 0x0B7, new MapRow(0x083, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true,
                false, false, false, 2, RowFlags.None));                                          // BYn GETBI (176264B) -> 203B
            AddRange(TwoByte, 0x0B8, 0x0BB, new MapRow(0x084, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, true,
                false, false, false, 2, RowFlags.None));                                          // Hn GETBI  (176270B) -> 204B

            // l=: (store the L register, opcode 176700B - the special-register
            // store block 000470B-000513B): entry 000470B `ALU,ADIR A,L ORD
            // MEM,RD1 MEMWR=1 MEMNBY=3 JMPMAP PRF,EOP W,MEM ST,SAVA` - the
            // same one-worder StoreShape as r=:/b=: (015B/016B). fn-5 sub
            // 1000077515's prologue.
            TwoByte[0x1C0] = new MapRow(0x138, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                true, false);                                                                     // l=: (176700B) -> 470B
            // ced=: (store the CURRENT EXECUTING DOMAIN, opcode 177124B -
            // functional CedGet.cs: CED -> <dest>): entry 000507B `ALU,ADIR
            // A,AM#15 ORD MEM,WR ...` - AM#15 is the MAIN DOMAIN register
            // (the context AL#17-block slot the swapper world loads with 0).
            // INFERRED opcode-to-entry pairing (item 86): the block's store
            // one-worders 000504B-000513B read AM#7/AL#7/P/AM#15/AM#14/AL#17
            // in order; A,AM#15 = the executing domain is the only
            // domain-register store, and the swapper's own `ced=:` cell
            // lands 0 either way in this world.
            // (Pairing CONFIRMED by the golden sweep: all 76 MOVE_ced=_
            // vectors match with the CED seed mapped onto AM#15.)
            TwoByte[0x254] = new MapRow(0x147, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypW, false,
                true, false);                                                                     // ced=: (177124B) -> 507B (CED = AM#15)
            // SOLO (177000B) -> 000341B / TUTTI (177001B) -> 000342B - the
            // process-switch-disable pair RESOLVED (milestone 18, REFUTING
            // the milestone-14 item-85 guess "TUTTI -> 000452B"). The
            // evidence is the PSD status bit: ND-05.009.4 §6.5 places PSD
            // ("Process Switch Disabled - only modifiable by the SOLO and
            // TUTTI instructions") at ST BIT 4, and the ADJACENT entry pair
            // is the only S1-bit-4 writer pair in the image:
            //   000341B `ALU,FZRO D,AL#15 JMP 2661B` - zero the SOLO cycle
            //     counter (AL#15 - the I-walk increments it at 012331B and
            //     tests bit 4 = 16 iterations at 012332B, the 256-microcycle
            //     timeout's proxy) and enter the body: 002661B/002662B test
            //     S1 bit 4 - ALREADY SET -> the 002667B/002670B repeat arm
            //     (XST1 |= BM#37, JMP 627B = the trap force word: "Disable
            //     process switch timeout occurs if unprivileged users
            //     attempt to repeat SOLO's"); clear -> 002663B AD,PC +
            //     TRAPCLR, 002664B `DP := P, PRF,CLEAR`, 002665B <b>S1 |=
            //     BM#4 (SET PSD)</b> + PRF,START, 002666B `SPAREBIT JMPMAP
            //     PRF,EOP` = the item-83 out-of-line exit (2 microcycles in
            //     the body - the manual's "including the 2 spent in the
            //     SOLO instruction").
            //   000342B `ALU,ANDCB A,XD,S1 B,BM#4 D,S1 JMP 2221B` - CLEAR
            //     PSD and dispatch via the in-place 002221B `JMPMAP
            //     PRF,EOP` = TUTTI exactly ("the complement of SOLO").
            // Corroboration: ENTT's invocation clears the SAME bit
            // (011620B/011621B - "ignorable trap conditions are ignored in
            // SOLO-TUTTI sequences"). The old 000452B no-op row was the
            // only-unclaimed-no-op argument; the PSD writer pair is
            // positive evidence. Executed + pinned by SoloTuttiTests.
            TwoByte[0x200] = new MapRow(0x0E1, MapGrade.SemanticVerified, OperandShape.None, TypW, false);   // solo  (177000B) -> 341B
            TwoByte[0x201] = new MapRow(0x0E2, MapGrade.SemanticVerified, OperandShape.None, TypW, false);   // tutti (177001B) -> 342B

            // SFILL `tn SFILLn <descriptor>` + Rn = fill the described string
            // with Rn (string-dispatch carve 2026-08-17, relay doc): entries
            // 000703B-000707B = BI/BY/H/W(+F)/D, bodies 004121B-004155B -
            // write loops with NO source read, data = AM#21 := ORA (the Rn
            // read). Opcodes 176574B-176623B = 6 types x Rn; the fn-5 anchors
            // are `w4 sfill` (176613B, sub 1000110123) and `bi3 sfill`
            // (176576B, in 1000071273's zero-count loop). One string
            // DESCRIPTOR operand (count word ORB'd + base at EA1+4, the
            // SMOVE-shape TypW rule: the ORB'd value is the 32-bit count).
            AddRange(TwoByte, 0x17C, 0x17F, new MapRow(0x1C3, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true,
                false, false, false, 1, RowFlags.None));                                          // BIn SFILL (176574B) -> 703B
            AddRange(TwoByte, 0x180, 0x183, new MapRow(0x1C4, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true,
                false, false, false, 1, RowFlags.None));                                          // BYn SFILL (176600B) -> 704B
            AddRange(TwoByte, 0x184, 0x187, new MapRow(0x1C5, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true,
                false, false, false, 1, RowFlags.None));                                          // Hn SFILL  (176604B) -> 705B
            // W AND F DO NOT SHARE A TYPE, EVEN THOUGH THEY SHARE THE ENTRY - split 2026-09-22.
            // This was one row over 0x188-0x18F at TypW, commented "(W/F share)". The ENTRY is
            // shared in the microcode and that part was right; what it cost was the operand type,
            // and the body's data is `AM#21 := ORA` - the Rn read - so an F-typed fill was taking
            // its value from the INTEGER bank and filling zeros.
            // MEASURED with a control (FloatSfillBankProbeTests), same descriptor and loop, only
            // the type differing:
            //   F1 SFILL  A1=0x3F800000 I1=0  -> filled 00 00 00 00
            //   W1 SFILL  I1=0x3F800000       -> filled 3F 80 00 00   [control]
            // ND-05.009.4 gives Fn SFILL its OWN opcodes 176614B+(n-1), separate from Wn SFILL at
            // 176610B+(n-1), and says "the contents of the specified register are put into every
            // element" - so the float fill must read the float register.
            // Second bug of this shape after An:=/En:= (a178c08c3): a register operand whose BANK
            // follows the declared type, and a declared type that is wrong.
            // (F SWAP was listed here as a third member until 2026-09-22 and does NOT belong - its
            // row already declared TypF. Its bug was in SWAP's own register write word, which took
            // the integer bank for every type regardless of the declaration. See 7b94550cb.)
            AddRange(TwoByte, 0x188, 0x18B, new MapRow(0x1C6, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true,
                false, false, false, 1, RowFlags.None));                                          // Wn SFILL (176610B+) -> 706B
            AddRange(TwoByte, 0x18C, 0x18F, new MapRow(0x1C6, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                false, false, false, 1, RowFlags.None));                                          // Fn SFILL (176614B+) -> 706B (same entry, float bank)
            // Dn SFILL: the F split above left 12 D vectors diverging, all on the SAME byte of
            // each 8-byte element (`m[4003] m[400B] m[4013] ...`, golden `01` against our `00`).
            // TRIED AND REVERTED 2026-09-22: changing this row to TypF, by analogy with the F fix,
            // moved the count not at all - still 12. So the double needs more than the type (the
            // A/E pair handling the other D families carry as RowFlags.DoublePair), and a change
            // that measures nothing does not belong in the map. Left at TypW deliberately.
            AddRange(TwoByte, 0x190, 0x193, new MapRow(0x1C7, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true,
                false, false, false, 1, RowFlags.None));                                          // Dn SFILL  (176620B) -> 707B

            // BMOVE `t BMOVE <src>,<dest>,<count/W>` (block move; carve relay
            // 2026-08-17): entries 000661B-000664B = BY/H/W(+F)/D, bodies
            // 003024B/003135B/003215B/003275B - `ALU,BDIRC B,EA1` consumes
            // op1 as an ADDRESS, the body ORBs op2 and consumes op3 via
            // B,EA2, scales the count by the element size (EXFUNC 12B shift
            // 1/2/3) and copies with overlap direction handling. Opcode
            // pairing BY=176440B/H=177170B/W=177171B/F=177172B/D=177173B
            // (INFERRED from the scaling constants; W is the fn-5 anchor
            // `w bmove` at 1000110142).
            // Element-typed rows so post-indexed src/dest scale by the element
            // size; the count is always a word (RowFlags.LastOperandWord).
            TwoByte[0x120] = new MapRow(0x1B1, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, false, 3, RowFlags.LastOperandWord | RowFlags.SecondOperandWriteProbe);                                // BY BMOVE (176440B) -> 661B
            TwoByte[0x278] = new MapRow(0x1B2, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, false, 3, RowFlags.LastOperandWord | RowFlags.SecondOperandWriteProbe);                                // H BMOVE  (177170B) -> 662B
            TwoByte[0x279] = new MapRow(0x1B3, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, false, 3, RowFlags.SecondOperandWriteProbe);                                           // W BMOVE  (177171B) -> 663B (fn-5 1000110142)
            TwoByte[0x27A] = new MapRow(0x1B3, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, false, 3, RowFlags.SecondOperandWriteProbe);                                           // F BMOVE  (177172B) -> 663B (shares W)
            TwoByte[0x27B] = new MapRow(0x1B4, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, false, 3, RowFlags.SecondOperandWriteProbe);                                           // D BMOVE  (177173B) -> 664B

            // Group 2 (one memory operand, 1 code/entry): 177460B-177527B ->
            // 752B-1021B consecutive (0x1EA-0x211). Types BY/H/W/F/D per
            // 8-code subblock.
            for (int i = 0; i < 40; i++)
            {
                byte typ = i < 8 ? TypBy : i < 16 ? TypHw : i < 24 ? TypW : TypF;
                TwoByte[0x330 + i] = new MapRow((ushort)(0x1EA + i), MapGrade.ManualDocumented, OperandShape.GeneralOperand, typ, false);
            }

            // ---------------------------------------------------------------
            // EXP / ALOG / ALOG2 / ALOG10 - A1, 2026-09-02. Found because the
            // real CPU-STAT trapped on `d4 alog2 r1` (FF AB D0 at PSEG 0x4110,
            // "illegal instruction code") under the microword lane: the whole
            // family had no row. The entries were then RUN through the oracle
            // (FloatTranscendentalOracleTests), and running is what named
            // them - the first reading ("001064B = ALOG2, anchored on the
            // log2(e) constant it loads") was WRONG: run from 001064B, the
            // engine delivered 2.71828 for x=1, 7.389 for x=2, 2981 for x=8
            // - that is e^x. An exponential needs log2(e) exactly as much as
            // a base-2 logarithm does (2^(x*log2 e)); the constant identified
            // the FAMILY, not the member.
            //
            // The block 001064B-001073B is four PAIRS. Read with the pair
            // structure in view:
            //   001064/001065  EXP    - 005426B/006236B load log2(e), the
            //                           tail adds int<<22 to the exponent
            //                           field (the 2^int scaling)
            //   001066/001067  ALOG   - 005504B/006372B load 40030,134413 =
            //                           0x4018B90B = ln 2
            //   001070/001071  ALOG2  - 005507B/006375B load AM#6 = 1.0
            //   001072/001073  ALOG10 - 005512B/006400B load 37715,10115 =
            //                           0x3FCD104D = log10 2
            // The three log entries set a SCALE FACTOR and fall into one
            // shared log2 core (005515B / 006403B, which opens with 1/sqrt 2 =
            // 0x401A8279): result = log2(x) * scale. Same order as the
            // functional CpuND500's table: exp, alog, alog2, alog10.
            //
            // The F/D split is the OPERAND fetch, not the arithmetic (every
            // compute word is `EX,... DOUBLE` on both sides):
            //   even entry  `ALU,FZRO D,AL#n` then `ORB TYP,F W,PMEM` - one
            //               32-bit operand word, least half zeroed  -> Fn
            //   odd entry   `ORB MEM,RD1 MEMNBY=3 ... AA,EA1` then a second
            //               ORB for the least word - 8-byte operand  -> Dn
            //
            // Opcodes from the functional table (Instructionset.Init.cs, NOT
            // the per-file header comments, two of which are stale):
            //   Fn EXP 0xFF74+, ALOG 0xFF78+, ALOG2 0xFF7C+, ALOG10 0xFF80+
            //   Dn EXP 0xFFA0+, ALOG 0xFFA4+, ALOG2 0xFFA8+, ALOG10 0xFFAC+
            // (n = 1..4, the four register codes share one entry - group 3).
            //
            // GRADES, from FloatTranscendentalOracleTests (2026-09-02):
            //   F rows OracleVerified - Oracle_F_ExactAnswers, 9 cases
            //   (exp(0), alog(1), alog2 of 1/2/8/0.25/1024, alog10 of 1/100)
            //   match the functional CpuND500 BIT FOR BIT; the host-math
            //   axis agrees to single precision on 33 more values.
            //   D rows SemanticVerified + host-math (the D DIV3 precedent:
            //   the functional CPU's D path is not a valid oracle, survey
            //   section 1.6) - HostMath_Exp/Alog/Alog2/Alog10 agree with
            //   Math.Exp/Log/Log2/Log10 to 1e-15 on 31 values.
            // Running these needed two engine additions: EX 6B INTR DOUBLE
            // and the unnamed EX 20B (double -> single delivery), plus the
            // collect-word pair rule (_lastExResultIsPair) - without which
            // every intermediate lost its least half and the D results came
            // back with single-precision accuracy.
            // ---------------------------------------------------------------
            AddRange(TwoByte, 0x374, 0x377, new MapRow(0x234, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypF, true,
                false, false, false, 1, RowFlags.None));                                          // Fn EXP    (177564B+) -> 1064B
            AddRange(TwoByte, 0x3A0, 0x3A3, new MapRow(0x235, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                false, false, false, 1, RowFlags.DoublePair));                                    // Dn EXP    (177640B+) -> 1065B (host-math)
            AddRange(TwoByte, 0x378, 0x37B, new MapRow(0x236, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypF, true,
                false, false, false, 1, RowFlags.None));                                          // Fn ALOG   (177570B+) -> 1066B
            AddRange(TwoByte, 0x3A4, 0x3A7, new MapRow(0x237, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                false, false, false, 1, RowFlags.DoublePair));                                    // Dn ALOG   (177644B+) -> 1067B (host-math)
            AddRange(TwoByte, 0x37C, 0x37F, new MapRow(0x238, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypF, true,
                false, false, false, 1, RowFlags.None));                                          // Fn ALOG2  (177574B+) -> 1070B
            AddRange(TwoByte, 0x3A8, 0x3AB, new MapRow(0x239, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                false, false, false, 1, RowFlags.DoublePair));                                    // Dn ALOG2  (177650B+) -> 1071B (host-math)
            AddRange(TwoByte, 0x380, 0x383, new MapRow(0x23A, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypF, true,
                false, false, false, 1, RowFlags.None));                                          // Fn ALOG10 (177600B+) -> 1072B
            AddRange(TwoByte, 0x3AC, 0x3AF, new MapRow(0x23B, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                false, false, false, 1, RowFlags.DoublePair));                                    // Dn ALOG10 (177654B+) -> 1073B (host-math)

            // INT / INTR (integer part in floating format, truncated / rounded)
            // - the wall right after A1 (2026-09-02): with ALOG2 mapped, the
            // real CPU-STAT ran on to `d1 int r4` (FE 64 D3 at PSEG 0x4113)
            // and SINTRAN answered TRAP HANDLER MISSING, trap 37. Entries, read
            // off the store:
            //   000250B `ORB ORD TYP,F JMPMAP PRF,EOP ... EX XRES EXFUNC=7`   Fn INT
            //   000251B `MEM,RD1 MEMNBY=3 AA,EA1 MV,DTOXBL NEXT` -> 000252B
            //           `ORB ORD ... EX DOUBLE XRES EXFUNC=7`                 Dn INT
            //   000253B same one-word shape with `F,A-B-1` (= EXFUNC 6B)       Fn INTR
            //   000254B least fetch -> 000255B `... DOUBLE XRES F,A-B-1`      Dn INTR
            // The D entries are the D-twin XBL shape (least word fetched at
            // EA1+4 into the XBL latch before the single ORB - RowFlags.
            // DoubleXbl, milestone 19). Opcodes from the functional table:
            // Fn INT 0xFE60+, Dn INT 0xFE64+, Fn INTR 0xFE68+, Dn INTR 0xFE6C+
            // (Int.cs/Intr.cs header comments say 0xFF6C/0xFF98 - stale).
            // Grades from FloatTranscendentalOracleTests.Oracle_F_IntIntr /
            // HostMath_Int_Intr.
            AddRange(TwoByte, 0x260, 0x263, new MapRow(0x0A8, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypF, true,
                false, false, false, 1, RowFlags.None));                                          // Fn INT  (177140B+) -> 250B
            AddRange(TwoByte, 0x264, 0x267, new MapRow(0x0A9, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                false, false, false, 1, RowFlags.DoubleXbl));                                     // Dn INT  (177144B+) -> 251B (host-math)
            AddRange(TwoByte, 0x268, 0x26B, new MapRow(0x0AB, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypF, true,
                false, false, false, 1, RowFlags.None));                                          // Fn INTR (177150B+) -> 253B
            AddRange(TwoByte, 0x26C, 0x26F, new MapRow(0x0AC, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                false, false, false, 1, RowFlags.DoubleXbl));                                     // Dn INTR (177154B+) -> 254B (host-math)

            // Dn COMP (074B+ = 0x3C-0x3F) - the third wall in the same CPU-STAT
            // routine (2026-09-02): after `d4 alog2 r1` and `d1 int r4` comes
            // `d4 comp r1` (3F D0 at PSEG 0x4116, "is it an exact power of
            // two"). Entry 000025B is Fn COMP's (000024B) D twin: the least
            // fetch `A,XD,SARG MEM,RD1 MEMNBY=3 ... AA,EA1 MV,DTOXBL JMP 1125`,
            // then 001125B `ORA ORB TYP,F JMPMAP PRF,EOP ... EX,DIFF DOUBLE XRES
            // ST,SAVA` - a status-only double subtract, Rn pair minus the
            // operand pair (the D-twin XBL shape; the A side is the 64-bit ORA
            // register pair). Functional table: Dn COMP 0x3C+(n-1).
            AddRange(SingleByte, 0x3C, 0x3F, new MapRow(0x015, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                false, false, false, 1, RowFlags.DoubleXbl));                                     // Dn COMP (074B+) -> 025B

            // D BYCONV (176536B = 0xFD5E) - the fourth wall in the same CPU-STAT
            // routine (2026-09-02, boot run 3): the compare took the "power of
            // two" branch and the routine converted its double ceil(log2) to a
            // byte at PSEG 0x4145. Grid position by the numbering already used
            // for the mapped cells (0xFD5B = F->W is 000423B, the 4th cell of
            // the F-source row 0xFD58-0xFD5C), so 0xFD5D-0xFD61 is the D-source
            // row 000425B-000431B and 0xFD5E is its 2nd cell = D->BY:
            //   000426B `ALU,BDIR A,XD,SARG D,AM#20 ORB MEM,RD1 MEMNBY=3 ...
            //           AA,EA1 JMP 2744` (most by ORB, the 8-byte fetch)
            //   002744B `ALU,A+B A,BM#0 D,AL#20 ORB COND,MCRY JMPNS 2760`
            //           (least by the SECOND ORB - the DoublePair two-step)
            //   002745B `B,AM#20 D,AM#20 EX,CTI DOUBLE XRES JMP 2726` -> the
            //           F->BY tail. Row TYP is the SOURCE type (D), dest =
            //           operand 2, like every other cell of the grid. ONLY the
            //           cell that was measured goes in (the grid precedent).
            TwoByte[0x15E] = new MapRow(0x116, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.DoublePair);                                      // D BYCONV (176536B) -> 426B

            // ---------------------------------------------------------------
            // THE REST OF THE TYPE-CONVERSION GRID (2026-09-02). The linkage
            // loader on the microword lane died before its banner on 0xFD55 =
            // W HCONV, entry 000415B - the same grid, 6 of 25 cells mapped.
            // Ronny: map the whole grid, then re-run. The grid is five SOURCE
            // rows of five cells in the store (000401B-000431B: BY, H, W, F, D)
            // and five opcode rows of five in the functional table, and the six
            // cells already anchored (BY HCONV/WCONV, H WCONV, W DCONV, F WCONV,
            // D BYCONV) fix the two numberings against each other:
            //   BY 0xFD49-0xFD4D -> 000401B-000405B   ->BI,H,W,F,D
            //   H  0xFD4E-0xFD52 -> 000406B-000412B   ->BI,BY,W,F,D
            //   W  0xFD53-0xFD57 -> 000413B-000417B   ->BI,BY,H,F,D
            //   F  0xFD58-0xFD5C -> 000420B-000424B   ->BI,BY,H,W,D
            //   D  0xFD5D-0xFD61 -> 000425B-000431B   ->BI,BY,H,W,F
            // The BI-SOURCE row (0xFD44-0xFD48, BY/H/W/F/D from a bit) has no
            // cell in this grid and stays unmapped. Shapes are the ones already
            // carved: one-word entries with the SOURCE type (BY/H/W rows: ALU,
            // BDIR with BYTW/HWTW sign extension for the widening cells, EX,CTF
            // for ->F, EX,CTF DOUBLE for ->D; F row: the F WCONV shape), and
            // the D row is D BYCONV's DoublePair two-step. The ->BI cells carry
            // COND,DATOP (a bit-operand destination). Grades from
            // ConvertGridOracleTests, per cell.
            // ---------------------------------------------------------------
            // BY source
            TwoByte[0x149] = new MapRow(0x101, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 2, RowFlags.None);                                            // BY BICONV (176511B) -> 401B
            TwoByte[0x14C] = new MapRow(0x104, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 2, RowFlags.None);                                            // BY FCONV  (176514B) -> 404B
            TwoByte[0x14D] = new MapRow(0x105, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                false, false, true, 2, RowFlags.None);                                            // BY DCONV  (176515B) -> 405B
            // H source
            TwoByte[0x14E] = new MapRow(0x106, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, true, 2, RowFlags.None);                                            // H BICONV  (176516B) -> 406B
            TwoByte[0x14F] = new MapRow(0x107, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, true, 2, RowFlags.None);                                            // H BYCONV  (176517B) -> 407B
            TwoByte[0x151] = new MapRow(0x109, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, true, 2, RowFlags.None);                                            // H FCONV   (176521B) -> 411B
            TwoByte[0x152] = new MapRow(0x10A, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                false, false, true, 2, RowFlags.None);                                            // H DCONV   (176522B) -> 412B
            // W source
            TwoByte[0x153] = new MapRow(0x10B, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, true, 2, RowFlags.None);                                            // W BICONV  (176523B) -> 413B
            TwoByte[0x154] = new MapRow(0x10C, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, true, 2, RowFlags.None);                                            // W BYCONV  (176524B) -> 414B
            TwoByte[0x155] = new MapRow(0x10D, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, true, 2, RowFlags.None);                                            // W HCONV   (176525B) -> 415B  <- the loader's wall
            TwoByte[0x156] = new MapRow(0x10E, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, true, 2, RowFlags.None);                                            // W FCONV   (176526B) -> 416B
            // F source
            TwoByte[0x158] = new MapRow(0x110, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.None);                                            // F BICONV  (176530B) -> 420B
            TwoByte[0x159] = new MapRow(0x111, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.None);                                            // F BYCONV  (176531B) -> 421B
            TwoByte[0x15A] = new MapRow(0x112, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.None);                                            // F HCONV   (176532B) -> 422B
            TwoByte[0x15C] = new MapRow(0x114, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.None);                                            // F DCONV   (176534B) -> 424B
            // D source
            TwoByte[0x15D] = new MapRow(0x115, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.DoublePair);                                      // D BICONV  (176535B) -> 425B
            TwoByte[0x15F] = new MapRow(0x117, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.DoublePair);                                      // D HCONV   (176537B) -> 427B
            TwoByte[0x160] = new MapRow(0x118, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.DoublePair);                                      // D WCONV   (176540B) -> 430B
            TwoByte[0x161] = new MapRow(0x119, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                false, false, true, 2, RowFlags.DoublePair);                                      // D FCONV   (176541B) -> 431B

            // SSPAR / SCHPAR (set / check parity in string, ND-05.009.4 14.19) -
            // the linkage loader's next wall on the microword lane once the
            // convert grid was in (2026-09-02: `ILLEGAL 453B: P=0xB001DA47
            // opcode=176664B`). Found by SHAPE, not by counting entries: the
            // string block 000665B-000730B is 36 identical descriptor-fetch
            // entries, and the body that WRITES bit 7 four ways is 004627B -
            // JMPREL on the mode byte (004640B-004643B) into `ANDCB BM#7` (clear),
            // `OR BM#7` (set), and two `COND,PARITY` + `XOR AL#34,BM#7` arms
            // (even, odd), all `MEMWR=1`; a mode above 3 takes the 004633B
            // POPRET into the operand-value trap. That body's entry is 000727B.
            // The sibling 004674B (entry 000730B) has the same dispatch with
            // `AND BM#7` + `COND,MZRO` and no write: SCHPAR. (A count from the
            // last mapped entry would have said 724B/725B - wrong by three.)
            // Operand shape = SMOVE's: op1 a string descriptor (count ORB'd, base
            // at EA1+4), op2 the BY mode. Grades from StringParityOracleTests
            // (2026-09-02): SSPAR all four modes match the functional over
            // "SYSTEM" (bytes, I1, flags); SCHPAR matches on a correct string,
            // and on a wrong byte the microcode STOPS with I1 on that byte where
            // the functional scans on - pinned as the functional's discrepancy.
            // Running them needed two conditions the engine lacked: COND,MCNZ
            // (460B) and COND,PARITY (700B).
            TwoByte[0x1B4] = new MapRow(0x1D7, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, false, 2, RowFlags.None);                                           // SSPAR  (176664B) -> 727B
            TwoByte[0x1B5] = new MapRow(0x1D8, MapGrade.OracleVerified, OperandShape.GeneralOperand, TypW, false,
                false, false, false, 2, RowFlags.None);                                           // SCHPAR (176665B) -> 730B


            // ===================================================================
            // OPCODE-MAP FILL, 2026-09-04 - eight parallel control-flow analyses
            // of CONT-STORE-10611 using the method that found GETB/FREEB (count
            // CALLERS via the reconstructed CFG, match the entry's behaviour
            // against ND-05.009.4, corroborate with the manual's catalog order).
            // Per-group derivations, traces, proof chains and unresolved lists:
            // ND500UC docs, folder opcode-map-fill (G1-REGMOVE, G2-CMPBRANCH,
            // G3-INTARITH, G4-INDEXADDR, G5-FLOATCONV, G6-TRANSCEND, G7-STRINGS,
            // G8-PACKEDSYS).
            //
            // A script checked the whole set: none of these opcodes overlaps the
            // 623 pre-existing rows, and where two analyses proposed the same
            // opcode they proposed the SAME entry (SQRT, PSUM, WPCONV/PWCONV -
            // independent agreement, though from the same listing and method).
            //
            // Grades are the analyses' own: SemanticVerified = the words read
            // like the instruction; FamilyInferred = family certain, per-entry
            // assignment by order. NOTHING here is OracleVerified - the golden
            // sweep and the per-group oracle tests are what will grade them.
            // ===================================================================
            // ================= G1-REGMOVE =================
            {

                // ---- G1 REGMOVE (2026-09-04) - see docs\opcode-map-fill\G1-REGMOVE-2026-09-04.md ----

                // Fn := / Fn =: share the integer entries through ORT (no F word exists in either block).
                AddRange(SingleByte, 0x10, 0x13, new MapRow(0x002, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true));               // Fn := (020B+) -> 002B via ORT
                AddRange(SingleByte, 0x24, 0x27, new MapRow(0x009, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true, true, false));  // Fn =: (044B+) -> 011B via ORT  [engine gap A]

                // Dn := / Dn =: memory forms (twins 000005/000014 for register/constant operands).
                AddRange(SingleByte, 0x14, 0x17, new MapRow(0x003, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                    false, false, false, 1, RowFlags.DoublePair, MapRow.DestTypDouble));                                                            // Dn := (024B+) -> 003B/004B
                AddRange(SingleByte, 0x28, 0x2B, new MapRow(0x00A, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                    true, false, false, 1, RowFlags.DoublePair));                                                                                   // Dn =: (050B+) -> 012B/013B  [engine gap B]

                // BIn =: - the BI STZ shape (000141B) plus the ORA register field.
                AddRange(TwoByte, 0x00C, 0x00F, new MapRow(0x008, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true,
                    false, false, true, 1, RowFlags.BitOperand));                                                                                   // BIn =: (176014B+) -> 010B

                // MOVE
                SingleByte[0x1B] = new MapRow(0x010, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                    false, false, true, 2, RowFlags.None);                                                                                          // F MOVE (033B) -> 020B via ORT
                SingleByte[0x2C] = new MapRow(0x011, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                    false, false, true, 2, RowFlags.DoublePair);                                                                                    // D MOVE (054B) -> 021B  [register dest not modeled]
                                                                                                                                                    // BI MOVE (176013B) -> 017B: NOT proposed - needs a BMR per operand (section 7 item D).

                // STZ / CLR
                SingleByte[0x4B] = new MapRow(0x062, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false, false, false, true);        // F STZ (113B) -> 142B via ORT
                SingleByte[0x4C] = new MapRow(0x063, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                    false, false, true, 1, RowFlags.DoublePair);                                                                                    // D STZ (114B) -> 143B/144B
                AddRange(SingleByte, 0x8C, 0x8F, new MapRow(0x065, MapGrade.SemanticVerified, OperandShape.None, TypF, true,
                    false, false, false, 1, RowFlags.None, MapRow.DestTypDouble));                                                                  // Dn CLR (214B+) -> 145B (XRES DOUBLE pair)

                // SWAP
                TwoByte[0x0DC] = new MapRow(0x0A2, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                    false, false, true, 2, RowFlags.SwapOperands);                                                                                  // F SWAP (176334B) -> 242B
                TwoByte[0x0DD] = new MapRow(0x0A3, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                    false, false, true, 2, RowFlags.SwapOperands | RowFlags.DoublePair);                                                            // D SWAP (176335B) -> 243B  [engine gap C]
                                                                                                                                                    // BI SWAP (176275B) -> 240B: NOT proposed (two BMRs) - unchanged from the existing SWAP note.

                // Special-register loads (the l:= / tos:= shape).
                TwoByte[0x1B7] = new MapRow(0x131, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false);                           // hl:=  (176667B) -> 461B
                TwoByte[0x1B8] = new MapRow(0x132, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false);                           // ll:=  (176670B) -> 462B
                TwoByte[0x1B9] = new MapRow(0x133, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false);                           // st1:= (176671B) -> 463B (ORB on 2651B)
                TwoByte[0x1CA] = new MapRow(0x137, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false);                           // tha:= (176712B) -> 467B (D,AL#7)

                // Special-register stores (the l=: / ced=: StoreShape one-worders).
                TwoByte[0x1C1] = new MapRow(0x139, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, true, false);              // hl=:   (176701B) -> 471B
                TwoByte[0x1C2] = new MapRow(0x13A, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, true, false);              // ll=:   (176702B) -> 472B
                TwoByte[0x1C3] = new MapRow(0x13B, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, true, false);              // st1=:  (176703B) -> 473B (no ST,SAVA)
                TwoByte[0x255] = new MapRow(0x148, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, true, false);              // cad=:  (177125B) -> 510B (CAD = AM#14)
                // CES=: and CAS=: are not in the reference manual. Norsk Data's test program DESMODUR uses CES=: (LOADADDR and JUMPER make addresses in their own
                // segment with it). Both entries store the segment number of P (012560B).
                TwoByte[0x256] = new MapRow(0x149, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, true, false);              // ces=:  (177126B) -> 511B
                TwoByte[0x257] = new MapRow(0x14A, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, true, false);              // cas=:  (177127B) -> 512B
                TwoByte[0x27C] = new MapRow(0x14B, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, true, false);              // ps=:   (177174B) -> 513B (PS = AL#17)

                // Context-cell stores (the ote1=: shape; offsets pinned in section 3.7).
                TwoByte[0x250] = new MapRow(0x13C, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, true, false);              // cte1=:  (177120B) -> 474B (cell 174B)
                TwoByte[0x251] = new MapRow(0x13D, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, true, false);              // cte2=:  (177121B) -> 475B (cell 200B)
                TwoByte[0x252] = new MapRow(0x13E, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, true, false);              // temm1=: (177122B) -> 476B (cell 214B)
                TwoByte[0x253] = new MapRow(0x13F, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, true, false);              // temm2=: (177123B) -> 477B (cell 220B)
                TwoByte[0x170] = new MapRow(0x142, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, true, false);              // mte1=:  (176560B) -> 502B (cell 204B)
                TwoByte[0x171] = new MapRow(0x143, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, true, false);              // mte2=:  (176561B) -> 503B (cell 210B)

                // Integer/float register communication (§16.9): one entry per opcode, register literal in the word.
                //
                // THE OPERAND TYPE IS W, NOT F - corrected 2026-09-22, and the manual could not be
                // plainer about it. ND-05.009.4 §16.9 gives all four forms as `<operand/w/W>` and
                // `<operand/r/W>`, and the description says outright: "these instructions can transfer
                // data between integer and float registers WITHOUT PERFORMING ANY TYPE CONVERSION."
                // The whole point of the family is to move the 32 bits across untouched.
                //
                // With TypF the engine converted, and it showed: the golden sweep has MOVE_a1_= through
                // MOVE_a4_= at 28 of 180 diverging each, sample `A1:= $1: a1=00000001!=40400000`.
                // AregisterLoadProbeTests reproduces it in isolation - so it is the instruction, not
                // residue from a shared engine - and sweeping the short constant 0..7 gives
                // 0x40400000, 0x40800000, 0x40A00000, 0x40C00000, 0x40D00000, 0x40E00000, 0x40F00000
                // where the raw constant is what belongs there. The corpus was right and the map row
                // was wrong.
                //
                // The rows were graded SemanticVerified. They were not: the entry numbers were
                // verified, the operand TYPE was carried along unchecked. Regrading to the same level
                // would repeat that, so they stay SemanticVerified only because the probe above now
                // tests the type directly - see AregisterLoadProbeTests.
                for (int n = 0; n < 4; n++)
                {
                    TwoByte[0x230 + n] = new MapRow((ushort)(0x14C + n), MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false);                  // An:= (177060B+n) -> 514B+n
                    TwoByte[0x234 + n] = new MapRow((ushort)(0x150 + n), MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false);                  // En:= (177064B+n) -> 520B+n
                    TwoByte[0x238 + n] = new MapRow((ushort)(0x154 + n), MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, true, false);     // An=: (177070B+n) -> 524B+n
                    TwoByte[0x23C + n] = new MapRow((ushort)(0x158 + n), MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, true, false);     // En=: (177074B+n) -> 530B+n
                }
            }

            // ================= G2-CMPBRANCH =================
            {

                // ---------------------------------------------------------------
                // G2 (2026-09-04) - IF ST GO / IF -ST GO (ND-05.009.4 13.3, second format:
                // `IF <rel> GO <bit No./r/BY>,<<displacement>>`). Entries 000304B (ST) and
                // 000305B (-ST): AM#20 := bit No. (ORB TYP,BY), 002226B/002231B BMR := bit No.,
                // 002235B/002236B AM#30 := S1 and 29 - bitNo (COND,MSGN = out of range),
                // 002227B/002232B set/clear S1 bit 16 (IOV), 002230B `ANDCA A,AM#30 B,BMR`
                // (zero = bit SET) / 002233B `AND A,AM#30 B,BMR` (zero = bit CLEAR), 002234B
                // `JMP 266 PRF,CEOPT`. Out of range: 002237B FONE (ST: no jump) / 002240B
                // FZRO (-ST: jump) - the manual's two sentences. The displacement is the
                // LOOPI-style trailing direct operand (RowFlags.TrailingDisp1/2), relative to
                // the instruction start. Widths per the manual's p.220 order and the
                // functional decoder's directOperandSizes (0xFC7B/0xFD65 = 1, 0xFD64/0xFC84 = 2).
                // The functional IfStackGo (if-stgo) branches on SET - wrong per manual and
                // words; its oracle is micro-only. See G2-CMPBRANCH-2026-09-04.md section 3.1.
                // ---------------------------------------------------------------
                TwoByte[0x07B] = new MapRow(0x0C4, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                    false, false, false, 1, RowFlags.TrailingDisp1);                                   // IF ST GO:B  (176173B) -> 304B
                TwoByte[0x164] = new MapRow(0x0C4, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                    false, false, false, 1, RowFlags.TrailingDisp2);                                   // IF ST GO:H  (176544B) -> 304B
                TwoByte[0x165] = new MapRow(0x0C5, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                    false, false, false, 1, RowFlags.TrailingDisp1);                                   // IF -ST GO:B (176545B) -> 305B
                TwoByte[0x084] = new MapRow(0x0C5, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                    false, false, false, 1, RowFlags.TrailingDisp2);                                   // IF -ST GO:H (176204B) -> 305B

                // ---------------------------------------------------------------
                // G2 (2026-09-04) - LOOP, general step (ND-05.009.4 13.6:
                // `t LOOP <index/rw/t>,<step/r/t>,<limit/r/t>,<displacement>`). Integer entry
                // 000314B: index -> AM#20 (EA1INH keeps EA1 on it), 002273B step -> AM#31 +
                // COND,MZRO (step == 0 -> IOV arm 002330B: S1 |= bit 16, no branch, no
                // write-back, exit 002255B), 002274B limit -> AM#22, 002276B COND,MSGN on the
                // step, 002277B AM#20 := index + step (ST,SAVA = the manual's Z/S from the
                // modified index), then step > 0: 002300B index-limit COND,MSORZ -> LOOPI's
                // 002254B CEOPT tail; step < 0: 002301B COND,MSGN -> LOOPD's 002271B CEOPF
                // tail; both write back through 002323B/002324B into the item-83 exit.
                // F twin 000315B (EX,SUM/EX,DIFF, F LOOPI/LOOPD collects 002243B/002260B);
                // D twin 000316B (three DoublePair deliveries, least reads of ops 2/3 at
                // AA,EA2+4 - CHECK the engine's EA2 tracking before enabling the D rows).
                // Opcodes per Loop.cs / instructions.json: :B 0xFD2D BY, 2E H, 2F W, 30 F,
                // 31 D; :H 0xFD32 BY, 33 H, 34 W, 35 F, 36 D. The functional Loop.cs never
                // writes the status bits (the manual and the words do): RunBoth only on
                // cases whose result flags equal a zero seed.
                // ---------------------------------------------------------------
                TwoByte[0x12D] = new MapRow(0x0CC, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                    false, false, true, 3, RowFlags.DestFirstOperand | RowFlags.TrailingDisp1);        // BY LOOP:B (176455B) -> 314B
                TwoByte[0x12E] = new MapRow(0x0CC, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                    false, false, true, 3, RowFlags.DestFirstOperand | RowFlags.TrailingDisp1);        // H LOOP:B  (176456B) -> 314B
                TwoByte[0x12F] = new MapRow(0x0CC, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                    false, false, true, 3, RowFlags.DestFirstOperand | RowFlags.TrailingDisp1);        // W LOOP:B  (176457B) -> 314B
                TwoByte[0x132] = new MapRow(0x0CC, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                    false, false, true, 3, RowFlags.DestFirstOperand | RowFlags.TrailingDisp2);        // BY LOOP:H (176462B) -> 314B
                TwoByte[0x133] = new MapRow(0x0CC, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, false,
                    false, false, true, 3, RowFlags.DestFirstOperand | RowFlags.TrailingDisp2);        // H LOOP:H  (176463B) -> 314B
                TwoByte[0x134] = new MapRow(0x0CC, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                    false, false, true, 3, RowFlags.DestFirstOperand | RowFlags.TrailingDisp2);        // W LOOP:H  (176464B) -> 314B
                TwoByte[0x130] = new MapRow(0x0CD, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                    false, false, true, 3, RowFlags.DestFirstOperand | RowFlags.TrailingDisp1);        // F LOOP:B  (176460B) -> 315B
                TwoByte[0x135] = new MapRow(0x0CD, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                    false, false, true, 3, RowFlags.DestFirstOperand | RowFlags.TrailingDisp2);        // F LOOP:H  (176465B) -> 315B
                                                                                                       // D LOOP - entry verified; engine EA2 plumbing for the ops-2/3 least reads unchecked.
                TwoByte[0x131] = new MapRow(0x0CE, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                    false, false, true, 3, RowFlags.DestFirstOperand | RowFlags.TrailingDisp1 | RowFlags.DoublePair);  // D LOOP:B (176461B) -> 316B
                TwoByte[0x136] = new MapRow(0x0CE, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                    false, false, true, 3, RowFlags.DestFirstOperand | RowFlags.TrailingDisp2 | RowFlags.DoublePair);  // D LOOP:H (176466B) -> 316B

                // ---------------------------------------------------------------
                // G2 (2026-09-04) - the BI / F / D members of COMP, COMP2 and TEST
                // (ND-05.009.4 10.9-10.11), entries 000022B-000037B in catalog order.
                // BIn COMP 000022B: `AND A,AM#0 B,BM#0 ORA TYP,BY COND,MZRO` (Rn bit 0) ->
                // 001123B AM#20 := 0/1, JSR 001441B (operand byte AND 1<<BMR -> AM#21),
                // 001124B `A-B-1 CRY,ONE A,AM#20 B,AM#21 ST,SAVAC JMPMAP`.
                // F COMP2 000031B: op1 -> AM#20, 001131B `A,AM#20 ORB TYP,F EX,DIFF SAVF`.
                // D COMP2 000032B: the D DIV3 DoublePair skeleton (000124B/001322B/001323B)
                // with EX,DIFF at 001134B and no result.
                // F TEST 000035B: op -> AM#20, 001137B `A,AM#20 B,AM#5(0.0) EX,DIFF SAVF`.
                // D TEST 000036B: most by ORB + least at EA1+4, 001140B least by the second
                // ORB, 001141B pair - 0.0 DOUBLE EX,DIFF SAVF. (000037B is the one-delivery
                // twin of the same instruction - see the report's section 7.)
                // ---------------------------------------------------------------
                AddRange(TwoByte, 0x018, 0x01B, new MapRow(0x012, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true,
                    false, false, false, 1, RowFlags.BitOperand));                                      // BIn COMP (176030B) -> 022B
                SingleByte[0x2F] = new MapRow(0x019, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                    false, false, false, 2, RowFlags.None);                                             // F COMP2 (057B) -> 031B
                SingleByte[0x40] = new MapRow(0x01A, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                    false, false, false, 2, RowFlags.DoublePair);                                       // D COMP2 (100B) -> 032B
                SingleByte[0x45] = new MapRow(0x01D, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false);   // F TEST (105B) -> 035B
                SingleByte[0x46] = new MapRow(0x01E, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                    false, false, false, 1, RowFlags.DoublePair);                                       // D TEST (106B) -> 036B
                                                                                                        // BI COMP2 (176025B) -> 000027B. The note here used to read "DO NOT ENABLE until
                                                                                                        // the prefetch reloads BMR per BI operand (001441B reads A,BMR for OPERAND 2)".
                                                                                                        // THAT CAPABILITY LANDED 2026-09-21 (BMR now follows the presented operand at the
                                                                                                        // PRF,PCONT step - see BiMoveOracleTests for the proof out of BI SWAP's own body),
                                                                                                        // so the blocker is gone and the row is live. The whole instruction, read end to
                                                                                                        // end, is the same two-operand BMR shape:
                                                                                                        //   000027B  AND A,BMR ORB TYP,BY SET COND,MZRO JMP 001126   op1's byte AND op1's mask
                                                                                                        //   001126B  C,ALU T,ADIR F,A+1 D,AM#20 JSR 001441 PRF,PCONT AM#20 := op1's BIT VALUE,
                                                                                                        //                                                            then present op2 (BMR reloads)
                                                                                                        //   001441B  AND A,BMR ORB TYP,BY SET COND,MZRO              op2's byte AND op2's mask
                                                                                                        //   001442B  C,ALU T,ADIR F,A+1 D,AM#21 POPRET               AM#21 := op2's BIT VALUE
                                                                                                        //   001127B  A-B-1 CRY,ONE A,AM#20 B,AM#21 JMPMAP ST,SAVA    compare the two bits
                                                                                                        // The PRF,PCONT sitting BETWEEN the two `A,BMR` reads is exactly the per-operand
                                                                                                        // reload; with a single latched BMR operand 2's bit would be tested with operand
                                                                                                        // 1's mask. No destination - the instruction only sets status, hence the false.
                TwoByte[0x015] = new MapRow(0x017, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                    false, false, false, 2, RowFlags.BitOperand);                                   // BI COMP2 (176025B) -> 027B

                // ---------------------------------------------------------------
                // G2 (2026-09-04) - F SET1 and D SET1 (ND-05.009.4 10.18). F SET1 000150B:
                // `ALU,BDIR B,AM#6(+1.0) ORD MEM,WR4 JMPMAP ST,SAVA` - the int SET1 000147B
                // shape with the +1.0 constant (the map doc's 000153B is the D register twin,
                // it carries DOUBLE). D SET1 000151B/000152B: +1.0 most through the OR'ed
                // request, 0 least by an explicit MEM,WR4 at AA,EA1+4 - the same two-word
                // shape as Dn =: 000012B/000013B and D STZ 000143B/000144B (all unmapped so
                // far): oracle the MEMORY form before trusting a register destination.
                // ---------------------------------------------------------------
                SingleByte[0x47] = new MapRow(0x068, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                    false, false, true);                                                                // F SET1 (107B) -> 150B
                TwoByte[0x089] = new MapRow(0x069, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                    false, false, true, 1, RowFlags.None, MapRow.DestTypDouble);                        // D SET1 (176211B) -> 151B
            }

            // ================= G3-INTARITH =================
            {

                // G3 (2026-09-04) - Fn/Dn NEG and ABS: one opcode serves F and D (the sign lives in AM#n bit 31).
                // 000041B `ORA D,AM#20 SET COND,MZRO JMP 1143B`; 001143B flips bit 31 unless Rn == 0, 001144B sets C for zero.
                AddRange(SingleByte, 0x94, 0x97, new MapRow(0x021, MapGrade.SemanticVerified, OperandShape.None, TypF, true));     // Fn/Dn NEG (224B+) -> 041B
                                                                                                                                   // 000046B `ALU,ANDCB A,AM#0 B,BM#37 ORA ORD JMPMAP ST,SAVA` = clear the sign bit.
                AddRange(TwoByte, 0x30C, 0x30F, new MapRow(0x026, MapGrade.SemanticVerified, OperandShape.None, TypF, true));      // Fn/Dn ABS (177414B+) -> 046B

                // BYn/Hn * share the Wn * entry 000057B through ORT (the +/- precedent: 047B/053B).
                AddRange(TwoByte, 0x044, 0x047, new MapRow(0x02F, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true));  // BYn * (176104B) -> 057B
                AddRange(TwoByte, 0x048, 0x04B, new MapRow(0x02F, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, true));  // Hn *  (176110B) -> 057B
                                                                                                                                          // BYn/Hn /: the other two members of the 063B/064B/065B triple (DZ clamp 001207B BM#7 TYP,BY / 001211B BM#17 TYP,HW).
                AddRange(TwoByte, 0x04C, 0x04F, new MapRow(0x033, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true)); // BYn / (176114B) -> 063B
                AddRange(TwoByte, 0x050, 0x053, new MapRow(0x034, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, true)); // Hn /  (176120B) -> 064B
                                                                                                                                         // Dn /: the D twin of Fn / (066B) - least fetch 067B falls into 070B (DOUBLE EX,ARMULA) -> 1277B..1302B; DZ arm 1304B-1306B.
                AddRange(SingleByte, 0xE8, 0xEB, new MapRow(0x037, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true, false, false, false, 1, RowFlags.DoubleXbl)); // Dn / (350B+) -> 067B

                // F DECR = F INCR (155B) with the -1.0 constant AM#4; same collect 001110B.
                TwoByte[0x08E] = new MapRow(0x071, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false, false, false, true);   // F DECR (176216B) -> 161B
                                                                                                                                               // D INCR / D DECR (memory form): least fetch at EA1+4, 001431B/001432B DOUBLE EX,SUM with +1.0/-1.0, collect 001106B/001107B.
                                                                                                                                               // The register forms are separate one-word entries 000157B/000163B - see the G3 report section 6.
                TwoByte[0x08B] = new MapRow(0x06E, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false, false, false, true, 1, RowFlags.DoubleXbl, MapRow.DestTypDouble); // D INCR (176213B) -> 156B
                TwoByte[0x08F] = new MapRow(0x072, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false, false, false, true, 1, RowFlags.DoubleXbl, MapRow.DestTypDouble); // D DECR (176217B) -> 162B

                // Fn/Dn REM `<x/r>,<y/r>,<q/w>`: q := int(x/y) written at EA2 (002077B/002121B), Rn := x - q*y by ORD last (002101B/002124B) - the UDIV two-ORD shape.
                AddRange(TwoByte, 0x258, 0x25B, new MapRow(0x0A6, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true, false, false, true, 3, RowFlags.RegisterFieldDest));                       // Fn REM (177130B) -> 246B
                AddRange(TwoByte, 0x25C, 0x25F, new MapRow(0x0A7, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true, false, false, true, 3, RowFlags.RegisterFieldDest | RowFlags.DoublePair)); // Dn REM (177134B) -> 247B

                // BIn AND/OR/XOR: Rn bit 0 (000164B/166B/170B) op the operand bit (001441B A,BMR ORB) -> Rn := 0/1 (001443B ORD TYP,BY).
                AddRange(TwoByte, 0x1CC, 0x1CF, new MapRow(0x074, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true, false, false, false, 1, RowFlags.BitOperand)); // BIn AND (176714B) -> 164B
                AddRange(TwoByte, 0x1F8, 0x1FB, new MapRow(0x076, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true, false, false, false, 1, RowFlags.BitOperand)); // BIn OR  (176770B) -> 166B
                AddRange(TwoByte, 0x1FC, 0x1FF, new MapRow(0x078, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true, false, false, false, 1, RowFlags.BitOperand)); // BIn XOR (176774B) -> 170B

                // SETE/CLTE: BY bit number -> BMR; OTE word OR / ANDCA the one-hot (012563B/012565B); TEMM check 012533B; IOV 005224B.
                TwoByte[0x139] = new MapRow(0x0E3, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false);   // SETE (176471B) -> 343B
                TwoByte[0x13A] = new MapRow(0x0E4, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false);   // CLTE (176472B) -> 344B

                // BP: S1 |= bit 20 (BPT); 003012B/003013B add S2 bit 1 (IIC) when TE bit 20 is clear.
                SingleByte[0x02] = new MapRow(0x129, MapGrade.SemanticVerified, OperandShape.None, TypW, false);           // BP (002B) -> 451B

                // PSUM (bonus): Rn := Rn + x*y. Integer entry 000261B carries ORT (BY/H/W share); 002143B EX,MUL + 002145B A+B ORA ORD.
                AddRange(TwoByte, 0x0F8, 0x0FB, new MapRow(0x0B1, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true, false, false, false, 2, RowFlags.None));      // BYn PSUM (176370B) -> 261B
                AddRange(TwoByte, 0x0FC, 0x0FF, new MapRow(0x0B1, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, true, false, false, false, 2, RowFlags.None));      // Hn PSUM  (176374B) -> 261B
                AddRange(TwoByte, 0x100, 0x103, new MapRow(0x0B1, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true, false, false, false, 2, RowFlags.None));       // Wn PSUM  (176400B) -> 261B
                AddRange(TwoByte, 0x104, 0x107, new MapRow(0x0B2, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true, false, false, false, 2, RowFlags.None));       // Fn PSUM  (176404B) -> 262B
                AddRange(TwoByte, 0x108, 0x10B, new MapRow(0x0B3, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true, false, false, false, 2, RowFlags.DoublePair)); // Dn PSUM  (176410B) -> 263B
            }

            // ================= G4-INDEXADDR =================
            {

                // LIND `tn LIND <index/r/t>,<lower/r/t>,<upper/r/t>` -> 000264B (ORB ORT x3, ORD at 002165B, K/IX)
                AddRange(SingleByte, 0xAC, 0xAF, new MapRow(0x0B4, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true, false, false, false, 3, RowFlags.None));   // Wn LIND (254B+) -> 264B
                AddRange(TwoByte, 0x10C, 0x10F, new MapRow(0x0B4, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true, false, false, false, 3, RowFlags.None));  // BYn LIND (176414B+) -> 264B
                AddRange(TwoByte, 0x110, 0x113, new MapRow(0x0B4, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, true, false, false, false, 3, RowFlags.None));  // Hn LIND (176420B+) -> 264B

                // CIND `tn CIND <index>,<lower>,<upper>` -> 000265B (IX := 0, ORB ORT x3, ORA = Rn at 002204B, ORD at 002212B)
                AddRange(SingleByte, 0xB0, 0xB3, new MapRow(0x0B5, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true, false, false, false, 3, RowFlags.None));   // Wn CIND (260B+) -> 265B
                AddRange(TwoByte, 0x114, 0x117, new MapRow(0x0B5, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true, false, false, false, 3, RowFlags.None));  // BYn CIND (176424B+) -> 265B
                AddRange(TwoByte, 0x118, 0x11B, new MapRow(0x0B5, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, true, false, false, false, 3, RowFlags.None));  // Hn CIND (176430B+) -> 265B

                // CHAIN `Wn CHAIN <address/aa/W>,<offset/r/W>,<levels/r/W>` -> 000372B (DLADDR for op 1, ORB for ops 2-3, ORD at 005350B)
                AddRange(TwoByte, 0x16C, 0x16F, new MapRow(0x0FA, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true, false, false, false, 3, RowFlags.FirstOperandAddressOnly));   // Wn CHAIN (176554B+) -> 372B
                                                                                                                                                                                                    //   op 1 is address-only (never read by ORB) - see section 4's engine note if the prefetch needs a flag for that.

                // IXI `tn IXI <i/r/t>,<j/r/t>` -> 000227B/000231B/000233B (one entry per type: the saturation constant differs)
                AddRange(TwoByte, 0x0C8, 0x0CB, new MapRow(0x097, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true, false, false, false, 2, RowFlags.None));  // BYn IXI (176310B+) -> 227B
                AddRange(TwoByte, 0x0CC, 0x0CF, new MapRow(0x099, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, true, false, false, false, 2, RowFlags.None));  // Hn IXI  (176314B+) -> 231B
                AddRange(TwoByte, 0x0D0, 0x0D3, new MapRow(0x09B, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true, false, false, false, 2, RowFlags.None));   // Wn IXI  (176320B+) -> 233B

                // AXI `tn AXI <a/r/t>,<i/r/W>` -> 000225B (F) / 000226B (D); op 2 is a WORD whatever the type (manual §12.1)
                AddRange(TwoByte, 0x0C0, 0x0C3, new MapRow(0x095, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true, false, false, false, 2, RowFlags.WordOperandsAfterFirst));                        // Fn AXI (176300B+) -> 225B
                AddRange(TwoByte, 0x0C4, 0x0C7, new MapRow(0x096, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true, false, false, false, 2, RowFlags.DoublePair | RowFlags.WordOperandsAfterFirst, MapRow.DestTypDouble)); // Dn AXI (176304B+) -> 226B
                                                                                                                                                                                                                                             //   The DoublePair + WordOperandsAfterFirst combination has not been used together before: op 1 is the
                                                                                                                                                                                                                                             //   two-step D delivery (000226B most + 001617B least), op 2 a plain W. Integrator to confirm the flags compose.

                // D-typed load-address forms - address-only entries shared with the W forms; post-index scale 8 NOT modeled yet
                TwoByte[0x0B2] = new MapRow(0x127, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false);                // D RLADDR (176262B) -> 447B  (scale 8 gap)
                TwoByte[0x138] = new MapRow(0x128, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false);                // D BLADDR (176470B) -> 450B  (scale 8 gap)
                AddRange(TwoByte, 0x22C, 0x22F, new MapRow(0x122, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true)); // Dn LADDR (177054B+) -> 442B (scale 8 gap; ORD-to-Wn routing assumed)
            }

            // ================= G5-FLOATCONV =================
            {

                // BI-source row of the type-conversion grid (G5, 2026-09-04): the five words right
                // BEFORE the BY row, 000374B-000400B. Entry = `ALU,AND A,BMR ORB TYP,BY SET COND,MZRO`
                // (the BI TEST shape), continuation = conditional ALU 0 / 1 (or 0.0 / AM#6=1.0) written
                // at the destination width. Opcode - entry = 176110B like every other grid cell.
                TwoByte[0x144] = new MapRow(0x0FC, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                    false, false, true, 2, RowFlags.BitOperand, TypW);                         // BI BYCONV (176504B) -> 374B
                TwoByte[0x145] = new MapRow(0x0FD, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                    false, false, true, 2, RowFlags.BitOperand, TypW);                         // BI HCONV  (176505B) -> 375B
                TwoByte[0x146] = new MapRow(0x0FE, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                    false, false, true, 2, RowFlags.BitOperand, TypW);                         // BI WCONV  (176506B) -> 376B
                TwoByte[0x147] = new MapRow(0x0FF, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                    false, false, true, 2, RowFlags.BitOperand, TypF);                         // BI FCONV  (176507B) -> 377B
                TwoByte[0x148] = new MapRow(0x100, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                    false, false, true, 2, RowFlags.BitOperand, MapRow.DestTypDouble);         // BI DCONV  (176510B) -> 400B

                // *CONR - the rounded converts, 000432B-000441B (G5, 2026-09-04). Same words as the
                // truncating grid cells with EX,CTI -> EX,CTIR (4B) for the integer destinations, and a
                // DOUBLE-then-EX-20B (double-to-single) path for the two ->F cells. Grouped by SOURCE in
                // the store: 432 W->F, 433-435 F->BY/H/W, 436-440 D->BY/H/W (DoubleXbl entry), 441 D->F
                // (DoublePair entry). Tails shared with the grid: 002726 BY, 002732 H, 002736 W, 002770 F.
                TwoByte[0x270] = new MapRow(0x11B, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                    false, false, true, 2, RowFlags.None, TypW);                               // F BYCONR (177160B) -> 433B
                TwoByte[0x272] = new MapRow(0x11C, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                    false, false, true, 2, RowFlags.None, TypW);                               // F HCONR  (177162B) -> 434B
                TwoByte[0x274] = new MapRow(0x11D, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                    false, false, true, 2, RowFlags.None, TypW);                               // F WCONR  (177164B) -> 435B
                TwoByte[0x271] = new MapRow(0x11E, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                    false, false, true, 2, RowFlags.DoubleXbl, TypW);                          // D BYCONR (177161B) -> 436B
                TwoByte[0x273] = new MapRow(0x11F, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                    false, false, true, 2, RowFlags.DoubleXbl, TypW);                          // D HCONR  (177163B) -> 437B
                TwoByte[0x275] = new MapRow(0x120, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                    false, false, true, 2, RowFlags.DoubleXbl, TypW);                          // D WCONR  (177165B) -> 440B
                TwoByte[0x283] = new MapRow(0x11A, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false,
                    false, false, true, 2, RowFlags.None, TypF);                               // W FCONR  (177203B) -> 432B
                TwoByte[0x284] = new MapRow(0x121, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, false,
                    false, false, true, 2, RowFlags.DoublePair, TypF);                         // D FCONR  (177204B) -> 441B

                // SQRT (ND-05.009.4 §12.4) - G5, 2026-09-04. 000235B = Fn SQRT: x -> AM#20, sign-or-zero
                // test, seed (x>>1)+0x20200000, three Newton steps in DOUBLE through the shared 001760B/
                // 001762B subs, EX 20B single delivery to Rn (001731B); negative -> result 0 and S1 bit 11
                // (IVO) at 001734B, zero -> 0 without the trap. 000236B = Dn SQRT: the DoublePair entry
                // (most ORB + least at EA1+4, second ORB at 001736B), five steps, pair delivered by the
                // 001752B `ORD TYP,F DOUBLE XRES EX,SUM` word (the D EXP delivery shape).
                AddRange(TwoByte, 0x0D4, 0x0D7, new MapRow(0x09D, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                    false, false, false, 1, RowFlags.None));                                   // Fn SQRT (176324B+) -> 235B
                AddRange(TwoByte, 0x0D8, 0x0DB, new MapRow(0x09E, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                    false, false, false, 1, RowFlags.DoublePair));                             // Dn SQRT (176330B+) -> 236B

                // POLY (ND-05.009.4 §12.3) - G5, 2026-09-04. 000244B = Fn POLY: x -> AM#20, m -> LC as a
                // BYTE with COND,CONOP (non-constant m -> 002352B = S2 bit 2 illegal operand specifier),
                // Horner loop 002034B-002037B (PRF,FADC + ORB per coefficient, EX,SUM then EX,MUL by x,
                // LCDECR/LCZ), Rn := acc + c0 at 002041B (ORB ORD), FU/FO collected in AL#27 by the
                // 002045B sub and merged into S1 at 002043B after the last operand (the deferred trap).
                // 000245B = Dn POLY: DoublePair x, coefficients least-by-`MEM,RD4 AA,EA1+4 MV,DTOXBL` in
                // the FADC word + most by ORB (002057B/002060B), pair delivered at 002065B.
                // RowFlags.PolyArgs LANDED 2026-09-21, so these are live. op2 is a BY constant
                // count m, m+1 operands of the row type follow, delivered by VALUE on the ORB
                // after each PRF,FADC - see the G5 report 5.3 and the flag's own remarks.
                AddRange(TwoByte, 0x0E0, 0x0E3, new MapRow(0x0A4, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                    false, false, false, 2, RowFlags.PolyArgs));                               // Fn POLY (176340B+) -> 244B
                AddRange(TwoByte, 0x0E4, 0x0E7, new MapRow(0x0A5, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                    false, false, false, 2, RowFlags.PolyArgs | RowFlags.DoublePair));         // Dn POLY (176344B+) -> 245B

                // WPCONV / PWCONV (ND-05.009.4 §17.10 / §17.9) - G5, 2026-09-04. The BCD block 001022B-
                // 001040B (EXUNIT=2, one function code per entry); these are the two whose bodies name the
                // opcode register: 001037B -> 007223B reads Rn by ORA, abs + sign nibble 14B/15B (C/D),
                // BCD fn 27B, then the shared packed-field store tail 007357B-007441B (partial-word mask
                // table 007366B-007376B, MBO -> K). 001040B -> 007232B feeds the field through 007340B/
                // 007354B, converts in 8-digit chunks (007245B LARG = 100 000 000), Rn by ORD at 007255B,
                // K -> O at 007260B, IVO at 007453B. Operand = one implicit two-word BCD descriptor read
                // from the DATA latch at the entry word (no ORB) - NEEDS RowFlags.BcdDescriptor (new),
                // and the BCD unit itself is not modeled yet: the rows dispatch, execution stops honestly.
                // DEFERRED (needs a RowFlags the engine lacks): AddRange(TwoByte, 0x2B8, 0x2BB, new MapRow(0x21F, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true,
                //     false, false, false, 1, RowFlags.BcdDescriptor));                          // Wn WPCONV (177270B+) -> 1037B
                // DEFERRED (needs a RowFlags the engine lacks): AddRange(TwoByte, 0x2BC, 0x2BF, new MapRow(0x220, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true,
                //     false, false, false, 1, RowFlags.BcdDescriptor));                          // Wn PWCONV (177274B+) -> 1040B
            }

            // ================= G6-TRANSCEND =================
            {

                // SIN / ASIN / COS / ACOS / TAN / ATAN / ATAN2 - G6, 2026-09-04. Seven PAIRS at
                // 001046B-001063B, immediately before EXP (001064B); even = F, odd = D
                // (DoublePair). Identified from the words: 2/pi + (pi/2)^n/n! polynomials
                // and the AM#36 quadrant flag (SIN/COS), 1/pi + the 3,5,7,9,11 continued
                // fraction (TAN), the pi / pi/2 / pi/4 quadrant offsets, the atan(k/8) table
                // and the both-zero trap (ATAN2; ATAN = ATAN2 with den 1.0), sqrt(1-x^2)
                // through the SQRT subroutines then the atan2 core (ASIN/ACOS). See
                // $RETRO_REPOS\ND500UC\docs\opcode-map-fill\G6-TRANSCEND-2026-09-04.md.
                AddRange(TwoByte, 0x358, 0x35B, new MapRow(0x226, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                    false, false, false, 1, RowFlags.None));        // Fn SIN   (177530B+) -> 1046B   [row A1]
                AddRange(TwoByte, 0x384, 0x387, new MapRow(0x227, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                    false, false, false, 1, RowFlags.DoublePair));  // Dn SIN   (177604B+) -> 1047B   [row A2]
                AddRange(TwoByte, 0x35C, 0x35F, new MapRow(0x228, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                    false, false, false, 1, RowFlags.None));        // Fn ASIN  (177534B+) -> 1050B   [row B1]
                AddRange(TwoByte, 0x388, 0x38B, new MapRow(0x229, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                    false, false, false, 1, RowFlags.DoublePair));  // Dn ASIN  (177610B+) -> 1051B   [row B2]
                AddRange(TwoByte, 0x360, 0x363, new MapRow(0x22A, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                    false, false, false, 1, RowFlags.None));        // Fn COS   (177540B+) -> 1052B   [row C1]
                AddRange(TwoByte, 0x38C, 0x38F, new MapRow(0x22B, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                    false, false, false, 1, RowFlags.DoublePair));  // Dn COS   (177614B+) -> 1053B   [row C2]
                AddRange(TwoByte, 0x364, 0x367, new MapRow(0x22C, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                    false, false, false, 1, RowFlags.None));        // Fn ACOS  (177544B+) -> 1054B   [row D1]
                AddRange(TwoByte, 0x390, 0x393, new MapRow(0x22D, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                    false, false, false, 1, RowFlags.DoublePair));  // Dn ACOS  (177620B+) -> 1055B   [row D2]
                AddRange(TwoByte, 0x368, 0x36B, new MapRow(0x22E, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                    false, false, false, 1, RowFlags.None));        // Fn TAN   (177550B+) -> 1056B   [row E1]
                AddRange(TwoByte, 0x394, 0x397, new MapRow(0x22F, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                    false, false, false, 1, RowFlags.DoublePair));  // Dn TAN   (177624B+) -> 1057B   [row E2]
                AddRange(TwoByte, 0x36C, 0x36F, new MapRow(0x230, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                    false, false, false, 1, RowFlags.None));        // Fn ATAN  (177554B+) -> 1060B   [row F1]
                AddRange(TwoByte, 0x398, 0x39B, new MapRow(0x231, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                    false, false, false, 1, RowFlags.DoublePair));  // Dn ATAN  (177630B+) -> 1061B   [row F2]
                AddRange(TwoByte, 0x370, 0x373, new MapRow(0x232, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                    false, false, false, 2, RowFlags.None));        // Fn ATAN2 <num>,<den> (177560B+) -> 1062B   [row G1]
                AddRange(TwoByte, 0x39C, 0x39F, new MapRow(0x233, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                    false, false, false, 2, RowFlags.DoublePair));  // Dn ATAN2 <num>,<den> (177634B+) -> 1063B   [row G2]

                // SQRT - G6, 2026-09-04. Found through the Newton subroutines 001760B/001762B/
                // 001765B that ASIN/ACOS share; negative -> S1 bit 11 + 0, zero -> 0.
                AddRange(TwoByte, 0x0D4, 0x0D7, new MapRow(0x09D, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                    false, false, false, 1, RowFlags.None));        // Fn SQRT  (176324B+) -> 235B    [row H1]
                AddRange(TwoByte, 0x0D8, 0x0DB, new MapRow(0x09E, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                    false, false, false, 1, RowFlags.DoublePair));  // Dn SQRT  (176330B+) -> 236B    [row H2]
            }

            // ================= G7-STRINGS =================
            {

                // G7 STRINGS (2026-09-04): the rest of the 36-word STRING block 000665B-000730B.
                // Every entry is the same descriptor-fetch word (count ORB'd as a 32-bit WORD, base
                // read at EA1+4) - the SMOVE-shape TypW rule. Bodies and traces: G7-STRINGS-2026-09-04.md.
                TwoByte[0x172] = new MapRow(0x1BA, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 4, RowFlags.ByteOperandsAfterSecond); // BY SMVWH (176562B) -> 672B  ops 3,4 are BY (see 5.1)
                TwoByte[0x173] = new MapRow(0x1BB, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 4, RowFlags.ByteOperandsAfterSecond); // BY SMVUN (176563B) -> 673B  ops 3,4 are BY
                TwoByte[0x174] = new MapRow(0x1BC, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 3, RowFlags.TableOperandLast); // BY SMVTR (176564B) -> 674B  op 3 = table ADDRESS (B,EA1 at 003624B)
                TwoByte[0x175] = new MapRow(0x1BD, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 3, RowFlags.TableOperandLast); // BY SMVTU (176565B) -> 675B  op 3 = table ADDRESS (B,EA1 at 003660B)
                TwoByte[0x176] = new MapRow(0x1BE, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 3, RowFlags.None); // BI SMOVN (176566B) -> 676B  op 3 = m (W, ORB at 003736B)
                TwoByte[0x177] = new MapRow(0x1BF, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 3, RowFlags.None); // BY SMOVN (176567B) -> 677B
                TwoByte[0x178] = new MapRow(0x1C0, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 3, RowFlags.None); // H SMOVN  (176570B) -> 700B
                TwoByte[0x179] = new MapRow(0x1C1, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 3, RowFlags.None); // W SMOVN  (176571B) -> 701B
                TwoByte[0x17A] = new MapRow(0x1C1, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 3, RowFlags.None); // F SMOVN  (176572B) -> 701B (shares the one 4IX body, as F SMOVE)
                TwoByte[0x17B] = new MapRow(0x1C2, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 3, RowFlags.None); // D SMOVN  (176573B) -> 702B (8IX body 004067B)
                AddRange(TwoByte, 0x194, 0x197, new MapRow(0x1C8, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true, false, false, false, 2, RowFlags.None)); // BIn SFILLN (176624B) -> 710B  op 2 = m (W, ORB at 004214B); Rn by ORA
                AddRange(TwoByte, 0x198, 0x19B, new MapRow(0x1C9, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true, false, false, false, 2, RowFlags.None)); // BYn SFILLN (176630B) -> 711B
                AddRange(TwoByte, 0x19C, 0x19F, new MapRow(0x1CA, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true, false, false, false, 2, RowFlags.None)); // Hn SFILLN  (176634B) -> 712B
                AddRange(TwoByte, 0x1A0, 0x1A3, new MapRow(0x1CB, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true, false, false, false, 2, RowFlags.None)); // Wn SFILLN  (176640B) -> 713B
                AddRange(TwoByte, 0x1A4, 0x1A7, new MapRow(0x1CB, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true, false, false, false, 2, RowFlags.None)); // Fn SFILLN  (176644B) -> 713B (shares W; TypF so ORA reads AM#n - see 5.3)
                AddRange(TwoByte, 0x1A8, 0x1AB, new MapRow(0x1CC, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true, false, false, false, 2, RowFlags.None)); // Dn SFILLN  (176650B) -> 714B (8IX body 004247B; D register path as Dn SFILL)
                TwoByte[0x1AC] = new MapRow(0x1CD, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 2, RowFlags.None); // BY SCOMP  (176654B) -> 715B
                TwoByte[0x1AD] = new MapRow(0x1CE, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 3, RowFlags.None); // BY SCOTR  (176655B) -> 716B  op 3 = table ADDRESS (B,EA2 at 004344B - see 5.2)
                TwoByte[0x1BE] = new MapRow(0x1CF, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 3, RowFlags.None); // BY SCOPA  (176676B) -> 717B  op 3 = BY pad
                TwoByte[0x1BF] = new MapRow(0x1D0, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 4, RowFlags.None); // BY SCOPT  (176677B) -> 720B  op 3 = table ADDRESS (B,EA1 at 004437B), op 4 = BY pad
                TwoByte[0x1AE] = new MapRow(0x1D1, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 2, RowFlags.None); // BY SSKIP  (176656B) -> 721B  op 2 = BY test
                TwoByte[0x1AF] = new MapRow(0x1D2, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 2, RowFlags.None); // BI SLOCA  (176657B) -> 722B  op 2 = BI test (A,BMR at 004522B - see 5.4)
                TwoByte[0x1B0] = new MapRow(0x1D3, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 2, RowFlags.None); // BY SLOCA  (176660B) -> 723B  op 2 = BY test
                TwoByte[0x1B1] = new MapRow(0x1D4, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 3, RowFlags.TableOperandLast | RowFlags.SecondOperandByte); // BY SSCAN  (176661B) -> 724B  op 2 = BY mask, op 3 = table ADDRESS (B,EA1 at 004551B)
                TwoByte[0x1B2] = new MapRow(0x1D5, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 3, RowFlags.TableOperandLast | RowFlags.SecondOperandByte); // BY SSPAN  (176662B) -> 725B  same shape as SSCAN (004563B)
                TwoByte[0x1B3] = new MapRow(0x1D6, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 2, RowFlags.None); // BY SMATCH (176663B) -> 726B
            }

            // ================= G8-PACKEDSYS =================
            {

                // ---------------------------------------------------------------
                // G8 (2026-09-04) - PSUM `tn PSUM <x>,<y>` (ND-05.009.4 §11.20, Ref. 56):
                // Rn := <x> * <y> + Rn. Entries 261B/262B/263B follow MULAD's 256B/257B/260B
                // with the same type split: int (ORT) / F / D. 000261B `D,AM#20 ORB ORT
                // PRF,PCONT JMP 2143B`; 002143B `A,AM#20 ORB ORT EX,MUL SINGLE XRES COND,MFO
                // SET` (product -> AM#20); 002145B `ALU,A+B ORA B,AM#20 ORD ORT JMPMAP PRF,EOP
                // ST,SAVA` (Rn := Rn + product; overflow arm 002146B -> 005220B). F: 000262B ->
                // 002147B EX,MUL TYP,F / 002151B EX,SUM ORA ORD. D: 000263B op1 most ORB + least
                // ORB (002155B), op2 least at EA1+4 MV,DTOXBL (002156B) + most ORB (002157B
                // EX,MUL DOUBLE) - the D DIV3 delivery (RowFlags.DoublePair); 002161B EX,SUM
                // DOUBLE ORA ORD. See docs\opcode-map-fill\G8-PACKEDSYS-2026-09-04.md §4.
                // ---------------------------------------------------------------
                AddRange(TwoByte, 0x0F8, 0x0FB, new MapRow(0x0B1, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true,
                    false, false, false, 2, RowFlags.None));                                          // BYn PSUM (176370B+) -> 261B
                AddRange(TwoByte, 0x0FC, 0x0FF, new MapRow(0x0B1, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypHw, true,
                    false, false, false, 2, RowFlags.None));                                          // Hn PSUM (176374B+) -> 261B
                AddRange(TwoByte, 0x100, 0x103, new MapRow(0x0B1, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true,
                    false, false, false, 2, RowFlags.None));                                          // Wn PSUM (176400B+) -> 261B
                AddRange(TwoByte, 0x104, 0x107, new MapRow(0x0B2, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                    false, false, false, 2, RowFlags.None));                                          // Fn PSUM (176404B+) -> 262B
                AddRange(TwoByte, 0x108, 0x10B, new MapRow(0x0B3, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypF, true,
                    false, false, false, 2, RowFlags.DoublePair));                                    // Dn PSUM (176410B+) -> 263B

                // ---------------------------------------------------------------
                // G8 - RDUS `tn RDUS <source/r/t>` (§16.25, "load bypassing cache", Ref. 227).
                // Entry words 366B-371B: `A,XD,MMOD D,AM#27 SET COND,DATOP JMP 5402B/5410B`
                // (save MMOD, latch "operand is a data operand"). Body 005410B-005415B: non-data
                // operand -> 005225B (S2 |= BM#2, IOS trap); MMOD |= bit 3; `MEM,RD ORMEM
                // PASSAA AA,EA1` (width from the instruction type - ORMEM is the ONLY bit that
                // differs from the BI body's MEM,RD1); `B,DATA ORD ORT ST,SAVA`; MMOD restored.
                // BI body 005402B-005407B: MEM,RD1 at EA1, `AND A,BMR B,DATA`, Rn := 0/1. The
                // three BY/H/W entry words are identical, so their order is FamilyInferred.
                // ---------------------------------------------------------------
                AddRange(TwoByte, 0x2A0, 0x2A3, new MapRow(0x0F6, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, true,
                    false, false, false, 1, RowFlags.BitOperand));                                    // BIn RDUS (177240B+) -> 366B
                AddRange(TwoByte, 0x2A4, 0x2A7, new MapRow(0x0F7, MapGrade.FamilyInferred, OperandShape.GeneralOperand, TypBy, true)); // BYn RDUS (177244B+) -> 367B
                AddRange(TwoByte, 0x2A8, 0x2AB, new MapRow(0x0F8, MapGrade.FamilyInferred, OperandShape.GeneralOperand, TypHw, true)); // Hn RDUS  (177250B+) -> 370B
                AddRange(TwoByte, 0x2AC, 0x2AF, new MapRow(0x0F9, MapGrade.FamilyInferred, OperandShape.GeneralOperand, TypW, true));  // Wn RDUS  (177254B+) -> 371B

                // BY TSET (176500B, 16.3) -> 373B, body 005357B-005372B: the halfword the byte is in is read, the byte becomes all ones, and the
                // halfword is written back, with MMOD bits 2 (lock until write) and 3 (data do not use cache) on. SystemInstructionTests.TestAndSet.
                TwoByte[0x140] = new MapRow(0x0FB, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypBy, false,
                    false, false, true, 1, RowFlags.None);                                            // BY TSET (176500B) -> 373B

                // ---------------------------------------------------------------
                // G8 - the packed-decimal block 1022B-1040B (ND-05.009.4 ch.17). Fifteen
                // identical entry words `ALU,AND A,XD,SARG(37) B,DATA D,AM#20 TYP,BY SET
                // COND,MZRO K,1IFZ W,IOEPM BCD EX,<code> JMP <body>`: FW from descriptor word 1
                // (read from the DATA latch, no ORB), FW==0 -> descriptor-range trap arm
                // 007442B-007451B. Bodies: 007170B (3 operands: PADD/PSUB/PMPY and R),
                // 007176B (PSHIFT/R), 007201B (PCOMP), 007215B (PPACK/R: ASCII reader 007345B),
                // 007220B (PUPACK/R: ASCII writer 007400B), 007223B (WPCONV: ORA register
                // source, sign nibble 14B/15B), 007232B (PWCONV: ORD register result, 10^8
                // fold, integer-overflow tail). Operand type W = descriptor word 1; the
                // microcode reads word 2 at EA1+4 itself. Pair order (base, rounded) and the
                // ADD/SUB/MPY order among the three 007170B pairs are FamilyInferred (§3.4/3.5).
                // NOTE: the BCD unit (EXUNIT=2) is not modeled - these entries stop at the
                // first BCD word until it is. Also see §3.6 on the DATA-latch delivery shape.
                // ---------------------------------------------------------------
                TwoByte[0x2B0] = new MapRow(0x212, MapGrade.FamilyInferred, OperandShape.GeneralOperand, TypW, false, false, false, false, 3, RowFlags.DescriptorToData); // PADD    (177260B) -> 1022B
                TwoByte[0x285] = new MapRow(0x213, MapGrade.FamilyInferred, OperandShape.GeneralOperand, TypW, false, false, false, false, 3, RowFlags.DescriptorToData); // PADDR   (177205B) -> 1023B
                TwoByte[0x2B1] = new MapRow(0x214, MapGrade.FamilyInferred, OperandShape.GeneralOperand, TypW, false, false, false, false, 3, RowFlags.DescriptorToData); // PSUB    (177261B) -> 1024B
                TwoByte[0x286] = new MapRow(0x215, MapGrade.FamilyInferred, OperandShape.GeneralOperand, TypW, false, false, false, false, 3, RowFlags.DescriptorToData); // PSUBR   (177206B) -> 1025B
                TwoByte[0x2B2] = new MapRow(0x216, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 2, RowFlags.DescriptorToData); // PSHIFT  (177262B) -> 1026B
                TwoByte[0x287] = new MapRow(0x217, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 2, RowFlags.DescriptorToData); // PSHIFTR (177207B) -> 1027B
                TwoByte[0x2B3] = new MapRow(0x218, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 2, RowFlags.DescriptorToData); // PCOMP (177263B) -> 1030B
                TwoByte[0x2B4] = new MapRow(0x219, MapGrade.FamilyInferred, OperandShape.GeneralOperand, TypW, false, false, false, false, 3, RowFlags.DescriptorToData); // PMPY    (177264B) -> 1031B
                TwoByte[0x291] = new MapRow(0x21A, MapGrade.FamilyInferred, OperandShape.GeneralOperand, TypW, false, false, false, false, 3, RowFlags.DescriptorToData); // PMPYR   (177221B) -> 1032B
                TwoByte[0x2B5] = new MapRow(0x21B, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 2, RowFlags.DescriptorToData); // PPACK   (177265B) -> 1033B
                TwoByte[0x292] = new MapRow(0x21C, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 2, RowFlags.DescriptorToData); // PPACKR  (177222B) -> 1034B
                TwoByte[0x2B6] = new MapRow(0x21D, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 2, RowFlags.DescriptorToData); // PUPACK  (177266B) -> 1035B
                TwoByte[0x293] = new MapRow(0x21E, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, false, false, false, false, 2, RowFlags.DescriptorToData); // PUPACKR (177223B) -> 1036B
                                                                                                                                                                            // REVERTED 2026-09-04 (A5, verdict 1 - the row shape is wrong).
                                                                                                                                                                            // WPCONV/PWCONV read a TWO-WORD BCD descriptor through B,DATA at
                                                                                                                                                                            // the entry word and never ORB it, so a plain GeneralOperand row
                                                                                                                                                                            // cannot feed them; G5's deferred RowFlags.BcdDescriptor form above
                                                                                                                                                                            // is the right shape. Left UNMAPPED on purpose: a wrong row executes
                                                                                                                                                                            // silently while an unmapped opcode traps loudly, and this campaign
                                                                                                                                                                            // reverts a row judged wrong rather than patching it. The golden file
                                                                                                                                                                            // is not an oracle here either - all 72 vectors seed a1-a4 for a Wn
                                                                                                                                                                            // instruction, so i1 is 0 throughout.
                                                                                                                                                                            // AddRange(TwoByte, 0x2B8, 0x2BB, new MapRow(0x21F, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true,
                                                                                                                                                                            // false, false, false, 1, RowFlags.None));                                          // Wn WPCONV (177270B+) -> 1037B
                                                                                                                                                                            // AddRange(TwoByte, 0x2BC, 0x2BF, new MapRow(0x220, MapGrade.SemanticVerified, OperandShape.GeneralOperand, TypW, true,
                                                                                                                                                                            // false, false, false, 1, RowFlags.None));                                          // Wn PWCONV (177274B+) -> 1040B
            }


            // The grid's DESTINATION types (see MapRow.DestTyp): the ->F and ->D
            // cells write a float register, everything else X#n. Per opcode row
            // the destination order is the type order with the source removed
            // (BI, BY, H, W, F, D), so the float cells are the last one (->F) of
            // the D row, the last one (->D) of the F row and the last two of the
            // BY/H/W rows.
            // A ->D destination is DestTyp 4 (MapRow.DestTypDouble): its two ORD
            // half writes land in order, most then least (F DCONV's 002737B then
            // 002740B are two plain `ORD TYP,F` / `ORD` words with no BSEL=704).
            for (int i = 0x149; i <= 0x161; i++)
            {
                if (TwoByte[i].Grade == MapGrade.Unmapped) continue;
                bool doubleDest = i == 0x14D || i == 0x152 || i == 0x157 || i == 0x15C;   // BY/H/W/F ->D
                bool floatDest = i == 0x14C                            // BY ->F
                    || i == 0x151                                     // H  ->F
                    || i == 0x156                                     // W  ->F
                    || i == 0x161;                                    // D  ->F
                // GRADE, from ConvertGridOracleTests (2026-09-02): all 25 cells,
                // register source to register destination, match the functional
                // CpuND500's VALUES bit for bit (70 cases). The status flags are
                // where the two disagree and the microcode is the authority: the
                // functional never writes O on a narrowing overflow, its S on a
                // narrowed negative and on a BI result is not the microcode's,
                // and D->F's 8-byte store (002755B MEMNBY=3) writes the least
                // half the functional leaves alone - all probe-pinned in the test.
                TwoByte[i] = TwoByte[i].WithDestTyp(doubleDest ? MapRow.DestTypDouble : floatDest ? TypF : TypW)
                    .WithGrade(MapGrade.OracleVerified);
            }
        }

        // The other bank of the map: the entries for a first operand in a register, where they differ. Entry 0 means the same as the row.
        private static readonly ushort[] RegisterSingleByte = new ushort[256];
        private static readonly ushort[] RegisterTwoByte = new ushort[1024];

        /// <summary>
        /// The entry when the first operand is a register.
        /// </summary>
        /// <remarks>
        /// The map is two banks of PROM with the operation code on both, and ROPL chooses (5106 sheet 2, 22G to 19G and 22H to 19H). The
        /// prefetch board makes the signal from the address code: 320B to 323B is a register (5104 sheet 1, 31G and 30G).
        /// </remarks>
        /// <param name="opcode">The macro instruction code.</param>
        /// <param name="row">Its row, which has the entry of the first bank.</param>
        /// <returns>The entry of the second bank.</returns>
        public static ushort EntryForRegister(int opcode, in MapRow row)
        {
            ushort entry = opcode >= 0xFC00 ? RegisterTwoByte[opcode & 0x3FF] : RegisterSingleByte[opcode & 0xFF];
            return entry != 0 ? entry : row.Entry;
        }

        // The words for memory fetch or store the least half at EA1 + 4. The word next to them takes the pair at once through the float
        // unit (DOUBLE XRES) and can only be for a register. No other pair of this kind is in the entry area of CONT-STORE-10611. That the
        // remaining codes have the same entry in both banks is INFERRED: their words use ORB and ORD for a register as well.
        private static void FillRegisterBank()
        {
            FillRegister(RegisterSingleByte, 0x14, 4, 0x005);       // Dn :=     003B, 005B
            FillRegister(RegisterSingleByte, 0x28, 4, 0x00C);       // Dn =:     012B, 014B
            FillRegister(RegisterSingleByte, 0x3C, 4, 0x016);       // Dn COMP   025B, 026B
            FillRegister(RegisterSingleByte, 0x46, 1, 0x01F);       // D TEST    036B, 037B
            FillRegister(RegisterSingleByte, 0x5C, 4, 0x02A);       // Dn +      051B, 052B
            FillRegister(RegisterSingleByte, 0x68, 4, 0x02E);       // Dn -      055B, 056B
            FillRegister(RegisterSingleByte, 0x74, 4, 0x032);       // Dn *      061B, 062B
            FillRegister(RegisterSingleByte, 0xE8, 4, 0x038);       // Dn /      067B, 070B
            FillRegister(RegisterSingleByte, 0x4C, 1, 0x065);       // D STZ     143B, 145B, which is also Dn CLR
            FillRegister(RegisterTwoByte, 0x089, 1, 0x06B);         // D SET1    151B, 153B
            FillRegister(RegisterTwoByte, 0x08B, 1, 0x06F);         // D INCR    156B, 157B
            FillRegister(RegisterTwoByte, 0x08F, 1, 0x073);         // D DECR    162B, 163B
            FillRegister(RegisterTwoByte, 0x0D8, 4, 0x09F);         // Dn SQRT   236B, 237B
            FillRegister(RegisterTwoByte, 0x264, 4, 0x0AA);         // Dn INT    251B, 252B
            FillRegister(RegisterTwoByte, 0x26C, 4, 0x0AD);         // Dn INTR   254B, 255B
        }

        private static void FillRegister(ushort[] bank, int first, int count, ushort entry)
        {
            for (int i = 0; i < count; i++)
            {
                bank[first + i] = entry;
            }
        }

        private static readonly MapRow s_illegal = new MapRow(IllegalEntry, MapGrade.Unmapped, OperandShape.None, TypW, false);

        /// <summary>
        /// Looks up an opcode. 1-byte opcodes are the value 0-0xFB; 2-byte
        /// opcodes are the full 16-bit value 0xFC00-0xFFFF.
        /// </summary>
        /// <param name="opcode">The macro instruction code.</param>
        /// <returns>
        /// The row; an <see cref="MapGrade.Unmapped"/> row routes to the illegal
        /// entry 000453B like the real PROM does for undefined codes.
        /// </returns>
        public static ref readonly MapRow Lookup(int opcode)
        {
            ref readonly MapRow row = ref opcode >= 0xFC00 ? ref TwoByte[opcode & 0x3FF] : ref SingleByte[opcode & 0xFF];
            if (row.Grade == MapGrade.Unmapped)
            {
                return ref s_illegal;
            }

            return ref row;
        }

        /// <summary>Fills an inclusive opcode range with one row (no foreach per the house rules).</summary>
        private static void AddRange(MapRow[] table, int first, int last, MapRow row)
        {
            for (int i = first; i <= last; i++)
            {
                table[i] = row;
            }
        }

        /// <summary>
        /// Adds one conditional-branch pair: even opcode = byte displacement,
        /// odd = halfword displacement, both to the same entry (the prefetch
        /// handles the argument size - map doc section 5.6).
        /// </summary>
        private static void AddBranchPair(int evenOpcode, ushort entry,
            MapGrade grade = MapGrade.SemanticVerified)
        {
            SingleByte[evenOpcode] = new MapRow(entry, grade, OperandShape.BranchDisp1, TypW, false);
            SingleByte[evenOpcode + 1] = new MapRow(entry, grade, OperandShape.BranchDisp2, TypW, false);
        }

        /// <summary>
        /// The BY user group 3 block: entries 546B,547B,550B then the wrap to 731B
        /// (guide ch.16 - the entry numbering jumps over the group-3 continuation
        /// area).
        /// </summary>
        private static void AddUserGroup3(int twoByteIndexBase, ushort firstEntry)
        {
            AddRange(TwoByte, twoByteIndexBase, twoByteIndexBase + 3, new MapRow(firstEntry, MapGrade.ManualDocumented, OperandShape.GeneralOperand, TypBy, true));                  // 546B
            AddRange(TwoByte, twoByteIndexBase + 4, twoByteIndexBase + 7, new MapRow((ushort)(firstEntry + 1), MapGrade.ManualDocumented, OperandShape.GeneralOperand, TypBy, true)); // 547B
            AddRange(TwoByte, twoByteIndexBase + 8, twoByteIndexBase + 11, new MapRow(0x168, MapGrade.ManualDocumented, OperandShape.GeneralOperand, TypBy, true));                  // 550B
            AddRange(TwoByte, twoByteIndexBase + 12, twoByteIndexBase + 15, new MapRow(0x1D9, MapGrade.ManualDocumented, OperandShape.GeneralOperand, TypBy, true));                 // 731B
        }

        /// <summary>Adds one 16-code / 4-entry group-3 subblock (H/W/F rows).</summary>
        private static void AddUserGroup3Second(int twoByteIndexBase, ushort firstEntry, byte typ)
        {
            for (int g = 0; g < 4; g++)
            {
                AddRange(TwoByte, twoByteIndexBase + g * 4, twoByteIndexBase + g * 4 + 3,
                    new MapRow((ushort)(firstEntry + g), MapGrade.ManualDocumented, OperandShape.GeneralOperand, typ, true));
            }
        }
    }
}
