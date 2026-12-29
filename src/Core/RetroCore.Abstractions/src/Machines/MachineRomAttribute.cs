//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Machines
{
    /// <summary>
    /// Declares one ROM "slot" that a machine needs in order to boot — e.g. the
    /// system / Monitor ROM, a video character ROM, a disk-controller boot PROM.
    /// A machine decorates itself with one <see cref="MachineRomAttribute"/> per
    /// slot, and the generic ROM resolver (<c>RomManager</c> in
    /// <c>RetroCore.Machines.Base</c>) reflects these at machine
    /// construction to locate, integrity-check, and report the files.
    ///
    /// <para>The attribute is the single declarative manifest of what a machine
    /// expects on disk. It lives WITH the machine (compiled into the DLL) so the
    /// host catalogue can inspect it WITHOUT instantiating the machine — the same
    /// reflection pattern as <see cref="MediaDirectoryAttribute"/> and
    /// <see cref="MachineAttribute"/>.</para>
    ///
    /// <para><b>Where the files are searched</b>: the resolver combines the
    /// machine home (<c>RetroCorePaths.GetMachineHome</c>) with the
    /// <see cref="MediaDirectoryAttribute"/> entries whose
    /// <see cref="MediaDirectoryAttribute.MediaType"/> equals this slot's
    /// <see cref="MediaType"/> (default <see cref="MachineMediaType.Firmware"/> —
    /// conventionally the <c>ROMs</c> subfolder). So a machine MUST also declare
    /// <c>[MediaDirectory(MachineMediaType.Firmware, "ROMs")]</c> for its ROM
    /// slots to resolve.</para>
    ///
    /// <para><b>Integrity checks</b> (all optional, applied in this order):</para>
    /// <list type="number">
    ///   <item><description><see cref="Sizes"/> — if non-empty, the file's byte length must be one of these. ROMs legitimately ship in multiple sizes (a 2 KB Monitor vs a 32 KB combined image), so this is a list.</description></item>
    ///   <item><description><see cref="Md5"/> — if non-empty, the file's MD5 (lowercase hex) must match one of these. Multiple accepted hashes cover regional / revision variants of the same logical ROM.</description></item>
    /// </list>
    ///
    /// <para>When both lists are empty the slot is satisfied by the first
    /// existing candidate file (filename-only resolution — the legacy
    /// behaviour). When a slot is <see cref="Required"/> and cannot be satisfied
    /// the resolver records a critical entry in the machine's ROM report; the
    /// host surfaces that to the user (the machine cannot start) rather than
    /// silently booting on a zeroed / fallback ROM.</para>
    /// </summary>
    // Inherited = false so a model subclass (e.g. AppleIIeMachine : AppleIIMachine)
    // does NOT pick up its base's ROM slots in addition to its own — each concrete
    // machine type declares exactly the slots it needs.
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
    public sealed class MachineRomAttribute : Attribute
    {
        /// <summary>
        /// Stable slot identifier (e.g. <c>"system"</c>, <c>"video"</c>,
        /// <c>"boot"</c>). Used as the key for CLI overrides
        /// (<c>--rom:&lt;slot&gt;=&lt;path&gt;</c>) and the
        /// <c>roms.override.json</c> file, and shown in the ROM report.
        /// Case-insensitive; must be unique per machine.
        /// </summary>
        public string Slot { get; }

        /// <summary>
        /// Candidate filenames searched in order within each ROM directory; the
        /// first existing file that passes the integrity checks wins. Never null
        /// (defaults to an empty array).
        /// </summary>
        public string[] Files { get; set; }

        /// <summary>
        /// Accepted MD5 hashes (lowercase hex, no separators). When non-empty the
        /// resolved file's MD5 must match one of these or the slot is reported as
        /// a checksum mismatch. Empty (the default) skips MD5 verification.
        /// </summary>
        public string[] Md5 { get; set; }

        /// <summary>
        /// Accepted file sizes in bytes. When non-empty the resolved file's
        /// length must be one of these or the slot is reported as a size
        /// mismatch. Empty (the default) accepts any size.
        /// </summary>
        public int[] Sizes { get; set; }

        /// <summary>
        /// The size in bytes of the file this slot was tested with, or 0. For the user only: unlike
        /// <see cref="Sizes"/> it refuses no file, so another version of the ROM can still be tried.
        /// </summary>
        public int TestedSize { get; set; }

        /// <summary>
        /// The MD5 (lowercase hex) of the file this slot was tested with, or empty. For the user only:
        /// unlike <see cref="Md5"/> it refuses no file.
        /// </summary>
        public string TestedMd5 { get; set; } = string.Empty;

        /// <summary>
        /// When <c>true</c> (the default) a machine cannot boot without this
        /// slot; an unsatisfied required slot is a critical condition the host
        /// must surface. Set <c>false</c> for optional ROMs (e.g. an alternate
        /// character set) whose absence merely degrades the experience.
        /// </summary>
        public bool Required { get; set; } = true;

        /// <summary>Human-readable description shown in host UIs and the ROM report (e.g. "System ROM: 2 KB Monitor or 12 KB BASIC+Monitor").</summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>
        /// Which <see cref="MediaDirectoryAttribute"/> directories this slot
        /// searches. Defaults to <see cref="MachineMediaType.Firmware"/> (the
        /// conventional <c>ROMs</c> folder). Set to <see cref="MachineMediaType.BIOS"/>
        /// or another category only when a machine separates its ROM kinds into
        /// distinct media folders.
        /// </summary>
        public MachineMediaType MediaType { get; set; } = MachineMediaType.Firmware;

        /// <summary>Declare a ROM slot. Populate <see cref="Files"/> (and optionally <see cref="Md5"/> / <see cref="Sizes"/>) via named initializers.</summary>
        /// <param name="slot">Stable slot identifier — see <see cref="Slot"/>.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="slot"/> is null, empty, or whitespace.</exception>
        public MachineRomAttribute(string slot)
        {
            if (string.IsNullOrWhiteSpace(slot))
                throw new ArgumentException("slot is required.", nameof(slot));
            Slot = slot;
            Files = Array.Empty<string>();
            Md5 = Array.Empty<string>();
            Sizes = Array.Empty<int>();
        }

        /// <summary>
        /// Finds the slot a machine type declares under a name.
        /// </summary>
        /// <param name="machineType">
        /// The machine class.
        /// </param>
        /// <param name="slot">
        /// The slot name; case does not matter.
        /// </param>
        /// <returns>
        /// The slot, or null when the machine declares none of that name.
        /// </returns>
        public static MachineRomAttribute? Find(Type machineType, string slot)
        {
            if (machineType == null || string.IsNullOrEmpty(slot))
            {
                return null;
            }
            object[] attrs = machineType.GetCustomAttributes(typeof(MachineRomAttribute), inherit: false);
            for (int i = 0; i < attrs.Length; i++)
            {
                if (attrs[i] is MachineRomAttribute rom && string.Equals(rom.Slot, slot, StringComparison.OrdinalIgnoreCase))
                {
                    return rom;
                }
            }
            return null;
        }

        /// <summary>
        /// Gives the folders a slot's files are looked for in, in search order.
        /// </summary>
        /// <remarks>
        /// Every <see cref="MediaDirectoryAttribute"/> of the machine whose media type is
        /// <paramref name="mediaType"/>, under <paramref name="machineHome"/>, each once. A machine
        /// that declares none gets the <c>ROMs</c> folder under its home, then the home itself, so a
        /// ROM dropped straight into the home is still found. A folder that does not exist stays in
        /// the list, so a "looked in" message can name it.
        /// </remarks>
        /// <param name="machineType">
        /// The machine class.
        /// </param>
        /// <param name="machineHome">
        /// The machine's home folder.
        /// </param>
        /// <param name="mediaType">
        /// The slot's <see cref="MediaType"/>.
        /// </param>
        /// <returns>
        /// The folders, full paths.
        /// </returns>
        public static System.Collections.Generic.List<string> SearchFolders(Type machineType, string machineHome, MachineMediaType mediaType)
        {
            MediaDirectoryAttribute[] attrs = MediaDirectoryAttribute.ForMachine(machineType);
            System.Collections.Generic.List<string> result = new System.Collections.Generic.List<string>(attrs.Length);
            System.Collections.Generic.HashSet<string> seen = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < attrs.Length; i++)
            {
                MediaDirectoryAttribute md = attrs[i];
                if (md.MediaType != mediaType) continue;
                string dir = string.IsNullOrEmpty(md.SubPath) ? machineHome : System.IO.Path.Combine(machineHome, md.SubPath);
                if (seen.Add(dir)) result.Add(dir);
            }
            if (result.Count == 0)
            {
                result.Add(System.IO.Path.Combine(machineHome, Paths.RetroCorePaths.RomsSubfolder));
                result.Add(machineHome);
            }
            return result;
        }
    }
}
