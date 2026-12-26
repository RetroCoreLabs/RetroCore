//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Reflection;

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// Every printer model found in the loaded packages: each public, non-abstract class that
    /// implements <see cref="IPrinterEmulation"/> and carries <see cref="PrinterModelAttribute"/>.
    /// </summary>
    /// <remarks>
    /// Models are found the way ISA cards are, by their attribute. A printer port's dropdown lists
    /// the models that can be on its cable (<see cref="ModelsFor"/>).
    /// </remarks>
    public sealed class PrinterModelCatalogue
    {
        // ── Fields ──

        private readonly List<PrinterModelInfo> _models = new List<PrinterModelInfo>();

        // ── Properties ──

        /// <summary>
        /// Gets the number of models found.
        /// </summary>
        public int Count => _models.Count;

        // ── Indexers ──

        /// <summary>
        /// Gets one model by its position.
        /// </summary>
        /// <param name="index">
        /// 0 to <see cref="Count"/> minus 1.
        /// </param>
        /// <returns>
        /// The model.
        /// </returns>
        public PrinterModelInfo this[int index] => _models[index];

        // ── Public methods ──

        /// <summary>
        /// Builds a catalogue of the models in every assembly loaded now.
        /// </summary>
        /// <returns>
        /// The catalogue.
        /// </returns>
        public static PrinterModelCatalogue FromLoadedAssemblies()
        {
            PrinterModelCatalogue catalogue = new PrinterModelCatalogue();
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                catalogue.Scan(assemblies[i]);
            }
            return catalogue;
        }

        /// <summary>
        /// Adds the models of one assembly. An assembly scanned twice adds nothing new.
        /// </summary>
        /// <param name="assembly">
        /// The assembly.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="assembly"/> is null.
        /// </exception>
        public void Scan(Assembly assembly)
        {
            if (assembly == null) throw new ArgumentNullException(nameof(assembly));
            Type?[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                // Some types could not be loaded (a missing dependency); the rest are still looked at.
                types = ex.Types;
            }
            for (int i = 0; i < types.Length; i++)
            {
                Type? type = types[i];
                if (type == null || !type.IsClass || type.IsAbstract || !type.IsPublic || !typeof(IPrinterEmulation).IsAssignableFrom(type))
                {
                    continue;
                }
                PrinterModelAttribute? identity = type.GetCustomAttribute<PrinterModelAttribute>(inherit: false);
                if (identity == null || Contains(type))
                {
                    continue;
                }
                _models.Add(new PrinterModelInfo(type, identity));
            }
        }

        /// <summary>
        /// Finds a model by its id.
        /// </summary>
        /// <param name="id">
        /// The id from <see cref="PrinterModelAttribute.Id"/> (upper or lower case).
        /// </param>
        /// <returns>
        /// The model, or null when none has that id.
        /// </returns>
        public PrinterModelInfo? Find(string id)
        {
            for (int i = 0; i < _models.Count; i++)
            {
                if (string.Equals(_models[i].Identity.Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return _models[i];
                }
            }
            return null;
        }

        /// <summary>
        /// Finds the model a printer belongs to.
        /// </summary>
        /// <param name="model">
        /// The printer.
        /// </param>
        /// <returns>
        /// The model, or null when its class is not in the catalogue.
        /// </returns>
        public PrinterModelInfo? FindByType(Type model)
        {
            for (int i = 0; i < _models.Count; i++)
            {
                if (_models[i].ModelType == model)
                {
                    return _models[i];
                }
            }
            return null;
        }

        /// <summary>
        /// Gets the models that can be on a cable.
        /// </summary>
        /// <param name="connection">
        /// The cable.
        /// </param>
        /// <returns>
        /// The models, in the order they were found.
        /// </returns>
        public List<PrinterModelInfo> ModelsFor(PrinterConnection connection)
        {
            List<PrinterModelInfo> fits = new List<PrinterModelInfo>();
            for (int i = 0; i < _models.Count; i++)
            {
                if ((_models[i].Identity.Connections & connection) != 0)
                {
                    fits.Add(_models[i]);
                }
            }
            return fits;
        }

        // ── Private methods ──

        // True when the type is in the catalogue already.
        private bool Contains(Type type)
        {
            return FindByType(type) != null;
        }
    }
}
