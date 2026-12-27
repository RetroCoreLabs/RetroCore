//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace RetroCore.CPU.ND500.Tests.Validation
{
    /// <summary>
    /// Loads and parses the instructions.json metadata file
    /// </summary>
    public static class InstructionSpecLoader
    {
        private static InstructionDatabase _cachedDatabase;
        private static string _cachedPath;

        /// <summary>
        /// Load instruction database from JSON file
        /// </summary>
        /// <param name="jsonPath">Path to instructions.json</param>
        /// <returns>Parsed instruction database</returns>
        public static InstructionDatabase Load(string jsonPath)
        {
            if (_cachedDatabase != null && _cachedPath == jsonPath)
                return _cachedDatabase;

            if (!File.Exists(jsonPath))
                throw new FileNotFoundException($"Instructions JSON not found: {jsonPath}");

            string json = File.ReadAllText(jsonPath);
            _cachedDatabase = JsonConvert.DeserializeObject<InstructionDatabase>(json);
            _cachedPath = jsonPath;

            return _cachedDatabase;
        }

        /// <summary>
        /// Get all unique mnemonics from the database
        /// </summary>
        public static List<string> GetUniqueMnemonics(InstructionDatabase db)
        {
            var mnemonics = new HashSet<string>();
            for (int i = 0; i < db.Instructions.Length; i++)
            {
                mnemonics.Add(db.Instructions[i].Mnemonic);
            }

            var result = new List<string>(mnemonics);
            result.Sort();
            return result;
        }

        /// <summary>
        /// Get all instructions for a specific mnemonic
        /// </summary>
        public static List<InstructionSpec> GetInstructionsByMnemonic(InstructionDatabase db, string mnemonic)
        {
            var result = new List<InstructionSpec>();
            for (int i = 0; i < db.Instructions.Length; i++)
            {
                if (string.Equals(db.Instructions[i].Mnemonic, mnemonic, StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(db.Instructions[i]);
                }
            }
            return result;
        }

        /// <summary>
        /// Get all instructions for a specific class
        /// </summary>
        public static List<InstructionSpec> GetInstructionsByClass(InstructionDatabase db, string instructionClass)
        {
            var result = new List<InstructionSpec>();
            for (int i = 0; i < db.Instructions.Length; i++)
            {
                if (string.Equals(db.Instructions[i].Class, instructionClass, StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(db.Instructions[i]);
                }
            }
            return result;
        }

        /// <summary>
        /// Get unique mnemonics for a specific class
        /// </summary>
        public static List<string> GetMnemonicsByClass(InstructionDatabase db, string instructionClass)
        {
            var mnemonics = new HashSet<string>();
            for (int i = 0; i < db.Instructions.Length; i++)
            {
                var instr = db.Instructions[i];
                if (instr.Class != null && instr.Mnemonic != null &&
                    string.Equals(instr.Class, instructionClass, StringComparison.OrdinalIgnoreCase))
                {
                    mnemonics.Add(instr.Mnemonic);
                }
            }

            var result = new List<string>(mnemonics);
            result.Sort();
            return result;
        }

        /// <summary>
        /// Get all unique classes from the database
        /// </summary>
        public static List<string> GetAllClasses(InstructionDatabase db)
        {
            var classes = new HashSet<string>();
            for (int i = 0; i < db.Instructions.Length; i++)
            {
                if (db.Instructions[i].Class != null)
                    classes.Add(db.Instructions[i].Class);
            }

            var result = new List<string>(classes);
            result.Sort();
            return result;
        }
    }

    /// <summary>
    /// Root object for instructions.json
    /// </summary>
    public class InstructionDatabase
    {
        [JsonProperty("generator")]
        public string Generator { get; set; }

        [JsonProperty("architecture")]
        public string Architecture { get; set; }

        [JsonProperty("totalInstructions")]
        public int TotalInstructions { get; set; }

        [JsonProperty("instructions")]
        public InstructionSpec[] Instructions { get; set; }
    }

    /// <summary>
    /// Single instruction specification from instructions.json
    /// </summary>
    public class InstructionSpec
    {
        [JsonProperty("opcode")]
        public string Opcode { get; set; }

        [JsonProperty("mnemonic")]
        public string Mnemonic { get; set; }

        [JsonProperty("functionName")]
        public string FunctionName { get; set; }

        [JsonProperty("class")]
        public string Class { get; set; }

        [JsonProperty("prefixes")]
        public string Prefixes { get; set; }

        [JsonProperty("prefixMask")]
        public string PrefixMask { get; set; }

        [JsonProperty("operandCount")]
        public int OperandCount { get; set; }

        [JsonProperty("variantNumber")]
        public int VariantNumber { get; set; }

        [JsonProperty("totalVariants")]
        public int TotalVariants { get; set; }

        /// <summary>
        /// The variant's data type (BI BY H W F D), or null for an instruction without one.
        /// Explicit because <see cref="VariantNumber"/> is an index into the mnemonic's own
        /// variant list, not a data type: ADDC's only variant is W, CLR's run BI..D, and LOOP's
        /// ten are BY..D twice (OpcodeTable sizes LOOP displacements from VariantNumber, so it
        /// cannot be renumbered).
        /// </summary>
        [JsonProperty("dataType")]
        public string DataType { get; set; }

        [JsonProperty("operandTemplates")]
        public string[] OperandTemplates { get; set; }

        [JsonProperty("allowedModes")]
        public string[] AllowedModes { get; set; }

        [JsonProperty("metadata")]
        public string[] Metadata { get; set; }

        /// <summary>
        /// Parse opcode string to integer (handles "0x" prefix)
        /// </summary>
        public int GetOpcodeValue()
        {
            if (string.IsNullOrEmpty(Opcode))
                return 0;

            string hex = Opcode;
            if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                hex = hex.Substring(2);

            return Convert.ToInt32(hex, 16);
        }

        /// <summary>
        /// Check if this instruction supports a specific data type prefix
        /// </summary>
        public bool SupportsDataType(string dataType)
        {
            if (string.IsNullOrEmpty(Prefixes))
                return false;

            string prefixName = $"InstructionPrefixes.{dataType}";
            return Prefixes.Contains(prefixName);
        }

        /// <summary>
        /// Get supported data types from prefixes
        /// </summary>
        public List<string> GetSupportedDataTypes()
        {
            var types = new List<string>();
            if (string.IsNullOrEmpty(Prefixes))
                return types;

            string[] knownTypes = { "BI", "BY", "H", "W", "F", "D" };
            for (int i = 0; i < knownTypes.Length; i++)
            {
                if (SupportsDataType(knownTypes[i]))
                    types.Add(knownTypes[i]);
            }
            return types;
        }

        /// <summary>
        /// Check if this instruction supports a specific addressing mode
        /// </summary>
        public bool SupportsAddressingMode(string mode)
        {
            if (AllowedModes == null || AllowedModes.Length == 0)
                return false;

            string modeName = $"AddressingModes.{mode}";
            for (int i = 0; i < AllowedModes.Length; i++)
            {
                if (AllowedModes[i].Contains(modeName))
                    return true;
            }
            return false;
        }
    }
}
