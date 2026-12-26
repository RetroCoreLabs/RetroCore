//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Printing;
using RetroCore.Chips.Zilog.SCC.Z8530;
using RetroCore.Machines.Base.Console;

namespace RetroCore.Adapters.Console.Zilog
{
    /// <summary>
    /// Thin adapter that exposes one channel of a <see cref="Z8530SCC"/>
    /// as an <see cref="IMachineConsole"/> port. Purely a bridge between
    /// the chip's transmit event / RX FIFO and the Layer-2 console
    /// abstraction — no buffering, no policy. History retention is the
    /// machine's responsibility (wrap with
    /// <c>RetroCore.Machines.Base.Console.HistoryBufferedConsole</c>
    /// when the host wants late-attach replay).
    /// </summary>
    /// <remarks>
    /// <para>This adapter is the canonical bridge between
    /// <c>Chips.Zilog</c> (Layer 1, silicon) and
    /// <c>Abstractions.Machines.Console</c> (Layer 2, port). It lives in
    /// its own adapter package — not in <c>Chips.Zilog</c> (chip purity)
    /// and not in <c>Machines.Base</c> (that would force every machine
    /// package to drag in Zilog). Consumers so far: Sun-3, Sun-4m. Future
    /// expected consumers: Mac SE/30, NeXT, Atari TT.</para>
    ///
    /// <para><b>Output direction (machine → host).</b> Subscribes to the
    /// chip's <see cref="Z8530SCC.OnChannelATransmit"/> or
    /// <see cref="Z8530SCC.OnChannelBTransmit"/> (depending on
    /// <see cref="IsChannelA"/>) and re-raises
    /// <see cref="IMachineConsole.OnByteOutput"/> once per byte.</para>
    ///
    /// <para><b>Input direction (host → machine).</b>
    /// <see cref="TryWriteByte"/> never touches the chip. The caller is
    /// usually a transport's own thread (a socket, a COM port reader, an
    /// SSH session) or the UI's paste, while the SCC runs on the machine
    /// thread; the byte is parked in a <see cref="MachineConsole"/> ring
    /// (the single-producer, single-consumer ring every plain console
    /// port uses) and <see cref="DeliverQueuedInput"/>, called by the
    /// machine thread through <c>MachineBase.DrainConsoleInput</c>, moves
    /// it into <see cref="Z8530SCC.TryQueueReceiveData"/>, the channel's
    /// 16-byte hardware RX FIFO. A byte the FIFO refuses is held back and
    /// retried on the next delivery, so nothing is dropped and the ring
    /// keeps its order. <see cref="TryWriteByte"/> returns <c>false</c>
    /// only when the ring itself is full.</para>
    ///
    /// <para><b>Serial printer.</b> With a serial printer on the line
    /// (<see cref="AttachPrinter"/>, the port's setting <c>printer</c>) every
    /// byte the channel sends goes to <see cref="Printer"/> instead of
    /// <see cref="OnByteOutput"/>, with only the data bits the guest
    /// programmed in WR5 bits 6 and 5 (7, 6 or 8; Zilog Z85230/Z80230 ESCC
    /// Technical Manual, 1991, Figure 18, p.24). In the "five bits or
    /// fewer" setting the byte carries its own length, a layout this
    /// adapter does not decode, so such a byte fails loudly (BUGS.md). The
    /// printer is never busy and sends nothing back, so nothing from the
    /// host reaches the channel while it is on the line; through its cable
    /// it holds the channel's modem inputs the port names in its
    /// <see cref="Z8530PrinterHandshake"/> active while it is on line
    /// (<see cref="PortPrinter.IsReady"/>: a model that a received byte
    /// deselects, the ImageWriter II after CTRL-S, drops them until it is
    /// selected again, checked after every byte) (CTS and DCD unless the
    /// machine says otherwise; the Macintosh Plus keeps its mouse on DCD),
    /// as the PC/AT
    /// serial printer holds CTS, DSR and DCD (the printer's RTS and DTR
    /// outputs, HP LaserJet series II Technical Reference 33440-90905,
    /// Table B-2; which input each reaches depends on the cable, BUGS.md
    /// "PC/AT serial printer cable"). Taking the printer off puts those
    /// inputs back where they were; an input the printer does not drive is
    /// never touched.</para>
    /// </remarks>
    public sealed class Z8530ChannelConsole : IMachineConsole, IConsoleInputActivity, IQueuedInputConsole, IConsoleLineFormat
    {
        private readonly Z8530SCC _scc;
        private readonly bool _channelA;
        private readonly string _name;
        private readonly ConsoleKind _kind;
        private readonly int? _baudRate;
        private readonly Encoding _encoding;
        private readonly Z8530ByteTransmitted _txHandler;

        // Host → machine hand-off. Written by whoever calls TryWriteByte (any thread), read only
        // by DeliverQueuedInput on the machine thread. Its output side is unused.
        private readonly MachineConsole _inbound;

        // A byte taken from the ring that the SCC FIFO refused; delivered first next time.
        private byte _heldByte;
        private bool _hasHeldByte;

        // The serial printer at the far end and whether it is on the line now (the shared serial
        // printer code). The CTS and DCD levels from before it came on, put back when it goes off.
        private readonly SerialLinePrinter _printer;
        private readonly Z8530PrinterHandshake _printerHandshake;
        private bool _ctsBeforePrinter;
        private bool _dcdBeforePrinter;

        // The shared serial server (the port set to "shared"): the inputs the terminal cable
        // reaches, whether the port is shared now, and the CTS and DCD levels from before, put
        // back when it stops being shared.
        private Z8530PrinterHandshake _sharedLines;
        private bool _shared;
        private bool _ctsBeforeShared;
        private bool _dcdBeforeShared;

        // The Hayes modem on the line (the port's setting "modem"), its telephone line, the
        // machine's modem cable, and the CTS and DCD levels from before it came on. The modem's
        // outputs last handed to the SCC (-1: not yet), so an input is written only on a change.
        private HayesSmartmodem2400? _modem;
        private IModemPhoneLine? _phoneLine;
        private Z8530ModemCable? _modemCable;
        private bool _ctsBeforeModem;
        private bool _dcdBeforeModem;
        private int _modemOutputs = -1;

        /// <summary>
        /// Construct a port wrapping the given SCC channel. Subscribes to
        /// the chip's transmit event immediately — call <see cref="Dispose"/>
        /// (or let the chip go out of scope) to detach.
        /// </summary>
        /// <param name="scc">The underlying SCC chip. Must not be null.</param>
        /// <param name="channelA"><c>true</c> for channel A (typically ttya / console / keyboard); <c>false</c> for channel B (ttyb / mouse).</param>
        /// <param name="portName">Stable port name surfaced through <see cref="IMachineConsole.Name"/> — e.g. <c>"ttya"</c>, <c>"ttyb"</c>, <c>"modemA"</c>.</param>
        /// <param name="kind">Console classification — defaults to <see cref="ConsoleKind.Serial"/> since SCC channels expose modem-control signals on real hardware.</param>
        /// <param name="baudRate">Nominal baud rate. Null when the chip's baud generator hasn't been programmed yet (which is the SCC's default).</param>
        /// <param name="encoding">Byte encoding the port carries. Defaults to ASCII — Sun PROMs, Mac BOMs, NeXT bootroms all emit 7-bit ASCII over ttya.</param>
        /// <param name="printerHandshake">The SCC inputs a serial printer on this port holds active
        /// through its cable (<see cref="AttachPrinter"/>). Defaults to CTS and DCD, the Sun ttyb
        /// cable; a machine whose DCD input is wired to something else names only CTS.</param>
        public Z8530ChannelConsole(
            Z8530SCC scc,
            bool channelA,
            string portName,
            ConsoleKind kind = ConsoleKind.Serial,
            int? baudRate = null,
            Encoding? encoding = null,
            Z8530PrinterHandshake printerHandshake = Z8530PrinterHandshake.CtsAndDcd)
        {
            _scc = scc ?? throw new ArgumentNullException(nameof(scc));
            _channelA = channelA;
            _name = string.IsNullOrEmpty(portName) ? (channelA ? "scc-a" : "scc-b") : portName;
            _kind = kind;
            _baudRate = baudRate;
            _encoding = encoding ?? Encoding.ASCII;
            _printerHandshake = printerHandshake;

            _inbound = new MachineConsole(_name, _kind, baudRate, MachineConsole.DefaultBufferSize, _encoding);
            _inbound.OnByteInput += HandleQueuedByte;

            // The port id is the port's name (ttyb), the name of the setting that puts the printer
            // on the line.
            _printer = new SerialLinePrinter(_name, "Serial printer on " + _name, attached: false);

            _txHandler = HandleChipTransmit;
            if (channelA) _scc.OnChannelATransmit += _txHandler;
            else _scc.OnChannelBTransmit += _txHandler;
        }

        /// <inheritdoc/>
        public string Name => _name;

        /// <inheritdoc/>
        public ConsoleKind Kind => _kind;

        /// <inheritdoc/>
        public int? BaudRate => _baudRate;

        /// <inheritdoc/>
        public Encoding Encoding => _encoding;

        /// <summary>
        /// The terminal format the guest expects on this line: 8N1 unless the machine says otherwise.
        /// </summary>
        /// <remarks>
        /// <para>Metadata for the host's terminals only. The port itself passes bytes unchanged in
        /// both directions; the text console, the window terminal and the TCP connections convert
        /// with <see cref="ConsoleLineFormat.ToTerminal"/> and <see cref="ConsoleLineFormat.FromTerminal"/>.</para>
        /// </remarks>
        public ConsoleLineFormat LineFormat { get; set; } = ConsoleLineFormat.EightNone;

        /// <summary>Which channel of the underlying SCC this port wraps.</summary>
        public bool IsChannelA => _channelA;

        /// <summary>The wrapped SCC chip — exposed for diagnostic / debugger access. Most callers should treat the port as opaque.</summary>
        public Z8530SCC Scc => _scc;

        /// <summary>
        /// Gets the printer that is on the line while the port is set to <c>printer</c>: its
        /// model, its outputs and its pages. It keeps them while it is off the line.
        /// </summary>
        public PortPrinter Printer => _printer.Printer;

        /// <summary>
        /// Gets a value indicating whether the serial printer is on the line now.
        /// </summary>
        public bool PrinterAttached => _printer.Attached;

        /// <summary>
        /// Gets the SCC inputs a serial printer on this port holds active while it is on the line.
        /// </summary>
        public Z8530PrinterHandshake PrinterHandshake => _printerHandshake;

        /// <summary>
        /// Gets the Hayes modem on the line while the port is set to <c>modem</c>; otherwise null.
        /// </summary>
        public HayesSmartmodem2400? Modem => _modem;

        /// <summary>
        /// Gets the cable the modem is on while the port is set to <c>modem</c> or <c>isp</c>: which
        /// SCC inputs the modem's carrier and clear-to-send reach on this machine; otherwise null.
        /// </summary>
        public Z8530ModemCable? ModemCable => _modemCable;

        /// <inheritdoc/>
        public bool CanAcceptInput => _inbound.CanAcceptInput;

        /// <inheritdoc/>
        /// <remarks>
        /// Bytes parked in the hand-off ring (plus a held-back byte the FIFO refused) that the
        /// machine thread has not delivered to the SCC yet.
        /// </remarks>
        public int PendingInputCount => _inbound.PendingInputCount + (_hasHeldByte ? 1 : 0);

        /// <inheritdoc/>
        public int PendingOutputCount => 0;

        /// <inheritdoc/>
        public event ConsoleByteOutput? OnByteOutput;

        /// <inheritdoc/>
        public event ConsoleByteInput? OnByteInput;

        /// <inheritdoc/>
        /// <remarks>
        /// The Z8530 does not emit bulk bursts — it raises one event per
        /// byte. Declared to satisfy the <see cref="IMachineConsole"/>
        /// contract but never raised by this adapter.
        /// </remarks>
        public event ConsoleBytesOutput? OnBytesOutput
        {
            add { /* never raised */ }
            remove { /* never raised */ }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Safe to call from any thread: the byte only enters the hand-off ring. It reaches the SCC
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

        /// <summary>
        /// Puts the serial printer on the line, or takes it off. On, it holds the channel inputs
        /// named by <see cref="PrinterHandshake"/> active; off, its print job in progress ends (so
        /// its outputs get all of it) and those inputs go back to their levels from before. An
        /// input the printer does not drive is never written.
        /// </summary>
        /// <param name="attached">True for the printer on the line.</param>
        public void AttachPrinter(bool attached)
        {
            if (attached == _printer.Attached)
            {
                return;
            }
            if (attached)
            {
                _ctsBeforePrinter = _channelA ? _scc.CTS_A : _scc.CTS_B;
                _dcdBeforePrinter = _channelA ? _scc.DCD_A : _scc.DCD_B;
                _printer.Attach(true);
                bool ready = _printer.Printer.IsReady;
                SetModemInputs(ready, ready);
                return;
            }
            _printer.Attach(false);
            SetModemInputs(_ctsBeforePrinter, _dcdBeforePrinter);
        }

        /// <summary>
        /// Puts a Hayes modem on the line, plugged into a telephone line, or takes it off. On, what
        /// the channel sends goes to the modem (its AT commands, then the call), what the modem
        /// sends back goes into the channel's receive FIFO, and the modem's outputs drive the SCC
        /// inputs the machine's modem cable connects (<paramref name="cable"/>); the channel's DTR
        /// and RTS (WR5 bits 7 and 1) reach the modem. Off, the call ends, the telephone line is
        /// closed and those inputs go back to their levels from before.
        /// </summary>
        /// <remarks>
        /// The modem's timers run on the machine's emulated time, moved on each time the machine
        /// thread delivers the port's input (<see cref="DeliverQueuedInput"/>, at the top of every
        /// run slice) and on each byte the channel sends. While the modem is on the line, what the
        /// host types waits in the port, as for the printer.
        /// </remarks>
        /// <param name="phoneLine">The telephone line, or null for no modem. The port owns it from now on and closes it when the modem is taken off.</param>
        /// <param name="cable">The machine's modem cable; needed when <paramref name="phoneLine"/> is not null.</param>
        /// <exception cref="ArgumentNullException">A phone line without a cable.</exception>
        public void AttachModem(IModemPhoneLine? phoneLine, Z8530ModemCable? cable)
        {
            if (phoneLine != null && cable == null) throw new ArgumentNullException(nameof(cable));
            if (_modem != null)
            {
                _modem.PowerOn();      // ends any call
                (_phoneLine as IDisposable)?.Dispose();
                Z8530ModemCable old = _modemCable!;
                _modem = null;
                _phoneLine = null;
                _modemCable = null;
                DriveModemInputs(old, _ctsBeforeModem, _dcdBeforeModem);
            }
            if (phoneLine == null)
            {
                return;
            }
            _ctsBeforeModem = _channelA ? _scc.CTS_A : _scc.CTS_B;
            _dcdBeforeModem = _channelA ? _scc.DCD_A : _scc.DCD_B;
            _phoneLine = phoneLine;
            _modemCable = cable;
            // The modem keeps time in nanoseconds of the machine's emulated time.
            _modem = new HayesSmartmodem2400(phoneLine, 1_000_000_000UL);
            _modemOutputs = -1;
            SyncModem();
        }

        /// <summary>
        /// Closes the modem's telephone line: its listening port and every call on it (the machine
        /// is being released). The modem stays on the line and sees the calls end.
        /// </summary>
        public void ClosePhoneLine()
        {
            (_phoneLine as IDisposable)?.Dispose();
        }

        /// <summary>
        /// Makes the port one the shared serial server offers, or takes that back. Shared, the
        /// inputs named by <paramref name="terminalCable"/> follow whether a client is connected
        /// (<see cref="SetSharedClient"/>), as a terminal at the end of the machine's null-modem
        /// cable would drive them; at first no client is. Taken back, those inputs return to their
        /// levels from before. An input outside <paramref name="terminalCable"/> is never written.
        /// </summary>
        /// <param name="shared">True for shared.</param>
        /// <param name="terminalCable">The inputs the terminal cable reaches (the machine's wiring).</param>
        public void ShareLine(bool shared, Z8530PrinterHandshake terminalCable)
        {
            if (shared == _shared)
            {
                return;
            }
            if (shared)
            {
                _sharedLines = terminalCable;
                _ctsBeforeShared = _channelA ? _scc.CTS_A : _scc.CTS_B;
                _dcdBeforeShared = _channelA ? _scc.DCD_A : _scc.DCD_B;
                _shared = true;
                SetInputs(_sharedLines, false, false);
                return;
            }
            _shared = false;
            SetInputs(_sharedLines, _ctsBeforeShared, _dcdBeforeShared);
        }

        /// <summary>
        /// A client of the shared serial server came onto this port or left it: the inputs the
        /// terminal cable reaches go active or inactive. Does nothing when the port is not shared.
        /// </summary>
        /// <param name="connected">True while a client is on the port.</param>
        public void SetSharedClient(bool connected)
        {
            if (!_shared)
            {
                return;
            }
            SetInputs(_sharedLines, connected, connected);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// With the printer on the line nothing is delivered: the printer sends nothing back, and
        /// what the host typed waits in the port until a terminal is on the line again.
        /// </remarks>
        public int DeliverQueuedInput()
        {
            if (_printer.Attached)
            {
                return 0;
            }
            if (_modem != null)
            {
                return DeliverFromModem();
            }
            int delivered = 0;
            if (_hasHeldByte)
            {
                if (!_scc.TryQueueReceiveData(_channelA, _heldByte)) return 0;
                _hasHeldByte = false;
                delivered++;
            }
            while (_inbound.TryDequeueInput(out byte b))
            {
                if (_scc.TryQueueReceiveData(_channelA, b))
                {
                    delivered++;
                    continue;
                }
                // FIFO full: keep the byte for the next delivery so order and content survive.
                _heldByte = b;
                _hasHeldByte = true;
                break;
            }
            return delivered;
        }

        /// <summary>Detach from the underlying SCC's transmit event. Idempotent — safe to call multiple times.</summary>
        public void Dispose()
        {
            if (_channelA) _scc.OnChannelATransmit -= _txHandler;
            else _scc.OnChannelBTransmit -= _txHandler;
            _inbound.OnByteInput -= HandleQueuedByte;
            ClosePhoneLine();
        }

        // The ring announces each accepted byte; relay it so activity LEDs see host → machine traffic.
        private void HandleQueuedByte(byte b)
        {
            OnByteInput?.Invoke(b);
        }

        private void HandleChipTransmit(byte b)
        {
            if (_modem != null)
            {
                Z8530ModemCable cable = _modemCable!;
                int speed = cable.TransmitBitRate(_channelA,
                    _scc.PeekClockRegister(_channelA, 4), _scc.PeekClockRegister(_channelA, 11),
                    _scc.PeekClockRegister(_channelA, 12), _scc.PeekClockRegister(_channelA, 13),
                    _scc.PeekClockRegister(_channelA, 14));
                SyncModem();
                _modem.ReceiveFromComputer(b, speed, Now(cable));
                return;
            }
            if (_printer.Attached)
            {
                _printer.Send(b, PrinterDataBits());
                // A printer that went off line on a byte it received (the ImageWriter II after
                // CTRL-S) drops its DTR, and the inputs its cable reaches go with it; back on line
                // they go true again (ImageWriter II Technical Reference Manual, p.193).
                bool ready = _printer.Printer.IsReady;
                SetModemInputs(ready, ready);
                return;
            }
            OnByteOutput?.Invoke(b);
        }

        // The data bits of a byte the channel sends, by its WR5 bits 6 and 5: 01 seven, 10 six,
        // 11 eight (ESCC Technical Manual 1991, Figure 18, p.24). The higher bits never reach the
        // line (SerialLinePrinter cuts them). Machine-specific: where the SCC keeps the length.
        private int PrinterDataBits()
        {
            int length = (_scc.PeekWriteRegister5(_channelA) >> 5) & 0x03;
            switch (length)
            {
                case 1:
                    return 7;
                case 2:
                    return 6;
                case 3:
                    return 8;
                default:
                    throw new NotSupportedException(
                        "Serial printer on " + _name + ": a byte sent with WR5 set to five bits or fewer, whose layout in the byte is not modeled yet.");
            }
        }

        // Runs the modem up to now and moves what it sent into the receive FIFO, as far as the
        // FIFO takes it (a byte it refuses stays in the modem for the next delivery).
        private int DeliverFromModem()
        {
            SyncModem();
            int delivered = 0;
            if (_hasHeldByte)
            {
                if (!_scc.TryQueueReceiveData(_channelA, _heldByte)) return 0;
                _hasHeldByte = false;
                delivered++;
            }
            while (_modem!.TryTakeByteForComputer(out byte b))
            {
                if (_scc.TryQueueReceiveData(_channelA, b))
                {
                    delivered++;
                    continue;
                }
                _heldByte = b;
                _hasHeldByte = true;
                break;
            }
            return delivered;
        }

        // Gives the modem the channel's DTR and RTS (WR5 bit 7 DTR, bit 1 RTS), runs its timers to
        // the machine's time, and hands its outputs to the SCC inputs the cable connects when they
        // change.
        private void SyncModem()
        {
            Z8530ModemCable cable = _modemCable!;
            byte wr5 = _scc.PeekWriteRegister5(_channelA);
            ulong now = Now(cable);
            _modem!.SetDtr((wr5 & 0x80) != 0, now);
            _modem.SetRts((wr5 & 0x02) != 0);
            _modem.Update(now);
            int outputs = (_modem.Dcd ? 1 : 0) | (_modem.Cts ? 2 : 0);
            if (outputs == _modemOutputs)
            {
                return;
            }
            _modemOutputs = outputs;
            DriveModemInputs(cable, Signal(cable.ToCts, _ctsBeforeModem), Signal(cable.ToDcd, _dcdBeforeModem));
        }

        // The level a modem output gives an SCC input; an unconnected input keeps its level.
        private bool Signal(Z8530ModemSignal signal, bool unconnected)
        {
            switch (signal)
            {
                case Z8530ModemSignal.CarrierDetect: return _modem!.Dcd;
                case Z8530ModemSignal.ClearToSend: return _modem!.Cts;
                default: return unconnected;
            }
        }

        // Writes the SCC's CTS and DCD inputs the cable connects; an unconnected one is not written.
        private void DriveModemInputs(Z8530ModemCable cable, bool cts, bool dcd)
        {
            Z8530PrinterHandshake lines = Z8530PrinterHandshake.None;
            if (cable.ToCts != Z8530ModemSignal.None) lines |= Z8530PrinterHandshake.Cts;
            if (cable.ToDcd != Z8530ModemSignal.None) lines |= Z8530PrinterHandshake.Dcd;
            SetInputs(lines, cts, dcd);
        }

        // The machine's emulated time in nanoseconds, for the modem.
        private static ulong Now(Z8530ModemCable cable)
        {
            long ns = cable.Time();
            if (ns < 0) throw new InvalidOperationException("The machine's emulated time is negative (" + ns + " ns).");
            return (ulong)ns;
        }

        // Drives the channel's CTS and DCD inputs the printer's cable reaches (RR0 bits 5 and 3
        // follow them); an input outside PrinterHandshake keeps what the machine drives on it.
        private void SetModemInputs(bool cts, bool dcd)
        {
            SetInputs(_printerHandshake, cts, dcd);
        }

        // Drives the channel's CTS and DCD inputs named in lines; the others are not written.
        private void SetInputs(Z8530PrinterHandshake lines, bool cts, bool dcd)
        {
            bool driveCts = (lines & Z8530PrinterHandshake.Cts) != 0;
            bool driveDcd = (lines & Z8530PrinterHandshake.Dcd) != 0;
            if (_channelA)
            {
                if (driveCts) _scc.CTS_A = cts;
                if (driveDcd) _scc.DCD_A = dcd;
            }
            else
            {
                if (driveCts) _scc.CTS_B = cts;
                if (driveDcd) _scc.DCD_B = dcd;
            }
        }
    }
}
