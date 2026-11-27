using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using UtilitiesApp.Services;

namespace UtilitiesApp.ViewModels
{
    public sealed class YouTubeThumbnailViewModel : ObservableObject
    {
        private readonly YouTubeThumbnailDownloader _downloader;
        private readonly IDialogService _dialogService;
        private readonly ObservableCollection<YouTubeThumbnailItem> _items = [];
        private string _linkText = "";
        private YouTubeThumbnailItem? _selectedItem;
        private string _status = "Paste a YouTube link to grab its thumbnail.";
        private bool _isBusy;
        private int _loading;

        public YouTubeThumbnailViewModel(YouTubeThumbnailDownloader downloader, IDialogService dialogService)
        {
            _downloader = downloader;
            _dialogService = dialogService;
            _items.CollectionChanged += (_, _) => NotifyCounts();
            AddCommand = new RelayCommand(_ => Add(), _ => !IsBusy);
            RemoveCommand = new RelayCommand(_ => Remove(), _ => !IsBusy && SelectedItem != null);
            SaveCommand = new RelayCommand(_ => Save(), _ => !IsBusy && _items.Any(item => item.Status == "Ready"));
        }

        public string LinkText
        {
            get => _linkText;
            set => SetProperty(ref _linkText, value);
        }

        public YouTubeThumbnailItem? SelectedItem
        {
            get => _selectedItem;
            set
            {
                if (SetProperty(ref _selectedItem, value))
                {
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
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public IReadOnlyList<YouTubeThumbnailItem> Items => _items;

        public bool HasItems => _items.Count > 0;

        public string CountText
        {
            get
            {
                int ready = _items.Count(item => item.Status == "Ready");
                int saved = _items.Count(item => item.Status == "Saved");
                if (ready > 0 && saved > 0)
                {
                    return $"{ready} ready, {saved} saved";
                }

                if (ready > 0)
                {
                    return ready == 1 ? "1 ready" : $"{ready} ready";
                }

                if (saved > 0)
                {
                    return saved == 1 ? "1 saved" : $"{saved} saved";
                }

                return _items.Count == 1 ? "1 link" : $"{_items.Count} links";
            }
        }

        public ICommand AddCommand { get; }

        public ICommand RemoveCommand { get; }

        public ICommand SaveCommand { get; }

        private void Add()
        {
            string text = LinkText.Trim();
            if (string.IsNullOrWhiteSpace(text))
            {
                _dialogService.ShowError("Paste a YouTube link first.", "YouTube thumbnail");
                return;
            }

            IReadOnlyList<string> links = YouTubeLinks.Extract(text);
            bool skippedPlaylist = YouTubeLinks.ContainsPlaylist(text);
            if (links.Count == 0)
            {
                string message = skippedPlaylist
                    ? "Paste a video link. Playlists are not supported."
                    : "That text does not contain a YouTube link.";
                _dialogService.ShowError(message, "YouTube thumbnail");
                return;
            }

            int added = 0;
            foreach (string link in links)
            {
                string? videoId = YouTubeLinks.TryGetVideoId(link);
                bool duplicate = _items.Any(item =>
                    string.Equals(YouTubeLinks.TryGetVideoId(item.Url), videoId, StringComparison.Ordinal));
                if (duplicate)
                {
                    continue;
                }

                var item = new YouTubeThumbnailItem(link);
                _items.Add(item);
                BeginLoad(item);
                added++;
            }

            if (added > 0)
            {
                LinkText = "";
                SelectedItem ??= _items[^1];
                if (skippedPlaylist)
                {
                    Status = $"{Status} Playlists were skipped.";
                }
            }

            if (added == 0)
            {
                Status = skippedPlaylist
                    ? "Those links are already in the list. Playlists were skipped."
                    : "Those links are already in the list.";
            }

            CommandManager.InvalidateRequerySuggested();
        }

        private void Remove()
        {
            if (SelectedItem == null)
            {
                return;
            }

            YouTubeThumbnailItem selected = SelectedItem;
            int index = _items.IndexOf(selected);
            _items.Remove(selected);
            SelectedItem = _items.Count == 0
                ? null
                : _items[Math.Min(index, _items.Count - 1)];
            Status = "Removed 1 link.";
            CommandManager.InvalidateRequerySuggested();
        }

        private async void Save()
        {
            if (IsBusy)
            {
                return;
            }

            List<YouTubeThumbnailItem> pending = _items
                .Where(item => item.Status == "Ready" && item.Bytes != null)
                .ToList();
            if (pending.Count == 0)
            {
                _dialogService.ShowInformation("Those thumbnails are already saved.", "YouTube thumbnail");
                return;
            }

            string? folder = _dialogService.SelectFolder();
            if (folder == null)
            {
                return;
            }

            IsBusy = true;
            Status = pending.Count == 1 ? "Saving 1 thumbnail..." : $"Saving {pending.Count} thumbnails...";
            int saved = 0;
            int failed = 0;
            string? firstError = null;

            try
            {
                foreach (YouTubeThumbnailItem item in pending)
                {
                    try
                    {
                        await Task.Run(() => _downloader.Save(folder, item.Title, item.Bytes!));
                        item.Status = "Saved";
                        saved++;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        item.Status = "Failed";
                        item.Detail = "Could not save this file.";
                        failed++;
                        firstError ??= ex.Message;
                    }
                }
            }
            finally
            {
                IsBusy = false;
                NotifyCounts();
            }

            if (failed == 0)
            {
                Status = saved == 1 ? "Saved 1 thumbnail." : $"Saved {saved} thumbnails.";
                _dialogService.ShowInformation(
                    $"Saved {saved} thumbnail{(saved == 1 ? "" : "s")} to:{Environment.NewLine}{folder}",
                    "YouTube thumbnail");
                return;
            }

            Status = $"Saved {saved}. {failed} failed.";
            string details = string.IsNullOrWhiteSpace(firstError) ? "" : Environment.NewLine + Environment.NewLine + firstError;
            _dialogService.ShowError(
                $"Saved {saved} thumbnail{(saved == 1 ? "" : "s")}. {failed} could not be written.{details}",
                "YouTube thumbnail");
        }

        private void BeginLoad(YouTubeThumbnailItem item)
        {
            _loading++;
            Status = _loading == 1 ? "Loading 1 thumbnail..." : $"Loading {_loading} thumbnails...";
            _ = LoadAsync(item);
        }

        private async Task LoadAsync(YouTubeThumbnailItem item)
        {
            try
            {
                YouTubeThumbnail? thumbnail = await _downloader.FetchAsync(item.Url, CancellationToken.None);
                if (!_items.Contains(item))
                {
                    return;
                }

                if (thumbnail == null)
                {
                    item.Status = "Failed";
                    item.Detail = "No thumbnail found for that video.";
                    return;
                }

                item.Apply(thumbnail.Title, thumbnail.Bytes, thumbnail.Width, thumbnail.Height);
            }
            catch (Exception ex)
            {
                if (_items.Contains(item))
                {
                    item.Status = "Failed";
                    item.Detail = ex is InvalidOperationException
                        ? ex.Message
                        : "Could not download the thumbnail.";
                }
            }
            finally
            {
                EndLoad();
            }
        }

        private void EndLoad()
        {
            _loading = Math.Max(0, _loading - 1);
            if (_loading > 0)
            {
                Status = _loading == 1 ? "Loading 1 thumbnail..." : $"Loading {_loading} thumbnails...";
            }
            else
            {
                int ready = _items.Count(item => item.Status == "Ready");
                int failed = _items.Count(item => item.Status == "Failed");
                Status = DescribeLoaded(ready, failed);
            }

            NotifyCounts();
        }

        private void NotifyCounts()
        {
            OnPropertyChanged(nameof(HasItems));
            OnPropertyChanged(nameof(CountText));
            CommandManager.InvalidateRequerySuggested();
        }

        private static string DescribeLoaded(int ready, int failed)
        {
            if (ready == 0 && failed == 0)
            {
                return "Paste a YouTube link to grab its thumbnail.";
            }

            if (failed == 0)
            {
                return ready == 1 ? "1 thumbnail ready to save." : $"{ready} thumbnails ready to save.";
            }

            if (ready == 0)
            {
                return failed == 1 ? "Could not load 1 thumbnail." : $"Could not load {failed} thumbnails.";
            }

            return $"{ready} ready. {failed} failed.";
        }
    }
}
