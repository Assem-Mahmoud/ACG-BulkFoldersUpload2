using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using ACG_BulkFoldersUpload.Services;

namespace ACG_BulkFoldersUpload.Helpers
{
    public static class TokenStorage
    {
        private static readonly string TokenFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ACG_Bridge", "token.json");

        public static void SaveToken(StoredTokenModel token)
        {
            var folder = Path.GetDirectoryName(TokenFile);
            if (!Directory.Exists(folder))
                Directory.CreateDirectory(folder);

            var json = JsonSerializer.Serialize(token, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(TokenFile, json);
        }

        public static StoredTokenModel? LoadToken()
        {
            if (!File.Exists(TokenFile))
                return null;

            var json = File.ReadAllText(TokenFile);
            return JsonSerializer.Deserialize<StoredTokenModel>(json);
        }

        public static void ClearToken()
        {
            if (File.Exists(TokenFile))
                File.Delete(TokenFile);
        }
    }

}
