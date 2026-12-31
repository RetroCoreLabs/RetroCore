//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    // R1: process control for the mailbox integration - the pieces the CpuND500
    // survey (2026-07-17) found missing: a real Reset, a process-context entry
    // point fed from the 21B (3WREG) register image, and a bounded inline run
    // loop. The threaded full-speed loop (park/wake, architecture §3.2) builds
    // on these in R1b. New partial-class file by design: zero collision with
    // the validation session's lane in the existing CpuND500 files.
    public partial class CpuND500
    {
        /// <summary>
        /// One-shot flag for the context-block slot-22 (0x54) report, so a run that loads many
        /// context blocks says it once rather than once per load.
        /// </summary>
        private bool _ctxSlot22Reported;

        /// <summary>
        /// The raw 21B (3WREG) register image last loaded via
        /// StartProcessFromRegisterImage - kept verbatim because the
        /// per-register mapping beyond index 0 is NOT yet pinned (see below).
        /// </summary>
        public ushort[] PendingRegisterImage { get; private set; }

        /// <summary>First register number of the pending image (21B word 7).</summary>
        public ushort PendingRegisterImageFirst { get; private set; }

        /// <summary>
        /// Real master-clear (the 3022's MCLR5 / CONTROL programmed-clear and the
        /// octobus CMCPURES land here). Pre-R1 this was a NO-OP: CpuND500 never
        /// overrode Reset() and SetIrqFlag is empty, so "resetting" the CPU did
        /// nothing (survey finding #3). Clears the register file and the stop
        /// state; memory and MMU tables are left alone (the real master clear
        /// restarts the microcode, it does not scrub memory).
        /// </summary>
        public override void Reset()
        {
            regs.Clear();
            // Re-park into the microcode IDLE state, NOT StopMode.NONE. A real
            // master-clear restarts the microcode at its IDLE loop; the CPU does
            // NOT begin executing at PC=0. If Reset() leaves stopMode=NONE the
            // threaded run loop (MachineBase.cs:1821/1872 honour StopMode.WAIT as
            // the park state) spins at PC=0 through garbage after every
            // master-clear. NDBusND500IF drives Reset() from three master-clear
            // sites (MCLR5 / programmed-clear / MasterClear) and SINTRAN's boot
            // 5MCST hits them; the octobus HandleEmergency path hits the same
            // Reset(). AttachRealCpu already parks at StopMode.WAIT on attach
            // (NDBusND500IF.cs:1211-1212) - the reset paths must match it so both
            // the ND500 3022 and the octobus/ND-5000 generations idle correctly.
            // A taken 3START clears WAIT and wakes the thread (normal activation
            // is unaffected).
            SetStopMode(StopMode.WAIT);
            PendingRegisterImage = null;
            PendingRegisterImageFirst = 0;
            Logger.Log("[ND-500] CPU reset (register file cleared, re-parked to microcode IDLE / StopMode.WAIT)", Logger.LogLevel.CPU);
        }

        /// <summary>True once <see cref="ApplyND5000InitState"/> has run for this CPU (i.e. the
        /// high-level equivalent of the microcode's STARTMIC/INIT has been applied). Lets the
        /// octobus station / servicer treat the functional CPU as "microcode downloaded and
        /// running" without a real microword INIT.</summary>
        public bool SamsonInitApplied { get; private set; }

        /// <summary>
        /// HIGH-LEVEL replica of the ND-5000 (SAMSON) microcode cold-start / STARTMIC INIT, applied
        /// to the FUNCTIONAL CpuND500 so SINTRAN sees "the microcode has been downloaded and is
        /// running" WITHOUT slow-running the real 128-bit INIT microcode through the octobus CS-load.
        /// Called from the octobus station's STAMIC0 (066B) arm on the functional path (where there
        /// is no microword adapter to run INIT itself).
        /// </summary>
        /// <remarks>
        /// <para><b>What the real microcode INIT does — MEASURED 2026-08-23</b> by running the real
        /// MICRO-5800-B30 image from Mpc=0 (SAMSON→INIT_ND5000) to IDLE (Mpc=0o24670), 62,851 ticks,
        /// with a recording memory decorator + ACCP-channel capture (probe test
        /// <c>MicrocodeStartupStateProbeTests.Probe_ColdStartToIdle_DumpsFullStateDelta</c>). The INIT:
        /// clears the SRF; installs the math-constant bank (SRF1=0x66666666 … SRF7=0x11111110) and the
        /// transcendental tables (SRF[0x80D..0x980]); sets WRF SC5=0x83/SC11=3/SC12=0x8020 and MIC
        /// latches (MicMists=0xFF, MicVect=3, Mod=0x20041, TrParm=1); bakes the comm block
        /// SRF[0x40F]=START_MESS(0x2000), version SRF[0x1E]=0x2E9A and model SRF[0x1F]=0x38; then runs
        /// the <b>CPU_READ ACCP handshake</b> (cmds 0x02→2z, 0x01→3z, 0x03→1z, then the CPUPAR frame
        /// SOMB 0x8030 … model 0x38 … EOMB 0x8020, via ACCP_WRITE 0o16405 / ACCP_READ 0o16374) and
        /// parks in the IDLE loop polling the ACCP AFLAG (SCAN_ACCP 0o16554 / ATRAP_CHK 0o16572).</para>
        /// <para><b>What we replicate here, and what we deliberately do NOT.</b> The functional
        /// CpuND500 is an INTERPRETER: it has NO SRF/WRF microcode scratch file and computes
        /// transcendentals in C#, so the 210 SRF cells, the math/transcendental tables and the
        /// SC5/SC11/SC12/MIC-latch values are MICROWORD-INTERNAL and are intentionally not copied —
        /// they would land nowhere and mean nothing on the interpreter. The ACCP-OBSERVABLE subset —
        /// which is all SINTRAN and the ACCP actually check (see Agent-B checklist / the octobus-nd5000
        /// skill) — is: (1) microcode version 0x2E9A and CPU model 0x38 published to the ACCP by the
        /// CPU_READ handshake, and (2) the mailbox comm-block base (START_MESS). Those two are
        /// established STATION-SIDE by DeriveCpuIdentityFromControlStore + ConfigureMailboxFromControlStore
        /// at STAMIC0/ENKICK; this method's CPU-side job is simply to leave the CPU in the post-INIT
        /// ARCHITECTURAL state (clean register file, parked in the microcode IDLE loop = StopMode.WAIT)
        /// and mark <see cref="SamsonInitApplied"/> so the running-state is explicit and testable. The
        /// two architectural shared-memory writes the INIT made (header+0x12:=1, header+0x14:=0x47) are
        /// [OPEN] — the isolated probe's empty-mailbox trap may have contaminated them, so they are NOT
        /// written here until a live functional bring-up confirms they matter (a wrong write into the
        /// mailbox header would corrupt the servicer's queue walk).</para>
        /// <para><b>UPDATE 2026-08-24 — the CONTAMINATION half of that doubt is now CLOSED [V].</b>
        /// <c>MicrocodeStartupStateProbeTests.Probe_ColdStart_WithAndWithoutRealHeader_SettlesTheTwoOpenWrites</c>
        /// runs the identical cold start twice — once with the empty header (the original probe's
        /// condition) and once with a fully seeded comm block + X500DF header + a 3RMICV message (the
        /// MailboxIdleTests geography). BOTH writes occur in BOTH runs, from the SAME microcode
        /// addresses and with the same values: <c>CS 025627 [0x2012] w2 := 1</c> (nearest label
        /// MSG_CCINCR+5) and <c>CS 025645 [0x2014] w2 := 0x47</c> (nearest label SYS_DATAF+13). The two
        /// runs are tick-for-tick identical (62,851 ticks, 16,386 guest writes each), i.e. INIT never
        /// consults the header on this path, so the empty-mailbox trap CANNOT have produced them.
        /// They are unconditional INIT behaviour.</para>
        /// <para><b>What is STILL open, and why they are still not written here.</b> The measurement
        /// answers "are they real?" (yes) but NOT the second half of the original gate: whether making
        /// these writes from the functional replica is SAFE for the servicer's queue walk. That needs a
        /// live functional bring-up, exactly as the note above says. Do not add the writes on the
        /// strength of the reality finding alone — the risk the gate was protecting against is
        /// untouched by it.</para>
        /// </remarks>
        public void ApplyND5000InitState()
        {
            // Post-INIT architectural state = clean register file, parked in the microcode IDLE loop.
            // Same landing state as Reset() (StopMode.WAIT = the microcode IDLE park); a taken 3START
            // later clears WAIT and runs the swapper. See Reset() for why WAIT (not NONE) is correct.
            regs.Clear();
            SetStopMode(StopMode.WAIT);
            PendingRegisterImage = null;
            PendingRegisterImageFirst = 0;
            SamsonInitApplied = true;
            Logger.Log("[ND-500] SAMSON microcode INIT applied (high-level): register file clean, parked "
                + "to microcode IDLE / StopMode.WAIT; ACCP identity (version 0x2E9A / model 0x38) + mailbox "
                + "base are established station-side. [#56 high-level startup replica]", Logger.LogLevel.CPU);
        }

        /// <summary>
        /// Load a process startup context from a 21B (3WREG) register image and
        /// arm the CPU for execution - the microcode's CNTXTLOAD analog for the
        /// LDSWA/3START path (catalog 7c/7d).
        ///
        /// Image format [INFERRED, not byte-proven - catalog 7c]: 2 ND-100 words
        /// per register, HIGH halfword first. Register NUMBERING [D]: the live
        /// 21B carries firstRegister = 0 and the image includes P (the swapper
        /// entry point) - index 0 is taken as P. The mapping of the remaining
        /// indices to the register file is NOT pinned; they are kept verbatim in
        /// PendingRegisterImage until the mapping is proven. The swapper canary
        /// decides sufficiency: MON 0B right after 3START = context/mapping
        /// wrong; MON 377B subfn 1 = right (bus-session acceptance chain).
        ///
        /// GOTCHA #4 GUARD: this loads into the LIVE register object (regs ==
        /// CpuRegisters) - the constructor ignores the Registers instance passed
        /// to it, so callers must never build a context in their own Registers
        /// object and expect it to take effect.
        /// </summary>
        /// <param name="firstRegister">First register number (21B message word 7; live: 0).</param>
        /// <param name="rawImage">regCount x 2 ND-100 words, exactly as captured by the servicer.</param>
        /// <param name="run">
        /// True: the CPU may run as soon as this returns. False: the registers are in place and the CPU is
        /// left stopped; the caller lets it run when the rest of the start is done.
        /// </param>
        /// <returns>false when the image is null/odd-length (nothing loaded).</returns>
        public bool StartProcessFromRegisterImage(ushort firstRegister, ushort[] rawImage, bool run = true)
        {
            if (rawImage == null || rawImage.Length < 2 || (rawImage.Length & 1) != 0)
                return false;

            PendingRegisterImage = rawImage;
            PendingRegisterImageFirst = firstRegister;

            // Apply the FULL 21B (3WREG) register block to the LIVE register file - not just P.
            // (Task: "apply full 21B register image at start".) Numbering is the ND-500 REGISTER
            // BLOCK order used by LREGBL/SREGBL (ND-500 Ref Manual ch 16.27.2), but 0-BASED
            // (register 0 = P): the live 21B trace has firstRegister=0 and SINTRAN's image "includes
            // P" [V], and the process context block places P at byte offset 0 (= register 0 * 4)
            // [V CNTXT-BLOCK-DECODE]. So 3WREG reg N == LREGBL reg (N+1). 0-based order:
            //   0=P 1=L 2=B 3=R  4..7=I1..I4  8..11=A1..A4  12..15=E1..E4  16=ST1 17=ST2 18=PS
            //   19=TOS 20=LL 21=HL 22=THA 23=CED 24=CAD  25..28=mic1..4  29..36=OTE/CTE/MTE/TEMM.
            // Image = 2 ND-100 words per register, HIGH halfword first (INFERRED [D]; matches the
            // 21B stash width). Only the registers actually present (firstRegister .. +count) are
            // applied; unknown/high indices are ignored. Existing single-register (count=1, P-only)
            // callers are unchanged - this only adds effect when SINTRAN sends the full context.
            //
            // INDEXES 0-15 OF THIS ORDER ARE NOW VERIFIED [V], 2026-08-24 - no longer inferred.
            // Measured by running the REAL B30 microcode through a MSG_START (MICFU 0o23) with a
            // distinct marker seeded in every PCB field, and reading back where each marker landed
            // (MicroStateTraceTests.Trace_OfMsgStartContextLoad_RecordsWhichRegisterComesFromWhich-
            // PcbOffset). All 16 markers landed, and byte offset == index * 4 exactly:
            //   P@+0x00  L@+0x04  B@+0x08  R@+0x0C
            //   X1-X4@+0x10..+0x1C   A1-A4@+0x20..+0x2C   E1-E4@+0x30..+0x3C
            // (the microcode's X registers are the ones ND-500 names I1-I4). So the 0-based
            // register-block order above and the microcode's PCB geometry are THE SAME LAYOUT -
            // which is what makes a byte-identical macrocode replay of a process start possible.
            // Also measured: P is loaded FIRST, before the other fields.
            // Indexes 16+ (ST1/ST2/PS/TOS/LL/HL/THA/CED/CAD/mic/OTE...) are STILL [D] - they were
            // not seeded, so they are untested here, NOT confirmed absent.
            int regCount = rawImage.Length / 2;
            for (int i = 0; i < regCount; i++)
            {
                int regNum = firstRegister + i;                       // 0-based register-block index
                uint value = ((uint)rawImage[i * 2] << 16) | rawImage[i * 2 + 1]; // hi HW first
                ApplyRegisterBlockValue(regNum, value);
            }

            // P (register 0) is the process entry point; PC was set by ApplyRegisterBlockValue when
            // register 0 is present in the image.
            if (firstRegister == 0 && regCount >= 1)
                Logger.Log($"[ND-500] StartProcess: P := 0x{regs.PC:X8} from 21B image ({regCount} register(s), firstReg={firstRegister})", Logger.LogLevel.CPU);
            else
                Logger.Log($"[ND-500] StartProcess: 21B image firstReg={firstRegister} count={regCount} - P not in image, kept pending", Logger.LogLevel.CPU);

            SetStopMode(run ? StopMode.NONE : StopMode.WAIT); // armed
            return true;
        }

        /// <summary>
        /// Write one value into the live register file by its 0-based ND-500 REGISTER-BLOCK index
        /// (3WREG numbering = LREGBL/SREGBL order minus 1; see StartProcessFromRegisterImage). Unknown
        /// or rarely-sent high indices are ignored (defensive - a corrupt count must not throw). This
        /// is the single source of truth for the 21B -> live-register mapping, kept in lock-step with
        /// Lregbl's (1-based) switch so 20B RegisterRead can mirror it later (task: live 20B read).
        /// </summary>
        /// <summary>
        /// Deposits ONE register by its 0-based ND-500 register-block index - the 17B (3DEPR)
        /// single-register write, as opposed to the 21B block image.
        /// </summary>
        /// <param name="regNum">0-based register-block index (0 = P).</param>
        /// <param name="value">The 32-bit value to write.</param>
        /// <remarks>
        /// Shares <see cref="ApplyRegisterBlockValue"/> with the 21B path, so the two can never
        /// drift: whatever a block image means by "register n", a single deposit means too.
        /// </remarks>
        public void DepositRegisterBlockValue(int regNum, uint value)
        {
            ApplyRegisterBlockValue(regNum, value);
        }

        private void ApplyRegisterBlockValue(int regNum, uint value)
        {
            switch (regNum)
            {
                case 0: regs.P = value; break;   // P (== PC) - process entry point
                case 1: regs.L = value; break;   // L - link
                case 2: regs.B = value; break;   // B - base
                case 3: regs.R = value; break;   // R - record
                case 4: regs.I1 = value; break;
                case 5: regs.I2 = value; break;
                case 6: regs.I3 = value; break;
                case 7: regs.I4 = value; break;
                case 8: regs.A1 = value; break;
                case 9: regs.A2 = value; break;
                case 10: regs.A3 = value; break;
                case 11: regs.A4 = value; break;
                case 12: regs.E1 = value; break;
                case 13: regs.E2 = value; break;
                case 14: regs.E3 = value; break;
                case 15: regs.E4 = value; break;
                case 16: regs.ST.ST1 = value; break; // status low 32
                case 17: regs.ST.ST2 = value; break; // status high 32
                // PS is 13 bits; SINTRAN sends the whole word and the upper half
                // is NOT the segment number. MEASURED 2026-08-23 on a real boot:
                // the swapper's 21B start image carries reg18 PS = 0x48480003,
                // and the microword lane holds the SAME value in AL#17 while
                // addressing PST entry 3 - so only the low field is the index
                // (0x48480003 -> 3; the other live process gave 0x4C48000A -> 10,
                // and PST entries 3 and 10 hold exactly those processes'
                // capability-table pages 0x0DE and 0x16C).
                // Unmasked, ReadPstEntry indexed at 0x48480003 and the guest
                // capability walk read far outside the table. The SAMSON context
                // loader already masked this way (StartProcessFromContextBlock);
                // the register-image path did not.
                case 18: regs.PS = value & 0x1FFF; break;   // process segment (privileged)
                case 19: regs.TOS = value; break;
                case 20: regs.LL = value; break;
                case 21: regs.HL = value; break;
                case 22: regs.THA = value; break;  // trap handler address
                case 23: regs.CED = value; break;  // current executing domain
                case 24: regs.CAD = value; break;  // current alternative domain
                // Register-block indices 25-28 are CES / CAS / SC1 / SC2 (verified 2026-08-23 vs the
                // microcode CNTXT decode + ND-05.017.01 App. A.1: block offsets 0x64/0x68/0x6C/0x70).
                // 25=CES (current executing segment) 26=CAS (current alternative segment) are
                // DIT-sourced domain regs; 27=SC1 28=SC2 are microcode scratch (MON mask). NEWCNTXT
                // does NOT context-load any of these (CES/CAS come from the DIT via TRAPSET, SC1/SC2 are
                // scratch), and observed 21B images carry firstRegister=0 with a small count, so 25-28
                // are never transmitted in practice. Kept in the mic1..4 storage slots for now; the NAME
                // is the correction. [OPEN: if a full 37-register block is ever DMA'd, give these their
                // own CES/CAS/SC1/SC2 storage.]
                case 25: regs.mic1 = value; break;   // block reg 25 = CES
                case 26: regs.mic2 = value; break;   // block reg 26 = CAS
                case 27: regs.mic3 = value; break;   // block reg 27 = SC1
                case 28: regs.mic4 = value; break;   // block reg 28 = SC2
                case 29: regs.OTE1 = value; break;
                case 30: regs.OTE2 = value; break;
                case 31: regs.CTE1 = value; break;
                case 32: regs.CTE2 = value; break;
                case 33: regs.MTE1 = value; break;
                case 34: regs.MTE2 = value; break;
                case 35: regs.TEMM1 = value; break;
                case 36: regs.TEMM2 = value; break;
                default:
                    // Out-of-range / not-modelled register index - ignore (do not throw).
                    break;
            }
        }

        /// <summary>
        /// Read ONE register by its 0-based ND-500 REGISTER-BLOCK index - the exact inverse of
        /// <see cref="ApplyRegisterBlockValue"/>, so 20B (3RREG) live reads and 21B/17B writes can
        /// never disagree about what "register n" means. Unknown / not-modelled high indices return 0
        /// (defensive, mirroring the write side ignoring them). Task #14 (live 20B RegisterRead).
        /// </summary>
        /// <param name="regNum">0-based register-block index (0 = P).</param>
        /// <returns>The register's current 32-bit value, or 0 for an out-of-range index.</returns>
        public uint ExtractRegisterBlockValue(int regNum)
        {
            switch (regNum)
            {
                case 0: return regs.P;    // P (== PC) - process entry point
                case 1: return regs.L;    // L - link
                case 2: return regs.B;    // B - base
                case 3: return regs.R;    // R - record
                case 4: return regs.I1;
                case 5: return regs.I2;
                case 6: return regs.I3;
                case 7: return regs.I4;
                case 8: return regs.A1;
                case 9: return regs.A2;
                case 10: return regs.A3;
                case 11: return regs.A4;
                case 12: return regs.E1;
                case 13: return regs.E2;
                case 14: return regs.E3;
                case 15: return regs.E4;
                case 16: return regs.ST.ST1; // status low 32
                case 17: return regs.ST.ST2; // status high 32
                case 18: return regs.PS;   // process segment (privileged)
                case 19: return regs.TOS;
                case 20: return regs.LL;
                case 21: return regs.HL;
                case 22: return regs.THA;  // trap handler address
                case 23: return regs.CED;  // current executing domain
                case 24: return regs.CAD;  // current alternative domain
                case 25: return regs.mic1;   // block reg 25 = CES (see ApplyRegisterBlockValue 25-28 note)
                case 26: return regs.mic2;   // block reg 26 = CAS
                case 27: return regs.mic3;   // block reg 27 = SC1
                case 28: return regs.mic4;   // block reg 28 = SC2
                case 29: return regs.OTE1;
                case 30: return regs.OTE2;
                case 31: return regs.CTE1;
                case 32: return regs.CTE2;
                case 33: return regs.MTE1;
                case 34: return regs.MTE2;
                case 35: return regs.TEMM1;
                case 36: return regs.TEMM2;
                default:
                    // Out-of-range / not-modelled register index - read back as 0 (mirrors the write
                    // side, which silently ignores such indices).
                    return 0;
            }
        }

        // About StartProcessFromContextBlock:
        // <summary>
        // R2b: the ND-5000/SAMSON process start - the microcode's NEWCNTXT /
        // CNTXTLOAD made explicit. Loads the per-process CONTEXT BLOCK from
        // ND-500 physical memory (RD,POF space; the emulator's physical path
        // routes low addresses to the MPM window) per the word-by-word decode
        // in CNTXT-BLOCK-DECODE-2026-07-17.md (load 014751-015015, save
        // 014702-014736 symmetric):
        //   0x00 P, 0x04 L, 0x08 B, 0x0C R,
        //   0x10-0x1C X1-X4 (= I1-I4), 0x20-0x2C A1-A4, 0x30-0x3C E1-E4,
        //   0x5C CED (-> MM,DOM), 0x60 CAD (-> MM,ADOM)   [all V]
        //   0x40 ST1, 0x44 ST2, 0x48 PS (-> MM,PS + MM,PHS), 0x4C TOS,
        //   0x50 LL, 0x54 HL, 0x58 THA,
        //   0x5C CED (-> MM,DOM), 0x60 CAD (-> MM,ADOM)   [all V]
        // The register order and the byte offsets are the manual's own:
        // ND-05.017.01 Appendix A.1 "Context block (Register block)" lists the
        // context displacements (P 0B, L 1B, ..., ST1 20B, ST2 21B, PS 22B,
        // TOS 23B, LL 24B, HL 25B, THA 26B, CED 27B, CAD 30B), and
        // ND-05.009.4 section 16.27 gives the conversion: "Register number*4
        // gives displacement relative to the start of the save area". That
        // reproduces the anchors exactly (CED 27B -> 0x5C, CAD 30B -> 0x60).
        // <para><b>PS is the one that mattered</b> (fixed 2026-07-27)</para>
        // PS is the process's index into the physical segment table. Without it
        // the started process has no segment at all, so its very first
        // instruction fetch has nothing to translate through. The microcode
        // loads it at the end of CNTXTLOAD - 015043 NEW_PS_1
        // "ALU,A TYP,HW A,SC13 B,X1 D,MM,PS" then 015044 "... D,MM,PHS" - right
        // before NEW_CED/NEW_CAD, which we already had. Note TYP,HW: the
        // microcode moves a HALFWORD, matching ND-05.020.01 section 6.6, where
        // PS and PHS are 13-bit registers.
        // <para><b>There is no "enable translation" step - by design</b></para>
        // Translation on the ND-5000 is UNCONDITIONAL. ND-05.020.01 section 6.2:
        // "The address translation part of the MMS is controlled by the ND-5000
        // MMS baby card itself, and not, as in the ND-500/2, by the microprogram.
        // The microprogram is only involved by page fault, protect violation,
        // memory error, etc." Neither manual documents any MMU-enable bit - not
        // in the context block, not in the MMS status register (A.12), and the
        // microcode sets none anywhere in NEWCNTXT/CNTXTLOAD/EXECUTE. So a
        // process started from a context block runs TRANSLATED from its first
        // instruction, which is why this method turns the emulator's separate
        // program/data MMU flags on rather than waiting for a step that does not
        // exist. Those flags model the ND-500/2 microprogram-controlled case and
        // stay meaningful for the ND500 lane; this start path is ND-5000.
        // <para>DELIBERATELY NOT loaded (evidence-graded in the decode doc):</para>
        //   0x6C/0x70 SC1/SC2 (scratch, SC1 = MON write-back mask observed);
        //   0x94-0xBA trap park area; the DIT-based trap enables TRAPSET loads
        //   afterwards (DIT @0x80+CED*256 [V offsets, layout beyond decoded
        //   cells [?]]). CES (31B) and CAS (32B) have no register in this
        //   emulator's file, so they are not loaded either.
        // </summary>
        // <param name="ctxByteAddress">ND-500 physical BYTE address of the context
        // block (NEWCNTXT: 0o4000 + 0o400*(X5CPU+1), computed by the servicer).</param>
        // <returns>false when the block is obviously uninitialized (P == 0) -
        // emulator guard [D]: the microcode would happily execute at 0; declining
        // lets the servicer fall back to the visible placeholder answer.</returns>

        /// <summary>
        /// Renders one context block as text, field by field, reading ND-500 physical memory.
        /// </summary>
        /// <param name="ctxByteAddress">Physical byte address of the block.</param>
        /// <remarks>
        /// Diagnostic twin of <see cref="StartProcessFromContextBlock"/>: it reads the SAME
        /// offsets, so "the start loaded garbage" and "SINTRAN never filled the block" stop being
        /// indistinguishable from the outside. Names and displacements are ND-05.017.01
        /// Appendix A.1 (context disp. x 4, per ND-05.009.4 section 16.27). Plain physical reads,
        /// so this cannot trap or disturb a running process.
        /// </remarks>
        public string DumpContextBlock(uint ctxByteAddress)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"context block @0x{ctxByteAddress:X8}\n");

            // Name / byte offset pairs, in context-displacement order.
            string[] names = { "P", "L", "B", "R", "I1", "I2", "I3", "I4",
                               "A1", "A2", "A3", "A4", "E1", "E2", "E3", "E4",
                               "ST1", "ST2", "PS", "TOS", "LL", "HL", "THA", "CED", "CAD" };
            int nonZero = 0;
            for (int i = 0; i < names.Length; i++)
            {
                uint off = (uint)i * 4;
                uint v = ReadPhysical32(ctxByteAddress + off);
                if (v != 0)
                    nonZero++;
                sb.Append($"  +0x{off:X2} {names[i],-4} = 0x{v:X8}\n");
            }
            sb.Append($"  -> {nonZero} of {names.Length} fields non-zero");
            return sb.ToString();
        }

        /// <summary>
        /// DIAGNOSTIC: dump the process control block belonging to the process whose context block
        /// is at the given address, resolving its process segment through the physical segment table.
        /// </summary>
        /// <param name="ctxByteAddress">ND-500 physical byte address of the context block.</param>
        /// <returns>One line naming the process segment and every PCB field; never throws.</returns>
        /// <remarks>
        /// Dumping ONE process's table cannot answer a question about two. Every ENTS in an octobus
        /// run overflows with TOS=0, and the swapper - which works - has TOS=0 in its own table
        /// while the domain has 0x400 in its. Whether that difference is real or an artefact of
        /// looking at one base needs both tables in the same report. PS is the low byte of the
        /// context block's status composite at +0x48 (0x48480003 -&gt; 3, 0x4C48000A -&gt; 10).
        /// </remarks>
        public string DumpPcbForContextBlock(uint ctxByteAddress)
        {
            try
            {
                uint psWord = ReadPhysical32(ctxByteAddress + 0x48);
                uint ps = psWord & 0xFFu;
                if (ps == 0)
                    return $"ctx @0x{ctxByteAddress:X8} PS word 0x{psWord:X8} -> segment 0, nothing to resolve";
                if (!TryResolvePhysicalSegment(ps, 0, out uint pcbBase))
                    return $"ctx @0x{ctxByteAddress:X8} PS={ps} - NOT RESOLVABLE through the "
                        + "physical segment table, so there is no table to read";
                return $"ctx @0x{ctxByteAddress:X8} PS={ps} -> " + DumpPcbTail(pcbBase);
            }
            catch (System.Exception ex)
            {
                return $"ctx @0x{ctxByteAddress:X8} PCB dump failed: {ex.GetType().Name} {ex.Message}";
            }
        }

        /// <summary>
        /// DIAGNOSTIC: dump the named tail fields of a process control block (the domain
        /// information table entry) at an ND-500 physical base address.
        /// </summary>
        /// <param name="nd500PhysBase">ND-500 physical byte address of the 256-byte block.</param>
        /// <returns>One line naming every field; never throws.</returns>
        /// <remarks>
        /// The offsets are the verified layout (standoff 115, corroborated by the NDIX
        /// <c>struct pcb</c>): trap enables and limits from 0x96, with 0xBA and 0xBB the only
        /// single-BYTE fields in the span and 0xC8 the first byte past it.
        /// <para>
        /// Needed because the domain stops on "ENTS stack overflow", whose test is
        /// <c>newB + demand &gt;= TOS</c> - so a TOS of zero overflows on any frame at all. TOS,
        /// LL and HL live at 0xBC, 0xC0 and 0xC4 of this block, and SINTRAN writes the block
        /// twice: twelve four-byte transfers and then a 256-byte one that covers all of them.
        /// Only the last one counts, and the copy trace prints just its first word - so what
        /// those three fields actually hold has never been read. Read them, do not infer them.
        /// </para>
        /// </remarks>
        public string DumpPcbTail(uint nd500PhysBase)
        {
            try
            {
                return $"PCB @0x{nd500PhysBase:X8}"
                    + $"  ote1=0x{ReadPhysical32(nd500PhysBase + 0x96):X8}"
                    + $" ote2=0x{ReadPhysical32(nd500PhysBase + 0x9A):X8}"
                    + $" cte1=0x{ReadPhysical32(nd500PhysBase + 0x9E):X8}"
                    + $" cte2=0x{ReadPhysical32(nd500PhysBase + 0xA2):X8}"
                    + $" mte1=0x{ReadPhysical32(nd500PhysBase + 0xA6):X8}"
                    + $" mte2=0x{ReadPhysical32(nd500PhysBase + 0xAA):X8}"
                    + $" temm1=0x{ReadPhysical32(nd500PhysBase + 0xAE):X8}"
                    + $" temm2=0x{ReadPhysical32(nd500PhysBase + 0xB2):X8}"
                    + $" tha=0x{ReadPhysical32(nd500PhysBase + 0xB6):X8}"
                    // 0xBA and 0xBB are the two single-BYTE fields; they share one big-endian
                    // halfword, md in the high byte and ith in the low.
                    + $" md=0x{(byte)(ReadPhysical16(nd500PhysBase + 0xBA) >> 8):X2}"
                    + $" ith=0x{(byte)(ReadPhysical16(nd500PhysBase + 0xBA) & 0xFF):X2}"
                    + $" TOS=0x{ReadPhysical32(nd500PhysBase + 0xBC):X8}"
                    + $" LL=0x{ReadPhysical32(nd500PhysBase + 0xC0):X8}"
                    + $" HL=0x{ReadPhysical32(nd500PhysBase + 0xC4):X8}"
                    + $" pia=0x{(byte)(ReadPhysical16(nd500PhysBase + 0xC8) >> 8):X2}";
            }
            catch (System.Exception ex)
            {
                return $"PCB @0x{nd500PhysBase:X8} dump failed: {ex.GetType().Name} {ex.Message}";
            }
        }

        /// <summary>
        /// Resolves a PHYSICAL SEGMENT number plus a byte offset inside it to an ND-500 physical
        /// byte address, using the same physical segment table the MMU walks.
        /// </summary>
        /// <param name="physicalSegment">Physical segment number, as carried in a message MSWMC field.</param>
        /// <param name="offsetInSegment">Byte offset inside that segment.</param>
        /// <param name="nd500PhysicalByteAddress">Resolved ND-500 physical byte address.</param>
        /// <returns>False when there is no physical segment table, or the entry is zero.</returns>
        /// <remarks>
        /// <para><b>Why this lives on the CPU and not in the servicer</b></para>
        /// The physical segment table entry is a DIFFERENT WIDTH on the two generations - a
        /// halfword with the mode in bits 15-14 on the ND-500, a full word on the ND-5000 - and
        /// <see cref="ReadPstEntry"/> is the one place that knows which. A second decoder in the
        /// message servicer would be a second thing to keep in step, and this project has already
        /// paid for exactly that with the 6+10+11 versus 7+9+11 page-table split.
        /// <para>
        /// Needed because PHYSRD/PHYSWR are segment-relative on BOTH transports: the message
        /// carries the segment in MSWMC and the offset in N500A, and the B30 microcode's own
        /// handler at 011453B walks the table (011460 -&gt; 007771, DP = PSTbase + segment*2)
        /// before transferring. The octobus copy path used to ignore MSWMC and treat the offset
        /// as a raw physical address, which put the whole domain information table 0xD9000 bytes
        /// away from where the capability walk reads it. [standoff 269]
        /// </para>
        /// </remarks>
        public bool TryResolvePhysicalSegment(uint physicalSegment, uint offsetInSegment,
            out uint nd500PhysicalByteAddress)
        {
            nd500PhysicalByteAddress = 0;
            if (PSTP == 0)
                return false;

            PhysicalSegmentTableEntry e = ReadPstEntry((int)physicalSegment, out bool isZero);
            if (isZero || e.PhysicalPFN == 0)
                return false;

            nd500PhysicalByteAddress = (e.PhysicalPFN << PGSHIFT) + offsetInSegment;
            return true;
        }

        /// <summary>
        /// DIAGNOSTIC: print WHERE the capability walk looks for a segment's program capability,
        /// beside WHAT is actually stored at ND-500 physical 0, so the two can be compared.
        /// </summary>
        /// <param name="segment">Logical segment number to resolve, 0-31.</param>
        /// <returns>A multi-line report; never throws.</returns>
        /// <remarks>
        /// <para><b>Why both halves are printed together</b></para>
        /// T4 (standoff 268) turns on one question: real SINTRAN sends a 256-byte PHYSWR whose
        /// payload begins <c>pc[0]=0x0000 pc[1]=0x000B</c>, and the MMU still reports
        /// "capability is ZERO - segment 1 is not in domain 0". Either the walk lands somewhere
        /// other than where that block was stored, or the block was stored somewhere other than
        /// where SINTRAN meant. Printing only one side settles neither - the address the walk
        /// computes and the bytes at physical 0 have to appear in the same report.
        /// <para>
        /// The walk mirrors TryReadGuestCapability exactly: PST entry for the process segment
        /// PS, then <c>CED*256 + (program ? 0 : 64) + segment*2</c> inside it. If that ever
        /// diverges from the real routine this report becomes a second implementation to keep in
        /// step - which is why it recomputes rather than caching, and why it prints every
        /// intermediate value instead of a verdict.
        /// </para>
        /// </remarks>
        public string DumpCapabilityWalk(int segment)
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                sb.Append($"capability walk for segment {segment}: "
                    + $"PSTP=0x{PSTP:X8} PS={regs.PS} CED={regs.CED} "
                    + $"DITBASE=0x{regs.DITBASE:X8} ditCfg={regs.DitConfigured}\n");

                if (PSTP == 0 || regs.PS == 0)
                {
                    sb.Append("  PSTP or PS is ZERO - the documented walk has no starting point, "
                        + "so the flat DITBASE route or the host-side shadow answers instead.\n");
                }
                else
                {
                    PhysicalSegmentTableEntry ps = ReadPstEntry((int)regs.PS, out bool psZero);
                    sb.Append($"  PST[{regs.PS}] zero={psZero} mode={ps.IndexMode} "
                        + $"pfn=0x{ps.PhysicalPFN:X} -> page base 0x{ps.PhysicalPFN << PGSHIFT:X8}\n");
                    if (!psZero)
                    {
                        uint off = (uint)regs.CED * 256u + (uint)segment * 2u;
                        uint capPhys = (ps.PhysicalPFN << PGSHIFT) + off;
                        sb.Append($"  program capability offset in process segment = 0x{off:X}"
                            + $"  -> physical 0x{capPhys:X8} = 0x{ReadPhysical16(capPhys):X4}"
                            + "   (AZI arithmetic; an indexed process segment resolves elsewhere)\n");
                    }
                }

                // What SINTRAN's 256-byte PHYSWR actually left at ND-500 physical 0.
                sb.Append("  bytes at ND-500 physical 0 (pcb_pc[0..7], the domain-0 program table):");
                for (uint i = 0; i < 8; i++)
                    sb.Append($" [{i}]={ReadPhysical16(i * 2):X4}");
                sb.Append("\n  bytes at ND-500 physical 0x40 (pcb_dc[0..7], the data table):");
                for (uint i = 0; i < 8; i++)
                    sb.Append($" [{i}]={ReadPhysical16(0x40 + i * 2):X4}");
            }
            catch (System.Exception ex)
            {
                sb.Append($"\n  (walk dump failed: {ex.GetType().Name} {ex.Message})");
            }
            return sb.ToString();
        }

        /// <summary>Loads a process's registers from its context block.</summary>
        /// <param name="ctxByteAddress">ND-500 byte address of the block.</param>
        /// <param name="run">
        /// True: the CPU may run as soon as this returns. False: the registers are in place and the CPU is
        /// left stopped; the caller lets it run when the rest of the start is done.
        /// </param>
        /// <returns>False when the block holds no P; nothing is loaded then.</returns>
        /// <remarks>
        /// LOAD AND RUN CAN BE TWO STEPS (<paramref name="run"/>). On the 3022 interface SINTRAN's
        /// message is handled on the ND-100's thread, while this CPU's own thread looks every
        /// millisecond whether it may run. When the load itself set the CPU running, the first
        /// instruction could run - and fault - before the bridge had noted WHICH process it loaded,
        /// put in the answer of the monitor call, or installed the segment table; the fault was then
        /// written into another process's message. Measured 29 December 2026: "ND-500(0) error:
        /// Illegal physical segment" at the first program placed, in one start of about thirty. The
        /// microcode has no such gap: EXECUTE is the last thing it does (MSG_CONMC, 015706 and on).
        /// </remarks>
        public bool StartProcessFromContextBlock(uint ctxByteAddress, bool run = true)
        {
            uint p = ReadPhysical32(ctxByteAddress + 0x00);
            if (p == 0)
                return false;

            regs.PC = p;
            regs.L = ReadPhysical32(ctxByteAddress + 0x04);
            regs.B = ReadPhysical32(ctxByteAddress + 0x08);
            regs.R = ReadPhysical32(ctxByteAddress + 0x0C);
            regs.I1 = ReadPhysical32(ctxByteAddress + 0x10);
            regs.I2 = ReadPhysical32(ctxByteAddress + 0x14);
            regs.I3 = ReadPhysical32(ctxByteAddress + 0x18);
            regs.I4 = ReadPhysical32(ctxByteAddress + 0x1C);
            regs.A1 = ReadPhysical32(ctxByteAddress + 0x20);
            regs.A2 = ReadPhysical32(ctxByteAddress + 0x24);
            regs.A3 = ReadPhysical32(ctxByteAddress + 0x28);
            regs.A4 = ReadPhysical32(ctxByteAddress + 0x2C);
            regs.E1 = ReadPhysical32(ctxByteAddress + 0x30);
            regs.E2 = ReadPhysical32(ctxByteAddress + 0x34);
            regs.E3 = ReadPhysical32(ctxByteAddress + 0x38);
            regs.E4 = ReadPhysical32(ctxByteAddress + 0x3C);
            // ST1/ST2 - the status composite. Loaded as-is; the ALU/MIC/IDU STS
            // redistribution WRITEST1 performs is not modeled, so this restores
            // the saved word rather than re-deriving the per-unit pieces.
            regs.ST1 = ReadPhysical32(ctxByteAddress + 0x40);
            regs.ST2 = ReadPhysical32(ctxByteAddress + 0x44);

            // PS - the process's physical-segment-table index. HALFWORD in the
            // microcode (015043 NEW_PS_1 "TYP,HW ... D,MM,PS", 13-bit register
            // per ND-05.020.01 section 6.6), so mask rather than take 32 bits: a
            // dirty high halfword must not invent a segment. PHS is the shadow
            // the microcode writes from the same value (015044) - this emulator
            // keeps no separate PHS register, so PS alone carries it.
            regs.PS = ReadPhysical32(ctxByteAddress + 0x48) & 0x1FFF;

            // Domain limits and the trap vector base, context disp 23B-26B.
            regs.TOS = ReadPhysical32(ctxByteAddress + 0x4C);
            regs.LL = ReadPhysical32(ctxByteAddress + 0x50);

            // SLOT 22 (0x54) IS A HOLE IN THE ND500 HARDWARE - WE READ IT ANYWAY. [OPEN]
            //
            // Verified in the raw ND500 store CONT-STORE-10611, both directions:
            //   010407  ALU,ADIR A,XD,LL D,AM#20 POPRET         save slot 21: LL -> block
            //   010410  ...A,AL#23 D,AL#23 NEXT LCDECR...       save slot 22: NO block store
            //   010447  ALU,ADIR A,AM#20 D,LL JMP SLOW1 10462   load slot 21: block -> LL, then
            //   010462  ALU,ADIR A,XD,LL D,HL POPRET SLOW1      HL := LL   <- DERIVED
            //   010450  ALU,ADIR A,AM#20 POPRET                 load slot 22: no dest, discarded
            // So on the ND500 machine HL is never stored and never loaded: it is set equal to
            // LL at context-load time, and whatever sits at 0x54 in a block written by real
            // SINTRAN is free to be anything at all.
            //
            // WHICH GENERATION IS THIS? BOTH - and on the lane where it matters, ND500.
            // This routine is SHARED, not the SAMSON path (an earlier version of this comment had
            // that backwards). The 3022 card builds its servicer as ND500 and hands the
            // generation straight to the CPU, so there is one authority and they cannot drift:
            //     NDBusND500IF.cs:959   new Nd500MicrocodeServicer(this, Nd500Generation.ND500)
            //     NDBusND500IF.cs:1245  cpu.Generation = servicer.Generation;
            // Confirmed by BEHAVIOUR as well as by reading the constructor: the ND500-only arm
            // at Nd500MicrocodeServicer.cs:1785 (`understood = Generation == ND500`) is what
            // unblocked MON 50B on this lane - if the lane were B30 that arm could never have run.
            // So for the gate-5R lane the ND500 carve above IS authoritative, and this report is
            // expected to fire on a block written by real SINTRAN.
            //
            // WHY IT IS STILL NOT SIMPLY CHANGED TO HL := LL. Because the routine is shared, a
            // blanket derivation would also hit the ND-5000 path, and B30's CNTXTLOAD (014742) is
            // built completely differently - SC registers with D,DAC/D,IAC destinations, no D,HL
            // or D,LL anywhere in the image - so what the 5000 does with HL is uncarved. The fix,
            // when the report gives us a datapoint, is generation-gated, not blanket.
            //
            // So: keep reading the slot (unchanged behaviour), and report when it disagrees with
            // LL. Our own SaveProcessContextBlock writes HL there, so a round-trip of OUR block is
            // silent; a block written by real SINTRAN is the interesting case, and one sighting
            // settles what the 5000 actually puts in slot 22.
            uint slot22 = ReadPhysical32(ctxByteAddress + 0x54);
            if (slot22 != regs.LL && !_ctxSlot22Reported)
            {
                _ctxSlot22Reported = true;
                Logger.Log(
                    $"[ND-500] context block @0x{ctxByteAddress:X6}: slot 22 (0x54) = 0x{slot22:X8} "
                    + $"but LL = 0x{regs.LL:X8}. The ND500 microcode never writes this slot and "
                    + "derives HL := LL on load (010462B); we are taking the block's value. If this "
                    + "block came from real SINTRAN, slot 22 is meaningful on the 5000 and the "
                    + "ND500 hole does not apply - see the note at this line.",
                    Logger.LogLevel.Warning);
            }
            regs.HL = slot22;
            regs.THA = ReadPhysical32(ctxByteAddress + 0x58);

            // CED/CAD are BYTE transfers in the microcode (NEW_CED/NEW_CAD [V],
            // bus R2 review flag R2-4) - mask to the domain byte on load so a
            // dirty high word in the block can't create a phantom domain.
            regs.CED = ReadPhysical32(ctxByteAddress + 0x5C) & 0xFF;
            regs.CAD = ReadPhysical32(ctxByteAddress + 0x60) & 0xFF;

            // THE TRAP CONFIGURATION COMES FROM THE DIT WHEN THE CONTEXT BLOCK DOES NOT CARRY IT.
            //
            // MEASURED 2026-08-31 on the live octobus place-domain run: after a completed 3START
            // (startSeen=1 startMicfu=23B startTaken=True) the CPU reported THA=0x00000000, while
            // SINTRAN had written pcb_tha during the same command - one of twelve PHYSWR into the
            // DIT at ND-500 physical 0x96..0xC7. So the block's slot 0x58 is zero and the DIT's
            // copy is not.
            //
            // The microcode agrees with the DIT, not the block: LOADCT_THA (0o11166) reads
            // DPA+0x36 == PCB 0xB6 == pcb_tha, and its siblings LOADCT_OTE/CTE/MTE/TEMM read
            // DPA+0x16/0x1E/0x26/0x2E. Raw-decoded in
            // MicrowordDecodeTests.ContextLoad_TrapConfigRoutines_RawDecodeDump.
            //
            // WHY THIS IS CONDITIONAL RATHER THAN UNCONDITIONAL. This routine is SHARED between
            // the ND-500 (3022) and ND-5000 (octobus) lanes - the slot-22 note above says so and
            // explains that a blanket change here hits both. A block that DOES carry a THA is
            // therefore left alone; only a zero slot is filled from the architecturally correct
            // source. That keeps every existing lane's behaviour and changes only the case that
            // was measurably broken.
            //
            // WITHOUT THIS, NO TRAP THIS PROCESS RAISES CAN EVER BE DELIVERED: the dispatch gate
            // requires regs.THA != 0, so a zero THA silently disables the whole trap path for the
            // started process. That is not a subtle degradation - it is every trap, including the
            // page faults the swapper exists to service.
            //
            // FALSIFIABLE: THA must be non-zero after a completed 3START on the octobus harness.
            // THA ONLY. This used to call LoadTrapConfigFromDIT, which also assigns OTE, CTE,
            // MTE and TEMM from the PCB - so every context switch reset the RUNNING program's own
            // trap enables to SINTRAN's static zeros. MEASURED (standoff 283): cpu-stat sets
            // OTE1 := 0x0F01DA00 at its own `ote1:=`, and two trail entries later the next switch
            // clears it, never to be set again. Bit 27 is STO, the trap its heap allocator depends
            // on. The comment above says "only a zero slot is filled from the architecturally
            // correct source" - that was the intent, and now it is what the code does.
            // DITBASE IS PER-PROCESS: it is the physical base of THIS process's process segment
            // (PS), so it has to follow PS on every context load - a 3START and a switch back to
            // a parked process alike. Until 2026-09-26 it was declared only on the 3START path
            // (Nd500CpuProcessBridge -> LoadDomainStateFromProcessSegment), so after a switch
            // the CPU kept the PREVIOUS process's table: measured on the octobus LED-FORTRAN run,
            // the swapper (PS=3, table 0x00074000) was resumed with DITBASE=0x000D9000, the
            // domain's (PS=10). Every DIT reader below and in CpuND500.Domain.cs (the THA fill
            // here, ENTM/RETM domain state, the caller-context save) then read the wrong table.
            // Two-process audit finding 8. Only the BASE is re-derived here; the trap enables
            // stay untouched for the reason given above.
            RedeclareDitBaseFromProcessSegment();
            LoadTrapWordsFromProcessBlock(ctxByteAddress);

            if (regs.THA == 0 && regs.DitConfigured)
            {
                LoadTrapHandlerAddressFromDIT((byte)regs.CED);
            }

            // Translation is unconditional on the ND-5000 (see the remarks above):
            // the MMS baby card always translates, and the microcode has no enable
            // step. A process started from a context block therefore runs
            // translated from instruction one.
            programMMUEnabled = true;
            dataMMUEnabled = true;

            // THE TRAPPING-P PAIR IS PER-PROCESS STATE. CLEAR IT, OR THE NEW PROCESS INHERITS
            // THE PREVIOUS ONE'S LAST INSTRUCTION ADDRESS. [standoff 288, task T7]
            //
            // regs.P1 is "the instruction that actually failed" (ND-05.017.01 ch.6 STEP 2 prints
            // P and P1 side by side and annotates P1 as "<Failing instruction>"), and
            // CpuND500.Trap.cs latches it from _currentInstructionAddress on EVERY trap.
            // _currentInstructionAddress is written in exactly one place - the top of an
            // instruction, CpuND500.Execute.cs:518 - and was never cleared, so it is global CPU
            // state where the hardware's is per-process.
            //
            // A trap raised by the SERVICER has no instruction behind it: the MON answer
            // write-back can fault while no macro instruction is executing at all. Without this
            // clear, P1 then holds whatever the LAST process to execute anything was doing, and
            // two behavioural consumers believe it:
            //   Nd500CpuProcessBridge.cs:207-211  RESTART-P assigns cpu.regs.PC = P1
            //   Nd500CpuProcessBridge.cs:1011-1012 the monitor-stop context save writes it as
            //                                      overrideP into the SAVED context block
            // so a stale P1 corrupts the resume PC and the stored context together. That is
            // exactly how cpu-stat was parked at 0x0800823F - the SWAPPER's code - before the
            // copy-overrun fix removed the trap that triggered it. Corroborated inside one trap
            // record: the operand decode printed the swapper's B/R while the live registers on
            // the same line held the domain's.
            //
            // Both consumers ALREADY guard on P1 != 0 and fall back to regs.PC. Zeroing here is
            // what makes those guards reachable: until this process executes its own first
            // instruction there IS no trapping instruction, and 0 is the honest answer. After
            // that first instruction _currentInstructionAddress is this process's own and P1 is
            // meaningful again.
            //
            // Same rule as [[nd-cpu-per-process-state-and-pf-rootcause]]: decode and execution
            // state belongs to a process, not to the CPU.
            _currentInstructionAddress = 0;
            regs.P1 = 0;

            Logger.Log($"[ND-500] StartProcess (SAMSON): context block @0x{ctxByteAddress:X6} loaded - P=0x{p:X8} PS={regs.PS} CED={regs.CED} CAD={regs.CAD} THA=0x{regs.THA:X8} (translation ON)", Logger.LogLevel.CPU);

            SetStopMode(run ? StopMode.NONE : StopMode.WAIT); // armed - EXECUTE resumes at loaded P
            return true;
        }

        /// <summary>
        /// Write the live registers back into a process's context block - the SAVE half of the
        /// microcode's context switch, and the exact mirror of
        /// <see cref="StartProcessFromContextBlock"/>. Same offsets, same order, opposite
        /// direction; keep the two together, because a save that misses a field silently
        /// resurrects a stale value the next time that process is loaded.
        /// </summary>
        /// <remarks>
        /// <para>
        /// 011473B is the context save/load decision, and it is on the prologue that 3START,
        /// 3TRACO, 3MONCO and 3WMONCO ALL enter (010207B/010210B) - so a monitor-call restart
        /// naming a different process switches context exactly like a start does:
        /// </para>
        /// <code>
        /// 011473  is AM#10 == AM#22 ?          loaded process vs wanted process
        /// 011474  AM#20 := AM#10 &lt;&lt; 8 ; if same -&gt; POPRET, else CALL 010330B (SAVE)
        /// 011477  AM#20 := AM#22 &lt;&lt; 8 ; CALL 010337B (LOAD)
        /// 011500  AM#10 := AM#22
        /// </code>
        /// <para>
        /// PROVEN in ND500-PROCESS-LIFECYCLE.md section 2.2: one block per process, 400B = 256
        /// bytes apart, base = process index &lt;&lt; 8 - which is the same geometry this emulator
        /// already uses for the start path (ContextBlockAreaBase + 0x100 + 0x100*X5CPU). When
        /// the wanted process is already the loaded one the save AND the load are skipped
        /// entirely; 011475B-011517B runs only on an actual change.
        /// </para>
        /// <para>
        /// Why it matters here: without the save, resuming a restart for another process runs
        /// the CURRENT process's registers. Measured on cpu-stat - the domain page-faults and
        /// parks, SINTRAN sends a 3MONCO restart for the SWAPPER, and the domain re-executes
        /// from its own faulting PC because its registers were never swapped out.
        /// </para>
        /// </remarks>
        /// <param name="ctxByteAddress">ND-500 PHYSICAL byte address of the context block.</param>
        /// <param name="overrideP">
        /// When set, written to the P slot instead of <c>regs.PC</c>. This exists for ONE reason:
        /// a process that parked on a RETRYABLE fault must resume ON the faulting instruction, and
        /// <c>regs.PC</c> is not that address.
        /// <para>
        /// ND documents two P registers precisely because they differ here - ND-05.017.01
        /// Appendix A lists register 0 "Trapping P register" and register 1 "Restart P register",
        /// and the TRAP message carries both (ND-05.012.01 section 13.16: link.12 Trapping P,
        /// link.14 Restart P). P runs AHEAD of the fault because the fetch advances it before the
        /// instruction executes; P1 is the instruction that actually failed.
        /// </para>
        /// <para>
        /// MEASURED 2026-08-24, CPU-STAT under real SINTRAN. Its entry code disassembles as
        ///   08000004: call $0x800453A
        ///   0800000A: w1 := $0x8000004
        ///   08000010: w1 =: b.0xC
        /// Fetching the CALL TARGET page-faulted (P1=0x08000004, P=0x0800000A). The park saved
        /// regs.PC, so the restart reloaded 0x0800000A and THE CALL WAS SKIPPED. The callee builds
        /// the stack frame, so B stayed 0, and the B-relative store at 0x08000010 then addressed
        /// segment 0 - which has no capability - and died as MM_ZEROCAP "capability is ZERO -
        /// segment 0 is not in domain 0". Three symptoms, one cause: a skipped instruction.
        /// </para>
        /// Left as a parameter rather than always using P1: a MON-call park resumes AFTER the
        /// CALLG and must keep regs.PC. Only the caller knows which kind of stop this is.
        /// </param>
        public void SaveProcessContextBlock(uint ctxByteAddress, uint? overrideP = null)
        {
            WritePhysical32(ctxByteAddress + 0x00, overrideP ?? regs.PC);
            WritePhysical32(ctxByteAddress + 0x04, regs.L);
            WritePhysical32(ctxByteAddress + 0x08, regs.B);
            WritePhysical32(ctxByteAddress + 0x0C, regs.R);
            WritePhysical32(ctxByteAddress + 0x10, regs.I1);
            WritePhysical32(ctxByteAddress + 0x14, regs.I2);
            WritePhysical32(ctxByteAddress + 0x18, regs.I3);
            WritePhysical32(ctxByteAddress + 0x1C, regs.I4);
            WritePhysical32(ctxByteAddress + 0x20, regs.A1);
            WritePhysical32(ctxByteAddress + 0x24, regs.A2);
            WritePhysical32(ctxByteAddress + 0x28, regs.A3);
            WritePhysical32(ctxByteAddress + 0x2C, regs.A4);
            WritePhysical32(ctxByteAddress + 0x30, regs.E1);
            WritePhysical32(ctxByteAddress + 0x34, regs.E2);
            WritePhysical32(ctxByteAddress + 0x38, regs.E3);
            WritePhysical32(ctxByteAddress + 0x3C, regs.E4);
            WritePhysical32(ctxByteAddress + 0x40, regs.ST1);
            WritePhysical32(ctxByteAddress + 0x44, regs.ST2);
            // SLOTS 0x48-0x58: THE ND-5000 SAVE WRITES NONE OF THEM. [V] 2026-08-28
            //
            // Measured by sweeping the real B30 image, not by reading the routine's shape:
            // MicrowordDecodeTests.WholeImage_WhoTouchesContextSlots48To58ThroughTheContextBase
            // walks all 491 AA=7 address words in all 16384 microwords and finds ZERO writes and
            // FIVE reads of ctx+0x48/0x54/0x58. CNTXTSAVE (0o14666-0o14741) writes exactly 21
            // slots - 0x04..0x40, 0x44, 0x5C, 0x60, 0x6C, 0x70 - under a filter widened to every
            // write op (2/4/7) and every base register, so the absence is a fact about the machine
            // and not about the filter.
            //
            // The direction is what matters. These are not slots the machine leaves spare: they
            // are INPUTS it consumes. 0o14777 loads 0x48 inside CNTXTLOAD - a value the save never
            // wrote - and MSG_UNIX5RE (0o16031/0o16033) and MSG_UNIX5REL (0o16104/0o16106) read the
            // 0x54/0x58 pair while handling a mailbox message. SINTRAN fills them; the ND-5000
            // reads them back. Anything we put there is read by the microcode as if SINTRAN had
            // said it.
            //
            // (An earlier account had this backwards - "TRAP_GEN1 copies ctx+0x54 into the stop
            // message as the first status word". That is refuted; TRAP_GEN1 reads AA=2 at
            // 0x14/0x18/0x1E/0x22 and AA=6 at 0x58/0x5C and touches no context block through AA=7.
            // Same conclusion, opposite mechanism, and the mechanism is what tells you how far the
            // conclusion travels.)
            //
            // A SECOND REASON, which is about the instruments: LoadProcessContextBlock reports when
            // ctx+0x54 disagrees with LL, to catch what real SINTRAN puts in slot 22 - and its own
            // comment says "our own SaveProcessContextBlock writes HL there, so a round-trip of OUR
            // block is silent". Writing the slot was blinding the very report built to read it.
            //
            // NOT CHANGED ON THE CLASSIC LANE, deliberately. The classic store's own save is
            // verified to skip slot 22 as well (CONT-STORE-10611 @010410 stores nothing) while it
            // DOES save THA at 0x58 (@010411), so the classic write set differs from both ours and
            // the ND-5000's. That is a real divergence and it is left [OPEN] rather than fixed
            // blind: this session owns the ND-5000/octobus lane, and quietly changing what the
            // 3022 lane writes underneath a run in progress is how a measurement gets stolen.
            //
            // 0x6C and 0x70 are the mirror gap - CNTXTSAVE writes them and we write nothing there.
            // Left [OPEN]: what the machine puts in them is not carved, and inventing a value is
            // worse than leaving a slot untouched.
            // 0x4C AND 0x50 ARE SAVED ON BOTH LANES. THEY ARE THE ONLY TWO SLOTS IN THIS GROUP
            // THAT THE MICROCODE NEITHER WRITES NOR READS.
            //
            // The reason the other three are gated is that the ND-5000 READS them - 0o14777 reads
            // ctx+0x48 inside CNTXTLOAD, and MSG_UNIX5RE/MSG_UNIX5REL read the 0x54/0x58 pair - so
            // anything we put there is consumed by the microcode as if SINTRAN had said it. That
            // argument does not apply to 0x4C and 0x50: the whole-image AA=7 sweep
            // (WholeImage_WhoTouchesContextSlots48To58ThroughTheContextBase, and the fuller
            // CntxtSaveAndLoad_CompleteContextSlotMap_RawDecodeDump) finds them touched by NOTHING
            // through the context base, in either direction. Writing them cannot mislead the
            // machine, because the machine never looks.
            //
            // AND OUR OWN LOAD ALREADY READS THEM (LoadProcessContextBlock, ctx+0x4C -> TOS and
            // ctx+0x50 -> LL). A read with no matching write is not "leaving a slot untouched" -
            // it is loading zero on every context switch. MEASURED, standoff 281: cpu-stat sets
            // TOS = 0x0001FFFC with its own `tos:=`, exactly the top of the scratch segment it
            // just allocated, and the next switch to the swapper sets it to 0; the same switch
            // destroys the swapper's own 0x08026198 from its INIT, which is where its
            // stack-overflow status bits come from. One missing write, both processes.
            //
            // NOT A GUESS ABOUT WHERE THE REAL MACHINE KEEPS TOS. The save DOES write 0x6C and
            // 0x70, which we handle nowhere, and TOS may well live there; that identification is
            // still [OPEN] and needs CNTXTSAVE executed with known register values to settle. This
            // change makes OUR save and OUR load agree, using slots the machine ignores, which is
            // correct under either answer and can be moved wholesale if 0x6C/0x70 are identified.
            WritePhysical32(ctxByteAddress + 0x4C, regs.TOS);
            WritePhysical32(ctxByteAddress + 0x50, regs.LL);

            if (Generation != Servicer.Nd500Generation.ND5000)
            {
                // PS is a 13-bit halfword register - store it the width the load reads it.
                WritePhysical32(ctxByteAddress + 0x48, regs.PS & 0x1FFF);
                WritePhysical32(ctxByteAddress + 0x54, regs.HL);
                WritePhysical32(ctxByteAddress + 0x58, regs.THA);
                if (TrapEnablesAreInProcessBlock)
                {
                    StoreTrapWordsInProcessBlock(ctxByteAddress);
                }
            }
            // CED/CAD are BYTE transfers in the microcode - same mask as the load.
            WritePhysical32(ctxByteAddress + 0x5C, regs.CED & 0xFF);
            WritePhysical32(ctxByteAddress + 0x60, regs.CAD & 0xFF);

            Logger.Log($"[ND-500] SaveProcess: context block @0x{ctxByteAddress:X6} written - "
                + $"P=0x{regs.PC:X8} PS={regs.PS} CED={regs.CED} CAD={regs.CAD}", Logger.LogLevel.CPU);
        }

        /// <summary>
        /// Bounded inline run: execute instructions until the CPU sets any stop
        /// bit (CRASHED/HALT/WAIT/...) or the step cap is reached. This is the
        /// synchronous/deterministic mode of architecture §3.2; the R1b thread
        /// loop wraps the same core with a wake event and no cap.
        /// </summary>
        /// <param name="maxSteps">Safety cap on executed instructions.</param>
        /// <returns>Number of instructions executed.</returns>
        public int RunUntilStop(int maxSteps)
        {
            int steps = 0;
            while (steps < maxSteps && StopMode == StopMode.NONE)
            {
                try
                {
                    ExecuteOne();
                }
                catch (Exception)
                {
                    // TickCpu already recorded CRASHED + the reason before
                    // rethrowing (CpuND500.Execute.cs); the run simply ends.
                    break;
                }
                steps++;
            }
            return steps;
        }

        // ── M1: the real MON-call exit seam (architecture §3.1) ──

        /// <summary>
        /// When attached, segment-31 CALLGs (MON calls) go to the ND-100 through
        /// the mailbox (MOCALL stop record -> answer -> level-12/answer frame)
        /// and the emulated SINTRAN_EMULATION MON layer is DISABLED OUTRIGHT
        /// (mode policy, user decision 2026-07-17) - it must never silently
        /// shadow the real path per call. Attach via Nd500CpuProcessBridge.
        /// </summary>
        public Servicer.IMonitorCallSink MonitorCallSink { get; set; }

        /// <summary>
        /// T1: when attached, a non-ignorable/fatal trap with NO local THA
        /// handler becomes a stop-to-ND-100 (trap stop record STOPR=2 in the
        /// activation message) instead of the legacy CPUException throw. The
        /// local-handler dispatch stays FIRST - it is the microcode's TRAP_ENT
        /// local-DIT path. Attach via Nd500CpuProcessBridge.
        /// </summary>
        public Servicer.ITrapSink TrapSink { get; set; }

        // ── R1b: the CPU's own host thread at full speed (architecture §3.2) ──
        // One CPU = one thread. The thread PARKS (blocks on the wake event, zero
        // host CPU) whenever any stop bit is set - IDLE, MON stop, trap stop,
        // crash - exactly the microcode's IDLE loop shape. A doorbell (mailbox
        // activation, kick, restart) clears the stop state and calls
        // WakeRunThread(). Shutdown is cooperative (flag + wake + join) - the
        // no-kill rule applies to processes, not to our own managed thread's
        // orderly exit.

        private System.Threading.Thread _runThread;
        private readonly System.Threading.AutoResetEvent _wake = new System.Threading.AutoResetEvent(false);
        private volatile bool _runThreadStopRequested;

        /// <summary>An idle-park iteration hook: called each time the thread parks
        /// (e.g. the octobus host drains its doorbell ring here). May be null.</summary>
        // Auto-property (was a public field) so it satisfies INd500ProcessCpu.OnRunThreadPark
        // - identical read/write semantics for every existing caller.
        public Action OnRunThreadPark { get; set; }

        /// <summary>
        /// Called on the run thread each time it finds the CPU still parked after
        /// <see cref="OnRunThreadPark"/> has run: no process is executing. The octobus bridge
        /// uses it to write X5PRO := -1.
        /// </summary>
        public Action OnRunThreadStillParked { get; set; }

        /// <summary>
        /// Set from another thread to ask the run thread to call <see cref="OnPreempt"/> before
        /// the next instruction. Used for the octobus kick that takes a running process off the
        /// CPU; the work must be done on this thread, between two instructions.
        /// </summary>
        public volatile bool PreemptRequested;

        /// <summary>Runs on the run thread when <see cref="PreemptRequested"/> was set.</summary>
        public Action OnPreempt { get; set; }

        /// <summary>
        /// The lock under which SINTRAN's messages are carried out; the bridge gives it. The run thread
        /// takes it when an instruction is about to stop with a monitor call or a fault, and gives it
        /// back when that instruction has ended.
        /// </summary>
        /// <remarks>
        /// On the 3022 interface the messages are carried out on the ND-100's thread. The stop is
        /// answered in the middle of the instruction, and SINTRAN can answer at once with a message that
        /// loads another process. The rest of the instruction then wrote its return address and cleared
        /// its call in the registers of that other process. The machine does one thing at a time: the
        /// microprogram reaches its idle loop, where it takes the next message, after the instruction.
        /// </remarks>
        internal object MessageLock { get; set; }

        /// <summary>The lock the run thread holds now, or null. Used by the run thread only.</summary>
        private object _heldMessageLock;

        /// <summary>The run thread is about to stop: no message is carried out until <see cref="EndStop"/>.</summary>
        private void BeginStop()
        {
            // On any other thread the caller is inside a message already, or there is only one thread.
            if (_heldMessageLock != null || MessageLock == null
                || !ReferenceEquals(System.Threading.Thread.CurrentThread, _runThread))
                return;
            object messageLock = MessageLock;
            System.Threading.Monitor.Enter(messageLock);
            _heldMessageLock = messageLock;
        }

        /// <summary>The instruction has ended: messages may be carried out again.</summary>
        private void EndStop()
        {
            object messageLock = _heldMessageLock;
            if (messageLock == null)
                return;
            _heldMessageLock = null;
            System.Threading.Monitor.Exit(messageLock);
        }

        /// <summary>True while the run thread is alive.</summary>
        public bool RunThreadActive => _runThread != null && _runThread.IsAlive;

        /// <summary>
        /// Start the CPU's host thread at FULL host speed (TurboMode - no cycle
        /// pacing; safe because the mailbox protocol is flag-driven, not
        /// delay-driven [architecture §3.2]). Idempotent.
        /// </summary>
        public void StartRunThread(string name = "ND500-CPU")
        {
            if (RunThreadActive)
                return;

            _runThreadStopRequested = false;
            TurboMode = true;
            _runThread = new System.Threading.Thread(RunThreadBody)
            {
                IsBackground = true,
                Name = name
            };
            _runThread.Start();
        }

        /// <summary>Cooperative shutdown: request, wake, join (bounded).</summary>
        public void StopRunThread(int joinTimeoutMs = 5000)
        {
            if (_runThread == null)
                return;
            _runThreadStopRequested = true;
            _wake.Set();
            _runThread.Join(joinTimeoutMs);
            _runThread = null;
        }

        /// <summary>
        /// Doorbell: wake a parked run thread (mailbox activation, kick, 3MONCO
        /// restart). The caller is responsible for having cleared the stop state
        /// first (StartProcessFromRegisterImage / a future Resume) - waking a
        /// still-stopped CPU just re-parks it after the park hook runs.
        /// </summary>
        public void WakeRunThread() => _wake.Set();

        /// <summary>
        /// Park the CPU in its IDLE state (INd500ProcessCpu). On the functional CPU this is
        /// <c>regs.stopMode = WAIT</c> - the microcode's IDLE shape - set only when currently
        /// running (NONE), so an already-parked/stopped CPU is left alone. A taken
        /// start/activation clears WAIT and the run thread executes from P. The microcode
        /// adapter implements the same contract by holding its tick loop instead.
        /// </summary>
        public void ParkOnIdle()
        {
            if (StopMode == StopMode.NONE)
                SetStopMode(StopMode.WAIT);
        }

        /// <summary>
        /// How long a PARKED run thread waits on the doorbell before re-running the park hook.
        /// </summary>
        /// <remarks>
        /// <para>This exists because the ND-5000 IDLE state is a POLL, not a block. The station's
        /// own documentation of the doorbell protocol (OctobusND5000Station, "O1 mailbox layer"):
        /// <i>"SINTRAN's ACT51 writes X5ACT := 0 (idle-wakeup, NO kick); the microcode IDLE loop
        /// POLLS X5ACT, re-arms it to 1 and walks the X5BEX chain. The kick (N100KICK=1) is the
        /// PREEMPT path only."</i></para>
        /// <para>An UNBOUNDED <c>WaitOne()</c> therefore models only half the protocol: it wakes on
        /// a kick, but the ORDINARY activation is a bare memory write that raises no event at all.
        /// Whether the run thread ever noticed a start message then came down to timing, which is
        /// exactly the observed symptom - the identical isolated test run alternated between
        /// "start-swapper OK, PC advances to 0x08000687" and "start-swapper STALL, PC=0, no start
        /// message processed at all" (handoff 7.7.3, 2026-07-29).</para>
        /// <para>This is a HOST-SIDE poll period, not an emulated quantity: it is how often we look
        /// at X5ACT, the same way the microcode's idle loop does continuously. It is deliberately
        /// NOT derived from anything in the machine - there is no guest-visible value here to
        /// derive - and it must stay small enough that SINTRAN never out-waits us. 1 ms costs
        /// ~1000 cheap drains/second while parked.</para>
        /// </remarks>
        private const int ParkPollIntervalMs = 1;

        /// <summary>
        /// Clock cycles this CPU has executed on its own run thread. Written by that thread
        /// only; read by 'nd5000 status' to show that THIS CPU, and not another one, executes.
        /// </summary>
        public long RunThreadCycles;

        private void RunThreadBody()
        {
            while (!_runThreadStopRequested)
            {
                if (StopMode != StopMode.NONE)
                {
                    // Parked: near-zero host CPU until a doorbell. The park hook lets
                    // the host drain doorbell rings ON THIS THREAD (the servicer
                    // is single-threaded by contract).
                    OnRunThreadPark?.Invoke();
                    if (StopMode != StopMode.NONE && !_runThreadStopRequested)
                    {
                        // Looked at once more under the lock: a message may have started a process
                        // since, and "nothing is executing" would then be written after it.
                        BeginStop();
                        try
                        {
                            if (StopMode != StopMode.NONE)
                                OnRunThreadStillParked?.Invoke();
                        }
                        finally
                        {
                            EndStop();
                        }
                        _wake.WaitOne(ParkPollIntervalMs);
                    }
                    continue;
                }

                if (PreemptRequested)
                {
                    PreemptRequested = false;
                    OnPreempt?.Invoke();
                    continue;
                }

                try
                {
                    ExecuteOne();
                    RunThreadCycles++;
                }
                catch (Exception)
                {
                    // CRASHED + reason already recorded by TickCpu; the next
                    // loop iteration parks on the stop bit.
                }
                finally
                {
                    EndStop();   // only when this instruction stopped; see MessageLock
                }
            }
        }
    }
}
