using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ACG_Bridge.Models
{
    public class SignedUploadResult
    {
        public List<string> Urls { get; set; } = new();
        public string UploadKey { get; set; } = string.Empty;
    }

}
