//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500.Assembler.Models
{
	/// <summary>
	/// Configuration options for the ND-500 assembler
	/// </summary>
	public class AssemblerOptions
	{
		/// <summary>
		/// Generate listing file
		/// </summary>
		public bool GenerateListing { get; set; }

		/// <summary>
		/// Generate symbol table
		/// </summary>
		public bool GenerateSymbols { get; set; }

		/// <summary>
		/// Allow forward references
		/// </summary>
		public bool AllowForwardReferences { get; set; }

		/// <summary>
		/// Case sensitive symbols
		/// </summary>
		public bool CaseSensitive { get; set; }

		/// <summary>
		/// Optimize address codes (use short forms when possible)
		/// </summary>
		public bool OptimizeAddressCodes { get; set; }

		/// <summary>
		/// Base address for assembly (used for relative addressing)
		/// </summary>
		public uint BaseAddress { get; set; }

		public AssemblerOptions()
		{
			GenerateListing = false;
			GenerateSymbols = false;
			AllowForwardReferences = true;
			CaseSensitive = false;
			OptimizeAddressCodes = true;
			BaseAddress = 0;
		}
	}
}
