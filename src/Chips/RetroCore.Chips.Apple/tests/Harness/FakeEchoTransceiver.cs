//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Apple.Tests.Harness
{
    /// <summary>
    /// A trivial, deterministic <see cref="IAdbTransceiverPins"/> test double used ONLY
    /// to validate the cross-validation harness plumbing (recorder, decoder, comparator).
    /// It is NOT a model of the real 342S0440-B — it just shifts one fixed byte out on a
    /// command newaction, using the same CB2-then-CB1-rising / MSB-first convention as
    /// the firmware, so the harness's decode/compare helpers can be exercised against a
    /// known-good waveform.
    /// </summary>
    public sealed class FakeEchoTransceiver : IAdbTransceiverPins
    {
        /// <summary>The newaction value that triggers a shift-out.</summary>
        public const byte CommandValue = 0x01;

        /// <summary>The fixed byte shifted out to the host on a command newaction.</summary>
        public const byte EchoByte = 0xA5;

        /// <inheritdoc/>
        public event PinLevelChanged? Cb1Changed;

        /// <inheritdoc/>
        public event PinLevelChanged? Cb2OutChanged;

        /// <inheritdoc/>
        public event PinLevelChanged? IrqChanged;

        // This fake never drives the ADB line, so AdbLineOutChanged is intentionally
        // never raised — required by the interface but unused here (CS0067).
#pragma warning disable CS0067
        /// <inheritdoc/>
        public event PinLevelChanged? AdbLineOutChanged;
#pragma warning restore CS0067

        /// <inheritdoc/>
        public void WriteNewAction(byte newAction)
        {
            if ((byte)(newAction & 0x03) != CommandValue)
            {
                return;
            }

            // Assert IRQ, shift EchoByte MSB-first (set CB2, then a CB1 low→high clock
            // edge per bit), then drop IRQ. Mirrors the firmware's function_009 ordering.
            IrqChanged?.Invoke(true);
            for (int bit = 7; bit >= 0; bit--)
            {
                bool dataBit = ((EchoByte >> bit) & 1) != 0;
                Cb2OutChanged?.Invoke(dataBit);
                Cb1Changed?.Invoke(false);
                Cb1Changed?.Invoke(true);
            }
            IrqChanged?.Invoke(false);
        }

        /// <inheritdoc/>
        public void WriteCb2(bool level)
        {
            // No-op: this fake never performs a shift-in.
        }

        /// <inheritdoc/>
        public void WriteAdbLineIn(bool level)
        {
            // No-op: this fake never touches the ADB bus.
        }

        /// <inheritdoc/>
        public void Tick()
        {
            // No-op: this fake reacts synchronously to WriteNewAction; nothing is timed.
        }
    }
}
