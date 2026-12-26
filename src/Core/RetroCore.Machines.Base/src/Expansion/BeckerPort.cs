//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Net.Sockets;
using RetroCore.Abstractions.Chips;
using RetroCore.Common;

namespace RetroCore.Machines.Base.Expansion
{
    /// <summary>
    /// One byte that crossed the Becker port.
    /// </summary>
    /// <param name="value">
    /// The byte.
    /// </param>
    /// <param name="toServer">
    /// True for a byte the guest sent, false for one the guest read from the server.
    /// </param>
    public delegate void BeckerByteHandler(byte value, bool toServer);

    /// <summary>
    /// The "Becker port": two bytes of I/O space that carry the DriveWire protocol over a TCP connection to a
    /// DriveWire server instead of over the bit-banger serial line.
    /// </summary>
    /// <remarks>
    /// <para>
    /// There is no Becker port chip on a real CoCo or Dragon. The XRoar manual (doc/xroar.texi, "Becker port") calls it
    /// "an emulator-only feature that enables it to connect to a server using a TCP connection", seen by the guest as
    /// a memory-mapped device, with the server at 127.0.0.1:65504 by default, "matching the defaults for DriveWire 4".
    /// </para>
    /// <para>
    /// The two registers, from the guest code that uses them (NitrOS-9 level1/modules/dwread/dwread_becker.asm and
    /// dwwrite/dwwrite_becker.asm, Toolshed hdbdos/dwread.asm; all assemble with <c>BECKBASE equ $FF41</c> on the
    /// CoCo):
    /// </para>
    /// <list type="bullet">
    /// <item><description>base + 0, status (read): bit 1 set when the server has sent a byte that has not been read yet.
    /// The guest waits with <c>ldb BECKBASE / bitb #$02 / beq loop</c>.</description></item>
    /// <item><description>base + 1, data: a read takes the next byte the server sent; a write sends one byte to the
    /// server.</description></item>
    /// </list>
    /// <para>
    /// The bytes are passed on in order in both directions, with no framing of their own: the DriveWire protocol is
    /// the whole content. A data read with nothing waiting returns 0. Writing the status register does nothing.
    /// </para>
    /// <para>
    /// The port is off (<see cref="IChip.IsEnabled"/> false, so the bus does not route its addresses here) until
    /// <see cref="Connect"/> succeeds. A machine attaches it ahead of any device whose window covers the same
    /// addresses (the CoCo floppy controller claims $FF40-$FF4B), so that it answers its two addresses while it is on.
    /// </para>
    /// <para>
    /// The socket is read without blocking. The guest's read loop has no timeout of its own (dwread_becker.asm:
    /// "There is no timeout currently on here"), so while the server has not answered yet, the guest simply keeps
    /// polling the status register, as it would on a real link.
    /// </para>
    /// </remarks>
    [Chip(0,
        Name = "Becker port",
        Description = "DriveWire over TCP: status (bit 1 = byte waiting) and data register, an emulator-only device")]
    [ChipRegisterMap(typeof(BeckerPortRegister))]
    public sealed class BeckerPort : IMemoryDevice, IDisposable
    {
        /// <summary>
        /// Server host the guest software expects by default.
        /// </summary>
        public const string DefaultHost = "127.0.0.1";

        /// <summary>
        /// TCP port of a DriveWire 4 server, the default for the Becker port.
        /// </summary>
        public const int DefaultPort = 65504;

        /// <summary>
        /// Status register address on the CoCo 1, 2 and 3 (<c>BECKBASE equ $FF41</c>); the data register follows it.
        /// </summary>
        public const uint CocoStatusAddress = 0xFF41;

        /// <summary>
        /// Status register address on the Dragon: XRoar's DragonDOS cartridge answers status at $FF49 and data at
        /// $FF4A (src/dragondos.c, the <c>A &amp; 8</c> half of $FF40-$FF4F, offsets 1 and 2).
        /// </summary>
        public const uint DragonStatusAddress = 0xFF49;

        // Status bit 1: a byte from the server is waiting.
        private const byte ByteWaiting = 0x02;

        private const uint StatusOffset = 0;
        private const uint DataOffset = 1;

        // Bytes taken from the socket in one go. A DriveWire reply is at most a 256-byte sector plus checksum, so this
        // holds any one reply.
        private const int ReceiveBufferSize = 512;

        private readonly uint _startAddress;
        private readonly byte[] _receive = new byte[ReceiveBufferSize];
        private readonly byte[] _sendOne = new byte[1];
        private int _receiveHead;
        private int _receiveCount;
        private ushort _memoryType;
        private Socket? _socket;
        private bool _lostReported;

        /// <summary>
        /// Creates the port. It stays off until <see cref="Connect"/> is called.
        /// </summary>
        /// <param name="statusAddress">
        /// Address of the status register; the data register is the next address.
        /// </param>
        /// <param name="name">
        /// Diagnostic name.
        /// </param>
        public BeckerPort(uint statusAddress, string name = "Becker")
        {
            _startAddress = statusAddress;
            Name = name;
            IsEnabled = false;
        }

        /// <summary>
        /// Raised for every byte the guest sends or reads, in order, for tracing the DriveWire conversation.
        /// </summary>
        public event BeckerByteHandler? ByteTransferred;

        /// <inheritdoc/>
        public string Name { get; }

        /// <inheritdoc/>
        public string ChipType => "Becker port";

        /// <inheritdoc/>
        public bool IsEnabled { get; set; }

        /// <summary>
        /// True while a server connection is open.
        /// </summary>
        public bool IsConnected => _socket != null;

        /// <summary>
        /// The server the port is connected to, as host:port, or empty when it is not connected.
        /// </summary>
        public string Server { get; private set; } = string.Empty;

        /// <summary>
        /// Bytes received from the server since the port was connected.
        /// </summary>
        public long BytesReceived { get; private set; }

        /// <summary>
        /// Bytes sent to the server since the port was connected.
        /// </summary>
        public long BytesSent { get; private set; }

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _startAddress + DataOffset;

        /// <inheritdoc/>
        public uint Size => DataOffset + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// Parses a server given on the command line: empty or "true" means <see cref="DefaultHost"/>:<see cref="DefaultPort"/>,
        /// "HOST:PORT" names both, and "PORT" alone a port on <see cref="DefaultHost"/>.
        /// </summary>
        /// <param name="value">
        /// The option value.
        /// </param>
        /// <param name="host">
        /// The host.
        /// </param>
        /// <param name="port">
        /// The TCP port.
        /// </param>
        /// <returns>
        /// False when the value is not one of those forms.
        /// </returns>
        public static bool TryParseServer(string value, out string host, out int port)
        {
            host = DefaultHost;
            port = DefaultPort;
            string v = value == null ? string.Empty : value.Trim();
            if (v.Length == 0 || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            int colon = v.LastIndexOf(':');
            string portText = v;
            if (colon >= 0)
            {
                host = v.Substring(0, colon).Trim();
                portText = v.Substring(colon + 1).Trim();
                if (host.Length == 0)
                {
                    return false;
                }
            }

            return int.TryParse(portText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out port)
                && port > 0 && port <= 65535;
        }

        /// <summary>
        /// Applies the <c>becker</c> machine option from a command line: <c>--becker</c>, <c>--becker=PORT</c> or
        /// <c>--becker=HOST:PORT</c> connects to that DriveWire server; <c>--becker=off</c> disconnects.
        /// </summary>
        /// <remarks>
        /// The connection is made here, so a server that is not there is reported at once instead of showing up as a
        /// guest that waits for ever. Tokens that are not the <c>becker</c> option are left alone.
        /// </remarks>
        /// <param name="args">
        /// The machine's command-line tokens.
        /// </param>
        /// <returns>
        /// True when the option was given.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// The value is not a server, or the server could not be reached.
        /// </exception>
        public bool ApplyOption(string[] args)
        {
            bool seen = false;
            if (args == null)
            {
                return false;
            }

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                string value;
                if (string.Equals(a, "--becker", StringComparison.OrdinalIgnoreCase))
                {
                    value = string.Empty;
                }
                else if (a.StartsWith("--becker=", StringComparison.OrdinalIgnoreCase))
                {
                    value = a.Substring("--becker=".Length);
                }
                else
                {
                    continue;
                }

                seen = true;
                if (string.Equals(value, "off", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(value, "false", StringComparison.OrdinalIgnoreCase))
                {
                    Disconnect();
                    continue;
                }

                if (!TryParseServer(value, out string host, out int port))
                {
                    throw new ArgumentException("--becker: expected HOST:PORT, PORT or nothing, got '" + value + "'.");
                }

                try
                {
                    Connect(host, port);
                }
                catch (SocketException ex)
                {
                    throw new ArgumentException("--becker: no DriveWire server at " + host + ":"
                        + port.ToString(System.Globalization.CultureInfo.InvariantCulture) + " (" + ex.Message + ").", ex);
                }
            }

            return seen;
        }

        /// <summary>
        /// Opens the TCP connection to the DriveWire server and turns the port on.
        /// </summary>
        /// <remarks>
        /// An open connection is closed first. Bytes still waiting from the old connection are dropped.
        /// </remarks>
        /// <param name="host">
        /// Server host.
        /// </param>
        /// <param name="port">
        /// Server TCP port.
        /// </param>
        /// <exception cref="SocketException">
        /// The server could not be reached.
        /// </exception>
        public void Connect(string host, int port)
        {
            Disconnect();

            Socket socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
            try
            {
                socket.Connect(host, port);
            }
            catch
            {
                socket.Dispose();
                throw;
            }

            // Each guest write is one byte and the server answers a whole request: without NoDelay the stack holds
            // the last bytes of a request back waiting for more.
            socket.NoDelay = true;
            socket.Blocking = false;

            _socket = socket;
            _receiveHead = 0;
            _receiveCount = 0;
            _lostReported = false;
            BytesReceived = 0;
            BytesSent = 0;
            Server = host + ":" + port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            IsEnabled = true;
            Logger.Log("[Becker] " + Name + " connected to DriveWire server " + Server + ", status $" + _startAddress.ToString("X4")
                + ", data $" + (_startAddress + DataOffset).ToString("X4"), Logger.LogLevel.Machine);
        }

        /// <summary>
        /// Closes the server connection and turns the port off.
        /// </summary>
        public void Disconnect()
        {
            Socket? socket = _socket;
            _socket = null;
            IsEnabled = false;
            Server = string.Empty;
            _receiveHead = 0;
            _receiveCount = 0;
            if (socket != null)
            {
                socket.Dispose();
            }
        }

        /// <inheritdoc/>
        public void Dispose() => Disconnect();

        /// <summary>
        /// The reset line. The port has no state of its own beyond the connection, which a reset does not touch.
        /// </summary>
        public void Reset()
        {
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _startAddress + DataOffset;

        /// <inheritdoc/>
        public byte ReadByte(uint address) => ReadImpl(address, peek: false);

        /// <summary>
        /// Debug-safe read: the status as the guest would see it from what is already buffered, and the next data byte
        /// without taking it.
        /// </summary>
        /// <param name="address">
        /// Status or data address.
        /// </param>
        /// <returns>
        /// The register value.
        /// </returns>
        public byte PeekByte(uint address) => ReadImpl(address, peek: true);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            if (address - _startAddress != DataOffset)
            {
                return;
            }

            Socket? socket = _socket;
            if (socket == null)
            {
                return;
            }

            _sendOne[0] = value;
            try
            {
                // One byte on a non-blocking socket: the send buffer is only full when the server has stopped reading,
                // and then the byte is lost the same way it would be on a dead serial line.
                if (socket.Send(_sendOne, 0, 1, SocketFlags.None, out SocketError error) == 1)
                {
                    BytesSent++;
                    ByteTransferred?.Invoke(value, true);
                }
                else if (error != SocketError.WouldBlock)
                {
                    ReportLost(error.ToString());
                }
            }
            catch (ObjectDisposedException)
            {
                ReportLost("socket closed");
            }
        }

        private byte ReadImpl(uint address, bool peek)
        {
            uint offset = address - _startAddress;
            if (offset == StatusOffset)
            {
                if (!peek)
                {
                    Fill();
                }

                return _receiveCount > 0 ? ByteWaiting : (byte)0;
            }

            if (offset != DataOffset)
            {
                return 0;
            }

            if (!peek)
            {
                Fill();
            }

            if (_receiveCount == 0)
            {
                return 0;
            }

            byte value = _receive[_receiveHead];
            if (!peek)
            {
                _receiveHead++;
                _receiveCount--;
                ByteTransferred?.Invoke(value, false);
                if (_receiveCount == 0)
                {
                    _receiveHead = 0;
                }
            }

            return value;
        }

        // Takes what the server has sent into the buffer, once the buffer is empty. Never waits.
        private void Fill()
        {
            Socket? socket = _socket;
            if (socket == null || _receiveCount > 0)
            {
                return;
            }

            int got;
            SocketError error;
            try
            {
                got = socket.Receive(_receive, 0, ReceiveBufferSize, SocketFlags.None, out error);
            }
            catch (ObjectDisposedException)
            {
                ReportLost("socket closed");
                return;
            }

            if (got > 0)
            {
                _receiveHead = 0;
                _receiveCount = got;
                BytesReceived += got;
                return;
            }

            if (error == SocketError.WouldBlock)
            {
                return;
            }

            // Zero bytes with no error is the server closing the connection.
            ReportLost(error == SocketError.Success ? "the server closed the connection" : error.ToString());
        }

        // A lost server is reported once. The port stays on and reads "nothing waiting", which is what the guest
        // would see on a real link with nobody at the other end.
        private void ReportLost(string reason)
        {
            if (_lostReported)
            {
                return;
            }

            _lostReported = true;
            Logger.Log("[Becker] " + Name + ": lost the DriveWire server " + Server + ": " + reason, Logger.LogLevel.Warning);
        }
    }

    /// <summary>
    /// Becker port registers, as offsets from its status address.
    /// </summary>
    public enum BeckerPortRegister
    {
        /// <summary>
        /// Status (read): bit 1 = a byte from the server is waiting.
        /// </summary>
        [System.ComponentModel.Description("Status (read): bit 1 = a byte from the DriveWire server is waiting")]
        [ChipRegisterBits(typeof(BeckerPortStatusBits), Access = RegisterAccess.ReadOnly)]
        Status = 0,

        /// <summary>
        /// Data: a read takes the next byte from the server, a write sends one byte to it.
        /// </summary>
        [System.ComponentModel.Description("Data: read takes the next byte from the server; write sends one byte to it")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 1,
    }

    /// <summary>
    /// Becker port status bits.
    /// </summary>
    [Flags]
    public enum BeckerPortStatusBits : byte
    {
        /// <summary>
        /// A byte from the server is waiting in the data register.
        /// </summary>
        [System.ComponentModel.Description("A byte from the DriveWire server is waiting in the data register")]
        ByteWaiting = 1 << 1,
    }
}
