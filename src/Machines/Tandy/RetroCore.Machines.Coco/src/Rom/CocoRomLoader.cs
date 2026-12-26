//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Coco.Rom
{
    /// <summary>
    /// Installs the Color Computer 1/2 BASIC ROM image(s) onto the system bus as
    /// read-only overlays, plus the SAM-decoded reset-vector mirror.
    /// </summary>
    /// <remarks>
    /// CoCo (VDG-path) ROM map:
    /// <code>
    ///   $8000-$9FFF — Extended Color BASIC (8 KB, optional)
    ///   $A000-$BFFF — Color BASIC          (8 KB, required)
    ///   $C000-$FEFF — cartridge ROM        (8 or 16 KB, optional; see <see cref="FillCartridgeWindow"/>)
    ///   $FFF0-$FFFF — reset/IRQ vectors    (SAM decodes these to the ROM tail $BFF0-$BFFF)
    /// </code>
    /// A combined 16 KB image holds Extended Color BASIC at offset <c>0x0000</c>
    /// followed by Color BASIC at offset <c>0x2000</c>, and is installed as one
    /// overlay over <c>$8000-$BFFF</c>.
    ///
    /// The real MC6883 SAM decodes <c>$FFF0-$FFFF</c> and remaps the read into
    /// the BASIC ROM tail at <c>$BFF0-$BFFF</c>; without that mirror the CPU's
    /// reset sequence reads the reset vector from unmapped memory. We model the
    /// decode with a dedicated 16-byte overlay pulling from the ROM tail (the
    /// same approach as the Dragon).
    /// </remarks>
    public static class CocoRomLoader
    {
        /// <summary>Size of a single 8 KB BASIC ROM bank.</summary>
        public const int BankSize = 0x2000;

        /// <summary>Size of a combined Extended + Color BASIC 16 KB image.</summary>
        public const int CombinedSize = 0x4000;

        private const ushort ExtBasicBase = 0x8000;
        private const ushort ColorBasicBase = 0xA000;
        private const ushort RomWindowEnd = 0xBFFF;
        private const ushort VectorBase = 0xFFF0;
        private const ushort VectorEnd = 0xFFFF;
        private const int VectorBytes = 16;

        /// <summary>First address of the cartridge ROM window (the SAM's CTS select, $C000-$FEFF).</summary>
        public const ushort CartridgeBase = 0xC000;

        /// <summary>Last address of the cartridge ROM window; $FF00-$FFFF is I/O and vectors.</summary>
        public const ushort CartridgeEnd = 0xFEFF;

        /// <summary>Size of the cartridge ROM window, <c>$C000-$FEFF</c>.</summary>
        public const int CartridgeWindowSize = CartridgeEnd - CartridgeBase + 1;

        /// <summary>
        /// Install the BASIC ROM(s) and the vector mirror onto <paramref name="bus"/>.
        /// </summary>
        /// <param name="bus">The machine's system bus.</param>
        /// <param name="basicRom">
        /// The required Color BASIC image. Either an 8 KB Color-BASIC-only bank
        /// (installed at <c>$A000</c>) or a 16 KB combined Extended+Color image
        /// (installed at <c>$8000</c>).
        /// </param>
        /// <param name="extBasicRom">
        /// The optional 8 KB Extended Color BASIC bank (installed at <c>$8000</c>).
        /// Ignored when <paramref name="basicRom"/> is a 16 KB combined image.
        /// </param>
        /// <returns><c>true</c> when the required Color BASIC image was installed.</returns>
        public static bool Install(SystemBus.SystemBus bus, byte[]? basicRom, byte[]? extBasicRom)
        {
            if (bus == null) return false;
            if (basicRom == null || basicRom.Length == 0) return false;

            if (basicRom.Length >= CombinedSize)
            {
                // Combined 16 KB image — Extended at $8000, Color at $A000, in one overlay.
                byte[] combined = Exactly(basicRom, CombinedSize);
                bus.InstallOverlay(ExtBasicBase, RomWindowEnd, combined, readOnly: true, "BASIC_ROM_16K", enabled: true);
            }
            else
            {
                // 8 KB Color BASIC at $A000-$BFFF.
                byte[] colorBank = Exactly(basicRom, BankSize);
                bus.InstallOverlay(ColorBasicBase, RomWindowEnd, colorBank, readOnly: true, "ColorBASIC", enabled: true);

                // Optional 8 KB Extended Color BASIC at $8000-$9FFF.
                if (extBasicRom != null && extBasicRom.Length > 0)
                {
                    byte[] extBank = Exactly(extBasicRom, BankSize);
                    bus.InstallOverlay(ExtBasicBase, 0x9FFF, extBank, readOnly: true, "ExtendedColorBASIC", enabled: true);
                }
            }

            // Vector mirror — copy the 16 bytes the SAM aliases from $BFF0-$BFFF.
            // After the overlays above are installed, those addresses already
            // read the Color BASIC tail through the bus.
            byte[] vectorMirror = new byte[VectorBytes];
            for (int i = 0; i < VectorBytes; i++)
            {
                vectorMirror[i] = bus.ReadMemory((uint)(0xBFF0 + i));
            }

            bus.InstallOverlay(VectorBase, VectorEnd, vectorMirror, readOnly: true, "VectorMirror", enabled: true);
            return true;
        }

        /// <summary>
        /// Fill the cartridge window buffer from a cartridge ROM image.
        /// </summary>
        /// <remarks>
        /// The cartridge gets the window's select line and the low address lines its ROM has, so an 8 KB ROM repeats
        /// every 8 KB through <c>$C000-$FEFF</c>; a 16 KB ROM fills it once. That is the same masking the CoCo 3's
        /// GIME applies to its cartridge ROM. Extended Color BASIC finds a disk ROM by its first two bytes, "DK", at
        /// <c>$C000</c> and then jumps to <c>$C002</c> (extbas.asm: <c>LDX #$444B / CMPX DOSBAS / LBEQ DOSBAS+2</c>).
        /// </remarks>
        /// <param name="window">The <see cref="CartridgeWindowSize"/>-byte buffer behind the cartridge overlay.</param>
        /// <param name="rom">The cartridge ROM image; its length must be a power of two.</param>
        /// <exception cref="System.ArgumentException">The ROM is empty or its length is not a power of two.</exception>
        public static void FillCartridgeWindow(byte[] window, byte[] rom)
        {
            if (rom == null || rom.Length == 0 || (rom.Length & (rom.Length - 1)) != 0)
            {
                throw new System.ArgumentException("A cartridge ROM must be 8 KB or 16 KB (a power of two in size).", nameof(rom));
            }

            int mask = rom.Length - 1;
            for (int i = 0; i < window.Length; i++)
            {
                window[i] = rom[i & mask];
            }
        }

        /// <summary>
        /// Return <paramref name="source"/> as an array of exactly
        /// <paramref name="length"/> bytes — the original when it already
        /// matches, otherwise a truncated / zero-padded copy.
        /// </summary>
        private static byte[] Exactly(byte[] source, int length)
        {
            if (source.Length == length) return source;

            byte[] sized = new byte[length];
            int copy = source.Length < length ? source.Length : length;
            System.Array.Copy(source, 0, sized, 0, copy);
            return sized;
        }
    }
}
