//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Input
{
    /// <summary>
    /// A PC key, with the modifiers held with it, that presses a key of the emulated keyboard.
    /// </summary>
    /// <remarks>
    /// A <see cref="KeyDefinition"/> lists the PC keys that press it in
    /// <see cref="KeyDefinition.PcKeys"/>, so a machine's keyboard is described by one list: where
    /// each key sits, what it sends, and which PC keys press it. The hosts look a PC key up in that
    /// list (<see cref="KeyboardLayout.ClaimsPcKey"/>) instead of making a fixed choice for every
    /// machine.
    /// </remarks>
    public readonly struct PcKey
    {
        /// <summary>
        /// The PC key.
        /// </summary>
        public readonly HostKey Key;

        /// <summary>
        /// The modifiers held with it; <see cref="KeyModifiers.None"/> for the key on its own.
        /// </summary>
        public readonly KeyModifiers Modifiers;

        /// <summary>
        /// Initializes a new <see cref="PcKey"/>.
        /// </summary>
        /// <param name="key">
        /// The PC key.
        /// </param>
        /// <param name="modifiers">
        /// The modifiers held with it.
        /// </param>
        public PcKey(HostKey key, KeyModifiers modifiers = KeyModifiers.None)
        {
            Key = key;
            Modifiers = modifiers;
        }
    }
}
