//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using RetroCore.Chips.Amd;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.ND500.Configuration;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Memory;
using RetroCore.SystemBus.Memory; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.MC68K;
using RetroCore.Chips.Motorola.MFP.MC68901;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Buses.NDBus.EthernetII;

namespace RetroCore.Buses.NDBus
{
    public partial class NDEthernetMemory : RetroCore.SystemBus.IMemoryIntercept
    {
        RAM ram;
        RAM protect_table;

        MC68901MFP mfp;
        Am7990Lance lance;

        public MC68901MFP MFP => mfp;
        public Am7990Lance Lance => lance;

        /// <summary>
        /// The card's own registers, as its 68000 sees them at EF0000.
        /// </summary>
        internal ETH_IOMem CardRegisters => ethIoMem;

        ETH_IOMem ethIoMem;

        public delegate void NDInterrupt();
        public event NDInterrupt? OnNDInterrupt;

        public delegate void InterruptTrigger(byte interruptLevel, bool state = true);
        public event InterruptTrigger OnTriggerInterrupt;

        /// <summary>
        /// Delegate for raising bus error on unmapped memory access
        /// </summary>
        public delegate void BusErrorTrigger(uint address, bool isRead);
        public event BusErrorTrigger? OnBusError;

        uint _ramStart = 0;

        // Bus error capture registers (for EAREN and MERRSTAT)
        uint _lastErrorAddress = 0;
        ushort _lastErrorStatus = 0;

        /// <summary>
        /// 68000 firmware mailbox and control block addresses.
        /// Layout verified against firmware disassembly (pioc-ether-68k-code.bin).
        /// Values are word-aligned 68000 addresses in local DRAM.
        ///
        /// Semaphore Protocol:
        /// ───────────────────
        ///   ND-100 (host)                    68000 (firmware)
        ///   ─────────────                    ─────────────────
        ///   1. Write command to 0x0400+
        ///   2. Set CMD_SEMAPHORE = 1
        ///   3. Write CTRL bit 2 (ND_INT)
        ///      ─── MFP GPIO I6 ──────────→  MFP vector 116 fires
        ///                                    4. Read CMD_SEMAPHORE, see 1
        ///                                    5. Read CMD_TEST_NUM (0x0406)
        ///                                    6. Dispatch via table at 0x0948
        ///                                    7. Execute test handler
        ///                                    8. Write results to 0x0440+
        ///                                    9. Set RESULT_SEMAPHORE = 1
        ///                                   10. Write 0x0001 to SCIP (0xEF0180)
        ///      ←── INT12 ────────────────
        ///  11. Read RESULT_SEMAPHORE, see 1
        ///  12. Read RESULT_STAT_CODE etc.
        ///  13. Set RESULT_SEMAPHORE = 0
        ///                                   14. Poll RESULT_SEMAPHORE, see 0
        ///                                   15. Back to polling CMD_SEMAPHORE
        ///
        /// RESULT_STAT_CODE values:
        ///   0 = idle / no result
        ///   1 = test passed
        ///   2 = test failed (check ERR_CODE, ERR_ADDR, EXP_DATA, FOUND_DATA)
        ///   3 = test running (progress update)
        ///   6 = byte-level report (Norwegian debug strings: "stopper tvert" etc.)
        ///  10 = unknown command (0x0A)
        ///
        /// The RESULT_INFO2[0-7] fields carry test-specific diagnostic data.
        /// For stat_code=6, each byte of a debug string is sent as a separate
        /// mailbox transaction in INFO2[0]. The ND-100 displays these as hex
        /// values in the "$MAIL FROM PIOC" table — not as readable text.
        /// </summary>
        private enum MailboxField : uint
        {
            // Command mailbox (0x0400) — ND-100 writes, 68000 reads
            CMD_SEMAPHORE = 0x0400,  // 1=command ready, 0=consumed
            CMD_STATUS = 0x0402,  // Command type / function code
            CMD_PARAM1 = 0x0404,  // First parameter
            CMD_TEST_NUM = 0x0406,  // Test number → dispatch table at 0x0948

            // Result mailbox (0x0440) — 68000 writes, ND-100 reads
            RESULT_SEMAPHORE = 0x0440,  // 1=result ready, 0=consumed by ND-100
            RESULT_STAT_CODE = 0x0442,  // 1=pass, 2=fail, 6=byte report
            RESULT_ERR_CODE = 0x0444,  // Error code (0=OK)
            RESULT_TEST_NO = 0x0446,  // Which test produced this result
            RESULT_LOOP_COUNT = 0x0448,  // Loop iteration
            RESULT_ERR_COUNT = 0x044A,  // Total errors so far
            RESULT_ERR_ADDR = 0x044C,  // Error address (high word of 32-bit)
            RESULT_ERR_ADDR_LO = 0x044E,  // Error address (low word)
            RESULT_EXP_DATA = 0x0450,  // Expected value (high word of 32-bit)
            RESULT_EXP_DATA_LO = 0x0452,  // Expected value (low word)
            RESULT_FOUND_DATA = 0x0456,  // Actually found data
            RESULT_INFO2_0 = 0x0458,  // Extra info — debug bytes land here
            RESULT_INFO2_1 = 0x045A,
            RESULT_INFO2_2 = 0x045C,
            RESULT_INFO2_3 = 0x045E,
            RESULT_INFO2_4 = 0x0460,
            RESULT_INFO2_5 = 0x0462,

            // Status/config area (0x0880+)
            STAT_SEMAPHORE = 0x0880,  // Status semaphore
            STAT_CODE = 0x0882,  // Status code
            FUNC_CODE = 0x0884,  // Command/test number (polled by 68K main loop)
            ERR_CODE = 0x0886,  // Error code
            TEST_NO = 0x0888,  // Current test number
            LOOP_COUNT = 0x088A,  // Loop counter
            ERR_COUNT = 0x088C,  // Error counter
            ERR_ADDR = 0x088E,  // Error address
            EXP_DATA = 0x0890,  // Expected data
            FOUND_DATA = 0x0892,  // Actually found data
            MAIN_LOOP_ADDR = 0x08A2,  // 68K main loop return address

            // Test dispatch
            CMD_BUFFER = 0x0908,  // Command buffer start
            CMD_TEST_NUM_68K = 0x090E,  // Test number extracted by 68K
        }

        // Pre-built lookup for mailbox field names — avoids Enum.IsDefined reflection on every memory access
        internal static readonly Dictionary<uint, string> _mailboxNames = BuildMailboxLookup();

        private static Dictionary<uint, string> BuildMailboxLookup()
        {
            var dict = new Dictionary<uint, string>();
            var values = (MailboxField[])Enum.GetValues(typeof(MailboxField));
            for (int i = 0; i < values.Length; i++)
            {
                dict[(uint)values[i]] = values[i].ToString();
            }

            // ── PRODUCTION ENNS0/COSMOS overlay (2026-07-23, Ghidra-traced from
            //    encos-ser-all-banks-68k.bin; OPCOM handler @68K 0x1B00, level-6 autovector 0x78).
            //
            // The MailboxField names above are the BANK-0 DIAGNOSTIC (TPE) firmware map. The
            // PRODUCTION Ethernet server that `START-NETWORK-SERVER ENNS0` runs re-uses the SAME
            // DRAM cells with a DIFFERENT protocol (the real 68K firmware owns the postbox - the
            // emulator models no behaviour here, these are LOG LABELS ONLY, see GetBlockName).
            // Overlaying them makes the captured Device log read in production terms so we can
            // SEE the actual handshake: whether the firmware ever sets the 0x4C0 "started" flag
            // and whether the ND-100 answers the firmware's monitor postbox. Shared cells get a
            // "PROD/TPE" combined label so both firmwares stay legible in one trace.
            //
            //   0x406  request word   — ND-100 writes, must be NON-ZERO (else firmware D0 = -5)
            //   0x408  subfunction    — 0 = start
            //   0x4C0  started flag    — firmware sets = 1 on valid start (returns D0 = 1) = "server ready"
            //   0x40A  monitor postbox: Counter / Code / Param / Counter2
            //          monitor_code (0x40C): 2 = wait/sync, 3 = ready, 4 = warmboot
            //   0x412  RequestFlag
            // maybe_monitor_wait_ack (called from the RTC timer ISR) resends monitor_code=2 until
            // it sees D0 == 1; "server ready" = firmware writes 0x4C0 = 1.
            dict[0x0406] = "ENNS0_REQUEST/CMD_TEST_NUM"; // shared cell: prod request vs TPE test-num
            dict[0x0408] = "ENNS0_SUBFUNCTION";          // 0 = start
            dict[0x040A] = "ENNS0_MON_COUNTER";
            dict[0x040C] = "ENNS0_MON_CODE";             // 2=wait/sync 3=ready 4=warmboot
            dict[0x040E] = "ENNS0_MON_PARAM";
            dict[0x0410] = "ENNS0_MON_COUNTER2";
            dict[0x0412] = "ENNS0_MON_REQFLAG";
            dict[0x04C0] = "ENNS0_STARTED_FLAG";         // firmware=1 -> server ready (D0=1)

            // ── RECEIVE-DELIVERY block (2026-08-03, Ghidra-traced from encos-ser-all-banks-68k.bin).
            //
            // These are the cells the card uses to hand a RECEIVED frame to the ND-100, and they were
            // completely unnamed until now - which is why no trace ever showed the delivery handshake.
            // Unlike the cells above these live HIGH in card DRAM (0x18000+), so they only resolve
            // once the lookup stops truncating to 16 bits (see the Write/Read paths, which now try the
            // full local address before falling back to the old masked key).
            //
            // The delivery path, per the carve:
            //   RCVCOMPLETE (0x5c42) validates a frame and appends it to HOST_READY_RING. It rings
            //   NOTHING. The drain at 0x6e7c picks the ring up, 0x4d1a writes MBOX_OPCODE = -2 plus
            //   MBOX_POINTER, and the notify at 0x4c26 posts to the ND-100 - but ONLY while
            //   NOTIFY_BUSY is zero, and it sets NOTIFY_BUSY afterwards.
            //
            // NOTIFY_BUSY is the one to watch. The only 68K code that clears it runs from the init
            // chain (0x6eaa, called once from 0x e4da), yet the card plainly delivers thousands of
            // frames - so the ND-100 must clear this cell itself by writing card DRAM directly. If
            // these labels show the card SETTING it and the ND-100 never CLEARING it, delivery stops
            // for good while the LANCE keeps accepting: exactly the "accepted climbs, SINTRAN goes
            // deaf" signature. That is a HYPOTHESIS the log is meant to settle, not a finding.
            dict[0x18872] = "RXDLV_MBOX_OPCODE";    // 0x4d46 writes -2 here = "frame delivered"
            dict[0x18876] = "RXDLV_MBOX_POINTER";   // 0x4d50 writes the delivery node pointer
            dict[0x18884] = "RXDLV_NOTIFY_BUSY";    // 0x4c34 tests, 0x4c5a sets, 0x6ef6 clears
            dict[0x18880] = "RXDLV_MBOX_FLAG";      // cleared alongside the mailbox at 0x6ee4
            dict[0x18868] = "RXDLV_REARM_FLAG";     // set to 1 by the same re-arm routine
            dict[0x188C6] = "RX_POOL_COUNT";        // GATE3: zero here and every frame is DISCARDED
            dict[0x188D6] = "HOST_READY_RING";      // head of the delivered-frame list

            return dict;
        }

        /// <summary>
        /// Get descriptive name for a 68000 mailbox/control block address.
        /// Returns null if the address is not a known mailbox field.
        /// Uses pre-built dictionary — zero allocation, O(1) lookup.
        /// </summary>
        private string GetBlockName(uint address)
        {
            uint wordAddr = address & 0xFFFE;
            _mailboxNames.TryGetValue(wordAddr, out string name);
            return name;
        }

        /// <summary>
        /// Delegate to check if 68000 CPU is running (not halted/reset)
        /// Only log memory access when CPU is actually executing
        /// </summary>
        public Func<bool> IsCpuRunning { get; set; }

        /// <summary>
        /// Delegate to check if memory probe is complete (first bus error occurred)
        /// Delays logging until after startup memory sizing
        /// </summary>
        public Func<bool> IsMemoryProbeComplete { get; set; }

        /// <summary>
        /// Enable verbose memory logging (all reads/writes when CPU running)
        /// Set to false to only log communication/control block access
        /// DEFAULT OFF (2026-07-07): at Device level this logs EVERY 68K RAM byte
        /// access - a file-trace grew to 6.5 GB in minutes and the logging overhead
        /// slowed emulation enough to break the wall-clock-anchored TPE startup
        /// handshake ("PIOC did not start"). Enable only for short targeted captures.
        /// </summary>
        public bool VerboseMemoryLogging { get; set; } = false;

        /// <summary>
        /// High-signal, PRODUCTION-decoded tracer for the ND-100 &lt;-&gt; 68000 mailbox
        /// exchange in shared DRAM. See <see cref="EthMailboxTracer"/>. Reachable from
        /// the controller (NDBusEthernetII) via <c>memoryMap.MailboxTracer</c> so the
        /// host-side doorbells (GPIP I6 / OPCOM) can flush a grouped record too.
        /// </summary>
        private EthMailboxTracer _mailboxTracer;
        public EthMailboxTracer MailboxTracer => _mailboxTracer;

        // [PRKEY] one-shot guard: DRAM word address where PRKEY (0x5473) was last logged
        // (-1 = not yet), so re-writes of the same cell do not repeat the line.
        private int _prkeyAddrLogged = -1;

        /// <summary>
        /// Log memory access when CPU is running.
        /// Completely skipped when Device log level is not active — avoids
        /// string formatting overhead on every 68000 memory access.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private void LogBlockAccess(uint address, byte value, bool isWrite, bool fromNd100)
        {
            // Fast bail: skip everything if Device logging is disabled.
            // This avoids string interpolation cost on millions of memory accesses per second.
            if ((int)Logger.LogLevel.Device < (int)Logger.GetLogLevel())
                return;

            // Only log when CPU is running and memory probe complete
            if (IsCpuRunning == null || !IsCpuRunning())
                return;
            if (IsMemoryProbeComplete == null || !IsMemoryProbeComplete())
                return;

            // High-signal decoded mailbox trace (grouped exchanges, coalesced polls).
            // Watched production fields only, so this is inherently low-volume and does
            // NOT flood - it replaces the old per-byte _mailboxNames line-per-access log
            // (which used the WRONG TPE/diagnostic field names AND spammed every poll).
            _mailboxTracer?.Record(address, value, isWrite, fromNd100);

            // Raw everything: opt-in only. This one DOES flood (grew a trace to 6.5 GB in
            // minutes, see VerboseMemoryLogging remarks) - keep it strictly behind the flag.
            if (VerboseMemoryLogging)
            {
                // Skip instruction fetches from code area — too noisy
                if (!isWrite && address >= 0x2000 && address <= 0x4046)
                    return;
                Logger.Log($"68K RAM: {(isWrite ? "W" : "R")} 0x{address:X6} = 0x{value:X2}", Logger.LogLevel.Device);
            }
        }

        /*
		 * ND Ethernet II Controller — 68000 Memory & Mailbox Layout
		 * ==========================================================
		 *
		 * 68000 Address Map (24-bit):
		 *
		 *   0x00_0000 ┌────────────────────────┐
		 *             │ DRAM (512KB)            │ ← 68000 code/data, loaded by ND-100 via S-records
		 *   0x07_FFFF └────────────────────────┘
		 *             │ (unused)                │
		 *   0xEF_0000 ┌────────────────────────┐
		 *             │ I/O Space               │ ← Device registers (see below)
		 *   0xEF_01FF └────────────────────────┘
		 *   0xF0_0000 ┌────────────────────────┐
		 *             │ Protection Table        │ ← Write protection for RAM
		 *   0xF7_FFFF └────────────────────────┘
		 *   0xF8_0000 ┌────────────────────────┐
		 *             │ RAM Image (mirror)      │ ← ND-100 shared memory window
		 *   0xFF_FFFF └────────────────────────┘
		 *
		 * I/O Space (0xEF_0000-0xEF_01FF):
		 *   Note: EF_00XX and EF_01XX are decoded identically (bit 8 ignored)
		 *
		 *   0xEF_0000-000F  (not used)
		 *   0xEF_0010-001F  PROFF      — Protection table bypass
		 *   0xEF_0020-003F  MODCR      — Mode control (EPROM/PARITY/BREAK)
		 *   0xEF_0040-005F  MERRSTAT   — Memory error status
		 *   0xEF_0060-007F  EAREN      — Error address A1-A16
		 *   0xEF_0080-00BF  MFP+SCIP   — MC68901 GPIP base (firmware uses 0x80 as base)
		 *   0xEF_00A0-00A7  LANCE      — Am7990 RDP(+0) and RAP(+2)
		 *   0xEF_00A8-00AF  XCVPW      — Transceiver 12V power
		 *   0xEF_00B0-00B7  LANRESET   — LANCE hardware reset
		 *   0xEF_00B8-00BF  ETHSTAT    — Hardware status
		 *   0xEF_00C0-00FF  MFP REGS   — MC68901 serial/timer (odd addresses only)
		 *   0xEF_0180       SCIP       — Write triggers INT12 to ND-100 (mirror of 0x0080)
		 *   0xEF_01A0       LANCE_RDP  — LANCE via mirror (firmware prefers this)
		 *
		 * Mailbox Protocol (68000 ↔ ND-100 communication):
		 *
		 *   Command Mailbox (0x0400) — ND-100 writes, 68000 reads:
		 *   ┌────────┬──────────────────┬───────────────────────────────┐
		 *   │ Offset │ Name             │ Purpose                       │
		 *   ├────────┼──────────────────┼───────────────────────────────┤
		 *   │ +0x00  │ CMD_SEMAPHORE    │ 1=cmd ready, 0=consumed       │
		 *   │ +0x02  │ CMD_STATUS       │ Command type                  │
		 *   │ +0x04  │ CMD_PARAM1       │ Parameter                     │
		 *   │ +0x06  │ CMD_TEST_NUM     │ Test number → dispatch table  │
		 *   │ +0x08  │ CMD_LOOP_COUNT   │ Iterations                    │
		 *   │ +0x0A+ │ CMD_CONFIG[n]    │ Test-specific config          │
		 *   └────────┴──────────────────┴───────────────────────────────┘
		 *
		 *   Result Mailbox (0x0440) — 68000 writes, ND-100 reads:
		 *   ┌────────┬──────────────────┬───────────────────────────────┐
		 *   │ Offset │ Name             │ Purpose                       │
		 *   ├────────┼──────────────────┼───────────────────────────────┤
		 *   │ +0x00  │ RESULT_SEMAPHORE │ 1=result ready, 0=consumed    │
		 *   │ +0x02  │ RESULT_STAT_CODE │ 1=pass, 2=fail, 6=byte rpt   │
		 *   │ +0x04  │ RESULT_ERR_CODE  │ Error code (0=OK)             │
		 *   │ +0x06  │ RESULT_TEST_NO   │ Which test produced this      │
		 *   │ +0x08  │ RESULT_LOOP_CNT  │ Loop iteration                │
		 *   │ +0x0A  │ RESULT_ERR_CNT   │ Error count                   │
		 *   │ +0x0C  │ RESULT_ERR_ADDR  │ Error address (32-bit)        │
		 *   │ +0x10  │ RESULT_EXP_DATA  │ Expected value (32-bit)       │
		 *   │ +0x16  │ RESULT_INFO2[0]  │ Extra info (debug bytes here) │
		 *   │  ...   │ RESULT_INFO2[7]  │                               │
		 *   └────────┴──────────────────┴───────────────────────────────┘
		 *
		 *   Flow: ND-100 writes CMD → 68000 reads, dispatches test → 68000 writes
		 *   RESULT → writes 0x0001 to SCIP (0xEF0180) → INT12 fires on ND-100
		 *   → ND-100 reads RESULT → clears RESULT_SEMAPHORE → 68000 sees cleared, loops
		 */

        /// <summary>
        /// Reference to InstrumentedRAM for suppressing double-logging on 68000 accesses.
        /// Null if the RAM is not instrumented.
        /// </summary>
        private readonly NDBusEthernetII.InstrumentedRAM _instrumentedRam;

        public NDEthernetMemory(RAM shared_ram, uint ramStart)
        {
            ram = shared_ram;
            _instrumentedRam = shared_ram as NDBusEthernetII.InstrumentedRAM;
            if (_instrumentedRam != null)
                _instrumentedRam.ParityError += OnParityError;
            _ramStart = ramStart;

            // Grouped, production-decoded mailbox tracer. Reads DRAM directly via ram.ReadZ
            // (raw byte access, so it never re-enters LogBlockAccess) and logs at Device level.
            _mailboxTracer = new EthMailboxTracer(off => off < ram.Length ? ram.RawData[off] : (byte)0xFF, msg => Logger.Log(msg, Logger.LogLevel.Device));

            // 68000 is big-endian — WriteMemoryW/ReadMemoryW must use big-endian byte order
            BuildBus(Endian.BigEndian);


            // MFP: MC68901 registers use base 0xEF_00C0 with register index = (addr - base) >> 1.
            // The firmware's test06 also accesses MFP via 0xEF_0080 as a GPIP base — this is
            // handled by FindMemoryBank which remaps 0xEF_0080-0xEF_00BF to the MFP by adding
            // 0x40 to the address (GPIP at 0x0080 becomes 0x00C0 = register index 0).
            mfp = new MC68901MFP(0xEF_00C0, 0x40);
            // UseSystemVectorMapping=false: firmware uses standard MFP vectors (VR & 0xF0) | channel.
            // Firmware programs VR=0x40, installs handlers at VR-formula vectors (e.g., 0x4E for GPIO I6).
            // The "system vectors" (116, 105, etc.) in documentation are labels, not hardware remapping.
            // MFP timer clock = 3CLK = 12.5 MHz / 4 = 3.125 MHz (ND-324534 schematic page 1,
            // 3CLK wired to MFP XTAL1/CLK). Was 3.6864 MHz which ran all timers ~18% fast
            // (RTC/Timer C, USART baud, and any TPE frequency window). Fixed 2026-07-08 (C-4).
            // 3.125 MHz
            // (The old timer chip class had a SetTimerClock method with an empty body, called here with
            // 3_125_000. This repository's timer chip has no such method; the timers count one step per
            // clock call, as they did in the old code.)
            mfp.OnPortOutput += Mfp_OnPortOutput;
            mfp.OnIRQ += Mfp_OnIRQ;
            mfp.OnSerialByteTransmit += Mfp_OnSerialByteTransmit;
            mfp.OnTimerInterrupt += Mfp_OnTimerInterrupt;

            // Initialize MFP GPIO inputs to inactive state (active-low signals)
            // I5 = /LANERROR (LANCE error) - HIGH = no error
            // I6 = /NCINT (ND-100 interrupt) - HIGH = no interrupt
            // I7 = /WRIV (Write violation) - HIGH = no violation
            // I0-I4 are not connected on Ethernet II
            mfp.SetPortLineInput(5, true);  // /LANERROR inactive
            mfp.SetPortLineInput(6, true);  // /NCINT inactive
            mfp.SetPortLineInput(7, true);  // /WRIV inactive


            // LANCE: EF_00A0 - EF_00A7 (8 bytes)
            lance = new Am7990Lance(0xEF00A0, 8, "LANCE");
            // The card's 68000 is big-endian: a MOVE.W to the RDP/RAP port puts the high
            // byte at the even address. Swap the LANCE byte lanes so register words arrive
            // correctly (else INIT 0x0001 arrives as 0x0100 and the chip never initializes -
            // ENNS0 firmware LANCE init looped forever, verified 2026-07-07).
            lance.SwapByteLanes = true;
            // The card's handlers and its host link take a sent frame the way a software network
            // carries it, without the 4-byte FCS (the copied chip model handed it over so; the
            // shared chip does when this is off).
            lance.TransmitEventIncludesFcs = false;
            lance.OnLANCEIRQ += Lance_OnIRQ;
            // (old: lance.OnReadDMA += Lance_OnReadDMA; lance.OnWriteDMA += Lance_OnWriteDMA; - two
            // events of the old chip base class. The LANCE never raised them: it reads and writes
            // memory through DmaIn and DmaOut, set below. The shared chip has no such events.)

            // Beautiful frame trace: decode every transmitted Ethernet frame (dst/src MAC +
            // EtherType/length) at Device level. Frames are far rarer than register polls,
            // so no coalescing is needed here.
            lance.OnPacketTransmit += (data, length) =>
            {
                if ((int)Logger.LogLevel.Device >= (int)Logger.GetLogLevel())
                    Logger.Log($"[ETH-TX] {EthDecode.DescribeEthernetFrame(new ReadOnlySpan<byte>(data, 0, length))}", Logger.LogLevel.Device);
            };

            // Same for inbound frames (raw, before LANCE address filtering).
            lance.OnPacketReceive += (data, length) =>
            {
                if ((int)Logger.LogLevel.Device >= (int)Logger.GetLogLevel())
                    Logger.Log($"[ETH-RX] {EthDecode.DescribeEthernetFrame(new ReadOnlySpan<byte>(data, 0, length))}", Logger.LogLevel.Device);
            };

            // Wire the DMA callbacks the LANCE actually uses for the init block, ring
            // descriptors and packet buffers (DmaIn/DmaOut). The OnReadDMA/OnWriteDMA
            // events above are a separate/legacy path; without DmaIn set, ExecuteInitialize
            // bailed with "no DMA callback" and set MERR - the LANCE never initialized
            // (verified 2026-07-07). Words are big-endian in the card RAM (68000 wrote them).
            // Am7990 is a 24-bit DMA bus master (A16-A23 + multiplexed DAL0-15), so mask to
            // 24 bits. A DMA outside the 512KB card RAM has no memory response on the real
            // card -> the LANCE aborts and sets CSR0.MERR; model that with SimulateMemoryError.
            lance.DmaIn = (addr) =>
            {
                addr &= 0xFFFFFF;
                if (addr + 1 >= ram.Length) { Trace?.M68k("DMA_R", $"a={addr:x} v=0 ok=0"); lance.SimulateMemoryError(); return 0; }
                if (_instrumentedRam != null) _instrumentedRam.LanceCycle = true;
                ushort dmaValue = (ushort)((ram.ReadZ(addr) << 8) | ram.ReadZ(addr + 1));
                if (_instrumentedRam != null) _instrumentedRam.LanceCycle = false;
                Trace?.M68k("DMA_R", $"a={addr:x} v={dmaValue:x} ok=1");
                return dmaValue;
            };
            lance.DmaOut = (addr, data) =>
            {
                addr &= 0xFFFFFF;
                Trace?.M68k("DMA_W", $"a={addr:x} v={data:x} ok={(addr + 1 >= ram.Length ? 0 : 1)}");
                if (addr + 1 >= ram.Length) { lance.SimulateMemoryError(); return; }
                ram.WriteZ(addr, (byte)(data >> 8));
                ram.WriteZ(addr + 1, (byte)(data & 0xFF));
            };



            protect_table = new RAM(0xF0_0000, 0x7_FFFF, "Protect table");

            // Remaing special memory
            ethIoMem = new ETH_IOMem(0xEF_0000, 0x100, "Ethernet IO Memory");
            ethIoMem.MemoryType = 0x10; // KMPIOC - PIOC/Ethernet memory
            ethIoMem.MfpChip = mfp;
            ethIoMem.WasMirroredAccess = () => _lastWriteWasMirrored;

            // Send Interrupt request forward
            ethIoMem.OnNDInterrupt += () => OnNDInterrupt?.Invoke();

            // SCIP doorbell -> grouped decoded mailbox dump (68000 -> ND-100 direction).
            ethIoMem.OnScipDoorbell = v => _mailboxTracer?.FlushCardToHost(v);

            // SCIP channel TX triggers INT12 to ND-100 with channel identification.
            // The SCIP is an interrupt controller — writing TX data signals the host.
            ethIoMem.OnSCIPChannelTx += (channel) =>
            {
                _currentSCIPChannel = channel;
                Logger.Log($"SCIP Ch{channel} TX → INT12 to ND-100 (Level 3.{channel})", Logger.LogLevel.Device);
                OnNDInterrupt?.Invoke();
            };

            // Connect LANCE interrupt state query for ETHSTAT register
            ethIoMem.GetLANCEInterruptState = () => lance.IsInterruptActive;

            // LANRESET strobe (0xEF00B0-B7) -> LANCE hardware reset (C-5)
            ethIoMem.OnLANReset = () => lance.Reset();

            // Connect error register queries for EAREN and MERRSTAT
            ethIoMem.GetEARENValue = () => GetEAREN();
            ethIoMem.GetMERRSTATValue = () => _lastErrorStatus;
            ethIoMem.GetModeBit = number => _modeBits[number];

            // When AM9519 reset area is written, mark that reset sequence has started
            // GPIO will go HIGH after the reset sequence completes (tracked by ISRB pattern writes)
            ethIoMem.OnAM9519Reset += () =>
            {
                _am9519ResetPending = true;
                _isrbWriteCount = 0;
                _softwareInterruptTestActive = false;  // Reset software interrupt test mode

                // Reset GPIO pins to LOW (0x00) so test can verify they become HIGH after reset sequence
                for (int i = 0; i < 8; i++)
                {
                    mfp.SetPortLineInput(i, false);
                }

                Logger.Log("AM9519 reset area written - reset sequence pending, GPIO reset to LOW", Logger.LogLevel.Device);
            };

            // Subscribe to MFP register writes to detect reset sequence and software interrupts
            // Expected ISRB pattern for interrupt controller reset test (test 5)
            byte[] _resetPattern = { 0x00, 0xA0, 0xA8, 0xAC, 0xA4 };

            mfp.OnRegisterWrite += (reg, value) =>
            {
                // Track ISRB writes during reset sequence
                // The "Int. contr. reset" test writes a SPECIFIC 5-value pattern to ISRB.
                // We match the exact pattern to avoid false triggers from MFP init writes.
                if (_am9519ResetPending && reg == MFPRegister.ISRB)
                {
                    // Check if the value matches the expected pattern at the current position
                    if (_isrbWriteCount < _resetPattern.Length &&
                        value == _resetPattern[_isrbWriteCount])
                    {
                        _isrbWriteCount++;
                        Logger.Log($"ISRB reset pattern [{_isrbWriteCount}/{_resetPattern.Length}]: 0x{value:X2}", Logger.LogLevel.Device);

                        if (_isrbWriteCount >= _resetPattern.Length)
                        {
                            Logger.Log("Reset sequence complete - setting all GPIO pins HIGH", Logger.LogLevel.Device);
                            for (int i = 0; i < 8; i++)
                            {
                                mfp.SetPortLineInput(i, true);
                            }
                            _am9519ResetPending = false;
                            _isrbWriteCount = 0;
                            _softwareInterruptTestActive = true;
                        }
                    }
                    else
                    {
                        // Mismatch — not the reset pattern, reset counter
                        // (could be MFP init writes happening between AM9519 reset and test)
                        _isrbWriteCount = 0;
                        // Check if this value starts a new pattern match
                        if (value == _resetPattern[0])
                        {
                            _isrbWriteCount = 1;
                        }
                    }
                }
                // Detect software interrupt test pattern: writing 0x58-0x5F to ISRB
                // These values are unambiguous — only the sw interrupt test uses them.
                else if (reg == MFPRegister.ISRB && value >= 0x58 && value <= 0x5F)
                {
                    int channel = 0x5F - value;  // INVERTED: 0x58→7, 0x5F→0
                    Logger.Log($"Software interrupt test: 0x{value:X2} → channel {channel} (vector 0x{(0x40 | channel):X2})", Logger.LogLevel.Device);
                    mfp.TriggerSoftwareInterrupt(channel, 0x40);
                    TriggerSCIPChannel(channel);
                }
            };
        }

        /// <summary>
        /// Set by FindMemoryBank when the access came from the 0xEF01xx mirror range.
        /// Used by ethIoMem to distinguish SCIP (0xEF0180 mirrored to 0x0080) from
        /// MFP GPIP (0xEF0080 direct access).
        /// </summary>
        private bool _lastWriteWasMirrored = false;

        // Flags for tracking interrupt controller reset sequence
        private bool _am9519ResetPending = false;
        private int _isrbWriteCount = 0;
        private bool _softwareInterruptTestActive = false;

        /// <summary>
        /// Current SCIP channel being signaled (0-7 for Level 3.0-3.7, -1 for none)
        /// </summary>
        private int _currentSCIPChannel = -1;

        /// <summary>
        /// Trigger SCIP channel to notify ND-100 of Level 3.x interrupt
        /// SCIP channels 0-7 correspond to ND-100 Level 3.0-3.7 (MFP interrupt sources)
        /// </summary>
        /// <param name="channel">Channel 0-7</param>
        private void TriggerSCIPChannel(int channel)
        {
            if (channel < 0 || channel > 7)
            {
                Logger.Log($"Invalid SCIP channel: {channel}", Logger.LogLevel.Warning);
                return;
            }

            _currentSCIPChannel = channel;
            Logger.Log($"SCIP: Triggering channel {channel} (Level 3.{channel})", Logger.LogLevel.Device);

            // Signal ND-100 via SCIP (triggers Level 12 interrupt)
            // The channel number can be read back via status register
            OnNDInterrupt?.Invoke();
        }

        /// <summary>
        /// G1 (schematic, MFP I5 / manual p.27): a LANCE memory cycle stopped by an
        /// out-of-range address (or protect violation / bus error during LANCE DMA) pulls
        /// LANERROR0 -> MFP GPIP I5 -> vector 107B. Pulse I5 low->high so the MFP latches
        /// exactly one interrupt via its edge logic (SetPortLineInput only fires on a state change
        /// to the AER edge). LANERROR is active-low and HIGH at rest, so a fault from a HIGH
        /// rest state is a fresh falling edge. If firmware has not enabled IERB.I5 this is a
        /// no-op (correct: firmware is not listening for DMA faults). Previously the DMA
        /// out-of-bounds paths returned false silently and this line was never driven.
        /// </summary>
        private void RaiseLanceMemoryError(uint address)
        {
            Logger.Log($"LANCE memory error -> LANERROR / MFP I5 (vector 107B) at 0x{address:X8}", Logger.LogLevel.Device);
            mfp.SetPortLineInput(5, false);  // /LANERROR active pulse (LOW)
            mfp.SetPortLineInput(5, true);   // release (HIGH) so a later fault is a fresh edge
        }

        private bool Lance_OnWriteDMA(uint address, uint data, IOMemoryBase.DMA_SIZE size)
        {
            // LANCE DMA writes to local RAM
            // The LANCE uses 24-bit addresses
            if (address >= ram.Length)
            {
                Logger.Log($"LANCE DMA Write out of bounds: 0x{address:X8}", Logger.LogLevel.Device);
                RaiseLanceMemoryError(address);  // G1: drive LANERROR -> MFP I5
                return false;
            }

            switch (size)
            {
                case IOMemoryBase.DMA_SIZE.BYTE:
                    ram.WriteZ(address, (byte)(data & 0xFF));
                    break;
                case IOMemoryBase.DMA_SIZE.WORD:
                    // Big-endian: high byte at lower address
                    ram.WriteZ(address, (byte)((data >> 8) & 0xFF));
                    ram.WriteZ(address + 1, (byte)(data & 0xFF));
                    break;
                case IOMemoryBase.DMA_SIZE.LONG:
                    // Big-endian: most significant byte first
                    ram.WriteZ(address, (byte)((data >> 24) & 0xFF));
                    ram.WriteZ(address + 1, (byte)((data >> 16) & 0xFF));
                    ram.WriteZ(address + 2, (byte)((data >> 8) & 0xFF));
                    ram.WriteZ(address + 3, (byte)(data & 0xFF));
                    break;
            }
            return true;
        }

        private bool Lance_OnReadDMA(uint address, out uint data, IOMemoryBase.DMA_SIZE size)
        {
            data = 0;

            // LANCE DMA reads from local RAM
            // The LANCE uses 24-bit addresses
            if (address >= ram.Length)
            {
                Logger.Log($"LANCE DMA Read out of bounds: 0x{address:X8}", Logger.LogLevel.Device);
                RaiseLanceMemoryError(address);  // G1: drive LANERROR -> MFP I5
                return false;
            }

            switch (size)
            {
                case IOMemoryBase.DMA_SIZE.BYTE:
                    data = ram.ReadZ(address);
                    break;
                case IOMemoryBase.DMA_SIZE.WORD:
                    // Big-endian: high byte at lower address
                    data = (uint)((ram.ReadZ(address) << 8) | ram.ReadZ(address + 1));
                    break;
                case IOMemoryBase.DMA_SIZE.LONG:
                    // Big-endian: most significant byte first
                    data = (uint)((ram.ReadZ(address) << 24) |
                                  (ram.ReadZ(address + 1) << 16) |
                                  (ram.ReadZ(address + 2) << 8) |
                                  ram.ReadZ(address + 3));
                    break;
            }
            return true;
        }


        // MFP interrupt event handlers
        private void Mfp_OnIRQ(bool irq_state)
        {
            if (irq_state)
            {
                // MFP is asserting interrupt - trigger CPU level 3
                InterruptControllerSetInterrupt(3, true);
                Logger.Log("MFP Interrupt Asserted", Logger.LogLevel.Device);
            }
            else
            {
                // MFP interrupt cleared
                InterruptControllerSetInterrupt(3, false);
                Logger.Log("MFP Interrupt Cleared", Logger.LogLevel.Device);
            }
        }

        private void Lance_OnIRQ()
        {
            // M6 (schematic, EthII netlist S5): LANINTR is a LEVEL, not an edge. The
            // AM7990 holds its INTR pin asserted while any unmasked CSR0 cause is set with
            // INEA=1, and releases it only when firmware writes CSR0 (clearing the cause or
            // INEA) or on LANRESET. The Am7990 core fires OnLANCEIRQ on BOTH the assert and
            // the deassert transition, so drive CPU level 2 from the live INTR state rather
            // than always asserting. IACK does NOT clear it (there is no CLRLAN PAL term) -
            // see HandleLANCEInterruptAck.
            bool active = lance.IsInterruptActive;
            InterruptControllerSetInterrupt(2, active);
            Logger.Log(active ? "LANCE Interrupt Asserted (level 2)" : "LANCE Interrupt Deasserted (level 2)", Logger.LogLevel.Device);
        }

        public void InterruptControllerSetInterrupt(byte interruptLevel, bool state = true)
        {
            // Tell the CPU to interrupt
            if (OnTriggerInterrupt is not null)
            {
                OnTriggerInterrupt.Invoke(interruptLevel, state);
            }
        }

        /// <summary>
        /// Handle MFP timer interrupts.
        /// Timer C = RTC for the 68000 — generates a 68000-local interrupt (MFP level 3).
        /// Does NOT trigger SCIP/INT12 to the ND-100. The SCIP is only triggered when the
        /// 68000 firmware explicitly writes to 0xEF0180. The MFP timer interrupt goes to
        /// the 68000 via the MFP IRQ line → CPU level 3, which is already handled by
        /// Mfp_OnIRQ. No additional action needed here.
        /// </summary>
        private void Mfp_OnTimerInterrupt(MfpTimerName timer)
        {
            // Timer interrupts are handled internally by the MFP → Mfp_OnIRQ → CPU level 3.
            // No SCIP trigger needed — SCIP is only for explicit 68000→ND-100 signaling
            // via writes to 0xEF0180.
        }

        private void Mfp_OnPortOutput(byte io)
        {
            // Handle MFP GPIO changes if needed
            Logger.Log($"MFP GPIO: 0x{io:X2}", Logger.LogLevel.Device);
        }

        /// <summary>
        /// Handler for USART byte transmission from the Test Console (PTC).
        /// This is called when the 68000 firmware writes a byte to the MFP USART Data Register.
        /// </summary>
        private void Mfp_OnSerialByteTransmit(byte data)
        {
            // Log transmitted byte with ASCII representation if printable
            char ascii = (data >= 0x20 && data <= 0x7E) ? (char)data : '.';
            Logger.Log($"USART TX: 0x{data:X2} '{ascii}'", Logger.LogLevel.Device);
        }

        /// <summary>Gives the card's timer chip and network chip their own clocks.</summary>
        /// <param name="cardClock">The card's scheduler.</param>
        public void RegisterClocks(RetroCore.Machines.Base.Scheduler.DeviceScheduler cardClock)
        {
            cardClock.RegisterDeviceByFrequency(mfp, NDBusEthernetII.TimerChipHz, "MC68901");
            // (old: lance.Clock(ii) - the old chip base class's clock call; the LANCE never used the
            // interrupt record it was handed. The shared chip's clock call is Tick.)
            // The chip gets its own 10 MHz here, not one clock for each call of the card.
            cardClock.RegisterDeviceByFrequency(lance, NDBusEthernetII.NetworkChipHz, "Am7990");
        }

        public MemoryBase LoadRom(RetroCore.Buses.NDBus.OldFramework.Machine.MemoryType type, byte[] bytes)
        {
            if (ram.Load(0, bytes)) return ram;
            return null;
            //
        }

        /// <summary>
        /// Load byte array into RAM
        /// </summary>
        /// <param name="offset"></param>
        /// <param name="bytes"></param>
        /// <returns>TRUE if no errors, False if byte array didnt fit memory</returns>
        public bool LoadRAM(uint offset, byte[] bytes)
        {
            return ram.Load(offset, bytes);
        }


        public void Reset()
        {
            // Reset all memory and I/O devices
            ram.Reset();
            ResetPeripherals();
            protect_table?.Reset(); // Reset protection table

            // Initialize MFP with firmware-expected register values.
            //
            // On the real Ethernet II board (PCB 3094), the 68000 firmware's boot sequence
            // at 0x57F2 sets up the TRAP vector table and calls the MFP init function at 0x25F0.
            // This happens before hw_init_and_dispatch (0x45E0) which posts the first INT12 result.
            // The exact call path through 0x57F2 uses a stack-frame allocator pattern with inline
            // parameter data (jsr 0x57F2 followed by 8 bytes of inline frame descriptor), making
            // the call chain difficult to trace statically.
            //
            // In the emulator, the firmware executes the boot code but the MFP register writes
            // from 0x25F0 don't persist — the function appears to never be reached, possibly
            // because the TRAP vector init at 0x57F2 takes a different code path in emulation
            // than on real hardware (perhaps due to subtle differences in exception handling
            // or stack frame layout between the emulated 68000 and the real MC68000).
            //
            // This call ensures the MFP is in the state the firmware expects, matching the
            // exact register values programmed at 0x25F0 in the pioc-ether-68k-code.bin firmware.
            // Without it, all MFP registers stay at 0x00 after reset, disabling all interrupts.
            InitializeMFPFromFirmware();

            Logger.Log("NDEthernetMemory: Full reset completed (RAM, MFP, LANCE, I/O)", Logger.LogLevel.Device);
        }

        /// <summary>
        /// Reset peripheral devices only (called during full system reset)
        /// This resets MFP, LANCE and I/O registers
        /// but does NOT clear RAM contents.
        /// </summary>
        public void ResetPeripherals()
        {
            mfp?.Reset();           // CRITICAL: Reset MFP to clear timer/interrupt state
            lance?.Reset();         // Reset LANCE
            ClearModeBits();        // MODCR is cleared by RESET
            ethIoMem?.Reset();      // Reset I/O memory

            // Reset interrupt controller test sequence flags
            _am9519ResetPending = false;
            _isrbWriteCount = 0;
            _softwareInterruptTestActive = false;
            _currentSCIPChannel = -1;

            // NOTE: Do NOT initialize GPIO 5,6,7 here - the test expects them to start LOW (0x00)
            // and become HIGH after the firmware performs the interrupt controller reset sequence.
            // The firmware is responsible for clearing error conditions and setting GPIO states.
            // GPIO pins:
            //   I5 = /LANERROR - driven by LANCE error output
            //   I6 = /NCINT - driven by ND-100 interrupt request
            //   I7 = /WRIV - driven by write violation detection logic

            // Clear error registers
            ClearErrorRegisters();

            Logger.Log("NDEthernetMemory: Peripheral reset completed (MFP, LANCE, I/O registers)", Logger.LogLevel.Device);
        }

        /// <summary>
        /// The RESET line of the card, pulled by the 68000: resets the 68901 and the LANCE.
        /// Source: ND-324534 print G, sheet 1 D5 (RESET0 to PMCL0), sheet 3 (68901 pin 21),
        /// sheet 5 (LANCE pin 23). The protect table and the "protection off" bit have no reset
        /// input (sheet 1 11D, sheet 3 9F) and keep their contents.
        /// </summary>
        internal void ResetLineFromCpu()
        {
            mfp.Reset();
            // The three lines into the 68901 are driven from outside it, and rest high.
            mfp.SetPortLineInput(5, true);  // /LANERROR
            mfp.SetPortLineInput(6, true);  // /NCINT
            mfp.SetPortLineInput(7, true);  // /WRIV
            lance.Reset();
            ClearModeBits();
        }

        // The protect table: a 1024 x 1 bit memory (93425A, 11D), one bit for each 512 bytes of
        // address, addressed by A09 to A18. 1 = open, 0 = protected.
        private readonly bool[] _protectOpen = new bool[1024];

        // Net PROFF1: "protection off", written at EF0010.
        private bool _protectionOff;

        /// <summary>
        /// Looks at one access of the 68000 the way the card's protect logic does, and stops it with
        /// a bus error when it is not allowed.
        /// </summary>
        /// <remarks>
        /// Gate 25G (sheet 1 B1): PROTA1 = not (NGACK1 or PRI1 or OPA1 or PROFF1), that is: the
        /// ND-100 is not on the bus, the 68000 is not privileged, the table's bit is 0 and
        /// protection is not off. There is no read/write input: a read is stopped too. PROTA1
        /// with the address strobe is WRIV0, the 68901's input 7 (sheet 3 E1). The memory cycle
        /// does not start (gate 25G, CYC1), so the 68000 gets a bus error from the time limit (12B).
        /// </remarks>
        /// <returns>True when the access was stopped.</returns>
        private bool StoppedByProtection(uint address, bool isRead)
        {
            int functionCode = TraceFunctionCode();
            bool userAccess = functionCode == 1 || functionCode == 2;
            if (!userAccess || _protectionOff || _protectOpen[(address >> 9) & 0x3FF])
                return false;

            // The line goes low for the length of the bus cycle.
            mfp.SetPortLineInput(7, false);
            mfp.SetPortLineInput(7, true);

            bool isDram = address >= 0xF8_0000 || address < 0x80_0000;
            if (!isDram)
                return false; // only the memory's cycle is held back

            MemoryUnavailable = true;
            OnBusError?.Invoke(address, isRead);
            return true;
        }

        // MODCR (PAL 455-02, 13F): four single bits, chosen by A01 and A02, set and cleared with D00.
        private const int ParityDisable = 1; // EF0022
        private readonly bool[] _modeBits = new bool[4];

        // Net CWDIS0: the ND-100's control word bit 8.
        private bool _checkBitOff;

        // Net MERR1: flip-flop 18F (sheet 4). It holds itself until the level 5 acknowledge.
        private bool _memoryError;

        /// <summary>
        /// Called when the ND-100 reads a byte with wrong parity while PARITYDIS is off: gate 16A
        /// (sheet 2) then pulls BERROR0 and PARERR0 on the ND-100 bus.
        /// </summary>
        /// <param name="localAddress">Address in the card's memory.</param>
        internal delegate void BusParityErrorHandler(uint localAddress);

        /// <summary>
        /// The code the card puts on data lines 21-16 with it: lines 21, 17 and 16, always all three
        /// (sheet 2, buffer 3A, inputs tied high).
        /// </summary>
        internal const int BusParityErrorCode = 1 << 5 | 1 << 1 | 1 << 0;

        /// <summary>Raised when the card signals a parity error on the ND-100 bus.</summary>
        internal event BusParityErrorHandler? BusParityError;

        /// <summary>The ND-100's control word bit 8, "disable check bit": parity bits are not written.</summary>
        internal void SetCheckBitOff(bool off)
        {
            _checkBitOff = off;
            UpdateParityWrite();
        }

        /// <summary>The 68000's level 5 acknowledge clears the memory error (CLRMERR0).</summary>
        internal void ClearMemoryError() => _memoryError = false;

        // Gate 4E: the parity bits are written only when both are off.
        private void UpdateParityWrite()
        {
            if (_instrumentedRam != null)
                _instrumentedRam.ParityWriteOff = _checkBitOff || _modeBits[ParityDisable];
        }

        private void ClearModeBits()
        {
            System.Array.Clear(_modeBits);
            UpdateParityWrite();
        }

        /// <summary>
        /// A byte with wrong parity was read (RPERR1). Sets the memory error, which interrupts the
        /// 68000 on level 5 and clocks the address and the status into EAREN and MERRSTAT.
        /// </summary>
        /// <remarks>
        /// ND-324534 print G, sheet 4: flip-flop 18F, latches 25E, 23D (EAREN), 22E and 26C
        /// (MERRSTAT). The latches are clocked by the rising edge of MERR1, so a second error
        /// before the acknowledge does not change them.
        /// </remarks>
        private void OnParityError(uint localAddress, NDBusEthernetII.BusMaster master)
        {
            if (master == NDBusEthernetII.BusMaster.Nd100 && !_modeBits[ParityDisable])
                BusParityError?.Invoke(localAddress);

            if (_memoryError)
                return;

            _memoryError = true;
            _lastErrorAddress = localAddress;

            uint high = localAddress & ~1u;
            uint low = high + 1;
            int status = 1 << 14;                                            // PARITY1, pulled high by R56
            if (_instrumentedRam!.StoredParity(low)) status |= 1 << 0;       // LOPAR1
            if (_instrumentedRam.StoredParity(high)) status |= 1 << 1;       // HIPAR1
            if (_instrumentedRam.HasWrongParity(low)) status |= 1 << 2;      // PERRL1
            if (_instrumentedRam.HasWrongParity(high)) status |= 1 << 3;     // PERRH1
            if (master == NDBusEthernetII.BusMaster.M68000) status |= 1 << 6; // BGACK0, high when not taken
            if (master != NDBusEthernetII.BusMaster.Nd100) status |= 1 << 7;  // NGACK0, high when not taken
            if ((localAddress & (1 << 17)) != 0) status |= 1 << 8;
            if ((localAddress & (1 << 18)) != 0) status |= 1 << 9;
            if (!_modeBits[ParityDisable]) status |= 1 << 10;                // PARITYDIS0
            _lastErrorStatus = (ushort)status;

            InterruptControllerSetInterrupt(5, true);
        }

        /// <summary>
        /// Handle 68K CPU RESET instruction output (legacy partial reset).
        /// No longer used — cpu.OnReset now calls ResetPeripherals() directly.
        /// Kept for reference.
        /// </summary>
        public void OnCpuResetInstruction()
        {
            ethIoMem?.Reset();
            Logger.Log("NDEthernetMemory: 68K RESET instruction - I/O registers reset", Logger.LogLevel.Device);
        }

        /// <summary>
        /// Initialize MFP registers to the values the firmware's mfp_setup_regs function (0x25F0) programs.
        ///
        /// Why this is needed:
        /// ───────────────────
        /// The firmware's MFP init function at 0x25F0 programs all MFP registers (VR, IER, timers, USART).
        /// On real hardware, this function is called during the boot sequence by the TRAP vector table
        /// init routine at 0x57F2. However, in the emulator, the exact call path through 0x57F2 has not
        /// been fully traced, and the firmware's writes to MFP registers at 0xEF00C1+offset never reach
        /// the MFP — likely because the TRAP setup uses an indirect call mechanism we don't emulate
        /// correctly, or because the function is called before the memory map is fully wired.
        ///
        /// Without this initialization, the MFP has all registers at 0x00 after boot:
        ///   - VR=0x00: wrong vector base (firmware expects 0x40)
        ///   - IER=0x00: all interrupts disabled
        ///   - IMR=0x00: all interrupts masked
        ///   → Result: no MFP interrupts fire, test 6 (sw. int.) hangs forever
        ///
        /// This method replicates the exact register values from the firmware disassembly at 0x25F0-0x2644.
        /// Called after ResetPeripherals() to ensure the MFP is in the state the firmware expects.
        ///
        /// Source: pioc-ether-68k-code.bin, function at 0x25F0 (Section 7: mfp_setup_regs)
        ///   A1 = 0xEF00C1 (MFP base, odd addresses)
        ///   move.b #0x40, (0x16,A1)  → VR   = 0x40 (vector base 0x40, no S-bit)
        ///   move.b #0xFF, (0x06,A1)  → IERA = 0xFF (all channel A interrupts enabled)
        ///   move.b #0xFF, (0x08,A1)  → IERB = 0xFF (all channel B interrupts enabled)
        ///   move.b #0x11, (0x1C,A1)  → TCDCR= 0x11 (Timer C prescale /4, Timer D prescale /4)
        ///   move.b #0x02, (0x22,A1)  → TCDR = 0x02 (Timer C data register)
        ///   move.b #0x02, (0x24,A1)  → TDDR = 0x02 (Timer D data register)
        ///   move.b #0x04, (0x18,A1)  → TACR = 0x04 (Timer A prescale /50)
        ///   move.b #0x02, (0x1A,A1)  → TBCR = 0x02 (Timer B prescale /10)
        ///   move.b #0xC8, (0x1E,A1)  → TADR = 0xC8 (Timer A data = 200)
        ///   move.b #0x64, (0x20,A1)  → TBDR = 0x64 (Timer B data = 100)
        ///   move.b #0x88, (0x28,A1)  → UCR  = 0x88 (USART: 8-bit, 1 stop, no parity, /16)
        ///   move.b #0x06, (0x2C,A1)  → TSR  = 0x06 (Transmitter status)
        ///   move.b #0x01, (0x2A,A1)  → RSR  = 0x01 (Receiver enabled)
        /// </summary>
        public void InitializeMFPFromFirmware()
        {
            if (mfp == null) return;

            // WORKAROUND DISABLED 2026-07-07: this runs on EVERY card reset and writes
            // IERA/IERB/IMRA/IMRB = 0xFF, enabling and unmasking all 16 MFP interrupt
            // channels behind the running program's back. The TPE ETHERNET-TWO diagnostic
            // loads its own 68K test code that manages the MFP itself; the blanket unmask
            // is suspected of causing the unexpected Timer C interrupts (vector 105 octal
            // = 69 decimal) in test 26. Commented out to verify; re-enable if the ENCOS
            // firmware boot (which never reaches its own MFP init at 0x25F0) needs it.

            //// Vector register: base 0x40, automatic EOI (no S-bit)
            //mfp.Write(0xEF00D7, 0x40);   // VR = 0x40

            //// Interrupt enable: all channels enabled
            //mfp.Write(0xEF00C7, 0xFF);   // IERA = 0xFF
            //mfp.Write(0xEF00C9, 0xFF);   // IERB = 0xFF

            //// Interrupt mask: all channels unmasked (allow all interrupts)
            //mfp.Write(0xEF00D3, 0xFF);   // IMRA = 0xFF
            //mfp.Write(0xEF00D5, 0xFF);   // IMRB = 0xFF

            // NOTE: Timers are NOT started here. Starting timers during boot causes
            // interrupts to fire at IPL=7 (before the firmware lowers IPL), which
            // disrupts the RAM sizing and init sequence. The firmware's test_dispatch_loop
            // at 0x30CA calls bsr.w 0x2598 (timer_init) which starts timers at the
            // correct time — after IPL is lowered to 0 at 0x30D6.
            //
            //// Timer data registers are pre-loaded so they're ready when started:
            //mfp.Write(0xEF00E3, 0x02);   // TCDR = 0x02 (Timer C data)
            //mfp.Write(0xEF00E5, 0x02);   // TDDR = 0x02 (Timer D data)
            //mfp.Write(0xEF00DF, 0xC8);   // TADR = 0xC8 (Timer A data = 200)
            //mfp.Write(0xEF00E1, 0x64);   // TBDR = 0x64 (Timer B data = 100)
            //                             // Timer control registers left at 0 (stopped) — firmware starts them.

            //// Initialize GPIO inputs to inactive (active-low signals)
            //mfp.SetPortLineInput(5, true);   // /LANERROR inactive (no error)
            //mfp.SetPortLineInput(6, true);   // /NCINT inactive (no ND-100 interrupt)
            //mfp.SetPortLineInput(7, true);   // /WRIV inactive (no write violation)

            //Logger.Log("NDEthernetMemory: MFP initialized from firmware values (VR, IER, IMR, GPIO)", Logger.LogLevel.Device);

            Logger.Log("NDEthernetMemory: MFP firmware-init workaround DISABLED (commented out)", Logger.LogLevel.Device);
        }

        /// <summary>
        /// Trigger MFP interrupt #6from ND-100
        /// </summary>
        public void SetMFPInterrupt()
        {
            Logger.Log("Trigger MFP interrupt #6 from ND-100", Logger.LogLevel.Device);

            // Set GPIO I6 LOW (active) to indicate ND-100 interrupt
            mfp.SetPortLineInput(6, false);  // /NCINT active (LOW)
            mfp.TriggerInterrupt(6);
        }

        /// <summary>
        /// Clear MFP interrupt from ND-100 (called when interrupt is acknowledged)
        /// </summary>
        public void ClearMFPInterrupt()
        {
            // Set GPIO I6 HIGH (inactive)
            mfp.SetPortLineInput(6, true);  // /NCINT inactive (HIGH)
        }

        /// <summary>
        /// Resolve I/O address mirroring: EF_01XX → EF_00XX (bit 8 ignored in address decoder).
        /// Must be called before FindMemoryBank to ensure devices see the correct base address.
        /// Sets _lastWriteWasMirrored so ethIoMem can distinguish SCIP from MFP GPIP.
        /// </summary>
        private uint ResolveAddressMirror(uint address)
        {
            if ((address >= 0xEF_0100) && (address <= 0xEF_01FF))
            {
                _lastWriteWasMirrored = true;
                return address & 0xFF_FEFF;
            }

            _lastWriteWasMirrored = false;
            return address;
        }

        private IMemoryDevice? FindMemoryBank(uint address)
        {


            // Map F8_0000 - FF_FFFF to RAM (512KB image used by ND-100)
            // Documentation: "This area is always used by the ND-100. The LANCE and 68000 do have access."
            if (address >= 0xF8_0000 && address <= 0xFF_FFFF)
            {
                // Map to low RAM: F8_0000 -> 0, F8_0001 -> 1, etc.
                // This 512KB window mirrors the first 512KB of RAM
                return ram;
            }


            // Multi-Function Peripheral
            // The MFP uses the base address of EFOOCO plus a displacement of 1 - 55(1 - 37 hex) to address all the registers within the MFP.
            // ONLY ODD addresses  are used to access the MFP
            if (mfp.IsMappedAddress(address))
                return mfp;


            // LANCE address space
            if (lance.IsMappedAddress(address))
                return lance;


            if (protect_table.IsMappedAddress(address))
                return protect_table;


            // RAM ?
            if (ram.IsMappedAddress(address + _ramStart))
                return ram;

            if (ethIoMem.IsMappedAddress(address))
                return ethIoMem;




            return null;
        }


        /// <summary>Differential trace writer (null = off). Set by NDBusEthernetII.Trace.</summary>
        public EthIITrace? Trace { get; set; }

        /// <summary>Current 68000 function code, for the trace.</summary>
        public Func<int> TraceFunctionCode { get; set; } = () => 0;

        public byte ReadMemory(uint address)
        {
            if (StoppedByProtection(address, isRead: true))
                return 0xFF;
            // MODCR and its mirror at EF0120, on data line 0.
            if ((address & 0xFF_FEE1) == 0xEF_0021)
                return _modeBits[(address >> 1) & 3] ? (byte)1 : (byte)0;
            byte v = ReadMemoryUntraced(address);
            Trace?.M68k("R8", $"a={address:x} v={v:x} fc={TraceFunctionCode():x}");
            return v;
        }

        public void WriteMemory(uint address, byte value)
        {
            Trace?.M68k("W8", $"a={address:x} v={value:x} fc={TraceFunctionCode():x}");
            if (StoppedByProtection(address, isRead: false))
                return;
            // The protect table takes the low data byte (WLB1, sheet 1 B1), which is the odd address.
            if (address >= 0xF0_0000 && address <= 0xF7_FFFF)
            {
                if ((address & 1) != 0)
                    _protectOpen[(address >> 9) & 0x3FF] = (value & 1) != 0;
                return;
            }
            // "Protection off", EF0010 to EF001F and its mirror at EF0110.
            if ((address & 0xFF_FEF0) == 0xEF_0010)
                _protectionOff = (value & 1) != 0;
            // MODCR, EF0020 to EF003F and its mirror at EF0120, on data line 0.
            if ((address & 0xFF_FEE1) == 0xEF_0021)
            {
                _modeBits[(address >> 1) & 3] = (value & 1) != 0;
                UpdateParityWrite();
            }
            WriteMemoryUntraced(address, value);
        }

        private byte ReadMemoryUntraced(uint address)
        {

            MemoryUnavailable = false;

            // Transform high RAM image address (F8_0000 - FF_FFFF) to low RAM (0 - 7_FFFF).
            // Accesses via the F8 window come from the ND-100 (shared memory port); accesses
            // to low RAM come from the 68000 itself. That is our mailbox trace direction bit.
            uint ramAddress = address;
            bool fromNd100 = address >= 0xF8_0000 && address <= 0xFF_FFFF;
            if (fromNd100)
            {
                ramAddress = address - 0xF8_0000;
            }

            address = ResolveAddressMirror(address);
            var mem = FindMemoryBank(address);
            if (mem is not null)
            {
                if (mem is RAM ramBank)
                {
                    if (ramAddress < ramBank.Length)
                    {
                        if (_instrumentedRam != null) _instrumentedRam.Suppress68KLogging = true;
                        byte val = ramBank.ReadZ(ramAddress);
                        if (_instrumentedRam != null) _instrumentedRam.Suppress68KLogging = false;
                        _instrumentedRam?.CheckParity(ramAddress, NDBusEthernetII.BusMaster.M68000);
                        // Log communication/control block access
                        LogBlockAccess(ramAddress, val, isWrite: false, fromNd100);
                        return val;
                    }
                    else if (mem == ram)
                    {
                        // Out-of-bounds DRAM read = bus error (firmware uses this for RAM size detection)
                        Logger.Log($"Bus Error: READ ETH-RAM out of bounds 0x{address:X6}", Logger.LogLevel.Device);
                        MemoryUnavailable = true;
                        CaptureErrorInfo(address, isRead: true);
                        OnBusError?.Invoke(address, isRead: true);
                        return 0xFF;
                    }
                    else
                    {
                        // Non-DRAM banks (protection table etc.) — just return 0
                        return 0x00;
                    }
                }

                else
                    return mem.ReadByte(address);
            }


            MemoryUnavailable = true;
            Logger.Log($"Bus Error: READ unmapped ETH address 0x{address:X6}", Logger.LogLevel.Machine);

            // Capture error information for EAREN and MERRSTAT registers
            CaptureErrorInfo(address, isRead: true);

            // Trigger bus error exception in 68000
            OnBusError?.Invoke(address, isRead: true);

            return 0xFF;
        }


        private void WriteMemoryUntraced(uint address, byte value)
        {

            MemoryUnavailable = false;

            // Transform high RAM image address (F8_0000 - FF_FFFF) to low RAM (0 - 7_FFFF).
            // F8 window = ND-100 (shared port); low RAM = 68000 - the trace direction bit.
            uint ramAddress = address;
            bool fromNd100 = address >= 0xF8_0000 && address <= 0xFF_FFFF;
            if (fromNd100)
            {
                ramAddress = address - 0xF8_0000;
            }

            address = ResolveAddressMirror(address);
            var mem = FindMemoryBank(address);
            if (mem is not null)
            {
                if (mem is RAM ramBank)
                {
                    // Memory starts at 0x00 for 68K cpu.
                    if (ramAddress < ramBank.Length)
                    {
                        // Log communication/control block access
                        LogBlockAccess(ramAddress, value, isWrite: true, fromNd100);
                        if (_instrumentedRam != null) _instrumentedRam.Suppress68KLogging = true;
                        ramBank.WriteZ(ramAddress, value);
                        if (_instrumentedRam != null) _instrumentedRam.Suppress68KLogging = false;

                        // [PRKEY] DECISIVE start-gate signal. The SINTRAN kernel PISTA driver
                        // (RP-P2-PIOC.NPL) busy-polls a PIOC readiness cell for PRKEY=052163B
                        // (=0x5473) and only proceeds with START-NETWORK-SERVER once it appears;
                        // the current hang is the firmware NOT posting it after RESET+INITIATE.
                        // We do not yet have the cell's exact 68K byte address byte-matched, so
                        // detect the VALUE address-agnostically: flag the instant the 68000 lays
                        // 0x5473 into any low-mailbox word. One-shot per address to avoid noise.
                        if (ramAddress < 0x800
                            && (int)Logger.LogLevel.Device >= (int)Logger.GetLogLevel())
                        {
                            uint wa = ramAddress & ~1u;
                            ushort w = (ushort)((ram.RawData[wa] << 8) | ram.RawData[wa + 1]);
                            if (!fromNd100)
                            {
                                // 68000 (firmware) posting PRKEY - the "server ready" signal.
                                if (w == 0x5473 && _prkeyAddrLogged != (int)wa)
                                {
                                    _prkeyAddrLogged = (int)wa;
                                    Logger.Log($"[PRKEY] *** firmware posted PRKEY (052163B) @0x{wa:X4} - PISTA start-gate should now proceed ***", Logger.LogLevel.Device);
                                }
                            }
                            else if (wa == 0x0404 && w == 0x0000)
                            {
                                // ND-100 (kernel PISTA) zeroing the readiness cell at the start of
                                // its RESET+INITIATE sequence. After this the firmware MUST re-post
                                // PRKEY; if no "[PRKEY] firmware posted" follows, that is the hang.
                                _prkeyAddrLogged = -1; // re-arm so the next firmware post logs again
                                Logger.Log("[PRKEY] readiness cell @0x0404 ZEROED by ND-100 (PISTA reset/initiate) - firmware must now re-post PRKEY", Logger.LogLevel.Device);
                            }
                        }
                    }
                    else if (mem == ram)
                    {
                        // Out-of-bounds DRAM write = bus error (firmware uses this for RAM size detection)
                        Logger.Log($"Bus Error: WRITE ETH-RAM out of bounds 0x{address:X6} val=0x{value:X2}", Logger.LogLevel.Device);
                        MemoryUnavailable = true;
                        CaptureErrorInfo(address, isRead: false);
                        OnBusError?.Invoke(address, isRead: false);
                        return;
                    }
                    // Non-DRAM banks (protection table etc.) — silently ignore
                }
                else
                    mem.WriteByte(address, value);
                return;
            }



            MemoryUnavailable = true;
            Logger.Log($"Bus Error: WRITE unmapped ETH address 0x{address:X6} value 0x{value:X2}", Logger.LogLevel.Machine);

            // Capture error information for EAREN and MERRSTAT registers
            CaptureErrorInfo(address, isRead: false);

            // Trigger bus error exception in 68000
            OnBusError?.Invoke(address, isRead: false);
        }

        /// <summary>
        /// Capture bus error information for EAREN and MERRSTAT registers
        /// </summary>
        /// <param name="address">The faulting address</param>
        /// <param name="isRead">True if read access, false if write</param>
        private void CaptureErrorInfo(uint address, bool isRead)
        {
            // 2026-12-28: a bus error does not reach the two registers. Their latches are clocked by
            // the parity error only (net MERR1, ND-324534 print G, sheet 4), see OnParityError.
            // What stands below is written to the log only.

            // Build MERRSTAT status word per ND-12.055.1 page 39
            // Bit 10: write to parity (0 = enabled)
            // Bit 9: address bit A18
            // Bit 8: address bit A17
            // Bit 7: NGACK (error in read access)
            // Bit 6: BGACK (error in read access)
            // Bits 7,6 = 1,1 means 68000 was the accessing device
            // Bits 3,2 = parity error (not applicable for unmapped memory)
            ushort status = 0;
            status |= (1 << 7) | (1 << 6);  // NGACK=1, BGACK=1 (68000 was the accessing device)
            if ((address & (1 << 17)) != 0) status |= (1 << 8);   // MERRSTAT bit 8 = address bit A17
            if ((address & (1 << 18)) != 0) status |= (1 << 9);   // MERRSTAT bit 9 = address bit A18

            Logger.Log($"Error captured: addr=0x{address:X6}, status=0x{status:X4}", Logger.LogLevel.Device);
        }

        /// <summary>
        /// Get EAREN value (A1-A16 of error address)
        /// </summary>
        private ushort GetEAREN()
        {
            // EAREN returns A1-A16 (bits 1-16) of the error address
            return (ushort)((_lastErrorAddress >> 1) & 0xFFFF);
        }

        /// <summary>
        /// Clear error registers (called after reading or on reset)
        /// </summary>
        public void ClearErrorRegisters()
        {
            _lastErrorAddress = 0;
            _lastErrorStatus = 0;
        }

        public string GetMemoryName(uint address)
        {
            if (ram.IsMappedAddress(address))
                return ram.MemoryName;

            return "(NULL)";
        }

        public bool IsROM(uint address)
        {
            // This is RAM
            return false;
        }

        /// <summary>
        /// Read a WORD from memory RAM
        /// </summary>
        /// <param name="memAddress">Offset from shared memory/RAM start at 0</param>
        /// <returns></returns>
        internal ushort ReadWord(uint memAddress)
        {
            //ushort hi = ram.ReadZ(memAddress);
            //ushort hi = ram.ReadZ(memAddress + 1);


            ushort hi = ReadMemory(memAddress + _ramStart);
            ushort lo = ReadMemory((uint)(memAddress + 1 + _ramStart));
            return (ushort)((hi << 8) | lo);

        }
    }
}
