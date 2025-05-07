using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ACG_BulkFoldersUpload.Helpers;

namespace ACG_BulkFoldersUpload.Services
{
    public class ApsSessionManager
    {
        public string AccessToken { get; private set; }
        public string RefreshToken { get; private set; }
        public DateTime TokenExpiresAt { get; private set; }

        private readonly ApsAuthService _authService;

        public ApsSessionManager(ApsAuthService authService)
        {
            _authService = authService;
        }

        public void SetTokens(string accessToken, string refreshToken, int expiresInSeconds)
        {
            AccessToken = accessToken;
            RefreshToken = refreshToken;
            TokenExpiresAt = DateTime.UtcNow.AddSeconds(expiresInSeconds);
        }

        public async Task<bool> EnsureTokenValidAsync()
        {
            //if (TokenExpiresAt == default || TokenExpiresAt < DateTime.UtcNow)
            //{
            //    return false;
            //}

            // Refresh proactively if close to expiry
            if (DateTime.UtcNow > TokenExpiresAt.AddMinutes(-2))
            {
                try
                {
                    var response = await _authService.ExchangeRefreshTokenAsync(RefreshToken);
                    SetTokens(response.access_token, response.refresh_token, response.expires_in);                    
                    // 🔥 Update TokenStorage with new token data
                    TokenStorage.SaveToken(new StoredTokenModel
                    {
                        AccessToken = AccessToken,
                        RefreshToken = RefreshToken,
                        ExpiresAt = TokenExpiresAt
                    });
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            return true;
        }

    }

}
