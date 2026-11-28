using System.Collections.ObjectModel;
using System.Windows.Input;
using UtilitiesApp.Services;
using YoutubeDLSharp;

namespace UtilitiesApp.ViewModels
{
    public sealed class YouTubeSliceViewModel : ObservableObject
    {
        private const string DialogTitle = "YouTube slice";
        private static readonly TimeSpan MinimumSection = TimeSpan.FromSeconds(0.5);

        private readonly YouTubeDownloader _downloader;
        private readonly IDialogService _dialogService;
        private readonly ObservableCollection<YouTubeSliceSection> _sections = [];
        private IReadOnlyList<YouTubeChapter> _chapters = [];
        private string _linkText = "";
        private string _startText = "";
        private string _endText = "";
        private string _title = "";
        private string _videoId = "";
        private string _loadedUrl = "";
        private string? _previewPath;
        private string _status = "Load a video, then mark the sections you want.";
        private bool _isBusy;
        private bool _isPlaying;
        private double _positionSeconds;
        private double _durationSeconds;

        public YouTubeSliceViewModel(YouTubeDownloader downloader, IDialogService dialogService)
        {
            _downloader = downloader;
            _dialogService = dialogService;
            _sections.CollectionChanged += (_, _) =>
            {
                OnPropertyChanged(nameof(HasSections));
                OnPropertyChanged(nameof(SectionCountText));
                CommandManager.InvalidateRequerySuggested();
            };

            LoadCommand = new RelayCommand(_ => Load(), _ => !IsBusy);
            TogglePlayCommand = new RelayCommand(_ => TogglePlay(), _ => HasPreview);
            SkipCommand = new RelayCommand(Skip, _ => HasPreview);
            SetStartCommand = new RelayCommand(_ => SetStart(), _ => HasPreview);
            SetEndCommand = new RelayCommand(_ => SetEnd(), _ => HasPreview);
            AddSectionCommand = new RelayCommand(_ => AddSection(), _ => !IsBusy && HasVideo);
            RemoveSectionCommand = new RelayCommand(Remove, _ => !IsBusy && HasSections);
            UseChaptersCommand = new RelayCommand(_ => UseChapters(), _ => !IsBusy && HasChapters);
            JumpCommand = new RelayCommand(Jump, _ => HasPreview);
            DownloadCommand = new RelayCommand(_ => Download(), _ => !IsBusy && HasSections);
        }

        public event Action<bool>? PlaybackRequested;

        public string LinkText
        {
            get => _linkText;
            set => SetProperty(ref _linkText, value);
        }

        public string StartText
        {
            get => _startText;
            set => SetProperty(ref _startText, value);
        }

        public string EndText
        {
            get => _endText;
            set => SetProperty(ref _endText, value);
        }

        public string Title
        {
            get => _title;
            private set
            {
                if (SetProperty(ref _title, value))
                {
                    OnPropertyChanged(nameof(HasVideo));
                }
            }
        }

        public string? PreviewPath
        {
            get => _previewPath;
            private set
            {
                if (SetProperty(ref _previewPath, value))
                {
                    OnPropertyChanged(nameof(HasPreview));
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public string Status
        {
            get => _status;
            private set => SetProperty(ref _status, value);
        }

        public bool IsBusy
        {
            get => _isBusy;
            private set
            {
                if (SetProperty(ref _isBusy, value))
                {
                    OnPropertyChanged(nameof(CanEdit));
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public bool IsPlaying
        {
            get => _isPlaying;
            private set
            {
                if (SetProperty(ref _isPlaying, value))
                {
                    OnPropertyChanged(nameof(PlayLabel));
                }
            }
        }

        public double PositionSeconds
        {
            get => _positionSeconds;
            set => NotifyPosition(TimeSpan.FromSeconds(value));
        }

        public double DurationSeconds
        {
            get => _durationSeconds;
            private set
            {
                if (SetProperty(ref _durationSeconds, value))
                {
                    OnPropertyChanged(nameof(ClockText));
                }
            }
        }

        public string ClockText =>
            $"{SliceTime.Format(TimeSpan.FromSeconds(_positionSeconds))} / {SliceTime.Format(TimeSpan.FromSeconds(_durationSeconds))}";

        public string PlayLabel => _isPlaying ? "Pause" : "Play";

        public bool HasPreview => !string.IsNullOrEmpty(_previewPath);

        public bool HasVideo => !string.IsNullOrEmpty(_videoId);

        public bool HasChapters => _chapters.Count > 0;

        public bool HasSections => _sections.Count > 0;

        public bool CanEdit => !IsBusy;

        public string SectionCountText => _sections.Count == 1 ? "1 section" : $"{_sections.Count} sections";

        public IReadOnlyList<YouTubeSliceSection> Sections => _sections;

        public ICommand LoadCommand { get; }

        public ICommand TogglePlayCommand { get; }

        public ICommand SkipCommand { get; }

        public ICommand SetStartCommand { get; }

        public ICommand SetEndCommand { get; }

        public ICommand AddSectionCommand { get; }

        public ICommand RemoveSectionCommand { get; }

        public ICommand UseChaptersCommand { get; }

        public ICommand JumpCommand { get; }

        public ICommand DownloadCommand { get; }

        public void NotifyPosition(TimeSpan position)
        {
            double seconds = Math.Max(0, position.TotalSeconds);
            if (Math.Abs(seconds - _positionSeconds) < 0.01)
            {
                return;
            }

            _positionSeconds = seconds;
            OnPropertyChanged(nameof(PositionSeconds));
            OnPropertyChanged(nameof(ClockText));
        }

        public void NotifyDuration(TimeSpan duration)
        {
            if (duration.TotalSeconds <= 0)
            {
                return;
            }

            DurationSeconds = duration.TotalSeconds;
        }

        public void NotifyPlaybackStopped()
        {
            IsPlaying = false;
        }

        public void ReportPreviewFailed(string message)
        {
            Status = "Could not play that preview.";
            _dialogService.ShowError(
                string.IsNullOrWhiteSpace(message)
                    ? "The preview downloaded, but it could not be played."
                    : "The preview downloaded, but it could not be played."
                        + Environment.NewLine
                        + Environment.NewLine
                        + message,
                DialogTitle);
        }

        private async void Load()
        {
            if (IsBusy)
            {
                return;
            }

            string text = LinkText.Trim();
            if (string.IsNullOrWhiteSpace(text))
            {
                _dialogService.ShowError("Paste a YouTube link first.", DialogTitle);
                return;
            }

            if (YouTubeLinks.ContainsPlaylist(text) && YouTubeLinks.Extract(text).Count == 0)
            {
                _dialogService.ShowError("Paste a video link. Playlists are not supported.", DialogTitle);
                return;
            }

            IReadOnlyList<string> links = YouTubeLinks.Extract(text);
            if (links.Count == 0)
            {
                _dialogService.ShowError("That text does not contain a YouTube link.", DialogTitle);
                return;
            }

            if (links.Count > 1)
            {
                _dialogService.ShowError("Paste one video link.", DialogTitle);
                return;
            }

            string url = links[0];
            string? videoId = YouTubeLinks.TryGetVideoId(url);
            if (videoId == null)
            {
                _dialogService.ShowError("Paste a video link. Playlists are not supported.", DialogTitle);
                return;
            }

            StopPlayback();
            IsBusy = true;
            Status = "Loading video...";
            await Task.Yield();

            try
            {
                await _downloader.EnsureToolsAsync(
                    new Progress<string>(message => Status = message),
                    CancellationToken.None);

                bool sameVideo = string.Equals(videoId, _videoId, StringComparison.Ordinal);
                if (!sameVideo)
                {
                    ResetVideo();
                }

                YouTubeLookupResult lookup = await _downloader.FetchVideoAsync(url, CancellationToken.None);
                if (!lookup.Success || lookup.Info == null)
                {
                    Status = "Could not load that video.";
                    _dialogService.ShowError(lookup.Error ?? "Could not load that video.", DialogTitle);
                    return;
                }

                _loadedUrl = url;
                _videoId = string.IsNullOrWhiteSpace(lookup.Info.VideoId) ? videoId : lookup.Info.VideoId;
                Title = string.IsNullOrWhiteSpace(lookup.Info.Title) ? _videoId : lookup.Info.Title;
                _chapters = lookup.Info.Chapters;
                OnPropertyChanged(nameof(HasChapters));
                OnPropertyChanged(nameof(HasVideo));
                if (lookup.Info.Duration is TimeSpan duration && duration.TotalSeconds > 0)
                {
                    DurationSeconds = duration.TotalSeconds;
                }

                Status = "Downloading preview...";
                var progress = new Progress<DownloadProgress>(update => Status = DescribePreview(update));
                YouTubeDownloadResult preview = await _downloader.DownloadPreviewAsync(
                    url,
                    _videoId,
                    progress,
                    new Progress<string>(message => Status = message),
                    CancellationToken.None);
                if (!preview.Success || string.IsNullOrEmpty(preview.FilePath))
                {
                    Status = "Preview failed. You can still type section times.";
                    _dialogService.ShowError(
                        preview.Error ?? "Could not download the preview.",
                        DialogTitle);
                    return;
                }

                PreviewPath = preview.FilePath;
                Status = _chapters.Count > 0
                    ? "Preview ready. Mark sections, or use the video chapters."
                    : "Preview ready. Mark a start and end, then add the section.";
            }
            catch (Exception ex)
            {
                Status = "Could not load that video.";
                _dialogService.ShowError(ex.Message, DialogTitle);
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async void Download()
        {
            if (IsBusy || _sections.Count == 0 || string.IsNullOrEmpty(_loadedUrl))
            {
                return;
            }

            List<YouTubeSliceSection> pending = _sections.Where(section => section.Status != "Done").ToList();
            if (pending.Count == 0)
            {
                _dialogService.ShowInformation("Those sections are already saved.", DialogTitle);
                return;
            }

            foreach (YouTubeSliceSection section in pending)
            {
                string? error = Validate(section, section.Name);
                if (error != null)
                {
                    _dialogService.ShowError(error, DialogTitle);
                    return;
                }
            }

            string? folder = _dialogService.SelectFolder();
            if (folder == null)
            {
                return;
            }

            StopPlayback();
            IsBusy = true;
            Status = "Preparing converter...";
            await Task.Yield();
            int succeeded = 0;
            int failed = 0;
            string? firstError = null;

            try
            {
                await _downloader.EnsureToolsAsync(
                    new Progress<string>(message => Status = message),
                    CancellationToken.None);

                for (int i = 0; i < pending.Count; i++)
                {
                    YouTubeSliceSection section = pending[i];
                    if (!section.TryGetRange(out TimeSpan start, out TimeSpan end))
                    {
                        section.Status = "Failed";
                        failed++;
                        firstError ??= "A section has an invalid time.";
                        continue;
                    }

                    section.Status = "Downloading";
                    Status = $"Saving section {i + 1} of {pending.Count}";
                    string fileName = YouTubeDownloader.SanitizeFileName(Title, "video")
                        + " - "
                        + YouTubeDownloader.SanitizeFileName(section.Name, $"Section {i + 1}");
                    var progress = new Progress<DownloadProgress>(update =>
                    {
                        section.Status = DescribeSection(update);
                        Status = $"Section {i + 1} of {pending.Count}: {section.Status}";
                    });

                    YouTubeDownloadResult result = await _downloader.DownloadSectionAsync(
                        _loadedUrl,
                        folder,
                        fileName,
                        start,
                        end,
                        progress,
                        CancellationToken.None);
                    if (result.Success)
                    {
                        section.Status = "Done";
                        succeeded++;
                    }
                    else
                    {
                        section.Status = "Failed";
                        failed++;
                        firstError ??= result.Error;
                    }
                }
            }
            catch (Exception ex)
            {
                foreach (YouTubeSliceSection section in pending.Where(item => item.Status is not ("Done" or "Failed")))
                {
                    section.Status = "Failed";
                }

                _dialogService.ShowError(ex.Message, DialogTitle);
                return;
            }
            finally
            {
                IsBusy = false;
            }

            if (failed == 0)
            {
                Status = succeeded == 1 ? "Saved 1 MP3 file." : $"Saved {succeeded} MP3 files.";
                _dialogService.ShowInformation(
                    $"Saved {succeeded} MP3 file{(succeeded == 1 ? "" : "s")} to:{Environment.NewLine}{folder}",
                    DialogTitle);
                return;
            }

            Status = $"Saved {succeeded}. {failed} failed.";
            string details = string.IsNullOrWhiteSpace(firstError) ? "" : Environment.NewLine + Environment.NewLine + firstError;
            _dialogService.ShowError(
                $"Saved {succeeded} file{(succeeded == 1 ? "" : "s")}. {failed} section{(failed == 1 ? "" : "s")} could not be saved.{details}",
                DialogTitle);
        }

        private void ResetVideo()
        {
            PreviewPath = null;
            _sections.Clear();
            _chapters = [];
            StartText = "";
            EndText = "";
            Title = "";
            _videoId = "";
            _loadedUrl = "";
            _positionSeconds = 0;
            DurationSeconds = 0;
            OnPropertyChanged(nameof(PositionSeconds));
            OnPropertyChanged(nameof(ClockText));
            OnPropertyChanged(nameof(HasChapters));
            OnPropertyChanged(nameof(HasVideo));
        }

        private void TogglePlay()
        {
            if (!HasPreview)
            {
                return;
            }

            IsPlaying = !IsPlaying;
            PlaybackRequested?.Invoke(IsPlaying);
        }

        private void Skip(object? parameter)
        {
            if (!double.TryParse(parameter as string, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double delta))
            {
                return;
            }

            double max = DurationSeconds > 0 ? DurationSeconds : PositionSeconds;
            NotifyPosition(TimeSpan.FromSeconds(Math.Clamp(PositionSeconds + delta, 0, max)));
        }

        private void SetStart()
        {
            StartText = SliceTime.Format(TimeSpan.FromSeconds(PositionSeconds));
        }

        private void SetEnd()
        {
            EndText = SliceTime.Format(TimeSpan.FromSeconds(PositionSeconds));
        }

        private void AddSection()
        {
            if (!HasVideo)
            {
                _dialogService.ShowError("Load a video first.", DialogTitle);
                return;
            }

            string? error = DescribeRange(StartText, EndText, out TimeSpan start, out TimeSpan end);
            if (error != null)
            {
                _dialogService.ShowError(error, DialogTitle);
                return;
            }

            _sections.Add(new YouTubeSliceSection($"Section {_sections.Count + 1}", start, end));
            Status = _sections.Count == 1 ? "Added 1 section." : $"Added {_sections.Count} sections.";
        }

        private void Remove(object? parameter)
        {
            if (parameter is not YouTubeSliceSection section)
            {
                return;
            }

            _sections.Remove(section);
            Status = "Removed 1 section.";
        }

        private void UseChapters()
        {
            int added = 0;
            foreach (YouTubeChapter chapter in _chapters)
            {
                if (_sections.Any(section => section.Matches(chapter.Start, chapter.End)))
                {
                    continue;
                }

                string name = string.IsNullOrWhiteSpace(chapter.Title)
                    ? $"Chapter {_sections.Count + 1}"
                    : chapter.Title.Trim();
                _sections.Add(new YouTubeSliceSection(name, chapter.Start, chapter.End));
                added++;
            }

            Status = added == 0
                ? "Those chapters are already in the list."
                : added == 1 ? "Added 1 chapter." : $"Added {added} chapters.";
        }

        private void Jump(object? parameter)
        {
            if (parameter is not YouTubeSliceSection section || !section.TryGetRange(out TimeSpan start, out _))
            {
                return;
            }

            NotifyPosition(start);
        }

        private void StopPlayback()
        {
            if (!IsPlaying)
            {
                return;
            }

            IsPlaying = false;
            PlaybackRequested?.Invoke(false);
        }

        private string? Validate(YouTubeSliceSection section, string name)
        {
            string? error = DescribeRange(section.StartText, section.EndText, out _, out _);
            if (error != null)
            {
                string label = string.IsNullOrWhiteSpace(name) ? "A section" : $"\"{name.Trim()}\"";
                return $"{label} has an invalid time. {error}";
            }

            return null;
        }

        private string? DescribeRange(string startText, string endText, out TimeSpan start, out TimeSpan end)
        {
            start = default;
            end = default;
            if (!SliceTime.TryParse(startText, out start) || !SliceTime.TryParse(endText, out end))
            {
                return "Enter a start and end, like 1:23.5.";
            }

            if (end <= start)
            {
                return "The end must be after the start.";
            }

            if (end - start < MinimumSection)
            {
                return "A section needs to be at least half a second.";
            }

            if (DurationSeconds > 1 && end.TotalSeconds > DurationSeconds + 0.5)
            {
                return "That section ends after the video.";
            }

            return null;
        }

        private static string DescribePreview(DownloadProgress progress)
        {
            return progress.State switch
            {
                DownloadState.Downloading when progress.Progress > 0 => $"Downloading preview {progress.Progress:P0}",
                DownloadState.PostProcessing => "Preparing preview...",
                _ => "Downloading preview..."
            };
        }

        private static string DescribeSection(DownloadProgress progress)
        {
            return progress.State switch
            {
                DownloadState.PreProcessing => "Starting",
                DownloadState.Downloading when progress.Progress > 0 => $"Downloading {progress.Progress:P0}",
                DownloadState.Downloading => "Downloading",
                DownloadState.PostProcessing => "Converting",
                DownloadState.Error => "Failed",
                _ => "Working"
            };
        }
    }
}
