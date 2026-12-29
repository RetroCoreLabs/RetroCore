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
          - Sun's power-on self test in the SS10 and SS20 boot PROM (OBP 2.25, "EMC/SMC Control
            Regs Tests", PROM offset 0x93E0), which says what the chip holds after power-on and
            what it keeps: enable 0x100003FC on the EMC (IMPL 1) and 0x200003FC on the SMC (IMPL
            2), so the eight bits 9:2 are set; delay (0x4) 0x20; fault status 0; video
            configuration (0xC) 0, and it keeps 0xFF00; diagnostic (0x18) 0, and it keeps 0x4FF.
          - NOT confirmed by a Sun document: the enable register keeps bit 11 besides bits 9:0; the
            delay register keeps bits 30:0; the other bits of the video configuration and
            diagnostic registers are kept as written.

        The fault status, fault address and diagnostic registers and the check bits of the memory
        are in SunEccMemoryErrors.cs. Not built, and every access throws: the register at 0x1C.
    */

    /// <summary>
    /// The register window of the SPARCstation 10 / 20 ECC memory controller (EMC / SMC) at
    /// PA 0xF_00000000: the memory enable, memory delay, fault status and video configuration
    /// registers. See the file
    /// comment for the sources and what is not built.
    /// </summary>
    public sealed partial class SunEccMemoryController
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
        private const uint OffDiagnostic = 0x18;

        // After power-on (the PROM's self test, see the file comment).
        private const uint EnablePowerOn = 0x0000_03FCu;
        private const uint DelayPowerOn = 0x0000_0020u;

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
        private uint _videoConfiguration;
        private uint _diagnostic;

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
            PowerOn();
        }

        /// <summary>
        /// The memory delay register, bits 30:0.
        /// </summary>
        public uint Delay => _delay;

        /// <summary>
        /// Puts the controller in its power-on state (see the file comment).
        /// </summary>
        /// <remarks>
        /// Called for the power coming on. What a software reset of the board (SR in the system
        /// control register) does to this chip is not known, so the machine does not call this
        /// for one.
        /// </remarks>
        public void PowerOn()
        {
            _enable = EnablePowerOn;
            _delay = DelayPowerOn;
            _videoConfiguration = 0;
            _diagnostic = 0;
            _wrongCheckBits.Clear();
            ClearFault();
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
        /// The register is not built.
        /// </exception>
        public uint ReadRegister(uint offset)
        {
            switch (offset)
            {
                case OffEnable:
                    return _identity | _enable;
                case OffDelay:
                    return _delay;
                case OffFaultStatus:
                    return _faultStatus;
                case OffFaultAddress0:
                    return _faultAddress0;
                case OffFaultAddress1:
                    return _faultAddress1;
                case OffVideoConfiguration:
                    return _videoConfiguration;
                case OffDiagnostic:
                    return _diagnostic;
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
                    return;
                case OffVideoConfiguration:
                    _videoConfiguration = value;
                    return;
                case OffDiagnostic:
                    _diagnostic = value;
                    return;
                case OffFaultStatus:
                    // Software writes 0, or the value it read (NetBSD memecc.c, "to unlock registers
                    // and clear interrupt"). ASSUMPTION: any store clears all of it.
                    ClearFault();
                    return;
                case OffFaultAddress0:
                case OffFaultAddress1:
                    // Read only.
                    return;
                default:
                    throw NotBuilt(offset, "write");
            }
        }

        private static NotSupportedException NotBuilt(uint offset, string what)
        {
            return new NotSupportedException(
                $"ECC memory controller: a {what} of offset 0x{offset:X2}; the register at 0x1C is not built.");
        }
    }
}
