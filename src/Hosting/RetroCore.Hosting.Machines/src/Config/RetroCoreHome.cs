//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

using RetroCore.Abstractions.Paths;

using RetroFrame.Storage;

namespace RetroCore.Hosting.Machines.Config
{
    /// <summary>
    /// Where RetroCore keeps its files, for both hosts (the desktop app and retrocore-cli) and the
    /// <c>storage</c> commands: the data root named by a pointer file, and one hidden folder for
    /// logs, worked out by RetroFrame's <see cref="AppFolders"/> (house UI guide section 17).
    /// </summary>
    /// <remarks>
    /// <para><b>The places</b> (Ronny's decision, settled 2026-12-04):</para>
    /// <list type="bullet">
    ///   <item><description>the fixed folder <c>%USERPROFILE%\RetroCore</c>: it holds the pointer file
    ///   <c>data-root.json</c> (<c>{"dataRoot": "..."}</c>) that names the data root. With no pointer
    ///   the fixed folder is the data root itself;</description></item>
    ///   <item><description>the data root (<see cref="Home"/>): EVERYTHING RetroCore keeps, in its own
    ///   layout, nothing moved: <c>config.json</c> at the top, <c>Machines\&lt;machine&gt;</c> (made from
    ///   each machine class's own description, never by <see cref="AppFolders.Create"/>), <c>Cache</c>,
    ///   <c>Downloads</c>, <c>Screenshots</c>, plus <c>Themes</c>, <c>Exports</c> and the marker file
    ///   <c>retro-home.json</c>. It moves as a whole (<see cref="MoveHome"/>: checks the space, copies,
    ///   checks the copy, keeps the old one, then changes the pointer);</description></item>
    ///   <item><description>the hidden folder <c>%LOCALAPPDATA%\RetroCore</c>: <c>Logs</c> and
    ///   <c>crash.log</c> only.</description></item>
    /// </list>
    /// <para><b>The first start takes the old folder over</b>: until 2026-12-04 everything lived in
    /// <c>Documents\RetroCore</c> (on Ronny's PC <c>OneDrive\Documents\RetroCore</c>; the Documents
    /// folder is asked from Windows, never typed). When there is no pointer yet, the fixed folder was
    /// never used as a data root (it has no marker), and that folder exists, it becomes the data root
    /// with <c>AppFolders.UseHome(folder, takeOver: true)</c>: the marker is written into it and the
    /// pointer names it. Nothing else is touched; config.json, Machines, Cache, Downloads and
    /// Screenshots stay as they are.</para>
    /// <para><b>A missing data root</b> (a drive unplugged): nothing is made in its place.
    /// <see cref="Open"/> returns false and the host offers <see cref="TryAgain"/>,
    /// <see cref="PickHome"/> or <see cref="UseDefaultHome"/>.</para>
    /// <para><b>The environment variable <c>RETROCORE_HOME</c> wins</b> (Ronny, 2026-12-26: one rule
    /// for Windows, WSL, Linux, macOS and GitHub Actions, for the programs and the tests alike).
    /// When it is set and not empty, <see cref="OpenForThisProcess"/> uses the folder it names as
    /// the data root for this run, exactly as a folder given on the command line with
    /// <c>--home</c> (<see cref="OpenGivenForThisProcess(string)"/>): the user's pointer file is
    /// neither read nor written, nothing is taken over, and the data root cannot be moved from
    /// inside the program. A <c>--home</c> on the command line wins over the variable. The storage
    /// text (<see cref="Describe"/>, <see cref="DescribePointer"/>) says which of the two is in
    /// force. The variable is read in one place, <see cref="RetroCorePaths.HomeFromVariableValue"/>,
    /// which code that never opens a home (the tests) follows too
    /// (<see cref="RetroCorePaths.ResolveUserDataRoot()"/>).</para>
    /// <para>After every change of place the data root and the hidden folder are given to
    /// <see cref="RetroCorePaths.UseFolders"/>, which every machine and package asks.</para>
    /// <para><b>Tests</b> build an instance over an <see cref="AppFolders"/> made with their own
    /// temporary roots (<c>new AppFolders("RetroCore", homeRoot, localRoot, oldRoot, freeSpace)</c>) and
    /// their own Documents folder, and give it to <see cref="UseForThisProcess"/>; the pointer file
    /// replaced the <c>RETROCORE_ROOT</c> environment variable, which nothing reads any more (the
    /// variable that is read since 2026-12-26 is <c>RETROCORE_HOME</c>, see above). The
    /// user's folders are never touched.</para>
    /// </remarks>
    public sealed class RetroCoreHome
    {
        /// <summary>The app's name in RetroFrame's folders: the folder under each root.</summary>
        public const string AppName = "RetroCore";

        /// <summary>The home of this process, or null before <see cref="UseForThisProcess"/>.</summary>
        private static RetroCoreHome? _current;

        /// <summary>RetroFrame's folders.</summary>
        private readonly AppFolders _folders;

        /// <summary>The folder the first start takes over (<c>Documents\RetroCore</c>), or null when there is none.</summary>
        private readonly string? _oldHome;

        /// <summary>
        /// True when the data root of this run was named by the environment variable
        /// <c>RETROCORE_HOME</c> (<see cref="OpenFromVariableForThisProcess"/>).
        /// </summary>
        private bool _fromVariable;

        /// <summary>
        /// Initializes a new instance of the <see cref="RetroCoreHome"/> class over RetroFrame's folders.
        /// Nothing is made on disk until <see cref="Open"/>.
        /// </summary>
        /// <param name="folders">RetroFrame's folders: <see cref="AppFolders.For"/> in the programs, a test's own roots in tests.</param>
        /// <param name="oldHome">
        /// The folder RetroCore used before 2026-12-04, taken over on the first start
        /// (<see cref="DocumentsFolder"/> in the programs, a test's own folder in tests), or null.
        /// </param>
        public RetroCoreHome(AppFolders folders, string? oldHome)
        {
            _folders = folders ?? throw new ArgumentNullException(nameof(folders));
            _oldHome = string.IsNullOrWhiteSpace(oldHome) ? null : Path.GetFullPath(oldHome);
        }

        /// <summary>
        /// Gets the home of this process, or null when none was opened (a test run that gave its own
        /// folders to <see cref="RetroCorePaths.UseFoldersUntilDisposed"/>, where nothing can be moved).
        /// </summary>
        public static RetroCoreHome? Current
        {
            get { return _current; }
        }

        /// <summary>Gets RetroFrame's folders.</summary>
        public AppFolders Folders
        {
            get { return _folders; }
        }

        /// <summary>Gets the data root: everything RetroCore keeps (config.json, Machines, Themes, Exports, Cache...).</summary>
        public string Home
        {
            get { return _folders.Home; }
        }

        /// <summary>Gets the hidden folder: Logs and crash.log.</summary>
        public string DataFolder
        {
            get { return _folders.Data; }
        }

        /// <summary>Gets the fixed folder: <c>%USERPROFILE%\RetroCore</c>. It holds the pointer file, and is the data root when there is no pointer.</summary>
        public string DefaultHome
        {
            get { return _folders.DefaultHome; }
        }

        /// <summary>Gets the folder the first start takes over (<c>Documents\RetroCore</c>), or null.</summary>
        public string? OldHome
        {
            get { return _oldHome; }
        }

        /// <summary>
        /// Gets a value indicating whether the data root was given for this run only, by
        /// <c>--home</c> or by the environment variable <c>RETROCORE_HOME</c>: the user's pointer
        /// file is neither read nor written, and the data root cannot be moved or changed from
        /// inside the program.
        /// </summary>
        public bool IsGivenForRun
        {
            get { return _folders.IsGivenForRun; }
        }

        /// <summary>
        /// Gets a value indicating whether the data root of this run was named by the environment
        /// variable <c>RETROCORE_HOME</c>.
        /// </summary>
        public bool IsFromVariable
        {
            get { return _fromVariable; }
        }

        /// <summary>
        /// Gets what gave the data root for this run only, in words for the screen ("the
        /// environment variable RETROCORE_HOME" or "--home on the command line"), or null when the
        /// data root is the user's own (the pointer file or the fixed folder).
        /// </summary>
        public string? GivenBy
        {
            get
            {
                if (!_folders.IsGivenForRun) return null;
                return _fromVariable
                    ? "the environment variable " + RetroCorePaths.HomeEnvironmentVariable
                    : "--home on the command line";
            }
        }

        /// <summary>Gets whether the home is where it starts, moved, or missing.</summary>
        public HomeState State
        {
            get { return _folders.State; }
        }

        /// <summary>Gets a value indicating whether the data root is not there (a drive unplugged).</summary>
        public bool IsMissing
        {
            get { return _folders.State == HomeState.Missing; }
        }

        /// <summary>
        /// Gets what <see cref="Open"/> did on the first start (the old folder taken over as the data
        /// root, or why not), for the host to print or log once; null when it did nothing of that kind.
        /// </summary>
        public string? StartNote { get; private set; }

        /// <summary>
        /// Gets the pointer file that names the data root: <c>%USERPROFILE%\RetroCore\data-root.json</c>.
        /// </summary>
        public string PointerPath
        {
            get { return _folders.Pointer; }
        }

        /// <summary>
        /// Gets the folder the first start takes over: Windows' own Documents folder (asked with
        /// <see cref="Environment.SpecialFolder.MyDocuments"/>, so a Documents folder moved into
        /// OneDrive is found), then <c>RetroCore</c>.
        /// </summary>
        public static string DocumentsFolder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), AppName); }
        }

        /// <summary>
        /// Opens the real folders of this user for this process: RetroFrame's
        /// <c>AppFolders.For("RetroCore")</c> with the first-start rule of <see cref="Open"/>, and makes
        /// it <see cref="Current"/>.
        /// </summary>
        /// <remarks>
        /// <para>When a home is already in use in this process (a test gave its own with
        /// <see cref="UseForThisProcess"/>), that one is returned and the user's folders are not read
        /// or written: no pointer, no marker.</para>
        /// <para>Otherwise, when the environment variable <c>RETROCORE_HOME</c> is set and not
        /// empty, the folder it names is the data root for this run
        /// (<see cref="OpenFromVariableForThisProcess"/>): the user's pointer file is neither read
        /// nor written. A program that was given <c>--home</c> on the command line does not call
        /// this method (it calls <see cref="OpenGivenForThisProcess(string)"/>), so the command line
        /// wins over the variable.</para>
        /// </remarks>
        /// <returns>The home; check <see cref="IsMissing"/>.</returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when <c>RETROCORE_HOME</c> is set to something that is not a full path.
        /// </exception>
        public static RetroCoreHome OpenForThisProcess()
        {
            RetroCoreHome? given = _current;
            if (given != null)
            {
                return given;
            }

            RetroCoreHome? fromVariable = OpenFromVariableForThisProcess(
                Environment.GetEnvironmentVariable(RetroCorePaths.HomeEnvironmentVariable));
            if (fromVariable != null)
            {
                return fromVariable;
            }

            RetroCoreHome home = new RetroCoreHome(AppFolders.For(AppName), DocumentsFolder);
            home.Open();
            UseForThisProcess(home);
            return home;
        }

        /// <summary>
        /// Opens a data root given for this run only (<c>--home</c>): RetroFrame's
        /// <c>AppFolders.ForOneRun</c>, so the user's pointer file is neither read nor written and
        /// nothing is taken over; it becomes <see cref="Current"/>.
        /// </summary>
        /// <param name="folder">
        /// The data root, a full path, laid out like the user's own (an existing RetroCore folder can be
        /// given as it is, such as a folder mounted into a Docker container).
        /// </param>
        /// <returns>
        /// The home; <see cref="IsMissing"/> when the folder is not there, and then nothing was made.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="folder"/> is not a full path.
        /// </exception>
        public static RetroCoreHome OpenGivenForThisProcess(string folder)
        {
            RetroCoreHome home = new RetroCoreHome(AppFolders.ForOneRun(AppName, folder), oldHome: null);
            home.Open();
            UseForThisProcess(home);
            return home;
        }

        /// <summary>
        /// Opens the data root the environment variable <c>RETROCORE_HOME</c> names, for this run
        /// only, exactly as <see cref="OpenGivenForThisProcess(string)"/> opens a folder given with
        /// <c>--home</c>: the user's pointer file is neither read nor written and nothing is taken
        /// over. It becomes <see cref="Current"/>, and remembers that the variable chose it
        /// (<see cref="IsFromVariable"/>), so the storage text can say so.
        /// </summary>
        /// <param name="variableValue">
        /// The value of <c>RETROCORE_HOME</c>, or null when it is not set. The programs pass the
        /// real value; a test passes its own, so the real variable of the machine is never set.
        /// </param>
        /// <returns>
        /// The home (<see cref="IsMissing"/> when the folder is not there, and then nothing was
        /// made); null when the value is null, empty or blank, and then nothing was opened.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the value is not a full path.
        /// </exception>
        public static RetroCoreHome? OpenFromVariableForThisProcess(string? variableValue)
        {
            string? folder = RetroCorePaths.HomeFromVariableValue(variableValue);
            if (folder == null)
            {
                return null;
            }

            RetroCoreHome home = new RetroCoreHome(AppFolders.ForOneRun(AppName, folder), oldHome: null);
            home._fromVariable = true;
            home.Open();
            UseForThisProcess(home);
            return home;
        }

        /// <summary>
        /// Makes a home the one of this process, or forgets it with null; a test gives its own and
        /// gives null again when it ends.
        /// </summary>
        /// <param name="home">The home, or null.</param>
        public static void UseForThisProcess(RetroCoreHome? home)
        {
            _current = home;
            if (home == null)
            {
                RetroCorePaths.UseFolders(null, null);
                return;
            }
            home.Publish();
        }

        /// <summary>
        /// Opens the folders: the first-start rule (see the class remarks), then
        /// <see cref="AppFolders.Create"/> (the fixed folder, the logs folder, and in the data root its
        /// marker, Themes and Exports; no machine folders), and tells <see cref="RetroCorePaths"/>.
        /// </summary>
        /// <returns>False when the data root is missing; nothing was made in its place.</returns>
        public bool Open()
        {
            if (ShouldTakeOverOldHome())
            {
                TakeOverOldHome();
            }

            if (!_folders.Create())
            {
                return false;
            }
            Publish();
            return true;
        }

        /// <summary>
        /// Looks for a missing data root again, such as after the drive was plugged back in.
        /// </summary>
        /// <returns>Null when the data root is there and in use; otherwise why not, for the screen.</returns>
        public string? TryAgain()
        {
            if (!IsMissing)
            {
                return null;
            }
            if (!Directory.Exists(_folders.Home))
            {
                return MissingMessage();
            }
            if (!_folders.LookAgain())
            {
                return MissingMessage();
            }
            _folders.Create();
            Publish();
            return null;
        }

        /// <summary>
        /// Uses a data root that is already there, picked by hand (a drive letter changed). The
        /// folder must hold RetroCore's marker, or be empty.
        /// </summary>
        /// <param name="folder">The folder, a full path.</param>
        /// <returns>Null when it is now in use; otherwise why not, for the screen.</returns>
        public string? PickHome(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder))
            {
                return "Name the folder.";
            }
            if (_folders.IsGivenForRun)
            {
                // RetroFrame refuses this with an exception (it would write the user's pointer file
                // for a folder that was only lent to this run); said in words for the screen here.
                return GivenForRunRefusal("changed");
            }
            string? problem = _folders.UseHome(folder.Trim());
            if (problem != null)
            {
                return problem;
            }
            _folders.Create();
            Publish();
            return null;
        }

        /// <summary>
        /// Goes back to the fixed folder as the data root (<see cref="DefaultHome"/>) and removes the
        /// pointer file; files in the other folder are not touched.
        /// </summary>
        public void UseDefaultHome()
        {
            _folders.UseDefaultHome();
            _folders.Create();
            Publish();
        }

        /// <summary>
        /// Moves the whole data root somewhere else, such as a big drive: RetroFrame checks the free
        /// space, copies, checks the copy and only then changes the pointer file. The old folder is kept.
        /// </summary>
        /// <param name="folder">The new data root, a full path; it must not exist yet, or be empty.</param>
        /// <param name="message">What happened, in words for the screen.</param>
        /// <returns>True when the new home is in use.</returns>
        public bool MoveHome(string folder, out string message)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder.Trim()))
            {
                message = "The new data folder must be a full path, such as D:\\RetroCore.";
                return false;
            }

            if (_folders.IsGivenForRun)
            {
                // As in PickHome: RetroFrame refuses to move a data root given for one run.
                message = GivenForRunRefusal("moved");
                return false;
            }

            string old = _folders.Home;
            MoveResult result;
            try
            {
                result = _folders.MoveHome(folder.Trim());
            }
            catch (IOException ex)
            {
                message = "The data folder was not moved: " + ex.Message + " The old data folder " + old + " is still in use.";
                return false;
            }
            catch (UnauthorizedAccessException ex)
            {
                message = "The data folder was not moved: " + ex.Message + " The old data folder " + old + " is still in use.";
                return false;
            }

            message = DescribeMove(result, old);
            if (result.Outcome != MoveOutcome.Moved)
            {
                return false;
            }
            _folders.Create();
            Publish();
            return true;
        }

        /// <summary>
        /// Gives the folders the user can look at, in the order Settings > Storage and the
        /// <c>storage</c> command list them: the data root first, then what is in it, then the
        /// hidden logs folder.
        /// </summary>
        /// <returns>Each folder's name for the screen and its path.</returns>
        public IReadOnlyList<KeyValuePair<string, string>> FolderList()
        {
            return new[]
            {
                new KeyValuePair<string, string>("Data folder", _folders.Home),
                new KeyValuePair<string, string>("Machines", _folders.Machines),
                new KeyValuePair<string, string>("Themes", _folders.Themes),
                new KeyValuePair<string, string>("Exports", _folders.Exports),
                new KeyValuePair<string, string>("Cache", _folders.Cache),
                new KeyValuePair<string, string>("Logs (hidden)", _folders.Logs),
            };
        }

        /// <summary>
        /// Says whether there is a pointer file and what it means, in words for the screen.
        /// </summary>
        /// <returns>
        /// The pointer file's path, with "(none: ...)" when there is none; or, when the data root
        /// was given for this run only (the environment variable <c>RETROCORE_HOME</c>, or
        /// <c>--home</c>), that the pointer file is not used in this run and what names the data
        /// folder instead.
        /// </returns>
        public string DescribePointer()
        {
            string? givenBy = GivenBy;
            if (givenBy != null)
            {
                return "not used in this run: " + givenBy + " names the data folder, " + _folders.Home;
            }
            return File.Exists(PointerPath)
                ? PointerPath
                : PointerPath + " (none: the data folder is " + _folders.DefaultHome + " itself)";
        }

        /// <summary>
        /// Describes where everything is, one line per folder, for the <c>storage</c> command.
        /// </summary>
        /// <returns>The text, lines separated by '\n'.</returns>
        public string Describe()
        {
            StringBuilder text = new StringBuilder();
            text.Append("Data folder: ").Append(_folders.Home).Append(" (").Append(StateWords()).Append(')');
            if (IsMissing)
            {
                text.Append('\n').Append(MissingMessage());
            }
            IReadOnlyList<KeyValuePair<string, string>> list = FolderList();
            for (int i = 1; i < list.Count; i++)
            {
                text.Append('\n').Append(list[i].Key).Append(": ").Append(list[i].Value);
            }
            text.Append('\n').Append("Pointer file (names the data folder): ").Append(DescribePointer());
            return text.ToString();
        }

        /// <summary>
        /// Says that the data root is missing and what can be done, in words for the screen.
        /// </summary>
        /// <returns>The sentence.</returns>
        public string MissingMessage()
        {
            string? givenBy = GivenBy;
            if (givenBy != null)
            {
                return "The RetroCore data folder " + _folders.Home + " (named by " + givenBy + ") is not there. "
                    + (_fromVariable
                        ? "Make the folder, or change or clear the variable. "
                        : "Give a folder that is there (in Docker: is it mounted with -v?). ")
                    + "Nothing is made in its place.";
            }
            return "The RetroCore data folder " + _folders.Home + " (named by " + PointerPath + ") is not there (a drive unplugged or renamed?). "
                + "Try again when it is back, pick the folder where it is now, or use " + _folders.DefaultHome + " instead. "
                + "Nothing is made in its place.";
        }

        /// <summary>
        /// Adds up the size of a folder and everything in it; 0 when it is not there or cannot be read.
        /// </summary>
        /// <param name="folder">The folder.</param>
        /// <returns>The bytes.</returns>
        public static long MeasureFolder(string folder)
        {
            if (!Directory.Exists(folder))
            {
                return 0;
            }
            long size = 0;
            Stack<string> todo = new Stack<string>();
            todo.Push(folder);
            while (todo.Count > 0)
            {
                string next = todo.Pop();
                try
                {
                    string[] files = Directory.GetFiles(next);
                    for (int i = 0; i < files.Length; i++)
                    {
                        size += new FileInfo(files[i]).Length;
                    }
                    string[] folders = Directory.GetDirectories(next);
                    for (int i = 0; i < folders.Length; i++)
                    {
                        todo.Push(folders[i]);
                    }
                }
                catch (UnauthorizedAccessException)
                {
                    // A folder the user may not read is left out of the sum; the screen shows the
                    // rest. Nothing is decided from this number.
                }
                catch (IOException)
                {
                    // Removed while it was being measured: left out of the sum, as above.
                }
            }
            return size;
        }

        /// <summary>
        /// Writes a size in plain words: bytes, KB, MB or GB.
        /// </summary>
        /// <param name="bytes">The size.</param>
        /// <returns>The text.</returns>
        public static string DescribeSize(long bytes)
        {
            if (bytes < 1024) return bytes.ToString(CultureInfo.InvariantCulture) + " bytes";
            if (bytes < 1024L * 1024) return (bytes / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " KB";
            if (bytes < 1024L * 1024 * 1024) return (bytes / (1024.0 * 1024)).ToString("0.#", CultureInfo.InvariantCulture) + " MB";
            return (bytes / (1024.0 * 1024 * 1024)).ToString("0.##", CultureInfo.InvariantCulture) + " GB";
        }

        /// <summary>
        /// Says what a move did, in words for the screen.
        /// </summary>
        /// <param name="result">RetroFrame's result.</param>
        /// <param name="oldHome">The home before the move.</param>
        /// <returns>The sentence.</returns>
        public static string DescribeMove(MoveResult result, string oldHome)
        {
            switch (result.Outcome)
            {
                case MoveOutcome.Moved:
                    return "The data folder was moved to " + result.Home + " (" + DescribeSize(result.Needed) + " copied and checked); the pointer file names it now. "
                        + "The old folder " + oldHome + " is kept; delete it yourself when you no longer need it. "
                        + "Restart RetroCore so every part uses the new place.";
                case MoveOutcome.NotEnoughSpace:
                    return "The data folder was not moved: it takes " + DescribeSize(result.Needed) + " and only " + DescribeSize(result.Free)
                        + " is free there. Nothing was copied; " + oldHome + " is still in use.";
                case MoveOutcome.NotEmpty:
                    return "The data folder was not moved: the new folder already holds files. Pick an empty folder or a new one. Nothing was copied.";
                case MoveOutcome.HomeMissing:
                    return "The data folder was not moved: " + oldHome + " itself is not there, so there is nothing to move.";
                default:
                    return "The data folder was not moved (" + result.Outcome + ").";
            }
        }

        /// <summary>
        /// Tells <see cref="RetroCorePaths"/> the folders in use now. While the data root is missing only
        /// the hidden folder is given, so the logs and crash.log still go to <c>AppFolders.Logs</c> and
        /// nothing names the missing data root.
        /// </summary>
        private void Publish()
        {
            if (!ReferenceEquals(_current, this))
            {
                return;
            }
            RetroCorePaths.UseFolders(IsMissing ? null : _folders.Home, _folders.Data);
        }

        /// <summary>The home's state in words.</summary>
        private string StateWords()
        {
            string? givenBy = GivenBy;
            if (givenBy != null && _folders.State != HomeState.Missing)
            {
                return "named by " + givenBy + ", for this run only; the pointer file is not read";
            }
            switch (_folders.State)
            {
                case HomeState.Default: return "the fixed folder itself; there is no pointer file";
                case HomeState.Moved: return "named by the pointer file";
                default: return "MISSING";
            }
        }

        /// <summary>
        /// Says why a data root given for this run only cannot be moved or changed from inside the
        /// program, in words for the screen.
        /// </summary>
        /// <param name="what">"moved" or "changed".</param>
        /// <returns>The sentence.</returns>
        private string GivenForRunRefusal(string what)
        {
            return "The data folder " + _folders.Home + " was named by " + GivenBy + " for this run only; it cannot be " + what + " from here. "
                + (_fromVariable
                    ? "Change or clear the variable and start RetroCore again."
                    : "Start RetroCore without --home to use your own data folder.");
        }

        /// <summary>
        /// True on the first start: no pointer file yet, the fixed folder was never used as the data
        /// root (it holds no marker), and the old folder (<c>Documents\RetroCore</c>) is there.
        /// </summary>
        private bool ShouldTakeOverOldHome()
        {
            return _oldHome != null
                && _folders.State == HomeState.Default
                && !File.Exists(_folders.Pointer)
                && !File.Exists(Path.Combine(_folders.DefaultHome, AppFolders.MarkerName))
                && Directory.Exists(_oldHome)
                && !string.Equals(_oldHome.TrimEnd(Path.DirectorySeparatorChar), _folders.DefaultHome.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Makes the old folder the data root with RetroFrame's <c>UseHome(folder, takeOver: true)</c>:
        /// it writes the marker <c>retro-home.json</c> into the folder when it has none, and the pointer
        /// file names the folder. Nothing else is touched, copied or moved.
        /// </summary>
        private void TakeOverOldHome()
        {
            // UseHome refuses only a folder with another app's marker in it: then nothing is taken
            // over, no pointer is written, and the fixed folder is the data root, as on a PC that never
            // had the old folder. The host shows StartNote, so the refusal is never only silent.
            string? problem = _folders.UseHome(_oldHome!, takeOver: true);
            StartNote = problem == null
                ? "The RetroCore data folder is " + _oldHome + ", where the files were before; nothing was copied or moved. "
                    + "The pointer file " + _folders.Pointer + " names it. Settings > Storage moves it."
                : "The old folder " + _oldHome + " was not taken over as the data folder: " + problem + " The data folder is " + _folders.Home + ".";
        }
    }
}
