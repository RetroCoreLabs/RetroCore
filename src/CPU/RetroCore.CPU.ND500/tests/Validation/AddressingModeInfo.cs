//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500.Tests.Validation
{
    /// <summary>
    /// Defines properties of an ND-500 addressing mode for test generation.
    /// The ND-500 supports 14 addressing modes as documented in the Reference Manual.
    /// </summary>
    public class AddressingModeInfo
    {
        /// <summary>
        /// Mode name matching cpu_protos.h enum (e.g., "LOCAL_PI", "ABSOLUTE", "REGISTER")
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// Address code range start (e.g., 0xD4 for LOCAL_PI)
        /// </summary>
        public byte AddressCodeStart { get; set; }

        /// <summary>
        /// Address code range end (e.g., 0xDF for LOCAL_PI)
        /// </summary>
        public byte AddressCodeEnd { get; set; }

        /// <summary>
        /// Assembly syntax template with placeholders:
        /// - {disp} = displacement value
        /// - {idx} = index register number (1-4)
        /// - {addr} = absolute address
        /// - {value} = constant value
        /// Examples: "b.{disp}", "b.{disp}+" (post-indexed), "$0x{addr:X}", "${value}"
        /// </summary>
        public string AssemblySyntaxTemplate { get; set; } = string.Empty;

        /// <summary>
        /// Whether this mode requires the B (base) register to be set up
        /// True for: LOCAL, LOCAL_SHORT, LOCAL_PI, LOCAL_IND, LOCAL_IND_PI
        /// </summary>
        public bool RequiresBaseRegister { get; set; }

        /// <summary>
        /// Whether this mode requires the R (record) register to be set up
        /// True for: RECORD, RECORD_SHORT
        /// </summary>
        public bool RequiresRecordRegister { get; set; }

        /// <summary>
        /// Whether this mode requires an index register (I1-I4) for post-indexing
        /// True for: LOCAL_PI, LOCAL_IND_PI, ABSOLUTE_PI, PREINDEXED
        /// </summary>
        public bool RequiresIndexRegister { get; set; }

        /// <summary>
        /// Whether this mode performs post-indexed scaling by data type size
        /// EA = base + displacement + (I[n] * scale_factor)
        /// Scale factors: BI=special, BY=1, H=2, W=4, D=8
        /// True for: LOCAL_PI, LOCAL_IND_PI, ABSOLUTE_PI
        /// </summary>
        public bool IsPostIndexed { get; set; }

        /// <summary>
        /// Whether this mode dereferences a pointer from memory
        /// EA = Memory[base + displacement] (then optionally + index*scale)
        /// True for: LOCAL_IND, LOCAL_IND_PI
        /// </summary>
        public bool IsIndirect { get; set; }

        /// <summary>
        /// Whether this mode requires memory to be set up with a value
        /// True for all modes except CONSTANT, CONSTANT_SHORT, REGISTER
        /// </summary>
        public bool RequiresMemorySetup { get; set; }

        /// <summary>
        /// Whether this mode can be used as a source operand (read)
        /// True for most modes
        /// </summary>
        public bool CanBeSource { get; set; } = true;

        /// <summary>
        /// Whether this mode can be used as a destination operand (write)
        /// False for: CONSTANT, CONSTANT_SHORT (cannot write to immediates)
        /// </summary>
        public bool CanBeDestination { get; set; } = true;

        /// <summary>
        /// Displacement byte size: 0, 1, 2, or 4 bytes
        /// Varies by sub-mode within the address code range
        /// </summary>
        public int DisplacementSize { get; set; }

        /// <summary>
        /// Edge case displacement values to test for this mode
        /// Includes boundaries like 0, max_short, max_byte, etc.
        /// </summary>
        public int[] EdgeCaseDisplacements { get; set; } = System.Array.Empty<int>();

        /// <summary>
        /// Human-readable description of this addressing mode
        /// </summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>
        /// Priority for test generation (higher = generate more tests)
        /// POST-INDEXED modes get higher priority due to bit position bug
        /// </summary>
        public int Priority { get; set; } = 1;

        /// <summary>
        /// Generate assembly syntax for this mode with specific values
        /// </summary>
        public string GenerateAssembly(string dataTypePrefix, int regNum,
            uint displacement = 0, int indexReg = 1, uint absoluteAddr = 0, uint constantValue = 0)
        {
            string syntax = AssemblySyntaxTemplate;

            // Replace placeholders
            syntax = syntax.Replace("{prefix}", dataTypePrefix.ToLowerInvariant());
            syntax = syntax.Replace("{reg}", regNum.ToString());
            syntax = syntax.Replace("{disp}", displacement.ToString());
            syntax = syntax.Replace("{idx}", indexReg.ToString());

            // Handle hex addresses
            if (syntax.Contains("{addr:X}"))
                syntax = syntax.Replace("{addr:X}", absoluteAddr.ToString("X"));
            else if (syntax.Contains("{addr}"))
                syntax = syntax.Replace("{addr}", absoluteAddr.ToString());

            syntax = syntax.Replace("{value}", constantValue.ToString());

            return syntax;
        }

        /// <summary>
        /// Calculate the scale factor for this data type with post-indexed addressing
        /// </summary>
        public static int GetScaleFactor(string dataType)
        {
            return dataType.ToUpperInvariant() switch
            {
                "BI" => 1,  // Special: bit addressing uses /8 for byte, %8 for bit
                "BY" => 1,
                "H" => 2,
                "W" => 4,
                "F" => 4,
                "D" => 8,
                _ => 4
            };
        }

        /// <summary>
        /// Calculate effective address for post-indexed BIT addressing
        /// Returns (byte_address, bit_position)
        /// Formula: byte = base + disp + (index / 8), bit = 7 - (index % 8)
        /// </summary>
        public static (uint byteAddr, int bitPos) CalculateBitAddress(
            uint baseAddr, uint displacement, int indexValue)
        {
            uint effectiveAddr = baseAddr + displacement;
            int byteOffset = indexValue / 8;
            int bitPosition = 7 - (indexValue % 8);  // Count from MSB
            return ((uint)(effectiveAddr + byteOffset), bitPosition);
        }

        /// <summary>
        /// Calculate effective address for post-indexed non-BIT addressing
        /// Returns the byte address after applying index * scale
        /// </summary>
        public static uint CalculateEffectiveAddress(
            uint baseAddr, uint displacement, int indexValue, string dataType)
        {
            if (dataType.ToUpperInvariant() == "BI")
            {
                var (byteAddr, _) = CalculateBitAddress(baseAddr, displacement, indexValue);
                return byteAddr;
            }

            int scale = GetScaleFactor(dataType);
            return (uint)(baseAddr + displacement + indexValue * scale);
        }
    }
}
