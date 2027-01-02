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

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Intel.PIT
{
    /// <summary>
    /// Raised when one of the PIT counters' OUT pins changes level.
    /// </summary>
    /// <param name="counterId">Which counter (0, 1 or 2) changed.</param>
    /// <param name="state">The new OUT level — true = high, false = low.</param>
    public delegate void PitClockOutHandler(byte counterId, bool state);

    /// <summary>
    /// Intel 8253 / 8254 Programmable Interval Timer — three independent 16-bit down counters.
    /// </summary>
    /// <remarks>
    /// Each counter runs one of six modes in binary or BCD and drives an OUT pin
    /// surfaced through <see cref="OnClockOut"/>. The machine wires those outputs to
    /// their destinations: on the IBM PC counter 0 → IRQ0 (system timer), counter 1
    /// → DRAM-refresh DMA request, counter 2 → the PC speaker. GATE inputs are set
    /// via <see cref="SetGate"/>.
    ///
    /// <para>The counters advance one CLK pulse per <see cref="Clock(in SchedulerTick)"/>,
    /// so register the chip with the scheduler at the PIT input clock (1.193182 MHz
    /// on the PC/XT).</para>
    /// </remarks>
    [Chip(1_193_182,
        Name = "Intel 8253 PIT",
        Description = "Programmable Interval Timer — three 16-bit counters, six modes, binary/BCD",
        Manufacturer = "Intel",
        PartNumber = "8253",
        Year = 1977)]
    [ChipRegisterMap(typeof(I8253Register))]
    [ChipIndirectRegisterMap(typeof(I8253InternalRegister), RegionName = "Internal registers", RegisterWidthBytes = 2)]
    public class I8253 : ChipBase, IIODevice, IWakeableDevice, IIndirectRegisterFile
    {
        private readonly uint _startPort;
        private readonly uint _endPort;
        private readonly bool _is8254;
        private readonly DownCounter[] _counters;

        // The scheduler's call that wakes this chip (null when it is clocked by hand). The
        // chip sleeps over pulses that only count, so anything that reads or changes a
        // counter calls it first to bring the counts up to this moment.
        private DeviceWake? _wake;

        /// <summary>Raised when any counter's OUT pin changes. The machine routes each counter to its destination (IRQ / DMA / speaker).</summary>
        public event PitClockOutHandler? OnClockOut;

        /// <summary>
        /// Construct an 8253/8254 PIT.
        /// </summary>
        /// <param name="startPort">Base I/O port (0x40 on the IBM PC).</param>
        /// <param name="length">Number of ports claimed (4 — counters 0-2 + control word).</param>
        /// <param name="name">Diagnostic name for logging / UI.</param>
        /// <param name="is8254">True to identify as the later 8254 part (read-back command); behaviourally identical here.</param>
        public I8253(uint startPort, uint length, string name, bool is8254 = false)
        {
            _startPort = startPort;
            _endPort = startPort + length - 1;
            _is8254 = is8254;
            Name = name;

            _counters = new DownCounter[3];
            for (byte i = 0; i < _counters.Length; i++)
            {
                _counters[i] = new DownCounter(i);
                _counters[i].OutputChanged += CounterOutputChanged;
            }
        }

        /// <summary>True when this part identifies as an 8254 (vs the original 8253).</summary>
        public bool Is8254 => _is8254;

        /// <inheritdoc/>
        public uint StartPort => _startPort;

        /// <inheritdoc/>
        public uint EndPort => _endPort;

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port >= _startPort && port <= _endPort;

        /// <inheritdoc/>
        /// <remarks>Counter reads advance the LSB/MSB read flip-flop and consume latched snapshots, so they have side effects; the control word is write-only.</remarks>
        public byte ReadPort(uint port)
        {
            _wake?.Invoke();   // the count moves with time: bring it up to now
            I8253Register r = (I8253Register)(port - _startPort);
            return r switch
            {
                I8253Register.Counter0 => _counters[0].Read(),
                I8253Register.Counter1 => _counters[1].Read(),
                I8253Register.Counter2 => _counters[2].Read(),
                _ => 0x00,
            };
        }

        /// <inheritdoc/>
        /// <remarks>Side-effect-free debug read — returns the byte <see cref="ReadPort"/> would return (latched status, latched count or live count, in the programmed LSB/MSB order) without moving the read flip-flop or using up a latch.</remarks>
        public override byte PeekPort(uint port)
        {
            _wake?.Invoke();   // the count moves with time: bring it up to now
            I8253Register r = (I8253Register)(port - _startPort);
            return r switch
            {
                I8253Register.Counter0 => _counters[0].Read(peek: true),
                I8253Register.Counter1 => _counters[1].Read(peek: true),
                I8253Register.Counter2 => _counters[2].Read(peek: true),
                _ => 0x00,
            };
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister16(channel, registerIndex);

        /// <inheritdoc/>
        /// <remarks>
        /// A counter that sleeps is not woken: it shows the count of the last time it ran.
        /// </remarks>
        public ushort PeekIndirectRegister16(int channel, int registerIndex)
        {
            int number = registerIndex >> 4;
            if (number < 0 || number >= _counters.Length) return 0;
            DownCounter counter = _counters[number];
            switch ((I8253InternalRegister)(registerIndex & 0x0F))
            {
                case I8253InternalRegister.Counter0Count: return counter.Counter;
                case I8253InternalRegister.Counter0Reload: return (ushort)counter.reloadValue;
                case I8253InternalRegister.Counter0LatchedCount: return counter.LatchedCount;
                case I8253InternalRegister.Counter0LatchedBytes: return (ushort)counter.LatchedBytesLeft;
                case I8253InternalRegister.Counter0ControlWord: return counter.GetLastControlWord();
                case I8253InternalRegister.Counter0Status: return counter.StatusNow();
                case I8253InternalRegister.Counter0Gate: return counter.Gate ? (ushort)1 : (ushort)0;
                default: return 0;
            }
        }

        /// <summary>Debug: the live 16-bit value of a counter (0-2), for diagnostics/tests.</summary>
        /// <param name="counter">Counter index 0-2.</param>
        /// <returns>The counter's current value, or 0 for an out-of-range index.</returns>
        public ushort GetCounterValue(int counter)
        {
            _wake?.Invoke();   // the count moves with time: bring it up to now
            return counter >= 0 && counter < 3 ? _counters[counter].GetFullCounterValue() : (ushort)0;
        }

        /// <summary>Debug: the operating mode (0-5) currently programmed into a counter, for diagnostics/tests.</summary>
        /// <param name="counter">Counter index 0-2.</param>
        /// <returns>The counter's <see cref="Mode"/>, or <see cref="Mode.Mode0"/> for an out-of-range index.</returns>
        public Mode GetCounterMode(int counter) =>
            counter >= 0 && counter < 3 ? _counters[counter].CounterMode : Mode.Mode0;

        /// <summary>
        /// Debug: the human mode NUMBER (0-5) currently programmed into a counter. Prefer this over
        /// casting <see cref="GetCounterMode"/> to an integer: the <see cref="Mode"/> enum stores its
        /// values pre-shifted into the control-word bit field (bits 1-3), so <c>(int)Mode.Mode2 == 4</c>
        /// — casting the enum to int prints a misleading "4" for a mode-2 counter. This shifts back.
        /// </summary>
        /// <param name="counter">Counter index 0-2.</param>
        /// <returns>The mode number 0-5, or 0 for an out-of-range index.</returns>
        public int GetCounterModeNumber(int counter) =>
            counter >= 0 && counter < 3 ? ((byte)_counters[counter].CounterMode >> 1) : 0;

        /// <summary>
        /// Debug: the reload (initial-count) value last written to a counter, for diagnostics/tests.
        /// A written count of 0 reads back as 65536 (0x10000) in binary mode — the full period — which
        /// is why this returns <see cref="uint"/> rather than <see cref="ushort"/>.
        /// </summary>
        /// <param name="counter">Counter index 0-2.</param>
        /// <returns>The counter's reload value, or 0 for an out-of-range index.</returns>
        public uint GetCounterReload(int counter) =>
            counter >= 0 && counter < 3 ? _counters[counter].reloadValue : 0u;

        /// <inheritdoc/>
        public void WritePort(uint port, byte value)
        {
            _wake?.Invoke();   // a write can load a count, latch one or change a mode
            I8253Register r = (I8253Register)(port - _startPort);
            switch (r)
            {
                case I8253Register.Counter0:
                    _counters[0].Write(value);
                    break;
                case I8253Register.Counter1:
                    _counters[1].Write(value);
                    break;
                case I8253Register.Counter2:
                    _counters[2].Write(value);
                    break;
                case I8253Register.ControlWord:
                    WriteControlWord(value);
                    break;
            }
        }

        /// <summary>
        /// Set the GATE input for a counter. GATE enables / triggers counting in a mode-dependent way.
        /// </summary>
        /// <param name="counterIndex">Counter index (0-2).</param>
        /// <param name="value">GATE level — true = high (enabled), false = low.</param>
        public void SetGate(byte counterIndex, bool value)
        {
            _wake?.Invoke();   // GATE starts, stops or triggers counting
            if (counterIndex < _counters.Length)
                _counters[counterIndex].SetGate(value);
        }

        /// <summary>
        /// Advance every counter by the CLK pulses this call stands for. Register the chip with
        /// the scheduler at the PIT input clock.
        /// </summary>
        /// <remarks>
        /// A call stands for <see cref="SchedulerTick.Clocks"/> pulses: 1 when the chip is awake,
        /// more after it slept (<see cref="ClocksUntilWork"/>). Each counter takes the pulses
        /// that only count in one step (<see cref="DownCounter.Skip"/>) and runs the others one
        /// at a time, so the counts, the OUT changes and their order are those of a chip clocked
        /// on every pulse.
        /// </remarks>
        /// <param name="tick">
        /// Scheduler timing context; its clock count is the number of pulses.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            long pulses = tick.Clocks;
            if (pulses <= 1)
            {
                // One pulse. A default tick (clock count 0, as a test clocking by hand passes)
                // has always meant one pulse too.
                for (byte i = 0; i < _counters.Length; i++)
                    _counters[i].Clock();
                return;
            }
            // The scheduler slept the chip only over pulses where every counter just counts,
            // so at most the last pulse is work; each counter is still run as it would be
            // pulse by pulse.
            for (byte i = 0; i < _counters.Length; i++)
            {
                DownCounter c = _counters[i];
                long left = pulses;
                while (left > 0)
                {
                    long idle = c.IdlePulses();
                    if (idle == 0)
                    {
                        c.Clock();
                        left--;
                    }
                    else
                    {
                        long step = idle < left ? idle : left;
                        c.Skip(step);
                        left -= step;
                    }
                }
            }
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <summary>
        /// How many of the next CLK pulses only count, on every counter.
        /// </summary>
        /// <remarks>
        /// The smallest answer of the three counters (<see cref="DownCounter.IdlePulses"/>):
        /// the chip is clocked again on the first pulse where a counter changes OUT or moves to
        /// its next phase, so every OUT change (the timer interrupt, the speaker tone) happens
        /// on the pulse it would happen on when clocked every time. Reads, writes and GATE
        /// changes wake the chip first.
        /// </remarks>
        /// <returns>
        /// 0 when the next pulse is work, the number of pulses to skip, or
        /// <see cref="IWakeableDevice.NoWorkUntilWoken"/> when no counter will do anything
        /// until the CPU or GATE changes it.
        /// </returns>
        public long ClocksUntilWork()
        {
            long min = IWakeableDevice.NoWorkUntilWoken;
            for (int i = 0; i < _counters.Length; i++)
            {
                long idle = _counters[i].IdlePulses();
                if (idle < min) min = idle;
            }
            return min;
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _wake?.Invoke();
            for (int i = 0; i < _counters.Length; i++)
                _counters[i].Counter = 0;
        }

        private void WriteControlWord(byte value)
        {
            SelectCounter sc = (SelectCounter)(value >> 6);
            switch (sc)
            {
                case SelectCounter.SelectCounter0:
                case SelectCounter.SelectCounter1:
                case SelectCounter.SelectCounter2:
                    _counters[(byte)sc].WriteControl(value);
                    break;
                case SelectCounter.Illegal:
                    // Counter-select 11 is the 8254 READ-BACK command (illegal on the 8253).
                    // bit5=0 latches the COUNT, bit4=0 latches the STATUS, of every counter
                    // whose select bit is set (bit1=ctr0, bit2=ctr1, bit3=ctr2). On a read the
                    // status byte is returned before the count. (The AT BIOS uses it to verify
                    // counter 0's OUT/mode.)
                    if (_is8254)
                    {
                        bool latchCount = (value & 0x20) == 0;
                        bool latchStatus = (value & 0x10) == 0;
                        for (int i = 0; i < _counters.Length; i++)
                        {
                            if ((value & (1 << (i + 1))) == 0) continue;
                            if (latchStatus) _counters[i].LatchStatus();
                            if (latchCount) _counters[i].LatchCount();
                        }
                    }
                    break;
            }
        }

        private void CounterOutputChanged(byte counterId, bool outputState)
        {
            OnClockOut?.Invoke(counterId, outputState);
        }
    }
}
