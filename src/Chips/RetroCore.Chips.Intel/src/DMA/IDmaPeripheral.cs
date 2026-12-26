//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Intel.DMA
{
    /// <summary>
    /// The peripheral side of one 8237A DMA channel: the device that takes or gives the byte
    /// of each transfer and sees the end of the count.
    /// </summary>
    /// <remarks>
    /// The 8237A data sheet names the signals between the controller and a peripheral:
    ///  - DREQ, the device asking for a transfer; the device drives it through the machine
    ///    (on a PC/AT, the machine routes it to <see cref="I8237A.SetDREQ"/>).
    ///  - DACK with IOR or IOW, the byte moving between the device and the data bus; here
    ///    <see cref="DmaRead"/> and <see cref="DmaWrite"/>.
    ///  - EOP, the end of the count; here <see cref="TerminalCount"/>.
    /// A machine keeps one of these per channel, so any device can use any channel its
    /// jumpers allow.
    /// </remarks>
    public interface IDmaPeripheral
    {
        /// <summary>
        /// A transfer from the device to memory (a DMA write): the device puts its byte on
        /// the bus.
        /// </summary>
        /// <returns>
        /// The byte the device gives.
        /// </returns>
        byte DmaRead();

        /// <summary>
        /// A transfer from memory to the device (a DMA read): the device takes the byte.
        /// </summary>
        /// <param name="value">
        /// The byte read from memory.
        /// </param>
        void DmaWrite(byte value);

        /// <summary>
        /// The controller's EOP strobe: the channel's count has run out.
        /// </summary>
        void TerminalCount();
    }
}
