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
    /// One of the three SID voices: a 24-bit phase-accumulating oscillator with
    /// triangle / sawtooth / pulse / noise waveforms, an ADSR envelope generator,
    /// and hard-sync / ring-modulation wiring to its neighbour voices.
    /// </summary>
    internal sealed class SidChannel
    {
        /// <summary>ADSR envelope phases.</summary>
        public enum ADSRState
        {
            /// <summary>Rising to peak amplitude.</summary>
            Attack = 0,

            /// <summary>Falling from peak to the sustain level.</summary>
            Decay,

            /// <summary>Falling from the sustain level to zero.</summary>
            Release
        }

        // ADSR rate counter targets (period in SID clocks) and the 4-bit sustain
        // levels, from the 6581 datasheet / reSID measurements.
        private static readonly ushort[] adsrRateTable = { 9, 32, 63, 95, 149, 220, 267, 313, 392, 977, 1954, 3126, 3907, 11720, 19532, 31251 };
        private static readonly byte[] sustainLevels = { 0x00, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88, 0x99, 0xaa, 0xbb, 0xcc, 0xdd, 0xee, 0xff };
        private static readonly byte[] expTargetTable =
        {
            1,30,30,30,30,30,16,16,16,16,16,16,16,16,8,8,8,8,8,8,8,8,8,8,8,8,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,
            2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2
        };

        /// <summary>Voice this one hard-syncs (its accumulator overflow resets the target).</summary>
        public SidChannel syncTarget = null!;

        /// <summary>Voice that feeds this one's ring modulation / sync source.</summary>
        public SidChannel syncSource = null!;

        /// <summary>16-bit oscillator frequency.</summary>
        public ushort frequency;

        /// <summary>Attack (high nibble) / decay (low nibble).</summary>
        public byte ad;

        /// <summary>Sustain (high nibble) / release (low nibble).</summary>
        public byte sr;

        /// <summary>12-bit pulse width.</summary>
        public ushort pulse;

        /// <summary>Control register (gate/sync/ring/test + waveform select).</summary>
        public byte waveform;

        /// <summary>Set true on the clock where this voice's accumulator overflowed (drives sync).</summary>
        public bool doSync;

        private ADSRState state = ADSRState.Release;
        private uint accumulator;
        private uint noiseGenerator = 0x7ffff8;
        private ushort adsrCounter;
        private byte adsrExpCounter;
        private byte volumeLevel;

        /// <summary>The 24-bit phase accumulator (exposed for the neighbour's ring/sync read).</summary>
        public uint Accumulator => accumulator;

        /// <summary>
        /// Advance the oscillator and envelope by <paramref name="cycles"/> SID
        /// clocks.
        /// </summary>
        /// <param name="cycles">Number of SID clocks to advance.</param>
        public void Clock(int cycles)
        {
            if ((waveform & 0x1) != 0)
            {
                if (state == ADSRState.Release)
                {
                    state = ADSRState.Attack;
                }
            }
            else
            {
                state = ADSRState.Release;
            }

            int adsrCycles = cycles;

            while (adsrCycles > 0)
            {
                // How long until the ADSR counter reaches its target for this phase.
                ushort adsrTarget = state == ADSRState.Attack ? adsrRateTable[ad >> 4]
                    : state == ADSRState.Decay ? adsrRateTable[ad & 0xf]
                    : adsrRateTable[sr & 0xf];
                int adsrCyclesNow = Math.Min(adsrCycles, adsrCounter < adsrTarget ? adsrTarget - adsrCounter : 0x8000 + adsrTarget - adsrCounter);

                adsrCounter += (ushort)adsrCyclesNow;
                adsrCounter &= 0x7fff;

                if (adsrCounter == adsrTarget)
                {
                    adsrCounter = 0;

                    switch (state)
                    {
                        case ADSRState.Attack:
                            adsrExpCounter = 0;
                            ++volumeLevel;
                            if (volumeLevel == 0xff)
                            {
                                state = ADSRState.Decay;
                            }
                            break;

                        case ADSRState.Decay:
                        {
                            byte adsrExpTarget = volumeLevel < 0x5d ? expTargetTable[volumeLevel] : (byte)1;
                            ++adsrExpCounter;
                            if (adsrExpCounter >= adsrExpTarget)
                            {
                                adsrExpCounter = 0;
                                if (volumeLevel > sustainLevels[sr >> 4])
                                {
                                    --volumeLevel;
                                }
                            }
                        }
                        break;

                        case ADSRState.Release:
                            if (volumeLevel > 0)
                            {
                                byte adsrExpTarget = volumeLevel < 0x5d ? expTargetTable[volumeLevel] : (byte)1;
                                ++adsrExpCounter;
                                if (adsrExpCounter >= adsrExpTarget)
                                {
                                    adsrExpCounter = 0;
                                    --volumeLevel;
                                }
                            }
                            break;
                    }
                }

                adsrCycles -= adsrCyclesNow;
            }

            // Test bit: hold the oscillator at zero.
            if ((waveform & 0x8) != 0)
            {
                accumulator = 0;
                return;
            }

            if (frequency == 0)
            {
                return;
            }

            // Fast path: no noise and no sync consumer → bulk-advance the accumulator.
            if ((waveform & 0x80) == 0 && (syncTarget.waveform & 0x2) == 0)
            {
                accumulator += frequency * (uint)cycles;
                accumulator &= 0xffffff;
            }
            else
            {
                // Otherwise step in chunks bounded by the next noise-shift or sync event.
                int accumulatorCycles = cycles;

                while (accumulatorCycles > 0)
                {
                    int accumulatorCyclesNow = accumulatorCycles;

                    if ((waveform & 0x80) != 0)
                    {
                        if ((accumulator & 0xfffff) < 0x80000)
                        {
                            accumulatorCyclesNow = Math.Min(accumulatorCyclesNow, (int)(0x80000 - (accumulator & 0xfffff)) / frequency + 1);
                        }
                        else
                        {
                            accumulatorCyclesNow = Math.Min(accumulatorCyclesNow, (int)(0x180000 - (accumulator & 0xfffff)) / frequency + 1);
                        }
                    }

                    if ((syncTarget.waveform & 0x2) != 0)
                    {
                        if (accumulator < 0x800000)
                        {
                            accumulatorCyclesNow = Math.Min(accumulatorCyclesNow, (int)(0x800000 - accumulator) / frequency + 1);
                        }
                        else
                        {
                            accumulatorCyclesNow = Math.Min(accumulatorCyclesNow, (int)(0x1800000 - accumulator) / frequency + 1);
                        }
                    }

                    uint lastAccumulator = accumulator;

                    accumulator += frequency * (uint)accumulatorCyclesNow;
                    accumulator &= 0xffffff;

                    // Clock the noise LFSR on the rising edge of accumulator bit 19.
                    if ((waveform & 0x80) != 0 && (lastAccumulator & 0x80000) == 0 && (accumulator & 0x80000) != 0)
                    {
                        uint temp = noiseGenerator;
                        uint step = (temp & 0x400000) ^ ((temp & 0x20000) << 5);
                        temp <<= 1;
                        if (step > 0)
                        {
                            temp |= 1;
                        }
                        noiseGenerator = temp & 0x7fffff;
                    }

                    // Sync fires when accumulator bit 23 rises.
                    doSync = (lastAccumulator & 0x800000) == 0 && (accumulator & 0x800000) != 0;

                    accumulatorCycles -= accumulatorCyclesNow;
                }
            }
        }

        /// <summary>Reset the phase accumulator (used by a hard-sync source).</summary>
        public void ResetAccumulator()
        {
            accumulator = 0;
        }

        /// <summary>
        /// Produce this voice's current audio sample, scaled by the envelope level.
        /// </summary>
        /// <returns>Sample in roughly the range -1.0 .. +1.0.</returns>
        public float GetOutput()
        {
            if (volumeLevel == 0)
            {
                return 0f;
            }

            uint waveOutput = 0;

            switch (waveform & 0xf0)
            {
                case 0x10:
                    waveOutput = Triangle();
                    break;
                case 0x20:
                    waveOutput = Sawtooth();
                    break;
                case 0x40:
                    waveOutput = Pulse();
                    break;
                case 0x50:
                {
                    uint triangle = Triangle();
                    uint pulseWave = Pulse();
                    waveOutput = (pulseWave & triangle & (triangle >> 1) & (triangle << 1)) << 1;
                    if (waveOutput > 0xffff)
                    {
                        waveOutput = 0xffff;
                    }
                }
                break;
                case 0x60:
                {
                    uint saw = Sawtooth();
                    uint pulseWave = Pulse();
                    waveOutput = (pulseWave & saw & (saw >> 1) & (saw << 1)) << 1;
                    if (waveOutput > 0xffff)
                    {
                        waveOutput = 0xffff;
                    }
                }
                break;
                case 0x70:
                {
                    uint triSaw = Triangle() & Sawtooth();
                    uint pulseWave = Pulse();
                    waveOutput = (pulseWave & triSaw & (triSaw >> 1) & (triSaw << 1)) << 1;
                    if (waveOutput > 0xffff)
                    {
                        waveOutput = 0xffff;
                    }
                }
                break;
                case 0x80:
                    waveOutput = Noise();
                    break;
            }

            return ((int)waveOutput - 0x8000) * volumeLevel / 16777216f;
        }

        /// <summary>Reset the voice to power-on state.</summary>
        public void Reset()
        {
            state = ADSRState.Release;
            accumulator = 0;
            noiseGenerator = 0x7ffff8;
            adsrCounter = 0;
            adsrExpCounter = 0;
            volumeLevel = 0;
            frequency = 0;
            ad = 0;
            sr = 0;
            pulse = 0;
            waveform = 0;
            doSync = false;
        }

        private uint Triangle()
        {
            uint temp = accumulator ^ ((waveform & 0x4) != 0 ? syncSource.accumulator : 0);
            return ((temp >= 0x800000 ? accumulator ^ 0xffffff : accumulator) >> 7) & 0xffff;
        }

        private uint Sawtooth()
        {
            return accumulator >> 8;
        }

        private uint Pulse()
        {
            return (uint)((accumulator >> 12) >= (pulse & 0xfff) ? 0xffff : 0x0);
        }

        private uint Noise()
        {
            return ((noiseGenerator & 0x100000) >> 5) + ((noiseGenerator & 0x40000) >> 4) + ((noiseGenerator & 0x4000) >> 1) +
                   ((noiseGenerator & 0x800) << 1) + ((noiseGenerator & 0x200) << 2) + ((noiseGenerator & 0x20) << 5) +
                   ((noiseGenerator & 0x04) << 7) + ((noiseGenerator & 0x01) << 8);
        }
    }
}
