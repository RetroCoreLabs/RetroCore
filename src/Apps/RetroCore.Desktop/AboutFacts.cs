//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Reflection;

namespace RetroCore.Desktop
{
    /// <summary>
    /// The facts the About section of Settings shows, and the version in the bottom row: product
    /// name, version, build, source, .NET runtime, copyright and the project's address.
    /// </summary>
    /// <remarks>
    /// These were the separate About window's. That window is gone (Ronny, 2026-12-03: only the
    /// Settings tab stays; Help, About RetroCore opens its About section). The version is read at
    /// run time from the entry assembly's informational version (falling back to its assembly
    /// version), so it follows the build without a constant here.
    /// </remarks>
    public static class AboutFacts
    {
        /// <summary>The project home page, shown as plain text.</summary>
        private const string ProjectUrl = "https://github.com/RetroCoreLabs";

        /// <summary>The one-line product tagline.</summary>
        private const string Tagline = "Emulating yesterday's technology with today's code";

        /// <summary>The copyright line.</summary>
        private const string Copyright = "© 1985–2026 Ronny Hansen — RetroCore Labs";

        /// <summary>The credit for the code the 68000 family processor is based on.</summary>
        private const string MusashiCredit = "68000 family processor based on Musashi, © 1998-2001 Karl Stenerud (MIT licence)";

        /// <summary>The credit for the chips and SCSI devices ported from MAME, and where the licences are.</summary>
        private const string OthersCredit = "SCSI and several chips based on MAME (BSD-3-Clause licence); all notices: Help, Licences";

        /// <summary>
        /// Resolves a human-readable version string from the entry assembly.
        /// </summary>
        /// <remarks>
        /// Prefers the informational version (which carries any semantic / git suffix), then the
        /// assembly version, and finally a literal fallback when none is present.
        /// </remarks>
        /// <returns>
        /// The best available version string.
        /// </returns>
        internal static string ResolveVersion()
        {
            Assembly assembly = Assembly.GetEntryAssembly() ?? typeof(AboutFacts).Assembly;

            AssemblyInformationalVersionAttribute? info =
                assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
            if (info != null && !string.IsNullOrWhiteSpace(info.InformationalVersion))
            {
                // Strip the "+<commit-hash>" build-metadata suffix SourceLink appends, for readability.
                string text = info.InformationalVersion;
                int plus = text.IndexOf('+');
                return plus >= 0 ? text.Substring(0, plus) : text;
            }

            Version? version = assembly.GetName().Version;
            return version != null ? version.ToString() : "unknown";
        }

        /// <summary>
        /// The facts as text, one a line, for the About section of Settings.
        /// </summary>
        /// <returns>
        /// Name, version, build, source, runtime, copyright and address.
        /// </returns>
        internal static string Facts()
        {
            return "RetroCore - " + Tagline + "\n"
                + "Version " + ResolveVersion() + "\n"
                + "Built " + BuildIdentity.DescribeBuiltAt() + "\n"
                + "Source " + BuildIdentity.DescribeSource() + "\n"
                + "Runtime " + System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription + "\n"
                + Copyright + "\n"
                + MusashiCredit + "\n"
                + OthersCredit + "\n"
                + ProjectUrl;
        }
    }
}
