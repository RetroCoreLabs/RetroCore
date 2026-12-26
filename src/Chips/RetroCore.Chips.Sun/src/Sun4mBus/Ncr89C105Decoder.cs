//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Sun.Sun4mBus
{
    /// <summary>
    /// The NCR89C105 (SLAVIO) address decoder in front of its devices: it refuses a CPU access to
    /// a reserved address, or of a size its range does not take, before any device sees it.
    /// </summary>
    /// <remarks>
    /// <para><b>What it decides</b></para>
    /// "Reads or writes of reserved addresses and accesses using a size that is not valid for the
    /// selected address range will result in an SBus error acknowledgement" (NCR89C105 manual,
    /// the chip-level address map; Table 6-9). The sizes come from
    /// <see cref="Ncr89C105AddressMap.Classify(uint, int, bool)"/>. The devices behind it (the
    /// SCCs, the NVRAM, the counter/timers, the interrupt controller, the auxiliary registers)
    /// keep no size rules of their own, so the shared chip classes stay as they are.
    /// <para><b>The size of a CPU access</b></para>
    /// The bus sees a doubleword load or store (LDD, STD, their alternate, floating-point and
    /// coprocessor forms) as two word accesses. On the SBus it is one two-word burst. So when the
    /// instruction executing is a doubleword access, each of its words is decided as one 8-byte
    /// access at the doubleword's address, and both get the same answer. An instruction fetch is
    /// a word, whatever the previous instruction was.
    /// <para><b>Where it sits</b></para>
    /// The machine sets <see cref="Admits"/> as the memory space's admission check, ahead of the
    /// devices and the unmapped policy, and reports a refusal as the SBus error acknowledge.
    /// </remarks>
    public sealed class Ncr89C105Decoder
    {
        private readonly InstructionWordSource _instructionWord;
        private readonly FetchingSource _fetching;
        private readonly UserTimerModeSource _userTimerMode;

        /// <summary>
        /// Returns the word of the instruction now executing.
        /// </summary>
        /// <returns>
        /// The instruction word.
        /// </returns>
        public delegate uint InstructionWordSource();

        /// <summary>
        /// Returns whether the access being made is an instruction fetch.
        /// </summary>
        /// <returns>
        /// True during a fetch.
        /// </returns>
        public delegate bool FetchingSource();

        /// <summary>
        /// Returns whether the processor counter is configured as the user timer.
        /// </summary>
        /// <returns>
        /// True in user timer mode.
        /// </returns>
        public delegate bool UserTimerModeSource();

        /// <summary>
        /// Creates the decoder.
        /// </summary>
        /// <param name="instructionWord">
        /// The CPU's instruction now executing.
        /// </param>
        /// <param name="fetching">
        /// Whether the CPU is fetching an instruction.
        /// </param>
        /// <param name="userTimerMode">
        /// The counter/timers' user timer mode.
        /// </param>
        public Ncr89C105Decoder(InstructionWordSource instructionWord, FetchingSource fetching, UserTimerModeSource userTimerMode)
        {
            _instructionWord = instructionWord;
            _fetching = fetching;
            _userTimerMode = userTimerMode;
        }

        /// <summary>
        /// Whether the 89C105 takes a CPU access the bus is about to make.
        /// </summary>
        /// <param name="physicalAddress">
        /// The physical address of the access's first byte.
        /// </param>
        /// <param name="space">
        /// The bus memory space.
        /// </param>
        /// <param name="widthBytes">
        /// The width the bus sees: 1, 2 or 4.
        /// </param>
        /// <param name="isRead">
        /// True for a read.
        /// </param>
        /// <returns>
        /// False when the 89C105 answers with an SBus error acknowledge; true outside its map, and
        /// for every access it takes.
        /// </returns>
        public bool Admits(uint physicalAddress, int space, int widthBytes, bool isRead)
        {
            if (physicalAddress - Ncr89C105AddressMap.SlotFourBase >= Ncr89C105AddressMap.MapSize)
            {
                return true;
            }
            int width = AccessWidth(physicalAddress, widthBytes, out uint first);
            return Ncr89C105AddressMap.Classify(first, width, _userTimerMode()) != Ncr89C105AddressMap.Response.ErrorAcknowledge;
        }

        /// <summary>
        /// The size of the SBus access a bus access belongs to.
        /// </summary>
        /// <param name="physicalAddress">
        /// The physical address of the bus access.
        /// </param>
        /// <param name="widthBytes">
        /// The width the bus sees.
        /// </param>
        /// <param name="firstAddress">
        /// The address of the SBus access's first byte: the doubleword's address for a word of a
        /// doubleword access.
        /// </param>
        /// <returns>
        /// 8 for a word of a doubleword load or store; otherwise <paramref name="widthBytes"/>.
        /// </returns>
        public int AccessWidth(uint physicalAddress, int widthBytes, out uint firstAddress)
        {
            firstAddress = physicalAddress;
            if (widthBytes == 4 && !_fetching() && IsDoublewordAccess(_instructionWord()))
            {
                firstAddress = physicalAddress & ~7u;
                return 8;
            }
            return widthBytes;
        }

        /// <summary>
        /// Whether an instruction word loads or stores a doubleword (SPARC V8 appendix F: op = 3,
        /// op3 in bits 24:19).
        /// </summary>
        /// <param name="instruction">
        /// The instruction word.
        /// </param>
        /// <returns>
        /// True for LDD, LDDA, STD, STDA, LDDF, STDF, STDFQ, LDDC, STDC and STDCQ.
        /// </returns>
        public static bool IsDoublewordAccess(uint instruction)
        {
            if ((instruction >> 30) != 3)
            {
                return false;
            }
            switch ((instruction >> 19) & 0x3F)
            {
                case 0x03: // LDD
                case 0x13: // LDDA
                case 0x07: // STD
                case 0x17: // STDA
                case 0x23: // LDDF
                case 0x27: // STDF
                case 0x26: // STDFQ
                case 0x33: // LDDC
                case 0x37: // STDC
                case 0x36: // STDCQ
                    return true;
                default:
                    return false;
            }
        }
    }
}
