using System.Globalization;

namespace UtilitiesApp.ViewModels
{
    public sealed class YouTubeSliceSection : ObservableObject
    {
        private string _name;
        private string _startText;
        private string _endText;
        private string _status;

        public YouTubeSliceSection(string name, TimeSpan start, TimeSpan end)
        {
            _name = name;
            _startText = SliceTime.Format(start);
            _endText = SliceTime.Format(end);
            _status = "Ready";
        }

        public string Name
        {
            get => _name;
            set
            {
                if (SetProperty(ref _name, value))
                {
                    Touch();
                }
            }
        }

        public string StartText
        {
            get => _startText;
            set
            {
                if (SetProperty(ref _startText, value))
                {
                    Touch();
                }
            }
        }

        public string EndText
        {
            get => _endText;
            set
            {
                if (SetProperty(ref _endText, value))
                {
                    Touch();
                }
            }
        }

        public string Status
        {
            get => _status;
            set => SetProperty(ref _status, value);
        }

        public bool TryGetRange(out TimeSpan start, out TimeSpan end)
        {
            start = default;
            end = default;
            return SliceTime.TryParse(StartText, out start) && SliceTime.TryParse(EndText, out end);
        }

        public bool Matches(TimeSpan start, TimeSpan end)
        {
            if (!TryGetRange(out TimeSpan currentStart, out TimeSpan currentEnd))
            {
                return false;
            }

            return Math.Abs((currentStart - start).TotalSeconds) < 0.2
                && Math.Abs((currentEnd - end).TotalSeconds) < 0.2;
        }

        private void Touch()
        {
            if (_status is "Done" or "Failed")
            {
                Status = "Ready";
            }
        }
    }

    public static class SliceTime
    {
        public static string Format(TimeSpan time)
        {
            if (time < TimeSpan.Zero)
            {
                time = TimeSpan.Zero;
            }

            long tenths = (long)Math.Round(time.TotalSeconds * 10, MidpointRounding.AwayFromZero);
            long seconds = tenths / 10;
            int fraction = (int)(tenths % 10);
            int hours = (int)(seconds / 3600);
            int minutes = (int)(seconds % 3600 / 60);
            int secs = (int)(seconds % 60);
            if (hours > 0)
            {
                return $"{hours}:{minutes:00}:{secs:00}.{fraction}";
            }

            return $"{minutes}:{secs:00}.{fraction}";
        }

        public static bool TryParse(string? text, out TimeSpan time)
        {
            time = default;
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            string[] parts = text.Trim().Replace(',', '.').Split(':');
            if (parts.Length is < 1 or > 3)
            {
                return false;
            }

            if (!double.TryParse(parts[^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) || seconds < 0)
            {
                return false;
            }

            int minutes = 0;
            int hours = 0;
            if (parts.Length >= 2
                && (!int.TryParse(parts[^2], NumberStyles.None, CultureInfo.InvariantCulture, out minutes) || minutes < 0))
            {
                return false;
            }

            if (parts.Length == 3
                && (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out hours) || hours < 0))
            {
                return false;
            }

            if (parts.Length > 1 && seconds >= 60)
            {
                return false;
            }

            if (parts.Length == 3 && minutes >= 60)
            {
                return false;
            }

            time = TimeSpan.FromHours(hours) + TimeSpan.FromMinutes(minutes) + TimeSpan.FromSeconds(seconds);
            return true;
        }
    }
}
