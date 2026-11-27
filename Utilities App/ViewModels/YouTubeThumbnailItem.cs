using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace UtilitiesApp.ViewModels
{
    public sealed class YouTubeThumbnailItem : ObservableObject
    {
        private string _title;
        private string _status = "Loading";
        private string? _quality;
        private string? _detail;
        private ImageSource? _preview;
        private byte[]? _bytes;

        public YouTubeThumbnailItem(string url)
        {
            Url = url;
            _title = url;
        }

        public string Url { get; }

        public string Title
        {
            get => _title;
            private set => SetProperty(ref _title, value);
        }

        public string Status
        {
            get => _status;
            set
            {
                if (SetProperty(ref _status, value))
                {
                    OnPropertyChanged(nameof(Subtitle));
                }
            }
        }

        public string? Quality
        {
            get => _quality;
            private set
            {
                if (SetProperty(ref _quality, value))
                {
                    OnPropertyChanged(nameof(Subtitle));
                }
            }
        }

        public string? Detail
        {
            get => _detail;
            set
            {
                if (SetProperty(ref _detail, value))
                {
                    OnPropertyChanged(nameof(Subtitle));
                }
            }
        }

        public ImageSource? Preview
        {
            get => _preview;
            private set => SetProperty(ref _preview, value);
        }

        public byte[]? Bytes => _bytes;

        public string Subtitle
        {
            get
            {
                if (Status == "Failed")
                {
                    return string.IsNullOrWhiteSpace(Detail) ? "Could not load this thumbnail." : Detail;
                }

                if (!string.IsNullOrWhiteSpace(Quality))
                {
                    return Quality;
                }

                return "Fetching thumbnail...";
            }
        }

        public void Apply(string title, byte[] bytes, int width, int height)
        {
            _bytes = bytes;
            Title = string.IsNullOrWhiteSpace(title) ? Url : title;
            Quality = $"{width}×{height}";
            Preview = CreatePreview(bytes);
            Status = "Ready";
        }

        private static ImageSource CreatePreview(byte[] bytes)
        {
            using var stream = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.DecodePixelWidth = 192;
            image.EndInit();
            image.Freeze();
            return image;
        }
    }
}
