using System;
using RetroCore.Buses.NDBus;
using RetroCore.Buses.NDBus.HDLC;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory;
using RetroCore.Machines.ND100.Tests.Mocks;
using System.Formats.Asn1;
using Newtonsoft.Json.Serialization;

namespace RetroCore.Machines.ND100.Tests.Helpers
{

    /// <summary>
    /// Control block data to be used to generate DCBs
    /// </summary>
    public class ControlBlock
    {
        internal byte[]? data;
        internal KeyFlags key;

        /// <summary>
        /// Create TX control block with data and key  
        /// </summary>
        /// <param name="data"></param>
        /// <param name="key"></param>
        /// <param name="isRSOM"></param>
        /// <param name="isREOM"></param>
        public ControlBlock(byte[] data, KeyFlags key, bool isRSOM=true, bool isREOM=true)
        {
            this.data = data;
            this.key = key;

            if (isRSOM)
            {
                this.key |= KeyFlags.RCOST_RSOM;
            }

            if (isREOM)
            {
                this.key |= KeyFlags.RCOST_REOM;
            }   
        }

        /// <summary>
        /// Create RX control block with key only
        /// </summary>
        public ControlBlock(uint dataSize)
        {
            data = new byte[dataSize];
            Array.Fill<byte>(data, 0x00); // make sure its 00 (or some other value for testing?)
            key = KeyFlags.EmptyReceiverBlock;
        }


        /// <summary>
        /// Create last control block with key=0
        /// </summary>
        public ControlBlock()
        {
           data = null;
           key = 0;
        }
    }

    /// <summary>
    /// Helper class for building and reading HDLC DMA descriptor blocks
    /// Used for DMA blast mode testing across multiple test cases
    ///
    /// DMA Descriptor Format (from DMAControlBlocks.cs):
    /// - Word 0: KeyValue (0x8000 = BlockToBeTransmitted, 0x4000 = ReceiveBuffer, etc.)
    /// - Word 1: ByteCount
    /// - Word 2: MostAddress (buffer address high 16 bits)
    /// - Word 3: LeastAddress (buffer address low 16 bits)
    /// </summary>
    public static class HDLCDmaHelper
    {
        #region Key Flags
             
        #endregion Key Flags

        #region Read Received Data

        /// <summary>
        /// Read received data from a receive descriptor block after DMA reception
        /// </summary>
        /// <param name="ram">RAM buffer containing the descriptor and data</param>
        /// <param name="descriptorAddress">Address of the receive descriptor</param>
        /// <returns>Received data bytes, or null if no data received</returns>
        public static byte[] ReadReceivedData(byte[] ram, uint descriptorAddress)
        {
            // Read descriptor fields
            ushort keyValue = ReadWord(ram, descriptorAddress + 0);
            ushort byteCount = ReadWord(ram, descriptorAddress + 2);
            uint bufferAddress = ReadAddress(ram, descriptorAddress + 4);

            // Check if buffer has been marked as received
            bool isReceived = (keyValue & (ushort)KeyFlags.FullReceiverBlock) != 0;

            if (!isReceived || byteCount == 0)
            {
                return null; // No data received yet
            }

            // Read the received data from the buffer
            byte[] receivedData = new byte[byteCount];
            for (int i = 0; i < byteCount; i++)
            {
                receivedData[i] = ram[bufferAddress + i];
            }

            return receivedData;
        }

        /// <summary>
        /// Read all received data from a chain of receive descriptors
        /// </summary>
        /// <param name="ram">RAM buffer</param>
        /// <param name="firstDescriptorAddress">Address of first descriptor in chain</param>
        /// <param name="maxDescriptors">Maximum number of descriptors to check</param>
        /// <returns>Array of received data blocks (null entries for buffers not yet filled)</returns>
        public static byte[][] ReadReceivedDataChain(
            byte[] ram,
            uint firstDescriptorAddress,
            int maxDescriptors = 10)
        {
            byte[][] receivedBlocks = new byte[maxDescriptors][];
            uint currentDescAddr = firstDescriptorAddress;

            for (int i = 0; i < maxDescriptors; i++)
            {
                receivedBlocks[i] = ReadReceivedData(ram, currentDescAddr);

                // Check if this was the last descriptor (KeyValue = 0 means end)
                ushort keyValue = ReadWord(ram, currentDescAddr + 0);
                if (keyValue == 0)
                {
                    break;
                }

                currentDescAddr += 8;
            }

            return receivedBlocks;
        }

        /// <summary>
        /// Get the byte count from a descriptor (useful for checking how many bytes were received)
        /// </summary>
        public static ushort GetDescriptorByteCount(byte[] ram, uint descriptorAddress)
        {
            return ReadWord(ram, descriptorAddress + 2);
        }

        /// <summary>
        /// Get the key value from a descriptor (useful for checking descriptor status)
        /// </summary>
        public static ushort GetDescriptorKey(byte[] ram, uint descriptorAddress)
        {
            return ReadWord(ram, descriptorAddress + 0);
        }

        /// <summary>
        /// Check if a receive descriptor has been marked as received
        /// </summary>
        public static bool IsDescriptorReceived(byte[] ram, uint descriptorAddress)
        {
            ushort keyValue = GetDescriptorKey(ram, descriptorAddress);
            return (keyValue & (ushort)KeyFlags.FullReceiverBlock) != 0;
        }

        #endregion Read Received Data

        #region Helper Methods

        /// <summary>
        /// Write a 16-bit word to RAM at specified address (big-endian)
        /// </summary>
        private static void WriteWord(byte[] ram, uint address, ushort value)
        {
            ram[address + 0] = (byte)(value >> 8 & 0xFF);  // High byte
            ram[address + 1] = (byte)(value & 0xFF);          // Low byte
        }

        /// <summary>
        /// Write a 32-bit address to RAM as two 16-bit words (big-endian)
        /// </summary>
        private static void WriteAddress(byte[] ram, uint address, uint value)
        {
            // Word 2: MostAddress (high 16 bits)
            ram[address + 0] = (byte)(value >> 24 & 0xFF);
            ram[address + 1] = (byte)(value >> 16 & 0xFF);

            // Word 3: LeastAddress (low 16 bits)
            ram[address + 2] = (byte)(value >> 8 & 0xFF);
            ram[address + 3] = (byte)(value & 0xFF);
        }

        /// <summary>
        /// Read a 16-bit word from RAM at specified address (big-endian)
        /// </summary>
        private static ushort ReadWord(byte[] ram, uint address)
        {
            return (ushort)(ram[address] << 8 | ram[address + 1]);
        }

        /// <summary>
        /// Read a 32-bit address from RAM (two 16-bit words, big-endian)
        /// </summary>
        private static uint ReadAddress(byte[] ram, uint address)
        {
            uint mostAddress = (uint)(ram[address + 0] << 8 | ram[address + 1]);
            uint leastAddress = (uint)(ram[address + 2] << 8 | ram[address + 3]);
            return mostAddress << 16 | leastAddress;
        }

        #endregion Helper Methods

        #region HDLC Initialization Helpers

        /// <summary>
        /// The card start-up exactly as SINTRAN K does it (measured on nd100x; plan
        /// DOCS/ND_HDLC_COM5025_REMOVAL_PLAN_2026-12-20.md section 2, steps 1-12): the device clears come
        /// BEFORE INITIALIZE. <see cref="InitializeHDLCForDMA"/> does INITIALIZE first, the other way round.
        /// IOX offsets are from the card's base; the values are SINTRAN's, in octal.
        /// </summary>
        /// <returns>The first IOX+10 read (receiver transfer status), as SINTRAN's step 1 reads it.</returns>
        public static ushort SintranStartUp(NDBusHDLC hdlc, TestMemoryManager memory, uint paramAddr, ushort maxReceiveBlock)
        {
            ushort status = (ushort)hdlc.Read(Oct(10));              // 1: receiver transfer status
            hdlc.Write(Oct(3), Oct(20));                             // 2: chip sync/address register
            hdlc.Write(Oct(7), Oct(20));                             // 3: chip transmitter control
            hdlc.Write(Oct(13), Oct(20));                            // 4: transmitter transfer control: DMA module IE
            hdlc.Write(Oct(17), Oct(20));                            // 5: DMA command 0 = DEVICE CLEAR
            hdlc.Write(Oct(7), Oct(2));                              // 6: chip transmitter control
            hdlc.Write(Oct(11), Oct(100));                           // 7: DTR
            hdlc.Write(Oct(11), Oct(140));                           // 8: DTR + device clear / maintenance
            hdlc.Write(Oct(17), Oct(140));                           // 9: DEVICE CLEAR
            hdlc.Write(Oct(11), Oct(100));                           // 10: DTR

            // 11: INITIALIZE. Parameter block: mode, sync, length 0, displacements 0, maximum receive block, checksum 0.
            for (uint i = 0; i < 5; i++) memory.WriteDirectWord(paramAddr + i, 0);
            memory.WriteDirectWord(paramAddr + 5, maxReceiveBlock);
            memory.WriteDirectWord(paramAddr + 6, 0);
            hdlc.Write(Oct(15), (ushort)(paramAddr & 0xFFFF));
            hdlc.Write(Oct(17), (ushort)(Oct(400) | ((paramAddr >> 16) & 0x0F)));
            hdlc.Read(Oct(16));                                      // 12
            return status;
        }

        /// <summary>
        /// Receiver set-up as SINTRAN does it (plan section 2): +11 = 000100, +15 = list, +17 = 001000
        /// (RECEIVER START), read +16, +11 = 001734.
        /// </summary>
        public static void SintranReceiverStart(NDBusHDLC hdlc, uint listPtr)
        {
            hdlc.Write(Oct(11), Oct(100));
            hdlc.Write(Oct(15), (ushort)(listPtr & 0xFFFF));
            hdlc.Write(Oct(17), (ushort)(Oct(1000) | ((listPtr >> 16) & 0x0F)));
            hdlc.Read(Oct(16));
            hdlc.Write(Oct(11), Oct(1734));
        }

        /// <summary>
        /// One send as SINTRAN does it (plan section 2): +11 = 001734, +15 = list, +17 = 002000 + bank
        /// (TRANSMITTER START), read +16, +13 = 001134.
        /// </summary>
        public static void SintranSend(NDBusHDLC hdlc, uint listPtr)
        {
            hdlc.Write(Oct(11), Oct(1734));
            hdlc.Write(Oct(15), (ushort)(listPtr & 0xFFFF));
            hdlc.Write(Oct(17), (ushort)(Oct(2000) | ((listPtr >> 16) & 0x0F)));
            hdlc.Read(Oct(16));
            hdlc.Write(Oct(13), Oct(1134));
        }

        /// <summary>An octal number written as its decimal digits (1734 means octal 1734).</summary>
        private static ushort Oct(int digits) => Convert.ToUInt16(digits.ToString(), 8);

        /// <summary>
        /// Initialize HDLC controller for DMA operations using the proven working sequence
        /// Based on the successful HDLCIntegrationTests.InitializeDMA method
        /// 
        /// ⚠️ DO NOT TOUCH - This configuration matches the original ND100 machine initialization
        /// Any changes to these values must be approved and tested against the original hardware
        /// </summary>
        /// <param name="hdlc">HDLC controller to initialize</param>
        /// <param name="memory">Memory manager for DMA parameters</param>
        /// <param name="paramAddr">Address for DMA parameters in memory</param>
        public static void InitializeHDLCForDMA(NDBusHDLC hdlc, TestMemoryManager memory, uint paramAddr, ushort maxBlockSize=0x270)
        {
            // Step 1: Write Receiver Transfer Control - 0 ==> Clear "Maintenance mode"
            hdlc.Write((int)Register.WriteReceiverTransferControl, 0);

            // Step 2: Write Parameter Control Register (WPCR) - BCP Mode (0x47)
            // 8-bit characters, strip sync enabled, Basic Control Procedure
            // hdlc.Write((int)Register.WritePCR, 0x0047); ??
            hdlc.Write((int)Register.WritePCR, 0);


            // Step 3: Write Sync/Address Register (WSAR) - Initialization (0xFF)
            hdlc.Write((int)Register.WriteSAR, 0x00FF);

            // Write DMA parameters to memory - USING CORRECT VALUES FROM WORKING TEST
            memory.WriteDirectWord(paramAddr + 0, 0x0000); // Parameter Control Register // WAS 0x00C6??
            memory.WriteDirectWord(paramAddr + 1, 0x0000); // Sync/Address Register   // WAS 0x7E???
            memory.WriteDirectWord(paramAddr + 2, 0x0000); // Character Length (8 bits) //0=8 bit
            memory.WriteDirectWord(paramAddr + 3, 0x0000); // Displacement1 = 0
            memory.WriteDirectWord(paramAddr + 4, 0x0000); // Displacement2 = 0
            memory.WriteDirectWord(paramAddr + 5, maxBlockSize); // Max Receiver Block Length (0x270 = 624 bytes)
            memory.WriteDirectWord(paramAddr + 6, 0x0000); // Checksum (will be written by DMA)

            // Execute INITIALIZE command
            hdlc.Write((int)Register.WriteDMAAddress, (ushort)(paramAddr & 0xFFFF));
            ushort dmaCmd = (ushort)((int)DMACommands.INITIALIZE << 8 | paramAddr >> 16 & 0x0F);
            hdlc.Write((int)Register.WriteDMACommand, dmaCmd);

            // Step 4: Write Receiver Transfer Control - Follow EXACT SinTran sequence
            // First set BlockEndIE only (0x0100) - SinTran pattern

            RTCBits rtc = RTCBits.DTR;
            hdlc.Write((int)Register.WriteReceiverTransferControl, (ushort)rtc); //00100 => Bit 6 → DTR

            rtc = RTCBits.DTR | RTCBits.DeviceClear_SelectMaintenance;
            hdlc.Write((int)Register.WriteReceiverTransferControl, (ushort)rtc); //00140 => Bit 6 → DTR | Bit 5 → DeviceClear_SelectMaintenance

            // Execute DEVICE_CLEAR command (0x0140)
            dmaCmd = (ushort)((int)DMACommands.DEVICE_CLEAR << 8 | paramAddr >> 16 & 0x0F);
            hdlc.Write((int)Register.WriteDMACommand, dmaCmd);

            // Wait for DEVICE_CLEAR command to complete
            while (hdlc.Read((int)Register.ReadDMACommand) != 0) { /* Wait */ }

            // Reset to BlockEndIE only
            rtc = RTCBits.DTR;
            hdlc.Write((int)Register.WriteReceiverTransferControl, (ushort)rtc); //00100 => Bit 6 → DTR

#if false // this must be done when the different parts ACTULLY is started
            // The values are SINTRAN's octal ones (Oct(1734) = octal 001734); they were once written as hex (0x1734).

            // Execute RECEIVER_START command (Oct(1001)) - this should enable EnableReceiverDMA
            hdlc.Write((int)Register.WriteDMAAddress, (ushort)(paramAddr & 0xFFFF));
            hdlc.Write((int)Register.WriteDMACommand, Oct(1001));

            // Wait for RECEIVER_START command to complete
            while (hdlc.Read((int)Register.ReadDMACommand) != 0) { /* Wait */ }

            // Set final receiver control - EnableReceiver + DTR + BlockEndIE + FrameEndIE + ListEndIE + Bit15 (Oct(1734))
            hdlc.Write((int)Register.WriteReceiverTransferControl, Oct(1734));

            // Step 5: Write Transmitter Transfer Control - Use SinTran value (Oct(1134))
            // TransmitterEnabled | EnableTransmitterDMA | DMAModuleIE | RequestToSend | BlockEndIE | FrameEndIE
            hdlc.Write((int)Register.WriteTransmitterTransferControlRegister, Oct(1134));

            // Step 6: Execute TRANSMITTER_START command (Oct(2006)) - SinTran pattern
            hdlc.Write((int)Register.WriteDMAAddress, (ushort)(paramAddr & 0xFFFF));
            hdlc.Write((int)Register.WriteDMACommand, Oct(2006));

            // Wait for TRANSMITTER_START command to complete
            while (hdlc.Read((int)Register.ReadDMACommand) != 0) { /* Wait */ }
#endif
        }



        /// <summary>
        /// Setup transmit buffer for DMA transmission using working test pattern
        /// </summary>
        /// <param name="memory">Memory manager</param>
        /// <param name="listPtr">Address of DMA control block list</param>
        /// <param name="dataAddr">Address of data buffer</param>
        /// <param name="data">Data to transmit</param>
        public static void SetupTransmitBuffer(TestMemoryManager memory, uint listPtr, uint dataAddr, byte[] data)
        {
            // Write DCB (DMA Control Block) - same as working test
            // For a complete HDLC frame in a single block, set RSOM + REOM + BlockToBeTransmitted

            DCB dcb = new DCB();
            KeyFlags flags = KeyFlags.BlockToBeTransmitted | KeyFlags.RCOST_RSOM | KeyFlags.RCOST_REOM;
            InitDCB(dcb, listPtr, flags, (ushort)data.Length, dataAddr);
            WriteDCB(dcb, memory, data);
        }

        /// <summary>
        /// Setup transmit buffers for DMA transmission using working test pattern
        /// </summary>
        /// <param name="memory">Memory manager</param>
        /// <param name="lPtr">Address of DMA control block list</param>
        /// <param name="dPtr">Address of data buffer</param>
        /// <param name="data">Data to transmit</param>
        public static void SetupTransmitBuffers(TestMemoryManager memory, uint lPtr, uint dPtr, List<byte[]> data)
        {
            // Write a DCB (DMA Control Block) - pr data block
            // For a complete HDLC frame in a single block, set RSOM + REOM + BlockToBeTransmitted

            int offset = 0;
            int last = data.Count;
            KeyFlags flags;
            for (int i=0; i<=last; i++)
            {
                uint dataPointer = (uint)(dPtr + offset);
                uint listPointer = (uint)(lPtr + (i * 8));

                DCB dcb = new DCB();
                if (i == last)
                {                    
                    InitDCB(dcb, listPointer, 0, 0, 0); //flags==0 indicates end of TX list
                    WriteDCB(dcb, memory);
                    break;
                }
                else
                {
                    flags = KeyFlags.BlockToBeTransmitted | KeyFlags.RCOST_RSOM | KeyFlags.RCOST_REOM;
                    InitDCB(dcb, listPointer, flags, (ushort)data[i].Length, dataPointer);
                    WriteDCB(dcb, memory, data[i]);

                    offset += data[i].Length;
                }
                    
            }
           
        }

        /// <summary>
        /// Setup transmit buffers for DMA transmission using working test pattern
        /// </summary>
        /// <param name="memory">Memory manager</param>
        /// <param name="lPtr">Address of DMA control block list</param>
        /// <param name="dPtr">Address of data buffer</param>
        /// <param name="data">Data to transmit</param>
        public static void SetupTransmitBuffers(TestMemoryManager memory, uint lPtr, uint dPtr, List<ControlBlock> cbs)
        {
            // Write a DCB (DMA Control Block) - pr data block
            // For a complete HDLC frame in a single block, set RSOM + REOM + BlockToBeTransmitted

            int offset = 0;
            int last = cbs.Count;
            KeyFlags flags;
            
            for (int i = 0; i <= last; i++)
            {
                // NOTE: MEMORY is WORD so calcualte corectly!
                uint dataPointer = (uint)(dPtr + offset);
                uint listPointer = (uint)(lPtr + (i * 4));
                DCB dcb;

                if (i == last)
                {
                    dcb= new DCB();
                    InitDCB(dcb, listPointer, 0, 0, 0); //flags==0 indicates end of TX list
                    WriteDCB(dcb, memory);
                    break;
                }
                else
                {
                    ControlBlock cb = cbs[i];
                    dcb = new DCB();

                    InitDCB(dcb, listPointer, cb.key, (ushort)cb.data!.Length, dataPointer);
                    WriteDCB(dcb, memory, cb.data);

                    offset += (cb.data.Length / 2) + 10; // Convert to 10 and add 10 words "buffer" just in case
                }

            }

        }


        public static void InitDCB(DCB description, uint memPtr, KeyFlags flags, ushort byteCount, uint address)
        {
            description.ListPointer = memPtr;

            description.KeyValue = (ushort)flags;
            description.ByteCount = byteCount;
            description.MostAddress = (ushort)(address >> 16 & 0xFFFF);
            description.LeastAddress = (ushort)(address & 0xFFFF);
        }

        public static void WriteDCB(DCB description, TestMemoryManager mem, byte[]? data=null)
        {

            uint memPtr = description.ListPointer;
            // Where in memory is data to be stored
            uint dataAddr = (uint)(description.LeastAddress | description.MostAddress << 16);



            Console.WriteLine($"[DCB_W]   ListPtr =>: 0x{memPtr:X6}");            
            Console.WriteLine($"[DCB_W]   Key       : {description.Key}");            
            Console.WriteLine($"[DCB_W]   ByteCount : {description.ByteCount} bytes");
            Console.WriteLine($"[DCB_W]   DataAddr  : 0x{dataAddr:X6}");

            mem.WriteDirectWord(memPtr++, description.KeyValue); // INTEGER LKEY   % LIST KEY
            mem.WriteDirectWord(memPtr++, description.ByteCount);             // address+1: ByteCount (in BYTES)
            mem.WriteDirectWord(memPtr++, description.MostAddress);           // address+2: Buffer address MSW
            mem.WriteDirectWord(memPtr++, description.LeastAddress);          // address+3: Buffer address LSW

            // Clear area
            ushort wordCount = (ushort)(description.ByteCount / 2);
            for (uint i = 0; i < wordCount; i++)
            {
                mem.WriteDirectWord(dataAddr + i, 0);
            }

            // write data buffer if provided
            if (data != null)
            {                
                mem.WriteDirectByteBuffer(dataAddr, data);
            }
            Console.WriteLine($"[DCB_W]   -----------------------------");
        }

        /// <summary>
        /// Setup receive buffer for DMA reception
        /// </summary>
        /// <param name="mem">Memory manager</param>
        /// <param name="listPtr">Address of DMA control block list</param>
        /// <param name="dataAddr">Address of data buffer</param>
        /// <param name="byteCount">Maximum buffer size</param>
        public static void SetupReceiveBuffer(TestMemoryManager mem, uint listPtr, uint dataAddr, ushort byteCount)
        {

            DCB dcb = new DCB();
            InitDCB(dcb, listPtr, KeyFlags.EmptyReceiverBlock, byteCount, dataAddr);
            WriteDCB(dcb, mem);
        }



        /// <summary>
        /// Setup multiple receive buffers for DMA reception
        /// </summary>
        /// <param name="mem">Memory manager</param>
        /// <param name="listPtr">Address of DMA control block list</param>
        /// <param name="dataAddr">Address of data buffer</param>
        /// <param name="byteCount">Maximum buffer size</param>
        public static void SetupReceiveBuffers(TestMemoryManager mem, uint listPtr, uint dataAddr, ushort byteCount, ushort count)
        {
            for (ushort i = 0; i < count; i++)
            {
                DCB dcb = new DCB();
                InitDCB(dcb, listPtr, KeyFlags.EmptyReceiverBlock, byteCount, dataAddr);
                WriteDCB(dcb, mem);

                // Update pointers for next buffer
                // NOTE: Memory is WORD memory, so offsets are in WORDS (2 bytes)
                listPtr += 4;
                dataAddr += (uint)((byteCount/2) + 10); // add some extra space between buffers
            }
        }        
        

        public static DCB ReadDCB(uint memPtr, TestMemoryManager ram)
        {
            DCB dcb = new DCB();
            
            Console.WriteLine($"[DCB_R]   ListPtr   : 0x{memPtr:X6}");
            Console.WriteLine($"[DCB_R]   -----------------------------");

            // Read descriptor fields            
            dcb.KeyValue = ram.ReadDirectWord(memPtr++);
            dcb.ByteCount = ram.ReadDirectWord(memPtr++);
            dcb.MostAddress = ram.ReadDirectWord(memPtr++);
            dcb.LeastAddress = ram.ReadDirectWord(memPtr++);


            Console.WriteLine($"[DCB_R]   Key       : {dcb.Key}");
            Console.WriteLine($"[DCB_R]   ByteCount : {dcb.ByteCount} bytes");
            Console.WriteLine($"[DCB_R]   DataAddr  : 0x{dcb.DataMemoryAddress:X6}");

            return dcb;
        }

        /// <summary>
        /// Read Data buffer pointed to by this DCB
        /// </summary>
        /// <param name="dcb"></param>
        /// <param name="ram"></param>
        /// <returns></returns>
        public static byte[]? ReadDCBData(DCB dcb, TestMemoryManager ram)
        { 
            if ((dcb.ByteCount>0) && (dcb.DataMemoryAddress>0))
            {
                return ReadDataFromBuffer(ram, dcb.DataMemoryAddress, dcb.ByteCount);
            }

            return null;
        }

        /// <summary>
        /// Start DMA transmitter
        /// </summary>
        /// <param name="hdlc">HDLC controller</param>
        /// <param name="listPtr">Address of DMA control block list</param>
        public static void StartTransmitter(NDBusHDLC hdlc, uint listPtr)
        {

            // This function starts the DMA transmiter
            //  * NB! DCB's need to be created BEFORE starting transmitter!!
            //  * Write Transmitter Transfer Control 
            //    >   001734 = 001111011100 = 0x3DC  => TransmitterEnabled | EnableTransmitterDMA | DMAModuleIE | HalfDuplex| RequestToSend | ModemStatusChangeIE | BlockEndIE | FrameEndIE | ListEndIE
            //    >   001134 = 001001011100 = 0x25C  => TransmitterEnabled | EnableTransmitterDMA | DMAModuleIE |           | RequestToSend |                     |            | FrameEndIE |
            //
            //  * Execute TRANSMITTER_START command (0x2006) 


            // Read transmitter status to latch modem signals (CTS etc.) before enabling interrupts.
            // This clears any pending modem status difference so writing TTC with ModemStatusChangeIE
            // won't immediately trigger a spurious level 12 interrupt.
            hdlc.Read((int)Register.ReadTransmitterTransferStatus);

            // Write Transmitter Transfer Control (001734 / 0x3DC)
            // TransmitterEnabled | EnableTransmitterDMA | DMAModuleIE | RequestToSend | BlockEndIE | FrameEndIE
            TTCBits ttc = TTCBits.TransmitterEnabled | TTCBits.EnableTransmitterDMA | TTCBits.DMAModuleIE | TTCBits.RequestToSend | TTCBits.ModemStatusChangeIE | TTCBits.BlockEndIE | TTCBits.FrameEndIE;
            hdlc.Write((int)Register.WriteTransmitterTransferControlRegister, (ushort)ttc);


            //hdlc.Write((int)Register.WriteTransmitterTransferControlRegister, 0x1134);


            // Execute DMA TRANSMITTER_START command (0x2006)
            hdlc.Write((int)Register.WriteDMAAddress, (ushort)(listPtr & 0xFFFF));
            ushort dmaCmd = (ushort)((int)DMACommands.TRANSMITTER_START << 8 | listPtr >> 16 & 0x0F);
            hdlc.Write((int)Register.WriteDMACommand, dmaCmd);

            WaitForDmaCommandComplete(hdlc);
        }


        public static void WaitForDmaCommandComplete(NDBusHDLC hdlc)
        {
            // Wait for DMA command to complete
            int MAX_WAIT = 1000; // Wait max 1000 tick
            int cnt = 0;

            while (true)
            {
                if (hdlc.Read((int)Register.ReadDMACommand) == 0) break;
                if (cnt > MAX_WAIT)
                {
                    Console.WriteLine("DMA controller didnt react");
                    break;
                }

                hdlc.Clock();
                cnt++;
            }

        }

        /// <summary>
        /// Start DMA receiver
        /// </summary>
        /// <param name="hdlc">HDLC controller</param>
        /// <param name="listPtr">Address of DMA control block list</param>
        public static void StartReceiver(NDBusHDLC hdlc, uint listPtr)
        {

            // This function does:
            //  * Sets up ONE DCB for receive data buffer
            //  * Execute RECEIVER_START command (0x1001) - this should enable EnableReceiverDMA
            //  * WriteReceiverTransferControl  - EnableReceiver + DTR + BlockEndIE + FrameEndIE + ListEndIE + Bit15 (0x1734)


            Console.WriteLine($"[DMA RX] Starting receiver with listPtr=0x{listPtr:X4}");
            hdlc.Write((int)Register.WriteDMAAddress, (ushort)(listPtr & 0xFFFF));
            ushort dmaCmd = (ushort)((int)DMACommands.RECEIVER_START << 8 | listPtr >> 16 & 0x0F);
            Console.WriteLine($"[DMA RX] Writing DMA command: 0x{dmaCmd:X4} (RECEIVER_START)");
            hdlc.Write((int)Register.WriteDMACommand, dmaCmd);

            // Wait for RECEIVER_START command to complete
            InterruptInfo ii = new InterruptInfo();

            WaitForDmaCommandComplete(hdlc);

            // Set final receiver control - (001734 = 0x3DC = 9,8,7,6,4,3,2)
            RTCBits rtc = RTCBits.EnableReceiver | RTCBits.EnableReceiverDMA | RTCBits.DMAModuleIE | RTCBits.DTR | RTCBits.ModemStatusChangeIE | RTCBits.BlockEndIE | RTCBits.FrameEndIE;
            hdlc.Write((int)Register.WriteReceiverTransferControl, (ushort)rtc);

            // Note: Do NOT read ReceiverTransferStatus here — it clears DMA status bits
            // (ListEmpty, FrameEnd, etc.) that the interrupt handler needs to see.
        }

        /// <summary>
        /// Read received data from DMA buffer
        /// </summary>
        /// <param name="memory">Memory manager</param>
        /// <param name="dataAddr">Address of data buffer</param>
        /// <param name="byteCount">Number of bytes to read</param>
        /// <param name="displacement">Displacement offset (use 0 for now)</param>
        /// <returns>Received data</returns>
        public static byte[] ReadDataFromBuffer(TestMemoryManager memory, uint dataAddr, int byteCount, int displacement = 0)
        {
            Console.WriteLine($"[DMA RX] Reading data from buffer:");
            Console.WriteLine($"[DMA RX]   DataAddr     : 0x{dataAddr:X6}");
            Console.WriteLine($"[DMA RX]   ByteCount    : {byteCount}");
            Console.WriteLine($"[DMA RX]   Displacement : {displacement}");

            byte[] result = new byte[byteCount];
            uint readAddr = dataAddr + (uint)displacement;

            for (int i = 0; i < byteCount; i += 2)
            {
                ushort word = memory.ReadDirectWord(readAddr++);

                // Extract bytes from word (big-endian)
                if (i < byteCount)
                    result[i] = (byte)(word >> 8);
                if (i + 1 < byteCount)
                    result[i + 1] = (byte)(word & 0xFF);
            }

            // Log first few bytes to see what we're reading
            int logBytes = Math.Min(16, result.Length);
            Console.WriteLine($"[DMA RX] Read {result.Length} bytes: {BitConverter.ToString(result, 0, logBytes)}{(result.Length > logBytes ? "..." : "")}");

            // Check if all bytes are zero
            bool allZeros = true;
            for (int i = 0; i < result.Length; i++)
            {
                if (result[i] != 0)
                {
                    allZeros = false;
                    break;
                }
            }

            if (allZeros)
            {
                Console.WriteLine($"[DMA RX] ⚠️  WARNING: All {result.Length} bytes are zero - DMA receiver may not have written data!");
            }
            else
            {
                Console.WriteLine($"[DMA RX] ✓ Found non-zero data in buffer");
            }

            return result;
        }

        #endregion HDLC Initialization Helpers

        #region Tick Calculation Helpers

        /// <summary>
        /// Calculate required ticks for DMA operations based on data size
        /// Formula: 500 initial delay + 100 ticks per byte + extra buffer
        /// </summary>
        /// <param name="dataSize">Size of data to transmit/receive</param>
        /// <param name="extraBuffer">Additional buffer ticks (default 5000)</param>
        /// <returns>Total ticks needed for DMA operations</returns>
        public static int CalculateRequiredTicks(int dataSize, int extraBuffer = 5000)
        {
            return 500 + dataSize * 100 + extraBuffer;
        }

        #endregion Tick Calculation Helpers

        #region Buffer Continuation Support

        /// <summary>
        /// Check if transmitter has finished transmission (TransmissionFinished flag)
        /// </summary>
        /// <param name="controller">HDLC controller to check</param>
        /// <returns>True if transmission finished</returns>
        public static bool CheckTransmissionFinished(NDBusHDLC controller)
        {
            // Read Transmitter Transfer Status register
            ushort status = controller.Read((int)Register.ReadTransmitterTransferStatus);
            return (status & (ushort)TTSBits.TransmissionFinished) != 0;
        }

        /// <summary>
        /// Check if receiver list is empty (ListEmpty flag)
        /// </summary>
        /// <param name="controller">HDLC controller to check</param>
        /// <returns>True if receiver list is empty</returns>
        public static bool CheckListEmpty(NDBusHDLC controller)
        {
            // Read Receiver Transfer Status register
            ushort status = controller.Read((int)Register.ReadReceiverTransferStatus);
            return (status & (ushort)RTSBits.ListEmpty) != 0;
        }

        /// <summary>
        /// Restart transmitter after TransmissionFinished condition
        /// </summary>
        /// <param name="controller">HDLC controller</param>
        /// <param name="memory">Memory manager</param>
        /// <param name="listPtr">Address of new DMA control block list</param>
        // TODO: FLAKY IN TCP MODE — Known race condition causes intermittent stalls.
        //
        // InitializeHDLCForDMA triggers DTR transitions that change modem state.
        // StartTransmitter reads ReadTransmitterTransferStatus to latch CTS, then
        // writes TTC with ModemStatusChangeIE. In TCP mode, the modem worker thread
        // can deliver a CTS change between the latch read and the TTC write. When
        // that happens, a spurious level-12 interrupt fires, IDENT clears DMAModuleIE,
        // and the real TransmissionFinished never generates an interrupt — the
        // transmitter silently stalls.
        //
        // Possible fixes:
        //   1. Remove ModemStatusChangeIE from TTC flags if not needed for HDLC operation
        //   2. Avoid full re-initialization — just issue TRANSMITTER_START without
        //      calling InitializeHDLCForDMA (skip the DTR transitions entirely)
        //   3. Detect when IDENT clears DMAModuleIE and re-enable it in the
        //      interrupt handler
        public static void RestartTransmitter(NDBusHDLC controller, TestMemoryManager memory, uint listPtr)
        {
            // Re-initialize the entire HDLC controller to reset its state after TransmissionFinished
            // This is necessary because TransmissionFinished puts the DMA engine in a stopped state
            InitializeHDLCForDMA(controller, memory, 0x2000);

            // Start transmitter with new list
            StartTransmitter(controller, listPtr);
        }

        /// <summary>
        /// Restart receiver after ListEmpty condition
        /// </summary>
        /// <param name="controller">HDLC controller</param>
        /// <param name="memory">Memory manager</param>
        /// <param name="listPtr">Address of new DMA control block list</param>
        public static void RestartReceiver(NDBusHDLC controller, TestMemoryManager memory, uint listPtr)
        {
            // Clear ListEmpty flag by writing Receiver Transfer Control
            ushort control = controller.Read((int)Register.ReadReceiverTransferStatus);
            control &= unchecked((ushort)~RTSBits.ListEmpty); // Clear the flag
            controller.Write((int)Register.WriteReceiverTransferControl, control);

            // Start receiver with new list
            StartReceiver(controller, listPtr);
        }

        /// <summary>
        /// Generate reproducible test data with a pattern for validation
        /// </summary>
        /// <param name="size">Size of data to generate</param>
        /// <param name="seed">Seed for reproducible pattern (default 0x1234)</param>
        /// <returns>Generated pattern data</returns>
        public static byte[] GeneratePatternData(int size, int seed = 0x1234)
        {
            byte[] data = new byte[size];
            Random random = new Random(seed);

            // Generate pattern: alternating sections of different patterns
            for (int i = 0; i < size; i++)
            {
                switch (i / 256 % 4)
                {
                    case 0: // Sequential pattern
                        data[i] = (byte)(i & 0xFF);
                        break;
                    case 1: // Random pattern
                        data[i] = (byte)random.Next(0, 256);
                        break;
                    case 2: // Reverse pattern
                        data[i] = (byte)(size - i & 0xFF);
                        break;
                    case 3: // Fixed pattern
                        data[i] = (byte)(0xAA ^ i & 0xFF);
                        break;
                }
            }

            return data;
        }

        /// <summary>
        /// Validate pattern data byte-by-byte with detailed error reporting
        /// </summary>
        /// <param name="received">Received data</param>
        /// <param name="expected">Expected pattern data</param>
        /// <param name="maxErrors">Maximum errors to report (default 10)</param>
        /// <returns>True if data matches, false if errors found</returns>
        public static bool ValidatePatternData(byte[] received, byte[] expected, int maxErrors = 10)
        {
            if (received == null || expected == null)
            {
                Console.WriteLine("ERROR: Received or expected data is null");
                return false;
            }

            if (received.Length != expected.Length)
            {
                Console.WriteLine($"ERROR: Length mismatch - Received: {received.Length}, Expected: {expected.Length}");
                return false;
            }

            int errorCount = 0;
            for (int i = 0; i < received.Length && errorCount < maxErrors; i++)
            {
                if (received[i] != expected[i])
                {
                    Console.WriteLine($"ERROR: Byte {i}: Received 0x{received[i]:X2}, Expected 0x{expected[i]:X2}");
                    errorCount++;
                }
            }

            if (errorCount > 0)
            {
                Console.WriteLine($"ERROR: Found {errorCount} byte mismatches (showing first {Math.Min(errorCount, maxErrors)})");
                return false;
            }

            return true;
        }

        #endregion Buffer Continuation Support

        #region Interrupt Handling

        /// <summary>
        /// DMA event data for callback parameters
        /// </summary>
        public class DMAEventData
        {
            /// <summary>
            /// The HDLC controller that generated the event
            /// </summary>
            public NDBusHDLC Controller { get; set; }

            /// <summary>
            /// Index of the controller (0-based)
            /// </summary>
            public int ControllerIndex { get; set; }

            /// <summary>
            /// Name of the controller for logging
            /// </summary>
            public string ControllerName { get; set; }

            /// <summary>
            /// Whether this event is from transmitter (true) or receiver (false)
            /// </summary>
            public bool IsTransmitter { get; set; }

            /// <summary>
            /// Additional event-specific data
            /// </summary>
            public object? EventData { get; set; }
        }

        /// <summary>
        /// DMA event callbacks for test code to react to interrupt events
        /// Test code receives the actual status register values to analyze all bits
        /// </summary>
        public class DMAEventCallbacks
        {
            /// <summary>
            /// Called when a transmitter interrupt occurs (level 12)
            /// Receives the actual status register value (ushort) for full analysis
            /// </summary>
            public Action<DMAEventData, ushort>? OnTransmitterInterrupt { get; set; }

            /// <summary>
            /// Called when a receiver interrupt occurs (level 13)
            /// Receives the actual status register value (ushort) for full analysis
            /// </summary>
            public Action<DMAEventData, ushort>? OnReceiverInterrupt { get; set; }
        }

        /// <summary>
        /// Handle interrupts properly by checking interrupt bits and calling IDENT
        /// This is the central reusable interrupt handling logic for HDLC controllers with callbacks
        /// </summary>
        /// <param name="controllers">Array of HDLC controllers to check</param>
        /// <param name="interruptInfos">Array of corresponding InterruptInfo objects</param>
        /// <param name="controllerNames">Array of controller names for logging</param>
        /// <param name="callbacks">Optional callbacks for DMA events</param>
        public static void HandleInterrupts(NDBusHDLC[] controllers, InterruptInfo[] interruptInfos, string[] controllerNames, DMAEventCallbacks callbacks = null)
        {
            if (controllers.Length != interruptInfos.Length || controllers.Length != controllerNames.Length)
            {
                throw new ArgumentException("Controllers, interruptInfos, and controllerNames arrays must have the same length");
            }

            // Check for interrupt level 12 (transmitter) and 13 (receiver)
            for (ushort level = 12; level <= 13; level++)
            {
                // Check if this interrupt level is set in any controller's interrupt info
                bool interruptPending = false;
                List<int> pendingControllers = new List<int>();

                for (int i = 0; i < controllers.Length; i++)
                {
                    if ((interruptInfos[i].interruptBits & 1 << level) != 0)
                    {
                        interruptPending = true;
                        pendingControllers.Add(i);
                        // Reduced logging - only log when we actually handle the interrupt
                        // Console.WriteLine($"[INTERRUPT] Level {level} interrupt detected in {controllerNames[i]}");
                    }
                }

                if (interruptPending)
                {
                    // Only call IDENT on controllers that have the interrupt bit set
                    bool interruptHandled = false;
                    for (int i = 0; i < pendingControllers.Count; i++)
                    {
                        int controllerIndex = pendingControllers[i];
                        ushort ident = controllers[controllerIndex].IDENT(level);
                        if (ident > 0)
                        {
                            Console.WriteLine($"[INTERRUPT] {controllerNames[controllerIndex]} responded to IDENT({level}) with {ident:X4}");
                            // Interrupt handled by this controller - analyze status register and trigger callbacks
                            AnalyzeInterruptStatus(controllers[controllerIndex], level, controllerNames[controllerIndex], callbacks, controllerIndex);
                            // Clear the interrupt bit
                            interruptInfos[controllerIndex].interruptBits &= (ushort)~(1 << level);
                            interruptHandled = true;
                            break; // Only one controller should respond to IDENT
                        }
                    }

                    if (!interruptHandled)
                    {
                        Console.WriteLine($"[INTERRUPT] No device responded to IDENT({level})");
                        // Clear interrupt bits for all controllers that had the interrupt bit set
                        for (int i = 0; i < pendingControllers.Count; i++)
                        {
                            int controllerIndex = pendingControllers[i];
                            interruptInfos[controllerIndex].interruptBits &= (ushort)~(1 << level);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Handle interrupts for two controllers (convenience method)
        /// </summary>
        /// <param name="controller1">First HDLC controller</param>
        /// <param name="controller2">Second HDLC controller</param>
        /// <param name="interruptInfo1">Interrupt info for controller 1</param>
        /// <param name="interruptInfo2">Interrupt info for controller 2</param>
        /// <param name="controller1Name">Name for controller 1</param>
        /// <param name="controller2Name">Name for controller 2</param>
        /// <param name="callbacks">Optional callbacks for DMA events</param>
        public static void HandleInterrupts(NDBusHDLC controller1, NDBusHDLC controller2,
            InterruptInfo interruptInfo1, InterruptInfo interruptInfo2,
            string controller1Name = "Controller 1", string controller2Name = "Controller 2",
            DMAEventCallbacks callbacks = null)
        {
            NDBusHDLC[] controllers = { controller1, controller2 };
            InterruptInfo[] interruptInfos = { interruptInfo1, interruptInfo2 };
            string[] controllerNames = { controller1Name, controller2Name };

            HandleInterrupts(controllers, interruptInfos, controllerNames, callbacks);
        }

        /// <summary>
        /// Analyze interrupt status register to understand what caused the interrupt
        /// This is the central reusable status analysis logic with callback support
        /// </summary>
        /// <param name="controller">HDLC controller that had the interrupt</param>
        /// <param name="level">Interrupt level (12 for transmitter, 13 for receiver)</param>
        /// <param name="controllerName">Name for logging purposes</param>
        /// <param name="callbacks">Optional callbacks for DMA events</param>
        /// <param name="controllerIndex">Index of the controller (for callback identification)</param>
        public static void AnalyzeInterruptStatus(NDBusHDLC controller, ushort level, string controllerName, DMAEventCallbacks callbacks = null, int controllerIndex = 0)
        {
            if (level == 12) // Transmitter interrupt
            {
                // Read Transmitter Transfer Status register
                ushort status = controller.Read((int)Register.ReadTransmitterTransferStatus);
                // Reduced logging - only log important status
                if ((status & (ushort)TTSBits.TransmissionFinished) != 0)
                    Console.WriteLine($"[{controllerName}] TransmitterTransferStatus: 0x{status:X4} - TRANSMISSION_FINISHED");

                // Trigger callback with full status register value
                var eventData = new DMAEventData
                {
                    Controller = controller,
                    ControllerIndex = controllerIndex,
                    ControllerName = controllerName,
                    IsTransmitter = true,
                    EventData = status
                };
                callbacks?.OnTransmitterInterrupt?.Invoke(eventData, status);
            }
            else if (level == 13) // Receiver interrupt
            {
                // Read Receiver Transfer Status register
                ushort status = controller.Read((int)Register.ReadReceiverTransferStatus);
                Console.WriteLine($"[{controllerName}] ReceiverTransferStatus: 0x{status:X4}");

                // Check for specific status bits like SinTran does
                if ((status & (ushort)RTSBits.DataAvailable) != 0)
                    Console.WriteLine($"[{controllerName}] DataAvailable bit set!");
                if ((status & (ushort)RTSBits.ListEnd) != 0)
                    Console.WriteLine($"[{controllerName}] ListEnd bit set!");
                if ((status & (ushort)RTSBits.ListEmpty) != 0)
                    Console.WriteLine($"[{controllerName}] ListEmpty bit set!");

                // Trigger callback with full status register value
                var eventData = new DMAEventData
                {
                    Controller = controller,
                    ControllerIndex = controllerIndex,
                    ControllerName = controllerName,
                    IsTransmitter = false,
                    EventData = status
                };
                callbacks?.OnReceiverInterrupt?.Invoke(eventData, status);
            }
        }

        #endregion Interrupt Handling

        #region DCB Diagnostic Helpers

        /// <summary>
        /// Decode DCB key value and return human-readable status
        /// </summary>
        public static string DecodeDCBKey(ushort keyValue)
        {
            var keyBits = (ushort)(keyValue & 0x0700);

            string keyType = keyBits switch
            {
                0x0200 => "EmptyReceiverBlock",
                0x0300 => "FullReceiverBlock",
                0x0400 => "BlockToBeTransmitted",
                0x0500 => "AlreadyTransmittedBlock",
                0x0600 => "NewListPointer",
                _ => $"Unknown (0x{keyBits:X3})"
            };

            var flags = new List<string>();
            if ((keyValue & 0x0001) != 0) flags.Add("RSOM");
            if ((keyValue & 0x0002) != 0) flags.Add("REOM");
            if ((keyValue & 0x0004) != 0) flags.Add("RX_GAAB");
            if ((keyValue & 0x0008) != 0) flags.Add("XBLDN/RX_OVR");
            if ((keyValue & 0x0080) != 0) flags.Add("RX_ERR");
            if ((keyValue & 0x0100) != 0) flags.Add("BLOCK_DONE");

            string flagStr = flags.Count > 0 ? $" | {string.Join(" | ", flags)}" : "";
            return $"{keyType}{flagStr}";
        }

        /// <summary>
        /// Check and log transmitter DCB status
        /// </summary>
        public static void CheckTransmitterDCB(TestMemoryManager memory, uint dcbAddress, string context)
        {
            try
            {
                int data;
                memory.ReadWord(dcbAddress, out data);
                var keyValue = (ushort)data;

                memory.ReadWord(dcbAddress + 1, out data);
                var byteCount = (ushort)data;

                var decoded = DecodeDCBKey(keyValue);
                Console.WriteLine($"[{context}] TX DCB at 0x{dcbAddress:X4}: 0x{keyValue:X4} = {decoded}, ByteCount: {byteCount}");

                // Check specific conditions
                if ((keyValue & 0x0700) == 0x0500)
                {
                    Console.WriteLine($"[{context}] ✓ Transmission complete - DCB marked as AlreadyTransmittedBlock");
                }
                else if ((keyValue & 0x0700) == 0x0400)
                {
                    Console.WriteLine($"[{context}] ⏳ Waiting for transmission - DCB still BlockToBeTransmitted");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[{context}] Failed to read TX DCB: {ex.Message}");
            }
        }

        /// <summary>
        /// Check and log receiver DCB status
        /// </summary>
        public static void CheckReceiverDCB(TestMemoryManager memory, uint dcbAddress, string context)
        {
            try
            {
                int data;
                memory.ReadWord(dcbAddress, out data);
                var keyValue = (ushort)data;

                memory.ReadWord(dcbAddress + 1, out data);
                var byteCount = (ushort)data;

                var decoded = DecodeDCBKey(keyValue);
                Console.WriteLine($"[{context}] RX DCB at 0x{dcbAddress:X4}: 0x{keyValue:X4} = {decoded}, ByteCount: {byteCount}");

                // Check specific conditions
                if ((keyValue & 0x0700) == 0x0300)
                {
                    Console.WriteLine($"[{context}] ✓ Reception complete - DCB marked as FullReceiverBlock");
                }
                else if ((keyValue & 0x0700) == 0x0200)
                {
                    if ((keyValue & 0x0008) != 0)
                    {
                        Console.WriteLine($"[{context}] ✓ Reception complete - XBLDN bit set");
                    }
                    else
                    {
                        Console.WriteLine($"[{context}] ⏳ Waiting for reception - DCB still EmptyReceiverBlock");
                    }
                }

                if (byteCount > 0)
                {
                    Console.WriteLine($"[{context}] ✓ Received {byteCount} bytes in buffer");
                }
                else if ((keyValue & 0x0700) == 0x0300 || (keyValue & 0x0008) != 0)
                {
                    Console.WriteLine($"[{context}] ✗ WARNING: Reception marked complete but ByteCount is 0!");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[{context}] Failed to read RX DCB: {ex.Message}");
            }
        }

        #endregion DCB Diagnostic Helpers
    }
}
