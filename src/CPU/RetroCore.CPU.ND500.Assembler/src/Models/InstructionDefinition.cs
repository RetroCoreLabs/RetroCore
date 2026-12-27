//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500.Assembler.Models
{
	/// <summary>
	/// Defines an ND-500 instruction from the opcode table
	/// </summary>
	public class InstructionDefinition
	{
		/// <summary>
		/// Opcode value (16-bit)
		/// </summary>
		public ushort Opcode { get; set; }

		/// <summary>
		/// Instruction mnemonic (e.g., ":=", "MOVE", "ADD")
		/// </summary>
		public string Mnemonic { get; set; }

		/// <summary>
		/// Supported data type prefixes (flags)
		/// </summary>
		public DataTypePrefixes Prefixes { get; set; }

		/// <summary>
		/// Number of operands
		/// </summary>
		public byte OperandCount { get; set; }

		/// <summary>
		/// Register variant number (0-3 for instructions with r1-r4 variants)
		/// </summary>
		public byte RegisterVariant { get; set; }

		/// <summary>
		/// Total number of register variants for this instruction
		/// </summary>
		public byte TotalVariants { get; set; }

		/// <summary>
		/// Direct operand mask - bitmask indicating which operands are direct (embedded inline)
		/// Bit N set means operand N is direct (no address code, just raw bytes after opcode)
		/// </summary>
		public byte DirectOperandMask { get; set; }

		/// <summary>
		/// Size in bytes of each direct operand
		/// Array length = OperandCount. Non-direct operands have size 0
		/// </summary>
		public byte[] DirectOperandSizes { get; set; }

		public InstructionDefinition()
		{
			Mnemonic = string.Empty;
			DirectOperandSizes = System.Array.Empty<byte>();
		}

		public override string ToString() => $"{Mnemonic} (0x{Opcode:X4})";
	}

	/// <summary>
	/// Data type prefix flags
	/// </summary>
	[System.Flags]
	public enum DataTypePrefixes : byte
	{
		None = 0,
		BI = 1 << 0,
		BY = 1 << 1,
		H = 1 << 2,
		W = 1 << 3,
		F = 1 << 4,
		D = 1 << 5,
		R_N = 1 << 6  // Register variant (r1-r4)
	}
}
