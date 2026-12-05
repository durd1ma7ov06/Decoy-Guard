using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using DecoyGuard.Application.Audit;
using DecoyGuard.Desktop.Services;
using DecoyGuard.Domain.Audit;
using DecoyGuard.Domain.Honeytokens;
using DecoyGuard.WindowsMonitor.Delivery;
using DecoyGuard.WindowsMonitor.Monitoring;

namespace DecoyGuard.Desktop.ViewModels;

public sealed class AuditEventDisplayItem
{
    public required Guid Id { get; init; }
    public required string VaqtLokal { get; init; }
    public required string Manba { get; init; }
    public required string Amal { get; init; }
    public required string Obyekt { get; init; }
    public required string Natija { get; init; }
    public required string Subyekt { get; init; }
    public required AuditEvent Raw { get; init; }
}

public sealed class AlertDisplayItem
{
    public required Guid Id { get; init; }
    public required Guid AuditEventId { get; init; }
    public required string Daraja { get; init; }
    public required string Holat { get; init; }
    public required string VaqtLokal { get; init; }
    public required string Manba { get; init; }
    public required string Amal { get; init; }
    public required string Subyekt { get; init; }
    public required AlertListItem Raw { get; init; }
}

public sealed class TelemetryChangeItem
{
    public required string Vaqt { get; init; }
    public required string Cpu { get; init; }
    public required string Ram { get; init; }
    public required string RamOzgarish { get; init; }
    public required string Disk { get; init; }
    public required string Holat { get; init; }
}

public sealed class MainViewModel : ViewModelBase, IAsyncDisposable
{
    private readonly ApiClient _api = new();
    private readonly EmbeddedApiLauncher _apiLauncher = new();
    private readonly BaselineStore _baselineStore = new();
    private readonly PendingEventQueue _pendingQueue;
    private readonly DecoyFileWatcherService _watcherService;
    private readonly SystemTelemetryService _telemetryService = new();
    private readonly DispatcherTimer _telemetryTimer;
    private double? _lastUsedRamGb;

    public event Action<string, string>? CriticalNotificationRaised;

    private string _username = "operator";
    private string _password = string.Empty;
    private string _loginError = string.Empty;
    private bool _isLoggedIn;
    private string _activeRoleText = "Kirilmagan";
    private UserRole? _activeRole;

    private string _apiStatusText = "Tekshirilmoqda...";
    private string _monitorRootPath = Path.Combine(BaselineStore.GetDefaultAppDataRoot(), "demo", "files");
    private string _monitorStatusText = "Kuzatuv to‘xtatilgan";
    private int _pendingQueueCount;

    private DocumentSummary? _selectedDocument;
    private string _documentResultText = string.Empty;
    private string _documentBodyText = string.Empty;

    private string _selectedSourceFilter = "Barchasi";
    private DateTime? _fromDateFilter;
    private DateTime? _toDateFilter;
    private AuditEventDisplayItem? _selectedAuditEvent;
    private AlertDisplayItem? _selectedAlert;
    private AuditEventDisplayItem? _selectedFileDecoyEvent;
    private AuditEventDisplayItem? _selectedHoneytokenEvent;
    private string _selectedAuditDetailsText = "Tafsilotlarni ko‘rish uchun yozuvni tanlang.";
    private string _selectedAlertDetailsText = "Tafsilotlarni ko‘rish uchun signalni tanlang.";
    private string _selectedFileDecoyDetailsText = "Tafsilotlarni ko‘rish uchun tuzoq hodisasini tanlang.";
    private string _selectedHoneytokenDetailsText = "Tafsilotlarni ko‘rish uchun honeytoken hodisasini tanlang.";
    private int _selectedTabIndex;
    private string _statusMessage = string.Empty;
    private int _newAlertsCount;
    private bool _isApiConnected;
    private bool _isMonitorActive;
    private bool _isAdminOrOperator;
    private int _totalDecoysCount;

    private string _ramSummaryText = "0 / 0 GB";
    private int _ramPercent;
    private string _cpuSummaryText = "0%";
    private double _cpuPercent;
    private string _diskSummaryText = "0 GB bo‘sh";
    private int _diskPercent;
    private string _machineInfoText = Environment.MachineName;
    private string _appMemoryText = "0 MB";

    public MainViewModel()
    {
        _pendingQueue = new PendingEventQueue(_api.HttpClient);
        _watcherService = new DecoyFileWatcherService(_pendingQueue);

        _watcherService.OnStatusChanged += msg =>
            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
            {
                MonitorStatusText = msg;
                IsMonitorActive = _watcherService.IsRunning;
                PendingQueueCount = _pendingQueue.PendingCount;
            });

        _watcherService.OnNotification += note =>
            System.Windows.Application.Current?.Dispatcher.Invoke(async () =>
            {
                StatusMessage = $"Tuzoq signali ({note.ObservedAt.ToLocalTime():HH:mm:ss}): {note.Summary}";
                PendingQueueCount = _pendingQueue.PendingCount;
                CriticalNotificationRaised?.Invoke("DecoyGuard: Tuzoq fayl signali", note.Summary);
                if (IsLoggedIn && ActiveRole is UserRole.Operator or UserRole.Auditor)
                {
                    await LoadAuditAsync();
                    await LoadAlertsAsync();
                }
            });

        LoginCommand = new AsyncRelayCommand(_ => LoginAsync());
        LogoutCommand = new AsyncRelayCommand(_ => LogoutAsync());
        StartMonitorCommand = new AsyncRelayCommand(_ => StartMonitorAsync());
        StopMonitorCommand = new AsyncRelayCommand(_ => StopMonitorAsync());
        RescanMonitorCommand = new AsyncRelayCommand(_ => RescanMonitorAsync());
        OpenDemoFolderCommand = new AsyncRelayCommand(_ => OpenDemoFolderAsync());
        RefreshDocumentsCommand = new AsyncRelayCommand(_ => LoadDocumentsAsync());
        OpenDocumentCommand = new AsyncRelayCommand(_ => OpenSelectedDocumentAsync(), _ => SelectedDocument is not null);
        RefreshAuditCommand = new AsyncRelayCommand(_ => LoadAuditAsync());
        ExportCsvCommand = new AsyncRelayCommand(_ => ExportAuditCsvAsync());
        RefreshAlertsCommand = new AsyncRelayCommand(_ => LoadAlertsAsync());
        AcknowledgeAlertCommand = new AsyncRelayCommand(_ => AcknowledgeSelectedAlertAsync(), _ => SelectedAlert is not null);
        GoToAuditFromAlertCommand = new AsyncRelayCommand(_ => JumpToAuditEventAsync(), _ => SelectedAlert is not null);
        NavigateCommand = new AsyncRelayCommand(param =>
        {
            if (param is string s && int.TryParse(s, out var idx))
            {
                SelectedTabIndex = idx;
            }
            return Task.CompletedTask;
        });

        SourceFilterOptions = ["Barchasi", "FileDecoy", "Honeytoken", "Auth", "System"];

        _telemetryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _telemetryTimer.Tick += (_, _) => UpdateTelemetry();
    }

    public ObservableCollection<BaselineDecoyEntry> DecoyFiles { get; } = new();
    public ObservableCollection<DocumentSummary> Documents { get; } = new();
    public ObservableCollection<AuditEventDisplayItem> AuditEvents { get; } = new();
    public ObservableCollection<AuditEventDisplayItem> FileDecoyEvents { get; } = new();
    public ObservableCollection<AuditEventDisplayItem> HoneytokenEvents { get; } = new();
    public ObservableCollection<AlertDisplayItem> Alerts { get; } = new();
    public ObservableCollection<TelemetryChangeItem> TelemetryHistory { get; } = new();
    public IReadOnlyList<string> SourceFilterOptions { get; }

    public string Username { get => _username; set => SetProperty(ref _username, value); }
    public string Password { get => _password; set => SetProperty(ref _password, value); }
    public string LoginError { get => _loginError; set => SetProperty(ref _loginError, value); }
    public bool IsLoggedIn { get => _isLoggedIn; set => SetProperty(ref _isLoggedIn, value); }
    public string ActiveRoleText { get => _activeRoleText; set => SetProperty(ref _activeRoleText, value); }
    public UserRole? ActiveRole { get => _activeRole; set => SetProperty(ref _activeRole, value); }

    public string ApiStatusText { get => _apiStatusText; set => SetProperty(ref _apiStatusText, value); }
    public string MonitorRootPath { get => _monitorRootPath; set => SetProperty(ref _monitorRootPath, value); }
    public string MonitorStatusText { get => _monitorStatusText; set => SetProperty(ref _monitorStatusText, value); }
    public int PendingQueueCount { get => _pendingQueueCount; set => SetProperty(ref _pendingQueueCount, value); }

    public DocumentSummary? SelectedDocument
    {
        get => _selectedDocument;
        set
        {
            if (SetProperty(ref _selectedDocument, value))
            {
                OpenDocumentCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string DocumentResultText { get => _documentResultText; set => SetProperty(ref _documentResultText, value); }
    public string DocumentBodyText { get => _documentBodyText; set => SetProperty(ref _documentBodyText, value); }

    public string SelectedSourceFilter { get => _selectedSourceFilter; set => SetProperty(ref _selectedSourceFilter, value); }
    public DateTime? FromDateFilter { get => _fromDateFilter; set => SetProperty(ref _fromDateFilter, value); }
    public DateTime? ToDateFilter { get => _toDateFilter; set => SetProperty(ref _toDateFilter, value); }

    public AuditEventDisplayItem? SelectedAuditEvent
    {
        get => _selectedAuditEvent;
        set
        {
            if (SetProperty(ref _selectedAuditEvent, value))
            {
                SelectedAuditDetailsText = value is null
                    ? "Tafsilotlarni ko‘rish uchun yozuvni tanlang."
                    : FormatDetailsJson(value.Raw.DetailsJson);
            }
        }
    }

    public AlertDisplayItem? SelectedAlert
    {
        get => _selectedAlert;
        set
        {
            if (SetProperty(ref _selectedAlert, value))
            {
                AcknowledgeAlertCommand.RaiseCanExecuteChanged();
                GoToAuditFromAlertCommand.RaiseCanExecuteChanged();
                SelectedAlertDetailsText = value is null
                    ? "Tafsilotlarni ko‘rish uchun signalni tanlang."
                    : FormatDetailsJson(value.Raw.DetailsJson);
            }
        }
    }

    public AuditEventDisplayItem? SelectedFileDecoyEvent
    {
        get => _selectedFileDecoyEvent;
        set
        {
            if (SetProperty(ref _selectedFileDecoyEvent, value))
            {
                SelectedFileDecoyDetailsText = value is null
                    ? "Tafsilotlarni ko‘rish uchun tuzoq hodisasini tanlang."
                    : FormatDetailsJson(value.Raw.DetailsJson);
            }
        }
    }

    public AuditEventDisplayItem? SelectedHoneytokenEvent
    {
        get => _selectedHoneytokenEvent;
        set
        {
            if (SetProperty(ref _selectedHoneytokenEvent, value))
            {
                SelectedHoneytokenDetailsText = value is null
                    ? "Tafsilotlarni ko‘rish uchun honeytoken hodisasini tanlang."
                    : FormatDetailsJson(value.Raw.DetailsJson);
            }
        }
    }

    public string SelectedFileDecoyDetailsText
    {
        get => _selectedFileDecoyDetailsText;
        set => SetProperty(ref _selectedFileDecoyDetailsText, value);
    }

    public string SelectedHoneytokenDetailsText
    {
        get => _selectedHoneytokenDetailsText;
        set => SetProperty(ref _selectedHoneytokenDetailsText, value);
    }

    public string SelectedAuditDetailsText
    {
        get => _selectedAuditDetailsText;
        set => SetProperty(ref _selectedAuditDetailsText, value);
    }

    public string SelectedAlertDetailsText
    {
        get => _selectedAlertDetailsText;
        set => SetProperty(ref _selectedAlertDetailsText, value);
    }

    public int SelectedTabIndex { get => _selectedTabIndex; set => SetProperty(ref _selectedTabIndex, value); }
    public string StatusMessage { get => _statusMessage; set => SetProperty(ref _statusMessage, value); }
    public int NewAlertsCount { get => _newAlertsCount; set => SetProperty(ref _newAlertsCount, value); }
    public bool IsApiConnected { get => _isApiConnected; set => SetProperty(ref _isApiConnected, value); }
    public bool IsMonitorActive { get => _isMonitorActive; set => SetProperty(ref _isMonitorActive, value); }
    public bool IsAdminOrOperator { get => _isAdminOrOperator; set => SetProperty(ref _isAdminOrOperator, value); }
    public int TotalDecoysCount { get => _totalDecoysCount; set => SetProperty(ref _totalDecoysCount, value); }

    public string RamSummaryText { get => _ramSummaryText; set => SetProperty(ref _ramSummaryText, value); }
    public int RamPercent { get => _ramPercent; set => SetProperty(ref _ramPercent, value); }
    public string CpuSummaryText { get => _cpuSummaryText; set => SetProperty(ref _cpuSummaryText, value); }
    public double CpuPercent { get => _cpuPercent; set => SetProperty(ref _cpuPercent, value); }
    public string DiskSummaryText { get => _diskSummaryText; set => SetProperty(ref _diskSummaryText, value); }
    public int DiskPercent { get => _diskPercent; set => SetProperty(ref _diskPercent, value); }
    public string MachineInfoText { get => _machineInfoText; set => SetProperty(ref _machineInfoText, value); }
    public string AppMemoryText { get => _appMemoryText; set => SetProperty(ref _appMemoryText, value); }

    public AsyncRelayCommand LoginCommand { get; }
    public AsyncRelayCommand LogoutCommand { get; }
    public AsyncRelayCommand NavigateCommand { get; }
    public AsyncRelayCommand StartMonitorCommand { get; }
    public AsyncRelayCommand StopMonitorCommand { get; }
    public AsyncRelayCommand RescanMonitorCommand { get; }
    public AsyncRelayCommand OpenDemoFolderCommand { get; }
    public AsyncRelayCommand RefreshDocumentsCommand { get; }
    public AsyncRelayCommand OpenDocumentCommand { get; }
    public AsyncRelayCommand RefreshAuditCommand { get; }
    public AsyncRelayCommand ExportCsvCommand { get; }
    public AsyncRelayCommand RefreshAlertsCommand { get; }
    public AsyncRelayCommand AcknowledgeAlertCommand { get; }
    public AsyncRelayCommand GoToAuditFromAlertCommand { get; }

    public async Task InitializeAsync()
    {
        ApiStatusText = "API ishga tushirilmoqda...";
        var ready = await _apiLauncher.EnsureApiRunningAsync(_api);
        IsApiConnected = ready;
        ApiStatusText = ready ? "API va PostgreSQL tayyor" : "API yoki PostgreSQL ulanmagan";

        try
        {
            var entries = await _baselineStore.LoadOrCreateDemoAsync(MonitorRootPath);
            DecoyFiles.Clear();
            foreach (var e in entries)
            {
                DecoyFiles.Add(e);
            }
            TotalDecoysCount = DecoyFiles.Count;
        }
        catch (Exception ex)
        {
            LoginError = $"Tuzoq baseline xatosi: {ex.Message}";
            MonitorStatusText = "Kuzatuvni ishga tushirib bo‘lmadi";
        }

        PendingQueueCount = _pendingQueue.PendingCount;
        if (IsServiceMonitoring())
        {
            IsMonitorActive = true;
            MonitorStatusText = "Windows xizmati kuzatuvni olib bormoqda";
        }
        UpdateTelemetry();
        _telemetryTimer.Start();
    }

    private void UpdateTelemetry()
    {
        var snap = _telemetryService.Capture();
        RamPercent = snap.RamLoadPercent;
        RamSummaryText = $"{snap.UsedRamGb:F1} / {snap.TotalRamGb:F1} GB ({snap.RamLoadPercent}%)";
        CpuPercent = snap.CpuPercent;
        CpuSummaryText = $"{snap.CpuPercent:F1}%";
        DiskPercent = snap.DiskUsedPercent;
        DiskSummaryText = $"{snap.DiskFreeGb:F1} GB bo‘sh / {snap.DiskTotalGb:F0} GB";
        MachineInfoText = $"{snap.MachineName}  •  Uptime: {snap.UptimeText}";
        AppMemoryText = $"Ilova xotirasi: {snap.AppMemoryMb:F1} MB";

        string deltaText = "Boshlang‘ich";
        if (_lastUsedRamGb.HasValue)
        {
            double diffMb = (snap.UsedRamGb - _lastUsedRamGb.Value) * 1024.0;
            deltaText = Math.Abs(diffMb) < 1.0
                ? "0 MB"
                : (diffMb > 0 ? $"+{diffMb:F0} MB" : $"{diffMb:F0} MB");
        }
        _lastUsedRamGb = snap.UsedRamGb;

        string stateNote = snap.RamLoadPercent >= 85 || snap.CpuPercent >= 85
            ? "Yuqori yuklama"
            : "Me’yorda";

        TelemetryHistory.Insert(0, new TelemetryChangeItem
        {
            Vaqt = snap.TimestampLocal.ToString("HH:mm:ss"),
            Cpu = $"{snap.CpuPercent:F1}%",
            Ram = $"{snap.UsedRamGb:F1} GB ({snap.RamLoadPercent}%)",
            RamOzgarish = deltaText,
            Disk = $"{snap.DiskFreeGb:F1} GB bo‘sh",
            Holat = stateNote
        });

        while (TelemetryHistory.Count > 50)
        {
            TelemetryHistory.RemoveAt(TelemetryHistory.Count - 1);
        }
    }

    private static string FormatDetailsJson(string detailsJson)
    {
        if (string.IsNullOrWhiteSpace(detailsJson) || detailsJson == "{}")
        {
            return "Qo‘shimcha dalil maydonlari yo‘q.";
        }

        try
        {
            using var doc = JsonDocument.Parse(detailsJson);
            var sb = new StringBuilder();
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.Null)
                {
                    continue;
                }

                string label = prop.Name switch
                {
                    "relativePath" => "Tuzoq fayl",
                    "newRelativePath" => "Yangi yo‘l",
                    "previousSha256" => "Oldingi SHA-256",
                    "currentSha256" => "Yangi SHA-256",
                    "entropy" => "Shannon entropiyasi (0–8)",
                    "suspectedEncryption" => "Shifrlash gumoni",
                    "ransomwareExtension" => "Ransomware kengaytmasi",
                    "extraInfo" => "Izoh",
                    "documentTitle" => "Hujjat sarlavhasi",
                    "classification" => "Tasnif",
                    "reasonCode" => "Sabab kodi",
                    "role" => "Rol",
                    "monitorId" => "Kuzatuv ID",
                    _ => prop.Name
                };
                sb.AppendLine($"{label}: {prop.Value}");
            }

            return sb.Length > 0 ? sb.ToString().TrimEnd() : detailsJson;
        }
        catch
        {
            return detailsJson;
        }
    }

    private static string? ResolveMonitorKey()
    {
        var fromEnv = Environment.GetEnvironmentVariable("DECOYGUARD_MONITOR_KEY");
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            return fromEnv;
        }

        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "Api", ".env"),
            Path.Combine(AppContext.BaseDirectory, ".env"),
            Path.Combine(BaselineStore.GetDefaultAppDataRoot(), ".env")
        };

        foreach (var path in candidates)
        {
            if (!File.Exists(path))
            {
                continue;
            }

            foreach (var line in File.ReadAllLines(path))
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("DECOYGUARD_MONITOR_KEY=", StringComparison.Ordinal))
                {
                    return trimmed["DECOYGUARD_MONITOR_KEY=".Length..].Trim();
                }
            }
        }

        return null;
    }

    private Task OpenDemoFolderAsync()
    {
        Directory.CreateDirectory(MonitorRootPath);
        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"\"{MonitorRootPath}\"",
            UseShellExecute = true
        });
        return Task.CompletedTask;
    }

    private async Task LoginAsync()
    {
        LoginError = string.Empty;
        var (session, error) = await _api.LoginAsync(Username, Password);
        if (session is null)
        {
            LoginError = error ?? "Kirish amalga oshmadi.";
            return;
        }

        IsLoggedIn = true;
        ActiveRole = session.Role;
        IsAdminOrOperator = session.Role is UserRole.Operator or UserRole.Auditor;
        ActiveRoleText = session.Role == UserRole.Employee ? "Xodim" : "Admin / Operator";
        Password = string.Empty;

        var monitorKey = ResolveMonitorKey();
        _pendingQueue.ConfigureAuth(monitorKey, session.Token);

        await LoadDocumentsAsync();
        if (IsAdminOrOperator)
        {
            await LoadAuditAsync();
            await LoadAlertsAsync();
        }
        else
        {
            AuditEvents.Clear();
            Alerts.Clear();
            NewAlertsCount = 0;
        }

        SelectedTabIndex = 0;
        StatusMessage = $"Tizimga kirildi: {session.Username} ({ActiveRoleText})";
    }

    private async Task LogoutAsync()
    {
        await _api.LogoutAsync();
        IsLoggedIn = false;
        ActiveRole = null;
        IsAdminOrOperator = false;
        ActiveRoleText = "Kirilmagan";
        NewAlertsCount = 0;
        Documents.Clear();
        AuditEvents.Clear();
        FileDecoyEvents.Clear();
        HoneytokenEvents.Clear();
        Alerts.Clear();
        DocumentResultText = string.Empty;
        DocumentBodyText = string.Empty;
        SelectedTabIndex = 0;
        StatusMessage = "Sessiya yakunlandi.";
    }

    private async Task StartMonitorAsync()
    {
        if (IsServiceMonitoring())
        {
            IsMonitorActive = true;
            MonitorStatusText = "Windows xizmati kuzatuvni olib bormoqda";
            StatusMessage = "Kuzatuv allaqachon DecoyGuardMonitor Windows xizmati orqali faol.";
            if (IsAdminOrOperator)
            {
                await LoadAuditAsync();
                await LoadAlertsAsync();
            }
            return;
        }
        IReadOnlyList<BaselineDecoyEntry> entries;
        try
        {
            entries = await _baselineStore.LoadOrCreateDemoAsync(MonitorRootPath);
        }
        catch (Exception ex)
        {
            MonitorStatusText = "Kuzatuvni ishga tushirib bo‘lmadi";
            StatusMessage = $"Tuzoq baseline xatosi: {ex.Message}";
            return;
        }

        DecoyFiles.Clear();
        foreach (var e in entries)
        {
            DecoyFiles.Add(e);
        }
        TotalDecoysCount = DecoyFiles.Count;

        var monitorKey = ResolveMonitorKey();
        _pendingQueue.ConfigureAuth(monitorKey, _api.CurrentToken);

        await _watcherService.StartAsync(entries);
        PendingQueueCount = _pendingQueue.PendingCount;
    }

    private async Task StopMonitorAsync()
    {
        if (IsServiceMonitoring())
        {
            IsMonitorActive = true;
            MonitorStatusText = "Windows xizmati kuzatuvni davom ettirmoqda";
            return;
        }
        await _watcherService.StopAsync();
        PendingQueueCount = _pendingQueue.PendingCount;
    }

    private async Task RescanMonitorAsync()
    {
        if (IsServiceMonitoring())
        {
            StatusMessage = "Windows xizmati tuzoq fayllarni har daqiqada qayta tekshiradi.";
            return;
        }
        await _watcherService.RescanAllAsync();
        PendingQueueCount = _pendingQueue.PendingCount;
        StatusMessage = "Tuzoq fayllar qayta tekshirildi.";
    }

    private static bool IsServiceMonitoring()
    {
        var heartbeat = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "DecoyGuard", "state", "monitor-service.heartbeat");
        if (!File.Exists(heartbeat)) return false;
        try
        {
            return DateTimeOffset.UtcNow - File.GetLastWriteTimeUtc(heartbeat) < TimeSpan.FromSeconds(45);
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private async Task LoadDocumentsAsync()
    {
        if (!IsLoggedIn)
        {
            return;
        }

        try
        {
            var docs = await _api.GetDocumentsAsync();
            Documents.Clear();
            foreach (var d in docs)
            {
                Documents.Add(d);
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Hujjatlarni yuklashda xatolik: {ex.Message}";
        }
    }

    private async Task OpenSelectedDocumentAsync()
    {
        if (SelectedDocument is null)
        {
            return;
        }

        var (allowed, data, message) = await _api.OpenDocumentAsync(SelectedDocument.Id);
        DocumentResultText = allowed ? $"Ruxsat berildi: {message}" : $"Rad etildi: {message}";
        DocumentBodyText = allowed ? (data?.Body ?? string.Empty) : string.Empty;

        if (IsAdminOrOperator)
        {
            await LoadAuditAsync();
            await LoadAlertsAsync();
        }
    }

    private async Task LoadAuditAsync()
    {
        if (!IsLoggedIn || ActiveRole is not (UserRole.Operator or UserRole.Auditor))
        {
            return;
        }

        try
        {
            AuditSource? source = Enum.TryParse<AuditSource>(SelectedSourceFilter, out var parsed)
                ? parsed
                : null;

            DateTimeOffset? fromUtc = FromDateFilter.HasValue
                ? new DateTimeOffset(DateTime.SpecifyKind(FromDateFilter.Value.Date, DateTimeKind.Local)).ToUniversalTime()
                : null;
            DateTimeOffset? toUtc = ToDateFilter.HasValue
                ? new DateTimeOffset(DateTime.SpecifyKind(ToDateFilter.Value.Date.AddDays(1).AddTicks(-1), DateTimeKind.Local)).ToUniversalTime()
                : null;

            var page = await _api.GetAuditEventsAsync(source, fromUtc, toUtc);
            AuditEvents.Clear();
            foreach (var e in page.Items)
            {
                AuditEvents.Add(ToDisplayItem(e));
            }

            var filePage = await _api.GetAuditEventsAsync(AuditSource.FileDecoy, null, null, 1, 50);
            FileDecoyEvents.Clear();
            foreach (var e in filePage.Items)
            {
                FileDecoyEvents.Add(ToDisplayItem(e));
            }

            var honeyPage = await _api.GetAuditEventsAsync(AuditSource.Honeytoken, null, null, 1, 50);
            HoneytokenEvents.Clear();
            foreach (var e in honeyPage.Items)
            {
                HoneytokenEvents.Add(ToDisplayItem(e));
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Jurnalni yuklashda xatolik: {ex.Message}";
        }
    }

    private static AuditEventDisplayItem ToDisplayItem(AuditEvent e)
        => new()
        {
            Id = e.Id,
            VaqtLokal = e.ObservedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"),
            Manba = e.Source.ToString(),
            Amal = e.EventType,
            Obyekt = e.TargetId?.ToString() ?? "-",
            Natija = e.Outcome.ToString(),
            Subyekt = e.ActorId,
            Raw = e
        };

    private async Task ExportAuditCsvAsync()
    {
        if (AuditEvents.Count == 0)
        {
            StatusMessage = "Eksport qilish uchun jurnal yozuvlari yo‘q.";
            return;
        }

        var path = await CsvExporter.ExportAuditEventsAsync(AuditEvents.Select(x => x.Raw));
        StatusMessage = $"CSV eksport saqlandi: {path}";
    }

    private async Task LoadAlertsAsync()
    {
        if (!IsLoggedIn || ActiveRole is not (UserRole.Operator or UserRole.Auditor))
        {
            return;
        }

        try
        {
            var page = await _api.GetAlertsAsync();
            Alerts.Clear();
            int newCount = 0;
            foreach (var a in page.Items)
            {
                if (a.Status == AlertStatus.New)
                {
                    newCount++;
                }

                Alerts.Add(new AlertDisplayItem
                {
                    Id = a.Id,
                    AuditEventId = a.AuditEventId,
                    Daraja = a.Severity.ToString(),
                    Holat = a.Status == AlertStatus.New ? "Yangi" : "Ko‘rilgan",
                    VaqtLokal = a.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"),
                    Manba = a.Source.ToString(),
                    Amal = a.EventType,
                    Subyekt = a.ActorId,
                    Raw = a
                });
            }
            NewAlertsCount = newCount;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ogohlantirishlarni yuklashda xatolik: {ex.Message}";
        }
    }

    private async Task AcknowledgeSelectedAlertAsync()
    {
        if (SelectedAlert is null)
        {
            return;
        }

        if (ActiveRole != UserRole.Operator)
        {
            StatusMessage = "Faqat Operator signalni ko‘rilgan qilib belgilay oladi.";
            return;
        }

        var ok = await _api.AcknowledgeAlertAsync(SelectedAlert.Id);
        if (ok)
        {
            StatusMessage = "Ogohlantirish ko‘rilgan deb belgilandi.";
            await LoadAlertsAsync();
        }
        else
        {
            StatusMessage = "Ogohlantirishni yangilab bo‘lmadi.";
        }
    }

    private async Task JumpToAuditEventAsync()
    {
        if (SelectedAlert is null)
        {
            return;
        }

        await LoadAuditAsync();
        SelectedAuditEvent = AuditEvents.FirstOrDefault(e => e.Id == SelectedAlert.AuditEventId);
        SelectedTabIndex = 3;
    }

    public async ValueTask DisposeAsync()
    {
        _telemetryTimer.Stop();
        await _watcherService.DisposeAsync();
        await _apiLauncher.DisposeAsync();
    }
}

