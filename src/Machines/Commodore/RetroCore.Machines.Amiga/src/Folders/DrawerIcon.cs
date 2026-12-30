//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;

namespace RetroCore.Machines.Amiga.Folders
{
    // Icons for drawers. The layout is that of the include files workbench/workbench.h and intuition/intuition.h.
    internal static class DrawerIcon
    {
        private const int HeaderBytes = 78;
        private const int DrawerBytes = 56;
        private const int ImageBytes = 20;
        private const int TailBytes = 6;

        private const ushort Magic = 0xE310;
        private const byte TypeDrawer = 2;

        // do_CurrentX and do_CurrentY, and the value for "Workbench finds a place".
        private const int CurrentX = 58;
        private const int CurrentY = 62;
        private const uint NoPosition = 0x80000000;

        // In the colours of Workbench 2 and 3: . grey, X black, o white, b blue.
        private static readonly string[] s_picture =
        {
            "oooooooooooooooooooooooooooooooooooooooX",
            "o......................................X",
            "o.oooooooooooooooooooooooooooooooooooX.X",
            "o.obbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbX.X",
            "o.obbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbX.X",
            "o.obbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbX.X",
            "o.obbbbbbbbbbbooooooooooooXbbbbbbbbbbX.X",
            "o.obbbbbbbbbbbo..........XbbbbbbbbbbbX.X",
            "o.obbbbbbbbbbboXXXXXXXXXXXbbbbbbbbbbbX.X",
            "o.obbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbX.X",
            "o.obbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbX.X",
            "o.oXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX.X",
            "o......................................X",
            "oXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX",
        };

        // For a drawer that has no icon.
        public static readonly byte[] Default = Draw();

        // The place an icon was saved with is a place in another window.
        public static void LetWorkbenchPlace(byte[] icon)
        {
            if (icon.Length < HeaderBytes || BinaryPrimitives.ReadUInt16BigEndian(icon) != Magic) return;
            BinaryPrimitives.WriteUInt32BigEndian(icon.AsSpan(CurrentX), NoPosition);
            BinaryPrimitives.WriteUInt32BigEndian(icon.AsSpan(CurrentY), NoPosition);
        }

        private static byte[] Draw()
        {
            int width = s_picture[0].Length;
            int height = s_picture.Length;
            int rowBytes = (width + 15) / 16 * 2;
            byte[] icon = new byte[HeaderBytes + DrawerBytes + ImageBytes + 2 * rowBytes * height + TailBytes];

            // struct DiskObject with its Gadget. A pointer that is not 0 says "this part follows".
            Word(icon, 0, Magic);
            Word(icon, 2, 1);
            Word(icon, 12, width);
            Word(icon, 14, height + 1);
            Word(icon, 16, 4);                      // GFLG_GADGIMAGE
            Word(icon, 18, 3);                      // GACT_RELVERIFY | GACT_IMMEDIATE
            Word(icon, 20, 1);                      // GTYP_BOOLGADGET
            Word(icon, 24, 1);                      // GadgetRender
            Word(icon, 46, 1);                      // UserData: the two words of Workbench 2 are at the end
            icon[48] = TypeDrawer;
            Word(icon, 68, 1);                      // do_DrawerData
            LetWorkbenchPlace(icon);

            // struct DrawerData: the window the drawer opens in.
            int window = HeaderBytes;
            Word(icon, window, 50);
            Word(icon, window + 2, 40);
            Word(icon, window + 4, 480);
            Word(icon, window + 6, 160);
            icon[window + 8] = 0xFF;
            icon[window + 9] = 0xFF;
            BinaryPrimitives.WriteUInt32BigEndian(icon.AsSpan(window + 14), 0x0240027F);
            Word(icon, window + 38, 90);
            Word(icon, window + 40, 40);
            Word(icon, window + 42, 0xFFFF);
            Word(icon, window + 44, 0xFFFF);
            Word(icon, window + 46, 1);             // WBENCHSCREEN

            // struct Image and its two bit planes.
            int image = window + DrawerBytes;
            Word(icon, image + 4, width);
            Word(icon, image + 6, height);
            Word(icon, image + 8, 2);
            Word(icon, image + 12, 1);              // ImageData
            icon[image + 14] = 3;                   // PlanePick
            int plane = image + ImageBytes;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int colour = ".Xob".IndexOf(s_picture[y][x]);
                    int at = plane + y * rowBytes + x / 8;
                    byte dot = (byte)(0x80 >> (x & 7));
                    if ((colour & 1) != 0) icon[at] |= dot;
                    if ((colour & 2) != 0) icon[at + rowBytes * height] |= dot;
                }
            }
            return icon;
        }

        private static void Word(byte[] icon, int at, int value) => BinaryPrimitives.WriteUInt16BigEndian(icon.AsSpan(at), (ushort)value);
    }
}
