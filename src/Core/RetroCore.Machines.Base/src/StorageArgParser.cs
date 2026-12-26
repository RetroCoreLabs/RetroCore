//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Storage;
using RetroCore.Common;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Standardised CLI argument parser for storage mount operations.
    /// Recognises the unified <c>--mount</c> / <c>--mount-ro</c> syntax
    /// and common legacy aliases (<c>--floppy</c>, <c>--hdd</c>, <c>--disk</c>).
    /// </summary>
    /// <remarks>
    /// <para><b>Standard syntax:</b></para>
    /// <list type="bullet">
    ///   <item><description><c>--mount slot:unit=path</c> — mount read/write</description></item>
    ///   <item><description><c>--mount slot:unit:type=path</c> — mount into a unit holding a device of that type, on a slot with device types (a SCSI target: <c>scsi:4:tape=sunos.tap</c>)</description></item>
    ///   <item><description><c>--mount-ro slot:unit=path</c> — mount read-only</description></item>
    ///   <item><description><c>--media path</c> — auto-mount from a media directory</description></item>
    ///   <item><description><c>--dir path</c> — set base directory for relative paths</description></item>
    /// </list>
    /// <para><b>Legacy aliases (backward compat):</b></para>
    /// <list type="bullet">
    ///   <item><description><c>--floppy=N=file</c> maps to <c>--mount floppy:N=file</c></description></item>
    ///   <item><description><c>--floppy-ro=N=file</c> maps to <c>--mount-ro floppy:N=file</c></description></item>
    ///   <item><description><c>--hdd=N=file</c> maps to <c>--mount hdd:N=file</c></description></item>
    ///   <item><description><c>--disk N=file</c> maps to <c>--mount disk:N=file</c></description></item>
    /// </list>
    /// </remarks>
    public static class StorageArgParser
    {
        /// <summary>
        /// Parse all storage-related arguments from <paramref name="args"/> and
        /// apply them to <paramref name="machine"/>. Non-storage arguments are
        /// silently skipped (the machine handles them separately).
        /// </summary>
        public static void ApplyAll(IStorageMountable machine, string[] args)
        {
            if (args == null) return;
            string? baseDir = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];

                if (a == "--dir" && i + 1 < args.Length)
                {
                    baseDir = Path.GetFullPath(args[++i]);
                    continue;
                }

                if (a == "--media" && i + 1 < args.Length)
                {
                    string mediaDir = Path.GetFullPath(args[++i]);
                    int mounted = machine.AutoMount(mediaDir);
                    Logger.Log($"[StorageArgParser] AutoMount from '{mediaDir}': {mounted} image(s) mounted", Logger.LogLevel.Machine);
                    continue;
                }

                if (a.StartsWith("--mount-ro ", StringComparison.Ordinal) ||
                    a.StartsWith("--mount-ro=", StringComparison.Ordinal))
                {
                    string spec = a.Substring("--mount-ro".Length).TrimStart('=', ' ');
                    ApplyMountSpec(machine, spec, readOnly: true, baseDir);
                    continue;
                }

                if (a == "--mount-ro" && i + 1 < args.Length)
                {
                    ApplyMountSpec(machine, args[++i], readOnly: true, baseDir);
                    continue;
                }

                if (a.StartsWith("--mount ", StringComparison.Ordinal) ||
                    a.StartsWith("--mount=", StringComparison.Ordinal))
                {
                    string spec = a.Substring("--mount".Length).TrimStart('=', ' ');
                    ApplyMountSpec(machine, spec, readOnly: false, baseDir);
                    continue;
                }

                if (a == "--mount" && i + 1 < args.Length)
                {
                    ApplyMountSpec(machine, args[++i], readOnly: false, baseDir);
                    continue;
                }

                // Legacy aliases
                if (TryParseLegacyFlag(a, "--floppy-ro=", "floppy", out string? legacySpec1))
                {
                    ApplyMountSpec(machine, legacySpec1!, readOnly: true, baseDir);
                    continue;
                }
                if (TryParseLegacyFlag(a, "--floppy=", "floppy", out string? legacySpec2))
                {
                    ApplyMountSpec(machine, legacySpec2!, readOnly: false, baseDir);
                    continue;
                }
                if (TryParseLegacyFlag(a, "--hdd=", "hdd", out string? legacySpec3))
                {
                    ApplyMountSpec(machine, legacySpec3!, readOnly: false, baseDir);
                    continue;
                }
                if (a == "--disk" && i + 1 < args.Length)
                {
                    string diskSpec = args[++i];
                    int eq = diskSpec.IndexOf('=');
                    if (eq > 0)
                    {
                        string rewritten = $"disk:{diskSpec.Substring(0, eq)}={diskSpec.Substring(eq + 1)}";
                        ApplyMountSpec(machine, rewritten, readOnly: false, baseDir);
                    }
                    continue;
                }
            }
        }

        /// <summary>Tries to handle a single argument at position <paramref name="index"/> as a storage flag.</summary>
        /// <remarks>
        /// On success, <paramref name="index"/> advances past every token consumed (e.g. a flag with its value).
        /// Recognised forms include <c>--dir</c>, <c>--disk</c>, <c>--hdd</c>, and the legacy <c>--mount</c> family.
        /// Unrecognised arguments are left untouched so the calling machine can route them through its own
        /// <c>ConfigureFromArgs</c>.
        /// </remarks>
        /// <param name="machine">Machine receiving the mount calls.</param>
        /// <param name="args">Full argument array.</param>
        /// <param name="index">Current parse position; advanced past consumed tokens on success.</param>
        /// <param name="baseDir">Current base directory; updated when a <c>--dir</c> flag is consumed.</param>
        /// <returns><see langword="true"/> when the argument was a storage flag and was consumed; otherwise <see langword="false"/>.</returns>
        public static bool TryApply(IStorageMountable machine, string[] args, ref int index, ref string? baseDir)
        {
            if (index >= args.Length) return false;
            string a = args[index];

            if (a == "--dir" && index + 1 < args.Length)
            {
                baseDir = Path.GetFullPath(args[++index]);
                return true;
            }

            if (a == "--media" && index + 1 < args.Length)
            {
                string mediaDir = Path.GetFullPath(args[++index]);
                machine.AutoMount(mediaDir);
                return true;
            }

            if (a == "--mount" && index + 1 < args.Length)
            {
                ApplyMountSpec(machine, args[++index], readOnly: false, baseDir);
                return true;
            }

            if (a == "--mount-ro" && index + 1 < args.Length)
            {
                ApplyMountSpec(machine, args[++index], readOnly: true, baseDir);
                return true;
            }

            if (TryParseLegacyFlag(a, "--floppy-ro=", "floppy", out string? spec1))
            { ApplyMountSpec(machine, spec1!, readOnly: true, baseDir); return true; }

            if (TryParseLegacyFlag(a, "--floppy=", "floppy", out string? spec2))
            { ApplyMountSpec(machine, spec2!, readOnly: false, baseDir); return true; }

            if (TryParseLegacyFlag(a, "--hdd=", "hdd", out string? spec3))
            { ApplyMountSpec(machine, spec3!, readOnly: false, baseDir); return true; }

            if (a == "--disk" && index + 1 < args.Length)
            {
                string diskSpec = args[++index];
                int eq = diskSpec.IndexOf('=');
                if (eq > 0)
                {
                    string rewritten = $"disk:{diskSpec.Substring(0, eq)}={diskSpec.Substring(eq + 1)}";
                    ApplyMountSpec(machine, rewritten, readOnly: false, baseDir);
                }
                return true;
            }

            return false;
        }

        /// <summary>Strips surrounding double-quotes and whitespace from a file path.</summary>
        /// <remarks>Windows .bat files often produce paths like <c>"C:\path with spaces\file.dsk"</c> where the quotes are part of the argument string itself; this helper makes the path usable by <see cref="System.IO.File"/> APIs.</remarks>
        /// <param name="path">Raw path string from the command line.</param>
        /// <returns>The trimmed path with any leading or trailing double-quote removed.</returns>
        public static string SanitizePath(string path)
        {
            return path.Trim().Trim('"');
        }

        private static void ApplyMountSpec(IStorageMountable machine, string spec, bool readOnly, string? baseDir)
        {
            // Format: slot:unit=path, or slot:unit:type=path for a slot whose units take a
            // device of a chosen type (a SCSI target: --mount scsi:4:tape=sunos.tap). Without a
            // type such a slot picks one from the file.
            int colon = spec.IndexOf(':');
            if (colon <= 0) return;
            string slotId = spec.Substring(0, colon);

            string remainder = spec.Substring(colon + 1);
            int eq = remainder.IndexOf('=');
            if (eq <= 0) return;

            string unitPart = remainder.Substring(0, eq);
            string? deviceType = null;
            int typeColon = unitPart.IndexOf(':');
            if (typeColon >= 0)
            {
                deviceType = unitPart.Substring(typeColon + 1);
                unitPart = unitPart.Substring(0, typeColon);
                if (deviceType.Length == 0) deviceType = null;
            }

            if (!int.TryParse(unitPart, out int unit)) return;
            string path = SanitizePath(remainder.Substring(eq + 1));

            if (baseDir != null && !Path.IsPathRooted(path))
                path = Path.Combine(baseDir, path);

            machine.MountFile(slotId, unit, path, readOnly, deviceType);
        }

        private static bool TryParseLegacyFlag(string arg, string prefix, string slotId, out string? rewritten)
        {
            rewritten = null;
            if (!arg.StartsWith(prefix, StringComparison.Ordinal)) return false;

            string spec = arg.Substring(prefix.Length);
            int eq = spec.IndexOf('=');
            if (eq <= 0) return false;

            rewritten = $"{slotId}:{spec.Substring(0, eq)}={spec.Substring(eq + 1)}";
            return true;
        }
    }
}
