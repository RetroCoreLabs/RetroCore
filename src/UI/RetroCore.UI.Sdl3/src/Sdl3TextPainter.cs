//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

using RetroCore.Chips.Terminal.FontBitmaps;

using SDL3;

namespace RetroCore.UI.Sdl3
{
    /// <summary>
    /// Draws text in an SDL window with letters that are inside the program: the Tandberg TDV 2200 terminal
    /// font of <see cref="TerminalFont"/>, 8 dots wide and 16 high.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Why not SDL3_ttf: retrocore-cli is one file. On Linux and macOS SDL3_ttf is a library of the system, and
    /// the program stopped at start when it, or a .ttf file, was not there (seen 2026-12-28 on a computer
    /// without SDL3_ttf).
    /// </para>
    /// <para>
    /// The letters are drawn once into one texture, white on clear, and each character is a copy of its piece in
    /// the wanted colour, so drawing a line allocates nothing.
    /// </para>
    /// </remarks>
    public sealed class Sdl3TextPainter
    {
        // ── Constants ──

        /// <summary>
        /// The width of every character, in pixels.
        /// </summary>
        public const int CharWidth = 8;

        /// <summary>
        /// The height of a character, in pixels.
        /// </summary>
        public const int CharHeight = 16;

        // The font's table holds 1018 pictures; the first 512 have every letter and sign mapped here.
        private const int GlyphCount = 512;
        private const int GlyphsAcross = 32;
        private const int SheetWidth = GlyphsAcross * CharWidth;
        private const int SheetHeight = GlyphCount / GlyphsAcross * CharHeight;

        // Characters outside ASCII and where their picture is in the font's table. Read from a drawing of the
        // whole table (2026-12-28); the table itself carries no names.
        private const string OtherCharacters = "ÄÅÉÜÆØŒÇüùçßñæäàáâãåëèéêïöøœôÖÑÃòìõ£§°©±≈≠≤≥€¬÷·•×¢¥¶«»¿¡→←↑↓─└┴┘├┼┤┌┬┐│║█ÀÁÂ½¼¾";
        private static readonly ushort[] OtherGlyphs =
        {
            1, 2, 3, 4, 5, 6, 7, 9, 10, 11, 12, 13, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31,
            268, 284, 286, 282, 283, 288,
            244, 245, 276, 246, 214, 215, 221, 219, 220, 217, 218, 206, 205, 240, 390, 385, 386, 391, 388, 392, 312, 313,
            249, 250, 251, 252,
            224, 225, 226, 227, 228, 229, 230, 231, 232, 233, 234, 223, 200,
            320, 321, 322, 394, 396, 398,
        };

        // Signs the font has no picture of, each with the plain character that stands in for it. One for one,
        // so a character is always one cell wide and the caret and the selection stay right.
        private const string ReplacedCharacters = "…–—‘’“”";
        private const string Replacements = ".--''\"\"";

        private static readonly Dictionary<char, ushort> GlyphOfOther = BuildOtherTable();

        // ── Private fields ──

        private readonly IntPtr _renderer;
        private IntPtr _sheet;

        // ── Constructors ──

        /// <summary>
        /// Creates a painter for a renderer. The letters are made on the first text drawn.
        /// </summary>
        /// <param name="renderer">
        /// The SDL renderer of the window; <see cref="IntPtr.Zero"/> when there is no window, and then nothing
        /// is drawn.
        /// </param>
        public Sdl3TextPainter(IntPtr renderer)
        {
            _renderer = renderer;
        }

        // ── Public methods ──

        /// <summary>
        /// The width of a text in pixels.
        /// </summary>
        /// <param name="text">
        /// The text.
        /// </param>
        /// <returns>
        /// Its width; every character is <see cref="CharWidth"/> wide.
        /// </returns>
        public static int Measure(string? text)
        {
            return text == null ? 0 : text.Length * CharWidth;
        }

        /// <summary>
        /// Which picture of the font shows a character.
        /// </summary>
        /// <param name="c">
        /// The character.
        /// </param>
        /// <returns>
        /// The place of the picture in the font's table; the question mark's for a character it has none of.
        /// </returns>
        public static int GlyphFor(char c)
        {
            if (c == ' ' || c == '\t' || c == '\u00A0')
            {
                return 0;
            }
            // The control codes' places hold accented letters, so a control code must not be looked up as it is.
            if (c > ' ' && c < 0x7F)
            {
                return c;
            }
            return GlyphOfOther.TryGetValue(c, out ushort glyph) ? glyph : '?';
        }

        /// <summary>
        /// The dots of all letters, white where a dot is set and clear elsewhere.
        /// </summary>
        /// <param name="width">
        /// The width of the picture in pixels.
        /// </param>
        /// <param name="height">
        /// The height of the picture in pixels.
        /// </param>
        /// <returns>
        /// The pixels, row by row, as 0xAARRGGBB.
        /// </returns>
        public static uint[] BuildSheet(out int width, out int height)
        {
            width = SheetWidth;
            height = SheetHeight;
            uint[] pixels = new uint[SheetWidth * SheetHeight];
            TerminalFont font = new TerminalFont(FontStyle.TandbergTDV2200);
            Span<ushort> rows = stackalloc ushort[CharHeight];
            for (int glyph = 0; glyph < GlyphCount; glyph++)
            {
                rows.Clear();
                font.GetFontBitsInto((ushort)glyph, 0, rows);
                int left = glyph % GlyphsAcross * CharWidth;
                int top = glyph / GlyphsAcross * CharHeight;
                for (int y = 0; y < CharHeight; y++)
                {
                    for (int x = 0; x < CharWidth; x++)
                    {
                        // The leftmost dot is bit 7: the font is 8 dots wide.
                        if ((rows[y] & (0x80 >> x)) != 0)
                        {
                            pixels[(top + y) * SheetWidth + left + x] = 0xFFFFFFFF;
                        }
                    }
                }
            }
            return pixels;
        }

        /// <summary>
        /// Draws one line of text.
        /// </summary>
        /// <param name="text">
        /// The text.
        /// </param>
        /// <param name="colour">
        /// Its colour.
        /// </param>
        /// <param name="x">
        /// The left edge in pixels.
        /// </param>
        /// <param name="y">
        /// The top edge in pixels.
        /// </param>
        public void Draw(string? text, SDL.Color colour, int x, int y)
        {
            if (string.IsNullOrEmpty(text) || _renderer == IntPtr.Zero || !MakeSheet())
            {
                return;
            }
            SDL.SetTextureColorMod(_sheet, colour.R, colour.G, colour.B);
            SDL.SetTextureAlphaMod(_sheet, colour.A);
            for (int i = 0; i < text.Length; i++)
            {
                int glyph = GlyphFor(text[i]);
                if (glyph == 0)
                {
                    continue;
                }
                SDL.FRect from = new SDL.FRect { X = glyph % GlyphsAcross * CharWidth, Y = glyph / GlyphsAcross * CharHeight, W = CharWidth, H = CharHeight };
                SDL.FRect to = new SDL.FRect { X = x + i * CharWidth, Y = y, W = CharWidth, H = CharHeight };
                SDL.RenderTexture(_renderer, _sheet, in from, in to);
            }
        }

        /// <summary>
        /// Gives the texture of the letters back. Call it before the renderer goes away.
        /// </summary>
        public void Release()
        {
            if (_sheet != IntPtr.Zero)
            {
                SDL.DestroyTexture(_sheet);
                _sheet = IntPtr.Zero;
            }
        }

        // ── Private methods ──

        private static Dictionary<char, ushort> BuildOtherTable()
        {
            Dictionary<char, ushort> table = new Dictionary<char, ushort>(OtherCharacters.Length + ReplacedCharacters.Length);
            for (int i = 0; i < OtherCharacters.Length; i++)
            {
                table[OtherCharacters[i]] = OtherGlyphs[i];
            }
            for (int i = 0; i < ReplacedCharacters.Length; i++)
            {
                table[ReplacedCharacters[i]] = Replacements[i];
            }
            return table;
        }

        // Puts the letters into a texture, once.
        private bool MakeSheet()
        {
            if (_sheet != IntPtr.Zero)
            {
                return true;
            }
            uint[] pixels = BuildSheet(out int width, out int height);
            _sheet = SDL.CreateTexture(_renderer, SDL.PixelFormat.ARGB8888, SDL.TextureAccess.Static, width, height);
            if (_sheet == IntPtr.Zero)
            {
                return false;
            }
            GCHandle pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try
            {
                SDL.UpdateTexture(_sheet, IntPtr.Zero, pin.AddrOfPinnedObject(), width * sizeof(uint));
            }
            finally
            {
                pin.Free();
            }
            SDL.SetTextureBlendMode(_sheet, SDL.BlendMode.Blend);
            // One dot of the letter is one pixel of the window: never smoothed.
            SDL.SetTextureScaleMode(_sheet, SDL.ScaleMode.Nearest);
            return true;
        }
    }
}
