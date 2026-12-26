//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.MacClassic
{
    /// <summary>
    /// The compact Macintosh's disk-speed pulse generator: the part of the board logic (the
    /// PWM PAL on the 128K/512K/Plus, the BBU on the SE) that reads the low byte of one
    /// sound-buffer word per scan line and turns it into the pulse train that powers a 400K
    /// drive's spindle motor.
    /// </summary>
    /// <remarks>
    /// <para><b>What the ROM writes</b></para>
    /// Read from the Macintosh 128K ROM (routine at ROM offset <c>$1C12</c>, called with the
    /// speed value S in D2, 0 to 399): S is turned into <c>n = (399 - S) / 10</c> whole steps
    /// and a remainder <c>r</c>. A six-bit shift register seeded with 11 is stepped n times
    /// (<c>next = (v shifted right 1) OR ((bit0(v) XOR bit1(v)) shifted left 5)</c>); the code
    /// after n steps and the code after n - 1 steps are written into the 370 low bytes in groups
    /// of ten, r of each ten taking the next code, so the frame average sits r tenths between
    /// the two steps. The same bytes go to the alternate buffer. Inside Macintosh III ("The
    /// Sound Generator") names the low byte as the disk speed and warns against touching it; the
    /// Guide (chapter 2, "Disk-speed control") says the pulse width follows the byte and the
    /// motor's inertia integrates the pulses.
    /// <para><b>What this does</b></para>
    /// The hardware counts in the same shift-register order, so a code means "this many steps
    /// from the seed". This class maps each code back to its step count and averages the 370
    /// values of a frame; the drive turns the average into a speed (see
    /// <c>SWIM1Controller.SetSpeedControlLevel</c>). A code that is not in the sequence (the
    /// shift register never reaches 0, and RAM holds anything at power-on) counts as
    /// <see cref="StepsForUnknownCode"/>, below the ROM's slowest setting.
    /// </remarks>
    public sealed class MacDiskSpeedControl
    {
        /// <summary>Sound-buffer words per video frame, one per scan line.</summary>
        public const int WordsPerFrame = 370;

        /// <summary>The shift register's seed, the code the ROM writes for S = 399 (fastest).</summary>
        public const byte SeedCode = 11;

        /// <summary>Step count given to a byte that is not a code of the sequence.</summary>
        public const int StepsForUnknownCode = 40;

        /// <summary>Marker in <see cref="StepsForCode"/> for a byte that is not in the sequence.</summary>
        private const byte NotACode = 0xFF;

        /// <summary>Step count for each six-bit code; built once from the shift-register rule.</summary>
        private static readonly byte[] StepsForCode = BuildStepTable();

        private long _stepSum;
        private int _wordsThisFrame;

        /// <summary>
        /// The average step count of the last completed frame; 40 until a frame has completed.
        /// </summary>
        public double LastFrameAverageSteps { get; private set; } = StepsForUnknownCode;

        /// <summary>
        /// The step count a single sound-buffer low byte stands for.
        /// </summary>
        /// <param name="code">
        /// The low byte of a sound-buffer word.
        /// </param>
        /// <returns>
        /// Steps from the seed (0 to 62), or <see cref="StepsForUnknownCode"/> for a byte that
        /// is not in the sequence.
        /// </returns>
        public static int StepsFor(byte code)
        {
            byte steps = StepsForCode[code & 0x3F];
            return steps == NotACode ? StepsForUnknownCode : steps;
        }

        /// <summary>
        /// The code the shift register holds after the given number of steps from the seed:
        /// what the ROM writes for a whole step count.
        /// </summary>
        /// <param name="steps">
        /// Steps from the seed, 0 to 62.
        /// </param>
        /// <returns>
        /// The six-bit code.
        /// </returns>
        public static byte CodeForSteps(int steps)
        {
            byte v = SeedCode;
            for (int i = 0; i < steps; i++) v = Next(v);
            return v;
        }

        /// <summary>
        /// Take the low byte of the sound-buffer word read for one scan line.
        /// </summary>
        /// <param name="code">
        /// The low byte of the word.
        /// </param>
        /// <returns>
        /// True when this byte completed a frame, so <see cref="LastFrameAverageSteps"/> is new.
        /// </returns>
        public bool AddScanLineCode(byte code)
        {
            _stepSum += StepsFor(code);
            _wordsThisFrame++;
            if (_wordsThisFrame < WordsPerFrame) return false;
            LastFrameAverageSteps = (double)_stepSum / WordsPerFrame;
            _stepSum = 0;
            _wordsThisFrame = 0;
            return true;
        }

        /// <summary>
        /// Forget a partly read frame (after a reset).
        /// </summary>
        public void Reset()
        {
            _stepSum = 0;
            _wordsThisFrame = 0;
            LastFrameAverageSteps = StepsForUnknownCode;
        }

        // The ROM's step: shift right, feed back bit0 XOR bit1 into bit 5 (ROM offset $1C28-$1C36).
        private static byte Next(byte v)
        {
            int feedback = (v ^ (v >> 1)) & 1;
            return (byte)(((v >> 1) & 0x1F) | (feedback << 5));
        }

        private static byte[] BuildStepTable()
        {
            byte[] table = new byte[64];
            for (int i = 0; i < table.Length; i++) table[i] = NotACode;
            byte v = SeedCode;
            for (int steps = 0; steps < 63; steps++)
            {
                if (table[v] == NotACode) table[v] = (byte)steps;
                v = Next(v);
            }
            return table;
        }
    }
}
