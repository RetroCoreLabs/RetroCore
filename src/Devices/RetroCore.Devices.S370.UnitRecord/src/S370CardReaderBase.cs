//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.S370Channel;

namespace RetroCore.Devices.S370.UnitRecord
{
    /// <summary>
    /// What the 2540 and 3505 readers share: the hopper and the cards in the feed, the read buffer
    /// holding one card's data, the start, stop and end-of-file keys, stackers, and decks handed
    /// over from the host (a file or a TCP connection).
    /// </summary>
    /// <remarks>
    /// <para>The cards are kept in one list in deck order. One index names the card whose data is
    /// in the read buffer; another names the last card taken from the hopper into the feed. The
    /// cards between them are in the feed behind the buffer card (two on the 2540, one on the
    /// 3505); the cards after the second index are in the hopper.</para>
    /// <para>Without end of file, the feed that takes the last card from the hopper turns the
    /// ready light off (2540: GA24-3312-9 page 14; 3505: GA21-9124-5 page 93, "Normal stops
    /// (hopper empty ...)" give intervention required). With end of file the remaining cards keep
    /// feeding; once the last card's data has been read and the card fed out, the next read gets
    /// unit exception at initial selection, the end-of-file light goes off and the reader is not
    /// ready (2540 page 14, 3505 page 90).</para>
    /// <para>Threads: everything runs on the machine thread except <see cref="QueueHostDeck"/>,
    /// which any thread may call; the deck is taken on the next scheduler tick.</para>
    /// </remarks>
    public abstract class S370CardReaderBase : S370UnitRecordDevice
    {
        private readonly List<byte[]> _cards = new List<byte[]>();
        private readonly int[] _stacked = new int[3];
        private readonly ConcurrentQueue<HostDeck> _hostDecks = new ConcurrentQueue<HostDeck>();

        // Index of the card whose data is in the read buffer, -1 for an empty feed.
        private int _buffer = -1;

        // Index of the last card taken from the hopper, -1 for none.
        private int _lastTaken = -1;

        // The read buffer as a 2540 punch diagnostic write left it (160 six-bit bytes, card
        // image layout), or null. It stands in for the buffered card until the buffer is filled
        // again by a feed or a run-in (GA24-3312-9 page 26, "Diagnostic Write").
        private byte[]? _diagnosticImage;

        private bool _ready;
        private bool _endOfFile;

        // Stacker of the feed that is running, -1 for none (the run-in).
        private int _feedPocket = -1;

        // Machine time the last feed started, for the card cycle timing; MinValue = never.
        private long _lastFeedStart = long.MinValue;

        /// <summary>
        /// Initializes a new instance of the <see cref="S370CardReaderBase"/> class: not ready,
        /// empty hopper.
        /// </summary>
        /// <param name="clock">
        /// Reads the machine time in nanoseconds.
        /// </param>
        protected S370CardReaderBase(S370UnitRecordClock clock)
            : base(clock)
        {
        }

        /// <summary>
        /// Gets or sets the code page used for decks given as host text.
        /// </summary>
        public S370CodePage CodePage { get; set; } = S370CodePage.Default;

        /// <summary>
        /// Gets a value indicating whether the reader is ready (the ready light).
        /// </summary>
        public bool Ready => _ready;

        /// <summary>
        /// Gets a value indicating whether the end-of-file key is on (the end-of-file light).
        /// </summary>
        public bool EndOfFile => _endOfFile;

        /// <summary>
        /// Gets the number of cards still in the hopper.
        /// </summary>
        public int HopperCount => _cards.Count - 1 - _lastTaken;

        /// <summary>
        /// Gets the card cycle time at the reader's rated speed, nanoseconds.
        /// </summary>
        public abstract long CardCycleNanoseconds { get; }

        /// <summary>
        /// Gets how many cards the run-in takes from the hopper (2540: three; 3505: two).
        /// </summary>
        protected abstract int RunInCards { get; }

        /// <summary>
        /// Gets the run-in time, nanoseconds.
        /// </summary>
        protected abstract long RunInNanoseconds { get; }

        /// <summary>
        /// Gets a value indicating whether the read buffer holds a card's data.
        /// </summary>
        protected bool BufferFull => _buffer >= 0;

        /// <summary>
        /// Gets a value indicating whether the card in the read buffer is the last one: no card
        /// is behind it in the machine or in the hopper.
        /// </summary>
        protected bool BufferIsLastCard => _buffer >= 0 && _buffer == _cards.Count - 1;

        /// <summary>
        /// Gets the time the last feed started (MinValue when none has), for the timing rules of
        /// the derived reader.
        /// </summary>
        protected long LastFeedStart => _lastFeedStart;

        /// <summary>
        /// Cards stacked in a pocket.
        /// </summary>
        /// <param name="pocket">
        /// 0 = first stacker (R1, or 3505 stacker 1), 1 = second, 2 = third (2540 RP3).
        /// </param>
        /// <returns>
        /// The number of cards stacked there.
        /// </returns>
        public int CardsStacked(int pocket) => _stacked[pocket];

        /// <summary>
        /// Put cards in the hopper behind any already there.
        /// </summary>
        /// <param name="cards">
        /// 80-byte EBCDIC cards, or 160-byte card images (data mode 2 layout, see
        /// <see cref="S370CardDeck"/>).
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when a card is neither 80 nor 160 bytes.
        /// </exception>
        public void LoadDeck(IReadOnlyList<byte[]> cards)
        {
            ArgumentNullException.ThrowIfNull(cards);
            for (int i = 0; i < cards.Count; i++)
            {
                if (cards[i] == null || (cards[i].Length != S370CardDeck.Columns && cards[i].Length != S370CardDeck.CardImageBytes))
                {
                    throw new ArgumentException("Card " + (i + 1) + " is neither an 80-byte card nor a 160-byte card image.", nameof(cards));
                }
            }

            for (int i = 0; i < cards.Count; i++)
            {
                _cards.Add((byte[])cards[i].Clone());
            }
        }

        /// <summary>
        /// Put a host text file in the hopper, one line per card, translated with
        /// <see cref="CodePage"/>.
        /// </summary>
        /// <param name="path">
        /// The host file.
        /// </param>
        public void LoadTextFile(string path) => LoadDeck(S370CardDeck.FromTextFile(path, CodePage));

        /// <summary>
        /// Put a host file of 80-byte EBCDIC card images in the hopper.
        /// </summary>
        /// <param name="path">
        /// The host file.
        /// </param>
        public void LoadBinaryFile(string path) => LoadDeck(S370CardDeck.FromBinaryFile(path));

        /// <summary>
        /// Put a host file of 160-byte card images (data mode 2 layout) in the hopper.
        /// </summary>
        /// <param name="path">
        /// The host file.
        /// </param>
        public void LoadCardImageFile(string path) => LoadDeck(S370CardDeck.FromCardImageFile(path));

        /// <summary>
        /// Hand over a deck from any thread (a TCP connection, a host command). On the next
        /// scheduler tick the cards go into the hopper and, when asked, the end-of-file and start
        /// keys are pressed.
        /// </summary>
        /// <param name="cards">
        /// 80-byte EBCDIC card images.
        /// </param>
        /// <param name="endOfFile">
        /// Press the end-of-file key after loading.
        /// </param>
        /// <param name="start">
        /// Press the start key after loading.
        /// </param>
        public void QueueHostDeck(IReadOnlyList<byte[]> cards, bool endOfFile, bool start)
        {
            ArgumentNullException.ThrowIfNull(cards);
            _hostDecks.Enqueue(new HostDeck(cards, endOfFile, start));

            // The machine thread takes it at its next tick; a machine asleep in a wait wakes for it.
            WakeFromHost();
        }

        /// <summary>
        /// The end-of-file key.
        /// </summary>
        public void PressEndOfFile()
        {
            if (RetroCore.CPU.S370.S370Log.IsOn(RetroCore.CPU.S370.S370LogCategory.UnitRecord)) LogKey("end-of-file key");
            _endOfFile = true;
        }

        /// <summary>
        /// The stop key: the reader is not ready and end of file is reset (2540 page 27; 3505
        /// page 30).
        /// </summary>
        public void PressStop()
        {
            _ready = false;
            _endOfFile = false;
        }

        /// <summary>
        /// The start key. With no cards in the feed it runs in the first cards (the buffer then
        /// holds card 1's data); with cards in the feed it makes the reader ready again. Becoming
        /// ready gives device end.
        /// </summary>
        public void PressStart()
        {
            if (_ready || OperationRunning)
            {
                return;
            }

            if (_buffer < 0)
            {
                // Run-in needs cards in the hopper.
                if (HopperCount == 0)
                {
                    return;
                }

                _buffer = _lastTaken + 1;
                _diagnosticImage = null;
                int take = HopperCount < RunInCards ? HopperCount : RunInCards;
                _lastTaken += take;
                OnRunIn();
                if (HopperCount == 0 && !_endOfFile)
                {
                    // The run-in took the last card from the hopper: the ready light stays off.
                    return;
                }

                _ready = true;
                _feedPocket = -1;
                _lastFeedStart = Now;
                ScheduleDeviceEnd(Now + RunInNanoseconds, S370UnitStatus.None);
                return;
            }

            // Cards in the feed: more cards in the hopper, or end of file, make it ready.
            if (HopperCount > 0 || _endOfFile)
            {
                _ready = true;
                RaiseReadyDeviceEnd();
            }
        }

        /// <summary>
        /// The read buffer: the data of the card at the read position.
        /// </summary>
        /// <returns>
        /// The card image (not a copy).
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the feed is empty.
        /// </exception>
        protected byte[] BufferCard()
        {
            if (_diagnosticImage != null)
            {
                return _diagnosticImage;
            }

            if (_buffer < 0)
            {
                throw new InvalidOperationException("The read buffer holds no card.");
            }

            return _cards[_buffer];
        }

        /// <summary>
        /// Store 160 six-bit bytes in the read buffer, past the card translator: what the 2540
        /// punch's diagnostic write does (GA24-3312-9 page 26: "The punch translator is
        /// bypassed and the data is stored in the read portion of the read-punch buffer").
        /// </summary>
        /// <param name="image">
        /// 160 bytes in the card image layout (two a column, rows in bits 2-7).
        /// </param>
        internal void StoreDiagnosticImage(byte[] image)
        {
            ArgumentNullException.ThrowIfNull(image);
            _diagnosticImage = image;
        }

        /// <summary>
        /// The read after the last card: unit exception, end of file off, not ready.
        /// </summary>
        protected void EndOfDeck()
        {
            _endOfFile = false;
            _ready = false;
        }

        /// <summary>
        /// Start a card feed into <paramref name="pocket"/> that starts at
        /// <paramref name="start"/> and gives device end at <paramref name="deviceEnd"/>.
        /// </summary>
        /// <param name="pocket">
        /// The stacker.
        /// </param>
        /// <param name="start">
        /// Machine time the feed starts.
        /// </param>
        /// <param name="deviceEnd">
        /// Machine time of the device end.
        /// </param>
        protected void StartFeed(int pocket, long start, long deviceEnd)
        {
            _lastFeedStart = start;
            _feedPocket = pocket;
            ScheduleDeviceEnd(deviceEnd, S370UnitStatus.None);
        }

        /// <summary>
        /// Called when the run-in has put card 1 in the buffer (a derived reader resets its
        /// command sequence state).
        /// </summary>
        protected virtual void OnRunIn()
        {
        }

        /// <inheritdoc/>
        protected override void OnDeviceEnd()
        {
            if (_feedPocket < 0)
            {
                // The run-in's device end: the buffer was filled when it started.
                return;
            }

            // The feed is over: the card whose data was read is stacked, the next card's data is
            // in the buffer, and one more card comes from the hopper.
            _stacked[_feedPocket]++;
            _feedPocket = -1;
            _diagnosticImage = null;
            _buffer = _buffer + 1 <= _lastTaken ? _buffer + 1 : -1;
            if (HopperCount > 0)
            {
                _lastTaken++;
                if (HopperCount == 0 && !_endOfFile)
                {
                    _ready = false;
                }
            }
        }

        /// <inheritdoc/>
        protected override void OnClock()
        {
            while (_hostDecks.TryDequeue(out HostDeck? deck))
            {
                LoadDeck(deck.Cards);
                if (deck.EndOfFile)
                {
                    PressEndOfFile();
                }

                if (deck.Start)
                {
                    PressStart();
                }
            }
        }

        /// <summary>
        /// A deck from the host comes on a host thread, which must not touch the scheduler: it
        /// rings the device's host wake (<see cref="QueueHostDeck"/>), and the machine thread
        /// wakes the reader at its next tick. With no deck waiting the reader has no work of its own.
        /// </summary>
        /// <param name="now">Machine time now, nanoseconds.</param>
        /// <returns>Now when a deck waits; otherwise <see cref="long.MaxValue"/>.</returns>
        protected override long NextOwnWork(long now) => _hostDecks.IsEmpty ? long.MaxValue : now;

        /// <summary>
        /// A deck handed over from the host.
        /// </summary>
        private sealed class HostDeck
        {
            public HostDeck(IReadOnlyList<byte[]> cards, bool endOfFile, bool start)
            {
                Cards = cards;
                EndOfFile = endOfFile;
                Start = start;
            }

            public IReadOnlyList<byte[]> Cards { get; }

            public bool EndOfFile { get; }

            public bool Start { get; }
        }
    }
}
