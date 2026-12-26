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
    /// machine's ROMs folder in the RetroCore data folder.
    /// </summary>
    /// <remarks>
    /// The data folder is found the way RetroCore.exe and retrocore-cli find it
    /// (<see cref="RetroCoreHome"/>): the pointer file in the user's RetroCore folder, or the
    /// platform's own place on Windows, macOS, Linux and BSD. <c>--home</c> names another data
    /// folder for this run only.
    /// </remarks>
    public static class Program
    {
        /// <summary>
        /// Entry point.
        /// </summary>
        /// <param name="args">The command line; <c>--help</c> lists it.</param>
        /// <returns>
        /// 0 when every ROM file is in place, 1 when some were left alone because a different file
        /// of the same name is there, 2 when the command line is wrong or a folder is missing.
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

            // The data folder, opened the same way as the programs open it.
            RetroCoreHome opened = home != null
                ? RetroCoreHome.OpenGivenForThisProcess(Path.GetFullPath(home.Trim('"').Trim()))
                : RetroCoreHome.OpenForThisProcess();
            if (opened.StartNote != null)
            {
                Console.WriteLine("retrocore-roms: " + opened.StartNote);
            }
            if (opened.IsMissing)
            {
                Console.Error.WriteLine("retrocore-roms: " + opened.MissingMessage());
                Console.Error.WriteLine("retrocore-roms: nothing copied. Start RetroCore once to choose the data folder, or give one with --home.");
                return 2;
            }

            string machines = RetroCorePaths.GetMachinesRoot();
            Console.WriteLine("ROM store:    " + store);
            Console.WriteLine("Machines in:  " + machines);
            if (dryRun)
            {
                Console.WriteLine("Dry run: nothing is copied.");
            }

            RomStoreInstaller installer = new RomStoreInstaller(store, machines, RetroCorePaths.RomsSubfolder, dryRun, Console.WriteLine);
            bool clean = installer.Run();

            Console.WriteLine();
            Console.WriteLine((dryRun ? "Would copy: " : "Copied: ") + installer.Copied
                + "   already there: " + installer.AlreadyThere
                + "   clashes: " + installer.Clashes
                + "   machines: " + installer.Machines);
            if (!clean)
            {
                Console.WriteLine("A clash is a file of the same name with different bytes. It was left as it is.");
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
            Console.WriteLine("A file that is already there is never overwritten.");
        }
    }
}
