//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Expansion;
using RetroCore.Machines.Base.Storage;
using RetroCore.Machines.Dragon.Floppy;
using RetroCore.Machines.Dragon.Rom;

namespace RetroCore.Machines.Dragon.Cartridge
{
    /// <summary>
    /// Called when a cartridge leaves the port, before it is uninstalled.
    /// </summary>
    /// <param name="card">
    /// The cartridge that is leaving.
    /// </param>
    public delegate void CartridgeRemovedHandler(IExpansionCard card);

    /// <summary>
    /// The Dragon cartridge (expansion) port, shared by the Dragon 32 and the Dragon 64.
    /// </summary>
    /// <remarks>
    /// Both machines have the same 40-way cartridge port: the SAM decodes $C000-$FEFF to the port's
    /// cartridge select (CTS) and $FF40-$FF5F to its P2 select, the port's CART line goes to PIA1 CB1
    /// and its NMI line to the CPU. So the same DragonDOS controller cartridge, with its ROM at
    /// $C000-$DFFF and its WD2797 plus drive latch at $FF40-$FF48, plugs into either machine, and so
    /// does any plain ROM cartridge. This class holds what plugs into that port: it installs and ejects
    /// cartridges, inserts DragonDOS when a floppy is mounted, registers the WD2797 with the machine's
    /// device scheduler so its timed command completion runs, and registers the <c>cart</c> and
    /// <c>disk</c> storage slots.
    ///
    /// The machine keeps the parts that differ between the models: how the CART and NMI lines reach
    /// the CPU (given to the <see cref="IExpansionHost"/>), and the cold reset after a cartridge change.
    ///
    /// Sources: the MC6883 SAM data sheet (select S=3 for $C000-$FEFF, S=6 for $FF40-$FF5F, the same
    /// decode on both models); the DragonDOS 1.0 disassembly and the World of Dragon memory map cited on
    /// <see cref="DragonDosFloppyController"/> (WD2797 at $FF40-$FF43, control latch at $FF48 with drive
    /// select, motor, density, precompensation and NMI enable; INTRQ to NMI through the enable bit, DRQ
    /// to the CART line).
    /// </remarks>
    public sealed class DragonCartridgePort
    {
        private readonly MachineBase _machine;
        private readonly IExpansionHost _host;
        private IExpansionCard? _installedCard;

        // Whether the inserted cartridge is the built-in choice (DragonDOS, made from the dragondos
        // ROM slot) rather than loaded from a cartridge file, so ICartridgeMachine.CurrentCartridge
        // can report the source to the host UI.
        private bool _isBuiltIn;

        /// <summary>
        /// The built-in cartridges both Dragon models offer: DragonDOS, which brings the WD2797 and the drives.
        /// </summary>
        public static readonly CartridgeDescriptor[] BuiltInCatalogue =
        {
            new CartridgeDescriptor("dragondos", "DragonDOS 1.0",
                "DragonDOS disk operating system — required to use the floppy drives."),
        };

        /// <summary>
        /// The file extensions the cartridge slot accepts.
        /// </summary>
        public static readonly string[] CartridgeExtensions = { ".rom", ".ccc", ".cco" };

        /// <summary>
        /// Creates the port for one machine.
        /// </summary>
        /// <param name="machine">
        /// The machine the port belongs to. Its device scheduler clocks the DragonDOS controller.
        /// </param>
        /// <param name="host">
        /// The expansion host that carries the port's bus, interrupt lines and storage to a cartridge.
        /// </param>
        public DragonCartridgePort(MachineBase machine, IExpansionHost host)
        {
            _machine = machine;
            _host = host;
        }

        /// <summary>
        /// The cartridge in the port, or <c>null</c> when the port is empty.
        /// </summary>
        public IExpansionCard? InstalledCard => _installedCard;

        /// <summary>
        /// Called when any cartridge leaves the port (eject, or replaced by another), before it is uninstalled, so the
        /// machine can undo what it wired for that cartridge (the Dragon 64 takes the MOOH's 65SPI off the scheduler
        /// and puts its NX32 RAM window back on the bus).
        /// </summary>
        public CartridgeRemovedHandler? CardRemoved { get; set; }

        /// <summary>
        /// Puts a cartridge the machine built itself into the port, replacing the cartridge in it.
        /// </summary>
        /// <remarks>
        /// For cartridges that are not made from a ROM image by the factory, such as the Dragon 64's MOOH, which
        /// needs its own clock and a command-line option to be fitted.
        /// </remarks>
        /// <param name="card">
        /// The cartridge.
        /// </param>
        /// <param name="isBuiltIn">
        /// Whether it is a bundled built-in rather than built from a user file.
        /// </param>
        public void InstallCard(IExpansionCard card, bool isBuiltIn)
        {
            Eject();
            card.Install(_host);
            _installedCard = card;
            _isBuiltIn = isBuiltIn;
        }

        /// <summary>
        /// The cartridge in the port as the host UI reports it, or <c>null</c> when the port is empty.
        /// </summary>
        public CartridgeInfo? CurrentCartridge => CartridgeInfo.FromCard(_installedCard, _isBuiltIn);

        /// <summary>
        /// Registers the <c>cart</c> slot and the <c>disk</c> slot (one unit per DragonDOS drive) on the machine.
        /// </summary>
        /// <remarks>
        /// Mounting a disk inserts the DragonDOS cartridge when it is not already in the port, because
        /// the controller is on that cartridge: on a real Dragon you plug in DragonDOS to use floppies.
        /// </remarks>
        public void RegisterSlots()
        {
            _machine.Storage.RegisterSlot(
                new StorageSlotDescriptor("cart", MachineMediaType.Cartridges, 1,
                    "Dragon cartridge slot", CartridgeExtensions),
                mountHandler: (_, stream, name, _) =>
                {
                    byte[] bytes = ReadAllBytes(stream);
                    return Install(bytes, name, isBuiltIn: false);
                },
                unmountHandler: _ =>
                {
                    Eject();
                    return true;
                });

            _machine.Storage.RegisterSlot(
                new StorageSlotDescriptor("disk", MachineMediaType.Disks,
                    DragonDosFloppyController.MaxDrives,
                    "DragonDOS floppy drive", new[] { ".dsk", ".vdk", ".jvc" }),
                mountHandler: (unit, stream, name, readOnly) =>
                {
                    byte[] bytes = ReadAllBytes(stream);
                    if (bytes.Length == 0) return false;
                    return MountDisk((byte)unit, name ?? "disk", bytes, readOnly);
                },
                mountFileHandler: (unit, path, readOnly) => EnsureDragonDos() is DragonDosCartridge dos && dos.MountDiskFile((byte)unit, path, readOnly),
                unmountHandler: unit =>
                {
                    (_installedCard as DragonDosCartridge)?.UnmountDisk((byte)unit);
                    return true;
                },
                isMountedHandler: unit => _machine.StorageManager.IsMounted(DragonDosCartridge.DriveControllerId((byte)unit), 0));
            _machine.Storage.SetMountNote("disk", unit => DriveFile.WriteProtectNote(_machine.StorageManager, DragonDosCartridge.DriveControllerId((byte)unit), 0));
        }

        /// <summary>
        /// Installs a cartridge from its image bytes, replacing the cartridge in the port.
        /// </summary>
        /// <remarks>
        /// The factory picks a <see cref="DragonDosCartridge"/> or a plain ROM cartridge from the
        /// content and name. A DragonDOS cartridge brings the WD2797, so its controller is registered
        /// with the scheduler.
        /// </remarks>
        /// <param name="bytes">
        /// The cartridge image.
        /// </param>
        /// <param name="name">
        /// The image name (the factory uses it to know DragonDOS), or <c>null</c>.
        /// </param>
        /// <param name="isBuiltIn">
        /// Whether the bytes come from a bundled built-in rather than a user file.
        /// </param>
        /// <returns>
        /// <c>true</c> when a cartridge was installed; <c>false</c> for empty bytes.
        /// </returns>
        public bool Install(byte[] bytes, string? name, bool isBuiltIn)
        {
            if (bytes == null || bytes.Length == 0) return false;
            Eject();
            _installedCard = DragonCartridgeFactory.Identify(bytes, name ?? string.Empty);
            _installedCard.Install(_host);
            _isBuiltIn = isBuiltIn;
            if (_installedCard is DragonDosCartridge dos) ScheduleFloppyController(dos);
            return true;
        }

        /// <summary>
        /// Removes the cartridge from the port and takes its controller off the scheduler, if it has one.
        /// </summary>
        public void Eject()
        {
            if (_installedCard is DragonDosCartridge dos && _machine.DeviceScheduler != null)
                _machine.DeviceScheduler.UnregisterDevice(dos.FloppyController);
            if (_installedCard != null) CardRemoved?.Invoke(_installedCard);
            _installedCard?.Uninstall();
            _installedCard = null;
            _isBuiltIn = false;
        }

        /// <summary>
        /// Makes sure the DragonDOS cartridge is in the port, inserting one made from the
        /// <c>dragondos</c> ROM slot when it is not.
        /// </summary>
        /// <remarks>
        /// Keeps a DragonDOS cartridge that is already in; replaces any other cartridge.
        ///
        /// The cartridge's ROM is the file of the machine's <c>dragondos</c> ROM slot, looked up
        /// each time it is needed (<see cref="DragonRomLookup.ResolveDragonDos"/>), so a file put in
        /// the ROMs folder while the machine is up is found. No DragonDOS bytes are in the code.
        /// With no good file no cartridge is made, the cartridge in the port stays as it is, and
        /// the lookup's message (the file names wanted and the folders searched) is written to
        /// the log as an error.
        /// </remarks>
        /// <returns>
        /// The DragonDOS cartridge in the port, or <c>null</c> when the DragonDOS ROM file is missing.
        /// </returns>
        public DragonDosCartridge? EnsureDragonDos()
        {
            if (_installedCard is DragonDosCartridge existing) return existing;
            RomSlotResult rom = DragonRomLookup.ResolveDragonDos(_machine is Dragon64Machine ? typeof(Dragon64Machine) : typeof(Dragon32Machine));
            if (!rom.IsSatisfied)
            {
                RetroCore.Common.Logger.Log("[" + _machine.GetType().Name + "] DragonDOS ROM missing: the DragonDOS cartridge cannot be put in. "
                    + rom.Message, RetroCore.Common.Logger.LogLevel.Error);
                return null;
            }
            Eject();
            DragonDosCartridge dos = new DragonDosCartridge(rom.Data);
            dos.Install(_host);
            _installedCard = dos;
            _isBuiltIn = true;
            ScheduleFloppyController(dos);
            return dos;
        }

        /// <summary>
        /// Inserts the built-in cartridge with this id.
        /// </summary>
        /// <param name="id">
        /// The built-in id; only <c>dragondos</c> exists.
        /// </param>
        /// <returns>
        /// <c>true</c> when the id names a built-in and it was inserted; <c>false</c> for an unknown
        /// id, and for <c>dragondos</c> when the DragonDOS ROM file is missing.
        /// </returns>
        public bool InsertBuiltIn(string id)
        {
            if (!string.Equals(id, "dragondos", System.StringComparison.OrdinalIgnoreCase)) return false;
            return EnsureDragonDos() != null;
        }

        /// <summary>
        /// Puts a floppy image in a DragonDOS drive, inserting the DragonDOS cartridge first if needed.
        /// </summary>
        /// <param name="drive">
        /// Drive number 0..3.
        /// </param>
        /// <param name="name">
        /// The image name.
        /// </param>
        /// <param name="bytes">
        /// The image (.dsk, .vdk or .jvc); the WD2797 works out the geometry.
        /// </param>
        /// <param name="writeProtected">
        /// When <c>true</c>, writes from the guest are refused.
        /// </param>
        /// <returns>
        /// <c>true</c> when the image was inserted and recognised; <c>false</c> when it was not, or
        /// when there is no DragonDOS cartridge to put it in because the DragonDOS ROM file is missing.
        /// </returns>
        public bool MountDisk(byte drive, string name, byte[] bytes, bool writeProtected)
        {
            DragonDosCartridge? dos = EnsureDragonDos();
            if (dos == null) return false;
            return dos.MountDisk(drive, name, bytes, writeProtected);
        }

        /// <summary>
        /// Registers the DragonDOS WD2797 with the machine's device scheduler, once per CPU cycle, so
        /// its timed INTRQ completion runs. Safe to call again for the same cartridge.
        /// </summary>
        /// <param name="dos">
        /// The installed DragonDOS cartridge whose controller is clocked.
        /// </param>
        private void ScheduleFloppyController(DragonDosCartridge dos)
        {
            if (_machine.DeviceScheduler == null) return;
            // Drop an old registration first so installing the same cartridge again does not clock
            // the controller twice.
            _machine.DeviceScheduler.UnregisterDevice(dos.FloppyController);
            _machine.RegisterDeviceByFrequency(dos.FloppyController, _machine.CpuClockHz, "DragonDOS-FDC");
        }

        private static byte[] ReadAllBytes(System.IO.Stream stream)
        {
            if (stream is System.IO.MemoryStream ms)
                return ms.ToArray();
            using System.IO.MemoryStream copy = new System.IO.MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }
    }
}
