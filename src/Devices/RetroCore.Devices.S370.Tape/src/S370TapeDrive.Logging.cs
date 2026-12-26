//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;
using System.Text;
using RetroCore.Buses.S370Channel;
using RetroCore.CPU.S370;

namespace RetroCore.Devices.S370.Tape
{
    /// <summary>
    /// The tape unit's log lines (<see cref="S370LogCategory.Tape"/>): every command at
    /// selection and when it ends, with the block position, a tape mark when one is read
    /// (unit exception), and the first sense bytes of every unit check.
    /// </summary>
    public sealed partial class S370TapeDrive : IS370AddressedDevice
    {
        /// <summary>The command names by code, made the first time a line is written.</summary>
        private static string?[]? s_commandNames;

        /// <summary>The device name used in log lines: the unit type and its address(es).</summary>
        private string? _logName;

        /// <inheritdoc/>
        public void AddressAttached(ushort ioAddress)
        {
            string address = ioAddress.ToString("X3", CultureInfo.InvariantCulture);
            _logName = _logName == null ? DeviceType.ToString("X4", CultureInfo.InvariantCulture) + " " + address : _logName + "/" + address;
        }

        /// <summary>Write the line for a command. Call only when the tape log part is on.</summary>
        /// <param name="command">The command code.</param>
        /// <param name="status">The initial or ending status.</param>
        /// <param name="ended">True for the ending (execute), false for initial selection.</param>
        private void LogCommand(byte command, S370UnitStatus status, bool ended)
        {
            string?[] names = s_commandNames ??= S370ChannelLog.CommandNames(typeof(S370TapeCommand), null);
            StringBuilder sb = new StringBuilder();
            sb.Append(_logName ?? DeviceType.ToString("X4", CultureInfo.InvariantCulture))
              .Append(" cmd ").Append(command.ToString("X2", CultureInfo.InvariantCulture)).Append(' ').Append(names[command] ?? "?")
              .Append(ended ? " ended at block " + _position.ToString(CultureInfo.InvariantCulture) + ", status " : " received, initial status ")
              .Append(S370ChannelLog.Unit(status));
            if (ended && (status & S370UnitStatus.UnitException) != 0) sb.Append(" (tape mark, or end-of-tape reflective marker)");
            if ((status & S370UnitStatus.UnitCheck) != 0)
            {
                byte[] sense = SenseBytes();
                sb.Append(" - unit check, sense ").Append(S370ChannelLog.Bytes(sense, 0, sense.Length, 8));
            }

            S370Log.Write(S370LogCategory.Tape, sb.ToString());
        }
    }
}
