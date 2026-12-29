//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

using RetroCore.Abstractions.Configuration; namespace RetroCore.Buses.NDBus.Configuration
{
    /// <summary>
    /// The deprecated environment-variable path, kept alive on purpose while settings migrate onto
    /// the real configuration surface (<see cref="IDeviceConfigurable"/> + the machine's
    /// <c>Config</c> command, which takes a key and a value and which the .ini scripts
    /// already drive).
    /// </summary>
    /// <remarks>
    /// <para>
    /// WHY A FALLBACK AT ALL, RATHER THAN JUST DELETING THE ENVIRONMENT READS. Every existing
    /// invocation - the Gate5R boot recipe, the peer lane's run scripts, whatever is in someone's
    /// shell right now - keeps working unchanged on the day the migration lands. Nothing has to be
    /// updated in lockstep, and nobody loses a nine-minute harness run to a setting that quietly
    /// stopped being read.
    /// </para>
    /// <para>
    /// WHY IT LOGS. A silent fallback would just be the old behaviour with extra steps. This warns
    /// ONCE per variable, naming the config key that replaces it, so a run still relying on the old
    /// path says so in its own log instead of working silently forever. When the warnings stop
    /// appearing, the fallback - and this class - can be deleted.
    /// </para>
    /// <para>
    /// ORDER OF PRECEDENCE IS DELIBERATE: the configured value always wins. The environment is only
    /// consulted when nothing has been configured, so adding a config line to an .ini reliably
    /// overrides a stale variable left in a shell. The reverse order would make a forgotten
    /// <c>set</c> silently beat the file the user just edited, which is the exact failure this
    /// whole migration exists to remove.
    /// </para>
    /// <para>
    /// Background, the full 111-variable catalog and the migration plan:
    /// <c>E:\Dev\Ronny\ND5000UC\docs\RETROCORE-ENV-VAR-CATALOG-AND-CONFIG-DESIGN-2026-08-26.md</c>.
    /// </para>
    /// </remarks>
    public static class LegacyEnvFallback
    {
        /// <summary>
        /// Variables already warned about, so the message appears once per process rather than once
        /// per read. A plain HashSet with a lock: this is touched a handful of times per run, not in
        /// any hot path, so the simplest correct thing is the right thing here.
        /// </summary>
        private static readonly HashSet<string> s_warned = new HashSet<string>(StringComparer.Ordinal);
        private static readonly object s_lock = new object();

        /// <summary>
        /// Read a deprecated environment variable, warning once that it is deprecated and naming the
        /// configuration key that replaces it.
        /// </summary>
        /// <param name="envName">
        /// The legacy variable, e.g. <c>NDIX_DISK_IMAGE</c>.
        /// </param>
        /// <param name="configKey">
        /// The replacement key as typed at the command line or in an .ini, e.g.
        /// <c>ndix_disk_image</c>. Named in the warning so the reader is told what to do, not just
        /// that they are wrong.
        /// </param>
        /// <returns>
        /// The variable's value, or <c>null</c> when it is unset or empty.
        /// </returns>
        public static string? Get(string envName, string configKey)
        {
            string? value = Environment.GetEnvironmentVariable(envName);
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            WarnOnce(envName, configKey);
            return value;
        }

        /// <summary>
        /// Read a deprecated environment variable as a boolean flag, using the same
        /// "1 means on, anything else means off" convention the existing engine reads use
        /// (see <c>ETHII_RX_INJECT</c>, <c>ND5000_SNIFF_REQUIRE_INIT</c>).
        /// </summary>
        /// <returns>
        /// <c>null</c> when the variable is unset - which is NOT the same as <c>false</c>. The
        /// caller needs the difference to tell "not configured, use the default" from "explicitly
        /// turned off".
        /// </returns>
        public static bool? GetFlag(string envName, string configKey)
        {
            string? value = Environment.GetEnvironmentVariable(envName);
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            WarnOnce(envName, configKey);
            return value == "1";
        }

        /// <summary>
        /// Parse a string into a flag, accepting the spellings a person actually types at a command
        /// line or in an .ini: on/off, true/false, yes/no, 1/0. Case-insensitive.
        /// </summary>
        /// <returns>
        /// <c>false</c> if the text is not a recognised flag spelling, so the caller can report a
        /// bad value rather than silently treating it as "off".
        /// </returns>
        public static bool TryParseFlag(string value, out bool result)
        {
            result = false;
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            switch (value.Trim().ToLowerInvariant())
            {
                case "1":
                case "on":
                case "true":
                case "yes":
                    result = true;
                    return true;

                case "0":
                case "off":
                case "false":
                case "no":
                    result = false;
                    return true;

                default:
                    return false;
            }
        }

        private static void WarnOnce(string envName, string configKey)
        {
            lock (s_lock)
            {
                if (!s_warned.Add(envName))
                {
                    return;
                }
            }

            Logger.Log(
                $"[config] DEPRECATED: the environment variable {envName} is still being used. "
                + $"Set it with \"Config {configKey} <value>\" in your .ini or at the command line "
                + "instead - the environment fallback will be removed.",
                Logger.LogLevel.Warning);
        }
    }
}
