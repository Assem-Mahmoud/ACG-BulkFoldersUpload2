using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ACG_BulkFoldersUpload.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ACG_BulkFoldersUpload.Models
{
    public partial class AccFolderModel :ObservableObject
    {
        public required string Id { get; set; }
        public required string Name { get; set; }
        public string Type { get; set; } = "folders"; // default
        public ObservableCollection<AccFolderModel> Children { get; set; } = new();
        public bool IsLoaded { get; set; } = false;

        public bool HasDummy => Children.Count == 1 && Children[0] == null;

        [ObservableProperty] private bool isLoadingChildren;
    }
}
