//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Ibm.Diagnostics
{
    /// <summary>
    /// Raised when the BIOS writes a byte to the POST diagnostic port.
    /// </summary>
    /// <param name="code">The POST progress code that was written.</param>
    /// <param name="sequence">1-based count of POST codes written since reset.</param>
    public delegate void PostCodeHandler(byte code, int sequence);

    /// <summary>
    /// Registers exposed by the <see cref="PostCodePort"/> at its single I/O port.
    /// </summary>
    public enum PostCodeRegister
    {
        /// <summary>The port-80h POST data latch — the byte the BIOS last wrote during power-on self-test.</summary>
        [Description("POST code latch — last boot-progress byte written by the BIOS to port 80h")]
        [ChipRegisterBits(typeof(PostCodeBits), Access = RegisterAccess.ReadWrite)]
        PostCode = 0,
    }

    /// <summary>
    /// Bit layout of the POST code latch. The byte is an opaque progress code, not a
    /// bit-field, so the decode simply names the nibbles a POST card's LEDs display.
    /// </summary>
    [System.Flags]
    public enum PostCodeBits : byte
    {
        /// <summary>Low nibble (bits 0-3) — the low hex digit shown on the POST card's right display.</summary>
        [Description("Low nibble — right hex digit on the POST card")]
        LowNibble = 0x0F,

        /// <summary>High nibble (bits 4-7) — the high hex digit shown on the POST card's left display.</summary>
        [Description("High nibble — left hex digit on the POST card")]
        HighNibble = 0xF0,
    }

    /// <summary>
    /// Emulates an IBM PC / XT POST diagnostic card on I/O port <c>0x80</c>.
    /// </summary>
    /// <remarks>
    /// During power-on self-test the BIOS writes single-byte progress codes to
    /// port <c>0x80</c>. A real diagnostic card latches the last value and shows
    /// it on a two-digit hex display, so a technician can see exactly where a
    /// dead machine hung. This chip captures the same codes and raises
    /// <see cref="OnPostCode"/> so a host can log the boot sequence.
    ///
    /// The port is write-only on real hardware; reads here return the last
    /// latched value (a convenience for tests / debuggers) and have no side
    /// effect, so the default debug-peek path needs no override.
    /// </remarks>
    [Chip(0,
        Name = "POST Port 80h",
        Description = "POST diagnostic card — latches the BIOS power-on self-test progress codes written to port 80h",
        Manufacturer = "IBM",
        PartNumber = "POST-80h",
        Year = 1981)]
    [ChipRegisterMap(typeof(PostCodeRegister))]
    public sealed class PostCodePort : ChipBase, IIODevice
    {
        private readonly uint _port;
        private byte _lastPostCode;
        private int _postCodeCount;

        /// <summary>Raised on every write to the POST port, carrying the code and its 1-based sequence number.</summary>
        public event PostCodeHandler? OnPostCode;

        /// <summary>
        /// Construct the POST port.
        /// </summary>
        /// <param name="port">I/O port the card decodes (the IBM PC / XT uses <c>0x80</c>).</param>
        /// <param name="name">Diagnostic name for logging / UI.</param>
        public PostCodePort(uint port = 0x80, string name = "POST Port 80h")
        {
            _port = port;
            Name = name;
        }

        /// <summary>The most recent POST code written to the port (0x00 before any write).</summary>
        public byte LastPostCode => _lastPostCode;

        /// <summary>Total number of POST codes written since the last <see cref="Reset"/>.</summary>
        public int PostCodeCount => _postCodeCount;

        /// <inheritdoc/>
        public uint StartPort => _port;

        /// <inheritdoc/>
        public uint EndPort => _port;

        /// <summary>
        /// Decode a small set of well-known IBM POST progress codes to a human-readable label.
        /// </summary>
        /// <param name="code">POST code byte.</param>
        /// <returns>A description, or an empty string when the code is not one of the well-known values.</returns>
        public static string DecodePostCode(byte code)
        {
            return code switch
            {
                0x01 => "POST started",
                0x02 => "CPU test passed",
                0x03 => "Memory size detected",
                0x04 => "Video initialized",
                0x05 => "Keyboard initialized",
                0xFF => "Boot passed to INT 19h (SUCCESS)",
                _ => string.Empty,
            };
        }

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port == _port;

        /// <inheritdoc/>
        public byte ReadPort(uint port) => _lastPostCode;

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekPort(uint port) => ReadPort(port);

        /// <inheritdoc/>
        public void WritePort(uint port, byte value)
        {
            _lastPostCode = value;
            _postCodeCount++;
            OnPostCode?.Invoke(value, _postCodeCount);
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _lastPostCode = 0x00;
            _postCodeCount = 0;
        }
    }
}
