using Microsoft.Win32;
using System.Windows;

namespace UtilitiesApp.Services
{
    public sealed class DialogService : IDialogService
    {
        public string? SelectFolder()
        {
            var folderDialog = new OpenFolderDialog();
            return folderDialog.ShowDialog() == true ? folderDialog.FolderName : null;
        }

        public string[]? SelectFiles(string filter)
        {
            var fileDialog = new OpenFileDialog
            {
                Filter = filter,
                Multiselect = true,
                Title = "Add images"
            };
            return fileDialog.ShowDialog() == true ? fileDialog.FileNames : null;
        }

        public void ShowInformation(string message, string title)
        {
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        public void ShowError(string message, string title)
        {
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
