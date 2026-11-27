using System.IO;

namespace UtilitiesApp.Services
{
    public enum ImageOutputFormat
    {
        Jpeg,
        Png,
        Webp,
        Gif,
        Bmp,
        Tiff,
        Ico
    }

    public sealed class ImageFormatChoice
    {
        public ImageFormatChoice(ImageOutputFormat format, string name, string extension, bool supportsQuality)
        {
            Format = format;
            Name = name;
            Extension = extension;
            SupportsQuality = supportsQuality;
            Label = $"{name} ({extension})";
        }

        public ImageOutputFormat Format { get; }

        public string Name { get; }

        public string Extension { get; }

        public string Label { get; }

        public bool SupportsQuality { get; }
    }

    public static class ImageFormats
    {
        private static readonly HashSet<string> InputExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".jpe", ".jfif",
            ".png", ".webp", ".gif", ".bmp", ".dib",
            ".tif", ".tiff", ".ico", ".heic", ".heif", ".avif"
        };

        public static IReadOnlyList<ImageFormatChoice> Output { get; } =
        [
            new(ImageOutputFormat.Jpeg, "JPEG", ".jpg", true),
            new(ImageOutputFormat.Png, "PNG", ".png", false),
            new(ImageOutputFormat.Webp, "WebP", ".webp", true),
            new(ImageOutputFormat.Gif, "GIF", ".gif", false),
            new(ImageOutputFormat.Bmp, "BMP", ".bmp", false),
            new(ImageOutputFormat.Tiff, "TIFF", ".tiff", false),
            new(ImageOutputFormat.Ico, "ICO", ".ico", false)
        ];

        public static string FileFilter { get; } =
            "Images|" + string.Join(";", InputExtensions.Select(extension => "*" + extension)) + "|All files|*.*";

        public static bool IsSupportedInput(string path)
        {
            return InputExtensions.Contains(Path.GetExtension(path));
        }

        public static ImageFormatChoice Get(ImageOutputFormat format)
        {
            return Output.First(choice => choice.Format == format);
        }
    }
}
