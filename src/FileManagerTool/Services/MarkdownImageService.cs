using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace FileManagerTool.Services
{
    public sealed class MarkdownImageResult
    {
        public BitmapSource Image { get; internal set; }
        public string Error { get; internal set; }
    }

    public sealed class MarkdownImageService : IDisposable
    {
        public const int MaximumBytes = 16 * 1024 * 1024;
        private static readonly SemaphoreSlim Downloads = new SemaphoreSlim(4);
        private static readonly HttpClient DefaultClient = CreateClient();
        private readonly HttpClient _client;
        private readonly object _gate = new object();
        private readonly Dictionary<string, Task<MarkdownImageResult>> _cache = new Dictionary<string, Task<MarkdownImageResult>>(StringComparer.Ordinal);
        private readonly Queue<string> _order = new Queue<string>();
        private CancellationTokenSource _lifetime = new CancellationTokenSource();
        private bool _disposed;
        public event Action ImageLoaded;

        public MarkdownImageService(HttpClient client = null) { _client = client ?? DefaultClient; }
        private static HttpClient CreateClient()
        {
            var client = new HttpClient(new HttpClientHandler { UseCookies = false, AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate, MaxAutomaticRedirections = 5 }) { Timeout = TimeSpan.FromSeconds(20) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("FileManagerTool/0.8.0");
            return client;
        }

        public static Uri Resolve(string destination, string notePath)
        {
            if (string.IsNullOrWhiteSpace(destination)) throw new InvalidDataException("图片地址为空。");
            Uri uri;
            if (Uri.TryCreate(destination, UriKind.Absolute, out uri))
            {
                if (uri.IsFile || uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) return uri;
                throw new InvalidDataException("图片地址仅支持本地文件和 HTTP/HTTPS。");
            }
            if (string.IsNullOrEmpty(notePath)) throw new InvalidDataException("无法确定笔记图片所在的文件夹。");
            string relativePath = Uri.UnescapeDataString(destination).Replace('/', Path.DirectorySeparatorChar);
            return new Uri(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(notePath)), relativePath)));
        }

        public Task<MarkdownImageResult> LoadAsync(string destination, string notePath)
        {
            Uri uri;
            try { uri = Resolve(destination, notePath); }
            catch (Exception exception) { return Task.FromResult(new MarkdownImageResult { Error = exception.Message }); }
            string key = uri.IsFile ? "file:" + uri.LocalPath.ToUpperInvariant() : uri.AbsoluteUri;
            lock (_gate)
            {
                if (_disposed) return Task.FromResult(new MarkdownImageResult { Error = "图片加载已取消。" });
                Task<MarkdownImageResult> existing;
                if (_cache.TryGetValue(key, out existing)) return existing;
                while (_cache.Count >= 16 && _order.Count > 0) _cache.Remove(_order.Dequeue());
                var cancellation = _lifetime.Token;
                var task = Task.Run(async () =>
                {
                    MarkdownImageResult result;
                    try { result = new MarkdownImageResult { Image = await LoadCoreAsync(uri, cancellation).ConfigureAwait(false) }; }
                    catch (OperationCanceledException) { result = new MarkdownImageResult { Error = "图片加载超时或已取消。" }; }
                    catch (Exception exception) { result = new MarkdownImageResult { Error = exception.Message }; }
                    return result;
                });
                _cache[key] = task; _order.Enqueue(key);
                _ = task.ContinueWith(completed => { if (!_disposed && !cancellation.IsCancellationRequested) ImageLoaded?.Invoke(); }, TaskScheduler.Default);
                return task;
            }
        }

        private async Task<BitmapSource> LoadCoreAsync(Uri uri, CancellationToken cancellation)
        {
            await Downloads.WaitAsync(cancellation).ConfigureAwait(false);
            try
            {
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(20));
                    cancellation = timeout.Token;
                    byte[] bytes;
                    if (uri.IsFile)
                    {
                        using (var stream = new FileStream(uri.LocalPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                            bytes = await ReadBoundedAsync(stream, stream.Length, cancellation).ConfigureAwait(false);
                    }
                    else
                    {
                        using (var response = await _client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false))
                        {
                            response.EnsureSuccessStatusCode();
                            using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                                bytes = await ReadBoundedAsync(stream, response.Content.Headers.ContentLength, cancellation).ConfigureAwait(false);
                        }
                    }
                    cancellation.ThrowIfCancellationRequested();
                    return Decode(bytes);
                }
            }
            finally { Downloads.Release(); }
        }

        private static async Task<byte[]> ReadBoundedAsync(Stream stream, long? length, CancellationToken cancellation)
        {
            if (length > MaximumBytes) throw new InvalidDataException("图片文件超过 16 MB。");
            using (var buffer = new MemoryStream())
            using (cancellation.Register(() => stream.Dispose()))
            {
                var block = new byte[32768];
                int read;
                while ((read = await stream.ReadAsync(block, 0, block.Length, cancellation).ConfigureAwait(false)) != 0)
                {
                    if (buffer.Length + read > MaximumBytes) throw new InvalidDataException("图片文件超过 16 MB。");
                    buffer.Write(block, 0, read);
                }
                return buffer.ToArray();
            }
        }

        private static BitmapSource Decode(byte[] bytes)
        {
            using (var stream = new MemoryStream(bytes))
            {
                var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                var frame = decoder.Frames[0];
                int width = frame.PixelWidth, height = frame.PixelHeight;
                if (width <= 0 || height <= 0 || (long)width * height > 100000000) throw new InvalidDataException("图片尺寸过大或无效。");
                stream.Position = 0;
                var image = new BitmapImage();
                image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad;
                if (Math.Max(width, height) > 1200) { if (width >= height) image.DecodePixelWidth = 1200; else image.DecodePixelHeight = 1200; }
                image.StreamSource = stream; image.EndInit(); image.Freeze();
                return image;
            }
        }

        public void Clear()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _lifetime.Cancel(); _lifetime.Dispose(); _lifetime = new CancellationTokenSource();
                _cache.Clear(); _order.Clear();
            }
        }
        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return; _disposed = true; _lifetime.Cancel(); _lifetime.Dispose(); _cache.Clear(); _order.Clear(); ImageLoaded = null;
            }
        }
    }
}
