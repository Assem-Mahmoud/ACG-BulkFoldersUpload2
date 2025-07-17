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
using ACG_BulkFoldersUpload.Services;
using ACG_BulkFoldersUpload.ViewModels;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using DataFormats = System.Windows.DataFormats;
using DragDropEffects = System.Windows.DragDropEffects;
using DragEventArgs = System.Windows.DragEventArgs;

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
               
            }
        }

        private void TraverseFolders(string folderPath)
        {
            // Check if the folder is already in the list
            bool folderExists = ViewModel.RootItems.Any(item =>
                string.Equals(item.FullPath, folderPath, StringComparison.OrdinalIgnoreCase));

            if (folderExists)
            {
                SnackbarService.ShowWarning($"This folder is already added.");
                return;
            }

            //ViewModel.RootItems.Clear();
            var rootItem = BuildTree(new DirectoryInfo(folderPath));
            ViewModel.RootItems.Add(rootItem);
            ViewModel.SelectedLocalFolder = rootItem; // ✅ Set the selected local folder here
            ViewModel.HasLoadedAnyFolder = true;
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
        private void LocalPanelView_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] paths = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (paths.All(p => Directory.Exists(p)))
                {
                    e.Effects = DragDropEffects.Copy;
                    ShowDragHighlight();
                }
                else
                {
                    e.Effects = DragDropEffects.None;
                    HideDragHighlight();
                }
            }
            e.Handled = true;
        }
        private void LocalPanelView_Drop(object sender, DragEventArgs e)
        {
            HideDragHighlight();
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] paths = (string[])e.Data.GetData(DataFormats.FileDrop);
                foreach (var path in paths)
                {
                    if (Directory.Exists(path))
                    {
                        TraverseFolders(path);
                        ViewModel.HasLoadedAnyFolder = true;
                         

                    }
                }
            }
        }
        private void LocalPanelView_DragLeave(object sender, DragEventArgs e)
        {
            HideDragHighlight();
        }

        private void ShowDragHighlight()
        {
            DragHighlightBorder.Opacity = 1;
            DragHighlightBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(30, 0, 120, 215));
            DragHighlightBorder.Background = new SolidColorBrush(Color.FromArgb(30, 0, 120, 215));
        }

        private void HideDragHighlight()
        {
            DragHighlightBorder.Opacity = 0;
            DragHighlightBorder.BorderBrush = Brushes.Transparent;
            DragHighlightBorder.Background = Brushes.Transparent;
        }

        private void BtnClear_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.RootItems.Clear();
            ViewModel.HasLoadedAnyFolder = false;
        }
    }
}
