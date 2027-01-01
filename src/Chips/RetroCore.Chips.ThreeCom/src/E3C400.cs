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
    /// 3C400 control-register window (the first 4 bytes of the 8 KB card) and the
    /// header word of each receive buffer. The rest of the address space is the
    /// factory MAC ROM (0x400), the soft MAC RAM (0x600) and the transmit/receive
    /// buffers (0x800+) — bulk memory, not register-mapped. The CSR and BACKOFF are
    /// 16-bit registers accessed as a high/low byte pair.
    /// </summary>
    public enum E3C400Register
    {
        /// <summary>CSR high byte (bits 8-15): board/buffer switches, JAM, RESET.</summary>
        [System.ComponentModel.Description("CSR high byte — BBSW/ABSW/TBSW switches, JAM, AMSW, RBBA, RESET (bit8). RESET reads 0.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [System.ComponentModel.Browsable(false)] // half of Csr
        CsrHigh = 0,

        /// <summary>CSR low byte (bits 0-7): interrupt enables and the classes of packets to accept.</summary>
        [System.ComponentModel.Description("CSR low byte — BINTEN/AINTEN/TINTEN/JINTEN interrupt enables and PA[3:0], the packets to accept.")]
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

        /// <summary>
        /// MEAHDR.
        /// </summary>
        [System.ComponentModel.Description("MEAHDR: status of the packet in receive buffer A")]
        [ChipRegisterBits(typeof(E3C400ReceiveStatusBits), Access = RegisterAccess.ReadWrite)]
        ReceiveHeaderA = 0x1000,

        /// <summary>
        /// MEBHDR.
        /// </summary>
        [System.ComponentModel.Description("MEBHDR: status of the packet in receive buffer B")]
        [ChipRegisterBits(typeof(E3C400ReceiveStatusBits), Access = RegisterAccess.ReadWrite)]
        ReceiveHeaderB = 0x1800,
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
    /// The control and status register, MECSR (figure 4-2, p. 4-3; the bits are <see cref="E3C400CsrBits"/>):
    ///   BBSW, ABSW, TBSW  The software writes 1 to give a buffer to the board. The bit stays 1 as long as the
    ///                     board has the buffer, and the board makes it 0 when the packet is in or sent
    ///                     (p. 4-4 and 4-5). What a 0 written by the software does is not in the manual; here
    ///                     it takes nothing back. For the transmit buffer p. 4-12 says the same: a reset is
    ///                     "the only way to get the ME to return the transmit buffer to the processor".
    ///   AMSW              Writing 1 gives the address RAM to the board, until a reset (p. 4-3).
    ///   JAM               The board sets it at a collision, and writing 1 clears it (p. 4-5).
    ///   RBBA              Which of two full receive buffers is the older one: 0 is A, 1 is B (p. 4-5). The
    ///                     board sets it. What a write does to it is not in the manual; here it does nothing.
    ///   bit 9             Not used; here it reads 0 and a write does nothing.
    ///   reset             Writing 1 resets, and it reads 0 (p. 4-3). It takes the three buffers from the
    ///                     board and leaves the memories as they are (p. 4-12), and the board has the
    ///                     address RAM only "until reset" (p. 4-3). What a reset does to JAM, RBBA and the
    ///                     low byte is not in the manual; here they become 0 (the comment in WriteSwitches).
    ///   low byte          The interrupt enables and PA hold what the software last wrote (p. 4-7 to 4-9).
    ///                     An interrupt lasts as long as its condition does, it is no edge (p. 4-8).
    ///
    /// The header word of a receive buffer (figure 4-4, p. 4-6) is <see cref="E3C400ReceiveStatusBits"/>.
    ///
    /// Reference: 3Com, Model 3C400 Multibus Ethernet (ME) Controller Reference Manual, 800-0393, May 1982
    /// with the addendum of July 1982, chapter 4 as revised on 27 October 1982. The page numbers are its pages.
    ///
    /// Not modelled: collisions (JAM never comes, so the backoff counter has no use) and packets with
    /// errors (wrong check bytes, too short, too long), because the host never delivers them. A
    /// transmission takes no time. A write to a buffer or to the address RAM that the board has is
    /// dropped (the comment in Write), but a read of it is not shut out: the manual does not say what a
    /// read gives then (the comment in Read). The switch TRB, which swaps the two bytes of MECSR and of
    /// MEBACK (p. 4-2), is not there: the high byte is always at the even address.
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
        // What the software can give to the board by writing 1, and only the board or a reset gives back.
        const E3C400CsrBits SwitchBits = E3C400CsrBits.BufferBInUse | E3C400CsrBits.BufferAInUse
            | E3C400CsrBits.TransmitBufferInUse | E3C400CsrBits.AddressRamInUse;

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
        E3C400CsrBits _csr;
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
        public ushort CSR => (ushort)_csr;

        /// <summary>Factory MAC address (6 bytes).</summary>
        public ReadOnlySpan<byte> MacAddressROM => _arom;

        /// <summary>Software-set MAC address (6 bytes from ARAM).</summary>
        public ReadOnlySpan<byte> MacAddressRAM => new ReadOnlySpan<byte>(_mem, ARAM_OFF, 6);

        /// <summary>
        /// Puts the board in the state this code takes for power-on: MECSR is 0, all memory is 0, and the
        /// address of the ROM is copied to the address RAM.
        /// </summary>
        /// <remarks>
        /// The manual says nothing about power-on, so all three are choices of this code. About the address
        /// RAM the manual says only "Software must write the station address into the RAM" (p. 4-3).
        /// This does more than the reset bit of MECSR, which leaves the memories as they are (WriteSwitches).
        /// </remarks>
        public override void Reset()
        {
            // The same choice for MECSR as for the reset bit: the comment in WriteSwitches.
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
                if ((offset & 1) == 0) return (byte)((ushort)_csr >> 8);
                return (byte)_csr;
            }

            // AROM region (0x400-0x5FF) — factory MAC, read-only, repeats
            if (offset < ARAM_OFF)
            {
                // What the last two bytes of the 8 byte block hold: unknown; 0 here.
                int index = offset & (ADDRESS_BLOCK - 1);
                return index < 6 ? _arom[index] : (byte)0;
            }

            // ARAM, TBUF, ABUF, BBUF — direct memory access
            //
            // NOT SETTLED: a read of a buffer, or of the address RAM, while the board has it.
            // The manual calls every "reference" to it "ignored" then (p. 4-3, 4-4 and 4-5; the comment
            // in Write has the sentences). For a write that is clear: the memory does not change. The
            // manual does not say what the software gets when it reads then, and it does not say what
            // "ignored" is on the bus.
            // Chosen here: a read is not shut out. It gives the byte that is in the memory, whoever has
            // the buffer.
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
                if (regOff == 0) WriteSwitches((E3C400CsrBits)(value << 8));
                else if (regOff == 1) WriteEnables(value);
                // The backoff counter counts slot times after a collision, and there are none here.
                return;
            }

            // AROM region — read-only, ignore writes
            if (offset < ARAM_OFF)
                return;

            // ARAM, TBUF, ABUF, BBUF: memory the software writes, but not while the board has it.
            // The manual (chapter 4 as revised on 27 October 1982) says a reference is ignored then:
            //   address RAM      "Software must write the station address into the RAM and "give" the
            //                    address to the controller by writing one into AMSW. Any further
            //                    references to the address memory are ignored until reset." (p. 4-3)
            //   transmit buffer  "As long as TBSW remains one, the transmit buffer is busy and belongs
            //                    to the controller; (any reference to it is ignored)." (p. 4-4)
            //   receive buffer A "While ABSW remains a one, any reference to A will be ignored." (p. 4-5)
            //   receive buffer B "To receive a packet in B, the software manipulates BBSW similarly."
            //                    (p. 4-5). The manual has no sentence of its own about references to B;
            //                    that they are ignored while BBSW is 1 is read from "similarly".
            // Figure 4-2 (p. 4-3) gives the state for all four bits: "1 => belongs to Ether".
            // So a write is dropped while the switch bit of its region is 1, and the memory keeps what
            // it had. The board's own writes (ReceivePacket) do not come through here.
            // The transmit buffer is with the board only while OnPacketTransmit runs: a transmission
            // takes no time here, so TBSW is 0 again before the processor's next access.
            if ((_csr & SwitchOf(offset)) != 0)
                return;

            _mem[MemoryOffset(offset)] = value;
        }

        // The bit of MECSR that gives the region of this offset (0x600 and above) to the board:
        // figure 4-1 (p. 4-1) has the regions, figure 4-2 (p. 4-3) the bits.
        static E3C400CsrBits SwitchOf(int offset)
        {
            if (offset < TBUF_OFF) return E3C400CsrBits.AddressRamInUse;
            if (offset < ABUF_OFF) return E3C400CsrBits.TransmitBufferInUse;
            if (offset < BBUF_OFF) return E3C400CsrBits.BufferAInUse;
            return E3C400CsrBits.BufferBInUse;
        }

        // The address RAM is one 8 byte block that repeats through its region (p. 4-9).
        static int MemoryOffset(int offset)
        {
            return offset < TBUF_OFF ? ARAM_OFF + (offset & (ADDRESS_BLOCK - 1)) : offset;
        }

        // The high byte of MECSR: a 1 does something, a 0 does nothing (class remarks).
        void WriteSwitches(E3C400CsrBits written)
        {
            if ((written & E3C400CsrBits.Reset) != 0)
            {
                // Not kept in the register, because it reads as 0.
                //
                // NOT SETTLED: the low byte of MECSR (the interrupt enables and PA) after a reset. All the
                // manual says of a reset is "This reset merely gives the memory buffers back to the
                // Multibus (reseting TBSW, ABSW, and BBSW), reset does not affect the contents of any ME
                // memories" (p. 4-12), and that references to the address memory are ignored "until reset"
                // (p. 4-3), which is taken as AMSW becoming 0. The manual does not say what the low byte
                // is after a reset, and it does not say it for JAM and RBBA either.
                // Chosen here: the whole register becomes 0. So every interrupt enable is off, and PA is
                // 0, which in the table on p. 4-8 is "all": the board takes every packet.
                _csr = 0;
                EvaluateInterrupt();
                return;
            }

            E3C400CsrBits given = written & SwitchBits & ~_csr;
            _csr |= given;
            _csr &= ~(written & E3C400CsrBits.Jam);

            // A buffer that is already being sent is not sent a second time.
            if ((given & E3C400CsrBits.TransmitBufferInUse) != 0)
                DoTransmit();

            EvaluateInterrupt();
        }

        // The low byte of MECSR: interrupt enables and PA, as written.
        void WriteEnables(byte value)
        {
            _csr = (E3C400CsrBits)(((ushort)_csr & 0xFF00) | value);
            EvaluateInterrupt();
        }

        // ══════════════════════════════════════════════════════════════════
        //  Transmit
        // ══════════════════════════════════════════════════════════════════

        void DoTransmit()
        {
            // MEXHDR, the header word of the transmit buffer (figure 4-3, p. 4-4), high byte first: its low
            // 11 bits are the offset of the first byte of the packet, and the packet ends with the buffer.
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
            _csr &= ~E3C400CsrBits.TransmitBufferInUse;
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
            E3C400CsrBits clearBit;

            bool absw = (_csr & E3C400CsrBits.BufferAInUse) != 0;
            bool bbsw = (_csr & E3C400CsrBits.BufferBInUse) != 0;

            if (absw && bbsw)
            {
                // Both available: A first. The manual does not say which one the board takes.
                bufOffset = ABUF_OFF;
                clearBit = E3C400CsrBits.BufferAInUse;
                // B is still empty, so RBBA tells nothing yet (p. 4-5: it counts when both bits are 0).
                // The packet that fills B makes it 0 again.
                _csr |= E3C400CsrBits.BufferBBeforeA;
            }
            else if (absw)
            {
                bufOffset = ABUF_OFF;
                clearBit = E3C400CsrBits.BufferAInUse;
                // B is with the software: a packet in it came before this one (p. 4-5).
                _csr |= E3C400CsrBits.BufferBBeforeA;
            }
            else if (bbsw)
            {
                bufOffset = BBUF_OFF;
                clearBit = E3C400CsrBits.BufferBInUse;
                // A is with the software: a packet in it came before this one (p. 4-5).
                _csr &= ~E3C400CsrBits.BufferBBeforeA;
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
            E3C400ReceiveStatusBits rxStatus = 0;
            bool isBroadcast = IsBroadcast(packet, offset);
            bool isOurs = MatchesMAC(packet, offset);

            if (!isBroadcast) rxStatus |= E3C400ReceiveStatusBits.NotBroadcast;
            if (!isOurs) rxStatus |= E3C400ReceiveStatusBits.NotStationAddress;

            // DOFF = offset of the first free byte. "The received packet minus the preample starts
            // immediately after the buffer header" (p. 4-6, "preample" as printed). Only the preamble is
            // taken off, so the check bytes are taken to be in the buffer too.
            int doff = 2 + frameLen + EthernetFcs.Bytes;
            rxStatus |= (E3C400ReceiveStatusBits)doff & E3C400ReceiveStatusBits.FirstFreeByte;

            // Write status word (big-endian)
            _mem[bufOffset] = (byte)((ushort)rxStatus >> 8);
            _mem[bufOffset + 1] = (byte)rxStatus;

            // Copy frame data after status word
            int copyLen = Math.Min(length, frameLen);
            Array.Copy(packet, offset, _mem, bufOffset + 2, copyLen);
            // Zero-pad if frame was shorter than minimum
            if (copyLen < frameLen)
                Array.Clear(_mem, bufOffset + 2 + copyLen, frameLen - copyLen);

            uint fcs = EthernetFcs.Compute(new ReadOnlySpan<byte>(_mem, bufOffset + 2, frameLen));
            BinaryPrimitives.WriteUInt32LittleEndian(new Span<byte>(_mem, bufOffset + 2 + frameLen, EthernetFcs.Bytes), fcs);

            // Clear the buffer switch bit (buffer now belongs to host)
            _csr &= ~clearBit;
            EvaluateInterrupt();
            return true;
        }

        bool ShouldAcceptPacket(byte[] packet, int offset, int length)
        {
            if (length < 14) return false; // too short for Ethernet header

            int pa = (int)(_csr & E3C400CsrBits.AddressMode);

            // The table on p. 4-8. The codes of one group differ only in the packets with errors, and
            // none of those reach the card here. Codes above 8 are not in the table; taken as 6 to 8.
            if (pa <= 2) return true;
            if (MatchesMAC(packet, offset)) return true;
            // "The multicast bit of the destination address is the least significant (low order) bit of the
            // first byte of the packet" (note 1, p. 4-7); a broadcast is a multicast too (note 2, p. 4-7).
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
                ((_csr & E3C400CsrBits.BufferBInterruptEnable) != 0 && (_csr & E3C400CsrBits.BufferBInUse) == 0) ||
                ((_csr & E3C400CsrBits.BufferAInterruptEnable) != 0 && (_csr & E3C400CsrBits.BufferAInUse) == 0) ||
                ((_csr & E3C400CsrBits.TransmitInterruptEnable) != 0 && (_csr & E3C400CsrBits.TransmitBufferInUse) == 0) ||
                ((_csr & E3C400CsrBits.JamInterruptEnable) != 0 && (_csr & E3C400CsrBits.Jam) != 0);

            if (asserted != _irqState)
            {
                _irqState = asserted;
                OnInterrupt?.Invoke(asserted);
            }
        }

        /// <summary>
        /// Reads a byte of the array that holds the address RAM and the three buffers, for debugging and tests.
        /// </summary>
        /// <param name="offset">
        /// Chip-local offset; wraps modulo 8 KB.
        /// </param>
        /// <returns>
        /// The byte in the array. MECSR and the address ROM are not kept in the array, and of the address RAM
        /// only the first block (0x600 to 0x607) is, so every other offset below 0x800 gives 0.
        /// </returns>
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
