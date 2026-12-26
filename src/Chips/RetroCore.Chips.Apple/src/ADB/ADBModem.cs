//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Apple.ADB
{
    /// <summary>
    /// CUDA-style ADB+PRAM+RTC controller (PIC1654S running CUDA firmware).
    /// </summary>
    /// <remarks>
    /// <para>Used by the later Mac IIsi, LC family, Color Classic, Quadra
    /// series and PowerBook 1xx — NOT by Mac IIci. For IIci use
    /// <see cref="AppleADBModem"/> (Apple 342S0440-B) instead.</para>
    ///
    /// <para>This class implements the VIA1 ORB bit-bang register protocol
    /// (data / clock / TIP on PB0-2) with a 256-byte register file. The
    /// ROM's <c>DiagTest8A</c> writes patterns across all 256 addresses and
    /// reads them back — this implementation behaves as plain read/write
    /// storage which is enough to pass that test.</para>
    /// </remarks>
    // Cli chip-browser decoration (retrocore-chip-cli-decoration skill): [Chip] identity only.
    // NO [ChipRegisterMap] — the CUDA PIC has no bus-mapped registers; the host communicates with it
    // bit-serially through the VIA (shift register + handshake lines), not via memory-mapped
    // registers. chip.ports correctly reports "no register map".
    [Chip(0,
        Name = "Apple CUDA",
        Description = "PIC1654S running CUDA firmware — ADB + PRAM + RTC + power management. Used by Mac IIsi, LC, Color Classic, IIvi/IIvx, Quadra, PowerBook 1xx (NOT Mac IIci which uses Apple 342S0440-B ADB Modem instead).",
        Manufacturer = "Apple",
        PartNumber = "343-0030-A",
        Year = 1990)]
    public class ADBModem : ChipBase
    {
        #region Fields

        // ── 256-byte register file (CUDA internal storage) ──
        // The ROM's DiagTest8A writes patterns to all 256 addresses and reads them back.
        // This must behave as simple read/write storage for the test to pass.
        readonly byte[] _registers = new byte[256];

        // ── VIA1 ORB bit state (directly mapped to hardware pins) ──
        //   Bit 0: data line (bidirectional)
        //   Bit 1: clock line (driven by CPU)
        //   Bit 2: TIP (Transaction In Progress, driven by CPU)
        byte _dataOut;          // CUDA's output on bit 0 (what CPU reads)
        byte _lastClock;        // Last clock state seen (for edge detection)
        bool _tipActive;        // TIP is active (bit 2 = 0 = transaction in progress)

        // ── Bit-bang shift register state ──
        byte _shiftIn;          // Byte being assembled from incoming bits
        byte _shiftOut;         // Byte being sent out one bit at a time
        int _bitCount;          // Number of bits shifted so far (0-7)
        bool _isReceiving;      // true = CPU is sending to CUDA, false = CUDA is sending to CPU

        // ── Transaction state machine ──
        CudaPhase _phase;       // Current phase of the CUDA transaction
        byte _currentAddress;   // Register address for current transaction
        bool _isReadCommand;    // true if current command is a read (addr bit 7 set)

        // ── IRQ state ──
        bool _irqPending;

        // ── ADB bus reference (for future keyboard/mouse integration) ──
        readonly ADBBus _adbBus;

        #endregion Fields

        #region Constants

        /// <summary>CUDA register for error status (used by failure handler at ROM+0x439FE).</summary>
        const byte REG_ERROR_STATUS = 0xF9;

        /// <summary>CUDA registers for error code reporting (ROM+0x43A20).</summary>
        const byte REG_ERROR_CODE_BASE = 0xF0; // 0xF0-0xF3 = 4-byte error code

        /// <summary>CUDA registers for test ID reporting (ROM+0x43A3C).</summary>
        const byte REG_TEST_ID_BASE = 0xFA; // 0xFA-0xFB = 2-byte test ID

        #endregion Constants

        #region Constructor

        /// <summary>
        /// Create a CUDA controller connected to the given ADB bus.
        /// </summary>
        public ADBModem(ADBBus adbBus, string name = "ADBModem")
        {
            Name = name;
            _adbBus = adbBus ?? throw new ArgumentNullException(nameof(adbBus));
            Reset();
        }

        #endregion Constructor

        #region Properties

        /// <summary>The ADB bus connected to this modem.</summary>
        public ADBBus Bus => _adbBus;

        /// <summary>True if IRQ is pending (VIA PB3 active low: true = line low).</summary>
        public bool IrqPending => _irqPending;

        #endregion Properties

        #region Public Methods

        /// <summary>
        /// Reset CUDA to power-on state. Clears all registers and state.
        /// </summary>
        public sealed override void Reset()
        {
            Array.Clear(_registers, 0, 256);

            // Initialize PRAM with valid structure and checksum.
            // The ROM reads PRAM via _ReadXPRam (A052) and validates it.
            // Invalid PRAM causes ~15,000 retry loops.
            _registers[0x00] = 0xA5;
            _registers[0x01] = 0x5A;
            _registers[0x08] = 0x01;
            _registers[0x10] = 0x00;
            _registers[0x30] = 0x5F;
            _registers[0x31] = 0x37;
            _registers[0x32] = 0x59;
            _registers[0x33] = 0xDF;
            _registers[0x40] = 0x01;
            _registers[0x77] = 0x01;
            _registers[0x8A] = 0x05;

            ushort sum = 0;
            for (int i = 0; i < 0xFE; i++)
                sum += _registers[i];
            _registers[0xFE] = (byte)(sum >> 8);
            _registers[0xFF] = (byte)(sum & 0xFF);

            _dataOut = 0;
            _lastClock = 1;
            _tipActive = false;
            _shiftIn = 0;
            _shiftOut = 0;
            _bitCount = 0;
            _isReceiving = true;
            _phase = CudaPhase.Idle;
            _currentAddress = 0;
            _isReadCommand = false;
            _irqPending = false;

            _adbBus.Reset();
        }

        /// <summary>
        /// Called when VIA1 Port B is WRITTEN by the CPU.
        /// Extracts bits 0-2 and processes the CUDA bit-bang protocol.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void WritePortB(byte portBValue)
        {
            byte data = (byte)(portBValue & 1);
            byte clock = (byte)((portBValue >> 1) & 1);
            byte tip = (byte)((portBValue >> 2) & 1);

            bool tipNowActive = (tip == 0);

            if (tipNowActive && !_tipActive)
                OnTipStart();
            else if (!tipNowActive && _tipActive)
                OnTipEnd();
            _tipActive = tipNowActive;

            if (clock == 0 && _lastClock == 1)
            {
                // Falling edge — prepare
            }
            else if (clock == 1 && _lastClock == 0)
            {
                OnClockRisingEdge(data);
            }
            _lastClock = clock;
        }

        /// <summary>
        /// Read VIA1 Port B bits contributed by CUDA.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public byte ReadPortBBits()
        {
            byte val = _dataOut;
            val |= _irqPending ? (byte)0x00 : (byte)0x08;
            return val;
        }

        /// <summary>Advance CUDA timing (delegates to ADB bus).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Clock(int elapsedTicks)
        {
            _adbBus.Clock(elapsedTicks);
        }

        /// <summary>
        /// Set the newaction (PB4-5) bits. Currently a no-op in this HLE.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void SetViaState(byte state)
        {
            // PB4-PB5 "newaction" bits — absorbed, not currently used in HLE
        }

        /// <summary>Direct read of a CUDA register (for debugging/testing).</summary>
        public byte ReadRegister(byte address) => _registers[address];

        /// <summary>Direct write to a CUDA register (for debugging/testing).</summary>
        public void WriteRegister(byte address, byte value) => _registers[address] = value;

        #endregion Public Methods

        #region Private Methods — Protocol State Machine

        private void OnTipStart()
        {
            _phase = CudaPhase.ReceivingAddress;
            _shiftIn = 0;
            _bitCount = 0;
            _isReceiving = true;
        }

        private void OnTipEnd()
        {
            _phase = CudaPhase.Idle;
            _bitCount = 0;
            _isReceiving = true;
            _dataOut = 0;
        }

        private void OnClockRisingEdge(byte dataBit)
        {
            switch (_phase)
            {
                case CudaPhase.Idle:
                    break;

                case CudaPhase.ReceivingAddress:
                    _shiftIn = (byte)((_shiftIn << 1) | (dataBit & 1));
                    _bitCount++;
                    if (_bitCount >= 8)
                        ProcessAddressByte(_shiftIn);
                    break;

                case CudaPhase.DataPhase:
                    if (_isReceiving)
                    {
                        _shiftIn = (byte)((_shiftIn << 1) | (dataBit & 1));
                        _bitCount++;
                        if (_bitCount >= 8)
                        {
                            _registers[_currentAddress] = _shiftIn;
                            _phase = CudaPhase.Idle;
                        }
                    }
                    break;

                case CudaPhase.SendingResponse:
                    _dataOut = (byte)((_shiftOut >> 7) & 1);
                    _shiftOut <<= 1;
                    _bitCount++;
                    if (_bitCount >= 8)
                        _phase = CudaPhase.Idle;
                    break;
            }
        }

        private void ProcessAddressByte(byte addrByte)
        {
            _isReadCommand = (addrByte & 0x80) != 0;
            _currentAddress = (byte)(addrByte & 0x7F);

            if (_isReadCommand)
            {
                _shiftOut = _registers[_currentAddress];
                _bitCount = 0;
                _isReceiving = false;
                _phase = CudaPhase.SendingResponse;
                _dataOut = 0;
            }
            else
            {
                _shiftIn = 0;
                _bitCount = 0;
                _isReceiving = true;
                _phase = CudaPhase.DataPhase;
            }
        }

        #endregion Private Methods — Protocol State Machine

        #region Nested Types

        enum CudaPhase : byte
        {
            Idle,
            ReceivingAddress,
            DataPhase,
            SendingResponse,
        }

        #endregion Nested Types
    }
}
