//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Machines.Amiga.Input
{
    // Tells the levels of a control port's pins 1 to 4, in bits 0 to 3; 1 is high.
    internal delegate void MousePinsChanged(int pins);

    // The ball of the mouse: two wires for each direction, with pulses a quarter of a period apart.
    // Amiga Hardware Reference Manual, chapter 8, "Reading Mouse/Trackball Controllers".
    internal sealed class AmigaMouse : IWakeableDevice
    {
        // Counts a second, our own choice: 100 in a PAL picture. The program reads the counters once in
        // each picture and cannot tell the direction of more than 127 (same chapter, "Counter
        // Limitations"), so a quick move of the host's mouse is spread over some pictures.
        public const double StepHz = 5000;

        // A tenth of a second of movement. More than that is thrown away, or the pointer would still
        // walk after the hand has stopped.
        private const int MostToMove = 500;

        private int _toMoveX;
        private int _toMoveY;
        private int _x;
        private int _y;
        private DeviceWake? _wake;

        public event MousePinsChanged? OnPinsChanged;

        public int Pins => Wires(_y) | (Wires(_x) << 1);

        // Right and down count up.
        public void Move(int deltaX, int deltaY)
        {
            _wake?.Invoke();
            _toMoveX = Math.Clamp(_toMoveX + deltaX, -MostToMove, MostToMove);
            _toMoveY = Math.Clamp(_toMoveY + deltaY, -MostToMove, MostToMove);
        }

        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        public long ClocksUntilWork() => (_toMoveX | _toMoveY) != 0 ? 0 : IWakeableDevice.NoWorkUntilWoken;

        public void Clock(in SchedulerTick tick)
        {
            if ((_toMoveX | _toMoveY) == 0) return;
            int stepX = Math.Sign(_toMoveX);
            int stepY = Math.Sign(_toMoveY);
            _toMoveX -= stepX;
            _toMoveY -= stepY;
            _x += stepX;
            _y += stepY;
            OnPinsChanged?.Invoke(Pins);
        }

        // The two wires of one direction, V in bit 0 and VQ in bit 2, for a count of 0 to 3: bit 1 of the
        // count is NOT VQ, bit 0 is V XOR VQ (figure 8-2 of the manual).
        private static int Wires(int count)
        {
            int second = ((count >> 1) & 1) ^ 1;
            int first = (count & 1) ^ second;
            return first | (second << 2);
        }
    }
}
