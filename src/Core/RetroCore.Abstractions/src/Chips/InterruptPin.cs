//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// An interrupt output with no chip of its own behind it, such as the IRQ pin of an expansion
    /// port: the machine passes on what the plugged-in card does with <see cref="Set"/>.
    /// </summary>
    public sealed class InterruptPin : IInterruptSource
    {
        private bool _asserted;

        /// <inheritdoc/>
        public event InterruptLineChanged? OnInterruptChanged;

        /// <summary>
        /// Pulls the pin or lets it go. Setting it to what it already is does nothing.
        /// </summary>
        /// <param name="asserted">
        /// <see langword="true"/> to ask for an interrupt.
        /// </param>
        public void Set(bool asserted)
        {
            if (asserted == _asserted)
            {
                return;
            }
            _asserted = asserted;
            OnInterruptChanged?.Invoke(asserted);
        }
    }
}
