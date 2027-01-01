//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using RetroCore.CPU.ND500.Assembler.Models;

namespace RetroCore.CPU.ND500.Assembler
{
	/// <summary>
	/// ND-500 opcode table
	/// Based on nd500_instructions.h
	/// </summary>
	public static class OpcodeTable
	{
		private static readonly List<InstructionDefinition> _instructions = new List<InstructionDefinition>();
		private static bool _initialized = false;

		/// <summary>
		/// Get all instruction definitions
		/// </summary>
		public static IEnumerable<InstructionDefinition> Instructions
		{
			get
			{
				EnsureInitialized();
				return _instructions;
			}
		}

		/// <summary>
		/// Find instruction by mnemonic, data type, and register number
		/// </summary>
		public static InstructionDefinition FindInstruction(string mnemonic, DataType dataType, int registerNumber)
		{
			EnsureInitialized();

			// Normalize mnemonic
			mnemonic = mnemonic.ToUpperInvariant();

			// Find matching instructions
			var matches = _instructions.Where(i => i.Mnemonic == mnemonic).ToList();

			if (matches.Count == 0)
				return null;

			// Filter by data type if specified
			if (dataType != DataType.None)
			{
				var dataTypeFlag = DataTypeToPrefix(dataType);
				matches = matches.Where(i => (i.Prefixes & dataTypeFlag) != 0).ToList();
			}

			// For register-variant instructions like tn := <source> or tn =: <dest>,
			// the register number is encoded in the opcode itself (see ND500Encoder),
			// so we should NOT filter by RegisterVariant. RegisterVariant is only for
			// addressing mode variants, not for register selection.

			// Use nd500-as algorithm: variant index = count of data type bits set to the right of requested type
			// This handles instructions with multiple data type variants (like STZ, INCR, etc.)
			if (dataType != DataType.None && matches.Count > 1)
			{
				var dataTypeFlag = DataTypeToPrefix(dataType);
				// Find the first match to get the prefixes mask
				var firstMatch = matches.First();

				// Count supported data types that come before the requested one
				var dataTypeIndex = CountDataTypesBeforeInPrefixes(firstMatch.Prefixes, dataTypeFlag);

				// Some instructions (like LOOP) have both 2-byte (0xFC00+) and 1-byte (0x00xx) opcodes.
				// For variantsPerType calculation, only consider extended (2-byte) opcodes.
				// But for actual variant lookup, search ALL matches since arithmetic ops
				// have different opcode ranges for different data types (BY/H in 0xFC??, W/F/D in 0x00??).
				var twoByteMatches = matches.Where(m => m.Opcode >= 0xFC00).ToList();
				var matchesForVariantCount = twoByteMatches.Count > 0 ? twoByteMatches : matches;

				// Determine variants per data type
				// For instructions with displacement variants (like LOOP with 10 variants and 5 data types)
				int numSupportedDataTypes = CountBitsSet((int)firstMatch.Prefixes);
				int variantsPerType = numSupportedDataTypes > 0 ? matchesForVariantCount.Count / numSupportedDataTypes : 1;

				// Variant index = dataTypeIndex. This is now consistent with the data: the
				// nd500-opcodes exporter numbers LOOP/LOOPI/LOOPD variants DISPLACEMENT-first, then
				// data type (0-4 = BY:B,H:B,W:B,F:B,D:B; 5-9 = BY:H,...), so H LOOPD:B = variant 1.
				// (Historically the exporter emitted these DATATYPE-major, which put H LOOPD:B at 2 and
				// desynced this lookup; fixed at the source 2026-07-27, see nd500-opcodes
				// logical_variant_number + RetroCore DetermineDataType.)
				var variantIndex = dataTypeIndex;

				// Search ALL matches for the correct variant (not just twoByteMatches)
				// This is important for arithmetic instructions where W/F/D use 0x00xx opcodes
				// while BY/H use 0xFCxx opcodes.
				var variantMatch = matches.FirstOrDefault(m => m.TotalVariants == variantIndex);
				if (variantMatch != null)
					return variantMatch;

				// Try :H variant if :B not found (for LOOP with displacement variants)
				if (variantsPerType > 1)
				{
					variantMatch = matches.FirstOrDefault(m => m.TotalVariants == variantIndex + 1);
					if (variantMatch != null)
						return variantMatch;
				}
			}

			// Prefer variant 0 first (aligns with JSON metadata and DirectOperandMask)
			var variant0 = matches.FirstOrDefault(i => i.TotalVariants == 0);
			if (variant0 != null)
				return variant0;

			// Fallback to variant 2 for legacy instructions
			var variant2 = matches.FirstOrDefault(i => i.TotalVariants == 2);
			if (variant2 != null)
				return variant2;

			// Fallback: prefer 1-byte opcodes over 2-byte opcodes for better code density
			var oneByteMatches = matches.Where(i => i.Opcode < 0xFC00).ToList();
			if (oneByteMatches.Count > 0)
				return oneByteMatches.FirstOrDefault();

			return matches.FirstOrDefault();
		}


		private static DataTypePrefixes DataTypeToPrefix(DataType dt)
		{
			return dt switch
			{
				DataType.BI => DataTypePrefixes.BI,
				DataType.BY => DataTypePrefixes.BY,
				DataType.H => DataTypePrefixes.H,
				DataType.W => DataTypePrefixes.W,
				DataType.F => DataTypePrefixes.F,
				DataType.D => DataTypePrefixes.D,
				_ => DataTypePrefixes.None
			};
		}

		/// <summary>
		/// Count number of bits set in an integer (population count / Hamming weight)
		/// Used by nd500-as variant selection algorithm
		/// </summary>
		private static int CountBitsSet(int value)
		{
			int count = 0;
			while (value != 0)
			{
				count++;
				value &= value - 1;  // Clear the lowest set bit
			}
			return count;
		}

		/// <summary>
		/// Count how many data types come before the requested one in the standard order.
		/// Order: BI (0x01), BY (0x02), H (0x04), W (0x08), F (0x10), D (0x20)
		/// Only counts data types that are supported (present in supportedPrefixes).
		/// </summary>
		private static int CountDataTypesBeforeInPrefixes(DataTypePrefixes supportedPrefixes, DataTypePrefixes requestedPrefix)
		{
			// Standard data type order
			DataTypePrefixes[] prefixOrder = {
				DataTypePrefixes.BI,
				DataTypePrefixes.BY,
				DataTypePrefixes.H,
				DataTypePrefixes.W,
				DataTypePrefixes.F,
				DataTypePrefixes.D
			};

			int count = 0;
			foreach (var prefix in prefixOrder)
			{
				if (prefix == requestedPrefix)
					return count;
				if ((supportedPrefixes & prefix) != 0)
					count++;
			}
			return count;
		}

		private static void EnsureInitialized()
		{
			if (_initialized) return;

			InitializeOpcodes();
			LoadDirectOperandMetadataFromJson();
			_initialized = true;
		}

        private static void InitializeOpcodes()
        {
            AddInstruction(0xFC04, ":=", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0x0004, ":=", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0x0008, ":=", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0x000C, ":=", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0x0010, ":=", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0x0014, ":=", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0xFC08, ":=", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0x0018, ":=", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0xFC0C, ":=", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0x001C, ":=", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0xFC10, ":=", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 10);
            AddInstruction(0x0020, ":=", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 11);
            AddInstruction(0x0024, ":=", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 12);
            AddInstruction(0x0028, ":=", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 13);
            AddInstruction(0xFC08, "b:=", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0x0018, "b:=", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFC0C, "b:=", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0x001C, "b:=", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFC10, "b:=", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0x0020, "b:=", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0x0024, "b:=", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0x0028, "b:=", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFC0A, "b:=", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0x0018, "r:=", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFC0C, "r:=", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0x001C, "r:=", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFC10, "r:=", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0x0020, "r:=", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0x0024, "r:=", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0x0028, "r:=", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFC0A, "r:=", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFC09, "r:=", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFC0C, "=:", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0x001C, "=:", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFC10, "=:", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0x0020, "=:", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0x0024, "=:", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0x0028, "=:", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0xFC0A, "=:", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0xFC09, "=:", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0xFC0B, "=:", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0x0019, "=:", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0xFC14, "=:", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 10);
            AddInstruction(0x001A, "=:", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 11);
            AddInstruction(0x001B, "=:", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 12);
            AddInstruction(0x002C, "=:", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 13);
            AddInstruction(0xFC0A, "b=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFC09, "b=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFC0B, "b=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0x0019, "b=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFC14, "b=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0x001A, "b=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0x001B, "b=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0x002C, "b=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFCBD, "b=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFC09, "r=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFC0B, "r=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0x0019, "r=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFC14, "r=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0x001A, "r=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0x001B, "r=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0x002C, "r=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFCBD, "r=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFCBE, "r=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFC0B, "move", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 0);
            AddInstruction(0x0019, "move", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 1);
            AddInstruction(0xFC14, "move", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 2);
            AddInstruction(0x001A, "move", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 3);
            AddInstruction(0x001B, "move", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 4);
            AddInstruction(0x002C, "move", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 5);
            AddInstruction(0xFCBD, "move", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 6);
            AddInstruction(0xFCBE, "move", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 7);
            AddInstruction(0xFCBF, "move", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 8);
            AddInstruction(0x0052, "move", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 9);
            AddInstruction(0xFCDC, "move", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 10);
            AddInstruction(0xFCDD, "move", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 11);
            AddInstruction(0xFC18, "move", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 12);
            AddInstruction(0x0030, "move", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 13);
            AddInstruction(0xFCBD, "swap", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 0);
            AddInstruction(0xFCBE, "swap", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 1);
            AddInstruction(0xFCBF, "swap", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 2);
            AddInstruction(0x0052, "swap", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 3);
            AddInstruction(0xFCDC, "swap", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 4);
            AddInstruction(0xFCDD, "swap", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 5);
            AddInstruction(0xFC18, "swap", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 6);
            AddInstruction(0x0030, "swap", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 7);
            AddInstruction(0xFC1C, "swap", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 8);
            AddInstruction(0x0034, "swap", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 9);
            AddInstruction(0x0038, "swap", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 10);
            AddInstruction(0x003C, "swap", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 11);
            AddInstruction(0xFC15, "swap", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 12);
            AddInstruction(0x002D, "swap", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 13);
            AddInstruction(0xFC18, "comp", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0x0030, "comp", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFC1C, "comp", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0x0034, "comp", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0x0038, "comp", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0x003C, "comp", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0xFC15, "comp", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0x002D, "comp", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0xFC16, "comp", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0x002E, "comp", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0x002F, "comp", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 10);
            AddInstruction(0x0040, "comp", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 11);
            AddInstruction(0x0041, "comp", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 12);
            AddInstruction(0x0042, "comp", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 13);
            AddInstruction(0xFC15, "comp2", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 0);
            AddInstruction(0x002D, "comp2", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 1);
            AddInstruction(0xFC16, "comp2", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 2);
            AddInstruction(0x002E, "comp2", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 3);
            AddInstruction(0x002F, "comp2", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 4);
            AddInstruction(0x0040, "comp2", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 5);
            AddInstruction(0x0041, "comp2", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 6);
            AddInstruction(0x0042, "comp2", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 7);
            AddInstruction(0x0043, "comp2", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 8);
            AddInstruction(0x0044, "comp2", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 9);
            AddInstruction(0x0045, "comp2", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 10);
            AddInstruction(0x0046, "comp2", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 11);
            AddInstruction(0xFE08, "comp2", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 12);
            AddInstruction(0xFE0C, "comp2", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 13);
            AddInstruction(0x0041, "test", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 0);
            AddInstruction(0x0042, "test", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 1);
            AddInstruction(0x0043, "test", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 2);
            AddInstruction(0x0044, "test", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 3);
            AddInstruction(0x0045, "test", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 4);
            AddInstruction(0x0046, "test", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 5);
            AddInstruction(0xFE08, "test", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 6);
            AddInstruction(0xFE0C, "test", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 7);
            AddInstruction(0x0090, "test", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 8);
            AddInstruction(0x0094, "test", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 9);
            AddInstruction(0x0094, "test", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 10);
            AddInstruction(0xFE10, "test", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 11);
            AddInstruction(0xFE14, "test", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 12);
            AddInstruction(0xFE18, "test", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 13);
            AddInstruction(0xFE08, "neg", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 0);
            AddInstruction(0xFE0C, "neg", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 1);
            AddInstruction(0x0090, "neg", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 2);
            AddInstruction(0x0094, "neg", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 3);
            AddInstruction(0x0094, "neg", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 4);
            AddInstruction(0xFE10, "neg", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 5);
            AddInstruction(0xFE14, "neg", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 6);
            AddInstruction(0xFE18, "neg", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 7);
            AddInstruction(0x0098, "neg", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 8);
            AddInstruction(0xFF10, "neg", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 9);
            AddInstruction(0xFF00, "neg", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 10);
            AddInstruction(0xFF04, "neg", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 11);
            AddInstruction(0xFF08, "neg", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 12);
            AddInstruction(0xFE10, "inv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 0, 0, 0);
            AddInstruction(0xFE14, "inv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 0, 0, 1);
            AddInstruction(0xFE18, "inv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 0, 0, 2);
            AddInstruction(0x0098, "inv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 0, 0, 3);
            AddInstruction(0xFF10, "inv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 0, 0, 4);
            AddInstruction(0xFF00, "inv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 0, 0, 5);
            AddInstruction(0xFF04, "inv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 0, 0, 6);
            AddInstruction(0xFF08, "inv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 0, 0, 7);
            AddInstruction(0xFF0C, "inv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 0, 0, 8);
            AddInstruction(0xFF0C, "inv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 0, 0, 9);
            AddInstruction(0x0084, "inv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 0, 0, 10);
            AddInstruction(0x0084, "inv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 0, 0, 11);
            AddInstruction(0xFF10, "invc", DataTypePrefixes.W | DataTypePrefixes.R_N, 0, 0, 0);
            AddInstruction(0xFF00, "invc", DataTypePrefixes.W | DataTypePrefixes.R_N, 0, 0, 1);
            AddInstruction(0xFF04, "invc", DataTypePrefixes.W | DataTypePrefixes.R_N, 0, 0, 2);
            AddInstruction(0xFF08, "invc", DataTypePrefixes.W | DataTypePrefixes.R_N, 0, 0, 3);
            AddInstruction(0xFF0C, "invc", DataTypePrefixes.W | DataTypePrefixes.R_N, 0, 0, 4);
            AddInstruction(0xFF0C, "invc", DataTypePrefixes.W | DataTypePrefixes.R_N, 0, 0, 5);
            AddInstruction(0x0084, "invc", DataTypePrefixes.W | DataTypePrefixes.R_N, 0, 0, 6);
            AddInstruction(0x0084, "invc", DataTypePrefixes.W | DataTypePrefixes.R_N, 0, 0, 7);
            AddInstruction(0x0084, "invc", DataTypePrefixes.W | DataTypePrefixes.R_N, 0, 0, 8);
            AddInstruction(0xFF00, "abs", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 0);
            AddInstruction(0xFF04, "abs", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 1);
            AddInstruction(0xFF08, "abs", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 2);
            AddInstruction(0xFF0C, "abs", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 3);
            AddInstruction(0xFF0C, "abs", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 4);
            AddInstruction(0x0084, "abs", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 5);
            AddInstruction(0x0084, "abs", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 6);
            AddInstruction(0x0084, "abs", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 7);
            AddInstruction(0x0084, "abs", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 8);
            AddInstruction(0x0088, "abs", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 9);
            AddInstruction(0x008C, "abs", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 10);
            AddInstruction(0xFC85, "abs", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 11);
            AddInstruction(0x0048, "abs", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 12);
            AddInstruction(0x0084, "clr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 0);
            AddInstruction(0x0084, "clr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 1);
            AddInstruction(0x0084, "clr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 2);
            AddInstruction(0x0084, "clr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 3);
            AddInstruction(0x0088, "clr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 4);
            AddInstruction(0x008C, "clr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 5);
            AddInstruction(0xFC85, "clr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 6);
            AddInstruction(0x0048, "clr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 7);
            AddInstruction(0x0049, "clr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 8);
            AddInstruction(0x004A, "clr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 9);
            AddInstruction(0x004B, "clr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 10);
            AddInstruction(0x004C, "clr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 11);
            AddInstruction(0xFC86, "clr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 12);
            AddInstruction(0xFC87, "clr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 0, 0, 13);
            AddInstruction(0xFC85, "stz", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 0);
            AddInstruction(0x0048, "stz", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 1);
            AddInstruction(0x0049, "stz", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 2);
            AddInstruction(0x004A, "stz", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 3);
            AddInstruction(0x004B, "stz", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 4);
            AddInstruction(0x004C, "stz", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 5);
            AddInstruction(0xFC86, "stz", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 6);
            AddInstruction(0xFC87, "stz", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 7);
            AddInstruction(0xFC88, "stz", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 8);
            AddInstruction(0x004D, "stz", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 9);
            AddInstruction(0x0047, "stz", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 10);
            AddInstruction(0xFC89, "stz", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 11);
            AddInstruction(0xFC8A, "stz", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 12);
            AddInstruction(0x004E, "stz", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 13);
            AddInstruction(0xFC86, "set1", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 0);
            AddInstruction(0xFC87, "set1", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 1);
            AddInstruction(0xFC88, "set1", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 2);
            AddInstruction(0x004D, "set1", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 3);
            AddInstruction(0x0047, "set1", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 4);
            AddInstruction(0xFC89, "set1", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 5);
            AddInstruction(0xFC8A, "set1", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 6);
            AddInstruction(0x004E, "set1", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 7);
            AddInstruction(0x004F, "set1", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 8);
            AddInstruction(0x0050, "set1", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 9);
            AddInstruction(0xFC8B, "set1", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 10);
            AddInstruction(0xFC8C, "set1", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 11);
            AddInstruction(0xFC8D, "set1", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 12);
            AddInstruction(0x0051, "set1", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 13);
            AddInstruction(0xFC8A, "incr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 0);
            AddInstruction(0x004E, "incr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 1);
            AddInstruction(0x004F, "incr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 2);
            AddInstruction(0x0050, "incr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 3);
            AddInstruction(0xFC8B, "incr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 4);
            AddInstruction(0xFC8C, "incr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 5);
            AddInstruction(0xFC8D, "incr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 6);
            AddInstruction(0x0051, "incr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 7);
            AddInstruction(0xFC8E, "incr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 8);
            AddInstruction(0xFC8F, "incr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 9);
            AddInstruction(0xFDCC, "incr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 10);
            AddInstruction(0xFC90, "incr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 11);
            AddInstruction(0xFC94, "incr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 12);
            AddInstruction(0xFC8C, "decr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 0);
            AddInstruction(0xFC8D, "decr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 1);
            AddInstruction(0x0051, "decr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 2);
            AddInstruction(0xFC8E, "decr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 3);
            AddInstruction(0xFC8F, "decr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 4);
            AddInstruction(0xFDCC, "decr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 5);
            AddInstruction(0xFC90, "decr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 6);
            AddInstruction(0xFC94, "decr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 7);
            AddInstruction(0x00E4, "decr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 8);
            AddInstruction(0xFDF8, "decr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 9);
            AddInstruction(0xFC98, "decr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 10);
            AddInstruction(0xFC9C, "decr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 11);
            AddInstruction(0x00A0, "decr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 12);
            AddInstruction(0xFDCC, "and", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFC90, "and", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFC94, "and", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0x00E4, "and", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0xFDF8, "and", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0xFC98, "and", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0xFC9C, "and", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0x00A0, "and", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0xFDFC, "and", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0xFCA0, "and", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0xFCA4, "and", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 10);
            AddInstruction(0x00A4, "and", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 11);
            AddInstruction(0xFDF8, "or", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFC98, "or", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFC9C, "or", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0x00A0, "or", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0xFDFC, "or", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0xFCA0, "or", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0xFCA4, "or", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0x00A4, "or", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0xFCA8, "or", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0xFCA9, "or", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0xFCAA, "or", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 10);
            AddInstruction(0xFCAB, "or", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 11);
            AddInstruction(0xFDFC, "xor", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFCA0, "xor", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFCA4, "xor", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0x00A4, "xor", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0xFCA8, "xor", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0xFCA9, "xor", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0xFCAA, "xor", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0xFCAB, "xor", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0xFCAC, "xor", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0xFCAD, "xor", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0xFCAE, "xor", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 10);
            AddInstruction(0xFCAF, "xor", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 11);
            AddInstruction(0xFCA8, "shl", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 0);
            AddInstruction(0xFCA9, "shl", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 1);
            AddInstruction(0xFCAA, "shl", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 2);
            AddInstruction(0xFCAB, "shl", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 3);
            AddInstruction(0xFCAC, "shl", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 4);
            AddInstruction(0xFCAD, "shl", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 5);
            AddInstruction(0xFCAE, "shl", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 6);
            AddInstruction(0xFCAF, "shl", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 7);
            AddInstruction(0xFCB0, "shl", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 8);
            AddInstruction(0xFCB4, "shl", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 9);
            AddInstruction(0xFCB8, "shl", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 10);
            AddInstruction(0xFCAB, "sha", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 0);
            AddInstruction(0xFCAC, "sha", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 1);
            AddInstruction(0xFCAD, "sha", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 2);
            AddInstruction(0xFCAE, "sha", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 3);
            AddInstruction(0xFCAF, "sha", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 4);
            AddInstruction(0xFCB0, "sha", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 5);
            AddInstruction(0xFCB4, "sha", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 6);
            AddInstruction(0xFCB8, "sha", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 7);
            AddInstruction(0xFDD0, "sha", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 8);
            AddInstruction(0xFDD4, "sha", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 9);
            AddInstruction(0xFDD8, "sha", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 10);
            AddInstruction(0xFCAE, "shr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 0);
            AddInstruction(0xFCAF, "shr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 1);
            AddInstruction(0xFCB0, "shr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 2);
            AddInstruction(0xFCB4, "shr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 3);
            AddInstruction(0xFCB8, "shr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 4);
            AddInstruction(0xFDD0, "shr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 5);
            AddInstruction(0xFDD4, "shr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 6);
            AddInstruction(0xFDD8, "shr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 7);
            AddInstruction(0xFDDC, "shr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 8);
            AddInstruction(0xFE7D, "shr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 9);
            AddInstruction(0xFE7E, "shr", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 10);
            AddInstruction(0xFCB4, "getbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 2, 0, 0);
            AddInstruction(0xFCB8, "getbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 2, 0, 1);
            AddInstruction(0xFDD0, "getbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 2, 0, 2);
            AddInstruction(0xFDD4, "getbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 2, 0, 3);
            AddInstruction(0xFDD8, "getbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 2, 0, 4);
            AddInstruction(0xFDDC, "getbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 2, 0, 5);
            AddInstruction(0xFE7D, "getbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 2, 0, 6);
            AddInstruction(0xFE7E, "getbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 2, 0, 7);
            AddInstruction(0xFE7F, "getbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 2, 0, 8);
            AddInstruction(0xFE80, "getbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 2, 0, 9);
            AddInstruction(0xFE81, "getbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 2, 0, 10);
            AddInstruction(0xFDD4, "putbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 2, 0, 0);
            AddInstruction(0xFDD8, "putbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 2, 0, 1);
            AddInstruction(0xFDDC, "putbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 2, 0, 2);
            AddInstruction(0xFE7D, "putbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 2, 0, 3);
            AddInstruction(0xFE7E, "putbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 2, 0, 4);
            AddInstruction(0xFE7F, "putbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 2, 0, 5);
            AddInstruction(0xFE80, "putbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 2, 0, 6);
            AddInstruction(0xFE81, "putbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 2, 0, 7);
            AddInstruction(0xFE82, "putbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 2, 0, 8);
            AddInstruction(0xFDE0, "putbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 2, 0, 9);
            AddInstruction(0xFDE4, "putbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 2, 0, 10);
            AddInstruction(0xFE7D, "clebi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 0);
            AddInstruction(0xFE7E, "clebi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 1);
            AddInstruction(0xFE7F, "clebi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 2);
            AddInstruction(0xFE80, "clebi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 3);
            AddInstruction(0xFE81, "clebi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 4);
            AddInstruction(0xFE82, "clebi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 5);
            AddInstruction(0xFDE0, "clebi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 6);
            AddInstruction(0xFDE4, "clebi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 7);
            AddInstruction(0xFDE8, "clebi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 8);
            AddInstruction(0xFDEC, "clebi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 9);
            AddInstruction(0xFDF0, "clebi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 10);
            AddInstruction(0xFE80, "setbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 0);
            AddInstruction(0xFE81, "setbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 1);
            AddInstruction(0xFE82, "setbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 2);
            AddInstruction(0xFDE0, "setbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 3);
            AddInstruction(0xFDE4, "setbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 4);
            AddInstruction(0xFDE8, "setbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 5);
            AddInstruction(0xFDEC, "setbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 6);
            AddInstruction(0xFDF0, "setbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 7);
            AddInstruction(0xFDF4, "setbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 8);
            AddInstruction(0xFE58, "setbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 9);
            AddInstruction(0xFE5C, "setbi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W, 2, 0, 10);
            AddInstruction(0xFDE0, "getbf", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 0);
            AddInstruction(0xFDE4, "getbf", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 1);
            AddInstruction(0xFDE8, "getbf", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 2);
            AddInstruction(0xFDEC, "getbf", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 3);
            AddInstruction(0xFDF0, "getbf", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 4);
            AddInstruction(0xFDF4, "getbf", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 5);
            AddInstruction(0xFE58, "getbf", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 6);
            AddInstruction(0xFE5C, "getbf", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 7);
            AddInstruction(0xFE60, "getbf", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 8);
            AddInstruction(0xFE64, "getbf", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 9);
            AddInstruction(0xFE68, "getbf", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 10);
            AddInstruction(0xFDEC, "putbf", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 0);
            AddInstruction(0xFDF0, "putbf", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 1);
            AddInstruction(0xFDF4, "putbf", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 2);
            AddInstruction(0xFE58, "putbf", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 3);
            AddInstruction(0xFE5C, "putbf", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 4);
            AddInstruction(0xFE60, "putbf", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 5);
            AddInstruction(0xFE64, "putbf", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 6);
            AddInstruction(0xFE68, "putbf", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 7);
            AddInstruction(0xFE6C, "putbf", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 8);
            AddInstruction(0xFC34, "putbf", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 9);
            AddInstruction(0xFC38, "putbf", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 10);
            // REM: tn REM <a>,<b>,<c> - Floating remainder
            // Per ND-500 YAML spec - Fn: 0xFE58+(n-1), Dn: 0xFE5C+(n-1)
            AddInstruction(0xFE58, "rem", DataTypePrefixes.F | DataTypePrefixes.R_N, 3, 0, 0);
            AddInstruction(0xFE5C, "rem", DataTypePrefixes.D | DataTypePrefixes.R_N, 3, 0, 0);
            AddInstruction(0xFE60, "int", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFE64, "int", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFE68, "int", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0xFE6C, "int", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0xFC34, "int", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0xFC38, "int", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0x0054, "int", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0x0058, "int", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0x005C, "int", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0xFC3C, "int", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0xFE68, "intr", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFE6C, "intr", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFC34, "intr", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0xFC38, "intr", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0x0054, "intr", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0x0058, "intr", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0x005C, "intr", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0xFC3C, "intr", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0xFC40, "intr", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0x0060, "intr", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0xFC34, "+", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFC38, "+", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0x0054, "+", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0x0058, "+", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0x005C, "+", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0xFC3C, "+", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0xFC40, "+", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0x0060, "+", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0x0064, "+", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0x0068, "+", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0xFC44, "+", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 10);
            AddInstruction(0xFC48, "+", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 11);
            AddInstruction(0x006C, "+", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 12);
            AddInstruction(0xFC3C, "-", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFC40, "-", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0x0060, "-", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0x0064, "-", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0x0068, "-", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0xFC44, "-", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0xFC48, "-", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0x006C, "-", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0x0070, "-", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0x0074, "-", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0xFC4C, "-", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 10);
            AddInstruction(0xFC50, "-", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 11);
            AddInstruction(0x0078, "-", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 12);
            AddInstruction(0xFC44, "*", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFC48, "*", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0x006C, "*", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0x0070, "*", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0x0074, "*", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0xFC4C, "*", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0xFC50, "*", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0x0078, "*", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0x007C, "*", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0x00E8, "*", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0xFC17, "*", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 10);
            AddInstruction(0xFC54, "*", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 11);
            AddInstruction(0x0053, "*", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 12);
            AddInstruction(0xFC4C, "/", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFC50, "/", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0x0078, "/", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0x007C, "/", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0x00E8, "/", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0xFC17, "/", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0xFC54, "/", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0x0053, "/", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0xFC56, "/", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0xFC57, "/", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0xFC58, "/", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 10);
            AddInstruction(0xFC59, "/", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 11);
            AddInstruction(0x00E0, "/", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 12);
            AddInstruction(0xFC17, "add2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 0);
            AddInstruction(0xFC54, "add2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 1);
            AddInstruction(0x0053, "add2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 2);
            AddInstruction(0xFC56, "add2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 3);
            AddInstruction(0xFC57, "add2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 4);
            AddInstruction(0xFC58, "add2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 5);
            AddInstruction(0xFC59, "add2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 6);
            AddInstruction(0x00E0, "add2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 7);
            AddInstruction(0xFC5B, "add2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 8);
            AddInstruction(0xFC5C, "add2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 9);
            AddInstruction(0xFC5D, "add2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 10);
            AddInstruction(0xFC5E, "add2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 11);
            AddInstruction(0xFC5F, "add2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 12);
            AddInstruction(0xFC58, "sub2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 0);
            AddInstruction(0xFC59, "sub2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 1);
            AddInstruction(0x00E0, "sub2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 2);
            AddInstruction(0xFC5B, "sub2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 3);
            AddInstruction(0xFC5C, "sub2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 4);
            AddInstruction(0xFC5D, "sub2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 5);
            AddInstruction(0xFC5E, "sub2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 6);
            AddInstruction(0xFC5F, "sub2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 7);
            AddInstruction(0xFC60, "sub2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 8);
            AddInstruction(0xFC61, "sub2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 9);
            AddInstruction(0xFC62, "sub2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 10);
            AddInstruction(0xFC63, "sub2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 11);
            AddInstruction(0xFC64, "sub2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 12);
            AddInstruction(0xFC5D, "mul2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 0);
            AddInstruction(0xFC5E, "mul2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 1);
            AddInstruction(0xFC5F, "mul2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 2);
            AddInstruction(0xFC60, "mul2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 3);
            AddInstruction(0xFC61, "mul2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 4);
            AddInstruction(0xFC62, "mul2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 5);
            AddInstruction(0xFC63, "mul2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 6);
            AddInstruction(0xFC64, "mul2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 7);
            AddInstruction(0xFC65, "mul2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 8);
            AddInstruction(0xFC66, "mul2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 9);
            AddInstruction(0xFC67, "mul2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 10);
            AddInstruction(0xFC68, "mul2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 11);
            AddInstruction(0xFC69, "mul2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 12);
            AddInstruction(0xFC62, "div2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 0);
            AddInstruction(0xFC63, "div2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 1);
            AddInstruction(0xFC64, "div2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 2);
            AddInstruction(0xFC65, "div2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 3);
            AddInstruction(0xFC66, "div2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 4);
            AddInstruction(0xFC67, "div2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 5);
            AddInstruction(0xFC68, "div2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 6);
            AddInstruction(0xFC69, "div2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 7);
            AddInstruction(0xFC6A, "div2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 8);
            AddInstruction(0xFC6B, "div2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 9);
            AddInstruction(0xFC6C, "div2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 10);
            AddInstruction(0xFC6D, "div2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 11);
            AddInstruction(0xFC6E, "div2", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 12);
            AddInstruction(0xFC67, "add3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 0);
            AddInstruction(0xFC68, "add3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 1);
            AddInstruction(0xFC69, "add3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 2);
            AddInstruction(0xFC6A, "add3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 3);
            AddInstruction(0xFC6B, "add3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 4);
            AddInstruction(0xFC6C, "add3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 5);
            AddInstruction(0xFC6D, "add3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 6);
            AddInstruction(0xFC6E, "add3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 7);
            AddInstruction(0xFC6F, "add3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 8);
            AddInstruction(0xFC70, "add3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 9);
            AddInstruction(0xFC71, "add3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 10);
            AddInstruction(0xFC72, "add3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 11);
            AddInstruction(0xFC73, "add3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 12);
            AddInstruction(0xFC6C, "sub3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 0);
            AddInstruction(0xFC6D, "sub3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 1);
            AddInstruction(0xFC6E, "sub3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 2);
            AddInstruction(0xFC6F, "sub3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 3);
            AddInstruction(0xFC70, "sub3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 4);
            AddInstruction(0xFC71, "sub3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 5);
            AddInstruction(0xFC72, "sub3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 6);
            AddInstruction(0xFC73, "sub3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 7);
            AddInstruction(0xFC74, "sub3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 8);
            AddInstruction(0xFC75, "sub3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 9);
            AddInstruction(0xFC76, "sub3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 10);
            AddInstruction(0xFC77, "sub3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 11);
            AddInstruction(0xFC78, "sub3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 12);
            AddInstruction(0xFC71, "mul3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 0);
            AddInstruction(0xFC72, "mul3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 1);
            AddInstruction(0xFC73, "mul3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 2);
            AddInstruction(0xFC74, "mul3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 3);
            AddInstruction(0xFC75, "mul3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 4);
            AddInstruction(0xFC76, "mul3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 5);
            AddInstruction(0xFC77, "mul3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 6);
            AddInstruction(0xFC78, "mul3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 7);
            AddInstruction(0xFC79, "mul3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 8);
            AddInstruction(0xFC7A, "mul3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 9);
            AddInstruction(0xFC20, "mul3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 10);
            AddInstruction(0xFC24, "mul3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 11);
            AddInstruction(0xFC28, "mul3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 12);
            AddInstruction(0xFC76, "div3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 0);
            AddInstruction(0xFC77, "div3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 1);
            AddInstruction(0xFC78, "div3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 2);
            AddInstruction(0xFC79, "div3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 3);
            AddInstruction(0xFC7A, "div3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 4);
            AddInstruction(0xFC20, "div3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 5);
            AddInstruction(0xFC24, "div3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 6);
            AddInstruction(0xFC28, "div3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 7);
            AddInstruction(0xFC2C, "div3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 8);
            AddInstruction(0xFC30, "div3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 9);
            AddInstruction(0xFC7C, "div3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 10);
            AddInstruction(0xFC80, "div3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 11);
            AddInstruction(0xFE48, "div3", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 12);
            // MUL4: tn MUL4 <a>,<b>,<c> - Multiply with overflow to register
            // Per ND-500 Reference Manual section 11.13
            // BYn: 0xFC20+(n-1), Hn: 0xFC24+(n-1), Wn: 0xFC28+(n-1)
            // 12 variants for different addressing modes
            AddInstruction(0xFC20, "mul4", DataTypePrefixes.BY | DataTypePrefixes.R_N, 3, 0, 0);
            AddInstruction(0xFC24, "mul4", DataTypePrefixes.H | DataTypePrefixes.R_N, 3, 0, 0);
            AddInstruction(0xFC28, "mul4", DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 0);
            // DIV4: tn DIV4 <a>,<b>,<c> - Divide with remainder to register
            // Per ND-500 Reference Manual section 11.14
            // BYn: 0xFC2C+(n-1), Hn: 0xFC30+(n-1), Wn: 0xFC7C+(n-1)
            AddInstruction(0xFC2C, "div4", DataTypePrefixes.BY | DataTypePrefixes.R_N, 3, 0, 0);
            AddInstruction(0xFC30, "div4", DataTypePrefixes.H | DataTypePrefixes.R_N, 3, 0, 0);
            AddInstruction(0xFC7C, "div4", DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 0);
            // UMUL: Wn UMUL <a>,<b>,<c> - Unsigned multiply with overflow to register
            // Per ND-500 Reference Manual section 11.15
            // Wn: 0xFC80+(n-1)
            AddInstruction(0xFC80, "umul", DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 0);
            // UDIV: Wn UDIV <a>,<b>,<c> - Unsigned divide
            // Per ND-500 Reference Manual section 11.16
            // Wn: 0xFE48+(n-1)
            AddInstruction(0xFE48, "udiv", DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 0);
            // ADDC: Wn ADDC <addend> - Add with carry (opcodes 0xFE40-0xFE43 for W1-W4)
            // Per ND-500 Reference Manual section 11.17
            AddInstruction(0xFE40, "addc", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 0);
            // SUBC: Wn SUBC <subtrahend> - Subtract with carry (opcodes 0xFE44-0xFE47 for W1-W4)
            // Per ND-500 Reference Manual section 11.18
            AddInstruction(0xFE44, "subc", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 0);
            // MULAD: tn MULAD <x>,<y> - Multiply and add (Rn * <x> + <y> -> Rn)
            // Per ND-500 Reference Manual section 11.19
            // BYn: 0xFCE8+(n-1), Hn: 0xFCEC+(n-1), Wn: 0x00A8+(n-1), Fn: 0xFCF0+(n-1), Dn: 0xFCF4+(n-1)
            AddInstruction(0xFCE8, "mulad", DataTypePrefixes.BY | DataTypePrefixes.R_N, 2, 0, 0);
            AddInstruction(0xFCEC, "mulad", DataTypePrefixes.H | DataTypePrefixes.R_N, 2, 0, 0);
            AddInstruction(0x00A8, "mulad", DataTypePrefixes.W | DataTypePrefixes.R_N, 2, 0, 0);
            AddInstruction(0xFCF0, "mulad", DataTypePrefixes.F | DataTypePrefixes.R_N, 2, 0, 0);
            AddInstruction(0xFCF4, "mulad", DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 0);
            // PSUM: tn PSUM <x>,<y> - Sum of products (Rn * <x> + <y> -> Rn)
            // Per ND-500 Reference Manual section 11.20
            // BYn: 0xFCF8+(n-1), Hn: 0xFCFC+(n-1), Wn: 0xFD00+(n-1), Fn: 0xFD04+(n-1), Dn: 0xFD08+(n-1)
            AddInstruction(0xFCF8, "psum", DataTypePrefixes.BY | DataTypePrefixes.R_N, 2, 0, 0);
            AddInstruction(0xFCFC, "psum", DataTypePrefixes.H | DataTypePrefixes.R_N, 2, 0, 0);
            AddInstruction(0xFD00, "psum", DataTypePrefixes.W | DataTypePrefixes.R_N, 2, 0, 0);
            AddInstruction(0xFD04, "psum", DataTypePrefixes.F | DataTypePrefixes.R_N, 2, 0, 0);
            AddInstruction(0xFD08, "psum", DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 0);
            // AXI: tn AXI <a>,<i> - A to the I'th power (<a>**<i> -> Rn)
            // Per ND-500 Reference Manual section 12.1
            // Fn: 0xFCC0+(n-1), Dn: 0xFCC4+(n-1)
            AddInstruction(0xFCC0, "axi", DataTypePrefixes.F | DataTypePrefixes.R_N, 2, 0, 0);
            AddInstruction(0xFCC4, "axi", DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 0);
            // IXI: tn IXI <i>,<j> - I to the J'th power (<i>**<j> -> Rn)
            // Per ND-500 Reference Manual section 12.2
            // BYn: 0xFCC8+(n-1), Hn: 0xFCCC+(n-1), Wn: 0xFCD0+(n-1)
            AddInstruction(0xFCC8, "ixi", DataTypePrefixes.BY | DataTypePrefixes.R_N, 2, 0, 0);
            AddInstruction(0xFCCC, "ixi", DataTypePrefixes.H | DataTypePrefixes.R_N, 2, 0, 0);
            AddInstruction(0xFCD0, "ixi", DataTypePrefixes.W | DataTypePrefixes.R_N, 2, 0, 0);
            AddInstruction(0xFCE0, "poly", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 3, 0, 0);
            AddInstruction(0xFCE4, "poly", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 3, 0, 1);
            AddInstruction(0xFCD4, "poly", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 3, 0, 2);
            AddInstruction(0xFCD8, "poly", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 3, 0, 3);
            AddInstruction(0xFF58, "poly", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 3, 0, 4);
            AddInstruction(0xFF84, "poly", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 3, 0, 5);
            AddInstruction(0xFF5C, "poly", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 3, 0, 6);
            AddInstruction(0xFF88, "poly", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 3, 0, 7);
            AddInstruction(0xFF60, "poly", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 3, 0, 8);
            AddInstruction(0xFF8C, "poly", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 3, 0, 9);
            AddInstruction(0xFCD4, "sqrt", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFCD8, "sqrt", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFF58, "sqrt", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0xFF84, "sqrt", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0xFF5C, "sqrt", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0xFF88, "sqrt", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0xFF60, "sqrt", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0xFF8C, "sqrt", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0xFF64, "sqrt", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0xFF90, "sqrt", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0xFF58, "sin", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFF84, "sin", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFF5C, "sin", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0xFF88, "sin", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0xFF60, "sin", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0xFF8C, "sin", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0xFF64, "sin", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0xFF90, "sin", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0xFF68, "sin", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0xFF94, "sin", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0xFF5C, "asin", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFF88, "asin", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFF60, "asin", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0xFF8C, "asin", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0xFF64, "asin", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0xFF90, "asin", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0xFF68, "asin", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0xFF94, "asin", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0xFF6C, "asin", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0xFF98, "asin", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0xFF60, "cos", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFF8C, "cos", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFF64, "cos", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0xFF90, "cos", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0xFF68, "cos", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0xFF94, "cos", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0xFF6C, "cos", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0xFF98, "cos", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0xFF70, "cos", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0xFF9C, "cos", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0xFF64, "acos", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFF90, "acos", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFF68, "acos", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0xFF94, "acos", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0xFF6C, "acos", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0xFF98, "acos", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0xFF70, "acos", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0xFF9C, "acos", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0xFF74, "acos", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0xFFA0, "acos", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0xFF68, "tan", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFF94, "tan", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFF6C, "tan", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0xFF98, "tan", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0xFF70, "tan", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0xFF9C, "tan", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0xFF74, "tan", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0xFFA0, "tan", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0xFF78, "tan", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0xFFA4, "tan", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0xFF6C, "atan", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFF98, "atan", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFF70, "atan", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0xFF9C, "atan", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0xFF74, "atan", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0xFFA0, "atan", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0xFF78, "atan", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0xFFA4, "atan", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0xFF7C, "atan", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0xFFA8, "atan", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0xFF70, "atan2", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 0);
            AddInstruction(0xFF9C, "atan2", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 1);
            AddInstruction(0xFF74, "atan2", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 2);
            AddInstruction(0xFFA0, "atan2", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 3);
            AddInstruction(0xFF78, "atan2", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 4);
            AddInstruction(0xFFA4, "atan2", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 5);
            AddInstruction(0xFF7C, "atan2", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 6);
            AddInstruction(0xFFA8, "atan2", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 7);
            AddInstruction(0xFF80, "atan2", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 8);
            AddInstruction(0xFFAC, "atan2", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 9);
            AddInstruction(0xFF74, "exp", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFFA0, "exp", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFF78, "exp", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0xFFA4, "exp", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0xFF7C, "exp", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0xFFA8, "exp", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0xFF80, "exp", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0xFFAC, "exp", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0x00C0, "exp", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0x00C1, "exp", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0xFF78, "alog", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFFA4, "alog", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFF7C, "alog", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0xFFA8, "alog", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0xFF80, "alog", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0xFFAC, "alog", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0x00C0, "alog", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0x00C1, "alog", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0x00C2, "alog", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0x00B4, "alog", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0xFF7C, "alog2", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFFA8, "alog2", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFF80, "alog2", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0xFFAC, "alog2", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0x00C0, "alog2", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0x00C1, "alog2", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0x00C2, "alog2", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0x00B4, "alog2", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0x00C4, "alog2", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0x00C5, "alog2", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0xFF80, "alog10", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFFAC, "alog10", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0x00C0, "alog10", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0x00C1, "alog10", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0x00C2, "alog10", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0x00B4, "alog10", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0x00C4, "alog10", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0x00C5, "alog10", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0x00C6, "alog10", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0x00C7, "alog10", DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0x00C0, "go", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0x00C1, "go", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0x00C2, "go", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0x00B4, "go", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0x00C4, "go", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0x00C5, "go", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0x00C6, "go", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0x00C7, "go", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0x00C8, "go", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0x00C9, "go", DataTypePrefixes.None, 1, 0, 9);
            AddInstruction(0x00CA, "go", DataTypePrefixes.None, 1, 0, 10);
            AddInstruction(0x00CB, "go", DataTypePrefixes.None, 1, 0, 11);
            AddInstruction(0x00CC, "go", DataTypePrefixes.None, 1, 0, 12);
            AddInstruction(0x00CD, "go", DataTypePrefixes.None, 1, 0, 13);
            AddInstruction(0x00CE, "go", DataTypePrefixes.None, 1, 0, 14);
            AddInstruction(0x00CF, "go", DataTypePrefixes.None, 1, 0, 15);
            AddInstruction(0x00D0, "go", DataTypePrefixes.None, 1, 0, 16);
            AddInstruction(0x00D1, "go", DataTypePrefixes.None, 1, 0, 17);
            AddInstruction(0x00D2, "go", DataTypePrefixes.None, 1, 0, 18);
            AddInstruction(0x00D3, "go", DataTypePrefixes.None, 1, 0, 19);
            AddInstruction(0x00D4, "go", DataTypePrefixes.None, 1, 0, 20);
            AddInstruction(0x00D5, "go", DataTypePrefixes.None, 1, 0, 21);
            AddInstruction(0x00D6, "go", DataTypePrefixes.None, 1, 0, 22);
            AddInstruction(0x00D7, "go", DataTypePrefixes.None, 1, 0, 23);
            AddInstruction(0x00D8, "go", DataTypePrefixes.None, 1, 0, 24);
            AddInstruction(0x00B4, "jumpg", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0x00C4, "jumpg", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0x00C5, "jumpg", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0x00C6, "jumpg", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0x00C7, "jumpg", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0x00C8, "jumpg", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0x00C9, "jumpg", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0x00CA, "jumpg", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0x00CB, "jumpg", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0x00C4, "if=go", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0x00C5, "if=go", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0x00C6, "if=go", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0x00C7, "if=go", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0x00C8, "if=go", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0x00C9, "if=go", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0x00CA, "if=go", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0x00CB, "if=go", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0x00CC, "if=go", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0x00CD, "if=go", DataTypePrefixes.None, 1, 0, 9);
            AddInstruction(0x00CE, "if=go", DataTypePrefixes.None, 1, 0, 10);
            AddInstruction(0x00CF, "if=go", DataTypePrefixes.None, 1, 0, 11);
            AddInstruction(0x00D0, "if=go", DataTypePrefixes.None, 1, 0, 12);
            AddInstruction(0x00D1, "if=go", DataTypePrefixes.None, 1, 0, 13);
            AddInstruction(0x00D2, "if=go", DataTypePrefixes.None, 1, 0, 14);
            AddInstruction(0x00D3, "if=go", DataTypePrefixes.None, 1, 0, 15);
            AddInstruction(0x00D4, "if=go", DataTypePrefixes.None, 1, 0, 16);
            AddInstruction(0x00C6, "if><go", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0x00C7, "if><go", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0x00C8, "if><go", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0x00C9, "if><go", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0x00CA, "if><go", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0x00CB, "if><go", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0x00CC, "if><go", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0x00CD, "if><go", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0x00CE, "if><go", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0x00CF, "if><go", DataTypePrefixes.None, 1, 0, 9);
            AddInstruction(0x00D0, "if><go", DataTypePrefixes.None, 1, 0, 10);
            AddInstruction(0x00D1, "if><go", DataTypePrefixes.None, 1, 0, 11);
            AddInstruction(0x00D2, "if><go", DataTypePrefixes.None, 1, 0, 12);
            AddInstruction(0x00D3, "if><go", DataTypePrefixes.None, 1, 0, 13);
            AddInstruction(0x00D4, "if><go", DataTypePrefixes.None, 1, 0, 14);
            AddInstruction(0x00D5, "if><go", DataTypePrefixes.None, 1, 0, 15);
            AddInstruction(0x00D6, "if><go", DataTypePrefixes.None, 1, 0, 16);
            AddInstruction(0x00C8, "if>go", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0x00C9, "if>go", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0x00CA, "if>go", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0x00CB, "if>go", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0x00CC, "if>go", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0x00CD, "if>go", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0x00CE, "if>go", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0x00CF, "if>go", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0x00D0, "if>go", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0x00D1, "if>go", DataTypePrefixes.None, 1, 0, 9);
            AddInstruction(0x00D2, "if>go", DataTypePrefixes.None, 1, 0, 10);
            AddInstruction(0x00D3, "if>go", DataTypePrefixes.None, 1, 0, 11);
            AddInstruction(0x00D4, "if>go", DataTypePrefixes.None, 1, 0, 12);
            AddInstruction(0x00D5, "if>go", DataTypePrefixes.None, 1, 0, 13);
            AddInstruction(0x00D6, "if>go", DataTypePrefixes.None, 1, 0, 14);
            AddInstruction(0x00D7, "if>go", DataTypePrefixes.None, 1, 0, 15);
            AddInstruction(0x00D8, "if>go", DataTypePrefixes.None, 1, 0, 16);
            AddInstruction(0x00CA, "if<go", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0x00CB, "if<go", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0x00CC, "if<go", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0x00CD, "if<go", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0x00CE, "if<go", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0x00CF, "if<go", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0x00D0, "if<go", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0x00D1, "if<go", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0x00D2, "if<go", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0x00D3, "if<go", DataTypePrefixes.None, 1, 0, 9);
            AddInstruction(0x00D4, "if<go", DataTypePrefixes.None, 1, 0, 10);
            AddInstruction(0x00D5, "if<go", DataTypePrefixes.None, 1, 0, 11);
            AddInstruction(0x00D6, "if<go", DataTypePrefixes.None, 1, 0, 12);
            AddInstruction(0x00D7, "if<go", DataTypePrefixes.None, 1, 0, 13);
            AddInstruction(0x00D8, "if<go", DataTypePrefixes.None, 1, 0, 14);
            AddInstruction(0x00D9, "if<go", DataTypePrefixes.None, 1, 0, 15);
            AddInstruction(0x00DA, "if<go", DataTypePrefixes.None, 1, 0, 16);
            AddInstruction(0x00CC, "if>=go", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0x00CD, "if>=go", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0x00CE, "if>=go", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0x00CF, "if>=go", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0x00D0, "if>=go", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0x00D1, "if>=go", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0x00D2, "if>=go", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0x00D3, "if>=go", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0x00D4, "if>=go", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0x00D5, "if>=go", DataTypePrefixes.None, 1, 0, 9);
            AddInstruction(0x00D6, "if>=go", DataTypePrefixes.None, 1, 0, 10);
            AddInstruction(0x00D7, "if>=go", DataTypePrefixes.None, 1, 0, 11);
            AddInstruction(0x00D8, "if>=go", DataTypePrefixes.None, 1, 0, 12);
            AddInstruction(0x00D9, "if>=go", DataTypePrefixes.None, 1, 0, 13);
            AddInstruction(0x00DA, "if>=go", DataTypePrefixes.None, 1, 0, 14);
            AddInstruction(0x00DB, "if>=go", DataTypePrefixes.None, 1, 0, 15);
            AddInstruction(0xFC7B, "if>=go", DataTypePrefixes.None, 1, 0, 16);
            AddInstruction(0x00CE, "if<=go", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0x00CF, "if<=go", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0x00D0, "if<=go", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0x00D1, "if<=go", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0x00D2, "if<=go", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0x00D3, "if<=go", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0x00D4, "if<=go", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0x00D5, "if<=go", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0x00D6, "if<=go", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0x00D7, "if<=go", DataTypePrefixes.None, 1, 0, 9);
            AddInstruction(0x00D8, "if<=go", DataTypePrefixes.None, 1, 0, 10);
            AddInstruction(0x00D9, "if<=go", DataTypePrefixes.None, 1, 0, 11);
            AddInstruction(0x00DA, "if<=go", DataTypePrefixes.None, 1, 0, 12);
            AddInstruction(0x00DB, "if<=go", DataTypePrefixes.None, 1, 0, 13);
            AddInstruction(0xFC7B, "if<=go", DataTypePrefixes.None, 1, 0, 14);
            AddInstruction(0xFD64, "if<=go", DataTypePrefixes.None, 1, 0, 15);
            AddInstruction(0xFD65, "if<=go", DataTypePrefixes.None, 1, 0, 16);
            AddInstruction(0x00D0, "ifkgo", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0x00D1, "ifkgo", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0x00D2, "ifkgo", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0x00D3, "ifkgo", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0x00D4, "ifkgo", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0x00D5, "ifkgo", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0x00D6, "ifkgo", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0x00D7, "ifkgo", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0x00D8, "ifkgo", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0x00D9, "ifkgo", DataTypePrefixes.None, 1, 0, 9);
            AddInstruction(0x00DA, "ifkgo", DataTypePrefixes.None, 1, 0, 10);
            AddInstruction(0x00DB, "ifkgo", DataTypePrefixes.None, 1, 0, 11);
            AddInstruction(0xFC7B, "ifkgo", DataTypePrefixes.None, 1, 0, 12);
            AddInstruction(0xFD64, "ifkgo", DataTypePrefixes.None, 1, 0, 13);
            AddInstruction(0xFD65, "ifkgo", DataTypePrefixes.None, 1, 0, 14);
            AddInstruction(0xFC84, "ifkgo", DataTypePrefixes.None, 1, 0, 15);
            AddInstruction(0xFCDE, "ifkgo", DataTypePrefixes.None, 1, 0, 16);
            AddInstruction(0x00D2, "if-kgo", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0x00D3, "if-kgo", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0x00D4, "if-kgo", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0x00D5, "if-kgo", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0x00D6, "if-kgo", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0x00D7, "if-kgo", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0x00D8, "if-kgo", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0x00D9, "if-kgo", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0x00DA, "if-kgo", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0x00DB, "if-kgo", DataTypePrefixes.None, 1, 0, 9);
            AddInstruction(0xFC7B, "if-kgo", DataTypePrefixes.None, 1, 0, 10);
            AddInstruction(0xFD64, "if-kgo", DataTypePrefixes.None, 1, 0, 11);
            AddInstruction(0xFD65, "if-kgo", DataTypePrefixes.None, 1, 0, 12);
            AddInstruction(0xFC84, "if-kgo", DataTypePrefixes.None, 1, 0, 13);
            AddInstruction(0xFCDE, "if-kgo", DataTypePrefixes.None, 1, 0, 14);
            AddInstruction(0xFD1E, "if-kgo", DataTypePrefixes.None, 1, 0, 15);
            AddInstruction(0xFCDF, "if-kgo", DataTypePrefixes.None, 1, 0, 16);
            AddInstruction(0x00D4, "if>>go", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0x00D5, "if>>go", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0x00D6, "if>>go", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0x00D7, "if>>go", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0x00D8, "if>>go", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0x00D9, "if>>go", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0x00DA, "if>>go", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0x00DB, "if>>go", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFC7B, "if>>go", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFD64, "if>>go", DataTypePrefixes.None, 1, 0, 9);
            AddInstruction(0xFD65, "if>>go", DataTypePrefixes.None, 1, 0, 10);
            AddInstruction(0xFC84, "if>>go", DataTypePrefixes.None, 1, 0, 11);
            AddInstruction(0xFCDE, "if>>go", DataTypePrefixes.None, 1, 0, 12);
            AddInstruction(0xFD1E, "if>>go", DataTypePrefixes.None, 1, 0, 13);
            AddInstruction(0xFCDF, "if>>go", DataTypePrefixes.None, 1, 0, 14);
            AddInstruction(0xFD1F, "if>>go", DataTypePrefixes.None, 1, 0, 15);
            AddInstruction(0x00BF, "if>>go", DataTypePrefixes.None, 1, 0, 16);
            AddInstruction(0x00D6, "if>>=go", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0x00D7, "if>>=go", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0x00D8, "if>>=go", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0x00D9, "if>>=go", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0x00DA, "if>>=go", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0x00DB, "if>>=go", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFC7B, "if>>=go", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFD64, "if>>=go", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFD65, "if>>=go", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFC84, "if>>=go", DataTypePrefixes.None, 1, 0, 9);
            AddInstruction(0xFCDE, "if>>=go", DataTypePrefixes.None, 1, 0, 10);
            AddInstruction(0xFD1E, "if>>=go", DataTypePrefixes.None, 1, 0, 11);
            AddInstruction(0xFCDF, "if>>=go", DataTypePrefixes.None, 1, 0, 12);
            AddInstruction(0xFD1F, "if>>=go", DataTypePrefixes.None, 1, 0, 13);
            AddInstruction(0x00BF, "if>>=go", DataTypePrefixes.None, 1, 0, 14);
            AddInstruction(0x00E1, "if>>=go", DataTypePrefixes.None, 1, 0, 15);
            AddInstruction(0xFD1C, "if>>=go", DataTypePrefixes.None, 1, 0, 16);
            AddInstruction(0x00D8, "if<<go", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0x00D9, "if<<go", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0x00DA, "if<<go", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0x00DB, "if<<go", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFC7B, "if<<go", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFD64, "if<<go", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFD65, "if<<go", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFC84, "if<<go", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFCDE, "if<<go", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFD1E, "if<<go", DataTypePrefixes.None, 1, 0, 9);
            AddInstruction(0xFCDF, "if<<go", DataTypePrefixes.None, 1, 0, 10);
            AddInstruction(0xFD1F, "if<<go", DataTypePrefixes.None, 1, 0, 11);
            AddInstruction(0x00BF, "if<<go", DataTypePrefixes.None, 1, 0, 12);
            AddInstruction(0x00E1, "if<<go", DataTypePrefixes.None, 1, 0, 13);
            AddInstruction(0xFD1C, "if<<go", DataTypePrefixes.None, 1, 0, 14);
            AddInstruction(0xFD21, "if<<go", DataTypePrefixes.None, 1, 0, 15);
            AddInstruction(0xFD1D, "if<<go", DataTypePrefixes.None, 1, 0, 16);
            AddInstruction(0x00DA, "if<<=go", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0x00DB, "if<<=go", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFC7B, "if<<=go", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFD64, "if<<=go", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFD65, "if<<=go", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFC84, "if<<=go", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFCDE, "if<<=go", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFD1E, "if<<=go", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFCDF, "if<<=go", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFD1F, "if<<=go", DataTypePrefixes.None, 1, 0, 9);
            AddInstruction(0x00BF, "if<<=go", DataTypePrefixes.None, 1, 0, 10);
            AddInstruction(0x00E1, "if<<=go", DataTypePrefixes.None, 1, 0, 11);
            AddInstruction(0xFD1C, "if<<=go", DataTypePrefixes.None, 1, 0, 12);
            AddInstruction(0xFD21, "if<<=go", DataTypePrefixes.None, 1, 0, 13);
            AddInstruction(0xFD1D, "if<<=go", DataTypePrefixes.None, 1, 0, 14);
            AddInstruction(0xFD22, "if<<=go", DataTypePrefixes.None, 1, 0, 15);
            AddInstruction(0xFD23, "if<<=go", DataTypePrefixes.None, 1, 0, 16);
            AddInstruction(0xFC7B, "ifstgo", DataTypePrefixes.None, 2, 0, 0);
            AddInstruction(0xFD64, "ifstgo", DataTypePrefixes.None, 2, 0, 1);
            AddInstruction(0xFD65, "ifstgo", DataTypePrefixes.None, 2, 0, 2);
            AddInstruction(0xFC84, "ifstgo", DataTypePrefixes.None, 2, 0, 3);
            AddInstruction(0xFCDE, "ifstgo", DataTypePrefixes.None, 2, 0, 4);
            AddInstruction(0xFD1E, "ifstgo", DataTypePrefixes.None, 2, 0, 5);
            AddInstruction(0xFCDF, "ifstgo", DataTypePrefixes.None, 2, 0, 6);
            AddInstruction(0xFD1F, "ifstgo", DataTypePrefixes.None, 2, 0, 7);
            AddInstruction(0x00BF, "ifstgo", DataTypePrefixes.None, 2, 0, 8);
            AddInstruction(0x00E1, "ifstgo", DataTypePrefixes.None, 2, 0, 9);
            AddInstruction(0xFD1C, "ifstgo", DataTypePrefixes.None, 2, 0, 10);
            AddInstruction(0xFD21, "ifstgo", DataTypePrefixes.None, 2, 0, 11);
            AddInstruction(0xFD1D, "ifstgo", DataTypePrefixes.None, 2, 0, 12);
            AddInstruction(0xFD22, "ifstgo", DataTypePrefixes.None, 2, 0, 13);
            AddInstruction(0xFD23, "ifstgo", DataTypePrefixes.None, 2, 0, 14);
            AddInstruction(0xFD28, "ifstgo", DataTypePrefixes.None, 2, 0, 15);
            AddInstruction(0xFD24, "ifstgo", DataTypePrefixes.None, 2, 0, 16);
            AddInstruction(0xFD65, "if-stgo", DataTypePrefixes.None, 2, 0, 0);
            AddInstruction(0xFC84, "if-stgo", DataTypePrefixes.None, 2, 0, 1);
            AddInstruction(0xFCDE, "if-stgo", DataTypePrefixes.None, 2, 0, 2);
            AddInstruction(0xFD1E, "if-stgo", DataTypePrefixes.None, 2, 0, 3);
            AddInstruction(0xFCDF, "if-stgo", DataTypePrefixes.None, 2, 0, 4);
            AddInstruction(0xFD1F, "if-stgo", DataTypePrefixes.None, 2, 0, 5);
            AddInstruction(0x00BF, "if-stgo", DataTypePrefixes.None, 2, 0, 6);
            AddInstruction(0x00E1, "if-stgo", DataTypePrefixes.None, 2, 0, 7);
            AddInstruction(0xFD1C, "if-stgo", DataTypePrefixes.None, 2, 0, 8);
            AddInstruction(0xFD21, "if-stgo", DataTypePrefixes.None, 2, 0, 9);
            AddInstruction(0xFD1D, "if-stgo", DataTypePrefixes.None, 2, 0, 10);
            AddInstruction(0xFD22, "if-stgo", DataTypePrefixes.None, 2, 0, 11);
            AddInstruction(0xFD23, "if-stgo", DataTypePrefixes.None, 2, 0, 12);
            AddInstruction(0xFD28, "if-stgo", DataTypePrefixes.None, 2, 0, 13);
            AddInstruction(0xFD24, "if-stgo", DataTypePrefixes.None, 2, 0, 14);
            AddInstruction(0xFD29, "if-stgo", DataTypePrefixes.None, 2, 0, 15);
            AddInstruction(0xFD25, "if-stgo", DataTypePrefixes.None, 2, 0, 16);
            // LOOPI variants ordered by displacement type first, then data type:
            // Variants 0-4: :B displacement (BY, H, W, F, D)
            // Variants 5-9: :H displacement (BY, H, W, F, D)
            AddInstruction(0xFCDE, "loopi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 0);  // BY :B
            AddInstruction(0xFCDF, "loopi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 1);  // H :B
            AddInstruction(0x00BF, "loopi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 2);  // W :B (short-form)
            AddInstruction(0xFD1C, "loopi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 3);  // F :B
            AddInstruction(0xFD1D, "loopi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 4);  // D :B
            AddInstruction(0xFD1E, "loopi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 5);  // BY :H
            AddInstruction(0xFD1F, "loopi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 6);  // H :H
            AddInstruction(0x00E1, "loopi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 7);  // W :H (short-form)
            AddInstruction(0xFD21, "loopi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 8);  // F :H
            AddInstruction(0xFD22, "loopi", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 9);  // D :H
            // Note: LOOPI has 10 variants including short-forms 0x00BF (W:B) and 0x00E1 (W:H)
            // Opcodes 0xFD23 onwards are LOOPD, not LOOPI
            // LOOPD variants ordered by displacement type first, then data type:
            // Variants 0-4: :B displacement (BY, H, W, F, D)
            // Variants 5-9: :H displacement (BY, H, W, F, D)
            AddInstruction(0xFD23, "loopd", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 0);  // BY :B
            AddInstruction(0xFD24, "loopd", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 1);  // H :B
            AddInstruction(0xFD25, "loopd", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 2);  // W :B
            AddInstruction(0xFD26, "loopd", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 3);  // F :B
            AddInstruction(0xFD27, "loopd", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 4);  // D :B
            AddInstruction(0xFD28, "loopd", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 5);  // BY :H
            AddInstruction(0xFD29, "loopd", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 6);  // H :H
            AddInstruction(0xFD2A, "loopd", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 7);  // W :H
            AddInstruction(0xFD2B, "loopd", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 8);  // F :H
            AddInstruction(0xFD2C, "loopd", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 9);  // D :H
            // Note: LOOPD has only 10 extended opcodes (0xFD23-0xFD2C), plus short-form 0x00B5
            // Opcodes 0xFD2D onwards are LOOP, not LOOPD
            AddInstruction(0x00B5, "loopd", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 10);
            // LOOP variants ordered by displacement type first, then data type:
            // Variants 0-4: :B displacement (BY, H, W, F, D)
            // Variants 5-9: :H displacement (BY, H, W, F, D)
            // LOOP has 4 operands (index, step, limit, displacement)
            AddInstruction(0xFD2D, "loop", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 4, 0, 0);  // BY :B
            AddInstruction(0xFD2E, "loop", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 4, 0, 1);  // H :B
            AddInstruction(0xFD2F, "loop", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 4, 0, 2);  // W :B
            AddInstruction(0xFD30, "loop", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 4, 0, 3);  // F :B
            AddInstruction(0xFD31, "loop", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 4, 0, 4);  // D :B
            AddInstruction(0xFD32, "loop", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 4, 0, 5);  // BY :H
            AddInstruction(0xFD33, "loop", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 4, 0, 6);  // H :H
            AddInstruction(0xFD34, "loop", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 4, 0, 7);  // W :H
            AddInstruction(0xFD35, "loop", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 4, 0, 8);  // F :H
            AddInstruction(0xFD36, "loop", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 4, 0, 9);  // D :H
            // Note: LOOP has only 10 variants (0xFD2D-0xFD36), no short-form opcodes
            AddInstruction(0x00B5, "callg", DataTypePrefixes.None, 3, 0, 0);
            AddInstruction(0x00C3, "callg", DataTypePrefixes.None, 3, 0, 1);
            AddInstruction(0x00DC, "callg", DataTypePrefixes.None, 3, 0, 2);
            AddInstruction(0x00DF, "callg", DataTypePrefixes.None, 3, 0, 3);
            AddInstruction(0x009C, "callg", DataTypePrefixes.None, 3, 0, 4);
            AddInstruction(0x00B8, "callg", DataTypePrefixes.None, 3, 0, 5);
            AddInstruction(0x00BA, "callg", DataTypePrefixes.None, 3, 0, 6);
            AddInstruction(0x00DD, "callg", DataTypePrefixes.None, 3, 0, 7);
            AddInstruction(0x00DE, "callg", DataTypePrefixes.None, 3, 0, 8);
            AddInstruction(0x00C3, "call", DataTypePrefixes.None, 3, 0, 0);
            AddInstruction(0x00DC, "call", DataTypePrefixes.None, 3, 0, 1);
            AddInstruction(0x00DF, "call", DataTypePrefixes.None, 3, 0, 2);
            AddInstruction(0x009C, "call", DataTypePrefixes.None, 3, 0, 3);
            AddInstruction(0x00B8, "call", DataTypePrefixes.None, 3, 0, 4);
            AddInstruction(0x00BA, "call", DataTypePrefixes.None, 3, 0, 5);
            AddInstruction(0x00DD, "call", DataTypePrefixes.None, 3, 0, 6);
            AddInstruction(0x00DE, "call", DataTypePrefixes.None, 3, 0, 7);
            AddInstruction(0x00BC, "call", DataTypePrefixes.None, 3, 0, 8);
            AddInstruction(0x00DC, "init", DataTypePrefixes.None, 3, 0, 0);
            AddInstruction(0x00DF, "init", DataTypePrefixes.None, 3, 0, 1);
            AddInstruction(0x009C, "init", DataTypePrefixes.None, 3, 0, 2);
            AddInstruction(0x00B8, "init", DataTypePrefixes.None, 3, 0, 3);
            AddInstruction(0x00BA, "init", DataTypePrefixes.None, 3, 0, 4);
            AddInstruction(0x00DD, "init", DataTypePrefixes.None, 3, 0, 5);
            AddInstruction(0x00DE, "init", DataTypePrefixes.None, 3, 0, 6);
            AddInstruction(0x00BC, "init", DataTypePrefixes.None, 3, 0, 7);
            AddInstruction(0x00BD, "init", DataTypePrefixes.None, 3, 0, 8);
            AddInstruction(0x00DF, "entm", DataTypePrefixes.None, 3, 0, 0);
            AddInstruction(0x009C, "entm", DataTypePrefixes.None, 3, 0, 1);
            AddInstruction(0x00B8, "entm", DataTypePrefixes.None, 3, 0, 2);
            AddInstruction(0x00BA, "entm", DataTypePrefixes.None, 3, 0, 3);
            AddInstruction(0x00DD, "entm", DataTypePrefixes.None, 3, 0, 4);
            AddInstruction(0x00DE, "entm", DataTypePrefixes.None, 3, 0, 5);
            AddInstruction(0x00BC, "entm", DataTypePrefixes.None, 3, 0, 6);
            AddInstruction(0x00BD, "entm", DataTypePrefixes.None, 3, 0, 7);
            AddInstruction(0x0080, "entm", DataTypePrefixes.None, 3, 0, 8);
            AddInstruction(0x009C, "entd", DataTypePrefixes.None, 0, 0, 0);
            AddInstruction(0x00B8, "entd", DataTypePrefixes.None, 0, 0, 1);
            AddInstruction(0x00BA, "entd", DataTypePrefixes.None, 0, 0, 2);
            AddInstruction(0x00DD, "entd", DataTypePrefixes.None, 0, 0, 3);
            AddInstruction(0x00DE, "entd", DataTypePrefixes.None, 0, 0, 4);
            AddInstruction(0x00BC, "entd", DataTypePrefixes.None, 0, 0, 5);
            AddInstruction(0x00BD, "entd", DataTypePrefixes.None, 0, 0, 6);
            AddInstruction(0x0080, "entd", DataTypePrefixes.None, 0, 0, 7);
            AddInstruction(0x0081, "entd", DataTypePrefixes.None, 0, 0, 8);
            AddInstruction(0x00B8, "ents", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0x00BA, "ents", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0x00DD, "ents", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0x00DE, "ents", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0x00BC, "ents", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0x00BD, "ents", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0x0080, "ents", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0x0081, "ents", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0x0082, "ents", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0x00BA, "entsn", DataTypePrefixes.None, 2, 0, 0);
            AddInstruction(0x00DD, "entsn", DataTypePrefixes.None, 2, 0, 1);
            AddInstruction(0x00DE, "entsn", DataTypePrefixes.None, 2, 0, 2);
            AddInstruction(0x00BC, "entsn", DataTypePrefixes.None, 2, 0, 3);
            AddInstruction(0x00BD, "entsn", DataTypePrefixes.None, 2, 0, 4);
            AddInstruction(0x0080, "entsn", DataTypePrefixes.None, 2, 0, 5);
            AddInstruction(0x0081, "entsn", DataTypePrefixes.None, 2, 0, 6);
            AddInstruction(0x0082, "entsn", DataTypePrefixes.None, 2, 0, 7);
            AddInstruction(0x0083, "entsn", DataTypePrefixes.None, 2, 0, 8);
            AddInstruction(0x00DD, "entf", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0x00DE, "entf", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0x00BC, "entf", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0x00BD, "entf", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0x0080, "entf", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0x0081, "entf", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0x0082, "entf", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0x0083, "entf", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0x009D, "entf", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0x00DE, "entfn", DataTypePrefixes.None, 2, 0, 0);
            AddInstruction(0x00BC, "entfn", DataTypePrefixes.None, 2, 0, 1);
            AddInstruction(0x00BD, "entfn", DataTypePrefixes.None, 2, 0, 2);
            AddInstruction(0x0080, "entfn", DataTypePrefixes.None, 2, 0, 3);
            AddInstruction(0x0081, "entfn", DataTypePrefixes.None, 2, 0, 4);
            AddInstruction(0x0082, "entfn", DataTypePrefixes.None, 2, 0, 5);
            AddInstruction(0x0083, "entfn", DataTypePrefixes.None, 2, 0, 6);
            AddInstruction(0x009D, "entfn", DataTypePrefixes.None, 2, 0, 7);
            AddInstruction(0xFE1C, "entfn", DataTypePrefixes.None, 2, 0, 8);
            AddInstruction(0x00BC, "entt", DataTypePrefixes.None, 2, 0, 0);
            AddInstruction(0x00BD, "entt", DataTypePrefixes.None, 2, 0, 1);
            AddInstruction(0x0080, "entt", DataTypePrefixes.None, 2, 0, 2);
            AddInstruction(0x0081, "entt", DataTypePrefixes.None, 2, 0, 3);
            AddInstruction(0x0082, "entt", DataTypePrefixes.None, 2, 0, 4);
            AddInstruction(0x0083, "entt", DataTypePrefixes.None, 2, 0, 5);
            AddInstruction(0x009D, "entt", DataTypePrefixes.None, 2, 0, 6);
            AddInstruction(0xFE1C, "entt", DataTypePrefixes.None, 2, 0, 7);
            AddInstruction(0xFE1D, "entt", DataTypePrefixes.None, 2, 0, 8);
            AddInstruction(0x00BD, "entb", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0x0080, "entb", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0x0081, "entb", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0x0082, "entb", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0x0083, "entb", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0x009D, "entb", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFE1C, "entb", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFE1D, "entb", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFD66, "entb", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0x0080, "ret", DataTypePrefixes.None, 0, 0, 0);
            AddInstruction(0x0081, "retk", DataTypePrefixes.None, 0, 0, 0);
            AddInstruction(0x0082, "retd", DataTypePrefixes.None, 0, 0, 0);
            AddInstruction(0x0083, "rett", DataTypePrefixes.None, 0, 0, 0);
            AddInstruction(0x009D, "ifkret", DataTypePrefixes.None, 0, 0, 0);
            AddInstruction(0xFE1C, "ifkret", DataTypePrefixes.None, 0, 0, 1);
            AddInstruction(0xFE1D, "ifkret", DataTypePrefixes.None, 0, 0, 2);
            AddInstruction(0xFD66, "ifkret", DataTypePrefixes.None, 0, 0, 3);
            AddInstruction(0xFD67, "ifkret", DataTypePrefixes.None, 0, 0, 4);
            AddInstruction(0xFD68, "ifkret", DataTypePrefixes.None, 0, 0, 5);
            AddInstruction(0xFD69, "ifkret", DataTypePrefixes.None, 0, 0, 6);
            AddInstruction(0xFD6A, "ifkret", DataTypePrefixes.None, 0, 0, 7);
            AddInstruction(0xFD6B, "ifkret", DataTypePrefixes.None, 0, 0, 8);
            AddInstruction(0xFE1C, "retb", DataTypePrefixes.None, 0, 0, 0);
            AddInstruction(0xFE1D, "retb", DataTypePrefixes.None, 0, 0, 1);
            AddInstruction(0xFD66, "retb", DataTypePrefixes.None, 0, 0, 2);
            AddInstruction(0xFD67, "retb", DataTypePrefixes.None, 0, 0, 3);
            AddInstruction(0xFD68, "retb", DataTypePrefixes.None, 0, 0, 4);
            AddInstruction(0xFD69, "retb", DataTypePrefixes.None, 0, 0, 5);
            AddInstruction(0xFD6A, "retb", DataTypePrefixes.None, 0, 0, 6);
            AddInstruction(0xFD6B, "retb", DataTypePrefixes.None, 0, 0, 7);
            AddInstruction(0xFD72, "retb", DataTypePrefixes.None, 0, 0, 8);
            AddInstruction(0xFE1D, "retbk", DataTypePrefixes.None, 0, 0, 0);
            AddInstruction(0xFD66, "retbk", DataTypePrefixes.None, 0, 0, 1);
            AddInstruction(0xFD67, "retbk", DataTypePrefixes.None, 0, 0, 2);
            AddInstruction(0xFD68, "retbk", DataTypePrefixes.None, 0, 0, 3);
            AddInstruction(0xFD69, "retbk", DataTypePrefixes.None, 0, 0, 4);
            AddInstruction(0xFD6A, "retbk", DataTypePrefixes.None, 0, 0, 5);
            AddInstruction(0xFD6B, "retbk", DataTypePrefixes.None, 0, 0, 6);
            AddInstruction(0xFD72, "retbk", DataTypePrefixes.None, 0, 0, 7);
            AddInstruction(0xFD73, "retbk", DataTypePrefixes.None, 0, 0, 8);
            AddInstruction(0xFD66, "smove", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 0);
            AddInstruction(0xFD67, "smove", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 1);
            AddInstruction(0xFD68, "smove", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 2);
            AddInstruction(0xFD69, "smove", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 3);
            AddInstruction(0xFD6A, "smove", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 4);
            AddInstruction(0xFD6B, "smove", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 5);
            AddInstruction(0xFD72, "smove", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 6);
            AddInstruction(0xFD73, "smove", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 7);
            AddInstruction(0xFD74, "smove", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 8);
            AddInstruction(0xFD75, "smove", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 9);
            AddInstruction(0xFD76, "smove", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 10);
            AddInstruction(0xFD77, "smove", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 11);
            AddInstruction(0xFD78, "smove", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 12);
            AddInstruction(0xFD79, "smove", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 13);
            AddInstruction(0xFD72, "smvwh", DataTypePrefixes.BY, 4, 0, 0);
            AddInstruction(0xFD73, "smvwh", DataTypePrefixes.BY, 4, 0, 1);
            AddInstruction(0xFD74, "smvwh", DataTypePrefixes.BY, 4, 0, 2);
            AddInstruction(0xFD75, "smvwh", DataTypePrefixes.BY, 4, 0, 3);
            AddInstruction(0xFD76, "smvwh", DataTypePrefixes.BY, 4, 0, 4);
            AddInstruction(0xFD77, "smvwh", DataTypePrefixes.BY, 4, 0, 5);
            AddInstruction(0xFD78, "smvwh", DataTypePrefixes.BY, 4, 0, 6);
            AddInstruction(0xFD79, "smvwh", DataTypePrefixes.BY, 4, 0, 7);
            AddInstruction(0xFD7A, "smvwh", DataTypePrefixes.BY, 4, 0, 8);
            AddInstruction(0xFD73, "smvun", DataTypePrefixes.BY, 4, 0, 0);
            AddInstruction(0xFD74, "smvun", DataTypePrefixes.BY, 4, 0, 1);
            AddInstruction(0xFD75, "smvun", DataTypePrefixes.BY, 4, 0, 2);
            AddInstruction(0xFD76, "smvun", DataTypePrefixes.BY, 4, 0, 3);
            AddInstruction(0xFD77, "smvun", DataTypePrefixes.BY, 4, 0, 4);
            AddInstruction(0xFD78, "smvun", DataTypePrefixes.BY, 4, 0, 5);
            AddInstruction(0xFD79, "smvun", DataTypePrefixes.BY, 4, 0, 6);
            AddInstruction(0xFD7A, "smvun", DataTypePrefixes.BY, 4, 0, 7);
            AddInstruction(0xFD7B, "smvun", DataTypePrefixes.BY, 4, 0, 8);
            AddInstruction(0xFD74, "smvtr", DataTypePrefixes.BY, 3, 0, 0);
            AddInstruction(0xFD75, "smvtr", DataTypePrefixes.BY, 3, 0, 1);
            AddInstruction(0xFD76, "smvtr", DataTypePrefixes.BY, 3, 0, 2);
            AddInstruction(0xFD77, "smvtr", DataTypePrefixes.BY, 3, 0, 3);
            AddInstruction(0xFD78, "smvtr", DataTypePrefixes.BY, 3, 0, 4);
            AddInstruction(0xFD79, "smvtr", DataTypePrefixes.BY, 3, 0, 5);
            AddInstruction(0xFD7A, "smvtr", DataTypePrefixes.BY, 3, 0, 6);
            AddInstruction(0xFD7B, "smvtr", DataTypePrefixes.BY, 3, 0, 7);
            AddInstruction(0xFD7C, "smvtr", DataTypePrefixes.BY, 3, 0, 8);
            AddInstruction(0xFD75, "smvtu", DataTypePrefixes.BY, 3, 0, 0);
            AddInstruction(0xFD76, "smvtu", DataTypePrefixes.BY, 3, 0, 1);
            AddInstruction(0xFD77, "smvtu", DataTypePrefixes.BY, 3, 0, 2);
            AddInstruction(0xFD78, "smvtu", DataTypePrefixes.BY, 3, 0, 3);
            AddInstruction(0xFD79, "smvtu", DataTypePrefixes.BY, 3, 0, 4);
            AddInstruction(0xFD7A, "smvtu", DataTypePrefixes.BY, 3, 0, 5);
            AddInstruction(0xFD7B, "smvtu", DataTypePrefixes.BY, 3, 0, 6);
            AddInstruction(0xFD7C, "smvtu", DataTypePrefixes.BY, 3, 0, 7);
            AddInstruction(0xFD80, "smvtu", DataTypePrefixes.BY, 3, 0, 8);
            AddInstruction(0xFD76, "smovn", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 0);
            AddInstruction(0xFD77, "smovn", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 1);
            AddInstruction(0xFD78, "smovn", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 2);
            AddInstruction(0xFD79, "smovn", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 3);
            AddInstruction(0xFD7A, "smovn", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 4);
            AddInstruction(0xFD7B, "smovn", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 5);
            AddInstruction(0xFD7C, "smovn", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 6);
            AddInstruction(0xFD80, "smovn", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 7);
            AddInstruction(0xFD84, "smovn", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 8);
            AddInstruction(0xFD88, "smovn", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 9);
            AddInstruction(0xFD8C, "smovn", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 10);
            AddInstruction(0xFD90, "smovn", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 11);
            AddInstruction(0xFD94, "smovn", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 12);
            AddInstruction(0xFD98, "smovn", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 13);
            AddInstruction(0xFD7C, "sfill", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFD80, "sfill", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFD84, "sfill", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0xFD88, "sfill", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0xFD8C, "sfill", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0xFD90, "sfill", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0xFD94, "sfill", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0xFD98, "sfill", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0xFD9C, "sfill", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0xFDA0, "sfill", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0xFDA4, "sfill", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 10);
            AddInstruction(0xFDA8, "sfill", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 11);
            AddInstruction(0xFDAC, "sfill", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 12);
            AddInstruction(0xFDAD, "sfill", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 13);
            AddInstruction(0xFD94, "sfilln", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 0);
            AddInstruction(0xFD98, "sfilln", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 1);
            AddInstruction(0xFD9C, "sfilln", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 2);
            AddInstruction(0xFDA0, "sfilln", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 3);
            AddInstruction(0xFDA4, "sfilln", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 4);
            AddInstruction(0xFDA8, "sfilln", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 5);
            AddInstruction(0xFDAC, "sfilln", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 6);
            AddInstruction(0xFDAD, "sfilln", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 7);
            AddInstruction(0xFDBE, "sfilln", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 8);
            AddInstruction(0xFDBF, "sfilln", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 9);
            AddInstruction(0xFDAE, "sfilln", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 10);
            AddInstruction(0xFDAF, "sfilln", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 11);
            AddInstruction(0xFDB0, "sfilln", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 12);
            AddInstruction(0xFDB1, "sfilln", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 2, 0, 13);
            AddInstruction(0xFDAC, "scomp", DataTypePrefixes.BY, 2, 0, 0);
            AddInstruction(0xFDAD, "scomp", DataTypePrefixes.BY, 2, 0, 1);
            AddInstruction(0xFDBE, "scomp", DataTypePrefixes.BY, 2, 0, 2);
            AddInstruction(0xFDBF, "scomp", DataTypePrefixes.BY, 2, 0, 3);
            AddInstruction(0xFDAE, "scomp", DataTypePrefixes.BY, 2, 0, 4);
            AddInstruction(0xFDAF, "scomp", DataTypePrefixes.BY, 2, 0, 5);
            AddInstruction(0xFDB0, "scomp", DataTypePrefixes.BY, 2, 0, 6);
            AddInstruction(0xFDB1, "scomp", DataTypePrefixes.BY, 2, 0, 7);
            AddInstruction(0xFDB2, "scomp", DataTypePrefixes.BY, 2, 0, 8);
            AddInstruction(0xFDAD, "scotr", DataTypePrefixes.BY, 3, 0, 0);
            AddInstruction(0xFDBE, "scotr", DataTypePrefixes.BY, 3, 0, 1);
            AddInstruction(0xFDBF, "scotr", DataTypePrefixes.BY, 3, 0, 2);
            AddInstruction(0xFDAE, "scotr", DataTypePrefixes.BY, 3, 0, 3);
            AddInstruction(0xFDAF, "scotr", DataTypePrefixes.BY, 3, 0, 4);
            AddInstruction(0xFDB0, "scotr", DataTypePrefixes.BY, 3, 0, 5);
            AddInstruction(0xFDB1, "scotr", DataTypePrefixes.BY, 3, 0, 6);
            AddInstruction(0xFDB2, "scotr", DataTypePrefixes.BY, 3, 0, 7);
            AddInstruction(0xFDB3, "scotr", DataTypePrefixes.BY, 3, 0, 8);
            AddInstruction(0xFDBE, "scopa", DataTypePrefixes.BY, 3, 0, 0);
            AddInstruction(0xFDBF, "scopa", DataTypePrefixes.BY, 3, 0, 1);
            AddInstruction(0xFDAE, "scopa", DataTypePrefixes.BY, 3, 0, 2);
            AddInstruction(0xFDAF, "scopa", DataTypePrefixes.BY, 3, 0, 3);
            AddInstruction(0xFDB0, "scopa", DataTypePrefixes.BY, 3, 0, 4);
            AddInstruction(0xFDB1, "scopa", DataTypePrefixes.BY, 3, 0, 5);
            AddInstruction(0xFDB2, "scopa", DataTypePrefixes.BY, 3, 0, 6);
            AddInstruction(0xFDB3, "scopa", DataTypePrefixes.BY, 3, 0, 7);
            AddInstruction(0xFDB4, "scopa", DataTypePrefixes.BY, 3, 0, 8);
            AddInstruction(0xFDBF, "scopt", DataTypePrefixes.BY, 4, 0, 0);
            AddInstruction(0xFDAE, "scopt", DataTypePrefixes.BY, 4, 0, 1);
            AddInstruction(0xFDAF, "scopt", DataTypePrefixes.BY, 4, 0, 2);
            AddInstruction(0xFDB0, "scopt", DataTypePrefixes.BY, 4, 0, 3);
            AddInstruction(0xFDB1, "scopt", DataTypePrefixes.BY, 4, 0, 4);
            AddInstruction(0xFDB2, "scopt", DataTypePrefixes.BY, 4, 0, 5);
            AddInstruction(0xFDB3, "scopt", DataTypePrefixes.BY, 4, 0, 6);
            AddInstruction(0xFDB4, "scopt", DataTypePrefixes.BY, 4, 0, 7);
            AddInstruction(0xFDB5, "scopt", DataTypePrefixes.BY, 4, 0, 8);
            AddInstruction(0xFDAE, "sskip", DataTypePrefixes.BY, 2, 0, 0);
            AddInstruction(0xFDAF, "sskip", DataTypePrefixes.BY, 2, 0, 1);
            AddInstruction(0xFDB0, "sskip", DataTypePrefixes.BY, 2, 0, 2);
            AddInstruction(0xFDB1, "sskip", DataTypePrefixes.BY, 2, 0, 3);
            AddInstruction(0xFDB2, "sskip", DataTypePrefixes.BY, 2, 0, 4);
            AddInstruction(0xFDB3, "sskip", DataTypePrefixes.BY, 2, 0, 5);
            AddInstruction(0xFDB4, "sskip", DataTypePrefixes.BY, 2, 0, 6);
            AddInstruction(0xFDB5, "sskip", DataTypePrefixes.BY, 2, 0, 7);
            AddInstruction(0xFD20, "sskip", DataTypePrefixes.BY, 2, 0, 8);
            AddInstruction(0xFDAF, "sloca", DataTypePrefixes.BI | DataTypePrefixes.BY, 2, 0, 0);
            AddInstruction(0xFDB0, "sloca", DataTypePrefixes.BI | DataTypePrefixes.BY, 2, 0, 1);
            AddInstruction(0xFDB1, "sloca", DataTypePrefixes.BI | DataTypePrefixes.BY, 2, 0, 2);
            AddInstruction(0xFDB2, "sloca", DataTypePrefixes.BI | DataTypePrefixes.BY, 2, 0, 3);
            AddInstruction(0xFDB3, "sloca", DataTypePrefixes.BI | DataTypePrefixes.BY, 2, 0, 4);
            AddInstruction(0xFDB4, "sloca", DataTypePrefixes.BI | DataTypePrefixes.BY, 2, 0, 5);
            AddInstruction(0xFDB5, "sloca", DataTypePrefixes.BI | DataTypePrefixes.BY, 2, 0, 6);
            AddInstruction(0xFD20, "sloca", DataTypePrefixes.BI | DataTypePrefixes.BY, 2, 0, 7);
            AddInstruction(0xFE78, "sloca", DataTypePrefixes.BI | DataTypePrefixes.BY, 2, 0, 8);
            AddInstruction(0xFE79, "sloca", DataTypePrefixes.BI | DataTypePrefixes.BY, 2, 0, 9);
            AddInstruction(0xFDB1, "sscan", DataTypePrefixes.BY, 3, 0, 0);
            AddInstruction(0xFDB2, "sscan", DataTypePrefixes.BY, 3, 0, 1);
            AddInstruction(0xFDB3, "sscan", DataTypePrefixes.BY, 3, 0, 2);
            AddInstruction(0xFDB4, "sscan", DataTypePrefixes.BY, 3, 0, 3);
            AddInstruction(0xFDB5, "sscan", DataTypePrefixes.BY, 3, 0, 4);
            AddInstruction(0xFD20, "sscan", DataTypePrefixes.BY, 3, 0, 5);
            AddInstruction(0xFE78, "sscan", DataTypePrefixes.BY, 3, 0, 6);
            AddInstruction(0xFE79, "sscan", DataTypePrefixes.BY, 3, 0, 7);
            AddInstruction(0xFE7A, "sscan", DataTypePrefixes.BY, 3, 0, 8);
            AddInstruction(0xFDB2, "sspan", DataTypePrefixes.BY, 3, 0, 0);
            AddInstruction(0xFDB3, "sspan", DataTypePrefixes.BY, 3, 0, 1);
            AddInstruction(0xFDB4, "sspan", DataTypePrefixes.BY, 3, 0, 2);
            AddInstruction(0xFDB5, "sspan", DataTypePrefixes.BY, 3, 0, 3);
            AddInstruction(0xFD20, "sspan", DataTypePrefixes.BY, 3, 0, 4);
            AddInstruction(0xFE78, "sspan", DataTypePrefixes.BY, 3, 0, 5);
            AddInstruction(0xFE79, "sspan", DataTypePrefixes.BY, 3, 0, 6);
            AddInstruction(0xFE7A, "sspan", DataTypePrefixes.BY, 3, 0, 7);
            AddInstruction(0xFE7B, "sspan", DataTypePrefixes.BY, 3, 0, 8);
            AddInstruction(0xFDB3, "smatch", DataTypePrefixes.BY, 2, 0, 0);
            AddInstruction(0xFDB4, "smatch", DataTypePrefixes.BY, 2, 0, 1);
            AddInstruction(0xFDB5, "smatch", DataTypePrefixes.BY, 2, 0, 2);
            AddInstruction(0xFD20, "smatch", DataTypePrefixes.BY, 2, 0, 3);
            AddInstruction(0xFE78, "smatch", DataTypePrefixes.BY, 2, 0, 4);
            AddInstruction(0xFE79, "smatch", DataTypePrefixes.BY, 2, 0, 5);
            AddInstruction(0xFE7A, "smatch", DataTypePrefixes.BY, 2, 0, 6);
            AddInstruction(0xFE7B, "smatch", DataTypePrefixes.BY, 2, 0, 7);
            AddInstruction(0xFD49, "smatch", DataTypePrefixes.BY, 2, 0, 8);
            AddInstruction(0xFDB4, "sspar", DataTypePrefixes.BY, 2, 0, 0);
            AddInstruction(0xFDB5, "sspar", DataTypePrefixes.BY, 2, 0, 1);
            AddInstruction(0xFD20, "sspar", DataTypePrefixes.BY, 2, 0, 2);
            AddInstruction(0xFE78, "sspar", DataTypePrefixes.BY, 2, 0, 3);
            AddInstruction(0xFE79, "sspar", DataTypePrefixes.BY, 2, 0, 4);
            AddInstruction(0xFE7A, "sspar", DataTypePrefixes.BY, 2, 0, 5);
            AddInstruction(0xFE7B, "sspar", DataTypePrefixes.BY, 2, 0, 6);
            AddInstruction(0xFD49, "sspar", DataTypePrefixes.BY, 2, 0, 7);
            AddInstruction(0xFD4E, "sspar", DataTypePrefixes.BY, 2, 0, 8);
            AddInstruction(0xFDB5, "schpar", DataTypePrefixes.BY, 2, 0, 0);
            AddInstruction(0xFD20, "schpar", DataTypePrefixes.BY, 2, 0, 1);
            AddInstruction(0xFE78, "schpar", DataTypePrefixes.BY, 2, 0, 2);
            AddInstruction(0xFE79, "schpar", DataTypePrefixes.BY, 2, 0, 3);
            AddInstruction(0xFE7A, "schpar", DataTypePrefixes.BY, 2, 0, 4);
            AddInstruction(0xFE7B, "schpar", DataTypePrefixes.BY, 2, 0, 5);
            AddInstruction(0xFD49, "schpar", DataTypePrefixes.BY, 2, 0, 6);
            AddInstruction(0xFD4E, "schpar", DataTypePrefixes.BY, 2, 0, 7);
            AddInstruction(0xFD53, "schpar", DataTypePrefixes.BY, 2, 0, 8);
            AddInstruction(0xFD20, "bmove", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 0);
            AddInstruction(0xFE78, "bmove", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 1);
            AddInstruction(0xFE79, "bmove", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 2);
            AddInstruction(0xFE7A, "bmove", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 3);
            AddInstruction(0xFE7B, "bmove", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 4);
            AddInstruction(0xFD49, "bmove", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 5);
            AddInstruction(0xFD4E, "bmove", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 6);
            AddInstruction(0xFD53, "bmove", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 7);
            AddInstruction(0xFD58, "bmove", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 8);
            AddInstruction(0xFD5D, "bmove", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 9);
            AddInstruction(0xFD44, "bmove", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 10);
            AddInstruction(0xFD4F, "bmove", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 11);
            AddInstruction(0xFD54, "bmove", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 3, 0, 12);
            AddInstruction(0xFD49, "biconv", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 0);
            AddInstruction(0xFD4E, "biconv", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 1);
            AddInstruction(0xFD53, "biconv", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 2);
            AddInstruction(0xFD58, "biconv", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 3);
            AddInstruction(0xFD5D, "biconv", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 4);
            AddInstruction(0xFD44, "biconv", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 5);
            AddInstruction(0xFD4F, "biconv", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 6);
            AddInstruction(0xFD54, "biconv", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 7);
            AddInstruction(0xFD59, "biconv", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 8);
            AddInstruction(0xFD5E, "biconv", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 9);
            AddInstruction(0xFD45, "biconv", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 10);
            AddInstruction(0xFD4A, "biconv", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 11);
            AddInstruction(0xFD55, "biconv", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 12);
            AddInstruction(0xFD44, "byconv", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 0);
            AddInstruction(0xFD4F, "byconv", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 1);
            AddInstruction(0xFD54, "byconv", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 2);
            AddInstruction(0xFD59, "byconv", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 3);
            AddInstruction(0xFD5E, "byconv", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 4);
            AddInstruction(0xFD45, "byconv", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 5);
            AddInstruction(0xFD4A, "byconv", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 6);
            AddInstruction(0xFD55, "byconv", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 7);
            AddInstruction(0xFD5A, "byconv", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 8);
            AddInstruction(0xFD5F, "byconv", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 9);
            AddInstruction(0xFD46, "byconv", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 10);
            AddInstruction(0xFD4B, "byconv", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 11);
            AddInstruction(0xFD50, "byconv", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 12);
            AddInstruction(0xFD45, "hconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 0);
            AddInstruction(0xFD4A, "hconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 1);
            AddInstruction(0xFD55, "hconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 2);
            AddInstruction(0xFD5A, "hconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 3);
            AddInstruction(0xFD5F, "hconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 4);
            AddInstruction(0xFD46, "hconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 5);
            AddInstruction(0xFD4B, "hconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 6);
            AddInstruction(0xFD50, "hconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 7);
            AddInstruction(0xFD5B, "hconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 8);
            AddInstruction(0xFD60, "hconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 9);
            AddInstruction(0xFD47, "hconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 10);
            AddInstruction(0xFD4C, "hconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 11);
            AddInstruction(0xFD51, "hconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 12);
            AddInstruction(0xFD46, "wconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 0);
            AddInstruction(0xFD4B, "wconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 1);
            AddInstruction(0xFD50, "wconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 2);
            AddInstruction(0xFD5B, "wconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 3);
            AddInstruction(0xFD60, "wconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 4);
            AddInstruction(0xFD47, "wconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 5);
            AddInstruction(0xFD4C, "wconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 6);
            AddInstruction(0xFD51, "wconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 7);
            AddInstruction(0xFD56, "wconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 8);
            AddInstruction(0xFD61, "wconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 9);
            AddInstruction(0xFD48, "wconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 10);
            AddInstruction(0xFD4D, "wconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 11);
            AddInstruction(0xFD52, "wconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 12);
            AddInstruction(0xFD47, "fconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.D, 2, 0, 0);
            AddInstruction(0xFD4C, "fconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.D, 2, 0, 1);
            AddInstruction(0xFD51, "fconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.D, 2, 0, 2);
            AddInstruction(0xFD56, "fconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.D, 2, 0, 3);
            AddInstruction(0xFD61, "fconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.D, 2, 0, 4);
            AddInstruction(0xFD48, "fconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.D, 2, 0, 5);
            AddInstruction(0xFD4D, "fconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.D, 2, 0, 6);
            AddInstruction(0xFD52, "fconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.D, 2, 0, 7);
            AddInstruction(0xFD57, "fconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.D, 2, 0, 8);
            AddInstruction(0xFD5C, "fconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.D, 2, 0, 9);
            AddInstruction(0xFE70, "fconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.D, 2, 0, 10);
            AddInstruction(0xFE71, "fconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.D, 2, 0, 11);
            AddInstruction(0xFE72, "fconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.D, 2, 0, 12);
            AddInstruction(0xFD48, "dconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F, 2, 0, 0);
            AddInstruction(0xFD4D, "dconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F, 2, 0, 1);
            AddInstruction(0xFD52, "dconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F, 2, 0, 2);
            AddInstruction(0xFD57, "dconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F, 2, 0, 3);
            AddInstruction(0xFD5C, "dconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F, 2, 0, 4);
            AddInstruction(0xFE70, "dconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F, 2, 0, 5);
            AddInstruction(0xFE71, "dconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F, 2, 0, 6);
            AddInstruction(0xFE72, "dconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F, 2, 0, 7);
            AddInstruction(0xFE73, "dconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F, 2, 0, 8);
            AddInstruction(0xFE74, "dconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F, 2, 0, 9);
            AddInstruction(0xFE75, "dconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F, 2, 0, 10);
            AddInstruction(0xFE83, "dconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F, 2, 0, 11);
            AddInstruction(0xFE84, "dconv", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F, 2, 0, 12);
            AddInstruction(0xFE70, "byconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 0);
            AddInstruction(0xFE71, "byconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 1);
            AddInstruction(0xFE72, "byconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 2);
            AddInstruction(0xFE73, "byconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 3);
            AddInstruction(0xFE74, "byconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 4);
            AddInstruction(0xFE75, "byconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 5);
            AddInstruction(0xFE83, "byconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 6);
            AddInstruction(0xFE84, "byconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 7);
            AddInstruction(0xFE20, "byconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 8);
            AddInstruction(0xFE24, "byconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 9);
            AddInstruction(0xFE72, "hconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 0);
            AddInstruction(0xFE73, "hconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 1);
            AddInstruction(0xFE74, "hconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 2);
            AddInstruction(0xFE75, "hconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 3);
            AddInstruction(0xFE83, "hconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 4);
            AddInstruction(0xFE84, "hconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 5);
            AddInstruction(0xFE20, "hconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 6);
            AddInstruction(0xFE24, "hconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 7);
            AddInstruction(0xFE28, "hconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 8);
            AddInstruction(0xFD3C, "hconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 9);
            AddInstruction(0xFE74, "wconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 0);
            AddInstruction(0xFE75, "wconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 1);
            AddInstruction(0xFE83, "wconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 2);
            AddInstruction(0xFE84, "wconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 3);
            AddInstruction(0xFE20, "wconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 4);
            AddInstruction(0xFE24, "wconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 5);
            AddInstruction(0xFE28, "wconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 6);
            AddInstruction(0xFD3C, "wconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 7);
            AddInstruction(0xFD3C, "wconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 8);
            AddInstruction(0xFE2C, "wconr", DataTypePrefixes.F | DataTypePrefixes.D, 2, 0, 9);
            AddInstruction(0xFE83, "fconr", DataTypePrefixes.W | DataTypePrefixes.D, 2, 0, 0);
            AddInstruction(0xFE84, "fconr", DataTypePrefixes.W | DataTypePrefixes.D, 2, 0, 1);
            AddInstruction(0xFE20, "fconr", DataTypePrefixes.W | DataTypePrefixes.D, 2, 0, 2);
            AddInstruction(0xFE24, "fconr", DataTypePrefixes.W | DataTypePrefixes.D, 2, 0, 3);
            AddInstruction(0xFE28, "fconr", DataTypePrefixes.W | DataTypePrefixes.D, 2, 0, 4);
            AddInstruction(0xFD3C, "fconr", DataTypePrefixes.W | DataTypePrefixes.D, 2, 0, 5);
            AddInstruction(0xFD3C, "fconr", DataTypePrefixes.W | DataTypePrefixes.D, 2, 0, 6);
            AddInstruction(0xFE2C, "fconr", DataTypePrefixes.W | DataTypePrefixes.D, 2, 0, 7);
            AddInstruction(0xFC55, "fconr", DataTypePrefixes.W | DataTypePrefixes.D, 2, 0, 8);
            AddInstruction(0xFC5A, "fconr", DataTypePrefixes.W | DataTypePrefixes.D, 2, 0, 9);
            AddInstruction(0xFE20, "laddr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFE24, "laddr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFE28, "laddr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0xFD3C, "laddr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0xFD3C, "laddr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0xFE2C, "laddr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0xFC55, "laddr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0xFC5A, "laddr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0xFCB1, "laddr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0x00BE, "laddr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0x00BE, "laddr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 10);
            AddInstruction(0xFCB2, "laddr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 11);
            AddInstruction(0xFCB3, "laddr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 12);
            AddInstruction(0xFCBC, "laddr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D | DataTypePrefixes.R_N, 1, 0, 13);
            AddInstruction(0xFC55, "rladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 0);
            AddInstruction(0xFC5A, "rladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 1);
            AddInstruction(0xFCB1, "rladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 2);
            AddInstruction(0x00BE, "rladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 3);
            AddInstruction(0x00BE, "rladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 4);
            AddInstruction(0xFCB2, "rladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 5);
            AddInstruction(0xFCB3, "rladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 6);
            AddInstruction(0xFCBC, "rladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 7);
            AddInstruction(0xFD37, "rladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 8);
            AddInstruction(0xFD63, "rladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 9);
            AddInstruction(0xFD63, "rladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 10);
            AddInstruction(0xFD38, "rladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 11);
            AddInstruction(0xFD6C, "rladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 12);
            AddInstruction(0xFD0C, "rladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 13);
            AddInstruction(0xFCB3, "bladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 0);
            AddInstruction(0xFCBC, "bladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 1);
            AddInstruction(0xFD37, "bladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 2);
            AddInstruction(0xFD63, "bladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 3);
            AddInstruction(0xFD63, "bladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 4);
            AddInstruction(0xFD38, "bladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 5);
            AddInstruction(0xFD6C, "bladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 6);
            AddInstruction(0xFD0C, "bladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 7);
            AddInstruction(0xFD10, "bladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 8);
            AddInstruction(0x00AC, "bladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 9);
            AddInstruction(0xFD14, "bladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 10);
            AddInstruction(0xFD18, "bladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 11);
            AddInstruction(0x00B0, "bladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 12);
            AddInstruction(0x0003, "bladdr", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.F | DataTypePrefixes.D, 1, 0, 13);
            AddInstruction(0xFD6C, "chain", DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 0);
            AddInstruction(0xFD0C, "chain", DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 1);
            AddInstruction(0xFD10, "chain", DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 2);
            AddInstruction(0x00AC, "chain", DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 3);
            AddInstruction(0xFD14, "chain", DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 4);
            AddInstruction(0xFD18, "chain", DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 5);
            AddInstruction(0x00B0, "chain", DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 6);
            AddInstruction(0x0003, "chain", DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 7);
            AddInstruction(0xFE02, "chain", DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 8);
            AddInstruction(0xFD0C, "lind", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 0);
            AddInstruction(0xFD10, "lind", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 1);
            AddInstruction(0x00AC, "lind", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 2);
            AddInstruction(0xFD14, "lind", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 3);
            AddInstruction(0xFD18, "lind", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 4);
            AddInstruction(0x00B0, "lind", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 5);
            AddInstruction(0x0003, "lind", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 6);
            AddInstruction(0xFE02, "lind", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 7);
            AddInstruction(0xFE03, "lind", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 8);
            AddInstruction(0xFE4C, "lind", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 9);
            AddInstruction(0xFDB6, "lind", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 10);
            AddInstruction(0xFD14, "cind", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 0);
            AddInstruction(0xFD18, "cind", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 1);
            AddInstruction(0x00B0, "cind", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 2);
            AddInstruction(0x0003, "cind", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 3);
            AddInstruction(0xFE02, "cind", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 4);
            AddInstruction(0xFE03, "cind", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 5);
            AddInstruction(0xFE4C, "cind", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 6);
            AddInstruction(0xFDB6, "cind", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 7);
            AddInstruction(0xFE00, "cind", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 8);
            AddInstruction(0xFE01, "cind", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 9);
            AddInstruction(0xFD40, "cind", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 3, 0, 10);
            AddInstruction(0x0003, "noop", DataTypePrefixes.None, 0, 0, 0);
            AddInstruction(0xFE02, "noop", DataTypePrefixes.None, 0, 0, 1);
            AddInstruction(0xFE03, "noop", DataTypePrefixes.None, 0, 0, 2);
            AddInstruction(0xFE4C, "noop", DataTypePrefixes.None, 0, 0, 3);
            AddInstruction(0xFDB6, "noop", DataTypePrefixes.None, 0, 0, 4);
            AddInstruction(0xFE00, "noop", DataTypePrefixes.None, 0, 0, 5);
            AddInstruction(0xFE01, "noop", DataTypePrefixes.None, 0, 0, 6);
            AddInstruction(0xFD40, "noop", DataTypePrefixes.None, 0, 0, 7);
            AddInstruction(0x0002, "noop", DataTypePrefixes.None, 0, 0, 8);
            AddInstruction(0xFE02, "setk", DataTypePrefixes.None, 0, 0, 0);
            AddInstruction(0xFE03, "setk", DataTypePrefixes.None, 0, 0, 1);
            AddInstruction(0xFE4C, "setk", DataTypePrefixes.None, 0, 0, 2);
            AddInstruction(0xFDB6, "setk", DataTypePrefixes.None, 0, 0, 3);
            AddInstruction(0xFE00, "setk", DataTypePrefixes.None, 0, 0, 4);
            AddInstruction(0xFE01, "setk", DataTypePrefixes.None, 0, 0, 5);
            AddInstruction(0xFD40, "setk", DataTypePrefixes.None, 0, 0, 6);
            AddInstruction(0x0002, "setk", DataTypePrefixes.None, 0, 0, 7);
            AddInstruction(0xFD39, "setk", DataTypePrefixes.None, 0, 0, 8);
            AddInstruction(0xFE03, "clrk", DataTypePrefixes.None, 0, 0, 0);
            AddInstruction(0xFE4C, "clrk", DataTypePrefixes.None, 0, 0, 1);
            AddInstruction(0xFDB6, "clrk", DataTypePrefixes.None, 0, 0, 2);
            AddInstruction(0xFE00, "clrk", DataTypePrefixes.None, 0, 0, 3);
            AddInstruction(0xFE01, "clrk", DataTypePrefixes.None, 0, 0, 4);
            AddInstruction(0xFD40, "clrk", DataTypePrefixes.None, 0, 0, 5);
            AddInstruction(0x0002, "clrk", DataTypePrefixes.None, 0, 0, 6);
            AddInstruction(0xFD39, "clrk", DataTypePrefixes.None, 0, 0, 7);
            AddInstruction(0xFD3A, "clrk", DataTypePrefixes.None, 0, 0, 8);
            AddInstruction(0xFE4C, "getb", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFDB6, "getb", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFE00, "getb", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0xFE01, "getb", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0xFD40, "getb", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0x0002, "getb", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0xFD39, "getb", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0xFD3A, "getb", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0xFD3B, "getb", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0xFDB6, "freeb", DataTypePrefixes.None, 2, 0, 0);
            AddInstruction(0xFE00, "freeb", DataTypePrefixes.None, 2, 0, 1);
            AddInstruction(0xFE01, "freeb", DataTypePrefixes.None, 2, 0, 2);
            AddInstruction(0xFD40, "freeb", DataTypePrefixes.None, 2, 0, 3);
            AddInstruction(0x0002, "freeb", DataTypePrefixes.None, 2, 0, 4);
            AddInstruction(0xFD39, "freeb", DataTypePrefixes.None, 2, 0, 5);
            AddInstruction(0xFD3A, "freeb", DataTypePrefixes.None, 2, 0, 6);
            AddInstruction(0xFD3B, "freeb", DataTypePrefixes.None, 2, 0, 7);
            AddInstruction(0xFDB7, "freeb", DataTypePrefixes.None, 2, 0, 8);
            AddInstruction(0xFE00, "solo", DataTypePrefixes.None, 0, 0, 0);
            AddInstruction(0xFE01, "solo", DataTypePrefixes.None, 0, 0, 1);
            AddInstruction(0xFD40, "solo", DataTypePrefixes.None, 0, 0, 2);
            AddInstruction(0x0002, "solo", DataTypePrefixes.None, 0, 0, 3);
            AddInstruction(0xFD39, "solo", DataTypePrefixes.None, 0, 0, 4);
            AddInstruction(0xFD3A, "solo", DataTypePrefixes.None, 0, 0, 5);
            AddInstruction(0xFD3B, "solo", DataTypePrefixes.None, 0, 0, 6);
            AddInstruction(0xFDB7, "solo", DataTypePrefixes.None, 0, 0, 7);
            AddInstruction(0xFDB8, "solo", DataTypePrefixes.None, 0, 0, 8);
            AddInstruction(0xFE01, "tutti", DataTypePrefixes.None, 0, 0, 0);
            AddInstruction(0xFD40, "tutti", DataTypePrefixes.None, 0, 0, 1);
            AddInstruction(0x0002, "tutti", DataTypePrefixes.None, 0, 0, 2);
            AddInstruction(0xFD39, "tutti", DataTypePrefixes.None, 0, 0, 3);
            AddInstruction(0xFD3A, "tutti", DataTypePrefixes.None, 0, 0, 4);
            AddInstruction(0xFD3B, "tutti", DataTypePrefixes.None, 0, 0, 5);
            AddInstruction(0xFDB7, "tutti", DataTypePrefixes.None, 0, 0, 6);
            AddInstruction(0xFDB8, "tutti", DataTypePrefixes.None, 0, 0, 7);
            AddInstruction(0xFDB9, "tutti", DataTypePrefixes.None, 0, 0, 8);
            AddInstruction(0xFD40, "tset", DataTypePrefixes.BY, 1, 0, 0);
            AddInstruction(0x0002, "tset", DataTypePrefixes.BY, 1, 0, 1);
            AddInstruction(0xFD39, "tset", DataTypePrefixes.BY, 1, 0, 2);
            AddInstruction(0xFD3A, "tset", DataTypePrefixes.BY, 1, 0, 3);
            AddInstruction(0xFD3B, "tset", DataTypePrefixes.BY, 1, 0, 4);
            AddInstruction(0xFDB7, "tset", DataTypePrefixes.BY, 1, 0, 5);
            AddInstruction(0xFDB8, "tset", DataTypePrefixes.BY, 1, 0, 6);
            AddInstruction(0xFDB9, "tset", DataTypePrefixes.BY, 1, 0, 7);
            AddInstruction(0xFDBB, "tset", DataTypePrefixes.BY, 1, 0, 8);
            AddInstruction(0x0002, "bp", DataTypePrefixes.None, 0, 0, 0);
            AddInstruction(0xFD39, "bp", DataTypePrefixes.None, 0, 0, 1);
            AddInstruction(0xFD3A, "bp", DataTypePrefixes.None, 0, 0, 2);
            AddInstruction(0xFD3B, "bp", DataTypePrefixes.None, 0, 0, 3);
            AddInstruction(0xFDB7, "bp", DataTypePrefixes.None, 0, 0, 4);
            AddInstruction(0xFDB8, "bp", DataTypePrefixes.None, 0, 0, 5);
            AddInstruction(0xFDB9, "bp", DataTypePrefixes.None, 0, 0, 6);
            AddInstruction(0xFDBB, "bp", DataTypePrefixes.None, 0, 0, 7);
            AddInstruction(0xFDBC, "bp", DataTypePrefixes.None, 0, 0, 8);
            AddInstruction(0xFD39, "sete", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFD3A, "sete", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFD3B, "sete", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFDB7, "sete", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFDB8, "sete", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFDB9, "sete", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFDBB, "sete", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFDBC, "sete", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFDBD, "sete", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFD3A, "clte", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFD3B, "clte", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFDB7, "clte", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFDB8, "clte", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFDB9, "clte", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFDBB, "clte", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFDBC, "clte", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFDBD, "clte", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFDCA, "clte", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFD3B, "l:=", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFDB7, "l:=", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFDB8, "l:=", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFDB9, "l:=", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFDBB, "l:=", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFDBC, "l:=", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFDBD, "l:=", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFDCA, "l:=", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFDC0, "l:=", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFDB7, "hl:=", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFDB8, "hl:=", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFDB9, "hl:=", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFDBB, "hl:=", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFDBC, "hl:=", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFDBD, "hl:=", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFDCA, "hl:=", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFDC0, "hl:=", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFDC1, "hl:=", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFDB8, "ll:=", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFDB9, "ll:=", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFDBB, "ll:=", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFDBC, "ll:=", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFDBD, "ll:=", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFDCA, "ll:=", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFDC0, "ll:=", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFDC1, "ll:=", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFDC2, "ll:=", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFDB9, "st1:=", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFDBB, "st1:=", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFDBC, "st1:=", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFDBD, "st1:=", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFDCA, "st1:=", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFDC0, "st1:=", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFDC1, "st1:=", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFDC2, "st1:=", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFDC3, "st1:=", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFDBB, "ote1:=", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFDBC, "ote1:=", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFDBD, "ote1:=", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFDCA, "ote1:=", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFDC0, "ote1:=", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFDC1, "ote1:=", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFDC2, "ote1:=", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFDC3, "ote1:=", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFDC5, "ote1:=", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFDBC, "ote2:=", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFDBD, "ote2:=", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFDCA, "ote2:=", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFDC0, "ote2:=", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFDC1, "ote2:=", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFDC2, "ote2:=", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFDC3, "ote2:=", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFDC5, "ote2:=", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFDC6, "ote2:=", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFDBD, "tos:=", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFDCA, "tos:=", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFDC0, "tos:=", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFDC1, "tos:=", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFDC2, "tos:=", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFDC3, "tos:=", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFDC5, "tos:=", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFDC6, "tos:=", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFD70, "tos:=", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFDCA, "tha:=", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFDC0, "tha:=", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFDC1, "tha:=", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFDC2, "tha:=", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFDC3, "tha:=", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFDC5, "tha:=", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFDC6, "tha:=", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFD70, "tha:=", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFD71, "tha:=", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFDC0, "l=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFDC1, "l=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFDC2, "l=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFDC3, "l=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFDC5, "l=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFDC6, "l=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFD70, "l=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFD71, "l=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFE50, "l=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFDC1, "hl=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFDC2, "hl=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFDC3, "hl=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFDC5, "hl=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFDC6, "hl=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFD70, "hl=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFD71, "hl=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFE50, "hl=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFE51, "hl=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFDC2, "ll=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFDC3, "ll=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFDC5, "ll=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFDC6, "ll=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFD70, "ll=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFD71, "ll=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFE50, "ll=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFE51, "ll=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFE52, "ll=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFDC3, "st1=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFDC5, "st1=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFDC6, "st1=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFD70, "st1=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFD71, "st1=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFE50, "st1=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFE51, "st1=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFE52, "st1=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFE53, "st1=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFDC5, "ote1=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFDC6, "ote1=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFD70, "ote1=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFD71, "ote1=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFE50, "ote1=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFE51, "ote1=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFE52, "ote1=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFE53, "ote1=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFE54, "ote1=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFDC6, "ote2=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFD70, "ote2=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFD71, "ote2=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFE50, "ote2=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFE51, "ote2=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFE52, "ote2=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFE53, "ote2=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFE54, "ote2=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFE55, "ote2=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFD70, "mte1=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFD71, "mte1=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFE50, "mte1=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFE51, "mte1=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFE52, "mte1=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFE53, "mte1=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFE54, "mte1=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFE55, "mte1=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFE7C, "mte1=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFD71, "mte2=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFE50, "mte2=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFE51, "mte2=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFE52, "mte2=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFE53, "mte2=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFE54, "mte2=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFE55, "mte2=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFE7C, "mte2=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFDC9, "mte2=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFE50, "cte1=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFE51, "cte1=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFE52, "cte1=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFE53, "cte1=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFE54, "cte1=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFE55, "cte1=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFE7C, "cte1=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFDC9, "cte1=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFDCB, "cte1=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFE51, "cte2=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFE52, "cte2=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFE53, "cte2=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFE54, "cte2=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFE55, "cte2=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFE7C, "cte2=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFDC9, "cte2=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFDCB, "cte2=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFD62, "cte2=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFE52, "temm1=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFE53, "temm1=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFE54, "temm1=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFE55, "temm1=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFE7C, "temm1=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFDC9, "temm1=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFDCB, "temm1=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFD62, "temm1=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFE30, "temm1=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFE53, "temm2=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFE54, "temm2=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFE55, "temm2=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFE7C, "temm2=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFDC9, "temm2=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFDCB, "temm2=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFD62, "temm2=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFE30, "temm2=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFE31, "temm2=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFE54, "ced=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFE55, "ced=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFE7C, "ced=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFDC9, "ced=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFDCB, "ced=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFD62, "ced=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFE30, "ced=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFE31, "ced=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFE32, "ced=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFE55, "cad=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFE7C, "cad=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFDC9, "cad=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFDCB, "cad=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFD62, "cad=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFE30, "cad=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFE31, "cad=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFE32, "cad=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFE33, "cad=:", DataTypePrefixes.None, 1, 0, 8);
            // Not in ND-05.009.4; from the microprogram of the ND-500 (10611, 000511B and 000512B).
            AddInstruction(0xFE56, "ces=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFE57, "cas=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFE7C, "ps=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFDC9, "ps=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFDCB, "ps=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFD62, "ps=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFE30, "ps=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFE31, "ps=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFE32, "ps=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFE33, "ps=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFE34, "ps=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFDC9, "tos=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFDCB, "tos=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFD62, "tos=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFE30, "tos=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFE31, "tos=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFE32, "tos=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFE33, "tos=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFE34, "tos=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFE35, "tos=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFDCB, "tha=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFD62, "tha=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFE30, "tha=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFE31, "tha=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFE32, "tha=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFE33, "tha=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFE34, "tha=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFE35, "tha=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFE36, "tha=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFD62, "p=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFE30, "p=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFE31, "p=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFE32, "p=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFE33, "p=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFE34, "p=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFE35, "p=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFE36, "p=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFE37, "p=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFE30, "a1:=", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFE31, "a1:=", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFE32, "a1:=", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFE33, "a1:=", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFE34, "a1:=", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFE35, "a1:=", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFE36, "a1:=", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFE37, "a1:=", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFE38, "a1:=", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFE31, "a2:=", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFE32, "a2:=", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFE33, "a2:=", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFE34, "a2:=", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFE35, "a2:=", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFE36, "a2:=", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFE37, "a2:=", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFE38, "a2:=", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFE39, "a2:=", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFE32, "a3:=", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFE33, "a3:=", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFE34, "a3:=", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFE35, "a3:=", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFE36, "a3:=", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFE37, "a3:=", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFE38, "a3:=", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFE39, "a3:=", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFE3A, "a3:=", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFE33, "a4:=", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFE34, "a4:=", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFE35, "a4:=", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFE36, "a4:=", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFE37, "a4:=", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFE38, "a4:=", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFE39, "a4:=", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFE3A, "a4:=", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFE3B, "a4:=", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFE34, "e1:=", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFE35, "e1:=", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFE36, "e1:=", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFE37, "e1:=", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFE38, "e1:=", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFE39, "e1:=", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFE3A, "e1:=", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFE3B, "e1:=", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFE3C, "e1:=", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFE35, "e2:=", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFE36, "e2:=", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFE37, "e2:=", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFE38, "e2:=", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFE39, "e2:=", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFE3A, "e2:=", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFE3B, "e2:=", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFE3C, "e2:=", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFE3D, "e2:=", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFE36, "e3:=", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFE37, "e3:=", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFE38, "e3:=", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFE39, "e3:=", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFE3A, "e3:=", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFE3B, "e3:=", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFE3C, "e3:=", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFE3D, "e3:=", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFE3E, "e3:=", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFE37, "e4:=", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFE38, "e4:=", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFE39, "e4:=", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFE3A, "e4:=", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFE3B, "e4:=", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFE3C, "e4:=", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFE3D, "e4:=", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFE3E, "e4:=", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFE3F, "e4:=", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFE38, "a1=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFE39, "a1=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFE3A, "a1=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFE3B, "a1=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFE3C, "a1=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFE3D, "a1=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFE3E, "a1=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFE3F, "a1=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFF15, "a1=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFE39, "a2=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFE3A, "a2=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFE3B, "a2=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFE3C, "a2=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFE3D, "a2=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFE3E, "a2=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFE3F, "a2=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFF15, "a2=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFF14, "a2=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFE3A, "a3=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFE3B, "a3=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFE3C, "a3=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFE3D, "a3=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFE3E, "a3=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFE3F, "a3=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFF15, "a3=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFF14, "a3=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFF16, "a3=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFE3B, "a4=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFE3C, "a4=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFE3D, "a4=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFE3E, "a4=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFE3F, "a4=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFF15, "a4=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFF14, "a4=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFF16, "a4=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFF17, "a4=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFE3C, "e1=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFE3D, "e1=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFE3E, "e1=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFE3F, "e1=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFF15, "e1=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFF14, "e1=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFF16, "e1=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFF17, "e1=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFF18, "e1=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFE3D, "e2=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFE3E, "e2=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFE3F, "e2=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFF15, "e2=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFF14, "e2=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFF16, "e2=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFF17, "e2=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFF18, "e2=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFF19, "e2=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFE3E, "e3=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFE3F, "e3=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFF15, "e3=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFF14, "e3=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFF16, "e3=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFF17, "e3=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFF18, "e3=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFF19, "e3=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFE94, "e3=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFE3F, "e4=:", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFF15, "e4=:", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFF14, "e4=:", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFF16, "e4=:", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFF17, "e4=:", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFF18, "e4=:", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFF19, "e4=:", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFE94, "e4=:", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFE98, "e4=:", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFF15, "dcc", DataTypePrefixes.None, 0, 0, 0);
            AddInstruction(0xFF14, "dcc", DataTypePrefixes.None, 0, 0, 1);
            AddInstruction(0xFF16, "dcc", DataTypePrefixes.None, 0, 0, 2);
            AddInstruction(0xFF17, "dcc", DataTypePrefixes.None, 0, 0, 3);
            AddInstruction(0xFF18, "dcc", DataTypePrefixes.None, 0, 0, 4);
            AddInstruction(0xFF19, "dcc", DataTypePrefixes.None, 0, 0, 5);
            AddInstruction(0xFE94, "dcc", DataTypePrefixes.None, 0, 0, 6);
            AddInstruction(0xFE98, "dcc", DataTypePrefixes.None, 0, 0, 7);
            AddInstruction(0xFE9C, "dcc", DataTypePrefixes.None, 0, 0, 8);
            AddInstruction(0xFF14, "pcc", DataTypePrefixes.None, 0, 0, 0);
            AddInstruction(0xFF16, "pcc", DataTypePrefixes.None, 0, 0, 1);
            AddInstruction(0xFF17, "pcc", DataTypePrefixes.None, 0, 0, 2);
            AddInstruction(0xFF18, "pcc", DataTypePrefixes.None, 0, 0, 3);
            AddInstruction(0xFF19, "pcc", DataTypePrefixes.None, 0, 0, 4);
            AddInstruction(0xFE94, "pcc", DataTypePrefixes.None, 0, 0, 5);
            AddInstruction(0xFE98, "pcc", DataTypePrefixes.None, 0, 0, 6);
            AddInstruction(0xFE9C, "pcc", DataTypePrefixes.None, 0, 0, 7);
            AddInstruction(0xFF1B, "pcc", DataTypePrefixes.None, 0, 0, 8);
            AddInstruction(0xFF16, "dmon", DataTypePrefixes.None, 0, 0, 0);
            AddInstruction(0xFF17, "dmon", DataTypePrefixes.None, 0, 0, 1);
            AddInstruction(0xFF18, "dmon", DataTypePrefixes.None, 0, 0, 2);
            AddInstruction(0xFF19, "dmon", DataTypePrefixes.None, 0, 0, 3);
            AddInstruction(0xFE94, "dmon", DataTypePrefixes.None, 0, 0, 4);
            AddInstruction(0xFE98, "dmon", DataTypePrefixes.None, 0, 0, 5);
            AddInstruction(0xFE9C, "dmon", DataTypePrefixes.None, 0, 0, 6);
            AddInstruction(0xFF1B, "dmon", DataTypePrefixes.None, 0, 0, 7);
            AddInstruction(0xFE88, "dmon", DataTypePrefixes.None, 0, 0, 8);
            AddInstruction(0xFF17, "pmon", DataTypePrefixes.None, 0, 0, 0);
            AddInstruction(0xFF18, "pmon", DataTypePrefixes.None, 0, 0, 1);
            AddInstruction(0xFF19, "pmon", DataTypePrefixes.None, 0, 0, 2);
            AddInstruction(0xFE94, "pmon", DataTypePrefixes.None, 0, 0, 3);
            AddInstruction(0xFE98, "pmon", DataTypePrefixes.None, 0, 0, 4);
            AddInstruction(0xFE9C, "pmon", DataTypePrefixes.None, 0, 0, 5);
            AddInstruction(0xFF1B, "pmon", DataTypePrefixes.None, 0, 0, 6);
            AddInstruction(0xFE88, "pmon", DataTypePrefixes.None, 0, 0, 7);
            AddInstruction(0xFE8C, "pmon", DataTypePrefixes.None, 0, 0, 8);
            AddInstruction(0xFF18, "dmof", DataTypePrefixes.None, 0, 0, 0);
            AddInstruction(0xFF19, "dmof", DataTypePrefixes.None, 0, 0, 1);
            AddInstruction(0xFE94, "dmof", DataTypePrefixes.None, 0, 0, 2);
            AddInstruction(0xFE98, "dmof", DataTypePrefixes.None, 0, 0, 3);
            AddInstruction(0xFE9C, "dmof", DataTypePrefixes.None, 0, 0, 4);
            AddInstruction(0xFF1B, "dmof", DataTypePrefixes.None, 0, 0, 5);
            AddInstruction(0xFE88, "dmof", DataTypePrefixes.None, 0, 0, 6);
            AddInstruction(0xFE8C, "dmof", DataTypePrefixes.None, 0, 0, 7);
            AddInstruction(0xFE90, "dmof", DataTypePrefixes.None, 0, 0, 8);
            AddInstruction(0xFF19, "pmof", DataTypePrefixes.None, 0, 0, 0);
            AddInstruction(0xFE94, "pmof", DataTypePrefixes.None, 0, 0, 1);
            AddInstruction(0xFE98, "pmof", DataTypePrefixes.None, 0, 0, 2);
            AddInstruction(0xFE9C, "pmof", DataTypePrefixes.None, 0, 0, 3);
            AddInstruction(0xFF1B, "pmof", DataTypePrefixes.None, 0, 0, 4);
            AddInstruction(0xFE88, "pmof", DataTypePrefixes.None, 0, 0, 5);
            AddInstruction(0xFE8C, "pmof", DataTypePrefixes.None, 0, 0, 6);
            AddInstruction(0xFE90, "pmof", DataTypePrefixes.None, 0, 0, 7);
            AddInstruction(0xFF1A, "pmof", DataTypePrefixes.None, 0, 0, 8);
            AddInstruction(0xFE94, "rwip", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFE98, "rwip", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFE9C, "rwip", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0xFF1B, "rwip", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0xFE88, "rwip", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0xFE8C, "rwip", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0xFE90, "rwip", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0xFF1A, "rwip", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0xFE76, "rwip", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0xFF1C, "rwip", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0xFE9C, "zwip", DataTypePrefixes.BI, 1, 0, 0);
            AddInstruction(0xFF1B, "zwip", DataTypePrefixes.BI, 1, 0, 1);
            AddInstruction(0xFE88, "zwip", DataTypePrefixes.BI, 1, 0, 2);
            AddInstruction(0xFE8C, "zwip", DataTypePrefixes.BI, 1, 0, 3);
            AddInstruction(0xFE90, "zwip", DataTypePrefixes.BI, 1, 0, 4);
            AddInstruction(0xFF1A, "zwip", DataTypePrefixes.BI, 1, 0, 5);
            AddInstruction(0xFE76, "zwip", DataTypePrefixes.BI, 1, 0, 6);
            AddInstruction(0xFF1C, "zwip", DataTypePrefixes.BI, 1, 0, 7);
            AddInstruction(0xFF1D, "zwip", DataTypePrefixes.BI, 1, 0, 8);
            AddInstruction(0xFF1B, "cwip", DataTypePrefixes.None, 0, 0, 0);
            AddInstruction(0xFE88, "cwip", DataTypePrefixes.None, 0, 0, 1);
            AddInstruction(0xFE8C, "cwip", DataTypePrefixes.None, 0, 0, 2);
            AddInstruction(0xFE90, "cwip", DataTypePrefixes.None, 0, 0, 3);
            AddInstruction(0xFF1A, "cwip", DataTypePrefixes.None, 0, 0, 4);
            AddInstruction(0xFE76, "cwip", DataTypePrefixes.None, 0, 0, 5);
            AddInstruction(0xFF1C, "cwip", DataTypePrefixes.None, 0, 0, 6);
            AddInstruction(0xFF1D, "cwip", DataTypePrefixes.None, 0, 0, 7);
            AddInstruction(0xFEA0, "cwip", DataTypePrefixes.None, 0, 0, 8);
            AddInstruction(0xFE88, "rpgu", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFE8C, "rpgu", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFE90, "rpgu", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0xFF1A, "rpgu", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0xFE76, "rpgu", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0xFF1C, "rpgu", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0xFF1D, "rpgu", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0xFEA0, "rpgu", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0xFEA4, "rpgu", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0xFEA8, "rpgu", DataTypePrefixes.BI | DataTypePrefixes.H | DataTypePrefixes.R_N, 1, 0, 9);
            AddInstruction(0xFE90, "zpgu", DataTypePrefixes.BI, 1, 0, 0);
            AddInstruction(0xFF1A, "zpgu", DataTypePrefixes.BI, 1, 0, 1);
            AddInstruction(0xFE76, "zpgu", DataTypePrefixes.BI, 1, 0, 2);
            AddInstruction(0xFF1C, "zpgu", DataTypePrefixes.BI, 1, 0, 3);
            AddInstruction(0xFF1D, "zpgu", DataTypePrefixes.BI, 1, 0, 4);
            AddInstruction(0xFEA0, "zpgu", DataTypePrefixes.BI, 1, 0, 5);
            AddInstruction(0xFEA4, "zpgu", DataTypePrefixes.BI, 1, 0, 6);
            AddInstruction(0xFEA8, "zpgu", DataTypePrefixes.BI, 1, 0, 7);
            AddInstruction(0xFEAC, "zpgu", DataTypePrefixes.BI, 1, 0, 8);
            AddInstruction(0xFF1A, "cpgu", DataTypePrefixes.None, 0, 0, 0);
            AddInstruction(0xFE76, "cpgu", DataTypePrefixes.None, 0, 0, 1);
            AddInstruction(0xFF1C, "cpgu", DataTypePrefixes.None, 0, 0, 2);
            AddInstruction(0xFF1D, "cpgu", DataTypePrefixes.None, 0, 0, 3);
            AddInstruction(0xFEA0, "cpgu", DataTypePrefixes.None, 0, 0, 4);
            AddInstruction(0xFEA4, "cpgu", DataTypePrefixes.None, 0, 0, 5);
            AddInstruction(0xFEA8, "cpgu", DataTypePrefixes.None, 0, 0, 6);
            AddInstruction(0xFEAC, "cpgu", DataTypePrefixes.None, 0, 0, 7);
            AddInstruction(0xFEC0, "cpgu", DataTypePrefixes.None, 0, 0, 8);
            // RIOM: I/O operation - privileged instruction
            // Per ND-500 YAML spec: 0xFE76 (single opcode with H prefix)
            AddInstruction(0xFE76, "riom", DataTypePrefixes.H, 3, 0, 0);
            // PCTSB: Clear program translation speedup buffer - system instruction
            // Per ND-500 Reference Manual: 0xFF1C (single opcode, no prefix)
            AddInstruction(0xFF1C, "pctsb", DataTypePrefixes.None, 0, 0, 0);
            // DCTSB: Clear data translation speedup buffer - system instruction
            // Per ND-500 YAML spec: 0xFF1D (single opcode, no prefix)
            AddInstruction(0xFF1D, "dctsb", DataTypePrefixes.None, 0, 0, 0);
            // RDUS: load bypassing cache (manual 16.25): BIn 0xFEA0, BYn 0xFEA4, Hn 0xFEA8, Wn 0xFEAC
            // (+n-1). This was one entry, 0xFEA0 variant 0, so every data type assembled as the BI
            // opcode: "W2 RDUS x" came out as BI2 RDUS and loaded one bit.
            AddInstruction(0xFEA0, "rdus", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFEA4, "rdus", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFEA8, "rdus", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0xFEAC, "rdus", DataTypePrefixes.BI | DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 3);
            // WDUS: store bypassing cache (no manual section; B30 WDUSBY @001651, WDUSH @001661,
            // WDUSW @001671, opcodes BYn 0xFEC0, Hn 0xFED0, Wn 0xFEE0 (+n-1) per the ND5000 dispatch
            // map's chapter-12 grid). These were two variant-0 entries, so H and W assembled as BY.
            AddInstruction(0xFEC0, "wdus", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFED0, "wdus", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFEE0, "wdus", DataTypePrefixes.BY | DataTypePrefixes.H | DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 2);
            // PADD: Packed Add - BCD arithmetic
            // Per ND-500 YAML spec: 0xFEB0 (single opcode, no prefix)
            AddInstruction(0xFEB0, "padd", DataTypePrefixes.None, 3, 0, 0);
            // PADDR: Packed Add Rounded - BCD arithmetic with rounding
            // Per ND-500 YAML spec: 0xFE85 (single opcode, no prefix)
            AddInstruction(0xFE85, "paddr", DataTypePrefixes.None, 3, 0, 0);
            // PSUB: Packed Subtract - BCD arithmetic
            // Per ND-500 YAML spec: 0xFEB1 (single opcode, no prefix)
            AddInstruction(0xFEB1, "psub", DataTypePrefixes.None, 3, 0, 0);
            // PSUBR: Packed Subtract Rounded - BCD arithmetic with rounding
            // Per ND-500 YAML spec: 0xFE86 (single opcode, no prefix)
            AddInstruction(0xFE86, "psubr", DataTypePrefixes.None, 3, 0, 0);
            // PMPY: Packed Multiply - BCD arithmetic
            // Per ND-500 YAML spec: 0xFEB4 (single opcode, no prefix)
            AddInstruction(0xFEB4, "pmpy", DataTypePrefixes.None, 3, 0, 0);
            // PMPYR: Packed Multiply Rounded - BCD arithmetic with rounding
            // Per ND-500 YAML spec: 0xFE91 (single opcode, no prefix)
            AddInstruction(0xFE91, "pmpyr", DataTypePrefixes.None, 3, 0, 0);
            // PCOMP: Packed Compare - BCD comparison
            // Per ND-500 YAML spec: 0xFEB3 (single opcode, no prefix)
            AddInstruction(0xFEB3, "pcomp", DataTypePrefixes.None, 2, 0, 0);
            // PSHIFT: Packed Shift - BCD shift
            // Per ND-500 YAML spec: 0xFEB2 (single opcode, no prefix)
            AddInstruction(0xFEB2, "pshift", DataTypePrefixes.None, 2, 0, 0);
            // PSHIFTR: Packed Shift Rounded - BCD shift with rounding
            // Per ND-500 YAML spec: 0xFE87 (single opcode, no prefix)
            AddInstruction(0xFE87, "pshiftr", DataTypePrefixes.None, 2, 0, 0);
            // PPACK: Convert ASCII to Packed - BCD conversion
            // Per ND-500 YAML spec: 0xFEB5 (single opcode, no prefix)
            AddInstruction(0xFEB5, "ppack", DataTypePrefixes.None, 2, 0, 0);
            // PPACKR: Convert ASCII to Packed Rounded - BCD conversion with rounding
            // Per ND-500 YAML spec: 0xFE92 (single opcode, no prefix)
            AddInstruction(0xFE92, "ppackr", DataTypePrefixes.None, 2, 0, 0);
            // PUPACK: Convert Packed to ASCII - BCD conversion
            // Per ND-500 YAML spec: 0xFEB6 (single opcode, no prefix)
            AddInstruction(0xFEB6, "pupack", DataTypePrefixes.None, 2, 0, 0);
            // PUPACKR: Convert Packed to ASCII Rounded - BCD conversion with rounding
            // Per ND-500 YAML spec: 0xFE93 (single opcode, no prefix)
            AddInstruction(0xFE93, "pupackr", DataTypePrefixes.None, 2, 0, 0);
            AddInstruction(0xFEBC, "pwconv", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFEB8, "pwconv", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFFF4, "pwconv", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0xFFF5, "pwconv", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0xFF44, "pwconv", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0xFDBA, "pwconv", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0xFFF7, "pwconv", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0xFFF6, "pwconv", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0xFFF9, "pwconv", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0xFEB8, "wpconv", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFFF4, "wpconv", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFFF5, "wpconv", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 2);
            AddInstruction(0xFF44, "wpconv", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 3);
            AddInstruction(0xFDBA, "wpconv", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 4);
            AddInstruction(0xFFF7, "wpconv", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 5);
            AddInstruction(0xFFF6, "wpconv", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 6);
            AddInstruction(0xFFF9, "wpconv", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 7);
            AddInstruction(0xFFF8, "wpconv", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 8);
            AddInstruction(0xFFF4, "wphs", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFFF5, "wphs", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFF44, "wphs", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFDBA, "wphs", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFFF7, "wphs", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFFF6, "wphs", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFFF9, "wphs", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFFF8, "wphs", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0x00B9, "wphs", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFFF5, "rphs", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFF44, "rphs", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFDBA, "rphs", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFFF7, "rphs", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFFF6, "rphs", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFFF9, "rphs", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFFF8, "rphs", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0x00B9, "rphs", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFFFB, "rphs", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFF44, "ps:=", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFDBA, "ps:=", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFFF7, "ps:=", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFFF6, "ps:=", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFFF9, "ps:=", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFFF8, "ps:=", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0x00B9, "ps:=", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFFFB, "ps:=", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFFFC, "ps:=", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFDBA, "cad:=", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFFF7, "cad:=", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFFF6, "cad:=", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFFF9, "cad:=", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFFF8, "cad:=", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0x00B9, "cad:=", DataTypePrefixes.None, 1, 0, 5);
            AddInstruction(0xFFFB, "cad:=", DataTypePrefixes.None, 1, 0, 6);
            AddInstruction(0xFFFC, "cad:=", DataTypePrefixes.None, 1, 0, 7);
            AddInstruction(0xFFF0, "cad:=", DataTypePrefixes.None, 1, 0, 8);
            AddInstruction(0xFFF7, "sregbl", DataTypePrefixes.None, 2, 0, 0);
            AddInstruction(0xFFF6, "sregbl", DataTypePrefixes.None, 2, 0, 1);
            AddInstruction(0xFFF9, "sregbl", DataTypePrefixes.None, 2, 0, 2);
            AddInstruction(0xFFF8, "sregbl", DataTypePrefixes.None, 2, 0, 3);
            AddInstruction(0x00B9, "sregbl", DataTypePrefixes.None, 2, 0, 4);
            AddInstruction(0xFFFB, "sregbl", DataTypePrefixes.None, 2, 0, 5);
            AddInstruction(0xFFFC, "sregbl", DataTypePrefixes.None, 2, 0, 6);
            AddInstruction(0xFFF0, "sregbl", DataTypePrefixes.None, 2, 0, 7);
            AddInstruction(0xFE1E, "sregbl", DataTypePrefixes.None, 2, 0, 8);
            AddInstruction(0xFFF6, "lregbl", DataTypePrefixes.None, 2, 0, 0);
            AddInstruction(0xFFF9, "lregbl", DataTypePrefixes.None, 2, 0, 1);
            AddInstruction(0xFFF8, "lregbl", DataTypePrefixes.None, 2, 0, 2);
            AddInstruction(0x00B9, "lregbl", DataTypePrefixes.None, 2, 0, 3);
            AddInstruction(0xFFFB, "lregbl", DataTypePrefixes.None, 2, 0, 4);
            AddInstruction(0xFFFC, "lregbl", DataTypePrefixes.None, 2, 0, 5);
            AddInstruction(0xFFF0, "lregbl", DataTypePrefixes.None, 2, 0, 6);
            AddInstruction(0xFE1E, "lregbl", DataTypePrefixes.None, 2, 0, 7);
            AddInstruction(0xFFF9, "scntxt", DataTypePrefixes.None, 2, 0, 0);
            AddInstruction(0xFFF8, "scntxt", DataTypePrefixes.None, 2, 0, 1);
            AddInstruction(0x00B9, "scntxt", DataTypePrefixes.None, 2, 0, 2);
            AddInstruction(0xFFFB, "scntxt", DataTypePrefixes.None, 2, 0, 3);
            AddInstruction(0xFFFC, "scntxt", DataTypePrefixes.None, 2, 0, 4);
            AddInstruction(0xFFF0, "scntxt", DataTypePrefixes.None, 2, 0, 5);
            AddInstruction(0xFE1E, "scntxt", DataTypePrefixes.None, 2, 0, 6);
            AddInstruction(0xFFF8, "lcntxt", DataTypePrefixes.None, 3, 0, 0);
            AddInstruction(0x00B9, "lcntxt", DataTypePrefixes.None, 3, 0, 1);
            AddInstruction(0xFFFB, "lcntxt", DataTypePrefixes.None, 3, 0, 2);
            AddInstruction(0xFFFC, "lcntxt", DataTypePrefixes.None, 3, 0, 3);
            AddInstruction(0xFFF0, "lcntxt", DataTypePrefixes.None, 3, 0, 4);
            AddInstruction(0xFE1E, "lcntxt", DataTypePrefixes.None, 3, 0, 5);
            AddInstruction(0x00B9, "jumps", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFFFB, "jumps", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFFFC, "jumps", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFFF0, "jumps", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFE1E, "jumps", DataTypePrefixes.None, 1, 0, 4);
            AddInstruction(0xFFFB, "svers", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFFFC, "svers", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFFF0, "svers", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFE1E, "svers", DataTypePrefixes.None, 1, 0, 3);
            AddInstruction(0xFFFC, "scpuno", DataTypePrefixes.None, 1, 0, 0);
            AddInstruction(0xFFF0, "scpuno", DataTypePrefixes.None, 1, 0, 1);
            AddInstruction(0xFE1E, "scpuno", DataTypePrefixes.None, 1, 0, 2);
            AddInstruction(0xFFF0, "phyladr", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 0);
            AddInstruction(0xFE1E, "phyladr", DataTypePrefixes.W | DataTypePrefixes.R_N, 1, 0, 1);
            AddInstruction(0xFE1E, "ddirt", DataTypePrefixes.None, 0, 0, 0);
        }

		/// <summary>
		/// Load DirectOperandMask and DirectOperandSizes from instructions.json
		/// This updates the hardcoded instruction table with O_DIR metadata
		/// </summary>
		private static void LoadDirectOperandMetadataFromJson()
		{
			try
			{
				// Get path to instructions.json (same directory as this assembly)
				string assemblyDir = Path.GetDirectoryName(typeof(OpcodeTable).Assembly.Location) ?? string.Empty;
				string jsonPath = Path.Combine(assemblyDir, "instructions.json");

				if (!File.Exists(jsonPath))
				{
					// If not found in assembly dir, try project dir (for development)
					jsonPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "instructions.json");
				}

				if (!File.Exists(jsonPath))
				{
					// JSON not found - instructions will work but without O_DIR support
					return;
				}

				// Load and parse JSON
				string jsonContent = File.ReadAllText(jsonPath);
				var metadata = JsonSerializer.Deserialize<InstructionMetadataJson>(jsonContent, new JsonSerializerOptions
				{
					PropertyNameCaseInsensitive = true
				});

				if (metadata == null || metadata.Instructions == null)
					return;

				// Update DirectOperandMask and DirectOperandSizes for each instruction
				foreach (var jsonInstr in metadata.Instructions)
				{
					// Parse opcode from hex string
					if (!ushort.TryParse(jsonInstr.Opcode.Replace("0x", ""), System.Globalization.NumberStyles.HexNumber, null, out ushort opcode))
						continue;

					// Find matching instruction in our table (case-insensitive)
					var instruction = _instructions.FirstOrDefault(i => i.Opcode == opcode && i.Mnemonic.Equals(jsonInstr.Mnemonic, StringComparison.OrdinalIgnoreCase));
					if (instruction == null)
						continue;

					// Compute DirectOperandMask from allowedModes - operands with "NONE" are direct
					byte computedMask = 0;
					var directSizes = new List<byte>();

					if (jsonInstr.AllowedModes != null)
					{
						for (int i = 0; i < jsonInstr.AllowedModes.Count; i++)
						{
							string mode = jsonInstr.AllowedModes[i];
							// "AddressingModes.NONE" or "AddressingModes.O_DIR" indicates a direct operand
							// O_DIR = Operand Direct (inline bytes, no address code)
							if (mode == "AddressingModes.NONE" || mode == "NONE" ||
							    mode == "AddressingModes.O_DIR" || mode == "O_DIR")
							{
								computedMask |= (byte)(1 << i);

								// Determine size from variant number for LOOP-type instructions.
								// The :B / :H split is by variant GROUP, not parity: the first
								// five variants are the :B forms and the last five the :H forms.
								//
								//   loopd 0=BY:B 1=H:B 2=W:B 3=F:B 4=D:B  5=BY:H .. 9=D:H
								//   loopi and loop have the same shape.
								//
								// CpuND500's Loopd.cs states it too: ":B variants (0xFD23,
								// 0xFD24, 0xFD25, 0xFD26, 0xFD27): 1-byte signed displacement;
								// :H variants (0xFD28..0xFD2C): 2-byte signed displacement".
								//
								// This used to be (VariantNumber % 2 == 0), on the assumption
								// that :B and :H interleave. They do not, so the H and F forms
								// were assembled as a :B OPCODE followed by a TWO-byte
								// displacement - self-inconsistent bytes. Both emulators read
								// the single byte the opcode calls for and branched to PC-1
								// while the corpus expected PC-10.
								byte directSize = 1; // Default to 1 byte

								// Check if this is a LOOP/LOOPI/LOOPD instruction with displacement variants
								string mnemonic = jsonInstr.Mnemonic?.ToUpperInvariant() ?? "";
								if ((mnemonic == "LOOP" || mnemonic == "LOOPI" || mnemonic == "LOOPD") &&
								    jsonInstr.TotalVariants == 10)
								{
									directSize = (jsonInstr.VariantNumber < 5) ? (byte)1 : (byte)2;
								}
								else if (jsonInstr.OperandTemplates != null && i < jsonInstr.OperandTemplates.Count)
								{
									// Try to get size from template
									// Template format uses bits 1-4 for size flags (matching C emulator):
									//   O_BS=0x02 (byte), O_HS=0x04 (halfword), O_WS=0x08 (word), O_DS=0x10 (double)
									if (uint.TryParse(jsonInstr.OperandTemplates[i].Replace("0x", ""), System.Globalization.NumberStyles.HexNumber, null, out uint template))
									{
										uint sizeBits = template & 0x1E;
										// Count how many size bits are set
										int popcount = ((sizeBits & 0x02) != 0 ? 1 : 0) +
										               ((sizeBits & 0x04) != 0 ? 1 : 0) +
										               ((sizeBits & 0x08) != 0 ? 1 : 0) +
										               ((sizeBits & 0x10) != 0 ? 1 : 0);

										if (popcount == 1)
										{
											// Exactly one size bit - use that fixed size
											if ((sizeBits & 0x10) != 0)
												directSize = 8;      // O_DS - double
											else if ((sizeBits & 0x08) != 0)
												directSize = 4;      // O_WS - word
											else if ((sizeBits & 0x04) != 0)
												directSize = 2;      // O_HS - halfword
											else
												directSize = 1;      // O_BS - byte
										}
										else
										{
											// Multiple or zero size bits - use variant number
											// 0=byte, 1=halfword, 2+=word, 4=double
											int variant = jsonInstr.VariantNumber;
											if (variant == 0)
												directSize = 1;
											else if (variant == 1)
												directSize = 2;
											else if (variant == 4)
												directSize = 8;
											else
												directSize = 4;
										}
									}
								}
								directSizes.Add(directSize);
							}
							else
							{
								directSizes.Add(0);  // Not a direct operand
							}
						}
					}

					// Override with explicit values if provided in JSON
					if (!string.IsNullOrEmpty(jsonInstr.DirectOperandMask) && jsonInstr.DirectOperandMask != "0x00")
					{
						if (byte.TryParse(jsonInstr.DirectOperandMask.Replace("0x", ""), System.Globalization.NumberStyles.HexNumber, null, out byte mask))
						{
							computedMask = mask;
						}
					}

					if (jsonInstr.DirectOperandSizes != null && jsonInstr.DirectOperandSizes.Count > 0)
					{
						directSizes = jsonInstr.DirectOperandSizes.ConvertAll(x => (byte)x);
					}

					instruction.DirectOperandMask = computedMask;
					if (directSizes.Count > 0)
					{
						instruction.DirectOperandSizes = directSizes.ToArray();
					}
				}
			}
			catch
			{
				// Silently fail - instructions will work but without O_DIR support
			}
		}

		private static void AddInstruction(
			ushort opcode,
			string mnemonic,
			DataTypePrefixes prefixes,
			byte operandCount,
			byte regVariant,
			byte totalVariants,
			byte directOperandMask = 0,
			byte[]? directOperandSizes = null)
		{
			_instructions.Add(new InstructionDefinition
			{
				Opcode = opcode,
				Mnemonic = mnemonic.ToUpperInvariant(),
				Prefixes = prefixes,
				OperandCount = operandCount,
				RegisterVariant = regVariant,
				TotalVariants = totalVariants,
				DirectOperandMask = directOperandMask,
				DirectOperandSizes = directOperandSizes ?? System.Array.Empty<byte>()
			});
		}
	}
}
