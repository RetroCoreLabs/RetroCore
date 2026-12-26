//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Where things are in the repository, for tests and tools.
//
// This file is compiled into every test project (see eng/build/RepoFolders.targets), so there
// is one copy of the code and a new test project gets it without doing anything.
//
// WHY IT EXISTS. Tests used to find a neighbour package by counting folders upward
// ("three levels up, then the package name") or by looking for a folder of a fixed name. Both
// broke the day the packages moved into group folders, and some of them failed silently. Here
// nothing is counted and no position is assumed:
//
//   - the src folder is the first folder, walking up from the running program, that holds the
//     solution file RetroCore.slnx;
//   - a package is found by its NAME in a table read once from the places packages can be;
//   - anything that is not found THROWS and says what was looked for and where. There is no
//     default answer and no "return null and carry on".

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;

namespace RetroCore.Testing
{
    /// <summary>
    /// Finds the repository's <c>src</c> folder and the package folders in it by name.
    /// </summary>
    /// <remarks>
    /// <para>The layout this knows (all under <c>src</c>):</para>
    /// <list type="bullet">
    ///   <item><description><c>&lt;Group&gt;/&lt;Package&gt;</c>: Core, CPU, Chips, Buses, Devices and the other groups;</description></item>
    ///   <item><description><c>Machines/&lt;Maker&gt;/&lt;Package&gt;</c>: machines, one level deeper, by maker;</description></item>
    ///   <item><description><c>Apps/&lt;Package&gt;</c>, <c>tests/&lt;Package&gt;</c>, <c>tools/&lt;Package&gt;</c>.</description></item>
    /// </list>
    /// <para>A package is a folder that holds a project: it has a <c>.csproj</c> file itself or in
    /// its <c>src</c> or <c>tests</c> folder. Package names are unique in the repository; two
    /// folders of the same name are an error here, not a first-one-wins.</para>
    /// <para>The user's data folder (ROMs, disk images) is NOT found here: that is
    /// <c>RetroCore.Abstractions.Paths.RetroCorePaths</c>.</para>
    /// </remarks>
    internal static class RepoFolders
    {
        /// <summary>The solution file that marks the <c>src</c> folder.</summary>
        public const string SolutionFile = "RetroCore.slnx";

        private static readonly object s_gate = new object();
        private static string? s_src;
        private static Dictionary<string, string>? s_packages;

        /// <summary>
        /// The repository's <c>src</c> folder: the first folder, walking up from the running
        /// program's folder, that holds <see cref="SolutionFile"/>.
        /// </summary>
        /// <exception cref="DirectoryNotFoundException">No folder above the program holds the solution file.</exception>
        public static string Src
        {
            get
            {
                string? src = s_src;
                if (src != null)
                {
                    return src;
                }

                lock (s_gate)
                {
                    if (s_src == null)
                    {
                        s_src = FindSrc(AppContext.BaseDirectory);
                    }
                    return s_src;
                }
            }
        }

        /// <summary>The repository root: the folder that holds <c>src</c>.</summary>
        /// <exception cref="DirectoryNotFoundException">See <see cref="Src"/>.</exception>
        public static string RepositoryRoot
        {
            get
            {
                string? parent = Path.GetDirectoryName(Src);
                if (parent == null)
                {
                    throw new DirectoryNotFoundException("The src folder " + Src + " has no folder above it.");
                }
                return parent;
            }
        }

        /// <summary>
        /// The folder of a package, by its name (for example <c>RetroCore.Machines.PCAT</c>).
        /// </summary>
        /// <param name="name">The package's folder name. Upper and lower case do not matter.</param>
        /// <returns>The full path of the package folder.</returns>
        /// <exception cref="DirectoryNotFoundException">No package of that name is in the repository.</exception>
        public static string Package(string name)
        {
            if (name == null) throw new ArgumentNullException(nameof(name));

            Dictionary<string, string> packages = Packages();
            if (packages.TryGetValue(name, out string? folder))
            {
                return folder;
            }
            throw new DirectoryNotFoundException(
                "No package named '" + name + "' under " + Src + ". Packages are looked for in <Group>/<Package>, "
                + "Machines/<Maker>/<Package>, Apps, tests and tools.");
        }

        /// <summary>
        /// A file or folder inside a package, which must exist.
        /// </summary>
        /// <param name="name">The package's folder name.</param>
        /// <param name="parts">The path inside the package, one part per folder or file name.</param>
        /// <returns>The full path.</returns>
        /// <exception cref="FileNotFoundException">Nothing is at that path.</exception>
        /// <exception cref="DirectoryNotFoundException">See <see cref="Package"/>.</exception>
        public static string PackagePath(string name, params string[] parts)
        {
            if (parts == null) throw new ArgumentNullException(nameof(parts));

            string path = Package(name);
            for (int i = 0; i < parts.Length; i++)
            {
                path = Path.Combine(path, parts[i]);
            }
            if (!File.Exists(path) && !Directory.Exists(path))
            {
                throw new FileNotFoundException("Not found in package '" + name + "': " + path, path);
            }
            return path;
        }

        /// <summary>
        /// The folders of every package in the repository, sorted by package name.
        /// </summary>
        /// <remarks>
        /// For code that goes through a family of packages (for example every package whose name
        /// starts with <c>RetroCore.CPU.</c>) without knowing which group folder they sit in. The
        /// package name is the last part of each path (<see cref="Path.GetFileName(string)"/>).
        /// </remarks>
        /// <returns>A new array of full paths, one per package.</returns>
        /// <exception cref="DirectoryNotFoundException">See <see cref="Src"/>.</exception>
        public static string[] PackageFolders()
        {
            Dictionary<string, string> packages = Packages();
            string[] names = new string[packages.Count];
            packages.Keys.CopyTo(names, 0);
            Array.Sort(names, StringComparer.OrdinalIgnoreCase);

            string[] folders = new string[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                folders[i] = packages[names[i]];
            }
            return folders;
        }

        /// <summary>
        /// The package the running program belongs to: the first folder, walking up from the
        /// program's folder, that is a package.
        /// </summary>
        /// <returns>The full path of the package folder.</returns>
        /// <exception cref="DirectoryNotFoundException">The program is not inside a package folder.</exception>
        public static string OwnPackage()
        {
            Dictionary<string, string> packages = Packages();
            string start = Path.GetFullPath(AppContext.BaseDirectory);
            DirectoryInfo? dir = new DirectoryInfo(start);
            while (dir != null)
            {
                if (packages.TryGetValue(dir.Name, out string? folder)
                    && string.Equals(Path.TrimEndingDirectorySeparator(folder), Path.TrimEndingDirectorySeparator(dir.FullName), PathComparison))
                {
                    return folder;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("The program folder " + start + " is not inside a package folder under " + Src + ".");
        }

        // Windows and macOS do not tell upper from lower case in folder names; Linux and BSD do.
        private static StringComparison PathComparison =>
            OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        private static string FindSrc(string startFolder)
        {
            string start = Path.GetFullPath(startFolder);
            DirectoryInfo? dir = new DirectoryInfo(start);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, SolutionFile)))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException(
                "The repository's src folder was not found: no folder above " + start + " holds " + SolutionFile + ".");
        }

        private static Dictionary<string, string> Packages()
        {
            Dictionary<string, string>? packages = s_packages;
            if (packages != null)
            {
                return packages;
            }

            lock (s_gate)
            {
                if (s_packages == null)
                {
                    s_packages = ReadPackages(Src);
                }
                return s_packages;
            }
        }

        // The table of packages: name -> folder. Read from the fixed places only, never by a
        // search of the whole tree (bin and obj folders hold copies of everything).
        private static Dictionary<string, string> ReadPackages(string src)
        {
            Dictionary<string, string> found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string[] groups = Directory.GetDirectories(src);
            for (int g = 0; g < groups.Length; g++)
            {
                if (Skip(groups[g]))
                {
                    continue;
                }

                string[] level1 = Directory.GetDirectories(groups[g]);
                for (int i = 0; i < level1.Length; i++)
                {
                    if (Skip(level1[i]))
                    {
                        continue;
                    }
                    if (IsPackage(level1[i]))
                    {
                        Add(found, level1[i]);
                        continue;
                    }

                    // Not a package itself: a maker folder under Machines. Its folders are.
                    string[] level2 = Directory.GetDirectories(level1[i]);
                    for (int j = 0; j < level2.Length; j++)
                    {
                        if (!Skip(level2[j]) && IsPackage(level2[j]))
                        {
                            Add(found, level2[j]);
                        }
                    }
                }
            }
            return found;
        }

        private static void Add(Dictionary<string, string> found, string folder)
        {
            string name = Path.GetFileName(folder);
            if (found.TryGetValue(name, out string? other))
            {
                throw new InvalidOperationException(
                    "Two package folders are named '" + name + "': " + other + " and " + folder + ". Package names must be unique.");
            }
            found.Add(name, folder);
        }

        private static bool Skip(string folder)
        {
            string name = Path.GetFileName(folder);
            return name.Length == 0
                || name[0] == '.'
                || string.Equals(name, "bin", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "obj", StringComparison.OrdinalIgnoreCase);
        }

        // A package holds a project: in the folder itself (programs, some tools) or in its src or
        // tests folder (the libraries).
        private static bool IsPackage(string folder)
        {
            return HasProject(folder)
                || HasProject(Path.Combine(folder, "src"))
                || HasProject(Path.Combine(folder, "tests"));
        }

        private static bool HasProject(string folder)
        {
            return Directory.Exists(folder) && Directory.GetFiles(folder, "*.csproj").Length > 0;
        }
    }
}
