using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ACG_BulkFoldersUpload.Helpers;
using ACG_BulkFoldersUpload.Models;
using ACG_BulkFoldersUpload.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ACG_BulkFoldersUpload.ViewModels
{
    public partial class AccFoldersViewModel : ObservableObject
    {
      
        private ApsSessionManager _apsSessionManager;

        public ApsDataService DataService;

        [ObservableProperty] private ObservableCollection<AccHubModel> hubs = new();
        [ObservableProperty] private ObservableCollection<AccProjectModel> projects = new();

        [ObservableProperty] private AccHubModel selectedHub;
        [ObservableProperty] private AccProjectModel selectedProject;

        [ObservableProperty] private AccFolderModel accRootFolder;
        [ObservableProperty] private bool isLoading;
        [ObservableProperty] private bool isAuthenticated;

        [ObservableProperty] private FileSystemItemModel selectedLocalFolder;
        [ObservableProperty] private AccFolderModel selectedAccTargetFolder;

        [ObservableProperty] private bool isUploading;
        [ObservableProperty] private string uploadStatus;
        [ObservableProperty] private ObservableCollection<AccFolderModel> rootFolders = new();

        public string UploadProgress => $"File {CurrentUploadIndex} of {TotalFilesToUpload}";


        partial void OnCurrentUploadIndexChanged(int oldValue, int newValue)
    => OnPropertyChanged(nameof(UploadProgress));

        partial void OnTotalFilesToUploadChanged(int oldValue, int newValue)
            => OnPropertyChanged(nameof(UploadProgress));


        [ObservableProperty]
        private int currentUploadIndex;

        [ObservableProperty]
        private int totalFilesToUpload;

        public AccFoldersViewModel(ApsSessionManager apsSessionManager, ApsDataService apsDataService)
        {
            _apsSessionManager = apsSessionManager;
            DataService = apsDataService;
        }

        [RelayCommand]
        public async Task LoginAndLoadAsync()
        {

            IsLoading = true;

            try
            {
                var auth = new ApsAuthService();
                auth.OpenLoginInBrowser();
                string code = await auth.WaitForAuthorizationCodeAsync();
                TokenResponse tokenResponse = await auth.ExchangeCodeForTokenAsync(code);
                _apsSessionManager.SetTokens(
                            tokenResponse.access_token,
                            tokenResponse.refresh_token,
                            tokenResponse.expires_in);

                // 🔥 Update DataService with fresh token after refresh (important)
                DataService.UpdateBearerToken(_apsSessionManager.AccessToken);

                var loadedHubs = await DataService.GetHubsAsync();
                Hubs = new ObservableCollection<AccHubModel>(loadedHubs);
                IsAuthenticated = true; // ✅ trigger UI switch

                
                // Save token for future reuse
                TokenStorage.SaveToken(new StoredTokenModel
                {
                    AccessToken = tokenResponse.access_token,
                    RefreshToken = tokenResponse.refresh_token,
                    ExpiresAt = DateTime.UtcNow.AddSeconds(tokenResponse.expires_in)
                });

                // 🔥 Show Success Snackbar
                SnackbarService.ShowSuccess("Logged in successfully!");
            }
            catch
            {
                SnackbarService.ShowError("Login failed");
            }
            finally
            {
                IsLoading = false;
            }
        }

        partial void OnSelectedHubChanged(AccHubModel value)
        {
            if (value != null)
                LoadProjectsAsync(value.Id);
        }

        /// <summary>
        /// Fetching the project list from ACC account
        /// </summary>
        /// <param name="hubId"></param>
        private async void LoadProjectsAsync(string hubId)
        {
            IsLoading = true;

            try
            {
                var loadedProjects = await DataService.GetProjectsAsync(hubId);
                Projects = new ObservableCollection<AccProjectModel>(loadedProjects);
            }
            finally
            {
                IsLoading = false;
            }
        }

        partial void OnSelectedProjectChanged(AccProjectModel project)
        {
            LoadRootFolderAsync(project);
        }

        public async void LoadRootFolderAsync(AccProjectModel project)
        {
            if (DataService == null || project == null || string.IsNullOrEmpty(project.RootFolderId))
                return;

            IsLoading = true;

            try
            {
                var topFolders = await DataService.GetFolderContentsAsync(project.Id, project.RootFolderId);
                var projectFilesFolder = topFolders.FirstOrDefault(f => f.Name == "Project Files");

                // Always initialize Children — even if it'll stay empty
                projectFilesFolder.Children = new ObservableCollection<AccFolderModel>();

                // Check if it has child folders
                var subFolders = await DataService.GetFolderContentsAsync(project.Id, projectFilesFolder.Id);
                var foldersOnly = subFolders.Where(f => f.Type == "folders");

                foreach (var folder in foldersOnly)
                {
                    folder.Children = new ObservableCollection<AccFolderModel>();

                    bool hasSub = await HasChildrenAsync(project.Id, folder.Id);
                    if (hasSub)
                        folder.Children.Add(null); // only for child folders, not root

                    projectFilesFolder.Children.Add(folder);
                }

                RootFolders.Clear();
                RootFolders.Add(projectFilesFolder);
            }
            catch (Exception ex)
            {
                throw new Exception($"[Loading Folders] {ex.Message}", ex);                
            }
            finally
            {
                IsLoading = false;
            }
        }



        /// <summary>
        /// Checks if a folder has children without loading all of them
        /// </summary>
        private async Task<bool> HasChildrenAsync(string projectId, string folderId)
        {
            var children = await DataService.GetFolderContentsAsync(projectId, folderId);
            return children.Any();
        }



        /// <summary>
        /// fetch folders on select
        /// </summary>
        /// <param name="parentId"></param>
        /// <returns></returns>
        public async Task<ObservableCollection<AccFolderModel>> LoadSubFoldersAsync(string parentId)
        {
            var allItems = await DataService.GetFolderContentsAsync(SelectedProject.Id, parentId);

            var folders = allItems.Where(f => f.Type == "folders").ToList();

            foreach (var folder in folders)
            {
                folder.Children = new ObservableCollection<AccFolderModel>();

                if (await HasChildrenAsync(SelectedProject.Id, folder.Id))
                {
                    folder.Children.Add(null); // lazy loading marker
                }
            }

            return new ObservableCollection<AccFolderModel>(folders);
        }


        public async Task<bool> TryLoginWithSavedTokenAsync(string token)
        {
            try
            {             
                var loadedHubs = await DataService.GetHubsAsync(); // 🔐 Validates token
                Hubs = new ObservableCollection<AccHubModel>(loadedHubs);
                IsAuthenticated = true;
                return true;
            }
            catch
            {
                TokenStorage.ClearToken(); // 🔒 Expired or invalid
                return false;
            }
        }

        public void InitializeDataService(string accessToken)
        {
            DataService = new ApsDataService(accessToken);
        }
        public void ClearSession()
        {
            Hubs.Clear();
            IsAuthenticated = false;
        }





    }
}
