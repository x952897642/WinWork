using System.Globalization;
using Windows.ApplicationModel.Resources;

namespace OCRTools_App.Services;

/// <summary>
/// 应用内可本地化字符串的统一入口。
/// <list type="bullet">
/// <item><description>XAML：在元素上设置 <c>x:Uid</c>，在 <c>Strings/&lt;语言&gt;/Resources.resw</c> 中维护 <c>Uid.属性名</c>。</description></item>
/// <item><description>代码：使用 <see cref="Get"/> / <see cref="Format"/>，键名建议 <c>Code_模块_语义</c>、首页工具卡片 <c>Tool_&lt;toolId.replace('.','_')&gt;_Name|Desc</c>，与 XAML 键分开避免混淆。</description></item>
/// </list>
/// 新增界面文案时请勿再硬编码用户可见字符串。
/// </summary>
public static class AppResources
{
    private static readonly ResourceLoader Loader = ResourceLoader.GetForViewIndependentUse();

    /// <summary>从默认 PRI 资源表读取字符串；缺失时返回键名便于发现问题。</summary>
    public static string Get(string key)
    {
        var s = Loader.GetString(key);
        return string.IsNullOrEmpty(s) ? key : s;
    }

    /// <summary>使用当前 UI 区域性格式化资源字符串（占位符为 {0}、{1}…）。</summary>
    public static string Format(string key, params object?[] args) =>
        string.Format(CultureInfo.CurrentUICulture, Get(key), args);
}
