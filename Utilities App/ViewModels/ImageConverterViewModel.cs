using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using UtilitiesApp.Services;

namespace UtilitiesApp.ViewModels
{
    public sealed class ImageConverterViewModel : ObservableObject
    {
        private readonly ImageConverter _converter;
        private readonly IDialogService _dialogService;
        private readonly ObservableCollection<ImageFileItem> _files = [];
        private ImageFormatChoice _selectedFormat;
        private ImageFileItem? _selectedFile;
        private double _quality = 90;
        private string _status = "Add images, pick a format, then convert.";
        private bool _isBusy;
        private bool _isDragOver;
        private int _loading;

        public ImageConverterViewModel(ImageConverter converter, IDialogService dialogService)
        {
            _converter = converter;
            _dialogService = dialogService;
            _selectedFormat = ImageFormats.Output[0];
            _files.CollectionChanged += (_, _) => NotifyCounts();
            AddCommand = new RelayCommand(_ => Add(), _ => !IsBusy);
            RemoveCommand = new RelayCommand(_ => Remove(), _ => !IsBusy && SelectedFile != null);
            ConvertCommand = new RelayCommand(_ => Convert(), _ => !IsBusy && _files.Any(file => file.IsReadable));
        }

        public IReadOnlyList<ImageFormatChoice> Formats { get; } = ImageFormats.Output;

        public IReadOnlyList<ImageFileItem> Files => _files;

        public ImageFormatChoice SelectedFormat
        {
            get => _selectedFormat;
            set
            {
                if (SetProperty(ref _selectedFormat, value))
                {
                    OnPropertyChanged(nameof(ShowQuality));
                    OnPropertyChanged(nameof(ConvertText));
                }
            }
        }

        public ImageFileItem? SelectedFile
        {
            get => _selectedFile;
            set
            {
                if (SetProperty(ref _selectedFile, value))
                {
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public double Quality
        {
            get => _quality;
            set
            {
                double clamped = Math.Clamp(value, 1, 100);
                if (SetProperty(ref _quality, clamped))
                {
                    OnPropertyChanged(nameof(QualityText));
                }
            }
        }

        public string QualityText => $"{(int)Math.Round(Quality)}";

        public bool ShowQuality => SelectedFormat.SupportsQuality;

        public string ConvertText => $"Convert to {SelectedFormat.Name}";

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

        public bool IsDragOver
        {
            get => _isDragOver;
            set => SetProperty(ref _isDragOver, value);
        }

        public bool HasFiles => _files.Count > 0;

        public string CountText
        {
            get
            {
                int ready = _files.Count(file => file.Status is "Ready" or "Done");
                if (_files.Count == 0)
                {
                    return "";
                }

                if (ready == _files.Count)
                {
                    return ready == 1 ? "1 image" : $"{ready} images";
                }

                return $"{ready} of {_files.Count} ready";
            }
        }

        public ICommand AddCommand { get; }

        public ICommand RemoveCommand { get; }

        public ICommand ConvertCommand { get; }

        public void AddFiles(IEnumerable<string> paths)
        {
            if (IsBusy)
            {
                return;
            }

            int added = 0;
            foreach (string path in Expand(paths))
            {
                string fullPath = Path.GetFullPath(path);
                bool duplicate = _files.Any(file =>
                    string.Equals(file.Path, fullPath, StringComparison.OrdinalIgnoreCase));
                if (duplicate)
                {
                    continue;
                }

                var item = new ImageFileItem(fullPath);
                _files.Add(item);
                BeginProbe(item);
                added++;
            }

            if (added > 0)
            {
                SelectedFile ??= _files[^1];
            }
            else if (paths.Any())
            {
                Status = "No new images were added.";
            }

            CommandManager.InvalidateRequerySuggested();
        }

        private void Add()
        {
            string[]? paths = _dialogService.SelectFiles(ImageFormats.FileFilter);
            if (paths == null || paths.Length == 0)
            {
                return;
            }

            AddFiles(paths);
        }

        private void Remove()
        {
            if (SelectedFile == null)
            {
                return;
            }

            ImageFileItem selected = SelectedFile;
            int index = _files.IndexOf(selected);
            _files.Remove(selected);
            SelectedFile = _files.Count == 0
                ? null
                : _files[Math.Min(index, _files.Count - 1)];
            Status = "Removed 1 image.";
            CommandManager.InvalidateRequerySuggested();
        }

        private async void Convert()
        {
            if (IsBusy)
            {
                return;
            }

            List<ImageFileItem> pending = _files.Where(file => file.IsReadable).ToList();
            if (pending.Count == 0)
            {
                _dialogService.ShowInformation("Add an image that can be read first.", "Image converter");
                return;
            }

            string? folder = _dialogService.SelectFolder();
            if (folder == null)
            {
                return;
            }

            IsBusy = true;
            int saved = 0;
            int failed = 0;
            string? firstError = null;
            ImageOutputFormat format = SelectedFormat.Format;
            int quality = (int)Math.Round(Quality);

            try
            {
                for (int i = 0; i < pending.Count; i++)
                {
                    ImageFileItem item = pending[i];
                    item.Status = "Converting";
                    Status = $"Converting {i + 1} of {pending.Count}";
                    ImageConversionResult result = await _converter.ConvertAsync(
                        item.Path,
                        folder,
                        format,
                        quality,
                        CancellationToken.None);
                    if (result.Success)
                    {
                        item.Status = "Done";
                        item.Detail = null;
                        saved++;
                    }
                    else
                    {
                        item.Status = "Failed";
                        item.Detail = result.Error;
                        failed++;
                        firstError ??= result.Error;
                    }
                }
            }
            catch (Exception ex)
            {
                _dialogService.ShowError(ex.Message, "Image converter");
                return;
            }
            finally
            {
                IsBusy = false;
                NotifyCounts();
            }

            if (failed == 0)
            {
                Status = saved == 1 ? "Saved 1 image." : $"Saved {saved} images.";
                _dialogService.ShowInformation(
                    $"Saved {saved} {SelectedFormat.Name} file{(saved == 1 ? "" : "s")} to:{Environment.NewLine}{folder}",
                    "Image converter");
                return;
            }

            Status = $"Saved {saved}. {failed} failed.";
            string details = string.IsNullOrWhiteSpace(firstError) ? "" : Environment.NewLine + Environment.NewLine + firstError;
            _dialogService.ShowError(
                $"Saved {saved} file{(saved == 1 ? "" : "s")}. {failed} could not be converted.{details}",
                "Image converter");
        }

        private void BeginProbe(ImageFileItem item)
        {
            _loading++;
            Status = _loading == 1 ? "Reading 1 image..." : $"Reading {_loading} images...";
            _ = ProbeAsync(item);
        }

        private async Task ProbeAsync(ImageFileItem item)
        {
            try
            {
                ImageProbe? probe = await Task.Run(() => _converter.ProbeAsync(item.Path, CancellationToken.None));
                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    if (!_files.Contains(item))
                    {
                        return;
                    }

                    if (probe == null)
                    {
                        item.Status = "Failed";
                        item.Detail = "That image type is not supported.";
                        return;
                    }

                    item.Apply(probe);
                });
            }
            catch (Exception)
            {
                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    if (_files.Contains(item))
                    {
                        item.Status = "Failed";
                        item.Detail = "Could not read this image.";
                    }
                });
            }
            finally
            {
                await Application.Current.Dispatcher.InvokeAsync(EndProbe);
            }
        }

        private void EndProbe()
        {
            _loading = Math.Max(0, _loading - 1);
            if (_loading > 0)
            {
                Status = _loading == 1 ? "Reading 1 image..." : $"Reading {_loading} images...";
            }
            else
            {
                int ready = _files.Count(file => file.IsReadable);
                int failed = _files.Count(file => file.Status == "Failed");
                Status = DescribeReady(ready, failed);
            }

            NotifyCounts();
        }

        private void NotifyCounts()
        {
            OnPropertyChanged(nameof(HasFiles));
            OnPropertyChanged(nameof(CountText));
            CommandManager.InvalidateRequerySuggested();
        }

        private static IEnumerable<string> Expand(IEnumerable<string> paths)
        {
            foreach (string path in paths)
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    continue;
                }

                if (Directory.Exists(path))
                {
                    IEnumerable<string> files;
                    try
                    {
                        files = Directory.EnumerateFiles(path);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        continue;
                    }

                    foreach (string file in files)
                    {
                        if (ImageFormats.IsSupportedInput(file))
                        {
                            yield return file;
                        }
                    }

                    continue;
                }

                if (File.Exists(path))
                {
                    yield return path;
                }
            }
        }

        private static string DescribeReady(int ready, int failed)
        {
            if (ready == 0 && failed == 0)
            {
                return "Add images, pick a format, then convert.";
            }

            if (failed == 0)
            {
                return ready == 1 ? "1 image ready to convert." : $"{ready} images ready to convert.";
            }

            if (ready == 0)
            {
                return failed == 1 ? "Could not read 1 image." : $"Could not read {failed} images.";
            }

            return $"{ready} ready. {failed} failed.";
        }
    }
}
