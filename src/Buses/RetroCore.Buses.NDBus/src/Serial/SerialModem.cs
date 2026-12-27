//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Threading;
using RetroCore.Buses.NDBus.Telnet;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus.Serial
{
    /// <summary>
    /// <see cref="IModem"/> over a host serial port, so the HDLC controller can talk to a USB HDLC
    /// gateway (the ESP32 HDLCGW or the Pi Pico RC422Dev) on its USB CDC serial port, or to a real
    /// UART.
    /// </summary>
    /// <remarks>
    /// <para><b>The bytes are passed unchanged, both ways.</b> The HDLC controller already sends
    /// RFC 1662 style frames (0x7E flag, 0x7D escape, FCS) to the modem - the same bytes
    /// <see cref="TelnetModem"/> puts on TCP - and the gateways expect exactly those bytes on their
    /// serial port. Nothing here adds, removes or changes a byte.</para>
    /// <para><b>The port pins.</b> DTR and RTS are raised when the port opens and held up until it
    /// closes: the gateways read DTR as "the host program is there", which is true for as long as
    /// the emulator holds the port. The guest's own DTR/RTS (set through <see cref="SetDTR"/> and
    /// <see cref="SetRTS"/>) are NOT copied to the port pins, because they mean something else
    /// (the ND line being enabled), and dropping the gateway's "host present" every time SINTRAN
    /// toggles the line would make the gateway reset.</para>
    /// <para><b>The signals the controller sees</b> work exactly like <see cref="TelnetModem"/>:
    /// DSR and carrier (signal detect) go up when the port opens, <see cref="OnConnected"/> fires
    /// true (the controller turns that into CTS / ready-for-sending), the guest's DTR is looped back
    /// to DSR by the controller itself. The real DSR / CTS / DCD input pins are not used for this,
    /// because a USB CDC device often never reports them and the line would then never come up.
    /// They are still readable for diagnosis through <see cref="PortDsr"/>, <see cref="PortCts"/>
    /// and <see cref="PortCd"/>.</para>
    /// <para><b>A vanished port</b> (USB unplugged): the reader thread sees the read fail, logs it
    /// as an error, drops carrier, DSR and the connection, and stops. Sends after that are thrown
    /// away. The emulator keeps running. The port is not reopened by itself; remove and add the
    /// device again once the gateway is back.</para>
    /// </remarks>
    public sealed class SerialModem : IModem, IDisposable
    {
        /// <summary>
        /// Line speed used when the configuration does not give one.
        /// </summary>
        public const int DefaultBaudRate = 115200;

        private readonly ISerialLine _line;
        private readonly object _txLock = new object();

        // The reader thread's own buffer. It is handed to OnReceivedData with a length, the same
        // way TelnetModem hands over its receive buffer; listeners must copy what they keep.
        private readonly byte[] _rxBuffer = new byte[4096];

        // One-byte buffer for SendByte (SerialPort.Write wants an array). Guarded by _txLock.
        private readonly byte[] _oneByte = new byte[1];

        private Thread? _readerThread;
        private volatile bool _stopping;
        private volatile bool _lost;
        private int _lostFlag; // 0 = not reported yet, 1 = reported (set with Interlocked)
        private bool _disposed;

        // Emulated modem-side signals (what the HDLC controller sees), same meaning as in TelnetModem.
        private bool _dataTerminalReady;

        /// <inheritdoc />
        public event ReceivedDataDelegate? OnReceivedData;
        /// <inheritdoc />
        public event PinChangedDelegate? OnDataSetReady;
        /// <inheritdoc />
        public event PinChangedDelegate? OnRequestToSend;
        /// <inheritdoc />
        public event PinChangedDelegate? OnDataTerminalReady;
        /// <inheritdoc />
        public event PinChangedDelegate? OnRingIndicator;
        /// <inheritdoc />
        public event PinChangedDelegate? OnSignalDetector;
        /// <inheritdoc />
        public event PinChangedDelegate? OnClearToSend;
        /// <inheritdoc />
        public event PinChangedDelegate? OnConnected;

        /// <summary>
        /// Raised once, from the reader thread, when the port fails while open (for example the USB
        /// device was unplugged). The text is the error the host reported.
        /// </summary>
        public event Action<string>? OnPortLost;

        /// <summary>
        /// Create a modem on a real host serial port. The port is opened by <see cref="Open"/>.
        /// </summary>
        /// <param name="portName">
        /// COMn on Windows, /dev/tty* elsewhere.
        /// </param>
        /// <param name="baudRate">
        /// Line speed; ignored by USB CDC ports, used by real UARTs.
        /// </param>
        public SerialModem(string portName, int baudRate = DefaultBaudRate)
            : this(new SystemSerialLine(portName, baudRate), baudRate)
        {
        }

        /// <summary>
        /// Create a modem on any <see cref="ISerialLine"/> (the tests pass a fake one).
        /// </summary>
        /// <param name="line">
        /// The port to use. The modem owns it and disposes it.
        /// </param>
        /// <param name="baudRate">
        /// Line speed, kept for display only.
        /// </param>
        public SerialModem(ISerialLine line, int baudRate = DefaultBaudRate)
        {
            _line = line ?? throw new ArgumentNullException(nameof(line));
            BaudRate = baudRate;
        }

        /// <summary>
        /// The host port name.
        /// </summary>
        public string PortName => _line.PortName;

        /// <summary>
        /// The configured line speed.
        /// </summary>
        public int BaudRate { get; }

        /// <summary>
        /// True after the port failed while open; nothing more is sent or received.
        /// </summary>
        public bool PortLost => _lost;

        /// <summary>
        /// The real DSR input pin of the port (diagnosis only; false when the port is not open).
        /// </summary>
        public bool PortDsr => ReadPin(0);

        /// <summary>
        /// The real CTS input pin of the port (diagnosis only; false when the port is not open).
        /// </summary>
        public bool PortCts => ReadPin(1);

        /// <summary>
        /// The real DCD input pin of the port (diagnosis only; false when the port is not open).
        /// </summary>
        public bool PortCd => ReadPin(2);

        /// <inheritdoc />
        public bool RingIndicator { get; private set; }

        /// <inheritdoc />
        public bool DataSetReady { get; private set; }

        /// <inheritdoc />
        public bool SignalDetector { get; private set; }

        /// <inheritdoc />
        public bool ClearToSend { get; private set; }

        /// <inheritdoc />
        public bool RequestToSend { get; private set; }

        /// <inheritdoc />
        public bool IsConnected { get; private set; }

        /// <summary>
        /// Parse a serial port spec: <c>COM10</c>, <c>COM10:115200</c>, <c>/dev/ttyACM0</c> or
        /// <c>/dev/ttyACM0:115200</c>. With no speed given the speed is <see cref="DefaultBaudRate"/>.
        /// </summary>
        /// <returns>
        /// False when the name is empty or the part after the last colon is not a positive number.
        /// </returns>
        public static bool TryParseSpec(string? spec, out string portName, out int baudRate)
        {
            portName = string.Empty;
            baudRate = DefaultBaudRate;
            if (string.IsNullOrWhiteSpace(spec)) return false;

            string s = spec.Trim();
            int colon = s.LastIndexOf(':');
            if (colon < 0)
            {
                portName = s;
                return true;
            }

            string name = s.Substring(0, colon).Trim();
            string speed = s.Substring(colon + 1).Trim();
            if (name.Length == 0) return false;
            if (!int.TryParse(speed, out int b) || b <= 0) return false;

            portName = name;
            baudRate = b;
            return true;
        }

        /// <summary>
        /// Parse the legacy HDLC proxy string form <c>SERIAL;COM10;115200</c> or <c>SERIAL;COM10</c>
        /// (the serial sibling of <c>SERVER;host;port</c> and <c>CLIENT;host;port</c>).
        /// </summary>
        /// <returns>
        /// False when the string does not start with SERIAL, has no port name, or has a speed that is not a positive number.
        /// </returns>
        public static bool TryParseProxy(string? proxy, out string portName, out int baudRate)
        {
            portName = string.Empty;
            baudRate = DefaultBaudRate;
            if (string.IsNullOrEmpty(proxy)) return false;

            string[] parts = proxy.Split(';');
            if (parts.Length < 2 || parts.Length > 3) return false;
            if (!string.Equals(parts[0].Trim(), "SERIAL", StringComparison.OrdinalIgnoreCase)) return false;

            string name = parts[1].Trim();
            if (name.Length == 0) return false;

            if (parts.Length == 3)
            {
                string speed = parts[2].Trim();
                if (speed.Length > 0)
                {
                    if (!int.TryParse(speed, out int b) || b <= 0) return false;
                    baudRate = b;
                }
            }

            portName = name;
            return true;
        }

        /// <summary>
        /// Open the port, raise DTR and RTS, and start the reader thread.
        /// </summary>
        /// <returns>
        /// True when the port opened. On failure the error is logged and the modem stays unconnected.
        /// </returns>
        public bool Open()
        {
            if (_disposed) return false;
            if (_readerThread != null) return true;

            try
            {
                _line.Open();
                // The gateways treat DTR as "host present". RTS goes up too, for UART bridges
                // wired for it.
                _line.DtrEnable = true;
                _line.RtsEnable = true;
            }
            catch (Exception ex)
            {
                Logger.Log($"SERIAL_MODEM: could not open {_line.PortName}: {ex.Message}", Logger.LogLevel.Error);
                _line.Close();
                return false;
            }

            _stopping = false;
            _lost = false;
            Interlocked.Exchange(ref _lostFlag, 0);
            _readerThread = new Thread(ReaderLoop) { IsBackground = true, Name = "SerialModem.Reader " + _line.PortName };
            _readerThread.Start();

            // Same start-up signals as TelnetModem: the modem is ready and there is carrier.
            SetDSR(true);
            SetSI(true);
            SetConnected(true);

            Logger.Log($"SERIAL_MODEM: opened {_line.PortName} at {BaudRate} 8N1, DTR and RTS raised", Logger.LogLevel.Device);
            return true;
        }

        /// <summary>
        /// <see cref="IModem"/> entry point. A serial port has no server or client side and no host
        /// or TCP port, so the arguments are ignored and this is the same as <see cref="Open"/>.
        /// </summary>
        public bool StartModem(bool isServer, string hostname, int port) => Open();

        /// <inheritdoc />
        public void Stop()
        {
            Thread? t = _readerThread;
            if (t == null) return;
            _stopping = true;
            _readerThread = null;

            try { _line.DtrEnable = false; } catch { /* port may already be gone */ }
            try { _line.RtsEnable = false; } catch { /* port may already be gone */ }
            _line.Close();

            // The reader wakes within its read timeout; do not wait for ever on a stuck driver.
            if (t != Thread.CurrentThread) t.Join(1000);

            if (IsConnected) SetConnected(false);
            SetSI(false);
            Logger.Log($"SERIAL_MODEM: closed {_line.PortName}", Logger.LogLevel.Device);
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (_disposed) return;
            Stop();
            _disposed = true;
            _line.Dispose();
        }

        /// <inheritdoc />
        public void Tick()
        {
            // Nothing to do: the reader thread raises OnReceivedData as soon as bytes arrive.
        }

        /// <inheritdoc />
        public void SendByte(byte value)
        {
            if (!CanSend()) return;
            lock (_txLock)
            {
                _oneByte[0] = value;
                WriteLocked(_oneByte, 0, 1);
            }
        }

        /// <inheritdoc />
        public void SendBytes(byte[]? data)
        {
            if (data == null || data.Length == 0 || !CanSend()) return;
            lock (_txLock)
            {
                WriteLocked(data, 0, data.Length);
            }
        }

        /// <inheritdoc />
        public void SendBytes(ReadOnlySpan<byte> data)
        {
            if (data.IsEmpty || !CanSend()) return;
            // SerialPort only writes arrays; rent one rather than allocate per frame.
            byte[] rented = System.Buffers.ArrayPool<byte>.Shared.Rent(data.Length);
            try
            {
                data.CopyTo(rented);
                lock (_txLock)
                {
                    WriteLocked(rented, 0, data.Length);
                }
            }
            finally
            {
                System.Buffers.ArrayPool<byte>.Shared.Return(rented);
            }
        }

        /// <summary>
        /// The guest's DTR. Fires <see cref="OnDataTerminalReady"/> (the controller loops it back to
        /// DSR). Not copied to the port pin - see the class remarks.
        /// </summary>
        public void SetDTR(bool pinValue)
        {
            if (pinValue == _dataTerminalReady) return;
            _dataTerminalReady = pinValue;
            OnDataTerminalReady?.Invoke(pinValue);
        }

        /// <summary>
        /// Set the DSR the controller sees.
        /// </summary>
        public void SetDSR(bool pinValue)
        {
            if (pinValue == DataSetReady) return;
            DataSetReady = pinValue;
            OnDataSetReady?.Invoke(pinValue);
        }

        /// <summary>
        /// Set the CTS (ready for sending) the controller sees.
        /// </summary>
        public void SetCTS(bool pinValue)
        {
            if (pinValue == ClearToSend) return;
            ClearToSend = pinValue;
            OnClearToSend?.Invoke(pinValue);
        }

        /// <summary>
        /// The guest's RTS (RQTS). Fires <see cref="OnRequestToSend"/>. Not copied to the port pin -
        /// see the class remarks.
        /// </summary>
        public void SetRTS(bool pinValue)
        {
            if (pinValue == RequestToSend) return;
            RequestToSend = pinValue;
            OnRequestToSend?.Invoke(pinValue);
        }

        private void SetSI(bool pinValue)
        {
            if (pinValue == SignalDetector) return;
            SignalDetector = pinValue;
            OnSignalDetector?.Invoke(pinValue);
        }

        private void SetConnected(bool state)
        {
            IsConnected = state;
            OnConnected?.Invoke(state);
        }

        private bool CanSend() => _readerThread != null && !_lost && !_stopping;

        // Caller holds _txLock. A failed write means the port has gone; report it once and stop sending.
        private void WriteLocked(byte[] buffer, int offset, int count)
        {
            try
            {
                _line.Write(buffer, offset, count);
            }
            catch (TimeoutException)
            {
                // The far end did not take the bytes within the write timeout. The frame is lost;
                // the HDLC protocol above resends it. The port itself is still there.
                Logger.Log($"SERIAL_MODEM: write timeout on {_line.PortName}, {count} bytes dropped", Logger.LogLevel.Error);
            }
            catch (Exception ex)
            {
                ReportLost(ex.Message);
            }
        }

        private void ReaderLoop()
        {
            while (!_stopping)
            {
                int n;
                try
                {
                    n = _line.Read(_rxBuffer, 0, _rxBuffer.Length);
                }
                catch (TimeoutException)
                {
                    continue; // no byte within the read timeout - check _stopping again
                }
                catch (Exception ex)
                {
                    if (!_stopping) ReportLost(ex.Message);
                    return;
                }

                if (n <= 0) continue;

                ReceivedDataDelegate? handler = OnReceivedData;
                if (handler == null) continue;
                try
                {
                    handler(_rxBuffer, n);
                }
                catch (Exception ex)
                {
                    // A listener's fault must not kill the reader thread.
                    Logger.Log($"SERIAL_MODEM: OnReceivedData listener threw: {ex.Message}", Logger.LogLevel.Device);
                }
            }
        }

        // The port failed while open (USB unplug, driver error). Logged as an error, signals
        // dropped, reported once. The emulator keeps running.
        private void ReportLost(string reason)
        {
            // The reader thread and a sending thread can both see the failure at the same moment;
            // only the first one through reports it.
            if (Interlocked.Exchange(ref _lostFlag, 1) != 0) return;
            _lost = true;
            Logger.Log($"SERIAL_MODEM: port {_line.PortName} lost: {reason}", Logger.LogLevel.Error);
            try
            {
                SetSI(false);
                SetDSR(false);
                if (IsConnected) SetConnected(false);
                OnPortLost?.Invoke(reason);
            }
            catch (Exception ex)
            {
                Logger.Log($"SERIAL_MODEM: listener threw while reporting lost port: {ex.Message}", Logger.LogLevel.Device);
            }
        }

        private bool ReadPin(int which)
        {
            try
            {
                if (!_line.IsOpen) return false;
                if (which == 0) return _line.DsrHolding;
                if (which == 1) return _line.CtsHolding;
                return _line.CDHolding;
            }
            catch
            {
                return false; // port gone; the reader reports it
            }
        }
    }
}
