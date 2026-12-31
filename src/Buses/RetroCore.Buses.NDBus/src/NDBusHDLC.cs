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
using System.IO;
using System.Linq;
using System.Text;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Buses.NDBus.Network;
using RetroCore.Buses.NDBus.Serial;
using RetroCore.Buses.NDBus.Telnet;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Buses.NDBus.HDLC;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;


#region Docs
/*

HDLC INTERFACE
==============
 
Used as a synchronous modem controller HDLC INTERFACE includes several features by means of communication standards implemented in hardware.
Used as an intercomputer link, HDLC INTERFACE contains internal timing.

A strap switches from external timing (from modem) to internal timing which allows transfer rates from 2.4 kbps (kilo bits per second) up to 307.2 kbps.

Independent of the use, dependent of the maximum required speed, HDLC could be delivered as two different products
serving the same functions as observed in the external device (modem line, connected computer).

— NDNo. 723: CPU controlled input/output transfer (PIO)
* Maximum speed 19.2 kbps

— ND No. 720: Direct Memory Access (DMA) transfer including a DMA controller
* Maximum speed 307.2 kbps

 

                             FIRST   LAST  IDENT  INT.LEVEL   SINTRAN-III
HARDWARE DEVICE NAME         DEVNO  DEVNO  -CODE 10 11 12 13  LOG. DEVNO

HDLC / MEGALINK          1    1640   1657    150        X  X
HDLC / MEGALINK          2    1660   1677    151        X  X
HDLC / MEGALINK          3    1700   1717    152        X  X
HDLC / MEGALINK          4    1720   1737    153        X  X
HDLC / MEGALINK          5    1740   1757    154        X  X
HDLC / MEGALINK          6    1760   1777    155        X  X
HDLC / MEGALINK          7    2000   2017    200        X  X
HDLC / MEGALINK          8    2020   2037    201        X  X
HDLC / MEGALINK          9    2040   2057    202        X  X
HDLC / MEGALINK         10    2060   2077    203        X  X
HDLC AUTO LOAD                1600   1603

HDLC PIO                 1    1640   1657    150        X  X
HDLC PIO                 2    1660   1677    151        X  X
HDLC PIO                 3    1700   1717    152        X  X
HDLC PIO                 4    1720   1737    153        X  X
HDLC PIO                 5    1740   1757    154        X  X
HDLC PIO                 6    1760   1777    155        X  X
HDLC PIO                 7    2000   2017    200        X  X
HDLC PIO                 8    2020   2037    201        X  X
HDLC PIO                 9    2040   2057    202        X  X
HDLC PIO                10    2060   2077    203        X  X

HDLC REMOTE LOAD         1    1604   1607
HDLC REMOTE LOAD         2    1610   1613
HDLC REMOTE LOAD         3    1614   1617
HDLC REMOTE LOAD         4    1620   1623
HDLC REMOTE LOAD         5    1624   1627
HDLC REMOTE LOAD         6    1630   1633
HDLC REMOTE LOAD         7    1634   1637


From ND-110/CX machine with 2 HDLC cards in, and 3 Megalink cards in

                            FIRST   LAST       I D E N T  C O D E S       LOG.
HARDWARE DEVICE NAME        DEVNO  DEVNO    LEV10  LEV11  LEV12  LEV13    DEVNO
-------------------------------------------------------------------------------
HDLC REMOTE LOAD         1   1604   1607
HDLC REMOTE LOAD         2   1610   1613
HDLC / MEGALINK          1   1640   1657                    150    150     1360 <= PCB 3023 MegaLink (slot 5) - Pri 3
HDLC / MEGALINK          2   1660   1677                    151    151     1362 <= PCB 3015 HDLC     (slot 3) - Pri 1
HDLC / MEGALINK          3   1700   1717                    152    152     1364 <= PCB 3015 HDLC     (slot 4) - Pri 2
HDLC / MEGALINK          4   1720   1737                    153    153     1366 <= PCB 3023 MegaLink (slot 6) - Pri 4
HDLC / MEGALINK          5   1740   1757                    154    154     1370 <= PCB 3023 MegaLink (slot 11) - Pri 5



Logical devices for HDLC is one of: 1360, 1362, 1364, 1366, 1370, and 1372. Max 6 cards.

From SINTRAN Source code
 % 1360              SYNC MODEM FOR HDLC INTERFACE
 % 1360              HDLC-1 INPUT
 % 1361              HDLC-1 OUTPUT

 % 1362              SYNC MODEM FOR HDLC INTERFACE
 % 1362              HDLC-2 INPUT
 % 1363              HDLC-2 OUTPUT

 % 1364              SYNC MODEM FOR HDLC INTERFACE
 % 1364              HDLC-3 INPUT
 % 1365              HDLC-3 OUTPUT

 % 1366              SYNC MODEM FOR HDLC INTERFACE
 % 1366              HDLC-4 INPUT
 % 1367              HDLC-4 OUTPUT

 % 1370              SYNC MODEM FOR HDLC INTERFACE
 % 1370              HDLC-5 INPUT
 % 1371              HDLC-5 OUTPUT

 % 1372              SYNC MODEM FOR HDLC INTERFACE
 % 1372              HDLC-6 INPUT
 % 1373              HDLC-6 OUTPUT
 
 % 1374              X21 LINE 1
 % 1375              X21 LINE 2




	* PCB 3015 - HDLC + Autoload - https://www.ndwiki.org/wiki/3015
	* PCB 3023 - MegaLink - https://www.ndwiki.org/wiki/3023


ND-12.018.01 High Level Data Link Control (HDLC) Interface-Gandalf-OCR.PDF


	The HDLC controller uses a "Multi-Protocol Universal Synchronous Receiver/Transmitter" chip

	* The chip is "COM 5025" from SMC
	* https://datasheetspdf.com/pdf-file/1412060/SMSC/COM5025/1
	* http://sintran.com/norsk-data/library/libother/extern/COM5025.pdf 
	

	It also uses a "Multi-protocol communications controller (MPCC)"
	* SCN2652/SCN68652
    * https://datasheetspdf.com/pdf-file/524405/NXP/SCN2652/1
    * http://sintran.com/norsk-data/library/libother/extern/SCN2652.pdf
    


*/

#endregion Docs


namespace RetroCore.Buses.NDBus
{

    /// <summary>
    /// HDLC Interface 
    /// </summary>
    ///
    [Chip(0,
        Name = "ND HDLC interface",
        Description = "HDLC interface with DMA module",
        Manufacturer = "Norsk Data",
        PartNumber = "3015")]
    [ChipRegisterMap(typeof(NDBusHdlcRegister), RegisterWidthBytes = 2)]
    public class NDBusHDLC : NDBusDeviceBase, IStreamDevice
    {
        #region Internal variables

        /// <summary>
        /// The card's signal block: the few signals and registers of the COM5025 chip (the HDLC controller chip on the
        /// real card) that the DMA path uses. The chip model itself (Emulated.HW/SMC/COM/COM5025) is not part of the
        /// card: frames go to and from the line whole, by DMA, and programmed I/O of single characters is not emulated.
        /// </summary>
        readonly HdlcSignals signals = new HdlcSignals();

        /// <summary>
        /// Registers hold all the internal variables for the HDLC controller
        /// </summary>
        Registers regs = new Registers();


        /// <summary>
        /// Modem is used to transmit HDLC frames over TCP.
        /// Also has signaling like DTR and RTS
        /// </summary>
        IModem modem;

        /// <summary>
        /// Needed to expose the modem for test purposes
        /// </summary>
        public IModem Modem { get { return modem; } }

        #region Diagnostics

        private int bytesDroppedReceiverInactive;
        private int dropsReceiverInactive;

        // Read-only views of the card's state, for the debugger/DAP only (ND100Machine.Dap.cs,
        // scope "HDLC"). Added 2026-12-06 for BUGS.md "D100's HDLC line 2 goes silent until
        // RetroCore is restarted": the line takes TCP bytes but never answers, and the open
        // question is whether the card stopped handing frames to the CPU (receiver or DMA off,
        // receive list empty, interrupt not raised) or SINTRAN stopped reading. These only read
        // fields the card already holds; none of them reads emulated memory, so they are safe
        // to call from the debugger thread while the machine runs.

        /// <summary>Receiver transfer control register (enable receiver, enable DMA, interrupt enables).</summary>
        public int DiagReceiverControl => (int)regs.ReceiverTransferControl;

        /// <summary>Receiver transfer status register (list empty, overrun, frame/block/list end, DMA request).</summary>
        public int DiagReceiverStatus => (int)regs.ReceiverTransferStatus;

        /// <summary>Transmitter transfer control register.</summary>
        public int DiagTransmitterControl => (int)regs.TransmitterTransferControl;

        /// <summary>Transmitter transfer status register.</summary>
        public int DiagTransmitterStatus => (int)regs.TransmitterTransferStatus;

        /// <summary>Receive list pointer the CPU last gave the card (physical address).</summary>
        public uint DiagRxListPointer => dmaEngine?.DiagControlBlocks?.RX_ListPointer ?? 0;

        /// <summary>Which entry of the receive list the card is on.</summary>
        public int DiagRxListOffset => dmaEngine?.DiagControlBlocks?.RX_ListPointer_Offset ?? 0;

        /// <summary>Key word of the receive block the card holds now, or -1 when it holds none.</summary>
        public int DiagRxBlockKey => dmaEngine?.DiagControlBlocks?.RX_DCB?.KeyValue ?? -1;

        /// <summary>Byte count of the receive block the card holds now, or -1 when it holds none.</summary>
        public int DiagRxBlockByteCount => dmaEngine?.DiagControlBlocks?.RX_DCB?.ByteCount ?? -1;

        /// <summary>Bytes that came in over TCP and are not yet taken by the receiver.</summary>
        public int DiagTcpBytesWaiting => dmaEngine?.Receiver?.DiagTcpBytesWaiting ?? 0;

        /// <summary>Interrupt levels this card is asking for now, one bit per level.</summary>
        public int DiagInterruptBits => InterruptBits;

        // Added 2026-12-08: in a live stall the receive side was shown to work (RetroIO's polls
        // landed in SINTRAN's blocks and were taken), yet D100 sent nothing back. These show the
        // send side and count where incoming frames go, so the next stall says which side is stuck.

        /// <summary>Bytes from the line thrown away because the receiver was not active at that moment.</summary>
        public int DiagBytesDroppedReceiverInactive => bytesDroppedReceiverInactive;

        /// <summary>How many separate TCP reads were thrown away because the receiver was not active.</summary>
        public int DiagDropsReceiverInactive => dropsReceiverInactive;

        /// <summary>Frames that came in complete (closing flag seen), good or bad.</summary>
        public int DiagFramesCompleted => dmaEngine?.Receiver?.DiagFramesCompleted ?? 0;

        /// <summary>Frames written whole into SINTRAN's receive blocks.</summary>
        public int DiagFramesDelivered => dmaEngine?.Receiver?.DiagFramesDelivered ?? 0;

        /// <summary>Frames thrown away for a bad checksum.</summary>
        public int DiagFramesBadFcs => dmaEngine?.Receiver?.DiagFramesBadFcs ?? 0;

        /// <summary>Frames lost because no empty receive block was free.</summary>
        public int DiagFramesNoBuffer => dmaEngine?.Receiver?.DiagFramesNoBuffer ?? 0;

        /// <summary>Frames thrown away for being longer than the 1024-byte frame buffer.</summary>
        public int DiagFramesTooLong => dmaEngine?.Receiver?.DiagFramesTooLong ?? 0;

        /// <summary>Frames thrown away for having a good checksum and no data.</summary>
        public int DiagFramesEmpty => dmaEngine?.Receiver?.DiagFramesEmpty ?? 0;

        /// <summary>Frames the card has sent on the line (fast send path).</summary>
        public int DiagFramesSent => dmaEngine?.Transmitter?.DiagFramesSent ?? 0;

        /// <summary>Transmit list pointer the CPU last gave the card (physical address).</summary>
        public uint DiagTxListPointer => dmaEngine?.DiagControlBlocks?.TX_ListPointer ?? 0;

        /// <summary>Which entry of the transmit list the card is on.</summary>
        public int DiagTxListOffset => dmaEngine?.DiagControlBlocks?.TX_ListPointer_Offset ?? 0;

        /// <summary>Key word of the transmit block the card holds now, or -1 when it holds none.</summary>
        public int DiagTxBlockKey => dmaEngine?.DiagControlBlocks?.TX_DCB?.KeyValue ?? -1;

        /// <summary>State of the card's send engine (stopped, block ready to send, sending, frame sent).</summary>
        public string DiagSenderState => dmaEngine?.DiagControlBlocks?.dmaSenderState.ToString() ?? "none";

        #endregion Diagnostics

        DMAEngine dmaEngine;

        #endregion Internal variables

        #region Event defintions


        /// <summary>
        /// Event fired when data is received FROM the modem (network → HDLC controller)
        /// For test observability: subscribe to this to observe incoming network data
        /// </summary>
        public event ReceivedDataDelegate? OnModemDataReceived;

        /// <summary>
        /// Event fired when data is transmitted TO the modem (HDLC controller → network)
        /// For test observability: subscribe to this to observe outgoing network data
        /// </summary>
        public event ReceivedDataDelegate? OnModemDataTransmitted;
        #endregion Event defintions

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="thumbwheel"></param>
        /// <param name="proxy"></param>
        /// <param name="maxunits"></param>
        /// <param name="enableDMA"></param>
        /// <param name="modem">The modem on the line; null when none is given.</param>
        /// <exception cref="Exception"></exception>
        public NDBusHDLC(byte thumbwheel, string proxy, byte maxunits = 1, bool enableDMA = true, IModem? modem = null) : base("HDLC", maxunits)
        {
            SetAddressFromThumbwheel(thumbwheel);

            signals.OnSignalChanged += Signals_OnSignalChanged;

            base.InterruptLevel = 12; // Output channel interrupt 12
                                      //	* The output channel on HDCL DATA is connected to level 12
                                      //	* Normally output is connected to level 10
                                      //	* This is done to reduce the possibility of transmitter underrun at high transfer rates
                                      //
                                      //
                                      // Input interrupt is 13
                                      //	* The input interrupt is high to make sure we prioritize reading the HDLC data buffers before they are lost


            base.NDBusAddressLength = 16;
            regs.DMAEnabled = enableDMA;

            if (enableDMA)
                base.SetMemoryName($"HDLC DMA {Numeric.Num2Str(thumbwheel, trim: true)}");
            else
                base.SetMemoryName($"HDLC PIO {Numeric.Num2Str(thumbwheel, trim: true)}");


            // "SERIAL;COM10;115200" (or "SERIAL;COM10") puts the line on a host serial port, for a
            // USB HDLC gateway. The bytes are the same as on TCP and go out unchanged.
            bool serialProxy = SerialModem.TryParseProxy(proxy, out string serialPort, out int serialBaud);

            // Use provided modem or create new TelnetModem for backward compatibility
            // (or a SerialModem when the proxy string asks for a serial port)
            this.modem = modem ?? (serialProxy ? new SerialModem(serialPort, serialBaud) : new TelnetModem());

            // Listen to the modem, and have the DMA engine ready, BEFORE the modem is started.
            // StartModem raises the modem's signals at once (TelnetModem sets data set ready as it
            // starts - and, until 2026-12-23, carrier too; carrier now follows the TCP connection,
            // see TelnetModem.SetConnected; a serial port reports its pins as it opens). Subscribing after
            // it, as this constructor once did, left the card reading both as OFF: SINTRAN saw
            // IOX+10 = 000000 at start-up instead of 000140, no modem-status interrupt at receiver
            // set-up, and 001415 instead of 001515 after every received frame.
            SubscribeToModem();

            // Initialize DMA engine
            dmaEngine = new DMAEngine(regs, signals);

            dmaEngine.OnWriteDMA += DmaEngine_OnWriteDMA;
            dmaEngine.OnReadDMA += DmaEngine_OnReadDMA;
            dmaEngine.OnSetInterruptBit += DmaEngine_OnSetInterruptBit;
            dmaEngine.OnSendHDLCFrame += DmaEngine_OnSendHDLCFrame;

            // Identify how the modem should work
            if (!serialProxy && !string.IsNullOrEmpty(proxy))
            {
                StartTcpLine(proxy);
            }

            if (serialProxy)
            {
                StartSerialLine(serialPort, serialBaud);
            }
        }



        private void DmaEngine_OnSendHDLCFrame(HDLCFrame frame)
        {
            // Byte-stuffed frame with FLAGS
            byte[]? frameData = frame.ToByteStuffedArray();

            // Handle null frame data gracefully - buffer might not be ready yet
            if (frameData == null)
            {
                return;
            }

#if DEBUG_DETAIL
            StringWriter sb = new StringWriter();
            sb.Write($"Sending frame (HDLC): ");
            for (int j = 0; j < frameData.Length; j++)
            {
                sb.Write($"0x{frameData[j]:X2} ");
            }
            sb.WriteLine("");
            Log(sb.ToString());
#endif

            // Fire pass-through event for test observability
            OnModemDataTransmitted?.Invoke(frameData, frameData.Length);

            // Fire IStreamDevice event for ConnectionManager trace/stats
            _streamDataTransmitted?.Invoke(IdentCode, frameData, frameData.Length);

            modem.SendBytes(frameData);
        }


        private void DmaEngine_OnSetInterruptBit(byte bit)
        {
            // Set interrupt bit in NDBus
            base.SetInterruptBit(bit);
        }

        private void DmaEngine_OnReadDMA(uint address, out int data)
        {
            data = base.DMARead(address);
        }

        private void DmaEngine_OnWriteDMA(uint address, ushort data)
        {
            base.DMAWrite(address, data);
        }

        override public void Reset()
        {
            regs.Clear();
            dmaEngine.Clear();
            signals.Reset();
            UpdateRQTS();
        }


        // If ND-100 Clock is 40 Mhz, and we want to communicate on 64 kbps we need a RCP (Receiver Clock Pulse) signal that is 64Khz.
        // 40Mhz / 64000 = 
        //const int CPU_TICKS_DIVIDER = 625; //625 gives 12.12KB via HDLC test program
        //const int CPU_TICKS_DIVIDER = 24; // 24 gives slow 64Kbits! should be nice..   ?
        //								  // 24 now gives ~10KBits/sec

        public override void Clock()
        {
            modem.Tick();
            dmaEngine.Tick();
            base.Clock();
        }

        /// <summary>
        /// IOX Read from HDLC controller
        /// </summary>
        /// <param name="address"></param>
        /// <returns></returns>
        public override ushort Read(int address) => ReadRegister(address, peek: false);

        /// <inheritdoc/>
        public override ushort Peek(int address) => ReadRegister(address, peek: true);

        /// <summary>
        /// The one place where a register number is turned into a word, for a read and for a look.
        /// </summary>
        /// <param name="address">
        /// The register number.
        /// </param>
        /// <param name="peek">
        /// True for a look: nothing in the card changes and nothing is logged.
        /// </param>
        /// <returns>
        /// The word.
        /// </returns>
        private ushort ReadRegister(int address, bool peek)
        {
            Register r = (Register)address;
            ushort value = 0;


            switch (r)
            {
                case Register.ReadRxDR: // IOX+0
                    // No character is ever assembled (no programmed I/O): always 0. Drops data available.
                    if (!peek) value = signals.ReadRxData();
                    break;
                case Register.ReadReceiverStatusRegister: // IOX+2
                    // Returns the receive status byte, then clears its end-of-message group and drops RSA
                    value = peek ? signals.RxStatus : signals.ReadRxStatus();
                    break;
                case Register.WRITE_CharacterLength: // IOX+4 WTF ? The high byte of the Parameter Control Register (PCRH) is used to specify character length for receiver(bits 0 - 2) and transmitter(bits 5 - 7

                    // Need to fix this. This reads settings from Parameters set by DMA, and PIO doesn't have this..
                    // Test-program has 0x07D0 in A register when this is called

                    // TODO: fix at a later point if necessary, dont think no logic cares as long as we are consistent

                    //value = (byte)((this.parameterBuffer.ParameterControlRegister >> 8) & 0xFF);
                    // The read clears the character length (0 = 8 bits) and returns 0.
                    if (!peek) signals.WriteLength(0);

                    break;
                case Register.ReadTransmitterStatusRegister: // IOX +6 
                    value = signals.TxControl;
                    break;

                case Register.ReadReceiverTransferStatus: //IOX+10
                    value = ReadReceiverTransferStatus(peek);
                    break;

                case Register.ReadTransmitterTransferStatus: //IOX+12
                    value = ReadTransmitterTransferStatus(peek);
                    break;

                case Register.ReadDMAAddress: // IOX +14
                    value = regs.DMAAddressLO;
                    break;


                case Register.ReadDMACommand: // IOX +16

                    // Before a new command is written to the DMA module, this register should be inspected.
                    // If it is zero, the new command sequence can be started.
                    // If not, wait until it becomes zero. A MASTER CLEAR command sequence can, however, be started even if the command register is not zero.

                    int cmd = (int)(regs.DMACommand);
                    cmd = cmd << 8;
                    value = (ushort)cmd;

                    break;

                default:
                    break;
            }
#if DEBUG_DETAIL
            if (!peek) Log($"IOX Read from {r} value {Numeric.Num2Str(value)}");
#endif
            return value;
        }


        /// <summary>
        /// IOX Write to HDLC controller
        /// </summary>
        /// <param name="address"></param>
        /// <param name="value"></param>
        override public void Write(int address, ushort value)
        {
            Register r = (Register)address;
#if DEBUG_DETAIL
            Log($"IOX Write to {r} value {Numeric.Num2Str(value)}");
#endif

            switch (r)
            {
                case Register.WritePCR: //IOX+1
                    signals.WriteMode((byte)value); // mode (parameter control) byte, kept for DUMP DATA MODULE


#if DEBUG_DETAIL_PLUS_DESCRIPTION
                    string pcrDescription = "";


                    if (value.BIT(7)) pcrDescription += "[AllPartiesAddress] ";
                    if (value.BIT(6)) pcrDescription += "[ProtoSelect 1] ";
                    if (value.BIT(5)) pcrDescription += "[StripGo] ";
                    if (value.BIT(4)) pcrDescription += "[SelAMode] ";
                    if (value.BIT(3)) pcrDescription += "[IdleMode] ";

                    if (value.BIT(2)) pcrDescription += "[CRC Z] ";
                    if (value.BIT(1)) pcrDescription += "[CRC Y] ";
                    if (value.BIT(0)) pcrDescription += "[CRC X] ";

                    Log($"Writing WritePCR = {pcrDescription}");
#endif

                    break;
                case Register.WriteSAR: //IOX+3 WRITE SYNC/ADDRESS REGISTER (SAR)
                    signals.WriteSync((byte)value); // kept for DUMP DATA MODULE
                    break;
                case Register.WriteTransmitterDataRegister: //IOX+5  Transmit Data Register
                    // Programmed I/O is not emulated: the byte goes nowhere, and transmit buffer empty drops
                    // and stays down until a reset.
                    signals.WriteTxData();
                    break;

                case Register.WriteTransmitterControlRegister: // IOX + 7
                    signals.WriteTxControl((byte)value);
                    break;

                case Register.WriteReceiverTransferControl: // IOX + 11
                    WriteReceiverTransferControl(value);
                    break;

                case Register.WriteTransmitterTransferControlRegister: // IOX +13					
                    WriteTransmitterTransferControl(value);
                    break;

                case Register.WriteDMAAddress:// IOX+15

                    // The 16 least significant bits for the first location in a load/dump area or
                    // the first location in a list of buffer descriptors are written into a register(M3) in the DMA module.
                    regs.DMAAddressLO = value;
                    break;

                case Register.WriteDMACommand: // IOX +17
                    WriteDmaCommand(value);
                    break;

                default:
                    break;
            }
        }



        #region Event Handler for modem signals change and data received 


        /// <summary>
        /// Data received from the TCP modem
        /// </summary>
        /// <param name="data"></param>
        /// <param name="length"></param>
        private void Modem_OnReceivedData(byte[] data, int length)
        {
            try
            {
                // Fire pass-through event for test observability
                OnModemDataReceived?.Invoke(data, length);

                if ((regs.ReceiverTransferStatus & RTSBits.ReceiverActive) == 0)
                {
#if DEBUG_DETAIL
                    Log($"HDLC: Received data from modem ignored because receiver is not active. Data length={length}");
#endif
                    // Counted for the debugger view (DiagBytesDroppedReceiverInactive).
                    // Interlocked: this runs on the modem's network thread, the debugger reads on its own.
                    System.Threading.Interlocked.Add(ref bytesDroppedReceiverInactive, length);
                    System.Threading.Interlocked.Increment(ref dropsReceiverInactive);
                    return; // Receiver not active, ignore data
                }


                // The line bytes go straight to the DMA receiver, which builds whole frames
                dmaEngine.Receiver.ReceiveDataFromModem(data, length);
            }
            catch (Exception ex)
            {
                Logger.Dbg($"Unexpected exception in Modem_OnReceivedData {ex}");
            }

        }


        /// <summary>
        /// Signal pin CTS (CCITT 106) HDLC: Also known as RFS/Ready For Sending
        ///
        /// Only pin-change that can trigger INT 12
        /// </summary>
        /// <param name="pinValue"></param>
        private void Modem_OnClearToSend(bool pinValue)
        {
            // Input for Data
#if DEBUG_DETAIL
            Log($"MODEM: ClearToSend (CTS) changed to {pinValue}");
#endif
            if (pinValue)
            {

                regs.TX_ModemFlags |= TTSBits.ReadyForSending;
            }
            else
            {
                regs.TX_ModemFlags &= ~TTSBits.ReadyForSending;
            }


            CheckModemStatusChangeTriggerIRQ12();
        }

        private void Modem_OnDataTerminalReady(bool pinValue)
        {
            // Host changed signal DTR. In point-to-point setup, we connect DTR to DSR (Data Set Ready) 
            modem.SetDSR(pinValue);
        }

        private void Modem_OnRequestToSend(bool pinValue)
        {
            // Host sets RTS (Request to Send) signal, in point-to-point setup, we connect RTS directly to CTS (Clear to Send)
            //  WAS: modem.SetCTS(pinValue); <= 
        }

        /// <summary>
        /// When modem is CONNECTED (ie TCP link active, CTS is set)
        /// </summary>
        /// <param name="pinValue"></param>
        private void Modem_OnConnected(bool pinValue)
        {

            modem.SetCTS(pinValue);
        }


        private void Modem_OnDataSetReady(bool pinValue)
        {
#if DEBUG_DETAIL
            Log($"MODEM: DataSetReady (DSR) changed to {pinValue}");
#endif

            if (pinValue)
            {

                regs.RX_ModemFlags |= RTSBits.DataSetReady;
            }
            else
            {
                regs.RX_ModemFlags &= ~RTSBits.DataSetReady;
            }
            CheckModemStatusChangeTriggerIRQ13();
        }


        private void Modem_OnRingIndicator(bool pinValue)
        {
            // Change RI ?
#if DEBUG_DETAIL
            Log($"MODEM: RingIndicator (RI) changed to {pinValue}");
#endif
            if (pinValue)
            {
                regs.RX_ModemFlags |= RTSBits.RingIndicator;
            }
            else
            {
                regs.RX_ModemFlags &= ~RTSBits.RingIndicator;
            }
            CheckModemStatusChangeTriggerIRQ13();
        }

        private void Modem_OnSignalDetector(bool pinValue)
        {
            // Change SD ?
#if DEBUG_DETAIL
            Log($"MODEM: SignalDetector (SD) changed to {pinValue}");
#endif

            if (pinValue)
            {
                regs.RX_ModemFlags |= RTSBits.SignalDetector;
            }
            else
            {
                regs.RX_ModemFlags &= ~RTSBits.SignalDetector;
            }

            // The signal detector is one of the three inputs of the request-to-send gate
            // (ND-12.018.01 page A-19, see UpdateRQTS), so the gate's output follows it. This did not
            // matter while the TCP modem's carrier was always on; since 2026-12-23 it comes and goes
            // with the TCP connection.
            UpdateRQTS();

            CheckModemStatusChangeTriggerIRQ13();
        }

        #endregion Event Handler for modem signals change (for receiver part of HDLC)


        /// <summary>IOX+11: receiver transfer control (receive enable, receive DMA, device clear, DTR).</summary>
        private void WriteReceiverTransferControl(ushort value)
        {

            if (value == 0)
            {
                // Clear maintenance/loopback
                regs.Maintenance = false;
            }

            regs.ReceiverTransferControl = (RTCBits)value;

#if DEBUG_DETAIL
            Log($"IOX HDLC Write to {Register.WriteReceiverTransferControl} value {regs.ReceiverTransferControl} [{Numeric.Num2Str(value)}]");
#endif

            signals.SetRXE(regs.ReceiverTransferControl.HasFlag(RTCBits.EnableReceiver));

            if (regs.ReceiverTransferControl.HasFlag(RTCBits.EnableReceiverDMA))
            {
#if DEBUG_DETAIL
                Log("DMA Receive enabled!");
#endif
            }


            // Moved to DMA dump
            //  Always 1 after IOX + 11 if inspected after a DUMP command (M11) (RH: not sure what this really means.. maybe something with DMA)
            //regs.ReceiverTransferControl |= ReceiverTransferControlFlags.Bit15;



            if (!regs.Maintenance)
            {
                if (regs.ReceiverTransferControl.HasFlag(RTCBits.DeviceClear_SelectMaintenance))
                {
                    // Device Clear
                    Log($"DeviceClear to Data module");
                    regs.Clear(true);
                    regs.ReceiverTransferControl &= ~(RTCBits.DeviceClear_SelectMaintenance);
                    regs.Maintenance = true;

                    UpdateRQTS();
                }
            }

            // Set DTR value to modem from bit DTR
            modem.SetDTR(regs.ReceiverTransferControl.HasFlag(RTCBits.DTR));

            CheckModemStatusChangeTriggerIRQ13();
            CheckTriggerInterrupt();
        }

        /// <summary>IOX+13: transmitter transfer control (transmit enable, RTS, interrupt enables).</summary>
        private void WriteTransmitterTransferControl(ushort value)
        {
            regs.TransmitterTransferControl = (TTCBits)value;

#if DEBUG_DETAIL
            Log($"IOX HDLC Write to {Register.WriteTransmitterTransferControlRegister} value {regs.TransmitterTransferControl} [{Numeric.Num2Str(value)}]");
#endif


            signals.SetTXE(regs.TransmitterTransferControl.HasFlag(TTCBits.TransmitterEnabled));

            // Update RQTS from bit HalfDuplex and RequestToSend
            UpdateRQTS();


            // Is IRQ is being enabled, and we have some signals to be process?
            CheckModemStatusChangeTriggerIRQ12();


            // Check if DMAModuleIE is being enabled and DMAModuleRequest is already pending
            if (regs.TransmitterTransferControl.HasFlag(TTCBits.DMAModuleIE) &&
                regs.TransmitterTransferStatus.HasFlag(TTSBits.DMAModuleRequest))
            {
                SetInterruptBit(12);
            }
        }

        /// <summary>IOX+17: DMA command with its bank bits; runs the command.</summary>
        private void WriteDmaCommand(ushort value)
        {

            // Before a new command is written to the DMA module, this register should be inspected.
            // If it is zero, the new command sequence can be started. If not, wait until it becomes zero.
            // A MASTER CLEAR command sequence can, however, be started even if the command register is not zero.


            // nope, this is just guessing. Not documented anywhere
            //if ((value & 1 << 5) != 0)
            //{
            //	// Device Clear
            //	Log($"WriteDMACommand: DeviceClear to DMA module");
            //	regs.Clear(true);
            //}

            regs.DMACommand = (DMACommands)((value >> 8) & 0x07);
            {
                int newBank = value & 0x0F;
                // The bank (extended-address) bits ride in this same IOX GP+17
                // word, paired with the fresh low address written at IOX GP+15.
                // D>0 means "use and latch this bank"; D=0 means "reuse the bank
                // last latched FOR THIS CHANNEL" (e.g. XSSDATA sets D=0 to reuse
                // the bank a preceding XSSND put on the transmit channel).
                //
                // The transmit and receive DMA channels keep SEPARATE bank latches
                // so a transmitter bank can never bleed into a receiver command.
                // This was the SINTRAN K li-route crash: XMSG issued
                // TRANSMITTER_START with bank=4, then RECEIVER_START with D=0; the
                // old single shared latch reused the transmitter's 4, so the RX
                // descriptor list was read from bank 4 (garbage at 0x04A30E) instead
                // of bank 0 (0x00A30E), and the reply frame was DMA'd to an unmapped
                // address (0xE6CC6F) -> "Unmapped memory" crash.
                switch (regs.DMACommand)
                {
                    case DMACommands.RECEIVER_START:
                    case DMACommands.RECEIVER_CONTINUE:
                        if (newBank != 0) regs.RxBankBits = newBank;
                        regs.DMABankBits = regs.RxBankBits;
                        break;

                    case DMACommands.TRANSMITTER_START:
                        if (newBank != 0) regs.TxBankBits = newBank;
                        regs.DMABankBits = regs.TxBankBits;
                        break;

                    default:
                        // INITIALIZE / DUMP / LOAD / DEVICE_CLEAR: the bank bits in this word ARE the bank, 0 included.
                        // "Load/Dump and Initialize is started by first writing the least significant 16 bits of a
                        // buffer address ... (IOX GP + 15 (octal)) and then writing the two most significant buffer
                        // address bits (bank bits) together with the command bits" (ND-12.018.01 A.5.2). Until
                        // 2026-12-22 a 0 kept the bank of the command before, so TPE HDLC-MEGALIN's LOAD in bank 0
                        // after a DUMP in bank 7 read from bank 7. The receive and transmit latches above are
                        // unchanged: whether SINTRAN relies on them is not settled (XSSDATA starts the transmitter
                        // with bank bits 0).
                        regs.DMABankBits = newBank;
                        break;
                }
            }

            bool deviceClear = regs.DMACommand == DMACommands.DEVICE_CLEAR;
            dmaEngine.ExecuteCommand();

            // DEVICE CLEAR clears the transmitter transfer control (IOX+13), and with it
            // Request To Send (bit 6). RQTS is a gate on the card (ND-12.018.01 page A-19),
            // so the modem line must follow at once, as it does on an IOX+13 write.
            if (deviceClear)
            {
                UpdateRQTS();
            }
        }

        /// <summary>IOX+10: receiver transfer status, with the modem lines latched in; the DMA bits clear after the read.</summary>
        /// <param name="peek">True for a look: the word a read would give, with nothing latched or cleared.</param>
        /// <returns>The word.</returns>
        private ushort ReadReceiverTransferStatus(bool peek)
        {
            ushort value;
            if (peek)
            {
                RTSBits kept = regs.ReceiverTransferStatus & ~(RTSBits.DMAModuleRequest | regs.RX_ModemFlagsMask);
                return (ushort)(kept | (regs.RX_ModemFlags & regs.RX_ModemFlagsMask));
            }

            // Clear DMA flag pr doc before reading flags

#if DEBUG_DETAIL_PLUS_DESCRIPTION
            Log($"Read RRTS: {regs.ReceiverTransferStatus}");
#endif

            regs.ReceiverTransferStatus &= ~(RTSBits.DMAModuleRequest);


            // Latch RI, SD and DSR on read of this register
            regs.ReceiverTransferStatus &= ~(regs.RX_ModemFlagsMask); // Clear old modem-info bits
            regs.ReceiverTransferStatus |= (regs.RX_ModemFlags & regs.RX_ModemFlagsMask); ; // Latch in the new bits

            // Read flags into output variable
            value = (ushort)regs.ReceiverTransferStatus;

            // Clear bits 8-15 (DMA)
            regs.ReceiverTransferStatus = regs.ReceiverTransferStatus & ~(RTSBits.DMA_CLEAR_BITS);
            return value;
        }

        /// <summary>IOX+12: transmitter transfer status, with ready-for-sending latched in; the DMA bits clear after the read.</summary>
        /// <param name="peek">True for a look: the word a read would give, with nothing latched or cleared.</param>
        /// <returns>The word.</returns>
        private ushort ReadTransmitterTransferStatus(bool peek)
        {
            ushort value;
            if (peek)
            {
                TTSBits kept = regs.TransmitterTransferStatus & ~(TTSBits.DMAModuleRequest | regs.TX_ModemFlagsMask);
                return (ushort)(kept | (regs.TX_ModemFlags & regs.TX_ModemFlagsMask));
            }


#if DEBUG_DETAIL_PLUS_DESCRIPTION
            Log($"Read RTTS: {regs.TransmitterTransferStatus}");
#endif

            // DMA Module Request is cleared at the beginning of IOX GP + 12.
            regs.TransmitterTransferStatus &= ~(TTSBits.DMAModuleRequest);

            // Latch ReadyForSending on read of this register
            // Latch new value from CCITT signal 106 (CTS, Ready For Sending/RFS)
            regs.TransmitterTransferStatus &= ~(regs.TX_ModemFlagsMask); // Clear old modem-info bits
            regs.TransmitterTransferStatus |= (regs.TX_ModemFlags & regs.TX_ModemFlagsMask); ; // Latch in the new bits

            // Read Transmitter Status register
            value = (ushort)regs.TransmitterTransferStatus;

            // Clear bits 8-15 (DMA)
            regs.TransmitterTransferStatus &= ~(TTSBits.DMA_CLEAR_BITS);
            return value;
        }

        #region Signal block outputs

        /// <summary>
        /// The signal block drove one of its outputs: set the status bit it feeds, and run the same check the
        /// chip's pin handler ran.
        /// <list type="bullet">
        /// <item>RDA, RSA: receive bits 0 and 1; on a rise, the interrupt check;</item>
        /// <item>RXA: receive bit 2, no check;</item>
        /// <item>TXA: transmit bit 2, then request to send;</item>
        /// <item>TBMT, TXU: transmit bits 0 and 1, then the interrupt check.</item>
        /// </list>
        /// </summary>
        /// <param name="signal">Which output.</param>
        /// <param name="value">Its new level.</param>
        private void Signals_OnSignalChanged(HdlcSignalOut signal, bool value)
        {
            switch (signal)
            {
                case HdlcSignalOut.RDA:
                    if (value)
                    {
                        regs.ReceiverTransferStatus |= RTSBits.DataAvailable;
                        CheckTriggerInterrupt();
                    }
                    else
                    {
                        regs.ReceiverTransferStatus &= ~RTSBits.DataAvailable;
                    }
                    break;

                case HdlcSignalOut.RSA:
                    if (value)
                    {
                        regs.ReceiverTransferStatus |= RTSBits.StatusAvailable;
                        CheckTriggerInterrupt();
                    }
                    else
                    {
                        regs.ReceiverTransferStatus &= ~RTSBits.StatusAvailable;
                    }
                    break;

                case HdlcSignalOut.RXA:
                    if (value)
                        regs.ReceiverTransferStatus |= RTSBits.ReceiverActive;
                    else
                        regs.ReceiverTransferStatus &= ~RTSBits.ReceiverActive;
                    break;

                case HdlcSignalOut.TXA:
                    if (value)
                        regs.TransmitterTransferStatus |= TTSBits.TransmitterActive;
                    else
                        regs.TransmitterTransferStatus &= ~TTSBits.TransmitterActive;

                    // Transmitter active is one of the inputs to request to send
                    UpdateRQTS();
                    break;

                case HdlcSignalOut.TBMT:
                    if (value)
                        regs.TransmitterTransferStatus |= TTSBits.TransmitBufferEmpty;
                    else
                        regs.TransmitterTransferStatus &= ~TTSBits.TransmitBufferEmpty;
                    CheckTriggerInterrupt();
                    break;

                case HdlcSignalOut.TXU:
                    if (value)
                        regs.TransmitterTransferStatus |= TTSBits.TransmitterUnderrun;
                    else
                        regs.TransmitterTransferStatus &= ~TTSBits.TransmitterUnderrun;
                    CheckTriggerInterrupt();
                    break;
            }
        }

        #endregion Signal block outputs

        /// <summary>
        /// Update the RQTS signal based on the different input signals to the logic that combines RQTS signal
        /// See page A-19 in ND-12.018.01
        /// </summary>
        private void UpdateRQTS()
        {

            if (regs.Maintenance)
            {
                modem.SetRTS(true);
                return;
            }

            bool a = !modem.SignalDetector; // Negated Signal Detect

            bool b = regs.TransmitterTransferControl.HasFlag(TTCBits.RequestToSend);
            b |= regs.TransmitterTransferStatus.HasFlag(TTSBits.TransmitterActive); ;


            // negate B
            b = !b;


            // TransmitterEnable bit 5
            // A 1 in this bit will cause the interface to operate in a half duplex mode.
            // The request to send (RQTS) (CCITT circuit 1065) signal is not turned ON unless the Signal Detector (SD) (CCITT circuit 109) is off.
            // A 0 in this bit will cause the interface to operate in a full duplex mode.


            bool c = regs.TransmitterTransferControl.HasFlag(TTCBits.HalfDuplex);

            // RQTS is a 3-input Negated-OR (NOR) from A,B and C
            bool new_rqts = !(a | b | c);


            modem.SetRTS(new_rqts);
        }

        #region Interrupt handling

        /// <summary>
        /// Check if there is a signal difference between the signal from the modem and what is latched into the TransmitterStatus register.
        /// If difference, trigger interrupt 12
        /// </summary>
        void CheckModemStatusChangeTriggerIRQ12()
        {
            // Check if TRANSMIT interrupt is enabled
            if (!regs.TransmitterTransferControl.HasFlag(TTCBits.ModemStatusChangeIE)) return;


            TTSBits write_signals = regs.TransmitterTransferStatus & regs.TX_ModemFlagsMask;
            TTSBits modem_signals = regs.TX_ModemFlags & regs.TX_ModemFlagsMask;

            // TMCS (Transmit Modem Status Change) set => Trigger interrupt 12 on change if OCW bit 7 is set
            bool TMCS = write_signals != modem_signals;
            if (TMCS)
            {
                SetInterruptBit(12);
            }

            // Reading Output Status register (OSR) will latch inn the modem values, and the diff wil disappear
            // Se page A-19

        }


        /// <summary>
        /// Receiver Modem Status Change (RMSC)
        /// Signifies status change on the line
        /// </summary>
        /// <returns></returns>
        public bool RMSC()
        {
            RTSBits read_signals = regs.ReceiverTransferStatus & regs.RX_ModemFlagsMask;
            RTSBits modem_signals = regs.RX_ModemFlags & regs.RX_ModemFlagsMask;

            //Receive Modem Status Change
            bool RMSCFlag = read_signals != modem_signals;

            return RMSCFlag;

            // Reading Input Status register (ISR) will latch inn the modem values, and the diff wil disappear
            // Se page A-19 ND-12.018.01
        }

        /// <summary>
        /// Check if there is a signal difference between the signal from the modem and what is latched into the ReceiverTransferStatus register.
        /// If difference, trigger interrupt 13
        /// </summary>
        void CheckModemStatusChangeTriggerIRQ13()
        {
            if (!regs.ReceiverTransferControl.HasFlag(RTCBits.ModemStatusChangeIE)) return;

            if (RMSC())
            {
                Log("Receiver Modem status change detected - triggering IRQ 13");

                // Receiver Modem Status Change (RMSC)
                // Status change on the line (RMSC) is always reported directly to NORD 10/S.
                SetInterruptBit(13);
            }
        }


        /// <summary>
        /// Check is we need to trigger an interrupt on level 13 or 12
        /// </summary>
        internal void CheckTriggerInterrupt()
        {
            /*** LEVEL 13 RX ***/


            if (regs.ReceiverTransferStatus.HasFlag(RTSBits.DataAvailable))
            {
                if (regs.ReceiverTransferControl.HasFlag(RTCBits.EnableReceiverDMA))
                {
                    // The DMA module takes the data: reading the receive data buffer drops data available
                    signals.ReadRxData();
                }

                if (regs.ReceiverTransferControl.HasFlag(RTCBits.DataAvailableIE))
                {
                    SetInterruptBit(13, true);
                }
            }


            if (regs.ReceiverTransferStatus.HasFlag(RTSBits.StatusAvailable))
            {
                if (regs.ReceiverTransferControl.HasFlag(RTCBits.EnableReceiverDMA))
                {
                    // With receive DMA the status bit is cleared at once (the DMA receiver did this when the chip
                    // raised status available); the receive status byte itself stays for IOX+2.
                    regs.ReceiverTransferStatus &= ~RTSBits.StatusAvailable;
                }

                if (regs.ReceiverTransferControl.HasFlag(RTCBits.StatusAvailableIE))
                    SetInterruptBit(13, true);
            }



            // Is checked in case read Register.ReadReceiverTransferStatus:
            //if (regs.ReceiverTransferControl.HasFlag(ReceiverTransferControlFlags.ModemStatusChangeIE))
            //	GenerateInterrupt(13, true);



            /*** LEVEL 12 TX ***/
            if (regs.TransmitterTransferStatus.HasFlag(TTSBits.TransmitBufferEmpty))
            {
                if (regs.TransmitterTransferControl.HasFlag(TTCBits.TransmitBufferEmptyIE))
                {
                    SetInterruptBit(12, true);
                }
            }


            if (
                (regs.TransmitterTransferStatus.HasFlag(TTSBits.TransmitterUnderrun)) &&
                (regs.TransmitterTransferControl.HasFlag(TTCBits.TransmitBufferEmptyIE))
                )
                SetInterruptBit(12, true);
        }


        /// <summary>
        /// Return IDENT code for HDLC controller
        /// Also clears bits in TTC or RTC registers as per ND-12.018.01
        /// 
        /// Base class will clear interrupt request bits
        /// </summary>
        /// <param name="level"></param>
        /// <returns></returns>
        internal override ushort IDENT(ushort level)
        {
            Log($"HDLC IDENT level {level}");
            if (level == 12)
            {
                regs.TransmitterTransferControl &= TTCBits.MASK_CLEAR_IDENT;
                return base.IDENT(level);
            }
            else if (level == 13)
            {
                regs.ReceiverTransferControl &= RTCBits.MASK_CLEAR_IDENT;
                return base.IDENT(level);
            }

            return 0;
        }

        public void SetTH1(TH1Wheel th)
        {
            regs.SetTH1(th);
        }


        #endregion Interrupt handling

        #region IStreamDevice Implementation

        int IStreamDevice.DeviceId => IdentCode;

        string IStreamDevice.DeviceName => MemoryName;

        event StreamDataTransmittedHandler IStreamDevice.OnStreamDataTransmitted
        {
            add => _streamDataTransmitted += value;
            remove => _streamDataTransmitted -= value;
        }

        StreamDataTransmittedHandler _streamDataTransmitted;

        void IStreamDevice.AttachModem(IModem newModem)
        {
            // Unsubscribe from old modem events
            if (modem != null)
            {
                modem.OnReceivedData -= Modem_OnReceivedData;
                modem.OnRingIndicator -= Modem_OnRingIndicator;
                modem.OnDataSetReady -= Modem_OnDataSetReady;
                modem.OnSignalDetector -= Modem_OnSignalDetector;
                modem.OnClearToSend -= Modem_OnClearToSend;
                modem.OnRequestToSend -= Modem_OnRequestToSend;
                modem.OnDataTerminalReady -= Modem_OnDataTerminalReady;
                modem.OnConnected -= Modem_OnConnected;
            }

            modem = newModem;

            // Subscribe to new modem events
            modem.OnReceivedData += Modem_OnReceivedData;
            modem.OnRingIndicator += Modem_OnRingIndicator;
            modem.OnDataSetReady += Modem_OnDataSetReady;
            modem.OnSignalDetector += Modem_OnSignalDetector;
            modem.OnClearToSend += Modem_OnClearToSend;
            modem.OnRequestToSend += Modem_OnRequestToSend;
            modem.OnDataTerminalReady += Modem_OnDataTerminalReady;
            modem.OnConnected += Modem_OnConnected;

            // Take the new modem's signals as they are NOW. A modem that was started before it was
            // plugged into the card (ConnectionManager.RegisterStreamServer / RegisterStreamClient
            // start the TelnetModem first, and that is the path every "device add HDLC n --listen= /
            // --connect=" takes) has already raised data set ready, and may already have a
            // connection: those events went to nobody, and the card kept reading the signals as OFF.
            // Measured 2026-12-23 on a running D100 and D103: receiver status 0o4 / 0o14, neither
            // data set ready nor signal detector in it, with the line up and frames going both ways.
            // A real card sees the levels on its pins the moment the cable is plugged in. Each
            // handler sets the card's copy of the signal and raises the modem-status interrupt if the
            // signal differs from what SINTRAN last read and SINTRAN asked for that interrupt.
            //
            // First the card's own outputs go onto the new modem, as they would onto a cable just
            // plugged in: data terminal ready as SINTRAN last wrote it (IOX+11), and request to send
            // from its gate. The modem answers data terminal ready with data set ready (point-to-point
            // wiring, Modem_OnDataTerminalReady), so this must come before the inputs are read.
            modem.SetDTR(regs.ReceiverTransferControl.HasFlag(RTCBits.DTR));
            UpdateRQTS();

            Modem_OnDataSetReady(modem.DataSetReady);
            Modem_OnSignalDetector(modem.SignalDetector);
            Modem_OnRingIndicator(modem.RingIndicator);
            Modem_OnConnected(modem.IsConnected);

            // The DMA engine stays as it is. A new line is a new modem on the same card: the
            // INITIALIZE parameters, the receive list and the bank latches SINTRAN gave the card
            // belong to the card, not to the line. (Building a new engine here lost all of them,
            // and the old engine's pooled receive buffer was never given back.) The engine sends
            // frames through OnSendHDLCFrame, which goes to whatever modem the card has now.
        }

        IModem IStreamDevice.DetachModem()
        {
            if (modem == null) return null;

            // Unsubscribe from modem events
            modem.OnReceivedData -= Modem_OnReceivedData;
            modem.OnRingIndicator -= Modem_OnRingIndicator;
            modem.OnDataSetReady -= Modem_OnDataSetReady;
            modem.OnSignalDetector -= Modem_OnSignalDetector;
            modem.OnClearToSend -= Modem_OnClearToSend;
            modem.OnRequestToSend -= Modem_OnRequestToSend;
            modem.OnDataTerminalReady -= Modem_OnDataTerminalReady;
            modem.OnConnected -= Modem_OnConnected;

            IModem detached = modem;
            modem = new TelnetModem(); // Replace with disconnected modem

            return detached;
        }

        #endregion IStreamDevice Implementation

        /// <summary>
        /// The card's thumbwheel picks its IOX address block and its ident code.
        /// </summary>
        private void SetAddressFromThumbwheel(byte thumbwheel)
        {
            // HDLC - MEGALINK

            switch (thumbwheel)
            {
                case 1:

                    base.NDBusAddressBase = Numeric.ParseIntValue("01640"); // HDLC from  1640-1657
                    base.IdentCode = (ushort)Numeric.ParseIntValue("0150");
                    break;
                case 2:
                    base.NDBusAddressBase = Numeric.ParseIntValue("01660"); // HDLC from  1660-1677
                    base.IdentCode = (ushort)Numeric.ParseIntValue("0151");
                    break;
                case 3:
                    base.NDBusAddressBase = Numeric.ParseIntValue("01700"); // HDLC from  1700-1717
                    base.IdentCode = (ushort)Numeric.ParseIntValue("0152");
                    break;
                case 4:
                    base.NDBusAddressBase = Numeric.ParseIntValue("01720"); // HDLC from  1720-1737
                    base.IdentCode = (ushort)Numeric.ParseIntValue("0153");
                    break;
                case 5:
                    base.NDBusAddressBase = Numeric.ParseIntValue("01740"); // HDLC from  1740-1757
                    base.IdentCode = (ushort)Numeric.ParseIntValue("0154");
                    break;

                // 6-11 = HASP #1-#6
                default:
                    throw new Exception($"Unexpected thumbwheel code {thumbwheel} in {MemoryName}");
            }
        }

        /// <summary>
        /// Listen to every modem signal. Done before the modem is started: see the constructor.
        /// </summary>
        private void SubscribeToModem()
        {
            this.modem.OnReceivedData += Modem_OnReceivedData;
            this.modem.OnRingIndicator += Modem_OnRingIndicator;
            this.modem.OnDataSetReady += Modem_OnDataSetReady;
            this.modem.OnSignalDetector += Modem_OnSignalDetector;
            this.modem.OnClearToSend += Modem_OnClearToSend;
            this.modem.OnRequestToSend += Modem_OnRequestToSend;
            this.modem.OnDataTerminalReady += Modem_OnDataTerminalReady;
            this.modem.OnConnected += Modem_OnConnected;
        }

        /// <summary>
        /// "SERVER;host;port" or "CLIENT;host;port": start the line on TCP.
        /// </summary>
        private void StartTcpLine(string proxy)
        {
            var config = proxy.Split(';');

            if (config.Length >= 3)
            {
                bool serverMode = string.Equals(config[0], "SERVER", StringComparison.OrdinalIgnoreCase);
                bool clientMode = string.Equals(config[0], "CLIENT", StringComparison.OrdinalIgnoreCase);

                int port;
                bool validPort = int.TryParse(config[2], out port);

                if ((validPort) && (clientMode || serverMode))
                {
                    if (clientMode)
                    {
                        // Client
                        Logger.Dbg($"HDLC: Starting in client-mode. host[{config[1]}] port[{port}]");
                        this.modem.StartModem(false, config[1], port);
                    }

                    else if (serverMode)
                    {
                        //Server
                        Logger.Dbg($"HDLC: Starting in server-mode. host[{config[1]}] port[{port}]");
                        this.modem.StartModem(true, config[1], port);
                    }
                }
                else
                {
                    Logger.Dbg($"HDLC: Invalid Telnet mode [{config[0]}] or port [{config[2]}]");
                }
            }
        }

        /// <summary>
        /// "SERIAL;COMn;baud": start the line on a host serial port.
        /// </summary>
        private void StartSerialLine(string serialPort, int serialBaud)
        {
            // A serial port has no server/client side; StartModem just opens the port.
            Logger.Dbg($"HDLC: Starting on serial port [{serialPort}] at [{serialBaud}]");
            if (!this.modem.StartModem(false, serialPort, serialBaud))
            {
                Logger.Log($"HDLC: could not open serial port [{serialPort}]; the controller has no line", Logger.LogLevel.Error);
            }
        }

    }

}


/*

X-C:start-link,1360,,,-1,,


Link table status: 4 entries. 1 in use. Max 1 used.

No  Addr. State Sysid Rcv Xmit  Lun Timeout  Soft-stat-hard TXData/Retry/RXBad
 1 134206 Call     0    0 SABM 1360  10/  7     103       0          0/0/0


Maybe MEM should be read again and again to check for changes ?


Sin
Start-x
exit
SET-AVAIL
START-TADADM
TADADM
X

DEF-REMOTE,,D100 100
DEF-REMOTE,,D102 102
DEF-REMOTE,,D103 103

START-LINK,1360,,,-1,,



STOP-LINK,1360,,
START-LINK,1360,,,-1,,



list-link
List-Routing-Info

debugtrace 2 5
setlogid 100
cont

debugtrace 2 5
setlogid 102
cont



*/
