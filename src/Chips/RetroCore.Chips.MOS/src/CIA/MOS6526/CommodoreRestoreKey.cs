//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    /// <summary>
    /// The RESTORE key of the Commodore 64 and 128. It is not in the keyboard matrix: it pulls the NMI line
    /// of the processor, which CIA 2 is on too.
    /// </summary>
    /// <remarks>
    /// The processor reacts to the line going low, not to its level, so one press gives one NMI however
    /// long the key is down. The line is let go at once here; how long a real key holds it is not
    /// measured. A key that never let go would give an NMI the first time only.
    /// </remarks>
    public sealed class CommodoreRestoreKey : IInterruptSource
    {
        private bool _isDown;

        /// <inheritdoc/>
        public event InterruptLineChanged? OnInterruptChanged;

        /// <summary>The key goes down. The repeats a host sends while it stays down do nothing.</summary>
        public void Press()
        {
            if (_isDown)
            {
                return;
            }
            _isDown = true;
            OnInterruptChanged?.Invoke(true);
            OnInterruptChanged?.Invoke(false);
        }

        /// <summary>The key comes up.</summary>
        public void Release() => _isDown = false;
    }
}
