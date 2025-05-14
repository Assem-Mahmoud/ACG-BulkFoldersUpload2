using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ACG_BulkFoldersUpload.Models
{
    public class UploadErrorModel
    {
        public required string FileName { get; set; }
        public required string ErrorMessage { get; set; }
        public DateTime Timestamp { get; set; }
    }

}
