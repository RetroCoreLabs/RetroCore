//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json;
using System.Text.Json.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Serialization
{
    /// <summary>
    /// Canonical <see cref="JsonSerializerOptions"/> used by every DAP serializer in
    /// the ecosystem. Built once, frozen, shared. Prefer <see cref="Default"/> over
    /// constructing new options per serialize call — doing so avoids the
    /// well-known System.Text.Json metadata-cache penalty.
    /// </summary>
    /// <remarks>
    /// Configured with:
    /// <list type="bullet">
    ///   <item><description><see cref="JsonNamingPolicy.CamelCase"/> — matches the DAP spec ("setBreakpoints", not "SetBreakpoints")</description></item>
    ///   <item><description>Null properties omitted — DAP treats a missing field and a null field as equivalent, so the wire stays lean</description></item>
    ///   <item><description><see cref="JsonStringEnumConverterWithValueFactory"/> applied globally — every enum honours <c>[EnumMember(Value=...)]</c></description></item>
    ///   <item><description><see cref="JsonSerializerOptions.WriteIndented"/> = false — single-line JSON is what Content-Length framing expects</description></item>
    /// </list>
    /// </remarks>
    public static class DapJsonOptions
    {
        /// <summary>The default shared, frozen options instance.</summary>
        public static JsonSerializerOptions Default { get; } = CreateDefault();

        /// <summary>Builds a fresh, unfrozen <see cref="JsonSerializerOptions"/> instance matching the <see cref="Default"/> configuration.</summary>
        /// <remarks>Use when a caller needs to add case-specific converters without mutating the shared default options.</remarks>
        /// <returns>A new options instance with the standard DAP converters wired in; the caller is free to mutate it.</returns>
        public static JsonSerializerOptions CreateDefault()
        {
            JsonSerializerOptions opts = new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
                WriteIndented = false,
                PropertyNameCaseInsensitive = false,
            };
            opts.Converters.Add(new JsonStringEnumConverterWithValueFactory());
            return opts;
        }
    }
}
