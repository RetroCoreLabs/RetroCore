//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Storage;
using RetroCore.Abstractions.Text;
using RetroCore.Common;

namespace RetroCore.Machines.Base.Storage
{
    /// <summary>
    /// Central storage manager for machine.
    /// Manages all mounted storage devices and provides I/O callbacks for controllers.
    ///
    /// <para>
    /// <b>Architecture:</b>
    /// - Machine owns storage manager
    /// - Controllers request I/O via callbacks
    /// - Storage manager delegates to IStorageBackend implementations
    /// </para>
    ///
    /// <para>
    /// <b>Design Pattern:</b>
    /// Controllers never access files directly. Instead, they call:
    /// - ReadBlock(controllerId, deviceNum, position, count) -> byte[]
    /// - WriteBlock(controllerId, deviceNum, position, data) -> void
    /// </para>
    ///
    /// <para>
    /// <b>Thread Safety:</b> NOT thread-safe. Access from machine thread only.
    /// </para>
    /// </summary>
    /// <remarks>
    /// <b>Usage Example:</b>
    /// <code>
    /// // Create storage manager with file system backend
    /// var backend = new FileSystemStorageBackend();
    /// var storageManager = new MachineStorageManager(backend);
    ///
    /// // Mount disk image
    /// bool success = storageManager.Mount("scsi0", 0, @"E:\disks\sintran.img", readOnly: true);
    ///
    /// // Controller reads via callback
    /// byte[] data = storageManager.ReadBlock("scsi0", 0, position: 0, count: 512);
    ///
    /// // Unmount
    /// storageManager.Unmount("scsi0", 0);
    /// </code>
    /// </remarks>
    public class MachineStorageManager
    {
        // Why the last mount of an image was refused because another writer has it, and which image (OpenProblem).
        private string? _lastOpenProblemPath;
        private string? _lastOpenProblem;

        private IStorageBackend _backend;
        private Dictionary<string, Dictionary<int, IStorageHandle>> _mountedDevices;

        /// <summary>
        /// Delegate raised after a successful block read/write via this manager.
        /// </summary>
        /// <param name="controllerId">Controller identifier (e.g., "scsi0", "floppy0").</param>
        /// <param name="deviceNum">Device number within the controller (0-based).</param>
        /// <param name="isWrite">True if the activity was a write, false for a read.</param>
        public delegate void StorageActivityHandler(string controllerId, int deviceNum, bool isWrite);

        /// <summary>
        /// Fires after a successful block read/write via this manager (emulator thread).
        /// </summary>
        public event StorageActivityHandler? BlockActivity;

        /// <summary>
        /// Delegate raised when a drive's motor / busy LEVEL changes — a held "in use" lamp.
        /// </summary>
        /// <param name="controllerId">Controller identifier (e.g., "disk", "floppy0").</param>
        /// <param name="deviceNum">Device number within the controller (0-based).</param>
        /// <param name="active"><c>true</c> while the motor spins / the drive is busy; <c>false</c> when idle.</param>
        public delegate void DriveActiveHandler(string controllerId, int deviceNum, bool active);

        /// <summary>
        /// Fires when a drive's motor/busy level changes. Used by devices that serve data outside this
        /// manager's block I/O and present a steady motor-on lamp (e.g. the Apple II Disk II nibble
        /// card), rather than per-block pulses.
        /// </summary>
        public event DriveActiveHandler? DriveActiveChanged;

        /// <summary>
        /// Report a block access that did NOT flow through this manager's own block I/O — e.g. an HLE
        /// drive (C64/C128) that serves whole files via a KERNAL trap, or a nibble card. Raises the
        /// same <see cref="BlockActivity"/> event so the host's drive LEDs pulse identically to
        /// manager-served I/O. Coalesce to one call per served file/block — never per byte.
        /// </summary>
        /// <param name="controllerId">Controller / slot identifier.</param>
        /// <param name="deviceNum">Device (unit) number within the controller (0-based).</param>
        /// <param name="isWrite"><c>true</c> for a write, <c>false</c> for a read.</param>
        public void ReportActivity(string controllerId, int deviceNum, bool isWrite)
        {
            BlockActivity?.Invoke(controllerId, deviceNum, isWrite);
        }

        /// <summary>
        /// Set a drive's motor/busy LEVEL — a held "in use" lamp that stays lit until cleared. For
        /// devices with a real motor signal (Apple II Disk II, cassette) rather than block pulses.
        /// </summary>
        /// <param name="controllerId">Controller / slot identifier.</param>
        /// <param name="deviceNum">Device (unit) number within the controller (0-based).</param>
        /// <param name="active"><c>true</c> when the motor is on / the drive is busy.</param>
        public void SetDriveActive(string controllerId, int deviceNum, bool active)
        {
            DriveActiveChanged?.Invoke(controllerId, deviceNum, active);
        }

        /// <summary>
        /// Initializes a new instance of MachineStorageManager.
        /// </summary>
        /// <param name="backend">Storage backend to use (FileSystem, MEMFS, etc.)</param>
        public MachineStorageManager(IStorageBackend backend)
        {
            _backend = backend ?? throw new ArgumentNullException(nameof(backend));
            _mountedDevices = new Dictionary<string, Dictionary<int, IStorageHandle>>();
        }

        /// <summary>
        /// Mount a storage resource to a controller device slot (synchronous operation).
        ///
        /// <para>
        /// For native platforms: Opens FileStream to disk image.
        /// For WebAssembly: Resource must already be pre-loaded into MEMFS.
        /// </para>
        /// </summary>
        /// <param name="controllerId">Controller identifier (e.g., "scsi0", "floppy0")</param>
        /// <param name="deviceNum">Device number within controller (0-based)</param>
        /// <param name="resourcePath">
        /// Path to storage resource.
        /// Native: Absolute file path (e.g., @"E:\disks\sintran.img")
        /// WebAssembly: Virtual path (e.g., "/disks/sintran.img")
        /// </param>
        /// <param name="readOnly">If true, mounts device as read-only</param>
        /// <returns>True if mounted successfully, false on error</returns>
        /// <remarks>
        /// <b>Example:</b>
        /// <code>
        /// // Mount SCSI disk 0
        /// bool success = storageManager.Mount("scsi0", 0, @"E:\disks\sintran.img", readOnly: true);
        ///
        /// // Mount floppy disk 1
        /// storageManager.Mount("floppy0", 1, @"E:\disks\game.d64", readOnly: false);
        /// </code>
        /// </remarks>
        public bool Mount(string controllerId, int deviceNum, string resourcePath, bool readOnly)
            => Mount(controllerId, deviceNum, resourcePath, readOnly, _backend.Open);

        /// <summary>
        /// Opens an image file for a mount.
        /// </summary>
        /// <param name="resourcePath">The file.</param>
        /// <param name="readOnly">Whether the guest may not write.</param>
        /// <returns>The open image. When it is <see cref="IDisposable"/> the unmount disposes it.</returns>
        public delegate IStorageHandle StorageHandleOpener(string resourcePath, bool readOnly);

        /// <summary>
        /// Mounts a file that is not the plain bytes of a disk: the machine gives the handle that turns
        /// one into the other. All else is as in <see cref="Mount(string, int, string, bool)"/>.
        /// </summary>
        /// <param name="controllerId">Controller identifier.</param>
        /// <param name="deviceNum">Device number within the controller (0-based).</param>
        /// <param name="resourcePath">The file.</param>
        /// <param name="readOnly">If true, mounts the device as read-only.</param>
        /// <param name="open">
        /// Opens the file. It opens it with <see cref="DiskImageFile.Open"/>, for the one-writer rule, and
        /// throws when it cannot use it.
        /// </param>
        /// <returns>True if mounted, false on error; what was mounted before then stays.</returns>
        public bool Mount(string controllerId, int deviceNum, string resourcePath, bool readOnly, StorageHandleOpener open)
        {
            try
            {
                // Open storage handle
                IStorageHandle handle = open(resourcePath, readOnly);

                // Ensure controller dictionary exists
                if (!_mountedDevices.ContainsKey(controllerId))
                {
                    _mountedDevices[controllerId] = new Dictionary<int, IStorageHandle>();
                }

                // Check if device already mounted (unmount first)
                Dictionary<int, IStorageHandle> devices = _mountedDevices[controllerId];
                if (devices.ContainsKey(deviceNum))
                {
                    Logger.Log($"Storage: Unmounting existing device {controllerId}:{deviceNum} before remounting",
                        Logger.LogLevel.Device);
                    CloseHandle(devices[deviceNum]);
                }

                // Mount device
                devices[deviceNum] = handle;

                Logger.Log($"Storage: Mounted {controllerId}:{deviceNum} -> {System.IO.Path.GetFileName(resourcePath)} " +
                    $"({ByteSizeFormatter.Format(handle.Size)}, {(readOnly ? "R/O" : "R/W")})",
                    Logger.LogLevel.Device);

                return true;
            }
            catch (Exception ex)
            {
                Logger.Log($"Storage: Mount failed {controllerId}:{deviceNum} -> {resourcePath}: {ex.Message}",
                    Logger.LogLevel.Error);
                // Kept so the machine can say why (MachineBase.MediaProblem): only a reason the person can act
                // on, another writer having the image; other failures keep their own messages in the log.
                if (ex is DiskImageInUseException)
                {
                    _lastOpenProblemPath = resourcePath;
                    _lastOpenProblem = ex.Message;
                }
                return false;
            }
        }

        /// <summary>
        /// Gets why the last mount of an image failed because another writer has it, or null.
        /// </summary>
        /// <param name="resourcePath">
        /// The image asked about.
        /// </param>
        /// <returns>
        /// The plain-words reason when the last refused mount was this image; otherwise null.
        /// </returns>
        public string? OpenProblem(string resourcePath)
        {
            return _lastOpenProblem != null && string.Equals(_lastOpenProblemPath, resourcePath, StringComparison.Ordinal)
                ? _lastOpenProblem
                : null;
        }

        /// <summary>
        /// Mounts an image as a snapshot: the guest reads and writes it as an ordinary disk, the
        /// file is only read, and what the guest writes is kept in memory until unmount.
        /// </summary>
        /// <param name="controllerId">
        /// Controller identifier.
        /// </param>
        /// <param name="deviceNum">
        /// Device number within the controller (0-based).
        /// </param>
        /// <param name="resourcePath">
        /// Path of the image, opened read-only.
        /// </param>
        /// <returns>
        /// True if mounted, false on error.
        /// </returns>
        /// <remarks>
        /// For an image too large to copy into memory, such as a distribution's root disk, that a
        /// test must leave unchanged. See <see cref="SnapshotStorageHandle"/>.
        /// </remarks>
        public bool MountSnapshot(string controllerId, int deviceNum, string resourcePath)
        {
            IStorageHandle image;
            try
            {
                image = _backend.Open(resourcePath, true);
            }
            catch (Exception ex)
            {
                Logger.Log($"Storage: Snapshot mount failed {controllerId}:{deviceNum} -> {resourcePath}: {ex.Message}",
                    Logger.LogLevel.Error);
                return false;
            }
            if (!_mountedDevices.ContainsKey(controllerId))
            {
                _mountedDevices[controllerId] = new Dictionary<int, IStorageHandle>();
            }
            Dictionary<int, IStorageHandle> devices = _mountedDevices[controllerId];
            if (devices.ContainsKey(deviceNum))
            {
                CloseHandle(devices[deviceNum]);
            }
            devices[deviceNum] = new SnapshotStorageHandle(image);
            Logger.Log($"Storage: Mounted {controllerId}:{deviceNum} -> {System.IO.Path.GetFileName(resourcePath)} " +
                $"({ByteSizeFormatter.Format(image.Size)}, snapshot: writes kept in memory)",
                Logger.LogLevel.Device);
            return true;
        }

        /// <summary>
        /// Mount a byte array as the storage for a controller device slot.
        /// Creates an in-memory storage handle directly, bypassing the backend.
        /// Used for config-based attach where disk data is already in memory.
        /// </summary>
        /// <param name="controllerId">Controller identifier (e.g., "scsi0", "floppy0")</param>
        /// <param name="deviceNum">Device number within controller (0-based)</param>
        /// <param name="virtualPath">Virtual path for display purposes (e.g., "config://disk.img")</param>
        /// <param name="data">Complete disk image data</param>
        /// <param name="readOnly">If true, mounts device as read-only</param>
        /// <returns>True if mounted successfully, false on error</returns>
        public bool MountFromData(string controllerId, int deviceNum, string virtualPath, byte[] data, bool readOnly)
        {
            try
            {
                if (data == null)
                {
                    Logger.Log($"Storage: MountFromData failed — null data for {controllerId}:{deviceNum}",
                        Logger.LogLevel.Error);
                    return false;
                }

                var handle = new MemfsStorageHandle(virtualPath, data, readOnly);

                // Ensure controller dictionary exists
                if (!_mountedDevices.ContainsKey(controllerId))
                {
                    _mountedDevices[controllerId] = new Dictionary<int, IStorageHandle>();
                }

                // Check if device already mounted (unmount first)
                Dictionary<int, IStorageHandle> devices = _mountedDevices[controllerId];
                if (devices.ContainsKey(deviceNum))
                {
                    Logger.Log($"Storage: Unmounting existing device {controllerId}:{deviceNum} before remounting",
                        Logger.LogLevel.Device);
                    CloseHandle(devices[deviceNum]);
                }

                devices[deviceNum] = handle;

                Logger.Log($"Storage: Mounted {controllerId}:{deviceNum} -> {virtualPath} " +
                    $"({ByteSizeFormatter.Format(handle.Size)}, {(readOnly ? "R/O" : "R/W")}, in-memory)",
                    Logger.LogLevel.Device);

                return true;
            }
            catch (Exception ex)
            {
                Logger.Log($"Storage: MountFromData failed {controllerId}:{deviceNum}: {ex.Message}",
                    Logger.LogLevel.Error);
                return false;
            }
        }

        /// <summary>
        /// Unmount a device (synchronous operation).
        /// Closes storage handle and releases resources.
        /// </summary>
        /// <param name="controllerId">Controller identifier</param>
        /// <param name="deviceNum">Device number within controller</param>
        /// <returns>True if unmounted successfully, false if device was not mounted</returns>
        public bool Unmount(string controllerId, int deviceNum)
        {
            if (!_mountedDevices.TryGetValue(controllerId, out var devices))
            {
                return false;
            }

            if (!devices.TryGetValue(deviceNum, out var handle))
            {
                return false;
            }

            // Close handle
            CloseHandle(handle);

            // Remove from dictionary
            devices.Remove(deviceNum);

            // Remove controller dictionary if empty
            if (devices.Count == 0)
            {
                _mountedDevices.Remove(controllerId);
            }

            Logger.Log($"Storage: Unmounted {controllerId}:{deviceNum}", Logger.LogLevel.Device);

            return true;
        }

        /// <summary>
        /// Unmount all devices for a controller.
        /// </summary>
        /// <param name="controllerId">Controller identifier</param>
        /// <returns>Number of devices unmounted</returns>
        public int UnmountAll(string controllerId)
        {
            if (!_mountedDevices.TryGetValue(controllerId, out var devices))
            {
                return 0;
            }

            int count = 0;

            // Get device numbers (can't iterate and modify at same time)
            int[] deviceNums = new int[devices.Count];
            int index = 0;
            foreach (int deviceNum in devices.Keys)
            {
                deviceNums[index] = deviceNum;
                index++;
            }

            // Unmount each device
            for (int i = 0; i < deviceNums.Length; i++)
            {
                if (Unmount(controllerId, deviceNums[i]))
                {
                    count++;
                }
            }

            return count;
        }

        /// <summary>
        /// Unmounts every device of every controller and closes its image file.
        /// </summary>
        /// <returns>The number of devices unmounted.</returns>
        /// <remarks>
        /// Called when a machine is let go (<see cref="MachineBase.ReleaseMedia"/>). Before
        /// 2026-11-18 nothing did this, so a stopped machine kept its disk image files open until
        /// the program ended, and the file could not be deleted, moved or opened for writing.
        /// </remarks>
        public int UnmountEverything()
        {
            string[] controllers = new string[_mountedDevices.Count];
            int index = 0;
            Dictionary<string, Dictionary<int, IStorageHandle>>.KeyCollection.Enumerator e = _mountedDevices.Keys.GetEnumerator();
            while (e.MoveNext())
            {
                controllers[index] = e.Current;
                index++;
            }

            int count = 0;
            for (int i = 0; i < controllers.Length; i++)
            {
                count += UnmountAll(controllers[i]);
            }
            return count;
        }

        /// <summary>
        /// Read block from mounted device (synchronous operation).
        /// This is called from controller via BlockReadCallback.
        /// </summary>
        /// <param name="controllerId">Controller identifier</param>
        /// <param name="deviceNum">Device number within controller</param>
        /// <param name="position">Position in bytes from start of storage</param>
        /// <param name="count">Number of bytes to read</param>
        /// <returns>Byte array with read data</returns>
        /// <exception cref="InvalidOperationException">
        /// Device not mounted or controller not found
        /// </exception>
        /// <exception cref="System.IO.IOException">I/O error reading from storage</exception>
        public byte[] ReadBlock(string controllerId, int deviceNum, long position, int count)
        {
            IStorageHandle handle = GetDeviceHandle(controllerId, deviceNum);
            byte[] data = handle.ReadBlock(position, count);
            // Report read activity so the host's drive LEDs light — same as ReadBlockInto. Without
            // this, controllers that use the byte[]-returning ReadBlock (e.g. the Dragon WD2797
            // floppy path) never pulsed the LED.
            BlockActivity?.Invoke(controllerId, deviceNum, false);
            return data;
        }

        /// <summary>
        /// Write block to mounted device (synchronous operation).
        /// This is called from controller via BlockWriteCallback.
        /// </summary>
        /// <param name="controllerId">Controller identifier</param>
        /// <param name="deviceNum">Device number within controller</param>
        /// <param name="position">Position in bytes from start of storage</param>
        /// <param name="data">Data to write</param>
        /// <exception cref="InvalidOperationException">
        /// Device not mounted, read-only, or controller not found
        /// </exception>
        /// <exception cref="System.IO.IOException">I/O error writing to storage</exception>
        public void WriteBlock(string controllerId, int deviceNum, long position, byte[] data)
        {
            IStorageHandle handle = GetDeviceHandle(controllerId, deviceNum);
            handle.WriteBlock(position, data);
            BlockActivity?.Invoke(controllerId, deviceNum, true);
        }

        /// <summary>
        /// Read a single byte from mounted device (synchronous operation).
        /// Optimized for character devices — no byte[] allocation.
        /// </summary>
        /// <param name="controllerId">Controller identifier</param>
        /// <param name="deviceNum">Device number within controller</param>
        /// <param name="position">Position in bytes from start of storage</param>
        /// <returns>Byte value (0–255), or -1 if at/past end</returns>
        public int ReadByte(string controllerId, int deviceNum, long position)
        {
            IStorageHandle handle = GetDeviceHandle(controllerId, deviceNum);
            return handle.ReadByte(position);
        }

        /// <summary>
        /// Write a single byte to mounted device (synchronous operation).
        /// Optimized for character devices — no byte[] allocation.
        /// </summary>
        /// <param name="controllerId">Controller identifier</param>
        /// <param name="deviceNum">Device number within controller</param>
        /// <param name="position">Position in bytes from start of storage</param>
        /// <param name="value">Byte value to write</param>
        public void WriteByte(string controllerId, int deviceNum, long position, byte value)
        {
            IStorageHandle handle = GetDeviceHandle(controllerId, deviceNum);
            handle.WriteByte(position, value);
        }

        /// <summary>
        /// Read block into caller-supplied buffer from mounted device (zero-copy).
        /// </summary>
        /// <param name="controllerId">Controller identifier</param>
        /// <param name="deviceNum">Device number within controller</param>
        /// <param name="position">Position in bytes from start of storage</param>
        /// <param name="buffer">Destination buffer</param>
        /// <param name="offset">Offset in destination buffer</param>
        /// <param name="count">Number of bytes to read</param>
        /// <returns>Number of bytes actually read</returns>
        public int ReadBlockInto(string controllerId, int deviceNum, long position, byte[] buffer, int offset, int count)
        {
            IStorageHandle handle = GetDeviceHandle(controllerId, deviceNum);
            int n = handle.ReadBlockInto(position, buffer, offset, count);
            if (n > 0)
                BlockActivity?.Invoke(controllerId, deviceNum, false);
            return n;
        }

        /// <summary>
        /// Get device information (path, size, readonly flag).
        /// </summary>
        /// <param name="controllerId">Controller identifier</param>
        /// <param name="deviceNum">Device number within controller</param>
        /// <returns>Device info or null if not mounted</returns>
        public DeviceInfo? GetDeviceInfo(string controllerId, int deviceNum)
        {
            if (!_mountedDevices.TryGetValue(controllerId, out var devices))
            {
                return null;
            }

            if (!devices.TryGetValue(deviceNum, out var handle))
            {
                return null;
            }

            return new DeviceInfo
            {
                FilePath = handle.ResourcePath,
                Size = handle.Size,
                IsReadOnly = handle.IsReadOnly
            };
        }

        /// <summary>
        /// Get size of mounted device.
        /// </summary>
        /// <param name="controllerId">Controller identifier</param>
        /// <param name="deviceNum">Device number within controller</param>
        /// <returns>Size in bytes</returns>
        /// <exception cref="InvalidOperationException">Device not mounted</exception>
        public long GetDeviceSize(string controllerId, int deviceNum)
        {
            IStorageHandle handle = GetDeviceHandle(controllerId, deviceNum);
            return handle.Size;
        }

        /// <summary>
        /// Check if device is mounted.
        /// </summary>
        /// <param name="controllerId">Controller identifier</param>
        /// <param name="deviceNum">Device number within controller</param>
        /// <returns>True if device is mounted, false otherwise</returns>
        public bool IsMounted(string controllerId, int deviceNum)
        {
            if (!_mountedDevices.TryGetValue(controllerId, out var devices))
            {
                return false;
            }

            return devices.ContainsKey(deviceNum);
        }

        /// <summary>
        /// Get list of all mounted devices for a controller.
        /// </summary>
        /// <param name="controllerId">Controller identifier</param>
        /// <returns>Array of device numbers (empty if controller not found)</returns>
        public int[] GetMountedDevices(string controllerId)
        {
            if (!_mountedDevices.TryGetValue(controllerId, out var devices))
            {
                return new int[0];
            }

            int[] deviceNums = new int[devices.Count];
            int index = 0;
            foreach (int deviceNum in devices.Keys)
            {
                deviceNums[index] = deviceNum;
                index++;
            }

            return deviceNums;
        }

        /// <summary>
        /// Get list of all controllers with mounted devices.
        /// </summary>
        /// <returns>Array of controller identifiers</returns>
        public string[] GetControllers()
        {
            string[] controllerIds = new string[_mountedDevices.Count];
            int index = 0;
            foreach (string controllerId in _mountedDevices.Keys)
            {
                controllerIds[index] = controllerId;
                index++;
            }

            return controllerIds;
        }

        /// <summary>
        /// Get total number of mounted devices across all controllers.
        /// </summary>
        /// <returns>Total device count</returns>
        public int GetTotalMountedDeviceCount()
        {
            int total = 0;

            foreach (Dictionary<int, IStorageHandle> devices in _mountedDevices.Values)
            {
                total += devices.Count;
            }

            return total;
        }

        /// <summary>
        /// Get device handle (throws if not found).
        /// </summary>
        private IStorageHandle GetDeviceHandle(string controllerId, int deviceNum)
        {
            if (!_mountedDevices.TryGetValue(controllerId, out var devices))
            {
                throw new InvalidOperationException($"Controller '{controllerId}' not found or has no mounted devices");
            }

            if (!devices.TryGetValue(deviceNum, out var handle))
            {
                throw new InvalidOperationException($"Device '{controllerId}:{deviceNum}' not mounted");
            }

            return handle;
        }

        // Closes a handle through the backend; a snapshot closes the image under it and drops
        // what the guest wrote.
        private void CloseHandle(IStorageHandle handle)
        {
            IStorageHandle image = handle is SnapshotStorageHandle snapshot ? snapshot.Image : handle;
            _backend.Close(image);

            // The backend closes only what it opened. A second Dispose does nothing.
            (image as IDisposable)?.Dispose();
        }

    }
}
