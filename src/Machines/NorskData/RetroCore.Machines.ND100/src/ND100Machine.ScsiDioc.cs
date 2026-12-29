//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: ND100Machine.ScsiDioc.cs  (partial class - PURELY ADDITIVE)
// PURPOSE: Machine-level wiring that couples a DOMINO SCSI DIOC station onto the
//          octobus of a running ND-100 machine, backed by a mountable disk image
//          through the machine's MachineStorageManager. Mirrors the ND-5000 CPU
//          coupling in ND100Machine.ND5000.cs, but for a block-I/O controller.
//
// DESIGN NOTES:
//  * OPT-IN, like AttachNd5000Cpu: creating the ND5000 octobus card does NOT add
//    a DIOC; the caller attaches one explicitly so the bare-card TPE tests stay
//    unaffected.
//  * ONE shared 5MPM window: the DIOC reads/writes BDIO records and DMA buffers
//    in the SAME RAM the ND-100 sees (Port A). The card owns the RAM; the station
//    aliases it (AttachSharedMemory).
//  * The disk side reuses the existing MachineStorageManager block contract - the
//    SAME ReadBlock/WriteBlock the Hawk/Winchester/SCSI ND-100 controllers use -
//    passed to BdioEngine as its BlockRead/BlockWrite delegates. No new storage
//    abstraction.
//
// KNOWN-OPEN (recorded, not solved here): whether SINTRAN's octobus SENDS reach a
// DIOC station while the card is in its default (no-ND-5000-CPU) routing mode is
// part of the live-trace tail (SCSI plan S2/S4). This method wires the station,
// the MPM alias, and the backing engine; the live end-to-end path is validated on
// the real machine.
// ============================================================================

using System;
using System.Collections.Generic;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;            // RAM
using RetroCore.Buses.NDBus;      // NDBusOctobus, OctobusScsiDiocStation
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;                  // Logger

namespace RetroCore.Machines.ND100
{
    public partial class ND100Machine
    {
        /// <summary>
        /// Default MachineStorageManager controller id for the DOMINO SCSI DIOC.
        /// </summary>
        public const string ScsiDiocControllerId = "SCSI-DIOC";

        // Attached SCSI DIOC stations, keyed by octobus station number.
        private readonly Dictionary<byte, ScsiDiocAttachment> _scsiDiocs = new Dictionary<byte, ScsiDiocAttachment>();

        /// <summary>
        /// Read-only view of the SCSI DIOC stations currently attached to the octobus.
        /// </summary>
        public IReadOnlyDictionary<byte, ScsiDiocAttachment> ScsiDiocs => _scsiDiocs;

        /// <summary>
        /// Couple a DOMINO SCSI DIOC station onto the given octobus card, sharing
        /// the card's 5MPM window and backed by the machine's storage manager.
        /// </summary>
        /// <param name="octobus">
        /// The octobus card (from CreateAndRegisterDevice("ND5000", ...)).
        /// </param>
        /// <param name="stationNumber">
        /// Octobus station (10-13 octal = 8-11 decimal); default 13B (11 decimal).
        /// </param>
        /// <param name="unit">
        /// Storage-manager device unit backing this DIOC.
        /// </param>
        /// <param name="controllerId">
        /// Storage-manager controller id for this DIOC's disk image.
        /// </param>
        /// <param name="mpmStart">
        /// 5MPM window physical start (ND-100 byte address).
        /// </param>
        /// <param name="mpmSize">
        /// 5MPM window size in bytes.
        /// </param>
        /// <returns>
        /// The attachment handle, also stored in <see cref="ScsiDiocs"/>.
        /// </returns>
        public ScsiDiocAttachment AttachScsiDioc(
            NDBusOctobus octobus,
            byte stationNumber = OctobusScsiDiocStation.DefaultStationNumber,
            int unit = 0,
            string controllerId = ScsiDiocControllerId,
            uint mpmStart = ND5000_DEFAULT_MPM_START,
            uint mpmSize = ND5000_DEFAULT_MPM_SIZE)
        {
            if (octobus == null)
                throw new ArgumentNullException(nameof(octobus));
            if (_scsiDiocs.ContainsKey(stationNumber))
                throw new InvalidOperationException($"A SCSI DIOC is already attached on octobus station {stationNumber}.");

            // 1. Ensure the octobus card owns the shared 5MPM RAM (created once,
            //    shared with any ND-5000 CPUs already attached).
            if (octobus.DeviceRAM == null)
                octobus.InitializeSharedMemory(mpmStart, mpmSize);
            RAM mpmRam = octobus.DeviceRAM
                ?? throw new InvalidOperationException("Octobus shared memory (DeviceRAM) is not available after InitializeSharedMemory.");

            // 2. Build the DIOC station and register it on the card's fabric
            //    (RegisterStation auto-attaches the fabric).
            var station = new OctobusScsiDiocStation(stationNumber);
            octobus.RegisterStation(station);

            // 3. Alias the shared MPM window and bind the disk side to the machine's
            //    storage manager (same block contract the ND-100 disk controllers use).
            station.AttachSharedMemory(mpmRam, mpmStart, mpmSize);
            station.AttachBackingStore(controllerId, unit, StorageManager.ReadBlock, StorageManager.WriteBlock);

            var attachment = new ScsiDiocAttachment(station, stationNumber, controllerId, unit);
            _scsiDiocs[stationNumber] = attachment;

            Logger.Log(
                $"[ND100] SCSI DIOC attached on octobus station {stationNumber} (0x{stationNumber:X2}), " +
                $"storage {controllerId}:{unit}, MPM 0x{mpmStart:X8}+0x{mpmSize:X}",
                Logger.LogLevel.Machine);

            return attachment;
        }

        /// <summary>
        /// Convenience overload: find the (single) registered octobus card and
        /// attach a SCSI DIOC to it.
        /// </summary>
        /// <param name="stationNumber">
        /// Octobus station number; default 13B (11 decimal).
        /// </param>
        /// <param name="unit">
        /// Storage-manager device unit.
        /// </param>
        /// <param name="controllerId">
        /// Storage-manager controller id.
        /// </param>
        /// <returns>
        /// The attachment handle.
        /// </returns>
        public ScsiDiocAttachment AttachScsiDioc(
            byte stationNumber = OctobusScsiDiocStation.DefaultStationNumber,
            int unit = 0,
            string controllerId = ScsiDiocControllerId)
        {
            NDBusOctobus octobus = FindOctobusCard()
                ?? throw new InvalidOperationException("No octobus (ND5000) card is registered on this machine - add one with device add ND5000 <n> first.");
            return AttachScsiDioc(octobus, stationNumber, unit, controllerId);
        }

        /// <summary>
        /// Mount a disk image file for a SCSI DIOC's backing store via the storage
        /// manager (the DIOC's BdioEngine then reads/writes it).
        /// </summary>
        /// <param name="path">
        /// Path to the disk image file.
        /// </param>
        /// <param name="unit">
        /// Storage-manager device unit (must match the AttachScsiDioc unit).
        /// </param>
        /// <param name="controllerId">
        /// Storage-manager controller id (must match the AttachScsiDioc id).
        /// </param>
        /// <param name="readOnly">
        /// Mount read-only.
        /// </param>
        /// <returns>
        /// True if the mount succeeded.
        /// </returns>
        public bool MountScsiDiocImage(string path, int unit = 0, string controllerId = ScsiDiocControllerId, bool readOnly = false)
            => StorageManager.Mount(controllerId, unit, path, readOnly);
    }

    /// <summary>
    /// Handle for one SCSI DIOC coupled onto the octobus: the station and its
    /// storage binding.
    /// </summary>
    public sealed class ScsiDiocAttachment
    {
        /// <summary>The DOMINO SCSI DIOC octobus station.</summary>
        public OctobusScsiDiocStation Station { get; }

        /// <summary>Assigned octobus station number.</summary>
        public byte StationNumber { get; }

        /// <summary>Storage-manager controller id backing this DIOC.</summary>
        public string ControllerId { get; }

        /// <summary>Storage-manager device unit backing this DIOC.</summary>
        public int Unit { get; }

        internal ScsiDiocAttachment(OctobusScsiDiocStation station, byte stationNumber, string controllerId, int unit)
        {
            Station = station;
            StationNumber = stationNumber;
            ControllerId = controllerId;
            Unit = unit;
        }
    }
}
