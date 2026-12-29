//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;               // Math, MidpointRounding
using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// PSHIFTR - Packed Shift Right
        /// 
        /// Format: PSHIFTR &lt;operand&gt;, &lt;shift_count&gt;
        /// 
        /// Assembly:
        ///   PSHIFTR &lt;operand&gt;, &lt;count&gt;  Hex 0xFE87-0xFFF5
        /// 
        /// Operation:
        ///   Shift operand right by shift_count bits (packed/parallel operation)
        /// 
        /// Description:
        ///   Performs a packed (parallel) right shift operation. The exact semantics
        ///   depend on whether this is operating on:
        ///   - Multiple smaller fields within a word (packed)
        ///   - A single value with special shift semantics
        ///   
        ///   Based on the opcode pattern (9 variants), this likely operates on
        ///   different data types or shift modes.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - IOV (Invalid Operation) if shift count is illegal
        /// 
        /// Data status bits:
        ///   - Z is set if result is zero
        ///   - S is set if result has sign bit set
        /// 
        /// Reference: ND-500 Reference Manual, Shift Operations
        /// 
        /// IMPLEMENTATION STATUS: BASIC - Implements simple right shift
        /// Packed/parallel semantics may need refinement based on usage patterns.
        /// </summary>
        void Pshiftr()
        {
            // Chapter 17 as the manual states it; see ND500DecimalUnit.cs.
            DecExecuteConvert(sourceAscii: false, destAscii: false, round: true);
        }
    }
}
