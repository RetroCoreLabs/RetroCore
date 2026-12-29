//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    // ---------------------------------------------------------------------------------------------
    // Card-DRAM RAM for the HLE Ethernet II controller that LOGS ND-100-side accesses to the low
    // mailbox / monitor-postbox region (68K DRAM offsets 0x400-0x4ff). The HLE otherwise uses a plain
    // RAM, which made the host (ND-100 PIOC / ENNS0-POSU) driver's mailbox reads and writes invisible
    // - so we could not see WHETHER POSU polls the firmware-alive signature at 0x404, what value it
    // reads, or whether it clears the cell. This wrapper surfaces exactly those accesses (the 68K card
    // uses an equivalent InstrumentedRAM), so the ENNS0 startup handshake can be diagnosed.
    //
    // Only the mailbox window is logged (frame/ring traffic would flood), and only at Device log level.
    // There is no functional difference from a plain RAM - it is pure instrumentation.
    // ---------------------------------------------------------------------------------------------
    public sealed class EthIIMailboxLoggingRam : RAM
    {
        // 68K DRAM offset windows that get logged. Two ranges cover the FULL POSU startup protocol
        // (not just the simple mailbox): the semaphore command / self-test block + monitor postbox
        // (0x400 CMD_SEMAPHORE, 0x402 CMD_STATUS, 0x404 signature/PARAM1, 0x406 REQUEST, 0x408
        // SUBFUNCTION, 0x40a-0x412 postbox, 0x440 RESULT block, 0x4c0 STARTED, 0x880 STAT block,
        // 0x908 CMD_BUFFER), and the diagnostic/command staging region the driver writes at 0x10000+.
        // The card never touches 0x10000+ (its LANCE structures live at 0x70000+), so every access
        // there is the ND-100 driver - which is exactly the pre-release init/self-test phase we could
        // not see before (the HLE driver skips it, unlike the 68K).
        private const uint MAILBOX_LO = 0x400;
        private const uint MAILBOX_HI = 0xA00;
        private const uint CMDTEST_LO = 0x10000;
        private const uint CMDTEST_HI = 0x11000;

        /// <summary>
        /// Set true by the card (the HLE brain) around its OWN DeviceRAM accesses so the log shows
        /// ONLY the ND-100 driver's reads/writes. Without this, the card's own PublishBootReport /
        /// PostToHost writes (signature, STARTED, postbox counters) are indistinguishable from the
        /// driver's - they all go through Read(uint)/Write(uint) - and read as if the driver did them.
        /// This mirrors the 68K card's InstrumentedRAM.Suppress68KLogging.
        /// </summary>
        public bool SuppressCardSide;

        public EthIIMailboxLoggingRam(uint startAddress, uint length, string name)
            : base(startAddress, length, name)
        {
        }

        public override void Write(uint address, byte value)
        {
            if (!SuppressCardSide && (int)Logger.LogLevel.Device >= (int)Logger.GetLogLevel())
            {
                uint local = FilterAddress(address);
                if ((local >= MAILBOX_LO && local < MAILBOX_HI) || (local >= CMDTEST_LO && local < CMDTEST_HI))
                    Logger.Log($"[ETHHLE-MBX] ND100 W 0x{local:X5} = 0x{value:X2}", Logger.LogLevel.Device);
            }
            base.Write(address, value);
        }

        public override byte Read(uint address)
        {
            byte value = base.Read(address);
            if (!SuppressCardSide && (int)Logger.LogLevel.Device >= (int)Logger.GetLogLevel())
            {
                uint local = FilterAddress(address);
                if ((local >= MAILBOX_LO && local < MAILBOX_HI) || (local >= CMDTEST_LO && local < CMDTEST_HI))
                    Logger.Log($"[ETHHLE-MBX] ND100 R 0x{local:X5} = 0x{value:X2}", Logger.LogLevel.Device);
            }
            return value;
        }
    }
}
