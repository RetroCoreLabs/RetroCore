//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND5000UC
{
    /// <summary>
    /// The Access Module hardware seam between the ND-5000 microprogram and the ACCP
    /// (MC68000 access processor): the AIB/AOB buffers with their AIBF/AOBF handshake
    /// flags and the ATRAP signal.
    /// </summary>
    /// <remarks>
    /// ND-05.020.01 section 5.1.3: the microprogram writes AIB as a special destination
    /// (AIBF is set automatically; the ACCP resets it after reading) and reads AOB as an
    /// A operand (AOBF and ATRAP reset automatically on the read). The microcode-visible
    /// flag positions in the AFLAG word [V, decoded from B30]: ACCP_READ spins on
    /// <c>BM11</c> (octal) = bit 9 = AOBF; ACCP_WRITE spins on <c>BM12</c> = bit 10 =
    /// AIBF. The controller behind this seam is a stub during bring-up (phase P4) and
    /// RetroCore's OctobusND5000Station-derived ACCP controller at integration (P4b).
    /// </remarks>
    public sealed class AccessModule
    {
        /// <summary>
        /// AFLAG bit position of AOBF (data from the ACCP is available): bit 9 (BM11 octal).
        /// </summary>
        public const int AobfBit = 9;

        /// <summary>
        /// AFLAG bit position of AIBF (data to the ACCP not yet consumed): bit 10 (BM12 octal).
        /// </summary>
        public const int AibfBit = 10;

        /// <summary>
        /// AFLAG bit position of "asynchronous trap word pending": bit 5 (BM05 octal).
        /// </summary>
        public const int AsyncTrapBit = 5;

        /// <summary>
        /// AFLAG bit position of "other trap": bit 6 (BM06 octal).
        /// </summary>
        public const int OtherTrapBit = 6;

        /// <summary>
        /// AFLAG bit position of the DATA memory-management trap input (DMM): bit 7 (BM07 octal).
        /// </summary>
        /// <remarks>
        /// <para><b>ANSWERED 2026-09-07 [V] by reading the trap dispatcher in the real B30.</b></para>
        /// This bit and <see cref="InstructionMmsTrapBit"/> were long recorded as "deliberately not
        /// modelled", which was correct while only octobus work was in scope and wrong the moment
        /// MMS traps are delivered. <c>TRAP_SAM</c>'s fault-source triage reads AFLAG and branches
        /// on exactly these two bits:
        /// <code>
        /// 012562  SC13 := A,SPEC,AFLAG
        /// 012563  ALU,AND A,BM07 B,SC13                  ; test bit 7 - DATA side
        /// 012564  COND,MZRO JMP TRAP_NDF                 ; clear -> try the instruction side
        /// 012565  SC14 := A,DMM,STS                      ; set -> data MMU status
        /// 012566  SC7  := BM04-1 (0x0F)      -> TRAP_DFC
        /// 012567  TRAP_NDF  SC13 := A,SPEC,AFLAG
        /// 012570  ALU,AND A,BM10 B,SC13                  ; test bit 8 - INSTRUCTION side
        /// 012571  SC7 := BM04-1 ; COND,MZRO JMP TRAP_NIF
        /// 012572  SC14 := A,IMM,STS          -> TRAP_IFC ; instruction MMU status
        /// </code>
        /// Read with the ONE-WORD CONDITION DELAY - each <c>COND,MZRO</c> tests the AND left by the
        /// PREVIOUS word. So bit 7 selects the data-side status register and bit 8 the
        /// instruction-side one, and <c>SC7 = 0x0F</c> shows the fault code is the LOW 4 BITS of
        /// that status register, matching the manual's 4-bit TRAP3..0 field.
        /// </remarks>
        public const int DataMmsTrapBit = 7;

        /// <summary>
        /// AFLAG bit position of the INSTRUCTION memory-management trap input (IMM): bit 8 (BM10
        /// octal - octal 10 is decimal 8). See <see cref="DataMmsTrapBit"/> for the decoded
        /// dispatcher that establishes both positions.
        /// </summary>
        public const int InstructionMmsTrapBit = 8;

        /// <summary>
        /// AFLAG bit position of the power-fail warning: bit 11 (BM13 octal).
        /// </summary>
        public const int PowerFailBit = 11;

        /// <summary>
        /// AFLAG bit position of "OCB kick / message pending": bit 12 (BM14 octal).
        /// </summary>
        public const int OcbPendingBit = 12;

        /// <summary>
        /// AFLAG bit 5: an asynchronous trap word is waiting, dispatched by the microcode to
        /// TRAP_OCBA / TRAP_ATRP.
        /// </summary>
        /// <remarks>
        /// Set and cleared by the controller side; the microprogram only reads it through
        /// <see cref="ReadAflag"/>.
        /// </remarks>
        public byte AsyncTrapPending;

        /// <summary>
        /// AFLAG bit 6: the "other trap" indication, dispatched to TRAP_OTRP (NOTREC 210).
        /// </summary>
        public byte OtherTrapPending;

        /// <summary>
        /// AFLAG bit 11: power-fail warning, dispatched to TRAP_PWF.
        /// </summary>
        public byte PowerFailWarning;

        /// <summary>
        /// AFLAG bit 12: an octobus kick or message is pending, dispatched to TRAP_OCBAK /
        /// TRAP_OMESS.
        /// </summary>
        public byte OcbPending;

        /// <summary>
        /// The AIB buffer (microprogram to ACCP). Valid while <see cref="AibFull"/>.
        /// </summary>
        public uint Aib;

        /// <summary>
        /// The AOB buffer (ACCP to microprogram). Valid while <see cref="AobFull"/>.
        /// </summary>
        public uint Aob;

        /// <summary>
        /// AIBF: nonzero while the ACCP has not yet consumed <see cref="Aib"/>.
        /// </summary>
        public int AibFull;

        /// <summary>
        /// AOBF: nonzero while <see cref="Aob"/> holds unread data for the microprogram.
        /// </summary>
        public int AobFull;

        /// <summary>
        /// ATRAP: the ACCP trap signal to the ND-5000; reset when the microprogram reads AOB.
        /// </summary>
        public int Atrap;

        /// <summary>
        /// FATAL: the ACCP fatal-condition signal to the ND-5000.
        /// </summary>
        /// <remarks>
        /// MREG-upper bit 5 (whole-register bit 13). Asserted by the firmware only at
        /// <c>0x056C</c> (IRQ3) and <c>0x084A</c> (IRQ7/NMI), both writing <c>0xF0</c> =
        /// OBACT + AOBF + FATAL + ATRAP - so no autonomous path raises FATAL without ATRAP.
        /// The console back door <c>Cmd31_LoadModeRegister @ 0x945E</c> can, because it
        /// writes an operator byte straight to MREG-upper with no running-flag guard.
        /// [ACCP-init agent, complete literal enumeration, 2026-08-02]
        /// </remarks>
        public int Fatal;

        /// <summary>
        /// ACCPTRAP (ASTS bit 11): set by the microprogram in the MODUS register (D,SPEC,MOD) to tell
        /// the ACCP that the next AIB word is a COMMAND for the ACCP, not raw octobus data. The station
        /// (ACCP model) reads this to decide command-mode vs direct-octobus-forward in MicroWriteAib -
        /// without it, a microcode ACCP command with kicks enabled is misrouted to the octobus and the
        /// microcode hangs in ACCP_WAITI. Updated by OperandRouter on every D,SPEC,MOD write.
        /// </summary>
        public bool AccpTrap;

        /// <summary>
        /// The DATA memory-management trap input (AFLAG bit <see cref="DataMmsTrapBit"/>): set when
        /// a DATA-side MMS walk has faulted and left its code in the DMM status register.
        /// </summary>
        /// <remarks>
        /// Set this together with the fault code in <c>A,DMM,STS</c> before raising the trap, or
        /// <c>TRAP_SAM</c> will pass the data side over and try the instruction side instead.
        /// </remarks>
        public int DataMmsTrapPending;

        /// <summary>
        /// The INSTRUCTION memory-management trap input (AFLAG bit
        /// <see cref="InstructionMmsTrapBit"/>): set when an INSTRUCTION-side MMS walk has faulted
        /// and left its code in the IMM status register.
        /// </summary>
        /// <remarks>
        /// This is the signal that carries an indirect-capability fault to the monitor-call
        /// dispatcher: with it set and the low 4 bits of <c>A,IMM,STS</c> holding 6, the trap
        /// pipeline runs TRAP_SAM -&gt; 012572 -&gt; TRAP_IFC -&gt; TRAP_MONC -&gt; CALL_MON.
        /// </remarks>
        public int InstructionMmsTrapPending;

        /// <summary>
        /// DIAGNOSTIC: the last value the microprogram wrote to the MODUS register (D,SPEC,MOD). Lets a
        /// harness confirm which bit carries ACCPTRAP if the assumed bit is wrong.
        /// </summary>
        public uint LastModWrite;

        /// <summary>
        /// Bit position of ACCPTRAP in the CPU MODUS register WRITE (D,SPEC,MOD value): bit 23 = the
        /// microcode's BM27 (octal). CARVED 2026-09-09 from the ACCP command wrapper ACCP_RDYW
        /// (MICRO-5800-B30 017073-017100): 017074 SC3 := SPEC,MOD; 017075 MOD := SC3 OR BM27;
        /// 017076 SC12 := SC11, CALL ACCP_WRITE; 017077 CALL ACCP_WAITO; ... 017100 MOD := SC3 ANDCA BM27.
        /// That is the only place a modus bit is set before and cleared after an ACCP command. The
        /// doorbell callers of ACCP_WRITE (GIVEINT1 025441, TRAP_SWAP 025006, 005245, 025156) do NOT
        /// touch the modus, so their words go to the octobus.
        /// <para>
        /// WHY THIS WAS WRONG BEFORE (bit 17, "measured 2026-08-11": the boot writes 0x00020000 before
        /// ACCP command 0x0002). Bit 17 is part of the RUNNING modus - LOCK_COM1 reads 0x00420047 on
        /// every queue lock (ND5000UC run672/run674 traces) - so with bit 17 the station saw ACCPTRAP set
        /// permanently once kicks were enabled and turned every native doorbell (GIVEINT's 0x8801) into
        /// a bogus ACCP command: SINTRAN never got the interrupt for a microcode-answered message. It
        /// went unnoticed while the C# servicer answered everything through its own frame path; the
        /// boot commands were unaffected because kicks are disabled at boot (command mode regardless).
        /// (The ASTS READ-back position is bit 11, manual Table 7 - a different register.)
        /// </para>
        /// </summary>
        public const int AccpTrapModusBit = 23;

        /// <summary>
        /// Sentinel for <see cref="AflagAtrapBit"/> and <see cref="AflagFatalBit"/> meaning
        /// "this signal has no known AFLAG position and is deliberately not composed".
        /// </summary>
        public const int BitNotModelled = -1;

        /// <summary>
        /// AFLAG bit position of ATRAP: bit 5, the same bit as <see cref="AsyncTrapBit"/>.
        /// </summary>
        /// <remarks>
        /// <para><b>ANSWERED 2026-08-04 [V] - this used to default to not-modelled.</b></para>
        /// Settled by sweeping the real MICRO-5800-B30 control store:
        /// <c>ATRAP_CHK1</c> @0o16601 does <c>ALU,AND A,BM05 B,SC13</c> on the AFLAG word and
        /// its set-branch reaches <c>TRAP_ATRP1</c> @0o16614, the async-trap-processing
        /// handler. So the ACCP's ATRAP line IS AFLAG bit 5 - it is not a separate position,
        /// which is why this equals <see cref="AsyncTrapBit"/> rather than a new number.
        /// <para>
        /// <b>Decoding rule the sweep depended on:</b> the B30 has a ONE-WORD CONDITION DELAY -
        /// a word's <c>COND,MZRO</c> tests the ALU flags left by the PREVIOUS word, not its own
        /// AND. Read naively, every bit-test dispatch comes out shifted by one position and
        /// still looks entirely plausible. The delayed reading is trusted because it reproduces
        /// the independently known "SCAN_ACCP bit 5 -> TRAP_OCBA @0o16550" result.
        /// </para>
        /// <para>
        /// Note the SAME bit means different things per call site: in <c>SCAN_ACCP</c> (the idle
        /// scan) bit 5 dispatches to <c>TRAP_OCBA</c>; in <c>ATRAP_CHK</c> (the trap scan) it is
        /// the async trap. One bit, two readers.
        /// </para>
        /// Source: SINTRAN/ND5000/ANSWERS-ACCP-CPU-SEAM-CONTRACT-2026-08-04.md, Q1/Q2.
        /// </remarks>
        public int AflagAtrapBit = AsyncTrapBit;

        /// <summary>
        /// AFLAG bit position of FATAL, or <see cref="BitNotModelled"/>.
        /// </summary>
        /// <remarks>
        /// <para><b>STAYS not-modelled, and 2026-08-04 turned that from "unknown" into a
        /// POSITIVE finding [V].</b></para>
        /// The B30 sweep looked for any <c>ALU,AND A,BMnn B,SC13</c> microword whose branch
        /// reaches <c>TRAP_FATAL</c> @0o12575. There is none. <c>TRAP_FATAL</c> is reachable
        /// from exactly one place, @0o13217, an arm of the fixed dispatch fan whose other three
        /// arms all go to <c>TRAP_ACCP</c> @0o13313 - the ACCP trap-word CLASSIFIER.
        /// <para>
        /// <b>So FATAL is a PAYLOAD, not a flag.</b> The ACCP raises ATRAP (bit 5) for BOTH an
        /// ordinary and a fatal async trap; the microprogram enters <c>TRAP_ATRP1</c>, reads the
        /// trap WORD over AOB, and <c>TRAP_ACCP</c> decides normal-vs-fatal from that word's
        /// value. Composing FATAL into AFLAG would invent a signal path the hardware does not
        /// have. To deliver a fatal condition, send the fatal trap-word value through the ATRAP
        /// path - do not assign this field.
        /// </para>
        /// <see cref="Fatal"/> stays as the MREG-side signal, which is real; what does not exist
        /// is an AFLAG position the microcode tests for it.
        /// Source: SINTRAN/ND5000/ANSWERS-ACCP-CPU-SEAM-CONTRACT-2026-08-04.md, Q2.
        /// </remarks>
        public int AflagFatalBit = BitNotModelled;

        /// <summary>
        /// Selects which documented reading of the AOB-read auto-clear this module applies.
        /// </summary>
        /// <remarks>
        /// ND-05.020.01 conflicts with itself:
        ///  - table 8's note says bits 8-15 of MREG-upper reset on an AOB read (the WIDE reading).
        ///  - the prose at lines 3484 and 3683 names only AOBF and ATRAP (the NARROW reading).
        /// <para>
        /// Default is <c>false</c> = NARROW, which is what this module has always done, so
        /// enabling nothing changes no behaviour. The flag exists so the BM05/BM06 cause
        /// experiment can be run under BOTH readings and report whether its result depends on
        /// the choice - which is the only honest way to run it while the conflict stands.
        /// </para>
        /// <para>
        /// Under NARROW, an AOB read clears ATRAP and leaves FATAL standing, so a <c>0xF0</c>
        /// delivery spontaneously yields FATAL-set / ATRAP-clear - indistinguishable at the
        /// observation point from the phase-3 stimulus itself. Do not run the cause experiment
        /// under NARROW alone and report the result as hardware behaviour.
        /// </para>
        /// </remarks>
        public bool AobReadClearsWide;

        /// <summary>
        /// Delegate for AIB writes (the microprogram sent a word toward the ACCP).
        /// </summary>
        /// <param name="value">
        /// The value the microprogram wrote.
        /// </param>
        public delegate void AibWrittenHandler(uint value);

        /// <summary>
        /// Raised when the microprogram writes AIB (D,SPEC,AIB). The stub controller logs
        /// and optionally consumes; the real ACCP controller drives the octobus from it.
        /// </summary>
        public event AibWrittenHandler? OnAibWritten;

        /// <summary>
        /// Delegate for AOB reads (the microprogram consumed the ACCP's word).
        /// </summary>
        /// <param name="value">
        /// The AOB value the microprogram just consumed.
        /// </param>
        public delegate void AobReadHandler(uint value);

        /// <summary>
        /// Raised after the microprogram reads AOB (A,SPEC,AOB) and AOBF has been
        /// cleared. Multi-word ACCP replies ride on this: the controller tops up AOB
        /// with the next word as soon as the buffer frees (the boot-time ASTS_BADAP
        /// command 2 exchange reads a two-word reply this way [V]).
        /// </summary>
        public event AobReadHandler? OnAobRead;

        /// <summary>
        /// Microprogram side: composes the AFLAG word (A,SPEC,AFLAG).
        /// </summary>
        /// <returns>
        /// The flag word: AOBF bit 9, AIBF bit 10, plus the four dispatch bits 5, 6, 11 and 12.
        /// </returns>
        /// <remarks>
        /// <para><b>Why the dispatch bits are here</b></para>
        /// SCAN_ACCP (CS 0o16554) reads this register straight into SC13 and then tests BM13,
        /// BM14, BM05 and BM06 - bits 11, 12, 5 and 6. While only AOBF and AIBF were composed
        /// here, those four tests could never fire whatever the controller did, so every ACCP
        /// poll (SCAN_ACCP also runs on each pass of the OCB_WAITSEX spin) read a status word
        /// that could not report four of its conditions. That is why OCB_CLNUP always took its
        /// early exit: 0o25573 tests SC13 for zero, and an AFLAG that can only ever hold bits
        /// 9 and 10 reads as zero for an ACCP that is merely idle in those two respects.
        ///
        /// <para><b>Bit meanings and their provenance</b></para>
        /// From the verified AFLAG bit map in
        /// SINTRAN/ND5000/ACCP-COMPLETE-REFERENCE.md ("AFLAG bit map"):
        ///  - bit 5 - asynchronous trap word pending (TRAP_OCBA / TRAP_ATRP).
        ///  - bit 6 - other trap (TRAP_OTRP, NOTREC 210).
        ///  - bit 9 - AOB has data.
        ///  - bit 10 - AIB busy.
        ///  - bit 11 - power-fail warning (TRAP_PWF).
        ///  - bit 12 - OCB kick / message pending (TRAP_OCBAK / TRAP_OMESS).
        ///
        /// <para><b>Bits 7 and 8 are deliberately NOT modelled</b></para>
        /// IDENTIFIED [V] by the 2026-08-04 B30 sweep: bit 7 (BM07, tested @0o12563) is the
        /// DATA fault and bit 8 (BM10, tested @0o12570) the INSTRUCTION fault, both read by the
        /// <c>TRAP_NDF</c> fault scan @0o12567 and both driven by the MMS memory-management
        /// hardware - not by the ACCP. Leaving them out is CORRECT for ACCP/octobus work and
        /// becomes wrong only once MMS traps are modelled. They are not a gap in this seam.
        /// <para><b>The microcode tests EXACTLY bits 5-12 and nothing outside that range</b></para>
        /// The sweep found no <c>ALU,AND A,BMnn B,SC13</c> word outside 5-12, so this composer
        /// is complete for the ACCP side: idle scan <c>SCAN_ACCP</c> sees 5/6/11/12, fault scan
        /// <c>TRAP_NDF</c> sees 7/8, and the ACCP spin loops poll 9 (AOBF) / 10 (AIBF).
        /// <para><b>Nothing reads AFLAG before STARTMIC</b></para>
        /// Every <c>SCAN_ACCP</c> call site is inside the running microprogram's idle loop, which
        /// only exists once <c>STARTMIC</c> has started it. So the ACCP is free to run its own
        /// selftest during bring-up; it need not stay quiet, and no pre-STARTMIC AFLAG poll needs
        /// modelling. [D - from the call sites; a cold poll would have to sit in the reset
        /// microword path and does not.]
        /// Source: SINTRAN/ND5000/ANSWERS-ACCP-CPU-SEAM-CONTRACT-2026-08-04.md, Q1/Q3.
        /// </remarks>
        public uint ReadAflag()
        {
            uint flags = ((uint)AobFull << AobfBit)
                | ((uint)AibFull << AibfBit)
                | ((uint)AsyncTrapPending << AsyncTrapBit)
                | ((uint)OtherTrapPending << OtherTrapBit)
                | ((uint)DataMmsTrapPending << DataMmsTrapBit)
                | ((uint)InstructionMmsTrapPending << InstructionMmsTrapBit)
                | ((uint)PowerFailWarning << PowerFailBit)
                | ((uint)OcbPending << OcbPendingBit);

            // ATRAP and FATAL are composed ONLY when a position has been established. While
            // AflagAtrapBit / AflagFatalBit hold BitNotModelled the signals are tracked but
            // stay invisible to the microcode - which is the honest state, not an omission.
            if (AflagAtrapBit != BitNotModelled)
            {
                flags |= (uint)Atrap << AflagAtrapBit;
            }
            if (AflagFatalBit != BitNotModelled)
            {
                flags |= (uint)Fatal << AflagFatalBit;
            }
            return flags;
        }

        /// <summary>
        /// Microprogram side: reads AOB (A,SPEC,AOB). AOBF and ATRAP reset automatically
        /// (ND-05.020.01 section 5.1.3).
        /// </summary>
        /// <remarks>
        /// <para><b>WARNING - this is the NARROW reading, and the manual conflicts with itself</b></para>
        /// ND-05.020.01 disagrees about what an AOB read clears:
        ///  - table 8's note says bits 8-15 of MREG-upper reset.
        ///  - the prose at lines 3484 and 3683 names only AOBF and ATRAP.
        /// This method implements the NARROW (prose) reading - it clears AOBF and ATRAP and
        /// nothing else.
        /// <para><b>The B30 microcode BACKS narrow (2026-08-04) - but does not close it</b></para>
        /// The microcode's normal AOB read is <c>ACCP_READ</c> @0o16371: spin on AOBF, then
        /// @0o16374 <c>A,SPEC,AOB -&gt; SC13 ; T,RETURN</c> - it reads and returns WITHOUT
        /// re-testing anything. There is no microword that reads AOB and then re-tests an AFLAG
        /// trap bit to see whether it survived, so the microcode gives no evidence for a wide
        /// clear. And since FATAL is a trap-WORD payload rather than a flag (see
        /// <see cref="AflagFatalBit"/>), "does FATAL survive an AOB read" is not a question the
        /// AOB read decides at all. Keep narrow. Still <b>[OPEN]</b> pending the schematic -
        /// nothing contradicts narrow, but nothing in the microcode proves it either.
        /// <para><b>The artefact warning still stands for the BM05/BM06 CAUSE experiment</b></para>
        /// The only autonomous firmware sites that assert FATAL (0x056C, 0x084A) write
        /// <c>0xF0</c> = OBACT + AOBF + FATAL + ATRAP, i.e. both together. Under narrow, an AOB
        /// read clears ATRAP and leaves <see cref="Fatal"/> standing, so every <c>0xF0</c>
        /// delivery spontaneously produces FATAL-set / ATRAP-clear - the very stimulus that
        /// experiment tries to create. Run it under BOTH readings and report the pair, or you
        /// measure this method and publish it as hardware behaviour.
        /// <para><b>Resolved since this warning was written</b></para>
        /// <see cref="Atrap"/> IS now composed into <see cref="ReadAflag"/>, at bit 5 - see
        /// <see cref="AflagAtrapBit"/>. The old note here that it was "a side-channel flag the
        /// microcode cannot see" is obsolete.
        /// Source: SINTRAN/ND5000/ANSWERS-ACCP-CPU-SEAM-CONTRACT-2026-08-04.md, Q4.
        /// </remarks>
        /// <returns>
        /// The AOB value.
        /// </returns>
        public uint ReadAob()
        {
            uint value = Aob;
            AobFull = 0;
            Atrap = 0;

            // The WIDE reading (table 8: "bits 8-15 reset") additionally takes FATAL down
            // with the same read. Under NARROW, FATAL survives - see AobReadClearsWide for
            // why that difference decides the BM05/BM06 cause experiment.
            if (AobReadClearsWide)
            {
                Fatal = 0;
            }
            OnAobRead?.Invoke(value);
            return value;
        }

        /// <summary>
        /// Microprogram side: writes AIB (D,SPEC,AIB); AIBF is set automatically.
        /// </summary>
        /// <param name="value">
        /// The value to hand to the ACCP.
        /// </param>
        public void WriteAib(uint value)
        {
            Aib = value;
            AibFull = 1;
            OnAibWritten?.Invoke(value);
        }

        /// <summary>
        /// ACCP side: places a message in AOB and sets AOBF (optionally raising ATRAP,
        /// as the ACCP does for asynchronous messages).
        /// </summary>
        /// <param name="value">
        /// The message word.
        /// </param>
        /// <param name="trap">
        /// True to also assert ATRAP.
        /// </param>
        public void DeliverAob(uint value, bool trap)
        {
            Aob = value;
            AobFull = 1;
            if (trap)
            {
                Atrap = 1;
            }
        }

        /// <summary>MREG-upper bit 7: OBACT.</summary>
        public const int MregUpperObactBit = 7;

        /// <summary>MREG-upper bit 6: AOBF.</summary>
        public const int MregUpperAobfBit = 6;

        /// <summary>MREG-upper bit 5: FATAL (whole-register bit 13).</summary>
        public const int MregUpperFatalBit = 5;

        /// <summary>MREG-upper bit 4: ATRAP (whole-register bit 12).</summary>
        public const int MregUpperAtrapBit = 4;

        /// <summary>MREG-upper bit 3: OMESS.</summary>
        public const int MregUpperOmessBit = 3;

        /// <summary>
        /// ACCP side: writes the MREG upper byte, the register the firmware uses to raise
        /// AOBF, ATRAP, FATAL and OMESS at the ND-5000.
        /// </summary>
        /// <param name="value">
        /// The MREG-upper byte, in the same encoding the firmware writes.
        /// </param>
        /// <remarks>
        /// One decoder for both the firmware's literals and the console back door, so an
        /// experiment cannot drift from what the hardware is actually told. Every literal in
        /// the image, enumerated (not pattern-matched) by the ACCP-init agent 2026-08-02:
        ///  - <c>0xF0</c> at 0x056C (IRQ3) and 0x084A (IRQ7/NMI) - OBACT+AOBF+FATAL+ATRAP.
        ///  - <c>0xD8</c> at 0x061C - OBACT+AOBF+ATRAP+OMESS, the kick shape.
        ///  - <c>0xD0</c> at 0x5958 - OBACT+AOBF+ATRAP.
        ///  - <c>0x00</c> at 0x7C10 - all cleared.
        /// <para>
        /// <b>No literal has FATAL set with ATRAP clear</b>, which is why the cause experiment
        /// needs <c>Cmd31_LoadModeRegister @ 0x945E</c> - the one unguarded console command -
        /// to write <c>0x20</c>. Note <c>0x20</c> is <b>40 octal</b>: entering 20 at an octal
        /// console prompt asserts ATRAP instead and fakes a clean "FATAL behaves like ATRAP".
        /// </para>
        /// </remarks>
        public void WriteModeRegisterUpper(byte value)
        {
            AobFull = ((value >> MregUpperAobfBit) & 1) != 0 ? 1 : 0;
            Atrap = ((value >> MregUpperAtrapBit) & 1) != 0 ? 1 : 0;
            Fatal = ((value >> MregUpperFatalBit) & 1) != 0 ? 1 : 0;
        }

        /// <summary>
        /// ACCP side: consumes AIB and clears AIBF (the RAIBF control command).
        /// </summary>
        /// <param name="value">
        /// The consumed value.
        /// </param>
        /// <returns>
        /// True when AIB held data.
        /// </returns>
        public bool TryTakeAib(out uint value)
        {
            value = Aib;
            if (AibFull == 0)
            {
                return false;
            }
            AibFull = 0;
            return true;
        }
    }
}
