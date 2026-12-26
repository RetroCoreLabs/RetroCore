//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Storage
{
    /// <summary>
    /// Implemented by a storage controller / block-device chip that wants the
    /// machine's <c>MachineStorageManager</c> callbacks but does NOT derive the
    /// machine-side <c>DeviceControllerBase</c> — e.g. a pure <c>Chips.*</c> chip
    /// (WD1010 HDC, WD1797 FDC, SCSI host adapter). The machine's
    /// <c>AddController</c> calls <see cref="WireStorageCallbacks"/> so the chip
    /// can pull/push sectors by <c>(controllerId, unit)</c> through the single
    /// backing store, instead of holding its own <c>Stream</c>.
    /// </summary>
    public interface IStorageCallbackReceiver
    {
        /// <summary>
        /// Number of device indices this controller registers (units
        /// <c>0</c> .. <c>StorageSlotCount - 1</c>). Used by the
        /// <c>machine.controllers</c> view to enumerate units.
        /// </summary>
        int StorageSlotCount { get; }

        /// <summary>
        /// Wire the storage-manager callback delegates into this controller.
        /// Called by the machine's <c>AddController</c>.
        /// </summary>
        /// <param name="controllerId">Controller identifier (e.g. <c>"hdd0"</c>).</param>
        /// <param name="readBlock">Block read.</param>
        /// <param name="writeBlock">Block write.</param>
        /// <param name="isMounted">Per-unit mount-state query.</param>
        /// <param name="deviceInfo">Per-unit device info (path / size / read-only).</param>
        void WireStorageCallbacks(
            string controllerId,
            BlockReadDelegate readBlock,
            BlockWriteDelegate writeBlock,
            IsMountedDelegate isMounted,
            DeviceInfoDelegate deviceInfo);
    }
}
