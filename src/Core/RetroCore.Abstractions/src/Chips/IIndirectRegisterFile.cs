//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Capability implemented by chips that expose an <em>indirect</em> register
    /// file (selected by a register pointer / address latch rather than by bus
    /// offset). Lets generic tooling — the Cli <c>chip.ireg</c> command, host UI
    /// inspectors — read a logical register by index WITHOUT disturbing the
    /// chip's live register pointer or any read side effects.
    /// </summary>
    /// <remarks>
    /// Pair this with <see cref="ChipIndirectRegisterMapAttribute"/>, which names
    /// the logical-register enum and the channel count. The read is debug-safe by
    /// contract: implementations must return the register's current value without
    /// advancing a FIFO, clearing a flag, or moving the register pointer.
    /// </remarks>
    public interface IIndirectRegisterFile
    {
        /// <summary>
        /// Read a logical register without side effects.
        /// </summary>
        /// <param name="channel">
        /// Register-bank / channel index, <c>0</c>-based. Always 0 for
        /// single-channel chips; 0 = channel A, 1 = channel B on the dual-channel
        /// SCC / SIO. (See <see cref="ChipIndirectRegisterMapAttribute.ChannelCount"/>.)
        /// A chip whose data sheet letters its channels gives their names in
        /// <see cref="ChipIndirectRegisterMapAttribute.ChannelNames"/>; the index stays a number here.
        /// </param>
        /// <param name="registerIndex">
        /// Logical register index (the integer value of the register enum member,
        /// e.g. 3 for RR3 / interrupt-pending).
        /// </param>
        /// <returns>
        /// The register's current value, computed without any read side effect.
        /// Out-of-range channel/register indices return <c>0</c>.
        /// </returns>
        byte PeekIndirectRegister(int channel, int registerIndex);

        /// <summary>
        /// Read a logical register as a 16-bit word, without side effects. For
        /// chips whose logical registers are wider than a byte (e.g. the Am7990
        /// LANCE CSR0..3). The default forwards to the byte
        /// <see cref="PeekIndirectRegister"/>; chips with 16-bit registers
        /// override it and set
        /// <see cref="ChipIndirectRegisterMapAttribute.RegisterWidthBytes"/> = 2
        /// so tooling renders / decodes the full word.
        /// </summary>
        /// <param name="channel">Register-bank / channel index, 0-based.</param>
        /// <param name="registerIndex">Logical register index.</param>
        /// <returns>The register's current 16-bit value, side-effect free.</returns>
        ushort PeekIndirectRegister16(int channel, int registerIndex)
            => PeekIndirectRegister(channel, registerIndex);

        /// <summary>
        /// Reads a logical register as a 32-bit word, without side effects. The default forwards to
        /// <see cref="PeekIndirectRegister16"/>; a chip with 32-bit registers overrides it and declares them 4 bytes wide.
        /// </summary>
        /// <param name="channel">
        /// Register-bank / channel index, 0-based.
        /// </param>
        /// <param name="registerIndex">
        /// Logical register index.
        /// </param>
        /// <returns>
        /// The register's current 32-bit value, side-effect free.
        /// </returns>
        uint PeekIndirectRegister32(int channel, int registerIndex)
            => PeekIndirectRegister16(channel, registerIndex);
    }
}
