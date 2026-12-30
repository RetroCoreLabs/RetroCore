//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

//#define DEBUG_DETAIL // off: builds a log line on every register access and frame (Ronny, 2026-12-22)
//#define DEBUG_DETAIL_PLUS_DESCRIPTION // off: builds a log line on every register access and frame (Ronny, 2026-12-22)

//#define DMA_DEBUG // off: builds a log line on every register access and frame (Ronny, 2026-12-22)
//#define RX_BLAST_LOGGING // off: builds a log line on every register access and frame (Ronny, 2026-12-22)


using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using RetroCore.Buses.NDBus.Network;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus.HDLC
{
    internal class DMAControlBlocks
    {

        public event ReadWordByVirtualAddress? OnReadDMA;
        public event WriteWordByVirtualAddress? OnWriteDMA;

        #region DMA MODULE registers
        /// <summary>
        /// Outbound data buffer for accumulating frame data across multiple DCBs
        /// </summary>
        public List<byte> OutboundBuffer { get; internal set; } = new List<byte>();

        /// <summary>
        /// Current BufferDescription for TRANSMIT
        /// </summary>
        public DCB? TX_DCB { get; internal set; } = null;

        /// <summary>
        /// True when the next RECEIVE block will hold the start of a frame.
        /// The INITIALIZE parameter buffer gives two displacements: Displacement 1 = "No. of bytes,
        /// first block in frame", Displacement 2 = "No. of bytes, other blocks in frame". Which one a
        /// receive buffer gets therefore depends on where the block falls in the FRAME, not on where
        /// the buffer sits in the list. Set again by RECEIVER START (the manual: it "selects
        /// Displacement 1 for the first buffer"; RECEIVER CONTINUE does not) and after every block
        /// that ended a frame (REOM); cleared after a block that filled up in the middle of a frame.
        /// Measured 2026-11-16: the SINTRAN K COSMOS X.25 link (X25-LINK-C00) sets Displacement1=1,
        /// Displacement2=0 and logs "Rcvd Illegal address A,C=000020" for every frame that was put in
        /// a buffer other than list offset 0, because it read address and control one byte too far.
        /// </summary>
        internal bool RX_NextBlockStartsFrame { get; set; } = true;

        /// <summary>
        /// Pointer to the FIRST ListPointer for TRANSMIT
        /// Set by DMA RECEIVER START command or DMA TRANSMITTER START command
        /// </summary>
        public uint TX_ListPointer { get; internal set; } = 0;

        /// <summary>
        /// WHat are our current buffer offset from the start of the TX buffer (not in bytes, but by numbers of blocks)
        /// </summary>
        public ushort TX_ListPointer_Offset { get; internal set; } = 0;
        /// <summary>
        /// Current BufferDescription for RECEIVE
        /// </summary>
        public DCB? RX_DCB { get; internal set; } = null;

        /// <summary>
        /// Pointer to the FIRST ListPointer for RECEIVE
        /// Set by DMA RECEIVER START command or DMA RECEIVER CONTINUE command
        /// </summary>
        public uint RX_ListPointer { get; internal set; } = 0;

        /// <summary>
        /// WHat are our current buffer offset from the start of the RX buffer (not in bytes, but by numbers of blocks)
        /// </summary>
        public ushort RX_ListPointer_Offset { get; internal set; } = 0;

        /// <summary>
        /// Used in DMA Burst mode
        /// </summary>
        public HDLCFrame HDLCReceiveFrame { get; internal set; } = new HDLCFrame();


        /// <summary>
        ///  ParameterBuffer keeps all the parameters set by HDLC DMA configuration
        /// </summary>
        public ParameterBuffer Parameters { get; internal set; } = new();


        #region DMA State machine
        internal DmaEngineSenderState dmaSenderState = DmaEngineSenderState.STOPPED;

        /// <summary>
        ///  Wait ticks for DMA sender state machine delays
        /// </summary>
        internal int dmaWaitTicks = -1;


        #endregion


        #endregion DMA MODULE registers


        #region TX
        internal void SetTXPointer(uint list_pointer, int offset)
        {
            TX_ListPointer = list_pointer;
            TX_ListPointer_Offset = 0;

            LoadTXBuffer();

        }

        internal void DebugTXFrames()
        {
            for (int i = 0; i < 100; i++)
            {
                uint addr = TX_ListPointer + (uint)(i * 4);

                ushort keyValue = (ushort)DMARead(addr);
                KeyFlags key = (KeyFlags)(keyValue & 0xFF00);

                KeyFlags key_small = (KeyFlags)(keyValue & 0x00FF);

                Log($"TXAnalyse: Offset={i} LP=0x{addr:X6} Key=0x{keyValue:X4} ({key} {key_small})");

                if ((keyValue == 0) || (key == KeyFlags.NewListPointer))
                {
                    Log($"TXAnalyse: End of frames at offset={i}");
                    return;
                }
            }
        }

        /// <summary>
        /// Reload current TX buffer description from ND-100 memory
        /// </summary>
        internal void LoadTXBuffer()
        {
            TX_DCB = LoadBufferDescription(TX_ListPointer, TX_ListPointer_Offset, false);
        }


        /// <summary>
        /// Load next TX buffer description
        /// Return true if we have reached a block to be transmitted
        /// </summary>
        /// <returns></returns>
        internal bool LoadNextTXBuffer()
        {
            TX_ListPointer_Offset++;
            LoadTXBuffer();

            return TX_DCB?.Key == KeyFlags.BlockToBeTransmitted;
        }

        /// <summary>
        /// DMA Back to ND machine with a new KEY telling that this buffer has been sent
        ///
        /// Update KEY = AlreadyTransmittedBlock
        /// </summary>		
        internal void MarkBufferSent()
        {

            ushort data = 0;
            if (TX_DCB.Key == KeyFlags.BlockToBeTransmitted)
            {
                data = (ushort)(TX_DCB.DataFlowCost | (ushort)(KeyFlags.AlreadyTransmittedBlock));
                TX_DCB.KeyValue = data;

                Log($"MarkBufferSent: Status Word = 0x{data:X4}");
                DMAWrite(TX_DCB.BufferAddress, data);
            }
        }



        #endregion TX

        #region RX
        internal void SetRXPointer(uint list_pointer, int offset)
        {
            RX_ListPointer = list_pointer;
            RX_ListPointer_Offset = (ushort)offset;

            LoadRXBuffer();
        }

        /// <summary>
        /// Reload current RX buffer description from ND-100 memory
        /// </summary>
        internal void LoadRXBuffer()
        {
            RX_DCB = LoadBufferDescription(RX_ListPointer, RX_ListPointer_Offset, true);
            _rxEntryWasFree = RX_DCB?.Key == KeyFlags.EmptyReceiverBlock;
        }

        // Whether the entry the receive list pointer stands at was a free block when it was read. Only
        // such an entry can be used up, and only a used one is left behind.
        private bool _rxEntryWasFree;

        /// <summary>
        /// Load next RX buffer description
        /// Return true if we have reached an empty receiver block
        /// </summary>
        /// <returns></returns>
        internal bool LoadNextRXBuffer()
        {
            // "New List Pointer is old List Pointer + 4, or loaded from memory" (ND-12.018.01 page A-42), and it
            // moves when a block is done. At any other key than 1000 and 3000 the list is empty: the pointer
            // stays there until the entry is free, or until RECEIVER CONTINUE gives a new list. There is no limit
            // on the length of a list. Until 2026-12-29 the pointer went on past a used entry, and back to entry 0
            // after 128 entries, with these words:
            // Assuming max 128 buffers in the list (for safefty)
            // We have reached the end of the RX buffer list
            // We need to restart from the beginning
            if (_rxEntryWasFree) RX_ListPointer_Offset++;

            LoadRXBuffer();

            if (RX_DCB is null) return false;

            // Key 3000, new list pointer: "the list entry in word 3 and 4 contains the address to a new list ...
            // taken as a new list pointer and the receive procedure continues as in Case 1" (ND-12.018.01,
            // receiver list, CASE 2). SINTRAN's lists point back to their own start (S3VS-6.SYMB 045736:
            // NLP;0;0;HILI1), but the card follows whatever address is there. Until 2026-12-22 this went back to
            // entry 0 of the same list and never read the address.
            if (RX_DCB?.Key == KeyFlags.NewListPointer)
            {
                Log($"NewListPointer found at offset {RX_ListPointer_Offset}. New list at 0x{RX_DCB.DataMemoryAddress:X6}.");

                RX_ListPointer = RX_DCB.DataMemoryAddress;
                RX_ListPointer_Offset = 0;

                LoadRXBuffer();

                if (RX_DCB is null)
                {
                    Log($"NewListPointer, loading first RX buffer failed. RX_DCB is null");
                    return false;
                }

                // Check if the new buffer is also not valid
                if (RX_DCB.Key != KeyFlags.EmptyReceiverBlock)
                {

                    // ND-12.018.01 - Page II-3-13:
                    //
                    // This looping in receiver list requires that driver software is fast enough to reset the list entries.
                    // If the DMA processor reaches the NEW LIST POINTER and than Full Receiver Block, a LIST EMPTY interrupt is generated.
                    // (See Receiver TransferStatus Register).

                    //SetRXDMAFlag(RTSBits.ListEmpty);

                    Log($"BUFFER_FIND_FAILED: Buffer key is {RX_DCB?.Key}, not EmptyReceiverBlock");
                    return false; // we are done here, received data will be lost
                }
            }

            return RX_DCB?.Key == KeyFlags.EmptyReceiverBlock;
        }

        /// <summary>
        /// Is the next RX buffer valid (Contains EmptyReceiverBlock)
        /// </summary>
        /// <returns></returns>
        internal bool IsNextRXbufValid()
        {
            uint listpointer = RX_ListPointer + (uint)((RX_ListPointer_Offset + 1) * 4);

            ushort KeyValue = (ushort)DMARead(listpointer);              // INTEGER LKEY   % LIST KEY

            KeyFlags key = (KeyFlags)(KeyValue & 0xFF00);

            // The last entry of SINTRAN's receive ring is a new-list-pointer (NLP) back to the start
            // (SINTRAN-HDLC.TXT 104666). Follow it the same way LoadNextRXBuffer does: to the list whose
            // address is in the entry's words 3 and 4 (ND-12.018.01, receiver list, CASE 2). Without this, every frame that filled the ring's last block reported
            // "list empty" while block 0 was free again, and SINTRAN's receive interrupt then marked
            // the device stopped (ACTSW=0, 104473) while the card kept receiving: a frame right
            // behind was taken as a dummy interrupt and lost (D100 HDLC line 2, 2026-12-08).
            if (key == KeyFlags.NewListPointer)
            {
                uint newList = (uint)(DMARead(listpointer + 2) & 0x00FF) << 16 | (ushort)DMARead(listpointer + 3);
                KeyValue = (ushort)DMARead(newList);
                key = (KeyFlags)(KeyValue & 0xFF00);
            }

            return (key == KeyFlags.EmptyReceiverBlock);
        }

        /// <summary>
        /// Is the next entry of the receive list a pointer to a new list?
        /// </summary>
        /// <returns>
        /// True when the card goes to another list after this block.
        /// </returns>
        internal bool NextRXEntryIsNewList()
        {
            uint next = RX_ListPointer + (uint)((RX_ListPointer_Offset + 1) * 4);
            return (KeyFlags)((ushort)DMARead(next) & 0xFF00) == KeyFlags.NewListPointer;
        }
        /// <summary>
        /// DMA Back to ND machine with a new KEY telling that this buffer has been received
        ///
        /// Update KEY = FullReceiverBlock
        /// </summary>		
        internal void MarkBufferReceived(byte RXStatus)
        {
            if (RX_DCB == null) return;

            if (RX_DCB.Key == KeyFlags.EmptyReceiverBlock)
            {
                // Set RCOST in the low 8 bits, its actually the ReceiverStatusRegister
                RX_DCB.KeyValue = (ushort)((RX_DCB.KeyValue & 0xFF00) | RXStatus);

                // Mark block as DONE (ie filled up)
                RX_DCB.KeyValue |= (ushort)(KeyFlags.BLOCK_DONE_BIT);

                DMAWrite(RX_DCB.BufferAddress, RX_DCB.KeyValue);

                // RXStatus bit 1 (0x02) is REOM: this block ended the frame, so the next block
                // received starts a new frame and takes Displacement 1. Without REOM the frame goes
                // on in the next block, which takes Displacement 2.
                RX_NextBlockStartsFrame = (RXStatus & 0x02) != 0;



#if DMA_DEBUG

                string flags = "";

                if (RX_DCB.HasRSOMFlag) flags += "RSOM ";
                if (RX_DCB.HasREOMFlag) flags += "REOM ";


                Log("--------------------------------------------------------------------------");
                Log($"DMA Buffer received           : 0x{RX_DCB.BufferAddress:X6} Flags: {flags}");
                Log($"ListPointer                   : 0x{RX_DCB.ListPointer:X6}  lp[0x{RX_ListPointer:X6}] offset[{RX_ListPointer_Offset}]");
                Log("");
                Log($"KeyValue                      : 0x{DMARead(RX_DCB.BufferAddress + 0):X4} {RX_DCB.Key} [MarkBufferReceived]");
                Log($"ByteCount                     : 0x{DMARead(RX_DCB.BufferAddress + 1):X4}");
                Log($"MostAddress                   : 0x{DMARead(RX_DCB.BufferAddress + 2):X4}");
                Log($"LeastAddress                  : 0x{DMARead(RX_DCB.BufferAddress + 3):X4}");
                Log($"DMA bytes written             : {RX_DCB.dma_bytes_written}");

                if (RX_DCB.dma_bytes_written > 0) // description.dma_bytes_written ByteCount ?
                {
                    RX_DCB.dmaAddress = RX_DCB.DataMemoryAddress;

                    string bytes = "";
                    for (int i = 0; i < RX_DCB.dma_bytes_written; i++)
                    {
                        bytes = bytes + $"0x{ReadNextByteDMA(true):X2} ";
                    }

                    Log($"Received block [{RX_DCB.BufferAddress:X6}:{RX_ListPointer_Offset}]: {bytes} [RSOM:{RX_DCB.HasRSOMFlag}] [REOM:{RX_DCB.HasREOMFlag}]");
                }
                Log("--------------------------------------------------------------------------");
#endif


            }
        }



        #endregion

        /// <summary>
        /// Load a buffer description from a given memory address
        /// If the Key=NewListPointer we automatically read the next buffer description from the original list pointer
        /// 
        /// ==>  If the DMA processor reaches the NEW LIST POINTER and than Full Receiver Block, a LIST EMPTY interrupt is generated.
        /// 
        /// </summary>
        /// <param name="list_pointer">Address of the first block of the list.</param>
        /// <param name="offset">Number of the block in the list, counted from 0.</param>
        /// <param name="isRX">True for the receiver list, false for the transmitter list.</param>
        /// <returns></returns>
        internal DCB LoadBufferDescription(uint list_pointer, ushort offset, bool isRX = false)
        {

            if (list_pointer == 0) return null;

            uint actualListPointer = list_pointer + (uint)(offset * 4);

            DCB description = new DCB();
            description.ListPointer = actualListPointer;
            description.OffsetFromLP = offset;




            description.BufferAddress = actualListPointer;

            uint address = actualListPointer;
            description.KeyValue = (ushort)DMARead(address++);              // INTEGER LKEY   % LIST KEY

            if (description.KeyValue != 0)
            {
                description.ByteCount = (ushort)DMARead(address++);             // address+1: ByteCount (in BYTES)
                description.MostAddress = (ushort)DMARead(address++);           // address+2: Buffer address MSW
                description.LeastAddress = (ushort)DMARead(address++);          // address+3: Buffer address LSW

            }

            // Displacement 1 = "No. of bytes, first block in frame", Displacement 2 = "No. of bytes,
            // other blocks in frame" (INITIALIZE parameter buffer, see DMAEngine). The choice follows
            // the block's place in the FRAME, not the buffer's place in the list:
            //  - receive: whether the previous block ended a frame (RX_NextBlockStartsFrame);
            //  - transmit: the block's own RSOM flag (start of message) in its key.
            // Until 2026-11-16 this picked Displacement1 for list offset 0 only, which shifted every
            // received frame in any other buffer by Displacement1 bytes for a driver that sets
            // Displacement1 != Displacement2 (the COSMOS X.25 link does: 1 and 0).
            string disp = "";
            bool startsFrame = isRX ? RX_NextBlockStartsFrame : description.HasRSOMFlag;
            if (startsFrame)
            {
                description.Displacement = (ushort)Parameters.Displacement1;
                disp = "1";
            }
            else
            {
                description.Displacement = (ushort)Parameters.Displacement2;
                disp = "2";
            }


#if DMA_DEBUG
            string mode = isRX ? "RX" : "TX";
            Log("--------------------------------------------------------------------------");
            Log($"LoadBufferDescription {mode}      : 0x{actualListPointer:X6} lp[0x{list_pointer:X6}] offset[{offset}]");
            Log("");
            Log($"KeyValue                      : 0x{description.KeyValue:X4} {description.Key}");

            if (description.Key != KeyFlags.EmptyReceiverBlock)
            {
                Log($"ByteCount                     : 0x{description.ByteCount:X4} ");
            }
            Log($"MostAddress                   : 0x{description.MostAddress:X4} ");
            Log($"LeastAddress                  : 0x{description.LeastAddress:X4} ");
            Log($"Displacement                  : {description.Displacement} : Use Displacement{disp} ");


#if false // DO NOT call ReadNextByteDMA() as it fucks with the pointers. IF needed to be logged, read the buffer differently!
			if ((description.ByteCount > 0) && (description.Key == KeyFlags.BlockToBeTransmitted))
			{
				description.dmaAddress = description.DataMemoryAddress;

				string bytes = "";
				for (int i = 0; i < description.ByteCount; i++)
				{
					bytes = bytes + $"0x{ReadNextByteDMA(isRX):X2} ";
				}

				Log($"DATA: {bytes}");
			}
#endif
            Log("--------------------------------------------------------------------------");
#endif


#if DEBUG_DETAIL
            if (description.Key == KeyFlags.EmptyReceiverBlock)
            {
                Log($"Loading Buffer from 0x{list_pointer:X8} Key={description.Key}");
            }
            else
            {
                Log($"Loading Buffer from 0x{list_pointer:X8} Key={description.Key} DataFlowCost=0x{description.DataFlowCost:X8} ByteCount={description.ByteCount} RSOMFlag={description.HasRSOMFlag} REOMFlag={description.HasREOMFlag}");
            }
#endif

            // Set up the DMA helpers

            description.dmaAddress = description.DataMemoryAddress;
            description.dma_read_data = -1;
            description.dma_bytes_written = 0;
            description.dma_bytes_read = 0;

            return description;
        }
        void Clear()
        {
            TX_DCB = null;
            TX_ListPointer = 0;
            TX_ListPointer_Offset = 0;
            RX_DCB = null;
            RX_ListPointer = 0;
            RX_ListPointer_Offset = 0;
            Parameters.Clear();
        }

        private void DMAWrite(uint address, ushort data)
        {
            if (OnWriteDMA != null)
            {
                OnWriteDMA(address, data);
            }
        }

        private int DMARead(uint address)
        {
            int data = 0;
            if (OnReadDMA != null)
            {
                OnReadDMA(address, out data);
            }
            return data;
        }

        private void Log(string strMessage)
        {
            Logger.Log($"DMACB: {strMessage}", Logger.LogLevel.Device);
        }

        #region Helper for DMA read and write (byte oriented reads)

        /// <summary>
        /// Read next byte via DMA from ND-100 memory
        /// </summary>
        /// <param name="isRx">True to use the buffer description of the receiver, false that of the transmitter.</param>
        /// <returns>byte of data read from ND-100 memory</returns>
        internal byte ReadNextByteDMA(bool isRx = true)
        {
            DCB description;
            if (isRx)
            {
                description = RX_DCB;
            }
            else
            {
                description = TX_DCB;
            }

            if (description is null) return 00;

            byte data = 0;

            // Adjust for "displacement"
            if ((description.dma_bytes_read == 0) && (description.Displacement > 0))
            {
                // We need to skip "displacement" number of bytes
                description.dma_bytes_read += description.Displacement;

                // and we need to calculate the new dmaAddress
                description.dmaAddress += (uint)(description.Displacement / 2);
            }


            // Start reading
            if ((description.dma_bytes_read % 2) == 0) //  0 ==> is even (High byte), 1 ==> odd (Low byte)
            {
                description.dma_read_data = (ushort)DMARead(description.dmaAddress);
                data = (byte)(description.dma_read_data >> 8);

            }
            else
            {
                if (description.dma_read_data == -1) // data not read (might happen because of displacement)
                    description.dma_read_data = (ushort)DMARead(description.dmaAddress);

                data = (byte)(description.dma_read_data & 0xFF);

                description.dmaAddress++;
            }
            description.dma_bytes_read++;

            //Log($"DMA Read: 0x{data:X2} #{description.dma_bytes_read}"); // Debug
            return data;
        }


        /// <summary>
        /// Write next byte via DMA to ND-100 memory (which is WORD size)
        /// </summary>
        /// <param name="data">Byte of data to write to ND-100 word memory</param>
        /// <param name="isRx">True to use the buffer description of the receiver, false that of the transmitter.</param>
        internal void WriteNextByteDMA(byte data, bool isRx = true)
        {
            ushort dma_write_data;
            DCB description;
            if (isRx)
            {
                description = RX_DCB;
            }
            else
            {
                description = TX_DCB;
            }

#if RX_BLAST_LOGGING
            //Log($" DMA_WRITE_ENTRY: data=0x{data:X2}, bytes_written={description.dma_bytes_written}, displacement={description.Displacement}, dmaAddress=0x{description.dmaAddress:X8}");
#endif

#if DEBUG_DETAIL
            //Log($"DMA Write: 0x{data:X2}  #{description.dma_bytes_written}"); //Debug
#endif
            // Adjust for "displacement"
            if ((description.dma_bytes_written == 0) && (description.Displacement > 0))
            {
                // We need to skip "displacement" number of bytes
                description.dma_bytes_written += description.Displacement;

                // and we need to calculate the new dmaAddress
                description.dmaAddress += (uint)(description.Displacement / 2);

#if RX_BLAST_LOGGING
                //Log($"DMA_WRITE_DISPLACEMENT: skipped {description.Displacement} bytes, new_bytes_written={description.dma_bytes_written}, new_dmaAddress=0x{description.dmaAddress:X8}");
#endif
            }


            // Start writing
            if ((description.dma_bytes_written % 2) == 0) // ==0 is even, 1 ==odd
            {
                int memData = DMARead(description.dmaAddress);
                dma_write_data = (ushort)((memData & 0x00FF) | ((data & 0xFF) << 8));
                DMAWrite(description.dmaAddress, dma_write_data);
            }
            else
            {
                int memData = DMARead(description.dmaAddress);
                dma_write_data = (ushort)((memData & 0xFF00) | (data & 0xFF));
                DMAWrite(description.dmaAddress, dma_write_data);

                description.dmaAddress++;
            }
            description.dma_bytes_written++;

            // Update the list entry's byte count with the number of bytes RECEIVED, not counting the
            // displacement. The manual: the DMA processor writes "the number of bytes received into
            // the byte count". SINTRAN's own HDLC driver proves it: MP-P2-HDLC-DRIV.NPL, 104615,
            // "A:=LIINT.LBYTC+DISP1=:T % RECEIVED MESSAGE SIZE" adds the displacement back itself.
            // dma_bytes_written counts the skipped displacement bytes too (it is compared with the
            // Max. Rec. Block Length, which the manual says includes the displacement), so take it off.
            // Until 2026-11-16 the count included it: with the COSMOS X.25 link (Displacement1 = 1)
            // every frame looked one byte longer than it was, a 2-byte UA arrived as 3 bytes.
            DMAWrite(description.ListPointer + 1, (ushort)(description.dma_bytes_written - description.Displacement));

#if RX_BLAST_LOGGING
            //Log($"DMA_WRITE_EXIT: bytes_written={description.dma_bytes_written}, final_dmaAddress=0x{description.dmaAddress:X8}");
#endif
        }




        #endregion Helper for DMA read and write (byte oriented reads)
    }
}
