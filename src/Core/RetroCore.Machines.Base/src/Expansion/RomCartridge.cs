//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Text;
using RetroCore.Common;

namespace RetroCore.Machines.Base.Expansion
{
    /// <summary>
    /// Passive ROM-cartridge <see cref="IExpansionCard"/> — the simplest flavour.
    /// Installs an <c>InstallOverlay</c>-backed ROM region at a fixed address when
    /// the card is inserted and disables the overlay when uninstalled. Used by
    /// Dragon 32/64 game carts, VIC-20 carts, BBC Micro Sideways ROMs, and any
    /// cartridge that is just "ROM bytes at a fixed address".
    ///
    /// <para>Active cartridges that bring their own chips (Dragon DOS, Apple II
    /// Disk II, C64 Action Replay, REU) implement <see cref="IExpansionCard"/>
    /// directly with machine-specific chip / slot wiring — this class is only
    /// for the passive case.</para>
    /// </summary>
    public sealed class RomCartridge : IDescribedExpansionCard
    {
        private readonly uint _startAddress;
        private readonly uint _endAddress;
        private readonly byte[] _romData;
        private readonly string _overlayName;
        private IExpansionHost? _host;

        /// <inheritdoc/>
        public string Name { get; }

        /// <summary>Physical base address the ROM is mapped at.</summary>
        public uint StartAddress => _startAddress;

        /// <summary>Last address the ROM covers (inclusive).</summary>
        public uint EndAddress => _endAddress;

        /// <summary>Whether <see cref="Install"/> has been called (and <see cref="Uninstall"/> hasn't yet undone it).</summary>
        public bool IsInstalled => _host != null;

        /// <summary>
        /// Construct a passive ROM cartridge.
        /// </summary>
        /// <param name="romData">ROM bytes — the length determines how much of the address window is occupied.</param>
        /// <param name="startAddress">Base address to install the ROM at (e.g. <c>0xC000</c> for a Dragon cart).</param>
        /// <param name="name">Diagnostic name used in logs and UI (<c>"DragonDOS 1.0"</c>, <c>"Adventure"</c>).</param>
        /// <param name="overlayName">Name used when installing the bus overlay — defaults to <paramref name="name"/>; override when a machine might have multiple cart overlays coexisting.</param>
        public RomCartridge(byte[] romData, uint startAddress, string name, string? overlayName = null)
        {
            if (romData == null) throw new ArgumentNullException(nameof(romData));
            if (romData.Length == 0) throw new ArgumentException("ROM data must not be empty.", nameof(romData));

            _romData = romData;
            _startAddress = startAddress;
            _endAddress = startAddress + (uint)romData.Length - 1;
            Name = name ?? throw new ArgumentNullException(nameof(name));
            _overlayName = overlayName ?? name;
        }

        /// <inheritdoc/>
        public void Install(IExpansionHost host)
        {
            if (host == null) throw new ArgumentNullException(nameof(host));
            if (_host != null) throw new InvalidOperationException($"Cartridge '{Name}' is already installed.");

            host.Bus.InstallOverlay(_startAddress, _endAddress, _romData, readOnly: true, _overlayName, enabled: true);
            _host = host;
            Logger.Log($"[Cartridge] Installed '{Name}' at ${_startAddress:X4}-${_endAddress:X4} ({_romData.Length} bytes)", Logger.LogLevel.Machine);
        }

        /// <inheritdoc/>
        public void Describe(List<CartridgeDetail> details)
        {
            details.Add(new CartridgeDetail("Kind", "ROM cartridge"));
            details.Add(new CartridgeDetail("Size", ByteSizeFormatter.Format(_romData.Length)));
            details.Add(new CartridgeDetail("Mapped at", CartridgeInspection.AddressRange(_startAddress, _endAddress)));
        }

        /// <inheritdoc/>
        public void Uninstall()
        {
            if (_host == null) return;
            _host.Bus.SetOverlayEnabled(_overlayName, false);
            Logger.Log($"[Cartridge] Uninstalled '{Name}'", Logger.LogLevel.Machine);
            _host = null;
        }
    }
}
