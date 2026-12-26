//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Storage
{
    /// <summary>
    /// Information about a mounted block-device unit — path, size, read-only flag.
    /// Returned by <see cref="DeviceInfoDelegate"/> so a controller / chip can
    /// learn the geometry of the media it is reading without owning the file.
    /// </summary>
    public sealed class DeviceInfo
    {
        /// <summary>Path to the storage resource (file path or virtual path).</summary>
        public string FilePath { get; set; } = string.Empty;

        /// <summary>Size of the storage in bytes.</summary>
        public long Size { get; set; }

        /// <summary>Whether this unit is mounted read-only.</summary>
        public bool IsReadOnly { get; set; }
    }

    // Block / character device callbacks shared by storage-capable chips (FDC,
    // HDC, SCSI, …) and the machine-side controller base. They live in
    // Abstractions — the one tier a pure chip package can reference — so a chip
    // can be a block device, pulling sectors through these callbacks instead of
    // holding a Stream. The machine wires them to MachineStorageManager via
    // AddController; the storage manager is the single backing store.

    // FUTURE (zero-alloc): ReadBlock allocates a byte[] per sector and WriteBlock
    // takes a byte[]; both could be reworked to Span<byte>/ReadOnlySpan<byte>
    // overloads (read-into-caller-buffer) to remove the per-I/O allocation if disk
    // throughput ever shows up in a profile. Kept simple (byte[]) for now.

    /// <summary>Block read: returns <paramref name="count"/> bytes from <paramref name="position"/> on the unit.</summary>
    /// <param name="controllerId">Owning controller identifier.</param>
    /// <param name="deviceNum">Unit number within the controller (0-based).</param>
    /// <param name="position">Byte offset from start of the mounted media.</param>
    /// <param name="count">Number of bytes to read.</param>
    /// <returns>A newly allocated buffer of length <paramref name="count"/>. (See FUTURE zero-alloc note above.)</returns>
    public delegate byte[] BlockReadDelegate(string controllerId, int deviceNum, long position, int count);

    /// <summary>Block write: writes <paramref name="data"/> at <paramref name="position"/> on the unit.</summary>
    /// <param name="controllerId">Owning controller identifier.</param>
    /// <param name="deviceNum">Unit number within the controller (0-based).</param>
    /// <param name="position">Byte offset from start of the mounted media.</param>
    /// <param name="data">Bytes to write. (See FUTURE zero-alloc note above.)</param>
    public delegate void BlockWriteDelegate(string controllerId, int deviceNum, long position, byte[] data);

    /// <summary>Character read: single byte at <paramref name="position"/> (no allocation).</summary>
    /// <param name="controllerId">Owning controller identifier.</param>
    /// <param name="deviceNum">Unit number within the controller (0-based).</param>
    /// <param name="position">Byte offset from start of the mounted media.</param>
    /// <returns>Byte value (0-255), or -1 at/past end.</returns>
    public delegate int CharacterReadDelegate(string controllerId, int deviceNum, long position);

    /// <summary>Character write: single byte at <paramref name="position"/> (no allocation).</summary>
    /// <param name="controllerId">Owning controller identifier.</param>
    /// <param name="deviceNum">Unit number within the controller (0-based).</param>
    /// <param name="position">Byte offset from start of the mounted media.</param>
    /// <param name="value">Byte value to write.</param>
    public delegate void CharacterWriteDelegate(string controllerId, int deviceNum, long position, byte value);

    /// <summary>Character output: controller emits a byte toward the host (terminal / serial).</summary>
    /// <param name="controllerId">Owning controller identifier.</param>
    /// <param name="deviceNum">Unit number within the controller (0-based).</param>
    /// <param name="data">Byte emitted by the controller.</param>
    public delegate void CharacterOutputDelegate(string controllerId, int deviceNum, byte data);

    /// <summary>Query device info (path, size, read-only) for a unit; <c>null</c> when not mounted.</summary>
    /// <param name="controllerId">Owning controller identifier.</param>
    /// <param name="deviceNum">Unit number within the controller (0-based).</param>
    /// <returns>The unit's <see cref="DeviceInfo"/>, or <c>null</c> if no media is mounted.</returns>
    public delegate DeviceInfo? DeviceInfoDelegate(string controllerId, int deviceNum);

    /// <summary>Check whether a unit currently has media mounted.</summary>
    /// <param name="controllerId">Owning controller identifier.</param>
    /// <param name="deviceNum">Unit number within the controller (0-based).</param>
    /// <returns><c>true</c> if media is mounted on the unit.</returns>
    public delegate bool IsMountedDelegate(string controllerId, int deviceNum);
}
