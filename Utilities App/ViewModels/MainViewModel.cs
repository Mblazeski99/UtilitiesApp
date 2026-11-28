using System.Collections.ObjectModel;
using System.Windows.Input;
using UtilitiesApp.Services;

namespace UtilitiesApp.ViewModels
{
    public sealed class MainViewModel : ObservableObject
    {
        private readonly ObservableCollection<NavigationItem> _navigationItems = [];
        private bool _isMenuExpanded = true;
        private string _currentTitle = "";
        private string _currentDescription = "";
        private string _currentGlyph = "";
        private object? _currentViewModel;

        public MainViewModel(
            FileRenamer fileRenamer,
            IDialogService dialogService,
            YouTubeDownloader youTubeDownloader,
            YouTubeThumbnailDownloader thumbnailDownloader,
            ImageConverter imageConverter)
        {
            ToggleMenuCommand = new RelayCommand(ToggleMenu);
            NavigateCommand = new RelayCommand(Navigate);

            var renamer = new NavigationItem(
                "Renamer",
                "Number and rename every file in a folder.",
                "\uE8AC",
                new RenamerViewModel(fileRenamer, dialogService));
            var images = new NavigationItem(
                "Image converter",
                "Convert images between common formats.",
                "\uE91B",
                new ImageConverterViewModel(imageConverter, dialogService));
            var youtube = new NavigationItem(
                "YouTube",
                "Download audio, thumbnails, or sliced clips.",
                "\uE714",
                new YouTubeViewModel(youTubeDownloader, thumbnailDownloader, dialogService));
            _navigationItems.Add(renamer);
            _navigationItems.Add(images);
            _navigationItems.Add(youtube);
            Navigate(renamer);
        }

        public bool IsMenuExpanded
        {
            get => _isMenuExpanded;
            private set => SetProperty(ref _isMenuExpanded, value);
        }

        public string CurrentTitle
        {
            get => _currentTitle;
            private set => SetProperty(ref _currentTitle, value);
        }

        public string CurrentDescription
        {
            get => _currentDescription;
            private set => SetProperty(ref _currentDescription, value);
        }

        public string CurrentGlyph
        {
            get => _currentGlyph;
            private set => SetProperty(ref _currentGlyph, value);
        }

        public object? CurrentViewModel
        {
            get => _currentViewModel;
            private set => SetProperty(ref _currentViewModel, value);
        }

        public IReadOnlyList<NavigationItem> NavigationItems => _navigationItems;

        public ICommand ToggleMenuCommand { get; }

        public ICommand NavigateCommand { get; }

        private void ToggleMenu()
        {
            IsMenuExpanded = !IsMenuExpanded;
        }

        private void Navigate(object? parameter)
        {
            if (parameter is not NavigationItem item)
            {
                return;
            }

            foreach (NavigationItem navigationItem in _navigationItems)
            {
                navigationItem.IsSelected = navigationItem == item;
            }

            CurrentTitle = item.Title;
            CurrentDescription = item.Description;
            CurrentGlyph = item.Glyph;
            CurrentViewModel = item.ViewModel;
        }
    }
}
