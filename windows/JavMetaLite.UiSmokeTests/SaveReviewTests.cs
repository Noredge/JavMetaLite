using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Xml.Linq;
using JavMetaLite.App;
using JavMetaLite.Core.Models;
using JavMetaLite.Core.Services;

namespace JavMetaLite.UiSmokeTests;

internal static partial class Program
{
    private sealed class DelayedSaveArtwork(byte[] bytes) : HttpMessageHandler
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri?.Host != "final-review.invalid") throw new InvalidOperationException("Unexpected request.");
            Started.TrySetResult();
            await Release.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        }
    }

    private static async Task TestSaveReviewAsync(string root)
    {
        TestPreviewChangesAndTransferSummary();
        await TestPreviewFoldingAsync();
        await TestImportScopeAsync(Path.Combine(root, "import"));
        await TestQueueInputsAsync(Path.Combine(root, "queue"));
        await TestCancelPreparationAsync(Path.Combine(root, "cancel"));
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "input.mp4");
        File.WriteAllText(path, "synthetic video");
        var window = new MainWindow(new AppPreferencesStore(Path.Combine(root, "settings")))
            { ShowActivated = false, ShowInTaskbar = false };
        using var handler = new DelayedSaveArtwork(FinalReviewColorImage(System.Windows.Media.Colors.Blue));
        ReplaceStabilityClient(window, "_previewHttpClient", new HttpClient(handler, disposeHandler: false));
        var output = (OutputService)FinalReviewField(window, "_outputService");
        var client = typeof(OutputService).GetField("_httpClient", PrivateInstance)!;
        ((HttpClient)client.GetValue(output)!).Dispose();
        client.SetValue(output, new HttpClient(handler, disposeHandler: false));
        window.Show();
        try
        {
            await (Task)FinalReviewInvoke(window, "SelectVideoCoreAsync", path)!;
            var job = (MovieJob)FinalReviewField(window, "_activeJob");
            var provider = FinalReviewMetadata("ABC-101", "libredmm", "first", 2);
            provider.Title = "Reviewed title";
            provider.ContentId = "abc00101";
            provider.SourceUrl = "https://final-review.invalid/ABC-101";
            job.ApplyOnlineSources(provider, [provider]);
            FinalReviewInvoke(window, "RefreshActiveJobPresentation");
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            var box = (TextBox)window.FindName("IdTextBox");
            box.SelectAll();
            foreach (var character in "abc101")
            {
                box.SelectedText = character.ToString();
                box.CaretIndex = box.Text.Length;
            }
            CoverAssert(box.Text == "abc101" && job.SourceResults.Count == 1,
                "Retyping the movie number discarded the review before the edit was committed.");
            box.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
            CoverAssert(job.Metadata.Id == "abc101" && job.Metadata.Title == provider.Title && job.SourceResults.Count == 1,
                "Equivalent movie number lost the current review.");
            job.Metadata.Director = "Manual edit";
            box.SetCurrentValue(TextBox.TextProperty, "XYZ-202");
            FinalReviewInvoke(window, "ResolveMainShortcut", System.Windows.Input.Key.S, System.Windows.Input.ModifierKeys.Control);
            CoverAssert(job.Metadata.Id == "XYZ-202" && job.Metadata.Title == "" && job.Metadata.Director == "Manual edit" &&
                job.Metadata.ContentId == "" && job.Metadata.SourceUrl == "" && job.Metadata.CoverUrl == "" &&
                job.SourceResults.Count == 0 && job.AvailableScreenshotUrls.Count == 0 && job.ArtworkReview.SelectedCandidate is null &&
                ReferenceEquals(window.DataContext, job.Metadata), "Changing a movie number mixed review data.");
            box.SetCurrentValue(TextBox.TextProperty, "ABC-101");
            CoverAssert(job.Metadata.Id == "ABC-101", "First entry without a review did not update search immediately.");
            job.ApplyOnlineSources(provider, [provider]);
            FinalReviewInvoke(window, "RefreshActiveJobPresentation");
            ((ComboBox)window.FindName("TargetModeComboBox")).SelectedIndex = 1;
            foreach (var name in new[] { "RenameVideoCheckBox", "WriteNfoCheckBox", "DownloadPosterCheckBox", "SkipSavePreviewCheckBox" })
                ((CheckBox)window.FindName(name)).IsChecked = true;
            foreach (var name in new[] { "DownloadFanartCheckBox", "IncludeIdInTitleCheckBox", "DownloadExtrafanartCheckBox" })
                ((CheckBox)window.FindName(name)).IsChecked = false;
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            var button = (Button)window.FindName("SaveButton");
            CoverAssert(button.IsEnabled && button.IsVisible, "Save is unavailable.");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var locked = IsWindowBusy(window) && (box.IsReadOnly || !box.IsEnabled);
            handler.Release.TrySetResult();
            await UntilStableAsync(() => !IsWindowBusy(window), "Save did not finish.");
            var nfo = Directory.GetFiles(Path.Combine(root, "ABC-101"), "*.nfo").Single();
            var xml = XDocument.Load(nfo).Root!;
            CoverAssert(locked && box.IsEnabled && !box.IsReadOnly && Path.GetFileName(nfo) == "ABC-101.nfo" &&
                xml.Element("id")?.Value == "ABC-101" && xml.Element("title")?.Value == provider.Title,
                "Movie number changed during a pending save or remained locked.");
            Console.WriteLine("UI PASS changedIdClearsSources=True equivalentIdKeepsReview=True busySaveLocksId=True");
        }
        finally
        {
            handler.Release.TrySetResult();
            window.Close();
        }
    }

    private static void TestPreviewChangesAndTransferSummary()
    {
        var path = @"C:\Synthetic\" + new string('x', 640) + ".mp4";
        var full = new SavePlan(path, @"D:\Library\ARC-101.mp4", @"D:\Library", "ARC-101",
            new JavMetaLite.Core.Models.SaveOptions(true, false, false, false, false, false),
            new OrganizationOptions(true, false),
            [
                new PlannedFileChange(PlannedChangeKind.CopyAndVerifyVideo, "", @"D:\Library\ARC-101.mp4", path),
                new PlannedFileChange(PlannedChangeKind.KeepFile, "", @"D:\Library\ARC-101.nfo"),
                new PlannedFileChange(PlannedChangeKind.OverwriteFile, "", @"D:\Library\ARC-101-poster.jpg"),
                new PlannedFileChange(PlannedChangeKind.RemoveFile, "", @"D:\Library\extrafanart\fanart2.jpg")
            ], [], []) { RequiresVerifiedVideoCopy = true, CrossVolumeVideoBytes = 2L << 30 };
        var fast = full with
        {
            CrossVolumeVideoBytes = 3L << 20,
            OrganizationOptions = new OrganizationOptions(OrganizationTargetMode.CustomRootNumberFolder, false,
                @"D:\Library", CrossVolumeVerificationMode.FileSizeOnly)
        };
        var same = full with { RequiresVerifiedVideoCopy = false, CrossVolumeVideoBytes = 0 };
        var summary = new TextBlock();
        SavePreviewWindow.ShowTransferSummary(summary, [same]);
        if (summary.Visibility != Visibility.Collapsed) throw new InvalidOperationException("In-place save shows a transfer.");
        SavePreviewWindow.ShowTransferSummary(summary, [same, full, fast, full]);
        if (!summary.Text.Contains("SHA-256 · 4 GiB") || !summary.Text.Contains("3 MiB") ||
            !summary.Text.Contains(LocalizationService.Get("Preview.Action.CopyFast")))
            throw new InvalidOperationException("Mixed-mode preview double-counted passes or dropped a mode.");
        var blocked = SaveChangeRow.Create(full.Changes[0] with { IsBlocking = true });
        if (blocked.Tone != SaveChangeTone.Error || blocked.Action != LocalizationService.Get("Preview.Action.Conflict"))
            throw new InvalidOperationException("Conflict is not clearly labeled.");

        var window = new SavePreviewWindow(full);
        try
        {
            window.Show();
            SetLayoutTestWidth(window, window.MinWidth);
            window.Height = window.MinHeight;
            window.UpdateLayout();
            var changes = (ListView)window.FindName("ChangesList");
            var tones = changes.Items.Cast<SaveChangeRow>().Select(row => row.Tone);
            if (!tones.SequenceEqual([SaveChangeTone.Normal, SaveChangeTone.Muted, SaveChangeTone.Warning, SaveChangeTone.Error]) ||
                !FitsInside((StackPanel)window.FindName("FooterButtonsPanel"), window) || changes.ActualHeight < 70 ||
                !FindVisualChildren<TextBox>(changes).Any(t => t.IsReadOnly && t.IsHitTestVisible && t.Text.Contains(path)))
                throw new InvalidOperationException("Long paths hid the preview or could not be selected.");
        }
        finally { window.Close(); }
        Console.WriteLine("UI PASS previewTransferTotals=True previewConflictPriority=True previewLongPathsSelectable=True");
    }

    private static async Task TestCancelPreparationAsync(string root)
    {
        var target = Directory.CreateDirectory(Path.Combine(root, "QUEUE-205")).FullName;
        var video = Path.Combine(root, "QUEUE-205.mkv");
        File.WriteAllText(video, "synthetic input");
        var destination = Path.Combine(target, "QUEUE-205.nfo");
        const long size = 64L * 1024 * 1024;
        using (var file = File.Create(destination)) file.SetLength(size);
        var window = new MainWindow(new AppPreferencesStore(Path.Combine(root, "settings")))
            { ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        try
        {
            await (Task)FinalReviewInvoke(window, "SelectVideoCoreAsync", video)!;
            ((ComboBox)window.FindName("TargetModeComboBox")).SelectedIndex = 1;
            ((CheckBox)window.FindName("WriteNfoCheckBox")).IsChecked = true;
            foreach (var option in new[] { "DownloadPosterCheckBox", "DownloadFanartCheckBox", "DownloadExtrafanartCheckBox" })
                ((CheckBox)window.FindName(option)).IsChecked = false;
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            var cancel = (Button)window.FindName("CancelOperationButton");
            var save = (Button)window.FindName("SaveButton");
            var id = (TextBox)window.FindName("IdTextBox");
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            CoverAssert(IsWindowBusy(window) && id.IsReadOnly && cancel.IsEnabled && !save.IsEnabled,
                "Preparing a review did not yield to the dispatcher with cancellation available.");
            cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilStableAsync(() => !IsWindowBusy(window), "Canceling save preparation timed out.", 5);
            CoverAssert(!id.IsReadOnly && save.IsEnabled && window.OwnedWindows.Count == 0 &&
                File.ReadAllText(video) == "synthetic input" && new FileInfo(destination).Length == size &&
                Directory.GetFiles(target).Length == 1, "Canceled preview left a dialog, a locked editor or changed files.");
            Console.WriteLine("UI PASS previewPreparationCancelable=True noFilesWritten=True");
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.OfType<Window>().ToArray()) dialog.Close();
            window.Close();
        }
    }

    private static async Task TestImportScopeAsync(string root)
    {
        Directory.CreateDirectory(root);
        var files = Enumerable.Range(100, 16).Select(i => Path.Combine(root, $"DEF-{i}.mp4")).ToArray();
        foreach (var path in files) File.WriteAllText(path, "test movie");
        var sets = MovieFileSet.Group(files).ToArray();
        var nfo = Path.ChangeExtension(files[0], ".nfo");
        var scans = 0;
        try
        {
            var invalid = await MovieQueueImport.LoadBatchAsync(sets, default, (_, _) =>
            {
                scans++;
                File.WriteAllText(nfo, "<movie><title>Added while importing</title></movie>");
            });
            foreach (var item in invalid) item.Job?.Dispose();
            throw new InvalidOperationException("A changed directory yielded stale jobs.");
        }
        catch (IOException) when (scans == 1) { }
        var loaded = await MovieQueueImport.LoadBatchAsync(sets, default, (_, _) => scans++);
        try
        {
            CoverAssert(scans == 2 && loaded.Count == files.Length && loaded.All(item => item.Error is null) &&
                loaded.Single(item => item.FileSet.PrimaryPath == files[0]).Job!.Metadata.Title == "Added while importing" &&
                loaded.Count(item => item.Result!.MetadataStatus == LocalMetadataLoadStatus.NoNfo) == 15,
                "Inventory was not shared inside a chunk or leaked across imports.");
        }
        finally { foreach (var item in loaded) item.Job?.Dispose(); }
        Console.WriteLine("UI PASS inventoryPerBatch=True changedDirectoryRejected=True nextBatchFresh=True");
    }

    private static async Task TestQueueInputsAsync(string root)
    {
        var target = Directory.CreateDirectory(Path.Combine(root, "target")).FullName;
        var sibling = Directory.CreateDirectory(Path.Combine(target, "QUEUE-101")).FullName;
        var path = Path.Combine(root, "QUEUE-101.mkv");
        var other = Path.Combine(sibling, "QUEUE-101.mp4");
        var nfo = Path.ChangeExtension(other, ".nfo");
        File.WriteAllText(path, "first");
        File.WriteAllText(other, "second");
        File.WriteAllText(nfo, "do not overwrite");
        var window = new MainWindow(new AppPreferencesStore(Path.Combine(root, "settings")))
            { ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        try
        {
            var a = FinalReviewAddJob(window, "QUEUE-101", path, new MovieMetadata { Id = "QUEUE-101" });
            var b = FinalReviewAddJob(window, "QUEUE-101", other, new MovieMetadata { Id = "QUEUE-101" });
            a.InitializeSaveConfiguration(new(new(true, false, false, false, false, true),
                new(OrganizationTargetMode.CustomRootNumberFolder, true, target)));
            a.IsSelectedForBatch = true;
            await FinalReviewActivate(window, a, false);
            ((CheckBox)window.FindName("SkipSavePreviewCheckBox")).IsChecked = true;
            foreach (var selected in new[] { false, true })
            {
                b.IsSelectedForBatch = selected;
                if (selected) b.BeginLocalNfoRead();
                _ = window.Dispatcher.BeginInvoke(() => ((Button)window.FindName("SaveSelectedButton"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
                await UntilStableAsync(() => window.OwnedWindows.OfType<BatchSavePreviewWindow>().Any(), "Missing queue conflict.");
                var preview = window.OwnedWindows.OfType<BatchSavePreviewWindow>().Single();
                CoverAssert(preview.Items.Count == 0 && preview.Issues.Count == (selected ? 2 : 1) &&
                    preview.Issues.Any(issue => issue.Job == a && issue.Message.Contains(nfo)) &&
                    !((Button)preview.FindName("ConfirmButton")).IsEnabled, "Queue input was not protected.");
                preview.DialogResult = false;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            }
            b.IsSelectedForBatch = false;
            File.WriteAllText(Path.ChangeExtension(path, ".nfo"), "<movie><private>new</private></movie>");
            _ = window.Dispatcher.BeginInvoke(() => ((Button)window.FindName("SaveSelectedButton"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            await UntilStableAsync(() => window.OwnedWindows.OfType<BatchSavePreviewWindow>().Any(), "A new NFO was not detected.");
            var changed = window.OwnedWindows.OfType<BatchSavePreviewWindow>().Single();
            CoverAssert(changed.Items.Count == 0 && changed.Issues.Single().Message == LocalizationService.Get("Error.ReimportNfo"),
                "The preview did not require import of a new NFO.");
            changed.DialogResult = false;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            CoverAssert(File.ReadAllText(nfo) == "do not overwrite" && File.Exists(path) && File.Exists(other),
                "Queue conflict modified an input.");
            Console.WriteLine("UI PASS uncheckedInput=True failedInput=True newLocalNfo=True");
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.OfType<Window>().ToArray()) dialog.Close();
            window.Close();
        }
    }
}
