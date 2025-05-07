using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ACG_Bridge.Const
{
    public static class UploadConfig
    {
        public const int ChunkSize = 20 * 1024 * 1024;
        public const long LargeFileThreshold = 50 * 1024 * 1024;
        public const int MaxChunkRetries = 3;
        public const int MaxSmallFileParallelism = 5;
        public const int MaxBigFileParallelism = 2;
    }

    public enum SnackbarSeverity
    {
        Info,
        Success,
        Warning,
        Error
    }


}
