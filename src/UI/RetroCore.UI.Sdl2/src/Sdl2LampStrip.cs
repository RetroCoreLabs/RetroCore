//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Machines.OperatorPanel;
using SDL2;

namespace RetroCore.UI.Sdl2
{
    /// <summary>
    /// The row of operator panel lamps along the bottom of the retrocore-cli window: a dot and the
    /// lamp's label for each lamp of the attached machine, read live every frame.
    /// </summary>
    /// <remarks>
    /// The same lamps, and the same rule for hiding them, as the desktop app's operator panel strip
    /// (the machine's <c>toolbar-panel</c> option):
    ///  - none shows nothing.
    ///  - usual always shows the lamps.
    ///  - auto shows them, but not when the machine's drawn panel is its main display.
    /// Works for every machine that implements <see cref="IOperatorPanelMachine"/>; nothing in it
    /// knows one machine. Lamp colours are the lamp's own colour, never a theme colour.
    /// </remarks>
    public sealed class Sdl2LampStrip
    {
        // ── Fields ──

        private readonly List<OperatorLamp> _lamps = new List<OperatorLamp>();
        private object? _machine;
        private string _choice = ToolbarPanelOption.Auto;
        private bool _shown;

        // Which lamps were lit when the strip was last drawn (bit i = lamp i; a lamp that cannot be
        // read counts as dark, as Draw shows it), and how many lamps there were. The window draws
        // only when something changed, so it asks LampsChanged before it draws.
        private ulong _drawnLit;
        private int _drawnCount = -1;

        // ── Constants ──

        /// <summary>
        /// Height of the strip in window pixels when it is shown.
        /// </summary>
        public const int StripHeight = 24;

        private const int DotSize = 10;
        private const int LeftMargin = 8;
        private const int GapAfterDot = 4;
        private const int GapAfterLabel = 14;

        // ── Properties ──

        /// <summary>
        /// Gets the height the strip takes from the window: <see cref="StripHeight"/> when there are
        /// lamps to show, otherwise 0.
        /// </summary>
        public int Height => _shown ? StripHeight : 0;

        /// <summary>
        /// Gets the lamps shown now, in panel order.
        /// </summary>
        public IReadOnlyList<OperatorLamp> Lamps => _lamps;

        // ── Public methods ──

        /// <summary>
        /// Collects the lamps a host shows for a machine, following its <c>toolbar-panel</c> choice.
        /// </summary>
        /// <param name="machine">
        /// The attached machine, or null.
        /// </param>
        /// <param name="choice">
        /// The machine's <c>toolbar-panel</c> choice (<see cref="ToolbarPanelOption"/>).
        /// </param>
        /// <param name="lamps">
        /// Cleared, then filled with the lamps to show; empty when none are shown.
        /// </param>
        public static void CollectLamps(object? machine, string choice, List<OperatorLamp> lamps)
        {
            lamps.Clear();
            if (choice == ToolbarPanelOption.None) return;
            if (choice != ToolbarPanelOption.Usual && OperatorPanels.IsMainDisplay(machine)) return;
            IReadOnlyList<OperatorPanelElement> panel = OperatorPanels.Of(machine);
            for (int i = 0; i < panel.Count; i++)
            {
                if (panel[i] is OperatorLamp lamp) lamps.Add(lamp);
            }
        }

        /// <summary>
        /// Reads the lamp list again when the machine or its <c>toolbar-panel</c> choice changed.
        /// </summary>
        /// <param name="machine">
        /// The attached machine, or null.
        /// </param>
        /// <param name="choice">
        /// The machine's <c>toolbar-panel</c> choice.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when the strip's <see cref="Height"/> changed, so the window size
        /// should be worked out again.
        /// </returns>
        public bool Update(object? machine, string choice)
        {
            if (ReferenceEquals(machine, _machine) && choice == _choice) return false;
            _machine = machine;
            _choice = choice;
            int before = Height;
            CollectLamps(machine, choice, _lamps);
            _shown = _lamps.Count > 0;
            return Height != before;
        }

        /// <summary>
        /// Draws the strip along the bottom of the window, each lamp lit or dark as it is now.
        /// </summary>
        /// <param name="renderer">
        /// The SDL renderer.
        /// </param>
        /// <param name="font">
        /// The TTF font for the labels.
        /// </param>
        /// <param name="windowW">
        /// Window width in pixels.
        /// </param>
        /// <param name="windowH">
        /// Window height in pixels; the strip takes its bottom <see cref="Height"/> pixels.
        /// </param>
        public void Draw(IntPtr renderer, IntPtr font, int windowW, int windowH)
        {
            _drawnLit = LitNow();
            _drawnCount = _lamps.Count;
            if (!_shown) return;
            int top = windowH - StripHeight;
            SDL.SDL_Rect bar = new SDL.SDL_Rect { x = 0, y = top, w = windowW, h = StripHeight };
            SDL.SDL_SetRenderDrawColor(renderer, 0x20, 0x20, 0x24, 0xFF);
            SDL.SDL_RenderFillRect(renderer, ref bar);

            int x = LeftMargin;
            for (int i = 0; i < _lamps.Count; i++)
            {
                OperatorLamp lamp = _lamps[i];
                bool lit;
                try
                {
                    lit = lamp.IsLit;
                }
                catch (Exception ex)
                {
                    // A lamp that cannot be read is drawn dark and says why in its label, never hidden.
                    lit = false;
                    x = DrawLabel(renderer, font, lamp.Label + " (" + ex.GetType().Name + ")", x, top);
                    continue;
                }
                LampColour(lamp.Colour, lit, out byte r, out byte g, out byte b);
                SDL.SDL_Rect dot = new SDL.SDL_Rect { x = x, y = top + (StripHeight - DotSize) / 2, w = DotSize, h = DotSize };
                SDL.SDL_SetRenderDrawColor(renderer, r, g, b, 0xFF);
                SDL.SDL_RenderFillRect(renderer, ref dot);
                x += DotSize + GapAfterDot;
                x = DrawLabel(renderer, font, lamp.Label, x, top);
            }
        }

        /// <summary>
        /// Tells whether a lamp went on or off, or the lamp list changed, since the strip was last
        /// drawn, so the window must draw again.
        /// </summary>
        /// <returns>
        /// <see langword="true"/> when the strip drawn now would look different.
        /// </returns>
        public bool LampsChanged()
        {
            if (_drawnCount != _lamps.Count) return true;

            // More than 64 lamps do not fit the bit set: such a strip is drawn every time.
            if (_lamps.Count > 64) return true;
            return LitNow() != _drawnLit;
        }

        /// <summary>
        /// Gives the colour a lamp is drawn in.
        /// </summary>
        /// <param name="colour">
        /// The lamp's colour when lit.
        /// </param>
        /// <param name="lit">
        /// Whether the lamp is lit.
        /// </param>
        /// <param name="r">
        /// Red.
        /// </param>
        /// <param name="g">
        /// Green.
        /// </param>
        /// <param name="b">
        /// Blue.
        /// </param>
        public static void LampColour(OperatorLampColour colour, bool lit, out byte r, out byte g, out byte b)
        {
            if (!lit)
            {
                // The dark lamp of the desktop app's strip.
                r = 0x3A; g = 0x3A; b = 0x3D;
                return;
            }
            switch (colour)
            {
                case OperatorLampColour.Amber: r = 0xFF; g = 0xB0; b = 0x20; break;
                case OperatorLampColour.Red: r = 0xFF; g = 0x30; b = 0x30; break;
                case OperatorLampColour.Green: r = 0x40; g = 0xFF; b = 0x50; break;
                default: r = 0xFF; g = 0xE6; b = 0x9A; break;   // warm white, as the desktop app's lit lamp
            }
        }

        // ── Private methods ──

        // Bit i set when lamp i is lit now; a lamp that cannot be read counts as dark (Draw shows it
        // dark). Only the first 64 lamps are counted (LampsChanged draws every time past that).
        private ulong LitNow()
        {
            ulong lit = 0;
            int n = _lamps.Count < 64 ? _lamps.Count : 64;
            for (int i = 0; i < n; i++)
            {
                bool on;
                try
                {
                    on = _lamps[i].IsLit;
                }
                catch (Exception)
                {
                    on = false;
                }
                if (on) lit |= 1ul << i;
            }
            return lit;
        }

        private static int DrawLabel(IntPtr renderer, IntPtr font, string text, int x, int top)
        {
            SDL.SDL_Color colour = new SDL.SDL_Color { r = 0xD0, g = 0xD0, b = 0xD8, a = 0xFF };
            IntPtr surface = SDL_ttf.TTF_RenderUTF8_Blended(font, text, colour);
            if (surface == IntPtr.Zero) return x + GapAfterLabel;
            IntPtr texture = SDL.SDL_CreateTextureFromSurface(renderer, surface);
            SDL.SDL_QueryTexture(texture, out _, out _, out int w, out int h);
            SDL.SDL_Rect dst = new SDL.SDL_Rect { x = x, y = top + (StripHeight - h) / 2, w = w, h = h };
            SDL.SDL_RenderCopy(renderer, texture, IntPtr.Zero, ref dst);
            SDL.SDL_DestroyTexture(texture);
            SDL.SDL_FreeSurface(surface);
            return x + w + GapAfterLabel;
        }
    }
}
