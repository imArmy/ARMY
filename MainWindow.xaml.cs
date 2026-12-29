using System;
using System.IO;
using System.Linq;
using System.Management;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ARMY;

public partial class MainWindow : Window
{
    private string _language = "ru";
    private string _cpu = "—";
    private string _gpu = "—";
    private string _ram = "—";
    private bool _loading;

    public MainWindow()
    {
        InitializeComponent();
        _loading = true;
        ThemeCombo.SelectedIndex = 0;
        LanguageCombo.SelectedIndex = 0;
        _loading = false;
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        OsValue.Text = $"{Environment.OSVersion.VersionString}";
        RefreshSystemInfo();
        ApplyLanguage();
        ApplyTheme(0);
    }

    private void RefreshSystemInfo()
    {
        _cpu = ReadWmi("Win32_Processor", "Name");
        _gpu = ReadWmi("Win32_VideoController", "Name");
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem");
            foreach (ManagementObject item in searcher.Get())
            {
                if (ulong.TryParse(item["TotalPhysicalMemory"]?.ToString(), out var bytes))
                    _ram = $"{bytes / 1024d / 1024d / 1024d:0.0} GB";
                item.Dispose();
                break;
            }
        }
        catch { _ram = "Недоступно"; }

        CpuValue.Text = Shorten(_cpu, 42);
        GpuValue.Text = Shorten(_gpu, 42);
        OsValue.Text = Environment.OSVersion.VersionString.Replace("Microsoft ", "");
        CompatOs.Text = $"ОС: {Environment.OSVersion.VersionString}";
        CompatArch.Text = $"Архитектура: {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}";
        CompatRam.Text = $"Оперативная память: {_ram}";
        CompatCpu.Text = $"Процессор: {_cpu}";
        CompatGpu.Text = $"Видеокарта: {_gpu}";
        StatusText.Text = _language == "ru" ? "Сведения о системе обновлены." : "System information refreshed.";
        WriteLog("System information refreshed.");
    }

    private static string ReadWmi(string table, string property)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher($"SELECT {property} FROM {table}");
            foreach (ManagementObject item in searcher.Get())
            {
                var value = item[property]?.ToString();
                item.Dispose();
                if (!string.IsNullOrWhiteSpace(value)) return value;
            }
        }
        catch { }
        return "Недоступно";
    }

    private static string Shorten(string value, int max) =>
        value.Length <= max ? value : value[..(max - 1)] + "…";

    private static void WriteLog(string message)
    {
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ARMY", "logs");
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "army.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch { }
    }

    private void ShowView(string view)
    {
        DashboardView.Visibility = view == "home" ? Visibility.Visible : Visibility.Collapsed;
        CompatibilityView.Visibility = view == "compat" ? Visibility.Visible : Visibility.Collapsed;
        SettingsView.Visibility = view == "settings" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Home_Click(object sender, RoutedEventArgs e) => ShowView("home");
    private void Compat_Click(object sender, RoutedEventArgs e) => ShowView("compat");
    private void Settings_Click(object sender, RoutedEventArgs e) => ShowView("settings");
    private void CheckSystem_Click(object sender, RoutedEventArgs e) => RefreshSystemInfo();
    private void Rockstar_Click(object sender, RoutedEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://www.rockstargames.com/") { UseShellExecute = true }); }
        catch { StatusText.Text = _language == "ru" ? "Не удалось открыть ссылку." : "Could not open the link."; }
    }

    private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && IsLoaded) ApplyTheme(ThemeCombo.SelectedIndex);
    }

    private void ApplyTheme(int index)
    {
        var themes = new[]
        {
            ("#0B0B10", "#14141D", "#1B1B27", "#8B5CF6", "#F4F1FA", "#9692A5", "#292638"),
            ("#081018", "#101D2A", "#172738", "#38BDF8", "#EAF7FF", "#91A8B8", "#263D50"),
            ("#160D0D", "#241515", "#30201F", "#FB7185", "#FFF1ED", "#B99A96", "#49302E"),
            ("#08130F", "#102019", "#172B21", "#34D399", "#EDFFF5", "#91B5A2", "#294536"),
            ("#F2F3F7", "#FFFFFF", "#E7E8EF", "#7048D8", "#171522", "#696779", "#D7D6E2"),
            ("#000000", "#09090D", "#111116", "#A78BFA", "#FFFFFF", "#85818F", "#24212C")
        };
        var t = themes[Math.Clamp(index, 0, themes.Length - 1)];
        SetBrush("WindowBrush", t.Item1); SetBrush("PanelBrush", t.Item2); SetBrush("CardBrush", t.Item3);
        SetBrush("AccentBrush", t.Item4); SetBrush("TextBrush", t.Item5); SetBrush("MutedBrush", t.Item6); SetBrush("BorderBrush", t.Item7);
    }

    private static void SetBrush(string key, string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        Application.Current.Resources[key] = brush;
    }

    private void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || !IsLoaded) return;
        _language = LanguageCombo.SelectedIndex == 1 ? "en" : "ru";
        ApplyLanguage();
    }

    private void ApplyLanguage()
    {
        bool en = _language == "en";
        NavHome.Content = en ? "⌂   Overview" : "⌂   Обзор";
        NavCompat.Content = en ? "◈   Compatibility" : "◈   Совместимость";
        NavSettings.Content = en ? "⚙   Settings" : "⚙   Настройки";
        WelcomeTitle.Text = en ? "YOUR GAMING STATION" : "ТВОЯ ИГРОВАЯ СТАНЦИЯ";
        WelcomeSubtitle.Text = en ? "Compatibility hub for GTA VI on Windows." : "Центр управления совместимостью GTA VI на Windows.";
        QuickTitle.Text = en ? "QUICK ACCESS" : "БЫСТРЫЙ ДОСТУП";
        QuickDescription.Text = en ? "ARMY helps inspect your system and open official project resources. GTA VI game files are not distributed." : "ARMY помогает проверять систему и открывать официальные ресурсы проекта. Игровые файлы GTA VI не распространяются.";
        CheckButton.Content = en ? "Check system" : "Проверить систему";
        RockstarButton.Content = en ? "Rockstar Games" : "Rockstar Games";
        CompatTitle.Text = en ? "COMPATIBILITY" : "СОВМЕСТИМОСТЬ";
        CompatIntro.Text = en ? "Basic Windows checks. This does not certify compatibility with any unofficial port." : "Проверка базовых параметров Windows. Это не подтверждает совместимость конкретного неофициального порта.";
        RefreshCompatButton.Content = en ? "Refresh information" : "Обновить данные";
        SettingsTitle.Text = en ? "SETTINGS" : "НАСТРОЙКИ";
        SettingsIntro.Text = en ? "Customize the ARMY experience." : "Настрой внешний вид ARMY.";
        ThemeLabel.Text = en ? "Color theme" : "Цветовая тема";
        LanguageLabel.Text = en ? "Language" : "Язык";
        FooterStatus.Text = en ? "  SYSTEM READY" : "  СИСТЕМА ГОТОВА";
        StatusText.Text = en ? "Ready." : "Готов к работе.";
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }
    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
