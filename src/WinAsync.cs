using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Windows.Foundation;

namespace Lilt {
    // Adapt the OS WinMD interfaces directly on systems without a Windows SDK.
    internal static class WinAsync {
        public static TaskAwaiter<T> GetAwaiter<T>(this IAsyncOperation<T> operation) {
            var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            operation.Completed = delegate(IAsyncOperation<T> sender, AsyncStatus status) {
                try {
                    if (status == AsyncStatus.Canceled) completion.TrySetCanceled();
                    else completion.TrySetResult(sender.GetResults());
                } catch (Exception e) { completion.TrySetException(e); }
                finally { sender.Close(); }
            };
            return completion.Task.GetAwaiter();
        }
    }
}
