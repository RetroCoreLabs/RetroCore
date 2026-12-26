//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Chips.Zilog.SIO;
using RetroCore.Machines.Base.Console;

namespace RetroCore.Adapters.Console.Zilog
{
    /// <summary>
    /// Thin adapter that exposes one channel of a <see cref="Z80SIO2"/> (Z80 SIO / DART) as an
    /// <see cref="IMachineConsole"/> port — the SIO-family counterpart of
    /// <see cref="Z8530ChannelConsole"/>. Pure bridge: chip transmit event → port output, port input
    /// → chip RX. No buffering or policy.
    /// </summary>
    /// <remarks>
    /// <para>Lives in the adapter package (not in <c>Chips.Zilog</c> — chip purity — and not in
    /// <c>Machines.Base</c> — that would drag Zilog into every machine). Used by the Tiki-100 (two
    /// channels = two RS-232 ports); reusable by any Z80 SIO/DART machine.</para>
    ///
    /// <para><b>Output (machine → host).</b> Subscribes to the chip's shared
    /// <see cref="Z80SIO2.OnTransmitData"/> event, which carries a channel <c>index</c> (0 = A, 1 = B);
    /// the adapter filters to its own channel and re-raises
    /// <see cref="IMachineConsole.OnByteOutput"/> once per byte.</para>
    ///
    /// <para><b>Input (host → machine).</b> <see cref="TryWriteByte"/> never touches the chip.
    /// The caller is usually a transport's own thread (a COM port reader at 115200 baud, a socket)
    /// or the UI's paste, while the SIO runs on the machine thread; the byte is parked in a
    /// <see cref="MachineConsole"/> ring (the same single-producer, single-consumer ring every
    /// plain console port uses) and <see cref="DeliverQueuedInput"/>, called by the machine thread
    /// through <c>MachineBase.DrainConsoleInput</c>, moves it into <see cref="Z80SIO2.SetRXByte"/>.
    /// A plain queue shared between the two threads corrupted its state on the TDV-2215's live
    /// ND line: bytes came out mangled (a 0x3F where the host had sent a letter) and were lost.
    /// <see cref="CanAcceptInput"/> is false only while the ring is full.</para>
    ///
    /// <para><b>Modem-control signals.</b> The port is an <see cref="ISerialPort"/>. The host side
    /// drives the chip's inputs with <see cref="SetSignal"/> (DCD and CTS; the SIO has no DSR or
    /// RI pins, those are ignored) from any thread: the request is parked and applied to the chip
    /// by <see cref="DeliverQueuedInput"/> on the machine thread, before that call's bytes. The
    /// chip's DTR and RTS outputs are readable through <see cref="GetSignal"/> and announced by
    /// <see cref="OnSignalChanged"/> (raised on the machine thread, from the chip's own event).
    /// The TDV-2215 firmware goes online only when channel A's DCD and CTS both turn active
    /// through the chip's external/status interrupt, which is why the inputs must reach the chip
    /// as real transitions on the machine thread and not as a value poked from a socket thread.</para>
    /// </remarks>
    public sealed class Z80Sio2ChannelConsole : IMachineConsole, IConsoleInputActivity, IQueuedInputConsole, ISerialPort, IDisposable
    {
        /// <summary>
        /// How many bytes this port will let sit inside the chip waiting for its receive clock.
        /// </summary>
        /// <remarks>
        /// The chip holds what it is given in a deep queue and releases one byte per character
        /// time, so handing it a whole burst puts thousands of bytes inside it where nothing can
        /// see them: the chip drops silently once that queue is full, and a host sending faster
        /// than the emulated line carries lost text with no counter anywhere reporting it. Keeping
        /// only a few bytes in the chip leaves the backlog in this port's ring instead, where
        /// <see cref="CanAcceptInput"/> reports it and a transport writing too fast is told so by
        /// <see cref="TryWriteByte"/> returning false. A real SIO's receive FIFO is three bytes
        /// deep, so a shallow queue is also the more faithful of the two.
        /// </remarks>
        private const int ChipQueueDepth = 8;

        // The flow-control characters a machine sends to stop and restart its host.
        private const byte Xoff = 0x13;
        private const byte Xon = 0x11;

        // Request word: state bits, plus a "known" bit per input so an adapter nobody has asked
        // about leaves the chip's inputs exactly as the chip reset them.
        private const int DcdBit = 1 << 0;
        private const int CtsBit = 1 << 1;
        private const int DcdKnown = 1 << 2;
        private const int CtsKnown = 1 << 3;

        private readonly Z80SIO2 _sio;
        private readonly bool _channelA;
        private readonly byte _channelIndex;   // 0 = A, 1 = B — matches OnTransmitData's index argument
        private readonly string _name;
        private readonly ConsoleKind _kind;
        private readonly int? _baudRate;
        private readonly Encoding _encoding;
        private readonly Z80SIO2.TransmitData _txHandler;
        private readonly Z80SIO2.DevicePinState _dtrHandler;
        private readonly Z80SIO2.DevicePinState _rtsHandler;

        // Host → machine hand-off. Written by whoever calls TryWriteByte (any thread), read only
        // by DeliverQueuedInput on the machine thread. Its output side is unused.
        private readonly MachineConsole _inbound;

        // Requested chip inputs (DcdBit | CtsBit set = asserted, DcdKnown | CtsKnown set once
        // requested), written by SetSignal on any thread; _appliedInputs is what
        // DeliverQueuedInput last pushed into the chip, machine thread only.
        private int _requestedInputs;
        private int _appliedInputs;

        // The chip's DTR and RTS output levels for this channel, as last announced (true = asserted).
        private bool _dtrAsserted;
        private bool _rtsAsserted;

        // True once the chip has asserted DTR at least once, so a machine that never uses the
        // signal is never held back by HoldInputWhileDtrReleased.
        private bool _dtrSeen;

        // The same for RTS, for HoldInputWhileRtsReleased.
        private bool _rtsSeen;

        // True after the machine transmitted XOFF on this channel and before it transmitted XON,
        // while HoldInputAfterXoff is on. Machine thread only (set from the chip's transmit event,
        // read by DeliverQueuedInput).
        private bool _xoffReceived;
        private bool _holdInputAfterXoff;

        /// <summary>
        /// Construct a port wrapping the given SIO channel. Subscribes to the chip's transmit event
        /// immediately — call <see cref="Dispose"/> to detach.
        /// </summary>
        /// <param name="sio">The underlying SIO chip. Must not be null.</param>
        /// <param name="channelA"><c>true</c> for channel A, <c>false</c> for channel B.</param>
        /// <param name="portName">Stable port name surfaced through <see cref="IMachineConsole.Name"/> — e.g. <c>"serial0"</c>.</param>
        /// <param name="kind">Console classification — defaults to <see cref="ConsoleKind.Serial"/>.</param>
        /// <param name="baudRate">Nominal baud rate, or null when unknown (the SIO's clock is driven by an external CTC).</param>
        /// <param name="encoding">Byte encoding the port carries. Defaults to ASCII.</param>
        /// <param name="bufferSize">Size of the hand-off ring in bytes, rounded up to a power of two. This is the buffer a host's bytes wait in until the machine thread can give them to the chip, so it is how much of a burst the port can hold when the host sends faster than the emulated line carries. Defaults to <see cref="MachineConsole.DefaultBufferSize"/>.</param>
        public Z80Sio2ChannelConsole(
            Z80SIO2 sio,
            bool channelA,
            string portName,
            ConsoleKind kind = ConsoleKind.Serial,
            int? baudRate = null,
            Encoding? encoding = null,
            int bufferSize = MachineConsole.DefaultBufferSize)
        {
            _sio = sio ?? throw new ArgumentNullException(nameof(sio));
            _channelA = channelA;
            _channelIndex = (byte)(channelA ? 0 : 1);
            _name = string.IsNullOrEmpty(portName) ? (channelA ? "sio-a" : "sio-b") : portName;
            _kind = kind;
            _baudRate = baudRate;
            _encoding = encoding ?? Encoding.ASCII;

            _inbound = new MachineConsole(_name, _kind, baudRate, bufferSize, _encoding);
            _inbound.OnByteInput += HandleQueuedByte;

            _txHandler = HandleChipTransmit;
            _sio.OnTransmitData += _txHandler;
            _dtrHandler = HandleChipDtr;
            _rtsHandler = HandleChipRts;
            _sio.OnDTR += _dtrHandler;
            _sio.OnRTS += _rtsHandler;
        }

        /// <inheritdoc/>
        public string Name => _name;

        /// <inheritdoc/>
        public ConsoleKind Kind => _kind;

        /// <inheritdoc/>
        public int? BaudRate => _baudRate;

        /// <inheritdoc/>
        public Encoding Encoding => _encoding;

        /// <summary>Which channel of the underlying SIO this port wraps.</summary>
        public bool IsChannelA => _channelA;

        /// <summary>The wrapped SIO chip — exposed for diagnostic / debugger access.</summary>
        public Z80SIO2 Sio => _sio;

        /// <summary>
        /// When true, the port holds bytes back while the chip's DTR output is released, and only
        /// gives them to the chip once DTR is asserted again.
        /// </summary>
        /// <remarks>
        /// This is for a machine whose firmware uses DTR as its "ready to receive" signal: the
        /// terminal drops DTR when its own receive buffer is filling, and a host that ignores that
        /// would overrun it. Off by default, because a machine that never raises DTR would
        /// otherwise never be given anything. The hold only starts once the chip has asserted DTR
        /// at least once, so a machine that does not use the signal is unaffected either way.
        /// </remarks>
        public bool HoldInputWhileDtrReleased { get; set; }

        /// <summary>
        /// When true, the port holds bytes back while the chip's RTS output is released, and only
        /// gives them to the chip once RTS is asserted again.
        /// </summary>
        /// <remarks>
        /// The same as <see cref="HoldInputWhileDtrReleased"/> for a firmware that uses RTS as its
        /// "ready to receive" signal. Off by default; the hold only starts once the chip has
        /// asserted RTS at least once.
        /// </remarks>
        public bool HoldInputWhileRtsReleased { get; set; }

        /// <summary>
        /// When true, the port holds bytes back after the machine transmitted XOFF on this channel,
        /// until it transmits XON.
        /// </summary>
        /// <remarks>
        /// For a machine whose firmware uses XON/XOFF: it sends XOFF when its own receive buffer is
        /// filling. The XOFF still goes out to the host as always; the port also stops handing over
        /// what is already waiting in its ring, so bytes the host sent before it saw the XOFF cannot
        /// overflow the machine. A real cable has no such ring, so this is help from the emulator,
        /// not a model of hardware: on a real line those bytes would arrive and be lost. Off by
        /// default. Turning it off forgets an XOFF still in force, so a host that goes away cannot
        /// leave the machine waiting for an XON nobody will send. Every XOFF byte the machine
        /// transmits counts, also one inside binary data it sends; a machine that sends 8-bit data
        /// should not turn this on.
        /// </remarks>
        public bool HoldInputAfterXoff
        {
            get => _holdInputAfterXoff;
            set
            {
                _holdInputAfterXoff = value;
                if (!value)
                {
                    _xoffReceived = false;
                }
            }
        }

        /// <summary>
        /// When true, the outside line is disconnected from this port: nothing the host sends
        /// reaches the chip, and nothing the chip transmits leaves the machine.
        /// </summary>
        /// <remarks>
        /// A terminal's line interface can loop its transmitter back into its own receiver for a
        /// self test, and while it does that the line is not connected to either. The TDV-2215
        /// does exactly that in its power-on test, driven by /BAC. Without this, a host that is
        /// already talking has a byte of its own sitting in the receiver when the firmware reads
        /// back what it just sent, the comparison fails, and the terminal stops with a self-test
        /// error. Held bytes wait in the ring and are delivered once the loop-back ends.
        /// </remarks>
        public bool LineLoopback { get; set; }

        /// <summary>
        /// When true, bytes the host sends while carrier (DCD) is not asserted on this port are
        /// thrown away, as a modem passes nothing to the terminal before the call is up.
        /// </summary>
        /// <remarks>
        /// A real modem has no data path to the terminal until it has carrier: what the far end
        /// sends before that never reaches the line. Without this the port handed such bytes to
        /// the chip while the TDV 2200 firmware still waited for the line, and it showed them as
        /// local text with the ESC taken away (ESC [ 2 ; 2 2 H drawn as Æ2;22H, measured
        /// 2026-12-09). Off by default; a machine that models a modem turns it on. Bytes thrown
        /// away are counted in <see cref="DiscardedWithoutCarrier"/>.
        /// </remarks>
        public bool DiscardInputWithoutCarrier { get; set; }

        /// <summary>
        /// How many host bytes <see cref="DiscardInputWithoutCarrier"/> has thrown away.
        /// </summary>
        public long DiscardedWithoutCarrier { get; private set; }

        /// <inheritdoc/>
        public bool CanAcceptInput => _inbound.CanAcceptInput;

        /// <inheritdoc/>
        /// <remarks>
        /// Bytes parked in the hand-off ring that the machine thread has not delivered to the SIO
        /// yet. The SIO's own pending count is <see cref="Z80SIO2.PendingReceiveCount"/>.
        /// </remarks>
        public int PendingInputCount => _inbound.PendingInputCount;

        /// <inheritdoc/>
        public int PendingOutputCount => 0;

        /// <inheritdoc/>
        public event ConsoleByteOutput? OnByteOutput;

        /// <inheritdoc/>
        public event ConsoleByteInput? OnByteInput;

        /// <inheritdoc/>
        /// <remarks>
        /// Raised on the machine thread: for DTR and RTS when the chip's output changes, for DCD
        /// and CTS when <see cref="DeliverQueuedInput"/> applies a request to the chip.
        /// </remarks>
        public event ConsoleSignalChanged? OnSignalChanged;

        /// <inheritdoc/>
        /// <remarks>The SIO raises one transmit event per byte; bulk bursts are never raised by this adapter.</remarks>
        public event ConsoleBytesOutput? OnBytesOutput
        {
            add { /* never raised */ }
            remove { /* never raised */ }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Safe to call from any thread: the byte only enters the hand-off ring. It reaches the SIO
        /// when the machine thread calls <see cref="DeliverQueuedInput"/>. Returns false when the
        /// ring is full, so a transport sees real back-pressure instead of a lost byte.
        /// </remarks>
        public bool TryWriteByte(byte b)
        {
            return _inbound.TryWriteByte(b);
        }

        /// <inheritdoc/>
        public bool TryWriteBytes(ReadOnlySpan<byte> data)
        {
            return _inbound.TryWriteBytes(data);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// DTR and RTS are the chip's outputs as last announced. DCD and CTS are the inputs as
        /// last applied to the chip (a request <see cref="SetSignal"/> parked is not visible
        /// until the machine thread applies it). DSR and RI do not exist on the SIO: false.
        /// </remarks>
        public bool GetSignal(ConsoleSignal signal)
        {
            switch (signal)
            {
                case ConsoleSignal.Dtr: return _dtrAsserted;
                case ConsoleSignal.Rts: return _rtsAsserted;
                case ConsoleSignal.Dcd: return (_appliedInputs & DcdBit) != 0;
                case ConsoleSignal.Cts: return (_appliedInputs & CtsBit) != 0;
                default: return false;
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Safe to call from any thread. Only DCD and CTS are chip inputs; the request reaches
        /// the chip when the machine thread calls <see cref="DeliverQueuedInput"/>. DTR and RTS
        /// are chip outputs and DSR and RI do not exist on the SIO: those calls are ignored.
        /// </remarks>
        public void SetSignal(ConsoleSignal signal, bool asserted)
        {
            int bit;
            int known;
            switch (signal)
            {
                case ConsoleSignal.Dcd: bit = DcdBit; known = DcdKnown; break;
                case ConsoleSignal.Cts: bit = CtsBit; known = CtsKnown; break;
                default: return;
            }
            int current;
            int next;
            do
            {
                current = System.Threading.Volatile.Read(ref _requestedInputs);
                next = (asserted ? (current | bit) : (current & ~bit)) | known;
            }
            while (System.Threading.Interlocked.CompareExchange(ref _requestedInputs, next, current) != current);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// First applies any DCD/CTS request to the chip (CTS before DCD, so a host that raises
        /// both in one go presents CTS already active when the DCD transition interrupts), then
        /// moves the queued bytes into the chip's receiver.
        /// </remarks>
        public int DeliverQueuedInput()
        {
            CHANNEL channel = _channelA ? CHANNEL.A : CHANNEL.B;
            ApplyRequestedInputs(channel);
            if (LineLoopback)
            {
                // The line is looped back on itself for a self test; the host is not connected to
                // the receiver at all. Its bytes wait in the ring.
                return 0;
            }
            if (DiscardInputWithoutCarrier && (_appliedInputs & DcdBit) == 0)
            {
                // No carrier: the modem has nothing to pass on, so the bytes never arrive.
                while (_inbound.TryDequeueInput(out byte _))
                {
                    DiscardedWithoutCarrier++;
                }
                return 0;
            }
            if (HoldInputWhileDtrReleased && _dtrSeen && !_dtrAsserted)
            {
                // The machine has told us it is not ready. Its bytes wait in the ring.
                return 0;
            }
            if (HoldInputWhileRtsReleased && _rtsSeen && !_rtsAsserted)
            {
                // The same, told with RTS.
                return 0;
            }
            if (_holdInputAfterXoff && _xoffReceived)
            {
                // The machine sent XOFF and no XON yet. Its bytes wait in the ring.
                return 0;
            }
            int delivered = 0;
            while (_sio.PendingReceiveCount(channel) < ChipQueueDepth && _inbound.TryDequeueInput(out byte b))
            {
                _sio.SetRXByte(channel, b);
                delivered++;
            }
            return delivered;
        }

        /// <summary>Detach from the underlying SIO's events. Idempotent — safe to call multiple times.</summary>
        public void Dispose()
        {
            _sio.OnTransmitData -= _txHandler;
            _sio.OnDTR -= _dtrHandler;
            _sio.OnRTS -= _rtsHandler;
            _inbound.OnByteInput -= HandleQueuedByte;
        }

        // Machine thread only. The chip's pin convention is the SIO's: state 0 = the input is
        // active (its RR0 bit set), state 1 = inactive.
        private void ApplyRequestedInputs(CHANNEL channel)
        {
            int requested = System.Threading.Volatile.Read(ref _requestedInputs);
            if (requested == _appliedInputs)
            {
                return;
            }
            int changed = requested ^ _appliedInputs;
            _appliedInputs = requested;
            // An input counts as changed when its state differs, or when it is requested for the
            // first time (the chip's reset value need not match the request).
            if ((requested & CtsKnown) != 0 && (changed & (CtsBit | CtsKnown)) != 0)
            {
                bool asserted = (requested & CtsBit) != 0;
                _sio.SetCTS(channel, asserted ? 0 : 1);
                OnSignalChanged?.Invoke(ConsoleSignal.Cts, asserted);
            }
            if ((requested & DcdKnown) != 0 && (changed & (DcdBit | DcdKnown)) != 0)
            {
                bool asserted = (requested & DcdBit) != 0;
                _sio.SetDCD(channel, asserted ? 0 : 1);
                OnSignalChanged?.Invoke(ConsoleSignal.Dcd, asserted);
            }
        }

        // Chip output events carry the channel index and the pin level (0 = asserted).
        private void HandleChipDtr(byte index, byte state)
        {
            if (index != _channelIndex)
            {
                return;
            }
            bool asserted = state == 0;
            _dtrSeen = _dtrSeen || asserted;
            if (asserted == _dtrAsserted)
            {
                return;
            }
            _dtrAsserted = asserted;
            OnSignalChanged?.Invoke(ConsoleSignal.Dtr, asserted);
        }

        private void HandleChipRts(byte index, byte state)
        {
            if (index != _channelIndex)
            {
                return;
            }
            bool asserted = state == 0;
            _rtsSeen = _rtsSeen || asserted;
            if (asserted == _rtsAsserted)
            {
                return;
            }
            _rtsAsserted = asserted;
            OnSignalChanged?.Invoke(ConsoleSignal.Rts, asserted);
        }

        // The ring announces each accepted byte; relay it so activity LEDs see host → machine traffic.
        private void HandleQueuedByte(byte value)
        {
            OnByteInput?.Invoke(value);
        }

        // Shared transmit event carries the channel index; only re-raise bytes for OUR channel.
        private void HandleChipTransmit(byte index, byte value)
        {
            if (index != _channelIndex)
            {
                return;
            }

            if (LineLoopback)
            {
                // Looped back inside the machine; the byte never reaches the line.
                return;
            }

            if (_holdInputAfterXoff)
            {
                if (value == Xoff)
                {
                    _xoffReceived = true;
                }
                else if (value == Xon)
                {
                    _xoffReceived = false;
                }
            }

            OnByteOutput?.Invoke(value);
        }
    }
}
