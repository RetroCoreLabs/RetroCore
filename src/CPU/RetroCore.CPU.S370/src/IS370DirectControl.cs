//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// Equipment cabled to the direct-control feature: what READ DIRECT and WRITE DIRECT talk
    /// to (GA22-7000-4 "Read Direct" page 107, "Write Direct" page 113, "Direct Control" page 46). The six signal-in lines
    /// of the same feature reach the CPU through <see cref="S370Cpu.RaiseExternalSignal"/>.
    /// </summary>
    public interface IS370DirectControl
    {
        /// <summary>
        /// READ DIRECT: the I2 byte goes out on the eight signal-out lines with a pulse on the
        /// read-out line; the equipment answers with the byte on the eight direct-in lines once
        /// its hold-in signal is absent. The CPU does not complete the instruction while hold is
        /// present, so this call returns only when the data is there.
        /// </summary>
        /// <param name="signalOut">The I2 field of the instruction.</param>
        /// <returns>The direct-in byte.</returns>
        byte ReadDirect(byte signalOut);

        /// <summary>
        /// WRITE DIRECT: <paramref name="data"/> is put on the eight direct-out lines as static
        /// signals, which stay until the next WRITE DIRECT, and the I2 byte goes out on the
        /// signal-out lines with a pulse on the write-out line.
        /// </summary>
        /// <param name="data">The byte fetched from the operand location.</param>
        /// <param name="signalOut">The I2 field of the instruction.</param>
        void WriteDirect(byte data, byte signalOut);
    }
}
