//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Serialization
{
    /// <summary>
    /// Reads a field that is a whole number or a text, and keeps it as text. Written as text.
    /// </summary>
    public sealed class NumberOrTextConverter : JsonConverter<string>
    {
        /// <inheritdoc/>
        public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String) return reader.GetString();
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetUInt64(out ulong number))
            {
                return number.ToString(CultureInfo.InvariantCulture);
            }
            throw new JsonException("A whole number or a text is expected here.");
        }

        /// <inheritdoc/>
        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
    }
}
