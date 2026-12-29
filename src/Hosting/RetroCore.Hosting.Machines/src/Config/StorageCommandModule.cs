//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using RetroCore.Commands.Abstractions;
using RetroCore.Abstractions.Paths;

namespace RetroCore.Hosting.Machines.Config
{
    /// <summary>
    /// The <c>storage</c> commands: show where RetroCore keeps its files, move the data folder as a
    /// whole, and choose the data folder when it is missing. The same work as Settings &gt; Storage
    /// (<see cref="RetroCoreHome"/>), so both hosts and MCP clients get it.
    /// </summary>
    /// <remarks>
    /// There is no .ini line for the data folder: where it is, is kept in the pointer file
    /// <c>%USERPROFILE%\RetroCore\data-root.json</c>, which is read before anything else starts (a
    /// machine's .ini script runs long after the folders are chosen).
    /// </remarks>
    [CommandModule(Name = ModuleName, Category = CommandCategories.Program, Description = "Storage: where RetroCore keeps its files (the data folder named by %USERPROFILE%\\RetroCore\\data-root.json, with config.json, Machines, Themes, Exports and Cache; the hidden folder with the logs), and moving the data folder.")]
    public sealed class StorageCommandModule
    {
        /// <summary>The module's name; the bootstrap registers it itself and skips it in the scan.</summary>
        public const string ModuleName = "storage";

        /// <summary>The command that shows the folders.</summary>
        public const string ShowCommand = "storage";

        /// <summary>The command that moves the data folder.</summary>
        public const string MoveCommand = "storage.move";

        /// <summary>The command that chooses the data folder when it is missing.</summary>
        public const string HomeCommand = "storage.home";

        /// <summary>
        /// Shows where RetroCore keeps its files.
        /// </summary>
        /// <param name="sizes">"sizes" to add up the size of each folder (can take a while for many disk images).</param>
        /// <param name="ctx">Context.</param>
        [Command(ShowCommand, Description = "Show where RetroCore keeps its files: the data folder (config.json, Machines with ALL of each machine's files, Themes, Exports, Cache), the hidden folder with the logs, and the pointer file %USERPROFILE%\\RetroCore\\data-root.json that names the data folder. 'storage sizes' also adds up the size of each folder. Settings > Storage shows the same.")]
        public void Show(
            [Arg(Name = "sizes", Description = "'sizes' to add up the size of each folder.", Required = false)] string? sizes,
            ICommandContext ctx)
        {
            RetroCoreHome? home = RetroCoreHome.Current;
            if (home == null)
            {
                // Only in a test run that gave its own folders (RetroCorePaths.UseFoldersUntilDisposed):
                // there is no pointer file and nothing to move.
                ctx.Output.WriteLine(ModuleName + ": Data folder: " + RetroCorePaths.GetRoot() + " (given by this run itself; it cannot be moved from here)");
                ctx.Output.WriteLine(ModuleName + ": Logs (hidden): " + RetroCorePaths.GetLogsRoot());
                return;
            }

            bool measure = string.Equals(sizes?.Trim(), "sizes", StringComparison.OrdinalIgnoreCase);
            if (!measure)
            {
                WriteLines(ctx, home.Describe());
                return;
            }

            IReadOnlyList<KeyValuePair<string, string>> list = home.FolderList();
            for (int i = 0; i < list.Count; i++)
            {
                ctx.Output.WriteLine(ModuleName + ": " + list[i].Key + ": " + list[i].Value + " - "
                    + RetroCoreHome.DescribeSize(RetroCoreHome.MeasureFolder(list[i].Value)));
            }
        }

        /// <summary>
        /// Moves the whole data folder.
        /// </summary>
        /// <param name="folder">The new data folder, a full path that does not exist yet or is empty.</param>
        /// <param name="ctx">Context.</param>
        [Command(MoveCommand, Description = "Move the whole RetroCore data folder (config.json, Machines, Themes, Exports, Cache and everything else in it) to a new folder, for example 'storage.move D:\\RetroCore': the free space there is checked first, everything is copied and the copy checked, and only then does the pointer file %USERPROFILE%\\RetroCore\\data-root.json name the new place. The old folder is kept (delete it yourself later). The new folder must not exist yet, or be empty. Restart RetroCore afterwards. Settings > Storage > Move does the same.")]
        public void Move(
            [Arg(Name = "folder", Description = "The new data folder, a full path.", Required = true)] string folder,
            ICommandContext ctx)
        {
            RetroCoreHome? home = RetroCoreHome.Current;
            if (home == null)
            {
                ctx.Output.WriteError(MoveCommand + ": this run gave its own data folder (a test); it cannot be moved from here.");
                return;
            }

            ctx.Output.WriteLine(MoveCommand + ": copying the data folder to " + folder + "; this can take a while for many disk images.");
            if (home.MoveHome(folder, out string message))
            {
                ctx.Output.WriteLine(MoveCommand + ": " + message);
            }
            else
            {
                ctx.Output.WriteError(MoveCommand + ": " + message);
            }
        }

        /// <summary>
        /// Chooses the data folder when it is missing: try again, a folder where it is now, or the fixed folder.
        /// </summary>
        /// <param name="choice">"retry", "default", or a folder (a full path).</param>
        /// <param name="ctx">Context.</param>
        [Command(HomeCommand, Description = "Choose the RetroCore data folder when it is missing (a drive unplugged or renamed): 'storage.home retry' looks again, 'storage.home D:\\RetroCore' uses the data folder where it is now (the folder must hold RetroCore's marker file retro-home.json, or be empty) and the pointer file names it, 'storage.home default' uses %USERPROFILE%\\RetroCore itself and removes the pointer file. Nothing is copied. Restart RetroCore afterwards.")]
        public void Home(
            [Arg(Name = "choice", Description = "'retry', 'default', or the folder where the data folder is now.", Required = true)] string choice,
            ICommandContext ctx)
        {
            RetroCoreHome? home = RetroCoreHome.Current;
            if (home == null)
            {
                ctx.Output.WriteError(HomeCommand + ": this run gave its own data folder (a test); it cannot be chosen from here.");
                return;
            }

            string what = (choice ?? string.Empty).Trim();
            string? problem;
            if (string.Equals(what, "retry", StringComparison.OrdinalIgnoreCase))
            {
                problem = home.TryAgain();
            }
            else if (string.Equals(what, "default", StringComparison.OrdinalIgnoreCase))
            {
                if (home.IsGivenForRun)
                {
                    // The data folder of this run was named by RETROCORE_HOME or --home: going back
                    // to the fixed folder would change the user's own pointer file, which this run
                    // must not touch. PickHome says the same for a folder.
                    ctx.Output.WriteError(HomeCommand + ": the data folder " + home.Home + " was named by " + home.GivenBy
                        + " for this run only; it cannot be changed from here.");
                    return;
                }
                home.UseDefaultHome();
                problem = null;
            }
            else
            {
                problem = home.PickHome(what);
            }

            if (problem != null)
            {
                ctx.Output.WriteError(HomeCommand + ": " + problem);
                return;
            }
            ctx.Output.WriteLine(HomeCommand + ": the data folder is " + home.Home + ". Restart RetroCore so every part uses it.");
        }

        /// <summary>Writes text one line at a time.</summary>
        private static void WriteLines(ICommandContext ctx, string text)
        {
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                ctx.Output.WriteLine(ModuleName + ": " + lines[i]);
            }
        }
    }
}
