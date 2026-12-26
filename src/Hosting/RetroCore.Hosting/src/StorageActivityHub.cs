//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Machines.Base.Storage;

namespace RetroCore.Hosting
{
    /// <summary>
    /// One disk drive's current activity level, copied out for the UI to draw an LED.
    /// </summary>
    public readonly struct StorageActivitySample
    {
        /// <summary>Controller the drive belongs to, for example <c>floppy0</c> or <c>scsi0</c>.</summary>
        public readonly string ControllerId;

        /// <summary>Unit (drive) number within the controller.</summary>
        public readonly int Unit;

        /// <summary>Activity level in the range 0 (idle) to 1 (just accessed), decaying over time.</summary>
        public readonly float Level;

        /// <summary>
        /// <c>true</c> if the most recent access was a write; <c>false</c> if a read.
        /// </summary>
        public readonly bool LastWasWrite;

        /// <summary>
        /// Initializes a new <see cref="StorageActivitySample"/>.
        /// </summary>
        /// <param name="controllerId">
        /// Owning controller id.
        /// </param>
        /// <param name="unit">
        /// Drive number within the controller.
        /// </param>
        /// <param name="level">
        /// Current decaying activity level (0..1).
        /// </param>
        /// <param name="lastWasWrite">
        /// Whether the most recent access was a write.
        /// </param>
        public StorageActivitySample(string controllerId, int unit, float level, bool lastWasWrite)
        {
            ControllerId = controllerId;
            Unit = unit;
            Level = level;
            LastWasWrite = lastWasWrite;
        }
    }

    /// <summary>
    /// Aggregates per-drive disk activity from a machine into decaying levels that drive UI LEDs.
    /// </summary>
    /// <remarks>
    /// <see cref="MachineStorageManager.BlockActivity"/> fires on the emulation thread on every
    /// successful block read or write; the hub records a pulse for the originating
    /// controller/unit. The UI thread periodically calls <see cref="Decay"/> to fade idle drives
    /// and <see cref="Snapshot"/> to read the current levels. A single lock guards the small slot
    /// list — accesses are coarse (per disk block / per UI frame), never on the CPU hot path.
    /// </remarks>
    public sealed class StorageActivityHub
    {
        /// <summary>Guards <see cref="_slots"/> across the emulation and UI threads.</summary>
        private readonly object _lock = new object();

        /// <summary>Known drives and their current activity. Few entries, so linear scan is fine.</summary>
        private readonly List<Slot> _slots = new List<Slot>();

        /// <summary>The manager currently subscribed to, or <c>null</c> when detached.</summary>
        private MachineStorageManager? _manager;

        /// <summary>
        /// Subscribes to a machine's storage manager so its block activity feeds the LEDs.
        /// </summary>
        /// <remarks>
        /// Detaches from any previously-attached manager first, and clears stale slots so LEDs
        /// from the previous machine do not linger.
        /// </remarks>
        /// <param name="manager">
        /// The attached machine's storage manager.
        /// </param>
        public void Attach(MachineStorageManager manager)
        {
            Detach();
            lock (_lock)
            {
                _slots.Clear();
                _manager = manager;
            }

            manager.BlockActivity += OnBlockActivity;
        }

        /// <summary>
        /// Unsubscribes from the current storage manager, if any.
        /// </summary>
        public void Detach()
        {
            MachineStorageManager? manager = _manager;
            if (manager != null)
            {
                manager.BlockActivity -= OnBlockActivity;
            }

            lock (_lock)
            {
                _manager = null;
                _slots.Clear();
            }
        }

        /// <summary>
        /// Fades every drive's activity level toward zero.
        /// </summary>
        /// <remarks>
        /// Call on a UI timer (around ten times a second). Each call multiplies every level by
        /// <paramref name="factor"/>; small levels are snapped to zero so idle LEDs settle.
        /// </remarks>
        /// <param name="factor">
        /// Per-tick retention factor in the range 0..1 (smaller fades faster). Defaults to 0.78,
        /// matching the legacy desktop LED feel.
        /// </param>
        public void Decay(float factor = 0.78f)
        {
            lock (_lock)
            {
                for (int i = 0; i < _slots.Count; i++)
                {
                    Slot slot = _slots[i];
                    slot.Level *= factor;
                    if (slot.Level < 0.02f)
                    {
                        slot.Level = 0.0f;
                    }
                }
            }
        }

        /// <summary>
        /// Copies the current per-drive activity into the caller's list.
        /// </summary>
        /// <remarks>
        /// Clears <paramref name="destination"/> and refills it; reuse the same list each call to
        /// avoid allocation.
        /// </remarks>
        /// <param name="destination">
        /// The list to receive one <see cref="StorageActivitySample"/> per known drive.
        /// </param>
        public void Snapshot(List<StorageActivitySample> destination)
        {
            destination.Clear();
            lock (_lock)
            {
                for (int i = 0; i < _slots.Count; i++)
                {
                    Slot slot = _slots[i];
                    destination.Add(new StorageActivitySample(slot.ControllerId, slot.Unit, slot.Level, slot.LastWasWrite));
                }
            }
        }

        /// <summary>
        /// Records a block access from the storage manager as an activity pulse.
        /// </summary>
        /// <param name="controllerId">
        /// Controller that performed the access.
        /// </param>
        /// <param name="deviceNum">
        /// Drive number within the controller.
        /// </param>
        /// <param name="isWrite">
        /// <c>true</c> for a write, <c>false</c> for a read.
        /// </param>
        private void OnBlockActivity(string controllerId, int deviceNum, bool isWrite)
        {
            lock (_lock)
            {
                Slot? existing = null;
                for (int i = 0; i < _slots.Count; i++)
                {
                    Slot candidate = _slots[i];
                    if (candidate.Unit == deviceNum && candidate.ControllerId == controllerId)
                    {
                        existing = candidate;
                        break;
                    }
                }

                if (existing == null)
                {
                    existing = new Slot(controllerId, deviceNum);
                    _slots.Add(existing);
                }

                existing.Level = 1.0f;
                existing.LastWasWrite = isWrite;
            }
        }

        /// <summary>
        /// Mutable per-drive activity record. Class (not struct) so it can be updated in place
        /// while it sits in the backing list.
        /// </summary>
        private sealed class Slot
        {
            /// <summary>Owning controller id.</summary>
            public readonly string ControllerId;

            /// <summary>Drive number within the controller.</summary>
            public readonly int Unit;

            /// <summary>Current decaying activity level (0..1).</summary>
            public float Level;

            /// <summary>Whether the most recent access was a write.</summary>
            public bool LastWasWrite;

            /// <summary>
            /// Initializes a new <see cref="Slot"/> for the given drive at zero activity.
            /// </summary>
            /// <param name="controllerId">
            /// Owning controller id.
            /// </param>
            /// <param name="unit">
            /// Drive number within the controller.
            /// </param>
            public Slot(string controllerId, int unit)
            {
                ControllerId = controllerId;
                Unit = unit;
                Level = 0.0f;
                LastWasWrite = false;
            }
        }
    }
}
