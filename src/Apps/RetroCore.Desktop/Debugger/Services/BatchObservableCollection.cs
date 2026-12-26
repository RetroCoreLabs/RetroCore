//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace RetroCore.Desktop.Debugger.Services
{
    /// <summary>
    /// An observable collection whose whole contents can be swapped with ONE change notification.
    /// </summary>
    /// <remarks>
    /// <para>The debugger refreshes its lists every 150 ms from a fresh snapshot. Doing that with
    /// <c>Clear()</c> and one <c>Add</c> per row raised a change event per row, and a bound list
    /// reacts to each one. With the 67,876-frame call stack that hung the window
    /// (Dragon 32, Chuckie Egg), that was 67,877 events every refresh.</para>
    /// <para><see cref="ReplaceAll"/> rewrites the backing list directly and raises a single
    /// <see cref="NotifyCollectionChangedAction.Reset"/>, so a refresh costs one notification
    /// whatever the row count.</para>
    /// </remarks>
    /// <typeparam name="T">
    /// The row type.
    /// </typeparam>
    public sealed class BatchObservableCollection<T> : ObservableCollection<T>
    {
        /// <summary>Raised for <c>Count</c> after a batch replace.</summary>
        private static readonly PropertyChangedEventArgs CountChanged = new PropertyChangedEventArgs("Count");

        /// <summary>Raised for the indexer after a batch replace.</summary>
        private static readonly PropertyChangedEventArgs IndexerChanged = new PropertyChangedEventArgs("Item[]");

        /// <summary>The one notification a batch replace raises.</summary>
        private static readonly NotifyCollectionChangedEventArgs ResetChanged = new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset);

        /// <summary>
        /// Replace every row with <paramref name="source"/>, raising one Reset notification.
        /// </summary>
        /// <param name="source">
        /// The new rows, in order.
        /// </param>
        public void ReplaceAll(List<T> source)
        {
            CheckReentrancy();

            IList<T> items = Items;
            items.Clear();
            for (int i = 0; i < source.Count; i++)
            {
                items.Add(source[i]);
            }

            OnPropertyChanged(CountChanged);
            OnPropertyChanged(IndexerChanged);
            OnCollectionChanged(ResetChanged);
        }
    }
}
