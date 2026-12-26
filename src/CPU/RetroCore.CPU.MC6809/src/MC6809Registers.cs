//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;

namespace RetroCore.CPU.MC6809
{
    /// <summary>
    /// Motorola 6809 CPU Registers — <b>dual surface</b>. The hot path stores
    /// all register state in a public <see cref="State"/> field of
    /// <see cref="CpuState6809"/> (mutable struct, public fields, zero accessor
    /// overhead). The debugger / UI / register-info reflection surface is the
    /// <c>[Register]</c>-decorated properties on this class, each a thin
    /// pass-through that reads / writes the struct fields directly.
    /// </summary>
    /// <remarks>
    /// <para>Groups: <b>Core</b> (PC, FLAGS), <b>Accumulators</b> (A, B, D),
    /// <b>Index</b> (X, Y), <b>Control</b> (S, U, DP), <b>Debug</b> (EA, REL,
    /// MODE).</para>
    /// </remarks>
    [RegisterGroup("Core", "== Program Counter and Status ==", 1)]
    [RegisterGroup("Accumulators", "== Accumulator Registers A, B, D ==", 2)]
    [RegisterGroup("Index", "== Index Registers X, Y ==", 3)]
    [RegisterGroup("Control", "== Control and Stack Registers ==", 4)]
    [RegisterGroup("Debug", "== Debug and Analysis Registers ==", 5)]
    public class MC6809Registers : RegistersBase
    {
        /// <summary>
        /// Hot-path state — <b>public mutable struct</b>, public fields. Must be
        /// a field (not a property) so <c>_regs.State.A = x</c> mutates in place.
        /// A property getter would return a copy.
        /// </summary>
        public CpuState6809 State;

        /// <summary>
        /// Currently-decoded instruction fetched for this dispatch. Held on
        /// the registers (rather than on the CPU itself) so instruction
        /// handlers can read <c>_regs.fetched</c> directly without a
        /// back-pointer to the CPU.
        /// </summary>
        public MC6809FetchedInstruction? fetchedInstructionRef;

        /// <summary>Convenience accessor for <see cref="fetchedInstructionRef"/> — handler code reads <c>_regs.fetched</c>.</summary>
        public MC6809FetchedInstruction? fetched => fetchedInstructionRef;

        /// <summary>Construct registers and reset them to the 6809 power-on state.</summary>
        public MC6809Registers()
        {
            ResetRegs();
        }

        #region Core

        /// <summary>Program Counter. 6809 has a 16-bit address bus so high bits are always zero.</summary>
        [Register("PC", Group = "Core", DisplayOrder = 0, Description = "Program Counter - Next instruction address", IsPC = true, IsAddressRegister = true, BitWidth = 16)]
        public override uint PC
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.PC;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.PC = (ushort)value;
        }

        /// <summary>FLAGS register — the full 8-bit Condition Code register exposed as uint for the debugger-reflection surface.</summary>
        [Register("FLAGS", Group = "Core", DisplayOrder = 1, Description = "CPU Status Register", IsFlagsRegister = true, BitWidth = 8, ShowInTrace = true, TraceOrder = 0)]
        public override uint FLAGS
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (uint)State.CC;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.CC = (CCFlags)(value & 0xFF);
        }

        #endregion

        #region Accumulators

        /// <summary>Accumulator A — primary 8-bit arithmetic register. Upper byte of <c>D</c>.</summary>
        [Register("A", Group = "Accumulators", DisplayOrder = 0, Description = "Accumulator A - Primary 8-bit arithmetic register", BitWidth = 8, ShowInTrace = true, TraceOrder = 1)]
        public byte A
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.A;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.A = value;
        }

        /// <summary>Accumulator B — secondary 8-bit arithmetic register. Lower byte of <c>D</c>.</summary>
        [Register("B", Group = "Accumulators", DisplayOrder = 1, Description = "Accumulator B - Secondary 8-bit arithmetic register", BitWidth = 8, ShowInTrace = true, TraceOrder = 2)]
        public byte B
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.B;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.B = value;
        }

        /// <summary>D register — 16-bit combined <c>A:B</c> accumulator. <c>A</c> is the high byte, <c>B</c> is the low byte.</summary>
        [Register("D", Group = "Accumulators", DisplayOrder = 2, Description = "D register - 16-bit combined A:B accumulator", BitWidth = 16)]
        public ushort D
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (ushort)((State.A << 8) | State.B);
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set { State.A = (byte)(value >> 8); State.B = (byte)(value & 0xFF); }
        }

        #endregion

        #region Index

        /// <summary>Index register X — 16-bit addressing register.</summary>
        [Register("X", Group = "Index", DisplayOrder = 0, Description = "Index register X - 16-bit addressing register", BitWidth = 16, ShowInTrace = true, TraceOrder = 4)]
        public ushort X
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.X;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.X = value;
        }

        /// <summary>Index register Y — 16-bit addressing register.</summary>
        [Register("Y", Group = "Index", DisplayOrder = 1, Description = "Index register Y - 16-bit addressing register", BitWidth = 16, ShowInTrace = true, TraceOrder = 5)]
        public ushort Y
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.Y;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.Y = value;
        }

        #endregion

        #region Control

        /// <summary>System (hardware) stack pointer. Used by interrupts, <c>JSR</c> / <c>BSR</c>, and <c>PSHS</c> / <c>PULS</c>.</summary>
        [Register("S", Group = "Control", DisplayOrder = 0, Description = "System stack pointer - Hardware interrupt stack", BitWidth = 16, ShowInTrace = true, TraceOrder = 7)]
        public ushort S
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.S;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.S = value;
        }

        /// <summary>User (software) stack pointer. Manipulated by <c>PSHU</c> / <c>PULU</c>.</summary>
        [Register("U", Group = "Control", DisplayOrder = 1, Description = "User stack pointer - Software interrupt stack", BitWidth = 16, ShowInTrace = true, TraceOrder = 6)]
        public ushort U
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.U;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.U = value;
        }

        /// <summary>Direct-page register — supplies the high byte for direct-mode addressing.</summary>
        [Register("DP", Group = "Control", DisplayOrder = 2, Description = "Direct page register - High byte for direct addressing", BitWidth = 8, ShowInTrace = true, TraceOrder = 3)]
        public byte DP
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.DP;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.DP = value;
        }

        /// <summary>Raw Condition Code register — typed access for instruction handlers.</summary>
        public CCFlags CC
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.CC;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.CC = value;
        }

        #endregion

        #region Individual CC-bit helpers

        /// <summary>Entire flag (bit 7) — 1 when a full register set was pushed on the last interrupt entry.</summary>
        public bool CC_E
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (State.CC & CCFlags.E) != 0;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.CC = value ? (State.CC | CCFlags.E) : (State.CC & ~CCFlags.E);
        }

        /// <summary>FIRQ mask (bit 6) — 1 = fast interrupts disabled.</summary>
        public bool CC_F
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (State.CC & CCFlags.F) != 0;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.CC = value ? (State.CC | CCFlags.F) : (State.CC & ~CCFlags.F);
        }

        /// <summary>Half-carry flag (bit 5) — carry from bit 3 to bit 4 on 8-bit ops, used by <c>DAA</c>.</summary>
        public bool CC_H
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (State.CC & CCFlags.H) != 0;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.CC = value ? (State.CC | CCFlags.H) : (State.CC & ~CCFlags.H);
        }

        /// <summary>IRQ mask (bit 4) — 1 = maskable interrupts disabled.</summary>
        public bool CC_I
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (State.CC & CCFlags.I) != 0;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.CC = value ? (State.CC | CCFlags.I) : (State.CC & ~CCFlags.I);
        }

        /// <summary>Negative flag (bit 3) — MSB of the last result.</summary>
        public bool CC_N
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (State.CC & CCFlags.N) != 0;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.CC = value ? (State.CC | CCFlags.N) : (State.CC & ~CCFlags.N);
        }

        /// <summary>Zero flag (bit 2) — set when the last result was zero.</summary>
        public bool CC_Z
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (State.CC & CCFlags.Z) != 0;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.CC = value ? (State.CC | CCFlags.Z) : (State.CC & ~CCFlags.Z);
        }

        /// <summary>Overflow flag (bit 1) — signed-arithmetic overflow.</summary>
        public bool CC_V
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (State.CC & CCFlags.V) != 0;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.CC = value ? (State.CC | CCFlags.V) : (State.CC & ~CCFlags.V);
        }

        /// <summary>Carry flag (bit 0) — carry / borrow out of the MSB on arithmetic ops.</summary>
        public bool CC_C
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (State.CC & CCFlags.C) != 0;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.CC = value ? (State.CC | CCFlags.C) : (State.CC & ~CCFlags.C);
        }

        #endregion

        #region Wait / interrupt state (non-reflection)

        /// <summary>True while the CPU is halted by <c>SYNC</c> — resumes on any unmasked interrupt.</summary>
        public bool WaitingForSync
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.WaitingForSync;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.WaitingForSync = value;
        }

        /// <summary>True while the CPU is halted by <c>CWAI</c> — register frame is already on <c>S</c>.</summary>
        public bool WaitingForCwai
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.WaitingForCwai;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.WaitingForCwai = value;
        }

        /// <summary>Set for one instruction after an NMI was serviced — used by SYNC wake-up suppression.</summary>
        public bool NmiWasPrevious
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.NmiWasPrevious;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.NmiWasPrevious = value;
        }

        #endregion

        #region Runtime counters

        /// <summary>Cycles consumed by the current instruction.</summary>
        public int Cycles
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.Cycles;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.Cycles = value;
        }

        /// <summary>Monotonic retired-instruction counter since the last reset.</summary>
        public long TotalInstructionsExecuted
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.TotalInstructionsExecuted;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.TotalInstructionsExecuted = value;
        }

        /// <summary>CPU-wide stop / halt latch bits. <c>SYNC</c> / <c>CWAI</c> set <see cref="StopMode.WAIT"/> here.</summary>
        public StopMode stopMode
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.stopMode;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.stopMode = value;
        }

        #endregion

        #region Debug helpers (populated by fetch / execute)

        /// <summary>Fetched value for the current instruction — populated before Execute. Debugging aid.</summary>
        [Register("FTCH", Group = "Debug", DisplayOrder = 0, Description = "Fetched value for current instruction", IsDebugRegister = true)]
        public ushort FetchedValue
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.FetchedValue;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.FetchedValue = value;
        }

        /// <summary>Friendly name of the memory region or IO device the fetched value came from.</summary>
        [Register("NAME", Group = "Debug", DisplayOrder = 1, Description = "Device name for current address", IsDebugRegister = true)]
        public string FetchedName { get; set; } = string.Empty;

        /// <summary>Effective memory address computed for the current instruction's access.</summary>
        [Register("EA", Group = "Debug", DisplayOrder = 2, Description = "Effective address for current instruction", IsDebugRegister = true, IsAddressRegister = true, BitWidth = 16)]
        public uint AddressAbsolute
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.AddressAbsolute;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.AddressAbsolute = value;
        }

        /// <summary>Relative offset following a branch instruction (before PC fold).</summary>
        [Register("REL", Group = "Debug", DisplayOrder = 3, Description = "Relative address for branch instructions", IsDebugRegister = true, IsAddressRegister = true)]
        public ushort AddressRelative
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.AddressRelative;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.AddressRelative = value;
        }

        /// <summary>Current instruction addressing mode as a string. Empty when no instruction is decoded.</summary>
        [Register("MODE", Group = "Debug", DisplayOrder = 4, Description = "Current instruction addressing mode", IsDebugRegister = true)]
        public string CurrentAddressingMode
        {
            get
            {
                MC6809FetchedInstruction? fi = fetchedInstructionRef;
                if (fi != null && fi.Instruction != null)
                {
                    return fi.Instruction.AddressingMode.ToString();
                }
                return "";
            }
        }

        /// <summary>The stored value (debugging aid — populated after Execute).</summary>
        public ushort StoredValue
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.StoredValue;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.StoredValue = value;
        }

        /// <summary>Flag set if the current instruction actually stored something.</summary>
        public bool StoredFlag
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.StoredFlag;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.StoredFlag = value;
        }

        /// <summary>Flag set if the current instruction actually fetched something.</summary>
        public bool FetchedFlag
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.FetchedFlag;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.FetchedFlag = value;
        }

        /// <summary>Post-byte for indexed addressing (legacy scratch field — kept for disassembler compatibility).</summary>
        public byte post
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.post;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.post = value;
        }

        /// <summary>Extra cycles added by the current instruction variant (e.g., indexed 5-bit vs 8-bit vs 16-bit).</summary>
        public byte extraCycles
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.extraCycles;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.extraCycles = value;
        }

        /// <summary>Last effective address calculated — used by the disassembler to display EA without recalculating.</summary>
        public ushort LastExecutedEA
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.LastExecutedEA;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.LastExecutedEA = value;
        }

        #endregion

        #region IRQ mirror hook

        /// <summary>
        /// Override the base hook so the <c>IrqFlags</c> bitmask is mirrored
        /// into <see cref="CpuState6809.PendingIrqMask"/> whenever it changes.
        /// Lets <c>CpuMC6809.ExecuteOne</c> sample the latch with a single
        /// byte test instead of three <see cref="RegistersBase.ReadIrqFlag"/>
        /// method calls per instruction.
        /// </summary>
        /// <param name="current">The new value of <c>IrqFlags</c> after the set/clear.</param>
        protected override void OnIrqFlagsChanged(IrqType current)
        {
            State.PendingIrqMask = (byte)current;
            State.NmiPending = (current & IrqType.NMI) != 0;
            State.IrqPending = (current & IrqType.IRQ) != 0;
            State.FirqPending = (current & IrqType.FIRQ) != 0;
        }

        #endregion

        #region Flag string helpers

        /// <summary>Generate the 8-character Condition Code string — uppercase = set, lowercase = clear. Layout: <c>EFHINZVC</c>.</summary>
        public string CalculateFlagsAsString()
        {
            return
                (CC_E ? "E" : "e") +
                (CC_F ? "F" : "f") +
                (CC_H ? "H" : "h") +
                (CC_I ? "I" : "i") +
                (CC_N ? "N" : "n") +
                (CC_Z ? "Z" : "z") +
                (CC_V ? "V" : "v") +
                (CC_C ? "C" : "c");
        }

        /// <summary>Override — emit 6809-specific EFHINZVC flag representation.</summary>
        public override string GetFlagsAsString()
        {
            return CalculateFlagsAsString();
        }

        /// <summary>Override — parse the 6809-specific EFHINZVC flag representation.</summary>
        public override void SetFlagsFromString(string flagsString)
        {
            if (string.IsNullOrEmpty(flagsString)) return;

            // Default post-reset state: IRQ + FIRQ masked, everything else clear.
            State.CC = CCFlags.I | CCFlags.F;

            for (int i = 0; i < flagsString.Length; i++)
            {
                switch (flagsString[i])
                {
                    case 'E': CC_E = true; break;
                    case 'F': CC_F = true; break;
                    case 'H': CC_H = true; break;
                    case 'I': CC_I = true; break;
                    case 'N': CC_N = true; break;
                    case 'Z': CC_Z = true; break;
                    case 'V': CC_V = true; break;
                    case 'C': CC_C = true; break;
                    // lowercase letters mean flag is clear (already handled by clearing all flags)
                    case 'e': CC_E = false; break;
                    case 'f': CC_F = false; break;
                    case 'h': CC_H = false; break;
                    case 'i': CC_I = false; break;
                    case 'n': CC_N = false; break;
                    case 'z': CC_Z = false; break;
                    case 'v': CC_V = false; break;
                    case 'c': CC_C = false; break;
                }
            }
        }

        /// <summary>Override <see cref="RegistersBase.GetRegisterInfo"/> so the debugger UI shows the 6809-specific flag string.</summary>
        public override RegisterInfo GetRegisterInfo()
        {
            RegisterInfo ri = base.GetRegisterInfo();
            ri.Flags = CalculateFlagsAsString();
            return ri;
        }

        /// <summary>Pack the <see cref="CCFlags"/> enum into its byte representation — direct cast (enum is byte-backed).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public byte CalculateFlagsToByte() => (byte)State.CC;

        /// <summary>Set every individual CC flag from the 8-bit silicon representation — direct cast (enum is byte-backed).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void SetFlagsFromByte(byte flags) => State.CC = (CCFlags)flags;

        #endregion

        #region Reset

        /// <summary>Reset every register / flag / interrupt bit to MC6809 power-on state. IRQ and FIRQ masked, all other flags clear.</summary>
        public void ResetRegs()
        {
            State = default;
            // Post-reset condition-code masks: IRQ and FIRQ disabled per 6809 spec.
            State.CC = CCFlags.I | CCFlags.F;

            fetchedInstructionRef = null;

            FetchedValue = 0;
            FetchedName = string.Empty;
            StoredValue = 0;
            StoredFlag = false;
            FetchedFlag = false;
            AddressAbsolute = 0xFFFF;
            AddressRelative = 0;
            LastExecutedEA = 0;
            post = 0;
            extraCycles = 0;

            ClearAllIrqFlags();
        }

        #endregion
    }
}
