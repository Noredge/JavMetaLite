using System.IO;
using System.Windows;
using System.Windows.Controls;
using JavMetaLite.Core.Models;

namespace JavMetaLite.App;

public partial class SavePreviewWindow : Window
{
    private readonly SavePlan _plan;

    public SavePreviewWindow(SavePlan plan)
    {
        InitializeComponent();
        WindowVisualTheme.Attach(this);
        _plan = plan;
        ShowTransferSummary(TransferSummary, [plan]);
        SourcePathTextBox.Text = plan.SourceVideoPath;
        TargetPathTextBox.Text = plan.TargetVideoPath;
        ChangesList.ItemsSource = PreviewRows(plan).ToArray();
        ConfigureWarnings();
    }

    public bool AllowOverwrite { get; private set; }

    private static IEnumerable<object> PreviewRows(SavePlan plan)
    {
        // Fold only consecutive new stills. Replacements, removals and conflicts stay in order and visible.
        var changes = plan.Changes;
        var stillsDirectory = Path.Combine(plan.TargetDirectory, "extrafanart");
        bool IsNewStill(PlannedFileChange change) =>
            change is { Kind: PlannedChangeKind.CreateFile, IsBlocking: false, RequiresOverwrite: false, SourcePath: null }
            && string.Equals(Path.GetDirectoryName(change.DestinationPath), stillsDirectory, StringComparison.OrdinalIgnoreCase);

        for (var i = 0; i < changes.Count;)
        {
            var start = i;
            while (i < changes.Count && IsNewStill(changes[i])) i++;
            if (i - start >= 3)
            {
                yield return new NewStillGroup(LocalizationService.Get("Preview.NewStills", i - start),
                    string.Join(Environment.NewLine, changes.Skip(start).Take(i - start).Select(c => c.DestinationPath)));
                continue;
            }

            if (i == start) i++;
            for (var j = start; j < i; j++)
                yield return SaveChangeRow.Create(changes[j], LocalizeDescription(changes[j]));
        }
    }

    internal static void ShowTransferSummary(TextBlock label, IEnumerable<SavePlan> plans)
    {
        // Use the reviewed sizes. Don't open the videos again from the UI thread.
        double full = 0, fast = 0;
        foreach (var plan in plans.Where(p => p.RequiresVerifiedVideoCopy))
        {
            if (plan.OrganizationOptions.CrossVolumeVerification == CrossVolumeVerificationMode.FullSha256)
                full += plan.CrossVolumeVideoBytes;
            else
                fast += plan.CrossVolumeVideoBytes;
        }

        var parts = new List<string>(2);
        if (full > 0) parts.Add($"SHA-256 · {Size(full)}");
        if (fast > 0) parts.Add($"{LocalizationService.Get("Preview.Action.CopyFast")} · {Size(fast)}");
        label.Text = string.Join("    ", parts);
        label.Visibility = parts.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        label.SetResourceReference(TextBlock.ForegroundProperty, fast > 0 ? "BatchSourceWarningBrush" : "AccentTextBrush");
        label.SetResourceReference(ToolTipProperty, fast > 0 ? "Main.FastCopy" : "Main.SafeCopy");

        static string Size(double bytes) => bytes switch
        {
            >= 1L << 40 => $"{bytes / (1L << 40):0.##} TiB",
            >= 1L << 30 => $"{bytes / (1L << 30):0.##} GiB",
            >= 1L << 20 => $"{bytes / (1L << 20):0.##} MiB",
            >= 1024 => $"{bytes / 1024:0.##} KiB",
            _ => $"{bytes:0} B"
        };
    }

    private void ConfigureWarnings()
    {
        if (_plan.HasBlockingConflicts)
        {
            WarningPanel.Visibility = Visibility.Visible;
            WindowVisualTheme.ApplyNotice(WarningPanel, WarningText, error: true);
            WarningText.Text = string.Join(
                Environment.NewLine,
                _plan.BlockingConflicts.Select(LocalizeBlockingConflict));
            OverwriteConfirmCheckBox.Visibility = Visibility.Collapsed;
            ConfirmButton.IsEnabled = false;
            SafetyText.Text = LocalizationService.Get("Preview.SafetyConflict");
            return;
        }

        if (_plan.OverwriteConflicts.Count == 0)
        {
            AllowOverwrite = _plan.SaveOptions.OverwriteExisting;
            WarningPanel.Visibility = Visibility.Collapsed;
            ConfirmButton.IsEnabled = true;
            return;
        }

        WarningPanel.Visibility = Visibility.Visible;
        WarningText.Text = LocalizationService.Get(
            _plan.SaveOptions.OverwriteExisting
                ? "Preview.WarningOverwriteEnabled"
                : "Preview.WarningOverwriteRequired",
            _plan.OverwriteConflicts.Count);
        if (_plan.SaveOptions.OverwriteExisting)
        {
            AllowOverwrite = true;
            OverwriteConfirmCheckBox.Visibility = Visibility.Collapsed;
            ConfirmButton.IsEnabled = true;
        }
        else
        {
            AllowOverwrite = false;
            OverwriteConfirmCheckBox.Visibility = Visibility.Visible;
            ConfirmButton.IsEnabled = false;
        }
    }

    private void OverwriteConfirm_Changed(object sender, RoutedEventArgs e)
    {
        if (_plan.HasBlockingConflicts)
        {
            return;
        }

        AllowOverwrite = OverwriteConfirmCheckBox.IsChecked == true;
        ConfirmButton.IsEnabled = AllowOverwrite;
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (_plan.HasBlockingConflicts ||
            (_plan.OverwriteConflicts.Count > 0 && !AllowOverwrite))
        {
            return;
        }

        DialogResult = true;
    }

    private static string LocalizeDescription(PlannedFileChange change)
    {
        var videoKey = change.Kind switch
        {
            PlannedChangeKind.CreateFolder => "Preview.Description.CreateFolder",
            PlannedChangeKind.MoveVideo => "Preview.Description.MoveVideo",
            PlannedChangeKind.RenameVideo => "Preview.Description.RenameVideo",
            PlannedChangeKind.MoveAndRenameVideo => "Preview.Description.MoveAndRename",
            PlannedChangeKind.CopyAndVerifyVideo => "Preview.Description.CopyVerify",
            PlannedChangeKind.CopyVideo => "Preview.Description.CopyFast",
            _ => null
        };
        if (videoKey is not null)
        {
            return LocalizationService.Get(videoKey);
        }

        var extension = Path.GetExtension(change.DestinationPath);
        if (extension.Equals(".nfo", StringComparison.OrdinalIgnoreCase))
        {
            var key = change.Kind switch
            {
                PlannedChangeKind.CreateFile => "Preview.Description.GenerateNfo",
                PlannedChangeKind.OverwriteFile => "Preview.Description.OverwriteNfo",
                PlannedChangeKind.UpdateFile when change.Description.Contains("未知 XML", StringComparison.Ordinal) =>
                    "Preview.Description.UpdateNfoPreserve",
                PlannedChangeKind.UpdateFile => "Preview.Description.UpdateNfo",
                PlannedChangeKind.KeepFile => "Preview.Description.KeepNfo",
                _ => null
            };
            return key is null ? change.Description : LocalizationService.Get(key);
        }

        if (change.DestinationPath.Contains("extrafanart", StringComparison.OrdinalIgnoreCase))
        {
            return LocalizationService.Get(change.Kind switch
            {
                PlannedChangeKind.RemoveFile => "Preview.Description.RemoveStill",
                PlannedChangeKind.KeepFile when change.SourcePath is not null => "Preview.Description.MoveStill",
                PlannedChangeKind.KeepFile => "Preview.Description.KeepStill",
                PlannedChangeKind.ReplaceImage or PlannedChangeKind.OverwriteFile => "Preview.Description.ReplaceStill",
                _ => "Preview.Description.GenerateStill"
            });
        }

        var fileName = Path.GetFileName(change.DestinationPath);
        var artworkRole = fileName.Contains("poster", StringComparison.OrdinalIgnoreCase)
            ? "poster"
            : fileName.Contains("fanart", StringComparison.OrdinalIgnoreCase)
                ? "fanart"
                : null;
        if (artworkRole is not null)
        {
            var artworkRoleLabel = LocalizationService.Get(
                artworkRole == "poster" ? "Artwork.Role.Poster" : "Artwork.Role.Fanart");
            if (change.Description.Contains("缺失", StringComparison.Ordinal))
            {
                return LocalizationService.Get("Preview.Description.MissingArtwork", artworkRoleLabel);
            }

            var key = change.Kind switch
            {
                PlannedChangeKind.CreateFile => "Preview.Description.GenerateArtwork",
                PlannedChangeKind.ReplaceImage or PlannedChangeKind.OverwriteFile =>
                    "Preview.Description.ReplaceArtwork",
                PlannedChangeKind.KeepFile when change.SourcePath is not null &&
                                                !string.Equals(
                                                    Path.GetFullPath(change.SourcePath),
                                                    Path.GetFullPath(change.DestinationPath),
                                                    StringComparison.OrdinalIgnoreCase) =>
                    "Preview.Description.Migrate",
                PlannedChangeKind.KeepFile => "Preview.Description.KeepArtwork",
                _ => null
            };
            return key is null
                ? change.Description
                : LocalizationService.Get(key, artworkRoleLabel);
        }

        return change.Description;
    }

    internal static string LocalizeBlockingConflict(string conflict)
    {
        var mappings = new (string Prefix, string Key)[]
        {
            ("多部影片共用剧照目录，请使用独立的番号文件夹：", "Preview.Conflict.SharedStills"),
            ("无法原地编码 WebP 图片，请保留本地图片或保存到新目录：", "Preview.Conflict.WebPReplacement"),
            ("自定义目标根目录路径已被文件占用：", "Preview.Conflict.CustomRootFile"),
            ("自定义目标根目录当前不可用，程序不会自动创建该根目录：", "Preview.Conflict.CustomRootUnavailable"),
            ("目标文件夹路径已被文件占用：", "Preview.Conflict.TargetFolderFile"),
            ("目标影片已经存在，软件不会覆盖影片：", "Preview.Conflict.TargetMovieExists")
        };
        foreach (var (prefix, key) in mappings)
        {
            if (conflict.StartsWith(prefix, StringComparison.Ordinal))
            {
                return LocalizationService.Get(key, conflict[prefix.Length..]);
            }
        }

        return conflict;
    }
}
