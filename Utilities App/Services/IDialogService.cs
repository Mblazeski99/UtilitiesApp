namespace UtilitiesApp.Services
{
    public interface IDialogService
    {
        string? SelectFolder();

        string[]? SelectFiles(string filter);

        void ShowInformation(string message, string title);

        void ShowError(string message, string title);
    }
}
