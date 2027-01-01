//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define DEBUG_HIGH_LEVEL
#define DEBUG_DETAIL_PLUS_DESCRIPTION

using System;
using System.Diagnostics;
using System.Runtime.InteropServices.Marshalling;
using RetroCore.Buses.NDBus.IO;
using RetroCore.Buses.SCSI; using RetroCore.Devices.SCSI; using RetroCore.Buses.NDBus.SCSI;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Chips.Ncr.SCSI.NCR5386;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    // Carries out a command on the SCSI bus and moves the data to or from the ND-100's memory.
    public partial class NDBusDiscControllerSCSI
    {
        /// <summary>
        /// Initiate a reset on the SCSI bus
        /// </summary>
        void ResetSCSIBus()
        {
            ncr5386.InitiateResetSCSIBus();
            // Reset SCSI bus			
            //regs.IRQ_ResetReceived = true;

            //QueueIODelay(5, SCSIResetEnd,0, InterruptLevel);

            //TODO: NOW what ?
        }



        void StepGoState()
        {

            if (!regs.active) return;

            if (regs.InterruptFromNCR5386)
            {
                regs.active = false;
                regs.readyForTransfer = true;
                if (ScsiTrace) Log($"[SCSI-TRACE] completion: active->false rft->true intEnabled={regs.interruptEnabled} -> {(regs.interruptEnabled ? "SetInterruptBit" : "no IRQ (int disabled)")}");
                UpdateInterrupt();
            }
            if (regs.DMAEnable)
            {
                // [SCSI-TRACE] per-transfer summary (not per-byte). Capture the first 16
                // bytes written to ND memory and the count moved during this drain.
                uint startWritten = dma_bytes_written;
                uint startRead = dma_bytes_read;   // WR-DIAG: bytes fed ND->chip this drain (writes)
                byte[] traceFirst = null;
                int traceCount = 0;

                // Transfer ALL pending DMA bytes immediately (not one per clock)
                while (regs.DataRequestFromNCR5386 && regs.active)
                {

                    if (regs.WriteNDMemory)
                    {

                        byte data = ncr5386.dma_read();
                        //Log($"DMA Write to ND mem 0x{data:X2}");

                        //if ((data >= 0x20) && (data < 0x7f))
                        //{
                        //	char c = (char)data;
                        //	Debug.Write(c);
                        //}
                        //else
                        //{
                        //	Debug.Write($"[0x{data:X2}]");
                        //}

                        if (ScsiTrace && traceCount < 16)
                        {
                            if (traceFirst == null) traceFirst = new byte[16];
                            traceFirst[traceCount++] = data;
                        }

                        WriteNextByteDMA(data);
                    }
                    else
                    {

                        if (!ReadNextByteDMA(out byte data)) break; // DMA error: the chip gets nothing
                        //Log($"DMA Read from ND mem 0x{data:X2}");

                        ncr5386.dma_write((byte)data);


                    }
                }

                if (ScsiTrace && dma_bytes_written > startWritten)
                {
                    System.Text.StringBuilder sb = new System.Text.StringBuilder();
                    for (int i = 0; i < traceCount; i++)
                    {
                        sb.Append(traceFirst[i].ToString("X2"));
                        sb.Append(' ');
                    }
                    Log($"[SCSI-TRACE] DMA->ND xfer bytes={dma_bytes_written - startWritten} totalWritten={dma_bytes_written} MAR=0x{regs.MAR:X6} first16={sb}");
                }

                // WR-DIAG: symmetric summary for the WRITE direction (ND memory -> chip).
                // If a looping write shows fed != the intended block length, or the chip's
                // transfer-counter residual is non-zero after the drain, THAT is the write bug
                // (SINTRAN re-issues the same LBA when the write finishes short).
                if (ScsiTrace && dma_bytes_read > startRead)
                {
                    int tcResid =
                          (ncr5386.Read((byte)SCSIRegisters.TransferCounterMSB) << 16)
                        | (ncr5386.Read((byte)SCSIRegisters.TransferCounterMiddleByte) << 8)
                        | ncr5386.Read((byte)SCSIRegisters.TransferCounterLSB);
                    Log($"[SCSI-TRACE] ND->chip WRITE xfer bytes={dma_bytes_read - startRead} totalRead={dma_bytes_read} chipTCresidual={tcResid} MAR=0x{regs.MAR:X6} active={regs.active} intFromNCR={regs.InterruptFromNCR5386}");
                }
            }
        }


        // Counters for read and write bytes
        uint dma_bytes_written;
        uint dma_bytes_read;

        // Bytes and words meet in the data register, in both directions (3207 drawing sheet 24,
        // latches 16E for the high byte and 15E for the low one). The high byte goes first.

        // The next byte for the chip. False when the memory did not answer.
        bool ReadNextByteDMA(out byte data)
        {
            data = 0;
            if ((dma_bytes_read % 2) == 0) // ==0 is even, 1 ==odd
            {
                if (!TryDMARead(regs.MAR, out ushort word))
                {
                    DmaFailed();
                    return false;
                }
                regs.ReadWriteData = word;
                data = (byte)(word >> 8);

                regs.IncrementMarRegister();
            }
            else
            {
                data = (byte)(regs.ReadWriteData & 0xFF);
            }
            dma_bytes_read++;
            return true;
        }


        void WriteNextByteDMA(byte data)
        {
            // Memory gets whole words only: the word is written when its low byte has come. An odd
            // last byte stays in the data register until the driver forces it out (TestModeCycle).
            if ((dma_bytes_written % 2) == 0) // ==0 is even, 1 ==odd
            {
                regs.ReadWriteData = (ushort)((regs.ReadWriteData & 0x00FF) | (data << 8));
            }
            else
            {
                regs.ReadWriteData = (ushort)((regs.ReadWriteData & 0xFF00) | data);
                if (!TryDMAWrite(regs.MAR, regs.ReadWriteData))
                {
                    DmaFailed();
                    return;
                }

                regs.IncrementMarRegister();
            }
            dma_bytes_written++;
        }

        /// <summary>
        /// Execute SCSI command
        /// </summary>
        private void ExecuteGo()
        {

            dma_bytes_written = dma_bytes_read = 0;

#if DEBUG_HIGH_LEVEL

            Log($"********************* ExecuteGo  MAR = {Numeric.Num2Str(regs.MAR)} *************************");


#endif
            //if (regs.InterruptFromNCR5386)
            //{
            //	regs.active = false;
            //	regs.readyForTransfer = true;

            //	//if (ReadEnd(0))
            //	SetInterruptStatus(true);
            //	return;
            //}


            return;


            bool setInt = regs.interruptEnabled && regs.readyForTransfer;
            if (setInt)
            {
                SetInterruptBit(true);
                regs.readyForTransfer = false;
            }

#if _GO_
			if (!regs.CommandCodeLoaded)
			{
				Log("No command code loaded");
				return;
			}

			int data;
			int dma_address;
			bool commandIsInterrupting = regs.CommandCode >= CommandCode.SelectWithATN;

			//sonCylinder = false;

			//if (regs.selectedDisk is null) return;

			if (!IsDeviceAttached(regs.DestinationID))
			{
				// Hardware error ?
				HandleError(ErrorCode.HardwareError, $"No device attached on ID {regs.DestinationID}");
				return;
			}

			// Ok, seems like averything is ok - now calculate file offset for read/write operations
			//int sector = regs.blockAddressI & 0xFF;
			//int head = (regs.blockAddressI >> 8) & 0xFF; // (0 - maxSurfaces);
			//int cylinder = regs.blockAddressII; // = Cylinder(or Track as on a floppy ?)

			//long lba = ConvertCHStoLBA(cylinder, head, sector);

			//long position = lba * regs.selectedDisk.bytesPrSector;


			// Clear SeekComplete bit for this drive - lets wait for the operation to complete before potentially setting it again
			//regs.seekCompleteBits &= ~(1 << regs.selectedUnit);



			//			// Check for addressmismatch
			//			long maxPosition = ConvertCHStoLBA(regs.selectedDisk.maxCylinders, regs.selectedDisk.headsPrCylinder, regs.selectedDisk.sectorsPrTrack) * regs.selectedDisk.bytesPrSector;
			//			if (((position > maxPosition) || (head >= regs.selectedDisk.maxCylinders) || (sector >= regs.selectedDisk.sectorsPrTrack)) && (!regs.testMode))
			//			{
			//#if DEBUG_DETAIL_PLUS_DESCRIPTION
			//				Log($"Error: Address mismatch");
			//#endif

			//				regs.addressMismatch = true;
			//				HandleError(1);
			//				return;
			//			}

			//			// Seek to the correct position in the disk file that represents the disk
			//			// TODO: If  function=format, and the file is to small => extend the file
			//			if (!StreamSeek(regs.selectedUnit, position))
			//			{
			//#if DEBUG_DETAIL_PLUS_DESCRIPTION
			//				Log($"Error: Seek Erro");
			//#endif

			//				// Report error			
			//				regs.seekError = true;
			//				HandleError(1);
			//				return;
			//			}

#if DEBUG_HIGH_LEVEL
			string tstTxt = "";
			if (regs.testMode)
				tstTxt = "[TESTMODE]";

			string cmdType = "Immediate";
			if (commandIsInterrupting)
				cmdType = "Interrupting";

			//Log($"{tstTxt}[CoreAddress {Numeric.Num2Str(regs.coreAddress | regs.coreAddressHiBits << 16)}] {regs.deviceOperation} on drive {regs.selectedUnit}. WC {regs.wordCounter} CHS [ {cylinder} {head} {sector}] => LBA [{lba}] => Position {position} ");

			Log($"{tstTxt}Executing {cmdType} Command '{regs.CommandCode}' on drive {regs.DestinationID}");

#endif

			//			int wordCounter = regs.wordCounterHI << 16 | regs.wordCounter;
			//			int coreAddress = regs.coreAddressHiBits << 16 | regs.coreAddress;


#endif



            //regs.active = false;
        }
    }
}
