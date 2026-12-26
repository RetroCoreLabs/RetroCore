//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Buses.S370Channel;

namespace RetroCore.Devices.S370.UnitRecord
{
    /// <summary>
    /// The 3505 models (GA21-9124-5 page 96).
    /// </summary>
    public enum S370CardReader3505Model
    {
        /// <summary>
        /// 3505 Model B1: 800 cards per minute, 75 ms per card cycle.
        /// </summary>
        B1 = 1,

        /// <summary>
        /// 3505 Model B2: 1200 cards per minute, 50 ms per card cycle.
        /// </summary>
        B2 = 2,
    }

    /// <summary>
    /// The IBM 3505 Card Reader, reading 80-column cards in data mode 1 (EBCDIC), without the
    /// optical mark read and read column eliminate features.
    /// </summary>
    /// <remarks>
    /// <para>Source: IBM 3504 Card Reader, 3505 Card Reader and 3525 Card Punch Subsystem
    /// GA21-9124-5 (October 1974): run-in page 23, commands pages 64-72, status pages 88-90, sense
    /// pages 92-95, rates page 96.</para>
    /// <para><b>Commands</b>: sense 0000 0100 (four bytes), no-op 0000 0011, read feed select
    /// stacker ssF0 D010 (stacker bits 11 make it a read only), feed select stacker ss10 F011.
    /// F is the format bit and D the data mode bit. A formatted command to an unformatted reader
    /// is command reject (page 77); the reader is always unformatted here because the format
    /// commands belong to the uninstalled RCE and OMR features, and a command for an uninstalled
    /// feature is command reject (page 93, sense byte 0 bit 0). Any other code is command reject.</para>
    /// <para><b>Ending</b>: read feed select stacker gives channel end at the end of the data
    /// transfer and device end when the next card's data is in the buffer (page 70). Feed select
    /// stacker gives channel end at initial selection and device end at buffer full (page 67).
    /// Read only gives both at the end of the transfer (page 68).</para>
    /// <para><b>Run-in</b> (page 23): two card cycles, card 1's data in the buffer, then ready and
    /// device end. Hopper and end of file: see <see cref="S370CardReaderBase"/>.</para>
    /// <para><b>Data mode 2</b> (card image, page 8): 160 bytes, two a column, from a card loaded
    /// as a card image (<see cref="S370CardReaderBase.LoadCardImageFile"/>).</para>
    /// <para>A data mode 2 read of a card loaded as EBCDIC, and a data mode 1 read of a card
    /// loaded as a card image, go through the card code table <see cref="S370CardCode"/>.</para>
    /// <para>A data mode 1 read of a card image column with an invalid punch pattern gives data
    /// check at channel end (page 93); the byte sent for it is X'00' (CHOSEN, see
    /// <see cref="S370CardCode.TryFromCardImage"/>). <b>Not built</b>: the diagnostic read. The card checks
    /// (validity, read check, motion malfunction) never occur for a host deck.</para>
    /// </remarks>
    public sealed class S370CardReader3505 : S370CardReaderBase
    {
        private readonly S370CardReader3505Model _model;
        private readonly byte[] _sense = new byte[4];

        /// <inheritdoc/>
        protected override string SenseForLog() => S370ChannelLog.Bytes(_sense, 0, _sense.Length, _sense.Length);

        /// <summary>
        /// Sense byte 0 bit 0: command reject.
        /// </summary>
        public const byte Sense0CommandReject = 0x80;

        /// <summary>
        /// Sense byte 0 bit 4: data check (invalid card code in data mode 1, page 93).
        /// </summary>
        public const byte Sense0DataCheck = 0x08;

        /// <summary>
        /// Sense byte 0 bit 1: intervention required.
        /// </summary>
        public const byte Sense0InterventionRequired = 0x40;

        /// <summary>
        /// Sense byte 1 bit 0: permanent error (comes with command reject, page 94).
        /// </summary>
        public const byte Sense1PermanentError = 0x80;

        /// <summary>
        /// Sense byte 1 bit 3: retry after intervention required complete (comes with intervention
        /// required, page 94).
        /// </summary>
        public const byte Sense1RetryAfterIntervention = 0x10;

        /// <summary>
        /// Sense, four bytes.
        /// </summary>
        public const byte CommandSense = 0x04;

        /// <summary>
        /// No-op.
        /// </summary>
        public const byte CommandNoOp = 0x03;

        /// <summary>
        /// Read, feed, select stacker 1 (0000 0010).
        /// </summary>
        public const byte CommandReadFeed = 0x02;

        /// <summary>
        /// Read only (1100 0010).
        /// </summary>
        public const byte CommandReadOnly = 0xC2;

        /// <summary>
        /// Feed, select stacker 1 (0010 0011).
        /// </summary>
        public const byte CommandFeed = 0x23;

        /// <summary>
        /// Initializes a new instance of the <see cref="S370CardReader3505"/> class: not ready,
        /// empty hopper.
        /// </summary>
        /// <param name="model">
        /// The model (speed).
        /// </param>
        /// <param name="clock">
        /// Reads the machine time in nanoseconds.
        /// </param>
        public S370CardReader3505(S370CardReader3505Model model, S370UnitRecordClock clock)
            : base(clock)
        {
            _model = model;
        }

        /// <inheritdoc/>
        public override ushort DeviceType => 0x3505;

        /// <inheritdoc/>
        /// <remarks>
        /// GA21-9124-5 page 88: "The contents of the status byte, except bit 6, are reset by
        /// ... a system reset": unit check (bit 6) stays pending.
        /// <para>GA21-9124-5 page 86: system reset "operates the same as selective reset", which
        /// "between Channel End and Device End ... has no effect because the device is in
        /// mechanical motion and continues in motion until the normal stopping point. The device
        /// is busy until Device End is accepted." (<see cref="S370UnitRecordDevice.SystemReset"/>)</para>
        /// </remarks>
        protected override S370UnitStatus StatusKeptOnSystemReset => S370UnitStatus.UnitCheck;

        /// <summary>
        /// Gets the model.
        /// </summary>
        public S370CardReader3505Model Model => _model;

        /// <inheritdoc/>
        /// <remarks>
        /// Page 96: B1 75 ms per cycle, B2 50 ms per cycle.
        /// </remarks>
        public override long CardCycleNanoseconds => _model == S370CardReader3505Model.B1 ? 75_000_000 : 50_000_000;

        /// <summary>
        /// Gets the four sense bytes as the next sense command would send them.
        /// </summary>
        public byte[] SenseBytes
        {
            get
            {
                byte[] copy = (byte[])_sense.Clone();
                if (!Ready)
                {
                    copy[0] |= Sense0InterventionRequired;
                    copy[1] |= Sense1RetryAfterIntervention;
                }

                return copy;
            }
        }

        /// <inheritdoc/>
        protected override int RunInCards => 2;

        /// <inheritdoc/>
        /// <remarks>
        /// Page 23: "The reader takes two card feed cycles".
        /// </remarks>
        protected override long RunInNanoseconds => 2 * CardCycleNanoseconds;

        /// <inheritdoc/>
        protected override S370UnitStatus SelectCommand(byte command)
        {
            if (command == CommandSense)
            {
                return S370UnitStatus.None;
            }

            if (command != CommandNoOp)
            {
                // ASSUMPTION: as on the 2540 and the 3211, the sense bytes describe the last
                // command and are reset by a new one other than sense or no-op; GA21-9124-5 does
                // not say when they are reset.
                Array.Clear(_sense);
            }

            if (command == CommandNoOp)
            {
                // Page 66: channel end and device end at initial selection; "Unit check will be
                // presented ... if the device is not operational because of an intervention
                // required condition."
                return Ready ? S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd : S370UnitStatus.UnitCheck;
            }

            bool read = (command & 0x17) == 0x02;
            bool feed = (command & 0x37) == 0x23 && (command >> 6) != 3;
            if (!read && !feed)
            {
                return Reject();
            }

            if ((read && (command & 0x20) != 0) || (feed && (command & 0x08) != 0))
            {
                // A formatted command to an unformatted reader (page 77).
                return Reject();
            }

            if (!Ready)
            {
                return S370UnitStatus.UnitCheck;
            }

            if (feed)
            {
                if (!BufferFull)
                {
                    // ASSUMPTION: with every card used a feed has nothing to read; it is refused
                    // like a read, with unit exception (page 90 names only the read command).
                    EndOfDeck();
                    return S370UnitStatus.UnitException;
                }

                Feed(command >> 6);
                return S370UnitStatus.ChannelEnd;
            }

            if (!BufferFull)
            {
                // Page 90: "Unit exception is returned at initial selection for the first read
                // command after the last card has been used."
                EndOfDeck();
                return S370UnitStatus.UnitException;
            }

            return S370UnitStatus.None;
        }

        /// <inheritdoc/>
        protected override S370UnitStatus ExecuteCommand(byte command, IS370DataPath data, out long nanoseconds)
        {
            ArgumentNullException.ThrowIfNull(data);
            nanoseconds = 0;
            if (command == CommandSense)
            {
                // Page 64: sense bytes 0-3; channel end and device end after the last.
                byte[] s = SenseBytes;
                for (int i = 0; i < s.Length; i++)
                {
                    if (!data.TryPutByte(s[i]))
                    {
                        break;
                    }
                }

                return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
            }

            if ((command & 0x17) != 0x02)
            {
                throw new InvalidOperationException("3505 command X'" + command.ToString("X2") + "' was not accepted by Select.");
            }

            // Data mode 2 (bit 4 of the command, page 70): the card image, two bytes a column
            // (page 8); data mode 1: 80 EBCDIC bytes.
            S370UnitStatus dataCheck = S370UnitStatus.None;
            byte[] card = BufferCard();
            bool imageMode = (command & 0x08) != 0;
            int length = imageMode ? S370CardDeck.CardImageBytes : S370CardDeck.Columns;
            if (card.Length != length)
            {
                if (imageMode)
                {
                    // An EBCDIC card read as a card image: the holes of each column (GX20-1850-3
                    // card code, see S370CardCode), two bytes a column (page 8).
                    card = S370CardCode.ToCardImage(card);
                }
                else if (!S370CardCode.TryFromCardImage(card, out byte[] translated, out _))
                {
                    // Page 93 sense byte 0 bit 4: data check at channel end for an invalid EBCDIC
                    // card code in data mode 1, but GA21-9124-5 does not say what byte is sent
                    // for the invalid column (see S370CardCode.TryFromCardImage).
                    _sense[0] |= Sense0DataCheck;
                    dataCheck = S370UnitStatus.UnitCheck;
                    card = translated;
                }
                else
                {
                    card = translated;
                }
            }

            for (int i = 0; i < length; i++)
            {
                if (!data.TryPutByte(card[i]))
                {
                    break;
                }
            }

            int stacker = command >> 6;
            if (stacker == 3)
            {
                // Read only: "Channel End At end of data transfer. Device End At end of data
                // transfer. Card Motion None." (page 68).
                return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd | dataCheck;
            }

            Feed(stacker);
            return S370UnitStatus.ChannelEnd | dataCheck;
        }

        /// <summary>
        /// Command reject: sense byte 0 bit 0 with permanent error (page 93-94).
        /// </summary>
        /// <returns>
        /// Unit check.
        /// </returns>
        private S370UnitStatus Reject()
        {
            _sense[0] = Sense0CommandReject;
            _sense[1] = Sense1PermanentError;
            return S370UnitStatus.UnitCheck;
        }

        /// <summary>
        /// One card feed cycle into <paramref name="stacker"/>.
        /// </summary>
        /// <param name="stacker">
        /// Stacker bits: 00 stacker 1, 01 and 10 stacker 2 (page 67).
        /// </param>
        /// <remarks>
        /// ASSUMPTION: a feed starts at the next card cycle (one cycle after the last feed began)
        /// and device end ("at buffer full") comes one card cycle after it starts; the manual
        /// gives the cycle time, not the position of buffer full inside it.
        /// </remarks>
        private void Feed(int stacker)
        {
            long now = Now;
            long last = LastFeedStart;
            long start = now;
            if (last != long.MinValue && last + CardCycleNanoseconds > now)
            {
                start = last + CardCycleNanoseconds;
            }

            StartFeed(stacker == 0 ? 0 : 1, start, start + CardCycleNanoseconds);
        }
    }
}
