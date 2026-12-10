using System.IO.Pipes;
using System.Text;

namespace Com.MdNotebook.App.Services;

public sealed class SingleInstanceService : IDisposable
{
    private const string MutexName = "Global\\Com.MdNotebook.App.SingleInstanceMutex";
    private const string PipeName = "Com.MdNotebook.App.ActivatePipe";

    private Mutex? _mutex;
    private CancellationTokenSource? _cts;

    public event EventHandler? ActivateRequested;

    public bool TryAcquirePrimaryInstance()
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (!createdNew)
        {
            NotifyPrimaryInstance();
            return false;
        }

        _cts = new CancellationTokenSource();
        _ = Task.Run(() => ListenLoopAsync(_cts.Token));
        return true;
    }

    private static void NotifyPrimaryInstance()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(timeout: 800);
            var bytes = Encoding.UTF8.GetBytes("ACTIVATE");
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
        }
        catch
        {
            // Best-effort activation signal
        }
    }

    private async Task ListenLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    PipeName,
                    PipeDirection.In,
                    maxNumberOfServerInstances: 1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);

                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                var buffer = new byte[32];
                _ = await server.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                ActivateRequested?.Invoke(this, EventArgs.Empty);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        if (_mutex is not null)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch
            {
                // Ignore if not owned
            }

            _mutex.Dispose();
            _mutex = null;
        }
    }
}
