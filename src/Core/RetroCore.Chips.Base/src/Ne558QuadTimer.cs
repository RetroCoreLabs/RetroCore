//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Source: Philips Semiconductors, "NE558 Quad timer", product specification, 31 August 1994:
//  - the trigger works "only on the falling edge" and the output is "independent of trigger
//    conditions": a trigger sets a section's timer, and a trigger while it runs changes nothing;
//  - the output goes high at the trigger and falls when the capacitor reaches its threshold,
//    after t = RC (the sheet's timing equation);
//  - RESET above 2.4 V enables the trigger.
// The machines that use the chip say how their sections are wired (series resistor, capacitor,
// the factor their own manual gives) and on which clock the time is counted.
//

using System;
using RetroCore.Abstractions.Controllers;

namespace RetroCore.Chips.Base
{
    /// <summary>
    /// Reads a machine's time for a <see cref="Ne558QuadTimer"/>, in the clock the machine
    /// counts (CPU cycles, nanoseconds).
    /// </summary>
    /// <returns>
    /// The time now; it must never go backwards.
    /// </returns>
    public delegate long Ne558Clock();

    /// <summary>
    /// The Signetics NE558 quad timer as the game ports of the Apple II and the PC use it: four
    /// one-shots fired together, each running for a time set by the resistance on its input (a
    /// joystick or paddle potentiometer), each read as a bit that is 1 while it runs.
    /// </summary>
    /// <remarks>
    /// <para>The time of a section is <c>factor x (r + series) x C</c>
    /// (<see cref="AnalogInput.TimerNanoseconds"/>), counted on the machine's own clock, so a
    /// program counting in a loop sees the same number of loops the real machine gives.</para>
    /// <para>The outputs read 0 at power on, until the first trigger.</para>
    /// <para>A trigger while a section runs does not start it again: the sheet's trigger only sets
    /// the timer, and the output is "independent of trigger conditions".</para>
    /// <para>An input with nothing connected never charges: once triggered, its output stays 1.</para>
    /// </remarks>
    public sealed class Ne558QuadTimer
    {
        // ── Fields ──

        private readonly Ne558Clock _clock;
        private readonly long _clockHz;
        private readonly long _seriesOhms;
        private readonly long _picofarads;
        private readonly long _factorThousandths;

        // The resistance on each input in ohms, OpenInput when nothing is connected.
        private readonly long[] _ohms = new long[Sections];

        // The clock time each output falls; 0 at power on; long.MaxValue for an open input.
        private readonly long[] _endsAt = new long[Sections];

        // ── Constants ──

        /// <summary>
        /// The number of timers in the chip.
        /// </summary>
        public const int Sections = 4;

        /// <summary>
        /// The resistance of an input with nothing connected.
        /// </summary>
        public const long OpenInput = -1;

        // ── Constructors ──

        /// <summary>
        /// Builds the four timers with nothing connected to their inputs and the outputs at rest.
        /// </summary>
        /// <param name="clock">
        /// The machine's time.
        /// </param>
        /// <param name="clockHz">
        /// How many counts of <paramref name="clock"/> make one second.
        /// </param>
        /// <param name="seriesOhms">
        /// The fixed resistor between each input and its timer, 0 or more.
        /// </param>
        /// <param name="picofarads">
        /// Each section's timing capacitor, in picofarads.
        /// </param>
        /// <param name="factorThousandths">
        /// The timing factor in thousandths: 1000 for the sheet's t = RC.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="clock"/> is null.
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when a number is out of range.
        /// </exception>
        public Ne558QuadTimer(Ne558Clock clock, long clockHz, long seriesOhms, long picofarads, long factorThousandths)
        {
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            if (clockHz <= 0) throw new ArgumentOutOfRangeException(nameof(clockHz), clockHz, "The clock runs at 1 Hz or more.");
            if (seriesOhms < 0) throw new ArgumentOutOfRangeException(nameof(seriesOhms), seriesOhms, "A resistance is 0 or more.");
            if (picofarads <= 0) throw new ArgumentOutOfRangeException(nameof(picofarads), picofarads, "A capacitor is above 0 pF.");
            if (factorThousandths <= 0) throw new ArgumentOutOfRangeException(nameof(factorThousandths), factorThousandths, "The factor is above 0.");
            _clockHz = clockHz;
            _seriesOhms = seriesOhms;
            _picofarads = picofarads;
            _factorThousandths = factorThousandths;
            for (int i = 0; i < Sections; i++)
            {
                _ohms[i] = OpenInput;
            }
        }

        // ── Properties ──

        /// <summary>
        /// Gets the four outputs now: bit n is 1 while section n runs.
        /// </summary>
        public int Outputs
        {
            get
            {
                long now = _clock();
                int bits = 0;
                for (int i = 0; i < Sections; i++)
                {
                    if (now < _endsAt[i])
                    {
                        bits |= 1 << i;
                    }
                }
                return bits;
            }
        }

        // ── Public methods ──

        /// <summary>
        /// Gets how long a section runs for a resistance, in nanoseconds.
        /// </summary>
        /// <param name="ohms">
        /// The resistance on the input, 0 or more.
        /// </param>
        /// <returns>
        /// The time in nanoseconds, rounded down.
        /// </returns>
        public long PulseNanoseconds(long ohms)
        {
            return AnalogInput.TimerNanoseconds(ohms, _seriesOhms, _picofarads, _factorThousandths);
        }

        /// <summary>
        /// Gets how long a section runs for a resistance, in counts of the machine's clock.
        /// </summary>
        /// <param name="ohms">
        /// The resistance on the input, 0 or more.
        /// </param>
        /// <returns>
        /// The time in clock counts, rounded down.
        /// </returns>
        public long PulseClocks(long ohms)
        {
            // Nanoseconds x Hz / 10^9; the largest pulse of a game port (a few milliseconds) times
            // a 1 GHz clock stays far inside a long.
            return PulseNanoseconds(ohms) * _clockHz / 1_000_000_000L;
        }

        /// <summary>
        /// Sets the resistance on one input, as a potentiometer on the cable would.
        /// </summary>
        /// <param name="section">
        /// The section, 0 to 3.
        /// </param>
        /// <param name="ohms">
        /// The resistance, 0 or more, or <see cref="OpenInput"/>.
        /// </param>
        /// <remarks>
        /// A section that runs keeps the end it got at its trigger: the capacitor's charge is not
        /// followed while the resistance changes.
        /// </remarks>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="section"/> is not 0 to 3, or <paramref name="ohms"/> is
        /// below 0 and not <see cref="OpenInput"/>.
        /// </exception>
        public void SetResistance(int section, long ohms)
        {
            if ((uint)section >= Sections) throw new ArgumentOutOfRangeException(nameof(section), section, "The chip has sections 0 to 3.");
            if (ohms < 0 && ohms != OpenInput) throw new ArgumentOutOfRangeException(nameof(ohms), ohms, "A resistance is 0 or more, or OpenInput.");
            _ohms[section] = ohms;
        }

        /// <summary>
        /// Gets the resistance on one input.
        /// </summary>
        /// <param name="section">
        /// The section, 0 to 3.
        /// </param>
        /// <returns>
        /// The resistance in ohms, or <see cref="OpenInput"/>.
        /// </returns>
        public long Resistance(int section) => _ohms[section];

        /// <summary>
        /// Triggers all four sections at once. A section that runs goes on to the end it has.
        /// </summary>
        public void TriggerAll()
        {
            long now = _clock();
            for (int i = 0; i < Sections; i++)
            {
                if (now < _endsAt[i])
                {
                    continue;
                }
                long ohms = _ohms[i];
                _endsAt[i] = ohms == OpenInput ? long.MaxValue : now + PulseClocks(ohms);
            }
        }

        /// <summary>
        /// Tells whether one section runs now.
        /// </summary>
        /// <param name="section">
        /// The section, 0 to 3.
        /// </param>
        /// <returns>
        /// True while its output is 1.
        /// </returns>
        public bool IsRunning(int section)
        {
            return _clock() < _endsAt[section];
        }

        /// <summary>
        /// Puts the outputs back to their power-on state (0) and forgets any running time. Only
        /// for a machine whose wiring resets the chip; the inputs keep their resistance.
        /// </summary>
        public void PowerOn()
        {
            for (int i = 0; i < Sections; i++)
            {
                _endsAt[i] = 0;
            }
        }
    }
}
