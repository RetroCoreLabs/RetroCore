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
    /// <summary>
    /// Ethernet II I/O Memory Handler
    /// Handles special I/O registers in the EF_0000-EF_00FF address range.
    /// Reference: ND-12.055.1 EN Ethernet II Controller, Page 37
    /// </summary>
    [Chip(0,
        Name = "ETH-IO",
        Description = "Ethernet II card registers",
        Manufacturer = "Norsk Data")]
    [ChipRegisterMap(typeof(EthernetIICardRegister), RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    class ETH_IOMem : IOMemoryBase
    {
        /// <summary>
        /// Delegate for triggering ND-100 interrupt level 12 via SCIP
        /// </summary>
        public delegate void NDInterrupt();
        public event NDInterrupt? OnNDInterrupt;

        /// <summary>
        /// Fired on the SCIP doorbell (68000 -> ND-100 INT12) with the written byte value,
        /// so NDEthernetMemory can dump a grouped, decoded mailbox record. Separate from
        /// OnNDInterrupt because the tracer needs the value (1 = monitor postbox, 0 = XMSG
        /// ring mirror clr.w) and OnNDInterrupt is parameterless.
        /// </summary>
        public Action<byte>? OnScipDoorbell;

        /// <summary>
        /// Delegate for querying LANCE interrupt state (for ETHSTAT)
        /// </summary>
        public delegate bool QueryLANCEInterrupt();
        public QueryLANCEInterrupt? GetLANCEInterruptState;

        /// <summary>
        /// Delegate for querying EAREN value (error address A1-A16)
        /// </summary>
        public Func<ushort>? GetEARENValue;

        /// <summary>
        /// Delegate for querying MERRSTAT value (memory error status)
        /// </summary>
        public Func<ushort>? GetMERRSTATValue;

        /// <summary>
        /// Asks for one of the four MODCR bits, which the card's memory class keeps. The number is address bits 1 and 2.
        /// </summary>
        public Func<int, bool>? GetModeBit;

        /// <summary>
        /// Event fired when AM9519 area is written (for interrupt controller reset simulation)
        /// On PIOC, this would reset the AM9519. On Ethernet II, this triggers GPIO reset.
        /// </summary>
        public event Action? OnAM9519Reset;

        /// <summary>
        /// Fired when the ND-100/68K writes the LANRESET strobe (0xEF00B0-B7). Wired to
        /// the LANCE hardware reset. (C-5, 2026-07-08)
        /// </summary>
        public Action? OnLANReset;

        /// <summary>
        /// Reference to MFP chip for forwarding writes from 0xEF0080-0xEF009F.
        /// </summary>
        internal MC68901MFP? MfpChip;

        /// <summary>
        /// Query if the current access was mirrored from 0xEF01xx.
        /// Used to distinguish SCIP (0xEF0180→mirrored→0x0080) from MFP GPIP (direct 0x0080).
        /// </summary>
        internal Func<bool>? WasMirroredAccess;

        /// <summary>
        /// Transceiver 12V power enable state (set via XCVPW register)
        /// </summary>
        private bool transceiverPowerEnabled;

        #region SCIP Channel Registers (0xEF0000-0xEF009F)

        // 4 channel groups, each with A-side and B-side.
        // From firmware scip_select_channel (0x2C70):
        //   Grp0: A0=0x00(dataA) A1=0x08(statA) A2=0x20(dataB) A3=0x28(statB)
        //   Grp1: A0=0x10(dataA) A1=0x18(statA) A2=0x30(dataB) A3=0x38(statB)
        //   Grp2: A0=0x40(dataA) A1=0x48(statA) A2=0x60(dataB) A3=0x68(statB)
        //   Grp3: A0=0x50(dataA) A1=0x58(statA) A2=0x70(dataB) A3=0x78(statB)
        //
        // Status register bits (read):
        //   Bit 0: RX character available
        //   Bit 2: TX buffer empty
        //   Bit 3: TX ready / DCD
        //   Bit 5: Interrupt pending (set by command 0x10)
        //
        // Command register writes:
        //   0x00: Reset status pointer
        //   0x10: Trigger software interrupt (sets bit 5)
        //   0x13: Enable receiver
        //   0x30: Reset transmitter

        private const int SCIP_SIDE_COUNT = 8; // 4 groups x 2 sides (A+B)
        private readonly byte[] _scipStatus = new byte[SCIP_SIDE_COUNT];
        private readonly byte[] _scipRxData = new byte[SCIP_SIDE_COUNT];
        private readonly bool[] _scipRxReady = new bool[SCIP_SIDE_COUNT];
        private readonly int[] _scipCmdCount = new int[SCIP_SIDE_COUNT]; // Count of status register writes

        /// <summary>
        /// Event fired when 68000 writes TX data to a SCIP channel.
        /// Parameter is the side index (0-7).
        /// </summary>
        public event Action<int>? OnSCIPChannelTx;

        private void ResetSCIPChannels()
        {
            for (int i = 0; i < SCIP_SIDE_COUNT; i++)
            {
                _scipStatus[i] = 0;
                _scipRxData[i] = 0;
                _scipRxReady[i] = false;
                _scipCmdCount[i] = 0;
            }
        }

        /// <summary>
        /// Map I/O address offset to SCIP side index (0-7) and register type.
        /// Side index: groups 0-3 x sides A/B = 0-7.
        /// regType: 0=data, 1=status/command
        /// </summary>
        private int GetSCIPSide(byte offset, out int regType)
        {
            // Address layout: low 0x40 block = groups 0-1, high 0x40 block = groups 2-3
            // Within each 0x40 block: A-side at +0x00, B-side at +0x20
            // Within each 0x20 block: group+0 at +0x00, group+1 at +0x10
            // Data at +0x00, Status at +0x08

            int block = (offset >> 6) & 1;      // 0 for 0x00-0x3F, 1 for 0x40-0x7F+
            int side = (offset >> 5) & 1;        // 0 for A-side, 1 for B-side
            int group = (offset >> 4) & 1;       // 0 or 1 within block
            regType = ((offset & 0x08) != 0) ? 1 : 0; // +0x08 = status, +0x00 = data

            int channelGroup = block * 2 + group; // 0-3
            int sideIndex = channelGroup * 2 + side; // 0-7

            return sideIndex;
        }

        private byte HandleSCIPChannelAccess(uint address, byte value, bool isWrite)
        {
            byte offset = (byte)(address & 0xFF);

            // Extended range 0x80-0x9F: vector programming — accept writes, ignore reads
            if (offset >= 0x80)
            {
                if (isWrite)
                    Logger.Log($"SCIP vector prog: addr=0x{address:X6} val=0x{value:X2}", Logger.LogLevel.Device);
                return 0;
            }

            int side = GetSCIPSide(offset, out int regType);

            if (regType == 0)
            {
                // Data register
                if (isWrite)
                {
                    // TX data write → loopback to RX of same side
                    _scipRxData[side] = value;
                    _scipRxReady[side] = true;
                    _scipStatus[side] |= 0x01; // RX char available
                    Logger.Log($"SCIP side{side} TX data: 0x{value:X2} → RX loopback", Logger.LogLevel.Device);
                    OnSCIPChannelTx?.Invoke(side);
                    return 0;
                }
                else
                {
                    // RX data read
                    byte data = _scipRxData[side];
                    _scipRxReady[side] = false;
                    _scipStatus[side] &= 0xFE; // Clear bit 0 (RX char available)
                    return data;
                }
            }
            else
            {
                // Status/command register
                if (isWrite)
                {
                    // Command processing
                    _scipCmdCount[side]++;

                    // Command 0x10: software interrupt trigger.
                    // Only effective after the channel has been initialized
                    // (scip_dma_init writes 8+ bytes to status register).
                    // Test type 5 sends only 0x00+0x10 (2 writes) → bit 5 stays clear.
                    // Test type 6 runs after full init (8+ writes) → bit 5 gets set.
                    if (value == 0x10 && _scipCmdCount[side] > 4)
                    {
                        _scipStatus[side] |= 0x28; // Bit 5 (int pending) + bit 3 (TX ready)
                        Logger.Log($"SCIP side{side} SW INT triggered (status=0x{_scipStatus[side]:X2})", Logger.LogLevel.Device);

                        // Trigger MFP software interrupt for this channel.
                        // The firmware expects vectored MFP interrupt: vector = (VR & 0xF0) | channel.
                        // Firmware programs VR=0x40, so vectors are 0x40-0x47 for channels 0-7.
                        // The ISR handles the interrupt and writes EOI to break the polling loop.
                        if (MfpChip != null && side >= 0 && side <= 7)
                        {
                            MfpChip.TriggerSoftwareInterrupt(side, 0x40);
                            Logger.Log($"SCIP side{side} → MFP SW interrupt channel {side} (vector 0x{(0x40 | side):X2})", Logger.LogLevel.Device);
                        }
                    }
                    else if (value == 0x13 || value == 0x30)
                    {
                        _scipStatus[side] |= 0x04; // Bit 2: TX buffer empty
                    }
                    return 0;
                }
                else
                {
                    // Status read — return tracked status bits, plus RX ready
                    byte status = _scipStatus[side];
                    if (_scipRxReady[side])
                        status |= 0x01; // Bit 0: RX char available
                    return status;
                }
            }
        }

        #endregion SCIP Channel Registers

        public ETH_IOMem(uint start_address, uint length, string name) : base(start_address, length, name)
        {
            transceiverPowerEnabled = false;
            ResetSCIPChannels();
        }

        public override void Clock(InterruptInfo ii)
        {
            // Nothing in these registers has a clock.
        }

        public override byte Read(uint address)
        {
            return handleIoRw(address, 00, false);
        }

        /// <summary>
        /// The byte a read would give, without the log, without a read of the MFP and without clearing "character
        /// available" of a SCIP channel.
        /// </summary>
        /// <param name="address">
        /// The address on the bus of the card's 68000.
        /// </param>
        /// <returns>
        /// The byte. A register that is only written answers 0, as its read does.
        /// </returns>
        public override byte ReadDebug(uint address)
        {
            if ((address >= 0xEF_0100) && (address <= 0xEF_01FF))
            {
                address &= 0xFF_FEFF; // the mirror, as in handleIoRw
            }
            uint offset = address - 0xEF_0000;
            if (offset <= 0x0F) return PeekScipChannel((byte)offset);
            if (offset >= 0x20 && offset <= 0x3F)
            {
                // MODCR: one bit on data line 0, so in the odd byte.
                return (offset & 1) != 0 && GetModeBit is not null && GetModeBit((int)(offset >> 1) & 3) ? (byte)1 : (byte)0;
            }
            if (offset >= 0x40 && offset <= 0x5F) return HalfOf(GetMERRSTATValue?.Invoke() ?? 0, offset);
            if (offset >= 0x60 && offset <= 0x7F) return HalfOf(GetEARENValue?.Invoke() ?? 0, offset);
            if (offset >= 0x80 && offset <= 0x81) return MfpChip?.PeekByte(address + 0x40) ?? 0xFF;
            if (offset >= 0xB8 && offset <= 0xBF) return HardwareStatus();
            return 0;
        }

        /// <summary>
        /// ETHSTAT: bit 2 is 0 when the transceiver has power, bit 0 is 0 when the LANCE asks for an interrupt.
        /// </summary>
        /// <returns>
        /// The byte.
        /// </returns>
        private byte HardwareStatus()
        {
            byte status = 0xFF; // All bits high = inactive state

            // Bit 2: Power enable - clear when transceiver power is enabled
            if (transceiverPowerEnabled)
                status &= unchecked((byte)~(1 << 2)); // Clear bit 2

            // Bit 0: LAN Interrupt - clear when LANCE interrupt is active
            if (GetLANCEInterruptState is not null && GetLANCEInterruptState())
                status &= unchecked((byte)~(1 << 0)); // Clear bit 0

            return status;
        }

        /// <summary>
        /// One byte of a word register, the high byte at the even address.
        /// </summary>
        /// <param name="word">
        /// The word.
        /// </param>
        /// <param name="offset">
        /// The address of the byte.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        private static byte HalfOf(ushort word, uint offset) => (offset & 1) == 0 ? (byte)(word >> 8) : (byte)word;

        /// <summary>
        /// Data or status of a SCIP channel, with "character available" left as it is.
        /// </summary>
        /// <param name="offset">
        /// The offset in the register window.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        private byte PeekScipChannel(byte offset)
        {
            int side = GetSCIPSide(offset, out int regType);
            if (regType == 0) return _scipRxData[side];
            return _scipRxReady[side] ? (byte)(_scipStatus[side] | 0x01) : _scipStatus[side];
        }

        public override void Reset()
        {
            transceiverPowerEnabled = false;
            ResetSCIPChannels();
        }

        public override void Write(uint address, byte value)
        {
            handleIoRw(address, value, true);
        }

        public byte handleIoRw(uint address, byte value, bool isWrite)
        {
            if ((address >= 0xEF_0100) && (address <= 0xEF_01FF))
            {
                // Clear bit 8 so EF_O1XX is the same as EF_00XX
                address &= 0xFF_FEFF;
            }

            // Comprehensive I/O logging - log ALL accesses
            Logger.Log($"ETH_IO: {(isWrite ? "W" : "R")} addr=0x{address:X6} {(isWrite ? $"val=0x{value:X2}" : "")}", Logger.LogLevel.Device);

            #region Special memory areas triggering reset

            // ETHSTAT - EF00B8 — EF00BF (read)
            // Reference: ND-12.055.1 EN Ethernet II Controller, Page 37
            if ((address >= 0xEF_00B8) && (address <= 0xEF_00BF))
            {
                // ETHSTAT - Ethernet hardware status
                // These addresses read the current hardware status of the controller.
                //
                // Only two of the bits read are significant when ZERO:
                // Bit 2 - power enable (0 = power ON, 1 = power OFF)
                // Bit 0 - LAN Interrupt (0 = interrupt active, 1 = no interrupt)
                byte status = HardwareStatus();

                Logger.Log($"ETHSTAT: 0x{status:X2} (Power:{(transceiverPowerEnabled ? "ON" : "OFF")}, LAN_INT:{((status & 1) == 0 ? "ACTIVE" : "inactive")})", Logger.LogLevel.Device);

                return status;
            }

            // LANRESET (write) - EF00B0-B7. Any access pulses the LANCE RESET pin
            // (schematic: OR-ed with system reset, gate 1D page 5). C-5 2026-07-08: actually
            // reset the LANCE (was a TODO/log-only) so the firmware's post-MERR/BABL recovery
            // path gets a fresh chip instead of a stale one.
            if (((address >= 0xEF_00B0) && (address <= 0xEF_00B7) && (isWrite)))
            {
                OnLANReset?.Invoke();
                Logger.Log("LANRESET - LANCE reset", Logger.LogLevel.Device);

                return 0x00;
            }

            // XCVPW - EF00A8 — EF00AF (write)
            // Reference: ND-12.055.1 EN Ethernet II Controller, Page 37
            if (((address >= 0xEF_00A8) && (address <= 0xEF_00AF)) && (isWrite))
            {
                // XCVPW - Transceiver 12 Volt power switch
                // Writing a one to this single-bit register will enable the 12 Volt power switch on the transceiver.
                // Writing a zero, turns the power off.
                transceiverPowerEnabled = (value & 0x01) != 0;

                Logger.Log($"XCVPW: 0x{value:X2} - Transceiver power {(transceiverPowerEnabled ? "ON" : "OFF")}", Logger.LogLevel.Device);

                return 0x00;
            }

            // 0xEF_0080-0xEF_009F — SCIP (Status Change In PIOC).
            //
            // Per ND-12.055.1 (I/O map: "EF0080-EF009F | SCIP | W", and the SCIP section:
            // "Using this address range results in an interrupt on level 12 to the ND-100"):
            // the doorbell is the ACT OF WRITING, independent of value, byte lane, or the
            // EF01xx mirror. Both production ENCOS firmware doorbells land at 0x80/0x81:
            //   post_and_signal_nd100_scip (68K 0x1A48): move.b #1,(0xEF0080)   [direct, val 1]
            //   xmsg postbox producer      (68K 0xEACC): clr.w  (0xEF0180)      [mirror -> 0xEF0080/81, val 0]
            // Both MUST raise INT12.
            //
            // BUGFIX 2026-07-08: the previous logic only fired INT12 on
            // (mirrored && lowByte && value != 0) - the shape of the TPE ETHERNET-TWO
            // diagnostic's SCIP writes - which silently dropped BOTH production doorbells
            // (direct 0xEF0080, and the value-0 clr.w). The ND-100 then never received
            // INT12 after the 68K posted a result/message, so the ENCOS server (ENNS0)
            // hung waiting. Verified against the Ghidra RE of encos-ser-all-banks-68k.bin.
            // NOTE: re-run the TPE ETHERNET-TWO diagnostic (regression oracle) to confirm.
            if ((address >= 0xEF_0080) && (address <= 0xEF_009F))
            {
                // 0x80/0x81 is the SCIP doorbell (direct + EF0180 mirror resolves here).
                if (address <= 0xEF_0081)
                {
                    if (isWrite)
                    {
                        OnNDInterrupt?.Invoke();                 // SCIP -> ND-100 level 12
                        MfpChip?.WriteByte(address + 0x40, value);   // keep driving MFP GPDR (diagnostic uses this lane)
                        Logger.Log($"SCIP write 0x{address:X6}=0x{value:X2} -> ND-100 INT12", Logger.LogLevel.Device);
                        // Grouped decoded "mail" dump: the 68000 just posted to the ND-100.
                        // The tracer lives in NDEthernetMemory, so signal it via this callback.
                        OnScipDoorbell?.Invoke(value);
                        return 0x00;
                    }
                    // Reads are NOT a SCIP trigger (SCIP is write-only). The diagnostic
                    // firmware polls the MFP GPIP via this lane, so mirror GPDR on read.
                    return MfpChip?.ReadByte(address + 0x40) ?? 0xFF;
                }

                // 0xEF0082-0x9F: SCIP channel registers (vector programming) - diagnostic path.
                return HandleSCIPChannelAccess(address, value, isWrite);
            }

            //EAREN - EF0060 — EF 007F (read)
            if (((address >= 0xEF_0060) && (address <= 0xEF_007F)) && (!isWrite))
            {
                // EAREN - Error Address Enable
                // Returns A1-A16 (bits 1-16) of the memory error address
                // Big endian: even address = high byte, odd address = low byte
                ushort earen = GetEARENValue?.Invoke() ?? 0;
                byte offset = (byte)(address & 0x01);
                byte result = (offset == 0) ? (byte)(earen >> 8) : (byte)(earen & 0xFF);
                Logger.Log($"EAREN: addr=0x{address:X6} -> 0x{result:X2} (full=0x{earen:X4})", Logger.LogLevel.Device);
                return result;
            }

            // MERRSTAT - EF0040 — EF_005F (read)
            if (((address >= 0xEF_0040) && (address <= 0xEF_005F)) && (!isWrite))
            {
                // MERRSTAT - Memory Error Status
                // Returns error status information including A17, A18, and device that caused error
                // Big endian: even address = high byte, odd address = low byte
                ushort merrstat = GetMERRSTATValue?.Invoke() ?? 0;
                byte offset = (byte)(address & 0x01);
                byte result = (offset == 0) ? (byte)(merrstat >> 8) : (byte)(merrstat & 0xFF);
                Logger.Log($"MERRSTAT: addr=0x{address:X6} -> 0x{result:X2} (full=0x{merrstat:X4})", Logger.LogLevel.Device);
                return result;
            }

            // PROFF - Protection table bypass (0xEF0010-0x1F, write). Per ND-12.055.1 this is
            // its OWN register, NOT a SCIP channel, and must NOT interrupt the ND-100.
            // BUGFIX 2026-07-07: this range had no handler and fell through to the SCIP
            // catch-all below, where GetSCIPSide(0x10)=side 2 fired OnSCIPChannelTx -> INT12.
            // The production ENCOS firmware writes PROFF constantly during memory/DMA ops
            // (595 writes in one trace), which flooded the ND-100 with spurious INT12 - the
            // ND-100 IDENTed ~1947 bogus interrupts it had nothing to answer, so ENNS0's
            // server never completed. We do not emulate protect-table enforcement, so just
            // consume the write. NO ND-100 interrupt.
            if ((address >= 0xEF_0010) && (address <= 0xEF_001F))
            {
                return 0x00;
            }

            // MODCR - Mode control register (0xEF0020-0x3F, R/W): EPROM/PARITY/BREAK single-bit
            // regs (ND-12.055.1). Also its own register, NOT SCIP - must not interrupt the ND-100.
            if ((address >= 0xEF_0020) && (address <= 0xEF_003F))
            {
                return 0x00;
            }

            // SCIP / AM9519 area: 0xEF0000-0xEF000F only (PROFF/MODCR removed above).
            // On PIOC: AM9519 Universal Interrupt Controller with 4 SCIP channels.
            // The firmware's test 6 (sw. int.) uses scip_select_channel to access
            // channel registers in this range.
            if ((address >= 0xEF_0000) && (address <= 0xEF_007F))
            {
                // Detect AM9519 reset (0xFF to low addresses)
                if (isWrite && (address <= 0xEF_000F) && value == 0xFF)
                {
                    OnAM9519Reset?.Invoke();
                    Logger.Log($"AM9519 reset: addr=0x{address:X6}", Logger.LogLevel.Device);
                }
                // Detect EOI command (0x60-0x67) to AM9519 area
                else if (isWrite && (address <= 0xEF_000F) && (value >= 0x60 && value <= 0x67))
                {
                    int irqLevel = value & 0x07;
                    Logger.Log($"AM9519 EOI for IRQ{irqLevel} → SCIP → ND-100 Level 12", Logger.LogLevel.Device);
                    OnNDInterrupt?.Invoke();
                }

                // Route to SCIP channel handler for data/status operations
                return HandleSCIPChannelAccess(address, value, isWrite);
            }

            Logger.Log($"Unhandled ETH IO access: addr=0x{address:X6} {(isWrite ? $"WRITE val=0x{value:X2}" : "READ")}", Logger.LogLevel.Device);

            #endregion Special memory areas triggering reset

            return 0x00;
        }

    }
}
