//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Linq;

namespace RetroCore.CPU.ND500.Tests.Validation
{
    /// <summary>
    /// Defines the complete matrix of ND-500 addressing modes and test values.
    /// All 14 addressing modes from the ND-500 Reference Manual are defined here.
    /// </summary>
    public static class AddressingModeTestMatrix
    {
        #region Addressing Mode Definitions

        /// <summary>
        /// All 14 ND-500 addressing modes with their properties
        /// </summary>
        public static readonly AddressingModeInfo[] AllModes = new[]
        {
            // Mode 1: CONSTANT_SHORT (0x00-0x3F)
            // 6-bit immediate value embedded in address code
            new AddressingModeInfo
            {
                Name = "CONSTANT_SHORT",
                AddressCodeStart = 0x00,
                AddressCodeEnd = 0x3F,
                AssemblySyntaxTemplate = "${value}",
                RequiresMemorySetup = false,
                CanBeDestination = false,
                DisplacementSize = 0,
                EdgeCaseDisplacements = new[] { 0, 1, 31, 32, 62, 63 },
                Description = "6-bit embedded constant (0-63)",
                Priority = 1
            },

            // Mode 2: LOCAL_SHORT (0x40-0x7F)
            // B + value*4 with 6-bit value embedded
            new AddressingModeInfo
            {
                Name = "LOCAL_SHORT",
                AddressCodeStart = 0x40,
                AddressCodeEnd = 0x7F,
                AssemblySyntaxTemplate = "b.{disp}",
                RequiresBaseRegister = true,
                RequiresMemorySetup = true,
                DisplacementSize = 0,
                EdgeCaseDisplacements = new[] { 0, 4, 8, 60, 124, 248, 252 },
                Description = "B + offset*4 (offset 0-63, effective 0-252)",
                Priority = 2
            },

            // Mode 3: RECORD_SHORT (0x80-0xBF)
            // R + value*4 with 6-bit value embedded
            new AddressingModeInfo
            {
                Name = "RECORD_SHORT",
                AddressCodeStart = 0x80,
                AddressCodeEnd = 0xBF,
                AssemblySyntaxTemplate = "r.{disp}",
                RequiresRecordRegister = true,
                RequiresMemorySetup = true,
                DisplacementSize = 0,
                EdgeCaseDisplacements = new[] { 0, 4, 8, 60, 124, 248, 252 },
                Description = "R + offset*4 (offset 0-63, effective 0-252)",
                Priority = 2
            },

            // Mode 4: LOCAL (0xC1-0xC3)
            // B + displacement with 1/2/4 byte displacement
            new AddressingModeInfo
            {
                Name = "LOCAL",
                AddressCodeStart = 0xC1,
                AddressCodeEnd = 0xC3,
                AssemblySyntaxTemplate = "b.{disp}",
                RequiresBaseRegister = true,
                RequiresMemorySetup = true,
                DisplacementSize = 4,  // Varies: 1, 2, or 4 bytes
                EdgeCaseDisplacements = new[] { 0, 127, 128, 255, 256, 65535, 65536 },
                Description = "B + displacement (1/2/4 byte)",
                Priority = 2
            },

            // Mode 5: LOCAL_PI (0xD4-0xDF) - POST-INDEXED - CRITICAL
            // B + displacement + I[n]*scale
            // Syntax: b.N+ (trailing + indicates post-indexed)
            // Register is implicit from instruction (W1 uses I1, W2 uses I2, etc.)
            new AddressingModeInfo
            {
                Name = "LOCAL_PI",
                AddressCodeStart = 0xD4,
                AddressCodeEnd = 0xDF,
                AssemblySyntaxTemplate = "b.{disp}+",
                RequiresBaseRegister = true,
                RequiresIndexRegister = true,
                RequiresMemorySetup = true,
                IsPostIndexed = true,
                DisplacementSize = 4,
                EdgeCaseDisplacements = new[] { 0, 4, 100, 256, 1000 },
                Description = "B + disp + I[n]*scale (POST-INDEXED)",
                Priority = 5  // High priority - catches bit position bug
            },

            // Mode 6: LOCAL_IND (0xC5-0xC7)
            // @(B + displacement) - indirect through pointer in memory
            new AddressingModeInfo
            {
                Name = "LOCAL_IND",
                AddressCodeStart = 0xC5,
                AddressCodeEnd = 0xC7,
                AssemblySyntaxTemplate = "@b.{disp}",
                RequiresBaseRegister = true,
                RequiresMemorySetup = true,
                IsIndirect = true,
                DisplacementSize = 4,
                EdgeCaseDisplacements = new[] { 0, 4, 100, 256 },
                Description = "@(B + disp) - indirect memory access",
                Priority = 3
            },

            // Mode 7: LOCAL_IND_PI (0xE4-0xEF) - POST-INDEXED - CRITICAL
            // @(B + displacement) + I[n]*scale
            // Syntax: @b.N+ (trailing + indicates post-indexed)
            new AddressingModeInfo
            {
                Name = "LOCAL_IND_PI",
                AddressCodeStart = 0xE4,
                AddressCodeEnd = 0xEF,
                AssemblySyntaxTemplate = "@b.{disp}+",
                RequiresBaseRegister = true,
                RequiresIndexRegister = true,
                RequiresMemorySetup = true,
                IsPostIndexed = true,
                IsIndirect = true,
                DisplacementSize = 4,
                EdgeCaseDisplacements = new[] { 0, 4, 100 },
                Description = "@(B + disp) + I[n]*scale (INDIRECT + POST-INDEXED)",
                Priority = 5  // High priority
            },

            // Mode 8: RECORD (0xC9-0xCB)
            // R + displacement with 1/2/4 byte displacement
            new AddressingModeInfo
            {
                Name = "RECORD",
                AddressCodeStart = 0xC9,
                AddressCodeEnd = 0xCB,
                AssemblySyntaxTemplate = "r.{disp}",
                RequiresRecordRegister = true,
                RequiresMemorySetup = true,
                DisplacementSize = 4,
                EdgeCaseDisplacements = new[] { 0, 127, 128, 255, 256, 65535 },
                Description = "R + displacement (1/2/4 byte)",
                Priority = 2
            },

            // Mode 9: PREINDEXED (0xF4-0xFF)
            // I[n] + displacement
            new AddressingModeInfo
            {
                Name = "PREINDEXED",
                AddressCodeStart = 0xF4,
                AddressCodeEnd = 0xFF,
                AssemblySyntaxTemplate = "r{idx}.{disp}",
                RequiresIndexRegister = true,
                RequiresMemorySetup = true,
                DisplacementSize = 4,
                EdgeCaseDisplacements = new[] { 0, 4, 100, 256, 1000 },
                Description = "I[n] + displacement",
                Priority = 3
            },

            // Mode 10: ABSOLUTE (0xC4)
            // Direct 32-bit address
            new AddressingModeInfo
            {
                Name = "ABSOLUTE",
                AddressCodeStart = 0xC4,
                AddressCodeEnd = 0xC4,
                AssemblySyntaxTemplate = "$0x{addr:X}",
                RequiresMemorySetup = true,
                DisplacementSize = 4,
                EdgeCaseDisplacements = new[] { 0x1000, 0x2000, 0x10000 },
                Description = "Absolute 32-bit address",
                Priority = 3
            },

            // Mode 11: ABSOLUTE_PI (0xE0-0xE3) - POST-INDEXED - CRITICAL
            // Direct address + I[n]*scale
            // Syntax: $0xNNNN+ or 0xNNNN+ (trailing + indicates post-indexed)
            new AddressingModeInfo
            {
                Name = "ABSOLUTE_PI",
                AddressCodeStart = 0xE0,
                AddressCodeEnd = 0xE3,
                AssemblySyntaxTemplate = "0x{addr:X}+",
                RequiresIndexRegister = true,
                RequiresMemorySetup = true,
                IsPostIndexed = true,
                DisplacementSize = 4,
                EdgeCaseDisplacements = new[] { 0x1000, 0x2000 },
                Description = "Absolute + I[n]*scale (POST-INDEXED)",
                Priority = 5  // High priority - catches bit position bug
            },

            // Mode 12: CONSTANT (0xCC-0xCF)
            // Immediate value with 1/2/4/8 byte size
            new AddressingModeInfo
            {
                Name = "CONSTANT",
                AddressCodeStart = 0xCC,
                AddressCodeEnd = 0xCF,
                AssemblySyntaxTemplate = "${value}",
                RequiresMemorySetup = false,
                CanBeDestination = false,
                DisplacementSize = 4,  // Varies: 1, 2, 4, or 8 bytes
                EdgeCaseDisplacements = new[] { 0, 1, 127, 128, 255, 256, 65535, 65536 },
                Description = "Immediate constant (1/2/4/8 byte)",
                Priority = 1  // Already well tested
            },

            // Mode 13: REGISTER (0xD0-0xD3)
            // Direct register operand I1-I4
            new AddressingModeInfo
            {
                Name = "REGISTER",
                AddressCodeStart = 0xD0,
                AddressCodeEnd = 0xD3,
                AssemblySyntaxTemplate = "i{idx}",
                RequiresMemorySetup = false,
                DisplacementSize = 0,
                EdgeCaseDisplacements = System.Array.Empty<int>(),
                Description = "Direct register (I1-I4)",
                Priority = 1  // Already well tested
            },

            // Mode 14: DESCRIPTOR (0xF0-0xF3)
            // Array descriptor for bounds-checked access
            new AddressingModeInfo
            {
                Name = "DESCRIPTOR",
                AddressCodeStart = 0xF0,
                AddressCodeEnd = 0xF3,
                AssemblySyntaxTemplate = "DESC(r{idx})",
                RequiresIndexRegister = true,
                RequiresMemorySetup = true,
                DisplacementSize = 0,
                EdgeCaseDisplacements = System.Array.Empty<int>(),
                Description = "Array descriptor with bounds checking",
                Priority = 2
            }
        };

        #endregion

        #region Test Value Matrices

        /// <summary>
        /// Index values for POST-INDEXED BIT addressing tests
        /// Tests all bit positions (0-7) and byte boundaries
        /// Critical for verifying: bit_position = 7 - (index % 8)
        /// </summary>
        public static readonly int[] BitIndexValues = new[]
        {
            // All bit positions within first byte
            0, 1, 2, 3, 4, 5, 6, 7,
            // First bit of second byte (byte boundary)
            8, 9,
            // End of second byte
            15, 16,
            // Third byte boundary
            23, 24,
            // Fourth byte
            31, 32,
            // Larger values
            63, 64, 127, 128
        };

        /// <summary>
        /// Standard index values for non-BIT POST-INDEXED tests
        /// </summary>
        public static readonly int[] StandardIndexValues = new[]
        {
            0, 1, 2, 10, 100, 1000
        };

        /// <summary>
        /// Displacement values for edge case testing
        /// </summary>
        public static readonly int[] DisplacementEdgeCases = new[]
        {
            0, 1, 63, 64, 127, 128, 255, 256, 65535
        };

        /// <summary>
        /// Absolute addresses for testing
        /// </summary>
        public static readonly uint[] AbsoluteAddresses = new[]
        {
            0x1000u, 0x2000u, 0x10000u, 0x20000u
        };

        /// <summary>
        /// Constant values covering encoding boundaries
        /// </summary>
        public static readonly uint[] ConstantEdgeCases = new[]
        {
            0u, 1u, 62u, 63u, 64u, 127u, 128u, 255u, 256u, 65535u, 65536u
        };

        #endregion

        #region Helper Methods

        /// <summary>
        /// Get an addressing mode by name
        /// </summary>
        public static AddressingModeInfo? GetMode(string name)
        {
            return AllModes.FirstOrDefault(m => m.Name == name);
        }

        /// <summary>
        /// Get all POST-INDEXED modes (critical for bit position testing)
        /// </summary>
        public static IEnumerable<AddressingModeInfo> GetPostIndexedModes()
        {
            return AllModes.Where(m => m.IsPostIndexed);
        }

        /// <summary>
        /// Get all modes that require memory setup
        /// </summary>
        public static IEnumerable<AddressingModeInfo> GetMemoryModes()
        {
            return AllModes.Where(m => m.RequiresMemorySetup);
        }

        /// <summary>
        /// Get all modes that can be used as source operands
        /// </summary>
        public static IEnumerable<AddressingModeInfo> GetSourceModes()
        {
            return AllModes.Where(m => m.CanBeSource);
        }

        /// <summary>
        /// Get all modes that can be used as destination operands
        /// </summary>
        public static IEnumerable<AddressingModeInfo> GetDestinationModes()
        {
            return AllModes.Where(m => m.CanBeDestination);
        }

        /// <summary>
        /// Get index values appropriate for a data type
        /// </summary>
        public static int[] GetIndexValuesForDataType(string dataType)
        {
            if (dataType.ToUpperInvariant() == "BI")
                return BitIndexValues;
            return StandardIndexValues;
        }

        /// <summary>
        /// Get priority-ordered modes for test generation
        /// Higher priority modes are tested more exhaustively
        /// </summary>
        public static IEnumerable<AddressingModeInfo> GetModesByPriority()
        {
            return AllModes.OrderByDescending(m => m.Priority);
        }

        /// <summary>
        /// Select representative test cases using stratified sampling
        /// </summary>
        public static IEnumerable<T> SelectRepresentative<T>(
            IEnumerable<T> allCases,
            System.Func<T, string> categorySelector,
            int maxPerCategory = 5)
        {
            return allCases
                .GroupBy(categorySelector)
                .SelectMany(g => g.Take(maxPerCategory));
        }

        /// <summary>
        /// Get the number of edge case tests to generate based on mode priority
        /// </summary>
        public static int GetTestCountForPriority(int priority)
        {
            return priority switch
            {
                5 => 8,  // Critical modes: more tests
                4 => 6,
                3 => 4,
                2 => 3,
                _ => 2   // Low priority: fewer tests
            };
        }

        #endregion
    }
}
