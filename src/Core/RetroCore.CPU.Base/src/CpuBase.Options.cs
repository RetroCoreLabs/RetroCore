//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Common;

namespace RetroCore.CPU.Base
{
    // The choice of how the CPU runs. It is asked once per run and once per stretch of instructions, never at
    // each instruction, so it costs ExecuteOne nothing.
    public abstract partial class CpuBase
    {
        // The last Why that went to the log, so that it stands there once and not at every run.
        private string _loggedWhy = string.Empty;

        /// <summary>
        /// Gets the options the CPU was given last.
        /// </summary>
        public CpuOptions Options { get; private set; }

        /// <summary>
        /// Gets what the CPU does with <see cref="Options"/>.
        /// </summary>
        public CpuRunsAs RunsAs
        {
            get
            {
                CpuJitState jit = JitState;
                bool isMissed = IsJitWanted && jit == CpuJitState.Off;
                return new CpuRunsAs(TimingInUse, jit, isMissed ? WhyNoJit : string.Empty);
            }
        }

        /// <summary>
        /// Gets whether <see cref="RunAhead"/> can run anything. A machine asks once at the start of a run.
        /// </summary>
        public virtual bool CanRunAhead => false;

        /// <summary>
        /// Gets or sets the ways of counting clocks the CPU model has. Only a CPU whose model can be changed sets it.
        /// </summary>
        protected CpuTimings Timings { get; set; }

        /// <summary>
        /// Gets whether the machine has given the CPU a clock to tell its clocks to at every bus access.
        /// </summary>
        protected virtual bool HasAccessClock => false;

        /// <summary>
        /// Gets what the JIT does now. A CPU that has one overrides it.
        /// </summary>
        protected virtual CpuJitState JitState => CpuJitState.Off;

        /// <summary>
        /// Gets whether the JIT shall be on. A CPU whose <see cref="CpuJit.Automatic"/> can mean on overrides it.
        /// </summary>
        protected virtual bool IsJitWanted => Options.Jit == CpuJit.On;

        /// <summary>
        /// Gets one line for the user that tells why the JIT is off although it is wanted (<see cref="IsJitWanted"/>).
        /// </summary>
        protected virtual string WhyNoJit => "This processor has no JIT.";

        private CpuTiming TimingInUse
        {
            get
            {
                if (HasAccessClock) return CpuTiming.Accurate;
                if (Options.Timing != CpuTiming.Automatic) return Options.Timing;
                return (Timings & CpuTimings.Normal) != 0 ? CpuTiming.Normal : CpuTiming.Fast;
            }
        }

        /// <summary>
        /// Gives the CPU other options.
        /// </summary>
        /// <remarks>
        /// Only while the CPU stands still, from the thread that runs it. Registers, clocks and memory stay as they
        /// are. After another <see cref="CpuOptions.Timing"/> the machine must be reset, because its chips
        /// follow the clocks.
        /// </remarks>
        /// <param name="options">
        /// The new options.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="options"/> is null.
        /// </exception>
        /// <exception cref="NotSupportedException">
        /// The CPU does not have this way of counting clocks. It keeps its old options.
        /// </exception>
        public void Use(CpuOptions options)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            CheckTiming(options.Timing);
            Options = options;
            _loggedWhy = string.Empty;
            OnOptionsChanged();
        }

        /// <summary>
        /// Checks at the start of a run that the CPU has what it was asked for.
        /// </summary>
        /// <remarks>
        /// Writes <see cref="CpuRunsAs.Why"/> to the log, once.
        /// </remarks>
        /// <exception cref="InvalidOperationException">
        /// The options ask for <see cref="CpuTiming.Accurate"/>, and the machine has given the CPU no clock.
        /// </exception>
        public void PrepareToRun()
        {
            if (Options.Timing == CpuTiming.Accurate && !HasAccessClock)
            {
                throw new InvalidOperationException(GetType().Name + " was asked for accurate timing, but the machine has not given it a clock.");
            }
            string why = RunsAs.Why;
            if (why.Length == 0 || why == _loggedWhy) return;
            _loggedWhy = why;
            Logger.Log(GetType().Name + ": " + why, Logger.LogLevel.Warning);
        }

        /// <summary>
        /// Runs many instructions at once, as long as nothing outside the CPU has to happen between them.
        /// </summary>
        /// <remarks>
        /// The result is the same as with <see cref="CanRunAhead"/> false and each instruction run alone.
        /// </remarks>
        /// <param name="most">
        /// The most instructions to run. No chip may be due before the last of them has ended.
        /// </param>
        /// <returns>
        /// The instructions run; 0 when the next one has to be run alone, or when the CPU has stopped in front of it.
        /// </returns>
        public virtual int RunAhead(int most) => 0;

        /// <summary>
        /// Called after <see cref="Use(CpuOptions)"/> has taken other options.
        /// </summary>
        protected virtual void OnOptionsChanged()
        {
        }

        private void CheckTiming(CpuTiming timing)
        {
            CpuTimings needed = timing switch
            {
                CpuTiming.Automatic => Timings,
                CpuTiming.Accurate => CpuTimings.Accurate,
                CpuTiming.Normal => CpuTimings.Normal,
                CpuTiming.Fast => CpuTimings.Fast,
                _ => CpuTimings.None,
            };
            if ((Timings & needed) == 0)
            {
                throw new NotSupportedException(GetType().Name + " cannot count its clocks this way: " + timing + ". It can do: " + Timings + ".");
            }
        }
    }
}
