//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// SCPUNO - Store CPU number ('87 extension). Manual 16.36.
        ///
        /// Format: BY SCPUNO &lt;src&gt;, &lt;dest&gt;, &lt;test&gt;
        ///
        /// Assembly:
        ///   BY SCPUNO (string copy until)           Hex 0xFFFC
        ///
        /// Operation:
        ///   while not end of strings and S(I1) ≠ &lt;test&gt; do:
        ///     S(I1) → D(I2)
        ///     I1 + 1 → I1
        ///     I2 + 1 → I2
        ///   endwhile
        ///
        /// Description:
        ///   Copies bytes from source string to destination string, stopping when
        ///   a byte matching the test value is encountered or end of string is reached.
        ///
        ///   The I1 and I2 registers track source and destination positions and
        ///   auto-increment during the copy. The operation stops when:
        ///   - A byte matching &lt;test&gt; is found (delimiter not copied)
        ///   - Source descriptor exhausted
        ///   - Destination descriptor full
        ///
        ///   String descriptors are typically passed via I1 (source) and I2 (destination).
        ///   Each descriptor contains base address and length.
        ///
        ///   Common use cases:
        ///   - Copying strings up to delimiter
        ///   - Tokenizing text by delimiter
        ///   - Extracting fields from delimited data
        ///   - Parsing CSV, path components, etc.
        ///
        /// Trap conditions: Addressing traps
        ///
        /// Data status bits:
        ///   K flag set if:
        ///   - Test byte found (normal termination)
        ///   - Source exhausted before finding test byte
        ///   K flag clear if:
        ///   - Destination full before finding test byte
        ///
        /// Reference: ND-500 Reference Manual, §14 (String operations)
        /// Documentation: nd500x/docs/instructions/asm/scpuno.md
        /// </summary>
        void Scpuno()
        {
            // SCPUNO - Store CPU number ('87 extension). Manual 16.36.
            // Format: SCPUNO <destination/w>.  Operation: <CPUNO> -> <destination>.
            // Single-CPU emulation -> CPU number 0 (same as the C reference).
            // Status per stored value (ST,SAVA): Z if 0, S if sign bit; C,O cleared (rule 4040).
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                return;
            }

            uint cpuno = 0;
            WriteOperandValue(fi.Operands[0], cpuno, DataType.W, 4);

            SetStatusZS(cpuno, DataType.W);
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
