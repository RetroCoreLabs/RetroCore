//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Sound.SID
{
    /// <summary>
    /// The envelope generator of one SID voice, run one clock at a time.
    /// </summary>
    /// <remarks>
    /// Three counters stand behind each other. The rate counter counts clocks up to the period
    /// chosen by the attack, decay or release setting. The divider counts rate periods, so that a
    /// falling envelope slows down as it nears zero. The level is what is heard, and what $D41C
    /// shows for voice 3.
    ///
    /// The rate counter is never restarted. A period set below its present value is met only after
    /// it has run through all its 32767 values, about 33 ms: the "ADSR delay". Whether a note
    /// meets it hangs on a single clock, so the steps between a gate change and the new phase are
    /// counted here too.
    ///
    /// Sources: the periods and sustain levels are those of the 6581 data sheet, at clock
    /// precision. The delays between the steps are not in it; other implementations agree on them,
    /// and the envelope and env_test programs of the C64 test collection check them.
    /// </remarks>
    internal sealed class SidEnvelope
    {
        // Clocks between two steps for each of the 16 rate settings.
        private static readonly ushort[] s_ratePeriods =
        {
            9, 32, 63, 95, 149, 220, 267, 313, 392, 977, 1954, 3126, 3907, 11720, 19532, 31251
        };

        // The rate counter runs 1..32767 and starts again at 1.
        private const int RateCounterEnd = 0x8000;

        private enum Phase
        {
            Rising,
            Falling,
            Releasing
        }

        private Phase _phase, _nextPhase;
        private byte _attackDecay, _sustainRelease;
        private bool _gate;

        private int _rateCount;
        private int _lastCount;         // the count at which the period is met
        private bool _rateMet;          // the period was met on the previous clock
        private int _divider, _dividerPeriod;

        // Clocks until the waiting step happens; 0 = none waiting.
        private int _phaseWait, _dividerWait, _levelWait;

        // The level stands still at zero until the next attack.
        private bool _frozen;

        /// <summary>The present level, 0-255.</summary>
        public byte Level;

        /// <summary>The level as $D41C shows it: the one from the start of the clock.</summary>
        public byte Shown;

        /// <summary>Creates a silent envelope.</summary>
        public SidEnvelope()
        {
            Reset();
        }

        /// <summary>
        /// Puts the envelope in its start state. A real chip comes up with a level that is left as
        /// it was and dies away within 8 ms; here it starts silent.
        /// </summary>
        public void Reset()
        {
            _phase = Phase.Releasing;
            _nextPhase = Phase.Releasing;
            _attackDecay = 0;
            _sustainRelease = 0;
            _gate = false;
            _rateCount = 0;
            _lastCount = s_ratePeriods[0] - 1;
            _rateMet = false;
            _divider = 0;
            _dividerPeriod = 1;
            _phaseWait = 0;
            _dividerWait = 0;
            _levelWait = 0;
            _frozen = true;
            Level = 0;
            Shown = 0;
        }

        /// <summary>Attack in the high four bits, decay in the low four.</summary>
        /// <param name="value">Register value.</param>
        public void SetAttackDecay(byte value)
        {
            _attackDecay = value;
            FollowRate();
        }

        /// <summary>Sustain level in the high four bits, release in the low four.</summary>
        /// <param name="value">Register value.</param>
        public void SetSustainRelease(byte value)
        {
            _sustainRelease = value;
            FollowRate();
        }

        /// <summary>The gate bit of the voice's control register.</summary>
        /// <param name="gate">True to start a note, false to release it.</param>
        public void SetGate(bool gate)
        {
            if (gate == _gate)
            {
                return;
            }
            _gate = gate;

            if (!gate)
            {
                _nextPhase = Phase.Releasing;
                _phaseWait = _levelWait > 0 ? 3 : 2;
                return;
            }

            // The decay rate is in force until the attack begins.
            _nextPhase = Phase.Rising;
            _phase = Phase.Falling;
            FollowRate();
            _phaseWait = 2;
            if (_rateMet || _dividerWait == 2)
            {
                _levelWait = _dividerPeriod == 1 || _dividerWait == 2 ? 2 : 4;
            }
            else if (_dividerWait == 1)
            {
                _phaseWait = 3;
            }
        }

        /// <summary>Runs one clock.</summary>
        public void Clock()
        {
            Shown = Level;

            if (_phaseWait != 0)
            {
                ChangePhase();
            }
            if (_levelWait != 0 && --_levelWait == 0 && !_frozen)
            {
                StepLevel();
            }

            if (_dividerWait != 0 && --_dividerWait == 0)
            {
                _divider = 0;
                bool atSustain = _phase == Phase.Falling && Level == SustainLevel();
                if (_phase != Phase.Rising && !atSustain)
                {
                    _levelWait = 1;
                }
            }
            else if (_rateMet)
            {
                _rateMet = false;
                _rateCount = 0;
                if (_phase == Phase.Rising)
                {
                    _divider = 0;
                    _levelWait = 2;
                }
                else if (!_frozen && ++_divider == _dividerPeriod)
                {
                    _dividerWait = _dividerPeriod == 1 ? 1 : 2;
                }
            }

            if (_rateCount == _lastCount)
            {
                _rateMet = true;
            }
            else if (++_rateCount == RateCounterEnd)
            {
                _rateCount = 1;
            }
        }

        // Both halves of the level are compared with the four sustain bits.
        private int SustainLevel()
        {
            return (_sustainRelease >> 4) * 0x11;
        }

        // Takes the period of the phase the envelope is in.
        private void FollowRate()
        {
            int setting = _phase switch
            {
                Phase.Rising => _attackDecay >> 4,
                Phase.Falling => _attackDecay & 0x0F,
                _ => _sustainRelease & 0x0F
            };
            _lastCount = s_ratePeriods[setting] - 1;
        }

        // Counts down to the phase a gate change asked for. A release that follows a decay begins
        // one clock before one that follows an attack.
        private void ChangePhase()
        {
            _phaseWait--;
            bool now = _phaseWait == 0;
            if (_nextPhase == Phase.Rising)
            {
                if (now)
                {
                    _phase = Phase.Rising;
                    _frozen = false;
                    FollowRate();
                }
            }
            else if ((now && _phase == Phase.Rising) || (_phaseWait == 1 && _phase == Phase.Falling))
            {
                _phase = Phase.Releasing;
                FollowRate();
            }
        }

        // Moves the level by one, and picks the divider that belongs to certain levels.
        private void StepLevel()
        {
            if (_phase == Phase.Rising)
            {
                Level++;
                if (Level == 0xFF)
                {
                    _phase = Phase.Falling;
                    FollowRate();
                }
            }
            else
            {
                Level--;
            }

            switch (Level)
            {
                case 0xFF:
                    _dividerPeriod = 1;
                    break;
                case 0x5D:
                    _dividerPeriod = 2;
                    break;
                case 0x36:
                    _dividerPeriod = 4;
                    break;
                case 0x1A:
                    _dividerPeriod = 8;
                    break;
                case 0x0E:
                    _dividerPeriod = 16;
                    break;
                case 0x06:
                    _dividerPeriod = 30;
                    break;
                case 0x00:
                    _dividerPeriod = 1;
                    _frozen = true;
                    break;
            }
        }
    }
}
