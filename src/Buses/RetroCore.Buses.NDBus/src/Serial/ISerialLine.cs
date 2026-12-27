//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO.Ports;

namespace RetroCore.Buses.NDBus.Serial
{
    /// <summary>
    /// The few things <see cref="SerialModem"/> needs from a host serial port.
    /// </summary>
    /// <remarks>
    /// This exists so the modem can be tested without a real COM port: the tests hand it a fake
    /// line, and the emulator hands it <see cref="SystemSerialLine"/>, which is a thin wrapper
    /// round <see cref="SerialPort"/>.
    /// </remarks>
    public interface ISerialLine : IDisposable
    {
        /// <summary>
        /// The host name of the port, for example COM10 or /dev/ttyACM0.
        /// </summary>
        string PortName { get; }

        /// <summary>
        /// True while the port is open.
        /// </summary>
        bool IsOpen { get; }

        /// <summary>
        /// Open the port. Throws when the port does not exist or is in use.
        /// </summary>
        void Open();

        /// <summary>
        /// Close the port. Must not throw.
        /// </summary>
        void Close();

        /// <summary>
        /// Read up to <paramref name="count"/> bytes. Blocks until at least one byte arrives, and
        /// throws <see cref="TimeoutException"/> when none came within the read timeout. Any other
        /// exception means the port has gone (closed, or the USB device was unplugged).
        /// </summary>
        int Read(byte[] buffer, int offset, int count);

        /// <summary>
        /// Write bytes out of the port.
        /// </summary>
        void Write(byte[] buffer, int offset, int count);

        /// <summary>
        /// Our DTR output pin.
        /// </summary>
        bool DtrEnable { get; set; }

        /// <summary>
        /// Our RTS output pin.
        /// </summary>
        bool RtsEnable { get; set; }

        /// <summary>
        /// The DSR input pin, as the far end drives it.
        /// </summary>
        bool DsrHolding { get; }

        /// <summary>
        /// The CTS input pin, as the far end drives it.
        /// </summary>
        bool CtsHolding { get; }

        /// <summary>
        /// The carrier detect (DCD) input pin, as the far end drives it.
        /// </summary>
        bool CDHolding { get; }
    }

    /// <summary>
    /// <see cref="ISerialLine"/> over a real host port (<see cref="SerialPort"/>), opened 8N1 with
    /// no flow control.
    /// </summary>
    public sealed class SystemSerialLine : ISerialLine
    {
        private readonly SerialPort _port;

        /// <summary>
        /// Create the line. The port is not opened until <see cref="Open"/>.
        /// </summary>
        /// <param name="portName">
        /// COMn on Windows, /dev/tty* elsewhere.
        /// </param>
        /// <param name="baudRate">
        /// Line speed. A USB CDC port ignores it; a real UART needs it.
        /// </param>
        public SystemSerialLine(string portName, int baudRate)
        {
            _port = new SerialPort(portName, baudRate, Parity.None, 8, StopBits.One)
            {
                Handshake = Handshake.None,
                // Short read timeout so the reader thread notices Stop() between bytes.
                ReadTimeout = 100,
                WriteTimeout = 1000,
                // Raw bytes both ways: no parity replacement character, no discarding of nulls.
                // The HDLC frames carry 0x00 bytes and must pass unchanged.
                ParityReplace = 0,
                DiscardNull = false,
                ReadBufferSize = 65536,
                WriteBufferSize = 65536,
            };
        }

        /// <inheritdoc />
        public string PortName => _port.PortName;

        /// <inheritdoc />
        public bool IsOpen => _port.IsOpen;

        /// <inheritdoc />
        public void Open() => _port.Open();

        /// <inheritdoc />
        public void Close()
        {
            try { _port.Close(); } catch { /* closing a port that has vanished must not throw */ }
        }

        /// <inheritdoc />
        public int Read(byte[] buffer, int offset, int count) => _port.Read(buffer, offset, count);

        /// <inheritdoc />
        public void Write(byte[] buffer, int offset, int count) => _port.Write(buffer, offset, count);

        /// <inheritdoc />
        public bool DtrEnable { get => _port.DtrEnable; set => _port.DtrEnable = value; }

        /// <inheritdoc />
        public bool RtsEnable { get => _port.RtsEnable; set => _port.RtsEnable = value; }

        /// <inheritdoc />
        public bool DsrHolding => _port.DsrHolding;

        /// <inheritdoc />
        public bool CtsHolding => _port.CtsHolding;

        /// <inheritdoc />
        public bool CDHolding => _port.CDHolding;

        /// <inheritdoc />
        public void Dispose()
        {
            Close();
            try { _port.Dispose(); } catch { /* nothing useful to do */ }
        }
    }
}
