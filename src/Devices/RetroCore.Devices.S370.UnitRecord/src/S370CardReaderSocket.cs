//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace RetroCore.Devices.S370.UnitRecord
{
    /// <summary>
    /// How a deck arrives over the reader's TCP port or from a host file.
    /// </summary>
    public enum S370CardDeckFormat
    {
        /// <summary>
        /// Host text (UTF-8), one line per card, translated with the reader's code page.
        /// </summary>
        Text = 0,

        /// <summary>
        /// 80-byte EBCDIC card images.
        /// </summary>
        Binary = 1,
    }

    /// <summary>
    /// Tells the host that a deck sent to the reader's TCP port was refused.
    /// </summary>
    /// <param name="message">
    /// Why, in plain words.
    /// </param>
    public delegate void S370DeckRefused(string message);

    /// <summary>
    /// Tells the host that a deck sent to the reader's TCP port was handed to the reader.
    /// </summary>
    /// <param name="cards">
    /// The number of cards in the deck.
    /// </param>
    public delegate void S370DeckAccepted(int cards);

    /// <summary>
    /// A host option of a card reader: a TCP listener that takes one deck per connection. The
    /// sender connects, sends the whole deck and closes; the cards then go into the reader's
    /// hopper, the end-of-file key is pressed (unless switched off) and the start key is pressed,
    /// as an operator would do with a deck on the real reader.
    /// </summary>
    /// <remarks>
    /// <para>This is host plumbing, not IBM hardware: a way for a host program to put jobs in the
    /// reader (for example to submit a job to JES2). The reader sees exactly what it would see
    /// from a deck loaded by hand.</para>
    /// <para>The listener has its own thread. It only hands decks to
    /// <see cref="S370CardReaderBase.QueueHostDeck"/>; the reader takes them on the machine thread
    /// at its next scheduler tick. If the port is in use, <see cref="Start"/> throws with that
    /// message and nothing listens: another port is never picked silently.</para>
    /// </remarks>
    public sealed class S370CardReaderSocket : IDisposable
    {
        private readonly S370CardReaderBase _reader;
        private readonly IPAddress _address;
        private readonly int _port;
        private TcpListener? _listener;
        private Thread? _thread;
        private volatile bool _running;

        /// <summary>
        /// Largest deck taken from one connection: 16 MB (200 000 cards). A chosen limit, so a
        /// stray sender cannot fill the host's memory.
        /// </summary>
        public const int MaximumDeckBytes = 16 * 1024 * 1024;

        /// <summary>
        /// The help text for this option, in plain words.
        /// </summary>
        public const string HelpText =
            "Card reader TCP port: the reader listens on a TCP port and takes one deck per connection.\n" +
            "  Connect, send the whole deck, then close the connection. The cards go into the reader's\n" +
            "  hopper, the end-of-file key and the start key are pressed, and the program reads them.\n" +
            "  Settings: port number; format 'text' (one line per card, up to 80 characters, translated\n" +
            "  to EBCDIC with the reader's code page, 037 unless set) or 'binary' (80-byte EBCDIC card\n" +
            "  images); end of file on (default) or off; listen on 127.0.0.1 (default) or all addresses.\n" +
            "  A deck with a line longer than 80 characters, a character the code page lacks, or a\n" +
            "  binary length that is not a whole number of cards is refused, and nothing is loaded.\n" +
            "  If the port is in use the reader says so and does not listen.";

        /// <summary>
        /// Initializes a new instance of the <see cref="S370CardReaderSocket"/> class. Nothing
        /// listens until <see cref="Start"/>.
        /// </summary>
        /// <param name="reader">
        /// The reader that gets the decks.
        /// </param>
        /// <param name="port">
        /// The TCP port, or 0 to let the system choose (see <see cref="LocalPort"/>).
        /// </param>
        /// <param name="format">
        /// Text or binary decks.
        /// </param>
        /// <param name="address">
        /// The address to listen on; null for 127.0.0.1.
        /// </param>
        public S370CardReaderSocket(S370CardReaderBase reader, int port, S370CardDeckFormat format, IPAddress? address)
        {
            ArgumentNullException.ThrowIfNull(reader);
            ArgumentOutOfRangeException.ThrowIfNegative(port);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);
            _reader = reader;
            _port = port;
            _address = address ?? IPAddress.Loopback;
            Format = format;
        }

        /// <summary>
        /// Raised on the listener thread when a deck is refused.
        /// </summary>
        public event S370DeckRefused? DeckRefused;

        /// <summary>
        /// Raised on the listener thread when a deck has been handed to the reader.
        /// </summary>
        public event S370DeckAccepted? DeckAccepted;

        /// <summary>
        /// Gets the deck format.
        /// </summary>
        public S370CardDeckFormat Format { get; }

        /// <summary>
        /// Gets or sets a value indicating whether the end-of-file key is pressed after each deck
        /// (default true: the job's last card is read and the program sees end of file).
        /// </summary>
        public bool EndOfFile { get; set; } = true;

        /// <summary>
        /// Gets the port actually listened on, 0 when not listening.
        /// </summary>
        public int LocalPort => _listener == null ? 0 : ((IPEndPoint)_listener.LocalEndpoint).Port;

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
                throw new InvalidOperationException("Card reader TCP port " + _port + " on " + _address + " cannot be opened (" + e.Message + "); the reader does not listen.", e);
            }

            _listener = listener;
            _running = true;
            _thread = new Thread(AcceptLoop) { IsBackground = true, Name = "S370 card reader port " + LocalPort };
            _thread.Start();
        }

        /// <summary>
        /// Stop listening; a connection being read is dropped.
        /// </summary>
        public void Stop()
        {
            _running = false;
            _listener?.Stop();
            _thread?.Join();
            _thread = null;
            _listener = null;
        }

        /// <summary>
        /// Stop listening.
        /// </summary>
        public void Dispose() => Stop();

        /// <summary>
        /// Turn the bytes of one connection into cards.
        /// </summary>
        /// <param name="bytes">
        /// Everything the sender sent.
        /// </param>
        /// <param name="length">
        /// Bytes used in <paramref name="bytes"/>.
        /// </param>
        /// <returns>
        /// The cards.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// Thrown when the deck cannot be made into cards.
        /// </exception>
        public List<byte[]> MakeDeck(byte[] bytes, int length)
        {
            ArgumentNullException.ThrowIfNull(bytes);
            if (Format == S370CardDeckFormat.Text)
            {
                return S370CardDeck.FromText(Encoding.UTF8.GetString(bytes, 0, length), _reader.CodePage);
            }

            if (length % S370CardDeck.Columns != 0)
            {
                throw new InvalidDataException("The binary deck is " + length + " bytes, not a whole number of 80-byte cards.");
            }

            var cards = new List<byte[]>(length / S370CardDeck.Columns);
            for (int at = 0; at < length; at += S370CardDeck.Columns)
            {
                byte[] card = new byte[S370CardDeck.Columns];
                Array.Copy(bytes, at, card, 0, S370CardDeck.Columns);
                cards.Add(card);
            }

            return cards;
        }

        /// <summary>
        /// Accept connections one at a time until stopped.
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

                using (client)
                {
                    TakeDeck(client);
                }
            }
        }

        /// <summary>
        /// Read one connection to its end and hand the deck to the reader.
        /// </summary>
        /// <param name="client">
        /// The connection.
        /// </param>
        private void TakeDeck(TcpClient client)
        {
            byte[] buffer = new byte[64 * 1024];
            int length = 0;
            try
            {
                NetworkStream stream = client.GetStream();
                while (true)
                {
                    if (length == buffer.Length)
                    {
                        if (buffer.Length >= MaximumDeckBytes)
                        {
                            DeckRefused?.Invoke("The deck is larger than " + MaximumDeckBytes + " bytes; nothing was loaded.");
                            return;
                        }

                        Array.Resize(ref buffer, buffer.Length * 2);
                    }

                    int n = stream.Read(buffer, length, buffer.Length - length);
                    if (n == 0)
                    {
                        break;
                    }

                    length += n;
                }
            }
            catch (IOException e)
            {
                DeckRefused?.Invoke("The connection broke while the deck was sent (" + e.Message + "); nothing was loaded.");
                return;
            }

            List<byte[]> cards;
            try
            {
                cards = MakeDeck(buffer, length);
            }
            catch (InvalidDataException e)
            {
                DeckRefused?.Invoke(e.Message + " Nothing was loaded.");
                return;
            }

            if (cards.Count == 0)
            {
                DeckRefused?.Invoke("The connection sent no cards.");
                return;
            }

            _reader.QueueHostDeck(cards, EndOfFile, true);
            DeckAccepted?.Invoke(cards.Count);
        }
    }
}
