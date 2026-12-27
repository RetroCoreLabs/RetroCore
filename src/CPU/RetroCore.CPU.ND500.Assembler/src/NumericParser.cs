//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.ND500.Assembler
{
	/// <summary>
	/// Centralized numeric parsing for ND-500 assembler
	/// Defaults to DECIMAL (unlike RetroCore.Common.Numeric which defaults to hex)
	/// </summary>
	internal static class NumericParser
	{
		/// <summary>
		/// Parse numeric value (decimal, hex, octal, floating point) - DEFAULTS TO DECIMAL
		/// Supports negative values (converted to two's complement representation)
		/// Floating point values are converted to IEEE 754 single precision bit representation
		/// </summary>
		/// <param name="numStr">Numeric string to parse</param>
		/// <returns>Parsed value as ulong</returns>
		/// <exception cref="FormatException">If parsing fails</exception>
		public static ulong ParseNumeric(string numStr)
		{
			numStr = numStr?.Trim() ?? string.Empty;

			// Strip $ prefix (absolute addressing marker)
			if (numStr.StartsWith("$"))
				numStr = numStr.Substring(1);

			// Hex: 0x123, 0X123
			if (numStr.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
			{
				return Convert.ToUInt64(numStr.Substring(2), 16);
			}

			// Floating point: contains '.' or 'E'/'e' (scientific notation)
			if (numStr.Contains(".") || numStr.Contains("E") || numStr.Contains("e"))
			{
				// Parse as double, convert to single precision, get IEEE 754 bit representation
				double doubleValue = double.Parse(numStr, System.Globalization.CultureInfo.InvariantCulture);
				float floatValue = (float)doubleValue;
				byte[] bytes = BitConverter.GetBytes(floatValue);
				uint bits = BitConverter.ToUInt32(bytes, 0);
				return bits;
			}

			// Octal: 0123 (leading zero, not followed by 'x')
			if (numStr.StartsWith("0") && numStr.Length > 1 && numStr[1] != 'x')
			{
				return Convert.ToUInt64(numStr, 8);
			}

			// Decimal (default) - handle negative values for displacements/offsets
			if (numStr.StartsWith("-"))
			{
				// Parse as signed, then convert to unsigned representation (two's complement)
				long signedValue = long.Parse(numStr);
				return (ulong)signedValue;
			}

			return ulong.Parse(numStr);
		}
	}
}
