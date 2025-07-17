
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ACG_Bridge.Const;
using ACG_Bridge.Models;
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
        private readonly Action<int> _incrementSuccess;
        private readonly Action<int> _incrementFailure;
        private Task _tokenMonitorTask;
        private readonly CancellationTokenSource _cancellationTokenSource=new();

        public UploadManager(
            ApsDataService dataService,
            ApsSessionManager sessionManager,
            ObservableCollection<string> uploadLog,
            ObservableCollection<string> uploadErrors,
            Action<string> updateStatus,
            Action<int> updateProgress,
            Action<int> setProgress,
             Action<int> incrementSuccess,
        Action<int> incrementFailure)
        {
            _dataService = dataService;
            _sessionManager = sessionManager;
            _uploadLog = uploadLog;
            _uploadErrors = uploadErrors;
            _updateStatus = updateStatus;
            _updateProgress = updateProgress;
            _setProgress = setProgress;
            _incrementSuccess = incrementSuccess;
            _incrementFailure = incrementFailure;
        }

        public async Task UploadFolderRecursiveParallelAsync( FileSystemItemModel localFolder, string accParentFolderId, string projectId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Start the token monitor to check token validate state
            // 🔥 Initialize cancellation token source            
            _tokenMonitorTask = MonitorTokenValidityAsync(_cancellationTokenSource.Token);

            Log($"=> Preparing to Upload folder [{localFolder.Name}]...");
             string accFolderId = await _dataService.EnsureFolderExistsAsync(projectId, accParentFolderId, localFolder.Name, Log);

                var smallFiles = localFolder.Children
                    .Where(f => !f.IsFolder && new FileInfo(f.FullPath).Length <= UploadConfig.LargeFileThreshold)
                    .ToList();

                var largeFiles = localFolder.Children
                    .Where(f => !f.IsFolder && new FileInfo(f.FullPath).Length > UploadConfig.LargeFileThreshold)
                    .ToList();

                if (smallFiles.Any())
                    await UploadFilesParallelAsync(smallFiles, accFolderId, projectId, 5, false, cancellationToken);

                if (largeFiles.Any())
                    await UploadFilesParallelAsync(largeFiles, accFolderId, projectId, 2, true, cancellationToken);

                foreach (var subFolder in localFolder.Children.Where(c => c.IsFolder))
                {
                    await UploadFolderRecursiveParallelAsync(subFolder, accFolderId, projectId, cancellationToken);
                }
            
        }
        private async Task MonitorTokenValidityAsync(CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    if (DateTime.UtcNow > _sessionManager.TokenExpiresAt.AddMinutes(-2))
                    {
                        bool refreshed = await _sessionManager.EnsureTokenValidAsync();
                        if (refreshed)
                        {
                            // 🔥 Update the DataService client with the new token
                            _dataService.UpdateBearerToken(_sessionManager.AccessToken);
                            Log("🔁🔁 Token refreshed and DataService updated.🔁🔁");
                        }
                        else
                        {
                            Log("❌ Token refresh failed. Upload might be interrupted.");
                        }
                    }

                    await Task.Delay(TimeSpan.FromSeconds(60), token);
                }
            }
            catch (OperationCanceledException)
            {
                // Token monitor stopped
            }
            catch (Exception ex)
            {
                Log($"❌ Token monitor error: {ex.Message}");
            }
        }

        private async Task UploadFilesParallelAsync(List<FileSystemItemModel> files, string accFolderId, string projectId, int maxParallelism, bool multipleUpload, CancellationToken cancellationToken)
        {
            using var semaphore = new SemaphoreSlim(maxParallelism);
            var uploadTasks = new List<Task>();

            foreach (var file in files)
            {
               // await _sessionManager.EnsureTokenValidAsync();
                cancellationToken.ThrowIfCancellationRequested();
                await semaphore.WaitAsync(cancellationToken);


                var task = Task.Run(async () =>
                {
                    try
                    {
                        _updateStatus($"{file.Name}");
                        _updateProgress(1);
                      

                        if (multipleUpload)
                        {                          
                            await _dataService.UploadLargeFileInChunksAsync(projectId, accFolderId, file.FullPath, cancellationToken, Log, _sessionManager);
                        }
                        else
                        {
                            await ExecuteUploadStepAsync(() =>
                                _dataService.UploadFileAsync(projectId, accFolderId, file.FullPath), file,cancellationToken);
                        }
                        _incrementSuccess(1);
                    }
                    catch (OperationCanceledException)
                    {
                        Log($"❌ Upload canceled: {file.Name}");
                        _uploadErrors.Add(file.FullPath);
                    }
                    catch (Exception ex)
                    {
                        _uploadErrors.Add(file.FullPath);
                        _incrementFailure(1);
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

        private async Task<UploadResult> ExecuteUploadStepAsync(Func<Task> uploadAction, FileSystemItemModel file, CancellationToken cancellationToken, int maxAttempts = 3)
        {
            int delay = 1000; // Initial delay (1 second)
            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested(); // 🔥 Support for cancellation
                try
                {
                    //await _sessionManager.EnsureTokenValidAsync();// Validate the Acces token befor each file

                    if (attempt == 1)
                        Log($"🚀 Uploading {file.Name} (attempt {attempt}/{maxAttempts})...");
                    else 
                        Log($"🔁 Retrying {file.Name} (attempt {attempt}/{maxAttempts})...");

                    await uploadAction();
                    Log($"✅ Uploaded {file.Name}");
                    return new UploadResult { Success = true, FileName = file.Name, WasRetried = attempt > 1 };
                }
                catch (Exception ex)
                {
                    if (ex.Message.Contains("401") || ex.Message.Contains("Unauthorized") || ex.Message.Contains("Token"))
                    {
                        bool refreshed = await _sessionManager.EnsureTokenValidAsync();
                        if (refreshed)
                        {
                            _dataService.UpdateBearerToken(_sessionManager.AccessToken);
                            attempt--;
                            continue;
                        }
                        else
                        {
                            throw new Exception("Token refresh failed, cannot continue.");
                        }
                    }
                    // ⚡ Detect Quota Exceeded (429 TooManyRequests)
                    if (ex.Message.Contains("429") || ex.Message.Contains("TooManyRequests") || ex.Message.Contains("Quota limit exceeded"))
                    {
                        Log($"⚠️ Quota limit exceeded for {file.Name} (attempt {attempt}/{maxAttempts}).");

                        if (attempt == maxAttempts)
                        {
                            Log($"❌ Quota limit exceeded for {file.Name} after {maxAttempts} attempts.");
                            return new UploadResult
                            {
                                Success = false,
                                FileName = file.Name,
                                ErrorMessage = "Quota limit exceeded (Too Many Requests)",
                                WasRetried = true
                            };
                        }

                        // Exponential backoff delay
                        await Task.Delay(delay);
                        delay *= 2; // Double the delay with each retry
                        continue;
                    }

                    if (attempt == maxAttempts)
                    {
                        _uploadErrors.Add(file.FullPath);
                        Log($"❌ Failed to upload {file.Name}: {ex.Message}");
                        return new UploadResult { Success = false, FileName = file.Name, ErrorMessage = ex.Message, WasRetried = true };
                    }

                    await Task.Delay(delay);
                }
            }

            return new UploadResult { Success = false, FileName = file.Name, ErrorMessage = "Unknown failure", WasRetried = true };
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
