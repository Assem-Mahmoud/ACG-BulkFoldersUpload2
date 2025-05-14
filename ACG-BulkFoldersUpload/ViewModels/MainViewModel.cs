using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using ACG_Bridge.Models;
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

        private CancellationTokenSource _uploadCancellationTokenSource;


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
                SnackbarService.ShowWarning("⚠️ Please select both target ACC folder and local folder to upload.");
                return;
            }

            await SessionManager.EnsureTokenValidAsync();

            IsUploading = true;
            UploadStatus = "🚀 Preparing upload...";
            UploadActivityLog.Clear();
            UploadErrors.Clear();
            CurrentUploadIndex = 0;
            TotalFilesToUpload = CountFiles(LocalVM.SelectedLocalFolder);

            _uploadCancellationTokenSource = new CancellationTokenSource();
            var cancellationToken = _uploadCancellationTokenSource.Token;

            LogUploadActivity($"🔹 Starting upload - Total Files: {TotalFilesToUpload}");
            SnackbarService.ShowInfo("🚀 Upload started...");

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

                await manager.UploadFolderRecursiveParallelAsync(
                    LocalVM.SelectedLocalFolder,
                    AccVM.SelectedAccTargetFolder.Id,
                    AccVM.SelectedProject.Id,
                    cancellationToken
                );

              

                if (UploadErrors.Any())
                {
                    SnackbarService.ShowWarning("⚠️ Upload completed with some errors! Check the logs.");
                    LogUploadActivity($"⚠️ Upload completed with {UploadErrors.Count} errors.");
                }
                else
                {
                    SnackbarService.ShowSuccess("✅ Upload completed successfully!");
                    LogUploadActivity($"✅ Upload completed successfully without errors.");
                }
            }
            catch (OperationCanceledException)
            {
                SnackbarService.ShowWarning("⚡ Upload canceled by user.");
                LogUploadActivity("❌ Upload canceled by user.");

              
            }
            catch (Exception ex)
            {
                SnackbarService.ShowError("❌ Critical error occurred during upload. Check the logs.");
                LogUploadActivity($"❌ Critical upload failure: {ex.Message}");
            }
            finally
            {
                RefreshAccFolderTree(); // Re-Fetching ACC project folders

                LogUploadActivity($"✅ Uploading process ended.");

                // 🔥 Automatically save logs to a file
                string logPath = LogPaths.CreateLogFilePath("Upload");
                await File.WriteAllLinesAsync(logPath, UploadActivityLog);
                LogUploadActivity($"📄 Logs saved at: {logPath}");

                _uploadCancellationTokenSource?.Dispose();
                await Task.Delay(500); // Smooth UX pause
                IsUploading = false;
            }
        }



        //private async Task UploadFilesParallelAsync(List<FileSystemItemModel> files, string accFolderId, string projectId, int maxParallelism)
        //{
        //    var uploadTasks = new List<Task>();
        //    using var semaphore = new SemaphoreSlim(maxParallelism);

        //    foreach (var file in files)
        //    {
        //        await semaphore.WaitAsync();

        //        var task = Task.Run(async () =>
        //        {
        //            try
        //            {
        //                UploadStatus = $"Uploading {file.Name}";
        //                CurrentUploadIndex++;

        //                if (new FileInfo(file.FullPath).Length <= 100 * 1024 * 1024) // 🔥 Small
        //                {
        //                    await ExecuteUploadStepAsync(
        //                        () => DataService.UploadFileAsync(projectId, accFolderId, file.FullPath),
        //                        file.Name
        //                    );
        //                }
        //                else // 🔥 Large
        //                {                      
        //                    await DataService.UploadLargeFileInChunksAsync(projectId, accFolderId, file.FullPath);
        //                }
        //            }
        //            finally
        //            {
        //                semaphore.Release();
        //            }
        //        });

        //        uploadTasks.Add(task);
        //    }

        //    await Task.WhenAll(uploadTasks);
        //}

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

        [RelayCommand]
        public void CancelUpload()
        {
            if (_uploadCancellationTokenSource != null && !_uploadCancellationTokenSource.IsCancellationRequested)
            {
                _uploadCancellationTokenSource.Cancel();
                UploadStatus = "Cancelling...";
            }
        }






    }

}
