//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.IBM3705
{
    /// <summary>
    /// The channel adapters and scanners as the Input and Output instructions see them: the
    /// external registers X'40' to X'6F'. With none attached every one of those addresses is
    /// "not recognized", which is an In/Out check (GC30-3004-6 page 5-10).
    /// </summary>
    public interface IIbm3705Adapters
    {
        /// <summary>Input from an adapter register.</summary>
        /// <param name="externalRegister">The register, X'40' to X'6F'.</param>
        /// <param name="value">Bytes 0 and 1.</param>
        /// <returns>False when no adapter recognizes the address.</returns>
        bool TryInput(int externalRegister, out ushort value);

        /// <summary>Output to an adapter register.</summary>
        /// <param name="externalRegister">The register, X'40' to X'6F'.</param>
        /// <param name="value">Bytes 0 and 1.</param>
        /// <returns>False when no adapter recognizes the address.</returns>
        bool TryOutput(int externalRegister, ushort value);

        /// <summary>Output X'77' 0.0 also resets the channel adapter's not-initialized state (GC30-3004-6 page B-43).</summary>
        void ResetNotInitialized();

        /// <summary>The general reset (IPL phase 1) of the controller.</summary>
        void GeneralReset();
    }

    /// <summary>Adapters with a scanner: entering program level 2 loads its address register (GC30-3004-6 figure 7-6).</summary>
    public interface IIbm3705LevelTwoAdapters : IIbm3705Adapters
    {
        /// <summary>Program level 2 is entered (not resumed after level 1).</summary>
        void EnterLevelTwo();
    }
}
