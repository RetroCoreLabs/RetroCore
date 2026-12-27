//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Linq;

namespace RetroCore.CPU.ND500.Assembler.Models
{
	/// <summary>
	/// Result of assembling a single ND-500 assembly statement
	/// Used for JSON test validation and quick assembly operations
	/// </summary>
	public class AssembledStatement
	{
		/// <summary>
		/// Original assembly syntax
		/// Example: "W1 := 0x12345678", "W1 + 0x10", "COMP W1, 0xFF"
		/// </summary>
		public string Assembly { get; set; }

		/// <summary>
		/// Generated machine code bytes (little-endian)
		/// </summary>
		public byte[] Bytes { get; set; }

		/// <summary>
		/// Length of instruction in bytes
		/// </summary>
		public int Length => Bytes?.Length ?? 0;

		/// <summary>
		/// Errors encountered during assembly
		/// Empty list means successful assembly
		/// </summary>
		public List<AssemblerError> Errors { get; set; }

		/// <summary>
		/// True if assembly succeeded without errors
		/// </summary>
		public bool Success => Errors == null || Errors.Count == 0;

		/// <summary>
		/// Hex dump of instruction bytes for debugging
		/// Example: "0C CF 34 12 00 00"
		/// </summary>
		public string HexDump => Bytes == null ? "" : string.Join(" ", Bytes.Select(b => b.ToString("X2")));

		public AssembledStatement()
		{
			Assembly = string.Empty;
			Bytes = System.Array.Empty<byte>();
			Errors = new List<AssemblerError>();
		}

		/// <summary>
		/// Implicit conversion to byte[] for backward compatibility
		/// Allows: byte[] bytes = assembled;
		/// </summary>
		public static implicit operator byte[](AssembledStatement statement) => statement?.Bytes ?? System.Array.Empty<byte>();

		public override string ToString() => $"{Assembly} → [{HexDump}]";
	}
}
