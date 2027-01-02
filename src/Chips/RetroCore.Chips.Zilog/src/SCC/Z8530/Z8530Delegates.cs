//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Zilog.SCC.Z8530
{
    /// <summary>
    /// Tells that the /INT output of the SCC changed. The host wires this to the interrupt input of the CPU.
    /// </summary>
    /// <param name="asserted">
    /// <c>true</c> when the chip asks for an interrupt: one is pending and the master interrupt enable is on. It is the
    /// meaning of the pin, not its voltage.
    /// </param>
    public delegate void Z8530InterruptChanged(bool asserted);

    /// <summary>
    /// Tells that the SCC sent a byte on the TxD pin of a channel. The host wires this to what is at the far end of the
    /// line: a terminal, a modem, a mouse.
    /// </summary>
    /// <param name="data">
    /// The byte the program wrote to the transmit buffer.
    /// </param>
    public delegate void Z8530ByteTransmitted(byte data);

    /// <summary>
    /// Tells that the receive queue of a channel has room again.
    /// </summary>
    public delegate void Z8530ReceiveRoom();
}
