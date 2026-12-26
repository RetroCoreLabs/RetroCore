//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// Adds the printer ports a machine has now to a list, in the machine's fixed order.
    /// </summary>
    /// <param name="into">
    /// The list the ports are added to; it is empty when the call starts.
    /// </param>
    public delegate void PrinterPortCollector(List<PortPrinter> into);

    /// <summary>
    /// The list of printer ports a machine hands out as its <see cref="IPrinterPortMachine"/> and
    /// <see cref="IPrinterMachine"/>: the same printers in both lists, in the same order, and the
    /// event that tells an open window the list changed.
    /// </summary>
    /// <remarks>
    /// <para>Every machine with a printer port keeps one of these, so no machine builds its own
    /// copy of the two lists. A machine whose ports never change (the Dragon, the TDV-2215) builds
    /// it from the ports; a machine whose ports come and go (a PC/AT card, a serial port set to
    /// printer, an IEC printer attached) builds it from a <see cref="PrinterPortCollector"/> and
    /// calls <see cref="Changed"/> when they may have changed.</para>
    /// <para>The <see cref="IPrinterMachine.Printers"/> list holds the <see cref="PortPrinter"/>
    /// objects themselves, so the printer window can draw their pages
    /// (<see cref="PortPrinter.PagesChanged"/>) on every machine.</para>
    /// <para>Single-threaded: the machine's thread changes the list; hosts read it.</para>
    /// </remarks>
    public sealed class PrinterPortList
    {
        // ── Fields ──

        private readonly PrinterPortCollector? _collect;

        // The lists handed out, kept until Changed (hosts read them on every frame to end idle
        // print jobs, so they are not built again on every read).
        private PortPrinter[]? _ports;
        private IPrinterDevice[]? _printers;

        // ── Events ──

        /// <summary>
        /// Raised after <see cref="Changed"/>, so an open printer window or configuration window
        /// reads the lists again. Never raised for a fixed list.
        /// </summary>
        public event PrinterListChangedHandler? PrintersChanged;

        // ── Constructors ──

        /// <summary>
        /// Builds a list that never changes: the ports a machine always has.
        /// </summary>
        /// <param name="ports">
        /// The ports, in the order they are listed; none for a machine variant without one.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="ports"/> or one of its ports is null.
        /// </exception>
        public PrinterPortList(params PortPrinter[] ports)
        {
            if (ports == null) throw new ArgumentNullException(nameof(ports));
            PortPrinter[] copy = new PortPrinter[ports.Length];
            for (int i = 0; i < ports.Length; i++)
            {
                copy[i] = ports[i] ?? throw new ArgumentNullException(nameof(ports));
            }
            Keep(copy);
        }

        /// <summary>
        /// Builds a list read from the machine: the collector is asked for the ports the first time
        /// they are read, and again after each <see cref="Changed"/>.
        /// </summary>
        /// <param name="collect">
        /// Adds the ports the machine has now.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="collect"/> is null.
        /// </exception>
        public PrinterPortList(PrinterPortCollector collect)
        {
            _collect = collect ?? throw new ArgumentNullException(nameof(collect));
        }

        // ── Properties ──

        /// <summary>
        /// Gets the printer ports the machine has now, for <see cref="IPrinterPortMachine.PrinterPorts"/>.
        /// </summary>
        public IReadOnlyList<PortPrinter> PrinterPorts
        {
            get
            {
                Build();
                return _ports!;
            }
        }

        /// <summary>
        /// Gets the same printers as <see cref="PrinterPorts"/>, in the same order, for
        /// <see cref="IPrinterMachine.Printers"/>.
        /// </summary>
        public IReadOnlyList<IPrinterDevice> Printers
        {
            get
            {
                Build();
                return _printers!;
            }
        }

        // ── Public methods ──

        /// <summary>
        /// Says the ports may have changed: the lists are read again from the collector next time,
        /// and <see cref="PrintersChanged"/> is raised.
        /// </summary>
        public void Changed()
        {
            if (_collect != null)
            {
                _ports = null;
                _printers = null;
            }
            PrintersChanged?.Invoke();
        }

        // ── Private methods ──

        // Reads the ports from the collector when they are not kept.
        private void Build()
        {
            if (_ports != null)
            {
                return;
            }
            List<PortPrinter> list = new List<PortPrinter>();
            _collect!(list);
            Keep(list.ToArray());
        }

        // Keeps the ports and the same objects as printer devices.
        private void Keep(PortPrinter[] ports)
        {
            IPrinterDevice[] printers = new IPrinterDevice[ports.Length];
            for (int i = 0; i < ports.Length; i++)
            {
                printers[i] = ports[i];
            }
            _ports = ports;
            _printers = printers;
        }
    }
}
