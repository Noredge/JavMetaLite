namespace JavMetaLite.Core.Services;

public sealed record ValidatedLocalImage(byte[] Bytes, int Width, int Height);

public static class ArtworkLocationHelper
{
    public const long MaximumLocalImageBytes = 100L * 1024 * 1024;

    public static bool IsSupported(string? location) =>
        TryGetLocalPath(location, out _) || TryGetRemoteUri(location, out _);

    public static string Normalize(string? location)
    {
        if (TryGetLocalPath(location, out var localPath))
        {
            return localPath;
        }

        return TryGetRemoteUri(location, out var remoteUri)
            ? remoteUri.AbsoluteUri
            : string.Empty;
    }

    public static bool TryGetLocalPath(string? location, out string path)
    {
        path = string.Empty;
        if (string.IsNullOrWhiteSpace(location))
        {
            return false;
        }

        var value = location.Trim();
        try
        {
            if (Path.IsPathFullyQualified(value))
            {
                path = Path.GetFullPath(value);
                return true;
            }

            if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.IsFile)
            {
                path = Path.GetFullPath(uri.LocalPath);
                return true;
            }
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        return false;
    }

    public static bool TryGetRemoteUri(string? location, out Uri uri)
    {
        uri = null!;
        if (!Uri.TryCreate(location?.Trim(), UriKind.Absolute, out var candidate) ||
            (candidate.Scheme != Uri.UriSchemeHttp && candidate.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        uri = candidate;
        return true;
    }

    public static async Task<byte[]> ReadLocalImageAsync(
        string location,
        IArtworkImageProcessor imageProcessor,
        CancellationToken cancellationToken = default) =>
        (await ReadLocalImageWithDimensionsAsync(location, imageProcessor, cancellationToken)).Bytes;

    public static async Task<ValidatedLocalImage> ReadLocalImageWithDimensionsAsync(
        string location,
        IArtworkImageProcessor imageProcessor,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetLocalPath(location, out var path))
        {
            throw new InvalidDataException("不是有效的本地图片路径。");
        }

        FileSystemPathSemantics.ValidateUnambiguousPath(path);
        var fileInfo = new FileInfo(path);
        if (!fileInfo.Exists)
        {
            throw new FileNotFoundException("本地图片不存在。", path);
        }

        if (fileInfo.Length == 0 || fileInfo.Length > MaximumLocalImageBytes)
        {
            throw new InvalidDataException(
                $"本地图片大小无效，最大允许 {MaximumLocalImageBytes} 字节。");
        }

        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        var bytes = await ReadBoundedImageAsync(input, cancellationToken);
        var dimensions = imageProcessor.GetDimensions(bytes);
        cancellationToken.ThrowIfCancellationRequested();
        return new ValidatedLocalImage(bytes, dimensions.Width, dimensions.Height);
    }

    // ResponseHeadersRead ends HttpClient's timeout at the headers. The same
    // deadline and byte limit must cover both preview and final image bodies.
    internal static async Task<byte[]> DownloadCandidateAsync(HttpClient client, string candidate,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(client.Timeout == Timeout.InfiniteTimeSpan ? TimeSpan.FromSeconds(45) : client.Timeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, candidate);
            if (Uri.TryCreate(candidate, UriKind.Absolute, out var uri) &&
                (uri.Host.EndsWith(".dmm.co.jp", StringComparison.OrdinalIgnoreCase) ||
                 uri.Host.EndsWith(".dmm.com", StringComparison.OrdinalIgnoreCase)))
                request.Headers.Referrer = new Uri("https://www.dmm.co.jp/");

            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (!string.IsNullOrWhiteSpace(mediaType) &&
                !mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) &&
                !mediaType.Equals("application/octet-stream", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("图片地址没有返回图片。");
            if (response.Content.Headers.ContentLength > MaximumLocalImageBytes)
                throw new InvalidDataException("Image exceeds the encoded byte limit.");
            await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
            var bytes = await ReadBoundedImageAsync(stream, deadline.Token).ConfigureAwait(false);
            deadline.Token.ThrowIfCancellationRequested();
            if (bytes.Length < 128)
                throw new InvalidDataException("下载到的图片太小，可能是网站错误页面。");
            return bytes;
        }
        catch (OperationCanceledException error) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IOException("Image response exceeded the download deadline.", error);
        }
    }

    internal static async Task<byte[]> ReadBoundedImageAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            if (output.Length + read > MaximumLocalImageBytes)
                throw new InvalidDataException("Image exceeds the encoded byte limit.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

}
