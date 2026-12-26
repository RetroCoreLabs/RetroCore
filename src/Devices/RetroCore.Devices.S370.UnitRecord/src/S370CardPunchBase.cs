//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Buses.S370Channel;

namespace RetroCore.Devices.S370.UnitRecord
{
    /// <summary>
    /// How punched cards are written to the host file.
    /// </summary>
    public enum S370PunchOutputFormat
    {
        /// <summary>
        /// One text line per card, translated with the punch's code page, trailing blanks removed,
        /// each line ended with LF.
        /// </summary>
        Text = 0,

        /// <summary>
        /// 80 EBCDIC bytes per card, nothing between cards; a card punched in data mode 2 (3525)
        /// is written as its 160 card image bytes.
        /// </summary>
        Binary = 1,
    }

    /// <summary>
    /// What the 2540 and 3525 punches share: blank cards in the hopper, the start and stop keys,
    /// the write that fills the punch buffer, stackers, and the host file of punched cards.
    /// </summary>
    /// <remarks>
    /// <para>A write fills the punch buffer from the channel; a short count leaves the remaining
    /// columns blank (2540: GA24-3312-9 page 13; 3525: GA21-9124-5 page 72, "fills the remaining
    /// unfilled positions with blanks (hexadecimal 40 in EBCDIC"). Channel end comes when the
    /// transfer is over, device end when the card has been punched. Every punched card is kept in
    /// <see cref="PunchedCards"/> and, when a host file is attached, written to it at the card's
    /// device end.</para>
    /// <para>Both run-ins feed two cards (2540 page 13, 3525 page 25). The feed that takes the last
    /// blank card from the hopper turns the ready light off (2540 page 14).</para>
    /// </remarks>
    public abstract class S370CardPunchBase : S370UnitRecordDevice, IDisposable
    {
        private readonly List<byte[]> _punched = new List<byte[]>();
        private readonly int[] _stacked = new int[3];

        // The card being punched, written out at device end, or null (run-in).
        private byte[]? _punching;
        private int _punchingPocket;

        private int _blankCards;
        private bool _cardsInFeed;
        private bool _ready;
        private long _lastPunchStart = long.MinValue;

        private Stream? _output;
        private S370PunchOutputFormat _format;

        /// <summary>
        /// Initializes a new instance of the <see cref="S370CardPunchBase"/> class: not ready,
        /// empty hopper, no host file.
        /// </summary>
        /// <param name="clock">
        /// Reads the machine time in nanoseconds.
        /// </param>
        protected S370CardPunchBase(S370UnitRecordClock clock)
            : base(clock)
        {
        }

        /// <summary>
        /// Gets or sets the code page for text output.
        /// </summary>
        public S370CodePage CodePage { get; set; } = S370CodePage.Default;

        /// <summary>
        /// Gets a value indicating whether the punch is ready.
        /// </summary>
        public bool Ready => _ready;

        /// <summary>
        /// Gets the blank cards left in the hopper.
        /// </summary>
        public int BlankCards => _blankCards;

        /// <summary>
        /// Gets every card punched so far, 80 EBCDIC bytes each.
        /// </summary>
        public IReadOnlyList<byte[]> PunchedCards => _punched;

        /// <summary>
        /// Gets the card cycle time at the punch's rated speed, nanoseconds.
        /// </summary>
        public abstract long CardCycleNanoseconds { get; }

        /// <summary>
        /// Gets the time the last punch cycle started (MinValue when none has).
        /// </summary>
        protected long LastPunchStart => _lastPunchStart;

        /// <summary>
        /// Cards stacked in a pocket.
        /// </summary>
        /// <param name="pocket">
        /// 0 = first stacker, 1 = second, 2 = third.
        /// </param>
        /// <returns>
        /// The number of cards stacked there.
        /// </returns>
        public int CardsStacked(int pocket) => _stacked[pocket];

        /// <summary>
        /// Write every card punched from now on to a host file (created or replaced).
        /// </summary>
        /// <param name="path">
        /// The host file.
        /// </param>
        /// <param name="format">
        /// Text or binary card images.
        /// </param>
        public void AttachOutput(string path, S370PunchOutputFormat format)
        {
            ArgumentNullException.ThrowIfNull(path);
            DetachOutput();
            _output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
            _format = format;
        }

        /// <summary>
        /// Close the host file, if any.
        /// </summary>
        public void DetachOutput()
        {
            _output?.Dispose();
            _output = null;
        }

        /// <summary>
        /// Close the host file.
        /// </summary>
        public void Dispose() => DetachOutput();

        /// <summary>
        /// Put blank cards in the punch hopper.
        /// </summary>
        /// <param name="count">
        /// How many.
        /// </param>
        public void LoadBlankCards(int count)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(count);
            _blankCards += count;
        }

        /// <summary>
        /// The stop key: the punch is not ready.
        /// </summary>
        public void PressStop() => _ready = false;

        /// <summary>
        /// The start key: with no cards in the feed, two cards are fed in; then the punch is ready
        /// and gives device end.
        /// </summary>
        /// <remarks>
        /// Run-in time: two card cycles (3525 page 25 says two feed cycles; for the 2540 the time is
        /// derived from the same two cycles, ASSUMPTION).
        /// </remarks>
        public void PressStart()
        {
            if (_ready || OperationRunning)
            {
                return;
            }

            if (!_cardsInFeed)
            {
                if (_blankCards == 0)
                {
                    return;
                }

                int take = _blankCards < 2 ? _blankCards : 2;
                _blankCards -= take;
                _cardsInFeed = true;
                _ready = _blankCards > 0;
                if (!_ready)
                {
                    // The run-in took the last card from the hopper: ready light off.
                    return;
                }

                _lastPunchStart = Now;
                ScheduleDeviceEnd(Now + (2 * CardCycleNanoseconds), S370UnitStatus.None);
                return;
            }

            if (_blankCards > 0)
            {
                _ready = true;
                RaiseReadyDeviceEnd();
            }
        }

        /// <summary>
        /// Fill the punch buffer from the channel, blank-filling a short card.
        /// </summary>
        /// <param name="data">
        /// The data path.
        /// </param>
        /// <returns>
        /// The 80-column card image.
        /// </returns>
        protected static byte[] TakeCard(IS370DataPath data)
        {
            byte[] card = new byte[S370CardDeck.Columns];
            int col = 0;
            while (col < S370CardDeck.Columns && data.TryTakeByte(out byte b))
            {
                card[col] = b;
                col++;
            }

            for (; col < S370CardDeck.Columns; col++)
            {
                card[col] = 0x40;
            }

            return card;
        }

        /// <summary>
        /// Fill the punch buffer from the channel in data mode 2 (GA21-9124-5 pages 8 and 72): up
        /// to 160 bytes, bits 0 and 1 ignored, unfilled positions X'00'.
        /// </summary>
        /// <param name="data">
        /// The data path.
        /// </param>
        /// <returns>
        /// The 160-byte card image.
        /// </returns>
        protected static byte[] TakeCardImage(IS370DataPath data)
        {
            byte[] card = new byte[S370CardDeck.CardImageBytes];
            int i = 0;
            while (i < S370CardDeck.CardImageBytes && data.TryTakeByte(out byte b))
            {
                card[i] = (byte)(b & 0x3F);
                i++;
            }

            return card;
        }

        /// <summary>
        /// Start punching <paramref name="card"/>: the cycle starts at <paramref name="start"/> and
        /// device end comes at <paramref name="deviceEnd"/>.
        /// </summary>
        /// <param name="card">
        /// The card image.
        /// </param>
        /// <param name="pocket">
        /// The stacker.
        /// </param>
        /// <param name="start">
        /// Machine time the punch cycle starts.
        /// </param>
        /// <param name="deviceEnd">
        /// Machine time of the device end.
        /// </param>
        protected void BeginPunch(byte[] card, int pocket, long start, long deviceEnd)
        {
            _punching = card;
            _punchingPocket = pocket;
            _lastPunchStart = start;
            ScheduleDeviceEnd(deviceEnd, S370UnitStatus.None);
        }

        /// <inheritdoc/>
        protected override void OnDeviceEnd()
        {
            if (_punching == null)
            {
                // The run-in's device end.
                return;
            }

            byte[] card = _punching;
            _punching = null;
            _punched.Add(card);
            _stacked[_punchingPocket]++;
            WriteToHost(card);

            // A blank card comes from the hopper for the next cycle; taking the last one turns the
            // ready light off.
            if (_blankCards > 0)
            {
                _blankCards--;
            }

            if (_blankCards == 0)
            {
                _ready = false;
            }
        }

        /// <summary>
        /// Write one card to the host file.
        /// </summary>
        /// <param name="card">
        /// The card image.
        /// </param>
        private void WriteToHost(byte[] card)
        {
            if (_output == null)
            {
                return;
            }

            if (card.Length != S370CardDeck.Columns && _format != S370PunchOutputFormat.Binary)
            {
                // A card punched in data mode 2 goes to text through the card code
                // (GX20-1850-3, see S370CardCode). A column with more than one punch in rows 1-7
                // has no EBCDIC code (GA24-3312-9 page 9), so it has no character either. CHOSEN:
                // the host text file gets a question mark (X'6F') in that column; the card itself
                // is kept as punched, and binary output holds its holes.
                if (!S370CardCode.TryFromCardImage(card, out byte[] translated, out int badColumn))
                {
                    for (int col = badColumn - 1; col < S370CardDeck.Columns; col++)
                    {
                        int holes = ((card[2 * col] & 0x3F) << 6) | (card[(2 * col) + 1] & 0x3F);
                        if (!S370CardCode.TryFromHoles(holes, out _)) translated[col] = 0x6F;
                    }
                }

                card = translated;
            }

            if (_format == S370PunchOutputFormat.Binary)
            {
                _output.Write(card, 0, card.Length);
                _output.Flush();
                return;
            }

            int end = card.Length;
            while (end > 0 && card[end - 1] == CodePage.Space)
            {
                end--;
            }

            var line = new StringBuilder(end + 1);
            for (int i = 0; i < end; i++)
            {
                line.Append(CodePage.ToPrintable(card[i]));
            }

            line.Append('\n');
            byte[] bytes = Encoding.UTF8.GetBytes(line.ToString());
            _output.Write(bytes, 0, bytes.Length);
            _output.Flush();
        }
    }
}
