//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Sun
{
    /*
        SuperSPARC (TI TMS390Z50, "Viking") store buffer, as its diagnostic alternate spaces show
        it.

        Source: "The Viking Microprocessor (T.I. TMS390Z50) User Documentation", Sun part
        800-4510-02, Revision 2.00 of November 1, 1990, section 4.12 (pages 109-113) and Table
        4-1 (page 53).

        The buffer holds 8 doubleword entries (4.12, page 109).
          - ASI 0x30, tags (4.12.7, pages 111-112), doubleword only, entry number in address bits
            5:3: SP 42, Burst 41, V 40, S 39, C 38, Size 37:36, Address 35:0; bits 63:43 read 0.
          - ASI 0x31, data (4.12.8, page 112), doubleword only, same addressing.
          - ASI 0x32, control (4.12.9, page 113), word only, address not used: SE 8 (read-only
            copy of MCNTL.SB), EM 7 (read-only, empty), ER 6 (read-only, error pending), Dptr
            5:3, Fptr 2:0.
        Hardware reset (Table 4-1): tag valid bits cleared, both pointers 0, the rest of the
        contents uninitialized; EM is set and ER cleared at reset (page 113). Page 54 says none
        of the store buffer entries change at a hardware reset; Table 4-1 is the more specific of
        the two and is followed for the valid bits.

        A store that fails stays in the buffer (4.12.5, page 110): its entry is at the drain pointer
        with V = 1, and the diagnostic spaces show that entry, the pointers, EM = 0 and ER. Where the
        bytes of a store smaller than a doubleword sit in the data is READ as their own place in the
        doubleword; the other bytes read 0, which is not said. Entries left valid when software
        switches the buffer on again are dropped here; the real buffer would send them again.

        What this model does NOT do: no other store enters the buffer. Every store reaches memory
        before the next instruction, as a buffer that drains at once would leave it, so EM reads
        1, and the pointers do not move with each store. That is exact while MCNTL.SB = 0
        (the buffer disabled: "all stores are synchronous", 4.12.6). Once SB has been set, a real
        buffer fills and drains entries and moves both pointers with every store, and how the
        entries look after a drain is not described; so after SB has been set the diagnostic
        reads stop the run instead of showing state the chip would not have. These also stop the
        run: a tag stored with V = 1, and a control store with Fptr different from Dptr (both
        would make the buffer drain entries software wrote, which the manual does not describe).
    */

    /// <summary>
    /// SuperSPARC (TMS390Z50) store buffer: the 8 tag and data entries and the control register
    /// of ASIs 0x30 to 0x32.
    /// </summary>
    /// <remarks>
    /// Viking User Documentation (Sun 800-4510-02, rev 2.00), section 4.12. See the file comment
    /// for what is built and what stops the run.
    /// </remarks>
    public sealed class SuperSparcStoreBuffer
    {
        private const int Entries = 8;

        // Tag bits, as bits of the high half (bits 63:32).
        private const uint TagHighMask = 0x7FFu;              // bits 42:32
        private const uint TagValidHigh = 1u << 8;            // bit 40

        // Control register (page 113).
        private const uint ControlStoreBufferEnabled = 1u << 8;   // SE
        private const uint ControlEmpty = 1u << 7;                // EM
        private const uint ControlErrorPending = 1u << 6;         // ER
        private const int DrainPointerShift = 3;

        private readonly uint[] _tagHigh = new uint[Entries];
        private readonly uint[] _tagLow = new uint[Entries];
        private readonly bool[] _tagHighKnown = new bool[Entries];
        private readonly bool[] _tagLowKnown = new bool[Entries];
        private readonly uint[] _data = new uint[Entries * 2];
        private readonly bool[] _dataKnown = new bool[Entries * 2];
        private int _drainPointer;
        private int _fillPointer;
        private bool _enabledSinceReset;

        // The entry of a failed store, or -1, and whether the second word of an STD is still to come.
        private int _failedEntry = -1;
        private bool _lowHalfToCome;

        /// <summary>
        /// Creates the store buffer in its power-on state.
        /// </summary>
        public SuperSparcStoreBuffer()
        {
            PowerOn();
        }

        /// <summary>
        /// Power-on: every entry undefined, then the hardware reset.
        /// </summary>
        public void PowerOn()
        {
            Array.Clear(_tagHighKnown);
            Array.Clear(_tagLowKnown);
            Array.Clear(_dataKnown);
            HardwareReset();
        }

        /// <summary>
        /// Hardware reset (Table 4-1, page 53): every tag valid bit cleared, both pointers 0.
        /// The other tag bits and the data keep whatever they held.
        /// </summary>
        public void HardwareReset()
        {
            // V is 0 after the reset. A high half that was undefined stays undefined as a whole:
            // SP, Burst, S, C, Size and Address[35:32] in it are still not known.
            for (int i = 0; i < Entries; i++)
            {
                _tagHigh[i] &= ~TagValidHigh;
            }
            _drainPointer = 0;
            _fillPointer = 0;
            _enabledSinceReset = false;
            _failedEntry = -1;
            _lowHalfToCome = false;
        }

        /// <summary>
        /// Tells the buffer the value of MCNTL.SB after an MMU control register store.
        /// </summary>
        /// <param name="enabled">
        /// MCNTL.SB.
        /// </param>
        public void OnStoreBufferEnable(bool enabled)
        {
            if (enabled)
            {
                _enabledSinceReset = true;
                if (_failedEntry >= 0)
                {
                    _tagHigh[_failedEntry] &= ~TagValidHigh;
                    _failedEntry = -1;
                }
            }
        }

        /// <summary>
        /// Keeps a store the bus answered with an error (4.12.5, page 110; the tag is Table 4.12.7, pages 111-112).
        /// </summary>
        /// <param name="address">
        /// PA bits 31:0 of the store.
        /// </param>
        /// <param name="space">
        /// PA bits 35:32.
        /// </param>
        /// <param name="sizeBytes">
        /// 1, 2, 4 or 8; the second word of an 8-byte store comes with <see cref="TryKeepLowHalf"/>.
        /// </param>
        /// <param name="value">
        /// The data, right-aligned; the word at the lower address for 8 bytes.
        /// </param>
        /// <param name="supervisor">
        /// PSR.S, the S bit of the tag.
        /// </param>
        public void KeepFailedStore(uint address, int space, int sizeBytes, uint value, bool supervisor)
        {
            int entry = _drainPointer;
            uint sizeCode = sizeBytes switch { 1 => 0u, 2 => 1u, 4 => 2u, _ => 3u };
            _tagHigh[entry] = TagValidHigh | (supervisor ? 1u << 7 : 0u) | (sizeCode << 4) | (uint)space;
            _tagLow[entry] = address;
            _tagHighKnown[entry] = true;
            _tagLowKnown[entry] = true;
            int word = (entry * 2) + (int)((address >> 2) & 1);
            _data[entry * 2] = 0;
            _data[(entry * 2) + 1] = 0;
            _dataKnown[entry * 2] = true;
            _dataKnown[(entry * 2) + 1] = true;
            _data[word] = sizeBytes >= 4 ? value : value << ((4 - sizeBytes - (int)(address & 3)) * 8);
            _fillPointer = (entry + 1) % Entries;
            _failedEntry = entry;
            _lowHalfToCome = sizeBytes == 8;
        }

        /// <summary>
        /// Whether a word is the second one of the doubleword store that just failed.
        /// </summary>
        /// <param name="address">
        /// PA bits 31:0 of the word.
        /// </param>
        /// <returns>
        /// True when it is.
        /// </returns>
        public bool WaitsForLowHalf(uint address)
        {
            return _lowHalfToCome && address == (_tagLow[_failedEntry] | 4u);
        }

        /// <summary>
        /// Takes the second word of the doubleword store that failed.
        /// </summary>
        /// <param name="address">
        /// PA bits 31:0 of the word.
        /// </param>
        /// <param name="value">
        /// The word.
        /// </param>
        /// <returns>
        /// False when no such word is waited for.
        /// </returns>
        public bool TryKeepLowHalf(uint address, uint value)
        {
            if (!WaitsForLowHalf(address))
            {
                return false;
            }
            _data[(_failedEntry * 2) + 1] = value;
            _lowHalfToCome = false;
            return true;
        }

        /// <summary>
        /// A word load from ASI 0x32, the store buffer control register (4.12.9, page 113).
        /// </summary>
        /// <param name="storeBufferEnabled">
        /// MCNTL.SB, which SE shows.
        /// </param>
        /// <param name="errorPending">
        /// Whether a data_store_error waits for PSR.ET, which ER shows.
        /// </param>
        /// <returns>
        /// SE, EM, ER, Dptr and Fptr.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// MCNTL.SB has been set since the last reset and no store has failed (see the file comment).
        /// </exception>
        public uint ReadControl(bool storeBufferEnabled, bool errorPending)
        {
            if (_failedEntry < 0)
            {
                RequireNeverEnabled(0x32, 0);
            }
            bool empty = _failedEntry < 0 || (_tagHigh[_failedEntry] & TagValidHigh) == 0;
            return (storeBufferEnabled ? ControlStoreBufferEnabled : 0u)
                | (empty ? ControlEmpty : 0u)
                | (errorPending ? ControlErrorPending : 0u)
                | ((uint)_drainPointer << DrainPointerShift)
                | (uint)_fillPointer;
        }

        /// <summary>
        /// A word store to ASI 0x32 (4.12.9, page 113): Dptr and Fptr are written; SE, EM, ER and
        /// the reserved bits are read-only.
        /// </summary>
        /// <param name="value">
        /// The value stored.
        /// </param>
        /// <exception cref="NotSupportedException">
        /// Fptr different from Dptr: the buffer would count pending stores in entries software
        /// put there, and what it then drains is not described.
        /// </exception>
        public void WriteControl(uint value)
        {
            int drain = (int)((value >> DrainPointerShift) & 7);
            int fill = (int)(value & 7);
            if (drain != fill)
            {
                throw new NotSupportedException(
                    $"SuperSPARC ASI 0x32: store buffer control 0x{value:X8} sets Fptr {fill} and Dptr {drain}; the buffer would then hold pending stores software put there, which the Viking manual (4.12.9) does not describe.");
            }
            _drainPointer = drain;
            _fillPointer = fill;
        }

        /// <summary>
        /// One 32-bit half of a doubleword load from ASI 0x30, the store buffer tags (4.12.7).
        /// </summary>
        /// <param name="address">
        /// The address: entry in bits 5:3, bit 2 = 1 for the low half.
        /// </param>
        /// <returns>
        /// That half of the tag.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// MCNTL.SB has been set since the last reset and it is not the entry of a failed store, or
        /// the half is undefined.
        /// </exception>
        public uint ReadTag(uint address)
        {
            int entry = (int)((address >> 3) & 7);
            if (entry != _failedEntry)
            {
                RequireNeverEnabled(0x30, address);
            }
            if ((address & 4) != 0)
            {
                if (!_tagLowKnown[entry])
                {
                    throw Undefined(0x30, address);
                }
                return _tagLow[entry];
            }
            if (!_tagHighKnown[entry])
            {
                throw Undefined(0x30, address);
            }
            return _tagHigh[entry];
        }

        /// <summary>
        /// One 32-bit half of a doubleword store to ASI 0x30, the store buffer tags (4.12.7).
        /// </summary>
        /// <param name="address">
        /// The address: entry in bits 5:3, bit 2 = 1 for the low half.
        /// </param>
        /// <param name="value">
        /// That half of the tag; bits 63:43 are ignored.
        /// </param>
        /// <exception cref="NotSupportedException">
        /// The tag is stored with V = 1 (see the file comment).
        /// </exception>
        public void WriteTag(uint address, uint value)
        {
            int entry = (int)((address >> 3) & 7);
            if ((address & 4) != 0)
            {
                _tagLow[entry] = value;
                _tagLowKnown[entry] = true;
                return;
            }
            uint kept = value & TagHighMask;
            if ((kept & TagValidHigh) != 0)
            {
                throw new NotSupportedException(
                    $"SuperSPARC ASI 0x30 address 0x{address:X8}: a store buffer tag stored with V = 1 (0x{value:X8}); whether the buffer then drains that entry is not described in the Viking manual (4.12.7).");
            }
            _tagHigh[entry] = kept;
            _tagHighKnown[entry] = true;
        }

        /// <summary>
        /// One 32-bit half of a doubleword load from ASI 0x31, the store buffer data (4.12.8).
        /// </summary>
        /// <param name="address">
        /// The address: entry in bits 5:3, bit 2 = 1 for the low half.
        /// </param>
        /// <returns>
        /// That half of the data.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// MCNTL.SB has been set since the last reset and it is not the entry of a failed store, or
        /// the half is undefined.
        /// </exception>
        public uint ReadData(uint address)
        {
            if ((int)((address >> 3) & 7) != _failedEntry)
            {
                RequireNeverEnabled(0x31, address);
            }
            int word = (int)((address >> 2) & 0xF);
            if (!_dataKnown[word])
            {
                throw Undefined(0x31, address);
            }
            return _data[word];
        }

        /// <summary>
        /// One 32-bit half of a doubleword store to ASI 0x31, the store buffer data (4.12.8).
        /// </summary>
        /// <param name="address">
        /// The address: entry in bits 5:3, bit 2 = 1 for the low half.
        /// </param>
        /// <param name="value">
        /// That half of the data.
        /// </param>
        public void WriteData(uint address, uint value)
        {
            int word = (int)((address >> 2) & 0xF);
            _data[word] = value;
            _dataKnown[word] = true;
        }

        private void RequireNeverEnabled(int asi, uint address)
        {
            if (_enabledSinceReset)
            {
                throw new NotSupportedException(
                    $"SuperSPARC ASI 0x{asi:X2} address 0x{address:X8}: the store buffer has been enabled (MCNTL.SB) since the last reset; this model puts no store in it, so the pointers and entries a real chip would show are not known (Viking manual 4.12).");
            }
        }

        private static NotSupportedException Undefined(int asi, uint address)
        {
            return new NotSupportedException(
                $"SuperSPARC ASI 0x{asi:X2} address 0x{address:X8}: that store buffer field has not been set since power-on, so its value is undefined on the chip (Viking manual Table 4-1).");
        }
    }
}
