//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.MOS.Sound.SID
{
    /// <summary>
    /// The envelope generator of one SID voice: an 8-bit level that rises to full in the attack, falls to
    /// the sustain level in the decay, and falls to zero in the release.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources</b></para>
    /// The registers and the times of the sixteen rates are in the 6581 data sheet (Commodore 64
    /// Programmer's Reference Guide, appendix O). The periods in clocks, the slower steps at low levels and
    /// what happens in which clock are not. The periods are what the envrate program of the C64 test
    /// collection measured on real chips. The clocks were read off the tables in its env_test programs,
    /// which hold the level of a real chip for each clock after a change of the gate.
    /// <para><b>The clocks</b></para>
    /// The rate counter reaches the period in one clock. In the next clock that is taken in: in the attack
    /// it asks for a step at once and clears the slow-down counter; otherwise the slow-down counter
    /// counts it, and asks for a step when it has reached its own period. The level then moves in the
    /// clock after that, or one later when the slow-down counter had to count further than one. A step goes
    /// up or down by what the phase is when the level moves, not when the step was asked for. A change of
    /// the gate is a change of the phase three clocks later.
    /// </remarks>
    internal sealed class SidEnvelope
    {
        private readonly int[] _rates = new int[3];   // the period of each phase

        /// <summary>
        /// The level that sets the loudness of the voice.
        /// </summary>
        public byte Level;

        /// <summary>
        /// The level as register $D41C shows it: that of the start of the clock.
        /// </summary>
        public byte Shown;

        private int _phase;
        private bool _gate;
        private bool _stopped;         // the level has come to zero and stays there until the next attack
        private byte _sustain;

        private int _period;           // the rate counter is compared with this
        private int _clocksToMatch;    // clocks until it gets there
        private int _countAtMatch;     // its value then; above 32767 when it has to go round first
        private int _gateClocks;       // clocks until a change of the gate is through
        private int _work;             // what to do in the next clock
        private int _slowCount;
        private int _slowDown;

        private const byte Full = 0xFF;

        // The rate counter has 15 bits and 32767 states: a period that is set below its value is met only
        // after it has gone through all of them.
        private const int RateCounterStates = 0x7FFF;

        // The clocks from a change of the gate bit to the new phase, and where in them the decay rate
        // counts when a note starts (env_test_ra_0100: one clock at the decay rate).
        private const int GateDelay = 3;
        private const int DecayRateClock = 1;

        // Things to do in the next clock.
        private const int TakeInMatch = 1;    // the rate counter reached the period
        private const int MoveLevel = 2;      // a step of the level
        private const int MoveLevelLater = 4; // a step of the level, one clock later

        private const int Attack = 0;
        private const int Decay = 1;
        private const int Release = 2;

        // Clocks between two steps for the sixteen values of a rate.
        // Source: envrate.prg in the SID test programs that come with VICE (testprogs/SID/resid-test). It times
        // the rate counter of a real chip and prints these sixteen numbers, the same on a 6581 and an 8580.
        private static readonly ushort[] s_periods =
        {
            9, 32, 63, 95, 149, 220, 267, 313, 392, 977, 1954, 3126, 3907, 11720, 19532, 31251
        };

        // How many rate periods one step down takes, from the moment the level reaches this value;
        // 0: the level does not change it.
        private static readonly byte[] s_slowDowns = MakeSlowDowns();

        /// <summary>
        /// Creates a silent envelope.
        /// </summary>
        public SidEnvelope() => Reset();

        /// <summary>
        /// Puts the envelope into its state after power-on: silent, in the release, all rates 0.
        /// </summary>
        public void Reset()
        {
            Level = 0;
            Shown = 0;
            Array.Fill(_rates, s_periods[0]);
            _phase = Release;
            _gate = false;
            _stopped = true;
            _sustain = 0;
            _period = s_periods[0];
            _countAtMatch = _period;
            _clocksToMatch = _period;
            _gateClocks = 0;
            _work = 0;
            _slowCount = 0;
            _slowDown = 1;
        }

        /// <summary>
        /// Writes the attack and decay rates.
        /// </summary>
        /// <param name="value">
        /// Attack in the high four bits, decay in the low four.
        /// </param>
        public void SetAttackDecay(byte value)
        {
            _rates[Attack] = s_periods[value >> 4];
            _rates[Decay] = s_periods[value & 0x0F];
            SetPeriod(_rates[_phase]);
        }

        /// <summary>
        /// Writes the sustain level and the release rate.
        /// </summary>
        /// <param name="value">
        /// Sustain in the high four bits, release in the low four.
        /// </param>
        public void SetSustainRelease(byte value)
        {
            _sustain = (byte)((value >> 4) * 0x11);   // both halves of the level are compared with the four bits
            _rates[Release] = s_periods[value & 0x0F];
            SetPeriod(_rates[_phase]);
        }

        /// <summary>
        /// Writes the gate bit: on starts the attack, off the release.
        /// </summary>
        /// <param name="gate">
        /// The gate bit.
        /// </param>
        public void SetGate(bool gate)
        {
            if (gate != _gate)
            {
                _gate = gate;
                _gateClocks = GateDelay;
            }
        }

        /// <summary>
        /// Runs one clock.
        /// </summary>
        public void Clock()
        {
            Shown = Level;
            if (_gateClocks != 0)
            {
                FollowGate();
            }
            if (_work != 0)
            {
                Work();
            }
            if (--_clocksToMatch == 0)
            {
                _work |= TakeInMatch;
                _countAtMatch = _period;
                _clocksToMatch = _period;
            }
        }

        // How many periods one step takes, from each level at which that changes on the way down.
        // Source: envsample-dec0.dat in the same test programs, the level of a real chip in each clock of a
        // release at rate 0 (9 clocks). A level is held 9 clocks down to $5D, then 18, 36 from $36, 72 from $1A,
        // 144 from $0E and 270 from $06.
        private static byte[] MakeSlowDowns()
        {
            byte[] slowDowns = new byte[256];
            slowDowns[0xFF] = 1;
            slowDowns[0x5D] = 2;
            slowDowns[0x36] = 4;
            slowDowns[0x1A] = 8;
            slowDowns[0x0E] = 16;
            slowDowns[0x06] = 30;
            slowDowns[0x00] = 1;
            return slowDowns;
        }

        private void FollowGate()
        {
            _gateClocks--;
            if (_gateClocks == 0)
            {
                if (_gate)
                {
                    _stopped = false;
                }
                SetPhase(_gate ? Attack : Release);
            }
            else if (_gateClocks == DecayRateClock && _gate)
            {
                SetPeriod(_rates[Decay]);
            }
        }

        private void SetPhase(int phase)
        {
            _phase = phase;
            SetPeriod(_rates[phase]);
        }

        // Gives the rate counter another value to be compared with. The counter itself goes on.
        private void SetPeriod(int period)
        {
            if (period == _period)
            {
                return;
            }
            _period = period;
            int count = _countAtMatch - _clocksToMatch;
            if (count >= RateCounterStates)
            {
                count -= RateCounterStates;
            }
            _countAtMatch = count < period ? period : period + RateCounterStates;
            _clocksToMatch = _countAtMatch - count;
        }

        private void Work()
        {
            int work = _work;
            _work = (work & MoveLevelLater) != 0 ? MoveLevel : 0;
            if ((work & MoveLevel) != 0)
            {
                Step();
            }
            if ((work & TakeInMatch) != 0)
            {
                CountMatch();
            }
        }

        // The rate counter has gone through its period.
        private void CountMatch()
        {
            if (_phase == Attack)
            {
                _slowCount = 0;
                _work |= MoveLevel;
                return;
            }
            if (++_slowCount != _slowDown)
            {
                return;
            }
            _slowCount = 0;
            if (_phase == Decay && Level == _sustain)
            {
                return;
            }
            _work |= _slowDown == 1 ? MoveLevel : MoveLevelLater;
        }

        // Moves the level by one. It goes round at both ends: a note that ends just as it starts takes it
        // from zero to full (testFlip00toFF), one that starts just as it ends from full to zero.
        private void Step()
        {
            if (_stopped)
            {
                return;
            }
            Level = (byte)(_phase == Attack ? Level + 1 : Level - 1);
            _stopped = Level == 0;
            byte slowDown = s_slowDowns[Level];
            if (slowDown != 0)
            {
                _slowDown = slowDown;
            }
            if (Level == Full && _phase == Attack)
            {
                SetPhase(Decay);
            }
        }
    }
}
