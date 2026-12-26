//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Abstractions.Machines
{
    /// <summary>
    /// Declares one FIXED serial / character port that a machine class exposes — the
    /// static counterpart to the runtime character-device list. Applied once per port
    /// (the attribute is repeatable) to the machine class, and read via reflection by
    /// host UIs / launchers that want to know a machine's port layout WITHOUT
    /// instantiating it (e.g. a machine picker showing "2 serial ports").
    /// </summary>
    /// <remarks>
    /// <para><b>Declarative, not constructive.</b> A working serial port must be backed
    /// by a UART/SIO chip that bridges the guest to the host-facing
    /// <see cref="IMachineConsole"/> byte stream, so this attribute does NOT create the
    /// port — the machine still builds its chip-backed port in code. The authoritative,
    /// live list is always <c>MachineBase.CharacterDevices.Devices</c>; this attribute is
    /// the static declaration that list is validated against (see
    /// <c>MachineBase.InitializeActivity</c>, which warns on a declared port with no
    /// matching registered device).</para>
    ///
    /// <para><b>Fixed vs unknown counts.</b> Use this only for machines whose port set is
    /// fixed and known up front (Tiki-100 = exactly two SIO channels). Machines whose port
    /// count is configuration-dependent / unknown simply skip the attribute and rely on the
    /// runtime list.</para>
    ///
    /// <para>Lives in <c>Abstractions</c> so host UIs and tools can read it via reflection
    /// without a dependency on <c>Machines.Base</c>.</para>
    ///
    /// Example:
    /// <code>
    /// [SerialPort("serial0", Kind = ConsoleKind.Serial, Baud = 9600, Label = "SIO channel A")]
    /// [SerialPort("serial1", Kind = ConsoleKind.Serial, Baud = 9600, Label = "SIO channel B")]
    /// public sealed class Tiki100Machine : MachineBase, IConsoleHost { ... }
    /// </code>
    /// </remarks>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
    public sealed class SerialPortAttribute : Attribute
    {
        /// <summary>
        /// Construct a serial-port declaration.
        /// </summary>
        /// <param name="name">
        /// Stable port name — MUST match the <see cref="IMachineConsole.Name"/> of the
        /// runtime port the machine creates (e.g. <c>"serial0"</c>). This is the name the
        /// host's <c>console.attach &lt;name&gt; &lt;spec&gt;</c> resolves.
        /// </param>
        public SerialPortAttribute(string name)
        {
            Name = name ?? string.Empty;
        }

        /// <summary>Stable port name; matches the runtime <see cref="IMachineConsole.Name"/>.</summary>
        public string Name { get; }

        /// <summary>Coarse classification of the port — drives the host's default transport / renderer choices. Defaults to <see cref="ConsoleKind.Serial"/>.</summary>
        public ConsoleKind Kind { get; set; } = ConsoleKind.Serial;

        /// <summary>Nominal baud rate in bits/sec, or 0 when unspecified / software-paced.</summary>
        public int Baud { get; set; }

        /// <summary>Human-readable label shown in pickers / attach UIs (e.g. "Modem", "Printer", "SIO channel A"). Optional.</summary>
        public string Label { get; set; } = string.Empty;
    }
}
