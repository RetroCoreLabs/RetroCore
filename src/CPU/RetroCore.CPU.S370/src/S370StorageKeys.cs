//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The storage keys: one key per 2,048-byte block of main storage. Owned by the CPU and
    /// shared with anything else that touches storage (the channels will check the CAW key
    /// against the same table).
    /// </summary>
    /// <remarks>
    /// <para><b>Key layout</b> (GA22-7000-4 "Storage Key" and "Reference and Change Recording",
    /// pages 38 and 65): seven bits, held here in the low seven bits of a byte, bit 0 of the
    /// key being the most significant: bits 0-3 access-control bits, bit 4 fetch-protection
    /// bit, bit 5 reference bit, bit 6 change bit. Bits 5 and 6 exist only when dynamic
    /// address translation is installed; otherwise they are always zero
    /// (<see cref="HasReferenceAndChange"/>).</para>
    /// <para><b>Protection</b> (GA22-7000-4 "Protection Action", page 37): the keys match when
    /// the four high-order key bits equal the protection key, or the protection key is zero.
    /// A store needs a match; a fetch needs a match or fetch-protection bit 0.</para>
    /// <para><b>Start values.</b> Every key starts at zero; <see cref="Clear"/> sets them all to
    /// zero again (what a system-clear reset does, GA22-7000-4 "System-Clear Reset"). A machine
    /// that needs other start values sets them with <see cref="Set"/>.</para>
    /// </remarks>
    public sealed class S370StorageKeys
    {
        /// <summary>Bytes per key block.</summary>
        public const int BlockSize = 2048;

        /// <summary>Shift from an address to its block number.</summary>
        public const int BlockShift = 11;

        /// <summary>Fetch-protection bit (key bit 4).</summary>
        public const byte FetchProtection = 0x04;

        /// <summary>Reference bit (key bit 5).</summary>
        public const byte Reference = 0x02;

        /// <summary>Change bit (key bit 6).</summary>
        public const byte Change = 0x01;

        /// <summary>One key per block, in the low seven bits.</summary>
        private readonly byte[] _keys;

        /// <summary>
        /// Build the table for <paramref name="storageSize"/> bytes of storage.
        /// </summary>
        /// <param name="storageSize">Installed storage, a whole number of blocks.</param>
        /// <param name="hasReferenceAndChange">True when the reference and change bits exist.</param>
        public S370StorageKeys(uint storageSize, bool hasReferenceAndChange)
        {
            _keys = new byte[storageSize >> BlockShift];
            HasReferenceAndChange = hasReferenceAndChange;
        }

        /// <summary>Gets a value indicating whether key bits 5 and 6 (reference, change) exist.</summary>
        public bool HasReferenceAndChange { get; }

        /// <summary>Gets the number of blocks.</summary>
        public int BlockCount => _keys.Length;

        /// <summary>
        /// The seven-bit key of a block.
        /// </summary>
        /// <param name="block">Block number.</param>
        /// <returns>The key.</returns>
        public byte Get(int block) => _keys[block];

        /// <summary>
        /// Set the seven-bit key of a block. The reference and change bits are dropped when they
        /// do not exist (GA22-7000-4 SSK: "When dynamic address translation is not installed,
        /// bits 29 and 30 are ignored").
        /// </summary>
        /// <param name="block">Block number.</param>
        /// <param name="key">The key in the low seven bits.</param>
        public void Set(int block, byte key) =>
            _keys[block] = (byte)(key & (HasReferenceAndChange ? 0x7F : 0x7C));

        /// <summary>
        /// Clear the reference bit of a block and return the reference and change bits it had,
        /// as RESET REFERENCE BIT's condition code (GA22-7000-4 page 107: 0 neither, 1 change
        /// only, 2 reference only, 3 both). Those are key bits 5 and 6, so the code is simply the
        /// low two bits of the key.
        /// </summary>
        /// <param name="block">Block number.</param>
        /// <returns>The condition code.</returns>
        public int ResetReference(int block)
        {
            byte key = _keys[block];
            _keys[block] = (byte)(key & ~Reference);
            return key & (Reference | Change);
        }

        /// <summary>Set every key to zero.</summary>
        public void Clear() => Array.Clear(_keys);

        /// <summary>
        /// May <paramref name="length"/> bytes from <paramref name="address"/> be accessed with
        /// <paramref name="protectionKey"/>? Records reference (and change for a store) on
        /// every block when the access is allowed; records nothing when it is not (a refused
        /// store sets no change bit, GA22-7000-4 page 65).
        /// </summary>
        /// <param name="address">First byte, 24 bits, inside storage.</param>
        /// <param name="length">Bytes, at least 1; the range may wrap from the top of storage to 0.</param>
        /// <param name="protectionKey">PSW key (CPU) or CAW key (channel), 0-15.</param>
        /// <param name="store">True for a store.</param>
        /// <returns>False on a protection exception.</returns>
        public bool CheckAndRecord(uint address, uint length, int protectionKey, bool store)
        {
            if (!Check(address, length, protectionKey, store)) return false;
            int first = (int)(address >> BlockShift);
            int count = (int)((((ulong)address + length - 1) >> BlockShift) - (ulong)first) + 1;
            int blocks = _keys.Length;
            if (HasReferenceAndChange)
            {
                byte mark = store ? (byte)(Reference | Change) : Reference;
                for (int n = 0; n < count; n++) _keys[(first + n) % blocks] |= mark;
            }

            return true;
        }

        /// <summary>
        /// May the access go ahead? The protection test of <see cref="CheckAndRecord"/> without
        /// recording anything.
        /// </summary>
        /// <param name="address">First byte, inside storage.</param>
        /// <param name="length">Bytes, at least 1.</param>
        /// <param name="protectionKey">PSW or CAW key, 0-15.</param>
        /// <param name="store">True for a store.</param>
        /// <returns>False on a protection exception.</returns>
        public bool Check(uint address, uint length, int protectionKey, bool store)
        {
            if (protectionKey == 0) return true;
            int first = (int)(address >> BlockShift);
            int count = (int)((((ulong)address + length - 1) >> BlockShift) - (ulong)first) + 1;
            int blocks = _keys.Length;
            for (int n = 0; n < count; n++)
            {
                byte key = _keys[(first + n) % blocks];
                if ((key >> 3) != protectionKey && (store || (key & FetchProtection) != 0)) return false;
            }

            return true;
        }

        /// <summary>
        /// Record a reference (and change) for an access protection does not apply to:
        /// instruction fetch is checked separately, but interruption PSW swaps and later
        /// channel status stores only record (GA22-7000-4 page 65: "references ... to the CAW,
        /// CSW, or PSW locations are included").
        /// </summary>
        /// <param name="address">Any byte of the block.</param>
        /// <param name="store">True for a store.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Record(uint address, bool store)
        {
            if (!HasReferenceAndChange) return;
            _keys[address >> BlockShift] |= store ? (byte)(Reference | Change) : Reference;
        }

        /// <summary>
        /// <see cref="CheckAndRecord"/> for an access inside one block.
        /// </summary>
        /// <param name="address">An absolute address in the block, inside storage.</param>
        /// <param name="protectionKey">The protection key of the access.</param>
        /// <param name="store">True for a store.</param>
        /// <returns>False when the key does not allow the access; nothing is recorded then.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool CheckAndRecordBlock(uint address, int protectionKey, bool store)
        {
            ref byte key = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_keys), (nint)(address >> BlockShift));
            int value = key;
            if (protectionKey != 0 && (value >> 3) != protectionKey && (store || (value & FetchProtection) != 0)) return false;
            int mark = store ? Reference | Change : Reference;
            if ((value & mark) != mark && HasReferenceAndChange) key = (byte)(value | mark);
            return true;
        }
    }
}
