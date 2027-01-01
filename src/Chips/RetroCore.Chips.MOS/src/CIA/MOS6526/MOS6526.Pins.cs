//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    // The pins of the chip: its place on the bus, the ports, FLAG, TOD, the serial port and the interrupt output.
    public partial class MOS6526
    {
        private const uint RegisterBits = 0x0F;     // the 16 registers repeat through the whole block
        private const uint FirstClockRegister = (uint)Register.TOD10TH;
        private const int TimerAPin = 0x40;
        private const int TimerBPin = 0x80;

        private byte _shownPortB = 0xFF;            // the pins of port B as last told to the machine
        private bool _flagPin = true;

        // ── Ports ───────────────────────────────────────────────────────────

        /// <summary>
        /// Raised when a port or its direction is written, and when a timer changes its pin of port B.
        /// </summary>
        public event CiaPortWrite? OnPortWrite;

        /// <summary>
        /// Raised when a port is read: the machine says which pins it holds low.
        /// </summary>
        public event CiaPortRead? OnPortRead;

        /// <summary>
        /// Level of the PC pin, on change: low for one clock after each read or write of port B.
        /// </summary>
        public event CiaLineOutput? OnPcOutput
        {
            add => _handshake.OnOutput += value;
            remove => _handshake.OnOutput -= value;
        }

        /// <summary>
        /// True while <see cref="OnPortRead"/> is raised for a look at the pins and not for a read of the processor.
        /// </summary>
        public bool IsPeeking { get; private set; }

        /// <summary>
        /// Connects pins of port A to ground, or takes the connection away. A pin held low reads 0, an output too.
        /// </summary>
        /// <param name="mask">
        /// One bit for each pin: 0 = held low.
        /// </param>
        public void SetPortAInputMask(byte mask) => _portA.OutsideMask = mask;

        /// <summary>
        /// Connects pins of port B to ground, or takes the connection away. A pin held low reads 0, an output too.
        /// </summary>
        /// <param name="mask">
        /// One bit for each pin: 0 = held low.
        /// </param>
        public void SetPortBInputMask(byte mask) => _portB.OutsideMask = mask;

        /// <summary>
        /// The pins of port B, without the effects of a read.
        /// </summary>
        /// <returns>
        /// The levels.
        /// </returns>
        public byte PeekPortB() => PeekByte((uint)Register.PRB);

        /// <summary>
        /// The output latch of port A, whatever the direction of its pins.
        /// </summary>
        /// <returns>
        /// The latch.
        /// </returns>
        public byte ReadPortALatch() => _portA.Latch;

        // ── FLAG and TOD ────────────────────────────────────────────────────

        /// <summary>
        /// Sets the level of the FLAG pin. Its falling edge is an interrupt source.
        /// </summary>
        /// <param name="level">
        /// True = high.
        /// </param>
        public void SetFlagInput(bool level)
        {
            if (_flagPin && !level)
            {
                _wake?.Invoke();
                _flagFell = true;
            }
            _flagPin = level;
        }

        /// <summary>
        /// Sets the level of the TOD pin of an 8520, whose counter counts the rising edges. The time of day of the other
        /// chips gets its pulses through <see cref="SetTodPinRate"/>, and this call does nothing there.
        /// </summary>
        /// <param name="level">
        /// True = high.
        /// </param>
        public void SetTodInput(bool level)
        {
            if (_eventCounter != null)
            {
                _wake?.Invoke();
                _eventCounter.SetPin(level, _now);
            }
        }

        /// <summary>
        /// The 8520 also compares its alarm in the one clock in which the counter has changed only halfway.
        /// </summary>
        public bool TodRollOverFault
        {
            get => _eventCounter != null && _eventCounter.ComparesHalfChangedCount;
            set
            {
                if (_eventCounter != null)
                {
                    _eventCounter.ComparesHalfChangedCount = value;
                }
            }
        }

        /// <summary>
        /// Puts the mains frequency on the TOD pin of a chip with a time of day.
        /// </summary>
        /// <param name="clockRate">
        /// Clocks of the chip in a second.
        /// </param>
        /// <param name="pulseRate">
        /// Pulses on the pin in a second, 50 or 60.
        /// </param>
        public void SetTodPinRate(uint clockRate, uint pulseRate)
        {
            _wake?.Invoke();
            _timeOfDay?.SetPinRate(clockRate, pulseRate, _now);
        }

        /// <summary>
        /// Lets the time of day count straight from the clock of the chip, without the pin and its divider.
        /// </summary>
        /// <param name="cyclesPerTenth">
        /// Clocks for a tenth of a second.
        /// </param>
        public void SetTodCyclesPerTenth(uint cyclesPerTenth)
        {
            _wake?.Invoke();
            _timeOfDay?.SetClocksPerTenth(cyclesPerTenth, _now);
        }

        // ── Serial port ─────────────────────────────────────────────────────

        /// <summary>
        /// Level the chip puts on its SP pin, on change. False = pulled low.
        /// </summary>
        public event CiaLineOutput? OnSpOutput
        {
            add => _serial.OnSpOutput += value;
            remove => _serial.OnSpOutput -= value;
        }

        /// <summary>
        /// Level the chip puts on its CNT pin, on change. False = pulled low.
        /// </summary>
        public event CiaLineOutput? OnCntOutput
        {
            add => _serial.OnCntOutput += value;
            remove => _serial.OnCntOutput -= value;
        }

        /// <summary>
        /// The serial port has been turned round: true = output. A reset does not raise it.
        /// </summary>
        public event CiaLineOutput? OnSerialDirectionChanged;

        /// <summary>
        /// The program has written the serial data register, whatever the direction.
        /// </summary>
        public event CiaSerialByteSent? OnSdrWrite;

        /// <summary>
        /// A byte has gone out: CNT has risen for its last bit.
        /// </summary>
        public event CiaSerialByteSent? OnSerialOutput
        {
            add => _serial.OnByteSent += value;
            remove => _serial.OnByteSent -= value;
        }

        /// <summary>
        /// A byte has come in.
        /// </summary>
        public event CiaSerialByteReceived? OnSerialInput
        {
            add => _serial.OnByteReceived += value;
            remove => _serial.OnByteReceived -= value;
        }

        /// <summary>
        /// A bit has been taken from the SP pin.
        /// </summary>
        public event CiaLineOutput? OnSerialBitInput
        {
            add => _serial.OnBitReceived += value;
            remove => _serial.OnBitReceived -= value;
        }

        /// <summary>
        /// The serial port receives.
        /// </summary>
        public bool SerialInputMode => !_serial.IsOutput;

        /// <summary>
        /// The mask lets the serial port interrupt.
        /// </summary>
        public bool SerialInterruptEnabled => (_interrupt.Mask & (int)IcrFlags.SP) != 0;

        /// <summary>
        /// Sets the level from outside on the SP pin.
        /// </summary>
        /// <param name="level">
        /// True = high.
        /// </param>
        public void SetSpInput(bool level) => _serial.SetSpInput(level);

        /// <summary>
        /// Sets the level from outside on the CNT pin. A rising edge takes a bit into the serial port and counts in a
        /// timer that counts CNT.
        /// </summary>
        /// <param name="level">
        /// True = high.
        /// </param>
        public void SetCntInput(bool level)
        {
            _wake?.Invoke();
            _serial.SetCntInput(level);
        }

        /// <summary>
        /// Puts a whole byte into the serial data register, with its interrupt flag, whatever the direction.
        /// </summary>
        /// <param name="data">
        /// The byte.
        /// </param>
        public void QueueSerialInput(byte data)
        {
            _wake?.Invoke();
            _serial.ReceiveByte(data);
        }

        /// <summary>
        /// The same for a byte another chip has sent. Only a port that receives takes it.
        /// </summary>
        /// <param name="data">
        /// The byte.
        /// </param>
        /// <returns>
        /// True when the port has taken the byte.
        /// </returns>
        public bool DeliverFastSerialByte(byte data)
        {
            if (_serial.IsOutput)
            {
                return false;
            }
            QueueSerialInput(data);
            return true;
        }

        // ── Interrupt ───────────────────────────────────────────────────────

        /// <inheritdoc/>
        public event InterruptLineChanged? OnInterruptChanged
        {
            add => _interrupt.OnLineChanged += value;
            remove => _interrupt.OnLineChanged -= value;
        }

        /// <summary>
        /// The chip pulls its interrupt pin low.
        /// </summary>
        public bool FlagIrq => _interrupt.IsLineLow;

        // ── Bus ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Raised when the processor has read a register.
        /// </summary>
        public event CiaRegisterRead? OnRegisterRead;

        /// <inheritdoc/>
        public uint StartAddress { get; private set; }

        /// <inheritdoc/>
        public uint EndAddress { get; private set; }

        /// <inheritdoc/>
        public uint Size => EndAddress - StartAddress + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        /// <summary>
        /// Sets the block of addresses the chip is selected in.
        /// </summary>
        /// <param name="startAddress">
        /// First address.
        /// </param>
        /// <param name="endAddress">
        /// Last address.
        /// </param>
        public void SetAddressRange(uint startAddress, uint endAddress)
        {
            StartAddress = startAddress;
            EndAddress = endAddress;
            OnAddressesChanged();
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;

        // ── Inside ──────────────────────────────────────────────────────────

        // A timer that is on its pin takes the place of the latch bit and makes the pin an output.
        private byte DrivenPortB()
        {
            int pins = _portB.Driven;
            if (_timerA.IsOnPin)
            {
                pins = _timerA.PinLevel ? pins | TimerAPin : pins & ~TimerAPin;
            }
            if (_timerB.IsOnPin)
            {
                pins = _timerB.PinLevel ? pins | TimerBPin : pins & ~TimerBPin;
            }
            return (byte)pins;
        }

        private byte PortBOutputs()
        {
            int timers = (_timerA.IsOnPin ? TimerAPin : 0) | (_timerB.IsOnPin ? TimerBPin : 0);
            return (byte)(_portB.Direction | timers);
        }

        private void ShowPortA() => OnPortWrite?.Invoke(PortType.PORT_A, _portA.Driven);

        // Tells the machine the pins of port B: after a write always, else when a timer has changed one.
        private void ShowPortB(bool isWrite)
        {
            byte pins = DrivenPortB();
            if (isWrite || pins != _shownPortB)
            {
                _shownPortB = pins;
                OnPortWrite?.Invoke(PortType.PORT_B, pins);
            }
        }

        private byte ReadPortA()
        {
            byte outside = 0xFF;
            OnPortRead?.Invoke(PortType.PORT_A, ref outside);
            return _portA.Pins(_portA.Driven, _portA.Direction, outside);
        }

        private byte ReadPortB()
        {
            byte outside = 0xFF;
            OnPortRead?.Invoke(PortType.PORT_B, ref outside);
            return _portB.Pins(DrivenPortB(), PortBOutputs(), outside);
        }

        private void SetSerialDirection(bool output)
        {
            if (output != _serial.IsOutput)
            {
                _serial.SetDirection(output);
                OnSerialDirectionChanged?.Invoke(output);
            }
        }
    }
}
