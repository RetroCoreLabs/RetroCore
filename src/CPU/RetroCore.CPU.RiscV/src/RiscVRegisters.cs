//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;

namespace RetroCore.CPU.RiscV;

/// <summary>
/// RISC-V registers, dual-surface: the hot path uses <see cref="State"/>, the debugger uses
/// the <c>[Register]</c>-decorated properties.
/// </summary>
/// <remarks>
/// The hot path stores every architectural register in <see cref="State"/> (mutable struct,
/// public fields, zero accessor overhead). The debugger / UI / register-info reflection
/// surface is the <c>[Register]</c>-decorated properties on this class, which are thin
/// pass-throughs that read and write the struct fields directly.
/// <para>Instruction handlers on the hot path access the struct directly via
/// <c>ref CpuStateRiscV</c>; the properties exist so the debugger can find
/// every architectural register through a uniform reflection-driven API.</para>
/// <para>The x registers, the PC and most CSRs are XLEN bits wide. Their properties are
/// ulong and leave BitWidth at 0; <see cref="GetRegisterInfo"/> shows them as 32 bits on
/// RV32 and 64 bits on RV64. On RV32 a property reads the low half of the 64-bit slot and
/// writes a value sign-extended, which is the form RV32 keeps in <see cref="State"/>.</para>
/// </remarks>
[RegisterGroup("Core", "== Program Counter ==", 1)]
[RegisterGroup("Integer", "== Integer Registers x0-x31 ==", 2)]
[RegisterGroup("CSR", "== Machine-Mode CSRs ==", 3)]
public class RiscVRegisters : RegistersBase
{
    // Names of the registers that are XLEN bits wide, found once from the [Register] attributes
    // that leave BitWidth at 0. GetRegisterInfo shows them as 32 bits on RV32.
    private static string[]? s_xlenWide;

    /// <summary>Hot-path state — public mutable struct, public fields.</summary>
    public CpuStateRiscV State;

    /// <summary>Default constructor — the owning <see cref="CpuRiscV"/> populates <see cref="State"/> immediately after construction.</summary>
    public RiscVRegisters()
    {
    }

    // ── Core ──────────────────────────────────────────────────
    // ProgramCounter is declared before PC on purpose: a register watch looks registers up by
    // name and takes the first property that matches, and that must be the XLEN-wide one.

    /// <summary>
    /// Program Counter, XLEN bits.
    /// </summary>
    [Register("PC", Group = "Core", DisplayOrder = 0, Description = "Program Counter",
             IsPC = true, IsAddressRegister = true)]
    public ulong ProgramCounter { get => Low(State.PC); set => State.PC = Is64 ? value : (uint)value; }

    /// <summary>
    /// Program Counter, low 32 bits.
    /// </summary>
    /// <remarks>
    /// The base class contract is 32 bits. The full value, 64 bits on RV64, is <see cref="ProgramCounter"/>.
    /// The base property carries a visible "PC" register attribute; this one replaces it with a
    /// hidden one, so the debugger shows <see cref="ProgramCounter"/> only.
    /// </remarks>
    [Register("PC", Group = "Core", DisplayOrder = 0, Description = "Program Counter, low 32 bits",
             IsPC = true, IsAddressRegister = true, IsVisible = false)]
    public override uint PC { get => (uint)State.PC; set => State.PC = value; }

    /// <summary>FLAGS alias — RISC-V has no flags register; alias to mstatus for the generic debugger UI.</summary>
    /// <remarks>
    /// The low 32 bits only: on RV64 the read-only UXL field (bits 33:32) is left out.
    /// </remarks>
    public override uint FLAGS
    {
        get => (uint)Csr(CSRFile.MSTATUS);
        set => SetCsr(CSRFile.MSTATUS, value);
    }

    // True when the hart runs RV64. Before the CPU configures the CSR file it is RV32.
    private bool Is64 => State.Csrs != null && State.Csrs.Xlen == Xlen.Rv64;

    // ── Integer registers (ABI names per RISC-V calling convention) ──

    /// <summary>x0 — hardwired zero.</summary>
    [Register("zero", Group = "Integer", DisplayOrder = 0, Description = "x0 — hardwired zero", IsReadOnly = true)]
    public ulong X0 { get => 0; set { /* writes discarded */ } }

    /// <summary>x1 — return address.</summary>
    [Register("ra", Group = "Integer", DisplayOrder = 1, Description = "x1 — return address (link register)", ShowInTrace = true, TraceOrder = 0)]
    public ulong X1 { get => Low(State.X1); set => State.X1 = Sext(value); }

    /// <summary>x2 — stack pointer.</summary>
    [Register("sp", Group = "Integer", DisplayOrder = 2, Description = "x2 — stack pointer", ShowInTrace = true, TraceOrder = 1)]
    public ulong X2 { get => Low(State.X2); set => State.X2 = Sext(value); }

    /// <summary>x3 — global pointer.</summary>
    [Register("gp", Group = "Integer", DisplayOrder = 3, Description = "x3 — global pointer", ShowInTrace = true, TraceOrder = 2)]
    public ulong X3 { get => Low(State.X3); set => State.X3 = Sext(value); }

    /// <summary>x4 — thread pointer.</summary>
    [Register("tp", Group = "Integer", DisplayOrder = 4, Description = "x4 — thread pointer", ShowInTrace = true, TraceOrder = 3)]
    public ulong X4 { get => Low(State.X4); set => State.X4 = Sext(value); }

    /// <summary>x5 — temporary register t0.</summary>
    [Register("t0", Group = "Integer", DisplayOrder = 5, Description = "x5 — temporary t0")]
    public ulong X5 { get => Low(State.X5); set => State.X5 = Sext(value); }

    /// <summary>x6 — temporary register t1.</summary>
    [Register("t1", Group = "Integer", DisplayOrder = 6, Description = "x6 — temporary t1")]
    public ulong X6 { get => Low(State.X6); set => State.X6 = Sext(value); }

    /// <summary>x7 — temporary register t2.</summary>
    [Register("t2", Group = "Integer", DisplayOrder = 7, Description = "x7 — temporary t2")]
    public ulong X7 { get => Low(State.X7); set => State.X7 = Sext(value); }

    /// <summary>x8 — saved register s0 / frame pointer.</summary>
    [Register("s0", Group = "Integer", DisplayOrder = 8, Description = "x8 — saved s0 / frame pointer")]
    public ulong X8 { get => Low(State.X8); set => State.X8 = Sext(value); }

    /// <summary>x9 — saved register s1.</summary>
    [Register("s1", Group = "Integer", DisplayOrder = 9, Description = "x9 — saved s1")]
    public ulong X9 { get => Low(State.X9); set => State.X9 = Sext(value); }

    /// <summary>x10 — argument / return a0.</summary>
    [Register("a0", Group = "Integer", DisplayOrder = 10, Description = "x10 — argument / return a0", ShowInTrace = true, TraceOrder = 4)]
    public ulong X10 { get => Low(State.X10); set => State.X10 = Sext(value); }

    /// <summary>x11 — argument / return a1.</summary>
    [Register("a1", Group = "Integer", DisplayOrder = 11, Description = "x11 — argument / return a1", ShowInTrace = true, TraceOrder = 5)]
    public ulong X11 { get => Low(State.X11); set => State.X11 = Sext(value); }

    /// <summary>x12 — argument a2.</summary>
    [Register("a2", Group = "Integer", DisplayOrder = 12, Description = "x12 — argument a2", ShowInTrace = true, TraceOrder = 6)]
    public ulong X12 { get => Low(State.X12); set => State.X12 = Sext(value); }

    /// <summary>x13 — argument a3.</summary>
    [Register("a3", Group = "Integer", DisplayOrder = 13, Description = "x13 — argument a3", ShowInTrace = true, TraceOrder = 7)]
    public ulong X13 { get => Low(State.X13); set => State.X13 = Sext(value); }

    /// <summary>x14 — argument a4.</summary>
    [Register("a4", Group = "Integer", DisplayOrder = 14, Description = "x14 — argument a4", ShowInTrace = true, TraceOrder = 8)]
    public ulong X14 { get => Low(State.X14); set => State.X14 = Sext(value); }

    /// <summary>x15 — argument a5.</summary>
    [Register("a5", Group = "Integer", DisplayOrder = 15, Description = "x15 — argument a5", ShowInTrace = true, TraceOrder = 9)]
    public ulong X15 { get => Low(State.X15); set => State.X15 = Sext(value); }

    /// <summary>x16 — argument a6.</summary>
    [Register("a6", Group = "Integer", DisplayOrder = 16, Description = "x16 — argument a6", ShowInTrace = true, TraceOrder = 10)]
    public ulong X16 { get => Low(State.X16); set => State.X16 = Sext(value); }

    /// <summary>x17 — argument a7.</summary>
    [Register("a7", Group = "Integer", DisplayOrder = 17, Description = "x17 — argument a7", ShowInTrace = true, TraceOrder = 11)]
    public ulong X17 { get => Low(State.X17); set => State.X17 = Sext(value); }

    /// <summary>x18 — saved s2.</summary>
    [Register("s2", Group = "Integer", DisplayOrder = 18, Description = "x18 — saved s2")]
    public ulong X18 { get => Low(State.X18); set => State.X18 = Sext(value); }

    /// <summary>x19 — saved s3.</summary>
    [Register("s3", Group = "Integer", DisplayOrder = 19, Description = "x19 — saved s3")]
    public ulong X19 { get => Low(State.X19); set => State.X19 = Sext(value); }

    /// <summary>x20 — saved s4.</summary>
    [Register("s4", Group = "Integer", DisplayOrder = 20, Description = "x20 — saved s4")]
    public ulong X20 { get => Low(State.X20); set => State.X20 = Sext(value); }

    /// <summary>x21 — saved s5.</summary>
    [Register("s5", Group = "Integer", DisplayOrder = 21, Description = "x21 — saved s5")]
    public ulong X21 { get => Low(State.X21); set => State.X21 = Sext(value); }

    /// <summary>x22 — saved s6.</summary>
    [Register("s6", Group = "Integer", DisplayOrder = 22, Description = "x22 — saved s6")]
    public ulong X22 { get => Low(State.X22); set => State.X22 = Sext(value); }

    /// <summary>x23 — saved s7.</summary>
    [Register("s7", Group = "Integer", DisplayOrder = 23, Description = "x23 — saved s7")]
    public ulong X23 { get => Low(State.X23); set => State.X23 = Sext(value); }

    /// <summary>x24 — saved s8.</summary>
    [Register("s8", Group = "Integer", DisplayOrder = 24, Description = "x24 — saved s8")]
    public ulong X24 { get => Low(State.X24); set => State.X24 = Sext(value); }

    /// <summary>x25 — saved s9.</summary>
    [Register("s9", Group = "Integer", DisplayOrder = 25, Description = "x25 — saved s9")]
    public ulong X25 { get => Low(State.X25); set => State.X25 = Sext(value); }

    /// <summary>x26 — saved s10.</summary>
    [Register("s10", Group = "Integer", DisplayOrder = 26, Description = "x26 — saved s10")]
    public ulong X26 { get => Low(State.X26); set => State.X26 = Sext(value); }

    /// <summary>x27 — saved s11.</summary>
    [Register("s11", Group = "Integer", DisplayOrder = 27, Description = "x27 — saved s11")]
    public ulong X27 { get => Low(State.X27); set => State.X27 = Sext(value); }

    /// <summary>x28 — temporary t3.</summary>
    [Register("t3", Group = "Integer", DisplayOrder = 28, Description = "x28 — temporary t3")]
    public ulong X28 { get => Low(State.X28); set => State.X28 = Sext(value); }

    /// <summary>x29 — temporary t4.</summary>
    [Register("t4", Group = "Integer", DisplayOrder = 29, Description = "x29 — temporary t4")]
    public ulong X29 { get => Low(State.X29); set => State.X29 = Sext(value); }

    /// <summary>x30 — temporary t5.</summary>
    [Register("t5", Group = "Integer", DisplayOrder = 30, Description = "x30 — temporary t5")]
    public ulong X30 { get => Low(State.X30); set => State.X30 = Sext(value); }

    /// <summary>x31 — temporary t6.</summary>
    [Register("t6", Group = "Integer", DisplayOrder = 31, Description = "x31 — temporary t6")]
    public ulong X31 { get => Low(State.X31); set => State.X31 = Sext(value); }

    // ── Machine-Mode CSRs ─────────────────────────────────────
    /// <summary>mstatus — machine status register.</summary>
    [Register("mstatus", Group = "CSR", DisplayOrder = 0, Description = "Machine status", IsFlagsRegister = true)]
    public ulong MStatus { get => Csr(CSRFile.MSTATUS); set => SetCsr(CSRFile.MSTATUS, value); }

    /// <summary>mtvec — machine trap-vector base.</summary>
    [Register("mtvec", Group = "CSR", DisplayOrder = 1, Description = "Machine trap-vector base")]
    public ulong MTVec { get => Csr(CSRFile.MTVEC); set => SetCsr(CSRFile.MTVEC, value); }

    /// <summary>mepc — machine exception PC.</summary>
    [Register("mepc", Group = "CSR", DisplayOrder = 2, Description = "Machine exception PC", IsAddressRegister = true)]
    public ulong MEpc { get => Csr(CSRFile.MEPC); set => SetCsr(CSRFile.MEPC, value); }

    /// <summary>mcause — machine trap cause.</summary>
    [Register("mcause", Group = "CSR", DisplayOrder = 3, Description = "Machine trap cause")]
    public ulong MCause { get => Csr(CSRFile.MCAUSE); set => SetCsr(CSRFile.MCAUSE, value); }

    /// <summary>mtval — machine bad address / instruction.</summary>
    [Register("mtval", Group = "CSR", DisplayOrder = 4, Description = "Machine trap value")]
    public ulong MTVal { get => Csr(CSRFile.MTVAL); set => SetCsr(CSRFile.MTVAL, value); }

    /// <summary>mie — machine interrupt enable.</summary>
    [Register("mie", Group = "CSR", DisplayOrder = 5, Description = "Machine interrupt enable")]
    public ulong MIE_ { get => Csr(CSRFile.MIE); set => SetCsr(CSRFile.MIE, value); }

    /// <summary>mip — machine interrupt pending. The platform drives it; software writes change nothing.</summary>
    [Register("mip", Group = "CSR", DisplayOrder = 6, Description = "Machine interrupt pending (driven by the platform)", IsReadOnly = true)]
    public ulong MIP_ { get => Csr(CSRFile.MIP); set { /* read-only */ } }

    /// <summary>mscratch — machine scratch register.</summary>
    [Register("mscratch", Group = "CSR", DisplayOrder = 7, Description = "Machine scratch")]
    public ulong MScratch { get => Csr(CSRFile.MSCRATCH); set => SetCsr(CSRFile.MSCRATCH, value); }

    /// <summary>mhartid — hardware thread ID.</summary>
    [Register("mhartid", Group = "CSR", DisplayOrder = 8, Description = "Hart ID", IsReadOnly = true)]
    public ulong MHartId { get => Csr(CSRFile.MHARTID); set { /* read-only */ } }

    /// <summary>misa — ISA and extensions encoding. Read-only on this hart: the CPU level sets it.</summary>
    [Register("misa", Group = "CSR", DisplayOrder = 9, Description = "ISA / extensions (set by the CPU level)", IsReadOnly = true)]
    public ulong MIsa { get => Csr(CSRFile.MISA); set { /* read-only */ } }

    // The rest of the CSRs that hold state. Left out because they always read 0 on this hart:
    // mstatush, menvcfg(h), mconfigptr, mhpmcounter/mhpmevent. The PMP CSRs are at the end.

    /// <summary>Privilege mode the hart runs in: 0 = U, 1 = S, 3 = M.</summary>
    [Register("priv", Group = "CSR", DisplayOrder = 10, Description = "Privilege mode: 0 = U, 1 = S, 3 = M", IsReadOnly = true, BitWidth = 8)]
    public byte Priv { get => State.PrivMode; set { /* read-only: MRET, SRET and traps change it */ } }

    /// <summary>mcounteren — which counters U-mode may read.</summary>
    [Register("mcounteren", Group = "CSR", DisplayOrder = 11, Description = "Counters U-mode may read (CY, TM, IR bits)", BitWidth = 32)]
    public uint MCounterEn { get => (uint)Csr(CSRFile.MCOUNTEREN); set => SetCsr(CSRFile.MCOUNTEREN, value); }

    /// <summary>mcountinhibit — stops mcycle (CY) and minstret (IR).</summary>
    [Register("mcountinhibit", Group = "CSR", DisplayOrder = 12, Description = "Counter inhibit (CY, IR)", BitWidth = 32)]
    public uint MCountInhibit
    {
        get => (uint)Csr(CSRFile.MCOUNTINHIBIT);
        set
        {
            // A debugger write is not an instruction: the new steps apply at once, not after one.
            if (State.Csrs == null) return;
            State.Csrs.Write(CSRFile.MCOUNTINHIBIT, value);
            State.Csrs.CounterWritten &= unchecked((byte)~CSRFile.CounterWrite.Inhibit);
            State.Csrs.ApplyCountinhibit();
        }
    }

    /// <summary>mcycle — cycles counted, 64 bits.</summary>
    [Register("mcycle", Group = "CSR", DisplayOrder = 13, Description = "Cycle counter", BitWidth = 64)]
    public ulong MCycle
    {
        // Set the field: CSRFile.Write would mark "written by this instruction" and skip the next count.
        get => State.Csrs != null ? State.Csrs.Mcycle : 0ul;
        set { if (State.Csrs != null) State.Csrs.Mcycle = value; }
    }

    /// <summary>minstret — instructions retired, 64 bits.</summary>
    [Register("minstret", Group = "CSR", DisplayOrder = 14, Description = "Instructions retired", BitWidth = 64)]
    public ulong MInstret
    {
        get => State.Csrs != null ? State.Csrs.Minstret : 0ul;
        set { if (State.Csrs != null) State.Csrs.Minstret = value; }
    }

    /// <summary>mvendorid — vendor ID; 0, not a commercial implementation.</summary>
    [Register("mvendorid", Group = "CSR", DisplayOrder = 15, Description = "Vendor ID", IsReadOnly = true, BitWidth = 32)]
    public uint MVendorId { get => (uint)Csr(CSRFile.MVENDORID); set { /* read-only */ } }

    /// <summary>marchid — architecture ID.</summary>
    [Register("marchid", Group = "CSR", DisplayOrder = 16, Description = "Architecture ID", IsReadOnly = true)]
    public ulong MArchId { get => Csr(CSRFile.MARCHID); set { /* read-only */ } }

    /// <summary>mimpid — implementation ID.</summary>
    [Register("mimpid", Group = "CSR", DisplayOrder = 17, Description = "Implementation ID", IsReadOnly = true)]
    public ulong MImpId { get => Csr(CSRFile.MIMPID); set { /* read-only */ } }

    // ── Supervisor-mode CSRs. On a hart without S they read 0 and a write changes nothing. ──

    /// <summary>sstatus — the S-mode window on mstatus.</summary>
    [Register("sstatus", Group = "Supervisor", DisplayOrder = 0, Description = "Supervisor status (a window on mstatus)", IsFlagsRegister = true)]
    public ulong SStatus { get => Csr(CSRFile.SSTATUS); set => SetSupervisorCsr(CSRFile.SSTATUS, value); }

    /// <summary>stvec — supervisor trap-vector base.</summary>
    [Register("stvec", Group = "Supervisor", DisplayOrder = 1, Description = "Supervisor trap-vector base")]
    public ulong STVec { get => Csr(CSRFile.STVEC); set => SetSupervisorCsr(CSRFile.STVEC, value); }

    /// <summary>sepc — supervisor exception PC.</summary>
    [Register("sepc", Group = "Supervisor", DisplayOrder = 2, Description = "Supervisor exception PC", IsAddressRegister = true)]
    public ulong SEpc { get => Csr(CSRFile.SEPC); set => SetSupervisorCsr(CSRFile.SEPC, value); }

    /// <summary>scause — supervisor trap cause.</summary>
    [Register("scause", Group = "Supervisor", DisplayOrder = 3, Description = "Supervisor trap cause")]
    public ulong SCause { get => Csr(CSRFile.SCAUSE); set => SetSupervisorCsr(CSRFile.SCAUSE, value); }

    /// <summary>stval — supervisor bad address / instruction.</summary>
    [Register("stval", Group = "Supervisor", DisplayOrder = 4, Description = "Supervisor trap value")]
    public ulong STVal { get => Csr(CSRFile.STVAL); set => SetSupervisorCsr(CSRFile.STVAL, value); }

    /// <summary>sie — the S-mode window on mie.</summary>
    [Register("sie", Group = "Supervisor", DisplayOrder = 5, Description = "Supervisor interrupt enable (delegated bits of mie)")]
    public ulong SIE_ { get => Csr(CSRFile.SIE); set => SetSupervisorCsr(CSRFile.SIE, value); }

    /// <summary>sip — the S-mode window on mip.</summary>
    [Register("sip", Group = "Supervisor", DisplayOrder = 6, Description = "Supervisor interrupt pending (delegated bits of mip)", IsReadOnly = true)]
    public ulong SIP_ { get => Csr(CSRFile.SIP); set { /* read-only, like mip */ } }

    /// <summary>sscratch — supervisor scratch register.</summary>
    [Register("sscratch", Group = "Supervisor", DisplayOrder = 7, Description = "Supervisor scratch")]
    public ulong SScratch { get => Csr(CSRFile.SSCRATCH); set => SetSupervisorCsr(CSRFile.SSCRATCH, value); }

    /// <summary>satp — paging mode and root page-table number.</summary>
    [Register("satp", Group = "Supervisor", DisplayOrder = 8, Description = "Address translation: MODE (Bare, Sv32, Sv39) and root PPN")]
    public ulong SAtp { get => Csr(CSRFile.SATP); set => SetSupervisorCsr(CSRFile.SATP, value); }

    /// <summary>scounteren — which counters U-mode may read when S-mode is present.</summary>
    [Register("scounteren", Group = "Supervisor", DisplayOrder = 9, Description = "Counters U-mode may read (CY, TM, IR bits)", BitWidth = 32)]
    public uint SCounterEn { get => (uint)Csr(CSRFile.SCOUNTEREN); set => SetSupervisorCsr(CSRFile.SCOUNTEREN, value); }

    /// <summary>medeleg — exceptions handed to S-mode.</summary>
    [Register("medeleg", Group = "Supervisor", DisplayOrder = 10, Description = "Exceptions delegated to S-mode, one bit per cause")]
    public ulong MEDeleg { get => Csr(CSRFile.MEDELEG); set => SetSupervisorCsr(CSRFile.MEDELEG, value); }

    /// <summary>mideleg — interrupts handed to S-mode.</summary>
    [Register("mideleg", Group = "Supervisor", DisplayOrder = 11, Description = "Interrupts delegated to S-mode (SSI, STI, SEI bits)")]
    public ulong MIDeleg { get => Csr(CSRFile.MIDELEG); set => SetSupervisorCsr(CSRFile.MIDELEG, value); }

    // ── PMP (64 entries). Writes go through CSRFile.Write, so a locked entry ignores them here too. ──

    /// <summary>pmpcfg0 — configuration of PMP entries 0-3.</summary>
    [Register("pmpcfg0", Group = "PMP", DisplayOrder = 0, Description = "PMP entries 0-3 (RV32) or 0-7 (RV64): L, A, X, W, R per byte")]
    public ulong PmpCfg0 { get => Csr(CSRFile.PMPCFG0 + 0); set => SetCsr(CSRFile.PMPCFG0 + 0, value); }

    /// <summary>pmpcfg1 — configuration of PMP entries 4-7.</summary>
    [Register("pmpcfg1", Group = "PMP", DisplayOrder = 1, Description = "PMP entries 4-7: L, A, X, W, R per byte (RV32 only)")]
    public ulong PmpCfg1 { get => Csr(CSRFile.PMPCFG0 + 1); set => SetCsr(CSRFile.PMPCFG0 + 1, value); }

    /// <summary>pmpcfg2 — configuration of PMP entries 8-11.</summary>
    [Register("pmpcfg2", Group = "PMP", DisplayOrder = 2, Description = "PMP entries 8-11 (RV32) or 8-15 (RV64): L, A, X, W, R per byte")]
    public ulong PmpCfg2 { get => Csr(CSRFile.PMPCFG0 + 2); set => SetCsr(CSRFile.PMPCFG0 + 2, value); }

    /// <summary>pmpcfg3 — configuration of PMP entries 12-15.</summary>
    [Register("pmpcfg3", Group = "PMP", DisplayOrder = 3, Description = "PMP entries 12-15: L, A, X, W, R per byte (RV32 only)")]
    public ulong PmpCfg3 { get => Csr(CSRFile.PMPCFG0 + 3); set => SetCsr(CSRFile.PMPCFG0 + 3, value); }

    /// <summary>pmpcfg4 — configuration of PMP entries 16-19.</summary>
    [Register("pmpcfg4", Group = "PMP", DisplayOrder = 4, Description = "PMP entries 16-19 (RV32) or 16-23 (RV64): L, A, X, W, R per byte")]
    public ulong PmpCfg4 { get => Csr(CSRFile.PMPCFG0 + 4); set => SetCsr(CSRFile.PMPCFG0 + 4, value); }

    /// <summary>pmpcfg5 — configuration of PMP entries 20-23.</summary>
    [Register("pmpcfg5", Group = "PMP", DisplayOrder = 5, Description = "PMP entries 20-23: L, A, X, W, R per byte (RV32 only)")]
    public ulong PmpCfg5 { get => Csr(CSRFile.PMPCFG0 + 5); set => SetCsr(CSRFile.PMPCFG0 + 5, value); }

    /// <summary>pmpcfg6 — configuration of PMP entries 24-27.</summary>
    [Register("pmpcfg6", Group = "PMP", DisplayOrder = 6, Description = "PMP entries 24-27 (RV32) or 24-31 (RV64): L, A, X, W, R per byte")]
    public ulong PmpCfg6 { get => Csr(CSRFile.PMPCFG0 + 6); set => SetCsr(CSRFile.PMPCFG0 + 6, value); }

    /// <summary>pmpcfg7 — configuration of PMP entries 28-31.</summary>
    [Register("pmpcfg7", Group = "PMP", DisplayOrder = 7, Description = "PMP entries 28-31: L, A, X, W, R per byte (RV32 only)")]
    public ulong PmpCfg7 { get => Csr(CSRFile.PMPCFG0 + 7); set => SetCsr(CSRFile.PMPCFG0 + 7, value); }

    /// <summary>pmpcfg8 — configuration of PMP entries 32-35.</summary>
    [Register("pmpcfg8", Group = "PMP", DisplayOrder = 8, Description = "PMP entries 32-35 (RV32) or 32-39 (RV64): L, A, X, W, R per byte")]
    public ulong PmpCfg8 { get => Csr(CSRFile.PMPCFG0 + 8); set => SetCsr(CSRFile.PMPCFG0 + 8, value); }

    /// <summary>pmpcfg9 — configuration of PMP entries 36-39.</summary>
    [Register("pmpcfg9", Group = "PMP", DisplayOrder = 9, Description = "PMP entries 36-39: L, A, X, W, R per byte (RV32 only)")]
    public ulong PmpCfg9 { get => Csr(CSRFile.PMPCFG0 + 9); set => SetCsr(CSRFile.PMPCFG0 + 9, value); }

    /// <summary>pmpcfg10 — configuration of PMP entries 40-43.</summary>
    [Register("pmpcfg10", Group = "PMP", DisplayOrder = 10, Description = "PMP entries 40-43 (RV32) or 40-47 (RV64): L, A, X, W, R per byte")]
    public ulong PmpCfg10 { get => Csr(CSRFile.PMPCFG0 + 10); set => SetCsr(CSRFile.PMPCFG0 + 10, value); }

    /// <summary>pmpcfg11 — configuration of PMP entries 44-47.</summary>
    [Register("pmpcfg11", Group = "PMP", DisplayOrder = 11, Description = "PMP entries 44-47: L, A, X, W, R per byte (RV32 only)")]
    public ulong PmpCfg11 { get => Csr(CSRFile.PMPCFG0 + 11); set => SetCsr(CSRFile.PMPCFG0 + 11, value); }

    /// <summary>pmpcfg12 — configuration of PMP entries 48-51.</summary>
    [Register("pmpcfg12", Group = "PMP", DisplayOrder = 12, Description = "PMP entries 48-51 (RV32) or 48-55 (RV64): L, A, X, W, R per byte")]
    public ulong PmpCfg12 { get => Csr(CSRFile.PMPCFG0 + 12); set => SetCsr(CSRFile.PMPCFG0 + 12, value); }

    /// <summary>pmpcfg13 — configuration of PMP entries 52-55.</summary>
    [Register("pmpcfg13", Group = "PMP", DisplayOrder = 13, Description = "PMP entries 52-55: L, A, X, W, R per byte (RV32 only)")]
    public ulong PmpCfg13 { get => Csr(CSRFile.PMPCFG0 + 13); set => SetCsr(CSRFile.PMPCFG0 + 13, value); }

    /// <summary>pmpcfg14 — configuration of PMP entries 56-59.</summary>
    [Register("pmpcfg14", Group = "PMP", DisplayOrder = 14, Description = "PMP entries 56-59 (RV32) or 56-63 (RV64): L, A, X, W, R per byte")]
    public ulong PmpCfg14 { get => Csr(CSRFile.PMPCFG0 + 14); set => SetCsr(CSRFile.PMPCFG0 + 14, value); }

    /// <summary>pmpcfg15 — configuration of PMP entries 60-63.</summary>
    [Register("pmpcfg15", Group = "PMP", DisplayOrder = 15, Description = "PMP entries 60-63: L, A, X, W, R per byte (RV32 only)")]
    public ulong PmpCfg15 { get => Csr(CSRFile.PMPCFG0 + 15); set => SetCsr(CSRFile.PMPCFG0 + 15, value); }

    /// <summary>pmpaddr0 — PMP entry 0 address, bits 33:2.</summary>
    [Register("pmpaddr0", Group = "PMP", DisplayOrder = 16, Description = "PMP entry 0 address, bits 33:2")]
    public ulong PmpAddr0 { get => Csr(CSRFile.PMPADDR0 + 0); set => SetCsr(CSRFile.PMPADDR0 + 0, value); }

    /// <summary>pmpaddr1 — PMP entry 1 address, bits 33:2.</summary>
    [Register("pmpaddr1", Group = "PMP", DisplayOrder = 17, Description = "PMP entry 1 address, bits 33:2")]
    public ulong PmpAddr1 { get => Csr(CSRFile.PMPADDR0 + 1); set => SetCsr(CSRFile.PMPADDR0 + 1, value); }

    /// <summary>pmpaddr2 — PMP entry 2 address, bits 33:2.</summary>
    [Register("pmpaddr2", Group = "PMP", DisplayOrder = 18, Description = "PMP entry 2 address, bits 33:2")]
    public ulong PmpAddr2 { get => Csr(CSRFile.PMPADDR0 + 2); set => SetCsr(CSRFile.PMPADDR0 + 2, value); }

    /// <summary>pmpaddr3 — PMP entry 3 address, bits 33:2.</summary>
    [Register("pmpaddr3", Group = "PMP", DisplayOrder = 19, Description = "PMP entry 3 address, bits 33:2")]
    public ulong PmpAddr3 { get => Csr(CSRFile.PMPADDR0 + 3); set => SetCsr(CSRFile.PMPADDR0 + 3, value); }

    /// <summary>pmpaddr4 — PMP entry 4 address, bits 33:2.</summary>
    [Register("pmpaddr4", Group = "PMP", DisplayOrder = 20, Description = "PMP entry 4 address, bits 33:2")]
    public ulong PmpAddr4 { get => Csr(CSRFile.PMPADDR0 + 4); set => SetCsr(CSRFile.PMPADDR0 + 4, value); }

    /// <summary>pmpaddr5 — PMP entry 5 address, bits 33:2.</summary>
    [Register("pmpaddr5", Group = "PMP", DisplayOrder = 21, Description = "PMP entry 5 address, bits 33:2")]
    public ulong PmpAddr5 { get => Csr(CSRFile.PMPADDR0 + 5); set => SetCsr(CSRFile.PMPADDR0 + 5, value); }

    /// <summary>pmpaddr6 — PMP entry 6 address, bits 33:2.</summary>
    [Register("pmpaddr6", Group = "PMP", DisplayOrder = 22, Description = "PMP entry 6 address, bits 33:2")]
    public ulong PmpAddr6 { get => Csr(CSRFile.PMPADDR0 + 6); set => SetCsr(CSRFile.PMPADDR0 + 6, value); }

    /// <summary>pmpaddr7 — PMP entry 7 address, bits 33:2.</summary>
    [Register("pmpaddr7", Group = "PMP", DisplayOrder = 23, Description = "PMP entry 7 address, bits 33:2")]
    public ulong PmpAddr7 { get => Csr(CSRFile.PMPADDR0 + 7); set => SetCsr(CSRFile.PMPADDR0 + 7, value); }

    /// <summary>pmpaddr8 — PMP entry 8 address, bits 33:2.</summary>
    [Register("pmpaddr8", Group = "PMP", DisplayOrder = 24, Description = "PMP entry 8 address, bits 33:2")]
    public ulong PmpAddr8 { get => Csr(CSRFile.PMPADDR0 + 8); set => SetCsr(CSRFile.PMPADDR0 + 8, value); }

    /// <summary>pmpaddr9 — PMP entry 9 address, bits 33:2.</summary>
    [Register("pmpaddr9", Group = "PMP", DisplayOrder = 25, Description = "PMP entry 9 address, bits 33:2")]
    public ulong PmpAddr9 { get => Csr(CSRFile.PMPADDR0 + 9); set => SetCsr(CSRFile.PMPADDR0 + 9, value); }

    /// <summary>pmpaddr10 — PMP entry 10 address, bits 33:2.</summary>
    [Register("pmpaddr10", Group = "PMP", DisplayOrder = 26, Description = "PMP entry 10 address, bits 33:2")]
    public ulong PmpAddr10 { get => Csr(CSRFile.PMPADDR0 + 10); set => SetCsr(CSRFile.PMPADDR0 + 10, value); }

    /// <summary>pmpaddr11 — PMP entry 11 address, bits 33:2.</summary>
    [Register("pmpaddr11", Group = "PMP", DisplayOrder = 27, Description = "PMP entry 11 address, bits 33:2")]
    public ulong PmpAddr11 { get => Csr(CSRFile.PMPADDR0 + 11); set => SetCsr(CSRFile.PMPADDR0 + 11, value); }

    /// <summary>pmpaddr12 — PMP entry 12 address, bits 33:2.</summary>
    [Register("pmpaddr12", Group = "PMP", DisplayOrder = 28, Description = "PMP entry 12 address, bits 33:2")]
    public ulong PmpAddr12 { get => Csr(CSRFile.PMPADDR0 + 12); set => SetCsr(CSRFile.PMPADDR0 + 12, value); }

    /// <summary>pmpaddr13 — PMP entry 13 address, bits 33:2.</summary>
    [Register("pmpaddr13", Group = "PMP", DisplayOrder = 29, Description = "PMP entry 13 address, bits 33:2")]
    public ulong PmpAddr13 { get => Csr(CSRFile.PMPADDR0 + 13); set => SetCsr(CSRFile.PMPADDR0 + 13, value); }

    /// <summary>pmpaddr14 — PMP entry 14 address, bits 33:2.</summary>
    [Register("pmpaddr14", Group = "PMP", DisplayOrder = 30, Description = "PMP entry 14 address, bits 33:2")]
    public ulong PmpAddr14 { get => Csr(CSRFile.PMPADDR0 + 14); set => SetCsr(CSRFile.PMPADDR0 + 14, value); }

    /// <summary>pmpaddr15 — PMP entry 15 address, bits 33:2.</summary>
    [Register("pmpaddr15", Group = "PMP", DisplayOrder = 31, Description = "PMP entry 15 address, bits 33:2")]
    public ulong PmpAddr15 { get => Csr(CSRFile.PMPADDR0 + 15); set => SetCsr(CSRFile.PMPADDR0 + 15, value); }

    /// <summary>pmpaddr16 — PMP entry 16 address, bits 33:2.</summary>
    [Register("pmpaddr16", Group = "PMP", DisplayOrder = 32, Description = "PMP entry 16 address, bits 33:2")]
    public ulong PmpAddr16 { get => Csr(CSRFile.PMPADDR0 + 16); set => SetCsr(CSRFile.PMPADDR0 + 16, value); }

    /// <summary>pmpaddr17 — PMP entry 17 address, bits 33:2.</summary>
    [Register("pmpaddr17", Group = "PMP", DisplayOrder = 33, Description = "PMP entry 17 address, bits 33:2")]
    public ulong PmpAddr17 { get => Csr(CSRFile.PMPADDR0 + 17); set => SetCsr(CSRFile.PMPADDR0 + 17, value); }

    /// <summary>pmpaddr18 — PMP entry 18 address, bits 33:2.</summary>
    [Register("pmpaddr18", Group = "PMP", DisplayOrder = 34, Description = "PMP entry 18 address, bits 33:2")]
    public ulong PmpAddr18 { get => Csr(CSRFile.PMPADDR0 + 18); set => SetCsr(CSRFile.PMPADDR0 + 18, value); }

    /// <summary>pmpaddr19 — PMP entry 19 address, bits 33:2.</summary>
    [Register("pmpaddr19", Group = "PMP", DisplayOrder = 35, Description = "PMP entry 19 address, bits 33:2")]
    public ulong PmpAddr19 { get => Csr(CSRFile.PMPADDR0 + 19); set => SetCsr(CSRFile.PMPADDR0 + 19, value); }

    /// <summary>pmpaddr20 — PMP entry 20 address, bits 33:2.</summary>
    [Register("pmpaddr20", Group = "PMP", DisplayOrder = 36, Description = "PMP entry 20 address, bits 33:2")]
    public ulong PmpAddr20 { get => Csr(CSRFile.PMPADDR0 + 20); set => SetCsr(CSRFile.PMPADDR0 + 20, value); }

    /// <summary>pmpaddr21 — PMP entry 21 address, bits 33:2.</summary>
    [Register("pmpaddr21", Group = "PMP", DisplayOrder = 37, Description = "PMP entry 21 address, bits 33:2")]
    public ulong PmpAddr21 { get => Csr(CSRFile.PMPADDR0 + 21); set => SetCsr(CSRFile.PMPADDR0 + 21, value); }

    /// <summary>pmpaddr22 — PMP entry 22 address, bits 33:2.</summary>
    [Register("pmpaddr22", Group = "PMP", DisplayOrder = 38, Description = "PMP entry 22 address, bits 33:2")]
    public ulong PmpAddr22 { get => Csr(CSRFile.PMPADDR0 + 22); set => SetCsr(CSRFile.PMPADDR0 + 22, value); }

    /// <summary>pmpaddr23 — PMP entry 23 address, bits 33:2.</summary>
    [Register("pmpaddr23", Group = "PMP", DisplayOrder = 39, Description = "PMP entry 23 address, bits 33:2")]
    public ulong PmpAddr23 { get => Csr(CSRFile.PMPADDR0 + 23); set => SetCsr(CSRFile.PMPADDR0 + 23, value); }

    /// <summary>pmpaddr24 — PMP entry 24 address, bits 33:2.</summary>
    [Register("pmpaddr24", Group = "PMP", DisplayOrder = 40, Description = "PMP entry 24 address, bits 33:2")]
    public ulong PmpAddr24 { get => Csr(CSRFile.PMPADDR0 + 24); set => SetCsr(CSRFile.PMPADDR0 + 24, value); }

    /// <summary>pmpaddr25 — PMP entry 25 address, bits 33:2.</summary>
    [Register("pmpaddr25", Group = "PMP", DisplayOrder = 41, Description = "PMP entry 25 address, bits 33:2")]
    public ulong PmpAddr25 { get => Csr(CSRFile.PMPADDR0 + 25); set => SetCsr(CSRFile.PMPADDR0 + 25, value); }

    /// <summary>pmpaddr26 — PMP entry 26 address, bits 33:2.</summary>
    [Register("pmpaddr26", Group = "PMP", DisplayOrder = 42, Description = "PMP entry 26 address, bits 33:2")]
    public ulong PmpAddr26 { get => Csr(CSRFile.PMPADDR0 + 26); set => SetCsr(CSRFile.PMPADDR0 + 26, value); }

    /// <summary>pmpaddr27 — PMP entry 27 address, bits 33:2.</summary>
    [Register("pmpaddr27", Group = "PMP", DisplayOrder = 43, Description = "PMP entry 27 address, bits 33:2")]
    public ulong PmpAddr27 { get => Csr(CSRFile.PMPADDR0 + 27); set => SetCsr(CSRFile.PMPADDR0 + 27, value); }

    /// <summary>pmpaddr28 — PMP entry 28 address, bits 33:2.</summary>
    [Register("pmpaddr28", Group = "PMP", DisplayOrder = 44, Description = "PMP entry 28 address, bits 33:2")]
    public ulong PmpAddr28 { get => Csr(CSRFile.PMPADDR0 + 28); set => SetCsr(CSRFile.PMPADDR0 + 28, value); }

    /// <summary>pmpaddr29 — PMP entry 29 address, bits 33:2.</summary>
    [Register("pmpaddr29", Group = "PMP", DisplayOrder = 45, Description = "PMP entry 29 address, bits 33:2")]
    public ulong PmpAddr29 { get => Csr(CSRFile.PMPADDR0 + 29); set => SetCsr(CSRFile.PMPADDR0 + 29, value); }

    /// <summary>pmpaddr30 — PMP entry 30 address, bits 33:2.</summary>
    [Register("pmpaddr30", Group = "PMP", DisplayOrder = 46, Description = "PMP entry 30 address, bits 33:2")]
    public ulong PmpAddr30 { get => Csr(CSRFile.PMPADDR0 + 30); set => SetCsr(CSRFile.PMPADDR0 + 30, value); }

    /// <summary>pmpaddr31 — PMP entry 31 address, bits 33:2.</summary>
    [Register("pmpaddr31", Group = "PMP", DisplayOrder = 47, Description = "PMP entry 31 address, bits 33:2")]
    public ulong PmpAddr31 { get => Csr(CSRFile.PMPADDR0 + 31); set => SetCsr(CSRFile.PMPADDR0 + 31, value); }

    /// <summary>pmpaddr32 — PMP entry 32 address, bits 33:2.</summary>
    [Register("pmpaddr32", Group = "PMP", DisplayOrder = 48, Description = "PMP entry 32 address, bits 33:2")]
    public ulong PmpAddr32 { get => Csr(CSRFile.PMPADDR0 + 32); set => SetCsr(CSRFile.PMPADDR0 + 32, value); }

    /// <summary>pmpaddr33 — PMP entry 33 address, bits 33:2.</summary>
    [Register("pmpaddr33", Group = "PMP", DisplayOrder = 49, Description = "PMP entry 33 address, bits 33:2")]
    public ulong PmpAddr33 { get => Csr(CSRFile.PMPADDR0 + 33); set => SetCsr(CSRFile.PMPADDR0 + 33, value); }

    /// <summary>pmpaddr34 — PMP entry 34 address, bits 33:2.</summary>
    [Register("pmpaddr34", Group = "PMP", DisplayOrder = 50, Description = "PMP entry 34 address, bits 33:2")]
    public ulong PmpAddr34 { get => Csr(CSRFile.PMPADDR0 + 34); set => SetCsr(CSRFile.PMPADDR0 + 34, value); }

    /// <summary>pmpaddr35 — PMP entry 35 address, bits 33:2.</summary>
    [Register("pmpaddr35", Group = "PMP", DisplayOrder = 51, Description = "PMP entry 35 address, bits 33:2")]
    public ulong PmpAddr35 { get => Csr(CSRFile.PMPADDR0 + 35); set => SetCsr(CSRFile.PMPADDR0 + 35, value); }

    /// <summary>pmpaddr36 — PMP entry 36 address, bits 33:2.</summary>
    [Register("pmpaddr36", Group = "PMP", DisplayOrder = 52, Description = "PMP entry 36 address, bits 33:2")]
    public ulong PmpAddr36 { get => Csr(CSRFile.PMPADDR0 + 36); set => SetCsr(CSRFile.PMPADDR0 + 36, value); }

    /// <summary>pmpaddr37 — PMP entry 37 address, bits 33:2.</summary>
    [Register("pmpaddr37", Group = "PMP", DisplayOrder = 53, Description = "PMP entry 37 address, bits 33:2")]
    public ulong PmpAddr37 { get => Csr(CSRFile.PMPADDR0 + 37); set => SetCsr(CSRFile.PMPADDR0 + 37, value); }

    /// <summary>pmpaddr38 — PMP entry 38 address, bits 33:2.</summary>
    [Register("pmpaddr38", Group = "PMP", DisplayOrder = 54, Description = "PMP entry 38 address, bits 33:2")]
    public ulong PmpAddr38 { get => Csr(CSRFile.PMPADDR0 + 38); set => SetCsr(CSRFile.PMPADDR0 + 38, value); }

    /// <summary>pmpaddr39 — PMP entry 39 address, bits 33:2.</summary>
    [Register("pmpaddr39", Group = "PMP", DisplayOrder = 55, Description = "PMP entry 39 address, bits 33:2")]
    public ulong PmpAddr39 { get => Csr(CSRFile.PMPADDR0 + 39); set => SetCsr(CSRFile.PMPADDR0 + 39, value); }

    /// <summary>pmpaddr40 — PMP entry 40 address, bits 33:2.</summary>
    [Register("pmpaddr40", Group = "PMP", DisplayOrder = 56, Description = "PMP entry 40 address, bits 33:2")]
    public ulong PmpAddr40 { get => Csr(CSRFile.PMPADDR0 + 40); set => SetCsr(CSRFile.PMPADDR0 + 40, value); }

    /// <summary>pmpaddr41 — PMP entry 41 address, bits 33:2.</summary>
    [Register("pmpaddr41", Group = "PMP", DisplayOrder = 57, Description = "PMP entry 41 address, bits 33:2")]
    public ulong PmpAddr41 { get => Csr(CSRFile.PMPADDR0 + 41); set => SetCsr(CSRFile.PMPADDR0 + 41, value); }

    /// <summary>pmpaddr42 — PMP entry 42 address, bits 33:2.</summary>
    [Register("pmpaddr42", Group = "PMP", DisplayOrder = 58, Description = "PMP entry 42 address, bits 33:2")]
    public ulong PmpAddr42 { get => Csr(CSRFile.PMPADDR0 + 42); set => SetCsr(CSRFile.PMPADDR0 + 42, value); }

    /// <summary>pmpaddr43 — PMP entry 43 address, bits 33:2.</summary>
    [Register("pmpaddr43", Group = "PMP", DisplayOrder = 59, Description = "PMP entry 43 address, bits 33:2")]
    public ulong PmpAddr43 { get => Csr(CSRFile.PMPADDR0 + 43); set => SetCsr(CSRFile.PMPADDR0 + 43, value); }

    /// <summary>pmpaddr44 — PMP entry 44 address, bits 33:2.</summary>
    [Register("pmpaddr44", Group = "PMP", DisplayOrder = 60, Description = "PMP entry 44 address, bits 33:2")]
    public ulong PmpAddr44 { get => Csr(CSRFile.PMPADDR0 + 44); set => SetCsr(CSRFile.PMPADDR0 + 44, value); }

    /// <summary>pmpaddr45 — PMP entry 45 address, bits 33:2.</summary>
    [Register("pmpaddr45", Group = "PMP", DisplayOrder = 61, Description = "PMP entry 45 address, bits 33:2")]
    public ulong PmpAddr45 { get => Csr(CSRFile.PMPADDR0 + 45); set => SetCsr(CSRFile.PMPADDR0 + 45, value); }

    /// <summary>pmpaddr46 — PMP entry 46 address, bits 33:2.</summary>
    [Register("pmpaddr46", Group = "PMP", DisplayOrder = 62, Description = "PMP entry 46 address, bits 33:2")]
    public ulong PmpAddr46 { get => Csr(CSRFile.PMPADDR0 + 46); set => SetCsr(CSRFile.PMPADDR0 + 46, value); }

    /// <summary>pmpaddr47 — PMP entry 47 address, bits 33:2.</summary>
    [Register("pmpaddr47", Group = "PMP", DisplayOrder = 63, Description = "PMP entry 47 address, bits 33:2")]
    public ulong PmpAddr47 { get => Csr(CSRFile.PMPADDR0 + 47); set => SetCsr(CSRFile.PMPADDR0 + 47, value); }

    /// <summary>pmpaddr48 — PMP entry 48 address, bits 33:2.</summary>
    [Register("pmpaddr48", Group = "PMP", DisplayOrder = 64, Description = "PMP entry 48 address, bits 33:2")]
    public ulong PmpAddr48 { get => Csr(CSRFile.PMPADDR0 + 48); set => SetCsr(CSRFile.PMPADDR0 + 48, value); }

    /// <summary>pmpaddr49 — PMP entry 49 address, bits 33:2.</summary>
    [Register("pmpaddr49", Group = "PMP", DisplayOrder = 65, Description = "PMP entry 49 address, bits 33:2")]
    public ulong PmpAddr49 { get => Csr(CSRFile.PMPADDR0 + 49); set => SetCsr(CSRFile.PMPADDR0 + 49, value); }

    /// <summary>pmpaddr50 — PMP entry 50 address, bits 33:2.</summary>
    [Register("pmpaddr50", Group = "PMP", DisplayOrder = 66, Description = "PMP entry 50 address, bits 33:2")]
    public ulong PmpAddr50 { get => Csr(CSRFile.PMPADDR0 + 50); set => SetCsr(CSRFile.PMPADDR0 + 50, value); }

    /// <summary>pmpaddr51 — PMP entry 51 address, bits 33:2.</summary>
    [Register("pmpaddr51", Group = "PMP", DisplayOrder = 67, Description = "PMP entry 51 address, bits 33:2")]
    public ulong PmpAddr51 { get => Csr(CSRFile.PMPADDR0 + 51); set => SetCsr(CSRFile.PMPADDR0 + 51, value); }

    /// <summary>pmpaddr52 — PMP entry 52 address, bits 33:2.</summary>
    [Register("pmpaddr52", Group = "PMP", DisplayOrder = 68, Description = "PMP entry 52 address, bits 33:2")]
    public ulong PmpAddr52 { get => Csr(CSRFile.PMPADDR0 + 52); set => SetCsr(CSRFile.PMPADDR0 + 52, value); }

    /// <summary>pmpaddr53 — PMP entry 53 address, bits 33:2.</summary>
    [Register("pmpaddr53", Group = "PMP", DisplayOrder = 69, Description = "PMP entry 53 address, bits 33:2")]
    public ulong PmpAddr53 { get => Csr(CSRFile.PMPADDR0 + 53); set => SetCsr(CSRFile.PMPADDR0 + 53, value); }

    /// <summary>pmpaddr54 — PMP entry 54 address, bits 33:2.</summary>
    [Register("pmpaddr54", Group = "PMP", DisplayOrder = 70, Description = "PMP entry 54 address, bits 33:2")]
    public ulong PmpAddr54 { get => Csr(CSRFile.PMPADDR0 + 54); set => SetCsr(CSRFile.PMPADDR0 + 54, value); }

    /// <summary>pmpaddr55 — PMP entry 55 address, bits 33:2.</summary>
    [Register("pmpaddr55", Group = "PMP", DisplayOrder = 71, Description = "PMP entry 55 address, bits 33:2")]
    public ulong PmpAddr55 { get => Csr(CSRFile.PMPADDR0 + 55); set => SetCsr(CSRFile.PMPADDR0 + 55, value); }

    /// <summary>pmpaddr56 — PMP entry 56 address, bits 33:2.</summary>
    [Register("pmpaddr56", Group = "PMP", DisplayOrder = 72, Description = "PMP entry 56 address, bits 33:2")]
    public ulong PmpAddr56 { get => Csr(CSRFile.PMPADDR0 + 56); set => SetCsr(CSRFile.PMPADDR0 + 56, value); }

    /// <summary>pmpaddr57 — PMP entry 57 address, bits 33:2.</summary>
    [Register("pmpaddr57", Group = "PMP", DisplayOrder = 73, Description = "PMP entry 57 address, bits 33:2")]
    public ulong PmpAddr57 { get => Csr(CSRFile.PMPADDR0 + 57); set => SetCsr(CSRFile.PMPADDR0 + 57, value); }

    /// <summary>pmpaddr58 — PMP entry 58 address, bits 33:2.</summary>
    [Register("pmpaddr58", Group = "PMP", DisplayOrder = 74, Description = "PMP entry 58 address, bits 33:2")]
    public ulong PmpAddr58 { get => Csr(CSRFile.PMPADDR0 + 58); set => SetCsr(CSRFile.PMPADDR0 + 58, value); }

    /// <summary>pmpaddr59 — PMP entry 59 address, bits 33:2.</summary>
    [Register("pmpaddr59", Group = "PMP", DisplayOrder = 75, Description = "PMP entry 59 address, bits 33:2")]
    public ulong PmpAddr59 { get => Csr(CSRFile.PMPADDR0 + 59); set => SetCsr(CSRFile.PMPADDR0 + 59, value); }

    /// <summary>pmpaddr60 — PMP entry 60 address, bits 33:2.</summary>
    [Register("pmpaddr60", Group = "PMP", DisplayOrder = 76, Description = "PMP entry 60 address, bits 33:2")]
    public ulong PmpAddr60 { get => Csr(CSRFile.PMPADDR0 + 60); set => SetCsr(CSRFile.PMPADDR0 + 60, value); }

    /// <summary>pmpaddr61 — PMP entry 61 address, bits 33:2.</summary>
    [Register("pmpaddr61", Group = "PMP", DisplayOrder = 77, Description = "PMP entry 61 address, bits 33:2")]
    public ulong PmpAddr61 { get => Csr(CSRFile.PMPADDR0 + 61); set => SetCsr(CSRFile.PMPADDR0 + 61, value); }

    /// <summary>pmpaddr62 — PMP entry 62 address, bits 33:2.</summary>
    [Register("pmpaddr62", Group = "PMP", DisplayOrder = 78, Description = "PMP entry 62 address, bits 33:2")]
    public ulong PmpAddr62 { get => Csr(CSRFile.PMPADDR0 + 62); set => SetCsr(CSRFile.PMPADDR0 + 62, value); }

    /// <summary>pmpaddr63 — PMP entry 63 address, bits 33:2.</summary>
    [Register("pmpaddr63", Group = "PMP", DisplayOrder = 79, Description = "PMP entry 63 address, bits 33:2")]
    public ulong PmpAddr63 { get => Csr(CSRFile.PMPADDR0 + 63); set => SetCsr(CSRFile.PMPADDR0 + 63, value); }

    // ── F and D: the 32 floating-point registers by ABI name, then fflags, frm and fcsr. ──
    // Each f register is 64 bits (FLEN 64 with D). A single-precision value sits in the low 32
    // bits with the high 32 bits all ones (NaN-boxed, Vol I chapter "D"). On a hart without F
    // they read 0 and a write changes nothing. The debugger reads fflags, frm and fcsr even
    // while mstatus.FS is Off, when an instruction could not.

    /// <summary>f0 (ft0) — floating-point temporary.</summary>
    [Register("ft0", Group = "Float", DisplayOrder = 0, Description = "f0 — floating-point temporary", BitWidth = 64)]
    public ulong Ft0 { get => ReadFloat(0); set => WriteFloat(0, value); }

    /// <summary>f1 (ft1) — floating-point temporary.</summary>
    [Register("ft1", Group = "Float", DisplayOrder = 1, Description = "f1 — floating-point temporary", BitWidth = 64)]
    public ulong Ft1 { get => ReadFloat(1); set => WriteFloat(1, value); }

    /// <summary>f2 (ft2) — floating-point temporary.</summary>
    [Register("ft2", Group = "Float", DisplayOrder = 2, Description = "f2 — floating-point temporary", BitWidth = 64)]
    public ulong Ft2 { get => ReadFloat(2); set => WriteFloat(2, value); }

    /// <summary>f3 (ft3) — floating-point temporary.</summary>
    [Register("ft3", Group = "Float", DisplayOrder = 3, Description = "f3 — floating-point temporary", BitWidth = 64)]
    public ulong Ft3 { get => ReadFloat(3); set => WriteFloat(3, value); }

    /// <summary>f4 (ft4) — floating-point temporary.</summary>
    [Register("ft4", Group = "Float", DisplayOrder = 4, Description = "f4 — floating-point temporary", BitWidth = 64)]
    public ulong Ft4 { get => ReadFloat(4); set => WriteFloat(4, value); }

    /// <summary>f5 (ft5) — floating-point temporary.</summary>
    [Register("ft5", Group = "Float", DisplayOrder = 5, Description = "f5 — floating-point temporary", BitWidth = 64)]
    public ulong Ft5 { get => ReadFloat(5); set => WriteFloat(5, value); }

    /// <summary>f6 (ft6) — floating-point temporary.</summary>
    [Register("ft6", Group = "Float", DisplayOrder = 6, Description = "f6 — floating-point temporary", BitWidth = 64)]
    public ulong Ft6 { get => ReadFloat(6); set => WriteFloat(6, value); }

    /// <summary>f7 (ft7) — floating-point temporary.</summary>
    [Register("ft7", Group = "Float", DisplayOrder = 7, Description = "f7 — floating-point temporary", BitWidth = 64)]
    public ulong Ft7 { get => ReadFloat(7); set => WriteFloat(7, value); }

    /// <summary>f8 (fs0) — floating-point saved.</summary>
    [Register("fs0", Group = "Float", DisplayOrder = 8, Description = "f8 — floating-point saved", BitWidth = 64)]
    public ulong Fs0 { get => ReadFloat(8); set => WriteFloat(8, value); }

    /// <summary>f9 (fs1) — floating-point saved.</summary>
    [Register("fs1", Group = "Float", DisplayOrder = 9, Description = "f9 — floating-point saved", BitWidth = 64)]
    public ulong Fs1 { get => ReadFloat(9); set => WriteFloat(9, value); }

    /// <summary>f10 (fa0) — floating-point argument / return.</summary>
    [Register("fa0", Group = "Float", DisplayOrder = 10, Description = "f10 — floating-point argument / return", BitWidth = 64)]
    public ulong Fa0 { get => ReadFloat(10); set => WriteFloat(10, value); }

    /// <summary>f11 (fa1) — floating-point argument / return.</summary>
    [Register("fa1", Group = "Float", DisplayOrder = 11, Description = "f11 — floating-point argument / return", BitWidth = 64)]
    public ulong Fa1 { get => ReadFloat(11); set => WriteFloat(11, value); }

    /// <summary>f12 (fa2) — floating-point argument / return.</summary>
    [Register("fa2", Group = "Float", DisplayOrder = 12, Description = "f12 — floating-point argument / return", BitWidth = 64)]
    public ulong Fa2 { get => ReadFloat(12); set => WriteFloat(12, value); }

    /// <summary>f13 (fa3) — floating-point argument / return.</summary>
    [Register("fa3", Group = "Float", DisplayOrder = 13, Description = "f13 — floating-point argument / return", BitWidth = 64)]
    public ulong Fa3 { get => ReadFloat(13); set => WriteFloat(13, value); }

    /// <summary>f14 (fa4) — floating-point argument / return.</summary>
    [Register("fa4", Group = "Float", DisplayOrder = 14, Description = "f14 — floating-point argument / return", BitWidth = 64)]
    public ulong Fa4 { get => ReadFloat(14); set => WriteFloat(14, value); }

    /// <summary>f15 (fa5) — floating-point argument / return.</summary>
    [Register("fa5", Group = "Float", DisplayOrder = 15, Description = "f15 — floating-point argument / return", BitWidth = 64)]
    public ulong Fa5 { get => ReadFloat(15); set => WriteFloat(15, value); }

    /// <summary>f16 (fa6) — floating-point argument / return.</summary>
    [Register("fa6", Group = "Float", DisplayOrder = 16, Description = "f16 — floating-point argument / return", BitWidth = 64)]
    public ulong Fa6 { get => ReadFloat(16); set => WriteFloat(16, value); }

    /// <summary>f17 (fa7) — floating-point argument / return.</summary>
    [Register("fa7", Group = "Float", DisplayOrder = 17, Description = "f17 — floating-point argument / return", BitWidth = 64)]
    public ulong Fa7 { get => ReadFloat(17); set => WriteFloat(17, value); }

    /// <summary>f18 (fs2) — floating-point saved.</summary>
    [Register("fs2", Group = "Float", DisplayOrder = 18, Description = "f18 — floating-point saved", BitWidth = 64)]
    public ulong Fs2 { get => ReadFloat(18); set => WriteFloat(18, value); }

    /// <summary>f19 (fs3) — floating-point saved.</summary>
    [Register("fs3", Group = "Float", DisplayOrder = 19, Description = "f19 — floating-point saved", BitWidth = 64)]
    public ulong Fs3 { get => ReadFloat(19); set => WriteFloat(19, value); }

    /// <summary>f20 (fs4) — floating-point saved.</summary>
    [Register("fs4", Group = "Float", DisplayOrder = 20, Description = "f20 — floating-point saved", BitWidth = 64)]
    public ulong Fs4 { get => ReadFloat(20); set => WriteFloat(20, value); }

    /// <summary>f21 (fs5) — floating-point saved.</summary>
    [Register("fs5", Group = "Float", DisplayOrder = 21, Description = "f21 — floating-point saved", BitWidth = 64)]
    public ulong Fs5 { get => ReadFloat(21); set => WriteFloat(21, value); }

    /// <summary>f22 (fs6) — floating-point saved.</summary>
    [Register("fs6", Group = "Float", DisplayOrder = 22, Description = "f22 — floating-point saved", BitWidth = 64)]
    public ulong Fs6 { get => ReadFloat(22); set => WriteFloat(22, value); }

    /// <summary>f23 (fs7) — floating-point saved.</summary>
    [Register("fs7", Group = "Float", DisplayOrder = 23, Description = "f23 — floating-point saved", BitWidth = 64)]
    public ulong Fs7 { get => ReadFloat(23); set => WriteFloat(23, value); }

    /// <summary>f24 (fs8) — floating-point saved.</summary>
    [Register("fs8", Group = "Float", DisplayOrder = 24, Description = "f24 — floating-point saved", BitWidth = 64)]
    public ulong Fs8 { get => ReadFloat(24); set => WriteFloat(24, value); }

    /// <summary>f25 (fs9) — floating-point saved.</summary>
    [Register("fs9", Group = "Float", DisplayOrder = 25, Description = "f25 — floating-point saved", BitWidth = 64)]
    public ulong Fs9 { get => ReadFloat(25); set => WriteFloat(25, value); }

    /// <summary>f26 (fs10) — floating-point saved.</summary>
    [Register("fs10", Group = "Float", DisplayOrder = 26, Description = "f26 — floating-point saved", BitWidth = 64)]
    public ulong Fs10 { get => ReadFloat(26); set => WriteFloat(26, value); }

    /// <summary>f27 (fs11) — floating-point saved.</summary>
    [Register("fs11", Group = "Float", DisplayOrder = 27, Description = "f27 — floating-point saved", BitWidth = 64)]
    public ulong Fs11 { get => ReadFloat(27); set => WriteFloat(27, value); }

    /// <summary>f28 (ft8) — floating-point temporary.</summary>
    [Register("ft8", Group = "Float", DisplayOrder = 28, Description = "f28 — floating-point temporary", BitWidth = 64)]
    public ulong Ft8 { get => ReadFloat(28); set => WriteFloat(28, value); }

    /// <summary>f29 (ft9) — floating-point temporary.</summary>
    [Register("ft9", Group = "Float", DisplayOrder = 29, Description = "f29 — floating-point temporary", BitWidth = 64)]
    public ulong Ft9 { get => ReadFloat(29); set => WriteFloat(29, value); }

    /// <summary>f30 (ft10) — floating-point temporary.</summary>
    [Register("ft10", Group = "Float", DisplayOrder = 30, Description = "f30 — floating-point temporary", BitWidth = 64)]
    public ulong Ft10 { get => ReadFloat(30); set => WriteFloat(30, value); }

    /// <summary>f31 (ft11) — floating-point temporary.</summary>
    [Register("ft11", Group = "Float", DisplayOrder = 31, Description = "f31 — floating-point temporary", BitWidth = 64)]
    public ulong Ft11 { get => ReadFloat(31); set => WriteFloat(31, value); }

    /// <summary>fflags — the accrued exception flags: NV, DZ, OF, UF, NX in bits 4 to 0.</summary>
    [Register("fflags", Group = "Float", DisplayOrder = 32, Description = "Accrued exceptions: NV 4, DZ 3, OF 2, UF 1, NX 0", IsFlagsRegister = true, BitWidth = 8)]
    public byte FFlags
    {
        get => State.Csrs != null && State.Csrs.HasF ? State.Csrs.Fflags : (byte)0;
        set { if (State.Csrs != null && State.Csrs.HasF) State.Csrs.Fflags = (byte)(value & 0x1F); }
    }

    /// <summary>frm — the dynamic rounding mode: 0 RNE, 1 RTZ, 2 RDN, 3 RUP, 4 RMM.</summary>
    [Register("frm", Group = "Float", DisplayOrder = 33, Description = "Rounding mode: 0 RNE, 1 RTZ, 2 RDN, 3 RUP, 4 RMM", BitWidth = 8)]
    public byte FRm
    {
        get => State.Csrs != null && State.Csrs.HasF ? State.Csrs.Frm : (byte)0;
        set { if (State.Csrs != null && State.Csrs.HasF) State.Csrs.Frm = (byte)(value & 0x7); }
    }

    /// <summary>fcsr — frm in bits 7:5 and fflags in bits 4:0.</summary>
    [Register("fcsr", Group = "Float", DisplayOrder = 34, Description = "Floating-point control and status: frm in bits 7:5, fflags in bits 4:0", BitWidth = 32)]
    public uint FCsr
    {
        get => State.Csrs != null && State.Csrs.HasF ? (uint)((State.Csrs.Frm << 5) | State.Csrs.Fflags) : 0u;
        set
        {
            if (State.Csrs == null || !State.Csrs.HasF) return;
            State.Csrs.Fflags = (byte)(value & 0x1F);
            State.Csrs.Frm = (byte)((value >> 5) & 0x7);
        }
    }

    // ── Sdtrig: the one trigger. tselect always reads 0 and tinfo is fixed, so they are left out. ──

    /// <summary>tdata1 — trigger 0 as an mcontrol: type, hit, match, m, u, execute, store, load.</summary>
    [Register("tdata1", Group = "Trigger", DisplayOrder = 0, Description = "Trigger 0 match control (mcontrol)")]
    public ulong Tdata1 { get => Csr(CSRFile.TDATA1); set => SetCsr(CSRFile.TDATA1, value); }

    /// <summary>tdata2 — trigger 0 compare address.</summary>
    [Register("tdata2", Group = "Trigger", DisplayOrder = 1, Description = "Trigger 0 compare address", IsAddressRegister = true)]
    public ulong Tdata2 { get => Csr(CSRFile.TDATA2); set => SetCsr(CSRFile.TDATA2, value); }

    /// <summary>Reset every register and the CSR file to architectural defaults.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ResetRegs()
    {
        // Reset the hot-path struct in one go.
        State = default;

        // The CSR file is heap-allocated. State = default above has just cleared the reference,
        // so this makes a new one (with a new translation cache) on every reset; anything hooked
        // onto the old one must be hooked on again (CpuRiscV.Reset does it for the JIT).
        if (State.Csrs == null) State.Csrs = new CSRFile();
        State.Csrs.Reset();

        State.PrivMode = CpuStateRiscV.PRIV_M; // RISC-V cores power-on in M-mode
        State.PC = 0;                          // reset vector overridden by machine
        ClearAllIrqFlags();
    }

    /// <summary>
    /// Every register, at the width the hart runs.
    /// </summary>
    /// <remarks>
    /// The XLEN-wide registers are shown as 32 bits on RV32. On RV64 the odd pmpcfg CSRs do
    /// not exist (Vol II section 3.7.1), so they are left out.
    /// </remarks>
    /// <returns>
    /// The registers in declaration order.
    /// </returns>
    public override RegisterInfo GetRegisterInfo()
    {
        RegisterInfo all = base.GetRegisterInfo();
        string[] xlenWide = s_xlenWide ??= FindXlenWide();
        bool is64 = Is64;
        RegisterInfo shown = new RegisterInfo();
        shown.Flags = all.Flags;
        // Copy the dictionary out by index: the "no foreach" rule.
        RegisterDetail[] details = new RegisterDetail[all.Registers.Count];
        all.Registers.Values.CopyTo(details, 0);
        for (int i = 0; i < details.Length; i++)
        {
            RegisterDetail detail = details[i];
            if (is64 && IsOddPmpCfg(detail.registerName))
            {
                continue;
            }
            if (!is64 && Array.IndexOf(xlenWide, detail.registerName) >= 0)
            {
                detail.registerSize = 8; // 32 bits
            }
            shown.AddRegister(detail);
        }
        return shown;
    }

    /// <summary>
    /// The register groups, without the odd pmpcfg CSRs on RV64.
    /// </summary>
    /// <returns>
    /// The grouped register layout.
    /// </returns>
    public override RegisterLayout GetRegisterLayout()
    {
        RegisterLayout layout = base.GetRegisterLayout();
        if (!Is64)
        {
            return layout;
        }
        for (int g = 0; g < layout.Groups.Count; g++)
        {
            List<RegisterEntry> entries = layout.Groups[g].Registers;
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                if (IsOddPmpCfg(entries[i].Metadata?.Name ?? entries[i].Name))
                {
                    entries.RemoveAt(i);
                }
            }
        }
        return layout;
    }

    // RV32: the low 32 bits, zero-extended. RV64: the whole value.
    private ulong Low(ulong value) => Is64 ? value : (uint)value;

    // RV32: the low 32 bits, sign-extended, as an x register holds them. RV64: the whole value.
    private ulong Sext(ulong value) => Is64 ? value : (ulong)(long)(int)value;

    // A CSR that does not exist (an odd pmpcfg or an *h CSR on RV64) reads 0 here rather than throw:
    // the debugger reads every property.
    private ulong Csr(int addr)
    {
        return State.Csrs != null && State.Csrs.TryRead(addr, out ulong value) ? value : 0ul;
    }

    // On RV32 only the low 32 bits reach the CSR, as a CSR instruction would write them.
    private void SetCsr(int addr, ulong value)
    {
        if (State.Csrs != null)
        {
            State.Csrs.Write(addr, Is64 ? value : (uint)value);
        }
    }

    // CSRFile.Write throws for an S-mode CSR on a hart without S; a debugger write there does nothing.
    private void SetSupervisorCsr(int addr, ulong value)
    {
        if (State.Csrs != null && State.Csrs.HasS)
        {
            SetCsr(addr, value);
        }
    }

    // f register idx, or 0 on a hart without F.
    private ulong ReadFloat(int idx)
    {
        return State.Csrs != null && State.Csrs.HasF ? Unsafe.Add(ref State.F0, idx) : 0ul;
    }

    // Writes all 64 bits of f register idx as they are (no NaN-boxing); nothing without F.
    private void WriteFloat(int idx, ulong value)
    {
        if (State.Csrs != null && State.Csrs.HasF) Unsafe.Add(ref State.F0, idx) = value;
    }

    // pmpcfg1, pmpcfg3, ... pmpcfg15.
    private static bool IsOddPmpCfg(string name)
    {
        return name.StartsWith("pmpcfg", StringComparison.Ordinal)
            && ((name[name.Length - 1] - '0') & 1) != 0;
    }

    // The names of the [Register] properties of type ulong that leave BitWidth at 0.
    private static string[] FindXlenWide()
    {
        PropertyInfo[] props = typeof(RiscVRegisters).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        List<string> names = new List<string>();
        for (int i = 0; i < props.Length; i++)
        {
            RegisterAttribute? attr = props[i].GetCustomAttribute<RegisterAttribute>();
            if (attr != null && attr.BitWidth == 0 && props[i].PropertyType == typeof(ulong))
            {
                names.Add(attr.Name ?? props[i].Name);
            }
        }
        return names.ToArray();
    }
}
