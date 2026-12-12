using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using JavMetaLite.Core.Services;

namespace JavMetaLite.App;

public partial class MainWindow
{
    private string _queueQuery = string.Empty;
    private string? _queueQueryId;

    private bool MatchesQueueQuery(MovieJob job)
    {
        if (_queueQuery.Length == 0) return true;
        var metadata = job.Metadata;
        if (metadata.Id.Contains(_queueQuery, StringComparison.OrdinalIgnoreCase) ||
            metadata.Title.Contains(_queueQuery, StringComparison.OrdinalIgnoreCase) ||
            metadata.OriginalTitle.Contains(_queueQuery, StringComparison.OrdinalIgnoreCase) ||
            _queueQueryId is not null && metadata.Id.Equals(_queueQueryId, StringComparison.OrdinalIgnoreCase))
            return true;

        // A multipart row only displays its first filename. Match every part
        // without allocating a filename string for each job on every keystroke.
        var paths = job.VideoPaths;
        for (var i = 0; i < paths.Count; i++)
            if (Path.GetFileName(paths[i].AsSpan()).Contains(_queueQuery, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private void QueueQuery_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_uiInitialized) return;
        var query = QueueQuery.Text.Trim();
        if (query == _queueQuery) return;
        _queueQuery = query;
        // Support compact IDs (ABC123), without interpreting a longer filename
        // or title as an instruction to show every file containing its ID.
        _queueQueryId = query.All(char.IsAsciiLetterOrDigit) ? MovieIdParser.TryExtractFromBaseName(query) : null;
        _rangeAnchor = null;
        RefreshQueueUi();
        if (query.Length == 0 && QueueIsVisible && MovieQueueList.SelectedItem is { } current)
            MovieQueueList.ScrollIntoView(current);
    }

    private void RefreshQueueView()
    {
        // Filtering is purely visual. A hidden active review stays on screen,
        // and regains its row highlight when the user clears the filter.
        _changingQueueSelection = true;
        try
        {
            _movieQueueView.Refresh();
            MovieQueueList.SelectedItem = _movieQueueView.Contains(_activeJob) ? _activeJob : null;
        }
        finally { _changingQueueSelection = false; }
    }

    private void RefreshFilteredSelection(int selectedCount)
    {
        var visible = MovieQueueList.Items.Count;
        var total = _movieQueue.Count;
        var filtered = visible < total;
        QueueCountText.Text = filtered ? $"{visible} / {total}" : total.ToString();
        EmptyQueueResults.Visibility = total > 0 && visible == 0 ? Visibility.Visible : Visibility.Collapsed;
        FilteredSelection.Visibility = filtered ? Visibility.Visible : Visibility.Collapsed;
        if (filtered)
        {
            var hidden = selectedCount - MovieQueueList.Items.Cast<MovieJob>().Count(job => job.IsSelectedForBatch);
            HiddenCheckedText.Visibility = hidden > 0 ? Visibility.Visible : Visibility.Collapsed;
            HiddenCheckedText.Text = hidden > 0 ? LocalizationService.Get("Desk.HiddenChecked", hidden) : "";
            SelectVisibleButton.Visibility = visible > 0 ? Visibility.Visible : Visibility.Collapsed;
            SelectVisibleButton.IsEnabled = !_busy && visible > 0;
        }
        RefreshMoviePosition();
    }

    private void RefreshMoviePosition()
    {
        var count = MovieQueueList.Items.Count;
        var index = MovieQueueList.SelectedIndex;
        var filtered = count < _movieQueue.Count;
        var outside = filtered && index < 0;
        MovieNavigation.Visibility = _movieQueue.Count > 1 || filtered ? Visibility.Visible : Visibility.Collapsed;
        RevealReviewButton.Visibility = outside || (filtered && !QueueIsVisible) ? Visibility.Visible : Visibility.Collapsed;
        RevealReviewButton.SetResourceReference(ContentProperty, outside ? "Desk.OutsideFilter" : "Desk.ResetFilters");
        MoviePosition.Visibility = outside ? Visibility.Collapsed : Visibility.Visible;
        MoviePosition.Text = $"{index + 1} / {count}";
        PreviousMovieButton.IsEnabled = !_busy && index > 0;
        NextMovieButton.IsEnabled = !_busy && index + 1 < count;
    }

    private void SelectVisible_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || MovieQueueList.Items.Count == 0) return;
        var displayed = MovieQueueList.Items.Cast<MovieJob>().ToHashSet();
        SelectMatchingJobs(displayed.Contains);
    }

    private void FocusQueueQuery()
    {
        if (_movieQueue.Count == 0) return;
        if (!QueueIsVisible)
        {
            _queuePreference = true;
            RefreshQueueUi();
            QueuePanel.UpdateLayout();
        }
        QueueQuery.Focus();
        QueueQuery.SelectAll();
    }

    private void ClearQueueQuery_Click(object sender, RoutedEventArgs e)
    {
        QueueQuery.Clear();
        FocusQueueQuery();
    }

    private void ResetQueueFilters_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        QueueFilterComboBox.SelectedItem = QueueFilterAllItem;
        ClearQueueQuery_Click(sender, e);
        if (MovieQueueList.SelectedItem is { } current) MovieQueueList.ScrollIntoView(current);
    }

    private void QueueQuery_KeyDown(object sender, KeyEventArgs e)
    {
        if (_busy || Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.Key == Key.Escape)
        {
            QueueQuery.Clear();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && MovieQueueList.Items.Count > 0)
        {
            e.Handled = true;
            MovieQueueList.SelectedIndex = 0;
            MovieQueueList.ScrollIntoView(MovieQueueList.Items[0]);
            MovieQueueList.UpdateLayout();
            if (MovieQueueList.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem row) row.Focus();
        }
    }

    private void StepMovie_Click(object sender, RoutedEventArgs e) =>
        NavigateQueue(sender == PreviousMovieButton ? Key.Up : Key.Down);
}
