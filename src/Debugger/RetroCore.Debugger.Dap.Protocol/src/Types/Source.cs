//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Types
{
    /// <summary>
    /// Reference to a source file. Either <see cref="Path"/> (real filesystem path)
    /// or <see cref="SourceReference"/> (opaque adapter handle for in-memory / VM
    /// sources) identifies the source — clients call the <c>source</c> request
    /// with the reference when <see cref="Path"/> is unavailable.
    /// </summary>
    [DapWireType("Type")]
    public class Source
    {
        /// <summary>Short display name (e.g., <c>"main.c"</c>).</summary>
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        /// <summary>Filesystem path, if any.</summary>
        [JsonPropertyName("path")]
        public string? Path { get; set; }

        /// <summary>Opaque handle used by the <c>source</c> request when <see cref="Path"/> is null.</summary>
        [JsonPropertyName("sourceReference")]
        public int? SourceReference { get; set; }

        /// <summary>Hint for how the UI should render this source (<c>"normal"</c>, <c>"emphasize"</c>, <c>"deemphasize"</c>).</summary>
        [JsonPropertyName("presentationHint")]
        public string? PresentationHint { get; set; }

        /// <summary>Where the source came from (<c>"internal module"</c>, <c>"inline content from ..."</c>, ...).</summary>
        [JsonPropertyName("origin")]
        public string? Origin { get; set; }

        /// <summary>Nested sources, for composite file formats.</summary>
        [JsonPropertyName("sources")]
        public List<Source>? Sources { get; set; }

        /// <summary>Opaque adapter-specific blob passed back on subsequent requests.</summary>
        [JsonPropertyName("adapterData")]
        public object? AdapterData { get; set; }

        /// <summary>Content checksums for integrity verification.</summary>
        [JsonPropertyName("checksums")]
        public List<Checksum>? Checksums { get; set; }
    }
}
