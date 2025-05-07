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

namespace ACG_BulkFoldersUpload.Services
{
    public class ApsDataService
    {
        private readonly HttpClient _client;
        private string? _currentUploadKey; // 👈 Store uploadKey for commit the multi upload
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
        public async Task<string> GetTopFolderIdAsync(string projectId)
        {
            var url = $"https://developer.api.autodesk.com/data/v1/projects/{projectId}/topFolders";
            var response = await _client.GetAsync(url);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonDocument.Parse(json);

            var folderId = result.RootElement.GetProperty("data")[0].GetProperty("id").GetString();
            return folderId;
        }

        public async Task<List<AccFolderModel>> GetFolderContentsAsync(string projectId, string folderId)
        {
            var url = $"https://developer.api.autodesk.com/data/v1/projects/{projectId}/folders/{folderId}/contents";
            var response = await _client.GetAsync(url);
            response.EnsureSuccessStatusCode();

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
        private async Task CreateFileVersionWithRetryAsync(string projectId, string folderId, string fileName, string storageUrn)
        {
            const int maxRetries = 3;
            int retryCount = 0;

            while (true)
            {
                try
                {
                    await CreateFileVersionAsync(projectId, folderId, fileName, storageUrn);
                    break; // ✅ Success
                }
                catch (Exception ex)
                {
                    if (ex.Message.Contains("ERR_INVALID_STORAGE_URN") && retryCount < maxRetries)
                    {
                        retryCount++;
                        await Task.Delay(3000); // 🔥 Wait 3 seconds then retry
                        continue;
                    }
                    else
                    {
                        throw; // ❌ Other errors, rethrow
                    }
                }
            }
        }


        public async Task<string> EnsureFolderExistsAsync(string projectId, string parentFolderId, string folderName)
        {
            var existing = await GetFolderContentsAsync(projectId, parentFolderId);

            var match = existing.FirstOrDefault(f => f.Type == "folders" && f.Name.Equals(folderName, StringComparison.OrdinalIgnoreCase));

            if (match != null)
                return match.Id;

            // If not found, create it
            return await CreateFolderAsync(projectId, parentFolderId, folderName);
        }

        public async Task<string> CreateFolderAsync(string projectId, string parentFolderId, string newFolderName)
        {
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

            if (!response.IsSuccessStatusCode)
                throw new Exception($"Failed to create folder '{newFolderName}': {result}");

            var doc = JsonDocument.Parse(result);
            return doc.RootElement.GetProperty("data").GetProperty("id").GetString();
        }

        public void UpdateBearerToken(string newAccessToken)
        {
            if (_client.DefaultRequestHeaders.Contains("Authorization"))
            {
                _client.DefaultRequestHeaders.Remove("Authorization");
            }

            _client.DefaultRequestHeaders.Add("Authorization", "Bearer " + newAccessToken);
        }



        public async Task UploadLargeFileInChunksAsync(string projectId, string folderId, string filePath, Action<string> log = null, ApsSessionManager sessionManager = null)
        {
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
                // ✅ Refresh token if needed (every chunk)
                if (sessionManager != null)
                {
                   var isValid= await sessionManager.EnsureTokenValidAsync();
                    log?.Invoke($"Is token valid: {isValid}");
                }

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

                        if (!response.IsSuccessStatusCode)
                            throw new Exception($"Chunk {part + 1} upload failed: {await response.Content.ReadAsStringAsync()}");

                        log?.Invoke($"✅ Chunk {part + 1}/{totalParts} uploaded for {fileName}");

                        success = true;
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

        private async Task CompleteMultipartUploadAsync(string bucket)
        {

            var url = $"https://developer.api.autodesk.com/oss/v2/buckets/{bucket}/objects/batchcompleteupload";

            var payload = new StringContent("{}", Encoding.UTF8, "application/json");

            var response = await _client.PostAsync(url, payload);

            if (!response.IsSuccessStatusCode)
                throw new Exception($"Failed to complete multipart upload: {await response.Content.ReadAsStringAsync()}");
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


            var partsUrl = $"https://developer.api.autodesk.com/oss/v2/buckets/{bucket}/objects/{objectKey}/signeds3upload?parts={totalParts}&minutesExpiration=5";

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
