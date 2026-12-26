//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.Intelx86.Disassembler
{
    /// <summary>
    /// Concrete <see cref="FetchedInstructionBase"/> for the Intel 8086 /
    /// 8088. Carries the prefix bytes, opcode, optional ModR/M byte,
    /// displacement and immediate fields collected by the prefix-loop /
    /// fetch pipeline.
    /// </summary>
    public sealed class Intel8086FetchedInstruction : FetchedInstructionBase
    {
        /// <summary>Segment-override prefix byte (<c>0x26</c> ES, <c>0x2E</c> CS, <c>0x36</c> SS, <c>0x3E</c> DS); <c>0</c> = none.</summary>
        public byte SegmentOverridePrefix;

        /// <summary>REP / REPE / REPNE prefix byte; <c>0</c> = none.</summary>
        public byte RepPrefix;

        /// <summary>LOCK prefix (<c>0xF0</c>); <c>false</c> = absent.</summary>
        public bool LockPrefix;

        /// <summary>Primary opcode byte (post-prefix).</summary>
        public byte Opcode;

        /// <summary>ModR/M byte if the opcode encoding uses one; <c>0</c> otherwise.</summary>
        public byte ModRm;

        /// <summary>Optional 16-bit displacement collected from the encoding.</summary>
        public ushort Displacement;

        /// <summary>Optional 16-bit immediate collected from the encoding.</summary>
        public ushort Immediate;

        // Note: total instruction-byte length is stored on the base class's
        // InstructionSize field; we reuse the inherited member rather than
        // shadowing it.

        /// <summary>Reset all fields to their zero / null defaults so the pooled instance can be re-used by the next fetch.</summary>
        public void Reset()
        {
            SegmentOverridePrefix = 0;
            RepPrefix = 0;
            LockPrefix = false;
            Opcode = 0;
            ModRm = 0;
            Displacement = 0;
            Immediate = 0;
        }
    }
}
