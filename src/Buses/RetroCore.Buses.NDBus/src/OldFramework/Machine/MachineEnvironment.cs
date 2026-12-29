//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.NDBus.OldFramework.Machine
{
    // This list stood in the machine base class file of the old repository (MachineBase.cs). The
    // machine base class of this repository has no such list, so it lives here, with its old
    // comments, for the Norsk Data machines and the tests that name its values.
    public enum MachineEnvironment
    {
        /// <summary>
        /// Machine running in Console mode
        /// </summary>
        Console,

        /// <summary>
        /// Machine running in GUI in windows/linux
        /// </summary>
        GUI,

        /// <summary>
        /// Machine running in Blazor WASM on the web
        /// </summary>
        Web,

        /// <summary>
        /// Machine running Unit tests
        /// </summary>
        Test
    }
}
