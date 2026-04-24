using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using OCRTools.Ai;
using OCRTools.Ai.Llm;
using OCRTools_App.Services;

namespace OCRTools_App.ViewModels;

public sealed partial class ModelItemViewModel : ObservableObject
{
    private readonly ModelManager _modelManager;
    private readonly Func<Task<bool>> _confirmDeleteAsync;
    private readonly DispatcherQueue? _dispatcherQueue;

    public string Id { get; }
    public string DisplayName { get; }
    public string Version { get; }
    public string ModelType { get; }
    /// <summary>模型简短描述，用于 UI 展示（如 Paddle/Rapid 的适用场景说明）。</summary>
    public string Description { get; }

    /// <summary>是否为推荐的 LLM 模型</summary>
    [ObservableProperty]
    public partial bool IsRecommended { get; set; }

    /// <summary>推荐原因说明</summary>
    [ObservableProperty]
    public partial string? RecommendationReason { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDownload))]
    [NotifyPropertyChangedFor(nameof(CanDelete))]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(SizeText))]
    public partial ModelReadinessKind Readiness { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText))]
    public partial long SizeBytes { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDownload))]
    [NotifyPropertyChangedFor(nameof(CanDelete))]
    [NotifyPropertyChangedFor(nameof(ShowDownloadButton))]
    public partial bool IsDownloading { get; set; }

    [ObservableProperty]
    public partial double DownloadProgress { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DownloadProgressInt))]
    public partial int DownloadProgressInt { get; set; }

    /// <summary>是否为可下载的远程模型（轻量或 LLM）</summary>
    private bool IsRemoteModel => ModelType == "remote" || ModelType == "llm";

    public bool IsLlmModel => ModelType == "llm";

    /// <summary>当前设备是否支持该 LLM（仅对 LLM 生效）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDownload))]
    [NotifyPropertyChangedFor(nameof(ShowDownloadButton))]
    public partial bool IsHardwareSupported { get; set; } = true;

    /// <summary>不支持原因（仅对 LLM 生效）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HardwareHintText))]
    [NotifyPropertyChangedFor(nameof(ShowHardwareHintIcon))]
    [NotifyPropertyChangedFor(nameof(ShowPerformanceHintIcon))]
    public partial string? HardwareUnsupportedReason { get; set; }

    /// <summary>性能提示（仅对 LLM 生效；不禁用）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HardwareHintText))]
    [NotifyPropertyChangedFor(nameof(ShowHardwareHintIcon))]
    [NotifyPropertyChangedFor(nameof(ShowPerformanceHintIcon))]
    public partial string? PerformanceWarning { get; set; }

    /// <summary>是否显示“不支持”提示图标。</summary>
    public bool ShowHardwareHintIcon =>
        IsLlmModel && !IsHardwareSupported && !string.IsNullOrWhiteSpace(HardwareUnsupportedReason);

    /// <summary>是否显示“可能较慢”提示图标。</summary>
    public bool ShowPerformanceHintIcon =>
        IsLlmModel && IsHardwareSupported && !string.IsNullOrWhiteSpace(PerformanceWarning);

    /// <summary>悬浮提示文本：优先不支持原因，其次性能提示。</summary>
    public string HardwareHintText =>
        !IsHardwareSupported
            ? (HardwareUnsupportedReason ?? string.Empty)
            : (PerformanceWarning ?? string.Empty);

    /// <summary>下载按钮区域是否显示（即使禁用也显示）。</summary>
    public bool ShowDownloadButton =>
        IsRemoteModel && Readiness != ModelReadinessKind.Ready && !IsDownloading;

    public bool CanDownload =>
        ShowDownloadButton && (!IsLlmModel || IsHardwareSupported);

    public bool CanDelete =>
        IsRemoteModel && Readiness == ModelReadinessKind.Ready && !IsDownloading;

    public string StatusText => Readiness switch
    {
        ModelReadinessKind.Ready => AppResources.Get("Code_ModelManager_StatusReady"),
        ModelReadinessKind.Missing => AppResources.Get("Code_ModelManager_StatusMissing"),
        ModelReadinessKind.Corrupt => AppResources.Get("Code_ModelManager_StatusCorrupt"),
        _ => AppResources.Get("Code_ModelManager_StatusUnknown"),
    };

    public string SizeText => Readiness == ModelReadinessKind.Ready
        ? FormatBytes(SizeBytes)
        : "—";

    public IAsyncRelayCommand DownloadCommand { get; }
    public IAsyncRelayCommand DeleteCommand { get; }

    /// <summary>传统构造（使用字符串 modelType）</summary>
    public ModelItemViewModel(
        ModelStorageRow row,
        ModelReadinessKind readiness,
        string modelType,
        ModelManager modelManager,
        Func<Task<bool>> confirmDeleteAsync)
    {
        Id = row.Id;
        DisplayName = row.DisplayName;
        Version = row.Version;
        SizeBytes = row.SizeBytes;
        Readiness = readiness;
        ModelType = modelType;
        Description = ResolveDescription(row.Id);
        _modelManager = modelManager;
        _confirmDeleteAsync = confirmDeleteAsync;
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

        DownloadCommand = new AsyncRelayCommand(ExecuteDownloadAsync);
        DeleteCommand = new AsyncRelayCommand(ExecuteDeleteAsync);
    }

    /// <summary>新构造（使用 AiModelCatalogEntry 自动推断类型）</summary>
    public ModelItemViewModel(
        ModelStorageRow row,
        ModelReadinessKind readiness,
        AiModelCatalogEntry? entry,
        ModelManager modelManager,
        Func<Task<bool>> confirmDeleteAsync,
        SystemHardwareInfo? hardwareInfo = null)
    {
        Id = row.Id;
        DisplayName = row.DisplayName;
        Version = row.Version;
        SizeBytes = row.SizeBytes;
        Readiness = readiness;
        
        // 根据 entry 推断模型类型
        ModelType = entry switch
        {
            null => "remote",
            _ when entry.Runtime.Equals("llama", StringComparison.OrdinalIgnoreCase) => "llm",
            _ when entry.Source.Kind.Equals("bundled", StringComparison.OrdinalIgnoreCase) => "bundled",
            _ => "remote"
        };

        // 使用 entry 的描述或解析内置描述
        Description = entry?.LlmConfig?.Description 
            ?? ResolveDescription(row.Id) 
            ?? "";

        // LLM：若硬件不满足最低要求，禁用下载并提示
        if (ModelType == "llm" && entry?.LlmConfig is { } llmCfg && hardwareInfo is { } hw)
        {
            if (hw.TotalMemoryGb > 0 && llmCfg.MinMemoryGb > 0 && hw.TotalMemoryGb < llmCfg.MinMemoryGb)
            {
                IsHardwareSupported = false;
                HardwareUnsupportedReason = AppResources.Format(
                    "Code_LlmUnsupported_MinMemoryFmt",
                    llmCfg.MinMemoryGb,
                    hw.TotalMemoryGb);
            }

            if (IsHardwareSupported && llmCfg.RequiresAvx2 && !hw.HasAvx2)
            {
                IsHardwareSupported = false;
                HardwareUnsupportedReason = AppResources.Get("Code_LlmUnsupported_NoAvx2")
                                           ?? "不支持：当前 CPU 不支持 AVX2 指令集";
            }

            if (IsHardwareSupported && llmCfg.MinLogicalCores > 0 && hw.LogicalCoreCount < llmCfg.MinLogicalCores)
            {
                IsHardwareSupported = false;
                HardwareUnsupportedReason = AppResources.Format(
                    "Code_LlmUnsupported_MinCoresFmt",
                    llmCfg.MinLogicalCores,
                    hw.LogicalCoreCount);
            }

            // 软提示：达不到推荐配置，提示可能较慢，但不禁用
            if (IsHardwareSupported)
            {
                if (llmCfg.RecommendedMemoryGb > 0 && hw.TotalMemoryGb > 0 && hw.TotalMemoryGb < llmCfg.RecommendedMemoryGb)
                {
                    PerformanceWarning = AppResources.Format(
                        "Code_LlmWarn_RecommendedMemoryFmt",
                        llmCfg.RecommendedMemoryGb,
                        hw.TotalMemoryGb);
                }
                else if (llmCfg.RecommendedLogicalCores > 0 && hw.LogicalCoreCount < llmCfg.RecommendedLogicalCores)
                {
                    PerformanceWarning = AppResources.Format(
                        "Code_LlmWarn_RecommendedCoresFmt",
                        llmCfg.RecommendedLogicalCores,
                        hw.LogicalCoreCount);
                }
            }
        }

        _modelManager = modelManager;
        _confirmDeleteAsync = confirmDeleteAsync;
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

        DownloadCommand = new AsyncRelayCommand(ExecuteDownloadAsync);
        DeleteCommand = new AsyncRelayCommand(ExecuteDeleteAsync);
    }

    private async Task ExecuteDownloadAsync()
    {
        RunOnUi(() =>
        {
            IsDownloading = true;
            DownloadProgress = 0;
            DownloadProgressInt = 0;
        });
        try
        {
            var progress = new Progress<ModelDownloadProgress>(p =>
            {
                RunOnUi(() =>
                {
                    if (p.TotalBytes is > 0)
                    {
                        DownloadProgress = Math.Clamp((double)p.BytesTransferred / p.TotalBytes.Value * 100.0, 0, 100);
                        DownloadProgressInt = (int)DownloadProgress;
                    }
                    else if (p.Phase == ModelInstallPhase.Complete)
                    {
                        DownloadProgress = 100;
                        DownloadProgressInt = 100;
                    }
                });
            });

            // 使用应用关闭取消令牌，确保应用关闭时能取消下载
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(AiServices.AppShutdownToken);
            // 不要 ConfigureAwait(false)：后续会更新可绑定属性，必须回到 UI 线程
            await _modelManager.EnsureModelAsync(Id, progress, cts.Token);
            await RefreshStatusAsync();
        }
        catch (OperationCanceledException)
        {
            // 保持静默：用户取消或任务被取消（包括应用关闭）
        }
        catch (Exception ex)
        {
            // 避免异常冒泡导致 UI 崩溃；状态刷新后会显示“损坏/缺失”
            Trace.TraceWarning($"[ModelItemViewModel] 下载/安装失败 (modelId={Id}): {ex}");
            RunOnUi(() => Readiness = ModelReadinessKind.Corrupt);
        }
        finally
        {
            RunOnUi(() => IsDownloading = false);
        }
    }

    private async Task ExecuteDeleteAsync()
    {
        // 确认对话框发生在 UI 线程
        var confirmed = await _confirmDeleteAsync();
        if (!confirmed)
            return;

        await _modelManager.DeleteUserInstalledAsync(Id, CancellationToken.None);
        await RefreshStatusAsync();
    }

    private async Task RefreshStatusAsync()
    {
        var readiness = await _modelManager.GetReadinessAsync(Id, CancellationToken.None);
        RunOnUi(() => Readiness = readiness.Kind);

        var rows = _modelManager.ListModelStorageRows();
        foreach (var r in rows)
        {
            if (r.Id == Id)
            {
                RunOnUi(() => SizeBytes = r.SizeBytes);
                break;
            }
        }
    }

    private void RunOnUi(Action action)
    {
        if (_dispatcherQueue is { } dq && !dq.HasThreadAccess)
            dq.TryEnqueue(() => action());
        else
            action();
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1_073_741_824)
            return $"{bytes / 1_073_741_824.0:F1} GB";
        if (bytes >= 1_048_576)
            return $"{bytes / 1_048_576.0:F1} MB";
        if (bytes >= 1_024)
            return $"{bytes / 1_024.0:F1} KB";
        return $"{bytes} B";
    }

    private static string ResolveDescription(string modelId) => modelId.ToLowerInvariant() switch
    {
        "umi-ocr-paddle" => AppResources.Get("Code_ModelDesc_UmiPaddle"),
        "umi-ocr-rapid" => AppResources.Get("Code_ModelDesc_UmiRapid"),
        _ => string.Empty,
    };
}
