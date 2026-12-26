//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Commands.Completion
{
    /// <summary>
    /// Built-in <see cref="CompletionProvider"/> factories for common
    /// parameter types (files, directories, enums). UIs and hosts can wire
    /// these into command parameters without writing their own.
    /// </summary>
    public static class BuiltInCompletionProviders
    {
        /// <summary>
        /// File-path completion. Lists files in the directory implied by
        /// <paramref name="partial"/>; an empty partial lists the current
        /// directory.
        /// </summary>
        public static IReadOnlyList<string> Files(ICommandContext ctx, string partial)
        {
            return ListPaths(partial, directoriesOnly: false);
        }

        /// <summary>
        /// Directory-path completion. Lists subdirectories of the directory
        /// implied by <paramref name="partial"/>.
        /// </summary>
        public static IReadOnlyList<string> Directories(ICommandContext ctx, string partial)
        {
            return ListPaths(partial, directoriesOnly: true);
        }

        /// <summary>
        /// Produce a factory that completes values of the given enum type by
        /// case-insensitive prefix match.
        /// </summary>
        /// <typeparam name="T">Enum type.</typeparam>
        public static CompletionProvider ForEnum<T>() where T : struct, Enum
        {
            string[] names = Enum.GetNames(typeof(T));
            return delegate (ICommandContext ctx, string partial)
            {
                if (string.IsNullOrEmpty(partial))
                {
                    string[] copy = new string[names.Length];
                    for (int i = 0; i < names.Length; i++) copy[i] = names[i];
                    return copy;
                }
                List<string> hits = new List<string>(names.Length);
                for (int i = 0; i < names.Length; i++)
                {
                    if (names[i].StartsWith(partial, StringComparison.OrdinalIgnoreCase))
                    {
                        hits.Add(names[i]);
                    }
                }
                return hits;
            };
        }

        private static List<string> ListPaths(string partial, bool directoriesOnly)
        {
            List<string> result = new List<string>();
            string partialSafe = partial ?? string.Empty;

            string dir;
            string prefix;
            try
            {
                if (partialSafe.Length == 0)
                {
                    dir = Directory.GetCurrentDirectory();
                    prefix = string.Empty;
                }
                else if (partialSafe.EndsWith("/", StringComparison.Ordinal)
                      || partialSafe.EndsWith("\\", StringComparison.Ordinal))
                {
                    dir = partialSafe;
                    prefix = string.Empty;
                }
                else
                {
                    string? directoryName = Path.GetDirectoryName(partialSafe);
                    dir = string.IsNullOrEmpty(directoryName) ? Directory.GetCurrentDirectory() : directoryName!;
                    prefix = Path.GetFileName(partialSafe);
                }
            }
            catch (ArgumentException) { return result; }

            if (!Directory.Exists(dir)) return result;

            try
            {
                string[] subDirs = Directory.GetDirectories(dir);
                for (int i = 0; i < subDirs.Length; i++)
                {
                    string name = Path.GetFileName(subDirs[i]);
                    if (prefix.Length == 0 || name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        result.Add(subDirs[i] + Path.DirectorySeparatorChar);
                    }
                }

                if (!directoriesOnly)
                {
                    string[] files = Directory.GetFiles(dir);
                    for (int i = 0; i < files.Length; i++)
                    {
                        string name = Path.GetFileName(files[i]);
                        if (prefix.Length == 0 || name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        {
                            result.Add(files[i]);
                        }
                    }
                }
            }
            catch (UnauthorizedAccessException) { /* skip */ }
            catch (IOException) { /* skip */ }

            return result;
        }
    }
}
