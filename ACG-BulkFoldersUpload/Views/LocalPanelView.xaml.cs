using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using ACG_BulkFoldersUpload.Models;
using ACG_BulkFoldersUpload.ViewModels;

namespace ACG_BulkFoldersUpload.Views
{
    /// <summary>
    /// Interaction logic for LocalPanelView.xaml
    /// </summary>
    public partial class LocalPanelView : System.Windows.Controls.UserControl
    {
        public LocalFoldersViewModel ViewModel => (LocalFoldersViewModel)DataContext;

        public LocalPanelView()
        {
            InitializeComponent();
            DataContext = new LocalFoldersViewModel(); // or inject later
        }

        private void BrowseFolderButton_Click(object sender, RoutedEventArgs e)
        {
            using var dialog = new System.Windows.Forms.FolderBrowserDialog();
            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                string selectedPath = dialog.SelectedPath;
                TraverseFolders(selectedPath);
                ViewModel.HasLoadedAnyFolder = true;
            }
        }

        private void TraverseFolders(string root)
        {
            ViewModel.RootItems.Clear();
            var rootItem = BuildTree(new DirectoryInfo(root));
            ViewModel.RootItems.Add(rootItem);
            ViewModel.SelectedLocalFolder = rootItem; // ✅ Set the selected local folder here
        }

        private FileSystemItemModel BuildTree(DirectoryInfo dirInfo)
        {
            var item = new FileSystemItemModel
            {
                Name = dirInfo.Name,
                FullPath = dirInfo.FullName,
                IsFolder = true
            };

            foreach (var dir in dirInfo.GetDirectories())
                item.Children.Add(BuildTree(dir));

            foreach (var file in dirInfo.GetFiles())
                item.Children.Add(new FileSystemItemModel
                {
                    Name = file.Name,
                    FullPath = file.FullName,
                    IsFolder = false
                });

            return item;
        }
          private void TreeViewScroll_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
        {
            if (sender is ScrollViewer scrollViewer)
            {
                scrollViewer.ScrollToVerticalOffset(scrollViewer.VerticalOffset - e.Delta);
                e.Handled = true;
            }
        }
    }
}
