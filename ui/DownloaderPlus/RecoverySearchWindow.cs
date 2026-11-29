using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DownloaderPlus
{
    [DataContract]
    internal sealed class RecoverySearchResponse
    {
        [DataMember(Name = "results")] public List<RecoveryCandidate> Results { get; set; }
        [DataMember(Name = "provider_errors")] public Dictionary<string, string> ProviderErrors { get; set; }
    }

    [DataContract]
    internal sealed class RecoveryCandidate
    {
        [DataMember(Name = "provider")] public string Provider { get; set; }
        [DataMember(Name = "provider_id")] public string ProviderId { get; set; }
        [DataMember(Name = "title")] public string Title { get; set; }
        [DataMember(Name = "artists")] public string Artists { get; set; }
        [DataMember(Name = "album")] public string Album { get; set; }
        [DataMember(Name = "duration_seconds")] public int? Duration { get; set; }
        [DataMember(Name = "url")] public string Url { get; set; }
        [DataMember(Name = "download_url")] public string DownloadUrl { get; set; }
        [DataMember(Name = "download_allowed")] public bool DownloadAllowed { get; set; }
        [DataMember(Name = "license_url")] public string LicenseUrl { get; set; }
        [DataMember(Name = "artwork_url")] public string ArtworkUrl { get; set; }
        [DataMember(Name = "score")] public double Score { get; set; }
        [DataMember(Name = "score_reasons")] public List<string> ScoreReasons { get; set; }

        public override string ToString()
        {
            string duration = Duration.HasValue ? TimeSpan.FromSeconds(Duration.Value).ToString(@"m\:ss") : "—";
            return string.Format("{0}  •  {1} — {2}  •  {3}  •  совпадение {4:0}%",
                Provider, Artists, Title, duration, Score);
        }
    }

    internal sealed class RecoverySearchWindow : Window
    {
        private readonly ListBox resultsList;
        private readonly TextBox details;
        private readonly Button openButton;

        public RecoverySearchWindow(string sourceTrack, RecoverySearchResponse response)
        {
            Title = "Альтернативные каталоги — " + sourceTrack;
            Width = 900; Height = 650; MinWidth = 720; MinHeight = 480;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = new SolidColorBrush(Color.FromRgb(15, 23, 42));
            Foreground = Brushes.White;

            var root = new DockPanel { Margin = new Thickness(18) };
            Content = root;
            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);
            header.Children.Add(new TextBlock { Text = "Результаты альтернативного поиска", FontSize = 21, FontWeight = FontWeights.SemiBold });
            header.Children.Add(new TextBlock { Text = sourceTrack, Foreground = Brushes.LightGray, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap });
            header.Children.Add(new TextBlock { Text = "Пока доступен поиск и проверка разрешения. Автоматическая загрузка из этих каталогов ещё не подключена.", Foreground = Brushes.Khaki, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap });

            var bottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(bottom);
            openButton = new Button { Content = "Открыть страницу источника", Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 0, 8, 0), IsEnabled = false };
            openButton.Click += OpenSource_Click;
            bottom.Children.Add(openButton);
            var close = new Button { Content = "Закрыть", Padding = new Thickness(14, 8, 14, 8) };
            close.Click += (s, e) => Close();
            bottom.Children.Add(close);

            var contentGrid = new Grid();
            contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
            contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            root.Children.Add(contentGrid);

            resultsList = new ListBox { Background = new SolidColorBrush(Color.FromRgb(30, 41, 59)), Foreground = Brushes.White, BorderThickness = new Thickness(0), Padding = new Thickness(8) };
            resultsList.SelectionChanged += ResultsList_SelectionChanged;
            Grid.SetColumn(resultsList, 0);
            contentGrid.Children.Add(resultsList);
            details = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = new SolidColorBrush(Color.FromRgb(30, 41, 59)), Foreground = Brushes.White, BorderThickness = new Thickness(0), Padding = new Thickness(14) };
            Grid.SetColumn(details, 1);
            contentGrid.Children.Add(details);

            foreach (var candidate in (response == null ? null : response.Results) ?? new List<RecoveryCandidate>())
                resultsList.Items.Add(candidate);

            var errors = response == null ? null : response.ProviderErrors;
            if (errors != null && errors.Count > 0)
            {
                header.Children.Add(new TextBlock { Text = "Ошибки провайдеров: " + string.Join(" | ", errors), Foreground = Brushes.Orange, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap });
            }
            if (resultsList.Items.Count == 0)
                details.Text = "Кандидаты не найдены. Проверь подключение или настройки API.";
            else
                resultsList.SelectedIndex = 0;
        }

        private void ResultsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var item = resultsList.SelectedItem as RecoveryCandidate;
            if (item == null) { openButton.IsEnabled = false; details.Clear(); return; }
            openButton.IsEnabled = !string.IsNullOrWhiteSpace(item.Url);
            details.Text = string.Join(Environment.NewLine, new[]
            {
                "Источник: " + item.Provider,
                "Название: " + item.Title,
                "Исполнитель: " + item.Artists,
                "Альбом: " + item.Album,
                "Длительность: " + (item.Duration.HasValue ? TimeSpan.FromSeconds(item.Duration.Value).ToString(@"m\:ss") : "не указана"),
                "Рейтинг совпадения: " + item.Score.ToString("0") + "%",
                "Разрешение источника на загрузку: " + (item.DownloadAllowed ? "ДА (провайдер сообщил download-allowed)" : "НЕТ / не подтверждено"),
                "Лицензия: " + (string.IsNullOrWhiteSpace(item.LicenseUrl) ? "не указана" : item.LicenseUrl),
                "Ссылка: " + item.Url,
                "",
                "Объяснение рейтинга:",
                string.Join(Environment.NewLine, item.ScoreReasons ?? new List<string>())
            });
        }

        private void OpenSource_Click(object sender, RoutedEventArgs e)
        {
            var item = resultsList.SelectedItem as RecoveryCandidate;
            if (item == null || string.IsNullOrWhiteSpace(item.Url)) return;
            try { Process.Start(new ProcessStartInfo { FileName = item.Url, UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Не удалось открыть источник", MessageBoxButton.OK, MessageBoxImage.Warning); }
        }
    }
}
