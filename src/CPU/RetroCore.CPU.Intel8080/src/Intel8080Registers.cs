//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;

namespace RetroCore.CPU.Intel8080
{
    /// <summary>
    /// Intel 8080/8085 CPU Registers — <b>dual surface</b>. The hot path stores
    /// all register and flag state in a public <see cref="State"/> field of
    /// <see cref="CpuState8080"/> (mutable struct, public fields, zero accessor
    /// overhead). The debugger / UI / register-info reflection surface is the
    /// <c>[Register]</c>-decorated properties on this class, which are thin
    /// pass-throughs that read and write the struct fields directly.
    ///
    /// <para>Intel 8080 / 8085 CPU Registers with group-based organization for display.
    /// Groups are ordered by GroupOrder (1=Core, 2=Main, 3=Control, 4=Debug).
    /// Registers within each group are ordered by DisplayOrder starting from 0.</para>
    ///
    /// <para><b>Which surface to use</b>: instruction handlers that matter for
    /// throughput read <c>_regs.State.A</c>, <c>_regs.State.CF</c> directly;
    /// external callers (the debugger, tests that want named access, trace
    /// formatters) use the properties <c>_regs.A</c>, <c>_regs.CF</c>.
    /// Both surfaces reflect the same underlying state.</para>
    /// </summary>
    [RegisterGroup("Core", "== Program Counter and Status ==", 1)]
    [RegisterGroup("Main", "== Main Registers ==", 2)]
    [RegisterGroup("Control", "== Control Registers ==", 3)]
    [RegisterGroup("Debug", "== Debug helpers ==", 4)]
    public class Intel8080Registers : RegistersBase
    {
        /// <summary>
        /// Hot-path state — <b>public mutable struct</b>, public fields. Instruction
        /// handlers on the hot path read/write this directly (e.g.,
        /// <c>_regs.State.A = (byte)(_regs.State.A + _regs.State.B)</c>) to avoid
        /// property-accessor overhead. Declared as a field (not a property) so
        /// that <c>_regs.State.A = value</c> mutates in place — a property getter
        /// would return a copy.
        /// </summary>
        public CpuState8080 State;

        private Cpu8080.CpuType _cpuType = Cpu8080.CpuType.Cpu8080;

        /// <summary>Construct registers defaulting to the Intel 8080 CPU variant (flag layout and cycle counts differ for 8085).</summary>
        public Intel8080Registers()
        {
            ResetRegs();
        }

        /// <summary>Construct registers for a specific CPU variant so flag semantics (bit 1 / bit 5 differ between 8080 and 8085) match silicon.</summary>
        /// <param name="cpuType">Which CPU variant these registers belong to.</param>
        public Intel8080Registers(Cpu8080.CpuType cpuType)
        {
            _cpuType = cpuType;
            ResetRegs();
        }

        /// <summary>
        /// Currently-decoded instruction fetched for the 8080 pipeline. Held on the
        /// registers (rather than on the CPU itself) to match the legacy layout where
        /// every instruction handler accesses <c>regs.fetched</c>. Cleared between
        /// fetches by <see cref="ClearExecutingTempRegs"/> so no per-instruction
        /// allocation occurs on the hot path.
        /// </summary>
        public Intel8080FetchedInstruction? fetchedInstructionRef;

        /// <summary>
        /// Cycles remaining on the current instruction — forwards to
        /// <see cref="CpuState8080.Cycles"/>. Kept as a property so legacy handler
        /// code that reads <c>_regs.Cycles</c> continues to work unchanged.
        /// </summary>
        public int Cycles
        {
            get => State.Cycles;
            set => State.Cycles = value;
        }

        /// <summary>Monotonic retired-instruction counter — forwards to <see cref="CpuState8080.TotalInstructionsExecuted"/>.</summary>
        public long TotalInstructionsExecuted
        {
            get => State.TotalInstructionsExecuted;
            set => State.TotalInstructionsExecuted = value;
        }

        /// <summary>
        /// CPU-wide stop/halt latch bits — forwards to <see cref="CpuState8080.stopMode"/>.
        /// The 8080 <c>HLT</c> instruction sets <see cref="StopMode.WAIT"/>; the interrupt-service
        /// path clears it.
        /// </summary>
        public StopMode stopMode
        {
            get => State.stopMode;
            set => State.stopMode = value;
        }

        #region Main Registers

        /// <summary>Accumulator — primary arithmetic and logic register. Wraps <see cref="CpuState8080.A"/>.</summary>
        [Register("A", Group = "Main", DisplayOrder = 0, Description = "Accumulator - Primary arithmetic and logic register", BitWidth = 8, ShowInTrace = true, TraceOrder = 1)]
        public byte A { get => State.A; set => State.A = value; }

        /// <summary>General-purpose register B. Pairs with C to form 16-bit register pair BC.</summary>
        [Register("B", Group = "Main", DisplayOrder = 1, Description = "General purpose register B", BitWidth = 8, ShowInTrace = true, TraceOrder = 2)]
        public byte B { get => State.B; set => State.B = value; }

        /// <summary>General-purpose register C. Pairs with B to form 16-bit register pair BC.</summary>
        [Register("C", Group = "Main", DisplayOrder = 2, Description = "General purpose register C", BitWidth = 8, ShowInTrace = true, TraceOrder = 3)]
        public byte C { get => State.C; set => State.C = value; }

        /// <summary>General-purpose register D. Pairs with E to form 16-bit register pair DE.</summary>
        [Register("D", Group = "Main", DisplayOrder = 3, Description = "General purpose register D", BitWidth = 8, ShowInTrace = true, TraceOrder = 4)]
        public byte D { get => State.D; set => State.D = value; }

        /// <summary>General-purpose register E. Pairs with D to form 16-bit register pair DE.</summary>
        [Register("E", Group = "Main", DisplayOrder = 4, Description = "General purpose register E", BitWidth = 8, ShowInTrace = true, TraceOrder = 5)]
        public byte E { get => State.E; set => State.E = value; }

        /// <summary>General-purpose register H. Pairs with L to form 16-bit register pair HL (most memory-addressing modes).</summary>
        [Register("H", Group = "Main", DisplayOrder = 5, Description = "General purpose register H", BitWidth = 8, ShowInTrace = true, TraceOrder = 6)]
        public byte H { get => State.H; set => State.H = value; }

        /// <summary>General-purpose register L. Pairs with H to form 16-bit register pair HL (most memory-addressing modes).</summary>
        [Register("L", Group = "Main", DisplayOrder = 6, Description = "General purpose register L", BitWidth = 8, ShowInTrace = true, TraceOrder = 7)]
        public byte L { get => State.L; set => State.L = value; }

        #endregion Main Registers

        #region Index Registers

        /// <summary>Stack Pointer — points to the top of the stack (grows downward on push). Wraps <see cref="CpuState8080.SP"/>.</summary>
        [Register("SP", Group = "Control", DisplayOrder = 0, Description = "Stack Pointer - Points to top of stack", BitWidth = 16, ShowInTrace = true, TraceOrder = 8)]
        public ushort SP { get => State.SP; set => State.SP = value; }

        #endregion Index Registers

        #region PC

        /// <summary>
        /// Program Counter — the 8080 is a 16-bit-PC CPU but <see cref="RegistersBase.PC"/>
        /// is <c>uint</c> so every CPU has a common surface. Forwards to
        /// <see cref="CpuState8080.PC"/>, clamping on write.
        /// </summary>
        [Register("PC", Group = "Core", DisplayOrder = 0, Description = "Program Counter", IsPC = true, IsAddressRegister = true, BitWidth = 16)]
        public override uint PC { get => State.PC; set => State.PC = (ushort)value; }

        #endregion PC

        #region Status Register

        /*

                    CARRY───S────────────────────────────────┐
                   PARITY───S────────────────────────┐       │
             AUXILLIARY CARRY───S────────────────┐   │       │
                     ZERO───S───────┐            │   │       │
                     SIGN───S────┐  │            │   │       │
                                 │  │            │   │       │
                                 │  │            │   │       │
                             +-----+---+---+---+---+---+---+---+---+
                             |Bit  | 7 | 6 | 5 | 4 | 3 | 2 | 1 | 0 |
                             +-----+---+---+---+---+---+---+---+---+
                             |Flag | S | Z | UI| AC| - | P | V | C |
                             +-----+---+---+---+---+---+---+---+---+
        */

        /// <summary>Convenience accessor for the current fetched instruction, already typed to the 8080-specific subclass.</summary>
        public Intel8080FetchedInstruction? FetchedInstruction => fetchedInstructionRef;

        // bit positions of flags
        internal int FLAG_C = 0;
        internal int FLAG_V = 1; // Always set on 8080, 8085 = V
        internal int FLAG_P = 2;
        internal int FLAG_UNUSED_3 = 3; // always cleared
        internal int FLAG_AC = 4;
        internal int FLAG_UI = 5;  // always cleared on 8080, 8085 = [UI]
        internal int FLAG_Z = 6;
        internal int FLAG_S = 7;

        // Flags mapped to boolean — every property forwards to the struct field.

        /// <summary>Carry flag, bit 0.</summary>
        public bool CF { get => State.CF; set => State.CF = value; }

        /// <summary>
        /// V flag, bit 1. Always 1 on the 8080. On the 8085 the two's complement overflow of arithmetic.
        /// </summary>
        public bool VF { get => State.VF; set => State.VF = value; }

        /// <summary>Parity flag, bit 2. Set when the result has an even number of 1 bits.</summary>
        public bool PF { get => State.PF; set => State.PF = value; }

        /// <summary>
        /// Auxiliary Carry Flag, bit 4.
        ///
        /// A half-carry flag (also known as an auxiliary flag or decimal adjust flag) is a condition flag bit in the status register of many CPU families,
        /// such as the Intel 8080, Zilog Z80, the x86, and the Atmel AVR series, among others.
        ///
        /// It indicates when a carry or borrow has been generated out of the least significant four bits of the accumulator register following the execution of an arithmetic instruction.
        ///
        /// It is primarily used in decimal (BCD) arithmetic instructions.
        ///
        /// Ref: https://en.wikipedia.org/wiki/Half-carry_flag
        /// </summary>
        public bool AC { get => State.AC; set => State.AC = value; }

        /// <summary>
        /// UI flag, bit 5, 8085 only. INX and DCX set it when the pair wraps round, additions and
        /// subtractions from the signs of the operands and the result.
        /// </summary>
        public bool UIF { get => State.UIF; set => State.UIF = value; }

        /// <summary>Zero flag, bit 6. Set when the result of an ALU operation is zero.</summary>
        public bool ZF { get => State.ZF; set => State.ZF = value; }

        /// <summary>Sign flag, bit 7. Mirrors bit 7 of the result — set for negative two's-complement values.</summary>
        public bool SF { get => State.SF; set => State.SF = value; }

        /// <summary>Convert an 8080/8085 8-bit status word to individual boolean flags in <see cref="State"/>.</summary>
        /// <param name="flags">Packed status word — bit layout matches silicon.</param>
        public void setFlags(ushort flags)
        {
            State.SF = (flags & (1 << FLAG_S)) != 0;      // 7
            State.ZF = (flags & (1 << FLAG_Z)) != 0;      // 6
            State.UIF = (flags & (1 << FLAG_UI)) != 0;    // 5
            State.AC = (flags & (1 << FLAG_AC)) != 0;     // 4
                                                          // 3 - unused
            State.PF = (flags & (1 << FLAG_P)) != 0;      // 2
            State.VF = (flags & (1 << FLAG_V)) != 0;      // 1
            State.CF = (flags & (1 << FLAG_C)) != 0;      // 0
        }

        /// <summary>Convert the boolean flags in <see cref="State"/> back to an 8-bit status word matching silicon layout.</summary>
        public byte getFlagsAsByte()
        {
            int flags = 0;

            if (_cpuType == Cpu8080.CpuType.Cpu8080)
            {
                flags = (State.SF ? (1 << FLAG_S) : 0)        // 7
                        | (State.ZF ? (1 << FLAG_Z) : 0)      // 6
                                                              // 5 Unused = 0
                        | (State.AC ? (1 << FLAG_AC) : 0)     // 4
                                                              // 3 Unused = 0
                        | (State.PF ? (1 << FLAG_P) : 0)      // 2
                        | (1 << FLAG_V)                       // 1 Unused = 1 (Always set on 8080)
                        | (State.CF ? (1 << FLAG_C) : 0)      // 0
                        ;
            }
            else
            {
                flags = (State.SF ? (1 << FLAG_S) : 0)        // 7
                        | (State.ZF ? (1 << FLAG_Z) : 0)      // 6
                        | (State.UIF ? (1 << FLAG_UI) : 0)    // 5
                        | (State.AC ? (1 << FLAG_AC) : 0)     // 4
                                                              // 3 Unused = 0
                        | (State.PF ? (1 << FLAG_P) : 0)      // 2
                        | (State.VF ? (1 << FLAG_V) : 0)      // 1
                        | (State.CF ? (1 << FLAG_C) : 0)      // 0
                        ;
            }

            return (byte)flags;
        }

        internal string CalculateFlagsAsString()
        {
            if (_cpuType == Cpu8080.CpuType.Cpu8080)
            {
                return (State.SF ? "S" : "s")
                       + (State.ZF ? "Z" : "z")
                       + (State.AC ? "A" : "a")
                       + (State.PF ? "P" : "p")
                       + (State.CF ? "C" : "c")
                       ;
            }

            return (State.SF ? "S" : "s")
                   + (State.ZF ? "Z" : "z")
                   + (State.UIF ? "U" : "u")
                   + (State.AC ? "A" : "a")
                   + (State.PF ? "P" : "p")
                   + (State.VF ? "V" : "v")
                   + (State.CF ? "C" : "c")
                   ;
        }

        /// <summary>Override <see cref="RegistersBase.GetRegisterInfo"/> so the debugger UI shows 8080-specific flags (SzAPc / SzuaPvc).</summary>
        public override RegisterInfo GetRegisterInfo()
        {
            RegisterInfo ri = base.GetRegisterInfo();
            ri.Flags = CalculateFlagsAsString();
            return ri;
        }

        #endregion

        #region Core Register Properties for RegisterAttribute

        /// <summary>FLAGS register — the complete 8-bit 8080/8085 status register. Contains all CPU condition flags.</summary>
        [Register("FLAGS", Group = "Core", DisplayOrder = 1, Description = "CPU Status Register", IsFlagsRegister = true, BitWidth = 8, ShowInTrace = true, TraceOrder = 0)]
        public override uint FLAGS
        {
            get => getFlagsAsByte();
            set => setFlags((ushort)value);
        }

        /// <summary>
        /// The flags as letters, a capital for a flag that is set and a small letter for one that is clear.
        /// </summary>
        /// <remarks>
        /// The 8080 has five flags and gives five letters, as "SzAPc": sign, zero, auxiliary carry, parity, carry.
        /// The 8085 has V and UI as well and gives seven, in the order of the bits, as "SzuAPvc": sign, zero, UI, auxiliary carry, parity, V, carry.
        /// On the 8080 the bits of V and UI are no flags (bit 1 is always 1 and bit 5 always 0), so they have no letter there.
        /// It is the same text as the register list of the debugger shows.
        /// </remarks>
        /// <returns>
        /// Five letters on the 8080, seven on the 8085.
        /// </returns>
        public override string GetFlagsAsString()
        {
            return CalculateFlagsAsString();
        }

        /// <summary>
        /// Sets the flags from the letters of <see cref="GetFlagsAsString"/>.
        /// </summary>
        /// <remarks>
        /// Every flag is cleared first, then each capital letter sets its flag: S, Z, A, P and C, and on the 8085 also V and U (UI).
        /// Small letters and all other characters change nothing, so a flag without a capital ends up clear.
        /// On the 8080 V and U are not taken: the two bits are no flags there and stay as they are.
        /// An empty text changes nothing.
        /// </remarks>
        /// <param name="flagsString">
        /// The letters, in any order.
        /// </param>
        public override void SetFlagsFromString(string flagsString)
        {
            // Input validation
            if (string.IsNullOrEmpty(flagsString))
                return;

            bool hasOverflowAndIndicator = _cpuType != Cpu8080.CpuType.Cpu8080;

            // Clear all flags first (consistent with other CPU implementations)
            State.SF = State.ZF = State.AC = State.PF = State.CF = false;
            if (hasOverflowAndIndicator)
            {
                State.VF = State.UIF = false;
            }

            // Only capital letters set flags (a small letter means clear, which is done above)
            for (int i = 0; i < flagsString.Length; i++)
            {
                switch (flagsString[i])
                {
                    case 'S': State.SF = true; break;
                    case 'Z': State.ZF = true; break;
                    case 'A': State.AC = true; break;
                    case 'P': State.PF = true; break;
                    case 'C': State.CF = true; break;
                    case 'V': if (hasOverflowAndIndicator) State.VF = true; break;
                    case 'U': if (hasOverflowAndIndicator) State.UIF = true; break;
                }
            }
        }

        #endregion

        #region Helper registers for memory access in CPU Instructions

        // These are internal CPU-implementation aids used by the
        // instruction handlers — NOT architectural registers visible to an
        // IDE Variables pane. `IsVisible = false` keeps them out of the DAP
        // variables response and out of the user-facing register list.
        // They remain on the [Register] attribute so reflection-based
        // tooling (perf dashboards, internal diagnostics) can still find
        // them when needed.

        /// <summary>Data fetched to be processed. Addressing mode dictates where it came from. (Populated before Execute runs.)</summary>
        [Register("FetchedValue", Group = "Debug", DisplayOrder = 0, Description = "Fetched value", BitWidth = 8, IsVisible = false)]
        public byte FetchedValue { get; set; } = 0x00;

        /// <summary>Friendly name of the memory region or IO device the fetched value came from (RAM, ROM, IO port etc.).</summary>
        [Register("FetchedName", Group = "Debug", DisplayOrder = 1, Description = "Name of memory for fetched value", IsVisible = false)]
        public string FetchedName { get; set; } = string.Empty;

        /// <summary>The value stored by the instruction (debugging aid — populated after Execute).</summary>
        [Register("StoredValue", Group = "Debug", DisplayOrder = 2, Description = "Stored value", BitWidth = 8, IsVisible = false)]
        public byte StoredValue { get; set; } = 0x00;

        /// <summary>Calculated memory address used by this instruction's memory access — determined by addressing mode.</summary>
        [Register("AddressAbsolute", Group = "Debug", DisplayOrder = 3, Description = "Absolute address", BitWidth = 16, IsVisible = false)]
        public ushort AddressAbsolute { get; set; } = 0x0000;

        /// <summary>Relative offset following a branch instruction (before PC fold).</summary>
        [Register("AddressRelative", Group = "Debug", DisplayOrder = 4, Description = "Relative address", BitWidth = 16, IsVisible = false)]
        public ushort AddressRelative { get; set; } = 0x00;

        #endregion

        #region Instruction decoding

        /// <summary>
        /// Convenience accessor for the currently decoded instruction, typed to the 8080's
        /// fetched-instruction subclass. Instruction handlers read this rather than the base
        /// reference so they don't have to cast per call.
        /// </summary>
        public Intel8080FetchedInstruction? fetched => fetchedInstructionRef;

        /// <summary>Reset every temp register the fetch/decode pipeline populates between instructions.</summary>
        public void ClearExecutingTempRegs()
        {
            fetchedInstructionRef = null;

            // calculated values
            AddressAbsolute = 0;
            AddressRelative = 0;
            FetchedValue = 0;
            FetchedName = string.Empty;
            StoredValue = 0;
        }

        #endregion Instruction decoding

        #region Interrupt

        /*
            The interrupt have the following priority;

            TRAP highest
            RST7.5
            RST6.5
            RST5.5
            INTR lowest
        */

        /// <summary>
        /// The 8085 has 5 interrupt pins. The 8080 has 1 interrupt pin (INTR).
        ///
        /// Maskable: Can be disabled by software.
        /// Vectored: Has a fixed vector address; INTR is the only non-vectored interrupt on the 8085.
        /// </summary>
        public enum InterruptPin
        {
            /// <summary>RST5.5 — Maskable: YES, Vectored: YES. Restart address: 0x2C.</summary>
            RST5_5,

            /// <summary>RST6.5 — Maskable: YES, Vectored: YES. Restart address: 0x34.</summary>
            RST6_5,

            /// <summary>
            /// RST7.5 — Maskable: YES, Vectored: YES. Restart address: 0x3C.
            ///
            /// The RST7.5 flip-flop remains set until reset by
            ///     1) issuing a RESET to the 8085,
            ///     2) recognizing the interrupt, or
            ///     3) setting accumulator bit 4 and executing a SIM instruction.
            ///
            /// The Reset RST7.5 feature of the SIM instruction allows the program to override the interrupt.
            /// </summary>
            RST7_5,

            /// <summary>TRAP — Maskable: NO, Vectored: YES. Restart address: 0x24.</summary>
            TRAP,

            /// <summary>INTR — Maskable: YES, Vectored: NO. Restart address read from the data bus after the interrupt ack.</summary>
            INTR,
        }

        /// <summary>Map an interrupt pin enum to its single-bit mask inside <see cref="InterruptPending"/> / <see cref="InterruptMask"/>.</summary>
        private int PinToBitmask(InterruptPin pin)
        {
            return 1 << (int)pin;
        }

        /// <summary>True when the interrupt latch has <paramref name="pin"/> pending.</summary>
        public bool IsInterruptPending(InterruptPin pin)
        {
            return ((PinToBitmask(pin) & State.InterruptPending) != 0);
        }

        /// <summary>Set <paramref name="pin"/> in the pending-interrupt latch.</summary>
        public void SetInterruptPending(InterruptPin pin)
        {
            State.InterruptPending |= PinToBitmask(pin);
        }

        /// <summary>Clear <paramref name="pin"/> from the pending-interrupt latch. RST7.5 is latched — callers must pass <paramref name="isInternal"/>=true (used by the CPU's interrupt-service path) to actually clear it.</summary>
        public void ClearInterruptPending(InterruptPin pin, bool isInternal = false)
        {
            // Pin RST7.5 is connected to a flip-flop and can only be cleared by internal logic, not external pin changes
            if ((pin == InterruptPin.RST7_5) && (!isInternal)) return;

            State.InterruptPending &= ~(PinToBitmask(pin));
        }

        /// <summary>True if <paramref name="pin"/> is currently masked off (cannot fire). TRAP is never maskable.</summary>
        public bool IsInterruptMasked(InterruptPin pin)
        {
            if (pin == InterruptPin.TRAP) return false;
            return ((PinToBitmask(pin) & State.InterruptMask) != 0);
        }

        /// <summary>Set or clear the mask bit for <paramref name="pin"/>. TRAP cannot be masked.</summary>
        public void SetInterruptMask(InterruptPin pin, bool setMask)
        {
            if (pin == InterruptPin.TRAP) return;

            if (setMask)
            {
                State.InterruptMask |= PinToBitmask(pin);
            }
            else
            {
                State.InterruptMask &= ~(PinToBitmask(pin));
            }
        }

        /// <summary>Bitmask of currently-masked RST pins. TRAP is always unmaskable. Forwards to <see cref="CpuState8080.InterruptMask"/>.</summary>
        public int InterruptMask { get => State.InterruptMask; set => State.InterruptMask = value; }

        /// <summary>Bitmask of pending interrupts waiting to be serviced. Forwards to <see cref="CpuState8080.InterruptPending"/>.</summary>
        public int InterruptPending { get => State.InterruptPending; set => State.InterruptPending = value; }

        /// <summary>Software-controlled interrupt enable (updated by EI / DI instructions). Forwards to <see cref="CpuState8080.InterruptEnable"/>.</summary>
        public bool InterruptEnable { get => State.InterruptEnable; set => State.InterruptEnable = value; }

        /// <summary>Delayed-enable latch — EI sets this so the enable only becomes effective after the next instruction (matches silicon). Forwards to <see cref="CpuState8080.InterruptEnablePending"/>.</summary>
        public bool InterruptEnablePending { get => State.InterruptEnablePending; set => State.InterruptEnablePending = value; }

        /// <summary>Opcode read off the data bus after an INTR acknowledgement (non-vectored INTR only). Forwards to <see cref="CpuState8080.INTR_Opcode"/>.</summary>
        public byte INTR_Opcode { get => State.INTR_Opcode; set => State.INTR_Opcode = value; }

        /// <summary>The bytes after that opcode, for an instruction that has more than one. Forwards to <see cref="CpuState8080.INTR_Operand"/>.</summary>
        public ushort INTR_Operand { get => State.INTR_Operand; set => State.INTR_Operand = value; }

        #endregion Interrupt

        #region Register helper functions

        /// <summary>Reset every register, flag, and interrupt-latch bit to the 8080 power-on state.</summary>
        public void ResetRegs()
        {
            // Reset the hot-path struct in one go.
            State = default;

            // Flags
            State.VF = true; // Always true in 8080

            // And the rest..
            ClearAllIrqFlags();

            ClearExecutingTempRegs();
        }

        #endregion Helper Functions
    }
}
