//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.Amiga.Board
{
    // The analogue parts between Paula and the two sockets of the A500: schematic 312511, sheet 4 of 8,
    // the same values on revisions 5 and 6A/7. Named are the parts of the right side; the left has the same.
    internal sealed class AmigaSoundFilter : IStereoFilter
    {
        // R331 360 ohm across C331 0.1 uF: 1 / (2 pi R C).
        public const double FixedCornerHz = 4421;

        // R332 and R333 10K, C332 6800 pF, C333 3900 pF, around an amplifier with a gain of 1:
        // 1 / (2 pi R sqrt(C332 C333)), and the quality is sqrt(C332 / C333) / 2.
        public const double SwitchedCornerHz = 3090.5;
        public const double SwitchedQuality = 0.660;

        // C334 22 uF beside C335 0.33 uF (0.22 on revision 5), into R334 1K and R335 390 ohm. It takes
        // away the steady level a stopped channel leaves.
        public const double CouplingCornerHz = 5.1;

        // The coupling lets a slow full wave swing past full height: a square wave of 50 Hz by 28 % in the
        // first second, measured here. Our choice of level leaves room for that, so the host does not cut the tops off.
        public const double Level = 0.75;

        private readonly Side _left;
        private readonly Side _right;

        public AmigaSoundFilter(int sampleRateHz)
        {
            _left = new Side(sampleRateHz);
            _right = new Side(sampleRateHz);
        }

        // "Note: LED off, filters bypassed" (the schematic). A transistor bridges the two resistors.
        public bool SwitchedFilterOn { get; set; }

        public void Process(ref float left, ref float right)
        {
            left = _left.Next(left, SwitchedFilterOn);
            right = _right.Next(right, SwitchedFilterOn);
        }

        private sealed class Side
        {
            private readonly FilterStage _fixed;
            private readonly FilterStage _switched;
            private readonly FilterStage _coupling;

            public Side(int sampleRateHz)
            {
                _fixed = FilterStage.LowPass(FixedCornerHz, sampleRateHz);
                _switched = FilterStage.LowPass(SwitchedCornerHz, SwitchedQuality, sampleRateHz);
                _coupling = FilterStage.HighPass(CouplingCornerHz, sampleRateHz);
            }

            public float Next(float sample, bool switchedFilterOn)
            {
                double level = _fixed.Next(sample);
                // It runs also when bridged, so that the switch gives no click.
                double filtered = _switched.Next(level);
                return (float)(Level * _coupling.Next(switchedFilterOn ? filtered : level));
            }
        }
    }
}
