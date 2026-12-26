//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// The kinds of cable a printer can be on.
    /// </summary>
    [Flags]
    public enum PrinterConnection
    {
        /// <summary>
        /// No cable.
        /// </summary>
        None = 0,

        /// <summary>
        /// A parallel (Centronics) printer cable.
        /// </summary>
        Parallel = 1,

        /// <summary>
        /// A serial (RS-232) printer cable.
        /// </summary>
        Serial = 2,

        /// <summary>
        /// The Commodore serial (IEC) bus, which carries PETSCII.
        /// </summary>
        CommodoreIec = 4,
    }

    /// <summary>
    /// Names a printer model (<see cref="IPrinterEmulation"/>) and the cables it can be on.
    /// </summary>
    /// <remarks>
    /// The model catalogue (<see cref="PrinterModelCatalogue"/>) finds every public class that
    /// carries this attribute and implements <see cref="IPrinterEmulation"/>, without building it,
    /// the same way the ISA card list finds cards.
    /// </remarks>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class PrinterModelAttribute : Attribute
    {
        /// <summary>
        /// Gets or sets the model's short id, lower case, unique among models (for example
        /// <c>text</c> or <c>mps803</c>). Saved settings and the <c>.ini</c> command use it.
        /// </summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the model's name as a person knows it (for example
        /// <c>Commodore MPS-803</c>).
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the company that made the printer, or empty for a model of our own.
        /// </summary>
        public string Maker { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the cables the model can be on.
        /// </summary>
        public PrinterConnection Connections { get; set; } = PrinterConnection.Parallel;

        /// <summary>
        /// Gets or sets a short description of what the model prints.
        /// </summary>
        public string Description { get; set; } = string.Empty;
    }
}
