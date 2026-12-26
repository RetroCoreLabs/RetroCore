//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Serialization
{
    /// <summary>
    /// <see cref="JsonConverterFactory"/> that applies
    /// <see cref="JsonStringEnumConverterWithValue{TEnum}"/> to every enum type the
    /// serializer encounters. Register once on a <see cref="JsonSerializerOptions"/>
    /// via <c>options.Converters.Add(new JsonStringEnumConverterWithValueFactory());</c>
    /// to avoid having to decorate every enum with an explicit
    /// <c>[JsonConverter]</c> attribute.
    /// </summary>
    public sealed class JsonStringEnumConverterWithValueFactory : JsonConverterFactory
    {
        /// <inheritdoc/>
        public override bool CanConvert(Type typeToConvert)
        {
            if (typeToConvert == null) return false;
            return typeToConvert.IsEnum;
        }

        /// <inheritdoc/>
        public override JsonConverter? CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        {
            if (typeToConvert == null || !typeToConvert.IsEnum) return null;
            Type converterType = typeof(JsonStringEnumConverterWithValue<>).MakeGenericType(typeToConvert);
            return (JsonConverter?)Activator.CreateInstance(converterType);
        }
    }
}
