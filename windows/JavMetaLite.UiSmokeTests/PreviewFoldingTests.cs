using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using JavMetaLite.App;
using JavMetaLite.Core.Models;
using JavMetaLite.Core.Services;

namespace JavMetaLite.UiSmokeTests;

internal static partial class Program
{
    private static async Task TestPreviewFoldingAsync(string? output = null)
    {
        var items = Enumerable.Range(0, 14).Select(index =>
        {
            var id = $"COAST-{101 + index:000}";
            var source = $@"C:\Movies\{id}.mp4";
            var folder = $@"D:\Library\{id}";
            var target = $@"{folder}\{id}.mp4";
            var fast = index == 0;
            var job = new MovieJob();
            job.ResetForVideo(source, id);
            var plan = DemoSavePlan() with
            {
                SourceVideoPath = source, TargetVideoPath = target, TargetDirectory = folder, TargetBaseName = id,
                OrganizationOptions = new OrganizationOptions(OrganizationTargetMode.CustomRootNumberFolder, true,
                    @"D:\Library", fast ? CrossVolumeVerificationMode.FileSizeOnly : CrossVolumeVerificationMode.FullSha256),
                OverwriteConflicts = [],
                Changes = [
                    new(PlannedChangeKind.CreateFolder, "", folder),
                    new(fast ? PlannedChangeKind.CopyVideo : PlannedChangeKind.CopyAndVerifyVideo, "", target, source),
                    new(PlannedChangeKind.CreateFile, "", $@"{folder}\{id}.nfo"),
                    new(PlannedChangeKind.CreateFile, "", $@"{folder}\{id}-poster.jpg"),
                    new(PlannedChangeKind.CreateFile, "", $@"{folder}\{id}-fanart.jpg"),
                    .. Enumerable.Range(1, index < 3 ? 12 : 11).Select(n =>
                        new PlannedFileChange(PlannedChangeKind.CreateFile, "", $@"{folder}\extrafanart\fanart{n}.jpg"))
                ]
            };
            return new BatchSavePreviewItem(job, plan, job.ReviewRevision);
        }).ToArray();
        var batch = new BatchSavePreviewWindow(items) { ShowActivated = false, ShowInTaskbar = false };
        var list = batch.PlansList;
        Expander Row(int i) => FindVisualChildren<Expander>(list).Single(e => e.DataContext == list.Items[i]);
        void Open(int i) => FinalReviewInvoke(FindVisualChildren<ToggleButton>(Row(i)).First(), "OnClick");
        void ToggleAll()
        {
            batch.ToggleAllButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            batch.UpdateLayout();
        }
        try
        {
            batch.Show();
            batch.UpdateLayout();
            if (output != null) await RenderWindowAsync(batch, Path.Combine(output, "batch.png"));
            CoverAssert(!FindVisualChildren<Expander>(list).Any(e => e.IsExpanded) &&
                !FindVisualChildren<TextBox>(list).Any(t => t.IsVisible) && batch.SummaryText.Text.Contains("227") &&
                FindVisualChildren<TextBlock>(Row(0)).Any(t => t.Text == LocalizationService.Get("Preview.Action.CopyFast")),
                "Collapsed batch lost its summary or fast-copy warning.");
            var first = Row(0);
            Open(0);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            if (output != null) await RenderWindowAsync(batch, Path.Combine(output, "expanded.png"));
            CoverAssert(first.IsExpanded && !Row(1).IsExpanded &&
                FindVisualChildren<TextBox>(first).Count(t => t.IsVisible && t.IsReadOnly) == 19,
                "Expanding one movie must expose its two paths and 17 operations.");
            batch.Height = batch.MinHeight;
            SetLayoutTestWidth(batch, batch.MinWidth);
            var scroll = FindVisualChildren<ScrollViewer>(list).First();
            CoverAssert(scroll.CanContentScroll && scroll.ScrollableHeight > 0, "Batch list lost pixel virtualization.");
            scroll.ScrollToEnd();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            CoverAssert(!Row(13).IsExpanded, "A recycled row took another movie's expansion state.");
            scroll.ScrollToTop();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            CoverAssert(Row(0).IsExpanded, "Scrolling forgot the expanded movie.");
            ToggleAll();
            CoverAssert(!Row(0).IsExpanded, "Collapse all left a movie open.");
            ToggleAll();
            CoverAssert(Row(0).IsExpanded && batch.ConfirmButton.IsEnabled, "Expand all changed save eligibility.");
            ToggleAll();
            CoverAssert(!Row(0).IsExpanded && !Row(1).IsExpanded, "Collapse all failed.");
            scroll.ScrollToEnd();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Open(13);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var bottom = Row(13).TranslatePoint(new Point(), list).Y;
            CoverAssert(bottom >= 0 && bottom + 90 < list.ActualHeight, "Opening the last movie left its paths off screen.");
            if (output != null) await RenderWindowAsync(batch, Path.Combine(output, "last.png"));
        }
        finally { batch.Close(); }

        var plan = items[0].Plan;
        var remove = new PlannedFileChange(PlannedChangeKind.RemoveFile, "", @"D:\Library\COAST-101\extrafanart\old.jpg");
        var overwrite = plan.Changes[2] with { Kind = PlannedChangeKind.OverwriteFile, RequiresOverwrite = true };
        var risky = plan with
        {
            Changes = [.. plan.Changes.Take(2), overwrite, .. plan.Changes.Skip(3), remove],
            OverwriteConflicts = [overwrite.DestinationPath]
        };
        var warning = new BatchSavePreviewWindow([items[0] with { Plan = risky }]) { ShowActivated = false, ShowInTaskbar = false };
        try
        {
            warning.Show();
            warning.UpdateLayout();
            var labels = FindVisualChildren<TextBlock>(warning.PlansList).Where(t => t.IsVisible).Select(t => t.Text).ToArray();
            CoverAssert(!warning.ConfirmButton.IsEnabled && labels.Contains(LocalizationService.Get("Preview.Action.Remove")) &&
                labels.Contains(LocalizationService.Get("Preview.Action.Overwrite")), "Collapsed row hid a destructive action.");
        }
        finally { warning.Close(); }

        var single = new SavePreviewWindow(risky) { ShowActivated = false, ShowInTaskbar = false };
        try
        {
            single.Show();
            single.UpdateLayout();
            var changes = single.ChangesList;
            var stills = changes.Items.OfType<NewStillGroup>().Single();
            CoverAssert(stills.Paths.Split(Environment.NewLine).Length == 12 && changes.Items.Count == 7 &&
                changes.Items[6] is SaveChangeRow { Tone: SaveChangeTone.Error } && !single.ConfirmButton.IsEnabled,
                "Grouping new stills hid a removal or bypassed overwrite confirmation.");
            changes.ScrollIntoView(stills);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            if (output != null) await RenderWindowAsync(single, Path.Combine(output, "single.png"));
            var group = FindVisualChildren<Expander>(changes).Single();
            FinalReviewInvoke(FindVisualChildren<ToggleButton>(group).First(), "OnClick");
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            CoverAssert(group.TranslatePoint(new Point(), changes).Y + 80 < changes.ActualHeight &&
                FindVisualChildren<TextBox>(group).Any(t => t.IsVisible && t.IsReadOnly && t.Text.Contains("fanart12.jpg")),
                "New still paths are not selectable.");
        }
        finally
        {
            single.Close();
            foreach (var item in items) item.Job.Dispose();
        }
        Console.WriteLine("UI PASS batchDisclosure=True batchActions=227 recycledRows=True newStillsGrouped=True");
    }
}
