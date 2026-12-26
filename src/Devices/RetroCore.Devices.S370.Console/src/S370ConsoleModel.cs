//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.S370.Console
{
    /// <summary>
    /// Which console printer-keyboard the device is. All three take the same channel commands:
    /// GA22-6942-1 (System/370 Model 155 Functional Characteristics) "Commands": "The console I/O
    /// unit performs the same command operations as the IBM 1052-7 on System/360", and
    /// GA24-3557-3 (Model 145) "Programming Information for Printer-Keyboard": 3210 and 3215
    /// programs are compatible with the 1052 Model 7. The models differ in speed only.
    /// </summary>
    public enum S370ConsoleModel
    {
        /// <summary>IBM 3215: wire-matrix printer, 85 characters per second (GA24-3550-1).</summary>
        Ibm3215,

        /// <summary>IBM 3210 Model 1: print element, about 15.5 characters per second (GA22-6942-1 page 30).</summary>
        Ibm3210,

        /// <summary>IBM 1052 Model 7, the System/360 console printer-keyboard.</summary>
        Ibm1052,
    }
}
