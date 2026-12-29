//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Numerics;

namespace RetroCore.Chips.Sun
{
    /*
        The check bits of the SPARCstation 10 / 20 memory, and the errors they find.

        The code: 8 check bits for 64 data bits, the SEC-DED-S4ED code of Kaneda, with the equations
        Sun printed for the UltraSPARC-IIi (User's Manual, July 1999, appendix D, page 406). No
        document says that the SS10 and SS20 use the same one; the power-on self test of their boot
        PROM (OBP 2.25, offsets 0x87E0, 0x8A78 and 0x8CF8) shows it: it stores six doublewords with
        check bits 0 and expects the syndromes 0xD0, 0x85 and 0xA5, and which of the six are
        correctable; the equations give all of that.

        The registers, from the same three tests, with the bit names of SunOS memerr.h:
          - Fault status (0x8): ME 16 (more than one error), syndrome 15:8, doubleword of the burst
            7:4, UE 3, TO 2, CE 0. The first error is kept; an uncorrectable one replaces a
            correctable one, whose CE bit stays. A store to the register clears it.
          - Fault address 0 (0x10): the MBus address cycle: size 10:8 and type 7:4 of the transaction
            (MBus codes: size 0 byte to 3 doubleword and 5 for 32 bytes; type 0 write, 1 read), the
            module's ID in 31:28, and 0xFFFC000 between them.
          - Fault address 1 (0x14): the physical address.
          - Diagnostic (0x18): bit 10 stores bits 7:0 as the check bits of every write.
          - Enable (0x0): EE bit 0 switches the checking on, EI bit 1 the interrupt for a
            correctable error.

        Only a doubleword whose check bits do not fit its data is kept, so memory without errors
        costs nothing. NOT confirmed: that data is not corrected while EE is 0; that a store of less
        than a doubleword over an uncorrectable error leaves the error there; that a read the
        controller corrects does not put the right data back in memory. The table walks of the
        processor and DVMA are not checked.
    */
    public sealed partial class SunEccMemoryController
    {
        private const uint OffFaultAddress0 = 0x10;
        private const uint OffFaultAddress1 = 0x14;

        private const uint EnableChecking = 1u << 0;
        private const uint EnableCorrectableInterrupt = 1u << 1;
        private const uint DiagnosticForceCheckBits = 1u << 10;
        private const uint StatusMultiple = 1u << 16;
        private const uint StatusUncorrectable = 1u << 3;
        private const uint StatusCorrectable = 1u << 0;
        private const uint FaultAddress0Constant = 0x0FFF_C000u;

        // The check bit equations, bit 7 first (UltraSPARC-IIi User's Manual, page 406).
        private static readonly ulong[] s_checkEquations =
        {
            0x9494_8848_55BB_7B6CUL,
            0x4949_4494_BB55_7B8CUL,
            0x6161_2212_55EE_DE93UL,
            0x1616_1161_EE55_DE23UL,
            0x55BB_7B6C_9494_8848UL,
            0xBB55_7B8C_4949_4494UL,
            0x55EE_DE93_6161_2212UL,
            0xEE55_DE23_1616_1161UL,
        };

        // Doublewords whose check bits do not fit the data: physical address to check bits.
        private readonly Dictionary<uint, byte> _wrongCheckBits = new Dictionary<uint, byte>();
        private uint _faultStatus;
        private uint _faultAddress0;
        private uint _faultAddress1;

        /// <summary>
        /// Called when the interrupt request to the interrupt controller changes.
        /// </summary>
        /// <param name="active">
        /// The new level.
        /// </param>
        public delegate void InterruptChangedHandler(bool active);

        /// <summary>
        /// Raised with the new level of the interrupt request.
        /// </summary>
        public event InterruptChangedHandler? InterruptChanged;

        /// <summary>
        /// True while a memory access has to be shown to the controller: check bits are forced, or some do not fit their data.
        /// </summary>
        public bool WatchesMemory => (_diagnostic & DiagnosticForceCheckBits) != 0 || _wrongCheckBits.Count != 0;

        /// <summary>
        /// The check bits of a doubleword.
        /// </summary>
        /// <param name="data">
        /// The doubleword, big endian.
        /// </param>
        /// <returns>
        /// Check bits 7 to 0.
        /// </returns>
        public static byte CheckBits(ulong data)
        {
            int bits = 0;
            for (int i = 0; i < s_checkEquations.Length; i++)
            {
                bits = (bits << 1) | (BitOperations.PopCount(s_checkEquations[i] & data) & 1);
            }
            return (byte)bits;
        }

        /// <summary>
        /// Checks and corrects a doubleword that is read, or read before a smaller store changes it.
        /// </summary>
        /// <param name="address">
        /// The physical address of the access.
        /// </param>
        /// <param name="data">
        /// The doubleword from memory; corrected when it can be.
        /// </param>
        /// <param name="transactionBytes">
        /// The size of the MBus transaction: 1, 2, 4, 8 or 32.
        /// </param>
        /// <param name="moduleId">
        /// The MBus ID of the processor.
        /// </param>
        /// <param name="isStore">
        /// Whether the transaction is a write.
        /// </param>
        /// <param name="record">
        /// <c>false</c> for the second half of a transaction already recorded.
        /// </param>
        /// <returns>
        /// <c>false</c> when the error cannot be corrected.
        /// </returns>
        public bool Check(uint address, ref ulong data, int transactionBytes, int moduleId, bool isStore, bool record)
        {
            if ((_enable & EnableChecking) == 0 || !_wrongCheckBits.TryGetValue(address & ~7u, out byte stored))
            {
                return true;
            }
            int syndrome = CheckBits(data) ^ stored;
            bool correctable = TryCorrect(syndrome, ref data);
            if (record)
            {
                Record(address, syndrome, correctable, transactionBytes, moduleId, isStore);
            }
            return correctable;
        }

        /// <summary>
        /// Notes the check bits a store leaves in memory.
        /// </summary>
        /// <param name="address">
        /// The physical address of the store.
        /// </param>
        /// <param name="data">
        /// The doubleword after the store.
        /// </param>
        /// <param name="stillWrong">
        /// Whether the doubleword held an error the controller could not correct before it stored a part of it.
        /// </param>
        public void Stored(uint address, ulong data, bool stillWrong)
        {
            uint doubleword = address & ~7u;
            byte right = CheckBits(data);
            if ((_diagnostic & DiagnosticForceCheckBits) != 0)
            {
                byte forced = (byte)_diagnostic;
                if (forced != right)
                {
                    _wrongCheckBits[doubleword] = forced;
                    return;
                }
            }
            else if (stillWrong)
            {
                return;
            }
            _wrongCheckBits.Remove(doubleword);
        }

        // A syndrome with one bit set is a wrong check bit; one that is a column of the code is the
        // data bit of that column.
        private static bool TryCorrect(int syndrome, ref ulong data)
        {
            if (BitOperations.PopCount((uint)syndrome) <= 1)
            {
                return true;
            }
            for (int bit = 0; bit < 64; bit++)
            {
                if (CheckBits(1UL << bit) == syndrome)
                {
                    data ^= 1UL << bit;
                    return true;
                }
            }
            return false;
        }

        private void Record(uint address, int syndrome, bool correctable, int transactionBytes, int moduleId, bool isStore)
        {
            uint error = correctable ? StatusCorrectable : StatusUncorrectable;
            bool replaces = _faultStatus == 0 || (!correctable && (_faultStatus & StatusUncorrectable) == 0);
            if (!replaces)
            {
                _faultStatus |= StatusMultiple | error;
            }
            else
            {
                uint before = _faultStatus == 0 ? 0u : StatusMultiple | StatusCorrectable;
                uint inBurst = transactionBytes > 8 ? (address >> 3) & 3 : 0u;
                _faultStatus = before | error | ((uint)syndrome << 8) | (inBurst << 4);
                uint size = (uint)BitOperations.TrailingZeroCount(transactionBytes);
                _faultAddress0 = ((uint)moduleId << 28) | FaultAddress0Constant | (size << 8) | (isStore ? 0u : 0x10u);
                _faultAddress1 = address;
            }
            if (!correctable || (_enable & EnableCorrectableInterrupt) != 0)
            {
                InterruptChanged?.Invoke(true);
            }
        }

        private void ClearFault()
        {
            _faultStatus = 0;
            InterruptChanged?.Invoke(false);
        }
    }
}
