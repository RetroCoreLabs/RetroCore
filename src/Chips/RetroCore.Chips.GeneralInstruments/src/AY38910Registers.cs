//
// SPDX-License-Identifier: MIT AND Zlib
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from chips, chips/ay38910.h:
//   https://github.com/floooh/chips
//   Copyright (c) 2018 Andre Weissflog, Zlib licence
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

namespace RetroCore.Chips.GeneralInstruments
{
    /// <summary>
    /// Raw register file for the AY-3-8910 family. Internal to the chip
    /// package — external code reads/writes via the chip's I/O ports or
    /// through <see cref="AY38910.Read"/> / <see cref="AY38910.Write"/>.
    /// </summary>
    internal class AY38910Registers
    {
        internal byte PeriodAFine;
        internal byte PeriodACoarse;
        internal byte PeriodBFine;
        internal byte PeriodBCoarse;
        internal byte PeriodCFine;
        internal byte PeriodCCoarse;
        internal byte PeriodNoise;
        internal byte Enable;
        internal byte AmpA;
        internal byte AmpB;
        internal byte AmpC;
        internal byte PeriodEnvFine;
        internal byte PeriodEnvCoarse;
        internal byte EnvShapeCycle;
        internal byte PortA;
        internal byte PortB;

        internal byte ReadReg(int address)
        {
            switch ((AY38910Register)address)
            {
                case AY38910Register.PeriodAFine: return PeriodAFine;
                case AY38910Register.PeriodACoarse: return PeriodACoarse;
                case AY38910Register.PeriodBFine: return PeriodBFine;
                case AY38910Register.PeriodBCoarse: return PeriodBCoarse;
                case AY38910Register.PeriodCFine: return PeriodCFine;
                case AY38910Register.PeriodCCoarse: return PeriodCCoarse;
                case AY38910Register.PeriodNoise: return PeriodNoise;
                case AY38910Register.Enable: return Enable;
                case AY38910Register.AmpA: return AmpA;
                case AY38910Register.AmpB: return AmpB;
                case AY38910Register.AmpC: return AmpC;
                case AY38910Register.EnvPeriodFine: return PeriodEnvFine;
                case AY38910Register.EnvPeriodCoarse: return PeriodEnvCoarse;
                case AY38910Register.EnvShapeCycle: return EnvShapeCycle;
                case AY38910Register.IoPortA: return PortA;
                case AY38910Register.IoPortB: return PortB;
                default: return 0x00;
            }
        }

        internal void WriteReg(ushort address, byte value)
        {
            switch ((AY38910Register)address)
            {
                case AY38910Register.PeriodAFine: PeriodAFine = value; break;
                case AY38910Register.PeriodACoarse: PeriodACoarse = value; break;
                case AY38910Register.PeriodBFine: PeriodBFine = value; break;
                case AY38910Register.PeriodBCoarse: PeriodBCoarse = value; break;
                case AY38910Register.PeriodCFine: PeriodCFine = value; break;
                case AY38910Register.PeriodCCoarse: PeriodCCoarse = value; break;
                case AY38910Register.PeriodNoise: PeriodNoise = value; break;
                case AY38910Register.Enable: Enable = value; break;
                case AY38910Register.AmpA: AmpA = value; break;
                case AY38910Register.AmpB: AmpB = value; break;
                case AY38910Register.AmpC: AmpC = value; break;
                case AY38910Register.EnvPeriodFine: PeriodEnvFine = value; break;
                case AY38910Register.EnvPeriodCoarse: PeriodEnvCoarse = value; break;
                case AY38910Register.EnvShapeCycle: EnvShapeCycle = value; break;
                case AY38910Register.IoPortA: PortA = value; break;
                case AY38910Register.IoPortB: PortB = value; break;
            }
        }

        internal void Clear()
        {
            PeriodAFine = 0;
            PeriodACoarse = 0;
            PeriodBFine = 0;
            PeriodBCoarse = 0;
            PeriodCFine = 0;
            PeriodCCoarse = 0;
            PeriodNoise = 0;
            Enable = 0;
            AmpA = 0;
            AmpB = 0;
            AmpC = 0;
            PeriodEnvFine = 0;
            PeriodEnvCoarse = 0;
            EnvShapeCycle = 0;
            PortA = 0;
            PortB = 0;
        }
    }

    /// <summary>Init parameters passed to <see cref="AY38910State.Init"/>.</summary>
    internal class AY38910Description
    {
        internal AY38910ChipType Type;
        internal int TickHz;
        internal int SoundHz;
        internal float Magnitude;
    }
}
