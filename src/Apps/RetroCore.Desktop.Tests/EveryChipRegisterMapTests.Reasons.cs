//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Desktop.Tests
{
    public sealed partial class EveryChipRegisterMapTests
    {
        /// <summary>
        /// The chip classes that have no register map, each with the reason.
        /// </summary>
        private static readonly Dictionary<string, string> s_withoutMap = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["RetroCore.Buses.NDBus.NDBusEthernetII+InstrumentedRAM"] =
                "The memory of the Ethernet card, which also writes down who writes to it.",
            ["RetroCore.Buses.NDBus.SharedMemory.ND100DMAInterface"] =
                "A window on the memory shared with the ND-500; it only turns one address into the other.",
            ["RetroCore.CPU.ND500.SharedMemory.TracingRam"] =
                "Memory that also writes down each access.",
            ["RetroCore.CPU.ND500.SharedMemory.WriteWatchRam"] =
                "Memory that also writes down who writes to one cell.",
            ["RetroCore.Chips.Amd.Am29F040"] =
                "Flash memory: commands are writes to memory addresses, and there is no register to read.",
            ["RetroCore.Chips.Apple.ADB.ADBModem"] =
                "Reached through lines of the VIA, with 256 bytes that are plain storage; no machine uses the class.",
            ["RetroCore.Chips.Apple.ADB.AppleADBModem"] =
                "A processor behind the shift register and two lines of the VIA, whose registers are shown on the VIA.",
            ["RetroCore.Chips.Apple.ADB.AppleADBModemPic"] =
                "The same modem with the real processor in it; its registers are those of the PIC, shown by the debugger.",
            ["RetroCore.Chips.Apple.Keyboard.MacKeyboard"] =
                "A keyboard on a serial line.",
            ["RetroCore.Chips.Apple.SCSI.CompactMacScsiDecoder"] =
                "Address decoding in front of the 5380, which has the registers.",
            ["RetroCore.Chips.Apple.SCSI.MacScsiController"] =
                "Joins the 5380 to the SCSI bus; the 5380 is listed on its own.",
            ["RetroCore.Chips.Apple.Video.MacVDC"] =
                "The picture of the compact Macintosh has no registers; a VIA line chooses the page.",
            ["RetroCore.Chips.Atari.ACSI.AtariSTAcsiController"] =
                "A hard disk behind the DMA chip; it takes commands, not register addresses.",
            ["RetroCore.Chips.Atari.Cartridge.AtariSTCartridge"] =
                "Read-only memory.",
            ["RetroCore.Chips.Atari.IKBD.IKBDController"] =
                "A keyboard processor on a serial line.",
            ["RetroCore.Chips.Commodore.Bus.AmigaRegisterBus"] =
                "The way to the registers of Agnus, Denise and Paula, which are listed on their own.",
            ["RetroCore.Chips.Creative.SoundBlaster20DspMailboxes"] =
                "The DSP side of the two byte latches that are shown on the ports of the card.",
            ["RetroCore.Chips.Creative.SoundBlaster20ExternalProgram"] =
                "Program space with nothing in it.",
            ["RetroCore.Chips.GeneralInstruments.Er3400"] =
                "Memory that is worked by pins.",
            ["RetroCore.Chips.Ibm.Sound.PCSpeaker"] =
                "Two lines: bits of port 61h and the output of a timer, shown where they are.",
            ["RetroCore.Chips.Motorola.Video.MC6847.MC6847VDG"] =
                "Set by pins; it has no register.",
            ["RetroCore.Chips.Mullard.SAA5050"] =
                "Turns character codes into dots; it has no register.",
            ["RetroCore.Chips.NorskData.OBCON.NDOBCON+ObconReceivePort"] =
                "One address of the OBCON, whose registers are listed there.",
            ["RetroCore.Chips.NorskData.OBCON.NDOBCON+ObconStatusPort"] =
                "One address of the OBCON, whose registers are listed there.",
            ["RetroCore.Chips.NorskData.OBCON.NDOBCON+ObconTransmitPort"] =
                "One address of the OBCON, whose registers are listed there.",
            ["RetroCore.Chips.Sinclair.Beeper"] =
                "One line of the ULA, shown in the ULA's port.",
            ["RetroCore.Chips.Sun.BytewideEprom"] =
                "Read-only memory.",
            ["RetroCore.Chips.Sun.Sun4mBus.MicroSparc2DramBank"] =
                "Main memory.",
            ["RetroCore.Chips.Sun.Sun4mBus.MicroSparcEmptyDramBank"] =
                "Memory addresses with no memory in them.",
            ["RetroCore.Chips.Sun.Sun4mBus.MicroSparcMemoryPort"] =
                "The way from the processor to memory.",
            ["RetroCore.Chips.Sun.Sun4mBus.MicroSparcNoFaultSink"] =
                "Addresses that answer and do nothing.",
            ["RetroCore.Chips.Sun.SunBwTwo+FramebufferRam"] =
                "Picture memory.",
            ["RetroCore.Chips.Sun.SunCgSix+CgSixVram"] =
                "Picture memory.",
            ["RetroCore.Chips.Sun.SunCgThree+CgThreeVram"] =
                "Picture memory.",
            ["RetroCore.Chips.Sun.SunDbriIdCode"] =
                "Read-only memory with the FCode of the chip.",
            ["RetroCore.Chips.Sun.SunEccMemoryEmptySlots"] =
                "Memory addresses with no memory in them.",
            ["RetroCore.Chips.Sun.SunP4Plane"] =
                "Picture memory.",
            ["RetroCore.Chips.Sun.SunSerialMouse"] =
                "A mouse on a serial line.",
            ["RetroCore.Chips.Sun.SunTcx+DrawingSpace"] =
                "Addresses in which a write draws in the picture memory.",
            ["RetroCore.Chips.Sun.SunTcx+VideoMemoryWindow"] =
                "Picture memory.",
            ["RetroCore.Chips.Terminal.TerminalDisplay"] =
                "A terminal screen in software.",
            ["RetroCore.Chips.VirtIO.VirtioGpu"] =
                "Its registers are those of the slot it is in, which is listed on its own.",
            ["RetroCore.Devices.IEC.Lle.LleFdcMemoryWindow"] =
                "Address decoding in front of the WD177x, which has the registers.",
            ["RetroCore.Devices.IEC.Lle.LleOpenBus"] =
                "Addresses with nothing behind them.",
            ["RetroCore.Devices.Isa.IsaCardMemory"] =
                "Memory.",
            ["RetroCore.Hosting.Machines.Console.EmulatedConsoleTerminal+ScreenCopy"] =
                "A copy of a picture for the window.",
            ["RetroCore.Machines.Accp.Devices.AccpLoggingStub"] =
                "Addresses that are only written to the log.",
            ["RetroCore.Machines.Accp.Devices.Nd5000LinkWindow"] =
                "One address of the link to the ND-5000, whose registers are listed there.",
            ["RetroCore.Machines.Amiga.Board.AmigaCiaDecoder"] =
                "Address decoding in front of the two CIAs, which have the registers.",
            ["RetroCore.Machines.Amiga.Board.EmptyAddresses"] =
                "Addresses with nothing behind them.",
            ["RetroCore.Machines.Amiga.Board.OkiBatteryClock"] =
                "Address decoding in front of the clock chip, which has the registers.",
            ["RetroCore.Machines.Amiga.Board.RicohBatteryClock"] =
                "Address decoding in front of the clock chip, which has the registers.",
            ["RetroCore.Machines.Amiga.Expansion.AutoconfigChain"] =
                "Hands the configuration addresses to the first card that has no address yet; what is read there is the card's own.",
            ["RetroCore.Machines.Amiga.Input.AmigaKeyboard"] =
                "A keyboard on a serial line.",
            ["RetroCore.Machines.AppleI.AppleIDisplay"] =
                "The screen behind the PIA, which has the registers.",
            ["RetroCore.Machines.AppleI.AppleIKeyboard"] =
                "The keyboard behind the PIA, which has the registers.",
            ["RetroCore.Machines.AppleII.AppleIIDisplay"] =
                "Set by the soft switches, which are listed on their own.",
            ["RetroCore.Machines.AppleII.AppleIIMemoryMap"] =
                "Chooses memory after the soft switches, which are listed on their own.",
            ["RetroCore.Machines.AppleII.AppleIISpeaker"] =
                "Its one address is in the soft switches.",
            ["RetroCore.Machines.AppleII.SoftVideoSwitch"] =
                "Chooses between two pictures.",
            ["RetroCore.Machines.AtariST.AtariSTAciaDecoder"] =
                "Address decoding in front of the two ACIAs, which have the registers.",
            ["RetroCore.Machines.BBCMicro.BbcBPlusMemory"] =
                "Memory; the latches that choose it are in Sheila.",
            ["RetroCore.Machines.BBCMicro.BbcKeyboardMatrix"] =
                "A key matrix behind the VIA.",
            ["RetroCore.Machines.BBCMicro.BbcMasterMemory"] =
                "Memory; the latches that choose it are in Sheila.",
            ["RetroCore.Machines.BBCMicro.BbcVideoOutput"] =
                "Puts the picture of the CRTC and the video ULA together; those have the registers.",
            ["RetroCore.Machines.BBCMicro.SidewaysRomBank"] =
                "Memory; the latch that chooses the bank is in Sheila.",
            ["RetroCore.Machines.C128.C128IoBlock"] =
                "Address decoding in front of the chips at $D000 to $DFFF.",
            ["RetroCore.Machines.C128.C128MmuWindow"] =
                "A second address of the MMU, which has the registers.",
            ["RetroCore.Machines.C128.C128ProcessorPortWindow"] =
                "Address decoding in front of the port of the 8502, which has the registers.",
            ["RetroCore.Machines.C128.Keyboard.C128KeyboardMatrix"] =
                "A key matrix behind the CIA.",
            ["RetroCore.Machines.C64.C64IoBlock"] =
                "Address decoding in front of the chips at $D000 to $DFFF.",
            ["RetroCore.Machines.C64.Keyboard.C64KeyboardMatrix"] =
                "A key matrix behind the CIA.",
            ["RetroCore.Machines.Coco.Chips.Gime"] =
                "The registers of the GIME are listed on GimeRegisters.",
            ["RetroCore.Machines.Coco.Chips.GimeBankedMemory"] =
                "Memory, chosen by the registers listed on GimeRegisters.",
            ["RetroCore.Machines.Coco.Chips.GimeVideo"] =
                "The picture side of the GIME; its registers are listed on GimeRegisters.",
            ["RetroCore.Machines.Coco.Keyboard.CocoKeyboardMatrix"] =
                "A key matrix behind the PIA.",
            ["RetroCore.Machines.CommodoreLCD.CommodoreLcdKeyboard"] =
                "A key matrix behind the VIA.",
            ["RetroCore.Machines.Dragon.Keyboard.DragonKeyboardMatrix"] =
                "A key matrix behind the PIA.",
            ["RetroCore.Machines.Dragon.Sound.DragonSoundChip"] =
                "Lines of the two PIAs, which have the registers.",
            ["RetroCore.Machines.MacClassic.HostFloppyDriver"] =
                "No hardware: an address where the disk driver calls the emulator.",
            ["RetroCore.Machines.MacClassic.Sound.MacCompactSound"] =
                "Volume and on/off are lines of the VIA; the sound is read from memory.",
            ["RetroCore.Machines.MacIIci.RomBootOverlayTrigger"] =
                "Read-only memory; the first read moves it.",
            ["RetroCore.Machines.MacIIci.ScsiDrqWindow"] =
                "A second way to the data register of the 5380, which has the registers.",
            ["RetroCore.Machines.Sun2.Mmu.Sun2PagemapRegister"] =
                "A window on the page table of the MMU, one entry for each page.",
            ["RetroCore.Machines.Sun2.Mmu.Sun2SegmapRegister"] =
                "A window on the segment table of the MMU, one entry for each segment.",
            ["RetroCore.Machines.Sun2.Sun2Machine+BwTwoCopyBlock"] =
                "Addresses that carry a write on to picture memory.",
            ["RetroCore.Machines.Sun3.Devices.Sun3BwTwoWindowAbsorb"] =
                "Addresses that answer and do nothing.",
            ["RetroCore.Machines.Sun3.Devices.Sun3Eeprom"] =
                "Memory with a battery.",
            ["RetroCore.Machines.Sun3.Devices.Sun3ObioPromMirror"] =
                "Read-only memory.",
            ["RetroCore.Machines.Sun3.Mmu.Sun3PagemapRegister"] =
                "A window on the page table of the MMU, one entry for each page.",
            ["RetroCore.Machines.Sun3.Mmu.Sun3SegmapRegister"] =
                "A window on the segment table of the MMU, one entry for each segment.",
            ["RetroCore.Machines.Sun3.Mmu.Sun3UartBypassRegister"] =
                "A second way to the serial chip, which has the registers.",
            ["RetroCore.Machines.Sun4c.Sun4cEprom"] =
                "Read-only memory.",
            ["RetroCore.Machines.Sun4c.Sun4cParityMemory"] =
                "Main memory; its parity register is listed on its own.",
            ["RetroCore.Machines.TDV2200.Td720Memory"] =
                "Memory; the bank is chosen by a port that is listed on its own.",
            ["RetroCore.Machines.TDV2200.Tdv2200CombinedDisplay"] =
                "Puts two pictures together.",
            ["RetroCore.Machines.TDV2200.Tdv4580Keyboard"] =
                "A keyboard on a serial line.",
            ["RetroCore.Machines.TDV2215.TdvKeyboard"] =
                "A keyboard on a serial line.",
            ["RetroCore.Machines.TdvFamily.TdvBeeper"] =
                "Started by the control ports, which are listed on their own.",
            ["RetroCore.Machines.TdvFamily.TdvDisplay"] =
                "Timed by the TMS9927 and set by the control ports, which are listed on their own.",
            ["RetroCore.Machines.TdvFamily.TdvMemoryMap"] =
                "A PROM that chooses memory after the control ports, which are listed on their own.",
            ["RetroCore.Machines.Tiki100.Keyboard.KeyboardMapper"] =
                "A key matrix behind the keyboard port.",
            ["RetroCore.Machines.Tiki100.TikiFloppySetup"] =
                "Hands the disk ports to the controllers of the drives, which have the registers.",
            ["RetroCore.Machines.ZXSpectrum.IO.Ay128PortAdapter"] =
                "Address decoding in front of the AY-3-8912, which has the registers.",
            ["RetroCore.Machines.ZXSpectrum.IO.FloatingBusPort"] =
                "No registers: a read gives the byte the ULA has on the data bus, a write does nothing.",
            ["RetroCore.Machines.ZXSpectrum.Keyboard.ZXSpectrumKeyboard"] =
                "A key matrix behind the ULA.",
            ["RetroCore.Machines.ZXSpectrum.Memory.PagedRamWindow"] =
                "Memory; the bank is chosen by the paging port, which is listed on its own.",
        };
    }
}
