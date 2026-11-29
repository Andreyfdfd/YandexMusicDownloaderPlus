using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using Microsoft.Win32;

namespace DownloaderPlus
{
    public partial class SpotifyImportWindow : Window
    {
        private const string RedirectBase = "http://127.0.0.1";
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        private readonly ObservableCollection<SpotifyTrackRow> tracks = new ObservableCollection<SpotifyTrackRow>();
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();
        private string clientId;
        private string refreshToken;
        private string currentPlaylistName = "Spotify playlist";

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
                var data = json.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(clear));
                clientId = data.ContainsKey("client_id") ? Convert.ToString(data["client_id"]) : null;
                refreshToken = data.ContainsKey("refresh_token") ? Convert.ToString(data["refresh_token"]) : null;
            }
            catch (Exception ex)
            {
                StatusText.Text = "Не удалось прочитать защищённые настройки Spotify: " + ex.Message;
            }
        }

        private void SaveProtectedSettings()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath));
            var data = new Dictionary<string, object> { { "client_id", clientId ?? "" }, { "refresh_token", refreshToken ?? "" } };
            byte[] clear = Encoding.UTF8.GetBytes(json.Serialize(data));
            byte[] encrypted = ProtectedData.Protect(clear, null, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(StorePath, encrypted);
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
            _accessToken = null;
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
                string access = await AuthorizePkceAsync();
                StatusText.Text = "Spotify авторизован. Можно импортировать плейлист.";
                // Access token is deliberately kept only in memory for this window.
                _accessToken = access;
            }
            catch (Exception ex)
            {
                StatusText.Text = "Авторизация не завершена: " + ex.Message;
            }
        }

        private string _accessToken;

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

            Process.Start(new ProcessStartInfo(authorizeUrl) { UseShellExecute = true });
            HttpListenerContext context = null;
            try
            {
                var callbackTask = listener.GetContextAsync();
                var timeoutTask = Task.Delay(TimeSpan.FromMinutes(5));
                if (await Task.WhenAny(callbackTask, timeoutTask) != callbackTask)
                    throw new TimeoutException("Авторизация Spotify не завершилась за 5 минут. Попробуй снова.");
                context = await callbackTask;
                string returnedState = context.Request.QueryString["state"];
                string code = context.Request.QueryString["code"];
                string error = context.Request.QueryString["error"];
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
                    var token = json.Deserialize<Dictionary<string, object>>(body);
                    refreshToken = token.ContainsKey("refresh_token") ? Convert.ToString(token["refresh_token"]) : refreshToken;
                    SaveProtectedSettings();
                    return Convert.ToString(token["access_token"]);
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
                var token = json.Deserialize<Dictionary<string, object>>(body);
                if (token.ContainsKey("refresh_token")) refreshToken = Convert.ToString(token["refresh_token"]);
                SaveProtectedSettings();
                return Convert.ToString(token["access_token"]);
            }
        }

        private async Task<Dictionary<string, object>> ApiGetAsync(string url)
        {
            if (string.IsNullOrWhiteSpace(_accessToken)) _accessToken = await RefreshAccessTokenAsync();
            bool refreshed = false;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                using (var request = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _accessToken);
                    using (var response = await Http.SendAsync(request))
                    {
                        string body = await response.Content.ReadAsStringAsync();
                        if (response.StatusCode == HttpStatusCode.Unauthorized && !refreshed)
                        {
                            _accessToken = await RefreshAccessTokenAsync();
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
                        return json.Deserialize<Dictionary<string, object>>(body);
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
                var parsed = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(body);
                if (parsed.ContainsKey("error"))
                {
                    object error = parsed["error"];
                    if (error is Dictionary<string, object> d && d.ContainsKey("message"))
                        hint = Convert.ToString(d["message"]);
                }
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
                var playlist = await ApiGetAsync("https://api.spotify.com/v1/playlists/" + Uri.EscapeDataString(id));
                currentPlaylistName = playlist.ContainsKey("name") ? Convert.ToString(playlist["name"]) : "Spotify playlist";
                int offset = 0;
                int index = 1;
                bool firstPage = true;
                while (true)
                {
                    string url = "https://api.spotify.com/v1/playlists/" + Uri.EscapeDataString(id) + "/items?limit=50&offset=" + offset;
                    var page = await ApiGetAsync(url);
                    if (!page.ContainsKey("items") || !(page["items"] is ArrayList items))
                    {
                        if (firstPage)
                            throw new InvalidOperationException("Spotify вернул только метаданные плейлиста без списка композиций. API Development Mode сейчас ограничивает доступ к трекам плейлистов, которыми ты не владеешь или где не являешься соавтором.");
                        break;
                    }
                    firstPage = false;
                    foreach (object raw in items)
                    {
                        var entry = raw as Dictionary<string, object>;
                        if (entry == null || !entry.ContainsKey("item") || entry["item"] == null) continue;
                        var track = entry["item"] as Dictionary<string, object>;
                        if (track == null || !track.ContainsKey("name")) continue;
                        if (track.ContainsKey("type") && Convert.ToString(track["type"]) != "track") continue;
                        string artists = "";
                        if (track.ContainsKey("artists") && track["artists"] is ArrayList artistList)
                            artists = string.Join(", ", artistList.OfType<Dictionary<string, object>>().Select(a => a.ContainsKey("name") ? Convert.ToString(a["name"]) : "").Where(a => !string.IsNullOrWhiteSpace(a)));
                        string album = "";
                        if (track.ContainsKey("album") && track["album"] is Dictionary<string, object> albumObj && albumObj.ContainsKey("name"))
                            album = Convert.ToString(albumObj["name"]);
                        int ms = track.ContainsKey("duration_ms") ? Convert.ToInt32(track["duration_ms"]) : 0;
                        string isrc = "";
                        if (track.ContainsKey("external_ids") && track["external_ids"] is Dictionary<string, object> ids && ids.ContainsKey("isrc"))
                            isrc = Convert.ToString(ids["isrc"]);
                        tracks.Add(new SpotifyTrackRow { Index = index++, Title = Convert.ToString(track["name"]), Artists = artists, Album = album, DurationMs = ms, Isrc = isrc, SpotifyUrl = GetTrackUrl(track) });
                    }
                    int total = page.ContainsKey("total") ? Convert.ToInt32(page["total"]) : items.Count;
                    offset += items.Count;
                    StatusText.Text = "Импортировано " + tracks.Count + " треков из " + total + "…";
                    if (items.Count == 0 || offset >= total) break;
                }
                StatusText.Text = "Импорт завершён: " + tracks.Count + " треков из «" + currentPlaylistName + "». Данные можно экспортировать.";
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private static string GetTrackUrl(Dictionary<string, object> track)
        {
            if (track.ContainsKey("external_urls") && track["external_urls"] is Dictionary<string, object> urls && urls.ContainsKey("spotify"))
                return Convert.ToString(urls["spotify"]);
            return "";
        }

        private static string ExtractPlaylistId(string input)
        {
            string value = input.Trim();
            var uriMatch = Regex.Match(value, @"spotify:playlist:([A-Za-z0-9]+)", RegexOptions.IgnoreCase);
            if (uriMatch.Success) return uriMatch.Groups[1].Value;
            var urlMatch = Regex.Match(value, @"open.spotify.com/(?:intl-[^/]+/)?playlist/([A-Za-z0-9]+)", RegexOptions.IgnoreCase);
            return urlMatch.Success ? urlMatch.Groups[1].Value : null;
        }

        private void SpotifyLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(e.Uri?.AbsoluteUri)) return;
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            e.Handled = true;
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
            var payload = new Dictionary<string, object> { { "source", "Spotify" }, { "playlist", currentPlaylistName }, { "exported_at_utc", DateTime.UtcNow.ToString("o") }, { "playlist_url", PlaylistUrlBox.Text.Trim() }, { "tracks", tracks.ToList() } };
            File.WriteAllText(dialog.FileName, json.Serialize(payload), new UTF8Encoding(true));
            StatusText.Text = "JSON экспортирован: " + dialog.FileName;
        }

        private void ExportCsv_Click(object sender, RoutedEventArgs e)
        {
            if (tracks.Count == 0) { StatusText.Text = "Сначала импортируй плейлист."; return; }
            var dialog = new SaveFileDialog { Filter = "CSV files (*.csv)|*.csv", DefaultExt = ".csv", AddExtension = true, FileName = SafeFileName(currentPlaylistName) + ".spotify.csv" };
            if (dialog.ShowDialog(this) != true) return;
            var sb = new StringBuilder("Index,Title,Artists,Album,DurationMs,Duration,ISRC,SpotifyUrl\r\n");
            foreach (var t in tracks)
                sb.Append(t.Index).Append(',').Append(Csv(t.Title)).Append(',').Append(Csv(t.Artists)).Append(',').Append(Csv(t.Album)).Append(',').Append(t.DurationMs).Append(',').Append(Csv(t.DurationText)).Append(',').Append(Csv(t.Isrc)).Append(',').Append(Csv(t.SpotifyUrl)).Append("\r\n");
            File.WriteAllText(dialog.FileName, sb.ToString(), new UTF8Encoding(true));
            StatusText.Text = "CSV экспортирован: " + dialog.FileName;
        }

        private static string Csv(string value) { return "\"" + (value ?? "").Replace("\"", "\"\"") + "\""; }
        private static string SafeFileName(string name) { return Regex.Replace(name ?? "Spotify playlist", @"[<>:""/\\|?*]", "_").Trim(); }
        private static string RandomBase64Url(int bytes) { byte[] data = new byte[bytes]; using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(data); return Base64Url(data); }
        private static string Base64Url(byte[] bytes) { return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
    }

    public sealed class SpotifyTrackRow
    {
        public int Index { get; set; }
        public string Title { get; set; }
        public string Artists { get; set; }
        public string Album { get; set; }
        public int DurationMs { get; set; }
        public string DurationText { get { return TimeSpan.FromMilliseconds(Math.Max(0, DurationMs)).ToString(@"m:ss"); } }
        public string Isrc { get; set; }
        public string SpotifyUrl { get; set; }
    }
}