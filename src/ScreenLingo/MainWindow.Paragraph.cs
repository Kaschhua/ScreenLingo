using System.Windows;
using System.Windows.Controls;
using ScreenLingo.Engine;
using ScreenLingo.Views;

namespace ScreenLingo;

public partial class MainWindow
{
    private void ClearParagraph()
    {
        SentenceRows.Children.Clear();
        ParagraphTools.Visibility = Visibility.Collapsed;
        ParagraphPane.Visibility = Visibility.Collapsed;
    }

    private void ToggleParagraphReadings(object sender, RoutedEventArgs e)
    {
        bool show = ParagraphReadings.IsChecked == true;
        LessonContent.ShowReadings.IsChecked = show;
        foreach (Border row in SentenceRows.Children) ((LessonView)row.Child).SetReadings(show);
    }

    private void ShowParagraph(Translation result, bool redraw)
    {
        var pairs = result.Sentences!;
        bool study = _session.Study && !ShowingPrevious;
        ParagraphTools.Visibility = VisibleIf(study);
        bool hasReadings = false;
        bool longText = result.Source.Length > ReadingSession.LessonLimit;
        ParagraphReadings.IsChecked = LessonContent.ShowReadings.IsChecked;
        ParagraphHint.Visibility = VisibleIf(study && longText);
        for (int i = 0; i < pairs.Length; ++i)
        {
            var pair = pairs[i];
            var note = _session.Notes?.BySentence?[i];
            LessonView view;
            bool create = SentenceRows.Children.Count <= i;
            if (create)
            {
                view = new LessonView { Book = LessonContent.Book };
                view.AsSentence(i+1, pair);
                int index = i;
                view.LoadSentence.Click += async (_, _) =>
                {
                    if (ReferenceEquals(result, _session.Result)) await _session.ExplainSentenceAsync(index);
                };
                var row = new Border { Style = (Style)FindResource("ReadingCard"), Child = view };
                SentenceRows.Children.Add(row);
            }
            else view = (LessonView)((Border)SentenceRows.Children[i]).Child;
            view.SetSentenceMode(study);
            view.SetReadings(study && ParagraphReadings.IsChecked == true);
            if (create || (redraw && (ReferenceEquals(_shownNotes, _session.Notes) ||
                !ReferenceEquals(_shownNotes?.BySentence?[i], note))))
            {
                view.SetSize(_prefs.TextSize);
                view.Present(pair, note, _prefs);
            }
            if (!study) continue;
            hasReadings |= view.ShowReadings.Visibility == Visibility.Visible;
            bool pending = _session.Stage == Work.Explaining && (_session.SentenceIndex == null || _session.SentenceIndex == i);
            bool tooLong = pair.Source.Length > ReadingSession.LessonLimit;
            string? message = note != null ? null :
                pending ? "正在生成讲解…" :
                tooLong ? "这一句超过 1500 字符，请缩小选区。" :
                _session.LessonError != null ? (_session.Notes == null ? "讲解未完成，可在上方重试。" : "可只补充本句，或在上方重试全部缺失句。") :
                _session.SentenceIndex == i && _session.SentenceError != null ? _session.SentenceError :
                longText ? $"仅发送本句原文和译文，失败时最多自动重试 {ReadingSession.MaxLessonRetries} 次。" :
                "未收到匹配的讲解，可单独请求本句。";
            view.UpdateStatus(message, note == null && !tooLong && !pending && _session.Notes?.BySentence != null,
                _session.Stage != Work.Idle || _capturing);
        }
        ParagraphReadings.Visibility = VisibleIf(hasReadings);
    }
}
