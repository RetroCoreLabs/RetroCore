//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Amiga.Keyboard
{
    /// <summary>
    /// One Amiga model's keyboard: where the keys sit, how big they are and what colours they have.
    /// </summary>
    /// <remarks>
    /// Places are in key units, one unit being the width of a letter key. They were found by laying such a
    /// grid over photographs; every key edge falls on a quarter of a unit:
    ///  - A500: an A500 with the American keyboard (Big Book of Amiga Hardware, A500 page) and an A500
    ///    Plus seen from right above (Wikimedia Commons, "Commodore Amiga 500+.jpg").
    ///  - A1000: "Amiga 1000 Mitsumi keyboard top.jpg" on Wikimedia Commons.
    /// The A2000, A3000 and A4000 have the keys of the A500: "Amiga 2000 computer (filtered sharpened).jpg"
    /// and "Amiga 4000 desktop original.png" on Wikimedia Commons, "A3000 keyboard" in the Big Book.
    /// The A4000 picture is small: it shows the arrangement and the colours, not the print.
    /// Colours are measured on the same photographs. Where the light is not white, they are scaled so
    /// that the light keys come out like those of the A500, or the white background white.
    /// </remarks>
    internal sealed class AmigaKeyboardModel
    {
        private const uint Black = 0xFF202020;

        // The keys that do not type a character are darker: ` and most codes above Space, but not the
        // cursor keys.
        private static readonly KeyCodes[] s_darkKeys = { new KeyCodes(0x00, 0x00), new KeyCodes(0x41, 0x4A), new KeyCodes(0x50, 0x67) };

        private static readonly KeySize[] s_a500Sizes =
        {
            new KeySize(0x00, 0x00, 1.5),       // ` ~
            new KeySize(0x0F, 0x0F, 2),         // pad 0
            new KeySize(0x40, 0x40, 9),         // Space
            new KeySize(0x42, 0x42, 2),         // Tab
            new KeySize(0x43, 0x43, 1, 2),      // pad Enter
            new KeySize(0x46, 0x46, 1.5),       // Del
            new KeySize(0x5F, 0x5F, 1.5),       // Help
            new KeySize(0x50, 0x59, 1.25),      // F1 to F10
            new KeySize(0x61, 0x61, 2.75),      // right Shift
            new KeySize(0x63, 0x67, 1.25),      // Ctrl, Alt and Amiga keys
        };

        // Return is an L: wide at the bottom on the American keyboard, wide at the top on the Nordic
        // ones. A key here is a rectangle, so Return is the whole rectangle and comes first; the key in
        // its cut-out corner is drawn over it and takes the clicks there.
        private static readonly KeyPlaces s_a500American = A500Places(
            new[] { new KeyRow(1, 13.25, 0x44), new KeyRow(3, 0, 0x60) },
            new[] { new KeySize(0x44, 0x44, 2.25, 2), new KeySize(0x60, 0x60, 2.75) });

        // Two more keys, $2B beside Return and $30 beside the left Shift.
        private static readonly KeyPlaces s_a500Nordic = A500Places(
            new[] { new KeyRow(1, 14, 0x44), new KeyRow(2, 13.25, 0x2B), new KeyRow(3, 0, 0x60, 0x30) },
            new[] { new KeySize(0x44, 0x44, 1.5, 2), new KeySize(0x60, 0x60, 1.75) });

        public static readonly AmigaKeyboardModel A500 = new AmigaKeyboardModel("amiga500", "Amiga 500", s_a500American, s_a500Nordic)
        {
            HasFrontPrint = true,
        };

        // Built in like the A500's, with the same keys. Print on the front of the pad keys: not known.
        public static readonly AmigaKeyboardModel A1200 = new AmigaKeyboardModel("amiga1200", "Amiga 1200", s_a500American, s_a500Nordic);

        // The photograph has a pink tint. The step from the light keys to the dark ones is that of the
        // A500; whether the shade is the same is not known.
        public static readonly AmigaKeyboardModel A2000 = new AmigaKeyboardModel("amiga2000", "Amiga 2000", s_a500American, s_a500Nordic)
        {
            HasFrontPrint = true,
        };

        public static readonly AmigaKeyboardModel A3000 = new AmigaKeyboardModel("amiga3000", "Amiga 3000", s_a500American, s_a500Nordic)
        {
            DarkCap = "#B1AF9A",
            HasFrontPrint = true,
        };

        // The colours measure like the A500's. Print on the front of the pad keys: not known.
        public static readonly AmigaKeyboardModel A4000 = new AmigaKeyboardModel("amiga4000", "Amiga 4000", s_a500American, s_a500Nordic);

        // Known with American print only. The space bar of the photographed one has turned yellow; it is
        // drawn in the colour of the other keys.
        public static readonly AmigaKeyboardModel A1000 = new AmigaKeyboardModel("amiga1000", "Amiga 1000", A1000Places(), null)
        {
            LightCap = "#CAC1B6",
            CaseColour = "#D3CAB5",
            DarkCap = "#9B9286",
            DarkKeys = new[] { new KeyCodes(0x45, 0x46), new KeyCodes(0x50, 0x59) },
            Print = 0xFF303235,
            AmigaPrint = 0xFFA32734,
            OwnPrint = new[]
            {
                new KeyPrint(0x0D, "\\", "|"),
                new KeyPrint(0x41, "BACK\nSPACE"),
                new KeyPrint(0x42, "TAB"),
                new KeyPrint(0x43, "ENTER"),
                new KeyPrint(0x44, "RETURN"),
                new KeyPrint(0x45, "ESC"),
                new KeyPrint(0x46, "DEL"),
                new KeyPrint(0x5F, "HELP"),
                new KeyPrint(0x60, "SHIFT"),
                new KeyPrint(0x61, "SHIFT"),
                new KeyPrint(0x62, "CAPS\nLOCK"),
                new KeyPrint(0x63, "CTRL"),
                new KeyPrint(0x64, "ALT"),
                new KeyPrint(0x65, "ALT"),
            },
        };

        private readonly KeyPlaces _american;
        private readonly KeyPlaces? _nordic;

        private AmigaKeyboardModel(string id, string name, KeyPlaces american, KeyPlaces? nordic)
        {
            Id = id;
            Name = name;
            _american = american;
            _nordic = nordic;
        }

        public string Id { get; }

        public string Name { get; }

        public string LightCap { get; private init; } = "#ECE9E3";

        public string DarkCap { get; private init; } = "#BEB8A2";

        public string CaseColour { get; private init; } = "#C5BFAC";

        public uint Print { get; private init; } = Black;

        // The colour of the A on the two Amiga keys.
        public uint AmigaPrint { get; private init; } = Black;

        // The number pad's keys have a second print on their front.
        public bool HasFrontPrint { get; private init; }

        // Print that is this model's own, in every country.
        public KeyPrint[] OwnPrint { get; private init; } = System.Array.Empty<KeyPrint>();

        private KeyCodes[] DarkKeys { get; init; } = s_darkKeys;

        // Null when this model's keyboard for the country is not known.
        public KeyPlaces? PlacesFor(KeyboardCountry country)
        {
            if (country == KeyboardCountry.American) return _american;
            // The British keyboard has the American keys.
            return country == KeyboardCountry.British && _nordic != null ? _american : _nordic;
        }

        public bool IsDark(byte code, KeyboardCountry country)
        {
            // Caps Lock is light on the photographed Danish A500 and Norwegian A3000, and dark on the
            // American and British ones and on a Swedish A1200.
            if (code == 0x62 && (country == KeyboardCountry.Danish || country == KeyboardCountry.Norwegian)) return false;
            for (int i = 0; i < DarkKeys.Length; i++)
            {
                if (code >= DarkKeys[i].First && code <= DarkKeys[i].Last) return true;
            }
            return false;
        }

        // The two versions differ in Return, the left Shift and the extra keys; the rest is the same.
        private static KeyPlaces A500Places(KeyRow[] ownRows, KeySize[] ownSizes)
        {
            KeyRow[] sameRows =
            {
                new KeyRow(0, 0, 0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x41),
                new KeyRow(1, 0, 0x42, 0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18, 0x19, 0x1A, 0x1B),
                new KeyRow(2, 0, 0x63, 0x62, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x29, 0x2A),
                new KeyRow(3, 2.75, 0x31, 0x32, 0x33, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3A, 0x61),
                new KeyRow(4, 0.75, 0x64, 0x66, 0x40, 0x67, 0x65),
            };
            // The gap between the function keys and the rows below is 0.4 of a key.
            KeyGroup[] groups =
            {
                new KeyGroup("Function keys", 0, 0, new KeyRow(0, 0, 0x45), new KeyRow(0, 1.5, 0x50, 0x51, 0x52, 0x53, 0x54),
                    new KeyRow(0, 8.25, 0x55, 0x56, 0x57, 0x58, 0x59)),
                new KeyGroup("Typewriter", 1.4, 0, [.. ownRows, .. sameRows]),
                new KeyGroup("Cursor keys", 1.4, 16, new KeyRow(0, 0, 0x46, 0x5F), new KeyRow(2, 1, 0x4C), new KeyRow(3, 0, 0x4F, 0x4D, 0x4E)),
                new KeyGroup("Number pad", 1.4, 19.5, new KeyRow(0, 0, 0x5A, 0x5B, 0x5C, 0x5D), new KeyRow(1, 0, 0x3D, 0x3E, 0x3F, 0x4A),
                    new KeyRow(2, 0, 0x2D, 0x2E, 0x2F, 0x5E), new KeyRow(3, 0, 0x1D, 0x1E, 0x1F, 0x43), new KeyRow(4, 0, 0x0F, 0x3C)),
            };
            return new KeyPlaces(groups, [.. ownSizes, .. s_a500Sizes]);
        }

        private static KeyPlaces A1000Places()
        {
            KeyGroup[] groups =
            {
                new KeyGroup("Function keys", 0, 0, new KeyRow(0, 0, 0x45), new KeyRow(0, 1.5, 0x50, 0x51, 0x52, 0x53, 0x54),
                    new KeyRow(0, 8.25, 0x55, 0x56, 0x57, 0x58, 0x59), new KeyRow(0, 15, 0x46)),
                new KeyGroup("Typewriter", 1, 0,
                    new KeyRow(1, 13, 0x44),
                    new KeyRow(0, 0, 0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x41),
                    new KeyRow(1, 0, 0x42, 0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18, 0x19, 0x1A, 0x1B),
                    new KeyRow(2, 0, 0x63, 0x62, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x29, 0x2A),
                    new KeyRow(3, 0, 0x60, 0x31, 0x32, 0x33, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3A, 0x61),
                    new KeyRow(4, 1.25, 0x64, 0x66, 0x40, 0x67, 0x65)),
                new KeyGroup("Cursor keys", 1, 14.5, new KeyRow(1, 0.5, 0x5F), new KeyRow(2, 0.5, 0x4C), new KeyRow(3, 0, 0x4F, 0x4E),
                    new KeyRow(4, 0.5, 0x4D)),
                new KeyGroup("Number pad", 1, 17, new KeyRow(0, 0, 0x3D, 0x3E, 0x3F), new KeyRow(1, 0, 0x2D, 0x2E, 0x2F),
                    new KeyRow(2, 0, 0x1D, 0x1E, 0x1F), new KeyRow(3, 0, 0x0F, 0x3C), new KeyRow(4, 0, 0x4A, 0x43)),
            };
            KeySize[] sizes =
            {
                new KeySize(0x00, 0x00, 1.25),      // ` ~
                new KeySize(0x0F, 0x0F, 2),         // pad 0
                new KeySize(0x40, 0x40, 7.5),       // Space
                new KeySize(0x41, 0x42, 1.75),      // Backspace, Tab
                new KeySize(0x43, 0x43, 2),         // pad Enter
                new KeySize(0x44, 0x44, 2, 2),      // Return
                new KeySize(0x50, 0x59, 1.25),      // F1 to F10
                new KeySize(0x60, 0x60, 2.5),       // left Shift
                new KeySize(0x61, 0x61, 2),         // right Shift
                new KeySize(0x64, 0x67, 1.25),      // Alt and Amiga keys
            };
            return new KeyPlaces(groups, sizes);
        }

        // ── The parts of the tables ─────────────────────────────────────────

        // Key codes from one to another, both included.
        internal readonly record struct KeyCodes(byte First, byte Last);

        internal readonly record struct KeySize(byte First, byte Last, double Width, double Height = 1);

        internal sealed class KeyPrint
        {
            public KeyPrint(byte code, params string[] print)
            {
                Code = code;
                Print = print;
            }

            public byte Code { get; }

            // As AmigaKeyPrint.On gives it.
            public string[] Print { get; }
        }

        // Keys side by side, from a place within the group.
        internal sealed class KeyRow
        {
            public KeyRow(double row, double column, params byte[] codes)
            {
                Row = row;
                Column = column;
                Codes = codes;
            }

            public double Row { get; }

            public double Column { get; }

            public byte[] Codes { get; }
        }

        internal sealed class KeyGroup
        {
            public KeyGroup(string name, double row, double column, params KeyRow[] rows)
            {
                Name = name;
                Row = row;
                Column = column;
                Rows = rows;
            }

            public string Name { get; }

            public double Row { get; }

            public double Column { get; }

            public KeyRow[] Rows { get; }
        }

        internal sealed class KeyPlaces
        {
            private static readonly KeySize s_letterKey = new KeySize(0, 0xFF, 1);
            private readonly KeySize[] _sizes;

            public KeyPlaces(KeyGroup[] groups, KeySize[] sizes)
            {
                Groups = groups;
                _sizes = sizes;
            }

            public KeyGroup[] Groups { get; }

            public KeySize SizeOf(byte code)
            {
                for (int i = 0; i < _sizes.Length; i++)
                {
                    if (code >= _sizes[i].First && code <= _sizes[i].Last) return _sizes[i];
                }
                return s_letterKey;
            }
        }
    }
}
