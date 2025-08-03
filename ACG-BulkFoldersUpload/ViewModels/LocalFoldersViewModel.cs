using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ACG_BulkFoldersUpload.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ACG_BulkFoldersUpload.ViewModels
{
    public partial class LocalFoldersViewModel : ObservableObject
    {
        [ObservableProperty] private ObservableCollection<FileSystemItemModel> rootItems = new();
        [ObservableProperty] private bool isLoading;
        [ObservableProperty] private bool hasLoadedAnyFolder;
        [ObservableProperty]
        private FileSystemItemModel selectedLocalFolder;




        public async Task LoadLocalFolderAsync(string path)
        {
           
            IsLoading = true;

            await Task.Run(() =>
            {
                var root = BuildTree(new DirectoryInfo(path));

                System.Windows.Application.Current.Dispatcher.Invoke(() =>
                {
                    RootItems.Clear();
                    RootItems.Add(root);
                });
            });

            IsLoading = false;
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

        [RelayCommand]
        private void RemoveLocalFolder(FileSystemItemModel folder)
        {
            if (folder != null)
            {
                RootItems.Remove(folder);
            }

            if (RootItems.Any())
                HasLoadedAnyFolder = true;
            else HasLoadedAnyFolder = false;
        }

    }

}
