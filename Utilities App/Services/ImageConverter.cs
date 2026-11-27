using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SkiaSharp;

namespace UtilitiesApp.Services
{
    public sealed class ImageProbe
    {
        public ImageProbe(string formatName, int width, int height, int frameCount, byte[]? previewPng)
        {
            FormatName = formatName;
            Width = width;
            Height = height;
            FrameCount = frameCount;
            PreviewPng = previewPng;
        }

        public string FormatName { get; }

        public int Width { get; }

        public int Height { get; }

        public int FrameCount { get; }

        public byte[]? PreviewPng { get; }
    }

    public sealed class ImageConversionResult
    {
        private ImageConversionResult(bool success, string? filePath, string? error)
        {
            Success = success;
            FilePath = filePath;
            Error = error;
        }

        public bool Success { get; }

        public string? FilePath { get; }

        public string? Error { get; }

        public static ImageConversionResult Succeeded(string filePath) => new(true, filePath, null);

        public static ImageConversionResult Failed(string error) => new(false, null, error);
    }

    public sealed class ImageConverter
    {
        private const int PreviewEdge = 192;
        private const int IconEdge = 256;
        private const long MaxPixels = 80_000_000;

        public Task<ImageProbe?> ProbeAsync(string path, CancellationToken cancellationToken)
        {
            return Task.Run(() => Probe(path, cancellationToken), cancellationToken);
        }

        public Task<ImageConversionResult> ConvertAsync(
            string path,
            string outputFolder,
            ImageOutputFormat format,
            int quality,
            CancellationToken cancellationToken)
        {
            return Task.Run(() => Convert(path, outputFolder, format, quality, cancellationToken), cancellationToken);
        }

        private static ImageProbe? Probe(string path, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DecodedImage? decoded = Decode(path);
            if (decoded == null)
            {
                return null;
            }

            using SKBitmap bitmap = decoded.Bitmap;
            byte[]? preview = CreatePreview(bitmap);
            return new ImageProbe(decoded.FormatName, bitmap.Width, bitmap.Height, decoded.FrameCount, preview);
        }

        private static ImageConversionResult Convert(
            string path,
            string outputFolder,
            ImageOutputFormat format,
            int quality,
            CancellationToken cancellationToken)
        {
            string? tempPath = null;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                quality = Math.Clamp(quality, 1, 100);
                Directory.CreateDirectory(outputFolder);
                ImageFormatChoice choice = ImageFormats.Get(format);
                string outputPath = NextAvailablePath(
                    outputFolder,
                    Path.GetFileNameWithoutExtension(path) + choice.Extension,
                    path);
                tempPath = outputPath + ".part";

                DecodedImage? decoded = Decode(path);
                if (decoded == null)
                {
                    return ImageConversionResult.Failed("That image type is not supported.");
                }

                using SKBitmap bitmap = Prepare(decoded.Bitmap, format);
                Save(bitmap, tempPath, format, quality);
                File.Move(tempPath, outputPath);
                tempPath = null;
                return ImageConversionResult.Succeeded(outputPath);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return ImageConversionResult.Failed(Describe(ex));
            }
            finally
            {
                if (tempPath != null)
                {
                    TryDelete(tempPath);
                }
            }
        }

        private static DecodedImage? Decode(string path)
        {
            DecodedImage? decoded = TryDecodeWithSkia(path) ?? TryDecodeWithWindowsImaging(path);
            if (decoded == null)
            {
                return null;
            }

            EnsureSize(decoded.Bitmap.Width, decoded.Bitmap.Height);
            return decoded;
        }

        private static DecodedImage? TryDecodeWithSkia(string path)
        {
            try
            {
                using SKCodec? codec = SKCodec.Create(path);
                if (codec == null)
                {
                    return null;
                }

                SKImageInfo info = codec.Info;
                if (info.Width <= 0 || info.Height <= 0)
                {
                    return null;
                }

                EnsureSize(info.Width, info.Height);
                SKBitmap? bitmap = SKBitmap.Decode(codec);
                if (bitmap == null)
                {
                    return null;
                }

                bitmap = Orient(bitmap, codec.EncodedOrigin);
                string formatName = NameOf(codec.EncodedFormat);
                if (formatName == "Image")
                {
                    formatName = FormatFromExtension(path);
                }

                return new DecodedImage(bitmap, formatName, Math.Max(1, codec.FrameCount));
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static DecodedImage? TryDecodeWithWindowsImaging(string path)
        {
            if (Application.Current?.Dispatcher == null)
            {
                return null;
            }

            try
            {
                return RunOnUi(() => DecodeWithWindowsImaging(path));
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static DecodedImage? DecodeWithWindowsImaging(string path)
        {
            using FileStream stream = File.OpenRead(path);
            BitmapDecoder decoder = BitmapDecoder.Create(
                stream,
                BitmapCreateOptions.IgnoreColorProfile,
                BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0)
            {
                return null;
            }

            BitmapFrame frame = decoder.Frames[0];
            var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            int width = converted.PixelWidth;
            int height = converted.PixelHeight;
            if (width <= 0 || height <= 0)
            {
                return null;
            }

            EnsureSize(width, height);
            int stride = width * 4;
            byte[] pixels = new byte[stride * height];
            converted.CopyPixels(pixels, stride, 0);
            var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            CopyInto(bitmap, pixels, stride);
            bitmap = Orient(bitmap, ReadOrigin(frame));
            return new DecodedImage(bitmap, FormatFromExtension(path), decoder.Frames.Count);
        }

        private static SKEncodedOrigin ReadOrigin(BitmapFrame frame)
        {
            if (frame.Metadata is not BitmapMetadata metadata)
            {
                return SKEncodedOrigin.TopLeft;
            }

            try
            {
                if (!metadata.ContainsQuery("System.Photo.Orientation"))
                {
                    return SKEncodedOrigin.TopLeft;
                }

                object? value = metadata.GetQuery("System.Photo.Orientation");
                return value switch
                {
                    ushort orientation => OriginFromExif(orientation),
                    short orientation => OriginFromExif((ushort)orientation),
                    int orientation => OriginFromExif((ushort)orientation),
                    _ => SKEncodedOrigin.TopLeft
                };
            }
            catch (Exception)
            {
                return SKEncodedOrigin.TopLeft;
            }
        }

        private static SKEncodedOrigin OriginFromExif(ushort orientation)
        {
            return orientation switch
            {
                2 => SKEncodedOrigin.TopRight,
                3 => SKEncodedOrigin.BottomRight,
                4 => SKEncodedOrigin.BottomLeft,
                5 => SKEncodedOrigin.LeftTop,
                6 => SKEncodedOrigin.RightTop,
                7 => SKEncodedOrigin.RightBottom,
                8 => SKEncodedOrigin.LeftBottom,
                _ => SKEncodedOrigin.TopLeft
            };
        }

        private static SKBitmap Prepare(SKBitmap bitmap, ImageOutputFormat format)
        {
            if (format == ImageOutputFormat.Ico && (bitmap.Width > IconEdge || bitmap.Height > IconEdge))
            {
                return ResizeMax(bitmap, IconEdge);
            }

            return bitmap;
        }

        private static void Save(SKBitmap bitmap, string path, ImageOutputFormat format, int quality)
        {
            using SKBitmap normalized = Normalize(bitmap, format);
            if (format is ImageOutputFormat.Tiff or ImageOutputFormat.Bmp or ImageOutputFormat.Gif)
            {
                SaveWithWindowsImaging(normalized, path, format);
                return;
            }

            if (format == ImageOutputFormat.Ico)
            {
                SaveIco(normalized, path);
                return;
            }

            using SKData? data = Encode(normalized, format, quality);
            if (data == null)
            {
                throw new InvalidOperationException("Could not convert this image.");
            }

            using FileStream stream = File.Create(path);
            data.SaveTo(stream);
        }

        private static SKBitmap Normalize(SKBitmap source, ImageOutputFormat format)
        {
            bool opaque = format is ImageOutputFormat.Jpeg or ImageOutputFormat.Bmp or ImageOutputFormat.Gif;
            var result = new SKBitmap(source.Width, source.Height, SKColorType.Bgra8888, opaque ? SKAlphaType.Opaque : SKAlphaType.Unpremul);
            using var canvas = new SKCanvas(result);
            canvas.Clear(opaque ? SKColors.White : SKColors.Transparent);
            canvas.DrawBitmap(source, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None), null);
            return result;
        }

        private static SKData? Encode(SKBitmap bitmap, ImageOutputFormat format, int quality)
        {
            if (format == ImageOutputFormat.Webp)
            {
                using SKPixmap? pixmap = bitmap.PeekPixels();
                if (pixmap == null)
                {
                    return null;
                }

                var options = quality >= 100
                    ? new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossless, 100)
                    : new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossy, quality);
                return SKWebpEncoder.Encode(pixmap, options);
            }

            using SKImage image = SKImage.FromBitmap(bitmap);
            return image.Encode(ToSkiaFormat(format), quality);
        }

        private static void SaveWithWindowsImaging(SKBitmap bitmap, string path, ImageOutputFormat format)
        {
            byte[] packed = CopyPacked(bitmap);
            int width = bitmap.Width;
            int height = bitmap.Height;
            RunOnUi(() =>
            {
                BitmapSource source = BitmapSource.Create(
                    width,
                    height,
                    96,
                    96,
                    PixelFormats.Bgra32,
                    null,
                    packed,
                    width * 4);
                if (format == ImageOutputFormat.Gif)
                {
                    source = new FormatConvertedBitmap(source, PixelFormats.Indexed8, BitmapPalettes.Halftone256, 0);
                }

                BitmapEncoder encoder = format switch
                {
                    ImageOutputFormat.Bmp => new BmpBitmapEncoder(),
                    ImageOutputFormat.Gif => new GifBitmapEncoder(),
                    ImageOutputFormat.Tiff => new TiffBitmapEncoder { Compression = TiffCompressOption.Zip },
                    _ => throw new InvalidOperationException("That image type is not supported.")
                };
                encoder.Frames.Add(BitmapFrame.Create(source));
                using FileStream stream = File.Create(path);
                encoder.Save(stream);
            });
        }

        private static void RunOnUi(Action action)
        {
            RunOnUi(() =>
            {
                action();
                return true;
            });
        }

        private static T RunOnUi<T>(Func<T> action)
        {
            Dispatcher? dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null || dispatcher.CheckAccess())
            {
                return action();
            }

            return dispatcher.Invoke(action);
        }

        private static void SaveIco(SKBitmap bitmap, string path)
        {
            using SKImage image = SKImage.FromBitmap(bitmap);
            using SKData? png = image.Encode(SKEncodedImageFormat.Png, 100);
            if (png == null)
            {
                throw new InvalidOperationException("Could not convert this image.");
            }

            byte[] pngBytes = png.ToArray();
            using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            using var writer = new BinaryWriter(stream);
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)1);
            writer.Write(bitmap.Width >= IconEdge ? (byte)0 : (byte)bitmap.Width);
            writer.Write(bitmap.Height >= IconEdge ? (byte)0 : (byte)bitmap.Height);
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(pngBytes.Length);
            writer.Write(22);
            writer.Write(pngBytes);
        }

        private static byte[]? CreatePreview(SKBitmap bitmap)
        {
            SKBitmap? preview = null;
            try
            {
                int edge = Math.Max(bitmap.Width, bitmap.Height);
                SKBitmap source = bitmap;
                if (edge > PreviewEdge)
                {
                    preview = ResizeMax(Clone(bitmap), PreviewEdge);
                    source = preview;
                }

                using SKImage image = SKImage.FromBitmap(source);
                using SKData? data = image.Encode(SKEncodedImageFormat.Png, 100);
                return data?.ToArray();
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                preview?.Dispose();
            }
        }

        private static SKBitmap Clone(SKBitmap source)
        {
            var copy = new SKBitmap(source.Width, source.Height, source.ColorType, source.AlphaType);
            using var canvas = new SKCanvas(copy);
            canvas.DrawBitmap(source, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None), null);
            return copy;
        }

        private static SKBitmap ResizeMax(SKBitmap bitmap, int edge)
        {
            double scale = edge / (double)Math.Max(bitmap.Width, bitmap.Height);
            int width = Math.Max(1, (int)Math.Round(bitmap.Width * scale));
            int height = Math.Max(1, (int)Math.Round(bitmap.Height * scale));
            SKBitmap? resized = bitmap.Resize(
                new SKImageInfo(width, height, bitmap.ColorType, bitmap.AlphaType),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
            bitmap.Dispose();
            return resized ?? throw new InvalidOperationException("Could not convert this image.");
        }

        private static SKBitmap Orient(SKBitmap source, SKEncodedOrigin origin)
        {
            if (origin is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default)
            {
                return source;
            }

            bool quarterTurn = origin is SKEncodedOrigin.LeftTop
                or SKEncodedOrigin.RightTop
                or SKEncodedOrigin.RightBottom
                or SKEncodedOrigin.LeftBottom;
            int width = quarterTurn ? source.Height : source.Width;
            int height = quarterTurn ? source.Width : source.Height;
            var result = new SKBitmap(width, height, source.ColorType, source.AlphaType);
            using var canvas = new SKCanvas(result);
            switch (origin)
            {
                case SKEncodedOrigin.TopRight:
                    canvas.Translate(width, 0);
                    canvas.Scale(-1, 1);
                    break;
                case SKEncodedOrigin.BottomRight:
                    canvas.RotateDegrees(180, width / 2f, height / 2f);
                    break;
                case SKEncodedOrigin.BottomLeft:
                    canvas.Translate(0, height);
                    canvas.Scale(1, -1);
                    break;
                case SKEncodedOrigin.RightTop:
                    canvas.Translate(width, 0);
                    canvas.RotateDegrees(90);
                    break;
                case SKEncodedOrigin.LeftBottom:
                    canvas.Translate(0, height);
                    canvas.RotateDegrees(270);
                    break;
                case SKEncodedOrigin.LeftTop:
                    canvas.Translate(width, 0);
                    canvas.RotateDegrees(90);
                    canvas.Scale(-1, 1);
                    break;
                case SKEncodedOrigin.RightBottom:
                    canvas.Translate(0, height);
                    canvas.RotateDegrees(270);
                    canvas.Scale(-1, 1);
                    break;
            }

            canvas.DrawBitmap(source, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None), null);
            source.Dispose();
            return result;
        }

        private static SKEncodedImageFormat ToSkiaFormat(ImageOutputFormat format)
        {
            return format switch
            {
                ImageOutputFormat.Jpeg => SKEncodedImageFormat.Jpeg,
                ImageOutputFormat.Png => SKEncodedImageFormat.Png,
                ImageOutputFormat.Webp => SKEncodedImageFormat.Webp,
                ImageOutputFormat.Gif => SKEncodedImageFormat.Gif,
                ImageOutputFormat.Bmp => SKEncodedImageFormat.Bmp,
                _ => throw new InvalidOperationException("That image type is not supported.")
            };
        }

        private static string NameOf(SKEncodedImageFormat format)
        {
            return format switch
            {
                SKEncodedImageFormat.Jpeg => "JPEG",
                SKEncodedImageFormat.Png => "PNG",
                SKEncodedImageFormat.Webp => "WebP",
                SKEncodedImageFormat.Gif => "GIF",
                SKEncodedImageFormat.Bmp => "BMP",
                SKEncodedImageFormat.Ico => "ICO",
                SKEncodedImageFormat.Heif => "HEIC",
                SKEncodedImageFormat.Avif => "AVIF",
                _ => "Image"
            };
        }

        private static void CopyInto(SKBitmap bitmap, byte[] pixels, int stride)
        {
            IntPtr destination = bitmap.GetPixels();
            if (destination == IntPtr.Zero)
            {
                throw new InvalidOperationException("Could not read this image.");
            }

            if (bitmap.RowBytes == stride)
            {
                Marshal.Copy(pixels, 0, destination, pixels.Length);
                return;
            }

            for (int y = 0; y < bitmap.Height; y++)
            {
                Marshal.Copy(pixels, y * stride, destination + (y * bitmap.RowBytes), stride);
            }
        }

        private static byte[] CopyPacked(SKBitmap bitmap)
        {
            int stride = bitmap.Width * 4;
            byte[] packed = new byte[stride * bitmap.Height];
            IntPtr source = bitmap.GetPixels();
            if (bitmap.RowBytes == stride)
            {
                Marshal.Copy(source, packed, 0, packed.Length);
                return packed;
            }

            for (int y = 0; y < bitmap.Height; y++)
            {
                Marshal.Copy(source + (y * bitmap.RowBytes), packed, y * stride, stride);
            }

            return packed;
        }

        private static void EnsureSize(int width, int height)
        {
            if (width <= 0 || height <= 0 || (long)width * height > MaxPixels)
            {
                throw new InvalidOperationException("That image is too large to convert.");
            }
        }

        private static string NextAvailablePath(string folder, string fileName, string sourcePath)
        {
            string path = Path.Combine(folder, fileName);
            if (IsFree(path, sourcePath))
            {
                return path;
            }

            string baseName = Path.GetFileNameWithoutExtension(fileName);
            string extension = Path.GetExtension(fileName);
            for (int suffix = 2; suffix < 10_000; suffix++)
            {
                path = Path.Combine(folder, $"{baseName} ({suffix}){extension}");
                if (IsFree(path, sourcePath))
                {
                    return path;
                }
            }

            throw new InvalidOperationException("Could not find a free file name in that folder.");
        }

        private static bool IsFree(string path, string sourcePath)
        {
            return !string.Equals(Path.GetFullPath(path), Path.GetFullPath(sourcePath), StringComparison.OrdinalIgnoreCase)
                && !File.Exists(path);
        }

        private static string FormatFromExtension(string path)
        {
            return Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".jpg" or ".jpeg" or ".jpe" or ".jfif" => "JPEG",
                ".png" => "PNG",
                ".webp" => "WebP",
                ".gif" => "GIF",
                ".bmp" or ".dib" => "BMP",
                ".tif" or ".tiff" => "TIFF",
                ".ico" => "ICO",
                ".heic" or ".heif" => "HEIC",
                ".avif" => "AVIF",
                _ => "Image"
            };
        }

        private static string Describe(Exception exception)
        {
            return exception switch
            {
                InvalidOperationException => exception.Message,
                IOException or UnauthorizedAccessException => "Could not read or write the file.",
                _ => "Could not convert this image."
            };
        }

        private static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        private sealed class DecodedImage : IDisposable
        {
            public DecodedImage(SKBitmap bitmap, string formatName, int frameCount)
            {
                Bitmap = bitmap;
                FormatName = formatName;
                FrameCount = frameCount;
            }

            public SKBitmap Bitmap { get; }

            public string FormatName { get; }

            public int FrameCount { get; }

            public void Dispose()
            {
                Bitmap.Dispose();
            }
        }
    }
}
