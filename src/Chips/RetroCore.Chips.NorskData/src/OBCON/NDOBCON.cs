//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

/*
 * NDOBCON — the OCTObus adapter gate array
 * ----------------------------------------
 * Source of record for the protocol:
 *   ND-14001-1-EN DOMINO Standard Hardware Description, chapter 4
 *   "The OCTObus Adapter (OBA)"
 * Register-level behaviour carved from the Samson ACCP firmware:
 *   $RETRO_REPOS\NDInsight\Installation\Communication\OctobusAccp\eprom\octo.bin
 *
 * The manual settles the naming: "An OCTObus Adapter (OBA) is implemented on the
 * DIOC. Its design is centred upon the OBCON gate array chip." So OBCON, not
 * OCTC.
 *
 * TRANSMIT IS FAKED BY DESIGN. There is no peer on the other end of the bus in
 * this build, so transmitted frames are counted, recorded in a ring for tests,
 * and dropped. The transmitter always reports ready, which is what keeps the
 * ACCP firmware moving — its transmit poll has NO TIMEOUT and will spin forever
 * otherwise. A future ND-5000 or DIOC model replaces DropTransmittedFrames with
 * a real peer by subscribing to OnFrameTransmitted.
 */

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.NorskData.OBCON
{
    /// <summary>
    /// Raised when the controller accepts a frame for transmission.
    /// </summary>
    /// <param name="frame">The 16-bit frame written to the transmit data register.</param>
    public delegate void ObconFrameTransmitted(ushort frame);

    /// <summary>
    /// Bit decode for an OCTObus frame, per ND-14001-1-EN chapter 4.
    /// </summary>
    /// <remarks>
    /// The wire frame is 32 bits (start + 30 + stop), but software never sees
    /// that — the driver interface is exactly 16 bits in each direction. On
    /// transmit bits 13-8 are a destination/type; on receive they are the source.
    /// </remarks>
    [Flags]
    public enum ObconFrameBits : ushort
    {
        /// <summary>No flags.</summary>
        [Description("no flags set")]
        None = 0,

        /// <summary>
        /// Bit 15 (C) — the information byte is a CONTROL byte. Clear means the
        /// byte is pure data, i.e. "kick" information.
        /// </summary>
        [Description("C (bit 15) — information byte is a CONTROL byte; clear = kick/data")]
        Control = 1 << 15,

        /// <summary>
        /// Bit 14 (B) — broadcast. The destination field then names one of six node
        /// TYPES rather than one of 62 node numbers.
        /// </summary>
        [Description("B (bit 14) — broadcast; destination field is a node TYPE, not a number")]
        Broadcast = 1 << 14,

        /// <summary>
        /// Bits 13-8 - the destination of a frame that is sent, the source of one that is received. In a broadcast it is
        /// a node type.
        /// </summary>
        [Description("bits 13-8 - destination when sending, source when receiving; node type in a broadcast")]
        Address = 0x3F00,

        /// <summary>
        /// Bits 7-0 - the information byte.
        /// </summary>
        [Description("bits 7-0 - information byte")]
        Information = 0x00FF,
    }

    /// <summary>
    /// Acknowledge codes the receiver drives at the end of every frame
    /// (ND-14001-1-EN chapter 4). Each has a matching ACCP error string, which is
    /// strong mutual confirmation of the mapping.
    /// </summary>
    public enum ObconAcknowledge
    {
        /// <summary>0 0 — node not present. ACCP prints "$Octobus destination not present$". Default 15 retries.</summary>
        [Description("node not present — ACCP: 'Octobus destination not present'")]
        NotPresent = 0,

        /// <summary>0 1 — successful.</summary>
        [Description("successful")]
        Success = 1,

        /// <summary>1 0 — destination busy. ACCP prints "$Octobus retry timeout$". Default 255 retries.</summary>
        [Description("destination busy — ACCP: 'Octobus retry timeout'")]
        Busy = 2,

        /// <summary>1 1 — parity error (ambiguous response on a broadcast). ACCP prints "$Octobus parity error$".</summary>
        [Description("parity error / ambiguous broadcast response — ACCP: 'Octobus parity error'")]
        ParityError = 3,
    }

    /// <summary>
    /// The Norsk Data OBCON gate array — the OCTObus adapter used by the Samson
    /// ACCP (ND-324716) and the DIOC.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The register set is spread across several chip selects</b> rather than
    /// one contiguous window, so this chip does not implement
    /// <see cref="IMemoryDevice"/> directly. Call <see cref="CreateTransmitPort"/>,
    /// <see cref="CreateReceivePort"/> and <see cref="CreateStatusPort"/> to get
    /// bus-attachable views onto it.
    /// </para>
    /// <para>
    /// <b>Transmission is faked.</b> Frames are counted and recorded, then
    /// dropped; the transmitter reports ready forever. That is what a card with
    /// nothing plugged into the bus looks like from the firmware's side, and it is
    /// the only way the ACCP boots — its transmit ready-poll has no timeout.
    /// Attach a real peer by handling <see cref="OnFrameTransmitted"/>.
    /// </para>
    /// <para>
    /// <b>Reception is real</b>, in the sense that anything queued via
    /// <see cref="QueueReceiveFrame(ushort)"/> is delivered to the guest through the FIFO
    /// with the correct data-available flag. Nothing is invented: with an empty
    /// queue the receive-available bit stays clear, exactly as on a quiet bus.
    /// </para>
    /// </remarks>
    [Chip(NDOBCON.FrameHz,
        Name = "NDOBCON",
        Description = "OCTObus adapter gate array — 16-bit frame in/out, receive FIFO, acknowledge/retry logic",
        Manufacturer = "Norsk Data",
        PartNumber = "OBCON",
        Year = 1985)]
    [ChipIndirectRegisterMap(typeof(NdObconRegister), RegisterWidthBytes = 2)]
    public sealed class NDOBCON : ChipBase, IWakeableDevice, IIndirectRegisterFile
    {
        /// <summary>
        /// Frames a second on the octobus: 8 microseconds a frame at its full speed of 1 Mbit/s
        /// (ND-05.020.01, appendix 2). One tick of this chip is one frame time.
        /// </summary>
        public const int FrameHz = 125_000;

        /// <summary>Depth of the receive FIFO, in frames.</summary>
        public const int ReceiveFifoDepth = 16;

        /// <summary>Depth of the transmitted-frame history ring kept for tests.</summary>
        public const int TransmitHistoryDepth = 256;

        private readonly ushort[] _rxFifo = new ushort[ReceiveFifoDepth];
        private int _rxCount;
        private int _rxReadPtr;
        private int _rxWritePtr;

        private readonly ushort[] _txHistory = new ushort[TransmitHistoryDepth];
        private int _txHistoryIndex;
        private bool _txHistoryWrapped;
        private long _txCount;

        private byte _stationNumber;

        // Auto-reply: pending replies waiting out their delay, as a small ring.
        // The ACCP transmits a handful of frames per request, so 16 is ample.
        private const int PendingReplyDepth = 16;
        private readonly ushort[] _pendingFrames = new ushort[PendingReplyDepth];
        private readonly int[] _pendingTicks = new int[PendingReplyDepth];
        private int _pendingCount;
        private DeviceWake? _wake;

        private int _autoReplyDelayTicks = DefaultAutoReplyDelayTicks;
        private bool _autoReplyEnabled = true;

        /// <summary>
        /// Default number of ticks (frame times) between a transmitted frame and its auto-reply.
        /// </summary>
        /// <remarks>
        /// Small on purpose. The value only has to be long enough that the guest sees
        /// the transmit complete before the reply lands; making it large just makes
        /// the emulated card feel slow.
        /// </remarks>
        public const int DefaultAutoReplyDelayTicks = 8;

        /// <summary>Raised for every frame the guest transmits.</summary>
        /// <remarks>
        /// Subscribe to bridge the ACCP to a real peer. Unhandled, the frame is
        /// dropped — see the class remarks on faked transmission.
        /// </remarks>
        public event ObconFrameTransmitted? OnFrameTransmitted;

        /// <summary>
        /// Raised each time the guest pops a frame out of the receive FIFO.
        /// </summary>
        /// <remarks>
        /// Diagnostic counterpart to <see cref="OnFrameTransmitted"/>. Knowing that a
        /// frame left the FIFO is not the same as knowing the guest's driver did
        /// anything with it — subscribe and sample the CPU's PC to find out which code
        /// consumed it. That distinction is exactly what separates "we never delivered
        /// it" from "the guest read it and threw it away".
        /// </remarks>
        public event ObconFrameTransmitted? OnFrameDelivered;

        /// <summary>
        /// Raised when the guest reads the receive register with the FIFO empty.
        /// </summary>
        /// <remarks>
        /// A read with nothing to return means the guest believed a frame was waiting
        /// when none was, which points at the receive-available status bit or at two
        /// consumers racing for the same FIFO.
        /// </remarks>
        public event Action? OnEmptyReceiveRead;

        /// <summary>Creates an OBCON with an empty receive FIFO.</summary>
        public NDOBCON()
        {
            Reset();
        }

        /// <summary>Gets the number of frames the guest has transmitted since reset.</summary>
        public long TransmittedFrameCount => _txCount;

        /// <summary>Gets the number of frames waiting in the receive FIFO.</summary>
        public int ReceiveCount => _rxCount;

        /// <summary>Gets whether the receive FIFO has a frame for the guest.</summary>
        /// <remarks>This is what drives the receive-available status bit.</remarks>
        public bool ReceiveAvailable => _rxCount > 0;

        /// <summary>
        /// Gets whether the transmitter can accept another frame. Always true in
        /// this build — see the class remarks.
        /// </summary>
        public bool TransmitReady => true;

        /// <summary>
        /// Gets or sets this node's OCTObus station number.
        /// </summary>
        /// <remarks>
        /// All station numbers in the ND documentation are octal. Global OCTObus
        /// (cable) stations are 0-17B and set by a thumbwheel; local OCTObus (MFbus
        /// backwiring) stations run 77B down to 20B. 0 and 77B are illegal as
        /// destinations. Nothing here enforces that — it is recorded so a future
        /// peer model can.
        /// </remarks>
        public byte StationNumber { get => _stationNumber; set => _stationNumber = value; }

        /// <summary>
        /// Gets or sets whether a transmitted frame is automatically answered after
        /// <see cref="AutoReplyDelayTicks"/> ticks. Default is <see langword="true"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>This is a MODELLED stand-in for a peer, not observed hardware
        /// behaviour.</b> With nothing on the bus, a real card gets no reply at all
        /// and its pending requests never complete — which is precisely where the ACCP
        /// firmware gets stuck: after its selftests it sits in a software poll at
        /// 0x6CF2 waiting on the status words of two OBCON request blocks
        /// (<c>+0x02</c>, SUCCESS = <c>0x8300</c>) and never reaches its command
        /// reader.
        /// </para>
        /// <para>
        /// Auto-reply exists so the card can be driven interactively without a full
        /// ND-5000. The default reply is a <b>loopback</b> of the transmitted frame,
        /// which is the most defensible generic answer — the ACCP even has a
        /// <c>TEST-BUSLOOP</c> command premised on exactly that. It is still an
        /// invention. Set <see cref="ReplyBuilder"/> to model a real peer, or turn
        /// this off to reproduce the honest dead-bus behaviour.
        /// </para>
        /// </remarks>
        public bool AutoReplyEnabled { get => _autoReplyEnabled; set => _autoReplyEnabled = value; }

        /// <summary>
        /// Gets or sets how many ticks elapse between a transmitted frame and its
        /// auto-reply. Values below 1 are clamped to 1.
        /// </summary>
        public int AutoReplyDelayTicks
        {
            get => _autoReplyDelayTicks;
            set => _autoReplyDelayTicks = value < 1 ? 1 : value;
        }

        /// <summary>
        /// Optional hook that turns a transmitted frame into the frame to reply with.
        /// </summary>
        /// <remarks>
        /// Return the reply frame, or <see langword="null"/> to send no reply for that
        /// transmission. When unset, the transmitted frame is looped back unchanged.
        /// This is the seam for a real ND-5000 / DIOC model.
        /// </remarks>
        public Func<ushort, ushort?>? ReplyBuilder { get; set; }

        /// <summary>Gets the number of replies currently waiting out their delay.</summary>
        public int PendingReplyCount => _pendingCount;

        /// <summary>Empties the receive FIFO and the transmit history.</summary>
        public override void Reset()
        {
            _rxCount = 0;
            _rxReadPtr = 0;
            _rxWritePtr = 0;
            _txHistoryIndex = 0;
            _txHistoryWrapped = false;
            _txCount = 0;
            _pendingCount = 0;
        }

        /// <summary>
        /// Advances the auto-reply delays by <paramref name="ticks"/> and delivers any
        /// replies that have come due into the receive FIFO.
        /// </summary>
        /// <remarks>
        /// The scheduler does it through <see cref="Clock"/>, one tick for each frame time. Without it,
        /// auto-replies are scheduled but never land, and the guest waits forever.
        /// </remarks>
        /// <param name="ticks">Number of ticks elapsed. Values below 1 are ignored.</param>
        public void Tick(int ticks)
        {
            if (ticks < 1 || _pendingCount == 0) return;

            int write = 0;
            for (int i = 0; i < _pendingCount; i++)
            {
                _pendingTicks[i] -= ticks;
                if (_pendingTicks[i] <= 0)
                {
                    // Due — deliver it. A full FIFO drops the reply, exactly as a real
                    // overrun would; the counter is not rewound.
                    QueueReceiveFrame(_pendingFrames[i]);
                    continue;
                }

                // Not due yet — compact it down so the live entries stay contiguous.
                _pendingFrames[write] = _pendingFrames[i];
                _pendingTicks[write] = _pendingTicks[i];
                write++;
            }
            _pendingCount = write;
        }

        /// <summary>Takes the frame times that went by. See <see cref="Tick(int)"/>.</summary>
        /// <param name="tick">The call of the scheduler; its clocks are frame times.</param>
        public override void Clock(in SchedulerTick tick) => Tick((int)Math.Min(tick.Clocks, int.MaxValue));

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <summary>How many frame times go by before the next reply comes.</summary>
        /// <returns>The frame times to skip, or <see cref="IWakeableDevice.NoWorkUntilWoken"/> with no reply under way.</returns>
        public long ClocksUntilWork()
        {
            if (_pendingCount == 0) return IWakeableDevice.NoWorkUntilWoken;

            int first = _pendingTicks[0];
            for (int i = 1; i < _pendingCount; i++)
            {
                if (_pendingTicks[i] < first) first = _pendingTicks[i];
            }
            return Math.Max(0, first - 1);
        }

        /// <summary>
        /// Queues a frame as if it had arrived from another OCTObus station.
        /// </summary>
        /// <param name="frame">The 16-bit frame.</param>
        /// <returns><see langword="false"/> when the FIFO was full and the frame was dropped.</returns>
        public bool QueueReceiveFrame(ushort frame)
        {
            if (_rxCount >= ReceiveFifoDepth) return false;
            _rxFifo[_rxWritePtr] = frame;
            _rxWritePtr = (_rxWritePtr + 1) % ReceiveFifoDepth;
            _rxCount++;
            return true;
        }

        /// <summary>
        /// Builds and queues a frame from its documented parts.
        /// </summary>
        /// <param name="source">Source station or node type, 6 bits (bits 13-8).</param>
        /// <param name="information">Information byte (bits 7-0).</param>
        /// <param name="control">True to set C — the information byte is a control byte.</param>
        /// <param name="broadcast">True to set B — the source field is a node type.</param>
        /// <returns><see langword="false"/> when the FIFO was full.</returns>
        public bool QueueReceiveFrame(byte source, byte information, bool control = false, bool broadcast = false)
        {
            ushort frame = (ushort)(((source & 0x3F) << 8) | information);
            if (control) frame |= (ushort)ObconFrameBits.Control;
            if (broadcast) frame |= (ushort)ObconFrameBits.Broadcast;
            return QueueReceiveFrame(frame);
        }

        /// <summary>
        /// Gives a register of the controller. A frame in the receive FIFO stays there.
        /// </summary>
        /// <param name="channel">
        /// Not used, there is one set.
        /// </param>
        /// <param name="registerIndex">
        /// A <see cref="NdObconRegister"/>.
        /// </param>
        /// <returns>
        /// The register. Nothing changes.
        /// </returns>
        public ushort PeekIndirectRegister16(int channel, int registerIndex)
        {
            switch ((NdObconRegister)registerIndex)
            {
                case NdObconRegister.ReceiverStatus:
                    return (ushort)((_rxCount > 0 ? (int)NdObconReceiverStatusBits.InputReady : 0) | ((_stationNumber & 0x3F) << 8));
                case NdObconRegister.TransmitData:
                    return _txCount == 0 ? (ushort)0 : _txHistory[(_txHistoryIndex + TransmitHistoryDepth - 1) % TransmitHistoryDepth];
                case NdObconRegister.TransmitterStatus:
                    return TransmitReady ? (ushort)NdObconTransmitterStatusBits.ReadyForTransfer : (ushort)0;
                case NdObconRegister.ReceiveData:
                    return DequeueReceiveFrame(peek: true);
                case NdObconRegister.ReceiveCount:
                    return (ushort)_rxCount;
                default:
                    return 0;
            }
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister16(channel, registerIndex);

        /// <summary>Copies the transmitted-frame history, oldest first.</summary>
        /// <returns>Frames the guest has sent, up to <see cref="TransmitHistoryDepth"/>.</returns>
        public ushort[] TransmittedFrames()
        {
            int count = _txHistoryWrapped ? _txHistory.Length : _txHistoryIndex;
            ushort[] result = new ushort[count];
            if (count == 0) return result;

            if (!_txHistoryWrapped)
            {
                Array.Copy(_txHistory, 0, result, 0, count);
                return result;
            }

            int tail = _txHistory.Length - _txHistoryIndex;
            Array.Copy(_txHistory, _txHistoryIndex, result, 0, tail);
            Array.Copy(_txHistory, 0, result, tail, _txHistoryIndex);
            return result;
        }

        /// <summary>Creates the bus view of the 16-bit transmit data register.</summary>
        /// <param name="address">Address of the register's high byte (the ACCP uses 0x00770004).</param>
        /// <returns>An <see cref="IMemoryDevice"/> to attach to the bus.</returns>
        public IMemoryDevice CreateTransmitPort(uint address) => new ObconTransmitPort(this, address);

        /// <summary>Creates the bus view of the 16-bit receive data register (the FIFO read port).</summary>
        /// <param name="address">Address of the register's high byte (the ACCP uses 0x00880000).</param>
        /// <returns>An <see cref="IMemoryDevice"/> to attach to the bus.</returns>
        public IMemoryDevice CreateReceivePort(uint address) => new ObconReceivePort(this, address);

        /// <summary>
        /// Creates the bus view of the transmit-status byte, whose bit 3 is the
        /// transmit-ready flag the firmware polls without a timeout.
        /// </summary>
        /// <param name="address">Address of the status byte (the ACCP uses 0x00770007).</param>
        /// <returns>An <see cref="IMemoryDevice"/> to attach to the bus.</returns>
        public IMemoryDevice CreateStatusPort(uint address) => new ObconStatusPort(this, address);

        /// <summary>Accepts a transmitted frame: count it, record it, hand it on, drop it.</summary>
        internal void TransmitFrame(ushort frame)
        {
            _wake?.Invoke();
            _txCount++;
            _txHistory[_txHistoryIndex] = frame;
            _txHistoryIndex++;
            if (_txHistoryIndex >= _txHistory.Length)
            {
                _txHistoryIndex = 0;
                _txHistoryWrapped = true;
            }

            OnFrameTransmitted?.Invoke(frame);

            if (!_autoReplyEnabled || _pendingCount >= PendingReplyDepth) return;

            // Default reply is a loopback; ReplyBuilder overrides it, and may decline
            // by returning null.
            ushort? reply = ReplyBuilder == null ? frame : ReplyBuilder(frame);
            if (reply == null) return;

            _pendingFrames[_pendingCount] = reply.Value;
            _pendingTicks[_pendingCount] = _autoReplyDelayTicks;
            _pendingCount++;
        }

        /// <summary>Pops one frame from the receive FIFO, or returns 0 when empty.</summary>
        internal ushort DequeueReceiveFrame(bool peek)
        {
            if (_rxCount == 0)
            {
                // An empty-FIFO read is worth surfacing: the guest believed a frame
                // was available when none was, which is a status-bit or race symptom.
                if (!peek) OnEmptyReceiveRead?.Invoke();
                return 0;
            }

            ushort value = _rxFifo[_rxReadPtr];
            if (peek) return value;

            _rxReadPtr = (_rxReadPtr + 1) % ReceiveFifoDepth;
            _rxCount--;
            OnFrameDelivered?.Invoke(value);
            return value;
        }

        // ── Nested types ──────────────────────────────────────────────────────

        /// <summary>
        /// Base for the small bus views onto the controller. Each covers a couple of
        /// bytes at one chip select; the 68000 bus splits word accesses into byte
        /// pairs, so every port assembles / disassembles big-endian by hand.
        /// </summary>
        private abstract class ObconPort : IMemoryDevice
        {
            protected readonly NDOBCON Chip;
            private readonly uint _start;
            private readonly uint _end;
            private readonly string _name;
            private ushort _memoryType;

            protected ObconPort(NDOBCON chip, uint start, uint end, string name)
            {
                Chip = chip;
                _start = start;
                _end = end;
                _name = name;
            }

            public string Name => _name;
            public string ChipType => "NDOBCON";
            public bool IsEnabled { get; set; } = true;
            public void Reset() { }

            public uint StartAddress => _start;
            public uint EndAddress => _end;
            public uint Size => _end - _start + 1;
            public bool IsMappedAddress(uint address) => address >= _start && address <= _end;
            public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

            public abstract byte ReadByte(uint address);

            /// <summary>
            /// Reads a byte for a debugger. The transmit and status ports change nothing when they are
            /// read; the receive port has its own.
            /// </summary>
            /// <param name="address">
            /// The bus address.
            /// </param>
            /// <returns>
            /// The byte a read would return.
            /// </returns>
            public virtual byte PeekByte(uint address) => ReadByte(address);

            public abstract void WriteByte(uint address, byte value);

            /// <summary>Offset of <paramref name="address"/> from this port's base.</summary>
            protected uint Offset(uint address) => address - _start;
        }

        /// <summary>The 16-bit transmit data register. Writing the LOW byte commits the frame.</summary>
        [Chip(0, Name = "OBCON-TX", Description = "Transmit data port; the registers are on the NDOBCON", Manufacturer = "Norsk Data", PartNumber = "OBCON")]
        private sealed class ObconTransmitPort : ObconPort
        {
            private byte _high;

            internal ObconTransmitPort(NDOBCON chip, uint address)
                : base(chip, address, address + 1, "OBCON-TX") { }

            public override byte ReadByte(uint address) => 0xFF;   // write-only register

            public override void WriteByte(uint address, byte value)
            {
                // Big-endian: high byte first, then low. The word is only complete —
                // and only transmitted — once the low byte lands.
                if (Offset(address) == 0)
                {
                    _high = value;
                    return;
                }

                Chip.TransmitFrame((ushort)((_high << 8) | value));
            }
        }

        /// <summary>The 16-bit receive data register — reading the LOW byte pops the FIFO.</summary>
        [Chip(0, Name = "OBCON-RX", Description = "Receive data port; the registers are on the NDOBCON", Manufacturer = "Norsk Data", PartNumber = "OBCON")]
        private sealed class ObconReceivePort : ObconPort
        {
            private ushort _latched;
            private bool _haveLatched;

            internal ObconReceivePort(NDOBCON chip, uint address)
                : base(chip, address, address + 1, "OBCON-RX") { }

            public override byte ReadByte(uint address)
            {
                if (Offset(address) == 0)
                {
                    // High byte read latches the whole frame so the low-byte read
                    // that follows sees a consistent word even if another frame
                    // arrives in between.
                    _latched = Chip.DequeueReceiveFrame(peek: false);
                    _haveLatched = true;
                    return (byte)(_latched >> 8);
                }

                if (_haveLatched)
                {
                    _haveLatched = false;
                    return (byte)(_latched & 0xFF);
                }

                // Low byte read on its own — pop a frame rather than return stale data.
                return (byte)(Chip.DequeueReceiveFrame(peek: false) & 0xFF);
            }

            /// <summary>
            /// Reads a byte for a debugger: the frame stays in the FIFO, and the half the program has
            /// still to read stays latched.
            /// </summary>
            /// <param name="address">
            /// The bus address.
            /// </param>
            /// <returns>
            /// The byte a read would return.
            /// </returns>
            public override byte PeekByte(uint address)
            {
                if (Offset(address) == 0) return (byte)(Chip.DequeueReceiveFrame(peek: true) >> 8);
                return (byte)(_haveLatched ? _latched : Chip.DequeueReceiveFrame(peek: true));
            }

            public override void WriteByte(uint address, byte value) { /* read-only register */ }
        }

        /// <summary>The transmit-status byte. Bit 3 = transmit ready.</summary>
        [Chip(0, Name = "OBCON-STATUS", Description = "Transmit status port; the registers are on the NDOBCON", Manufacturer = "Norsk Data", PartNumber = "OBCON")]
        private sealed class ObconStatusPort : ObconPort
        {
            internal ObconStatusPort(NDOBCON chip, uint address)
                : base(chip, address, address, "OBCON-STATUS") { }

            public override byte ReadByte(uint address)
            {
                // Bit 3 is the ready flag the ACCP polls in an unbounded spin. It is
                // always set here: with transmission faked there is never a reason
                // for the transmitter to be busy.
                return Chip.TransmitReady ? (byte)0x08 : (byte)0x00;
            }

            public override void WriteByte(uint address, byte value) { /* status is read-only */ }
        }
    }
}
