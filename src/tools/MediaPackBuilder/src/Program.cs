//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using RetroCore.Media.Catalogue;

namespace RetroCore.Tools.MediaPackBuilder
{
    /// <summary>
    /// The <c>media-pack-builder</c> program: reads its options, then builds the catalogue pack.
    /// </summary>
    public static class Program
    {
        /// <summary>
        /// Entry point.
        /// </summary>
        /// <param name="args">
        /// The command line; <c>--help</c> lists it.
        /// </param>
        /// <returns>
        /// 0 when every site was built, 1 when the pack was written but some sites failed, 2 when
        /// the options are wrong or no pack was written.
        /// </returns>
        public static int Main(string[] args)
        {
            string iniPath = Path.Combine(AppContext.BaseDirectory, PackBuilderOptions.IniFileName);
            string? iniText = File.Exists(iniPath) ? File.ReadAllText(iniPath) : null;
            PackBuilderOptions options = PackBuilderOptions.Parse(args, iniText);
            if (options.Problem != null)
            {
                Console.Error.WriteLine(options.Problem);
                return 2;
            }
            if (options.Help)
            {
                Console.Write(PackBuilderOptions.HelpText);
                return 0;
            }
            PackBuilder builder = new PackBuilder(Console.Out, Console.Error);
            return builder.Run(options, HttpMediaCatalogueTransport.CreateObeyingRobotsTxt(), Environment.CurrentDirectory);
        }
    }
}
