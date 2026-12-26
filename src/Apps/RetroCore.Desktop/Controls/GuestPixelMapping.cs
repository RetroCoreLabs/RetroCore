//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// Turns a position on the host control into a pixel in the guest's framebuffer.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this is its own type</b></para>
    /// The arithmetic is three lines and it was inline in the control, where it could only be
    /// exercised by realising a window and moving a mouse. It decides where every click lands and
    /// where the pointer sits in absolute mode, and it was reported wrong — the pointer appearing
    /// to stop halfway across a maximised window. A pure function with the geometry passed in can
    /// be checked at the exact edges that matter, which a control cannot.
    ///
    /// <para><b>The geometry</b></para>
    /// The machine's framebuffer is drawn centred inside the control at the scale
    /// <see cref="DisplayScaling.Compute"/> gives for the chosen mode (whole-number, keep-aspect
    /// fit, or stretch, where the two axes differ), multiplied by the pixel-aspect factor. Anything
    /// left over is empty space either side, so a
    /// position has the offset removed and is then divided by the scale:
    ///  - <c>offset</c> is the left or top edge of the drawn image inside the control.
    ///  - <c>scale</c> is how many control pixels one guest pixel occupies on that axis.
    /// </remarks>
    public static class GuestPixelMapping
    {
        /// <summary>
        /// Maps one axis of a control position to a guest pixel.
        /// </summary>
        /// <param name="controlPosition">Position along the axis, in control pixels.</param>
        /// <param name="drawOffset">Where the drawn image starts inside the control.</param>
        /// <param name="renderScale">Control pixels per guest pixel on this axis.</param>
        /// <returns>
        /// The guest pixel. Negative when the position is before the image, and at or beyond the
        /// guest width or height when it is after it — the caller decides whether to pin, because
        /// only it knows the guest's size.
        /// </returns>
        public static int ToGuestPixel(double controlPosition, double drawOffset, double renderScale)
        {
            if (renderScale <= 0.0)
            {
                return 0;
            }

            // Floor, not truncate. Truncation rounds toward zero, so every position in the first
            // guest pixel to the LEFT of the image would come back as 0 — the same answer as the
            // first pixel inside it — and a caller pinning to the screen could not tell "just off
            // the left edge" from "on the left edge".
            double guest = (controlPosition - drawOffset) / renderScale;
            return (int)System.Math.Floor(guest);
        }
    }
}
