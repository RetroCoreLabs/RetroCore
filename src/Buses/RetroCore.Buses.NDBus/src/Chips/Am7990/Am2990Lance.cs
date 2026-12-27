//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Chips.Amd.LANCE.Am7990
{
    /*
	 * AMD Am7990 LANCE (Local Area Network Controller for Ethernet)
	 * =============================================================
	 *
	 * References:
	 *   - https://en.wikipedia.org/wiki/AMD_Lance_Am7990
	 *   - https://web.archive.org/web/20210920072804/https://www.amd.com/system/files/TechDocs/17881.pdf
	 *   - http://bitsavers.org/components/amd/Am7990/Am7990.pdf
	 *
	 * Used in ND Ethernet II Controller (ND-12.055.1)
	 *
	 * Register Access:
	 *   - EF_00A0: Register Data Port (RDP) - Read/Write CSR data
	 *   - EF_00A2: Register Address Port (RAP) - Select CSR 0-3
	 *
	 *
	 * CONTROL AND STATUS REGISTERS (CSR)
	 * ==================================
	 *
	 * CSR0 - Main Control/Status:
	 *   +----+----+----+----+----+----+----+----+----+----+----+----+----+----+----+----+
	 *   | 15 | 14 | 13 | 12 | 11 | 10 |  9 |  8 |  7 |  6 |  5 |  4 |  3 |  2 |  1 |  0 |
	 *   +----+----+----+----+----+----+----+----+----+----+----+----+----+----+----+----+
	 *   |ERR |BABL|CERR|MISS|MERR|RINT|TINT|IDON|INTR|INEA|RXON|TXON|TDMD|STOP|STRT|INIT|
	 *   +----+----+----+----+----+----+----+----+----+----+----+----+----+----+----+----+
	 *
	 * CSR1 - Initialization Block Address Low (16 bits)
	 * CSR2 - Initialization Block Address High (8 bits, bits 23:16)
	 * CSR3 - Bus Master Interface (BSWP, ACON, BCON)
	 *
	 * Note: Interrupt mask bits in CSR3 (BABLM, CERRM, etc.) are C-LANCE (Am79C90) features,
	 * not present in the original Am7990. This implementation supports both variants.
	 *
	 *
	 * INITIALIZATION BLOCK STRUCTURE (24 bytes)
	 * =========================================
	 *
	 *   +--------+------+----------------------------------+
	 *   | Offset | Size | Content                          |
	 *   +--------+------+----------------------------------+
	 *   |  0x00  |   2  | MODE - Operating mode register   |
	 *   |  0x02  |   6  | PADR - Physical MAC address      |
	 *   |  0x08  |   8  | LADRF - Logical address filter   |
	 *   |  0x10  |   4  | RDRA - Receive descriptor ring   |
	 *   |  0x14  |   4  | TDRA - Transmit descriptor ring  |
	 *   +--------+------+----------------------------------+
	 *
	 *
	 * RECEIVE MESSAGE DESCRIPTOR (RMD) - 8 bytes each
	 * ===============================================
	 *
	 *   +------+--------+------------------------------------------+
	 *   | Word | Bits   | Content                                  |
	 *   +------+--------+------------------------------------------+
	 *   | RMD0 | [15:0] | Buffer Address Low (bits 15:0)           |
	 *   | RMD1 | [7:0]  | Buffer Address High (bits 23:16)         |
	 *   |      | [8]    | ENP - End of Packet                      |
	 *   |      | [9]    | STP - Start of Packet                    |
	 *   |      | [10]   | BUFF - Buffer error                      |
	 *   |      | [11]   | CRC - CRC error                          |
	 *   |      | [12]   | OFLO - Overflow error                    |
	 *   |      | [13]   | FRAM - Framing error                     |
	 *   |      | [14]   | ERR - Error summary                      |
	 *   |      | [15]   | OWN - Owned by LANCE (1) or host (0)     |
	 *   | RMD2 | [15:0] | Buffer Byte Count (two's complement)     |
	 *   | RMD3 | [11:0] | MCNT - Message Byte Count (actual size)  |
	 *   +------+--------+------------------------------------------+
	 *
	 *
	 * TRANSMIT MESSAGE DESCRIPTOR (TMD) - 8 bytes each
	 * ================================================
	 *
	 *   +------+--------+------------------------------------------+
	 *   | Word | Bits   | Content                                  |
	 *   +------+--------+------------------------------------------+
	 *   | TMD0 | [15:0] | Buffer Address Low (bits 15:0)           |
	 *   | TMD1 | [7:0]  | Buffer Address High (bits 23:16)         |
	 *   |      | [8]    | ENP - End of Packet                      |
	 *   |      | [9]    | STP - Start of Packet                    |
	 *   |      | [10]   | DEF - Deferred (traffic detected)        |
	 *   |      | [11]   | ONE - One retry needed                   |
	 *   |      | [12]   | MORE - More than one retry needed        |
	 *   |      | [14]   | ERR - Error summary                      |
	 *   |      | [15]   | OWN - Owned by LANCE (1) or host (0)     |
	 *   | TMD2 | [15:0] | Buffer Byte Count (two's complement)     |
	 *   | TMD3 | [9:0]  | TDR - Time Domain Reflectometry count    |
	 *   |      | [10]   | RTRY - Retry error (16 attempts failed)  |
	 *   |      | [11]   | LCAR - Loss of carrier                   |
	 *   |      | [12]   | LCOL - Late collision                    |
	 *   |      | [14]   | UFLO - Underflow error                   |
	 *   |      | [15]   | BUFF - Buffer error                      |
	 *   +------+--------+------------------------------------------+
	 *
	 *
	 * RING BUFFER STRUCTURE
	 * =====================
	 *
	 *      +-------------------------------------------------+
	 *      |                                                 |
	 *      v                                                 |
	 *  +--------+   +--------+   +--------+   +--------+    |
	 *  | Desc 0 |-->| Desc 1 |-->| Desc 2 |-->| Desc N |--->+
	 *  | OWN=1  |   | OWN=1  |   | OWN=0  |   | OWN=1  |
	 *  +---+----+   +---+----+   +---+----+   +---+----+
	 *      |            |            |            |
	 *      v            v            v            v
	 *  +--------+   +--------+   +--------+   +--------+
	 *  | Buffer |   | Buffer |   | Buffer |   | Buffer |
	 *  | 1518   |   | 1518   |   | 1518   |   | 1518   |
	 *  | bytes  |   | bytes  |   | bytes  |   | bytes  |
	 *  +--------+   +--------+   +--------+   +--------+
	 *
	 *  OWN=1: LANCE owns the descriptor, can read/write
	 *  OWN=0: Host owns the descriptor, LANCE will skip
	 *
	 *  Ring sizes: 1, 2, 4, 8, 16, 32, 64, or 128 entries
	 *  Configured in RDRA/TDRA fields (RLEN/TLEN)
	 *
	 */

    internal enum LANCERegisters
    {
        RegisterDataPort = 0,      // RDP - 0xEF00A0
        RegisterAddressPort = 2    // RAP - 0xEF00A2
    }

    // LANCE CSR (Control and Status Register) addresses
    internal enum CSRAddress
    {
        CSR0 = 0,  // Control and Status Register 0
        CSR1 = 1,  // Initialization Block Address (low)
        CSR2 = 2,  // Initialization Block Address (high)
        CSR3 = 3   // Interrupt Masks and Deferral Control
    }

    /// <summary>
    /// CSR0 (Control and Status Register 0) bit definitions for AMD Am7990 LANCE.
    /// Main control register for chip operation and interrupt status.
    /// </summary>
    [Flags]
    internal enum CSR0Flags : ushort
    {
        /// <summary>
        /// Initialize - starts initialization sequence
        /// </summary>
        INIT = 1 << 0,

        /// <summary>
        /// Start - enables transmitter and receiver
        /// </summary>
        STRT = 1 << 1,

        /// <summary>
        /// Stop - disables all activity
        /// </summary>
        STOP = 1 << 2,

        /// <summary>
        /// Transmit Demand - request immediate transmit poll
        /// </summary>
        TDMD = 1 << 3,

        /// <summary>
        /// Transmitter On - read-only status
        /// </summary>
        TXON = 1 << 4,

        /// <summary>
        /// Receiver On - read-only status
        /// </summary>
        RXON = 1 << 5,

        /// <summary>
        /// Interrupt Enable - master interrupt enable
        /// </summary>
        INEA = 1 << 6,

        /// <summary>
        /// Interrupt Flag - set when any interrupt pending
        /// </summary>
        INTR = 1 << 7,

        /// <summary>
        /// Initialization Done - set when init complete
        /// </summary>
        IDON = 1 << 8,

        /// <summary>
        /// Transmit Interrupt - packet transmitted
        /// </summary>
        TINT = 1 << 9,

        /// <summary>
        /// Receive Interrupt - packet received
        /// </summary>
        RINT = 1 << 10,

        /// <summary>
        /// Memory Error - DMA bus error
        /// </summary>
        MERR = 1 << 11,

        /// <summary>
        /// Missed Packet - no receive buffer available
        /// </summary>
        MISS = 1 << 12,

        /// <summary>
        /// Collision Error - late collision detected
        /// </summary>
        CERR = 1 << 13,

        /// <summary>
        /// Babble - transmitter timeout (>1518 bytes)
        /// </summary>
        BABL = 1 << 14,

        /// <summary>
        /// Error - set when any error bit is active (bit 15)
        /// </summary>
        ERR = 1 << 15,

        /// <summary>
        /// Mask for all interrupt-causing flags
        /// </summary>
        ANY_INTR = BABL | MISS | MERR | RINT | TINT | IDON,

        /// <summary>
        /// Mask for all error flags
        /// </summary>
        ANY_ERR = BABL | CERR | MISS | MERR
    }

    /// <summary>
    /// CSR3 (Bus Master Interface and Interrupt Masks) bit definitions for AMD Am7990 LANCE.
    /// Controls byte order, ALE timing for DMA transfers, and interrupt masking.
    /// </summary>
    [Flags]
    internal enum CSR3Flags : ushort
    {
        /// <summary>
        /// Byte Control - controls byte lane for 8-bit DMA
        /// </summary>
        BCON = 1 << 0,

        /// <summary>
        /// ALE Control - ALE signal timing
        /// </summary>
        ACON = 1 << 1,

        /// <summary>
        /// Byte Swap - swaps byte order for big-endian systems
        /// </summary>
        BSWP = 1 << 2,

        /// <summary>
        /// Initialization Done Mask - masks IDON interrupt
        /// </summary>
        IDONM = 1 << 8,

        /// <summary>
        /// Transmit Interrupt Mask - masks TINT interrupt
        /// </summary>
        TINTM = 1 << 9,

        /// <summary>
        /// Receive Interrupt Mask - masks RINT interrupt
        /// </summary>
        RINTM = 1 << 10,

        /// <summary>
        /// Memory Error Mask - masks MERR interrupt
        /// </summary>
        MERRM = 1 << 11,

        /// <summary>
        /// Missed Packet Mask - masks MISS interrupt
        /// </summary>
        MISSM = 1 << 12,

        /// <summary>
        /// Collision Error Mask - masks CERR interrupt
        /// </summary>
        CERRM = 1 << 13,

        /// <summary>
        /// Babble Mask - masks BABL interrupt
        /// </summary>
        BABLM = 1 << 14,

        /// <summary>
        /// Valid bits mask for lower control bits
        /// </summary>
        MASK = 0x0007
    }

    /// <summary>
    /// Mode register flags from the LANCE initialization block.
    /// Controls receiver/transmitter enable, loopback, and promiscuous mode.
    /// </summary>
    [Flags]
    internal enum ModeFlags : ushort
    {
        /// <summary>
        /// Disable the receiver
        /// </summary>
        DRX = 1 << 0,

        /// <summary>
        /// Disable the transmitter
        /// </summary>
        DTX = 1 << 1,

        /// <summary>
        /// Loopback mode
        /// </summary>
        LOOP = 1 << 2,

        /// <summary>
        /// Disable transmit CRC generation
        /// </summary>
        DTCR = 1 << 3,

        /// <summary>
        /// Force collision (for testing)
        /// </summary>
        COLL = 1 << 4,

        /// <summary>
        /// Disable retry on collision
        /// </summary>
        DRTY = 1 << 5,

        /// <summary>
        /// Internal loopback (no external connection)
        /// </summary>
        INTL = 1 << 6,

        /// <summary>
        /// Enable modified back-off algorithm (C-LANCE only)
        /// </summary>
        EMBA = 1 << 7,

        /// <summary>
        /// Promiscuous mode - receive all packets
        /// </summary>
        PROM = 1 << 15
    }

    /// <summary>
    /// Transmit Message Descriptor 1 (TMD1) flags for AMD Am7990 LANCE.
    /// Packet boundary, ownership, and error status for transmit ring.
    /// </summary>
    [Flags]
    internal enum TMD1Flags : ushort
    {
        /// <summary>
        /// High order address bits (bits 0-7)
        /// </summary>
        HADR = 0x00FF,

        /// <summary>
        /// End of packet - last buffer of packet
        /// </summary>
        ENP = 1 << 8,

        /// <summary>
        /// Start of packet - first buffer of packet
        /// </summary>
        STP = 1 << 9,

        /// <summary>
        /// Deferred - transmission deferred due to traffic
        /// </summary>
        DEF = 1 << 10,

        /// <summary>
        /// One retry was needed
        /// </summary>
        ONE = 1 << 11,

        /// <summary>
        /// More than one retry was needed
        /// </summary>
        MORE = 1 << 12,

        /// <summary>
        /// Append FCS (C-LANCE only)
        /// </summary>
        ADD_FCS = 1 << 13,

        /// <summary>
        /// Error occurred during transmission
        /// </summary>
        ERR = 1 << 14,

        /// <summary>
        /// Owned by LANCE - LANCE can use this descriptor
        /// </summary>
        OWN = 1 << 15
    }

    /// <summary>
    /// Transmit Message Descriptor 3 (TMD3) flags for AMD Am7990 LANCE.
    /// Transmit error details including retry, carrier loss, and underflow.
    /// </summary>
    [Flags]
    internal enum TMD3Flags : ushort
    {
        /// <summary>
        /// Time Domain Reflectometry count (bits 0-9)
        /// </summary>
        TDR = 0x03FF,

        /// <summary>
        /// Retry error - maximum retries exceeded
        /// </summary>
        RTRY = 1 << 10,

        /// <summary>
        /// Loss of carrier during transmission
        /// </summary>
        LCAR = 1 << 11,

        /// <summary>
        /// Late collision detected
        /// </summary>
        LCOL = 1 << 12,

        /// <summary>
        /// Underflow error - FIFO underrun
        /// </summary>
        UFLO = 1 << 14,

        /// <summary>
        /// Buffer error - no ENP with OWN=0 in next descriptor
        /// </summary>
        BUFF = 1 << 15
    }

    /// <summary>
    /// Receive Message Descriptor 1 (RMD1) flags for AMD Am7990 LANCE.
    /// Packet boundary, ownership, and error status for receive ring.
    /// </summary>
    [Flags]
    internal enum RMD1Flags : ushort
    {
        /// <summary>
        /// High order address bits (bits 0-7)
        /// </summary>
        HADR = 0x00FF,

        /// <summary>
        /// End of packet - last buffer of packet
        /// </summary>
        ENP = 1 << 8,

        /// <summary>
        /// Start of packet - first buffer of packet
        /// </summary>
        STP = 1 << 9,

        /// <summary>
        /// Buffer error - no buffer available
        /// </summary>
        BUFF = 1 << 10,

        /// <summary>
        /// CRC error in received packet
        /// </summary>
        CRC = 1 << 11,

        /// <summary>
        /// Overflow error - FIFO overrun
        /// </summary>
        OFLO = 1 << 12,

        /// <summary>
        /// Framing error - non-integer number of bytes
        /// </summary>
        FRAM = 1 << 13,

        /// <summary>
        /// Error occurred during reception
        /// </summary>
        ERR = 1 << 14,

        /// <summary>
        /// Owned by LANCE - LANCE can use this descriptor
        /// </summary>
        OWN = 1 << 15
    }

    /// <summary>
    /// Receive Message Descriptor 3 (RMD3) - message byte count mask.
    /// </summary>
    internal enum RMD3Flags : ushort
    {
        /// <summary>
        /// Message byte count (bits 0-11)
        /// </summary>
        MCNT = 0x0FFF
    }

    [ChipConfig(10000000, Name = "AMD7990", Manufacturer = "AMD",
          Description = "Local Area Network Controller for Ethernet (LANCE)",
          PartNumber = "Am7990", Year = 1982)]
    public class Am7990Lance : IOMemoryBase, IDebugChip
    {
        /// <summary>
        /// Swap the byte lanes of the 16-bit RDP/RAP register ports.
        /// Default false: even address = low byte, odd = high byte (little-endian assembly).
        /// Set true when a BIG-ENDIAN host CPU (e.g. the ND Ethernet-II card's MC68000)
        /// drives the LANCE: the 68000 MOVE.W writes the high byte to the even address, so
        /// without swapping every register word arrives byte-swapped (INIT 0x0001 -> 0x0100,
        /// STOP 0x0004 -> 0x0400) and the chip never initializes. Verified 2026-07-07 from
        /// the ENNS0 firmware LANCE init loop. Sun/SPARC callers keep the default.
        /// </summary>
        public bool SwapByteLanes { get; set; } = false;

        // LANCE registers
        private ushort rap; // Register Address Pointer
        private ushort[] csr = new ushort[4]; // Control and Status Registers 0-3

        // Write latches for 16-bit byte-at-a-time access
        private byte rdpLatchLo;
        private byte rapLatchLo;
        private bool rdpLatchValid;
        private bool rapLatchValid;

        // Register properties for automatic debug UI generation
        [Register(0x00, "RDP", "Register Data Port (CSR Access)")]
        private ushort RegisterDataPort => rap < csr.Length ? csr[rap] : (ushort)0;

        [Register(0x02, "RAP", "Register Address Pointer")]
        private ushort RegisterAddressPointer => rap;

        [Register(0x10, "CSR0", "Control and Status Register")]
        [BitField(0, "INIT", "Initialize", 1)]
        [BitField(1, "STRT", "Start", 1)]
        [BitField(2, "STOP", "Stop", 1)]
        [BitField(3, "TDMD", "Transmit Demand", 1)]
        [BitField(4, "TXON", "Transmitter On", 1)]
        [BitField(5, "RXON", "Receiver On", 1)]
        [BitField(6, "INEA", "Interrupt Enable", 1)]
        [BitField(7, "INTR", "Interrupt Flag", 1)]
        [BitField(8, "IDON", "Initialization Done", 1)]
        [BitField(9, "TINT", "Transmit Interrupt", 1)]
        [BitField(10, "RINT", "Receive Interrupt", 1)]
        [BitField(11, "MERR", "Memory Error", 1)]
        [BitField(12, "MISS", "Missed Packet", 1)]
        [BitField(13, "CERR", "Collision Error", 1)]
        [BitField(14, "BABL", "Babble (TX Timeout)", 1)]
        [BitField(15, "ERR", "Error (Composite)", 1)]
        private CSR0Flags CSR0 => (CSR0Flags)csr[0];

        [Register(0x12, "CSR1", "Initialization Block Address Low")]
        private ushort CSR1 => csr[1];

        [Register(0x14, "CSR2", "Initialization Block Address High")]
        private ushort CSR2 => csr[2];

        [Register(0x16, "CSR3", "Interrupt Masks and Deferral Control")]
        [BitField(0, "DXMT2PD", "Disable TX Two Part Deferral", 1)]
        [BitField(3, "EMBA", "Enable Modified Back-off Algorithm", 1)]
        [BitField(8, "IDONM", "Initialization Done Mask", 1)]
        [BitField(9, "TINTM", "Transmit Interrupt Mask", 1)]
        [BitField(10, "RINTM", "Receive Interrupt Mask", 1)]
        [BitField(11, "MERRM", "Memory Error Mask", 1)]
        [BitField(12, "MISSM", "Missed Packet Mask", 1)]
        [BitField(13, "CERRM", "Collision Error Mask", 1)]
        [BitField(14, "BABLM", "Babble Mask", 1)]
        private CSR3Flags CSR3 => (CSR3Flags)csr[3];

        // Initialization block
        private uint initBlockAddress;
        private bool initialized;

        // Mode and addressing from initialization block
        private ModeFlags mode;
        private ulong logicalAddressFilter;          // 64-bit multicast filter
        private byte[] physicalAddress = new byte[6]; // MAC address

        // Receive ring buffer state
        private uint rxRingBase;
        private byte rxRingMask;
        private byte rxRingPos;
        private ushort[] rxMd = new ushort[4];  // Current RX descriptor

        // Transmit ring buffer state
        private uint txRingBase;
        private byte txRingMask;
        private byte txRingPos;
        private ushort[] txMd = new ushort[4];  // Current TX descriptor

        // Loopback buffer
        private byte[] loopbackBuffer = new byte[1522]; // Max Ethernet frame (1518) + FCS (4)
        private int loopbackLength;
        private bool _inLoopbackReceive; // Set during internal loopback RX to bypass external-discard check

        // Packet buffer for TX/RX
        private byte[] packetBuffer = new byte[4096];

        // Network state
        private bool receiverEnabled;
        private bool transmitterEnabled;
        private bool _txPollPending; // Set by TDMD/STRT — Clock() polls TX only when true

        // Thread-safe RX queue — pcap capture thread enqueues, Clock() dequeues
        // This prevents concurrent access to chip state from two threads.
        private readonly object _rxQueueLock = new object();
        private byte[]?[] _rxQueue = new byte[16][];
        private int[] _rxQueueLengths = new int[16];
        private int _rxQueueHead;  // Next write position (pcap thread)
        private int _rxQueueTail;  // Next read position (emulator thread)
        private int _rxQueueCount; // Number of queued packets

        // Interrupt handling
        private bool _irqAsserted; // Track interrupt line state for edge detection
        public delegate void LANCEInterrupt();
        public event LANCEInterrupt? OnLANCEIRQ;

        /// <summary>
        /// Returns true if LANCE interrupt is currently active (INTR flag set with INEA enabled)
        /// Used by ETHSTAT register to report LAN interrupt state.
        /// </summary>
        public bool IsInterruptActive => (csr[0] & (ushort)CSR0Flags.INTR) != 0 &&
                                         (csr[0] & (ushort)CSR0Flags.INEA) != 0;

        /// <summary>
        /// Returns a copy of the 6-byte station (MAC) address the guest programmed into the
        /// LANCE via the init block PADR. All zero until the guest initializes the chip. Used
        /// by a network bridge to drop the card's own transmitted frames echoed back by a
        /// promiscuous capture (a LANCE in normal mode does not receive its own transmissions).
        /// </summary>
        public byte[] GetPhysicalAddress()
        {
            byte[] copy = new byte[6];
            Array.Copy(physicalAddress, copy, 6);
            return copy;
        }

        // Packet transmit event (for external network integration)
        public delegate void PacketTransmitDelegate(byte[] data, int length);
        public event PacketTransmitDelegate? OnPacketTransmit;

        // Packet receive event (raw inbound frame, before LANCE address filtering) - for
        // debug/decoding hooks. Additive and optional: consumers that do not subscribe are
        // unaffected. Fired when a frame is enqueued from the network backend.
        public delegate void PacketReceiveDelegate(byte[] data, int length);
        public event PacketReceiveDelegate? OnPacketReceive;

        /// <summary>
        /// Called when the station address changes: the guest's init block loaded a different
        /// PADR, or a reset cleared it. Both arguments are fresh 6-byte copies; all zeros means
        /// "no address". Raised on the thread that runs the LANCE (the emulation thread).
        /// </summary>
        /// <param name="oldAddress">The address the card had before.</param>
        /// <param name="newAddress">The address it has now.</param>
        public delegate void PhysicalAddressChangedDelegate(byte[] oldAddress, byte[] newAddress);

        /// <summary>
        /// Raised when the station address changes (see <see cref="PhysicalAddressChangedDelegate"/>).
        /// Additive and optional: a network bridge uses it to tell its backend which unicast
        /// frames belong to this card before the card has sent anything.
        /// </summary>
        public event PhysicalAddressChangedDelegate? OnPhysicalAddressChanged;

        // DMA callbacks for ring buffer access
        public delegate ushort DmaReadCallback(uint address);
        public delegate void DmaWriteCallback(uint address, ushort data);
        public DmaReadCallback? DmaIn { get; set; }
        public DmaWriteCallback? DmaOut { get; set; }

        // Legacy delegates - for PLANC integration
        public delegate byte ReadMemoryDelegate(uint address);
        public delegate void WriteMemoryDelegate(uint address, byte value);
        public ReadMemoryDelegate? ReadMemory;
        public WriteMemoryDelegate? WriteMemory;

        public Am7990Lance(uint start_address, uint length, string name) : base(start_address, length, name)
        {
            Reset();
        }

        public override void Reset()
        {
            rap = 0;
            Array.Clear(csr, 0, csr.Length);

            // CSR0 starts with STOP bit set
            csr[0] = (ushort)CSR0Flags.STOP;

            // Reset write latches
            rdpLatchLo = 0;
            rapLatchLo = 0;
            rdpLatchValid = false;
            rapLatchValid = false;

            initialized = false;
            receiverEnabled = false;
            transmitterEnabled = false;
            _txPollPending = false;

            // Drop the interrupt line as part of the reset, and TELL the wrapper.
            //
            // This used to be a bare "_irqAsserted = false", which left the two sides of the
            // line disagreeing: the chip believed it was clear while whoever drives the CPU
            // had last been told it was asserted, and nothing ever corrected that. A STOP
            // write or a LANRESET strobe while an interrupt was up therefore stranded the
            // CPU level asserted for good. NDBusEthernetII's own comment claims "LANRESET
            // releases the line, at which point the Am7990 core fires OnLANCEIRQ" - it did
            // not, and this makes that true.
            bool wasAsserted = _irqAsserted;
            _irqAsserted = false;
            if (wasAsserted)
            {
                OnLANCEIRQ?.Invoke();
            }

            // Reset mode and addressing
            mode = 0;
            logicalAddressFilter = 0;
            byte[] beforeReset = GetPhysicalAddress();
            Array.Clear(physicalAddress, 0, 6);
            RaiseIfAddressChanged(beforeReset);

            // Reset ring buffers
            rxRingBase = 0;
            rxRingMask = 0;
            rxRingPos = 0;
            Array.Clear(rxMd, 0, 4);

            txRingBase = 0;
            txRingMask = 0;
            txRingPos = 0;
            Array.Clear(txMd, 0, 4);

            // Reset loopback
            loopbackLength = 0;

            Logger.Log("LANCE Reset completed", Logger.LogLevel.Device);
        }

        public override byte Read(uint address)
        {
            int regAddress = (int)(address - base.StartAddress);

            // Handle address mirroring (EF01XX = EF00XX)
            if (regAddress > 0x100)
                regAddress -= 0x100;

            // Round down to even address for register determination (16-bit registers)
            LANCERegisters reg = (LANCERegisters)(regAddress & ~1);
            ushort value = 0;

            switch (reg)
            {
                case LANCERegisters.RegisterDataPort: // RDP
                    value = ReadCSR(rap);
                    Logger.Log($"LANCE RDP Read CSR{rap} = 0x{value:X4}", Logger.LogLevel.Device);
                    break;

                case LANCERegisters.RegisterAddressPort: // RAP
                    value = rap;
                    Logger.Log($"LANCE RAP Read = 0x{value:X4}", Logger.LogLevel.Device);
                    break;

                default:
                    Logger.Log($"LANCE Read from unknown register 0x{regAddress:X2}", Logger.LogLevel.Device);
                    break;
            }

            // LANCE uses 16-bit registers, return appropriate byte.
            // SwapByteLanes flips which address parity carries the high/low byte
            // (big-endian host, e.g. the 68000-driven ND Ethernet-II card).
            bool evenIsLow = ((address & 1) == 0) != SwapByteLanes;
            if (evenIsLow)
                return (byte)(value & 0xFF);        // Low byte
            else
                return (byte)((value >> 8) & 0xFF); // High byte
        }

        public override void Write(uint address, byte value)
        {
            int regAddress = (int)(address - base.StartAddress);

            // Handle address mirroring (EF01XX = EF00XX)
            if (regAddress > 0x100)
                regAddress -= 0x100;

            // Round down to even address for register determination (16-bit registers)
            LANCERegisters reg = (LANCERegisters)(regAddress & ~1);

            // LANCE uses 16-bit writes with byte latching
            if ((address & 1) == 0)
            {
                // Writing to even address (low byte) - latch it
                switch (reg)
                {
                    case LANCERegisters.RegisterDataPort:
                        rdpLatchLo = value;
                        rdpLatchValid = true;
                        break;

                    case LANCERegisters.RegisterAddressPort:
                        rapLatchLo = value;
                        rapLatchValid = true;
                        break;
                }
            }
            else
            {
                // Writing to odd address (high byte) - combine with latched low byte and execute
                ushort writeValue;
                switch (reg)
                {
                    case LANCERegisters.RegisterDataPort: // RDP
                        // Even byte latched first; odd byte triggers. When SwapByteLanes,
                        // the latched even byte is the HIGH byte and this odd byte is the LOW
                        // byte (big-endian 68000 host); otherwise the reverse (little-endian).
                        writeValue = SwapByteLanes
                            ? (ushort)((rdpLatchValid ? rdpLatchLo << 8 : 0) | value)
                            : (ushort)(rdpLatchValid ? (rdpLatchLo | (value << 8)) : (value << 8));
                        rdpLatchValid = false;
                        WriteCSR(rap, writeValue);
                        Logger.Log($"LANCE RDP Write CSR{rap} = 0x{writeValue:X4}", Logger.LogLevel.Device);
                        break;

                    case LANCERegisters.RegisterAddressPort: // RAP
                        writeValue = SwapByteLanes
                            ? (ushort)((rapLatchValid ? rapLatchLo << 8 : 0) | value)
                            : (ushort)(rapLatchValid ? (rapLatchLo | (value << 8)) : (value << 8));
                        rapLatchValid = false;
                        rap = (ushort)(writeValue & 0x3); // Only 2 bits used (CSR 0-3)
                        Logger.Log($"LANCE RAP Write = 0x{rap:X4}", Logger.LogLevel.Device);
                        break;

                    default:
                        Logger.Log($"LANCE Write to unknown register 0x{regAddress:X2}", Logger.LogLevel.Device);
                        break;
                }
            }
        }

        #region IDebugChip Implementation

        /// <summary>
        /// Safe read that doesn't affect chip state or trigger side effects
        /// Base class handles ReadDebugW(), ReadDebugL(), GetChipInfo(), GetRegisterSnapshot(),
        /// GetRegisterInfo(), HasRegisterChanged(), ResetChangeTracking() automatically via attributes
        /// </summary>
        public override byte ReadDebug(uint address)
        {
            uint localAddress = address - StartAddress;
            if (localAddress >= 4) // LANCE has 2 main registers (RDP, RAP) but we'll show CSRs too
                return 0xFF;

            // Handle address mirroring
            if (localAddress > 0x100)
                localAddress -= 0x100;

            LANCERegisters reg = (LANCERegisters)localAddress;
            ushort value = 0;

            switch (reg)
            {
                case LANCERegisters.RegisterDataPort: // RDP
                                                      // For debugging, read CSR without side effects
                    if (rap < csr.Length)
                        value = csr[rap];
                    break;

                case LANCERegisters.RegisterAddressPort: // RAP
                    value = rap;
                    break;
            }

            // Return appropriate byte
            if ((address & 1) == 0)
                return (byte)(value & 0xFF);        // Low byte
            else
                return (byte)((value >> 8) & 0xFF); // High byte
        }

        // Base class automatically handles:
        // - ReadDebugW() and ReadDebugL() via ReadDebug()
        // - GetChipInfo() via [ChipConfig] attribute
        // - GetRegisterSnapshot() via [Register] attributes
        // - GetRegisterInfo() via [Register] and [BitField] attributes
        // - HasRegisterChanged() with automatic change tracking
        // - ResetChangeTracking() with automatic cache management
        // - GetChipDisplayName() with type name fallback

        #endregion IDebugChip Implementation

        private ushort ReadCSR(ushort csrNumber)
        {
            if (csrNumber >= csr.Length)
                return 0;

            // CSR0 interrupt bits (RINT, TINT, IDON, etc) are write-1-to-clear, not read-to-clear
            return csr[csrNumber];
        }

        private void WriteCSR(ushort csrNumber, ushort value)
        {
            if (csrNumber >= csr.Length)
                return;

            switch (csrNumber)
            {
                case 0: // CSR0 - Control and Status
                    WriteCSR0(value);
                    break;

                case 1: // CSR1 - Init Block Address Low
                        // Only writable when STOP is set
                    if ((csr[0] & (ushort)CSR0Flags.STOP) != 0)
                    {
                        csr[1] = value;
                        initBlockAddress = (initBlockAddress & 0xFFFF0000) | value;
                        Logger.Log($"LANCE Init Block Address Low = 0x{value:X4}", Logger.LogLevel.Device);
                    }
                    break;

                case 2: // CSR2 - Init Block Address High
                        // Only writable when STOP is set
                    if ((csr[0] & (ushort)CSR0Flags.STOP) != 0)
                    {
                        csr[2] = value;
                        initBlockAddress = (initBlockAddress & 0x0000FFFF) | ((uint)value << 16);
                        Logger.Log($"LANCE Init Block Address High = 0x{value:X4}, Full Address = 0x{initBlockAddress:X8}", Logger.LogLevel.Device);
                    }
                    break;

                case 3: // CSR3 - Interrupt Masks and Deferral Control
                        // Only writable when STOP is set, and masked to low 3 bits
                    if ((csr[0] & (ushort)CSR0Flags.STOP) != 0)
                    {
                        csr[3] = (ushort)(value & 0x0007);  // CSR3_MASK
                        Logger.Log($"LANCE CSR3 (Interrupt Masks) = 0x{csr[3]:X4}", Logger.LogLevel.Device);
                    }
                    CheckInterrupts();
                    break;
            }
        }

        private void WriteCSR0(ushort value)
        {
            CSR0Flags flags = (CSR0Flags)value;

            // STOP takes priority over all other bits
            if (flags.HasFlag(CSR0Flags.STOP))
            {
                if ((csr[0] & (ushort)CSR0Flags.STOP) == 0)
                {
                    Logger.Log("LANCE Stop command (device reset)", Logger.LogLevel.Device);
                    Reset();
                }
                return;
            }

            // Clear interrupt/error flags by writing 1 (write-1-to-clear)
            ushort clearMask = (ushort)(CSR0Flags.BABL | CSR0Flags.CERR | CSR0Flags.MISS | CSR0Flags.MERR |
                                       CSR0Flags.RINT | CSR0Flags.TINT | CSR0Flags.IDON);
            csr[0] &= (ushort)~(value & clearMask);

            // Handle INIT - requires STOP to be set first
            if (flags.HasFlag(CSR0Flags.INIT) && (csr[0] & (ushort)CSR0Flags.INIT) == 0)
            {
                if ((csr[0] & (ushort)CSR0Flags.STOP) != 0)
                {
                    Logger.Log("LANCE Initialize command", Logger.LogLevel.Device);
                    ExecuteInitialize();
                }
                else
                {
                    // INIT without STOP - just set IDON if previously initialized
                    csr[0] |= initialized ? (ushort)CSR0Flags.IDON : (ushort)CSR0Flags.INIT;
                }
            }

            // Handle STRT
            if (flags.HasFlag(CSR0Flags.STRT) && (csr[0] & (ushort)CSR0Flags.STRT) == 0)
            {
                Logger.Log("LANCE Start command", Logger.LogLevel.Device);
                ExecuteStart();
            }

            // Handle TDMD (transmit demand)
            if (flags.HasFlag(CSR0Flags.TDMD) && (csr[0] & (ushort)CSR0Flags.TDMD) == 0)
            {
                Logger.Log("LANCE Transmit Demand", Logger.LogLevel.Device);
                csr[0] |= (ushort)CSR0Flags.TDMD;
                _txPollPending = true;
                TransmitPoll();
            }

            // Handle interrupt enable (read/write bit at all times per datasheet)
            if (flags.HasFlag(CSR0Flags.INEA))
                csr[0] |= (ushort)CSR0Flags.INEA;
            else
                csr[0] &= unchecked((ushort)~(ushort)CSR0Flags.INEA);

            // Update composite ERR flag: ERR = BABL | CERR | MISS | MERR
            if ((csr[0] & (ushort)(CSR0Flags.BABL | CSR0Flags.CERR | CSR0Flags.MISS | CSR0Flags.MERR)) != 0)
                csr[0] |= (ushort)CSR0Flags.ERR;
            else
                csr[0] &= unchecked((ushort)~(ushort)CSR0Flags.ERR);

            // Update composite INTR flag: INTR = BABL | MISS | MERR | RINT | TINT | IDON
            if ((csr[0] & (ushort)(CSR0Flags.BABL | CSR0Flags.MISS | CSR0Flags.MERR |
                                   CSR0Flags.RINT | CSR0Flags.TINT | CSR0Flags.IDON)) != 0)
                csr[0] |= (ushort)CSR0Flags.INTR;
            else
                csr[0] &= unchecked((ushort)~(ushort)CSR0Flags.INTR);

            CheckInterrupts();
        }

        private void ExecuteInitialize()
        {
            if (DmaIn == null)
            {
                Logger.Log("LANCE Initialize failed - no DMA callback", Logger.LogLevel.Device);
                SetMemoryError();
                return;
            }

            // Get initialization block address from CSR1/CSR2
            uint initAddr = (((uint)csr[2] << 16) | csr[1]) & 0xFFFFFE;

            if (initAddr == 0)
            {
                Logger.Log("LANCE Initialize failed - no init block address", Logger.LogLevel.Device);
                return;
            }

            // Read 12 words (24 bytes) of initialization block
            ushort[] initBlock = new ushort[12];
            for (int i = 0; i < 12; i++)
                initBlock[i] = DmaIn(initAddr + (uint)(i * 2));

            // Word 0: Mode register
            mode = (ModeFlags)initBlock[0];

            // Words 1-3: Physical address (6 bytes, little-endian)
            byte[] beforeInit = GetPhysicalAddress();
            physicalAddress[0] = (byte)(initBlock[1] & 0xFF);
            physicalAddress[1] = (byte)(initBlock[1] >> 8);
            physicalAddress[2] = (byte)(initBlock[2] & 0xFF);
            physicalAddress[3] = (byte)(initBlock[2] >> 8);
            physicalAddress[4] = (byte)(initBlock[3] & 0xFF);
            physicalAddress[5] = (byte)(initBlock[3] >> 8);
            RaiseIfAddressChanged(beforeInit);

            // Words 4-7: Logical address filter (64-bit multicast filter)
            logicalAddressFilter = ((ulong)initBlock[7] << 48) |
                                   ((ulong)initBlock[6] << 32) |
                                   ((ulong)initBlock[5] << 16) |
                                   initBlock[4];

            // Words 8-9: Receive ring pointer (24-bit address + 3-bit length)
            rxRingBase = (((uint)(initBlock[9] & 0xFF) << 16) | initBlock[8]) & 0xFFFFF8;
            rxRingMask = (byte)((1 << ((initBlock[9] >> 13) & 7)) - 1);

            // Words 10-11: Transmit ring pointer (24-bit address + 3-bit length)
            txRingBase = (((uint)(initBlock[11] & 0xFF) << 16) | initBlock[10]) & 0xFFFFF8;
            txRingMask = (byte)((1 << ((initBlock[11] >> 13) & 7)) - 1);

            // Reset ring positions
            rxRingPos = 0;
            txRingPos = 0;

            initialized = true;

            // Set IDON and INIT bits, clear STOP
            csr[0] |= (ushort)(CSR0Flags.IDON | CSR0Flags.INIT);
            csr[0] &= unchecked((ushort)~(ushort)CSR0Flags.STOP);

            Logger.Log($"LANCE Initialized: mode=0x{(ushort)mode:X4} MAC={physicalAddress[0]:X2}:{physicalAddress[1]:X2}:{physicalAddress[2]:X2}:{physicalAddress[3]:X2}:{physicalAddress[4]:X2}:{physicalAddress[5]:X2}", Logger.LogLevel.Device);
            Logger.Log($"LANCE RX ring=0x{rxRingBase:X6} ({(rxRingMask + 1)} entries) TX ring=0x{txRingBase:X6} ({(txRingMask + 1)} entries)", Logger.LogLevel.Device);
            Logger.Log($"LANCE CSR3=0x{csr[3]:X4} BSWP={(csr[3] & 0x04) != 0} LADRF=0x{logicalAddressFilter:X16}", Logger.LogLevel.Device);

            CheckInterrupts();
        }

        /// <summary>Raises <see cref="OnPhysicalAddressChanged"/> when PADR differs from <paramref name="before"/>.</summary>
        private void RaiseIfAddressChanged(byte[] before)
        {
            PhysicalAddressChangedDelegate? handler = OnPhysicalAddressChanged;
            if (handler == null)
            {
                return;
            }
            for (int i = 0; i < 6; i++)
            {
                if (before[i] != physicalAddress[i])
                {
                    handler(before, GetPhysicalAddress());
                    return;
                }
            }
        }

        private void ExecuteStart()
        {
            if (!initialized)
            {
                Logger.Log("LANCE Start failed - not initialized", Logger.LogLevel.Device);
                return;
            }

            csr[0] |= (ushort)CSR0Flags.STRT;
            csr[0] &= unchecked((ushort)~(ushort)CSR0Flags.STOP);

            // Check MODE flags for receiver/transmitter disable
            if ((mode & ModeFlags.DRX) != 0)
            {
                csr[0] &= unchecked((ushort)~(ushort)CSR0Flags.RXON);
                receiverEnabled = false;
            }
            else
            {
                csr[0] |= (ushort)CSR0Flags.RXON;
                receiverEnabled = true;
            }

            if ((mode & ModeFlags.DTX) != 0)
            {
                csr[0] &= unchecked((ushort)~(ushort)CSR0Flags.TXON);
                transmitterEnabled = false;
            }
            else
            {
                csr[0] |= (ushort)CSR0Flags.TXON;
                transmitterEnabled = true;
            }

            // Initial TX scan after start (per TME: sets CALLOUT_TRANSMIT_SCAN on start)
            _txPollPending = true;

            Logger.Log($"LANCE Started - RX={(receiverEnabled ? "ON" : "OFF")} TX={(transmitterEnabled ? "ON" : "OFF")}", Logger.LogLevel.Device);
        }

        private void ExecuteStop()
        {
            csr[0] |= (ushort)CSR0Flags.STOP;
            csr[0] &= unchecked((ushort)~(ushort)(CSR0Flags.RXON | CSR0Flags.TXON));

            receiverEnabled = false;
            transmitterEnabled = false;

            Logger.Log("LANCE Stopped", Logger.LogLevel.Device);
        }

        private void ExecuteTransmitDemand()
        {
            csr[0] |= (ushort)CSR0Flags.TDMD;
            TransmitPoll();
        }

        /// <summary>
        /// Poll for transmit descriptors and process them
        /// </summary>
        public void TransmitPoll()
        {
            // Clear transmit demand UNCONDITIONALLY: per the Am7990 datasheet TDMD is
            // "cleared by internal logic" once the poll runs - the demand is consumed even
            // when the transmitter is off (TXON=0, e.g. chip still stopped), in which case
            // there is simply nothing to do. Clearing only inside the TXON branch (the old
            // code) left TDMD stuck at 1 on a stopped chip, failing the self-clear the
            // datasheet promises (Test_LANCE_TDMD_TransmitDemand).
            csr[0] &= unchecked((ushort)~(ushort)CSR0Flags.TDMD);

            // Check transmitter enabled
            if ((csr[0] & (ushort)CSR0Flags.TXON) != 0)
            {
                if (DmaIn == null || DmaOut == null)
                    return;

                // Read transmit descriptor TMD1
                uint ringAddr = (txRingBase + ((uint)txRingPos << 3)) & 0xFFFFF8;
                txMd[1] = DmaIn(ringAddr | 2);

                // Only log when there's something to transmit (OWN=1)
                if ((txMd[1] & (ushort)TMD1Flags.OWN) != 0)
                    Logger.Log($"LANCE TX poll: ring[{txRingPos}] addr=0x{ringAddr:X6} tmd1=0x{txMd[1]:X4} STP={(txMd[1] & 0x0200) != 0}", Logger.LogLevel.Device);

                // Check ownership
                if ((txMd[1] & (ushort)TMD1Flags.OWN) != 0)
                {
                    // Check for start of packet
                    if ((txMd[1] & (ushort)TMD1Flags.STP) == 0)
                    {
                        Logger.Log($"LANCE TX: no STP on OWN descriptor, clearing OWN and advancing", Logger.LogLevel.Device);
                        // Clear ownership and advance ring
                        DmaOut(ringAddr | 2, (ushort)(txMd[1] & ~(ushort)TMD1Flags.OWN));
                        txRingPos = (byte)((txRingPos + 1) & txRingMask);
                    }
                    else
                    {
                        Transmit();
                    }
                }
            }

            // Receive pending loopback data (bypass external-discard check)
            if (loopbackLength > 0 && (mode & ModeFlags.LOOP) != 0)
            {
                Logger.Log($"LANCE receive loopback packet length {loopbackLength}", Logger.LogLevel.Device);
                _inLoopbackReceive = true;
                int result = ReceivePacket(loopbackBuffer, loopbackLength);
                _inLoopbackReceive = false;
                loopbackLength = 0;
                ReceiveComplete(result);
            }
        }

        /// <summary>
        /// Transmit a packet by reading from TX ring descriptors
        /// </summary>
        private void Transmit()
        {
            if (DmaIn == null || DmaOut == null)
                return;

            bool appendFcs = (mode & ModeFlags.DTCR) == 0;
            uint ringAddr = (txRingBase + ((uint)txRingPos << 3)) & 0xFFFFF8;
            int length = 0;

            while (true)
            {
                // Read TMD0 and TMD2
                txMd[0] = DmaIn(ringAddr | 0);
                txMd[2] = DmaIn(ringAddr | 4);
                txMd[3] = 0;

                uint bufAddr = ((uint)(txMd[1] & (ushort)TMD1Flags.HADR) << 16) | txMd[0];
                int bufLen = GetBufferLength(txMd[2]);

                Logger.Log($"LANCE TX: tmd0=0x{txMd[0]:X4} tmd1=0x{txMd[1]:X4} tmd2=0x{txMd[2]:X4} bufAddr=0x{bufAddr:X6} bufLen={bufLen} ENP={(txMd[1] & 0x0100) != 0}", Logger.LogLevel.Device);

                // Clear ownership
                txMd[1] &= unchecked((ushort)~(ushort)TMD1Flags.OWN);

                if (bufLen == 0)
                {
                    Logger.Log("LANCE TX: zero-length buffer, skipping", Logger.LogLevel.Device);
                    DmaOut(ringAddr | 2, txMd[1]);
                    txRingPos = (byte)((txRingPos + 1) & txRingMask);
                    return;
                }

                // Read packet data from memory
                DmaReadBuffer(bufAddr, packetBuffer, length, bufLen);
                length += bufLen;

                // Check for end of packet
                if ((txMd[1] & (ushort)TMD1Flags.ENP) == 0)
                {
                    // Need to chain to next descriptor
                    byte nextRingPos = (byte)((txRingPos + 1) & txRingMask);
                    uint nextRingAddr = (txRingBase + ((uint)nextRingPos << 3)) & 0xFFFFF8;
                    ushort nextTmd1 = DmaIn(nextRingAddr | 2);

                    if ((nextTmd1 & (ushort)TMD1Flags.OWN) != 0)
                    {
                        // Update current descriptor
                        DmaOut(ringAddr | 2, txMd[1]);

                        // Advance ring
                        txRingPos = nextRingPos;
                        ringAddr = nextRingAddr;
                        txMd[1] = nextTmd1;
                    }
                    else
                    {
                        // Buffer error - next descriptor not owned
                        txMd[1] |= (ushort)TMD1Flags.ERR;
                        txMd[3] |= (ushort)(TMD3Flags.BUFF | TMD3Flags.UFLO);
                        DmaOut(ringAddr | 6, txMd[3]);

                        // Turn off transmitter
                        csr[0] &= unchecked((ushort)~(ushort)CSR0Flags.TXON);
                        transmitterEnabled = false;
                        break;
                    }
                }
                else
                {
                    break;
                }
            }

            // Check for babble (>1518 bytes)
            if (length > 1518)
                csr[0] |= (ushort)(CSR0Flags.ERR | CSR0Flags.BABL);

            // Preserve the FCS-LESS frame length before we append the 4-byte FCS below.
            // The FCS is a physical-layer artifact: real hardware puts it on the wire and the
            // receiving LANCE counts it in MCNT, but software Ethernet backends (pcap/tap/udp/
            // tcp/in-process bridge) universally carry FCS-LESS frames, and our own RX path
            // (ReceivePacket) already RE-ACCOUNTS the 4 FCS bytes back into MCNT (result + 4).
            // If we ALSO handed the backend the FCS, the receiver would DOUBLE-COUNT it (MCNT is
            // 4 too high). That breaks the ND ENCOS firmware's 802.3 length-consistency check
            // (RCVCOMPLETE gate2 @0x5D18: received-data-length must equal the 802.3 length field),
            // so every unicast COSMOS frame is silently discarded and connect-to fails with
            // "Remote system not available". So the BACKEND gets the FCS-less frame; internal
            // loopback below keeps the full frame (with FCS) for CRC realism.
            int wireLength = length;

            // Append FCS if needed
            if (appendFcs && length > 0)
            {
                uint crc = Crc32.Calculate(packetBuffer, 0, length);
                packetBuffer[length++] = (byte)crc;
                packetBuffer[length++] = (byte)(crc >> 8);
                packetBuffer[length++] = (byte)(crc >> 16);
                packetBuffer[length++] = (byte)(crc >> 24);
            }

            // Handle loopback mode
            if ((mode & ModeFlags.LOOP) != 0)
            {
                // Forced collision mode (COLL + INTL)
                if ((mode & ModeFlags.COLL) != 0 && (mode & ModeFlags.INTL) != 0)
                {
                    TransmitComplete(-1);  // Forced collision error
                    return;
                }

                // Copy to loopback buffer (no size restriction per MAME/TME reference)
                Array.Copy(packetBuffer, 0, loopbackBuffer, 0, length);
                loopbackLength = length;

                // Internal loopback completes immediately
                if ((mode & ModeFlags.INTL) != 0)
                {
                    TransmitComplete(length);
                    return;
                }
            }
            else
            {
                // Log packet header before sending (wireLength = FCS-less length put on the backend)
                if (wireLength >= 14)
                {
                    Logger.Log($"LANCE TX packet: {wireLength} bytes dst={packetBuffer[0]:X2}:{packetBuffer[1]:X2}:{packetBuffer[2]:X2}:{packetBuffer[3]:X2}:{packetBuffer[4]:X2}:{packetBuffer[5]:X2} src={packetBuffer[6]:X2}:{packetBuffer[7]:X2}:{packetBuffer[8]:X2}:{packetBuffer[9]:X2}:{packetBuffer[10]:X2}:{packetBuffer[11]:X2} type=0x{packetBuffer[12]:X2}{packetBuffer[13]:X2}", Logger.LogLevel.Device);
                }
                // Send packet via callback - FCS-LESS frame (see wireLength note above; the RX
                // path re-accounts the FCS into MCNT, so sending it here would double-count it).
                OnPacketTransmit?.Invoke(packetBuffer, wireLength);
            }

            TransmitComplete(length);
        }

        /// <summary>
        /// Complete transmit operation - update descriptor and generate interrupt
        /// </summary>
        /// <param name="result">
        /// Positive = bytes transmitted successfully
        /// -2 = invalid loopback packet
        /// -1 = forced collision
        /// 0 = failure to transmit (loss of carrier)
        /// </param>
        private void TransmitComplete(int result)
        {
            if (DmaOut == null)
                return;

            uint ringAddr = (txRingBase + ((uint)txRingPos << 3)) & 0xFFFFF8;

            // Handle error cases
            switch (result)
            {
                case -2: // Invalid loopback packet
                    txMd[1] |= (ushort)TMD1Flags.ERR;
                    break;

                case -1: // Forced collision
                    txMd[1] |= (ushort)TMD1Flags.ERR;
                    txMd[3] |= (ushort)TMD3Flags.RTRY;
                    DmaOut(ringAddr | 6, txMd[3]);
                    break;

                case 0: // Failure to transmit (loss of carrier)
                    txMd[1] |= (ushort)TMD1Flags.ERR;
                    txMd[3] |= (ushort)TMD3Flags.LCAR;
                    DmaOut(ringAddr | 6, txMd[3]);
                    break;
            }

            Logger.Log($"LANCE transmit complete tmd1=0x{txMd[1]:X4} tmd3=0x{txMd[3]:X4}", Logger.LogLevel.Device);

            // Update the final descriptor
            DmaOut(ringAddr | 2, txMd[1]);

            // Advance ring
            txRingPos = (byte)((txRingPos + 1) & txRingMask);

            // Generate transmit interrupt
            csr[0] |= (ushort)(CSR0Flags.TINT | CSR0Flags.INTR);
            CheckInterrupts();
        }

        #region Receive Processing

        /// <summary>
        /// Receive a packet from the network
        /// </summary>
        /// <param name="buffer">Packet data including FCS</param>
        /// <param name="length">Packet length including FCS</param>
        /// <returns>Number of bytes received, -1 if filtered/disabled, -2 if missed</returns>
        public int ReceivePacket(byte[] buffer, int length)
        {
            // Discard external packets in internal loopback mode
            if (!_inLoopbackReceive && (mode & ModeFlags.LOOP) != 0 && (mode & ModeFlags.INTL) != 0)
                return 0;

            // Check receiver enabled
            if ((csr[0] & (ushort)CSR0Flags.RXON) == 0)
            {
                Logger.Log($"LANCE RX: dropped {length} bytes (RXON=0)", Logger.LogLevel.Device);
                RxDroppedRxOff++;
                return -1;
            }

            if (DmaIn == null || DmaOut == null)
                return -1;

            // In loopback mode, bypass minimum length check and address filter
            if ((mode & ModeFlags.LOOP) == 0)
            {
                if (length < 14)
                    return 0;

                if (!AddressFilter(buffer))
                {
                    // Frame was for a different station (dst MAC != our MAC, not broadcast/multicast
                    // we listen to). Counted so `net stat` can distinguish "arrived but filtered"
                    // from "arrived and accepted" - the key question when RX shows > 0 but nothing
                    // reaches the guest. Not logged (too noisy on a live promiscuous capture).
                    RxFiltered++;
                    return -1;
                }
            }

            // Only log packets that pass the filter (these are the interesting ones)
            if (length >= 14)
            {
                Logger.Log($"LANCE RX accepted: {length} bytes dst={buffer[0]:X2}:{buffer[1]:X2}:{buffer[2]:X2}:{buffer[3]:X2}:{buffer[4]:X2}:{buffer[5]:X2} src={buffer[6]:X2}:{buffer[7]:X2}:{buffer[8]:X2}:{buffer[9]:X2}:{buffer[10]:X2}:{buffer[11]:X2} type=0x{buffer[12]:X2}{buffer[13]:X2}", Logger.LogLevel.Device);
            }

            // Read receive descriptor RMD1
            uint ringAddr = (rxRingBase + ((uint)rxRingPos << 3)) & 0xFFFFF8;
            rxMd[1] = DmaIn(ringAddr | 2);

            Logger.Log($"LANCE RX: ring[{rxRingPos}] addr=0x{ringAddr:X6} rmd1=0x{rxMd[1]:X4} OWN={(rxMd[1] & 0x8000) != 0}", Logger.LogLevel.Device);

            // Check ownership
            if ((rxMd[1] & (ushort)RMD1Flags.OWN) == 0)
            {
                Logger.Log($"LANCE RX: MISS — no buffer (OWN=0)", Logger.LogLevel.Device);
                csr[0] |= (ushort)(CSR0Flags.ERR | CSR0Flags.MISS);
                RxMissed++; // passed the filter but the guest gave the LANCE no RX buffer
                return -2;
            }

            // Flag start of packet
            rxMd[1] |= (ushort)RMD1Flags.STP;

            int offset = 0;
            while (offset < length)
            {
                // Read RMD0 and RMD2
                rxMd[0] = DmaIn(ringAddr | 0);
                rxMd[2] = DmaIn(ringAddr | 4);

                uint bufAddr = ((uint)(rxMd[1] & (ushort)RMD1Flags.HADR) << 16) | rxMd[0];
                int bufLen = GetBufferLength(rxMd[2]);

                // Write packet data to memory
                int count = length - offset;
                if (count > bufLen) count = bufLen;
                DmaWriteBuffer(bufAddr, buffer, offset, count);
                offset += count;

                // Clear ownership
                rxMd[1] &= unchecked((ushort)~(ushort)RMD1Flags.OWN);

                if (offset < length)
                {
                    // Need more buffers - look ahead to next descriptor
                    byte nextRingPos = (byte)((rxRingPos + 1) & rxRingMask);
                    uint nextRingAddr = (rxRingBase + ((uint)nextRingPos << 3)) & 0xFFFFF8;
                    ushort nextRmd1 = DmaIn(nextRingAddr | 2);

                    if ((nextRmd1 & (ushort)RMD1Flags.OWN) != 0)
                    {
                        // Update current descriptor
                        DmaOut(ringAddr | 2, rxMd[1]);

                        // Advance ring
                        rxRingPos = nextRingPos;
                        ringAddr = nextRingAddr;
                        rxMd[1] = nextRmd1;
                    }
                    else
                    {
                        // Overflow error - no more buffers
                        rxMd[1] |= (ushort)(RMD1Flags.ERR | RMD1Flags.BUFF);
                        break;
                    }
                }
            }

            // CRC verification disabled — emulated network backends typically don't include
            // valid Ethernet FCS. TME also does not verify CRC on receive. Packets are
            // accepted as-is; CRC errors would be flagged but the frame is still delivered.

            // Flag end of packet
            if (offset == length)
                rxMd[1] |= (ushort)RMD1Flags.ENP;

            RxAccepted++; // passed the filter AND was DMA'd into a host buffer
            return offset;
        }

        // ── RX disposition counters (diagnostics for `net stat`) ──
        // Together they explain what happens to inbound frames once they reach the LANCE:
        //   RxAccepted    - passed the address filter and were DMA'd into a host buffer
        //   RxFiltered    - dst MAC was not ours / not a listened broadcast-multicast (dropped)
        //   RxMissed      - passed the filter but the guest had given the LANCE no RX buffer (OWN=0)
        //   RxDroppedRxOff- arrived while the receiver was off (RXON=0)
        /// <summary>Frames accepted (filter passed + DMA'd into a host buffer) since power-on.</summary>
        public long RxAccepted { get; private set; }
        /// <summary>Frames dropped by the address filter (not addressed to this station) since power-on.</summary>
        public long RxFiltered { get; private set; }
        /// <summary>Frames dropped for lack of a host RX buffer (descriptor OWN=0) since power-on.</summary>
        public long RxMissed { get; private set; }
        /// <summary>Frames arriving while the receiver was disabled (RXON=0) since power-on.</summary>
        public long RxDroppedRxOff { get; private set; }

        /// <summary>
        /// Complete receive operation - update descriptor and generate interrupt
        /// </summary>
        public void ReceiveComplete(int result)
        {
            if (DmaOut == null)
                return;

            Logger.Log($"LANCE RX complete: result={result} ring[{rxRingPos}] rmd1=0x{rxMd[1]:X4}", Logger.LogLevel.Device);

            if (result == -2)
            {
                csr[0] |= (ushort)(CSR0Flags.RINT | CSR0Flags.INTR);
                CheckInterrupts();
                return;
            }

            if (result <= 0)
                return;

            // Update the final descriptor
            uint ringAddr = (rxRingBase + ((uint)rxRingPos << 3)) & 0xFFFFF8;
            DmaOut(ringAddr | 2, rxMd[1]);

            // Write message byte count to RMD3 (if no error).
            // Add 4 to include FCS in the count — the real Am7990 includes the 4-byte
            // CRC/FCS in MCNT, but pcap/network backends deliver frames with FCS stripped.
            // SunOS if_le.c leread() does: size = rmd->lmd_mcnt - 4; to remove it.
            if ((rxMd[1] & (ushort)RMD1Flags.ERR) == 0)
                DmaOut(ringAddr | 6, (ushort)((result + 4) & (ushort)RMD3Flags.MCNT));
            else
                DmaOut(ringAddr | 6, 0);

            // Advance ring
            rxRingPos = (byte)((rxRingPos + 1) & rxRingMask);

            // Generate receive interrupt
            csr[0] |= (ushort)(CSR0Flags.RINT | CSR0Flags.INTR);
            CheckInterrupts();
        }

        /// <summary>
        /// Address filter - check if packet should be accepted
        /// </summary>
        private bool AddressFilter(byte[] buffer)
        {
            // Promiscuous mode accepts all
            if ((mode & ModeFlags.PROM) != 0)
                return true;

            // Check if multicast/broadcast (bit 0 of first byte set)
            if ((buffer[0] & 1) != 0)
            {
                // Broadcast check (FF:FF:FF:FF:FF:FF)
                if (buffer[0] == 0xFF && buffer[1] == 0xFF && buffer[2] == 0xFF &&
                    buffer[3] == 0xFF && buffer[4] == 0xFF && buffer[5] == 0xFF)
                    return true;

                // Multicast: CRC32 of destination, top 6 bits index into 64-bit LADRF
                uint crc = Crc32.Calculate(buffer, 0, 6);
                int filterBit = (int)(crc >> 26); // bits 31:26 → 0-63
                if (((logicalAddressFilter >> filterBit) & 1) != 0)
                    return true;
            }
            else
            {
                // Unicast: match physical address
                if (buffer[0] == physicalAddress[0] && buffer[1] == physicalAddress[1] &&
                    buffer[2] == physicalAddress[2] && buffer[3] == physicalAddress[3] &&
                    buffer[4] == physicalAddress[4] && buffer[5] == physicalAddress[5])
                    return true;
            }

            return false;
        }

        #endregion

        private void SetReceiveInterrupt()
        {
            csr[0] |= (ushort)CSR0Flags.RINT;
            CheckInterrupts();
        }

        private void SetTransmitInterrupt()
        {
            csr[0] |= (ushort)CSR0Flags.TINT;
            CheckInterrupts();
        }

        private void SetMemoryError()
        {
            csr[0] |= (ushort)CSR0Flags.MERR;
            CheckInterrupts();
        }

        private void CheckInterrupts()
        {
            CSR0Flags currentFlags = (CSR0Flags)csr[0];
            CSR3Flags maskFlags = (CSR3Flags)csr[3];

            bool shouldInterrupt = false;

            // Check if interrupts are enabled
            if ((currentFlags & CSR0Flags.INEA) != 0)
            {
                // Check each interrupt source against its mask (Am7990 masks always 0)
                if ((currentFlags & CSR0Flags.RINT) != 0 && (maskFlags & CSR3Flags.RINTM) == 0)
                    shouldInterrupt = true;
                if ((currentFlags & CSR0Flags.TINT) != 0 && (maskFlags & CSR3Flags.TINTM) == 0)
                    shouldInterrupt = true;
                if ((currentFlags & CSR0Flags.IDON) != 0 && (maskFlags & CSR3Flags.IDONM) == 0)
                    shouldInterrupt = true;
                if ((currentFlags & CSR0Flags.MERR) != 0 && (maskFlags & CSR3Flags.MERRM) == 0)
                    shouldInterrupt = true;
                if ((currentFlags & CSR0Flags.BABL) != 0 && (maskFlags & CSR3Flags.BABLM) == 0)
                    shouldInterrupt = true;
                if ((currentFlags & CSR0Flags.CERR) != 0 && (maskFlags & CSR3Flags.CERRM) == 0)
                    shouldInterrupt = true;
                if ((currentFlags & CSR0Flags.MISS) != 0 && (maskFlags & CSR3Flags.MISSM) == 0)
                    shouldInterrupt = true;
            }

            if (shouldInterrupt)
            {
                csr[0] |= (ushort)CSR0Flags.INTR;
                Logger.Log("LANCE Interrupt Generated", Logger.LogLevel.Device);
            }
            else
            {
                csr[0] &= unchecked((ushort)~(ushort)CSR0Flags.INTR);
            }

            // Notify on state transitions — the wrapper needs both assert AND deassert
            // to properly drive the interrupt line. Without deassert notification,
            // IPL 3 stays high after SunOS clears TINT/RINT via W1C,
            // causing "iobus level 3 interrupt not serviced".
            if (shouldInterrupt != _irqAsserted)
            {
                _irqAsserted = shouldInterrupt;
                OnLANCEIRQ?.Invoke();
            }
        }

        // Public methods for testing and simulation
        public void SimulatePacketReceived()
        {
            if (receiverEnabled)
            {
                Logger.Log("LANCE Simulated packet received", Logger.LogLevel.Device);
                SetReceiveInterrupt();
            }
        }

        public void SimulateMemoryError()
        {
            Logger.Log("LANCE Simulated memory error", Logger.LogLevel.Device);
            SetMemoryError();
        }

        // For PLANC network test integration
        public void ProcessNetworkTest(int testMode)
        {
            Logger.Log($"LANCE Processing network test mode {testMode}", Logger.LogLevel.Device);

            switch (testMode)
            {
                case 1: // Basic loopback test
                    ExecuteLoopbackTest();
                    break;
                case 5: // Receive path validation
                    ExecuteReceiveTest();
                    break;
                case 6: // Transmit path validation  
                    ExecuteTransmitTest();
                    break;
                case 7: // Full duplex test
                    ExecuteFullDuplexTest();
                    break;
            }
        }

        private void ExecuteLoopbackTest()
        {
            // Simulate basic loopback
            SetTransmitInterrupt();
            SetReceiveInterrupt();
        }

        private void ExecuteReceiveTest()
        {
            // Simulate receive path test
            SimulatePacketReceived();
        }

        private void ExecuteTransmitTest()
        {
            // Simulate transmit path test
            ExecuteTransmitDemand();
        }

        private void ExecuteFullDuplexTest()
        {
            // Simulate full duplex operation
            ExecuteTransmitDemand();
            SimulatePacketReceived();
        }

        /// <summary>
        /// Enqueue a packet for RX processing on the emulator thread.
        /// Called from the pcap capture thread — must be thread-safe.
        /// The actual ReceivePacket/ReceiveComplete runs in Clock().
        /// </summary>
        public void EnqueueReceivedPacket(byte[] data, int length)
        {
            lock (_rxQueueLock)
            {
                if (_rxQueueCount >= _rxQueue.Length)
                {
                    Logger.Log("LANCE RX queue full, dropping packet", Logger.LogLevel.Device);
                    return;
                }
                byte[] copy = new byte[length];
                Array.Copy(data, 0, copy, 0, length);
                _rxQueue[_rxQueueHead] = copy;
                _rxQueueLengths[_rxQueueHead] = length;
                _rxQueueHead = (_rxQueueHead + 1) & (_rxQueue.Length - 1);
                _rxQueueCount++;
            }
            // Debug/decode hook: raw inbound frame (fired outside the lock).
            OnPacketReceive?.Invoke(data, length);
        }

        public override void Clock(InterruptInfo ii)
        {
            // Process queued RX packets from pcap (thread-safe dequeue)
            while (true)
            {
                byte[]? pkt;
                int pktLen;
                lock (_rxQueueLock)
                {
                    if (_rxQueueCount == 0)
                        break;
                    pkt = _rxQueue[_rxQueueTail];
                    pktLen = _rxQueueLengths[_rxQueueTail];
                    _rxQueue[_rxQueueTail] = null;
                    _rxQueueTail = (_rxQueueTail + 1) & (_rxQueue.Length - 1);
                    _rxQueueCount--;
                }
                if (pkt != null)
                {
                    int result = ReceivePacket(pkt, pktLen);
                    if (result != 0)
                        ReceiveComplete(result);
                }
            }

            // Poll TX ring only when explicitly requested (TDMD or STRT)
            if (_txPollPending && transmitterEnabled && (csr[0] & (ushort)CSR0Flags.TXON) != 0)
            {
                _txPollPending = false;
                TransmitPoll();
            }
        }

        internal void ClearInterrupt()
        {
            csr[0] = (ushort)(csr[0] & (ushort)~CSR0Flags.INTR);
        }

        #region DMA Buffer Operations

        /// <summary>
        /// Read bytes from memory via DMA (word-based with byte-swap support)
        /// </summary>
        private void DmaReadBuffer(uint address, byte[] buffer, int offset, int length)
        {
            if (DmaIn == null) return;

            bool byteSwap = (csr[3] & (ushort)CSR3Flags.BSWP) != 0;
            int pos = offset;
            uint addr = address;

            // Handle odd address start
            if ((addr & 1) != 0)
            {
                ushort word = DmaIn(addr & ~1u);
                buffer[pos++] = byteSwap ? (byte)(word & 0xFF) : (byte)(word >> 8);
                addr++;
                length--;
            }

            // Word loop
            while (length > 1)
            {
                ushort word = DmaIn(addr);
                if (byteSwap)
                {
                    buffer[pos++] = (byte)(word >> 8);
                    buffer[pos++] = (byte)(word & 0xFF);
                }
                else
                {
                    buffer[pos++] = (byte)(word & 0xFF);
                    buffer[pos++] = (byte)(word >> 8);
                }
                addr += 2;
                length -= 2;
            }

            // Trailing byte
            if (length > 0)
            {
                ushort word = DmaIn(addr);
                buffer[pos] = byteSwap ? (byte)(word >> 8) : (byte)(word & 0xFF);
            }
        }

        /// <summary>
        /// Write bytes to memory via DMA (word-based with byte-swap support)
        /// </summary>
        private void DmaWriteBuffer(uint address, byte[] buffer, int offset, int length)
        {
            if (DmaOut == null) return;

            bool byteSwap = (csr[3] & (ushort)CSR3Flags.BSWP) != 0;
            int pos = offset;
            uint addr = address;

            // Handle odd address start
            if ((addr & 1) != 0)
            {
                ushort word = byteSwap ? buffer[pos] : (ushort)(buffer[pos] << 8);
                DmaOut(addr & ~1u, word);
                pos++;
                addr++;
                length--;
            }

            // Word loop
            while (length > 1)
            {
                ushort word;
                if (byteSwap)
                    word = (ushort)((buffer[pos] << 8) | buffer[pos + 1]);
                else
                    word = (ushort)(buffer[pos] | (buffer[pos + 1] << 8));
                DmaOut(addr, word);
                pos += 2;
                addr += 2;
                length -= 2;
            }

            // Trailing byte
            if (length > 0)
            {
                ushort word = byteSwap ? (ushort)(buffer[pos] << 8) : buffer[pos];
                DmaOut(addr, word);
            }
        }

        /// <summary>
        /// Get buffer length from TMD2/RMD2 (2's complement encoding)
        /// </summary>
        private static int GetBufferLength(ushort data)
        {
            if (data == 0xF000) return 4096;
            return -((short)(0xF000 | data));
        }

        #endregion

        #region CRC32 Calculation

        private static class Crc32
        {
            private static readonly uint[] Table = BuildTable();

            private static uint[] BuildTable()
            {
                uint[] table = new uint[256];
                for (uint i = 0; i < 256; i++)
                {
                    uint crc = i;
                    for (int j = 0; j < 8; j++)
                        crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xEDB88320u : 0);
                    table[i] = crc;
                }
                return table;
            }

            public static uint Calculate(byte[] data, int offset, int length)
            {
                uint crc = 0xFFFFFFFF;
                for (int i = 0; i < length; i++)
                    crc = Table[(crc ^ data[offset + i]) & 0xFF] ^ (crc >> 8);
                return ~crc;
            }
        }

        // FCS residue constant for CRC verification
        private const uint FCS_RESIDUE = 0xDEBB20E3;

        #endregion
    }
}
