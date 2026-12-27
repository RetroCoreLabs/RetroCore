//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND100.Sintran;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using static RetroCore.Common.Numeric;

namespace RetroCore.CPU.ND100
{
    /// <summary>
    /// ND-100 CPU is a 16 bit parallel processor designed around the bit slice ALU (arithmetic logic unit) element.
    ///
    /// Although a standard ND-100 word is 16 bits, the computer has a comprehensive instruction set which includes operations on:
    /// 
    /// — Bits
    /// — Bytes
    /// — Single words
    /// — Double words
    /// — Triple words
    /// — Registerfile
    /// — Fixed or floating point arithmetic (32 - or 48 - bit word)
    /// 
    /// </summary>
    /// ND WIKI: http://www.ndwiki.org/wiki/Main_Page
    /// Reference manuals: http://sintran.com/sintran/library/libhw/libhw.html
    /// ND110 http://www.ndwiki.org/wiki/ND-110_CPU
    /// PROG file format: http://www.ndwiki.org/wiki/PROG_File_Format
    /// BPUN file format: http://www.ndwiki.org/wiki/BPUN_File_Format
    [CpuDescription(
        endian: "BigEndian",
        addressBits: 16,
        numericPresentation: "Octal",
        callStackConvention: "LinkRegister",
        linkRegister: "L")]
    public partial class CpuND100 : CpuBase
    {
        // Opt-in DETERMINISTIC IDLE FAST-FORWARD (task #55). Default OFF: only the headless ND-5000
        // microword boot probe enables it (via ND100Machine.TryEnableDeterministicIdleSkip), so every
        // other test and the production/wall-clock path are byte-for-byte unaffected. See the idle
        // block in ExecuteOneClockCycleImpl. Measured: ND-500 monitor "status" ~18min -> ~185s.
        public bool IdleSkipEnabled = false;
        // Diagnostics: level-0 idle-skip gate entries, and how many actually fired a timer pulse.
        public long IdleSkipEntries;
        public long IdleSkipPulses;

        public enum CpuType
        {
            ND10,
            ND100,
            ND100CE,
            ND100CX,
            ND110, // ND110 Standard
            ND110CX,
            ND120CX
        }

        public enum FPPType
        {
            FPP32,
            FPP48,
        }

        public enum MMSType
        {
            /// <summary>
            /// 4 page tables
            /// </summary>
            MMS1,

            /// <summary>
            /// 16 page tables
            /// Type 2 is neccesary for  VSX (Virtual Storage Extended)
            /// </summary>
            MMS2
        }

        #region Delegates
        /// <summary>
        /// Delegate for IDENT instruction - identifies IO device on given interrupt level.
        /// Returns ident code if device found with active interrupt, -1 otherwise.
        /// </summary>
        public delegate int IdentIODeviceHandler(ushort level);

        /// <summary>
        /// Handler for IDENT instruction - set by ND100Machine to route to machine-level device scanning.
        /// When set, IDENT uses this instead of the legacy IOPort event path.
        /// </summary>
        public IdentIODeviceHandler OnIdentIODevice { get; set; }
        #endregion

        #region Internal variables
        public CpuType cpuType = CpuType.ND100;
        public MMSType mmsType = MMSType.MMS1;
        public FPPType fppType = FPPType.FPP32;

        public Registers regs;
        public Instructions instructions; // must be public so Unit test can read it
        private OpCom opcom;
        public ControlPanel controlPanel;
        public SintranLayer sintran;
        #endregion

        #region CPU identity (VERSN, opcode 140133)

        /// <summary>
        /// BACK-WIRING PROM image reported byte-by-byte by the VERSN instruction, 16 bytes long.
        /// </summary>
        /// <remarks>
        /// VERSN returns ONE byte per execution: the byte index comes from A bits 8-11 (0..15) and the
        /// selected byte is placed in the D register. See "ND-06.029.1 EN ND-110 Instruction Set" page 97.
        ///
        /// WHAT THIS ACTUALLY IS (verified): these bytes are NOT an opaque "installation number".
        /// They are the ND-110/ND-120 BACK-WIRING PROM, read by VERSN itself through the dedicated
        /// microcode IDB source IDBS,INR (code 35 octal) which is wired to eight backplane pins; the
        /// CPU board drives PIL[3:0] out to the B-plug and reads INR[7:0] back.
        ///   - E:\Dev\Ronny\nd-120\Verilog\DECODE-GateArray\DGA\circuit\DECODE_DGA_IDBS.v line 32
        ///   - E:\Dev\Ronny\nd-120\Verilog\CPU-BOARD-3202\circuit\ND3202D.v lines 83 and 89
        /// The byte address is the PIL, loaded from A bits 8-11 by COMM,LDPIL. A documented microcode
        /// bug (LDPIL has not settled when the next microword samples IDBS,INR) means the CURRENT PIL
        /// is used, which is why SINTRAN's GCPUNR runs VERSN once on each of levels 0-7 to collect
        /// bytes 0-7 ("DUE TO ERROR IN MICROPROGRAM THE VERSN INSTRUCTION HAS TO BE EXECUTED ON THE
        /// LEVEL CORRESPONDING TO THE BYT NO. TO BE READ",
        /// E:\Dev\Ronny\NDInsight\SINTRAN\NPL-SOURCE\NPL\PH-P2-OPPSTART.NPL lines 3534-3570).
        /// GCPUNR also sets A = level &lt;&lt; 8 before each VERSN, so the A-based index used here returns
        /// exactly the same byte the real hardware would return. No separate device, memory region or
        /// IOX port is needed to model the PROM.
        ///
        /// DECODED LAYOUT (bytes 0-7, all verified against GCPUNR):
        ///  - byte 0 (MSB) + byte 1 (LSB) = INF0 = SYSNO, printed by SINTRAN as "CPU NUMBER".
        ///    Skipped (SINTRAN keeps its image-baked value) when the word is -1.
        ///  - byte 2 (MSB) + byte 3 (LSB) = INF1 = HWINFO(2) system type, printed as "CPU TYPE".
        ///    Skipped when the word is -1.
        ///  - byte 4 = high byte of INF2 = NLEGU, the number of legal users.
        ///    Skipped when byte 4 = 0377 octal (255). Byte 5 (INF2 low byte) is NEVER read by SINTRAN.
        ///  - byte 6 (MSB) + byte 7 (LSB) = INF3 = signature word, MUST be 52652 octal = 21930 = 0x55AA.
        ///    Any other value makes GCPUNR exit immediately and SINTRAN keeps its image-baked banner.
        ///  - bytes 8-15 are NOT read by SINTRAN and their real meaning is UNKNOWN. They are filler.
        ///
        /// The array MUST stay 16 entries long. A bits 8-11 form a full 4-bit index, so any short array
        /// makes the last index (15) throw IndexOutOfRangeException. It used to be 15 entries.
        ///
        /// Per-CPU-instance (NOT static) so each emulated machine can report its own identity.
        /// The contents default per CPU type; see <see cref="DefaultInstallationNumber"/>.
        /// </remarks>
        public readonly byte[] VersnInstallationNumber = DefaultInstallationNumber(CpuType.ND110CX);

        /// <summary>Byte index of the SYSNO high byte in the back-wiring PROM image.</summary>
        public const int VersnPromSysnoHighByte = 0;

        /// <summary>Byte index of the SYSNO low byte in the back-wiring PROM image.</summary>
        public const int VersnPromSysnoLowByte = 1;

        /// <summary>Byte index of the HWINFO(2) system-type high byte in the back-wiring PROM image.</summary>
        public const int VersnPromSystemTypeHighByte = 2;

        /// <summary>Byte index of the HWINFO(2) system-type low byte in the back-wiring PROM image.</summary>
        public const int VersnPromSystemTypeLowByte = 3;

        /// <summary>Byte index of NLEGU (number of legal users) in the back-wiring PROM image.</summary>
        public const int VersnPromLegalUsersByte = 4;

        /// <summary>
        /// Byte index of the INF2 low byte, which SINTRAN never reads (GCPUNR only uses INF2 SHZ -10).
        /// </summary>
        public const int VersnPromUnusedByte = 5;

        /// <summary>Byte index of the signature high byte (0x55) in the back-wiring PROM image.</summary>
        public const int VersnPromSignatureHighByte = 6;

        /// <summary>Byte index of the signature low byte (0xAA) in the back-wiring PROM image.</summary>
        public const int VersnPromSignatureLowByte = 7;

        /// <summary>
        /// Signature word GCPUNR requires at INF3 (bytes 6-7): 52652 octal = 21930 decimal = 0x55AA.
        /// </summary>
        /// <remarks>
        /// Source: PH-P2-OPPSTART.NPL line 3562, "IF INF3&gt;&lt;52652 THEN EXIT FI  % NOT CORRECT PROM".
        /// NOTE: NDInsight SINTRAN\OS\03-CPU-DETECTION-AND-INITIALIZATION.md used to give the decimal
        /// as 22186; that was wrong - 52652 octal is 21930.
        /// </remarks>
        public const ushort VersnPromSignature = 0x55AA;

        /// <summary>
        /// Signature word presented at INF3 (bytes 6-7) when no identity key has been set, and for
        /// SINTRAN versions that PREDATE GCPUNR (version K and earlier, machine config key "sintran K").
        /// This is the DEFAULT content of bytes 6-7 since 2026-10-29; see <see cref="DefaultInstallationNumber"/>.
        /// </summary>
        /// <remarks>
        /// WHY THIS EXISTS: SINTRAN K halts if it sees <see cref="VersnPromSignature"/>. Verified by CPU
        /// trace on BIGDISK0-K-102.IMG (2026-07-28) and again on BIGDISK0-K-100.IMG (2026-10-29, ND120CX
        /// and ND110CX): the K start-up code enables PIE = 0300 octal (levels 6 and 7 ONLY), runs
        /// "VERSN; WAIT" on each to read PROM bytes 6 and 7, assembles them into 0x55AA, compares against
        /// its own constant, and ON MATCH does "JMP I *21" to an "IOF; WAIT" stop stub at address 2.
        /// Presenting an L-era PROM to a K kernel therefore stops the machine dead, with nothing on the
        /// console.
        ///
        /// K reads ONLY bytes 6-7 - it never touches bytes 0-5 - so SYSNO / HWINFO(2) / NLEGU are
        /// meaningless on K. There, CPU number and CPU type come from the NEW-SYSTEM program and live in
        /// the disk image (ND-60230-5-EN SINTRAN III Release Information K-version, section 1.7).
        ///
        /// VALUE NOT VERIFIED. What a genuine pre-L back-wiring PROM held is UNKNOWN - no dump was
        /// available, and it is not known whether K wants a SPECIFIC value or merely "anything that is
        /// not 0x55AA". Only the latter was measured. 0x0000 is chosen to represent a machine that
        /// predates the feature (blank / unprogrammed). If a real pre-L PROM dump turns up, correct this
        /// constant - it is deliberately the single place the value is written.
        /// </remarks>
        public const ushort VersnPromSignatureNone = 0x0000;

        /// <summary>
        /// NLEGU byte value that tells GCPUNR to leave the number of legal users alone.
        /// </summary>
        /// <remarks>
        /// GCPUNR: "IF INF2 SHZ -10 &gt;&lt; 377 THEN A=:NLEGU FI" - 0377 octal = 255 means "do not set".
        /// </remarks>
        public const byte VersnPromLegalUsersSkip = 0xFF;

        /// <summary>
        /// Default back-wiring PROM image for a given CPU type.
        /// </summary>
        /// <remarks>
        /// ND-100 / ND-100/CE / ND-100/CX / ND-10 -- the HISTORICAL filler bytes are returned
        /// BYTE-FOR-BYTE (01 04 00 01 07 01 01 01 01 01 01 01 01 01 01 01). SINTRAN only calls GCPUNR
        /// on a 110/120 CPU ("CALLED ONLY IF 110/120 CPU", PH-P2-OPPSTART.NPL line 3538), so these
        /// machines are deliberately left completely unaffected by the identity work.
        ///
        /// ND-110 / ND-110/CX / ND-120/CX -- the identity fields filled in, but WITHOUT the GCPUNR
        /// signature in bytes 6-7 (<see cref="VersnPromSignatureNone"/>). Measured 2026-10-29 with the
        /// same exe on both generations, CPU ND120CX:
        ///  - SINTRAN K pack (BIGDISK0-K-100): with the signature the K start-up code stops at
        ///    "IOF; WAIT" before the banner (see VersnPromSignatureNone); without it the pack boots and
        ///    starts COSMOS.
        ///  - SINTRAN L pack (BIGDISK0-L2-100): with the signature the banner shows the PROM's 102/100;
        ///    without it GCPUNR exits at once (OPPSTART.NPL:3562) and the banner shows the pack's own
        ///    baked CPU NUMBER / CPU TYPE. It boots either way.
        /// So a blank signature boots every pack, and the user has to ask before the emulator overrides
        /// what the pack holds: ND100Machine.ApplyVersnIdentity forces the signature on as soon as
        /// cpu_number / system_type / legal_users is set (unless "sintran K" is set). Before this the
        /// signature was on by default, every K pack needed "Config sintran K" in its ini to boot on an
        /// ND-110/ND-120, and every node of a two-machine network reported CPU NUMBER 102.
        ///
        /// CHOSEN DEFAULTS for bytes 0-5 (these are CHOICES, not documentation - see the report). They
        /// are only read once a friendly key has armed the signature:
        ///  - SYSNO = 102. This is a REAL observed value: it is the SYSNO recorded for this SINTRAN
        ///    family in E:\Dev\Ronny\NDInsight\SINTRAN\SINTRAN Structures\SINTRAN-STRUCTURES.md
        ///    lines 2036-2039 ("SYSNO = 000146 octal = 102 decimal"). It is NOT the value any specific
        ///    physical PROM held - no PROM dump was available. SYSNO is FUNCTIONAL (COSMOS uses it to
        ///    decide local vs remote, MP-P2-1.NPL line 232) so it should be made distinct per machine
        ///    with the "cpu_number" config key when more than one node is emulated.
        ///  - HWINFO(2) system type = 100. This is one of the documented legal system-type codes
        ///    (100, 102, 500, 502, 5561, ... - PH-P2-OPPSTART.NPL line 3440) and means a plain
        ///    ND-100-family system with no ND-500/ND-5000 attached. The companion value 9883 recorded
        ///    next to SYSNO=102 in SINTRAN-STRUCTURES.md is deliberately NOT used as the default: it is
        ///    not in the documented list and would print "CPU TYPE: 9883". CHOICE, not documentation.
        ///  - NLEGU byte = 0377 octal (255) = "do not touch". Conservative: the number of licensed
        ///    users stays whatever the SINTRAN image says unless the user sets "legal_users".
        ///  - byte 5 = 0. SINTRAN never reads it. Filler.
        ///  - bytes 8-15 = 0. UNKNOWN meaning, SINTRAN never reads them. Filler; NOT sourced.
        /// </remarks>
        /// <param name="type">CPU type the default image is wanted for.</param>
        /// <returns>A new 16-byte back-wiring PROM image.</returns>
        public static byte[] DefaultInstallationNumber(CpuType type)
        {
            if (type == CpuType.ND110 || type == CpuType.ND110CX || type == CpuType.ND120CX)
            {
                return new byte[16]
                {
                    0x00, 0x66,   // bytes 0-1: SYSNO   = 102  -> banner "CPU NUMBER: 102"
                    0x00, 0x64,   // bytes 2-3: HWINFO(2) = 100 -> banner "CPU TYPE:   100"
                    0xFF, 0x00,   // byte 4: NLEGU = 0377 octal = leave alone. byte 5: unused filler.
                    // bytes 6-7: INF3 signature NOT present (VersnPromSignatureNone). GCPUNR then exits and
                    // SINTRAN L keeps the pack's own CPU NUMBER / CPU TYPE; SINTRAN K boots instead of
                    // stopping. ND100Machine.ApplyVersnIdentity writes 0x55 0xAA here when a friendly
                    // identity key is set.
                    (byte)(VersnPromSignatureNone >> 8), (byte)(VersnPromSignatureNone & 0xFF),
                    0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 // bytes 8-15: UNKNOWN, unread filler
                };
            }

            // ND-10 / ND-100 / ND-100/CE / ND-100/CX: GCPUNR is never called on these, so the historical
            // filler is preserved BYTE-FOR-BYTE. Index 15 is the documented placeholder that fixed the
            // old 15-entry out-of-range defect; it is NOT taken from any manual or EPROM dump.
            return new byte[16]
            {
                0x01, 0x04, 0x00, 0x01, 0x07, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01 // index 15 - documented placeholder, see above
            };
        }

        /// <summary>
        /// Microprogram (microcode) version reported by the VERSN instruction in the T register.
        /// </summary>
        /// <remarks>
        /// SINTRAN loads new microcode during boot, but the reported version must be at least octal 013
        /// (decimal 11) or the boot path rejects the CPU. Read from "control store" address 0100 for the
        /// new microcode to load.
        ///
        /// Only bits 0-14 come from here. Bit 15 is the CPU-TYPE identity bit and is applied by VERSN
        /// itself from <see cref="cpuType"/>: SET =&gt; ND-120, CLEAR =&gt; ND-110. Configuration can never
        /// override that bit.
        ///
        /// REVISION LETTER ENCODING (VERIFIED, see DefaultMicroprogramVersion): the revision letter is
        /// the plain alphabet position of the letter held in the LOW 8 BITS of the version.
        /// A=1 ... K=octal 013 ... L=octal 014. The alphabet is NOT compressed - "I" is not skipped.
        ///
        /// This field defaults per CPU type; see <see cref="DefaultMicroprogramVersion"/>.
        /// </remarks>
        public ushort VersnMicroprogramVersion = DefaultMicroprogramVersion(CpuType.ND110CX);

        /// <summary>
        /// Default microprogram version reported by VERSN for a given CPU type.
        /// </summary>
        /// <remarks>
        /// SOURCED DIRECTLY FROM THE MICROCODE. The VERSN microroutine's very first microword loads T
        /// from an ARG literal, and that literal IS the whole reported word:
        ///
        ///   ND-110 (RASK), ND110Compile\ND110Compile\uCode\ND-110-RASK.LISTING.TXT lines 107-109:
        ///     VERSN:    B,T                 ALUF,PASSD          ALUD,B
        ///               IDBS,ARG            T,NEXT              T,HOLD
        ///               13;
        ///     =&gt; T = octal 13 = 0x000B = revision "K".
        ///
        ///   ND-120 (DELILAH K), nd-120\Code\Microcode\ND-120-DELILAH-K.LISTING.txt lines 106-108:
        ///               100013;  % K-VERSION      =&gt; T = octal 100013 = 0x800B
        ///   ND-120 (DELILAH L), nd-120\Code\Microcode\ND-120-DELILAH-L.LISTING.txt lines 106-108:
        ///               100014;  % L-VERSION      =&gt; T = octal 100014 = 0x800C
        ///
        /// In every one of them the HIGH BYTE IS ZERO - octal 100000 is bit 15 (the ND-120 CPU-type bit),
        /// not a high-byte value. RetroCore used to report 0x0708 / 0x070C; that 0x07 high byte was never
        /// sourced from anything and is now GONE. The defaults returned here therefore are:
        ///
        ///   ND-120/CX -- 0x000C (revision "L"); VERSN ORs in bit 15 from the CPU type, so the guest sees
        ///                0x800C, which TPE prints as "100014B" - byte-identical to the DELILAH L literal.
        ///   everything else (ND-110/CX and older) -- 0x000B (revision "K"), the RASK literal, which TPE
        ///                prints as "13B".
        ///
        /// REVISION LETTER ENCODING (VERIFIED): plain alphabet position in the LOW 8 BITS,
        /// A=1 ... K=octal 013 ... L=octal 014, "I" NOT skipped. Corroborated by NDInsight
        /// SINTRAN\OS\25-ND120-MICROCODE-VERSION.md section 1 against the ND-120 EPROM dump
        /// (Code\Microcode\wcs_image.hex microword octal 020 = 7b80 0080 8006 800c, low 8 bits 0x0C = "L").
        ///
        /// SINTRAN FLOOR: the LOCOSTORE gate is "IF A &lt;&lt; 13 THEN ... NOTLOAD" (PH-P2-RESTART.NPL),
        /// i.e. LESS THAN octal 013 is rejected. octal 013 itself passes, so the ND-110 default sits
        /// exactly ON the boundary and must NOT enter the microcode-download loop.
        /// </remarks>
        /// <param name="type">CPU type the default is wanted for.</param>
        /// <returns>The default microprogram version word, WITHOUT the bit-15 CPU-type identity bit.</returns>
        public static ushort DefaultMicroprogramVersion(CpuType type)
        {
            // Low 8 bits = revision letter as alphabet position. octal 014 = 12 = "L".
            if (type == CpuType.ND120CX) return 0x000C;

            // ND-110 (and everything else): the RASK ARG literal, octal 13 = revision "K".
            return 0x000B;
        }

        // ------------------------------------------------------------------------------------------
        // VERSN A-REGISTER IDENTITY BIT-FIELDS
        //
        // The A register VERSN returns is NOT a flat "print version" number - it is a BIT-FIELD, and the
        // ND-120 microcode says so verbatim. ND-120-DELILAH-L.LISTING.txt lines 124-133 load ARG 40377
        // (= 0x40FF, i.e. bits 0-7 plus bit 14) and XOR it with the raw ALD-register read:
        //
        //   0126  000026          40377;
        //   0128  %CC INVERT BIT 0-3 (ALD), BIT 4-6 (PRINT RELEASE), BIT 7 (CX); BIT14 (PRINT NO)
        //   0129  %CC BIT7=1 => HIGH SPEED, BIT 15-13=101 => 3202
        //   0131  000027          B,A                 ALUF,XORDQ          ALUD,B
        //   0132  000027          IDBS,ALD                                T,JMP       T,HOLD
        //
        // So the value the GUEST sees (post-XOR) is laid out as:
        //
        //   bits 15-13  PRINT NUMBER  (3-bit code; 101 binary = 5 => board print 3202)
        //   bits 12-8   ECO LEVEL     (the five ECO straps 5..9 on the CPU board, NOT inverted)
        //   bit  7      CX            (1 => high speed / CX)
        //   bits 6-4    PRINT RELEASE (3-bit code; 100 binary = 4 => print release "D")
        //   bits 3-0    ALD           (the 4-bit ALD switch code)
        //
        // Hardware source for every field, ND-120 CPU board 3202, nd-120\Verilog\CPU-BOARD-3202\circuit\
        // IO_REG_41.v:
        //   :121      assign s_print_no[2:0] = 3'b011;      // PRINT RELEASE straps, "011 == 3202D"
        //   :126-130  s_strap_9..s_strap_5 = 0,0,1,0,1      // ECO straps; "Set to ECO 100-785"
        //   :198-219  CHIP_27A_STRAP  -> straps 9,8,7,6,5 land on IDB 8,9,10,11,12; IDB 13/14/15 = 1
        //   :222-240  CHIP_25A_ALD    -> {CX_n, print_no[2:0]} on IDB 7,6,5,4 and the ALD code on IDB 3-0
        // The Logisim board notes say the same thing in words (nd-120\Logisim\CPU-BOARD-3202\readme.md:59:
        // "ALD register has also STRAP 5-9 info in IDB11-IDB8 (For reading ECO level). IDB4-6 has
        // 'Print level', 0b100 for version D. IDB7 has info on CX, 0=Enabled").
        //
        // Note the double inversion: the RAW board bits are print_no=011 and CX_n, and the microcode XOR
        // flips bits 4-7, which is exactly why the POST-XOR release code is 100 (= 4 = "D") and why CX_n=0
        // (CX fitted) becomes bit 7 = 1 ("HIGH SPEED"). RetroCore models the POST-XOR word directly, so
        // these fields hold the values the guest sees - no inversion is applied here.
        //
        // ND-110: its own microcode (ND-110-RASK.LISTING.TXT lines 123-128) XORs with only octal 17, i.e.
        // it inverts the ALD nibble and passes bits 4-15 through from the ND-110 board's ALD register
        // untouched. The FIELD LAYOUT is the same (the same TPE program decodes both), but the ND-110 CPU
        // board's strap values are NOT in any source available here - see the defaults below.
        // ------------------------------------------------------------------------------------------

        /// <summary>
        /// PRINT NUMBER code reported by VERSN in A bits 15-13 (3 bits, 0-7).
        /// </summary>
        /// <remarks>
        /// The only code whose meaning is documented is 101 binary = 5 =&gt; CPU board print 3202
        /// (ND-120-DELILAH-L.LISTING.txt:129 "BIT 15-13=101 =&gt; 3202"). TPE INSTRUCTION prints "????"
        /// for a code it does not recognise.
        /// Set from the "print_number" machine-config key.
        /// </remarks>
        public byte VersnPrintNumber = DefaultPrintNumber(CpuType.ND110CX);

        /// <summary>
        /// ECO LEVEL straps reported by VERSN in A bits 12-8 (5 bits, 0-31).
        /// </summary>
        /// <remarks>
        /// Bit 8 = strap 9, bit 9 = strap 8, bit 10 = strap 7, bit 11 = strap 6, bit 12 = strap 5
        /// (IO_REG_41.v:126-130 and CHIP_27A_STRAP at IO_REG_41.v:198-219). A fitted strap pulls the line
        /// LOW, so a fitted strap reads 0. These bits are NOT inverted by the VERSN microcode.
        /// Set from the "eco_level" machine-config key.
        ///
        /// HOW TPE TURNS THESE FIVE BITS INTO A LETTER - MEASURED, NOT SOURCED. No listing of TPE's
        /// decode was found, so it was probed by booting the real TPE INSTRUCTION diagnostic once per
        /// value and reading the "ECO level............:" line it printed:
        ///   bit 12 (strap 5) CLEAR  -- values 0, 1, 2, 3, 4, 5, 8 all printed "B"
        ///   bit 12 (strap 5) SET    -- bits 11-8 index a DESCENDING letter list that SKIPS "I" and "O":
        ///                              T S R Q P N M L K J H G F E D C
        ///                              value 16 (bits 11-8 = 0)  -&gt; "T"
        ///                              value 20 (bits 11-8 = 4)  -&gt; "P"
        ///                              value 31 (bits 11-8 = 15) -&gt; "C"
        /// The three measured points fit that list exactly; the list itself is an INFERENCE from three
        /// samples, not a read of TPE's code. The stock ND-120 straps (20) therefore print "P".
        /// </remarks>
        public byte VersnEcoLevel = DefaultEcoLevel(CpuType.ND110CX);

        /// <summary>
        /// PRINT RELEASE code reported by VERSN in A bits 6-4 (3 bits, 0-7).
        /// </summary>
        /// <remarks>
        /// This is the POST-XOR code. 100 binary = 4 =&gt; print release "D" on the 3202 board
        /// (raw straps 011 at IO_REG_41.v:121, inverted by the ARG 40377 XOR; the Logisim board notes
        /// record the post-XOR form directly as "0b100 for version D").
        /// Set from the "print_release" machine-config key, which also accepts the letter form.
        /// </remarks>
        public byte VersnPrintRelease = DefaultPrintRelease(CpuType.ND110CX);

        /// <summary>
        /// CX / high-speed bit reported by VERSN in A bit 7.
        /// </summary>
        /// <remarks>
        /// 1 =&gt; CX fitted / high speed ("BIT7=1 =&gt; HIGH SPEED", ND-120-DELILAH-L.LISTING.txt:129).
        /// TPE INSTRUCTION prints it as "Cpu cycle............: Fast".
        /// Defaults to true for the CX CPU types.
        /// </remarks>
        public bool VersnCxHighSpeed = true;

        /// <summary>
        /// Legacy composite view of the VERSN A identity, i.e. A bits 15-4 as a single 12-bit number.
        /// </summary>
        /// <remarks>
        /// KEPT FOR COMPATIBILITY with the original "print_version" configuration key and with the
        /// original flat model, in which VERSN built A as (PrintVersion &lt;&lt; 4) | (ALD &amp; 0x0F).
        /// Reading and writing this property maps straight onto the four real bit-fields, so the old key
        /// still means exactly the same bits it always did - it just now has a documented interpretation.
        /// </remarks>
        public ushort VersnPrintVersion
        {
            get
            {
                return (ushort)(((VersnPrintNumber & 0x07) << 9)
                              | ((VersnEcoLevel & 0x1F) << 4)
                              | ((VersnCxHighSpeed ? 1 : 0) << 3)
                              | (VersnPrintRelease & 0x07));
            }
            set
            {
                VersnPrintNumber = (byte)((value >> 9) & 0x07);
                VersnEcoLevel = (byte)((value >> 4) & 0x1F);
                VersnCxHighSpeed = ((value >> 3) & 1) != 0;
                VersnPrintRelease = (byte)(value & 0x07);
            }
        }

        /// <summary>
        /// Default PRINT NUMBER code (A bits 15-13) for a CPU type.
        /// </summary>
        /// <remarks>
        /// ND-120/CX -- 5 (101 binary), the ONLY sourced code: ND-120-DELILAH-L.LISTING.txt:129 says
        /// "BIT 15-13=101 =&gt; 3202", and the 3202 board wires IDB15/14/13 to 1/1/1 with the microcode
        /// inverting bit 14 only (IO_REG_41.v:198-219 + ARG 40377), which yields exactly 101.
        ///
        /// SHIPPED DEFAULT ON EVERY CPU TYPE, INCLUDING THE ND-120 -- 4 (100 binary), the value
        /// RetroCore has always reported (it is what the old flat print_version 0x80C put in these
        /// bits). The ND-110's own code is UNKNOWN anyway - no ND-110 CPU-board schematic or strap
        /// listing is available here, and the ND-110 microcode does not comment its bits at all (it XORs
        /// with octal 17 only).
        ///
        /// ROOT-CAUSED AND FIXED 2026-07-20 (was: "do NOT improve this to 5"). Reporting print number 5
        /// USED to make the SINTRAN III image abort on the ND-120/CX with
        ///   "Mismatch  CPU / micro-code-segm"
        ///   "System malfunction. Sintran halt in ERRFATAL. L-reg: 035551"
        /// The abort was NOT a property of the disk image or the print number itself: it was an EMULATOR
        /// GAP. SINTRAN's LOCOSTORE (PH-P2-RESTART.NPL:035537-035551) compares the ND-120 microcode
        /// SEGMENT's version word (CONVER, segment offset octal 100 = octal 100013, bit 15 SET + rev 013)
        /// against the CPU control-store version it reads with TRA CS (X=octal 100, the "*150017" in the
        /// NPL). RetroCore's control-store read (Registers.ReadControlStore, offset 64) hard-coded octal
        /// 023 with NO bit 15, so on an ND-120 the segment claimed the ND-120 identity bit and the CPU did
        /// not -> LOCOSTORE line 035542 ("IF A BIT 17 AND D NBIT 17") declared a mismatch and halted in
        /// ERRFATAL (the L-reg 035551 in the message is the return address after that CALL ERRFATAL).
        /// FIX: ReadControlStore now sets bit 15 in MICVER for the ND-120, exactly as VERSN's T register
        /// already does, so CONVER and MICVER agree on bit 15 and LOCOSTORE proceeds. VERIFIED by real
        /// boot: ND-120/CX with print number 5 reaches "SINTRAN III RUNNING -" (banner CPU TYPE 100 /
        /// CPU NUMBER 102 unchanged), and TPE INSTRUCTION prints "Print number: 3202" / release "D".
        ///
        /// The ND-110's real print-number code is still UNKNOWN (no ND-110 CPU-board schematic here), so
        /// the ND-110 and older CPUs keep the historical 4; TPE prints "????" for them.
        /// </remarks>
        /// <param name="type">CPU type the default is wanted for.</param>
        /// <returns>The 3-bit print-number code.</returns>
        public static byte DefaultPrintNumber(CpuType type)
        {
            // ND-120/CX: 5 (101 binary) = the SOURCED board print 3202 (ND-120-DELILAH-L.LISTING.txt:129).
            // Now that the LOCOSTORE microcode-segment mismatch is fixed (see remarks) this is safe AND
            // correct - it is the real board identity, and it makes TPE print "3202" / "D".
            if (type == CpuType.ND120CX) return 5;

            // ND-110 and older: historical 4, real code UNKNOWN (see remarks).
            return 4;
        }

        /// <summary>
        /// Default ECO LEVEL strap field (A bits 12-8) for a CPU type.
        /// </summary>
        /// <remarks>
        /// ND-120/CX -- 20 decimal (10100 binary): straps 9,8,7,6,5 = 0,0,1,0,1 landing on IDB
        /// 8,9,10,11,12 (IO_REG_41.v:126-130, "Set to ECO 100-785. Strap on 6,8 and 9").
        ///
        /// ND-110 and older -- 0, the value RetroCore has always reported (the old flat print_version
        /// 0x80C left these bits clear). The ND-110's real ECO straps are UNKNOWN - no ND-110 board
        /// strap listing is available here - so the historical value is kept rather than borrowing the
        /// ND-120 board's. TPE prints "ECO level............: B" for it.
        /// Override with the "eco_level" config key.
        /// </remarks>
        /// <param name="type">CPU type the default is wanted for.</param>
        /// <returns>The 5-bit ECO strap field.</returns>
        public static byte DefaultEcoLevel(CpuType type)
        {
            // 10100 binary = straps 6, 8 and 9 fitted. SOURCED for the ND-120 (IO_REG_41.v:126-130).
            if (type == CpuType.ND120CX) return 20;

            // ND-110 and older: historical value, real straps UNKNOWN (see remarks).
            return 0;
        }

        /// <summary>
        /// Default PRINT RELEASE code (A bits 6-4) for a CPU type.
        /// </summary>
        /// <remarks>
        /// ND-120/CX -- 4 (100 binary) = print release "D", i.e. board 3202D
        /// (IO_REG_41.v:121 raw straps 011, inverted by the VERSN XOR).
        ///
        /// ND-110 and older -- also 4, which is what RetroCore has always reported (the old flat
        /// print_version 0x80C put 100 binary in these bits). The ND-110's real print-release code is
        /// UNKNOWN. Override with the "print_release" config key.
        /// </remarks>
        /// <param name="type">CPU type the default is wanted for.</param>
        /// <returns>The 3-bit print-release code.</returns>
        public static byte DefaultPrintRelease(CpuType type)
        {
            // 100 binary = release "D".
            return 4;
        }

        #endregion CPU identity (VERSN, opcode 140133)


        public CpuND100(ISystemBus systemBus, CpuType cputype = CpuType.ND100CX, MMSType mms = MMSType.MMS2, FPPType fpp = FPPType.FPP48) : base(systemBus)
        {
            // The base class here takes only the bus; the old one also took the registers.
            CpuRegisters = new Registers(cputype, mms, fpp);


            systemBus.SetEndian(Endian.BigEndian); // The ND100 uses Big Endian for WORD Read/Write
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal; // Set default numeric to Octal

            // Make sure the rest of the platform logic knows that this CPU uses 16 bits memory addressing for DATA
            this.DataMemoryWidth = DataMemoryWidth.Bit16;
            // 25, NOT 24. The ND-100 physical address is 24-bit WORD-addressed, but RetroCore's SystemBus
            // is BYTE-addressed and the CPU shifts word<<1 for every access, so the BYTE address space is
            // 25 bits (max byte address = 0xFFFFFF<<1 = 0x1FFFFFE). MemoryAddressBits drives the bus
            // address MASK (CpuBase -> SetAddressBusMask -> MachineMemory._addressMask, applied to BYTE
            // addresses in ReadMemoryW/WriteMemoryW). Setting it to 24 masked with 0xFFFFFF and dropped
            // byte-bit-24 (= word-bit-23), so any physical WORD address >= 0x800000 wrapped back into the
            // low 8 MB / installed RAM instead of going unmapped -> the direct EXAM/DEPO write "succeeded"
            // at the wrapped address rather than raising MOR, and TPE paging test 11 "PHYSICAL ADDRESS
            // generation" reported "different addresses generated" for 43777777B..43756000B. 25 bits masks
            // with 0x1FFFFFF, leaving the full 25-bit byte address intact so out-of-range highs reach
            // FindMemoryBank -> null -> MOR (with PES/PEA capturing the real 24-bit address).
            // In this repository the bus mask and the CPU's own mask are two values. The bus gets the 25
            // bits described above. The CPU's own mask is the width of the program counter, 16 bits.
            Bus.SetAddressBusMask(25);
            AddressMask = 0xFFFF;

            this.gdbArchitecture = "nd100";

            regs = (Registers)base.CpuRegisters;
            // The stop mode is on the CPU class here; the registers' ClearHalt reaches it through this.
            regs.ClearStopModeOnCpu = ClearStopMode;
            mmu = new Nd100Mmu(this, regs);
            cpuType = regs.cpuType;

            // The reported microprogram version is CPU-type dependent (ND-120 must report revision "L").
            // Done here, after cpuType is known, because a field initializer cannot see the constructor
            // argument. A machine-level "microcode_version" config value overwrites this afterwards.
            VersnMicroprogramVersion = DefaultMicroprogramVersion(cpuType);

            // Same story for the A-register identity bit-fields (print number / ECO level / print
            // release / CX). A machine-level config value overwrites these afterwards.
            VersnPrintNumber = DefaultPrintNumber(cpuType);
            VersnEcoLevel = DefaultEcoLevel(cpuType);
            VersnPrintRelease = DefaultPrintRelease(cpuType);
            // Bit 7 = "HIGH SPEED"; the CX variants are the fast ones. Non-CX types report slow.
            VersnCxHighSpeed = (cpuType == CpuType.ND110CX) || (cpuType == CpuType.ND120CX) || (cpuType == CpuType.ND100CX);

            // Same story for the back-wiring PROM image: ND-110/ND-120 get the identity fields with the
            // GCPUNR signature OFF (a K pack stops on it, an L pack keeps its own banner values without
            // it; the machine config arms it when an identity key is set), ND-100 and older keep the
            // historical filler.
            // The CONTENTS are copied rather than the reference reassigned, so anything that already
            // cached VersnInstallationNumber keeps seeing the live image.
            byte[] defaultProm = DefaultInstallationNumber(cpuType);
            for (int i = 0; i < 16; i++)
                VersnInstallationNumber[i] = defaultProm[i];
            mmsType = regs.mmsType;
            fppType = regs.fppType;

            //regs = new Registers(cpuType, mmsType, fppType);
            //base.AttachCpuRegisters(regs);

            instructions = new Instructions(this, regs, Bus);
            disassembler = new DisAssembler(this, regs, instructions);
            sintran = new SintranLayer(this, regs, Bus);  // SINTRAN Emulator layer

            // Set default layout to use Octal for debug/dissasm
            Numeric.currentNumericPresentation = NumericPresentation.Octal;

            // Initialize OpCom and external panels
            opcom = new OpCom(this);
            controlPanel = new ControlPanel(this);

            // Optional: Only if you want to process CPU terminal messages
            controlPanel.InitialiseCpuPanel();

            // Arm the opt-in OFT file-type watch (inert unless RETROCORE_ND100_OFTWATCH_ADDR is
            // set). See CpuND100.OftWatch.cs. Done last so regs is already assigned.
            Nd100OftWatchInit();
        }

#if WIDE_CPU_TRACE
        /// <summary>
        /// Include register groups 1..4 on the Opcodes trace line: Core (PC/FLAGS), Flags (C/Q/O/Z/K/TG/M/PTM),
        /// Main (A/D/T/L) and Index (X/B). Without this the base default (2) stops after the Flags group,
        /// so the working registers never show up in the trace.
        /// Compiled away when WIDE_CPU_TRACE is not defined - then the base default (2) gives the narrow,
        /// pre-existing trace line.
        /// </summary>
        protected int MaxTraceRegisterGroupOrder => 4;
#endif

        public Dictionary<uint, string> Disassemble(uint address, uint endAddress)
        {
            return disassembler.Disassemble(address, endAddress);
        }

        public DisassembleInfo? Disassemble(uint address)
        {
            DisassembleInfo di = new(address);

            var fi = FetchInstruction(address);

            di.AssemblyText = ((DisAssembler)disassembler)?.DissasmLine(fi, address, 2);

            return di;
        }
        public List<string> DumpOpCodes()
        {
            return instructions.DumpOpCodes();
        }




        // DIAG: last-executed ND-100 PC / PIL, for device-side tracing of which SINTRAN routine
        // drove an IOX access (used to locate driver routines at RUNTIME when carved octal
        // addresses do not map 1:1 to the running virtual addresses).
        public static ushort DiagCurrentPC;
        public static byte DiagCurrentPIL;

        // DIAG: the L register - the RETURN ADDRESS a JPL left behind, i.e. WHO CALLED the
        // routine currently executing. Exposed for the same reason as DiagCurrentPC, but it
        // answers a question the PC cannot: a write log stamped with the PC names the CALLEE,
        // and when the callee is a small shared helper called from a dozen places that is not
        // the routine anyone needs to find.
        //
        // Concretely (2026-08-29): the 5MPM write log showed an 82,000-iteration livelock whose
        // writes all came from GETC5PROC's two cache-defeating BSETs. GETC5PROC has NINE call
        // sites across three NPL modules, and picking one by proximity is the "adjacency is not
        // dispatch" error. L names it outright - and, unlike converting a listing address to a
        // linked one, it needs no per-module offset (which is +0o200 for MP-P2-N500 and +0o17
        // for CC-P2-N500 - getting that wrong lands on a different, equally plausible routine).
        public static ushort DiagCurrentL;

        // DIAG: X / B / A at the currently-executing instruction, for answering "WHERE DID THIS
        // BYTE COME FROM" rather than "who wrote it".
        //
        // WHY THE PC AND L ARE NOT ENOUGH [2026-09-22]. ENT0 (0o11302 in SINTRAN L07) writes the
        // ND-500 swapper descriptor record - including byte 0o24, whose per-psn value we are
        // chasing - but it is a BLOCK-COPY LOOP. It writes the byte without deciding it: the
        // value comes from whatever buffer it is copying FROM. The PC names the loop and L names
        // the loop's caller, and NEITHER can name the source buffer. On the ND-100 only B and X
        // can be address registers, so the copy source is in one of them.
        //
        // GATED, unlike the three above, because this is three extra stores in the instruction
        // loop and nothing reads them unless an instrument asked. Set DiagCaptureRegs true when
        // arming a watch that needs them; the fields stay 0 otherwise, and 0 must be read as
        // "not captured", NOT as "the register was zero".
        public static ushort DiagCurrentX;
        public static ushort DiagCurrentB;
        public static ushort DiagCurrentA;

        /// <summary>
        /// Gate for <see cref="DiagCurrentX"/>/<see cref="DiagCurrentB"/>/<see cref="DiagCurrentA"/>
        /// and <see cref="DiagPcRing"/>.
        /// False (default) leaves them 0 and costs one bool test per instruction.
        /// </summary>
        public static bool DiagCaptureRegs;

        // DIAG: a ring of the most recent PCs, for "HOW DID WE GET HERE".
        //
        // WHY [2026-09-23]. Chasing who fills SINTRAN's ND-500 swapper descriptors, the L
        // register looked like the answer - every one of 1064 descriptor writes carried
        // L = 0o34320. It is NOT the answer: an at-the-moment code capture proved the word at
        // 0o34317 is `STZ`, not the `JPL` that an L of 0o34320 would require, so ENT0 is entered
        // WITHOUT a JPL and L is left over from earlier work on level 0. A register that names
        // the last CALL cannot name a caller that did not call.
        //
        // A PC sequence can. This is a plain ring - no filtering, because the whole point is to
        // see the approach to a site, and a filter can only remove the step that explains it.
        // Gated with DiagCaptureRegs so a run that did not ask pays one bool test.
        // 8192, not a few hundred. MEASURED 2026-09-23: a 256-entry ring at the descriptor write
        // held 51 iterations of ENT0's own five-word loop and NOTHING ELSE - the approach, which
        // is the only part that names the caller, had already been pushed out. ENT0 fills a
        // 100-byte record a few bytes per pass, so the entry into it is hundreds of instructions
        // back. 8192 entries is 16 KB and covers the whole record fill with room for the caller.
        private const int DiagPcRingSize = 8192;
        public static readonly ushort[] DiagPcRing = new ushort[DiagPcRingSize];

        /// <summary>Total PCs pushed into <see cref="DiagPcRing"/>; the next slot is this % size.</summary>
        public static long DiagPcRingCount;

        // DIAG: ENTRY WATCH - "who fell INTO this address range, and from where".
        //
        // WHY A RING WAS THE WRONG SHAPE [2026-09-23]. Hunting ENT0's caller, a PC ring at the
        // descriptor write held ENT0's own five-word loop and nothing else: 256 entries = 51
        // iterations, and 8192 entries = 1637 iterations, still with no approach in sight. ENT0
        // copies a large block, so its entry is tens of thousands of instructions back and no
        // practical ring reaches it. The question is not "what were the last N PCs" - it is
        // "what was the PC the last time control ENTERED this routine", which is ONE number and
        // needs no ring at all.
        //
        // Records the PC we came FROM, plus L/X/B at that instant, each time the PC moves from
        // outside [Lo,Hi] to inside it. Costs one compare per instruction, behind DiagCaptureRegs.
        public static ushort DiagEntryWatchLo;
        public static ushort DiagEntryWatchHi;      // 0 = disabled

        /// <summary>One recorded entry into the watched range.</summary>
        public struct DiagEntry
        {
            public ushort FromPc;   // the PC control came from - the caller's call site
            public ushort ToPc;     // where it landed inside the range
            public ushort L, X, B;

            /// <summary>A at the entry. Sampled BEFORE the instruction at <see cref="ToPc"/> runs,
            /// so at a LOAD's own PC it is the value about to be overwritten - watch the NEXT PC to
            /// see what the load produced. See the when-does-the-instrument-sample note.</summary>
            public ushort A;

            /// <summary>
            /// D and T at the entry, sampled at the same moment as <see cref="A"/>.
            /// </summary>
            /// <remarks>
            /// The value a routine BRANCHED on often sits in D or T rather than A. The fork at
            /// ND-100 <c>0o134073</c>/<c>0o134075</c> tests D, and without D the row cannot say
            /// which way it went or why.
            /// </remarks>
            public ushort D, T;

            /// <summary>
            /// The interrupt level at the entry.
            /// </summary>
            /// <remarks>
            /// Every register in the row is the CURRENT level's copy, so a row whose L looks
            /// unrelated to its FromPc is explained if the level changed - each PIL has its own L.
            /// MEASURED 2026-09-24: entries into <c>0o71630</c> from <c>0o27451</c> and into
            /// <c>0o143056</c> from <c>0o44077</c> both reported an L equal to the landing address,
            /// which no JPL from those addresses could produce. The cause turned out to be a skip
            /// return, not a level change - which is why both fields are recorded.
            /// </remarks>
            public byte Pil;

            /// <summary>
            /// The level the PREVIOUS instruction ran at.
            /// </summary>
            /// <remarks>
            /// When this differs from <see cref="Pil"/> the transfer was an interrupt or a level
            /// switch, so <see cref="FromPc"/> is NOT a call site and must not be read as one.
            /// </remarks>
            public byte PrevPil;

            /// <summary>Contents of [B + DiagEntryFrameOffset] at the entry, or 0xFFFFFFFF when
            /// it could not be translated. 0 is a real value here; the sentinel is not.</summary>
            public uint FrameWord;

            /// <summary>The raw instruction word AT <see cref="ToPc"/>, read through the page table
            /// that is live at the entry, or 0xFFFFFFFF when it could not be translated.
            /// Only filled when <see cref="DiagEntryCaptureWord"/> is set.</summary>
            /// <remarks>
            /// WHY THIS EXISTS - MEASURED 2026-09-24. An end-of-run ND100_CODEDUMP of the same
            /// logical address translates through whatever page table happens to be current when
            /// the run ENDS, which is a different overlay from the one that was mapped when the
            /// watch fired. Dumping 0o134130 at end-of-run printed `JMP I 27` at 0o134137 where
            /// the carved listing has `LDA I ,B ,X -66` - and that disagreement says nothing about
            /// either reading, because the two are looking at different memory. The only honest
            /// way to read the instruction the watch actually saw is to read it AT the hit.
            /// </remarks>
            public uint Word;
            public long Instr;      // DiagTotalInstructions at the entry, to order them
        }

        private const int DiagEntryRingSize = 64;
        public static readonly DiagEntry[] DiagEntryRing = new DiagEntry[DiagEntryRingSize];

        // AND THE FIRST ONES, which a ring cannot keep - MEASURED 2026-09-23. The ring showed 64
        // entries into ENT0 all "from 0o40441", landing at ARBITRARY points inside the loop
        // (0o11302, 0o11303, 0o11304, ...) at regular ~50000-instruction intervals. Landing
        // mid-loop is a RESUME, not a call: that is a periodic interrupt returning to wherever
        // ENT0 had got to. The genuine entry - the one that says who started ENT0 - is the
        // FIRST, and 673 resumes had already pushed it out.
        //
        // So keep both ends. This is the exception to "rings, not first-N": the usual rule exists
        // because a first-N cap fills with startup noise and never reaches the failure, and that
        // is still true of the ring above. Here the two ends answer DIFFERENT questions - the
        // first says who called, the last says what kept interrupting - and dropping either one
        // loses an answer.
        private const int DiagEntryFirstSize = 16;
        public static readonly DiagEntry[] DiagEntryFirst = new DiagEntry[DiagEntryFirstSize];

        /// <summary>Total entries seen (may exceed the ring size).</summary>
        public static long DiagEntryCount;

        private static ushort _diagPrevPc;
        private static byte _diagPrevPil;

        /// <summary>
        /// Optional signed word offset from B whose CONTENTS are captured on each entry-watch
        /// hit (0 = off). Set it to -54 to read [B-0o66].
        /// </summary>
        /// <remarks>
        /// WHY: the value wanted is a FRAME LOCAL, and a frame local cannot be watched by its
        /// logical address - every level and every overlay has its own frame at that number, so
        /// a logical-address watch returns thousands of unrelated hits (measured: 5026 across
        /// many physical cells). Reading it AT the entry, through the CPU's own current mapping,
        /// is the only way to get the right one. Uses DiagTranslateDataSafe, which never throws
        /// and never faults the guest.
        ///
        /// **THIS PROBE CHANGES THE RUN. DO NOT TRUST A RESULT TAKEN WITH IT ARMED.**
        /// MEASURED 2026-09-24 on Nd500_NcA06_CompileA_UnderRealSintran_RealCpu_Capture, watching
        /// ND-100 PC 0o134140:
        ///   armed   -> the fixture FAILED, twice, at ~1m36s, having recorded 2 entries
        ///   not armed -> the fixture PASSED at ~2m23s, having recorded 9 entries
        /// Same watch, same pack, same build; the only difference is this offset. The likely
        /// mechanism is the one DiagTranslateDataSafe already warns about: a translate that
        /// SUCCEEDS has no side effect, but one that FAILS is not free - it leaves fault state
        /// behind that the guest's next real access inherits. The first hit in these runs did
        /// return "no translation", so a failing translate is on the path.
        ///
        /// Until this reads the page table without going through mapVirtualToPhysical, measure the
        /// CONSEQUENCE instead: watch the PC AFTER the load and read A. That needs no probe at all,
        /// and it is what refuted the null-pointer reading this probe had produced.
        /// </remarks>
        public static short DiagEntryFrameOffset;

        /// <summary>
        /// When set, each entry-watch hit also records the raw instruction word at the landing PC,
        /// read through the page table live AT THAT MOMENT. See <see cref="DiagEntry.Word"/> for
        /// why an end-of-run code dump cannot answer the same question.
        /// </summary>
        /// <remarks>
        /// The translate uses FETCH mode, the same mode the CPU is about to use for this very
        /// instruction, so it takes the path the access itself takes and cannot succeed where the
        /// real fetch would fail. It is wrapped in a try/catch and reports the sentinel rather than
        /// throwing, because a diagnostic must never disturb the run it is measuring.
        /// </remarks>
        public static bool DiagEntryCaptureWord;

        /// <summary>
        /// Only record entry-watch hits whose instruction count falls in [From, To]. 0/0 = record
        /// everything.
        /// </summary>
        /// <remarks>
        /// WHY: a logical address can be SHARED by several overlays, and the busy one drowns the
        /// one being asked about. MEASURED 2026-09-24: a watch on ND-100 `0o75532` took 1518 hits,
        /// all in frames `B=0o42463` and `B=0o31550`, and the ring had wrapped long before the one
        /// call at instruction ~95.86M that the question was actually about. The first-N half of
        /// the record filled at instruction ~4700. Neither end of the record could see the event,
        /// and an empty result there would have read as "it never happened" - see
        /// [[a-window-edge-is-not-the-runs-end]] and the count-the-attempt rule.
        /// With a window, the same watch keeps only the hits around the moment of interest.
        /// </remarks>
        public static long DiagEntryWatchFromInstr;
        public static long DiagEntryWatchToInstr;

        /// <summary>
        /// When non-zero, only record hits whose FromPc is exactly this. 0 = no source filter.
        /// </summary>
        /// <remarks>
        /// WHY: to name the live target of a call you must watch a range wide enough to contain an
        /// address you do not know yet, and a wide range takes a hit on every branch in the system.
        /// Pinning an instruction window does not help either, because the counts move between runs
        /// of this fixture - the same call landed at 95,372,935 in one run and 95,530,879 in
        /// another, so a window tight enough to isolate one call cannot be aimed in advance.
        /// Filtering on the SOURCE is exact and needs no timing: set the range wide, set this to the
        /// call instruction's address, and the single row that comes back is where control went.
        /// MEASURED 2026-09-24: this is how the target of `0o143054 JPL I 32` was named, after the
        /// carved literal pool said `0o75532` and the machine disagreed.
        /// </remarks>
        public static ushort DiagEntryWatchFromPc;

        /// <summary>
        /// When non-zero, record the next N executed PCs after each of the first
        /// <see cref="DiagEntryTraceSlots"/> entry-watch hits. 0 = off.
        /// </summary>
        /// <remarks>
        /// WHY: walking a routine one address per run costs a 2.5-minute fixture run per
        /// instruction, and the carved listing cannot stand in for it - MEASURED 2026-09-24, the
        /// straight-line path the file shows from `0o75532` to `0o75536` is NOT what executes in
        /// the `B=0o176200` frame, because `0o75536` never runs there at all. A short trace taken
        /// AT the hit follows the live control flow through whatever overlay is mapped, which is
        /// the only thing that can answer "what does this routine actually do here".
        /// The trace is PCs only: no translation, no memory read, nothing that could disturb the
        /// run the way the frame-word probe did.
        /// </remarks>
        /// <summary>
        /// When non-zero, only record hits whose B register equals this. 0 = no frame filter.
        /// </summary>
        /// <remarks>
        /// WHY: on this machine one logical address belongs to several overlays at once, and the
        /// busy ones swamp the one being asked about. A watch on `0o75604` took 1466 hits; the two
        /// in frame `B=0o176200` sat in the middle, where neither the first-16 record nor the
        /// 64-entry ring could reach them. A source filter does not help when the source runs in
        /// every overlay, and an instruction window cannot be aimed because this fixture's counts
        /// move ~500k between runs. B identifies the context directly, so filtering on it keeps the
        /// rows that belong to the routine under study and drops the rest before they can wrap the
        /// ring.
        /// </remarks>
        public static ushort DiagEntryWatchB;

        /// <summary>
        /// When non-zero, each traced hit also keeps the N PCs executed BEFORE it. 0 = off.
        /// </summary>
        /// <remarks>
        /// WHY: the forward trace answers "what does this code do next", but the question that
        /// keeps coming up is "how did control GET here" - and for a writer in resident SINTRAN,
        /// outside every carved listing we have, there is no file to read backwards from. The PC
        /// ring already holds the last 8192 PCs continuously; this just snapshots the tail of it at
        /// the moment of the hit, so no extra recording cost is added to the instruction loop.
        /// </remarks>
        public static int DiagEntryPreTraceLen;

        /// <summary>
        /// The PCs executed before each traced hit, oldest first.
        /// </summary>
        public static ushort[][] DiagEntryPreTrace;
        public static int[] DiagEntryPreTraceSteps;

        public static int DiagEntryTraceLen;

        /// <summary>
        /// How many separate hits get a trace.
        /// </summary>
        /// <remarks>
        /// The FIRST N hits, not a ring: a routine's first calls are the ones being asked about,
        /// and a ring would fill with later ones and roll those away.
        /// </remarks>
        public const int DiagEntryTraceSlots = 4;

        /// <summary>
        /// Traced PCs, indexed by slot then step.
        /// </summary>
        /// <remarks>
        /// Only the first <see cref="DiagEntryTraceUsed"/> slots are filled.
        /// </remarks>
        public static ushort[][] DiagEntryTrace;
        public static int[] DiagEntryTraceSteps;
        public static int DiagEntryTraceUsed;
        private static int _diagTraceSlot = -1;
        private static int _diagTraceLeft;

        /// <summary>The recorded entries in order, oldest first (at most the ring size).</summary>
        public static DiagEntry[] DiagEntries()
        {
            long total = DiagEntryCount;
            int n = total < DiagEntryRingSize ? (int)total : DiagEntryRingSize;
            DiagEntry[] outp = new DiagEntry[n];
            long first = total - n;
            for (int i = 0; i < n; i++)
                outp[i] = DiagEntryRing[(int)((first + i) % DiagEntryRingSize)];
            return outp;
        }

        /// <summary>
        /// The ring in order, oldest first - at most <see cref="DiagPcRingSize"/> entries, fewer
        /// if it has not filled yet. Returns a copy, so a caller can read it while the CPU runs.
        /// </summary>
        public static ushort[] DiagPcTrail()
        {
            long total = DiagPcRingCount;
            int n = total < DiagPcRingSize ? (int)total : DiagPcRingSize;
            ushort[] outp = new ushort[n];
            long first = total - n;
            for (int i = 0; i < n; i++)
                outp[i] = DiagPcRing[(int)((first + i) % DiagPcRingSize)];
            return outp;
        }

        // DIAG: total ND-100 instructions retired, as a STATIC so a component on the far side of the
        // bus can read it without holding a CPU handle - the same reason DiagCurrentPC above is one.
        // regs.TotalInstructionsExecuted is the per-CPU counter; this mirrors it for cross-component
        // diagnostics and is never used for control flow.
        //
        // WHY IT EXISTS [2026-09-04]: the ND-5000 octobus harness cannot tell "the program did not
        // finish" from "we stopped watching it", because every window in it is HOST wall-clock (see
        // Nd100SintranNd5000OctobusBootHarnessTests, the wall-clock timeout scaling note). A prior
        // measurement on the microword lane - ND100Machine.ND5000.cs, task #55, 2026-08-21 - recorded
        // SINTRAN spinning ~600M instructions in its own nd-500-mon poll loop for ONE command, with a
        // bare `status` costing 19 minutes. Stamping each ND-5000 monitor-call stop with this counter
        // turns "it stalled" into a number: how many instructions the ND-100 burned while the ND-5000
        // waited for an answer. Without it, "dead" and "slow" are the same observation.
        public static ulong DiagTotalInstructions;

        // DIAG: instruction-level trace, ENABLED AT A TRIGGER POINT (never from boot) by whatever
        // code knows the interesting moment has arrived - e.g. the ND-5000 station's CMRWC/DUCS
        // read-back service arms it right before the ND-500 monitor runs JRWCS's checksum verify.
        // Logs pre-execution PC + all general registers in OCTAL, which can be read directly against
        // the carved segment disassembly: the ND-500 monitor RUNS AT ITS LINK ADDRESSES, so PCs
        // grep 1:1 against e.g. 030-S3SM5.asm (JRWCS@045771, ABSRE@044613, ABSLD@044656).
        // This is what finally resolved the CS-load checksum gate on 2026-07-19: it showed the
        // read-back sum was already correct and the ADDEND was the stale word - something no amount
        // of indirect probing had managed to establish. Reach for this early, not last.
        // Bounded to DiagInstrTraceMax so it stops appending once the window is captured; when
        // DiagInstrTrace is false the cost is a single predictable branch per instruction.
        public static bool DiagInstrTrace;
        public static int DiagInstrTraceMax = 20000;
        public static readonly System.Collections.Generic.List<string> DiagInstrLog = new System.Collections.Generic.List<string>();

        // ── BOUNDED (PC, PIL)-TRIGGERED PATH TRACE (2026-09-06, B12) ──────────────────
        // DiagInstrTrace above must be switched on by code that already knows the interesting
        // moment has arrived. For B12 nothing outside the guest knows that moment: the question
        // is which way SINTRAN's level-12 ND-500 driver MCHANDEL (symbol-anchored 0xBE86) leaves
        // when the domain makes a MON 50B, and the only handle on it is the guest reaching that
        // address at PIL=12. So the trigger has to live inside the instruction loop.
        //
        // Why this exists at all: five runs were spent arming individual addresses derived by
        // adding the +0o200 link shift to NPL LISTING line numbers. NPL listing addresses are
        // STATEMENT-level and lines like FI/THEN emit no code, so a zero hit there means "my
        // address is not on an executed word", not "that branch was not taken" - a probe that
        // cannot distinguish those two is not an instrument. Reading the executed path directly
        // removes the guess: whatever the driver does, the rows say so.
        //
        // Once triggered the window follows the instruction stream REGARDLESS of level - an
        // interrupt to another level inside the window shows up in the PIL column instead of
        // being silently skipped, because "the trace jumped" and "the routine branched" must
        // not look alike.
        public static bool DiagPathTraceArmed;
        /// <summary>DIAGNOSTIC: 16-bit PC that opens a path-trace window (see the notes above).</summary>
        public static ushort DiagPathTracePc;
        /// <summary>DIAGNOSTIC: level the trigger must be taken at; -1 means any level.</summary>
        public static int DiagPathTracePil = -1;
        /// <summary>DIAGNOSTIC: instructions recorded per window.</summary>
        /// <summary>
        /// DIAGNOSTIC: when set, the path trace triggers on this PHYSICAL address instead of on
        /// <see cref="DiagPathTracePc"/>. -1 disables it and the logical trigger is used.
        /// </summary>
        /// <remarks>
        /// A logical PC on a background level is NOT a stable identity - the same logical word maps
        /// to a different physical word from moment to moment. MEASURED 2026-09-07: triggering on
        /// logical <c>0o34405</c> to catch one specific write produced 22,564 hits, all of unrelated
        /// code at <c>PA=0o1460405</c>, while the write being hunted happened at
        /// <c>PA=0o366406</c>. No amount of window budget finds the right one that way, because the
        /// trigger is not selecting on the thing that identifies the code.
        ///
        /// A physical address IS stable, so triggering on it selects exactly one instruction.
        /// </remarks>
        public static int DiagPathTracePa = -1;
        public static int DiagPathTraceLen = 400;
        /// <summary>DIAGNOSTIC: how many separate windows to record before the trigger goes quiet.</summary>
        public static int DiagPathTraceRuns = 3;
        /// <summary>DIAGNOSTIC: the recorded rows, windows separated by a marker line.</summary>
        public static readonly System.Collections.Generic.List<string> DiagPathTraceLog = new System.Collections.Generic.List<string>();
        /// <summary>DIAGNOSTIC: total trigger hits, including ones past <see cref="DiagPathTraceRuns"/>.</summary>
        public static long DiagPathTraceTriggerHits;
        private static int _diagPathTraceLeft;
        private static int _diagPathTraceRunsDone;

        // BACK TRACE RING - the instructions executed BEFORE each trigger.
        //
        // The forward window answers "what happens next"; this answers "how did control get here",
        // which is the question that costs the most when you lack it. Rows are kept as raw numbers
        // in parallel arrays and only formatted when a trigger fires, because these runs execute
        // hundreds of millions of instructions and formatting each one is not affordable.
        //
        // Zero-length (the default) means off, and then the ring costs one integer test per
        // instruction on top of the path trace's own arm check.
        private static int _diagBackLen;
        private static int _bkPos;
        private static int _bkFilled;
        private static ushort[] _bkPc = System.Array.Empty<ushort>();
        private static int[] _bkPa = System.Array.Empty<int>();
        private static ushort[] _bkOp = System.Array.Empty<ushort>();
        private static byte[] _bkPil = System.Array.Empty<byte>();
        private static ushort[] _bkL = System.Array.Empty<ushort>();
        private static ushort[] _bkA = System.Array.Empty<ushort>();
        private static ushort[] _bkD = System.Array.Empty<ushort>();
        private static ushort[] _bkT = System.Array.Empty<ushort>();
        private static ushort[] _bkX = System.Array.Empty<ushort>();
        private static ushort[] _bkB = System.Array.Empty<ushort>();

        /// <summary>
        /// Arm the bounded path trace at one address.
        /// </summary>
        /// <param name="pc">The 16-bit PC that opens a window.</param>
        /// <param name="pil">Interrupt level the trigger must be taken at, or -1 for any level.</param>
        /// <param name="len">Instructions to record per window.</param>
        /// <param name="runs">How many windows to record.</param>
        /// <param name="backLen">
        /// Instructions to keep BEFORE each trigger, or 0 for none.
        /// </param>
        public static void DiagPathTraceArm(ushort pc, int pil, int len, int runs, int backLen = 0)
        {
            DiagPathTracePc = pc;
            DiagPathTracePil = pil;
            DiagPathTraceLen = len;
            DiagPathTraceRuns = runs;
            DiagPathTraceLog.Clear();
            DiagPathTraceTriggerHits = 0;
            _diagPathTraceLeft = 0;
            _diagPathTraceRunsDone = 0;

            _diagBackLen = backLen < 0 ? 0 : backLen;
            _bkPos = 0;
            _bkFilled = 0;
            if (_diagBackLen > 0 && _bkPc.Length != _diagBackLen)
            {
                _bkPc = new ushort[_diagBackLen];
                _bkPa = new int[_diagBackLen];
                _bkOp = new ushort[_diagBackLen];
                _bkPil = new byte[_diagBackLen];
                _bkL = new ushort[_diagBackLen];
                _bkA = new ushort[_diagBackLen];
                _bkD = new ushort[_diagBackLen];
                _bkT = new ushort[_diagBackLen];
                _bkX = new ushort[_diagBackLen];
                _bkB = new ushort[_diagBackLen];
            }

            DiagPathTraceArmed = true;
        }

        /// <summary>
        /// Translate a logical PC to its PHYSICAL address for diagnostics, or -1 if it cannot be
        /// translated right now.
        /// </summary>
        /// <param name="pc">The logical PC to translate.</param>
        /// <returns>The physical address, or -1 when translation is not possible.</returns>
        /// <remarks>
        /// WHY THIS EXISTS (2026-09-07). A logical address on a BACKGROUND level cannot be named.
        /// Four separate artifacts were tried against the same PIL=1 addresses and all four failed:
        /// the L07 kallsyms (returns SYSTEM-mapping DATA symbols like SWADE/MSERC), the NPL sources
        /// (no module covers them), the carved segments S3CP/S3FS/S3ISYS (all start above them),
        /// and the disassembled ND-500 monitor program (different opcodes at the same addresses).
        /// Each attempt cost time and two of them produced confident wrong names.
        ///
        /// The reason is structural: background levels have their own page tables, so one logical
        /// word is different code from moment to moment (taxonomy #29/#30). The PHYSICAL address is
        /// stable and IS carve-able - it identifies the segment the bytes actually came from. So
        /// every trace row now carries it, and the naming problem stops recurring.
        ///
        /// Never throws and never faults the guest: a diagnostic that can disturb the run it is
        /// measuring is worse than no diagnostic.
        /// </remarks>
        public int DiagTranslatePcSafe(ushort pc)
        {
            try
            {
                return mapVirtualToPhysical(pc, AccessMode.READ_FETCH, PageTable.StandardPageTable);
            }
            catch
            {
                return -1;
            }
        }

        /// <summary>
        /// Translate a code address as a CHOSEN interrupt level would see it, or -1.
        /// </summary>
        /// <remarks>
        /// <para><b>Why this is needed and why it looks like it mutates state</b></para>
        /// <see cref="mapVirtualToPhysical"/> selects the page table with
        /// <c>regs.PCR[regs.PIL]</c> - the CURRENT level. Every level has its own table, so a
        /// logical code address only means something together with a level. A diagnostic that
        /// runs after the machine has stopped translates through whatever level happened to be
        /// current, and the result is not an error: it silently returns another level's physical
        /// cell, and the disassembly of it looks like code.
        ///
        /// MEASURED 2026-09-23: `ENT0` at `0o11302` translated correctly at end of run while
        /// `0o34320` - reached from `ENT0`'s caller at PIL 0 - did not, in the SAME dump. The
        /// giveaway was semantic: `L = 0o34320` requires a `JPL` at `0o34317`, and that word
        /// disassembles as `STZ`.
        ///
        /// So this borrows <c>regs.PIL</c> for the duration of one translation and restores it in
        /// a <c>finally</c>. That is safe ONLY because it is called when the CPU is not stepping -
        /// an end-of-run dump. Do NOT call it from inside the instruction loop or from another
        /// thread while the CPU runs; it would change which page table the CPU itself is using.
        /// </remarks>
        /// <param name="pc">The logical code address.</param>
        /// <param name="pil">The interrupt level whose page table should be used (0-15).</param>
        public int DiagTranslatePcAtLevelSafe(ushort pc, int pil)
        {
            if (pil < 0 || pil > 15)
                return -1;

            byte savedPil = (byte)regs.PIL;
            try
            {
                regs.PIL = (byte)pil;
                return mapVirtualToPhysical(pc, AccessMode.READ_FETCH, PageTable.StandardPageTable);
            }
            catch
            {
                return -1;
            }
            finally
            {
                regs.PIL = savedPil;
            }
        }

        /// <summary>
        /// Translate a DATA address to its physical address for diagnostics, or -1 if it cannot be
        /// translated right now.
        /// </summary>
        /// <param name="va">The logical data address to translate.</param>
        /// <returns>The physical address, or -1 when translation is not possible.</returns>
        /// <remarks>
        /// A watch that matches a LOGICAL address is matching a NAME, not a location: every
        /// interrupt level has its own page table, so one logical address is many different
        /// physical cells. MEASURED 2026-09-07: watching <c>0o176134</c> across all levels reported
        /// 4985 hits and produced the conclusion "this is busy shared memory" - a conclusion that
        /// cannot be drawn without knowing how many distinct cells those hits belong to.
        ///
        /// Uses <see cref="AccessMode.READ"/> deliberately: a diagnostic must never take the
        /// protection path of a WRITE and must never disturb the run it is measuring.
        /// </remarks>
        public int DiagTranslateDataSafe(uint va)
            => DiagTranslateDataSafe(va, PageTable.StandardPageTable);

        /// <summary>
        /// Same, through a caller-chosen page table. The logical write watch passes the table the
        /// WRITE itself uses: MEASURED 2026-09-09 (NC-A06, watching 144744B, an alternative-table
        /// buffer of the ND-500 monitor program) - translating it through the STANDARD table failed
        /// ("cellPA=?"), and the failed translate left fault state behind that the guest's real
        /// SBYT then inherited: SINTRAN reported "ERROR 14 AT 27256; OUTSIDE SEGMENT BOUNDS" and the
        /// run died at N500: run. A translate that succeeds has no side effect; one that fails is
        /// not free. Never translate a watched cell through a table the access does not use.
        /// </summary>
        public int DiagTranslateDataSafe(uint va, PageTable pt)
        {
            try
            {
                return mapVirtualToPhysical(va, AccessMode.READ, pt);
            }
            catch
            {
                return -1;
            }
        }

        /// <summary>Disarm the bounded path trace and drop its rows.</summary>
        public static void DiagPathTraceReset()
        {
            DiagPathTraceArmed = false;
            DiagPathTraceLog.Clear();
            DiagPathTraceTriggerHits = 0;
            _diagPathTraceLeft = 0;
            _diagPathTraceRunsDone = 0;
            _diagBackLen = 0;
            _bkPos = 0;
            _bkFilled = 0;
        }

        // XMSG monitor-RETURN capture (inert unless armed - zero cost when MonRetArmed is false). The
        // MON_200_XMSG_TRACE hook fires at monitor ENTRY and cannot see the XMSG RESULT registers (the
        // real XMSG runs in the guest and writes T=METYP / A=MAGNO / D=handle / X=NBYTES on return). Arming
        // this with the caller's return PC + PIL makes the CPU log those result registers the moment the
        // guest resumes at the return address - the only way to see what e.g. XFMST(0xE385) actually
        // returned (the DEF-NETWORK-CONN completion gate). Single-slot: XMSG calls of interest are serial.
        public static bool MonRetArmed;
        public static ushort MonRetPC;
        public static byte MonRetPIL;
        public static string MonRetLabel = "";

        // ── NARROW PC HIT COUNTER (2026-08-20, research item R1) ──────────────────────
        // Counts executions of a handful of named addresses, and records registers for
        // the first few hits of each. Purpose: answer "is this routine ever entered, and
        // which exit does it take" WITHOUT a full instruction trace - the SINTRAN boot
        // runs hundreds of millions of instructions and DiagInstrTrace would drown in it.
        //
        // The question it was added for: cpu-stat's MON 422B GSWSP never returns a stack
        // segment. The ND-500 System Monitor segment S3SM5 (load base 40000B) DOES hold a
        // worker for monitor call 0422 at 0134066B - read out of a correct ND-100
        // disassembly, see
        // E:\Dev\Ronny\ND500UC\docs\R1-R4-SETTLED-GSWSP-IS-IMPLEMENTED-2026-08-20.md.
        // Two candidates remain: the hand-off never reaches the worker, or it reaches it
        // and takes the error exit. Counting entry (0134066B) against the error path
        // (0134077B, the `SAA 2` behind the `SAT 31` limit test) and the dispatch
        // (0134121B) separates them in one boot.
        //
        // Cost when disarmed: one predictable branch per instruction, same as
        // DiagInstrTrace. When armed: a linear scan of at most DiagPcWatchCount ushorts,
        // which is why the list is deliberately tiny. No dictionary - a hash lookup per
        // instruction would be far too expensive on this path.
        //
        // CAUTION when reading results: this matches the 16-bit PC only. The same PC in a
        // different page table or on a different level counts as a hit, so the recorded
        // PIL and registers are what tell you whether it was the routine you meant.
        public static bool DiagPcWatchArmed;
        // 32, raised from 12 on 2026-09-05 (was 8 before that). The runs this feeds cost ~50
        // minutes each, and at 12 slots the probe SETS queued one run apiece: the B12 SACLE set
        // alone is 8 addresses, and the A0 lane-diff set (N500TMR's two exits plus the answered
        // wake path) could not ride the same run. 32 lets every armed question share one run.
        // The cost is at most 32 ushort compares per instruction WHILE ARMED (nothing when
        // disarmed) - still a linear scan, still no dictionary, same shape the note above accepts.
        public static readonly ushort[] DiagPcWatchList = new ushort[32];
        public static readonly string[] DiagPcWatchName = new string[32];
        public static readonly long[] DiagPcWatchHits = new long[32];
        // Per-slot "count but do not log registers". A high-frequency address (a periodic timer
        // check fires thousands of times per run) otherwise fills DiagPcWatchLog to its cap with
        // its own rows and starves the rare hits the log exists for - the exact failure the
        // 5ACTSWAPPER note below records for PIL noise, reintroduced by slot mixing.
        public static readonly bool[] DiagPcWatchCountOnly = new bool[32];
        public static int DiagPcWatchCount;
        public static int DiagPcWatchLogMax = 60;
        public static readonly System.Collections.Generic.List<string> DiagPcWatchLog = new System.Collections.Generic.List<string>();

        /// <summary>
        /// Only count and log hits taken at this interrupt level. -1 (the default) means any level.
        /// </summary>
        /// <remarks>
        /// <para><b>Why this is not optional in practice</b></para>
        /// The watch matches the 16-bit PC ONLY, so unrelated code at the same address on another
        /// level is counted as a hit. MEASURED 2026-08-29, arming the four call sites of SINTRAN's
        /// 5ACTSWAPPER on the octobus lane:
        ///  - 0o145112 reported 232 hits, and every one of the 59 that reached the log was PIL=1
        ///    with A counting up 0o210, 0o211, 0o212 - a loop on level 1, not the level-12 routine.
        ///  - the 60-entry log filled ENTIRELY with that noise, so the one interesting hit that did
        ///    land on PIL=12 was the only real sample recorded.
        /// The counts were not merely padded, they were unreadable: a caller showed 17 hits while
        /// the routine it calls showed 0, which cannot both be true and gives no way to tell which
        /// number is the wrong one. Setting this to the level the routine actually runs on removes
        /// the ambiguity at the point of measurement rather than after it.
        /// <para><b>Level 12 is the ND-500 driver level</b></para>
        /// For anything in MP-P2-N500.NPL - SWMESS, SWPDECODER, TRAPDECODER, 5ACTSWAPPER - that is
        /// the level to filter on.
        /// </remarks>
        public static int DiagPcWatchPil = -1;

        /// <summary>
        /// Arm one address in the narrow PC hit counter. Call once per address before the run;
        /// throws past the fixed capacity (32 slots).
        /// </summary>
        /// <remarks>
        /// The overflow used to be a silent return, which is the exact instrument failure this
        /// project keeps cataloguing: a probe that was dropped at arm time reports the same zero
        /// as a probe that was armed and never matched. A run costs ~50 minutes; failing loudly
        /// at arm time costs nothing.
        /// </remarks>
        /// <param name="pc">The 16-bit PC to count.</param>
        /// <param name="name">Label printed beside the address in reports.</param>
        /// <param name="countOnly">
        /// When true the slot counts hits but writes no register rows into the shared log - for
        /// high-frequency addresses (periodic timers) that would otherwise fill the log cap and
        /// starve the rare hits other slots exist to record.
        /// </param>
        /// <exception cref="System.InvalidOperationException">
        /// Thrown when all slots are already armed - raise the array size rather than letting the
        /// probe silently not exist.
        /// </exception>
        public static void DiagPcWatchAdd(ushort pc, string name, bool countOnly = false)
        {
            if (DiagPcWatchCount >= DiagPcWatchList.Length)
                throw new System.InvalidOperationException(
                    $"DiagPcWatchAdd: all {DiagPcWatchList.Length} slots armed; '{name}' would be silently dropped. Widen DiagPcWatchList.");
            DiagPcWatchList[DiagPcWatchCount] = pc;
            DiagPcWatchName[DiagPcWatchCount] = name;
            DiagPcWatchHits[DiagPcWatchCount] = 0;
            DiagPcWatchCountOnly[DiagPcWatchCount] = countOnly;
            DiagPcWatchCount++;
            DiagPcWatchArmed = true;
        }

        /// <summary>
        /// DIAGNOSTIC: physical WORD address watched for writes by <see cref="WritePhysicalMemory"/>.
        /// 0xFFFFFFFF (the default) disarms the watch. Unlike <c>RAM.WatchWriteAtMachineAddress</c>
        /// (which records a C# stack), this records the GUEST PC and PIL - the identity of the
        /// SINTRAN routine doing the store, which is the question the RAM-object watch cannot
        /// answer (its stacks all read ExecuteDecodedInstruction and name nothing).
        /// </summary>
        /// <remarks>
        /// Built 2026-09-06 to name the initializer of the octobus driver's FOMD variable
        /// (resident cell 0o7343, kallsyms <c>0xEE3 T FOMD</c>): CONOMD hands out the first free
        /// OMDENT entry scanning from FOMD, our boots see FOMD=3 (hence 5OMDNO=3, the A0 wait),
        /// and the loaded-image cell holds garbage - so FOMD is written at runtime by code this
        /// watch exists to identify. Cost while armed: one compare per physical write.
        /// </remarks>
        /// <summary>
        /// DIAGNOSTIC: LOGICAL address to watch for writes, or <c>0xFFFFFFFF</c> when disarmed.
        /// </summary>
        /// <remarks>
        /// The sibling <see cref="DiagMemWatchAddr"/> watches a PHYSICAL word, which cannot name a
        /// cell that only exists as a logical address on one interrupt level - background levels
        /// use their own page tables, so the same logical word maps elsewhere from moment to
        /// moment. Checked in <c>WriteVirtualMemory</c> BEFORE translation.
        /// </remarks>
        /// <summary>
        /// DIAGNOSTIC: per-number census of the ND-100's OWN monitor calls, indexed by MON number.
        /// </summary>
        /// <remarks>
        /// Distinguishes "the call never reached the ND-100" from "it reached it and failed" - two
        /// situations that are indistinguishable from the ND-500 side, because the ND-500 MON log
        /// only records what the ND-500 asked for, never what the ND-100 did about it.
        /// </remarks>
        public static readonly long[] DiagNd100MonCounts = new long[512];

        /// <summary>
        /// DIAGNOSTIC: log a detail row for every execution of THIS ND-100 monitor call, or -1 for none.
        /// </summary>
        /// <remarks>
        /// The census counts; it does not identify. Nine executions of one call prove the mechanism
        /// exists, NOT that a particular caller used it - and treating a count as an identification
        /// is the error that cost six runs earlier on the wrong physical cell. These rows carry the
        /// PC, level and parameter registers so one execution can be told from another.
        /// </remarks>
        public static int DiagNd100MonDetailNumber = -1;
        /// <summary>
        /// DIAGNOSTIC: log every LBYT executed at this PC (octal in ND100_WATCH_LBYT_PC, -1 = off):
        /// T, X, the word fetched through the alternative page table and the byte delivered.
        /// Built for SINTRAN's UECOM shared body (050754B), whose LBYT loop reads the caller's
        /// command string as T + X/2 - the one place that decides whether NC-A06's
        /// "CAT-CAT5-B'" reaches the command decoder or an empty string does. [2026-09-09]
        /// </summary>
        public static int DiagWatchLbytPc = ParseOctalEnv("ND100_WATCH_LBYT_PC");
        public static readonly System.Collections.Generic.List<string> DiagLbytLog = new System.Collections.Generic.List<string>();
        public const int DiagLbytMax = 400;
        private static int ParseOctalEnv(string name)
        {
            string v = System.Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrWhiteSpace(v)) return -1;
            try { return System.Convert.ToInt32(v.Trim(), 8); } catch { return -1; }
        }
        /// <summary>DIAGNOSTIC: detail rows for <see cref="DiagNd100MonDetailNumber"/>.</summary>
        public static readonly System.Collections.Generic.List<string> DiagNd100MonDetailLog = new System.Collections.Generic.List<string>();
        /// <summary>DIAGNOSTIC: row cap for <see cref="DiagNd100MonDetailLog"/>.</summary>
        public static int DiagNd100MonDetailMax = 60;

        /// <summary>DIAGNOSTIC: LOGICAL address to watch for READS, or <c>0xFFFFFFFF</c> when disarmed.</summary>
        /// <remarks>
        /// The write watch answers "who wrote this"; this answers "what did the reader GET, and
        /// from which physical cell". Both are needed because a logical address is not one
        /// location - measured 2026-09-07, one logical address resolved to four distinct physical
        /// cells in a single run. Checked in <c>ReadVirtualMemory</c> AFTER translation so the
        /// physical cell and the value are the ones actually delivered.
        /// </remarks>
        public static uint DiagLogReadAddr = 0xFFFFFFFF;
        /// <summary>DIAGNOSTIC: level the read must occur at for <see cref="DiagLogReadAddr"/>, or -1 for any.</summary>
        public static int DiagLogReadPil = -1;
        /// <summary>DIAGNOSTIC: rows for <see cref="DiagLogReadAddr"/> hits.</summary>
        public static readonly System.Collections.Generic.List<string> DiagLogReadLog = new System.Collections.Generic.List<string>();
        /// <summary>DIAGNOSTIC: row cap for <see cref="DiagLogReadLog"/>.</summary>
        public static int DiagLogReadMax = 200;
        /// <summary>DIAGNOSTIC: total read hits on <see cref="DiagLogReadAddr"/>, including rows past the cap.</summary>
        public static long DiagLogReadHits;

        public static uint DiagLogWatchAddr = 0xFFFFFFFF;
        /// <summary>
        /// DIAGNOSTIC: a SECOND logical address for the same watch (rows share the log). NC-A06's
        /// UECOM needs the kernel's copy destination (144744B) and its source (166056B, the ND-500
        /// monitor program's string) in ONE run, so the order of "copy" and "blank" is visible.
        /// [2026-09-09]
        /// </summary>
        public static uint DiagLogWatchAddr2 = 0xFFFFFFFF;
        /// <summary>DIAGNOSTIC: level the write must occur at for <see cref="DiagLogWatchAddr"/>, or -1 for any.</summary>
        public static int DiagLogWatchPil = -1;
        /// <summary>DIAGNOSTIC: rows for <see cref="DiagLogWatchAddr"/> hits (PC, PIL, value).</summary>
        public static readonly System.Collections.Generic.List<string> DiagLogWatchLog = new System.Collections.Generic.List<string>();
        /// <summary>DIAGNOSTIC: row cap for <see cref="DiagLogWatchLog"/>.</summary>
        public static int DiagLogWatchMax = 200;
        /// <summary>
        /// DIAGNOSTIC: only record a write whose NEW VALUE matches - -1 records every write,
        /// -2 records only NON-ZERO writes, and any other value records only that exact word.
        ///
        /// WHY THIS EXISTS (2026-09-21). The row cap above is a FIRST-N cap, not a ring: once
        /// 200 rows are in, every later write is counted in <see cref="DiagLogWatchHits"/> and
        /// then dropped. Watching logical 0o177104 for the segment STATE hit 5151 writes and
        /// kept the first 200 - all of them zero-fills from the boot clear at PIL 0. The write
        /// the run was mounted to catch was never recorded, and grepping the output for the
        /// value returned nothing, which reads exactly like "the system never writes it".
        ///
        /// A value filter fixes that at the source rather than by raising the cap: the question
        /// is almost always "who writes something INTERESTING here", and the zero-fills are the
        /// noise. Filtering before the budget is spent keeps the cap honest.
        /// </summary>
        public static int DiagLogWatchValue = -1;
        /// <summary>DIAGNOSTIC: total write hits on <see cref="DiagLogWatchAddr"/>, including rows past the cap.</summary>
        public static long DiagLogWatchHits;

        /// <summary>
        /// DIAGNOSTIC: record every write of this 16-bit value to ANY address, or -1 to disarm.
        /// Armed by ND100_VALFIND=&lt;octal&gt;. See the use site in CpuND100.MMS.cs for why a
        /// value-first search exists alongside the address watches.
        /// </summary>
        public static int DiagValFindValue = -1;
        /// <summary>DIAGNOSTIC: rows for <see cref="DiagValFindValue"/> hits (address, PC, PIL, registers).</summary>
        public static readonly System.Collections.Generic.List<string> DiagValFindLog = new System.Collections.Generic.List<string>();
        /// <summary>DIAGNOSTIC: row cap for <see cref="DiagValFindLog"/>. First-N, so compare it against Hits.</summary>
        public static int DiagValFindMax = 400;
        /// <summary>DIAGNOSTIC: total writes of the value, including rows past the cap.</summary>
        public static long DiagValFindHits;

        public static uint DiagMemWatchAddr = 0xFFFFFFFF;
        /// <summary>DIAGNOSTIC: rows for <see cref="DiagMemWatchAddr"/> hits (PC, PIL, old/new value), capped at <see cref="DiagMemWatchMax"/>.</summary>
        public static readonly System.Collections.Generic.List<string> DiagMemWatchLog = new System.Collections.Generic.List<string>();
        /// <summary>DIAGNOSTIC: row cap for <see cref="DiagMemWatchLog"/>; hits past the cap are counted in <see cref="DiagMemWatchHits"/> only.</summary>
        public static int DiagMemWatchMax = 64;
        /// <summary>DIAGNOSTIC: total write hits on <see cref="DiagMemWatchAddr"/>, including rows past the log cap.</summary>
        public static long DiagMemWatchHits;

        /// <summary>Clear the PC hit counter and disarm it.</summary>
        public static void DiagPcWatchReset()
        {
            DiagPcWatchArmed = false;
            DiagPcWatchCount = 0;
            DiagPcWatchPil = -1;
            DiagPcWatchLog.Clear();
            for (int i = 0; i < DiagPcWatchHits.Length; i++)
            {
                DiagPcWatchHits[i] = 0;
                DiagPcWatchCountOnly[i] = false;
            }
        }

        protected uint ExecuteOneClockCycleImpl(bool IsStepping)
        {
            uint orgPC = regs.PC;

            // DETERMINISTIC IDLE FAST-FORWARD (task #55; opt-in via IdleSkipEnabled, default OFF so no
            // other test or the production/wall-clock path is affected). SINTRAN's level-0 idle loop
            // (ENT0 @011302o: COPY ST DX / JNC / RINC / COPY ADC / JMP *-4) is a register busy-poll
            // with NO WAIT - it exits only when an interrupt raises a higher level. The emulator
            // otherwise burns ~10150 instrs per 20ms RTC tick spinning there, so RTC-timed monitor
            // waits cost tens of millions of ND-100 instrs. Level 0 is the idle level (SINTRAN runs
            // no productive work there), so while on level 0 with NO higher ENABLED interrupt pending,
            // fire the RTC's next pulse DIRECTLY (via the wired callback) instead of executing idle
            // instructions - the pending level-13 interrupt is then taken normally below. Measured:
            // "status" ~18min -> ~185s, memory-config/load-swapper -> seconds. (Waits NOT driven by
            // the RTC - e.g. @nd-500 - are unaffected; the callback still fires but that phase's wake
            // is a different source, so it neither speeds up nor breaks.)
            if (IdleSkipEnabled && !IsStepping && regs.IONI && regs.PIL == 0
                && regs.runState == Registers.STATE.RUN
                && ((regs.PID & regs.PIE) >> 1) == 0)
            {
                IdleSkipEntries++;
                if (OnIdleFastForward != null && OnIdleFastForward())
                    IdleSkipPulses++;
                // fall through: the now-pending higher-level interrupt is taken normally below
            }


            if (IsStepping)
            {
                // Force RUN state when debugger is stepping, regardless of current state
                // This allows stepping through code even when CPU is in OPCOM, STOP, or HALT
                if (regs.runState != Registers.STATE.RUN)
                {
                    regs.runState = Registers.STATE.RUN;
                }
            }

            if ((regs.runState == Registers.STATE.OPCOM) || (regs.runState == Registers.STATE.STOP))
            {
                opcom.TickOpcom();
            }
            else
            {
                TickCpu();
            }


            // Clock all IO devices   
            // (Not from here in this repository: the machine's run loop advances the device
            // scheduler, which gives the cards their time. The CPU raises no clock event.)

            return regs.PC;
        }
        /// <summary>
        /// Stop the cpu by setting state to HALT
        /// </summary>
        public void StopCpu()
        {
            regs.runState = Registers.STATE.HALT;
        }

        /// <summary>
        /// Execute one CPU clock cycle for use by OpCom (single step, breakpoint run).
        /// This bypasses the OPCOM/STOP state check in ExecuteOneClockCycleImpl and
        /// directly executes one microcycle of the CPU instruction pipeline.
        /// </summary>
        internal void TickCpuOneCycle()
        {
            TickCpu();
        }

        /// <summary>
        /// Tick the CPU one clock cycle
        ///
        /// Will catch the CPUException if thrown from the TickCpuUnsafe() and handle it
        /// </summary>
        private void TickCpu()
        {
            try
            {

                TickCpuUnsafe();
            }
            catch (CPUException cpuEx)
            {
                if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    Logger.Log($"[{regs.PIL}] CPU Exception : VECTOR:{Numeric.Num2Str(cpuEx.VectorAddress)}  ADR:{Numeric.Num2Str(cpuEx.MemoryAddress)} {cpuEx.Description} @PC:{Numeric.Num2Str(regs.PC)} Src: {cpuEx.SourceDescription}", Logger.LogLevel.CPU);

#if _PARANOID_
				// To make it 100% sure that P/PC register is correct after we have an exception
				if (regs.decodedOpCode != null) // Might be NULL if we fail at decoding the opcode (ie invalid opcode)
				{					
					regs.PC = (ushort)regs.decodedOpCode.StartAddress; // Set PC to point to memory address where the instruction was before the exception

					if ((regs.PGS & 1 << 15) == 0)
					{
						// PGS:
						//
						// if bit 15 is a one, the page fault or protection violation occurred during the fetch of an instruction.
						// In this case, the P register has not been incremented and the instruction causing the violation(and the restart point)
						//
						// If bit 15 is zero, the page fault or protection violation occurred during the data cycles of an instruction.
						// In this case, the P register points to the instruction after the instruction causing the internal hardware status interrupt.
						// When the cause of the internal hardware status interrupt has been removed, the restart point will be found by subtracting one from the P register.

						// Emulator: In this case we need to move the P register to after the StartAddress
						regs.PC++;
					}
				}
#endif // _PARANOID_
            }
            catch (Exception ex)
            {
                // Unexpected... end life
                Logger.Dbg($"Unexpected ND100 CPU exception: {ex.ToString()}", Logger.LogLevel.Error);
                throw; // Throw and die
            }
        }

        /// <summary>
        /// Tick one clock cycle in the CPU
        /// 
        /// It will throw an CPUException if the memory management stops the instruction
        /// </summary>
        private void TickCpuUnsafe()
        {

            // Wait until All cycles has been executed before new OpCode can be read (reason: to be cycle excact)
            if (regs.Cycles == 0)
            {
                #region Check for special CPU conditions

                if (regs.runState == Registers.STATE.HALT)
                {
                    EnterStopMode(StopMode.CRASHED, ""); //should exit out of CPU loop and end back in debugger
                    return;
                }

                // Check if some interrupt (or other instructions) has triggered a need for Level switch
                CheckForLevelSwitch();
                #endregion Check for special CPU conditions


                uint CurrentAddressPC = regs.PC;
                // DIAG: expose the currently-executing PC/PIL so a device (e.g. the SCSI
                // controller) can log which SINTRAN routine is driving an IOX register access.
                DiagCurrentPC = (ushort)regs.PC;
                DiagCurrentPIL = (byte)regs.PIL;
                DiagCurrentL = regs.L_Current;
                // Only when an instrument asked - see the declaration for why these are gated
                // and the three above are not.
                if (DiagCaptureRegs)
                {
                    DiagCurrentX = regs.X_Current;
                    DiagCurrentB = regs.B_Current;
                    DiagCurrentA = regs.A_Current;
                    long slot = DiagPcRingCount++;
                    DiagPcRing[(int)(slot % DiagPcRingSize)] = (ushort)regs.PC;

                    if (DiagEntryWatchHi != 0)
                    {
                        ushort pcNow = (ushort)regs.PC;

                        // An in-flight trace records THIS pc before anything else looks at it, so
                        // the trace starts with the instruction after the matched transfer.
                        if (_diagTraceLeft > 0 && _diagTraceSlot >= 0)
                        {
                            ushort[] traceSlot = DiagEntryTrace[_diagTraceSlot];
                            traceSlot[DiagEntryTraceSteps[_diagTraceSlot]++] = pcNow;
                            _diagTraceLeft--;
                        }
                        bool inNow = pcNow >= DiagEntryWatchLo && pcNow <= DiagEntryWatchHi;
                        bool inPrev = _diagPrevPc >= DiagEntryWatchLo && _diagPrevPc <= DiagEntryWatchHi;
                        // The instruction window, when one was asked for. Applied BEFORE the
                        // counter so DiagEntryCount reports hits IN the window, not in the run.
                        bool inWindow = DiagEntryWatchToInstr == 0
                            || ((long)DiagTotalInstructions >= DiagEntryWatchFromInstr
                                && (long)DiagTotalInstructions <= DiagEntryWatchToInstr);
                        // The source filter, when one was asked for - see DiagEntryWatchFromPc.
                        bool fromWanted = DiagEntryWatchFromPc == 0
                            || _diagPrevPc == DiagEntryWatchFromPc;
                        // A SOURCE FILTER REPLACES THE "came from outside the range" TEST.
                        // Without this, a range wide enough to contain an unknown target also
                        // contains the source, inPrev is true, and EVERY hit is discarded -
                        // measured 2026-09-24 as "0 entries", which reads exactly like "the call
                        // never happened". When DiagEntryWatchFromPc is set the question is
                        // "where did control go from THIS instruction", and entering from inside
                        // the range is the normal answer, not a reason to drop the row.
                        bool transitionWanted = DiagEntryWatchFromPc != 0 ? fromWanted : !inPrev;
                        bool frameWanted = DiagEntryWatchB == 0 || regs.B_Current == DiagEntryWatchB;
                        if (inNow && transitionWanted && inWindow && frameWanted)
                        {
                            long eslot = DiagEntryCount++;
                            ref DiagEntry e = ref DiagEntryRing[(int)(eslot % DiagEntryRingSize)];
                            e.FromPc = _diagPrevPc;
                            e.ToPc = pcNow;
                            e.L = regs.L_Current;
                            e.X = regs.X_Current;
                            e.B = regs.B_Current;
                            e.A = regs.A_Current;
                            e.D = regs.D_Current;
                            e.T = regs.T_Current;
                            e.Pil = (byte)regs.PIL;
                            e.PrevPil = _diagPrevPil;
                            e.Instr = (long)DiagTotalInstructions;
                            if (DiagEntryFrameOffset != 0)
                            {
                                uint fa = (uint)((regs.B_Current + DiagEntryFrameOffset) & 0xFFFF);
                                int fp = DiagTranslateDataSafe(fa);
                                e.FrameWord = fp < 0 || Bus == null
                                    ? 0xFFFFFFFFu               // did not translate - NOT a value
                                    : Bus.ReadMemory16((uint)fp * 2);
                            }
                            else
                            {
                                // THE PROBE IS OFF, SO THERE IS NO READING. Without this the struct's
                                // default 0 printed as "[B+off]=0o0" - a fabricated value that looks
                                // exactly like a real zero, which is the reading the whole
                                // null-pointer lead was resting on. MEASURED 2026-09-24.
                                e.FrameWord = 0xFFFFFFFFu;
                            }
                            if (DiagEntryCaptureWord)
                            {
                                int wp;
                                try
                                {
                                    wp = mapVirtualToPhysical(pcNow, AccessMode.READ_FETCH,
                                                              PageTable.StandardPageTable);
                                }
                                catch
                                {
                                    wp = -1;
                                }
                                e.Word = wp < 0 || Bus == null
                                    ? 0xFFFFFFFFu               // did not translate - NOT a value
                                    : Bus.ReadMemory16((uint)wp * 2);
                            }
                            else
                            {
                                e.Word = 0xFFFFFFFFu;
                            }
                            // Start a trace for this hit, if traces were asked for and a slot is
                            // free. The first PC recorded is the NEXT instruction executed.
                            if (DiagEntryTraceLen > 0 && DiagEntryTraceUsed < DiagEntryTraceSlots)
                            {
                                _diagTraceSlot = DiagEntryTraceUsed++;
                                DiagEntryTraceSteps[_diagTraceSlot] = 0;
                                _diagTraceLeft = DiagEntryTraceLen;

                                // Snapshot the tail of the PC ring - the instructions that LED here.
                                // slot is the ring index of the PC recorded for this instruction, so
                                // the ones before it are what we want.
                                if (DiagEntryPreTraceLen > 0 && DiagEntryPreTrace != null)
                                {
                                    int want = DiagEntryPreTraceLen;
                                    long have = slot;                 // PCs recorded before this one
                                    if (want > have) want = (int)have;
                                    if (want > DiagPcRingSize) want = DiagPcRingSize;
                                    ushort[] pre = DiagEntryPreTrace[_diagTraceSlot];
                                    for (int q = 0; q < want; q++)
                                    {
                                        long idx = slot - want + q;
                                        pre[q] = DiagPcRing[(int)(idx % DiagPcRingSize)];
                                    }
                                    DiagEntryPreTraceSteps[_diagTraceSlot] = want;
                                }
                            }
                            if (eslot < DiagEntryFirstSize)
                                DiagEntryFirst[(int)eslot] = e;
                        }
                        _diagPrevPc = pcNow;
                        _diagPrevPil = (byte)regs.PIL;
                    }
                }
                // The count is on the CPU class here. One instruction is one scheduler tick (see ExecuteOne).
                AccountInstruction(1);
                DiagTotalInstructions++;   // static mirror for cross-component diagnostics - see its declaration

                // PAGE-IN COUPLING driver (ND-100 instruction loop). The octobus-WRITE-driven tick STOPS
                // firing during the swapper spin - the spin's station writes bypass NDBusND500IF.Write, so
                // 17,294 writes ran to instr #1.88M without ever invoking the coupling. But the ND-100 keeps
                // executing instructions to the very end of the spin, so drive the coupling's demand-zero
                // fallback from HERE instead. Every 512 instrs (cheap gate; the call itself is a null-check
                // + non-blocking TryEnter, no-op unless a coupling is active) it accrues/fires only for a
                // genuinely-unbacked held page. N=256 at this 512-instr cadence => ~131k instrs to fire,
                // ~6.5x over the ~20k-instr page-in latency, so a backed page clears (servicer, under lock)
                // long before it could reach the threshold.
                if ((TotalInstructionsExecuted & 0x1FF) == 0)
                    RetroCore.CPU.ND500.Servicer.Nd500CpuProcessBridge.PollActiveCouplingFromStationWrite();

                // XMSG monitor-return capture (see MonRetArmed): when the guest has returned to the armed
                // caller PC at the armed PIL, the result registers now hold the XMSG return (T/A/D/X). Log
                // and disarm. Guarded by MonRetArmed so it costs nothing on the normal path.
                if (MonRetArmed && (ushort)regs.PC == MonRetPC && (byte)regs.PIL == MonRetPIL)
                {
                    MonRetArmed = false;
                    var rg = regs.currentRegisters;
                    Logger.Log($"[XMSG-RET] {MonRetLabel} -> T=0x{(ushort)rg.T:X4} A=0x{(ushort)rg.A:X4} D=0x{(ushort)rg.D:X4} X=0x{(ushort)rg.X:X4} B=0x{(ushort)rg.B:X4}", Logger.LogLevel.Device);
                }

                // Narrow PC hit counter (see DiagPcWatchArmed). Placed BEFORE the fetch so
                // the registers recorded are the ones the instruction is about to see.
                if (DiagPcWatchArmed)
                {
                    ushort pcNow = (ushort)CurrentAddressPC;
                    for (int i = 0; i < DiagPcWatchCount; i++)
                    {
                        if (DiagPcWatchList[i] != pcNow) continue;
                        // Wrong level means different code at the same 16-bit address - not a hit.
                        // See DiagPcWatchPil for the run that made this necessary.
                        if (DiagPcWatchPil >= 0 && regs.PIL != DiagPcWatchPil) break;
                        DiagPcWatchHits[i]++;
                        if (!DiagPcWatchCountOnly[i] && DiagPcWatchLog.Count < DiagPcWatchLogMax)
                        {
                            var gw = regs.currentRegisters;
                            DiagPcWatchLog.Add(
                                $"{DiagPcWatchName[i]} @{System.Convert.ToString(pcNow, 8)}o " +
                                $"hit#{DiagPcWatchHits[i]} PIL={regs.PIL} " +
                                $"A={System.Convert.ToString((ushort)gw.A, 8)}o " +
                                $"D={System.Convert.ToString((ushort)gw.D, 8)}o " +
                                $"T={System.Convert.ToString((ushort)gw.T, 8)}o " +
                                $"X={System.Convert.ToString((ushort)gw.X, 8)}o " +
                                $"B={System.Convert.ToString((ushort)gw.B, 8)}o " +
                                $"L={System.Convert.ToString((ushort)gw.L, 8)}o");
                        }
                        break;
                    }
                }

                regs.fetchedInstructionRef = null; // Clear away the old decoded one
                regs.fetchedInstructionRef = this.FetchInstruction(regs.PC); // Fetch instruction, but DONT calculate "effective memory address" just yet (see why below)

                // DIAG: bounded instruction-level trace, armed at a trigger (the CMRWC/DUCS read-back
                // service) so boot runs untraced. Captures pre-execution PC + all general registers in
                // octal - enough to follow JRWCS's checksum control flow (region-25 sum @046036-045,
                // ABSLD addend fetch @046046, SKP-UEQ compare @046053) against the carved .asm.
                if (DiagInstrTrace && DiagInstrLog.Count < DiagInstrTraceMax)
                {
                    var g = regs.currentRegisters;
                    DiagInstrLog.Add(
                        $"PC={System.Convert.ToString((ushort)CurrentAddressPC, 8)}o " +
                        $"PIL={regs.PIL} " +
                        $"OP={System.Convert.ToString(regs.fetched != null ? ((FetchedInstruction)regs.fetched).OpCode : 0, 8)}o " +
                        $"L={System.Convert.ToString(g.L, 8)}o A={System.Convert.ToString(g.A, 8)}o " +
                        $"D={System.Convert.ToString(g.D, 8)}o T={System.Convert.ToString(g.T, 8)}o " +
                        $"X={System.Convert.ToString(g.X, 8)}o B={System.Convert.ToString(g.B, 8)}o");
                }

                // DIAG: bounded (PC, PIL)-triggered path trace (see DiagPathTraceArmed). Placed here,
                // beside DiagInstrTrace, so the opcode of the instruction about to run is already
                // fetched and every row carries it - the rows are read straight against the carved
                // segment disassembly the same way DiagInstrLog's are.
                if (DiagPathTraceArmed)
                {
                    ushort pcNow = (ushort)CurrentAddressPC;

                    // BACK TRACE RING: the N instructions BEFORE the trigger.
                    //
                    // WHY (2026-09-06): the forward window cannot answer "how did control GET
                    // here", and that is the question B12 kept hitting. Walking backwards by
                    // guessing a caller and arming a new trigger costs a ~7-minute run per frame,
                    // and it guessed wrong twice - once from a stale L register (L=65347 named a
                    // "caller" at 0o65346 that turned out not to be a JPL at all) and once from a
                    // straight-line reading of three consecutive hit addresses that actually jump
                    // apart (0o65350 is a jump to 0o65410, so it never falls into 0o65352).
                    //
                    // Rows are stored as RAW NUMBERS, never formatted, until a trigger fires.
                    // Formatting every instruction would be hopeless - these runs execute a few
                    // hundred million of them - whereas a handful of array stores per instruction
                    // is affordable for a diagnostic run.
                    if (_diagBackLen > 0)
                    {
                        var bp = regs.currentRegisters;
                        _bkPc[_bkPos] = pcNow;
                        _bkPa[_bkPos] = DiagTranslatePcSafe(pcNow);
                        _bkOp[_bkPos] = (ushort)(regs.fetched != null ? ((FetchedInstruction)regs.fetched).OpCode : 0);
                        _bkPil[_bkPos] = (byte)regs.PIL;
                        _bkL[_bkPos] = (ushort)bp.L;
                        _bkA[_bkPos] = (ushort)bp.A;
                        _bkD[_bkPos] = (ushort)bp.D;
                        _bkT[_bkPos] = (ushort)bp.T;
                        _bkX[_bkPos] = (ushort)bp.X;
                        _bkB[_bkPos] = (ushort)bp.B;
                        _bkPos++;
                        if (_bkPos >= _diagBackLen) _bkPos = 0;
                        if (_bkFilled < _diagBackLen) _bkFilled++;
                    }

                    // Trigger on the PHYSICAL address when one is armed (DiagPathTracePa), else on
                    // the logical PC. See DiagPathTracePa for why the logical form cannot isolate
                    // paged background code.
                    bool trigMatch = DiagPathTracePa >= 0
                        ? DiagTranslatePcSafe(pcNow) == DiagPathTracePa
                        : pcNow == DiagPathTracePc;
                    if (_diagPathTraceLeft <= 0
                        && trigMatch
                        && (DiagPathTracePil < 0 || regs.PIL == DiagPathTracePil))
                    {
                        DiagPathTraceTriggerHits++;
                        if (_diagPathTraceRunsDone < DiagPathTraceRuns)
                        {
                            _diagPathTraceRunsDone++;
                            _diagPathTraceLeft = DiagPathTraceLen;
                            DiagPathTraceLog.Add(
                                $"--- PATH TRACE window #{_diagPathTraceRunsDone} " +
                                $"trigger @{System.Convert.ToString(pcNow, 8)}o PIL={regs.PIL} " +
                                $"instr#{DiagTotalInstructions} ---");

                            // Emit the ring oldest-first. The row for the trigger instruction
                            // itself is already in the ring (it was pushed above), so the back
                            // trace ends exactly where the forward window begins.
                            if (_bkFilled > 0)
                            {
                                DiagPathTraceLog.Add($"  --- BACK TRACE: {_bkFilled} rows before the trigger ---");
                                int start = (_bkPos - _bkFilled + _diagBackLen) % _diagBackLen;
                                for (int n = 0; n < _bkFilled; n++)
                                {
                                    int k = (start + n) % _diagBackLen;
                                    DiagPathTraceLog.Add(
                                        $"  B PC={System.Convert.ToString(_bkPc[k], 8)}o " +
                                        $"PA={(_bkPa[k] < 0 ? "?" : "0o" + System.Convert.ToString(_bkPa[k], 8))} " +
                                        $"PIL={_bkPil[k]} " +
                                        $"OP={System.Convert.ToString(_bkOp[k], 8)}o " +
                                        $"L={System.Convert.ToString(_bkL[k], 8)}o " +
                                        $"A={System.Convert.ToString(_bkA[k], 8)}o " +
                                        $"D={System.Convert.ToString(_bkD[k], 8)}o " +
                                        $"T={System.Convert.ToString(_bkT[k], 8)}o " +
                                        $"X={System.Convert.ToString(_bkX[k], 8)}o " +
                                        $"B={System.Convert.ToString(_bkB[k], 8)}o");
                                }
                                DiagPathTraceLog.Add("  --- end BACK TRACE ---");
                            }
                        }
                    }
                    if (_diagPathTraceLeft > 0)
                    {
                        _diagPathTraceLeft--;
                        var p = regs.currentRegisters;
                        DiagPathTraceLog.Add(
                            $"PC={System.Convert.ToString((ushort)CurrentAddressPC, 8)}o " +
                            $"PA={(DiagTranslatePcSafe((ushort)CurrentAddressPC) is int _pa && _pa >= 0 ? "0o" + System.Convert.ToString(_pa, 8) : "?")} " +
                            $"PIL={regs.PIL} " +
                            $"OP={System.Convert.ToString(regs.fetched != null ? ((FetchedInstruction)regs.fetched).OpCode : 0, 8)}o " +
                            $"L={System.Convert.ToString((ushort)p.L, 8)}o A={System.Convert.ToString((ushort)p.A, 8)}o " +
                            $"D={System.Convert.ToString((ushort)p.D, 8)}o T={System.Convert.ToString((ushort)p.T, 8)}o " +
                            $"X={System.Convert.ToString((ushort)p.X, 8)}o B={System.Convert.ToString((ushort)p.B, 8)}o");
                    }
                }

                ExecuteDecodedInstruction((FetchedInstruction)regs.fetched);
            }

            // Decrement the number of cycles remaining for this instruction
            if (regs.Cycles > 0)
                regs.Cycles--;

        }


        public void ExecuteDecodedInstruction(FetchedInstruction fi, bool isRunFromRegister = false)
        {


            if (regs.fetched == null) return;


            // MPV, PF and II (illegal instruction) will interrupt the microprogram, ie within a machine instruction. All other will will not give an internal interrupt until the current machine instruction has been completed.

            // If PF (Page Fault) or MPV (Memory Protect Violation) occur during a fetch cycle, the PC (program counter) is not incremented. In all other cases, PC points to the next machine instruction.
            if (isRunFromRegister == false)
                // Step PC to after the opcode 
                regs.PC++;



            if (fi != null)
            {
                // If its a privileged instruction, we need to validate if we are allowed to execute it
                if ((fi.Instruction != null) && (fi.Instruction.Priv))
                {

                    if (!CheckPriv())
                    {
                        Logger.Log($"Privileged instruction {regs.fetched.instruction.OpCodeName} at @{Numeric.Num2Str(regs.PC - 1)}.", Logger.LogLevel.CPU);
                        InternalInterruptLvl14(InternalInterrupt.PRIVILEGED_INSTRUCTION, fi.StartAddress, regs.PC, $"Privileged instruction '{regs.fetched.instruction.OpCodeName}'");  // Privileged instruction => will NOT generate Trap() - so we need to exit this Execute function manually
                        return;
                    }
                }

                // Calculating "Effective Address" MUST be done after PC has been updated.
                // If the calculation does an "ReadIndirectVirtualMemory" AND that memory is in a page NOT loaded the PC address MUST be the one AFTER the instruction.
                // This is because SINTRAN will load that page into memory and restart the instruction with PC = PC -1
                //
                // This "tiny" little detail (if not correct implemented) will trigger a "PAGE PROTECT ERROR" (ie write to protected page) in most SINTRAN version during boot - and crash SINTRAN boot.
                // This detail is NOT detected by ANY test programs I am aware of.
                //
                // It may be preloaded for most scenarios, as it helps with debugging and tracing - its just the Indirect Read when PAGE PROTECTION is enabled that must be done here!

                try
                {
                    if (!fi.IsEffectiveAddressCalculated)
                        this.CalcEffectiveAddr(fi, true);

                }
                catch (CPUException cpuex)
                {
                    // Dump trace before execution					
                    throw;
                }

#if _OLD_TRACE_
			// Dump debug info before actually executing opcode
			DumpTrace(regs.decodedOpCode, di.StartAddress, false);
#else

                // Dump trace before execution
                //TraceExecution(fi);
#endif
            }



            // Check if we was unable to decode opcode
            if ((fi == null) || (fi.Instruction == null))
            {
                ushort opcode = 0;
                if (fi != null)
                    opcode = fi.OpCode;

                Logger.Log($"Invalid instruction '{Numeric.Num2Str(opcode)}' at @{Numeric.Num2Str(regs.PC - 1)}. Abort!", Logger.LogLevel.CPU);
                InternalInterruptLvl14(InternalInterrupt.ILLEGAL_INSTRUCTION, opcode, regs.PC, $"Invalid instruction '{Numeric.Num2Str(opcode)}'");  // Illegal instruction => will generate Trap() and a new CPUException()
                return;
            }


            // The base class here takes a trace event and hands it to the attached tracer.
            bool trace = TraceActive;
            CpuTraceEvent traceEvent = default;
            if (trace)
            {
                traceEvent = new CpuTraceEvent(fi.StartAddress, fi.OpCode, fi.InstructionSize, fi.instruction.Flags, this);
                TraceInstruction(in traceEvent, CpuTraceStage.BeforeExecution);
            }
            fi.instruction.Execute.Invoke();
            if (trace) TraceInstruction(in traceEvent, CpuTraceStage.AfterExecution);

        }


        private void DumpTrace(FetchedInstruction doc, uint address, bool afterExecution, int extraInfo = 0, bool dumpRegs = false)
        {

            if (!Logger.IsLogEnabled(Logger.LogLevel.Opcodes)) return;

            string line = "";


            if (!afterExecution)
            {
                line = ((DisAssembler)disassembler)?.DissasmLine(doc, address, extraInfo);
                int pcr = regs.PCR[regs.PIL];
                int ring = pcr & 0b11;
                string strx = $"[L:{regs.PIL} R:{ring}] ";

                Logger.Log(strx + line, Logger.LogLevel.Opcodes);
            }


            /// Dump register details also ?
            if (dumpRegs)
            {

                //string line2 = "";
                //line = line.PadRight(50, ' ');
                //line2 = line2.PadRight(50, ' ');

                string dbgout = string.Empty;


                string stsValues = regs.currentRegisters.STS.ReadString();
                string regValues = $"A:{Numeric.Num2Str(regs.currentRegisters.A)} D:{Numeric.Num2Str(regs.currentRegisters.D)} T:{Numeric.Num2Str(regs.currentRegisters.T)} L:{Numeric.Num2Str(regs.currentRegisters.L)} X:{Numeric.Num2Str(regs.currentRegisters.X)} B:{Numeric.Num2Str(regs.currentRegisters.B)} P/PC:{Numeric.Num2Str(regs.currentRegisters.P)} PIL:{regs.PIL}  PVL:{regs.PVL} ";


                if (!afterExecution)
                {
                    string eatxt = "";
                    int ea = regs.fetched.EffectiveAddress;
                    if (ea >= 0)
                    {


                        if (regs.PONI == false)
                            ea = ea & 0xFFFF;

                        eatxt = $" EA:{Numeric.Num2Str(ea)}";
                    }
                    dbgout = $"=> {regValues} {stsValues} Cycles:{regs.Cycles} Instructions:{TotalInstructionsExecuted}{eatxt}";
                }
                else
                {
                    dbgout = $"<= {regValues} {stsValues}";
                }


                Logger.Log(dbgout, Logger.LogLevel.Opcodes);
            }

        }

        public override void RaiseInterrupt(IrqType type)
        {
            switch (type)
            {
                case IrqType.RESET:
                    regs.SetIrqFlag(IrqType.RESET);
                    regs.ResetRegs();

                    // Go to OPOCOM mode
                    regs.runState = Registers.STATE.OPCOM;
                    break;
                case IrqType.NMI:
                    regs.SetIrqFlag(IrqType.NMI);
                    break;
                case IrqType.IRQ:
                    regs.SetIrqFlag(IrqType.IRQ);
                    break;
            }
        }
    }
}
