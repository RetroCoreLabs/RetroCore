//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// One labelled fact about a cartridge, such as its hardware type or the socket it sits in.
    /// </summary>
    /// <remarks>
    /// A machine fills these from what it actually parsed or wired when the cartridge went in, so a
    /// host can show them without knowing any machine's cartridge format. The label and value are
    /// plain display text.
    /// </remarks>
    public readonly struct CartridgeDetail
    {
        /// <summary>
        /// The short label, for example <c>Hardware type</c>.
        /// </summary>
        public readonly string Label;

        /// <summary>
        /// The value shown beside the label, for example <c>5 (Ocean)</c>.
        /// </summary>
        public readonly string Value;

        /// <summary>
        /// Initializes a new <see cref="CartridgeDetail"/>.
        /// </summary>
        /// <param name="label">
        /// The short label.
        /// </param>
        /// <param name="value">
        /// The value shown beside the label.
        /// </param>
        public CartridgeDetail(string label, string value)
        {
            Label = label;
            Value = value;
        }
    }
}
