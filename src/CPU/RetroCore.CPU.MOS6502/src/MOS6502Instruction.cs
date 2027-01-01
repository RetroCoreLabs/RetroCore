//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;

namespace RetroCore.CPU.MOS6502
{
    /// <summary>
    /// MOS 6502 / WDC 65C02 instruction descriptor — one entry per decoded opcode.
    /// Extends <see cref="InstructionBase"/> with the 65C02 cycle table, addressing
    /// mode, and the <c>Illegal</c> flag that marks NMOS undocumented opcodes so the
    /// decoder and disassembler can share a single source of truth.
    ///
    /// <para>Reference: https://www.masswerk.at/6502/6502_instruction_set.html — the
    /// canonical opcode matrix for NMOS. CMOS differences are documented per opcode on
    /// http://6502.org/tutorials/65c02opcodes.html.</para>
    ///
    /// <para><b>Per-variant cycle counts</b>: many opcodes take the same number of
    /// cycles on NMOS and CMOS, but a handful differ (decimal-mode ADC / SBC gain 1
    /// cycle on 65C02 for the N/V/Z update, <c>JMP ($nnnn)</c> pays 6 cycles on CMOS
    /// versus 5 on NMOS because CMOS fixes the page-boundary bug, the ASL / LSR / ROL /
    /// ROR RMW family drops 1 cycle on CMOS). <see cref="InstructionBase.Cycles"/>
    /// (inherited) holds the NMOS count; <see cref="CyclesCMOS"/> holds the CMOS count.
    /// The execute loop picks which to use based on the CPU's <see cref="CpuLevel6502"/>.</para>
    /// </summary>
    public class MOS6502Instruction : InstructionBase
    {
        /// <summary>
        /// Addressing mode — tells the fetch pipeline how many operand bytes follow the
        /// opcode and how to compute the effective address. See <see cref="AddressingMode"/>.
        /// </summary>
        public AddressingMode AddressingMode { get; internal set; } = AddressingMode.Implicit;

        /// <summary>
        /// Cycle count when this opcode executes on the CMOS 65C02. For opcodes whose
        /// timing is unchanged from the NMOS, this is set to the same value as
        /// <see cref="InstructionBase.Cycles"/>. The execute loop selects between them
        /// based on <see cref="CpuLevel6502"/>.
        /// </summary>
        public byte CyclesCMOS { get; internal set; }

        /// <summary>
        /// True when this opcode is one of the 81 undocumented / illegal instructions on
        /// the NMOS 6502 (SLO, RLA, SRE, RRA, SAX, LAX, DCP, ISC, ANC, ALR, ARR, ANE,
        /// LXA, LAS, SHA, SHX, SHY, TAS, SBX, JAM, or a multi-byte NOP). On the CMOS
        /// 65C02 these are replaced by explicit NOPs; the flag is still carried so the
        /// disassembler can mark them as the original illegal mnemonic when reading an
        /// NMOS program.
        /// </summary>
        public bool Illegal { get; internal set; }

        /// <summary>
        /// Minimum CPU variant this instruction is valid on. The 65C02 additions (STZ,
        /// PHX / PHY / PLX / PLY, BRA, BBR / BBS, RMB / SMB, TSB / TRB, WAI, STP, the
        /// zero-page-indirect addressing mode, etc.) are <see cref="CpuLevel6502.CMOS_65C02"/>.
        /// Everything else is <see cref="CpuLevel6502.NMOS"/>.
        /// </summary>
        public CpuLevel6502 MinimumCpuLevel { get; internal set; } = CpuLevel6502.NMOS;

        /// <summary>
        /// True for read-modify-write instructions that operate on a MEMORY operand
        /// (<c>ASL / LSR / ROL / ROR / INC / DEC</c>, the CMOS <c>TSB / TRB</c>, and the
        /// NMOS illegal RMW family <c>SLO / RLA / SRE / RRA / DCP / ISC</c>). Used by the
        /// fetch pipeline to reproduce the silicon's UNCONDITIONAL indexed dummy read:
        /// an indexed RMW (<c>$nnnn,X</c>) always performs the extra "un-fixed-up" bus
        /// read at <c>(base&amp;$FF00)|((base+X)&amp;$FF)</c> — even when no page boundary is
        /// crossed — whereas a pure indexed READ only does so on a page cross. This
        /// is the cycle table of "64doc" (J. West, M. Makela), "Absolute indexed addressing": a read
        /// instruction has its second read only after a page cross, a read-modify-write always. The Accumulator-mode
        /// shifts (<c>ASL A</c> etc.) are NOT flagged — they touch no memory.
        /// </summary>
        public bool IsReadModifyWrite { get; internal set; }

        /// <summary>
        /// True when the instruction WRITES its memory operand — i.e. a store
        /// (<c>STA / STX / STY / STZ</c> and the illegal stores <c>SAX / SHA / SHX /
        /// SHY / TAS</c>) or a read-modify-write (<see cref="IsReadModifyWrite"/>).
        /// These do NOT pay the indexed page-cross <c>+1</c> cycle: a pure read can
        /// finish in 4 cycles when no boundary is crossed, but a store / RMW always
        /// spends the address-fixup cycle, so its tabled cycle count is already the
        /// fixed (worst-case) value. The fetch pipeline uses this to suppress the
        /// page-cross penalty for those opcodes.
        /// </summary>
        public bool WritesMemoryOperand { get; internal set; }

        /// <summary>
        /// True when the instruction reads the byte its address points at. A store does not, and a jump goes there.
        /// </summary>
        public bool ReadsMemoryOperand { get; }

        /// <summary>
        /// Build an instruction descriptor from its opcode, mnemonic, addressing mode,
        /// cycle counts, and execute callback. Cycle counts are specified per-variant so
        /// the execute loop can pick the right value based on <see cref="CpuLevel6502"/>
        /// at zero runtime cost. The <see cref="InstructionMetadataAttribute"/> on the
        /// delegate's method is consumed once here to populate <see cref="InstructionBase.Flags"/>
        /// — no per-dispatch reflection.
        /// </summary>
        /// <param name="opcode">Opcode byte value (0..255).</param>
        /// <param name="opcodeName">Mnemonic (e.g., "LDA", "STA", "BRK").</param>
        /// <param name="addressingMode">Which addressing mode this encoding uses.</param>
        /// <param name="operationsLogic">Delegate the CPU calls when executing this opcode.</param>
        /// <param name="cyclesNMOS">Cycle count on the NMOS 6502.</param>
        /// <param name="cyclesCMOS">Cycle count on the CMOS 65C02. Pass the same value as <paramref name="cyclesNMOS"/> when unchanged.</param>
        /// <param name="illegal">True if the opcode is one of the 81 NMOS undocumented / illegal opcodes.</param>
        /// <param name="minimumCpuLevel">Minimum CPU variant this opcode is valid on. Defaults to <see cref="CpuLevel6502.NMOS"/>.</param>
        public MOS6502Instruction(
            byte opcode,
            string opcodeName,
            AddressingMode addressingMode,
            InstructionExecute operationsLogic,
            byte cyclesNMOS,
            byte cyclesCMOS,
            bool illegal = false,
            CpuLevel6502 minimumCpuLevel = CpuLevel6502.NMOS)
        {
            OpCode = opcode;
            OpCodeName = opcodeName;
            AddressingMode = addressingMode;
            Execute = operationsLogic;
            Cycles = cyclesNMOS;
            CyclesCMOS = cyclesCMOS;
            Illegal = illegal;
            MinimumCpuLevel = minimumCpuLevel;

            // Flag memory read-modify-write opcodes (drives the indexed dummy-read in
            // the fetch pipeline). Accumulator / implicit forms touch no memory and so
            // are deliberately excluded by the addressing-mode guard.
            IsReadModifyWrite = IsRmwMnemonic(opcodeName)
                && addressingMode != AddressingMode.Accumulator
                && addressingMode != AddressingMode.Implicit
                && addressingMode != AddressingMode.Immediate
                && addressingMode != AddressingMode.Relative;

            // Stores + RMW both write the operand → no indexed page-cross penalty.
            WritesMemoryOperand = IsReadModifyWrite || IsStoreMnemonic(opcodeName);
            ReadsMemoryOperand = opcodeName != "JMP" && opcodeName != "JSR" && (IsReadModifyWrite || !WritesMemoryOperand);

            // Extract instruction flags from the [InstructionMetadata] attribute on the
            // delegate's method — done once at table build time so ExecuteOne pays zero
            // reflection cost per dispatch.
            Flags = InstructionMetadataAttribute.GetFlags(operationsLogic);
        }

        // True when the mnemonic is a read-modify-write operation (legal + NMOS illegal
        // RMW family + CMOS TSB/TRB). Matched once at table-build time.
        private static bool IsRmwMnemonic(string m)
        {
            switch (m)
            {
                case "ASL":
                case "LSR":
                case "ROL":
                case "ROR":
                case "INC":
                case "DEC":
                case "TSB":   // CMOS 65C02
                case "TRB":   // CMOS 65C02
                case "SLO":   // NMOS illegal RMW family
                case "RLA":
                case "SRE":
                case "RRA":
                case "DCP":
                case "ISC":
                    return true;
                default:
                    return false;
            }
        }

        // True when the mnemonic STORES to memory (legal stores + the NMOS illegal
        // store family). Used together with RMW to suppress the page-cross penalty.
        private static bool IsStoreMnemonic(string m)
        {
            switch (m)
            {
                case "STA":
                case "STX":
                case "STY":
                case "STZ":   // CMOS 65C02
                case "SAX":   // NMOS illegal
                case "SHA":
                case "SHX":
                case "SHY":
                case "TAS":
                    return true;
                default:
                    return false;
            }
        }
    }
}
