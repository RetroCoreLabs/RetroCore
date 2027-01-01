//
// SPDX-License-Identifier: MIT AND Zlib AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from chips, chips/ay38910.h:
//   https://github.com/floooh/chips
//   Copyright (c) 2018 Andre Weissflog, Zlib licence
// The envelope, the tone counters and the noise prescaler are ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/sound/ay8910.cpp
//   https://github.com/mamedev/mame/blob/master/src/devices/sound/ay8910.h
//   license:BSD-3-Clause, copyright-holders:Couriersud
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//
// AY-3-8910/8912/8913 sample generation engine. Volume table from
// real-chip measurements by Matthew Westcott (2001). DC-adjust filter
// from StSound / ayumi.
//

namespace RetroCore.Chips.GeneralInstruments
{
    /// <summary>
    /// Internal sample-generation state for the AY-3-8910 family. Not exposed
    /// publicly — external code drives the chip through the <see cref="AY38910"/>
    /// wrapper's register read/write surface and <see cref="AY38910.Tick"/>.
    /// </summary>
    internal class AY38910State
    {
        /// <summary>Real-chip volume curve — measured on an AY-3-8910 by Matthew Westcott (Dec 2001).</summary>
        private static readonly float[] s_volumes = new float[16]
        {
            0.0f,
            0.00999465934234f,
            0.0144502937362f,
            0.0210574502174f,
            0.0307011520562f,
            0.0455481803616f,
            0.0644998855573f,
            0.107362478065f,
            0.126588845655f,
            0.20498970016f,
            0.292210269322f,
            0.372838941024f,
            0.492530708782f,
            0.635324635691f,
            0.805584802014f,
            1.0f
        };

        internal AY38910ChipType Type = AY38910ChipType.AY38910;

        internal uint Tick;
        internal byte Addr;

        internal AY38910Registers Regs = new AY38910Registers();

        internal int[] TonePeriod = new int[AY38910Constants.NumChannels];
        internal int[] ToneCount = new int[AY38910Constants.NumChannels];
        internal int[] ToneDutyCycle = new int[AY38910Constants.NumChannels];
        internal int[] ToneOutput = new int[AY38910Constants.NumChannels];
        internal int[] ToneDisable = new int[AY38910Constants.NumChannels];
        internal int[] NoiseDisable = new int[AY38910Constants.NumChannels];

        internal int NoisePeriod;
        internal int NoiseCount;
        internal int NoisePrescale;
        internal uint NoiseRng;

        internal int EnvPeriod;
        internal int EnvCount;
        internal int EnvStep;
        internal int EnvVolume;
        internal int EnvAttack;
        internal int EnvHold;
        internal int EnvAlternate;
        internal int EnvHolding;

        internal int SamplePeriod;
        internal int SampleCounter;
        internal float Magnitude;
        internal float Sample;

        internal float DcAdjustSum;
        internal uint DcAdjustPos;
        internal float[] DcAdjustBuffer = new float[AY38910Constants.DcAdjustBufferLength];

        public AY38910State()
        {
            Reset();
        }

        internal void Init(AY38910Description desc)
        {
            Type = desc.Type;
            NoiseRng = 1;
            SamplePeriod = (desc.TickHz * AY38910Constants.FixedPointScale) / desc.SoundHz;
            SampleCounter = SamplePeriod;
            Magnitude = desc.Magnitude;
            UpdateValues();
            RestartEnvelopeShape();
        }

        internal void Reset()
        {
            Regs = new AY38910Registers();

            for (int i = 0; i < AY38910Constants.NumChannels; i++)
            {
                TonePeriod[i] = 0;
                ToneCount[i] = 0;
                ToneDutyCycle[i] = 0;
                ToneOutput[i] = 0;
                ToneDisable[i] = 0;
                NoiseDisable[i] = 0;
            }

            NoisePeriod = 0;
            NoiseCount = 0;
            NoisePrescale = 0;
            NoiseRng = 1;

            EnvPeriod = 0;
            EnvCount = 0;
            EnvStep = 0;
            EnvVolume = 0;
            EnvAttack = 0;
            EnvHold = 0;
            EnvAlternate = 0;
            EnvHolding = 0;

            for (int i = 0; i < DcAdjustBuffer.Length; i++) DcAdjustBuffer[i] = 0;
            DcAdjustSum = 0;
            DcAdjustPos = 0;

            Addr = 0;
            Tick = 0;

            UpdateValues();
            RestartEnvelopeShape();
        }

        /// <summary>Recompute derived values after a register write.</summary>
        internal void UpdateValues()
        {
            for (int i = 0; i < AY38910Constants.NumChannels; i++)
            {
                int period = Regs.ReadReg(2 * i) | (Regs.ReadReg(2 * i + 1) << 8);
                if (period == 0) period = 1;
                TonePeriod[i] = period;

                ToneDisable[i] = (Regs.Enable >> i) & 1;
                NoiseDisable[i] = (Regs.Enable >> (3 + i)) & 1;
            }

            NoisePeriod = Regs.PeriodNoise & 0x1F;
            if (NoisePeriod == 0) NoisePeriod = 1;

            EnvPeriod = Regs.PeriodEnvFine | (Regs.PeriodEnvCoarse << 8);
            if (EnvPeriod == 0) EnvPeriod = 1;
        }

        /// <summary>Restart envelope state after a shape-register write.</summary>
        internal void RestartEnvelopeShape()
        {
            byte shape = Regs.EnvShapeCycle;

            EnvAttack = ((shape & 0x04) != 0) ? 0x0F : 0x00;

            if ((shape & 0x08) == 0)
            {
                EnvHold = 1;
                EnvAlternate = EnvAttack;
            }
            else
            {
                EnvHold = shape & 0x01;
                EnvAlternate = shape & 0x02;
            }

            EnvStep = 0x0F;
            EnvHolding = 0;
            EnvVolume = EnvStep ^ EnvAttack;
        }

        /// <summary>Advance the chip by one clock tick. Returns true when a new output sample is ready in <see cref="Sample"/>.</summary>
        internal bool DoTick()
        {
            Tick++;

            // Tone + noise tick at clock/8.
            if ((Tick & 7) == 0)
            {
                for (int i = 0; i < AY38910Constants.NumChannels; i++)
                {
                    ToneCount[i]++;
                    while (ToneCount[i] >= TonePeriod[i])
                    {
                        ToneDutyCycle[i] = (ToneDutyCycle[i] - 1) & 0x1F;
                        ToneOutput[i] = ToneDutyCycle[i] & 1;
                        ToneCount[i] -= TonePeriod[i];
                    }
                }

                if (++NoiseCount >= NoisePeriod)
                {
                    NoiseCount = 0;
                    NoisePrescale ^= 1;
                    if (NoisePrescale == 0)
                    {
                        // 17-bit LFSR: input = bit0 XOR bit3, output = bit0.
                        NoiseRng = (NoiseRng >> 1) | (((NoiseRng ^ (NoiseRng >> 3)) & 1) << 16);
                    }
                }
            }

            // Envelope ticks at clock/16.
            if ((Tick & 15) == 0)
            {
                if (EnvHolding == 0)
                {
                    if (++EnvCount >= EnvPeriod)
                    {
                        EnvCount = 0;
                        EnvStep--;

                        if (EnvStep < 0)
                        {
                            if (EnvHold != 0)
                            {
                                if (EnvAlternate != 0) EnvAttack ^= 0x0F;
                                EnvHolding = 1;
                                EnvStep = 0;
                            }
                            else
                            {
                                if (EnvAlternate != 0 && (EnvStep & 0x10) != 0) EnvAttack ^= 0x0F;
                                EnvStep &= 0x0F;
                            }
                        }
                    }
                }
                EnvVolume = EnvStep ^ EnvAttack;
            }

            // Emit a sample at the configured rate.
            SampleCounter -= AY38910Constants.FixedPointScale;
            if (SampleCounter <= 0)
            {
                SampleCounter += SamplePeriod;
                float sm = 0.0f;

                for (int i = 0; i < AY38910Constants.NumChannels; i++)
                {
                    float vol;
                    byte ampReg = Regs.ReadReg((byte)AY38910Register.AmpA + i);

                    if ((ampReg & (1 << 4)) == 0)
                    {
                        vol = s_volumes[ampReg & 0x0F];
                    }
                    else
                    {
                        vol = s_volumes[EnvVolume & 0x0F];
                    }

                    int volEnabled = (ToneOutput[i] | ToneDisable[i]) & ((int)(NoiseRng & 1) | NoiseDisable[i]);
                    if (volEnabled != 0) sm += vol;
                }

                Sample = DcAdjust(sm) * Magnitude;
                return true;
            }

            return false;
        }

        /// <summary>DC-offset removal filter — AY output is unipolar; this recentres it to ±.</summary>
        private float DcAdjust(float s)
        {
            DcAdjustSum -= DcAdjustBuffer[DcAdjustPos];
            DcAdjustSum += s;
            DcAdjustBuffer[DcAdjustPos] = s;
            DcAdjustPos = (DcAdjustPos + 1) & (AY38910Constants.DcAdjustBufferLength - 1);
            return s - (DcAdjustSum / AY38910Constants.DcAdjustBufferLength);
        }
    }
}
