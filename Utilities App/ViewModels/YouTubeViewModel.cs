using System.Collections.ObjectModel;
using System.Windows.Input;
using UtilitiesApp.Services;

namespace UtilitiesApp.ViewModels
{
    public sealed class YouTubeViewModel : ObservableObject
    {
        private readonly ObservableCollection<YouTubeFeature> _features = [];
        private YouTubeFeature? _selectedFeature;

        public YouTubeViewModel(
            YouTubeDownloader downloader,
            YouTubeThumbnailDownloader thumbnailDownloader,
            IDialogService dialogService)
        {
            SelectFeatureCommand = new RelayCommand(SelectFeature);

            var mp3 = new YouTubeFeature(
                "To MP3",
                "Turn YouTube songs into MP3 files.",
                new YouTubeMp3ViewModel(downloader, dialogService));
            var slice = new YouTubeFeature(
                "Slice",
                "Preview a video and save chosen sections as MP3 files.",
                new YouTubeSliceViewModel(downloader, dialogService));
            var thumbnail = new YouTubeFeature(
                "Thumbnail",
                "Save the best thumbnail from a YouTube video.",
                new YouTubeThumbnailViewModel(thumbnailDownloader, dialogService));
            _features.Add(mp3);
            _features.Add(slice);
            _features.Add(thumbnail);
            SelectFeature(mp3);
        }

        public IReadOnlyList<YouTubeFeature> Features => _features;

        public YouTubeFeature? SelectedFeature
        {
            get => _selectedFeature;
            private set
            {
                if (SetProperty(ref _selectedFeature, value))
                {
                    OnPropertyChanged(nameof(SelectedViewModel));
                    OnPropertyChanged(nameof(SelectedDescription));
                }
            }
        }

        public object? SelectedViewModel => _selectedFeature?.ViewModel;

        public string SelectedDescription => _selectedFeature?.Description ?? "";

        public ICommand SelectFeatureCommand { get; }

        private void SelectFeature(object? parameter)
        {
            if (parameter is not YouTubeFeature feature || feature.IsSelected)
            {
                return;
            }

            foreach (YouTubeFeature item in _features)
            {
                item.IsSelected = item == feature;
            }

            SelectedFeature = feature;
        }
    }
}
