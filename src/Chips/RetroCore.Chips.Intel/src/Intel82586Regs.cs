//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Intel
{
    /// <summary>
    /// Intel 82586 LAN Coprocessor register and structure offset definitions.
    /// </summary>
    /// <remarks>
    /// All values are little-endian 16-bit words. Addresses are 24-bit.
    /// Reference: TME tme-0.8/ic/i825x6reg.h.
    /// </remarks>
    public static class Intel82586Regs
    {
        // ── SCP (System Configuration Pointer) — fixed at 0xFFFFF4 ──

        /// <summary>Fixed reset-time SCP address (24-bit).</summary>
        public const uint SCP_ADDRESS = 0x00FFFFF4;

        /// <summary>SCP offset: SYSBUS byte (mode select).</summary>
        public const int SCP_SYSBUS = 2;

        /// <summary>SCP offset: 24-bit ISCP pointer.</summary>
        public const int SCP_ISCP_ADDRESS = 8;

        /// <summary>Size of the SCP block in bytes.</summary>
        public const int SCP_SIZE = 12;

        /// <summary>SYSBUS bit — big-endian byte ordering.</summary>
        public const byte SYSBUS_BE = 0x80;

        /// <summary>SYSBUS mask — bus-mode selector bits.</summary>
        public const byte SYSBUS_MODE_MASK = 0x06;

        /// <summary>SYSBUS bus-mode value selecting 82586 (vs 82596) mode.</summary>
        public const byte SYSBUS_MODE_82586 = 0x00;

        // ── ISCP (Intermediate SCP) ──

        /// <summary>ISCP offset: BUSY word — chip clears to signal init complete.</summary>
        public const int ISCP_BUSY = 0;

        /// <summary>ISCP offset: SCB offset (relative to SCB_BASE).</summary>
        public const int ISCP_SCB_OFFSET = 2;

        /// <summary>ISCP offset: 24-bit SCB base address.</summary>
        public const int ISCP_SCB_BASE = 4;

        /// <summary>Size of the ISCP block in bytes.</summary>
        public const int ISCP_SIZE = 8;

        // ── SCB (System Control Block) ──

        /// <summary>SCB offset: status word (read by host).</summary>
        public const int SCB_STATUS = 0;

        /// <summary>SCB offset: command word (host writes, chip clears).</summary>
        public const int SCB_COMMAND = 2;

        /// <summary>SCB offset: Command Block List pointer (offset into SCB base).</summary>
        public const int SCB_CBL_OFFSET = 4;

        /// <summary>SCB offset: Receive Frame Area pointer (offset into SCB base).</summary>
        public const int SCB_RFA_OFFSET = 6;

        /// <summary>SCB offset: CRC error counter.</summary>
        public const int SCB_ERRORS_CRC = 8;

        /// <summary>SCB offset: alignment error counter.</summary>
        public const int SCB_ERRORS_ALIGN = 10;

        /// <summary>SCB offset: resource error counter.</summary>
        public const int SCB_ERRORS_RESOURCE = 12;

        /// <summary>SCB offset: overrun error counter.</summary>
        public const int SCB_ERRORS_OVERRUN = 14;

        /// <summary>Size of the SCB in bytes.</summary>
        public const int SCB_SIZE = 16;

        // SCB Status bits

        /// <summary>SCB status — command executed (CX).</summary>
        public const ushort STAT_CX = 0x8000;

        /// <summary>SCB status — frame received (FR).</summary>
        public const ushort STAT_FR = 0x4000;

        /// <summary>SCB status — command unit not active (CNA).</summary>
        public const ushort STAT_CNA = 0x2000;

        /// <summary>SCB status — receive unit not ready (RNR).</summary>
        public const ushort STAT_RNR = 0x1000;

        /// <summary>SCB status mask covering all four interrupt-causing bits.</summary>
        public const ushort STAT_MASK = 0xF000;

        /// <summary>SCB status mask covering the CU state bits.</summary>
        public const ushort CUS_MASK = 0x0700;

        /// <summary>CU state — idle.</summary>
        public const ushort CUS_IDLE = 0x0000;

        /// <summary>CU state — suspended.</summary>
        public const ushort CUS_SUSPENDED = 0x0100;

        /// <summary>CU state — active.</summary>
        public const ushort CUS_ACTIVE = 0x0200;

        /// <summary>SCB status mask covering the RU state bits.</summary>
        public const ushort RUS_MASK = 0x0070;

        /// <summary>RU state — idle.</summary>
        public const ushort RUS_IDLE = 0x0000;

        /// <summary>RU state — suspended.</summary>
        public const ushort RUS_SUSPENDED = 0x0010;

        /// <summary>RU state — no resources.</summary>
        public const ushort RUS_NORESOURCE = 0x0020;

        /// <summary>RU state — ready.</summary>
        public const ushort RUS_READY = 0x0040;

        // SCB Command bits

        /// <summary>SCB command ACK — clear CX in status.</summary>
        public const ushort ACK_CX = 0x8000;

        /// <summary>SCB command ACK — clear FR in status.</summary>
        public const ushort ACK_FR = 0x4000;

        /// <summary>SCB command ACK — clear CNA in status.</summary>
        public const ushort ACK_CNA = 0x2000;

        /// <summary>SCB command ACK — clear RNR in status.</summary>
        public const ushort ACK_RNR = 0x1000;

        /// <summary>SCB command — Command Unit Control mask.</summary>
        public const ushort CUC_MASK = 0x0700;

        /// <summary>CUC — no operation.</summary>
        public const ushort CUC_NOP = 0x0000;

        /// <summary>CUC — start executing the CB list.</summary>
        public const ushort CUC_START = 0x0100;

        /// <summary>CUC — resume from suspend.</summary>
        public const ushort CUC_RESUME = 0x0200;

        /// <summary>CUC — suspend after current command.</summary>
        public const ushort CUC_SUSPEND = 0x0300;

        /// <summary>CUC — abort immediately.</summary>
        public const ushort CUC_ABORT = 0x0400;

        /// <summary>SCB command — software RESET.</summary>
        public const ushort CMD_RESET = 0x0080;

        /// <summary>SCB command — Receive Unit Control mask.</summary>
        public const ushort RUC_MASK = 0x0070;

        /// <summary>RUC — no operation.</summary>
        public const ushort RUC_NOP = 0x0000;

        /// <summary>RUC — start receiving.</summary>
        public const ushort RUC_START = 0x0010;

        /// <summary>RUC — resume from suspend.</summary>
        public const ushort RUC_RESUME = 0x0020;

        /// <summary>RUC — suspend after current frame.</summary>
        public const ushort RUC_SUSPEND = 0x0030;

        /// <summary>RUC — abort immediately.</summary>
        public const ushort RUC_ABORT = 0x0040;

        // ── Command Block (CB) ──

        /// <summary>CB offset: status word.</summary>
        public const int CB_STATUS = 0;

        /// <summary>CB offset: command word.</summary>
        public const int CB_COMMAND = 2;

        /// <summary>CB offset: link to next CB (offset into SCB base).</summary>
        public const int CB_LINK = 4;

        /// <summary>CB offset: command-specific data area.</summary>
        public const int CB_DATA = 6;

        /// <summary>CB status — command complete.</summary>
        public const ushort CB_C = 0x8000;

        /// <summary>CB status — command busy (chip working).</summary>
        public const ushort CB_B = 0x4000;

        /// <summary>CB status — command completed OK.</summary>
        public const ushort CB_OK = 0x2000;

        /// <summary>CB status — command aborted.</summary>
        public const ushort CB_A = 0x1000;

        /// <summary>CB command — end of list (last CB).</summary>
        public const ushort CB_EL = 0x8000;

        /// <summary>CB command — suspend after this CB.</summary>
        public const ushort CB_S = 0x4000;

        /// <summary>CB command — interrupt on completion.</summary>
        public const ushort CB_I = 0x2000;

        /// <summary>CB command mask — opcode bits.</summary>
        public const ushort CB_CMD_MASK = 0x0007;

        /// <summary>CB opcode — NOP.</summary>
        public const ushort CMD_NOP = 0;

        /// <summary>CB opcode — Individual Address Setup.</summary>
        public const ushort CMD_SETUP_IA = 1;

        /// <summary>CB opcode — Configure.</summary>
        public const ushort CMD_CONFIGURE = 2;

        /// <summary>CB opcode — Multicast Setup.</summary>
        public const ushort CMD_SETUP_MC = 3;

        /// <summary>CB opcode — Transmit.</summary>
        public const ushort CMD_TRANSMIT = 4;

        /// <summary>CB opcode — Time Domain Reflectometer.</summary>
        public const ushort CMD_TDR = 5;

        /// <summary>CB opcode — Dump internal state.</summary>
        public const ushort CMD_DUMP = 6;

        /// <summary>CB opcode — Diagnose (self-test).</summary>
        public const ushort CMD_DIAGNOSE = 7;

        // ── Transmit Command Block (TCB) ──

        /// <summary>TCB offset: TBD list pointer (offset into SCB base).</summary>
        public const int TCB_TBD_OFFSET = 6;

        /// <summary>TCB offset: destination MAC address (6 bytes).</summary>
        public const int TCB_DEST_ADDR = 8;

        /// <summary>TCB offset: Ethernet length/type field.</summary>
        public const int TCB_LENGTH = 14;

        /// <summary>TCB status — underrun during transmit.</summary>
        public const ushort TCB_UNDERRUN = 0x0100;

        // ── Transmit Buffer Descriptor (TBD) ──

        /// <summary>TBD offset: EOF flag plus size field.</summary>
        public const int TBD_EOF_SIZE = 0;

        /// <summary>TBD offset: next-TBD link (offset into SCB base).</summary>
        public const int TBD_NEXT = 2;

        /// <summary>TBD offset: 24-bit buffer address.</summary>
        public const int TBD_ADDRESS = 4;

        /// <summary>Size of one TBD entry in bytes.</summary>
        public const int TBD_SIZE = 8;

        /// <summary>TBD bit — end of frame.</summary>
        public const ushort TBD_EOF = 0x8000;

        /// <summary>TBD mask — buffer size bits.</summary>
        public const ushort TBD_SIZE_MASK = 0x3FFF;

        // ── Receive Frame Descriptor (RFD) ──

        /// <summary>RFD offset: status word.</summary>
        public const int RFD_STATUS = 0;

        /// <summary>RFD offset: flags word (EL, S).</summary>
        public const int RFD_FLAGS = 2;

        /// <summary>RFD offset: link to next RFD (offset into SCB base).</summary>
        public const int RFD_LINK = 4;

        /// <summary>RFD offset: RBD list pointer.</summary>
        public const int RFD_RBD_OFFSET = 6;

        /// <summary>Size of one RFD entry in bytes. 14 bytes of Ethernet header follow offset 6 when AL-LOC=0.</summary>
        public const int RFD_SIZE = 24;

        /// <summary>RFD status — frame complete.</summary>
        public const ushort RFD_C = 0x8000;

        /// <summary>RFD status — busy.</summary>
        public const ushort RFD_B = 0x4000;

        /// <summary>RFD status — received OK.</summary>
        public const ushort RFD_OK = 0x2000;

        /// <summary>RFD flag — end of list.</summary>
        public const ushort RFD_EL = 0x8000;

        /// <summary>RFD flag — suspend after this RFD.</summary>
        public const ushort RFD_S = 0x4000;

        // ── Receive Buffer Descriptor (RBD) ──

        /// <summary>RBD offset: actual count + EOF/F flags.</summary>
        public const int RBD_ACT_COUNT = 0;

        /// <summary>RBD offset: next-RBD link.</summary>
        public const int RBD_NEXT = 2;

        /// <summary>RBD offset: 24-bit buffer address.</summary>
        public const int RBD_ADDRESS = 4;

        /// <summary>RBD offset: EL flag plus buffer size field.</summary>
        public const int RBD_EL_SIZE = 8;

        /// <summary>Size of one RBD entry in bytes.</summary>
        public const int RBD_SIZE = 10;

        /// <summary>RBD bit — end of frame.</summary>
        public const ushort RBD_EOF = 0x8000;

        /// <summary>RBD bit — buffer filled.</summary>
        public const ushort RBD_F = 0x4000;

        /// <summary>RBD mask — actual-count bits.</summary>
        public const ushort RBD_ACT_MASK = 0x3FFF;

        /// <summary>RBD bit — end of buffer list.</summary>
        public const ushort RBD_EL = 0x8000;

        /// <summary>RBD mask — buffer-size bits.</summary>
        public const ushort RBD_SIZE_MASK = 0x3FFF;

        // ── Null offset sentinel ──

        /// <summary>Sentinel value marking the end of a linked list (no next entry).</summary>
        public const ushort OFFSET_NULL = 0xFFFF;
    }
}
