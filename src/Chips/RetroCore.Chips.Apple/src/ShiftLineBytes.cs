//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Chips.Apple
{
    /// <summary>
    /// The level of a wire has changed.
    /// </summary>
    /// <param name="level">
    /// True when high.
    /// </param>
    public delegate void ShiftLineLevel(bool level);

    /// <summary>
    /// A whole byte has gone over the two wires.
    /// </summary>
    /// <param name="data">
    /// The byte.
    /// </param>
    public delegate void ShiftLineByte(byte data);

    /// <summary>
    /// The byte to send has gone out, and the line is at rest again.
    /// </summary>
    public delegate void ShiftLineByteSent();

    /// <summary>
    /// The time both wires had to rest is over.
    /// </summary>
    public delegate void ShiftLineWaitEnded();

    /// <summary>
    /// How long the parts of one bit last, in microseconds.
    /// </summary>
    /// <param name="Low">
    /// The clock is low.
    /// </param>
    /// <param name="High">
    /// The clock is high.
    /// </param>
    /// <param name="DataBeforeLow">
    /// Sending: the bit is on the data line this long before the clock falls.
    /// </param>
    /// <param name="ReadAfterHigh">
    /// Receiving: the bit is read this long after the clock has risen.
    /// </param>
    public readonly record struct ShiftLineTimes(double Low, double High, double DataBeforeLow, double ReadAfterHigh);

    /// <summary>
    /// The device at the far end of a Macintosh's two-wire serial line: it gives the clock on CB1 and
    /// sends or receives bytes on CB2, highest bit first. The near end is the shift register of the
    /// 6522 VIA in mode 3 or 7.
    /// </summary>
    /// <remarks>
    /// Each bit is one low and one high part of the clock. The sender puts the bit on the line while
    /// or before the clock is low, and the receiver takes it after the clock has risen. At rest both
    /// wires are high.
    /// </remarks>
    public sealed class ShiftLineBytes : IWakeableDevice
    {
        private const int BitsPerByte = 8;

        private readonly ShiftLineTimes _sendTimes;
        private readonly ShiftLineTimes _receiveTimes;
        private readonly double _clocksPerMicrosecond;
        private DeviceWake? _wake;
        private Step _step;
        private bool _isSending;
        private byte _byte;
        private int _bitsLeft;
        private long _clocksLeft;   // until the next step
        private bool _hostData = true;

        /// <summary>
        /// Makes the device.
        /// </summary>
        /// <param name="clockHz">
        /// The rate it is registered with.
        /// </param>
        /// <param name="sendTimes">
        /// The bit times when it sends.
        /// </param>
        /// <param name="receiveTimes">
        /// The bit times when it receives.
        /// </param>
        public ShiftLineBytes(double clockHz, ShiftLineTimes sendTimes, ShiftLineTimes receiveTimes)
        {
            if (clockHz <= 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(clockHz));
            }

            _clocksPerMicrosecond = clockHz / 1_000_000.0;
            _sendTimes = sendTimes;
            _receiveTimes = receiveTimes;
        }

        /// <summary>
        /// The clock wire, CB1 of the VIA, has a new level.
        /// </summary>
        public event ShiftLineLevel? OnClock;

        /// <summary>
        /// The device puts a new level on the data wire, CB2 of the VIA. High is let go.
        /// </summary>
        public event ShiftLineLevel? OnData;

        /// <summary>
        /// A byte has come in.
        /// </summary>
        public event ShiftLineByte? OnReceived;

        /// <summary>
        /// The byte has gone out, and the line is at rest again.
        /// </summary>
        public event ShiftLineByteSent? OnSent;

        /// <summary>
        /// The wait has ended, see <see cref="Wait"/>.
        /// </summary>
        public event ShiftLineWaitEnded? OnWaited;

        /// <summary>
        /// True while nothing is under way.
        /// </summary>
        public bool IsAtRest => _step == Step.Rest;

        /// <summary>
        /// The level the Macintosh gives to the data wire.
        /// </summary>
        /// <param name="level">
        /// The level of CB2 as the VIA drives it, high when it lets go.
        /// </param>
        public void SetHostData(bool level)
        {
            if (level != _hostData)
            {
                _wake?.Invoke();
                _hostData = level;
            }
        }

        /// <summary>
        /// Starts to send a byte.
        /// </summary>
        /// <param name="data">
        /// The byte.
        /// </param>
        public void Send(byte data)
        {
            _wake?.Invoke();
            _isSending = true;
            _byte = data;
            _bitsLeft = BitsPerByte;
            NextBit();
        }

        /// <summary>
        /// Starts to receive a byte.
        /// </summary>
        public void Receive()
        {
            _wake?.Invoke();
            _isSending = false;
            _byte = 0;
            _bitsLeft = BitsPerByte;
            NextBit();
        }

        /// <summary>
        /// Lets time go by with both wires at rest; then <see cref="OnWaited"/> comes.
        /// </summary>
        /// <param name="microseconds">
        /// How long.
        /// </param>
        public void Wait(double microseconds)
        {
            _wake?.Invoke();
            Go(Step.Wait, microseconds);
        }

        /// <summary>
        /// Drops what is under way and lets go of both wires.
        /// </summary>
        public void Reset()
        {
            _wake?.Invoke();
            _step = Step.Rest;
            _hostData = true;
            OnClock?.Invoke(true);
            OnData?.Invoke(true);
        }

        /// <inheritdoc/>
        public void Clock(in SchedulerTick tick)
        {
            if (_step == Step.Rest)
            {
                return;
            }

            _clocksLeft -= tick.Clocks;
            if (_clocksLeft <= 0)
            {
                EndStep();
            }
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
        }

        /// <inheritdoc/>
        public long ClocksUntilWork()
        {
            return _step == Step.Rest ? IWakeableDevice.NoWorkUntilWoken : _clocksLeft - 1;
        }

        private void EndStep()
        {
            switch (_step)
            {
                case Step.Wait:
                    _step = Step.Rest;
                    OnWaited?.Invoke();
                    break;

                case Step.DataIsReady:
                    ClockFalls();
                    break;

                case Step.Low:
                    ClockRises();
                    break;

                case Step.HighBeforeRead:
                    _byte = (byte)((_byte << 1) | (_hostData ? 1 : 0));
                    Go(Step.High, _receiveTimes.High - _receiveTimes.ReadAfterHigh);
                    break;

                case Step.High:
                    _bitsLeft--;
                    if (_bitsLeft != 0)
                    {
                        NextBit();
                    }
                    else
                    {
                        EndByte();
                    }

                    break;
            }
        }

        private void NextBit()
        {
            if (!_isSending)
            {
                ClockFalls();
                return;
            }

            OnData?.Invoke((_byte & 0x80) != 0);
            _byte <<= 1;
            Go(Step.DataIsReady, _sendTimes.DataBeforeLow);
        }

        private void ClockFalls()
        {
            Go(Step.Low, _isSending ? _sendTimes.Low : _receiveTimes.Low);
            OnClock?.Invoke(false);
        }

        private void ClockRises()
        {
            if (_isSending)
            {
                Go(Step.High, _sendTimes.High - _sendTimes.DataBeforeLow);
            }
            else
            {
                Go(Step.HighBeforeRead, _receiveTimes.ReadAfterHigh);
            }

            OnClock?.Invoke(true);
        }

        private void EndByte()
        {
            _step = Step.Rest;
            if (_isSending)
            {
                OnData?.Invoke(true);
                OnSent?.Invoke();
            }
            else
            {
                OnReceived?.Invoke(_byte);
            }
        }

        private void Go(Step step, double microseconds)
        {
            _step = step;
            long clocks = (long)Math.Round(microseconds * _clocksPerMicrosecond);
            _clocksLeft = clocks < 1 ? 1 : clocks;
        }

        private enum Step
        {
            Rest,
            Wait,
            DataIsReady,
            Low,
            HighBeforeRead,
            High,
        }
    }
}
