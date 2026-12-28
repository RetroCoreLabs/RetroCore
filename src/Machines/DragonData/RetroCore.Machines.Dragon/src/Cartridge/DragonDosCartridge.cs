//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;
using RetroCore.Abstractions.Text;
using RetroCore.Common;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Expansion;
using RetroCore.Machines.Base.Storage;
using RetroCore.Machines.Dragon.Floppy;

namespace RetroCore.Machines.Dragon.Cartridge
{
    /// <summary>
    /// Active-chip Dragon DOS cartridge — the reference <see cref="IExpansionCard"/> push-model implementation.
    /// </summary>
    /// <remarks>
    /// Installs:
    /// - DragonDOS ROM at $C000-$DFFF (8 KB) as a named bus overlay.
    /// - A <see cref="DragonDosFloppyController"/> at $FF40-$FF48 (WD2797 + 4 drives + hardware-control register).
    /// - Four <c>dragondos-floppy</c> storage slots so runners/UIs can mount .dsk/.vdk/.jvc images per drive.
    /// - FIRQ (from /DRQ) and NMI (from /INTRQ when the NMI-enable bit is set) routed to the CPU
    ///   via the <see cref="IExpansionHost"/>.
    ///
    /// The chip logic lives in <see cref="DragonDosFloppyController"/>; this class wraps it behind
    /// the expansion-card contract so it can be inserted/removed through the canonical
    /// storage slot to <see cref="IExpansionCard.Install"/> pipeline.
    /// </remarks>
    public sealed class DragonDosCartridge : IDescribedExpansionCard
    {
        /// <summary>
        /// Diagnostic name shown in logs / UI.
        /// </summary>
        public string Name { get; }

        private readonly byte[] _romData;
        private readonly DragonDosFloppyController _fdc;
        private IExpansionHost? _host;

        // Cached forwarding handlers so Uninstall can unsubscribe them precisely
        // (the lambdas captured the host's port; we must detach the exact same
        // delegate instances, not new ones).
        private DragonDosFirqHandler? _onFirq;
        private DragonDosNmiHandler? _onNmi;

        /// <summary>
        /// Base address of the DragonDOS cart ROM window — same as any Dragon cart slot.
        /// </summary>
        public const uint RomBaseAddress = 0xC000;

        /// <summary>
        /// End address of the DragonDOS cart ROM window.
        /// </summary>
        public const uint RomEndAddress = 0xDFFF;

        /// <summary>
        /// Base address of the WD2797 floppy controller + DragonDOS hardware-control register.
        /// </summary>
        public const uint ControllerBaseAddress = 0xFF40;

        /// <summary>
        /// Bytes the controller decodes from <see cref="ControllerBaseAddress"/>: the four WD2797
        /// registers plus the hardware-control latch at $FF48.
        /// </summary>
        public const int ControllerLength = 9;

        /// <summary>
        /// DragonDOS storage slot identifier.
        /// </summary>
        public const string FloppySlotId = "dragondos-floppy";

        /// <summary>
        /// True when <see cref="Install"/> has been called and the cart is currently active on a host.
        /// </summary>
        public bool IsInstalled => _host != null;

        /// <summary>
        /// The underlying WD2797 controller — useful for tests and host diagnostics.
        /// </summary>
        public DragonDosFloppyController FloppyController => _fdc;

        /// <summary>
        /// Last address the ROM overlay covers: the ROM's length from <see cref="RomBaseAddress"/>,
        /// cut at <see cref="RomEndAddress"/>.
        /// </summary>
        private uint RomEnd
        {
            get
            {
                uint romEnd = RomBaseAddress + (uint)_romData.Length - 1;
                return romEnd > RomEndAddress ? RomEndAddress : romEnd;
            }
        }

        /// <summary>
        /// Construct the DragonDOS cartridge.
        /// </summary>
        /// <remarks>
        /// <paramref name="romData"/> is typically the 8 KB DragonDOS 1.0 ROM (the machine's <c>dragondos</c> ROM slot),
        /// but any WD2797-compatible Dragon floppy ROM works. The mapped window starts at
        /// <see cref="RomBaseAddress"/> and covers the length of the supplied ROM.
        /// </remarks>
        /// <param name="romData">
        /// DragonDOS BIOS ROM bytes (expected 8 KB).
        /// </param>
        /// <param name="name">
        /// Diagnostic name.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="romData"/> is null.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// <paramref name="romData"/> is empty.
        /// </exception>
        public DragonDosCartridge(byte[] romData, string name = "DragonDOS")
        {
            if (romData == null) throw new ArgumentNullException(nameof(romData));
            if (romData.Length == 0) throw new ArgumentException("DragonDOS ROM must not be empty.", nameof(romData));

            _romData = romData;
            Name = name ?? "DragonDOS";
            _fdc = new DragonDosFloppyController(ControllerBaseAddress, length: ControllerLength, name: "DragonDOS-FDC");
        }

        /// <inheritdoc/>
        public void Install(IExpansionHost host)
        {
            if (host == null) throw new ArgumentNullException(nameof(host));
            if (_host != null) throw new InvalidOperationException($"Cartridge '{Name}' is already installed.");

            _host = host;

            // ROM overlay — DragonDOS boot code at $C000-$DFFF.
            uint romEnd = RomEnd;
            host.Bus.InstallOverlay(RomBaseAddress, romEnd, _romData, readOnly: true, "CartROM", enabled: true);

            // Memory-mapped WD2797 + control register.
            host.Bus.AttachMemoryDevice(_fdc);

            // Interrupt routing through the machine's cartridge connector port —
            // the cart only reports line transitions; the machine decides what
            // each line does. On Dragon: /DRQ → FIRQ pin (→ PIA1 CB1 → CPU FIRQ),
            // /INTRQ → /NMI pin (→ CPU NMI). See IExpansionPort.
            _onFirq = asserted => host.Port.SetFirq(asserted);
            _onNmi = asserted => host.Port.SetNmi(asserted);
            _fdc.OnFirq += _onFirq;
            _fdc.OnNmi += _onNmi;

            // Register each WD2797 drive as its own single-unit block controller
            // (dragondos-floppy0..N). AddController wires each drive's StorageManager
            // callbacks; the machine mounts media and the chip pulls sectors.
            for (byte d = 0; d < DragonDosFloppyController.MaxDrives; d++)
            {
                Chips.WesternDigital.Floppy.FD179X.WD17XXFDC? drive = _fdc.GetDrive(d);
                if (drive != null) host.AddController(DriveControllerId(d), drive);
            }

            Logger.Log($"[Cartridge] Installed DragonDOS — ROM $C000-${romEnd:X4} ({_romData.Length} bytes), controller $FF40-$FF48, {DragonDosFloppyController.MaxDrives} drive slots", Logger.LogLevel.Machine);
        }

        /// <inheritdoc/>
        public void Describe(List<CartridgeDetail> details)
        {
            details.Add(new CartridgeDetail("Kind", "DragonDOS disk controller"));
            details.Add(new CartridgeDetail("ROM size", ByteSizeFormatter.Format(_romData.Length)));
            details.Add(new CartridgeDetail("ROM at", CartridgeInspection.AddressRange(RomBaseAddress, RomEnd)));
            details.Add(new CartridgeDetail("WD2797 at", CartridgeInspection.AddressRange(
                ControllerBaseAddress, ControllerBaseAddress + ControllerLength - 1)));
            details.Add(new CartridgeDetail("Drives", DragonDosFloppyController.MaxDrives.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        /// <inheritdoc/>
        public void Uninstall()
        {
            if (_host == null) return;

            // Release every interrupt line this cart drives BEFORE detaching, so a
            // latched /NMI or held FIRQ edge can't outlive the removed cartridge
            // and hang the CPU. Then unsubscribe the forwarding handlers so the
            // FDC (which stays attached for the bus lifetime — see below) can no
            // longer push interrupts into a machine that no longer has the cart.
            _host.Port.ReleaseAll();
            if (_onFirq != null) _fdc.OnFirq -= _onFirq;
            if (_onNmi != null) _fdc.OnNmi -= _onNmi;
            _onFirq = null;
            _onNmi = null;

            // Disable the ROM overlay, unregister the floppy slot, and detach
            // the FDC from the bus. SystemBus doesn't currently expose a
            // symmetric DetachMemoryDevice — Uninstall will leave the FDC
            // registered for the lifetime of the bus, which is acceptable
            // for v1 non-hot-swap machines (Dragon carts require reset to
            // swap, per CartridgeSupport.RequiresReset = true).
            _host.Bus.SetOverlayEnabled("CartROM", false);
            // The disks come out with the cartridge: a file left open could not be used elsewhere.
            for (byte drive = 0; drive < DragonDosFloppyController.MaxDrives; drive++) UnmountDisk(drive);
            // The drives stay registered on the machine for the bus lifetime
            // (v1 non-hot-swap, RequiresReset = true), mirroring the FDC which
            // also remains attached — no symmetric controller-removal needed.
            Logger.Log($"[Cartridge] Uninstalled DragonDOS", Logger.LogLevel.Machine);
            _host = null;
        }

        /// <summary>
        /// Insert a floppy image into the given drive.
        /// </summary>
        /// <remarks>
        /// Called by the storage slot's mount handler but also usable directly by tests.
        /// The WD17XX auto-identifies the image format.
        /// </remarks>
        /// <param name="drive">
        /// Drive number 0..3.
        /// </param>
        /// <param name="imageName">
        /// Filename / diagnostic name for the image.
        /// </param>
        /// <param name="imageBytes">
        /// Raw image data (.dsk / .vdk / .jvc).
        /// </param>
        /// <param name="writeProtected">
        /// When <c>true</c>, writes from the guest are rejected.
        /// </param>
        /// <returns>
        /// <c>true</c> if the image was successfully inserted.
        /// </returns>
        public bool MountDisk(byte drive, string imageName, byte[] imageBytes, bool writeProtected)
        {
            if (_host?.StorageManager == null) return false;
            Chips.WesternDigital.Floppy.FD179X.WD17XXFDC? fdc = _fdc.GetDrive(drive);
            if (fdc == null) return false;
            // Mount the image into the backing store, then let the FDC read its
            // geometry + sectors via the wired block callbacks.
            string id = DriveControllerId(drive);
            return _host.StorageManager.MountFromData(id, 0, imageName, imageBytes, writeProtected)
                && DriveFile.Insert(_host.StorageManager, id, 0, writeProtected, fdc.InsertMountedFloppy, fdc.RemoveFloppy);
        }

        /// <summary>
        /// Inserts a floppy image file; each sector the guest writes goes into the file at once.
        /// </summary>
        /// <param name="drive">
        /// Drive number 0..3.
        /// </param>
        /// <param name="path">
        /// The file (.dsk / .vdk / .jvc).
        /// </param>
        /// <param name="writeProtected">
        /// Whether the disk is write-protected; it also is when the file is marked read-only.
        /// </param>
        /// <returns>
        /// <c>true</c> when the disk is in.
        /// </returns>
        public bool MountDiskFile(byte drive, string path, bool writeProtected)
        {
            if (_host?.StorageManager == null || _fdc.GetDrive(drive) is not Chips.WesternDigital.Floppy.FD179X.WD17XXFDC fdc) return false;
            return DriveFile.Mount(_host.StorageManager, DriveControllerId(drive), 0, path, writeProtected, fdc.InsertMountedFloppy, fdc.RemoveFloppy);
        }

        /// <summary>Controller id for DragonDOS drive <paramref name="drive"/> (e.g. <c>dragondos-floppy0</c>).</summary>
        internal static string DriveControllerId(byte drive)
            => FloppySlotId + drive.ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>
        /// Remove the floppy from a given drive.
        /// </summary>
        /// <param name="drive">
        /// Drive number 0..3.
        /// </param>
        /// <returns>
        /// <c>true</c> if the drive existed; <c>false</c> if out of range.
        /// </returns>
        public bool UnmountDisk(byte drive)
        {
            Chips.WesternDigital.Floppy.FD179X.WD17XXFDC? fdc = _fdc.GetDrive(drive);
            if (fdc == null) return false;
            if (_host?.StorageManager != null) DriveFile.Eject(_host.StorageManager, DriveControllerId(drive), 0, fdc.RemoveFloppy);
            fdc.Reset();
            return true;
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
