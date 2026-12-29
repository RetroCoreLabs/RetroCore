//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Buses.NDBus;
using RetroCore.Buses.NDBus.HDLC;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using Microsoft.Extensions.Logging;
using NUnit.Framework;



namespace RetroCore.Machines.ND100.Tests.NDBusDevices
{
    public class TestNDHDLC
    {
        NDBusHDLC hdlc_controller1;
        NDBusHDLC hdlc_controller2;
        InterruptInfo ii = new InterruptInfo();

        byte[] ram1;
        byte[] ram2;

        bool irq1 = false; // irq flag for controller 1
        bool irq2 = false; // irq flag for controller 2
        ushort identCode1 = 0; // ident code for controller 1
        ushort identCode2 = 0; // ident code for controller 2

        string hdlcMsg1 = ""; // HDLC message for controller 1
        string hdlcMsg2 = ""; // HDLC message for controller 2

        string[] registerMap = {
            "ReadRxDR",
            "WritePCR",
            "ReadReceiverStatusRegister",
            "WriteSAR",
            "WRITE_CharacterLength",
            "WriteTransmitterDataRegister",
            "ReadTransmitterStatusRegister",
            "WriteTransmitterControlRegister",
            "ReadReceiverTransferStatus",
            "WriteReceiverTransferControl",
            "ReadTransmitterStatus",
            "WriteTransmitterTransferControlRegister",
            "ReadDMAAddress",
            "WriteDMAAddress",
            "ReadDMACommand",
            "WriteDMACommand"
        };


        [SetUp]
        public void Setup()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;

            ram1 = new byte[1024 * 1024 * 4]; // 4 megabyte
            ram2 = new byte[1024 * 1024 * 4]; // 4 megabyte


            irq1 = false; // irq flag for controller 1
            irq2 = false; // irq flag for controller 2
            identCode1 = 0; // ident code for controller 1
            identCode2 = 0; // ident code for controller 2
            hdlcMsg1 = ""; // HDLC message for controller 1
            hdlcMsg2 = ""; // HDLC message for controller 2


            hdlc_controller1 = new NDBusHDLC(1, "SERVER;;9966"); // "SERVER;;9966"
            //hdlc_controller1.OnExternalInterrupt += Hdlc_controller1_OnExternalInterrupt; <== Is changed, now via IO TICKS
            hdlc_controller1.OnIOFailedEvent += Hdlc_controller1_OnIOFailedEvent;
            hdlc_controller1.OnReadWordByVirtualAddress += Hdlc_controller1_OnReadWordByVirtualAddress;
            hdlc_controller1.OnWriteWordByVirtualAddress += Hdlc_controller1_OnWriteWordByVirtualAddress;
            // Every byte the card hands to its modem, collected into hdlcMsg1 for the asserts.
            hdlc_controller1.OnModemDataTransmitted += Hdlc_controller1_OnModemDataTransmitted;
            hdlc_controller1.SetTH1(TH1Wheel.TW0_307200);
            hdlc_controller1.Reset();

            /*
                        hdlc_controller2 = new NDBusHDLC(2, "CLIENT;localhost;9955"); // "CLIENT;localhost;9955"            
                        hdlc_controller2.OnExternalInterrupt += Hdlc_controller2_OnExternalInterrupt;
                        hdlc_controller2.OnIOFailedEvent += Hdlc_controller2_OnIOFailedEvent;
                        hdlc_controller2.OnReadWordByVirtualAddress += Hdlc_controller2_OnReadWordByVirtualAddress;
                        hdlc_controller2.OnWriteWordByVirtualAddress += Hdlc_controller2_OnWriteWordByVirtualAddress;
            */

            Logger.SetLogLevel(Logger.LogLevel.Device);
            Logger.SetDestination(Logger.LogDestination.Console);

        }


        /// <summary>
        /// Collect each byte controller 1 hands to its modem, as two hex digits.
        /// </summary>
        private void Hdlc_controller1_OnModemDataTransmitted(byte[] data, int length)
        {
            for (int i = 0; i < length; i++)
            {
                hdlcMsg1 += $"{data[i]:X2}";
            }
        }

        #region Events for Controller 1
        private void Hdlc_controller1_OnWriteWordByVirtualAddress(uint address, ushort data)
        {
            if (address < ram1.Length)
                ram1[address] = (byte)(data & 0xFF);
            else
                Console.WriteLine($"[1] Write to RAM address 0x{address:X8} failed, address out of range");
        }

        private void Hdlc_controller1_OnReadWordByVirtualAddress(uint address, out int data)
        {
            data = 0;

            if (address < ram1.Length)
                data = ram1[address];
            else
                Console.WriteLine($"[1] Read from RAM  address 0x{address:X8} failed, address out of range");
        }

        private void Hdlc_controller1_OnIOFailedEvent(string source, uint address)
        {
            Console.WriteLine($"[1] {source} failed to read/write RAM  at address 0x{address:X8}");
        }

        private void Hdlc_controller1_OnExternalInterrupt(NDBusDeviceBase sender, byte level, bool set)
        {
            Console.WriteLine($"[1] {sender.MemoryName} interrupt level {level}  set={set}");
            if (set)
            {
                identCode1 = sender.DbgIdent(level);
                Console.WriteLine($"[1] Ident code: 0x{identCode1:X4}");
            }
            irq1 = set;
        }

        #endregion Events for Controller 1

        #region Events for Controller 2
        private void Hdlc_controller2_OnWriteWordByVirtualAddress(uint address, ushort data)
        {
            if (address < ram2.Length)
                ram2[address] = (byte)(data & 0xFF);
            else
                Console.WriteLine($"[2] Write to RAM address 0x{address:X8} failed, address out of range");
        }

        private void Hdlc_controller2_OnReadWordByVirtualAddress(uint address, out int data)
        {
            data = 0;

            if (address < ram2.Length)
                data = ram2[address];
            else
                Console.WriteLine($"[2] Read from RAM address 0x{address:X8} failed, address out of range");
        }

        private void Hdlc_controller2_OnIOFailedEvent(string source, uint address)
        {
            Console.WriteLine($"[2] {source} failed to read/write RAM at address 0x{address:X8}");
        }

        private void Hdlc_controller2_OnExternalInterrupt(NDBusDeviceBase sender, byte level, bool set)
        {
            Console.WriteLine($"[2] {sender.MemoryName} interrupt level {level}  set={set}");
            identCode2 = sender.DbgIdent(level);
            if (set)
            {
                identCode1 = sender.DbgIdent(level);
                Console.WriteLine("[2] Ident code: " + identCode2);
            }

            irq2 = set;

        }

        #endregion Events for Controller 2

        [TearDown]
        public void TearDown()
        {
            //hdlc_controller1.Reset();
            //hdlc_controller2.Reset();
        }


        void ClockHDLC(int ticks = 100)
        {
            for (int i = 0; i < ticks; i++)
            {
                hdlc_controller1.Clock();
                ii.interruptBits |= hdlc_controller1.InterruptBits;
                if (ii.interruptBits != 0)
                {
                    identCode1 = hdlc_controller1.DbgIdent(hdlc_controller1.InterruptLevel);
                    Console.WriteLine($"[1] Ident code: 0x{identCode1:X4}");

                    irq1 = true;
                }
                else
                {
                    irq1 = false;
                }

                /*
                ii.interruptBits = 0;
                hdlc_controller2.Clock(ii);
                {
                if (ii.interruptBits !=0)
                {
                    identCode1 = hdlc_controller2.DbgIdent(hdlc_controller2.InterruptLevel);
                    Console.WriteLine($"[2] Ident code: 0x{identCode1:X4}");

                    irq2 = true;
                }
                else
                {
                    irq2 = false;
                }
                }
                */
            }
        }



        // Programmed I/O (single characters through IOX+5) is not emulated: the card has no COM5025 chip model any
        // more, only its signal block (Emulated.HW/ND/CPU/NDBUS/HDLC/HdlcSignals.cs). An IOX+5 write drops transmit
        // buffer empty (TBMT, transmit status bit 0) and nothing raises it again until a reset; no byte reaches the
        // line; IOX+0 reads 0. SINTRAN never uses programmed I/O (DOCS/ND_HDLC_COM5025_REMOVAL_PLAN_2026-12-20.md
        // section 2). These three tests run the programmed-I/O sequences the card used to carry out and check that
        // rule, so a change that brings character output back, or loses TBMT, fails here.

        [Test]
        public void HDLCTestProgram()
        {
            // The IOX sequence of the ND HDLC test program (programmed I/O, maintenance mode).

            ushort readResult = 0;

            // The test program expects Ready For Sending (bit 6, 0x40) in the transmitter status.
            // ND-12.018.01 page A-19: RFS comes straight from connector pin 106 (CCITT 106, DB-25
            // pin 5) through a latch; maintenance mode does NOT loop it back on the board (MAINT only
            // switches the card's own RQTS output). So RFS is 1 only when something on the line
            // raises it - on a real machine, the modem or loopback plug the test program was run
            // with. Give the emulated card that line: a TCP peer on the modem's port, which raises
            // CTS (= RFS) when it connects.
            using var linePeer = new System.Net.Sockets.TcpClient();
            linePeer.Connect("127.0.0.1", 9966);
            var lineWait = System.Diagnostics.Stopwatch.StartNew();
            while (!hdlc_controller1.Modem.ClearToSend)
            {
                Assert.That(lineWait.ElapsedMilliseconds, Is.LessThan(3000), "line never came up (no CTS)");
                Thread.Sleep(5);
            }

            // Read and clear registers: all 0
            Assert.That(Read(0), Is.EqualTo(0), "IOX+0");
            Assert.That(Read(0), Is.EqualTo(0), "IOX+0 again");
            Assert.That(Read(2), Is.EqualTo(0), "IOX+2");
            Assert.That(Read(2), Is.EqualTo(0), "IOX+2 again");
            Assert.That(Read(4), Is.EqualTo(0), "IOX+4");
            Assert.That(Read(6), Is.EqualTo(0), "IOX+6");
            Assert.That(Read(6), Is.EqualTo(0), "IOX+6 again");

            // Configure the card
            Write(9, 0);       // receiver transfer control: all off
            Write(9, 0x64);    // receive enable | device clear / maintenance | DTR
            Write(0xb, 0x44);  // transmitter enable | request to send
            Write(3, 0x16);    // sync/address
            Write(1, 0x40);    // mode: protocol select 1
            Write(7, 0x01);    // transmitter control: start of message
            Write(0x0b, 0x44); // transmitter enable | request to send
            ClockHDLC(100);

            // TBMT is up from the reset, the transmitter is active, the line is ready.
            readResult = Read(0xa);
            Assert.That(readResult, Is.EqualTo(0x45), "IOX+12 after set-up: TBMT | transmitter active | ready for sending");
            Assert.That(Read(6), Is.EqualTo(0x01), "IOX+6 reads back the start of message written to IOX+7");

            // First byte: TBMT drops and stays down, so the buffer-empty interrupt never comes.
            Write(5, 0x16);
            Write(7, 0);
            hdlc_controller1.InterruptBits = 0;
            Write(0xb, 0x45);  // transmit buffer empty IE | transmitter enable | request to send
            ClockHDLC(1000);
            Assert.That(hdlc_controller1.InterruptBits & (1 << 12), Is.EqualTo(0),
                "no level 12: was a level-12 interrupt (ident 150) when the chip model sent the byte and raised TBMT again");
            Assert.That(Read(0xa), Is.EqualTo(0x44), "IOX+12: was 0x45 (TBMT raised again by the chip model)");

            Write(9, 0x65);    // data available IE | receive enable | maintenance | DTR

            // Three more bytes, as the test program sends them: TBMT never rises.
            byte[] bytes = { 0x16, 0x16, 0x41 };
            for (int b = 0; b < bytes.Length; b++)
            {
                Write(5, bytes[b]);
                Write(0xb, 0x44);
                ClockHDLC(10_000);
                Assert.That(Read(0xa), Is.EqualTo(0x44), $"IOX+12 after byte {b + 2}: was 0x45 once the chip model had sent it");
            }

            // End of message
            Write(7, 0x02);
            ClockHDLC(10_000);

            // Nothing went out and nothing was looped back.
            Assert.That(hdlcMsg1, Is.EqualTo(""), "line output: was 1616161641 65B5 16 (the chip model's character output)");
            Assert.That(Read(0), Is.EqualTo(0), "IOX+0: nothing looped back in maintenance mode");
            Assert.That(Read(2), Is.EqualTo(0), "IOX+2: no receive status");
            Assert.That(Read(6), Is.EqualTo(0x02), "IOX+6 reads back the end of message written to IOX+7");
        }


        [Test]
        public void SendHDLCMessage1()
        {
            // Bit-oriented (HDLC) frame by programmed I/O: start of message, three bytes, end of message.
            InitializeCard(secondary_address: 0xff, ccp: false);

            Write(7, 0x01);    // start of message
            Write(0x0b, 0x44); // transmitter enable | request to send
            ClockHDLC(1000);
            Assert.That(Read(0xa) & 0x01, Is.EqualTo(1), "TBMT is up from the reset before the first byte");
            Write(7, 0);

            SendByte(0x0a);
            SendByte(0x0b);
            SendByte(0x0c);

            Write(7, 0x02);    // end of message
            ClockHDLC(10_000);
            Write(7, 0x00);
            ClockHDLC(10_000);

            Assert.That(hdlcMsg1, Is.EqualTo(""),
                "line output: was one or more 7E flags then 0A0B0C 729B 7E (the chip model's bit-oriented output)");
        }


        [Test]
        public void SendBisyncMessage1()
        {
            // Character-oriented (bisync) message by programmed I/O.
            InitializeCard(secondary_address: 0x16, ccp: true);

            Write(7, 0x01);    // start of message
            Write(0x0b, 0x44); // transmitter enable | request to send
            ClockHDLC(1000);
            Assert.That(Read(0xa) & 0x01, Is.EqualTo(1), "TBMT is up from the reset before the first byte");
            Write(7, 0);

            byte[] message = { 0x16, 0x02, 0x0a, 0x0b, 0x0c, 0x03 };
            for (int i = 0; i < message.Length; i++)
            {
                SendByte(message[i]);
            }

            Write(7, 0x02);    // end of message
            ClockHDLC(10_000);

            Assert.That(hdlcMsg1, Is.EqualTo(""),
                "line output: was 1616020A0B0C03 7ED5 16 (the chip model's character-oriented output)");
        }



        #region Helper functions

        /// <summary>
        /// The register set-up the programmed-I/O tests start from: reads that clear, then receive enable with DTR,
        /// transmitter enable with request to send, and the protocol (bit-oriented or character-oriented).
        /// </summary>
        private void InitializeCard(byte secondary_address, bool ccp, byte controller = 1)
        {
            Assert.That(Read(0, controller), Is.EqualTo(0), "IOX+0");
            Assert.That(Read(2, controller), Is.EqualTo(0), "IOX+2");
            Assert.That(Read(4, controller), Is.EqualTo(0), "IOX+4");
            Assert.That(Read(6, controller), Is.EqualTo(0), "IOX+6");

            Write(9, 0, controller);       // receiver transfer control: all off
            Write(9, 0x64, controller);    // receive enable | device clear / maintenance | DTR
            Write(0xb, 0x44, controller);  // transmitter enable | request to send

            if (ccp)
            {
                Write(3, secondary_address, controller); // sync character
                Write(1, 0x40, controller);              // mode: protocol select 1 (character-oriented)
            }
            else
            {
                Write(1, 0x00, controller);              // mode: bit-oriented
            }
        }

        /// <summary>
        /// One byte by programmed I/O: IOX+5, transmitter on again, then a long wait. TBMT must stay down
        /// (was: the chip model sent the byte and raised TBMT again within the wait).
        /// </summary>
        private void SendByte(byte value, byte controller = 1)
        {
            Write(5, value, controller);
            Write(0xb, 0x44, controller);
            ClockHDLC(10_000);
            Assert.That(Read(0xa, controller) & 0x01, Is.EqualTo(0), $"TBMT after IOX+5 = 0x{value:X2}: stays 0");
        }

        public ushort Read(int address, byte controller = 1)
        {
            int ticks = 10; // number of ticks betwen each command
            string registerName = GetRegisterName(address);
            if (registerName != null)
            {
                ushort readResult = 0;

                if (controller == 2)
                    readResult = hdlc_controller2.Read(address);
                else
                    readResult = hdlc_controller1.Read(address);

                Console.WriteLine($"[controller {controller}] Reading {registerName} at address {address:X} Read result: 0x{readResult:X4}");

                ClockHDLC(ticks);
                return readResult;
            }
            else
            {
                Console.WriteLine("Invalid address");
                return 0;
            }
        }


        public void Write(int address, ushort value, byte controller = 1)
        {
            int ticks = 10; // number of ticks betwen each command
            string registerName = GetRegisterName(address);
            if (registerName != null)
            {

                Console.WriteLine($"[controller {controller}] Writing {registerName} at address {address:X} Value: 0x{value:X4}");

                if (controller == 2)
                    hdlc_controller2.Write(address, value);
                else
                    hdlc_controller1.Write(address, value);



                ClockHDLC(ticks);
            }
            else
            {
                Console.WriteLine("Invalid address");
                return;
            }
        }

        // Function to get the register name based on the address
        private string GetRegisterName(int address)
        {
            return registerMap[address];
        }




        /// <summary>
        /// Helper method to write a 16-bit word to memory (simulating DMA writes)
        /// </summary>
        private void WriteMemoryWord(uint address, ushort data)
        {
            if (address < ram1.Length - 1)
            {
                // ND-100 is big-endian: high byte at lower address
                ram1[address] = (byte)((data >> 8) & 0xFF);     // High byte
                ram1[address + 1] = (byte)(data & 0xFF);        // Low byte
            }
        }

        /// <summary>
        /// Helper method to read a 16-bit word from memory
        /// </summary>
        private ushort ReadMemoryWord(uint address)
        {
            if (address < ram1.Length - 1)
            {
                // ND-100 is big-endian: high byte at lower address
                return (ushort)((ram1[address] << 8) | ram1[address + 1]);
            }
            return 0;
        }
        #endregion Helper functions

        [Test]
        public void TestHDLCFrameProcessing_FailingFrame()
        {
            // Frame bytes from the trace: 0x7E 0x09 0x01 0x00 0x64 0x43 0x7A 0x7E
            byte[] tcp_data = { 0x7E, 0x09, 0x01, 0x00, 0x64, 0x43, 0x7A, 0x7E };

            Console.WriteLine("Testing failing frame: " + string.Join(" ", tcp_data.Select(b => $"0x{b:X2}")));

            var hdlcFrame = new RetroCore.Buses.NDBus.Network.HDLCFrame();

            // Loop over the array and call AddByte(tcp_data[i]) - exactly as requested
            for (int i = 0; i < tcp_data.Length; i++)
            {
                Console.WriteLine($"Processing byte {i}: 0x{tcp_data[i]:X2}");

                hdlcFrame.AddByte(tcp_data[i]);

                Console.WriteLine($"  State: {hdlcFrame.ReceiveState}");
                Console.WriteLine($"  FCSValid: {hdlcFrame.FCSValid}");

                if (hdlcFrame.ReceiveState == RetroCore.Buses.NDBus.Network.HDLCFrame.HDLCReceiveState.HDLC_STATE_FRAME_COMPLETE)
                {
                    Console.WriteLine($"*** FRAME COMPLETE at byte {i} ***");

                    /*
                    var frame = hdlcFrame.GetFrameBytesNoFCS();
                    if (frame != null)
                    {
                        Console.WriteLine($"Frame data (no FCS): {string.Join(" ", frame.Select(b => $"0x{b:X2}"))}");
                        Console.WriteLine($"Frame size: {frame.Length}");
                    }
                    */
                    if (hdlcFrame.FCSValid)
                    {
                        Console.WriteLine("*** FCS VALID - FRAME WOULD BE PROCESSED ***");
                    }
                    else
                    {
                        Console.WriteLine("*** FCS INVALID - FRAME WILL BE DISCARDED ***");
                        Console.WriteLine("*** This explains why Machine 102 silently drops the frame ***");
                    }
                    break;
                }
            }

            Console.WriteLine("\nFinal state:");
            Console.WriteLine($"ReceiveState: {hdlcFrame.ReceiveState}");
            Console.WriteLine($"FCSValid: {hdlcFrame.FCSValid}");
        }


    }
}
