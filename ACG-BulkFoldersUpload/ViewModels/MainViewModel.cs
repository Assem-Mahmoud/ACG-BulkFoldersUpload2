using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using ACG_BulkFoldersUpload.Helpers;
using ACG_BulkFoldersUpload.Models;
using ACG_BulkFoldersUpload.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MaterialDesignThemes.Wpf;

namespace ACG_BulkFoldersUpload.ViewModels
{
    public partial class MainViewModel : ObservableObject
    {
        public ApsDataService DataService { get; private set; }
        public AccFoldersViewModel AccVM { get; }
        public LocalFoldersViewModel LocalVM { get; } = new();
        public ObservableCollection<string> UploadErrors { get; set; } = new();
        public ObservableCollection<string> UploadActivityLog { get; set; } = new();

        public string AccessToken { get; private set; }
        public string RefreshToken { get; private set; }
        public DateTime TokenExpiresAt { get; private set; }

        public ApsSessionManager SessionManager { get; private set; }
        public SnackbarMessageQueue SnackbarMessageQueue { get; } = new SnackbarMessageQueue(TimeSpan.FromSeconds(2));
        public string AppVersion => $"V {Assembly.GetExecutingAssembly().GetName().Version?.ToString(2)}";

        [ObservableProperty]
        private bool isUploading;

        [ObservableProperty]
        private string uploadStatus;

        [ObservableProperty]
        private int currentUploadIndex;

        [ObservableProperty]
        private int totalFilesToUpload;

        [ObservableProperty]
        private bool isAuthenticating;

        public string UploadProgress => $"File {CurrentUploadIndex} of {TotalFilesToUpload}";

        partial void OnCurrentUploadIndexChanged(int oldValue, int newValue) =>
            OnPropertyChanged(nameof(UploadProgress));

        partial void OnTotalFilesToUploadChanged(int oldValue, int newValue) =>
            OnPropertyChanged(nameof(UploadProgress));

        public MainViewModel()
        {
            SessionManager = new ApsSessionManager(new ApsAuthService());
            DataService = new ApsDataService(SessionManager.AccessToken); // Empty at start
            LocalVM = new LocalFoldersViewModel();
            AccVM = new AccFoldersViewModel(SessionManager, DataService);
        }

       
        public async Task InitializeAsync()
        {
            UploadStatus = "Checking saved session...";
            IsAuthenticating = true;

            await Task.Delay(1000); // Optional: for UX smoothness

            var storedToken = TokenStorage.LoadToken();

            if (storedToken != null)
            {
                SessionManager.SetTokens(
                    storedToken.AccessToken,
                    storedToken.RefreshToken,
                    (int)(storedToken.ExpiresAt - DateTime.UtcNow).TotalSeconds
                );


                bool valid = await SessionManager.EnsureTokenValidAsync();

                if (valid)
                {
                    // 🔥 Update DataService with fresh token after refresh (important)
                    DataService.UpdateBearerToken(SessionManager.AccessToken);

                    // 🔥 Initialize AccVM's internal _dataService (if it uses its own internal reference)
                    AccVM.InitializeDataService(SessionManager.AccessToken);

                    // Load hubs to validate everything works
                    var loadedHubs = await DataService.GetHubsAsync();
                    AccVM.Hubs = new ObservableCollection<AccHubModel>(loadedHubs);


                    UploadStatus = "Auto-login successful ✅";

                    await Task.Delay(1000); // Optional: for UX smoothness
                    IsAuthenticating = false;
                    AccVM.IsAuthenticated = true;

                    SnackbarService.ShowSuccess("Auto-login successful");

                    return;
                }
                else
                {
                    // 🔥 Handle refresh failure here:
                    //TokenStorage.ClearToken(); // Clear bad/expired token so user can login again cleanly
                }
            }

            // 🔴 No token, invalid token, or refresh failed
            UploadStatus = "Please log in to continue.";
            SnackbarService.ShowWarning("Please log in to continue.");
            IsAuthenticating = false;
        }




        [RelayCommand]
        public async Task UploadFolderAsync()
        {

            if (LocalVM.SelectedLocalFolder == null || AccVM.SelectedAccTargetFolder == null || AccVM.SelectedProject == null)
            {
                SnackbarService.ShowWarning("Please make sure to select target ACC folder and upload local folders first");
                return;
            }

            await SessionManager.EnsureTokenValidAsync();
            //DataService.UpdateBearerToken(SessionManager.AccessToken);


            IsUploading = true;
            UploadStatus = "Preparing upload...";
            UploadActivityLog.Clear();
            UploadErrors.Clear();
            CurrentUploadIndex = 0;
            TotalFilesToUpload = CountFiles(LocalVM.SelectedLocalFolder);

            try
            {
                var manager = new UploadManager(
    DataService,
    SessionManager,
    UploadActivityLog,
    UploadErrors,
    status => UploadStatus = status,
    delta => CurrentUploadIndex += delta,
    value => CurrentUploadIndex = value // ← _setProgress delegate
);


                await manager.UploadFolderRecursiveParallelAsync(LocalVM.SelectedLocalFolder,
                     AccVM.SelectedAccTargetFolder.Id,
                     AccVM.SelectedProject.Id);
                //await UploadFolderRecursiveParallelAsync(LocalVM.SelectedLocalFolder,
                //     AccVM.SelectedAccTargetFolder.Id,
                //     AccVM.SelectedProject.Id);

                RefreshAccFolderTree();

                //SnackbarService.ShowSuccess("Upload completed successfully!.Check the logs for details");

            }
            catch (Exception ex)
            {
                SnackbarService.ShowError("Error occured!.Check the logs for details ");

                LogUploadActivity($"Critical upload failure: {ex.Message}");

            }
            finally
            {

                LogUploadActivity($"✅ Uploading completed...");
                string logPath = LogPaths.CreateLogFilePath("Upload");

                await File.WriteAllLinesAsync(logPath, UploadActivityLog);               

                if (UploadErrors.Any())
                {
                    
                    SnackbarService.ShowWarning("Upload completed with some errors! Check the logs.");
                }
                else
                {
                    SnackbarService.ShowSuccess("Upload completed successfully!");
                }




                await Task.Delay(1000); // Small UX pause
                IsUploading = false;
            }
        }


        private async Task UploadFolderRecursiveParallelAsync(FileSystemItemModel localFolder, string accParentFolderId, string projectId)
        {
            var uploadTasks = new List<Task>();

            // 🔥 1. Split files into small and large
            var smallFiles = localFolder.Children
                .Where(f => !f.IsFolder && new FileInfo(f.FullPath).Length <= 50 * 1024 * 1024) // 50MB threshold
                .ToList();

            var largeFiles = localFolder.Children
                .Where(f => !f.IsFolder && new FileInfo(f.FullPath).Length > 50 * 1024 * 1024) // 50MB threshold
                .ToList();

            // ✅ 2. Create parent folder in ACC
            string accFolderId = await DataService.EnsureFolderExistsAsync(projectId, accParentFolderId, localFolder.Name);

            // ✅ 3. Upload small files first (5 parallel)
            if (smallFiles.Any())
            {
                await UploadFilesParallelAsync(smallFiles, accFolderId, projectId, 5);
            }

            // ✅ 4. Upload large files (2 parallel)
            if (largeFiles.Any())
            {
                await UploadFilesParallelAsync(largeFiles, accFolderId, projectId, 2);
            }

            // ✅ 5. Recurse into subfolders
            foreach (var subFolder in localFolder.Children.Where(c => c.IsFolder))
            {
                await UploadFolderRecursiveParallelAsync(subFolder, accFolderId, projectId);
            }

            await Task.WhenAll(uploadTasks);
        }
        private async Task UploadFilesParallelAsync(List<FileSystemItemModel> files, string accFolderId, string projectId, int maxParallelism)
        {
            var uploadTasks = new List<Task>();
            using var semaphore = new SemaphoreSlim(maxParallelism);

            foreach (var file in files)
            {
                await semaphore.WaitAsync();

                var task = Task.Run(async () =>
                {
                    try
                    {
                        UploadStatus = $"Uploading {file.Name}";
                        CurrentUploadIndex++;

                        if (new FileInfo(file.FullPath).Length <= 100 * 1024 * 1024) // 🔥 Small
                        {
                            await ExecuteUploadStepAsync(
                                () => DataService.UploadFileAsync(projectId, accFolderId, file.FullPath),
                                file.Name
                            );
                        }
                        else // 🔥 Large
                        {
                            //    await ExecuteUploadStepAsync(
                            //        () => DataService.UploadLargeFileInChunksAsync(projectId, accFolderId, file.FullPath),
                            //        file.Name
                            //    );
                            await DataService.UploadLargeFileInChunksAsync(projectId, accFolderId, file.FullPath);
                        }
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

        private int CountFiles(FileSystemItemModel folder)
        {
            int count = folder.Children.Count(c => !c.IsFolder);
            foreach (var sub in folder.Children.Where(c => c.IsFolder))
                count += CountFiles(sub);
            return count;
        }

        private void LogUploadActivity(string message)
        {
            App.Current.Dispatcher.Invoke(() =>
            {
                UploadActivityLog.Add($"[{DateTime.Now:HH:mm:ss}] {message}");
            });
        }

        private async Task<UploadResult> ExecuteUploadStepAsync(Func<Task> uploadAction, string fileName, int maxAttempts = 2)
        {
            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                try
                {
                    // Optional: proactive refresh check
                    await SessionManager.EnsureTokenValidAsync();

                    if (attempt > 1)
                        LogUploadActivity($"🔁 Retrying {fileName} (attempt {attempt}/{maxAttempts})...");

                    await uploadAction();
                    LogUploadActivity($"✅ Uploaded {fileName}");
                    return new UploadResult { Success = true, FileName = fileName, WasRetried = attempt > 1 };
                }
                catch (Exception ex)
                {
                    // ⚡ Check if Unauthorized (401)
                    if (ex.Message.Contains("401") || ex.Message.Contains("Unauthorized"))
                    {
                        var refreshed = await RefreshAccessTokenAsync();
                        if (refreshed)
                        {
                            attempt--; // Retry this step
                            continue;
                        }
                        else
                        {
                            throw new Exception("Failed to refresh token, upload cannot continue.");
                        }
                    }
                    if (attempt == maxAttempts)
                    {
                        //UploadErrors.Add(new UploadErrorModel() { Timestamp = DateTime.Now, FileName = fileName, ErrorMessage = ex.Message });
                        LogUploadActivity($"❌ Failed to upload {fileName}: {ex.Message}");
                        return new UploadResult { Success = false, FileName = fileName, ErrorMessage = ex.Message, WasRetried = true };
                    }

                    await Task.Delay(1000); // wait before retry
                }
            }

            return new UploadResult { Success = false, FileName = fileName, ErrorMessage = "Unknown error", WasRetried = true };
        }

        private async Task<bool> RefreshAccessTokenAsync()
        {
            try
            {
                LogUploadActivity("🔄 Token expired. Attempting refresh...");

                var authService = new ApsAuthService();
                var tokenResponse = await authService.ExchangeRefreshTokenAsync(RefreshToken);

                // Update local in-memory variables
                AccessToken = tokenResponse.access_token;
                RefreshToken = tokenResponse.refresh_token; // Sometimes refresh token rotates!
                TokenExpiresAt = DateTime.UtcNow.AddSeconds(tokenResponse.expires_in);

                // 🔥 Update TokenStorage on disk
                TokenStorage.SaveToken(new StoredTokenModel
                {
                    AccessToken = AccessToken,
                    RefreshToken = RefreshToken,
                    ExpiresAt = TokenExpiresAt
                });

                // 🔥 Update DataService client
                DataService.UpdateBearerToken(AccessToken);

                LogUploadActivity("✅ Token refreshed successfully.");
                return true;
            }
            catch (Exception ex)
            {
                LogUploadActivity($"❌ Token refresh failed: {ex.Message}");
                return false;
            }
        }

        private void RefreshAccFolderTree()
        {
            try
            {
                if (AccVM.SelectedProject != null)
                {


                    // 🔥 Reload Root Folder
                    AccVM.LoadRootFolderAsync(AccVM.SelectedProject);



                }
            }
            catch (Exception ex)
            {
                SnackbarService.ShowError($"❌ Failed to refresh ACC folders: {ex.Message}");
            }
        }

        public async Task Logout()
        {
            try
            {
                // 🔥 1. Clear session memory
                SessionManager.SetTokens("", "", 0);

                // 🔥 2. Clear token file
                TokenStorage.ClearToken();

                // 🔥 3. Reset DataService bearer token
                DataService.UpdateBearerToken("");

                // 🔥 4. Reset ACC view model
                AccVM.ClearSession();

                // 🔥 5. Reset Upload UI
                UploadStatus = "Please log in to continue.";
                IsUploading = false;

                SnackbarService.ShowInfo("👋 Logged out successfully.");
            }
            catch (Exception ex)
            {
                SnackbarService.ShowError($"❌ Logout failed: {ex.Message}");
            }
        }

        [RelayCommand]
        public async Task LogoutAsync()
        {
            await Logout();
        }






    }

}
