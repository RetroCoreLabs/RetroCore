//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Desktop
{
    /// <summary>
    /// The one way a window changes the running machine: on the machine's thread, through the engine.
    /// </summary>
    internal static class MachineChange
    {
        /// <summary>
        /// Makes a change and gives its result.
        /// </summary>
        /// <param name="invoke">
        /// The engine's Invoke, which returns when the change is made; <c>null</c> when there is no engine
        /// (a window made by a test): the change is made on the caller's thread.
        /// </param>
        /// <param name="change">
        /// The change, giving whether the machine took it.
        /// </param>
        /// <returns>
        /// What the change gave.
        /// </returns>
        public static bool Run(Action<Action>? invoke, Func<bool> change)
        {
            if (invoke == null) return change();
            bool result = false;
            invoke(() => result = change());
            return result;
        }
    }
}
