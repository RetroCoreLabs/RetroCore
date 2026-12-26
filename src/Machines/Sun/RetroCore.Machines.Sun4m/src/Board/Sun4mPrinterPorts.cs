//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Printing;
using RetroCore.Adapters.Console.Zilog;

namespace RetroCore.Machines.Sun4m
{
    /// <summary>
    /// The printer ports of a Sun-4m machine, as its printer lists hand them out: the parallel
    /// port on the DMA2 (when the machine has the part), then ttyb while it is set to printer.
    /// </summary>
    /// <remarks>
    /// One list for every Sun-4m machine, built on the shared <see cref="PrinterPortList"/>: it is
    /// built again when ttyb changes between terminal and printer.
    /// </remarks>
    public sealed class Sun4mPrinterPorts
    {
        // ── Fields ──

        private readonly Z8530PrinterPorts _serial;
        private readonly Sun4mParallelPrinter? _parallel;
        private readonly PrinterPortList _list;

        // ── Constructors ──

        /// <summary>
        /// Builds the lists.
        /// </summary>
        /// <param name="serial">
        /// The serial ports that can be set to printer.
        /// </param>
        /// <param name="parallel">
        /// The printer on the parallel port, or null on a machine without the DMA2 part.
        /// </param>
        public Sun4mPrinterPorts(Z8530PrinterPorts serial, Sun4mParallelPrinter? parallel)
        {
            _serial = serial;
            _parallel = parallel;
            _list = new PrinterPortList(Collect);
            _serial.PrintersChanged += _list.Changed;
        }

        // ── Events ──

        /// <summary>
        /// Raised when a port comes or goes.
        /// </summary>
        public event PrinterListChangedHandler? PrintersChanged
        {
            add => _list.PrintersChanged += value;
            remove => _list.PrintersChanged -= value;
        }

        // ── Properties ──

        /// <summary>
        /// Gets the printer ports, in a fixed order.
        /// </summary>
        public IReadOnlyList<PortPrinter> PrinterPorts => _list.PrinterPorts;

        /// <summary>
        /// Gets the same printers as printer devices.
        /// </summary>
        public IReadOnlyList<IPrinterDevice> Printers => _list.Printers;

        // ── Private methods ──

        private void Collect(List<PortPrinter> into)
        {
            if (_parallel != null)
            {
                into.Add(_parallel.Printer);
            }
            IReadOnlyList<PortPrinter> serial = _serial.PrinterPorts;
            for (int i = 0; i < serial.Count; i++)
            {
                into.Add(serial[i]);
            }
        }
    }
}
