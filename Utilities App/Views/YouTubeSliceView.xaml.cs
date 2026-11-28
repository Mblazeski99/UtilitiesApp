using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using UtilitiesApp.ViewModels;

namespace UtilitiesApp.Views
{
    public partial class YouTubeSliceView : UserControl
    {
        private readonly DispatcherTimer _timer;
        private YouTubeSliceViewModel? _model;
        private LibVLC? _libVlc;
        private MediaPlayer? _mediaPlayer;
        private Media? _media;
        private string? _openPath;
        private TimeSpan? _pendingSeek;
        private bool _opened;
        private bool _scrubbing;
        private bool _applyingPosition;
        private bool _closing;
        private bool _reportedError;

        public YouTubeSliceView()
        {
            InitializeComponent();
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _timer.Tick += OnTick;
            DataContextChanged += (_, _) => Attach(DataContext as YouTubeSliceViewModel);
            Loaded += (_, _) =>
            {
                EnsurePlayer();
                Attach(DataContext as YouTubeSliceViewModel);
                OpenPreview(_model?.PreviewPath);
            };
            Unloaded += (_, _) => Detach(releasePlayer: true);
        }

        private void Attach(YouTubeSliceViewModel? model)
        {
            if (ReferenceEquals(_model, model))
            {
                return;
            }

            Detach(releasePlayer: false);
            _model = model;
            if (_model == null)
            {
                return;
            }

            _model.PlaybackRequested += OnPlaybackRequested;
            _model.PropertyChanged += OnModelPropertyChanged;
            OpenPreview(_model.PreviewPath);
        }

        private void Detach(bool releasePlayer)
        {
            _timer.Stop();
            if (_model != null)
            {
                _model.PlaybackRequested -= OnPlaybackRequested;
                _model.PropertyChanged -= OnModelPropertyChanged;
                _model = null;
            }

            if (releasePlayer)
            {
                ReleasePlayer();
            }
        }

        private void EnsurePlayer()
        {
            if (_mediaPlayer != null)
            {
                return;
            }

            _libVlc = new LibVLC("--quiet");
            _mediaPlayer = new MediaPlayer(_libVlc)
            {
                Volume = 100
            };
            _mediaPlayer.Playing += OnPlaying;
            _mediaPlayer.EndReached += OnEndReached;
            _mediaPlayer.EncounteredError += OnEncounteredError;
            _mediaPlayer.LengthChanged += OnLengthChanged;
            Player.MediaPlayer = _mediaPlayer;
        }

        private void ReleasePlayer()
        {
            _closing = true;
            _openPath = null;
            _opened = false;
            _pendingSeek = null;
            _timer.Stop();

            if (_mediaPlayer != null)
            {
                _mediaPlayer.Playing -= OnPlaying;
                _mediaPlayer.EndReached -= OnEndReached;
                _mediaPlayer.EncounteredError -= OnEncounteredError;
                _mediaPlayer.LengthChanged -= OnLengthChanged;
                _mediaPlayer.Stop();
                Player.MediaPlayer = null;
                _mediaPlayer.Dispose();
                _mediaPlayer = null;
            }

            _media?.Dispose();
            _media = null;
            _libVlc?.Dispose();
            _libVlc = null;
            _closing = false;
        }

        private void OnModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(YouTubeSliceViewModel.PreviewPath))
            {
                OpenPreview(_model?.PreviewPath);
            }
            else if (e.PropertyName == nameof(YouTubeSliceViewModel.PositionSeconds) && !_applyingPosition)
            {
                SeekPlayer(TimeSpan.FromSeconds(_model?.PositionSeconds ?? 0));
            }
        }

        private void OpenPreview(string? path)
        {
            if (string.Equals(_openPath, path, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _openPath = path;
            _opened = false;
            _reportedError = false;
            _pendingSeek = _model != null && _model.PositionSeconds > 0
                ? TimeSpan.FromSeconds(_model.PositionSeconds)
                : null;
            StopCurrentMedia();

            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                _openPath = null;
                return;
            }

            if (_libVlc == null || _mediaPlayer == null)
            {
                _openPath = null;
                return;
            }

            _openPath = path;
            _media?.Dispose();
            _media = new Media(_libVlc, path, FromType.FromPath);
            if (!_mediaPlayer.Play(_media))
            {
                ReportFailure("The preview could not be played.");
            }
        }

        private void StopCurrentMedia()
        {
            _timer.Stop();
            if (_mediaPlayer == null)
            {
                return;
            }

            _closing = true;
            _mediaPlayer.Stop();
            _closing = false;
        }

        private void OnPlaying(object? sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(ApplyOpenedState);
        }

        private void OnLengthChanged(object? sender, MediaPlayerLengthChangedEventArgs e)
        {
            if (e.Length <= 0)
            {
                return;
            }

            Dispatcher.BeginInvoke(() => _model?.NotifyDuration(TimeSpan.FromMilliseconds(e.Length)));
        }

        private void OnEndReached(object? sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (_closing || _mediaPlayer == null)
                {
                    return;
                }

                _model?.NotifyPlaybackStopped();
                if (_mediaPlayer.Length > 0)
                {
                    _applyingPosition = true;
                    _model?.NotifyPosition(TimeSpan.FromMilliseconds(_mediaPlayer.Length));
                    _applyingPosition = false;
                }
            });
        }

        private void OnEncounteredError(object? sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(() => ReportFailure("The preview could not be played."));
        }

        private void ApplyOpenedState()
        {
            if (_closing || _mediaPlayer == null)
            {
                return;
            }

            _opened = true;
            if (_mediaPlayer.Length > 0)
            {
                _model?.NotifyDuration(TimeSpan.FromMilliseconds(_mediaPlayer.Length));
            }

            if (_pendingSeek is TimeSpan pending)
            {
                _mediaPlayer.Time = (long)pending.TotalMilliseconds;
                _pendingSeek = null;
            }

            if (_model?.IsPlaying == true)
            {
                _mediaPlayer.SetPause(false);
            }
            else
            {
                _mediaPlayer.SetPause(true);
                _model?.NotifyPlaybackStopped();
            }

            _timer.Start();
        }

        private void ReportFailure(string message)
        {
            if (_closing || _reportedError || string.IsNullOrEmpty(_openPath))
            {
                return;
            }

            _reportedError = true;
            _opened = false;
            _timer.Stop();
            _model?.NotifyPlaybackStopped();
            _model?.ReportPreviewFailed(message);
        }

        private void OnTick(object? sender, EventArgs e)
        {
            if (_scrubbing || _applyingPosition || !_opened || _model == null || _mediaPlayer == null || !_mediaPlayer.IsPlaying)
            {
                return;
            }

            if (_mediaPlayer.Time < 0)
            {
                return;
            }

            _applyingPosition = true;
            _model.NotifyPosition(TimeSpan.FromMilliseconds(_mediaPlayer.Time));
            _applyingPosition = false;
        }

        private void OnDragStarted(object sender, System.Windows.Controls.Primitives.DragStartedEventArgs e)
        {
            _scrubbing = true;
        }

        private void OnDragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
        {
            _scrubbing = false;
            SeekPlayer(TimeSpan.FromSeconds(Seek.Value));
        }

        private void SeekPlayer(TimeSpan position)
        {
            if (position < TimeSpan.Zero)
            {
                position = TimeSpan.Zero;
            }

            if (!_opened || _mediaPlayer == null)
            {
                _pendingSeek = position;
                return;
            }

            if (_mediaPlayer.Length > 0 && position.TotalMilliseconds > _mediaPlayer.Length)
            {
                position = TimeSpan.FromMilliseconds(_mediaPlayer.Length);
            }

            _mediaPlayer.Time = (long)position.TotalMilliseconds;
        }

        private void OnPlaybackRequested(bool play)
        {
            if (_mediaPlayer == null || _media == null)
            {
                return;
            }

            if (play)
            {
                if (_mediaPlayer.State == VLCState.Ended)
                {
                    _mediaPlayer.Stop();
                    _mediaPlayer.Play(_media);
                }
                else if (!_mediaPlayer.IsPlaying)
                {
                    _mediaPlayer.Play();
                }

                _mediaPlayer.SetPause(false);
                _timer.Start();
                return;
            }

            _mediaPlayer.SetPause(true);
        }
    }
}
