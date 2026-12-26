//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Abstractions.Printing
{
    /// <summary>Named delegate raised when a printer device finishes a line of text.</summary>
    /// <param name="line">The completed line (without the terminating newline).</param>
    public delegate void PrinterLineHandler(string line);

    /// <summary>Named delegate raised when a machine's set of printer devices changes.</summary>
    public delegate void PrinterListChangedHandler();

    /// <summary>
    /// A machine-agnostic captured printer output surface. One per physical printer
    /// a machine exposes, regardless of how the bytes reach it — a Commodore IEC
    /// printer, a serial (RS-232 / ACIA) printer, or a parallel (Centronics / LPT)
    /// printer all present the same surface here. The host renders it without knowing
    /// the transport.
    /// </summary>
    /// <remarks>
    /// Text is the common denominator (this is what the Avalonia printer window and
    /// the CLI render today). Bit-image / dot-matrix graphics are captured by the
    /// concrete device but not exposed here yet — a later revision adds a graphics
    /// surface. <see cref="ToPdf"/> renders the captured text to a self-contained PDF.
    /// </remarks>
    public interface IPrinterDevice
    {
        /// <summary>Human-readable name, for example <c>IEC printer (device 4)</c> or <c>LPT1</c>.</summary>
        string Name { get; }

        /// <summary>The captured output as plain text (completed lines plus any unterminated current line).</summary>
        /// <returns>The full captured text.</returns>
        string GetText();

        /// <summary>The completed text lines captured so far.</summary>
        IReadOnlyList<string> Lines { get; }

        /// <summary>Render the captured text to a self-contained PDF document.</summary>
        /// <returns>The PDF bytes.</returns>
        byte[] ToPdf();

        /// <summary>Clear all captured output.</summary>
        void Clear();

        /// <summary>Raised when a line is finished, so a live view can append it as it prints.</summary>
        event PrinterLineHandler LinePrinted;
    }

    /// <summary>
    /// Capability a machine implements when it can expose captured printer output.
    /// The Avalonia printer window and the CLI bind to this — it is deliberately
    /// transport-neutral so one window works across every machine (IEC, serial, LPT).
    /// </summary>
    public interface IPrinterMachine
    {
        /// <summary>The printer devices the machine currently exposes (may be empty).</summary>
        IReadOnlyList<IPrinterDevice> Printers { get; }

        /// <summary>Raised when a printer is attached or detached, so an open view can re-query <see cref="Printers"/>.</summary>
        event PrinterListChangedHandler PrintersChanged;
    }
}
