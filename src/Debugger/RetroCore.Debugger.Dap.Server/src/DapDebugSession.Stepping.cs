//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Machines.Base;

namespace RetroCore.Debugger.Dap.Server
{
    // Steps. One instruction is run at once, inside the request. Every other step lets the machine
    // run and is ended by the question the CPU asks before each instruction (ShouldBreak):
    //  - over a call, and out of a subroutine: at one address, but not while a call made since the
    //    step began that returns to that same address is still open (a subroutine that calls itself);
    //  - by source line: at the first instruction of another line.
    public sealed partial class DapDebugSession
    {
        // A place in the program's calls: the one a step must come back to. A CPU with a stack that
        // grows down is judged by its stack pointer, which is right however a subroutine is left (a
        // Z80's POP HL, JP (HL)). Any other CPU is judged by the calls and returns it reports.
        private readonly struct FrameMark
        {
            public const long NoStack = -1;

            public FrameMark(long stack, int openCalls)
            {
                Stack = stack;
                OpenCalls = openCalls;
            }

            // The stack pointer must be above this.
            public readonly long Stack;

            // The number of open calls there.
            public readonly int OpenCalls;
        }

        // Where the step to an address must come back to.
        private FrameMark _stepFrame;

        // Who asked for the step that is under way; null for none, and for the program's own window. When that
        // client goes, the step ends without a stop.
        private volatile object? _stepRequester;

        // The first instruction of a launched program the client wants to stand at; null when none is waited for.
        private uint? _programStart;

        // Set when the CPU is stopped because a step is done, for the message to the clients.
        private bool _stepDone;

        // Where the last step ended. A break point there has not been met yet, and going on from
        // there must not stop at it without having run anything.
        private bool _standsAfterStep;
        private uint _stepEndAddress;

        // How many stops have been told to the clients, of every processor: kept by the session in front.
        private int _stopsTold;

        // A step by source line: the line it began on, and how many calls were open then.
        private bool _lineStep;
        private bool _lineStepInto;
        private SourceLocation _lineStepFrom;
        private int _lineStepCalls;

        // The instruction checked last is a call, so a new open call is that one, not an interrupt.
        private bool _lineStepAtCall;

        // The step by line passes over a subroutine or an interrupt: until this address, with no more
        // than this many calls open.
        private bool _lineStepPasses;
        private uint _lineStepReturn;
        private FrameMark _lineStepReturnFrame;

        // Whether the machine runs, so that a step makes no sense. A CPU that stands counts as stopped:
        // the clients were told so.
        private bool IsMachineRunning
        {
            get
            {
                const StopMode Stands = StopMode.PAUSED | StopMode.STOP | StopMode.HALT | StopMode.CRASHED;
                return MachineHost != null && MachineHost.IsRunning && (DebugCpu!.StopMode & Stands) == 0;
            }
        }

        /// <summary>
        /// Runs one instruction, or a whole subroutine when the program stands at a call: a debugger
        /// window's Step Over. Connected clients are told, as with a client's own step.
        /// </summary>
        /// <param name="refusal">Why nothing was done, or <see langword="null"/>.</param>
        /// <returns><see langword="true"/> when the step was made or is under way.</returns>
        public bool StepOver(out string? refusal) => StepForHost(DapCommands.Next, out refusal);

        /// <summary>
        /// Runs one instruction: a debugger window's Step In.
        /// </summary>
        /// <param name="refusal">Why nothing was done, or <see langword="null"/>.</param>
        /// <returns><see langword="true"/> when the step was made.</returns>
        public bool StepIn(out string? refusal) => StepForHost(DapCommands.StepIn, out refusal);

        /// <summary>
        /// Runs until the subroutine the program is in has returned: a debugger window's Step Out.
        /// </summary>
        /// <param name="refusal">Why nothing was done, or <see langword="null"/>.</param>
        /// <returns><see langword="true"/> when the step is under way.</returns>
        public bool StepOut(out string? refusal) => StepForHost(DapCommands.StepOut, out refusal);

        // The windows show instructions, so their steps are by instruction.
        private bool StepForHost(string command, out string? refusal)
        {
            DapRequest request = new DapRequest
            {
                Command = command,
                Arguments = new NextRequest { ThreadId = _threadId, Granularity = SteppingGranularity.Instruction },
            };
            DapResponse answer = new DapResponse { Command = command };
            TakeTurn(() =>
            {
                if (command == DapCommands.StepOut) HandleStepOut(request, answer);
                else HandleStep(request, answer);
            });
            refusal = answer.Success ? null : answer.Message;
            return answer.Success;
        }

        // Checks what every step needs. False, with the reason in the answer, when it cannot be done.
        private bool CanStep(DapResponse resp)
        {
            resp.Success = false;
            if (_machine == null)
            {
                resp.Message = "No machine attached.";
                return false;
            }
            if (IsMachineRunning)
            {
                resp.Message = "The machine is running. Pause it before stepping.";
                return false;
            }
            // A CPU that stands (HALT) in a machine that goes on: the step is one step, not the start.
            if (MachineHost != null && MachineHost.IsRunning) HoldMachine();
            Front._heldForConfiguration = false;
            return true;
        }

        // Runs until the program is at the address, in the frame the step belongs to.
        private void StepToAddress(uint address, FrameMark frame)
        {
            _stepFrame = frame;
            _breakpoints.AddOneShot(address);
            RunForStep();
        }

        // The launched program is started by the machine itself. Whatever calls are open when it gets to the
        // program, that is the place.
        private void StopAtProgramStart(uint address)
        {
            EndStep();
            _programStart = address;
            _stepRequester = Front._requester;
            _stepFrame = new FrameMark(FrameMark.NoStack, int.MaxValue);
            _breakpoints.AddOneShot(address);
        }

        private void RunForStep()
        {
            _stepRequester = Front._requester;
            ClearStops();
            // A break point on the instruction the program stands at has done its work.
            DebugCpu!.PassBreakpointHere();
            LetMachineRun();
        }

        // A step ended at a break point's address: the break point stands in front of the next instruction,
        // where the program already is.
        private void PassBreakpointAfterStep()
        {
            if (_standsAfterStep && DebugCpu!.BreakpointAddress == _stepEndAddress) DebugCpu!.PassBreakpointHere();
            _standsAfterStep = false;
        }

        // Ends whatever step is under way: any stop does.
        private void EndStep()
        {
            _stepRequester = null;
            _programStart = null;
            _breakpoints.ClearOneShots();
            if (!_lineStep) return;
            _lineStep = false;
            OnHasBreakpointsChanged();
        }

        // The session in front answers for its processors: each has steps of its own.
        private bool HasStepAskedForBy(object client)
        {
            if (ReferenceEquals(_stepRequester, client)) return true;
            DapDebugSession[] behind = _behind;
            for (int i = 0; i < behind.Length; i++)
            {
                if (ReferenceEquals(behind[i]._stepRequester, client)) return true;
            }
            return false;
        }

        private void EndStepsAskedForBy(object? client)
        {
            if (client == null) return;
            if (ReferenceEquals(_stepRequester, client)) EndStep();
            DapDebugSession[] behind = _behind;
            for (int i = 0; i < behind.Length; i++)
            {
                if (ReferenceEquals(behind[i]._stepRequester, client)) behind[i].EndStep();
            }
        }

        // One instruction, inside the request.
        private void StepOneInstruction(MachineBase machine, DapResponse resp)
        {
            int told = Front._stopsTold;
            ClearStops();
            DebugCpu!.PassBreakpointHere();
            long executed;
            bool stopped;
            try { executed = RunOneInstruction(machine, out stopped); }
            catch (Exception ex)
            {
                resp.Success = false;
                resp.Message = "Step failed: " + ex.Message;
                return;
            }
            machine.OnDebuggerStepDone();
            resp.Success = true;
            // The instruction itself was a stop (a watched address), or another processor came to a break point
            // first: that has been told, with its reason.
            if (stopped || Front._stopsTold != told) return;
            TellStepDone(DapStopReason.Step, executed > 0 ? null : "Step requested but CPU did not advance (HLT or stop mode).");
        }

        private void TellStepDone(DapStopReason reason, string? description)
        {
            _standsAfterStep = true;
            _stepEndAddress = DebugCpu!.BreakpointAddress;
            TellStopped(new StoppedEventBody
            {
                Reason = reason,
                ThreadId = _threadId,
                AllThreadsStopped = true,
                Description = description,
            });
        }

        // The program is in this frame now; back in it, the stack pointer is no lower.
        private FrameMark FrameHere()
        {
            long stack = DebugCpu!.TryGetStackPointer(out uint sp) ? (long)sp - 1 : FrameMark.NoStack;
            return new FrameMark(stack, _callStack.Depth);
        }

        // The frame that made the last call. Without a call known here (a test's own call list is on
        // the CPU) only the address counts.
        private FrameMark FrameOfLastCall()
        {
            int last = _callStack.Depth - 1;
            return last < 0 ? new FrameMark(FrameMark.NoStack, 0) : new FrameMark(_callStack.StackAfterCall(last), last);
        }

        // Asked at the address a frame goes on at: is the program back in that frame, and not in one
        // that the same code made further in? Calls that were left are then forgotten.
        private bool IsBackIn(FrameMark frame, uint address)
        {
            bool back = frame.Stack != FrameMark.NoStack && DebugCpu!.TryGetStackPointer(out uint sp)
                ? sp > frame.Stack
                : !HasOpenCallTo(address, frame.OpenCalls);
            if (back) _callStack.KeepFirst(frame.OpenCalls);
            return back;
        }

        // Whether a call made since the step began, and not left yet, returns to the address.
        private bool HasOpenCallTo(uint address, int openCalls)
        {
            for (int i = _callStack.Depth - 1; i >= openCalls; i--)
            {
                if (DebugCpu!.GetStepOutTarget(_callStack.ReturnAddressOf(i)) == address) return true;
            }
            return false;
        }

        private void TellStopped(StoppedEventBody body)
        {
            Front._stopsTold++;
            Front.TellLeftOutLogLines();
            EmitEvent(new DapEvent { Event = DapEventNames.Stopped, Body = body });
        }

        // The Debug Adapter Protocol: a step without a granularity is a step by statement. By line is
        // what the symbols can tell. False when the client wants one instruction, when the line is not
        // known, or when there is nobody to run the machine.
        private bool TryStepByLine(SteppingGranularity? granularity, bool into)
        {
            if (granularity == SteppingGranularity.Instruction || !CanLetRun) return false;
            uint pc = DebugCpu!.BreakpointAddress;
            if (!TryGetSourceLine(pc, out _lineStepFrom)) return false;

            _lineStepInto = into;
            _lineStepCalls = _callStack.Depth;
            _lineStepAtCall = DebugCpu!.TryGetStepOverTarget(out _);
            _lineStepPasses = false;
            _lineStep = true;
            OnHasBreakpointsChanged();
            RunForStep();
            return true;
        }

        // Asked before each instruction during a step by line: is the step done here?
        private bool LineStepEndsAt(uint pc)
        {
            if (_lineStepPasses)
            {
                if (pc != _lineStepReturn || !IsBackIn(_lineStepReturnFrame, pc)) return false;
                _lineStepPasses = false;
            }

            int calls = _callStack.Depth;
            if (calls > _lineStepCalls)
            {
                // Step in goes into a subroutine that has source. Everything else runs to its end:
                // a subroutine without source, any subroutine for step over, and an interrupt, which
                // is no part of the line.
                if (_lineStepInto && _lineStepAtCall && calls == _lineStepCalls + 1 && TryGetSourceLine(pc, out SourceLocation inside))
                {
                    // Still on the line: a SPARC runs the instruction behind the call before it goes there.
                    return !IsOnStartLine(inside);
                }
                uint? back = _callStack.GetStepOutTarget();
                _lineStepReturn = DebugCpu!.GetStepOutTarget(back!.Value);
                _lineStepReturnFrame = FrameOfLastCall();
                _lineStepPasses = true;
                return false;
            }

            // Back in the caller, on another line, or somewhere without source.
            if (calls < _lineStepCalls) return true;
            if (!TryGetSourceLine(pc, out SourceLocation here)) return true;
            if (!IsOnStartLine(here)) return true;
            _lineStepAtCall = DebugCpu!.TryGetStepOverTarget(out _);
            return false;
        }

        private bool IsOnStartLine(SourceLocation at)
            => at.Line == _lineStepFrom.Line && string.Equals(at.Path, _lineStepFrom.Path, StringComparison.Ordinal);

        // The source line of an address, with the same limit as the call stack shows: a symbol far
        // below the address says nothing about it.
        private bool TryGetSourceLine(uint address, out SourceLocation at)
        {
            at = default;
            ISymbolProvider? symbols = DebugCpu?.SymbolProvider;
            if (symbols == null || !symbols.TryGetSourceLocation(address, out at)) return false;
            return !symbols.TryResolveAddress(address, out SymbolEntry near) || address - near.Address <= MaxRenderedSymbolOffset;
        }
    }
}
