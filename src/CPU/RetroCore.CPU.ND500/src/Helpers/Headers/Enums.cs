//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RetroCore.CPU.ND500.Helpers.Headers
{
    internal class Enums
    {
    }

    [Flags]
    public enum SegmentAttribute : uint
    {
        DummyAttribute0 = 1 << 0,
        DummyAttribute1 = 1 << 1,
        DummyAttribute2 = 1 << 2,
        DummyAttribute3 = 1 << 3,
        DummyAttribute4 = 1 << 4,
        DummyAttribute5 = 1 << 5,
        SystemAttributes6 = 1 << 6,
        SystemAttributes7 = 1 << 7,
        SystemAttributes8 = 1 << 8,
        SystemAttributes9 = 1 << 9,
        FixedSegAbsolute = 1 << 10,
        FixedSegContiguous = 1 << 11,
        FixedSegScattered = 1 << 12,
        SegmentUsed = 1 << 13,
        LinkedSegment = 1 << 14, // *
        RoutineVector = 1 << 15,
        InsuffLoadedSegment = 1 << 16,
        FortranCommonSegment = 1 << 17,
        OtherMachineSegment = 1 << 18,
        StartVectorOnSegment = 1 << 19,
        IndirectSegment = 1 << 20,
        SharedWithND100 = 1 << 21,
        CopyCapabilityAllowed = 1 << 22,
        ClearCapabilityAllowed = 1 << 23,
        Cache = 1 << 24,
        FileAsSegment = 1 << 25,
        EmptyDataSegment = 1 << 26,
        SharedDataSegment = 1 << 27,
        ProgramSegment = 1 << 28,
        SwapOnSwapFile = 1 << 29,
        ParameterAccess = 1 << 30,
        WritePermit = (uint)1 << 31
    }


    public enum SegmentType : byte
    {
        Unused = 0,
        ProgramOnly = 1,
        DataOnly = 2,
        ProgramAndData = 3
    }

    public enum DomainPrivileges1 : ushort
    {
        EnableEscape = (ushort)1 << 15,
        PrivilegedInstructionAllowed = (ushort)1 << 14,
    }
}
