using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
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
using System.Net.NetworkInformation;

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

        [ObservableProperty]
        private int successfulUploads;

        [ObservableProperty]
        private int failedUploads;

        public string UploadProgress => TotalFilesToUpload > 0
      ? $"{(CurrentUploadIndex * 100) / TotalFilesToUpload}% completed"
      : "0% completed";

        partial void OnCurrentUploadIndexChanged(int oldValue, int newValue) =>
            OnPropertyChanged(nameof(UploadProgress));

        partial void OnTotalFilesToUploadChanged(int oldValue, int newValue) =>
            OnPropertyChanged(nameof(UploadProgress));

        private CancellationTokenSource _uploadCancellationTokenSource;

        private bool _isNetworkAvailable;


        public MainViewModel()
        {
            SessionManager = new ApsSessionManager(new ApsAuthService());
            DataService = new ApsDataService(SessionManager.AccessToken); // Empty at start
            LocalVM = new LocalFoldersViewModel();
            AccVM = new AccFoldersViewModel(SessionManager, DataService);

            _isNetworkAvailable = NetworkInterface.GetIsNetworkAvailable();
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
                 

                    // 🔥 Initialize AccVM's internal _dataService (if it uses its own internal reference)
                    AccVM.InitializeDataService(SessionManager.AccessToken);

                    // 🔥 Update DataService with fresh token after refresh (important)
                    DataService.UpdateBearerToken(SessionManager.AccessToken);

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
            if (LocalVM.RootItems == null || LocalVM.RootItems.Count == 0)
            {
                SnackbarService.ShowWarning("Please make sure to add local folders first.");
                return;
            }

            if (AccVM.SelectedAccTargetFolder == null || AccVM.SelectedProject == null)
            {
                SnackbarService.ShowWarning("Please make sure to select a target ACC folder and project.");
                return;
            }

            //await SessionManager.EnsureTokenValidAsync();

            IsUploading = true;
            UploadStatus = "🚀 Preparing upload...";
            UploadActivityLog.Clear();
            UploadErrors.Clear();
            CurrentUploadIndex = 0;
            SuccessfulUploads = 0;
            FailedUploads = 0;
            TotalFilesToUpload = CountAllFiles(LocalVM.RootItems);

            _uploadCancellationTokenSource = new CancellationTokenSource();
            var cancellationToken = _uploadCancellationTokenSource.Token;

            LogUploadActivity($"🔹 Starting upload - Total Files: {TotalFilesToUpload}");
            SnackbarService.ShowInfo("Upload started...");

            try
            {
                var manager = new UploadManager(
                    DataService,
                    SessionManager,
                    UploadActivityLog,
                    UploadErrors,
                    status => UploadStatus = status,
                    delta => CurrentUploadIndex += delta,
                    value => CurrentUploadIndex = value,
                    count => SuccessfulUploads += count, // Success
                    count => FailedUploads += count      // Failure
                );
                // ✅ Upload each root folder independently
                foreach (var localFolder in LocalVM.RootItems)
                {
                    await manager.UploadFolderRecursiveParallelAsync(
                        localFolder,
                        AccVM.SelectedAccTargetFolder.Id,
                        AccVM.SelectedProject.Id,
                        cancellationToken);
                }


                if (UploadErrors.Any())
                {
                    SnackbarService.ShowWarning("Upload completed with some errors! Check the logs.");
                    LogUploadActivity($"⚠️ Upload completed with {UploadErrors.Count} errors.");
                   
                }
                else
                {
                    SnackbarService.ShowSuccess("Upload completed successfully!");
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

                LogUploadActivity($"✅✅✅✅ Uploading process ended. ✅✅✅✅");
              

                // 🔥 Automatically save logs to a file
                string logPath = LogPaths.CreateLogFilePath("Upload");
                await File.WriteAllLinesAsync(logPath, UploadActivityLog);
                if (UploadErrors.Any())
                {                    
                    await File.WriteAllLinesAsync(logPath, UploadErrors);

                }
                LogUploadActivity($"📄 Logs saved at: {logPath}");

                _uploadCancellationTokenSource?.Dispose();
                await Task.Delay(1000); // Smooth UX pause
                IsUploading = false;
            }
        }



        private int CountAllFiles(ObservableCollection<FileSystemItemModel> folders)
        {
            int count = 0;
            foreach (var folder in folders)
            {
                count += CountFiles(folder);
            }
            return count;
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


        private void OnNetworkAvailabilityChanged(object sender, NetworkAvailabilityEventArgs e)
        {
            _isNetworkAvailable = e.IsAvailable;

            if (!_isNetworkAvailable)
            {
                PauseUpload();
                SnackbarService.ShowWarning("⚠️ Network disconnected. Upload paused.");
            }
            else
            {
                ResumeUpload();
                SnackbarService.ShowInfo("✅ Network reconnected. Upload resumed.");
            }
        }

        private void PauseUpload()
        {
            _uploadCancellationTokenSource?.Cancel();
            IsUploading = false;
            UploadStatus = "Upload paused. Waiting for network connection...";
        }

        private async void ResumeUpload()
        {
            if (LocalVM.SelectedLocalFolder == null || AccVM.SelectedAccTargetFolder == null || AccVM.SelectedProject == null)
            {
                SnackbarService.ShowWarning("Please make sure to select target ACC folder and upload local folders first");
                return;
            }

            // Only resume if previously paused
            if (!IsUploading)
            {
                _uploadCancellationTokenSource = new CancellationTokenSource();
                await UploadFolderAsync(); // Automatically resumes the upload
            }
        }





    }

}
