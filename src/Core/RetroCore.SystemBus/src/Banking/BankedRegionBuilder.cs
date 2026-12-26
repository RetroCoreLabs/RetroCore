//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Common;

namespace RetroCore.SystemBus.Banking
{
    /// <summary>
    /// Fluent builder for a ROM-or-RAM toggling region. Obtained from
    /// <c>MemoryBuilder.BankedRegion(name, start, end)</c>; supply the ROM body
    /// with <see cref="Rom"/>, mark it RAM-toggleable with <see cref="OrRam"/>,
    /// then attach the controller with <see cref="ControlledBy"/>.
    ///
    /// <code>
    /// .Memory()
    ///     .Ram(0x0000, 0xFFFF, "RAM")
    ///     .BankedRegion("BASIC_LO", 0x4000, 0x7FFF).Rom(basicLo).OrRam().ControlledBy(mmu)
    /// </code>
    /// </summary>
    public class BankedRegionBuilder
    {
        private readonly MachineBuilder _machineBuilder;
        private readonly string _name;
        private readonly uint _start;
        private readonly uint _end;

        private byte[] _romData = Array.Empty<byte>();
        private uint _romOffset;
        // Whether the alternate (controller bank 1) view is transparent RAM. The
        // model only supports ROM-or-RAM today; OrRam() makes that explicit and
        // self-documenting at the call site.
        private bool _orRam = true;

        internal BankedRegionBuilder(MachineBuilder machineBuilder, string name, uint start, uint end)
        {
            _machineBuilder = machineBuilder;
            _name = name;
            _start = start;
            _end = end;
        }

        /// <summary>Supply the ROM body for the region (controller bank 0). The data covers the whole region window at the given ROM offset (default 0).</summary>
        /// <param name="data">ROM bytes.</param>
        /// <param name="romOffset">Offset into <paramref name="data"/> the region's start maps to.</param>
        /// <returns>This builder, for chaining.</returns>
        public BankedRegionBuilder Rom(byte[] data, uint romOffset = 0)
        {
            _romData = data ?? Array.Empty<byte>();
            _romOffset = romOffset;
            return this;
        }

        /// <summary>Declare that the alternate view (controller bank 1) is the transparent RAM underneath. Self-documenting; the ROM-or-RAM model always provides this.</summary>
        /// <returns>This builder, for chaining.</returns>
        public BankedRegionBuilder OrRam()
        {
            _orRam = true;
            return this;
        }

        /// <summary>
        /// Attach the <see cref="IBankController"/> that selects ROM (bank 0) vs RAM
        /// (bank 1) live, register the region, and return to memory declarations.
        /// </summary>
        /// <param name="controller">The banking controller (the MMU).</param>
        /// <param name="regionName">Region tag the controller decodes (defaults to the region name).</param>
        /// <returns>A <see cref="MemoryBuilder"/> so declarations can continue.</returns>
        public MemoryBuilder ControlledBy(IBankController controller, string? regionName = null)
        {
            if (!_orRam)
            {
                // The model only supports ROM-or-RAM; keep the flag meaningful.
                _orRam = true;
            }
            BankedRegionDef def = new BankedRegionDef(_name, regionName ?? _name, controller, _start, _end, _romData);
            def.AddWindow(_start, _end, _romOffset);
            _machineBuilder.RegisterBankedRegion(def);
            Logger.Log($"[BankedRegion] '{_name}' ${_start:X4}-${_end:X4} ROM-or-RAM controlled by {controller.GetType().Name}", Logger.LogLevel.Device);
            return new MemoryBuilder(_machineBuilder);
        }
    }

    /// <summary>
    /// Fluent builder for a page-relocation region. Obtained from
    /// <c>MemoryBuilder.RelocatableRegion(name, start, end)</c>; attach the
    /// <see cref="IPageTranslator"/> with <see cref="ControlledBy"/>.
    ///
    /// <code>
    /// .RelocatableRegion("PAGE0", 0x0000, 0x00FF).ControlledBy(mmu)
    /// .RelocatableRegion("PAGE1", 0x0100, 0x01FF).ControlledBy(mmu)
    /// </code>
    /// </summary>
    public class RelocatableRegionBuilder
    {
        private readonly MachineBuilder _machineBuilder;
        private readonly string _name;
        private readonly uint _start;
        private readonly uint _end;

        internal RelocatableRegionBuilder(MachineBuilder machineBuilder, string name, uint start, uint end)
        {
            _machineBuilder = machineBuilder;
            _name = name;
            _start = start;
            _end = end;
        }

        /// <summary>
        /// Attach the <see cref="IPageTranslator"/> that relocates this window,
        /// register the region, and return to memory declarations.
        /// </summary>
        /// <param name="translator">The page-relocation controller (the MMU).</param>
        /// <param name="regionName">Region tag the translator decodes (defaults to the region name).</param>
        /// <returns>A <see cref="MemoryBuilder"/> so declarations can continue.</returns>
        public MemoryBuilder ControlledBy(IPageTranslator translator, string? regionName = null)
        {
            RelocatableRegionDef def = new RelocatableRegionDef(_name, regionName ?? _name, translator, _start, _end);
            _machineBuilder.RegisterRelocatableRegion(def);
            Logger.Log($"[RelocatableRegion] '{_name}' ${_start:X4}-${_end:X4} relocated by {translator.GetType().Name}", Logger.LogLevel.Device);
            return new MemoryBuilder(_machineBuilder);
        }
    }

    /// <summary>
    /// Fluent builder for a controller-gated I/O region. Obtained from
    /// <c>MemoryBuilder.GatedIoRegion(device)</c>; attach the
    /// <see cref="IIoVisibilityController"/> with <see cref="ControlledBy"/>.
    ///
    /// <code>
    /// .GatedIoRegion(ioBlock).ControlledBy(mmu, "IO")
    /// </code>
    /// </summary>
    public class GatedIoRegionBuilder
    {
        private readonly MachineBuilder _machineBuilder;
        private readonly IMemoryDevice _device;

        internal GatedIoRegionBuilder(MachineBuilder machineBuilder, IMemoryDevice device)
        {
            _machineBuilder = machineBuilder;
            _device = device;
        }

        /// <summary>
        /// Attach the <see cref="IIoVisibilityController"/> that decides whether the
        /// device is currently banked in, register it, and return to memory
        /// declarations.
        /// </summary>
        /// <param name="controller">The visibility controller (the MMU).</param>
        /// <param name="regionName">Region tag the controller decodes.</param>
        /// <returns>A <see cref="MemoryBuilder"/> so declarations can continue.</returns>
        public MemoryBuilder ControlledBy(IIoVisibilityController controller, string regionName)
        {
            GatedIoDef def = new GatedIoDef(_device, controller, regionName);
            _machineBuilder.RegisterGatedIoDevice(def);
            Logger.Log($"[GatedIoRegion] '{_device.Name}' gated by {controller.GetType().Name} (region: {regionName})", Logger.LogLevel.Device);
            return new MemoryBuilder(_machineBuilder);
        }
    }
}
