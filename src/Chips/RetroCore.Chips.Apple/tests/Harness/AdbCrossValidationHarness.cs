//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Apple.Tests.Harness
{
    /// <summary>
    /// Drives an <see cref="IAdbTransceiverPins"/> through a scripted input sequence and
    /// records its output pins into a <see cref="PinTrace"/>. The point is to feed the
    /// IDENTICAL scenario to two transceiver implementations — for example a future
    /// hand-written HLE and the LLE PIC1654S core running the real <c>342s0440-b.bin</c>
    /// firmware — and then compare their traces with
    /// <see cref="PinTrace.FirstLogicalDivergence"/>. An HLE is "correct" only when its
    /// trace matches the firmware's, event for event.
    /// </summary>
    /// <remarks>
    /// This class is pure scaffolding: it contains NO model of the transceiver protocol.
    /// All it does is forward scripted inputs and timestamp recorded outputs, so it
    /// cannot bias the comparison toward either implementation.
    /// </remarks>
    public sealed class AdbCrossValidationHarness
    {
        private readonly IAdbTransceiverPins _dut;
        private readonly PinTrace _trace = new PinTrace();
        private long _tick;

        /// <summary>
        /// Attach the harness to a device-under-test and subscribe to its output pins.
        /// </summary>
        /// <param name="deviceUnderTest">The transceiver to drive and record.</param>
        public AdbCrossValidationHarness(IAdbTransceiverPins deviceUnderTest)
        {
            _dut = deviceUnderTest;
            _dut.Cb1Changed += OnCb1Changed;
            _dut.Cb2OutChanged += OnCb2OutChanged;
            _dut.IrqChanged += OnIrqChanged;
            _dut.AdbLineOutChanged += OnAdbLineOutChanged;
        }

        /// <summary>The recorded output trace.</summary>
        public PinTrace Trace => _trace;

        /// <summary>The current harness tick (number of <see cref="TickFor"/> steps so far).</summary>
        public long CurrentTick => _tick;

        /// <summary>
        /// Script a host newaction write (VIA1 PB4/PB5).
        /// </summary>
        /// <param name="newAction">The 2-bit newaction value.</param>
        public void WriteNewAction(byte newAction)
        {
            _dut.WriteNewAction(newAction);
        }

        /// <summary>
        /// Script the host driving the CB2 shift-data line (for a host → modem shift-in).
        /// </summary>
        /// <param name="level">The CB2 line level.</param>
        public void WriteCb2(bool level)
        {
            _dut.WriteCb2(level);
        }

        /// <summary>
        /// Script the ADB data line level into the modem (RA3).
        /// </summary>
        /// <param name="level">The ADB line level.</param>
        public void WriteAdbLineIn(bool level)
        {
            _dut.WriteAdbLineIn(level);
        }

        /// <summary>
        /// Advance the device-under-test by <paramref name="count"/> ticks, recording any
        /// output-pin changes that occur, each stamped with the current harness tick.
        /// </summary>
        /// <param name="count">The number of device ticks to run.</param>
        public void TickFor(int count)
        {
            for (int i = 0; i < count; i++)
            {
                _dut.Tick();
                _tick++;
            }
        }

        private void OnCb1Changed(bool level)
        {
            _trace.Record(_tick, TransceiverPin.Cb1, level);
        }

        private void OnCb2OutChanged(bool level)
        {
            _trace.Record(_tick, TransceiverPin.Cb2Out, level);
        }

        private void OnIrqChanged(bool level)
        {
            _trace.Record(_tick, TransceiverPin.Irq, level);
        }

        private void OnAdbLineOutChanged(bool level)
        {
            _trace.Record(_tick, TransceiverPin.AdbOut, level);
        }
    }
}
