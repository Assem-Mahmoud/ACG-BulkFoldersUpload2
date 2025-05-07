using System;
using System.IO;

namespace ACG_BulkFoldersUpload.Helpers
{
    public static class LogPaths
    {
        private static readonly string LogRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ACG_Bridge", "Logs");

        /// <summary>
        /// Ensures the log directory exists and returns a full path to a timestamped log file.
        /// </summary>
        /// <param name="prefix">Prefix to help categorize (e.g., "Upload", "Error")</param>
        public static string CreateLogFilePath(string prefix)
        {
            if (!Directory.Exists(LogRoot))
                Directory.CreateDirectory(LogRoot);

            string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string fileName = $"{prefix}_Log_{timestamp}.txt";
            return Path.Combine(LogRoot, fileName);
        }

        public static string GetLogFolder()
        {
            if (!Directory.Exists(LogRoot))
                Directory.CreateDirectory(LogRoot);

            return LogRoot;
        }

        
    }
}
