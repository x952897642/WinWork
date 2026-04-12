using System;
using System.IO;
using Windows.ApplicationModel;

namespace OCRTools_App.Services;

/// <summary>解析内置资源（如打包的 ONNX）所在根目录：MSIX 为安装目录，调试为非打包下的输出目录。</summary>
public static class InstallRootResolver
{
    public static string GetInstallRoot()
    {
        try
        {
            return Package.Current.InstalledLocation.Path.TrimEnd(Path.DirectorySeparatorChar);
        }
        catch (InvalidOperationException)
        {
            return AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        }
    }
}
