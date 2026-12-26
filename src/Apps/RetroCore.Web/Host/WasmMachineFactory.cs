//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Reflection;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Session;

namespace RetroCore.Hosting.Machines.Wasm
{
    /// <summary>
    /// A <see cref="MachineFactory"/> that instantiates a machine by resolving its type from the
    /// assemblies already loaded into the process, rather than calling <c>Assembly.LoadFrom</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The default <see cref="MachineSession"/> factory does <c>Assembly.LoadFrom(entry.AssemblyPath)</c>
    /// followed by <c>Activator.CreateInstance(type)</c>. In a browser/WebAssembly sandbox there is no
    /// file system to <c>LoadFrom</c>, but every machine package the Blazor app references is already
    /// loaded into the AppDomain — so we only need the second half: find the type by its full name
    /// across the loaded assemblies and construct it.
    /// </para>
    /// <para>
    /// This mirrors how <c>MachineCatalogue.Rescan</c> discovers entries from
    /// <c>AppDomain.CurrentDomain.GetAssemblies()</c>; the same set of assemblies is searched here so a
    /// catalogue entry can always be turned back into an instance.
    /// </para>
    /// </remarks>
    public static class WasmMachineFactory
    {
        /// <summary>
        /// Creates the factory delegate to hand to <see cref="MachineSession"/>.
        /// </summary>
        /// <returns>
        /// A <see cref="MachineFactory"/> that resolves <see cref="MachineCatalogueEntry.MachineTypeFullName"/>
        /// from the loaded assemblies and instantiates it via its parameterless constructor.
        /// </returns>
        public static MachineFactory Create()
        {
            return CreateMachine;
        }

        /// <summary>
        /// Resolves and instantiates the machine described by <paramref name="entry"/>.
        /// </summary>
        /// <param name="entry">The catalogue entry naming the machine type to construct.</param>
        /// <returns>The newly-constructed machine instance.</returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when no loaded assembly contains a type matching
        /// <see cref="MachineCatalogueEntry.MachineTypeFullName"/>, or the type cannot be constructed.
        /// </exception>
        private static object CreateMachine(MachineCatalogueEntry entry)
        {
            if (entry == null)
            {
                throw new ArgumentNullException(nameof(entry));
            }

            Type? machineType = ResolveType(entry.MachineTypeFullName);
            if (machineType == null)
            {
                throw new InvalidOperationException(
                    "WASM host could not resolve machine type '" + entry.MachineTypeFullName +
                    "' (id '" + entry.Id + "'). Ensure the machine's package is referenced by the Blazor app so it is loaded.");
            }

            object? instance = Activator.CreateInstance(machineType);
            if (instance == null)
            {
                throw new InvalidOperationException(
                    "WASM host failed to construct machine type '" + entry.MachineTypeFullName + "'.");
            }

            return instance;
        }

        /// <summary>
        /// Finds a type by its full name across every assembly loaded into the AppDomain.
        /// </summary>
        /// <param name="fullName">The fully-qualified type name (namespace + type).</param>
        /// <returns>The matching <see cref="Type"/>, or <see langword="null"/> when none is loaded.</returns>
        public static Type? ResolveType(string fullName)
        {
            if (string.IsNullOrEmpty(fullName))
            {
                return null;
            }

            // No LINQ (project rule): walk the loaded assemblies and ask each for the type by name.
            Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < loaded.Length; i++)
            {
                Type? candidate = loaded[i].GetType(fullName, throwOnError: false);
                if (candidate != null)
                {
                    return candidate;
                }
            }

            return null;
        }
    }
}
