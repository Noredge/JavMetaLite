using JavMetaLite.Core.Models;

namespace JavMetaLite.App;

internal enum SaveChangeTone { Normal, Muted, Warning, Error }

internal sealed record NewStillGroup(string Title, string Paths)
{
    public bool IsExpanded { get; set; }
}

// The action and its severity must mean the same thing in both previews.
internal sealed record SaveChangeRow(string Action, string Path, SaveChangeTone Tone, string? Description)
{
    public static SaveChangeRow Create(PlannedFileChange change, string? description = null)
    {
        var (key, tone) = change.Kind switch
        {
            PlannedChangeKind.CreateFolder => ("Preview.Action.CreateFolder", SaveChangeTone.Normal),
            PlannedChangeKind.MoveVideo => ("Preview.Action.MoveVideo", SaveChangeTone.Normal),
            PlannedChangeKind.RenameVideo => ("Preview.Action.RenameVideo", SaveChangeTone.Normal),
            PlannedChangeKind.MoveAndRenameVideo => ("Preview.Action.MoveAndRename", SaveChangeTone.Normal),
            PlannedChangeKind.CopyAndVerifyVideo => ("Preview.Action.CopyVerify", SaveChangeTone.Normal),
            PlannedChangeKind.CopyVideo => ("Preview.Action.CopyFast", SaveChangeTone.Warning),
            PlannedChangeKind.UpdateFile => ("Preview.Action.Update", SaveChangeTone.Normal),
            PlannedChangeKind.KeepFile => ("Preview.Action.Keep", SaveChangeTone.Muted),
            PlannedChangeKind.ReplaceImage => ("Preview.Action.ReplaceImage", SaveChangeTone.Warning),
            PlannedChangeKind.OverwriteFile => ("Preview.Action.Overwrite", SaveChangeTone.Warning),
            PlannedChangeKind.RemoveFile => ("Preview.Action.Remove", SaveChangeTone.Error),
            _ => ("Preview.Action.Generate", SaveChangeTone.Normal)
        };
        if (change.IsBlocking) (key, tone) = ("Preview.Action.Conflict", SaveChangeTone.Error);
        var path = string.IsNullOrEmpty(change.SourcePath) || change.SourcePath == change.DestinationPath
            ? change.DestinationPath
            : $"{change.SourcePath}  →  {change.DestinationPath}";
        return new SaveChangeRow(LocalizationService.Get(key), path, tone, description);
    }
}
