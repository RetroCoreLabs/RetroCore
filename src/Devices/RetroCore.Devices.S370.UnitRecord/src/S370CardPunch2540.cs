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
    /// The punch side of the IBM 2540 Card Read-Punch on a 2821 Control Unit, 300 cards per minute,
    /// punching 80-column cards in Data Mode 1, without the punch-feed-read feature.
    /// </summary>
    /// <remarks>
    /// <para>Source: GA24-3312-9 pages 12-29. Write, feed, select stacker is ssC0 0001 (P1 0x01, P2
    /// 0x41, RP3 0x81); the punch-feed-read write ssC0 1001 acts the same without the feature
    /// (page 19). Buffer, run-in and host file: see <see cref="S370CardPunchBase"/>.</para>
    /// <para><b>Reads to the punch</b> (page 16, "Read and No Feed or Stacker Select", valid to the
    /// punch with or without PFR): the punch buffer, which holds the last card written, goes to
    /// the channel and no card moves; channel end and device end together. A second one with no
    /// write between gives unit check with channel end and unusual command sequence (sense bit 6).
    /// The diagnostic read (1100 0010) is the same command (page 26). The diagnostic check read
    /// (1100 0110, page 26) sends the check planes: all zero.</para>
    /// <para><b>Diagnostic write</b> (10 0101, page 26): 160 six-bit bytes go past the punch
    /// translator into the reader's half of the buffer (the reader paired with
    /// <see cref="PairWith"/>); a read to the reader then returns them through the read
    /// translator. Channel end and device end together; command reject when the reader is busy.</para>
    /// <para><b>Chosen</b>, GA24-3312-9 does not say: before any card was written the punch buffer
    /// reads as blank columns; the 1400 compatibility read (11C1 0010, "Valid for reader or punch",
    /// page 17, "should be used for reader compatibility operation only") reads the punch buffer as
    /// the read with no feed does; a diagnostic write of fewer than 160 bytes leaves the rest of
    /// the buffer without punches; with no reader paired the diagnostic write is taken and nothing
    /// can read it back.</para>
    /// <para><b>Not built</b>: the punch-feed-read feature (PFR), column
    /// binary (a Data Mode 2 write punches in Data Mode 1 without the feature, page 15, and that is
    /// what is done), bus-out parity and hole-count checks, the equipment check when channel end is
    /// not accepted within 170 ms (page 23; the channel here always accepts it at once).</para>
    /// </remarks>
    public sealed class S370CardPunch2540 : S370CardPunchBase
    {
        private byte _sense;

        // The punch buffer: the last card written (page 16: write then read-no-feed reads "that
        // same data back"). CHOSEN: blank columns until the first write (no page says).
        private byte[] _buffer = BlankCard();

        // The last command was a read and no feed (page 16 Sequence item 2).
        private bool _lastWasReadNoFeed;

        // The read now accepted followed another read and no feed.
        private bool _readUnusual;

        // The reader of the same 2540, for the diagnostic write (page 26). Null until paired.
        private S370CardReader2540? _reader;

        /// <summary>
        /// Sense bit 0: command reject.
        /// </summary>
        public const byte SenseCommandReject = 0x80;

        /// <summary>
        /// Sense bit 1: intervention required.
        /// </summary>
        public const byte SenseInterventionRequired = 0x40;

        /// <summary>
        /// Sense bit 3: equipment check.
        /// </summary>
        public const byte SenseEquipmentCheck = 0x10;

        /// <summary>
        /// Sense bit 6: unusual command sequence.
        /// </summary>
        public const byte SenseUnusualCommandSequence = 0x02;

        /// <summary>
        /// Read and no feed or stacker select, Data Mode 1 (11C0 0010); 0xE2 is Data Mode 2.
        /// </summary>
        public const byte CommandReadNoFeed = 0xC2;

        /// <summary>
        /// Diagnostic check read (1100 0110).
        /// </summary>
        public const byte CommandDiagnosticCheckRead = 0xC6;

        /// <summary>
        /// No-op, immediate.
        /// </summary>
        public const byte CommandNoOp = 0x03;

        /// <summary>
        /// Sense, one byte.
        /// </summary>
        public const byte CommandSense = 0x04;

        /// <summary>
        /// Write, feed, select stacker P1 (00C0 0001, type BB).
        /// </summary>
        public const byte CommandWriteP1 = 0x01;

        /// <summary>
        /// Card cycle at 300 cards per minute: 60 000 ms / 300.
        /// </summary>
        public const long CycleNanoseconds = 200_000_000;

        /// <summary>
        /// Minimum channel end to device end for the punch (page 29: 300 cards per minute, 175 ms).
        /// </summary>
        public const long ChannelEndToDeviceEndNanoseconds = 175_000_000;

        /// <summary>
        /// Clutch access after the motor has stopped (page 29: 500 ms after 30 seconds idle).
        /// </summary>
        public const long MotorStartNanoseconds = 500_000_000;

        /// <summary>
        /// Idle time after which the motor stops (page 29: 30 seconds).
        /// </summary>
        public const long MotorStopIdleNanoseconds = 30_000_000_000;

        /// <summary>
        /// Initializes a new instance of the <see cref="S370CardPunch2540"/> class: not ready,
        /// empty hopper, no host file.
        /// </summary>
        /// <param name="clock">
        /// Reads the machine time in nanoseconds.
        /// </param>
        public S370CardPunch2540(S370UnitRecordClock clock)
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

        /// <summary>
        /// Tell the punch which reader shares its 2540 and its 2821 read-punch buffer, so the
        /// diagnostic write (GA24-3312-9 page 26) can store into the reader's half.
        /// </summary>
        /// <param name="reader">
        /// The reader of the same 2540.
        /// </param>
        public void PairWith(S370CardReader2540 reader)
        {
            ArgumentNullException.ThrowIfNull(reader);
            _reader = reader;
        }

        /// <inheritdoc/>
        protected override S370UnitStatus RejectCommand()
        {
            _sense = SenseCommandReject;
            return S370UnitStatus.UnitCheck;
        }

        /// <inheritdoc/>
        protected override S370UnitStatus SelectCommand(byte command)
        {
            if (command == CommandSense)
            {
                return S370UnitStatus.None;
            }

            if (command == CommandNoOp)
            {
                return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
            }

            _sense = 0;
            bool readBefore = _lastWasReadNoFeed;
            _lastWasReadNoFeed = false;
            if (IsWrite(command))
            {
                return Ready ? S370UnitStatus.None : S370UnitStatus.UnitCheck;
            }

            if (IsBufferRead(command))
            {
                if (!Ready)
                {
                    return S370UnitStatus.UnitCheck;
                }

                _lastWasReadNoFeed = true;
                _readUnusual = readBefore;
                return S370UnitStatus.None;
            }

            if (command == CommandDiagnosticCheckRead)
            {
                return Ready ? S370UnitStatus.None : S370UnitStatus.UnitCheck;
            }

            if (IsDiagnosticWrite(command))
            {
                // Page 25-26: "If the reader is busy when the diagnostic write command is given
                // to the punch, the command is rejected and punch sense bit zero turned on."
                if (_reader != null && _reader.OperationRunning)
                {
                    _sense = SenseCommandReject;
                    return S370UnitStatus.UnitCheck;
                }

                return S370UnitStatus.None;
            }

            // "For the punch, it indicates that a read-backward, control (other than no-op), or
            // read and stacker-select command has been received" (page 22 bit 0), and any code not
            // defined.
            _sense = SenseCommandReject;
            return S370UnitStatus.UnitCheck;
        }

        /// <inheritdoc/>
        protected override S370UnitStatus ExecuteCommand(byte command, IS370DataPath data, out long nanoseconds)
        {
            ArgumentNullException.ThrowIfNull(data);
            nanoseconds = 0;
            if (command == CommandSense)
            {
                data.TryPutByte(Sense);
                return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
            }

            if (IsBufferRead(command))
            {
                // Page 16 Action: buffer data to the channel, no card fed, channel end and device
                // end together; Sequence item 2: a repeat gives unit check with channel end.
                byte[] buffered = _buffer;
                for (int col = 0; col < buffered.Length; col++)
                {
                    if (!data.TryPutByte(buffered[col]))
                    {
                        break;
                    }
                }

                S370UnitStatus ending = S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                if (_readUnusual)
                {
                    _sense |= SenseUnusualCommandSequence;
                    ending |= S370UnitStatus.UnitCheck;
                }

                return ending;
            }

            if (command == CommandDiagnosticCheckRead)
            {
                S370CardReader2540.SendCheckBytes(data);
                return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
            }

            if (IsDiagnosticWrite(command))
            {
                return DiagnosticWrite(data);
            }

            if (!IsWrite(command))
            {
                throw new InvalidOperationException("2540 punch command X'" + command.ToString("X2") + "' was not accepted by Select.");
            }

            byte[] card = TakeCard(data);
            _buffer = card;

            // Channel end after the transfer; device end after punching (page 13).
            long now = Now;
            long last = LastPunchStart;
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

            // ASSUMPTION: one clutch point per 200 ms card cycle (Figure 7), and the 175 ms minimum
            // counted from the start of the punch cycle.
            BeginPunch(card, command >> 6, start, start + ChannelEndToDeviceEndNanoseconds);
            return S370UnitStatus.ChannelEnd;
        }

        /// <summary>
        /// A card with no punches.
        /// </summary>
        /// <returns>
        /// 80 blank columns.
        /// </returns>
        private static byte[] BlankCard()
        {
            byte[] card = new byte[S370CardDeck.Columns];
            Array.Fill(card, (byte)0x40);
            return card;
        }

        /// <summary>
        /// True for the reads of the punch buffer: read with no feed, and the 1400 compatibility
        /// read (either data mode).
        /// </summary>
        /// <param name="command">
        /// The command code.
        /// </param>
        /// <returns>
        /// True for such a read.
        /// </returns>
        private static bool IsBufferRead(byte command) => (command & 0xDF) == CommandReadNoFeed || (command & 0xDF) == 0xD2;

        /// <summary>
        /// True for the diagnostic write, ss10 0101 (page 25: "Diagnostic Write (10 0101)"; "Bit
        /// positions 0 and 1 of the command byte must be a combination that is valid for a
        /// normal punch-write command", so stacker bits 00, 01 or 10).
        /// </summary>
        /// <param name="command">
        /// The command code.
        /// </param>
        /// <returns>
        /// True for a diagnostic write.
        /// </returns>
        private static bool IsDiagnosticWrite(byte command) => (command & 0x3F) == 0x25 && (command >> 6) != 3;

        /// <summary>
        /// The diagnostic write (GA24-3312-9 page 26): "This command transmits 6 bits per byte,
        /// the same as for a column binary write. The punch translator is bypassed and the data
        /// is stored in the read portion of the read-punch buffer"; "No mechanical motion is
        /// associated with this command, and ending status includes both channel-end and
        /// device-end". A column binary write is 160 bytes, two a column (page 20, Data Mode 2),
        /// and of each byte bits 0 and 1 are ignored (page 21, "For punching in column binary").
        /// A later read sends the buffer through the read translator, the card code of Figure 4
        /// (<see cref="S370CardCode"/>), as for any card.
        /// </summary>
        /// <param name="data">
        /// The data path.
        /// </param>
        /// <returns>
        /// Channel end and device end.
        /// </returns>
        /// <remarks>
        /// CHOSEN: after fewer than 160 bytes the rest of the buffer holds no punches.
        /// </remarks>
        private S370UnitStatus DiagnosticWrite(IS370DataPath data)
        {
            byte[] image = new byte[S370CardDeck.CardImageBytes];
            int n = 0;
            while (n < image.Length && data.TryTakeByte(out byte b))
            {
                image[n++] = (byte)(b & 0x3F);
            }

            _reader?.StoreDiagnosticImage(image);
            return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
        }

        /// <summary>
        /// True for the write commands (types BB and BA, any stacker, either data mode).
        /// </summary>
        /// <param name="command">
        /// The command code.
        /// </param>
        /// <returns>
        /// True for a write.
        /// </returns>
        private static bool IsWrite(byte command)
        {
            // ssC0 0001 (write) and ssC0 1001 (PFR write): bit 3 zero, low bits x001, stacker
            // bits ss 00, 01 or 10.
            return (command & 0x17) == 0x01 && (command >> 6) != 3;
        }
    }
}
