//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Maps logical 0x3000-0x37FF to physical 0x6000 and logical 0x3800-0x3FFF to physical
    /// 0x1000; everything else is mapped one to one. Counts the translations it does.
    /// </summary>
    internal sealed class TwoPageTranslator : IAddressTranslator
    {
        public int Translations;

        public bool Translate(uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            Translations++;
            space = 0;
            fault = TranslationFault.None;
            uint page = virtualAddr & ~(0x800u - 1);
            uint offset = virtualAddr & (0x800u - 1);
            if (page == 0x3000) physicalAddr = 0x6000 + offset;
            else if (page == 0x3800) physicalAddr = 0x1000 + offset;
            else physicalAddr = virtualAddr;
            return true;
        }

        public bool TranslateAtContext(uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride,
            out uint physicalAddr, out int space, out TranslationFault fault)
            => Translate(virtualAddr, kind, sideChannel, out physicalAddr, out space, out fault);

        public bool TestAddress(uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
            => Translate(virtualAddr, kind, sideChannel, out physicalAddr, out space, out fault);

        public void Flush(FlushScope scope, int context, uint virtualAddr)
        {
        }

        public void Reset()
        {
        }

        public event MemoryAccessedHandler? VirtualMemoryAccessed
        {
            add { }
            remove { }
        }
    }
}
