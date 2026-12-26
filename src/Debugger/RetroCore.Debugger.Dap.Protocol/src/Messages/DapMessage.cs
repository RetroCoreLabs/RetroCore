//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Messages
{
    /// <summary>
    /// Base type for every DAP protocol message — <see cref="DapRequest"/>,
    /// <see cref="DapResponse"/>, and <see cref="DapEvent"/> all derive from this.
    /// Carries the sequence number used to correlate responses to requests and the
    /// wire <c>type</c> discriminator.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The DAP wire protocol is JSON-over-Content-Length framing; every message
    /// round-trips through <see cref="System.Text.Json"/> using the options defined
    /// in <c>DapJsonOptions</c>. The <see cref="Seq"/> field is monotonically
    /// incremented by both server and client independently — server-originated events
    /// and responses share one counter, client-originated requests share another.
    /// </para>
    /// </remarks>
    public abstract class DapMessage
    {
        /// <summary>Monotonically-increasing sequence number assigned by the sender.</summary>
        [JsonPropertyName("seq")]
        public int Seq { get; set; }

        /// <summary>
        /// Wire discriminator: <c>"request"</c>, <c>"response"</c>, or <c>"event"</c>.
        /// Derived classes set this in their constructor.
        /// </summary>
        [JsonPropertyName("type")]
        public string Type { get; set; } = "";
    }
}
