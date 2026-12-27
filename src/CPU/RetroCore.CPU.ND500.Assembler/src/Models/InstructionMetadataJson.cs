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
	/// JSON model for instructions.json file
	/// </summary>
	public class InstructionMetadataJson
	{
		public string Generator { get; set; } = string.Empty;
		public string Architecture { get; set; } = string.Empty;
		public int TotalInstructions { get; set; }
		public List<InstructionJson> Instructions { get; set; } = new List<InstructionJson>();
	}

	/// <summary>
	/// JSON model for individual instruction
	/// </summary>
	public class InstructionJson
	{
		public string Opcode { get; set; } = string.Empty;
		public string Mnemonic { get; set; } = string.Empty;
		public string FunctionName { get; set; } = string.Empty;
		public string Class { get; set; } = string.Empty;
		public string Prefixes { get; set; } = string.Empty;
		public string PrefixMask { get; set; } = string.Empty;
		public int OperandCount { get; set; }
		public int VariantNumber { get; set; }
		public int TotalVariants { get; set; }
		public List<string> OperandTemplates { get; set; } = new List<string>();
		public List<string> AllowedModes { get; set; } = new List<string>();
		public List<string> Metadata { get; set; } = new List<string>();
		public string DirectOperandMask { get; set; } = "0x00";
		public List<int> DirectOperandSizes { get; set; } = new List<int>();
	}
}
