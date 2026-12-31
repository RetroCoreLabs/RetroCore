//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Network;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.ThreeCom
{
    /// <summary>
    /// 3C400 control-register window (the first 4 bytes of the 8 KB card). The
    /// rest of the address space is the factory MAC ROM (0x400), the soft MAC
    /// RAM (0x600) and the transmit/receive buffers (0x800+) — bulk memory, not
    /// register-mapped. The CSR and BACKOFF are 16-bit registers accessed as a
    /// high/low byte pair.
    /// </summary>
    public enum E3C400Register
    {
        /// <summary>CSR high byte (bits 8-15): board/buffer switches, JAM, RESET.</summary>
        [System.ComponentModel.Description("CSR high byte — BBSW/ABSW/TBSW switches, JAM, AMSW, RBBA, RESET (bit8). RESET reads 0.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [System.ComponentModel.Browsable(false)] // half of Csr
        CsrHigh = 0,

        /// <summary>CSR low byte (bits 0-7): interrupt enables and the classes of packets to accept.</summary>
        [System.ComponentModel.Description("CSR low byte — BINT/AINT/TINT/JINT interrupt enables and PA[3:0], the packets to accept.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [System.ComponentModel.Browsable(false)] // half of Csr
        CsrLow = 1,

        /// <summary>Retransmission backoff counter, high byte. Write only: a read gives the CSR.</summary>
        [System.ComponentModel.Description("BACKOFF high byte — slot times to wait after a collision, two's complement (write only).")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [System.ComponentModel.Browsable(false)] // half of Backoff
        BackoffHigh = 2,

        /// <summary>Retransmission backoff counter, low byte. Write only: a read gives the CSR.</summary>
        [System.ComponentModel.Description("BACKOFF low byte — slot times to wait after a collision, two's complement (write only).")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [System.ComponentModel.Browsable(false)] // half of Backoff
        BackoffLow = 3,

        /// <summary>
        /// MECSR.
        /// </summary>
        [System.ComponentModel.Description("MECSR: control and status")]
        [ChipRegisterBits(typeof(E3C400CsrBits), Access = RegisterAccess.ReadWrite)]
        Csr = 0x000,

        /// <summary>
        /// MEBACK.
        /// </summary>
        [System.ComponentModel.Description("MEBACK: slot times to wait after a collision, two's complement; a read gives MECSR")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        Backoff = 0x002,
    }

    /// <summary>
    /// 3Com 3C400 Multibus Ethernet controller.
    /// </summary>
    /// <remarks>
    /// 8 KB memory-mapped address space — no DMA, CPU reads/writes packet buffers directly.
    ///
    /// Memory map:
    ///   0x000-0x3FF  CSR (16-bit, repeats) + BACKOFF (16-bit)
    ///   0x400-0x5FF  AROM (factory address, read only: 6 bytes of an 8 byte block that repeats)
    ///   0x600-0x7FF  ARAM (address the software sets: 6 bytes of an 8 byte block that repeats)
    ///   0x800-0xFFF  TBUF (2048 bytes, transmit buffer)
    ///   0x1000-0x17FF ABUF (2048 bytes, receive buffer A)
    ///   0x1800-0x1FFF BBUF (2048 bytes, receive buffer B)
    ///
    /// CSR bits (16-bit big-endian):
    ///   15: BBSW — B buffer belongs to card (ready to receive)
    ///   14: ABSW — A buffer belongs to card (ready to receive)
    ///   13: TBSW — T buffer belongs to card (ready to transmit)
    ///   12: JAM  — collision detected
    ///   11: AMSW — address RAM belongs to card
    ///   10: RBBA — B received before A
    ///    8: RESET — reset card (write-only, reads as 0)
    ///   7-4: BINT/AINT/TINT/JINT — interrupt enables
    ///   3:0: PA — packets to accept: 0-2 all, 3-5 mine and multicast, 6-8 mine and broadcast
    ///
    /// Bits 15:8 are SET-only by software (cannot be cleared by writing 0).
    /// Only RESET and the card's own logic can clear them.
    ///
    /// Reference: 3Com, Model 3C400 Multibus Ethernet (ME) Controller Reference Manual, May 1982 with
    /// the addendum of October 1982, chapter 4. The page numbers below are its pages.
    ///
    /// Not modelled: collisions (JAM never comes, so the backoff counter has no use) and packets with
    /// errors (wrong check bytes, too short, too long), because the host never delivers them. A
    /// transmission takes no time.
    ///
    /// Reference: TME tme-0.8/bus/multibus/3c400.c, emulator-sun-2/sim/3c400.c
    /// </remarks>
    [Chip(0,
        Name = "3C400",
        Description = "Multibus Ethernet controller — 8KB memory-mapped, no DMA, dual receive buffers A/B, software MAC override",
        Manufacturer = "3Com",
        PartNumber = "3C400",
        Year = 1982)]
    [ChipRegisterMap(typeof(E3C400Register), RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    public class E3C400 : ChipBase, IMemoryDevice
    {
        // ── CSR bit masks ──
        /// <summary>CSR bit 15 — B buffer belongs to card (ready to receive).</summary>
        public const ushort CSR_BBSW = 0x8000;
        /// <summary>CSR bit 14 — A buffer belongs to card (ready to receive).</summary>
        public const ushort CSR_ABSW = 0x4000;
        /// <summary>CSR bit 13 — T buffer belongs to card (ready to transmit).</summary>
        public const ushort CSR_TBSW = 0x2000;
        /// <summary>CSR bit 12 — collision detected.</summary>
        public const ushort CSR_JAM = 0x1000;
        /// <summary>CSR bit 11 — address RAM belongs to card.</summary>
        public const ushort CSR_AMSW = 0x0800;
        /// <summary>CSR bit 10 — B received before A.</summary>
        public const ushort CSR_RBBA = 0x0400;
        /// <summary>CSR bit 8 — reset card (write-only, reads as 0).</summary>
        public const ushort CSR_RESET = 0x0100;
        /// <summary>CSR bit 7 — B-buffer interrupt enable.</summary>
        public const ushort CSR_BINT = 0x0080;
        /// <summary>CSR bit 6 — A-buffer interrupt enable.</summary>
        public const ushort CSR_AINT = 0x0040;
        /// <summary>CSR bit 5 — transmit-buffer interrupt enable.</summary>
        public const ushort CSR_TINT = 0x0020;
        /// <summary>CSR bit 4 — jam (collision) interrupt enable.</summary>
        public const ushort CSR_JINT = 0x0010;
        /// <summary>CSR bits 3..0 — the packets to accept (p. 4-8).</summary>
        public const ushort CSR_PA = 0x000F;

        // Low byte (interrupt enables + PA) is freely writable; high byte is set-only
        const ushort CSR_INTPA = 0x00FF;

        // ── Receive status word bits ──
        /// <summary>Receive status — frame check sequence error.</summary>
        public const ushort RX_FCSERR = 0x8000;
        /// <summary>Receive status — 0 for a broadcast packet, 1 for any other (p. 4-7).</summary>
        public const ushort RX_BROADCAST = 0x4000;
        /// <summary>Receive status — range error.</summary>
        public const ushort RX_RGERR = 0x2000;
        /// <summary>Receive status — 0 when the destination is the station address, 1 when not (p. 4-6).</summary>
        public const ushort RX_ADDRMATCH = 0x1000;
        /// <summary>Receive status — framing error.</summary>
        public const ushort RX_FRERR = 0x0800;
        /// <summary>Receive status — DOFF mask (offset of first free byte after payload).</summary>
        public const ushort RX_DOFF = 0x07FF;

        // ── Memory regions ──
        const int MEM_SIZE = 0x2000;
        const int AROM_OFF = 0x400;
        const int ARAM_OFF = 0x600;
        const int TBUF_OFF = 0x800;
        const int ABUF_OFF = 0x1000;
        const int BBUF_OFF = 0x1800;
        const int BUF_SIZE = 2048;
        const int ADDRESS_BLOCK = 8;

        // ── State ──
        readonly byte[] _mem = new byte[MEM_SIZE]; // entire 8KB card memory
        readonly byte[] _arom = new byte[6];       // factory MAC (read-only)
        readonly uint _startAddress;
        readonly uint _length;
        ushort _csr;
        ushort _memoryType;
        bool _irqState;

        // ── Delegates ──
        /// <summary>Delegate raised when the chip asserts or de-asserts its interrupt line.</summary>
        /// <param name="asserted">True when an enabled interrupt source has fired; false when cleared.</param>
        public delegate void InterruptDelegate(bool asserted);

        /// <summary>Delegate raised when the chip transmits an Ethernet frame.</summary>
        /// <param name="packet">Backing array containing the frame bytes.</param>
        /// <param name="offset">Offset of the first frame byte inside <paramref name="packet"/>.</param>
        /// <param name="length">Length of the frame in bytes.</param>
        public delegate void PacketTransmitDelegate(byte[] packet, int offset, int length);

        // ── Events ──
        /// <summary>Fires when the chip's interrupt line changes state.</summary>
        public event InterruptDelegate? OnInterrupt;

        /// <summary>Fires when the chip transmits a frame from <c>TBUF</c>.</summary>
        public event PacketTransmitDelegate? OnPacketTransmit;

        /// <summary>
        /// Create a 3C400 controller with a 6-byte factory MAC address.
        /// </summary>
        /// <param name="macAddress">Factory MAC address; the first 6 bytes are copied into the AROM and the ARAM default.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="macAddress"/> contains fewer than 6 bytes.</exception>
        public E3C400(byte[] macAddress)
            : this(macAddress, 0, MEM_SIZE, "3C400")
        {
        }

        /// <summary>
        /// Create a 3C400 controller mapped at a specific bus base address.
        /// </summary>
        /// <param name="macAddress">Factory MAC address; the first 6 bytes are copied into the AROM and the ARAM default.</param>
        /// <param name="startAddress">Physical base address used by the <see cref="IMemoryDevice"/> bus attach.</param>
        /// <param name="length">Mapped window length in bytes. Defaults to <c>0x2000</c> (8 KB — the full card memory).</param>
        /// <param name="name">Human-readable instance label exposed via <see cref="ChipBase.Name"/>.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="macAddress"/> contains fewer than 6 bytes.</exception>
        public E3C400(byte[] macAddress, uint startAddress, uint length = MEM_SIZE, string name = "3C400")
        {
            if (macAddress.Length < 6) throw new ArgumentException("MAC address must be 6 bytes");
            Name = name;
            _startAddress = startAddress;
            _length = length;
            Array.Copy(macAddress, _arom, 6);
            Reset();
        }

        /// <summary>Current CSR value.</summary>
        public ushort CSR => _csr;

        /// <summary>Factory MAC address (6 bytes).</summary>
        public ReadOnlySpan<byte> MacAddressROM => _arom;

        /// <summary>Software-set MAC address (6 bytes from ARAM).</summary>
        public ReadOnlySpan<byte> MacAddressRAM => new ReadOnlySpan<byte>(_mem, ARAM_OFF, 6);

        /// <summary>Reset the controller to its power-on state.</summary>
        public override void Reset()
        {
            _csr = 0;
            Array.Clear(_mem, 0, MEM_SIZE);
            // Copy factory MAC to ARAM (default)
            Array.Copy(_arom, 0, _mem, ARAM_OFF, 6);
            _irqState = false;
            OnInterrupt?.Invoke(false);
        }

        // ══════════════════════════════════════════════════════════════════
        //  Read / Write
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Read a byte from the chip-local 13-bit address space.
        /// </summary>
        /// <param name="offset">Chip-local offset; wraps modulo 8 KB.</param>
        /// <returns>The byte placed on the data bus by the chip.</returns>
        public byte Read(int offset)
        {
            offset &= (MEM_SIZE - 1); // wrap to 8KB

            // Control region (0x000-0x3FF), the two registers repeat
            if (offset < AROM_OFF)
            {
                // "If the software attempts to read MEBACK, it will read MECSR instead" (p. 4-9).
                if ((offset & 1) == 0) return (byte)((_csr & ~CSR_RESET) >> 8); // RESET always reads 0
                return (byte)(_csr & 0xFF);
            }

            // AROM region (0x400-0x5FF) — factory MAC, read-only, repeats
            if (offset < ARAM_OFF)
            {
                // What the last two bytes of the 8 byte block hold: unknown; 0 here.
                int index = offset & (ADDRESS_BLOCK - 1);
                return index < 6 ? _arom[index] : (byte)0;
            }

            // ARAM, TBUF, ABUF, BBUF — direct memory access
            return _mem[MemoryOffset(offset)];
        }

        /// <summary>
        /// Write a byte to the chip-local 13-bit address space.
        /// </summary>
        /// <param name="offset">Chip-local offset; wraps modulo 8 KB.</param>
        /// <param name="value">Byte to store / latch.</param>
        public void Write(int offset, byte value)
        {
            offset &= (MEM_SIZE - 1);

            // CSR region
            if (offset < AROM_OFF)
            {
                int regOff = offset & 0x03;
                if (regOff == 0 || regOff == 1)
                {
                    WriteCSR(regOff, value);
                    return;
                }
                // The backoff counter counts slot times after a collision, and there are none here.
                return;
            }

            // AROM region — read-only, ignore writes
            if (offset < ARAM_OFF)
                return;

            // ARAM, TBUF, ABUF, BBUF — direct memory write
            _mem[MemoryOffset(offset)] = value;
        }

        // The address RAM is one 8 byte block that repeats through its region (p. 4-9).
        static int MemoryOffset(int offset)
        {
            return offset < TBUF_OFF ? ARAM_OFF + (offset & (ADDRESS_BLOCK - 1)) : offset;
        }

        void WriteCSR(int byteOffset, byte value)
        {
            ushort oldCsr = _csr;
            ushort newCsr;

            if (byteOffset == 0)
                newCsr = (ushort)((value << 8) | (_csr & 0xFF));
            else
                newCsr = (ushort)((_csr & 0xFF00) | value);

            // Bits 15:8 are SET-only by software — can only set, never clear
            // Bits 7:0 (INTPA) are freely writable
            _csr = (ushort)((newCsr & CSR_INTPA) | (oldCsr & ~CSR_INTPA) | (newCsr & ~CSR_INTPA));

            // RESET edge detection: if RESET was just set
            if ((_csr & CSR_RESET) != 0 && (oldCsr & CSR_RESET) == 0)
            {
                _csr = 0; // full reset clears everything
                _irqState = false;
                OnInterrupt?.Invoke(false);
                return;
            }

            // AMSW: if just set, latch ARAM as the active MAC
            if ((_csr & CSR_AMSW) != 0 && (oldCsr & CSR_AMSW) == 0)
            {
                // ARAM is already in _mem at ARAM_OFF — nothing extra needed
                // The card now uses ARAM for address matching
            }

            // TBSW: if just set, card owns transmit buffer — trigger transmit
            if ((_csr & CSR_TBSW) != 0 && (oldCsr & CSR_TBSW) == 0)
                DoTransmit();

            EvaluateInterrupt();
        }

        // ══════════════════════════════════════════════════════════════════
        //  Transmit
        // ══════════════════════════════════════════════════════════════════

        void DoTransmit()
        {
            // Read transmit status word (big-endian) from TBUF
            int statusWord = (_mem[TBUF_OFF] << 8) | _mem[TBUF_OFF + 1];
            int firstByte = statusWord & 0x07FF;

            if (firstByte >= BUF_SIZE) firstByte = BUF_SIZE; // sanity
            int packetLen = BUF_SIZE - firstByte;

            if (packetLen > 0)
            {
                byte[] packet = new byte[packetLen];
                Array.Copy(_mem, TBUF_OFF + firstByte, packet, 0, packetLen);
                OnPacketTransmit?.Invoke(packet, 0, packetLen);
            }

            // Transmit complete — clear TBSW (buffer back to host)
            _csr &= unchecked((ushort)~CSR_TBSW);
            EvaluateInterrupt();
        }

        // ══════════════════════════════════════════════════════════════════
        //  Receive
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Inject a received Ethernet frame into the card.
        /// </summary>
        /// <param name="packet">Backing array containing the frame.</param>
        /// <param name="offset">Offset of the first frame byte inside <paramref name="packet"/>.</param>
        /// <param name="length">Length of the frame in bytes.</param>
        /// <returns>True if the packet was accepted; false if dropped (no buffer available or filtered out).</returns>
        /// <remarks>
        /// The card selects buffer A or B based on ABSW/BBSW state.
        /// </remarks>
        public bool ReceivePacket(byte[] packet, int offset, int length)
        {
            // Check packet accept filter
            if (!ShouldAcceptPacket(packet, offset, length))
                return false;

            // Select receive buffer
            int bufOffset;
            ushort clearBit;

            bool absw = (_csr & CSR_ABSW) != 0;
            bool bbsw = (_csr & CSR_BBSW) != 0;

            if (absw && bbsw)
            {
                // Both available: A first. The manual does not say which one the board takes.
                bufOffset = ABUF_OFF;
                clearBit = CSR_ABSW;
                _csr |= CSR_RBBA; // next time use B
            }
            else if (absw)
            {
                bufOffset = ABUF_OFF;
                clearBit = CSR_ABSW;
                _csr |= CSR_RBBA;
            }
            else if (bbsw)
            {
                bufOffset = BBUF_OFF;
                clearBit = CSR_BBSW;
                _csr &= unchecked((ushort)~CSR_RBBA);
            }
            else
            {
                return false; // no buffer available — drop
            }

            // Enforce minimum frame size (60 bytes without CRC)
            int frameLen = Math.Max(length, 60);
            int roomForFrame = BUF_SIZE - 2 - EthernetFcs.Bytes;
            if (frameLen > roomForFrame) frameLen = roomForFrame;

            // Build receive status word
            ushort rxStatus = 0;
            bool isBroadcast = IsBroadcast(packet, offset);
            bool isOurs = MatchesMAC(packet, offset);

            if (!isBroadcast) rxStatus |= RX_BROADCAST;
            if (!isOurs) rxStatus |= RX_ADDRMATCH;

            // DOFF = offset of the first free byte. "The received packet minus the preamble starts
            // immediately after the buffer header" (p. 4-5), so the check bytes are in the buffer too.
            ushort doff = (ushort)(2 + frameLen + EthernetFcs.Bytes);
            rxStatus |= (ushort)(doff & RX_DOFF);

            // Write status word (big-endian)
            _mem[bufOffset] = (byte)(rxStatus >> 8);
            _mem[bufOffset + 1] = (byte)(rxStatus & 0xFF);

            // Copy frame data after status word
            int copyLen = Math.Min(length, frameLen);
            Array.Copy(packet, offset, _mem, bufOffset + 2, copyLen);
            // Zero-pad if frame was shorter than minimum
            if (copyLen < frameLen)
                Array.Clear(_mem, bufOffset + 2 + copyLen, frameLen - copyLen);

            uint fcs = EthernetFcs.Compute(new ReadOnlySpan<byte>(_mem, bufOffset + 2, frameLen));
            BinaryPrimitives.WriteUInt32LittleEndian(new Span<byte>(_mem, bufOffset + 2 + frameLen, EthernetFcs.Bytes), fcs);

            // Clear the buffer switch bit (buffer now belongs to host)
            _csr &= unchecked((ushort)~clearBit);
            EvaluateInterrupt();
            return true;
        }

        bool ShouldAcceptPacket(byte[] packet, int offset, int length)
        {
            if (length < 14) return false; // too short for Ethernet header

            int pa = _csr & CSR_PA;

            // The table on p. 4-8. The codes of one group differ only in the packets with errors, and
            // none of those reach the card here. Codes above 8 are not in the table; taken as 6 to 8.
            if (pa <= 2) return true;
            if (MatchesMAC(packet, offset)) return true;
            // "The multicast bit is the least significant bit of the first byte"; broadcast has it too (p. 4-7).
            return pa <= 5 ? (packet[offset] & 1) != 0 : IsBroadcast(packet, offset);
        }

        bool IsBroadcast(byte[] packet, int offset)
        {
            // Destination MAC = FF:FF:FF:FF:FF:FF
            for (int i = 0; i < 6; i++)
                if (packet[offset + i] != 0xFF) return false;
            return true;
        }

        bool MatchesMAC(byte[] packet, int offset)
        {
            // Match against ARAM (software MAC)
            for (int i = 0; i < 6; i++)
                if (packet[offset + i] != _mem[ARAM_OFF + i]) return false;
            return true;
        }

        // ══════════════════════════════════════════════════════════════════
        //  Interrupt logic
        // ══════════════════════════════════════════════════════════════════

        void EvaluateInterrupt()
        {
            // Interrupt when: enabled bit is set AND corresponding status bit is CLEAR
            // (status clear = buffer belongs to host = event completed)
            bool asserted =
                ((_csr & CSR_BINT) != 0 && (_csr & CSR_BBSW) == 0) ||
                ((_csr & CSR_AINT) != 0 && (_csr & CSR_ABSW) == 0) ||
                ((_csr & CSR_TINT) != 0 && (_csr & CSR_TBSW) == 0) ||
                ((_csr & CSR_JINT) != 0 && (_csr & CSR_JAM) != 0);

            if (asserted != _irqState)
            {
                _irqState = asserted;
                OnInterrupt?.Invoke(asserted);
            }
        }

        /// <summary>Read a byte from the raw card memory (for debug/test).</summary>
        /// <param name="offset">Chip-local offset; wraps modulo 8 KB.</param>
        public byte ReadRaw(int offset) => _mem[offset & (MEM_SIZE - 1)];

        // ── IMemoryDevice ─────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _startAddress + _length - 1;

        /// <inheritdoc/>
        public uint Size => _length;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// True when <paramref name="address"/> lies within the chip's mapped
        /// window (<see cref="StartAddress"/>..<see cref="EndAddress"/>).
        /// </summary>
        public bool IsMappedAddress(uint address)
        {
            return address >= _startAddress && address <= EndAddress;
        }

        /// <summary>
        /// Bus-facing read; converts <paramref name="address"/> to the
        /// chip-local offset and forwards to <see cref="Read(int)"/>.
        /// </summary>
        public byte ReadByte(uint address) => Read((int)(address - _startAddress));

        /// <summary>
        /// Bus-facing write; converts <paramref name="address"/> to the
        /// chip-local offset and forwards to <see cref="Write(int, byte)"/>.
        /// </summary>
        public void WriteByte(uint address, byte value) => Write((int)(address - _startAddress), value);
    }
}
