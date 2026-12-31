//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// The four registers of <see cref="NDBusRackController"/>, by IOX number.
    /// </summary>
    /// <remarks>
    /// The card is in no document that was found. The texts say what <see cref="NDBusRackController"/> does.
    /// </remarks>
    public enum NDBusRackControllerRegister
    {
        /// <summary>
        /// The next character of a command text the card holds.
        /// </summary>
        [Description("The next character of a command text the card holds")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ReadData = 0,

        /// <summary>
        /// A word written here has no effect.
        /// </summary>
        [Description("A word written here has no effect")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteData = 1,

        /// <summary>
        /// Always 8, ready.
        /// </summary>
        [Description("Always 8, ready")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadStatus = 2,

        /// <summary>
        /// The word is kept and has no effect.
        /// </summary>
        [Description("The word is kept and has no effect")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteControl = 3,
    }
}
