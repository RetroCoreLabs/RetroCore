//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/pit8253.cpp
//   license:BSD-3-Clause, copyright-holders:Wilbert Pol, Nathan Woods
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

namespace RetroCore.Chips.Intel.PIT
{
    /// <summary>
    /// Raised when a counter's OUT pin changes level.
    /// </summary>
    /// <param name="counterId">Which counter (0, 1 or 2) changed.</param>
    /// <param name="outputState">The new OUT level — true = high, false = low.</param>
    public delegate void CounterOutputChangedHandler(byte counterId, bool outputState);

    /// <summary>
    /// One of the three independent 16-bit down counters inside an Intel 8253/8254 PIT.
    /// Implements all six operating modes, binary/BCD counting, the counter-latch
    /// command, and the GATE input. Per the datasheet each counter has CLK / GATE
    /// inputs and an OUT output; the OUT transitions are surfaced via
    /// <see cref="OutputChanged"/>.
    /// </summary>
    /// <remarks>
    /// Mode logic follows the Intel 8253 datasheet (mode aliasing, count-of-1 handling, the
    /// Mode-3 decrement-by-two square wave, count=0 → maximum count).
    ///
    /// Phase state machine: phase 0 = control word written, awaiting count; phase 1
    /// = count loaded, ready; phase 2+ = active counting / output generation.
    /// </remarks>
    internal class DownCounter
    {
        /// <summary>The counter's index (0, 1 or 2).</summary>
        private readonly byte Id;

        /// <summary>Current read/load order (LSB, MSB, LSB+MSB, latch), from the control word.</summary>
        internal ReadLoad ReadLoadMode;

        /// <summary>In LSB+MSB order: true when the next byte transferred is the LSB.</summary>
        internal bool LatchLSB;

        /// <summary>Current operating mode (0-5), from the control word.</summary>
        internal Mode CounterMode { get; set; }

        /// <summary>Current counting format (binary or BCD), from the control word.</summary>
        internal BCDMode BCDMode;

        /// <summary>Whether the counter is enabled (not used by every mode).</summary>
        internal bool Enabled { get; set; }

        /// <summary>The live 16-bit counter value.</summary>
        internal ushort Counter { get; set; }

        /// <summary>Raised when the OUT pin changes; the parent PIT re-raises it as its own clock-out event.</summary>
        public event CounterOutputChangedHandler? OutputChanged;

        private bool outputState;

        /// <summary>Phase of the per-mode state machine.</summary>
        internal int phase;

        private bool gate;

        /// <summary>
        /// Value reloaded into the counter on wrap / trigger. This is uint (not ushort)
        /// because a written count of 0 means 65536 (0x10000) in binary mode, which
        /// exceeds ushort; the live Counter register wraps but timing math needs the
        /// true value.
        /// </summary>
        internal uint reloadValue;

        private int cycleCounter;
        private bool triggered;

        // Counter-latch command (CLC) snapshot state.
        private ushort latchedValue;
        private int latchedCount;
        private bool readMSB;

        private byte _lastControlWord;

        // Staging latch for an LSB+MSB count write: the LSB lands here (not in the live
        // Counter) until the MSB arrives, so partial writes never corrupt a running count.
        private byte _writeLatch;

        // 8254 Read-Back command: a latched STATUS byte (OUT, NULL-count, RW, mode, BCD).
        // When set, the next read returns this byte BEFORE any latched count.
        private bool _statusLatched;
        private byte _latchedStatus;

        /// <summary>
        /// Create a counter.
        /// </summary>
        /// <param name="id">Counter index (0, 1 or 2).</param>
        public DownCounter(byte id)
        {
            Id = id;
            // GATE powers up HIGH (enabled): IBM PC ties counter GATE pins high.
            gate = true;
        }

        /// <summary>
        /// Read a byte from the counter (LSB / MSB / latched), honouring the read/load order.
        /// </summary>
        /// <param name="peek">
        /// True for a debugger read: the same byte is returned, but the latched status and
        /// count are not used up and the LSB/MSB flip-flop does not move.
        /// </param>
        /// <returns>
        /// The next counter byte to present on the data bus.
        /// </returns>
        internal byte Read(bool peek = false)
        {
            byte retval = 0;

            // 8254 Read-Back: a latched STATUS byte is presented before any latched count.
            if (_statusLatched)
            {
                if (!peek)
                {
                    _statusLatched = false;
                }
                return _latchedStatus;
            }

            // A pending latch snapshot is read out before the live counter.
            if (latchedCount > 0)
            {
                switch (ReadLoadMode)
                {
                    case ReadLoad.Lsb:
                        retval = (byte)latchedValue;
                        if (!peek) latchedCount--;
                        break;

                    case ReadLoad.Msb:
                        retval = (byte)(latchedValue >> 8);
                        if (!peek) latchedCount--;
                        break;

                    case ReadLoad.LsbMsb:
                        retval = readMSB ? (byte)(latchedValue >> 8) : (byte)latchedValue;
                        if (!peek)
                        {
                            readMSB = !readMSB;
                            latchedCount--;
                        }
                        break;

                    case ReadLoad.Latch:
                        retval = DoRead(false);
                        if (!peek) latchedCount--;
                        break;
                }
            }
            else
            {
                switch (ReadLoadMode)
                {
                    case ReadLoad.Latch:
                        retval = DoRead(false);
                        if (!peek) LatchLSB = !LatchLSB;
                        break;
                    case ReadLoad.Lsb:
                        retval = DoRead(false);
                        break;
                    case ReadLoad.Msb:
                        retval = DoRead(true);
                        break;
                    case ReadLoad.LsbMsb:
                        retval = LatchLSB ? DoRead(false) : DoRead(true);
                        if (!peek) LatchLSB = !LatchLSB;
                        break;
                }
            }

            return retval;
        }

        /// <summary>Write a count byte (LSB / MSB) and load the counter when the order is complete.</summary>
        /// <param name="value">The byte written to the counter port.</param>
        internal void Write(byte value)
        {
            switch (ReadLoadMode)
            {
                case ReadLoad.Latch:
                    break;
                case ReadLoad.Lsb:
                    // LSB-only load: the count IS the low byte; the high byte is 0. Do NOT
                    // preserve the high byte of a counter that is mid-count, or a reload
                    // (e.g. the AT refresh timer's `out 0x41,18`) inherits a huge high byte
                    // and never reaches terminal count.
                    LoadCounter(value);
                    break;
                case ReadLoad.Msb:
                    // MSB-only load: the count is the high byte; the low byte is 0.
                    LoadCounter((ushort)(value << 8));
                    break;
                case ReadLoad.LsbMsb:
                    if (LatchLSB)
                    {
                        // Stage the LSB in a side latch — do NOT mutate the running counter
                        // yet. A read (or a Clock) between the two byte writes must still see
                        // the intact live count; writing the LSB straight into Counter (the
                        // old DoLatch path) corrupted the running low byte mid-sequence. The
                        // live counter is loaded only once both bytes have arrived.
                        _writeLatch = value;
                    }
                    else
                    {
                        // MSB completes the pair: load the full (MSB<<8 | staged LSB) count.
                        LoadCounter((ushort)((value << 8) | _writeLatch));
                    }
                    LatchLSB = !LatchLSB;
                    break;
            }
        }

        /// <summary>Side-effect-free read of the counter's low byte for debug tooling.</summary>
        /// <returns>The current counter low byte.</returns>
        public byte ReadDebug() => (byte)Counter;

        /// <summary>Get the full live 16-bit counter value (debug).</summary>
        /// <returns>The current counter value.</returns>
        public ushort GetFullCounterValue() => Counter;

        /// <summary>Get the last control word written to this counter (debug).</summary>
        /// <returns>The last control byte.</returns>
        public byte GetLastControlWord() => _lastControlWord;

        /// <summary>
        /// Snapshot the live count for read-back — the counter-latch command (control word
        /// read/load field 00) and the 8254 Read-Back "latch count" both route here. State
        /// is unchanged; a pending latch is not overwritten (datasheet behaviour).
        /// </summary>
        internal void LatchCount()
        {
            if (latchedCount != 0) return;

            ushort valueToLatch = Counter;
            // Mode 3 reads back with bit 0 forced to 0 (decrement-by-two square wave).
            if (CounterMode == Mode.Mode3)
                valueToLatch = (ushort)(valueToLatch & 0xFFFE);

            latchedValue = valueToLatch;
            switch (ReadLoadMode)
            {
                case ReadLoad.Lsb:
                case ReadLoad.Msb:
                    latchedCount = 1;
                    break;
                case ReadLoad.LsbMsb:
                    latchedCount = 2;
                    readMSB = false;
                    break;
            }
        }

        /// <summary>
        /// 8254 Read-Back "latch status": snapshot the status byte for the next read.
        /// Format: bit7 = OUT level, bit6 = NULL-count (control word written but count not
        /// yet loaded into the counting element), bits5-4 = read/load field, bits3-1 = mode,
        /// bit0 = BCD. A pending status latch is not overwritten.
        /// </summary>
        internal void LatchStatus()
        {
            if (_statusLatched) return;

            _latchedStatus = StatusNow();
            _statusLatched = true;
        }

        /// <summary>
        /// The status byte the read-back command would latch now.
        /// </summary>
        /// <returns>
        /// The byte.
        /// </returns>
        internal byte StatusNow()
        {
            byte status = 0;
            if (outputState) status |= 0x80;        // bit 7 — current OUT level
            if (phase == 0) status |= 0x40;          // bit 6 — NULL count (awaiting count load)
            status |= (byte)ReadLoadMode;            // bits 5-4 — RW field (enum already in position)
            status |= (byte)CounterMode;             // bits 3-1 — mode (enum already in position)
            status |= (byte)BCDMode;                 // bit 0 — BCD flag
            return status;
        }

        /// <summary>
        /// The count held by the latch command.
        /// </summary>
        internal ushort LatchedCount => latchedValue;

        /// <summary>
        /// Bytes of the latched count that have not been read.
        /// </summary>
        internal int LatchedBytesLeft => latchedCount;

        /// <summary>
        /// Level of the GATE input.
        /// </summary>
        internal bool Gate => gate;

        /// <summary>
        /// Apply a control word to this counter: parse mode / read-load / BCD, or
        /// perform the counter-latch command when the read/load field is 00.
        /// </summary>
        /// <param name="value">The control byte (already routed to this counter by the parent PIT).</param>
        internal void WriteControl(byte value)
        {
            _lastControlWord = value;

            byte rwBits = (byte)((value >> 4) & 0x03);

            if (rwBits == 0)
            {
                // Counter-latch command: snapshot the counter WITHOUT changing any state.
                LatchCount();
                return;
            }

            // Normal control-word write — parse the fields.
            ReadLoad rl = (ReadLoad)(value & (byte)ReadLoad.ReadLoadMask);
            byte rawMode = (byte)(value & (byte)Mode.ModeMask);
            Mode mode = NormalizeMode(rawMode);
            BCDMode bcd = (BCDMode)(value & (byte)BCDMode.BCDMask);

            ReadLoadMode = rl;
            CounterMode = mode;
            BCDMode = bcd;

            // Back to "awaiting count"; clear the counter so partial writes don't inherit old bytes.
            phase = 0;
            Counter = 0;

            if (rl == ReadLoad.Lsb || rl == ReadLoad.Msb)
                LatchLSB = true;
            else if (rl == ReadLoad.LsbMsb)
                LatchLSB = true;

            // Writing the control word does not pulse OUT; just set the mode's idle level.
            outputState = CounterMode != Mode.Mode0;
        }

        /// <summary>
        /// Set the GATE input. Detects the rising edge that triggers Mode 1 / Mode 5.
        /// </summary>
        /// <param name="value">The new GATE level.</param>
        public void SetGate(bool value)
        {
            bool risingEdge = !gate && value;
            gate = value;
            if (risingEdge && (CounterMode == Mode.Mode1 || CounterMode == Mode.Mode5))
                triggered = true;
        }

        /// <summary>
        /// Advance the counter by one CLK pulse, running the current mode's state machine.
        /// </summary>
        internal void Clock()
        {
            if (CounterMode == Mode.Mode0)
            {
                // MODE 0: Interrupt on terminal count. OUT starts low, goes high at TC.
                if (phase == 0)
                {
                    // Awaiting count — output level is undefined; don't pulse it.
                }
                else if (phase == 1)
                {
                    // 1-cycle load delay: don't decrement on the load cycle.
                    phase = 2;
                    Counter = (ushort)reloadValue;
                    outputState = false;
                    return;
                }
                else if (phase == 2)
                {
                    if (gate)
                    {
                        Counter--;
                        if (Counter == 0)
                        {
                            SetOutput(true);
                            phase = 3;
                        }
                    }
                }
                else if (phase == 3)
                {
                    SetOutput(true);
                }
            }
            else if (CounterMode == Mode.Mode1)
            {
                // MODE 1: Hardware-retriggerable one-shot. OUT low on trigger, high at TC.
                if (triggered)
                {
                    if (phase == 1)
                    {
                        phase = 2;
                        Counter = (ushort)reloadValue;
                        SetOutput(false);
                    }
                    else if (phase == 2)
                    {
                        Counter--;
                        if (Counter == 0)
                        {
                            SetOutput(true);
                            phase = 3;
                            triggered = false;
                        }
                    }
                }
            }
            else if (CounterMode == Mode.Mode2)
            {
                // MODE 2: Rate generator (divide-by-N). OUT high, one low pulse at count 1.
                // Gate low or awaiting count forces OUT high.
                if (!gate || phase == 0)
                {
                    SetOutput(true);
                    return;
                }

                if (phase == 1)
                {
                    phase = 2;
                    Counter = (ushort)reloadValue;
                    outputState = true;
                }
                else if (phase == 2)
                {
                    if (Counter == 1)
                    {
                        SetOutput(false);
                        phase = 3;
                    }
                    else
                    {
                        Counter--;
                    }
                }
                else if (phase == 3)
                {
                    Counter = (ushort)reloadValue;
                    SetOutput(true);
                    phase = 2;
                }
            }
            else if (CounterMode == Mode.Mode3)
            {
                // MODE 3: Square-wave generator. Counter decrements by 2; phase length
                // is cycle-counted: high = (N+1)/2 cycles, low = N/2 cycles.
                if (!gate || phase == 0)
                    return;

                if (phase == 1)
                {
                    Counter = (ushort)reloadValue;
                    cycleCounter = 0;
                    phase = 2;
                    return;
                }

                cycleCounter++;
                Counter -= 2; // ushort wraps naturally (0x0000 - 2 = 0xFFFE)

                if (phase == 2)
                {
                    int highPhaseCycles = (int)((reloadValue + 1) / 2);
                    if (cycleCounter >= highPhaseCycles)
                    {
                        SetOutput(false);
                        Counter = (ushort)reloadValue;
                        cycleCounter = 0;
                        phase = 3;
                    }
                }
                else if (phase == 3)
                {
                    int lowPhaseCycles = (int)(reloadValue / 2);
                    if (cycleCounter >= lowPhaseCycles)
                    {
                        SetOutput(true);
                        Counter = (ushort)reloadValue;
                        cycleCounter = 0;
                        phase = 2;
                    }
                }
            }
            else if (CounterMode == Mode.Mode4)
            {
                // MODE 4: Software-triggered strobe. One low pulse at TC. GATE is level-sensitive.
                if (!gate && phase > 0)
                    return;

                if (phase == 0)
                {
                    SetOutput(true);
                }
                else if (phase == 1)
                {
                    Counter = (ushort)reloadValue;
                    SetOutput(true);
                    phase = 2;
                }
                else if (phase == 2)
                {
                    Counter--;
                    if (Counter == 0)
                    {
                        SetOutput(false);
                        phase = 3;
                    }
                }
                else if (phase == 3)
                {
                    SetOutput(true);
                    phase = 0;
                }
            }
            else if (CounterMode == Mode.Mode5)
            {
                // MODE 5: Hardware-triggered strobe. One low pulse at TC after a gate trigger.
                if (triggered)
                {
                    if (phase == 1)
                    {
                        Counter = (ushort)reloadValue;
                        SetOutput(true);
                        phase = 2;
                    }
                    else if (phase == 2)
                    {
                        Counter--;
                        if (Counter == 0)
                        {
                            SetOutput(false);
                            phase = 3;
                        }
                    }
                    else if (phase == 3)
                    {
                        SetOutput(true);
                        phase = 0;
                        triggered = false;
                    }
                }
            }
        }

        /// <summary>
        /// How many of the next CLK pulses would only count: no OUT change, no phase change,
        /// nothing but the count (and the Mode 3 half-period count) moving.
        /// </summary>
        /// <remarks>
        /// It follows <see cref="Clock"/> branch by branch. A pulse that changes OUT or the
        /// phase is work and the answer stops before it. A branch that changes nothing at all
        /// (no count loaded, GATE low where it stops counting, a one-shot not triggered, OUT
        /// already at the level the branch sets) answers <see cref="long.MaxValue"/>: only a
        /// write, a GATE change or a read can change that, and each wakes the chip first.
        /// </remarks>
        /// <returns>
        /// The number of pulses <see cref="Skip"/> may take at once; 0 when the next pulse
        /// is work.
        /// </returns>
        internal long IdlePulses()
        {
            const long Forever = long.MaxValue;
            if (CounterMode == Mode.Mode0)
            {
                if (phase == 2) return gate ? (ushort)(Counter - 1) : Forever;
                if (phase == 3) return outputState ? Forever : 0;
                return phase == 0 ? Forever : 0;
            }
            if (CounterMode == Mode.Mode1)
            {
                if (!triggered) return Forever;
                if (phase == 2) return (ushort)(Counter - 1);
                return phase == 1 ? 0 : Forever;
            }
            if (CounterMode == Mode.Mode2)
            {
                if (!gate || phase == 0) return outputState ? Forever : 0;
                return phase == 2 ? (ushort)(Counter - 1) : 0;
            }
            if (CounterMode == Mode.Mode3)
            {
                if (!gate || phase == 0) return Forever;
                if (phase == 1) return 0;
                // The pulse that brings cycleCounter to the half-period length flips OUT.
                long half = phase == 2 ? (reloadValue + 1) / 2 : reloadValue / 2;
                long left = half - cycleCounter - 1;
                return left > 0 ? left : 0;
            }
            if (CounterMode == Mode.Mode4)
            {
                if (!gate && phase > 0) return Forever;
                if (phase == 0) return outputState ? Forever : 0;
                return phase == 2 ? (ushort)(Counter - 1) : 0;
            }
            if (CounterMode == Mode.Mode5)
            {
                if (!triggered) return Forever;
                if (phase == 2) return (ushort)(Counter - 1);
                return phase == 0 ? Forever : 0;
            }
            return 0;
        }

        /// <summary>
        /// Take <paramref name="pulses"/> CLK pulses at once, where each of them is one that
        /// only counts (no more than <see cref="IdlePulses"/> says).
        /// </summary>
        /// <remarks>
        /// The result is the state <see cref="Clock"/> called that many times would leave:
        /// the count goes down by one per pulse, or by two in Mode 3, whose half-period count
        /// goes up by one per pulse. In a branch where nothing moves, nothing changes.
        /// </remarks>
        /// <param name="pulses">
        /// The number of pulses, at most <see cref="IdlePulses"/>.
        /// </param>
        internal void Skip(long pulses)
        {
            if (CounterMode == Mode.Mode3)
            {
                if (gate && (phase == 2 || phase == 3))
                {
                    cycleCounter += (int)pulses;
                    Counter = (ushort)(Counter - 2 * pulses);
                }
                return;
            }
            if (phase != 2)
            {
                return;   // a branch where a pulse that only counts changes nothing
            }
            bool counts = CounterMode == Mode.Mode1 || CounterMode == Mode.Mode5 ? triggered : gate;
            if (counts)
            {
                Counter = (ushort)(Counter - pulses);
            }
        }

        // ── Private helpers ──────────────────────────────────────────────────────

        /// <summary>Decrement a 4-digit BCD value, wrapping 0000 → 9999.</summary>
        private ushort DecrementBCD(ushort value)
        {
            int units = value & 0xF;
            int tens = (value >> 4) & 0xF;
            int hundreds = (value >> 8) & 0xF;
            int thousands = (value >> 12) & 0xF;

            if (units > 0)
            {
                units--;
            }
            else
            {
                units = 9;
                if (tens > 0)
                {
                    tens--;
                }
                else
                {
                    tens = 9;
                    if (hundreds > 0)
                    {
                        hundreds--;
                    }
                    else
                    {
                        hundreds = 9;
                        thousands = thousands > 0 ? thousands - 1 : 9;
                    }
                }
            }
            return (ushort)((thousands << 12) | (hundreds << 8) | (tens << 4) | units);
        }

        /// <summary>Adjust a written count: 0 means maximum (65536 binary / 10000 BCD).</summary>
        private uint AdjustCount(ushort value)
        {
            if (value == 0)
                return BCDMode == BCDMode.BinaryCodedDecimalCounter ? 0x9999u : 0x10000u;
            return value;
        }

        /// <summary>Decrement the counter respecting binary vs BCD format.</summary>
        private ushort DecrementCounter(ushort value)
        {
            if (BCDMode == BCDMode.BinaryCodedDecimalCounter)
                return DecrementBCD(value);
            return (ushort)(value - 1);
        }

        /// <summary>Read the LSB or MSB of the counter, masking bit 0 in Mode 3 (decrement-by-two).</summary>
        private byte DoRead(bool isMSB)
        {
            ushort readValue = Counter;
            if (CounterMode == Mode.Mode3)
                readValue = (ushort)(readValue & 0xFFFE);
            return isMSB ? (byte)(readValue >> 8) : (byte)readValue;
        }

        /// <summary>Latch a written byte into the LSB or MSB of the counter.</summary>
        private void DoLatch(byte value, bool isMSB)
        {
            if (isMSB)
                Counter = (ushort)((Counter & 0x00FF) | (value << 8));
            else
                Counter = (ushort)((Counter & 0xFF00) | value);
        }

        /// <summary>
        /// Normalise the mode field, collapsing the Mode 2 / Mode 3 dual encodings
        /// (110→010, 111→011) per the datasheet.
        /// </summary>
        private Mode NormalizeMode(byte rawMode)
        {
            if ((rawMode & 0x04) != 0)
                rawMode = (byte)(rawMode & 0x06);
            return (Mode)rawMode;
        }

        /// <summary>Load a new count and enter phase 1. Handles the illegal count-of-1 in modes 2/3.</summary>
        private void LoadCounter(ushort value)
        {
            if (value == 1)
            {
                if (CounterMode == Mode.Mode2)
                    value = 2;
                else if (CounterMode == Mode.Mode3)
                    value = 0;
            }

            reloadValue = AdjustCount(value);
            Counter = (ushort)reloadValue;
            phase = 1;
        }

        /// <summary>Set OUT and raise <see cref="OutputChanged"/> only on a real transition.</summary>
        private void SetOutput(bool newState)
        {
            if (outputState != newState)
            {
                outputState = newState;
                OutputChanged?.Invoke(Id, newState);
            }
        }
    }
}
