//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// Reads a clock in milliseconds, for the idle time that ends a print job.
    /// </summary>
    /// <returns>
    /// The time in milliseconds; only differences between two readings are used.
    /// </returns>
    public delegate long PrinterClock();

    /// <summary>
    /// Raised when an output of a printer could not write.
    /// </summary>
    /// <param name="printer">
    /// The printer.
    /// </param>
    /// <param name="problem">
    /// What went wrong, in plain words.
    /// </param>
    public delegate void PrinterOutputFailedHandler(PortPrinter printer, string problem);

    /// <summary>
    /// Raised when what is on a printer's paper changed: a page finished, new items on the page in
    /// progress, or the pages cleared.
    /// </summary>
    /// <param name="printer">
    /// The printer.
    /// </param>
    public delegate void PrinterPagesChangedHandler(PortPrinter printer);

    /// <summary>
    /// The printer at the end of a printer port: the printer model that turns bytes into pages, the
    /// outputs the pages and bytes go to, and the print jobs between them.
    /// </summary>
    /// <remarks>
    /// <para><b>The three layers.</b> The port (a parallel port, a serial line, the Commodore IEC
    /// bus) feeds bytes into <see cref="IPrinterByteReceiver"/>; the printer model
    /// (<see cref="IPrinterEmulation"/>) turns them into pages; the outputs
    /// (<see cref="IPrintOutput"/>, any number) keep the bytes and pages. This class joins the three
    /// and keeps the text view (<see cref="IPrinterDevice"/>) the printer window and the
    /// <c>machine.print.*</c> commands read.</para>
    /// <para><b>Print jobs.</b> A job starts with the first byte after the last job ended, and ends
    /// on the first of:</para>
    /// The ends:
    ///  - the printer model says so (<see cref="IPrinterEmulation.JobDone"/>; the plain text
    ///    printer on a form feed);
    ///  - the port is closed (<see cref="PortClosed"/>);
    ///  - no byte arrived for <see cref="IdleMilliseconds"/>, checked by <see cref="CheckIdle"/>
    ///    on the machine's thread and before the next byte is taken.
    /// <para><b>The idle time is ours</b>: <see cref="DefaultIdleMilliseconds"/>, 5 seconds, is our
    /// choice, not a value from a printer or computer manual. It is measured on the host's clock,
    /// because the ports have no shared machine clock; a guest that pauses longer than that inside
    /// one job gets two files.</para>
    /// <para><b>Ready.</b> The outputs never hold the port up, so <see cref="IsReady"/> is true
    /// unless the model is off line by a command it received (a model with
    /// <see cref="IPrinterOnLine"/>, such as the ImageWriter II after CTRL-S); the port's own
    /// handshake times each byte.</para>
    /// <para>Single-threaded: the machine's thread calls every member.</para>
    /// </remarks>
    public sealed class PortPrinter : IPrinterByteReceiver, IPrinterDevice
    {
        // ── Fields ──

        private readonly List<IPrintOutput> _outputs = new List<IPrintOutput>();
        private readonly List<string> _outputProblems = new List<string>();
        private readonly PrinterClock _clock;

        // The pages printed since the last Clear, oldest first, for the drawn printer window. The
        // window reads them on the UI thread while the machine's thread adds to them, so every
        // touch takes _pagesGate.
        private readonly List<PrinterPage> _pages = new List<PrinterPage>();
        private readonly object _pagesGate = new object();

        private IPrinterEmulation _model;
        private PrintJob? _job;
        private int _jobCount;
        private long _lastByteTime;

        // The page in progress and its revision when PagesChanged was last raised for it, so a
        // byte that put nothing on the paper raises nothing.
        private PrinterPage? _seenPage;
        private int _seenRevision;

        // ── Constants ──

        /// <summary>
        /// The idle time that ends a print job when nothing else is set, in milliseconds: 5 seconds,
        /// our own choice (see the class remarks).
        /// </summary>
        public const int DefaultIdleMilliseconds = 5000;

        // ── Events ──

        /// <inheritdoc/>
        public event PrinterLineHandler? LinePrinted;

        /// <summary>
        /// Raised when the printer model finishes a page, after the outputs got it.
        /// </summary>
        public event PrinterPageDoneHandler? PageDone;

        /// <summary>
        /// Raised when a print job ends, after the outputs got it.
        /// </summary>
        public event PrinterJobDoneHandler? JobDone;

        /// <summary>
        /// Raised when an output could not write.
        /// </summary>
        public event PrinterOutputFailedHandler? OutputFailed;

        /// <summary>
        /// Raised on the machine's thread when what is on the paper changed: a page was finished,
        /// something new was placed on the page in progress, or the pages were cleared. A drawn
        /// window uses it to update while the guest prints.
        /// </summary>
        public event PrinterPagesChangedHandler? PagesChanged;

        // ── Constructors ──

        /// <summary>
        /// Builds a printer on a port, timing idle jobs on the host's clock.
        /// </summary>
        /// <param name="portId">
        /// The port's short id: lower case, no spaces, unique on the machine (for example
        /// <c>parallel1</c> or <c>iec4</c>). Settings, the <c>.ini</c> command and file names use it.
        /// </param>
        /// <param name="name">
        /// The printer's name, as the printer window and file names show it (for example
        /// <c>Parallel printer 1</c>).
        /// </param>
        /// <param name="connection">
        /// The cable the port has, which decides the models it can take.
        /// </param>
        /// <param name="model">
        /// The printer model.
        /// </param>
        public PortPrinter(string portId, string name, PrinterConnection connection, IPrinterEmulation model)
            : this(portId, name, connection, model, HostMilliseconds)
        {
        }

        /// <summary>
        /// Builds a printer on a port with a clock of the caller's, for tests.
        /// </summary>
        /// <param name="portId">
        /// The port's short id.
        /// </param>
        /// <param name="name">
        /// The printer's name.
        /// </param>
        /// <param name="connection">
        /// The cable the port has.
        /// </param>
        /// <param name="model">
        /// The printer model.
        /// </param>
        /// <param name="clock">
        /// The clock idle time is measured on.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="model"/> or <paramref name="clock"/> is null.
        /// </exception>
        public PortPrinter(string portId, string name, PrinterConnection connection, IPrinterEmulation model, PrinterClock clock)
        {
            PortId = string.IsNullOrEmpty(portId) ? "printer" : portId;
            Name = name ?? string.Empty;
            Connection = connection;
            _model = model ?? throw new ArgumentNullException(nameof(model));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            Hook(_model);
        }

        // ── Properties ──

        /// <summary>
        /// Gets the port's short id (for example <c>parallel1</c>), used by settings, the
        /// <c>.ini</c> command and output file names.
        /// </summary>
        public string PortId { get; }

        /// <inheritdoc/>
        public string Name { get; }

        /// <summary>
        /// Gets the cable the port has.
        /// </summary>
        public PrinterConnection Connection { get; }

        /// <summary>
        /// Gets the printer model.
        /// </summary>
        public IPrinterEmulation Model => _model;

        /// <summary>
        /// Gets or sets a value indicating whether the model is part of the port and cannot be
        /// changed (a Commodore IEC printer is the printer itself, not a port with a cable).
        /// </summary>
        public bool ModelFixed { get; set; }

        /// <summary>
        /// Gets or sets the machine's id, used in output file names (for example <c>pcat486</c>).
        /// </summary>
        public string MachineName { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the time without a byte that ends a print job, in milliseconds; 0 or less
        /// never ends a job for idleness.
        /// </summary>
        public int IdleMilliseconds { get; set; } = DefaultIdleMilliseconds;

        /// <summary>
        /// Gets or sets the settings this printer was last set up with, or null when it was never
        /// set up (<see cref="PrinterPortSettings.ApplyTo"/> sets it).
        /// </summary>
        public PrinterPortSettings? Settings { get; set; }

        /// <summary>
        /// Gets the outputs, in the order they were added.
        /// </summary>
        public IReadOnlyList<IPrintOutput> Outputs => _outputs;

        /// <summary>
        /// Gets the print job in progress, or null between jobs.
        /// </summary>
        public PrintJob? CurrentJob => _job;

        /// <summary>
        /// Gets the number of print jobs started since the printer was built.
        /// </summary>
        public int JobCount => _jobCount;

        /// <summary>
        /// Gets what the outputs could not write, oldest first.
        /// </summary>
        public IReadOnlyList<string> OutputProblems => _outputProblems;

        /// <inheritdoc/>
        /// <remarks>
        /// False only while a model with <see cref="IPrinterOnLine"/> is off line.
        /// </remarks>
        public bool IsReady => !(_model is IPrinterOnLine onLine) || onLine.OnLine;

        /// <inheritdoc/>
        public IReadOnlyList<string> Lines => _model.Lines;

        /// <summary>
        /// Gets the number of pages finished since the last <see cref="Clear"/>.
        /// </summary>
        public int PageCount
        {
            get
            {
                lock (_pagesGate)
                {
                    return _pages.Count;
                }
            }
        }

        // ── Public methods ──

        /// <summary>
        /// Builds a printer on a port with the plain text printer model on it, which every port
        /// starts with until the machine's printer settings choose another. Every machine's port
        /// builds its printer through this, so they all start the same way.
        /// </summary>
        /// <param name="portId">
        /// The port's short id (see the constructor).
        /// </param>
        /// <param name="name">
        /// The printer's name, which the plain text printer is named after too.
        /// </param>
        /// <param name="connection">
        /// The cable the port has.
        /// </param>
        /// <returns>
        /// The printer.
        /// </returns>
        public static PortPrinter WithTextPrinter(string portId, string name, PrinterConnection connection)
        {
            return new PortPrinter(portId, name, connection, new TextPrinterCapture(name));
        }

        /// <inheritdoc/>
        public void Receive(byte value)
        {
            long now = _clock();
            if (_job != null && IdleOver(now))
            {
                EndJob(PrintJobEnd.IdleTime);
            }
            if (_job == null)
            {
                StartJob();
            }
            _lastByteTime = now;
            PrintJob job = _job!;
            job.ByteCount++;
            for (int i = 0; i < _outputs.Count; i++)
            {
                IPrintOutput output = _outputs[i];
                Guarded(output, OutputStep.Byte, value, null, job);
            }
            _model.Receive(value);
            RaiseIfPageInProgressChanged();
        }

        /// <inheritdoc/>
        public void PortClosed()
        {
            EndJob(PrintJobEnd.PortClosed);
        }

        /// <summary>
        /// Ends the job in progress when no byte arrived for <see cref="IdleMilliseconds"/>. The
        /// machine's thread calls it now and then (hosts call it with the console drain).
        /// </summary>
        /// <returns>
        /// True when a job was ended.
        /// </returns>
        public bool CheckIdle()
        {
            if (_job == null || !IdleOver(_clock()))
            {
                return false;
            }
            EndJob(PrintJobEnd.IdleTime);
            return true;
        }

        /// <summary>
        /// Ends the job in progress now, for example before the settings change or the machine
        /// stops.
        /// </summary>
        public void Flush()
        {
            EndJob(PrintJobEnd.Flushed);
        }

        /// <summary>
        /// Adds an output.
        /// </summary>
        /// <param name="output">
        /// The output; it gets the bytes and pages from the next print job on.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="output"/> is null.
        /// </exception>
        public void AddOutput(IPrintOutput output)
        {
            if (output == null) throw new ArgumentNullException(nameof(output));
            _outputs.Add(output);
        }

        /// <summary>
        /// Takes every output away, ending the job in progress first so they get all of it.
        /// </summary>
        public void ClearOutputs()
        {
            Flush();
            _outputs.Clear();
        }

        /// <summary>
        /// Puts another printer model on the port, ending the job in progress first.
        /// </summary>
        /// <param name="model">
        /// The new model.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="model"/> is null.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when <see cref="ModelFixed"/> is set.
        /// </exception>
        public void SetModel(IPrinterEmulation model)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            if (ReferenceEquals(model, _model)) return;
            if (ModelFixed) throw new InvalidOperationException("The model of '" + Name + "' is part of it and cannot be changed.");
            Flush();
            Unhook(_model);
            _model = model;
            Hook(_model);
        }

        /// <inheritdoc/>
        public string GetText() => _model.GetText();

        /// <inheritdoc/>
        public byte[] ToPdf() => _model.ToPdf();

        /// <summary>
        /// Copies the pages finished since the last <see cref="Clear"/> into a list, oldest first.
        /// Safe to call from another thread than the machine's.
        /// </summary>
        /// <param name="into">
        /// The list the pages are added to; it is emptied first.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="into"/> is null.
        /// </exception>
        public void CopyPages(List<PrinterPage> into)
        {
            if (into == null) throw new ArgumentNullException(nameof(into));
            into.Clear();
            lock (_pagesGate)
            {
                into.AddRange(_pages);
            }
        }

        /// <summary>
        /// Copies the page the model is printing now, as far as it got. Safe to call from another
        /// thread than the machine's (see <see cref="PrinterPage.Snapshot"/>).
        /// </summary>
        /// <returns>
        /// The copy, or null when no page is started or nothing is on it yet.
        /// </returns>
        public PrinterPage? SnapshotPageInProgress()
        {
            // One read of the reference: the model may start another page at any moment.
            PrinterPage? page = _model.PageInProgress;
            if (page == null)
            {
                return null;
            }
            PrinterPage copy = page.Snapshot();
            return copy.IsEmpty ? null : copy;
        }

        /// <summary>
        /// Clears the text view and the pages kept for the drawn window.
        /// </summary>
        public void Clear()
        {
            _model.Clear();
            lock (_pagesGate)
            {
                _pages.Clear();
            }
            _seenPage = null;
            _seenRevision = 0;
            PagesChanged?.Invoke(this);
        }

        // ── Private methods ──

        // The host's clock in milliseconds.
        private static long HostMilliseconds() => Environment.TickCount64;

        // True when the job has had no byte for the idle time.
        private bool IdleOver(long now)
        {
            return IdleMilliseconds > 0 && now - _lastByteTime >= IdleMilliseconds;
        }

        // A byte arrived between jobs: a new job starts.
        private void StartJob()
        {
            _jobCount++;
            PrintJob job = new PrintJob(MachineName, PortId, _jobCount);
            _job = job;
            for (int i = 0; i < _outputs.Count; i++)
            {
                Guarded(_outputs[i], OutputStep.Start, 0, null, job);
            }
        }

        // Ends the job from outside: the model prints what it still holds and raises JobDone,
        // which closes the job (OnModelJobDone). A model that ended the job itself has already
        // closed it, so there is nothing to end.
        private void EndJob(PrintJobEnd reason)
        {
            if (_job == null)
            {
                return;
            }
            _job.EndedBy = reason;
            _model.EndJob();
            if (_job != null)
            {
                // The model did not raise JobDone: close the job here so it never stays open.
                CloseJob();
            }
        }

        // Every output gets the end of the job; then the job is gone.
        private void CloseJob()
        {
            PrintJob job = _job!;
            if (job.EndedBy == PrintJobEnd.NotEnded)
            {
                job.EndedBy = PrintJobEnd.PrinterModel;
            }
            _job = null;
            for (int i = 0; i < _outputs.Count; i++)
            {
                Guarded(_outputs[i], OutputStep.End, 0, null, job);
            }
            JobDone?.Invoke();
        }

        // The model finished a page.
        private void OnModelPageDone(PrinterPage page)
        {
            PrintJob? job = _job;
            if (job != null)
            {
                job.PageCount++;
                for (int i = 0; i < _outputs.Count; i++)
                {
                    Guarded(_outputs[i], OutputStep.Page, 0, page, job);
                }
            }
            lock (_pagesGate)
            {
                _pages.Add(page);
            }
            _seenPage = null;
            _seenRevision = 0;
            PageDone?.Invoke(page);
            PagesChanged?.Invoke(this);
        }

        // After a byte: when the model placed something new on the page in progress, a drawn
        // window is told. Only a reference and a number are compared, so a byte costs little.
        private void RaiseIfPageInProgressChanged()
        {
            PrinterPage? page = _model.PageInProgress;
            if (page == null)
            {
                return;
            }
            int revision = page.Revision;
            if (ReferenceEquals(page, _seenPage) && revision == _seenRevision)
            {
                return;
            }
            _seenPage = page;
            _seenRevision = revision;
            PagesChanged?.Invoke(this);
        }

        // The model says the job is over (or confirms an EndJob).
        private void OnModelJobDone()
        {
            if (_job != null)
            {
                CloseJob();
            }
        }

        // The model finished a text line: pass it to the printer window.
        private void OnModelLinePrinted(string line)
        {
            LinePrinted?.Invoke(line);
        }

        private void Hook(IPrinterEmulation model)
        {
            model.PageDone += OnModelPageDone;
            model.JobDone += OnModelJobDone;
            model.LinePrinted += OnModelLinePrinted;
        }

        private void Unhook(IPrinterEmulation model)
        {
            model.PageDone -= OnModelPageDone;
            model.JobDone -= OnModelJobDone;
            model.LinePrinted -= OnModelLinePrinted;
        }

        // Calls one output. An output that cannot write (a full disk, a folder it may not write)
        // must not stop the machine: the problem is kept in OutputProblems and raised through
        // OutputFailed, and the printer goes on. This is a host file problem, not machine
        // behaviour, so nothing about the emulated printer is hidden by it.
        private void Guarded(IPrintOutput output, OutputStep step, byte value, PrinterPage? page, PrintJob job)
        {
            try
            {
                switch (step)
                {
                    case OutputStep.Start:
                        output.JobStarted(job);
                        break;
                    case OutputStep.Byte:
                        output.ByteReceived(value);
                        break;
                    case OutputStep.Page:
                        output.PageDone(page!);
                        break;
                    case OutputStep.End:
                        output.JobDone(job);
                        break;
                }
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
            {
                string problem = Name + ": " + output.Description + ": " + ex.Message;
                _outputProblems.Add(problem);
                OutputFailed?.Invoke(this, problem);
            }
        }

        // ── Nested types ──

        // Which output call Guarded makes.
        private enum OutputStep
        {
            Start,
            Byte,
            Page,
            End,
        }
    }
}
