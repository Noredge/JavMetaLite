using System.Diagnostics;
using System.Windows;
using JavMetaLite.Core.Models;

namespace JavMetaLite.App;

public partial class MainWindow
{
    private async Task ShowActivityIfStillBusyAsync(CancellationTokenSource operation)
    {
        // Quick refreshes should finish without moving the footer controls.
        await Task.Delay(300);
        if (_activeOperationCancellation == operation && OperationProgressBar.IsIndeterminate)
            OperationProgressPanel.Visibility = Visibility.Visible;
    }

    private void ShowOverallProgress(int percent)
    {
        OperationProgressBar.IsIndeterminate = false;
        OperationProgressBar.Value = Math.Clamp(percent, 0, 100);
        ProgressPercent.Visibility = Visibility.Visible;
        OperationProgressPanel.Visibility = Visibility.Visible;
    }

    private IProgress<int> BeginSearchProgress()
    {
        var operation = _activeOperationCancellation;
        ShowOverallProgress(0);
        return new Progress<int>(percent =>
        {
            if (operation == _activeOperationCancellation && operation?.IsCancellationRequested == false &&
                percent > OperationProgressBar.Value)
                ShowOverallProgress(percent);
        });
    }

    internal static string? FormatRemainingTransferTime(double completed, double total, TimeSpan elapsed)
    {
        if (elapsed.TotalSeconds < 2 || completed <= 0 || completed >= total) return null;
        var seconds = elapsed.TotalSeconds * (total - completed) / completed;
        if (!double.IsFinite(seconds) || seconds < 1) return null;
        var minutes = Math.Ceiling(seconds / 60);
        var estimate = seconds switch
        {
            < 60 => LocalizationService.Get("Desk.EtaSeconds", Math.Ceiling(seconds)),
            < 3600 => LocalizationService.Get("Desk.EtaMinutes", minutes),
            _ => LocalizationService.Get("Desk.EtaHours", Math.Floor(minutes / 60), minutes % 60)
        };
        return LocalizationService.Get("Desk.Eta", estimate);
    }

    private void SetTransferEta(string? estimate)
    {
        TransferEta.Text = estimate ?? string.Empty;
        TransferEta.Visibility = estimate is null ? Visibility.Collapsed : Visibility.Visible;
    }

    // Save transactions run sequentially, including the parts of a multipart movie.
    private sealed class SaveProgress
    {
        private readonly MainWindow _owner;
        private readonly double _totalWork;
        private readonly int _planCount;
        private readonly Stopwatch _transferTime = new();
        private TimeSpan _nextEstimate = TimeSpan.FromSeconds(2);
        private double _finishedWork;
        private int _finishedPlans;

        internal SaveProgress(MainWindow owner, IReadOnlyList<SavePlan> plans)
        {
            _owner = owner;
            _planCount = plans.Count;
            _totalWork = plans.Sum(PlannedWork);
            if (_totalWork > 0 || _planCount > 1) owner.ShowOverallProgress(0);
        }

        // Copy, verify staging, then verify both the original and the published copy.
        private static double PlannedWork(SavePlan plan) => plan.CrossVolumeVideoBytes *
            (plan.OrganizationOptions.CrossVolumeVerification == CrossVolumeVerificationMode.FullSha256 ? 4d : 1d);

        internal async Task<OrganizedSaveResult> ExecuteAsync(SavePlan plan, MovieMetadata metadata,
            bool allowOverwrite, CancellationToken token, bool batch = false)
        {
            var planned = PlannedWork(plan);
            double processed = 0;
            var active = true;
            var updates = new Progress<FileTransactionProgress>(update =>
            {
                if (!active || token.IsCancellationRequested) return;
                // Artwork, network waits and metadata commits don't scale with
                // the size of a video. Count only time spent moving and hashing bytes.
                if (update.Stage is FileTransactionStage.CopyingMovie or FileTransactionStage.VerifyingMovie
                    or FileTransactionStage.VerifyingSource)
                    _transferTime.Start();
                else if (_transferTime.IsRunning)
                    PauseEstimate();
                processed += update.BytesAdvanced;
                if (_totalWork > 0 && update.BytesAdvanced > 0)
                {
                    var completed = _finishedWork + Math.Min(processed, planned);
                    _owner.ShowOverallProgress(Math.Min(99, (int)(100 * completed / _totalWork)));
                    var elapsed = _transferTime.Elapsed;
                    if (elapsed >= _nextEstimate || completed >= _totalWork)
                    {
                        _owner.SetTransferEta(FormatRemainingTransferTime(completed, _totalWork, elapsed));
                        _nextEstimate = elapsed + TimeSpan.FromSeconds(1);
                    }
                }
                var stage = GetLocalizedTransactionProgress(update);
                var message = batch ? LocalizationService.Get("Status.BatchSaveProgress", metadata.Id, stage) : stage;
                if (message != _owner.StatusText.Text) _owner.SetStatus(message, null);
            });
            try
            {
                // File I/O is asynchronous, but hashing each block is CPU work.
                // Only progress and the final UI update need the dispatcher.
                var service = _owner._fileOrganizationService;
                var reviewed = plan.ReviewedMetadata ?? metadata.Copy();
                var result = await Task.Run(() => service.ExecuteAsync(plan, reviewed, allowOverwrite, token, updates), token);
                _finishedWork += planned;
                _finishedPlans++;
                // Even when all bytes have been written, commit and cleanup may still be pending.
                var percent = _totalWork > 0 ? 100 * _finishedWork / _totalWork : 100d * _finishedPlans / _planCount;
                _owner.ShowOverallProgress(_finishedPlans == _planCount ? 100 : Math.Min(99, (int)percent));
                return result;
            }
            finally
            {
                active = false;
                PauseEstimate();
            }
        }

        private void PauseEstimate()
        {
            _transferTime.Stop();
            _owner.SetTransferEta(null);
        }
    }
}
