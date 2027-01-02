//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Motorola.Video.MC6845;

namespace RetroCore.Machines.TDV2200
{
    /// <summary>
    /// The graphics board's own I/O ports: control latch, status, the link to the main board, and
    /// the graphic input ports, and the decode of the display chip at E0/E1.
    /// </summary>
    /// <remarks>
    /// <para><b>Port use, read in U61 (every IN and OUT the firmware has)</b></para>
    /// Ports:
    ///  - 00 write: control latch, kept in RAM F004 (0E63). Bits 0-1 picture bank (0E7A), bits 3-4
    ///    set by 0E69, bit 5 by 0D79/0D81, bit 6 by 0D89/0D91, bit 7 set at reset (0D5E). Only the
    ///    bank bits are known to drive anything.
    ///  - 20 read: status. Bit 6 and bit 5 are the link (<see cref="Td720Link"/>). Bit 3 set makes
    ///    0DB0 read the display chip's light-pen registers 16/17 and port 60. Bits 2 and 4 are polled
    ///    by 0DA3 and 0D99. What drives bits 2, 3 and 4 is not known; they read as
    ///    <see cref="StatusInputs"/>, which nothing sets yet.
    ///  - 40 read and write: the link's data byte.
    ///  - 60 read: read with the light-pen registers (0DCA); reads <see cref="GraphicInput"/>.
    ///  - C0 write: written by 0DAD; meaning not known, kept in <see cref="LastC0"/>.
    ///  - E0 write: display chip register number (0E3A, 0DBA). E1 write: register value (0E3F);
    ///    E1 read: register value (light pen, 0DBC).
    /// Only these are decoded. Any other access is counted in <see cref="UnmappedAccesses"/>.
    /// </remarks>
    [Chip(0,
        Name = "TD720 graphics board ports",
        Description = "Control latch, status and link of the graphics board, and the way to its display chip",
        Manufacturer = "Tandberg",
        PartNumber = "TD720")]
    [ChipRegisterMap(typeof(Td720PortRegister))]
    [ChipIndirectRegisterMap(typeof(Td720LatchRegister), RegionName = "Written")]
    public sealed class Td720Ports : ChipBase, IIODevice, IIndirectRegisterFile
    {
        private readonly Td720Link _link;
        private readonly Td720Memory _memory;
        private readonly MC6845CRTC _crtc;
        private byte _latch;
        private byte _lastC0;
        private long _unmappedAccesses;

        /// <summary>
        /// Creates the ports.
        /// </summary>
        /// <param name="link">
        /// The link to the main board.
        /// </param>
        /// <param name="memory">
        /// The board memory, whose picture bank follows latch bits 0-1.
        /// </param>
        /// <param name="crtc">
        /// The display chip behind E0/E1.
        /// </param>
        public Td720Ports(Td720Link link, Td720Memory memory, MC6845CRTC crtc)
        {
            _crtc = crtc ?? throw new ArgumentNullException(nameof(crtc));
            _link = link ?? throw new ArgumentNullException(nameof(link));
            _memory = memory ?? throw new ArgumentNullException(nameof(memory));
            Name = "TD720 ports";
        }

        /// <summary>
        /// First port of the block.
        /// </summary>
        public uint StartPort => 0x00;

        /// <summary>
        /// Last port of the block.
        /// </summary>
        public uint EndPort => 0xE1;

        /// <summary>
        /// The last value written to the control latch, port 00.
        /// </summary>
        public byte Latch => _latch;

        /// <summary>
        /// The last value written to port C0.
        /// </summary>
        public byte LastC0 => _lastC0;

        /// <summary>
        /// Status bits 2, 3 and 4 of port 20 (bits outside that are ignored). Nothing drives them yet.
        /// </summary>
        public byte StatusInputs { get; set; }

        /// <summary>
        /// What port 60 reads.
        /// </summary>
        public byte GraphicInput { get; set; }

        /// <summary>
        /// Port reads and writes outside the decoded ports.
        /// </summary>
        public long UnmappedAccesses => _unmappedAccesses;

        /// <summary>
        /// True for the decoded ports.
        /// </summary>
        /// <param name="port">
        /// The port.
        /// </param>
        /// <returns>
        /// True for 00, 20, 40, 60, C0, E0 and E1.
        /// </returns>
        public bool IsMappedPort(uint port)
        {
            port &= 0xFF;
            return port == 0x00 || port == 0x20 || port == 0x40 || port == 0x60 || port == 0xC0 || port == 0xE0 || port == 0xE1;
        }

        /// <summary>
        /// A processor read.
        /// </summary>
        /// <param name="port">
        /// The port.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public byte ReadPort(uint port)
        {
            switch (port & 0xFF)
            {
                case 0x20:
                    return Status;
                case 0x40:
                    return _link.BoardRead();
                case 0x60:
                    return GraphicInput;
                case 0xE1:
                    return _crtc.ReadRegister();
                default:
                    _unmappedAccesses++;
                    return 0xFF;
            }
        }

        /// <summary>
        /// A debugger read: no latch is emptied.
        /// </summary>
        /// <param name="port">
        /// The port.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public override byte PeekPort(uint port)
        {
            switch (port & 0xFF)
            {
                case 0x20:
                    return Status;
                case 0x40:
                    return _link.BoardPeek();
                case 0x60:
                    return GraphicInput;
                case 0xE1:
                    return _crtc.PeekByte(_crtc.StartAddress + 1);
                default:
                    return 0xFF;
            }
        }

        /// <summary>
        /// Gives what was last written to a port that cannot be read back.
        /// </summary>
        /// <param name="channel">
        /// Not used, there is one set.
        /// </param>
        /// <param name="registerIndex">
        /// A <see cref="Td720LatchRegister"/>.
        /// </param>
        /// <returns>
        /// The register. Nothing changes.
        /// </returns>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (Td720LatchRegister)registerIndex switch
        {
            Td720LatchRegister.ControlLatch => _latch,
            Td720LatchRegister.PenControl => _lastC0,
            Td720LatchRegister.DisplayChipSelect => _crtc.SelectedRegister,
            _ => 0,
        };

        /// <summary>
        /// A processor write.
        /// </summary>
        /// <param name="port">
        /// The port.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void WritePort(uint port, byte value)
        {
            switch (port & 0xFF)
            {
                case 0x00:
                    _latch = value;
                    _memory.Bank = value & 3;
                    break;
                case 0x40:
                    _link.BoardWrite(value);
                    break;
                case 0xC0:
                    _lastC0 = value;
                    break;
                case 0xE0:
                    _crtc.SelectRegister(value);
                    break;
                case 0xE1:
                    _crtc.WriteRegister(value);
                    break;
                default:
                    _unmappedAccesses++;
                    break;
            }
        }

        /// <summary>
        /// Clears the latch (bank 0) and the counters.
        /// </summary>
        public override void Reset()
        {
            _latch = 0;
            _lastC0 = 0;
            _unmappedAccesses = 0;
            _memory.Bank = 0;
        }

        private byte Status => (byte)(_link.BoardStatusBits | (StatusInputs & 0x1C));
    }
}
