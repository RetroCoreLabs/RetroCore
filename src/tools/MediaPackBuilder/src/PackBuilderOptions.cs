//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;

namespace RetroCore.Tools.MediaPackBuilder
{
    /// <summary>
    /// What one run of the pack builder is asked to do: read from <c>MediaPackBuilder.ini</c>
    /// beside the program, then from the command line, which wins.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every option is a command-line flag, a key in the ini file and a line in
    /// <see cref="HelpText"/> (the project rule for runtime options). A test checks that each one
    /// is in all three.
    /// </para>
    /// <para>
    /// The ini file is plain <c>key=value</c> lines; a line starting with <c>#</c> or <c>;</c> is
    /// a comment. A key or a flag the builder does not know is an error, not something to skip,
    /// so a mistyped option shows up instead of silently doing nothing.
    /// </para>
    /// </remarks>
    public sealed class PackBuilderOptions
    {
        /// <summary>
        /// Every option's name: the flag is <c>--</c> and the name, the ini key is the name.
        /// </summary>
        public static readonly string[] Keys = { "out", "cache", "machines", "noindex", "demozoo-key" };

        /// <summary>
        /// The ini file's name, looked for beside the program.
        /// </summary>
        public const string IniFileName = "MediaPackBuilder.ini";

        /// <summary>
        /// The cache folder used when none is given, in the current folder.
        /// </summary>
        public const string DefaultCacheFolder = "MediaPackBuilder-cache";

        /// <summary>
        /// The help text; it names every flag and every ini key.
        /// </summary>
        public const string HelpText =
            "media-pack-builder [options]\n" +
            "\n" +
            "Builds the site indexes of every machine in the media catalogue's shipped\n" +
            "online-sources.json and writes media-catalogue-pack.zip, the pack that ships\n" +
            "beside retrocore.exe so a new user's first search is answered from disk.\n" +
            "It walks every site, so it needs the network and takes a long time.\n" +
            "\n" +
            "Each option is also a key in MediaPackBuilder.ini beside the program\n" +
            "(key=value lines, # or ; starts a comment); the command line wins.\n" +
            "\n" +
            "  --out <path>          ini: out=<path>\n" +
            "                        Where to write the pack. Default: media-catalogue-pack.zip\n" +
            "                        in the current folder.\n" +
            "  --cache <folder>      ini: cache=<folder>\n" +
            "                        The folder the indexes are built in. Kept between runs, so\n" +
            "                        the next run only refreshes them. Default:\n" +
            "                        MediaPackBuilder-cache in the current folder. Only the\n" +
            "                        shipped sources go in; the user's own online-sources.json\n" +
            "                        is never read.\n" +
            "  --machines <id,id>    ini: machines=<id,id>\n" +
            "                        Only these machines ([Machine] ids). Default: every machine\n" +
            "                        in the shipped online-sources.json.\n" +
            "  --noindex             ini: noindex=true\n" +
            "                        Pack the cache folder as it is, without building indexes.\n" +
            "  --demozoo-key <key>   ini: demozoo-key=<key>\n" +
            "                        Your own Demozoo API key; Demozoo needs one from\n" +
            "                        1 November 2026. Without it the Demozoo indexes fail and\n" +
            "                        are left out of the pack.\n" +
            "  --help, -h, /?        Show this text.\n" +
            "\n" +
            "Exit code: 0 when every site was built, 1 when the pack was written but some\n" +
            "sites failed (listed above it), 2 when the options are wrong or no pack was written.\n";

        /// <summary>
        /// Creates the options with every default.
        /// </summary>
        public PackBuilderOptions()
        {
        }

        /// <summary>
        /// Where to write the pack, or null for the default.
        /// </summary>
        public string? Out { get; private set; }

        /// <summary>
        /// The folder the indexes are built in, or null for the default.
        /// </summary>
        public string? Cache { get; private set; }

        /// <summary>
        /// The machine ids to build, or null for every machine in the shipped list.
        /// </summary>
        public string[]? Machines { get; private set; }

        /// <summary>
        /// True to pack the cache folder as it is.
        /// </summary>
        public bool NoIndex { get; private set; }

        /// <summary>
        /// The Demozoo key, or null for none.
        /// </summary>
        public string? DemozooKey { get; private set; }

        /// <summary>
        /// True when the help text was asked for.
        /// </summary>
        public bool Help { get; private set; }

        /// <summary>
        /// What was wrong with the ini file or the command line, or null.
        /// </summary>
        public string? Problem { get; private set; }

        /// <summary>
        /// Reads the ini text, then the command line over it.
        /// </summary>
        /// <param name="args">
        /// The command line, as <c>Main</c> receives it.
        /// </param>
        /// <param name="iniText">
        /// The ini file's text, or null when there is none.
        /// </param>
        /// <returns>
        /// The options; <see cref="Problem"/> says what was wrong, if anything.
        /// </returns>
        public static PackBuilderOptions Parse(string[] args, string? iniText)
        {
            PackBuilderOptions o = new PackBuilderOptions();
            if (iniText != null)
            {
                string[] lines = iniText.Split('\n');
                for (int i = 0; i < lines.Length && o.Problem == null; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line[0] == '#' || line[0] == ';')
                    {
                        continue;
                    }
                    int eq = line.IndexOf('=');
                    if (eq <= 0)
                    {
                        o.Problem = IniFileName + " line " + (i + 1).ToString(CultureInfo.InvariantCulture) + " is not key=value: " + line;
                        break;
                    }
                    string key = line.Substring(0, eq).Trim();
                    string value = line.Substring(eq + 1).Trim();
                    if (!o.Set(key, value, IniFileName + " line " + (i + 1).ToString(CultureInfo.InvariantCulture)))
                    {
                        break;
                    }
                }
            }
            if (args == null)
            {
                return o;
            }
            for (int i = 0; i < args.Length && o.Problem == null; i++)
            {
                string a = args[i];
                if (string.Equals(a, "--help", StringComparison.Ordinal) || string.Equals(a, "-h", StringComparison.Ordinal) || string.Equals(a, "/?", StringComparison.Ordinal))
                {
                    o.Help = true;
                    continue;
                }
                if (string.Equals(a, "--noindex", StringComparison.Ordinal))
                {
                    o.NoIndex = true;
                    continue;
                }
                if (!a.StartsWith("--", StringComparison.Ordinal))
                {
                    o.Problem = "Unknown argument " + a + "; see --help.";
                    break;
                }
                string name = a.Substring(2);
                if (string.Equals(name, "noindex", StringComparison.Ordinal) || Array.IndexOf(Keys, name) < 0)
                {
                    o.Problem = "Unknown option " + a + "; see --help.";
                    break;
                }
                if (i + 1 >= args.Length)
                {
                    o.Problem = a + " needs a value; see --help.";
                    break;
                }
                o.Set(name, args[i + 1], a);
                i++;
            }
            return o;
        }

        private bool Set(string key, string value, string where)
        {
            switch (key)
            {
                case "out":
                    Out = value.Length > 0 ? value : null;
                    return true;
                case "cache":
                    Cache = value.Length > 0 ? value : null;
                    return true;
                case "machines":
                    Machines = SplitIds(value);
                    return true;
                case "noindex":
                    if (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
                    {
                        NoIndex = true;
                        return true;
                    }
                    if (string.Equals(value, "false", StringComparison.OrdinalIgnoreCase))
                    {
                        NoIndex = false;
                        return true;
                    }
                    Problem = where + ": noindex is true or false, not " + value + ".";
                    return false;
                case "demozoo-key":
                    DemozooKey = value.Length > 0 ? value : null;
                    return true;
                default:
                    Problem = where + ": unknown key " + key + "; see --help.";
                    return false;
            }
        }

        private static string[]? SplitIds(string value)
        {
            string[] parts = value.Split(',');
            List<string> ids = new List<string>(parts.Length);
            for (int i = 0; i < parts.Length; i++)
            {
                string id = parts[i].Trim();
                if (id.Length > 0)
                {
                    ids.Add(id);
                }
            }
            return ids.Count > 0 ? ids.ToArray() : null;
        }
    }
}
