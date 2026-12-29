//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   RISC-V ISA Manual release 20260120, Vol II section 2.1.1 "Machine-Level CSRs",
//   the CSR listing ("Control and Status Registers"), and Vol I "Zicsr" and "Zicntr".
//   PMP: Vol II section 2.1.7 "Physical Memory Protection".
//

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace RetroCore.CPU.RiscV
{
    /// <summary>
    /// The control and status registers of one RV32 or RV64 hart with machine and user mode, and
    /// supervisor mode when it has <see cref="IsaExtensions.S"/>.
    /// </summary>
    /// <remarks>
    /// <para><b>Which CSRs exist.</b></para>
    /// Every CSR that exists has a case in <see cref="TryRead"/>; an address with no case is
    /// reserved and a CSR instruction on it raises illegal instruction. The S-mode CSRs,
    /// medeleg and mideleg exist only with S-mode; fflags, frm and fcsr only with F (and are illegal
    /// while mstatus.FS is Off). Debug Mode (dcsr, dpc, dscratch) and Zihpm
    /// event counting are not implemented, so their CSRs do not exist. Sdtrig has one trigger: tselect, tdata1, tdata2
    /// and tinfo exist; tdata3, tcontrol and the context CSRs do not.
    /// <para><b>Rules taken from the address.</b></para>
    /// Bits 9:8 give the lowest privilege that may access the CSR; bits 11:10 = 11 mark it
    /// read-only (see <see cref="TryAccess"/>).
    /// <para><b>WARL fields.</b></para>
    /// <see cref="Write"/> keeps every field legal: bits that are read-only keep their value and
    /// fields with reserved encodings are reduced to a legal one, case by case.
    /// <para><b>Things that are fixed choices, all allowed by the spec:</b></para>
    ///  - misa is read-only: extensions are chosen when the CPU is built, not by software.
    ///  - MEIP, MTIP and MSIP come from the platform through <see cref="SetInterruptPending"/>; with S-mode, M-mode software writes SSIP, STIP and the software half of SEIP, whose other half is <see cref="SetSupervisorExternalLine"/>.
    ///  - satp has ASIDLEN 0: the ASID field reads 0.
    ///  - 64 PMP entries with a four-byte grain (G = 0); see <see cref="PmpAllows"/>.
    ///  - one Sdtrig trigger, an mcontrol address match that raises a breakpoint exception; see <see cref="Trigger"/>.
    ///  - mhpmevent3-31 read zero (no event can be selected), so no hardware performance counter
    ///    counts. mhpmcounter3 up to 3 + <see cref="HpmCounters"/> - 1 hold what software writes;
    ///    the others read zero and ignore writes.
    ///  - the time CSR exists only when the platform sets <see cref="Time"/>; it reads the platform's mtime.
    /// </remarks>
    public sealed class CSRFile
    {
        // ── Storage. Public fields: the trap path and ExecuteOne read them directly. ──

        /// <summary>
        /// The hart's register width; set by the CPU with <see cref="Misa"/>. It decides which CSRs
        /// exist and where the XLEN-dependent fields sit.
        /// </summary>
        public Xlen Xlen = Xlen.Rv32;

        /// <summary>
        /// The mcause bit that marks an interrupt: bit XLEN-1.
        /// </summary>
        public ulong InterruptBit = 1ul << 31;

        // mstatus, in an array of one that never moves, so generated code can read and write it at
        // MstatusAddress (the JIT translates the sstatus instructions, CpuRiscV.JitTranslate.cs).
        private readonly uint[] _mstatus = GC.AllocateArray<uint>(1, pinned: true);

        /// <summary>
        /// misa. Read-only to software; set by the CPU from its width and extension set.
        /// </summary>
        public ulong Misa;

        /// <summary>
        /// The hart's extensions, set by the CPU with <see cref="Misa"/>. Zicntr and Zihpm decide
        /// whether the unprivileged counter CSRs exist.
        /// </summary>
        public IsaExtensions Extensions;

        /// <summary>
        /// The platform's mtime, read by the <c>time</c> and <c>timeh</c> CSRs. Null: no platform
        /// timer, and those CSRs do not exist.
        /// </summary>
        /// <remarks>
        /// The machine sets it, normally to its CLINT. Reading <c>time</c> is rare, so a delegate
        /// call costs nothing measurable.
        /// </remarks>
        public TimeSource? Time;

        /// <summary>
        /// The low address bits a jump or branch target must have clear: 3 (IALIGN = 32), or 1
        /// with the C extension (IALIGN = 16).
        /// </summary>
        /// <remarks>
        /// Also the bits mepc cannot hold: with IALIGN = 16 mepc[1] is writable, mepc[0] never is
        /// (Vol II, "Machine Exception Program Counter").
        /// </remarks>
        public uint IalignMask = 0x3u;

        /// <summary>
        /// mie: MSIE, MTIE and MEIE, and with S-mode SSIE, STIE and SEIE.
        /// </summary>
        public uint Mie;

        /// <summary>
        /// mip: MSIP, MTIP and MEIP, driven by the platform; with S-mode also SSIP, STIP and SEIP.
        /// </summary>
        public uint Mip;

        /// <summary>
        /// mtvec: BASE in bits XLEN-1:2, MODE in bits 1:0 (only Direct and Vectored).
        /// </summary>
        public ulong Mtvec;

        /// <summary>
        /// mcounteren: which counters U-mode may read.
        /// </summary>
        public uint Mcounteren;

        /// <summary>
        /// mcountinhibit: CY (bit 0) and IR (bit 2) stop mcycle and minstret.
        /// </summary>
        public uint Mcountinhibit;

        /// <summary>
        /// mscratch.
        /// </summary>
        public ulong Mscratch;

        /// <summary>
        /// mepc. Bits 1:0 are always zero (IALIGN = 32).
        /// </summary>
        public ulong Mepc;

        /// <summary>
        /// mcause. Bit XLEN-1 (<see cref="InterruptBit"/>) set for an interrupt.
        /// </summary>
        public ulong Mcause;

        /// <summary>
        /// mtval.
        /// </summary>
        public ulong Mtval;

        /// <summary>
        /// mhartid. Read-only to software; one hart per CPU, numbered by the machine.
        /// </summary>
        public uint Mhartid;

        /// <summary>
        /// mcycle, 64 bits on RV32 too. cycle and cycleh read it.
        /// </summary>
        public ulong Mcycle;

        /// <summary>
        /// minstret, 64 bits on RV32 too. instret and instreth read it.
        /// </summary>
        public ulong Minstret;

        /// <summary>
        /// Added to <see cref="Mcycle"/> per instruction: 1, or 0 while mcountinhibit.CY is set.
        /// </summary>
        public ulong CycleStep;

        /// <summary>
        /// Added to <see cref="Minstret"/> per retired instruction: 1, or 0 while mcountinhibit.IR is set.
        /// </summary>
        public ulong InstretStep;

        /// <summary>
        /// Non-zero when the current instruction wrote a counter or mcountinhibit (<see cref="CounterWrite"/> bits).
        /// </summary>
        /// <remarks>
        /// An explicit write replaces that instruction's own count (Vol I, Zicsr "CSR Access
        /// Ordering"); <see cref="CpuRiscV.ExecuteOne"/> reads this to skip it.
        /// </remarks>
        public byte CounterWritten;

        // ── PMP (Vol II section 2.1.7). Storage, then the regions worked out from it on every write. ──

        /// <summary>
        /// pmp0cfg-pmp63cfg, one byte per entry: R, W, X in bits 0-2, A in bits 4:3, L in bit 7.
        /// </summary>
        public readonly byte[] PmpCfg = new byte[PMP_ENTRIES];

        /// <summary>
        /// pmpaddr0-63: bits 33:2 of a physical address on RV32, bits 55:2 on RV64.
        /// </summary>
        public readonly ulong[] PmpAddr = new ulong[PMP_ENTRIES];

        // Byte range [lo, hi) each entry matches; lo = hi = 0 when it matches nothing (OFF, or an empty TOR).
        private readonly ulong[] _pmpLo = new ulong[PMP_ENTRIES];
        private readonly ulong[] _pmpHi = new ulong[PMP_ENTRIES];

        /// <summary>
        /// One more than the highest entry whose A field is not OFF; 0 when every entry is OFF.
        /// </summary>
        public int PmpActiveEntries;

        /// <summary>
        /// True when an entry that is not OFF has L set, so M-mode accesses must be checked too.
        /// </summary>
        public bool PmpLocksMachine;

        // PmpAllows' answers per 4 KiB page, one small table per privilege (index priv x 64 + page
        // mod 64): the tag is page + 1 (0 = empty), the value the R, W and X bits that page allows.
        // Emptied whenever an entry changes, so they always equal a walk of the entries.
        private readonly ulong[] _pmpPageTag = new ulong[4 << PmpPageCacheBits];
        private readonly byte[] _pmpPagePerm = new byte[4 << PmpPageCacheBits];
        private const int PmpPageShift = 12;
        private const int PmpPageCacheBits = 6;
        private const ulong PmpPageCacheMask = (1ul << PmpPageCacheBits) - 1;

        /// <summary>
        /// How many PMP entries the hart has: 0, 16 or 64 (Vol II section 3.7.1). The others are
        /// read-only zero; set with <see cref="SetPmpEntries"/>.
        /// </summary>
        public int PmpEntries = PMP_ENTRIES;

        /// <summary>
        /// mhpmcounter3-31, index 0 for counter 3. Only the first <see cref="HpmCounters"/> are used.
        /// </summary>
        public readonly ulong[] HpmCounter = new ulong[29];

        /// <summary>
        /// How many of mhpmcounter3-31 exist as writable registers, from counter 3 up; 0 to 29.
        /// Set with <see cref="SetHpmCounters"/>.
        /// </summary>
        public int HpmCounters;

        // ── Sdtrig: one mcontrol trigger (Debug spec, chapter "Sdtrig"). See Trigger.cs. ──

        /// <summary>
        /// tdata1 of each trigger, an mcontrol (type 2): type, hit, match, m, u, execute, store, load.
        /// </summary>
        /// <remarks>
        /// type sits in bits XLEN-1:XLEN-4; every other field this hart keeps is in bits 20:0,
        /// at the same place for both widths. Only the first <see cref="Triggers"/> are used.
        /// </remarks>
        public readonly ulong[] TriggerTdata1 = new ulong[MAX_TRIGGERS];

        /// <summary>
        /// tdata2 of each trigger: the address the trigger compares against.
        /// </summary>
        public readonly ulong[] TriggerTdata2 = new ulong[MAX_TRIGGERS];

        /// <summary>
        /// tselect: the trigger tdata1, tdata2 and tinfo show, 0 to <see cref="Triggers"/> - 1.
        /// </summary>
        public int Tselect;

        /// <summary>
        /// How many triggers the hart has, 1 to <see cref="MAX_TRIGGERS"/>. Set with <see cref="SetTriggers"/>.
        /// </summary>
        public int Triggers = 1;

        /// <summary>
        /// The execute, store and load bits of every trigger that has m, s or u set, ORed together.
        /// </summary>
        /// <remarks>
        /// The fetch and memory paths test one bit of this and call <see cref="Trigger"/> only when it is set.
        /// </remarks>
        public byte TriggerArm;

        /// <summary>
        /// The debugger's watch over the program's data, or null. It is told of each load and store by
        /// <see cref="Trigger.Fires"/>, so it arms <see cref="TriggerArm"/>.
        /// </summary>
        internal LogicalAccessWatch? DataWatch
        {
            get => _dataWatch;
            set
            {
                _dataWatch = value;
                RebuildTriggerArm();
            }
        }

        private LogicalAccessWatch? _dataWatch;

        // ── Supervisor mode (Vol II chapter "Supervisor-Level ISA"). Exists only with IsaExtensions.S. ──

        /// <summary>
        /// medeleg: the exceptions that go to S-mode when they happen in S or U.
        /// </summary>
        public ulong Medeleg;

        /// <summary>
        /// mideleg: the interrupts that go to S-mode. Only SSI, STI and SEI can be delegated.
        /// </summary>
        public uint Mideleg;

        /// <summary>
        /// stvec: BASE in bits XLEN-1:2, MODE in bits 1:0 (only Direct and Vectored).
        /// </summary>
        public ulong Stvec;

        /// <summary>
        /// sscratch.
        /// </summary>
        public ulong Sscratch;

        /// <summary>
        /// sepc. The bits <see cref="IalignMask"/> names are always zero.
        /// </summary>
        public ulong Sepc;

        /// <summary>
        /// scause. Bit XLEN-1 (<see cref="InterruptBit"/>) set for an interrupt.
        /// </summary>
        public ulong Scause;

        /// <summary>
        /// stval.
        /// </summary>
        public ulong Stval;

        /// <summary>
        /// satp: MODE, ASID and the root page-table PPN. ASIDLEN is 0, so the ASID field reads 0.
        /// </summary>
        public ulong Satp;

        /// <summary>
        /// menvcfg. Three fields are writable: FIOM (bit 0) and ADUE (bit 61) on a hart with
        /// S-mode, and STCE (bit 63, Sstc) on a hart with Sstc. Every other field belongs to an
        /// extension this hart does not have and reads 0.
        /// </summary>
        /// <remarks>
        /// <para>
        /// FIOM may be read-only zero only when S-mode is absent or satp.MODE is always Bare
        /// (privileged spec, menvcfg). This hart's S-mode always has Sv39 (RV64) or Sv32 (RV32),
        /// so with S-mode FIOM is writable.
        /// </para>
        /// <para>
        /// ADUE: this hart's page walk sets A and D in hardware, which is Svadu, and "if the
        /// Svadu extension is implemented, the menvcfg.ADUE field is writable" (Svadu chapter).
        /// With ADUE clear the walk behaves as Svade and raises a page fault instead of setting
        /// a bit. The spec leaves the reset value to the implementation; it is 1 here, as on
        /// QEMU's virt hart, so firmware that never touches ADUE gets hardware updating.
        /// </para>
        /// </remarks>
        public ulong Menvcfg;

        /// <summary>
        /// senvcfg. Only FIOM (bit 0) is writable, for the same reason as menvcfg.FIOM: satp.MODE
        /// is not always Bare. Every other field belongs to an extension this hart does not have
        /// and reads 0.
        /// </summary>
        public ulong Senvcfg;

        /// <summary>
        /// stimecmp (Sstc): while menvcfg.STCE is set, STIP is pending whenever time is at or
        /// past this value, compared unsigned. All 64 bits on both widths; RV32 writes the high
        /// half through stimecmph.
        /// </summary>
        /// <remarks>
        /// Its reset value is not specified by Sstc; this hart resets it to 0.
        /// </remarks>
        public ulong Stimecmp;

        /// <summary>
        /// scounteren: which counters U-mode may read, on top of mcounteren.
        /// </summary>
        public uint Scounteren;

        /// <summary>
        /// True when the hart has S-mode (<see cref="IsaExtensions.S"/>); set by <see cref="Configure"/>.
        /// </summary>
        public bool HasS;

        /// <summary>
        /// True when the hart has F (<see cref="IsaExtensions.F"/>); set by <see cref="Configure"/>.
        /// </summary>
        public bool HasF;

        /// <summary>
        /// True when the hart has S-mode and Sstc (<see cref="IsaExtensions.Sstc"/>); set by
        /// <see cref="Configure"/>.
        /// </summary>
        public bool HasSstc;

        /// <summary>
        /// fflags: the accrued exception flags NV, DZ, OF, UF, NX in bits 4:0 (fcsr bits 4:0).
        /// </summary>
        public byte Fflags;

        /// <summary>
        /// frm: the dynamic rounding mode, bits 2:0 (fcsr bits 7:5). Holds any 3-bit value; 5, 6
        /// and 7 are reserved and make an instruction that uses them illegal.
        /// </summary>
        public byte Frm;

        /// <summary>
        /// satp.MODE: 0 (Bare), <see cref="SATP_MODE_SV32"/> or <see cref="SATP_MODE_SV39"/>.
        /// </summary>
        /// <remarks>
        /// Every load, store and fetch tests this one byte; non-zero sends it to <see cref="PageTranslation"/>.
        /// </remarks>
        public byte PagingMode;

        /// <summary>
        /// The hart's cache of leaf translations, emptied by SFENCE.VMA and every satp write.
        /// </summary>
        internal readonly TranslationCache Tlb = new TranslationCache();

        // mip.SEIP is the OR of a software-writable bit and the platform's line (Vol II, "Machine
        // Interrupt Registers"); Mip holds the OR, these hold the two inputs.
        private bool _seipSoftware;
        private bool _seipLine;

        // The mstatus bits a write may change; depends on whether the hart has S-mode.
        private uint _mstatusWritable = MstatusWritableM;

        // ── Supervisor-mode CSR addresses (Vol II, CSR listing) ───────────

        /// <summary>
        /// sstatus — the S-mode view of mstatus.
        /// </summary>
        public const ushort SSTATUS = 0x100;

        /// <summary>
        /// sie — the S-mode view of mie: the delegated interrupts only.
        /// </summary>
        public const ushort SIE = 0x104;

        /// <summary>
        /// stvec — supervisor trap-vector base.
        /// </summary>
        public const ushort STVEC = 0x105;

        /// <summary>
        /// scounteren — counters U-mode may read.
        /// </summary>
        public const ushort SCOUNTEREN = 0x106;

        /// <summary>
        /// senvcfg — supervisor environment configuration. Only FIOM is writable; see
        /// <see cref="Senvcfg"/>.
        /// </summary>
        public const ushort SENVCFG = 0x10A;

        /// <summary>
        /// sscratch — supervisor scratch.
        /// </summary>
        public const ushort SSCRATCH = 0x140;

        /// <summary>
        /// sepc — supervisor exception PC.
        /// </summary>
        public const ushort SEPC = 0x141;

        /// <summary>
        /// scause — supervisor trap cause.
        /// </summary>
        public const ushort SCAUSE = 0x142;

        /// <summary>
        /// stval — supervisor trap value.
        /// </summary>
        public const ushort STVAL = 0x143;

        /// <summary>
        /// sip — the S-mode view of mip: the delegated interrupts only.
        /// </summary>
        public const ushort SIP = 0x144;

        /// <summary>
        /// satp — supervisor address translation and protection.
        /// </summary>
        public const ushort SATP = 0x180;

        /// <summary>
        /// stimecmp — supervisor timer compare (Sstc); all 64 bits on RV64, the low 32 on RV32.
        /// </summary>
        public const ushort STIMECMP = 0x14D;

        /// <summary>
        /// stimecmph — high half of stimecmp (Sstc), RV32 only.
        /// </summary>
        public const ushort STIMECMPH = 0x15D;

        /// <summary>
        /// menvcfg.STCE (bit 63; bit 31 of menvcfgh on RV32): enables the Sstc timer.
        /// </summary>
        public const ulong MENVCFG_STCE = 1ul << 63;

        /// <summary>
        /// FIOM (bit 0 of menvcfg and senvcfg): Fence of I/O implies Memory. While set, a FENCE
        /// below M-mode (menvcfg) or in U-mode (senvcfg) that orders device I/O also orders main
        /// memory. This hart runs one access at a time in program order, so every FENCE already
        /// orders everything and the bit changes no behaviour; it only has to read back.
        /// </summary>
        public const ulong ENVCFG_FIOM = 1ul << 0;

        /// <summary>
        /// menvcfg.ADUE (bit 61; bit 29 of menvcfgh on RV32), Svadu: while set, the page walk
        /// sets PTE A and D in hardware; while clear it raises a page fault (Svade).
        /// </summary>
        public const ulong MENVCFG_ADUE = 1ul << 61;

        /// <summary>
        /// satp.MODE value of Sv32 (RV32 only; MODE is bit 31 there).
        /// </summary>
        public const byte SATP_MODE_SV32 = 1;

        /// <summary>
        /// satp.MODE value of Sv39 (RV64 only; MODE is bits 63:60 there).
        /// </summary>
        public const byte SATP_MODE_SV39 = 8;

        // ── Floating-point CSRs (Vol I chapter "F" Standard Extension, "Floating-Point Control and Status Register") ──

        /// <summary>
        /// fflags — the accrued exception flags, fcsr bits 4:0.
        /// </summary>
        public const ushort FFLAGS = 0x001;

        /// <summary>
        /// frm — the dynamic rounding mode, fcsr bits 7:5.
        /// </summary>
        public const ushort FRM = 0x002;

        /// <summary>
        /// fcsr — frm and fflags together.
        /// </summary>
        public const ushort FCSR = 0x003;

        // ── Machine-mode CSR addresses (Vol II, CSR listing) ──────────────

        /// <summary>
        /// mstatus — machine status register (MIE, MPIE, MPP, ...).
        /// </summary>
        public const ushort MSTATUS = 0x300;

        /// <summary>
        /// misa — ISA and extensions.
        /// </summary>
        public const ushort MISA = 0x301;

        /// <summary>
        /// medeleg — machine exception delegation. Does not exist without S-mode.
        /// </summary>
        public const ushort MEDELEG = 0x302;

        /// <summary>
        /// mideleg — machine interrupt delegation. Does not exist without S-mode.
        /// </summary>
        public const ushort MIDELEG = 0x303;

        /// <summary>
        /// mie — machine interrupt enable.
        /// </summary>
        public const ushort MIE = 0x304;

        /// <summary>
        /// mtvec — machine trap-handler base address and mode.
        /// </summary>
        public const ushort MTVEC = 0x305;

        /// <summary>
        /// mcounteren — machine counter enable.
        /// </summary>
        public const ushort MCOUNTEREN = 0x306;

        /// <summary>
        /// menvcfg — machine environment configuration (exists because U-mode does).
        /// </summary>
        public const ushort MENVCFG = 0x30A;

        /// <summary>
        /// mstatush — upper half of mstatus, RV32 only.
        /// </summary>
        public const ushort MSTATUSH = 0x310;

        /// <summary>
        /// menvcfgh — upper half of menvcfg, RV32 only.
        /// </summary>
        public const ushort MENVCFGH = 0x31A;

        /// <summary>
        /// mcountinhibit — machine counter inhibit.
        /// </summary>
        public const ushort MCOUNTINHIBIT = 0x320;

        /// <summary>
        /// mscratch — scratch register for machine trap handlers.
        /// </summary>
        public const ushort MSCRATCH = 0x340;

        /// <summary>
        /// mepc — machine exception program counter.
        /// </summary>
        public const ushort MEPC = 0x341;

        /// <summary>
        /// mcause — machine trap cause.
        /// </summary>
        public const ushort MCAUSE = 0x342;

        /// <summary>
        /// mtval — machine bad address or instruction.
        /// </summary>
        public const ushort MTVAL = 0x343;

        /// <summary>
        /// mip — machine interrupt pending.
        /// </summary>
        public const ushort MIP = 0x344;

        /// <summary>
        /// pmpcfg0 — first of 16 PMP configuration CSRs (0x3A0-0x3AF).
        /// </summary>
        public const ushort PMPCFG0 = 0x3A0;

        /// <summary>
        /// pmpaddr0 — first of 64 PMP address CSRs (0x3B0-0x3EF).
        /// </summary>
        public const ushort PMPADDR0 = 0x3B0;

        /// <summary>
        /// tselect — which trigger tdata1/tdata2/tinfo show.
        /// </summary>
        public const ushort TSELECT = 0x7A0;

        /// <summary>
        /// tdata1 — the selected trigger's type and match control.
        /// </summary>
        public const ushort TDATA1 = 0x7A1;

        /// <summary>
        /// tdata2 — the selected trigger's compare address.
        /// </summary>
        public const ushort TDATA2 = 0x7A2;

        /// <summary>
        /// tinfo — Sdtrig version and the trigger types the selected trigger supports.
        /// </summary>
        public const ushort TINFO = 0x7A4;

        /// <summary>
        /// mcycle — machine cycle counter, low 32 bits.
        /// </summary>
        public const ushort MCYCLE = 0xB00;

        /// <summary>
        /// minstret — machine retired-instruction counter, low 32 bits.
        /// </summary>
        public const ushort MINSTRET = 0xB02;

        /// <summary>
        /// mcycleh — machine cycle counter, high 32 bits.
        /// </summary>
        public const ushort MCYCLEH = 0xB80;

        /// <summary>
        /// minstreth — machine retired-instruction counter, high 32 bits.
        /// </summary>
        public const ushort MINSTRETH = 0xB82;

        /// <summary>
        /// mvendorid — vendor ID (read-only).
        /// </summary>
        public const ushort MVENDORID = 0xF11;

        /// <summary>
        /// marchid — architecture ID (read-only).
        /// </summary>
        public const ushort MARCHID = 0xF12;

        /// <summary>
        /// mimpid — implementation ID (read-only).
        /// </summary>
        public const ushort MIMPID = 0xF13;

        /// <summary>
        /// mhartid — hardware thread ID (read-only).
        /// </summary>
        public const ushort MHARTID = 0xF14;

        /// <summary>
        /// mconfigptr — pointer to the configuration data structure (read-only, zero: none).
        /// </summary>
        public const ushort MCONFIGPTR = 0xF15;

        // ── Unprivileged counters (Zicntr) ───────────────────────────────

        /// <summary>
        /// cycle — read-only shadow of mcycle, low 32 bits.
        /// </summary>
        public const ushort CYCLE = 0xC00;

        /// <summary>
        /// time — read-only shadow of the platform's mtime, low 32 bits.
        /// </summary>
        public const ushort TIME = 0xC01;

        /// <summary>
        /// instret — read-only shadow of minstret, low 32 bits.
        /// </summary>
        public const ushort INSTRET = 0xC02;

        /// <summary>
        /// cycleh — cycle counter, high 32 bits.
        /// </summary>
        public const ushort CYCLEH = 0xC80;

        /// <summary>
        /// timeh — time counter, high 32 bits.
        /// </summary>
        public const ushort TIMEH = 0xC81;

        /// <summary>
        /// instreth — instret counter, high 32 bits.
        /// </summary>
        public const ushort INSTRETH = 0xC82;

        // ── mstatus field bits (Vol II section 2.1.1.6) ──────────────────

        /// <summary>
        /// mstatus.SIE — supervisor-mode interrupt enable (bit 1).
        /// </summary>
        public const uint MSTATUS_SIE = 1u << 1;

        /// <summary>
        /// mstatus.MIE — global machine-mode interrupt enable (bit 3).
        /// </summary>
        public const uint MSTATUS_MIE = 1u << 3;

        /// <summary>
        /// mstatus.SPIE — SIE before the last trap into S-mode (bit 5).
        /// </summary>
        public const uint MSTATUS_SPIE = 1u << 5;

        /// <summary>
        /// mstatus.SPP — privilege before the last trap into S-mode: 0 = U, 1 = S (bit 8).
        /// </summary>
        public const uint MSTATUS_SPP = 1u << 8;

        /// <summary>
        /// mstatus.SUM — S-mode may load and store U pages (bit 18).
        /// </summary>
        public const uint MSTATUS_SUM = 1u << 18;

        /// <summary>
        /// mstatus.MXR — loads may read execute-only pages (bit 19).
        /// </summary>
        public const uint MSTATUS_MXR = 1u << 19;

        /// <summary>
        /// mstatus.TVM — satp and SFENCE.VMA are illegal in S-mode (bit 20).
        /// </summary>
        public const uint MSTATUS_TVM = 1u << 20;

        /// <summary>
        /// mstatus.TSR — SRET is illegal in S-mode (bit 22).
        /// </summary>
        public const uint MSTATUS_TSR = 1u << 22;

        /// <summary>
        /// mstatus.MPIE — previous MIE state, saved on trap (bit 7).
        /// </summary>
        public const uint MSTATUS_MPIE = 1u << 7;

        /// <summary>
        /// mstatus.MPP — previous privilege mode (bits 12-11). 11 = M, 01 = S, 00 = U.
        /// </summary>
        public const uint MSTATUS_MPP = 0x3u << 11;

        /// <summary>
        /// mstatus.MPP shift amount.
        /// </summary>
        public const int MSTATUS_MPP_SHIFT = 11;

        /// <summary>
        /// mstatus.MPRV — loads and stores use the privilege in MPP (bit 17).
        /// </summary>
        public const uint MSTATUS_MPRV = 1u << 17;

        /// <summary>
        /// mstatus.TW — WFI below M-mode raises illegal instruction (bit 21).
        /// </summary>
        public const uint MSTATUS_TW = 1u << 21;

        /// <summary>
        /// mstatus.FS — floating-point unit state, bits 14:13: 0 Off, 1 Initial, 2 Clean, 3 Dirty.
        /// </summary>
        public const uint MSTATUS_FS = 0x3u << 13;

        /// <summary>
        /// mstatus.SD on RV32 (bit 31): read-only, set when FS is Dirty. On RV64 SD is bit 63.
        /// </summary>
        public const uint MSTATUS_SD32 = 1u << 31;

        // ── mie / mip bits (Vol II section 2.1.1.9) ──────────────────────

        /// <summary>
        /// Supervisor software interrupt enable / pending (bit 1).
        /// </summary>
        public const uint MIP_SSIP = 1u << 1;

        /// <summary>
        /// Supervisor timer interrupt enable / pending (bit 5). Written by M-mode software, unless
        /// Sstc is on (menvcfg.STCE): then it is read-only and follows time against stimecmp.
        /// </summary>
        public const uint MIP_STIP = 1u << 5;

        /// <summary>
        /// Supervisor external interrupt enable / pending (bit 9).
        /// </summary>
        public const uint MIP_SEIP = 1u << 9;

        /// <summary>
        /// Machine software interrupt enable / pending (bit 3).
        /// </summary>
        public const uint MIP_MSIP = 1u << 3;

        /// <summary>
        /// Machine timer interrupt enable / pending (bit 7).
        /// </summary>
        public const uint MIP_MTIP = 1u << 7;

        /// <summary>
        /// Machine external interrupt enable / pending (bit 11).
        /// </summary>
        public const uint MIP_MEIP = 1u << 11;

        // ── PMP configuration byte ────────────────────────────────────────

        /// <summary>
        /// Most PMP entries a hart can have, and the default. The spec allows 0, 16 or 64.
        /// </summary>
        public const int PMP_ENTRIES = 64;

        /// <summary>
        /// Most Sdtrig triggers a hart can have here.
        /// </summary>
        public const int MAX_TRIGGERS = 8;

        /// <summary>
        /// pmpcfg R: the entry permits loads.
        /// </summary>
        public const byte PMP_R = 1 << 0;

        /// <summary>
        /// pmpcfg W: the entry permits stores.
        /// </summary>
        public const byte PMP_W = 1 << 1;

        /// <summary>
        /// pmpcfg X: the entry permits instruction fetch.
        /// </summary>
        public const byte PMP_X = 1 << 2;

        /// <summary>
        /// pmpcfg A field (bits 4:3): OFF, TOR, NA4 or NAPOT.
        /// </summary>
        public const byte PMP_A = 0x3 << 3;

        /// <summary>
        /// A = TOR: the entry covers pmpaddr[i-1] up to pmpaddr[i].
        /// </summary>
        public const byte PMP_A_TOR = 1 << 3;

        /// <summary>
        /// A = NA4: the entry covers four bytes.
        /// </summary>
        public const byte PMP_A_NA4 = 2 << 3;

        /// <summary>
        /// A = NAPOT: the entry covers a naturally aligned power-of-two range of 8 bytes or more.
        /// </summary>
        public const byte PMP_A_NAPOT = 3 << 3;

        /// <summary>
        /// pmpcfg L: the entry is locked until reset and also applies to M-mode.
        /// </summary>
        public const byte PMP_L = 1 << 7;

        // ── mcontrol fields (tdata1 when type = 2), RV32 positions ───────

        /// <summary>
        /// tdata1 type field (bits 31:28) holding 2: an mcontrol address match trigger.
        /// </summary>
        public const uint MCONTROL_TYPE = 2u << 28;

        /// <summary>
        /// mcontrol hit: set by the hart when the trigger fires.
        /// </summary>
        public const uint MCONTROL_HIT = 1u << 20;

        /// <summary>
        /// mcontrol match field (bits 10:7).
        /// </summary>
        public const uint MCONTROL_MATCH = 0xFu << 7;

        /// <summary>
        /// mcontrol m: the trigger works in M-mode.
        /// </summary>
        public const uint MCONTROL_M = 1u << 6;

        /// <summary>
        /// mcontrol s: the trigger works in S-mode. Read-only zero on a hart without S-mode.
        /// </summary>
        public const uint MCONTROL_S = 1u << 4;

        /// <summary>
        /// mcontrol u: the trigger works in U-mode.
        /// </summary>
        public const uint MCONTROL_U = 1u << 3;

        /// <summary>
        /// mcontrol execute: match instruction fetch addresses.
        /// </summary>
        public const byte MCONTROL_EXECUTE = 1 << 2;

        /// <summary>
        /// mcontrol store: match store addresses.
        /// </summary>
        public const byte MCONTROL_STORE = 1 << 1;

        /// <summary>
        /// mcontrol load: match load addresses.
        /// </summary>
        public const byte MCONTROL_LOAD = 1 << 0;

        // Fields software can change. Every other bit of these CSRs is read-only zero.
        // mstatus bits a write may change, without and with S-mode. MPP is handled on its own.
        private const uint MstatusWritableM = MSTATUS_MIE | MSTATUS_MPIE | MSTATUS_MPRV | MSTATUS_TW;
        private const uint MstatusWritableS = MstatusWritableM | MSTATUS_SIE | MSTATUS_SPIE | MSTATUS_SPP
            | MSTATUS_SUM | MSTATUS_MXR | MSTATUS_TVM | MSTATUS_TSR;

        // The mstatus fields sstatus shows, and the ones it may write. FS is one of them; VS and
        // XS read 0 here (no V, no custom state), UBE reads 0 (little-endian only), and SD is
        // added on read. FS reads 0 and ignores writes on a hart without F.
        // Internal: the JIT's sstatus translation (CpuRiscV.JitTranslate.cs, EmitJitStatus) uses both.
        internal const uint SstatusWritable = MSTATUS_SIE | MSTATUS_SPIE | MSTATUS_SPP | MSTATUS_SUM | MSTATUS_MXR | MSTATUS_FS;
        internal const uint SstatusView = SstatusWritable;

        private const uint SupervisorInterrupts = MIP_SSIP | MIP_STIP | MIP_SEIP;

        // satp PPN fields: bits 21:0 on RV32, bits 43:0 on RV64.
        private const ulong SatpPpn32 = 0x003F_FFFFul;
        private const ulong SatpPpn64 = 0x0000_0FFF_FFFF_FFFFul;

        // Exceptions medeleg can delegate: every cause this hart raises except environment call
        // from M-mode (bit 11 is read-only zero, Vol II "Machine Trap Delegation Registers").
        // Bit 18 (software check, Zicfilp/Zicfiss) stays read-only zero until this hart raises
        // that exception; QEMU's hart keeps it writable, both are legal (WARL).
        private const ulong MedelegWritable = (1ul << 0) | (1ul << 1) | (1ul << 2) | (1ul << 3) | (1ul << 4) | (1ul << 5)
            | (1ul << 6) | (1ul << 7) | (1ul << 8) | (1ul << 9) | (1ul << 12) | (1ul << 13) | (1ul << 15);
        private const uint MachineInterrupts = MIP_MSIP | MIP_MTIP | MIP_MEIP;
        private const uint CountinhibitWritable = 0b101;   // CY and IR; TM does not exist. The bits of the HPM counters that exist are writable too

        /// <summary>
        /// Constructs a CSR file in its reset state.
        /// </summary>
        public CSRFile()
        {
            Reset();
        }

        /// <summary>
        /// mstatus, the fields in bits 31:0. MIE, MPIE, MPP, MPRV and TW can be set, and with S-mode
        /// also SIE, SPIE, SPP, SUM, MXR, TVM and TSR.
        /// </summary>
        /// <remarks>
        /// RV64 adds read-only fields above bit 31; <see cref="TryRead"/> adds UXL there, so the
        /// trap path can work on this 32-bit store. It lives at a fixed host address for the life
        /// of the CSR file (<see cref="MstatusAddress"/>), where generated code reads and writes it.
        /// </remarks>
        public ref uint Mstatus => ref MemoryMarshal.GetArrayDataReference(_mstatus);

        /// <summary>
        /// The host address of <see cref="Mstatus"/>; it stays the same for the life of the CSR file.
        /// </summary>
        public unsafe nint MstatusAddress => (nint)Unsafe.AsPointer(ref Mstatus);

        /// <summary>
        /// tdata1 of the trigger <see cref="Tselect"/> picks.
        /// </summary>
        public ulong Tdata1 => TriggerTdata1[Tselect];

        /// <summary>
        /// tdata2 of the trigger <see cref="Tselect"/> picks.
        /// </summary>
        public ulong Tdata2 => TriggerTdata2[Tselect];

        /// <summary>
        /// Reads a CSR as a CSR instruction would, after checking the access is legal.
        /// </summary>
        /// <param name="addr">
        /// 12-bit CSR address.
        /// </param>
        /// <param name="priv">
        /// Privilege of the hart (<see cref="CpuStateRiscV.PRIV_U"/> or <see cref="CpuStateRiscV.PRIV_M"/>).
        /// </param>
        /// <param name="write">
        /// True when the instruction will also write the CSR.
        /// </param>
        /// <param name="value">
        /// The value before the instruction, or 0 when the access is illegal.
        /// </param>
        /// <returns>
        /// False when the access raises illegal instruction.
        /// </returns>
        /// <remarks>
        /// Illegal: the CSR does not exist, the hart is below the privilege in bits 9:8, a write to
        /// a read-only CSR, or a U-mode counter read with its mcounteren bit clear
        /// (Vol II sections 2.1.1.11 and "CSR Address Mapping Conventions").
        /// </remarks>
        public bool TryAccess(int addr, byte priv, bool write, out ulong value)
        {
            if (priv < ((addr >> 8) & 0x3) || (write && (addr >> 10) == 0x3))
            {
                value = 0;
                return false;
            }
            // 0xC00-0xC1F and their high halves 0xC80-0xC9F: below M-mode the mcounteren bit is
            // needed, and in U-mode on a hart with S-mode the scounteren bit too.
            if (priv != CpuStateRiscV.PRIV_M && (addr & 0xF60) == 0xC00)
            {
                int bit = addr & 0x1F;
                if (((Mcounteren >> bit) & 1) == 0
                    || (priv == CpuStateRiscV.PRIV_U && HasS && ((Scounteren >> bit) & 1) == 0))
                {
                    value = 0;
                    return false;
                }
            }
            // fflags, frm and fcsr: illegal while mstatus.FS is Off (Vol II "Extension Context
            // Status in mstatus Register"). Without F they do not exist (TryRead says so).
            if ((uint)(addr - FFLAGS) < 3 && (Mstatus & MSTATUS_FS) == 0)
            {
                value = 0;
                return false;
            }
            // Sstc: below M-mode stimecmp needs menvcfg.STCE and mcounteren.TM (bit 1).
            if ((addr == STIMECMP || addr == STIMECMPH) && priv != CpuStateRiscV.PRIV_M
                && ((Menvcfg & MENVCFG_STCE) == 0 || (Mcounteren & 0x2u) == 0))
            {
                value = 0;
                return false;
            }
            // mstatus.TVM: satp is illegal in S-mode.
            if (addr == SATP && priv == CpuStateRiscV.PRIV_S && (Mstatus & MSTATUS_TVM) != 0)
            {
                value = 0;
                return false;
            }
            return TryRead(addr, out value);
        }

        /// <summary>
        /// Reads a CSR without any privilege check, for the debugger, the register view and tests.
        /// </summary>
        /// <param name="addr">
        /// 12-bit CSR address.
        /// </param>
        /// <returns>
        /// The CSR value.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// No CSR exists at <paramref name="addr"/>.
        /// </exception>
        public ulong Read(int addr)
        {
            if (!TryRead(addr, out ulong value))
            {
                throw new InvalidOperationException("CSR 0x" + addr.ToString("X3") + " does not exist.");
            }
            return value;
        }

        /// <summary>
        /// Reads a CSR without any privilege check: the value a debugger shows.
        /// </summary>
        /// <param name="addr">
        /// 12-bit CSR address.
        /// </param>
        /// <param name="value">
        /// The CSR value, or 0 when the CSR does not exist.
        /// </param>
        /// <returns>
        /// False when no CSR exists at <paramref name="addr"/>.
        /// </returns>
        public bool TryRead(int addr, out ulong value)
        {
            if (Xlen == Xlen.Rv64 && Rv32Only(addr))
            {
                value = 0;
                return false;
            }
            if (addr >> 8 == 0x1 && !HasS)
            {
                value = 0;
                return false;   // every S-mode CSR, 0x100-0x1FF
            }
            switch (addr)
            {
                // RV64: UXL (bits 33:32) is read-only 2, U-mode is 64-bit too; SXL (bits 35:34)
                // likewise when there is an S-mode, else 0.
                case MSTATUS:
                    value = Xlen == Xlen.Rv64 ? Mstatus | (2ul << 32) | (HasS ? 2ul << 34 : 0) : Mstatus;
                    value |= StatusDirty();
                    return true;
                case SSTATUS:
                    value = Xlen == Xlen.Rv64 ? (Mstatus & SstatusView) | (2ul << 32) : Mstatus & SstatusView;
                    value |= StatusDirty();
                    return true;
                case FFLAGS: if (!HasF) break; value = Fflags; return true;
                case FRM: if (!HasF) break; value = Frm; return true;
                case FCSR: if (!HasF) break; value = (ulong)((Frm << 5) | Fflags); return true;
                case MEDELEG: if (!HasS) break; value = Medeleg; return true;
                case MIDELEG: if (!HasS) break; value = Mideleg; return true;
                case SIE: value = Mie & Mideleg; return true;
                case SIP: value = Mip & Mideleg; return true;
                case STVEC: value = Stvec; return true;
                case SCOUNTEREN: value = Scounteren; return true;
                case SSCRATCH: value = Sscratch; return true;
                case SEPC: value = Sepc; return true;
                case SCAUSE: value = Scause; return true;
                case STVAL: value = Stval; return true;
                case SATP: value = Satp; return true;
                case SENVCFG: value = LowOrAll(Senvcfg); return true;
                case STIMECMP: if (!HasSstc) break; value = LowOrAll(Stimecmp); return true;
                case STIMECMPH: if (!HasSstc || Xlen == Xlen.Rv64) break; value = Stimecmp >> 32; return true;
                case MENVCFG: value = LowOrAll(Menvcfg); return true;
                case MENVCFGH: value = Menvcfg >> 32; return true;
                case MISA: value = Misa; return true;
                case MIE: value = Mie; return true;
                case MTVEC: value = Mtvec; return true;
                case MCOUNTEREN: value = Mcounteren; return true;
                case MCOUNTINHIBIT: value = Mcountinhibit; return true;
                case MSCRATCH: value = Mscratch; return true;
                case MEPC: value = Mepc; return true;
                case MCAUSE: value = Mcause; return true;
                case MTVAL: value = Mtval; return true;
                case MIP: value = Mip; return true;
                case MHARTID: value = Mhartid; return true;

                // tselect only holds the number of a trigger that exists, so a write of one past
                // the last reads back unchanged and ends the debugger's enumeration (Sdtrig "Enumeration").
                case TSELECT: value = (uint)Tselect; return true;
                case TDATA1: value = TriggerTdata1[Tselect]; return true;
                case TDATA2: value = TriggerTdata2[Tselect]; return true;
                // version 1 (ratified Sdtrig 1.0) in bits 31:24; info bit 2 = type 2 (mcontrol) only.
                case TINFO: value = (1u << 24) | (1u << 2); return true;

                // All fields read-only zero here: big-endian and double trap are not implemented.
                case MSTATUSH:
                // Zero is the spec's "not implemented / non-commercial" value.
                case MVENDORID:
                case MARCHID:
                case MIMPID:
                case MCONFIGPTR:
                    value = 0;
                    return true;

                // RV32 reads the low half here and the high half from the *h CSR; RV64 reads all 64 bits.
                case MCYCLE:
                    value = LowOrAll(Mcycle);
                    return true;
                case MCYCLEH:
                    value = Mcycle >> 32;
                    return true;
                case MINSTRET:
                    value = LowOrAll(Minstret);
                    return true;
                case MINSTRETH:
                    value = Minstret >> 32;
                    return true;

                // Zicntr: read-only shadows of the machine counters. Without it they do not exist.
                case CYCLE: return Shadow(IsaExtensions.Zicntr, LowOrAll(Mcycle), out value);
                case CYCLEH: return Shadow(IsaExtensions.Zicntr, Mcycle >> 32, out value);
                case INSTRET: return Shadow(IsaExtensions.Zicntr, LowOrAll(Minstret), out value);
                case INSTRETH: return Shadow(IsaExtensions.Zicntr, Minstret >> 32, out value);

                // time shadows the platform's mtime, so it exists only when the platform has one.
                case TIME:
                case TIMEH:
                    if (Time == null)
                    {
                        value = 0;
                        return false;
                    }
                    ulong mtime = Time();
                    return Shadow(IsaExtensions.Zicntr, addr == TIME ? LowOrAll(mtime) : mtime >> 32, out value);
            }

            // pmpcfgN holds XLEN/8 entries from entry 4N, the lowest-numbered in bits 7:0: four on
            // RV32, eight on RV64 (where only the even pmpcfg CSRs exist).
            if ((uint)(addr - PMPCFG0) < 16)
            {
                int first = (addr - PMPCFG0) * 4;
                int count = Xlen == Xlen.Rv64 ? 8 : 4;
                value = 0;
                for (int k = 0; k < count; k++)
                {
                    value |= (ulong)PmpCfg[first + k] << (8 * k);
                }
                return true;
            }
            // Grain G = 0 (four bytes), so every pmpaddr bit is stored and reads back as written.
            // An entry the hart does not have stays zero, so it reads zero.
            if ((uint)(addr - PMPADDR0) < PMP_ENTRIES)
            {
                value = PmpAddr[addr - PMPADDR0];
                return true;
            }

            // Ranges: hardware performance counters that never count. No event exists, so the
            // event selectors read zero; a counter that exists holds what software wrote.
            if ((uint)(addr - 0x323) < 29)                  // mhpmevent3-31
            {
                value = 0;
                return true;
            }
            if ((uint)(addr - 0xB03) < 29)                  // mhpmcounter3-31
            {
                value = LowOrAll(Hpm(addr - 0xB03));
                return true;
            }
            if ((uint)(addr - 0xB83) < 29)                  // mhpmcounter3h-31h
            {
                value = Hpm(addr - 0xB83) >> 32;
                return true;
            }
            // Zihpm: the unprivileged shadows of those counters. Without it they do not exist.
            if ((uint)(addr - 0xC03) < 29)                  // hpmcounter3-31
            {
                return Shadow(IsaExtensions.Zihpm, LowOrAll(Hpm(addr - 0xC03)), out value);
            }
            if ((uint)(addr - 0xC83) < 29)                  // hpmcounter3h-31h
            {
                return Shadow(IsaExtensions.Zihpm, Hpm(addr - 0xC83) >> 32, out value);
            }

            value = 0;
            return false;
        }

        /// <summary>
        /// Writes a CSR as a CSR instruction would. Read-only fields keep their value and WARL
        /// fields are made legal.
        /// </summary>
        /// <param name="addr">
        /// 12-bit CSR address. The caller has checked it with <see cref="TryAccess"/>.
        /// </param>
        /// <param name="value">
        /// The value written.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// No CSR exists at <paramref name="addr"/>, or it is read-only.
        /// </exception>
        public void Write(int addr, ulong value)
        {
            if (Xlen == Xlen.Rv64 && Rv32Only(addr))
            {
                throw new InvalidOperationException("CSR 0x" + addr.ToString("X3") + " does not exist on RV64.");
            }
            if (addr >> 8 == 0x1 && !HasS)
            {
                throw new InvalidOperationException("CSR 0x" + addr.ToString("X3") + " does not exist without S-mode.");
            }
            switch (addr)
            {
                case MSTATUS:
                    // MPP is WARL (Vol II section 2.1.1.6.1). 10 is reserved and reads back 11, as
                    // when bit 12 alone decided it; 01 (S) reads back 00 on a hart without S-mode.
                    // Every field above bit 31 (RV64) is read-only.
                    uint mpp = (uint)(value >> MSTATUS_MPP_SHIFT) & 0x3u;
                    if (mpp == 2) mpp = 3;
                    if (mpp == 1 && !HasS) mpp = 0;
                    Mstatus = ((uint)value & _mstatusWritable) | (mpp << MSTATUS_MPP_SHIFT);
                    return;
                case SSTATUS:
                    uint sw = HasF ? SstatusWritable : SstatusWritable & ~MSTATUS_FS;
                    Mstatus = (Mstatus & ~sw) | ((uint)value & sw);
                    return;
                // A write to fcsr or its fields changes floating-point state, so FS becomes Dirty.
                case FFLAGS:
                    Fflags = (byte)(value & 0x1F);
                    Mstatus |= MSTATUS_FS;
                    return;
                case FRM:
                    Frm = (byte)(value & 0x7);
                    Mstatus |= MSTATUS_FS;
                    return;
                case FCSR:
                    Fflags = (byte)(value & 0x1F);
                    Frm = (byte)((value >> 5) & 0x7);
                    Mstatus |= MSTATUS_FS;
                    return;
                case MIE:
                    Mie = (uint)value & (HasS ? MachineInterrupts | SupervisorInterrupts : MachineInterrupts);
                    return;
                case SIE:
                    // Only the delegated bits; the others are read-only zero in sie.
                    Mie = (Mie & ~Mideleg) | ((uint)value & Mideleg);
                    return;
                case MIP:
                    // M-mode software may write SSIP, STIP and the software half of SEIP; MSIP,
                    // MTIP and MEIP come from the platform. Without S-mode nothing is writable.
                    // With menvcfg.STCE set, STIP belongs to the Sstc compare and is read-only.
                    if (!HasS) return;
                    uint softBits = (Menvcfg & MENVCFG_STCE) != 0 ? MIP_SSIP : MIP_SSIP | MIP_STIP;
                    Mip = (Mip & ~softBits) | ((uint)value & softBits);
                    _seipSoftware = ((uint)value & MIP_SEIP) != 0;
                    UpdateSeip();
                    return;
                case SIP:
                    // S-mode may write SSIP only, and only while it is delegated.
                    uint ssip = Mideleg & MIP_SSIP;
                    Mip = (Mip & ~ssip) | ((uint)value & ssip);
                    return;
                case MEDELEG:
                    if (!HasS) break;
                    Medeleg = value & MedelegWritable;
                    return;
                case MIDELEG:
                    if (!HasS) break;
                    Mideleg = (uint)value & SupervisorInterrupts;
                    return;
                case STVEC:
                    Stvec = value & ~0x2ul;
                    return;
                case SCOUNTEREN:
                    Scounteren = (uint)value;
                    return;
                case SSCRATCH:
                    Sscratch = value;
                    return;
                case SEPC:
                    Sepc = value & ~(ulong)IalignMask;
                    return;
                case SCAUSE:
                    Scause = value;
                    return;
                case STVAL:
                    Stval = value;
                    return;
                case SATP:
                    WriteSatp(value);
                    return;
                case SENVCFG:
                    Senvcfg = HasS ? value & ENVCFG_FIOM : 0;
                    return;
                case STIMECMP:
                    if (!HasSstc) break;
                    Stimecmp = Xlen == Xlen.Rv64 ? value : (Stimecmp & 0xFFFF_FFFF_0000_0000ul) | (uint)value;
                    UpdateSupervisorTimer();
                    return;
                case STIMECMPH:
                    if (!HasSstc) break;
                    Stimecmp = (Stimecmp & 0xFFFF_FFFFul) | ((ulong)(uint)value << 32);
                    UpdateSupervisorTimer();
                    return;
                case MENVCFG:
                    // RV64 holds all of menvcfg here; on RV32 this is the low half (FIOM), and
                    // menvcfgh holds the high half (STCE).
                    WriteMenvcfg(Xlen == Xlen.Rv64 ? value : (Menvcfg & 0xFFFF_FFFF_0000_0000ul) | (uint)value);
                    return;
                case MENVCFGH:
                    WriteMenvcfg((Menvcfg & 0xFFFF_FFFFul) | ((ulong)(uint)value << 32));
                    return;
                case MTVEC:
                    // MODE 2 and 3 are reserved; only MODE[0] is stored, so 2 reads back Direct and 3 Vectored.
                    Mtvec = value & ~0x2ul;
                    return;
                case MCOUNTEREN:
                    // 32 bits for both widths.
                    Mcounteren = (uint)value;
                    return;
                case MCOUNTINHIBIT:
                    // Takes effect after this instruction (Vol II section 2.1.1.10): ExecuteOne applies the steps.
                    Mcountinhibit = (uint)value & (CountinhibitWritable | (((1u << HpmCounters) - 1) << 3));
                    CounterWritten |= CounterWrite.Inhibit;
                    return;
                case MSCRATCH:
                    Mscratch = value;
                    return;
                case MEPC:
                    Mepc = value & ~(ulong)IalignMask;
                    return;
                case MCAUSE:
                    Mcause = value;
                    return;
                case MTVAL:
                    Mtval = value;
                    return;
                case MCYCLE:
                    Mcycle = Xlen == Xlen.Rv64 ? value : (Mcycle & 0xFFFF_FFFF_0000_0000ul) | value;
                    CounterWritten |= CounterWrite.Cycle;
                    return;
                case MCYCLEH:
                    Mcycle = (Mcycle & 0xFFFF_FFFFul) | (value << 32);
                    CounterWritten |= CounterWrite.Cycle;
                    return;
                case MINSTRET:
                    Minstret = Xlen == Xlen.Rv64 ? value : (Minstret & 0xFFFF_FFFF_0000_0000ul) | value;
                    CounterWritten |= CounterWrite.Instret;
                    return;
                case MINSTRETH:
                    Minstret = (Minstret & 0xFFFF_FFFFul) | (value << 32);
                    CounterWritten |= CounterWrite.Instret;
                    return;
                case TSELECT:
                    // WARL: a trigger that does not exist leaves tselect as it was.
                    if (value < (ulong)Triggers) Tselect = (int)value;
                    return;
                case TDATA1:
                    WriteTdata1(Tselect, value);
                    return;
                case TDATA2:
                    TriggerTdata2[Tselect] = value;
                    return;
            }

            if ((uint)(addr - PMPCFG0) < 16)
            {
                int first = (addr - PMPCFG0) * 4;
                int count = Xlen == Xlen.Rv64 ? 8 : 4;
                for (int k = 0; k < count; k++)
                {
                    WritePmpCfg(first + k, (byte)(value >> (8 * k)));
                }
                RebuildPmp();
                return;
            }
            if ((uint)(addr - PMPADDR0) < PMP_ENTRIES)
            {
                int i = addr - PMPADDR0;
                // An entry the hart does not have is read-only zero.
                if (i >= PmpEntries) return;
                // Locked: entry i itself, or entry i+1 when it is a locked TOR that uses pmpaddr[i] as its bottom.
                bool locked = (PmpCfg[i] & PMP_L) != 0
                    || (i + 1 < PmpEntries && (PmpCfg[i + 1] & (PMP_L | PMP_A)) == (PMP_L | PMP_A_TOR));
                if (!locked)
                {
                    // RV32 holds address bits 33:2 (32 bits), RV64 bits 55:2 (54 bits); the rest read 0.
                    PmpAddr[i] = value & (Xlen == Xlen.Rv64 ? (1ul << 54) - 1 : 0xFFFF_FFFFul);
                    RebuildPmp();
                }
                return;
            }

            // mhpmcounter3-31: the low CSR replaces the low 32 bits on RV32 and all 64 on RV64,
            // the RV32 high CSR the high 32. Counters that do not exist ignore the write.
            if ((uint)(addr - 0xB03) < 29)
            {
                int k = addr - 0xB03;
                if (k < HpmCounters)
                {
                    HpmCounter[k] = Xlen == Xlen.Rv64 ? value : (HpmCounter[k] & 0xFFFF_FFFF_0000_0000ul) | (uint)value;
                }
                return;
            }
            if ((uint)(addr - 0xB83) < 29)
            {
                int k = addr - 0xB83;
                if (k < HpmCounters)
                {
                    HpmCounter[k] = (HpmCounter[k] & 0xFFFF_FFFFul) | ((ulong)(uint)value << 32);
                }
                return;
            }

            // Existing CSRs whose every field is read-only: the write changes nothing.
            if ((addr >> 10) != 0x3 && TryRead(addr, out _))
            {
                return;
            }
            throw new InvalidOperationException("CSR 0x" + addr.ToString("X3") + " does not exist or is read-only.");
        }

        /// <summary>
        /// Raises machine interrupt lines in mip. Called by the platform (timer, software
        /// interrupt and external interrupt controllers).
        /// </summary>
        /// <param name="mask">
        /// Any of <see cref="MIP_MSIP"/>, <see cref="MIP_MTIP"/>, <see cref="MIP_MEIP"/>.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void SetInterruptPending(uint mask) => Mip |= mask & MachineInterrupts;

        /// <summary>
        /// Lowers machine interrupt lines in mip.
        /// </summary>
        /// <param name="mask">
        /// Any of <see cref="MIP_MSIP"/>, <see cref="MIP_MTIP"/>, <see cref="MIP_MEIP"/>.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void ClearInterruptPending(uint mask) => Mip &= ~(mask & MachineInterrupts);

        /// <summary>
        /// Drives the platform's supervisor external interrupt line, the input that mip.SEIP ORs
        /// with its software-writable bit.
        /// </summary>
        /// <param name="asserted">
        /// True while the interrupt controller asserts the line (on QEMU virt: PLIC context 1).
        /// </param>
        /// <remarks>
        /// On a hart without S-mode the line goes nowhere.
        /// </remarks>
        public void SetSupervisorExternalLine(bool asserted)
        {
            _seipLine = asserted;
            UpdateSeip();
        }

        /// <summary>
        /// The time at which the Sstc compare next makes STIP pending, for the platform to call
        /// <see cref="UpdateSupervisorTimer"/> then.
        /// </summary>
        /// <returns>
        /// stimecmp while menvcfg.STCE is set and STIP is clear; otherwise <see cref="ulong.MaxValue"/>,
        /// because time only moves forward and nothing then waits on it.
        /// </returns>
        /// <remarks>
        /// In the units of <see cref="Time"/> (mtime ticks).
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ulong SupervisorTimerDeadline()
        {
            return (Menvcfg & MENVCFG_STCE) != 0 && (Mip & MIP_STIP) == 0 ? Stimecmp : ulong.MaxValue;
        }

        /// <summary>
        /// Sets STIP from the Sstc compare: pending while time is at or past stimecmp, unsigned.
        /// </summary>
        /// <remarks>
        /// Does nothing while menvcfg.STCE is clear (STIP is then M-mode software's) or without a
        /// platform timer. Called on every write of stimecmp or menvcfg, and by the platform when
        /// time reaches <see cref="SupervisorTimerDeadline"/>.
        /// </remarks>
        public void UpdateSupervisorTimer()
        {
            if ((Menvcfg & MENVCFG_STCE) == 0 || Time == null) return;
            if (Time() >= Stimecmp)
            {
                Mip |= MIP_STIP;
            }
            else
            {
                Mip &= ~MIP_STIP;
            }
        }

        /// <summary>
        /// The value a CSRRS or CSRRC sets or clears bits in, given what it read.
        /// </summary>
        /// <param name="addr">
        /// 12-bit CSR address.
        /// </param>
        /// <param name="read">
        /// The value the instruction read and puts in rd.
        /// </param>
        /// <returns>
        /// <paramref name="read"/>, except that for mip the SEIP bit is the software-writable
        /// bit alone: the platform's line is seen by the read but never written back (Vol II,
        /// "Machine Interrupt Registers").
        /// </returns>
        public ulong ReadModifyWriteBase(int addr, ulong read)
        {
            if (addr != MIP) return read;
            return (read & ~(ulong)MIP_SEIP) | (_seipSoftware ? MIP_SEIP : 0u);
        }

        /// <summary>
        /// Resets every CSR to its reset value.
        /// </summary>
        /// <remarks>
        /// Vol II section 2.1.4: MIE and MPRV are 0, mcause is 0. Other values are left
        /// unspecified by the spec; this hart resets them to 0 (so MPP = U), with counters
        /// counting. The machine sets the reset vector and mtvec.
        /// <see cref="Misa"/> and <see cref="Mhartid"/> are kept: they describe the hart, not its state.
        /// </remarks>
        public void Reset()
        {
            Mstatus = 0;
            Mie = 0;
            Mip = 0;
            Mtvec = 0;
            Mcounteren = 0;
            Mcountinhibit = 0;
            Mscratch = 0;
            Mepc = 0;
            Mcause = 0;
            Mtval = 0;
            Medeleg = 0;
            Mideleg = 0;
            Stvec = 0;
            Sscratch = 0;
            Sepc = 0;
            Scause = 0;
            Stval = 0;
            Satp = 0;   // Bare: the spec requires satp.MODE to reset to Bare
            Menvcfg = 0;
            Senvcfg = 0;
            Stimecmp = 0;
            PagingMode = 0;
            Tlb.Flush();
            Scounteren = 0;
            Fflags = 0;
            Frm = 0;
            _seipSoftware = false;
            _seipLine = false;
            Mcycle = 0;
            Minstret = 0;
            CycleStep = 1;
            InstretStep = 1;
            CounterWritten = 0;
            // The spec only requires A and L to reset to 0; this hart clears every PMP field.
            Array.Clear(PmpCfg);
            Array.Clear(PmpAddr);
            RebuildPmp();
            // Triggers: every mcontrol field resets to 0; type is fixed at 2.
            ClearTriggers();
        }

        /// <summary>
        /// Checks an access against the PMP entries (Vol II section 2.1.7.1.3).
        /// </summary>
        /// <param name="address">
        /// Physical address of the first byte.
        /// </param>
        /// <param name="size">
        /// Number of bytes: 1, 2, 4 or 8.
        /// </param>
        /// <param name="priv">
        /// Effective privilege of the access.
        /// </param>
        /// <param name="permission">
        /// <see cref="PMP_R"/>, <see cref="PMP_W"/> or <see cref="PMP_X"/>.
        /// </param>
        /// <returns>
        /// True when the access may go ahead; false means an access fault.
        /// </returns>
        /// <remarks>
        /// The lowest-numbered entry that matches any byte decides, and it must match every byte.
        /// With no match, M-mode is allowed, and S-mode and U-mode are not while at least one
        /// entry is implemented; a hart with no PMP entries allows them.
        /// </remarks>
        public bool PmpAllows(ulong address, int size, byte priv, byte permission)
        {
            // An access inside one 4 KiB page takes the page's remembered answer when it has one.
            ulong page = address >> PmpPageShift;
            if (((address + (ulong)size - 1) >> PmpPageShift) == page)
            {
                int slot = (priv << PmpPageCacheBits) | (int)(page & PmpPageCacheMask);
                if (_pmpPageTag[slot] == page + 1)
                {
                    return (_pmpPagePerm[slot] & permission) != 0;
                }
                if (PmpPagePermissions(page, priv, out byte perms))
                {
                    _pmpPageTag[slot] = page + 1;
                    _pmpPagePerm[slot] = perms;
                    return (perms & permission) != 0;
                }
            }

            ulong end = address + (ulong)size;
            int n = PmpActiveEntries;
            for (int i = 0; i < n; i++)
            {
                ulong lo = _pmpLo[i], hi = _pmpHi[i];
                if (address >= hi || end <= lo)
                {
                    continue;   // no byte in this entry
                }
                if (address < lo || end > hi)
                {
                    return false;   // only some of the bytes
                }
                byte cfg = PmpCfg[i];
                if (priv == CpuStateRiscV.PRIV_M && (cfg & PMP_L) == 0)
                {
                    return true;
                }
                return (cfg & permission) != 0;
            }
            return priv == CpuStateRiscV.PRIV_M || PmpEntries == 0;
        }

        /// <summary>
        /// True when PMP gives every byte of one 4 KiB page the same answer at
        /// <paramref name="priv"/>, and that answer allows <paramref name="permission"/>.
        /// </summary>
        /// <param name="page">
        /// Physical page number (the address shifted right by 12).
        /// </param>
        /// <param name="priv">
        /// Privilege of the access.
        /// </param>
        /// <param name="permission">
        /// <see cref="PMP_R"/>, <see cref="PMP_W"/> or <see cref="PMP_X"/>.
        /// </param>
        /// <returns>
        /// False when an entry covers only part of the page, or when the page's answer refuses.
        /// </returns>
        internal bool PmpPageAllows(ulong page, byte priv, byte permission)
        {
            return PmpPagePermissions(page, priv, out byte perms) && (perms & permission) != 0;
        }

        // The R, W and X an access at priv gets anywhere in one page, when the walk in PmpAllows
        // gives every access in it the same answer: the first entry that touches the page covers
        // all of it, or no entry touches it. False when an entry covers only part of the page;
        // those accesses take the walk.
        private bool PmpPagePermissions(ulong page, byte priv, out byte perms)
        {
            ulong lo = page << PmpPageShift;
            ulong hi = lo + (1ul << PmpPageShift);
            int n = PmpActiveEntries;
            for (int i = 0; i < n; i++)
            {
                if (lo >= _pmpHi[i] || hi <= _pmpLo[i]) continue;
                if (lo < _pmpLo[i] || hi > _pmpHi[i])
                {
                    perms = 0;
                    return false;
                }
                byte cfg = PmpCfg[i];
                perms = priv == CpuStateRiscV.PRIV_M && (cfg & PMP_L) == 0
                    ? (byte)(PMP_R | PMP_W | PMP_X)
                    : (byte)(cfg & (PMP_R | PMP_W | PMP_X));
                return true;
            }
            perms = priv == CpuStateRiscV.PRIV_M || PmpEntries == 0 ? (byte)(PMP_R | PMP_W | PMP_X) : (byte)0;
            return true;
        }

        /// <summary>
        /// Sets what describes the hart: its width, misa and extensions.
        /// </summary>
        /// <param name="xlen">
        /// <see cref="Xlen.Rv32"/> or <see cref="Xlen.Rv64"/>.
        /// </param>
        /// <param name="misa">
        /// The misa value.
        /// </param>
        /// <param name="extensions">
        /// The extension flags.
        /// </param>
        /// <remarks>
        /// Called by the CPU when it is built and on reset. The trigger's type field moves with the width.
        /// </remarks>
        public void Configure(Xlen xlen, ulong misa, IsaExtensions extensions)
        {
            Xlen = xlen;
            InterruptBit = xlen == Xlen.Rv64 ? 1ul << 63 : 1ul << 31;
            Misa = misa;
            Extensions = extensions;
            HasS = (extensions & IsaExtensions.S) != 0;
            HasF = (extensions & IsaExtensions.F) != 0;
            HasSstc = HasS && (extensions & IsaExtensions.Sstc) != 0;
            // Reset value of menvcfg.ADUE: 1 with S-mode (see Menvcfg). Configure runs only when
            // the CPU is built and on reset, so this never undoes a write.
            Menvcfg = HasS ? MENVCFG_ADUE : 0;
            _mstatusWritable = (HasS ? MstatusWritableS : MstatusWritableM) | (HasF ? MSTATUS_FS : 0);
            IalignMask = (extensions & IsaExtensions.C) != 0 ? 0x1u : 0x3u;
            for (int i = 0; i < Triggers; i++)
            {
                WriteTdata1(i, TriggerTdata1[i]);
            }
        }

        /// <summary>
        /// Sets how many PMP entries the hart has and clears the ones it no longer has.
        /// </summary>
        /// <param name="entries">
        /// 0, 16 or 64: the counts the privileged spec allows (Vol II section 3.7.1).
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="entries"/> is not 0, 16 or 64.
        /// </exception>
        public void SetPmpEntries(int entries)
        {
            if (entries != 0 && entries != 16 && entries != PMP_ENTRIES)
            {
                throw new ArgumentOutOfRangeException(nameof(entries), entries, "A hart has 0, 16 or 64 PMP entries.");
            }
            PmpEntries = entries;
            for (int i = entries; i < PMP_ENTRIES; i++)
            {
                PmpCfg[i] = 0;
                PmpAddr[i] = 0;
            }
            RebuildPmp();
        }

        /// <summary>
        /// Sets how many Sdtrig triggers the hart has and clears them all.
        /// </summary>
        /// <param name="triggers">
        /// 1 to <see cref="MAX_TRIGGERS"/>.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="triggers"/> is outside 1 to <see cref="MAX_TRIGGERS"/>.
        /// </exception>
        public void SetTriggers(int triggers)
        {
            if (triggers < 1 || triggers > MAX_TRIGGERS)
            {
                throw new ArgumentOutOfRangeException(nameof(triggers), triggers, "Sdtrig: 1 to " + MAX_TRIGGERS + " triggers.");
            }
            Triggers = triggers;
            ClearTriggers();
        }

        /// <summary>
        /// Sets how many of mhpmcounter3-31 exist, from counter 3 up, and clears them all.
        /// </summary>
        /// <param name="counters">
        /// 0 to 29.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="counters"/> is outside 0 to 29.
        /// </exception>
        public void SetHpmCounters(int counters)
        {
            if ((uint)counters > 29)
            {
                throw new ArgumentOutOfRangeException(nameof(counters), counters, "mhpmcounter3-31: 0 to 29 counters.");
            }
            HpmCounters = counters;
            Array.Clear(HpmCounter);
        }

        /// <summary>
        /// Applies a write to mcountinhibit once the writing instruction has been counted.
        /// </summary>
        internal void ApplyCountinhibit()
        {
            CycleStep = (Mcountinhibit & 0b001) != 0 ? 0ul : 1ul;
            InstretStep = (Mcountinhibit & 0b100) != 0 ? 0ul : 1ul;
        }

        // mip.SEIP = software bit OR platform line; only on a hart with S-mode.
        private void UpdateSeip()
        {
            bool seip = HasS && (_seipSoftware || _seipLine);
            Mip = seip ? Mip | MIP_SEIP : Mip & ~MIP_SEIP;
        }

        // satp is WARL on MODE: a write naming a mode this hart does not translate with changes
        // nothing at all (Vol II, "Supervisor Address Translation and Protection Register").
        // RV32 has Bare and Sv32; RV64 has Bare and Sv39 (Sv48 and Sv57 are not implemented).
        // ASIDLEN is 0, so the ASID field always reads 0. Every accepted write empties the
        // translation cache, which the spec allows: it never asks for less flushing.
        private void WriteSatp(ulong value)
        {
            byte mode;
            if (Xlen == Xlen.Rv64)
            {
                mode = (byte)(value >> 60);
                if (mode != 0 && mode != SATP_MODE_SV39) return;
                Satp = ((ulong)mode << 60) | (value & SatpPpn64);
            }
            else
            {
                mode = (byte)((value >> 31) & 1);
                Satp = ((ulong)mode << 31) | (value & SatpPpn32);
            }
            PagingMode = mode;
            Tlb.Flush();
        }

        // An unprivileged counter CSR exists only with its extension; a missing one reads 0.
        private bool Shadow(IsaExtensions extension, ulong source, out ulong value)
        {
            bool exists = (Extensions & extension) != 0;
            value = exists ? source : 0;
            return exists;
        }

        // mhpmcounter(3 + k), or 0 when that counter does not exist.
        private ulong Hpm(int k) => k < HpmCounters ? HpmCounter[k] : 0ul;

        // A 64-bit counter as its low CSR shows it: the low 32 bits on RV32, all 64 on RV64.
        private ulong LowOrAll(ulong counter) => Xlen == Xlen.Rv64 ? counter : (uint)counter;

        // CSRs that exist only on RV32, because RV64 holds the whole value in one CSR: the high
        // halves (0xB80-0xB9F, 0xC80-0xC9F, mstatush, menvcfgh) and the odd pmpcfg CSRs.
        // mstatus.SD: read-only, set when FS (or VS, XS, which are always 0 here) is Dirty.
        // Bit 31 on RV32, bit 63 on RV64.
        private ulong StatusDirty()
        {
            if ((Mstatus & MSTATUS_FS) != MSTATUS_FS)
            {
                return 0;
            }
            return Xlen == Xlen.Rv64 ? 1ul << 63 : MSTATUS_SD32;
        }

        // menvcfg: FIOM and ADUE with S-mode, STCE with Sstc. Setting STCE hands STIP to the compare.
        private void WriteMenvcfg(ulong value)
        {
            ulong writable = (HasS ? ENVCFG_FIOM | MENVCFG_ADUE : 0) | (HasSstc ? MENVCFG_STCE : 0);
            Menvcfg = value & writable;
            UpdateSupervisorTimer();
        }

        private static bool Rv32Only(int addr)
        {
            return (addr & 0xFE0) == 0xB80
                || (addr & 0xFE0) == 0xC80
                || addr == MSTATUSH
                || addr == MENVCFGH
                || addr == STIMECMPH
                || ((uint)(addr - PMPCFG0) < 16 && (addr & 1) != 0);
        }

        // mcontrol is WARL. Kept: hit, match 0 (equal), 2 (greater or equal) and 3 (less than), m, u,
        // execute, store, load, and s on a hart with S-mode. Fixed at 0: dmode (no Debug Mode),
        // maskmax (no NAPOT match), select (address only), timing (before), sizelo and sizehi (any
        // size), action (breakpoint exception only), chain (every trigger stands alone), s without S-mode.
        // type is 2, in bits XLEN-1:XLEN-4. Writing 0 leaves a disabled type 2 trigger.
        private void WriteTdata1(int i, ulong value)
        {
            uint low = (uint)value;
            uint match = low & MCONTROL_MATCH;
            if (match != (0u << 7) && match != (2u << 7) && match != (3u << 7))
            {
                match = 0;
            }
            uint modes = MCONTROL_M | MCONTROL_U | (HasS ? MCONTROL_S : 0u);
            ulong type = Xlen == Xlen.Rv64 ? 2ul << 60 : MCONTROL_TYPE;
            TriggerTdata1[i] = type | (low & (MCONTROL_HIT | modes)) | match
                | (low & (uint)(MCONTROL_EXECUTE | MCONTROL_STORE | MCONTROL_LOAD));
            RebuildTriggerArm();
        }

        // Every trigger back to a disabled type 2 with tdata2 = 0, and tselect to 0.
        private void ClearTriggers()
        {
            Tselect = 0;
            Array.Clear(TriggerTdata2);
            for (int i = 0; i < MAX_TRIGGERS; i++)
            {
                WriteTdata1(i, 0);
            }
        }

        // ORs the execute, store and load bits of every trigger that matches in some mode.
        private void RebuildTriggerArm()
        {
            uint modes = MCONTROL_M | MCONTROL_U | (HasS ? MCONTROL_S : 0u);
            byte arm = _dataWatch != null ? (byte)(MCONTROL_STORE | MCONTROL_LOAD) : (byte)0;
            for (int i = 0; i < Triggers; i++)
            {
                ulong t = TriggerTdata1[i];
                if ((t & modes) != 0)
                {
                    arm |= (byte)(t & (MCONTROL_EXECUTE | MCONTROL_STORE | MCONTROL_LOAD));
                }
            }
            TriggerArm = arm;
        }

        // A locked entry ignores the write. Bits 6:5 are read-only zero, and R=0 W=1 is reserved:
        // this hart clears W (the spec leaves the legal value to the hart).
        private void WritePmpCfg(int i, byte value)
        {
            // Locked, or an entry the hart does not have (read-only zero).
            if ((PmpCfg[i] & PMP_L) != 0 || i >= PmpEntries)
            {
                return;
            }
            value &= PMP_L | PMP_A | PMP_X | PMP_W | PMP_R;
            if ((value & (PMP_R | PMP_W)) == PMP_W)
            {
                value &= unchecked((byte)~PMP_W);
            }
            PmpCfg[i] = value;
        }

        // Works out each entry's byte range after a PMP write, so the access check is two compares per entry.
        private void RebuildPmp()
        {
            Array.Clear(_pmpPageTag);
            Tlb.ForgetFetchPage();
            int active = 0;
            bool locksMachine = false;
            for (int i = 0; i < PMP_ENTRIES; i++)
            {
                byte cfg = PmpCfg[i];
                ulong addr = PmpAddr[i];
                ulong lo = 0, hi = 0;
                switch (cfg & PMP_A)
                {
                    case PMP_A_TOR:
                        // pmpaddr[i-1] <= y < pmpaddr[i]; entry 0 starts at 0. An empty range matches nothing.
                        lo = i == 0 ? 0 : (ulong)PmpAddr[i - 1] << 2;
                        hi = addr << 2;
                        if (lo >= hi)
                        {
                            lo = hi = 0;
                        }
                        break;
                    case PMP_A_NA4:
                        lo = addr << 2;
                        hi = lo + 4;
                        break;
                    case PMP_A_NAPOT:
                        // t trailing ones give a 2^(t+3)-byte range: ones = the trailing ones plus the zero above them.
                        ulong ones = addr ^ (addr + 1);
                        lo = (addr & ~ones) << 2;
                        hi = lo + ((ones + 1) << 2);
                        break;
                }
                _pmpLo[i] = lo;
                _pmpHi[i] = hi;
                if ((cfg & PMP_A) != 0)
                {
                    active = i + 1;
                    locksMachine |= (cfg & PMP_L) != 0;
                }
            }
            PmpActiveEntries = active;
            PmpLocksMachine = locksMachine;
        }

        /// <summary>
        /// Bits of <see cref="CounterWritten"/>.
        /// </summary>
        public static class CounterWrite
        {
            /// <summary>
            /// mcycle or mcycleh was written.
            /// </summary>
            public const byte Cycle = 1;

            /// <summary>
            /// minstret or minstreth was written.
            /// </summary>
            public const byte Instret = 2;

            /// <summary>
            /// mcountinhibit was written.
            /// </summary>
            public const byte Inhibit = 4;
        }
    }
}
