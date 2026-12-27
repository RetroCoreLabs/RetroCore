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
	/// Main API for ND-500 assembler
	/// Supports single-statement assembly for JSON test validation
	/// and full program assembly for complete source files
	/// </summary>
	public static class ND500Assembler
	{
		/// <summary>
		/// Assemble a single ND-500 assembly statement
		/// Used for JSON test validation and quick assembly operations
		/// </summary>
		/// <param name="assembly">Assembly statement (e.g., "W1 := 0x1234", "W1 + 0x10")</param>
		/// <returns>AssembledStatement with bytes and error information</returns>
		public static AssembledStatement AssembleSingleStatement(string assembly)
		{
			var result = new AssembledStatement
			{
				Assembly = assembly
			};

			try
			{
				// Parse the statement
				var parsed = ND500Parser.Parse(assembly);

				// Encode to machine code
				result.Bytes = ND500Encoder.Encode(parsed);
			}
			catch (ArgumentException ex)
			{
				result.Errors.Add(new AssemblerError(ex.Message, 0, 0, ErrorSeverity.Error));
			}
			catch (Exception ex)
			{
				result.Errors.Add(new AssemblerError(
					$"Unexpected error: {ex.Message}",
					0, 0, ErrorSeverity.Fatal));
			}

			return result;
		}

		/// <summary>
		/// Assemble multiple statements
		/// </summary>
		/// <param name="statements">Array of assembly statements</param>
		/// <returns>Array of assembled statements</returns>
		public static AssembledStatement[] AssembleStatements(string[] statements)
		{
			var results = new List<AssembledStatement>();

			foreach (var statement in statements)
			{
				if (string.IsNullOrWhiteSpace(statement))
					continue;

				results.Add(AssembleSingleStatement(statement));
			}

			return results.ToArray();
		}

		/// <summary>
		/// Validate that assembly text produces expected bytes
		/// Used for JSON test validation
		/// </summary>
		/// <param name="assembly">Assembly statement</param>
		/// <param name="expectedBytes">Expected machine code bytes</param>
		/// <returns>True if bytes match, false otherwise</returns>
		public static bool Validate(string assembly, byte[] expectedBytes)
		{
			var result = AssembleSingleStatement(assembly);

			if (!result.Success)
				return false;

			if (result.Bytes.Length != expectedBytes.Length)
				return false;

			for (int i = 0; i < result.Bytes.Length; i++)
			{
				if (result.Bytes[i] != expectedBytes[i])
					return false;
			}

			return true;
		}

		/// <summary>
		/// Validate and return detailed error information
		/// </summary>
		/// <param name="assembly">Assembly statement</param>
		/// <param name="expectedBytes">Expected machine code bytes</param>
		/// <param name="errorMessage">Detailed error message if validation fails</param>
		/// <returns>True if validation succeeds</returns>
		public static bool ValidateDetailed(string assembly, byte[] expectedBytes, out string errorMessage)
		{
			var result = AssembleSingleStatement(assembly);

			if (!result.Success)
			{
				errorMessage = $"Assembly failed: {string.Join("; ", result.Errors)}";
				return false;
			}

			if (result.Bytes.Length != expectedBytes.Length)
			{
				errorMessage = $"Length mismatch: expected {expectedBytes.Length} bytes, got {result.Bytes.Length} bytes\n" +
				              $"Expected: {BytesToHex(expectedBytes)}\n" +
				              $"Got:      {BytesToHex(result.Bytes)}";
				return false;
			}

			for (int i = 0; i < result.Bytes.Length; i++)
			{
				if (result.Bytes[i] != expectedBytes[i])
				{
					errorMessage = $"Byte mismatch at offset {i}: expected 0x{expectedBytes[i]:X2}, got 0x{result.Bytes[i]:X2}\n" +
					              $"Expected: {BytesToHex(expectedBytes)}\n" +
					              $"Got:      {BytesToHex(result.Bytes)}";
					return false;
				}
			}

			errorMessage = string.Empty;
			return true;
		}

		/// <summary>
		/// Convert byte array to hex string
		/// </summary>
		private static string BytesToHex(byte[] bytes)
		{
			return string.Join(" ", Array.ConvertAll(bytes, b => b.ToString("X2")));
		}

		/// <summary>
		/// Get all available instruction mnemonics
		/// </summary>
		public static IEnumerable<string> GetAvailableInstructions()
		{
			var mnemonics = new HashSet<string>();

			foreach (var instruction in OpcodeTable.Instructions)
			{
				mnemonics.Add(instruction.Mnemonic);
			}

			return mnemonics;
		}

		/// <summary>
		/// Get instruction info for a specific mnemonic
		/// </summary>
		public static InstructionDefinition[] GetInstructionInfo(string mnemonic)
		{
			var results = new List<InstructionDefinition>();

			foreach (var instruction in OpcodeTable.Instructions)
			{
				if (instruction.Mnemonic.Equals(mnemonic, StringComparison.OrdinalIgnoreCase))
				{
					results.Add(instruction);
				}
			}

			return results.ToArray();
		}
	}
}
