//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;

// Reference to the base instruction descriptor so CurrentInstruction can type its slot.
using InstructionBase = RetroCore.CPU.Base.InstructionBase;

namespace RetroCore.CPU.MOS6502
{
    /// <summary>
    /// MOS 6502 / WDC 65C02 CPU Registers — <b>dual surface</b>. The hot path stores
    /// all register and flag state in a public <see cref="State"/> field of
    /// <see cref="CpuState6502"/> (mutable struct, public fields, zero accessor
    /// overhead). The debugger / UI / register-info reflection surface is the
    /// <c>[Register]</c>-decorated properties on this class, which are thin
    /// pass-throughs that read and write the struct fields directly.
    ///
    /// <para>Group ordering matches the legacy <c>Emulated.HW\MOS\CPU\MOS6502\Registers.cs</c>
    /// (Core, Main, Control, Flags, Debug) so the debugger register pane renders the
    /// 6502 in exactly the layout users already know.</para>
    ///
    /// <para><b>Which surface to use</b>: instruction handlers that matter for
    /// throughput read <c>_regs.State.A</c>, <c>_regs.State.C</c> directly; external
    /// callers (the debugger, tests that want named access, trace formatters) use the
    /// properties <c>_regs.A</c>, <c>_regs.C</c>. Both surfaces reflect the same
    /// underlying state.</para>
    /// </summary>
    [RegisterGroup("Core", "== Program Counter and Status ==", 1)]
    [RegisterGroup("Main", "== Main Registers ==", 2)]
    [RegisterGroup("Control", "== Control Registers ==", 3)]
    [RegisterGroup("Flags", "== Status Flags ==", 4)]
    [RegisterGroup("Debug", "== Debug helpers ==", 5)]
    public class MOS6502Registers : RegistersBase
    {
        /// <summary>
        /// Hot-path state — <b>public mutable struct</b>, public fields. Instruction
        /// handlers on the hot path read/write this directly (e.g.,
        /// <c>_regs.State.A = (byte)(_regs.State.A + value)</c>) to avoid property-
        /// accessor overhead. Declared as a field (not a property) so that
        /// <c>_regs.State.A = value</c> mutates in place — a property getter would
        /// return a copy of the struct and the assignment would be lost.
        /// </summary>
        public CpuState6502 State;

        /// <summary>Construct registers defaulting to the NMOS 6502 variant.</summary>
        public MOS6502Registers()
        {
            State.CpuLevel = CpuLevel6502.NMOS;
            ResetRegs();
        }

        /// <summary>
        /// Construct registers for a specific silicon variant so dispatch-table selection
        /// and flag semantics (NMOS decimal mode does not update N/V/Z; 65C02 does) match
        /// the target CPU.
        /// </summary>
        /// <param name="cpuLevel">Which 6502 variant these registers belong to.</param>
        public MOS6502Registers(CpuLevel6502 cpuLevel)
        {
            State.CpuLevel = cpuLevel;
            ResetRegs();
        }

        /// <summary>
        /// Silicon-variant selector — forwards to <see cref="CpuState6502.CpuLevel"/>.
        /// Set once at construction time; do not mutate at runtime.
        /// </summary>
        public CpuLevel6502 CpuLevel
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.CpuLevel;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.CpuLevel = value;
        }

        /// <summary>
        /// Cycles consumed by the current instruction — forwards to
        /// <see cref="CpuState6502.Cycles"/>. Kept as a property so instruction handlers
        /// that bump cycles on branch-taken / page-crossing see the final count.
        /// </summary>
        public int Cycles
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.Cycles;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.Cycles = value;
        }

        /// <summary>Monotonic retired-instruction counter — forwards to <see cref="CpuState6502.TotalInstructionsExecuted"/>.</summary>
        public long TotalInstructionsExecuted
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.TotalInstructionsExecuted;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.TotalInstructionsExecuted = value;
        }

        /// <summary>
        /// CPU-wide stop / halt latch — forwards to <see cref="CpuState6502.stopMode"/>.
        /// The NMOS JAM opcodes and the CMOS <c>STP</c> / <c>WAI</c> instructions
        /// populate this; the execute loop reads it to leave running state.
        /// </summary>
        public StopMode stopMode
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.stopMode;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.stopMode = value;
        }

        #region Main Registers

        /// <summary>Accumulator — primary arithmetic / logic register. Wraps <see cref="CpuState6502.A"/>.</summary>
        [Register("A", Group = "Main", DisplayOrder = 0, Description = "Accumulator - Primary arithmetic register", ShowInTrace = true, TraceOrder = 1)]
        public byte A
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.A;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.A = value;
        }

        /// <summary>Index register X — used for indexed addressing and the <c>TAX / TXA / TSX / TXS</c> family. Wraps <see cref="CpuState6502.X"/>.</summary>
        [Register("X", Group = "Main", DisplayOrder = 1, Description = "Index register X", ShowInTrace = true, TraceOrder = 2)]
        public byte X
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.X;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.X = value;
        }

        /// <summary>Index register Y — used for indexed addressing and the <c>TAY / TYA</c> pair. Wraps <see cref="CpuState6502.Y"/>.</summary>
        [Register("Y", Group = "Main", DisplayOrder = 2, Description = "Index register Y", ShowInTrace = true, TraceOrder = 3)]
        public byte Y
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.Y;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.Y = value;
        }

        #endregion Main Registers

        #region Control Registers

        /// <summary>
        /// Stack pointer — low byte only; the effective stack address is
        /// <c>0x0100 | SP</c>. Wraps <see cref="CpuState6502.SP"/>.
        /// </summary>
        [Register("SP", Group = "Control", DisplayOrder = 0, Description = "Stack Pointer (low byte of $0100..$01FF stack)", ShowInTrace = true, TraceOrder = 4)]
        public byte SP
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.SP;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.SP = value;
        }

        #endregion Control Registers

        #region Program Counter

        /// <summary>
        /// Program counter — 16-bit on the NMOS 6502 and 65C02. <see cref="RegistersBase.PC"/>
        /// is <c>uint</c> so every CPU has a common surface; this override forwards to
        /// <see cref="CpuState6502.PC"/>, clamping on write.
        /// </summary>
        [Register("PC", Group = "Core", DisplayOrder = 0, Description = "Program Counter", IsPC = true, IsAddressRegister = true, BitWidth = 16)]
        public override uint PC
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.PC;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.PC = (ushort)value;
        }

        #endregion Program Counter

        #region Status Flags (individual boolean surface)

        /// <summary>Negative / sign flag — status register bit 7. Wraps <see cref="CpuState6502.N"/>.</summary>
        [Register("N", Group = "Flags", DisplayOrder = 0, Description = "Negative/Sign flag - Set when bit 7 of result is set")]
        public bool N
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.N;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.N = value;
        }

        /// <summary>Overflow flag — status register bit 6. Wraps <see cref="CpuState6502.V"/>.</summary>
        [Register("V", Group = "Flags", DisplayOrder = 1, Description = "Overflow flag - Set when signed arithmetic overflow occurs")]
        public bool V
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.V;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.V = value;
        }

        /// <summary>
        /// Break flag — status register bit 4. Not a true hardware latch: it only lives
        /// in the status byte pushed onto the stack by BRK / PHP / IRQ / NMI. Kept as a
        /// field so handlers can pre-set it before the push. Wraps <see cref="CpuState6502.B"/>.
        /// </summary>
        [Register("B", Group = "Flags", DisplayOrder = 2, Description = "Break flag - Set when BRK instruction is executed")]
        public bool B
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.B;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.B = value;
        }

        /// <summary>Decimal mode flag — status register bit 3. Enables BCD arithmetic in ADC / SBC. Wraps <see cref="CpuState6502.D"/>.</summary>
        [Register("D", Group = "Flags", DisplayOrder = 3, Description = "Decimal mode flag - Enables BCD arithmetic")]
        public bool D
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.D;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.D = value;
        }

        /// <summary>Interrupt disable flag — status register bit 2. When set, maskable IRQs are ignored. Wraps <see cref="CpuState6502.I"/>.</summary>
        [Register("I", Group = "Flags", DisplayOrder = 4, Description = "Interrupt disable flag - Disables IRQ interrupts when set")]
        public bool I
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.I;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.I = value;
        }

        /// <summary>Zero flag — status register bit 1. Wraps <see cref="CpuState6502.Z"/>.</summary>
        [Register("Z", Group = "Flags", DisplayOrder = 5, Description = "Zero flag - Set when result is zero")]
        public bool Z
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.Z;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.Z = value;
        }

        /// <summary>Carry flag — status register bit 0. Wraps <see cref="CpuState6502.C"/>.</summary>
        [Register("C", Group = "Flags", DisplayOrder = 6, Description = "Carry flag - Set when arithmetic operation generates carry")]
        public bool C
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State.C;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => State.C = value;
        }

        #endregion Status Flags

        #region Status Register (packed 8-bit surface)

        /*
                        CARRY─────────────────────────────────┐
                         ZERO───────────────────────────┐     │
             INTERRUPT DISABLE────────────────────┐     │     │
                       DECIMAL────────────────┐   │     │     │
                         BREAK───────────┐    │   │     │     │
                        UNUSED (1)───┐   │    │   │     │     │
                      OVERFLOW───┐   │   │    │   │     │     │
                       NEGATIVE─┐ │  │   │    │   │     │     │
                             +-----+---+---+---+---+---+---+---+---+
                             |Bit  | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
                             +-----+---+---+---+---+---+---+---+---+
                             |Flag | N | V | - | B | D | I | Z | C |
                             +-----+---+---+---+---+---+---+---+---+
        */

        /// <summary>
        /// Pack the individual flag fields in <see cref="State"/> into the silicon 8-bit
        /// status-register layout. Bit 5 is always set (unused in silicon) to match the
        /// byte value <c>PHP</c> pushes onto the stack.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte GetStatusRegister()
        {
            return (byte)(
                (State.N ? 0x80 : 0) |   // Bit 7 - Negative
                (State.V ? 0x40 : 0) |   // Bit 6 - Overflow
                0x20 |                   // Bit 5 - Always set (unused)
                (State.B ? 0x10 : 0) |   // Bit 4 - Break
                (State.D ? 0x08 : 0) |   // Bit 3 - Decimal
                (State.I ? 0x04 : 0) |   // Bit 2 - Interrupt disable
                (State.Z ? 0x02 : 0) |   // Bit 1 - Zero
                (State.C ? 0x01 : 0)     // Bit 0 - Carry
            );
        }

        /// <summary>
        /// Unpack a silicon 8-bit status register (e.g., popped off the stack by <c>PLP</c>
        /// or restored from an IRQ / NMI frame) into the individual flag fields. Bit 5 is
        /// ignored on input because silicon hardwires it to 1.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetStatusRegister(byte sr)
        {
            State.N = (sr & 0x80) != 0;
            State.V = (sr & 0x40) != 0;
            // Bit 5 is unused (always 1 on silicon)
            State.B = (sr & 0x10) != 0;
            State.D = (sr & 0x08) != 0;
            State.I = (sr & 0x04) != 0;
            State.Z = (sr & 0x02) != 0;
            State.C = (sr & 0x01) != 0;
        }

        /// <summary>
        /// FLAGS register — the complete 8-bit 6502 status register. Forwards to
        /// <see cref="GetStatusRegister"/> / <see cref="SetStatusRegister"/>.
        /// </summary>
        [Register("FLAGS", Group = "Core", DisplayOrder = 1, Description = "CPU Status Register", IsFlagsRegister = true, BitWidth = 8, ShowInTrace = true, TraceOrder = 0)]
        public override uint FLAGS
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => GetStatusRegister();
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => SetStatusRegister((byte)value);
        }

        /// <summary>Get FLAGS as an ASCII-friendly string (uppercase = set, lowercase = clear). Overrides the base to emit the 6502 layout NVBDIZC.</summary>
        public override string GetFlagsAsString()
        {
            // 6502 flags: N(egative), V(overflow), B(reak), D(ecimal), I(nterrupt), Z(ero), C(arry)
            string flags = "";
            flags += State.N ? "N" : "n";   // Negative flag (bit 7)
            flags += State.V ? "V" : "v";   // Overflow flag (bit 6)
            flags += State.B ? "B" : "b";   // Break flag (bit 4)
            flags += State.D ? "D" : "d";   // Decimal flag (bit 3)
            flags += State.I ? "I" : "i";   // Interrupt disable flag (bit 2)
            flags += State.Z ? "Z" : "z";   // Zero flag (bit 1)
            flags += State.C ? "C" : "c";   // Carry flag (bit 0)
            return flags;
        }

        /// <summary>Parse a flag string written by <see cref="GetFlagsAsString"/> and apply it to the individual flag fields.</summary>
        public override void SetFlagsFromString(string flagsString)
        {
            // Input validation
            if (string.IsNullOrEmpty(flagsString))
                return;

            // Clear all flags first (consistent with other CPU implementations).
            State.N = State.V = State.B = State.D = State.I = State.Z = State.C = false;

            // 6502 flags: N(egative), V(overflow), B(reak), D(ecimal), I(nterrupt), Z(ero), C(arry).
            // Only uppercase characters set flags; lowercase means already clear.
            for (int i = 0; i < flagsString.Length; i++)
            {
                switch (flagsString[i])
                {
                    case 'N': State.N = true; break;
                    case 'V': State.V = true; break;
                    case 'B': State.B = true; break;
                    case 'D': State.D = true; break;
                    case 'I': State.I = true; break;
                    case 'Z': State.Z = true; break;
                    case 'C': State.C = true; break;
                        // lowercase letters mean flag is clear (already handled by clearing all flags)
                }
            }
        }

        /// <summary>Override <see cref="RegistersBase.GetRegisterInfo"/> so the debugger UI shows the 6502-specific flag string.</summary>
        public override RegisterInfo GetRegisterInfo()
        {
            RegisterInfo ri = base.GetRegisterInfo();
            ri.Flags = GetFlagsAsString();
            return ri;
        }

        #endregion Status Register

        #region Instruction pipeline scratch

        /// <summary>
        /// Instruction record resolved for the opcode currently executing.
        /// Populated by the fetch path (<c>CpuMOS6502.ExecuteOne</c>) right after the
        /// opcode lookup, consumed by the pipeline helpers
        /// (<see cref="MOS6502Instructionset"/> <c>CalculateAbsoluteAddress</c> /
        /// <c>fetch</c> / <c>store</c>) to read the addressing mode. Kept as the base
        /// type here so RegistersBase-level reflection stays CPU-agnostic; the pipeline
        /// casts to <see cref="MOS6502Instruction"/> when it needs the 6502-specific
        /// fields.
        /// </summary>
        public InstructionBase? CurrentInstruction;

        #endregion

        #region Debug helpers (populated by fetch / execute)

        /// <summary>Data fetched by the current instruction. Populated before Execute runs; addressing mode dictates where it came from.</summary>
        [Register("FetchedValue", Group = "Debug", DisplayOrder = 0, Description = "Fetched value for current instruction")]
        public byte FetchedValue { get; set; } = 0x00;

        /// <summary>Friendly name of the memory region or IO device the fetched value came from (RAM / ROM / IO port).</summary>
        public string FetchedName = string.Empty;

        /// <summary>Value stored by the instruction (debugging aid — populated after Execute).</summary>
        [Register("StoredValue", Group = "Debug", DisplayOrder = 1, Description = "Stored value after instruction execution")]
        public byte StoredValue { get; set; } = 0x00;

        /// <summary>Effective memory address used by this instruction's access. Determined by addressing mode.</summary>
        [Register("EA", Group = "Debug", DisplayOrder = 2, Description = "Effective address for current instruction")]
        public ushort AddressAbsolute { get; set; } = 0x0000;

        /// <summary>Relative offset following a branch instruction (before PC fold).</summary>
        [Register("REL", Group = "Debug", DisplayOrder = 3, Description = "Relative address for branch instructions")]
        public ushort AddressRelative { get; set; } = 0x0000;

        /// <summary>Number of cycles lost to bad-line contention on C64 / Plus/4 hosts. Not used on machines without bad lines.</summary>
        [Register("LOST", Group = "Debug", DisplayOrder = 4, Description = "Instructions lost due to BadLine")]
        public long TotalInstructionsLost { get; set; } = 0;

        #endregion Debug helpers

        #region Reset

        /// <summary>
        /// Reset every register, flag, and interrupt-latch bit to the 6502 power-on
        /// state. The stack pointer is initialised to <c>0xFD</c>, matching the value
        /// the silicon reset sequence leaves after its three implicit pushes.
        /// </summary>
        public void ResetRegs()
        {
            CpuLevel6502 level = State.CpuLevel;
            State = default;
            State.CpuLevel = level;

            State.SP = 0xFD;  // Post-reset stack pointer (3 implicit pushes).

            FetchedValue = 0;
            FetchedName = string.Empty;
            StoredValue = 0;
            AddressAbsolute = 0;
            AddressRelative = 0;
            TotalInstructionsLost = 0;

            ClearAllIrqFlags();
        }

        #endregion Reset
    }
}
