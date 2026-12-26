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

namespace RetroCore.Devices.S370.UnitRecord
{
    /// <summary>
    /// The log lines of card readers, card punches and printers
    /// (<see cref="S370LogCategory.UnitRecord"/>): every command at selection and when it ends,
    /// end of file (unit exception), unit checks, and operator keys.
    /// </summary>
    public abstract partial class S370UnitRecordDevice : IS370AddressedDevice
    {
        /// <summary>The device name used in log lines: the device type and its address(es).</summary>
        private string? _logName;

        /// <inheritdoc/>
        public void AddressAttached(ushort ioAddress)
        {
            string address = ioAddress.ToString("X3", CultureInfo.InvariantCulture);
            _logName = _logName == null ? DeviceType.ToString("X4", CultureInfo.InvariantCulture) + " " + address : _logName + "/" + address;
        }

        /// <summary>The device's sense bytes as hex text, for a unit-check log line.</summary>
        /// <returns>The sense bytes a Sense command would read now; "not shown" for a device that does not say.</returns>
        protected virtual string SenseForLog() => "not shown";

        /// <summary>Write a line for an operator key. Call only when the unit-record log part is on.</summary>
        /// <param name="key">The key, in words.</param>
        protected void LogKey(string key)
        {
            S370Log.Write(S370LogCategory.UnitRecord, LogName() + " " + key + " pressed");
        }

        /// <summary>Initial selection on one interface, with its log line.</summary>
        /// <param name="iface">The interface.</param>
        /// <param name="command">The command code.</param>
        /// <returns>The initial status.</returns>
        private S370UnitStatus LoggedSelectOn(int iface, byte command)
        {
            S370UnitStatus initial = SelectOn(iface, command);
            if (S370Log.IsOn(S370LogCategory.UnitRecord)) LogCommand(command, initial, false);
            return initial;
        }

        /// <summary>Execute on one interface, with its log line.</summary>
        /// <param name="iface">The interface.</param>
        /// <param name="command">The command code.</param>
        /// <param name="data">The data path.</param>
        /// <param name="nanoseconds">The time the operation takes.</param>
        /// <returns>The ending status.</returns>
        private S370UnitStatus LoggedExecuteOn(int iface, byte command, IS370DataPath data, out long nanoseconds)
        {
            S370UnitStatus ending = ExecuteOn(iface, command, data, out nanoseconds);
            if (S370Log.IsOn(S370LogCategory.UnitRecord)) LogCommand(command, ending, true);
            return ending;
        }

        /// <summary>Write the line for a command.</summary>
        /// <param name="command">The command code.</param>
        /// <param name="status">The status.</param>
        /// <param name="ended">True for the ending, false for initial selection.</param>
        private void LogCommand(byte command, S370UnitStatus status, bool ended)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(LogName()).Append(" cmd ").Append(command.ToString("X2", CultureInfo.InvariantCulture))
              .Append(ended ? " ended, status " : " received, initial status ").Append(S370ChannelLog.Unit(status));
            if ((status & S370UnitStatus.UnitException) != 0) sb.Append(" (unit exception: end of file on a reader, channel 9 or 12 on a printer)");
            if ((status & S370UnitStatus.UnitCheck) != 0) sb.Append(" - unit check, sense ").Append(SenseForLog());
            S370Log.Write(S370LogCategory.UnitRecord, sb.ToString());
        }

        /// <summary>The device name for a line.</summary>
        /// <returns>The device type and address.</returns>
        private string LogName() => _logName ?? DeviceType.ToString("X4", CultureInfo.InvariantCulture);
    }
}
