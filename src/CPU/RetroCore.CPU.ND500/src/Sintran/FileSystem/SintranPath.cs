//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

/*
 * SINTRAN III Path Translation
 *
 * Converts SINTRAN filenames to host filesystem paths.
 *
 * SINTRAN format: (USER)NAME:EXT
 * Host format:    {BaseDirectory}/USER/NAME.EXT
 *
 * Reference: SINTRAN III System Supervisor (ND-830003)
 */

using System;
using System.IO;
using System.Text;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500.Sintran.FileSystem;

/// <summary>
/// Provides path translation between SINTRAN and host filesystem formats.
/// </summary>
public static class SintranPath
{
    /// <summary>
    /// SINTRAN string terminator character (apostrophe).
    /// </summary>
    public const byte StringTerminator = 0x27;

    /// <summary>
    /// Current SINTRAN user for paths without explicit user.
    /// Default: "GUEST"
    /// </summary>
    /// <remarks>
    /// This is the default only. Which user is logged in belongs to one processor's SINTRAN state
    /// (<see cref="OpenFileTable.CurrentUser"/>) and is given to the methods below. It was one value
    /// for the whole program: a login on one machine changed the file area of every other.
    /// </remarks>
    public const string DefaultUser = "GUEST";

    /// <summary>
    /// Parse SINTRAN filename into components.
    /// </summary>
    /// <param name="fullName">SINTRAN filename (e.g., "(USER)NAME:EXT")</param>
    /// <returns>Tuple of (user, name, ext) where user/ext may be null</returns>
    public static (string? User, string Name, string? Extension) Parse(string fullName)
    {
        if (string.IsNullOrEmpty(fullName))
        {
            throw new ArgumentException("Filename cannot be empty", nameof(fullName));
        }

        // Handle 0x27 terminator
        var terminatorIndex = fullName.IndexOf((char)StringTerminator);
        if (terminatorIndex >= 0)
        {
            fullName = fullName.Substring(0, terminatorIndex);
        }

        string? user = null;
        string name;
        string? ext = null;

        var remaining = fullName;

        // Check for a directory/user prefix.
        //
        // SINTRAN's full form is (DIRECTORY:USER) - e.g. (PACK-ONE:DOMAIN-USER) names user
        // DOMAIN-USER on pack PACK-ONE. CONVERT-DOM builds exactly this when it opens a source
        // domain's DESCRIPTION-FILE, reading the (directory:user) back out of the domain's
        // registration. The short form (USER) has no colon.
        //
        // Our emulated file system flattens every pack into ONE user-area root, so the pack
        // (directory) part carries no host meaning here: keep only the USER (the part after the
        // colon) and drop the pack name. Without this the whole "PACK-ONE:DOMAIN-USER" string
        // became the user and Path.Combine looked for a directory literally named
        // "PACK-ONE:DOMAIN-USER" - which cannot exist (the ':' is not even a legal Windows path
        // character), so the source DESCRIPTION-FILE open failed 46 and the convert never reached
        // its create+write of the destination :DOM.
        if (remaining.StartsWith("("))
        {
            var closeIndex = remaining.IndexOf(')');
            if (closeIndex > 1)
            {
                string prefix = remaining.Substring(1, closeIndex - 1);
                int userColon = prefix.IndexOf(':');
                if (userColon >= 0)
                {
                    // (DIRECTORY:USER) - the user is the part after the colon.
                    prefix = prefix.Substring(userColon + 1);
                }
                user = prefix.ToUpperInvariant();
                remaining = remaining.Substring(closeIndex + 1);
            }
        }

        // Strip a SINTRAN version suffix ';<n>'. A file object carries a version number the caller
        // rarely types but which appears when a name is read back from a directory / description
        // file (e.g. DESCRIPTION-FILE:DESC;1). We stage a single version, so the suffix is dropped
        // and the base name is resolved. Left in place, ';1' rode along on the type (DESC;1) and no
        // host file matched.
        int semi = remaining.IndexOf(';');
        if (semi >= 0)
        {
            remaining = remaining.Substring(0, semi);
        }

        // Split name and extension on ':'
        var colonIndex = remaining.IndexOf(':');
        if (colonIndex >= 0)
        {
            name = remaining.Substring(0, colonIndex).ToUpperInvariant();
            ext = remaining.Substring(colonIndex + 1).ToUpperInvariant();
        }
        else
        {
            name = remaining.ToUpperInvariant();
        }

        if (string.IsNullOrEmpty(name))
        {
            throw new ArgumentException("Filename cannot be empty", nameof(fullName));
        }

        return (user, name, ext);
    }

    /// <summary>
    /// Translate SINTRAN path to host filesystem path.
    /// </summary>
    /// <param name="sintranName">SINTRAN filename (may include (USER) prefix)</param>
    /// <param name="sintranType">SINTRAN file type/extension (can be null)</param>
    /// <param name="baseDirectory">Base directory for SINTRAN files</param>
    /// <param name="currentUser">The user whose files are meant when the name has no (USER)</param>
    /// <returns>Host filesystem path</returns>
    public static string TranslateToHost(string sintranName, string? sintranType, string baseDirectory, string currentUser)
    {
        if (string.IsNullOrEmpty(sintranName))
        {
            throw new ArgumentException("Filename cannot be empty", nameof(sintranName));
        }

        var (user, name, ext) = Parse(sintranName);

        // Use sintranType if no extension in name
        if (string.IsNullOrEmpty(ext) && !string.IsNullOrEmpty(sintranType))
        {
            // Handle 0x27 terminator in type
            var terminatorIndex = sintranType.IndexOf((char)StringTerminator);
            if (terminatorIndex >= 0)
            {
                sintranType = sintranType.Substring(0, terminatorIndex);
            }
            ext = sintranType.ToUpperInvariant();
        }

        // Use current user if not specified
        if (string.IsNullOrEmpty(user))
        {
            user = string.IsNullOrEmpty(currentUser) ? DefaultUser : currentUser;
        }

        // Ensure base directory
        if (string.IsNullOrEmpty(baseDirectory))
        {
            baseDirectory = ".";
        }

        // Build host path
        string hostPath;
        if (!string.IsNullOrEmpty(ext))
        {
            hostPath = Path.Combine(baseDirectory, user, $"{name}.{ext}");
        }
        else
        {
            hostPath = Path.Combine(baseDirectory, user, name);
        }

        return hostPath;
    }

    /// <summary>
    /// Translate a name for a LOOKUP: the caller's own directory first, then (SYSTEM).
    /// </summary>
    /// <param name="sintranName">SINTRAN file name, possibly with a (USER) prefix and :TYPE.</param>
    /// <param name="sintranType">Default type when the name carries none.</param>
    /// <param name="baseDirectory">Root of the user areas.</param>
    /// <param name="currentUser">The caller's own user.</param>
    /// <returns>
    /// The path in the own/named directory when the file is there, the (SYSTEM) path when it is
    /// there instead, and the own-directory path otherwise so the caller reports a sensible error.
    /// </returns>
    /// <remarks>
    /// <para>
    /// This is SINTRAN's GFILI "unqualified open" fallback: a name NOT found in the caller's own
    /// directory is retried under user SYSTEM. It is how a program asks for DDBTABLES-G:VTM and
    /// gets the copy in (SYSTEM) without naming the user.
    /// </para>
    /// <para>
    /// Two conditions switch it off, and both matter:
    /// </para>
    /// <list type="bullet">
    /// <item><description>
    /// A name with an explicit (USER) prefix searches ONLY that directory. GFILI zeroes its gate
    /// when the spec's first character is '(' and skips the fallback.
    /// </description></item>
    /// <item><description>
    /// A SCRATCH- routed name is never a SYSTEM candidate.
    /// </description></item>
    /// </list>
    /// <para>
    /// It also applies to LOOKUPS only. A CREATE - a quoted name, or a scratch :TYPE - stays in the
    /// own directory, so a new file is not shadowed by a same-named SYSTEM file.
    /// </para>
    /// <para>
    /// Ported from nd500x mon_translate_path_lookup (mon_path.c:278), which records it as
    /// byte-verified against carve 006-S3FS: GFILI @057173B calls GOBJI @056326B twice, an own scan
    /// then a SYSTEM scan via GSYSI @055540B. Also ND-60.050.06 Users Guide L1720-1724. The
    /// friend/access check (GFIAC) is a separate stage after resolution and is not modelled here.
    /// </para>
    /// <para>
    /// Without this the ND-500 LINKER cannot start: it looks for DDBTABLES-&lt;letter&gt;:VTM,
    /// finds nothing, and settles into an endless read loop - 73 failed opens and 160,542 input
    /// reads with no output at all.
    /// </para>
    /// </remarks>
    public static string TranslateToHostForLookup(string sintranName, string? sintranType, string baseDirectory, string currentUser)
    {
        string ownPath = TranslateToHost(sintranName, sintranType, baseDirectory, currentUser);

        if (File.Exists(ownPath))
        {
            return ownPath;   // found where the caller asked - no fallback needed
        }

        var (user, name, ext) = Parse(sintranName);

        // A named user means that directory and no other.
        if (!string.IsNullOrEmpty(user))
        {
            return ownPath;
        }

        // Scratch-routed names are never SYSTEM candidates.
        if (name != null && name.StartsWith("SCRATCH-", StringComparison.OrdinalIgnoreCase))
        {
            return ownPath;
        }

        string typeForSystem = !string.IsNullOrEmpty(ext) ? ext : sintranType;
        string systemPath = TranslateToHost($"(SYSTEM){name}", typeForSystem, baseDirectory, currentUser);

        if (File.Exists(systemPath))
        {
            Logger.Log($"SINTRAN SYSTEM fallback: '{sintranName}' not in own dir -> '{systemPath}'", Logger.LogLevel.Debug);
            return systemPath;
        }

        // Not in either place: hand back the own-directory path so the error names where we looked.
        return ownPath;
    }

    /// <summary>Result of resolving an abbreviated name against a directory.</summary>
    public enum AbbrevResult
    {
        /// <summary>Exactly one file matched.</summary>
        Resolved = 0,

        /// <summary>No file matched - SINTRAN error 46 (056B), no such file name.</summary>
        NotFound = 1,

        /// <summary>More than one file matched - SINTRAN error 47 (057B), ambiguous file name.</summary>
        Ambiguous = 2
    }

    /// <summary>
    /// Resolve a possibly ABBREVIATED host path against the directory it names.
    /// </summary>
    /// <param name="hostPath">The path built from the name as supplied.</param>
    /// <param name="resolved">The single matching path, when the result is Resolved.</param>
    /// <returns>Whether the name resolved, matched nothing, or was ambiguous.</returns>
    /// <remarks>
    /// <para>
    /// SINTRAN lets a file name be abbreviated exactly as a command can, and the directory scanner
    /// (GOBJI) applies <see cref="SintranNameMatch.Compare"/> to the NAME and the TYPE as SEPARATE
    /// strings. An EXACT match on both wins outright and stops the scan; otherwise every prefix
    /// match counts, and two or more is ambiguous rather than a silent pick.
    /// </para>
    /// <para>
    /// This is what turns the LINKER's request for `DDBTABLES-G:VTM` into the stored
    /// `DDBTABLES-G06.VTM`. The exact-name SYSTEM fallback cannot do it, because the stored name
    /// carries a version suffix the caller never types.
    /// </para>
    /// <para>
    /// Ported from nd500x sintran_resolve_abbrev (mon_file_table.c), carved from COMPS/GOBJI
    /// (carve 006-S3FS: SEPOB @056645 / SEPFS @042622 split NAME:TYPE, MIN ,B41 @056535 counts
    /// matches). Read opens only - a CREATE never resolves an abbreviation.
    /// </para>
    /// </remarks>
    public static AbbrevResult ResolveAbbreviated(string hostPath, out string resolved)
    {
        resolved = null;

        string dir = Path.GetDirectoryName(hostPath);
        if (string.IsNullOrEmpty(dir)) dir = ".";
        if (!Directory.Exists(dir)) return AbbrevResult.NotFound;

        string wantedBase = Path.GetFileName(hostPath);
        SplitNameAndType(wantedBase, out string wantName, out string wantType);

        string[] files = Directory.GetFiles(dir);
        int matches = 0;
        string found = null;

        for (int i = 0; i < files.Length; i++)
        {
            string haveBase = Path.GetFileName(files[i]);
            if (haveBase.Length == 0 || haveBase[0] == '.') continue;

            SplitNameAndType(haveBase, out string haveName, out string haveType);

            SintranNameCompare nameResult = SintranNameMatch.Compare(wantName, haveName);
            if (nameResult == SintranNameCompare.NoMatch) continue;

            SintranNameCompare typeResult = SintranNameMatch.Compare(wantType, haveType);
            if (typeResult == SintranNameCompare.NoMatch) continue;

            found = files[i];

            // An exact match on BOTH parts wins outright - the scan stops and cannot be ambiguous.
            if (nameResult == SintranNameCompare.ExactMatch && typeResult == SintranNameCompare.ExactMatch)
            {
                matches = 1;
                break;
            }

            matches++;
        }

        if (matches == 0) return AbbrevResult.NotFound;
        if (matches > 1) return AbbrevResult.Ambiguous;

        resolved = found;
        return AbbrevResult.Resolved;
    }

    /// <summary>Split a host base name into its NAME and TYPE parts on the last dot.</summary>
    private static void SplitNameAndType(string baseName, out string name, out string type)
    {
        int dot = baseName.LastIndexOf('.');
        if (dot >= 0)
        {
            name = baseName.Substring(0, dot);
            type = baseName.Substring(dot + 1);
        }
        else
        {
            name = baseName;
            type = string.Empty;
        }
    }

    /// <summary>
    /// Ensure directory exists, creating if necessary.
    /// </summary>
    /// <param name="path">Directory path to create</param>
    public static void EnsureDirectory(string path)
    {
        if (!string.IsNullOrEmpty(path) && !Directory.Exists(path))
        {
            Directory.CreateDirectory(path);
        }
    }

    /// <summary>
    /// Ensure parent directory of a file path exists.
    /// </summary>
    /// <param name="filePath">File path whose parent directory should exist</param>
    public static void EnsureParentDirectory(string filePath)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            EnsureDirectory(dir);
        }
    }

    /// <summary>
    /// Read SINTRAN string from byte array, handling 0x27 terminator.
    /// </summary>
    /// <param name="data">Byte array containing SINTRAN string</param>
    /// <param name="maxLength">Maximum characters to read</param>
    /// <returns>Decoded string</returns>
    public static string ReadSintranString(ReadOnlySpan<byte> data, int maxLength)
    {
        var sb = new StringBuilder();
        var limit = Math.Min(data.Length, maxLength);

        for (int i = 0; i < limit; i++)
        {
            if (data[i] == 0 || data[i] == StringTerminator)
            {
                break;
            }
            sb.Append((char)data[i]);
        }

        return sb.ToString();
    }

    /// <summary>
    /// Write a SINTRAN string into a FIXED-WIDTH field, appending the 0x27 terminator only when
    /// the value is shorter than the field.
    /// </summary>
    /// <param name="str">String to write.</param>
    /// <param name="buffer">Target buffer.</param>
    /// <param name="maxLength">Width of the FIELD in bytes - not "length including terminator".</param>
    /// <remarks>
    /// A FULL-LENGTH value fills the entire field with NO terminator; the 0x27 apostrophe is
    /// present ONLY when the value is shorter. `DESCRIPTION-FILE` (16 chars) occupies all 16 name
    /// bytes; `DESC` / `PSEG` / `DSEG` / `LINK` fill the 4-byte type field exactly; `NRF` is
    /// `NRF` + 0x27.
    /// <para>
    /// This used to cap at maxLength-1, reserving a terminator byte INSIDE the field - so
    /// `DESCRIPTION-FILE` stored as `DESCRIPTION-FIL` and `DESC` as `DES`. On the C side that same
    /// defect (ndmonlib 9db1961) made CONVERT-DOM-A03 die on SINTRAN error 56 resolving
    /// `DESCRIPTION-FILE:DESC` before doing any work. ObjectEntry.ToBuffer already had the right
    /// rule; this copy did not.
    /// </para>
    /// </remarks>
    public static void WriteSintranString(string str, Span<byte> buffer, int maxLength)
    {
        var field = Math.Min(maxLength, buffer.Length);
        var limit = Math.Min(str?.Length ?? 0, field);

        for (int i = 0; i < limit; i++)
        {
            buffer[i] = (byte)str![i];
        }

        // Terminator ONLY when the value is shorter than the field - never reserved inside it.
        if (limit < field)
        {
            buffer[limit] = StringTerminator;
        }
    }
}
