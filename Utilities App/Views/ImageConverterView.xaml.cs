using System.Windows;
using System.Windows.Controls;
using UtilitiesApp.ViewModels;

namespace UtilitiesApp.Views
{
    public partial class ImageConverterView : UserControl
    {
        public ImageConverterView()
        {
            InitializeComponent();
        }

        private void OnDragOver(object sender, DragEventArgs e)
        {
            bool files = e.Data.GetDataPresent(DataFormats.FileDrop);
            e.Effects = files ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
            if (DataContext is ImageConverterViewModel viewModel)
            {
                viewModel.IsDragOver = files;
            }
        }

        private void OnDragLeave(object sender, DragEventArgs e)
        {
            if (sender is not FrameworkElement element)
            {
                return;
            }

            Point position = e.GetPosition(element);
            if (position.X >= 0 && position.Y >= 0 && position.X < element.ActualWidth && position.Y < element.ActualHeight)
            {
                return;
            }

            if (DataContext is ImageConverterViewModel viewModel)
            {
                viewModel.IsDragOver = false;
            }
        }

        private void OnDrop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            if (DataContext is not ImageConverterViewModel viewModel)
            {
                return;
            }

            viewModel.IsDragOver = false;
            if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
            {
                viewModel.AddFiles(paths);
            }
        }
    }
}
