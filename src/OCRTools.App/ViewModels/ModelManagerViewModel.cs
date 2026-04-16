using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using OCRTools.Ai;
using OCRTools_App.Services;

namespace OCRTools_App.ViewModels;

public sealed partial class ModelManagerViewModel : ObservableObject
{
    private readonly Func<string, Task<bool>> _confirmDeleteAsync;
    private DispatcherQueue? _dispatcherQueue;

    public ObservableCollection<ModelGroupViewModel> Groups { get; } = [];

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
        var (bundledGroup, remoteGroup) = await Task.Run(BuildGroups).ConfigureAwait(false);

        void UpdateUi()
        {
            Groups.Clear();
            if (bundledGroup.Items.Count > 0)
                Groups.Add(bundledGroup);
            if (remoteGroup.Items.Count > 0)
                Groups.Add(remoteGroup);
        }

        if (_dispatcherQueue is { } dq)
            dq.TryEnqueue(UpdateUi);
        else
            UpdateUi();
    }

    public void Refresh()
    {
        var (bundledGroup, remoteGroup) = BuildGroups();
        Groups.Clear();
        if (bundledGroup.Items.Count > 0)
            Groups.Add(bundledGroup);
        if (remoteGroup.Items.Count > 0)
            Groups.Add(remoteGroup);
    }

    private (ModelGroupViewModel bundled, ModelGroupViewModel remote) BuildGroups()
    {
        var bundledGroup = new ModelGroupViewModel("内置模型", "bundled");
        var remoteGroup = new ModelGroupViewModel("可下载模型", "remote");

        var modelManager = AiServices.Models;
        if (modelManager is null)
            return (bundledGroup, remoteGroup);

        var rows = modelManager.ListModelStorageRows();
        var typeMap = BuildTypeMap(modelManager);

        foreach (var row in rows)
        {
            var modelType = typeMap.TryGetValue(row.Id, out var t) ? t : "remote";
            var readiness = modelManager.GetReadinessAsync(row.Id, CancellationToken.None)
                .GetAwaiter().GetResult();

            var capturedId = row.Id;
            Func<Task<bool>> confirmDelete = () => _confirmDeleteAsync(capturedId);

            var vm = new ModelItemViewModel(row, readiness.Kind, modelType, modelManager, confirmDelete);

            if (modelType == "bundled")
                bundledGroup.Items.Add(vm);
            else
                remoteGroup.Items.Add(vm);
        }

        return (bundledGroup, remoteGroup);
    }

    private static Dictionary<string, string> BuildTypeMap(ModelManager modelManager)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var catalog = AiServices.Catalog;
            if (catalog is not null)
            {
                foreach (var entry in catalog.GetEntries())
                    map[entry.Id] = entry.ModelType;
            }
            else
            {
                foreach (var entry in modelManager.Catalog.All)
                    map[entry.Id] = entry.Source.Kind;
            }
        }
        catch
        {
            // 回退：所有条目默认为 remote
        }

        return map;
    }
}
