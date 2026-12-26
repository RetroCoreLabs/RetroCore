//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Abstractions.Machines
{
    /// <summary>
    /// Categories of media / content directories a machine can declare.
    /// Used by <see cref="MediaDirectoryAttribute"/> to tell host
    /// front-ends where to look for the machine's disk images, cartridges,
    /// tapes, save states, etc.  The enum values are stable — host UIs and
    /// launcher scripts persist their user-facing directory choices keyed
    /// by these names.
    /// </summary>
    public enum MachineMediaType
    {
        /// <summary>Floppy / system-specific disk images (.dsk, .d64, .d71, .d81, .img).</summary>
        Disks,
        /// <summary>Individual disk-drive folders (Drive8, Drive9, etc.) for machines with physically distinct drives.</summary>
        Drives,
        /// <summary>Cartridge files (.crt, .bin, etc.).</summary>
        Cartridges,
        /// <summary>Tape / cassette files (.tap, .t64, .wav, etc.).</summary>
        Tapes,
        /// <summary>Quick-save / load state files.</summary>
        SaveStates,
        /// <summary>Screenshot files (.png, .jpg).</summary>
        Screenshots,
        /// <summary>Hard-disk images (.hdd, .img, .vhd, etc.).</summary>
        HardDisks,
        /// <summary>CD / DVD images (.iso, .cue, .bin).</summary>
        OpticalDisks,
        /// <summary>Memory-card images (PlayStation, etc.).</summary>
        MemoryCards,
        /// <summary>Program files (.prg, .p00, .bas, .com, .kpm).</summary>
        Programs,
        /// <summary>Demo files and scene demos.</summary>
        Demos,
        /// <summary>Game files and software.</summary>
        Games,
        /// <summary>System utilities and tools.</summary>
        Utilities,
        /// <summary>BIOS files for systems that require them.</summary>
        BIOS,
        /// <summary>Firmware files.</summary>
        Firmware
    }

    /// <summary>
    /// Standard <c>%VAR%</c> names for startup scripts — one per
    /// <see cref="MachineMediaType"/> (e.g. <c>DISKS</c>, <c>HARDDISKS</c>).
    /// </summary>
    public static class MachineMediaScriptVariableNames
    {
        /// <summary>Return the stable uppercase script variable name for the given media type.</summary>
        public static string GetName(MachineMediaType type)
        {
            switch (type)
            {
                case MachineMediaType.Disks: return "DISKS";
                case MachineMediaType.Drives: return "DRIVES";
                case MachineMediaType.Cartridges: return "CARTRIDGES";
                case MachineMediaType.Tapes: return "TAPES";
                case MachineMediaType.SaveStates: return "SAVESTATE";
                case MachineMediaType.Screenshots: return "SCREENSHOT";
                case MachineMediaType.HardDisks: return "HARDDISKS";
                case MachineMediaType.OpticalDisks: return "OPTICALDISKS";
                case MachineMediaType.MemoryCards: return "MEMORYCARDS";
                case MachineMediaType.Programs: return "PROGRAMS";
                case MachineMediaType.Demos: return "DEMOS";
                case MachineMediaType.Games: return "GAMES";
                case MachineMediaType.Utilities: return "UTILITIES";
                case MachineMediaType.BIOS: return "BIOS";
                case MachineMediaType.Firmware: return "FIRMWARE";
                default: return type.ToString().ToUpperInvariant();
            }
        }

        /// <summary>All known script variable names — used to clear stale <c>%VAR%</c>s when switching machines.</summary>
        public static IReadOnlyList<string> AllMediaKeys => _allMedia.Value;

        private static readonly Lazy<string[]> _allMedia = new Lazy<string[]>(() =>
        {
            MachineMediaType[] values = (MachineMediaType[])Enum.GetValues(typeof(MachineMediaType));
            string[] arr = new string[values.Length];
            for (int i = 0; i < values.Length; i++)
                arr[i] = GetName(values[i]);
            return arr;
        });
    }

    /// <summary>
    /// Declares a media directory that a machine class supports — e.g. a TIKI-100
    /// machine decorates itself with <c>[MediaDirectory(MachineMediaType.Disks, "Disks")]</c>
    /// so the host front-end knows to create a "Disks" subfolder and route
    /// floppy-image files there.  Multiple attributes may decorate the same
    /// machine.
    ///
    /// <para>Renamed from <c>MediaDirectoryAttribute</c> — the "Machine"
    /// prefix was redundant when the attribute is already on a machine class.
    /// See <c>DOCS/MetadataAttributeRename.md</c> for the full rename mapping.</para>
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    public sealed class MediaDirectoryAttribute : Attribute
    {
        /// <summary>Category of media this directory holds.</summary>
        public MachineMediaType MediaType { get; }
        /// <summary>Subdirectory path relative to the machine's media root (e.g. <c>"Disks"</c> or <c>"Drives/8"</c>).</summary>
        public string SubPath { get; }
        /// <summary>Human-readable description shown in host UIs.</summary>
        public string Description { get; }

        /// <summary>Declare a supported media directory for the machine.</summary>
        /// <param name="mediaType">Category of media.</param>
        /// <param name="subPath">Optional subdirectory path relative to the media root.</param>
        /// <param name="description">Optional human-readable description.</param>
        public MediaDirectoryAttribute(MachineMediaType mediaType, string subPath = "", string description = "")
        {
            MediaType = mediaType;
            SubPath = subPath ?? string.Empty;
            Description = description ?? string.Empty;
        }

        /// <summary>
        /// Returns the media folders a machine type declares, including its base classes, minus
        /// every category a <see cref="NoMediaDirectoryAttribute"/> on the type or a base takes away.
        /// </summary>
        /// <remarks>
        /// Every reader of the folder declarations goes through here, so a model that shares a base
        /// class with a better-equipped one (a Macintosh 512K beside a Macintosh Plus) does not
        /// advertise a folder for hardware it does not have. Declaration order is kept.
        /// </remarks>
        /// <param name="machineType">
        /// The concrete machine class.
        /// </param>
        /// <returns>
        /// The declarations that apply to <paramref name="machineType"/>; empty when there are none.
        /// </returns>
        public static MediaDirectoryAttribute[] ForMachine(Type machineType)
        {
            if (machineType == null)
            {
                throw new ArgumentNullException(nameof(machineType));
            }
            object[] declared = machineType.GetCustomAttributes(typeof(MediaDirectoryAttribute), inherit: true);
            object[] removed = machineType.GetCustomAttributes(typeof(NoMediaDirectoryAttribute), inherit: true);
            List<MediaDirectoryAttribute> result = new List<MediaDirectoryAttribute>(declared.Length);
            for (int i = 0; i < declared.Length; i++)
            {
                MediaDirectoryAttribute md = (MediaDirectoryAttribute)declared[i];
                bool keep = true;
                for (int j = 0; j < removed.Length; j++)
                {
                    if (((NoMediaDirectoryAttribute)removed[j]).MediaType == md.MediaType)
                    {
                        keep = false;
                        break;
                    }
                }
                if (keep)
                {
                    result.Add(md);
                }
            }
            return result.ToArray();
        }
    }

    /// <summary>
    /// Takes away a media folder category that a machine class would otherwise inherit from its
    /// base class, because this model does not have the hardware for it.
    /// </summary>
    /// <remarks>
    /// Example: the Macintosh 128K and 512K derive from the Macintosh Plus class, which declares a
    /// hard-disk folder for its SCSI port. Those two models have no SCSI port, so they carry
    /// <c>[NoMediaDirectory(MachineMediaType.HardDisks)]</c>. Read through
    /// <see cref="MediaDirectoryAttribute.ForMachine"/>.
    /// </remarks>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    public sealed class NoMediaDirectoryAttribute : Attribute
    {
        /// <summary>
        /// Declares that the machine has no folder of this media category.
        /// </summary>
        /// <param name="mediaType">
        /// The category to take away.
        /// </param>
        public NoMediaDirectoryAttribute(MachineMediaType mediaType)
        {
            MediaType = mediaType;
        }

        /// <summary>
        /// The media category this machine does not have.
        /// </summary>
        public MachineMediaType MediaType { get; }
    }

    /// <summary>
    /// Runtime information about one of a machine's media directories — resolved at
    /// mount time by the host front-end.  Typically produced by reflecting over
    /// <see cref="MediaDirectoryAttribute"/> instances on the concrete
    /// machine type and combining with the user's chosen media root.
    /// </summary>
    public sealed class MachineMediaInfo
    {
        /// <summary>Category of media this directory holds.</summary>
        public MachineMediaType MediaType { get; }
        /// <summary>Subdirectory path relative to the media root.</summary>
        public string SubPath { get; }
        /// <summary>Human-readable description for UI labels.</summary>
        public string Description { get; }
        /// <summary>Fully-resolved absolute path on disk. Empty until the host has determined the media root.</summary>
        public string FullPath { get; set; }

        /// <summary>Construct a media-info entry from an attribute declaration.</summary>
        public MachineMediaInfo(MachineMediaType mediaType, string subPath = "", string description = "")
        {
            MediaType = mediaType;
            SubPath = subPath ?? string.Empty;
            Description = description ?? string.Empty;
            FullPath = string.Empty;
        }
    }

    /// <summary>
    /// Declares cartridge-support characteristics of a machine — whether
    /// cartridges may be swapped at runtime, whether the machine requires a
    /// reset after insertion, and which file extensions are valid.
    ///
    /// <para>Renamed from <c>MachineCartridgeSupportAttribute</c> — the "Machine"
    /// prefix was redundant.  See <c>DOCS/MetadataAttributeRename.md</c>.</para>
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
    public sealed class CartridgeSupportAttribute : Attribute
    {
        /// <summary>Whether cartridges can be swapped while the machine is running. Default <c>false</c> — most historical systems required a power-cycle / reset.</summary>
        public bool SupportsHotSwap { get; set; } = false;

        /// <summary>Whether the machine needs a reset after inserting a cartridge. Default <c>true</c>.</summary>
        public bool RequiresReset { get; set; } = true;

        /// <summary>Comma-separated list of valid cartridge file extensions (e.g. <c>".crt,.bin"</c>). Default <c>".crt"</c>.</summary>
        public string FileExtensions { get; set; } = ".crt";
    }
}
