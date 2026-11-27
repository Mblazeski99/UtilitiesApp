namespace UtilitiesApp.ViewModels
{
    public sealed class YouTubeFeature : ObservableObject
    {
        private bool _isSelected;

        public YouTubeFeature(string title, string description, object viewModel)
        {
            Title = title;
            Description = description;
            ViewModel = viewModel;
        }

        public string Title { get; }

        public string Description { get; }

        public object ViewModel { get; }

        public bool IsSelected
        {
            get => _isSelected;
            set => SetProperty(ref _isSelected, value);
        }
    }
}
