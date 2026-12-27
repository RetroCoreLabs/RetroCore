//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;
using System.Text;

namespace RetroCore.Abstractions.Iec
{
    /// <summary>What a drive with its own program does now: where its head is, its motor and its lights.</summary>
    public sealed class IecDriveState
    {
        /// <summary>Gets the track the head is on, counted from 1; null when the drive has none to show or no disk.</summary>
        public int? Track { get; init; }

        /// <summary>Gets the side the head reads, 0 or 1; null for a drive with one side.</summary>
        public int? Side { get; init; }

        /// <summary>Gets whether the motor is on; null for a drive that does not switch it.</summary>
        public bool? MotorOn { get; init; }

        /// <summary>Gets whether the light that shows it is busy is lit.</summary>
        public bool LightOn { get; init; }

        /// <summary>Gets whether the light that shows an error is lit; null for a drive without one.</summary>
        public bool? ErrorLightOn { get; init; }

        /// <summary>Gives the state in words, e.g. <c>track 17, side 0, motor on, light on</c>.</summary>
        /// <returns>The words.</returns>
        public override string ToString()
        {
            StringBuilder words = new StringBuilder();
            if (Track.HasValue)
            {
                words.Append("track ").Append(Track.Value.ToString(CultureInfo.InvariantCulture)).Append(", ");
            }
            if (Side.HasValue)
            {
                words.Append("side ").Append(Side.Value.ToString(CultureInfo.InvariantCulture)).Append(", ");
            }
            if (MotorOn.HasValue)
            {
                words.Append(MotorOn.Value ? "motor on, " : "motor off, ");
            }
            words.Append(LightOn ? "light on" : "light off");
            if (ErrorLightOn.HasValue)
            {
                words.Append(ErrorLightOn.Value ? ", error light on" : ", error light off");
            }
            return words.ToString();
        }
    }
}
