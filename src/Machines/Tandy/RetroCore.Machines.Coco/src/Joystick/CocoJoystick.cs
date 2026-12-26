//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Motorola.Input;

namespace RetroCore.Machines.Coco.Joystick
{
    /// <summary>
    /// The Color Computer's two joystick sockets: the shared analog joystick interface
    /// (<see cref="AnalogJoystick"/>) with the CoCo's buttons.
    /// </summary>
    /// <remarks>
    /// <para><b>CoCo 1 and 2</b>: one button per joystick (TRS-80 Color Computer Technical
    /// Reference Manual, 1981, page 40, figure 16). "These two PIA inputs are also shared by rows 1
    /// and 2 of the keyboard" (page 30): the right joystick's button is FF00 bit 0, the left's bit 1
    /// (the same as switch 1 on the CoCo 3).</para>
    /// <para><b>CoCo 3</b>: two buttons per joystick (Color Computer 3 Service Manual, figure 5-15).
    /// FF00 "BIT 0 = KEYBOARD ROW 1 and right joystick switch 1, BIT 1 = ... left joystick switch 1,
    /// BIT 2 = ... right joystick switch 2, BIT 3 = ... left joystick switch 2" (section 1.4).</para>
    /// <para><b>Which socket SEL 2 picks</b>: the right joystick with SEL 2 low, so the right
    /// joystick is socket 0, declared first, and host pad 1 drives it. Color BASIC's JOYSTK(0) and
    /// JOYSTK(1) read SEL 2 low; that this is the right joystick is how the CoCo's BASIC is
    /// described, not a line in the two books here (Nuget/BUGS.md).</para>
    /// </remarks>
    public sealed class CocoJoystick : AnalogJoystick
    {
        // ── Constants ──

        /// <summary>
        /// The id of the right joystick's controller port.
        /// </summary>
        public const string RightId = "right";

        /// <summary>
        /// The id of the left joystick's controller port.
        /// </summary>
        public const string LeftId = "left";

        // ── Constructors ──

        /// <summary>
        /// Builds the sockets of a CoCo 1 or 2 (one button per joystick) or a CoCo 3 (two).
        /// </summary>
        /// <param name="coco3">
        /// True for the CoCo 3.
        /// </param>
        public CocoJoystick(bool coco3)
            : base(SocketPort(RightId, "Right joystick", coco3 ? 2 : 1), coco3 ? new byte[] { 0x01, 0x04 } : new byte[] { 0x01 },
                   SocketPort(LeftId, "Left joystick", coco3 ? 2 : 1), coco3 ? new byte[] { 0x02, 0x08 } : new byte[] { 0x02 })
        {
        }
    }
}
