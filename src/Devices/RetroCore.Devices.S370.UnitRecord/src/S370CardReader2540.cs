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
    /// The reader side of the IBM 2540 Card Read-Punch on a 2821 Control Unit, 1000 cards per
    /// minute, reading 80-column cards in Data Mode 1.
    /// </summary>
    /// <remarks>
    /// <para>Source: IBM 2821 Control Unit Unit Description GA24-3312-9 (October 1982), "IBM 2540
    /// Card Read-Punch", pages 12-29.</para>
    /// <para><b>Buffer</b></para>
    /// The 2821 holds the data of one card in its read buffer. A read command sends the buffer to
    /// the channel; a feed then stacks that card and reads the next card into the buffer (page 16,
    /// "Read Feed and Select Stacker", Action 1-3). The start key's run-in feeds three cards, the
    /// buffer then holding the first (page 12). Hopper, end of file and ready: see
    /// <see cref="S370CardReaderBase"/>.
    /// <para><b>Sequence rule</b> (page 14): a read after a read with no feed between (type AB
    /// then AB or AA) is executed with unit check and unusual command sequence at channel end; a
    /// feed that is the first command after run-in, or does not follow a read without feed, is
    /// command reject (page 18).</para>
    /// <para>The diagnostic check read (1100 0110, page 26) sends the check planes: all zero.</para>
    /// <para><b>1400 compatibility read</b> (11C1 0010, page 17): the buffer is sent, channel end
    /// and device end together after it, and 6 ms from the start of the transfer the card feeds
    /// into R1 by itself, unless a command given in those 6 ms started the feed. See
    /// <see cref="ExecuteCommand"/>.</para>
    /// <para><b>Invalid card code</b> in a card image: data check with channel end (page 22), and
    /// X'00' for the column (CHOSEN, see <see cref="S370CardCode.TryFromCardImage"/>).</para>
    /// <para><b>Not built</b>: the 51-column
    /// and column binary features (without column binary a Data Mode 2 command reads in Data Mode
    /// 1, page 15, and that is what is done), bus-out parity and hole-count checks (the host deck
    /// has no parity or hole errors), the two-channel switch.</para>
    /// </remarks>
    public sealed class S370CardReader2540 : S370CardReaderBase
    {
        private byte _sense;

        // Type letter the last command ended in (page 14): 'A', 'B', or '\0' for none since the
        // run-in (the first command must then be a read).
        private char _lastEnd;

        // 1400 compatibility read (page 17): the machine time its 6 ms end, or MinValue when no
        // such time is running.
        private long _automaticFeedAt = long.MinValue;

        // The card of a compatibility read is being fed.
        private bool _compatibilityFeed;

        // From a compatibility read until the first command after its device end.
        private bool _compatibility;

        /// <summary>
        /// Sense bit 0: command reject.
        /// </summary>
        public const byte SenseCommandReject = 0x80;

        /// <summary>
        /// Sense bit 1: intervention required (not ready, hopper empty, stacker full, jam).
        /// </summary>
        public const byte SenseInterventionRequired = 0x40;

        /// <summary>
        /// Sense bit 2: bus-out check.
        /// </summary>
        public const byte SenseBusOutCheck = 0x20;

        /// <summary>
        /// Sense bit 3: equipment check.
        /// </summary>
        public const byte SenseEquipmentCheck = 0x10;

        /// <summary>
        /// Sense bit 4: data check (invalid card code).
        /// </summary>
        public const byte SenseDataCheck = 0x08;

        /// <summary>
        /// Sense bit 6: unusual command sequence, a read following a read with no feed between.
        /// </summary>
        public const byte SenseUnusualCommandSequence = 0x02;

        /// <summary>
        /// No-op, an immediate command (page 20).
        /// </summary>
        public const byte CommandNoOp = 0x03;

        /// <summary>
        /// Sense, one byte (page 20).
        /// </summary>
        public const byte CommandSense = 0x04;

        /// <summary>
        /// Read, feed, select stacker R1 (00C0 0010, type AA). R2 is 0x42, RP3 0x82; bit 2 (0x20)
        /// asks for Data Mode 2.
        /// </summary>
        public const byte CommandReadFeedR1 = 0x02;

        /// <summary>
        /// Read, no feed or stacker select (11C0 0010, type AB).
        /// </summary>
        public const byte CommandReadNoFeed = 0xC2;

        /// <summary>
        /// Feed, select stacker R1 (0010 0011, type BA). R2 is 0x63, RP3 0xA3.
        /// </summary>
        public const byte CommandFeedR1 = 0x23;

        /// <summary>
        /// Card cycle at 1000 cards per minute: 60 000 ms / 1000.
        /// </summary>
        public const long CycleNanoseconds = 60_000_000;

        /// <summary>
        /// Minimum time from channel end to device end, 1000 cards per minute reader (page 29,
        /// "Channel-End to Device-End", 1a: 50 milliseconds).
        /// </summary>
        public const long ChannelEndToDeviceEndNanoseconds = 50_000_000;

        /// <summary>
        /// Clutch access after the motor has stopped (page 29: "If no cards have been fed for 30
        /// seconds or more, the motor stops and a 500-millisecond clutch access is required").
        /// </summary>
        public const long MotorStartNanoseconds = 500_000_000;

        /// <summary>
        /// Idle time after which the motor stops (page 29: 30 seconds).
        /// </summary>
        public const long MotorStopIdleNanoseconds = 30_000_000_000;

        /// <summary>
        /// Time from the start of the data transfer of a 1400 compatibility read to the automatic
        /// feed (page 17 action 2: "A 6-millisecond timeout starts at the beginning of data
        /// transfer to the channel").
        /// </summary>
        public const long CompatibilityTimeoutNanoseconds = 6_000_000;

        /// <summary>
        /// Initializes a new instance of the <see cref="S370CardReader2540"/> class: not ready,
        /// empty hopper.
        /// </summary>
        /// <param name="clock">
        /// Reads the machine time in nanoseconds.
        /// </param>
        public S370CardReader2540(S370UnitRecordClock clock)
            : base(clock)
        {
        }

        /// <inheritdoc/>
        public override ushort DeviceType => 0x2540;

        /// <inheritdoc/>
        public override long CardCycleNanoseconds => CycleNanoseconds;

        /// <summary>
        /// Gets the sense byte as the next sense command would send it.
        /// </summary>
        public byte Sense => (byte)(_sense | (Ready ? 0 : SenseInterventionRequired));

        /// <inheritdoc/>
        protected override string SenseForLog() => Sense.ToString("X2", System.Globalization.CultureInfo.InvariantCulture);

        /// <inheritdoc/>
        /// <remarks>
        /// GA24-3312-9 page 69: "In the case of the 2540 read, feed, and no stacker selection
        /// compatibility command, the 2821 connection is maintained until the device-end that
        /// occurs after the card feed is accepted."
        /// </remarks>
        internal override bool HoldsConnection => _automaticFeedAt != long.MinValue || _compatibilityFeed
            || (_compatibility && (PendingOn(OperationInterface) & S370UnitStatus.DeviceEnd) != 0);

        /// <inheritdoc/>
        protected override int RunInCards => 3;

        /// <inheritdoc/>
        /// <remarks>
        /// ASSUMPTION: three card cycles (page 12 says three cards are fed, not how long it takes;
        /// 3 x 60 ms is derived from the 1000 cards per minute rate).
        /// </remarks>
        protected override long RunInNanoseconds => 3 * CycleNanoseconds;

        /// <inheritdoc/>
        protected override S370UnitStatus RejectCommand()
        {
            _sense = SenseCommandReject;
            return S370UnitStatus.UnitCheck;
        }

        /// <inheritdoc/>
        protected override S370UnitStatus SelectCommand(byte command)
        {
            StartAutomaticFeedWhenDue();
            if (OperationRunning)
            {
                // Page 17 action 5: "After the 6-millisecond timeout but before device-end for the
                // automatic feed of this compatibility command, the 2821 responds with busy-status
                // (bit 3) alone to any command." (The feed started just above; a selection that
                // finds the device busy does not get here.)
                return S370UnitStatus.Busy;
            }

            bool inTimeout = _automaticFeedAt != long.MinValue;
            if (!inTimeout) _compatibility = false;
            if (command == CommandSense && inTimeout)
            {
                // Page 17 action 4a: "Attention status (bit 0) is returned at initial selection
                // for a sense command. (A normal sense operation is not performed".
                return S370UnitStatus.Attention;
            }

            if (command == CommandSense)
            {
                // A sense is accepted even when not ready (page 23, combination 1 note).
                return S370UnitStatus.None;
            }

            if (command == CommandNoOp)
            {
                return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
            }

            // "all bits for a device are reset by acceptance of any new command to that device
            // other than Sense, Test I/O, or No-Op" (page 22).
            _sense = 0;

            CommandKind kind = Classify(command);
            if (kind == CommandKind.Reject)
            {
                _sense = SenseCommandReject;
                return S370UnitStatus.UnitCheck;
            }

            if (!Ready)
            {
                // "Unit-check (bit 6) alone at initial selection for: a. Intervention required".
                return S370UnitStatus.UnitCheck;
            }

            if (kind == CommandKind.DiagnosticCheckRead)
            {
                // Page 26: a transfer of check information; no card moves.
                return S370UnitStatus.None;
            }

            if (kind == CommandKind.Feed)
            {
                // Page 18: command reject when it is the first command after run-in or does not
                // follow a type-AB (or BB) command.
                if (_lastEnd != 'B')
                {
                    _sense = SenseCommandReject;
                    return S370UnitStatus.UnitCheck;
                }

                // "Channel-end is presented to the channel at initial selection (command
                // immediate)"; device end after the card reading.
                // Page 17 actions 4b and 6b: given in the 6 ms of a compatibility read it names
                // the stacker for that card, and the automatic feed does not come.
                _compatibilityFeed = inTimeout;
                _automaticFeedAt = long.MinValue;
                _lastEnd = 'A';
                Feed(command >> 6);
                return S370UnitStatus.ChannelEnd;
            }

            // A read. Page 16 item 1: unit exception at initial selection when end of file is on
            // and the last card has been stacked by the preceding command.
            if (!BufferFull)
            {
                EndOfDeck();
                return S370UnitStatus.UnitException;
            }

            return S370UnitStatus.None;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The 1400 compatibility read (GA24-3312-9 page 17). A type letter 'B' stands for it
        /// until its feed, so that a feed command is taken in the 6 ms and one after the
        /// automatic feed is rejected ("A read command must precede the next feed command").
        /// A read, feed and select stacker in the 6 ms sends the card again and feeds it (the
        /// note on page 17). CHOSEN, the page does not say: no unusual command sequence for a
        /// read in the 6 ms ("Any valid command to the reader can be issued"); a read with no
        /// feed leaves the 6 ms running; a second compatibility read starts them again.
        /// </remarks>
        protected override S370UnitStatus ExecuteCommand(byte command, IS370DataPath data, out long nanoseconds)
        {
            ArgumentNullException.ThrowIfNull(data);
            nanoseconds = 0;
            if (command == CommandSense)
            {
                // One sense byte; channel end and device end after it (page 20).
                data.TryPutByte(Sense);
                return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
            }

            CommandKind kind = Classify(command);
            if (kind == CommandKind.DiagnosticCheckRead)
            {
                SendCheckBytes(data);
                return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
            }

            if (kind != CommandKind.ReadFeed && kind != CommandKind.ReadNoFeed && kind != CommandKind.Compatibility)
            {
                throw new InvalidOperationException("2540 reader command X'" + command.ToString("X2") + "' was not accepted by Select.");
            }

            // A read after a read with no feed between is executed, with unit check and unusual
            // command sequence at channel end (pages 15 and 16 "Sequence" item 2, page 23 bit 6).
            bool unusual = _lastEnd == 'B' && _automaticFeedAt == long.MinValue;
            S370UnitStatus ending = S370UnitStatus.ChannelEnd;

            // Send the buffer. The channel stops early when its count runs out; 80 bytes is the
            // whole record and the 2821 then ends the transfer (page 15).
            byte[] card = BufferCard();
            if (card.Length != S370CardDeck.Columns)
            {
                // Without the column binary feature a data mode 2 command reads in data mode 1
                // (page 15): the card code is translated to EBCDIC (page 9, Figure 4; table from
                // GX20-1850-3, see S370CardCode).
                if (!S370CardCode.TryFromCardImage(card, out byte[] translated, out _))
                {
                    // Page 22 bit 4: an invalid card code gives data check with channel end, but
                    // no page of GA24-3312-9 says which byte the 2821 sends for that column (see
                    // S370CardCode.TryFromCardImage).
                    _sense |= SenseDataCheck;
                    ending |= S370UnitStatus.UnitCheck;
                }

                card = translated;
            }

            for (int col = 0; col < S370CardDeck.Columns; col++)
            {
                if (!data.TryPutByte(card[col]))
                {
                    break;
                }
            }

            if (unusual)
            {
                _sense |= SenseUnusualCommandSequence;
                ending |= S370UnitStatus.UnitCheck;
            }

            if (kind == CommandKind.Compatibility)
            {
                // Page 17: channel end and device end together after the data; unit exception
                // with them when end of file is on and this was the last card.
                _lastEnd = 'B';
                _compatibility = true;
                WakeForWork();
                _automaticFeedAt = Now + CompatibilityTimeoutNanoseconds;
                if (EndOfFile && BufferIsLastCard)
                {
                    ending |= S370UnitStatus.UnitException;
                }

                return ending | S370UnitStatus.DeviceEnd;
            }

            if (kind == CommandKind.ReadNoFeed)
            {
                // "Channel-end and device-end are presented to the channel together after the end
                // of data transfer" (page 16, right column).
                _lastEnd = 'B';
                return ending | S370UnitStatus.DeviceEnd;
            }

            // Read, feed, select stacker: channel end now, device end after the card feed.
            _compatibilityFeed = _automaticFeedAt != long.MinValue;
            _automaticFeedAt = long.MinValue;
            _lastEnd = 'A';
            Feed(command >> 6);
            return ending;
        }

        /// <inheritdoc/>
        protected override void OnRunIn()
        {
            _lastEnd = '\0';
            _automaticFeedAt = long.MinValue;
        }

        /// <inheritdoc/>
        protected override void OnClock()
        {
            base.OnClock();
            StartAutomaticFeedWhenDue();
        }

        /// <inheritdoc/>
        protected override long NextOwnWork(long now)
        {
            long due = base.NextOwnWork(now);
            return _automaticFeedAt != long.MinValue && !OperationRunning && _automaticFeedAt < due ? _automaticFeedAt : due;
        }

        /// <inheritdoc/>
        protected override void OnDeviceEnd()
        {
            base.OnDeviceEnd();
            if (!_compatibilityFeed) return;

            // Page 14: a last card read with a compatibility command had its unit exception at
            // channel end; "The reader is then in a not-ready condition", and page 27: "the
            // end-of-file light is turned off".
            _compatibilityFeed = false;
            if (EndOfFile && !BufferFull) EndOfDeck();
        }

        /// <summary>
        /// The automatic feed of a 1400 compatibility read (page 17 actions 5 to 7): starts when
        /// the 6 ms are over, into stacker R1.
        /// </summary>
        private void StartAutomaticFeedWhenDue()
        {
            if (_automaticFeedAt == long.MinValue || OperationRunning || Now < _automaticFeedAt) return;
            _automaticFeedAt = long.MinValue;
            _lastEnd = 'A';
            _compatibilityFeed = true;
            Feed(0);
        }

        /// <summary>
        /// Diagnostic check read (GA24-3312-9 page 26-27): one check byte per buffer position,
        /// bits 3-7 for XU and XL check planes, buffer parity, read translate and buffer address
        /// checks. A host deck has no parity, translate or address errors, so a good machine's
        /// answer is sent: every byte zero.
        /// </summary>
        /// <remarks>
        /// INTERPRETATION: one byte per card column of the buffer (80), since "Bits 3, 4, and 5
        /// can appear in any byte to indicate the position of error"; channel end and device end
        /// together, as no card moves (the manual gives no ending for this command). The command
        /// does not change the read/feed sequence (page 14), which names only read and feed types.
        /// </remarks>
        /// <param name="data">
        /// The data path.
        /// </param>
        internal static void SendCheckBytes(IS370DataPath data)
        {
            for (int col = 0; col < S370CardDeck.Columns; col++)
            {
                if (!data.TryPutByte(0))
                {
                    break;
                }
            }
        }

        /// <summary>
        /// Start a card feed and schedule its device end.
        /// </summary>
        /// <param name="pocket">
        /// 0 = R1, 1 = R2, 2 = RP3.
        /// </param>
        /// <remarks>
        /// Timing (page 29 and Figure 6): the feed starts at the next card cycle (one every 60 ms
        /// at 1000 cards per minute), or 500 ms from now when no card has fed for 30 seconds;
        /// device end is 50 ms after the feed starts. ASSUMPTION: Figure 6's clutch points are
        /// taken as one per 60 ms card cycle counted from the last feed, and the 50 ms minimum
        /// channel-end-to-device-end is counted from the start of the feed.
        /// </remarks>
        private void Feed(int pocket)
        {
            long now = Now;
            long last = LastFeedStart;
            long start;
            if (last == long.MinValue || now - last >= MotorStopIdleNanoseconds)
            {
                start = now + MotorStartNanoseconds;
            }
            else
            {
                long nextCycle = last + CycleNanoseconds;
                start = now > nextCycle ? now : nextCycle;
            }

            StartFeed(pocket, start, start + ChannelEndToDeviceEndNanoseconds);
        }

        /// <summary>
        /// Sort a command code into the commands of pages 15-20.
        /// </summary>
        /// <param name="command">
        /// The command code.
        /// </param>
        /// <returns>
        /// What the command is for the reader.
        /// </returns>
        private static CommandKind Classify(byte command)
        {
            int stacker = command >> 6;
            int low5 = command & 0x1F;
            if (low5 == 0x02 && stacker != 3)
            {
                return CommandKind.ReadFeed;
            }

            if ((command & 0xDF) == 0xC2)
            {
                return CommandKind.ReadNoFeed;
            }

            if ((command & 0xDF) == 0xD2)
            {
                return CommandKind.Compatibility;
            }

            if (command == 0x23 || command == 0x63 || command == 0xA3)
            {
                return CommandKind.Feed;
            }

            if (command == 0xC6)
            {
                return CommandKind.DiagnosticCheckRead;
            }

            // "any operation-command bit structure not defined in this publication causes the
            // command-reject indication" (page 22), and a write or read backward (page 22 bit 0).
            return CommandKind.Reject;
        }

        /// <summary>
        /// The reader's commands.
        /// </summary>
        private enum CommandKind
        {
            /// <summary>
            /// Not a reader command: command reject.
            /// </summary>
            Reject,

            /// <summary>
            /// Read, feed, select stacker (type AA).
            /// </summary>
            ReadFeed,

            /// <summary>
            /// Read, no feed or stacker select (type AB).
            /// </summary>
            ReadNoFeed,

            /// <summary>
            /// Feed, select stacker (type BA).
            /// </summary>
            Feed,

            /// <summary>
            /// Read, feed, no stacker select (1400 compatibility).
            /// </summary>
            Compatibility,

            /// <summary>
            /// Diagnostic check read.
            /// </summary>
            DiagnosticCheckRead,
        }
    }
}
