//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Sun
{
    /*
        The bridge's IOMMU TLB as the diagnostic registers show it, and the record of a store that
        the SBus or the EBus did not take. Both from the power-on self test of the SS10 boot PROM
        (OBP 2.25); the offsets below are those of its tests.

        IOMMU TLB (0xE058 to 0xE354): 16 entries, tags at 0x100 (bits 30:12), IOPTEs at 0x200
        (PPN 31:8, C 7, W 2, V 1). A word stored at 0x140 is compared with the 16 tags, and 0x150 has
        bit n set when entry n is equal. A page flush (0x18) clears V in the entries with that tag,
        a flush of all (0x14) in every entry. The test sets DE (control bit 1) around its accesses;
        NOT confirmed: what an access without DE does (here the same). TranslateDvma never looks in
        this TLB (see MbusSbusBridge.cs), so it only holds what software stores in it.

        A store that fails (0xFAD8 the EBus, 0xFCD8 an empty SBus slot): the processor goes on, and
        the bridge records the store and requests the level 15 interrupt, source I of the 89C105.
        AFSR: ERR 31, LE 30, TO 29 (no answer, from the SBus), BERR 28 (error, from the EBus),
        MBus size 27:25 (0 byte, 1 halfword, 2 word), S 24, module ID 23:20, ME 19, SBus size 11:9
        (0 word, 1 byte, 2 halfword), SA 16:12 = PA[4:0] on the SBus, PA[35:32] 3:0. AFAR: PA[31:0].
        The first error stays until the AFSR is written. A store the DMA2 refuses for its size
        (0x7374 to 0x7BF0) is an SBus error acknowledgment: BERR, with the SBus fields.
        ASSUMPTIONS: any store to the AFSR clears the error (the test stores 0); a later error only
        sets ME; for the EBus the SBus size and SA read 0 (the test stores a word at an address
        that ends in 0x60).
    */
    public sealed partial class MbusSbusBridge
    {
        private const int TlbEntryCount = 16;
        private const uint TlbEntryRegisters = TlbEntryCount * 4;
        private const uint OffTlbTags = 0x0100;
        private const uint OffTlbCompare = 0x0140;
        private const uint OffTlbMatch = 0x0150;
        private const uint OffTlbData = 0x0200;
        private const uint TlbTagMask = 0x7FFF_F000u;
        private const uint TlbDataMask = 0xFFFF_FF86u;

        private const uint AfsrError = 1u << 31;
        private const uint AfsrTimeout = 1u << 29;
        private const uint AfsrBusError = 1u << 28;
        private const uint AfsrSupervisor = 1u << 24;
        private const uint AfsrMultiple = 1u << 19;
        private const uint EbusSpace = 0xF;

        private readonly uint[] _tlbTags = new uint[TlbEntryCount];
        private readonly uint[] _tlbData = new uint[TlbEntryCount];
        private uint _tlbCompare;

        /// <summary>
        /// Called when the bridge's interrupt request changes.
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
        /// Records a store of the processor that no device took.
        /// </summary>
        /// <param name="physicalAddress">
        /// PA bits 31:0.
        /// </param>
        /// <param name="space">
        /// PA bits 35:32; 0xF is the EBus.
        /// </param>
        /// <param name="timedOut">
        /// Whether nothing answered (a time-out) or the device answered with an error.
        /// </param>
        /// <param name="sizeBytes">
        /// 1, 2 or 4.
        /// </param>
        /// <param name="supervisor">
        /// Whether the processor was in supervisor mode.
        /// </param>
        public void RecordFailedStore(uint physicalAddress, int space, bool timedOut, int sizeBytes, bool supervisor)
        {
            if ((_asyncFaultStatus & AfsrError) != 0)
            {
                _asyncFaultStatus |= AfsrMultiple;
                return;
            }
            uint mbusSize = sizeBytes == 4 ? 2u : (uint)sizeBytes - 1;
            uint kind = timedOut ? AfsrTimeout : AfsrBusError;
            if (space != EbusSpace)
            {
                kind |= ((sizeBytes == 4 ? 0u : (uint)sizeBytes) << 9) | ((physicalAddress & 0x1F) << 12);
            }
            _asyncFaultStatus = AfsrError | kind | (mbusSize << 25) | (supervisor ? AfsrSupervisor : 0u)
                | AfsrResetValue | (uint)space;
            _asyncFaultAddress = physicalAddress;
            InterruptChanged?.Invoke(true);
        }

        private bool TryReadTlb(uint offset, out uint value)
        {
            value = 0;
            if (offset - OffTlbTags < TlbEntryRegisters)
            {
                value = _tlbTags[(offset - OffTlbTags) >> 2];
                return true;
            }
            if (offset - OffTlbData < TlbEntryRegisters)
            {
                value = _tlbData[(offset - OffTlbData) >> 2];
                return true;
            }
            if (offset != OffTlbMatch)
            {
                return false;
            }
            for (int i = 0; i < TlbEntryCount; i++)
            {
                if (_tlbTags[i] == _tlbCompare)
                {
                    value |= 1u << i;
                }
            }
            return true;
        }

        private bool TryWriteTlb(uint offset, uint value)
        {
            if (offset - OffTlbTags < TlbEntryRegisters)
            {
                _tlbTags[(offset - OffTlbTags) >> 2] = value & TlbTagMask;
                return true;
            }
            if (offset - OffTlbData < TlbEntryRegisters)
            {
                _tlbData[(offset - OffTlbData) >> 2] = value & TlbDataMask;
                return true;
            }
            if (offset == OffTlbCompare)
            {
                _tlbCompare = value & TlbTagMask;
                return true;
            }
            return false;
        }

        private void FlushTlb(bool all, uint address)
        {
            for (int i = 0; i < TlbEntryCount; i++)
            {
                if (all || _tlbTags[i] == (address & TlbTagMask))
                {
                    _tlbData[i] &= ~IopteValid;
                }
            }
        }

        private void WriteAsyncFaultStatus(uint value)
        {
            _asyncFaultStatus = (value & ~(AfsrMidMask | AfsrErrorBits)) | AfsrResetValue;
            InterruptChanged?.Invoke(false);
        }

        private void ResetErrors()
        {
            _asyncFaultStatus = AfsrResetValue;
            _asyncFaultAddress = 0;
            InterruptChanged?.Invoke(false);
        }
    }
}
