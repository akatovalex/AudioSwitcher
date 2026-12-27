using System.ComponentModel;

namespace AudioSwitch;

public sealed partial class Loc : INotifyPropertyChanged
{
    public static Loc Instance { get; } = new();

    private bool _isEn;

    public string CurrentLanguage => _isEn ? "EN" : "RU";
    public bool IsEnglish => _isEn;

    public event Action? LanguageChanged;
    public event PropertyChangedEventHandler? PropertyChanged;

    public void SetLanguage(string? lang)
    {
        bool nextEn = AppSettings.ResolveLanguage(lang,System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName)=="EN";
        if (_isEn == nextEn)
            return;

        _isEn = nextEn;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        LanguageChanged?.Invoke();
    }

    public string GeneralTab => _isEn ? "General" : "Общие";
    public string ScaleTab => _isEn ? "Scaling" : "Масштаб";
    public string TrayTab => _isEn ? "Tray" : "Трей";
    public string PlayerTab => _isEn ? "Mini player and media" : "Мини-плеер и мультимедиа";
    public string AudioTab => _isEn ? "Sound and performance" : "Звук и производительность";
    public string MainScale => _isEn ? "Window" : "Окно";
    public string UnifiedScale => _isEn ? "Use one interface scale" : "Единый масштаб интерфейса";
    public string ScaleByDisplay => _isEn ? "Separate scale per display" : "Раздельный масштаб для мониторов";
    public string RememberTray => _isEn ? "Remember the last tray tab" : "Открывать последнюю вкладку в трее";
    public string HighlightActivity => _isEn ? "Highlight audio activity" : "Подсветка активности аудиоустройств";
    public string SignalMeters => _isEn ? "Show live signal levels" : "Отображать текущий уровень аудиосигнала";
    public string ReduceLoad => _isEn ? "Reduce system load" : "Режим сниженной нагрузки";
    public string MiniShowDeviceName => _isEn ? "Show output name" : "Название устройства";
    public string MiniShowPercent => _isEn ? "Show volume percentage" : "Громкость в процентах";
    public string MiniSignalMeter => _isEn ? "Live output level" : "Индикатор уровня сигнала";
    public string MiniMeterHint => _isEn ? "Requires live signal levels in Sound and performance." : "Нужен общий показ уровня сигнала в разделе «Звук и производительность».";
    public string StandardPlayerGroup => _isEn ? "Window and tray" : "Обычное окно и трей";
    public string TitleAboveControls => _isEn ? "Title above playback controls" : "Название над кнопками";
    public string ScrollMediaTitle => _isEn ? "Scroll long titles" : "Прокрутка длинных названий";
    public string MediaSeek => _isEn ? "Media seek bar" : "Полоса перемотки мультимедиа";
    public string ScaleHint => _isEn ? "Turn off shared scaling to adjust each view on this display. Click a percentage to reset." : "Отключите единый масштаб, чтобы настроить окно, трей и мини-плеер отдельно. Нажмите на процент для сброса.";
    public string LoadHint => _isEn ? "Update meters less frequently without interpolation." : "Более редкое обновление уровня сигнала без интерполяции.";
    public string SeekHint => _isEn ? "Hover for a time preview. Release to seek." : "Наведите мышь для просмотра времени. Отпустите ползунок для перехода.";
    public string MediaArtwork => _isEn ? "Show album art" : "Показывать обложку";
    public string QuickMenu => _isEn ? "Right-click tray menu" : "Краткое меню по ПКМ";
    public string ShowMain => _isEn ? "Open window" : "Развернуть";
    public string MediaPlay => _isEn ? "Play" : "Воспроизвести";
    public string MediaPause => _isEn ? "Pause" : "Пауза";
    public string AppearanceGroup => _isEn ? "Appearance" : "Оформление";
    public string WindowGroup => _isEn ? "Window" : "Окно";
    public string MediaGroup => _isEn ? "Playback" : "Воспроизведение";
    public string TrayGroup => _isEn ? "Tray and startup" : "Трей и запуск";
    public string AudioGroup => _isEn ? "Sound devices" : "Звуковые устройства";
    public string HideSeekUntilHover => _isEn ? "Hide seek bar until hover" : "Скрывать полосу перемотки до наведения";
    public string MiniOpen => _isEn ? "Mini player" : "Мини-плеер";
    public string MiniClose => _isEn ? "Back to full view" : "Вернуться к вкладкам";
    public string Outputs => _isEn ? "Output" : "Вывод";
    public string MediaKeys => _isEn ? "Media controls" : "Команды мультимедиа";
    public string PrevTrack => _isEn ? "Previous track" : "Предыдущий трек";
    public string NextTrack => _isEn ? "Next track" : "Следующий трек";
    public string TabMixer => _isEn ? "Mixer" : "Микшер";
    public string TabAudio => _isEn ? "Audio" : "Аудио";
    public string TabMicrophones => _isEn ? "Microphones" : "Микрофоны";

    public string MicrophoneHeader => _isEn ? "MICROPHONE" : "МИКРОФОН";
    public string ApplicationsHeader => _isEn ? "APPLICATIONS" : "ПРИЛОЖЕНИЯ";
    public string ReverseOrder => _isEn ? "Reverse order (as in tray)" : "Обратный порядок элементов (как в трее)";
    public string DeviceMenu => _isEn ? "Device menu in main window" : "Контекстное меню устройств в окне";
    public string DeviceSettings => _isEn ? "Go to settings" : "Перейти к настройкам";
    public string DisabledTitle => _isEn ? "Disabled" : "Отключённые";
    public string HiddenAppsTitle => _isEn ? "Hidden" : "Скрытые";
    public string NoAppsText => _isEn ? "No active audio sessions" : "Нет активных аудиосессий";
    public string NoActiveDevicesText => _isEn ? "No active devices" : "Нет активных устройств";
    public string NoActiveDeviceShort => _isEn ? "No active device" : "Нет активного устройства";
    public string NoActiveMicShort => _isEn ? "No active microphone" : "Нет активного микрофона";
    public string UnknownDevice => _isEn ? "Unknown device" : "Неизвестное устройство";
    public string DeviceFallback => _isEn ? "Device" : "Устройство";
    public string SystemSounds => _isEn ? "System Sounds" : "Системные звуки";
    public string ProcessPrefix => _isEn ? "Process" : "Процесс";

    public string StatusDisabled => _isEn ? "Off" : "Откл.";
    public string StatusOffline => _isEn ? "Offline" : "Нет связи";
    public string MutedLabel => _isEn ? "Mute" : "Выкл";
    public string DefaultOption => _isEn ? "Default" : "По умолчанию";
    public string DisconnectedRoute => _isEn ? "Disconnected" : "Отключено";

    public string SettingsTooltip => _isEn ? "Settings" : "Настройки";
    public string MinimizeTooltip => _isEn ? "Minimize" : "Свернуть";
    public string CloseTrayTooltip => _isEn ? "Close (to tray)" : "Закрыть (в трей)";
    public string IconLabel => _isEn ? "App and tray icon" : "Значок приложения и трея";
    public string IconRing => _isEn ? "Ring" : "Кольцо";
    public string IconSpeaker => _isEn ? "Speaker" : "Динамик";
    public string IconWave => _isEn ? "Wave" : "Волна";
    public string IconDial => _isEn ? "Dial" : "Регулятор";
    public string IconTree => _isEn ? "Holiday tree" : "Ёлочка";
    public string IconClassic => _isEn ? "Classic" : "Классика";
    public string CloseTooltip => _isEn ? "Close" : "Закрыть";
    public string DragReorderTooltip => _isEn ? "Drag to reorder" : "Перетащить для изменения порядка";
    public string CommsDeviceTooltip => _isEn ? "Default communication device" : "Устройство связи по умолчанию";
    public string LoudnessOnTooltip => _isEn ? "Loudness Equalization: On" : "Выравнивание громкости: Вкл";
    public string LoudnessOffTooltip => _isEn ? "Loudness Equalization: Off" : "Выравнивание громкости: Выкл";
    public string DisableDeviceTooltip => _isEn ? "Disable device" : "Отключить устройство";
    public string EnableDeviceTooltip => _isEn ? "Enable device" : "Включить устройство";
    public string FavoriteTooltip => _isEn ? "Favorite" : "Избранное";
    public string HideAppTooltip => _isEn ? "Hide application" : "Скрыть приложение";
    public string ShowAppTooltip => _isEn ? "Show application" : "Показать приложение";
    public string ResetScaleTooltip => _isEn ? "Reset scale to 120%" : "Сбросить масштаб на 120%";

    public string ScaleLabel => _isEn ? "Scale" : "Масштаб";
    public string TestSound => _isEn ? "Test sound" : "Проверить звук";
    public string ThemeLabel => _isEn ? "Theme" : "Тема";
    public string ThemeAuto => _isEn ? "Auto" : "Авто";
    public string ThemeDynamic => _isEn ? "Dynamic" : "Динамическая";
    public string ThemeDark => _isEn ? "Dark" : "Тёмная";
    public string ThemeLight => _isEn ? "Light" : "Светлая";
    public string ThemeViceCity => "Vice City";
    public string LanguageLabel => _isEn ? "Language" : "Язык";
    public string AlwaysOnTop => _isEn ? "Always on top" : "Поверх всех окон";
    public string MinimizeToTray => _isEn ? "Minimize to tray on close" : "В трей при закрытии";
    public string AutostartWindows => _isEn ? "Start with Windows" : "Автозапуск с Windows";
    public string ClassicSounds => _isEn ? "Sound Panel" : "Звуки";
    public string WindowsSoundSettings => _isEn ? "Sound Settings" : "Параметры звука";
    public string OpenWindowLabel => _isEn ? "Open" : "Открыть";
    public string ExitLabel => _isEn ? "Exit" : "Выход";

    public string FormatDisabledHeader(int count) => $"{DisabledTitle} ({count})";
    public string FormatHiddenAppsHeader(int count) => $"{HiddenAppsTitle} ({count})";

    public string FormatTrayTooltip(
        int volumePercent,
        bool isMuted,
        string deviceTitle,
        bool hasMic = false,
        string? micTitle = null,
        int micPercent = 0,
        bool micMuted = false)
    {
        string volLine = (isMuted || volumePercent <= 0)
            ? (_isEn ? "Volume Mute" : "Громкость Выкл")
            : (_isEn ? $"Volume {volumePercent}%" : $"Громкость {volumePercent}%");

        string outName = TruncateTipPart(deviceTitle, 46);

        if (!hasMic || string.IsNullOrWhiteSpace(micTitle))
            return $"{volLine}\n{outName}";

        string micPrefix = _isEn ? "Mic: " : "Микрофон: ";
        string micState = (micMuted || micPercent <= 0) ? MutedLabel : $"{micPercent}%";
        string shortMic = TruncateTipPart(micTitle, 38);
        return $"{volLine}\n{outName}\n{micPrefix}{shortMic} ({micState})";
    }

    private static string TruncateTipPart(string? text, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(text)) return "-";
        string trimmed = text.Trim();
        return trimmed.Length <= maxLen ? trimmed : trimmed[..(maxLen - 1)] + "…";
    }

    public string FormatRouteTooltip(string? routedDeviceName) =>
        string.IsNullOrEmpty(routedDeviceName)
            ? (_isEn ? "Output: Default (click to select device)" : "Вывод: По умолчанию (кликните, чтобы выбрать устройство)")
            : (_isEn ? $"Output: {routedDeviceName} (click to change)" : $"Вывод: {routedDeviceName} (кликните, чтобы изменить)");
}
