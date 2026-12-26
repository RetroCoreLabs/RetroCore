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
    /// Which build of RetroCore is actually running — version, when it was built, and the commit
    /// it came from.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists</b></para>
    /// Asked for on 10 September 2026: the build date and time belong in Help / About. The reason
    /// it matters is that several copies of <c>retrocore.exe</c> can sit on one machine — a Debug
    /// build, the publish folder, an older copy someone kept — and the version number cannot tell
    /// two builds of the same version apart. A stale binary that looks right is worse than one
    /// that fails outright, because the pass is believed.
    ///
    /// <para><b>Where the values come from</b></para>
    /// The project stamps them into the assembly at build time as
    /// <c>AssemblyMetadataAttribute</c> pairs. See the <c>CaptureGitIdentity</c> target in
    /// <c>RetroCore.Desktop.csproj</c>. Nothing here is computed at run time, so the
    /// stamp describes the build rather than the moment it is read.
    ///
    /// <para><b>It never throws</b></para>
    /// Every value falls back to <see cref="Unknown"/>. A missing stamp is a small loss of
    /// information; an exception while reporting who you are would take down the window that was
    /// only ever meant to say hello.
    /// </remarks>
    public static class BuildIdentity
    {
        /// <summary>
        /// What a value reads when the build did not record it.
        /// </summary>
        public const string Unknown = "unknown";

        /// <summary>
        /// The assembly whose stamp is reported.
        /// </summary>
        /// <remarks>
        /// The entry assembly is the program somebody launched, which is what "which build am I
        /// looking at" is really asking. Under a test runner the entry assembly is the runner
        /// itself and carries none of our stamp, so this falls back to the assembly this type
        /// lives in — otherwise a reporter of build identity could not itself be tested, which is
        /// exactly the wrong property for it to have.
        /// </remarks>
        private static readonly Assembly Stamped = ChooseStampedAssembly();

        /// <summary>
        /// The version string, without the commit suffix the SDK appends.
        /// </summary>
        public static string Version { get; } = ReadVersion();

        /// <summary>
        /// The date the build was made, as recorded by MSBuild.
        /// </summary>
        public static string BuildDate { get; } = ReadMetadata("BuildDate");

        /// <summary>
        /// The time of day the build was made, as recorded by MSBuild.
        /// </summary>
        public static string BuildTime { get; } = ReadMetadata("BuildTime");

        /// <summary>
        /// The short git commit the build came from.
        /// </summary>
        public static string Commit { get; } = ReadMetadata("GitCommit");

        /// <summary>
        /// The branch the build came from.
        /// </summary>
        public static string Branch { get; } = ReadMetadata("GitBranch");

        /// <summary>
        /// Whether the working tree had uncommitted changes when the build was made.
        /// </summary>
        /// <remarks>
        /// This matters more than the hash does. A commit on its own claims the build is exactly
        /// that commit, and during ordinary work it usually is not — so a hash without this flag
        /// is a confident lie.
        /// </remarks>
        public static bool IsDirty { get; } =
            string.Equals(ReadMetadata("GitDirty"), "true", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The build date and time as one line, for the About window.
        /// </summary>
        /// <returns>
        /// Something like <c>10.Sep.2026 14:31:07</c>, or <see cref="Unknown"/> when the build
        /// recorded neither.
        /// </returns>
        public static string DescribeBuiltAt()
        {
            bool haveDate = !string.Equals(BuildDate, Unknown, StringComparison.Ordinal);
            bool haveTime = !string.Equals(BuildTime, Unknown, StringComparison.Ordinal);

            if (haveDate && haveTime) return BuildDate + " " + BuildTime;
            if (haveDate) return BuildDate;
            if (haveTime) return BuildTime;
            return Unknown;
        }

        /// <summary>
        /// The commit, branch and dirty flag as one line, for the About window.
        /// </summary>
        /// <returns>
        /// Something like <c>09c548482ab1 on master (uncommitted changes)</c>.
        /// </returns>
        public static string DescribeSource()
        {
            if (string.Equals(Commit, Unknown, StringComparison.Ordinal)) return Unknown;

            string branch = string.Equals(Branch, Unknown, StringComparison.Ordinal)
                ? string.Empty
                : " on " + Branch;
            string dirty = IsDirty ? " (uncommitted changes)" : string.Empty;
            return Commit + branch + dirty;
        }

        /// <summary>
        /// The whole story in one sentence, for a log line or a status bar.
        /// </summary>
        /// <returns>
        /// A single descriptive line naming this build.
        /// </returns>
        public static string Describe()
        {
            return "RetroCore " + Version + ", " + DescribeSource() + ", built " + DescribeBuiltAt();
        }

        /// <summary>
        /// Picks the assembly to read the stamp from.
        /// </summary>
        /// <returns>
        /// The entry assembly when it carries our stamp, otherwise the assembly this type is in.
        /// </returns>
        private static Assembly ChooseStampedAssembly()
        {
            Assembly self = typeof(BuildIdentity).Assembly;

            try
            {
                Assembly? entry = Assembly.GetEntryAssembly();
                if (entry == null) return self;
                return HasOurStamp(entry) ? entry : self;
            }
            catch
            {
                return self;
            }
        }

        /// <summary>
        /// Whether an assembly carries the build stamp this class looks for.
        /// </summary>
        /// <param name="assembly">
        /// The assembly to inspect.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when it was built by this project's rules.
        /// </returns>
        private static bool HasOurStamp(Assembly assembly)
        {
            AssemblyMetadataAttribute[] all = ReadMetadataAttributes(assembly);
            for (int i = 0; i < all.Length; i++)
            {
                if (string.Equals(all[i].Key, "BuildDate", StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>
        /// Reads the stamped assembly's version.
        /// </summary>
        /// <returns>
        /// The version, or <see cref="Unknown"/>.
        /// </returns>
        private static string ReadVersion()
        {
            try
            {
                AssemblyInformationalVersionAttribute? informational =
                    Stamped.GetCustomAttribute<AssemblyInformationalVersionAttribute>();

                if (informational != null && !string.IsNullOrWhiteSpace(informational.InformationalVersion))
                {
                    // The part after the plus is dropped. The SDK appends the full forty-character
                    // commit here on its own, which would print the hash twice on one line — once
                    // unreadably. The commit is reported properly beside it.
                    string text = informational.InformationalVersion;
                    int plus = text.IndexOf('+');
                    return plus > 0 ? text.Substring(0, plus) : text;
                }

                Version? version = Stamped.GetName().Version;
                return version == null ? Unknown : version.ToString();
            }
            catch
            {
                return Unknown;
            }
        }

        /// <summary>
        /// Reads one build-time metadata value from the stamped assembly.
        /// </summary>
        /// <param name="key">
        /// The metadata key, spelled as it is in the project file.
        /// </param>
        /// <returns>
        /// The value, or <see cref="Unknown"/> when the build did not record it.
        /// </returns>
        private static string ReadMetadata(string key)
        {
            AssemblyMetadataAttribute[] all = ReadMetadataAttributes(Stamped);
            for (int i = 0; i < all.Length; i++)
            {
                if (!string.Equals(all[i].Key, key, StringComparison.Ordinal)) continue;
                string? value = all[i].Value;
                return string.IsNullOrEmpty(value) ? Unknown : value;
            }
            return Unknown;
        }

        /// <summary>
        /// Materialises an assembly's metadata attributes into an array.
        /// </summary>
        /// <param name="assembly">
        /// The assembly to read.
        /// </param>
        /// <returns>
        /// The attributes, or an empty array when there are none or they cannot be read.
        /// </returns>
        /// <remarks>
        /// An array walked by index rather than an enumerable chain, per the house rules. This
        /// runs once at startup and must not be the reason a window fails to open, so it is
        /// guarded whole.
        /// </remarks>
        private static AssemblyMetadataAttribute[] ReadMetadataAttributes(Assembly assembly)
        {
            try
            {
                System.Collections.Generic.IEnumerable<AssemblyMetadataAttribute> attributes =
                    assembly.GetCustomAttributes<AssemblyMetadataAttribute>();
                if (attributes == null) return Array.Empty<AssemblyMetadataAttribute>();

                System.Collections.Generic.List<AssemblyMetadataAttribute> list =
                    new System.Collections.Generic.List<AssemblyMetadataAttribute>(attributes);
                return list.ToArray();
            }
            catch
            {
                return Array.Empty<AssemblyMetadataAttribute>();
            }
        }
    }
}
