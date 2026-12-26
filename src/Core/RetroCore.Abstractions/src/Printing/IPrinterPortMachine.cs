//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// A machine whose printer ports can be set up: which printer model is on each, and where its
    /// output goes.
    /// </summary>
    /// <remarks>
    /// The configuration window and the <c>machine.print.setup</c> command work through this
    /// interface and <see cref="PrinterPortSettings"/> only, so every front end sets printers the
    /// same way. Hosts also call <see cref="PortPrinter.CheckIdle"/> on every port, on the machine's
    /// thread, so an idle print job ends.
    /// </remarks>
    public interface IPrinterPortMachine
    {
        /// <summary>
        /// Gets the printer ports the machine has now, in a fixed order (for the PC/AT: one per
        /// parallel printer adapter in a slot, in slot order).
        /// </summary>
        IReadOnlyList<PortPrinter> PrinterPorts { get; }
    }
}
