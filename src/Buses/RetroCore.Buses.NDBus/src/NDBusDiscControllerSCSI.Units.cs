//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Runtime.InteropServices.Marshalling;
using RetroCore.Buses.NDBus.IO;
using RetroCore.Buses.SCSI; using RetroCore.Devices.SCSI; using RetroCore.Buses.NDBus.SCSI;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Chips.Ncr.SCSI.NCR5386;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    // Which kind of unit, disk or tape, sits at each SCSI address.
    public partial class NDBusDiscControllerSCSI
    {
        /// <summary>
        /// The kind of target on a SCSI id (nd100x SCSIUnitType). The disk and the
        /// streamer are implemented; CD-ROM and floppy are names only, refused by
        /// <see cref="SetUnitType"/>.
        /// </summary>
        public enum ScsiUnitType
        {
            /// <summary>Not set. In RetroCore the unit keeps its power-on Micropolis disk.</summary>
            None,

            /// <summary>Micropolis 1375 (ND variant) disk.</summary>
            Hdd,

            /// <summary>Tandberg TDC 3600 streamer on a SIMH .tap image.</summary>
            Tape,

            /// <summary>Not implemented.</summary>
            CdRom,

            /// <summary>Not implemented.</summary>
            Floppy
        }

        /// <summary>
        /// The unit type named by a configuration prefix (nd100x scsi_parse_unit_type):
        /// "hdd", "tape", "cdrom", "floppy". Anything else is <see cref="ScsiUnitType.None"/>.
        /// </summary>
        /// <param name="name">The name, lower case as nd100x takes it; case is ignored here.</param>
        /// <returns>The type, or None for a name that is not a type.</returns>
        public static ScsiUnitType ParseUnitType(string name)
        {
            if (name == null) return ScsiUnitType.None;
            if (string.Equals(name, "hdd", StringComparison.OrdinalIgnoreCase)) return ScsiUnitType.Hdd;
            if (string.Equals(name, "tape", StringComparison.OrdinalIgnoreCase)) return ScsiUnitType.Tape;
            if (string.Equals(name, "cdrom", StringComparison.OrdinalIgnoreCase)) return ScsiUnitType.CdRom;
            if (string.Equals(name, "floppy", StringComparison.OrdinalIgnoreCase)) return ScsiUnitType.Floppy;
            return ScsiUnitType.None;
        }

        /// <summary>The name of a unit type, as nd100x scsi_unit_type_name prints it.</summary>
        public static string UnitTypeName(ScsiUnitType type)
        {
            switch (type)
            {
                case ScsiUnitType.Hdd: return "hdd";
                case ScsiUnitType.Tape: return "tape";
                case ScsiUnitType.CdRom: return "cdrom";
                case ScsiUnitType.Floppy: return "floppy";
                default: return "none";
            }
        }

        /// <summary>
        /// Split an optional "TYPE:" prefix off an attach file name, the way nd100x
        /// parses --scsiN=[TYPE:]FILE. The prefix counts only when the text before the
        /// first ':' comes before any '/' or '\', and is longer than one character, so
        /// a bare path (a Windows "C:\..." path, or "/tmp/a:b.img") stays a file name.
        /// Text there that is not a known type is a typo, not a path: it is reported.
        /// </summary>
        /// <param name="spec">The attach file text, e.g. "tape:backup.tap".</param>
        /// <param name="type">The type named, or Hdd when there is no prefix (the nd100x default).</param>
        /// <param name="file">The file name after the prefix.</param>
        /// <param name="error">Why the text was refused, or null.</param>
        /// <returns>true when the text was understood.</returns>
        public static bool TrySplitUnitTypePrefix(string spec, out ScsiUnitType type, out string file, out string error)
        {
            type = ScsiUnitType.Hdd;
            file = spec;
            error = null;
            if (string.IsNullOrEmpty(spec))
            {
                error = "needs a file";
                return false;
            }

            int colon = spec.IndexOf(':');
            int slash = spec.IndexOfAny(new[] { '/', '\\' });
            // One letter before the colon is a drive letter, not a type.
            if (colon > 1 && (slash < 0 || colon < slash))
            {
                string prefix = spec.Substring(0, colon);
                ScsiUnitType parsed = ParseUnitType(prefix);
                if (parsed == ScsiUnitType.None)
                {
                    error = $"unknown type '{prefix}' (expected hdd, tape, cdrom or floppy)";
                    return false;
                }
                type = parsed;
                file = spec.Substring(colon + 1);
            }

            if (file.Length == 0)
            {
                error = $"needs a file (got '{spec}')";
                return false;
            }
            return true;
        }

        /// <summary>The type set for a unit (None until <see cref="SetUnitType"/> sets one).</summary>
        public ScsiUnitType GetUnitType(int unit)
        {
            if (unit < 0 || unit >= _unitType.Length) return ScsiUnitType.None;
            return _unitType[unit];
        }

        /// <summary>The streamer on a unit, or null when the unit is not a tape.</summary>
        public SCSITapeTandbergTDC3600 GetTape(int unit)
        {
            if (unit < 0 || unit >= SCSITapes.Length) return null;
            return SCSITapes[unit];
        }

        /// <summary>
        /// Set the target class of a SCSI id (nd100x scsi_set_unit_type). The disk and
        /// the streamer are implemented; the other types are refused loudly rather than
        /// silently mounting an image that nothing will ever answer for. A unit that
        /// already has a different type is refused: a second target would answer the
        /// same selection.
        /// </summary>
        /// <remarks>
        /// RetroCore gives every unit a Micropolis disk at power-on (nd100x starts with
        /// no target at all). That power-on disk counts as "not set", so making such a
        /// unit a tape takes the disk off the bus and puts the streamer there; a unit
        /// that was explicitly set to hdd cannot become a tape, and the other way round.
        /// </remarks>
        /// <param name="unit">SCSI id, 0 to the controller's unit count - 1.</param>
        /// <param name="type">Hdd or Tape.</param>
        /// <returns>true when the unit now has that type.</returns>
        public bool SetUnitType(int unit, ScsiUnitType type)
        {
            if (unit < 0 || unit >= _unitType.Length)
            {
                return false;
            }

            if (type != ScsiUnitType.Hdd && type != ScsiUnitType.Tape && type != ScsiUnitType.None)
            {
                Logger.Log($"SCSI: unit {unit} type '{UnitTypeName(type)}' is not implemented yet (only 'hdd' and 'tape')", Logger.LogLevel.Error);
                return false;
            }

            if (_unitType[unit] != ScsiUnitType.None && _unitType[unit] != type)
            {
                Logger.Log($"SCSI: unit {unit} is already attached as '{UnitTypeName(_unitType[unit])}'", Logger.LogLevel.Error);
                return false;
            }
            if (type == ScsiUnitType.None)
            {
                return true;
            }
            _unitType[unit] = type;

            if (type == ScsiUnitType.Tape && SCSITapes[unit] == null)
            {
                // Take the power-on disk off the bus first: two targets on one id would
                // both answer its selection.
                SCSIFullDevice hdd = SCSIDisks[unit];
                if (hdd != null)
                {
                    scsi_bus.RemoveDevice(hdd);
                    // (Old code: hdd.Dispose() here let go of the disc's own file object. The disc of
                    // this repository has no such object - its blocks come through the call-backs this
                    // card hands in - so there is nothing to let go of.)
                    SCSIDisks[unit] = null;
                }

                var tape = new SCSITapeTandbergTDC3600(scsi_bus, (byte)unit, _clockspeed);
                SCSITapes[unit] = tape;
                WireTapeCallbacks(tape, unit);
                Logger.Log($"SCSI: unit {unit} attached as tape (Tandberg TDC 3600)", Logger.LogLevel.Information);
            }

            return true;
        }

        /// <summary>
        /// Give a streamer this controller's StorageManager callbacks. The tape image
        /// needs DeviceInfoCallback as well as the block callbacks: it takes the tape
        /// length and the write protection from it (nd100x diskInfoFunc).
        /// </summary>
        void WireTapeCallbacks(SCSITapeTandbergTDC3600 tape, int unit)
        {
            tape.BlockReadCallback = BlockReadCallback;
            tape.BlockWriteCallback = BlockWriteCallback;
            tape.IsMountedCallback = IsMountedCallback;
            tape.DeviceInfoCallback = DeviceInfoCallback;
            tape.ControllerId = ControllerId;
            tape.DeviceUnit = unit;
        }
    }
}
