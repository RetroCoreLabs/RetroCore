//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.WesternDigital.SCSI.WD33C93
{
    /// <summary>
    /// Tells of a change of one of the chip's output pins.
    /// </summary>
    /// <param name="asserted">
    /// True when the pin asks for something now.
    /// </param>
    public delegate void WD33C93LineChanged(bool asserted);

    /// <summary>
    /// The Western Digital WD33C93A SCSI bus controller, as an initiator.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Written from the data sheet of December 1990. The chip is reached through one address pin: A0 = 0
    /// writes the register number and reads the auxiliary status, A0 = 1 reaches the chosen register,
    /// and the number then goes up by one.
    /// </para>
    /// <para>
    /// It is on its <see cref="SCSIBus"/> through a connection it holds as a part
    /// (<c>ScsiChipConnection</c>) and is clocked with the bus, at its own input clock. It is not registered
    /// with the scheduler: a clock from there does nothing. The card that carries the chip runs the bus,
    /// serves <see cref="DmaRequest"/> and wires the interrupt.
    /// Between two steps of a selection or a transfer the chip only counts, and while it waits for the
    /// target or the host it does not count either, so the card can sleep.
    /// </para>
    /// <para>
    /// Not here: the target role, reselection (no target in this library leaves the bus in the middle of
    /// a command), Translate Address, parity and synchronous timing. A command that is not here answers
    /// "invalid command".
    /// </para>
    /// </remarks>
    [Chip(14_318_180,
        Name = "WD33C93A",
        Description = "SCSI bus controller - 12-byte buffer, runs a whole SCSI command from one Select-and-Transfer",
        Manufacturer = "Western Digital",
        PartNumber = "WD33C93A",
        Year = 1990)]
    [ChipIndirectRegisterMap(typeof(WD33C93Register))]
    public sealed partial class WD33C93A : ChipBase, IIndirectRegisterFile, IScsiBusChip
    {
        /// <summary>
        /// The bytes the internal buffer holds (data sheet, section 6.2.21).
        /// </summary>
        public const int BufferBytes = 12;

        private const SCSIControl OwnLines = SCSIControl.Busy | SCSIControl.Select | SCSIControl.Attention | SCSIControl.Acknowledge;

        private const byte AdvancedFeatures = 0x08;     // own ID, EAF
        private const byte EndingDisconnect = 0x08;     // control, EDI
        private const byte IntermediateDisconnect = 0x04; // control, IDI
        private const byte EnableReselection = 0x80;    // source ID, ER
        private const byte DirectionIn = 0x40;          // destination ID, DPD

        // The place of the chip on its bus: its lines, and the calls of the bus.
        private readonly ScsiChipConnection _bus;
        private readonly long _clockHz;
        private readonly byte[] _registers = new byte[0x20];
        private readonly byte[] _buffer = new byte[BufferBytes];

        private int _bufferStart;
        private int _bufferCount;
        private int _address;
        private int _divisor;
        private bool _advanced;
        private bool _interrupt;
        private bool _commandIgnored;
        private bool _dmaRequest;

        /// <summary>
        /// The INTRQ pin changed.
        /// </summary>
        public event WD33C93LineChanged? OnInterruptChanged;

        /// <summary>
        /// The DRQ pin changed. The handler may move bytes at once.
        /// </summary>
        public event WD33C93LineChanged? OnDmaRequestChanged;

        /// <summary>
        /// Puts the chip on a bus. It must be the first device there, so that it is clocked before the
        /// targets.
        /// </summary>
        /// <param name="bus">
        /// The SCSI bus.
        /// </param>
        /// <param name="clockHz">
        /// The input clock in Hz, 8 to 16 MHz. The bus must be clocked at this rate.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="clockHz"/> is not above 0.
        /// </exception>
        public WD33C93A(SCSIBus bus, int clockHz)
        {
            if (clockHz <= 0) throw new ArgumentOutOfRangeException(nameof(clockHz), clockHz, "The chip needs a clock.");
            _bus = new ScsiChipConnection(bus, 0, clockHz, this) { DeviceName = "WD33C93A" };
            _clockHz = clockHz;
            Name = "WD33C93A";
            DeviceStart();
        }

        /// <summary>
        /// True while the INTRQ pin is up.
        /// </summary>
        public bool InterruptRequest => _interrupt;

        /// <summary>
        /// True while the DRQ pin asks for a byte to be written, or offers one to be read.
        /// </summary>
        public bool DmaRequest => _dmaRequest;

        /// <summary>
        /// True while the bytes of the DMA request go from the SCSI bus to the host.
        /// </summary>
        public bool DmaIsInput => _dataIn;

        /// <summary>
        /// Sets the chip to its state at power-on: every register is cleared. The constructor does it.
        /// </summary>
        public void DeviceStart()
        {
            Array.Clear(_registers);
            _address = 0;
            _bus.ControlWait(SCSIControl.Busy | SCSIControl.Request, SCSIControl.All);
            DeviceReset();
        }

        /// <summary>
        /// The MR pin was pulled low and let go. Registers $01 to $15 and the command register keep
        /// their contents (data sheet, section 6.3.1).
        /// </summary>
        public void DeviceReset()
        {
            _registers[(int)WD33C93Register.OwnId] = 0;
            _registers[(int)WD33C93Register.SourceId] &= 0x0F;
            TakeOwnId();
            StopAll();
            _commandIgnored = false;
            SetInterrupt(false);
            // How long the chip needs is not in the data sheet; here it is one clock.
            Answer(WD33C93Status.Reset);
        }

        /// <inheritdoc/>
        public override void Reset() => DeviceReset();

        /// <summary>
        /// Reads the chip.
        /// </summary>
        /// <param name="a0">
        /// The address pin: false for the auxiliary status, true for the chosen register.
        /// </param>
        /// <returns>
        /// The byte; $FF for a register that does not exist.
        /// </returns>
        public byte Read(bool a0)
        {
            if (!a0) return (byte)AuxiliaryStatus();
            byte value = Peek(true);
            switch ((WD33C93Register)_address)
            {
                case WD33C93Register.ScsiStatus:
                    SetInterrupt(false);
                    // An event that came while the interrupt was up is told now.
                    Wake();
                    break;
                case WD33C93Register.Data:
                    if ((AuxiliaryStatus() & WD33C93AuxiliaryStatus.DataReady) != 0 && _dataIn) value = TakeFromBuffer();
                    break;
            }
            NextAddress();
            return value;
        }

        /// <summary>
        /// Looks at what a read would give, without changing anything.
        /// </summary>
        /// <param name="a0">
        /// The address pin, as for <see cref="Read"/>.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public byte Peek(bool a0) => a0 ? PeekRegister((byte)_address) : (byte)AuxiliaryStatus();

        /// <summary>
        /// Looks at a register by its number, without changing anything.
        /// </summary>
        /// <param name="number">
        /// The register, $00 to $1F.
        /// </param>
        /// <returns>
        /// The byte; $FF for a register that does not exist.
        /// </returns>
        public byte PeekRegister(byte number)
        {
            int register = number & 0x1F;
            if (register == (int)WD33C93Register.AuxiliaryStatus) return (byte)AuxiliaryStatus();
            if (register > (int)WD33C93Register.Data) return 0xFF;
            if (register == (int)WD33C93Register.Data && _dataIn && _bufferCount > 0) return _buffer[_bufferStart];
            return _registers[register];
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex) => PeekRegister((byte)registerIndex);

        /// <summary>
        /// Writes the chip.
        /// </summary>
        /// <param name="a0">
        /// The address pin: false for the register number, true for the chosen register.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void Write(bool a0, byte value)
        {
            if (!a0)
            {
                _address = value & 0x1F;
                return;
            }
            switch ((WD33C93Register)_address)
            {
                case WD33C93Register.Command:
                    WriteCommand(value);
                    break;
                case WD33C93Register.Data:
                    _registers[_address] = value;
                    if ((AuxiliaryStatus() & WD33C93AuxiliaryStatus.DataReady) != 0 && !_dataIn) PutInBuffer(value);
                    break;
                default:
                    if (_address < (int)WD33C93Register.ScsiStatus) _registers[_address] = value;
                    break;
            }
            NextAddress();
        }

        /// <summary>
        /// The DMA chip takes a byte: DACK with RE. Only while <see cref="DmaRequest"/> is up.
        /// </summary>
        /// <returns>
        /// The byte.
        /// </returns>
        public byte ReadDma() => _dmaRequest && _dataIn ? TakeFromBuffer() : _registers[(int)WD33C93Register.Data];

        /// <summary>
        /// The DMA chip gives a byte: DACK with WE. Only while <see cref="DmaRequest"/> is up.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void WriteDma(byte value)
        {
            if (_dmaRequest && !_dataIn) PutInBuffer(value);
        }

        // The registers after which the number does not go up: data sheet, section 6.2.2.
        private void NextAddress()
        {
            if (_address == (int)WD33C93Register.Command || _address == (int)WD33C93Register.Data
                || _address == (int)WD33C93Register.AuxiliaryStatus) return;
            _address++;
        }

        // CIP is never seen: the time the chip needs to read a command is not in the data sheet.
        private WD33C93AuxiliaryStatus AuxiliaryStatus()
        {
            WD33C93AuxiliaryStatus status = WD33C93AuxiliaryStatus.None;
            if (_interrupt) status |= WD33C93AuxiliaryStatus.Interrupt;
            if (_commandIgnored) status |= WD33C93AuxiliaryStatus.LastCommandIgnored;
            if (_command != 0) status |= WD33C93AuxiliaryStatus.Busy;
            if (HostIsWanted() && !UsesDma()) status |= WD33C93AuxiliaryStatus.DataReady;
            return status;
        }

        // ── Buffer ──────────────────────────────────────────────────────────

        // A byte waits for the host, or there is room for one the host has yet to give.
        private bool HostIsWanted() => _dataIn ? _bufferCount > 0 : _hostBytes > 0 && _bufferCount < BufferBytes;

        // DMA serves the two data phases only; modes 001 (burst) and 100 (single byte), section 6.2.4.
        // Mode 010 makes the chip the master of a buffer of its own and is not here.
        private bool UsesDma()
        {
            int mode = _registers[(int)WD33C93Register.Control] >> 5;
            return _dataPhase && (mode == 1 || mode == 4);
        }

        private byte TakeFromBuffer()
        {
            byte value = _buffer[_bufferStart];
            _bufferStart = (_bufferStart + 1) % BufferBytes;
            _bufferCount--;
            _registers[(int)WD33C93Register.Data] = value;
            Wake();
            UpdateDmaRequest();
            return value;
        }

        private void PutInBuffer(byte value)
        {
            _hostBytes--;
            Append(value);
            Wake();
            UpdateDmaRequest();
        }

        private void Append(byte value)
        {
            _buffer[(_bufferStart + _bufferCount) % BufferBytes] = value;
            _bufferCount++;
        }

        private void EmptyBuffer()
        {
            _bufferStart = 0;
            _bufferCount = 0;
            _hostBytes = 0;
        }

        // ── Pins ────────────────────────────────────────────────────────────

        private void UpdateDmaRequest()
        {
            bool wanted = UsesDma() && HostIsWanted();
            if (wanted == _dmaRequest) return;
            _dmaRequest = wanted;
            OnDmaRequestChanged?.Invoke(wanted);
        }

        private void SetInterrupt(bool up)
        {
            if (up == _interrupt) return;
            _interrupt = up;
            OnInterruptChanged?.Invoke(up);
        }

        // Section 6.2.3: divide by 2, 3 or 4; 11 is not defined and taken as 4 here.
        private void TakeOwnId()
        {
            byte own = _registers[(int)WD33C93Register.OwnId];
            _bus.ScsiId = own & 7;
            _advanced = (own & AdvancedFeatures) != 0;
            _divisor = Math.Min(4, (own >> 6) + 2);
        }
    }
}
