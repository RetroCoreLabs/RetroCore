//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.CPU.ND500.Tests.Validation
{
    /// <summary>
    /// Reference opcode encodings for ND-500 instructions.
    /// These are verified byte sequences from nd500-as assembler.
    ///
    /// Format: Assembly syntax -> Expected bytes (excluding object file header)
    ///
    /// Note: ND-500 is BIG-ENDIAN
    /// Constant encoding prefixes:
    /// - (none): 0-63 (2 bytes)
    /// - 0xC4: 64-255 (3 bytes)
    /// - 0xCE: 256-65535 (4 bytes)
    /// - 0xCF: 65536+ (6 bytes)
    /// </summary>
    public static class ReferenceOpcodes
    {
        /// <summary>
        /// Reference opcodes for ARITHMETIC class instructions
        /// </summary>
        public static readonly Dictionary<string, byte[]> ArithmeticOpcodes = new Dictionary<string, byte[]>
        {
            // ADD (w1 + constant)
            { "w1 + 10", new byte[] { 0x54, 0xC4, 0x00, 0x00, 0x00, 0x0A } },
            { "w1 + 100", new byte[] { 0x54, 0xC4, 0x00, 0x00, 0x00, 0x64 } },

            // SUB (w1 - constant)
            { "w1 - 5", new byte[] { 0x60, 0xC4, 0x00, 0x00, 0x00, 0x05 } },
            { "w1 - 100", new byte[] { 0x60, 0xC4, 0x00, 0x00, 0x00, 0x64 } },

            // MUL (w1 * constant)
            { "w1 * 3", new byte[] { 0x6C, 0xC4, 0x00, 0x00, 0x00, 0x03 } },

            // DIV (w1 / constant)
            { "w1 / 2", new byte[] { 0x78, 0xC4, 0x00, 0x00, 0x00, 0x02 } },

            // NEG (w1 neg)
            { "w1 neg", new byte[] { 0x90, 0x34 } },

            // ABS (w1 abs) - needs verification
            // { "w1 abs", new byte[] { ... } },
        };

        /// <summary>
        /// Reference opcodes for MOVE class instructions
        /// </summary>
        public static readonly Dictionary<string, byte[]> MoveOpcodes = new Dictionary<string, byte[]>
        {
            // ASSIGN (w1 := constant)
            { "w1 := 100", new byte[] { 0x0C, 0xC4, 0x00, 0x00, 0x00, 0x64 } },
            { "w1 := 0", new byte[] { 0x0C, 0xC4, 0x00, 0x00, 0x00, 0x00 } }, // nd500-as uses full form
        };

        /// <summary>
        /// Reference opcodes for LOGICAL class instructions
        /// </summary>
        public static readonly Dictionary<string, byte[]> LogicalOpcodes = new Dictionary<string, byte[]>
        {
            // AND (w1 and constant)
            { "w1 and 255", new byte[] { 0xE4, 0xC4, 0x00, 0x00, 0x00, 0xFF } },

            // OR (w1 or constant)
            { "w1 or 128", new byte[] { 0xE8, 0xC4, 0x00, 0x00, 0x00, 0x80 } },

            // XOR (w1 xor constant)
            { "w1 xor 85", new byte[] { 0xEC, 0xC4, 0x00, 0x00, 0x00, 0x55 } },

            // INV (w1 inv)
            { "w1 inv", new byte[] { 0x98, 0x00 } },

            // INVC (w1 invc)
            { "w1 invc", new byte[] { 0xFF, 0x10 } },
        };

        /// <summary>
        /// Reference opcodes for COMPARE class instructions
        /// </summary>
        public static readonly Dictionary<string, byte[]> CompareOpcodes = new Dictionary<string, byte[]>
        {
            // COMP (w1 comp constant)
            { "w1 comp 10", new byte[] { 0xC4, 0x00, 0x00, 0x00, 0x0A } },
        };

        /// <summary>
        /// Reference opcodes for CONTROL class instructions
        /// </summary>
        public static readonly Dictionary<string, byte[]> ControlOpcodes = new Dictionary<string, byte[]>
        {
            // NOOP
            { "noop", new byte[] { 0xE7, 0x03 } },

            // RET
            { "ret", new byte[] { 0x80, 0x00 } },
        };

        /// <summary>
        /// Reference opcodes for CALL class instructions
        /// </summary>
        public static readonly Dictionary<string, byte[]> CallOpcodes = new Dictionary<string, byte[]>
        {
            // ENTS (ents constant)
            { "ents 0", new byte[] { 0xB8, 0xC4, 0x00, 0x00, 0x00, 0x00 } },
            { "ents 4", new byte[] { 0xB8, 0xC4, 0x00, 0x00, 0x00, 0x04 } },
        };

        /// <summary>
        /// Get all reference opcodes as a flat dictionary
        /// </summary>
        public static Dictionary<string, byte[]> GetAllOpcodes()
        {
            var all = new Dictionary<string, byte[]>();

            foreach (var kvp in ArithmeticOpcodes) all[kvp.Key] = kvp.Value;
            foreach (var kvp in MoveOpcodes) all[kvp.Key] = kvp.Value;
            foreach (var kvp in LogicalOpcodes) all[kvp.Key] = kvp.Value;
            foreach (var kvp in CompareOpcodes) all[kvp.Key] = kvp.Value;
            foreach (var kvp in ControlOpcodes) all[kvp.Key] = kvp.Value;
            foreach (var kvp in CallOpcodes) all[kvp.Key] = kvp.Value;

            return all;
        }

        /// <summary>
        /// Converts bytes to hex string for display
        /// </summary>
        public static string BytesToHex(byte[] bytes)
        {
            if (bytes == null) return "(null)";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < bytes.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(bytes[i].ToString("X2"));
            }
            return sb.ToString();
        }

        /// <summary>
        /// Compares two byte arrays
        /// </summary>
        public static bool BytesEqual(byte[] a, byte[] b)
        {
            if (a == null && b == null) return true;
            if (a == null || b == null) return false;
            if (a.Length != b.Length) return false;

            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i]) return false;
            }
            return true;
        }
    }
}
