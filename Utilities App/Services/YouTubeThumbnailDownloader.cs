using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace UtilitiesApp.Services
{
    public sealed class YouTubeThumbnail
    {
        public YouTubeThumbnail(string videoId, string title, byte[] bytes, int width, int height)
        {
            VideoId = videoId;
            Title = title;
            Bytes = bytes;
            Width = width;
            Height = height;
        }

        public string VideoId { get; }

        public string Title { get; }

        public byte[] Bytes { get; }

        public int Width { get; }

        public int Height { get; }
    }

    public sealed class YouTubeThumbnailDownloader
    {
        private const int MinimumWidth = 300;

        private static readonly HttpClient Http = CreateClient();
        private static readonly string[] Qualities = ["maxresdefault", "sddefault", "hqdefault", "mqdefault"];

        public async Task<YouTubeThumbnail?> FetchAsync(string url, CancellationToken cancellationToken)
        {
            string? videoId = YouTubeLinks.TryGetVideoId(url);
            if (videoId == null)
            {
                return null;
            }

            Task<string?> titleTask = TryGetTitleAsync(videoId, cancellationToken);
            Task<FetchedImage?> imageTask = DownloadBestAsync(videoId, cancellationToken);
            await Task.WhenAll(titleTask, imageTask);

            FetchedImage? image = imageTask.Result;
            if (image == null)
            {
                return null;
            }

            string title = string.IsNullOrWhiteSpace(titleTask.Result) ? videoId : titleTask.Result.Trim();
            return new YouTubeThumbnail(videoId, title, image.Bytes, image.Width, image.Height);
        }

        public string Save(string folder, string title, byte[] bytes)
        {
            Directory.CreateDirectory(folder);
            string baseName = SanitizeFileName(title);
            string path = Path.Combine(folder, baseName + ".jpg");
            int suffix = 2;
            while (File.Exists(path))
            {
                path = Path.Combine(folder, $"{baseName} ({suffix}).jpg");
                suffix++;
            }

            File.WriteAllBytes(path, bytes);
            return path;
        }

        private static async Task<string?> TryGetTitleAsync(string videoId, CancellationToken cancellationToken)
        {
            string watchUrl = Uri.EscapeDataString($"https://www.youtube.com/watch?v={videoId}");
            try
            {
                using HttpResponseMessage response = await Http.GetAsync(
                    $"https://www.youtube.com/oembed?url={watchUrl}&format=json",
                    cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }

                await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using JsonDocument document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
                return document.RootElement.TryGetProperty("title", out JsonElement title)
                    ? title.GetString()
                    : null;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                return null;
            }
        }

        private static async Task<FetchedImage?> DownloadBestAsync(string videoId, CancellationToken cancellationToken)
        {
            bool networkError = false;
            foreach (string quality in Qualities)
            {
                try
                {
                    using HttpResponseMessage response = await Http.GetAsync(
                        $"https://i.ytimg.com/vi/{videoId}/{quality}.jpg",
                        cancellationToken);
                    if (!response.IsSuccessStatusCode)
                    {
                        continue;
                    }

                    byte[] bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
                    if (!TryReadJpegSize(bytes, out int width, out int height) || width < MinimumWidth)
                    {
                        continue;
                    }

                    return new FetchedImage(bytes, width, height);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                {
                    networkError = true;
                }
            }

            if (networkError)
            {
                throw new InvalidOperationException(
                    "Could not reach YouTube. Check your internet connection and try again.");
            }

            return null;
        }

        private static bool TryReadJpegSize(byte[] data, out int width, out int height)
        {
            width = 0;
            height = 0;
            if (data.Length < 4 || data[0] != 0xFF || data[1] != 0xD8)
            {
                return false;
            }

            int index = 2;
            while (index + 8 < data.Length)
            {
                if (data[index] != 0xFF)
                {
                    return false;
                }

                while (index < data.Length && data[index] == 0xFF)
                {
                    index++;
                }

                if (index >= data.Length)
                {
                    return false;
                }

                byte marker = data[index++];
                if (marker is 0xD8 or 0xD9)
                {
                    continue;
                }

                if (marker == 0x01 || marker is >= 0xD0 and <= 0xD7)
                {
                    continue;
                }

                if (index + 1 >= data.Length)
                {
                    return false;
                }

                int length = (data[index] << 8) + data[index + 1];
                if (length < 2 || index + length > data.Length)
                {
                    return false;
                }

                if (marker is 0xC0 or 0xC1 or 0xC2)
                {
                    if (length < 8)
                    {
                        return false;
                    }

                    height = (data[index + 3] << 8) + data[index + 4];
                    width = (data[index + 5] << 8) + data[index + 6];
                    return width > 0 && height > 0;
                }

                index += length;
            }

            return false;
        }

        private static string SanitizeFileName(string title)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            var builder = new StringBuilder(title.Length);
            foreach (char character in title)
            {
                builder.Append(invalid.Contains(character) || char.IsControl(character) ? ' ' : character);
            }

            string cleaned = string.Join(
                " ",
                builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
            cleaned = cleaned.Trim().TrimEnd('.');
            if (cleaned.Length > 100)
            {
                cleaned = cleaned[..100].TrimEnd();
            }

            return string.IsNullOrWhiteSpace(cleaned) ? "thumbnail" : cleaned;
        }

        private static HttpClient CreateClient()
        {
            var client = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(15)
            };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("UtilitiesApp/1.0");
            return client;
        }

        private sealed class FetchedImage
        {
            public FetchedImage(byte[] bytes, int width, int height)
            {
                Bytes = bytes;
                Width = width;
                Height = height;
            }

            public byte[] Bytes { get; }

            public int Width { get; }

            public int Height { get; }
        }
    }
}
