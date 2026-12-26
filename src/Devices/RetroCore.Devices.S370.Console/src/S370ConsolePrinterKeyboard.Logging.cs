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

namespace RetroCore.Devices.S370.Console
{
    /// <summary>
    /// The console printer-keyboard's log lines (<see cref="S370LogCategory.Console"/>): every
    /// command at selection and at its end, the text a write printed (a new line shown as
    /// <c>|</c>), the REQUEST key, and the sense byte of every unit check.
    /// </summary>
    public sealed partial class S370ConsolePrinterKeyboard : IS370AddressedDevice
    {
        /// <summary>The text the last write printed, kept for its log line; null while the console log part is off.</summary>
        private string? _printedForLog;

        /// <summary>The device name used in log lines: the model and its address.</summary>
        private string? _logName;

        /// <inheritdoc/>
        public void AddressAttached(ushort ioAddress)
        {
            _logName = DeviceType.ToString("X4", CultureInfo.InvariantCulture) + " " + ioAddress.ToString("X3", CultureInfo.InvariantCulture);
        }

        /// <inheritdoc/>
        /// <remarks>GA24-3557-3 pages 15-17 and "Unit Check (Status Bit 6)" items 3a and 4.</remarks>
        public S370UnitStatus Select(byte command)
        {
            S370UnitStatus initial = SelectCore(command);
            if (S370Log.IsOn(S370LogCategory.Console))
            {
                LogLine("cmd " + command.ToString("X2", CultureInfo.InvariantCulture) + " " + CommandName(command) + " received, initial status "
                    + S370ChannelLog.Unit(initial) + SenseText(initial) + (_ready ? string.Empty : " (not ready)"));
            }

            return initial;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Channel end and device end come together at the end of the operation (see
        /// <see cref="ExecuteCore"/>).
        /// </remarks>
        public S370UnitStatus Execute(byte command, IS370DataPath data, out long nanoseconds)
        {
            _printedForLog = null;
            S370UnitStatus ending = ExecuteCore(command, data, out nanoseconds);
            if (S370Log.IsOn(S370LogCategory.Console))
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("cmd ").Append(command.ToString("X2", CultureInfo.InvariantCulture)).Append(' ').Append(CommandName(command))
                  .Append(" status ").Append(S370ChannelLog.Unit(ending));
                if (nanoseconds == IS370SignalingDevice.NoEndYet) sb.Append(" (waiting for the operator to type)");
                if (command == CommandSense) sb.Append(" sense ").Append(_sense.ToString("X2", CultureInfo.InvariantCulture));
                if (_printedForLog != null) sb.Append(" printed \"").Append(_printedForLog).Append('"');
                sb.Append(SenseText(ending));
                LogLine(sb.ToString());
            }

            _printedForLog = null;
            return ending;
        }

        /// <summary>Write one console line. Call only when the console log part is on.</summary>
        /// <param name="text">The line without the device name.</param>
        private void LogLine(string text)
        {
            S370Log.Write(S370LogCategory.Console, (_logName ?? DeviceType.ToString("X4", CultureInfo.InvariantCulture)) + " " + text);
        }

        /// <summary>The sense byte and its meaning when the status holds unit check.</summary>
        /// <param name="status">The status.</param>
        /// <returns>The text, or empty.</returns>
        private string SenseText(S370UnitStatus status)
        {
            if ((status & S370UnitStatus.UnitCheck) == 0) return string.Empty;
            string why = (_sense & SenseCommandReject) != 0 ? " command reject"
                : (_sense & SenseInterventionRequired) != 0 ? " intervention required (not ready)"
                : string.Empty;
            return " - unit check, sense " + _sense.ToString("X2", CultureInfo.InvariantCulture) + why;
        }

        /// <summary>A command's name.</summary>
        /// <param name="command">The command code.</param>
        /// <returns>The name, or "?".</returns>
        private static string CommandName(byte command) => command switch
        {
            CommandWrite => "write",
            CommandWriteAcr => "write with ACR",
            CommandRead => "read",
            CommandSense => "sense",
            CommandNoOp => "no-op",
            CommandAlarm => "alarm",
            _ => "?",
        };
    }
}
