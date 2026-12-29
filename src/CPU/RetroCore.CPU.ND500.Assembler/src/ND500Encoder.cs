//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.CPU.ND500.Assembler.Models;

namespace RetroCore.CPU.ND500.Assembler
{
	/// <summary>
	/// Encodes ND-500 instructions to machine code
	/// Handles opcode emission and operand encoding
	/// </summary>
	public static class ND500Encoder
	{
		/// <summary>
		/// Encode a parsed statement to machine code bytes
		/// </summary>
		public static byte[] Encode(ParsedStatement parsed, Dictionary<string, ulong>? symbolTable = null)
		{
			// Find instruction definition in opcode table
			var instruction = OpcodeTable.FindInstruction(parsed.Mnemonic, parsed.DataType, parsed.RegisterNumber);

			if (instruction == null)
			{
				throw new ArgumentException(
					$"Instruction not found: {parsed.Mnemonic} " +
					$"(DataType={parsed.DataType}, Register={parsed.RegisterNumber})");
			}

			// Verify operand count
			if (parsed.Operands.Count != instruction.OperandCount)
			{
				throw new ArgumentException(
					$"Instruction {parsed.Mnemonic} expects {instruction.OperandCount} operands, " +
					$"but {parsed.Operands.Count} were provided");
			}

			var bytes = new List<byte>();

			// Calculate final opcode
			// For register-variant instructions (tn := <source> where n=1-4),
			// the register number is encoded in the opcode by adding (n-1)
			// This is determined by the R_N flag in prefixes (same as nd500-as)
			ushort finalOpcode = instruction.Opcode;
			if ((instruction.Prefixes & DataTypePrefixes.R_N) != 0 &&
			    parsed.RegisterNumber >= 1 && parsed.RegisterNumber <= 4)
			{
				finalOpcode = (ushort)(instruction.Opcode + (parsed.RegisterNumber - 1));
			}

			// Emit opcode (1 or 2 bytes, little-endian)
			EmitOpcode(finalOpcode, bytes);

			// Emit operands
			for (int i = 0; i < parsed.Operands.Count; i++)
			{
				var operand = parsed.Operands[i];

				// Check if this operand is O_DIR (direct/inline bytes, no address code)
				bool isDirectOperand = (instruction.DirectOperandMask & (1 << i)) != 0;

				if (isDirectOperand)
				{
					// O_DIR operand: emit inline bytes directly (no address code)
					// Get size from metadata
					int size = (i < instruction.DirectOperandSizes.Length) ? instruction.DirectOperandSizes[i] : 4;

					// Extract constant value from operand
					// For symbols, resolve from symbol table first
					ulong value;
					if (operand.Mode == AddressingMode.Symbol)
					{
						if (symbolTable == null || !symbolTable.ContainsKey(operand.SymbolName))
							throw new ArgumentException($"Undefined symbol: {operand.SymbolName}");
						value = symbolTable[operand.SymbolName];
					}
					else
					{
						value = operand.Value;
					}

					// Emit value as big-endian bytes (ND-500 is big-endian)
					for (int b = size - 1; b >= 0; b--)
					{
						bytes.Add((byte)((value >> (b * 8)) & 0xFF));
					}
				}
				else
				{
					// Normal operand: emit address code + data bytes
					// Optimize addressing mode if enabled
					AddressingModeEncoder.OptimizeAddressingMode(operand);

					// Encode operand (address code + data)
					AddressingModeEncoder.EncodeOperand(operand, parsed.DataType, bytes, symbolTable);
				}
			}

			return bytes.ToArray();
		}

		/// <summary>
		/// Emit opcode to byte stream (1 or 2 bytes, BIG-ENDIAN for ND-500).
		///
		/// ND-500 is a big-endian architecture. Opcodes are stored in memory
		/// with the high byte first:
		///   - 1-byte opcodes (0x00-0xFB): Single byte
		///   - 2-byte opcodes (0xFC00-0xFFFF): High byte first, e.g., 0xFCAA → [FC][AA]
		///
		/// The CPU detects 2-byte opcodes by checking if the first byte >= 0xFC.
		/// </summary>
		private static void EmitOpcode(ushort opcode, List<byte> bytes)
		{
			if (opcode >= 0x00FC)
			{
				// 2-byte opcode (0xFC00-0xFFFF)
				// Big-endian: high byte first (ND-500 architecture requirement)
				bytes.Add((byte)((opcode >> 8) & 0xFF)); // High byte first
				bytes.Add((byte)(opcode & 0xFF));        // Low byte second
			}
			else
			{
				// 1-byte opcode (0x00-0xFB)
				bytes.Add((byte)(opcode & 0xFF));
			}
		}
	}
}
