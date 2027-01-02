//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.M68000
{
    /// <summary>
    /// Raised when the guest writes a byte to the UART transmit register ($21).
    /// </summary>
    /// <param name="value">Byte the guest wrote.</param>
    public delegate void Generic68000SerialOutput(byte value);

    /// <summary>
    /// Memory-mapped polled UART used by the Generic 68000 test bench.
    /// </summary>
    /// <remarks>
    /// Register layout (4 bytes at the configured base address, default $20):
    /// - $20 — TX status. Always reads 0xFF (always ready to transmit).
    /// - $21 — TX data. Writing a byte fires <see cref="OnTransmit"/>.
    /// - $22 — RX status. Reads 0xFF when the input queue has data, 0x00 otherwise.
    /// - $23 — RX data. Dequeues one byte from the input queue (returns 0 when empty).
    ///
    /// Same protocol as Gordon Brandly's MC68000 Tiny BASIC v1.2 console — same
    /// ROM image runs unmodified.
    /// </remarks>
    [Chip(0,
        Name = "Console port",
        Description = "Simple console port for the generic 68000 machine; not a real chip")]
    [ChipRegisterMap(typeof(Generic68000SerialRegister))]
    public sealed class Generic68000Serial : ChipBase, IMemoryDevice
    {
        private readonly Queue<byte> _rxQueue = new Queue<byte>();
        private readonly uint _startAddress;
        private readonly uint _endAddress;
        private ushort _memoryType;

        /// <summary>Fired on every write to the TX data register ($21).</summary>
        public event Generic68000SerialOutput? OnTransmit;

        /// <summary>
        /// Construct a serial port at the given base address. Default base is $20
        /// (matches the Tiny BASIC ROM expectations).
        /// </summary>
        /// <param name="startAddress">First byte of the 4-byte register window.</param>
        /// <param name="name">Diagnostic name shown in logs / UI.</param>
        public Generic68000Serial(uint startAddress = 0x20, string name = "Generic68000-UART")
        {
            Name = name;
            _startAddress = startAddress;
            _endAddress = startAddress + 3;
        }

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => 4;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// Push a host byte (typically a keystroke) into the receive queue. The next
        /// guest read of $22 returns 0xFF; the next read of $23 dequeues this byte.
        /// </summary>
        /// <param name="value">Byte to enqueue.</param>
        public void PushKey(byte value)
        {
            _rxQueue.Enqueue(value);
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            uint offset = address - _startAddress;
            switch (offset)
            {
                case 0x00: return 0xFF;
                case 0x02: return (byte)(_rxQueue.Count > 0 ? 0xFF : 0x00);
                case 0x03: return _rxQueue.Count > 0 ? _rxQueue.Dequeue() : (byte)0;
                default: return 0x00;
            }
        }

        /// <inheritdoc/>
        public override byte PeekByte(uint address)
        {
            // Only the receive register changes anything when it is read: it gives its character away.
            if (address - _startAddress != 0x03) return ReadByte(address);
            return _rxQueue.TryPeek(out byte waiting) ? waiting : (byte)0;
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _startAddress;
            if (offset == 0x01)
            {
                OnTransmit?.Invoke(value);
            }
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _rxQueue.Clear();
        }
    }
}
