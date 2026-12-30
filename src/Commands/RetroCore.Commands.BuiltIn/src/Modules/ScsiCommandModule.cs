//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;

using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Hosting.Abstractions;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// <c>machine.scsi.*</c> commands: the ready-made SCSI drives, and what a SCSI drive of the attached
    /// machine says about itself.
    /// </summary>
    /// <remarks>
    /// Works on every machine whose storage slot has an <see cref="ISCSIHostAdapter"/> behind it. A drive
    /// is put on the bus with <c>machine.mount --type --model</c> and taken off with
    /// <c>machine.unmount</c>.
    /// </remarks>
    [CommandModule(Name = "scsi", Category = CommandCategories.Media, Description = "SCSI drives: the ready-made models, and the maker, name, size and other settings of a drive.")]
    public sealed class ScsiCommandModule
    {
        // The device's kind is decided when it is put on the bus; another word for it would not change
        // the device that answers.
        private const string TypeKey = "DeviceType";

        private readonly IMachineSession? _session;

        /// <summary>
        /// Builds the module with no session; the commands for a machine then say none is attached. Used
        /// by the reflection discoverer.
        /// </summary>
        public ScsiCommandModule()
        {
            _session = null;
        }

        /// <summary>
        /// Builds the module on the shared machine session.
        /// </summary>
        /// <param name="session">
        /// The session whose current machine is the attached one.
        /// </param>
        public ScsiCommandModule(IMachineSession session)
        {
            _session = session;
        }

        /// <summary>
        /// Lists the ready-made SCSI drives.
        /// </summary>
        /// <param name="type">
        /// Only drives of this kind: disk, tape, cdrom or optical. Empty for all.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("machine.scsi.models", Category = CommandCategories.Media,
            Description = "List the ready-made SCSI drives by name (for machine.mount --model): kind, maker, product and size.",
            DetailedHelp =
                "machine.scsi.models         every ready-made drive\n" +
                "machine.scsi.models tape    one kind: disk, tape, cdrom or optical\n" +
                "\n" +
                "The id goes into machine.mount: machine.mount scsi 0 disk.img --type disk --model Sun3Disk\n" +
                "machine.slots lists the ids the attached machine takes.")]
        public void Models(
            [Arg(Name = "type", Description = "disk, tape, cdrom or optical (all when left out).", Required = false)] string? type,
            ICommandContext ctx)
        {
            SCSIDeviceType wanted = SCSIDeviceType.HardDisk;
            bool all = string.IsNullOrWhiteSpace(type);
            if (!all && !TryParseKind(type!.Trim(), out wanted))
            {
                ctx.Output.WriteError("There is no SCSI drive kind '" + type + "'. Use disk, tape, cdrom or optical.");
                return;
            }

            TableModel table = new TableModel("Id", "Kind", "Maker", "Product", "Cylinders", "Heads", "Sectors", "Sector size", "Size");
            string[] names = SCSIDevicePresets.GetPresetNames();
            for (int i = 0; i < names.Length; i++)
            {
                SCSIDeviceConfig config = SCSIDevicePresets.GetPreset(names[i])!;
                if (!all && config.DeviceType != wanted) continue;
                AddDrive(table, names[i], config);
            }
            ctx.Output.WriteTable(table);
        }

        /// <summary>
        /// Shows or changes what a SCSI drive of the attached machine says about itself.
        /// </summary>
        /// <param name="slot">
        /// The storage slot, as machine.slots names it. Empty lists every SCSI drive.
        /// </param>
        /// <param name="unit">
        /// The drive's SCSI address. Empty lists every drive of the slot.
        /// </param>
        /// <param name="settings">
        /// KEY=VALUE pairs to change, or empty to show the settings.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("machine.scsi.setup", Category = CommandCategories.Media,
            Description = "Show or change what a SCSI drive says about itself: maker, product, cylinders, heads, sectors and more. An .ini line.",
            DetailedHelp =
                "machine.scsi.setup                      every SCSI drive of the machine\n" +
                "machine.scsi.setup SLOT                 the drives of one slot (machine.slots names the slots)\n" +
                "machine.scsi.setup SLOT UNIT            all settings of one drive\n" +
                "machine.scsi.setup SLOT UNIT KEY=VALUE  change settings, as many as you like\n" +
                "\n" +
                "Example (also an .ini startup script line, after the line that mounts the drive):\n" +
                "  machine.scsi.setup scsi 0 Vendor=MICROP Product=1375 Cylinders=1018\n" +
                "\n" +
                "A value runs to the next KEY=, so it may have spaces in it. When one setting is wrong none is\n" +
                "changed. The settings stay until another drive takes the address; a guest system that has already\n" +
                "asked the drive who it is may have to be restarted.\n" +
                "The kind of drive (disk, tape, CD-ROM) is chosen with machine.mount --type.",
            RequiresMachineThread = true)]
        public void Setup(
            [Arg(Name = "slot", Description = "Storage slot (machine.slots lists them).", Required = false)] string? slot,
            [Arg(Name = "unit", Description = "The drive's SCSI address.", Required = false)] string? unit,
            [Arg(Name = "settings", Description = "KEY=VALUE pairs; machine.scsi.setup SLOT UNIT shows the keys.", Required = false, Rest = true)] string? settings,
            ICommandContext ctx)
        {
            if (_session == null || !_session.IsAttached)
            {
                ctx.Output.WriteError("No machine attached.");
                return;
            }

            IStorageMountable? machine = _session.Current as IStorageMountable;
            if (string.IsNullOrEmpty(unit))
            {
                ListDrives(machine, slot, ctx);
                return;
            }

            if (machine == null || machine.GetController(slot!) is not ISCSIHostAdapter adapter)
            {
                ctx.Output.WriteError(NoAdapter(slot));
                return;
            }

            if (!int.TryParse(unit, NumberStyles.None, CultureInfo.InvariantCulture, out int address) || address >= adapter.MaxSCSIDevices)
            {
                ctx.Output.WriteError("'" + unit + "' is not a SCSI address of slot '" + slot + "' (0 to " + (adapter.MaxSCSIDevices - 1) + ").");
                return;
            }

            SCSIFullDevice? device = adapter.GetSCSIDevice(address);
            if (device == null)
            {
                ctx.Output.WriteError("Nothing is on address " + address + " of slot '" + slot + "'. Put a drive there with machine.mount.");
                return;
            }

            if (device is not ISCSIConfigurable drive)
            {
                ctx.Output.WriteError("The drive on address " + address + " of slot '" + slot + "' has no settings to change.");
                return;
            }

            if (!string.IsNullOrWhiteSpace(settings))
            {
                string? problem = Change(drive, settings);
                if (problem != null)
                {
                    ctx.Output.WriteError(problem + " Nothing was changed.");
                    return;
                }
            }

            TableModel table = new TableModel("Setting", "Value");
            string[] keys = drive.GetConfigKeys();
            for (int i = 0; i < keys.Length; i++) table.AddRow(keys[i], drive.GetConfigValue(keys[i]));
            ctx.Output.WriteTable(table);
        }

        private static void ListDrives(IStorageMountable? machine, string? slot, ICommandContext ctx)
        {
            TableModel table = new TableModel("Slot", "Unit", "Kind", "Maker", "Product", "Cylinders", "Heads", "Sectors", "Sector size", "Size");
            bool anyAdapter = false;
            IReadOnlyList<StorageSlotDescriptor> slots = machine == null ? Array.Empty<StorageSlotDescriptor>() : machine.GetStorageSlots();
            for (int s = 0; s < slots.Count; s++)
            {
                string id = slots[s].SlotId;
                if (!string.IsNullOrEmpty(slot) && !string.Equals(slot, id, StringComparison.OrdinalIgnoreCase)) continue;
                if (machine!.GetController(id) is not ISCSIHostAdapter adapter) continue;
                anyAdapter = true;
                for (int u = 0; u < adapter.MaxSCSIDevices; u++)
                {
                    if (adapter.GetSCSIDevice(u) is not ISCSIConfigurable drive) continue;
                    SCSIDeviceConfig c = drive.Config;
                    table.AddRow(id, u.ToString(CultureInfo.InvariantCulture), Kind(c.DeviceType), c.Vendor.TrimEnd(), c.Product.TrimEnd(),
                        Number(c, c.Cylinders), Number(c, c.Heads), Number(c, c.SectorsPerTrack),
                        c.SectorBytes.ToString(CultureInfo.InvariantCulture), Size(c));
                }
            }

            if (!anyAdapter)
            {
                ctx.Output.WriteError(NoAdapter(slot));
                return;
            }

            if (table.RowCount == 0)
            {
                ctx.Output.WriteLine("No SCSI drive is on the bus. Put one there with machine.mount.");
                return;
            }
            ctx.Output.WriteTable(table);
        }

        private static string NoAdapter(string? slot)
        {
            return string.IsNullOrEmpty(slot)
                ? "This machine has no SCSI slot whose drives can be set up."
                : "Slot '" + slot + "' is not a SCSI slot whose drives can be set up (machine.slots lists the slots).";
        }

        // Tries every pair on a copy first, so that a wrong one leaves the drive as it was.
        private static string? Change(ISCSIConfigurable drive, string settings)
        {
            List<string> keys = new List<string>();
            List<string> values = new List<string>();
            string? problem = Split(settings, drive.GetConfigKeys(), keys, values);
            if (problem != null) return problem;

            SCSIDeviceConfig trial = drive.Config.Clone();
            for (int i = 0; i < keys.Count; i++)
            {
                if (!trial.SetValue(keys[i], values[i]))
                {
                    return "'" + values[i] + "' is not a value for " + keys[i] + " (now " + drive.GetConfigValue(keys[i]) + ").";
                }
            }

            for (int i = 0; i < keys.Count; i++) drive.SetConfigValue(keys[i], values[i]);
            return null;
        }

        // Splits "Vendor=MICROP Product=1375 ND Heads=8". A word with '=' in it starts a new pair; other
        // words belong to the value before them.
        private static string? Split(string settings, string[] known, List<string> keys, List<string> values)
        {
            string[] words = settings.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (int w = 0; w < words.Length; w++)
            {
                int equals = words[w].IndexOf('=');
                if (equals <= 0)
                {
                    if (keys.Count == 0) return "'" + words[w] + "' is not KEY=VALUE.";
                    string before = values[^1];
                    values[^1] = before.Length == 0 ? words[w] : before + " " + words[w];
                    continue;
                }

                string name = words[w].Substring(0, equals);
                string? key = null;
                for (int k = 0; k < known.Length; k++)
                {
                    if (string.Equals(known[k], name, StringComparison.OrdinalIgnoreCase)) key = known[k];
                }
                if (key == null) return "There is no setting '" + name + "'. The settings are: " + string.Join(", ", known) + ".";
                if (key == TypeKey) return "The kind of drive is chosen with machine.mount --type.";
                keys.Add(key);
                values.Add(words[w].Substring(equals + 1));
            }
            return null;
        }

        private static void AddDrive(TableModel table, string id, SCSIDeviceConfig c)
        {
            table.AddRow(id, Kind(c.DeviceType), c.Vendor.TrimEnd(), c.Product.TrimEnd(),
                Number(c, c.Cylinders), Number(c, c.Heads), Number(c, c.SectorsPerTrack),
                c.SectorBytes.ToString(CultureInfo.InvariantCulture), Size(c));
        }

        // A tape and a CD-ROM have no cylinders, heads and sectors per track.
        private static bool HasGeometry(SCSIDeviceConfig c)
        {
            return c.DeviceType != SCSIDeviceType.Tape && c.DeviceType != SCSIDeviceType.CDROM;
        }

        private static string Number(SCSIDeviceConfig c, int value)
        {
            return HasGeometry(c) ? value.ToString(CultureInfo.InvariantCulture) : string.Empty;
        }

        private static string Size(SCSIDeviceConfig c)
        {
            return HasGeometry(c)
                ? (c.DiskSizeInBytes / 1_000_000.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB"
                : string.Empty;
        }

        private static string Kind(SCSIDeviceType type)
        {
            switch (type)
            {
                case SCSIDeviceType.HardDisk: return "disk";
                case SCSIDeviceType.Tape: return "tape";
                case SCSIDeviceType.CDROM: return "cdrom";
                case SCSIDeviceType.OpticalDisk: return "optical";
                default: return type.ToString();
            }
        }

        private static bool TryParseKind(string text, out SCSIDeviceType type)
        {
            SCSIDeviceType[] all = Enum.GetValues<SCSIDeviceType>();
            for (int i = 0; i < all.Length; i++)
            {
                type = all[i];
                if (string.Equals(Kind(type), text, StringComparison.OrdinalIgnoreCase)) return true;
            }
            type = SCSIDeviceType.HardDisk;
            return false;
        }
    }
}
