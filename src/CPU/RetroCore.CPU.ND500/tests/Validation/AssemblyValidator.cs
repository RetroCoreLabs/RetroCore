//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace RetroCore.CPU.ND500.Tests.Validation
{
    /// <summary>
    /// Validates ND-500 assembly syntax against the nd500-as assembler via WSL.
    ///
    /// Usage:
    /// - Use ValidateSingle() for single instruction validation
    /// - Use ValidateBatch() for multiple instructions
    /// - Use IsInstructionCompatible() to check if nd500-as supports the syntax
    ///
    /// Note: Some instructions have syntax differences between C# assembler and nd500-as.
    /// The validator tracks these and returns appropriate results.
    /// </summary>
    public class AssemblyValidator
    {
        /// <summary>
        /// Instructions known to be incompatible with nd500-as syntax.
        /// These will be skipped during validation with a SKIPPED result.
        /// </summary>
        private static readonly HashSet<string> IncompatibleInstructions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "call",
            "callg",
            // Add more as discovered
        };

        /// <summary>
        /// Instructions that require special syntax translation.
        /// Key: C# assembler mnemonic, Value: nd500-as syntax pattern
        /// </summary>
        private static readonly Dictionary<string, string> SyntaxTranslations = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // INCR/DECR: C# uses "W1 INCR", nd500-as uses "w incr i1"
            // These need runtime translation based on register
        };

        /// <summary>
        /// Result of assembly validation
        /// </summary>
        public class ValidationResult
        {
            public bool Success { get; set; }
            public bool Skipped { get; set; }
            public string Assembly { get; set; } = string.Empty;
            public string? ErrorMessage { get; set; }
            public byte[]? Bytes { get; set; }
            public string? SkipReason { get; set; }

            public static ValidationResult Ok(string assembly, byte[]? bytes)
            {
                return new ValidationResult
                {
                    Success = true,
                    Skipped = false,
                    Assembly = assembly,
                    Bytes = bytes
                };
            }

            public static ValidationResult Failed(string assembly, string? error)
            {
                return new ValidationResult
                {
                    Success = false,
                    Skipped = false,
                    Assembly = assembly,
                    ErrorMessage = error ?? "Unknown error"
                };
            }

            public static ValidationResult Skip(string assembly, string reason)
            {
                return new ValidationResult
                {
                    Success = true, // Treat skip as success for test purposes
                    Skipped = true,
                    Assembly = assembly,
                    SkipReason = reason
                };
            }
        }

        /// <summary>
        /// Check if an instruction mnemonic is compatible with nd500-as
        /// </summary>
        public static bool IsInstructionCompatible(string mnemonic)
        {
            if (string.IsNullOrEmpty(mnemonic)) return false;

            // Extract mnemonic from assembly string if needed
            var parts = mnemonic.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return false;

            // Check first token and second token for mnemonic
            string mnemonicToCheck = parts[0];
            if (parts.Length > 1 && IsRegisterOrDataType(parts[0]))
            {
                mnemonicToCheck = parts[1];
            }

            return !IncompatibleInstructions.Contains(mnemonicToCheck);
        }

        private static bool IsRegisterOrDataType(string token)
        {
            token = token.ToUpperInvariant();
            return token.StartsWith("W") || token.StartsWith("I") ||
                   token.StartsWith("A") || token.StartsWith("E") ||
                   token.StartsWith("F") || token.StartsWith("H") ||
                   token.StartsWith("BY") || token == "B" || token == "L";
        }

        /// <summary>
        /// Convert C# assembler syntax to nd500-as syntax
        /// </summary>
        public static string TranslateToNd500AsSyntax(string csharpAssembly)
        {
            if (string.IsNullOrEmpty(csharpAssembly)) return csharpAssembly;

            // Convert to lowercase (nd500-as requirement)
            string translated = csharpAssembly.ToLowerInvariant();

            // Replace $ decimal prefix with nothing (nd500-as uses raw numbers)
            // $ in ND500 means decimal, nd500-as uses decimal by default
            translated = translated.Replace("$", "");

            return translated;
        }

        /// <summary>
        /// Validate a single assembly instruction against nd500-as
        /// </summary>
        public static ValidationResult ValidateSingle(string assembly)
        {
            if (string.IsNullOrWhiteSpace(assembly))
            {
                return ValidationResult.Failed(assembly, "Empty assembly string");
            }

            // Check for incompatible instructions
            if (!IsInstructionCompatible(assembly))
            {
                return ValidationResult.Skip(assembly, "Instruction not compatible with nd500-as syntax");
            }

            // Translate syntax
            string translated = TranslateToNd500AsSyntax(assembly);

            try
            {
                var result = RunNd500As(translated);
                if (result.Success)
                {
                    return ValidationResult.Ok(assembly, result.Bytes);
                }
                else
                {
                    return ValidationResult.Failed(assembly, result.ErrorMessage);
                }
            }
            catch (Exception ex)
            {
                return ValidationResult.Failed(assembly, $"Exception during validation: {ex.Message}");
            }
        }

        /// <summary>
        /// Validate multiple assembly instructions
        /// </summary>
        public static List<ValidationResult> ValidateBatch(IEnumerable<string> assemblies)
        {
            var results = new List<ValidationResult>();
            foreach (var asm in assemblies)
            {
                results.Add(ValidateSingle(asm));
            }
            return results;
        }

        /// <summary>
        /// Run nd500-as assembler via WSL and return results
        /// </summary>
        private static (bool Success, byte[]? Bytes, string? ErrorMessage) RunNd500As(string assembly)
        {
            // Create temp file path (use WSL-accessible path)
            string tempId = Guid.NewGuid().ToString("N").Substring(0, 8);
            string wslInputPath = $"/tmp/nd500_test_{tempId}.s";
            string wslOutputPath = $"/tmp/nd500_test_{tempId}.o";

            // Build WSL command
            string command = $"wsl -e bash -c \"echo '{EscapeForBash(assembly)}' > {wslInputPath} && nd500-as {wslInputPath} -o {wslOutputPath} 2>&1; echo EXIT_CODE:$?\"";

            var processInfo = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c {command}",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            string output;
            string error;

            using (var process = Process.Start(processInfo))
            {
                output = process.StandardOutput.ReadToEnd();
                error = process.StandardError.ReadToEnd();
                process.WaitForExit(30000); // 30 second timeout
            }

            // Parse output
            bool hasError = output.Contains("Fatal:") || output.Contains("Error:");
            int exitCode = 0;

            int exitCodeIdx = output.IndexOf("EXIT_CODE:");
            if (exitCodeIdx >= 0)
            {
                var exitCodeStr = output.Substring(exitCodeIdx + 10).Trim();
                int.TryParse(exitCodeStr.Split('\n')[0], out exitCode);
            }

            if (hasError)
            {
                // Extract error message
                int fatalIdx = output.IndexOf("Fatal:");
                string errorMsg = fatalIdx >= 0
                    ? output.Substring(fatalIdx).Split('\n')[0].Trim()
                    : output;
                return (false, null, errorMsg);
            }

            // Try to read output file bytes via xxd
            string xxdCommand = $"wsl -e bash -c \"xxd -p {wslOutputPath} 2>/dev/null | tr -d '\\n'; rm -f {wslInputPath} {wslOutputPath}\"";

            var xxdProcessInfo = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c {xxdCommand}",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            string hexOutput;
            using (var process = Process.Start(xxdProcessInfo))
            {
                hexOutput = process.StandardOutput.ReadToEnd().Trim();
                process.WaitForExit(10000);
            }

            byte[] bytes = null;
            if (!string.IsNullOrEmpty(hexOutput))
            {
                bytes = HexStringToBytes(hexOutput);
            }

            return (true, bytes, null);
        }

        private static string EscapeForBash(string input)
        {
            // Escape single quotes for bash
            return input.Replace("'", "'\\''");
        }

        private static byte[] HexStringToBytes(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return null;

            // Remove any whitespace
            hex = hex.Replace(" ", "").Replace("\n", "").Replace("\r", "");

            if (hex.Length % 2 != 0)
            {
                hex = "0" + hex; // Pad if odd length
            }

            byte[] bytes = new byte[hex.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            }
            return bytes;
        }

        /// <summary>
        /// Extract instruction bytes from nd500-as object file.
        /// The object file has a 32-byte header, code starts at offset 0x20.
        /// </summary>
        public static byte[] ExtractInstructionBytes(byte[] objectFile, int expectedLength = 0)
        {
            if (objectFile == null || objectFile.Length < 0x20)
            {
                return null;
            }

            // Skip header (32 bytes), extract code section
            int codeStart = 0x20;
            int codeLength = objectFile.Length - codeStart;

            // If expected length specified, use it
            if (expectedLength > 0 && expectedLength <= codeLength)
            {
                codeLength = expectedLength;
            }

            // Remove trailing metadata (typically "0400 0000" pattern)
            // Look for actual instruction end
            while (codeLength > 0 && objectFile[codeStart + codeLength - 1] == 0)
            {
                codeLength--;
            }

            byte[] code = new byte[codeLength];
            Array.Copy(objectFile, codeStart, code, 0, codeLength);
            return code;
        }
    }
}
