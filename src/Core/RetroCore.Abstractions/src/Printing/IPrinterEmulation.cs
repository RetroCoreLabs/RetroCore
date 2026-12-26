//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// Raised when a printer model has finished a page.
    /// </summary>
    /// <param name="page">
    /// The finished page.
    /// </param>
    public delegate void PrinterPageDoneHandler(PrinterPage page);

    /// <summary>
    /// Raised when a printer model has finished a print job.
    /// </summary>
    public delegate void PrinterJobDoneHandler();

    /// <summary>
    /// A printer model: turns the bytes a guest sends into pages, in the one page shape every
    /// output reads (<see cref="PrinterPage"/>).
    /// </summary>
    /// <remarks>
    /// <para>A model is one printer language: a plain text printer, a Commodore MPS-803, an Epson
    /// dot-matrix, an HP LaserJet. It is built from the maker's manual, with page citations; what the
    /// manual leaves open fails loudly or is written down as a reading.</para>
    /// <para>A model is found by its <see cref="PrinterModelAttribute"/> (the way ISA cards are found
    /// by theirs) and must have a public constructor without arguments.</para>
    /// <para><b>Pages and jobs.</b> The model raises <see cref="PageDone"/> when a page is full or
    /// ejected, and <see cref="JobDone"/> when its own language says the job is over (the plain text
    /// printer: a form feed). The printer it sits in (<see cref="PortPrinter"/>) also ends a job from
    /// outside, when the port is closed or the printer has been idle, by calling
    /// <see cref="EndJob"/>.</para>
    /// <para><b>The text view.</b> Through <see cref="IPrinterDevice"/> every model also keeps its
    /// output as text lines, which the printer window's Text tab and the <c>machine.print.*</c>
    /// commands show; the window's Pages tab draws the pages.</para>
    /// <para>Single-threaded: the machine's thread calls every member.</para>
    /// </remarks>
    public interface IPrinterEmulation : IPrinterDevice
    {
        /// <summary>
        /// Raised when a page is finished.
        /// </summary>
        event PrinterPageDoneHandler PageDone;

        /// <summary>
        /// Raised when a print job is finished, after the <see cref="PageDone"/> of its last page.
        /// </summary>
        event PrinterJobDoneHandler JobDone;

        /// <summary>
        /// Gets the page being printed now, or null when no page is started.
        /// </summary>
        PrinterPage? PageInProgress { get; }

        /// <summary>
        /// Takes one byte the guest sent.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        void Receive(byte value);

        /// <summary>
        /// Ends the print job from outside: prints what is still held, finishes the page in
        /// progress when anything is on it (<see cref="PageDone"/>), then raises
        /// <see cref="JobDone"/>.
        /// </summary>
        void EndJob();
    }
}
