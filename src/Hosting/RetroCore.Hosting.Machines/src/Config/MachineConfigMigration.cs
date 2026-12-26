//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Paths;
using RetroCore.Common;

namespace RetroCore.Hosting.Machines.Config
{
    /// <summary>
    /// Moves settings written before configuration was split per model onto their model, once.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this is a migration and not a fallback</b></para>
    /// Configuration used to be one <c>config.json</c> per machine FOLDER. Folders are shared:
    /// eight families share one, including all seven Apple II models, all five Macintosh models
    /// and all five BBC Micros, because they share ROMs and disk images. So a single file per
    /// folder meant every model in a family read and wrote the same settings — including each
    /// other's mounted disks.
    ///
    /// <para>That could have been handled by having the loader fall back to the old file whenever
    /// a model had none of its own. It is handled here instead, because a fallback is permanent:
    /// it puts a branch in the load path for ever, keeps the old file alive for ever, and leaves
    /// two places where a setting might live. Running once and leaving nothing behind means the
    /// steady-state loader is simply "read this model's file", and a second launch does no work
    /// at all.</para>
    ///
    /// <para><b>What happens to the old file</b></para>
    /// It is never deleted, because it holds paths the user chose and may still want.
    ///  - A folder with ONE model: the file is unambiguously that model's, so it is renamed to
    ///    that model's name and nothing is lost.
    ///  - A folder shared by SEVERAL models: nothing records which model wrote it, so it is
    ///    renamed out of the way rather than handed to a model that may not be its owner. Giving
    ///    it to whoever starts first is a guess, and that guess is what left a compact Macintosh
    ///    800K System floppy mounted on a Mac IIci, which then would not boot at all.
    /// </remarks>
    public static class MachineConfigMigration
    {
        /// <summary>File name configuration used before it was split per model.</summary>
        public const string LegacyFileName = "config.json";

        /// <summary>Suffix given to a shared folder's old file, which belongs to nobody in particular.</summary>
        public const string UnassignedSuffix = ".unassigned";

        /// <summary>
        /// Runs the migration over every machine folder.
        /// </summary>
        /// <param name="root">
        /// The configuration root; the machine folders sit under its Machines sub-folder.
        /// </param>
        /// <param name="machineIdsByFolder">
        /// Every folder that has machines, mapped to the ids of the models that use it. The host
        /// builds this from the catalogue it has already scanned.
        /// </param>
        /// <returns>
        /// How many old files were moved. Zero on every launch after the first.
        /// </returns>
        public static int Run(string root, IReadOnlyDictionary<string, IReadOnlyList<string>> machineIdsByFolder)
        {
            if (string.IsNullOrWhiteSpace(root) || machineIdsByFolder == null) return 0;
            MachineConfigStore.RefuseIfUserFolder(root);

            int moved = 0;
            IEnumerator<KeyValuePair<string, IReadOnlyList<string>>> folders = machineIdsByFolder.GetEnumerator();
            while (folders.MoveNext())
            {
                string folderName = folders.Current.Key;
                IReadOnlyList<string> ids = folders.Current.Value;
                if (string.IsNullOrWhiteSpace(folderName) || ids == null || ids.Count == 0) continue;

                string legacy = Path.Combine(root, RetroCorePaths.MachinesSubfolder, folderName, LegacyFileName);
                if (!File.Exists(legacy)) continue;

                if (MigrateOne(legacy, folderName, ids)) moved++;
            }

            return moved;
        }

        /// <summary>
        /// Moves one folder's old settings file.
        /// </summary>
        /// <param name="legacyPath">The old file.</param>
        /// <param name="folderName">Folder it sits in.</param>
        /// <param name="machineIds">Ids of the models that use the folder.</param>
        /// <returns><see langword="true"/> when the file was moved.</returns>
        private static bool MigrateOne(string legacyPath, string folderName, IReadOnlyList<string> machineIds)
        {
            string folder = Path.GetDirectoryName(legacyPath) ?? string.Empty;

            if (machineIds.Count == 1)
            {
                MachineConfigKey owner = new MachineConfigKey(folderName, machineIds[0]);
                string target = Path.Combine(folder, owner.FileName);

                // A model that already has its own file has newer settings than this. Keep both,
                // with the old one clearly out of the way.
                if (!File.Exists(target))
                {
                    return TryMove(legacyPath, target,
                        "moved to " + owner.MachineId + ", the only machine that uses the "
                        + folderName + " folder");
                }

                return TryMove(legacyPath, Path.Combine(folder, LegacyFileName + UnassignedSuffix),
                    owner.MachineId + " already has its own settings, so the older file was set aside");
            }

            return TryMove(legacyPath, Path.Combine(folder, LegacyFileName + UnassignedSuffix),
                "the " + folderName + " folder is used by " + machineIds.Count + " machines and "
                + "nothing records which of them wrote it, so it was set aside rather than given "
                + "to one of them");
        }

        /// <summary>
        /// Renames a file, saying what happened and never overwriting anything.
        /// </summary>
        /// <param name="from">File to move.</param>
        /// <param name="to">Where it should go.</param>
        /// <param name="why">Reason, for the log.</param>
        /// <returns><see langword="true"/> when the file was moved.</returns>
        private static bool TryMove(string from, string to, string why)
        {
            try
            {
                // Never clobber. If the destination is taken, number the copy rather than lose it.
                string target = to;
                int suffix = 2;
                while (File.Exists(target) && suffix < 100)
                {
                    target = to + "." + suffix.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    suffix++;
                }
                if (File.Exists(target)) return false;

                File.Move(from, target);
                Logger.Log("[Config] " + from + " -> " + target + ": " + why + ".",
                           Logger.LogLevel.Information);
                return true;
            }
            catch (Exception ex)
            {
                // A settings file that cannot be moved must not stop the program starting. The
                // model simply begins with fresh settings, which is the same as a new install.
                Logger.Log("[Config] could not move " + from + ": " + ex.GetType().Name + ": " + ex.Message,
                           Logger.LogLevel.Warning);
                return false;
            }
        }
    }
}
