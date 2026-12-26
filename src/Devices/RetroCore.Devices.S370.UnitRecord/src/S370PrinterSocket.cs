//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace RetroCore.Devices.S370.UnitRecord
{
    /// <summary>
    /// Tells the host that a client connected to, or left, a printer's TCP port.
    /// </summary>
    /// <param name="message">
    /// What happened, in plain words.
    /// </param>
    public delegate void S370PrinterPortMessage(string message);

    /// <summary>
    /// What a printer's TCP port is doing, for the Printer ports window.
    /// </summary>
    public enum S370PrinterPortState
    {
        /// <summary>Not listening: not started yet, or switched off.</summary>
        Off,

        /// <summary>Listening, no client connected; the printer is not ready.</summary>
        Listening,

        /// <summary>A client is connected; the printer is ready.</summary>
        ClientConnected,

        /// <summary>The port could not be opened (in use by another program, or the address is not this computer's).</summary>
        PortInUse,
    }

    /// <summary>
    /// A host option of a line printer (1403 or 3211): a TCP listener that sends the paper to one
    /// client at a time, the way Hercules does with a printer defined as <c>sockdev</c>.
    /// </summary>
    /// <remarks>
    /// <para>This is host plumbing, not IBM hardware. It follows Hercules (SDL Hyperion
    /// <c>printer.c</c> and <c>sockdev.c</c>, read 13 December 2026) so that a client written for a
    /// Hercules printer, such as RetroTerm's "Line printer" connection, works unchanged:</para>
    /// <para>- one client at a time; a second is refused while one is connected (<c>sockdev.c</c>,
    /// "rejected: client ... still connected").</para>
    /// <para>- a client connecting makes the printer usable and gives device end
    /// (<c>sockdev.c</c>: <c>device_attention( dev, CSW_DE )</c> after the connect). Here that is
    /// the printer's start key.</para>
    /// <para>- with no client every command but Sense ends with unit check, intervention required
    /// (<c>printer.c</c>: <c>open_printer</c> returns -1 for a socket with no client, the CCW
    /// then sets <c>SENSE_IR</c>). Here that is the printer's stop key.</para>
    /// <para>- whatever the client sends is read and thrown away (<c>printer.c</c>, <c>spthread</c>:
    /// "Read and ignore any data they send us").</para>
    /// <para>- the paper goes out as text: the printed characters, LF for each line the carriage
    /// moves, CR before a line printed over the last one, FF for a new form. Hercules translates
    /// EBCDIC with its code page; with none set it uses its "default" table, whose ASCII side is the
    /// IBM PC code page 437 (<c>codepage.c</c>), so this port sends code page 437 too. A character
    /// that code page lacks goes out as '?'.</para>
    /// <para>One difference, known and kept: Hercules writes a skip to a channel on the next form as
    /// FF followed by line feeds down to the channel's line; this printer's paper
    /// (<see cref="S370PrinterOutput"/>) writes a line feed for every line the carriage passes, so
    /// the rest of the old form comes first as empty lines, then FF. The same paper either way.</para>
    /// <para>Threads: the listener and the client reader have their own thread; the paper is sent
    /// from the machine thread (where the printer prints). A connect or a disconnect is queued and
    /// the printer acts on it on the machine thread at its next tick
    /// (<see cref="TryTakeChange"/>).</para>
    /// </remarks>
    public sealed class S370PrinterSocket : IDisposable
    {
        /// <summary>
        /// How long a send to a client may wait before the client is dropped: 5 seconds. A chosen
        /// limit, so a client that stops reading cannot hold the machine thread.
        /// </summary>
        public const int SendTimeoutMilliseconds = 5000;

        /// <summary>
        /// The help text for this option, in plain words.
        /// </summary>
        public const string HelpText =
            "Printer TCP port: the printer sends its paper to one client on a TCP port, as Hercules does\n" +
            "  with a printer defined as 'sockdev'. While no client is connected the printer is not\n" +
            "  ready (intervention required); when a client connects it becomes ready. The paper is\n" +
            "  text in code page 437: LF ends a line, CR comes before a line printed over the last one,\n" +
            "  FF starts a new form. Anything the client sends is ignored. A second client is refused\n" +
            "  while one is connected. Settings: port number; listen on 127.0.0.1 (default) or all\n" +
            "  addresses. If the port is in use the printer says so and does not listen.";

        private static readonly Encoding PaperEncoding = MakePaperEncoding();

        private readonly IPAddress _address;
        private readonly int _port;
        private readonly ConcurrentQueue<bool> _changes = new ConcurrentQueue<bool>();
        private readonly object _clientLock = new object();
        private TcpListener? _listener;
        private Thread? _thread;
        private TcpClient? _client;
        private NetworkStream? _stream;
        private volatile bool _running;
        private volatile S370PrinterPortState _state = S370PrinterPortState.Off;
        private volatile string _reason = string.Empty;
        private volatile string _clientText = string.Empty;

        /// <summary>
        /// Initializes a new instance of the <see cref="S370PrinterSocket"/> class. Nothing listens
        /// until <see cref="Start"/>.
        /// </summary>
        /// <param name="port">
        /// The TCP port, or 0 to let the system choose (see <see cref="LocalPort"/>).
        /// </param>
        /// <param name="address">
        /// The address to listen on; null for 127.0.0.1.
        /// </param>
        public S370PrinterSocket(int port, IPAddress? address)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(port);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);
            _port = port;
            _address = address ?? IPAddress.Loopback;
        }

        /// <summary>
        /// Raised on the port's own thread when a client connects or leaves.
        /// </summary>
        public event S370PrinterPortMessage? Message;

        /// <summary>
        /// Raised on the port's own thread or the machine thread when something went wrong: a second
        /// client refused, or a client that could not take the paper and was dropped.
        /// </summary>
        public event S370PrinterPortMessage? Problem;

        /// <summary>
        /// Raised on any thread when <see cref="State"/> changes.
        /// </summary>
        public event Action? StateChanged;

        /// <summary>
        /// Gets what the port is doing now.
        /// </summary>
        public S370PrinterPortState State => _state;

        /// <summary>
        /// Gets why the port could not be opened, when <see cref="State"/> is
        /// <see cref="S370PrinterPortState.PortInUse"/>; otherwise empty.
        /// </summary>
        public string Reason => _reason;

        /// <summary>
        /// Gets the connected client's address and port, empty with no client.
        /// </summary>
        public string ClientText => _clientText;

        /// <summary>
        /// Gets the port number asked for (0 means any free port).
        /// </summary>
        public int Port => _port;

        /// <summary>
        /// Gets the address listened on.
        /// </summary>
        public IPAddress Address => _address;

        /// <summary>
        /// Gets or sets what wakes the printer when a connect or a disconnect is queued; set by the
        /// printer the port is attached to. Any thread.
        /// </summary>
        public Action? Wake { get; set; }

        /// <summary>
        /// Gets the port actually listened on, 0 when not listening.
        /// </summary>
        public int LocalPort => _listener == null ? 0 : ((IPEndPoint)_listener.LocalEndpoint).Port;

        /// <summary>
        /// Gets a value indicating whether a client is connected.
        /// </summary>
        public bool HasClient
        {
            get
            {
                lock (_clientLock)
                {
                    return _stream != null;
                }
            }
        }

        /// <summary>
        /// Gets a value indicating whether a connect or a disconnect waits for the printer.
        /// </summary>
        public bool HasChange => !_changes.IsEmpty;

        /// <summary>
        /// Start listening.
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the port is in use or cannot be opened.
        /// </exception>
        public void Start()
        {
            if (_running)
            {
                return;
            }

            var listener = new TcpListener(_address, _port);
            try
            {
                listener.Start();
            }
            catch (SocketException e)
            {
                SetState(S370PrinterPortState.PortInUse, e.Message);
                throw new InvalidOperationException("Printer TCP port " + _port + " on " + _address + " cannot be opened (" + e.Message + "); the printer does not listen.", e);
            }

            _listener = listener;
            _running = true;
            _thread = new Thread(AcceptLoop) { IsBackground = true, Name = "S370 printer port " + LocalPort };
            _thread.Start();
            SetState(S370PrinterPortState.Listening, string.Empty);
        }

        /// <summary>
        /// Stop listening and drop the client.
        /// </summary>
        public void Stop()
        {
            _running = false;
            _listener?.Stop();
            DropClient(false);
            _thread?.Join();
            _thread = null;
            _listener = null;

            // A port that never opened keeps saying why; one that was open is now off.
            if (_state != S370PrinterPortState.PortInUse)
            {
                SetState(S370PrinterPortState.Off, string.Empty);
            }
        }

        /// <summary>
        /// Switch the port off (stop listening, drop the client) after it said why it could not open,
        /// or after it ran: the state becomes <see cref="S370PrinterPortState.Off"/> either way.
        /// </summary>
        public void SwitchOff()
        {
            Stop();
            SetState(S370PrinterPortState.Off, string.Empty);
        }

        /// <summary>
        /// Stop listening.
        /// </summary>
        public void Dispose() => Stop();

        /// <summary>
        /// Take the next queued connect (true) or disconnect (false). Called by the printer on the
        /// machine thread.
        /// </summary>
        /// <param name="connected">
        /// True for a connect, false for a disconnect.
        /// </param>
        /// <returns>
        /// True when one was waiting.
        /// </returns>
        public bool TryTakeChange(out bool connected) => _changes.TryDequeue(out connected);

        /// <summary>
        /// Send paper text to the client. With no client nothing is sent. A client that cannot take
        /// it is dropped (the printer then goes not ready at its next tick). Machine thread.
        /// </summary>
        /// <param name="text">
        /// The text, as <see cref="S370PrinterOutput"/> writes it.
        /// </param>
        public void Send(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            NetworkStream? stream;
            lock (_clientLock)
            {
                stream = _stream;
            }

            if (stream == null || text.Length == 0)
            {
                return;
            }

            byte[] bytes = PaperEncoding.GetBytes(text);
            try
            {
                stream.Write(bytes, 0, bytes.Length);
            }
            catch (IOException e)
            {
                Problem?.Invoke("The printer client could not take the paper (" + e.Message + "); it was disconnected.");
                DropClient(true);
            }
            catch (ObjectDisposedException)
            {
                DropClient(true);
            }
        }

        /// <summary>
        /// Set the state and tell whoever watches.
        /// </summary>
        /// <param name="state">
        /// The new state.
        /// </param>
        /// <param name="reason">
        /// Why, for <see cref="S370PrinterPortState.PortInUse"/>; empty otherwise.
        /// </param>
        private void SetState(S370PrinterPortState state, string reason)
        {
            _reason = reason;
            _state = state;
            StateChanged?.Invoke();
        }

        /// <summary>
        /// Code page 437 with '?' for characters it lacks.
        /// </summary>
        /// <returns>
        /// The encoding.
        /// </returns>
        private static Encoding MakePaperEncoding()
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(437, new EncoderReplacementFallback("?"), DecoderFallback.ReplacementFallback);
        }

        /// <summary>
        /// Accept clients until stopped; refuse one while another is connected.
        /// </summary>
        private void AcceptLoop()
        {
            TcpListener listener = _listener!;
            while (_running)
            {
                TcpClient client;
                try
                {
                    client = listener.AcceptTcpClient();
                }
                catch (SocketException)
                {
                    // Stop() closed the listener.
                    return;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }

                bool taken = false;
                lock (_clientLock)
                {
                    if (_stream == null)
                    {
                        client.SendTimeout = SendTimeoutMilliseconds;
                        _client = client;
                        _stream = client.GetStream();
                        taken = true;
                    }
                }

                if (!taken)
                {
                    client.Dispose();
                    Problem?.Invoke("A second printer client was refused: one is still connected.");
                    continue;
                }

                _clientText = client.Client.RemoteEndPoint?.ToString() ?? string.Empty;
                SetState(S370PrinterPortState.ClientConnected, string.Empty);
                Message?.Invoke("A printer client connected.");
                _changes.Enqueue(true);
                Wake?.Invoke();
                var reader = new Thread(() => ReadAndIgnore(client)) { IsBackground = true, Name = "S370 printer client " + LocalPort };
                reader.Start();
            }
        }

        /// <summary>
        /// Read and throw away what the client sends, until it leaves.
        /// </summary>
        /// <param name="client">
        /// The client.
        /// </param>
        private void ReadAndIgnore(TcpClient client)
        {
            byte[] buffer = new byte[256];
            try
            {
                NetworkStream stream = client.GetStream();
                while (stream.Read(buffer, 0, buffer.Length) > 0)
                {
                }
            }
            catch (IOException)
            {
            }
            catch (ObjectDisposedException)
            {
            }

            bool wasCurrent;
            lock (_clientLock)
            {
                wasCurrent = ReferenceEquals(_client, client);
            }

            if (wasCurrent)
            {
                Message?.Invoke("The printer client disconnected.");
                DropClient(true);
            }
        }

        /// <summary>
        /// Close the client, if any.
        /// </summary>
        /// <param name="tellPrinter">
        /// True to queue a disconnect for the printer.
        /// </param>
        private void DropClient(bool tellPrinter)
        {
            TcpClient? client;
            lock (_clientLock)
            {
                client = _client;
                _client = null;
                _stream = null;
            }

            if (client == null)
            {
                return;
            }

            client.Dispose();
            _clientText = string.Empty;
            if (_running)
            {
                SetState(S370PrinterPortState.Listening, string.Empty);
            }

            if (tellPrinter)
            {
                _changes.Enqueue(false);
                Wake?.Invoke();
            }
        }
    }
}
