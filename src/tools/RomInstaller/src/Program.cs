//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using RetroCore.Abstractions.Paths;
using RetroCore.Hosting.Machines.Config;

namespace RetroCore.Tools.RomInstaller
{
    /// <summary>
    /// The <c>retrocore-roms</c> program: copies the ROM files of a ROM store folder into each
    /// machine's ROMs folder in the RetroCore data folder, and the other files the store's install
    /// map names (drive ROMs, test data files, symbol files) to the folders the map gives.
    /// </summary>
    /// <remarks>
    /// <para>The data folder is found the way RetroCore.exe and retrocore-cli find it, through the
    /// same shared code (<see cref="RetroCoreHome"/>), by one rule on Windows, WSL, Linux, macOS
    /// and BSD. First match wins:</para>
    /// <list type="number">
    ///   <item><description><c>--home &lt;folder&gt;</c> on the command line, for this run only;</description></item>
    ///   <item><description>the environment variable <c>RETROCORE_HOME</c>, when it is set and not
    ///   empty, for this run only;</description></item>
    ///   <item><description>the folder the pointer file <c>data-root.json</c> in the user's
    ///   RetroCore folder names;</description></item>
    ///   <item><description>with no pointer file, the user's RetroCore folder itself
    ///   (<c>%USERPROFILE%\RetroCore</c>, <c>~/RetroCore</c>).</description></item>
    /// </list>
    /// <para>The tests of every package look in the same folder
    /// (<see cref="RetroCorePaths.ResolveUserDataRoot()"/>), so what this tool installs is what
    /// they find.</para>
    /// <para>The test data files (install map targets that start with <c>TestData/</c>) go to the
    /// test data folder, which is <c>TestData</c> in the data folder unless the environment
    /// variable <c>RETROCORE_TESTDATA</c> names another folder
    /// (<see cref="RetroCorePaths.GetTestDataRoot()"/>, the rule the tests follow too).</para>
    /// </remarks>
    public static class Program
    {
        /// <summary>
        /// Entry point.
        /// </summary>
        /// <param name="args">The command line; <c>--help</c> lists it.</param>
        /// <returns>
        /// 0 when every file is in place, 1 when some were left alone because a different file of
        /// the same name is there or a line of the install map could not be followed, 2 when the
        /// command line is wrong, a folder is missing or the install map cannot be read.
        /// </returns>
        public static int Main(string[] args)
        {
            string? store = null;
            string? home = null;
            bool dryRun = false;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--help" || a == "-h" || a == "/?")
                {
                    PrintHelp();
                    return 0;
                }
                if (a == "--dry-run")
                {
                    dryRun = true;
                }
                else if (a == "--home")
                {
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("retrocore-roms: --home needs a folder.");
                        return 2;
                    }
                    home = args[++i];
                }
                else if (a.StartsWith("--", StringComparison.Ordinal))
                {
                    Console.Error.WriteLine("retrocore-roms: unknown option " + a + ". --help lists the options.");
                    return 2;
                }
                else if (store == null)
                {
                    store = a;
                }
                else
                {
                    Console.Error.WriteLine("retrocore-roms: only one ROM store folder can be given.");
                    return 2;
                }
            }

            if (store == null)
            {
                PrintHelp();
                return 2;
            }

            store = Path.GetFullPath(store.Trim('"').Trim());
            if (!Directory.Exists(store))
            {
                Console.Error.WriteLine("retrocore-roms: the ROM store folder does not exist: " + store);
                return 2;
            }

            // The store's install map (drive ROMs, test data files, symbol files), read before
            // anything is copied: a map that cannot be read stops the run, so a store is never half
            // installed without a word. A store without the file has ROM sets only.
            StoreInstallMap? map;
            try
            {
                map = StoreInstallMap.Read(store);
            }
            catch (InvalidDataException ex)
            {
                Console.Error.WriteLine("retrocore-roms: " + ex.Message);
                Console.Error.WriteLine("retrocore-roms: nothing copied.");
                return 2;
            }

            // The test data folder, when the environment variable RETROCORE_TESTDATA names one
            // (null when it does not: the test data is then in TestData of the data folder). The
            // rule is RetroCorePaths', the same one the tests follow, so the files land where the
            // tests look. Asked before anything is opened or copied: a value that is not a full
            // path stops the run.
            string? testData;
            try
            {
                testData = RetroCorePaths.GetTestDataFromEnvironment();
            }
            catch (InvalidOperationException ex)
            {
                Console.Error.WriteLine("retrocore-roms: " + ex.Message);
                Console.Error.WriteLine("retrocore-roms: nothing copied.");
                return 2;
            }

            // The data folder, opened the same way as the programs open it: --home wins, then the
            // environment variable RETROCORE_HOME (read by OpenForThisProcess), then the pointer
            // file, then the user's RetroCore folder.
            RetroCoreHome opened;
            try
            {
                opened = home != null
                    ? RetroCoreHome.OpenGivenForThisProcess(Path.GetFullPath(home.Trim('"').Trim()))
                    : RetroCoreHome.OpenForThisProcess();
            }
            catch (InvalidOperationException ex) when (home == null && Environment.GetEnvironmentVariable(RetroCorePaths.HomeEnvironmentVariable) != null)
            {
                // RETROCORE_HOME is set to something that is not a full path.
                Console.Error.WriteLine("retrocore-roms: " + ex.Message);
                return 2;
            }
            if (opened.StartNote != null)
            {
                Console.WriteLine("retrocore-roms: " + opened.StartNote);
            }
            if (opened.IsMissing)
            {
                Console.Error.WriteLine("retrocore-roms: " + opened.MissingMessage());
                Console.Error.WriteLine(opened.IsGivenForRun
                    ? "retrocore-roms: nothing copied. Make the folder first, or name one that is there."
                    : "retrocore-roms: nothing copied. Start RetroCore once to choose the data folder, or give one with --home.");
                return 2;
            }

            string dataRoot = RetroCorePaths.GetRoot();
            string machines = RetroCorePaths.GetMachinesRoot();
            Console.WriteLine("ROM store:    " + store);
            Console.WriteLine("Data folder:  " + dataRoot + (opened.GivenBy != null ? "  (named by " + opened.GivenBy + ")" : string.Empty));
            Console.WriteLine("Machines in:  " + machines);
            if (testData != null)
            {
                // Said only when the variable is in force: without it the test data is in the data
                // folder, like everything else.
                Console.WriteLine("Test data in: " + testData + "  (named by the environment variable " + RetroCorePaths.TestDataEnvironmentVariable + ")");
            }
            Console.WriteLine(map != null
                ? "Install map:  " + map.Path + " (" + map.Entries.Count + " lines)"
                : "Install map:  none (" + StoreInstallMap.FileName + " is not in the store): ROM sets only");
            if (dryRun)
            {
                Console.WriteLine("Dry run: nothing is copied.");
            }

            RomStoreInstaller installer = new RomStoreInstaller(store, machines, RetroCorePaths.RomsSubfolder, dryRun, Console.WriteLine);
            bool clean = installer.Run();
            if (map != null)
            {
                // The other files the store names in its install map, under the same rules.
                // A target under TestData goes to the test data folder, which the environment
                // variable RETROCORE_TESTDATA may have put outside the data folder.
                clean &= installer.InstallMap(map, dataRoot, testData);
            }

            Console.WriteLine();
            Console.WriteLine((dryRun ? "Would copy: " : "Copied: ") + installer.Copied
                + "   already there: " + installer.AlreadyThere
                + "   clashes: " + installer.Clashes
                + "   machines: " + installer.Machines
                + (map != null ? "   install map lines not followed: " + installer.MapProblems : string.Empty));
            if (installer.Clashes > 0)
            {
                Console.WriteLine("A clash is a file of the same name with different bytes. It was left as it is.");
            }
            if (installer.MapProblems > 0)
            {
                Console.WriteLine("An install map line that was not followed names a folder that is not in the store, or fits no file there. Nothing was copied for it.");
            }
            return clean ? 0 : 1;
        }

        private static void PrintHelp()
        {
            Console.WriteLine("retrocore-roms <ROM store folder> [--dry-run] [--home <data folder>]");
            Console.WriteLine();
            Console.WriteLine("Copies the ROM files of a ROM store into each machine's ROMs folder in the");
            Console.WriteLine("RetroCore data folder, where RetroCore looks for them.");
            Console.WriteLine();
            Console.WriteLine("  <ROM store folder>   holds <Family>/roms/<Machine>/<Set>/<rom files>");
            Console.WriteLine("  --dry-run            say what would be copied, copy nothing");
            Console.WriteLine("  --home <folder>      use this data folder for this run, not the user's own");
            Console.WriteLine();
            Console.WriteLine("The data folder is, first match wins: --home; the environment variable");
            Console.WriteLine("RETROCORE_HOME; the folder named by the pointer file data-root.json in the");
            Console.WriteLine("RetroCore folder of your user folder; that RetroCore folder itself.");
            Console.WriteLine();
            Console.WriteLine("Other files (drive ROMs, test data files, symbol files) are copied when the");
            Console.WriteLine("store says where they go, in the file install-map.json in its top folder:");
            Console.WriteLine("  { \"entries\": [ { \"from\": \"<path in the store>/<file name or pattern>\",");
            Console.WriteLine("                   \"to\": \"<folder under the data folder>/\" } ] }");
            Console.WriteLine("The pattern may hold * (any characters), ? (one) and [0-9] (one of a set).");
            Console.WriteLine();
            Console.WriteLine("Test data files (a \"to\" that starts with TestData/) go to the folder the");
            Console.WriteLine("environment variable RETROCORE_TESTDATA names, when it is set: that folder");
            Console.WriteLine("takes the place of TestData in the data folder, also with --home.");
            Console.WriteLine();
            Console.WriteLine("A file that is already there is never overwritten. README.md and");
            Console.WriteLine("SOURCE-NOTES.md are never copied.");
        }
    }
}
