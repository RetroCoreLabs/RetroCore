//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.IBM3705;

namespace RetroCore.Devices.S370.Comm3705
{
    /// <summary>External registers X'40' to X'4F' go to the scanner, the others to the channel adapter.</summary>
    internal sealed class AdapterRouter : IIbm3705LevelTwoAdapters
    {
        private readonly Type2ChannelAdapter _adapter;
        private readonly Type2Scanner _scanner;

        /// <summary>Make a router.</summary>
        /// <param name="adapter">The channel adapter.</param>
        /// <param name="scanner">The scanner.</param>
        public AdapterRouter(Type2ChannelAdapter adapter, Type2Scanner scanner)
        {
            _adapter = adapter;
            _scanner = scanner;
        }

        /// <inheritdoc/>
        public bool TryInput(int externalRegister, out ushort value)
            => externalRegister < 0x50 ? _scanner.TryInput(externalRegister, out value) : _adapter.TryInput(externalRegister, out value);

        /// <inheritdoc/>
        public bool TryOutput(int externalRegister, ushort value)
            => externalRegister < 0x50 ? _scanner.TryOutput(externalRegister, value) : _adapter.TryOutput(externalRegister, value);

        /// <inheritdoc/>
        public void ResetNotInitialized() => _adapter.ResetNotInitialized();

        /// <inheritdoc/>
        public void GeneralReset()
        {
            _scanner.GeneralReset();
            _adapter.GeneralReset();
        }

        /// <inheritdoc/>
        public void EnterLevelTwo() => _scanner.EnterLevelTwo();
    }
}
