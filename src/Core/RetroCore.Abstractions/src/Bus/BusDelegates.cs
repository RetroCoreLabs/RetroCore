//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Memory;

namespace RetroCore.Abstractions.Bus
{
    /// <summary>
    /// Raised when the bus performs a memory access (used for debugging and breakpoint integration).
    /// Replaces the former <c>EventHandler{MemoryAccessEventArgs}</c> signature with a named
    /// delegate carrying direct parameters, per the RetroCore NuGet Package Standard.
    /// </summary>
    /// <param name="address">Physical byte address (post-MMU on translated accesses)</param>
    /// <param name="space">Bus memory-space discriminator for multi-space architectures (Sun OBMEM/OBIO/MBMEM/MBIO/VME, ND-100 I-space/D-space). Use <c>0</c> for single-space machines (every 8-bit, every 16-bit-flat).</param>
    /// <param name="value">Value read or written</param>
    /// <param name="isWrite">True for a write, false for a read</param>
    /// <param name="deviceName">Friendly name of the device that owns the address</param>
    /// <param name="accessType">Nature of the access (data read/write, instruction fetch, DMA, etc.)</param>
    public delegate void MemoryAccessedHandler(uint address, int space, byte value, bool isWrite, string deviceName, MemoryAccessType accessType);

    /// <summary>
    /// Raised when the bus performs an I/O port access (used for debugging and breakpoint integration).
    /// Replaces the former <c>EventHandler{IOAccessEventArgs}</c> signature with a named delegate.
    /// </summary>
    /// <param name="port">IO port number</param>
    /// <param name="value">Value read or written</param>
    /// <param name="isWrite">True for a write, false for a read</param>
    /// <param name="deviceName">Friendly name of the IO device</param>
    public delegate void IOAccessedHandler(ushort port, byte value, bool isWrite, string deviceName);

    /// <summary>
    /// Raised when the bus performs an I/O access of one 16-bit word on a word-addressed port
    /// (the ND-100's IOX instruction). The byte-wide <see cref="IOAccessedHandler"/> cannot
    /// carry such an access: the port number is wider and the value is a whole word.
    /// </summary>
    /// <param name="port">IO port number</param>
    /// <param name="value">The word read or written</param>
    /// <param name="isWrite">True for a write, false for a read</param>
    public delegate void IOWordAccessedHandler(uint port, ushort value, bool isWrite);

    /// <summary>
    /// A bus that tells about its 16-bit word I/O accesses (used for debugging and breakpoint
    /// integration). Kept apart from the bus interface so that a bus without word I/O needs
    /// nothing for it.
    /// </summary>
    public interface IWordIoAccessSource
    {
        /// <summary>
        /// Raised for each word I/O access that reaches a device: a read after it, with the
        /// word read; a write just before the device takes it.
        /// </summary>
        event IOWordAccessedHandler? IOWordAccessed;
    }

    /// <summary>
    /// Raised for diagnostic IO port logging when <c>EnableIOPortLogging</c> is set.
    /// Replaces the former <c>Action{uint, byte, bool}</c> signature with a named delegate
    /// so reviewers can find callers by type rather than by lambda shape.
    /// </summary>
    /// <param name="port">IO port number (may be 16-bit word address on ND-100)</param>
    /// <param name="value">Value read or written</param>
    /// <param name="isWrite">True for a write, false for a read</param>
    public delegate void IOPortLogHandler(uint port, byte value, bool isWrite);

    /// <summary>
    /// Raised when a cartridge is inserted into, or removed from, the bus.
    /// </summary>
    /// <param name="cartridge">The cartridge that was inserted (on insert) or removed (on remove). Never null.</param>
    public delegate void CartridgeChangedHandler(ICartridge cartridge);
}
