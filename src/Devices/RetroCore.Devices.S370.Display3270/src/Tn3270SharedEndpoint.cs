//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Concurrent;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;
using RetroIO.Protocols.Tn3270;

namespace RetroCore.Devices.S370.Display3270
{
    /// <summary>
    /// A 3270 display station offered through the machine's shared serial server: the server picks
    /// it for a TN3270 client, and this runs the TN3270 session (<see cref="Tn3270ServerSession"/>,
    /// the same code as the station's own <see cref="Tn3270Server"/>) over the server's connection.
    /// </summary>
    /// <remarks>
    /// <para>serial-port-shared-server-design.md, "3270 terminals" (Ronny, 2026-12-02): 3270s share
    /// the machine's one shared-server port. The machine registers this with its device list
    /// (<c>CharacterDeviceManager.RegisterBlockTerminal</c>) instead of starting the station's own
    /// server.</para>
    /// <para>One client at a time, as a display station has one operator. Threads: the server's
    /// client thread feeds the session; records reach the device through its thread-safe station
    /// methods, as with <see cref="Tn3270Server"/>; records from the device are queued and written
    /// by a sender thread, so the machine thread never waits on the network.</para>
    /// </remarks>
    public sealed class Tn3270SharedEndpoint : IBlockTerminalEndpoint, IDisposable
    {
        /// <summary>The kind every 3270 endpoint reports.</summary>
        public const string Kind3270 = "3270";

        /// <summary>The kind every 3287 printer endpoint reports.</summary>
        public const string Kind3287 = "3287";

        private readonly IStationDevice _station;
        private readonly Ibm3270Display? _device;
        private readonly Ibm3287Printer? _printer;
        private readonly string _kind;
        private readonly int _model;
        private readonly string _group;
        private readonly bool _tn3270E;
        private readonly string _partnerDisplay;
        private readonly object _gate = new object();
        private Connection? _current;

        /// <summary>Make the endpoint for a display station.</summary>
        /// <param name="device">The display station.</param>
        /// <param name="settings">Its settings (model and group are read here).</param>
        /// <param name="address">Its device address as three hex digits, such as <c>0C0</c>.</param>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        public Tn3270SharedEndpoint(Ibm3270Display device, Ibm3270Settings settings, string address)
        {
            ArgumentNullException.ThrowIfNull(device);
            ArgumentNullException.ThrowIfNull(settings);
            ArgumentNullException.ThrowIfNull(address);
            settings.Validate();
            _station = device;
            _device = device;
            _kind = Kind3270;
            _model = settings.Model;
            _group = settings.Group;
            _tn3270E = settings.Tn3270E;
            _partnerDisplay = string.Empty;
            Address = address;
        }

        /// <summary>Make the endpoint for a 3287 printer: kind <see cref="Kind3287"/>, model 1, terminal type <c>IBM-3287-1</c>.</summary>
        /// <param name="printer">The printer.</param>
        /// <param name="settings">Its settings (the group is read here).</param>
        /// <param name="address">Its device address as three hex digits, such as <c>0C7</c>.</param>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        public Tn3270SharedEndpoint(Ibm3287Printer printer, Ibm3287Settings settings, string address)
        {
            ArgumentNullException.ThrowIfNull(printer);
            ArgumentNullException.ThrowIfNull(settings);
            ArgumentNullException.ThrowIfNull(address);
            settings.Validate();
            _station = printer;
            _printer = printer;
            _kind = Kind3287;
            _model = 1;
            _group = settings.Group;
            _tn3270E = settings.Tn3270E;
            _partnerDisplay = settings.PartnerDisplay;
            Address = address;
        }

        /// <summary>
        /// Make the endpoint for any other 3270 display station, such as a 3278 behind an SNA 3274
        /// on a communication line: kind <see cref="Kind3270"/>; <see cref="Device"/> is not set.
        /// </summary>
        /// <param name="station">The station side of the display.</param>
        /// <param name="model">The 3278 model (2 to 5) the client must name.</param>
        /// <param name="group">The group, or empty.</param>
        /// <param name="tn3270E">Whether TN3270E is offered.</param>
        /// <param name="address">The station's name on the shared server.</param>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The model is not 2 to 5.</exception>
        public Tn3270SharedEndpoint(IStationDevice station, int model, string group, bool tn3270E, string address)
        {
            ArgumentNullException.ThrowIfNull(station);
            ArgumentNullException.ThrowIfNull(group);
            ArgumentNullException.ThrowIfNull(address);
            if (model < 2 || model > 5) throw new ArgumentOutOfRangeException(nameof(model), "A 3278 is model 2, 3, 4 or 5.");
            _station = station;
            _kind = Kind3270;
            _model = model;
            _group = group;
            _tn3270E = tn3270E;
            _partnerDisplay = string.Empty;
            Address = address;
        }

        /// <summary>Raised for a session failure or an ignored telnet item; any thread.</summary>
        public event Tn3270NoticeHandler? Notice;

        /// <inheritdoc/>
        public string Kind => _kind;

        /// <inheritdoc/>
        public string Address { get; }

        /// <inheritdoc/>
        public int Model => _model;

        /// <inheritdoc/>
        public string Group => _group;

        /// <summary>
        /// Gets a value indicating whether a client of any model is taken: true for a channel-attached
        /// display, whose session runs at the client's model (<see cref="Tn3270SessionOptions.TakeClientModel"/>);
        /// false for a printer and for a station behind a 3274 on a line.
        /// </summary>
        public bool TakesAnyModel => _device != null;

        /// <inheritdoc/>
        public bool IsBusy
        {
            get
            {
                lock (_gate)
                {
                    return _current != null;
                }
            }
        }

        /// <inheritdoc/>
        public string? Holder
        {
            get
            {
                lock (_gate)
                {
                    return _current?.Holder;
                }
            }
        }

        /// <summary>Gets the display station.</summary>
        /// <exception cref="InvalidOperationException">The endpoint is a printer's (see <see cref="Printer"/>) or another station's (see <see cref="Station"/>).</exception>
        public Ibm3270Display Device => _device ?? throw new InvalidOperationException(_printer != null ? "This endpoint is a 3287 printer's; use Printer." : "This endpoint is not a channel 3270's; use Station.");

        /// <summary>Gets the station side the endpoint feeds.</summary>
        public IStationDevice Station => _station;

        /// <summary>Gets the printer, or null for a display station's endpoint.</summary>
        public Ibm3287Printer? Printer => _printer;

        /// <inheritdoc/>
        public IBlockTerminalSession? TryConnect(BlockTerminalRequest request, IBlockTerminalClient client)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(client);
            Connection connection;
            lock (_gate)
            {
                if (_current != null) return null;   // one operator per display station
                connection = new Connection(this, client, _model, null);
                _current = connection;
            }

            connection.Begin(request);
            return connection;
        }

        /// <inheritdoc/>
        public IBlockTerminalSession ShowMessage(BlockTerminalRequest request, IBlockTerminalClient client, string message)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(client);
            ArgumentNullException.ThrowIfNull(message);

            // The client's own model: the message session takes the client whatever station it asked
            // for, only to put the message on its screen.
            Connection connection = new Connection(this, client, request.Model, message);
            connection.Begin(request);
            return connection;
        }

        /// <summary>
        /// Ends the client on the station, if any (the machine is taking the station away). The
        /// shared server's client thread then sees its connection close.
        /// </summary>
        public void Dispose()
        {
            Connection? current;
            lock (_gate)
            {
                current = _current;
            }

            current?.CloseClient();
        }

        /// <summary>
        /// The Erase/Write record that shows a message at the top of an otherwise empty screen, the
        /// keyboard left locked: command, WCC (reset), then the text in code page 037 (GA23-0059-4
        /// chapter 3: an Erase/Write clears the buffer and writes from address 0).
        /// </summary>
        /// <param name="message">The message; a character code page 037 has no code for becomes '?'.</param>
        /// <returns>The record, command byte first.</returns>
        public static byte[] MessageRecord(string message)
        {
            string text = message ?? string.Empty;
            byte[] record = new byte[2 + text.Length];
            record[0] = Command3270.EraseWrite;
            record[1] = Wcc.Reset;
            for (int i = 0; i < text.Length; i++)
            {
                record[2 + i] = CodePage.Cp037.TryFromUnicode(text[i], out byte code) ? code : (byte)0x6F;   // 0x6F = '?' in CP037
            }

            return record;
        }

        /// <summary>A connection ended: the station is free and the device is told.</summary>
        /// <param name="connection">The connection.</param>
        private void Ended(Connection connection)
        {
            // The device is told first, then the station is freed: whoever sees the station free
            // (IsBusy false, or the next client) finds the departure already queued for the
            // device. The other order let a caller see the station free before the device could
            // know (a test that checked the device right after IsBusy went false failed under load).
            if (connection.Attached)
            {
                _station.StationDisconnected(connection);
            }

            lock (_gate)
            {
                if (ReferenceEquals(_current, connection))
                {
                    _current = null;
                }
            }
        }

        /// <summary>
        /// One client, through the shared server: its TN3270 session and its sender thread. With a
        /// message it only shows the message and ends; otherwise it is the station's link.
        /// </summary>
        private sealed class Connection : IBlockTerminalSession, IDisplayStationLink, IDisplayStationPeer
        {
            private readonly Tn3270SharedEndpoint _endpoint;
            private readonly IBlockTerminalClient _client;
            private readonly Tn3270ServerSession _session;
            private readonly string? _message;
            private readonly BlockingCollection<byte[]> _sendQueue = new BlockingCollection<byte[]>();
            private readonly Thread _sender;
            private int _gone;

            /// <summary>Make the connection.</summary>
            /// <param name="endpoint">The endpoint.</param>
            /// <param name="client">The server's connection to the client.</param>
            /// <param name="model">The model the client must name.</param>
            /// <param name="message">A message to show and then end, or null for a station connection.</param>
            public Connection(Tn3270SharedEndpoint endpoint, IBlockTerminalClient client, int model, string? message)
            {
                _endpoint = endpoint;
                _client = client;
                _message = message;
                Holder = client.Holder;

                // The shared server's forms: the @ selector, and IBM-3278 with no model number as
                // the model it picked for it.
                // A printer endpoint takes IBM-3287-1 alone.
                // TN3270E (when on): the device name is the station's address, the pool its group
                // (RFC 2355 section 7.1.1). A message session never offers it: it only shows text.
                Tn3270SessionOptions options = new Tn3270SessionOptions
                {
                    AllowSelector = true,
                    UnnamedModel = model,
                    Printer = endpoint._printer != null,
                    OfferTn3270E = endpoint._tn3270E && message == null,
                    DeviceName = endpoint.Address,
                    ResourceName = endpoint._group,
                    PartnerDisplay = endpoint._partnerDisplay,

                    // A channel-attached display runs at the model the client names, as a local
                    // 3270 on the reference mainframe emulator; a station behind a 3274 on a line
                    // keeps the model its control unit was set up with.
                    TakeClientModel = endpoint._device != null && message == null,
                };
                _session = new Tn3270ServerSession(model, Enqueue, options);
                _session.ResponseReceived += OnResponse;
                _session.ErrorConditionCleared += OnErrorCleared;
                _session.Ready += OnReady;
                _session.RecordReceived += OnRecord;
                _session.Failed += OnFailed;
                _session.Notice += OnNotice;
                _sender = new Thread(SendLoop) { IsBackground = true, Name = "TN3270 shared sender" };
            }

            /// <summary>Gets who the client is.</summary>
            public string Holder { get; }

            /// <summary>Gets a value indicating whether the device was given this connection.</summary>
            public bool Attached { get; private set; }

            /// <summary>
            /// Gets this computer's address and port the client came in on, as the shared serial
            /// server read it off the connection; empty when the server does not say.
            /// </summary>
            public string ServerEndPoint => _client.ServerEndPoint;

            /// <summary>
            /// Gets the client's address and port as the shared serial server read it off the
            /// connection; when the server does not say, the address alone from its text for the
            /// client (<c>tn3270 from 192.168.1.20</c>, <see cref="IBlockTerminalClient.Holder"/>);
            /// empty when that has no <c>from</c> either.
            /// </summary>
            public string ClientEndPoint
            {
                get
                {
                    if (_client.ClientEndPoint.Length > 0) return _client.ClientEndPoint;
                    int from = Holder.LastIndexOf(" from ", StringComparison.Ordinal);
                    return from < 0 ? string.Empty : Holder.Substring(from + 6).Trim();
                }
            }

            /// <inheritdoc/>
            public string TerminalType => _session.TerminalType ?? string.Empty;

            /// <inheritdoc/>
            public int Model => _session.Model;

            /// <summary>Start the sender and go on with the negotiation the shared server began.</summary>
            /// <param name="request">The client's request, with the bytes exchanged so far.</param>
            public void Begin(BlockTerminalRequest request)
            {
                _sender.Start();
                lock (_session)
                {
                    _session.Resume(request.SentToClient, request.ReceivedFromClient);
                }
            }

            /// <inheritdoc/>
            public void Feed(ReadOnlySpan<byte> bytes)
            {
                lock (_session)
                {
                    _session.Feed(bytes);
                }
            }

            /// <inheritdoc/>
            public void ClientGone()
            {
                if (Interlocked.Exchange(ref _gone, 1) != 0) return;
                _sendQueue.CompleteAdding();
                if (_message == null) _endpoint.Ended(this);
            }

            /// <summary>Ends the client's connection; the server then calls <see cref="ClientGone"/>.</summary>
            public void CloseClient() => _client.Close();

            /// <inheritdoc/>
            public void SendRecord(ReadOnlySpan<byte> record)
            {
                lock (_session)
                {
                    if (_session.In3270Mode)
                    {
                        _session.SendRecord(record);
                    }
                }
            }

            /// <summary>Bytes from the session for the client: queued for the sender.</summary>
            /// <param name="bytes">The bytes.</param>
            private void Enqueue(ReadOnlySpan<byte> bytes)
            {
                if (_sendQueue.IsAddingCompleted) return;
                try
                {
                    _sendQueue.Add(bytes.ToArray());
                }
                catch (InvalidOperationException)
                {
                    // CompleteAdding raced the check above: the client is gone.
                }
            }

            /// <summary>Write queued bytes until the client goes; a message connection then ends the client.</summary>
            private void SendLoop()
            {
                try
                {
                    while (_sendQueue.TryTake(out byte[]? bytes, Timeout.Infinite))
                    {
                        _client.Write(bytes);
                    }
                }
                catch (InvalidOperationException)
                {
                    // TryTake after CompleteAdding on an empty queue: closing.
                }

                if (_message != null) _client.Close();
            }

            /// <summary>3270 mode: the station gets the connection, or the message is shown and the client ended.</summary>
            /// <param name="terminalType">The client's terminal type.</param>
            private void OnReady(string terminalType)
            {
                if (_message != null)
                {
                    _session.SendRecord(MessageRecord(_message));

                    // Everything for the client is queued; the sender writes it and then closes.
                    _sendQueue.CompleteAdding();
                    return;
                }

                Attached = true;
                _endpoint._station.StationConnected(this);
            }

            /// <summary>A record from the client: to the device's queue (a message connection takes none).</summary>
            /// <param name="record">The record.</param>
            private void OnRecord(ReadOnlySpan<byte> record)
            {
                if (_message == null) _endpoint._station.StationRecord(record);
            }

            /// <summary>A TN3270E RESPONSE from the client: to the device (a message connection takes none).</summary>
            /// <param name="positive">Positive or negative.</param>
            /// <param name="status">The status byte.</param>
            /// <param name="sequence">The sequence number answered.</param>
            private void OnResponse(bool positive, byte status, ushort sequence)
            {
                if (_message == null) _endpoint._station.StationResponse(positive, status);
            }

            /// <summary>A TN3270E ERR-COND-CLEARED from the client: to the device.</summary>
            private void OnErrorCleared()
            {
                if (_message == null) _endpoint._station.StationErrorCleared();
            }

            /// <summary>The session failed: say why and end the client.</summary>
            /// <param name="reason">Why.</param>
            private void OnFailed(string reason)
            {
                _endpoint.Notice?.Invoke(reason);
                _client.Close();
            }

            /// <summary>Pass a notice on.</summary>
            /// <param name="message">The notice.</param>
            private void OnNotice(string message) => _endpoint.Notice?.Invoke(message);
        }
    }
}
