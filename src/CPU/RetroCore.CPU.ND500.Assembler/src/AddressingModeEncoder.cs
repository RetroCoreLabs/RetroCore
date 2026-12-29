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
	/// Encodes ND-500 addressing modes to machine code
	/// Handles ALL 14 addressing modes with proper optimization
	/// </summary>
	public static class AddressingModeEncoder
	{
		/// <summary>
		/// Encode operand to address code + data bytes
		/// </summary>
		public static void EncodeOperand(ParsedOperand operand, DataType instructionDataType, List<byte> output, Dictionary<string, ulong>? symbolTable = null)
		{
			// Emit prefix bytes first
			if (operand.HasAltPrefix)
				output.Add(0xC8);  // ALT prefix

			if (operand.DescRegister > 0 && operand.DescRegister <= 4)
				output.Add((byte)(0xF0 + operand.DescRegister - 1));  // DESC prefix

			// Determine address code and data size
			byte addressCode;
			byte[] dataBytes;

			switch (operand.Mode)
			{
				case AddressingMode.ConstantShort:
					// 0x00-0x3F: 6-bit signed value (-32 to +31) embedded in address code
					// CPU sign-extends: 0x20-0x3F → -32 to -1, 0x00-0x1F → 0 to +31
					{
						int signedVal = unchecked((int)operand.Value);
						if (signedVal < -32 || signedVal > 31)
							throw new ArgumentException($"Constant short value {signedVal} outside range [-32, +31]");
						addressCode = (byte)(signedVal & 0x3F);
						dataBytes = Array.Empty<byte>();
					}
					break;

				case AddressingMode.LocalShort:
					// 0x40-0x7F: b.0 to b.252 (step 4), displacement/4 in bits 5-0
					if (operand.Displacement < 0 || operand.Displacement > 252 || (operand.Displacement % 4) != 0)
						throw new ArgumentException($"Local short displacement {operand.Displacement} invalid (must be 0-252, step 4)");
					addressCode = (byte)(0x40 | ((operand.Displacement / 4) & 0x3F));
					dataBytes = Array.Empty<byte>();
					break;

				case AddressingMode.RecordShort:
					// 0x80-0xBF: r.0 to r.252 (step 4), displacement/4 in bits 5-0
					if (operand.Displacement < 0 || operand.Displacement > 252 || (operand.Displacement % 4) != 0)
						throw new ArgumentException($"Record short displacement {operand.Displacement} invalid (must be 0-252, step 4)");
					addressCode = (byte)(0x80 | ((operand.Displacement / 4) & 0x3F));
					dataBytes = Array.Empty<byte>();
					break;

				case AddressingMode.Local:
					// 0xC1-0xC3: b.N with 1/2/4 byte displacement
					dataBytes = EncodeSignedDisplacement(operand.Displacement, out byte localSize);
					addressCode = (byte)(0xC1 + localSize - 1);
					break;

				case AddressingMode.Absolute:
					// 0xC4: $addr with 4 byte address (little-endian)
					addressCode = 0xC4;
					dataBytes = EncodeUInt32((uint)operand.Value);
					break;

				case AddressingMode.LocalIndirect:
					// 0xC5-0xC7: @b.N with 1/2/4 byte displacement
					dataBytes = EncodeSignedDisplacement(operand.Displacement, out byte indSize);
					addressCode = (byte)(0xC5 + indSize - 1);
					break;

				case AddressingMode.Record:
					// 0xC9-0xCB: r.N with 1/2/4 byte displacement
					dataBytes = EncodeSignedDisplacement(operand.Displacement, out byte recSize);
					addressCode = (byte)(0xC9 + recSize - 1);
					break;

				case AddressingMode.Constant:
					// 0xCC-0xCF: $N with 1/2/4/8 byte value
					// Size determined by instruction data type or value magnitude
					dataBytes = EncodeConstantValue(operand.Value, instructionDataType, out byte constCode);
					addressCode = constCode;
					break;

				case AddressingMode.Register:
					// 0xD0-0xD3: r1-r4 (register number in bits 1-0)
					if (operand.Register < 1 || operand.Register > 4)
						throw new ArgumentException($"Register number {operand.Register} invalid (must be 1-4)");
					addressCode = (byte)(0xD0 + operand.Register - 1);
					dataBytes = Array.Empty<byte>();
					break;

				case AddressingMode.LocalPostIndexed:
					// 0xD4-0xDF: b.N+ with post-indexing
					dataBytes = EncodeSignedDisplacement(operand.Displacement, out byte postLocalSize);
					addressCode = (byte)(0xD4 + (postLocalSize - 1) * 4);
					break;

				case AddressingMode.AbsolutePostIndexed:
					// 0xE0-0xE3: $addr+ with post-indexing
					addressCode = 0xE0;
					dataBytes = EncodeUInt32((uint)operand.Value);
					break;

				case AddressingMode.LocalIndirectPostIndexed:
					// 0xE4-0xEF: @b.N+ with indirect post-indexing
					dataBytes = EncodeSignedDisplacement(operand.Displacement, out byte indPostSize);
					addressCode = (byte)(0xE4 + (indPostSize - 1) * 4);
					break;

				case AddressingMode.PreIndexed:
					// 0xF4-0xFF: r1.(N) with pre-indexing
					// Register in bits 1-0, size in bits 3-2
					if (operand.Register < 1 || operand.Register > 4)
						throw new ArgumentException($"Register number {operand.Register} invalid for pre-indexed");
					dataBytes = EncodeSignedDisplacement(operand.Displacement, out byte preSize);
					addressCode = (byte)(0xF4 + ((preSize - 1) << 2) + (operand.Register - 1));
					break;

				case AddressingMode.Symbol:
					// Check if symbol contains an expression (e.g., "b.20+LFU3", "$symbol+4")
					if (operand.SymbolName.Contains("+") || (operand.SymbolName.Contains("-") && !operand.SymbolName.StartsWith("-")))
					{
						// Evaluate expression and re-encode as appropriate addressing mode
						ulong result = EvaluateExpression(operand.SymbolName, symbolTable);

						// Determine the addressing mode from the original operand pattern
						if (operand.SymbolName.StartsWith("b.", StringComparison.OrdinalIgnoreCase))
						{
							// Local addressing: b.N+offset
							int displacement = (int)result;

							// Check if can use LocalShort (0-252, step 4)
							if (displacement >= 0 && displacement <= 252 && (displacement % 4) == 0)
							{
								// LocalShort: 0x40-0x7F
								addressCode = (byte)(0x40 | ((displacement / 4) & 0x3F));
								dataBytes = Array.Empty<byte>();
							}
							else
							{
								// Local: 0xC1-0xC3
								dataBytes = EncodeSignedDisplacement(displacement, out byte size);
								addressCode = (byte)(0xC1 + size - 1);
							}
						}
						else if (operand.SymbolName.StartsWith("r.", StringComparison.OrdinalIgnoreCase))
						{
							// Record addressing: r.N+offset
							int displacement = (int)result;

							// Check if can use RecordShort (0-252, step 4)
							if (displacement >= 0 && displacement <= 252 && (displacement % 4) == 0)
							{
								// RecordShort: 0x80-0xBF
								addressCode = (byte)(0x80 | ((displacement / 4) & 0x3F));
								dataBytes = Array.Empty<byte>();
							}
							else
							{
								// Record: 0xC9-0xCB
								dataBytes = EncodeSignedDisplacement(displacement, out byte size);
								addressCode = (byte)(0xC9 + size - 1);
							}
						}
						else
						{
							// Absolute or symbol+offset: encode as absolute address
							addressCode = 0xC4;
							dataBytes = EncodeUInt32((uint)result);
						}
					}
					else
					{
						// Simple symbol - resolve and convert to appropriate addressing mode
						if (symbolTable == null || !symbolTable.ContainsKey(operand.SymbolName))
							throw new ArgumentException($"Undefined symbol: {operand.SymbolName}");

						ulong symbolValue = symbolTable[operand.SymbolName];

						// Check if original operand started with $ (constant context)
						// vs plain symbol (absolute address context)
						bool isConstantContext = !operand.SymbolName.StartsWith("b.") &&
						                         !operand.SymbolName.StartsWith("r.") &&
						                         !operand.SymbolName.StartsWith("@");

						if (isConstantContext)
						{
							// Convert symbol to Constant mode and re-process
							// This allows optimization to ConstantShort if value <= 63
							operand.Mode = AddressingMode.Constant;
							operand.Value = symbolValue;

							// Re-run optimization
							OptimizeAddressingMode(operand);

							// Now encode based on optimized mode
							if (operand.Mode == AddressingMode.ConstantShort)
							{
								int signedVal = unchecked((int)operand.Value);
								if (signedVal < -32 || signedVal > 31)
									throw new ArgumentException($"Constant short value {signedVal} outside range [-32, +31]");
								addressCode = (byte)(signedVal & 0x3F);
								dataBytes = Array.Empty<byte>();
							}
							else
							{
								// Full constant encoding
								dataBytes = EncodeConstantValue(symbolValue, instructionDataType, out byte symConstCode);
								addressCode = symConstCode;
							}
						}
						else
						{
							// Encode as absolute address
							addressCode = 0xC4;
							dataBytes = EncodeUInt32((uint)symbolValue);
						}
					}
					break;

				default:
					throw new ArgumentException($"Unsupported addressing mode: {operand.Mode}");
			}

			// Emit address code
			output.Add(addressCode);

			// Emit data bytes (big-endian - ND-500 is big-endian)
			output.AddRange(dataBytes);
		}

		/// <summary>
		/// Encode signed displacement to 1, 2, or 4 bytes (big-endian - ND-500 is big-endian)
		/// Returns size (1, 2, or 4)
		/// </summary>
		private static byte[] EncodeSignedDisplacement(int displacement, out byte size)
		{
			// Determine minimum size needed
			if (displacement >= -128 && displacement <= 127)
			{
				size = 1;
				return new byte[] { (byte)displacement };
			}
			else if (displacement >= -32768 && displacement <= 32767)
			{
				size = 2;
				return new byte[]
				{
					(byte)((displacement >> 8) & 0xFF),
					(byte)(displacement & 0xFF)
				};
			}
			else
			{
				size = 4;
				return new byte[]
				{
					(byte)((displacement >> 24) & 0xFF),
					(byte)((displacement >> 16) & 0xFF),
					(byte)((displacement >> 8) & 0xFF),
					(byte)(displacement & 0xFF)
				};
			}
		}

		/// <summary>
		/// Encode constant value with appropriate size (big-endian - ND-500 is big-endian)
		/// Returns address code (0xCC-0xCF) and data bytes
		///
		/// IMPORTANT: Per ND-500 Reference Manual Table 13 "Treatment of constants as operands":
		/// Constants are SIGN-EXTENDED when constant size is less than instruction data type size.
		///
		/// | Instruction | :B (byte) | :H (half) | :W (word) |
		/// |-------------|-----------|-----------|-----------|
		/// | BY          | NC        | IOS       | IOS       |
		/// | H           | SX        | NC        | IOS       |
		/// | W           | SX        | SX        | NC        |
		///
		/// To preserve unsigned values correctly after sign extension:
		/// - Byte encoding (0xCD): Only for values 0-127 (won't sign-extend to negative)
		///   or when instruction type is BY (no sign extension)
		/// - Halfword encoding (0xCE): For values 128-255 in H/W instructions,
		///   or values 0-32767 in W instructions
		/// - Word encoding (0xCF): For values 32768-65535 in W instructions,
		///   or values greater than 65535
		/// </summary>
		private static byte[] EncodeConstantValue(ulong value, DataType instructionDataType, out byte addressCode)
		{
			uint unsignedValue = unchecked((uint)value);
			int signedValue = unchecked((int)value);

			// Handle based on instruction data type to ensure correct sign extension
			switch (instructionDataType)
			{
				case DataType.BY:
				case DataType.BI:
					// Byte operations: No sign extension for byte constants (NC in Table 13)
					// Use byte encoding for 0-255 (unsigned range)
					if (unsignedValue <= 255)
					{
						addressCode = 0xCD;
						return new byte[] { (byte)unsignedValue };
					}
					// Larger values need halfword/word encoding
					break;

				case DataType.H:
					// Halfword operations: Byte constants are sign-extended (SX)
					// Use byte encoding for signed byte range [-128, +127]
					if (signedValue >= -128 && signedValue <= 127)
					{
						addressCode = 0xCD;
						return new byte[] { (byte)(signedValue & 0xFF) };
					}
					// Halfword constants are NOT sign-extended for H operations (NC in Table 13)
					// Use full unsigned halfword range [0, 65535]
					if (unsignedValue <= 65535)
					{
						addressCode = 0xCE;
						ushort hw = (ushort)unsignedValue;
						return new byte[]
						{
							(byte)(hw >> 8),
							(byte)(hw & 0xFF)
						};
					}
					break;

				case DataType.W:
				case DataType.F:
				default:
					// Word operations: Both byte and halfword constants are sign-extended (SX)
					// Use byte encoding for signed byte range [-128, +127]
					if (signedValue >= -128 && signedValue <= 127)
					{
						addressCode = 0xCD;
						return new byte[] { (byte)(signedValue & 0xFF) };
					}
					// Use halfword encoding for signed halfword range [-32768, +32767]
					if (signedValue >= -32768 && signedValue <= 32767)
					{
						addressCode = 0xCE;
						ushort hw = (ushort)(signedValue & 0xFFFF);
						return new byte[]
						{
							(byte)(hw >> 8),
							(byte)(hw & 0xFF)
						};
					}
					// Values outside signed halfword range need word encoding
					break;
			}

			// Default: Word constant for values outside smaller signed ranges
			addressCode = 0xCF;
			return new byte[]
			{
				(byte)(unsignedValue >> 24),
				(byte)(unsignedValue >> 16),
				(byte)(unsignedValue >> 8),
				(byte)(unsignedValue & 0xFF)
			};
		}

		/// <summary>
		/// Encode 32-bit value to 4 bytes (big-endian - ND-500 is big-endian)
		/// </summary>
		private static byte[] EncodeUInt32(uint value)
		{
			return new byte[]
			{
				(byte)((value >> 24) & 0xFF),
				(byte)((value >> 16) & 0xFF),
				(byte)((value >> 8) & 0xFF),
				(byte)(value & 0xFF)
			};
		}

		/// <summary>
		/// Optimize addressing mode to use short form if possible
		/// </summary>
		public static void OptimizeAddressingMode(ParsedOperand operand)
		{
			// nd500-as optimizes constants to short form (embedded in address code)
			// ConstantShort uses SIGNED 6-bit range: -32 to +31
			// CPU sign-extends: 0x00-0x1F → 0 to +31, 0x20-0x3F → -32 to -1
			if (operand.Mode == AddressingMode.Constant)
			{
				// Interpret value as signed 32-bit for range checking
				int signedValue = unchecked((int)operand.Value);

				// ConstantShort: signed 6-bit range [-32, +31]
				// Examples:
				//   31 (0x1F) → stays 31 after sign-extension
				//   -1 (0x3F) → sign-extends to 0xFFFFFFFF
				//   -32 (0x20) → sign-extends to 0xFFFFFFE0
				if (signedValue >= -32 && signedValue <= 31)
				{
					operand.Mode = AddressingMode.ConstantShort;
				}
			}

			// Optimize local to local short (0-252, step 4)
			if (operand.Mode == AddressingMode.Local &&
			    operand.Displacement >= 0 &&
			    operand.Displacement <= 252 &&
			    (operand.Displacement % 4) == 0)
			{
				operand.Mode = AddressingMode.LocalShort;
			}

			// Optimize record to record short (0-252, step 4)
			if (operand.Mode == AddressingMode.Record &&
			    operand.Displacement >= 0 &&
			    operand.Displacement <= 252 &&
			    (operand.Displacement % 4) == 0)
			{
				operand.Mode = AddressingMode.RecordShort;
			}
		}

		/// <summary>
		/// Evaluate an expression like "b.20+LFU3", "$symbol+4", "symbol1-symbol2"
		/// </summary>
		private static ulong EvaluateExpression(string expression, Dictionary<string, ulong> symbolTable)
		{
			expression = expression.Trim();

			// Handle expressions with + operator
			if (expression.Contains("+"))
			{
				var parts = expression.Split('+');
				if (parts.Length == 2)
				{
					ulong left = EvaluateTerm(parts[0].Trim(), symbolTable);
					ulong right = EvaluateTerm(parts[1].Trim(), symbolTable);
					return left + right;
				}
			}

			// Handle expressions with - operator (but not negative numbers)
			int minusIndex = expression.LastIndexOf('-');
			if (minusIndex > 0) // Not at start (negative number)
			{
				string leftPart = expression.Substring(0, minusIndex).Trim();
				string rightPart = expression.Substring(minusIndex + 1).Trim();
				ulong left = EvaluateTerm(leftPart, symbolTable);
				ulong right = EvaluateTerm(rightPart, symbolTable);
				return left - right;
			}

			// No operator, evaluate as single term
			return EvaluateTerm(expression, symbolTable);
		}

		/// <summary>
		/// Evaluate a single term: number, symbol, or b.N/r.N reference
		/// </summary>
		private static ulong EvaluateTerm(string term, Dictionary<string, ulong> symbolTable)
		{
			term = term.Trim();

			// Handle local reference: b.20 or b.BASE or b.20+OFFSET
			if (term.StartsWith("b.", StringComparison.OrdinalIgnoreCase))
			{
				string dispStr = term.Substring(2);

				// Check if dispStr contains an expression (+ or -)
				if (dispStr.Contains("+") || (dispStr.Contains("-") && !dispStr.StartsWith("-")))
				{
					// Evaluate the expression: b.20+LFU1 or b.BASE+OFFSET
					return EvaluateExpression(dispStr, symbolTable);
				}

				// Check if it's a symbol or numeric
				if (dispStr.Length > 0 && (char.IsLetter(dispStr[0]) || dispStr[0] == '_'))
				{
					// It's a symbol like b.BASE
					if (symbolTable != null && symbolTable.ContainsKey(dispStr))
						return symbolTable[dispStr];
					throw new ArgumentException($"Undefined symbol: {dispStr}");
				}

				// It's a number like b.20
				return ParseNumeric(dispStr);
			}

			// Handle record reference: r.20 or r.BASE or r.20+OFFSET
			if (term.StartsWith("r.", StringComparison.OrdinalIgnoreCase))
			{
				string dispStr = term.Substring(2);

				// Check if dispStr contains an expression
				if (dispStr.Contains("+") || (dispStr.Contains("-") && !dispStr.StartsWith("-")))
				{
					return EvaluateExpression(dispStr, symbolTable);
				}

				// Check if it's a symbol or numeric
				if (dispStr.Length > 0 && (char.IsLetter(dispStr[0]) || dispStr[0] == '_'))
				{
					if (symbolTable != null && symbolTable.ContainsKey(dispStr))
						return symbolTable[dispStr];
					throw new ArgumentException($"Undefined symbol: {dispStr}");
				}

				return ParseNumeric(dispStr);
			}

			// Handle symbol with $ prefix
			if (term.StartsWith("$"))
			{
				string symbolName = term.Substring(1);
				// Check if it's a symbol or numeric value
				if (symbolName.Length > 0 && (char.IsLetter(symbolName[0]) || symbolName[0] == '_'))
				{
					if (symbolTable != null && symbolTable.ContainsKey(symbolName))
						return symbolTable[symbolName];
					throw new ArgumentException($"Undefined symbol: {symbolName}");
				}
				// It's a numeric constant like $123
				return ParseNumeric(symbolName);
			}

			// Handle bare symbol (letter or underscore start)
			if (term.Length > 0 && (char.IsLetter(term[0]) || term[0] == '_'))
			{
				if (symbolTable != null && symbolTable.ContainsKey(term))
					return symbolTable[term];
				throw new ArgumentException($"Undefined symbol: {term}");
			}

			// Handle numeric value
			return ParseNumeric(term);
		}

		/// <summary>
		/// Parse numeric value (hex, octal, decimal)
		/// </summary>
		private static ulong ParseNumeric(string numStr)
		{
		return NumericParser.ParseNumeric(numStr);
		}
	}
}
