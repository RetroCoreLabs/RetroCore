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
using System.Threading;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Paths;

namespace RetroCore.Hosting.Machines.Catalogue
{
    /// <summary>
    /// Default <see cref="IMachineCatalogue"/>. Walks a configurable chain of
    /// discovery paths — command-line flag, environment variable,
    /// executable-adjacent <c>Machines/</c>, and the user-Documents folder —
    /// reading <c>[Machine]</c> attributes off every <c>*.dll</c> it finds.
    /// Entries are also synthesised for every assembly already loaded in the
    /// process, covering the "launched via <c>--dll path</c>" direct-entry
    /// case.
    ///
    /// <para>Thread-safety: <see cref="Entries"/> returns a snapshot that is
    /// safe to iterate concurrently with <see cref="Rescan"/>. Rescans
    /// atomically replace the snapshot; subscribers to
    /// <see cref="OnChanged"/> see a consistent new list after the event
    /// fires.</para>
    /// </summary>
    public sealed class MachineCatalogue : IMachineCatalogue
    {
        private readonly List<string> _discoveryPaths;
        private readonly object _swapLock;

        private IReadOnlyList<MachineCatalogueEntry> _entries;

        /// <summary>Constructs a catalogue that will scan <paramref name="discoveryPaths"/> when <see cref="Rescan"/> is called.</summary>
        /// <param name="discoveryPaths">Absolute directory paths, in the order they should be scanned. Duplicates are ignored.</param>
        public MachineCatalogue(IReadOnlyList<string> discoveryPaths)
        {
            if (discoveryPaths == null) throw new ArgumentNullException(nameof(discoveryPaths));
            _discoveryPaths = new List<string>(discoveryPaths.Count);
            for (int i = 0; i < discoveryPaths.Count; i++)
            {
                string p = discoveryPaths[i];
                if (string.IsNullOrWhiteSpace(p)) continue;
                if (!ContainsPath(_discoveryPaths, p)) _discoveryPaths.Add(p);
            }
            _swapLock = new object();
            _entries = Array.Empty<MachineCatalogueEntry>();
        }

        /// <summary>Constructs a catalogue using the default discovery-path chain.</summary>
        /// <remarks>
        /// <para>The chain is, in order:</para>
        /// <list type="number">
        ///   <item>
        ///     <description><paramref name="commandLinePaths"/> (from <c>--machines-path</c>).</description>
        ///   </item>
        ///   <item>
        ///     <description>The <c>RETROCORE_MACHINES</c> environment variable (<c>;</c>-separated on Windows, <c>:</c>-separated elsewhere).</description>
        ///   </item>
        ///   <item>
        ///     <description><c>EXE-DIR/Machines/</c> next to the entry assembly.</description>
        ///   </item>
        ///   <item>
        ///     <description><see cref="RetroCorePaths.GetMachinesRoot"/> — the <c>Machines</c> folder of the data root: the one a host gave <see cref="RetroCorePaths"/>, else the user's data root by the one rule of <see cref="RetroCorePaths.ResolveUserDataRoot()"/> (the environment variable <c>RETROCORE_HOME</c>, else the folder the pointer file <c>%USERPROFILE%\RetroCore\data-root.json</c> names, else <c>%USERPROFILE%\RetroCore</c> itself; the same on Windows, Linux and macOS).</description>
        ///   </item>
        /// </list>
        /// </remarks>
        /// <param name="commandLinePaths">Paths passed via <c>--machines-path</c>, in the order they were specified. May be <see langword="null"/>.</param>
        /// <returns>A catalogue configured with the resolved default discovery chain.</returns>
        public static MachineCatalogue CreateDefault(IReadOnlyList<string>? commandLinePaths = null)
        {
            List<string> chain = new List<string>();
            if (commandLinePaths != null)
            {
                for (int i = 0; i < commandLinePaths.Count; i++)
                {
                    chain.Add(commandLinePaths[i]);
                }
            }

            string? env = Environment.GetEnvironmentVariable("RETROCORE_MACHINES");
            if (!string.IsNullOrEmpty(env))
            {
                char sep = Path.PathSeparator;
                string[] parts = env.Split(sep);
                for (int i = 0; i < parts.Length; i++) chain.Add(parts[i]);
            }

            string? exeDir = Path.GetDirectoryName(typeof(MachineCatalogue).Assembly.Location);
            if (!string.IsNullOrEmpty(exeDir))
            {
                chain.Add(Path.Combine(exeDir!, "Machines"));
            }

            // Cross-platform user-asset root — single source of truth.
            // RetroCorePaths gives the data root a host gave it, else the user's data root by one
            // rule on every operating system: RETROCORE_HOME, else the folder the pointer file
            // names, else the RetroCore folder of the user's own folder. (Until 2026-12-26 the
            // fallback was Windows Documents, macOS ~/Library/Application Support or Linux XDG.)
            chain.Add(RetroCorePaths.GetMachinesRoot());

            return new MachineCatalogue(chain);
        }

        /// <inheritdoc/>
        public IReadOnlyList<MachineCatalogueEntry> Entries => Volatile.Read(ref _entries);

        /// <inheritdoc/>
        public event CatalogueChanged? OnChanged;

        /// <summary>The absolute directories this catalogue scans on <see cref="Rescan"/>.</summary>
        public IReadOnlyList<string> DiscoveryPaths => _discoveryPaths;

        /// <inheritdoc/>
        public void Rescan()
        {
            List<MachineCatalogueEntry> fresh = new List<MachineCatalogueEntry>();
            HashSet<string> seenAssemblies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1) Scan every already-loaded assembly — covers `--dll <path>` direct entry.
            Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < loaded.Length; i++)
            {
                Assembly a = loaded[i];
                string loc = SafeLocation(a);
                if (!string.IsNullOrEmpty(loc) && !seenAssemblies.Add(loc)) continue;
                AppendEntries(fresh, a, loc);
            }

            // 2) Scan every discovery path, LoadFrom each DLL, scan its types.
            for (int i = 0; i < _discoveryPaths.Count; i++)
            {
                string dir = _discoveryPaths[i];
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;

                string[] files;
                try { files = Directory.GetFiles(dir, "*.dll", SearchOption.TopDirectoryOnly); }
                catch { continue; }

                for (int f = 0; f < files.Length; f++)
                {
                    string file = files[f];
                    string abs;
                    try { abs = Path.GetFullPath(file); }
                    catch { continue; }
                    if (!seenAssemblies.Add(abs)) continue;

                    Assembly? asm = TryLoadFrom(abs);
                    if (asm == null) continue;
                    AppendEntries(fresh, asm, abs);
                }
            }

            IReadOnlyList<MachineCatalogueEntry> snapshot = fresh;
            bool changed;
            lock (_swapLock)
            {
                changed = !EntrySetsEquivalent(_entries, snapshot);
                Volatile.Write(ref _entries, snapshot);
            }

            if (changed)
            {
                CatalogueChanged? handler = OnChanged;
                if (handler != null) handler(this);
            }
        }

        /// <inheritdoc/>
        public MachineCatalogueEntry? FindById(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            IReadOnlyList<MachineCatalogueEntry> snapshot = _entries;
            for (int i = 0; i < snapshot.Count; i++)
            {
                MachineCatalogueEntry e = snapshot[i];
                if (string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase)) return e;
            }
            return null;
        }

        /// <inheritdoc/>
        public MachineCatalogueEntry? FindByDisplayName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            IReadOnlyList<MachineCatalogueEntry> snapshot = _entries;
            for (int i = 0; i < snapshot.Count; i++)
            {
                MachineCatalogueEntry e = snapshot[i];
                if (string.Equals(e.DisplayName, name, StringComparison.OrdinalIgnoreCase)) return e;
            }
            return null;
        }

        private static void AppendEntries(List<MachineCatalogueEntry> into, Assembly asm, string path)
        {
            List<MachineCatalogueEntry> hits;
            try { hits = MachineCatalogueScanner.ScanAssembly(asm, string.IsNullOrEmpty(path) ? null : path); }
            catch { return; }
            for (int i = 0; i < hits.Count; i++) into.Add(hits[i]);
        }

        private static Assembly? TryLoadFrom(string path)
        {
            try { return Assembly.LoadFrom(path); }
            catch { return null; }
        }

        private static string SafeLocation(Assembly a)
        {
            try { return a.Location ?? string.Empty; }
            catch { return string.Empty; }
        }

        private static bool ContainsPath(List<string> list, string candidate)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], candidate, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static bool EntrySetsEquivalent(IReadOnlyList<MachineCatalogueEntry> a, IReadOnlyList<MachineCatalogueEntry> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (!string.Equals(a[i].AssemblyPath, b[i].AssemblyPath, StringComparison.OrdinalIgnoreCase)) return false;
                if (!string.Equals(a[i].MachineTypeFullName, b[i].MachineTypeFullName, StringComparison.Ordinal)) return false;
                if (!string.Equals(a[i].Id, b[i].Id, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }
    }
}
