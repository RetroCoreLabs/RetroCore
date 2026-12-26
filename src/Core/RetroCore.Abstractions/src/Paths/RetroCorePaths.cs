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
using System.Text;
using System.Text.Json;
using RetroCore.Abstractions.Machines;

namespace RetroCore.Abstractions.Paths
{
    /// <summary>
    /// Cross-platform resolver for the RetroCore user-asset root and the per-machine folder layout underneath it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Replaces the Windows-only path logic in legacy
    /// <c>Emulated.HW.Common.Machine.Services.MachineDirectoryService</c> and the
    /// duplicate hard-coded chain in <c>Cli.Hosts.Catalogue.MachineCatalogue</c>.
    /// </para>
    /// <para>
    /// Since 2026-12-04 (Ronny's decision, house UI guide section 17) there are two places: the
    /// DATA ROOT (<see cref="GetRoot"/>: everything RetroCore keeps, in its own layout:
    /// <c>config.json</c> at the top, <c>Machines</c>, <c>Themes</c>, <c>Exports</c>, <c>Cache</c>,
    /// <c>Downloads</c>, <c>Screenshots</c>) and the hidden folder (<see cref="GetDataRoot"/>:
    /// <c>Logs</c> and <c>crash.log</c> only). The data root is named by the pointer file
    /// <c>%USERPROFILE%\RetroCore\data-root.json</c>. Both are worked out by RetroFrame's
    /// <c>AppFolders</c> in the hosts (the shared <c>Cli.Hosts</c> class <c>RetroCoreHome</c>),
    /// which tell this class with <see cref="UseFolders"/> before any machine starts. This package
    /// has no RetroFrame dependency, so it does not take those folders from RetroFrame: for code
    /// that no host gave folders to (a test, a small tool) it reads the same pointer file itself,
    /// and only reads it (<see cref="ResolveUserDataRoot()"/>).
    /// </para>
    /// <para>
    /// The pointer file replaced the <c>RETROCORE_ROOT</c> environment variable on 2026-12-04, and
    /// that variable is still not read. Since 2026-12-26 (Ronny's decision: one rule for Windows,
    /// WSL, Linux, macOS and GitHub Actions, for the programs and the tests alike) the environment
    /// variable <c>RETROCORE_HOME</c> names the data root when it is set, before the pointer file
    /// is looked at. A test that must not read or write the user's folders gives its own temporary
    /// folders with <see cref="UseFoldersUntilDisposed"/> (or, where the shared <c>Cli.Hosts</c>
    /// package is at hand, a <c>RetroCoreHome</c> over an <c>AppFolders</c> built with temporary
    /// roots).
    /// </para>
    /// <para><b>Resolution order of the data root</b> (first match wins):</para>
    /// <list type="number">
    ///   <item>
    ///     <description>The data root a host or a test gave with <see cref="UseFolders"/> (RetroFrame <c>AppFolders</c>; the hosts follow the same three steps below when they work it out).</description>
    ///   </item>
    ///   <item>
    ///     <description>Otherwise (code that never called <see cref="UseFolders"/>) the rule of <see cref="ResolveUserDataRoot()"/>, the same on every operating system: the folder the environment variable <c>RETROCORE_HOME</c> names, when it is set and not empty;</description>
    ///   </item>
    ///   <item>
    ///     <description>else the folder the pointer file <c>data-root.json</c> names, in the fixed folder <c>RetroCore</c> of the user's own folder (<c>%USERPROFILE%\RetroCore</c>, <c>~/RetroCore</c>);</description>
    ///   </item>
    ///   <item>
    ///     <description>else, with no pointer file, that fixed folder itself.</description>
    ///   </item>
    /// </list>
    /// <para>
    /// Until 2026-12-26 the second step was the platform's own folder instead
    /// (<see cref="GetPlatformRoot"/>: Windows <c>Documents\RetroCore</c>, macOS
    /// <c>~/Library/Application Support/RetroCore</c>, Linux <c>$XDG_DATA_HOME/retrocore</c> or
    /// <c>~/.local/share/retrocore</c>), which never read the pointer file. The programs and the
    /// tests then agreed only on a PC whose pointer file happened to name that folder; on Linux the
    /// programs used <c>~/RetroCore</c> and the tests looked in <c>~/.local/share/retrocore</c>.
    /// <see cref="GetPlatformRoot"/> is still there, for what it always meant: the place the files
    /// were in before 2026-12-04, which the hosts take over on their first start.
    /// </para>
    /// <para><b>Folder layout under the root</b>:</para>
    /// <code>
    /// ROOT/
    ///   Machines/
    ///     FOLDERNAME/                  from [Machine(FolderName="...")]
    ///       ROMs/                        firmware / system ROMs (MachineHome sibling) — see GetMachineRomsRoot
    ///       Nvram/                       battery-backed memory images (MachineHome sibling)
    ///       Media/                       media-tree root
    ///         Disks/                     MachineMediaType.Disks => %DISKS%
    ///         Tapes/                     %TAPES%
    ///         HardDisks/                 %HARDDISKS%
    /// </code>
    /// <para>
    /// ROMs live in <c>&lt;MachineHome&gt;/ROMs</c> — a direct child of the
    /// machine home, NOT under <c>Media/</c> (the same level as <c>Nvram/</c>).
    /// This is the single canonical location; use <see cref="GetMachineRomsRoot(string)"/>.
    /// </para>
    /// <para>
    /// The <see cref="Expand(string,string)"/> overloads accept the same <c>%VAR%</c>
    /// placeholders as the legacy startup-script engine in <c>DebugCommands.Scripts</c>,
    /// so existing INI files (<c>Sun4Script.ini</c>, <c>Tiki100Script.ini</c>, etc.) work
    /// unchanged. See <see cref="BuildVariables(string)"/> for the full variable list.
    /// </para>
    /// <para>
    /// Pure path resolution — never creates directories. Callers that need the folder to
    /// exist call <see cref="EnsureDirectory(string)"/> after resolving.
    /// </para>
    /// </remarks>
    public static class RetroCorePaths
    {
        /// <summary>
        /// Environment variable consulted on Linux per XDG Base Directory Spec. Read by
        /// <see cref="GetPlatformRoot"/> only (the place the files were in before 2026-12-04); the
        /// data root in use does not depend on it.
        /// </summary>
        public const string XdgDataHomeEnvironmentVariable = "XDG_DATA_HOME";

        /// <summary>
        /// The environment variable that names the data root when it is set and not empty
        /// (<c>RETROCORE_HOME</c>). It wins over the pointer file, on every operating system, for
        /// the programs and the tests alike (Ronny, 2026-12-26). See <see cref="ResolveUserDataRoot()"/>.
        /// </summary>
        public const string HomeEnvironmentVariable = "RETROCORE_HOME";

        /// <summary>
        /// The environment variable that names the folder of the test data files when it is set
        /// and not empty (<c>RETROCORE_TESTDATA</c>): the folder that holds one folder per group of
        /// test data files. Not set, the test data is in <see cref="TestDataSubfolder"/> of the
        /// data root. It is for a PC whose data root is in a folder that is copied to a cloud
        /// drive: the recorded processor tests are many gigabytes. See <see cref="GetTestDataRoot()"/>.
        /// </summary>
        public const string TestDataEnvironmentVariable = "RETROCORE_TESTDATA";

        /// <summary>
        /// Subfolder of the data root that holds the test data files, one folder per group
        /// (<c>DATAROOT/TestData/&lt;area&gt;/&lt;file&gt;</c>), when the environment variable
        /// <c>RETROCORE_TESTDATA</c> does not name another folder.
        /// </summary>
        public const string TestDataSubfolder = "TestData";

        /// <summary>
        /// The name of the fixed folder in the user's own folder (<c>%USERPROFILE%\RetroCore</c>,
        /// <c>~/RetroCore</c>): it holds the pointer file, and is the data root when there is no
        /// pointer file. The same name RetroFrame's <c>AppFolders.For("RetroCore")</c> uses.
        /// </summary>
        public const string FixedFolderName = "RetroCore";

        /// <summary>
        /// The name of the pointer file in the fixed folder: <c>{"dataRoot": "..."}</c> names the
        /// data root when it was moved. The same file RetroFrame's <c>AppFolders</c> writes
        /// (<c>AppFolders.PointerName</c>); this class only reads it.
        /// </summary>
        public const string PointerFileName = "data-root.json";

        /// <summary>The property of the pointer file that holds the data root's full path.</summary>
        private const string PointerProperty = "dataRoot";

        /// <summary>Subfolder under the root that contains all per-machine trees.</summary>
        public const string MachinesSubfolder = "Machines";

        /// <summary>Subfolder under each machine that contains media (disks, tapes, etc.). ROMs are NOT here — see <see cref="RomsSubfolder"/>.</summary>
        public const string MediaSubfolder = "Media";

        /// <summary>
        /// Canonical subfolder (a direct child of the machine home) that holds a
        /// machine's firmware / system ROM images. The single standard ROM
        /// location every machine and the generic ROM resolver use; declared on
        /// machines as <c>[MediaDirectory(MachineMediaType.Firmware, "ROMs")]</c>
        /// and resolved via <see cref="GetMachineRomsRoot(string)"/>.
        /// </summary>
        public const string RomsSubfolder = "ROMs";

        /// <summary>Folder name on Windows / macOS (capitalised RetroCore).</summary>
        private const string WindowsMacFolder = "RetroCore";

        /// <summary>Folder name on Linux (lower-case per XDG convention).</summary>
        private const string LinuxFolder = "retrocore";

        /// <summary>Subfolder of the data root that holds the user themes, one file per theme.</summary>
        public const string ThemesSubfolder = "Themes";

        /// <summary>Subfolder of the data root that holds machine exports (File &gt; Export machine).</summary>
        public const string ExportsSubfolder = "Exports";

        /// <summary>Subfolder of the hidden folder that holds the log files.</summary>
        public const string LogsSubfolder = "Logs";

        /// <summary>Subfolder of the data root that holds caches; what is in it may be deleted at any time.</summary>
        public const string CacheSubfolder = "Cache";

        /// <summary>The data root a host gave (<see cref="UseFolders"/>), or null.</summary>
        private static volatile string? _home;

        /// <summary>The hidden data folder a host gave (<see cref="UseFolders"/>), or null.</summary>
        private static volatile string? _data;

        // ── Root resolution ─────────────────────────────────────────────────

        /// <summary>
        /// Resolves the RetroCore DATA ROOT: everything RetroCore keeps, in its own layout
        /// (<c>config.json</c>, <c>Machines</c> with one folder per machine, <c>Themes</c>,
        /// <c>Exports</c>, <c>Cache</c>, <c>Downloads</c>, <c>Screenshots</c>).
        /// </summary>
        /// <remarks>
        /// <para>First match wins:</para>
        /// <list type="number">
        ///   <item><description>the data root a host or a test gave with <see cref="UseFolders"/>:
        ///   in the programs RetroFrame's <c>AppFolders.For("RetroCore")</c>, the folder the pointer
        ///   file <c>%USERPROFILE%\RetroCore\data-root.json</c> names (on Ronny's PC
        ///   <c>OneDrive\Documents\RetroCore</c>), or <c>%USERPROFILE%\RetroCore</c> itself when there
        ///   is no pointer;</description></item>
        ///   <item><description>otherwise (code that never calls <see cref="UseFolders"/>: a test, a
        ///   small tool, the legacy <c>Emulated.*</c> programs) the user's data root by the same rule
        ///   the programs follow, <see cref="ResolveUserDataRoot()"/>: the environment variable
        ///   <c>RETROCORE_HOME</c>, else the folder the pointer file names, else
        ///   <c>%USERPROFILE%\RetroCore</c> itself. Until 2026-12-26 this step was
        ///   <see cref="GetPlatformRoot"/>, which is another folder on Linux and macOS and never read
        ///   the pointer file.</description></item>
        /// </list>
        /// <para>The second step reads the variable and the pointer file on every call, so a change
        /// of either is seen at once and nothing stale is kept. A host that asks often gives its
        /// folders with <see cref="UseFolders"/>, which costs one field read.</para>
        /// </remarks>
        /// <returns>Absolute path to the data root.</returns>
        /// <exception cref="InvalidDataException">
        /// Thrown when no folders were given and the pointer file is there but cannot be read or
        /// names no folder by its full path; the text names the file.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when no folders were given and <c>RETROCORE_HOME</c> is set to something that is
        /// not a full path, or the user's own folder cannot be found.
        /// </exception>
        public static string GetRoot()
        {
            string? home = _home;
            if (home != null)
            {
                return home;
            }
            return ResolveUserDataRoot();
        }

        /// <summary>
        /// Works out the user's data root by the ONE rule every program and every test follows, on
        /// Windows, WSL, Linux, macOS and GitHub Actions alike (Ronny's decision, 2026-12-26),
        /// whatever folders were given with <see cref="UseFolders"/>.
        /// </summary>
        /// <remarks>
        /// <para>First match wins:</para>
        /// <list type="number">
        ///   <item><description>the environment variable <c>RETROCORE_HOME</c>
        ///   (<see cref="HomeEnvironmentVariable"/>), when it is set and not empty or blank: the
        ///   folder it names is the data root, and the pointer file is not looked at;</description></item>
        ///   <item><description>else the folder named by the pointer file <c>data-root.json</c>
        ///   (<c>{"dataRoot": "..."}</c>) in the fixed folder <c>RetroCore</c> of the user's own
        ///   folder (<see cref="GetFixedFolder"/>), which is there when the data root was moved or
        ///   an older folder was taken over;</description></item>
        ///   <item><description>else, with no pointer file, the fixed folder itself.</description></item>
        /// </list>
        /// <para>Nothing is made, written or repaired here: the pointer file belongs to RetroFrame's
        /// <c>AppFolders</c> (the hosts' <c>RetroCoreHome</c>), which writes it; this method only
        /// reads it. The folder returned need not exist.</para>
        /// <para>A pointer file that is there but broken is an error, said plainly with the file's
        /// name. It is never passed over in favour of the fixed folder: that would send a test or a
        /// tool to an empty folder without a word, and every ROM would then look "not installed".</para>
        /// <para>Not followed here: RetroFrame once moves a pointer left by a build of the morning
        /// of 2026-12-04 (<c>home.json</c> in the hidden folder) into the fixed folder. That is a
        /// write, and the programs do it at their next start.</para>
        /// </remarks>
        /// <returns>Absolute path to the user's data root.</returns>
        /// <exception cref="InvalidDataException">
        /// Thrown when the pointer file is there but cannot be read, is not JSON, or names no folder
        /// by its full path; the text names the file.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when <c>RETROCORE_HOME</c> is set to something that is not a full path, or the
        /// user's own folder cannot be found (and <c>RETROCORE_HOME</c> is not set).
        /// </exception>
        public static string ResolveUserDataRoot()
        {
            return ResolveUserDataRoot(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                Environment.GetEnvironmentVariable(HomeEnvironmentVariable));
        }

        /// <summary>
        /// Does the work of <see cref="ResolveUserDataRoot()"/> with the user's own folder and the
        /// variable's value given by the caller, so the tests of the rule use temporary folders and
        /// never read the real profile or the real variable of the machine.
        /// </summary>
        /// <param name="profileFolder">
        /// The user's own folder (<c>%USERPROFILE%</c>, <c>~</c>); the fixed folder is
        /// <c>RetroCore</c> in it. It is not looked at when the variable names the data root.
        /// </param>
        /// <param name="variableValue">The value of <c>RETROCORE_HOME</c>, or null when it is not set.</param>
        /// <returns>Absolute path to the data root.</returns>
        /// <exception cref="InvalidDataException">
        /// Thrown when the pointer file is there but cannot be read, is not JSON, or names no folder
        /// by its full path; the text names the file.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the variable's value is not a full path, or the variable is not set and
        /// <paramref name="profileFolder"/> is empty.
        /// </exception>
        internal static string ResolveUserDataRoot(string? profileFolder, string? variableValue)
        {
            // 1. The variable wins over everything.
            string? given = HomeFromVariableValue(variableValue);
            if (given != null)
            {
                return given;
            }

            // 2. The pointer file in the fixed folder, when there is one.
            string fixedFolder = FixedFolderUnder(profileFolder);
            string pointer = Path.Combine(fixedFolder, PointerFileName);
            if (File.Exists(pointer))
            {
                return ReadPointer(pointer);
            }

            // 3. No pointer file: the fixed folder is the data root.
            return fixedFolder;
        }

        /// <summary>
        /// Gives the data root the environment variable <c>RETROCORE_HOME</c> names, or null when
        /// the variable is not set, empty or blank. The hosts ask this at start, so the programs
        /// and the tests read the variable in one place.
        /// </summary>
        /// <returns>Absolute path to the folder the variable names, or null.</returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the variable is set to something that is not a full path.
        /// </exception>
        public static string? GetHomeFromEnvironment()
        {
            return HomeFromVariableValue(Environment.GetEnvironmentVariable(HomeEnvironmentVariable));
        }

        /// <summary>
        /// Does the work of <see cref="GetHomeFromEnvironment"/> with the variable's value given by
        /// the caller, so a test never sets the real variable of the machine. Public because the
        /// hosts' <c>RetroCoreHome</c> (another package) reads the variable through it too.
        /// </summary>
        /// <param name="variableValue">The value of <c>RETROCORE_HOME</c>, or null when it is not set.</param>
        /// <returns>Absolute path to the folder the value names; null when the value is null, empty or blank.</returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the value is not a full path: a path that depends on the folder the program
        /// was started in would name a different data root from one start to the next.
        /// </exception>
        public static string? HomeFromVariableValue(string? variableValue)
        {
            return FolderFromVariableValue(variableValue, HomeEnvironmentVariable, "the RetroCore data folder");
        }

        /// <summary>
        /// Reads a folder out of the value of an environment variable: the one way
        /// <c>RETROCORE_HOME</c> and <c>RETROCORE_TESTDATA</c> are both read.
        /// </summary>
        /// <param name="variableValue">The variable's value, or null when it is not set.</param>
        /// <param name="variableName">The variable's name, for the text of the error.</param>
        /// <param name="what">What the folder is, for the text of the error ("the RetroCore data folder").</param>
        /// <returns>Absolute path to the folder the value names; null when the value is null, empty or blank.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the value is not a full path.</exception>
        private static string? FolderFromVariableValue(string? variableValue, string variableName, string what)
        {
            if (string.IsNullOrWhiteSpace(variableValue))
            {
                return null;
            }
            // Quotes around the value are a common slip in a shell line (set X="C:\a b"); they are
            // not part of the folder's name.
            string folder = variableValue.Trim().Trim('"').Trim();
            if (folder.Length == 0)
            {
                return null;
            }
            if (!Path.IsPathFullyQualified(folder))
            {
                throw new InvalidOperationException("The environment variable " + variableName
                    + " must name " + what + " by its full path; it is set to '" + variableValue + "'.");
            }
            return Path.GetFullPath(folder);
        }

        // ── Test data ───────────────────────────────────────────────────────

        /// <summary>
        /// Resolves the folder of the test data files: the folder that holds one folder per group
        /// of files (<c>&lt;this folder&gt;/&lt;area&gt;/&lt;file&gt;</c>). This is the ONE place
        /// that decides it; the tests' data file helper, the <c>retrocore-roms</c> copy program
        /// and everything else ask here.
        /// </summary>
        /// <remarks>
        /// <para>First match wins:</para>
        /// <list type="number">
        ///   <item><description>the environment variable <c>RETROCORE_TESTDATA</c>
        ///   (<see cref="TestDataEnvironmentVariable"/>), when it is set and not empty or blank: the
        ///   folder it names IS the test data folder, whatever the data root is, also a data root a
        ///   host or a test gave with <see cref="UseFolders"/> (the files are where the variable
        ///   says, and nowhere else);</description></item>
        ///   <item><description>else <c>TestData</c> in the data root in use
        ///   (<see cref="GetRoot"/>), where it always was.</description></item>
        /// </list>
        /// <para>The variable is for a PC whose data root is inside a folder that is copied to a
        /// cloud drive: the recorded processor instruction tests are about 12 GB, and they need
        /// not be there.</para>
        /// <para>The variable is read on every call. Nothing is made: the folder returned need not
        /// exist.</para>
        /// </remarks>
        /// <returns>Absolute path to the test data folder.</returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when <c>RETROCORE_TESTDATA</c> is set to something that is not a full path; and,
        /// when it is not set, for the reasons <see cref="GetRoot"/> gives.
        /// </exception>
        /// <exception cref="InvalidDataException">
        /// Thrown, when <c>RETROCORE_TESTDATA</c> is not set, for the reason <see cref="GetRoot"/> gives.
        /// </exception>
        public static string GetTestDataRoot()
        {
            return GetTestDataRoot(Environment.GetEnvironmentVariable(TestDataEnvironmentVariable));
        }

        /// <summary>
        /// Does the work of <see cref="GetTestDataRoot()"/> with the variable's value given by the
        /// caller, so the tests of the rule never set the real variable of the machine. The data
        /// root is the one in use (<see cref="GetRoot"/>); a test gives a temporary one with
        /// <see cref="UseFoldersUntilDisposed"/>. The data root is not asked for when the variable
        /// names the folder.
        /// </summary>
        /// <param name="variableValue">The value of <c>RETROCORE_TESTDATA</c>, or null when it is not set.</param>
        /// <returns>Absolute path to the test data folder.</returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the variable's value is not a full path; and, when it names no folder, for
        /// the reasons <see cref="GetRoot"/> gives.
        /// </exception>
        internal static string GetTestDataRoot(string? variableValue)
        {
            string? given = TestDataFromVariableValue(variableValue);
            if (given != null)
            {
                return given;
            }
            return Path.Combine(GetRoot(), TestDataSubfolder);
        }

        /// <summary>
        /// Gives the test data folder the environment variable <c>RETROCORE_TESTDATA</c> names, or
        /// null when the variable is not set, empty or blank (the test data is then in
        /// <c>TestData</c> of the data root). For a program that says in its start text whether
        /// the variable is in force; the folder itself comes from <see cref="GetTestDataRoot()"/>.
        /// </summary>
        /// <returns>Absolute path to the folder the variable names, or null.</returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the variable is set to something that is not a full path.
        /// </exception>
        public static string? GetTestDataFromEnvironment()
        {
            return TestDataFromVariableValue(Environment.GetEnvironmentVariable(TestDataEnvironmentVariable));
        }

        /// <summary>
        /// Does the work of <see cref="GetTestDataFromEnvironment"/> with the variable's value
        /// given by the caller. The value is read the same way as <c>RETROCORE_HOME</c>
        /// (<see cref="HomeFromVariableValue"/>): spaces and quotes around it are taken off, and it
        /// must be a full path.
        /// </summary>
        /// <param name="variableValue">The value of <c>RETROCORE_TESTDATA</c>, or null when it is not set.</param>
        /// <returns>Absolute path to the folder the value names; null when the value is null, empty or blank.</returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the value is not a full path: a path that depends on the folder the program
        /// was started in would name a different test data folder from one start to the next.
        /// </exception>
        internal static string? TestDataFromVariableValue(string? variableValue)
        {
            return FolderFromVariableValue(variableValue, TestDataEnvironmentVariable, "the folder of the test data files");
        }

        /// <summary>
        /// Gives the fixed folder: <c>RetroCore</c> in the user's own folder
        /// (<c>%USERPROFILE%\RetroCore</c>, <c>~/RetroCore</c>). It holds the pointer file, and is
        /// the data root when there is no pointer file. The same folder as RetroFrame's
        /// <c>AppFolders.For("RetroCore").DefaultHome</c>, which is built from
        /// <see cref="Environment.SpecialFolder.UserProfile"/> too (a test in the hosting package
        /// holds the two together).
        /// </summary>
        /// <returns>Absolute path to the fixed folder; it is not made here.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the user's own folder cannot be found.</exception>
        public static string GetFixedFolder()
        {
            return FixedFolderUnder(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        }

        /// <summary>The fixed folder under a given user folder; refuses an empty user folder.</summary>
        /// <param name="profileFolder">The user's own folder.</param>
        /// <returns>The fixed folder's path.</returns>
        private static string FixedFolderUnder(string? profileFolder)
        {
            if (string.IsNullOrWhiteSpace(profileFolder))
            {
                // No user folder (a service account or a container with no HOME): a relative
                // "RetroCore" would land in whatever folder the program was started in.
                throw new InvalidOperationException("The user's own folder could not be found, so the RetroCore data folder is not known. "
                    + "Set the environment variable " + HomeEnvironmentVariable + " to the data folder's full path.");
            }
            return Path.Combine(profileFolder, FixedFolderName);
        }

        /// <summary>
        /// Reads the data root out of a pointer file that is there. Never writes, and never gives a
        /// stand-in folder for a file it cannot make sense of.
        /// </summary>
        /// <param name="pointer">The pointer file, a full path.</param>
        /// <returns>Absolute path to the data root the file names.</returns>
        /// <exception cref="InvalidDataException">
        /// Thrown when the file cannot be read, is not JSON, or has no <c>dataRoot</c> text that is
        /// a full path.
        /// </exception>
        private static string ReadPointer(string pointer)
        {
            const string HowToMend = " Mend the file, delete it (the data folder is then the folder it is in), or set the environment variable "
                + HomeEnvironmentVariable + " to the data folder's full path.";

            string text;
            try
            {
                text = File.ReadAllText(pointer);
            }
            catch (IOException ex)
            {
                throw new InvalidDataException("The RetroCore pointer file " + pointer + " could not be read: " + ex.Message + HowToMend, ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new InvalidDataException("The RetroCore pointer file " + pointer + " could not be read: " + ex.Message + HowToMend, ex);
            }

            string? root;
            try
            {
                using (JsonDocument document = JsonDocument.Parse(text))
                {
                    JsonElement top = document.RootElement;
                    root = top.ValueKind == JsonValueKind.Object
                        && top.TryGetProperty(PointerProperty, out JsonElement value)
                        && value.ValueKind == JsonValueKind.String
                            ? value.GetString()
                            : null;
                }
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("The RetroCore pointer file " + pointer + " is damaged (it is not JSON): " + ex.Message + HowToMend, ex);
            }

            if (string.IsNullOrWhiteSpace(root))
            {
                throw new InvalidDataException("The RetroCore pointer file " + pointer + " names no data folder: it must hold {\"" + PointerProperty + "\": \"<full path>\"}." + HowToMend);
            }
            if (!Path.IsPathFullyQualified(root))
            {
                throw new InvalidDataException("The RetroCore pointer file " + pointer + " names the data folder '" + root + "', which is not a full path." + HowToMend);
            }
            return Path.GetFullPath(root);
        }

        /// <summary>
        /// Resolves the folder of the program-wide settings files: <c>config.json</c> and
        /// <c>preferences.txt</c> (the theme choice and the other program-wide choices). It is the
        /// data root itself: RetroCore keeps its own layout there, with <c>config.json</c> at the top
        /// where it always was (Ronny, 2026-12-04: nothing is moved).
        /// </summary>
        /// <returns>Absolute path to the data root.</returns>
        public static string GetSettingsRoot()
        {
            return GetRoot();
        }

        /// <summary>
        /// Resolves the user themes folder: <c>DATAROOT/Themes</c>, one file per theme.
        /// </summary>
        /// <returns>Absolute path to the themes folder.</returns>
        public static string GetThemesRoot()
        {
            return Path.Combine(GetRoot(), ThemesSubfolder);
        }

        /// <summary>
        /// Resolves the exports folder: <c>DATAROOT/Exports</c>, where File &gt; Export machine saves by default.
        /// </summary>
        /// <returns>Absolute path to the exports folder.</returns>
        public static string GetExportsRoot()
        {
            return Path.Combine(GetRoot(), ExportsSubfolder);
        }

        /// <summary>
        /// Resolves the hidden folder: what nobody needs to see (<c>Logs</c> and <c>crash.log</c>).
        /// It never moves.
        /// </summary>
        /// <remarks>
        /// The folder a host or a test gave with <see cref="UseFolders"/> (in the programs
        /// <c>%LOCALAPPDATA%\RetroCore</c>, RetroFrame's <c>AppFolders.Data</c>); else the data root
        /// (<see cref="GetRoot"/>).
        /// </remarks>
        /// <returns>Absolute path to the hidden folder.</returns>
        public static string GetDataRoot()
        {
            string? data = _data;
            if (data != null)
            {
                return data;
            }
            return GetRoot();
        }

        /// <summary>
        /// Resolves the log folder: <c>HIDDEN/Logs</c> (RetroFrame's <c>AppFolders.Logs</c> in the programs).
        /// </summary>
        /// <returns>Absolute path to the log folder.</returns>
        public static string GetLogsRoot()
        {
            return Path.Combine(GetDataRoot(), LogsSubfolder);
        }

        /// <summary>
        /// Resolves the cache folder: <c>DATAROOT/Cache</c>, where it always was. What is in it may be
        /// deleted at any time.
        /// </summary>
        /// <returns>Absolute path to the cache folder.</returns>
        public static string GetCacheRoot()
        {
            return Path.Combine(GetRoot(), CacheSubfolder);
        }

        /// <summary>
        /// Gets a value indicating whether a host or a test gave the folders with
        /// <see cref="UseFolders"/>. False in a program that never did (the legacy <c>Emulated.*</c>
        /// programs, a test that gave none): <see cref="GetRoot"/> then gives the user's own data
        /// root (<see cref="ResolveUserDataRoot()"/>), and nothing should be made there unasked.
        /// </summary>
        public static bool HasGivenFolders
        {
            get { return _home != null; }
        }

        /// <summary>
        /// Tells this class the data root and the hidden folder in use (RetroFrame
        /// <c>AppFolders</c>), or forgets them when both are null. Called by the shared
        /// <c>Cli.Hosts</c> class <c>RetroCoreHome</c> at start and after the data root was moved.
        /// </summary>
        /// <param name="home">The data root, a full path; null to forget.</param>
        /// <param name="data">The hidden folder (logs, crash.log), a full path; null to forget.</param>
        /// <exception cref="ArgumentException">Thrown when a folder is given that is not a full path.</exception>
        public static void UseFolders(string? home, string? data)
        {
            if (home != null && !Path.IsPathFullyQualified(home))
                throw new ArgumentException("The data root must be a full path.", nameof(home));
            if (data != null && !Path.IsPathFullyQualified(data))
                throw new ArgumentException("The hidden folder must be a full path.", nameof(data));
            _home = home == null ? null : Path.GetFullPath(home);
            _data = data == null ? null : Path.GetFullPath(data);
        }

        /// <summary>
        /// Uses a test's own folders until the returned scope is disposed, then puts back the folders
        /// that were in use before. This is how a test keeps out of the user's folders since the
        /// <c>RETROCORE_ROOT</c> environment variable went away (2026-12-04).
        /// </summary>
        /// <param name="home">The data root to use, a full path (a temporary folder).</param>
        /// <param name="data">The hidden folder to use, a full path; often the same temporary folder.</param>
        /// <returns>The scope; dispose it to put the earlier folders back.</returns>
        /// <exception cref="ArgumentException">Thrown when a folder is not a full path.</exception>
        public static FoldersScope UseFoldersUntilDisposed(string home, string data)
        {
            if (string.IsNullOrWhiteSpace(home))
                throw new ArgumentException("A data root is required.", nameof(home));
            if (string.IsNullOrWhiteSpace(data))
                throw new ArgumentException("A hidden folder is required.", nameof(data));
            FoldersScope scope = new FoldersScope(_home, _data);
            UseFolders(home, data);
            return scope;
        }

        /// <summary>
        /// Gives the path of a settings file in the settings folder (<see cref="GetSettingsRoot"/>,
        /// the data root itself), such as <c>DATAROOT/config.json</c>, where it always was.
        /// </summary>
        /// <param name="fileName">The file name, such as <c>config.json</c>.</param>
        /// <returns>The path to read.</returns>
        public static string GetSettingsFileToRead(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
                throw new ArgumentException("fileName is required.", nameof(fileName));
            return Path.Combine(GetSettingsRoot(), fileName);
        }

        /// <summary>
        /// Resolves the user's own RetroCore folder of the platform, whatever folders were given:
        /// the folder a test must never write to. Until 2026-12-04 everything lived here (on
        /// Windows <c>Documents\RetroCore</c>, which is <c>OneDrive\Documents\RetroCore</c> when
        /// Documents is redirected), and it is still the data root there: on the first start the
        /// hosts take it over (its marker file is written into it and the pointer file names it),
        /// and nothing is copied or moved.
        /// </summary>
        /// <remarks>
        /// This is the OLD per-system place and nothing more. It is NOT where the data root is
        /// looked for: until 2026-12-26 <see cref="GetRoot"/> fell back to it, and since then
        /// <see cref="GetRoot"/> follows <see cref="ResolveUserDataRoot()"/> (the variable, the
        /// pointer file, the fixed folder). On a PC whose first start took this folder over the two
        /// are the same folder, because the pointer file names it.
        /// </remarks>
        /// <returns>Absolute path to the platform's user-asset root.</returns>
        public static string GetPlatformRoot()
        {
            if (OperatingSystem.IsWindows())
            {
                string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                return Path.Combine(documents, WindowsMacFolder);
            }

            if (OperatingSystem.IsMacOS())
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                return Path.Combine(home, "Library", "Application Support", WindowsMacFolder);
            }

            // Linux / *BSD / anything else — XDG Base Directory Specification.
            string? xdg = Environment.GetEnvironmentVariable(XdgDataHomeEnvironmentVariable);
            if (string.IsNullOrEmpty(xdg))
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                xdg = Path.Combine(home, ".local", "share");
            }
            return Path.Combine(xdg, LinuxFolder);
        }

        /// <summary>Returns the path to <c>ROOT/Machines</c>.</summary>
        /// <returns>Absolute path to the parent of every per-machine tree.</returns>
        public static string GetMachinesRoot()
        {
            return Path.Combine(GetRoot(), MachinesSubfolder);
        }

        /// <summary>Returns the path to <c>ROOT/Machines/FOLDERNAME</c>.</summary>
        /// <param name="folderName">Per-machine folder name as declared by <see cref="MachineAttribute.FolderName"/>.</param>
        /// <returns>Absolute path to the machine's home folder.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="folderName"/> is null, empty, or whitespace.</exception>
        public static string GetMachineHome(string folderName)
        {
            if (string.IsNullOrWhiteSpace(folderName))
                throw new ArgumentException("folderName is required.", nameof(folderName));
            return Path.Combine(GetMachinesRoot(), folderName);
        }

        /// <summary>Returns the path to <c>ROOT/Machines/FOLDERNAME/Media</c>.</summary>
        /// <param name="folderName">Per-machine folder name as declared by <see cref="MachineAttribute.FolderName"/>.</param>
        /// <returns>Absolute path to the machine's media root.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="folderName"/> is null, empty, or whitespace.</exception>
        public static string GetMachineMediaRoot(string folderName)
        {
            return Path.Combine(GetMachineHome(folderName), MediaSubfolder);
        }

        /// <summary>Returns the canonical ROM directory <c>ROOT/Machines/FOLDERNAME/ROMs</c>.</summary>
        /// <param name="folderName">Per-machine folder name as declared by <see cref="MachineAttribute.FolderName"/>.</param>
        /// <returns>Absolute path to the machine's ROM folder (a direct child of the machine home, NOT under <c>Media/</c>).</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="folderName"/> is null, empty, or whitespace.</exception>
        public static string GetMachineRomsRoot(string folderName)
        {
            return Path.Combine(GetMachineHome(folderName), RomsSubfolder);
        }

        /// <summary>Returns the path to a specific media subfolder under the machine.</summary>
        /// <remarks>
        /// The folder name uses the enum's name (<c>Disks</c>, <c>HardDisks</c>, etc.) so the
        /// resolved path matches the legacy on-disk layout used by <c>MachineDirectoryService</c>.
        /// </remarks>
        /// <param name="folderName">Per-machine folder name as declared by <see cref="MachineAttribute.FolderName"/>.</param>
        /// <param name="mediaType">Category of media (Disks, Tapes, HardDisks, etc.).</param>
        /// <param name="subPath">Optional subdirectory below the media folder (e.g. <c>"Drive8"</c>). Pass <c>null</c> or empty for the bare media root.</param>
        /// <returns>Absolute path to the requested media folder.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="folderName"/> is null, empty, or whitespace.</exception>
        public static string GetMediaPath(string folderName, MachineMediaType mediaType, string? subPath = null)
        {
            // Firmware/ROMs is the one media kind that lives OUTSIDE the Media
            // tree — directly under the machine home as <MachineHome>/ROMs (a
            // sibling of Nvram). Resolving it here the same way the firmware
            // loaders do keeps the ROM location identical across the host UI,
            // %FIRMWARE% startup scripts, and RomManager.
            string root = mediaType == MachineMediaType.Firmware
                ? GetMachineRomsRoot(folderName)
                : Path.Combine(GetMachineMediaRoot(folderName), mediaType.ToString());
            return string.IsNullOrEmpty(subPath) ? root : Path.Combine(root, subPath);
        }

        // ── Machine identity (attribute → folder name) ──────────────────────

        /// <summary>Resolves a machine type's folder name from its <see cref="MachineAttribute"/>.</summary>
        /// <remarks>
        /// Reads <see cref="MachineAttribute.FolderName"/> when present; otherwise strips a
        /// trailing <c>"Machine"</c> from the class name (so <c>CpmZ80Machine</c> resolves to
        /// <c>CpmZ80</c>). Mirrors the legacy <c>MachineDirectoryService.GetMachineFolderName</c>
        /// fallback.
        /// </remarks>
        /// <param name="machineType">Concrete machine type to inspect.</param>
        /// <returns>Folder name for the machine.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="machineType"/> is null.</exception>
        public static string GetMachineFolderName(Type machineType)
        {
            if (machineType == null) throw new ArgumentNullException(nameof(machineType));

            MachineAttribute? attr = machineType.GetCustomAttribute<MachineAttribute>(inherit: false);
            if (attr != null && !string.IsNullOrEmpty(attr.FolderName))
            {
                return attr.FolderName;
            }

            string name = machineType.Name;
            const string suffix = "Machine";
            if (name.Length > suffix.Length && name.EndsWith(suffix, StringComparison.Ordinal))
            {
                return name.Substring(0, name.Length - suffix.Length);
            }
            return name;
        }

        /// <summary>Returns <see cref="GetMachineHome(string)"/> for the given machine type.</summary>
        /// <param name="machineType">Concrete machine type to inspect.</param>
        /// <returns>Absolute path to the machine's home folder.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="machineType"/> is null.</exception>
        public static string GetMachineHome(Type machineType)
        {
            return GetMachineHome(GetMachineFolderName(machineType));
        }

        /// <summary>Returns <see cref="GetMachineMediaRoot(string)"/> for the given machine type.</summary>
        /// <param name="machineType">Concrete machine type to inspect.</param>
        /// <returns>Absolute path to the machine's media root.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="machineType"/> is null.</exception>
        public static string GetMachineMediaRoot(Type machineType)
        {
            return GetMachineMediaRoot(GetMachineFolderName(machineType));
        }

        /// <summary>Returns <see cref="GetMachineRomsRoot(string)"/> for the given machine type.</summary>
        /// <param name="machineType">Concrete machine type to inspect.</param>
        /// <returns>Absolute path to the machine's canonical ROM folder.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="machineType"/> is null.</exception>
        public static string GetMachineRomsRoot(Type machineType)
        {
            return GetMachineRomsRoot(GetMachineFolderName(machineType));
        }

        /// <summary>Returns <see cref="GetMediaPath(string,MachineMediaType,string?)"/> for the given machine type.</summary>
        /// <param name="machineType">Concrete machine type to inspect.</param>
        /// <param name="mediaType">Category of media (Disks, Tapes, HardDisks, etc.).</param>
        /// <param name="subPath">Optional subdirectory below the media folder. Pass <c>null</c> or empty for the bare media root.</param>
        /// <returns>Absolute path to the requested media folder.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="machineType"/> is null.</exception>
        public static string GetMediaPath(Type machineType, MachineMediaType mediaType, string? subPath = null)
        {
            return GetMediaPath(GetMachineFolderName(machineType), mediaType, subPath);
        }

        /// <summary>
        /// Resolves a machine's media folder for a category HONOURING the machine's
        /// <see cref="MediaDirectoryAttribute"/> declaration — i.e. the actual folder the
        /// machine class advertises (e.g. <c>[MediaDirectory(HardDisks, "Disks")]</c> ⇒
        /// <c>Media/Disks</c>), not the bare enum name. Falls back to the enum-name folder
        /// (<see cref="GetMediaPath(Type,MachineMediaType,string?)"/>) when the machine
        /// declares no <see cref="MediaDirectoryAttribute"/> for the category.
        /// </summary>
        /// <param name="machineType">Concrete machine type to inspect.</param>
        /// <param name="mediaType">Category of media.</param>
        /// <param name="subPath">Optional subdirectory / filename below the media folder.</param>
        /// <returns>Absolute path to the machine's declared media folder for the category.</returns>
        public static string GetDeclaredMediaPath(Type machineType, MachineMediaType mediaType, string? subPath = null)
        {
            if (machineType == null)
            {
                throw new ArgumentNullException(nameof(machineType));
            }

            // Firmware/ROMs lives outside the Media tree — defer entirely to the standard resolver.
            if (mediaType == MachineMediaType.Firmware)
            {
                return GetMediaPath(machineType, mediaType, subPath);
            }

            MediaDirectoryAttribute[] attrs = MediaDirectoryAttribute.ForMachine(machineType);
            for (int i = 0; i < attrs.Length; i++)
            {
                MediaDirectoryAttribute a = attrs[i];
                if (a.MediaType == mediaType && !string.IsNullOrEmpty(a.SubPath))
                {
                    string dir = Path.Combine(GetMachineMediaRoot(GetMachineFolderName(machineType)), a.SubPath);
                    return string.IsNullOrEmpty(subPath) ? dir : Path.Combine(dir, subPath);
                }
            }

            // No declaration for this category → the enum-name convention.
            return GetMediaPath(machineType, mediaType, subPath);
        }

        // ── Script-variable substitution (% VAR %) ──────────────────────────

        /// <summary>Builds the case-insensitive <c>%VAR%</c> dictionary for the given machine.</summary>
        /// <remarks>
        /// <para>
        /// Variables match the names exposed by the legacy startup-script engine, so existing
        /// <c>.ini</c> scripts keep working when fed through <see cref="Expand(string,string)"/>.
        /// </para>
        /// <para>Variables produced:</para>
        /// <list type="bullet">
        ///   <item>
        ///     <description><c>RETROCORE_ROOT</c> — the data root from <see cref="GetRoot"/> (a script variable only; no environment variable is read).</description>
        ///   </item>
        ///   <item>
        ///     <description><c>MACHINEFOLDER</c> — bare folder name (e.g. <c>CpmZ80</c>).</description>
        ///   </item>
        ///   <item>
        ///     <description><c>MACHINEHOME</c> — value of <see cref="GetMachineHome(string)"/>.</description>
        ///   </item>
        ///   <item>
        ///     <description><c>MACHINE_MEDIA</c> — value of <see cref="GetMachineMediaRoot(string)"/>.</description>
        ///   </item>
        ///   <item>
        ///     <description>One entry per <see cref="MachineMediaType"/> using its <see cref="MachineMediaScriptVariableNames.GetName(MachineMediaType)"/> name (<c>DISKS</c>, <c>TAPES</c>, <c>HARDDISKS</c>, ...).</description>
        ///   </item>
        ///   <item>
        ///     <description>A <c>MEDIA_</c>-prefixed alias for each media type (<c>MEDIA_DISKS</c>, <c>MEDIA_TAPES</c>, ...) — same value, kept for legacy script compatibility.</description>
        ///   </item>
        /// </list>
        /// </remarks>
        /// <param name="folderName">Per-machine folder name as declared by <see cref="MachineAttribute.FolderName"/>.</param>
        /// <returns>Case-insensitive dictionary keyed by variable name (no leading or trailing <c>%</c>).</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="folderName"/> is null, empty, or whitespace.</exception>
        public static IReadOnlyDictionary<string, string> BuildVariables(string folderName)
        {
            if (string.IsNullOrWhiteSpace(folderName))
                throw new ArgumentException("folderName is required.", nameof(folderName));

            Dictionary<string, string> vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            vars["RETROCORE_ROOT"] = GetRoot();
            vars["MACHINEFOLDER"] = folderName;
            vars["MACHINEHOME"] = GetMachineHome(folderName);
            vars["MACHINE_MEDIA"] = GetMachineMediaRoot(folderName);
            vars["MACHINE_ROMS"] = GetMachineRomsRoot(folderName);

            MachineMediaType[] types = (MachineMediaType[])Enum.GetValues(typeof(MachineMediaType));
            for (int i = 0; i < types.Length; i++)
            {
                MachineMediaType t = types[i];
                string canonical = MachineMediaScriptVariableNames.GetName(t);
                string path = GetMediaPath(folderName, t);
                vars[canonical] = path;
                vars["MEDIA_" + t.ToString().ToUpperInvariant()] = path;
            }

            return vars;
        }

        /// <summary>Builds the variable dictionary for the given machine type.</summary>
        /// <param name="machineType">Concrete machine type to inspect.</param>
        /// <returns>Case-insensitive dictionary keyed by variable name (no leading or trailing <c>%</c>).</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="machineType"/> is null.</exception>
        public static IReadOnlyDictionary<string, string> BuildVariables(Type machineType)
        {
            return BuildVariables(GetMachineFolderName(machineType));
        }

        /// <summary>Replaces <c>%VAR%</c> placeholders in <paramref name="template"/> using <paramref name="variables"/>.</summary>
        /// <remarks>
        /// Lookup is case-insensitive. Unknown placeholders are left intact, so a stray
        /// percent sign in a Windows path like <c>%TEMP%\foo</c> will not blow up. Literal
        /// <c>%%</c> pairs and unclosed trailing percent signs are preserved verbatim.
        /// </remarks>
        /// <param name="template">Input string that may contain zero or more <c>%VAR%</c> placeholders.</param>
        /// <param name="variables">Case-insensitive dictionary of variable values; typically the result of <see cref="BuildVariables(string)"/>.</param>
        /// <returns>The expanded string with all known placeholders substituted.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="variables"/> is null and <paramref name="template"/> contains a <c>%</c> sign.</exception>
        public static string Expand(string template, IReadOnlyDictionary<string, string> variables)
        {
            if (string.IsNullOrEmpty(template) || template.IndexOf('%') < 0) return template;
            if (variables == null) throw new ArgumentNullException(nameof(variables));

            StringBuilder sb = new StringBuilder(template.Length);
            int i = 0;
            int len = template.Length;
            while (i < len)
            {
                int open = template.IndexOf('%', i);
                if (open < 0)
                {
                    sb.Append(template, i, len - i);
                    break;
                }
                int close = template.IndexOf('%', open + 1);
                if (close < 0)
                {
                    sb.Append(template, i, len - i);
                    break;
                }

                sb.Append(template, i, open - i);
                int nameLen = close - open - 1;
                if (nameLen <= 0)
                {
                    // Literal "%%" (or "%") — emit as-is, advance past closing %.
                    sb.Append(template, open, close - open + 1);
                    i = close + 1;
                    continue;
                }

                string name = template.Substring(open + 1, nameLen);
                if (variables.TryGetValue(name, out string? value))
                {
                    sb.Append(value);
                    i = close + 1;
                }
                else
                {
                    // Unknown variable — leave the original %NAME% intact and
                    // continue scanning AFTER the opening % so a later %VAR%
                    // on the same line still resolves.
                    sb.Append('%');
                    i = open + 1;
                }
            }

            return sb.ToString();
        }

        /// <summary>Builds variables for <paramref name="folderName"/> and expands <paramref name="template"/> in one call.</summary>
        /// <param name="template">Input string that may contain zero or more <c>%VAR%</c> placeholders.</param>
        /// <param name="folderName">Per-machine folder name as declared by <see cref="MachineAttribute.FolderName"/>.</param>
        /// <returns>The expanded string with all known placeholders substituted.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="folderName"/> is null, empty, or whitespace.</exception>
        public static string Expand(string template, string folderName)
        {
            return Expand(template, BuildVariables(folderName));
        }

        /// <summary>Builds variables for <paramref name="machineType"/> and expands <paramref name="template"/> in one call.</summary>
        /// <param name="template">Input string that may contain zero or more <c>%VAR%</c> placeholders.</param>
        /// <param name="machineType">Concrete machine type to inspect.</param>
        /// <returns>The expanded string with all known placeholders substituted.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="machineType"/> is null.</exception>
        public static string Expand(string template, Type machineType)
        {
            return Expand(template, BuildVariables(machineType));
        }

        // ── Optional I/O helper ──────────────────────────────────────────────

        /// <summary>Creates the directory at <paramref name="path"/> if it does not already exist.</summary>
        /// <remarks>
        /// Pass-through wrapper around <see cref="Directory.CreateDirectory(string)"/> so callers
        /// can chain it onto a <c>RetroCorePaths</c> resolution without taking a separate
        /// dependency on <c>System.IO</c>.
        /// </remarks>
        /// <param name="path">Absolute filesystem path to ensure exists.</param>
        /// <returns>The input <paramref name="path"/> for fluent chaining.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="path"/> is null, empty, or whitespace.</exception>
        public static string EnsureDirectory(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("path is required.", nameof(path));
            Directory.CreateDirectory(path);
            return path;
        }

        /// <summary>
        /// The folders in use before <see cref="UseFoldersUntilDisposed"/>; disposing it puts them back.
        /// </summary>
        public sealed class FoldersScope : IDisposable
        {
            /// <summary>The data root in use before, or null.</summary>
            private readonly string? _savedHome;

            /// <summary>The hidden folder in use before, or null.</summary>
            private readonly string? _savedData;

            /// <summary>True once the earlier folders were put back.</summary>
            private bool _disposed;

            /// <summary>
            /// Initializes a new instance of the <see cref="FoldersScope"/> class.
            /// </summary>
            /// <param name="savedHome">The data root in use before, or null.</param>
            /// <param name="savedData">The hidden folder in use before, or null.</param>
            internal FoldersScope(string? savedHome, string? savedData)
            {
                _savedHome = savedHome;
                _savedData = savedData;
            }

            /// <summary>Puts back the folders that were in use before; a second call does nothing.</summary>
            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;
                UseFolders(_savedHome, _savedData);
            }
        }
    }
}
