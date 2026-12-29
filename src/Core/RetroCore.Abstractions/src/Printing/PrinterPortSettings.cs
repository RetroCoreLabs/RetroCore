//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using RetroCore.Abstractions.Machines;

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// The settings of one printer port: which printer model is on it and where its output goes. The
    /// configuration window saves these, and the <c>machine.print.setup</c> command (an
    /// <c>.ini</c> line) sets them.
    /// </summary>
    /// <remarks>
    /// <para><b>The outputs</b> (the printer window always shows the text as well):</para>
    /// The outputs:
    ///  - raw file: the exact bytes the guest sent, appended job by job; default file
    ///    <c>Printouts\machine-port.prn</c> in the machine's folder.
    ///  - PDF folder: one PDF file per print job, <c>machine-port-NNNN.pdf</c>; default folder
    ///    <c>Printouts</c> in the machine's folder.
    /// <para>A path that is not a full path is taken from the machine's folder.</para>
    /// <para><b>The .ini line</b>, which <see cref="ToIniLine"/> writes and
    /// <see cref="TryParse"/> reads (keys in any order, a key left out keeps its setting):</para>
    /// <code>
    /// machine.print.setup parallel1 model=text raw=off pdf=on
    /// machine.print.setup iec4 pdf="My printouts" raw=listing.prn
    /// </code>
    /// <para>This class is plain data with public setters so the host can keep it in its saved
    /// configuration file.</para>
    /// </remarks>
    public sealed class PrinterPortSettings
    {
        // ── Constants ──

        /// <summary>
        /// The command that sets a printer port, as an <c>.ini</c> line starts.
        /// </summary>
        public const string CommandName = "machine.print.setup";

        /// <summary>
        /// The help text of the command's settings, shared by the command and the window.
        /// </summary>
        public const string SettingsHelp =
            "Settings, in any order; one left out keeps what it is:\n" +
            "  model=ID          the printer model on the port (machine.print.models lists them)\n" +
            "  raw=off|on|FILE   the exact bytes the guest sent, appended job by job\n" +
            "                    (on = Printouts\\MACHINE-PORT.prn in the machine's folder)\n" +
            "  pdf=off|on|FOLDER one PDF file per print job, MACHINE-PORT-NNNN.pdf, numbered on\n" +
            "                    from the highest number in the folder (on = Printouts in the\n" +
            "                    machine's folder)\n" +
            "A path that is not a full path is taken from the machine's folder; put a path with\n" +
            "spaces in double quotes. A print job ends on the printer model's own end (the plain\n" +
            "text printer: a form feed), when the port is closed, or after 5 seconds without a byte.";

        /// <summary>
        /// What to say when a machine has no printer port now, shared by the configuration window
        /// and the <c>machine.print.setup</c> command: how a port comes to be there.
        /// </summary>
        public const string NoPortsHelp =
            "This machine has no printer port now. A port comes when a setting puts a printer on it " +
            "(a parallel printer card under Cards, a serial port set to Serial printer) or when an IEC " +
            "printer is attached (IEC Devices, or machine.iec.attach 4 printer-mps803); after Save it " +
            "shows here.";

        // ── Properties ──

        /// <summary>
        /// Gets or sets the port's id (<see cref="PortPrinter.PortId"/>).
        /// </summary>
        public string Port { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the printer model's id; empty keeps the model the port has.
        /// </summary>
        public string Model { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets a value indicating whether the raw file output is on.
        /// </summary>
        public bool Raw { get; set; }

        /// <summary>
        /// Gets or sets the raw file; empty is the default file.
        /// </summary>
        public string RawFile { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets a value indicating whether the PDF folder output is on.
        /// </summary>
        public bool Pdf { get; set; }

        /// <summary>
        /// Gets or sets the PDF folder; empty is <c>Printouts</c> in the machine's folder.
        /// </summary>
        public string PdfFolder { get; set; } = string.Empty;

        // ── Public methods ──

        /// <summary>
        /// Gets the settings a printer has now: the ones it was last set up with, or its model with
        /// both outputs off.
        /// </summary>
        /// <param name="printer">
        /// The printer.
        /// </param>
        /// <param name="catalogue">
        /// The printer models, to name the printer's model.
        /// </param>
        /// <returns>
        /// A new copy, which the caller may change.
        /// </returns>
        public static PrinterPortSettings FromPrinter(PortPrinter printer, PrinterModelCatalogue catalogue)
        {
            PrinterPortSettings settings = printer.Settings != null ? printer.Settings.Copy() : new PrinterPortSettings();
            settings.Port = printer.PortId;
            PrinterModelInfo? model = catalogue.FindByType(printer.Model.GetType());
            if (model != null)
            {
                settings.Model = model.Identity.Id;
            }
            return settings;
        }

        /// <summary>
        /// Reads the settings part of a <c>machine.print.setup</c> line on top of a start.
        /// </summary>
        /// <param name="text">
        /// The settings, for example <c>model=text raw=off pdf="My printouts"</c>.
        /// </param>
        /// <param name="start">
        /// The settings a key left out keeps.
        /// </param>
        /// <param name="settings">
        /// The settings read, a new copy.
        /// </param>
        /// <param name="error">
        /// What could not be read, in plain words; empty on success.
        /// </param>
        /// <returns>
        /// True when every setting was read.
        /// </returns>
        public static bool TryParse(string text, PrinterPortSettings start, out PrinterPortSettings settings, out string error)
        {
            settings = start.Copy();
            error = string.Empty;
            List<string> tokens = Tokens(text ?? string.Empty);
            for (int i = 0; i < tokens.Count; i++)
            {
                string token = tokens[i];
                int eq = token.IndexOf('=');
                if (eq <= 0)
                {
                    error = "'" + token + "' is not a setting; write KEY=VALUE (model, raw or pdf).";
                    return false;
                }
                string key = token.Substring(0, eq).Trim().ToLowerInvariant();
                string value = token.Substring(eq + 1).Trim();
                switch (key)
                {
                    case "model":
                        settings.Model = value;
                        break;
                    case "raw":
                        ReadOutput(value, out bool raw, out string rawFile);
                        settings.Raw = raw;
                        settings.RawFile = rawFile;
                        break;
                    case "pdf":
                        ReadOutput(value, out bool pdf, out string pdfFolder);
                        settings.Pdf = pdf;
                        settings.PdfFolder = pdfFolder;
                        break;
                    default:
                        error = "Unknown setting '" + key + "'; the settings are model, raw and pdf.";
                        return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Finds a printer port of a machine by its id.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="port">
        /// The port's id (upper or lower case).
        /// </param>
        /// <returns>
        /// The port, or null when the machine has none with that id.
        /// </returns>
        public static PortPrinter? FindPort(IPrinterPortMachine machine, string port)
        {
            IReadOnlyList<PortPrinter> ports = machine.PrinterPorts;
            for (int i = 0; i < ports.Count; i++)
            {
                if (string.Equals(ports[i].PortId, port, StringComparison.OrdinalIgnoreCase))
                {
                    return ports[i];
                }
            }
            return null;
        }

        /// <summary>
        /// Gets the id a machine's output files are named with: its <see cref="MachineAttribute.Id"/>,
        /// or its class name when it has none.
        /// </summary>
        /// <param name="machineType">
        /// The machine's class.
        /// </param>
        /// <returns>
        /// The id.
        /// </returns>
        public static string MachineIdOf(Type machineType)
        {
            MachineAttribute? attr = machineType.GetCustomAttribute<MachineAttribute>(inherit: false);
            return attr != null && !string.IsNullOrEmpty(attr.Id) ? attr.Id : machineType.Name;
        }

        /// <summary>
        /// Gets the folder a machine's output files, and paths that are not full paths, are taken
        /// from: the machine's home folder.
        /// </summary>
        /// <param name="machineType">
        /// The machine's class.
        /// </param>
        /// <returns>
        /// The full path.
        /// </returns>
        public static string MachineFolderOf(Type machineType)
        {
            return Paths.RetroCorePaths.GetMachineHome(machineType);
        }

        /// <summary>
        /// Joins the settings a window shows with the ones saved before: every port shown gets what
        /// the window shows, and a saved port the window did not show (one the machine does not
        /// have now, such as a serial port set to a terminal for a while) keeps its saved settings
        /// for when it comes back.
        /// </summary>
        /// <param name="saved">
        /// The settings saved before, or null.
        /// </param>
        /// <param name="shown">
        /// The settings the window shows, one per port it shows.
        /// </param>
        /// <returns>
        /// A new list: the shown settings in their order, then the saved ones of ports not shown.
        /// </returns>
        public static List<PrinterPortSettings> Merge(IReadOnlyList<PrinterPortSettings>? saved, IReadOnlyList<PrinterPortSettings> shown)
        {
            List<PrinterPortSettings> list = new List<PrinterPortSettings>(shown.Count + (saved?.Count ?? 0));
            for (int i = 0; i < shown.Count; i++)
            {
                list.Add(shown[i].Copy());
            }
            if (saved == null)
            {
                return list;
            }
            for (int i = 0; i < saved.Count; i++)
            {
                if (IndexOf(shown, saved[i].Port) < 0)
                {
                    list.Add(saved[i].Copy());
                }
            }
            return list;
        }

        /// <summary>
        /// Puts the settings the ports of a running machine have now over the saved ones:
        /// <see cref="CommandName"/> changes a port at once and not the saved settings.
        /// </summary>
        /// <param name="machine">
        /// The machine; one without printer ports changes nothing.
        /// </param>
        /// <param name="saved">
        /// The saved settings, or null. Not changed.
        /// </param>
        /// <param name="changed">
        /// Gets the <c>.ini</c> line of each port that differs from the saved settings.
        /// </param>
        /// <returns>
        /// The settings the machine runs with; null when none were saved and no port was set up.
        /// </returns>
        public static List<PrinterPortSettings>? PutRunningOver(object machine, IReadOnlyList<PrinterPortSettings>? saved, out List<string> changed)
        {
            changed = new List<string>();
            List<PrinterPortSettings> running = new List<PrinterPortSettings>();
            if (machine is IPrinterPortMachine ports)
            {
                for (int i = 0; i < ports.PrinterPorts.Count; i++)
                {
                    // No settings: nobody set this port up.
                    PrinterPortSettings? now = ports.PrinterPorts[i].Settings;
                    if (now == null) continue;
                    running.Add(now);
                    int index = saved == null ? -1 : IndexOf(saved, now.Port);
                    if (index < 0 || saved![index].ToIniLine() != now.ToIniLine()) changed.Add(now.ToIniLine());
                }
            }
            return saved == null && running.Count == 0 ? null : Merge(saved, running);
        }

        /// <summary>
        /// Sets up every port a list names; ports the list does not name keep what they have. Every
        /// port gets the machine's id for its file names.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="list">
        /// The saved settings.
        /// </param>
        /// <param name="machineFolder">
        /// The machine's folder, which paths that are not full paths are taken from.
        /// </param>
        /// <param name="machineId">
        /// The machine's id, for file names.
        /// </param>
        /// <param name="catalogue">
        /// The printer models.
        /// </param>
        /// <param name="problems">
        /// Gets what could not be done, in plain words.
        /// </param>
        public static void ApplyAll(IPrinterPortMachine machine, IReadOnlyList<PrinterPortSettings> list, string machineFolder, string machineId,
            PrinterModelCatalogue catalogue, List<string> problems)
        {
            Apply(machine, list, machineFolder, machineId, catalogue, problems, onlyPortsNotSetUp: false);
        }

        /// <summary>
        /// Sets up the ports a list names that were never set up: a port that came after the saved
        /// settings were applied (an IEC printer attached, a serial port set to printer, a printer
        /// card fitted). A port already set up, by these settings or by the
        /// <c>machine.print.setup</c> command, keeps what it has; a port the machine does not have
        /// now is not a problem, its settings wait until it has.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="list">
        /// The saved settings.
        /// </param>
        /// <param name="machineFolder">
        /// The machine's folder, which paths that are not full paths are taken from.
        /// </param>
        /// <param name="machineId">
        /// The machine's id, for file names.
        /// </param>
        /// <param name="catalogue">
        /// The printer models.
        /// </param>
        /// <param name="problems">
        /// Gets what could not be done, in plain words.
        /// </param>
        public static void ApplyToNewPorts(IPrinterPortMachine machine, IReadOnlyList<PrinterPortSettings> list, string machineFolder, string machineId,
            PrinterModelCatalogue catalogue, List<string> problems)
        {
            Apply(machine, list, machineFolder, machineId, catalogue, problems, onlyPortsNotSetUp: true);
        }

        /// <summary>
        /// Sets a printer up with these settings: the model, then the outputs. The job in progress
        /// is ended first, so the old outputs get all of it.
        /// </summary>
        /// <param name="printer">
        /// The printer.
        /// </param>
        /// <param name="machineFolder">
        /// The machine's folder, which paths that are not full paths are taken from.
        /// </param>
        /// <param name="machineId">
        /// The machine's id, for file names.
        /// </param>
        /// <param name="catalogue">
        /// The printer models.
        /// </param>
        /// <param name="problem">
        /// What could not be done, in plain words; empty on success.
        /// </param>
        /// <returns>
        /// True when everything was set; on false the printer is left as it was.
        /// </returns>
        public bool ApplyTo(PortPrinter printer, string machineFolder, string machineId, PrinterModelCatalogue catalogue, out string problem)
        {
            problem = string.Empty;
            IPrinterEmulation? newModel = null;
            if (Model.Length > 0)
            {
                PrinterModelInfo? info = catalogue.Find(Model);
                if (info == null)
                {
                    problem = printer.PortId + ": there is no printer model '" + Model + "'.";
                    return false;
                }
                if ((info.Identity.Connections & printer.Connection) == 0)
                {
                    problem = printer.PortId + ": the " + info.Identity.Name + " cannot be on this port's cable.";
                    return false;
                }
                if (info.ModelType != printer.Model.GetType())
                {
                    if (printer.ModelFixed)
                    {
                        problem = printer.PortId + ": the printer model of this port is part of it and cannot be changed.";
                        return false;
                    }
                    newModel = info.Create();
                }
            }

            printer.ClearOutputs();
            if (newModel != null)
            {
                printer.SetModel(newModel);
            }
            printer.MachineName = machineId;
            if (Raw)
            {
                printer.AddOutput(new RawFilePrintOutput(ResolveRawFile(machineFolder, machineId, printer.PortId)));
            }
            if (Pdf)
            {
                printer.AddOutput(new PdfFolderPrintOutput(ResolvePdfFolder(machineFolder)));
            }
            PrinterPortSettings kept = Copy();
            kept.Port = printer.PortId;
            printer.Settings = kept;
            return true;
        }

        /// <summary>
        /// Gets the full path of the raw file.
        /// </summary>
        /// <param name="machineFolder">
        /// The machine's folder.
        /// </param>
        /// <param name="machineId">
        /// The machine's id, for the default file name.
        /// </param>
        /// <param name="portId">
        /// The port's id, for the default file name.
        /// </param>
        /// <returns>
        /// The path.
        /// </returns>
        public string ResolveRawFile(string machineFolder, string machineId, string portId)
        {
            string file = RawFile.Length > 0
                ? RawFile
                : Path.Combine(PdfFolderPrintOutput.DefaultFolderName, PdfFolderPrintOutput.FilePrefix(machineId, portId) + ".prn");
            return Path.IsPathRooted(file) ? file : Path.GetFullPath(Path.Combine(machineFolder, file));
        }

        /// <summary>
        /// Gets the full path of the PDF folder.
        /// </summary>
        /// <param name="machineFolder">
        /// The machine's folder.
        /// </param>
        /// <returns>
        /// The path.
        /// </returns>
        public string ResolvePdfFolder(string machineFolder)
        {
            string folder = PdfFolder.Length > 0 ? PdfFolder : PdfFolderPrintOutput.DefaultFolderName;
            return Path.IsPathRooted(folder) ? folder : Path.GetFullPath(Path.Combine(machineFolder, folder));
        }

        /// <summary>
        /// Writes the settings as an <c>.ini</c> line.
        /// </summary>
        /// <returns>
        /// The line, for example <c>machine.print.setup parallel1 model=text raw=off pdf=on</c>.
        /// </returns>
        public string ToIniLine()
        {
            StringBuilder sb = new StringBuilder(CommandName);
            sb.Append(' ').Append(Port);
            if (Model.Length > 0)
            {
                sb.Append(" model=").Append(Model);
            }
            sb.Append(" raw=").Append(OutputText(Raw, RawFile));
            sb.Append(" pdf=").Append(OutputText(Pdf, PdfFolder));
            return sb.ToString();
        }

        /// <summary>
        /// Makes a copy.
        /// </summary>
        /// <returns>
        /// The copy.
        /// </returns>
        public PrinterPortSettings Copy()
        {
            return new PrinterPortSettings
            {
                Port = Port,
                Model = Model,
                Raw = Raw,
                RawFile = RawFile,
                Pdf = Pdf,
                PdfFolder = PdfFolder,
            };
        }

        // ── Private methods ──

        // ApplyAll and ApplyToNewPorts: every port gets the machine's id for its file names, and
        // each port the list names is set up (only one never set up, when asked). A port the
        // machine does not have is a problem only for ApplyAll.
        private static void Apply(IPrinterPortMachine machine, IReadOnlyList<PrinterPortSettings> list, string machineFolder, string machineId,
            PrinterModelCatalogue catalogue, List<string> problems, bool onlyPortsNotSetUp)
        {
            IReadOnlyList<PortPrinter> ports = machine.PrinterPorts;
            for (int i = 0; i < ports.Count; i++)
            {
                ports[i].MachineName = machineId;
            }
            for (int i = 0; i < list.Count; i++)
            {
                PortPrinter? port = FindPort(machine, list[i].Port);
                if (port == null)
                {
                    if (!onlyPortsNotSetUp)
                    {
                        problems.Add("The machine has no printer port '" + list[i].Port + "' now; its saved settings wait until it has.");
                    }
                    continue;
                }
                if (onlyPortsNotSetUp && port.Settings != null)
                {
                    continue;
                }
                if (!list[i].ApplyTo(port, machineFolder, machineId, catalogue, out string problem))
                {
                    problems.Add(problem);
                }
            }
        }

        // The index of a port's settings in a list, or -1.
        private static int IndexOf(IReadOnlyList<PrinterPortSettings> list, string port)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].Port, port, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
            return -1;
        }

        // off, on or a path (quoted when it has a space).
        private static string OutputText(bool on, string path)
        {
            if (!on) return "off";
            if (path.Length == 0) return "on";
            return path.IndexOf(' ') >= 0 ? "\"" + path + "\"" : path;
        }

        // Reads off, on or a path.
        private static void ReadOutput(string value, out bool on, out string path)
        {
            if (string.Equals(value, "off", StringComparison.OrdinalIgnoreCase) || value.Length == 0)
            {
                on = false;
                path = string.Empty;
                return;
            }
            on = true;
            path = string.Equals(value, "on", StringComparison.OrdinalIgnoreCase) ? string.Empty : value;
        }

        // Splits the settings at spaces, keeping a double-quoted part (with its spaces) as part of
        // the token it is in and dropping the quotes.
        private static List<string> Tokens(string text)
        {
            List<string> tokens = new List<string>();
            StringBuilder current = new StringBuilder();
            bool quoted = false;
            bool any = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '"')
                {
                    quoted = !quoted;
                    any = true;
                    continue;
                }
                if (!quoted && (c == ' ' || c == '\t'))
                {
                    if (any)
                    {
                        tokens.Add(current.ToString());
                        current.Clear();
                        any = false;
                    }
                    continue;
                }
                current.Append(c);
                any = true;
            }
            if (any)
            {
                tokens.Add(current.ToString());
            }
            return tokens;
        }
    }
}
