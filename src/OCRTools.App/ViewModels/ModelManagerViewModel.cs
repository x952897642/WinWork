using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using OCRTools.Ai;
using OCRTools.Ai.Llm;
using OCRTools_App.Services;

namespace OCRTools_App.ViewModels;

public sealed partial class ModelManagerViewModel : ObservableObject
{
    private readonly Func<string, Task<bool>> _confirmDeleteAsync;
    private readonly DispatcherQueue? _dispatcherQueue;

    public ObservableCollection<ModelGroupViewModel> Groups { get; } = [];

    /// <summary>系统硬件信息</summary>
    [ObservableProperty]
    public partial SystemHardwareInfo? HardwareInfo { get; set; }

    /// <summary>LLM 推荐等级信息</summary>
    [ObservableProperty]
    public partial LlmRecommendationInfo? LlmRecommendation { get; set; }

    /// <summary>是否显示 LLM 推荐卡片</summary>
    [ObservableProperty]
    public partial bool ShowLlmRecommendation { get; set; }

    /// <summary>硬件摘要文本</summary>
    [ObservableProperty]
    public partial string? HardwareSummary { get; set; }

    public IAsyncRelayCommand RefreshCommand { get; }

    public ModelManagerViewModel(Func<string, Task<bool>> confirmDeleteAsync)
    {
        _confirmDeleteAsync = confirmDeleteAsync;
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        RefreshCommand = new AsyncRelayCommand(RefreshAsync);
    }

    public ModelManagerViewModel() : this(_ => Task.FromResult(false)) { }

    private async Task RefreshAsync()
    {
        // 首次加载时检测硬件和生成推荐
        if (HardwareInfo is null)
        {
            HardwareInfo = SystemHardwareInfo.Detect();
            HardwareSummary = HardwareInfo.GetSummary();
            
            var recommender = new SmartLlmRecommender(HardwareInfo);
            LlmRecommendation = recommender.GetRecommendation();
            ShowLlmRecommendation = LlmRecommendation.Level != LlmRecommendationLevel.Unsupported;
        }

        var groups = await BuildGroupsAsync().ConfigureAwait(false);

        void UpdateUi()
        {
            Groups.Clear();
            foreach (var group in groups)
            {
                if (group.Items.Count > 0)
                    Groups.Add(group);
            }
        }

        if (_dispatcherQueue is { } dq)
            dq.TryEnqueue(UpdateUi);
        else
            UpdateUi();
    }

    private async Task<List<ModelGroupViewModel>> BuildGroupsAsync()
    {
        // 创建三个分组
        var bundledGroup = new ModelGroupViewModel(
            AppResources.Get("Code_ModelManager_BundledGroup"), 
            "bundled");
        var lightweightGroup = new ModelGroupViewModel(
            AppResources.Get("Code_ModelManager_LightweightGroup") ?? "轻量模型", 
            "remote");
        var llmGroup = new ModelGroupViewModel(
            AppResources.Get("Code_ModelManager_LlmGroup") ?? "智能助手", 
            "llm");

        var modelManager = AiServices.Models;
        if (modelManager is null)
            return [bundledGroup, lightweightGroup, llmGroup];

        var rows = modelManager.ListModelStorageRows();
        var entryMap = BuildEntryMap(modelManager);

        // 获取推荐建议（用于标记推荐模型）
        var recommender = HardwareInfo != null 
            ? new SmartLlmRecommender(HardwareInfo) 
            : null;
        var suggestion = recommender?.GetModelSuggestion();
        var recommendedIds = suggestion?.RecommendedModelIds?.ToHashSet(StringComparer.OrdinalIgnoreCase) 
            ?? new HashSet<string>();

        foreach (var row in rows)
        {
            var entry = entryMap.TryGetValue(row.Id, out var e) ? e : null;
            var category = GetModelCategory(entry);
            var readiness = await modelManager.GetReadinessAsync(row.Id, CancellationToken.None).ConfigureAwait(false);

            var capturedId = row.Id;
            Func<Task<bool>> confirmDelete = () => _confirmDeleteAsync(capturedId);

            var vm = new ModelItemViewModel(row, readiness.Kind, entry, modelManager, confirmDelete);

            // 标记是否为推荐的 LLM 模型
            if (category == "llm" && recommendedIds.Contains(row.Id))
            {
                vm.IsRecommended = true;
                vm.RecommendationReason = "根据您的设备配置推荐";
            }

            switch (category)
            {
                case "bundled":
                    bundledGroup.Items.Add(vm);
                    break;
                case "lightweight":
                    lightweightGroup.Items.Add(vm);
                    break;
                case "llm":
                    llmGroup.Items.Add(vm);
                    break;
            }
        }

        // 对 LLM 模型排序：推荐的在前
        var sortedLlm = llmGroup.Items
            .OrderByDescending(vm => vm.IsRecommended)
            .ThenBy(vm => vm.DisplayName)
            .ToList();
        llmGroup.Items.Clear();
        foreach (var item in sortedLlm)
            llmGroup.Items.Add(item);

        return [bundledGroup, lightweightGroup, llmGroup];
    }

    private static string GetModelCategory(AiModelCatalogEntry? entry)
    {
        if (entry == null) return "lightweight";
        
        // runtime=llama 的是 LLM 模型
        if (entry.Runtime.Equals("llama", StringComparison.OrdinalIgnoreCase))
            return "llm";
        
        // source.kind=bundled 的是内置模型
        if (entry.Source.Kind.Equals("bundled", StringComparison.OrdinalIgnoreCase))
            return "bundled";
        
        return "lightweight";
    }

    private static Dictionary<string, AiModelCatalogEntry> BuildEntryMap(ModelManager modelManager)
    {
        var map = new Dictionary<string, AiModelCatalogEntry>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var entry in modelManager.Catalog.All)
                map[entry.Id] = entry;
        }
        catch { }
        return map;
    }

    private static Dictionary<string, string> BuildTypeMap(ModelManager modelManager)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            foreach (var entry in modelManager.Catalog.All)
                map[entry.Id] = entry.Source.Kind;
        }
        catch
        {
            // 回退：所有条目默认为 remote
        }

        return map;
    }
}
