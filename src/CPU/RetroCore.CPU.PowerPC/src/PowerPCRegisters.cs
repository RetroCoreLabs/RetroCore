// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;

namespace RetroCore.CPU.PowerPC;

/// <summary>
/// Debugger-facing register container for PowerPCCpu. Inherits the reflection-driven
/// metadata framework from <see cref="RegistersBase"/>; properties delegate directly
/// to the owning CPU's mutable <see cref="CpuState"/> so the values shown in the UI
/// or GDB stub are always live (no copy lag).
///
/// This class is NOT on the hot path — hot-path register access goes through
/// <c>Unsafe.Add(ref cpu.GPR0, reg)</c> on the <see cref="CpuState"/> struct.
/// PowerPCRegisters exists purely to satisfy the CpuBase inheritance contract
/// (<see cref="CpuBase.CpuRegisters"/>) and to drive debugger/UI register panels.
///
/// Currently covers: PC/PPC, 32 GPR, LR/CTR/CR/MSR/PVR, XER components, SRR0/SRR1,
/// SPRG0-3, SDR1, TBL/TBU, DEC, DAR, DSISR, FPSCR, IR. The 32 FPRs are intentionally
/// omitted for now because <see cref="RegistersBase"/>'s reflection pipeline does
/// not yet handle <c>ulong</c> registers — deferred to a future revision.
/// </summary>
[RegisterGroup("Core", "== Core / PC ==", 1)]
[RegisterGroup("GPR", "== General Purpose Registers ==", 2)]
[RegisterGroup("SPR", "== Special Purpose Registers ==", 3)]
[RegisterGroup("XER", "== XER fields ==", 4)]
[RegisterGroup("Exception", "== Exception state ==", 5)]
public sealed class PowerPCRegisters : RegistersBase
{
    private readonly PowerPCCpu _cpu;

    /// <summary>Construct a register view over <paramref name="cpu"/>. The view never copies state — every property read/write touches the CPU's live <see cref="CpuState"/>.</summary>
    public PowerPCRegisters(PowerPCCpu cpu)
    {
        _cpu = cpu;
    }

    // ── Core ────────────────────────────────────────────────────────────────

    /// <summary>Program counter (next instruction address).</summary>
    [Register("PC", Group = "Core", DisplayOrder = 0, BitWidth = 32, IsPC = true, IsAddressRegister = true, Description = "Program Counter")]
    public override uint PC { get => _cpu.State.PC; set => _cpu.State.PC = value; }

    /// <summary>Previous PC (address of the most recently-fetched instruction, used by exception handling).</summary>
    [Register("PPC", Group = "Core", DisplayOrder = 1, BitWidth = 32, IsAddressRegister = true, Description = "Previous PC (for exception re-entry)")]
    public uint PPC { get => _cpu.State.PPC; set => _cpu.State.PPC = value; }

    /// <summary>Current instruction word.</summary>
    [Register("IR", Group = "Core", DisplayOrder = 2, BitWidth = 32, IsReadOnly = true, Description = "Instruction register (current opcode word)")]
    public uint IR { get => _cpu.State.IR; set => _cpu.State.IR = value; }

    /// <summary>Machine State Register — supervisor bit, interrupt enable, IP/IR/DR etc.</summary>
    [Register("MSR", Group = "Core", DisplayOrder = 3, BitWidth = 32, IsFlagsRegister = true, Description = "Machine State Register", ShowInTrace = true, TraceOrder = 1)]
    public uint MSR { get => _cpu.State.MSR; set => _cpu.State.MSR = value; }

    /// <summary>Condition Register — eight 4-bit fields (CR0–CR7).</summary>
    [Register("CR", Group = "Core", DisplayOrder = 4, BitWidth = 32, IsFlagsRegister = true, Description = "Condition Register (8 × 4-bit fields)", ShowInTrace = true, TraceOrder = 0)]
    public uint CR { get => _cpu.State.CR; set => _cpu.State.CR = value; }

    /// <summary>FPU status/control register.</summary>
    [Register("FPSCR", Group = "Core", DisplayOrder = 5, BitWidth = 32, IsFlagsRegister = true, Description = "FP Status & Control Register")]
    public uint FPSCR { get => _cpu.State.FPSCR; set => _cpu.State.FPSCR = value; }

    // ── GPR ─────────────────────────────────────────────────────────────────

    /// <summary>GPR0 — by convention "zero-like" in many PPC ABIs (in most forms it reads as 0 when RA=0).</summary>
    [Register("GPR0", Group = "GPR", DisplayOrder = 0, BitWidth = 32, ShowInTrace = true, TraceOrder = 2)]
    public uint GPR0 { get => _cpu.State.GPR0; set => _cpu.State.GPR0 = value; }
    /// <summary>GPR1 — stack pointer by ABI convention.</summary>
    [Register("GPR1", Group = "GPR", DisplayOrder = 1, BitWidth = 32, Alias = "SP", ShowInTrace = true, TraceOrder = 3)]
    public uint GPR1 { get => _cpu.State.GPR1; set => _cpu.State.GPR1 = value; }
    /// <summary>GPR2 — TOC pointer / SDA2 base by ABI convention.</summary>
    [Register("GPR2", Group = "GPR", DisplayOrder = 2, BitWidth = 32, Alias = "TOC", ShowInTrace = true, TraceOrder = 4)]
    public uint GPR2 { get => _cpu.State.GPR2; set => _cpu.State.GPR2 = value; }
    /// <summary>GPR3 — first argument / first return value.</summary>
    [Register("GPR3", Group = "GPR", DisplayOrder = 3, BitWidth = 32, ShowInTrace = true, TraceOrder = 5)]
    public uint GPR3 { get => _cpu.State.GPR3; set => _cpu.State.GPR3 = value; }
    /// <summary>GPR4.</summary>
    [Register("GPR4", Group = "GPR", DisplayOrder = 4, BitWidth = 32, ShowInTrace = true, TraceOrder = 6)]
    public uint GPR4 { get => _cpu.State.GPR4; set => _cpu.State.GPR4 = value; }
    /// <summary>GPR5.</summary>
    [Register("GPR5", Group = "GPR", DisplayOrder = 5, BitWidth = 32, ShowInTrace = true, TraceOrder = 7)]
    public uint GPR5 { get => _cpu.State.GPR5; set => _cpu.State.GPR5 = value; }
    /// <summary>GPR6.</summary>
    [Register("GPR6", Group = "GPR", DisplayOrder = 6, BitWidth = 32, ShowInTrace = true, TraceOrder = 8)]
    public uint GPR6 { get => _cpu.State.GPR6; set => _cpu.State.GPR6 = value; }
    /// <summary>GPR7.</summary>
    [Register("GPR7", Group = "GPR", DisplayOrder = 7, BitWidth = 32, ShowInTrace = true, TraceOrder = 9)]
    public uint GPR7 { get => _cpu.State.GPR7; set => _cpu.State.GPR7 = value; }
    /// <summary>GPR8.</summary>
    [Register("GPR8", Group = "GPR", DisplayOrder = 8, BitWidth = 32)]
    public uint GPR8 { get => _cpu.State.GPR8; set => _cpu.State.GPR8 = value; }
    /// <summary>GPR9.</summary>
    [Register("GPR9", Group = "GPR", DisplayOrder = 9, BitWidth = 32)]
    public uint GPR9 { get => _cpu.State.GPR9; set => _cpu.State.GPR9 = value; }
    /// <summary>GPR10.</summary>
    [Register("GPR10", Group = "GPR", DisplayOrder = 10, BitWidth = 32)]
    public uint GPR10 { get => _cpu.State.GPR10; set => _cpu.State.GPR10 = value; }
    /// <summary>GPR11.</summary>
    [Register("GPR11", Group = "GPR", DisplayOrder = 11, BitWidth = 32)]
    public uint GPR11 { get => _cpu.State.GPR11; set => _cpu.State.GPR11 = value; }
    /// <summary>GPR12.</summary>
    [Register("GPR12", Group = "GPR", DisplayOrder = 12, BitWidth = 32)]
    public uint GPR12 { get => _cpu.State.GPR12; set => _cpu.State.GPR12 = value; }
    /// <summary>GPR13 — SDA base by ABI convention (small data area).</summary>
    [Register("GPR13", Group = "GPR", DisplayOrder = 13, BitWidth = 32, Alias = "SDA")]
    public uint GPR13 { get => _cpu.State.GPR13; set => _cpu.State.GPR13 = value; }
    /// <summary>GPR14.</summary>
    [Register("GPR14", Group = "GPR", DisplayOrder = 14, BitWidth = 32)]
    public uint GPR14 { get => _cpu.State.GPR14; set => _cpu.State.GPR14 = value; }
    /// <summary>GPR15.</summary>
    [Register("GPR15", Group = "GPR", DisplayOrder = 15, BitWidth = 32)]
    public uint GPR15 { get => _cpu.State.GPR15; set => _cpu.State.GPR15 = value; }
    /// <summary>GPR16.</summary>
    [Register("GPR16", Group = "GPR", DisplayOrder = 16, BitWidth = 32)]
    public uint GPR16 { get => _cpu.State.GPR16; set => _cpu.State.GPR16 = value; }
    /// <summary>GPR17.</summary>
    [Register("GPR17", Group = "GPR", DisplayOrder = 17, BitWidth = 32)]
    public uint GPR17 { get => _cpu.State.GPR17; set => _cpu.State.GPR17 = value; }
    /// <summary>GPR18.</summary>
    [Register("GPR18", Group = "GPR", DisplayOrder = 18, BitWidth = 32)]
    public uint GPR18 { get => _cpu.State.GPR18; set => _cpu.State.GPR18 = value; }
    /// <summary>GPR19.</summary>
    [Register("GPR19", Group = "GPR", DisplayOrder = 19, BitWidth = 32)]
    public uint GPR19 { get => _cpu.State.GPR19; set => _cpu.State.GPR19 = value; }
    /// <summary>GPR20.</summary>
    [Register("GPR20", Group = "GPR", DisplayOrder = 20, BitWidth = 32)]
    public uint GPR20 { get => _cpu.State.GPR20; set => _cpu.State.GPR20 = value; }
    /// <summary>GPR21.</summary>
    [Register("GPR21", Group = "GPR", DisplayOrder = 21, BitWidth = 32)]
    public uint GPR21 { get => _cpu.State.GPR21; set => _cpu.State.GPR21 = value; }
    /// <summary>GPR22.</summary>
    [Register("GPR22", Group = "GPR", DisplayOrder = 22, BitWidth = 32)]
    public uint GPR22 { get => _cpu.State.GPR22; set => _cpu.State.GPR22 = value; }
    /// <summary>GPR23.</summary>
    [Register("GPR23", Group = "GPR", DisplayOrder = 23, BitWidth = 32)]
    public uint GPR23 { get => _cpu.State.GPR23; set => _cpu.State.GPR23 = value; }
    /// <summary>GPR24.</summary>
    [Register("GPR24", Group = "GPR", DisplayOrder = 24, BitWidth = 32)]
    public uint GPR24 { get => _cpu.State.GPR24; set => _cpu.State.GPR24 = value; }
    /// <summary>GPR25.</summary>
    [Register("GPR25", Group = "GPR", DisplayOrder = 25, BitWidth = 32)]
    public uint GPR25 { get => _cpu.State.GPR25; set => _cpu.State.GPR25 = value; }
    /// <summary>GPR26.</summary>
    [Register("GPR26", Group = "GPR", DisplayOrder = 26, BitWidth = 32)]
    public uint GPR26 { get => _cpu.State.GPR26; set => _cpu.State.GPR26 = value; }
    /// <summary>GPR27.</summary>
    [Register("GPR27", Group = "GPR", DisplayOrder = 27, BitWidth = 32)]
    public uint GPR27 { get => _cpu.State.GPR27; set => _cpu.State.GPR27 = value; }
    /// <summary>GPR28.</summary>
    [Register("GPR28", Group = "GPR", DisplayOrder = 28, BitWidth = 32)]
    public uint GPR28 { get => _cpu.State.GPR28; set => _cpu.State.GPR28 = value; }
    /// <summary>GPR29.</summary>
    [Register("GPR29", Group = "GPR", DisplayOrder = 29, BitWidth = 32)]
    public uint GPR29 { get => _cpu.State.GPR29; set => _cpu.State.GPR29 = value; }
    /// <summary>GPR30.</summary>
    [Register("GPR30", Group = "GPR", DisplayOrder = 30, BitWidth = 32)]
    public uint GPR30 { get => _cpu.State.GPR30; set => _cpu.State.GPR30 = value; }
    /// <summary>GPR31.</summary>
    [Register("GPR31", Group = "GPR", DisplayOrder = 31, BitWidth = 32)]
    public uint GPR31 { get => _cpu.State.GPR31; set => _cpu.State.GPR31 = value; }

    // ── SPR ─────────────────────────────────────────────────────────────────

    /// <summary>Link Register — return address for <c>bl</c> / <c>blr</c>.</summary>
    [Register("LR", Group = "SPR", DisplayOrder = 0, BitWidth = 32, IsAddressRegister = true, Description = "Link Register (SPR 8)", ShowInTrace = true, TraceOrder = 10)]
    public uint LR { get => _cpu.State.LR; set => _cpu.State.LR = value; }

    /// <summary>Count Register — used by <c>bc</c>/<c>bctr</c>/<c>mtctr</c>.</summary>
    [Register("CTR", Group = "SPR", DisplayOrder = 1, BitWidth = 32, Description = "Count Register (SPR 9)", ShowInTrace = true, TraceOrder = 11)]
    public uint CTR { get => _cpu.State.CTR; set => _cpu.State.CTR = value; }

    /// <summary>Page-table base register.</summary>
    [Register("SDR1", Group = "SPR", DisplayOrder = 2, BitWidth = 32, Description = "Page Table Base")]
    public uint SDR1 { get => _cpu.State.SDR1; set => _cpu.State.SDR1 = value; }

    /// <summary>Software scratch SPR 0.</summary>
    [Register("SPRG0", Group = "SPR", DisplayOrder = 3, BitWidth = 32)]
    public uint SPRG0 { get => _cpu.State.SPRG0; set => _cpu.State.SPRG0 = value; }

    /// <summary>Software scratch SPR 1.</summary>
    [Register("SPRG1", Group = "SPR", DisplayOrder = 4, BitWidth = 32)]
    public uint SPRG1 { get => _cpu.State.SPRG1; set => _cpu.State.SPRG1 = value; }

    /// <summary>Software scratch SPR 2.</summary>
    [Register("SPRG2", Group = "SPR", DisplayOrder = 5, BitWidth = 32)]
    public uint SPRG2 { get => _cpu.State.SPRG2; set => _cpu.State.SPRG2 = value; }

    /// <summary>Software scratch SPR 3.</summary>
    [Register("SPRG3", Group = "SPR", DisplayOrder = 6, BitWidth = 32)]
    public uint SPRG3 { get => _cpu.State.SPRG3; set => _cpu.State.SPRG3 = value; }

    /// <summary>Time Base Lower.</summary>
    [Register("TBL", Group = "SPR", DisplayOrder = 7, BitWidth = 32, IsReadOnly = true, Description = "Time Base Lower")]
    public uint TBL { get => _cpu.State.TBL; set => _cpu.State.TBL = value; }

    /// <summary>Time Base Upper.</summary>
    [Register("TBU", Group = "SPR", DisplayOrder = 8, BitWidth = 32, IsReadOnly = true, Description = "Time Base Upper")]
    public uint TBU { get => _cpu.State.TBU; set => _cpu.State.TBU = value; }

    /// <summary>Decrementer — counts down; raises decrementer exception on underflow.</summary>
    [Register("DEC", Group = "SPR", DisplayOrder = 9, BitWidth = 32, Description = "Decrementer")]
    public uint DEC { get => _cpu.State.DEC; set => _cpu.State.DEC = value; }

    /// <summary>Processor Version Register — identifies the exact PPC variant; read-only.</summary>
    [Register("PVR", Group = "SPR", DisplayOrder = 10, BitWidth = 32, IsReadOnly = true, Description = "Processor Version (read-only)")]
    public uint PVR { get => _cpu.State.PVR; set => _cpu.State.PVR = value; }

    // ── XER fields (decomposed so each bit is inspectable) ─────────────────

    /// <summary>XER SO — Summary Overflow (sticky until cleared).</summary>
    [Register("XER_SO", Group = "XER", DisplayOrder = 0, BitWidth = 1, Description = "Summary Overflow (sticky)")]
    public uint XerSO { get => (uint)_cpu.State.XER_SO; set => _cpu.State.XER_SO = (int)value; }

    /// <summary>XER OV — Overflow from the last OE=1 instruction.</summary>
    [Register("XER_OV", Group = "XER", DisplayOrder = 1, BitWidth = 1, Description = "Overflow (last OE=1)")]
    public uint XerOV { get => (uint)_cpu.State.XER_OV; set => _cpu.State.XER_OV = (int)value; }

    /// <summary>XER CA — Carry.</summary>
    [Register("XER_CA", Group = "XER", DisplayOrder = 2, BitWidth = 1, Description = "Carry")]
    public uint XerCA { get => (uint)_cpu.State.XER_CA; set => _cpu.State.XER_CA = (int)value; }

    /// <summary>XER byte-count (bits 25-31) — used by string instructions.</summary>
    [Register("XER_BC", Group = "XER", DisplayOrder = 3, BitWidth = 8, Description = "String byte count (bits 25-31)")]
    public uint XerByteCount { get => (uint)_cpu.State.XER_ByteCount; set => _cpu.State.XER_ByteCount = (int)value; }

    // ── Exception state ─────────────────────────────────────────────────────

    /// <summary>Save/Restore register 0 — PC snapshotted at exception entry.</summary>
    [Register("SRR0", Group = "Exception", DisplayOrder = 0, BitWidth = 32, IsAddressRegister = true, Description = "Save/Restore PC")]
    public uint SRR0 { get => _cpu.State.SRR0; set => _cpu.State.SRR0 = value; }

    /// <summary>Save/Restore register 1 — MSR snapshotted at exception entry.</summary>
    [Register("SRR1", Group = "Exception", DisplayOrder = 1, BitWidth = 32, Description = "Save/Restore MSR")]
    public uint SRR1 { get => _cpu.State.SRR1; set => _cpu.State.SRR1 = value; }

    /// <summary>Data Address Register — faulting EA for data-storage interrupts.</summary>
    [Register("DAR", Group = "Exception", DisplayOrder = 2, BitWidth = 32, IsAddressRegister = true, Description = "Data Address (faulting EA)")]
    public uint DAR { get => _cpu.State.DAR; set => _cpu.State.DAR = value; }

    /// <summary>Data Storage Interrupt Status Register.</summary>
    [Register("DSISR", Group = "Exception", DisplayOrder = 3, BitWidth = 32, Description = "Data Storage Interrupt Status")]
    public uint DSISR { get => _cpu.State.DSISR; set => _cpu.State.DSISR = value; }
}
