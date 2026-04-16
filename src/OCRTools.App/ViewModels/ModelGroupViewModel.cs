using System.Collections.ObjectModel;

namespace OCRTools_App.ViewModels;

public sealed class ModelGroupViewModel
{
    public string GroupTitle { get; }
    public string ModelType { get; }
    public ObservableCollection<ModelItemViewModel> Items { get; }

    public ModelGroupViewModel(string groupTitle, string modelType)
    {
        GroupTitle = groupTitle;
        ModelType = modelType;
        Items = [];
    }
}
