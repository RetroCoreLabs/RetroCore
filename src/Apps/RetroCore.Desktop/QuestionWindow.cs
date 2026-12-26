//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace RetroCore.Desktop
{
    /// <summary>
    /// A small window that asks one question with a row of answer buttons ("Save them", "Throw
    /// them away", "Cancel") and says which one was pressed.
    /// </summary>
    /// <remarks>
    /// Closing the window without pressing a button counts as the last answer, which is always
    /// the one that changes nothing. Control names, for tests: the text is <c>question-text</c>,
    /// the buttons <c>question-answer-0</c>, <c>question-answer-1</c>, and so on.
    /// </remarks>
    public sealed class QuestionWindow : Window
    {
        /// <summary>Called once with the answer.</summary>
        private readonly QuestionAnsweredHandler _onAnswered;

        /// <summary>How many answers there are.</summary>
        private readonly int _answerCount;

        /// <summary>True once an answer was given.</summary>
        private bool _answered;

        /// <summary>
        /// Called with the answer given.
        /// </summary>
        /// <param name="answer">
        /// The index of the button pressed; the last index when the window was closed without one.
        /// </param>
        public delegate void QuestionAnsweredHandler(int answer);

        /// <summary>
        /// Builds the question window.
        /// </summary>
        /// <param name="title">The window title.</param>
        /// <param name="question">The question, in plain words.</param>
        /// <param name="answers">The answers, one button each; the last one must change nothing.</param>
        /// <param name="onAnswered">Called once with the answer.</param>
        public QuestionWindow(string title, string question, string[] answers, QuestionAnsweredHandler onAnswered)
        {
            if (answers == null || answers.Length == 0) throw new ArgumentException("A question needs at least one answer.", nameof(answers));
            _onAnswered = onAnswered ?? throw new ArgumentNullException(nameof(onAnswered));
            _answerCount = answers.Length;

            Title = title;
            Width = 460;
            SizeToContent = SizeToContent.Height;
            CanResize = false;
            Background = Themes.ThemeBrushes.WindowBackground;

            TextBlock text = new TextBlock
            {
                Name = "question-text",
                Text = question,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Themes.ThemeBrushes.PrimaryText,
            };

            StackPanel buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            for (int i = 0; i < answers.Length; i++)
            {
                int index = i;
                Button b = new Button { Name = "question-answer-" + i, Content = answers[i] };
                b.Click += (_, _) => Answer(index);
                buttons.Children.Add(b);
            }

            StackPanel root = new StackPanel { Margin = new Thickness(16), Spacing = 16 };
            root.Children.Add(text);
            root.Children.Add(buttons);
            Content = root;

            Closed += (_, _) => Answer(_answerCount - 1);
        }

        /// <summary>
        /// Gives the answer once and closes the window.
        /// </summary>
        /// <param name="index">The answer.</param>
        public void Answer(int index)
        {
            if (_answered)
            {
                return;
            }
            _answered = true;
            _onAnswered(index);
            Close();
        }
    }
}
