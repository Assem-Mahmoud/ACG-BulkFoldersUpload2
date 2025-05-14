using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Web;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Net;

namespace ACG_BulkFoldersUpload.Services
{
    public class ApsAuthService
    {
        private const string ClientId = "ydziuGXs58FCuGwGBog2rc0jH2N8PxZHdIv7pLnAK9HKGu9b";
        private const string RedirectUri = "http://localhost:3000/callback";
        private const string Scopes = "data:read data:write data:create account:read";
        private string? _codeVerifier;
        private string? _codeChallenge;

        public string? AccessToken { get; private set; }
        public string? RefreshToken { get; private set; }
        public DateTime TokenExpiresAt { get; private set; }

        public string BuildLoginUrl()
        {
            GeneratePkceParameters();

            var scopeEncoded = Uri.EscapeDataString(Scopes);
            return $"https://developer.api.autodesk.com/authentication/v2/authorize?response_type=code" +
                   $"&client_id={ClientId}" +
                   $"&redirect_uri={Uri.EscapeDataString(RedirectUri)}" +
                   $"&scope={scopeEncoded}" +
                   $"&code_challenge={_codeChallenge}&code_challenge_method=S256";
        }
        public void GeneratePkceParameters()
        {
            using var rng = new RNGCryptoServiceProvider();
            byte[] bytes = new byte[64];
            rng.GetBytes(bytes);

            _codeVerifier = Convert.ToBase64String(bytes)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');

            using var sha256 = SHA256.Create();
            byte[] challengeBytes = sha256.ComputeHash(Encoding.ASCII.GetBytes(_codeVerifier));
            _codeChallenge = Convert.ToBase64String(challengeBytes)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
        }

        public void OpenLoginInBrowser()
        {
            var url = BuildLoginUrl();
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }

        public async Task<TokenResponse> ExchangeCodeForTokenAsync(string code)
        {
            var tokenUrl = "https://developer.api.autodesk.com/authentication/v2/token";

            using var client = new HttpClient();
            var content = new FormUrlEncodedContent(new[]
            {
        new KeyValuePair<string, string>("grant_type", "authorization_code"),
        new KeyValuePair<string, string>("client_id", ClientId),
        new KeyValuePair<string, string>("code", code),
        new KeyValuePair<string, string>("redirect_uri", RedirectUri),
        new KeyValuePair<string, string>("code_verifier", _codeVerifier)
    });

            var request = new HttpRequestMessage(HttpMethod.Post, tokenUrl)
            {
                Content = content
            };

            request.Headers.Add("Accept", "application/json");

            var response = await client.SendAsync(request);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var tokenResponse = JsonSerializer.Deserialize<TokenResponse>(json);

            return tokenResponse;
        }



        public async Task<string> WaitForAuthorizationCodeAsync()
        {
            var listener = new HttpListener();
            listener.Prefixes.Add("http://localhost:3000/callback/");
            listener.Start();

            var context = await listener.GetContextAsync(); // Wait for redirect

            var query = context.Request.QueryString;
            string code = query["code"];

            string responseString = @"<html><head><title>Login Complete</title><script>setTimeout(function(){window.open('','_self','');window.close();},1000);</script></head><body><h2>You are logged in,You can now return to the app.</h2></body></html>";
            byte[] buffer = Encoding.UTF8.GetBytes(responseString);
            context.Response.ContentLength64 = buffer.Length;
            await context.Response.OutputStream.WriteAsync(buffer);
            context.Response.Close();

            listener.Stop();
            return code;
        }

        public async Task<TokenResponse> ExchangeRefreshTokenAsync(string refreshToken)
        {
            var client = new HttpClient();

            var values = new Dictionary<string, string>
    {
        { "grant_type", "refresh_token" },
        { "refresh_token", refreshToken },
        { "client_id", ClientId},
        { "scope", "data:read data:write" } // ⬅️ required, specify scopes
    };

            var content = new FormUrlEncodedContent(values);

            var request = new HttpRequestMessage(HttpMethod.Post, "https://developer.api.autodesk.com/authentication/v2/token")
            {
                Content = content
            };

            request.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));

            var response = await client.SendAsync(request);
            var responseString = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
                throw new Exception($"Failed to refresh token: {responseString}");

            var tokenData = JsonSerializer.Deserialize<TokenResponse>(responseString, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });

            return tokenData;
        }



    }
    public class TokenResponse
    {
        public string? access_token { get; set; }
        public string? refresh_token { get; set; }
        public string? token_type { get; set; }
        public int expires_in { get; set; }
    }

    public class StoredTokenModel
    {
        public string? AccessToken { get; set; }
        public string? RefreshToken { get; set; }
        public DateTime ExpiresAt { get; set; }
    }
}
