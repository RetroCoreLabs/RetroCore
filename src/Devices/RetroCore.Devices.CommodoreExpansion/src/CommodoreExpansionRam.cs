//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Expansion;

namespace RetroCore.Devices.CommodoreExpansion
{
    /// <summary>
    /// What the RAM devices for the Commodore expansion port have in common: a block of memory of
    /// their own, loading and saving it to a file, the port they sit in, and saying what they are.
    /// </summary>
    /// <remarks>
    /// The memory belongs to the device, not to the computer: a machine reset leaves it alone.
    /// It is all zero when the device is made. OUR CHOICE: what the RAM chips of a real unit hold
    /// at power-on is unknown here.
    /// </remarks>
    public abstract class CommodoreExpansionRam : ICommodoreExpansionDevice
    {
        private readonly byte[] _memory;

        /// <summary>Makes the device with its memory cleared.</summary>
        /// <param name="memoryBytes">How many bytes of memory the device holds.</param>
        protected CommodoreExpansionRam(int memoryBytes)
        {
            _memory = new byte[memoryBytes];
        }

        /// <summary>What the device is, for a host to show, for example <c>Commodore 1750 RAM Expansion Unit</c>.</summary>
        public abstract string Name { get; }

        /// <summary>How many bytes of memory the device holds.</summary>
        public int MemorySize => _memory.Length;

        /// <summary>
        /// The device's memory, for a host or a test to look at or fill. The processor never
        /// reaches it this way; it goes through the device's registers.
        /// </summary>
        public Span<byte> Memory => _memory;

        /// <summary>The machine's side of the port while plugged in, else <see langword="null"/>.</summary>
        protected ICommodoreExpansionPort? Port { get; private set; }

        /// <summary>The device's memory as the array itself, for the transfer loops.</summary>
        protected byte[] MemoryArray => _memory;

        /// <summary>Sets every byte of the device's memory to zero, as when the device is made.</summary>
        public void ClearMemory()
        {
            Array.Clear(_memory, 0, _memory.Length);
        }

        /// <summary>
        /// Fills the device's memory from a file, so what was saved earlier (a RAM disk, say) is
        /// there again.
        /// </summary>
        /// <remarks>
        /// The file is the memory byte for byte, from address 0, and must be exactly as long as
        /// the memory. A file of any other length is refused and the memory is left as it was:
        /// it was saved from a device of another size, and it is never cut or filled up
        /// (Ronny's decision of 2026-12-26).
        /// </remarks>
        /// <param name="path">The file to read.</param>
        /// <exception cref="ArgumentException">Thrown when the file is not as long as the device's memory.</exception>
        public void LoadMemory(string path)
        {
            byte[] data = File.ReadAllBytes(path);
            if (data.Length != _memory.Length)
            {
                throw new ArgumentException("The file '" + path + "' holds " + data.Length
                    + " bytes; the " + Name + " holds " + _memory.Length + " bytes. A memory file must be exactly as long as the device's memory.");
            }
            Array.Copy(data, _memory, data.Length);
        }

        /// <summary>Writes the device's whole memory to a file, byte for byte from address 0.</summary>
        /// <param name="path">The file to write; an existing file is replaced.</param>
        public void SaveMemory(string path)
        {
            File.WriteAllBytes(path, _memory);
        }

        /// <summary>
        /// Adds the device's details to <paramref name="details"/>, in display order: what it is,
        /// how much memory it holds and where its registers are.
        /// </summary>
        /// <remarks>
        /// The same shape as <see cref="IDescribedExpansionCard.Describe"/>. The device does not
        /// implement that interface, because it is an <see cref="IExpansionCard"/> (installed
        /// through an <see cref="IExpansionHost"/>), and these devices plug in through
        /// <see cref="ICommodoreExpansionDevice"/> instead.
        /// </remarks>
        /// <param name="details">The list to add to; the device appends and never clears it.</param>
        public void Describe(List<CartridgeDetail> details)
        {
            if (details == null)
            {
                throw new ArgumentNullException(nameof(details));
            }
            details.Add(new CartridgeDetail("Device", Name));
            details.Add(new CartridgeDetail("Memory", (_memory.Length / 1024) + " KB"));
            DescribeRegisters(details);
        }

        #region ICommodoreExpansionDevice

        /// <inheritdoc/>
        public void PluggedIn(ICommodoreExpansionPort port)
        {
            Port = port ?? throw new ArgumentNullException(nameof(port));
        }

        /// <inheritdoc/>
        public void Unplugged()
        {
            Port = null;
        }

        /// <inheritdoc/>
        public abstract byte ReadIo(uint address);

        /// <inheritdoc/>
        public abstract byte PeekIo(uint address);

        /// <inheritdoc/>
        public abstract void WriteIo(uint address, byte value);

        /// <inheritdoc/>
        public abstract void FF00Written(byte value);

        /// <inheritdoc/>
        public abstract void Reset();

        #endregion

        /// <summary>Adds the rows that say where the device's registers are.</summary>
        /// <param name="details">The list to add to.</param>
        protected abstract void DescribeRegisters(List<CartridgeDetail> details);
    }
}
