//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using static RetroCore.Chips.Intel.Intel82586Regs;

namespace RetroCore.Chips.Intel
{
    /// <summary>
    /// Intel 82586 LAN Coprocessor — command-driven Ethernet controller.
    /// </summary>
    /// <remarks>
    /// Command-driven coprocessor — no CPU-visible registers. All communication
    /// with the host CPU happens via shared memory data structures
    /// (SCP → ISCP → SCB → CB/RFD/RBD chains). The CPU pokes the chip with two
    /// signals only: Channel Attention (CA) and RESET. Bus access is performed
    /// by the chip itself through external DMA (little-endian 16-bit,
    /// 24-bit addresses).
    ///
    /// Reference: TME tme-0.8/ic/i825x6.c, i825x6reg.h.
    ///
    /// The class also implements <see cref="IMemoryDevice"/> so it can be wired
    /// through <c>MachineBuilder.AttachMemoryDevice</c>. A small 2-byte command
    /// window is exposed at the chip's base address — writes to byte 0 pulse
    /// Channel Attention, writes to byte 1 drive the RESET signal. Real
    /// hardware uses a separate bridge chip (e.g. Sun OBIE) for this; the
    /// minimal window keeps the Intel silicon usable on its own.
    /// </remarks>
    [Chip(0,
        Name = "i82586",
        Description = "LAN Coprocessor — DMA-driven Ethernet MAC with shared-memory command interface",
        Manufacturer = "Intel",
        PartNumber = "82586",
        Year = 1982)]
    [ChipRegisterMap(typeof(Intel82586Strobe))]
    public class Intel82586 : ChipBase, IMemoryDevice
    {
        // ── Delegates ─────────────────────────────────────────────────────

        /// <summary>
        /// Reads one little-endian 16-bit word from the shared address space.
        /// </summary>
        /// <param name="address">24-bit DMA address.</param>
        /// <returns>Word at the given address (little-endian).</returns>
        public delegate ushort DmaRead16Delegate(uint address);

        /// <summary>
        /// Writes one little-endian 16-bit word into the shared address space.
        /// </summary>
        /// <param name="address">24-bit DMA address.</param>
        /// <param name="value">Word to write (little-endian).</param>
        public delegate void DmaWrite16Delegate(uint address, ushort value);

        /// <summary>
        /// Raised when the chip drives its interrupt pin.
        /// </summary>
        /// <param name="asserted">
        /// True when the interrupt line is now asserted, false when negated.
        /// </param>
        public delegate void InterruptDelegate(bool asserted);

        /// <summary>
        /// Raised when the chip has assembled a complete frame to transmit.
        /// </summary>
        /// <param name="packet">Frame buffer (length-prefixed by <paramref name="length"/>).</param>
        /// <param name="length">Number of valid bytes in <paramref name="packet"/>.</param>
        public delegate void PacketTransmitDelegate(byte[] packet, int length);

        // ── DMA access ────────────────────────────────────────────────────

        /// <summary>
        /// 16-bit DMA read hook supplied by the host bridge.
        /// </summary>
        public DmaRead16Delegate? DmaRead;

        /// <summary>
        /// 16-bit DMA write hook supplied by the host bridge.
        /// </summary>
        public DmaWrite16Delegate? DmaWrite;

        // ── Signals ───────────────────────────────────────────────────────

        /// <summary>
        /// Fires when the chip asserts or negates its interrupt line.
        /// </summary>
        public event InterruptDelegate? OnInterrupt;

        /// <summary>
        /// Fires once per outbound frame after the chip has gathered it from
        /// the TBD chain.
        /// </summary>
        public event PacketTransmitDelegate? OnPacketTransmit;

        // ── State ─────────────────────────────────────────────────────────
        uint _scbBase;
        uint _scbAddress;
        ushort _scbStatus;   // cached SCB status word
        ushort _cusState;    // CUS_IDLE / CUS_ACTIVE / CUS_SUSPENDED
        ushort _rusState;    // RUS_IDLE / RUS_READY / RUS_SUSPENDED / RUS_NO_RESOURCES
        uint _cuAddress;     // current CB address
        uint _ruAddress;     // current RFD address
        bool _isReset = true;
        bool _irqState;

        // ── Configuration (from CONFIGURE command) ──
        byte[] _macAddress = new byte[6];
        bool _promiscuous;
        bool _allocMode;  // AL-LOC bit: 0 = header in RFD, 1 = header in RBD

        // ── Error counters ──
        ushort _errorsCrc;
        ushort _errorsAlign;
        ushort _errorsResource;
        ushort _errorsOverrun;

        // ── IMemoryDevice surface ──
        readonly uint _startAddress;
        readonly uint _length;
        ushort _memoryType;

        /// <summary>
        /// Create an Intel 82586 LAN coprocessor.
        /// </summary>
        /// <param name="startAddress">
        /// Optional physical base address for the <see cref="IMemoryDevice"/>
        /// command-strobe window. Defaults to <c>0</c> when only the
        /// signal-driven surface (<see cref="SignalCA"/>, <see cref="SignalReset"/>)
        /// is used by the host bridge.
        /// </param>
        /// <param name="length">
        /// Length of the strobe window in bytes. Defaults to <c>2</c> (offset 0 =
        /// Channel Attention strobe, offset 1 = RESET strobe).
        /// </param>
        /// <param name="name">
        /// Human-readable instance label exposed via <see cref="ChipBase.Name"/>.
        /// </param>
        public Intel82586(uint startAddress = 0, uint length = 2, string name = "Intel 82586")
        {
            Name = name;
            _startAddress = startAddress;
            _length = length;
            Reset();
        }

        /// <summary>
        /// The chip's configured MAC address (set by the IA-SETUP command).
        /// </summary>
        public ReadOnlySpan<byte> MacAddress => _macAddress;

        /// <summary>
        /// True when the chip is in promiscuous mode (set by CONFIGURE).
        /// </summary>
        public bool Promiscuous => _promiscuous;

        /// <summary>
        /// Reset the chip to its power-on state — clears SCB tracking, error
        /// counters and configuration, and re-arms the first-CA initialisation
        /// path.
        /// </summary>
        public override void Reset()
        {
            _scbBase = 0;
            _scbAddress = 0;
            _scbStatus = 0;
            _cusState = CUS_IDLE;
            _rusState = RUS_IDLE;
            _cuAddress = 0;
            _ruAddress = 0;
            _isReset = true;
            _promiscuous = false;
            _allocMode = false;
            _errorsCrc = 0;
            _errorsAlign = 0;
            _errorsResource = 0;
            _errorsOverrun = 0;
            SetInterrupt(false);
        }

        // ══════════════════════════════════════════════════════════════════
        //  Signal inputs (from OBIE board)
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Drive the RESET signal. Asserting resets the chip to power-on
        /// state; negating has no immediate effect.
        /// </summary>
        /// <param name="asserted">True to assert RESET, false to negate.</param>
        public void SignalReset(bool asserted)
        {
            if (asserted) Reset();
        }

        /// <summary>
        /// Pulse Channel Attention — triggers either the one-shot init sequence
        /// (first CA after reset) or processing of the next SCB command word.
        /// </summary>
        public void SignalCA()
        {
            if (DmaRead == null || DmaWrite == null) return;

            if (_isReset)
            {
                DoInitialize();
                return;
            }

            // Read SCB command word
            ushort cmd = DmaRead(_scbAddress + SCB_COMMAND);

            // Software RESET via SCB command
            if ((cmd & SCB_RESET) != 0)
            {
                Reset();
                return;
            }

            // ACK bits — clear corresponding status bits
            _scbStatus &= (ushort)~(cmd & SCB_EVENTS);

            // Process CUC (Command Unit Command)
            switch (cmd & CUC_MASK)
            {
                case CUC_START:
                    ushort cblOffset = DmaRead(_scbAddress + SCB_CBL_OFFSET);
                    _cuAddress = (_scbBase + cblOffset) & 0xFFFFFF;
                    _cusState = CUS_ACTIVE;
                    break;
                case CUC_RESUME:
                    if (_cusState == CUS_SUSPENDED)
                        _cusState = CUS_ACTIVE;
                    break;
                case CUC_SUSPEND:
                    _cusState = CUS_SUSPENDED;
                    break;
                case CUC_ABORT:
                    _cusState = CUS_IDLE;
                    _scbStatus |= SCB_CNA;
                    break;
            }

            // Process RUC (Receive Unit Command)
            switch (cmd & RUC_MASK)
            {
                case RUC_START:
                    ushort rfaOffset = DmaRead(_scbAddress + SCB_RFA_OFFSET);
                    _ruAddress = (_scbBase + rfaOffset) & 0xFFFFFF;
                    _rusState = RUS_READY;
                    break;
                case RUC_RESUME:
                    if (_rusState == RUS_SUSPENDED)
                        _rusState = RUS_READY;
                    break;
                case RUC_SUSPEND:
                    _rusState = RUS_SUSPENDED;
                    break;
                case RUC_ABORT:
                    _rusState = RUS_IDLE;
                    break;
            }

            // Clear SCB command word (chip consumed it)
            DmaWrite(_scbAddress + SCB_COMMAND, 0);

            // Execute pending commands
            if (_cusState == CUS_ACTIVE)
                ProcessCommandList();

            UpdateSCBAndInterrupt();
        }

        // ══════════════════════════════════════════════════════════════════
        //  Receive
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Inject a received Ethernet frame from the host's network back end.
        /// </summary>
        /// <param name="packet">Buffer containing the received frame.</param>
        /// <param name="offset">Offset into <paramref name="packet"/> where the frame starts.</param>
        /// <param name="length">Number of bytes in the frame (including header).</param>
        /// <returns>
        /// True when the frame was accepted and written into the RFD/RBD chain;
        /// false when the receive unit is not ready, the frame is shorter than
        /// 14 bytes, or address filtering rejected it.
        /// </returns>
        public bool ReceivePacket(byte[] packet, int offset, int length)
        {
            if (DmaRead == null || DmaWrite == null) return false;
            if (_rusState != RUS_READY) return false;
            if (length < 14) return false;

            // Address filtering
            if (!_promiscuous)
            {
                bool isOurs = true;
                bool isBroadcast = true;
                for (int i = 0; i < 6; i++)
                {
                    if (packet[offset + i] != _macAddress[i]) isOurs = false;
                    if (packet[offset + i] != 0xFF) isBroadcast = false;
                }
                if (!isOurs && !isBroadcast) return false;
            }

            // Get current RFD
            ushort rfdStatus = DmaRead(_ruAddress + FD_STATUS);

            // Write received frame to RBD chain
            ushort rbdOffset = DmaRead(_ruAddress + FD_RBD_OFFSET);
            int written = 0;

            if (rbdOffset != OFFSET_NONE)
            {
                uint rbdAddr = (_scbBase + rbdOffset) & 0xFFFFFF;
                while (written < length)
                {
                    uint bufAddr = Read24(rbdAddr + RBD_BUFFER_ADDRESS);
                    ushort elSize = DmaRead(rbdAddr + RBD_EL_SIZE);
                    int bufSize = elSize & RBD_SIZE_MASK;

                    int toWrite = Math.Min(length - written, bufSize);
                    for (int i = 0; i < toWrite; i += 2)
                    {
                        ushort w = packet[offset + written + i];
                        if (written + i + 1 < length)
                            w |= (ushort)(packet[offset + written + i + 1] << 8);
                        DmaWrite((bufAddr + (uint)i) & 0xFFFFFF, w);
                    }

                    // Update RBD act_count
                    ushort actCount = (ushort)(toWrite & RBD_ACT_COUNT_MASK);
                    if (written + toWrite >= length) actCount |= RBD_EOF | RBD_F;
                    else actCount |= RBD_F;
                    DmaWrite(rbdAddr + RBD_STATUS, actCount);

                    written += toWrite;
                    if (written >= length) break;
                    if ((elSize & RBD_EL) != 0) break; // end of buffer list

                    ushort nextRbd = DmaRead(rbdAddr + RBD_NEXT_BD_OFFSET);
                    if (nextRbd == OFFSET_NONE) break;
                    rbdAddr = (_scbBase + nextRbd) & 0xFFFFFF;
                }
            }

            // Complete the RFD
            ushort newRfdStatus = FD_C | FD_OK;
            if (written < length)
            {
                // Incomplete receive
                _errorsResource++;
                DmaWrite(_scbAddress + SCB_RSCERRS, _errorsResource);
            }
            DmaWrite(_ruAddress + FD_STATUS, newRfdStatus);

            // Set FR in SCB status
            _scbStatus |= SCB_FR;

            // Advance to next RFD
            ushort rfdFlags = DmaRead(_ruAddress + FD_COMMAND);
            if ((rfdFlags & FD_EL) != 0)
            {
                _rusState = RUS_NO_RESOURCES;
                _scbStatus |= SCB_RNR;
            }
            else if ((rfdFlags & FD_S) != 0)
            {
                ushort rfdLink = DmaRead(_ruAddress + FD_LINK_OFFSET);
                _ruAddress = (_scbBase + rfdLink) & 0xFFFFFF;
                _rusState = RUS_SUSPENDED;
                _scbStatus |= SCB_RNR;
            }
            else
            {
                ushort rfdLink = DmaRead(_ruAddress + FD_LINK_OFFSET);
                _ruAddress = (_scbBase + rfdLink) & 0xFFFFFF;
            }

            UpdateSCBAndInterrupt();
            return true;
        }

        // ══════════════════════════════════════════════════════════════════
        //  IMemoryDevice — minimal CA / RESET strobe window
        // ══════════════════════════════════════════════════════════════════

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
        /// strobe window (<see cref="StartAddress"/>..<see cref="EndAddress"/>).
        /// </summary>
        public bool IsMappedAddress(uint address)
        {
            return address >= _startAddress && address <= EndAddress;
        }

        /// <summary>
        /// Bus-facing read. The 82586 has no CPU-visible registers; every read
        /// returns <c>0x00</c>.
        /// </summary>
        public byte ReadByte(uint address) => 0;

        /// <summary>
        /// Bus-facing write. Offset 0 within the mapped window pulses Channel
        /// Attention; offset 1 drives the RESET signal (any non-zero value
        /// asserts RESET, zero negates it). Writes outside that pair are
        /// ignored.
        /// </summary>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _startAddress;
            if (offset == 0)
                SignalCA();
            else if (offset == 1)
                SignalReset(value != 0);
        }

        // ══════════════════════════════════════════════════════════════════
        //  Initialization (first CA after RESET)
        // ══════════════════════════════════════════════════════════════════

        void DoInitialize()
        {
            if (DmaRead == null || DmaWrite == null) return;

            // Read SCP from fixed address 0xFFFFF4
            // The ISCP address is 24 bits, at 0FFFFFCH
            uint iscpAddr = Read24(SCP_ADDRESS + (uint)SCP_ISCP_ADDRESS);

            // Read ISCP
            ushort scbOffset = DmaRead(iscpAddr + ISCP_SCB_OFFSET);
            _scbBase = Read24(iscpAddr + ISCP_SCB_BASE) & 0xFFFFFF;
            _scbAddress = (_scbBase + scbOffset) & 0xFFFFFF;

            // Clear ISCP BUSY
            DmaWrite(iscpAddr + ISCP_BUSY, 0);

            // Set initial SCB status: CX | CNA | CUS_IDLE
            _scbStatus = SCB_CX | SCB_CNA | CUS_IDLE | RUS_IDLE;
            _cusState = CUS_IDLE;
            _rusState = RUS_IDLE;
            _isReset = false;

            UpdateSCBAndInterrupt();
        }

        // ══════════════════════════════════════════════════════════════════
        //  Command Block List processing
        // ══════════════════════════════════════════════════════════════════

        void ProcessCommandList()
        {
            if (DmaRead == null || DmaWrite == null) return;

            int maxCommands = 256; // safety limit to prevent infinite loops
            while (_cusState == CUS_ACTIVE && --maxCommands > 0)
            {
                // Set Busy bit on current CB
                ushort cbStatus = DmaRead(_cuAddress + CB_STATUS);
                DmaWrite(_cuAddress + CB_STATUS, (ushort)(cbStatus | CB_B));

                ushort cbCmd = DmaRead(_cuAddress + CB_COMMAND);
                ushort cmd = (ushort)(cbCmd & CB_CMD_MASK);
                bool ok = true;

                switch (cmd)
                {
                    case CMD_NOP:
                        break;

                    case CMD_IA_SETUP:
                        // Read 6-byte MAC address from CB+6
                        for (int i = 0; i < 6; i += 2)
                        {
                            ushort w = DmaRead(_cuAddress + CB_PARAMETERS + (uint)i);
                            _macAddress[i] = (byte)(w & 0xFF);
                            _macAddress[i + 1] = (byte)(w >> 8);
                        }
                        break;

                    case CMD_CONFIGURE:
                        {
                            ushort w0 = DmaRead(_cuAddress + CB_PARAMETERS);
                            int configCount = Math.Clamp(w0 & 0x0F, 4, 12);
                            if (configCount >= 4)
                            {
                                ushort w3 = DmaRead(_cuAddress + CB_PARAMETERS + 2);
                                byte b3 = (byte)(w3 >> 8);
                                _allocMode = (b3 & 0x08) != 0;
                            }
                            if (configCount >= 9)
                            {
                                ushort w8 = DmaRead(_cuAddress + CB_PARAMETERS + 8);
                                _promiscuous = (w8 & 0x01) != 0;
                            }
                            break;
                        }

                    case CMD_MC_SETUP:
                        // Multicast setup — accept but don't filter
                        break;

                    case CMD_TRANSMIT:
                        DoTransmit();
                        break;

                    case CMD_TDR:
                        // TDR always passes
                        DmaWrite(_cuAddress + CB_PARAMETERS, 0x8000);
                        break;

                    case CMD_DIAGNOSE:
                        // Self-test always passes
                        break;

                    default:
                        ok = false;
                        break;
                }

                // Complete the command: clear B, set C, set OK/A
                ushort newStatus = CB_C;
                if (ok) newStatus |= CB_OK;
                else newStatus |= CB_A;
                DmaWrite(_cuAddress + CB_STATUS, newStatus);

                // If I bit set, signal CX
                if ((cbCmd & CB_I) != 0)
                    _scbStatus |= SCB_CX;

                // Advance to next CB
                if ((cbCmd & CB_EL) != 0)
                {
                    // End of list
                    _cusState = CUS_IDLE;
                    _scbStatus |= SCB_CNA;
                }
                else if ((cbCmd & CB_S) != 0)
                {
                    // Suspend after this command
                    ushort link = DmaRead(_cuAddress + CB_LINK_OFFSET);
                    _cuAddress = (_scbBase + link) & 0xFFFFFF;
                    _cusState = CUS_SUSPENDED;
                    _scbStatus |= SCB_CNA;
                }
                else
                {
                    ushort link = DmaRead(_cuAddress + CB_LINK_OFFSET);
                    _cuAddress = (_scbBase + link) & 0xFFFFFF;
                }
            }
        }

        // ══════════════════════════════════════════════════════════════════
        //  Transmit
        // ══════════════════════════════════════════════════════════════════

        void DoTransmit()
        {
            if (DmaRead == null) return;

            byte[] frame = new byte[1518]; // max Ethernet frame
            int frameLen = 0;

            // Read dest addr (6 bytes) from TCB+8
            for (int i = 0; i < 6; i += 2)
            {
                ushort w = DmaRead(_cuAddress + TRANSMIT_DESTINATION_ADDRESS + (uint)i);
                frame[frameLen++] = (byte)(w & 0xFF);
                frame[frameLen++] = (byte)(w >> 8);
            }

            // Source address from our configured MAC
            for (int i = 0; i < 6; i++)
                frame[frameLen++] = _macAddress[i];

            // Type/length from TCB+14
            ushort ethType = DmaRead(_cuAddress + TRANSMIT_LENGTH_FIELD);
            frame[frameLen++] = (byte)(ethType & 0xFF);
            frame[frameLen++] = (byte)(ethType >> 8);

            // Walk TBD chain for payload
            ushort tbdOffset = DmaRead(_cuAddress + TRANSMIT_TBD_OFFSET);
            while (tbdOffset != OFFSET_NONE)
            {
                uint tbdAddr = (_scbBase + tbdOffset) & 0xFFFFFF;
                ushort eofSize = DmaRead(tbdAddr + TBD_EOF_ACT_COUNT);
                int size = eofSize & TBD_ACT_COUNT_MASK;
                uint bufAddr = Read24(tbdAddr + TBD_BUFFER_ADDRESS);

                for (int i = 0; i < size && frameLen < frame.Length; i += 2)
                {
                    ushort w = DmaRead((bufAddr + (uint)i) & 0xFFFFFF);
                    frame[frameLen++] = (byte)(w & 0xFF);
                    if (frameLen < frame.Length)
                        frame[frameLen++] = (byte)(w >> 8);
                }

                if ((eofSize & TBD_EOF) != 0) break;
                tbdOffset = DmaRead(tbdAddr + TBD_NEXT_BD_OFFSET);
            }

            OnPacketTransmit?.Invoke(frame, frameLen);
        }

        // ══════════════════════════════════════════════════════════════════
        //  SCB update and interrupt
        // ══════════════════════════════════════════════════════════════════

        void UpdateSCBAndInterrupt()
        {
            if (DmaWrite == null) return;

            // Build full status word with CUS/RUS
            ushort fullStatus = (ushort)((_scbStatus & SCB_EVENTS) | _cusState | _rusState);
            DmaWrite(_scbAddress + SCB_STATUS, fullStatus);

            // Write error counters
            DmaWrite(_scbAddress + SCB_CRCERRS, _errorsCrc);
            DmaWrite(_scbAddress + SCB_ALNERRS, _errorsAlign);
            DmaWrite(_scbAddress + SCB_RSCERRS, _errorsResource);
            DmaWrite(_scbAddress + SCB_OVRNERRS, _errorsOverrun);

            // Interrupt when any STAT bit is set
            SetInterrupt((_scbStatus & SCB_EVENTS) != 0);
        }

        void SetInterrupt(bool asserted)
        {
            if (asserted != _irqState)
            {
                _irqState = asserted;
                OnInterrupt?.Invoke(asserted);
            }
        }

        uint Read24(uint address)
        {
            if (DmaRead == null) return 0;
            ushort lo = DmaRead(address);
            ushort hi = DmaRead(address + 2);
            return (uint)((hi << 16) | lo) & 0xFFFFFF;
        }
    }
}

// =============================================================================
// Known limitations / legacy preservation notes
// =============================================================================
//
// The following items were observed during the port from Emulated.HW. All are
// preserved verbatim — none are fixed here. Listed for follow-up.
//
// 1. Real silicon has no CPU-visible MMIO surface. The 2-byte IMemoryDevice
//    window (offset 0 = CA strobe, offset 1 = RESET strobe) is a convenience
//    added by this port so the chip can be wired through MachineBuilder.
//    AttachMemoryDevice in isolation. Real machines (Sun-2 / Sun-3 Carrera)
//    use a separate bridge — the SunOBIE wrapper in Emulated.HW.Sun.Ethernet —
//    that decodes its own CSR and calls SignalCA / SignalReset directly. The
//    bridge wrapper is out of scope for this NuGet package.
//
// 2. The legacy implementation reads the System Configuration Pointer (SCP)
//    from the fixed reset-time address 0x00FFFFF4. Tests fold that address
//    down into a 1 MiB DMA window (& 0xFFFFF = 0xFFFF4). Hosts with a larger
//    address space are expected to honour the full 24-bit address verbatim.
//
// 3. DoTransmit allocates a fresh 1518-byte byte[] on every CMD_TRANSMIT.
//    A long-running test that hammers transmit will churn the GC. Acceptable
//    for the legacy semantics — flagged for future pooling work.
//
// 4. CMD_DUMP and the truly unknown CB opcodes both fall through the default
//    case and set CB_A (aborted). The datasheet treats DUMP as a real
//    diagnostic command; the legacy implementation never wired it.
//
// 5. The chip is not Tick()-driven — all work happens synchronously inside
//    SignalCA() / ReceivePacket(). ChipBase.Tick() is therefore not overridden.
//    Command pacing, frame-completion timeouts and DMA latency are not modelled.
//
// 6. The OBIE-wrapper tests in Emulated.Tests\Ethernet\Intel82586Tests.cs and
//    the PROM-init test fixture in Intel82586PROMInitTests.cs both depend on
//    the SunOBIE bridge wrapper, which is out of scope for this package. The
//    chip-only tests from Intel82586Tests.cs were ported verbatim into
//    Intel82586Tests.cs in this package; OBIE-dependent tests are deferred
//    to the future Machines.SunWorkstations port.
