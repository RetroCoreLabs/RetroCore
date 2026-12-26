//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;

namespace RetroCore.CPU.SPARC;

/// <summary>
/// SPARC CPU registers — <b>dual surface</b>. The hot path stores all
/// architectural and execution state in the public <see cref="State"/> field
/// (mutable <see cref="CpuState"/> struct, public fields, zero accessor
/// overhead, contains <c>unsafe fixed</c> register banks for windowed integer
/// + FP registers). The debugger / UI / register-info reflection surface is
/// the <c>[Register]</c>-decorated properties on this class, which are thin
/// pass-throughs that read and write the struct fields directly via
/// <see cref="RegisterAccess"/>.
/// </summary>
/// <remarks>
/// Per the RetroCore CPU design standard, instruction handlers on the hot
/// path keep accessing the struct directly via the <c>ref CpuState</c>
/// parameter — Release JIT inlines property pass-throughs to identical
/// machine code, so converting handlers would buy nothing. The properties
/// exist purely so the debugger UI and reflection-based register info
/// pickers find every architectural register through one consistent API.
/// </remarks>
[RegisterGroup("Core", "== Program Counter and Status ==", 1)]
[RegisterGroup("Globals", "== Global Registers ==", 2)]
[RegisterGroup("Window", "== Current Window (outs/locals/ins) ==", 3)]
[RegisterGroup("Special", "== Special Registers ==", 4)]
[RegisterGroup("FP", "== Floating-Point Registers ==", 5)]
[RegisterGroup("V9", "== SPARC v9 Extensions ==", 6)]
public class SPARCRegisters : RegistersBase
{
    /// <summary>
    /// Hot-path state — <b>public mutable struct</b>, public fields. SPARC
    /// instruction handlers on the hot path read/write this directly through
    /// the <c>ref CpuState</c> parameter passed by the dispatch table. The
    /// struct embeds <c>unsafe fixed</c> register banks for the windowed
    /// integer file and the 32 single-precision FP registers; the
    /// <c>[Register]</c>-decorated properties on this class call into
    /// <see cref="RegisterAccess"/> to surface those banks one register at a
    /// time. Declared as a field (not a property) so that <c>regs.State.X = v</c>
    /// mutates in place — a property getter would return a copy.
    /// </summary>
    public CpuState State;

    /// <summary>Construct an empty SPARC register file. The owning <see cref="SPARCCpu"/> populates <see cref="State"/> immediately after construction.</summary>
    public SPARCRegisters()
    {
    }

    // ── Core ────────────────────────────────────────────────────────────

    /// <summary>Program Counter — points at the instruction currently being executed.</summary>
    [Register("PC", Group = "Core", DisplayOrder = 0, Description = "Program Counter", IsPC = true, IsAddressRegister = true, BitWidth = 32)]
    public override uint PC { get => State.PC; set => State.PC = value; }

    /// <summary>Next Program Counter — SPARC's delayed-control-transfer architecture keeps the target of the next branch here so the delay-slot instruction can execute first.</summary>
    [Register("nPC", Group = "Core", DisplayOrder = 10, Description = "Next Program Counter (delay-slot target)", IsAddressRegister = true, BitWidth = 32)]
    public uint NPC { get => State.NPC; set => State.NPC = value; }

    /// <summary>Processor State Register (v7/v8): IMPL|VER|ICC|EC|EF|PIL|S|PS|ET|CWP. Reads pack the live <c>ICC_*</c> fields back into PSR.</summary>
    [Register("PSR", Group = "Core", DisplayOrder = 11, Description = "Processor State Register (v7/v8)", IsFlagsRegister = true, BitWidth = 32, ShowInTrace = true, TraceOrder = 0)]
    public uint PSR
    {
        get
        {
            RegisterAccess.SyncPSRFromICC(ref State);
            return State.PSR;
        }
        set
        {
            State.PSR = value;
            RegisterAccess.SyncICCFromPSR(ref State);
        }
    }

    /// <summary>FLAGS — alias of <see cref="PSR"/> for the generic debugger UI that asks every CPU for a FLAGS register.</summary>
    public override uint FLAGS { get => PSR; set => PSR = value; }

    // ── Globals ────────────────────────────────────────────────────────

    /// <summary>%g0 — hardwired zero on read. Writes are silently discarded.</summary>
    [Register("g0", Group = "Globals", DisplayOrder = 0, Description = "Global %g0 (hardwired zero)", IsReadOnly = true, BitWidth = 32)]
    public uint G0 { get => 0; set { /* writes to g0 discarded */ } }

    /// <summary>%g1.</summary>
    [Register("g1", Group = "Globals", DisplayOrder = 1, Description = "Global %g1", BitWidth = 32, ShowInTrace = true, TraceOrder = 1)]
    public uint G1 { get => RegisterAccess.ReadReg(ref State, 1); set => RegisterAccess.WriteReg(ref State, 1, value); }

    /// <summary>%g2.</summary>
    [Register("g2", Group = "Globals", DisplayOrder = 2, Description = "Global %g2", BitWidth = 32, ShowInTrace = true, TraceOrder = 2)]
    public uint G2 { get => RegisterAccess.ReadReg(ref State, 2); set => RegisterAccess.WriteReg(ref State, 2, value); }

    /// <summary>%g3.</summary>
    [Register("g3", Group = "Globals", DisplayOrder = 3, Description = "Global %g3", BitWidth = 32, ShowInTrace = true, TraceOrder = 3)]
    public uint G3 { get => RegisterAccess.ReadReg(ref State, 3); set => RegisterAccess.WriteReg(ref State, 3, value); }

    /// <summary>%g4.</summary>
    [Register("g4", Group = "Globals", DisplayOrder = 4, Description = "Global %g4", BitWidth = 32, ShowInTrace = true, TraceOrder = 4)]
    public uint G4 { get => RegisterAccess.ReadReg(ref State, 4); set => RegisterAccess.WriteReg(ref State, 4, value); }

    /// <summary>%g5.</summary>
    [Register("g5", Group = "Globals", DisplayOrder = 5, Description = "Global %g5", BitWidth = 32, ShowInTrace = true, TraceOrder = 5)]
    public uint G5 { get => RegisterAccess.ReadReg(ref State, 5); set => RegisterAccess.WriteReg(ref State, 5, value); }

    /// <summary>%g6.</summary>
    [Register("g6", Group = "Globals", DisplayOrder = 6, Description = "Global %g6", BitWidth = 32, ShowInTrace = true, TraceOrder = 6)]
    public uint G6 { get => RegisterAccess.ReadReg(ref State, 6); set => RegisterAccess.WriteReg(ref State, 6, value); }

    /// <summary>%g7.</summary>
    [Register("g7", Group = "Globals", DisplayOrder = 7, Description = "Global %g7", BitWidth = 32, ShowInTrace = true, TraceOrder = 7)]
    public uint G7 { get => RegisterAccess.ReadReg(ref State, 7); set => RegisterAccess.WriteReg(ref State, 7, value); }

    // ── Windowed (outs/locals/ins of the current window) ──────────────

    /// <summary>%o0 (out 0 / arg 0 / return value).</summary>
    [Register("o0", Group = "Window", DisplayOrder = 0, Description = "Out 0 / arg 0 / return value", BitWidth = 32, ShowInTrace = true, TraceOrder = 8)]
    public uint O0 { get => RegisterAccess.ReadReg(ref State, 8); set => RegisterAccess.WriteReg(ref State, 8, value); }

    /// <summary>%o1.</summary>
    [Register("o1", Group = "Window", DisplayOrder = 1, Description = "Out 1", BitWidth = 32, ShowInTrace = true, TraceOrder = 9)]
    public uint O1 { get => RegisterAccess.ReadReg(ref State, 9); set => RegisterAccess.WriteReg(ref State, 9, value); }

    /// <summary>%o2.</summary>
    [Register("o2", Group = "Window", DisplayOrder = 2, Description = "Out 2", BitWidth = 32, ShowInTrace = true, TraceOrder = 10)]
    public uint O2 { get => RegisterAccess.ReadReg(ref State, 10); set => RegisterAccess.WriteReg(ref State, 10, value); }

    /// <summary>%o3.</summary>
    [Register("o3", Group = "Window", DisplayOrder = 3, Description = "Out 3", BitWidth = 32, ShowInTrace = true, TraceOrder = 11)]
    public uint O3 { get => RegisterAccess.ReadReg(ref State, 11); set => RegisterAccess.WriteReg(ref State, 11, value); }

    /// <summary>%o4.</summary>
    [Register("o4", Group = "Window", DisplayOrder = 4, Description = "Out 4", BitWidth = 32, ShowInTrace = true, TraceOrder = 12)]
    public uint O4 { get => RegisterAccess.ReadReg(ref State, 12); set => RegisterAccess.WriteReg(ref State, 12, value); }

    /// <summary>%o5.</summary>
    [Register("o5", Group = "Window", DisplayOrder = 5, Description = "Out 5", BitWidth = 32, ShowInTrace = true, TraceOrder = 13)]
    public uint O5 { get => RegisterAccess.ReadReg(ref State, 13); set => RegisterAccess.WriteReg(ref State, 13, value); }

    /// <summary>%o6 / %sp — stack pointer in the current window.</summary>
    [Register("o6", Group = "Window", DisplayOrder = 6, Description = "Out 6 / stack pointer (%sp)", Alias = "sp", IsAddressRegister = true, BitWidth = 32, ShowInTrace = true, TraceOrder = 14)]
    public uint O6 { get => RegisterAccess.ReadReg(ref State, 14); set => RegisterAccess.WriteReg(ref State, 14, value); }

    /// <summary>%o7 — return address (call's PC) in the current window.</summary>
    [Register("o7", Group = "Window", DisplayOrder = 7, Description = "Out 7 / call return PC", BitWidth = 32, ShowInTrace = true, TraceOrder = 15)]
    public uint O7 { get => RegisterAccess.ReadReg(ref State, 15); set => RegisterAccess.WriteReg(ref State, 15, value); }

    /// <summary>%l0 (local 0).</summary>
    [Register("l0", Group = "Window", DisplayOrder = 8, Description = "Local 0", BitWidth = 32)]
    public uint L0 { get => RegisterAccess.ReadReg(ref State, 16); set => RegisterAccess.WriteReg(ref State, 16, value); }

    /// <summary>%l1.</summary>
    [Register("l1", Group = "Window", DisplayOrder = 9, Description = "Local 1", BitWidth = 32)]
    public uint L1 { get => RegisterAccess.ReadReg(ref State, 17); set => RegisterAccess.WriteReg(ref State, 17, value); }

    /// <summary>%l2.</summary>
    [Register("l2", Group = "Window", DisplayOrder = 10, Description = "Local 2", BitWidth = 32)]
    public uint L2 { get => RegisterAccess.ReadReg(ref State, 18); set => RegisterAccess.WriteReg(ref State, 18, value); }

    /// <summary>%l3.</summary>
    [Register("l3", Group = "Window", DisplayOrder = 11, Description = "Local 3", BitWidth = 32)]
    public uint L3 { get => RegisterAccess.ReadReg(ref State, 19); set => RegisterAccess.WriteReg(ref State, 19, value); }

    /// <summary>%l4.</summary>
    [Register("l4", Group = "Window", DisplayOrder = 12, Description = "Local 4", BitWidth = 32)]
    public uint L4 { get => RegisterAccess.ReadReg(ref State, 20); set => RegisterAccess.WriteReg(ref State, 20, value); }

    /// <summary>%l5.</summary>
    [Register("l5", Group = "Window", DisplayOrder = 13, Description = "Local 5", BitWidth = 32)]
    public uint L5 { get => RegisterAccess.ReadReg(ref State, 21); set => RegisterAccess.WriteReg(ref State, 21, value); }

    /// <summary>%l6.</summary>
    [Register("l6", Group = "Window", DisplayOrder = 14, Description = "Local 6", BitWidth = 32)]
    public uint L6 { get => RegisterAccess.ReadReg(ref State, 22); set => RegisterAccess.WriteReg(ref State, 22, value); }

    /// <summary>%l7.</summary>
    [Register("l7", Group = "Window", DisplayOrder = 15, Description = "Local 7", BitWidth = 32)]
    public uint L7 { get => RegisterAccess.ReadReg(ref State, 23); set => RegisterAccess.WriteReg(ref State, 23, value); }

    /// <summary>%i0 (in 0).</summary>
    [Register("i0", Group = "Window", DisplayOrder = 16, Description = "In 0", BitWidth = 32)]
    public uint I0 { get => RegisterAccess.ReadReg(ref State, 24); set => RegisterAccess.WriteReg(ref State, 24, value); }

    /// <summary>%i1.</summary>
    [Register("i1", Group = "Window", DisplayOrder = 17, Description = "In 1", BitWidth = 32)]
    public uint I1 { get => RegisterAccess.ReadReg(ref State, 25); set => RegisterAccess.WriteReg(ref State, 25, value); }

    /// <summary>%i2.</summary>
    [Register("i2", Group = "Window", DisplayOrder = 18, Description = "In 2", BitWidth = 32)]
    public uint I2 { get => RegisterAccess.ReadReg(ref State, 26); set => RegisterAccess.WriteReg(ref State, 26, value); }

    /// <summary>%i3.</summary>
    [Register("i3", Group = "Window", DisplayOrder = 19, Description = "In 3", BitWidth = 32)]
    public uint I3 { get => RegisterAccess.ReadReg(ref State, 27); set => RegisterAccess.WriteReg(ref State, 27, value); }

    /// <summary>%i4.</summary>
    [Register("i4", Group = "Window", DisplayOrder = 20, Description = "In 4", BitWidth = 32)]
    public uint I4 { get => RegisterAccess.ReadReg(ref State, 28); set => RegisterAccess.WriteReg(ref State, 28, value); }

    /// <summary>%i5.</summary>
    [Register("i5", Group = "Window", DisplayOrder = 21, Description = "In 5", BitWidth = 32)]
    public uint I5 { get => RegisterAccess.ReadReg(ref State, 29); set => RegisterAccess.WriteReg(ref State, 29, value); }

    /// <summary>%i6 / %fp — frame pointer in the current window.</summary>
    [Register("i6", Group = "Window", DisplayOrder = 22, Description = "In 6 / frame pointer (%fp)", Alias = "fp", IsAddressRegister = true, BitWidth = 32)]
    public uint I6 { get => RegisterAccess.ReadReg(ref State, 30); set => RegisterAccess.WriteReg(ref State, 30, value); }

    /// <summary>%i7 — caller's return PC in the current window.</summary>
    [Register("i7", Group = "Window", DisplayOrder = 23, Description = "In 7 / caller return PC", BitWidth = 32)]
    public uint I7 { get => RegisterAccess.ReadReg(ref State, 31); set => RegisterAccess.WriteReg(ref State, 31, value); }

    // ── Special Registers (v7/v8) ──────────────────────────────────────

    /// <summary>Window Invalid Mask — one bit per window; SAVE/RESTORE traps when CWP would land on a marked window.</summary>
    [Register("WIM", Group = "Special", DisplayOrder = 0, Description = "Window Invalid Mask", BitWidth = 32)]
    public uint WIM { get => State.WIM; set => State.WIM = value; }

    /// <summary>Trap Base Register — TBA(31..12) | TT(11..4) | 0000. Read by the trap-entry sequence.</summary>
    [Register("TBR", Group = "Special", DisplayOrder = 1, Description = "Trap Base Register", IsAddressRegister = true, BitWidth = 32)]
    public uint TBR { get => State.TBR; set => State.TBR = value; }

    /// <summary>Y register — multiply / divide upper word.</summary>
    [Register("Y", Group = "Special", DisplayOrder = 2, Description = "Y register (multiply/divide upper)", BitWidth = 32)]
    public uint Y { get => State.Y; set => State.Y = value; }

    /// <summary>Current Window Pointer — index of the active register window.</summary>
    [Register("CWP", Group = "Special", DisplayOrder = 3, Description = "Current Window Pointer", BitWidth = 32)]
    public uint CWP { get => (uint)State.CWP; set => State.CWP = (int)value; }

    /// <summary>FP State Register — rounding mode, current/queued FP exception, condition codes.</summary>
    [Register("FSR", Group = "Special", DisplayOrder = 4, Description = "Floating-Point State Register", IsFlagsRegister = true, BitWidth = 32)]
    public uint FSR { get => State.FSR; set => State.FSR = value; }

    // ── Floating-point single-precision registers ──────────────────────

    /// <summary>%f0.</summary>
    [Register("f0", Group = "FP", DisplayOrder = 0, Description = "FP single %f0", BitWidth = 32)]
    public uint F0 { get => RegisterAccess.ReadFReg(ref State, 0); set => RegisterAccess.WriteFReg(ref State, 0, value); }

    /// <summary>%f1.</summary>
    [Register("f1", Group = "FP", DisplayOrder = 1, Description = "FP single %f1", BitWidth = 32)]
    public uint F1 { get => RegisterAccess.ReadFReg(ref State, 1); set => RegisterAccess.WriteFReg(ref State, 1, value); }

    /// <summary>%f2.</summary>
    [Register("f2", Group = "FP", DisplayOrder = 2, Description = "FP single %f2", BitWidth = 32)]
    public uint F2 { get => RegisterAccess.ReadFReg(ref State, 2); set => RegisterAccess.WriteFReg(ref State, 2, value); }

    /// <summary>%f3.</summary>
    [Register("f3", Group = "FP", DisplayOrder = 3, Description = "FP single %f3", BitWidth = 32)]
    public uint F3 { get => RegisterAccess.ReadFReg(ref State, 3); set => RegisterAccess.WriteFReg(ref State, 3, value); }

    /// <summary>%f4.</summary>
    [Register("f4", Group = "FP", DisplayOrder = 4, Description = "FP single %f4", BitWidth = 32)]
    public uint F4 { get => RegisterAccess.ReadFReg(ref State, 4); set => RegisterAccess.WriteFReg(ref State, 4, value); }

    /// <summary>%f5.</summary>
    [Register("f5", Group = "FP", DisplayOrder = 5, Description = "FP single %f5", BitWidth = 32)]
    public uint F5 { get => RegisterAccess.ReadFReg(ref State, 5); set => RegisterAccess.WriteFReg(ref State, 5, value); }

    /// <summary>%f6.</summary>
    [Register("f6", Group = "FP", DisplayOrder = 6, Description = "FP single %f6", BitWidth = 32)]
    public uint F6 { get => RegisterAccess.ReadFReg(ref State, 6); set => RegisterAccess.WriteFReg(ref State, 6, value); }

    /// <summary>%f7.</summary>
    [Register("f7", Group = "FP", DisplayOrder = 7, Description = "FP single %f7", BitWidth = 32)]
    public uint F7 { get => RegisterAccess.ReadFReg(ref State, 7); set => RegisterAccess.WriteFReg(ref State, 7, value); }

    /// <summary>%f8.</summary>
    [Register("f8", Group = "FP", DisplayOrder = 8, Description = "FP single %f8", BitWidth = 32)]
    public uint F8 { get => RegisterAccess.ReadFReg(ref State, 8); set => RegisterAccess.WriteFReg(ref State, 8, value); }

    /// <summary>%f9.</summary>
    [Register("f9", Group = "FP", DisplayOrder = 9, Description = "FP single %f9", BitWidth = 32)]
    public uint F9 { get => RegisterAccess.ReadFReg(ref State, 9); set => RegisterAccess.WriteFReg(ref State, 9, value); }

    /// <summary>%f10.</summary>
    [Register("f10", Group = "FP", DisplayOrder = 10, Description = "FP single %f10", BitWidth = 32)]
    public uint F10 { get => RegisterAccess.ReadFReg(ref State, 10); set => RegisterAccess.WriteFReg(ref State, 10, value); }

    /// <summary>%f11.</summary>
    [Register("f11", Group = "FP", DisplayOrder = 11, Description = "FP single %f11", BitWidth = 32)]
    public uint F11 { get => RegisterAccess.ReadFReg(ref State, 11); set => RegisterAccess.WriteFReg(ref State, 11, value); }

    /// <summary>%f12.</summary>
    [Register("f12", Group = "FP", DisplayOrder = 12, Description = "FP single %f12", BitWidth = 32)]
    public uint F12 { get => RegisterAccess.ReadFReg(ref State, 12); set => RegisterAccess.WriteFReg(ref State, 12, value); }

    /// <summary>%f13.</summary>
    [Register("f13", Group = "FP", DisplayOrder = 13, Description = "FP single %f13", BitWidth = 32)]
    public uint F13 { get => RegisterAccess.ReadFReg(ref State, 13); set => RegisterAccess.WriteFReg(ref State, 13, value); }

    /// <summary>%f14.</summary>
    [Register("f14", Group = "FP", DisplayOrder = 14, Description = "FP single %f14", BitWidth = 32)]
    public uint F14 { get => RegisterAccess.ReadFReg(ref State, 14); set => RegisterAccess.WriteFReg(ref State, 14, value); }

    /// <summary>%f15.</summary>
    [Register("f15", Group = "FP", DisplayOrder = 15, Description = "FP single %f15", BitWidth = 32)]
    public uint F15 { get => RegisterAccess.ReadFReg(ref State, 15); set => RegisterAccess.WriteFReg(ref State, 15, value); }

    /// <summary>%f16.</summary>
    [Register("f16", Group = "FP", DisplayOrder = 16, Description = "FP single %f16", BitWidth = 32)]
    public uint F16 { get => RegisterAccess.ReadFReg(ref State, 16); set => RegisterAccess.WriteFReg(ref State, 16, value); }

    /// <summary>%f17.</summary>
    [Register("f17", Group = "FP", DisplayOrder = 17, Description = "FP single %f17", BitWidth = 32)]
    public uint F17 { get => RegisterAccess.ReadFReg(ref State, 17); set => RegisterAccess.WriteFReg(ref State, 17, value); }

    /// <summary>%f18.</summary>
    [Register("f18", Group = "FP", DisplayOrder = 18, Description = "FP single %f18", BitWidth = 32)]
    public uint F18 { get => RegisterAccess.ReadFReg(ref State, 18); set => RegisterAccess.WriteFReg(ref State, 18, value); }

    /// <summary>%f19.</summary>
    [Register("f19", Group = "FP", DisplayOrder = 19, Description = "FP single %f19", BitWidth = 32)]
    public uint F19 { get => RegisterAccess.ReadFReg(ref State, 19); set => RegisterAccess.WriteFReg(ref State, 19, value); }

    /// <summary>%f20.</summary>
    [Register("f20", Group = "FP", DisplayOrder = 20, Description = "FP single %f20", BitWidth = 32)]
    public uint F20 { get => RegisterAccess.ReadFReg(ref State, 20); set => RegisterAccess.WriteFReg(ref State, 20, value); }

    /// <summary>%f21.</summary>
    [Register("f21", Group = "FP", DisplayOrder = 21, Description = "FP single %f21", BitWidth = 32)]
    public uint F21 { get => RegisterAccess.ReadFReg(ref State, 21); set => RegisterAccess.WriteFReg(ref State, 21, value); }

    /// <summary>%f22.</summary>
    [Register("f22", Group = "FP", DisplayOrder = 22, Description = "FP single %f22", BitWidth = 32)]
    public uint F22 { get => RegisterAccess.ReadFReg(ref State, 22); set => RegisterAccess.WriteFReg(ref State, 22, value); }

    /// <summary>%f23.</summary>
    [Register("f23", Group = "FP", DisplayOrder = 23, Description = "FP single %f23", BitWidth = 32)]
    public uint F23 { get => RegisterAccess.ReadFReg(ref State, 23); set => RegisterAccess.WriteFReg(ref State, 23, value); }

    /// <summary>%f24.</summary>
    [Register("f24", Group = "FP", DisplayOrder = 24, Description = "FP single %f24", BitWidth = 32)]
    public uint F24 { get => RegisterAccess.ReadFReg(ref State, 24); set => RegisterAccess.WriteFReg(ref State, 24, value); }

    /// <summary>%f25.</summary>
    [Register("f25", Group = "FP", DisplayOrder = 25, Description = "FP single %f25", BitWidth = 32)]
    public uint F25 { get => RegisterAccess.ReadFReg(ref State, 25); set => RegisterAccess.WriteFReg(ref State, 25, value); }

    /// <summary>%f26.</summary>
    [Register("f26", Group = "FP", DisplayOrder = 26, Description = "FP single %f26", BitWidth = 32)]
    public uint F26 { get => RegisterAccess.ReadFReg(ref State, 26); set => RegisterAccess.WriteFReg(ref State, 26, value); }

    /// <summary>%f27.</summary>
    [Register("f27", Group = "FP", DisplayOrder = 27, Description = "FP single %f27", BitWidth = 32)]
    public uint F27 { get => RegisterAccess.ReadFReg(ref State, 27); set => RegisterAccess.WriteFReg(ref State, 27, value); }

    /// <summary>%f28.</summary>
    [Register("f28", Group = "FP", DisplayOrder = 28, Description = "FP single %f28", BitWidth = 32)]
    public uint F28 { get => RegisterAccess.ReadFReg(ref State, 28); set => RegisterAccess.WriteFReg(ref State, 28, value); }

    /// <summary>%f29.</summary>
    [Register("f29", Group = "FP", DisplayOrder = 29, Description = "FP single %f29", BitWidth = 32)]
    public uint F29 { get => RegisterAccess.ReadFReg(ref State, 29); set => RegisterAccess.WriteFReg(ref State, 29, value); }

    /// <summary>%f30.</summary>
    [Register("f30", Group = "FP", DisplayOrder = 30, Description = "FP single %f30", BitWidth = 32)]
    public uint F30 { get => RegisterAccess.ReadFReg(ref State, 30); set => RegisterAccess.WriteFReg(ref State, 30, value); }

    /// <summary>%f31.</summary>
    [Register("f31", Group = "FP", DisplayOrder = 31, Description = "FP single %f31", BitWidth = 32)]
    public uint F31 { get => RegisterAccess.ReadFReg(ref State, 31); set => RegisterAccess.WriteFReg(ref State, 31, value); }

    // ── SPARC v9 Extensions ────────────────────────────────────────────

    /// <summary>v9 64-bit Program Counter.</summary>
    [Register("PC64", Group = "V9", DisplayOrder = 0, Description = "v9 64-bit Program Counter", IsAddressRegister = true, BitWidth = 64)]
    public ulong PC64 { get => State.PC64; set => State.PC64 = value; }

    /// <summary>v9 64-bit next Program Counter.</summary>
    [Register("nPC64", Group = "V9", DisplayOrder = 1, Description = "v9 64-bit Next Program Counter", IsAddressRegister = true, BitWidth = 64)]
    public ulong NPC64 { get => State.NPC64; set => State.NPC64 = value; }

    /// <summary>v9 PSTATE — CLE|TLE|MM|RED|PEF|AM|PRIV|IE|AG.</summary>
    [Register("PSTATE", Group = "V9", DisplayOrder = 2, Description = "v9 Processor State", BitWidth = 32)]
    public uint PSTATE { get => State.PSTATE; set => State.PSTATE = value; }

    /// <summary>v9 Trap Base Address.</summary>
    [Register("TBA64", Group = "V9", DisplayOrder = 3, Description = "v9 Trap Base Address", IsAddressRegister = true, BitWidth = 64)]
    public ulong TBA64 { get => State.TBA64; set => State.TBA64 = value; }

    /// <summary>v9 current trap level (0..MAXTL).</summary>
    [Register("TL", Group = "V9", DisplayOrder = 4, Description = "v9 Current Trap Level", BitWidth = 32)]
    public uint TL { get => (uint)State.TL; set => State.TL = (int)value; }

    /// <summary>v9 Condition Code Register — XCC(7..4) | ICC(3..0).</summary>
    [Register("CCR", Group = "V9", DisplayOrder = 5, Description = "v9 Condition Code Register", IsFlagsRegister = true, BitWidth = 8)]
    public uint CCR { get => State.CCR; set => State.CCR = (byte)value; }

    /// <summary>v9 Address Space Identifier register.</summary>
    [Register("ASI", Group = "V9", DisplayOrder = 6, Description = "v9 ASI register", BitWidth = 8)]
    public uint ASI { get => State.ASI; set => State.ASI = (byte)value; }

    /// <summary>v9 Processor Interrupt Level.</summary>
    [Register("PIL", Group = "V9", DisplayOrder = 7, Description = "v9 Processor Interrupt Level", BitWidth = 8)]
    public uint PIL_V9 { get => State.PIL_V9; set => State.PIL_V9 = (byte)value; }

    /// <summary>v9 FP Register State — DL|DU|FEF.</summary>
    [Register("FPRS", Group = "V9", DisplayOrder = 8, Description = "v9 FP Register State", BitWidth = 8)]
    public uint FPRS { get => State.FPRS; set => State.FPRS = (byte)value; }

    /// <summary>v9 Window state — NORMAL(2..0) | OTHER(5..3).</summary>
    [Register("WSTATE", Group = "V9", DisplayOrder = 9, Description = "v9 Window State", BitWidth = 8)]
    public uint WSTATE { get => State.WSTATE; set => State.WSTATE = (byte)value; }

    /// <summary>v9 Version register (read-only on silicon).</summary>
    [Register("VER", Group = "V9", DisplayOrder = 10, Description = "v9 Version register", IsReadOnly = true, BitWidth = 64)]
    public ulong VER { get => State.VER; set => State.VER = value; }

    /// <summary>v9 Tick counter.</summary>
    [Register("TICK", Group = "V9", DisplayOrder = 11, Description = "v9 Tick counter", BitWidth = 64)]
    public ulong TICK { get => State.TICK; set => State.TICK = value; }

    /// <summary>v9 Windows available for SAVE.</summary>
    [Register("CANSAVE", Group = "V9", DisplayOrder = 12, Description = "v9 Windows available for SAVE", BitWidth = 8)]
    public uint CANSAVE { get => State.CANSAVE; set => State.CANSAVE = (byte)value; }

    /// <summary>v9 Windows available for RESTORE.</summary>
    [Register("CANRESTORE", Group = "V9", DisplayOrder = 13, Description = "v9 Windows available for RESTORE", BitWidth = 8)]
    public uint CANRESTORE { get => State.CANRESTORE; set => State.CANRESTORE = (byte)value; }

    /// <summary>v9 Other windows.</summary>
    [Register("OTHERWIN", Group = "V9", DisplayOrder = 14, Description = "v9 Other windows", BitWidth = 8)]
    public uint OTHERWIN { get => State.OTHERWIN; set => State.OTHERWIN = (byte)value; }

    /// <summary>v9 Clean windows.</summary>
    [Register("CLEANWIN", Group = "V9", DisplayOrder = 15, Description = "v9 Clean windows", BitWidth = 8)]
    public uint CLEANWIN { get => State.CLEANWIN; set => State.CLEANWIN = (byte)value; }
}
