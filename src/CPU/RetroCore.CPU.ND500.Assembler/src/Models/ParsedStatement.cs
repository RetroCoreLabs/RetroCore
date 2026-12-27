//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.CPU.ND500.Assembler.Models
{
	/// <summary>
	/// Represents a parsed ND-500 assembly statement
	/// </summary>
	public class ParsedStatement
	{
		/// <summary>
		/// Original assembly text
		/// </summary>
		public string OriginalText { get; set; }

		/// <summary>
		/// Instruction mnemonic (e.g., ":=", "+", "MOVE", "COMP")
		/// </summary>
		public string Mnemonic { get; set; }

		/// <summary>
		/// Data type qualifier (BI, BY, H, W, F, D, or null)
		/// </summary>
		public DataType DataType { get; set; }

		/// <summary>
		/// Register number (1-4 for register-specific instructions, 0 if not applicable)
		/// </summary>
		public int RegisterNumber { get; set; }

		/// <summary>
		/// Parsed operands
		/// </summary>
		public List<ParsedOperand> Operands { get; set; }

		public ParsedStatement()
		{
			OriginalText = string.Empty;
			Mnemonic = string.Empty;
			DataType = DataType.None;
			RegisterNumber = 0;
			Operands = new List<ParsedOperand>();
		}

		public override string ToString() => OriginalText;
	}

	/// <summary>
	/// ND-500 data types
	/// </summary>
	public enum DataType : byte
	{
		None = 0,    // No data type specified
		BI = 1,      // Bit field
		BY = 2,      // Byte (8-bit)
		H = 3,       // Halfword (16-bit)
		W = 4,       // Word (32-bit)
		F = 5,       // Float (32-bit)
		D = 6        // Double (64-bit)
	}
}
