using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ACG_BulkFoldersUpload.Models
{
    public class AccProjectModel
    {
        public required string Id { get; set; }
        public required string Name { get; set; }
        public required string RootFolderId { get; set; }
    }
}
