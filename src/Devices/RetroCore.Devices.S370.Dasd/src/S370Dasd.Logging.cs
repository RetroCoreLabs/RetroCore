//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.Text;
using RetroCore.Buses.S370Channel;
using RetroCore.CPU.S370;

namespace RetroCore.Devices.S370.Dasd
{
    /// <summary>
    /// The disk drive's log lines (<see cref="S370LogCategory.Dasd"/>): every command at
    /// selection with its initial status, every executed command with the track (CCHH), the
    /// record it is oriented on (CCHHR), its ending status and time, and the sense bytes of
    /// every unit check. Nothing is built while the part is off.
    /// </summary>
    public sealed partial class S370Dasd : IS370AddressedDevice
    {
        /// <summary>The command names by code, made the first time a line is written.</summary>
        private static string?[]? s_commandNames;

        /// <summary>The device name used in log lines: the drive type and its address.</summary>
        private string? _logName;

        /// <inheritdoc/>
        public void AddressAttached(ushort ioAddress)
        {
            string address = ioAddress.ToString("X3", CultureInfo.InvariantCulture);
            _logName = _logName == null ? _profile.Name + " " + address : _logName + "/" + address;
        }

        /// <inheritdoc/>
        public S370UnitStatus Select(byte command)
        {
            S370UnitStatus initial = SelectCore(command);
            if (S370Log.IsOn(S370LogCategory.Dasd))
            {
                StringBuilder sb = new StringBuilder();
                sb.Append(Name()).Append(" cmd ").Append(command.ToString("X2", CultureInfo.InvariantCulture)).Append(' ').Append(CommandName(command))
                  .Append(" received, initial status ").Append(S370ChannelLog.Unit(initial));
                if (_image == null) sb.Append(" (no volume mounted)");
                if ((initial & S370UnitStatus.UnitCheck) != 0) AppendSense(sb);
                S370Log.Write(S370LogCategory.Dasd, sb.ToString());
            }

            return initial;
        }

        /// <summary>
        /// Write the line for an executed command. Call only when the DASD log part is on.
        /// </summary>
        /// <param name="command">The command code as given (multitrack bit included).</param>
        /// <param name="baseCode">The command without the multitrack bit.</param>
        /// <param name="status">The ending status.</param>
        /// <param name="nanoseconds">Machine time the command takes.</param>
        private void LogExecuted(byte command, byte baseCode, S370UnitStatus status, long nanoseconds)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(Name()).Append(" cmd ").Append(command.ToString("X2", CultureInfo.InvariantCulture)).Append(' ').Append(CommandName(command))
              .Append(" at CCHH ").Append(_cylinder.ToString("X4", CultureInfo.InvariantCulture)).Append(_head.ToString("X4", CultureInfo.InvariantCulture));
            if (_deferredCylinder >= 0)
            {
                sb.Append(" (seek to cylinder ").Append(_deferredCylinder.ToString("X4", CultureInfo.InvariantCulture))
                  .Append(" head ").Append(_deferredHead.ToString("X4", CultureInfo.InvariantCulture)).Append(" saved)");
            }

            if (_image != null && (_orient == Orientation.Count || _orient == Orientation.Key || _orient == Orientation.Data))
            {
                S370DasdTrack track = Track();
                if (_orientRecord >= 0 && _orientRecord < track.Count)
                {
                    Span<byte> id = stackalloc byte[5];
                    track.CopyCount(_orientRecord, id);
                    sb.Append(" record CCHHR ");
                    for (int i = 0; i < 5; i++) sb.Append(id[i].ToString("X2", CultureInfo.InvariantCulture));
                }
            }

            sb.Append(": status ").Append(S370ChannelLog.Unit(status));
            bool search = baseCode == S370DasdCommand.SearchIdEqual || baseCode == S370DasdCommand.SearchIdHigh || baseCode == S370DasdCommand.SearchIdEqualOrHigh
                || baseCode == S370DasdCommand.SearchKeyEqual || baseCode == S370DasdCommand.SearchKeyHigh || baseCode == S370DasdCommand.SearchKeyEqualOrHigh
                || baseCode == S370DasdCommand.SearchHomeAddressEqual;
            if (search) sb.Append((status & S370UnitStatus.StatusModifier) != 0 ? " (search satisfied)" : " (search not satisfied)");
            if ((status & S370UnitStatus.UnitException) != 0) sb.Append(" (end of file: data length 0, or end of the extent)");
            sb.Append(", ").Append(nanoseconds.ToString(CultureInfo.InvariantCulture)).Append(" ns");
            if ((status & S370UnitStatus.UnitCheck) != 0) AppendSense(sb);
            S370Log.Write(S370LogCategory.Dasd, sb.ToString());
        }

        /// <summary>Add the first eight sense bytes to a line (what a Sense will read).</summary>
        /// <param name="sb">The line.</param>
        private void AppendSense(StringBuilder sb)
        {
            sb.Append(" - unit check, sense ").Append(S370ChannelLog.Bytes(_sense, 0, 8, 8));
            byte b0 = _sense[0];
            byte b1 = _sense[1];
            if ((b0 & SenseCommandReject) != 0) sb.Append(" command reject");
            if ((b0 & SenseIntervention) != 0) sb.Append(" intervention required");
            if ((b1 & SenseFileProtected) != 0) sb.Append(" file protected");
            if ((b1 & SenseInvalidTrackFormat) != 0) sb.Append(" invalid track format");
            if ((b1 & SenseEndOfCylinder) != 0) sb.Append(" end of cylinder");
            if (_sense[7] != 0) sb.Append(" message ").Append(_sense[7].ToString("X2", CultureInfo.InvariantCulture));
        }

        /// <summary>The device name for a line.</summary>
        /// <returns>The drive type and address, or the drive type when not attached.</returns>
        private string Name() => _logName ?? _profile.Name;

        /// <summary>A command's name (with "MT" for the multitrack form), or "?" when it has none.</summary>
        /// <param name="command">The command code.</param>
        /// <returns>The name.</returns>
        private static string CommandName(byte command)
        {
            string?[] names = s_commandNames ??= S370ChannelLog.CommandNames(typeof(S370DasdCommand), "Multitrack");
            byte baseCode = (byte)(command & 0x7F);
            string? plain = names[command];
            if (plain != null) return plain;
            string? multi = names[baseCode];
            return multi != null ? multi + " MT" : "?";
        }
    }
}
