//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND5000UC
{
    /// <summary>
    /// One reconstructed IMAP dispatch record: microprogram entry plus the per-opcode
    /// decode metadata the OR-logic needs (the PROM's RIN and OPTYP fields).
    /// </summary>
    /// <remarks>
    /// <see cref="Rin"/> is the register-in-instruction number (0-3 for R1-R4) used by
    /// ORA,IN / ORD,IN, or -1 when the opcode has none; <see cref="DataType"/> is the
    /// instruction's data type in DATATYPE-field encoding (0 W, 1 F, 2 HW, 3 BY, 4 BI,
    /// 5 DF), or -1 when unknown. Both are best-effort parses of the reconstructed map's
    /// mnemonics [D] - mis-parses surface in differential tests, not silently.
    /// </remarks>
    public readonly struct DispatchEntry
    {
        /// <summary>
        /// The control-store entry address, or -1 when the opcode is unmapped.
        /// </summary>
        public readonly int Entry;

        /// <summary>
        /// The register-in-instruction number (0 = R1 .. 3 = R4), or -1.
        /// </summary>
        public readonly int Rin;

        /// <summary>
        /// The instruction data type (DATATYPE-field encoding), or -1 when unknown.
        /// </summary>
        public readonly int DataType;

        /// <summary>
        /// Per-operand "direct/inline operand" bitmask (bit i => operand i is a bare inline
        /// literal with no address-code byte). 0 for the common case. Mirrors the functional
        /// CpuND500's DirectOperandMask; keeps the operand stream in sync across INIT, the
        /// ENT-family, the branch/GO family, LOOP and the context ops. [swapper 2026-07-22]
        /// </summary>
        public readonly int DirectMask;

        /// <summary>
        /// Packed inline-operand byte lengths: operand i's length is
        /// <c>(DirectSizes >> (8 * i)) &amp; 0xFF</c> (only meaningful when bit i of
        /// <see cref="DirectMask"/> is set). Four operands fit in the 32 bits.
        /// </summary>
        public readonly uint DirectSizes;

        /// <summary>
        /// Creates a dispatch record with no inline (direct) operands - the common case
        /// where every operand carries an address-code specifier byte.
        /// </summary>
        /// <param name="entry">
        /// The control-store entry address.
        /// </param>
        /// <param name="rin">
        /// The register-in-instruction number, or -1.
        /// </param>
        /// <param name="dataType">
        /// The instruction data type, or -1.
        /// </param>
        public DispatchEntry(int entry, int rin, int dataType)
            : this(entry, rin, dataType, 0, 0)
        {
        }

        /// <summary>
        /// Creates a dispatch record, including the direct/inline-operand metadata for
        /// instructions (INIT, ENT-family, branches, LOOP, context ops) whose operand(s)
        /// are bare literals with no address-code specifier byte.
        /// </summary>
        /// <param name="entry">
        /// The control-store entry address.
        /// </param>
        /// <param name="rin">
        /// The register-in-instruction number, or -1.
        /// </param>
        /// <param name="dataType">
        /// The instruction data type, or -1.
        /// </param>
        /// <param name="directMask">
        /// Per-operand inline-literal bitmask (bit i => operand i is inline).
        /// </param>
        /// <param name="directSizes">
        /// Packed inline-operand byte lengths (8 bits per operand index).
        /// </param>
        public DispatchEntry(int entry, int rin, int dataType, int directMask, uint directSizes)
        {
            Entry = entry;
            Rin = rin;
            DataType = dataType;
            DirectMask = directMask;
            DirectSizes = directSizes;
        }
    }
}
