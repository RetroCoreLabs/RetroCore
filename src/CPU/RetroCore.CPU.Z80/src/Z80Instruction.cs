//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// Which Z80 instruction group an opcode belongs to — determined by the
    /// byte-stream prefix. The Z80 extends the 8080 instruction set by reusing
    /// previously-unused opcode bytes as prefixes that switch to alternate
    /// 256-entry dispatch tables.
    /// </summary>
    public enum Z80Prefix : byte
    {
        /// <summary>Main table — unprefixed opcodes. 8080-compatible for the common subset.</summary>
        None = 0x00,

        /// <summary>CB prefix — bit manipulation, shifts, rotates (BIT, RES, SET, RL, RR, SLA, SRL, etc.).</summary>
        CB = 0xCB,

        /// <summary>DD prefix — IX-based addressing variants of the main table (LD A,(IX+d) etc.).</summary>
        DD = 0xDD,

        /// <summary>ED prefix — extended instructions (LDIR, CPIR, RLD, IN A,(C), etc.).</summary>
        ED = 0xED,

        /// <summary>FD prefix — IY-based addressing variants of the main table.</summary>
        FD = 0xFD,

        /// <summary>DDCB prefix — IX-based bit manipulation (LD A,(IX+d) + bit op). Two-byte prefix.</summary>
        DDCB = 0xDC,

        /// <summary>FDCB prefix — IY-based bit manipulation. Two-byte prefix.</summary>
        FDCB = 0xFC,
    }

    /// <summary>
    /// Kind of operand bytes that follow a Z80 opcode. The fetch pipeline uses
    /// this to know how many bytes to read after the opcode (and prefix, if
    /// any).
    /// </summary>
    public enum Z80OperandKind : byte
    {
        /// <summary>No operand.</summary>
        None,

        /// <summary>One byte of immediate data (e.g., <c>LD A,n</c>).</summary>
        Immediate8,

        /// <summary>Two bytes of immediate data (e.g., <c>LD HL,nn</c>). Little-endian.</summary>
        Immediate16,

        /// <summary>One signed byte — PC-relative displacement (e.g., <c>JR d</c>, <c>DJNZ d</c>).</summary>
        Relative8,

        /// <summary>One signed byte — index-register displacement (e.g., <c>LD A,(IX+d)</c>). Used inside DD/FD prefixed instructions.</summary>
        Displacement8,

        /// <summary>Two bytes forming a 16-bit address (e.g., <c>JP nn</c>, <c>LD (nn),HL</c>). Little-endian.</summary>
        Address16,
    }

    /// <summary>
    /// Zilog Z80 instruction descriptor — one entry per decoded opcode. Extends
    /// the generic <see cref="InstructionBase"/> with Z80-specific metadata:
    /// prefix family, operand kind, undocumented-opcode flag.
    ///
    /// <para>The Z80's full instruction space is ~700 opcodes split across five
    /// dispatch tables (main + CB/DD/ED/FD, plus the two-byte DDCB/FDCB bit
    /// manipulation tables). Each table is a flat 256-entry array of
    /// <see cref="Z80Instruction"/> refs — indexed O(1) by opcode byte.
    /// Construction fills in cycle counts + operand kinds per pastraiser.com's
    /// Z80 opcode table.</para>
    /// </summary>
    public class Z80Instruction : InstructionBase
    {
        /// <summary>Prefix family this instruction belongs to — None for the main table, CB/DD/ED/FD for the prefixed tables.</summary>
        public Z80Prefix Prefix { get; internal set; }

        /// <summary>Operand bytes that follow the opcode — decoded by the fetch pipeline and stashed in <see cref="Z80FetchedInstruction.OperandData"/>.</summary>
        public Z80OperandKind OperandKind { get; internal set; }

        /// <summary>True when the opcode is an undocumented instruction (e.g., the "SLL" shift, IX-high / IX-low sub-register access via DD-prefixed main-table opcodes).</summary>
        public bool Undocumented { get; internal set; }

        /// <summary>
        /// Gets the T-states that follow the fetch of the opcode before anything else is done, with I and R on the
        /// address bus: INC ss has two, ADD HL,ss seven, PUSH one. They are part of <see cref="InstructionBase.Cycles"/>,
        /// and are run as cycles of their own when the machine has given the CPU an <see cref="IZ80BusClock"/>.
        /// </summary>
        public byte IdleAfterFetch { get; internal set; }

        /// <summary>
        /// Construct a Z80 instruction descriptor. Cycle count and operand kind
        /// are caller-provided — the concrete instruction-set builder looks
        /// both up from the per-prefix cycle table (pastraiser reference).
        /// </summary>
        public Z80Instruction(
            uint opcode,
            string opcodeName,
            InstructionExecute operationsLogic,
            byte cycles,
            Z80Prefix prefix = Z80Prefix.None,
            Z80OperandKind operandKind = Z80OperandKind.None,
            bool undocumented = false)
        {
            OpCode = opcode;
            OpCodeName = opcodeName;
            Execute = operationsLogic;
            Cycles = cycles;
            Prefix = prefix;
            OperandKind = operandKind;
            Undocumented = undocumented;
        }
    }
}
