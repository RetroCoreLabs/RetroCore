//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// Thrown when a guest or a setting reaches a part of the AST FourPort (Async Cluster Adapter)
    /// that no source found describes, so the card cannot say what the real board would do.
    /// </summary>
    /// <remarks>
    /// It is an <see cref="InvalidOperationException"/> so the PC/AT card list reports it as a
    /// card that could not be fitted, in plain words, when it comes from a jumper setting. Each
    /// case is listed in Nuget/BUGS.md ("AST FourPort").
    /// </remarks>
    public sealed class AstFourPortNotModeledException : InvalidOperationException
    {
        /// <summary>
        /// Builds the exception with a message that says what is not modelled and why.
        /// </summary>
        /// <param name="what">
        /// What the guest or the setting asked for, and what is missing from the sources.
        /// </param>
        public AstFourPortNotModeledException(string what)
            : base("AST FourPort: not modeled yet: " + what)
        {
        }
    }
}
