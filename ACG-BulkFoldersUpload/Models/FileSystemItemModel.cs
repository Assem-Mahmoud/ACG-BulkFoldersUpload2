using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ACG_BulkFoldersUpload.Models
{
    public class FileSystemItemModel
    {
        public required string Name { get; set; }
        public required string FullPath { get; set; }
        public bool IsFolder { get; set; }
        public ObservableCollection<FileSystemItemModel> Children { get; set; } = new();
       

    }
}
