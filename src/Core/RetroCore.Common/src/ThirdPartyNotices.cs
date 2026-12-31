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

namespace RetroCore.Common
{
    /// <summary>
    /// The licences and copyright notices of the work of others that is inside the running program.
    /// </summary>
    /// <remarks>
    /// Several of those licences ask for their text in every copy. A program shipped as one file has nothing
    /// beside it, so each DLL carries its own notices as an embedded text whose name ends in
    /// <see cref="ResourceEnding"/>. This class finds them, so that the program can show them.
    /// </remarks>
    public static class ThirdPartyNotices
    {
        /// <summary>What the name of an embedded notices text ends in. What stands before it is its title.</summary>
        public const string ResourceEnding = ".THIRD-PARTY-NOTICES.txt";

        private const string OwnNames = "RetroCore";

        /// <summary>
        /// Finds the notices in the RetroCore DLLs that are loaded and in all those they use.
        /// </summary>
        /// <returns>
        /// The notices, sorted by title.
        /// </returns>
        public static ThirdPartyNotice[] FindAll()
        {
            // .NET loads a DLL when its code is first used, so the DLLs of a machine not started yet are
            // reached through the ones that refer to them.
            List<Assembly> found = new List<Assembly>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < loaded.Length; i++)
            {
                if (!loaded[i].IsDynamic && IsOwn(loaded[i].GetName().Name) && seen.Add(loaded[i].GetName().Name!)) found.Add(loaded[i]);
            }

            List<ThirdPartyNotice> notices = new List<ThirdPartyNotice>();
            for (int i = 0; i < found.Count; i++)
            {
                AddFrom(found[i], notices);
                AssemblyName[] used = found[i].GetReferencedAssemblies();
                for (int k = 0; k < used.Length; k++)
                {
                    if (IsOwn(used[k].Name) && seen.Add(used[k].Name!)) found.Add(Assembly.Load(used[k]));
                }
            }

            notices.Sort(ByTitle);
            return notices.ToArray();
        }

        private static bool IsOwn(string? name)
        {
            return name != null && name.StartsWith(OwnNames, StringComparison.OrdinalIgnoreCase);
        }

        private static void AddFrom(Assembly assembly, List<ThirdPartyNotice> notices)
        {
            string[] names = assembly.GetManifestResourceNames();
            for (int i = 0; i < names.Length; i++)
            {
                if (!names[i].EndsWith(ResourceEnding, StringComparison.Ordinal)) continue;
                using Stream stream = assembly.GetManifestResourceStream(names[i])!;
                using StreamReader reader = new StreamReader(stream);
                notices.Add(new ThirdPartyNotice(names[i].Substring(0, names[i].Length - ResourceEnding.Length), reader.ReadToEnd()));
            }
        }

        private static int ByTitle(ThirdPartyNotice a, ThirdPartyNotice b)
        {
            return string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase);
        }
    }
}
