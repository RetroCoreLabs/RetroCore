//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Chips.MOS.Acia.MOS6551
{
    /// <summary>
    /// The chip with a serial line on it: the baud rate generator, the transmitter with its two registers, the
    /// receiver and the modem lines. Source: "R6551 Asynchronous Communication Interface Adapter", Rockwell
    /// document 29000 D53, revision 1, January 1981, pages 2 and 3.
    /// </summary>
    public sealed partial class MOS6551 : IWakeableDevice
    {
        /// <summary>
        /// The clock the chip is stepped at: its crystal of 1.8432 MHz divided by 16. Every bit rate of the
        /// chip is a whole number of these.
        /// </summary>
        public const double BitClockHz = 1_843_200 / 16.0;

        private const byte CommandReady = 0x01;            // DTR: the receiver and all interrupts are on
        private const byte CommandParity = 0x20;
        private const byte CommandProgramReset = 0xE0;     // the bits a programmed reset leaves
        private const byte ControlTwoStopBits = 0x80;
        private const byte ReceiveErrors = (byte)(MOS6551StatusBits.PE | MOS6551StatusBits.FE | MOS6551StatusBits.OVRN);

        // Bit clocks in one bit for each rate of control bits 0 to 3. Rate 0 is an outside clock, which no
        // board of ours has: the chip then stands still. 109.92 and 134.58 baud are 1,048 and 856.
        private static readonly int[] s_clocksPerBit = { 0, 2304, 1536, 1048, 856, 768, 384, 192, 96, 64, 48, 32, 24, 16, 12, 6 };

        private readonly bool _hasLine;
        private DeviceWake? _wake;
        private byte _received;
        private byte _toSend;           // the transmit data register, full while TDRE is 0
        private byte _sending;          // the transmit shift register
        private long _sendClocks;       // left until it is empty; 0 = empty
        private bool _clearToSend = true;

        /// <summary>Raised when a character has gone out on the line.</summary>
        /// <param name="value">The character. Bits above the word length are 0.</param>
        public delegate void AciaCharacterSent(byte value);

        /// <summary>A character has gone out on the line.</summary>
        public event AciaCharacterSent? OnCharacterSent;

        /// <summary>The DTR output: true while the chip is on (command bit 0).</summary>
        public bool DataTerminalReady => (_command & CommandReady) != 0;

        /// <summary>The RTS output: false only while command bits 3 and 2 are 00.</summary>
        public bool RequestToSend => (_command & 0x0C) != 0;

        /// <summary>The data bits of a character, 5 to 8 (control bits 6 and 5).</summary>
        public int DataBits => 8 - ((_control >> 5) & 0x03);

        /// <summary>The bit rate, or 0 for an outside clock.</summary>
        public int BitsPerSecond
        {
            get
            {
                int clocks = s_clocksPerBit[_control & 0x0F];
                return clocks == 0 ? 0 : (int)Math.Round(BitClockHz / clocks);
            }
        }

        /// <summary>The bit clocks of one character on the line: start bit, data, parity and stop bits.</summary>
        public long CharacterClocks
        {
            get
            {
                int data = DataBits;
                bool parity = (_command & CommandParity) != 0;
                int halfStopBits = 2;
                if ((_control & ControlTwoStopBits) != 0)
                {
                    halfStopBits = data == 5 && !parity ? 3 : data == 8 && parity ? 2 : 4;
                }
                return s_clocksPerBit[_control & 0x0F] * (2L * (1 + data + (parity ? 1 : 0)) + halfStopBits) / 2;
            }
        }

        /// <summary>The CTS input.</summary>
        public bool ClearToSend => _clearToSend;

        /// <summary>Whether the receiver is on and its register is empty.</summary>
        public bool CanReceive => DataTerminalReady && (_status & (byte)MOS6551StatusBits.RDRF) == 0;

        /// <summary>
        /// A character has come in on the line. It is lost while the receiver is off, and gives an overrun when the
        /// one before it was not read.
        /// </summary>
        /// <param name="value">The character.</param>
        public void Receive(byte value)
        {
            if (!DataTerminalReady) return;
            if ((_status & (byte)MOS6551StatusBits.RDRF) != 0)
            {
                _status |= (byte)MOS6551StatusBits.OVRN;
                return;
            }
            _received = (byte)(value & ((1 << DataBits) - 1));
            _status = (byte)((_status & ~ReceiveErrors) | (byte)MOS6551StatusBits.RDRF);
            if (ReceiveInterruptEnabled) RaiseWithLine();
        }

        /// <summary>
        /// Sets the modem inputs; true is a line that is on. A change of the first two interrupts.
        /// </summary>
        /// <param name="dataSetReady">DSR.</param>
        /// <param name="carrier">DCD.</param>
        /// <param name="clearToSend">CTS: the transmitter stops while it is off.</param>
        public void SetModemInputs(bool dataSetReady, bool carrier, bool clearToSend)
        {
            if (clearToSend != _clearToSend)
            {
                _wake?.Invoke();
                _clearToSend = clearToSend;
            }
            const byte inputs = (byte)(MOS6551StatusBits.DSR | MOS6551StatusBits.DCD);
            byte now = (byte)((dataSetReady ? 0 : (byte)MOS6551StatusBits.DSR) | (carrier ? 0 : (byte)MOS6551StatusBits.DCD));
            if ((_status & inputs) == now) return;
            _status = (byte)((_status & ~inputs) | now);
            if (ReceiveInterruptEnabled) RaiseWithLine();
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <inheritdoc/>
        public long ClocksUntilWork()
        {
            if (_sendClocks > 0) return _sendClocks - 1;
            return CanStartSending ? 0 : IWakeableDevice.NoWorkUntilWoken;
        }

        /// <inheritdoc/>
        public override void Clock(in SchedulerTick tick)
        {
            if (_sendClocks > 0)
            {
                _sendClocks -= tick.Clocks;
                if (_sendClocks > 0) return;
                _sendClocks = 0;
                OnCharacterSent?.Invoke(_sending);
            }
            if (!CanStartSending) return;

            // The register empties into the shift register, so the program can give the next character.
            _sending = (byte)(_toSend & ((1 << DataBits) - 1));
            _sendClocks = CharacterClocks;
            _status |= (byte)MOS6551StatusBits.TDRE;
            if (TransmitInterruptEnabled) RaiseWithLine();
        }

        private bool CanStartSending
            => _hasLine && _clearToSend && (_status & (byte)MOS6551StatusBits.TDRE) == 0 && CharacterClocks > 0;

        private void ResetLine()
        {
            _wake?.Invoke();
            _received = 0;
            _sendClocks = 0;
        }

        private byte ReadWithLine(MOS6551Register register, bool peek)
        {
            switch (register)
            {
                case MOS6551Register.Data:
                    if (!peek) _status = (byte)(_status & ~(ReceiveErrors | (byte)MOS6551StatusBits.RDRF));
                    return _received;
                case MOS6551Register.Status:
                    byte value = _status;
                    if (!peek) SetInterrupt(false);
                    return value;
                case MOS6551Register.Command:
                    return _command;
                default:
                    return _control;
            }
        }

        private void WriteWithLine(MOS6551Register register, byte value)
        {
            _wake?.Invoke();
            switch (register)
            {
                case MOS6551Register.Data:
                    _toSend = value;
                    _status = (byte)(_status & ~(byte)MOS6551StatusBits.TDRE);
                    break;
                case MOS6551Register.Status:
                    // The programmed reset clears command bits 0 to 4 and the overrun bit.
                    _command &= CommandProgramReset;
                    _status = (byte)(_status & ~(byte)MOS6551StatusBits.OVRN);
                    break;
                case MOS6551Register.Command:
                    _command = value;
                    if (TransmitInterruptEnabled && (_status & (byte)MOS6551StatusBits.TDRE) != 0) RaiseWithLine();
                    break;
                default:
                    _control = value;
                    break;
            }
        }

        // No interrupt comes while the chip is off.
        private void RaiseWithLine()
        {
            if (DataTerminalReady) SetInterrupt(true);
        }
    }
}
