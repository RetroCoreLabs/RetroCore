//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Machines.Base;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting;

namespace RetroCore.Hosting.Machines.Engine
{
    /// <summary>
    /// Bridges the CLI run-control contract to the emulation engine's auto-run flag.
    /// </summary>
    /// <remarks>
    /// Registered in the command service container so <c>machine.create</c>, <c>machine.run</c>,
    /// and <c>machine.pause</c> toggle the engine loop instead of touching runner-specific state.
    /// It is also the engine's speed switch for <c>machine.speed</c> (see
    /// <see cref="IMachineSpeedControl"/>).
    /// </remarks>
    public sealed class EngineRunControl : IMachineRunControl, IMachineSpeedControl
    {
        /// <summary>The engine whose auto-run flag this control drives.</summary>
        private readonly EmulationEngine _engine;

        /// <summary>The debugger that may have stopped the machine, or null when there is none.</summary>
        private readonly DapDebugSession? _debugger;

        /// <summary>
        /// Initializes a new <see cref="EngineRunControl"/>.
        /// </summary>
        /// <param name="engine">
        /// The emulation engine to control.
        /// </param>
        /// <param name="debugger">
        /// The debugger that may stop the machine; it tells its clients when the machine runs on.
        /// </param>
        public EngineRunControl(EmulationEngine engine, DapDebugSession? debugger = null)
        {
            _engine = engine;
            _debugger = debugger;
        }

        /// <summary>
        /// Gets a value indicating whether the engine loop is executing instructions.
        /// </summary>
        /// <value>
        /// <c>true</c> when running; <c>false</c> when paused.
        /// </value>
        public bool IsAutoRunning
        {
            get { return _engine.AutoRun; }
        }

        /// <summary>
        /// Starts or pauses the engine's per-frame CPU execution.
        /// </summary>
        /// <param name="enabled">
        /// <c>true</c> to run; <c>false</c> to pause.
        /// </param>
        public void SetAutoRun(bool enabled)
        {
            _engine.SetAutoRun(enabled);
        }

        /// <inheritdoc/>
        public void RunOn()
        {
            MachineBase? machine = _engine.CurrentMachine;
            if (machine != null && machine.Cpu.StopMode == StopMode.PAUSED)
            {
                if (_debugger != null && _debugger.IsAttached)
                {
                    // Clears the stop, tells the debugger's clients, and asks for the run itself.
                    _debugger.Continue();
                }
                else
                {
                    machine.Cpu.ClearStopMode();
                }
            }
            _engine.SetAutoRun(true);
        }

        /// <summary>
        /// Gets a value indicating whether the engine runs the machine as fast as it can.
        /// </summary>
        /// <value>
        /// <c>true</c> at full speed; <c>false</c> at the machine's rated clock.
        /// </value>
        public bool IsFullSpeed
        {
            get { return _engine.FullSpeed; }
        }

        /// <summary>
        /// Switches the engine between the machine's rated clock and full speed.
        /// </summary>
        /// <param name="fullSpeed">
        /// <c>true</c> for full speed; <c>false</c> for the rated clock.
        /// </param>
        public void SetFullSpeed(bool fullSpeed)
        {
            _engine.FullSpeed = fullSpeed;
        }

        /// <inheritdoc/>
        public int SpeedPercent
        {
            get { return _engine.SpeedPercent; }
        }

        /// <inheritdoc/>
        public double RatedClockHz
        {
            get { return _engine.RatedClockHz; }
        }

        /// <inheritdoc/>
        public void SetSpeedPercent(int percent)
        {
            _engine.SpeedPercent = percent;
        }
    }
}
