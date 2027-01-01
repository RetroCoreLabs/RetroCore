//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Intel 82586 IEEE 802.3 Ethernet LAN Coprocessor, data sheet, order number 231246
//   Intel 82586 Reference Manual, Advance Information, June 1983, order number 210891-002
//

namespace RetroCore.Chips.Intel
{
    /// <summary>
    /// The names and numbers of the tables in memory through which the CPU and the Intel 82586 Ethernet
    /// controller talk: where each field stands, in bytes from the start of its table, and the bits in it.
    /// </summary>
    /// <remarks>
    /// The names are Intel's: 82586 data sheet, order number 231246, pages 1-7 to 1-27. What the data
    /// sheet leaves out, the two tables read after a reset, is in the 82586 Reference Manual, order number
    /// 210891-002 (June 1983), sections 3.1.1 and 3.1.2. An offset counts from the SCB base.
    /// </remarks>
    public static class Intel82586Regs
    {
        // System configuration pointer, SCP (reference manual, section 3.1.1)

        /// <summary>
        /// The fixed address of the table: the initialization root at 0FFFFF6H (data sheet, page 1-7).
        /// </summary>
        public const uint SCP_ADDRESS = 0x00FF_FFF6;

        /// <summary>
        /// SYSBUS, a byte: the width of the data bus.
        /// </summary>
        public const int SCP_SYSBUS = 0;

        /// <summary>
        /// ISCP ADDRESS: where the next table is, 24 bits (at 0FFFFFCH).
        /// </summary>
        public const int SCP_ISCP_ADDRESS = 6;

        /// <summary>
        /// SYSBUS: 1 is a bus of 8 bits, 0 one of 16 bits.
        /// </summary>
        public const byte SYSBUS_8_BITS = 0x01;

        // Intermediate system configuration pointer, ISCP (reference manual, section 3.1.2)

        /// <summary>
        /// BUSY: set to 1 by the CPU, cleared by the chip once it has read the table.
        /// </summary>
        public const int ISCP_BUSY = 0;

        /// <summary>
        /// SCB OFFSET: where the SCB is, counted from the SCB base.
        /// </summary>
        public const int ISCP_SCB_OFFSET = 2;

        /// <summary>
        /// SCB BASE: the 24-bit address all offsets count from.
        /// </summary>
        public const int ISCP_SCB_BASE = 4;

        // System control block, SCB (data sheet, page 1-12)

        /// <summary>
        /// STATUS: what happened and the state of both units.
        /// </summary>
        public const int SCB_STATUS = 0;

        /// <summary>
        /// COMMAND: acknowledgements and commands for both units.
        /// </summary>
        public const int SCB_COMMAND = 2;

        /// <summary>
        /// CBL OFFSET: the first command block.
        /// </summary>
        public const int SCB_CBL_OFFSET = 4;

        /// <summary>
        /// RFA OFFSET: the first frame descriptor.
        /// </summary>
        public const int SCB_RFA_OFFSET = 6;

        /// <summary>
        /// CRCERRS: frames with a wrong CRC.
        /// </summary>
        public const int SCB_CRCERRS = 8;

        /// <summary>
        /// ALNERRS: frames out of alignment.
        /// </summary>
        public const int SCB_ALNERRS = 10;

        /// <summary>
        /// RSCERRS: good frames lost for want of a buffer.
        /// </summary>
        public const int SCB_RSCERRS = 12;

        /// <summary>
        /// OVRNERRS: frames lost because memory was too slow.
        /// </summary>
        public const int SCB_OVRNERRS = 14;

        // SCB STATUS (data sheet, page 1-13)

        /// <summary>
        /// CX: a command with its I bit set is done.
        /// </summary>
        public const ushort SCB_CX = 0x8000;

        /// <summary>
        /// FR: a frame was received.
        /// </summary>
        public const ushort SCB_FR = 0x4000;

        /// <summary>
        /// CNA: the command unit left the active state.
        /// </summary>
        public const ushort SCB_CNA = 0x2000;

        /// <summary>
        /// RNR: the receive unit left the ready state.
        /// </summary>
        public const ushort SCB_RNR = 0x1000;

        /// <summary>
        /// The four bits CX, FR, CNA and RNR, which ask for an interrupt.
        /// </summary>
        public const ushort SCB_EVENTS = 0xF000;

        /// <summary>
        /// CUS: the state of the command unit.
        /// </summary>
        public const ushort CUS_MASK = 0x0700;

        /// <summary>
        /// CUS 0: idle.
        /// </summary>
        public const ushort CUS_IDLE = 0x0000;

        /// <summary>
        /// CUS 1: suspended.
        /// </summary>
        public const ushort CUS_SUSPENDED = 0x0100;

        /// <summary>
        /// CUS 2: active.
        /// </summary>
        public const ushort CUS_ACTIVE = 0x0200;

        /// <summary>
        /// RUS: the state of the receive unit.
        /// </summary>
        public const ushort RUS_MASK = 0x0070;

        /// <summary>
        /// RUS 0: idle.
        /// </summary>
        public const ushort RUS_IDLE = 0x0000;

        /// <summary>
        /// RUS 1: suspended.
        /// </summary>
        public const ushort RUS_SUSPENDED = 0x0010;

        /// <summary>
        /// RUS 2: no resources.
        /// </summary>
        public const ushort RUS_NO_RESOURCES = 0x0020;

        /// <summary>
        /// RUS 4: ready.
        /// </summary>
        public const ushort RUS_READY = 0x0040;

        // SCB COMMAND (data sheet, page 1-13)

        /// <summary>
        /// ACK-CX: clears CX in the status.
        /// </summary>
        public const ushort ACK_CX = 0x8000;

        /// <summary>
        /// ACK-FR: clears FR in the status.
        /// </summary>
        public const ushort ACK_FR = 0x4000;

        /// <summary>
        /// ACK-CNA: clears CNA in the status.
        /// </summary>
        public const ushort ACK_CNA = 0x2000;

        /// <summary>
        /// ACK-RNR: clears RNR in the status.
        /// </summary>
        public const ushort ACK_RNR = 0x1000;

        /// <summary>
        /// CUC: the command for the command unit.
        /// </summary>
        public const ushort CUC_MASK = 0x0700;

        /// <summary>
        /// CUC 0: nothing.
        /// </summary>
        public const ushort CUC_NOP = 0x0000;

        /// <summary>
        /// CUC 1: start at the offset in the SCB.
        /// </summary>
        public const ushort CUC_START = 0x0100;

        /// <summary>
        /// CUC 2: go on.
        /// </summary>
        public const ushort CUC_RESUME = 0x0200;

        /// <summary>
        /// CUC 3: suspend when the one in hand is done.
        /// </summary>
        public const ushort CUC_SUSPEND = 0x0300;

        /// <summary>
        /// CUC 4: stop at once.
        /// </summary>
        public const ushort CUC_ABORT = 0x0400;

        /// <summary>
        /// RESET: resets the chip, as the pin does.
        /// </summary>
        public const ushort SCB_RESET = 0x0080;

        /// <summary>
        /// RUC: the command for the receive unit.
        /// </summary>
        public const ushort RUC_MASK = 0x0070;

        /// <summary>
        /// RUC 0: nothing.
        /// </summary>
        public const ushort RUC_NOP = 0x0000;

        /// <summary>
        /// RUC 1: start at the offset in the SCB.
        /// </summary>
        public const ushort RUC_START = 0x0010;

        /// <summary>
        /// RUC 2: go on.
        /// </summary>
        public const ushort RUC_RESUME = 0x0020;

        /// <summary>
        /// RUC 3: suspend when the one in hand is done.
        /// </summary>
        public const ushort RUC_SUSPEND = 0x0030;

        /// <summary>
        /// RUC 4: stop at once.
        /// </summary>
        public const ushort RUC_ABORT = 0x0040;

        // Command block (data sheet, figure 5 on page 1-9 and page 1-14 on)

        /// <summary>
        /// STATUS of the command.
        /// </summary>
        public const int CB_STATUS = 0;

        /// <summary>
        /// COMMAND: EL, S, I and CMD.
        /// </summary>
        public const int CB_COMMAND = 2;

        /// <summary>
        /// LINK OFFSET: the next command block.
        /// </summary>
        public const int CB_LINK_OFFSET = 4;

        /// <summary>
        /// The parameter field, which is different for each command.
        /// </summary>
        public const int CB_PARAMETERS = 6;

        /// <summary>
        /// C: the command is done.
        /// </summary>
        public const ushort CB_C = 0x8000;

        /// <summary>
        /// B: the chip is busy with the command.
        /// </summary>
        public const ushort CB_B = 0x4000;

        /// <summary>
        /// OK: done without an error.
        /// </summary>
        public const ushort CB_OK = 0x2000;

        /// <summary>
        /// A: stopped by an abort command.
        /// </summary>
        public const ushort CB_A = 0x1000;

        /// <summary>
        /// EL: last command block of the list.
        /// </summary>
        public const ushort CB_EL = 0x8000;

        /// <summary>
        /// S: the command unit is suspended after this command.
        /// </summary>
        public const ushort CB_S = 0x4000;

        /// <summary>
        /// I: CX is set when this command is done.
        /// </summary>
        public const ushort CB_I = 0x2000;

        /// <summary>
        /// CMD: the number of the command.
        /// </summary>
        public const ushort CB_CMD_MASK = 0x0007;

        /// <summary>
        /// NOP: nothing.
        /// </summary>
        public const ushort CMD_NOP = 0;

        /// <summary>
        /// IA-SETUP: loads the individual address.
        /// </summary>
        public const ushort CMD_IA_SETUP = 1;

        /// <summary>
        /// CONFIGURE: loads the operating values.
        /// </summary>
        public const ushort CMD_CONFIGURE = 2;

        /// <summary>
        /// MC-SETUP: loads the multicast addresses.
        /// </summary>
        public const ushort CMD_MC_SETUP = 3;

        /// <summary>
        /// TRANSMIT: sends a frame.
        /// </summary>
        public const ushort CMD_TRANSMIT = 4;

        /// <summary>
        /// TDR: time domain reflectometer, a test of the cable.
        /// </summary>
        public const ushort CMD_TDR = 5;

        /// <summary>
        /// DUMP: writes the inner registers to memory.
        /// </summary>
        public const ushort CMD_DUMP = 6;

        /// <summary>
        /// DIAGNOSE: the chip tests itself.
        /// </summary>
        public const ushort CMD_DIAGNOSE = 7;

        // TRANSMIT command (data sheet, page 1-19)

        /// <summary>
        /// TBD OFFSET: the first transmit buffer descriptor.
        /// </summary>
        public const int TRANSMIT_TBD_OFFSET = 6;

        /// <summary>
        /// DESTINATION ADDRESS, six bytes.
        /// </summary>
        public const int TRANSMIT_DESTINATION_ADDRESS = 8;

        /// <summary>
        /// LENGTH FIELD.
        /// </summary>
        public const int TRANSMIT_LENGTH_FIELD = 14;

        /// <summary>
        /// S8 of the status: memory was too slow, the frame was cut off.
        /// </summary>
        public const ushort TRANSMIT_DMA_UNDERRUN = 0x0100;

        // Transmit buffer descriptor, TBD (data sheet, page 1-20)

        /// <summary>
        /// EOF and ACT-COUNT.
        /// </summary>
        public const int TBD_EOF_ACT_COUNT = 0;

        /// <summary>
        /// NEXT BD OFFSET: the next descriptor.
        /// </summary>
        public const int TBD_NEXT_BD_OFFSET = 2;

        /// <summary>
        /// BUFFER ADDRESS, 24 bits.
        /// </summary>
        public const int TBD_BUFFER_ADDRESS = 4;

        /// <summary>
        /// EOF: last buffer of the frame.
        /// </summary>
        public const ushort TBD_EOF = 0x8000;

        /// <summary>
        /// ACT-COUNT: the number of bytes in the buffer.
        /// </summary>
        public const ushort TBD_ACT_COUNT_MASK = 0x3FFF;

        // Frame descriptor, FD (data sheet, page 1-26)

        /// <summary>
        /// STATUS of the frame.
        /// </summary>
        public const int FD_STATUS = 0;

        /// <summary>
        /// COMMAND: EL and S.
        /// </summary>
        public const int FD_COMMAND = 2;

        /// <summary>
        /// LINK OFFSET: the next frame descriptor.
        /// </summary>
        public const int FD_LINK_OFFSET = 4;

        /// <summary>
        /// RBD-OFFSET: the first receive buffer descriptor.
        /// </summary>
        public const int FD_RBD_OFFSET = 6;

        /// <summary>
        /// C: the frame is complete.
        /// </summary>
        public const ushort FD_C = 0x8000;

        /// <summary>
        /// B: the chip is busy with this descriptor.
        /// </summary>
        public const ushort FD_B = 0x4000;

        /// <summary>
        /// OK: received without an error.
        /// </summary>
        public const ushort FD_OK = 0x2000;

        /// <summary>
        /// EL: last descriptor of the list.
        /// </summary>
        public const ushort FD_EL = 0x8000;

        /// <summary>
        /// S: the receive unit is suspended after this frame.
        /// </summary>
        public const ushort FD_S = 0x4000;

        // Receive buffer descriptor, RBD (data sheet, figure 23 on page 1-27)

        /// <summary>
        /// STATUS: EOF, F and ACT COUNT.
        /// </summary>
        public const int RBD_STATUS = 0;

        /// <summary>
        /// NEXT BD OFFSET: the next descriptor.
        /// </summary>
        public const int RBD_NEXT_BD_OFFSET = 2;

        /// <summary>
        /// BUFFER ADDRESS, 24 bits.
        /// </summary>
        public const int RBD_BUFFER_ADDRESS = 4;

        /// <summary>
        /// EL and SIZE.
        /// </summary>
        public const int RBD_EL_SIZE = 8;

        /// <summary>
        /// EOF: last buffer of the frame.
        /// </summary>
        public const ushort RBD_EOF = 0x8000;

        /// <summary>
        /// F: ACT COUNT is valid.
        /// </summary>
        public const ushort RBD_F = 0x4000;

        /// <summary>
        /// ACT COUNT: the number of bytes in the buffer.
        /// </summary>
        public const ushort RBD_ACT_COUNT_MASK = 0x3FFF;

        /// <summary>
        /// EL: last descriptor of the list.
        /// </summary>
        public const ushort RBD_EL = 0x8000;

        /// <summary>
        /// SIZE: the number of bytes the buffer can hold.
        /// </summary>
        public const ushort RBD_SIZE_MASK = 0x3FFF;

        // Offsets

        /// <summary>
        /// RBD-OFFSET 0FFFFH: there is no descriptor (data sheet, page 1-26).
        /// </summary>
        public const ushort OFFSET_NONE = 0xFFFF;
    }
}
