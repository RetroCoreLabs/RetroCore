//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using RetroCore.Abstractions.Machines.OperatorPanel;
using RetroCore.Buses.S370Channel;
using RetroCore.CPU.S370;
using RetroCore.Devices.S370.Comm3705;
using RetroCore.Devices.S370.CommLines;
using RetroCore.Devices.S370.Console;
using RetroCore.Devices.S370.UnitRecord;

namespace RetroCore.Machines.S370
{
    /// <summary>
    /// The operator panel of the System/360 and System/370, described for the shared operator panel
    /// (<see cref="IOperatorPanelLiveMachine"/>): lamps, lamp rows, keys and switches, with a drawn
    /// layout. The <c>panel</c> setting picks the layout: a generic System/370 panel with the
    /// controls every model has (GA22-7000-4 pages 243-248), or the System/360 Model 50 or Model 65
    /// panel with its roller lamp rows.
    /// </summary>
    /// <remarks>
    /// <para>What each lamp shows, and which lamps stay dark, comes from
    /// <c>src/docs/architecture/s370-operator-panels-research.md</c>: a lamp that showed
    /// microcode or circuit state on the real machine stays dark, never a made-up value. A switch
    /// position that needs IBM microcode (single cycle, ROS compare) or a CPU function this
    /// emulator does not have yet is drawn and refused with a plain message.</para>
    /// <para><b>Glow.</b> While a drawn panel is visible, the run loop samples the panel values
    /// every <c>panel-sample</c> instructions between instruction batches (no work inside the
    /// per-instruction loop) and publishes them at the end of each run slice.</para>
    /// </remarks>
    public abstract partial class S370MachineBase : IOperatorPanelLiveMachine, RetroCore.Abstractions.Machines.IGuestPowerOff, IConsoleKeysMachine
    {
        /// <summary>The <c>panel</c> setting.</summary>
        public const string PanelOption = "panel";

        /// <summary>The <c>panel-sample</c> setting: instructions between two lamp samples, 0 for none.</summary>
        public const string PanelSampleOption = "panel-sample";

        /// <summary>The <c>panel-running-address</c> setting.</summary>
        public const string PanelRunningAddressOption = "panel-running-address";

        /// <summary>Default instructions between two lamp samples (Ronny 2026-12-02: about 1000).</summary>
        public const int DefaultPanelSample = 1000;

        /// <summary>Panel value: the status lamps (bits <see cref="LampWait"/> and up).</summary>
        public const int SourceStatus = 0;

        /// <summary>Panel value: the instruction address row.</summary>
        public const int SourceInstructionAddress = 1;

        /// <summary>Panel value: the storage address row (the last STORE or DISPLAY, or the last sampled storage reference).</summary>
        public const int SourceStorageAddress = 2;

        /// <summary>Panel value: the storage data row (the last STORE or DISPLAY, or the word of the last sampled storage reference).</summary>
        public const int SourceStorageData = 3;

        /// <summary>Panel value: the first roller row; rollers follow.</summary>
        public const int SourceRoller = 4;

        /// <summary>Number of panel values.</summary>
        public const int PanelSources = 10;

        /// <summary>Status bit: WAIT.</summary>
        public const int LampWait = 0;

        /// <summary>Status bit: MANUAL.</summary>
        public const int LampManual = 1;

        /// <summary>Status bit: SYSTEM.</summary>
        public const int LampSystem = 2;

        /// <summary>Status bit: TEST.</summary>
        public const int LampTest = 3;

        /// <summary>Status bit: LOAD.</summary>
        public const int LampLoad = 4;

        /// <summary>Status bit: POWER ON key lamp.</summary>
        public const int LampPower = 5;

        /// <summary>Message for a CPU function the CPU package does not offer yet.</summary>
        private const string NeedsAddressCompare = "The CPU package has no address-compare match yet (GA22-7000-4 \"Address-Compare Controls\" in the chapter \"System Console\": stop when an address matches the address switches), so this cannot work. Nothing was changed.";

        /// <summary>The live lamp values.</summary>
        private readonly OperatorPanelValues _panelValues = new OperatorPanelValues(PanelSources);

        /// <summary>The values now, filled before a publish or capture (machine thread).</summary>
        private readonly ulong[] _panelNow = new ulong[PanelSources];

        /// <summary>Roller positions, one per roller row.</summary>
        private readonly int[] _rollers = new int[6];

        /// <summary>The panel, built on first use; built again when the <c>panel</c> setting changes.</summary>
        private OperatorPanelElement[]? _operatorPanel;

        /// <summary>The drawn layout that goes with <see cref="_operatorPanel"/>.</summary>
        private OperatorPanelLayout? _panelLayout;

        /// <summary>Raised when the POWER OFF key is pressed; the host then switches the machine off.</summary>
        public event RetroCore.Abstractions.Machines.GuestPoweredOffHandler? OnGuestPoweredOff;

        /// <summary>The <c>panel</c> setting.</summary>
        private S370PanelModel _panelModel = S370PanelModel.Generic370;

        /// <summary>The <c>panel-sample</c> setting.</summary>
        private int _panelSample = DefaultPanelSample;

        /// <summary>Instructions left until the next sample.</summary>
        private int _panelCountdown = DefaultPanelSample;

        /// <summary>The <c>panel-running-address</c> setting: show the instruction address while running (only while a panel is visible).</summary>
        private bool _panelRunningAddress = true;

        /// <summary>The address switches.</summary>
        private uint _addressSwitches;

        /// <summary>The data switches.</summary>
        private ulong _dataSwitches;

        /// <summary>Storage select position (index into the layout's positions).</summary>
        private int _storageSelect;

        /// <summary>Rate switch position; 0 = PROCESS.</summary>
        private int _rate;

        /// <summary>The rate switch position INSN STEP, the same index on every model's switch.</summary>
        private const int RateInstructionStep = 1;

        /// <summary>Address compare position; 0 = normal.</summary>
        private int _addressCompare;

        /// <summary>True while the storage address and data rows hold the result of a STORE or DISPLAY.</summary>
        private bool _manualShown;

        /// <summary>What the last STORE or DISPLAY reached.</summary>
        private S370ManualTarget _manualTarget;

        /// <summary>The address of the last STORE or DISPLAY.</summary>
        private uint _manualAddress;

        /// <summary>The data of the last STORE or DISPLAY.</summary>
        private ulong _manualData;

        /// <summary>
        /// Which drawn panel the <c>panel</c> setting picks.
        /// </summary>
        public enum S370PanelModel
        {
            /// <summary>
            /// The controls every System/370 has (GA22-7000-4 pages 243-248), laid out by RetroCore.
            /// </summary>
            Generic370,

            /// <summary>
            /// System/360 Model 50 (A22-6898-1, A22-6908-0): four roller rows, a fixed instruction-address row.
            /// </summary>
            Model50,

            /// <summary>
            /// System/360 Model 65 (GA22-6884-3, Y25-0501-2): six roller rows.
            /// </summary>
            Model65,
        }

        /// <summary>What a manual STORE or DISPLAY reached, for the lamps that show it.</summary>
        private enum S370ManualTarget
        {
            /// <summary>Main storage.</summary>
            Main,

            /// <summary>A general register.</summary>
            General,

            /// <summary>A floating-point register word.</summary>
            Floating,

            /// <summary>A control register.</summary>
            Control,

            /// <summary>A storage key.</summary>
            Key,

            /// <summary>The first word of the current PSW.</summary>
            Psw,
        }

        /// <summary>
        /// Gets the panel elements for the <c>panel</c> setting, in the order a panel lists them.
        /// </summary>
        public IReadOnlyList<OperatorPanelElement> OperatorPanel => _operatorPanel ??= BuildOperatorPanel();

        /// <summary>
        /// Gets the live lamp values.
        /// </summary>
        public OperatorPanelValues PanelValues => _panelValues;

        /// <summary>
        /// Gets a value indicating whether the drawn operator panel is this machine's main display:
        /// always true. A System/360 or System/370 has no screen of its own; the operator looks at
        /// the panel's lamps and works its keys and dials, and types on the console typewriter (the
        /// 3215 at 009), which the window app shows in a tab of its own.
        /// </summary>
        public bool PanelIsMainDisplay => true;

        /// <summary>
        /// Gets the drawn layout for the <c>panel</c> setting.
        /// </summary>
        public OperatorPanelLayout? PanelLayout
        {
            get
            {
                if (_operatorPanel == null) _operatorPanel = BuildOperatorPanel();
                return _panelLayout;
            }
        }

        /// <summary>
        /// Gets a value indicating whether the POWER OFF key was pressed.
        /// </summary>
        public bool GuestPoweredOff { get; private set; }

        /// <summary>
        /// Gets the <c>panel</c> setting.
        /// </summary>
        public S370PanelModel PanelModel => _panelModel;

        /// <summary>
        /// Gets the <c>panel-sample</c> setting: instructions between two lamp samples, 0 for none.
        /// </summary>
        public int PanelSampleInterval => _panelSample;

        /// <summary>
        /// Gets the address switches.
        /// </summary>
        public uint AddressSwitches => _addressSwitches;

        /// <summary>
        /// Gets the data switches.
        /// </summary>
        public ulong DataSwitches => _dataSwitches;

        /// <summary>
        /// Fill a snapshot with the panel values now and the glow counted so far. Machine thread only.
        /// </summary>
        /// <param name="target">The snapshot.</param>
        public void CapturePanel(OperatorPanelSnapshot target)
        {
            FillPanelNow();
            _panelValues.Capture(target, _panelNow);
        }

        /// <summary>
        /// Publish the panel values now for a drawn panel (the run loop does this at the end of each
        /// slice). Machine thread only.
        /// </summary>
        public void PublishPanel()
        {
            FillPanelNow();
            _panelValues.Publish(_panelNow);
        }

        /// <summary>
        /// The device address of the first console printer-keyboard in the device list setting, or null.
        /// </summary>
        /// <returns>Three hex digits, or null.</returns>
        private string? FirstConsoleAddress()
        {
            for (int i = 0; i < _entries.Length; i++)
            {
                S370DeviceEntry? e = _entries[i];
                if (e != null && (e.TypeName == S370ConsoleDeviceType.Name3215 || e.TypeName == S370ConsoleDeviceType.Name3210 || e.TypeName == S370ConsoleDeviceType.Name1052)) return e.AddressText;
            }

            return null;
        }

        /// <summary>
        /// The keys on the device at an address, described with the same key type as the machine's
        /// operator panel: a card reader has ready, not-ready and eof; a card punch and a 1403 or 3211
        /// printer have ready and not-ready; a console printer-keyboard has request. Other devices
        /// have none. The <c>s370.button</c> command lists and presses them. Call on the machine thread.
        /// </summary>
        /// <param name="address">The device address.</param>
        /// <returns>The device's keys, in panel order; empty when it has none.</returns>
        /// <exception cref="ArgumentException">When no device is at the address.</exception>
        public IReadOnlyList<OperatorKey> DeviceKeys(ushort address)
        {
            DeviceAt(address, out S370InstalledDevice d);
            string at = d.Entry.AddressText;
            List<OperatorKey> keys = new List<OperatorKey>(3);
            bool unitRecord = d.Device is S370CardReaderBase || d.Device is S370CardPunchBase || d.Device is S370Printer1403 || d.Device is S370Printer3211;
            if (unitRecord)
            {
                keys.Add(new OperatorKey("ready", "START", "Start key: makes the device ready.", _ => PressDeviceStartKey(address)
                    ? "s370: start key pressed on " + at + "; it is ready."
                    : "s370: start key pressed on " + at + "; it is not ready (no cards, no blank cards or no output)."));
                keys.Add(new OperatorKey("not-ready", "STOP", "Stop key: makes the device not ready.", _ =>
                {
                    PressDeviceStopKey(address);
                    return "s370: stop key pressed on " + at + "; it is not ready.";
                }));
            }

            if (d.Device is S370CardReaderBase)
            {
                keys.Add(new OperatorKey("eof", "END OF FILE", "End-of-file key: the last card in the hopper ends the file.", _ =>
                {
                    PressEndOfFileKey(address);
                    return "s370: end-of-file key pressed on " + at + ".";
                }));
            }

            if (d.Device is S370ConsolePrinterKeyboard console) AddConsoleKeys(keys, console, address, at);
            if (d.Schedulable is Ibm3705Controller controller) AddControllerKeys(keys, controller, at);
            return keys;
        }

        /// <summary>The lights and state of a 3705, for <c>s370.3705-status</c>.</summary>
        /// <param name="address">The device address.</param>
        /// <returns>One line of text.</returns>
        /// <exception cref="ArgumentException">When there is no 3705 at the address.</exception>
        public string Comm3705Status(ushort address)
        {
            DeviceAt(address, out S370InstalledDevice d);
            if (d.Schedulable is not Ibm3705Controller c) throw new ArgumentException("The device at " + d.Entry.AddressText + " is not a 3705.");
            string text = "3705 at " + d.Entry.AddressText
                + ": LOAD " + (c.LoadLight ? "on" : "off")
                + ", TEST " + (c.TestLight ? "on" : "off")
                + ", WAIT " + (c.WaitLight ? "on" : "off")
                + ", HARD STOP " + (c.HardStopLight ? "on" : "off")
                + ", IPL PHASE " + c.Cpu.IplPhase.ToString(CultureInfo.InvariantCulture)
                + ", channel " + (c.Adapter.Operational ? "online" : "offline")
                + (c.Adapter.NotInitialized ? ", not initialized" : ", initialized")
                + ", program address " + c.Cpu.Registers.PC.ToString("X5", CultureInfo.InvariantCulture);
            return c.LastProblem.Length == 0 ? text : text + ". " + c.LastProblem;
        }

        /// <summary>The communication lines of a 3705 (control fields and modem signals of each) or of a 2703 line set (given at its first address).</summary>
        /// <param name="address">The device address.</param>
        /// <returns>The text, a line each; the form of the line file when it has none.</returns>
        public string CommLineStatus(ushort address)
        {
            DeviceAt(address, out S370InstalledDevice d);

            // A 2703 line set: its lines, their commands, modem signals and telnet ports.
            if (d.Service is S370Tcu2703Service tcu) return tcu.Status(d.Entry.Address).TrimEnd();
            if (d.Schedulable is not Ibm3705Controller c) throw new ArgumentException("The device at " + d.Entry.AddressText + " is not a 3705 or a 2703.");
            if (c.Scanner == null) return "3705 at " + d.Entry.AddressText + ": no lines. They come from a file named in its device list line:\n" + CommLineFile.Help;
            string text = "3705 at " + d.Entry.AddressText + ": " + c.Scanner.Lines.Count.ToString(CultureInfo.InvariantCulture) + " line(s)";
            for (int i = 0; i < c.Scanner.Lines.Count; i++)
            {
                text += "\n" + c.Scanner.Describe(i);
                if (c.Scanner.Lines[i].Station is ITcpLineEnd { Port: > 0 } tcp) text += " port " + tcp.Port.ToString(CultureInfo.InvariantCulture);
                if (c.Scanner.Lines[i].Station is ITcpLineEnd { CallTarget: not null } caller) text += " calls " + caller.CallTarget;
            }

            return text;
        }

        /// <summary>The keys and the channel switch of a 3705's panel (GC30-3004-6 pages 5-6 and 10-11).</summary>
        /// <param name="keys">Where they are added.</param>
        /// <param name="controller">The controller.</param>
        /// <param name="at">Its address as text.</param>
        private static void AddControllerKeys(List<OperatorKey> keys, Ibm3705Controller controller, string at)
        {
            keys.Add(new OperatorKey("load", "LOAD", "LOAD key: the 3705 loads its read-only storage and waits for a load from the channel.", _ =>
            {
                controller.PressLoad();
                return controller.LastProblem.Length == 0 ? "s370: LOAD key pressed on the 3705 at " + at + "." : controller.LastProblem;
            }));
            keys.Add(new OperatorKey("interrupt", "INTERRUPT", "INTERRUPT key: a panel interrupt to the 3705's program.", _ =>
            {
                controller.PressInterrupt();
                return "s370: INTERRUPT key pressed on the 3705 at " + at + ".";
            }));
            keys.Add(new OperatorKey("enable", "ENABLE", "Channel interface switch at ENABLE: the 3705 answers the channel.", _ =>
            {
                controller.Adapter.EnableSwitch = true;
                return "s370: the channel interface of the 3705 at " + at + " is enabled.";
            }));
            keys.Add(new OperatorKey("disable", "DISABLE", "Channel interface switch at DISABLE: the 3705 leaves the channel when no command is running.", _ =>
            {
                controller.Adapter.EnableSwitch = false;
                return "s370: the channel interface switch of the 3705 at " + at + " is at DISABLE.";
            }));
        }

        /// <inheritdoc/>
        public IReadOnlyList<OperatorKey> ConsoleKeys(RetroCore.Abstractions.Machines.Console.IMachineConsole console)
        {
            for (int i = 0; i < _installed.Count; i++)
            {
                if (_installed[i].Device is S370ConsolePrinterKeyboard k && string.Equals(k.Console.Name, console.Name, StringComparison.Ordinal)) return DeviceKeys(_installed[i].Entry.Address);
            }

            return Array.Empty<OperatorKey>();
        }

        /// <summary>
        /// The keys of a console printer-keyboard that are not its typewriter keys. 3210 and 3215:
        /// "Console Printer-Keyboards" in GC38-0015-2 (REQUEST, END, CANCEL, READY, NOT READY). 1052:
        /// READY and REQUEST in A22-6908-0 "1052 Printer-Keyboard"; END and CANCEL are not keys of
        /// their own there but typed with the alternate coding key (GA22-6942-1 page 30: the 3210 is
        /// as the 1052 "except that the alternate coding key is removed and the end and cancel keys
        /// are separate pushbuttons"); no NOT READY key for the 1052 in the manuals read.
        /// </summary>
        /// <param name="keys">Where they are added.</param>
        /// <param name="console">The console.</param>
        /// <param name="address">Its address.</param>
        /// <param name="at">Its address as text.</param>
        private void AddConsoleKeys(List<OperatorKey> keys, S370ConsolePrinterKeyboard console, ushort address, string at)
        {
            bool old = console.Model == S370ConsoleModel.Ibm1052;
            string coded = old ? " On the 1052 it is typed with the alternate coding key." : string.Empty;
            keys.Add(new OperatorKey("request", "REQUEST", "REQUEST key: attention from this console, the operator wants to type.", _ =>
            {
                PressRequestKey(address);
                return "s370: REQUEST key pressed on the console at " + at + ".";
            })
            {
                Inactive = () => (console.PendingStatus & S370UnitStatus.Attention) != 0 ? "A request is already pending." : null,
            });
            keys.Add(new OperatorKey("end", "END", "END key: ends the typed line (Enter on your keyboard)." + coded, _ => console.PressEndKey()
                ? "s370: END key pressed on the console at " + at + "."
                : "s370: the console at " + at + " takes no more keys now.")
            {
                Inactive = () => WhyNoLine(console),
            });
            keys.Add(new OperatorKey("cancel", "CANCEL", "CANCEL key: the typed line is thrown away and the program told (Esc on your keyboard)." + coded, _ => console.PressCancelKey()
                ? "s370: CANCEL key pressed on the console at " + at + "."
                : "s370: the console at " + at + " takes no more keys now.")
            {
                Inactive = () => WhyNoLine(console),
            });
            keys.Add(new OperatorKey("ready", "READY", "READY key: puts the printer-keyboard in the ready condition.", _ =>
            {
                console.SetReady(true);
                return "s370: READY key pressed on the console at " + at + "; it is ready.";
            })
            {
                Inactive = () => console.Ready ? "The console is ready." : null,
            });
            if (old) return;
            keys.Add(new OperatorKey("not-ready", "NOT READY", "NOT READY key: puts the printer in the not-ready condition; reads and writes are refused with intervention required.", _ =>
            {
                console.SetReady(false);
                return "s370: NOT READY key pressed on the console at " + at + "; it is not ready.";
            })
            {
                Inactive = () => console.Ready ? null : "The console is not ready.",
            });
        }

        /// <summary>Why END and CANCEL have no effect on a console now.</summary>
        /// <param name="console">The console.</param>
        /// <returns>The reason, or null.</returns>
        private static string? WhyNoLine(S370ConsolePrinterKeyboard console)
        {
            if (console.LineWaiting) return "A finished line already waits for the program to read it.";
            return console.LineBegun || console.ReadWaiting ? null : "Nothing is typed and no read is waiting.";
        }

        /// <summary>
        /// The system-reset key (A22-6821-7 page 125, GA22-7000-4 page 50): CPU reset and I/O system
        /// reset; the CPU enters the stopped state. Call on the machine thread.
        /// </summary>
        public void PressSystemResetKey()
        {
            _cpu.CpuReset();
            _channels.IoSystemReset();
            _iplInProgress = false;
        }

        /// <summary>
        /// The store key: put the data switches into the place the storage-select switch and the
        /// address switches name. Works only in the stopped state; protection is ignored
        /// (A22-6821-7 page 126). Call on the machine thread.
        /// </summary>
        /// <returns>One line saying what was stored.</returns>
        /// <exception cref="InvalidOperationException">When the CPU is not stopped, or the selected place cannot be reached.</exception>
        public string PressStoreKey() => ManualOperation(true);

        /// <summary>
        /// The display key: show the place the storage-select switch and the address switches name in
        /// the data lamps. Works only in the stopped state (A22-6821-7 page 126). Call on the machine thread.
        /// </summary>
        /// <returns>One line saying what is shown.</returns>
        /// <exception cref="InvalidOperationException">When the CPU is not stopped, or the selected place cannot be reached.</exception>
        public string PressDisplayKey() => ManualOperation(false);

        /// <summary>
        /// The set-IC key: the address switches go into the instruction address of the PSW (bits
        /// 40-63). Works only in the stopped state (A22-6821-7 page 126). Call on the machine thread.
        /// </summary>
        /// <returns>One line saying what was set.</returns>
        /// <exception cref="InvalidOperationException">When the CPU is not stopped.</exception>
        public string PressSetIcKey()
        {
            RequireStopped("SET IC");
            uint ia = _addressSwitches & 0x00FFFFFFu;
            _cpu.Registers.PC = ia;
            return "s370: instruction address set to " + ia.ToString("X6", CultureInfo.InvariantCulture) + ".";
        }

        /// <summary>
        /// Sample the panel values once. Called by the run loop every <c>panel-sample</c>
        /// instructions while a drawn panel is visible; machine thread only.
        /// </summary>
        internal void SamplePanel()
        {
            FillPanelNow();
            for (int s = 0; s < PanelSources; s++) _panelValues.Add(s, _panelNow[s]);
            _panelValues.EndSample();
        }

        /// <summary>
        /// The size of the next instruction batch, held to the next sample when sampling is on.
        /// Machine thread only.
        /// </summary>
        /// <param name="batch">The batch the run loop wants.</param>
        /// <returns>The batch to run.</returns>
        internal int PanelBatch(int batch)
        {
            if (_panelSample <= 0 || !_panelValues.Watched) return batch;

            // The instruction before a sample runs alone, with the storage reference noted.
            if (_panelCountdown <= 1)
            {
                NoteStorageReferences();
                return 1;
            }

            return batch < _panelCountdown ? batch : _panelCountdown - 1;
        }

        /// <summary>
        /// Count a finished batch towards the next sample, and sample when it is due. Machine thread only.
        /// </summary>
        /// <param name="executed">Instructions run in the batch.</param>
        internal void PanelBatchDone(int executed)
        {
            if (_panelSample <= 0 || !_panelValues.Watched) return;
            _panelCountdown -= executed;
            if (_panelCountdown > 0) return;
            StopNotingStorageReferences();
            _panelCountdown = _panelSample;
            SamplePanel();
        }

        /// <summary>Read one panel setting; returns false when the argument is not a panel setting.</summary>
        /// <param name="arg">One argument.</param>
        /// <returns>True when it was a panel setting and was applied.</returns>
        /// <exception cref="ArgumentException">When the value is not valid.</exception>
        private bool TryPanelSetting(string arg)
        {
            if (TryValue(arg, PanelOption, out string text))
            {
                S370PanelModel model;
                if (string.Equals(text, "generic", StringComparison.OrdinalIgnoreCase)) model = S370PanelModel.Generic370;
                else if (string.Equals(text, "360-50", StringComparison.OrdinalIgnoreCase)) model = S370PanelModel.Model50;
                else if (string.Equals(text, "360-65", StringComparison.OrdinalIgnoreCase)) model = S370PanelModel.Model65;
                else throw new ArgumentException(PanelOption + " must be generic, 360-50 or 360-65, not '" + text + "'.", nameof(arg));
                if (model != _panelModel)
                {
                    _panelModel = model;
                    _storageSelect = 0;
                    _rate = 0;
                    _cpu.InstructionStep = false;
                    _addressCompare = 0;
                    Array.Clear(_rollers);
                    _selectorDisplay = 0;
                    _operatorPanel = null;
                    _panelLayout = null;
                }

                return true;
            }

            if (TryValue(arg, PanelSampleOption, out text))
            {
                if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n > 1_000_000)
                {
                    throw new ArgumentException(PanelSampleOption + " must be a number from 0 to 1000000, not '" + text + "'.", nameof(arg));
                }

                _panelSample = n;
                _panelCountdown = n > 0 ? n : 1;
                return true;
            }

            if (TryValue(arg, PanelRunningAddressOption, out text))
            {
                if (string.Equals(text, "show", StringComparison.OrdinalIgnoreCase)) _panelRunningAddress = true;
                else if (string.Equals(text, "dark", StringComparison.OrdinalIgnoreCase)) _panelRunningAddress = false;
                else throw new ArgumentException(PanelRunningAddressOption + " must be show or dark, not '" + text + "'.", nameof(arg));
                return true;
            }

            return false;
        }

        /// <summary>Compute every panel value now into <see cref="_panelNow"/>. Machine thread only.</summary>
        private void FillPanelNow()
        {
            StopNotingStorageReferences();
            ref CpuStateS370 s = ref _cpu.Registers.State;
            bool stopped = _cpu.Stopped;
            bool waiting = s.WaitState;
            bool lampTest = _panelModel == S370PanelModel.Model65 && _rollers[5] == 5;
            if (lampTest)
            {
                // Model 65 roller 6 position 6: lamp test, every lamp of the panel on (GA22-6884-3 page 35).
                for (int i = 0; i < PanelSources; i++) _panelNow[i] = ulong.MaxValue;
                return;
            }

            ulong status = 1ul << LampPower;
            if (waiting) status |= 1ul << LampWait;
            if (stopped) status |= 1ul << LampManual;

            // SYSTEM: the CPU is operating and not waiting, or a channel is working (A22-6821-7 page 124).
            if ((!stopped && !waiting && _cpu.StopMode == RetroCore.CPU.Base.StopMode.NONE) || AnyChannelWorking()) status |= 1ul << LampSystem;
            if (PanelTestCondition()) status |= 1ul << LampTest;
            if (_loadIndicator) status |= 1ul << LampLoad;
            _panelNow[SourceStatus] = status;

            // The instruction address: true when stopped or waiting; while running the real row
            // changed with every instruction, which ours does too. Shown while running only when the
            // setting says so and a drawn panel is visible (Ronny 2026-12-02).
            uint ia = s.InstructionAddress & 0x00FFFFFFu;
            bool iaShown = stopped || waiting || (_panelRunningAddress && _panelValues.Watched);
            _panelNow[SourceInstructionAddress] = iaShown ? ia : 0;
            FillStorageRows();
            for (int r = 0; r < 6; r++) _panelNow[SourceRoller + r] = RollerValue(r, stopped, waiting, iaShown, ia, ref s);
        }

        /// <summary>True when a switch is out of its normal position (the TEST lamp, A22-6821-7 page 124).</summary>
        /// <returns>True when TEST lights.</returns>
        private bool PanelTestCondition() => _rate != 0 || _addressCompare != 0;

        /// <summary>True when a device on the device list has a channel program running.</summary>
        /// <returns>True while any channel works.</returns>
        private bool AnyChannelWorking()
        {
            for (int i = 0; i < _installed.Count; i++)
            {
                if (_channels.IsWorking(_installed[i].Entry.Address)) return true;
            }

            return false;
        }

        /// <summary>A 32-bit word on a 36-lamp row with a parity lamp before each byte.</summary>
        /// <param name="v">The word.</param>
        /// <returns>The row bits.</returns>
        private static ulong WithParityGaps(uint v)
        {
            ulong r = 0;
            for (int b = 0; b < 4; b++)
            {
                ulong by = (v >> (24 - (8 * b))) & 0xFF;
                r |= by << (35 - ((9 * b) + 8));
            }

            return r;
        }

        /// <summary>Throw when the CPU is not stopped.</summary>
        /// <param name="key">The key's name, for the message.</param>
        /// <exception cref="InvalidOperationException">When the CPU is not stopped.</exception>
        private void RequireStopped(string key)
        {
            if (!_cpu.Stopped)
            {
                throw new InvalidOperationException("The " + key + " key works only while the CPU is stopped (MANUAL lamp lit; A22-6821-7 page 126). Press SYSTEM RESET first, or wait until the CPU stops.");
            }
        }

        /// <summary>A STORE or DISPLAY to the place the switches name.</summary>
        /// <param name="store">True for STORE, false for DISPLAY.</param>
        /// <returns>What was done.</returns>
        /// <exception cref="InvalidOperationException">When the CPU is not stopped or the place cannot be reached.</exception>
        private string ManualOperation(bool store)
        {
            RequireStopped(store ? "STORE" : "DISPLAY");
            uint a = _addressSwitches & 0x00FFFFFFu;
            string what;
            ulong data = _dataSwitches;
            switch (_panelModel)
            {
                case S370PanelModel.Model50: what = Manual50(store, a, ref data); break;
                case S370PanelModel.Model65: what = Manual65(store, a, ref data); break;
                default: what = ManualGeneric(store, a, ref data); break;
            }

            _manualShown = true;
            _manualData = data;
            return "s370: " + (store ? "stored " : "shown ") + what + ".";
        }

        /// <summary>A manual operation on the generic panel.</summary>
        /// <param name="store">True for STORE.</param>
        /// <param name="a">The address switches.</param>
        /// <param name="data">The data switches in; the value shown out.</param>
        /// <returns>What was reached.</returns>
        private string ManualGeneric(bool store, uint a, ref ulong data)
        {
            uint word = (uint)data;
            switch (_storageSelect)
            {
                case 1:
                {
                    int r = (int)(a & 15);
                    if (store) _cpu.Registers.SetGeneral(r, word);
                    data = _cpu.Registers.GetGeneral(r);
                    SetManual(S370ManualTarget.General, (uint)r);
                    return "general register " + r.ToString(CultureInfo.InvariantCulture) + " = " + ((uint)data).ToString("X8", CultureInfo.InvariantCulture);
                }

                case 2:
                {
                    // Our generic panel: address 0-7 = the words of the floating-point registers
                    // in order (0 = high word of register 0, 1 = its low word, 2 = high word of 2 ...).
                    int w = (int)(a & 7);
                    int reg = (w >> 1) * 2;
                    ulong f = _cpu.Registers.GetFloating(reg);
                    if (store)
                    {
                        f = (w & 1) == 0 ? (f & 0xFFFFFFFFul) | ((ulong)word << 32) : (f & 0xFFFFFFFF00000000ul) | word;
                        _cpu.Registers.SetFloating(reg, f);
                    }

                    data = (w & 1) == 0 ? f >> 32 : f & 0xFFFFFFFFul;
                    SetManual(S370ManualTarget.Floating, (uint)w);
                    return "floating-point register " + reg.ToString(CultureInfo.InvariantCulture) + ((w & 1) == 0 ? " high" : " low") + " word = " + ((uint)data).ToString("X8", CultureInfo.InvariantCulture);
                }

                case 3:
                {
                    if (_cpu.Model.Model != S370Model.System370) throw new InvalidOperationException("A System/360 has no control registers.");
                    int r = (int)(a & 15);
                    if (store) _cpu.Registers.SetControl(r, word);
                    data = _cpu.Registers.GetControl(r);
                    SetManual(S370ManualTarget.Control, (uint)r);
                    return "control register " + r.ToString(CultureInfo.InvariantCulture) + " = " + ((uint)data).ToString("X8", CultureInfo.InvariantCulture);
                }

                case 4: return ManualKey(store, a, ref data);
                default: return ManualMainWord(store, a, ref data);
            }
        }

        /// <summary>A manual operation on the Model 50 panel (A22-6898-1 page 18, A22-6908-0 pages 14-16).</summary>
        /// <param name="store">True for STORE.</param>
        /// <param name="a">The address switches.</param>
        /// <param name="data">The data switches in; the value shown out.</param>
        /// <returns>What was reached.</returns>
        private string Manual50(bool store, uint a, ref ulong data)
        {
            if (_storageSelect == 1) return ManualKey(store, a, ref data);
            if (_storageSelect != 2) return ManualMainWord(store, a, ref data);

            // LOCAL: address switches 22-23 the sector, 24-27 the word (the switches are numbered
            // 8-31, so switch 22 is bit 9 of the value and switch 27 is bit 4).
            int sector = (int)((a >> 8) & 3);
            int wordNo = (int)((a >> 4) & 15);
            if (sector == 3)
            {
                if (store) _cpu.Registers.SetGeneral(wordNo, (uint)data);
                data = _cpu.Registers.GetGeneral(wordNo);
                SetManual(S370ManualTarget.General, (uint)wordNo);
                return "general register " + wordNo.ToString(CultureInfo.InvariantCulture) + " = " + ((uint)data).ToString("X8", CultureInfo.InvariantCulture);
            }

            if (sector == 1 && wordNo == 7 && !store)
            {
                // Local storage 170 (hex): the first half of the current PSW (A22-6908-0 pages 15-16).
                data = (uint)(_cpu.Registers.Psw >> 32);
                SetManual(S370ManualTarget.Psw, 0x170);
                return "first half of the current PSW = " + ((uint)data).ToString("X8", CultureInfo.InvariantCulture);
            }

            throw new InvalidOperationException("That local-storage word is not reachable here: the general registers (sector 11) and, for DISPLAY, the first half of the PSW (local address 170) are. The word layout of the floating-point registers in local storage (sector 10) is not in the pages read, and the other sectors hold microcode working storage.");
        }

        /// <summary>A manual operation on the Model 65 panel (GA22-6884-3 pages 16-19).</summary>
        /// <param name="store">True for STORE.</param>
        /// <param name="a">The address switches.</param>
        /// <param name="data">The data switches in; the value shown out.</param>
        /// <returns>What was reached.</returns>
        private string Manual65(bool store, uint a, ref ulong data)
        {
            if (_storageSelect == 1)
            {
                // LOCAL: address switch 19 = 0 general / 1 floating; the low switches the register.
                bool floating = ((a >> 4) & 1) != 0;
                bool working = floating && ((a >> 3) & 1) != 0;
                if (working) throw new InvalidOperationException("Address switches 19 and 20 both on select a working register, which is microcode state this emulator does not have.");
                if (floating) throw new InvalidOperationException("The floating-point register numbering on the Model 65 local-storage switches is not in the pages read, so it is not built.");
                int r = (int)(a & 15);
                if (store) _cpu.Registers.SetGeneral(r, (uint)data);
                data = _cpu.Registers.GetGeneral(r);
                SetManual(S370ManualTarget.General, (uint)r);
                return "general register " + r.ToString(CultureInfo.InvariantCulture) + " = " + ((uint)data).ToString("X8", CultureInfo.InvariantCulture);
            }

            uint abs = _storageSelect == 2 ? a : a & ~7u;
            uint len = _storageSelect == 2 ? 1u : 8u;
            if (!_cpu.IsInStorage(abs, len)) throw new InvalidOperationException("Address " + abs.ToString("X6", CultureInfo.InvariantCulture) + " is outside installed storage.");
            if (_storageSelect == 2)
            {
                if (store) _storage[abs] = (byte)data;
                data = _storage[abs];
                SetManual(S370ManualTarget.Main, abs);
                return "byte " + abs.ToString("X6", CultureInfo.InvariantCulture) + " = " + ((byte)data).ToString("X2", CultureInfo.InvariantCulture);
            }

            if (store)
            {
                for (int i = 0; i < 8; i++) _storage[abs + i] = (byte)(data >> (56 - (8 * i)));
            }

            ulong v = 0;
            for (int i = 0; i < 8; i++) v = (v << 8) | _storage[abs + i];
            data = v;
            SetManual(S370ManualTarget.Main, abs);
            return "doubleword " + abs.ToString("X6", CultureInfo.InvariantCulture) + " = " + v.ToString("X16", CultureInfo.InvariantCulture);
        }

        /// <summary>A manual word operation in main storage (absolute address, protection ignored).</summary>
        /// <param name="store">True for STORE.</param>
        /// <param name="a">The address switches.</param>
        /// <param name="data">The data switches in; the value shown out.</param>
        /// <returns>What was reached.</returns>
        private string ManualMainWord(bool store, uint a, ref ulong data)
        {
            uint abs = a & ~3u;
            if (!_cpu.IsInStorage(abs, 4)) throw new InvalidOperationException("Address " + abs.ToString("X6", CultureInfo.InvariantCulture) + " is outside installed storage.");
            if (store)
            {
                uint w = (uint)data;
                _storage[abs] = (byte)(w >> 24);
                _storage[abs + 1] = (byte)(w >> 16);
                _storage[abs + 2] = (byte)(w >> 8);
                _storage[abs + 3] = (byte)w;
            }

            data = ((uint)_storage[abs] << 24) | ((uint)_storage[abs + 1] << 16) | ((uint)_storage[abs + 2] << 8) | _storage[abs + 3];
            SetManual(S370ManualTarget.Main, abs);
            return "word " + abs.ToString("X6", CultureInfo.InvariantCulture) + " = " + ((uint)data).ToString("X8", CultureInfo.InvariantCulture);
        }

        /// <summary>A manual storage-key operation on the block holding the address.</summary>
        /// <param name="store">True for STORE.</param>
        /// <param name="a">The address switches.</param>
        /// <param name="data">The data switches in (the key in its low 7 bits, as the key store keeps it); the key out.</param>
        /// <returns>What was reached.</returns>
        private string ManualKey(bool store, uint a, ref ulong data)
        {
            if (!_cpu.IsInStorage(a, 1)) throw new InvalidOperationException("Address " + a.ToString("X6", CultureInfo.InvariantCulture) + " is outside installed storage.");
            int block = (int)(a >> S370StorageKeys.BlockShift);
            if (store) _cpu.StorageKeys.Set(block, (byte)(data & 0x7F));
            data = _cpu.StorageKeys.Get(block);
            SetManual(S370ManualTarget.Key, a);
            return "storage key of block " + block.ToString(CultureInfo.InvariantCulture) + " = " + ((byte)data).ToString("X2", CultureInfo.InvariantCulture);
        }

        /// <summary>Remember what the last manual operation reached.</summary>
        /// <param name="target">The kind of place.</param>
        /// <param name="address">Its address or number.</param>
        private void SetManual(S370ManualTarget target, uint address)
        {
            _manualTarget = target;
            _manualAddress = address;
        }

        /// <summary>The current load-unit address digit for a dial.</summary>
        /// <param name="digit">0 = leftmost.</param>
        /// <returns>The digit.</returns>
        private ulong LoadUnitDigit(int digit) => _iplDevice < 0 ? 0 : (ulong)((_iplDevice >> (8 - (4 * digit))) & 0xF);

        /// <summary>Turn one load-unit dial.</summary>
        /// <param name="digit">0 = leftmost.</param>
        /// <param name="value">The new digit.</param>
        /// <returns>What happened.</returns>
        private string SetLoadUnitDigit(int digit, ulong value)
        {
            int dev = _iplDevice < 0 ? 0 : _iplDevice;
            int shift = 8 - (4 * digit);
            dev = (dev & ~(0xF << shift)) | ((int)value << shift);
            _iplDevice = dev;
            return "s370: load unit " + dev.ToString("X3", CultureInfo.InvariantCulture) + ".";
        }

        /// <summary>Build the panel and its layout for the <c>panel</c> setting.</summary>
        /// <returns>The elements.</returns>
        private OperatorPanelElement[] BuildOperatorPanel()
        {
            List<OperatorPanelElement> list = new List<OperatorPanelElement>(64);
            switch (_panelModel)
            {
                case S370PanelModel.Model50: _panelLayout = Layout50(list); break;
                case S370PanelModel.Model65: _panelLayout = Layout65(list); break;
                default: _panelLayout = LayoutGeneric(list); break;
            }

            // The console REQUEST key belongs to a console printer-keyboard, not to the panel; it
            // stays in the list (no place on the drawing) so panel.press request keeps working.
            list.Add(new OperatorKey("request", "REQUEST", "REQUEST key of the console printer-keyboard at an address (attention from that console).", address =>
            {
                PressRequestKey(S370DeviceEntry.ParseAddress(address!.ToUpperInvariant()));
                return "s370: REQUEST key pressed on the console at " + address + ".";
            })
            {
                Group = "Console",
                ArgumentName = "address",
                ArgumentHelp = "device address of the console, three hex digits such as 009.",
                ArgumentDefault = FirstConsoleAddress,
            });
            return list.ToArray();
        }

        /// <summary>The generic System/370 panel: the controls of GA22-7000-4 pages 243-248, laid out by RetroCore.</summary>
        /// <param name="list">Receives the elements.</param>
        /// <returns>The layout.</returns>
        private OperatorPanelLayout LayoutGeneric(List<OperatorPanelElement> list)
        {
            const string Display = "Display";
            const string Intervention = "Operator intervention";
            const string Control = "Operator control";
            list.Add(new OperatorLampRow("instruction-address", "INSTRUCTION ADDRESS", "The PSW instruction address. Shown while stopped or waiting; while running only when the panel-running-address setting is show and a drawn panel is visible. A row RetroCore adds; the System/370 manual leaves displays to each model.", SourceInstructionAddress, 24) { Group = Display, GroupSize = 4, X = 24, Y = 48 });
            list.Add(new OperatorLampRow("storage-address", "STORAGE ADDRESS", "Address (or register number) of the last STORE or DISPLAY; while running the absolute address of the sampled storage reference.", SourceStorageAddress, 24) { Group = Display, GroupSize = 4, X = 24, Y = 118 });
            list.Add(new OperatorLampRow("storage-data", "STORAGE DATA", "Data of the last STORE or DISPLAY (a word, a register, a storage key); while running the word at the sampled storage reference.", SourceStorageData, 32) { Group = Display, GroupSize = 4, X = 24, Y = 188 });
            // The row label is drawn 26 above the switches, the section title 4 below the section top:
            // the switches start 44 below the section top so "ADDRESS" sits under "ADDRESS AND DATA"
            // instead of on it (before: 290, label and title on the same line).
            list.Add(AddressRow(24, 0, Intervention, 24, 304));
            list.Add(DataRow(32, Intervention, 24, 390));
            list.Add(RateSwitch(false, Intervention, 690, 48));
            list.Add(StorageSelect(new[]
            {
                new OperatorRotaryPosition("main", "MAIN STOR", "Main storage: a word at the address (absolute, protection ignored)."),
                new OperatorRotaryPosition("general", "GEN REG", "General register: address bits 28-31 the register."),
                new OperatorRotaryPosition("floating", "FLT REG", "Floating-point register word: address 0-7, two words per register (ours; the manual leaves it to the model)."),
                new OperatorRotaryPosition("control", "CTRL REG", "Control register: address bits 28-31 the register (System/370 only).")
                {
                    Refusal = _cpu.Model.Model == S370Model.System370 ? null : "A System/360 has no control registers. The switch stays where it was.",
                },
                new OperatorRotaryPosition("key", "STOR KEY", "Storage key of the 2K block holding the address."),
            }, Intervention, 800, 48));
            list.Add(AddressCompare(new[]
            {
                new OperatorRotaryPosition("normal", "NORMAL", "No address compare."),
                new OperatorRotaryPosition("stop", "STOP", "Stop when the instruction address matches the address switches.") { Refusal = NeedsAddressCompare },
            }, Intervention, 910, 48));
            list.Add(IntervalTimerSwitch(Intervention, 690, 170));
            if (_tod != null)
            {
                list.Add(new OperatorToggle("tod-clock", "TOD CLOCK", "Time-of-day clock switch: SET CLOCK works only in the enable-set position (GA22-7000-4 page 247).", "SECURE", "ENABLE SET",
                    () => _tod.SettingEnabled ? 1ul : 0ul, v =>
                    {
                        _tod.SettingEnabled = v != 0;
                        return "s370: time-of-day clock " + (v != 0 ? "may be set." : "secure.");
                    })
                { Group = Intervention, NormalValue = 1, X = 780, Y = 170 });
            }

            list.Add(new OperatorToggle("system-clear", "ENABLE SYSTEM CLEAR", "Enable-system-clear: LOAD clears storage and keys first (the ipl-clear setting; GA22-7000-4 pages 50 and 53).", "OFF", "ON",
                () => _iplClear ? 1ul : 0ul, v =>
                {
                    _iplClear = v != 0;
                    return "s370: enable system clear " + (v != 0 ? "on." : "off.");
                })
            { Group = Intervention, X = 870, Y = 170 });
            AddInterventionKeys(list, Intervention, 690, 290, _cpu.Model.Model != S370Model.System360);
            // Lamps 24 below the section top, clear of the section title; the same on every layout.
            AddOperatorControl(list, Control, 690, 484);
            return new OperatorPanelLayout("IBM System/370 (generic panel)", 1080, 660, new[]
            {
                new OperatorPanelSection("DISPLAY", 10, 10, 640, 240),
                new OperatorPanelSection("ADDRESS AND DATA", 10, 260, 640, 200),
                new OperatorPanelSection("OPERATOR INTERVENTION", 670, 10, 400, 440),
                new OperatorPanelSection("OPERATOR CONTROL", 670, 460, 400, 190),
            });
        }

        /// <summary>The keys of the intervention section.</summary>
        /// <param name="list">Receives them.</param>
        /// <param name="group">The group.</param>
        /// <param name="x">Left edge.</param>
        /// <param name="y">Top edge.</param>
        /// <param name="system370">True for the System/370 keys (RESTART, STORE STATUS).</param>
        /// <param name="first">Colour of SYSTEM RESET, SET IC and STORE.</param>
        /// <param name="last">Colour of DISPLAY.</param>
        private void AddInterventionKeys(List<OperatorPanelElement> list, string group, int x, int y, bool system370, OperatorKeyColour first = OperatorKeyColour.BlueGreen, OperatorKeyColour last = OperatorKeyColour.BlueGreen)
        {
            const int Dx = 72;
            list.Add(new OperatorKey("system-reset", "SYSTEM RESET", "System reset: CPU reset and I/O system reset; the CPU stops (A22-6821-7 page 125).", _ =>
            {
                PressSystemResetKey();
                return "s370: system reset; the CPU is stopped.";
            })
            { OnStrip = false, Group = group, Colour = first, X = x, Y = y });
            list.Add(new OperatorKey("stop", "STOP", "Stop key: the CPU stops at the end of the current instruction, after taking the pending interruptions it is enabled for (A22-6821-7 page 125, GA22-7000-4 pages 31 and 247).", _ =>
            {
                return PressStopKey()
                    ? "s370: stop key pressed; the CPU stops at the end of the current instruction."
                    : "s370: stop key has no effect: the CPU is already stopped (GA22-7000-4 page 247).";
            })
            { OnStrip = false, Group = group, Colour = OperatorKeyColour.Red, X = x + Dx, Y = y, Inactive = () => WhyLoading() ?? (_cpu.Stopped ? "The CPU is already stopped (MANUAL lamp lit)." : null) });
            list.Add(new OperatorKey("start", "START", "Start key: the CPU leaves the stopped state (no effect when it is not stopped).", _ =>
            {
                PressStartKey();
                return "s370: start key pressed.";
            })
            { Group = group, Colour = OperatorKeyColour.Green, X = x + (2 * Dx), Y = y, Inactive = () => WhyLoading() ?? (_cpu.Stopped ? null : "The CPU is not stopped (MANUAL lamp off), so START has no effect.") });
            list.Add(new OperatorKey("set-ic", "SET IC", "Set IC: the address switches go into the PSW instruction address; only while stopped.", _ => PressSetIcKey()) { OnStrip = false, Group = group, Colour = first, X = x + (3 * Dx), Y = y, Inactive = WhyNotStopped });
            list.Add(new OperatorKey("store", "STORE", "Store: the data switches go to the place storage select and the address switches name; only while stopped.", _ => PressStoreKey()) { OnStrip = false, Group = group, Colour = first, X = x, Y = y + 56, Inactive = WhyNotStopped });
            list.Add(new OperatorKey("display", "DISPLAY", "Display: the place storage select and the address switches name is shown in the data lamps; only while stopped.", _ => PressDisplayKey()) { OnStrip = false, Group = group, Colour = last, X = x + Dx, Y = y + 56, Inactive = WhyNotStopped });
            if (system370)
            {
                list.Add(new OperatorKey("restart", "RESTART", "Restart key: a restart interruption (System/370 only).", _ =>
                {
                    PressRestartKey();
                    return "s370: restart key pressed.";
                })
                { Group = group, X = x + (2 * Dx), Y = y + 56, Inactive = WhyLoading });
                list.Add(new OperatorKey("store-status", "STORE STATUS", "Store-status key: the CPU's status goes to absolute 216-511; only while the CPU is stopped.", _ =>
                    PressStoreStatusKey()
                        ? "s370: status stored."
                        : "s370: nothing stored - the store-status key works only while the CPU is stopped.")
                { Group = group, X = x + (3 * Dx), Y = y + 56, Inactive = WhyNotStopped });
            }
        }

        /// <summary>Why a key that works only in the stopped state has no effect now.</summary>
        /// <returns>The reason, or null while the CPU is stopped.</returns>
        private string? WhyNotStopped() => _cpu.Stopped ? null : "Works only while the CPU is stopped (MANUAL lamp lit): press STOP or SYSTEM RESET first.";

        /// <summary>Why START, STOP and RESTART have no effect now: the load did not complete, so the CPU runs nothing until the next load or reset (GA22-7000-4 page 55).</summary>
        /// <returns>The reason, or null.</returns>
        private string? WhyLoading() => _loadIndicator && !_iplInProgress ? "The load did not complete (LOAD lamp lit): the CPU runs nothing until LOAD or SYSTEM RESET." : null;

        /// <summary>
        /// The power-off key: the host switches the machine off, as machine.poweroff does. Call on
        /// the machine thread.
        /// </summary>
        /// <returns>What happened.</returns>
        private string PressPowerOffKey()
        {
            GuestPoweredOff = true;
            RetroCore.Abstractions.Machines.GuestPoweredOffHandler? h = OnGuestPoweredOff;
            if (h == null) return "s370: POWER OFF pressed; this host has no power switch for the machine (machine.poweroff).";
            h(this, "POWER OFF key on the operator panel");
            return "s370: POWER OFF pressed.";
        }

        /// <summary>The operator control section: lamps, power, interrupt, load and the load-unit dials.</summary>
        /// <param name="list">Receives them.</param>
        /// <param name="group">The group.</param>
        /// <param name="x">Left edge.</param>
        /// <param name="y">Top edge.</param>
        /// <param name="load">Colour of LOAD.</param>
        private void AddOperatorControl(List<OperatorPanelElement> list, string group, int x, int y, OperatorKeyColour load = OperatorKeyColour.BlueGreen)
        {
            // Lamps: SYSTEM, MANUAL, WAIT, TEST, LOAD (A22-6821-7 page 124). TEST amber, as in the
            // public-domain drawing; the lit colour of the others is inferred (research 11.2).
            list.Add(new OperatorLamp("system", "SYSTEM", "SYSTEM lamp: the CPU is operating and not waiting, or a channel is working.", () => (StatusNow() & (1ul << LampSystem)) != 0) { Group = group, Source = SourceStatus, Bit = LampSystem, X = x, Y = y });
            list.Add(new OperatorLamp("manual", "MANUAL", "MANUAL lamp: the CPU is in the stopped state.", () => _cpu.Stopped) { Group = group, Source = SourceStatus, Bit = LampManual, X = x + 60, Y = y });
            list.Add(new OperatorLamp("wait", "WAIT", "WAIT lamp: the PSW wait bit is on.", () => _cpu.Registers.State.WaitState) { Group = group, Source = SourceStatus, Bit = LampWait, X = x + 120, Y = y });
            list.Add(new OperatorLamp("test", "TEST", "TEST lamp: a switch is not in its normal position (rate, address compare).", PanelTestCondition) { Group = group, Source = SourceStatus, Bit = LampTest, Colour = OperatorLampColour.Amber, X = x + 180, Y = y });

            // A real lamp: lit from the load key until the IPL ends (GA22-7000-4 page 55).
            list.Add(new OperatorLamp("load-light", "LOAD", "Load lamp: lit from the load key until the initial program load has ended; stays lit when the IPL failed.", () => _loadIndicator) { Group = group, Source = SourceStatus, Bit = LampLoad, X = x + 240, Y = y });
            list.Add(new OperatorKey("power-on", "POWER ON", "POWER ON key: lit white while the machine is on. The machine is on while it exists; pressing it changes nothing.", _ => "s370: power is on.") { OnStrip = false, Group = group, Colour = OperatorKeyColour.Grey, LampSource = SourceStatus, LampBit = LampPower, X = x, Y = y + 50, Inactive = static () => "The machine is already on." });
            list.Add(new OperatorKey("power-off", "POWER OFF", "POWER OFF key: switches the machine off, as the host's power off does (machine.poweroff).", _ => PressPowerOffKey()) { OnStrip = false, Group = group, Colour = OperatorKeyColour.Red, X = x + 72, Y = y + 50 });
            list.Add(new OperatorKey("interrupt", "INTERRUPT", "Interrupt key: an external interruption.", _ =>
            {
                PressInterruptKey();
                return "s370: interrupt key pressed.";
            })
            { Group = group, Colour = OperatorKeyColour.Red, X = x + 144, Y = y + 50 });
            list.Add(new OperatorKey("load", "LOAD", "Load key: reset, then initial program load from the device on the load-unit dials (the ipl-device setting). Then run the machine.", _ =>
            {
                PressLoadKey();
                return LoadFailure ?? "s370: load key pressed; the IPL from " + IplDevice.ToString("X3", CultureInfo.InvariantCulture) + " runs when the machine runs.";
            })
            { Group = group, Colour = load, X = x + 216, Y = y + 50, Inactive = () => _iplDevice < 0 ? "No load unit is set: turn the LOAD UNIT dials to the device address first (the ipl-device setting)." : null });
            for (int d = 0; d < 3; d++)
            {
                int digit = d;
                // The System/360's leftmost dial selects the channel and has eight positions, 0-7
                // (A22-6821-7 page 124; research 2.1); the other dials, and all three on the
                // System/370, are one hex digit.
                int count = digit == 0 && _cpu.Model.Model == S370Model.System360 ? 8 : 16;
                OperatorRotaryPosition[] pos = new OperatorRotaryPosition[count];
                for (int i = 0; i < count; i++) pos[i] = new OperatorRotaryPosition(i.ToString("X", CultureInfo.InvariantCulture), i.ToString("X", CultureInfo.InvariantCulture), "Digit " + i.ToString("X", CultureInfo.InvariantCulture) + ".");
                list.Add(new OperatorRotary("load-unit" + (d + 1).ToString(CultureInfo.InvariantCulture), "LOAD UNIT", "Load-unit dial " + (d + 1).ToString(CultureInfo.InvariantCulture) + " of 3: one hex digit of the IPL device address (the ipl-device setting; GA22-7000-4 page 246).", pos,
                    () => LoadUnitDigit(digit), v => SetLoadUnitDigit(digit, v))
                { Group = group, IsDial = true, X = x + 10 + (d * 60), Y = y + 116 });
            }
        }

        /// <summary>
        /// The status bits as the machine last computed them (at the end of each run slice and at
        /// every sample); one plain 64-bit read, safe from the UI thread.
        /// </summary>
        /// <returns>The status value.</returns>
        private ulong StatusNow() => Volatile.Read(ref _panelNow[SourceStatus]);

        /// <summary>The address switches.</summary>
        /// <param name="bits">Number of switches.</param>
        /// <param name="first">The number printed on the leftmost switch.</param>
        /// <param name="group">The group.</param>
        /// <param name="x">Left edge.</param>
        /// <param name="y">Top edge.</param>
        /// <param name="offsets">Left edge of each switch from x, on an original panel.</param>
        /// <returns>The row.</returns>
        private OperatorToggleRow AddressRow(int bits, int first, string group, int x, int y, int[]? offsets = null) =>
            new OperatorToggleRow("address", "ADDRESS", "Address switches: the address for STORE, DISPLAY, SET IC and address compare.", bits, () => _addressSwitches, v =>
            {
                _addressSwitches = (uint)v;
                return "s370: address switches " + v.ToString("X6", CultureInfo.InvariantCulture) + ".";
            })
            { Group = group, FirstNumber = first, X = x, Y = y, Offsets = offsets };

        /// <summary>The data switches.</summary>
        /// <param name="bits">Number of switches (32 or 64).</param>
        /// <param name="group">The group.</param>
        /// <param name="x">Left edge.</param>
        /// <param name="y">Top edge.</param>
        /// <param name="offsets">Left edge of each switch from x, on an original panel.</param>
        /// <param name="down">How far below y each switch is.</param>
        /// <returns>The row.</returns>
        private OperatorToggleRow DataRow(int bits, string group, int x, int y, int[]? offsets = null, int[]? down = null) =>
            new OperatorToggleRow("data", "DATA", "Data switches: the data STORE puts in storage or a register.", bits, () => _dataSwitches, v =>
            {
                _dataSwitches = v;
                return "s370: data switches " + v.ToString(bits == 64 ? "X16" : "X8", CultureInfo.InvariantCulture) + ".";
            })
            { Group = group, X = x, Y = y, Offsets = offsets, OffsetsDown = down };

        /// <summary>The rate switch.</summary>
        /// <param name="storageInhibit">True to add the Model 65's SINGLE CYCLE STORAGE INHIBIT position.</param>
        /// <param name="group">The group.</param>
        /// <param name="x">Left edge.</param>
        /// <param name="y">Top edge.</param>
        /// <returns>The switch.</returns>
        private OperatorRotary RateSwitch(bool storageInhibit, string group, int x, int y)
        {
            List<OperatorRotaryPosition> p = new List<OperatorRotaryPosition>(3)
            {
                new OperatorRotaryPosition("process", "PROCESS", "Normal running."),
                new OperatorRotaryPosition("insn-step", "INSN STEP", "One instruction per START, then the pending interruptions, then stop (GA22-7000-4 page 246).") { FaceText = "INSN\nSTEP", Angle = -50 },
            };
            if (_panelModel != S370PanelModel.Generic370) p.Add(new OperatorRotaryPosition("single-cycle", "SINGLE CYCLE", "One machine cycle per START.") { FaceText = "SINGLE\nCYCLE", Angle = 50, Refusal = "SINGLE CYCLE steps one microcode cycle; this emulator runs the instruction set, not IBM microcode, so it has no cycles to step. The switch stays where it was." });
            if (storageInhibit) p.Add(new OperatorRotaryPosition("sc-stor-inh", "SC STOR INH", "One machine cycle per START with storage inhibited.") { FaceText = "SINGLE\nCYCLE\nSTORAGE\nINHIBIT", Angle = 95, Refusal = "SINGLE CYCLE STORAGE INHIBIT steps one microcode cycle without storage; this emulator runs the instruction set, not IBM microcode, so it has no cycles to step. The switch stays where it was." });
            return new OperatorRotary("rate", "RATE", "Rate switch (A22-6821-7 page 125).", p.ToArray(), () => (ulong)_rate, v =>
            {
                _rate = (int)v;

                // Position 1 is INSN STEP on every rate switch drawn here; the CPU does the
                // stepping (GA22-7000-4 page 246).
                _cpu.InstructionStep = _rate == RateInstructionStep;
                return "s370: rate " + p[(int)v].Label + ".";
            })
            { Group = group, X = x, Y = y };
        }

        /// <summary>The storage-select switch.</summary>
        /// <param name="positions">Its positions.</param>
        /// <param name="group">The group.</param>
        /// <param name="x">Left edge.</param>
        /// <param name="y">Top edge.</param>
        /// <param name="lever">For a lever: the positions from the top.</param>
        /// <returns>The switch.</returns>
        private OperatorRotary StorageSelect(OperatorRotaryPosition[] positions, string group, int x, int y, int[]? lever = null) =>
            new OperatorRotary("storage-select", "STORAGE SELECT", "Storage select: where STORE and DISPLAY reach.", positions, () => (ulong)_storageSelect, v =>
            {
                _storageSelect = (int)v;
                return "s370: storage select " + positions[(int)v].Label + ".";
            })
            { Group = group, X = x, Y = y, IsLever = lever != null, LeverOrder = lever, Width = lever != null ? 12 : 44, Height = lever != null ? 56 : 44 };

        /// <summary>The address-compare switch.</summary>
        /// <param name="positions">Its positions; 0 is normal.</param>
        /// <param name="group">The group.</param>
        /// <param name="x">Left edge.</param>
        /// <param name="y">Top edge.</param>
        /// <param name="lever">For a lever: the positions from the top.</param>
        /// <returns>The switch.</returns>
        private OperatorRotary AddressCompare(OperatorRotaryPosition[] positions, string group, int x, int y, int[]? lever = null) =>
            new OperatorRotary("address-compare", "ADDRESS COMPARE", "Address compare (A22-6821-7 page 126).", positions, () => (ulong)_addressCompare, v =>
            {
                _addressCompare = (int)v;
                return "s370: address compare " + positions[(int)v].Label + ".";
            })
            { Group = group, X = x, Y = y, IsLever = lever != null, LeverOrder = lever, Width = 12, Height = 56 };

        /// <summary>The interval-timer switch: drawn, the disable position refused.</summary>
        /// <param name="group">The group.</param>
        /// <param name="x">Left edge.</param>
        /// <param name="y">Top edge.</param>
        /// <returns>The switch.</returns>
        private static OperatorToggle IntervalTimerSwitch(string group, int x, int y) =>
            new OperatorToggle("interval-timer", "INTERVAL TIMER", "Interval timer switch: disable stops the timer being updated.", "ENABLE", "DISABLE", () => 0, _ => "s370: interval timer enabled.")
            {
                Group = group,
                X = x,
                Y = y,
                Width = 12,
                Height = 56,
                OnRefusal = "The CPU package has no switch to stop interval-timer updates yet (GA22-7000-4 page 248), so DISABLE cannot work. The switch stays at ENABLE.",
            };

        /// <summary>Lamp bits of a roller row: lamp i shows bit 35 - i.</summary>
        /// <param name="lamps">Number of lamps.</param>
        /// <returns>The bits.</returns>
        private static int[] RollerBits(int lamps)
        {
            int[] b = new int[lamps];
            for (int i = 0; i < lamps; i++) b[i] = lamps - 1 - i;
            return b;
        }
    }
}
