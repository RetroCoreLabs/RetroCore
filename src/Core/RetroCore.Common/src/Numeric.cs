//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text.RegularExpressions;

namespace RetroCore.Common
{
    /// <summary>
    /// Numeric parsing and formatting helpers tailored to retro-computing conventions
    /// (hex with $ or 0x prefix, octal with leading 0 or o prefix, explicit d-decimal prefix).
    /// </summary>
    public static class Numeric
    {
        #region Numeric Setting

        /// <summary>How numeric values should be formatted and parsed by the Num2Str / parser helpers.</summary>
        public enum NumericPresentation
        {
            /// <summary>
            /// Default.
            /// </summary>
            Default,

            /// <summary>
            /// 0xFFFF - Default, used in most 8-bit Emulators
            /// </summary>
            Hex,

            /// <summary>
            /// $FFFF - Used in Commodore Emulators
            /// </summary>
            CmbHex,

            /// <summary>
            /// 65535
            /// </summary>
            Decimal,

            /// <summary>
            /// 0177777 - Used in PDP Emulator
            /// </summary>
            Octal,

        };

        /// <summary>Process-wide default presentation used by overloads that don't take a presentation parameter.</summary>
        public static NumericPresentation currentNumericPresentation = NumericPresentation.Hex; // Default use hex
        #endregion

        #region Numeric Parsing

        /// <summary>Parses <paramref name="value"/> and returns the low 16 bits as a <see cref="UInt16"/>.</summary>
        /// <remarks>Returns <c>0xFFFF</c> on failure for backward compatibility with the legacy parser. New code should prefer <see cref="TryParseUInt32"/> which surfaces the failure explicitly.</remarks>
        /// <param name="value">String containing a numeric literal in any of the supported bases (decimal, <c>0x</c> hex, <c>0b</c> binary, <c>0o</c> octal).</param>
        /// <returns>Low 16 bits of the parsed value, or <c>0xFFFF</c> when <paramref name="value"/> cannot be parsed.</returns>
        public static UInt16 ParseShortValue(string value)
        {
            // Delegate to the non-obsolete parser to keep the zero-warning policy
            // (see PACKAGE-STANDARD.md §3 "Zero-Warning Policy" and §5.1).
            if (TryParseUInt32(value, out uint result))
            {
                return (UInt16)result;
            }
            return unchecked((UInt16)(-1));
        }

        /// <summary>
        /// Legacy parsing method - to be phased out and replaced with TryParseUInt32()
        ///
        /// DEPRECATED: Use TryParseUInt32() instead for reliable 32-bit parsing.
        /// This method has -1 vs $FFFFFFFF ambiguity issues and will be removed in future versions.
        /// </summary>
        [Obsolete("Use TryParseUInt32() instead for reliable 32-bit parsing. This method has -1 vs $FFFFFFFF ambiguity issues.")]
        public static int ParseIntValue(string value)
        {
            // Use the new TryParseUInt32 method to avoid code duplication
            if (TryParseUInt32(value, out uint result))
            {
                return (int)result; // Cast uint to int (will wrap for values > int.MaxValue)
            }
            else
            {
                return -1; // Return -1 on parsing failure (legacy behavior)
            }
        }

        /// <summary>
        /// Try to parse a string value into a 32-bit unsigned integer with proper retro system support
        /// </summary>
        /// <param name="value">String to parse (supports hex $DEADBEEF, 0xDEADBEEF, octal, decimal)</param>
        /// <param name="result">Parsed 32-bit unsigned value</param>
        /// <returns>True if parsing succeeded, false otherwise</returns>
        public static bool TryParseUInt32(string value, out uint result)
        {
            result = 0;

            if (string.IsNullOrWhiteSpace(value))
                return false;

            value = value.Trim();

            try
            {
                NumericPresentation numberPres = currentNumericPresentation;

                // See if we need to override current Numeric presentation
                if (value.StartsWith("0x") | value.StartsWith("0X"))
                {
                    numberPres = NumericPresentation.Hex;
                    value = value.Substring(2);
                }
                else if (value.StartsWith("d"))
                {
                    numberPres = NumericPresentation.Decimal;
                    value = value.Substring(1);
                }
                else if ((value.StartsWith('0')) || ((value.StartsWith('1')) && (value.Length == 6)))
                {
                    numberPres = NumericPresentation.Octal;
                }
                else if (value.StartsWith('o'))
                {
                    // Octal o012345
                    numberPres = NumericPresentation.Octal;
                    value = value.Substring(1);
                }
                else if (value.StartsWith('$'))
                {
                    numberPres = NumericPresentation.CmbHex;
                    value = value.Substring(1);
                }

                switch (numberPres)
                {
                    case NumericPresentation.Hex:
                    case NumericPresentation.CmbHex:
                        result = uint.Parse(value, System.Globalization.NumberStyles.HexNumber);
                        return true;

                    case NumericPresentation.Decimal:
                        result = uint.Parse(value);
                        return true;

                    case NumericPresentation.Octal:
                        result = Convert.ToUInt32(value, 8);
                        return true;

                    default:
                    case NumericPresentation.Default:
                        result = uint.Parse(value);
                        return true;
                }
            }
            catch (Exception)
            {
                result = 0;
                return false;
            }
        }

        #endregion

        #region Numeric Output


        /// <summary>Format <paramref name="n"/> using presentation <paramref name="p"/>. <paramref name="len"/> is the byte width (1/2/3/4/8), <paramref name="trim"/> strips leading zeros.</summary>
        public static string Num2Str(uint n, byte len, NumericPresentation p, bool trim)
        {
            return Num2StrUnsigned(n, len, p, trim);
        }

        /// <summary>Format <paramref name="n"/> using the current default presentation.</summary>
        public static string Num2Str(uint n, byte len = 4, bool trim = false)
        {
            return Num2StrUnsigned(n, len, currentNumericPresentation, trim);
        }


        /// <summary>Format a 16-bit unsigned value using the current default presentation.</summary>
        public static string Num2Str(ushort n, byte len = 4, bool trim = false)
        {
            return Num2Str(n, len, currentNumericPresentation, trim);
        }

        /// <summary>Format a signed 32-bit value using the current default presentation.</summary>
        public static string Num2Str(int n, byte len = 4, bool trim = false)
        {
            return Num2Str(n, len, currentNumericPresentation, trim);
        }

        /// <summary>Format a 64-bit unsigned value using the current default presentation.</summary>
        public static string Num2Str(ulong n, byte len = 8, bool trim = false)
        {
            return Num2StrUnsigned(n, len, currentNumericPresentation, trim);
        }

        /// <summary>
        /// Format unsigned 32-bit values without any negative sign handling
        /// </summary>
        private static string Num2StrUnsigned(uint n, byte len, NumericPresentation p, bool trim)
        {
            return Num2StrUnsigned((ulong)n, len, p, trim);
        }

        /// <summary>
        /// Format unsigned 64-bit values without any negative sign handling
        /// </summary>
        private static string Num2StrUnsigned(ulong n, byte len, NumericPresentation p, bool trim)
        {
            // Mask the value based on bit width to ensure proper unsigned behavior
            if (len == 1)
                n = (byte)n;
            else if (len == 2)
                n = (ushort)n;
            else if (len == 3)
                n = n & 0xFFFFFF; // 24-bit mask (3 bytes)
            else if (len == 4)
                n = (uint)n;
            // len == 8 keeps full ulong

            string strN = GetNumericStyle();

            switch (p)
            {
                case NumericPresentation.Hex:
                case NumericPresentation.CmbHex:
                    if (len == 3)
                    {
                        strN += $"{n:X6}"; // 3 bytes = 6 hex digits
                    }
                    else if (len == 4)
                    {
                        strN += $"{(uint)n:X8}";
                    }
                    else if (len == 8)
                    {
                        strN += $"{n:X16}";
                    }
                    else if (len == 2)
                    {
                        strN += $"{(ushort)n:X4}";
                    }
                    else
                    {
                        strN += $"{(byte)n:X2}";
                    }

                    if (trim)
                    {
                        strN = TrimLeadingZeros(strN);
                    }
                    break;

                case NumericPresentation.Decimal:
                    strN = n.ToString();
                    break;

                case NumericPresentation.Octal:
                    strN = Convert.ToString((long)n, 8);
                    int padLen = len == 8 ? 22 : (len == 4 ? 11 : (len == 3 ? 8 : (len == 2 ? 6 : 3)));
                    if (!trim)
                    {
                        strN = strN.PadLeft(padLen, '0');
                    }
                    break;

                default:
                    strN += n.ToString();
                    break;
            }

            return strN;
        }

        /// <summary>Format a signed 64-bit value with explicit sign handling (emits a leading "-" for negatives).</summary>
        public static string Num2Str(long n, byte len, NumericPresentation p, bool trim)
        {
            bool isNeg = false;
            if (len == 1)
                n = (sbyte)n;
            else if (len == 2)
                n = (short)n;
            else if (len == 4)
                n = (int)n;


            if (n < 0)
            {
                isNeg = true;
                n = -n;
            }


            string strN = GetNumericStyle();

            // cpu.Debugger.currentNumericPresentation
            switch (p)
            {
                case NumericPresentation.Hex:
                case NumericPresentation.CmbHex:
                    if (len == 4)
                    {
                        strN += $"{n:X4}";
                    }
                    else if (len == 8)
                    {
                        strN += $"{n:X8}";
                    }
                    else
                    {
                        strN += $"{n:X2}";
                    }

                    if (trim)
                    {
                        strN = TrimLeadingZeros(strN);
                    }

                    if (isNeg)
                        strN = $"-{strN}";
                    break;

                case NumericPresentation.Decimal:
                    strN = n.ToString();
                    if (isNeg)
                        strN = $"-{strN}";

                    break;

                case NumericPresentation.Octal:
                    strN = Convert.ToString(n, 8);
                    if (isNeg)
                        strN = $"-{strN}";
                    int padLen = 6;
                    if (len == 8)
                    {
                        padLen = 8;
                    }
                    if (!trim)
                    {
                        strN = strN.PadLeft(padLen, (char)'0');
                        strN = strN.PadRight(padLen + 1);
                    }
                    break;
            }

            if (trim)
                strN = strN.Trim();

            return strN;
        }

        private static string TrimLeadingZeros(string input)
        {
            // Use regex to replace leading zeros after $ or 0x
            string pattern = @"(\$|0x)0+(?=[1-9A-Fa-f])";
            string replacement = "$1";
            return Regex.Replace(input, pattern, replacement);
        }

        private static string GetNumericStyle()
        {
            switch (currentNumericPresentation)
            {
                case NumericPresentation.Hex:
                    return "0x";
                case NumericPresentation.CmbHex:
                    return "$";
                case NumericPresentation.Octal:
                    return "0";
                default:
                    return "";
            }
        }

        /// <summary>Formats <paramref name="val"/> as a signed decimal string, sign-extending from a <paramref name="size"/>-bit width.</summary>
        /// <remarks>Useful for displaying CPU register contents in the debugger when the natural interpretation is signed (e.g. an MC68K data register printed as <c>-1</c> rather than <c>0xFFFFFFFF</c>).</remarks>
        /// <param name="val">Raw bit pattern; only the low <paramref name="size"/> bits are read.</param>
        /// <param name="size">Bit width of the value: typically 8, 16, or 32.</param>
        /// <returns>Decimal string representation of the sign-extended value.</returns>
        public static string Num2SignedString(ulong val, byte size)
        {
            ulong filter = (uint)((1 << size) - 1);
            ulong signbit = (uint)(1 << size - 1);
            bool neg = false;
            // Limit the incoming value
            val &= filter;

            filter = (uint)((1 << size - 1) - 1);

            if (val == signbit)
            {
                neg = true;
            }
            else if ((val & signbit) != 0)
            {
                val = (0 - val) & filter;
                neg = true;
            }
            else
            {
                val &= filter;
            }

            long n = neg ? -1 * (long)val : (long)val;
            byte bytes = (byte)(size / 8);

            return Num2Str(n, bytes, currentNumericPresentation, true);



        }

        /// <summary>Formats <paramref name="value"/> as an unsigned integer masked to <paramref name="busBits"/> bits.</summary>
        /// <remarks>Not yet implemented — currently throws <see cref="NotImplementedException"/>. Tracked alongside <see cref="Num2SignedString"/> as the unsigned counterpart.</remarks>
        /// <param name="value">Raw bit pattern; only the low <paramref name="busBits"/> bits are read.</param>
        /// <param name="busBits">Width of the bus the value rides on, in bits.</param>
        /// <returns>Decimal string representation of the masked value.</returns>
        /// <exception cref="NotImplementedException">Always — the method is a placeholder.</exception>
        public static string Num2UnsignedString(ulong value, int busBits)
        {
            throw new NotImplementedException();
        }

        #endregion
    }
}
