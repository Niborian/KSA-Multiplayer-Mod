using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace KSA.Mods.Multiplayer
{
    public sealed class BrowserAuthManager
    {
        private const string DeviceCodeGrant =
            "urn:ietf:params:oauth:grant-type:device_code";
        private const string RefreshTokenGrant = "refresh_token";
        private const int SwMinimize = 6;
        private const int SwRestore = 9;
        private static readonly HttpClient Http =
            new() { Timeout = TimeSpan.FromSeconds(20) };
        private IntPtr _gameWindow;

        public bool IsBusy { get; private set; }
        public bool IsAuthenticated => !string.IsNullOrWhiteSpace(AccessToken);
        public string? Username { get; private set; }
        public string? AccessToken { get; private set; }
        private string? RefreshToken { get; set; }
        public IReadOnlyList<string> Groups { get; private set; } =
            Array.Empty<string>();
        public bool HasSavedLogin => AuthTokenStore.Exists;
        public string Status { get; private set; } =
            "Sign in with LLDAP to connect";
        public string? Error { get; private set; }

        public async Task<bool> SignInAsync(
            string issuer,
            string clientId,
            string displayName,
            CancellationToken cancellationToken = default)
        {
            if (IsBusy) return false;
            IsBusy = true;
            Error = null;
            Status = "Checking saved login...";

            try
            {
                string issuerRoot = issuer.TrimEnd('/');
                if (await TryRestoreSessionAsync(
                        issuerRoot,
                        clientId,
                        cancellationToken))
                {
                    Status = $"Signed in as {Username}";
                    return true;
                }

                Status = $"Opening {displayName}...";
                using HttpResponseMessage deviceResponse = await Http.PostAsync(
                    $"{issuerRoot}/api/oidc/device-authorization",
                    new FormUrlEncodedContent(new Dictionary<string, string>
                    {
                        ["client_id"] = clientId,
                        ["scope"] =
                            "openid profile email groups offline_access"
                    }),
                    cancellationToken);
                deviceResponse.EnsureSuccessStatusCode();

                using JsonDocument deviceJson = JsonDocument.Parse(
                    await deviceResponse.Content.ReadAsStringAsync(
                        cancellationToken));
                string deviceCode =
                    ReadRequiredString(deviceJson.RootElement, "device_code");
                string userCode =
                    ReadRequiredString(deviceJson.RootElement, "user_code");
                string verificationUri =
                    ReadString(
                        deviceJson.RootElement,
                        "verification_uri_complete")
                    ?? ReadRequiredString(
                        deviceJson.RootElement,
                        "verification_uri");
                int expiresIn =
                    ReadInt(deviceJson.RootElement, "expires_in", 600);
                int interval = Math.Max(
                    1,
                    ReadInt(deviceJson.RootElement, "interval", 5));

                MinimizeGameWindow();
                Process.Start(
                    new ProcessStartInfo(verificationUri)
                    {
                        UseShellExecute = true
                    });
                Status =
                    $"Approve sign-in in your browser (code {userCode})...";

                using var timeout =
                    CancellationTokenSource.CreateLinkedTokenSource(
                        cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(expiresIn));

                while (AccessToken == null)
                {
                    await Task.Delay(
                        TimeSpan.FromSeconds(interval),
                        timeout.Token);
                    using HttpResponseMessage tokenResponse =
                        await Http.PostAsync(
                            $"{issuerRoot}/api/oidc/token",
                            new FormUrlEncodedContent(
                                new Dictionary<string, string>
                                {
                                    ["grant_type"] = DeviceCodeGrant,
                                    ["client_id"] = clientId,
                                    ["device_code"] = deviceCode
                                }),
                            timeout.Token);
                    string tokenBody =
                        await tokenResponse.Content.ReadAsStringAsync(
                            timeout.Token);
                    using JsonDocument tokenJson =
                        JsonDocument.Parse(tokenBody);

                    if (tokenResponse.IsSuccessStatusCode)
                    {
                        ReadTokens(tokenJson.RootElement);
                        break;
                    }

                    string? tokenError =
                        ReadString(tokenJson.RootElement, "error");
                    if (tokenError == "authorization_pending")
                        continue;
                    if (tokenError == "slow_down")
                    {
                        interval += 5;
                        continue;
                    }
                    if (tokenError == "access_denied")
                        throw new InvalidOperationException(
                            "Authelia login was denied.");
                    if (tokenError == "expired_token")
                        throw new InvalidOperationException(
                            "The Authelia login code expired.");
                    throw new InvalidOperationException(
                        "Authelia token request failed: " +
                        (tokenError ?? tokenBody));
                }

                if (string.IsNullOrWhiteSpace(AccessToken))
                    throw new InvalidOperationException(
                        "Authelia returned no access token.");

                await LoadUserInfoAsync(issuerRoot, timeout.Token);
                SaveSession(issuerRoot, clientId);

                Status = $"Signed in as {Username}";
                return true;
            }
            catch (OperationCanceledException)
            {
                Error = "Browser sign-in timed out or was cancelled.";
            }
            catch (Exception ex)
            {
                Error = ex.Message;
            }
            finally
            {
                RestoreGameWindow();
                IsBusy = false;
            }

            Status = Error ?? "Sign-in failed";
            AccessToken = null;
            return false;
        }

        public void ForgetSavedLogin()
        {
            AuthTokenStore.Clear();
            AccessToken = null;
            RefreshToken = null;
            Username = null;
            Groups = Array.Empty<string>();
            Error = null;
            Status = "Saved login removed";
        }

        private async Task<bool> TryRestoreSessionAsync(
            string issuer,
            string clientId,
            CancellationToken cancellationToken)
        {
            CachedAuth? cached = AuthTokenStore.Load();
            if (cached == null ||
                !string.Equals(
                    cached.Issuer,
                    issuer,
                    StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(
                    cached.ClientId,
                    clientId,
                    StringComparison.Ordinal))
            {
                return false;
            }

            try
            {
                using HttpResponseMessage response = await Http.PostAsync(
                    $"{issuer}/api/oidc/token",
                    new FormUrlEncodedContent(new Dictionary<string, string>
                    {
                        ["grant_type"] = RefreshTokenGrant,
                        ["client_id"] = clientId,
                        ["refresh_token"] = cached.RefreshToken
                    }),
                    cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    AuthTokenStore.Clear();
                    return false;
                }

                using JsonDocument tokenJson = JsonDocument.Parse(
                    await response.Content.ReadAsStringAsync(
                        cancellationToken));
                RefreshToken = cached.RefreshToken;
                ReadTokens(tokenJson.RootElement);
                if (string.IsNullOrWhiteSpace(AccessToken))
                    return false;

                await LoadUserInfoAsync(issuer, cancellationToken);
                SaveSession(issuer, clientId);
                return true;
            }
            catch
            {
                AccessToken = null;
                RefreshToken = null;
                return false;
            }
        }

        private void ReadTokens(JsonElement tokenResponse)
        {
            AccessToken = ReadString(tokenResponse, "access_token");
            RefreshToken =
                ReadString(tokenResponse, "refresh_token") ?? RefreshToken;
        }

        private async Task LoadUserInfoAsync(
            string issuer,
            CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"{issuer}/api/oidc/userinfo");
            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", AccessToken);
            using HttpResponseMessage response =
                await Http.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            using JsonDocument userInfo = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync(cancellationToken));

            Username =
                ReadString(userInfo.RootElement, "preferred_username")
                ?? ReadString(userInfo.RootElement, "name")
                ?? ReadString(userInfo.RootElement, "sub")
                ?? throw new InvalidOperationException(
                    "Authelia returned no username.");
            Groups = ReadStrings(userInfo.RootElement, "groups");
        }

        private void SaveSession(string issuer, string clientId)
        {
            if (string.IsNullOrWhiteSpace(RefreshToken) ||
                string.IsNullOrWhiteSpace(Username))
            {
                return;
            }

            AuthTokenStore.Save(new CachedAuth
            {
                Issuer = issuer,
                ClientId = clientId,
                Username = Username,
                RefreshToken = RefreshToken
            });
        }

        private static string? ReadString(JsonElement root, string name) =>
            root.TryGetProperty(name, out JsonElement value) &&
            value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;

        private static string ReadRequiredString(
            JsonElement root,
            string name) =>
            ReadString(root, name)
            ?? throw new InvalidOperationException(
                $"Authelia returned no {name}.");

        private static int ReadInt(
            JsonElement root,
            string name,
            int fallback) =>
            root.TryGetProperty(name, out JsonElement value) &&
            value.TryGetInt32(out int result)
                ? result
                : fallback;

        private static IReadOnlyList<string> ReadStrings(
            JsonElement root,
            string name)
        {
            var values = new List<string>();
            if (root.TryGetProperty(name, out JsonElement array) &&
                array.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement value in array.EnumerateArray())
                {
                    if (value.ValueKind == JsonValueKind.String &&
                        value.GetString() is string item)
                    {
                        values.Add(item);
                    }
                }
            }
            return values;
        }

        private void MinimizeGameWindow()
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                return;

            try
            {
                using Process process = Process.GetCurrentProcess();
                _gameWindow = process.MainWindowHandle;
                if (_gameWindow != IntPtr.Zero)
                    ShowWindow(_gameWindow, SwMinimize);
            }
            catch
            {
                _gameWindow = IntPtr.Zero;
            }
        }

        private void RestoreGameWindow()
        {
            if (_gameWindow == IntPtr.Zero ||
                !RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                return;
            }

            try
            {
                ShowWindow(_gameWindow, SwRestore);
            }
            catch
            {
                // The user can still restore the game from the taskbar.
            }
            finally
            {
                _gameWindow = IntPtr.Zero;
            }
        }

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(
            IntPtr windowHandle,
            int command);
    }
}
