//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// Where a printer's output goes: a raw byte file, a folder of PDF files, a drawn window. A
    /// printer (<see cref="PortPrinter"/>) can have several at once.
    /// </summary>
    /// <remarks>
    /// The printer calls the members in this order for every print job: <see cref="JobStarted"/>,
    /// then <see cref="ByteReceived"/> for every byte the guest sent and <see cref="PageDone"/> for
    /// every page the printer model finished, in the order they happen, then <see cref="JobDone"/>.
    /// Single-threaded: the machine's thread calls every member. An output that cannot write throws;
    /// the printer keeps the message (<see cref="PortPrinter.OutputProblems"/>) and goes on printing.
    /// </remarks>
    public interface IPrintOutput
    {
        /// <summary>
        /// Gets what the output is, in plain words, for lists (for example
        /// <c>PDF folder Printouts</c>).
        /// </summary>
        string Description { get; }

        /// <summary>
        /// A print job starts: the first byte of it is about to arrive.
        /// </summary>
        /// <param name="job">
        /// The job.
        /// </param>
        void JobStarted(PrintJob job);

        /// <summary>
        /// One byte of the job, exactly as the guest sent it.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        void ByteReceived(byte value);

        /// <summary>
        /// The printer model finished a page of the job.
        /// </summary>
        /// <param name="page">
        /// The page.
        /// </param>
        void PageDone(PrinterPage page);

        /// <summary>
        /// The job is over.
        /// </summary>
        /// <param name="job">
        /// The job.
        /// </param>
        void JobDone(PrintJob job);
    }
}
