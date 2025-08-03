using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading.Tasks;
using System.Collections.Generic;
using ACG_BulkFoldersUpload.Models;
using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using ACG_Bridge.Models;
using ACG_Bridge.Const;
using Microsoft.VisualBasic.Logging;
using System.Windows;
using MessageBox = System.Windows.MessageBox;
using ACG_BulkFoldersUpload.Helpers;
using System.Net.NetworkInformation;

namespace ACG_BulkFoldersUpload.Services
{
    public class ApsDataService
    {
        private readonly HttpClient _client;
      
        public ApsDataService(string accessToken)
        {
            _client = new HttpClient();
            _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            _client.Timeout = Timeout.InfiniteTimeSpan;

            //_client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        }

        public async Task<List<AccHubModel>> GetHubsAsync()
        {
            var response = await _client.GetAsync("https://developer.api.autodesk.com/project/v1/hubs");
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync();
            var result = JsonDocument.Parse(json);

            var hubs = new List<AccHubModel>();
            foreach (var item in result.RootElement.GetProperty("data").EnumerateArray())
            {
                hubs.Add(new AccHubModel
                {
                    Id = item.GetProperty("id").GetString(),
                    Name = item.GetProperty("attributes").GetProperty("name").GetString()
                });
            }
            return hubs;
        }

        public async Task<List<AccProjectModel>> GetProjectsAsync(string hubId)
        {
            var url = $"https://developer.api.autodesk.com/project/v1/hubs/{hubId}/projects";
            var response = await _client.GetAsync(url);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync();
            var result = JsonDocument.Parse(json);

            var projects = new List<AccProjectModel>();
            foreach (var item in result.RootElement.GetProperty("data").EnumerateArray())
            {
                projects.Add(new AccProjectModel
                {
                    Id = item.GetProperty("id").GetString(),
                    Name = item.GetProperty("attributes").GetProperty("name").GetString(),
                    RootFolderId = item.GetProperty("relationships").GetProperty("rootFolder").GetProperty("data").GetProperty("id").GetString()
                });
            }
            return projects;
        }
        public async Task<List<AccFolderModel>> GetTopFoldersAsync(string projectId,string hub_id)
        {
            try
            {
                
                // Step 1: Dynamically detect accessible top-level folders
                var accessibleFolders = await GetAccessibleTopFoldersAsync(projectId, hub_id);

                if (!accessibleFolders.Any())
                {                

                    SnackbarService.ShowError($"No accessible folders found. Please contact your project administrator.");

                    return new List<AccFolderModel>();
                }

                return accessibleFolders;
            }
            catch (Exception ex)
            {
                var logPath = LogPaths.CreateLogFilePath("ACG_Bridge_ErrorLog");

                File.AppendAllText(logPath, $"{DateTime.Now}: {ex.Message}\n{ex.StackTrace}\n\n");

                SnackbarService.ShowError($"An unexpected error occurred while retrieving folders. Please check the logs.");

                return new List<AccFolderModel>();
            }
        }
        private async Task<List<AccFolderModel>> GetAccessibleTopFoldersAsync(string projectId,string hub_id)
        {
            var url = $"https://developer.api.autodesk.com/project/v1/hubs/{hub_id}/projects/{projectId}/topFolders";
            try
            {
                var response = await _client.GetAsync(url);
                response.EnsureSuccessStatusCode();

                var json = await response.Content.ReadAsStringAsync();
                var result = JsonDocument.Parse(json);

                var allTopFolders = new List<AccFolderModel>();
                foreach (var item in result.RootElement.GetProperty("data").EnumerateArray())
                {
                    var id = item.GetProperty("id").GetString();
                    var name = item.GetProperty("attributes").GetProperty("name").GetString();

                    allTopFolders.Add(new AccFolderModel
                    {
                        Id = id,
                        Name = name,
                        Type = "folders"
                    });
                }

                // Step 2: Check each folder for accessibility in parallel
                var accessibleFolders = new List<AccFolderModel>();
                var tasks = allTopFolders.Select(async folder =>
                {
                    if (await IsFolderAccessibleAsync(projectId, folder.Id))
                    {
                        lock (accessibleFolders) // Ensure thread safety
                        {
                            accessibleFolders.Add(folder);
                        }
                    }
                });

                await Task.WhenAll(tasks); // Wait for all tasks to complete

                if (accessibleFolders.Count == 0)
                {
             
                    SnackbarService.ShowError($"❌ No accessible folders found. Please contact your project administrator.");

                }

                return accessibleFolders;
            }
            catch (Exception ex)
            {
                var logPath = LogPaths.CreateLogFilePath("ACG_Bridge_ErrorLog");

                File.AppendAllText(logPath, $"{DateTime.Now}: {ex.Message}\n{ex.StackTrace}\n\n");
                return new List<AccFolderModel>();
            }
        }
        // Helper Method: Check if the user can access a specific folder
        private async Task<bool> IsFolderAccessibleAsync(string projectId, string folderId)
        {
            var url = $"https://developer.api.autodesk.com/data/v1/projects/{projectId}/folders/{folderId}/contents";
            try
            {
                var response = await _client.GetAsync(url);
                return response.IsSuccessStatusCode; // Accessible if not forbidden
            }
            catch (HttpRequestException ex)
            {
                var logPath = LogPaths.CreateLogFilePath("ACG_Bridge_ErrorLog");

                File.AppendAllText(logPath, $"{DateTime.Now}: {ex.Message}\n{ex.StackTrace}\n\n");
                return false;
            }
        }

        public async Task<List<AccFolderModel>> GetFolderContentsAsync(string projectId, string folderId)
        {
            var url = $"https://developer.api.autodesk.com/data/v1/projects/{projectId}/folders/{folderId}/contents";
            try
            {
                var response = await _client.GetAsync(url);

                if (!response.IsSuccessStatusCode)
                {
                    // Enhanced Error Logging
                    var errorDetails = await response.Content.ReadAsStringAsync();
                   
                    var logPath = LogPaths.CreateLogFilePath("ACG_Bridge_ErrorLog");

                    File.AppendAllText(logPath, $"{DateTime.Now}: {response.StatusCode}\n{url}\n{errorDetails}\n\n");
                   
                    SnackbarService.ShowError($"❌ Failed to get folder contents,Check logs.");
                    return new List<AccFolderModel>();
                }

                var json = await response.Content.ReadAsStringAsync();
                var result = JsonDocument.Parse(json);

                var folders = new List<AccFolderModel>();

                foreach (var item in result.RootElement.GetProperty("data").EnumerateArray())
                {
                    if (item.GetProperty("type").GetString() == "folders")
                    {
                        var id = item.GetProperty("id").GetString();
                        var name = item.GetProperty("attributes").GetProperty("name").GetString();

                        var folder = new AccFolderModel
                        {
                            Id = id,
                            Name = name,
                            Type = "folders"
                        };

                        folder.Children.Add(null); // 🔥 Lazy loading placeholder

                        folders.Add(folder);
                    }
                }

                return folders;
            }
            catch (Exception ex)
            {
                // Log any unexpected errors
               
                var logPath = LogPaths.CreateLogFilePath("ACG_Bridge_ErrorLog");

                File.AppendAllText(logPath, $"{DateTime.Now}: {ex.Message}\n{ex.StackTrace}\n\n");
              
                SnackbarService.ShowError($"❌ Failed to get folder contents,Check logs.");
                return new List<AccFolderModel>();
            }
        }


        public async Task<AccFolderModel> BuildFolderTreeAsync(string projectId, string folderId)
        {
            var root = new AccFolderModel { Id = folderId, Name = "Root Folder" };
            await BuildRecursively(projectId, root);
            return root;
        }

        private async Task BuildRecursively(string projectId, AccFolderModel parent)
        {
            var children = await GetFolderContentsAsync(projectId, parent.Id);
            parent.Children = new ObservableCollection<AccFolderModel>(children);


            foreach (var child in children)
            {
                await BuildRecursively(projectId, child); // recursion
            }
        }

        public async Task UploadFileAsync(string projectId, string folderId, string filePath)
        {
            string fileName = Path.GetFileName(filePath);

            // Step 1: Request a storage location
            var storageUrn = await CreateStorageLocationAsync(projectId, folderId, fileName);

            // Step 2: Upload file to OSS
            await UploadToOssAsync(storageUrn, filePath);

            // Step 3: Create a version entry
            await CreateFileVersionAsync(projectId, folderId, fileName, storageUrn);
        }
        private async Task<string> CreateStorageLocationAsync(string projectId, string folderId, string fileName)
        {
            var url = $"https://developer.api.autodesk.com/data/v1/projects/{projectId}/storage";

            var payload = new
            {
                jsonapi = new { version = "1.0" },
                data = new
                {
                    type = "objects",
                    attributes = new { name = fileName },
                    relationships = new
                    {
                        target = new
                        {
                            data = new
                            {
                                type = "folders",
                                id = folderId
                            }
                        }
                    }
                }
            };

            var jsonContent = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8);
            jsonContent.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.api+json");

            var response = await _client.PostAsync(url, jsonContent);
            var json = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
                throw new Exception($"Storage creation failed: {json}");

            var doc = JsonDocument.Parse(json);
            var urn = doc.RootElement.GetProperty("data").GetProperty("id").GetString(); // Format: urn:adsk.objects:os.object:BUCKET/filename
            return urn;
        }

        private async Task UploadToOssAsync(string storageUrn, string filePath)
        {
            var (bucket, objectKey) = ParseStorageUrn(storageUrn);

            // Step 1: Get signed S3 URL
            var signedUrlResponse = await _client.GetAsync(
                $"https://developer.api.autodesk.com/oss/v2/buckets/{bucket}/objects/{objectKey}/signeds3upload");

            var signedUrlJson = await signedUrlResponse.Content.ReadAsStringAsync();
            if (!signedUrlResponse.IsSuccessStatusCode)
                throw new Exception($"Failed to get signed S3 URL: {signedUrlResponse.StatusCode}: {signedUrlJson}");

            using var doc = JsonDocument.Parse(signedUrlJson);
            var urlsElement = doc.RootElement.GetProperty("urls");

            if (urlsElement.ValueKind != JsonValueKind.Array || urlsElement.GetArrayLength() == 0)
                throw new Exception("No URLs returned in signed S3 upload response.");

            var uploadUrl = urlsElement[0].GetString(); // Use first URL
            var uploadKey = doc.RootElement.GetProperty("uploadKey").GetString();


            // Step 2: Upload the file to the signed URL
            using var fileStream = File.OpenRead(filePath);
            using var putClient = new HttpClient(); // Note: this must be a separate client, no auth header needed
            var putContent = new StreamContent(fileStream);
            putContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

            var uploadResponse = await putClient.PutAsync(uploadUrl, putContent);
            if (!uploadResponse.IsSuccessStatusCode)
            {
                var error = await uploadResponse.Content.ReadAsStringAsync();
                throw new Exception($"File upload failed to signed URL: {uploadResponse.StatusCode}: {error}");
            }
            else
            {
                await CompleteS3UploadAsync(storageUrn, uploadKey);

            }
        }

        private async Task CompleteS3UploadAsync(string storageUrn, string uploadKey)
        {
            var (bucket, objectKey) = ParseStorageUrn(storageUrn);
            var url = $"https://developer.api.autodesk.com/oss/v2/buckets/{bucket}/objects/{objectKey}/signeds3upload";

            var payload = new
            {
                uploadKey = uploadKey
            };

            var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

            var response = await _client.PostAsync(url, content);
            var result = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
                throw new Exception($"Failed to complete S3 upload: {response.StatusCode}: {result}");
        }


        private (string bucket, string objectKey) ParseStorageUrn(string storageUrn)
        {
            // Example URN: urn:adsk.objects:os.object:wip.dm.prod/path/to/myfile.txt
            var parts = storageUrn.Split(':');
            if (parts.Length < 4)
                throw new Exception("Invalid storage URN format.");

            var bucketAndKey = parts[3]; // wip.dm.prod/filename.txt

            var slashIndex = bucketAndKey.IndexOf('/');
            if (slashIndex == -1)
                throw new Exception("Invalid bucket/key format in URN.");

            var bucket = bucketAndKey.Substring(0, slashIndex);
            var objectKey = bucketAndKey.Substring(slashIndex + 1);

            return (bucket, objectKey);
        }


        private async Task CreateFileVersionAsync(string projectId, string folderId, string fileName, string storageUrn)
        {
            var url = $"https://developer.api.autodesk.com/data/v1/projects/{projectId}/items";

            var payload = new
            {
                jsonapi = new { version = "1.0" },
                data = new
                {
                    type = "items",
                    attributes = new
                    {
                        displayName = fileName,
                        extension = new
                        {
                            type = "items:autodesk.bim360:File", // core:File is safer unless it's model data
                            version = "1.0"
                        }
                    },
                    relationships = new
                    {
                        tip = new
                        {
                            data = new
                            {
                                type = "versions",
                                id = "1"
                            }
                        },
                        parent = new
                        {
                            data = new
                            {
                                type = "folders",
                                id = folderId
                            }
                        }
                    }
                },
                included = new[]
                {
            new
            {
                type = "versions",
                id = "1",
                attributes = new
                {
                    name = fileName,
                    extension = new
                    {
                        type = "versions:autodesk.bim360:File",
                        version = "1.0"
                    }
                },
                relationships = new
                {
                    storage = new
                    {
                        data = new
                        {
                            type = "objects",
                            id = storageUrn
                        }
                    }
                }
            }
        }
            };

            var json = JsonSerializer.Serialize(payload);
            var content = new StringContent(json, Encoding.UTF8, "application/vnd.api+json");

            // Set required Accept header
            content.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.api+json");
            _client.DefaultRequestHeaders.Accept.Clear(); // <-- Important!
            _client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.api+json"));

            var response = await _client.PostAsync(url, content);
            var result = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
                throw new Exception($"Failed to create file version: {response.StatusCode} - {result}");
        }
       


        // Enhanced Method: Ensure Folder Exists with Retry
        public async Task<string> EnsureFolderExistsAsync(string projectId, string parentFolderId, string folderName, Action<string> log = null)
        {
            // Step 1: Check if the folder already exists
            var existing = await GetFolderContentsAsync(projectId, parentFolderId);
            var match = existing.FirstOrDefault(f => f.Type == "folders" && f.Name.Equals(folderName, StringComparison.OrdinalIgnoreCase));

            if (match != null)
                return match.Id;

            // Step 2: Create the folder with retry logic (up to 5 attempts)
            return await CreateFolderWithRetryAsync(projectId, parentFolderId, folderName,log, maxAttempts: 5);
        }

        // Enhanced Folder Creation with Retry Logic
        private async Task<string> CreateFolderWithRetryAsync(string projectId, string parentFolderId, string newFolderName, Action<string> log = null, int maxAttempts = 3)
        {
            int delay = 1000; // Initial delay (1 second)
            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                try
                {
                     log?.Invoke($"🚀 Creating folder '{newFolderName}' (attempt {attempt}/{maxAttempts})...");

                    var url = $"https://developer.api.autodesk.com/data/v1/projects/{projectId}/folders";
                    var payload = new
                    {
                        jsonapi = new { version = "1.0" },
                        data = new
                        {
                            type = "folders",
                            attributes = new
                            {
                                name = newFolderName,
                                extension = new
                                {
                                    type = "folders:autodesk.bim360:Folder",
                                    version = "1.0"
                                }
                            },
                            relationships = new
                            {
                                parent = new
                                {
                                    data = new
                                    {
                                        type = "folders",
                                        id = parentFolderId
                                    }
                                }
                            }
                        }
                    };

                    var json = JsonSerializer.Serialize(payload);
                    var content = new StringContent(json, Encoding.UTF8);
                    content.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.api+json");

                    var response = await _client.PostAsync(url, content);
                    var result = await response.Content.ReadAsStringAsync();

                    // Step 3: Handle Response
                    if (response.IsSuccessStatusCode)
                    {
                         log?.Invoke($"✅ Created folder '{newFolderName}' successfully.");
                        var doc = JsonDocument.Parse(result);
                        return doc.RootElement.GetProperty("data").GetProperty("id").GetString();
                    }

                    // Step 4: Detect Specific Errors (500, Quota)
                    if (response.StatusCode == System.Net.HttpStatusCode.InternalServerError && result.Contains("INTERNAL_DB_ERROR"))
                    {
                         log?.Invoke($"⚠️ Database lock error creating folder '{newFolderName}' (attempt {attempt}/{maxAttempts}).");

                        if (attempt == maxAttempts)
                            throw new Exception($"Failed to create folder '{newFolderName}': {result}");

                        // Exponential backoff delay for retry
                        await Task.Delay(delay);
                        delay *= 2; // Double the delay with each retry
                        continue;
                    }

                    if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests || result.Contains("Quota limit exceeded"))
                    {
                         log?.Invoke($"⚠️ Quota limit exceeded for folder '{newFolderName}' (attempt {attempt}/{maxAttempts}).");

                        if (attempt == maxAttempts)
                            throw new Exception($"Failed to create folder '{newFolderName}' due to quota limit.");

                        // Exponential backoff delay for retry
                        await Task.Delay(delay);
                        delay *= 2;
                        continue;
                    }

                    // Other Errors (Directly logged and thrown)
                    throw new Exception($"Failed to create folder '{newFolderName}': {result}");
                }
                catch (Exception ex)
                {
                     log?.Invoke($"❌ Error creating folder '{newFolderName}' (attempt {attempt}/{maxAttempts}): {ex.Message}");

                    if (attempt == maxAttempts)
                        throw new Exception($"Failed to create folder '{newFolderName}' after {maxAttempts} attempts: {ex.Message}");

                    // Delay before next attempt
                    await Task.Delay(delay);
                    delay *= 2;
                }
            }

            throw new Exception($"Failed to create folder '{newFolderName}' after {maxAttempts} attempts.");
        }

       


        public void UpdateBearerToken(string newAccessToken)
        {
            if (_client.DefaultRequestHeaders.Contains("Authorization"))
            {
                _client.DefaultRequestHeaders.Remove("Authorization");
            }

            _client.DefaultRequestHeaders.Add("Authorization", "Bearer " + newAccessToken);
        }



        public async Task UploadLargeFileInChunksAsync(string projectId, string folderId, string filePath, CancellationToken cancellationToken, Action<string> log, ApsSessionManager sessionManager)
        {           
           // await sessionManager.EnsureTokenValidAsync();

            long fileSize = new FileInfo(filePath).Length;
            var chunkSize = UploadConfig.ChunkSize;
            int totalParts = (int)Math.Ceiling((double)fileSize / chunkSize);

            var fileInfo = new FileInfo(filePath);
            var fileName = Path.GetFileName(filePath);

            log?.Invoke($"📦 Starting multipart upload for {fileName} ({fileInfo.Length / 1024 / 1024} MB)");

            // 🔹 Step 1: Create storage and extract info
            var storageUrn = await CreateStorageLocationAsync(projectId, folderId, fileName);
            var (bucket, objectKey) = ParseStorageUrn(storageUrn);

            // 🔹 Step 2: Get signed upload URLs and uploadKey
            var signedResult = await GetSignedMultipartUploadUrlsAsync(storageUrn, totalParts, bucket, objectKey);
            var uploadKey = signedResult.UploadKey;
            var urls = signedResult.Urls;

            // 🔹 Step 3: Upload chunks
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read);
            for (int part = 0; part < totalParts; part++)
            {
                cancellationToken.ThrowIfCancellationRequested(); //Cancel trigger

                //// ✅ Refresh token if needed (every chunk)
                //if (sessionManager != null)
                //{
                //   var isValid= await sessionManager.EnsureTokenValidAsync();
                //    log?.Invoke($"Is token valid: {isValid}");
                //}

                var buffer = new byte[Math.Min(chunkSize, fileInfo.Length - fs.Position)];
                await fs.ReadAsync(buffer, 0, buffer.Length);

                int retries = 0;
                bool success = false;

                while (!success && retries < 3)
                {

                    try
                    {
                        using var content = new ByteArrayContent(buffer);
                        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

                        using var putClient = new HttpClient();
                        var response = await putClient.PutAsync(urls[part], content);
                        if (response.IsSuccessStatusCode)
                        {
                            log?.Invoke($"✅ Chunk {part + 1}/{totalParts} uploaded for {fileName}");
                            success = true;
                        }
                        else
                        {
                            var error = await response.Content.ReadAsStringAsync();
                            log?.Invoke($"❌ Chunk {part + 1}/{totalParts} upload failed: {error}");

                            // 🔥 Detect URL Expiry Error and get new URLs
                            if (error.Contains("Request has expired"))
                            {
                                log?.Invoke($"🔁 Chunk {part + 1} URL expired, refreshing signed URL...");
                                signedResult = await GetSignedMultipartUploadUrlsAsync(storageUrn, totalParts, bucket, objectKey);
                            }
                        }

                    }
                    catch (OperationCanceledException)
                    {
                        log?.Invoke($"❌ Large file upload canceled: {fileInfo.Name}");
                        return;
                    }
                    catch (Exception ex)
                    {
                        retries++;
                        if (retries == 3)
                        {
                            log?.Invoke($"❌ Chunk {part + 1}/{totalParts} failed permanently: {ex.Message}");
                            throw new Exception($"❌ Chunk {part + 1}/{totalParts} failed permanently");
                        }
                        else
                        {
                            log?.Invoke($"🔁 Retrying chunk {part + 1} (Attempt {retries}/3)");
                            await Task.Delay(1000);
                        }
                    }
                }
            }

            // 🔹 Step 4: Finalize with batchcompleteupload
            log?.Invoke($"📨 Completing multipart upload for {fileName}...");
            await BatchCompleteUploadAsync(bucket, objectKey, uploadKey);

            // 🔹 Step 5: Create version
            log?.Invoke($"📝 Registering file version for {fileName}...");
            await CreateFileVersionAsync(projectId, folderId, fileName, storageUrn);
            log?.Invoke($"✅ Upload complete for {fileName}");
        }

     
        private async Task BatchCompleteUploadAsync(string bucket, string objectKey, string uploadKey)
        {
            var url = $"https://developer.api.autodesk.com/oss/v2/buckets/{bucket}/objects/batchcompleteupload";

            var payload = new
            {
                requests = new[]
                {
            new
            {
                objectKey = objectKey,
                uploadKey = uploadKey
            }
        }
            };

            var json = JsonSerializer.Serialize(payload);
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            var response = await _client.PostAsync(url, content);
            var result = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
                throw new Exception($"❌ Finalization failed: {response.StatusCode} {result}");
        }





        public async Task UploadSmallFileAsync(string projectId, string folderId, string filePath)
        {
            try
            {
                var storageUrn = await CreateStorageLocationAsync(projectId, folderId, Path.GetFileName(filePath));
                var signedUrl = await GetSignedUploadUrlAsync(storageUrn);

                using var content = new StreamContent(File.OpenRead(filePath));
                content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

                // 🔥 Use a fresh client
                using var putClient = new HttpClient();
                var response = await putClient.PutAsync(signedUrl, content);

                if (!response.IsSuccessStatusCode)
                {
                    var error = await response.Content.ReadAsStringAsync();
                    throw new Exception($"Upload failed: {response.StatusCode}: {error}");
                }

                await CreateFileVersionAsync(projectId, folderId, Path.GetFileName(filePath), storageUrn);
            }
            catch (Exception ex)
            {

                throw new Exception($"SU-Failed: {ex.Message}");
            }

        }


        private async Task<SignedUploadResult> GetSignedMultipartUploadUrlsAsync(string storageUrn, int totalParts, string bucket, string objectKey)
        {


            var partsUrl = $"https://developer.api.autodesk.com/oss/v2/buckets/{bucket}/objects/{objectKey}/signeds3upload?parts={totalParts}&minutesExpiration=10";

            var request = new HttpRequestMessage(HttpMethod.Get, partsUrl);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            var response = await _client.SendAsync(request);

            var json = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
                throw new Exception($"Failed to get signed multipart upload URLs: {response.StatusCode} {json}");

            var doc = JsonDocument.Parse(json);
            var uploadKey = doc.RootElement.GetProperty("uploadKey").GetString() ?? string.Empty;

            var urls = doc.RootElement
                .GetProperty("urls")
                .EnumerateArray()
                .Select(e => e.GetString() ?? string.Empty)
                .ToList();

            return new SignedUploadResult
            {
                UploadKey = uploadKey,
                Urls = urls
            };
        }


        private async Task<string> GetSignedUploadUrlAsync(string storageUrn)
        {
            var (bucket, objectKey) = ParseStorageUrn(storageUrn);

            var signedUrlEndpoint = $"https://developer.api.autodesk.com/oss/v2/buckets/{bucket}/objects/{objectKey}/signeds3upload";

            var response = await _client.GetAsync(signedUrlEndpoint);
            var json = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
                throw new Exception($"Failed to get signed upload URL: {response.StatusCode} {json}");

            var doc = JsonDocument.Parse(json);

            var urls = doc.RootElement
                .GetProperty("urls")
                .EnumerateArray()
                .Select(e => e.GetString())
                .ToList();

            if (!urls.Any())
                throw new Exception("No signed URLs returned for small file upload.");

            return urls.First(); // 🔥 Use the first URL
        }




    }


}
