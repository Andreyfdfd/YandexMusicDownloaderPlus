using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Navigation;
using Microsoft.Win32;

namespace DownloaderPlus
{
    public partial class SpotifyImportWindow : Window
    {
        private const string RedirectBase = "http://127.0.0.1";
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        private readonly ObservableCollection<SpotifyTrackRow> tracks = new ObservableCollection<SpotifyTrackRow>();
        private string clientId;
        private string refreshToken;
        private string currentPlaylistName = "Spotify playlist";
        private string accessToken;

        private static string StorePath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "YandexMusicDownloaderPlus", "spotify-auth.dpapi");
            }
        }

        public SpotifyImportWindow()
        {
            InitializeComponent();
            TracksGrid.ItemsSource = tracks;
            LoadProtectedSettings();
            ClientIdBox.Text = clientId ?? "";
        }

        private void LoadProtectedSettings()
        {
            try
            {
                if (!File.Exists(StorePath)) return;
                byte[] encrypted = File.ReadAllBytes(StorePath);
                byte[] clear = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
                using (var stream = new MemoryStream(clear))
                {
                    var data = DeserializeJson<AuthSettings>(stream);
                    clientId = data.ClientId;
                    refreshToken = data.RefreshToken;
                }
            }
            catch (Exception ex)
            {
                StatusText.Text = "Не удалось прочитать защищённые настройки Spotify: " + ex.Message;
            }
        }

        private void SaveProtectedSettings()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath));
            using (var stream = new MemoryStream())
            {
                SerializeJson(stream, new AuthSettings { ClientId = clientId ?? "", RefreshToken = refreshToken ?? "" });
                byte[] clear = stream.ToArray();
                byte[] encrypted = ProtectedData.Protect(clear, null, DataProtectionScope.CurrentUser);
                File.WriteAllBytes(StorePath, encrypted);
            }
        }

        private void SaveClientId_Click(object sender, RoutedEventArgs e)
        {
            clientId = ClientIdBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(clientId))
            {
                StatusText.Text = "Укажи Client ID.";
                return;
            }
            try
            {
                SaveProtectedSettings();
                StatusText.Text = "Client ID сохранён с защитой Windows DPAPI для текущего пользователя.";
            }
            catch (Exception ex)
            {
                StatusText.Text = "Не удалось сохранить Client ID: " + ex.Message;
            }
        }

        private void Disconnect_Click(object sender, RoutedEventArgs e)
        {
            refreshToken = null;
            accessToken = null;
            try
            {
                SaveProtectedSettings();
                StatusText.Text = "Spotify отключён. Refresh token удалён; Client ID оставлен для повторной настройки.";
            }
            catch (Exception ex)
            {
                StatusText.Text = "Не удалось удалить Spotify-авторизацию: " + ex.Message;
            }
        }

        private async void Authorize_Click(object sender, RoutedEventArgs e)
        {
            clientId = ClientIdBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(clientId))
            {
                StatusText.Text = "Сначала укажи Client ID.";
                return;
            }
            try
            {
                StatusText.Text = "Ожидаю завершения авторизации в браузере…";
                accessToken = await AuthorizePkceAsync();
                StatusText.Text = "Spotify авторизован. Можно импортировать плейлист.";
            }
            catch (Exception ex)
            {
                StatusText.Text = "Авторизация не завершена: " + ex.Message;
            }
        }

        private async Task<string> AuthorizePkceAsync()
        {
            int port;
            using (var probe = new TcpListener(IPAddress.Loopback, 0))
            {
                probe.Start();
                port = ((IPEndPoint)probe.LocalEndpoint).Port;
            }
            string redirect = RedirectBase + ":" + port + "/";
            string state = RandomBase64Url(24);
            string verifier = RandomBase64Url(48);
            string challenge;
            using (var sha = SHA256.Create())
                challenge = Base64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));

            var listener = new HttpListener();
            listener.Prefixes.Add(redirect);
            listener.Start();

            string authorizeUrl = "https://accounts.spotify.com/authorize?" +
                "client_id=" + Uri.EscapeDataString(clientId) +
                "&response_type=code&redirect_uri=" + Uri.EscapeDataString(redirect) +
                "&scope=" + Uri.EscapeDataString("playlist-read-private playlist-read-collaborative") +
                "&state=" + Uri.EscapeDataString(state) +
                "&code_challenge_method=S256&code_challenge=" + Uri.EscapeDataString(challenge);

            try
            {
                Process.Start(new ProcessStartInfo(authorizeUrl) { UseShellExecute = true });
                var callbackTask = listener.GetContextAsync();
                var timeoutTask = Task.Delay(TimeSpan.FromMinutes(5));
                if (await Task.WhenAny(callbackTask, timeoutTask) != callbackTask)
                    throw new TimeoutException("Авторизация Spotify не завершилась за 5 минут. Попробуй снова.");
                var context = await callbackTask;
                string returnedState = context.Request.QueryString["state"];
                string code = context.Request.QueryString["code"];
                string error = context.Request.Query["error"];
                string responseHtml = "<html><head><meta charset='utf-8'></head><body style='font-family:Segoe UI;text-align:center;padding:40px'><h2>Spotify authorization</h2><p>You can return to Downloader Plus and close this page.</p></body></html>";
                byte[] responseBytes = Encoding.UTF8.GetBytes(responseHtml);
                context.Response.ContentType = "text/html; charset=utf-8";
                context.Response.ContentLength64 = responseBytes.Length;
                await context.Response.OutputStream.WriteAsync(responseBytes, 0, responseBytes.Length);
                context.Response.Close();

                if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException("Spotify отказал в авторизации: " + error);
                if (string.IsNullOrEmpty(code) || !string.Equals(state, returnedState, StringComparison.Ordinal))
                    throw new InvalidOperationException("Не удалось проверить callback/state OAuth.");
                var form = new Dictionary<string, string>
                {
                    { "client_id", clientId }, { "grant_type", "authorization_code" },
                    { "code", code }, { "redirect_uri", redirect }, { "code_verifier", verifier }
                };
                using (var response = await Http.PostAsync("https://accounts.spotify.com/api/token", new FormUrlEncodedContent(form)))
                {
                    string body = await response.Content.ReadAsStringAsync();
                    if (!response.IsSuccessStatusCode) throw new InvalidOperationException("Token endpoint: HTTP " + (int)response.StatusCode + " — " + body);
                    var token = DeserializeJson<TokenResponse>(body);
                    if (!string.IsNullOrWhiteSpace(token.RefreshToken)) refreshToken = token.RefreshToken;
                    SaveProtectedSettings();
                    return token.AccessToken;
                }
            }
            finally
            {
                listener.Stop();
            }
        }

        private async Task<string> RefreshAccessTokenAsync()
        {
            if (string.IsNullOrWhiteSpace(refreshToken) || string.IsNullOrWhiteSpace(clientId))
                throw new InvalidOperationException("Сначала авторизуй Spotify через кнопку выше.");
            var form = new Dictionary<string, string>
            {
                { "client_id", clientId }, { "grant_type", "refresh_token" }, { "refresh_token", refreshToken }
            };
            using (var response = await Http.PostAsync("https://accounts.spotify.com/api/token", new FormUrlEncodedContent(form)))
            {
                string body = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode) throw new InvalidOperationException("Обновление OAuth-токена: HTTP " + (int)response.StatusCode + " — " + body);
                var token = DeserializeJson<TokenResponse>(body);
                if (!string.IsNullOrWhiteSpace(token.RefreshToken)) refreshToken = token.RefreshToken;
                SaveProtectedSettings();
                return token.AccessToken;
            }
        }

        private async Task<T> ApiGetAsync<T>(string url)
        {
            if (string.IsNullOrWhiteSpace(accessToken)) accessToken = await RefreshAccessTokenAsync();
            bool refreshed = false;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                using (var request = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
                    using (var response = await Http.SendAsync(request))
                    {
                        string body = await response.Content.ReadAsStringAsync();
                        if (response.StatusCode == HttpStatusCode.Unauthorized && !refreshed)
                        {
                            accessToken = await RefreshAccessTokenAsync();
                            refreshed = true;
                            continue;
                        }
                        if ((int)response.StatusCode == 429 && attempt < 3)
                        {
                            int waitSeconds = 2 << attempt;
                            if (response.Headers.RetryAfter != null && response.Headers.RetryAfter.Delta.HasValue)
                                waitSeconds = (int)Math.Max(1, Math.Min(60, response.Headers.RetryAfter.Delta.Value.TotalSeconds));
                            await Task.Delay(TimeSpan.FromSeconds(waitSeconds));
                            continue;
                        }
                        if (!response.IsSuccessStatusCode) throw ApiError(response.StatusCode, body);
                        return DeserializeJson<T>(body);
                    }
                }
            }
            throw new InvalidOperationException("Spotify API повторно ограничил запросы. Подожди немного и попробуй снова.");
        }

        private static Exception ApiError(HttpStatusCode code, string body)
        {
            string hint = body;
            try
            {
                var parsed = DeserializeJson<SpotifyErrorEnvelope>(body);
                if (parsed.Error != null && !string.IsNullOrWhiteSpace(parsed.Error.Message))
                    hint = parsed.Error.Message;
            }
            catch { }
            if ((int)code == 403)
                return new InvalidOperationException("Spotify ограничил доступ к этому ресурсу (403). В текущем Development Mode содержимое плейлиста может быть доступно только владельцу или соавтору. " + hint);
            if ((int)code == 429)
                return new InvalidOperationException("Spotify ограничил частоту запросов (429). Повтори позже. " + hint);
            return new InvalidOperationException("Spotify API вернул HTTP " + (int)code + ": " + hint);
        }

        private async void Import_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(PlaylistUrlBox.Text))
                {
                    StatusText.Text = "Вставь ссылку Spotify playlist.";
                    return;
                }
                string id = ExtractPlaylistId(PlaylistUrlBox.Text);
                if (id == null)
                {
                    StatusText.Text = "Не удалось распознать Spotify playlist URL или URI.";
                    return;
                }
                tracks.Clear();
                StatusText.Text = "Получаю метаданные плейлиста…";
                var playlist = await ApiGetAsync<SpotifyPlaylistMetadata>("https://api.spotify.com/v1/playlists/" + Uri.EscapeDataString(id));
                currentPlaylistName = !string.IsNullOrWhiteSpace(playlist.Name) ? playlist.Name : "Spotify playlist";
                int offset = 0;
                int index = 1;
                while (true)
                {
                    string url = "https://api.spotify.com/v1/playlists/" + Uri.EscapeDataString(id) + "/items?limit=50&offset=" + offset;
                    var page = await ApiGetAsync<SpotifyPlaylistPage>(url);
                    if (page.Items == null)
                    {
                        throw new InvalidOperationException("Spotify вернул только метаданные плейлиста без списка композиций. API Development Mode ограничивает доступ к трекам плейлистов, которыми ты не владеешь или где не являешься соавтором.");
                    }
                    foreach (var entry in page.Items)
                    {
                        var track = entry == null ? null : entry.Item;
                        if (track == null || string.IsNullOrWhiteSpace(track.Name) || (track.Type != null && track.Type != "track")) continue;
                        string artists = string.Join(", ", (track.Artists ?? new List<SpotifyArtist>()).Select(a => a == null ? "" : a.Name).Where(a => !string.IsNullOrWhiteSpace(a)));
                        int ms = track.DurationMs;
                        tracks.Add(new SpotifyTrackRow
                        {
                            Index = index++,
                            Title = track.Name,
                            Artists = artists,
                            Album = track.Album == null ? "" : track.Album.Name,
                            DurationMs = ms,
                            Duration = TimeSpan.FromMilliseconds(Math.Max(0, ms)).ToString(@"m:ss"),
                            Isrc = track.ExternalIds == null ? "" : track.ExternalIds.Isrc,
                            SpotifyUrl = track.ExternalUrls == null ? "" : track.ExternalUrls.Spotify
                        });
                    }
                    int total = page.Total;
                    offset += page.Items.Count;
                    StatusText.Text = "Импортировано " + tracks.Count + " треков из " + total + "…";
                    if (page.Items.Count == 0 || offset >= total) break;
                }
                StatusText.Text = "Импорт завершён: " + tracks.Count + " треков из «" + currentPlaylistName + "». Данные можно экспортировать.";
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private void SpotifyLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(e.Uri?.AbsoluteUri)) return;
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            e.Handled = true;
        }

        private static string ExtractPlaylistId(string input)
        {
            string value = input.Trim();
            var uriMatch = Regex.Match(value, @"spotify:playlist:([A-Za-z0-9]+)", RegexOptions.IgnoreCase);
            if (uriMatch.Success) return uriMatch.Groups[1].Value;
            var urlMatch = Regex.Match(value, @"open.spotify.com/(?:intl-[^/]+/)?playlist/([A-Za-z0-9]+)", RegexOptions.IgnoreCase);
            return urlMatch.Success ? urlMatch.Groups[1].Value : null;
        }

        private void Clear_Click(object sender, RoutedEventArgs e)
        {
            tracks.Clear();
            StatusText.Text = "Список очищен.";
        }

        private void ExportJson_Click(object sender, RoutedEventArgs e)
        {
            if (tracks.Count == 0) { StatusText.Text = "Сначала импортируй плейлист."; return; }
            var dialog = new SaveFileDialog { Filter = "JSON files (*.json)|*.json", DefaultExt = ".json", AddExtension = true, FileName = SafeFileName(currentPlaylistName) + ".spotify.json" };
            if (dialog.ShowDialog(this) != true) return;
            var payload = new SpotifyExportDocument { Source = "Spotify", Playlist = currentPlaylistName, ExportedAtUtc = DateTime.UtcNow.ToString("o"), PlaylistUrl = PlaylistUrlBox.Text.Trim(), Tracks = tracks.ToList() };
            using (var stream = new MemoryStream())
            {
                SerializeJson(stream, payload);
                File.WriteAllBytes(dialog.FileName, stream.ToArray());
            }
            StatusText.Text = "JSON экспортирован: " + dialog.FileName;
        }

        private void ExportCsv_Click(object sender, RoutedEventArgs e)
        {
            if (tracks.Count == 0) { StatusText.Text = "Сначала импортируй плейлист."; return; }
            var dialog = new SaveFileDialog { Filter = "CSV files (*.csv)|*.csv", DefaultExt = ".csv", AddExtension = true, FileName = SafeFileName(currentPlaylistName) + ".spotify.csv" };
            if (dialog.ShowDialog(this) != true) return;
            var sb = new StringBuilder("Index,Title,Artists,Album,DurationMs,Duration,ISRC,SpotifyUrl\r\n");
            foreach (var t in tracks)
                sb.Append(t.Index).Append(',').Append(Csv(t.Title)).Append(',').Append(Csv(t.Artists)).Append(',').Append(Csv(t.Album)).Append(',').Append(t.DurationMs).Append(',').Append(Csv(t.Duration)).Append(',').Append(Csv(t.Isrc)).Append(',').Append(Csv(t.SpotifyUrl)).Append("\r\n");
            File.WriteAllText(dialog.FileName, sb.ToString(), new UTF8Encoding(true));
            StatusText.Text = "CSV экспортирован: " + dialog.FileName;
        }

        private static string Csv(string value) { return "\"" + (value ?? "").Replace("\"", "\"\"") + "\""; }
        private static string SafeFileName(string name) { return Regex.Replace(name ?? "Spotify playlist", @"[<>:""/\\|?*]", "_").Trim(); }
        private static string RandomBase64Url(int bytes) { byte[] data = new byte[bytes]; using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(data); return Base64Url(data); }
        private static string Base64Url(byte[] bytes) { return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }

        private static T DeserializeJson<T>(string json)
        {
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                return DeserializeJson<T>(stream);
        }

        private static T DeserializeJson<T>(Stream stream)
        {
            var serializer = new DataContractJsonSerializer(typeof(T));
            return (T)serializer.ReadObject(stream);
        }

        private static void SerializeJson<T>(Stream stream, T value)
        {
            var serializer = new DataContractJsonSerializer(typeof(T));
            serializer.WriteObject(stream, value);
        }
    }

    [DataContract]
    public sealed class AuthSettings
    {
        [DataMember(Name = "client_id")] public string ClientId { get; set; }
        [DataMember(Name = "refresh_token")] public string RefreshToken { get; set; }
    }

    [DataContract]
    public sealed class TokenResponse
    {
        [DataMember(Name = "access_token")] public string AccessToken { get; set; }
        [DataMember(Name = "refresh_token")] public string RefreshToken { get; set; }
        [DataMember(Name = "expires_in")] public int ExpiresIn { get; set; }
    }

    [DataContract]
    public sealed class SpotifyErrorEnvelope
    {
        [DataMember(Name = "error")] public SpotifyApiError Error { get; set; }
    }

    [DataContract]
    public sealed class SpotifyApiError
    {
        [DataMember(Name = "status")] public int Status { get; set; }
        [DataMember(Name = "message")] public string Message { get; set; }
    }

    [DataContract]
    public sealed class SpotifyPlaylistMetadata
    {
        [DataMember(Name = "name")] public string Name { get; set; }
    }

    [DataContract]
    public sealed class SpotifyPlaylistPage
    {
        [DataMember(Name = "items")] public List<SpotifyPlaylistItem> Items { get; set; }
        [DataMember(Name = "total")] public int Total { get; set; }
    }

    [DataContract]
    public sealed class SpotifyPlaylistItem
    {
        [DataMember(Name = "item")] public SpotifyTrack TrackItem { get; set; }
        public SpotifyTrack Item { get { return TrackItem; } set { TrackItem = value; } }
    }

    [DataContract]
    public sealed class SpotifyTrack
    {
        [DataMember(Name = "name")] public string Name { get; set; }
        [DataMember(Name = "type")] public string Type { get; set; }
        [DataMember(Name = "duration_ms")] public int DurationMs { get; set; }
        [DataMember(Name = "artists")] public List<SpotifyArtist> Artists { get; set; }
        [DataMember(Name = "album")] public SpotifyAlbum Album { get; set; }
        [DataMember(Name = "external_ids")] public SpotifyExternalIds ExternalIds { get; set; }
        [DataMember(Name = "external_urls")] public SpotifyExternalUrls ExternalUrls { get; set; }
    }

    [DataContract]
    public sealed class SpotifyArtist
    {
        [DataMember(Name = "name")] public string Name { get; set; }
    }

    [DataContract]
    public sealed class SpotifyAlbum
    {
        [DataMember(Name = "name")] public string Name { get; set; }
    }

    [DataContract]
    public sealed class SpotifyExternalIds
    {
        [DataMember(Name = "isrc")] public string Isrc { get; set; }
    }

    [DataContract]
    public sealed class SpotifyExternalUrls
    {
        [DataMember(Name = "spotify")] public string Spotify { get; set; }
    }

    [DataContract]
    public sealed class SpotifyExportDocument
    {
        [DataMember(Name = "source")] public string Source { get; set; }
        [DataMember(Name = "playlist")] public string Playlist { get; set; }
        [DataMember(Name = "exported_at_utc")] public string ExportedAtUtc { get; set; }
        [DataMember(Name = "playlist_url")] public string PlaylistUrl { get; set; }
        [DataMember(Name = "tracks")] public List<SpotifyTrackRow> Tracks { get; set; }
    }

    [DataContract]
    public sealed class SpotifyTrackRow
    {
        [DataMember(Name = "index")] public int Index { get; set; }
        [DataMember(Name = "title")] public string Title { get; set; }
        [DataMember(Name = "artists")] public string Artists { get; set; }
        [DataMember(Name = "album")] public string Album { get; set; }
        [DataMember(Name = "duration_ms")] public int DurationMs { get; set; }
        [DataMember(Name = "duration")] public string Duration { get; set; }
        [DataMember(Name = "isrc")] public string Isrc { get; set; }
        [DataMember(Name = "spotify_url")] public string SpotifyUrl { get; set; }
    }
}