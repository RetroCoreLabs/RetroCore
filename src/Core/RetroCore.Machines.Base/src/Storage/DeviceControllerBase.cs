//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Storage;

namespace RetroCore.Machines.Base.Storage
{
    /// <summary>
    /// Base class for device controllers with centralized I/O support.
    /// All storage I/O goes through StorageManager via callbacks.
    ///
    /// <para>
    /// <b>Design Pattern:</b>
    /// Controllers delegate ALL file I/O to machine via callbacks:
    /// - Block I/O: BlockReadCallback / BlockWriteCallback
    /// - Character I/O: CharacterOutputCallback / ReceiveCharacter()
    /// </para>
    ///
    /// <para>
    /// <b>Thread Safety:</b> NOT thread-safe. Access from machine thread only.
    /// </para>
    /// </summary>
    public abstract class DeviceControllerBase
    {
        // Block / character callback delegate types live in
        // RetroCore.Abstractions.Storage (StorageCallbacks.cs) so
        // pure chip packages can be block devices using the same contract.

        /// <summary>
        /// Controller identifier set by machine (e.g., "scsi0", "floppy0").
        /// Used for callback routing.
        /// </summary>
        public string ControllerId { get; set; } = string.Empty;

        /// <summary>
        /// Maximum number of devices this controller supports.
        /// </summary>
        public virtual int MaxDevices => 8;

        #region Block Device Callbacks (NEW Pattern)

        /// <summary>
        /// Callback to machine for synchronous block read.
        /// Set by machine during controller initialization.
        ///
        /// <para>
        /// Signature: (controllerId, deviceNum, position, count) → byte[]
        /// </para>
        /// </summary>
        /// <remarks>
        /// <b>Example:</b>
        /// <code>
        /// // Machine wires up callback
        /// controller.BlockReadCallback = storageManager.ReadBlock;
        ///
        /// // Controller uses callback
        /// byte[] data = ReadBlock(0, position: 1024, count: 512);
        /// </code>
        /// </remarks>
        public BlockReadDelegate? BlockReadCallback { get; set; }

        /// <summary>
        /// Callback to machine for synchronous block write.
        /// Set by machine during controller initialization.
        ///
        /// <para>
        /// Signature: (controllerId, deviceNum, position, data) → void
        /// </para>
        /// </summary>
        public BlockWriteDelegate? BlockWriteCallback { get; set; }

        /// <summary>
        /// Callback to query device info (path, size, read-only) from StorageManager.
        /// </summary>
        public DeviceInfoDelegate? DeviceInfoCallback { get; set; }

        /// <summary>
        /// Callback to check if a device is mounted in StorageManager.
        /// </summary>
        public IsMountedDelegate? IsMountedCallback { get; set; }

        /// <summary>
        /// Callback for character-level read from storage (no byte[] allocation).
        /// Returns byte (0-255) or -1 on EOF.
        /// </summary>
        public CharacterReadDelegate? CharacterReadCallback { get; set; }

        /// <summary>
        /// Callback for character-level write to storage (no byte[] allocation).
        /// </summary>
        public CharacterWriteDelegate? CharacterWriteCallback { get; set; }

        #endregion

        #region Character Device Callbacks (NEW Pattern)

        /// <summary>
        /// Callback for character output (controller → machine → external).
        /// Set by machine during controller initialization.
        ///
        /// <para>
        /// Signature: (controllerId, deviceNum, data) → void
        /// </para>
        ///
        /// <para>
        /// <b>Flow:</b> Controller outputs character → Machine routes to telnet/serial/file
        /// </para>
        /// </summary>
        public CharacterOutputDelegate? CharacterOutputCallback { get; set; }

        /// <summary>
        /// Character device receives input (external → machine → controller).
        /// Machine calls this method to deliver input to controller.
        ///
        /// <para>
        /// <b>Flow:</b> Telnet/serial receives character → Machine routes to controller
        /// </para>
        /// </summary>
        /// <param name="deviceNum">Device number within controller</param>
        /// <param name="data">Character data (byte)</param>
        /// <remarks>
        /// Override in terminal/serial controller to process incoming characters.
        /// </remarks>
        public virtual void ReceiveCharacter(int deviceNum, byte data)
        {
            // Override in derived class to handle incoming characters
        }

        #endregion

        #region Protected Helper Methods

        /// <summary>
        /// Read block from storage via StorageManager callback.
        /// </summary>
        /// <param name="deviceNum">Device number within controller (0-based)</param>
        /// <param name="position">Position in bytes from start of storage</param>
        /// <param name="count">Number of bytes to read</param>
        /// <returns>Byte array with read data</returns>
        protected byte[] ReadBlock(int deviceNum, long position, int count)
        {
            if (BlockReadCallback != null)
            {
                return BlockReadCallback(ControllerId, deviceNum, position, count);
            }

            throw new InvalidOperationException(
                $"No BlockReadCallback configured for {ControllerId}:{deviceNum}. " +
                "Machine must set BlockReadCallback via AddController().");
        }

        /// <summary>
        /// Write block to storage via StorageManager callback.
        /// </summary>
        /// <param name="deviceNum">Device number within controller (0-based)</param>
        /// <param name="position">Position in bytes from start of storage</param>
        /// <param name="data">Data to write</param>
        protected void WriteBlock(int deviceNum, long position, byte[] data)
        {
            if (BlockWriteCallback != null)
            {
                BlockWriteCallback(ControllerId, deviceNum, position, data);
                return;
            }

            throw new InvalidOperationException(
                $"No BlockWriteCallback configured for {ControllerId}:{deviceNum}. " +
                "Machine must set BlockWriteCallback via AddController().");
        }

        /// <summary>
        /// Output character to external destination (synchronous operation).
        /// Used by terminal and serial controllers.
        /// </summary>
        /// <param name="deviceNum">Device number within controller</param>
        /// <param name="data">Character data (byte)</param>
        protected void OutputCharacter(int deviceNum, byte data)
        {
            CharacterOutputCallback?.Invoke(ControllerId, deviceNum, data);
        }

        /// <summary>
        /// Read a single byte from storage via character-level callback (no allocation).
        /// </summary>
        /// <param name="deviceNum">Device number within controller</param>
        /// <param name="position">Byte position in storage</param>
        /// <returns>Byte value (0-255), or -1 on EOF/error</returns>
        protected int ReadCharacter(int deviceNum, long position)
        {
            if (CharacterReadCallback != null)
            {
                return CharacterReadCallback(ControllerId, deviceNum, position);
            }

            throw new InvalidOperationException(
                $"No CharacterReadCallback configured for {ControllerId}:{deviceNum}. " +
                "Machine must set CharacterReadCallback via AddController().");
        }

        /// <summary>
        /// Write a single byte to storage via character-level callback (no allocation).
        /// </summary>
        /// <param name="deviceNum">Device number within controller</param>
        /// <param name="position">Byte position in storage</param>
        /// <param name="value">Byte value to write</param>
        protected void WriteCharacter(int deviceNum, long position, byte value)
        {
            if (CharacterWriteCallback != null)
            {
                CharacterWriteCallback(ControllerId, deviceNum, position, value);
                return;
            }

            throw new InvalidOperationException(
                $"No CharacterWriteCallback configured for {ControllerId}:{deviceNum}. " +
                "Machine must set CharacterWriteCallback via AddController().");
        }

        #endregion
    }
}
