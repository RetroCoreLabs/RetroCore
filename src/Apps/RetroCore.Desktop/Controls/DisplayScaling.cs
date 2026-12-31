//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// How a machine's framebuffer is fitted into the space it is drawn in.
    /// </summary>
    public enum DisplayScalingMode
    {
        /// <summary>
        /// Whole-number multiples of the source pixel only.
        /// </summary>
        /// <remarks>
        /// Every guest pixel becomes the same number of host pixels, so the image stays perfectly
        /// sharp. The cost is that up to a whole step of the screen can go unused: a machine whose
        /// image already fills more than half the window cannot double, so it stays at 1x with the
        /// rest of the screen empty. An image that does not fit at 1x is made smaller until it does.
        /// </remarks>
        Integer = 0,

        /// <summary>
        /// As large as fits, keeping the shape, without rounding to whole pixels.
        /// </summary>
        /// <remarks>
        /// Fills the space properly at any window size. Guest pixels no longer land on whole host
        /// pixels, so the image is interpolated and slightly soft — the usual trade.
        ///
        /// <para>This is the "keep aspect ratio" (letterbox) mode in Preferences: bars fill
        /// whatever the shape of the window leaves over. Without smoothing, a scale that is not a
        /// whole number makes some guest pixels one host pixel wide and some two, so text strokes
        /// come out uneven; that is why it is not the default.</para>
        /// </remarks>
        Fill = 1,

        /// <summary>
        /// Every pixel of the space is used, each axis scaled on its own.
        /// </summary>
        /// <remarks>
        /// No bars at all, at the cost of the machine's shape: a 4:3 screen in a 16:9 window comes
        /// out wide. Some users want exactly that on a full-screen monitor, which is why every
        /// emulator offers it, but it is never the default.
        /// </remarks>
        Stretch = 2,
    }

    /// <summary>
    /// Works out where and how large to draw a machine's framebuffer.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this is its own type</b></para>
    /// It was inline in the control's Render, where the only way to find out what it did was to
    /// open a window and look. Reported 2026-09-09: full screen left the compact Macintosh drawn
    /// small with the rest of the screen empty. The arithmetic is short and the failure is a
    /// number, so it belongs somewhere it can be checked at the sizes that go wrong.
    ///
    /// <para><b>The aspect factor is not a zoom</b></para>
    /// The source is first stretched by its pixel-aspect factors, which exist for machines whose
    /// pixels are not square. That product is what gets scaled. A machine that declares a factor
    /// it does not need is asking to be drawn bigger before scaling begins, and that eats the
    /// headroom the integer scale needs — which is exactly how a 512x342 Macintosh with a
    /// declared 2x2 ended up stuck at one step on a 1920x1080 screen.
    /// </remarks>
    public static class DisplayScaling
    {
        /// <summary>Config-file name for <see cref="DisplayScalingMode.Fill"/> (keep aspect ratio).</summary>
        public const string FitName = "fit";

        /// <summary>Config-file name for <see cref="DisplayScalingMode.Stretch"/>.</summary>
        public const string StretchName = "stretch";

        /// <summary>Config-file name for <see cref="DisplayScalingMode.Integer"/>.</summary>
        public const string IntegerName = "integer";

        /// <summary>
        /// The mode a fresh install uses: whole pixel multiples, sharp.
        /// </summary>
        /// <remarks>
        /// It was keep-aspect-ratio for one day (2026-10-24). With smoothing off that drew a
        /// 1152x900 Sun-3 screen at about 1.27x, every glyph stroke uneven; integer was the
        /// behaviour before the setting existed, and it is again.
        /// </remarks>
        public const DisplayScalingMode DefaultMode = DisplayScalingMode.Integer;

        /// <summary>
        /// Reads a scaling mode as written in the global config file.
        /// </summary>
        /// <param name="name">
        /// <c>fit</c>, <c>stretch</c> or <c>integer</c>, any case; <see langword="null"/> or
        /// anything else gives <see cref="DefaultMode"/>.
        /// </param>
        /// <returns>
        /// The matching mode.
        /// </returns>
        /// <remarks>
        /// Unknown text falls back rather than throwing: a hand-edited config must never stop
        /// the program from starting, and the default is the safe picture.
        /// </remarks>
        public static DisplayScalingMode ParseName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return DefaultMode;
            string trimmed = name.Trim();
            if (string.Equals(trimmed, StretchName, System.StringComparison.OrdinalIgnoreCase)) return DisplayScalingMode.Stretch;
            if (string.Equals(trimmed, IntegerName, System.StringComparison.OrdinalIgnoreCase)) return DisplayScalingMode.Integer;
            if (string.Equals(trimmed, FitName, System.StringComparison.OrdinalIgnoreCase)) return DisplayScalingMode.Fill;
            return DefaultMode;
        }

        /// <summary>
        /// Writes a scaling mode the way the global config file stores it.
        /// </summary>
        /// <param name="mode">The mode to name.</param>
        /// <returns>
        /// <c>fit</c>, <c>stretch</c> or <c>integer</c>.
        /// </returns>
        public static string ToName(DisplayScalingMode mode)
        {
            switch (mode)
            {
                case DisplayScalingMode.Stretch: return StretchName;
                case DisplayScalingMode.Integer: return IntegerName;
                default: return FitName;
            }
        }

        /// <summary>
        /// Picks the mode a machine is drawn with: its own choice when it made one, else the
        /// host's global setting.
        /// </summary>
        /// <param name="machineChoice">
        /// The machine's <c>display-scaling</c> answer (<c>integer</c>, <c>fill</c>, <c>stretch</c>,
        /// <c>default</c>),
        /// or <see langword="null"/> when no machine is attached.
        /// </param>
        /// <param name="hostDefault">
        /// The global setting from Preferences.
        /// </param>
        /// <returns>
        /// The mode to draw with.
        /// </returns>
        /// <remarks>
        /// Every machine offers the choice (it is declared on <c>MachineBase</c>); a machine left
        /// at <c>default</c> follows the global setting.
        /// </remarks>
        public static DisplayScalingMode Resolve(string? machineChoice, DisplayScalingMode hostDefault)
        {
            if (string.Equals(machineChoice, RetroCore.Machines.Base.DisplayScalingOption.Fill,
                    System.StringComparison.OrdinalIgnoreCase))
            {
                return DisplayScalingMode.Fill;
            }

            if (string.Equals(machineChoice, RetroCore.Machines.Base.DisplayScalingOption.Integer,
                    System.StringComparison.OrdinalIgnoreCase))
            {
                return DisplayScalingMode.Integer;
            }

            if (string.Equals(machineChoice, RetroCore.Machines.Base.DisplayScalingOption.Stretch,
                    System.StringComparison.OrdinalIgnoreCase))
            {
                return DisplayScalingMode.Stretch;
            }

            return hostDefault;
        }

        /// <summary>
        /// Computes the drawn rectangle for a framebuffer inside a control.
        /// </summary>
        /// <param name="sourceWidth">Framebuffer width in guest pixels.</param>
        /// <param name="sourceHeight">Framebuffer height in guest pixels.</param>
        /// <param name="xFactor">Horizontal pixel-aspect factor; 1 for square pixels.</param>
        /// <param name="yFactor">Vertical pixel-aspect factor; 1 for square pixels.</param>
        /// <param name="boundsWidth">Available width in control pixels.</param>
        /// <param name="boundsHeight">Available height in control pixels.</param>
        /// <param name="mode">Whether to round to whole pixels, fill the space at the right shape, or stretch to every edge.</param>
        /// <param name="scaleX">Control pixels per guest pixel, horizontally.</param>
        /// <param name="scaleY">Control pixels per guest pixel, vertically.</param>
        /// <param name="offsetX">Left edge of the drawn image inside the control.</param>
        /// <param name="offsetY">Top edge of the drawn image inside the control.</param>
        /// <returns>
        /// <see langword="true"/> when there is something to draw; <see langword="false"/> when
        /// the source or the space has no size yet, in which case the outputs are zero.
        /// </returns>
        public static bool Compute(
            int sourceWidth,
            int sourceHeight,
            int xFactor,
            int yFactor,
            double boundsWidth,
            double boundsHeight,
            DisplayScalingMode mode,
            out double scaleX,
            out double scaleY,
            out double offsetX,
            out double offsetY)
        {
            scaleX = 0.0;
            scaleY = 0.0;
            offsetX = 0.0;
            offsetY = 0.0;

            if (sourceWidth <= 0 || sourceHeight <= 0) return false;
            if (boundsWidth <= 0.0 || boundsHeight <= 0.0) return false;

            int xf = xFactor > 0 ? xFactor : 1;
            int yf = yFactor > 0 ? yFactor : 1;
            double logicalWidth = sourceWidth * xf;
            double logicalHeight = sourceHeight * yf;

            if (mode == DisplayScalingMode.Stretch)
            {
                // Each axis on its own, touching all four edges. The aspect factors drop out:
                // whatever shape the source has, it is made the shape of the space.
                scaleX = boundsWidth / sourceWidth;
                scaleY = boundsHeight / sourceHeight;
                return true;
            }

            double fitX = boundsWidth / logicalWidth;
            double fitY = boundsHeight / logicalHeight;
            double fit = fitX < fitY ? fitX : fitY;

            double scale;
            if (mode == DisplayScalingMode.Integer)
            {
                scale = System.Math.Floor(fit);
                if (scale < 1.0)
                {
                    // Factors with a common part (2x2) also make the picture larger. A window too small
                    // for that gets as many of those steps as fit, down to the native size.
                    int common = CommonPart(xf, yf);
                    scale = System.Math.Floor(fit * common) / common;

                    // Too large even at its native size: the whole picture, made smaller. It used to be
                    // cut off, and an Amiga screen of 1504 x 1144 showed only its empty middle.
                    if (scale <= 0.0) scale = fit;
                }
            }
            else
            {
                // Fill uses the fit as it is, so the image touches the space on its tighter axis.
                // It is still allowed below 1 here: shrinking to fit is the point of this mode,
                // and refusing to would clip the machine off the edge of a small window.
                scale = fit;
                if (scale <= 0.0) return false;
            }

            double drawWidth = logicalWidth * scale;
            double drawHeight = logicalHeight * scale;

            scaleX = scale * xf;
            scaleY = scale * yf;
            offsetX = (boundsWidth - drawWidth) / 2.0;
            offsetY = (boundsHeight - drawHeight) / 2.0;
            return true;
        }

        // The greatest whole number both factors can be divided by.
        private static int CommonPart(int a, int b)
        {
            while (b != 0)
            {
                int rest = a % b;
                a = b;
                b = rest;
            }
            return a;
        }
    }
}
