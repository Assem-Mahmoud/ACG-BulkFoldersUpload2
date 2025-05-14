namespace ACG_Bridge.Models
{
    public class UploadResult
    {
        public bool? Success { get; set; }
        public string? FileName { get; set; }
        public string? ErrorMessage { get; set; }
        public bool WasRetried { get; set; }
    }
}
