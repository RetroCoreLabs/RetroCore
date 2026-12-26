//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text.Json;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Framing
{
    /// <summary>
    /// Parses Content-Length-framed JSON bytes into the concrete
    /// <see cref="DapMessage"/> subclass matching the <c>"type"</c> discriminator
    /// (<c>"request"</c> → <see cref="DapRequest"/>, <c>"response"</c> → <see cref="DapResponse"/>,
    /// <c>"event"</c> → <see cref="DapEvent"/>). Also provides the symmetric
    /// <see cref="Serialize(DapMessage)"/> helper that serialises by runtime type
    /// so derived fields (<c>command</c>, <c>arguments</c>, <c>event</c>, ...) are
    /// emitted when the caller only has a <see cref="DapMessage"/> reference.
    /// </summary>
    public static class DapMessageParser
    {
        /// <summary>
        /// Serialise <paramref name="message"/> to UTF-8 JSON bytes using the
        /// runtime type — so derived-class fields are written even when the caller
        /// only sees the <see cref="DapMessage"/> base type. Pairs with
        /// <see cref="Parse(ReadOnlySpan{byte})"/>.
        /// </summary>
        public static byte[] Serialize(DapMessage message)
        {
            if (message == null) throw new ArgumentNullException(nameof(message));
            return JsonSerializer.SerializeToUtf8Bytes(message, message.GetType(), DapJsonOptions.Default);
        }

        /// <summary>
        /// Inspect the JSON, pick the concrete <see cref="DapMessage"/> subclass, and
        /// return it. Unknown types throw <see cref="FormatException"/>.
        /// </summary>
        public static DapMessage Parse(ReadOnlySpan<byte> body)
        {
            // Peek the "type" discriminator — cheaper than full deserialisation twice.
            string? type = PeekType(body);
            if (type == null) throw new FormatException("DAP message missing 'type' discriminator.");

            JsonSerializerOptions opts = DapJsonOptions.Default;
            switch (type)
            {
                case "request":
                    return JsonSerializer.Deserialize<DapRequest>(body, opts)
                        ?? throw new FormatException("Failed to deserialise DAP request.");
                case "response":
                    return JsonSerializer.Deserialize<DapResponse>(body, opts)
                        ?? throw new FormatException("Failed to deserialise DAP response.");
                case "event":
                    return JsonSerializer.Deserialize<DapEvent>(body, opts)
                        ?? throw new FormatException("Failed to deserialise DAP event.");
                default:
                    throw new FormatException("Unknown DAP message type: " + type);
            }
        }

        /// <summary>Overload that accepts a <see cref="byte"/> array.</summary>
        public static DapMessage Parse(byte[] body)
        {
            if (body == null) throw new ArgumentNullException(nameof(body));
            return Parse(new ReadOnlySpan<byte>(body));
        }

        private static string? PeekType(ReadOnlySpan<byte> body)
        {
            Utf8JsonReader reader = new Utf8JsonReader(body);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return null;

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject) return null;
                if (reader.TokenType != JsonTokenType.PropertyName) continue;

                if (reader.ValueTextEquals("type"))
                {
                    if (!reader.Read() || reader.TokenType != JsonTokenType.String) return null;
                    return reader.GetString();
                }
                reader.Skip();
            }
            return null;
        }
    }
}
