using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using UtilitiesApp.Services;

namespace UtilitiesApp.ViewModels
{
    public sealed class ImageFileItem : ObservableObject
    {
        private string _status = "Loading";
        private string _formatName = "";
        private string? _detail;
        private int _width;
        private int _height;
        private int _frameCount;
        private ImageSource? _preview;

        public ImageFileItem(string path)
        {
            Path = path;
            Name = System.IO.Path.GetFileName(path);
        }

        public string Path { get; }

        public string Name { get; }

        public bool IsReadable { get; private set; }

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

        public string FormatName
        {
            get => _formatName;
            private set
            {
                if (SetProperty(ref _formatName, value))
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

        public string Subtitle
        {
            get
            {
                if (Status == "Failed")
                {
                    return string.IsNullOrWhiteSpace(Detail) ? "Could not read this image." : Detail;
                }

                if (string.IsNullOrEmpty(FormatName))
                {
                    return "Reading image...";
                }

                string frames = _frameCount > 1 ? $" · {_frameCount} frames" : "";
                return $"{FormatName} · {_width}×{_height}{frames}";
            }
        }

        public void Apply(ImageProbe probe)
        {
            IsReadable = true;
            FormatName = probe.FormatName;
            _width = probe.Width;
            _height = probe.Height;
            _frameCount = probe.FrameCount;
            Preview = CreatePreview(probe.PreviewPng);
            Detail = null;
            Status = "Ready";
            OnPropertyChanged(nameof(Subtitle));
        }

        private static ImageSource? CreatePreview(byte[]? png)
        {
            if (png == null || png.Length == 0)
            {
                return null;
            }

            using var stream = new MemoryStream(png);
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
