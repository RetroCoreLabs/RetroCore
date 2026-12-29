//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.Microcode.ND5000UC;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// The unified byte-addressed memory a microword <see cref="CpuND5000UC"/> sees when it is
    /// attached to an <see cref="OctobusND5000Station"/>: one <see cref="IMicroMemory"/> that
    /// routes the 5MPM window to the SAME backing RAM the ND-100 (Port A) and the station touch,
    /// and every other address to a local backing for the process's own code/data.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists</b>
    /// <see cref="OctobusND5000Station.AttachMicrocodeCpu"/> deliberately does NOT wire the CPU's
    /// memory (it takes an <c>IMicroMemory</c> the microword CPU implements, not the transport
    /// <c>IND500Cpu</c> the functional path uses); its doc states plainly that "sharing one
    /// backing store between the station and that memory is the caller's job." This is that shared
    /// store. The mailbox lives in MPM at <c>_mpm.Start + offset</c> (full emulator byte addresses,
    /// e.g. <c>0x00420000+</c>) and the servicer/bridge read and write it through the CPU's
    /// <c>IMicroMemory</c> at exactly those addresses - so the CPU's memory must present the MPM
    /// window at the same absolute addresses the station uses, backed by the same bytes. A window
    /// that is silently unshared reads back as a CPU that sees zeros (the "13B zero-readback"
    /// lesson - one backing array, two ports).
    /// </para>
    /// <para><b>Addressing</b>
    /// Byte addresses are absolute emulator addresses (NOT the functional CPU's bit-31 Port-B
    /// form): the bridge computes mailbox addresses as <c>_mpm.Start + offset</c> with no top-bit
    /// set, and the microword CPU addresses memory in plain bytes. An access is routed to the
    /// shared MPM RAM only when the WHOLE access [addr, addr+width) lies inside the window (same
    /// rule as <see cref="MpmWindow.ContainsRange"/>); a straddling access is a real error, so it
    /// falls through to <see cref="_local"/> rather than being split silently.
    /// </para>
    /// <para><b>Byte order</b>
    /// Big-endian, widths 1/2/4 - matching both <see cref="IMicroMemory"/> and the window's
    /// big-endian byte pairs (<see cref="MpmWindow.ReadWord"/>). The most significant byte is at
    /// the lowest address.
    /// </para>
    /// </remarks>
    public sealed class MpmBackedMicroMemory : IMicroMemory
    {
        // The shared 5MPM RAM (Port A backing; the ND-100 window and every octobus station that
        // touches MPM reach the SAME object). Addressed at full emulator byte addresses - RAM's
        // own FilterAddress maps the window base to an array index.
        private readonly RAM _mpm;

        // Window bounds IN THE MICROCODE'S VIEW. End is exclusive. In absolute mode these are the
        // full emulator byte addresses (0x420000..); in Port-B mode they are 0..mpmSize (the ND-500
        // sees MPM from 0 - nd-500-bus-interface: "ND-500 sees it from 0").
        private readonly uint _mpmStart;
        private readonly uint _mpmEnd;

        // The RAM's ABSOLUTE base, added to (viewAddress - _mpmStart) to reach the backing store.
        // Absolute mode: _ramBase == _mpmStart, so ramAddr == viewAddr (unchanged behaviour).
        // Port-B mode: _mpmStart == 0 and _ramBase == the RAM's absolute start (e.g. 0x420000), so a
        // microcode view address X reaches RAM at 0x420000 + X - this is how SINTRAN's 0-based mailbox
        // pointers (START_MESS=0x8800, X5BEX=0xBE30) resolve into the shared MPM the ND-100 also sees.
        private readonly uint _ramBase;

        // Everything OUTSIDE the MPM window: the process's own code/data memory. Kept as an
        // IMicroMemory (not a raw byte[]) so callers can inject a plain ArrayMicroMemory for
        // bring-up or a larger/segment-aware memory for a full SINTRAN run, without this type
        // caring which.
        private readonly IMicroMemory _local;

        /// <summary>
        /// Builds the unified view.
        /// </summary>
        /// <param name="mpmRam">
        /// The shared MPM RAM (the octobus card's <c>DeviceRAM</c>). The station is attached to the
        /// same object via <c>AttachSharedMemory</c>.
        /// </param>
        /// <param name="mpmStart">
        /// Full emulator byte address of the window start (the value passed to the station's
        /// <c>ConfigureMailbox</c>/<c>AttachSharedMemory</c>).
        /// </param>
        /// <param name="mpmSize">
        /// Window size in bytes.
        /// </param>
        /// <param name="local">
        /// The backing for all non-MPM addresses (the process's code/data). Must be non-null; pass
        /// an <see cref="ArrayMicroMemory"/> for bring-up.
        /// </param>
        /// <param name="portBZeroBased">
        /// When <c>false</c> (default) the microcode sees MPM at the ABSOLUTE window base
        /// <paramref name="mpmStart"/> (the bring-up-test convention: pointers are MPM_BASE+offset).
        /// When <c>true</c> the microcode sees MPM from 0 (the real ND-500 "Port B" view): the window
        /// is 0..mpmSize and an access is translated to the RAM at <paramref name="mpmStart"/>+addr.
        /// Use this on the booted-SINTRAN path, where SINTRAN stores 0-based mailbox pointers.
        /// </param>
        public MpmBackedMicroMemory(RAM mpmRam, uint mpmStart, uint mpmSize, IMicroMemory local,
            bool portBZeroBased = false)
        {
            _mpm = mpmRam ?? throw new ArgumentNullException(nameof(mpmRam));
            _local = local ?? throw new ArgumentNullException(nameof(local));
            if (mpmSize == 0)
            {
                throw new ArgumentOutOfRangeException(nameof(mpmSize), "MPM window size must be non-zero.");
            }
            // The RAM backing always lives at its own absolute base (mpmStart); only the microcode's
            // VIEW of it changes. Absolute mode: view base == RAM base. Port-B mode: view base 0.
            _ramBase = mpmStart;
            _mpmStart = portBZeroBased ? 0u : mpmStart;
            // Exclusive end of the VIEW, computed in 64-bit to catch a window that would wrap.
            ulong end = (ulong)_mpmStart + mpmSize;
            if (end > uint.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(mpmSize), "MPM window wraps past the 32-bit address space.");
            }
            _mpmEnd = (uint)end;
        }

        /// <summary>
        /// Optional diagnostic hook fired on every MPM-window WRITE the CPU makes through this view,
        /// BEFORE it reaches the shared RAM. Args: (viewAddress, ramAddress, byteWidth, value). Null
        /// by default (zero cost). Lets a boot harness see whether the started microcode is attempting
        /// mailbox answers and where. Fires on the CPU run thread - a collector must lock.
        /// </summary>
        public Action<uint, uint, int, uint>? WriteObserver;

        /// <summary>
        /// Optional diagnostic hook fired on every MPM-window READ, AFTER the value is assembled. Args:
        /// (viewAddress, ramAddress, byteWidth, value). Null by default (zero cost). Fires on the CPU run
        /// thread - a collector must lock, and should self-null after N captures since reads are hot.
        /// </summary>
        public Action<uint, uint, int, uint>? ReadObserver;

        /// <summary>The shared MPM window start (full emulator byte address). Diagnostics/tests.</summary>
        public uint MpmStart => _mpmStart;

        /// <summary>The shared MPM window exclusive end (full emulator byte address). Diagnostics/tests.</summary>
        public uint MpmEnd => _mpmEnd;

        // True when the WHOLE access [byteAddress, byteAddress+byteWidth) lies inside the window.
        // Overflow-safe (64-bit sum), same semantics as MpmWindow.ContainsRange - a straddling
        // access returns false and is served by _local, never split across the two backings.
        private bool InMpm(uint byteAddress, int byteWidth)
            => byteAddress >= _mpmStart
               && (ulong)byteAddress + (uint)byteWidth <= _mpmEnd;

        /// <inheritdoc/>
        public uint Read(uint byteAddress, int byteWidth)
        {
            if (InMpm(byteAddress, byteWidth))
            {
                // Translate the microcode VIEW address to the RAM's absolute address. Absolute mode:
                // this is a no-op (_ramBase == _mpmStart). Port-B mode: adds the RAM base.
                uint ramAddr = byteAddress - _mpmStart + _ramBase;
                // Big-endian: MSB is at the lowest address, matching the window's byte pairs.
                uint value = 0;
                for (int i = 0; i < byteWidth; i++)
                {
                    value = (value << 8) | _mpm.Read(ramAddr + (uint)i);
                }
                ReadObserver?.Invoke(byteAddress, ramAddr, byteWidth, value);
                return value;
            }
            return _local.Read(byteAddress, byteWidth);
        }

        /// <inheritdoc/>
        public void Write(uint byteAddress, int byteWidth, uint value)
        {
            if (InMpm(byteAddress, byteWidth))
            {
                uint ramAddr = byteAddress - _mpmStart + _ramBase;
                WriteObserver?.Invoke(byteAddress, ramAddr, byteWidth, value);
                // Big-endian: write the MSB to the lowest address.
                for (int i = byteWidth - 1; i >= 0; i--)
                {
                    _mpm.Write(ramAddr + (uint)i, (byte)value);
                    value >>= 8;
                }
                return;
            }
            _local.Write(byteAddress, byteWidth, value);
        }
    }
}
