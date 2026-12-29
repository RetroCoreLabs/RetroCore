//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.Text;
using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;

namespace RetroCore.Debugger.Dap.Server.Monitoring
{
    /// <summary>Takes one line of the live view.</summary>
    /// <param name="line">The line, without a line end.</param>
    public delegate void DapMonitorLineHandler(string line);

    /// <summary>Gives the registers of the CPU being debugged, or null when there is none.</summary>
    public delegate RegistersBase? DapMonitorRegistersSource();

    /// <summary>
    /// The live view of the debugger server's traffic: while it is on, every new line of the
    /// <see cref="DapActivityLog"/> is written as it happens, and when the CPU stops the first
    /// register group follows. This is the older debugger's <c>DapMonitor</c>.
    /// </summary>
    /// <remarks>
    /// A line is written on the thread that added it to the log, which can be the machine's
    /// thread or a client's; the line handler must be safe for that.
    /// </remarks>
    public sealed class DapActivityMonitor : IDisposable
    {
        /// <summary>What stands in front of every line of the live view.</summary>
        public const string LinePrefix = "[DAP] ";

        /// <summary>The most registers on the register line.</summary>
        public const int MaxRegistersShown = 8;

        private readonly object _lock = new object();
        private readonly DapActivityLog _log;
        private readonly DapMonitorLineHandler _write;
        private readonly DapMonitorRegistersSource _registers;
        private bool _active;

        /// <summary>Makes a live view that is off.</summary>
        /// <param name="log">The log whose new lines are shown.</param>
        /// <param name="write">Takes each line.</param>
        /// <param name="registers">Gives the registers to show when the CPU stops.</param>
        public DapActivityMonitor(DapActivityLog log, DapMonitorLineHandler write, DapMonitorRegistersSource registers)
        {
            _log = log ?? throw new ArgumentNullException(nameof(log));
            _write = write ?? throw new ArgumentNullException(nameof(write));
            _registers = registers ?? throw new ArgumentNullException(nameof(registers));
        }

        /// <summary>True while new lines are being written.</summary>
        public bool IsActive { get { lock (_lock) { return _active; } } }

        /// <summary>Turns the live view on.</summary>
        /// <returns>False when it was on already.</returns>
        public bool Start()
        {
            lock (_lock)
            {
                if (_active) return false;
                _active = true;
                _log.EntryAdded += OnEntryAdded;
                return true;
            }
        }

        /// <summary>Turns the live view off.</summary>
        /// <returns>False when it was off already.</returns>
        public bool Stop()
        {
            lock (_lock)
            {
                if (!_active) return false;
                _log.EntryAdded -= OnEntryAdded;
                _active = false;
                return true;
            }
        }

        /// <summary>Writes the register line now.</summary>
        /// <returns>False when there is no CPU to read.</returns>
        public bool WriteRegisters()
        {
            RegistersBase? regs = _registers();
            if (regs == null) return false;
            _write(FormatRegisters(regs));
            return true;
        }

        /// <summary>
        /// The register line: the first register group, at most <see cref="MaxRegistersShown"/>
        /// registers, each as name and sixteen-based value.
        /// </summary>
        /// <param name="registers">The registers to read.</param>
        public static string FormatRegisters(RegistersBase registers)
        {
            if (registers == null) throw new ArgumentNullException(nameof(registers));
            RegisterLayout layout = registers.GetRegisterLayout();
            StringBuilder sb = new StringBuilder();
            sb.Append(LinePrefix).Append("Registers: ");
            // Show first group (typically core registers) compactly
            if (layout.Groups.Count > 0)
            {
                RegisterGroup group = layout.Groups[0];
                for (int i = 0; i < group.Registers.Count && i < MaxRegistersShown; i++)
                {
                    RegisterEntry reg = group.Registers[i];
                    sb.Append(reg.Metadata?.Name ?? reg.Name).Append('=');   // the name the register is shown under
                    sb.AppendFormat(CultureInfo.InvariantCulture, "{0:X}", reg.Value);
                    sb.Append(' ');
                }
            }
            return sb.ToString();
        }

        /// <summary>Turns the live view off.</summary>
        public void Dispose()
        {
            Stop();
        }

        private void OnEntryAdded(DapActivityEntry entry)
        {
            if (!IsActive) return;

            _write(LinePrefix + entry.FormatCompact());

            // On stopped events, show registers
            if (entry.Direction == DapActivityDirection.Event && entry.Command == RetroCore.Debugger.Dap.Protocol.Constants.DapEventNames.Stopped)
            {
                WriteRegisters();
            }
        }
    }
}
