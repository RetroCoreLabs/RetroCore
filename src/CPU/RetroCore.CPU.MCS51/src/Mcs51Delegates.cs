//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.MCS51
{
    /// <summary>
    /// An instruction handler: one static method per opcode group, called from the 256-entry
    /// dispatch table with the CPU and the opcode byte.
    /// </summary>
    /// <param name="cpu">
    /// The CPU executing the instruction. PC already points past the opcode byte.
    /// </param>
    /// <param name="opcode">
    /// The opcode byte (handlers that serve several opcodes decode the register or the
    /// addressing mode from it).
    /// </param>
    public delegate void Mcs51OpHandler(Mcs51Cpu cpu, byte opcode);

    /// <summary>
    /// A port latch changed: the program wrote a new value to P0, P1, P2 or P3, or an external
    /// memory access wrote FFh to the P0 latch.
    /// </summary>
    /// <param name="port">
    /// Port number, 0 to 3.
    /// </param>
    /// <param name="latch">
    /// The new latch value.
    /// </param>
    public delegate void Mcs51PortLatchChangedHandler(int port, byte latch);

    /// <summary>
    /// The serial port finished sending a frame: TI has just been set.
    /// </summary>
    /// <param name="data">
    /// The eight data bits.
    /// </param>
    /// <param name="ninthBit">
    /// TB8 in modes 2 and 3; false in modes 0 and 1, which send no ninth data bit.
    /// </param>
    public delegate void Mcs51SerialTransmitHandler(byte data, bool ninthBit);
}
