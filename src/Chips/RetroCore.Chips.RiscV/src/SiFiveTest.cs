//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.RiscV
{
    /// <summary>
    /// What software asked the test device to do.
    /// </summary>
    public enum SiFiveTestRequest
    {
        /// <summary>
        /// Power off, success (0x5555).
        /// </summary>
        Pass,

        /// <summary>
        /// Power off, failure, with an exit code (0x3333).
        /// </summary>
        Fail,

        /// <summary>
        /// Reset the machine (0x7777).
        /// </summary>
        Reset,
    }

    /// <summary>
    /// Raised when software writes a command to the test device.
    /// </summary>
    /// <param name="request">
    /// The command.
    /// </param>
    /// <param name="code">
    /// The exit code from bits 31:16 (meaningful for <see cref="SiFiveTestRequest.Fail"/>).
    /// </param>
    public delegate void SiFiveTestRequested(SiFiveTestRequest request, ushort code);

    /// <summary>
    /// The SiFive test device ("sifive,test0") that QEMU's virt board uses to power off and reset:
    /// one 32-bit write-only register.
    /// </summary>
    /// <remarks>
    /// The device tree describes it as a syscon: syscon-poweroff writes 0x5555 and syscon-reboot
    /// writes 0x7777 at offset 0. Bits 15:0 are the command and, for 0x3333 (fail), bits 31:16
    /// are the exit code. Any other value does nothing. Reads return 0.
    /// <para>
    /// Every access is one byte, as the bus delivers them; the command acts when the byte at
    /// offset 3 arrives, so a 32-bit store is one command.
    /// </para>
    /// </remarks>
    // QEMU's "SiFive RISC-V Test Finisher", commit 88a0799 of 3 March 2018.
    [Chip(Name = "SiFive test",
        Description = "Power-off and reset register of the QEMU virt board",
        Manufacturer = "SiFive",
        PartNumber = "test0",
        Year = 2018)]
    [ChipRegisterMap(typeof(SiFiveTestRegister), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.LittleEndian)]
    public sealed class SiFiveTest : ChipBase, IMemoryDevice
    {
        /// <summary>
        /// Size of the register window.
        /// </summary>
        public const uint WindowSize = 0x1000;

        /// <summary>
        /// Command: power off, success.
        /// </summary>
        public const ushort FinisherPass = 0x5555;

        /// <summary>
        /// Command: power off, failure; bits 31:16 are the exit code.
        /// </summary>
        public const ushort FinisherFail = 0x3333;

        /// <summary>
        /// Command: reset.
        /// </summary>
        public const ushort FinisherReset = 0x7777;

        private readonly uint _start;
        private uint _latch;
        private ushort _memoryType;

        /// <summary>
        /// Raised for each recognised command.
        /// </summary>
        public event SiFiveTestRequested? OnRequest;

        /// <summary>
        /// Builds the device at <paramref name="start"/>.
        /// </summary>
        /// <param name="start">
        /// Base address of the 4 KiB window.
        /// </param>
        public SiFiveTest(uint start)
        {
            Name = "SiFive test";
            _start = start;
        }

        /// <inheritdoc/>
        public uint StartAddress => _start;

        /// <inheritdoc/>
        public uint EndAddress => _start + WindowSize - 1;

        /// <inheritdoc/>
        public uint Size => WindowSize;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address - _start < WindowSize;

        /// <inheritdoc/>
        public byte ReadByte(uint address) => 0;

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _start;
            if (offset > 3) return;
            int shift = (int)(offset * 8);
            _latch = (_latch & ~(0xFFu << shift)) | ((uint)value << shift);
            if (offset != 3) return;

            ushort command = (ushort)_latch;
            ushort code = (ushort)(_latch >> 16);
            switch (command)
            {
                case FinisherPass: OnRequest?.Invoke(SiFiveTestRequest.Pass, code); break;
                case FinisherFail: OnRequest?.Invoke(SiFiveTestRequest.Fail, code); break;
                case FinisherReset: OnRequest?.Invoke(SiFiveTestRequest.Reset, code); break;
            }
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _latch = 0;
        }
    }
}
