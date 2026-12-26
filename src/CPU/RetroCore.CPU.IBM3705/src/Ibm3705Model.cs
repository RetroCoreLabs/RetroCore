//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.IBM3705
{
    /// <summary>
    /// The models whose instruction times, cycle time, address width and registers differ
    /// (GC30-3004-6 chapter 1 and page 4-2).
    /// </summary>
    public enum Ibm3705Model : byte
    {
        /// <summary>3704: 16K to 64K, 600 ns cycle, 16-bit addresses.</summary>
        Ibm3704 = 0,

        /// <summary>3705-I: 16K to 240K, 1.2 us cycle.</summary>
        Ibm3705I,

        /// <summary>3705-II models E to H: 32K to 256K, 1.0 us cycle.</summary>
        Ibm3705IIModelsEToH,

        /// <summary>3705-II models J to L: 320K to 512K, 900 ns cycle, 20-bit addresses, cycle utilization counter.</summary>
        Ibm3705IIModelsJToL,
    }
}
