//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Machines.Base;

namespace RetroCore.Debugger.Dap.Server
{
    // What a client can ask the session to do with the machine when it joins and when it goes.
    // Without a wish from the client the Debug Adapter Protocol's text for disconnect holds: joining
    // never pauses a running machine, leaving after "attach" lets it run on, and leaving after
    // "launch" ends it. An emulated machine is ended by stopping it; its state is kept.
    public sealed partial class DapDebugSession
    {
        /// <summary>The stop reason text of a stop a client asked for with "stop at entry".</summary>
        internal const string StopAtEntryReason = "stopped at entry";

        /// <summary>The stop reason text of a pause a client asked for when it joined.</summary>
        internal const string PausedOnAttachReason = "paused on attach";

        /// <summary>The stop reason text for a client that joins a machine that stands still.</summary>
        internal const string StoodAlreadyReason = "the machine stood still";

        /// <summary>The stop reason text of a machine left stopped by a client that went.</summary>
        internal const string StoppedOnDisconnectReason = "stopped on disconnect";

        /// <summary>The stop reason text of a machine a client ended with "terminate".</summary>
        internal const string TerminatedReason = "terminated";

        /// <summary>The stop reason text of a loaded program that waits for the client's break points.</summary>
        internal const string HeldForConfigurationReason = "held until configurationDone";

        // The client has sent "configurationDone" since its "initialize". It may come before or after
        // the launch.
        private bool _configurationDone;

        // The launched program waits for "configurationDone". The clients are not told of a stop.
        private bool _heldForConfiguration;

        // True when the machine stood for the clients too before it was held.
        private bool _stoodBeforeHeld;

        // True when the last client to join did so with "launch", false after "attach".
        private bool _startedByLaunch;

        // What "disconnect" does to the machine. A disconnect that is the first half of a restart
        // leaves it running: the launch that follows finds the machine as it was.
        private bool LeavingEndsTheMachine(Protocol.Requests.DisconnectRequest? args)
        {
            if (args?.SuspendDebuggee == true || args?.TerminateDebuggee == true) return true;
            if (args?.TerminateDebuggee == false || args?.Restart == true) return false;
            return _startedByLaunch;
        }

        // "terminate": the machine is stopped and the clients are told that debugging is over. The
        // session itself goes on, so a client can still look at registers and memory.
        private void HandleTerminate(DapResponse resp)
        {
            if (_machine == null)
            {
                resp.Success = false;
                resp.Message = "No machine attached.";
                return;
            }
            if (DebugCpu!.StopMode == StopMode.NONE)
            {
                StopCpu(TerminatedReason);
            }
            resp.Success = true;
            EmitEvent(new DapEvent { Event = DapEventNames.Terminated, Body = new TerminatedEventBody() });
        }

        // The client launched with "stop at entry": the machine is paused and the client is
        // told it stands at entry. A machine that stands still already is only reported.
        private void StopAtEntryForClient()
        {
            if (DebugCpu!.StopMode != StopMode.NONE)
            {
                _heldForConfiguration = false;
                TellStopped(new StoppedEventBody
                {
                    Reason = DapStopReason.Entry,
                    Description = StopAtEntryReason,
                    ThreadId = _threadId,
                    AllThreadsStopped = true,
                });
                return;
            }

            // The stop message is sent by the stop handler, which knows this reason text.
            StopCpu(StopAtEntryReason);
        }

        // A client joins. A machine that stands still is left as it is: the pause is somebody else's. The
        // client is told, because without it the client takes the machine for running and shows no
        // registers and no steps. A running machine is paused when the client asked for that.
        private void WelcomeJoiningClient(bool pause)
        {
            if (DebugCpu!.StopMode != StopMode.NONE)
            {
                TellStopped(new StoppedEventBody
                {
                    Reason = DapStopReason.Pause,
                    Description = StoodAlreadyReason,
                    ThreadId = 1,
                    AllThreadsStopped = true,
                });
                return;
            }
            if (pause) StopCpu(PausedOnAttachReason);
        }

        // The client goes and asked for the machine not to run on. A running machine is
        // paused; one that stands still already stays as it is.
        private void LeaveMachineStoppedForLeavingClient()
        {
            if (DebugCpu!.StopMode != StopMode.NONE) return;
            StopCpu(StoppedOnDisconnectReason);
        }

        // "launch" names a program file: the machine loads it its own way (IProgramLoadable -
        // the same door the host uses for a file dropped on the window). It is asked to start
        // the program unless the client wants to stand at entry. S-record and Intel HEX files go
        // into every machine. False, with the reason, when the machine cannot take the file.
        // With "textStart" the file is plain bytes for that address, and starts there.
        private bool TryLoadLaunchProgram(string program, string? textStart, bool stopOnEntry, out string problem)
        {
            if (_machine == null)
            {
                problem = "This machine cannot load a program file: " + program;
                return false;
            }
            if (string.IsNullOrWhiteSpace(textStart)) return ProgramFileLoader.TryLoad(_machine, program, !stopOnEntry, out problem);

            string digits = textStart.Trim();
            if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) digits = digits.Substring(2);
            if (!uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint address))
            {
                problem = "launch: 'textStart' is a hexadecimal address, not '" + textStart + "'";
                return false;
            }

            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(program);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                problem = "Failed to load program: " + program + ". " + ex.Message;
                return false;
            }
            if (ProgramFileLoader.TryLoadBytes(_machine, bytes, address, address, out problem, program)) return true;
            problem = "Failed to load program: " + program + ". " + problem;
            return false;
        }

        // The launch loaded a program and its break points are still to come: the program waits.
        private void HoldForConfiguration()
        {
            _stoodBeforeHeld = DebugCpu!.StopMode == StopMode.PAUSED;
            _heldForConfiguration = true;
            StopCpu(HeldForConfigurationReason);
        }

        // "configurationDone": all break points are set, a launched program begins.
        private void HandleConfigurationDone(DapResponse resp)
        {
            resp.Success = true;
            _configurationDone = true;
            if (!_heldForConfiguration || _machine == null) return;
            if (_stoodBeforeHeld)
            {
                Continue();
                return;
            }
            _heldForConfiguration = false;
            ClearStops();
            LetMachineRun();
        }

        // The launch loaded a program and the client did not ask to stand at entry: a machine
        // that stood paused runs on, and the clients are told.
        private void StartLaunchedProgram()
        {
            // A load that resets the processor takes its pause away, but the host still holds the machine.
            if (DebugCpu!.StopMode != StopMode.PAUSED && !Front._holdsMachine) return;
            Continue();
        }
    }
}
