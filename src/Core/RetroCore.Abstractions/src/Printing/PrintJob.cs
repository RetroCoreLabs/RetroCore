//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// What ended a print job.
    /// </summary>
    public enum PrintJobEnd
    {
        /// <summary>
        /// The job has not ended yet.
        /// </summary>
        NotEnded,

        /// <summary>
        /// The printer model said so (the plain text printer: a form feed).
        /// </summary>
        PrinterModel,

        /// <summary>
        /// The port was closed.
        /// </summary>
        PortClosed,

        /// <summary>
        /// No byte arrived for the printer's idle time.
        /// </summary>
        IdleTime,

        /// <summary>
        /// The printer was told to end it (its settings changed, or the machine stopped).
        /// </summary>
        Flushed,
    }

    /// <summary>
    /// One print job: the bytes and pages from its first byte to its end.
    /// </summary>
    public sealed class PrintJob
    {
        // ── Constructors ──

        /// <summary>
        /// Builds a job.
        /// </summary>
        /// <param name="machineName">
        /// The machine's id, for file names (for example <c>pcat486</c>).
        /// </param>
        /// <param name="printerName">
        /// The printer port's id, for file names (for example <c>parallel1</c>).
        /// </param>
        /// <param name="number">
        /// The job's number on this printer since it was built, from 1.
        /// </param>
        public PrintJob(string machineName, string printerName, int number)
        {
            MachineName = machineName ?? string.Empty;
            PrinterName = printerName ?? string.Empty;
            Number = number;
        }

        // ── Properties ──

        /// <summary>
        /// Gets the machine's id.
        /// </summary>
        public string MachineName { get; }

        /// <summary>
        /// Gets the printer port's id.
        /// </summary>
        public string PrinterName { get; }

        /// <summary>
        /// Gets the job's number on this printer since it was built, from 1.
        /// </summary>
        public int Number { get; }

        /// <summary>
        /// Gets the number of bytes the guest sent in the job so far.
        /// </summary>
        public long ByteCount { get; internal set; }

        /// <summary>
        /// Gets the number of pages the printer model finished in the job so far.
        /// </summary>
        public int PageCount { get; internal set; }

        /// <summary>
        /// Gets what ended the job.
        /// </summary>
        public PrintJobEnd EndedBy { get; internal set; }
    }
}
