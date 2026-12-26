//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Machines;

namespace RetroCore.Hosting.Machines.Catalogue
{
    /// <summary>
    /// Reads <see cref="MachineAttribute"/>-decorated classes out of an
    /// already-loaded assembly and produces <see cref="MachineCatalogueEntry"/>
    /// records. Factored out of <see cref="MachineCatalogue"/> so tests can
    /// scan specific assemblies without going through disk discovery.
    /// </summary>
    public static class MachineCatalogueScanner
    {
        /// <summary>
        /// Extracts every <see cref="MachineAttribute"/>-decorated class from
        /// <paramref name="assembly"/> and returns a <see cref="MachineCatalogueEntry"/>
        /// per match. Assemblies with no decorated types return an empty list.
        /// </summary>
        /// <param name="assembly">The assembly to scan.</param>
        /// <param name="assemblyPath">Absolute path of the DLL (used to populate <see cref="MachineCatalogueEntry.AssemblyPath"/>). When <see langword="null"/> the method falls back to <see cref="Assembly.Location"/>.</param>
        /// <returns>List of entries; never <see langword="null"/>.</returns>
        public static List<MachineCatalogueEntry> ScanAssembly(Assembly assembly, string? assemblyPath = null)
        {
            if (assembly == null) throw new ArgumentNullException(nameof(assembly));

            List<MachineCatalogueEntry> results = new List<MachineCatalogueEntry>();

            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex)
            {
                types = FilterNonNull(ex.Types ?? Array.Empty<Type?>());
            }

            string path = assemblyPath ?? assembly.Location ?? string.Empty;
            string assemblyDir = string.IsNullOrEmpty(path) ? string.Empty : (Path.GetDirectoryName(path) ?? string.Empty);

            for (int i = 0; i < types.Length; i++)
            {
                Type t = types[i];
                if (t == null || t.IsAbstract || t.IsInterface) continue;

                // Guarded PER TYPE, not per assembly. Reading an attribute blob throws
                // CustomAttributeFormatException when the DLL was compiled against an older
                // MachineAttribute that had a field this build no longer declares — exactly what
                // a stale Machines\ output folder produces after the attribute changes.
                // MachineCatalogue.AppendEntries catches around the whole ScanAssembly call, so
                // letting this escape costs every machine in the assembly; on a wholesale stale
                // folder that empties the entire catalogue with no message anywhere (seen
                // 2026-09-05, after Frequency was replaced by Hidden). One unreadable type must
                // cost one entry.
                MachineAttribute? attr;
                try
                {
                    attr = (MachineAttribute?)Attribute.GetCustomAttribute(t, typeof(MachineAttribute));
                }
                catch (Exception)
                {
                    continue;
                }
                if (attr == null) continue;

                // Harnesses opt out of the catalogue. They stay constructible in code and in
                // tests; they are just not offered as something to pick and boot, because a
                // machine with no display and no console can only show a black window.
                if (attr.Hidden) continue;

                results.Add(BuildEntry(t, attr, path, assemblyDir));
            }

            return results;
        }

        private static MachineCatalogueEntry BuildEntry(Type t, MachineAttribute attr, string assemblyPath, string assemblyDir)
        {
            string id = string.IsNullOrWhiteSpace(attr.Id) ? attr.FolderName : attr.Id;
            string displayName = string.IsNullOrWhiteSpace(attr.DisplayName) ? attr.WindowTitle : attr.DisplayName;

            IReadOnlyList<string> tags = attr.Tags != null ? attr.Tags : Array.Empty<string>();

            bool filesPresent = AllFilesPresent(assemblyDir, attr.RequiredFiles);

            return new MachineCatalogueEntry
            {
                Id = id ?? string.Empty,
                FolderName = attr.FolderName ?? string.Empty,
                DisplayName = displayName ?? string.Empty,
                Family = attr.Family ?? string.Empty,
                Vendor = attr.Vendor ?? string.Empty,
                ShortDescription = attr.Description ?? string.Empty,
                IconResource = attr.IconResource,
                DefaultStartupScript = attr.DefaultStartupScript,
                Tags = tags,
                AssemblyPath = assemblyPath,
                MachineTypeFullName = t.FullName ?? t.Name,
                FilesPresent = filesPresent,
                ScreenWidth = attr.ScreenWidth,
                ScreenHeight = attr.ScreenHeight,
                XFactor = attr.XFactor > 0 ? attr.XFactor : 1,
                YFactor = attr.YFactor > 0 ? attr.YFactor : 1,
            };
        }

        private static bool AllFilesPresent(string assemblyDir, string[]? requiredFiles)
        {
            if (requiredFiles == null || requiredFiles.Length == 0) return true;
            if (string.IsNullOrEmpty(assemblyDir)) return false;

            for (int i = 0; i < requiredFiles.Length; i++)
            {
                string rel = requiredFiles[i];
                if (string.IsNullOrWhiteSpace(rel)) continue;
                string abs = Path.Combine(assemblyDir, rel);
                if (!File.Exists(abs)) return false;
            }
            return true;
        }

        private static Type[] FilterNonNull(Type?[] input)
        {
            int count = 0;
            for (int i = 0; i < input.Length; i++) if (input[i] != null) count++;
            Type[] result = new Type[count];
            int cursor = 0;
            for (int i = 0; i < input.Length; i++)
            {
                Type? t = input[i];
                if (t != null) result[cursor++] = t;
            }
            return result;
        }
    }
}
