//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;
using RetroCore.Buses.S370Channel;
using RetroCore.CPU.S370;

namespace RetroCore.Devices.S370.Display3270
{
    /// <summary>
    /// The 3270 display station's log lines (<see cref="S370LogCategory.Display3270"/>): every command at
    /// selection and when it ends, with its status, and the sense byte of every unit check. Attention the device raises on
    /// its own is logged by the channel (<see cref="S370LogCategory.Channel"/>).
    /// </summary>
    public sealed partial class Ibm3270Display : IS370AddressedDevice
    {
        /// <summary>The device name used in log lines: the device type and its address.</summary>
        private string? _logName;

        /// <inheritdoc/>
        public void AddressAttached(ushort ioAddress)
        {
            _logName = DeviceType.ToString("X4", CultureInfo.InvariantCulture) + " " + ioAddress.ToString("X3", CultureInfo.InvariantCulture);
        }

        /// <inheritdoc/>
        public S370UnitStatus Select(byte command)
        {
            S370UnitStatus status = SelectCore(command);
            if (S370Log.IsOn(S370LogCategory.Display3270)) LogCommand(command, status, " received, initial status ");
            return status;
        }

        /// <inheritdoc/>
        public S370UnitStatus Execute(byte command, IS370DataPath data, out long nanoseconds)
        {
            S370UnitStatus status = ExecuteCore(command, data, out nanoseconds);
            if (S370Log.IsOn(S370LogCategory.Display3270)) LogCommand(command, status, " ended, status ");
            return status;
        }

        /// <summary>Write the line for a command.</summary>
        /// <param name="command">The command code.</param>
        /// <param name="status">The status.</param>
        /// <param name="stage">" received, initial status " or " ended, status ".</param>
        private void LogCommand(byte command, S370UnitStatus status, string stage)
        {
            S370Log.Write(S370LogCategory.Display3270, (_logName ?? DeviceType.ToString("X4", CultureInfo.InvariantCulture)) + " cmd "
                + command.ToString("X2", CultureInfo.InvariantCulture) + stage + S370ChannelLog.Unit(status) + ((status & S370UnitStatus.UnitCheck) != 0 ? " - unit check, sense " + _sense.ToString("X2", CultureInfo.InvariantCulture) : string.Empty));
        }
    }
}
