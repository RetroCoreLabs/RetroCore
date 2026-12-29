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
using System.Diagnostics;
using System.Text;
using RetroCore.Buses.NDBus.Network;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus.HDLC
{
    internal class DMAReceiver : IDisposable
    {
        public event SetInterruptBitEventHandler? OnSetInterruptBit;

        private Registers regs;
        private DMAControlBlocks dmaRegs;
        private HdlcSignals signals;


        /// <summary>
        /// High-speed ring buffer for TCP receive data (non-allocating, pull-based)
        /// </summary>
        private TcpReceiveBuffer tcpReceiveBuffer;

        /// <summary>
        /// Bytes that have arrived from the line (TCP) but have not been taken by the receiver yet.
        /// Diagnostics only (debugger view of the HDLC card, BUGS.md "HDLC line 2 goes silent").
        /// </summary>
        internal int DiagTcpBytesWaiting => tcpReceiveBuffer?.Available ?? 0;

        // Counters for the debugger view of the HDLC card. Diagnostics only: they count what the
        // receiver did with each frame that came in from the line, so a lost frame shows where it
        // was lost (BUGS.md "HDLC line 2 goes silent", 2026-12-08).

        /// <summary>Frames that came in from the line complete (closing flag seen), good or bad.</summary>
        internal int DiagFramesCompleted;

        /// <summary>Frames written whole into SINTRAN's receive blocks.</summary>
        internal int DiagFramesDelivered;

        /// <summary>Frames thrown away because their checksum (FCS) was wrong.</summary>
        internal int DiagFramesBadFcs;

        /// <summary>Frames (or parts of frames) lost because no empty receive block was free.</summary>
        internal int DiagFramesNoBuffer;

        /// <summary>Frames thrown away because they were longer than the 1024-byte frame buffer.</summary>
        internal int DiagFramesTooLong;

        /// <summary>Frames thrown away because they had a good checksum and nothing before it.</summary>
        internal int DiagFramesEmpty;

        public DMAReceiver(Registers r, DMAControlBlocks dr, HdlcSignals s)
        {
            regs = r;
            dmaRegs = dr;
            signals = s;

            // Initialize high-speed TCP receive buffer (64KB default capacity)
            tcpReceiveBuffer = new TcpReceiveBuffer(65536);
        }

        public void Dispose()
        {
            tcpReceiveBuffer?.Dispose();
        }


        /// <summary>
        /// Stop the receiver when we have ListEMpty situation
        /// </summary>
        private void StopReceiver()
        {
            // Receiver active drops (the card clears receive transfer status bit 2)
            signals.SetRXA(false);
        }

        internal void SetReceiverState()
        {
            // Called by CommandReceiverStart and CommandReceiverContinue
            // Enable the HDLC receiver and ensure DMA is ready for incoming data

            // Enable receiver DMA - this allows the receiver to process incoming data
            regs.ReceiverTransferControl |= RTCBits.EnableReceiverDMA;

            // Enable the HDLC receiver hardware
            EnableHDLCReceiver(true);

            // Clear any previous receiver overrun or error states
            regs.ReceiverTransferStatus &= ~(RTSBits.ReceiverOverrun | RTSBits.ListEmpty);

            // Set receiver as active and ready to receive (the card sets receive transfer status bit 2)
            signals.SetRXA(true);

            // Find the first empty receive buffer if not already loaded
            if (dmaRegs.RX_DCB == null)
            {
                dmaRegs.LoadRXBuffer();
            }

            // Ensure we have a valid empty buffer to start receiving into
            if (dmaRegs.RX_DCB?.Key != KeyFlags.EmptyReceiverBlock)
            {
                FindNextReceiveBuffer();
            }

#if DMA_DEBUG
            Log($"DMA SetReceiverState: EnableReceiverDMA={regs.ReceiverTransferControl.HasFlag(RTCBits.EnableReceiverDMA)}, " +
                $"ReceiverActive={regs.ReceiverTransferStatus.HasFlag(RTSBits.ReceiverActive)}, " +
                $"BufferKey={dmaRegs.RX_DCB?.Key}");
#endif
        }



        /// <summary>
        /// Set DMA flag, and raise an interrupt on level 13 (if its RX)
        /// </summary>
        /// <param name="flag"></param>
        /// <param name="isTx"></param>
        internal void SetRXDMAFlag(RTSBits flag)
        {

            string irq_reason = "";

            if ((flag & RTSBits.ListEmpty) != 0)
            {
                StopReceiver();
            }

            // SD and DSR are not forced on here: the IOX+10 read latches them from the modem, and nothing else
            // the guest can see reads this word (only the debugger view did, which then showed lines that were off).

            if (!dmaRegs.IsNextRXbufValid())
            {
                // If we have no valid next RX buffer, we cannot receive any more data
                flag |= RTSBits.ListEmpty;
            }

            regs.ReceiverTransferStatus |= flag;

            if (flag.HasFlag(RTSBits.ListEmpty))
            {
                // "Enable Receiver DMA ... is cleared by MASTER CLEAR and by a 'List Empty' key during DMA
                // operation" (ND-12.018.01, receiver transfer control register, bit 3). SINTRAN answers with
                // a new RECEIVER START (MP-P2-HDLC-DRIV.NPL, HIINT to ZSTARC).
                StopReceiver();
                regs.ReceiverTransferControl &= ~RTCBits.EnableReceiverDMA;

                // List empty always triggers DMA request
                regs.ReceiverTransferStatus |= RTSBits.DMAModuleRequest;
                irq_reason += "ListEmpty ";
            }


            if (regs.ReceiverTransferControl.HasFlag(RTCBits.BlockEndIE) && regs.ReceiverTransferStatus.HasFlag(RTSBits.BlockEnd))
            {
                regs.ReceiverTransferStatus |= RTSBits.DMAModuleRequest;
                irq_reason += "BlockEnd ";
            }

            if (regs.ReceiverTransferControl.HasFlag(RTCBits.FrameEndIE) && regs.ReceiverTransferStatus.HasFlag(RTSBits.FrameEnd))
            {
                regs.ReceiverTransferStatus |= RTSBits.DMAModuleRequest;
                irq_reason += "FrameEnd ";
            }

            if (regs.ReceiverTransferControl.HasFlag(RTCBits.ListEndIE) && regs.ReceiverTransferStatus.HasFlag(RTSBits.ListEnd))
            {
                regs.ReceiverTransferStatus |= RTSBits.DMAModuleRequest;
                irq_reason += "ListEnd ";
            }

#if RX_BLAST_LOGGING
            Log($"RX_FLAGS_SET: {flag} | Total_Status={regs.ReceiverTransferStatus} | IRQ_Reason=[{irq_reason.Trim()}]");
            Log($"RX_CONTROL_STATE: DMAModuleIE={regs.ReceiverTransferControl.HasFlag(RTCBits.DMAModuleIE)}, DMAModuleRequest={regs.ReceiverTransferStatus.HasFlag(RTSBits.DMAModuleRequest)}");
#endif

#if DMA_DEBUG
            Log("--------------------------------------------------------------------------");
            Log($"DMA SetRXDMAFlag : {flag} ({(ushort)flag}) IRQ[{irq_reason}]");
            Log($"ReceiverStatus   : {regs.ReceiverTransferStatus} ({(ushort)regs.ReceiverTransferStatus})");
            Log($"ReceiverEnable   : {regs.ReceiverTransferControl}");
            Log("--------------------------------------------------------------------------");
#endif

            if (regs.ReceiverTransferControl.HasFlag(RTCBits.DMAModuleIE) && regs.ReceiverTransferStatus.HasFlag(RTSBits.DMAModuleRequest))
            {
#if RX_BLAST_LOGGING
                Log($"RX_INTERRUPT: Triggering IRQ 13 for {irq_reason.Trim()}");
#endif
                SetInterruptBit(13);
            }
            else
            {
#if RX_BLAST_LOGGING
                Log($" RX_NO_INTERRUPT: IRQ 13 NOT triggered - DMAModuleIE={regs.ReceiverTransferControl.HasFlag(RTCBits.DMAModuleIE)}, DMAModuleRequest={regs.ReceiverTransferStatus.HasFlag(RTSBits.DMAModuleRequest)}");
#endif
            }


        }



        private void EnableHDLCReceiver(bool enable = true)
        {

            if (enable)
                regs.ReceiverTransferControl |= RTCBits.EnableReceiver;
            else
                regs.ReceiverTransferControl &= ~RTCBits.EnableReceiver;

            signals.SetRXE(regs.ReceiverTransferControl.HasFlag(RTCBits.EnableReceiver));
        }



        bool FindNextReceiveBuffer()
        {
            if (regs == null) return false;

            if ((dmaRegs.RX_DCB != null) && (dmaRegs.RX_DCB.Key == KeyFlags.EmptyReceiverBlock))
            {
                return true;
            }

            // Load the next RX buffer from the list
            if (!dmaRegs.LoadNextRXBuffer())
            {
                SetRXDMAFlag(RTSBits.ListEmpty);

                // No more buffers available
                return false; // we are done here, received data will be lost
            }

            return true;
        }







        /// <summary>
        /// Receive a single byte via DMA into the current receive buffer.
        /// Returns BUFFER_FULL if buffer is full BEFORE writing - caller must find new buffer and retry.
        /// </summary>
        /// <param name="data">Byte to write</param>
        /// <returns>OK if written, BUFFER_FULL if no space (byte NOT written), NO_BUFFER if no DCB</returns>
        DmaReceiveStatus DMA_ReceiveDataBufferByte(byte data)
        {
            if (dmaRegs.RX_DCB == null) return DmaReceiveStatus.NO_BUFFER;

            // Check if buffer is full BEFORE writing - this is the correct overflow check
            if (dmaRegs.RX_DCB.dma_bytes_written >= dmaRegs.Parameters.MaxReceiverBlockLength)
            {
#if RX_BLAST_LOGGING
                Log($" BUFFER_FULL: offset[{dmaRegs.RX_ListPointer_Offset}] full ({dmaRegs.RX_DCB.dma_bytes_written}/{dmaRegs.Parameters.MaxReceiverBlockLength}), need new buffer");
#endif
                // Buffer is full - mark with RSOM only (frame continues to next buffer)
                dmaRegs.MarkBufferReceived(0x01);  // RSOM only

                // Tell ND that Block has ended (but FRAME is not yet ended)
                RTSBits blockEnd = RTSBits.BlockEnd | RTSBits.ReceiverActive | RTSBits.SyncFlagReceived | RTSBits.DataAvailable;

                // The frame goes on in another list: "If this list change occurs during input data, it takes
                // too much time to maintain continuously input handling. Therefore, this situation will give
                // List End interrupt" (ND-12.018.01, page II-3-11, CASE 2). The manual does not say what
                // becomes of the rest of the frame; it goes into the new list.
                if (dmaRegs.NextRXEntryIsNewList()) blockEnd |= RTSBits.ListEnd;

                SetRXDMAFlag(blockEnd);

                dmaRegs.RX_DCB = null;
                return DmaReceiveStatus.BUFFER_FULL; // Caller must find new buffer and retry this byte
            }

            // Buffer has space - write the byte
            if (dmaRegs.RX_DCB.Key == KeyFlags.EmptyReceiverBlock)
            {
                dmaRegs.WriteNextByteDMA(data, true);
            }

            return DmaReceiveStatus.OK;
        }
        /// <summary>
        /// Enqueues TCP data into high-speed receive buffer and returns immediately.
        /// Data is processed asynchronously by the state machine via pull-based ProcessBufferedData().
        ///
        /// NEW ARCHITECTURE: Push data to queue, let state machine pull from it.
        /// The whole frame goes straight to DMA; the card has no character-at-a-time path.
        /// </summary>
        /// <param name="tcp_data">TCP packet data</param>
        /// <param name="tcp_packet_length">Number of bytes in packet</param>
        internal void ReceiveDataFromModem(byte[] tcp_data, int tcp_packet_length)
        {
            if (tcp_data == null || tcp_packet_length <= 0)
                return;

            // Enqueue raw data for byte-stuffed HDLC processing
            // Data is processed asynchronously via ProcessBufferedData()
            int bytesEnqueued = tcpReceiveBuffer.Enqueue(tcp_data, tcp_packet_length);
#if RX_BLAST_LOGGING
            if (bytesEnqueued < tcp_packet_length)
            {
                Log($" TCP_RX_BUFFER_FULL: Only queued {bytesEnqueued}/{tcp_packet_length} bytes - buffer full!");
            }
            else
            {
                Log($" TCP_RX_QUEUED: {bytesEnqueued} bytes enqueued, buffer has {tcpReceiveBuffer.Available} bytes available");
            }
#endif
        }


        private void Log(string logMsg)
        {
            Logger.Log($"DMAReceive: {logMsg}", Logger.LogLevel.Device);
        }


        private void SetInterruptBit(byte bit)
        {
            if (OnSetInterruptBit != null)
            {
                OnSetInterruptBit(bit);
            }
        }

        /// <summary>
        /// Processes buffered TCP data from the ring buffer (pull-based architecture).
        /// Reads from buffer until ONE complete HDLC packet is received, then exits.
        ///
        /// STATE MACHINE BEHAVIOR:
        /// a) Not a full packet yet → return 0 (come back when more data available)
        /// b) Full packet received → process it, clear frame, return bytes processed
        ///
        /// Each call processes at most ONE packet. Next call starts fresh.
        /// </summary>
        /// <returns>Number of bytes processed (0 if no complete packet yet)</returns>
        internal int ProcessBufferedData()
        {
            // Check if receiver DMA is enabled
            if (!regs.ReceiverTransferControl.HasFlag(RTCBits.EnableReceiverDMA))
                return 0;

            // Check if we have a valid RX buffer
            if (dmaRegs.RX_DCB is null)
            {
#if RX_BLAST_LOGGING
                if (tcpReceiveBuffer.Available > 0)
                {
                    Log($"PROCESS_SKIP: No RX buffer, {tcpReceiveBuffer.Available} bytes waiting");
                }
#endif
                return 0;
            }



            int maxBytes = tcpReceiveBuffer.Available;
            int bytesProcessed = 0;

            try
            {

#if RX_BLAST_LOGGING
                Log($"ProcessBufferedData: Reading from tcpReceiveBuffer, LEN={maxBytes} bytes");
#endif

                // Pull bytes from buffer and feed to HDLC frame state machine
                // Continue until we have a complete frame OR buffer is empty
                while (bytesProcessed < maxBytes)
                {

                    if (!EnsureEmptyReceiveBlock())
                    {
                        return bytesProcessed; // Exit, data remains in TCP buffer
                    }

                    // Try to Dequeue next byte from TCP receive buffer
                    if (!tcpReceiveBuffer.DequeueByte(out byte dataByte))
                    {
                        Log($"Unexpected end of buffer during processing. BytesProcessed={bytesProcessed}");
                        break;
                    }


                    // Feed byte to HDLC frame state machine
                    dmaRegs.HDLCReceiveFrame.AddByte(dataByte);
                    bytesProcessed++;

                    // Check if we have a complete frame
                    if (dmaRegs.HDLCReceiveFrame.ReceiveState == HDLCFrame.HDLCReceiveState.HDLC_STATE_FRAME_COMPLETE)
                    {
#if RX_BLAST_LOGGING
                        Log($"PACKET_COMPLETE: Received complete HDLC frame after {bytesProcessed} bytes");
#endif

                        // Process the complete frame. A frame that was dropped (bad checksum, too
                        // long, empty) used no receive block, so the next frame goes into the same
                        // block: moving on would leave an empty block that SINTRAN waits on.
                        if (!ProcessCompleteFrame())
                        {
                            return bytesProcessed;
                        }

                        // Load next RX buffer for next HDLC frame
                        if (!dmaRegs.LoadNextRXBuffer())
                        {
                            SetRXDMAFlag(RTSBits.ListEmpty);
                        }

                        // Exit - next call will start fresh with new frame
                        return bytesProcessed;
                    }
                }

                // Buffer empty but no complete frame yet
#if RX_BLAST_LOGGING
                if (bytesProcessed > 0)
                {
                    Log($"PACKET_INCOMPLETE: Processed {bytesProcessed} bytes, waiting for more data");
                }
#endif

                // Return 0 to indicate: "not a full packet yet, come back when there's more data"
                return 0;
            }
            catch (InvalidOperationException ex)
            {
#if RX_BLAST_LOGGING
                Log($"PROCESS_EXCEPTION: {ex.Message}");
#endif
                ClearReceiveFrameState("exception during processing");
                return bytesProcessed;
            }
        }

        /// <summary>
        /// Processes a complete HDLC frame.
        /// Called from ProcessBufferedData when we have a found a complete frame
        /// </summary>
        /// <returns>
        /// True when the frame went into receive blocks (whole, or in part before the blocks ran
        /// out); false when it was dropped before any block was touched (bad checksum, too long,
        /// empty), so the receive list must stay where it is.
        /// </returns>
        private bool ProcessCompleteFrame()
        {
            var frame = dmaRegs.HDLCReceiveFrame.GetFrameBytesNoFCS();
            DiagFramesCompleted++;

            if (dmaRegs.HDLCReceiveFrame.TooLong)
            {
                // More than the card's 1024-byte frame buffer (payload and FCS). Dropped like a bad
                // checksum: no receive block is used and SINTRAN is not interrupted.
                DiagFramesTooLong++;
                StartNextReceiveFrame("frame too long");
                return false;
            }

#if RX_BLAST_LOGGING
            Log($"FRAME_COMPLETE: FCS_Valid={dmaRegs.HDLCReceiveFrame.FCSValid}, FCS=0x{dmaRegs.HDLCReceiveFrame.FCS:X4}, Size={frame?.Length ?? 0}, DCB offset={dmaRegs.RX_ListPointer_Offset}");
#endif

            if (!dmaRegs.HDLCReceiveFrame.FCSValid)
            {
#if RX_BLAST_LOGGING
                Log($"FRAME_FCS_ERROR: Frame discarded ({frame?.Length ?? 0} bytes lost)");
#endif
                DiagFramesBadFcs++;
                StartNextReceiveFrame("FCS error");
                return false; // No block used; the next frame goes into the same block
            }

            if (frame == null)
            {
                // A good checksum and no byte before it (two bytes between the flags). There is
                // nothing to put in a receive block. What the real card does with such a frame is
                // NOT VERIFIED; it is dropped and counted here, never delivered as an empty block.
                DiagFramesEmpty++;
                StartNextReceiveFrame("empty frame");
                return false;
            }

            bool frameWriteSuccess = WriteFrameToReceiveBlocks(frame);

            if (frameWriteSuccess)
            {
                signals.SetRxStatus(HdlcSignals.RxStatusRSOM | HdlcSignals.RxStatusREOM); // receive status RSOM and REOM (IOX+2), so SINTRAN can see it
                dmaRegs.MarkBufferReceived(0x03); // RSOM and REOM


#if RX_BLAST_LOGGING
                Log($"FRAME_SUCCESS: Buffer offset [{dmaRegs.RX_ListPointer_Offset}] marked received");
#endif

                SetRXDMAFlag(RTSBits.FrameEnd | RTSBits.BlockEnd | RTSBits.DataAvailable | RTSBits.ReceiverActive | RTSBits.SyncFlagReceived);
                DiagFramesDelivered++;
            }
            else
            {
                DiagFramesNoBuffer++;
            }

            StartNextReceiveFrame("frame complete");
            return true;
        }

        /// <summary>
        /// Make sure the current receive block is an empty one, moving to the next block in the list if not.
        /// With none left, the receiver reports overrun and list empty.
        /// </summary>
        /// <returns>True when an empty receive block is ready.</returns>
        private bool EnsureEmptyReceiveBlock()
        {
            if (dmaRegs?.RX_DCB.Key != KeyFlags.EmptyReceiverBlock)
            {
                if (dmaRegs.LoadNextRXBuffer())
                {
#if RX_BLAST_LOGGING
                    Log($"BUFFER_SWITCH: Switched to buffer offset [{dmaRegs.RX_ListPointer_Offset}]");
#endif
                }
            }

            if ((dmaRegs.RX_DCB == null) || (dmaRegs.RX_DCB.Key != KeyFlags.EmptyReceiverBlock))
            {
#if RX_BLAST_LOGGING
                Log($"BUFFER_EXHAUSTED: No more receive buffers available");
#endif
                SetRXDMAFlag(RTSBits.ReceiverOverrun | RTSBits.ListEmpty);
                return false;
            }

            return true;
        }

        /// <summary>
        /// Write a received frame's bytes into the receive blocks, going on to the next block when one is full.
        /// </summary>
        /// <returns>True when every byte was written; false when the blocks ran out or a write failed.</returns>
        private bool WriteFrameToReceiveBlocks(byte[] frame)
        {
            bool frameWriteSuccess = true;

#if RX_BLAST_LOGGING
            Log($"FRAME_TO_BUFFER: Writing {frame.Length} bytes to buffer {dmaRegs.RX_ListPointer_Offset}");
#endif

            for (int j = 0; j < frame.Length; j++)
            {
                DmaReceiveStatus rstat = DMA_ReceiveDataBufferByte(frame[j]);

                switch (rstat)
                {
                    case DmaReceiveStatus.OK:
                        break;
                    case DmaReceiveStatus.FAILED:
                        frameWriteSuccess = false;
                        break;
                    case DmaReceiveStatus.BUFFER_FULL:
                        // Buffer was full BEFORE write - byte was NOT written
                        // Find next buffer and retry this byte
                        if (!FindNextReceiveBuffer())
                        {
                            Log("Unable to find new empty buffer for receive");
                            SetRXDMAFlag(RTSBits.ListEmpty | RTSBits.ReceiverOverrun);
                            frameWriteSuccess = false;
                            break;
                        }
                        j--;  // Retry this byte in the new buffer
                        break;
                    case DmaReceiveStatus.NO_BUFFER:
                        frameWriteSuccess = false;
                        break;
                }

                if (!frameWriteSuccess)
                {
#if RX_BLAST_LOGGING
                    Log($"FRAME_WRITE_FAILED: Frame byte {j} write failed - PARTIAL DATA LOST");
#endif
                    break;
                }
            }

            return frameWriteSuccess;
        }

        /// <summary>
        /// Clears HDLC receive frame state with logging.
        /// Centralized cleanup to ensure consistent state management.
        /// </summary>
        /// <param name="reason">Reason for clearing state</param>
        private void ClearReceiveFrameState(string reason)
        {
#if RX_BLAST_LOGGING
            Log($"FRAME_STATE_CLEAR: {reason}");
#endif
            dmaRegs.HDLCReceiveFrame.Clear();
        }

        /// <summary>
        /// A frame has ended on its closing flag (delivered or dropped): get ready for the next one, which may share
        /// that flag (<see cref="HDLCFrame.StartNextFrame"/>).
        /// </summary>
        private void StartNextReceiveFrame(string reason)
        {
#if RX_BLAST_LOGGING
            Log($"FRAME_STATE_NEXT: {reason}");
#endif
            dmaRegs.HDLCReceiveFrame.StartNextFrame();
        }


        int processTcpBufDelay = 0;
        /// <summary>
        /// Tick the state machine in the receiver.
        /// Pulls and processes ONE HDLC packet from the TCP receive buffer.
        /// If packet incomplete, waits for more data on next tick.
        /// </summary>
        internal void Tick()
        {

            // Simple delay to avoid busy looping when no data available
            if (processTcpBufDelay > 0)
            {
                processTcpBufDelay--;
                return;
            }

            // Pull and process one packet from buffer
            // ProcessBufferedData returns:
            //   0 = no complete packet yet (waiting for more data)
            //   >0 = packet processed successfully
            if (tcpReceiveBuffer.Available > 0)
            {
                ProcessBufferedData();
                // Adaptive delay: process faster when queue has significant backlog
                int avail = tcpReceiveBuffer.Available;
                if (avail > 32768)
                    processTcpBufDelay = 50;    // >32KB queued: minimal delay
                else if (avail > 8192)
                    processTcpBufDelay = 200;   // >8KB queued: reduced delay
                else
                    processTcpBufDelay = 500;   // Low queue: normal delay
            }
        }

    }
}
