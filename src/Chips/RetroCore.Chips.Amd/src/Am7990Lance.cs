//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/am79c90.cpp
//   license:BSD-3-Clause, copyright-holders:Patrick Mackinlay
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using System.Threading;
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

    /// <summary>
    /// AMD Am7990 LANCE — Local Area Network Controller for Ethernet.
    /// </summary>
    /// <remarks>
    /// 24-bit DMA Ethernet controller with two ring-buffer queues (TX, RX),
    /// initialization block driven setup, 64-bit multicast filter, loopback
    /// modes, write-one-to-clear CSR0 interrupt bits and a programmable
    /// interrupt mask in CSR3. Used on the Sun-3 / Sun-4 onboard Ethernet
    /// and on the ND Ethernet II Controller (ND-12.055.1).
    ///
    /// The chip exposes two 16-bit registers in its address window:
    ///
    ///   0x00 — RDP (Register Data Port)
    ///   0x02 — RAP (Register Address Port)
    ///
    /// Host memory is accessed via the <see cref="DmaIn"/> /
    /// <see cref="DmaOut"/> word-callbacks supplied by the machine; the chip
    /// itself does not hold a bus reference. See the verbatim datasheet
    /// excerpt block at the top of this file for the full register and
    /// descriptor layout.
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
        // ── Bus mapping ─────────────────────────────────────────────────────
        readonly uint _startAddress;
        readonly uint _length;
        ushort _memoryType;

        // LANCE registers
        private ushort rap; // Register Address Pointer
        private ushort[] csr = new ushort[4]; // Control and Status Registers 0-3

        // Write latches for 16-bit byte-at-a-time access
        private byte rdpLatchLo;
        private byte rapLatchLo;
        private bool rdpLatchValid;
        private bool rapLatchValid;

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
        // Holds what most packets need; a longer one makes it grow (MakeRoom).
        private byte[] packetBuffer = new byte[4096];

        // Network state
        private bool receiverEnabled;
        private bool transmitterEnabled;
        private bool _txPollPending; // Set by TDMD/STRT and the 1.6 ms poll — Tick() polls TX only when true
        // Ticks left to the next transmit ring poll (TxPollIntervalTicks).
        private int _txPollCountdown = TxPollIntervalTicks;

        // The transmit ring poll interval, 1.6 ms, in ticks of the chip's 10 MHz clock (the
        // [Chip] frequency). Am7990 Technical Manual (AMD, 1986), Transmit Ring Buffer
        // Management: "the LANCE automatically polls the first transmit ring entry in memory.
        // The polling occurs every 1.6ms"; CSR0 TDMD only hastens it.
        private const int TxPollIntervalTicks = 16_000;

        // The scheduler's wake: the chip sleeps while it is stopped, and between transmit polls
        // (ClocksUntilWork).
        private DeviceWake? _wake;

        // The scheduler's wake for the host network's thread, called when a frame is queued. Null
        // when the chip is clocked by something that gives none.
        private DeviceWake? _hostWake;

        // Thread-safe RX queue — pcap capture thread enqueues, Clock() dequeues
        // This prevents concurrent access to chip state from two threads.
        // A power of two. The host networks hand over up to 64 frames in one go, and a frame waits
        // here until the cable is free, so there is room for two such bursts.
        private const int RxQueueSlots = 128;
        private readonly object _rxQueueLock = new object();
        private byte[]?[] _rxQueue = new byte[RxQueueSlots][];
        private int[] _rxQueueLengths = new int[RxQueueSlots];
        private int _rxQueueHead;  // Next write position (pcap thread)
        private int _rxQueueTail;  // Next read position (emulator thread)
        private int _rxQueueCount; // Number of queued packets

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


        // The chip's clock is 10 MHz and the cable carries 10 megabits per second: one bit a clock.
        // Before each frame go 8 bytes of preamble and start delimiter, and 9.6 us lie between two
        // frames (data sheet 17881B, "Interframe Spacing").
        private const int PreambleBytes = 8;
        private const int InterframeClocks = 96;

        // Clocks until the frame taken last and the space after it have passed on the cable. The
        // next one waits for it; without that a burst from the host came within one clock and ran
        // over the guest's receive ring.
        private long _rxLineBusy;

        // Interrupt handling
        private bool _irqAsserted; // Track interrupt line state for edge detection
        private bool _busTimedOut; // READY did not come (ReadyTimedOut); no more DMA until the chip is stopped

        /// <summary>
        /// Raised when the LANCE interrupt line transitions (assert OR
        /// deassert). The wrapper must read <see cref="IsInterruptActive"/>
        /// to determine the new state.
        /// </summary>
        public delegate void LANCEInterrupt();

        /// <summary>
        /// Fired on every LANCE interrupt-line transition.
        /// </summary>
        public event LANCEInterrupt? OnLANCEIRQ;

        /// <summary>
        /// Returns true if LANCE interrupt is currently active (INTR flag set with INEA enabled).
        /// </summary>
        /// <remarks>
        /// Used by ETHSTAT register to report LAN interrupt state.
        /// </remarks>
        public bool IsInterruptActive => (csr[0] & (ushort)CSR0Flags.INTR) != 0 &&
                                         (csr[0] & (ushort)CSR0Flags.INEA) != 0;

        /// <summary>
        /// Invoked when the LANCE transmits a packet onto the wire (excluding
        /// internal loopback). The data buffer is owned by the chip; callees
        /// must copy if they need to retain it beyond the callback.
        /// </summary>
        /// <param name="data">Packet bytes including any appended FCS.</param>
        /// <param name="length">Number of valid bytes in <paramref name="data"/>.</param>
        public delegate void PacketTransmitDelegate(byte[] data, int length);

        /// <summary>
        /// Fired when the chip transmits an Ethernet frame (external send).
        /// </summary>
        public event PacketTransmitDelegate? OnPacketTransmit;

        // Packet receive event (raw inbound frame, before LANCE address filtering) - for
        // debug/decoding hooks. Additive and optional: consumers that do not subscribe are
        // unaffected. Fired when a frame is enqueued from the network backend.

        /// <summary>
        /// Invoked with the frame a network backend hands to <see cref="EnqueueReceivedPacket"/>,
        /// as the backend delivered it (no FCS), before the address filter.
        /// </summary>
        /// <param name="data">The frame bytes.</param>
        /// <param name="length">Number of valid bytes in <paramref name="data"/>.</param>
        public delegate void PacketReceiveDelegate(byte[] data, int length);

        /// <summary>
        /// Fired when a frame is queued for reception (see <see cref="PacketReceiveDelegate"/>).
        /// </summary>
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

        /// <summary>
        /// Returns a copy of the 6-byte station (MAC) address the guest programmed into the
        /// LANCE via the init block PADR. All zero until the guest initializes the chip. Used
        /// by a network bridge to drop the card's own transmitted frames echoed back by a
        /// promiscuous capture (a LANCE in normal mode does not receive its own transmissions).
        /// </summary>
        /// <returns>A new 6-byte array holding the station address.</returns>
        public byte[] GetPhysicalAddress()
        {
            byte[] copy = new byte[6];
            Array.Copy(physicalAddress, copy, 6);
            return copy;
        }

        /// <summary>
        /// DMA read callback supplied by the host machine. Returns the 16-bit
        /// word at the supplied physical address (word address; the chip
        /// always issues even addresses for word reads).
        /// </summary>
        public delegate ushort DmaReadCallback(uint address);

        /// <summary>
        /// DMA write callback supplied by the host machine.
        /// </summary>
        public delegate void DmaWriteCallback(uint address, ushort data);

        /// <summary>
        /// The chip takes the bus (HOLD asserted and HLDA answered): the start of one bus mastership.
        /// </summary>
        public delegate void DmaHoldBeginCallback();

        /// <summary>
        /// The chip lets the bus go (HOLD released): the end of one bus mastership.
        /// </summary>
        public delegate void DmaHoldEndCallback();

        /// <summary>
        /// Host-supplied word read callback used for all initialization-block,
        /// descriptor-ring and packet-buffer reads. The word is the 16 bits as they
        /// appear on DAL15:0.
        /// </summary>
        public DmaReadCallback? DmaIn { get; set; }

        /// <summary>
        /// Host-supplied word write callback used for all descriptor-ring and
        /// packet-buffer writes.
        /// </summary>
        public DmaWriteCallback? DmaOut { get; set; }

        /// <summary>
        /// Called when the chip becomes bus master, before its first DMA access of a hold.
        /// A host with a bus that cares where each hold starts and ends connects it; the
        /// others leave it null.
        /// </summary>
        /// <remarks>
        /// Data sheet, "C-LANCE DMA Transfer": the initialization block and the descriptor rings
        /// are read and written as single word transfers, and each takes the bus on its own.
        /// A packet buffer moves in bursts of 8 word transfers per bus request, fewer when fewer
        /// than 8 words are left.
        /// </remarks>
        public DmaHoldBeginCallback? DmaHoldBegin { get; set; }

        /// <summary>
        /// Called when the chip lets the bus go, after the last DMA access of a hold.
        /// </summary>
        public DmaHoldEndCallback? DmaHoldEnd { get; set; }

        // Legacy delegates - for PLANC integration

        /// <summary>
        /// Legacy single-byte read callback — preserved from the PLANC
        /// integration path. Not used by the chip itself but kept for
        /// upstream wiring compatibility.
        /// </summary>
        public delegate byte ReadMemoryDelegate(uint address);

        /// <summary>
        /// Legacy single-byte write callback — see <see cref="ReadMemoryDelegate"/>.
        /// </summary>
        public delegate void WriteMemoryDelegate(uint address, byte value);

        /// <summary>
        /// Legacy byte-read callback. Not used internally; preserved for the
        /// ND Ethernet II / PLANC bridge.
        /// </summary>
        public ReadMemoryDelegate? ReadMemory;

        /// <summary>
        /// Legacy byte-write callback. See <see cref="ReadMemory"/>.
        /// </summary>
        public WriteMemoryDelegate? WriteMemory;

        /// <summary>
        /// Create an Am7990 LANCE.
        /// </summary>
        /// <param name="startAddress">
        /// Physical base address used by <see cref="IMemoryDevice"/> bus
        /// attach (e.g., <c>0xEF00A0</c> on the ND Ethernet II Controller).
        /// Defaults to <c>0</c> for tests.
        /// </param>
        /// <param name="length">
        /// Mapped window length in bytes. Defaults to <c>4</c> — only RDP +
        /// RAP are decoded; larger values are accepted to preserve the legacy
        /// EF00xx / EF01xx mirroring on the ND controller.
        /// </param>
        /// <param name="name">
        /// Human-readable instance label exposed via <see cref="ChipBase.Name"/>.
        /// </param>
        public Am7990Lance(uint startAddress = 0, uint length = 4, string name = "LANCE")
        {
            Name = name;
            _startAddress = startAddress;
            _length = length;
            Reset();
        }

        /// <summary>
        /// Reset the chip to its power-on state: CSR0=STOP, all interrupt and
        /// status flags cleared, ring positions zeroed, initialization
        /// invalidated.
        /// </summary>
        public override void Reset()
        {
            _wake?.Invoke();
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
            _txPollCountdown = TxPollIntervalTicks;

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
            _busTimedOut = false;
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

        /// <summary>
        /// Tick the LANCE — drains any pending RX packets enqueued by the
        /// host's network capture thread and polls the TX ring when a
        /// transmit demand or recent START requested it.
        /// </summary>
        public override void Tick() => RunClocks(1);

        /// <summary>
        /// The chip clocks the call stands for, more than one after a sleep.
        /// </summary>
        /// <param name="tick">
        /// The scheduler's tick; <see cref="SchedulerTick.Clocks"/> is the number of chip clocks.
        /// </param>
        public override void Clock(in SchedulerTick tick) => RunClocks(tick.Clocks);

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <inheritdoc/>
        public void AttachHostWake(DeviceWake hostWake) => _hostWake = hostWake;

        /// <summary>
        /// The chip clocks before the next one with work.
        /// </summary>
        /// <remarks>
        /// The receiver works only when the host network has queued a frame, and queueing one wakes
        /// the chip (<see cref="AttachHostWake"/>). Without that call the chip stays on its clock
        /// while the receiver is on. With the transmitter on, nothing happens before the next
        /// 1.6 ms transmit poll. A stopped chip has no work until the CPU writes to it. A frame queued
        /// while the receiver is off is dropped on the next call, as it is on the next clock.
        /// </remarks>
        /// <returns>
        /// 0 while a demand waits, or the receiver is on and no host wake is attached; the clocks to
        /// the next frame of the host or the next poll while one of them is to come; otherwise <see cref="IWakeableDevice.NoWorkUntilWoken"/>.
        /// </returns>
        public long ClocksUntilWork()
        {
            if ((receiverEnabled && _hostWake == null) || _txPollPending)
            {
                return 0;
            }
            long clocks = IWakeableDevice.NoWorkUntilWoken;
            if (transmitterEnabled)
            {
                clocks = Math.Max(0, _txPollCountdown - 1);
            }
            if (Volatile.Read(ref _rxQueueCount) != 0)
            {
                clocks = Math.Min(clocks, Math.Max(0, _rxLineBusy - 1));
            }
            return clocks;
        }

        // The body of one or more clocks. The transmit poll and the time a frame takes on the cable
        // count clocks, and a call never stands for clocks past the one on which there is work
        // (ClocksUntilWork).
        private void RunClocks(long clocks)
        {
            // Process queued RX packets from pcap (thread-safe dequeue).
            //
            // The empty test is made without the lock: the capture thread changes the count only
            // under the lock, and the lock's release publishes it, so a read of 0 is at worst one
            // tick late. A machine ticks the chip at its CPU clock, and taking the lock on every
            // tick cost 99% of a Sun-4m SPARCstation 5 run (profiled 2026-11-03).
            if (_rxLineBusy > 0)
            {
                _rxLineBusy = Math.Max(0, _rxLineBusy - clocks);
            }
            if (_rxLineBusy == 0 && Volatile.Read(ref _rxQueueCount) != 0)
            {
                byte[]? pkt;
                int pktLen;
                lock (_rxQueueLock)
                {
                    pkt = _rxQueue[_rxQueueTail];
                    pktLen = _rxQueueLengths[_rxQueueTail];
                    _rxQueue[_rxQueueTail] = null;
                    _rxQueueTail = (_rxQueueTail + 1) & (_rxQueue.Length - 1);
                    _rxQueueCount--;
                }
                if (pkt != null)
                {
                    _rxLineBusy = (8L * (PreambleBytes + pktLen)) + InterframeClocks;
                    int result = ReceivePacket(pkt, pktLen);
                    if (result != 0)
                        ReceiveComplete(result);
                }
            }

            // Poll the TX ring on a demand (TDMD or STRT) and every 1.6 ms while the transmitter
            // is on: "TDMD need not be set to transmit a packet; it merely hastens the chip's
            // response" (Am7990 Technical Manual, CSR0 bit 3). The poll used to run only on a
            // demand, so a descriptor handed over without TDMD was never sent (2026-11-03).
            if (transmitterEnabled && (_txPollCountdown -= (int)clocks) <= 0)
            {
                _txPollCountdown = TxPollIntervalTicks;
                _txPollPending = true;
            }
            if (_txPollPending && transmitterEnabled && (csr[0] & (ushort)CSR0Flags.TXON) != 0)
            {
                _txPollPending = false;
                TransmitPoll();
            }
        }

        /// <summary>
        /// Whether a text for the chip log would be read by anybody. Asked before a text is built:
        /// <see cref="Logger.Log"/> looks at the level only after its text is made.
        /// </summary>
        private static bool LogOn => Logger.IsLogEnabled(Logger.LogLevel.Device);

        /// <summary>
        /// Read a single byte from RDP or RAP, with byte-lane decoding from
        /// the 16-bit register value.
        /// </summary>
        /// <param name="address">
        /// Bus address — converted to a chip-local offset by the
        /// <see cref="IMemoryDevice"/> entry point. The legacy EF01xx / EF00xx
        /// mirroring is preserved (any offset above 0x100 is folded down).
        /// </param>
        /// <returns>The selected byte of the addressed 16-bit register.</returns>
        public byte Read(uint address)
        {
            _wake?.Invoke();
            return ReadImpl(address);
        }

        // RDP and RAP change nothing when they are read: the CSR0 flags are cleared by writing 1.
        private byte ReadImpl(uint address)
        {
            int regAddress = (int)(address - _startAddress);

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
                    if (LogOn) Logger.Log($"LANCE RDP Read CSR{rap} = 0x{value:X4}", Logger.LogLevel.Device);
                    break;

                case LANCERegisters.RegisterAddressPort: // RAP
                    value = rap;
                    if (LogOn) Logger.Log($"LANCE RAP Read = 0x{value:X4}", Logger.LogLevel.Device);
                    break;

                default:
                    if (LogOn) Logger.Log($"LANCE Read from unknown register 0x{regAddress:X2}", Logger.LogLevel.Device);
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

        /// <summary>
        /// Write a single byte to RDP or RAP. The chip latches the low byte
        /// on the even-address write and commits the assembled 16-bit value
        /// on the matching odd-address write.
        /// </summary>
        /// <param name="address">
        /// Bus address — converted to a chip-local offset by the
        /// <see cref="IMemoryDevice"/> entry point.
        /// </param>
        /// <param name="value">The byte to latch or commit.</param>
        public void Write(uint address, byte value)
        {
            _wake?.Invoke();
            int regAddress = (int)(address - _startAddress);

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
                        if (LogOn) Logger.Log($"LANCE RDP Write CSR{rap} = 0x{writeValue:X4}", Logger.LogLevel.Device);
                        break;

                    case LANCERegisters.RegisterAddressPort: // RAP
                        writeValue = SwapByteLanes
                            ? (ushort)((rapLatchValid ? rapLatchLo << 8 : 0) | value)
                            : (ushort)(rapLatchValid ? (rapLatchLo | (value << 8)) : (value << 8));
                        rapLatchValid = false;
                        rap = (ushort)(writeValue & 0x3); // Only 2 bits used (CSR 0-3)
                        if (LogOn) Logger.Log($"LANCE RAP Write = 0x{rap:X4}", Logger.LogLevel.Device);
                        break;

                    default:
                        if (LogOn) Logger.Log($"LANCE Write to unknown register 0x{regAddress:X2}", Logger.LogLevel.Device);
                        break;
                }
            }
        }

        private ushort ReadCSR(ushort csrNumber)
        {
            if (csrNumber >= csr.Length)
                return 0;

            // CSR0 interrupt bits (RINT, TINT, IDON, etc) are write-1-to-clear, not read-to-clear
            return csr[csrNumber];
        }

        /// <summary>
        /// Read a logical CSR as a 16-bit word, side-effect free — powers the Cli
        /// <c>chip.ireg</c> browser (<see cref="IIndirectRegisterFile"/>). CSR
        /// reads are not read-to-clear, so this just returns the stored value.
        /// Single channel, so <paramref name="channel"/> must be 0.
        /// </summary>
        /// <param name="channel">Must be 0 (single-bank chip).</param>
        /// <param name="registerIndex">CSR index 0..3 (see <see cref="CSRAddress"/>).</param>
        /// <returns>The 16-bit CSR value, or 0 for out-of-range indices.</returns>
        public ushort PeekIndirectRegister16(int channel, int registerIndex)
        {
            if (channel != 0 || registerIndex < 0 || registerIndex >= csr.Length)
                return 0;
            return csr[registerIndex];
        }

        /// <summary>
        /// Byte view of <see cref="PeekIndirectRegister16"/> (low byte). The CSRs
        /// are 16-bit; tooling that honours
        /// <see cref="ChipIndirectRegisterMapAttribute.RegisterWidthBytes"/> = 2
        /// calls the 16-bit variant instead.
        /// </summary>
        /// <param name="channel">Must be 0.</param>
        /// <param name="registerIndex">CSR index 0..3.</param>
        /// <returns>Low byte of the CSR.</returns>
        public byte PeekIndirectRegister(int channel, int registerIndex)
            => (byte)(PeekIndirectRegister16(channel, registerIndex) & 0xFF);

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
                        if (LogOn) Logger.Log($"LANCE Init Block Address Low = 0x{value:X4}", Logger.LogLevel.Device);
                    }
                    break;

                case 2: // CSR2 - Init Block Address High
                        // Only writable when STOP is set
                    if ((csr[0] & (ushort)CSR0Flags.STOP) != 0)
                    {
                        csr[2] = value;
                        initBlockAddress = (initBlockAddress & 0x0000FFFF) | ((uint)value << 16);
                        if (LogOn) Logger.Log($"LANCE Init Block Address High = 0x{value:X4}, Full Address = 0x{initBlockAddress:X8}", Logger.LogLevel.Device);
                    }
                    break;

                case 3: // CSR3 - Interrupt Masks and Deferral Control
                        // Only writable when STOP is set, and masked to low 3 bits
                    if ((csr[0] & (ushort)CSR0Flags.STOP) != 0)
                    {
                        csr[3] = (ushort)(value & 0x0007);  // CSR3_MASK
                        if (LogOn) Logger.Log($"LANCE CSR3 (Interrupt Masks) = 0x{csr[3]:X4}", Logger.LogLevel.Device);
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

            // Address 0 is an address like any other: the chip has no "not programmed" state, it
            // reads the init block where CSR1 and CSR2 point. A host that puts the block at the
            // bottom of the window its DMA hardware adds the top byte to (the SPARCstation LX
            // puts it at the start of its I/O buffer area) programs 0 here.

            // Read 12 words (24 bytes) of initialization block
            ushort[] initBlock = new ushort[12];
            for (int i = 0; i < 12; i++)
                initBlock[i] = DmaReadWord(initAddr + (uint)(i * 2));

            if (_busTimedOut)
            {
                // INIT clears STOP; without the whole block the parameters are not taken and IDON,
                // "the C-LANCE has read the Initialization Block", does not come (17881B pages 21, 22).
                csr[0] |= (ushort)CSR0Flags.INIT;
                csr[0] &= unchecked((ushort)~(ushort)CSR0Flags.STOP);
                return;
            }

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

            if (LogOn) Logger.Log($"LANCE Initialized: mode=0x{(ushort)mode:X4} MAC={physicalAddress[0]:X2}:{physicalAddress[1]:X2}:{physicalAddress[2]:X2}:{physicalAddress[3]:X2}:{physicalAddress[4]:X2}:{physicalAddress[5]:X2}", Logger.LogLevel.Device);
            if (LogOn) Logger.Log($"LANCE RX ring=0x{rxRingBase:X6} ({(rxRingMask + 1)} entries) TX ring=0x{txRingBase:X6} ({(txRingMask + 1)} entries)", Logger.LogLevel.Device);
            if (LogOn) Logger.Log($"LANCE CSR3=0x{csr[3]:X4} BSWP={(csr[3] & 0x04) != 0} LADRF=0x{logicalAddressFilter:X16}", Logger.LogLevel.Device);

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

            // Initial TX scan after start (per TME: sets CALLOUT_TRANSMIT_SCAN on start); the
            // 1.6 ms poll runs from here.
            _txPollPending = true;
            _txPollCountdown = TxPollIntervalTicks;

            if (LogOn) Logger.Log($"LANCE Started - RX={(receiverEnabled ? "ON" : "OFF")} TX={(transmitterEnabled ? "ON" : "OFF")}", Logger.LogLevel.Device);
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
        /// Poll for transmit descriptors and process them.
        /// </summary>
        public void TransmitPoll()
        {
            // Clear transmit demand UNCONDITIONALLY: per the Am7990 datasheet TDMD is
            // "cleared by internal logic" once the poll runs - the demand is consumed even
            // when the transmitter is off (TXON=0, e.g. chip still stopped), in which case
            // there is simply nothing to do. Clearing only inside the TXON branch (the old
            // code) left TDMD stuck at 1 on a stopped chip, failing the self-clear the
            // datasheet promises (Test_LANCE_TDMD_TransmitDemand).
            //
            // Am79C90 data sheet (AMD, publication 17881), CSR0 bit 03: "TDMD is WRITE WITH
            // ONE ONLY and is cleared by the microcode after it is used. ... It is also
            // cleared by RESET or by setting the STOP bit."
            csr[0] &= unchecked((ushort)~(ushort)CSR0Flags.TDMD);

            // Check transmitter enabled
            if ((csr[0] & (ushort)CSR0Flags.TXON) != 0)
            {
                if (DmaIn == null || DmaOut == null)
                    return;

                // Read transmit descriptor TMD1
                uint ringAddr = (txRingBase + ((uint)txRingPos << 3)) & 0xFFFFF8;
                txMd[1] = DmaReadWord(ringAddr | 2);

                // Only log when there's something to transmit (OWN=1)
                if (LogOn && (txMd[1] & (ushort)TMD1Flags.OWN) != 0)
                    Logger.Log($"LANCE TX poll: ring[{txRingPos}] addr=0x{ringAddr:X6} tmd1=0x{txMd[1]:X4} STP={(txMd[1] & 0x0200) != 0}", Logger.LogLevel.Device);

                // Check ownership
                if ((txMd[1] & (ushort)TMD1Flags.OWN) != 0)
                {
                    // Check for start of packet
                    if ((txMd[1] & (ushort)TMD1Flags.STP) == 0)
                    {
                        Logger.Log($"LANCE TX: no STP on OWN descriptor, clearing OWN and advancing", Logger.LogLevel.Device);
                        // Clear ownership and advance ring
                        DmaWriteWord(ringAddr | 2, (ushort)(txMd[1] & ~(ushort)TMD1Flags.OWN));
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
                if (LogOn) Logger.Log($"LANCE receive loopback packet length {loopbackLength}", Logger.LogLevel.Device);
                _inLoopbackReceive = true;
                int result = ReceivePacket(loopbackBuffer, loopbackLength);
                _inLoopbackReceive = false;
                loopbackLength = 0;
                ReceiveComplete(result);
            }
        }

        private const int FcsBytes = 4;

        // A guest may chain as many buffers of 4096 bytes as its ring has entries.
        private static void MakeRoom(ref byte[] buffer, int length)
        {
            if (buffer.Length < length)
            {
                Array.Resize(ref buffer, Math.Max(length, 2 * buffer.Length));
            }
        }

        /// <summary>
        /// Transmit a packet by reading from TX ring descriptors.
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
                txMd[0] = DmaReadWord(ringAddr | 0);
                txMd[2] = DmaReadWord(ringAddr | 4);
                txMd[3] = 0;

                uint bufAddr = ((uint)(txMd[1] & (ushort)TMD1Flags.HADR) << 16) | txMd[0];
                int bufLen = GetBufferLength(txMd[2]);

                if (LogOn) Logger.Log($"LANCE TX: tmd0=0x{txMd[0]:X4} tmd1=0x{txMd[1]:X4} tmd2=0x{txMd[2]:X4} bufAddr=0x{bufAddr:X6} bufLen={bufLen} ENP={(txMd[1] & 0x0100) != 0}", Logger.LogLevel.Device);

                // Clear ownership
                txMd[1] &= unchecked((ushort)~(ushort)TMD1Flags.OWN);

                if (bufLen == 0)
                {
                    Logger.Log("LANCE TX: zero-length buffer, skipping", Logger.LogLevel.Device);
                    DmaWriteWord(ringAddr | 2, txMd[1]);
                    txRingPos = (byte)((txRingPos + 1) & txRingMask);
                    return;
                }

                // Read packet data from memory
                MakeRoom(ref packetBuffer, length + bufLen + FcsBytes);
                DmaReadBuffer(bufAddr, packetBuffer, length, bufLen);
                length += bufLen;

                // Check for end of packet
                if ((txMd[1] & (ushort)TMD1Flags.ENP) == 0)
                {
                    // Need to chain to next descriptor
                    byte nextRingPos = (byte)((txRingPos + 1) & txRingMask);
                    uint nextRingAddr = (txRingBase + ((uint)nextRingPos << 3)) & 0xFFFFF8;
                    ushort nextTmd1 = DmaReadWord(nextRingAddr | 2);

                    if ((nextTmd1 & (ushort)TMD1Flags.OWN) != 0)
                    {
                        // Update current descriptor
                        DmaWriteWord(ringAddr | 2, txMd[1]);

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
                        DmaWriteWord(ringAddr | 6, txMd[3]);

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

            if (_busTimedOut)
            {
                // The transmitter is off: nothing goes on the wire and the ring stays where it is.
                return;
            }

            // The frame length before the 4-byte FCS is appended below: what the transmit event
            // carries when TransmitEventIncludesFcs is off (see that property for why).
            int wireLength = length;

            // Append FCS if needed
            if (appendFcs && length > 0)
            {
                uint crc = EthernetFcs.Compute(new ReadOnlySpan<byte>(packetBuffer, 0, length));
                packetBuffer[length++] = (byte)crc;
                packetBuffer[length++] = (byte)(crc >> 8);
                packetBuffer[length++] = (byte)(crc >> 16);
                packetBuffer[length++] = (byte)(crc >> 24);
            }

            // BABL "will be set after 1519 bytes have been transmitted, excluding preamble and start
            // frame delimiter; the C-LANCE will continue to transmit until the whole packet is
            // transmitted" (data sheet 17881B, CSR0 bit 14). So the check bytes count, and the long
            // packet goes out.
            if (length > 1518)
            {
                csr[0] |= (ushort)(CSR0Flags.ERR | CSR0Flags.BABL);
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
                MakeRoom(ref loopbackBuffer, length);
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
                // Log packet header before sending (sentLength = the length the transmit event carries)
                int sentLength = TransmitEventIncludesFcs ? length : wireLength;
                if (sentLength >= 14)
                {
                    if (LogOn) Logger.Log($"LANCE TX packet: {sentLength} bytes dst={packetBuffer[0]:X2}:{packetBuffer[1]:X2}:{packetBuffer[2]:X2}:{packetBuffer[3]:X2}:{packetBuffer[4]:X2}:{packetBuffer[5]:X2} src={packetBuffer[6]:X2}:{packetBuffer[7]:X2}:{packetBuffer[8]:X2}:{packetBuffer[9]:X2}:{packetBuffer[10]:X2}:{packetBuffer[11]:X2} type=0x{packetBuffer[12]:X2}{packetBuffer[13]:X2}", Logger.LogLevel.Device);
                }
                // Send packet via callback
                OnPacketTransmit?.Invoke(packetBuffer, sentLength);
            }

            TransmitComplete(length);
        }

        /// <summary>
        /// Complete transmit operation - update descriptor and generate interrupt.
        /// </summary>
        /// <param name="result">
        /// Positive = bytes transmitted successfully;
        /// <c>-2</c> = invalid loopback packet;
        /// <c>-1</c> = forced collision;
        /// <c>0</c> = failure to transmit (loss of carrier).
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
                    DmaWriteWord(ringAddr | 6, txMd[3]);
                    break;

                case 0: // Failure to transmit (loss of carrier)
                    txMd[1] |= (ushort)TMD1Flags.ERR;
                    txMd[3] |= (ushort)TMD3Flags.LCAR;
                    DmaWriteWord(ringAddr | 6, txMd[3]);
                    break;
            }

            if (LogOn) Logger.Log($"LANCE transmit complete tmd1=0x{txMd[1]:X4} tmd3=0x{txMd[3]:X4}", Logger.LogLevel.Device);

            // Update the final descriptor
            DmaWriteWord(ringAddr | 2, txMd[1]);
            if (_busTimedOut)
            {
                return;
            }

            // Advance ring
            txRingPos = (byte)((txRingPos + 1) & txRingMask);

            // Generate transmit interrupt
            csr[0] |= (ushort)(CSR0Flags.TINT | CSR0Flags.INTR);
            CheckInterrupts();
        }

        #region Receive Processing

        /// <summary>
        /// Receive a packet from the network.
        /// </summary>
        /// <param name="buffer">Packet data including FCS.</param>
        /// <param name="length">Packet length including FCS.</param>
        /// <returns>Number of bytes received, <c>-1</c> if filtered/disabled, <c>-2</c> if missed.</returns>
        public int ReceivePacket(byte[] buffer, int length)
        {
            // Discard external packets in internal loopback mode
            if (!_inLoopbackReceive && (mode & ModeFlags.LOOP) != 0 && (mode & ModeFlags.INTL) != 0)
                return 0;

            // Check receiver enabled
            if ((csr[0] & (ushort)CSR0Flags.RXON) == 0)
            {
                if (LogOn) Logger.Log($"LANCE RX: dropped {length} bytes (RXON=0)", Logger.LogLevel.Device);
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
                    return -1; // Filtered — don't log (too noisy on live network)
                }
            }

            // Only log packets that pass the filter (these are the interesting ones)
            if (length >= 14)
            {
                if (LogOn) Logger.Log($"LANCE RX accepted: {length} bytes dst={buffer[0]:X2}:{buffer[1]:X2}:{buffer[2]:X2}:{buffer[3]:X2}:{buffer[4]:X2}:{buffer[5]:X2} src={buffer[6]:X2}:{buffer[7]:X2}:{buffer[8]:X2}:{buffer[9]:X2}:{buffer[10]:X2}:{buffer[11]:X2} type=0x{buffer[12]:X2}{buffer[13]:X2}", Logger.LogLevel.Device);
            }

            // Read receive descriptor RMD1
            uint ringAddr = (rxRingBase + ((uint)rxRingPos << 3)) & 0xFFFFF8;
            rxMd[1] = DmaReadWord(ringAddr | 2);
            if (_busTimedOut)
            {
                return -1;
            }

            if (LogOn) Logger.Log($"LANCE RX: ring[{rxRingPos}] addr=0x{ringAddr:X6} rmd1=0x{rxMd[1]:X4} OWN={(rxMd[1] & 0x8000) != 0}", Logger.LogLevel.Device);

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
                rxMd[0] = DmaReadWord(ringAddr | 0);
                rxMd[2] = DmaReadWord(ringAddr | 4);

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
                    ushort nextRmd1 = DmaReadWord(nextRingAddr | 2);

                    if ((nextRmd1 & (ushort)RMD1Flags.OWN) != 0)
                    {
                        // Update current descriptor
                        DmaWriteWord(ringAddr | 2, rxMd[1]);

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

            if (_busTimedOut)
            {
                return -1;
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
        /// Complete receive operation - update descriptor and generate interrupt.
        /// </summary>
        /// <param name="result">
        /// Same convention as <see cref="ReceivePacket"/>: positive bytes
        /// received, <c>-2</c> for missed (MISS interrupt only).
        /// </param>
        public void ReceiveComplete(int result)
        {
            if (DmaOut == null)
                return;

            if (LogOn) Logger.Log($"LANCE RX complete: result={result} ring[{rxRingPos}] rmd1=0x{rxMd[1]:X4}", Logger.LogLevel.Device);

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
            DmaWriteWord(ringAddr | 2, rxMd[1]);

            // Write message byte count to RMD3 (if no error). MCNT is the number of bytes
            // received, and the frame already holds its 4-byte FCS: the transmitter appends it
            // in loopback, and EnqueueReceivedPacket appends it to a host frame, which arrives
            // without one. The SS1+ PROM's internal loopback test (ROM Rev. 1.3) sends 32 bytes
            // with the FCS appended and requires MCNT == 36 ("Wrong packet length; expected 36").
            // Until 2026-10-29 this added 4 again, so a loopback frame read 40 here.
            if ((rxMd[1] & (ushort)RMD1Flags.ERR) == 0)
                DmaWriteWord(ringAddr | 6, (ushort)(result & (ushort)RMD3Flags.MCNT));
            else
                DmaWriteWord(ringAddr | 6, 0);
            if (_busTimedOut)
            {
                return;
            }

            // Advance ring
            rxRingPos = (byte)((rxRingPos + 1) & rxRingMask);

            // Generate receive interrupt
            csr[0] |= (ushort)(CSR0Flags.RINT | CSR0Flags.INTR);
            CheckInterrupts();
        }

        /// <summary>
        /// Address filter - check if packet should be accepted.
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

                // Multicast: standard Ethernet FCS CRC-32 of the 6-byte
                // destination, top 6 bits index into the 64-bit LADRF.
                //
                // VERIFIED vs the actual consumer (2026-05-27): the SunOS/Sun-3
                // `le` driver is NetBSD `sys/dev/ic/lance.c:lance_setladrf`,
                // which does:
                //     crc = ether_crc32_le(addr, 6);   // == our Crc32 (poly 0xEDB88320)
                //     crc >>= 26;                       // index 0..63
                //     af[crc >> 4] |= 1 << (crc & 0xf); // SETS linear bit (crc>>26)
                // and our init-block parse assembles `logicalAddressFilter` so
                // that af[0]→bits0-15 … af[3]→bits48-63 (same as the driver).
                // So checking bit (crc>>26) here matches the bit the driver set.
                //
                // NOTE: MAME's am79c90.cpp:857 checks `BIT(filter, 63-(crc>>26))`
                // with an IDENTICAL filter assembly — i.e. MAME DIVERGES from the
                // BSD/SunOS driver here. We deliberately follow the real driver,
                // not MAME, so Sun-3 multicast reception works. Do NOT "fix" this
                // to match MAME without re-checking against a SunOS multi-user
                // multicast runtime test.
                uint crc = EthernetFcs.Compute(new ReadOnlySpan<byte>(buffer, 0, 6));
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

        // "When a Memory Error is detected, the receiver and transmitter are turned off (CSR0,
        // TXON = 0, RXON = 0) and an interrupt is generated if INEA = 1" (17881B page 21).
        private void SetMemoryError()
        {
            csr[0] |= (ushort)(CSR0Flags.MERR | CSR0Flags.ERR);
            csr[0] &= unchecked((ushort)~(ushort)(CSR0Flags.RXON | CSR0Flags.TXON));
            receiverEnabled = false;
            transmitterEnabled = false;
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

        // Public methods for testing and simulation

        /// <summary>
        /// Test helper — simulate a packet arriving on the wire by raising a
        /// receive interrupt. Only effective when the receiver is enabled.
        /// </summary>
        public void SimulatePacketReceived()
        {
            if (receiverEnabled)
            {
                Logger.Log("LANCE Simulated packet received", Logger.LogLevel.Device);
                SetReceiveInterrupt();
            }
        }

        /// <summary>
        /// Test helper — assert a memory-error condition.
        /// </summary>
        public void SimulateMemoryError()
        {
            Logger.Log("LANCE Simulated memory error", Logger.LogLevel.Device);
            SetMemoryError();
        }

        // For PLANC network test integration

        /// <summary>
        /// Drive one of the PLANC network self-test sub-modes.
        /// </summary>
        /// <param name="testMode">
        /// Test sub-mode (1=loopback, 5=receive, 6=transmit, 7=full duplex).
        /// </param>
        public void ProcessNetworkTest(int testMode)
        {
            if (LogOn) Logger.Log($"LANCE Processing network test mode {testMode}", Logger.LogLevel.Device);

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
        /// Copies the station address the guest loaded (the init block's PADR). All zeros until the guest has
        /// loaded one. Used by the machine's Ethernet manager to tell a backend that filters by
        /// card address which unicast frames are this card's before the card has sent anything.
        /// </summary>
        /// <param name="address">Receives the 6-byte address.</param>
        /// <returns><c>true</c> when the address is not all zeros.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="address"/> is shorter than 6 bytes.</exception>
        public bool CopyPhysicalAddress(Span<byte> address)
        {
            if (address.Length < 6)
            {
                throw new ArgumentException("A station address is 6 bytes.", nameof(address));
            }
            physicalAddress.AsSpan().CopyTo(address);
            for (int i = 0; i < 6; i++)
            {
                if (address[i] != 0)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Enqueue a packet for RX processing on the emulator thread.
        /// </summary>
        /// <remarks>
        /// Called from the pcap capture thread — must be thread-safe. The
        /// actual ReceivePacket/ReceiveComplete runs in <see cref="Tick"/>.
        ///
        /// Host networks hand over a frame without its FCS. The frame on the
        /// wire carries one, and the chip stores it in the receive buffer and
        /// counts it in MCNT, so the FCS is computed and appended here.
        /// </remarks>
        /// <param name="data">
        /// The frame as the host network delivers it, without the FCS.
        /// </param>
        /// <param name="length">
        /// Number of bytes of <paramref name="data"/> to take.
        /// </param>
        public void EnqueueReceivedPacket(byte[] data, int length)
        {
            lock (_rxQueueLock)
            {
                if (_rxQueueCount >= _rxQueue.Length)
                {
                    Logger.Log("LANCE RX queue full, dropping packet", Logger.LogLevel.Device);
                    return;
                }
                byte[] copy = new byte[length + 4];
                Array.Copy(data, 0, copy, 0, length);
                uint fcs = EthernetFcs.Compute(new ReadOnlySpan<byte>(copy, 0, length));
                copy[length] = (byte)fcs;
                copy[length + 1] = (byte)(fcs >> 8);
                copy[length + 2] = (byte)(fcs >> 16);
                copy[length + 3] = (byte)(fcs >> 24);
                _rxQueue[_rxQueueHead] = copy;
                _rxQueueLengths[_rxQueueHead] = length + 4;
                _rxQueueHead = (_rxQueueHead + 1) & (_rxQueue.Length - 1);
                _rxQueueCount++;
            }
            // After the count: the chip, once awake, must find the frame.
            _hostWake?.Invoke();

            // Debug/decode hook: raw inbound frame (fired outside the lock).
            OnPacketReceive?.Invoke(data, length);
        }

        internal void ClearInterrupt()
        {
            csr[0] = (ushort)(csr[0] & (ushort)~CSR0Flags.INTR);
        }

        #region DMA Buffer Operations

        // One single word transfer on its own bus mastership (data sheet, "Single Word DMA
        // Transfer"): the initialization block and the descriptor rings.
        private ushort DmaReadWord(uint address)
        {
            if (_busTimedOut)
            {
                return 0;
            }
            DmaHoldBegin?.Invoke();
            ushort word = DmaIn!(address);
            DmaHoldEnd?.Invoke();
            return word;
        }

        private void DmaWriteWord(uint address, ushort data)
        {
            if (_busTimedOut)
            {
                return;
            }
            DmaHoldBegin?.Invoke();
            DmaOut!(address, data);
            DmaHoldEnd?.Invoke();
        }

        // A burst is 8 word transfers per bus request (data sheet, "Burst Mode DMA"). The chip
        // takes the bus again for the next 8 words, so a hold is opened every 8th word.
        private const int BurstWords = 8;

        /// <summary>
        /// Read bytes from memory via DMA (word-based with byte-swap support).
        /// </summary>
        private void DmaReadBuffer(uint address, byte[] buffer, int offset, int length)
        {
            if (DmaIn == null) return;

            bool byteSwap = (csr[3] & (ushort)CSR3Flags.BSWP) != 0;
            int pos = offset;
            uint addr = address;
            int burst = 0;

            // Handle odd address start
            if ((addr & 1) != 0)
            {
                ushort word = BurstRead(addr & ~1u, ref burst);
                buffer[pos++] = byteSwap ? (byte)(word & 0xFF) : (byte)(word >> 8);
                addr++;
                length--;
            }

            // Word loop
            while (length > 1)
            {
                ushort word = BurstRead(addr, ref burst);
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
                ushort word = BurstRead(addr, ref burst);
                buffer[pos] = byteSwap ? (byte)(word >> 8) : (byte)(word & 0xFF);
            }
            BurstEnd(ref burst);
        }

        /// <summary>
        /// Write bytes to memory via DMA (word-based with byte-swap support).
        /// </summary>
        private void DmaWriteBuffer(uint address, byte[] buffer, int offset, int length)
        {
            if (DmaOut == null) return;

            bool byteSwap = (csr[3] & (ushort)CSR3Flags.BSWP) != 0;
            int pos = offset;
            uint addr = address;
            int burst = 0;

            // Handle odd address start
            if ((addr & 1) != 0)
            {
                ushort word = byteSwap ? buffer[pos] : (ushort)(buffer[pos] << 8);
                BurstWrite(addr & ~1u, word, ref burst);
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
                BurstWrite(addr, word, ref burst);
                pos += 2;
                addr += 2;
                length -= 2;
            }

            // Trailing byte
            if (length > 0)
            {
                ushort word = byteSwap ? (ushort)(buffer[pos] << 8) : buffer[pos];
                BurstWrite(addr, word, ref burst);
            }
            BurstEnd(ref burst);
        }

        private ushort BurstRead(uint address, ref int burst)
        {
            if (_busTimedOut)
            {
                return 0;
            }
            if (burst == 0)
            {
                DmaHoldBegin?.Invoke();
            }
            ushort word = DmaIn!(address);
            if (++burst == BurstWords)
            {
                BurstEnd(ref burst);
            }
            return word;
        }

        private void BurstWrite(uint address, ushort data, ref int burst)
        {
            if (_busTimedOut)
            {
                return;
            }
            if (burst == 0)
            {
                DmaHoldBegin?.Invoke();
            }
            DmaOut!(address, data);
            if (++burst == BurstWords)
            {
                BurstEnd(ref burst);
            }
        }

        private void BurstEnd(ref int burst)
        {
            if (burst != 0)
            {
                DmaHoldEnd?.Invoke();
                burst = 0;
            }
        }

        /// <summary>
        /// Get buffer length from TMD2/RMD2 (2's complement encoding).
        /// </summary>
        private static int GetBufferLength(ushort data)
        {
            if (data == 0xF000) return 4096;
            return -((short)(0xF000 | data));
        }

        #endregion

        #region CRC32 Calculation

        // FCS residue constant for CRC verification
        private const uint FCS_RESIDUE = 0xDEBB20E3;

        #endregion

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
        /// True when <paramref name="address"/> falls within the chip's mapped
        /// register window (<see cref="StartAddress"/>..<see cref="EndAddress"/>).
        /// </summary>
        public bool IsMappedAddress(uint address)
        {
            return address >= _startAddress && address <= EndAddress;
        }

        /// <summary>
        /// Bus-facing read; forwards to <see cref="Read(uint)"/>.
        /// </summary>
        public byte ReadByte(uint address) => Read(address);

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
        public byte PeekByte(uint address) => ReadImpl(address);

        /// <summary>
        /// Bus-facing write; forwards to <see cref="Write(uint, byte)"/>.
        /// </summary>
        public void WriteByte(uint address, byte value) => Write(address, value);
    }
}

// =============================================================================
// Known limitations / legacy preservation notes
// =============================================================================
//
// The following items were observed during the port from Emulated.HW. All are
// preserved verbatim — none are fixed here.
//
// 1. IDebugChip and the [Register] / [BitField] attributes from the legacy
//    Emulated.HW.Common.Chips namespace are NOT ported. The new NuGet stack
//    uses a different debugger reflection surface; the original CSR0 /
//    CSR3 BitField metadata is therefore lost. The chip itself behaves
//    identically — only the debug-UI introspection metadata is absent.
//
// 2. Read() and Write() pass the full bus address straight through to the
//    legacy decode logic (which subtracts _startAddress, applies EF00xx /
//    EF01xx mirroring and folds odd / even into a 16-bit register). The
//    IMemoryDevice.ReadByte / WriteByte facade does NOT subtract the base
//    address first — it forwards verbatim — because the legacy Read() /
//    Write() already do that subtraction internally. Changing this would
//    break the legacy semantics.
//
// 3. The chip exposes the LANCERegisters / CSR enums as INTERNAL. Tests
//    encode register values numerically. This matches the legacy emulator,
//    where the same enums were file-private.
//
// 4. Reset() is called from the constructor AND from STOP writes. The Stop
//    path is the legacy "device reset" code in WriteCSR0 — preserved as is.
//
// 5. CSR1 / CSR2 / CSR3 are only writable while CSR0.STOP is set. Writing
//    them otherwise is silently dropped. Datasheet behaviour, but easy to
//    miss when stepping through guest code.
//
// 6. Tick() merged the legacy Clock() RX-drain and TX-poll into the
//    scheduler-driven entry point. The chip no longer takes an
//    InterruptInfo parameter — the LANCE never inspected it in the legacy
//    code, so dropping it is behaviour-neutral.
//
// 7. CRC verification on RX is intentionally disabled (see comment in
//    ReceivePacket). pcap / TAP backends typically deliver frames with the
//    FCS already stripped or replaced; the legacy code accepts whatever
//    arrives.
//
// 8. Babble is set for more than 1518 bytes with the appended FCS counted
//    (data sheet 17881B, CSR0 bit 14). Until 2026-12-28 the FCS was not
//    counted.
//
// 9. The internal RX queue is a 128-entry power-of-two ring. A frame is taken
//    from it when the cable is free (10 megabits per second). If the host
//    network feeds packets faster than that for long, additional packets
//    are dropped with a debug log message. The legacy code did not have a
//    flow-control hook for this.
//
// 10. _txPollPending only auto-clears when TXON is set and DmaIn/DmaOut are
//     wired. A start-without-DMA sequence will keep the flag stuck.
//     Preserved verbatim — Sun-3 / ND wiring always supplies the callbacks
//     before STRT.
