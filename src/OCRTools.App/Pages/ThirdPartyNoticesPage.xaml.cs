using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;

namespace OCRTools_App.Pages;

public sealed partial class ThirdPartyNoticesPage : Page
{
    public ThirdPartyNoticesPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            LoadErrorInfoBar.IsOpen = false;

            var uri = new Uri("ms-appx:///Assets/ThirdPartyNotices.json");
            var file = await StorageFile.GetFileFromApplicationUriAsync(uri);
            var json = await FileIO.ReadTextAsync(file);
            var doc = JsonSerializer.Deserialize<ThirdPartyDocument>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });

            var list = new List<ThirdPartyItemVm>();
            if (doc?.Items is not null)
            {
                foreach (var i in doc.Items)
                {
                    if (string.IsNullOrWhiteSpace(i.Name))
                    {
                        continue;
                    }

                    list.Add(new ThirdPartyItemVm(i));
                }
            }

            ItemsList.ItemsSource = list;
        }
        catch (Exception ex)
        {
            ItemsList.ItemsSource = Array.Empty<ThirdPartyItemVm>();
            LoadErrorInfoBar.Message = ex.Message;
            LoadErrorInfoBar.IsOpen = true;
        }
    }

    private sealed class ThirdPartyDocument
    {
        public List<ThirdPartyItem>? Items { get; set; }
    }

    public sealed class ThirdPartyItem
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public string? Type { get; set; }
        public string? Summary { get; set; }
        public string? SourceUrl { get; set; }
        public string? HomepageUrl { get; set; }
        public string? LicenseName { get; set; }
        public string? LicenseUrl { get; set; }
        public string? Notice { get; set; }
    }
}

public sealed class ThirdPartyItemVm
{
    public string Name { get; }
    public string Summary { get; }
    public string SourceUrl { get; }
    public string LicenseName { get; }
    public string LicenseUrl { get; }
    public string? Notice { get; }

    public Uri SourceUri { get; }
    public Uri LicenseUri { get; }

    public Visibility SourceVisibility { get; }
    public Visibility LicenseVisibility { get; }

    public Visibility NoticeVisibility => string.IsNullOrWhiteSpace(Notice) ? Visibility.Collapsed : Visibility.Visible;

    public ThirdPartyItemVm(ThirdPartyNoticesPage.ThirdPartyItem i)
    {
        Name = i.Name ?? "";
        Summary = i.Summary ?? "";
        SourceUrl = i.SourceUrl ?? "";
        LicenseName = i.LicenseName ?? "";
        LicenseUrl = i.LicenseUrl ?? "";
        Notice = i.Notice;

        if (Uri.TryCreate(SourceUrl, UriKind.Absolute, out var su))
        {
            SourceUri = su;
            SourceVisibility = Visibility.Visible;
        }
        else
        {
            SourceUri = new Uri("about:blank");
            SourceVisibility = Visibility.Collapsed;
        }

        if (Uri.TryCreate(LicenseUrl, UriKind.Absolute, out var lu))
        {
            LicenseUri = lu;
            LicenseVisibility = Visibility.Visible;
        }
        else
        {
            LicenseUri = new Uri("about:blank");
            LicenseVisibility = Visibility.Collapsed;
        }
    }
}

