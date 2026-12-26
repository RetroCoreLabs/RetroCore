//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.CPU.IBM3705;
using RetroCore.Devices.S370.Comm3705;
using RetroCore.Devices.S370.Comm3705.NcpHle;
using RetroCore.Devices.S370.CommLines;
using RetroCore.Devices.S370.Display3270;

namespace RetroCore.Machines.S370
{
    /// <summary>
    /// The 3705 communications controller type of the device list (type <c>3705</c>): one
    /// <see cref="Ibm3705Controller"/> with a type 2 channel adapter, its processor run by the
    /// machine's scheduler.
    /// </summary>
    /// <remarks>
    /// <para>Two modes, chosen per 3705 by the MODE value: <c>real</c> (the default) runs the 3705's own
    /// processor, which loads IBM's read-only storage and then whatever program the host loads;
    /// <c>ncp-hle</c> is the high-level emulation of NCP (<see cref="NcpHleController"/>): the 3705
    /// acts as one with its NCP already loaded, answered by C# from the SNA manuals, as TK5 expects
    /// (Ronny's decision of 2026-12-03). Entry text in that mode:
    /// <c>3705:ADDRESS:MODEL:STORAGE:ROM:LINES:ncp-hle[:LOCAL[:REMOTE[:LOCALSUBAREA[:REMOTESUBAREA[:IDNUM[:UNITS[:MAXSUBA]]]]]]]</c>,
    /// with MODEL, STORAGE, ROM and LINES not used (give <c>II:128:*:*</c>); LOCAL and REMOTE are the
    /// NCPs' load module names (REMOTE <c>*</c> for none), the subareas are decimal, IDNUM is the switched
    /// 3274's terminal identification in hex, UNITS its display LUs, MAXSUBA the network's highest
    /// subarea (default 31).</para>
    /// Entry text <c>3705:ADDRESS[:MODEL[:STORAGE[:ROM[:LINES]]]]</c>: MODEL is <c>I</c> (3705-I), <c>II</c>
    /// (3705-II models E to H, the default) or <c>II-J</c> (3705-II models J to L); STORAGE is in K
    /// (default 128, a chosen value); ROM is the file with the controller's read-only storage, 512
    /// bytes, or <c>*</c> for none (the default); a relative ROM path is taken from the machine's
    /// ROMs folder (<see cref="S370HostFiles.ResolveRom(string)"/>), so IBM's image for the type 2
    /// channel adapter is <c>3705-ROS-CA23/3705-ros-ca23.bin</c>; LINES is the file with the communication lines
    /// (<see cref="CommLineFile.Help"/>), which gives the 3705 a type 2 scanner, or <c>*</c> for none
    /// (the default). Without the ROM the 3705 stops while loading, stays off
    /// the channel (condition code 3) and the machine's <c>Problems</c> say so.
    /// </remarks>
    public sealed class S370Comm3705DeviceType : IS370DeviceType, IS370DeviceTypeValueCounts
    {
        /// <summary>The machine's host file rule.</summary>
        private readonly S370HostFiles _files;

        /// <summary>Type name.</summary>
        public const string TypeName = "3705";

        /// <summary>Model value: 3705-I.</summary>
        public const string ModelI = "I";

        /// <summary>Model value: 3705-II models E to H.</summary>
        public const string ModelII = "II";

        /// <summary>Model value: 3705-II models J to L.</summary>
        public const string ModelIIJ = "II-J";

        /// <summary>The values a 3705 entry takes.</summary>
        public const string Declaration = "address:Device address (3 hex digits, such as 660):text"
            + ";model:Model (I, II for models E to H, or II-J for models J to L):text"
            + ";storage:Storage in K:int:16:512"
            + ";rom:Read-only storage file of 512 bytes, a relative path from the ROMs folder, such as 3705-ROS-CA23/3705-ros-ca23.bin (* for none, the 3705 then cannot load):text"
            + ";lines:File with the communication lines, which gives the 3705 a type 2 scanner (* for none):text"
            + ";mode:real (the 3705's own processor and program, the default) or ncp-hle (high-level emulation of an already loaded NCP, as TK5 expects):text"
            + ";local:With ncp-hle, the local NCP's load module name, such as N07:text"
            + ";remote:With ncp-hle, the remote NCP's load module name, such as N08 (* for none):text"
            + ";localsubarea:With ncp-hle, the local NCP's subarea:int:1:255"
            + ";remotesubarea:With ncp-hle, the remote NCP's subarea:int:1:255"
            + ";idnum:With ncp-hle, the terminal identification (IDNUM, hex) of the switched 3274 that dials in when a TN3270 client connects:text"
            + ";units:With ncp-hle, display logical units of that 3274:int:1:32"
            + ";maxsuba:With ncp-hle, MAXSUBA, the network's highest subarea:int:1:255";

        /// <summary>Mode value: the 3705's own processor (the default).</summary>
        public const string ModeReal = "real";

        /// <summary>Mode value: the high-level emulation of an already loaded NCP.</summary>
        public const string ModeNcpHle = "ncp-hle";

        /// <summary>The storage of an entry that does not give it, in K.</summary>
        private const string DefaultStorage = "128";

        /// <summary>Make the type.</summary>
        /// <param name="files">The machine's host file rule.</param>
        public S370Comm3705DeviceType(S370HostFiles files)
        {
            ArgumentNullException.ThrowIfNull(files);
            _files = files;
        }

        /// <inheritdoc/>
        public string Name => TypeName;

        /// <inheritdoc/>
        public string Description => "IBM 3705 communications controller with a type 2 channel adapter";

        /// <inheritdoc/>
        public string ParameterDeclaration => Declaration;

        /// <inheritdoc/>
        public bool AcceptsValueCount(int count) => count >= 1 && count <= 13;

        /// <inheritdoc/>
        public bool Check(S370DeviceEntry entry, out string error)
        {
            if (!TryMode(entry, out bool hle, out error)) return false;
            if (hle) return TryHleSettings(entry, out _, out error);
            if (!TryModel(entry, out Ibm3705Model model, out error)) return false;
            try
            {
                Ibm3705ModelProfile.Create(model, StorageOf(entry));
            }
            catch (ArgumentOutOfRangeException)
            {
                error = "IBM made no 3705-" + entry.ValueOr(1, ModelII) + " with " + entry.ValueOr(2, DefaultStorage) + "K of storage.";
                return false;
            }

            string rom = entry.ValueOr(3, S370HostFiles.NoFile);
            if (!_files.CheckRom(rom, out error)) return false;
            if (!TryLines(entry, out _, out error)) return false;
            if (S370HostFiles.IsNone(rom)) return true;
            long length = new FileInfo(_files.ResolveRom(rom)).Length;
            if (length == Ibm3705Cpu.BootstrapSize) return true;
            error = "the 3705 read-only storage file must hold 512 bytes; " + _files.ResolveRom(rom) + " holds " + length.ToString(CultureInfo.InvariantCulture) + ".";
            return false;
        }

        /// <inheritdoc/>
        public S370InstalledDevice Create(S370DeviceEntry entry)
        {
            if (!TryMode(entry, out bool hle, out string modeError)) throw new ArgumentException(modeError);
            if (hle)
            {
                if (!TryHleSettings(entry, out NcpHleSettings? settings, out modeError)) throw new ArgumentException(modeError);
                NcpHleController emulated = new NcpHleController(settings!);
                return new S370InstalledDevice(entry, emulated, null, emulated, new S370NcpHleService(emulated, "3705 at " + entry.AddressText + " (NCP high-level emulation)"))
                {
                    MoreBlockTerminals = DisplaysOf(emulated, entry.AddressText),
                };
            }

            if (!TryModel(entry, out Ibm3705Model model, out string error)) throw new ArgumentException(error);
            if (!TryLines(entry, out CommLineFile? lines, out error)) throw new ArgumentException(error);
            string rom = entry.ValueOr(3, S370HostFiles.NoFile);
            byte[] image = S370HostFiles.IsNone(rom) ? Array.Empty<byte>() : File.ReadAllBytes(_files.ResolveRom(rom));
            Ibm3705Controller controller = new Ibm3705Controller(model, StorageOf(entry), image, lines);
            return new S370InstalledDevice(entry, controller.Adapter, null, controller, new S370Comm3705Service(controller, "3705 at " + entry.AddressText))
            {
                MoreBlockTerminals = DisplaysOf(controller, entry.AddressText),
            };
        }

        /// <summary>
        /// The screens of the SNA 3274s on the controller's lines, each offered through the
        /// machine's shared 3270 server like a channel 3270. A screen's name is the 3705's
        /// address, the line's interface address and the LU's local address, such as 660-020-02.
        /// </summary>
        /// <param name="controller">The controller.</param>
        /// <param name="address">The 3705's device address.</param>
        /// <returns>The endpoints; empty without SNA 3274s.</returns>
        private static IBlockTerminalEndpoint[] DisplaysOf(Ibm3705Controller controller, string address)
        {
            if (controller.Scanner == null) return Array.Empty<IBlockTerminalEndpoint>();
            int count = 0;
            for (int i = 0; i < controller.Scanner.Lines.Count; i++)
            {
                if (controller.Scanner.Lines[i].Station is Ibm3274SdlcStation { Sna: not null } s) count += s.Sna.Units.Length;
            }

            IBlockTerminalEndpoint[] endpoints = new IBlockTerminalEndpoint[count];
            int n = 0;
            for (int i = 0; i < controller.Scanner.Lines.Count; i++)
            {
                if (controller.Scanner.Lines[i].Station is not Ibm3274SdlcStation { Sna: not null } station) continue;
                ReadOnlySpan<Ibm3274SnaUnit> units = station.Sna.Units;
                for (int u = 0; u < units.Length; u++)
                {
                    string name = address + "-" + controller.Scanner.AddressOf(i).ToString("X3", CultureInfo.InvariantCulture)
                        + "-" + units[u].Address.ToString("D2", CultureInfo.InvariantCulture);
                    endpoints[n++] = new Tn3270SharedEndpoint(units[u], units[u].Model, string.Empty, false, name);
                }
            }

            return endpoints;
        }

        /// <summary>
        /// The screens of the switched 3274 of the high-level emulation, each offered through the
        /// machine's shared 3270 server: the 3705's address and the LU's local address, such as 660-02,
        /// in the group NCP and the 3705's address, such as NCP660 (a TN3270 client asks for it with the
        /// terminal type IBM-3278-2@NCP660 and gets the first free display; the selector takes letters
        /// and digits only). A client that connects to one switches its display on, and the 3274 dials in.
        /// </summary>
        /// <param name="controller">The emulated 3705.</param>
        /// <param name="address">Its device address.</param>
        /// <returns>The endpoints.</returns>
        private static IBlockTerminalEndpoint[] DisplaysOf(NcpHleController controller, string address)
        {
            ReadOnlySpan<Ibm3274SnaUnit> units = controller.Network.Cluster.Units;
            IBlockTerminalEndpoint[] endpoints = new IBlockTerminalEndpoint[units.Length];
            for (int u = 0; u < units.Length; u++)
            {
                endpoints[u] = new Tn3270SharedEndpoint(units[u], units[u].Model, GroupOf(address), false, address + "-" + units[u].Address.ToString("D2", CultureInfo.InvariantCulture));
            }

            return endpoints;
        }

        /// <summary>The shared server group of the displays of an emulated 3705: NCP and its address, such as NCP660.</summary>
        /// <param name="address">The 3705's device address.</param>
        /// <returns>The group name.</returns>
        public static string GroupOf(string address) => "NCP" + address;

        /// <summary>Read the mode value.</summary>
        private static bool TryMode(S370DeviceEntry entry, out bool hle, out string error)
        {
            string text = entry.ValueOr(5, ModeReal);
            error = string.Empty;
            hle = string.Equals(text, ModeNcpHle, StringComparison.OrdinalIgnoreCase);
            if (hle || string.Equals(text, ModeReal, StringComparison.OrdinalIgnoreCase)) return true;
            error = "the 3705 mode must be " + ModeReal + " or " + ModeNcpHle + ", not '" + text + "'.";
            return false;
        }

        /// <summary>Read the values of the high-level emulation.</summary>
        private static bool TryHleSettings(S370DeviceEntry entry, out NcpHleSettings? settings, out string error)
        {
            settings = null;
            error = string.Empty;
            NcpHleSettings s = new NcpHleSettings();
            s.LocalName = entry.ValueOr(6, s.LocalName);
            string remote = entry.ValueOr(7, S370HostFiles.NoFile);
            s.RemoteName = S370HostFiles.IsNone(remote) ? string.Empty : remote;
            if (!TryInt(entry, 8, s.LocalSubarea, NumberStyles.None, out int localSubarea, out error)) return false;
            if (!TryInt(entry, 9, s.RemoteSubarea, NumberStyles.None, out int remoteSubarea, out error)) return false;
            if (!TryInt(entry, 10, (int)s.TerminalId, NumberStyles.AllowHexSpecifier, out int idnum, out error)) return false;
            if (!TryInt(entry, 11, s.Units, NumberStyles.None, out int units, out error)) return false;
            if (!TryInt(entry, 12, s.MaxSubarea, NumberStyles.None, out int maxSubarea, out error)) return false;
            s.LocalSubarea = localSubarea;
            s.RemoteSubarea = remoteSubarea;
            s.TerminalId = (uint)idnum;
            s.Units = units;
            s.MaxSubarea = maxSubarea;
            try
            {
                s.Validate();
            }
            catch (ArgumentException ex)
            {
                error = "the 3705's NCP high-level emulation: " + ex.Message;
                return false;
            }

            settings = s;
            return true;
        }

        /// <summary>Read a number value, or its default when the entry does not give it.</summary>
        private static bool TryInt(S370DeviceEntry entry, int index, int fallback, NumberStyles style, out int value, out string error)
        {
            error = string.Empty;
            string text = entry.ValueOr(index, fallback.ToString(style == NumberStyles.AllowHexSpecifier ? "X" : "D", CultureInfo.InvariantCulture));
            if (int.TryParse(text, style, CultureInfo.InvariantCulture, out value)) return true;
            error = "the 3705 value " + (index + 1) + " must be a " + (style == NumberStyles.AllowHexSpecifier ? "hex" : "decimal") + " number, not '" + text + "'.";
            return false;
        }

        /// <summary>Read the line file; null without one.</summary>
        private bool TryLines(S370DeviceEntry entry, out CommLineFile? lines, out string error)
        {
            lines = null;
            string file = entry.ValueOr(4, S370HostFiles.NoFile);
            if (!_files.CheckInput(file, out error)) return false;
            if (S370HostFiles.IsNone(file)) return true;
            string path = _files.Resolve(file);
            try
            {
                lines = CommLineFile.Parse(File.ReadAllText(path));
                return true;
            }
            catch (FormatException ex)
            {
                error = "the 3705 line file " + path + ", " + ex.Message;
                return false;
            }
        }

        /// <summary>Read the model value.</summary>
        private static bool TryModel(S370DeviceEntry entry, out Ibm3705Model model, out string error)
        {
            string text = entry.ValueOr(1, ModelII);
            error = string.Empty;
            model = Ibm3705Model.Ibm3705IIModelsEToH;
            if (string.Equals(text, ModelII, StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(text, ModelI, StringComparison.OrdinalIgnoreCase))
            {
                model = Ibm3705Model.Ibm3705I;
                return true;
            }

            if (string.Equals(text, ModelIIJ, StringComparison.OrdinalIgnoreCase))
            {
                model = Ibm3705Model.Ibm3705IIModelsJToL;
                return true;
            }

            error = "the 3705 model must be I, II or II-J, not '" + text + "'.";
            return false;
        }

        /// <summary>Read the storage value, in bytes.</summary>
        private static uint StorageOf(S370DeviceEntry entry)
            => uint.Parse(entry.ValueOr(2, DefaultStorage), NumberStyles.None, CultureInfo.InvariantCulture) * 1024;
    }

    /// <summary>Passes the problems of a 3705 in the NCP high-level emulation mode, and those of its switched 3274, to the machine.</summary>
    public sealed class S370NcpHleService : IS370HostService, IS370ProblemSource
    {
        /// <summary>Wrap an emulated 3705.</summary>
        /// <param name="controller">The emulated 3705.</param>
        /// <param name="name">Name for messages.</param>
        public S370NcpHleService(NcpHleController controller, string name)
        {
            ArgumentNullException.ThrowIfNull(controller);
            Controller = controller;
            Name = name;
        }

        /// <inheritdoc/>
        public event S370ProblemReported? ProblemReported;

        /// <inheritdoc/>
        public string Name { get; }

        /// <summary>Gets the emulated 3705.</summary>
        public NcpHleController Controller { get; }

        /// <inheritdoc/>
        public void Start() => Controller.Network.Problem += OnProblem;

        /// <inheritdoc/>
        public void Dispose() => Controller.Network.Problem -= OnProblem;

        /// <summary>Report with this service's name.</summary>
        private void OnProblem(string message) => ProblemReported?.Invoke(Name + ": " + message);
    }

    /// <summary>Passes a 3705's problems and those of its lines to the machine, from its first run on, and opens the lines' TCP ports.</summary>
    public sealed class S370Comm3705Service : IS370HostService, IS370ProblemSource
    {
        /// <summary>Wrap a controller.</summary>
        /// <param name="controller">The controller.</param>
        /// <param name="name">Name for messages.</param>
        public S370Comm3705Service(Ibm3705Controller controller, string name)
        {
            ArgumentNullException.ThrowIfNull(controller);
            Controller = controller;
            Name = name;
        }

        /// <inheritdoc/>
        public event S370ProblemReported? ProblemReported;

        /// <inheritdoc/>
        public string Name { get; }

        /// <summary>Gets the controller.</summary>
        public Ibm3705Controller Controller { get; }

        /// <inheritdoc/>
        public void Start()
        {
            Controller.Problem += OnProblem;

            // A power-on without read-only storage was before there was anybody to tell.
            if (Controller.LastProblem.Length != 0) OnProblem(Controller.LastProblem);
            if (Controller.Scanner == null) return;
            for (int i = 0; i < Controller.Scanner.Lines.Count; i++)
            {
                ILineStation? station = Controller.Scanner.Lines[i].Station;
                if (station is Ibm3274SdlcStation cluster) cluster.Problem += OnProblem;
                if (station is not ITcpLineEnd tcp) continue;
                try
                {
                    // It listens, or it calls its far end (and calls again while that is not there).
                    tcp.Start();
                }
                catch (SocketException ex)
                {
                    OnProblem("the line at " + Controller.Scanner.AddressOf(i).ToString("X3", CultureInfo.InvariantCulture) + " cannot listen: " + ex.Message);
                }
            }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            Controller.Problem -= OnProblem;
            if (Controller.Scanner == null) return;
            for (int i = 0; i < Controller.Scanner.Lines.Count; i++)
            {
                ILineStation? station = Controller.Scanner.Lines[i].Station;
                if (station is Ibm3274SdlcStation cluster) cluster.Problem -= OnProblem;
                if (station is ITcpLineEnd tcp) tcp.Dispose();
            }
        }

        /// <summary>Report with this service's name.</summary>
        private void OnProblem(string message) => ProblemReported?.Invoke(Name + ": " + message);
    }
}
