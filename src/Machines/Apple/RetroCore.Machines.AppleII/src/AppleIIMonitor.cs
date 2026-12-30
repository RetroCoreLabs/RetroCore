//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// The monitor on the video plug: a colour monitor or a monochrome one. The machine sends the same
    /// signal to both and cannot tell which one it is.
    /// </summary>
    internal static class AppleIIMonitor
    {
        /// <summary>The name of the machine option.</summary>
        public const string Option = "monitor";

        /// <summary>A colour monitor, the default.</summary>
        public const string Color = "color";

        /// <summary>The choices of the option, in the form <c>MachineOption.Values</c> takes.</summary>
        public const string Values = Color + "|" + White + "|" + Green + "|" + Amber;

        /// <summary>What the settings window calls the choices.</summary>
        public const string Labels = Color + "=Colour|" + White + "=Black and white|" + Green + "=Green on black|" + Amber + "=Amber on black";

        /// <summary>What a lit dot looks like on a colour monitor and on a black-and-white one.</summary>
        public const uint WhiteDot = 0xFFFFFFFF;

        // The green is the one the Apple I display has. No Apple manual gives a value for a green or an
        // amber screen; the amber is a choice.
        private const uint GreenDot = 0xFF33FF33;
        private const uint AmberDot = 0xFFFFB000;

        private const string White = "white";
        private const string Green = "green";
        private const string Amber = "amber";

        /// <summary>The colour of a lit dot on a monitor.</summary>
        /// <param name="monitor">One of <see cref="Values"/>.</param>
        /// <returns>The colour, as 0xAARRGGBB.</returns>
        /// <exception cref="ArgumentException">There is no such monitor.</exception>
        public static uint LitDot(string monitor) => monitor switch
        {
            Color or White => WhiteDot,
            Green => GreenDot,
            Amber => AmberDot,
            _ => throw new ArgumentException("--" + Option + "=" + monitor + ": the monitor is " + Values.Replace("|", ", ") + "."),
        };
    }
}
