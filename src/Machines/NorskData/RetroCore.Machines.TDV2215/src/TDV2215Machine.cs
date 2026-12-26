//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Printing;
using RetroCore.Adapters.Console.Zilog;
using RetroCore.Chips.Base;
using RetroCore.Chips.GeneralInstruments;
using RetroCore.Chips.Intel.PIT;
using RetroCore.Chips.Motorola.ACIA.MC6850;
using RetroCore.Chips.TexasInstruments;
using RetroCore.Chips.Zilog.SIO;
using RetroCore.Common;
using RetroCore.CPU.Intel8080;
using RetroCore.Machines.Base;
using RetroCore.Machines.TDV2215.Roms;
using RetroCore.SystemBus;
using RetroCore.Transports.Tcp;
using RetroCore.Machines.TdvFamily;

namespace RetroCore.Machines.TDV2215
{
    /// <summary>
    /// Tandberg TDV-2215 terminal (TDV-2200 family, the ND-320 console of Norsk Data machines).
    /// </summary>
    /// <remarks>
    /// <para><b>Hardware</b></para>
    ///  - Intel 8085 at 2.4576 MHz (4.9152 MHz crystal); see the note on <see cref="TdvTerminalMachine.CpuHz"/>.
    ///  - TMS9927 video timer at I/O 0x30-0x3F, the character generator display it drives, VSYNC on RST 7.5.
    ///  - ER3400 EAROM (setup parameters and the power-on test table) behind the 0x6000 window when NVSEL is set.
    ///  - Two MC6850 ACIAs: keyboard at 0x10-0x11 (RST 5.5), printer at 0x18-0x19 (INTR, vector 0xF7),
    ///    whose line runs to the printer on connector E2 (<see cref="TdvPrinterLine"/>, printer port
    ///    <c>printer</c>).
    ///  - Z80 SIO/2 at 0x00-0x03: channel A is the host line (INTR, vector 0xEF), exposed as console
    ///    ports serial0 / serial1.
    ///  - 8253 at 0x20-0x23: OUT0 and OUT1 clock the SIO channels, OUT2 the printer ACIA.
    ///  - Control latches, status buffer and attribute register at 0x50 / 0x60 / 0x70.
    ///  - The 82S129 mapper PROM U27 decodes the memory map; the 82S131 attribute PROM U55 decodes
    ///    the attributes, the cursor and the underline (see <see cref="TdvDisplay"/>).
    /// The firmware, the two PROMs and the character generator are embedded (<see cref="Tdv2215Roms"/>);
    /// each is also a ROM slot, so a dump in the machine's ROMs folder, or one picked in the host's
    /// ROM Manager, replaces the built-in image when it is the size of the chip.
    /// <para><b>Legacy source</b></para>
    /// A port of <c>Emulated.Machines.ND.TDV2215</c>. The EAROM protocol, the power-on test table and
    /// the checksum rule are in DOCS/TDV2215_ER3400_EAROM_ANALYSIS_2026-09-02.md; the firmware listing
    /// in DOCS/TDV2215_ROM_U31_U32_disassembly.lst.
    /// </remarks>
    [Machine(
        CpuClockHz = 2_457_600,
        FolderName = "TDV2215",
        WindowTitle = "Tandberg TDV 2215",
        Description = "Tandberg TDV-2215 terminal (ND-320): Intel 8085 running the real firmware, TMS9927 video timer, ER3400 setup memory, serial keyboard, Z80 SIO host line.",
        ScreenWidth = TdvDisplay.PixelWidth,
        ScreenHeight = TdvDisplay.PixelHeight,
        XFactor = 2,
        YFactor = 2,
        Id = "tdv2215",
        DisplayName = "Tandberg TDV 2215",
        Family = "8085",
        Vendor = "Tandberg",
        Tags = new[] { "terminal", "8085", "tandberg", "norsk-data", "nd-320", "1982" })]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "ROM dumps (optional; the firmware is embedded)")]
    // The six chips the machine reads. Each slot is optional: the built-in dump (Tdv2215Roms) is
    // used unless a file of the chip's size is found, so the machine boots out of the box and a
    // wrong-size file cannot stop it. The MD5s are those of the dumps in the Tandberg ROM archive
    // (TDV-2200 Base Unit TDV-2215); the file names are the archive's, with a plain u<n>.bin beside.
    [MachineRom("u27", Required = false,
        Description = "U27 memory mapper PROM 961125 (82S129, 256 bytes). Optional; overrides the built-in dump.",
        Files = new[] { "961125.82S129.u27", "u27.bin" },
        Sizes = new[] { 256 },
        Md5 = new[] { "73092bda107fc93dc4d823965200c77c" })]
    [MachineRom("u31", Required = false,
        Description = "U31 firmware 961264-10, part 1 of 3 (2764, 8 KB at 0x0000). Optional; overrides the built-in dump.",
        Files = new[] { "961264-10.2764.u31", "u31.bin" },
        Sizes = new[] { 0x2000 },
        Md5 = new[] { "05eea96a41fac2df9d013993e93b620d" })]
    [MachineRom("u32", Required = false,
        Description = "U32 firmware 49032-2-11, part 2 of 3 (2764, 8 KB at 0x2000). Optional; overrides the built-in dump.",
        Files = new[] { "49032-2-11.2764.u32", "u32.bin" },
        Sizes = new[] { 0x2000 },
        Md5 = new[] { "a4a2204128035f625e55728d9ceac725" })]
    [MachineRom("u33", Required = false,
        Description = "U33 firmware 49032-11-3, part 3 of 3 (2716, 2 KB at 0x4000). Optional; overrides the built-in dump.",
        Files = new[] { "49032-11-3-.2716.u33", "u33.bin" },
        Sizes = new[] { 0x800 },
        Md5 = new[] { "3b9944985133412bfb48144aafe3e53c" })]
    [MachineRom("u55", Required = false,
        Description = "U55 attribute lookup PROM 961127 (82S131, 512 x 4). Optional; overrides the built-in dump.",
        Files = new[] { "961127.82S131.u55", "u55.bin" },
        Sizes = new[] { 512 },
        Md5 = new[] { "da55c95b991b2360f144ed4d3f61df85" })]
    [MachineRom("u63", Required = false,
        Description = "U63 character generator 961133 (2732, 4 KB). Optional; overrides the built-in dump.",
        Files = new[] { "961133 0.2732.u63", "u63.bin" },
        Sizes = new[] { 0x1000 },
        Md5 = new[] { "096a19fea6b4adff899852b7b1660747" })]
    [MediaDirectory(MachineMediaType.SaveStates, "SaveStates", "Setup memory (ER3400 image) and save states")]
    [MediaDirectory(MachineMediaType.Screenshots, "Screenshots", "Screenshot files")]
    [RetroCore.Abstractions.Machines.MachineOption(Tab = RetroCore.Abstractions.Machines.MachineOptionTab.Ports, Name = "serial0", Default = RetroCore.Machines.Base.Console.SerialConnectionSetting.Terminal, RequiresReset = false,
        Values = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedValues, ValueLabels = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedLabels,
        ValueDescriptions = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedDescriptions,
        Description = "What the host line (serial0, SIO channel A) is connected to. With shared, a telnet or SSH client is the host: the cable raises carrier when it connects and drops it when it goes, as for a TCP or COM host line: " + RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedHelp + ". In an .ini script: machine.start ID --args \"--serial0=shared\".")]
    [RetroCore.Abstractions.Machines.MachineOption(Tab = RetroCore.Abstractions.Machines.MachineOptionTab.Ports, Name = "serial1", Default = RetroCore.Machines.Base.Console.SerialConnectionSetting.Terminal, RequiresReset = false,
        Values = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedValues, ValueLabels = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedLabels,
        ValueDescriptions = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedDescriptions,
        Description = "What serial port 1 (SIO channel B) is connected to: " + RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedHelp + ". In an .ini script: machine.start ID --args \"--serial1=shared\".")]
    [SerialPort("serial0", Baud = 9600, Label = "Host line, SIO channel A")]
    [SerialPort("serial1", Baud = 9600, Label = "SIO channel B")]
    public sealed class TDV2215Machine : TdvTerminalMachine
    {
        /// <summary>
        /// Creates the machine with the embedded firmware (or the ROM dumps in the machine's ROMs
        /// folder, see the <c>[MachineRom]</c> slots) and the factory setup memory, then loads a
        /// saved setup memory image when one exists.
        /// </summary>
        public TDV2215Machine()
            : this(PitClockHz)
        {
        }

        /// <summary>
        /// Creates the machine with a given clock into the 8253 baud-rate timer, for tests that
        /// measure the firmware against its serial line. The parameterless constructor uses
        /// <see cref="TdvTerminalMachine.PitClockHz"/>.
        /// </summary>
        /// <param name="pitClockHz">
        /// The 8253 input clock in Hz.
        /// </param>
        public TDV2215Machine(double pitClockHz)
            : base(BuildTdv2215Parts(ResolveRoms()), pitClockHz, "TDV2215")
        {
        }

        /// <summary>
        /// The keyboard: the 4076 with layout 129903.
        /// </summary>
        public new TdvKeyboard Keyboard => (TdvKeyboard)base.Keyboard;

        /// <summary>
        /// The on-screen keyboard: the 129903 layout, every key with the codes it sends.
        /// </summary>
        /// <returns>
        /// The layout.
        /// </returns>
        public override KeyboardLayout GetKeyboardLayout() => TdvKeyboardLayout.Build();

        /// <summary>
        /// The ROM images to build the machine from: for each slot, the file in the machine's ROMs
        /// folder (or the ROM Manager's override) when one of the chip's size is there, else the
        /// built-in dump.
        /// </summary>
        /// <returns>
        /// The six images.
        /// </returns>
        private static RomImages ResolveRoms()
        {
            IReadOnlyList<RomSlotResult> slots = RomManager.Resolve(typeof(TDV2215Machine));
            return new RomImages(
                ResolveRom(slots, "u27", Tdv2215Roms.U27),
                ResolveRom(slots, "u31", Tdv2215Roms.U31),
                ResolveRom(slots, "u32", Tdv2215Roms.U32),
                ResolveRom(slots, "u33", Tdv2215Roms.U33),
                ResolveRom(slots, "u55", Tdv2215Roms.U55),
                ResolveRom(slots, "u63", Tdv2215Roms.U63));
        }

        /// <summary>
        /// The 2215's parts: U31, U32 and U33 behind the 2215's selects, the 4 KB character
        /// generator, the 4076 keyboard and the 2215's factory set-up memory.
        /// </summary>
        /// <param name="roms">
        /// The six images.
        /// </param>
        /// <returns>
        /// The parts.
        /// </returns>
        private static TdvTerminalParts BuildTdv2215Parts(RomImages roms)
        {
            return BuildParts(roms.U27, TdvMemoryMap.BuildTdv2215Selects(roms.U31, roms.U32, roms.U33), roms.U63, roms.U55,
                new TdvKeyboard(), FactoryParameters, FactoryPowerOnTestTable, attributeBits: 4);
        }

        /// <summary>
        /// Setup parameter bytes 0..11 of the factory setup memory. The firmware unpacks bytes 0..10
        /// through its mask table at ROM 0x0AA0 (E8 E8 E8 FF F8 AF 80 80 80 80 80); the meaning of
        /// each bit is only partly known. Carried over from the legacy machine.
        /// </summary>
        private static readonly byte[] FactoryParameters =
        {
            0x00, // byte 0: parameters 0-3, serial channel B + base configuration
            0x8B, // byte 1: parameters 4-7, serial channel A configuration
            0x10, // byte 2: parameters 8-11, baud rate configuration
            0x23, // byte 3: parameters 12-19, one bit each
            0x80, // byte 4: parameters 20-24
            0x00, // byte 5: parameters 25-30
            0x00, // byte 6: parameter 31
            0x20, // byte 7: parameter 32
            0x10, // byte 8: parameter 33
            0x00, // byte 9: parameter 34
            0x00, // byte 10: parameter 35
            0x00, // byte 11: outside the mask table
        };

        /// <summary>
        /// The power-on test table at setup memory bytes 0x50..0x5F. Bytes 0x50 and 0x5F are the 0x80
        /// signatures; each record in between selects a memory range to RAM-test (bits 7-6 = 01) or to
        /// add to the ROM checksum (10), with a length code in bits 5-3 and a stride code in bits 2-0.
        /// The three fitted ROMs sum to exactly 0xAA, which is what the firmware demands (error 25
        /// otherwise): U31 0000-1FFF = 0x01, U32 2000-3FFF = 0xE3, U33 4000-47FF = 0xC6.
        /// </summary>
        public static readonly byte[] FactoryPowerOnTestTable =
        {
            0x80, // 0x50 signature
            0xA4, // 0x51 checksum U31 0000-1FFF (length 0x2000, stride 0x2000)
            0xA4, // 0x52 checksum U32 2000-3FFF
            0x92, // 0x53 checksum U33 4000-47FF (length 0x800, stride 0x800)
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, // 0x54..0x5E skip
            0x80, // 0x5F signature
        };

        /// <summary>
        /// The six ROM images a machine is built from.
        /// </summary>
        private sealed class RomImages
        {
            public readonly byte[] U27;
            public readonly byte[] U31;
            public readonly byte[] U32;
            public readonly byte[] U33;
            public readonly byte[] U55;
            public readonly byte[] U63;

            public RomImages(byte[] u27, byte[] u31, byte[] u32, byte[] u33, byte[] u55, byte[] u63)
            {
                U27 = u27;
                U31 = u31;
                U32 = u32;
                U33 = u33;
                U55 = u55;
                U63 = u63;
            }
        }
    }
}
