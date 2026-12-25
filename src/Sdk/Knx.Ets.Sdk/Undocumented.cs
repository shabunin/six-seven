// Types that the documentation names in the signatures of others without describing them. What is known of
// them is how apps use them: see tools/AppCheck.

using Knx.Ets.Sdk.Network;
using Knx.Ets.Sdk.Product;

namespace Knx.Ets.Sdk.Network
{
    public sealed partial class DeviceManagement
    {
        // These newer entry points are used by IP devices. The current bus link cannot send CoAP.
        private Task<T> CoapUnavailable<T>(CancellationToken token, [System.Runtime.CompilerServices.CallerMemberName] string method = "")
        {
            ObjectDisposedException.ThrowIf(_isOver, this);
            return token.IsCancellationRequested ? Task.FromCanceled<T>(token)
                : Task.FromException<T>(new NotSupportedException($"DeviceManagement.{method} requires a CoAP transport."));
        }

        public Task<(byte, byte[])> CoapGetAsync(string path, CancellationToken token) => CoapUnavailable<(byte, byte[])>(token);
        public Task<(byte, string)> CoapGetCollectionAsync(string path, CancellationToken token) => CoapUnavailable<(byte, string)>(token);
        public Task<(byte, byte[])> CoapPutAsync(string path, byte[] data, CancellationToken token) => CoapUnavailable<(byte, byte[])>(token);
        public Task<(byte, byte[])> CoapPostAsync(string path, byte[] data, CancellationToken token) => CoapUnavailable<(byte, byte[])>(token);
    }
}

namespace Knx.Ets.Sdk.PlugIn
{
    /// <summary>Device and logging context for legacy parameter windows.</summary>
    public abstract class UiParameterPluginBase : IDisposable
    {
        protected UiParameterPluginBase(Project.Device device, object context)
        {
            Device = device;
            Logger = new Logger(GetType());
        }

        public Project.Device Device { get; }
        public Logger Logger { get; }
        protected virtual System.Windows.Window CreatePluginWindow() => new();
        protected virtual void Dispose(bool disposing) { }
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }
    }

    /// <summary>The steps of a download, and the memory that they write.</summary>
    public class DownloadProcedure
    {
        public DownloadProcedure(ApplicationProgram applicationProgram) => ApplicationProgram = applicationProgram;
        internal ApplicationProgram ApplicationProgram { get; }
        public ImageSegments ImageSegments { get; } = new();
        public global::Knx.Ets.Sdk.LoadControls.LoadControls LoadControls { get; } = new();
    }

    /// <summary>What a plug-in wants to be read from a device next, when one pass is not enough.</summary>
    public sealed class MultiPassResult
    {
        // What the second and the third argument mean is not known.
        public MultiPassResult(DownloadProcedure procedure, bool flag, ushort number) => (Procedure, Flag, Number) = (procedure, flag, number);
        internal DownloadProcedure Procedure { get; }
        internal bool Flag { get; }
        internal ushort Number { get; }
    }
}
