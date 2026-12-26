//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// Implemented by channels (the object set as <see cref="S370Cpu.Channels"/>) that can
    /// perform the I/O-system-reset function when the CPU asks for it.
    /// </summary>
    /// <remarks>
    /// GA22-7000-4 page 51: "Program reset causes CPU reset to be performed and causes I/O
    /// system reset to be performed in all channels configured to the CPU"; initial program
    /// reset does the same with initial CPU reset. "I/O system reset causes the
    /// I/O-system-reset function to be performed in the channel ... As part of this reset,
    /// pending I/O-interruption conditions are cleared and system reset is signaled to all
    /// control units and devices configured to the channel" (page 51; the channel side is in
    /// "I/O System Reset", page 189). The CPU starts those two resets itself when it accepts a
    /// SIGNAL PROCESSOR program-reset or initial-program-reset order addressed to itself (page
    /// 97). Channels that do not implement this interface cannot be reset by the CPU, so those
    /// two orders stop the CPU with "not modeled yet" while such channels are attached.
    /// </remarks>
    public interface IS370ChannelReset
    {
        /// <summary>
        /// Perform I/O system reset in every channel configured to the CPU: end the operations
        /// on all subchannels, clear status and pending I/O-interruption conditions, and signal
        /// system reset to the control units and devices.
        /// </summary>
        void IoSystemReset();
    }
}
