//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using RetroCore.CPU.ND500.Assembler.Models;

namespace RetroCore.CPU.ND500.Assembler
{
	/// <summary>
	/// Full file assembler for ND-500 assembly language
	/// Handles multi-pass assembly with labels, directives, and forward references
	/// </summary>
	public static class ND500FileAssembler
	{
		public class MapEntry
		{
			public string FileName { get; set; } = "";
			public int LineNumber { get; set; }
			public char Section { get; set; }  // T=text, D=data, B=bss
			public ulong Address { get; set; }
			public string SegmentName { get; set; } = "";
			public string Label { get; set; } = "";
		}

		public class AssembledFile
		{
			public byte[] TextSection { get; set; } = Array.Empty<byte>();
			public byte[] DataSection { get; set; } = Array.Empty<byte>();
			public Dictionary<string, ulong> Symbols { get; set; } = new Dictionary<string, ulong>();
			public List<string> GlobalSymbols { get; set; } = new List<string>();
			public List<AssemblerError> Errors { get; set; } = new List<AssemblerError>();
			public List<MapEntry> MapEntries { get; set; } = new List<MapEntry>();
			public bool Success => Errors.Count == 0;
		}

		/// <summary>
		/// Assemble a complete ND-500 assembly file
		/// Supports labels, directives, and forward references
		/// </summary>
		public static AssembledFile AssembleFile(string sourceCode, string sourceFileName = "source.s")
		{
			var result = new AssembledFile();

			try
			{
				// Pass 1: Collect labels and process directives
				var lines = PreprocessSource(sourceCode);
				Pass1_CollectSymbols(lines, result);

				if (!result.Success)
					return result;

				// Pass 2: Assemble instructions with resolved symbols
				Pass2_AssembleCode(lines, result, sourceFileName);
			}
			catch (Exception ex)
			{
				result.Errors.Add(new AssemblerError($"Fatal error: {ex.Message}", 0, 0, ErrorSeverity.Fatal));
			}

			return result;
		}

		/// <summary>
		/// Generate MAP file content in nd500-as format
		/// Format: filename:line (SEG) -> address  # segment_name - label_name
		/// </summary>
		public static string GenerateMapFile(AssembledFile assembledFile, string outputFileName)
		{
			var sb = new System.Text.StringBuilder();

			// Write header
			sb.AppendLine($"; Map file for {outputFileName}");
			sb.AppendLine("; Format: filename:line (SEG) -> address (octal)  # segment_name - label_name");
			sb.AppendLine("; Only TEXT segment entries (executable code) included");
			sb.AppendLine(";");

			// Write entries (TEXT segment only, as per LINKER_MAP_FILE_COMPLETE.md)
			foreach (var entry in assembledFile.MapEntries)
			{
				if (entry.Section == 'T')  // Only TEXT segment
				{
					// Convert address to octal
					string octalAddr = Convert.ToString((long)entry.Address, 8).PadLeft(6, '0');

					if (!string.IsNullOrEmpty(entry.Label))
					{
						sb.AppendLine($"{entry.FileName}:{entry.LineNumber} ({entry.Section}) -> {octalAddr}  # {entry.SegmentName} - {entry.Label}");
					}
					else
					{
						sb.AppendLine($"{entry.FileName}:{entry.LineNumber} ({entry.Section}) -> {octalAddr}  # {entry.SegmentName}");
					}
				}
			}

			return sb.ToString();
		}

		private static List<SourceLine> PreprocessSource(string sourceCode)
		{
			var lines = new List<SourceLine>();
			var rawLines = sourceCode.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

			for (int i = 0; i < rawLines.Length; i++)
			{
				var line = rawLines[i];
				var lineNum = i + 1;

				// Remove comments (# style)
				var commentIndex = line.IndexOf('#');
				if (commentIndex >= 0)
					line = line.Substring(0, commentIndex);

				line = line.Trim();

				if (string.IsNullOrWhiteSpace(line))
					continue;

				lines.Add(new SourceLine
				{
					LineNumber = lineNum,
					Text = line,
					OriginalText = rawLines[i]
				});
			}

			return lines;
		}

		private static void Pass1_CollectSymbols(List<SourceLine> lines, AssembledFile result)
		{
			ulong textAddress = 0;
			ulong dataAddress = 0;
			bool inTextSection = true;

			foreach (var line in lines)
			{
				var text = line.Text;

				// Check for label (word followed by :, but not := operator)
				// Match labels like "_add:", "L12:", "LL0:" but not ":=" operator
				var labelMatch = Regex.Match(text, @"^(\w+):\s*(.*)$");
				if (labelMatch.Success)
				{
					var label = labelMatch.Groups[1].Value;
					var remainder = labelMatch.Groups[2].Value.Trim();

					// Label defined at current address
					var address = inTextSection ? textAddress : dataAddress;

					if (!result.Symbols.ContainsKey(label))
					{
						result.Symbols[label] = address;
					}

					// If there's code after the label, mark it for processing
					if (!string.IsNullOrWhiteSpace(remainder))
					{
						line.Text = remainder;
						text = line.Text;  // Update text variable for subsequent checks
					}
					else
					{
						line.IsLabelOnly = true;
						continue;
					}
				}

				// Process directives
				if (text.StartsWith("."))
				{
					if (text.StartsWith(".text"))
					{
						inTextSection = true;
						line.IsDirective = true;
					}
					else if (text.StartsWith(".data"))
					{
						inTextSection = false;
						line.IsDirective = true;
					}
					else if (text.StartsWith(".set"))
					{
						// .set SYMBOL, value
						var match = Regex.Match(text, @"\.set\s+(\w+)\s*,\s*(.+)", RegexOptions.IgnoreCase);
						if (match.Success)
						{
							var symbol = match.Groups[1].Value;
							var valueStr = match.Groups[2].Value.Trim();

							// Evaluate the value (could be expression or number)
							ulong value = ParseNumericValue(valueStr);
							result.Symbols[symbol] = value;
						}
						line.IsDirective = true;
					}
					else if (text.StartsWith(".globl"))
					{
						// .globl SYMBOL
						var match = Regex.Match(text, @"\.globl\s+(\w+)", RegexOptions.IgnoreCase);
						if (match.Success)
						{
							var symbol = match.Groups[1].Value;
							result.GlobalSymbols.Add(symbol);
						}
						line.IsDirective = true;
					}
					continue;
				}

				// Estimate instruction size for address calculation
				// This is a simplified estimate - real size depends on operands
				if (!line.IsDirective && !line.IsLabelOnly)
				{
					// Minimum instruction size is 1 byte (opcode)
					// Maximum is ~20 bytes (opcode + multiple operands with 5-byte addressing)
					// For now, use a conservative estimate
					var estimatedSize = EstimateInstructionSize(text);

					if (inTextSection)
						textAddress += estimatedSize;
					else
						dataAddress += estimatedSize;

					line.Address = inTextSection ? textAddress - estimatedSize : dataAddress - estimatedSize;
					line.Section = inTextSection ? "text" : "data";
				}
			}
		}

		private static void Pass2_AssembleCode(List<SourceLine> lines, AssembledFile result, string sourceFileName)
		{
			var textBytes = new List<byte>();
			var dataBytes = new List<byte>();
			bool inTextSection = true;
			ulong currentTextAddress = 0;
			ulong currentDataAddress = 0;
			string currentLabel = "";  // Track current function/label context

			foreach (var line in lines)
			{
				// Track current label for context
				if (line.IsLabelOnly)
				{
					// Extract label name from original text
					var labelMatch = Regex.Match(line.OriginalText, @"^(\w+):");
					if (labelMatch.Success)
					{
						currentLabel = labelMatch.Groups[1].Value;
					}
				}

				if (line.IsDirective || line.IsLabelOnly)
				{
					// Switch sections if needed
					if (line.Text.StartsWith(".text"))
						inTextSection = true;
					else if (line.Text.StartsWith(".data"))
						inTextSection = false;
					continue;
				}

				try
				{
					// Parse and encode instruction
					var parsed = ND500Parser.Parse(line.Text);
					var bytes = ND500Encoder.Encode(parsed, result.Symbols);

					ulong instructionAddress = inTextSection ? currentTextAddress : currentDataAddress;

					// Create map entry (only for TEXT segment as per LINKER_MAP_FILE_COMPLETE.md)
					if (inTextSection)
					{
						var mapEntry = new MapEntry
						{
							FileName = sourceFileName,
							LineNumber = line.LineNumber,
							Section = 'T',  // TEXT segment
							Address = instructionAddress,
							SegmentName = "TEXT",
							Label = currentLabel
						};
						result.MapEntries.Add(mapEntry);
					}

					if (inTextSection)
					{
						textBytes.AddRange(bytes);
						currentTextAddress += (ulong)bytes.Length;
					}
					else
					{
						dataBytes.AddRange(bytes);
						currentDataAddress += (ulong)bytes.Length;
					}
				}
				catch (Exception ex)
				{
					result.Errors.Add(new AssemblerError(
						$"{ex.Message}",
						line.LineNumber,
						0,
						ErrorSeverity.Error));
				}
			}

			result.TextSection = textBytes.ToArray();
			result.DataSection = dataBytes.ToArray();
		}

		private static ulong ParseNumericValue(string valueStr)
		{
			valueStr = valueStr.Trim();

			// Hex: 0x... or $...
			if (valueStr.StartsWith("0x") || valueStr.StartsWith("0X"))
				return Convert.ToUInt64(valueStr.Substring(2), 16);

			if (valueStr.StartsWith("$"))
			{
				// Could be $123 (hex) or $SYMBOL (will fail, caller should handle)
				var hexPart = valueStr.Substring(1);
				if (ulong.TryParse(hexPart, System.Globalization.NumberStyles.HexNumber, null, out ulong hexVal))
					return hexVal;

				// It's a symbol, not a number - throw meaningful error
				throw new ArgumentException($"Expected numeric value, got symbol: {valueStr}");
			}

			// Decimal
			if (ulong.TryParse(valueStr, out ulong decVal))
				return decVal;

			// Not a valid number
			throw new ArgumentException($"Invalid numeric value: {valueStr}");
		}

		private static ulong EstimateInstructionSize(string instruction)
		{
			// Simple heuristic:
			// - No operands: 1-2 bytes
			// - One operand: 2-7 bytes
			// - Two operands: 3-12 bytes
			// - Three operands: 4-17 bytes
			//
			// Note: This is an estimate for address calculation in Pass 1
			// Actual sizes will be determined in Pass 2 when encoding

			var operandCount = instruction.Count(c => c == ',') + 1;

			if (!instruction.Contains(' '))
				return 1; // No operands (e.g., "ret")

			// Conservative estimate - use maximum likely size
			// This ensures forward references have high enough addresses
			return (ulong)(1 + operandCount * 6);
		}

		private class SourceLine
		{
			public int LineNumber { get; set; }
			public string Text { get; set; } = "";
			public string OriginalText { get; set; } = "";
			public bool IsDirective { get; set; }
			public bool IsLabelOnly { get; set; }
			public ulong Address { get; set; }
			public string Section { get; set; } = "text";
		}
	}
}
