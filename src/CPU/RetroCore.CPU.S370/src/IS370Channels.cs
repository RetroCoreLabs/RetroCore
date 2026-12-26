//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// What the CPU asks of the channels to take an I/O interruption. The channel package
    /// implements it; the CPU knows no channel or device by name.
    /// </summary>
    /// <remarks>
    /// GA22-7000-4 "Input/Output Interruption" (page 88): the CPU takes an I/O interruption
    /// only from a channel it is enabled for. The CPU works out which channels those are from
    /// the PSW and control register 2 and passes them here; the channels pick one pending
    /// interruption (their priority is theirs to decide) and hand over the I/O address and the
    /// channel status word to store.
    /// </remarks>
    public interface IS370Channels
    {
        /// <summary>
        /// Take one pending interruption from an enabled channel, if any.
        /// </summary>
        /// <param name="enabledChannels">
        /// Bit <c>0x80000000 &gt;&gt; n</c> set when channel n may interrupt (the layout of
        /// control register 2).
        /// </param>
        /// <param name="ioAddress">Channel address in the high byte, device address in the low byte.</param>
        /// <param name="csw">The channel status word to store at location 64.</param>
        /// <returns>True when an interruption was taken; it is then no longer pending.</returns>
        bool TryTakeInterruption(uint enabledChannels, out ushort ioAddress, out ulong csw);

        /// <summary>
        /// START I/O (or START I/O FAST RELEASE): GA22-7000-4 pages 204-206. The channels read
        /// the CAW at 72 themselves and store a CSW at 64 when they answer 1.
        /// </summary>
        /// <param name="ioAddress">Instruction operand address bits 16-31: channel and device.</param>
        /// <param name="fastRelease">True for SIOF (instruction bit 15 one, System/370 only).</param>
        /// <returns>Condition code: 0 started, 1 CSW stored, 2 busy, 3 not operational.</returns>
        int StartIo(ushort ioAddress, bool fastRelease);

        /// <summary>
        /// TEST I/O (or CLEAR I/O when <paramref name="clear"/>): GA22-7000-4 "Test I/O" and
        /// "Clear I/O".
        /// </summary>
        /// <param name="ioAddress">Channel and device.</param>
        /// <param name="clear">True for CLRIO (instruction bit 15 one, System/370 only).</param>
        /// <returns>The condition code the manual's table gives.</returns>
        int TestIo(ushort ioAddress, bool clear);

        /// <summary>
        /// HALT I/O (or HALT DEVICE when <paramref name="deviceOnly"/>): GA22-7000-4 "Halt I/O"
        /// and "Halt Device".
        /// </summary>
        /// <param name="ioAddress">Channel and device.</param>
        /// <param name="deviceOnly">True for HDV (instruction bit 15 one, System/370 only).</param>
        /// <returns>The condition code the manual's table gives.</returns>
        int HaltIo(ushort ioAddress, bool deviceOnly);

        /// <summary>TEST CHANNEL: GA22-7000-4 "Test Channel".</summary>
        /// <param name="channel">Operand address bits 16-23.</param>
        /// <returns>0 available, 1 interruption pending, 2 burst mode, 3 not operational.</returns>
        int TestChannel(int channel);

        /// <summary>
        /// STORE CHANNEL ID: GA22-7000-4 page 206. The channels store the channel ID word at 168.
        /// </summary>
        /// <param name="channel">Operand address bits 16-23.</param>
        /// <returns>The condition code the manual's table gives (0 stored, 2 busy, 3 not operational).</returns>
        int StoreChannelId(int channel);
    }
}
