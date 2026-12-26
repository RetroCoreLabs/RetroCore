//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.S370.Comm3705
{
    /// <summary>The check register, Input X'56' byte 0 (GC30-3004-6 page B-29). The parity bits are never set: storage and channel have no parity here.</summary>
    internal static class Type2Check
    {
        /// <summary>0.0: a control word address above 64K.</summary>
        public const ushort InvalidCwar = 0x8000;

        /// <summary>0.1: a control word of the wrong direction or with count zero.</summary>
        public const ushort InvalidControlWord = 0x4000;

        /// <summary>0.2: a cycle-steal address outside storage or protected.</summary>
        public const ushort CycleStealAddress = 0x2000;
    }

    /// <summary>The sense byte, Input X'53' byte 0 (GC30-3004-6 pages B-26 and B-27).</summary>
    internal static class Type2Sense
    {
        /// <summary>0.0: command reject.</summary>
        public const byte CommandReject = 0x80;

        /// <summary>0.1: intervention required.</summary>
        public const byte InterventionRequired = 0x40;

        /// <summary>0.4: data check.</summary>
        public const byte DataCheck = 0x08;

        /// <summary>0.6: not initialized.</summary>
        public const byte NotInitialized = 0x02;

        /// <summary>0.7: abort.</summary>
        public const byte Abort = 0x01;

        /// <summary>The bits Output X'53' sets (page B-32).</summary>
        public const byte ProgramMay = CommandReject | InterventionRequired | DataCheck | Abort;
    }

    /// <summary>The channel commands (GC30-3004-6 pages 10-8 and 10-9).</summary>
    internal static class Type2Command
    {
        /// <summary>Write.</summary>
        public const byte Write = 0x01;

        /// <summary>Read.</summary>
        public const byte Read = 0x02;

        /// <summary>No-operation.</summary>
        public const byte NoOp = 0x03;

        /// <summary>Sense.</summary>
        public const byte Sense = 0x04;

        /// <summary>Write IPL.</summary>
        public const byte WriteIpl = 0x05;

        /// <summary>Write Break.</summary>
        public const byte WriteBreak = 0x09;
    }

    /// <summary>The command register, Input X'5C' (GC30-3004-6 pages B-30 and B-31).</summary>
    internal static class Type2CommandRegister
    {
        /// <summary>0.1.</summary>
        public const ushort Write = 0x4000;

        /// <summary>0.2.</summary>
        public const ushort Read = 0x2000;

        /// <summary>0.3.</summary>
        public const ushort NoOp = 0x1000;

        /// <summary>0.4.</summary>
        public const ushort Sense = 0x0800;

        /// <summary>0.6.</summary>
        public const ushort WriteBreak = 0x0200;

        /// <summary>1.0 to 1.3: the control word's kind, Out at the left.</summary>
        public const ushort ControlWordKinds = 0x00F0;

        /// <summary>1.0.</summary>
        public const ushort Out = 0x0080;

        /// <summary>1.4: a nonstandard command.</summary>
        public const ushort Nonstandard = 0x0008;

        /// <summary>1.7.</summary>
        public const ushort WriteIpl = 0x0001;
    }
}
