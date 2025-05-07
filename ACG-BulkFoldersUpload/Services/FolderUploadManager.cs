
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ACG_Bridge.Const;
using ACG_BulkFoldersUpload.Helpers;
using ACG_BulkFoldersUpload.Models;
using ACG_BulkFoldersUpload.Services;

namespace ACG_BulkFoldersUpload.Services
{
    public class UploadManager
    {
        private readonly ApsDataService _dataService;
        private readonly ApsSessionManager _sessionManager;
        private readonly ObservableCollection<string> _uploadLog;
        private readonly ObservableCollection<string> _uploadErrors;
        private readonly Action<string> _updateStatus;
        private readonly Action<int> _updateProgress;
        private readonly Action<int> _setProgress;

        public UploadManager(
            ApsDataService dataService,
            ApsSessionManager sessionManager,
            ObservableCollection<string> uploadLog,
            ObservableCollection<string> uploadErrors,
            Action<string> updateStatus,
            Action<int> updateProgress,
            Action<int> setProgress)
        {
            _dataService = dataService;
            _sessionManager = sessionManager;
            _uploadLog = uploadLog;
            _uploadErrors = uploadErrors;
            _updateStatus = updateStatus;
            _updateProgress = updateProgress;
            _setProgress = setProgress;
        }

        public async Task UploadFolderRecursiveParallelAsync(FileSystemItemModel localFolder, string accParentFolderId, string projectId)
        {
            Log($"=> Preparing to Upload...");
            string accFolderId = await _dataService.EnsureFolderExistsAsync(projectId, accParentFolderId, localFolder.Name);

            var smallFiles = localFolder.Children
                .Where(f => !f.IsFolder && new FileInfo(f.FullPath).Length <= UploadConfig.LargeFileThreshold)
                .ToList();

            var largeFiles = localFolder.Children
                .Where(f => !f.IsFolder && new FileInfo(f.FullPath).Length > UploadConfig.LargeFileThreshold)
                .ToList();

            if (smallFiles.Any())
                await UploadFilesParallelAsync(smallFiles, accFolderId, projectId, 5, false);

            if (largeFiles.Any())
                await UploadFilesParallelAsync(largeFiles, accFolderId, projectId, 2, true);

            foreach (var subFolder in localFolder.Children.Where(c => c.IsFolder))
            {
                await UploadFolderRecursiveParallelAsync(subFolder, accFolderId, projectId);
            }
        }

        private async Task UploadFilesParallelAsync(List<FileSystemItemModel> files, string accFolderId, string projectId, int maxParallelism, bool multipleUpload)
        {
            using var semaphore = new SemaphoreSlim(maxParallelism);
            var uploadTasks = new List<Task>();

            foreach (var file in files)
            {
                await semaphore.WaitAsync();

                var task = Task.Run(async () =>
                {
                    try
                    {
                        _updateStatus($"{file.Name}");
                        _updateProgress(1);

                        if (multipleUpload)
                        {                          
                            await _dataService.UploadLargeFileInChunksAsync(projectId, accFolderId, file.FullPath, Log);
                        }
                        else
                        {
                            await ExecuteUploadStepAsync(() =>
                                _dataService.UploadFileAsync(projectId, accFolderId, file.FullPath), file.Name);
                        }
                    }
                    catch (Exception ex)
                    {
                        _uploadErrors.Add(file.Name);
                        Log($"❌ Failed to upload {file.Name}: {ex.Message}");
                    }
                    finally
                    {
                        semaphore.Release();
                    }
                });

                uploadTasks.Add(task);
            }

            await Task.WhenAll(uploadTasks);
        }

        private async Task<UploadResult> ExecuteUploadStepAsync(Func<Task> uploadAction, string fileName, int maxAttempts = 2)
        {
            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                try
                {
                    await _sessionManager.EnsureTokenValidAsync();

                    if (attempt > 1)
                        Log($"🔁 Retrying {fileName} (attempt {attempt}/{maxAttempts})...");

                    await uploadAction();
                    Log($"✅ Uploaded {fileName}");
                    return new UploadResult { Success = true, FileName = fileName, WasRetried = attempt > 1 };
                }
                catch (Exception ex)
                {
                    if (ex.Message.Contains("401") || ex.Message.Contains("Unauthorized"))
                    {
                        bool refreshed = await _sessionManager.EnsureTokenValidAsync();
                        if (refreshed)
                        {
                            attempt--;
                            continue;
                        }
                        else
                        {
                            throw new Exception("Token refresh failed, cannot continue.");
                        }
                    }

                    if (attempt == maxAttempts)
                    {
                        _uploadErrors.Add(fileName);
                        Log($"❌ Failed to upload {fileName}: {ex.Message}");
                        return new UploadResult { Success = false, FileName = fileName, ErrorMessage = ex.Message, WasRetried = true };
                    }

                    await Task.Delay(1000);
                }
            }

            return new UploadResult { Success = false, FileName = fileName, ErrorMessage = "Unknown failure", WasRetried = true };
        }

        public int CountFiles(FileSystemItemModel folder)
        {
            int count = 0;

            foreach (var item in folder.Children)
            {
                if (item == null) continue;

                if (item.IsFolder)
                {
                    count += CountFiles(item);
                }
                else if (File.Exists(item.FullPath))
                {
                    count++;
                }
            }

            return count;
        }

        private void Log(string message)
        {
            App.Current.Dispatcher.Invoke(() =>
            {
                _uploadLog.Add($"[{DateTime.Now:HH:mm:ss}] {message}");
            });
        }
    }
}
