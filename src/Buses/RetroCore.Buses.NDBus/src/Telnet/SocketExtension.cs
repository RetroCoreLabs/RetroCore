//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Net.Sockets;

namespace RetroCore.Buses.NDBus.Telnet
{
    static class SocketExtensions
    {
        // https://stackoverflow.com/questions/722240/instantly-detect-client-disconnection-from-server-socket

        public static bool IsConnected(this Socket socket)
        {
            try
            {
                return !(socket.Poll(1, SelectMode.SelectRead) && socket.Available == 0);
            }
            catch (SocketException) { return false; }
        }
    }
}
