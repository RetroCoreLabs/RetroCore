//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Links a chip class to its <em>indirect</em> (logical) register-set enum,
    /// for chips whose bus offset does NOT linearly select the register — i.e.
    /// an address-latch or register-pointer protocol where a small bus window
    /// gates many internal logical registers.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is the counterpart to <see cref="ChipRegisterMapAttribute"/>. Use
    /// the flat map when <c>offset = address - base</c> picks the register; use
    /// this indirect map when it does not. Classic examples:
    /// </para>
    /// <list type="bullet">
    ///   <item><description>Zilog Z8530 SCC / Z80 SIO — WR0 holds a register
    ///   pointer; a control-port access targets whichever RRn/WRn it selects.</description></item>
    ///   <item><description>General Instrument AY-3-8910 / YM2149 — a 3-port
    ///   window (address latch / data / control) gates 16 logical registers.</description></item>
    ///   <item><description>AMD Am7990 LANCE — RAP selects CSR0..3, RDP
    ///   reads/writes the selected CSR.</description></item>
    /// </list>
    /// <para>
    /// The pointed-to enum enumerates the logical registers (e.g. RR0..RR15).
    /// Each value's index is the logical register number passed to
    /// <see cref="IIndirectRegisterFile.PeekIndirectRegister"/>. Per-register
    /// bit decode is declared with <see cref="ChipRegisterBitsAttribute"/> on
    /// the enum value, exactly as for the flat map. The chip MUST also implement
    /// <see cref="IIndirectRegisterFile"/> so tooling can read a logical
    /// register without disturbing the live register pointer.
    /// </para>
    /// </remarks>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class ChipIndirectRegisterMapAttribute : Attribute
    {
        /// <summary>
        /// The enum type whose values enumerate the chip's logical registers.
        /// Each value's integer is the logical register index.
        /// </summary>
        public Type RegisterEnum { get; }

        /// <summary>
        /// Number of independent register banks (channels) the chip exposes.
        /// 1 for single-channel chips (AY-3-8910, LANCE); 2 for the dual-channel
        /// SCC / SIO. Defaults to 1.
        /// </summary>
        public int ChannelCount { get; set; } = 1;

        /// <summary>
        /// Optional names of the channels, one for each channel and in the order of the channel index, written as the
        /// chip's data sheet writes them: <c>"channel A"</c> and <c>"channel B"</c> for the SCC, <c>"port A"</c> and
        /// <c>"port B"</c> for the Z80 PIO. Tools show the name where they would show the channel index. Null, the
        /// default, for a chip whose data sheet numbers its channels: tools then show <c>ch0</c>, <c>ch1</c> and so on.
        /// </summary>
        /// <remarks>
        /// The channel index that <see cref="IIndirectRegisterFile.PeekIndirectRegister"/> takes stays a number.
        /// A name is only how a tool shows that number; see <see cref="ChannelLabel"/>.
        /// </remarks>
        public string[]? ChannelNames { get; set; }

        /// <summary>
        /// Width of each logical register in bytes: 1, 2 or 4. Default 1. Set to 2 for
        /// chips whose logical registers are 16-bit (e.g. the Am7990 LANCE
        /// CSR0..3); tooling then reads them via
        /// <see cref="IIndirectRegisterFile.PeekIndirectRegister16"/> and renders
        /// / decodes the full 16-bit value. Set to 4 for 32-bit registers, read via
        /// <see cref="IIndirectRegisterFile.PeekIndirectRegister32"/>. A register that differs from
        /// the rest carries <see cref="ChipRegisterWidthAttribute"/>. No byte order is needed: the
        /// chip hands over whole values.
        /// </summary>
        public int RegisterWidthBytes { get; set; } = 1;

        /// <summary>
        /// Optional label of the register bank. Asked of the chip's <see cref="IRegisterRegionFilter"/>, when it has
        /// one, and shown by tools when the chip has an offset-mapped bank as well. Null: the name of the enum is shown.
        /// </summary>
        public string? RegionName { get; set; }

        /// <summary>
        /// Construct the attribute pointing at the chip's logical-register enum.
        /// </summary>
        /// <param name="registerEnum">
        /// Enum type whose members enumerate the chip's logical registers.
        /// </param>
        public ChipIndirectRegisterMapAttribute(Type registerEnum)
        {
            RegisterEnum = registerEnum ?? throw new ArgumentNullException(nameof(registerEnum));
        }

        /// <summary>
        /// The text a tool shows for one channel: its name from <see cref="ChannelNames"/> when the chip gives one,
        /// else <c>ch</c> and the channel index.
        /// </summary>
        /// <param name="channel">
        /// Channel index, 0-based.
        /// </param>
        /// <returns>
        /// The name of the channel, or <c>ch0</c>, <c>ch1</c> and so on for a chip that names no channels.
        /// </returns>
        public string ChannelLabel(int channel)
        {
            return LabelOf(ChannelNames, channel);
        }

        /// <summary>
        /// The text a tool shows for one channel of a chip with the given channel names.
        /// </summary>
        /// <param name="channelNames">
        /// The names of the channels in the order of the channel index, or null for a chip that names none.
        /// </param>
        /// <param name="channel">
        /// Channel index, 0-based.
        /// </param>
        /// <returns>
        /// The name at <paramref name="channel"/> when there is one, else <c>ch</c> and the channel index.
        /// </returns>
        internal static string LabelOf(string[]? channelNames, int channel)
        {
            if (channelNames != null && channel >= 0 && channel < channelNames.Length && !string.IsNullOrWhiteSpace(channelNames[channel]))
            {
                return channelNames[channel];
            }
            return "ch" + channel.ToString(CultureInfo.InvariantCulture);
        }
    }
}
