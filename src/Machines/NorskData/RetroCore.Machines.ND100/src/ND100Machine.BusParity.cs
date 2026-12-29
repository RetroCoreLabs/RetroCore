//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.NDBus;

namespace RetroCore.Machines.ND100
{
    // The BERROR0 and PARERR0 lines of the ND-100 bus: from the cards to the CPU.
    public partial class ND100Machine
    {
        private void ConnectBusParity(NDBusEthernetII card)
        {
            card.MemoryMap.BusParityError += (uint localAddress) => NDcpu.BusParityError(
                (card.DeviceRAM.StartAddress + localAddress) >> 1,
                NDEthernetMemory.BusParityErrorCode,
                dma: NDBusDeviceBase.DeviceDmaDepth > 0);
        }
    }
}
