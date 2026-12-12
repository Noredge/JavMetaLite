using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows.Media;
using JavMetaLite.App;
using JavMetaLite.Core.Services;
using JavMetaLite.RegressionTests;

namespace JavMetaLite.UiSmokeTests;

internal static partial class Program
{
    private sealed class ChunkedImage(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default) =>
            base.ReadAsync(buffer[..Math.Min(37, buffer.Length)], token);
    }

    private static async Task TestPreviewLimitsAsync(string root)
    {
        var window = new MainWindow(new AppPreferencesStore(Path.Combine(root, "settings")))
            { ShowActivated = false, ShowInTaskbar = false };
        var cache = (ConcurrentDictionary<string, byte[]>)FinalReviewField(window, "_previewImageCache");
        Task<byte[]> Download(string key, CancellationToken token) =>
            (Task<byte[]>)FinalReviewInvoke(window, "DownloadPreviewImageAsync", $"https://downloads.invalid/{key}.png", token)!;
        try
        {
            foreach (var cancel in new[] { false, true })
            {
                using var handler = new GatedDownloadHandler(false);
                ReplaceStabilityClient(window, "_previewHttpClient", new HttpClient(handler, disposeHandler: false)
                    { Timeout = cancel ? TimeSpan.FromSeconds(30) : TimeSpan.FromMilliseconds(350) });
                using var caller = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var requests = Enumerable.Range(1, 3).Select(i => Download(i.ToString(), caller.Token)).ToArray();
                await UntilStableAsync(() => handler.Pending == 3, "Preview body did not start.", 2);
                if (cancel) caller.Cancel();
                try
                {
                    await Task.WhenAll(requests).WaitAsync(TimeSpan.FromSeconds(3));
                    throw new InvalidOperationException("Stalled preview returned an image.");
                }
                catch (OperationCanceledException) when (cancel && caller.IsCancellationRequested) { }
                catch (InvalidDataException) when (!cancel && !caller.IsCancellationRequested) { }
                CoverAssert(requests.All(t => cancel ? t.IsCanceled : t.IsFaulted) && handler.Canceled == 3 &&
                    handler.Pending == 0 && handler.SawCancelableBodyToken && cache.IsEmpty,
                    "A timed-out or canceled response was still pending or cached.");
            }

            // The actual payload is a valid tiny image. Its announced size must
            // stop the transfer before decoding regardless of the bytes supplied.
            var image = FinalReviewColorImage(Colors.Blue);
            ReplaceStabilityClient(window, "_previewHttpClient", new HttpClient(new FinalReviewHandler((_, _) =>
            {
                var content = new ByteArrayContent(image);
                content.Headers.ContentLength = ArtworkLocationHelper.MaximumLocalImageBytes + 1;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
            })));
            try
            {
                await Download("oversize", default);
                throw new InvalidOperationException("Preview ignored an excessive Content-Length.");
            }
            catch (InvalidDataException) { }
            CoverAssert(cache.IsEmpty, "Rejected preview reached the cache.");

            var attempts = new List<string>();
            ReplaceStabilityClient(window, "_previewHttpClient", new HttpClient(new FinalReviewHandler((request, _) =>
            {
                attempts.Add(request.RequestUri!.AbsolutePath);
                return Task.FromResult(attempts.Count == 1
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("not an image") }
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new ChunkedImage(image)) });
            })));
            var fallback = await Download("ajp-1", default);
            CoverAssert(attempts.SequenceEqual(["/ajp-1.png", "/a-1.png"]) && image.SequenceEqual(fallback) &&
                cache.Single().Value.SequenceEqual(image), "Chunked preview fallback was truncated or incorrectly cached.");
            Console.WriteLine("UI PASS previewChunkedBody=True fallbackUrl=True");

            var block = new byte[32 * 1024 * 1024];
            for (var i = 0; i < 5; i++) FinalReviewInvoke(window, "CachePreviewImage", $"item{i}", block);
            CoverAssert(!cache.ContainsKey("item0") && cache.ContainsKey("item4") &&
                cache.Values.Sum(v => v.LongLength) <= 128L * 1024 * 1024, "Preview cache ignored its byte budget.");
            for (var i = 0; i < 16; i++) FinalReviewInvoke(window, "CachePreviewImage", $"small{i}", image);
            CoverAssert(cache.Count == 12 && !cache.ContainsKey("item4") && cache.ContainsKey("small15"),
                "Preview cache did not evict in insertion order.");
            Console.WriteLine("UI PASS previewBodyDeadline=True previewCancel=True previewSizeLimit=True previewCacheBounded=True");
        }
        finally { window.Close(); }
    }
}
