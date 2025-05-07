using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ACG_BulkFoldersUpload.Models
{
    public class UploadResult
    {
        public bool Success { get; set; }
        public string FileName { get; set; }
        public string ErrorMessage { get; set; }
        public bool WasRetried { get; set; }
    }
}
