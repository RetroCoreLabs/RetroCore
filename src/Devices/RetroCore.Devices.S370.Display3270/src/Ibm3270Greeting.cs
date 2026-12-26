//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace RetroCore.Devices.S370.Display3270
{
    /// <summary>Gives the date and time the greeting shows.</summary>
    /// <returns>The date and time, with its offset from UTC.</returns>
    public delegate DateTimeOffset Ibm3270GreetingClock();

    /// <summary>
    /// The greeting screen a TN3270 client sees when it connects to a 3270 display station, before
    /// the program in the machine writes anything (Ronny's decision, 2026-12-07).
    /// </summary>
    /// <remarks>
    /// <para>It is only what the client is shown. The device itself still starts with an empty
    /// screen and gives the program Device End as before (<see cref="Ibm3270Display"/>): the
    /// greeting never goes into the device's screen model, and the program's first write replaces it
    /// on the client. Every field of it is protected and none is modified, so a key the operator
    /// presses on it sends only the AID and the cursor, as on an empty screen.</para>
    /// <para>The layout on the default 24 by 80 screen:</para>
    /// <list type="bullet">
    ///   <item><description>rows 0 to 5: RetroCore's own block (<see cref="BlockRows"/> rows; Ronny's limit is
    ///     7): the program version and commit with its build date, the host computer, the date and
    ///     time, the server and client addresses, the machine, the device number and terminal type;
    ///     labels plain, values intensified;</description></item>
    ///   <item><description>row 6: empty;</description></item>
    ///   <item><description>below: TK5's greeting file (<see cref="File"/>, <see cref="Ibm3270GreetingFile"/>) without
    ///     its own information block (the emulator version and host lines at its top, which our block
    ///     replaces), on the rows the file puts it on: TK5's picture starts on row 7 and ends on row 23.</description></item>
    /// </list>
    /// <para>Our block is written after the file, so a file that draws on rows 0 to 5 is covered by it
    /// there.</para>
    /// <para>The machine that attaches the display fills the machine facts and the file
    /// (System/370: the <c>tn3270-greeting</c> and <c>tn3270-greeting-file</c> settings). Only the
    /// machine thread uses an instance.</para>
    /// </remarks>
    public sealed class Ibm3270Greeting
    {
        /// <summary>The rows RetroCore's own block takes at the top of the screen.</summary>
        public const int BlockRows = 6;

        /// <summary>What a value reads when it is not known.</summary>
        public const string NotKnown = "not known";

        // Which program is running: read once from the program's assembly (see ReadProgram).
        private static readonly ProgramFacts Program = ReadProgram();

        /// <summary>Gets or sets a value indicating whether the greeting is shown. Off: the client gets the empty screen, as before.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the full path of TK5's greeting file to draw below our block, or an empty string for none.</summary>
        public string File { get; set; } = string.Empty;

        /// <summary>Gets or sets the machine's name, such as <c>IBM System/370 (generic)</c>.</summary>
        public string MachineName { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the CPU model number the machine's STORE CPU ID gives, as four hex digits such
        /// as <c>0158</c>, or an empty string when not known.
        /// </summary>
        public string CpuModel { get; set; } = string.Empty;

        /// <summary>Gets or sets the CPU identification number STORE CPU ID gives, as six hex digits, or an empty string.</summary>
        public string CpuSerial { get; set; } = string.Empty;

        /// <summary>Gets or sets the number of CPUs the machine has.</summary>
        public int Processors { get; set; } = 1;

        /// <summary>Gets or sets the clock the date and time come from: the host's local time unless a test sets another.</summary>
        public Ibm3270GreetingClock Clock { get; set; } = HostNow;

        /// <summary>Gets or sets the program version, such as <c>0.1.0</c>: read from the program by default.</summary>
        public string ProgramVersion { get; set; } = Program.Version;

        /// <summary>Gets or sets the commit the program was built from (12 hex digits), or <see cref="NotKnown"/>.</summary>
        public string ProgramCommit { get; set; } = Program.Commit;

        /// <summary>
        /// Gets or sets when the program was built: the build date and time the program carries when
        /// its build recorded them, otherwise the date of the program file itself, marked "file".
        /// </summary>
        public string ProgramBuilt { get; set; } = Program.Built;

        /// <summary>Gets or sets the host computer's name.</summary>
        public string HostName { get; set; } = Environment.MachineName;

        /// <summary>
        /// Build the record a client is greeted with: RetroCore's block, and TK5's greeting file when
        /// one is set. Problems met (a file that cannot be read or is refused, variables without a
        /// value, fields outside the screen) are in the returned screen's
        /// <see cref="Ibm3270GreetingScreen.Problems"/> and <see cref="Ibm3270GreetingScreen.Unfilled"/>.
        /// </summary>
        /// <param name="deviceAddress">The device number as three hex digits, such as <c>0C0</c>, or empty when not known.</param>
        /// <param name="model">The display model (2 to 5), used when the client gave no terminal type.</param>
        /// <param name="link">The client's link; its <see cref="IDisplayStationPeer"/> facts are used when it has them.</param>
        /// <returns>The screen; <see cref="Ibm3270GreetingScreen.ToRecord"/> gives the record.</returns>
        public Ibm3270GreetingScreen Build(string deviceAddress, int model, IDisplayStationLink link)
        {
            ArgumentNullException.ThrowIfNull(deviceAddress);
            ArgumentNullException.ThrowIfNull(link);
            DateTimeOffset now = Clock();
            IDisplayStationPeer? peer = link as IDisplayStationPeer;
            string server = peer != null && peer.ServerEndPoint.Length > 0 ? peer.ServerEndPoint : NotKnown;
            string client = peer != null && peer.ClientEndPoint.Length > 0 ? peer.ClientEndPoint : NotKnown;
            string terminal = TerminalName(peer != null ? peer.TerminalType : string.Empty, model);

            Ibm3270GreetingScreen screen = new Ibm3270GreetingScreen();
            if (File.Length > 0)
            {
                DrawFile(screen, deviceAddress, now);
            }

            // Our block last, so it is on top wherever a file drew on the same rows.
            string version = ProgramVersion + (string.Equals(ProgramCommit, NotKnown, StringComparison.Ordinal) ? string.Empty : " (" + ProgramCommit + ")");
            Line(screen, 0, "RetroCore", version, "built", ProgramBuilt);
            Line(screen, 1, "Host     ", HostName, "system", HostSystem());
            Line(screen, 2, "Date     ", now.ToString("yyyy-MM-dd HH:mm:ss 'UTC'zzz", CultureInfo.InvariantCulture), null, null);
            Line(screen, 3, "Server   ", server, "client", client);
            Line(screen, 4, "Machine  ", MachineText(), null, null);
            Line(screen, 5, "Device   ", deviceAddress.Length > 0 ? deviceAddress : NotKnown, "terminal", terminal);
            return screen;
        }

        /// <summary>
        /// The value of a greeting file variable here, or false when there is none. The names are
        /// the ones the format's documentation lists:
        /// <list type="bullet">
        ///   <item><description>VERSION: RetroCore and its version and commit; BDATE: the build date and time
        ///     together (<see cref="ProgramBuilt"/>), so BTIME has no value of its own;</description></item>
        ///   <item><description>HOSTNAME, HOSTOS (Windows, Linux, macOS), HOSTOSREL (its version number),
        ///     HOSTOSVER (its full description), HOSTARCH, HOSTNUMCPUS (UP for one host processor, MP=n
        ///     for more, the form the format's built-in greeting documents);</description></item>
        ///   <item><description>LPARNAME: a System/370 has no logical partitions; the machine's name is given
        ///     instead (Ronny, 2026-12-07);</description></item>
        ///   <item><description>CCUU and DEVN (4 hex digits), CUU (3), and ccuu, cuu in small letters: the
        ///     device number;</description></item>
        ///   <item><description>CPUMODEL, CPUSERIAL: what STORE CPU ID gives (when the machine said);</description></item>
        ///   <item><description>DATE (YYYYMMDD) and TIME (HHMMSS): now.</description></item>
        /// </list>
        /// CSS and SUBCHAN (channel subsystem and subchannel number) have no value: a System/370 has
        /// neither. Environment variables, which the format also allows, are not read (no settings come
        /// from environment variables in RetroCore).
        /// </summary>
        /// <param name="name">The variable name.</param>
        /// <param name="deviceAddress">The device number, three hex digits, or empty.</param>
        /// <param name="now">Now.</param>
        /// <param name="value">The value.</param>
        /// <returns>True when the name has a value.</returns>
        public bool TryVariable(string name, string deviceAddress, DateTimeOffset now, out string value)
        {
            ArgumentNullException.ThrowIfNull(name);
            ArgumentNullException.ThrowIfNull(deviceAddress);
            value = string.Empty;
            int device = -1;
            if (deviceAddress.Length > 0)
            {
                device = int.TryParse(deviceAddress, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int parsed) ? parsed : -1;
            }

            switch (name)
            {
                case "VERSION":
                    value = "RetroCore " + ProgramVersion + (string.Equals(ProgramCommit, NotKnown, StringComparison.Ordinal) ? string.Empty : " (" + ProgramCommit + ")");
                    return true;
                case "BDATE":
                    value = ProgramBuilt;
                    return true;
                case "HOSTNAME":
                    value = HostName;
                    return true;
                case "HOSTOS":
                    value = OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsLinux() ? "Linux" : OperatingSystem.IsMacOS() ? "macOS" : RuntimeInformation.OSDescription;
                    return true;
                case "HOSTOSREL":
                    value = Environment.OSVersion.Version.ToString();
                    return true;
                case "HOSTOSVER":
                    value = RuntimeInformation.OSDescription;
                    return true;
                case "HOSTARCH":
                    value = RuntimeInformation.OSArchitecture.ToString();
                    return true;
                case "HOSTNUMCPUS":
                    value = Environment.ProcessorCount == 1 ? "UP" : "MP=" + Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture);
                    return true;
                case "LPARNAME":
                    // A System/370 has no LPAR; the machine's name stands in (Ronny, 2026-12-07).
                    value = MachineName;
                    return MachineName.Length > 0;
                case "CCUU":
                case "DEVN":
                    value = device < 0 ? string.Empty : device.ToString("X4", CultureInfo.InvariantCulture);
                    return device >= 0;
                case "ccuu":
                    value = device < 0 ? string.Empty : device.ToString("x4", CultureInfo.InvariantCulture);
                    return device >= 0;
                case "CUU":
                    value = device < 0 ? string.Empty : device.ToString("X3", CultureInfo.InvariantCulture);
                    return device >= 0;
                case "cuu":
                    value = device < 0 ? string.Empty : device.ToString("x3", CultureInfo.InvariantCulture);
                    return device >= 0;
                case "CPUMODEL":
                    value = CpuModel;
                    return CpuModel.Length > 0;
                case "CPUSERIAL":
                    value = CpuSerial;
                    return CpuSerial.Length > 0;
                case "DATE":
                    value = now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                    return true;
                case "TIME":
                    value = now.ToString("HHmmss", CultureInfo.InvariantCulture);
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// The terminal type to show: the client's terminal type without <c>IBM-</c> and without an
        /// <c>@</c> station choice, such as <c>3279-2-E</c>; the 3278 of the device's model when the
        /// client gave none.
        /// </summary>
        /// <param name="terminalType">The client's terminal type, or empty.</param>
        /// <param name="model">The device's model.</param>
        /// <returns>The text.</returns>
        public static string TerminalName(string terminalType, int model)
        {
            string text = terminalType ?? string.Empty;
            int at = text.IndexOf('@', StringComparison.Ordinal);
            if (at >= 0) text = text.Substring(0, at);
            if (text.StartsWith("IBM-", StringComparison.OrdinalIgnoreCase)) text = text.Substring(4);
            return text.Length > 0 ? text : "3278-" + model.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The host's local date and time.</summary>
        /// <returns>Now.</returns>
        private static DateTimeOffset HostNow() => DateTimeOffset.Now;

        /// <summary>The host's operating system and processor kind in one text.</summary>
        /// <returns>Such as <c>Microsoft Windows 10.0.26300, X64</c>.</returns>
        private static string HostSystem() => RuntimeInformation.OSDescription.Trim() + ", " + RuntimeInformation.OSArchitecture.ToString();

        /// <summary>
        /// Write one row of our block: a label in a protected field, its value in a protected
        /// intensified field, optionally a second label and value after it. Each field takes one
        /// position for its attribute; what does not fit on the row is cut.
        /// </summary>
        /// <param name="screen">The screen.</param>
        /// <param name="row">The row.</param>
        /// <param name="label">The first label.</param>
        /// <param name="value">The first value.</param>
        /// <param name="label2">The second label, or null.</param>
        /// <param name="value2">The second value, or null.</param>
        private static void Line(Ibm3270GreetingScreen screen, int row, string label, string value, string? label2, string? value2)
        {
            int column = 0;
            Field(screen, row, ref column, Ibm3270GreetingScreen.Protected, label + ":");
            Field(screen, row, ref column, Ibm3270GreetingScreen.ProtectedBright, value);
            if (label2 != null && value2 != null)
            {
                Field(screen, row, ref column, Ibm3270GreetingScreen.Protected, " " + label2 + ":");
                Field(screen, row, ref column, Ibm3270GreetingScreen.ProtectedBright, value2);
            }

            // The rest of the row: a field of its own, so the last value's field ends on this row
            // (otherwise it would run on over the next rows until the next attribute).
            if (column < Ibm3270GreetingScreen.Columns)
            {
                screen.AddField(row, column, Ibm3270GreetingScreen.Protected, string.Empty);
            }
        }

        /// <summary>One field of our block at the column, cut at the row's end; the column moves past it.</summary>
        /// <param name="screen">The screen.</param>
        /// <param name="row">The row.</param>
        /// <param name="column">The column; moved past the field.</param>
        /// <param name="attribute">The attribute.</param>
        /// <param name="text">The text.</param>
        private static void Field(Ibm3270GreetingScreen screen, int row, ref int column, byte attribute, string text)
        {
            if (column >= Ibm3270GreetingScreen.Columns - 1)
            {
                column = Ibm3270GreetingScreen.Columns;
                return;
            }

            int room = Ibm3270GreetingScreen.Columns - column - 1;
            string shown = text.Length > room ? text.Substring(0, room) : text;
            screen.AddField(row, column, attribute, shown);
            column += 1 + shown.Length;
        }

        /// <summary>
        /// Read the program's version, commit and build date. The program is the entry assembly when
        /// it is RetroCore's (company RetroCore Labs: retrocore-cli, the RetroCore window app);
        /// otherwise (a test runner) this package's own assembly. The version and commit are the
        /// informational version the build gives (<c>0.1.0+commit</c>); the build date and time are the
        /// <c>BuildDate</c> and <c>BuildTime</c> metadata a build records (the RetroCore window app
        /// does), otherwise the program file's own date, marked "file".
        /// </summary>
        /// <returns>The facts; any that cannot be read is <see cref="NotKnown"/>.</returns>
        private static ProgramFacts ReadProgram()
        {
            Assembly program = typeof(Ibm3270Greeting).Assembly;
            Assembly? entry = Assembly.GetEntryAssembly();
            if (entry != null)
            {
                AssemblyCompanyAttribute? company = entry.GetCustomAttribute<AssemblyCompanyAttribute>();
                if (company != null && string.Equals(company.Company, "RetroCore Labs", StringComparison.Ordinal))
                {
                    program = entry;
                }
            }

            string version = NotKnown;
            string commit = NotKnown;
            AssemblyInformationalVersionAttribute? informational = program.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
            if (informational != null && informational.InformationalVersion.Length > 0)
            {
                string text = informational.InformationalVersion;
                int plus = text.IndexOf('+', StringComparison.Ordinal);
                version = plus > 0 ? text.Substring(0, plus) : text;
                if (plus > 0 && plus + 1 < text.Length)
                {
                    string hash = text.Substring(plus + 1);
                    commit = hash.Length > 12 ? hash.Substring(0, 12) : hash;
                }
            }

            string date = string.Empty;
            string time = string.Empty;
            object[] metadata = program.GetCustomAttributes(typeof(AssemblyMetadataAttribute), false);
            for (int i = 0; i < metadata.Length; i++)
            {
                if (metadata[i] is AssemblyMetadataAttribute m && m.Value != null)
                {
                    if (string.Equals(m.Key, "BuildDate", StringComparison.Ordinal)) date = m.Value;
                    else if (string.Equals(m.Key, "BuildTime", StringComparison.Ordinal)) time = m.Value;
                }
            }

            string built;
            if (date.Length > 0)
            {
                built = time.Length > 0 ? date + " " + time : date;
            }
            else if (program.Location.Length > 0 && System.IO.File.Exists(program.Location))
            {
                built = System.IO.File.GetLastWriteTime(program.Location).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " (file)";
            }
            else
            {
                built = NotKnown;
            }

            return new ProgramFacts(version, commit, built);
        }

        /// <summary>The machine row: name, CPU model and number, processors.</summary>
        /// <returns>The text.</returns>
        private string MachineText()
        {
            string text = MachineName.Length > 0 ? MachineName : NotKnown;
            if (CpuModel.Length > 0) text += ", model " + CpuModel;
            if (CpuSerial.Length > 0) text += ", CPU id " + CpuSerial;
            text += ", " + Processors.ToString(CultureInfo.InvariantCulture) + (Processors == 1 ? " processor" : " processors");
            return text;
        }

        /// <summary>Draw TK5's greeting file below our block, its own information block left out.</summary>
        /// <param name="screen">The screen.</param>
        /// <param name="deviceAddress">The device number.</param>
        /// <param name="now">Now.</param>
        private void DrawFile(Ibm3270GreetingScreen screen, string deviceAddress, DateTimeOffset now)
        {
            string[] lines;
            try
            {
                lines = Ibm3270GreetingFile.ReadLines(File);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            {
                screen.AddProblem("The greeting file " + File + " cannot be read (" + ex.Message + "); only RetroCore's block is shown.");
                return;
            }

            Ibm3270GreetingFile.Draw(lines, (string name, out string value) => TryVariable(name, deviceAddress, now, out value), screen, true);
        }

        /// <summary>The program's version, commit and build date.</summary>
        private sealed class ProgramFacts
        {
            /// <summary>Make the facts.</summary>
            /// <param name="version">The version.</param>
            /// <param name="commit">The commit.</param>
            /// <param name="built">The build date.</param>
            public ProgramFacts(string version, string commit, string built)
            {
                Version = version;
                Commit = commit;
                Built = built;
            }

            /// <summary>Gets the version.</summary>
            public string Version { get; }

            /// <summary>Gets the commit.</summary>
            public string Commit { get; }

            /// <summary>Gets the build date.</summary>
            public string Built { get; }
        }
    }
}
