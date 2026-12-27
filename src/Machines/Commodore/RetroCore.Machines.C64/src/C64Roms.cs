//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.C64
{
    /// <summary>
    /// The three ROM chips of the C64: BASIC, KERNAL and the character ROM.
    /// </summary>
    /// <remarks>
    /// The contents are Commodore's copyright and are not in this repository. A ROM that is missing is
    /// filled with zeros, so the machine can still be built, and <see cref="Report"/> says so.
    /// </remarks>
    internal sealed class C64Roms
    {
        private const string BasicSlot = "basic";
        private const string KernalSlot = "kernal";
        private const string CharGenSlot = "chargen";

        // The character ROM the machine was built with, for the choice "default".
        private readonly byte[] _charGenAsBuilt;

        /// <summary>Takes the ROM contents given.</summary>
        /// <param name="basic">BASIC ROM, 8 KB, or null when missing.</param>
        /// <param name="kernal">KERNAL ROM, 8 KB, or null when missing.</param>
        /// <param name="charGen">Character ROM, 4 KB, or null when missing.</param>
        internal C64Roms(byte[]? basic, byte[]? kernal, byte[]? charGen)
        {
            Basic = Fit(basic, 0x2000);
            Kernal = Fit(kernal, 0x2000);
            CharGen = Fit(charGen, 0x1000);
            _charGenAsBuilt = (byte[])CharGen.Clone();
            Report = new[]
            {
                Status(BasicSlot, "BASIC ROM — c64-basic.rom / basic.901226-01.bin", basic),
                Status(KernalSlot, "KERNAL ROM — c64-kernal.rom / kernal.901227-03.bin", kernal),
                Status(CharGenSlot, "Character ROM — c64-chargen.rom / characters.901225-01.bin", charGen),
            };
        }

        /// <summary>Gets the BASIC ROM.</summary>
        internal byte[] Basic { get; }

        /// <summary>Gets the KERNAL ROM.</summary>
        internal byte[] Kernal { get; }

        /// <summary>Gets the character ROM. Its contents change when another version is chosen.</summary>
        internal byte[] CharGen { get; }

        /// <summary>Gets which ROMs were found, for the host's warning.</summary>
        internal RomSlotResult[] Report { get; }

        /// <summary>
        /// Finds the ROMs: as chosen in the ROM Manager, else by file name in the machine's ROMs folder.
        /// </summary>
        /// <returns>The ROMs; the ones not found are empty.</returns>
        internal static C64Roms FromRomFolder()
        {
            IReadOnlyList<RomSlotResult> chosen = RomManager.Resolve(typeof(C64Machine));
            return new C64Roms(
                Find(chosen, BasicSlot, "c64-basic.rom", "basic.901226-01.bin"),
                Find(chosen, KernalSlot, "c64-kernal.rom", "kernal.901227-03.bin"),
                Find(chosen, CharGenSlot, "c64-chargen.rom", "characters.901225-01.bin"));
        }

        /// <summary>
        /// Puts another version of the character ROM in place. Nothing changes when it is not found.
        /// </summary>
        /// <param name="id">
        /// <c>default</c> for the one the machine was built with, or the short name of a version in the
        /// ROMs folder (<see cref="RomVariantCatalogue.FindPresent"/>).
        /// </param>
        /// <exception cref="ArgumentException">
        /// No file in the ROMs folder holds that version, or it has the wrong size.
        /// </exception>
        internal void SelectCharacterRom(string id)
        {
            byte[] chosen = string.Equals(id, RomVariantCatalogue.DefaultChoice, StringComparison.OrdinalIgnoreCase)
                ? _charGenAsBuilt
                : RomVariantCatalogue.Find(typeof(C64Machine), CharGenSlot, id).Data;
            if (chosen.Length != CharGen.Length)
            {
                throw new ArgumentException("The character ROM '" + id + "' is " + chosen.Length
                    + " bytes; the C64 character ROM is " + CharGen.Length + " bytes.");
            }
            Array.Copy(chosen, CharGen, CharGen.Length);
        }

        private static byte[]? Find(IReadOnlyList<RomSlotResult> chosen, string slot, params string[] fileNames)
        {
            for (int i = 0; i < chosen.Count; i++)
            {
                if (string.Equals(chosen[i].Slot, slot, StringComparison.OrdinalIgnoreCase)
                    && chosen[i].Data != null && chosen[i].Data.Length > 0)
                {
                    return chosen[i].Data;
                }
            }

            bool found = MachineBase.TryLoadFirmwareByFilename(typeof(C64Machine), RetroCorePaths.GetMachineHome("C64"),
                fileNames, out byte[] data, out _);
            return found && data.Length > 0 ? data : null;
        }

        private static byte[] Fit(byte[]? source, int size)
        {
            byte[] rom = new byte[size];
            if (source != null)
            {
                Array.Copy(source, rom, Math.Min(source.Length, size));
            }
            return rom;
        }

        private static RomSlotResult Status(string slot, string description, byte[]? data)
        {
            if (data != null && data.Length > 0)
            {
                return new RomSlotResult(slot, RomSlotState.Resolved, required: true, description, null, data, null, "loaded");
            }
            return new RomSlotResult(slot, RomSlotState.Missing, required: true, description,
                null, Array.Empty<byte>(), null,
                "not found — drop the genuine Commodore ROM into the C64 ROMs folder");
        }
    }
}
