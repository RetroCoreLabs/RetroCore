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
        The ECC memory controller of the SPARCstation 10 and 20 ("eccmemctl" in OpenBoot): the
        EMC on the SS10 and the SMC on the SS20 (the mc-type property of the eccmemctl node in
        the real machines' prtconfs, kernel.org davem/prtconfs.git, files ss10 and ss20). Its
        registers are at PA 0xF_00000000, 0x20 bytes (the reg property of the same nodes).

        The Sun document that describes it, "Sun-4M System Architecture" rev 2.0 (Sun
        950-1373-01), has not been found. What is built comes from:
          - Sun's SunOS 4.1.3 sys/sun4m/memerr.h and async.h: the enable register at 0x0 (EE bit
            0, EI bit 1), the fault status register at 0x8, the fault address registers at 0x10
            and 0x14, the diagnostic register at 0x18.
          - NetBSD sys/arch/sparc/sparc/memeccreg.h: the same offsets, and VER (bits 27:24) and
            IMPL (bits 31:28) in the enable register.
          - Another emulator's model of this chip, read as a description of the hardware only
            (NOT confirmed by a Sun document, and marked so in the Sun-4m BUGS.md rows): the
            memory delay register at 0x4; the writable bits of the enable register (0x00000BFF on
            the EMC and SMC) and of the delay register (bits 30:0; bit 31 is a refresh load
            strobe that does not read back); IMPL 1 for the EMC and IMPL 2 for the SMC, VER 0;
            the fault status register reads 0 after power-on, and the enable register reads IMPL
            and VER with every other bit 0 (so ECC checking, EE, is off until software turns it
            on); the video configuration register at 0xC reads 0 after power-on and keeps the
            word written to it (no source gives its bits; no VSIMM is built, so nothing acts on
            it).

        The fault status register (0x8) records memory errors (CE, TO, UE, ME, the syndrome and
        the doubleword index; async.h, memeccreg.h). This model has no ECC check bits, so no
        error is ever recorded and the register keeps its power-on value 0. Writing 0 changes
        nothing whatever a write does; a write with any bit set throws, because whether a write
        clears the bits it names, clears all of them or stores the word is not known (NetBSD
        memecc.c writes back the value it read "to unlock registers and clear interrupt").

        What the delay register holds after power-on is not given by any source, so a read of it
        before software has written it throws instead of returning a guess. Not
        built, and every access throws: the fault address registers (0x10, 0x14: they only mean
        something after an error), the diagnostic register at 0x18 and the register at 0x1C.
    */

    /// <summary>
    /// The register window of the SPARCstation 10 / 20 ECC memory controller (EMC / SMC) at
    /// PA 0xF_00000000: the memory enable, memory delay, fault status and video configuration
    /// registers. See the file
    /// comment for the sources and what is not built.
    /// </summary>
    public sealed class SunEccMemoryController
    {
        /// <summary>
        /// The size of the register window in bytes (the reg property of the eccmemctl node).
        /// </summary>
        public const uint WindowSize = 0x20;

        // Byte offsets in the window.
        private const uint OffEnable = 0x00;
        private const uint OffDelay = 0x04;
        private const uint OffFaultStatus = 0x08;
        private const uint OffVideoConfiguration = 0x0C;

        // VER (27:24) and IMPL (31:28): read only (memeccreg.h).
        private const uint IdentityMask = 0xFF00_0000u;

        // The bits of the enable register that hold what is written: EE, EI, the eight slot bits
        // 9:2 and bit 11 (not confirmed by a Sun document; see the file comment).
        private const uint EnableWritable = 0x0000_0BFFu;

        // The delay register keeps bits 30:0 (not confirmed by a Sun document).
        private const uint DelayWritable = 0x7FFF_FFFFu;

        private readonly uint _identity;
        private uint _enable;
        private uint _delay;
        private bool _delayWritten;
        private uint _videoConfiguration;

        /// <summary>
        /// Creates the controller as it is at power-on.
        /// </summary>
        /// <param name="implementation">
        /// The IMPL field of the enable register: 1 for the EMC (SS10), 2 for the SMC (SS20).
        /// </param>
        /// <param name="version">
        /// The VER field of the enable register.
        /// </param>
        public SunEccMemoryController(int implementation, int version)
        {
            _identity = ((uint)(implementation & 0xF) << 28) | ((uint)(version & 0xF) << 24);
        }

        /// <summary>
        /// The memory delay register as last written, bits 30:0.
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// Software has not written the register since power-on.
        /// </exception>
        public uint Delay => _delayWritten
            ? _delay
            : throw new InvalidOperationException("ECC memory controller: the memory delay register has not been written since power-on.");

        /// <summary>
        /// Puts the controller in its power-on state: the enable register holds IMPL and VER only,
        /// the delay register has not been written.
        /// </summary>
        /// <remarks>
        /// Called for the power coming on. What a software reset of the board (SR in the system
        /// control register) does to this chip is not known, so the machine does not call this
        /// for one.
        /// </remarks>
        public void PowerOn()
        {
            _enable = 0;
            _delay = 0;
            _delayWritten = false;
            _videoConfiguration = 0;
        }

        /// <summary>
        /// Reads the register at <paramref name="offset"/>.
        /// </summary>
        /// <param name="offset">
        /// The byte offset in the window, a multiple of 4.
        /// </param>
        /// <returns>
        /// The register's value.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// The register is not built, or it is the delay register and software has not written it since power-on.
        /// </exception>
        public uint ReadRegister(uint offset)
        {
            switch (offset)
            {
                case OffEnable:
                    // After power-on only IMPL and VER are set (not confirmed by a Sun document).
                    return _identity | _enable;
                case OffDelay:
                    if (!_delayWritten)
                    {
                        throw new NotSupportedException(
                            "ECC memory controller: the memory delay register (0x4) was read before it was written; what it holds after power-on is not known.");
                    }
                    return _delay;
                case OffFaultStatus:
                    // No memory error is ever recorded (see the file comment).
                    return 0;
                case OffVideoConfiguration:
                    return _videoConfiguration;
                default:
                    throw NotBuilt(offset, "read");
            }
        }

        /// <summary>
        /// Writes the register at <paramref name="offset"/>.
        /// </summary>
        /// <param name="offset">
        /// The byte offset in the window, a multiple of 4.
        /// </param>
        /// <param name="value">
        /// The word written.
        /// </param>
        /// <exception cref="NotSupportedException">
        /// The register is not built.
        /// </exception>
        public void WriteRegister(uint offset, uint value)
        {
            switch (offset)
            {
                case OffEnable:
                    // IMPL and VER are read only; the rest of the word keeps the writable bits.
                    _enable = value & EnableWritable & ~IdentityMask;
                    return;
                case OffDelay:
                    _delay = value & DelayWritable;
                    _delayWritten = true;
                    return;
                case OffVideoConfiguration:
                    _videoConfiguration = value;
                    return;
                case OffFaultStatus:
                    if (value != 0)
                    {
                        throw new NotSupportedException(
                            $"ECC memory controller: 0x{value:X8} written to the fault status register (0x8); what a write with bits set does (clear those bits, clear all, or store the word) is not known.");
                    }
                    return;
                default:
                    throw NotBuilt(offset, "write");
            }
        }

        private static NotSupportedException NotBuilt(uint offset, string what)
        {
            return new NotSupportedException(
                $"ECC memory controller: a {what} of offset 0x{offset:X2}; only the enable (0x0), delay (0x4), fault status (0x8) and video configuration (0xC) registers are built (the fault address registers, the diagnostic and 0x1C registers are not).");
        }
    }
}
