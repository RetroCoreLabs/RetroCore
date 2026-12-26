//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;

using RetroCore.Desktop.Debugger.Services;
using RetroCore.Desktop.Debugger.ViewModels;
using RetroCore.Desktop.Debugger.Views;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The debugger's watch list draws a row for each watch. It bound to a property its view model
    /// does not have (the watches are the session's), so it drew none.
    /// </summary>
    [TestFixture]
    public class WatchToolViewTests
    {
        /// <summary>Adding two watches draws two rows with their expressions; removing one leaves one.</summary>
        [AvaloniaTest]
        public void EachWatch_HasARow()
        {
            WatchToolViewModel vm = new WatchToolViewModel(new DapSession());
            WatchToolView view = new WatchToolView { DataContext = vm };
            Window window = new Window { Width = 400, Height = 300, Content = view };
            window.Show();
            try
            {
                vm.Input = "A";
                vm.AddCommand.Execute(null);
                vm.Input = "*0x1234";
                vm.AddCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();

                ItemsControl list = view.FindControl<ItemsControl>("WatchList")!;
                Assert.That(list.ItemCount, Is.EqualTo(2));
                Assert.That(RowText(list, 0), Is.EqualTo("A"));
                Assert.That(RowText(list, 1), Is.EqualTo("*0x1234"));

                vm.RemoveCommand.Execute(list.Items[0]);
                Dispatcher.UIThread.RunJobs();
                Assert.That(list.ItemCount, Is.EqualTo(1));
                Assert.That(RowText(list, 0), Is.EqualTo("*0x1234"));
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>The expression drawn in one row.</summary>
        /// <param name="list">The list.</param>
        /// <param name="index">The row.</param>
        /// <returns>Its first text.</returns>
        private static string? RowText(ItemsControl list, int index)
        {
            return list.ContainerFromIndex(index)?.FindDescendantOfType<TextBlock>()?.Text;
        }
    }
}
