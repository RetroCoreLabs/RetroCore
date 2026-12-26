//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.ATA
{
    /// <summary>
    /// Raised by <see cref="AtaBusSniffer"/> when a command is written to the channel.
    /// </summary>
    /// <param name="command">The command byte written to the Command register (0x1F7).</param>
    /// <param name="name">A human-readable decode of the command (e.g. "IDENTIFY DEVICE").</param>
    public delegate void AtaCommandObserved(byte command, string name);

    /// <summary>
    /// Raised by <see cref="AtaBusSniffer"/> for each 16-bit word moved over the data port.
    /// </summary>
    /// <param name="data">The data word.</param>
    /// <param name="isWrite"><c>true</c> when the host wrote (data-out, e.g. WRITE SECTORS); <c>false</c> when it read (data-in).</param>
    /// <param name="indexInTransfer">The word's position within the current command's data transfer (resets on each command).</param>
    public delegate void AtaDataObserved(ushort data, bool isWrite, int indexInTransfer);

    /// <summary>
    /// A passive ATA-channel sniffer — reconstructs the command + data-transfer stream
    /// from the low-level register/data traffic without ever driving the bus. It is the
    /// high-level tier of the ATA bus-debug surface (the counterpart of
    /// <c>IecBusSniffer</c> / <c>ScsiBusSniffer</c>): attach it via
    /// <see cref="AtaBus.AttachMonitor"/> and subscribe to <see cref="OnCommand"/> /
    /// <see cref="OnData"/>.
    /// </summary>
    /// <remarks>
    /// A Command-register write starts a new transfer and fires <see cref="OnCommand"/>;
    /// each subsequent data-port access fires <see cref="OnData"/> with the word's index
    /// in the transfer and the direction (read = data-in, write = data-out). This is what
    /// reveals "the BIOS issued IDENTIFY and read 256 words" or "the OS wrote a sector".
    /// </remarks>
    public sealed class AtaBusSniffer : IAtaBusMonitor
    {
        private int _dataIndex;

        /// <summary>Raised when a command byte is written to the Command register.</summary>
        public event AtaCommandObserved? OnCommand;

        /// <summary>Raised per 16-bit word moved over the data port.</summary>
        public event AtaDataObserved? OnData;

        /// <inheritdoc/>
        public void OnBusEvent(AtaRegister register, ushort value, bool isWrite)
        {
            if (register == AtaRegister.Data)
            {
                OnData?.Invoke(value, isWrite, _dataIndex);
                _dataIndex++;
                return;
            }

            // A Command write (Command and Status share offset 7; only the write is a command).
            if (register == AtaRegister.Command && isWrite)
            {
                _dataIndex = 0;
                OnCommand?.Invoke((byte)value, DecodeCommand((byte)value));
            }
        }

        /// <summary>Reset the sniffer's transfer state (e.g. between traces).</summary>
        public void Reset() => _dataIndex = 0;

        /// <summary>
        /// The name of a common ATA command opcode, a friendly label for the sniffer and the bus
        /// trace (<see cref="AtaBusActivitySource"/>); "0xNN" for one not named here.
        /// </summary>
        /// <param name="command">The opcode written to the Command register.</param>
        /// <returns>The name.</returns>
        internal static string DecodeCommand(byte command)
        {
            switch (command)
            {
                case 0x20:
                case 0x21: return "READ SECTORS";
                case 0x30:
                case 0x31: return "WRITE SECTORS";
                case 0x40:
                case 0x41: return "READ VERIFY SECTORS";
                case 0x70: return "SEEK";
                case 0x90: return "EXECUTE DEVICE DIAGNOSTIC";
                case 0x91: return "INITIALIZE DEVICE PARAMETERS";
                case 0xA0: return "PACKET (ATAPI)";
                case 0xA1: return "IDENTIFY PACKET DEVICE";
                case 0xC4: return "READ MULTIPLE";
                case 0xC5: return "WRITE MULTIPLE";
                case 0xC6: return "SET MULTIPLE MODE";
                case 0xE7: return "FLUSH CACHE";
                case 0xEC: return "IDENTIFY DEVICE";
                case 0xEF: return "SET FEATURES";
                default: return "0x" + command.ToString("X2");
            }
        }
    }
}
