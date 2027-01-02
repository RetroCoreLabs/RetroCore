//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// Zilog Z80 CPU registers, in two views of the same state.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Hot-path state lives in the public <see cref="State"/> field of type <see cref="CpuStateZ80"/> (mutable struct,
    /// public fields, zero accessor overhead). The view for the debugger, the user interface and register reflection is
    /// the <c>[Register]</c>-decorated properties on this class, each a thin pass-through that reads and writes the
    /// struct fields directly.
    /// </para>
    /// <para>
    /// Groups: Core (PC, FLAGS), Main (A/B/C/D/E/H/L/F and the AF/BC/DE/HL composites), Shadow (A'/B'/.../L' and the
    /// AF'/BC'/DE'/HL' composites), Special (I, R), Index (IX, IY), Control (SP).
    /// </para>
    /// </remarks>
    [RegisterGroup("Core", "== Program Counter and Status ==", 1)]
    [RegisterGroup("Main", "== Main Registers ==", 2)]
    [RegisterGroup("Shadow", "== Shadow Registers ==", 3)]
    [RegisterGroup("Special", "== Special Purpose Registers ==", 4)]
    [RegisterGroup("Index", "== Index Registers ==", 5)]
    [RegisterGroup("Control", "== Control Registers ==", 6)]
    public class Z80Registers : RegistersBase
    {
        /// <summary>
        /// Hot-path state: a mutable struct with public fields.
        /// </summary>
        /// <remarks>
        /// It must be a field and not a property, so <c>_regs.State.A = x</c> mutates in place; a property getter would
        /// return a copy.
        /// </remarks>
        public CpuStateZ80 State;

        /// <summary>
        /// The instruction that was fetched for this dispatch.
        /// </summary>
        /// <remarks>
        /// Held on the registers rather than on the CPU itself, so instruction handlers can read <c>_regs.Fetched</c>
        /// without a back-pointer to the CPU. The Intel 8080 package has the same layout.
        /// </remarks>
        public Z80FetchedInstruction? FetchedInstruction;

        /// <summary>
        /// Construct registers and reset them to the Z80 power-on state.
        /// </summary>
        public Z80Registers()
        {
            ResetRegs();
        }

        /// <summary>
        /// Gets <see cref="FetchedInstruction"/> under the short name the handlers use.
        /// </summary>
        public Z80FetchedInstruction? Fetched => FetchedInstruction;

        #region Core

        /// <summary>
        /// Program Counter. Z80 has a 16-bit address bus so high bits are always zero.
        /// </summary>
        [Register("PC", Group = "Core", DisplayOrder = 0, Description = "Program Counter - Next instruction address", IsPC = true, IsAddressRegister = true, BitWidth = 16)]
        public override uint PC { get => State.PC; set => State.PC = (ushort)value; }

        /// <summary>
        /// FLAGS register — the full 8-bit F register exposed as uint for the debugger-reflection surface.
        /// </summary>
        [Register("FLAGS", Group = "Core", DisplayOrder = 1, Description = "CPU Status Register", IsFlagsRegister = true, BitWidth = 8, ShowInTrace = true, TraceOrder = 0)]
        public override uint FLAGS { get => (uint)State.F; set => State.F = (Z80Flags)(value & 0xFF); }

        #endregion

        #region Main 8-bit

        /// <summary>
        /// Accumulator.
        /// </summary>
        [Register("A", Group = "Main", DisplayOrder = 0, Description = "Accumulator - Primary arithmetic and logic register", BitWidth = 8, ShowInTrace = true, TraceOrder = 1)]
        public byte A { get => State.A; set => State.A = value; }

        /// <summary>
        /// Flag register (bit layout matches <see cref="Z80Flags"/>).
        /// </summary>
        [Register("F", Group = "Main", DisplayOrder = 1, Description = "Flags register - CPU state flags (S Z H P N C)", BitWidth = 8)]
        public Z80Flags F { get => State.F; set => State.F = value; }

        /// <summary>
        /// General-purpose register B.
        /// </summary>
        [Register("B", Group = "Main", DisplayOrder = 2, Description = "General purpose register B", BitWidth = 8, ShowInTrace = true, TraceOrder = 2)]
        public byte B { get => State.B; set => State.B = value; }

        /// <summary>
        /// General-purpose register C.
        /// </summary>
        [Register("C", Group = "Main", DisplayOrder = 3, Description = "General purpose register C", BitWidth = 8, ShowInTrace = true, TraceOrder = 3)]
        public byte C { get => State.C; set => State.C = value; }

        /// <summary>
        /// General-purpose register D.
        /// </summary>
        [Register("D", Group = "Main", DisplayOrder = 4, Description = "General purpose register D", BitWidth = 8, ShowInTrace = true, TraceOrder = 4)]
        public byte D { get => State.D; set => State.D = value; }

        /// <summary>
        /// General-purpose register E.
        /// </summary>
        [Register("E", Group = "Main", DisplayOrder = 5, Description = "General purpose register E", BitWidth = 8, ShowInTrace = true, TraceOrder = 5)]
        public byte E { get => State.E; set => State.E = value; }

        /// <summary>
        /// General-purpose register H.
        /// </summary>
        [Register("H", Group = "Main", DisplayOrder = 6, Description = "General purpose register H", BitWidth = 8, ShowInTrace = true, TraceOrder = 6)]
        public byte H { get => State.H; set => State.H = value; }

        /// <summary>
        /// General-purpose register L.
        /// </summary>
        [Register("L", Group = "Main", DisplayOrder = 7, Description = "General purpose register L", BitWidth = 8, ShowInTrace = true, TraceOrder = 7)]
        public byte L { get => State.L; set => State.L = value; }

        #endregion

        #region Main 16-bit composites

        /// <summary>
        /// Register pair AF — the accumulator + flags as a single 16-bit value. Writes split into A and F.
        /// </summary>
        [Register("AF", Group = "Main", DisplayOrder = 8, Description = "16-bit composite register AF (A:F)", BitWidth = 16)]
        public ushort AF
        {
            get => (ushort)((State.A << 8) | (byte)State.F);
            set { State.A = (byte)(value >> 8); State.F = (Z80Flags)(value & 0xFF); }
        }

        /// <summary>
        /// Register pair BC — B is the high byte, C is the low byte.
        /// </summary>
        [Register("BC", Group = "Main", DisplayOrder = 9, Description = "16-bit composite register BC (B:C)", BitWidth = 16)]
        public ushort BC
        {
            get => (ushort)((State.B << 8) | State.C);
            set { State.B = (byte)(value >> 8); State.C = (byte)(value & 0xFF); }
        }

        /// <summary>
        /// Register pair DE — D is the high byte, E is the low byte.
        /// </summary>
        [Register("DE", Group = "Main", DisplayOrder = 10, Description = "16-bit composite register DE (D:E)", BitWidth = 16)]
        public ushort DE
        {
            get => (ushort)((State.D << 8) | State.E);
            set { State.D = (byte)(value >> 8); State.E = (byte)(value & 0xFF); }
        }

        /// <summary>
        /// Register pair HL — the default 16-bit memory pointer. H is the high byte, L is the low byte.
        /// </summary>
        [Register("HL", Group = "Main", DisplayOrder = 11, Description = "16-bit composite register HL (H:L)", BitWidth = 16)]
        public ushort HL
        {
            get => (ushort)((State.H << 8) | State.L);
            set { State.H = (byte)(value >> 8); State.L = (byte)(value & 0xFF); }
        }

        #endregion

        #region Shadow 8-bit

        /// <summary>
        /// Shadow accumulator (A'). Swapped with <see cref="A"/> by <c>EX AF,AF'</c>.
        /// </summary>
        [Register("A'", Group = "Shadow", DisplayOrder = 0, Description = "Shadow accumulator register", BitWidth = 8)]
        public byte A1 { get => State.A1; set => State.A1 = value; }

        /// <summary>
        /// Shadow flags (F'). Swapped with <see cref="F"/> by <c>EX AF,AF'</c>.
        /// </summary>
        [Register("F'", Group = "Shadow", DisplayOrder = 1, Description = "Shadow flags register", BitWidth = 8)]
        public Z80Flags F1 { get => State.F1; set => State.F1 = value; }

        /// <summary>
        /// Shadow B. Swapped with <see cref="B"/> by <c>EXX</c>.
        /// </summary>
        [Register("B'", Group = "Shadow", DisplayOrder = 2, Description = "Shadow register B", BitWidth = 8)]
        public byte B1 { get => State.B1; set => State.B1 = value; }

        /// <summary>
        /// Shadow C. Swapped with <see cref="C"/> by <c>EXX</c>.
        /// </summary>
        [Register("C'", Group = "Shadow", DisplayOrder = 3, Description = "Shadow register C", BitWidth = 8)]
        public byte C1 { get => State.C1; set => State.C1 = value; }

        /// <summary>
        /// Shadow D. Swapped with <see cref="D"/> by <c>EXX</c>.
        /// </summary>
        [Register("D'", Group = "Shadow", DisplayOrder = 4, Description = "Shadow register D", BitWidth = 8)]
        public byte D1 { get => State.D1; set => State.D1 = value; }

        /// <summary>
        /// Shadow E. Swapped with <see cref="E"/> by <c>EXX</c>.
        /// </summary>
        [Register("E'", Group = "Shadow", DisplayOrder = 5, Description = "Shadow register E", BitWidth = 8)]
        public byte E1 { get => State.E1; set => State.E1 = value; }

        /// <summary>
        /// Shadow H. Swapped with <see cref="H"/> by <c>EXX</c>.
        /// </summary>
        [Register("H'", Group = "Shadow", DisplayOrder = 6, Description = "Shadow register H", BitWidth = 8)]
        public byte H1 { get => State.H1; set => State.H1 = value; }

        /// <summary>
        /// Shadow L. Swapped with <see cref="L"/> by <c>EXX</c>.
        /// </summary>
        [Register("L'", Group = "Shadow", DisplayOrder = 7, Description = "Shadow register L", BitWidth = 8)]
        public byte L1 { get => State.L1; set => State.L1 = value; }

        #endregion

        #region Shadow 16-bit composites

        /// <summary>
        /// Shadow register pair AF'.
        /// </summary>
        [Register("AF'", Group = "Shadow", DisplayOrder = 8, Description = "16-bit shadow composite register AF' (A':F')", BitWidth = 16)]
        public ushort AF1
        {
            get => (ushort)((State.A1 << 8) | (byte)State.F1);
            set { State.A1 = (byte)(value >> 8); State.F1 = (Z80Flags)(value & 0xFF); }
        }

        /// <summary>
        /// Shadow register pair BC'.
        /// </summary>
        [Register("BC'", Group = "Shadow", DisplayOrder = 9, Description = "16-bit shadow composite register BC' (B':C')", BitWidth = 16)]
        public ushort BC1
        {
            get => (ushort)((State.B1 << 8) | State.C1);
            set { State.B1 = (byte)(value >> 8); State.C1 = (byte)(value & 0xFF); }
        }

        /// <summary>
        /// Shadow register pair DE'.
        /// </summary>
        [Register("DE'", Group = "Shadow", DisplayOrder = 10, Description = "16-bit shadow composite register DE' (D':E')", BitWidth = 16)]
        public ushort DE1
        {
            get => (ushort)((State.D1 << 8) | State.E1);
            set { State.D1 = (byte)(value >> 8); State.E1 = (byte)(value & 0xFF); }
        }

        /// <summary>
        /// Shadow register pair HL'.
        /// </summary>
        [Register("HL'", Group = "Shadow", DisplayOrder = 11, Description = "16-bit shadow composite register HL' (H':L')", BitWidth = 16)]
        public ushort HL1
        {
            get => (ushort)((State.H1 << 8) | State.L1);
            set { State.H1 = (byte)(value >> 8); State.L1 = (byte)(value & 0xFF); }
        }

        #endregion

        #region Special + Index + Control

        /// <summary>
        /// Interrupt-vector register. In <see cref="InterruptMode.Mode2"/> supplies the high byte of the vector-table
        /// address.
        /// </summary>
        [Register("I", Group = "Special", DisplayOrder = 0, Description = "Interrupt vector register", BitWidth = 8)]
        public byte I { get => State.I; set => State.I = value; }

        /// <summary>
        /// Memory-refresh counter. Incremented on every M1 cycle.
        /// </summary>
        [Register("R", Group = "Special", DisplayOrder = 1, Description = "Memory refresh register", BitWidth = 8)]
        public byte R { get => State.R; set => State.R = value; }

        /// <summary>
        /// Index register X — used by DD-prefix addressing modes.
        /// </summary>
        [Register("IX", Group = "Index", DisplayOrder = 0, Description = "Index register X", BitWidth = 16)]
        public ushort IX { get => State.IX; set => State.IX = value; }

        /// <summary>
        /// Index register Y — used by FD-prefix addressing modes.
        /// </summary>
        [Register("IY", Group = "Index", DisplayOrder = 1, Description = "Index register Y", BitWidth = 16)]
        public ushort IY { get => State.IY; set => State.IY = value; }

        /// <summary>
        /// Stack Pointer.
        /// </summary>
        [Register("SP", Group = "Control", DisplayOrder = 0, Description = "Stack Pointer", BitWidth = 16, ShowInTrace = true, TraceOrder = 8)]
        public ushort SP { get => State.SP; set => State.SP = value; }

        #endregion

        #region Interrupt state (non-reflection)

        /// <summary>
        /// Interrupt flip-flop 1 — controls whether maskable interrupts are accepted.
        /// </summary>
        public bool IFF1 { get => State.IFF1; set => State.IFF1 = value; }

        /// <summary>
        /// Interrupt flip-flop 2 — saved snapshot of IFF1 at NMI entry, restored by RETN.
        /// </summary>
        public bool IFF2 { get => State.IFF2; set => State.IFF2 = value; }

        /// <summary>
        /// Current interrupt mode — 0, 1, or 2. Selected by the <c>IM n</c> instruction.
        /// </summary>
        public InterruptMode InterruptMode { get => State.InterruptMode; set => State.InterruptMode = value; }

        /// <summary>
        /// MEMPTR (aka WZ) — internal register that tracks effective addresses and affects undocumented flag bits.
        /// </summary>
        public ushort MEMPTR { get => State.MEMPTR; set => State.MEMPTR = value; }

        #endregion

        #region Runtime counters

        /// <summary>
        /// Cycles remaining on the current instruction — ticks down one per clock pulse.
        /// </summary>
        public int Cycles { get => State.Cycles; set => State.Cycles = value; }

        /// <summary>
        /// Monotonic retired-instruction counter since last reset.
        /// </summary>
        public long TotalInstructionsExecuted { get => State.TotalInstructionsExecuted; set => State.TotalInstructionsExecuted = value; }

        /// <summary>
        /// CPU-wide stop/halt latch bits. HALT sets <see cref="StopMode.WAIT"/> here.
        /// </summary>
        public StopMode StopMode { get => State.StopMode; set => State.StopMode = value; }

        #endregion

        /// <summary>
        /// Reset every register / flag / interrupt bit to Z80 power-on state (all zero, IM0, interrupts disabled, CPU
        /// not halted).
        /// </summary>
        public void ResetRegs()
        {
            State = default;
            ClearAllIrqFlags();
        }
    }
}
