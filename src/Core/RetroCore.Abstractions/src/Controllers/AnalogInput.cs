//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Controllers
{
    /// <summary>
    /// The one place a stick position becomes an electrical value: the resistance of a
    /// potentiometer, the voltage on its wiper, the time a timer runs for that resistance, and the
    /// count a converter gives for that voltage. Every machine with an analog controller port uses
    /// these, so no machine has its own scaling.
    /// </summary>
    /// <remarks>
    /// <para>A stick position follows the sign rule of <see cref="ControllerPortState"/>: -32768
    /// is one end of the potentiometer's travel and +32767 the other, in a straight line. Which
    /// end of the travel is which end of the stick is a fact about each machine, so the machine
    /// says what it has at each end (<c>atMinimum</c>, <c>atMaximum</c>).</para>
    /// <para>Whole numbers only (ohms, microvolts, picofarads, nanoseconds), so a value never
    /// passes through a host floating-point type.</para>
    /// </remarks>
    public static class AnalogInput
    {
        // ── Constants ──

        /// <summary>
        /// The whole travel of a stick in steps: from -32768 (step 0) to +32767 (step 65535).
        /// </summary>
        public const long FullTravel = 65535;

        // ── Public methods ──

        /// <summary>
        /// Gets how far along its travel a stick is.
        /// </summary>
        /// <param name="axis">
        /// The stick position, -32768 to +32767.
        /// </param>
        /// <returns>
        /// 0 for -32768 to <see cref="FullTravel"/> for +32767.
        /// </returns>
        public static long Travel(short axis)
        {
            return axis + 32768L;
        }

        /// <summary>
        /// Gets the value a stick position gives on a straight line between two ends.
        /// </summary>
        /// <param name="axis">
        /// The stick position, -32768 to +32767.
        /// </param>
        /// <param name="atMinimum">
        /// The value at -32768.
        /// </param>
        /// <param name="atMaximum">
        /// The value at +32767 (may be below <paramref name="atMinimum"/>).
        /// </param>
        /// <returns>
        /// The value, rounded towards <paramref name="atMinimum"/>.
        /// </returns>
        public static long Scale(short axis, long atMinimum, long atMaximum)
        {
            return atMinimum + (Travel(axis) * (atMaximum - atMinimum) / FullTravel);
        }

        /// <summary>
        /// Gets the resistance of a potentiometer at a stick position.
        /// </summary>
        /// <param name="axis">
        /// The stick position, -32768 to +32767.
        /// </param>
        /// <param name="ohmsAtMinimum">
        /// The resistance at -32768.
        /// </param>
        /// <param name="ohmsAtMaximum">
        /// The resistance at +32767.
        /// </param>
        /// <returns>
        /// The resistance in ohms.
        /// </returns>
        public static long Ohms(short axis, long ohmsAtMinimum, long ohmsAtMaximum)
        {
            return Scale(axis, ohmsAtMinimum, ohmsAtMaximum);
        }

        /// <summary>
        /// Gets the voltage on a potentiometer's wiper at a stick position, for a potentiometer
        /// wired across two voltages.
        /// </summary>
        /// <param name="axis">
        /// The stick position, -32768 to +32767.
        /// </param>
        /// <param name="microvoltsAtMinimum">
        /// The voltage at -32768, in microvolts.
        /// </param>
        /// <param name="microvoltsAtMaximum">
        /// The voltage at +32767, in microvolts.
        /// </param>
        /// <returns>
        /// The wiper voltage in microvolts.
        /// </returns>
        public static long Microvolts(short axis, long microvoltsAtMinimum, long microvoltsAtMaximum)
        {
            return Scale(axis, microvoltsAtMinimum, microvoltsAtMaximum);
        }

        /// <summary>
        /// Gets the stick position that is a given part of the way along its travel, for a source
        /// that is not a stick (a host mouse pointer across a screen).
        /// </summary>
        /// <param name="part">
        /// How far along, 0 to <paramref name="whole"/>.
        /// </param>
        /// <param name="whole">
        /// The whole way, above 0.
        /// </param>
        /// <returns>
        /// -32768 for 0 to +32767 for <paramref name="whole"/>.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="whole"/> is 0 or below.
        /// </exception>
        public static short Position(long part, long whole)
        {
            if (whole <= 0) throw new ArgumentOutOfRangeException(nameof(whole), whole, "The whole way must be above 0.");
            if (part < 0) part = 0;
            if (part > whole) part = whole;
            return (short)((part * FullTravel / whole) - 32768L);
        }

        /// <summary>
        /// Gets how long a resistor-capacitor timer runs: <c>factor x (r + series) x C</c>, the
        /// form of the 555 family of timers.
        /// </summary>
        /// <param name="ohms">
        /// The resistance on the input, 0 or more.
        /// </param>
        /// <param name="seriesOhms">
        /// A fixed resistance in series with the input, 0 or more.
        /// </param>
        /// <param name="picofarads">
        /// The timing capacitor, in picofarads.
        /// </param>
        /// <param name="factorThousandths">
        /// The timer's factor, in thousandths (1000 for t = RC, 1100 for t = 1.1 RC).
        /// </param>
        /// <returns>
        /// The time in nanoseconds, rounded down.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when a resistance is below 0.
        /// </exception>
        public static long TimerNanoseconds(long ohms, long seriesOhms, long picofarads, long factorThousandths)
        {
            if (ohms < 0) throw new ArgumentOutOfRangeException(nameof(ohms), ohms, "A resistance is 0 or more.");
            if (seriesOhms < 0) throw new ArgumentOutOfRangeException(nameof(seriesOhms), seriesOhms, "A resistance is 0 or more.");
            // ohms x picofarads is picoseconds; the factor is in thousandths, and 1000 ps is 1 ns.
            return (ohms + seriesOhms) * picofarads * factorThousandths / 1_000_000L;
        }

        /// <summary>
        /// Gets the count a converter gives for a voltage: the voltage as a part of the reference,
        /// times the converter's number of steps.
        /// </summary>
        /// <param name="microvolts">
        /// The voltage on the input, in microvolts.
        /// </param>
        /// <param name="referenceMicrovolts">
        /// The voltage that gives the full count, in microvolts, above 0.
        /// </param>
        /// <param name="steps">
        /// The number of counts (4096 for a 12-bit converter).
        /// </param>
        /// <returns>
        /// 0 to <paramref name="steps"/> - 1, rounded down; a voltage at or past the reference
        /// gives the highest count, a voltage below 0 gives 0.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="referenceMicrovolts"/> or <paramref name="steps"/> is 0 or
        /// below.
        /// </exception>
        public static long Digitise(long microvolts, long referenceMicrovolts, long steps)
        {
            if (referenceMicrovolts <= 0) throw new ArgumentOutOfRangeException(nameof(referenceMicrovolts), referenceMicrovolts, "The reference must be above 0.");
            if (steps <= 0) throw new ArgumentOutOfRangeException(nameof(steps), steps, "A converter has 1 step or more.");
            if (microvolts <= 0) return 0;
            long count = microvolts * steps / referenceMicrovolts;
            return count >= steps ? steps - 1 : count;
        }
    }
}
