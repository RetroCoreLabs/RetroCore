//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// A station's view of the Multiport Memory (MPM) window it shares with the
    /// ND-100 - the single, bounds-guarded, big-endian word access every octobus
    /// station that touches MPM needs.
    ///
    /// The ND-100 sees MPM through Port A as 16-bit WORDS at physical byte
    /// addresses; a station reaches the SAME backing RAM and must present the
    /// same big-endian byte pairs (the "13B-zero-readback" lesson: one backing
    /// array, two ports). Address math is done in full emulator BYTE addresses;
    /// out-of-window accesses are refused (read -> 0, write -> false) rather than
    /// silently wrapping through the RAM address mask (octobus O1 review flag
    /// O1-2: a station has no DMA fallback like the 3022).
    ///
    /// A single <see cref="SyncRoot"/> lock is the atomicity domain for the
    /// hardware test-and-set locks that live in the window (the ND-5000 X5SEM,
    /// the NUCLEUS TSET port lock). Callers that touch window cells which must be
    /// mutually exclusive with a semaphore op must lock on the SAME SyncRoot
    /// (F-oct-2 TSET audit item: half a lock is no lock).
    ///
    /// Composed by OctobusND5000Station (mailbox) and by the SCSI DIOC station's
    /// NUCLEUS client - one implementation, many owners (no copied MPM helpers).
    /// </summary>
    public sealed class MpmWindow
    {
        // The MPM backing RAM (Port A = the ND-100 window). Null until attached.
        private RAM? _ram;

        /// <summary>
        /// ND-100 physical byte address of the window start.
        /// </summary>
        public uint Start { get; private set; }

        /// <summary>
        /// Window size in bytes.
        /// </summary>
        public uint Size { get; private set; }

        /// <summary>
        /// The backing RAM, or null before <see cref="Attach"/>. Exposed so an
        /// owner can hand the SAME array to another port (e.g. the ND-500 CPU's
        /// Port B).
        /// </summary>
        public RAM? Ram => _ram;

        /// <summary>
        /// True once a backing RAM has been attached.
        /// </summary>
        public bool IsConfigured => _ram != null;

        /// <summary>
        /// The atomicity domain for in-window hardware locks (X5SEM / NUCLEUS
        /// TSET). Owners that touch cells racing with <see cref="TryTakeSemaphore"/>
        /// must lock on THIS same object.
        /// </summary>
        public object SyncRoot { get; } = new object();

        /// <summary>
        /// Attach (or re-attach) the shared MPM RAM and the window it occupies.
        /// </summary>
        /// <param name="ram">
        /// The MPM RAM object (Port A = ND-100 window).
        /// </param>
        /// <param name="startAddress">
        /// ND-100 physical byte address of the window start.
        /// </param>
        /// <param name="size">
        /// Window size in bytes.
        /// </param>
        public void Attach(RAM ram, uint startAddress, uint size)
        {
            _ram = ram;
            Start = startAddress;
            Size = size;
        }

        /// <summary>
        /// True when the whole 16-bit word at <paramref name="byteAddress"/>
        /// (bytes byteAddress and byteAddress+1) lies inside the attached window.
        /// </summary>
        public bool ContainsWord(uint byteAddress) => ContainsRange(byteAddress, 2);

        /// <summary>
        /// Read one 16-bit word big-endian (high byte first, the byte pair the
        /// ND-100 window exposes). Returns 0 for any address outside the window.
        /// </summary>
        public ushort ReadWord(uint byteAddress)
        {
            if (!ContainsWord(byteAddress))
                return 0;
            byte hi = _ram!.Read(byteAddress);
            byte lo = _ram.Read(byteAddress + 1);
            return (ushort)((hi << 8) | lo);
        }

        /// <summary>
        /// Write one 16-bit word big-endian into the window. Returns false (and
        /// writes nothing) when the address is outside the window, so the caller
        /// can log a dropped out-of-window write.
        /// </summary>
        public bool TryWriteWord(uint byteAddress, ushort value)
        {
            if (!ContainsWord(byteAddress))
                return false;
            _ram!.Write(byteAddress, (byte)(value >> 8));
            _ram.Write(byteAddress + 1, (byte)(value & 0xFF));
            return true;
        }

        /// <summary>
        /// Read one ND 32-bit double: two big-endian words, HIGH word first (the
        /// ND double order). The single definition of the window double byte order.
        /// </summary>
        /// <param name="byteAddress">
        /// Window byte address of the high word.
        /// </param>
        /// <returns>
        /// The 32-bit value.
        /// </returns>
        public uint ReadDouble(uint byteAddress)
            => ((uint)ReadWord(byteAddress) << 16) | ReadWord(byteAddress + 2);

        /// <summary>
        /// Write one ND 32-bit double: two big-endian words, HIGH word first.
        /// </summary>
        /// <param name="byteAddress">
        /// Window byte address of the high word.
        /// </param>
        /// <param name="value">
        /// The 32-bit value to store.
        /// </param>
        public void WriteDouble(uint byteAddress, uint value)
        {
            TryWriteWord(byteAddress, (ushort)(value >> 16));
            TryWriteWord(byteAddress + 2, (ushort)(value & 0xFFFF));
        }

        /// <summary>
        /// Read a run of consecutive 16-bit words (big-endian) into
        /// <paramref name="destination"/>; its length is the number of words read.
        /// </summary>
        /// <param name="byteAddress">
        /// Window byte address of word 0.
        /// </param>
        /// <param name="destination">
        /// Buffer to fill, one word per element.
        /// </param>
        public void ReadWords(uint byteAddress, System.Span<ushort> destination)
        {
            for (int i = 0; i < destination.Length; i++)
                destination[i] = ReadWord(byteAddress + (uint)(i * 2));
        }

        /// <summary>
        /// True when the whole byte range [byteAddress, byteAddress+byteCount)
        /// lies inside the attached window. Overflow-safe.
        /// </summary>
        /// <param name="byteAddress">
        /// First byte of the range.
        /// </param>
        /// <param name="byteCount">
        /// Number of bytes in the range.
        /// </param>
        /// <returns>
        /// True if the range is fully inside the window.
        /// </returns>
        public bool ContainsRange(uint byteAddress, uint byteCount)
            => _ram != null
               && byteAddress >= Start
               && (ulong)byteAddress + byteCount <= (ulong)Start + Size;

        /// <summary>
        /// Copy a byte range out of the window into <paramref name="destination"/>
        /// (a DMA read). The caller must have checked <see cref="ContainsRange"/>.
        /// </summary>
        /// <param name="byteAddress">
        /// Window byte address to read from.
        /// </param>
        /// <param name="destination">
        /// Buffer to fill; its length is the number of bytes read.
        /// </param>
        public void ReadBytes(uint byteAddress, Span<byte> destination)
        {
            for (int i = 0; i < destination.Length; i++)
                destination[i] = _ram!.Read(byteAddress + (uint)i);
        }

        /// <summary>
        /// Copy a byte range from <paramref name="source"/> into the window (a DMA
        /// write). The caller must have checked <see cref="ContainsRange"/>.
        /// </summary>
        /// <param name="byteAddress">
        /// Window byte address to write to.
        /// </param>
        /// <param name="source">
        /// Bytes to write; its length is the number of bytes written.
        /// </param>
        public void WriteBytes(uint byteAddress, ReadOnlySpan<byte> source)
        {
            for (int i = 0; i < source.Length; i++)
                _ram!.Write(byteAddress + (uint)i, source[i]);
        }

        /// <summary>
        /// Hardware test-and-set on a 16-bit lock word under <see cref="SyncRoot"/>:
        /// succeeds (and stores the host-internal taken marker 0xFFFF) only when
        /// the word was 0. Models the ND-5000 X5SEM.
        /// </summary>
        public bool TryTakeSemaphore(uint byteAddress)
            => TryTakeSemaphore(byteAddress, 0xFFFF);

        /// <summary>
        /// The lock a semaphore take or release holds. It is the MEMORY's lock
        /// (<see cref="RAM.TestAndSetLock"/>), not this window's
        /// <see cref="SyncRoot"/>: every ND-5000 station has a window of its own
        /// over the same memory, and the X5SEM they all take is one cell in the
        /// shared mailbox header. With a lock per window two stations could both
        /// find it free. Before a memory is attached there is nothing to share and
        /// the window's own lock serves.
        /// </summary>
        public object SemaphoreLock => _ram != null ? _ram.TestAndSetLock : SyncRoot;

        /// <summary>
        /// Hardware test-and-set on a 16-bit lock word under <see cref="SyncRoot"/>
        /// with a caller-chosen taken value: succeeds (and stores
        /// <paramref name="takenValue"/>) only when the word was 0. The NUCLEUS
        /// TSET port lock uses the real value 070000B; X5SEM uses a host-internal
        /// marker.
        /// </summary>
        /// <param name="byteAddress">
        /// Window byte address of the lock word.
        /// </param>
        /// <param name="takenValue">
        /// Value to store when the lock is acquired.
        /// </param>
        /// <returns>
        /// True if the lock was free and is now held.
        /// </returns>
        public bool TryTakeSemaphore(uint byteAddress, ushort takenValue)
        {
            lock (SemaphoreLock)
            {
                if (ReadWord(byteAddress) != 0)
                    return false;
                TryWriteWord(byteAddress, takenValue);
                return true;
            }
        }

        /// <summary>
        /// Release an in-window lock word (store 0) under <see cref="SyncRoot"/>.
        /// </summary>
        public void ReleaseSemaphore(uint byteAddress)
        {
            lock (SemaphoreLock)
            {
                TryWriteWord(byteAddress, 0);
            }
        }
    }
}
