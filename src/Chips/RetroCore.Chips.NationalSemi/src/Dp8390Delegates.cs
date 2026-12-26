//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.NationalSemi
{
    /// <summary>
    /// One read cycle of the DP8390's local bus: the card answers from its buffer RAM or its
    /// station address PROM.
    /// </summary>
    /// <param name="address">
    /// The 16-bit local bus address (AD0-AD15).
    /// </param>
    /// <returns>
    /// The byte at that address.
    /// </returns>
    public delegate byte Dp8390LocalRead(ushort address);

    /// <summary>
    /// One write cycle of the DP8390's local bus into the card's memory.
    /// </summary>
    /// <param name="address">
    /// The 16-bit local bus address (AD0-AD15).
    /// </param>
    /// <param name="value">
    /// The byte written.
    /// </param>
    public delegate void Dp8390LocalWrite(ushort address, byte value);

    /// <summary>
    /// The DP8390's INT pin changed.
    /// </summary>
    /// <param name="asserted">
    /// True while an unmasked interrupt status bit is set.
    /// </param>
    public delegate void Dp8390InterruptChanged(bool asserted);

    /// <summary>
    /// The DP8390 finished sending a frame onto the wire.
    /// </summary>
    /// <param name="frame">
    /// The frame from the destination address to the end of the data, without the frame check
    /// sequence. Only valid during the call.
    /// </param>
    /// <param name="length">
    /// The number of frame bytes.
    /// </param>
    public delegate void Dp8390FrameTransmitted(byte[] frame, int length);
}
