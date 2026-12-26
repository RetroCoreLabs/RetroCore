//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;

namespace RetroCore.Desktop
{
    /// <summary>
    /// The one place that owns the crash-log path, so the writer (<c>Program</c>'s unhandled-exception
    /// hook) and the reader (the main window's startup check) agree. Since 2026-12-04 it is
    /// <c>crash.log</c> in RetroCore's hidden folder (<c>%LOCALAPPDATA%\RetroCore</c>, RetroFrame's
    /// <c>AppFolders.Data</c>; house UI guide section 17), even while the data root is missing; before
    /// that it was <c>%TEMP%\retrocore-crash.log</c>. In a test run that gave its own folders
    /// (<c>RetroCorePaths.UseFoldersUntilDisposed</c>) it is in the hidden folder the test gave.
    /// </summary>
    internal static class CrashLog
    {
        /// <summary>The name of the crash log in the hidden data folder.</summary>
        public const string FileName = "crash.log";

        /// <summary>The absolute path of the crash log (e.g. <c>%LOCALAPPDATA%\RetroCore\crash.log</c>).</summary>
        public static string FilePath => Path.Combine(RetroCore.Abstractions.Paths.RetroCorePaths.GetDataRoot(), FileName);
    }
}
