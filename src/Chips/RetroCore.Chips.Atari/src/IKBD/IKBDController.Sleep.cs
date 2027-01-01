//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Chips.Atari.IKBD
{
    // The time in the keyboard, and the line. Everything happens at a moment that is known beforehand: a byte has gone
    // over the line, a scan finds a change, a sample is due. Between those moments the keyboard sleeps.
    public sealed partial class IKBDController : IWakeableDevice
    {
        /// <summary>
        /// The ticks one byte takes on the line.
        /// </summary>
        /// <remarks>
        /// The crystal is 4 MHz (Drawing C100264), so E is 1 MHz and the serial port sends at E / 128 = 7812.5 baud
        /// (Hitachi page 153, table 2-6-1). A start bit, eight data bits and a stop bit take 1.28 ms.
        /// </remarks>
        internal const int TicksPerByte = 640;

        // The machine clocks this chip at 500 kHz. That is finer than anything the protocol asks for, and a byte on the
        // line is a whole number of these ticks.
        private const int TicksPerSecond = 500_000;
        private const int TenthTicks = TicksPerSecond / 10;
        private const int HundredthTicks = TicksPerSecond / 100;

        private const int ScanTicks = HundredthTicks;
        private const int SelfTestTicks = TenthTicks;    // 100 ms, chosen: "within 300 mS" (Protocol page 6)

        // "8 samples ... in the time it takes for the previous byte to be sent to the host" (Protocol page 13).
        private const int FireSampleTicks = TicksPerByte / 8;

        private const long Never = long.MaxValue;
        private const int LongestReport = 8;
        private const int QueueSize = 4096;

        // Reports waiting for the line, each with its length in front of it.
        private readonly byte[] _queue = new byte[QueueSize];
        private int _queueRead;
        private int _queueUsed;

        private readonly byte[] _report = new byte[LongestReport];
        private int _reportLength;

        // The report on the line.
        private readonly byte[] _sending = new byte[LongestReport];
        private int _sendingLength;
        private int _sendingIndex;
        private long _byteArrivesAt;
        private long _lineFreeAt;

        private DeviceWake? _wake;
        private long _now;

        // The two monitoring modes.
        private int _sampleTicks;
        private long _sampleAt = Never;
        private int _fireSamples;
        private int _fireSampleCount;

        private bool LineIsBusy => _sendingLength != 0 || _queueUsed != 0;

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
        }

        /// <inheritdoc/>
        public long ClocksUntilWork()
        {
            if (!IsEnabled) return 0;    // it can be enabled again without a wake
            long next = NextEvent();
            return next == Never ? IWakeableDevice.NoWorkUntilWoken : next - _now - 1;
        }

        /// <summary>
        /// Moves the keyboard on by 2 microseconds.
        /// </summary>
        public override void Tick() => Run(1);

        /// <inheritdoc/>
        public override void Clock(in SchedulerTick tick) => Run(tick.Clocks);

        private void Run(long ticks)
        {
            if (!IsEnabled) return;
            long end = _now + ticks;
            for (long next = NextEvent(); next <= end; next = NextEvent())
            {
                _now = next;
                HandleEvents();
            }

            _now = end;
        }

        /// <summary>
        /// The next tick at which something happens, always later than now.
        /// </summary>
        private long NextEvent()
        {
            long next = Never;
            if (_sendingLength != 0) next = _byteArrivesAt;
            else if (_queueUsed != 0 && !_paused) next = Math.Max(_now + 1, _lineFreeAt);

            if (Monitoring) return _paused ? next : Math.Min(next, _sampleAt);

            long scan = SomethingChanged() ? ((_now / ScanTicks) + 1) * ScanTicks : NextStickRepeat();
            return Math.Min(next, scan);
        }

        private void HandleEvents()
        {
            if (_sendingLength != 0 && _now == _byteArrivesAt) ByteArrives();

            if (Monitoring)
            {
                if (!_paused && _now == _sampleAt) TakeSample();
            }
            else if (_now % ScanTicks == 0)
            {
                ReportButtons();
                ReportMotion();
                ReportJoysticks();
            }

            if (_sendingLength == 0 && _queueUsed != 0 && !_paused && _now >= _lineFreeAt) StartReport();
        }

        private void ByteArrives()
        {
            byte data = _sending[_sendingIndex++];
            _byteArrivesAt += TicksPerByte;
            if (_sendingIndex == _sendingLength) _sendingLength = 0;
            OnSendByte?.Invoke(data);
        }

        /// <summary>
        /// Puts the oldest waiting report on the line. A pause is looked at only here, because "the output is stopped
        /// only at the end of the current event" (Protocol page 11).
        /// </summary>
        private void StartReport()
        {
            int length = TakeFromQueue();
            for (int i = 0; i < length; i++) _sending[i] = TakeFromQueue();
            _sendingLength = length;
            _sendingIndex = 0;
            _byteArrivesAt = _now + TicksPerByte;
        }

        private byte TakeFromQueue()
        {
            byte value = _queue[_queueRead];
            _queueRead = (_queueRead + 1) % QueueSize;
            _queueUsed--;
            return value;
        }

        private void ClearLine()
        {
            _queueRead = 0;
            _queueUsed = 0;
            _sendingLength = 0;
            _lineFreeAt = 0;
        }

        private void StartSampling()
        {
            _fireSamples = 0;
            _fireSampleCount = 0;
            if (_joystickMode == FireMonitoring) _sampleTicks = FireSampleTicks;
            _sampleAt = _now + _sampleTicks;
        }

        private void TakeSample()
        {
            _sampleAt = _now + _sampleTicks;
            byte stick1 = JoystickState(1);
            if (_joystickMode == JoystickMonitoring)
            {
                byte stick0 = JoystickState(0);
                Send((byte)(((stick0 & Fire) != 0 ? 2 : 0) | ((stick1 & Fire) != 0 ? 1 : 0)),
                    (byte)(((stick0 & Directions) << 4) | (stick1 & Directions)));
                return;
            }

            _fireSamples = (_fireSamples << 1) | ((stick1 & Fire) != 0 ? 1 : 0);
            if (++_fireSampleCount < 8) return;
            Send((byte)_fireSamples);
            _fireSamples = 0;
            _fireSampleCount = 0;
        }

        private void Send(byte first)
        {
            BeginReport(first);
            EndReport();
        }

        private void Send(byte first, byte second)
        {
            BeginReport(first, second);
            EndReport();
        }

        private void Send(byte first, byte second, byte third)
        {
            BeginReport(first, second);
            AddToReport(third);
            EndReport();
        }

        private void SendStatus(byte command, params ReadOnlySpan<byte> parameters)
        {
            BeginReport(0xF6, command);
            for (int i = 0; i < parameters.Length; i++) AddToReport(parameters[i]);
            while (_reportLength < LongestReport) AddToReport(0);
            EndReport();
        }

        private void BeginReport(byte first)
        {
            _reportLength = 0;
            AddToReport(first);
        }

        private void BeginReport(byte first, byte second)
        {
            BeginReport(first);
            AddToReport(second);
        }

        private void AddToReport(byte value) => _report[_reportLength++] = value;

        private void EndReport()
        {
            if (_queueUsed + 1 + _reportLength > QueueSize) return;
            PutInQueue((byte)_reportLength);
            for (int i = 0; i < _reportLength; i++) PutInQueue(_report[i]);
        }

        private void PutInQueue(byte value)
        {
            _queue[(_queueRead + _queueUsed) % QueueSize] = value;
            _queueUsed++;
        }
    }
}
