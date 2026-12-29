//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// The system BIOS of the PC/XT, as a choice (Ronny, 2026-11-18: one XT machine, several
// BIOSes; IBM 05/09/86 the default).
//
// IBM's own BIOS for the 5160 is two 27256 EPROMs on the system board (IBM Personal Computer
// XT Technical Reference, System Board): U19 answers at F0000h-F7FFFh and U18 at
// F8000h-FFFFFh. U18 holds the reset code and the date (its last 16 bytes are
// JMP F000:E05B, the date and the model byte, read from each image on 2026-11-18); the two
// chips together hold the cassette BASIC. The file names below say the same: the 1986 dumps
// are named ..._U19_..._F000.BIN and ..._U18_..._F800.BIN. For 11/08/82 the U19 chip was an
// 8 KB part; the dump set has it repeated four times for a 27256 socket
// (BIOS_5160_08NOV82_U19_5000027_27256.BIN, README.TXT of that set), and that 32 KB file is
// the one this machine takes, so each chip fills its own 32 KB window.
//
// The free BIOSes (GLaBIOS, the Turbo XT BIOS) are one 8 KB image at FE000h-FFFFFh. The rest
// of the 64 KB BIOS window reads FFh, the value an empty ROM socket floats to on this bus.
//
// The MD5 sums are of the dumps in the user's ROM folder (measured 2026-11-19), so a slot
// only takes the chip it names; a free BIOS is built by the user and has no fixed sum.
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Machines;
using RetroCore.Common;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.PCXT
{
    [MachineRom(PcXtMachine.SlotIbm860509U19,
        Required = false,
        Description = "IBM 5160 BIOS of 05/09/86, chip U19 (part 62X0819 / 68X4370, 32 KB) at F0000h-F7FFFh: the first half of cassette BASIC. Used when bios=ibm-1986-05.",
        Files = new[] { "BIOS_5160_09MAY86_U19_62X0819_68X4370_27256_F000.BIN" },
        Md5 = new[] { "df9f29de490d7f269a6405df1fed69b7" },
        Sizes = new[] { 32768 })]
    [MachineRom(PcXtMachine.SlotIbm860509U18,
        Required = false,
        Description = "IBM 5160 BIOS of 05/09/86, chip U18 (part 59X7268 / 62X0890, 32 KB) at F8000h-FFFFFh: the rest of BASIC and the BIOS itself. Used when bios=ibm-1986-05.",
        Files = new[] { "BIOS_5160_09MAY86_U18_59X7268_62X0890_27256_F800.BIN" },
        Md5 = new[] { "9696472098999c02217bf922786c1f4a" },
        Sizes = new[] { 32768 })]
    [MachineRom(PcXtMachine.SlotIbm860110U19,
        Required = false,
        Description = "IBM 5160 BIOS of 01/10/86, chip U19 (part 62X0854, 32 KB) at F0000h-F7FFFh. Used when bios=ibm-1986-01.",
        Files = new[] { "BIOS_5160_10JAN86_U19_62X0854_27256_F000.BIN" },
        Md5 = new[] { "f051b4bbc3b60c3a14df94a0e4ee720f" },
        Sizes = new[] { 32768 })]
    [MachineRom(PcXtMachine.SlotIbm860110U18,
        Required = false,
        Description = "IBM 5160 BIOS of 01/10/86, chip U18 (part 62X0851, 32 KB) at F8000h-FFFFFh. Used when bios=ibm-1986-01.",
        Files = new[] { "BIOS_5160_10JAN86_U18_62X0851_27256_F800.BIN" },
        Md5 = new[] { "fd9ff9cbe0a8f154746ccb0a33f6d3e7" },
        Sizes = new[] { 32768 })]
    [MachineRom(PcXtMachine.SlotIbm821108U19,
        Required = false,
        Description = "IBM 5160 BIOS of 11/08/82, chip U19 (part 5000027, an 8 KB chip; the file repeats it four times for a 32 KB socket) at F0000h-F7FFFh. Used when bios=ibm-1982.",
        Files = new[] { "BIOS_5160_08NOV82_U19_5000027_27256.BIN" },
        Md5 = new[] { "e816a89768a1bf4b8d52b454d5c9d1e1" },
        Sizes = new[] { 32768 })]
    [MachineRom(PcXtMachine.SlotIbm821108U18,
        Required = false,
        Description = "IBM 5160 BIOS of 11/08/82, chip U18 (part 1501512, 32 KB) at F8000h-FFFFFh. Used when bios=ibm-1982.",
        Files = new[] { "BIOS_5160_08NOV82_U18_1501512.BIN" },
        Md5 = new[] { "1a2ac1ae0fe0f7783197e78da8b3126c" },
        Sizes = new[] { 32768 })]
    [MachineRom(PcXtMachine.SlotGlaBios,
        Required = false,
        Description = "GLaBIOS, the free XT BIOS (GPL version 3, built by the user from its source), 8 KB at FE000h-FFFFFh. Used when bios=glabios.",
        Files = new[] { "glabios.rom", "GLABIOS.ROM" },
        Sizes = new[] { 8192 },
        TestedMd5 = "aa299bae8671d0cb4fe55595062af6cf")]
    [MachineRom(PcXtMachine.SlotTurboXt,
        Required = false,
        Description = "Turbo XT BIOS 3.1 (public domain), 8 KB at FE000h-FFFFFh. Used when bios=turbo-xt.",
        Files = new[] { "pcxtbios.rom", "PCXTBIOS.ROM", "_alt_turbo-xt-bios.bin" },
        Sizes = new[] { 8192 },
        TestedMd5 = "f9d736cc996c4fcb66d89088b009d0f3")]
    [MachineRom(PcXtMachine.SlotOwnBios,
        Required = false,
        Description = "Your own BIOS file, mapped so that it ends at FFFFFh (8, 32 or 64 KB). Used when bios=own.",
        Files = new[] { "bios.rom", "BIOS.ROM" },
        Sizes = new[] { 8192, 32768, 65536 })]
    [MachineOption(Name = BiosOptionName, Default = BiosIbm860509,
        Kind = MachineOptionKind.Enum,
        Values = BiosIbm860509 + "|" + BiosIbm860110 + "|" + BiosIbm821108 + "|" + BiosGlaBios + "|" + BiosTurboXt + "|" + BiosOwn,
        ValueLabels = BiosIbm860509 + "=IBM, 05/09/86|" + BiosIbm860110 + "=IBM, 01/10/86|" + BiosIbm821108 + "=IBM, 11/08/82|" + BiosGlaBios + "=GLaBIOS|" + BiosTurboXt + "=Turbo XT BIOS 3.1|" + BiosOwn + "=Your own BIOS file",
        ValueDescriptions = BiosIbm860509 + "=IBM's last XT BIOS: 720 KB diskettes, cassette BASIC in ROM.|"
            + BiosIbm860110 + "=IBM's XT BIOS of January 1986.|"
            + BiosIbm821108 + "=The first XT BIOS: 360 KB diskettes only, cassette BASIC in ROM.|"
            + BiosGlaBios + "=The free GLaBIOS (glabios.rom, 8 KB).|"
            + BiosTurboXt + "=The free Turbo XT BIOS (pcxtbios.rom, 8 KB).|"
            + BiosOwn + "=bios.rom in the ROMs folder, or --rom:bios=PATH.",
        Description = "The system BIOS: ibm-1986-05 (the default), ibm-1986-01, ibm-1982, glabios, turbo-xt, or own (bios.rom). The IBM BIOSes are the two system-board chips U19 and U18 from the ROMs folder. Changing it resets the machine.")]
    public sealed partial class PcXtMachine
    {
        // ── Fields ──

        // The 64 KB BIOS window F0000h-FFFFFh, put on the bus once; a BIOS choice refills it.
        private byte[]? _biosWindow;

        // The BIOS choice now in force (one of the Bios* values).
        private string _biosChoice = BiosIbm860509;

        // ── Constants ──

        /// <summary>The name of the BIOS choice option (<c>--bios=</c>, an .ini line <c>--bios=glabios</c>).</summary>
        public const string BiosOptionName = "bios";

        /// <summary>The IBM BIOS of 05/09/86 (the default).</summary>
        public const string BiosIbm860509 = "ibm-1986-05";

        /// <summary>The IBM BIOS of 01/10/86.</summary>
        public const string BiosIbm860110 = "ibm-1986-01";

        /// <summary>The IBM BIOS of 11/08/82.</summary>
        public const string BiosIbm821108 = "ibm-1982";

        /// <summary>The free GLaBIOS.</summary>
        public const string BiosGlaBios = "glabios";

        /// <summary>The free Turbo XT BIOS.</summary>
        public const string BiosTurboXt = "turbo-xt";

        /// <summary>The user's own BIOS file (ROM slot <c>bios</c>).</summary>
        public const string BiosOwn = "own";

        /// <summary>ROM slot: IBM 05/09/86, chip U19.</summary>
        public const string SlotIbm860509U19 = "ibm-1986-05-u19";

        /// <summary>ROM slot: IBM 05/09/86, chip U18.</summary>
        public const string SlotIbm860509U18 = "ibm-1986-05-u18";

        /// <summary>ROM slot: IBM 01/10/86, chip U19.</summary>
        public const string SlotIbm860110U19 = "ibm-1986-01-u19";

        /// <summary>ROM slot: IBM 01/10/86, chip U18.</summary>
        public const string SlotIbm860110U18 = "ibm-1986-01-u18";

        /// <summary>ROM slot: IBM 11/08/82, chip U19.</summary>
        public const string SlotIbm821108U19 = "ibm-1982-u19";

        /// <summary>ROM slot: IBM 11/08/82, chip U18.</summary>
        public const string SlotIbm821108U18 = "ibm-1982-u18";

        /// <summary>ROM slot: GLaBIOS.</summary>
        public const string SlotGlaBios = "glabios";

        /// <summary>ROM slot: the Turbo XT BIOS.</summary>
        public const string SlotTurboXt = "turbo-xt";

        /// <summary>ROM slot: the user's own BIOS file.</summary>
        public const string SlotOwnBios = "bios";

        // The ROM slot of the XT-IDE option ROM, resolved with every BIOS.
        private const string SlotXtIde = "xtide";

        // Where the BIOS window starts, and its size.
        private const uint BiosWindowStart = 0xF0000;
        private const int BiosWindowSize = 0x10000;

        // Where chip U19 and chip U18 answer (Technical Reference, System Board).
        private const uint ChipU19Address = 0xF0000;
        private const uint ChipU18Address = 0xF8000;

        // What an empty ROM socket reads on this bus (the bus's float value).
        private const byte EmptySocketByte = 0xFF;

        // ── Properties ──

        /// <summary>
        /// Gets the BIOS choice now in force: one of <see cref="BiosIbm860509"/>,
        /// <see cref="BiosIbm860110"/>, <see cref="BiosIbm821108"/>, <see cref="BiosGlaBios"/>,
        /// <see cref="BiosTurboXt"/> or <see cref="BiosOwn"/>.
        /// </summary>
        public string BiosChoice => _biosChoice;

        // ── Public methods ──

        /// <summary>
        /// Tells whether a text is one of the BIOS choices (the values of the <c>bios</c> option).
        /// </summary>
        /// <param name="value">The text.</param>
        /// <returns>True for a BIOS choice.</returns>
        public static bool IsBiosChoice(string value)
        {
            return string.Equals(value, BiosIbm860509, StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, BiosIbm860110, StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, BiosIbm821108, StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, BiosGlaBios, StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, BiosTurboXt, StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, BiosOwn, StringComparison.OrdinalIgnoreCase);
        }

        // ── Private methods ──

        // Sets the BIOS choice from a --bios= value. A choice name picks that BIOS; any other
        // text is a file (the older form --bios=PATH), which becomes the own BIOS. Returns true
        // when something changed.
        private bool SetBiosChoice(string value)
        {
            if (IsBiosChoice(value))
            {
                string choice = value.ToLowerInvariant();
                if (string.Equals(choice, _biosChoice, StringComparison.Ordinal)) return false;
                _biosChoice = choice;
                return true;
            }
            _romOverrides[SlotOwnBios] = value;
            _biosChoice = BiosOwn;
            return true;
        }

        // The ROM slots one BIOS choice takes, with the address each one is loaded at. An
        // address of uint.MaxValue means "so that it ends at FFFFFh" (the single-image BIOSes).
        private static void SlotsOf(string choice, List<string> slots, List<uint> addresses)
        {
            switch (choice)
            {
                case BiosIbm860509:
                    slots.Add(SlotIbm860509U19); addresses.Add(ChipU19Address);
                    slots.Add(SlotIbm860509U18); addresses.Add(ChipU18Address);
                    break;
                case BiosIbm860110:
                    slots.Add(SlotIbm860110U19); addresses.Add(ChipU19Address);
                    slots.Add(SlotIbm860110U18); addresses.Add(ChipU18Address);
                    break;
                case BiosIbm821108:
                    slots.Add(SlotIbm821108U19); addresses.Add(ChipU19Address);
                    slots.Add(SlotIbm821108U18); addresses.Add(ChipU18Address);
                    break;
                case BiosGlaBios:
                    slots.Add(SlotGlaBios); addresses.Add(uint.MaxValue);
                    break;
                case BiosTurboXt:
                    slots.Add(SlotTurboXt); addresses.Add(uint.MaxValue);
                    break;
                default:
                    slots.Add(SlotOwnBios); addresses.Add(uint.MaxValue);
                    break;
            }
        }

        // Resolves the ROM slots of the chosen BIOS (and the XT-IDE option ROM) through the
        // RomManager, in the machine's ROMs folder and every folder under it, and loads the
        // BIOS window. The ROM report holds only those slots, so it says what this BIOS needs.
        // When a chip of the BIOS is missing the whole window stays empty (FFh): half a BIOS
        // does not start, and the report says which file is missing.
        private void ResolveAndInstallBios()
        {
            List<string> slots = new List<string>(3);
            List<uint> addresses = new List<uint>(3);
            SlotsOf(_biosChoice, slots, addresses);

            List<RomSlotResult> report = new List<RomSlotResult>(slots.Count + 1);
            bool all = true;
            for (int i = 0; i < slots.Count; i++)
            {
                RomSlotResult r = ResolveOneSlot(slots[i]);
                report.Add(r);
                if (!r.IsSatisfied) all = false;
            }
            report.Add(ResolveOneSlot(SlotXtIde));
            SetRomReport(report);

            EnsureBiosWindow();
            byte[] window = _biosWindow!;
            Array.Fill(window, EmptySocketByte);
            _biosStart = BiosWindowStart;
            _biosEnd = BiosWindowStart + BiosWindowSize - 1;
            if (!all)
            {
                Logger.Log($"[PC/XT] BIOS '{_biosChoice}' is not complete in the ROMs folder - the machine runs but does not start (see the ROM report).", Logger.LogLevel.Warning);
                return;
            }

            for (int i = 0; i < report.Count - 1; i++)
            {
                byte[] data = report[i].Data;
                uint at = addresses[i] == uint.MaxValue
                    ? (uint)(BiosWindowStart + BiosWindowSize - data.Length)
                    : addresses[i];
                int offset = (int)(at - BiosWindowStart);
                int length = Math.Min(data.Length, BiosWindowSize - offset);
                Array.Copy(data, 0, window, offset, length);
                if (at < _biosStart || i == 0) _biosStart = at;
            }
            Logger.Log($"[PC/XT] BIOS '{_biosChoice}' installed at 0x{_biosStart:X5}-0x{_biosEnd:X5}.", Logger.LogLevel.Machine);
        }

        // One slot through the RomManager, searching the ROMs folder and the folders under it
        // (the IBM dumps sit in one folder per BIOS date).
        private RomSlotResult ResolveOneSlot(string slot)
        {
            MachineRomAttribute? attribute = MachineRomAttribute.Find(GetType(), slot);
            if (attribute == null)
            {
                throw new InvalidOperationException($"The PC/XT declares no ROM slot '{slot}'.");
            }
            return RomManager.ResolveSlot(GetType(), attribute, _romOverrides, null, searchSubfolders: true);
        }

        // Puts the 64 KB BIOS window on the bus once. The bus takes the first range that
        // covers an address, so a window put on twice would never show the second one; the
        // window's bytes are refilled instead.
        private void EnsureBiosWindow()
        {
            if (_biosWindow != null) return;
            _biosWindow = new byte[BiosWindowSize];
            Array.Fill(_biosWindow, EmptySocketByte);
            _bus.InstallFastMemory(BiosWindowStart, BiosWindowStart + BiosWindowSize - 1, _biosWindow, isReadOnly: true, name: "System BIOS");
        }
    }
}
