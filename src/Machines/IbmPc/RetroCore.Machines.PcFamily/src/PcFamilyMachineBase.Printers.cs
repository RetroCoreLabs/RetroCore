//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Printing;
using RetroCore.Devices.Isa;

namespace RetroCore.Machines.PcFamily
{
    /// <summary>
    /// The printers of a PC-family machine: one on the cable of each parallel printer adapter in a slot, and
    /// one on each serial port whose setting is <c>printer</c>.
    /// </summary>
    /// <remarks>
    /// The host's printer window and the CLI's print commands read <see cref="Printers"/>, the
    /// same way they read the printers of the other machines. A card taken out takes its printer
    /// out of the list; its text is kept with the card and is there again when it goes back in.
    /// </remarks>
    public abstract partial class PcFamilyMachineBase : IPrinterMachine, IPrinterPortMachine
    {
        // ── Fields ──

        // The printers of the cards in the slots and of the serial ports set to printer: the
        // shared list, read again after the cards or the serial settings change (hosts read it on
        // every frame to end idle print jobs). Built on first use: a field initializer cannot
        // hand over the instance method that collects the ports.
        private PrinterPortList? _printerList;

        // ── Events ──

        /// <inheritdoc/>
        public event PrinterListChangedHandler? PrintersChanged
        {
            add => PrinterList.PrintersChanged += value;
            remove => PrinterList.PrintersChanged -= value;
        }

        // ── Properties ──

        /// <inheritdoc/>
        /// <remarks>
        /// The same printers as <see cref="PrinterPorts"/>, in the same order.
        /// </remarks>
        public IReadOnlyList<IPrinterDevice> Printers => PrinterList.Printers;

        /// <inheritdoc/>
        /// <remarks>
        /// First, in slot order, the printer of each parallel printer adapter in a slot, port ids
        /// <c>parallel1</c>, <c>parallel2</c>... in the order the cards were built. Then, in line
        /// order, the printer of each fitted serial port set to <c>printer</c>, port id the
        /// port's console (<c>tty0</c> for COM1 ... <c>tty3</c> for COM4, then the lines of
        /// further serial cards and of FourPort cards).
        /// </remarks>
        public IReadOnlyList<PortPrinter> PrinterPorts => PrinterList.PrinterPorts;

        // The shared list, built on first use.
        private PrinterPortList PrinterList => _printerList ??= new PrinterPortList(CollectPrinterPorts);

        // ── Public methods ──

        /// <summary>
        /// Gets a parallel printer adapter the machine has built, fitted or not.
        /// </summary>
        /// <param name="index">
        /// The card's number, 0 for the first one built.
        /// </param>
        /// <returns>
        /// The card, or null when the machine has not built that many.
        /// </returns>
        public ParallelPrinterAdapterCard? ParallelCard(int index) => index >= 0 && index < _parallelCards.Count ? _parallelCards[index] : null;

        // ── Private methods ──

        // Builds the next parallel printer adapter with its printer, named for the printer window.
        private ParallelPrinterAdapterCard BuildParallelCard()
        {
            int number = _parallelCards.Count + 1;
            ParallelPrinterAdapterCard card = new ParallelPrinterAdapterCard("parallel" + number, "Parallel printer " + number);
            _parallelCards.Add(card);
            return card;
        }

        // Tells an open printer window that the list of printers may have changed.
        private void RaisePrintersChanged()
        {
            // The card list changed: a job in progress on any printer ends now, so a printer whose
            // card was taken out still writes its PDF and raw file.
            for (int i = 0; i < _parallelCards.Count; i++)
            {
                _parallelCards[i].Printer.Capture.Flush();
            }
            for (int line = 0; line < MaxSerialLines; line++)
            {
                if (_serialLines[line] is PcSerialLine serial && serial.PrinterAttached)
                {
                    serial.Printer.Flush();
                }
            }
            PrinterList.Changed();
        }

        // Tells an open printer window that a serial port's printer came onto or left its line
        // (the port's setting changed to or from printer). Leaving the line already ended that
        // printer's job; the other printers keep theirs.
        private void RaiseSerialPrintersChanged()
        {
            PrinterList.Changed();
        }

        /// <summary>
        /// Adds the controller ports the machine has now: joystick A and joystick B while a card
        /// with a game port is in a slot, none otherwise.
        /// </summary>
        /// <param name="into">
        /// The list the ports are added to.
        /// </param>
        protected override void CollectControllerPorts(List<ControllerPort> into)
        {
            base.CollectControllerPorts(into);
            if (AnyGamePortFitted())
            {
                into.Add(_joystickA);
                into.Add(_joystickB);
            }
        }

        // The printers the machine has now: one per parallel printer card in a slot, in slot
        // order, then one per fitted serial port set to printer, in line order. Machine-specific:
        // which cards and lines carry a printer.
        private void CollectPrinterPorts(List<PortPrinter> into)
        {
            for (int slot = 1; slot <= _isa.SlotCount; slot++)
            {
                if (_isa.CardIn(slot) is ParallelPrinterAdapterCard card)
                {
                    into.Add(card.Printer.Capture);
                }
            }
            for (int line = 0; line < MaxSerialLines; line++)
            {
                PcSerialLine? serial = _serialLines[line];
                if (serial != null && serial.PrinterAttached && SerialLineFitted(line))
                {
                    into.Add(serial.Printer);
                }
            }
        }
    }
}
