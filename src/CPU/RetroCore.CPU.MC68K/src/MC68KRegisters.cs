//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Motorola 68000-family CPU register surface — <b>dual surface</b>. The hot path
    /// lives entirely on the mutable <see cref="CpuState"/> struct owned by
    /// <see cref="MC68KCpu"/>; this class is the <i>reflection-only</i> debugger/UI
    /// surface, with one <c>[Register]</c>-decorated property per architectural register.
    ///
    /// <para>Every property is a thin pass-through to <c>_cpu.State.X</c>; they exist for
    /// <c>GetRegisterInfo()</c> / <c>GetRegisterLayout()</c> reflection and for tests
    /// that want named access. Instruction handlers must keep reading the struct fields
    /// directly (<c>cpu.D0</c> on the <c>ref CpuState cpu</c> parameter) — the .NET 9
    /// Release JIT inlines both surfaces to identical code, so going through the
    /// properties on the hot path would not be a speedup, only a code-clarity loss.</para>
    /// </summary>
    [RegisterGroup("Data", "== Data Registers ==", 1)]
    [RegisterGroup("Address", "== Address Registers ==", 2)]
    [RegisterGroup("Stack", "== Stack Pointers ==", 3)]
    [RegisterGroup("Control", "== Control Registers ==", 4)]
    [RegisterGroup("Status", "== Status Register ==", 5)]
    [RegisterGroup("FunctionCode", "== Function Codes (68010+) ==", 6)]
    [RegisterGroup("Cache", "== Cache Registers (68020+) ==", 7)]
    [RegisterGroup("MMU", "== MMU Registers (68030+) ==", 8)]
    [RegisterGroup("FPU", "== FPU Registers (68040/060) ==", 9)]
    [RegisterGroup("60+", "== 68060-only Registers ==", 10)]
    [RegisterGroup("Cycles", "== Cycle Counters ==", 11)]
    [RegisterGroup("Bus", "== Bus / Function Code Pins ==", 12)]
    public class MC68KRegisters : RegistersBase
    {
        private readonly MC68KCpu _cpu;

        /// <summary>Construct the register surface bound to <paramref name="cpu"/>; every property forwards to <c>cpu.State.X</c>.</summary>
        /// <param name="cpu">Owning CPU instance whose <see cref="CpuState"/> backs this surface.</param>
        public MC68KRegisters(MC68KCpu cpu)
        {
            _cpu = cpu;
        }

        /// <summary>
        /// Direct ref access to the hot-path state. Returns a managed reference into
        /// the CPU's <see cref="CpuState"/> field, so <c>regs.State.D0 = …</c> mutates
        /// in place (no defensive copy).
        /// </summary>
        public ref CpuState State => ref _cpu.State;

        // ── Data registers (Group "Data") ──────────────────────────────────

        /// <summary>Data register D0.</summary>
        [Register("D0", Group = "Data", DisplayOrder = 0, Description = "Data register D0", BitWidth = 32, ShowInTrace = true, TraceOrder = 1)]
        public uint D0 { get => _cpu.State.D0; set => _cpu.State.D0 = value; }
        /// <summary>Data register D1.</summary>
        [Register("D1", Group = "Data", DisplayOrder = 1, Description = "Data register D1", BitWidth = 32, ShowInTrace = true, TraceOrder = 2)]
        public uint D1 { get => _cpu.State.D1; set => _cpu.State.D1 = value; }
        /// <summary>Data register D2.</summary>
        [Register("D2", Group = "Data", DisplayOrder = 2, Description = "Data register D2", BitWidth = 32, ShowInTrace = true, TraceOrder = 3)]
        public uint D2 { get => _cpu.State.D2; set => _cpu.State.D2 = value; }
        /// <summary>Data register D3.</summary>
        [Register("D3", Group = "Data", DisplayOrder = 3, Description = "Data register D3", BitWidth = 32, ShowInTrace = true, TraceOrder = 4)]
        public uint D3 { get => _cpu.State.D3; set => _cpu.State.D3 = value; }
        /// <summary>Data register D4.</summary>
        [Register("D4", Group = "Data", DisplayOrder = 4, Description = "Data register D4", BitWidth = 32, ShowInTrace = true, TraceOrder = 5)]
        public uint D4 { get => _cpu.State.D4; set => _cpu.State.D4 = value; }
        /// <summary>Data register D5.</summary>
        [Register("D5", Group = "Data", DisplayOrder = 5, Description = "Data register D5", BitWidth = 32, ShowInTrace = true, TraceOrder = 6)]
        public uint D5 { get => _cpu.State.D5; set => _cpu.State.D5 = value; }
        /// <summary>Data register D6.</summary>
        [Register("D6", Group = "Data", DisplayOrder = 6, Description = "Data register D6", BitWidth = 32, ShowInTrace = true, TraceOrder = 7)]
        public uint D6 { get => _cpu.State.D6; set => _cpu.State.D6 = value; }
        /// <summary>Data register D7.</summary>
        [Register("D7", Group = "Data", DisplayOrder = 7, Description = "Data register D7", BitWidth = 32, ShowInTrace = true, TraceOrder = 8)]
        public uint D7 { get => _cpu.State.D7; set => _cpu.State.D7 = value; }

        // ── Address registers (Group "Address") ───────────────────────────

        /// <summary>Address register A0.</summary>
        [Register("A0", Group = "Address", DisplayOrder = 0, Description = "Address register A0", IsAddressRegister = true, BitWidth = 32, ShowInTrace = true, TraceOrder = 9)]
        public uint A0 { get => _cpu.State.A0; set => _cpu.State.A0 = value; }
        /// <summary>Address register A1.</summary>
        [Register("A1", Group = "Address", DisplayOrder = 1, Description = "Address register A1", IsAddressRegister = true, BitWidth = 32, ShowInTrace = true, TraceOrder = 10)]
        public uint A1 { get => _cpu.State.A1; set => _cpu.State.A1 = value; }
        /// <summary>Address register A2.</summary>
        [Register("A2", Group = "Address", DisplayOrder = 2, Description = "Address register A2", IsAddressRegister = true, BitWidth = 32, ShowInTrace = true, TraceOrder = 11)]
        public uint A2 { get => _cpu.State.A2; set => _cpu.State.A2 = value; }
        /// <summary>Address register A3.</summary>
        [Register("A3", Group = "Address", DisplayOrder = 3, Description = "Address register A3", IsAddressRegister = true, BitWidth = 32, ShowInTrace = true, TraceOrder = 12)]
        public uint A3 { get => _cpu.State.A3; set => _cpu.State.A3 = value; }
        /// <summary>Address register A4.</summary>
        [Register("A4", Group = "Address", DisplayOrder = 4, Description = "Address register A4", IsAddressRegister = true, BitWidth = 32, ShowInTrace = true, TraceOrder = 13)]
        public uint A4 { get => _cpu.State.A4; set => _cpu.State.A4 = value; }
        /// <summary>Address register A5.</summary>
        [Register("A5", Group = "Address", DisplayOrder = 5, Description = "Address register A5", IsAddressRegister = true, BitWidth = 32, ShowInTrace = true, TraceOrder = 14)]
        public uint A5 { get => _cpu.State.A5; set => _cpu.State.A5 = value; }
        /// <summary>Address register A6 (frame pointer by convention).</summary>
        [Register("A6", Group = "Address", DisplayOrder = 6, Description = "Address register A6 (FP)", IsAddressRegister = true, BitWidth = 32, ShowInTrace = true, TraceOrder = 15)]
        public uint A6 { get => _cpu.State.A6; set => _cpu.State.A6 = value; }

        // ── Stack pointers (Group "Stack") ────────────────────────────────

        /// <summary>User Stack Pointer — active when <see cref="Supervisor"/> is 0.</summary>
        [Register("USP", Group = "Stack", DisplayOrder = 0, Description = "User Stack Pointer", IsAddressRegister = true, BitWidth = 32, ShowInTrace = true, TraceOrder = 16)]
        public uint USP { get => _cpu.State.USP; set => _cpu.State.USP = value; }
        /// <summary>Supervisor (Interrupt) Stack Pointer — active when supervisor mode and M=0.</summary>
        [Register("SSP", Group = "Stack", DisplayOrder = 1, Description = "Supervisor/Interrupt Stack Pointer", IsAddressRegister = true, BitWidth = 32)]
        public uint SSP { get => _cpu.State.SSP; set => _cpu.State.SSP = value; }
        /// <summary>Master Stack Pointer — active when supervisor mode and M=1 on 68020+ only.</summary>
        [Register("MSP", Group = "Stack", DisplayOrder = 2, Description = "Master Stack Pointer (68020+)", IsAddressRegister = true, BitWidth = 32)]
        public uint MSP { get => _cpu.State.MSP; set => _cpu.State.MSP = value; }

        // ── Control (Group "Control") ─────────────────────────────────────

        /// <summary>Program Counter.</summary>
        [Register("PC", Group = "Control", DisplayOrder = 0, Description = "Program Counter", IsPC = true, IsAddressRegister = true, BitWidth = 32)]
        public override uint PC { get => _cpu.State.PC; set => _cpu.State.PC = value; }
        /// <summary>Previous PC — address of the most recently fetched instruction (for trap frames and tracing).</summary>
        [Register("PPC", Group = "Control", DisplayOrder = 1, Description = "Previous PC (address of current instruction)", IsAddressRegister = true, BitWidth = 32)]
        public uint PPC { get => _cpu.State.PPC; set => _cpu.State.PPC = value; }
        /// <summary>Instruction Register — opcode word currently being executed.</summary>
        [Register("IR", Group = "Control", DisplayOrder = 2, Description = "Instruction Register (current opcode word)", BitWidth = 16)]
        public ushort IR { get => _cpu.State.IR; set => _cpu.State.IR = value; }
        /// <summary>Vector Base Register (68010+).</summary>
        [Register("VBR", Group = "Control", DisplayOrder = 3, Description = "Vector Base Register (68010+)", IsAddressRegister = true, BitWidth = 32)]
        public uint VBR { get => _cpu.State.VBR; set => _cpu.State.VBR = value; }

        // ── Status (Group "Status") ───────────────────────────────────────

        /// <summary>
        /// Status Register — synthesised on demand from the Musashi-style individual
        /// flag fields plus the mode flags via <see cref="SRHelpers.GetSR"/>.
        /// </summary>
        [Register("SR", Group = "Status", DisplayOrder = 0, Description = "Status Register (synthesised from flag fields)", IsFlagsRegister = true, BitWidth = 16, ShowInTrace = true, TraceOrder = 0)]
        public override uint FLAGS { get => SRHelpers.GetSR(ref _cpu.State); set => SRHelpers.SetSR(ref _cpu.State, (ushort)value); }
        /// <summary>Condition Code Register — low byte of the SR.</summary>
        [Register("CCR", Group = "Status", DisplayOrder = 1, Description = "Condition Code Register (low byte of SR)", BitWidth = 8)]
        public byte CCR { get => SRHelpers.GetCCR(ref _cpu.State); set => SRHelpers.SetCCR(ref _cpu.State, value); }

        /// <summary>X (eXtend) flag — derived from <see cref="CpuState.XFlag"/>.</summary>
        [Register("X", Group = "Status", DisplayOrder = 2, Description = "Extend flag", BitWidth = 1)]
        public bool X { get => (_cpu.State.XFlag & 0x100) != 0; set => _cpu.State.XFlag = value ? 0x100 : 0; }
        /// <summary>N (Negative) flag — derived from <see cref="CpuState.NFlag"/>.</summary>
        [Register("N", Group = "Status", DisplayOrder = 3, Description = "Negative flag", BitWidth = 1)]
        public bool N { get => (_cpu.State.NFlag & 0x80) != 0; set => _cpu.State.NFlag = value ? 0x80 : 0; }
        /// <summary>Z (Zero) flag — derived from <see cref="CpuState.NotZFlag"/> (inverted).</summary>
        [Register("Z", Group = "Status", DisplayOrder = 4, Description = "Zero flag (NotZFlag == 0)", BitWidth = 1)]
        public bool Z { get => _cpu.State.NotZFlag == 0; set => _cpu.State.NotZFlag = value ? 0 : 1; }
        /// <summary>V (oVerflow) flag — derived from <see cref="CpuState.VFlag"/>.</summary>
        [Register("V", Group = "Status", DisplayOrder = 5, Description = "Overflow flag", BitWidth = 1)]
        public bool V { get => (_cpu.State.VFlag & 0x80) != 0; set => _cpu.State.VFlag = value ? 0x80 : 0; }
        /// <summary>C (Carry) flag — derived from <see cref="CpuState.CFlag"/>.</summary>
        [Register("C", Group = "Status", DisplayOrder = 6, Description = "Carry flag", BitWidth = 1)]
        public bool C { get => (_cpu.State.CFlag & 0x100) != 0; set => _cpu.State.CFlag = value ? 0x100 : 0; }

        /// <summary>Supervisor mode flag (S bit of SR).</summary>
        [Register("S", Group = "Status", DisplayOrder = 7, Description = "Supervisor mode flag", BitWidth = 1)]
        public bool Supervisor { get => _cpu.State.SupervisorFlag != 0; set => _cpu.State.SupervisorFlag = value ? 1 : 0; }
        /// <summary>Master/Interrupt-stack flag (M bit, 68020+).</summary>
        [Register("M", Group = "Status", DisplayOrder = 8, Description = "Master/Interrupt-stack flag (68020+)", BitWidth = 1)]
        public bool Master { get => _cpu.State.MasterFlag != 0; set => _cpu.State.MasterFlag = value ? 1 : 0; }
        /// <summary>Trace T1 flag — single-step every instruction.</summary>
        [Register("T1", Group = "Status", DisplayOrder = 9, Description = "Trace T1 flag (single-step)", BitWidth = 1)]
        public bool Trace { get => _cpu.State.TraceFlag != 0; set => _cpu.State.TraceFlag = value ? 1 : 0; }
        /// <summary>Trace T0 flag — trace on flow change (68020+).</summary>
        [Register("T0", Group = "Status", DisplayOrder = 10, Description = "Trace T0 flag (flow-change, 68020+)", BitWidth = 1)]
        public bool TraceT0 { get => _cpu.State.TraceFlagT0 != 0; set => _cpu.State.TraceFlagT0 = value ? 1 : 0; }
        /// <summary>Interrupt priority mask (I0–I2 bits of SR, 0–7).</summary>
        [Register("IPL", Group = "Status", DisplayOrder = 11, Description = "Interrupt mask I0-I2", BitWidth = 8)]
        public byte InterruptMask { get => (byte)(_cpu.State.InterruptMask & 7); set => _cpu.State.InterruptMask = value & 7; }
        /// <summary>STOP-instruction latch — set by <c>STOP</c>, cleared by interrupt or RESET.</summary>
        [Register("Stop", Group = "Status", DisplayOrder = 12, Description = "STOP latch", BitWidth = 1)]
        public bool Stop { get => _cpu.State.StopFlag != 0; set => _cpu.State.StopFlag = value ? 1 : 0; }
        /// <summary>Halted latch — set on double bus fault.</summary>
        [Register("Halted", Group = "Status", DisplayOrder = 13, Description = "Double-bus-fault halt latch", BitWidth = 1)]
        public bool Halted { get => _cpu.State.HaltedFlag != 0; set => _cpu.State.HaltedFlag = value ? 1 : 0; }

        // ── Function Codes (Group "FunctionCode") ─────────────────────────

        /// <summary>Source Function Code register (68010+ MOVES).</summary>
        [Register("SFC", Group = "FunctionCode", DisplayOrder = 0, Description = "Source Function Code (68010+)", BitWidth = 8)]
        public uint SFC { get => _cpu.State.SFC; set => _cpu.State.SFC = value; }
        /// <summary>Destination Function Code register (68010+ MOVES).</summary>
        [Register("DFC", Group = "FunctionCode", DisplayOrder = 1, Description = "Destination Function Code (68010+)", BitWidth = 8)]
        public uint DFC { get => _cpu.State.DFC; set => _cpu.State.DFC = value; }

        // ── Cache (Group "Cache") ─────────────────────────────────────────

        /// <summary>Cache Control Register (68020+).</summary>
        [Register("CACR", Group = "Cache", DisplayOrder = 0, Description = "Cache Control Register (68020+)", BitWidth = 32)]
        public uint CACR { get => _cpu.State.CACR; set => _cpu.State.CACR = value; }
        /// <summary>Cache Address Register (68020/030 only — removed on 68040+).</summary>
        [Register("CAAR", Group = "Cache", DisplayOrder = 1, Description = "Cache Address Register (68020/030)", BitWidth = 32)]
        public uint CAAR { get => _cpu.State.CAAR; set => _cpu.State.CAAR = value; }

        // ── MMU (Group "MMU") ─────────────────────────────────────────────

        /// <summary>Translation Control register (68040 MMU; 68030 MMUSR via PMOVE).</summary>
        [Register("TC", Group = "MMU", DisplayOrder = 0, Description = "Translation Control (68030+)", BitWidth = 32)]
        public uint TC { get => _cpu.State.TC; set => _cpu.State.TC = value; }
        /// <summary>Instruction Transparent Translation 0.</summary>
        [Register("ITT0", Group = "MMU", DisplayOrder = 1, Description = "Instruction Transparent Translation 0", BitWidth = 32)]
        public uint ITT0 { get => _cpu.State.ITT0; set => _cpu.State.ITT0 = value; }
        /// <summary>Instruction Transparent Translation 1.</summary>
        [Register("ITT1", Group = "MMU", DisplayOrder = 2, Description = "Instruction Transparent Translation 1", BitWidth = 32)]
        public uint ITT1 { get => _cpu.State.ITT1; set => _cpu.State.ITT1 = value; }
        /// <summary>Data Transparent Translation 0.</summary>
        [Register("DTT0", Group = "MMU", DisplayOrder = 3, Description = "Data Transparent Translation 0", BitWidth = 32)]
        public uint DTT0 { get => _cpu.State.DTT0; set => _cpu.State.DTT0 = value; }
        /// <summary>Data Transparent Translation 1.</summary>
        [Register("DTT1", Group = "MMU", DisplayOrder = 4, Description = "Data Transparent Translation 1", BitWidth = 32)]
        public uint DTT1 { get => _cpu.State.DTT1; set => _cpu.State.DTT1 = value; }
        /// <summary>MMU Status Register.</summary>
        [Register("MMUSR", Group = "MMU", DisplayOrder = 5, Description = "MMU Status Register", BitWidth = 32)]
        public uint MMUSR { get => _cpu.State.MMUSR; set => _cpu.State.MMUSR = value; }
        /// <summary>User Root Pointer (68040; 68030 via PMOVE).</summary>
        [Register("URP", Group = "MMU", DisplayOrder = 6, Description = "User Root Pointer", IsAddressRegister = true, BitWidth = 32)]
        public uint URP { get => _cpu.State.URP; set => _cpu.State.URP = value; }
        /// <summary>Supervisor Root Pointer.</summary>
        [Register("SRP", Group = "MMU", DisplayOrder = 7, Description = "Supervisor Root Pointer", IsAddressRegister = true, BitWidth = 32)]
        public uint SRP { get => _cpu.State.SRP; set => _cpu.State.SRP = value; }
        /// <summary>CPU Root Pointer (68030 PMOVE; 68040 uses URP).</summary>
        [Register("CRP", Group = "MMU", DisplayOrder = 8, Description = "CPU Root Pointer (68030)", IsAddressRegister = true, BitWidth = 32)]
        public uint CRP { get => _cpu.State.CRP; set => _cpu.State.CRP = value; }
        /// <summary>SRP upper 32 bits — descriptor type + limit (68030).</summary>
        [Register("SRPLimit", Group = "MMU", DisplayOrder = 9, Description = "SRP descriptor type + limit (68030)", BitWidth = 32)]
        public uint SRPLimit { get => _cpu.State.SRPLimit; set => _cpu.State.SRPLimit = value; }
        /// <summary>CRP upper 32 bits — descriptor type + limit (68030).</summary>
        [Register("CRPLimit", Group = "MMU", DisplayOrder = 10, Description = "CRP descriptor type + limit (68030)", BitWidth = 32)]
        public uint CRPLimit { get => _cpu.State.CRPLimit; set => _cpu.State.CRPLimit = value; }

        // ── FPU (Group "FPU") ─────────────────────────────────────────────
        // FP0..FP7 are exposed as ulong (raw bit pattern via BitConverter) so the
        // debugger can show the IEEE-754 bits; consumers convert to double for
        // arithmetic display. FPCR/FPSR/FPIAR are 32-bit control registers.

        /// <summary>FP0 register — raw 64-bit IEEE-754 bit pattern.</summary>
        [Register("FP0", Group = "FPU", DisplayOrder = 0, Description = "FP0 (IEEE-754 bit pattern)", BitWidth = 64)]
        public ulong FP0 { get => (ulong)BitConverter.DoubleToInt64Bits(_cpu.State.Fpu.FP0); set => _cpu.State.Fpu.FP0 = BitConverter.Int64BitsToDouble((long)value); }
        /// <summary>FP1 register — raw 64-bit IEEE-754 bit pattern.</summary>
        [Register("FP1", Group = "FPU", DisplayOrder = 1, Description = "FP1 (IEEE-754 bit pattern)", BitWidth = 64)]
        public ulong FP1 { get => (ulong)BitConverter.DoubleToInt64Bits(_cpu.State.Fpu.FP1); set => _cpu.State.Fpu.FP1 = BitConverter.Int64BitsToDouble((long)value); }
        /// <summary>FP2 register — raw 64-bit IEEE-754 bit pattern.</summary>
        [Register("FP2", Group = "FPU", DisplayOrder = 2, Description = "FP2 (IEEE-754 bit pattern)", BitWidth = 64)]
        public ulong FP2 { get => (ulong)BitConverter.DoubleToInt64Bits(_cpu.State.Fpu.FP2); set => _cpu.State.Fpu.FP2 = BitConverter.Int64BitsToDouble((long)value); }
        /// <summary>FP3 register — raw 64-bit IEEE-754 bit pattern.</summary>
        [Register("FP3", Group = "FPU", DisplayOrder = 3, Description = "FP3 (IEEE-754 bit pattern)", BitWidth = 64)]
        public ulong FP3 { get => (ulong)BitConverter.DoubleToInt64Bits(_cpu.State.Fpu.FP3); set => _cpu.State.Fpu.FP3 = BitConverter.Int64BitsToDouble((long)value); }
        /// <summary>FP4 register — raw 64-bit IEEE-754 bit pattern.</summary>
        [Register("FP4", Group = "FPU", DisplayOrder = 4, Description = "FP4 (IEEE-754 bit pattern)", BitWidth = 64)]
        public ulong FP4 { get => (ulong)BitConverter.DoubleToInt64Bits(_cpu.State.Fpu.FP4); set => _cpu.State.Fpu.FP4 = BitConverter.Int64BitsToDouble((long)value); }
        /// <summary>FP5 register — raw 64-bit IEEE-754 bit pattern.</summary>
        [Register("FP5", Group = "FPU", DisplayOrder = 5, Description = "FP5 (IEEE-754 bit pattern)", BitWidth = 64)]
        public ulong FP5 { get => (ulong)BitConverter.DoubleToInt64Bits(_cpu.State.Fpu.FP5); set => _cpu.State.Fpu.FP5 = BitConverter.Int64BitsToDouble((long)value); }
        /// <summary>FP6 register — raw 64-bit IEEE-754 bit pattern.</summary>
        [Register("FP6", Group = "FPU", DisplayOrder = 6, Description = "FP6 (IEEE-754 bit pattern)", BitWidth = 64)]
        public ulong FP6 { get => (ulong)BitConverter.DoubleToInt64Bits(_cpu.State.Fpu.FP6); set => _cpu.State.Fpu.FP6 = BitConverter.Int64BitsToDouble((long)value); }
        /// <summary>FP7 register — raw 64-bit IEEE-754 bit pattern.</summary>
        [Register("FP7", Group = "FPU", DisplayOrder = 7, Description = "FP7 (IEEE-754 bit pattern)", BitWidth = 64)]
        public ulong FP7 { get => (ulong)BitConverter.DoubleToInt64Bits(_cpu.State.Fpu.FP7); set => _cpu.State.Fpu.FP7 = BitConverter.Int64BitsToDouble((long)value); }

        /// <summary>FPU Control Register.</summary>
        [Register("FPCR", Group = "FPU", DisplayOrder = 8, Description = "FPU Control Register", BitWidth = 32)]
        public uint FPCR { get => _cpu.State.Fpu.FPCR; set => _cpu.State.Fpu.FPCR = value; }
        /// <summary>FPU Status Register.</summary>
        [Register("FPSR", Group = "FPU", DisplayOrder = 9, Description = "FPU Status Register", BitWidth = 32)]
        public uint FPSR { get => _cpu.State.Fpu.FPSR; set => _cpu.State.Fpu.FPSR = value; }
        /// <summary>FPU Instruction Address Register.</summary>
        [Register("FPIAR", Group = "FPU", DisplayOrder = 10, Description = "FPU Instruction Address Register", IsAddressRegister = true, BitWidth = 32)]
        public uint FPIAR { get => _cpu.State.Fpu.FPIAR; set => _cpu.State.Fpu.FPIAR = value; }

        // ── 68060 only (Group "60+") ──────────────────────────────────────

        /// <summary>Processor Configuration Register — 68060 only.</summary>
        [Register("PCR", Group = "60+", DisplayOrder = 0, Description = "Processor Configuration Register (68060)", BitWidth = 32)]
        public uint PCR { get => _cpu.State.PCR; set => _cpu.State.PCR = value; }

        // ── Cycles (Group "Cycles") ───────────────────────────────────────

        /// <summary>Cycles consumed by the current instruction.</summary>
        [Register("Cycles", Group = "Cycles", DisplayOrder = 0, Description = "Cycles consumed by current instruction", IsReadOnly = true, BitWidth = 32)]
        public int Cycles { get => _cpu.State.Cycles; set => _cpu.State.Cycles = value; }
        /// <summary>Total cycles consumed since last reset.</summary>
        [Register("TotalCycles", Group = "Cycles", DisplayOrder = 1, Description = "Total cycles since reset", IsReadOnly = true, BitWidth = 64)]
        public long TotalCyclesRegister { get => _cpu.State.TotalCycles; set => _cpu.State.TotalCycles = value; }

        // ── Bus (Group "Bus") ─────────────────────────────────────────────

        /// <summary>Current function-code value on FC0–FC2 pins.</summary>
        [Register("FC", Group = "Bus", DisplayOrder = 0, Description = "Function Code FC0-FC2", BitWidth = 8)]
        public int FunctionCode { get => _cpu.State.FunctionCode; set => _cpu.State.FunctionCode = value; }
        /// <summary>MOVES function-code override (used during MOVES).</summary>
        [Register("FCOverride", Group = "Bus", DisplayOrder = 1, Description = "MOVES Function Code override value", BitWidth = 8)]
        public int FunctionCodeOverride { get => _cpu.State.FunctionCodeOverride; set => _cpu.State.FunctionCodeOverride = value; }
        /// <summary>Non-zero while MOVES override is in effect.</summary>
        [Register("HasFCOverride", Group = "Bus", DisplayOrder = 2, Description = "MOVES Function Code override active", BitWidth = 1)]
        public bool HasFunctionCodeOverride { get => _cpu.State.HasFunctionCodeOverride != 0; set => _cpu.State.HasFunctionCodeOverride = value ? 1 : 0; }

        /// <summary>
        /// 68000 flag string — uppercase=set, lowercase=clear, in the order X N Z V C.
        /// </summary>
        public override string GetFlagsAsString()
        {
            // CCR layout (low byte of SR): X N Z V C — the canonical 68K display order.
            char x = X ? 'X' : 'x';
            char n = N ? 'N' : 'n';
            char z = Z ? 'Z' : 'z';
            char v = V ? 'V' : 'v';
            char c = C ? 'C' : 'c';
            return $"{x}{n}{z}{v}{c}";
        }

        /// <summary>Parse a flag string emitted by <see cref="GetFlagsAsString"/> and apply it.</summary>
        /// <param name="flagsString">Five-character flag string in X N Z V C order; uppercase sets, lowercase clears.</param>
        public override void SetFlagsFromString(string flagsString)
        {
            if (string.IsNullOrEmpty(flagsString)) return;
            for (int i = 0; i < flagsString.Length; i++)
            {
                char ch = flagsString[i];
                switch (ch)
                {
                    case 'X': X = true; break;
                    case 'x': X = false; break;
                    case 'N': N = true; break;
                    case 'n': N = false; break;
                    case 'Z': Z = true; break;
                    case 'z': Z = false; break;
                    case 'V': V = true; break;
                    case 'v': V = false; break;
                    case 'C': C = true; break;
                    case 'c': C = false; break;
                }
            }
        }

        /// <summary>Populate <see cref="RegisterInfo.Flags"/> with the 68K-specific flag string for the debugger UI.</summary>
        public override RegisterInfo GetRegisterInfo()
        {
            RegisterInfo info = base.GetRegisterInfo();
            info.Flags = GetFlagsAsString();
            return info;
        }
    }
}
