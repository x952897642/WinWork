using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace OCRTools_App.Services;

internal static class WinRtAsyncExtensions
{
    public static Task<ContentDialogResult> ShowAsyncTask(this ContentDialog dialog)
    {
        var tcs = new TaskCompletionSource<ContentDialogResult>();
        var op = dialog.ShowAsync();
        op.Completed = (info, status) =>
        {
            switch (status)
            {
                case AsyncStatus.Completed:
                    tcs.TrySetResult(info.GetResults());
                    break;
                case AsyncStatus.Error:
                    tcs.TrySetException(info.ErrorCode);
                    break;
                default:
                    tcs.TrySetCanceled();
                    break;
            }
        };

        return tcs.Task;
    }
}
