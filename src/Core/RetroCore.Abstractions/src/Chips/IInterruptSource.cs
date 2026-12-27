//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Raised when a chip starts or stops pulling its interrupt output.
    /// </summary>
    /// <param name="asserted">
    /// <see langword="true"/> = the chip asks for an interrupt; <see langword="false"/> = it has let go.
    /// This is the meaning of the pin, not its voltage.
    /// </param>
    public delegate void InterruptLineChanged(bool asserted);

    /// <summary>
    /// A part with an interrupt output that a machine connects to the processor, in the fluent chain:
    /// <c>.Interrupts().Irq(cia1, vic).Nmi(cia2)</c>.
    /// </summary>
    public interface IInterruptSource
    {
        /// <summary>
        /// Raised when the interrupt output changes, and only then.
        /// </summary>
        event InterruptLineChanged? OnInterruptChanged;
    }
}
