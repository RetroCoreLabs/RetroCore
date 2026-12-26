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
    /// The 3525 models (GA21-9124-5 page 96).
    /// </summary>
    public enum S370CardPunch3525Model
    {
        /// <summary>
        /// 3525 Model P1: 100 cards per minute, 600 ms per card cycle.
        /// </summary>
        P1 = 1,

        /// <summary>
        /// 3525 Model P2: 200 cards per minute, 300 ms per card cycle.
        /// </summary>
        P2 = 2,

        /// <summary>
        /// 3525 Model P3: 300 cards per minute, 200 ms per card cycle.
        /// </summary>
        P3 = 3,
    }

    /// <summary>
    /// The IBM 3525 Card Punch without the card read, two-line print and multiline print features,
    /// punching 80-column cards in data mode 1 (EBCDIC).
    /// </summary>
    /// <remarks>
    /// <para>Source: GA21-9124-5: run-in page 25, commands pages 64-74, sense pages 92-95, rates
    /// page 96.</para>
    /// <para><b>Commands</b>: sense 0000 0100 (four bytes), no-op 0000 0011, write feed select
    /// stacker ssD0 0001 (stacker bits 11 are command reject). Feed, read and print line are valid
    /// only with the read or print features, and a command for an uninstalled feature is command
    /// reject (page 67 note, page 93 sense byte 0 bit 0); so is any other code.</para>
    /// <para><b>Ending</b> (pages 72-73): channel end after the buffer is full; "When the system
    /// accepts channel end, the punch feeds a card"; device end at the end of that card feed
    /// cycle.</para>
    /// <para><b>Data mode 2</b> (card image, pages 8 and 72): up to 160 bytes, two a column; bits 0
    /// and 1 of each byte are ignored, and a short count fills the rest with X'00'. The punched card
    /// is kept as a 160-byte card image (see <see cref="S370CardDeck"/>).</para>
    /// <para>Punch checks and retry never occur for host output.</para>
    /// </remarks>
    public sealed class S370CardPunch3525 : S370CardPunchBase
    {
        private readonly S370CardPunch3525Model _model;
        private readonly byte[] _sense = new byte[4];

        /// <inheritdoc/>
        protected override string SenseForLog() => S370ChannelLog.Bytes(_sense, 0, _sense.Length, _sense.Length);

        /// <summary>
        /// Sense byte 0 bit 0: command reject.
        /// </summary>
        public const byte Sense0CommandReject = 0x80;

        /// <summary>
        /// Sense byte 0 bit 1: intervention required.
        /// </summary>
        public const byte Sense0InterventionRequired = 0x40;

        /// <summary>
        /// Sense byte 1 bit 0: permanent error (with command reject).
        /// </summary>
        public const byte Sense1PermanentError = 0x80;

        /// <summary>
        /// Sense byte 1 bit 3: retry after intervention required complete.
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
        /// Write, feed, select stacker 1 (0000 0001).
        /// </summary>
        public const byte CommandWrite = 0x01;

        /// <summary>
        /// Initializes a new instance of the <see cref="S370CardPunch3525"/> class: not ready,
        /// empty hopper, no host file.
        /// </summary>
        /// <param name="model">
        /// The model (speed).
        /// </param>
        /// <param name="clock">
        /// Reads the machine time in nanoseconds.
        /// </param>
        public S370CardPunch3525(S370CardPunch3525Model model, S370UnitRecordClock clock)
            : base(clock)
        {
            _model = model;
        }

        /// <inheritdoc/>
        public override ushort DeviceType => 0x3525;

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
        public S370CardPunch3525Model Model => _model;

        /// <inheritdoc/>
        /// <remarks>
        /// Page 96: P1 600 ms, P2 300 ms, P3 200 ms per card cycle.
        /// </remarks>
        public override long CardCycleNanoseconds => _model switch
        {
            S370CardPunch3525Model.P1 => 600_000_000,
            S370CardPunch3525Model.P2 => 300_000_000,
            _ => 200_000_000,
        };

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
        protected override S370UnitStatus SelectCommand(byte command)
        {
            if (command == CommandSense)
            {
                return S370UnitStatus.None;
            }

            if (command == CommandNoOp)
            {
                return Ready ? S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd : S370UnitStatus.UnitCheck;
            }

            // ASSUMPTION, as for the 3505: a new command other than sense or no-op resets the
            // sense bytes.
            Array.Clear(_sense);
            if ((command & 0x1F) != 0x01 || (command >> 6) == 3)
            {
                _sense[0] = Sense0CommandReject;
                _sense[1] = Sense1PermanentError;
                return S370UnitStatus.UnitCheck;
            }

            return Ready ? S370UnitStatus.None : S370UnitStatus.UnitCheck;
        }

        /// <inheritdoc/>
        protected override S370UnitStatus ExecuteCommand(byte command, IS370DataPath data, out long nanoseconds)
        {
            ArgumentNullException.ThrowIfNull(data);
            nanoseconds = 0;
            if (command == CommandSense)
            {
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

            if ((command & 0x1F) != 0x01)
            {
                throw new InvalidOperationException("3525 command X'" + command.ToString("X2") + "' was not accepted by Select.");
            }

            // Data mode 2 is bit 2 of the command (D bit of ssD0 0001).
            byte[] card = (command & 0x20) != 0 ? TakeCardImage(data) : TakeCard(data);

            // ASSUMPTION: the feed starts when channel end is accepted (at once here) or at the
            // next card cycle, and device end comes one card cycle after it starts.
            long now = Now;
            long last = LastPunchStart;
            long start = now;
            if (last != long.MinValue && last + CardCycleNanoseconds > now)
            {
                start = last + CardCycleNanoseconds;
            }

            // Stacker bits: 00 stacker 1, 01 and 10 stacker 2 (page 72).
            BeginPunch(card, (command >> 6) == 0 ? 0 : 1, start, start + CardCycleNanoseconds);
            return S370UnitStatus.ChannelEnd;
        }
    }
}
