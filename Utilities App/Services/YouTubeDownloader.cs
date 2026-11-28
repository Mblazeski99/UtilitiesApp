using System.Diagnostics;
using System.IO;
using YoutubeDLSharp;
using YoutubeDLSharp.Metadata;
using YoutubeDLSharp.Options;

namespace UtilitiesApp.Services
{
    public sealed class YouTubeDownloadResult
    {
        private YouTubeDownloadResult(bool success, string? filePath, string? error)
        {
            Success = success;
            FilePath = filePath;
            Error = error;
        }

        public bool Success { get; }

        public string? FilePath { get; }

        public string? Error { get; }

        public static YouTubeDownloadResult Succeeded(string? filePath) => new(true, filePath, null);

        public static YouTubeDownloadResult Failed(string error) => new(false, null, error);
    }

    public sealed class YouTubeChapter
    {
        public YouTubeChapter(string title, TimeSpan start, TimeSpan end)
        {
            Title = title;
            Start = start;
            End = end;
        }

        public string Title { get; }

        public TimeSpan Start { get; }

        public TimeSpan End { get; }
    }

    public sealed class YouTubeVideoInfo
    {
        public YouTubeVideoInfo(string videoId, string title, TimeSpan? duration, IReadOnlyList<YouTubeChapter> chapters)
        {
            VideoId = videoId;
            Title = title;
            Duration = duration;
            Chapters = chapters;
        }

        public string VideoId { get; }

        public string Title { get; }

        public TimeSpan? Duration { get; }

        public IReadOnlyList<YouTubeChapter> Chapters { get; }
    }

    public sealed class YouTubeLookupResult
    {
        private YouTubeLookupResult(bool success, YouTubeVideoInfo? info, string? error)
        {
            Success = success;
            Info = info;
            Error = error;
        }

        public bool Success { get; }

        public YouTubeVideoInfo? Info { get; }

        public string? Error { get; }

        public static YouTubeLookupResult Succeeded(YouTubeVideoInfo info) => new(true, info, null);

        public static YouTubeLookupResult Failed(string error) => new(false, null, error);
    }

    public sealed class YouTubeDownloader
    {
        private readonly SemaphoreSlim _setupLock = new(1, 1);
        private readonly string _toolsDirectory;

        public YouTubeDownloader()
        {
            _toolsDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "UtilitiesApp",
                "tools");
        }

        public async Task EnsureToolsAsync(IProgress<string>? status, CancellationToken cancellationToken)
        {
            await _setupLock.WaitAsync(cancellationToken);
            try
            {
                Directory.CreateDirectory(_toolsDirectory);
                AddToolsToPath();
                if (ToolsExist())
                {
                    return;
                }

                status?.Report("Downloading converter. This only happens once.");
                Utils.TimeoutSeconds = 60 * 15;
                await Utils.DownloadBinaries(skipExisting: true, directoryPath: _toolsDirectory, downloadJSRuntime: true);
                if (!ToolsExist())
                {
                    throw new InvalidOperationException("The converter files could not be downloaded.");
                }

                AddToolsToPath();
            }
            catch (InvalidOperationException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "Could not prepare the converter. Check your internet connection and try again."
                    + Environment.NewLine
                    + ex.Message,
                    ex);
            }
            finally
            {
                _setupLock.Release();
            }
        }

        public async Task<YouTubeDownloadResult> DownloadMp3Async(
            string url,
            string outputFolder,
            IProgress<DownloadProgress>? progress,
            CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(outputFolder);
            AddToolsToPath();

            var downloader = new YoutubeDL
            {
                YoutubeDLPath = YtDlpPath,
                FFmpegPath = FfmpegPath,
                OutputFolder = outputFolder,
                OutputFileTemplate = "%(title)s.%(ext)s",
                OverwriteFiles = true,
                IgnoreDownloadErrors = false
            };

            try
            {
                RunResult<string> result = await downloader.RunAudioDownload(
                    url,
                    AudioConversionFormat.Mp3,
                    cancellationToken,
                    progress,
                    overrideOptions: new OptionSet
                    {
                        AudioQuality = 0,
                        WindowsFilenames = true,
                        EmbedMetadata = true,
                        JsRuntimes = $"deno:{DenoPath}"
                    });

                if (!result.Success)
                {
                    return YouTubeDownloadResult.Failed(Summarize(result.ErrorOutput));
                }

                return YouTubeDownloadResult.Succeeded(result.Data);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return YouTubeDownloadResult.Failed(ex.Message);
            }
        }

        public async Task<YouTubeLookupResult> FetchVideoAsync(string url, CancellationToken cancellationToken)
        {
            AddToolsToPath();
            YoutubeDL downloader = CreateDownloader(Path.GetTempPath(), "%(title)s.%(ext)s");

            try
            {
                RunResult<VideoData> result = await downloader.RunVideoDataFetch(
                    url,
                    cancellationToken,
                    flat: false,
                    fetchComments: false,
                    overrideOptions: CommonOptions());

                if (!result.Success || result.Data == null)
                {
                    return YouTubeLookupResult.Failed(Summarize(result.ErrorOutput));
                }

                if (result.Data.IsLive == true)
                {
                    return YouTubeLookupResult.Failed("Live videos can't be sliced.");
                }

                string videoId = string.IsNullOrWhiteSpace(result.Data.ID) ? "" : result.Data.ID;
                string title = string.IsNullOrWhiteSpace(result.Data.Title) ? videoId : result.Data.Title.Trim();
                TimeSpan? duration = result.Data.Duration is > 0
                    ? TimeSpan.FromSeconds(result.Data.Duration.Value)
                    : null;
                return YouTubeLookupResult.Succeeded(
                    new YouTubeVideoInfo(videoId, title, duration, ReadChapters(result.Data, duration)));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return YouTubeLookupResult.Failed(ex.Message);
            }
        }

        public async Task<YouTubeDownloadResult> DownloadPreviewAsync(
            string url,
            string videoId,
            IProgress<DownloadProgress>? progress,
            IProgress<string>? status,
            CancellationToken cancellationToken)
        {
            AddToolsToPath();
            string root = PreviewDirectory();
            Directory.CreateDirectory(root);
            string finalPath = Path.Combine(root, videoId + ".mp4");
            if (File.Exists(finalPath) && new FileInfo(finalPath).Length > 0)
            {
                status?.Report("Using saved preview.");
                return YouTubeDownloadResult.Succeeded(finalPath);
            }

            string partial = Path.Combine(root, videoId + ".partial");
            try
            {
                if (Directory.Exists(partial))
                {
                    Directory.Delete(partial, recursive: true);
                }
            }
            catch (IOException)
            {
                return YouTubeDownloadResult.Failed("The previous preview is still in use. Try again in a moment.");
            }

            Directory.CreateDirectory(partial);
            YoutubeDL downloader = CreateDownloader(partial, "preview.%(ext)s");

            try
            {
                RunResult<string> result = await downloader.RunVideoDownload(
                    url,
                    "bv*[height<=360][vcodec^=avc1]+ba[acodec^=mp4a]/b[height<=360][ext=mp4]/bv*[height<=360]+ba/b[height<=480]/w",
                    DownloadMergeFormat.Mp4,
                    VideoRecodeFormat.None,
                    cancellationToken,
                    progress,
                    output: null,
                    overrideOptions: CommonOptions());

                string? produced = FindProduced(partial, result.Data);
                if (!result.Success || produced == null)
                {
                    return YouTubeDownloadResult.Failed(Summarize(result.ErrorOutput));
                }

                if (produced.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(produced, finalPath, overwrite: true);
                }
                else
                {
                    status?.Report("Preparing preview...");
                    if (!await RunFfmpegAsync(produced, finalPath, cancellationToken))
                    {
                        return YouTubeDownloadResult.Failed("Could not prepare the preview.");
                    }
                }

                return File.Exists(finalPath)
                    ? YouTubeDownloadResult.Succeeded(finalPath)
                    : YouTubeDownloadResult.Failed("Could not prepare the preview.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return YouTubeDownloadResult.Failed(ex.Message);
            }
            finally
            {
                try
                {
                    if (Directory.Exists(partial))
                    {
                        Directory.Delete(partial, recursive: true);
                    }
                }
                catch (IOException)
                {
                }
            }
        }

        public async Task<YouTubeDownloadResult> DownloadSectionAsync(
            string url,
            string outputFolder,
            string fileNameWithoutExtension,
            TimeSpan start,
            TimeSpan end,
            IProgress<DownloadProgress>? progress,
            CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(outputFolder);
            AddToolsToPath();
            string temporary = Path.Combine(Path.GetTempPath(), "UtilitiesApp", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temporary);
            YoutubeDL downloader = CreateDownloader(temporary, "clip.%(ext)s");
            string range = $"*{FormatTimestamp(start)}-{FormatTimestamp(end)}";

            try
            {
                RunResult<string> result = await downloader.RunAudioDownload(
                    url,
                    AudioConversionFormat.Mp3,
                    cancellationToken,
                    progress,
                    output: null,
                    overrideOptions: new OptionSet
                    {
                        AudioQuality = 0,
                        WindowsFilenames = true,
                        EmbedMetadata = true,
                        NoPlaylist = true,
                        ForceKeyframesAtCuts = true,
                        DownloadSections = new MultiValue<string>(new[] { range }),
                        JsRuntimes = $"deno:{DenoPath}"
                    });

                string? produced = Directory
                    .EnumerateFiles(temporary, "*.mp3", SearchOption.AllDirectories)
                    .FirstOrDefault();
                if (!result.Success || produced == null)
                {
                    return YouTubeDownloadResult.Failed(Summarize(result.ErrorOutput));
                }

                string destination = UniquePath(outputFolder, fileNameWithoutExtension);
                File.Move(produced, destination);
                return YouTubeDownloadResult.Succeeded(destination);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return YouTubeDownloadResult.Failed(ex.Message);
            }
            finally
            {
                try
                {
                    if (Directory.Exists(temporary))
                    {
                        Directory.Delete(temporary, recursive: true);
                    }
                }
                catch (IOException)
                {
                }
            }
        }

        private YoutubeDL CreateDownloader(string outputFolder, string template)
        {
            return new YoutubeDL
            {
                YoutubeDLPath = YtDlpPath,
                FFmpegPath = FfmpegPath,
                OutputFolder = outputFolder,
                OutputFileTemplate = template,
                OverwriteFiles = true,
                IgnoreDownloadErrors = false
            };
        }

        private OptionSet CommonOptions()
        {
            return new OptionSet
            {
                WindowsFilenames = true,
                NoPlaylist = true,
                JsRuntimes = $"deno:{DenoPath}"
            };
        }

        private async Task<bool> RunFfmpegAsync(string source, string destination, CancellationToken cancellationToken)
        {
            var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = FfmpegPath,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };
            process.StartInfo.ArgumentList.Add("-y");
            process.StartInfo.ArgumentList.Add("-i");
            process.StartInfo.ArgumentList.Add(source);
            process.StartInfo.ArgumentList.Add("-c:v");
            process.StartInfo.ArgumentList.Add("libx264");
            process.StartInfo.ArgumentList.Add("-preset");
            process.StartInfo.ArgumentList.Add("veryfast");
            process.StartInfo.ArgumentList.Add("-crf");
            process.StartInfo.ArgumentList.Add("28");
            process.StartInfo.ArgumentList.Add("-pix_fmt");
            process.StartInfo.ArgumentList.Add("yuv420p");
            process.StartInfo.ArgumentList.Add("-c:a");
            process.StartInfo.ArgumentList.Add("aac");
            process.StartInfo.ArgumentList.Add("-b:a");
            process.StartInfo.ArgumentList.Add("128k");
            process.StartInfo.ArgumentList.Add("-movflags");
            process.StartInfo.ArgumentList.Add("+faststart");
            process.StartInfo.ArgumentList.Add(destination);

            try
            {
                if (!process.Start())
                {
                    return false;
                }

                Task<string> stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
                Task<string> stderr = process.StandardError.ReadToEndAsync(cancellationToken);
                await Task.WhenAll(stdout, stderr, process.WaitForExitAsync(cancellationToken));
                return process.ExitCode == 0 && File.Exists(destination) && new FileInfo(destination).Length > 0;
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }

                throw;
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                return false;
            }
            finally
            {
                process.Dispose();
            }
        }

        private static string? FindProduced(string folder, string? reportedPath)
        {
            if (!string.IsNullOrWhiteSpace(reportedPath) && File.Exists(reportedPath))
            {
                return reportedPath;
            }

            return Directory
                .EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                .FirstOrDefault(path =>
                    !path.EndsWith(".part", StringComparison.OrdinalIgnoreCase)
                    && !path.EndsWith(".ytdl", StringComparison.OrdinalIgnoreCase)
                    && !path.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
        }

        private static IReadOnlyList<YouTubeChapter> ReadChapters(VideoData data, TimeSpan? duration)
        {
            if (data.Chapters == null || data.Chapters.Length == 0)
            {
                return [];
            }

            var chapters = new List<YouTubeChapter>();
            for (int i = 0; i < data.Chapters.Length; i++)
            {
                ChapterData chapter = data.Chapters[i];
                if (chapter.StartTime == null)
                {
                    continue;
                }

                float start = chapter.StartTime.Value;
                float end = chapter.EndTime
                    ?? (i + 1 < data.Chapters.Length
                        ? data.Chapters[i + 1].StartTime ?? start
                        : (float)(duration?.TotalSeconds ?? start));
                if (end <= start)
                {
                    continue;
                }

                string title = string.IsNullOrWhiteSpace(chapter.Title)
                    ? $"Chapter {chapters.Count + 1}"
                    : chapter.Title.Trim();
                chapters.Add(new YouTubeChapter(title, TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end)));
            }

            return chapters;
        }

        private static string FormatTimestamp(TimeSpan time)
        {
            if (time < TimeSpan.Zero)
            {
                time = TimeSpan.Zero;
            }

            return $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}.{time.Milliseconds:000}";
        }

        private static string UniquePath(string folder, string baseName)
        {
            string path = Path.Combine(folder, baseName + ".mp3");
            int suffix = 2;
            while (File.Exists(path))
            {
                path = Path.Combine(folder, $"{baseName} ({suffix}).mp3");
                suffix++;
            }

            return path;
        }

        public static string SanitizeFileName(string value, string fallback)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            var builder = new System.Text.StringBuilder(value.Length);
            foreach (char character in value)
            {
                builder.Append(invalid.Contains(character) || char.IsControl(character) ? ' ' : character);
            }

            string cleaned = string.Join(
                " ",
                builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
            cleaned = cleaned.Trim().TrimEnd('.');
            if (cleaned.Length > 60)
            {
                cleaned = cleaned[..60].TrimEnd();
            }

            return string.IsNullOrWhiteSpace(cleaned) ? fallback : cleaned;
        }

        public static void ClearPreviewCache()
        {
            string directory = PreviewCacheDirectory();
            if (!Directory.Exists(directory))
            {
                return;
            }

            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    Directory.Delete(directory, recursive: true);
                    return;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (attempt == 4)
                    {
                        return;
                    }

                    Thread.Sleep(100);
                }
            }
        }

        private string PreviewDirectory() => PreviewCacheDirectory();

        private static string PreviewCacheDirectory()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "UtilitiesApp",
                "previews");
        }

        private string YtDlpPath => Path.Combine(_toolsDirectory, "yt-dlp.exe");

        private string FfmpegPath => Path.Combine(_toolsDirectory, "ffmpeg.exe");

        private string DenoPath => Path.Combine(_toolsDirectory, "deno.exe");

        private bool ToolsExist()
        {
            return File.Exists(YtDlpPath) && File.Exists(FfmpegPath) && File.Exists(DenoPath);
        }

        private void AddToolsToPath()
        {
            string current = Environment.GetEnvironmentVariable("PATH") ?? "";
            bool alreadyPresent = current
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                .Any(entry => string.Equals(
                    entry.Trim().TrimEnd('\\'),
                    _toolsDirectory.TrimEnd('\\'),
                    StringComparison.OrdinalIgnoreCase));

            if (alreadyPresent)
            {
                return;
            }

            Environment.SetEnvironmentVariable("PATH", _toolsDirectory + Path.PathSeparator + current);
        }

        private static string Summarize(IEnumerable<string>? lines)
        {
            if (lines == null)
            {
                return "The download failed.";
            }

            string message = string.Join(
                Environment.NewLine,
                lines.Where(line => !string.IsNullOrWhiteSpace(line)).TakeLast(8));

            return string.IsNullOrWhiteSpace(message) ? "The download failed." : message;
        }
    }
}
