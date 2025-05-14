using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    /// Interaction logic for AccPanelView.xaml
    /// </summary>
    public partial class AccPanelView : System.Windows.Controls.UserControl
    {
        public AccFoldersViewModel ViewModel => (AccFoldersViewModel)DataContext;

        public AccPanelView()
        {
            InitializeComponent();            
        }

        private async void Tree_Expanded(object sender, RoutedEventArgs e)
        {
            if (e.OriginalSource is TreeViewItem item &&
                item.DataContext is AccFolderModel folder &&
                !folder.IsLoaded &&
                folder.Children.Count == 1 && folder.Children[0] == null)
            {
                folder.IsLoadingChildren = true;
                ViewModel.IsLoading = true;

                try
                {
                    folder.Children.Clear();
                    var children = await ViewModel.LoadSubFoldersAsync(folder.Id);
                    foreach (var child in children)
                        folder.Children.Add(child);

                    folder.IsLoaded = true;
                }
                finally
                {
                    folder.IsLoadingChildren = false;
                    ViewModel.IsLoading = false;
                }
            }
        }

        private void Tree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (e.NewValue is AccFolderModel selectedFolder)
            {
                ViewModel.SelectedAccTargetFolder = selectedFolder;
                Debug.WriteLine("✅ Selected ACC Folder: " + selectedFolder.Name);
            }
        }
        private void TreeViewScroll_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
        {
            if (sender is ScrollViewer scrollViewer)
            {
                scrollViewer.ScrollToVerticalOffset(scrollViewer.VerticalOffset - e.Delta);
                e.Handled = true;
            }
        }
        private void TreeView_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (e.NewValue is AccFolderModel selectedFolder)
            {
                ViewModel.SelectedAccTargetFolder = selectedFolder;
                Debug.WriteLine("✅ Selected ACC Folder: " + selectedFolder.Name);
            }
        }
        private async void AccFolderTree_Expanded(object sender, RoutedEventArgs e)
        {
            if (e.OriginalSource is TreeViewItem item &&
                item.DataContext is AccFolderModel folder &&
                !folder.IsLoaded &&
                folder.Children.Count == 1 && folder.Children[0] == null)
            {
                folder.IsLoadingChildren = true;
                ViewModel.IsLoading = true;

                try
                {
                    folder.Children.Clear();

                    var children = await ViewModel.LoadSubFoldersAsync(folder.Id);

                    foreach (var child in children)
                        folder.Children.Add(child);

                    folder.IsLoaded = true;
                }
                catch(Exception ex)
                {
                    throw new Exception(ex.Message);
                }
                finally
                {
                    folder.IsLoadingChildren = false;
                    ViewModel.IsLoading = false;
                }
            }
        }
        // MainView.xaml.cs (or your view code-behind)
        private void ProjectItem_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement element && element.DataContext is AccProjectModel project)
            {
                // Access the ViewModel and trigger the selection method
                if (DataContext is AccFoldersViewModel viewModel)
                {
                    viewModel.SelectProjectByClick(project);
                }
            }
        }

        private void ComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.AddedItems.Count > 0 && e.AddedItems[0] is AccProjectModel project)
            {
                // Access the ViewModel and trigger the selection method
                if (DataContext is AccFoldersViewModel viewModel)
                {
                    viewModel.SelectProjectByClick(project);
                }
            }
        }
    }
}
