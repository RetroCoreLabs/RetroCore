//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.ZXSpectrum.Tape
{
    /// <summary>
    /// The pulse lengths of the tape routines in the Spectrum ROM, in T-states, and the units the tape files count in.
    /// </summary>
    /// <remarks>
    /// The values are the ones "TZX format", revision 1.20 of 19 December 2006, gives in curly brackets for block ID 11
    /// as "the default values that are used in the Spectrum ROM saving routines", and again in its table "Machine
    /// specific information".
    /// <para><b>Whose T-states</b></para>
    /// The files count in T-states of a 3.5 MHz processor. The tape is played in T-states of the machine it is in, also
    /// on the 128K with its 3.5469 MHz: the ROM routines of both count the same numbers of T-states ("PZX file format
    /// version 1.0": "in case of 128k emulation ... the CPU speed is not substantially different and the ROM I/O
    /// routines use the same timing constants anyway").
    /// </remarks>
    public static class TapeTiming
    {
        /// <summary>
        /// One pulse of the pilot tone.
        /// </summary>
        public const int PilotPulse = 2168;

        /// <summary>
        /// The first of the two sync pulses after the pilot tone.
        /// </summary>
        public const int FirstSyncPulse = 667;

        /// <summary>
        /// The second of the two sync pulses.
        /// </summary>
        public const int SecondSyncPulse = 735;

        /// <summary>
        /// One of the two pulses of a bit that is 0.
        /// </summary>
        public const int ZeroBitPulse = 855;

        /// <summary>
        /// One of the two pulses of a bit that is 1.
        /// </summary>
        public const int OneBitPulse = 1710;

        /// <summary>
        /// Pulses in the pilot tone of a header block, whose first byte (the flag) is below 128.
        /// </summary>
        public const int HeaderPilotPulses = 8063;

        /// <summary>
        /// Pulses in the pilot tone of a data block, whose first byte (the flag) is 128 or more.
        /// </summary>
        public const int DataPilotPulses = 3223;

        /// <summary>
        /// The pause after a block saved by the ROM, in milliseconds.
        /// </summary>
        public const int PauseMilliseconds = 1000;

        /// <summary>
        /// T-states in a millisecond: "1 T state = (1/3500000)s".
        /// </summary>
        public const int TStatesPerMillisecond = 3500;

        /// <summary>
        /// T-states in a second, the clock all the tape files count in.
        /// </summary>
        public const int TStatesPerSecond = 3_500_000;

        /// <summary>
        /// Gives the number of pilot pulses the ROM saves in front of a block.
        /// </summary>
        /// <param name="flag">
        /// The first byte of the block.
        /// </param>
        /// <returns>
        /// 8063 for a flag below 128, 3223 otherwise.
        /// </returns>
        public static int PilotPulses(byte flag) => flag < 128 ? HeaderPilotPulses : DataPilotPulses;
    }
}
