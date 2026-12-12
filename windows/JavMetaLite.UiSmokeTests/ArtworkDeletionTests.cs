using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using JavMetaLite.App;
using JavMetaLite.Core.Services;

namespace JavMetaLite.UiSmokeTests;

internal static partial class Program
{
    private static int RunArtworkSafety(string? parent)
    {
        StartIsolatedUi();
        RunStabilityTask(TestArtworkDeletionAsync(parent ?? TestSettingsRoot.Value.FullName));
        return 0;
    }

    private static async Task TestArtworkDeletionAsync(string parent)
    {
        if (!Path.IsPathFullyQualified(parent) || !Directory.Exists(parent))
            throw new ArgumentException("Choose an existing test directory.");
        var root = Path.Combine(Path.GetFullPath(parent), "JavMetaLite-viewer-" + Guid.NewGuid().ToString("N"));
        if (Directory.Exists(root)) throw new IOException("Test directory already exists.");
        var folder = Directory.CreateDirectory(Path.Combine(root, "extrafanart")).FullName;
        var video = Path.Combine(root, "TEST-101.mp4");
        var other = Path.Combine(root, "OTHER-102.mp4");
        var owner = new MainWindow(TestPreferences()) { ShowActivated = false, ShowInTaskbar = false };
        try
        {
            File.WriteAllText(video, "synthetic");
            owner.Show();
            foreach (var scenario in new[] { "cancel", "change", "replace", "shared", "partial", "delete" })
            {
                var path = Path.Combine(folder, scenario + ".png");
                var bytes = StabilityImage(120, 80);
                File.WriteAllBytes(path, bytes);
                var item = new ArtworkViewerItem("Still", null, path, isSelectableSample: true, isLocal: true);
                var second = Path.Combine(root, "TEST-101-poster.png");
                File.WriteAllBytes(second, bytes);
                var poster = new ArtworkViewerItem("Poster", null, second, isLocal: true, artworkSourceName: "local-images");
                int prompts = 0;
                var viewer = new ArtworkViewerWindow([item, poster], 0, owner.LoadArtworkViewerImageAsync,
                    moviePaths: [video], confirmLocalDeletion: _ =>
                    {
                        prompts++;
                        if (scenario == "shared") File.WriteAllText(other, "other movie");
                        return scenario != "cancel";
                    }) { Owner = owner, ShowActivated = false, ShowInTaskbar = false };
                viewer.Show();
                try
                {
                    await UntilStableAsync(() => item.ReviewedFile is not null && poster.ReviewedFile is not null,
                        "Original artwork bytes were not captured.");
                    if (((FrameworkElement)viewer.FindName("OnlineThumbnailSection")).Visibility != Visibility.Collapsed ||
                        ((FrameworkElement)viewer.FindName("ArtworkSourceSelectorPanel")).Visibility != Visibility.Collapsed ||
                        ((Button)viewer.FindName("ApplySelectionButton")).Visibility != Visibility.Collapsed ||
                        !((Button)viewer.FindName("SelectAllLocalButton")).IsEnabled)
                        throw new InvalidOperationException("Local-only artwork shows inactive source or selection controls.");
                    item.IsSelectedForDeletion = true;
                    poster.IsSelectedForDeletion = scenario == "partial";
                    if (scenario is "change" or "partial" or "replace")
                    {
                        var stamp = File.GetLastWriteTimeUtc(path);
                        if (scenario == "replace") File.Move(path, path + ".old");
                        bytes[bytes.Length / 2] ^= 255;
                        File.WriteAllBytes(path, bytes);
                        File.SetLastWriteTimeUtc(path, stamp);
                    }
                    var failures = await viewer.DeleteSelectedLocalAsync();
                    bool failed = scenario is "change" or "replace" or "shared" or "partial";
                    if (prompts != 1 || failures.Count != (failed ? 1 : 0) ||
                        File.Exists(path) == (scenario == "delete") || File.Exists(second) == (scenario == "partial") ||
                        viewer.DeletedLocalArtworkLocations.Count != (scenario is "partial" or "delete" ? 1 : 0) ||
                        (File.Exists(path) && !File.ReadAllBytes(path).SequenceEqual(bytes)))
                        throw new InvalidOperationException($"Viewer deletion failure ({scenario}): {string.Join(", ", failures)}");
                    if (scenario == "shared") File.Delete(other);
                }
                finally { viewer.Close(); }
            }
            File.WriteAllText(other, "shared stills");
            await (Task)FinalReviewInvoke(owner, "SelectVideoCoreAsync", video)!;
            bool protectedStills = false;
            IReadOnlyList<ArtworkViewerItem> sharedItems = [];
            _ = owner.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                var dialog = owner.OwnedWindows.OfType<ArtworkViewerWindow>().SingleOrDefault();
                if (dialog is null) return;
                try
                {
                    sharedItems = (List<ArtworkViewerItem>)typeof(ArtworkViewerWindow)
                        .GetField("_items", PrivateInstance)!.GetValue(dialog)!;
                    var samples = sharedItems.Where(i => i.IsLocal && i.IsSelectableSample).ToArray();
                    protectedStills = samples.Length > 0 && samples.All(i => !i.CanDeleteLocal);
                }
                finally { dialog.Close(); }
            });
            ClickWorkspaceButton(owner, "ArtworkViewerButton");
            // Closing cancels thumbnail reads, but they can still hold fixture files until they unwind.
            await UntilStableAsync(() => sharedItems.All(item => item.LoadTask is not { IsCompleted: false }),
                "The shared viewer did not finish closing its image files.");
            if (!protectedStills) throw new InvalidOperationException("The movie viewer offered to delete shared stills.");
            Console.WriteLine("UI PASS viewerDeletion=True cancel=True sameTimestampEdit=True replacement=True sharedReadOnly=True lateSibling=True partialResult=True");
        }
        finally
        {
            owner.Close();
            if (new DirectoryInfo(root).LinkTarget is null) Directory.Delete(root, recursive: true);
        }
    }
}
