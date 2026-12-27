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



using RetroCore.Buses.NDBus.Network;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus.HDLC
{
    internal class DMATransmitter
    {

        /// <summary>
        /// Event raised when an HDLC frame is ready to be sent
        /// </summary>
        public event SendHDLCFrameEventHandler? OnSendHDLCFrame;

        public event SetInterruptBitEventHandler? OnSetInterruptBit;

        Registers regs;
        DMAControlBlocks dmaRegs;

        string dbgRawBlockValues = "";

        /// <summary>
        /// Frames handed to the line by the fast (burst) send path. Diagnostics only: shows in the
        /// debugger view of the HDLC card whether SINTRAN still asks the card to send anything
        /// while a line is silent (BUGS.md "HDLC line 2 goes silent", 2026-12-08).
        /// </summary>
        internal int DiagFramesSent;

        public DMATransmitter(Registers r, DMAControlBlocks dr)
        {
            regs = r;
            dmaRegs = dr;
        }

        internal void Tick()
        {
            // The card sends each complete HDLC frame as ONE buffer to the modem. There is no
            // character-at-a-time path: the COM5025 chip is not part of the card any more.
            Tick_DMATransmit_BurstMode();
        }


        /// <summary>
        /// Set DMA flag, and raise an interrupt on level 12 (TX) 
        /// </summary>
        /// <param name="flag"></param>
        /// <param name="isTx"></param>
        private void SetTXDMAFlag(TTSBits flag)
        {
            string irq_reason = "";

            regs.TransmitterTransferStatus |= flag;

            if (flag.HasFlag(TTSBits.TransmissionFinished))
            {
                regs.TransmitterTransferStatus |= TTSBits.DMAModuleRequest;
                irq_reason += "TransmissionFinished ";
            }


            if (regs.TransmitterTransferControl.HasFlag(TTCBits.BlockEndIE) && regs.TransmitterTransferStatus.HasFlag(TTSBits.BlockEnd))
            {
                regs.TransmitterTransferStatus |= TTSBits.DMAModuleRequest;
                irq_reason += "BlockEnd ";
            }

            if (regs.TransmitterTransferControl.HasFlag(TTCBits.FrameEndIE) && regs.TransmitterTransferStatus.HasFlag(TTSBits.FrameEnd))
            {
                regs.TransmitterTransferStatus |= TTSBits.DMAModuleRequest;
                irq_reason += "FrameEnd ";
            }

            if (regs.TransmitterTransferControl.HasFlag(TTCBits.ListEndIE) && regs.TransmitterTransferStatus.HasFlag(TTSBits.ListEnd))
            {
                regs.TransmitterTransferStatus |= TTSBits.DMAModuleRequest;
                irq_reason += "ListEnd ";
            }

#if DMA_DEBUG
            Log("--------------------------------------------------------------------------");
            Log($"DMA SetTXDMAFlag            : {flag} ({(ushort)flag}) IRQ[{irq_reason}]");
            Log($"Transmitter TransferStatus  : {regs.TransmitterTransferStatus} ({(ushort)regs.TransmitterTransferStatus})");
            Log($"Transmitter TransferControl : {regs.TransmitterTransferControl}");
            Log("--------------------------------------------------------------------------");
#endif

            if (regs.TransmitterTransferControl.HasFlag(TTCBits.DMAModuleIE) && regs.TransmitterTransferStatus.HasFlag(TTSBits.DMAModuleRequest))
            {
                SetInterruptBit(12);
            }
        }

        private void SetInterruptBit(byte interruptBit)
        {
            if (OnSetInterruptBit != null)
            {
                OnSetInterruptBit(interruptBit);
            }
        }



        /// <summary>
        /// Read all buffers (blocks) that are available to be sent
        /// Generate HDLC frames and send them to the HDLC controller
        ///
        /// Returns true if ALL buffers have been sent
        /// </summary>
        internal bool SendAllBuffers()
        {
            if (dmaRegs.TX_ListPointer == 0) return true;

            dmaRegs.LoadTXBuffer();

            while (true)
            {
                if (dmaRegs.TX_DCB is null) return true;

                while (dmaRegs.TX_DCB?.Key == KeyFlags.AlreadyTransmittedBlock)
                {
                    //Log($"Skipping already transmitted block at offset {cur_block}");
                    dmaRegs.LoadNextTXBuffer();

                }

                if (dmaRegs.TX_DCB.Key == KeyFlags.BlockToBeTransmitted)
                {
                    TTSBits tmpTSB = SendBlock();

                    // Check if there are more DCBs to process
                    if (!dmaRegs.LoadNextTXBuffer())
                    {
                        // No more DCBs - transmission finished
                        tmpTSB |= TTSBits.TransmissionFinished | TTSBits.ListEnd;
                        SetTXDMAFlag(tmpTSB);
                        Set_DmaEngineSenderState(DmaEngineSenderState.STOPPED);

                        return true; // All buffers have been sent
                    }

                    // More DCBs to process - set flags for current DCB and continue in the loop
                    SetTXDMAFlag(tmpTSB);
                }
                else
                {
#if DMA_DEBUG
                    if (dmaRegs.TX_DCB.KeyValue == 0x00)
                    {
                        Log($"ListEnd: End of list found at offset {dmaRegs.TX_ListPointer_Offset} KeyValue[0x{dmaRegs.TX_DCB.KeyValue:X4}]");
                    }
                    else
                    {
                        Log($"ListEnd: No more blocks to be sent at offset 0x{dmaRegs.TX_ListPointer:X6} : offset[{dmaRegs.TX_ListPointer_Offset}] KeyValue[0x{dmaRegs.TX_DCB.KeyValue:X4}]");
                    }
#endif
                    // Tell SINTRAN that we have successfully transmitted all buffers and we are out of work
                    SetTXDMAFlag(TTSBits.TransmissionFinished | TTSBits.ListEnd);
                    Set_DmaEngineSenderState(DmaEngineSenderState.STOPPED);
                    return true; // All buffers have been sent
                }
            }
        }

        /// <summary>
        /// Send the current block (key "block to be transmitted"): its bytes go into the outbound buffer, which RSOM
        /// empties first; on REOM the whole frame goes out. The block is then marked sent.
        /// </summary>
        /// <returns>The transmitter status bits this block raises (block end, and frame end on REOM).</returns>
        private TTSBits SendBlock()
        {
#if DMA_DEBUG
            Log($"Found block to be sent at offset {dmaRegs.TX_ListPointer_Offset}");
#endif

            if (dmaRegs.TX_DCB.HasRSOMFlag)
            {
                // Start of new frame - clear outbound buffer
                dmaRegs.OutboundBuffer.Clear();
            }

            ushort bytesToSend = (ushort)(dmaRegs.TX_DCB.ByteCount + dmaRegs.TX_DCB.Displacement);
            while (dmaRegs.TX_DCB.dma_bytes_read < bytesToSend)
            {
                // Add raw bytes to outbound buffer
                // Byte-stuffing is done later by ToByteStuffedArray/EscapeFrame
                byte d = dmaRegs.ReadNextByteDMA(false);
                dmaRegs.OutboundBuffer.Add(d);
            }

            TTSBits tmpTSB = TTSBits.BlockEnd;

            if (dmaRegs.TX_DCB.HasREOMFlag)
            {
                // Frame is complete, send it to HDLC controller. A new frame object each time: whoever takes
                // the send event may keep it.
                HDLCFrame frame = new HDLCFrame();
                frame.CreateFrame(dmaRegs.OutboundBuffer.ToArray(), (ushort)dmaRegs.OutboundBuffer.Count);

                if (OnSendHDLCFrame != null)
                {
                    OnSendHDLCFrame(frame);
                }
                DiagFramesSent++;

                // Clear outbound buffer
                dmaRegs.OutboundBuffer.Clear();

                tmpTSB |= TTSBits.FrameEnd;
            }

            // Mark buffer sent
            dmaRegs.MarkBufferSent();
            return tmpTSB;
        }



        /// <summary>
        /// State engine that sends each complete frame in one piece
        /// </summary>
        void Tick_DMATransmit_BurstMode()
        {

            switch (dmaRegs.dmaSenderState)
            {
                case DmaEngineSenderState.STOPPED:
                    break;

                case DmaEngineSenderState.BLOCK_READY_TO_SEND:
                    // Wait for DMA enabled AND Transmitter enabled
                    if ((regs.TransmitterTransferControl.HasFlag(TTCBits.TransmitterEnabled)) && (regs.TransmitterTransferControl.HasFlag(TTCBits.EnableTransmitterDMA)))
                    {
                        // Have some delays to help machine not blast everything at to high speed
                        if (dmaRegs.dmaWaitTicks > 0)
                        {
                            dmaRegs.dmaWaitTicks--;
                        }

                        if (dmaRegs.dmaWaitTicks == 0)
                        {
                            // If dmaWaitTicks is 0, start transmission immediately
                            if (SendAllBuffers())
                            {
                                dmaRegs.dmaWaitTicks = -1; // disable
                            }
                            else
                            {
                                dmaRegs.dmaWaitTicks = 50; // Wait 50 cpu instructions before next block is sent (make sure IRQ has had time to run)
                            }
                        }
                    }
                    break;

                case DmaEngineSenderState.SENDING_BLOCK:
                    break;

                case DmaEngineSenderState.FRAME_SENT:
                    break;
                default:
                    break;
            }
        }






        /// <summary>
        /// Set the state of the DMA sender engine
        /// </summary>
        /// <param name="state"></param>
        void Set_DmaEngineSenderState(DmaEngineSenderState state)
        {
            Log($"Set_DmaEngineSenderState: {state}");
            dmaRegs.dmaSenderState = state;


            if (state == DmaEngineSenderState.STOPPED)
            {
                // Disable transmitter
                regs.TransmitterTransferControl &= ~TTCBits.TransmitterEnabled;
                dmaRegs.TX_ListPointer_Offset = 0;
                dmaRegs.TX_DCB = null;
            }

            if (state == DmaEngineSenderState.BLOCK_READY_TO_SEND)
            {
                dmaRegs.dmaWaitTicks = 10; //500; // Wait 500 cpu instructions before sender starts
            }

        }


        private void Log(string logMsg)
        {
            Logger.Log($"DMATransmit: {logMsg}", Logger.LogLevel.Device);
        }
        internal void SetSenderState(DmaEngineSenderState engineState)
        {
            Set_DmaEngineSenderState(engineState);
        }

    }
}
