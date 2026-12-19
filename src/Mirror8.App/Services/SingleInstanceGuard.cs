namespace Mirror8.App.Services;

/// <summary>
/// Garante instância única via Mutex nomeado e sinaliza a instância existente para abrir o Flyout.
/// </summary>
internal sealed class SingleInstanceGuard : IDisposable
{
    private const string MutexName = @"Local\Mirror8.SingleInstance";
    private const string ActivateEventName = @"Local\Mirror8.ActivateFlyout";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _activateEvent;
    private readonly EventWaitHandle _shutdownEvent;
    private Thread? _listenerThread;
    private bool _ownsMutex;
    private bool _disposed;

    public SingleInstanceGuard()
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        _ownsMutex = createdNew;
        _activateEvent = new EventWaitHandle(initialState: false, EventResetMode.AutoReset, ActivateEventName);
        _shutdownEvent = new ManualResetEvent(initialState: false);
    }

    public bool IsPrimaryInstance => _ownsMutex;

    public event Action? ActivationRequested;

    public void SignalExistingInstance()
    {
        try
        {
            _activateEvent.Set();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public void StartListening()
    {
        if (!_ownsMutex || _listenerThread is not null || _disposed)
        {
            return;
        }

        _listenerThread = new Thread(ListenLoop)
        {
            Name = "Mirror8.SingleInstanceListener",
            IsBackground = true,
        };
        _listenerThread.Start();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _shutdownEvent.Set();
        _listenerThread?.Join(500);
        _listenerThread = null;

        _shutdownEvent.Dispose();
        _activateEvent.Dispose();

        if (_ownsMutex)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
            }

            _ownsMutex = false;
        }

        _mutex.Dispose();
    }

    private void ListenLoop()
    {
        WaitHandle[] handles = [_shutdownEvent, _activateEvent];
        while (!_disposed)
        {
            int index = WaitHandle.WaitAny(handles);
            if (index == 0)
            {
                break;
            }

            if (index == 1)
            {
                ActivationRequested?.Invoke();
            }
        }
    }
}
