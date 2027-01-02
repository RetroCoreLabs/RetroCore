//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// Raised when the sniffer decodes one byte transferred over the REQ/ACK handshake.
    /// </summary>
    /// <param name="data">
    /// The transferred byte.
    /// </param>
    /// <param name="phase">
    /// The phase the byte was transferred in (gives its meaning + direction).
    /// </param>
    /// <param name="indexInPhase">
    /// Zero-based position of the byte within the current phase run (the CDB byte index in COMMAND, the
    /// data offset in DATA IN/OUT, etc.).
    /// </param>
    public delegate void ScsiByteObserved(byte data, ScsiPhase phase, int indexInPhase);
}
