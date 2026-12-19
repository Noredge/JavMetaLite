using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using JavMetaLite.Core.Models;
using JavMetaLite.Core.Services;

namespace JavMetaLite.App;

public sealed record BatchSavePreviewItem(
    MovieJob Job,
    SavePlan Plan,
    long ReviewRevision);

public sealed record BatchSavePreviewIssue(
    MovieJob Job,
    string Message);

public partial class BatchSavePreviewWindow : Window
{
    private readonly bool _hasBlockingConflicts;
    private readonly bool _requiresOverwriteConfirmation;
    private readonly BatchPlanGroup[] _groups;
    private int _expandedCount;

    public BatchSavePreviewWindow(
        IReadOnlyList<BatchSavePreviewItem> items,
        IReadOnlyList<BatchSavePreviewIssue>? issues = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        issues ??= [];
        if (items.Count == 0 && issues.Count == 0)
        {
            throw new ArgumentException("批量保存预览至少需要一个项目或问题。", nameof(items));
        }

        InitializeComponent();
        WindowVisualTheme.Attach(this);
        Items = items;
        Issues = issues;
        SavePreviewWindow.ShowTransferSummary(TransferSummary, items.Select(item => item.Plan));
        _groups = items.Select(item => new BatchPlanGroup(item)).ToArray();
        foreach (var group in _groups) group.PropertyChanged += ExpansionChanged;
        PlansList.ItemsSource = _groups;
        ToggleAllButton.Visibility = items.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        IssuesList.ItemsSource = issues.Select(CreateIssueRow).ToArray();
        IssuesPanel.Visibility = issues.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (items.Count == 0)
        {
            PlansList.Visibility = Visibility.Collapsed;
            Grid.SetRow(IssuesPanel, 3);
            IssuesScrollViewer.MaxHeight = double.PositiveInfinity;
        }
        _hasBlockingConflicts = items.Any(item => item.Plan.HasBlockingConflicts);
        _requiresOverwriteConfirmation = items.Any(item =>
            item.Plan.OverwriteConflicts.Count > 0 && !item.Plan.SaveOptions.OverwriteExisting);
        ConfigureWarnings();
        SummaryText.Text = LocalizationService.Get(
            "BatchPreview.Summary",
            items.Count,
            issues.Count,
            items.Sum(item => item.Plan.Changes.Count));
    }

    internal IReadOnlyList<BatchSavePreviewItem> Items { get; }

    internal IReadOnlyList<BatchSavePreviewIssue> Issues { get; }

    public bool AllowOverwrite { get; private set; }

    private void ConfigureWarnings()
    {
        if (_hasBlockingConflicts)
        {
            WarningPanel.Visibility = Visibility.Visible;
            WindowVisualTheme.ApplyNotice(WarningPanel, WarningText, error: true);
            WarningText.Text = LocalizationService.Get("BatchPreview.Blocked");
            OverwriteConfirmCheckBox.Visibility = Visibility.Collapsed;
            ConfirmButton.IsEnabled = false;
            return;
        }

        if (_requiresOverwriteConfirmation)
        {
            WarningPanel.Visibility = Visibility.Visible;
            WarningText.Text = LocalizationService.Get("BatchPreview.OverwriteWarning");
            ConfirmButton.IsEnabled = false;
            return;
        }

        WarningPanel.Visibility = Visibility.Collapsed;
        ConfirmButton.IsEnabled = Items.Count > 0;
    }

    private void OverwriteConfirm_Changed(object sender, RoutedEventArgs e)
    {
        AllowOverwrite = OverwriteConfirmCheckBox.IsChecked == true;
        ConfirmButton.IsEnabled = Items.Count > 0 &&
                                  !_hasBlockingConflicts &&
                                  (!_requiresOverwriteConfirmation || AllowOverwrite);
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (ConfirmButton.IsEnabled)
        {
            DialogResult = true;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void ExpansionChanged(object? sender, PropertyChangedEventArgs e)
    {
        _expandedCount += ((BatchPlanGroup)sender!).IsExpanded ? 1 : -1;
        if (_expandedCount is 0 or 1)
            ToggleAllButton.SetResourceReference(ContentProperty,
                _expandedCount == 0 ? "BatchPreview.ExpandAll" : "BatchPreview.CollapseAll");
    }

    private void ToggleAll_Click(object sender, RoutedEventArgs e)
    {
        var expand = _expandedCount == 0;
        foreach (var group in _groups) group.IsExpanded = expand;
    }

    private static BatchIssueRow CreateIssueRow(BatchSavePreviewIssue issue) => new(
        $"{issue.Job.Metadata.Id} · {issue.Job.FileName}",
        issue.Message);

    // Expansion belongs to the movie, not the recycled ListBoxItem.
    private sealed class BatchPlanGroup(BatchSavePreviewItem item) : INotifyPropertyChanged
    {
        public string Title { get; } = string.IsNullOrWhiteSpace(item.Job.Metadata.Id) ? item.Job.FileName :
            item.Job.IsMultipart ? $"{item.Job.Metadata.Id} (+{item.Job.VideoPartCount - 1})" : item.Job.Metadata.Id;
        public string SourcePath => item.Plan.SourceVideoPath;
        public string TargetPath => item.Plan.TargetVideoPath;
        public string Count { get; } = LocalizationService.Get("BatchPreview.ActionCount", item.Plan.Changes.Count);
        public IReadOnlyList<PlanBadge> Badges { get; } = GetBadges(item.Plan).ToArray();
        public string Summary => string.Join(" · ", new[] { Title, item.Job.FileName, Count }.Concat(Badges.Select(b => b.Action)));
        public IReadOnlyList<SaveChangeRow> Changes
        {
            get => field ??= item.Plan.Changes.Select(c => SaveChangeRow.Create(c)).ToArray();
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        public bool IsExpanded
        {
            get;
            set
            {
                if (field == value) return;
                field = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
            }
        }

        private static IEnumerable<PlanBadge> GetBadges(SavePlan plan)
        {
            if (plan.HasBlockingConflicts || plan.Changes.Any(c => c.IsBlocking))
                yield return new(LocalizationService.Get("Preview.Action.Conflict"), SaveChangeTone.Error);
            if (plan.Changes.Any(c => c.Kind == PlannedChangeKind.RemoveFile))
                yield return new(LocalizationService.Get("Preview.Action.Remove"), SaveChangeTone.Error);
            if (plan.OverwriteConflicts.Count > 0 || plan.Changes.Any(c =>
                c.RequiresOverwrite || c.Kind is PlannedChangeKind.OverwriteFile or PlannedChangeKind.ReplaceImage))
                yield return new(LocalizationService.Get("Preview.Action.Overwrite"), SaveChangeTone.Warning);
            if (plan.RequiresVerifiedVideoCopy)
                yield return plan.OrganizationOptions.CrossVolumeVerification == CrossVolumeVerificationMode.FullSha256
                    ? new("SHA-256", SaveChangeTone.Normal)
                    : new(LocalizationService.Get("Preview.Action.CopyFast"), SaveChangeTone.Warning);
        }
    }

    private sealed record PlanBadge(string Action, SaveChangeTone Tone);

    private sealed record BatchIssueRow(string Header, string Message);
}
