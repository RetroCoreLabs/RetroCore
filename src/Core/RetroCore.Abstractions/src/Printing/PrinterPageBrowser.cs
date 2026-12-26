//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// What a drawn printer window shows: the printed pages, which one is on screen, and the zoom.
    /// Front-end neutral, so every front end pages and zooms the same way.
    /// </summary>
    /// <remarks>
    /// <para><b>The pages</b> are the printer's finished pages, oldest first, followed by a copy
    /// of the page still being printed when there is one (<see cref="Update"/>). They are copies
    /// or finished pages, so the front end can draw them on its own thread.</para>
    /// <para><b>Following.</b> While the last page is on screen, a new page moves the view on to
    /// it, so the window follows the printout as it comes out; when the user went back to an
    /// earlier page, the view stays there.</para>
    /// <para><b>Zoom</b> is one of <see cref="ZoomSteps"/>; 1 is the real paper size (see
    /// <see cref="PrinterPageDrawing.PixelsPerPoint"/>).</para>
    /// <para>Single-threaded: the front end's UI thread calls every member.</para>
    /// </remarks>
    public sealed class PrinterPageBrowser
    {
        // ── Fields ──

        private readonly List<PrinterPage> _pages = new List<PrinterPage>();
        private int _index = -1;
        private int _zoomStep = DefaultZoomStep;
        private bool _lastIsInProgress;

        // ── Constants ──

        // The zooms the view steps through; 1 is the real paper size.
        private static readonly double[] s_zoomSteps = { 0.25, 0.33, 0.5, 0.67, 0.75, 1.0, 1.25, 1.5, 2.0, 3.0, 4.0 };

        // The zoom a new view starts at: two thirds of the real size, so a whole Letter or A4
        // sheet fits a window of ordinary size.
        private const int DefaultZoomStep = 3;

        // ── Properties ──

        /// <summary>
        /// Gets the zooms the view steps through; 1 is the real paper size.
        /// </summary>
        public static IReadOnlyList<double> ZoomSteps => s_zoomSteps;

        /// <summary>
        /// Gets the number of pages, the one in progress included.
        /// </summary>
        public int PageCount => _pages.Count;

        /// <summary>
        /// Gets the index of the page on screen, from 0; -1 when there is no page.
        /// </summary>
        public int PageIndex => _index;

        /// <summary>
        /// Gets the page on screen, or null when there is no page.
        /// </summary>
        public PrinterPage? CurrentPage => _index >= 0 && _index < _pages.Count ? _pages[_index] : null;

        /// <summary>
        /// Gets a value indicating whether the page on screen is still being printed.
        /// </summary>
        public bool CurrentIsInProgress => _lastIsInProgress && _index == _pages.Count - 1;

        /// <summary>
        /// Gets a value indicating whether there is a page after the one on screen.
        /// </summary>
        public bool CanGoNext => _index + 1 < _pages.Count;

        /// <summary>
        /// Gets a value indicating whether there is a page before the one on screen.
        /// </summary>
        public bool CanGoPrevious => _index > 0;

        /// <summary>
        /// Gets the zoom, 1 for the real paper size.
        /// </summary>
        public double Zoom => s_zoomSteps[_zoomStep];

        /// <summary>
        /// Gets a value indicating whether the view can zoom in further.
        /// </summary>
        public bool CanZoomIn => _zoomStep + 1 < s_zoomSteps.Length;

        /// <summary>
        /// Gets a value indicating whether the view can zoom out further.
        /// </summary>
        public bool CanZoomOut => _zoomStep > 0;

        /// <summary>
        /// Gets the pages, the one in progress last.
        /// </summary>
        public IReadOnlyList<PrinterPage> Pages => _pages;

        /// <summary>
        /// Gets the line that says which page is on screen, for example
        /// <c>Page 2 of 3 (still printing)</c> or <c>No pages printed</c>.
        /// </summary>
        public string PageLabel
        {
            get
            {
                if (_index < 0)
                {
                    return "No pages printed";
                }
                string label = "Page " + (_index + 1).ToString(CultureInfo.InvariantCulture) + " of "
                    + _pages.Count.ToString(CultureInfo.InvariantCulture);
                return CurrentIsInProgress ? label + " (still printing)" : label;
            }
        }

        /// <summary>
        /// Gets the zoom as a percentage for a label, for example <c>67 %</c>.
        /// </summary>
        public string ZoomLabel => Math.Round(Zoom * 100).ToString(CultureInfo.InvariantCulture) + " %";

        // ── Public methods ──

        /// <summary>
        /// Takes the printer's pages as they are now.
        /// </summary>
        /// <param name="finished">
        /// The finished pages, oldest first; the list is copied.
        /// </param>
        /// <param name="inProgress">
        /// A copy of the page still being printed, or null.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="finished"/> is null.
        /// </exception>
        public void Update(IReadOnlyList<PrinterPage> finished, PrinterPage? inProgress)
        {
            if (finished == null) throw new ArgumentNullException(nameof(finished));
            bool following = _index < 0 || _index == _pages.Count - 1;
            _pages.Clear();
            for (int i = 0; i < finished.Count; i++)
            {
                _pages.Add(finished[i]);
            }
            _lastIsInProgress = inProgress != null;
            if (inProgress != null)
            {
                _pages.Add(inProgress);
            }
            if (_pages.Count == 0)
            {
                _index = -1;
            }
            else if (following || _index >= _pages.Count)
            {
                _index = _pages.Count - 1;
            }
        }

        /// <summary>
        /// Shows the next page.
        /// </summary>
        /// <returns>
        /// True when the page on screen changed.
        /// </returns>
        public bool Next()
        {
            if (!CanGoNext) return false;
            _index++;
            return true;
        }

        /// <summary>
        /// Shows the previous page.
        /// </summary>
        /// <returns>
        /// True when the page on screen changed.
        /// </returns>
        public bool Previous()
        {
            if (!CanGoPrevious) return false;
            _index--;
            return true;
        }

        /// <summary>
        /// Shows a page by its index.
        /// </summary>
        /// <param name="index">
        /// The page index from 0; held to the pages there are.
        /// </param>
        public void GoTo(int index)
        {
            if (_pages.Count == 0)
            {
                _index = -1;
                return;
            }
            _index = Math.Clamp(index, 0, _pages.Count - 1);
        }

        /// <summary>
        /// Zooms in one step.
        /// </summary>
        /// <returns>
        /// True when the zoom changed.
        /// </returns>
        public bool ZoomIn()
        {
            if (!CanZoomIn) return false;
            _zoomStep++;
            return true;
        }

        /// <summary>
        /// Zooms out one step.
        /// </summary>
        /// <returns>
        /// True when the zoom changed.
        /// </returns>
        public bool ZoomOut()
        {
            if (!CanZoomOut) return false;
            _zoomStep--;
            return true;
        }

        /// <summary>
        /// Goes back to the real paper size.
        /// </summary>
        public void ZoomToRealSize()
        {
            _zoomStep = Array.IndexOf(s_zoomSteps, 1.0);
        }
    }
}
