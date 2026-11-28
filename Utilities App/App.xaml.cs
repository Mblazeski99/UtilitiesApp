using System.Windows;
using LibVLCSharp.Shared;
using UtilitiesApp.Services;

namespace UtilitiesApp
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            YouTubeDownloader.ClearPreviewCache();
            Core.Initialize();
            base.OnStartup(e);
        }
    }
}
