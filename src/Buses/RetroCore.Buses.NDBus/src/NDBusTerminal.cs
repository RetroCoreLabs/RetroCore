//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel.Design;
using System.Diagnostics;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using static System.Net.Mime.MediaTypeNames;


/*
 * 
 Documentation for the floppy and 4 terminals module (3010)

 Each group consists of 4 terminalis with consecutive device numbers and ident codes.

 Thumbwheel sets "terminal group"

	0 = terminals 1-4 (dev. no. 300-330 IDENT 120-123)
	1 = terminals 5-8 (dev. no. 340-370 IDENT 44-47)
	2 = terminals 9-12 (dev. no. 1300-1330 IDENT 50-53)
	3 = terminals 13-16 (dev. no. 1340-1370 IDENT 54-57)
	4 = terminals 33-36 (dev. no. 640-670 IDENT 124-127)
	5 = terminals 37-40 (dev. no. 1100-1130 IDENT 130-133)
	6 = terminalis 41-44 (dev. no. 1140-1170 IDENT 134-137)
	7 = terminals 45-48 (dev. no. 1400-1430 IDENT 140-143)
	8 = terminals 49-52 (dev. no. 1500-1530 IDENT 144-147)
	9 = terminals 53-56 (dev. no. 1640-1670 IDENT 150-153)
	10 = terminals 57-60 (dev. no. 1700-1730 IDENT 154-157)
	11 = terminals 61-64 (dev. no. 1740-1770 IDENT 160-163)
	12 = async. modem 1-4 (dev. no. 200-230 IDENT 60-63)
	13 = async. modem 5-8 (dev. no. 240-270 IDENT 64-67) .
	14 = async. modem 9-12 (dev. no. 1200-1230 IDENT 70-73)
	15 = async. modem 13-16 (dev. no. 1240-1270 IDENT 74-77)


	An 8-terminal card consists of two groups. Group A and B. Each group consists of four terminals with consecutive device numbers and ident codes
	Example the 3111 card - http://norsk-data.com/hardware/nd-100/nd-324011.html
*/

namespace RetroCore.Buses.NDBus
{


    // 2.5.9.2 The Current loop interface
    /* 
	The Current Loop Interface aka Console
	The current loop interface located on the CPU board has device register address range 300 - 307.
	*/



    [Chip(0,
        Name = "ND terminal interface",
        Description = "Asynchronous serial line, input on level 12 and output on level 10",
        Manufacturer = "Norsk Data")]
    [ChipRegisterMap(typeof(NDBusTerminalRegister), RegisterWidthBytes = 2)]
    public class NDBusTerminal : NDBusDeviceBase, ICharacterDevice
    {

        public event TextOutput OnTextOutput;

        ConcurrentQueue<byte> inputQueue = new();

        byte _thumbwheel;

        /// <summary>
        /// Characters written by the CPU that the send FIFO still holds, the one on the line included.
        /// </summary>
        private int _txFifoCount;

        /// <summary>
        /// Ring buffer of the receive FIFO: characters that have arrived on the line and wait for the CPU.
        /// </summary>
        private byte[] _rxFifo = new byte[0];

        /// <summary>
        /// Index of the oldest character in <see cref="_rxFifo"/>.
        /// </summary>
        private int _rxFifoHead;

        /// <summary>
        /// Number of characters in <see cref="_rxFifo"/>.
        /// </summary>
        private int _rxFifoCount;

        /// <summary>
        /// Ticks since the last character finished arriving on the receive line.
        /// </summary>
        private int _rxLineTicks;

        /// <summary>
        /// Line speed in bits per second. See <see cref="BaudRate"/>.
        /// </summary>
        private int _baudRate = DefaultBaudRate;

        /// <summary>
        /// Line speed used when nothing else is set, in bits per second.
        /// </summary>
        public const int DefaultBaudRate = 9600;

        /// <summary>
        /// Machine ticks per second: the RTC's 20 ms period times 50. Character times are measured in these.
        /// </summary>
        private const long TicksPerSecond = NDBusRTC.TicksPer20Ms * 50L;

        /// <summary>
        /// Generated 256 byte array with 1 if the byte value has odd parity
        /// </summary>
        static public byte[] oddParity = new byte[]
        {
            0,1,1,0,1,0,0,1,1,0,0,1,0,1,1,0,
            1,0,0,1,0,1,1,0,0,1,1,0,1,0,0,1,
            1,0,0,1,0,1,1,0,0,1,1,0,1,0,0,1,
            0,1,1,0,1,0,0,1,1,0,0,1,0,1,1,0,
            1,0,0,1,0,1,1,0,0,1,1,0,1,0,0,1,
            0,1,1,0,1,0,0,1,1,0,0,1,0,1,1,0,
            0,1,1,0,1,0,0,1,1,0,0,1,0,1,1,0,
            1,0,0,1,0,1,1,0,0,1,1,0,1,0,0,1,
            1,0,0,1,0,1,1,0,0,1,1,0,1,0,0,1,
            0,1,1,0,1,0,0,1,1,0,0,1,0,1,1,0,
            0,1,1,0,1,0,0,1,1,0,0,1,0,1,1,0,
            1,0,0,1,0,1,1,0,0,1,1,0,1,0,0,1,
            0,1,1,0,1,0,0,1,1,0,0,1,0,1,1,0,
            1,0,0,1,0,1,1,0,0,1,1,0,1,0,0,1,
            1,0,0,1,0,1,1,0,0,1,1,0,1,0,0,1,
            0,1,1,0,1,0,0,1,1,0,0,1,0,1,1,0
        };



        /// <summary>
        /// IOX Registers (offset from base address)
        /// </summary>
        internal enum Register
        {
            /// <summary>
            ///  IOX 300:
            ///  Read input data (according to input control word setting). The last inputted character is transferred to the A register.
            ///  The data available signal is reset if the micro programmed operator communication {MOPC) is not active.
            /// </summary>
            Read_InputData,

            /// <summary>
            /// IOX 301: No operation.
            /// </summary>
            Write_NoOperation,

            /// <summary>
            /// IOX 302: Read input status.
            ///		Bit 0 = 1: Data available will give interrupt when it occurs.
            ///		Bit 1 = 0: Not used
            ///		Bit 2 = 1: Device is activated (?)
            ///		Bit 3 = 1: Data is available (ready for transfer). Is never given if MOPC is active on this terminal.
            ///		Bit 4 = 1: Inclusive or of error bits 5-7.
            ///		Bit 5 = 1: Framing error. (Framing error means taht the stop bit is missing)
            ///		Bit 6 = 1: Parity error. (Parity error means that a parity error has occurred while working in parity generation/checking mode.)
            ///		Bit 7 = 1: Overrun. (Overrun means that at least one character is overwritten while input is active.)
            ///		
            ///		Bit 11   : Carrier Missing. (Carrier missing gives the status of received line signal detector or carrier on the line.)
            ///				   0=Carrier, 1=No Carrier 
            ///		
            ///		Bits 1-2 and 8-15 are always zero.
            /// </summary>
            Read_InputStatus,

            /// <summary>
            /// IOX 303: Set input control.
            ///		Bit 0 = 1: Enable interrupt if data available (ready for transfer) occurs.
            ///		Bit 2 = 1: Device is activated
            ///		
            ///		Bit 11 and Bit 12:
            ///		Bit 11 = 1 And Bit 12 = 1 signifies 5 bits code.
            ///		Bit 11 = 0 and Bit 12 = 1 signifies 6 bits code.
            ///		Bit 11 = 1 and Bit 12 = 0 signifies 7 bits code.
            ///		Bit 11 = O and Bit 12 = 0 signifies 8 bits code.
            ///		Bit 13 = 1 signifies 1 stop bit.
            ///		Bit 13 = 0 signifies 2 (1.5 for 5 bits) stop bits.
            ///		Bit 14 = 1: A parity bit is added to the number of bits mentioned above.
            ///		Bit 14 = 0: No extra bit is added to the bits mentioned above.
            /// </summary>
            Write_InputControl,

            /// <summary>
            /// IOX 304: Returns 0 in the A register and has no other effect.
            /// </summary>
            Read_Return0,

            /// <summary>
            /// IOX 305: Write data (according to input control word setting).
            /// </summary>
            Write_Data,

            /// <summary>
            /// IOX 306: Read output status.
            ///		Bit  0 = 1: Ready for transfer will given interrupt when it occurs.
            ///		Bit  3 = 1: Ready for transfer.
            ///		Bits1-2 and 4-5 are always zero.
            /// </summary>
            Read_OutputStatus,

            /// <summary>
            /// IOX 307: Set output control.
            ///		Bit 0 = 1: Enable interrupt if ready for transfer occurs.
            /// </summary>
            Write_SetOutputControl
        }

        /// <summary>
        /// Receiver Status Register bits (IOX+2, Read)
        /// Read by CPU to check state of the receiver channel (keyboard/telnet → CPU).
        /// </summary>
        [Flags]
        internal enum ReceiverStatusBits : ushort
        {
            /// <summary>
            /// Bit 0: Interrupt enabled for data available
            /// </summary>
            InterruptEnabled = 1 << 0,

            // Bit 1: unused, always zero

            /// <summary>
            /// Bit 2: Device is activated
            /// </summary>
            Active = 1 << 2,

            /// <summary>
            /// Bit 3: Data is available (ready for transfer)
            /// </summary>
            ReadyForTransfer = 1 << 3,

            /// <summary>
            /// Bit 4: Inclusive OR of error bits 5-7 (computed on read)
            /// </summary>
            ErrorAny = 1 << 4,

            /// <summary>
            /// Bit 5: Framing error (stop bit missing)
            /// </summary>
            FramingError = 1 << 5,

            /// <summary>
            /// Bit 6: Parity error
            /// </summary>
            ParityError = 1 << 6,

            /// <summary>
            /// Bit 7: Overrun (character overwritten while input active)
            /// </summary>
            OverrunError = 1 << 7,

            // Bits 8-12: unused, always zero

            /// <summary>
            /// Bit 11: Carrier missing (0=Carrier present, 1=No Carrier)
            /// </summary>
            NoCarrier = 1 << 11,

            /// <summary>
            /// Mask for all error bits (5-7)
            /// </summary>
            ErrorMask = FramingError | ParityError | OverrunError,
        }

        /// <summary>
        /// Receiver Control Register bits (IOX+3, Write)
        /// Written by CPU to configure the receiver channel.
        /// Bits 0 (IE) and 2 (Active) set the corresponding ReceiverStatusBits on write.
        /// </summary>
        [Flags]
        internal enum ReceiverControlBits : ushort
        {
            /// <summary>
            /// Bit 0: Enable interrupt on data available
            /// </summary>
            InterruptEnable = 1 << 0,

            // Bit 1: unused

            /// <summary>
            /// Bit 2: Activate device
            /// </summary>
            Activate = 1 << 2,

            /// <summary>
            /// Bit 3: Test mode (loopback output to input)
            /// </summary>
            TestMode = 1 << 3,

            /// <summary>
            /// Bit 4: Device clear (action, triggers Reset)
            /// </summary>
            DeviceClear = 1 << 4,

            // Bits 5-10: unused

            /// <summary>
            /// Bit 11: Character length bit (low)
            /// </summary>
            CharLenBit11 = 1 << 11,

            /// <summary>
            /// Bit 12: Character length bit (high)
            /// </summary>
            CharLenBit12 = 1 << 12,

            /// <summary>
            /// Bit 13: Stop bits (1=one stop bit, 0=two stop bits)
            /// </summary>
            StopBits1 = 1 << 13,

            /// <summary>
            /// Bit 14: Parity generation/checking enabled
            /// </summary>
            ParityGeneration = 1 << 14,

            /// <summary>
            /// Mask for character length field (bits 11-12).
            /// Extract with: ((ushort)(control &amp; CharLenMask)) >> 11
            /// Values: 0b00=8bit, 0b01=7bit, 0b10=6bit, 0b11=5bit
            /// </summary>
            CharLenMask = CharLenBit11 | CharLenBit12,
        }

        /// <summary>
        /// Transmitter Status Register bits (IOX+6, Read)
        /// Read by CPU to check state of the transmitter channel (CPU → screen/telnet).
        /// </summary>
        [Flags]
        internal enum TransmitterStatusBits : ushort
        {
            /// <summary>
            /// Bit 0: Interrupt enabled for ready-for-transfer
            /// </summary>
            InterruptEnabled = 1 << 0,

            // Bits 1-2: unused, always zero

            /// <summary>
            /// Bit 3: Ready for transfer (can accept data)
            /// </summary>
            ReadyForTransfer = 1 << 3,

            // Bits 4-10: unused, always zero

            /// <summary>
            /// Bit 11: Carrier missing (0=Carrier present, 1=No Carrier).
            /// ND-06.016.01, output status register: "Bit 11: As for input channel." SINTRAN's output
            /// path reads THIS register (MP-P2-TERM-DRIV DWRITE, XC-P2-1 ITTOMR) to see a hang-up, so a
            /// program that only writes (NOTIS-BG drawing its screen) never learned the line was gone
            /// while the bit existed only in the input status (2026-12-07, D102 TERMINAL 8).
            /// </summary>
            NoCarrier = 1 << 11,

            // Bits 12-15: unused, always zero
        }

        /// <summary>
        /// Transmitter Control Register bits (IOX+7, Write)
        /// Written by CPU to configure the transmitter channel.
        /// Bit 0 (IE) sets the corresponding TransmitterStatusBits on write.
        /// </summary>
        [Flags]
        internal enum TransmitterControlBits : ushort
        {
            /// <summary>
            /// Bit 0: Enable interrupt on ready-for-transfer
            /// </summary>
            InterruptEnable = 1 << 0,
        }

        public class DeviceDefinition
        {
            public ushort AddressBase { get; }
            public ushort IdentCode { get; }
            public ushort LogicalDevice { get; }
            public string DeviceName { get; }

            public DeviceDefinition(string addressBase, string logicalDevice, string identCode, string deviceName)
            {
                AddressBase = (ushort)Numeric.ParseIntValue("o" + addressBase);
                IdentCode = (ushort)Numeric.ParseIntValue("o" + identCode);
                LogicalDevice = (ushort)Numeric.ParseIntValue("o" + logicalDevice);
                DeviceName = deviceName;
            }
        }

        // Define an array of DeviceDefinition objects.
        private static readonly DeviceDefinition[] DeviceDefinitions = new DeviceDefinition[]
        {
					//1 (starts at offset 0)
					new DeviceDefinition("300", "1", "1", "CONSOLE TERMINAL -  TERMINAL 1"),
                    new DeviceDefinition("310", "11", "5", "TERMINAL 2/ TET15"),
                    new DeviceDefinition("320", "42", "6", "TERMINAL 3/ TET14"),
                    new DeviceDefinition("330", "43", "7", "TERMINAL 4/ TET15"),
                    new DeviceDefinition("340", "44", "44", "TERMINAL 5/ TET12"),
                    new DeviceDefinition("350", "45", "45", "TERMINAL 6/ TET11"),
                    new DeviceDefinition("360", "46", "46", "TERMINAL 7/ TET10"),
                    new DeviceDefinition("370", "47", "47", "TERMINAL 8/ TET9"),

					// 9
					new DeviceDefinition("1300", "60", "50", "TERMINAL 9"),
                    new DeviceDefinition("1310", "61", "51", "TERMINAL 10"),
                    new DeviceDefinition("1320", "62", "52", "TERMINAL 11"),
                    new DeviceDefinition("1330", "63", "53", "TERMINAL 12"),
                    new DeviceDefinition("1340", "64", "54", "TERMINAL 13"),
                    new DeviceDefinition("1350", "65", "55", "TERMINAL 14"),
                    new DeviceDefinition("1360", "66", "56", "TERMINAL 15"),
                    new DeviceDefinition("1370", "67", "57", "TERMINAL 16"),

					// 17
					new DeviceDefinition("200", "7", "60", "TERMINAL 17"),
                    new DeviceDefinition("210", "17", "61", "TERMINAL 18"),
                    new DeviceDefinition("220", "52", "62", "TERMINAL 19"),
                    new DeviceDefinition("230", "53", "63", "TERMINAL 20"),
                    new DeviceDefinition("240", "54", "64", "TERMINAL 21"),
                    new DeviceDefinition("250", "55", "65", "TERMINAL 22"),
                    new DeviceDefinition("260", "56", "66", "TERMINAL 23"),
                    new DeviceDefinition("270", "57", "67", "TERMINAL 24"),

					//25
					new DeviceDefinition("1200", "70", "70", "TERMINAL 25"),
                    new DeviceDefinition("1210", "71", "71", "TERMINAL 26"),
                    new DeviceDefinition("1220", "72", "72", "TERMINAL 27"),
                    new DeviceDefinition("1230", "73", "73", "TERMINAL 28"),
                    new DeviceDefinition("1240", "74", "74", "TERMINAL 29/PHOTOS.1"),
                    new DeviceDefinition("1250", "75", "75", "TERMINAL 30/PHOTOS.2"),
                    new DeviceDefinition("1260", "76", "76", "TERMINAL 31/PHOTOS.3"),
                    new DeviceDefinition("1270", "77", "77", "TERMINAL 32/PHOTOS.4"),

					//33 
					new DeviceDefinition("640", "1040", "124", "TERMINAL 33"),
                    new DeviceDefinition("650", "1041", "125", "TERMINAL 34"),
                    new DeviceDefinition("660", "1042", "126", "TERMINAL 35"),
                    new DeviceDefinition("670", "1043", "127", "TERMINAL 36"),

					//37
					new DeviceDefinition("1100", "1044", "130", "TERMINAL 37"),
                    new DeviceDefinition("1110", "1045", "131", "TERMINAL 38"),
                    new DeviceDefinition("1120", "1046", "132", "TERMINAL 39"),
                    new DeviceDefinition("1130", "1047", "133", "TERMINAL 40"),
                    new DeviceDefinition("1140", "1050", "134", "TERMINAL 41"),
                    new DeviceDefinition("1150", "1051", "135", "TERMINAL 42"),
                    new DeviceDefinition("1160", "1052", "136", "TERMINAL 43"),
                    new DeviceDefinition("1170", "1053", "137", "TERMINAL 44"),

					//45
					new DeviceDefinition("1400", "1054", "140", "TERMINAL 45"),
                    new DeviceDefinition("1410", "1055", "141", "TERMINAL 46"),
                    new DeviceDefinition("1420", "1056", "142", "TERMINAL 47"),
                    new DeviceDefinition("1430", "1057", "143", "TERMINAL 48"),

					//49
					new DeviceDefinition("1500", "1060", "144", "TERMINAL 49"),
                    new DeviceDefinition("1510", "1061", "145", "TERMINAL 50"),
                    new DeviceDefinition("1520", "1062", "146", "TERMINAL 51"),
                    new DeviceDefinition("1530", "1063", "147", "TERMINAL 52"),
        };



        public NDBusTerminal(byte thumbwheel, byte maxunits = 1) : base("Terminal", maxunits)
        {

            DeviceDefinition ddf = null;

            if (thumbwheel < DeviceDefinitions.Length)
            {
                if (thumbwheel > 0) thumbwheel--; // Offset into defintions is 0. And ID=0 doesnt really exists, so it will be ID=1 = ID0
                ddf = DeviceDefinitions[thumbwheel];
            }
            else
            {
                throw new Exception($"Unexpected thumbwheel code {thumbwheel} in {MemoryName}");
            }

            _thumbwheel = thumbwheel;


            base.IdentCode = ddf.IdentCode;
            base.NDBusAddressBase = ddf.AddressBase;
            base.NDBusAddressLength = 8;
            base.InterruptLevel = 10; // 10 = output, 12 = input. Terminal uses both
            base.SetMemoryName($"{ddf.DeviceName} L:{Numeric.Num2Str(ddf.LogicalDevice, 2, true)} ({ddf.LogicalDevice})");

            //base.SetMemoryName($"Terminal {Numeric.Num2Str(thumbwheel + 1, trim: true)}");

            Reset();
        }

        /// <summary>
        /// Line speed of the terminal in bits per second (default 9600).
        /// </summary>
        /// <remarks>
        /// The time one character takes on the line, in both directions, is worked out from this and
        /// from the character format the program writes to the input control register (start bit,
        /// 5-8 data bits, parity, one or two stop bits). A real ND console at 9600 bit/s with
        /// 7 data bits and 2 stop bits takes about 1.04 ms per character.
        /// Set with <c>device add TERM n --baud=BPS</c>.
        /// </remarks>
        public int BaudRate
        {
            get => _baudRate;
            set => _baudRate = value > 0 ? value : DefaultBaudRate;
        }

        /// <summary>
        /// Size of the send FIFO in characters; 0 means no FIFO, as on the real card.
        /// </summary>
        /// <remarks>
        /// With a FIFO the card reports "ready for transfer" until the FIFO is full, so the program can
        /// write characters faster than the line takes them; the FIFO then empties at the line speed.
        /// The real card has no FIFO. Programs that time themselves by the console, like TPE
        /// SYNC-MODEM B00, behave differently with it on.
        /// Set with <c>device add TERM n --txfifo=N</c>.
        /// </remarks>
        public int TransmitFifoSize { get; set; }

        /// <summary>
        /// Size of the receive FIFO in characters; 0 means no FIFO, as on the real card.
        /// </summary>
        /// <remarks>
        /// Without a FIFO a new character reaches the receive buffer at most once per character time.
        /// With one, characters keep arriving at the line speed into the FIFO while the CPU is busy,
        /// and when the CPU reads one the next is ready at once.
        /// Set with <c>device add TERM n --rxfifo=N</c>.
        /// </remarks>
        public int ReceiveFifoSize
        {
            get => _rxFifo.Length;
            set
            {
                _rxFifo = new byte[value > 0 ? value : 0];
                _rxFifoHead = 0;
                _rxFifoCount = 0;
            }
        }

        /// <summary>
        /// Ticks one character takes on the line at <see cref="BaudRate"/> with the current character format.
        /// </summary>
        /// <remarks>
        /// Bits per character: 1 start bit, the data bits (input control bits 11-12), 1 parity bit when
        /// parity is on (bit 14), and 1 or 2 stop bits (bit 13).
        /// </remarks>
        public int CharacterTicks
        {
            get
            {
                int bits = 1 + characterLen
                    + ((receiverControl & ReceiverControlBits.ParityGeneration) != 0 ? 1 : 0)
                    + ((receiverControl & ReceiverControlBits.StopBits1) != 0 ? 1 : 2);
                long ticks = bits * TicksPerSecond / _baudRate;
                return ticks < 1 ? 1 : (ticks > ushort.MaxValue ? ushort.MaxValue : (int)ticks);
            }
        }

        /// <summary>
        /// Ticks the card waits per character, for output and for the next received character.
        /// </summary>
        /// <remarks>
        /// Full speed by default (Ronny, 2026-12-11): the fixed <c>IODELAY_TERMINAL</c> wait the card
        /// always had, so the console runs as fast as before. Build with the conditional symbol
        /// <c>ND_TERMINAL_LINE_TIMING</c> to make each character take its real time on the line,
        /// <see cref="CharacterTicks"/> (start, data, parity and stop bits at <see cref="BaudRate"/>,
        /// default 9600 bit/s). TPE SYNC-MODEM B00 depends on the real time
        /// (DOCS/TPE_SyncModem_B00_Delay_Race_2026-11-23.md).
        /// </remarks>
        public int LineTicks
        {
            get
            {
#if ND_TERMINAL_LINE_TIMING
                return CharacterTicks;
#else
                return IODELAY_TERMINAL;
#endif
            }
        }

        public void SetNoCarrier()
        {
            _carrierMissing = true;
            receiverStatus |= ReceiverStatusBits.NoCarrier;
            transmitterStatus |= TransmitterStatusBits.NoCarrier;   // output status bit 11 too (ND-06.016.01)
        }

        public void SetCarrier()
        {
            _carrierMissing = false;
            receiverStatus &= ~ReceiverStatusBits.NoCarrier;
            transmitterStatus &= ~TransmitterStatusBits.NoCarrier;
        }

        /// <summary>
        /// Property used by Emulator to know if this specific terminal is allocated to an incomming TELNET connection or not
        /// </summary>
        public bool DeviceAllocated { get; set; }

        #region ICharacterDevice Implementation

        int ICharacterDevice.DeviceId => IdentCode;

        string ICharacterDevice.DeviceName => MemoryName;

        bool ICharacterDevice.IsConnected => DeviceAllocated;

        void ICharacterDevice.ReceiveInput(string data) => KeysPressed(data);

        void ICharacterDevice.ReceiveKeyPress(int keycode, bool keyDown) => key_pressed(keycode, keyDown);

        void ICharacterDevice.SetCarrierState(bool carrier)
        {
            if (carrier)
                SetCarrier();
            else
                SetNoCarrier();
            DeviceAllocated = carrier;
        }

        public event CharacterOutputHandler OnCharacterOutput;

        #endregion

        /// <summary>
        /// Queue a string as it was pressed by the keybaoard
        /// </summary>
        /// <param name="keys"></param>
        public void KeysPressed(string keys)
        {
            if (string.IsNullOrEmpty(keys)) return;

            foreach (int key in keys)
            {
                QueueKeyCode(key);
            }
        }
        public void key_pressed(int keycode, bool keyDown)
        {
            if (!keyDown) return;

            //if ((inputControl & 1 << 3) == 0) return; // Device not enabled
            // NUL (0x00) is a legal keycode and must be queued: Ctrl+Space
            // sends it, and XMSG connect-to uses it as the exit character.
            QueueKeyCode(keycode);
        }

        private void QueueKeyCode(int keycode)
        {
            inputQueue.Enqueue((byte)keycode);
            _diagKeysQueuedTotal++;
            //inputReadyForTransfer = true;

            // base.GenerateInterrupt(12); // Input Interupt ( Level 12  = Input devices)
            //SetInterruptStatus(inputIterruptEnabled && inputReadyForTransfer, 12);
        }

        override public void Reset()
        {
            inputQueue.Clear();
            receiverStatus = ReceiverStatusBits.Active;
            receiverControl = 0;
            transmitterStatus = TransmitterStatusBits.ReadyForTransfer;
            characterLen = 7;
            _txFifoCount = 0;
            _rxFifoHead = 0;
            _rxFifoCount = 0;
            _rxLineTicks = 0;

            // A device clear cannot make a dead line look alive (bit 11 is the line signal).
            if (_carrierMissing)
            {
                receiverStatus |= ReceiverStatusBits.NoCarrier;
                transmitterStatus |= TransmitterStatusBits.NoCarrier;
            }
        }

        ReceiverStatusBits receiverStatus;
        ReceiverControlBits receiverControl;
        // The line signal (carrier) as it is now. Status bit 11 shows it in both status registers; it
        // is not a register bit a device clear can reset, so Reset() puts it back from here.
        bool _carrierMissing;
        TransmitterStatusBits transmitterStatus;
        int characterLen = 7;

        #region Diagnostics

        // Read-only views of the UART state, for the debugger/DAP only. Queued input is
        // only handed to the CPU when the receiver is NOT already holding a character AND
        // the transmitter is ready (see Clock()), so when typed characters vanish these
        // three values say which of the two gates is shut.

        /// <summary>Receiver status bits as the CPU would read them.</summary>
        public int DiagReceiverStatus => (int)receiverStatus;

        /// <summary>Receiver control bits (interrupt enable, parity, test mode).</summary>
        public int DiagReceiverControl => (int)receiverControl;

        /// <summary>Transmitter status bits as the CPU would read them.</summary>
        public int DiagTransmitterStatus => (int)transmitterStatus;

        /// <summary>Characters typed but not yet handed to the CPU.</summary>
        public int DiagInputQueueLength => inputQueue.Count;

        /// <summary>
        /// Every character EVER queued on this terminal, counted since reset and never
        /// decremented.
        /// </summary>
        /// <remarks>
        /// WHY A RUNNING TOTAL AND NOT JUST THE DEPTH. DiagInputQueueLength is instantaneous,
        /// and the queue drains one character per Clock() while the machine executes millions
        /// of cycles between two debugger round-trips. So a depth of 0 is what you see whether
        /// the input arrived and drained or never arrived at all - the two cases we most need
        /// to tell apart when typed characters "vanish".
        ///
        /// Measured 2026-08-27: 64 ESC bytes were pushed at the console and the depth still
        /// read 0, which looked like proof that nothing was queued and is proof of nothing.
        /// A total that only ever goes up cannot be fooled that way: if it moves, the character
        /// reached the terminal and the fault is downstream in SINTRAN; if it does not move,
        /// the delivery path dropped it before the terminal ever saw it.
        /// </remarks>
        public long DiagKeysQueuedTotal => _diagKeysQueuedTotal;

        /// <summary>Configured character length in bits (5-8).</summary>
        public int DiagCharacterLength => characterLen;

        #endregion Diagnostics


#if DEBUG_SEND_LINE
		string lineText = "";
#endif

        /// <summary>Backing counter for <see cref="DiagKeysQueuedTotal"/>. Diagnostics only.</summary>
        private long _diagKeysQueuedTotal;

        ushort uart_inputbuf = 0;
        /// <inheritdoc/>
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
                case Register.Read_InputData:
                    value = uart_inputbuf;
                    if (peek) break;
                    uart_inputbuf = 0;
                    receiverStatus &= ~ReceiverStatusBits.ReadyForTransfer;
                    SetInterruptBit(12, (receiverStatus & (ReceiverStatusBits.InterruptEnabled | ReceiverStatusBits.ReadyForTransfer))
                        == (ReceiverStatusBits.InterruptEnabled | ReceiverStatusBits.ReadyForTransfer));
                    break;

                case Register.Read_InputStatus:
                    value = (ushort)receiverStatus;
                    // Bit 4 is the composite OR of error bits 5-7, computed on read
                    if ((receiverStatus & ReceiverStatusBits.ErrorMask) != 0)
                        value |= (ushort)ReceiverStatusBits.ErrorAny;
                    break;

                case Register.Read_Return0:
                    value = 0;
                    break;

                case Register.Read_OutputStatus:
                    value = (ushort)transmitterStatus;
                    break;

                default:
                    if (!peek) Log($"Unexpected register in READ : {r}");
                    break;
            }

#if DEBUG_DETAIL
			if (!peek && _thumbwheel > 0)
				Log($"Read from {r} value {Numeric.Num2Str(value)}");
#endif
            return value;
        }
        override public void Write(int address, ushort value)
        {
            Register r = (Register)address;
#if DEBUG_DETAIL
			if (_thumbwheel > 0)
				Log($"{base.MemoryName}: Write to {r} value {Numeric.Num2Str(value)}");
#endif

            switch (r)
            {
                case Register.Write_NoOperation:
                    // Do nothing..
                    break;

                case Register.Write_InputControl:
                    receiverControl = (ReceiverControlBits)value;

                    // Set IE bit in status from control
                    if ((receiverControl & ReceiverControlBits.InterruptEnable) != 0)
                        receiverStatus |= ReceiverStatusBits.InterruptEnabled;
                    else
                        receiverStatus &= ~ReceiverStatusBits.InterruptEnabled;

                    // Set Active bit in status from control
                    if ((receiverControl & ReceiverControlBits.Activate) != 0)
                        receiverStatus |= ReceiverStatusBits.Active;
                    else
                        receiverStatus &= ~ReceiverStatusBits.Active;

                    SetInterruptBit(12, (receiverStatus & (ReceiverStatusBits.InterruptEnabled | ReceiverStatusBits.ReadyForTransfer))
                        == (ReceiverStatusBits.InterruptEnabled | ReceiverStatusBits.ReadyForTransfer));

                    if ((receiverControl & ReceiverControlBits.DeviceClear) != 0)
                        Reset();

                    // Compute derived character length from bits 11-12
                    characterLen = (((ushort)receiverControl >> 11) & 0b11) switch
                    {
                        0 => 8,
                        1 => 7,
                        2 => 6,
                        3 => 5,
                        _ => 7
                    };

                    // Clear errors on control write
                    receiverStatus &= ~ReceiverStatusBits.ErrorMask;
                    break;

                case Register.Write_Data:
                    // NUL (0x00) is a valid character to transmit (padding, binary output).
                    // It used to be dropped here with an early break, which also skipped the
                    // transmit-done interrupt cycle for that character.
                    //
                    // 2026-12-04: the mask used to be a fixed 0x7F, so bit 7 of a byte could never reach the
                    // terminal, even on an 8-bit line. ND-06.016.01 (IOX 305, "Write data register"): the
                    // number of bits specified by bits 11-12 of the input control register is written to
                    // the output data register, counting up from bit 0. So the mask follows the character
                    // length: 8 bits = 0xFF, 7 = 0x7F, 6 = 0x3F, 5 = 0x1F. At 7 bits it is the old 0x7F.
                    // NOTIS-BG needs an 8-bit line for graphics (see Installation/Software/ND-210793).
                    char c = (char)(value & ((1 << characterLen) - 1));

                    // Without a FIFO the card is busy until the character has gone out. With one it
                    // stays ready until the FIFO is full.
                    _txFifoCount++;
                    bool lineWasIdle = _txFifoCount == 1;
                    if (_txFifoCount >= (TransmitFifoSize > 0 ? TransmitFifoSize : 1))
                        transmitterStatus &= ~TransmitterStatusBits.ReadyForTransfer;
                    SetInterruptBit(10, (transmitterStatus & (TransmitterStatusBits.InterruptEnabled | TransmitterStatusBits.ReadyForTransfer))
                        == (TransmitterStatusBits.InterruptEnabled | TransmitterStatusBits.ReadyForTransfer));

#if DEBUG_SEND_LINE
					if ((c == 0x0d) || (c == 0x0a))
					{
						if (lineText.Length > 0)
						{
							Logger.Log($"[TERM {_thumbwheel + 1}] {lineText}", Logger.LogLevel.Device);
							lineText = "";
						}
					}
					else
					{
						lineText += c;
						if (lineText.Length > 1000) lineText = ""; // something wrong..
					}
#endif

                    if ((receiverControl & ReceiverControlBits.TestMode) != 0)
                    {
                        QueueKeyCode(c);
                    }
                    else
                    {
                        OnTextOutput?.Invoke(base.IdentCode, c);
                        OnCharacterOutput?.Invoke(base.IdentCode, c);
                    }

                    // The character takes one character time on the line (start, data, parity and
                    // stop bits at BaudRate). With a FIFO, characters already waiting go out one
                    // after the other: WriteEnd starts the next one.
                    if (lineWasIdle)
                        QueueIODelay((ushort)LineTicks, WriteEnd, IdentCode, InterruptLevel);
                    break;

                case Register.Write_SetOutputControl:
                    // Set IE bit in transmitter status from control
                    if (((TransmitterControlBits)value & TransmitterControlBits.InterruptEnable) != 0)
                        transmitterStatus |= TransmitterStatusBits.InterruptEnabled;
                    else
                        transmitterStatus &= ~TransmitterStatusBits.InterruptEnabled;

                    SetInterruptBit(10, (transmitterStatus & (TransmitterStatusBits.InterruptEnabled | TransmitterStatusBits.ReadyForTransfer))
                        == (TransmitterStatusBits.InterruptEnabled | TransmitterStatusBits.ReadyForTransfer));
                    break;

                default:
                    Log($"Unexpected register in WRITE : {r}");
                    break;
            }
        }

        /// <summary>
        /// Moves typed or received characters toward the CPU at the line speed.
        /// </summary>
        /// <remarks>
        /// Every character time (<see cref="CharacterTicks"/>) one character arrives from the host
        /// queue. Without a receive FIFO it goes straight into the one-character receive buffer, and
        /// only when that buffer is empty (the host queue holds the rest, like a sender that waits).
        /// With a FIFO it goes into the FIFO, and the buffer is refilled from the FIFO as soon as the
        /// CPU has read the previous character.
        /// A character is only handed over while the transmitter is ready, as before.
        /// </remarks>
        public override void Clock()
        {
            _rxLineTicks++;
            bool transmitterReady = (transmitterStatus & TransmitterStatusBits.ReadyForTransfer) != 0;
            bool bufferEmpty = (receiverStatus & ReceiverStatusBits.ReadyForTransfer) == 0;

            if (_rxLineTicks >= LineTicks)
            {
                if (_rxFifo.Length == 0)
                {
                    if (bufferEmpty && transmitterReady && inputQueue.TryDequeue(out byte direct))
                    {
                        DeliverToReceiver(direct);
                        bufferEmpty = false;
                    }
                }
                else if (_rxFifoCount < _rxFifo.Length && inputQueue.TryDequeue(out byte arrived))
                {
                    _rxFifo[(_rxFifoHead + _rxFifoCount) % _rxFifo.Length] = arrived;
                    _rxFifoCount++;
                }
                _rxLineTicks = 0;
            }

            if (_rxFifoCount > 0 && bufferEmpty && transmitterReady)
            {
                byte next = _rxFifo[_rxFifoHead];
                _rxFifoHead = (_rxFifoHead + 1) % _rxFifo.Length;
                _rxFifoCount--;
                DeliverToReceiver(next);
            }

            base.Clock();
        }

        /// <summary>
        /// Puts one character into the receive buffer with the parity the program asked for, and raises level 12.
        /// </summary>
        /// <param name="received">
        /// The character as it came from the host.
        /// </param>
        private void DeliverToReceiver(byte received)
        {
            ushort value = received;
            switch (characterLen)
            {
                case 8:
                    // 2026-12-04: this branch used to add an even-parity bit as bit 7 whether or not the
                    // control register asked for parity. On an 8-bit line bit 7 is data, so every byte
                    // with an odd number of one-bits arrived with bit 7 set, and SINTRAN rejects such a
                    // character when the line is in 8-bit mode (measured on the K-102 machine: the letters
                    // C E T F I L, space and comma were dropped; VSX System Documentation ND-820023-1,
                    // section 12.5). ND-06.016.01 (read data register): the data bits read are the number
                    // given by control bits 11-12, right justified; a parity bit is an extra bit that is
                    // checked, not delivered. So at 8 bits the byte is delivered unchanged.
                    value &= 0xFF;
                    break;
                case 7:
                    value &= 0x7F;
                    if ((receiverControl & ReceiverControlBits.ParityGeneration) != 0)
                    {
                        if (oddParity[value] == 1)
                        {
                            value |= (ushort)(1 << 7);
                        }
                    }
                    break;
                case 6:
                    value &= 0x3F;
                    break;
                case 5:
                    value &= 0x1F;
                    break;
            }

            uart_inputbuf = value;
            receiverStatus |= ReceiverStatusBits.ReadyForTransfer;
            SetInterruptBit(12, (receiverStatus & (ReceiverStatusBits.InterruptEnabled | ReceiverStatusBits.ReadyForTransfer))
                == (ReceiverStatusBits.InterruptEnabled | ReceiverStatusBits.ReadyForTransfer));
        }


        internal bool WriteEnd(int term)
        {
            // One character has left the line. A device clear in between already emptied the FIFO.
            if (_txFifoCount > 0)
                _txFifoCount--;
            if (_txFifoCount > 0)
                QueueIODelay((ushort)LineTicks, WriteEnd, IdentCode, InterruptLevel);

            transmitterStatus |= TransmitterStatusBits.ReadyForTransfer;

            // Transmitter Interrupt (Level 10 = Output devices)
            SetInterruptBit(10, (transmitterStatus & (TransmitterStatusBits.InterruptEnabled | TransmitterStatusBits.ReadyForTransfer))
                == (TransmitterStatusBits.InterruptEnabled | TransmitterStatusBits.ReadyForTransfer));

            // A new character does not arrive in the same tick as the output finished.
            _rxLineTicks = 0;
            return false;
        }

        internal override ushort IDENT(ushort level)
        {
            if (level == 12) // Receiver
            {
                receiverStatus &= ~ReceiverStatusBits.InterruptEnabled;
            }
            else if (level == 10) // Transmitter
            {
                transmitterStatus &= ~TransmitterStatusBits.InterruptEnabled;
            }

            return base.IDENT(level);
        }
    }
}
