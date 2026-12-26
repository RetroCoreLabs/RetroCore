//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Serialization
{
    /// <summary>
    /// Generic <see cref="JsonConverter{T}"/> that serializes an enum as its
    /// <see cref="EnumMemberAttribute.Value"/> wire string when one is declared, and
    /// falls back to the enum member name otherwise. Round-trips both simple enums
    /// (as a single string) and <c>[Flags]</c> enums (as a <c>string[]</c> array —
    /// the representation DAP uses for <c>VariablePresentationHint.attributes</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The converter caches the enum ↔ string lookup in two static read-only arrays
    /// populated by the static constructor, so the hot path for both read and write
    /// is an array index loop, not reflection.
    /// </para>
    /// <para>
    /// Register once via <see cref="JsonStringEnumConverterWithValueFactory"/> on a
    /// <see cref="JsonSerializerOptions"/> instance, or apply per-enum with
    /// <c>[JsonConverter(typeof(JsonStringEnumConverterWithValue{TEnum}))]</c>.
    /// </para>
    /// </remarks>
    /// <typeparam name="TEnum">The enum type.</typeparam>
    public sealed class JsonStringEnumConverterWithValue<TEnum> : JsonConverter<TEnum>
        where TEnum : struct, Enum
    {
        private static readonly TEnum[] s_values;
        private static readonly string[] s_wireStrings;
        private static readonly Dictionary<string, TEnum> s_stringToEnum;
        private static readonly bool s_isFlags;

        static JsonStringEnumConverterWithValue()
        {
            Type t = typeof(TEnum);
            s_isFlags = t.IsDefined(typeof(FlagsAttribute), inherit: false);

            TEnum[] values = (TEnum[])Enum.GetValues(t);
            string[] wire = new string[values.Length];
            Dictionary<string, TEnum> reverse = new Dictionary<string, TEnum>(values.Length, StringComparer.Ordinal);

            for (int i = 0; i < values.Length; i++)
            {
                TEnum v = values[i];
                string name = Enum.GetName(t, v) ?? v.ToString();
                FieldInfo? field = t.GetField(name, BindingFlags.Public | BindingFlags.Static);
                string w = name;
                if (field != null)
                {
                    EnumMemberAttribute? attr = (EnumMemberAttribute?)field.GetCustomAttribute(typeof(EnumMemberAttribute), inherit: false);
                    if (attr != null && attr.Value != null)
                    {
                        w = attr.Value;
                    }
                }
                wire[i] = w;
                reverse[w] = v;
            }

            s_values = values;
            s_wireStrings = wire;
            s_stringToEnum = reverse;
        }

        /// <inheritdoc/>
        public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (s_isFlags && reader.TokenType == JsonTokenType.StartArray)
            {
                long acc = 0;
                reader.Read();
                while (reader.TokenType != JsonTokenType.EndArray)
                {
                    if (reader.TokenType == JsonTokenType.String)
                    {
                        string? s = reader.GetString();
                        if (s != null && s_stringToEnum.TryGetValue(s, out TEnum flagValue))
                        {
                            acc |= Convert.ToInt64(flagValue);
                        }
                    }
                    reader.Read();
                }
                return (TEnum)Enum.ToObject(typeof(TEnum), acc);
            }

            if (reader.TokenType == JsonTokenType.String)
            {
                string? str = reader.GetString();
                if (str != null && s_stringToEnum.TryGetValue(str, out TEnum result))
                {
                    return result;
                }
            }
            return default;
        }

        /// <inheritdoc/>
        public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options)
        {
            if (s_isFlags)
            {
                writer.WriteStartArray();
                long raw = Convert.ToInt64(value);
                for (int i = 0; i < s_values.Length; i++)
                {
                    long flagRaw = Convert.ToInt64(s_values[i]);
                    if (flagRaw == 0) continue;
                    if ((raw & flagRaw) == flagRaw)
                    {
                        writer.WriteStringValue(s_wireStrings[i]);
                    }
                }
                writer.WriteEndArray();
                return;
            }

            for (int i = 0; i < s_values.Length; i++)
            {
                if (EqualityComparer<TEnum>.Default.Equals(s_values[i], value))
                {
                    writer.WriteStringValue(s_wireStrings[i]);
                    return;
                }
            }

            writer.WriteStringValue(value.ToString());
        }
    }
}
