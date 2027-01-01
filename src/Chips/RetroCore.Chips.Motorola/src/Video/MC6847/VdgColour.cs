//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Motorola.Video.MC6847
{
    /// <summary>
    /// The machine setting "Colour" of a machine with an MC6847: how far the colour knob of its television is
    /// turned up. Every such machine declares the same option with these texts and hands its options to
    /// <see cref="Apply"/>.
    /// </summary>
    /// <remarks>
    /// The chip's colours are worked out from the voltages in its data sheet. The setting scales the two colour
    /// signals before they become red, green and blue (<see cref="MC6847VDG.ColourStrength"/>); the brightness
    /// of a colour stays as it is.
    /// </remarks>
    public static class VdgColour
    {
        /// <summary>
        /// The name of the machine option.
        /// </summary>
        public const string Option = "colour";

        /// <summary>
        /// The colours as the chip's signal gives them, the default.
        /// </summary>
        public const string Full = "full";

        /// <summary>
        /// A softer picture: the colour turned down to <see cref="SoftStrength"/>.
        /// </summary>
        public const string Soft = "soft";

        /// <summary>
        /// The colour turned off: greys, as on a black-and-white television.
        /// </summary>
        public const string None = "none";

        /// <summary>
        /// The choices of the option, in the form <c>MachineOption.Values</c> takes.
        /// </summary>
        public const string Values = Full + "|" + Soft + "|" + None;

        /// <summary>
        /// What the settings window calls the choices.
        /// </summary>
        public const string Labels = Full + "=As the chip gives it|" + Soft + "=Soft|" + None + "=Black and white";

        /// <summary>
        /// What the settings window says about each choice.
        /// </summary>
        public const string ValueDescriptions =
            Full + "=The colours worked out from the voltages in Motorola's data sheet|"
            + Soft + "=The same colours with the colour turned down to half, as with the colour knob of a television|"
            + None + "=The colour turned off: greys with the brightness of the colours";

        /// <summary>
        /// What the settings window says about the option.
        /// </summary>
        public const string Description =
            "How strong the colours of the picture are, as the colour knob of a television sets it. It can be changed while the machine runs. In an .ini script: --args \"--colour=soft\".";

        /// <summary>
        /// The colour strength of <see cref="Full"/>: the chip's own signal.
        /// </summary>
        public const double FullStrength = 1.0;

        /// <summary>
        /// The colour strength of <see cref="Soft"/>.
        /// </summary>
        /// <remarks>
        /// CHOICE: no document gives a value for a softer picture. Half was picked. At full strength the signal
        /// asks for more than full light or less than none in two of the three parts of green, magenta and
        /// orange, and the picture tube cuts that off; at half only yellow and magenta are cut, in one part each.
        /// </remarks>
        public const double SoftStrength = 0.5;

        /// <summary>
        /// The colour strength of <see cref="None"/>.
        /// </summary>
        public const double NoStrength = 0.0;

        private const string Argument = "--" + Option + "=";

        /// <summary>
        /// Gives the colour strength of a choice.
        /// </summary>
        /// <param name="choice">
        /// One of <see cref="Values"/>, in capital or small letters.
        /// </param>
        /// <returns>
        /// The strength for <see cref="MC6847VDG.ColourStrength"/>.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// There is no such choice.
        /// </exception>
        public static double Strength(string choice)
        {
            if (string.Equals(choice, Full, StringComparison.OrdinalIgnoreCase)) return FullStrength;
            if (string.Equals(choice, Soft, StringComparison.OrdinalIgnoreCase)) return SoftStrength;
            if (string.Equals(choice, None, StringComparison.OrdinalIgnoreCase)) return NoStrength;
            throw new ArgumentException(Argument + choice + ": the colour is " + Full + ", " + Soft + " or " + None + ".");
        }

        /// <summary>
        /// Sets the colour strength of a chip from a machine's options. Without the option in
        /// <paramref name="args"/> the chip keeps the strength it has.
        /// </summary>
        /// <param name="chip">
        /// The machine's video chip.
        /// </param>
        /// <param name="args">
        /// The machine's options, the colour as <c>--colour=soft</c>. The last one counts.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="chip"/> is null.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// The option names a choice that is not there. The chip is then left as it was.
        /// </exception>
        public static void Apply(MC6847VDG chip, string[]? args)
        {
            ArgumentNullException.ThrowIfNull(chip);
            if (args == null) return;

            bool given = false;
            double strength = 0.0;
            for (int i = 0; i < args.Length; i++)
            {
                string? argument = args[i];
                if (argument == null || !argument.StartsWith(Argument, StringComparison.OrdinalIgnoreCase)) continue;
                strength = Strength(argument.Substring(Argument.Length).Trim());
                given = true;
            }

            if (given) chip.ColourStrength = strength;
        }
    }
}
