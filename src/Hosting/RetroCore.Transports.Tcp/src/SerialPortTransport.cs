//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Desktop-only: System.IO.Ports has no browser implementation. The browser build (net10.0-browser,
// BROWSER defined) excludes this transport; browsers use the Web Serial API via JS interop instead.
#if !BROWSER
using System;
using System.IO.Ports;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Transports.Tcp
{
    /// <summary>
    /// Concrete <see cref="IConsoleTransport"/> that bridges a machine character device to a
    /// REAL host serial port — the byte source/sink behind
    /// <c>console.attach &lt;dev&gt; serial:COM3:9600</c> (Windows <c>COMn</c> / Linux
    /// <c>/dev/ttyS*</c>, <c>/dev/ttyUSB*</c>).
    /// </summary>
    /// <remarks>
    /// <para>Bytes the chip emits (<see cref="IMachineConsole.OnByteOutput"/>) are written out
    /// the wire; a background reader feeds bytes arriving on the wire into the device's RX via
    /// <see cref="IMachineConsole.TryWriteByte"/>. The reader uses a short read timeout so it can
    /// notice <see cref="Detach"/> promptly between bytes.</para>
    /// <para>The transport is format-agnostic — it moves raw bytes. Any framing/encoding lives
    /// OUTSIDE, in the device's chip (a UART) or codec.</para>
    /// </remarks>
    public sealed class SerialPortTransport : IConsoleTransport
    {
        private readonly string _portName;
        private readonly int _baudRate;
        private readonly Parity _parity;
        private readonly int _dataBits;
        private readonly StopBits _stopBits;
        private readonly Handshake _handshake;

        // Reusable 1-byte TX buffer (SerialPort.Write takes a byte[]); guarded because the chip
        // may emit from the CPU thread while the reader thread runs.
        private readonly byte[] _txBuf = new byte[1];
        private readonly object _txLock = new object();

        private SerialPort? _port;
        private IMachineConsole? _console;
        private ConsoleTransportState _state;
        private Thread? _readerThread;
        private volatile bool _shutdown;

        // The port whose DTR/RTS we mirror onto the wire, when the machine has them.
        private ISerialPort? _mirrored;

        // Parity / framing / overrun conditions the driver reported. Written by the driver's
        // event thread, read by anyone; the line is only healthy while these stay at zero.
        // Milliseconds the reader has spent waiting for the machine to make room. Zero on a line
        // whose two ends agree about speed.
        private int _stalledMilliseconds;

        private int _lineErrors;
        private volatile string _lastLineError = string.Empty;

        /// <summary>Create a serial-port transport.</summary>
        /// <param name="portName">Host port name — <c>COM3</c> (Windows) or <c>/dev/ttyUSB0</c> (Linux).</param>
        /// <param name="baudRate">Line rate in bits/sec. Default 9600.</param>
        /// <param name="parity">Parity scheme. Default <see cref="Parity.None"/>.</param>
        /// <param name="dataBits">Data bits per frame. Default 8.</param>
        /// <param name="stopBits">Stop bits per frame. Default <see cref="StopBits.One"/>.</param>
        /// <param name="handshake">Flow control the port is opened with. Default <see cref="Handshake.None"/>, which is what every spec written before this field meant.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="portName"/> is null/empty.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="baudRate"/> is not positive.</exception>
        public SerialPortTransport(string portName, int baudRate = 9600, Parity parity = Parity.None, int dataBits = 8, StopBits stopBits = StopBits.One, Handshake handshake = Handshake.None)
        {
            if (string.IsNullOrWhiteSpace(portName)) throw new ArgumentException("Serial port name is empty.", nameof(portName));
            if (baudRate <= 0) throw new ArgumentOutOfRangeException(nameof(baudRate), "Baud rate must be positive.");
            _portName = portName;
            _baudRate = baudRate;
            _parity = parity;
            _dataBits = dataBits;
            _stopBits = stopBits;
            _handshake = handshake;
            _state = ConsoleTransportState.Idle;
        }

        /// <inheritdoc />
        public string Name
        {
            get
            {
                string format = SerialLineFormat.Format(_parity, _dataBits, _stopBits);
                string flow = SerialLineFormat.FormatFlow(_handshake);
                bool defaultFormat = string.Equals(format, SerialLineFormat.Default, StringComparison.Ordinal);
                bool defaultFlow = _handshake == Handshake.None;
                if (defaultFormat && defaultFlow) return "serial:" + _portName + ":" + _baudRate;
                if (defaultFlow) return "serial:" + _portName + ":" + _baudRate + ":" + format;
                return "serial:" + _portName + ":" + _baudRate + ":" + format + ":" + flow;
            }
        }

        /// <inheritdoc />
        public ConsoleTransportState State => _state;

        /// <inheritdoc />
        public event ConsoleTransportStateChanged? OnStateChanged;

        /// <inheritdoc />
        public void Attach(IMachineConsole console)
        {
            if (console == null) throw new ArgumentNullException(nameof(console));
            if (ReferenceEquals(console, _console)) return;
            if (_console != null) Detach();

            _console = console;
            _shutdown = false;
            TransitionTo(ConsoleTransportState.Opening, string.Empty);

            try
            {
                _port = new SerialPort(_portName, _baudRate, _parity, _dataBits, _stopBits)
                {
                    ReadTimeout = 100,    // ms — lets the reader loop notice Detach between bytes
                    WriteTimeout = 1000,
                    Handshake = _handshake,
                };
                StopParityErrorsBecomingQuestionMarks(_port);
                _port.ErrorReceived += OnPortError;
                _port.Open();
            }
            catch (Exception ex)
            {
                try { _port?.Dispose(); } catch { /* nothing useful to do */ }
                _port = null;
                _console = null;
                TransitionTo(ConsoleTransportState.Failed, ex.Message);
                return;
            }

            _console.OnByteOutput += OnMachineByteOutput;   // machine -> serial TX
            MirrorMachineSignals(_console);
            _readerThread = new Thread(ReaderLoop) { IsBackground = true, Name = "SerialPortTransport.Reader" };
            _readerThread.Start();
            TransitionTo(ConsoleTransportState.Open, string.Empty);
        }

        /// <inheritdoc />
        public void Detach()
        {
            if (_console == null) return;
            _shutdown = true;
            _console.OnByteOutput -= OnMachineByteOutput;
            if (_mirrored != null)
            {
                _mirrored.OnSignalChanged -= OnMachineSignalChanged;
                _mirrored = null;
            }
            _console = null;
            SerialPort? p = _port;
            _port = null;
            if (p != null) p.ErrorReceived -= OnPortError;
            try { p?.Close(); p?.Dispose(); } catch { /* closing must not throw */ }
            _readerThread = null;   // exits on _shutdown / read fault
            TransitionTo(ConsoleTransportState.Closed, string.Empty);
        }

        // machine -> serial: write the chip's emitted byte out the wire.
        private void OnMachineByteOutput(byte b)
        {
            SerialPort? p = _port;
            if (p == null) return;
            try
            {
                lock (_txLock)
                {
                    _txBuf[0] = b;
                    p.Write(_txBuf, 0, 1);
                }
            }
            catch { /* a write fault must not crash the emulation thread */ }
        }

        // serial -> machine: feed bytes arriving on the wire into the device's RX.
        /// <summary>
        /// How long the reader has spent waiting for the machine to take a byte, in milliseconds.
        /// Zero while the machine keeps up; anything else means the host is sending faster than
        /// the machine's own line carries, and nothing but flow control or a slower host will fix
        /// it.
        /// </summary>
        public int StalledMilliseconds => Volatile.Read(ref _stalledMilliseconds);

        /// <summary>
        /// The flow control the port was opened with.
        /// </summary>
        public Handshake Handshake => _handshake;

        /// <summary>
        /// How many parity, framing, overrun or break conditions the driver has reported since
        /// the port was opened. Zero on a healthy line; anything else means the framing or the
        /// cable is wrong, and some of the bytes the machine received are not what was sent.
        /// </summary>
        public int LineErrors => Volatile.Read(ref _lineErrors);

        /// <summary>
        /// The most recent condition the driver reported, or empty when there has been none.
        /// </summary>
        public string LastLineError => _lastLineError;

        /// <summary>
        /// Switches off the Windows driver's error-replacement character, so a byte the driver
        /// thinks failed its parity check reaches the machine as it was received instead of as
        /// a question mark.
        /// </summary>
        /// <param name="port">
        /// The port to configure, before it is opened.
        /// </param>
        /// <remarks>
        /// <para><b>The defect this exists for, measured 4 September 2026</b></para>
        /// A real ND host on COM11 at 115200 7E1 drew the PED editor's help screen into the
        /// emulated TDV-2215 with a "?" sprinkled through it - "PED HELP ME?NU", "7 for
        /// functi?ons" - moving to different places on each redraw. The question marks were
        /// INSERTED, not put in place of a missing character: the text around them was complete
        /// and one byte too long. RetroTerm on the same cable, same 115200 7E1, drew the same
        /// screen clean, and the port's own counters showed nothing dropped for back-pressure.
        /// <para><b>Where the byte comes from</b></para>
        /// <c>SerialPort.ParityReplace</c> defaults to 63, which is "?". Setting any parity other
        /// than None turns on the Windows DCB error character, so every byte the driver believes
        /// failed its parity check is handed to the application as that character. Nothing here
        /// ever set the property, so the default was in force on every serial line RetroCore has
        /// ever opened. RetroTerm hit the same defect on a SINTRAN listing on 30 August 2026 and
        /// fixed it the same way; its <c>SerialConnection.StopParityErrorsBecomingQuestionMarks</c>
        /// carries that write-up.
        /// <para><b>Why zero rather than another byte</b></para>
        /// Zero switches the replacement off, so a suspect byte arrives as it was received. An
        /// emulated terminal must never show a character the host did not send: a "?" in the
        /// middle of a word is indistinguishable from one the host meant, and it sends the reader
        /// hunting a fault in the emulator rather than in the cable. The errors are not swallowed,
        /// <see cref="OnPortError"/> logs them.
        /// <para><b>This does not fix the underlying line</b></para>
        /// Parity errors at that rate mean the framing or the cable is wrong. This stops the
        /// corruption reaching the screen and leaves the real fault visible in the log.
        /// </remarks>
        public static void StopParityErrorsBecomingQuestionMarks(SerialPort port)
        {
            if (port == null) throw new ArgumentNullException(nameof(port));
            port.ParityReplace = 0;
        }

        // The driver reporting a parity, framing, overrun or break condition. Counted rather than
        // hidden: a line producing these is misconfigured or noisy, and the counters are what say
        // so once the replacement character is no longer there to make it obvious.
        private void OnPortError(object sender, SerialErrorReceivedEventArgs e)
        {
            Interlocked.Increment(ref _lineErrors);
            _lastLineError = e.EventType.ToString();
        }

        /// <summary>
        /// Puts the machine's own DTR and RTS outputs onto the real port's pins, and keeps them
        /// there as the machine changes them.
        /// </summary>
        /// <param name="console">
        /// The port being bridged.
        /// </param>
        /// <remarks>
        /// A terminal drops DTR to tell the host it cannot take any more, and a host that is
        /// wired for it stops sending. That only works if the emulated terminal's pin reaches the
        /// wire, which is what this does. A port that has no modem-control signals is left alone,
        /// and so are the pins of a machine that never drives them.
        /// </remarks>
        private void MirrorMachineSignals(IMachineConsole console)
        {
            if (console is not ISerialPort serial)
            {
                return;
            }
            _mirrored = serial;
            ApplySignal(ConsoleSignal.Dtr, serial.GetSignal(ConsoleSignal.Dtr));
            ApplySignal(ConsoleSignal.Rts, serial.GetSignal(ConsoleSignal.Rts));
            serial.OnSignalChanged += OnMachineSignalChanged;
        }

        private void OnMachineSignalChanged(ConsoleSignal signal, bool asserted)
        {
            ApplySignal(signal, asserted);
        }

        // DTR and RTS are the machine's outputs, so they are ours to drive on the wire. DCD, DSR,
        // CTS and RI are inputs on that connector and are not ours to set.
        private void ApplySignal(ConsoleSignal signal, bool asserted)
        {
            SerialPort? p = _port;
            if (p == null)
            {
                return;
            }
            try
            {
                if (signal == ConsoleSignal.Dtr) p.DtrEnable = asserted;
                else if (signal == ConsoleSignal.Rts) p.RtsEnable = asserted;
            }
            catch
            {
                // A port that has gone away is the reader loop's problem, not this one's.
            }
        }

        private void ReaderLoop()
        {
            while (!_shutdown)
            {
                SerialPort? p = _port;
                if (p == null) break;
                int b;
                try { b = p.ReadByte(); }
                catch (TimeoutException) { continue; }   // no byte within ReadTimeout — re-check _shutdown
                catch { break; }                         // port closed / faulted
                if (b < 0) break;
                IMachineConsole? port = _console;
                if (port == null) break;
                if (!Deliver(port, (byte)b))
                {
                    break;
                }
            }
        }

        /// <summary>
        /// Hands one byte to the machine, waiting rather than throwing it away when the machine's
        /// buffer is full.
        /// </summary>
        /// <param name="port">
        /// The machine's port.
        /// </param>
        /// <param name="value">
        /// The byte off the wire.
        /// </param>
        /// <returns>
        /// True when the machine took it; false only when the transport is shutting down.
        /// </returns>
        /// <remarks>
        /// <para>This used to be one call whose result was discarded, which meant a machine slower
        /// than the wire lost text with nothing anywhere reporting it. A host at 115200 into a
        /// terminal whose line runs at 9600 fills any buffer in a second, and the bytes that did
        /// not fit simply vanished.</para>
        /// <para>Waiting instead pushes the back-pressure where it can do something: the bytes
        /// pile up in the driver's own receive buffer, and a port opened with rtscts flow control
        /// then drops RTS and the sender stops. With no flow control the driver's buffer overruns
        /// instead, which is a reported overrun rather than a silent loss.
        /// <see cref="StalledMilliseconds"/> counts how long has been spent waiting, because a
        /// line that stalls is a line whose two ends disagree about speed.</para>
        /// </remarks>
        private bool Deliver(IMachineConsole port, byte value)
        {
            if (port.TryWriteByte(value))
            {
                return true;
            }
            while (!_shutdown)
            {
                Thread.Sleep(1);
                Interlocked.Increment(ref _stalledMilliseconds);
                if (!ReferenceEquals(_console, port))
                {
                    return false;
                }
                if (port.TryWriteByte(value))
                {
                    return true;
                }
            }
            return false;
        }

        private void TransitionTo(ConsoleTransportState next, string reason)
        {
            if (_state == next) return;
            _state = next;
            OnStateChanged?.Invoke(next, reason);
        }
    }
}
#endif
