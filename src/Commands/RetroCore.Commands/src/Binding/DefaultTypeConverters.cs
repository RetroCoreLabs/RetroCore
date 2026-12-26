//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.IO;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Parsing;

namespace RetroCore.Commands.Binding
{
    /// <summary>
    /// String pass-through converter.
    /// </summary>
    public sealed class StringTypeConverter : ITypeConverter
    {
        /// <inheritdoc/>
        public bool CanConvert(ParameterType pt, Type clrType) => clrType == typeof(string);

        /// <inheritdoc/>
        public bool TryConvert(object? raw, Type targetType, out object? value, out string? error)
        {
            value = raw == null ? null : raw.ToString();
            error = null;
            return true;
        }
    }

    /// <summary>
    /// Converts to <see cref="int"/> / <see cref="long"/> using a supplied
    /// <see cref="INumericParser"/>. Passes through when the raw value is
    /// already an integer.
    /// </summary>
    public sealed class IntegerTypeConverter : ITypeConverter
    {
        private readonly INumericParser _numericParser;

        /// <summary>Construct with the numeric parser to use.</summary>
        /// <param name="numericParser">Numeric literal parser (hex/dec/oct/bin).</param>
        public IntegerTypeConverter(INumericParser numericParser)
        {
            _numericParser = numericParser ?? throw new ArgumentNullException(nameof(numericParser));
        }

        /// <inheritdoc/>
        public bool CanConvert(ParameterType pt, Type clrType)
        {
            return clrType == typeof(int) || clrType == typeof(long)
                || clrType == typeof(short) || clrType == typeof(byte)
                || clrType == typeof(uint) || clrType == typeof(ulong)
                || clrType == typeof(ushort) || clrType == typeof(sbyte);
        }

        /// <inheritdoc/>
        public bool TryConvert(object? raw, Type targetType, out object? value, out string? error)
        {
            if (raw is null)
            {
                value = null;
                error = "Value is null";
                return false;
            }

            long parsed;
            if (raw is string text)
            {
                if (!_numericParser.TryParseInt64(text, out parsed, out error))
                {
                    value = null;
                    return false;
                }
            }
            else if (raw is long l) { parsed = l; }
            else if (raw is int iv) { parsed = iv; }
            else if (raw is short sv) { parsed = sv; }
            else if (raw is byte bv) { parsed = bv; }
            else if (raw is uint uv) { parsed = uv; }
            else if (raw is ulong ul)
            {
                if (ul > (ulong)long.MaxValue)
                {
                    value = null;
                    error = "Value exceeds Int64 range";
                    return false;
                }
                parsed = (long)ul;
            }
            else
            {
                value = null;
                error = "Cannot convert " + raw.GetType().Name + " to integer";
                return false;
            }

            try
            {
                value = Convert.ChangeType(parsed, targetType, CultureInfo.InvariantCulture);
                error = null;
                return true;
            }
            catch (OverflowException)
            {
                value = null;
                error = "Value " + parsed.ToString(CultureInfo.InvariantCulture) + " is out of range for " + targetType.Name;
                return false;
            }
        }
    }

    /// <summary>Converts to <see cref="double"/> / <see cref="float"/>.</summary>
    public sealed class FloatTypeConverter : ITypeConverter
    {
        /// <inheritdoc/>
        public bool CanConvert(ParameterType pt, Type clrType)
            => clrType == typeof(double) || clrType == typeof(float) || clrType == typeof(decimal);

        /// <inheritdoc/>
        public bool TryConvert(object? raw, Type targetType, out object? value, out string? error)
        {
            if (raw is null) { value = null; error = "Value is null"; return false; }
            if (raw is string text)
            {
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
                {
                    value = null;
                    error = "Invalid floating-point literal: " + text;
                    return false;
                }
                try
                {
                    value = Convert.ChangeType(parsed, targetType, CultureInfo.InvariantCulture);
                    error = null;
                    return true;
                }
                catch (OverflowException)
                {
                    value = null;
                    error = "Value out of range for " + targetType.Name;
                    return false;
                }
            }
            try
            {
                value = Convert.ChangeType(raw, targetType, CultureInfo.InvariantCulture);
                error = null;
                return true;
            }
            catch (Exception ex) when (ex is InvalidCastException || ex is FormatException)
            {
                value = null;
                error = "Cannot convert " + raw.GetType().Name + " to " + targetType.Name;
                return false;
            }
        }
    }

    /// <summary>
    /// Converts to <see cref="bool"/>. Accepts the strings
    /// <c>true/false/yes/no/on/off/1/0</c> case-insensitively, and passes
    /// through when the raw value is already boolean.
    /// </summary>
    public sealed class BoolTypeConverter : ITypeConverter
    {
        /// <inheritdoc/>
        public bool CanConvert(ParameterType pt, Type clrType) => clrType == typeof(bool);

        /// <inheritdoc/>
        public bool TryConvert(object? raw, Type targetType, out object? value, out string? error)
        {
            if (raw is bool b) { value = b; error = null; return true; }
            if (raw == null) { value = true; error = null; return true; } // bare flag
            string? text = raw as string ?? raw.ToString();
            if (text == null) { value = null; error = "Null boolean value"; return false; }
            string norm = text.Trim().ToLowerInvariant();
            switch (norm)
            {
                case "true":
                case "yes":
                case "on":
                case "1":
                    value = true; error = null; return true;
                case "false":
                case "no":
                case "off":
                case "0":
                    value = false; error = null; return true;
                default:
                    value = null;
                    error = "Invalid boolean literal: " + text;
                    return false;
            }
        }
    }

    /// <summary>
    /// Converts to any <see cref="Enum"/> type by name (case-insensitive) or
    /// by underlying integer value.
    /// </summary>
    public sealed class EnumTypeConverter : ITypeConverter
    {
        /// <inheritdoc/>
        public bool CanConvert(ParameterType pt, Type clrType) => clrType.IsEnum;

        /// <inheritdoc/>
        public bool TryConvert(object? raw, Type targetType, out object? value, out string? error)
        {
            if (raw == null) { value = null; error = "Enum value is null"; return false; }
            if (raw.GetType() == targetType) { value = raw; error = null; return true; }
            string? text = raw as string ?? raw.ToString();
            if (text == null) { value = null; error = "Null enum value"; return false; }
            try
            {
                value = Enum.Parse(targetType, text, ignoreCase: true);
                error = null;
                return true;
            }
            catch (ArgumentException)
            {
                value = null;
                error = "Invalid value '" + text + "' for enum " + targetType.Name;
                return false;
            }
        }
    }

    /// <summary>Converts a path string to <see cref="FileInfo"/>.</summary>
    public sealed class FileInfoTypeConverter : ITypeConverter
    {
        /// <inheritdoc/>
        public bool CanConvert(ParameterType pt, Type clrType) => clrType == typeof(FileInfo);

        /// <inheritdoc/>
        public bool TryConvert(object? raw, Type targetType, out object? value, out string? error)
        {
            if (raw is FileInfo fi) { value = fi; error = null; return true; }
            string? text = raw as string;
            if (text == null) { value = null; error = "Expected a file path"; return false; }
            try
            {
                value = new FileInfo(text);
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                value = null;
                error = "Invalid file path: " + ex.Message;
                return false;
            }
        }
    }

    /// <summary>Converts a path string to <see cref="DirectoryInfo"/>.</summary>
    public sealed class DirectoryInfoTypeConverter : ITypeConverter
    {
        /// <inheritdoc/>
        public bool CanConvert(ParameterType pt, Type clrType) => clrType == typeof(DirectoryInfo);

        /// <inheritdoc/>
        public bool TryConvert(object? raw, Type targetType, out object? value, out string? error)
        {
            if (raw is DirectoryInfo di) { value = di; error = null; return true; }
            string? text = raw as string;
            if (text == null) { value = null; error = "Expected a directory path"; return false; }
            try
            {
                value = new DirectoryInfo(text);
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                value = null;
                error = "Invalid directory path: " + ex.Message;
                return false;
            }
        }
    }
}
