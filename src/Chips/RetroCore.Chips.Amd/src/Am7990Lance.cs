//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Written from AMD's own books; the quotations in the comments are from the first:
//   Am7990 LANCE Technical Manual (AMD, 1986), sections 1.8.4 to 1.9.4
//   Am79C90 CMOS Local Area Network Controller for Ethernet, data sheet 17881B (the later C-LANCE)
//

using System;
using System.Buffers.Binary;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Network;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;
using RetroCore.Common;

namespace RetroCore.Chips.Amd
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
     * CSR3 has no other bits, neither on the Am7990 nor on the later Am79C90 (C-LANCE).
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
     *  OWN=0: Host owns the descriptor, LANCE waits for it
     *
     *  Ring sizes: 1, 2, 4, 8, 16, 32, 64, or 128 entries
     *  Configured in RDRA/TDRA fields (RLEN/TLEN)
     *
     */

    /// <summary>
    /// AMD Am7990 LANCE — Local Area Network Controller for Ethernet.
    /// </summary>
    /// <remarks>
    /// 24-bit DMA Ethernet controller with two ring-buffer queues (TX, RX),
    /// initialization block driven setup, 64-bit multicast filter, loopback
    /// modes and write-one-to-clear CSR0 interrupt bits. Used on the Sun-3 /
    /// Sun-4 onboard Ethernet and on the ND Ethernet II Controller (ND-12.055.1).
    /// <para><b>Registers</b></para>
    /// The chip has two 16-bit registers in its address window:
    ///  - <c>0x00</c>: RDP, the Register Data Port.
    ///  - <c>0x02</c>: RAP, the Register Address Port.
    /// <para><b>Memory</b></para>
    ///
    /// Host memory is accessed via the <see cref="DmaIn"/> /
    /// <see cref="DmaOut"/> word-callbacks supplied by the machine; the chip
    /// itself does not hold a bus reference. The drawings at the top of this file
    /// show the full register and descriptor layout.
    /// </remarks>
    // NOTE on chip browser metadata (retrocore-chip-cli-decoration):
    //   The LANCE uses INDIRECT access (RAP at offset 2 selects CSR0..3, RDP at
    //   offset 0 reads/writes the selected CSR). It is decorated with
    //   [ChipIndirectRegisterMap] + IIndirectRegisterFile. The four CSRs are
    //   16-bit, so RegisterWidthBytes = 2 and the chip implements the 16-bit
    //   PeekIndirectRegister16; the Cli `chip.ireg <name> CSR0` reads + bit-
    //   decodes the full word side-effect free (CSR reads are not read-to-clear).
    [Chip(10_000_000,
        Name = "Am7990",
        Description = "Local Area Network Controller for Ethernet (LANCE)",
        Manufacturer = "Advanced Micro Devices",
        PartNumber = "Am7990",
        Year = 1982)]
    [ChipIndirectRegisterMap(typeof(CSRAddress), ChannelCount = 1, RegisterWidthBytes = 2)]
    public class Am7990Lance : ChipBase, IMemoryDevice, IIndirectRegisterFile, IWakeableDevice
    {
        #region Fields

        private readonly uint _length;
        private readonly Am7990CableQueue _cable = new Am7990CableQueue();
        private readonly Am7990DescriptorRing _receiveRing = new Am7990DescriptorRing();
        private readonly uint _startAddress;

        // PADR of the initialization block: the station address, first byte on the cable first.
        private readonly byte[] _stationAddress = new byte[StationAddressBytes];
        private readonly Am7990DescriptorRing _transmitRing = new Am7990DescriptorRing();

        // READY did not come (ReadyTimedOut): no more DMA until the chip is stopped.
        private bool _busTimedOut;

        // Clocks until the frame taken last and the space after it have passed on the cable. The next one waits for it;
        // without that a burst from the host came within one clock and ran over the guest's receive ring.
        private long _cableBusyClocks;

        // Clocks left until the chip looks at the transmit ring by itself.
        private long _clocksToTransmitPoll = TransmitPollClocks;

        private Am7990Csr0Bits _csr0;
        private ushort _csr1;
        private ushort _csr2;
        private Am7990Csr3Bits _csr3;

        // The byte written to the even address waits here for the one at the odd address; 0 when none came.
        private byte _evenByteOfRap;
        private byte _evenByteOfRdp;

        // The scheduler's wake for the host network's thread, called when a frame is queued. Null when the chip is
        // clocked by something that gives none.
        private DeviceWake? _hostWake;

        // What the board was last told about the interrupt pin.
        private bool _interruptLine;

        // LADRF of the initialization block; word 0 holds bits 15 to 0.
        private ulong _logicalAddressFilter;

        private ushort _memoryType;
        private Am7990ModeBits _mode;

        // The packet being sent. Holds what most packets need; a longer one makes it grow.
        private byte[] _packet = new byte[4096];

        // INIT has read the whole initialization block since the last stop. Only then does STRT turn anything on.
        private bool _parametersLoaded;

        // RAP: which of the four registers RDP shows.
        private int _selectedCsr;

        // The scheduler's wake: the chip sleeps while it is stopped, and between transmit polls (ClocksUntilWork).
        private DeviceWake? _wake;

        /// <summary>
        /// Byte-read callback. Not used by the chip; kept for the ND Ethernet II / PLANC bridge.
        /// </summary>
        public ReadMemoryDelegate? ReadMemory;

        /// <summary>
        /// Byte-write callback. See <see cref="ReadMemory"/>.
        /// </summary>
        public WriteMemoryDelegate? WriteMemory;

        #endregion

        #region Constants

        // The four errors ERR stands for (manual, CSR0 bit 15).
        private const Am7990Csr0Bits ErrorBits = Am7990Csr0Bits.BABL | Am7990Csr0Bits.CERR | Am7990Csr0Bits.MISS | Am7990Csr0Bits.MERR;

        // The six causes INTR stands for (manual, CSR0 bit 7). CERR is an error that asks for no interrupt.
        private const Am7990Csr0Bits InterruptBits = Am7990Csr0Bits.BABL | Am7990Csr0Bits.MISS | Am7990Csr0Bits.MERR
            | Am7990Csr0Bits.RINT | Am7990Csr0Bits.TINT | Am7990Csr0Bits.IDON;

        // READ/CLEAR ONLY in the manual: writing 1 clears the bit, writing 0 leaves it.
        private const Am7990Csr0Bits WriteOneToClearBits = ErrorBits | InterruptBits;

        // The three bits of CSR3; the others are reserved and read as 0.
        private const Am7990Csr3Bits Csr3Bits = Am7990Csr3Bits.BCON | Am7990Csr3Bits.ACON | Am7990Csr3Bits.BSWP;

        // The chip's clock is 10 MHz and the cable carries 10 megabits per second: one bit a clock. Before each frame go
        // 8 bytes of preamble and start delimiter, and 9.6 us lie between two frames (data sheet 17881B, "Interframe
        // Spacing").
        private const int PreambleBytes = 8;
        private const int InterframeClocks = 96;

        // "The polling occurs every 1.6ms" (manual, Transmit Ring Buffer Management), at 10 MHz.
        private const int TransmitPollClocks = 16_000;

        // A burst is 8 transfers on one bus request (manual, section 1.8.6).
        private const int TransfersInABurst = 8;

        // The longest packet with its check bytes. BABL comes with byte 1519.
        private const int LongestPacket = 1518;

        // Destination, source and type: what every frame begins with.
        private const int HeaderBytes = 14;
        private const int StationAddressBytes = 6;
        private const int InitializationWords = 12;
        private const int CsrCount = 4;

        // The registers' place in the window, and the distance of the second picture of them on the ND card (EF01xx).
        private const uint RdpOffset = 0;
        private const uint RapOffset = 2;
        private const uint MirrorOffset = 0x100;

        // The words of a descriptor, in bytes from its start: RMD0 to RMD3 and TMD0 to TMD3.
        private const uint BufferAddressWord = 0;
        private const uint StatusWord = 2;
        private const uint ByteCountWord = 4;
        private const uint ResultWord = 6;

        #endregion

        #region Delegates

        /// <summary>
        /// The chip takes the bus (HOLD asserted and HLDA answered): the start of one bus mastership.
        /// </summary>
        public delegate void DmaHoldBeginCallback();

        /// <summary>
        /// The chip lets the bus go (HOLD released): the end of one bus mastership.
        /// </summary>
        public delegate void DmaHoldEndCallback();

        /// <summary>
        /// Reads one word of the host's memory for the chip.
        /// </summary>
        /// <param name="address">
        /// The 24-bit address; always even.
        /// </param>
        /// <returns>
        /// The 16 bits as they appear on DAL15 to DAL0.
        /// </returns>
        public delegate ushort DmaReadCallback(uint address);

        /// <summary>
        /// Writes one word to the host's memory for the chip.
        /// </summary>
        /// <param name="address">
        /// The 24-bit address; always even.
        /// </param>
        /// <param name="data">
        /// The 16 bits as they appear on DAL15 to DAL0.
        /// </param>
        public delegate void DmaWriteCallback(uint address, ushort data);

        /// <summary>
        /// The interrupt line went up or down. <see cref="IsInterruptActive"/> tells which.
        /// </summary>
        public delegate void LANCEInterrupt();

        /// <summary>
        /// Takes a frame a host network hands to <see cref="EnqueueReceivedPacket"/>, as the network delivered it (no
        /// check sequence), before the address filter.
        /// </summary>
        /// <param name="data">
        /// The frame bytes.
        /// </param>
        /// <param name="length">
        /// Number of valid bytes in <paramref name="data"/>.
        /// </param>
        public delegate void PacketReceiveDelegate(byte[] data, int length);

        /// <summary>
        /// Takes a frame the chip puts on the cable. The buffer belongs to the chip: copy what is to be kept.
        /// </summary>
        /// <param name="data">
        /// The frame bytes, with the check sequence when <see cref="TransmitEventIncludesFcs"/> is set.
        /// </param>
        /// <param name="length">
        /// Number of valid bytes in <paramref name="data"/>.
        /// </param>
        public delegate void PacketTransmitDelegate(byte[] data, int length);

        /// <summary>
        /// Called when the station address changes: the guest's initialization block loaded a different PADR, or a reset
        /// cleared it. Both arguments are fresh 6-byte copies; all zeros means "no address". Raised on the thread that
        /// runs the chip.
        /// </summary>
        /// <param name="oldAddress">
        /// The address the card had before.
        /// </param>
        /// <param name="newAddress">
        /// The address it has now.
        /// </param>
        public delegate void PhysicalAddressChangedDelegate(byte[] oldAddress, byte[] newAddress);

        /// <summary>
        /// Reads one byte of the host's memory, for the PLANC integration path. Not used by the chip itself.
        /// </summary>
        /// <param name="address">
        /// The byte address.
        /// </param>
        /// <returns>
        /// The byte there.
        /// </returns>
        public delegate byte ReadMemoryDelegate(uint address);

        /// <summary>
        /// Writes one byte to the host's memory; see <see cref="ReadMemoryDelegate"/>.
        /// </summary>
        /// <param name="address">
        /// The byte address.
        /// </param>
        /// <param name="value">
        /// The byte to write.
        /// </param>
        public delegate void WriteMemoryDelegate(uint address, byte value);

        #endregion

        #region Events

        /// <summary>
        /// Raised each time the interrupt line goes up and each time it goes down.
        /// </summary>
        public event LANCEInterrupt? OnLANCEIRQ;

        /// <summary>
        /// Raised when a frame is queued for reception, for tools that decode the traffic. Nothing depends on it.
        /// </summary>
        public event PacketReceiveDelegate? OnPacketReceive;

        /// <summary>
        /// Raised when the chip puts a frame on the cable. A loopback packet does not raise it.
        /// </summary>
        public event PacketTransmitDelegate? OnPacketTransmit;

        /// <summary>
        /// Raised when the station address changes (see <see cref="PhysicalAddressChangedDelegate"/>). A network bridge
        /// uses it to tell its backend which unicast frames belong to this card before the card has sent anything.
        /// </summary>
        public event PhysicalAddressChangedDelegate? OnPhysicalAddressChanged;

        #endregion

        /// <summary>
        /// Creates an Am7990 LANCE, stopped.
        /// </summary>
        /// <param name="startAddress">
        /// The bus address of the first register, for example <c>0xEF00A0</c> on the ND Ethernet II Controller.
        /// </param>
        /// <param name="length">
        /// The length of the register window in bytes. The chip has 4; a larger window is for a board that shows the
        /// registers twice, as the ND card does with EF00xx and EF01xx.
        /// </param>
        /// <param name="name">
        /// The name tools show (<see cref="ChipBase.Name"/>).
        /// </param>
        public Am7990Lance(uint startAddress = 0, uint length = 4, string name = "LANCE")
        {
            Name = name;
            _startAddress = startAddress;
            _length = length;
            ResetChip();
        }

        #region Properties

        /// <summary>
        /// Called when the chip becomes bus master, before its first DMA access of a hold. A host with a bus that cares
        /// where each hold starts and ends connects it; the others leave it null.
        /// </summary>
        /// <remarks>
        /// Manual, section 1.8.6: the initialization block and the descriptor rings are read and written as single word
        /// transfers, and each takes the bus on its own. A packet buffer moves in bursts of 8 word transfers per bus
        /// request, fewer when fewer than 8 words are left.
        /// </remarks>
        public DmaHoldBeginCallback? DmaHoldBegin { get; set; }

        /// <summary>
        /// Called when the chip lets the bus go, after the last DMA access of a hold.
        /// </summary>
        public DmaHoldEndCallback? DmaHoldEnd { get; set; }

        /// <summary>
        /// The host's memory as the chip reads it: initialization block, descriptor rings and packet buffers. While it is
        /// null no memory answers, and the first access ends in a memory error.
        /// </summary>
        public DmaReadCallback? DmaIn { get; set; }

        /// <summary>
        /// The host's memory as the chip writes it: descriptor rings and packet buffers. See <see cref="DmaIn"/>.
        /// </summary>
        public DmaWriteCallback? DmaOut { get; set; }

        /// <inheritdoc/>
        public uint EndAddress => _startAddress + _length - 1;

        /// <summary>
        /// Gets a value indicating whether the chip pulls its interrupt pin: INTR and INEA are both set.
        /// </summary>
        /// <remarks>
        /// Used by the ETHSTAT register of the ND card to report the state of the LAN interrupt.
        /// </remarks>
        public bool IsInterruptActive =>
            (_csr0 & (Am7990Csr0Bits.INTR | Am7990Csr0Bits.INEA)) == (Am7990Csr0Bits.INTR | Am7990Csr0Bits.INEA);

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// Gets the number of frames since power-on that passed the address filter and went to a buffer of the host.
        /// </summary>
        /// <remarks>
        /// The four counters together tell what became of each frame that reached the chip: this one,
        /// <see cref="RxFiltered"/>, <see cref="RxMissed"/> and <see cref="RxDroppedRxOff"/>.
        /// </remarks>
        public long RxAccepted { get; private set; }

        /// <summary>
        /// Gets the number of frames since power-on that came while the receiver was off.
        /// </summary>
        public long RxDroppedRxOff { get; private set; }

        /// <summary>
        /// Gets the number of frames since power-on that were for another station.
        /// </summary>
        public long RxFiltered { get; private set; }

        /// <summary>
        /// Gets the number of frames since power-on that were lost because the host had given the chip no buffer.
        /// </summary>
        public long RxMissed { get; private set; }

        /// <inheritdoc/>
        public uint Size => _length;

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <summary>
        /// Swap the byte lanes of the 16-bit RDP/RAP register ports.
        /// Default false: even address = low byte, odd = high byte (little-endian assembly).
        /// Set true when a BIG-ENDIAN host CPU (e.g. the ND Ethernet-II card's MC68000)
        /// drives the LANCE: the 68000 MOVE.W writes the high byte to the even address, so
        /// without swapping every register word arrives byte-swapped (INIT 0x0001 -> 0x0100,
        /// STOP 0x0004 -> 0x0400) and the chip never initializes, as the init loop of the
        /// ENNS0 firmware shows. Sun/SPARC callers keep the default.
        /// </summary>
        public bool SwapByteLanes { get; set; } = false;

        /// <summary>
        /// Whether <see cref="OnPacketTransmit"/> hands over the frame with the 4-byte FCS the
        /// chip appended. Default true: the frame as it goes on the wire, which is what the
        /// Sun machines' wiring takes today. Set false and the event carries the frame without
        /// the appended FCS, the form software Ethernet backends carry (pcap, tap, UDP, TCP,
        /// the in-process bridge); the ND Ethernet II card sets it so.
        /// </summary>
        /// <remarks>
        /// The FCS is a physical-layer artifact: real hardware puts it on the wire and the
        /// receiving LANCE counts it in MCNT, but software Ethernet backends universally carry
        /// FCS-LESS frames, and <see cref="EnqueueReceivedPacket"/> appends an FCS to every frame
        /// a backend delivers. If the backend were ALSO handed the sender's FCS, the receiver
        /// would count it twice (MCNT is 4 too high). That breaks the ND ENCOS firmware's 802.3
        /// length-consistency check (RCVCOMPLETE gate2 @0x5D18: received-data-length must equal
        /// the 802.3 length field), so every unicast COSMOS frame is silently discarded and
        /// connect-to fails with "Remote system not available". Internal loopback keeps the
        /// full frame (with FCS) either way.
        /// </remarks>
        public bool TransmitEventIncludesFcs { get; set; } = true;

        /// <summary>
        /// Whether a text for the chip log would be read by anybody. Asked before a text is built:
        /// <see cref="Logger.Log"/> looks at the level only after its text is made.
        /// </summary>
        private static bool LogOn => Logger.IsLogEnabled(Logger.LogLevel.Device);

        #endregion

        #region ChipBase and IWakeableDevice

        /// <inheritdoc/>
        public void AttachHostWake(DeviceWake hostWake) => _hostWake = hostWake;

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <summary>
        /// The chip clocks the call stands for, more than one after a sleep.
        /// </summary>
        /// <param name="tick">
        /// The scheduler's tick; <see cref="SchedulerTick.Clocks"/> is the number of chip clocks.
        /// </param>
        public override void Clock(in SchedulerTick tick) => RunClocks(tick.Clocks);

        /// <summary>
        /// The chip clocks before the next one with work.
        /// </summary>
        /// <remarks>
        /// The receiver works only when the host network has queued a frame, and queueing one wakes the chip
        /// (<see cref="AttachHostWake"/>). Without that call the chip stays on its clock while the receiver is on. With
        /// the transmitter on, nothing happens before the next look at the transmit ring. A stopped chip has no work
        /// until the CPU writes to it. A frame queued while the receiver is off is dropped on the next call, as it is on
        /// the next clock.
        /// </remarks>
        /// <returns>
        /// 0 when the next clock has work, or the receiver is on and no host wake is attached; the clocks to the next
        /// frame of the host or the next transmit poll while one of them is to come; otherwise
        /// <see cref="IWakeableDevice.NoWorkUntilWoken"/>.
        /// </returns>
        public long ClocksUntilWork()
        {
            if (_hostWake == null && (_csr0 & Am7990Csr0Bits.RXON) != 0)
            {
                return 0;
            }
            long clocks = IWakeableDevice.NoWorkUntilWoken;
            if ((_csr0 & Am7990Csr0Bits.TXON) != 0)
            {
                clocks = Math.Max(0, _clocksToTransmitPoll - 1);
            }
            if (!_cable.IsEmpty)
            {
                clocks = Math.Min(clocks, Math.Max(0, _cableBusyClocks - 1));
            }
            return clocks;
        }

        /// <summary>
        /// The RESET pin: the chip is stopped, and every flag and parameter is gone.
        /// </summary>
        public override void Reset()
        {
            _wake?.Invoke();
            ResetChip();
        }

        /// <summary>
        /// One chip clock: takes a frame of the host network from the cable, and looks at the transmit ring when it is
        /// time for it.
        /// </summary>
        public override void Tick() => RunClocks(1);

        #endregion

        #region IMemoryDevice

        /// <summary>
        /// Tells whether an address falls within the chip's register window (<see cref="StartAddress"/> to
        /// <see cref="EndAddress"/>).
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// <c>true</c> when it does.
        /// </returns>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= EndAddress;

        /// <summary>
        /// Reads a byte for a debugger. A look does not wake the sleeping chip, so it shows the registers
        /// as the last clock left them.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// The byte <see cref="ReadByte"/> would return.
        /// </returns>
        public override byte PeekByte(uint address) => ReadPort(address);

        /// <summary>
        /// Bus-facing read; forwards to <see cref="Read(uint)"/>.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// The byte there.
        /// </returns>
        public byte ReadByte(uint address) => Read(address);

        /// <summary>
        /// Bus-facing write; forwards to <see cref="Write(uint, byte)"/>.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <param name="value">
        /// The byte to write.
        /// </param>
        public void WriteByte(uint address, byte value) => Write(address, value);

        #endregion

        #region IIndirectRegisterFile

        /// <summary>
        /// Byte view of <see cref="PeekIndirectRegister16"/> (low byte). The CSRs are 16-bit; tooling that honours
        /// <see cref="ChipIndirectRegisterMapAttribute.RegisterWidthBytes"/> = 2 calls the 16-bit variant instead.
        /// </summary>
        /// <param name="channel">
        /// Must be 0: the chip has one set of registers.
        /// </param>
        /// <param name="registerIndex">
        /// CSR number 0 to 3.
        /// </param>
        /// <returns>
        /// The low byte of the CSR.
        /// </returns>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister16(channel, registerIndex);

        /// <summary>
        /// Shows a CSR as a whole word and changes nothing; the Cli command <c>chip.ireg</c> uses it
        /// (<see cref="IIndirectRegisterFile"/>).
        /// </summary>
        /// <param name="channel">
        /// Must be 0: the chip has one set of registers.
        /// </param>
        /// <param name="registerIndex">
        /// CSR number 0 to 3 (see <see cref="CSRAddress"/>).
        /// </param>
        /// <returns>
        /// The value, or 0 when there is no such register.
        /// </returns>
        public ushort PeekIndirectRegister16(int channel, int registerIndex)
        {
            return channel == 0 && registerIndex >= 0 && registerIndex < CsrCount ? ReadCsr(registerIndex) : (ushort)0;
        }

        #endregion

        #region Registers as the bus sees them

        /// <summary>
        /// Reads one byte of RDP or RAP.
        /// </summary>
        /// <param name="address">
        /// The full bus address; the chip takes its own start address off. A second picture of the registers 0x100 higher
        /// answers the same (EF01xx and EF00xx on the ND card).
        /// </param>
        /// <returns>
        /// That byte of the 16-bit port.
        /// </returns>
        public byte Read(uint address)
        {
            _wake?.Invoke();
            return ReadPort(address);
        }

        /// <summary>
        /// Writes one byte of RDP or RAP. The byte at the even address is kept, and the one at the odd address completes
        /// the word and carries the write out.
        /// </summary>
        /// <param name="address">
        /// The full bus address; the chip takes its own start address off.
        /// </param>
        /// <param name="value">
        /// The byte to write.
        /// </param>
        public void Write(uint address, byte value)
        {
            _wake?.Invoke();
            bool isOddAddress = (address & 1) != 0;
            switch (PortOffset(address))
            {
                case RdpOffset:
                    if (isOddAddress)
                    {
                        ushort data = JoinBytes(_evenByteOfRdp, value);
                        _evenByteOfRdp = 0;
                        WriteCsr(data);
                        if (LogOn)
                        {
                            Logger.Log($"LANCE RDP Write CSR{_selectedCsr} = 0x{data:X4}", Logger.LogLevel.Device);
                        }
                    }
                    else
                    {
                        _evenByteOfRdp = value;
                    }
                    break;

                case RapOffset:
                    if (isOddAddress)
                    {
                        // Bits 15 to 2 of RAP are reserved and read as 0.
                        _selectedCsr = JoinBytes(_evenByteOfRap, value) & (CsrCount - 1);
                        _evenByteOfRap = 0;
                        if (LogOn)
                        {
                            Logger.Log($"LANCE RAP Write = 0x{_selectedCsr:X4}", Logger.LogLevel.Device);
                        }
                    }
                    else
                    {
                        _evenByteOfRap = value;
                    }
                    break;

                default:
                    if (LogOn)
                    {
                        Logger.Log($"LANCE Write to unknown register 0x{address - _startAddress:X2}", Logger.LogLevel.Device);
                    }
                    break;
            }
        }

        #endregion

        #region Host network and board

        /// <summary>
        /// Copies the station address the guest loaded (the initialization block's PADR). Used by the machine's Ethernet
        /// manager to tell a backend that filters by card address which unicast frames are this card's before the card
        /// has sent anything.
        /// </summary>
        /// <param name="address">
        /// Receives the 6-byte address: all zeros until the guest has loaded one.
        /// </param>
        /// <returns>
        /// <c>true</c> when the address is not all zeros.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="address"/> is shorter than 6 bytes.
        /// </exception>
        public bool CopyPhysicalAddress(Span<byte> address)
        {
            if (address.Length < StationAddressBytes)
            {
                throw new ArgumentException("A station address is 6 bytes.", nameof(address));
            }
            _stationAddress.CopyTo(address);
            return address.Slice(0, StationAddressBytes).ContainsAnyExcept((byte)0);
        }

        /// <summary>
        /// Puts a frame of the host network on the cable in front of the chip. May be called from any thread; the chip
        /// takes the frame on its own clock.
        /// </summary>
        /// <remarks>
        /// Host networks hand over a frame without its FCS. The frame on the wire carries one, and the chip stores it in
        /// the receive buffer and counts it in MCNT, so the FCS is computed and appended here.
        /// </remarks>
        /// <param name="data">
        /// The frame as the host network delivers it, without the FCS.
        /// </param>
        /// <param name="length">
        /// Number of bytes of <paramref name="data"/> to take.
        /// </param>
        public void EnqueueReceivedPacket(byte[] data, int length)
        {
            if (!_cable.TryPut(data.AsSpan(0, length)))
            {
                Logger.Log("LANCE RX queue full, dropping packet", Logger.LogLevel.Device);
                return;
            }

            // After the frame is in: the chip, once awake, must find it.
            _hostWake?.Invoke();
            OnPacketReceive?.Invoke(data, length);
        }

        /// <summary>
        /// Returns a copy of the station address the guest loaded. Used by a network bridge to drop the card's own
        /// transmitted frames echoed back by a promiscuous capture (a LANCE in normal mode does not receive its own
        /// transmissions).
        /// </summary>
        /// <returns>
        /// A new 6-byte array; all zeros until the guest initializes the chip.
        /// </returns>
        public byte[] GetPhysicalAddress() => (byte[])_stationAddress.Clone();

        /// <summary>
        /// Called by the board from inside <see cref="DmaIn"/> or <see cref="DmaOut"/> when READY does not come for that word.
        /// </summary>
        /// <remarks>
        /// Am79C90 data sheet 17881B, page 21, MERR: set "when the C-LANCE is the Bus Master and has
        /// not received READY within 25.6 us after asserting the address"; the receiver and the
        /// transmitter go off and an interrupt comes if INEA is set. The work in progress ends there:
        /// no further word is moved until the chip is stopped and initialized again. The 25.6 us
        /// are not counted: MERR is set at once.
        /// </remarks>
        public void ReadyTimedOut()
        {
            _busTimedOut = true;
            SetMemoryError();
        }

        #endregion

        #region Transmitter

        /// <summary>
        /// Looks at the transmit ring entry in turn, and sends the packet that begins there when the host has handed one over.
        /// </summary>
        /// <remarks>
        /// Manual, Transmit Ring Buffer Management: the chip reads TMD1 until it finds both OWN and STP set. An entry
        /// with OWN and no STP belongs to no packet; it is given back and the next one is looked at.
        /// </remarks>
        public void PollTransmitRing()
        {
            // "TDMD is WRITE WITH ONE ONLY and is cleared by the microcode after it is used", also when the transmitter
            // is off and there is nothing to do.
            _csr0 &= ~Am7990Csr0Bits.TDMD;
            if ((_csr0 & Am7990Csr0Bits.TXON) == 0)
            {
                return;
            }

            _clocksToTransmitPoll = TransmitPollClocks;
            uint entry = _transmitRing.Entry;
            Am7990TransmitStatusBits status = (Am7990TransmitStatusBits)ReadWord(entry + StatusWord);
            if ((status & Am7990TransmitStatusBits.OWN) == 0)
            {
                return;
            }
            if ((status & Am7990TransmitStatusBits.STP) == 0)
            {
                Logger.Log("LANCE transmit: an entry without STP is skipped", Logger.LogLevel.Device);
                GiveBackTransmitEntry(status, 0);
                _transmitRing.Advance();
                _clocksToTransmitPoll = 1;
                return;
            }
            SendPacket(status);
        }

        #endregion

        #region Helpers for tests and the PLANC network test

        /// <summary>
        /// Runs one of the sub-modes of the PLANC network self-test.
        /// </summary>
        /// <param name="testMode">
        /// 1 = loopback, 5 = receive, 6 = transmit, 7 = both at once. Other numbers do nothing.
        /// </param>
        public void ProcessNetworkTest(int testMode)
        {
            _wake?.Invoke();
            switch (testMode)
            {
                case 1:
                    SetFlags(Am7990Csr0Bits.TINT | Am7990Csr0Bits.RINT);
                    break;

                case 5:
                    SimulatePacketReceived();
                    break;

                case 6:
                    PollTransmitRing();
                    break;

                case 7:
                    PollTransmitRing();
                    SimulatePacketReceived();
                    break;
            }
        }

        /// <summary>
        /// Sets the memory error, as when READY does not come.
        /// </summary>
        public void SimulateMemoryError() => SetMemoryError();

        /// <summary>
        /// Raises the receive interrupt as if a packet had come. Does nothing while the receiver is off.
        /// </summary>
        public void SimulatePacketReceived()
        {
            if ((_csr0 & Am7990Csr0Bits.RXON) != 0)
            {
                SetFlags(Am7990Csr0Bits.RINT);
            }
        }

        #endregion

        #region Private: clock and reset

        // The clocks a frame and the space behind it take on the cable.
        private static long ClocksOnTheCable(int frameBytes) => (8L * (PreambleBytes + frameBytes)) + InterframeClocks;

        // The body of one or more clocks. The transmit poll and the time a frame takes on the cable count clocks, and a
        // call never stands for clocks past the one on which there is work (ClocksUntilWork).
        private void RunClocks(long clocks)
        {
            if (_cableBusyClocks > 0)
            {
                _cableBusyClocks = Math.Max(0, _cableBusyClocks - clocks);
            }
            if (_cableBusyClocks == 0 && !_cable.IsEmpty)
            {
                byte[]? frame = _cable.Take();
                if (frame != null)
                {
                    _cableBusyClocks = ClocksOnTheCable(frame.Length);

                    // "The LANCE will not receive external packets in INTERNAL LOOPBACK mode."
                    if (!IsInternalLoopback())
                    {
                        ReceiveFrame(frame);
                    }
                }
            }

            if ((_csr0 & Am7990Csr0Bits.TXON) != 0)
            {
                _clocksToTransmitPoll -= clocks;
                if (_clocksToTransmitPoll <= 0)
                {
                    PollTransmitRing();
                }
            }
        }

        // What the RESET pin and the STOP bit do: "Setting STOP is the equivalent of asserting RESET".
        private void ResetChip()
        {
            _csr0 = Am7990Csr0Bits.STOP;
            _csr1 = 0;
            _csr2 = 0;
            _csr3 = 0;
            _selectedCsr = 0;
            _evenByteOfRdp = 0;
            _evenByteOfRap = 0;
            _busTimedOut = false;
            _parametersLoaded = false;
            _mode = 0;
            _logicalAddressFilter = 0;
            _receiveRing.Clear();
            _transmitRing.Clear();
            _clocksToTransmitPoll = TransmitPollClocks;

            // The board has to hear that the line dropped. When it did not, a stop while an interrupt was up left the
            // CPU with an interrupt nobody could take away.
            UpdateInterruptLine();
            SetStationAddress(stackalloc byte[StationAddressBytes]);
            Logger.Log("LANCE Reset completed", Logger.LogLevel.Device);
        }

        #endregion

        #region Private: registers

        // The register an address means: RdpOffset, RapOffset or something the chip does not have.
        private uint PortOffset(uint address)
        {
            uint offset = address - _startAddress;
            if (offset >= MirrorOffset)
            {
                offset -= MirrorOffset;
            }
            return offset & ~1u;
        }

        // The word two byte writes make. On a big-endian host the even address carries the high byte.
        private ushort JoinBytes(byte atEvenAddress, byte atOddAddress)
        {
            return SwapByteLanes
                ? (ushort)((atEvenAddress << 8) | atOddAddress)
                : (ushort)((atOddAddress << 8) | atEvenAddress);
        }

        // RDP and RAP change nothing when they are read: the CSR0 flags are cleared by writing 1.
        private byte ReadPort(uint address)
        {
            ushort word = 0;
            switch (PortOffset(address))
            {
                case RdpOffset:
                    word = ReadCsr(_selectedCsr);
                    if (LogOn)
                    {
                        Logger.Log($"LANCE RDP Read CSR{_selectedCsr} = 0x{word:X4}", Logger.LogLevel.Device);
                    }
                    break;

                case RapOffset:
                    word = (ushort)_selectedCsr;
                    if (LogOn)
                    {
                        Logger.Log($"LANCE RAP Read = 0x{word:X4}", Logger.LogLevel.Device);
                    }
                    break;

                default:
                    if (LogOn)
                    {
                        Logger.Log($"LANCE Read from unknown register 0x{address - _startAddress:X2}", Logger.LogLevel.Device);
                    }
                    break;
            }
            bool wantsHighByte = ((address & 1) != 0) != SwapByteLanes;
            return (byte)(wantsHighByte ? word >> 8 : word);
        }

        // CSR1 to CSR3 "are accessible only when the STOP bit is set"; a read at another time "will return undefined
        // data". Here it returns what the register holds.
        private ushort ReadCsr(int number)
        {
            return number switch
            {
                0 => (ushort)_csr0,
                1 => _csr1,
                2 => _csr2,
                _ => (ushort)_csr3,
            };
        }

        // A write through RDP to the register RAP points at.
        private void WriteCsr(ushort data)
        {
            if (_selectedCsr == 0)
            {
                WriteCsr0((Am7990Csr0Bits)data);
                return;
            }

            // "If the STOP bit is not set while attempting to access CSR1, CSR2 or CSR3 ... WRITE operations are ignored."
            if ((_csr0 & Am7990Csr0Bits.STOP) == 0)
            {
                return;
            }
            switch (_selectedCsr)
            {
                case 1:
                    _csr1 = data;
                    if (LogOn)
                    {
                        Logger.Log($"LANCE Init Block Address Low = 0x{data:X4}", Logger.LogLevel.Device);
                    }
                    break;

                case 2:
                    _csr2 = data;
                    if (LogOn)
                    {
                        Logger.Log($"LANCE Init Block Address High = 0x{data:X4}", Logger.LogLevel.Device);
                    }
                    break;

                case 3:
                    _csr3 = (Am7990Csr3Bits)data & Csr3Bits;
                    break;
            }
        }

        private void WriteCsr0(Am7990Csr0Bits data)
        {
            bool isStopped = (_csr0 & Am7990Csr0Bits.STOP) != 0;

            // "If STRT, INIT and STOP are all set together, STOP overrides the other bits and only STOP will be set."
            if ((data & Am7990Csr0Bits.STOP) != 0)
            {
                if (!isStopped)
                {
                    ResetChip();
                }
                return;
            }

            _csr0 &= ~(data & WriteOneToClearBits);

            // "INEA cannot be set while STOP bit is set. INEA can be set in parallel or after INIT and/or STRT bit is set."
            bool staysStopped = isStopped && (data & (Am7990Csr0Bits.INIT | Am7990Csr0Bits.STRT)) == 0;
            _csr0 &= ~Am7990Csr0Bits.INEA;
            if (!staysStopped)
            {
                _csr0 |= data & Am7990Csr0Bits.INEA;
            }

            // INIT before STRT: "the INIT bit should be set before or concurrent with the STRT bit". INIT does nothing
            // unless the chip is stopped ("STOP bit must be set prior to setting the INIT bit").
            if (isStopped && (data & Am7990Csr0Bits.INIT) != 0)
            {
                Initialize();
            }
            if ((data & Am7990Csr0Bits.STRT) != 0 && (_csr0 & Am7990Csr0Bits.STRT) == 0)
            {
                Start();
            }
            if ((data & Am7990Csr0Bits.TDMD) != 0)
            {
                // "It merely hastens the chip's response to a Transmit Descriptor Ring entry insertion by the host."
                PollTransmitRing();
            }
            UpdateInterruptLine();
        }

        // INIT: reads the 24 bytes CSR1 and CSR2 point at and takes the parameters from them.
        //
        // Address 0 is an address like any other: the chip has no "not programmed" state. A host that puts the block at
        // the bottom of the window its DMA hardware adds the top byte to (the SPARCstation LX puts it at the start of its
        // I/O buffer area) programs 0 here.
        private void Initialize()
        {
            _csr0 &= ~Am7990Csr0Bits.STOP;
            _csr0 |= Am7990Csr0Bits.INIT;

            uint address = (((uint)_csr2 & 0xFF) << 16) | ((uint)_csr1 & 0xFFFE);
            Span<ushort> block = stackalloc ushort[InitializationWords];
            for (int i = 0; i < InitializationWords; i++)
            {
                block[i] = ReadWord(address + (uint)(2 * i));
            }
            if (_busTimedOut)
            {
                // Without the whole block the parameters are not taken, and IDON, "the LANCE has read the Initialization
                // Block", does not come.
                return;
            }

            // IADR + 0: MODE.
            _mode = (Am7990ModeBits)block[0];

            // IADR + 2 to 6: PADR, low byte of each word first on the cable.
            // IADR + 8 to 14: LADRF, bits 15 to 0 first.
            Span<byte> station = stackalloc byte[StationAddressBytes];
            for (int i = 0; i < StationAddressBytes / 2; i++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(station.Slice(2 * i, 2), block[1 + i]);
            }
            _logicalAddressFilter = 0;
            for (int i = 0; i < 4; i++)
            {
                _logicalAddressFilter |= (ulong)block[4 + i] << (16 * i);
            }

            // IADR + 16 and 18: RDRA and RLEN. IADR + 20 and 22: TDRA and TLEN.
            _receiveRing.Load(block[8], block[9]);
            _transmitRing.Load(block[10], block[11]);
            _parametersLoaded = true;
            SetStationAddress(station);

            if (LogOn)
            {
                Logger.Log($"LANCE Initialized: mode=0x{(ushort)_mode:X4} MAC={Convert.ToHexString(station)} LADRF=0x{_logicalAddressFilter:X16}", Logger.LogLevel.Device);
                Logger.Log($"LANCE RX ring=0x{_receiveRing.Entry:X6} ({_receiveRing.EntryCount} entries) TX ring=0x{_transmitRing.Entry:X6} ({_transmitRing.EntryCount} entries) CSR3=0x{(ushort)_csr3:X4}", Logger.LogLevel.Device);
            }
            SetFlags(Am7990Csr0Bits.IDON);
        }

        // STRT: "RXON is set when STRT is set if DRX = 0 in the MODE register in the Initialization Block and the
        // Initialization Block has been read", and TXON the same with DTX.
        private void Start()
        {
            _csr0 &= ~Am7990Csr0Bits.STOP;
            _csr0 |= Am7990Csr0Bits.STRT;
            if (!_parametersLoaded)
            {
                Logger.Log("LANCE started without an initialization block: nothing is turned on", Logger.LogLevel.Device);
                return;
            }
            if ((_mode & Am7990ModeBits.DRX) == 0)
            {
                _csr0 |= Am7990Csr0Bits.RXON;
            }
            if ((_mode & Am7990ModeBits.DTX) == 0)
            {
                _csr0 |= Am7990Csr0Bits.TXON;

                // After the start the chip looks at the first transmit ring entry, and then again every 1.6 ms.
                _clocksToTransmitPoll = 1;
            }
        }

        // Takes a new station address and tells who listens, when it is another one.
        private void SetStationAddress(ReadOnlySpan<byte> address)
        {
            if (address.SequenceEqual(_stationAddress))
            {
                return;
            }
            byte[] before = GetPhysicalAddress();
            address.CopyTo(_stationAddress);
            OnPhysicalAddressChanged?.Invoke(before, GetPhysicalAddress());
        }

        #endregion

        #region Private: interrupt

        // "The LANCE updates CSR0 by logical ORing the previous and present value of CSR0."
        private void SetFlags(Am7990Csr0Bits flags)
        {
            _csr0 |= flags;
            UpdateInterruptLine();
        }

        // "When a Memory Error is detected, the receiver and transmitter are turned off and an interrupt is generated if
        // INEA = 1."
        private void SetMemoryError()
        {
            _csr0 &= ~(Am7990Csr0Bits.RXON | Am7990Csr0Bits.TXON);
            SetFlags(Am7990Csr0Bits.MERR);
        }

        // Works out the two sums of CSR0, ERR and INTR, and tells the board when the pin changes.
        //
        // INTR is there whether INEA is set or not; INEA only lets it out on the pin. The board hears of both edges: a
        // board that never heard the line drop kept its interrupt level up after SunOS had cleared TINT and RINT, and
        // the system stopped with "iobus level 3 interrupt not serviced".
        private void UpdateInterruptLine()
        {
            _csr0 &= ~(Am7990Csr0Bits.ERR | Am7990Csr0Bits.INTR);
            if ((_csr0 & ErrorBits) != 0)
            {
                _csr0 |= Am7990Csr0Bits.ERR;
            }
            if ((_csr0 & InterruptBits) != 0)
            {
                _csr0 |= Am7990Csr0Bits.INTR;
            }

            if (_interruptLine != IsInterruptActive)
            {
                _interruptLine = !_interruptLine;
                OnLANCEIRQ?.Invoke();
            }
        }

        #endregion

        #region Private: sending

        // Sends the packet that begins at the transmit ring entry in turn.
        private void SendPacket(Am7990TransmitStatusBits status)
        {
            int length = LoadPacket(ref status, out Am7990TransmitErrorBits errors);
            if (_busTimedOut)
            {
                // The transmitter is off: nothing goes on the cable and the ring stays where it is.
                return;
            }

            int dataBytes = length;
            if ((_mode & Am7990ModeBits.DTCR) == 0)
            {
                Am7990CableQueue.AppendFcs(_packet, length);
                length += Am7990CableQueue.FcsBytes;
            }

            bool isLoopback = (_mode & Am7990ModeBits.LOOP) != 0;
            bool collides = IsInternalLoopback() && (_mode & Am7990ModeBits.COLL) != 0;
            if (collides)
            {
                // "A collision will be forced during the subsequent transmission attempt. This will result in 16 total
                // transmission attempts with a retry error reported in TMD3."
                errors |= Am7990TransmitErrorBits.RTRY;
            }
            else if (!isLoopback)
            {
                int handedOver = TransmitEventIncludesFcs ? length : dataBytes;
                if (LogOn)
                {
                    Logger.Log($"LANCE TX packet: {handedOver} bytes {Convert.ToHexString(_packet, 0, Math.Min(HeaderBytes, handedOver))}", Logger.LogLevel.Device);
                }
                OnPacketTransmit?.Invoke(_packet, handedOver);
            }

            if (errors != 0)
            {
                status |= Am7990TransmitStatusBits.ERR;
            }
            GiveBackTransmitEntry(status, errors);
            if (_busTimedOut)
            {
                return;
            }
            _transmitRing.Advance();

            // "After each complete packet has been transmitted from the Silo to the cable ... it then immediately polls the
            // transmit descriptor ring for another packet to send."
            _clocksToTransmitPoll = ClocksOnTheCable(length);

            // BABL "is set after 1519 data bytes have been transmitted; the chip continues to transmit until the whole
            // packet is transmitted". The data sheet of the later chip (17881B) adds "excluding preamble and start frame
            // delimiter", so the check bytes count.
            SetFlags(length > LongestPacket ? Am7990Csr0Bits.TINT | Am7990Csr0Bits.BABL : Am7990Csr0Bits.TINT);

            // "Moving the received message out of the Silo to memory does not begin until reception has ceased."
            //
            // This code has no limit on the length. The chip has one: a loopback packet is 8 to 32 bytes, without the CRC.
            // In external loopback the real chip also puts the packet on the cable; here the host network does not get it.
            if (isLoopback && !collides)
            {
                ReceiveFrame(_packet.AsSpan(0, length));
            }
        }

        // Reads the whole packet from the host's buffers into _packet, and gives all its ring entries back but the last.
        // On return the last one is in turn and its TMD1 is in status.
        private int LoadPacket(ref Am7990TransmitStatusBits status, out Am7990TransmitErrorBits errors)
        {
            errors = 0;
            int length = 0;
            while (true)
            {
                uint entry = _transmitRing.Entry;
                uint buffer = BufferAddress(ReadWord(entry + BufferAddressWord), (ushort)status);
                int count = BufferLength(ReadWord(entry + ByteCountWord));
                if (_packet.Length < length + count + Am7990CableQueue.FcsBytes)
                {
                    // A guest may chain as many buffers of 4096 bytes as its ring has entries.
                    Array.Resize(ref _packet, 2 * (length + count + Am7990CableQueue.FcsBytes));
                }
                ReadBuffer(buffer, _packet.AsSpan(length, count));
                length += count;
                if ((status & Am7990TransmitStatusBits.ENP) != 0)
                {
                    return length;
                }

                // Data chaining: one look ahead, at TMD1 of the next entry.
                Am7990TransmitStatusBits next = (Am7990TransmitStatusBits)ReadWord(_transmitRing.NextEntry + StatusWord);
                if ((next & Am7990TransmitStatusBits.OWN) == 0)
                {
                    // "It will transmit the current buffer and update the status by setting the BUFF bit. BUFF error
                    // causes the transmit section to turn off. The chip has to be re-initialized to turn transmitter
                    // on." And under TMD3: "If a Buffer Error occurs, an Underflow Error will also occur."
                    errors = Am7990TransmitErrorBits.BUFF | Am7990TransmitErrorBits.UFLO;
                    _csr0 &= ~Am7990Csr0Bits.TXON;
                    return length;
                }
                GiveBackTransmitEntry(status, 0);
                _transmitRing.Advance();
                status = next;
            }
        }

        // Writes the result of the entry in turn and clears OWN. TMD3 goes first: once OWN is clear the chip may not touch
        // the entry any more.
        private void GiveBackTransmitEntry(Am7990TransmitStatusBits status, Am7990TransmitErrorBits errors)
        {
            uint entry = _transmitRing.Entry;
            if (errors != 0)
            {
                WriteWord(entry + ResultWord, (ushort)errors);
            }

            // STP, ENP and the address are "unchanged by the LANCE"; MORE, ONE and DEF are the chip's own, and so is the
            // reserved bit 13, which it writes as 0.
            const Am7990TransmitStatusBits Kept = Am7990TransmitStatusBits.STP | Am7990TransmitStatusBits.ENP | Am7990TransmitStatusBits.HADR;
            Am7990TransmitStatusBits result = status & Kept;
            if (errors != 0)
            {
                result |= Am7990TransmitStatusBits.ERR;
            }
            WriteWord(entry + StatusWord, (ushort)result);
        }

        #endregion

        #region Private: receiving

        // Whether a packet turns round inside the chip. "INTL is only valid if LOOP = 1."
        private bool IsInternalLoopback()
        {
            const Am7990ModeBits Internal = Am7990ModeBits.LOOP | Am7990ModeBits.INTL;
            return (_mode & Internal) == Internal;
        }

        // A frame with its check sequence arrives, from the cable or from the chip's own transmitter.
        private void ReceiveFrame(ReadOnlySpan<byte> frame)
        {
            if ((_csr0 & Am7990Csr0Bits.RXON) == 0)
            {
                RxDroppedRxOff++;
                return;
            }

            // In loopback every packet is taken: "INTERNAL LOOPBACK operates in promiscuous mode", and "the runt packet
            // filter is disabled".
            if ((_mode & Am7990ModeBits.LOOP) == 0)
            {
                if (frame.Length < HeaderBytes)
                {
                    return;
                }
                if (!IsForThisStation(frame.Slice(0, StationAddressBytes)))
                {
                    // Counted and not logged: a live network in promiscuous capture has far too many of these.
                    RxFiltered++;
                    return;
                }
            }

            Am7990ReceiveStatusBits status = (Am7990ReceiveStatusBits)ReadWord(_receiveRing.Entry + StatusWord);
            if (_busTimedOut)
            {
                return;
            }
            if ((status & Am7990ReceiveStatusBits.OWN) == 0)
            {
                // "It polls the receive ring entry once for the buffer. If it does not get the buffer, it sets the MISS
                // error bit." No entry is written, so RINT does not come: MISS asks for the interrupt itself.
                Logger.Log("LANCE RX: no buffer, the packet is missed", Logger.LogLevel.Device);
                RxMissed++;
                SetFlags(Am7990Csr0Bits.MISS);
                return;
            }
            if (LogOn)
            {
                Logger.Log($"LANCE RX packet: {frame.Length} bytes {Convert.ToHexString(frame.Slice(0, Math.Min(HeaderBytes, frame.Length)))}", Logger.LogLevel.Device);
            }
            StoreFrame(frame, status);
        }

        // Puts a frame in the host's buffers, beginning with the receive ring entry in turn, whose RMD1 is given.
        private void StoreFrame(ReadOnlySpan<byte> frame, Am7990ReceiveStatusBits entryStatus)
        {
            // What the chip writes in RMD1 is its own; only the address is the host's.
            Am7990ReceiveStatusBits result = Am7990ReceiveStatusBits.STP;
            ReadOnlySpan<byte> left = frame;
            while (true)
            {
                uint entry = _receiveRing.Entry;
                result |= entryStatus & Am7990ReceiveStatusBits.HADR;
                uint buffer = BufferAddress(ReadWord(entry + BufferAddressWord), (ushort)entryStatus);
                int count = Math.Min(left.Length, BufferLength(ReadWord(entry + ByteCountWord)));
                WriteBuffer(buffer, left.Slice(0, count));
                left = left.Slice(count);
                if (left.IsEmpty)
                {
                    result |= Am7990ReceiveStatusBits.ENP;
                    break;
                }

                // Data chaining: one look ahead, at RMD1 of the next entry.
                Am7990ReceiveStatusBits next = (Am7990ReceiveStatusBits)ReadWord(_receiveRing.NextEntry + StatusWord);
                if ((next & Am7990ReceiveStatusBits.OWN) == 0)
                {
                    // "If the packet requires data-chaining and the LANCE does not own the next buffer, the LANCE updates
                    // the current buffer status by setting the BUFF error bit."
                    result |= Am7990ReceiveStatusBits.BUFF | Am7990ReceiveStatusBits.ERR;
                    break;
                }
                WriteWord(entry + StatusWord, (ushort)result);
                _receiveRing.Advance();
                entryStatus = next;
                result = 0;
            }
            if (_busTimedOut)
            {
                return;
            }
            RxAccepted++;

            // The check sequence is looked at in loopback with DTCR = 1 only, where the program wrote it: "the receiver
            // checks the CRC on the received data and reports any errors". With DTCR = 0 the one CRC circuit is busy
            // making the sequence. A frame of the host network gets a right one in the queue.
            const Am7990ModeBits OwnCheck = Am7990ModeBits.LOOP | Am7990ModeBits.DTCR;
            if ((_mode & OwnCheck) == OwnCheck
                && (result & Am7990ReceiveStatusBits.ENP) != 0
                && !Am7990CableQueue.HasRightFcs(frame))
            {
                result |= Am7990ReceiveStatusBits.CRC | Am7990ReceiveStatusBits.ERR;
            }

            // MCNT, "the length in bytes of the received message, is valid only when ERR is clear and ENP is set". The
            // frame holds its 4 check bytes and they count: the SS1+ PROM's internal loopback test (ROM Rev. 1.3) sends 32
            // bytes and requires MCNT == 36 ("Wrong packet length; expected 36"). RMD3 is written before RMD1: once OWN is
            // clear the chip may not touch the entry any more.
            uint lastEntry = _receiveRing.Entry;
            if ((result & Am7990ReceiveStatusBits.ERR) == 0)
            {
                WriteWord(lastEntry + ResultWord, (ushort)(frame.Length & 0x0FFF));
            }
            WriteWord(lastEntry + StatusWord, (ushort)result);
            if (_busTimedOut)
            {
                return;
            }
            _receiveRing.Advance();

            // RINT "is set when the LANCE updates an entry in the Receive Descriptor Ring for the last buffer received".
            SetFlags(Am7990Csr0Bits.RINT);
        }

        // The address filter: is a frame with this destination for the station?
        private bool IsForThisStation(ReadOnlySpan<byte> destination)
        {
            if ((_mode & Am7990ModeBits.PROM) != 0)
            {
                return true;
            }

            // Bit 0 of the first byte, the first bit on the cable: 0 is the address of one station.
            if ((destination[0] & 1) == 0)
            {
                return destination.SequenceEqual(_stationAddress);
            }

            // "The Broadcast address, which is all Ones, does not go through the Logical Address Filter and is always
            // enabled."
            if (!destination.ContainsAnyExcept((byte)0xFF))
            {
                return true;
            }

            // The CRC-32 of the destination; the top 6 bits of it choose one of the 64 bits of LADRF.
            //
            // The manual does not say in words how the 64 bits are counted. The drivers do:
            // SunOS 4.1.3 sys/sunif/if_le.c and NetBSD sys/dev/ic/lance.c (lance_setladrf) both do
            //     crc = CRC with polynomial 0xEDB88320, shifted right by 26;   // 0..63
            //     af[crc >> 4] |= 1 << (crc & 0xf);                            // sets bit number crc
            // The init block is read here with af[0] in bits 0-15 up to af[3] in bits 48-63, so
            // bit (crc >> 26) is the bit the driver set. Do not turn the order round.
            int filterBit = (int)(EthernetFcs.Compute(destination) >> 26);
            return ((_logicalAddressFilter >> filterBit) & 1) != 0;
        }

        #endregion

        #region Private: bus master

        // The 24-bit address of a buffer: RMD0 or TMD0, and the low byte of RMD1 or TMD1.
        private static uint BufferAddress(ushort lowWord, ushort statusWord) => (((uint)statusWord & 0xFF) << 16) | lowWord;

        // BCNT is the length as a two's complement number of 12 bits: 0xFFF is 1 byte, 0x000 is 4096. The four bits above
        // it "must be ones", and the chip does not look at them here.
        private static int BufferLength(ushort byteCountWord) => 4096 - (byteCountWord & 0x0FFF);

        // One single word transfer on its own bus mastership ("Single Word DMA Transfers"): the initialization block and
        // the descriptor rings. BSWP does not touch these words.
        private ushort ReadWord(uint address)
        {
            int transfers = 0;
            ushort word = TransferIn(address, ref transfers);
            EndBurst(ref transfers);
            return word;
        }

        private void WriteWord(uint address, ushort word)
        {
            int transfers = 0;
            TransferOut(address, word, ref transfers);
            EndBurst(ref transfers);
        }

        // Fills a piece of the packet from a buffer in memory. The buffer may begin and end on any byte: the word around it
        // is read and the byte outside is left out.
        private void ReadBuffer(uint address, Span<byte> data)
        {
            int transfers = 0;
            int done = 0;
            while (done < data.Length)
            {
                uint at = address + (uint)done;
                ushort word = TransferIn(at & ~1u, ref transfers);
                data[done++] = (byte)(word >> LaneOf(at));
                if ((at & 1) == 0 && done < data.Length)
                {
                    data[done++] = (byte)(word >> LaneOf(at + 1));
                }
            }
            EndBurst(ref transfers);
        }

        // Writes a piece of a packet to a buffer in memory. At an odd start or end the word around the byte is written with
        // 0 in the other half: the board is given whole words and cannot see which half the chip masks with BM0 and BM1.
        private void WriteBuffer(uint address, ReadOnlySpan<byte> data)
        {
            int transfers = 0;
            int done = 0;
            while (done < data.Length)
            {
                uint at = address + (uint)done;
                int word = data[done++] << LaneOf(at);
                if ((at & 1) == 0 && done < data.Length)
                {
                    word |= data[done++] << LaneOf(at + 1);
                }
                TransferOut(at & ~1u, (ushort)word, ref transfers);
            }
            EndBurst(ref transfers);
        }

        // How far up in the word the byte of an address lies. The even address has DAL7 to DAL0, and DAL15 to DAL8 when
        // BSWP is set: "systems that consider bits (15:08) of data to be at an even address".
        private int LaneOf(uint address)
        {
            bool isOdd = (address & 1) != 0;
            bool isSwapped = (_csr3 & Am7990Csr3Bits.BSWP) != 0;
            return isOdd == isSwapped ? 0 : 8;
        }

        // One transfer of a burst from memory. The bus is taken before the first one, and let go after the eighth; a
        // longer buffer takes it again.
        private ushort TransferIn(uint address, ref int transfers)
        {
            if (!BeginTransfer(DmaIn != null, ref transfers))
            {
                return 0;
            }
            ushort word = DmaIn!(address & 0xFF_FFFF);
            EndTransfer(ref transfers);
            return word;
        }

        private void TransferOut(uint address, ushort word, ref int transfers)
        {
            if (!BeginTransfer(DmaOut != null, ref transfers))
            {
                return;
            }
            DmaOut!(address & 0xFF_FFFF, word);
            EndTransfer(ref transfers);
        }

        private bool BeginTransfer(bool hasMemory, ref int transfers)
        {
            if (_busTimedOut)
            {
                return false;
            }
            if (!hasMemory)
            {
                // Nothing answers at all.
                EndBurst(ref transfers);
                ReadyTimedOut();
                return false;
            }
            if (transfers == 0)
            {
                DmaHoldBegin?.Invoke();
            }
            transfers++;
            return true;
        }

        private void EndTransfer(ref int transfers)
        {
            if (transfers == TransfersInABurst)
            {
                EndBurst(ref transfers);
            }
        }

        private void EndBurst(ref int transfers)
        {
            if (transfers != 0)
            {
                transfers = 0;
                DmaHoldEnd?.Invoke();
            }
        }

        #endregion
    }
}

// =============================================================================
// Notes
// =============================================================================
//
// 1. Read() and Write() take the full bus address: they subtract _startAddress
//    themselves, fold EF00xx / EF01xx together and make a 16-bit register of the
//    odd and the even byte. IMemoryDevice.ReadByte / WriteByte therefore pass the
//    address on as it is and do NOT subtract the base address first.
//
// 2. A write of STOP does what the RESET pin does, when the chip is not stopped
//    already. On a stopped chip it changes nothing, so CSR1 to CSR3 stay.
//
// 3. CSR1 / CSR2 / CSR3 can only be written while CSR0.STOP is set. Writing
//    them otherwise is silently dropped. Datasheet behaviour, but easy to
//    miss when stepping through guest code. The same goes for INEA the other
//    way round: it cannot be set while STOP is set.
//
// 4. The check sequence of a packet from the host network is not looked at; the
//    queue puts a right one behind every frame (see StoreFrame).
//
// 5. The cable queue has 128 places. A frame is taken from it when the cable is
//    free (10 megabits per second). If the host network feeds packets faster
//    than that for long, additional packets are dropped with a log message.
//
// 6. A sent packet is handed over, and its entry given back, on the clock the
//    chip finds it. Only the next look at the ring waits until the packet would
//    have left the cable; TDMD makes the chip look at once.
//
// 7. What never happens here: collisions on a host network (ONE, MORE, LCOL and
//    RTRY outside forced collision), a late carrier (LCAR), a busy cable when
//    the chip wants to send (DEF), the missing collision test (CERR), and a silo
//    that runs full or empty (OFLO, and UFLO without BUFF).
