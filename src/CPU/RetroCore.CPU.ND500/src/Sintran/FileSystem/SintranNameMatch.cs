//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

namespace RetroCore.CPU.ND500.Sintran.FileSystem
{
    /// <summary>
    /// The result of a SINTRAN COMPS name comparison.
    /// </summary>
    public enum SintranNameCompare
    {
        /// <summary>The names do not match.</summary>
        NoMatch = 0,

        /// <summary>The supplied name ran out while matching - an abbreviation.</summary>
        PrefixMatch = 1,

        /// <summary>Both names ended together.</summary>
        ExactMatch = 2
    }

    /// <summary>
    /// SINTRAN's file-name comparator (COMPS) and the NAME:TYPE spec matcher built on it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ported from nd500x ndmonlib mon_file_table.c, where the rules were carved from the SINTRAN
    /// COMPS routine (addresses in the comments below refer to that carve). This is what makes a
    /// SINTRAN file name ABBREVIATABLE the same way commands are, and it is the comparator the
    /// directory scanner (GOBJI) applies.
    /// </para>
    /// <para>
    /// Kept beside <see cref="SintranPath"/> rather than in the shell, because the monitor-call
    /// file table needs the identical rule when it resolves an abbreviated name.
    /// </para>
    /// </remarks>
    public static class SintranNameMatch
    {
        /// <summary>
        /// Compare a supplied name against a stored name under the SINTRAN COMPS rules.
        /// </summary>
        /// <param name="supplied">The name as typed, possibly abbreviated. Upper-case.</param>
        /// <param name="stored">The stored (on-disk) name. Upper-case.</param>
        /// <returns>Exact, prefix, or no match.</returns>
        /// <remarks>
        /// <list type="bullet">
        /// <item><description>'*' in the supplied name matches ONE character (COMPS 041600/041661).</description></item>
        /// <item><description>Running out of supplied name is a PREFIX match - this is what makes
        /// abbreviation work (041616-041620).</description></item>
        /// <item><description>'-' skips the stored name forward to its next '-' boundary, so a
        /// positional subpart can be left empty (041621-041706).</description></item>
        /// </list>
        /// <para>
        /// UNVERIFIED, carried over from the carve: the branch where the stored name's terminator
        /// arrives before a '-' - i.e. the supplied name has MORE subparts than the stored one -
        /// was never traced. It is treated as a mismatch here. The verified common path is
        /// unaffected.
        /// </para>
        /// </remarks>
        public static SintranNameCompare Compare(string supplied, string stored)
        {
            if (supplied == null) supplied = string.Empty;
            if (stored == null) stored = string.Empty;

            int i = 0;
            int j = 0;

            for (; ; )
            {
                char ca = i < supplied.Length ? supplied[i] : '\0';
                char cb = j < stored.Length ? stored[j] : '\0';

                if (ca == cb)
                {
                    if (ca == '\0') return SintranNameCompare.ExactMatch;
                    i++;
                    j++;
                    continue;
                }

                if (ca == '*')
                {
                    i++;
                    j++;
                    continue;
                }

                if (ca == '\0') return SintranNameCompare.PrefixMatch;

                if (ca == '-')
                {
                    // Positional/empty subpart: skip the stored name to its next '-' boundary.
                    while (j < stored.Length && stored[j] != '-') j++;
                    if (j >= stored.Length) return SintranNameCompare.NoMatch;
                    i++;
                    j++;
                    continue;
                }

                return SintranNameCompare.NoMatch;
            }
        }

        /// <summary>
        /// Does a host file name match a SINTRAN file-spec pattern?
        /// </summary>
        /// <param name="pattern">
        /// SINTRAN spec such as ":DOM", "LI:DOM", "LINK*" or "LINKER". An EMPTY name or type part
        /// matches ANY. A null or empty pattern matches everything.
        /// </param>
        /// <param name="hostBaseName">Host file name, e.g. "LINKER.DOM".</param>
        /// <returns>True when the file matches the spec.</returns>
        /// <remarks>
        /// The pattern splits on ':' into NAME:TYPE and the host name on its LAST '.', then each
        /// half goes through <see cref="Compare"/>. Both sides are upshifted first: SINTRAN
        /// upshifts supplied names, and doing the same to the stored name lets a lower-case
        /// pattern like ":dom" still match.
        /// </remarks>
        public static bool Matches(string pattern, string hostBaseName)
        {
            if (string.IsNullOrEmpty(pattern)) return true;
            if (hostBaseName == null) return false;

            string wantName;
            string wantType;
            int colon = pattern.IndexOf(':');
            if (colon >= 0)
            {
                wantName = pattern.Substring(0, colon);
                wantType = pattern.Substring(colon + 1);
            }
            else
            {
                wantName = pattern;
                wantType = string.Empty;
            }

            string hostName;
            string hostType;
            int dot = hostBaseName.LastIndexOf('.');
            if (dot >= 0)
            {
                hostName = hostBaseName.Substring(0, dot);
                hostType = hostBaseName.Substring(dot + 1);
            }
            else
            {
                hostName = hostBaseName;
                hostType = string.Empty;
            }

            wantName = wantName.ToUpperInvariant();
            wantType = wantType.ToUpperInvariant();
            hostName = hostName.ToUpperInvariant();
            hostType = hostType.ToUpperInvariant();

            if (Compare(wantName, hostName) == SintranNameCompare.NoMatch) return false;
            if (Compare(wantType, hostType) == SintranNameCompare.NoMatch) return false;
            return true;
        }
    }
}

#endif
