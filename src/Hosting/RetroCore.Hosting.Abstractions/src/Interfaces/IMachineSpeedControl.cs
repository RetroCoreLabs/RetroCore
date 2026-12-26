//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Hosting.Abstractions
{
    /// <summary>
    /// Optional host capability: run the attached machine at its rated clock, faster or slower by
    /// a percentage, or as fast as the host can go.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A host's run loop normally gives the machine one sixtieth of its rated clock per frame and
    /// then waits out the rest of the frame, so a 10 MHz machine runs at 10 MHz. At full speed the
    /// loop stops waiting: it keeps running the machine for the whole frame and only stops to draw
    /// the screen. The machine itself is not changed - a guest that counts time in CPU cycles sees
    /// the same time either way; only the wall clock passes faster or slower against it.
    /// </para>
    /// <para>
    /// Sound is not kept in time at full speed: the machine makes samples faster than the sound
    /// card plays them, and the extra ones are dropped.
    /// </para>
    /// <para>
    /// The speed setting is a percentage of the rated clock, 100 by default. At 200 % the loop
    /// gives a 1 MHz machine two million cycles a second. Full speed is a separate switch on top
    /// of it: switching full speed off goes back to the percentage.
    /// </para>
    /// <para>
    /// A host implements this on the same object it registers as <see cref="IMachineRunControl"/>;
    /// <c>machine.speed</c> finds it there.
    /// </para>
    /// </remarks>
    public interface IMachineSpeedControl
    {
        /// <summary>
        /// Gets a value indicating whether the host runs the machine as fast as it can.
        /// </summary>
        /// <value>
        /// <see langword="true"/> at full speed; <see langword="false"/> at the machine's rated clock.
        /// </value>
        bool IsFullSpeed { get; }

        /// <summary>
        /// Switches between the machine's rated clock and full speed.
        /// </summary>
        /// <param name="fullSpeed">
        /// <see langword="true"/> to run as fast as the host can; <see langword="false"/> for the rated clock.
        /// </param>
        void SetFullSpeed(bool fullSpeed);

        /// <summary>
        /// Gets the speed setting, in percent of the machine's rated clock.
        /// </summary>
        /// <value>
        /// 100 for the real machine's speed.
        /// </value>
        int SpeedPercent { get; }

        /// <summary>
        /// Gets the attached machine's rated clock, the speed the real hardware ran at.
        /// </summary>
        /// <value>
        /// Hertz, or 0 when no machine is attached or it declares no clock.
        /// </value>
        double RatedClockHz { get; }

        /// <summary>
        /// Sets the speed, in percent of the machine's rated clock.
        /// </summary>
        /// <param name="percent">
        /// The wanted speed; the host clamps it to its allowed range (10 to 1000 in both hosts).
        /// </param>
        void SetSpeedPercent(int percent);
    }
}
