//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using RetroCore.CPU.ND500.Assembler.Models;

namespace RetroCore.CPU.ND500.Assembler
{
	/// <summary>
	/// Parser for ND-500 assembly syntax
	/// Handles all 242 instruction mnemonics and all addressing modes
	/// </summary>
	public static class ND500Parser
	{
		// Regex patterns for different instruction formats
		private static readonly Regex DATATYPE_REGISTER_PATTERN = new Regex(
			@"^(BI|BY|H|W|F|D)?(\d)?\s*(.+?)(?:\s+(.+))?$",
			RegexOptions.IgnoreCase | RegexOptions.Compiled);

		private static readonly Regex OPERAND_SEPARATOR = new Regex(
			@"\s*,\s*",
			RegexOptions.Compiled);

		/// <summary>
		/// Parse a single ND-500 assembly statement
		/// </summary>
		public static ParsedStatement Parse(string assembly)
		{
			if (string.IsNullOrWhiteSpace(assembly))
				throw new ArgumentException("Assembly string cannot be empty");

			var parsed = new ParsedStatement
			{
				OriginalText = assembly.Trim()
			};

			// Remove comments
			var line = RemoveComments(parsed.OriginalText);

			// Normalize multi-token mnemonics (e.g., "if >= go" → "if>=go")
			line = NormalizeMultiTokenMnemonics(line);

			// Try different parsing patterns
			if (TryParseRegisterAssignment(line, parsed)) return parsed;
			if (TryParseRegisterStore(line, parsed)) return parsed;
			if (TryParseRegisterOperation(line, parsed)) return parsed;
			if (TryParseRegisterUnaryOperation(line, parsed)) return parsed;
			if (TryParseRegisterInstructionWithOperands(line, parsed)) return parsed;
			if (TryParseStandardInstruction(line, parsed)) return parsed;
			if (TryParseNoOperandInstruction(line, parsed)) return parsed;

			throw new ArgumentException($"Unable to parse instruction: {assembly}");
		}

		/// <summary>
		/// Parse register assignment: W1 := 0x1234
		/// </summary>
		private static bool TryParseRegisterAssignment(string line, ParsedStatement parsed)
		{
			// Pattern: [DataType][RegisterNum] := operand
			var match = Regex.Match(line, @"^(BI|BY|H|W|F|D)?(\d)?\s*:=\s*(.+)$", RegexOptions.IgnoreCase);
			if (!match.Success) return false;

			parsed.Mnemonic = ":=";
			parsed.DataType = ParseDataType(match.Groups[1].Value);
			parsed.RegisterNumber = ParseRegisterNumber(match.Groups[2].Value);
			parsed.Operands.Add(ParseOperand(match.Groups[3].Value.Trim()));

			return true;
		}

		/// <summary>
		/// Parse register store: W1 =: $0x2000
		/// </summary>
		private static bool TryParseRegisterStore(string line, ParsedStatement parsed)
		{
			// Pattern: [DataType][RegisterNum] =: operand
			var match = Regex.Match(line, @"^(BI|BY|H|W|F|D)?(\d)?\s*=:\s*(.+)$", RegexOptions.IgnoreCase);
			if (!match.Success) return false;

			parsed.Mnemonic = "=:";
			parsed.DataType = ParseDataType(match.Groups[1].Value);
			parsed.RegisterNumber = ParseRegisterNumber(match.Groups[2].Value);
			parsed.Operands.Add(ParseOperand(match.Groups[3].Value.Trim()));

			return true;
		}

		/// <summary>
		/// Parse register operations: W1 + 10, W1 - 5, W1 * 3, W1 / 2, W1 AND 0xFF, etc.
		/// </summary>
		private static bool TryParseRegisterOperation(string line, ParsedStatement parsed)
		{
			// Pattern: [DataType][RegisterNum] [operator] operand
			var match = Regex.Match(line,
				@"^(BI|BY|H|W|F|D)?(\d)?\s*([\+\-\*/]|AND|OR|XOR|SHL|SHR|SHA)\s+(.+)$",
				RegexOptions.IgnoreCase);

			if (!match.Success) return false;

			parsed.DataType = ParseDataType(match.Groups[1].Value);
			parsed.RegisterNumber = ParseRegisterNumber(match.Groups[2].Value);
			parsed.Mnemonic = match.Groups[3].Value.ToUpperInvariant();

			// Parse operands - always split by comma (same as nd500-as grammar)
			// The instruction's OperandCount will validate the correct number
			var operandStr = match.Groups[4].Value.Trim();

			var operands = OPERAND_SEPARATOR.Split(operandStr);
			foreach (var op in operands)
			{
				if (!string.IsNullOrWhiteSpace(op))
					parsed.Operands.Add(ParseOperand(op.Trim()));
			}

			return true;
		}

		/// <summary>
		/// Parse register unary operations: W1 NEG, W1 NOT, W1 INCR, W1 DECR, W1 INV, W1 INVC, F1 SIN, etc. (no operands)
		/// </summary>
		private static bool TryParseRegisterUnaryOperation(string line, ParsedStatement parsed)
		{
			// Pattern: [DataType][RegisterNum] [operator] (no operand)
			// Includes: arithmetic unary ops, FLOAT_MATH functions, and type conversions
			var match = Regex.Match(line,
				@"^(BI|BY|H|W|F|D)?(\d)?\s*(NEG|NOT|INCR|DECR|ABS|CLR|INV|INVC|SIN|COS|TAN|ASIN|ACOS|ATAN|ATAN2|SQRT|EXP|ALOG|ALOG2|ALOG10|POLY|BICONV|BYCONV|HCONV|WCONV|FCONV|DCONV|BYCONR|HCONR|WCONR|FCONR|PWCONV|WPCONV)$",
				RegexOptions.IgnoreCase);

			if (!match.Success) return false;

			parsed.DataType = ParseDataType(match.Groups[1].Value);
			parsed.RegisterNumber = ParseRegisterNumber(match.Groups[2].Value);
			parsed.Mnemonic = match.Groups[3].Value.ToUpperInvariant();
			// No operands for unary operations

			return true;
		}

	/// <summary>
	/// Parse register-variant instructions with operands: W1 LADDR b.36
	/// </summary>
	private static bool TryParseRegisterInstructionWithOperands(string line, ParsedStatement parsed)
	{
		// Pattern: [DataType][RegisterNum] MNEMONIC operand[, operand...]
		var match = Regex.Match(line,
			@"^(BI|BY|H|W|F|D)(\d)\s+([A-Z][A-Z0-9]*)\s+(.+)$",
			RegexOptions.IgnoreCase);

		if (!match.Success) return false;

		// Exclude operators and special mnemonics handled by other parsers
		string mnemonic = match.Groups[3].Value.ToUpperInvariant();
		if (mnemonic == ":=" || mnemonic == "=:" ||
		    mnemonic == "+" || mnemonic == "-" || mnemonic == "*" || mnemonic == "/" ||
		    mnemonic == "AND" || mnemonic == "OR" || mnemonic == "XOR" ||
		    mnemonic == "SHL" || mnemonic == "SHR" || mnemonic == "SHA" ||
		    mnemonic == "NEG" || mnemonic == "NOT" || mnemonic == "ABS" ||
		    mnemonic == "CLR" || mnemonic == "INCR" || mnemonic == "DECR")
			return false;

		parsed.DataType = ParseDataType(match.Groups[1].Value);
		parsed.RegisterNumber = ParseRegisterNumber(match.Groups[2].Value);
		parsed.Mnemonic = mnemonic;

		// Split operands by comma
		var operandStr = match.Groups[4].Value.Trim();
		var operands = OPERAND_SEPARATOR.Split(operandStr);

		foreach (var op in operands)
		{
			if (!string.IsNullOrWhiteSpace(op))
				parsed.Operands.Add(ParseOperand(op.Trim()));
		}

		return true;
	}

		/// <summary>
		/// Parse standard instructions: COMP W1, 0x100 | W MOVE b.10, r.20 | CALL $0x1000
		/// </summary>
		private static bool TryParseStandardInstruction(string line, ParsedStatement parsed)
		{
			// Pattern: [DataType] MNEMONIC operand[, operand...]
			var match = Regex.Match(line,
				@"^(?:(BI|BY|H|W|F|D)\s+)?([A-Z][A-Z0-9<>=:\-]*)\s+(.+)$",
				RegexOptions.IgnoreCase);

			if (!match.Success) return false;

			parsed.DataType = ParseDataType(match.Groups[1].Value);
			parsed.Mnemonic = match.Groups[2].Value.ToUpperInvariant();

			// Split operands by comma
			var operandStr = match.Groups[3].Value.Trim();
			var operands = OPERAND_SEPARATOR.Split(operandStr);

			foreach (var op in operands)
			{
				if (!string.IsNullOrWhiteSpace(op))
					parsed.Operands.Add(ParseOperand(op.Trim()));
			}

			return true;
		}

		/// <summary>
		/// Parse no-operand instructions: NOP, RET, HALT, etc.
		/// </summary>
		private static bool TryParseNoOperandInstruction(string line, ParsedStatement parsed)
		{
			// Pattern: MNEMONIC (no operands)
			var match = Regex.Match(line, @"^([A-Z][A-Z0-9]*[:\-=]*)$", RegexOptions.IgnoreCase);
			if (!match.Success) return false;

			parsed.Mnemonic = match.Groups[1].Value.ToUpperInvariant();
			return true;
		}

		/// <summary>
		/// Parse an operand and determine its addressing mode
		/// </summary>
		private static ParsedOperand ParseOperand(string operand)
		{
			operand = operand.Trim();

			var parsed = new ParsedOperand
			{
				OriginalText = operand
			};

			// Check for prefixes
			if (operand.StartsWith("ALT ", StringComparison.OrdinalIgnoreCase))
			{
				parsed.HasAltPrefix = true;
				operand = operand.Substring(4).Trim();
			}

			var descMatch = Regex.Match(operand, @"^DESC\(r(\d)\)\s+(.+)$", RegexOptions.IgnoreCase);
			if (descMatch.Success)
			{
				parsed.DescRegister = int.Parse(descMatch.Groups[1].Value);
				operand = descMatch.Groups[2].Value.Trim();
			}

			// $ prefix: immediate constant (nd500-as syntax: $ = CONSTANT, bare number = ABSOLUTE)
			// Examples: $100 (constant 100), $LABEL (symbol reference for constant)
			if (operand.StartsWith("$"))
			{
				string afterDollar = operand.Substring(1);

				// Check if it's a symbol (starts with letter or underscore)
				if (Regex.IsMatch(afterDollar, @"^[_A-Za-z]"))
				{
					parsed.Mode = AddressingMode.Symbol;
					parsed.SymbolName = afterDollar;
					return parsed;
				}

				// Otherwise it's an immediate constant
				// $100 means "constant value 100" (not a memory address!)
				parsed.Mode = AddressingMode.Constant;
				parsed.Value = ParseNumeric(afterDollar);
				return parsed;
			}

			// A trailing '+' is absolute post-indexed (0xNNNN+), handled below; without this
			// guard ParseNumeric threw on the '+' and no absolute post-indexed operand assembled.
			if ((operand.StartsWith("0x") || operand.StartsWith("0X")) && !operand.EndsWith("+"))
			{
				// Hex numbers without $ prefix are also ABSOLUTE addresses
				parsed.Mode = AddressingMode.Absolute;
				parsed.Value = ParseNumeric(operand);
				return parsed;
			}

			// Check if pure number - in ND-500 syntax, plain numbers are ABSOLUTE addresses
			// Use $N syntax for constants (handled above in dollar-sign section)
			if (Regex.IsMatch(operand, @"^\d+$"))
			{
				parsed.Mode = AddressingMode.Absolute;
				parsed.Value = ParseNumeric(operand);
				return parsed;
			}

			// Post-indexed: b.20+, 0x1000+, @b.20+ (MUST check before local/indirect)
			// The trailing '+' indicates post-indexed addressing mode
			if (operand.EndsWith("+"))
			{
				var baseOperand = operand.Substring(0, operand.Length - 1);

				// Indirect post-indexed: @b.N+
				if (baseOperand.StartsWith("@b.", StringComparison.OrdinalIgnoreCase))
				{
					parsed.Mode = AddressingMode.LocalIndirectPostIndexed;
					parsed.Displacement = (int)ParseNumeric(baseOperand.Substring(3));
					return parsed;
				}

				// Local post-indexed: b.N+
				if (baseOperand.StartsWith("b.", StringComparison.OrdinalIgnoreCase))
				{
					parsed.Mode = AddressingMode.LocalPostIndexed;
					parsed.Displacement = (int)ParseNumeric(baseOperand.Substring(2));
					return parsed;
				}

				// Absolute post-indexed: 0xNNNN+ or $0xNNNN+
				if (baseOperand.StartsWith("$") || baseOperand.StartsWith("0x") || baseOperand.StartsWith("0X"))
				{
					parsed.Mode = AddressingMode.AbsolutePostIndexed;
					parsed.Value = ParseNumeric(baseOperand.TrimStart('$'));
					return parsed;
				}

				// Decimal absolute post-indexed: NNNN+
				if (Regex.IsMatch(baseOperand, @"^\d+$"))
				{
					parsed.Mode = AddressingMode.AbsolutePostIndexed;
					parsed.Value = ParseNumeric(baseOperand);
					return parsed;
				}
			}

			// Local: b.100 or b.20+LFU3 (expression)
			if (operand.StartsWith("b.", StringComparison.OrdinalIgnoreCase))
			{
				var dispStr = operand.Substring(2);

				// Check if contains expression (+/- operator)
				if (dispStr.Contains("+") || (dispStr.Contains("-") && dispStr.IndexOf('-') > 0))
				{
					// Store as Symbol with full expression for later evaluation
					parsed.Mode = AddressingMode.Symbol;
					parsed.SymbolName = operand;
					return parsed;
				}

				parsed.Displacement = (int)ParseNumeric(dispStr);

				// Check if fits in short form (0-252, step 4)
				if (parsed.Displacement >= 0 && parsed.Displacement <= 252 && (parsed.Displacement % 4) == 0)
					parsed.Mode = AddressingMode.LocalShort;
				else
					parsed.Mode = AddressingMode.Local;

				return parsed;
			}

			// Record: r.50 or r.20+symbol (expression)
			if (operand.StartsWith("r.", StringComparison.OrdinalIgnoreCase))
			{
				var dispStr = operand.Substring(2);

				// Check if contains expression (+/- operator)
				if (dispStr.Contains("+") || (dispStr.Contains("-") && dispStr.IndexOf('-') > 0))
				{
					// Store as Symbol with full expression for later evaluation
					parsed.Mode = AddressingMode.Symbol;
					parsed.SymbolName = operand;
					return parsed;
				}

				parsed.Displacement = (int)ParseNumeric(dispStr);

				// Check if fits in short form
				if (parsed.Displacement >= 0 && parsed.Displacement <= 252 && (parsed.Displacement % 4) == 0)
					parsed.Mode = AddressingMode.RecordShort;
				else
					parsed.Mode = AddressingMode.Record;

				return parsed;
			}

			// Register with optional field: r1, r1.0, r2.4
			var regFieldMatch = Regex.Match(operand, @"^[rRiIaA]([1-4])(?:\.(\d+))?$");
			if (regFieldMatch.Success)
			{
				parsed.Mode = AddressingMode.Register;
				parsed.Register = int.Parse(regFieldMatch.Groups[1].Value);
				if (regFieldMatch.Groups[2].Success)
					parsed.RegisterField = int.Parse(regFieldMatch.Groups[2].Value);
				return parsed;
			}

			// Pre-indexed: r1.(20), i2.(100)
			var preindexMatch = Regex.Match(operand, @"^[rRiIaA]([1-4])\.\((.+)\)$");
			if (preindexMatch.Success)
			{
				parsed.Mode = AddressingMode.PreIndexed;
				parsed.Register = int.Parse(preindexMatch.Groups[1].Value);
				parsed.Displacement = (int)ParseNumeric(preindexMatch.Groups[2].Value);
				return parsed;
			}

			// Indirect: @b.40, @r.20
			if (operand.StartsWith("@b.", StringComparison.OrdinalIgnoreCase))
			{
				var dispStr = operand.Substring(3);
				parsed.Mode = AddressingMode.LocalIndirect;
				parsed.Displacement = (int)ParseNumeric(dispStr);
				return parsed;
			}

			// Absolute with @ prefix
			if (operand.StartsWith("@"))
			{
				parsed.Mode = AddressingMode.Absolute;
				parsed.Value = ParseNumeric(operand.Substring(1));
				return parsed;
			}

			// Symbol/label reference: _name, L12, LFU1, etc.
			if (Regex.IsMatch(operand, @"^[_A-Za-z][_A-Za-z0-9]*$"))
			{
				parsed.Mode = AddressingMode.Symbol;
				parsed.SymbolName = operand;
				return parsed;
			}

			// If we get here, assume it's an absolute address
			parsed.Mode = AddressingMode.Absolute;
			parsed.Value = ParseNumeric(operand);

			return parsed;
		}

		/// <summary>
		/// Parse data type prefix
		/// </summary>
		private static DataType ParseDataType(string dataTypeStr)
		{
			if (string.IsNullOrWhiteSpace(dataTypeStr))
				return DataType.None;

			return dataTypeStr.ToUpperInvariant() switch
			{
				"BI" => DataType.BI,
				"BY" => DataType.BY,
				"H" => DataType.H,
				"W" => DataType.W,
				"F" => DataType.F,
				"D" => DataType.D,
				_ => DataType.None
			};
		}

		/// <summary>
		/// Parse register number (1-4)
		/// </summary>
		private static int ParseRegisterNumber(string regStr)
		{
			if (string.IsNullOrWhiteSpace(regStr))
				return 0;

			if (int.TryParse(regStr, out int regNum) && regNum >= 1 && regNum <= 4)
				return regNum;

			return 0;
		}

		/// <summary>
		/// Parse numeric value (decimal, hex, octal)
		/// </summary>
		private static ulong ParseNumeric(string numStr)
		{
		return NumericParser.ParseNumeric(numStr);
		}

		/// <summary>
		/// Remove comments from line (semicolon to end of line)
		/// </summary>
		private static string RemoveComments(string line)
		{
			int commentIndex = line.IndexOf(';');
			if (commentIndex >= 0)
				return line.Substring(0, commentIndex).Trim();
			return line;
		}

		/// <summary>
		/// Normalize multi-token mnemonics like "if >= go" to "if>=go"
		/// </summary>
		private static string NormalizeMultiTokenMnemonics(string line)
		{
			// Pattern: "if <operator> go" or "if <operator> ret"
			// Operators: =, <, >, <=, >=, ><, <<, >>
			// Also handle: if -k go, if -st go, if k go, if st go

			// Replace "if <spaces> <op> <spaces> go" with "if<op>go"
			line = Regex.Replace(line, @"\bif\s+([<>=]+)\s+go\b", "if$1go", RegexOptions.IgnoreCase);
			line = Regex.Replace(line, @"\bif\s+([<>=]+)\s+ret\b", "if$1ret", RegexOptions.IgnoreCase);

			// Handle special cases: "if k go", "if -k go", "if st go", "if -st go"
			line = Regex.Replace(line, @"\bif\s+(-?k)\s+go\b", "if$1go", RegexOptions.IgnoreCase);
			line = Regex.Replace(line, @"\bif\s+(-?k)\s+ret\b", "if$1ret", RegexOptions.IgnoreCase);
			line = Regex.Replace(line, @"\bif\s+(-?st)\s+go\b", "if$1go", RegexOptions.IgnoreCase);
			line = Regex.Replace(line, @"\bif\s+(-?st)\s+ret\b", "if$1ret", RegexOptions.IgnoreCase);

			return line;
		}
	}
}
