//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Motorola.Input;

namespace RetroCore.Machines.Dragon.Joystick
{
    /// <summary>
    /// The Dragon 32 / 64's two joystick sockets: the shared analog joystick interface
    /// (<see cref="AnalogJoystick"/>, the same circuit as the Color Computer's) with one button per
    /// joystick, named as the Dragon's own manual names them.
    /// </summary>
    /// <remarks>
    /// <para>Dragon 32 BASIC Programming Manual, page 86: "JOYSTK(0) returns the horizontal
    /// position of the left joystick, and JOYSTK(1) the vertical position. JOYSTK(2) and JOYSTK(3)
    /// do the same for the right joystick", each "between 0 and 63". Page 87: PEEK(65280) "will be
    /// either 127 or 255 ... If you press the left button it will change to 125 or 253, press the
    /// right and it will change to 126 or 254": the left button is FF00 bit 1, the right bit 0.</para>
    /// <para>JOYSTK(0) reads with SEL 2 low (the BASIC ROM is the CoCo's), so the left joystick is
    /// socket 0 here, declared first, and host pad 1 drives it. On the CoCo the joystick read with
    /// SEL 2 low has its button on bit 0; the Dragon manual puts the left joystick's button on bit
    /// 1. The manual is followed (Nuget/BUGS.md).</para>
    /// </remarks>
    public sealed class DragonJoystick : AnalogJoystick
    {
        // ── Constants ──

        /// <summary>
        /// The id of the left joystick's controller port (socket 0, JOYSTK(0) and JOYSTK(1)).
        /// </summary>
        public const string LeftId = "left";

        /// <summary>
        /// The id of the right joystick's controller port (socket 1, JOYSTK(2) and JOYSTK(3)).
        /// </summary>
        public const string RightId = "right";

        // ── Constructors ──

        /// <summary>
        /// Builds the two sockets with both sticks centred and no button held.
        /// </summary>
        public DragonJoystick()
            : base(SocketPort(LeftId, "Left joystick", 1), new byte[] { 0x02 },
                   SocketPort(RightId, "Right joystick", 1), new byte[] { 0x01 })
        {
        }
    }
}
