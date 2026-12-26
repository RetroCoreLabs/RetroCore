//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;
using RetroCore.CPU.S370;

namespace RetroCore.Machines.S370
{
    /// <summary>
    /// The machine's log lines (<see cref="S370LogCategory.Machine"/>): power-on, reset, the
    /// load key and its IPL (device, PSW loaded, or why it did not complete), the operator keys,
    /// and why the machine stops running instructions. The switches are the <c>s370.log</c>
    /// command (<see cref="S370LogCommandModule"/>).
    /// </summary>
    public abstract partial class S370MachineBase
    {
        /// <summary>
        /// Why the last run slice ran no instructions, so a state that lasts many slices (the
        /// CPU stopped, a load that did not complete) is written once, not once per slice.
        /// Null while instructions run.
        /// </summary>
        private string? _idleLogged;

        /// <summary>Gets a value indicating whether machine lines are written now.</summary>
        private static bool MachineLogOn => S370Log.IsOn(S370LogCategory.Machine);

        /// <summary>Write one machine line. Call only when <see cref="MachineLogOn"/> is true.</summary>
        /// <param name="text">The line.</param>
        private static void LogMachine(string text) => S370Log.Write(S370LogCategory.Machine, text);

        /// <summary>Write the power-on line.</summary>
        private void LogPowerOn()
        {
            if (!MachineLogOn) return;
            LogMachine("power on: " + _cpu.Model.Model + ", storage " + (_cpu.StorageSize / 1024).ToString(CultureInfo.InvariantCulture)
                + " KB, " + _installed.Count.ToString(CultureInfo.InvariantCulture) + " device(s) on the device list");
        }

        /// <summary>Write the reset line.</summary>
        private void LogReset()
        {
            _idleLogged = null;
            if (MachineLogOn) LogMachine("reset: CPU reset, I/O system reset, machine time from zero");
        }

        /// <summary>Write the load-key line.</summary>
        /// <param name="address">The IPL device address.</param>
        private void LogLoadKey(ushort address)
        {
            _idleLogged = null;
            if (!MachineLogOn) return;
            LogMachine("load key: " + (_iplClear ? "system-clear reset" : "initial program reset") + ", then IPL from "
                + address.ToString("X3", CultureInfo.InvariantCulture));
        }

        /// <summary>Write the line for the start of the IPL I/O operation.</summary>
        /// <param name="address">The IPL device address.</param>
        private void LogIplStarted(ushort address)
        {
            if (MachineLogOn) LogMachine("IPL I/O operation started on " + address.ToString("X3", CultureInfo.InvariantCulture) + " (read 24 bytes to location 0, chain to the CCWs at 8)");
        }

        /// <summary>
        /// Write the line for a load that did not complete. A problem, so it goes to the log
        /// whether the machine part is on or not.
        /// </summary>
        private void LogLoadFailed()
        {
            RetroCore.Common.Logger.Log("[S370 Machine] load did not complete: " + _loadFailure,
                RetroCore.Common.Logger.LogLevel.Warning);
        }

        /// <summary>
        /// Keep a problem for <see cref="Problems"/> and write it to the log, whether any log part
        /// is on or not.
        /// </summary>
        /// <param name="message">What went wrong, in plain words.</param>
        private void AddProblem(string message)
        {
            _problems.Add(message);
            RetroCore.Common.Logger.Log("[S370 Machine] " + message, RetroCore.Common.Logger.LogLevel.Warning);
        }

        /// <summary>Write the line for a completed IPL: the PSW now current.</summary>
        /// <param name="address">The IPL device address.</param>
        private void LogIplDone(ushort address)
        {
            if (!MachineLogOn) return;
            LogMachine("IPL from " + address.ToString("X3", CultureInfo.InvariantCulture) + " complete: PSW "
                + _cpu.Registers.Psw.ToString("X16", CultureInfo.InvariantCulture)
                + (_cpu.ExtendedControlMode ? " (EC mode, address stored at 186)" : " (BC mode, address stored at 2)") + ", load indicator off");
        }

        /// <summary>Write the line for an operator key.</summary>
        /// <param name="key">The key, in words.</param>
        private static void LogKey(string key)
        {
            if (MachineLogOn) LogMachine(key + " key pressed");
        }

        /// <summary>
        /// Write why a run slice runs no instructions, once for as long as the reason stays the
        /// same.
        /// </summary>
        /// <param name="reason">The reason, in words.</param>
        private void LogIdle(string reason)
        {
            if (!MachineLogOn || string.Equals(_idleLogged, reason, System.StringComparison.Ordinal)) return;
            _idleLogged = reason;
            LogMachine("not running instructions: " + reason);
        }

        /// <summary>Note that instructions run again, so the next idle reason is written.</summary>
        private void LogRunning()
        {
            if (_idleLogged == null) return;
            _idleLogged = null;
            if (MachineLogOn) LogMachine("running instructions (PSW " + _cpu.Registers.Psw.ToString("X16", CultureInfo.InvariantCulture) + ")");
        }

        /// <summary>Write why the machine stopped: the CPU entered a stop the engine does not run through.</summary>
        private void LogCpuHalt()
        {
            if (MachineLogOn) LogMachine("machine stops: CPU " + _cpu.StopMode + " - " + _cpu.LastStopReason);
        }
    }
}
