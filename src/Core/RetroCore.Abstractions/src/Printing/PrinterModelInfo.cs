//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Reflection;

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// One printer model the catalogue found: its class and its <see cref="PrinterModelAttribute"/>.
    /// </summary>
    public sealed class PrinterModelInfo
    {
        // ── Constructors ──

        /// <summary>
        /// Builds the entry.
        /// </summary>
        /// <param name="modelType">
        /// The model's class.
        /// </param>
        /// <param name="identity">
        /// The model's attribute.
        /// </param>
        public PrinterModelInfo(Type modelType, PrinterModelAttribute identity)
        {
            ModelType = modelType;
            Identity = identity;
        }

        // ── Properties ──

        /// <summary>
        /// Gets the model's class.
        /// </summary>
        public Type ModelType { get; }

        /// <summary>
        /// Gets the model's attribute.
        /// </summary>
        public PrinterModelAttribute Identity { get; }

        // ── Public methods ──

        /// <summary>
        /// Builds a new printer of this model.
        /// </summary>
        /// <returns>
        /// The new model.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the class has no public constructor without arguments.
        /// </exception>
        public IPrinterEmulation Create()
        {
            ConstructorInfo? ctor = ModelType.GetConstructor(Type.EmptyTypes);
            if (ctor == null)
            {
                throw new InvalidOperationException("Printer model '" + Identity.Id + "' (" + ModelType.FullName + ") has no public constructor without arguments.");
            }
            return (IPrinterEmulation)ctor.Invoke(null);
        }
    }
}
