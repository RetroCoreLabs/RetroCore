//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500.Assembler.Models
{
	/// <summary>
	/// Represents a parsed operand in an ND-500 instruction
	/// </summary>
	public class ParsedOperand
	{
		/// <summary>
		/// Original operand text
		/// </summary>
		public string OriginalText { get; set; }

		/// <summary>
		/// Addressing mode
		/// </summary>
		public AddressingMode Mode { get; set; }

		/// <summary>
		/// Immediate value or address (for CONSTANT, ABSOLUTE modes)
		/// </summary>
		public ulong Value { get; set; }

		/// <summary>
		/// Displacement value (for LOCAL, RECORD, PREINDEXED modes)
		/// </summary>
		public int Displacement { get; set; }

		/// <summary>
		/// Register number (1-4, for REGISTER and PREINDEXED modes)
		/// </summary>
		public int Register { get; set; }

		/// <summary>
		/// Has ALT prefix
		/// </summary>
		public bool HasAltPrefix { get; set; }

		/// <summary>
		/// Has DESC prefix with register number (1-4, 0 if no DESC)
		/// </summary>
		public int DescRegister { get; set; }

		/// <summary>
		/// Symbol name (for Symbol mode) - labels, globals, .set constants
		/// </summary>
		public string SymbolName { get; set; }

		/// <summary>
		/// Register field offset (for register field access like r1.0)
		/// </summary>
		public int RegisterField { get; set; }

		public ParsedOperand()
		{
			OriginalText = string.Empty;
			Mode = AddressingMode.None;
		}

		public override string ToString() => OriginalText;
	}

	/// <summary>
	/// ND-500 addressing modes
	/// </summary>
	public enum AddressingMode : byte
	{
		None = 0,
		ConstantShort,      // 0x00-0x3F: $0-$63 (value in bits 5-0)
		LocalShort,         // 0x40-0x7F: b.0-b.252 (displacement/4 in bits 5-0)
		RecordShort,        // 0x80-0xBF: r.0-r.252 (displacement/4 in bits 5-0)
		Local,              // 0xC1-0xC3: b.N (1/2/4 byte displacement)
		Absolute,           // 0xC4: $addr (4 byte address)
		LocalIndirect,      // 0xC5-0xC7: @b.N (1/2/4 byte)
		Record,             // 0xC9-0xCB: r.N (1/2/4 byte displacement)
		Constant,           // 0xCC-0xCF: $N (1/2/4/8 byte value)
		Register,           // 0xD0-0xD3: r1-r4
		LocalPostIndexed,   // 0xD4-0xDF: b.N+ (1/2/4 byte)
		AbsolutePostIndexed,// 0xE0-0xE3: $addr+
		LocalIndirectPostIndexed, // 0xE4-0xEF: @b.N+
		Descriptor,         // 0xF0-0xF3: DESC(r1-r4) - prefix
		PreIndexed,         // 0xF4-0xFF: r1.(N)
		Alternative,        // 0xC8: ALT - prefix
		Symbol              // Symbol/label reference - requires resolution
	}
}
