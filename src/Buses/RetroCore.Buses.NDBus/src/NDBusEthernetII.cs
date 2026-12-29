//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


//#define DEBUG_DATATRANSFER
#define DEBUG_DETAIL_PLUS_DESCRIPTION
#define DEBUG_DETAIL
#define DEBUG_HIGH_LEVEL


/*

                             FIRST   LAST  IDENT  INT.LEVEL   SINTRAN-III
HARDWARE DEVICE NAME         DEVNO  DEVNO  -CODE 10 11 12 13  LOG. DEVNO
ETHERNET CONTR.          1  140360 140363 140034        X =12
ETHERNET CONTR.          2  140364 140367 140035        X
ETHERNET CONTR.          3  140370 140374 140036        X
ETHERNET CONTR.          4  140374 140377 140037        X

HW Designer: Arve Måøy
Software: Ronald Gordon Jones
*/


// ND-100 ETHERNET II CONTROLLER PCB 3094
// http://norsk-data.com/hardware/nd-100/nd-324534.html

// Schematic Circuit Diagrams Ethernet II
// http://norsk-data.com/library/libhw/ND-324534-G1-EN.pdf

// Wikipedia
// https://en.wikipedia.org/wiki/AMD_Lance_Am7990
// Documentation: https://web.archive.org/web/20210920072804/https://www.amd.com/system/files/TechDocs/17881.pdf


// Reference implementation (C# ethernet card driver)
// https://github.com/livingcomputermuseum/Darkstar/blob/master/D/Ethernet/HostEthernet.cs
// https://github.com/chmorgan/sharppcap
// https://github.com/86Box/86Box/blob/master/src/network/net_pcnet.c

// SIMH
// VAX_XS.c https://github.com/simh/simh/blob/master/VAX/vax_xs.c


// QEMU
// https://www.qemu.org/docs/master/system/target-sparc.html
// https://gitlab.com/qemu-project/qemu/-/tree/master
// https://gitlab.com/qemu-project/qemu/-/blob/master/hw/net/lance.c
// * http://www.ibiblio.org/pub/historic-linux/early-ports/Sparc/NCR/NCR89C100.txt
// * http://www.ibiblio.org/pub/historic-linux/early-ports/Sparc/NCR/NCR92C990.txt

// GXEmul (supports Am7990)
// https://gavare.se/gxemul/



/*
  
    The design of the controller is different from most other ND-100 controllers.
	In addition to the IOX addresses, it has a memory area that overlaps with "normal" memory in the ND-100.

    This is used for communication between the controller and the ND-100 with writing to specific areas in this memory.
    But it is also used for the ND-100 to load 68000 machinecode to be executed by the 68K CPU on the controller.
    There is NO EPROM on the controller, so all software is uploaded to the controller from the ND machine before it is triggered.

    This makes emulation of the controller very hard, probably you need to add an emulator of the 68K CPU and the IO and LANCE controller
 
	+------------+----------+-----------------+---------------+
    | Thumbwheel | Bank     | PIOC Address    | Physical page |
	| 7J     9J  | number   | space (KBytes)  | (hex)         |
    +----+-------+----------+-----------------+---------------+
    | 0  | 0-3   |  0       |    0 - 512      |   00 - FF     |  <= Bank 0 not valid!!
    | 0  | 4-7   |  4       |  512 - 1024     |  100 - 1FF    |
    | 0  | 8-11  |  8       | 1024 - 1536     |  200 - 2FF    |
    | 0  | 12-15 |  12      | 1536 - 2048     |  300 - 3FF    |
    | 1  | 0     |  16      | 2048 - 2560     |  400 - 4FF    |
    | .  | .     |  .       |      ..         |     ...       |
    | .  | .     |  .       |      ..         |     ...       |
    +----+-------+----------+-----------------+---------------+

	Ronny: It seems that the memory addressing to the RAM in the Ethernet II card is ONLY 8 bit wide.
		   That means we will actually see 512K addresses used to adress the total of 512KB RAM, but only the lower 8 bits will be transfered



The local memory consists of:
 * 512 Kbyte DRAM (dynamic RAM)
 * 1 Kbit SRAM ( static RAM)
 * 128 Kbyte EPROM (future option)
   

ADRESS DECODING
===============

             In RAM mode:                          In EPROM mode:
                                              
             +------------+                       +------------+     
	FF_FFFF  |            |                       |            |        
             | RAM IMAGE  |                       | RAM IMAGE  |     This area is always used by the ND-100. The LANCE and 68000 do have access.
	F8_0000  |            |                       |            |        
             +------------+                       +------------+     
    F7_FFFF  |            |                       |            |     
             | protect    |                       | protect    |     
    F0_0000  | table      |                       | table      |     
             +------------+                       +------------+     
    EF_01FF  |            |                       |            |     
             |  I/O SPACE |                       |  I/O SPACE |     
    EF_0000  |            |                       |            |     
             +------------+                       +------------+     
	EE_FFFF  |            |                       |            |        
             |  SPARE     |                       |  SPARE     |     
             |            |                       |            |     
             +------------+		                  +------------+		   
	81_FFFF  |            |                       |            |        
             |  EPROM     |                       |  DRAM      |     
    80_0000  |            |                       |            |     
             +------------+		                  +------------+		   
	7F_FFFF  |            |                       |            |        
             |  SPARE     |                       |  SPARE     |     
    80_0000  |            |                       |            |     
             +------------+		                  +------------+		   
    7F_FFFF  |            |                       |            |     
             |  DRAM      |                       |  DRAM      |      The DRAM includes a byte parity DRAM of 256K by 18 bits.
    20_0000  |            |                       |            |     
             +------------+		                  +------------+		   
    1F_FFFF  |            |                       |            |     
             |  DRAM      |                       |  EPROM     |     
    00_0000  |            |                       |            |     
             +------------+		                  +------------+		   
                                              

NB: EPROM was never an option.


Addresses of other devices in the I/O address space
  * The I/O addresses within this region are decoded twice i.e. EF00XX = EF01XX, so that PIOC and Ethernet I software can be used.
   
+--------------------+-----------+-----+
| Address range      |Used by/as | R/W |
+--------------------+-----------+-----+
|EF_00CO - EF_00FF   | MFP       | R/W |   
|EF_00B8 - EF_00BF   | ETHSTAT   | R   |
|EF_00B0 - EF_00B7   | LANRESET  | W   |
|EF_00A8 - EF_00AF   | XCVPW     | W   |
|EF_00A0 - EF_00A7   | LANCE     | R/W |
|EF_0080 - EF_009F   | SCIP      | W   |
|EF_0060 - EF 007F   | EAREN     | R   |
|EF_0040 - EF_005F   | MERRSTAT  | R   |
|EF_0020 - EF_003F   | MODCR     | R/W |
|EF_0010 - EF_001F   | PROFF     | W   |
|EF_0000 - EF_000F   | NOT USED  | -   |
+--------------------+-----------+-----+



MFP:
* The MFP uses the base address of EFOOCO plus a displacement of 1-55 (1-37 hex) to address all the registers within the MFP. 
* ONLY ODD addresses are used to access the MFP.

ETHSTAT:
* Ethernet hardware status These addresses read the current hardware status of the controller. Only two of the bits read are significant when ZERO:
  Bit 2 - power enable
  Bit 0 - LAN Interrupt


LANRESET
* LANCE hardware reset
* Using an address in this range will initiate a hardware reset.


XCVPW
* Transceiver 12 Volt power switch. Writing a one to this single-bit register will enable the 12 Volt power switch on the transceiver. 
* Writing a zero, turns the power off.

LANCE
* LANCE address space. Only two addresses are needed to address the LANCE. They are:
	* EF_00A0 - RegisterDataPort (RDP)
	* EF_00A2 - Register Address Port (RAP)
* All accesses to the LANCE are 16-bit using evenbyte addresses

SCIP
* Status Change In PIOC. Using this address range results in an interrupt on level 12 to the ND-100.

EAREN
* Error AddressEnable
* Using this address range returns the address (A0-15) of a memory error on the 68000 data bus

MERRSTAT
* Parity Error Enable (Se manual)

MODCR
* Mode control register. This is addressed by:
	* EF_0020 - EPROMMODE
	* EF_0022 - PARITYDIS
	* EF_0024 - BREAKMODE
	* EF_0026 - SPARE
* All four single-bit registers are cleared after RESET. Each register can be cleared by writing a zero or set by writing a one to its address.

PROFF
* Protection Off. Writing a one into this address by a 68000 routine means the protect table contents are ignored.


Interrupts (from schematic), connected via 74LS148 priority encoder
(the output is negated from the 148 so the lowest In gives the highest interrupt number)

| Interrupt     | Interrupt # | Pin          | Autovector |
|---------------|-------------|--------------|------------|--------------------------------|
| LEV7INT       | 7 (nmi)     | Pin 4 (I7)   | Yes        | From PAL 16R48 - Chip 13F      |
| OPCOM         | 6           | Pin 3 (I6)   | Yes        | Interrupt from ND-100 via ETH Controller register |
| MERR          | 5           | Pin 2 (I5)   |            | Memory error from parity check |
| CONSOLEINTR   | 4           | Pin 1 (I4)   |            | (From chip 7F) Combination     | 
| 901INTR       | 3           | Pin 13 (I3)  | Vectored   | Output from MFP INRE pin.      |
| LANINTR       | 2           | Pin 12 (I2)  |            | Output from LANCE INTR pin     |
| (n.c)  	    | 1           | Pin 11 (I1)  |


Seems that only the MFP uses  Vectored Interrupts (IACK Cycle => DTACK)     

MFP vectored interrupts:
("ND-12.055.1 EN Ethernet II Controller.pdf" page 28)

+----------------+----------------------------------+
| vector address |             indicates:           |
+----------------+----------------------------------+
|      117       | write violation by 68000 *       |
|      116       | ND-100 requesting interrupt *    |
|      114       | receive buffer full **           |
|      113       | receive error **                 |
|      112       | transmit buffer empty **         |
|      111       | transmit error **                |
|      107       | LANCE memory access error        |
|      105       | RTC (real time clock)            |
+----------------+----------------------------------+
| * the ND-100 is the source                        |
| ** USART - Test Console (PTC) serial port         |
+---------------------------------------------------+

USART / Test Console (PTC) Serial Port Hookup
----------------------------------------------
The MFP USART provides a serial port for the Test Console (PTC), used for firmware debugging.

To receive transmitted bytes (TX output from 68000 firmware):
  Subscribe to: mfp.OnSerialByteTransmit += Handler;
  Handler signature: void Handler(byte data)
  Example:
    mfp.OnSerialByteTransmit += (data) => {
        char ascii = (data >= 0x20 && data <= 0x7E) ? (char)data : '.';
        Logger.Log($"USART TX: 0x{data:X2} '{ascii}'", Logger.LogLevel.Device);
    };

To send bytes to the 68000 firmware (RX input):
  Call: mfp.ReceiveSerialByte(byte data)
  This sets the receive buffer full flag and triggers vector 114 interrupt.
  Example:
    mfp.ReceiveSerialByte(0x0D); // Send carriage return

Bit-level interface (for true serial emulation):
  TX output: mfp.OnSerialOutput += Handler(bool state)
  RX input:  mfp.SetSerialInput(bool state)
  Clocks:    mfp.SetReceiverClock(bool state), mfp.SetTransmitterClock(bool state)

MFP Timers A-D
---------------
* Timer C is used as a real time clock (RTC).
* Timers A,B and D are not used.

MFP Input Interrupts:
----------------------
+------------+-----------------------+
| interrupt  |          use          |
+------------+-----------------------+
|     7      | write violation       |
|     6      | ND-100 interrupt      |
|     5      | LANCE error *         |
|    4-0     | not used              |
+------------+-----------------------+

A LANCE error is generated when a memory cycle is stopped by any of the following:
* protect violation
* bus error
* address out of range



 Block diagram of ETHERNET II
 ============================

           TO ND-100
               |
               |
  +----------- | ----------------------------------------------------------------------------------+
  |            |                                                                                   |
  |    +------------------+        +-----------+     +--------------+   +----------------+         |
  |    | ND-100 Interface |        | 68000     |     | local memory |   | Parity check   |         |
  |    |                  |--------| local     |     | 512          |---| and            |         |
  |    |                  |        | processor |     | KBytes       |   | Error log      |         |
  |    +------------------+        +-----------+     +--------------+   +----------------+         |
  |             |                        |                  |                                      |
  |             |                        |                  |                                      |
  |          ---+----------+-------------+------------------+-----------+--------                  |
  |                        |                                            |                          |
  |                        |                                            |                          |
  |                +------------+                               +-------------------+              |
  |                | LANCE      |                               | Multi-function    |              |
  |                +-------+----+                               | Peripheral (MFP)  |              |
  |                        |                                    | (MC 68901)        +              |
  |                +-------+----+                               +-------------------+              |
  |                |    SIA     |                                                                  |
  |                +-------+----+                                                                  |
  |                        |                                                                       |
  |                +------------+                                                                  |
  |                | isolation  |                                                                  |
  |                | circuitry  |                                                                  |
  |                +------------+                                                                  |
  |                        |                                                                       |
  |                        |                                                                       |
  +----------------------  |  ---------------------------------------------------------------------+
                           |
                  +-----------------+
                  | Transceiver     |
                  +-----------------+



  LANCE (Local Area Network Controller for Ethernet)
  SIA (Serial Interface Adapter)
  68000 is 10 MHz (Its basic control signals - HALT and RESET - are directly set by the ND-100)


  68000 MEMORY MAP (24-bit addressing)
  ====================================

  +------------------------------------------+ 0xFF_FFFF
  |                                          |
  |        RAM Image (512KB)                 | <-- ND-100 shared memory window
  |        (mirrors 00_0000-07_FFFF)         |     LANCE and 68000 have access
  |                                          |
  +------------------------------------------+ 0xF8_0000
  |                                          |
  |        Protection Table                  | <-- Write protection for RAM
  |        (512KB address space)             |     Readable/writable by 68000
  |                                          |
  +------------------------------------------+ 0xF0_0000
  |              (Unused)                    |
  +------------------------------------------+ 0xEF_0200
  |        I/O Space Mirror                  | <-- EF_01XX mirrors EF_00XX
  |        (for PIOC compatibility)          |     Bit 8 is ignored
  +------------------------------------------+ 0xEF_0100
  |        I/O Space                         |
  |  +------------------------------------+  |
  |  | EF_00C0-FF: MFP (MC68901)          |  |  <-- USART, Timers, GPIO, Interrupts
  |  | EF_00B8-BF: ETHSTAT (R)            |  |  <-- Hardware status (Bit2=power, Bit0=LAN_INT)
  |  | EF_00B0-B7: LANRESET (W)           |  |  <-- LANCE hardware reset trigger
  |  | EF_00A8-AF: XCVPW (W)              |  |  <-- Transceiver 12V power switch
  |  | EF_00A0-A7: LANCE (R/W)            |  |  <-- RDP and RAP registers
  |  | EF_0080-9F: SCIP (W)               |  |  <-- Triggers INT12 to ND-100
  |  | EF_0060-7F: EAREN (R)              |  |  <-- Memory error address
  |  | EF_0040-5F: MERRSTAT (R)           |  |  <-- Parity error status
  |  | EF_0020-3F: MODCR (R/W)            |  |  <-- Mode control (EPROM/PARITY/BREAK)
  |  | EF_0010-1F: PROFF (W)              |  |  <-- Protection table bypass
  |  | EF_0000-0F: (not used)             |  |
  |  +------------------------------------+  |
  +------------------------------------------+ 0xEF_0000
  |              (Unused/EPROM option)       |
  +------------------------------------------+ 0x80_0000
  |                                          |
  |        Local DRAM (512KB)                | <-- Main memory for 68000
  |        Used by 68000, LANCE (DMA),       |     Reset vectors at 0x000000
  |        and ND-100 (via bank window)      |     Code/data loaded by ND-100
  |                                          |
  +------------------------------------------+ 0x00_0000


  INTERRUPT ARCHITECTURE
  ======================

  +---------------+-------------+--------------+--------------------------------+
  | Level         | Source      | Vector Type  | Handler                        |
  +---------------+-------------+--------------+--------------------------------+
  | 7 (NMI)       | Power Low   | AutoVector   | Power failure from ND-100      |
  | 6             | OPCOM       | AutoVector   | ND-100 OPCOM request           |
  | 5             | MERR        | AutoVector   | Memory parity error            |
  | 4             | PTC         | AutoVector   | Test Console (serial debug)    |
  | 3             | MFP         | Vectored     | MFP interrupts (see below)     |
  | 2             | LANCE       | AutoVector   | Ethernet packet TX/RX          |
  | 1             | (unused)    | -            | -                              |
  +---------------+-------------+--------------+--------------------------------+

  MFP Vectored Interrupts (Level 3):
  +--------+---------------------------+-------------------+
  | Vector | Source                    | GPIO/Function     |
  +--------+---------------------------+-------------------+
  | 117    | Write violation by 68000  | GPIO I7           |
  | 116    | ND-100 requesting int     | GPIO I6           |
  | 114    | USART receive buffer full | USART RX          |
  | 113    | USART receive error       | USART RX Error    |
  | 112    | USART transmit buf empty  | USART TX          |
  | 111    | USART transmit error      | USART TX Error    |
  | 107    | LANCE memory access error | GPIO I5           |
  | 105    | Real-time clock (RTC)     | Timer C           |
  +--------+---------------------------+-------------------+



  LANCE (Local Area Network Controller for Ethernet)
  SIA (Serial Interface Adapter)
  68000 is 10 MHz (Its basic control signals - HALT and RESET - are directly set by the ND-100)

                                        
      +---------+--------------------------+-----------------------+
      |  Level  | Interrupt Source         |  Vector Table Address |
      +---------+--------------------------+-----------------------+
      |   0     | Reset Vector             |      0x000000         |  
      |   1     | Not Used                 |      0x000004         |  
      |   2     | LANCE Interrupt          |      0x000008         |  
      |   3     | MFP (and ND-100) *       |      0x00000C         |  
      |   4     | Test Console (PTC)       |      0x000010         |  
      |   5     | Parity Error             |      0x000014         |  
      |   6     | ND-100 OPCOM             |      0x000018         |  
      |   7     | ND-100 power low         |      0x00001C         |  
      +---------+--------------------------+-----------------------+
                                              

Multifunction Peripheral (MFP) - MC68901

The 68901 Multifunction Peripheral (MFP) combines many of the peripheral functions into one integrated circuit:
* eight parallel I/O lines
* interrupt controller for 16 sources
* four timers
* one full-duplex serial port for Asynchronous or Synchronous communication channel (USART)


MC 68901 Emulation
* https://github.com/mamedev/mame/blob/master/src/devices/machine/mc68901.cpp
 

Lance documentation
 	• http://bitsavers.org/components/amd/Am7990/Am7990.pdf
	• http://bitsavers.org/components/amd/Am7990/Am79c90.pdf

Lance implementation in MAME
	• https://github.com/mamedev/mame/blob/master/src/devices/machine/am79c90.cpp
	• https://github.com/mamedev/mame/blob/master/src/devices/machine/am79c90.h

Lance implementation in SIMH
	• https://github.com/simh/simh/blob/master/VAX/vax_xs.c
	• https://github.com/simh/simh/blob/master/VAX/vax_xs.h




                                              
 */


using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using RetroCore.Chips.Amd;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.ND500.Configuration;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Memory;
using RetroCore.SystemBus.Memory; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.MC68K;
using RetroCore.Chips.Motorola.MFP.MC68901;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Buses.NDBus.EthernetII;


namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Ethernet 3094 controller
    /// </summary>
    /// Implementation is based on the document "ND-12.055.1 EN Ethernet II Controller.pdf"
    /// https://www.ndwiki.org/wiki/3094

    public class NDBusEthernetII : NDBusDeviceBase, IDisposable
    {
        private bool _disposed;
        RAM _deviceRam;

        /// <param name="thumbwheel">12J device-number strap (0-3): selects IOX range and ident code.</param>
        /// <param name="maxunits">Unit count for the bus device base.</param>
        /// <param name="memoryBankStrap">
        /// 7J/9J memory-bank strap. INDEPENDENT of the device number on real hardware. Pass 0 (the
        /// default) to derive a distinct bank per device number (thumbwheel 0 -> bank 16, +4 per
        /// card), which is what every current configuration expects. 0 is a safe "not strapped"
        /// value because the hardware table marks bank 0 as not valid.
        /// </param>
        public NDBusEthernetII(byte thumbwheel, byte maxunits = 1, ushort memoryBankStrap = 0) : base("Ethernet II", maxunits)
        {
            switch (thumbwheel)
            {
                case 0:

                    base.NDBusAddressBase = Numeric.ParseIntValue("140360"); // Ethernet from 140360-140363
                    base.NDBusAddressLength = 4;

                    base.InterruptLevel = 12; // Input channel interrupt = 12
                    base.IdentCode = (ushort)Numeric.ParseIntValue("140034");
                    break;

                case 1:

                    base.NDBusAddressBase = Numeric.ParseIntValue("140364"); // Ethernet  from 140364-140367
                    base.NDBusAddressLength = 4;

                    base.InterruptLevel = 12; // Input channel interrupt = 12
                    base.IdentCode = (ushort)Numeric.ParseIntValue("140035");
                    break;

                case 2:

                    base.NDBusAddressBase = Numeric.ParseIntValue("140370"); // Ethernet from 140370-140373
                    base.NDBusAddressLength = 4;

                    base.InterruptLevel = 12; // Input channel interrupt = 12
                    base.IdentCode = (ushort)Numeric.ParseIntValue("140036");
                    break;

                case 3:

                    base.NDBusAddressBase = Numeric.ParseIntValue("140374"); // Ethernet from 140374-140377
                    base.NDBusAddressLength = 4;

                    base.InterruptLevel = 12; // Input channel interrupt = 12
                    base.IdentCode = (ushort)Numeric.ParseIntValue("140037");
                    break;


                default:
                    throw new Exception($"Unexpected thumbweel code {thumbwheel} in {MemoryName}");
            }

            // BANK / WINDOW.
            //
            // NOTE - THE BANK IS ITS OWN STRAP, NOT A FUNCTION OF THE DEVICE NUMBER.
            // ND-12.055.1 has two independent thumbwheel groups: **12J** selects the device number /
            // ident code (the "Ethernet Interface number" the COSMOS installer asks for), and
            // **7J/9J** select the 512 KB memory bank. A real card can be strapped to any
            // combination. Deriving one from the other below is a CONVENIENCE DEFAULT that gives
            // every card a distinct window without a second config knob - use `memoryBankStrap` to
            // model a real machine's straps.
            //
            // This matters beyond bookkeeping: the ENCOS firmware ships as FOUR DIFFERENT IMAGES,
            // one per bank - ND-210580-02-EN lists ENCOS-SER-B0/B1/B2/B3-B01:BPUN as "Server for
            // 110063, bank 0/1/2/3" - because the 68K code is linked for where its DRAM appears in
            // ND-100 space. So a card's bank must match the BPUN SINTRAN downloads into it.
            //
            // Per the 7J/9J table at the top of this file, each controller occupies its own 512 KB
            // ND-100 bank, and the bank NUMBER steps by 4 per 512 KB (bank 0/4/8/12/16...), while
            // the physical PAGE steps by 0x100 (pages 00-FF, 100-1FF, 200-2FF, 300-3FF, 400-4FF...).
            // So page = bank * 0x40, and with 2048-byte pages the byte address is page * 2048.
            //
            // This was previously HARDCODED to bank 16 / page 0x400 for every instance, so two cards
            // claimed the identical window 0x200000-0x27FFFF and the second was unreachable. Measured
            // 2026-07-29: with two cards, neither got a MAC and neither 68K ran.
            //
            // Thumbwheel 0 keeps bank 16 / page 0x400 / 0x200000 - byte-identical to the old
            // behaviour, so every existing single-card configuration is unaffected.
            const uint PagesPerCard = 0x100;      // 256 pages * 2048 B = 512 KB
            const uint BankStepPerCard = 4;       // bank number advances 4 per 512 KB
            const uint BaseBank = 16;             // thumbwheel 0 -> bank 16 (pages 400-4FF)

            // Explicit strap wins; 0 means "not strapped" (bank 0 is not a valid bank), so derive a
            // distinct bank per device number instead.
            memoryBank = memoryBankStrap != 0
                ? memoryBankStrap
                : (ushort)(BaseBank + BankStepPerCard * thumbwheel);
            uint physicalPageStart = (uint)memoryBank * 0x40 * 2048; // page = bank*0x40; page size 2048 B
            uint physicalRamSize = PagesPerCard * 2048; // 512 KB RAM = 256 KWORD

            //_deviceRam = new RAM(0xEF0000, 0xFF, "ETHII_RAM");
            //_deviceRam = new RAM(deviceRamStart, 0xFF, "ETHII_RAM");
            // Name carries the thumbwheel so two cards are distinguishable in memory traces.
            _deviceRam = new InstrumentedRAM(physicalPageStart, physicalRamSize, $"ETHII_RAM{thumbwheel}", NDEthernetMemory._mailboxNames); // allocat 256KWord eller 512KByte
            _deviceRam.MemoryType = 0x10; // KMPIOC - PIOC/Ethernet memory

            //DEBUG:
            // I need debug info about irq's
            base.EnableInterruptLogging = true;


            base.DeviceRAM = _deviceRam;
            base.SetMemoryName($"Ethernet II  3094 {Numeric.Num2Str(thumbwheel + 1, trim: true)}");

            InitializeCPU(physicalPageStart);
        }

        NDEthernetMemory memoryMap;

        /// <summary>
        /// The card's own 68000.
        /// </summary>
        /// <remarks>
        /// <b>internal</b>, not private, so <c>Emulated.Tests</c> can read <c>pending_irq</c> and
        /// check that an interrupt this card raises actually reaches the CPU. That is the only
        /// way to test <see cref="HandleLANCEInterruptAck"/>, and its absence is why the
        /// re-assertion there went uncovered.
        /// </remarks>
        internal Cpu68K cpu;

        /// <summary>
        /// Internal access to memory map for testing
        /// </summary>
        internal NDEthernetMemory MemoryMap => memoryMap;

        /// <summary>
        /// The card's Am7990 LANCE Ethernet controller. Exposed so a host can bridge the
        /// LANCE transmit/receive to a network backend (see AttachNetwork) for live
        /// capture without reaching through the internal memory map.
        /// </summary>
        public Am7990Lance Lance => memoryMap.Lance;

        /// <summary>
        /// Internal access to CPU for testing
        /// </summary>
        internal Cpu68K CPU => cpu;

        /// <summary>
        /// Returns true if the 68000 CPU is running (not halted and not in reset)
        /// Used by ND-100 memory logging to only log when 68K is active
        /// </summary>
        public bool Is68KRunning => !halt && !reset;

        /// <summary>
        /// Returns true if memory probe is complete (first bus error occurred)
        /// Used to delay logging until after startup memory sizing
        /// </summary>
        public bool IsMemoryProbed => _firstBusErrorOccurred;

        private void InitializeCPU(uint ramStart)
        {
            memoryMap = new NDEthernetMemory(_deviceRam, ramStart);
            memoryMap.OnNDInterrupt += MemoryMap_OnNDInterrupt;
            memoryMap.OnTriggerInterrupt += MemoryMap_OnTriggerInterrupt;
            memoryMap.OnBusError += MemoryMap_OnBusError;
            memoryMap.IsCpuRunning = () => !halt && !reset; // Only log when CPU is running
            memoryMap.IsMemoryProbeComplete = () => _firstBusErrorOccurred; // Only log after memory probe
            memoryMap.TraceFunctionCode = () => cpu == null ? 0 : (int)cpu.regs.FunctionCode;
            memoryMap.Trace = _trace;

            // Controller TX/RX statistics (packets + bytes), maintained independent of any
            // network backend so `net status` reflects everything the card actually processed.
            // TX fires on the emulation thread; RX (EnqueueReceivedPacket) can fire on a backend
            // capture thread - so use Interlocked.
            memoryMap.Lance.OnPacketTransmit += (data, length) =>
            {
                System.Threading.Interlocked.Increment(ref _txPackets);
                System.Threading.Interlocked.Add(ref _txBytes, length);
                CaptureFrame(true, data, length);
            };
            memoryMap.Lance.OnPacketReceive += (data, length) =>
            {
                System.Threading.Interlocked.Increment(ref _rxPackets);
                System.Threading.Interlocked.Add(ref _rxBytes, length);
                CaptureFrame(false, data, length);
            };

            ISystemBus bus = memoryMap.Bus;

            //cpu = new Cpu68KM(mem, Cpu68KM.CpuType.MC68010); // Needs to be a 010 because Musashi 68k emulator's bus-error logic
            cpu = new Cpu68K(bus, CpuLevel.M68000); // Needs to be a 010 because Musashi 68k emulator's bus-error logic

            cpu.OnInterruptAck += Cpu_OnInterruptAck;
            // NOTE: Do NOT connect cpu.OnReset to ResetPeripherals() — the RESET instruction
            // fires during hw_init_and_dispatch (0x4610) AFTER the firmware has already initialized
            // the MFP. Calling ResetPeripherals() wipes MFP registers (VR, IER, IMR all → 0x00)
            // and the firmware's subsequent reinit at 0x3338 fails to restore them properly,
            // leaving all interrupts disabled (IPL=7, MFP dead).
            // 2026-12-28: the note above is about an earlier state of this code. The drawing of the
            // card (ND-324534 print G, sheet 1, D5) shows the 68000's RESET pin on net RESET0, and
            // RESET0 through buffer 2B (pin 11 to 10) as PMCL0, the 68901's RESET pin (sheet 3).
            // Sheet 5: RESET0 also resets the LANCE (gate 31D). Without it Timer C's mask, opened by
            // one test of PIOC-ETHER-B01, was still open in a later one.
            cpu.OnReset += Cpu_OnResetLine;
            _trace?.M68k("RESET", ""); cpu.SetIrqFlag(IrqType.RESET);
        }

        /// <summary>
        /// The 68000 pulls its RESET line: the RESET instruction, or the start after a card reset.
        /// </summary>
        private void Cpu_OnResetLine()
        {
            memoryMap.ResetLineFromCpu();
            CpuSetIrq(3, false); // the 68901 lets go of its interrupt line
        }

        /// <summary>
        /// Trigger CPU interrupt from devices in the memorymap
        /// </summary>
        /// <param name="interruptLevel"></param>
        /// <param name="state"></param>
        private void MemoryMap_OnTriggerInterrupt(byte interruptLevel, bool state)
        {
            CpuSetIrq(interruptLevel, state);
        }

        /// <summary>
        /// Track if first bus error has occurred (memory probe complete)
        /// Used to delay logging until after startup memory sizing
        /// </summary>
        private bool _firstBusErrorOccurred = false;

        /// <summary>
        /// Handle bus error from memory map - unmapped memory access
        /// Triggers 68000 Bus Error exception (vector 2)
        /// </summary>
        private void MemoryMap_OnBusError(uint address, bool isRead)
        {
            // Mark that first bus error occurred - memory probe is complete
            _firstBusErrorOccurred = true;

            // Get the current function code from the CPU (indicates user/supervisor and program/data space)
            byte functionCode = (byte)cpu.regs.FunctionCode;
            _trace?.M68k("BERR", $"a={address:x} rw={(isRead ? "r" : "w")} fc={functionCode:x}");
            Logger.Log($"Bus Error: {(isRead ? "READ" : "WRITE")} at 0x{address:X6} FC={functionCode} - triggering 68000 exception", Logger.LogLevel.Device);
            cpu.RaiseTrapBusError(address, address, isRead, functionCode);
        }

        #region Debug logging

        // Test methods for debugging
        public void TriggerTestInterrupt(byte plancVector)
        {
            //memoryMap?.TriggerMFPInterrupt(plancVector);
            //Logger.Log($"Test interrupt triggered: PLANC vector {plancVector}", Logger.LogLevel.Device);
        }

        public void DumpCommunicationBlock()
        {
            if (memoryMap is not null)
            {
                ushort status = memoryMap.ReadWord(0x440);
                ushort command = memoryMap.ReadWord(0x442);
                ushort errorCode = memoryMap.ReadWord(0x444);
                ushort errorAddr = memoryMap.ReadWord(0x446);

                Logger.Log($"Comm Block - Status:0x{status:X4} Cmd:0x{command:X4} Err:0x{errorCode:X4} Addr:0x{errorAddr:X4}",
                          Logger.LogLevel.Device);
            }
        }

        #endregion

        #region Handle interrupts from CPU, MFP and LANCE

        /// <summary>
        /// Handle CPU interrupt acknowledge cycles
        /// This is where we provide vectored interrupt support
        /// </summary>
        private void Cpu_OnInterruptAck(InterruptAck iack)
        {
            Logger.Log($"CPU IACK: Level {iack.InterruptLevel}", Logger.LogLevel.CPU);

            switch (iack.InterruptLevel)
            {
                case 2: // LANCE interrupt level
                    HandleLANCEInterruptAck(iack);
                    break;

                case 3: // MFP interrupt level - VECTORED
                    HandleMFPInterruptAck(iack);
                    break;

                case 4: // Console interrupt (autovector)
                    HandleConsoleInterruptAck(iack);
                    break;

                case 5: // Memory parity error (autovector)
                    HandleParityErrorInterruptAck(iack);
                    break;

                case 6: // ND-100 OPCOM (autovector)
                    HandleOPCOMInterruptAck(iack);
                    break;

                case 7: // Power failure NMI (autovector)
                    HandlePowerFailureInterruptAck(iack);
                    break;

                default:
                    // Spurious interrupt
                    iack.interruptAck = InterruptAck.InterruptAckType.Spurious;
                    iack.handled = true;
                    break;
            }
            if (_trace != null)
            {
                string type = iack.interruptAck == InterruptAck.InterruptAckType.Vectored ? "VEC"
                            : iack.interruptAck == InterruptAck.InterruptAckType.Spurious ? "SP" : "AV";
                _trace.M68k("IACK", $"lvl={iack.InterruptLevel:x} type={type} vec={iack.VectorNumber:x}");
            }
        }

        /// <summary>
        /// Handle MFP vectored interrupts - This is the key function!
        /// </summary>
        private void HandleMFPInterruptAck(InterruptAck iack)
        {
            // Get vector from MFP chip
            byte mfpVector = memoryMap.MFP.GetInterruptVector();

            if (mfpVector != 0)
            {
                // MFP provides vectored interrupt
                iack.interruptAck = InterruptAck.InterruptAckType.Vectored;
                iack.VectorNumber = mfpVector;
                iack.handled = true;

                Logger.Log($"MFP Vectored Interrupt: Vector 0x{mfpVector:X2}", Logger.LogLevel.Device);

                // Log specific MFP vector types for debugging
                LogMFPVectorType(mfpVector);
            }
            else
            {
                // No MFP interrupt pending - spurious
                iack.interruptAck = InterruptAck.InterruptAckType.Spurious;
                iack.handled = true;

                Logger.Log("MFP Spurious Interrupt", Logger.LogLevel.Device);
            }
        }

        /// <summary>
        /// Log MFP vector types for debugging
        /// </summary>
        private void LogMFPVectorType(byte vector)
        {
            switch (vector)
            {
                case 117: Logger.Log("MFP Vector 117: Write violation by 68000", Logger.LogLevel.Device); break;
                case 116: Logger.Log("MFP Vector 116: ND-100 requesting interrupt", Logger.LogLevel.Device); break;
                case 114: Logger.Log("MFP Vector 114: Receive buffer full", Logger.LogLevel.Device); break;
                case 113: Logger.Log("MFP Vector 113: Receive error", Logger.LogLevel.Device); break;
                case 112: Logger.Log("MFP Vector 112: Transmit buffer empty", Logger.LogLevel.Device); break;
                case 111: Logger.Log("MFP Vector 111: Transmit error", Logger.LogLevel.Device); break;
                case 107: Logger.Log("MFP Vector 107: LANCE memory access error", Logger.LogLevel.Device); break;
                case 105: Logger.Log("MFP Vector 105: Real-time clock (Timer C)", Logger.LogLevel.Device); break;
                default: Logger.Log($"MFP Vector {vector}: Unknown/Custom", Logger.LogLevel.Device); break;
            }
        }

        /// <summary>
        /// Handle LANCE interrupt (Level 2 - usually autovector)
        /// </summary>
        /// <remarks>
        /// <b>internal</b>, not private, purely so <c>Emulated.Tests</c> can call it - the project
        /// already grants that assembly access to internals. Making it reachable is the whole
        /// reason the re-assertion below was never covered by a test, and this bug then cost
        /// several days.
        /// </remarks>
        internal void HandleLANCEInterruptAck(InterruptAck iack)
        {
            // LANCE uses autovector on level 2.
            iack.interruptAck = InterruptAck.InterruptAckType.AutoVector;
            iack.handled = true;

            // M6 (schematic): LANINTR is a level held by the LANCE while any unmasked CSR0
            // cause is set with INEA=1. IACK does NOT clear it - there is no CLRLAN term in
            // PAL 453-00 (unlike CLROPCOM/CLRMERR for levels 6/5). Only a firmware CSR0
            // write or LANRESET releases the line, at which point the Am7990 core fires
            // OnLANCEIRQ -> Lance_OnIRQ deasserts level 2. Clearing here (the old
            // ClearInterrupt() call) forcibly wiped CSR0.INTR on ack and dropped a
            // still-pending second RX/TX event, so it is deliberately removed.
            //
            // BUT NOTHING WAS ACTUALLY HOLDING THE LEVEL, and that deadlocked the card.
            // Cpu68K.CheckAndHandleInterrupts calls ClearPendingInterrupt BEFORE this
            // callback, and its own comment says why: "the device's IACK handler may
            // re-assert the interrupt ... Clearing first ensures the re-assertion isn't
            // lost." So the CPU drops the level and expects the DEVICE to put it back if
            // it is still held. We put nothing back, and the Am7990 core would not either:
            // CheckInterrupts only invokes OnLANCEIRQ on a CHANGE of its _irqAsserted flag,
            // and that flag was already true. One interrupt taken without the firmware
            // clearing the cause therefore lost the line for good - every later receive set
            // RINT, saw no transition, and told nobody.
            //
            // Measured on D100, 2026-08-24: the emulator logged "LANCE Interrupt Generated"
            // THIRTEEN times and "LANCE Interrupt Asserted" ZERO times while the receive ring
            // advanced 41,42,43,44. The 68000 sat in its idle loop and never ran RCVCOMPLETE,
            // so the machine received every frame on the wire and answered none of them.
            // Healthy D102, same code, showed generated/asserted/deasserted in step.
            // See SINTRAN/XMSG/DOC/captures/XMSG-DEGRADE-2026-08-24 in the NDInsight repo.
            //
            // So: re-assert here while the LANCE still holds its line. This is what makes it
            // a level rather than a one-shot, and it is exactly the re-assertion the CPU
            // documents and allows for.
            if (memoryMap.Lance.IsInterruptActive)
            {
                CpuSetIrq(2, true);
                Logger.Log("LANCE Interrupt Acknowledged - cause still set, level 2 re-asserted", Logger.LogLevel.Device);
            }
            else
            {
                Logger.Log("LANCE Interrupt Acknowledged (no cause left, level 2 stays low)", Logger.LogLevel.Device);
            }
        }

        /// <summary>
        /// Handle console interrupt (Level 4)
        /// </summary>
        private void HandleConsoleInterruptAck(InterruptAck iack)
        {
            iack.interruptAck = InterruptAck.InterruptAckType.AutoVector;
            iack.handled = true;
            Logger.Log("Console Interrupt Acknowledged", Logger.LogLevel.Device);
        }

        /// <summary>
        /// Handle level 5 autovector: memory parity error (MERR).
        /// </summary>
        private void HandleParityErrorInterruptAck(InterruptAck iack)
        {
            iack.interruptAck = InterruptAck.InterruptAckType.AutoVector;
            iack.handled = true;

            Logger.Log("Memory Parity Error Interrupt Acknowledged", Logger.LogLevel.Device);

            memoryMap.ClearMemoryError();

            // Clear level 5 interrupt
            CpuSetIrq(5, false);
        }

        /// <summary>
        /// Handle ND-100 OPCOM interrupt (Level 6), autovector 0x1E
        /// </summary>
        private void HandleOPCOMInterruptAck(InterruptAck iack)
        {
            iack.interruptAck = InterruptAck.InterruptAckType.AutoVector;
            iack.handled = true;

            Logger.Log("ND-100 OPCOM Interrupt Acknowledged", Logger.LogLevel.Device);

            // Clear level 6 interrupt
            CpuSetIrq(6, false);
        }

        /// <summary>
        /// Handle power failure NMI (Level 7)
        /// </summary>
        private void HandlePowerFailureInterruptAck(InterruptAck iack)
        {
            iack.interruptAck = InterruptAck.InterruptAckType.AutoVector;
            iack.handled = true;

            // M5 (schematic): LEV7INT is a registered PAL output that follows its terms and
            // deasserts when PLOW drops. Deassert the level-7 request on ack so a single NMI
            // does not stay latched in the 68K interrupt controller (which, depending on the
            // Cpu68K core, could suppress or spuriously re-deliver later NMIs).
            CpuSetIrq(7, false);
            Logger.Log("Power Failure NMI Acknowledged (level 7 deasserted)", Logger.LogLevel.Device);
        }

        /// <summary>
        /// Trigger specific MFP vectored interrupts from emulation code
        /// </summary>
        public void TriggerMFPVector(byte vector)
        {
            switch (vector)
            {
                case 117: // Write violation
                    memoryMap.MFP.GPIO_7 = false;  // /WRIV active (LOW)
                    memoryMap.MFP.TriggerInterrupt(7); // GPIO 7 (I7) maps to write violation
                    break;
                case 116: // ND-100 interrupt
                    memoryMap.MFP.GPIO_6 = false;  // /NCINT active (LOW)
                    memoryMap.MFP.TriggerInterrupt(6); // GPIO 6 (I6) maps to ND-100 interrupt
                    break;
                case 114: // Receive buffer full - USART interrupt, not GPIO
                    memoryMap.MFP.TriggerUSARTReceiveInterrupt();
                    break;
                case 113: // Receive error - USART interrupt, not GPIO
                    memoryMap.MFP.TriggerUSARTReceiveError();
                    break;
                case 112: // Transmit buffer empty - USART interrupt, not GPIO
                    memoryMap.MFP.TriggerUSARTTransmitInterrupt();
                    break;
                case 111: // Transmit error - USART interrupt, not GPIO
                    memoryMap.MFP.TriggerUSARTTransmitError();
                    break;
                case 107: // LANCE memory error - GPIO 5 (I5), NOT GPIO 1!
                    memoryMap.MFP.GPIO_5 = false;  // /LANERROR active (LOW)
                    memoryMap.MFP.TriggerInterrupt(5);
                    break;
                case 105: // RTC Timer C
                    memoryMap.MFP.TriggerTimerCInterrupt();
                    break;
            }
        }

        #endregion Handle interrupts from CPU, MFP and LANCE
        /// <summary>
        /// ETthernet II HW trigger interrupt 12
        /// </summary>
        private void MemoryMap_OnNDInterrupt()
        {
            // SCIP is a latched flip-flop on the real card: status register bit 2
            // ("interrupt set for ND-100 on level 12") is separate from bit 0
            // ("interrupt enabled onto ND-100 bus"), see ND-12.055.1 page 45.
            // A SCIP fired while the enable bit is off must stay PENDING and be
            // driven onto the bus the moment the ND-100 sets the enable bit.
            // This closed the ENNS0 startup race: the firmware ready-doorbell fired
            // ~5ms BEFORE the ND-100 driver enabled interrupts; dropping it left
            // the driver waiting forever (XROUT "Unknown name" / server never up).
            scipPending = true;

            if (interruptEnabled)
            {
                SetInterruptBit(true);
                if ((int)Logger.LogLevel.Device >= (int)Logger.GetLogLevel())
                {
                    Bit2FlushZeroRun();
                    Logger.Log($"[BIT2] #{++_bit2Seq} SET by SCIP (InterruptBits=0x{InterruptBits:X4})", Logger.LogLevel.Device);
                }
                Logger.Log($"SCIP interrupt from 68000 to ND-100 (InterruptBits=0x{InterruptBits:X4}, Level={InterruptLevel})", Logger.LogLevel.Device);
            }
            else
            {
                Logger.Log("SCIP interrupt latched (pending) - interruptEnabled=false, will assert on enable", Logger.LogLevel.Device);
            }
        }

        // Internal InterruptInfo for clocking embedded 68K chips (MFP, LANCE, etc.)
        // These chips don't use InterruptInfo values, but MachineMemory.Clock requires it
        private readonly InterruptInfo _internalInterruptInfo = new InterruptInfo();

        /// <summary>
        /// 68000 clock cycles executed per ND-100 Clock() tick.
        /// One Clock() call = one ND-100 clock tick (CpuND100.ExecuteOneClockCycleImpl
        /// clocks the bus per microcycle). With a 40 MHz ND clock model and a 10 MHz
        /// 68000, the physically correct ratio is one 68K cycle per FOUR ND ticks -
        /// so values above 1 make the 68K unrealistically fast relative to the ND-100.
        /// A 2026-07-07 experiment with 10 broke TPE ETHERNET-TWO test 6 (sw. int.,
        /// "Level 3.13"): the overclocked 68K won handshake races against the ND-100.
        /// Kept at 1 (slightly fast but known-good for TPE tests 1-11). The separate
        /// "3 RETRIES done, PIOC did not start" seen when running test 12 alone is
        /// under investigation and was NOT fixed by overclocking.
        /// </summary>
        private const int CPU68K_CYCLES_PER_ND100_TICK = 1;

        public override void Clock()
        {
            base.Clock();
            _traceTick++;

            // Clock internal peripherals every tick (MFP timers need accurate timing)
            memoryMap.Clock(_internalInterruptInfo);

            // Host network: hand queued received frames to the LANCE on this (emulation) thread,
            // every LanceHostLink.PollIntervalClocks clocks. The LANCE takes them from its queue on
            // its next clock.
            _hostLink?.Clock();

            // Execute 68000 CPU at ~10 MHz relative to the ND-100 tick
            // (see CPU68K_CYCLES_PER_ND100_TICK - the old 1:1 ratio starved the 68K ~10x)
            // CRITICAL: gate the CPU on BOTH halt AND reset. Previously only `halt` was passed, so
            // when reset==true && halt==false the else-branch ExecuteOneClockCycle() ran on a CPU
            // whose HaltedFlag was 0 -> it fetched/executed uninitialised DRAM as opcodes and ran
            // away (nonsense PC e.g. 0x200440 -> bus-error trap). `reset` starts true (see field
            // init below) so the 68K free-ran from tick 0 until the ND-100 released reset. Feeding
            // `halt || reset` keeps HaltedFlag set for the whole reset window; a halted CPU's
            // ExecuteOne still returns 1 cycle so internal timing advances, and when the ND-100
            // drops reset the next SetHalt(false) resumes normal execution. Matches the correct
            // predicate already used by Is68KRunning => !halt && !reset.
            cpu.SetHalt(halt || reset);
            if (!halt && !reset)
            {
                for (int i = 0; i < CPU68K_CYCLES_PER_ND100_TICK; i++)
                {
                    cpu.ExecuteOneClockCycle(false);
                    Watch68KPc();
                }
            }
            else
            {
                cpu.ExecuteOneClockCycle(false);
                Watch68KPc();
            }

            // [RX-INJECT] one-shot ROOT-CAUSE VALIDATION: the agents concluded ENNS0's LU-2240B
            // read is woken only by a LANCE RX frame -> RCVCOMPLETE(0x5C42) -> message layer ->
            // superkick producer(0xEAA6) -> SCIP 0xEF0180 -> INT12 -> PDRIV -> XRTEN. The isolated
            // harness has no peer/loopback, so none ever arrives. Inject ONE broadcast frame well
            // after the LANCE is started and watch whether the firmware reaches 0x5C42/0xEAA6 and
            // SCIPs. If it does, the network-RX-gated root cause is confirmed.
            // 2026-08-08: that investigation CONCLUDED. The probe is kept but gated OFF by default
            // so a normal Device-logged run - e.g. the rx-pool starvation pair measurement - no
            // longer gets a phantom broadcast frame injected at ~30M ticks per card.
            // 2026-08-26: the gate moved from the ETHII_RX_INJECT environment variable to the
            // ethii_rx_inject configuration key (the variable still works as a deprecated
            // fallback). The old form was static readonly, so it could not be changed after the
            // first read - see the remarks on RxInjectEnabled.
            if (RxInjectEnabled && !_rxInjected && _tick > 30_000_000 && memoryMap?.Lance != null
                && (int)Logger.LogLevel.Device >= (int)Logger.GetLogLevel())
            {
                _rxInjected = true;
                byte[] frame = new byte[64];
                for (int i = 0; i < 6; i++) frame[i] = 0xFF;              // dst = broadcast
                frame[6] = 0x08; frame[7] = 0x00; frame[8] = 0x26;         // some src MAC
                frame[9] = 0x64; frame[10] = 0x00; frame[11] = 0x01;
                frame[12] = 0x08; frame[13] = 0x06;                        // EtherType 0x0806 (ARP)
                Logger.Log($"[RX-INJECT] tick={_tick}: injecting one broadcast frame into LANCE RX (root-cause validation)", Logger.LogLevel.Device);
                memoryMap.Lance.EnqueueReceivedPacket(frame, frame.Length);
            }

            // Trace: the ND-100 interrupt line, sampled once per tick (TRACE-FORMAT.md)
            if (_trace != null)
            {
                bool intNow = InterruptBits.BIT(InterruptLevel);
                if (intNow != _traceIntLast)
                {
                    _traceIntLast = intNow;
                    _trace.Nd("INT", $"lvl={InterruptLevel:x} on={(intNow ? 1 : 0)}");
                }
            }
        }
        private bool _rxInjected;

        /// <summary>
        /// Master gate for the [RX-INJECT] diagnostic probe above. Off by default so measurement
        /// runs (rx-pool starvation, gate traces) stay clean.
        /// </summary>
        /// <remarks>
        /// WAS <c>static readonly</c>, AND THAT WAS A DEFECT, not a style choice. A static field
        /// initialised from the environment is read ONCE at type initialisation and frozen for the
        /// life of the process, so in a test run the first test to touch this type fixed the value
        /// for every test after it - and a per-test Environment.SetEnvironmentVariable worked or
        /// silently did nothing depending on test order. A knob that quietly fails to apply while
        /// the run completes and prints a report is worse than one that is missing: it reads as a
        /// measurement.
        ///
        /// Now a plain instance field, seeded once at construction and settable afterwards through
        /// the ethii_rx_inject configuration key. Still a bare field read on the per-tick path, so
        /// nothing is paid for the fix. Catalog and root cause:
        /// E:\Dev\Ronny\ND5000UC\docs\RETROCORE-ENV-VAR-CATALOG-AND-CONFIG-DESIGN-2026-08-26.md
        /// </remarks>
        private bool RxInjectEnabled =
            LegacyEnvFallback.GetFlag("ETHII_RX_INJECT", "ethii_rx_inject") ?? false;

        /// <summary>
        /// Enable or disable the [RX-INJECT] one-shot diagnostic broadcast injection.
        /// Set from the <c>ethii_rx_inject</c> configuration key.
        /// </summary>
        public bool RxInjectDiagnosticEnabled
        {
            get => RxInjectEnabled;
            set => RxInjectEnabled = value;
        }

        // [68K-PC] diagnostic watch: log when the 68000 PC enters key firmware routines, to see
        // whether - during ENNS0's LU-2240B input wait - the firmware ever reaches its
        // message/superkick layer (which would post the RTWAK + SCIP that wakes ENNS0). Each
        // distinct entry is logged once per visit (deduped while PC sits on a multi-cycle instr).
        private uint _lastWatchPc = 0xFFFFFFFF;
        private static readonly uint[] _pcWatch =
        {
            0x1B00,  // OPCOM subfunction handler (ND->68K)
            0x250E,  // nd_host_interrupt_handler (scans ND channel flags 0x0B56 on a kick)
            0x5C42,  // RCVCOMPLETE (LANCE RX complete)
            0xBED8,  // XMRECEIVER
            0xBFF8,  // shared message-delivery primitive (the ONLY path to the superkick producer)
            0xC2CC,  // jsr 0xEAA6 site
            0xEAA6,  // superkick producer entry
            0xEACC,  // superkick ring write + SCIP 0xEF0180
            // ---- RX-FORWARD DECISION (RCVCOMPLETE 0x5C42 tail @0x601A) ----
            // Byte-verified: after RCVCOMPLETE processes the descriptor it reaches the branch at
            // 0x601A `tst.l $18(a6); beq 0x6034`. $18(a6) is the message buffer RCVCOMPLETE built.
            //   * $18(a6) != 0  -> 0x6020: jsr 0x134E6 = ENQUEUE message to the ND-100 ready-ring
            //                      ($188D6) and signal (this is the ONLY path that leads to a SCIP/
            //                      superkick to the ND-100) => the frame reaches XMSG.  = DELIVERED.
            //   * $18(a6) == 0  -> 0x6034: bsr 0x5B60 (RCVRINGAPP, re-append the RX buffer) + `jmp
            //                      (a5)` yield, with NO 0x134E6 call, NO SCIP.               = DISCARDED.
            // $18(a6) is cleared (frame discarded) by ANY of the three gates in RCVCOMPLETE:
            //   0x5DF6 `beq 0x5EF4`  gate1: dst-MAC recheck vs card MAC ($1885E)  ($38(a6)==0)
            //   0x5DFE `beq 0x5EF4`  gate2: frame is NOT IEEE-802.3 length-framed  ($36(a6)==0)
            //                        (COSMOS is 802.3: bytes 12-13 = payload LENGTH, not a DIX
            //                         EtherType; a 0x0800/0x0806 typed frame is dropped here)
            //   0x5E0A `beq 0x5EF4` / 0x5E18 `beq 0x5ECA`  gate3: NO free XMSG receive buffer in
            //                        the pool at $188C6 (+0 count word / +4 free-list head).
            // Watching both branch targets pins EXACTLY which happens for a given inbound frame.
            0x6020,  // RX DELIVERED  (jsr 0x134E6 -> ND-100 ready-ring + SCIP)
            0x6034,  // RX DISCARDED  (re-append RX buffer, yield, NO SCIP to ND-100)
            // ---- RX NO-BUFFER DISCARD (firmware RE 2026-07-24, ENNS0-RXPOOL-PRODUCER doc) ----
            // Ground truth from the 68K firmware: the rx pool at $188C6 is NOT pre-filled by
            // firmware init (rxpool_init @0x5512 zeroes it). It is ENABLED by a host command
            // (count:=1 @0x67DA) and FILLED only by the host POST-BUFFER command (opcode 0x12
            // @0x6CEE -> PLANC_APPD 0x134E6 pushes onto freehead $188CA). So gate3's count!=0
            // test can PASS (enabled) while freehead is STILL NULL (host posted no buffer). In
            // that case RCVCOMPLETE branches 0x5E18 -> 0x5ECA: bump the miss counter and DISCARD
            // with NO SCIP. This is a DIFFERENT drop than the generic 0x6034, and it is the exact
            // "enabled-but-starved" failure mode to look for on a node that receives but never
            // forwards. Watching 0x5ECA distinguishes "host never posted a receive buffer" from
            // "wrong MAC / not 802.3".
            0x5ECA,  // RX NO-BUFFER DISCARD (pool enabled, freehead null) - host posted no rx buffer
            // ---- RX-POOL HOST-COMMAND HANDLERS (COSMOS-ETHERNET-LINK-CONTROL-FRAMES-2026-08-03 §2g) ----
            // The pool is HOST-fed: 0x67DA is the ENABLE command handler (idempotent - re-enable with
            // the same parameter is OK, a different one returns -17 and changes nothing), and 0x6CEE is
            // the POST-BUFFER handler for host command opcode 0x12 - the ONLY code that ever pushes a
            // node back onto rxpool_freehead ($188CA, at 0x6CFE inside it). Watching these answers the
            // open question from ND_EthernetII_LINK_FRAMES_AND_RXPOOL_HANDOFF_2026-08-04 §5.2: does the
            // 0x12 command reach the firmware at all, and does SINTRAN keep posting or stop? If 0x5ECA
            // fires while 0x6CEE has gone quiet, the host stopped replenishing; if 0x6CEE NEVER fires,
            // the command is being lost on the way in (our transport bug).
            0x67DA,  // RX-POOL ENABLE handler (host command; sets $188C6 count:=1 + parameter word)
            0x6CEE,  // POST-BUFFER handler (host opcode 0x12; pushes a node onto freehead $188CA)
            // ---- RX GATE PROGRESS (firmware dis 0x5D60..0x5E1C, verified 2026-07-24) ----
            // The three RCVCOMPLETE gates are sequential fall-throughs:
            //   0x5DF6 beq 0x5EF4  gate1: frame dst MAC (frame+0x30) must equal the firmware
            //                      station MAC at 0x1885E (unicast) OR promiscuous 0x18888!=0.
            //   0x5DFA (reached only if gate1 PASSED) tst $36 -> gate2 (802.3 length-framed).
            //   0x5E02 (reached only if gate2 PASSED) -> gate3 (pool count / freehead).
            //   0x5EF4  common gate-FAIL convergence (gate1/gate2/gate3-count all land here).
            // Watching the fall-through PCs pins EXACTLY how far a frame got before it died.
            0x5DFA,  // gate1 PASSED (dst MAC matched 0x1885E) -> now testing gate2
            0x5E02,  // gate2 PASSED (802.3) -> now testing gate3 (pool)
            0x5EF4,  // a gate FAILED -> discard (which one = one past the last "PASSED" line)
            // ---- RESET_ENTRY / PRKEY-PUBLISH window (PRKEY_INVESTIGATION_PROMPT_2026-07-27 §4.2) ----
            // The RE agent's execution breakpoints for the cold-start publication path. Watching
            // these pins EXACTLY which branch reset_entry takes and whether the publisher completes,
            // so the "did the firmware publish PRKEY?" question is answered from the PC trace alone.
            // reset_entry(0x1CFE): cmpi.l #0x55555555,(0x04BA) / bne cold. Warm branch -> 0x1D58 area.
            0x1CFE,  // reset_entry taken (68K left reset)
            0x1D26,  // about to test the warm-restart signature (0x04BA)
            0x1D58,  // COLD-branch target: bne TAKEN (0x04BA != 0x55555555) -> cold start (leads to publisher)
            0x1D9C,  // COLD path started (leads to the publisher)
            0x1DA0,  // jsr 0x1AD4 returned
            0x1DA6,  // about to jsr 0x1C6A (the datafield-table + PRKEY publisher)
            0x1C6A,  // publisher ENTERED
            0x1CF4,  // publisher reached the PRKEY store (move.w #0x5473,(0x0404))
            0x1DAA,  // PRKEY written OK -> clr warm sig (cold start succeeded)
            0x1DB0,  // STARTED := 1 (0x04C0)
            0x1DBC,  // monitor reply := 3 (0x040C) cold-start-done
        };

        // Human-readable labels for the reset-window PCs above, so the [68K-RESET] trace line
        // says WHAT each checkpoint means instead of a bare address. Kept as a parallel switch
        // (no allocation, no LINQ) matching the surrounding code style.
        private static string ResetPcLabel(uint pc)
        {
            switch (pc)
            {
                case 0x1CFE: return "reset_entry taken (68K left reset)";
                case 0x1D26: return "testing warm-restart signature @0x04BA (==0x55555555 ? warm : cold)";
                case 0x1D58: return "COLD-branch target (bne TAKEN: 0x04BA != 0x55555555) -> cold start, publisher will run. NOTE: RE prompt §4.2 mislabels this 'warm' - §3 correctly shows bne->0x1D58 is COLD";
                case 0x1D9C: return "COLD path started";
                case 0x1DA0: return "jsr 0x1AD4 returned";
                case 0x1DA6: return "about to call publisher 0x1C6A (datafield table + PRKEY)";
                case 0x1C6A: return "publisher ENTERED (0x1C6A)";
                case 0x1CF4: return "publisher at PRKEY store: move.w #0x5473,(0x0404)";
                case 0x1DAA: return "PRKEY WRITTEN OK -> clr warm sig (cold start succeeded)";
                case 0x1DB0: return "STARTED := 1 (0x04C0)";
                case 0x1DBC: return "monitor reply := 3 (0x040C) cold-start-done";
                default: return "reset-window PC";
            }
        }

        // [68K-SAMPLE] periodic PC sampler: is the firmware healthy-idle (cycling its main loop /
        // timer ISR waiting for a kick) or stuck (spinning / fault-looping)? Deduped + capped.
        private long _tick;
        private uint _lastSampledPc = 0xFFFFFFFF;
        private int _sampleCount;

        /// <summary>Reads a big-endian 16-bit word straight from card DRAM (raw, never traps).
        /// Used by the RX-gate instrumentation to peek the XMSG pool without routing through the
        /// 68K memory map (which can raise a bus-error trap on the emulation thread).</summary>
        private ushort RawDramWord(uint addr)
        {
            return (ushort)((_deviceRam.ReadZ(addr) << 8) | _deviceRam.ReadZ(addr + 1));
        }

        private void Watch68KPc()
        {
            if ((int)Logger.LogLevel.Device < (int)Logger.GetLogLevel()) return;
            uint pc = cpu.regs.PC;

            // periodic sample of where the 68K actually is
            if ((++_tick % 50000) == 0 && _sampleCount < 500 && pc != _lastSampledPc)
            {
                _lastSampledPc = pc;
                _sampleCount++;
                Logger.Log($"[68K-SAMPLE] tick={_tick} PC=0x{pc:X5} halt={halt} reset={reset}", Logger.LogLevel.Device);
            }

            if (pc == _lastWatchPc) return;   // still on the same instruction / no change
            _lastWatchPc = pc;

            // Range watch for the OPCOM/START handler region (0x1B00 dispatcher .. 0x1C60
            // subfunction bodies) - catches it even if the exact entry PC is skipped on an
            // off-by-one. Capped so a loop inside it can't flood.
            if (pc >= 0x1B00 && pc <= 0x1C60 && _opcomRegionHits < 60)
            {
                _opcomRegionHits++;
                Logger.Log($"[68K-OPCOM] PC=0x{pc:X4} (START/OPCOM handler region)", Logger.LogLevel.Device);
            }

            for (int i = 0; i < _pcWatch.Length; i++)
            {
                if (pc == _pcWatch[i])
                {
                    if (pc == 0x5C42)
                    {
                        // Dump the free XMSG receive-buffer pool state AT the moment RCVCOMPLETE runs.
                        // gate3 (0x5E02/0x5E18) discards the frame with no SCIP when this pool is empty.
                        // $188C6+0 = count word (tst.w at 0x5E02); +4 = free-list head (long).
                        // Read RAW card DRAM (like the mailbox tracer) - NOT memoryMap.ReadWord, which
                        // routes through the 68K memory map and can throw a bus-error trap on the
                        // emulation thread (it did: Cpu68KTrapException at $002188C6). Guarded so
                        // instrumentation can never perturb / crash the run.
                        try
                        {
                            ushort poolCount = RawDramWord(0x188C6);
                            uint head = ((uint)RawDramWord(0x188CA) << 16) | RawDramWord(0x188CC);
                            // Also dump the firmware STATION MAC at 0x1885E (what gate1 rechecks the
                            // frame dst against) + the promiscuous flag 0x18888 + the 802.3-mode flag
                            // 0x1888A. If the station MAC here is not the node's real MAC, gate1 drops
                            // every unicast frame even though the LANCE hardware filter accepted it.
                            byte s0 = _deviceRam.ReadZ(0x1885E), s1 = _deviceRam.ReadZ(0x1885F);
                            byte s2 = _deviceRam.ReadZ(0x18860), s3 = _deviceRam.ReadZ(0x18861);
                            byte s4 = _deviceRam.ReadZ(0x18862), s5 = _deviceRam.ReadZ(0x18863);
                            ushort promisc = RawDramWord(0x18888);
                            ushort mode8023 = RawDramWord(0x1888A);
                            Logger.Log($"[68K-RX] RCVCOMPLETE 0x5C42: pool $188C6 count={poolCount} freeHead=0x{head:X6}"
                                       + $" | stationMAC@1885E={s0:X2}:{s1:X2}:{s2:X2}:{s3:X2}:{s4:X2}:{s5:X2}"
                                       + $" promisc@18888=0x{promisc:X4} mode8023@1888A=0x{mode8023:X4}"
                                       + (head == 0 || poolCount == 0 ? "  <-- POOL EMPTY (gate3)" : ""),
                                       Logger.LogLevel.Device);
                        }
                        catch (Exception) { /* never let instrumentation perturb the emulation */ }
                    }
                    else if (pc == 0x6020)
                    {
                        Logger.Log("[68K-RX] DELIVERED: RCVCOMPLETE built a message -> jsr 0x134E6 (ND-100 ready-ring + SCIP)", Logger.LogLevel.Device);
                    }
                    else if (pc == 0x6034)
                    {
                        Logger.Log("[68K-RX] DISCARDED: RCVCOMPLETE dropped the frame (gate1 MAC / gate2 non-802.3 / gate3 no-rx-buffer) -> re-append ring, NO SCIP", Logger.LogLevel.Device);
                    }
                    else if (pc == 0x5DFA)
                    {
                        Logger.Log("[68K-RX] gate1 PASSED (dst MAC == station MAC 0x1885E) -> testing gate2 (802.3)", Logger.LogLevel.Device);
                    }
                    else if (pc == 0x5E02)
                    {
                        Logger.Log("[68K-RX] gate2 PASSED (802.3 length-framed) -> testing gate3 (rx pool)", Logger.LogLevel.Device);
                    }
                    else if (pc == 0x5EF4)
                    {
                        // Convergence of gate1/gate2/gate3-count failure. The last "gateN PASSED"
                        // line before this tells you which gate actually dropped the frame:
                        //   no "gate1 PASSED"                 -> gate1 (dst MAC != station MAC)
                        //   "gate1 PASSED" but no "gate2"     -> gate2 (not 802.3 length-framed)
                        //   "gate2 PASSED" then here          -> gate3 (pool count == 0)
                        Logger.Log("[68K-RX] GATE FAILED 0x5EF4 -> frame discarded (see the last 'gateN PASSED' line for which gate)", Logger.LogLevel.Device);
                    }
                    else if (pc == 0x5ECA)
                    {
                        // The specific "pool enabled but starved" discard: count!=0 passed gate3, but
                        // the free-list head is null because the ND-100 host (ENNS0) posted no receive
                        // buffer. If a node "receives but never forwards", THIS line firing (with
                        // count!=0, freeHead=0 in the RCVCOMPLETE dump above) is the smoking gun that
                        // the host-side receive-buffer POST (opcode 0x12) never ran / was lost.
                        Logger.Log("[68K-RX] NO-BUFFER DISCARD 0x5ECA: pool ENABLED (count!=0) but freeHead NULL - ND-100 host posted no rx buffer; miss counter bumped, NO SCIP", Logger.LogLevel.Device);
                    }
                    else if (pc == 0x67DA)
                    {
                        Logger.Log("[68K-RXPOOL] ENABLE handler 0x67DA entered (host command): sets pool count $188C6 := 1 - GATE3 opens", Logger.LogLevel.Device);
                    }
                    else if (pc == 0x6CEE)
                    {
                        // POST-BUFFER (host opcode 0x12) - the ONLY refill of the rx free pool. Dump the
                        // pool BEFORE the push so the log shows both the refill cadence and how deep the
                        // pool was when the host got around to it. Raw DRAM reads, same guard as 0x5C42.
                        try
                        {
                            ushort poolCount = RawDramWord(0x188C6);
                            uint head = ((uint)RawDramWord(0x188CA) << 16) | RawDramWord(0x188CC);
                            _postBufferCount++;
                            Logger.Log($"[68K-RXPOOL] POST-BUFFER 0x6CEE entered (host opcode 0x12, #{_postBufferCount}): pool BEFORE push count={poolCount} freeHead=0x{head:X6}"
                                       + (head == 0 ? "  <-- was STARVED, this post revives rx" : ""),
                                       Logger.LogLevel.Device);
                        }
                        catch (Exception) { /* never let instrumentation perturb the emulation */ }
                    }
                    else if (pc >= 0x1C6A && pc <= 0x1DBC)
                    {
                        // RESET_ENTRY / PRKEY-publish window - label the checkpoint (see ResetPcLabel).
                        Logger.Log($"[68K-RESET] PC=0x{pc:X4}  {ResetPcLabel(pc)}", Logger.LogLevel.Device);
                    }
                    else
                    {
                        Logger.Log($"[68K-PC] entered 0x{pc:X4}  (firmware message/superkick path)", Logger.LogLevel.Device);
                    }
                    break;
                }
            }
        }
        private int _opcomRegionHits;

        // Running count of host POST-BUFFER (opcode 0x12) commands seen at the firmware handler
        // 0x6CEE - lets the [68K-RXPOOL] log show refill cadence without external counting.
        private int _postBufferCount;

        void DumpRamToFile()
        {
            try
            {

                byte[] myCopy = new byte[_deviceRam.Length];
                for (uint i = 0; i < _deviceRam.Length; i++)
                {
                    myCopy[i] = _deviceRam.ReadZ(i);
                }


                // Write to file, but do not overwrite existing file
                string directoryPath = @"D:\ND\ETHII\";
                string fileName = $"RAM_{cpu.regs.PC:X8}.BIN";
                string fullPath = Path.Combine(directoryPath, fileName);

                int count = 1;

                while (File.Exists(fullPath))

                {
                    string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(fileName);
                    string extension = Path.GetExtension(fileName);
                    string newFileName = $"{fileNameWithoutExtension}_{count}{extension}";
                    fullPath = Path.Combine(directoryPath, newFileName);
                    count++;
                }

                File.WriteAllBytes(fullPath, myCopy);
            }
            catch (Exception ex)
            {
                Logger.Log($"DumpRamToFile failed: {ex.Message}", Logger.LogLevel.Error);
                Debug.Assert(false, ex.Message);
            }

        }

        void LogResetVector()
        {
            byte[] myCopy = new byte[4];
            for (uint i = 0; i < 4; i++)
            {
                myCopy[i] = _deviceRam.ReadZ(i);
            }

            int address = 0;
            for (int i = 0; i < 4; i++)
            {
                address = address << 8;
                address |= myCopy[i];
            }
            Log($"RESET. Vector = {address:X8}");

            // ---- PRKEY_INVESTIGATION_PROMPT_2026-07-27 H1 snapshot ----------------------------
            // The RE agent's primary hypothesis: reset_entry (68K 0x1CFE) reads the warm-restart
            // signature at DRAM long 0x04BA; if it still holds 0x55555555 at power-on the firmware
            // takes the warm branch and NEVER writes PRKEY (0x0404) / STARTED (0x04C0) / reply
            // code 3 (0x040C). Capture the deciding cells at the reset falling edge (i.e. right
            // before the 68K executes its reset vector) so the outcome (warm vs cold) is provable
            // from the Device log without a live debugger.
            uint warmSig = (uint)((_deviceRam.ReadZ(0x04BA) << 24) | (_deviceRam.ReadZ(0x04BB) << 16)
                                | (_deviceRam.ReadZ(0x04BC) << 8) | _deviceRam.ReadZ(0x04BD));
            int prkey = (_deviceRam.ReadZ(0x0404) << 8) | _deviceRam.ReadZ(0x0405);   // expect 0x5473 once alive
            int started = (_deviceRam.ReadZ(0x04C0) << 8) | _deviceRam.ReadZ(0x04C1); // expect 1 after cold start
            int reply = (_deviceRam.ReadZ(0x040C) << 8) | _deviceRam.ReadZ(0x040D);   // 3=cold done, 4=warm taken
            int restartCnt = (_deviceRam.ReadZ(0x04BE) << 8) | _deviceRam.ReadZ(0x04BF); // ++ proves warm path ran
            Log($"[H1-SNAPSHOT] pre-reset 0x04BA(warmSig)={warmSig:X8} 0x0404(PRKEY)={prkey:X4} "
              + $"0x04C0(STARTED)={started:X4} 0x040C(reply)={reply:X4} 0x04BE(restartCnt)={restartCnt:X4} "
              + $"-> {(warmSig == 0x55555555 ? "WARM-BRANCH PREDICTED (never writes PRKEY)" : "cold-start eligible")}");

            // We have all the code we need, so we dont dump anymore. Ronny 07.07.2026
            //DumpRamToFile();
        }

        // ---- Differential trace (nd100x port, docs/ethernet-port/TRACE-FORMAT.md) ----
        private EthIITrace? _trace;
        private bool _traceIntLast;
        private long _traceTick;   // Clock() calls since creation; _tick only counts when Device logging is on

        /// <summary>
        /// Attach (or detach with null) a differential trace writer. Off by default.
        /// </summary>
        public EthIITrace? Trace
        {
            get => _trace;
            set
            {
                _trace = value;
                if (value != null)
                {
                    value.Tick = () => _traceTick;
                }
                if (memoryMap != null)
                {
                    memoryMap.Trace = value;
                }
            }
        }

        /// <summary>Set or clear a 68000 interrupt level, recording it in the trace.</summary>
        private void CpuSetIrq(byte level, bool state)
        {
            _trace?.M68k("IRQ", $"lvl={level:x} on={(state ? 1 : 0)}");
            cpu.InterruptControllerSetInterrupt(level, state);
        }

        override public void Reset()
        {
            // Clear all
            interruptEnabled = false;
            ND_interrupt = false;
            startOpcom = false;
            powerLow = false;
            disableCheckBit = false;
            memoryMap?.SetCheckBitOff(false);
            scipPending = false; // Master Clear drops the latched SCIP interrupt
            _firstBusErrorOccurred = false; // Reset memory probe flag


            // Set initial state
            reset = true;
            halt = true;

            // Reset hardware
            memoryMap?.Reset();

            Logger.Log("Ethernet II controller reset", Logger.LogLevel.Device);
        }

        // Control Register
        bool interruptEnabled = false;

        /// <summary>
        /// Short-lived pending SCIP interrupt. Set by a SCIP write from the 68000 while
        /// interruptEnabled is false; consumed (delivered or flushed) by the NEXT
        /// control-word write, and also cleared by IDENT and controller reset.
        /// Closes the ENNS0 startup race (firmware doorbell fires just before the
        /// SINTRAN PIOC driver enables interrupts) without leaking stale doorbells
        /// across TPE ETHERNET-TWO diagnostic tests (an indefinite latch regressed
        /// tests 12/24/25/26). Real-HW flip-flop semantics unverified (ND-12.055.1
        /// documents status bit 2 but not the clear conditions).
        /// </summary>
        bool scipPending = false;

        // Last decoded STATUS/CONTROL words logged - used to coalesce the [ETH-STATUS] /
        // [ETH-CONTROL] beautiful trace so a polling driver does not flood the log. -1 =
        // nothing logged yet (forces the first read/write to emit).
        int _lastStatusLogged = -1;
        int _lastControlLogged = -1;

        // ---- [BIT2] ordering instrumentation --------------------------------------------
        // A single global monotonic sequence stamps three events so their interleaving is
        // visible in ONE capture: SCIP sets STATUS bit 2 (INT12), every STATUS read (with
        // its bit2 value), and IDENT clears bit 2. Consecutive bit2=0 reads coalesce into
        // "(+N more)"; a bit2=1 read is NEVER coalesced (that transition is the whole point).
        // NOTE: the ENNS0 START-NETWORK-SERVER gate turned out to be the PIOC readiness cell
        // (PRKEY, see [PRKEY] below), NOT STATUS bit 2 - this trace CONFIRMS that negative and
        // still matters for the later kick/mailbox INT12 traffic.
        int _bit2Seq = 0;
        bool _bit2ZeroActive = false;   // currently inside a coalesced run of bit2=0 reads
        int _bit2ZeroRun = 0;           // count of SUPPRESSED bit2=0 reads in the current run

        /// <summary>Flush a pending coalesced run of bit2=0 STATUS reads (before any new [BIT2] event).</summary>
        private void Bit2FlushZeroRun()
        {
            if (_bit2ZeroActive)
            {
                if (_bit2ZeroRun > 0)
                    Logger.Log($"[BIT2] (+{_bit2ZeroRun} more bit2=0 STATUS reads)", Logger.LogLevel.Device);
                _bit2ZeroActive = false;
                _bit2ZeroRun = 0;
            }
        }

        /// <summary>
        /// Interrupt to ETH MFP controller
        /// </summary>
        bool ND_interrupt = false;
        bool previousND_interrupt = false;  // Track previous state for edge detection

        bool startOpcom = false;
        bool previousStartOpcom = false;  // Track previous state for edge detection
        bool reset = true;  // Start in reset state like real hardware
        bool previousReset = true;  // Track previous reset state for edge detection
        bool halt = true;   // Start halted like real hardware
        bool powerLow = false;
        bool previousPowerLow = false;  // Track previous state for edge detection (C-5)
        bool disableCheckBit = false;

        // Status Register, select memory bank
        ushort memoryBank;




        override public ushort Read(int address)
        {
            Register r = (Register)address;
            ushort value = 0;

            switch (r)
            {
                case Register.ReadDataRegister: //TODO: COmpare with Ethernet HW schematics, we need to find out what this is - used by SINTRAN when trying to load the ND-100 driver (rt enns0)
                                                //value = 0xFF;

                // Could read data from communication block ??
                //value = memoryMap.ReadWord(0x440); // Read status from comm block
                //Logger.Log($"Read data: 0x{value:X4}", Logger.LogLevel.Device);

                //break;

                // for now, return the StatusRegister value
                case Register.ReadStatusRegister:
                    //DumpRamToFile();

                    // Bit 15-8 = Bank Number
                    value = (ushort)(value | memoryBank << 8);
                    // Bit 6    = Memory is 512Kbytes (always zero!)

                    // Bit 5    = Halt
                    if (halt)
                        value |= 1 << 5;

                    //  Bit 4   = Reset Active
                    if (reset)
                        value |= 1 << 4;

                    // Bit 2    = Interrupt set for ND-100 on level 12
                    // NOTE: deliberately NOT OR-ing in scipPending here. An earlier attempt
                    // exposed the pending latch in bit 2; the TPE ETHERNET-TWO diagnostic
                    // then failed tests 12/24/25/26 (stale pending desynced its status
                    // polling). Real-HW latch visibility in bit 2 is unverified.
                    if (InterruptBits.BIT(InterruptLevel))
                        value |= 1 << 2;


                    // Bit 0    = Interrupt Enabled onto ND-100 bus
                    if (interruptEnabled)
                        value |= 1 << 0;

                    // Beautiful, COALESCED STATUS trace: the SINTRAN PIOCM driver polls this
                    // register hundreds of times (the 142x $1001 burst), so log a decoded line
                    // ONLY when the value actually changes. This surfaces STATUS bit 2 (INT12)
                    // transitions - the "server ready" edge - without flooding.
                    if (value != _lastStatusLogged && (int)Logger.LogLevel.Device >= (int)Logger.GetLogLevel())
                    {
                        Logger.Log($"[ETH-STATUS] {EthDecode.DescribeStatus(value)}", Logger.LogLevel.Device);
                        _lastStatusLogged = value;
                    }

                    // [BIT2] ordering: log every STATUS read, coalescing consecutive bit2=0
                    // polls; a bit2=1 read is never coalesced. Shows whether the PIOCM driver
                    // ever reads STATUS while bit 2 is set (it does NOT during the start gate -
                    // that gate is the PRKEY cell, not STATUS bit 2).
                    if ((int)Logger.LogLevel.Device >= (int)Logger.GetLogLevel())
                    {
                        if ((value & (1 << 2)) != 0)
                        {
                            Bit2FlushZeroRun();
                            Logger.Log($"[BIT2] #{++_bit2Seq} STATUS read = 0x{value:X4} bit2=1", Logger.LogLevel.Device);
                        }
                        else if (!_bit2ZeroActive)
                        {
                            Logger.Log($"[BIT2] #{++_bit2Seq} STATUS read = 0x{value:X4} bit2=0 (poll)", Logger.LogLevel.Device);
                            _bit2ZeroActive = true;
                            _bit2ZeroRun = 0;
                        }
                        else
                        {
                            _bit2ZeroRun++;
                        }
                    }

#if DEBUG_DETAIL_PLUS_DESCRIPTION
                    string statusDescription = "";

                    if ((value & 1 << 0) != 0) statusDescription += "[Interrupt Enabled onto ND-100 bus] ";
                    if ((value & 1 << 2) != 0) statusDescription += "[Interrupt set for ND-100 on level 12] ";
                    if ((value & 1 << 4) != 0) statusDescription += "[Reset Active] ";
                    if ((value & 1 << 5) != 0) statusDescription += "[Halt] ";
                    if ((value & 1 << 6) != 0) statusDescription += "[Memory is 512Kbytes] ";
                    if ((value & 1 << 8) != 0) statusDescription += $"[Bank number {memoryBank}] ";

                    Log($"Load ReadStatus = {statusDescription}");
#endif

                    break;
            }
#if DEBUG_DETAIL
            Log($"Read from {r} value {Numeric.Num2Str(value)}");
#endif
            _trace?.Nd("IOX_R", $"reg={address:x} val={value:x}");
            return value;

        }
        override public void Write(int address, ushort value)
        {
            _trace?.Nd("IOX_W", $"reg={address:x} val={value:x}");
            Register r = (Register)address;

#if DEBUG_DETAIL
            Log($" Write to {r} value {Numeric.Num2Str(value)}");
#endif
            switch (r)
            {
                case Register.WriteDataBuffer:

                //break;
                // Write to DataBuffer goes to Control Word also, so fall through to Control Word
                case Register.WriteControlWord:
                    /*
					 *	Bit 0: Enable SCIP interrupt
						Bit 1: Not used
						Bit 2: ND Interrupt (Set interrupt on MFR from ND)
						Bit 3: Start OPCOM
						Bit 4: Reset
					    Bit 5: Halt
						Bit 6: Power low
					    bit 7: Not used
					    Bit 8: Disable check bit
						Bits 9-15: Not used
					*/

#if DEBUG_DETAIL_PLUS_DESCRIPTION
                    string controlWordDescription = "";

                    if ((value & 1 << 0) != 0) controlWordDescription += "[Enable interrupt] ";
                    if ((value & 1 << 2) != 0) controlWordDescription += "[ND Interrupt] ";
                    if ((value & 1 << 3) != 0) controlWordDescription += "[Start OPCOM] ";
                    if ((value & 1 << 4) != 0) controlWordDescription += "[Reset] ";
                    if ((value & 1 << 5) != 0) controlWordDescription += "[Halt] ";
                    if ((value & 1 << 6) != 0) controlWordDescription += "[Power low] ";
                    if ((value & 1 << 8) != 0) controlWordDescription += "[Disable check bit] ";

                    Log($"Load ControlWord = {controlWordDescription}");
#endif

                    // Beautiful, COALESCED CONTROL trace: log a decoded line only when the
                    // written control word changes (the driver rewrites the same word while
                    // spinning). Shows the ND-100 -> card doorbells (ND Interrupt / OPCOM /
                    // Enable-SCIP) in plain language.
                    if (value != _lastControlLogged && (int)Logger.LogLevel.Device >= (int)Logger.GetLogLevel())
                    {
                        Logger.Log($"[ETH-CONTROL] {EthDecode.DescribeControl(value)}", Logger.LogLevel.Device);
                        _lastControlLogged = value;
                    }

                    interruptEnabled = (value & 1 << 0) != 0; //1

                    // Save previous states for edge detection
                    previousND_interrupt = ND_interrupt;
                    previousStartOpcom = startOpcom;
                    previousReset = reset;
                    previousPowerLow = powerLow;

                    ND_interrupt = (value & 1 << 2) != 0;
                    startOpcom = (value & 1 << 3) != 0;
                    reset = ((value & 1 << 4) != 0);
                    halt = (value & 1 << 5) != 0;
                    powerLow = (value & 1 << 6) != 0;
                    disableCheckBit = (value & 1 << 8) != 0;
                    memoryMap.SetCheckBitOff(disableCheckBit);

                    // M7 (schematic, EthII netlist S3 E1-2): the SCIP doorbell latch is the
                    // RFT flip-flop (ALS74 @1B). RFT is cleared ONLY by IDENT-answer or the
                    // Delayed/Master Clear (both via CLINT0) - a control-word write does NOT
                    // touch it, for ANY value of bit 0. The ND-100-visible interrupt is
                    // BINT12 = RFT AND RIE (= status bit 2), so:
                    //   - RIE (bit 0) set with RFT latched  -> assert INT12
                    //   - RIE cleared with RFT still latched -> INT12 deasserts, latch RETAINED
                    //   - re-enabling RIE later re-asserts INT12 from the still-latched RFT
                    // The old model FLUSHED scipPending on every control write (dropping a
                    // doorbell that arrived while interrupts were momentarily disabled). That
                    // was masking the real per-FF semantics now confirmed by A9 (IDENT clears
                    // BOTH FFs). scipPending is therefore intentionally NOT cleared here -
                    // only IDENT() and Master Clear/reset clear it.
                    if (scipPending)
                    {
                        if (interruptEnabled)
                        {
                            if (!InterruptBits.BIT(InterruptLevel))
                            {
                                SetInterruptBit(true);
                                if ((int)Logger.LogLevel.Device >= (int)Logger.GetLogLevel())
                                {
                                    Bit2FlushZeroRun();
                                    Logger.Log($"[BIT2] #{++_bit2Seq} SET by pending-SCIP delivery on interrupt-enable (InterruptBits=0x{InterruptBits:X4})", Logger.LogLevel.Device);
                                }
                                Logger.Log($"Pending SCIP interrupt delivered on interrupt enable (Level={InterruptLevel})", Logger.LogLevel.Device);
                            }
                        }
                        else
                        {
                            // RIE=0: BINT12 = RFT AND RIE = 0, so drop the ND-100 interrupt
                            // line, but RETAIN the RFT latch (scipPending) for a later enable.
                            if (InterruptBits.BIT(InterruptLevel))
                            {
                                SetInterruptBit(false);
                                if ((int)Logger.LogLevel.Device >= (int)Logger.GetLogLevel())
                                {
                                    Bit2FlushZeroRun();
                                    Logger.Log($"[BIT2] #{++_bit2Seq} CLEARED by RIE=0 (RFT retained, InterruptBits=0x{InterruptBits:X4})", Logger.LogLevel.Device);
                                }
                            }
                            Logger.Log("SCIP doorbell masked by RIE=0 (RFT latch retained; cleared only by IDENT/Master Clear)", Logger.LogLevel.Device);
                        }
                        // NOTE (M7): scipPending intentionally NOT cleared - RFT persists across
                        // control writes; cleared by IDENT() / Master Clear only.
                    }

                    // Handle reset transitions - 68000 reads vectors when COMING OUT of reset
                    // (when reset goes from TRUE to FALSE), not when going into reset
                    if (reset && !previousReset)
                    {
                        // Rising edge: entering reset state - reset the memory map
                        memoryMap.Reset();
                        // Master Clear semantics: card reset drops any pending local I/O
                        // activity, including the latched SCIP doorbell (ND-12.055.1 page 44)
                        scipPending = false;
                        Logger.Log("68000 entering reset state", Logger.LogLevel.Device);
                    }
                    else if (!reset && previousReset)
                    {
                        // Falling edge: coming OUT of reset - NOW read vectors and start CPU
                        // IMPORTANT: Dump RAM BEFORE CPU starts - captures test code loaded by ND-100
                        LogResetVector();

                        // MFP init: the PRODUCTION ENCOS firmware programs the MFP itself in
                        // init_mfp_registers (68K 0x396A, called from reset_entry at 0x1DA0):
                        // it writes VR=0x40, IERA/IERB, IMRA/IMRB and starts Timer C (RTC).
                        // That runs on cold boot, so no host-side priming is needed here.
                        // (The old note referenced 0x25F0 - that is the DIAGNOSTIC firmware's
                        // address, not this image; InitializeMFPFromFirmware is a disabled no-op.)
                        memoryMap.InitializeMFPFromFirmware();

                        _trace?.M68k("RESET", ""); cpu.SetIrqFlag(IrqType.RESET);
                        Logger.Log("68000 coming out of reset - reading vectors", Logger.LogLevel.Device);
                    }

                    // M2 (schematic, supersedes the earlier A4 held-level model): control
                    // bit 2 (ND interrupt) is NCINT0 = NAND(BND02, OCW-strobe) via gate 8H.
                    // It is a per-write STROBE, not a stored level: I6 pulses LOW for the
                    // duration of the control-word write strobe, then returns HIGH. Every
                    // control write with bit 2 = 1 therefore delivers a fresh falling edge to
                    // the MFP GPIP I6 (active-low, vector 116B/0x4E).
                    //
                    // The old A4 model held GPIO_6 = !ND_interrupt between writes. That lost
                    // back-to-back doorbells: a second write with bit2=1 and no intervening
                    // bit2=0 produced no new edge, and firmware polling GPDR between writes
                    // read a stuck-active pin. gpio_input() only latches on a state CHANGE to
                    // the active (AER) edge, so pulsing LOW-then-HIGH from a HIGH rest state
                    // latches exactly one interrupt per strobe and re-arms for the next.
                    if (ND_interrupt)
                    {
                        // Falling edge (active) then release: LOW latches the MFP interrupt,
                        // HIGH re-arms so the next doorbell is also seen.
                        memoryMap.MFP.GPIO_6 = false;  // /NCINT active pulse (LOW)
                        memoryMap.MFP.GPIO_6 = true;   // strobe returns inactive (HIGH)
                        Logger.Log("ND-100 → 68000: GPIP I6 strobe (ND interrupt, vector 0x4E)", Logger.LogLevel.Device);
                        // Grouped decoded "mail" dump: the ND-100 just rang the firmware doorbell.
                        memoryMap.MailboxTracer?.FlushHostToCard("ND-INT / GPIP I6");
                    }
                    else
                    {
                        // No doorbell this write: keep I6 inactive (HIGH) so the next bit2=1
                        // write is a real falling edge.
                        memoryMap.MFP.GPIO_6 = true;   // /NCINT inactive (HIGH)
                    }

                    // M4 (schematic, gate 5F -> PAL 455-02): control bit 6 is PLOWE, a
                    // power-low ENABLE (a stored level in LS175 @86), NOT a direct NMI
                    // trigger. The level-7 NMI asserts on PLOW0 = PLOWE1 AND MCL1 - only when
                    // the ND-100 ALSO asserts Master Clear (BMCL) during a real power-fail.
                    // So storing the enable on bit 6 must NOT fire the NMI here: the old
                    // immediate SetInterrupt(7) spuriously NMI'd the 68000 whenever a driver
                    // set bit 6 as an init-time enable.
                    // NOTE: the real power-fail delivery (NMI when BMCL pulses with PLOWE set)
                    // is left unmodeled - this emulator does not surface a BMCL pulse distinct
                    // from the control-bit-4 reset, and firing the NMI from Reset() would
                    // pre-empt its own ISR. Needs a SINTRAN power-fail trace before wiring
                    // (report M4, LOW-MED). `powerLow` now simply holds the PLOWE enable level.
                    if (powerLow && !previousPowerLow)
                    {
                        Logger.Log("ND-100 → 68000: power-low ENABLE (PLOWE) set on bit 6 (NMI armed, fires on Master Clear)", Logger.LogLevel.Device);
                    }

                    // M3 (schematic, EthII netlist S1 A5): the OPCOM FF (LS74 @7F) is CLOCKED
                    // by gate 7E = BND031 AND OCW1 - i.e. EVERY control write with bit 3 = 1
                    // sets the FF, not just the 0->1 edge. After a level-6 IACK cleared it
                    // (CLROPCOM0), the very next write with bit 3 still = 1 re-sets it even
                    // though the bit never returned to 0. So trigger on every write with bit3=1;
                    // the FF + level-6 IACK-clear (HandleOPCOMInterruptAck) already dedup a
                    // held-high level. previousStartOpcom is kept only to label the first edge.
                    if (startOpcom)
                    {
                        memoryMap.InterruptControllerSetInterrupt(6, true);
                        if (!previousStartOpcom)
                            Logger.Log("ND-100 → 68000: OPCOM level 6 autovector triggered", Logger.LogLevel.Device);
                        else
                            Logger.Log("ND-100 → 68000: OPCOM level 6 re-clocked (bit3 held)", Logger.LogLevel.Device);
                        // Grouped decoded "mail" dump: OPCOM is the other host->card doorbell.
                        memoryMap.MailboxTracer?.FlushHostToCard("OPCOM level 6");
                    }

                    // Handle halt/run control
                    if (!halt && !reset)
                    {
                        // CPU should start running
                        cpu.EnableInterrupts(true);
                        Logger.Log("68000 CPU started", Logger.LogLevel.Device);
                    }
                    else
                    {
                        cpu.EnableInterrupts(false);
                        Logger.Log("68000 CPU halted", Logger.LogLevel.Device);
                    }


                    break;
            }
        }

        /// <summary>The card's side of the host network (RetroIO backends through the shared
        /// <see cref="RetroCore.Buses.NDBus.Network.LanceHostLink"/>), or null until
        /// <see cref="AttachNetwork(string, out string)"/> is first called.</summary>
        private RetroCore.Buses.NDBus.Network.LanceHostLink? _hostLink;

        /// <summary>Shortest frame a real Ethernet segment delivers, without the 4-byte FCS.
        /// A software adapter (loopback, TAP, virtual switch) hands over the unpadded frame;
        /// the shared host path pads it to this length before the LANCE sees it
        /// (<see cref="RetroCore.Machines.Base.Network.EthernetManager.MinEthernetFrameBytes"/>).</summary>
        public const int MinEthernetFrameBytes = RetroCore.Machines.Base.Network.EthernetManager.MinEthernetFrameBytes;

        /// <summary>Number of received frames the shared host path padded up to <see cref="MinEthernetFrameBytes"/>.
        /// Shown by <c>net status</c>; a non-zero count means the segment is a software adapter.</summary>
        public long RuntFramesPadded => _hostLink?.RuntFramesPadded ?? 0;


        // Controller-level Ethernet statistics (updated from the LANCE transmit/receive events
        // in InitializeCPU, independent of any network backend). Interlocked - RX may be a
        // capture-thread callback.
        private long _txPackets;
        private long _txBytes;
        private long _rxPackets;
        private long _rxBytes;

        /// <summary>Total frames the controller has TRANSMITTED since power-on.</summary>
        public long TxPackets => System.Threading.Interlocked.Read(ref _txPackets);
        /// <summary>Total bytes the controller has TRANSMITTED since power-on (frame lengths, no FCS).</summary>
        public long TxBytes => System.Threading.Interlocked.Read(ref _txBytes);
        /// <summary>Total frames the controller has RECEIVED (injected into the LANCE) since power-on.</summary>
        public long RxPackets => System.Threading.Interlocked.Read(ref _rxPackets);
        /// <summary>Total bytes the controller has RECEIVED since power-on (frame lengths, no FCS).</summary>
        public long RxBytes => System.Threading.Interlocked.Read(ref _rxBytes);

        // ── Recent-frame capture (for `net dump`) ──
        // A small combined ring of the most recent TX and RX frames in chronological order, so a
        // received frame can be correlated with any SINTRAN response that follows it.
        private readonly object _frameLogLock = new object();
        private readonly FrameLogEntry[] _frameLog = new FrameLogEntry[512];
        private int _frameLogPos;
        private long _frameSeqCounter;

        private struct FrameLogEntry
        {
            public bool IsTx;
            public long Seq;
            public byte[] Bytes;
        }

        /// <summary>Records a copy of a frame (TX or RX) into the recent-frame ring. Thread-safe -
        /// RX arrives on a backend capture thread, TX on the emulation thread.</summary>
        private void CaptureFrame(bool isTx, byte[] data, int length)
        {
            byte[] copy = new byte[length];
            Array.Copy(data, copy, length);
            lock (_frameLogLock)
            {
                _frameLog[_frameLogPos].IsTx = isTx;
                _frameLog[_frameLogPos].Seq = ++_frameSeqCounter;
                _frameLog[_frameLogPos].Bytes = copy;
                _frameLogPos = (_frameLogPos + 1) % _frameLog.Length;
            }
        }

        /// <summary>
        /// Returns up to <paramref name="n"/> most recent frames in chronological order (oldest
        /// first), each as (IsTx, Seq, Bytes). TX = frames the card sent; RX = frames received /
        /// forwarded up. Used by the `net dump` command.
        /// </summary>
        public System.Collections.Generic.List<(bool IsTx, long Seq, byte[] Bytes)> GetRecentFrames(int n)
        {
            var all = new System.Collections.Generic.List<(bool IsTx, long Seq, byte[] Bytes)>();
            lock (_frameLogLock)
            {
                for (int i = 0; i < _frameLog.Length; i++)
                    if (_frameLog[i].Bytes != null)
                        all.Add((_frameLog[i].IsTx, _frameLog[i].Seq, _frameLog[i].Bytes));
            }
            all.Sort((a, b) => a.Seq.CompareTo(b.Seq));
            if (n > 0 && all.Count > n)
                all = all.GetRange(all.Count - n, n);
            return all;
        }

        /// <summary>
        /// Bridges the card's LANCE onto the host network so its Ethernet frames leave the
        /// emulator (and inbound frames arrive), turning a self-contained card into a real
        /// network node. The card is otherwise unchanged: SINTRAN still drives it through the
        /// mailbox/register protocol; only the LANCE's wire side is now connected.
        /// <para>
        /// The host side is the shared one every machine uses
        /// (<see cref="RetroCore.Buses.NDBus.Network.LanceHostLink"/>: RetroIO's backends plus the
        /// shared manager). It pads short received frames to 60 bytes, the pcap backend drops the
        /// card's own frames a capture echoes back and repairs checksums a host NIC left
        /// unfinished; the card does none of that itself, so nothing is done twice. Received
        /// frames reach the LANCE from <see cref="Clock"/>, on the emulation thread.
        /// </para>
        /// A second call replaces and stops the previous backend.
        /// </summary>
        /// <param name="spec">The <c>--net=</c> value: <see cref="RetroCore.Buses.NDBus.Network.LanceHostLink.SpecHelp"/>.</param>
        /// <param name="message">What happened, for the console.</param>
        /// <returns>True when a backend is attached and started.</returns>
        public bool AttachNetwork(string spec, out string message)
        {
            bool ok = HostLink.Attach(spec, out message);
            Logger.Log("NDBusEthernetII: " + message, ok ? Logger.LogLevel.Device : Logger.LogLevel.Error);
            return ok;
        }

        /// <summary>
        /// Attaches a backend made by the caller (a test's fake, an in-process segment) through
        /// the same shared host path as <see cref="AttachNetwork(string, out string)"/>.
        /// </summary>
        /// <param name="backend">The backend; it is started here.</param>
        /// <param name="name">Name shown by <c>net status</c>.</param>
        /// <returns>True when the backend started.</returns>
        public bool AttachNetwork(RetroIO.Network.Ethernet.IEthernetBackend backend, string name)
        {
            bool ok = HostLink.Attach(backend, name, out string message);
            Logger.Log("NDBusEthernetII: " + message, ok ? Logger.LogLevel.Device : Logger.LogLevel.Error);
            return ok;
        }

        /// <summary>Stops and detaches the host network backend (card returns to self-contained).</summary>
        public void DetachNetwork()
        {
            if (_hostLink != null && _hostLink.Backend != null)
            {
                _hostLink.Detach();
                Logger.Log("NDBusEthernetII network detached", Logger.LogLevel.Device);
            }
        }

        /// <summary>
        /// Hands every frame the backend has queued to the LANCE now, on the calling thread.
        /// <see cref="Clock"/> already does this every
        /// <see cref="RetroCore.Buses.NDBus.Network.LanceHostLink.PollIntervalClocks"/> clocks; tests
        /// that do not clock the card call it directly. Emulation thread only.
        /// </summary>
        public void PollNetwork()
        {
            _hostLink?.Poll();
        }

        /// <summary>The attached backend's description, or null when the card is not networked.</summary>
        public string? NetworkDescription => _hostLink?.Backend == null ? null : _hostLink.Description;

        /// <summary>Port forwards on the built-in NAT, the same text as the hosts' net.forward
        /// (list, add RULE, remove RULE, or a bare RULE such as tcp 2323 23); see LanceHostLink.Forward.</summary>
        public bool ForwardNetwork(string? text, out string[] lines) => HostLink.Forward(text, out lines);

        /// <summary>True when a host network backend is attached and running.</summary>
        public bool NetworkActive => _hostLink?.IsActive == true;

        /// <summary>The card's own network connection, for the machine's list of network cards.</summary>
        public RetroCore.Machines.Base.Network.EthernetConnection NetworkConnection => HostLink.Connection;

        /// <summary>The card's host-network link, made on first use.</summary>
        private RetroCore.Buses.NDBus.Network.LanceHostLink HostLink =>
            _hostLink ??= new RetroCore.Buses.NDBus.Network.LanceHostLink(MemoryName, memoryMap.Lance);

        private bool ResetComplete(int param)
        {
            reset = false;
            //halt = false;

            //startOpcom = true;

            //interruptEnabled = false;

            //SetInterruptStatus(false);
            return false;

        }

        internal override ushort IDENT(ushort level)
        {
            Logger.Log($"EthII IDENT called for level {level}! InterruptBits=0x{InterruptBits:X4}, interruptEnabled={interruptEnabled}", Logger.LogLevel.Device);
            // NOTE 2026-07-08: schematic review A1 argues IDENT/CLINT should clear ONLY the RFT
            // latch (scipPending), NOT the RIE enable (interruptEnabled). Tried that as "C-1"
            // and it broadly REGRESSED TPE (tests 5,6,7,8,11: "Unexpected error in KICK FROM
            // PIOC") - interrupts the enable-drop had been masking now fire. Per the review this
            // must be done together with A2/A3 (RFT latch + status bit 2) and may still diverge
            // from the diagnostic. Reverted to the working behavior; revisit the RFT/RIE
            // flip-flop model as one holistic change. See ND_EthernetII_Fix_Plan.md C-1/C-2/C-3.
            // [BIT2] ordering: IDENT on level 12 clears the INT12 latch. Logged so the
            // set -> poll -> clear interleaving is visible in one capture.
            if (level == 12 && (int)Logger.LogLevel.Device >= (int)Logger.GetLogLevel())
            {
                Bit2FlushZeroRun();
                Logger.Log($"[BIT2] #{++_bit2Seq} CLEARED by IDENT (level {level})", Logger.LogLevel.Device);
            }

            interruptEnabled = false;
            scipPending = false; // IDENT acknowledges - clear the latched SCIP flip-flop
            ushort identCode = base.IDENT(level);
            _trace?.Nd("IDENT", $"lvl={level:x} code={identCode:x}");
            return identCode;
        }

        #region IDisposable

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                if (disposing)
                {
                    // Stop the host network backend (closes pcap capture / TCP socket + threads).
                    _hostLink?.Detach();

                    // Unsubscribe events to prevent memory leaks
                    if (memoryMap is not null)
                    {
                        memoryMap.OnNDInterrupt -= MemoryMap_OnNDInterrupt;
                        memoryMap.OnTriggerInterrupt -= MemoryMap_OnTriggerInterrupt;
                    }

                    if (cpu is not null)
                    {
                        cpu.OnInterruptAck -= Cpu_OnInterruptAck;
                    }
                }

                _disposed = true;
            }
        }

        #endregion

        #region Nested Types

        /// <summary>
        /// RAM subclass that logs writes from the ND-100 side (physical memory bus).
        /// The 68000 writes are already logged via NDEthernetMemory.LogBlockAccess.
        /// This class detects ND-100 writes by checking a suppress flag that the 68000
        /// memory path sets around its own accesses.
        /// </summary>
        internal class InstrumentedRAM : RAM, IMemoryDevice
        {
            private readonly Dictionary<uint, string> _mailboxNames;

            /// <summary>
            /// Set to true by NDEthernetMemory during 68000 RAM access to suppress
            /// double-logging. When false, any Write/Read is from the ND-100 side.
            /// </summary>
            internal bool Suppress68KLogging;

            // The parity DRAMs (16G and 16H, ND-324534 print G, sheet 4) hold one bit for each byte.
            // Here a byte is marked when its stored bit does not fit its data; the bit itself follows
            // from the two (see StoredParity).
            private readonly bool[] _wrongParity;
            private int _wrongParityCount;

            /// <summary>
            /// The parity DRAMs are not written (CWRP0 held high): set by the ND-100's control word
            /// bit 8 (CWDIS0) or by the 68000's PARITYDIS register (EF0022).
            /// </summary>
            internal bool ParityWriteOff;

            /// <summary>The LANCE is on the bus, not the ND-100.</summary>
            internal bool LanceCycle;

            /// <summary>Called when a byte with wrong parity is read (net RPERR1).</summary>
            /// <param name="localAddress">Address in the card's memory.</param>
            /// <param name="master">Who reads.</param>
            internal delegate void ParityErrorHandler(uint localAddress, BusMaster master);

            /// <summary>Raised when a byte with wrong parity is read.</summary>
            internal event ParityErrorHandler? ParityError;

            /// <summary>True when the stored parity bit of the byte does not fit its data.</summary>
            internal bool HasWrongParity(uint localAddress) => _wrongParity[localAddress];

            /// <summary>
            /// The bit in the parity DRAM. It is written from the F280's "even" output with the
            /// ninth input pulled high, so data and bit together have an even number of ones.
            /// </summary>
            internal bool StoredParity(uint localAddress) =>
                IsOdd(RawData[localAddress]) != _wrongParity[localAddress];

            /// <summary>The two F280 parity trees (15G and 15H): looks at a byte that is being read.</summary>
            internal void CheckParity(uint localAddress, BusMaster master)
            {
                if (_wrongParityCount != 0 && _wrongParity[localAddress])
                    ParityError?.Invoke(localAddress, master);
            }

            private void WriteParity(uint localAddress, byte oldValue, byte newValue)
            {
                bool wrong = false;
                if (ParityWriteOff)
                {
                    // The stored bit stays, and is now compared with the new data.
                    bool stored = IsOdd(oldValue) != _wrongParity[localAddress];
                    wrong = stored != IsOdd(newValue);
                }

                if (wrong == _wrongParity[localAddress])
                    return;

                _wrongParity[localAddress] = wrong;
                _wrongParityCount += wrong ? 1 : -1;
            }

            private static bool IsOdd(byte value) => (System.Numerics.BitOperations.PopCount(value) & 1) != 0;

            public InstrumentedRAM(uint startAddress, uint length, string name, Dictionary<uint, string> mailboxNames)
                : base(startAddress, length, name)
            {
                _mailboxNames = mailboxNames;
                _wrongParity = new bool[length];
            }

            /// <summary>
            /// Looks up the label for a card-DRAM word, trying the FULL local address before the old
            /// 16-bit-truncated key.
            /// </summary>
            /// <param name="localAddr">
            /// The card-local byte address, already through <c>FilterAddress</c>.
            /// </param>
            /// <param name="name">
            /// Receives the label, or null when the address is not a known mailbox cell.
            /// </param>
            /// <returns>
            /// True when a label was found.
            /// </returns>
            /// <remarks>
            /// The lookup used to be `localAddr &amp; 0xFFFE` alone. Card DRAM is larger than 64KB -
            /// the receive-delivery cells live at 0x18872..0x188D6 - so truncating both HID those
            /// cells entirely and made a write at, say, 0x10400 alias onto CMD_SEMAPHORE at 0x0400.
            /// Trying the exact address first fixes both; the truncated lookup is kept afterwards so
            /// every label that resolved before still resolves, including any genuine mirror access.
            /// </remarks>
            private bool TryGetMailboxName(uint localAddr, out string name)
            {
                uint wordAddr = localAddr & ~1u;
                if (_mailboxNames.TryGetValue(wordAddr, out name))
                {
                    return true;
                }

                return _mailboxNames.TryGetValue(wordAddr & 0xFFFE, out name);
            }

            /// <summary>
            /// Upper bound (exclusive) of the mailbox/dispatch region that gets logged.
            /// Covers the command block (0x400+), status block (0x880+), command buffer
            /// (0x908+) and the 68K test-program dispatch table (0x9C0-0xA27).
            /// </summary>
            private const uint MAILBOX_LOG_LIMIT = 0x0A40;

            // MBOXH XMSG activation-queue head cell (card-DRAM byte 0x4C2, big-endian LIFO byte-pointer,
            // 0=end) - Ghidra-verified producer at firmware 0x2240 (move.l A3,(0x4C2)) + reaper 0x228C.
            // We must capture what the REAL 68K firmware posts here (the element + its NXPAR 6-word param
            // block) during the successful ENNS0 bring-up, because the element/param are runtime-allocated
            // by the card's PLANC stack and cannot be resolved statically. This trace runs REGARDLESS of
            // Suppress68KLogging (we specifically WANT the 68K-side writes), triggered on the LSB (byte
            // 0x4C5) of the 4-byte head write so the pointer is fully in place before we follow it.
            private const uint MBOXH_HEAD = 0x4C2;

            public override void Write(uint address, byte value)
            {
                // Log ND-100 side writes to mailbox/control block addresses
                if (!Suppress68KLogging)
                {
                    uint localAddr = FilterAddress(address);
                    if (TryGetMailboxName(localAddr, out string name))
                    {
                        bool isHighByte = (localAddr & 1) == 0;
                        Logger.Log($"ND100 -> RAM: {name} W 0x{localAddr:X5} ({(isHighByte ? "hi" : "lo")}) = 0x{value:X2}", Logger.LogLevel.Device);
                    }
                }

                uint cell = FilterAddress(address);
                byte before = RawData[cell];
                base.Write(address, value);
                WriteParity(cell, before, value);

                // After the write lands: if this completed a write to the MBOXH head double, dump it.
                if ((int)Logger.LogLevel.Device >= (int)Logger.GetLogLevel())
                {
                    uint local = FilterAddress(address);
                    if (local == MBOXH_HEAD + 3) // LSB of the big-endian 0x4C2 head long is now written
                        DumpMboxhPost();
                }
            }

            /// <summary>Reads a big-endian 32-bit value at a local card-DRAM byte offset.</summary>
            private uint ReadBE32(uint local)
            {
                // (from the array: writing the log is not a bus cycle, and must not find a parity error)
                byte[] data = RawData;
                return ((uint)data[local] << 24) | ((uint)data[local + 1] << 16)
                     | ((uint)data[local + 2] << 8) | data[local + 3];
            }

            /// <summary>Reads a big-endian 16-bit value at a local card-DRAM byte offset.</summary>
            private ushort ReadBE16(uint local)
            {
                byte[] data = RawData;
                return (ushort)(((uint)data[local] << 8) | data[local + 1]);
            }

            /// <summary>Logs `words` 16-bit big-endian words at a local card-DRAM byte offset as a
            /// compact hex line - used to capture the message-buffer payloads the card supplies, so the
            /// HLE replay can reproduce them byte-for-byte.</summary>
            private void DumpBuffer(string tag, uint local, int words)
            {
                if (local == 0 || local + (uint)(words * 2) > Length)
                {
                    if (local != 0)
                        Logger.Log($"[MBOXH]   {tag}@0x{local:X}: OUT OF RANGE", Logger.LogLevel.Device);
                    return;
                }
                var sb = new System.Text.StringBuilder();
                sb.Append($"[MBOXH]   {tag}@0x{local:X}:");
                for (int i = 0; i < words; i++)
                    sb.Append($" {ReadBE16(local + (uint)(i * 2)):X4}");
                Logger.Log(sb.ToString(), Logger.LogLevel.Device);
            }

            /// <summary>Dumps the MBOXH activation element the head now points at, plus its NXPAR 6-word
            /// param block - the ground-truth the HLE must replay. Element (68K/ND-100 view): NXMSG=+0
            /// (link, byte-addr), NXFNC=+4/+5 (status), NXPAR=+6 (double byte-ptr to param), NXXTB=+10,
            /// NXLB=+12, NXPNU=+14. Param block = 6 words at NXPAR (w0 = XMSG function code).</summary>
            private void DumpMboxhPost()
            {
                uint head = ReadBE32(MBOXH_HEAD);
                if (head == 0)
                {
                    Logger.Log("[MBOXH] head @0x4C2 = 0 (queue empty / consumed)", Logger.LogLevel.Device);
                    return;
                }
                if (head + 16 > Length)
                {
                    Logger.Log($"[MBOXH] head @0x4C2 = 0x{head:X} (OUT OF RANGE, len=0x{Length:X})", Logger.LogLevel.Device);
                    return;
                }

                uint nxmsg = ReadBE32(head + 0);
                ushort nxfnc = ReadBE16(head + 4);
                uint nxpar = ReadBE32(head + 6);
                ushort nxxtb = ReadBE16(head + 10);
                ushort nxlb = ReadBE16(head + 12);
                ushort nxpnu = ReadBE16(head + 14);

                Logger.Log($"[MBOXH] POST head=0x{head:X} NXMSG(link)=0x{nxmsg:X} NXFNC=0x{nxfnc:X4} "
                    + $"NXPAR=0x{nxpar:X} NXXTB=0x{nxxtb:X4} NXLB=0x{nxlb:X4} NXPNU=0x{nxpnu:X4}",
                    Logger.LogLevel.Device);

                if (nxpar != 0 && nxpar + 12 <= Length)
                {
                    ushort p0 = ReadBE16(nxpar + 0);   // XMSG function code (T)
                    ushort p1 = ReadBE16(nxpar + 2);   // A
                    ushort p2 = ReadBE16(nxpar + 4);   // D (hi)
                    ushort p3 = ReadBE16(nxpar + 6);   // X (lo)
                    ushort p4 = ReadBE16(nxpar + 8);   // user byte-addr hi
                    ushort p5 = ReadBE16(nxpar + 10);  // user byte-addr lo
                    uint uaddr = ((uint)p4 << 16) | p5;
                    Logger.Log($"[MBOXH]   PARAM@0x{nxpar:X}: func(w0)=0x{p0:X4} A=0x{p1:X4} "
                        + $"D=0x{p2:X4} X=0x{p3:X4} uaddr=0x{uaddr:X}", Logger.LogLevel.Device);

                    // Dump the referenced user/message buffer so we have a complete REPLAY SCRIPT:
                    // for card->ND functions (XFWRI/XFSND/XFOPN...) these bytes are the card-supplied
                    // payload the HLE must reproduce. 32 words = 64 bytes covers the message headers.
                    DumpBuffer("UADDR", uaddr, 32);
                }
                else if (nxpar != 0)
                {
                    Logger.Log($"[MBOXH]   PARAM ptr 0x{nxpar:X} OUT OF RANGE", Logger.LogLevel.Device);
                }
            }

            /// <summary>The debugger's look at a byte: no parity check, no log.</summary>
            public byte PeekByte(uint address) => base.Read(address);

            public override byte Read(uint address)
            {
                byte value = base.Read(address);
                if (!Suppress68KLogging)
                    CheckParity(FilterAddress(address), LanceCycle ? BusMaster.Lance : BusMaster.Nd100);

                // Log ND-100 side reads from mailbox/control block addresses
                if (!Suppress68KLogging)
                {
                    uint localAddr = FilterAddress(address);
                    if (TryGetMailboxName(localAddr, out string name))
                    {
                        bool isHighByte = (localAddr & 1) == 0;
                        Logger.Log($"ND100 <- RAM: {name} R 0x{localAddr:X5} ({(isHighByte ? "hi" : "lo")}) = 0x{value:X2}", Logger.LogLevel.Device);
                    }
                }

                return value;
            }
        }


        /// <summary>Who has the card's memory bus.</summary>
        internal enum BusMaster
        {
            /// <summary>The ND-100 (NGACK).</summary>
            Nd100,

            /// <summary>The LANCE (BGACK).</summary>
            Lance,

            /// <summary>The card's 68000.</summary>
            M68000
        }

        /// <summary>
        /// ND-12.055.1 says (pages 44-45):
        /// The Ethernet II card exposes exactly two registers to the ND-100, each mirrored at two offsets:
        ///
        /// - Status register: READ at base + 0 or base+2 — "The Ethernet address of the controller plus 0 or 2 must be loaded into the T register before an IOXT is executed."
        /// - Control register: WRITE at base + 1 or base+3 — "plus 1 or 3".
        /// </summary>
        internal enum Register
        {
            /// <summary>
            /// Read data register
            /// </summary>
            ReadDataRegister,

            /// <summary>
            /// Write data buffer
            /// </summary>
            WriteDataBuffer,

            /// <summary>
            /// Read status register
            /// </summary>
            ReadStatusRegister,

            /// <summary>
            /// Write control register
            /// </summary>
            WriteControlWord
        }

        #endregion
    }

}


/*

***************************************************************************************************

TESTS WITH  PIOC-ETHERNET - Version: A00-1986-10-24

Test 1 to 11 checks basic functionality of the selected PIOC / ETHERNET.

p/e  1. Check iox communication with ND-100.
p/e  2. Quik-check and initialize of memory, done by ND-100.
p/e  3. Check that MC68000 enters run mode, and stops again.
p/e  4. Check interrupt to ND-100, and read ident code.
p/e  5. Check Interrupt controller, reset. (AM 9519)
p/e  6. Check Interrupt controller, software interrupt.
p/e  7. Check System timing controller, reset. (AM 9513)
p/e  8. Check System timing controller, write/read of registers
p/-  9. Check DMA controller, write/read of registers. (AM 9517)
p/- 10. Check SIO controller, maintenace mode. (MK3884)
p/e 11. Check OPCOM interrupt to PIOC, and RTC generator. (AM 9513)

Test 20-27 tests the PIOC/ETHERNET memory as seen from ND-100, and from MC68000

p/e  20. Pattern-test :  Write/read different patterns  from ND-100.
p/e  21. Address-test :  Write/read  address in address  from ND-100.
p/e  22. Pattern-test :  Write/read  different patterns  from MC68000.
p/e  23. Address-test :  Write/read  address in address  from MC68000.
p/e  24. ECC-test     :  Test the error correction from  ND-100.
p/e  25. ECC-test     :  Test the error correction from MC68000.
p/e  26. Protect-test :  Test the write protection from MC68000.
p/e  27. refresh-test :  Test the refresh of mem.  from MC68000.

Test 40- tests the lines with test-plugs.

p/-  40. Test line 0-3 either with v- or x-level test-plugs.

***************************************************************************************************



 1. IOX     check

*** ERROR *** In test  1. Time: 1996.07.12 11:51:01
Toggling of Interrupt Enable.
Enable-bit remained high.
Toggling of Reset.
Reset-bit remained low.
- End of test -


 2. Memory  check              - End of test -


 3. Run     check


*** ERROR *** In test  3. Time: 1996.07.12 11:51:10
MC68000 not in Halt / Reset before run check.
- End of test -

4. Ident   check


*** ERROR *** In test  4. Time: 1996.07.12 11:51:11
PIOC / ETHERNET never ready for transfer.
- End of test -

 5. Int. contr. reset

*** error-handler, err-code:00522D

=== Error in INIT_PIOC ===
Timeout, no answer from PIOC after "get_checksum" was given.

6. Int. contr. sw. int.

*** error-handler, err-code:00522D

=== Error in INIT_PIOC ===
Timeout, no answer from PIOC after "get_checksum" was given.




 TESTS ON A REAL ND-110


    PIOC-ETHERNET - Version: B01 - 1988-02-01
 

TPE>LIST-DEV-P

!-----------------!---------!---------!---------!---------!---------!
! Device name     !  Devno  !  Ident  ! Log dev ! Bank no ! Memsize !
!-----------------!---------!---------!---------!---------!---------!
!*ETHERNET     1  ! 140360B ! 140034B !   2240B !     30B ! 512  KB !
!-----------------!---------!---------!---------!---------!---------!


TPE>RUN

ETHERNET-TWO 1
Test number(s) (1 to 33 dec): All-tests

Run mode: Single pass. Abort after 10 errors. 
Test started. Time: 1979.01.02 12:02:03 

   1. IOX     check                  - End of test -
   2. Memory  check                  - End of test -
   3. Run     check                  - End of test -
   4. Ident   check                  - End of test -
   5. Int. contr. reset              - End of test -
   6. Int. contr. sw. int.           - End of test -
   7. Timing contr. reset            - End of test -
   8. Timing contr.r/w reg.          - End of test -
  11. OPCOM int. ND calling int.     - End of test -
  12. System Timing Contr. check     
*** ERROR *** in  12. System Timing Contr. check     Time: 1979.01.02 12:02:19 
Timer exceed seriously the expected count limits.
(Calculated freq: 12562359 Hz)

- End of test -

  20. Pattern-test from ND-100       - End of test -
  21. Address-test from ND-100       - End of test -
  22. Pattern-test from MC68000      - End of test -
  23. Address-test from MC68000      - End of test -
  24. ECC- parity-test from ND-100   - End of test -
  25. ECC- parity-test from MC68000  - End of test -
  26. Protect-test from MC68000      - End of test -
  27. Refresh-test from MC68000      - End of test -
  28. Read modify write MC68000      - End of test -
  33. DMA/MEM-test (5-15 min.)    




 ---
  Continue debugging the Ethernet II controller test program (pioc-ether-b01.test) in RetroCore. Read the memory file at
   C:\Users\ronny\.claude\projects\E--Dev-Repos-Ronny-NDGen\memory\project_ethernet_debug.md for full context.

  Current state: Tests 1-5, 7-8 pass. Tests 6, 11, 12 fail. All three are integration issues in
  E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\ND\CPU\NDBUS\NDBusEthernetII.cs — the wiring between ND-100, 68000 firmware,
  MFP, and SCIP. The MFP chip itself is verified correct (11 unit tests pass).

  Key files:
  - RetroCore Ethernet II: E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\ND\CPU\NDBUS\NDBusEthernetII.cs
  - RetroCore MFP: E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Motorola\MFP\MC68901\MC68901MFP.cs
  - MFP unit tests: E:\Dev\Repos\Ronny\RetroCore\Emulated.Tests.Chips\MC68901MFPTests.cs
  - MAME MFP reference: E:\Dev\Emulators\mame\src\devices\machine\mc68901.cpp
  - 68000 firmware in Ghidra: pioc-ether-68k-code.bin (fully analyzed, 70 functions named)
  - Analysis doc: E:\Dev\Repos\Ronny\NDGen\docs\pioc-ethernet-test-analysis.md
  - Stack analysis: E:\Dev\Repos\Ronny\RetroCore\docs\stack-instructions-analysis.md

  Three failing tests to fix:

  1. Test 6 "Int. contr. sw. int." — The ND-100 sends commands to the 68000 to test software interrupts on MFP SCIP
  channels 0-7. The 68000 should write patterns, get MFP interrupts, handle them in ISR, write EOI to AM9519 area
  (0xEF0000), which triggers SCIP to ND-100. Failing on levels 3.0-3.3, 3.6, 3.7, 3.14, 3.15. Also has a result mailbox
  protocol issue — 68000 sends stat_code=6 then stat_code=1 back-to-back, ND-100 misses the second.
  2. Test 11 "OPCOM int." — ND-100 writes control register bit 3 (Start OPCOM). This should trigger MFP GPIO I6 (rising
  edge on ND_INT) → MFP vector 116 interrupt → 68000 handles it → signals back via SCIP. Error: "Pioc did not receive
  opcom interrupt."
  3. Test 12 "System Timing Contr. check" — Tests the AM9513-like timer at 0xEF0100. Timer C should generate interrupts
  that the 68000 handles and reports to ND-100 via SCIP. We disabled automatic Timer C → SCIP triggering because it
  flooded 1M+ INT12 interrupts. Need a different approach — probably the 68000 firmware ISR should write SCIP explicitly
   after handling the timer interrupt, but it may not be doing so in the emulator.

  Approach: For each test, trace the exact signal path using the 68000 firmware disassembly in Ghidra, the RetroCore
  source, and log output. The MAME mc68901.cpp is the reference implementation for MFP behavior. Add unit tests for any
  bugs found.

  ---

 
 */
