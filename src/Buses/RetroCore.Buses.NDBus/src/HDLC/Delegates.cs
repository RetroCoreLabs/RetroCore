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
using RetroCore.Buses.NDBus.Network;

namespace RetroCore.Buses.NDBus.HDLC
{

    /// <summary>
    /// Delegate for HDLC frame send event
    /// </summary>
    /// <param name="frame">The HDLC frame to be sent</param>
    public delegate void SendHDLCFrameEventHandler(HDLCFrame frame);


    /// <summary>
    /// Delegat for "Set interrupt bit "
    /// </summary>
    /// <param name="bit"></param>
    public delegate void SetInterruptBitEventHandler(byte bit);


}
