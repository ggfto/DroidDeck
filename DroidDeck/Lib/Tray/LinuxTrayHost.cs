#if !WINDOWS
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Tmds.DBus;

namespace DroidDeck.Lib.Tray
{
    [DBusInterface("org.kde.StatusNotifierWatcher")]
    internal interface IStatusNotifierWatcher : IDBusObject
    {
        Task RegisterStatusNotifierItemAsync(string service);
    }

    [DBusInterface("org.kde.StatusNotifierItem")]
    internal interface IStatusNotifierItem : IDBusObject
    {
        Task ContextMenuAsync(int x, int y);
        Task ActivateAsync(int x, int y);
        Task SecondaryActivateAsync(int x, int y);
        Task ScrollAsync(int delta, string orientation);
        Task<object> GetAsync(string prop);
        Task<IDictionary<string, object>> GetAllAsync();
        Task SetAsync(string prop, object val);
        Task<IDisposable> WatchPropertiesAsync(Action<PropertyChanges> handler);
    }

    /// <summary>
    /// Bandeja do Linux via StatusNotifierItem (D-Bus, freedesktop/KDE).
    /// Se o ambiente não tiver sessão D-Bus ou StatusNotifierWatcher (ex.: servidor headless),
    /// registra aviso e segue esperando encerramento sem derrubar o servidor web.
    /// </summary>
    public sealed class LinuxTrayHost : ITrayHost
    {
        private static readonly ObjectPath ItemPath = new("/StatusNotifierItem");
        private static readonly ObjectPath WatcherPath = new("/StatusNotifierWatcher");
        private const string WatcherService = "org.kde.StatusNotifierWatcher";

        private readonly ILogger _logger;
        private readonly string _iconDir;
        private readonly string _iconName;
        private readonly ManualResetEventSlim _exit = new(false);

        private string _tooltip;
        private Connection? _connection;
        private StatusNotifierItemObject? _item;

        public event Action? Activated;
        public event Action? MenuOpening;

        public LinuxTrayHost(ILogger logger, string tooltip, string iconPath)
        {
            _logger = logger;
            _tooltip = tooltip;
            _iconDir = Path.GetDirectoryName(Path.GetFullPath(iconPath)) ?? AppContext.BaseDirectory;
            _iconName = Path.GetFileNameWithoutExtension(iconPath);
        }

        public void SetMenu(IReadOnlyList<TrayMenuItem> items) { }

        public void SetTooltip(string text)
        {
            _tooltip = text;
            if (_item != null) _item.Title = text;
        }

        public void ShowNotification(string title, string message, bool isWarning = false)
        {
            _logger.LogInformation("[Tray] {Title}: {Message}", title, message);
        }

        public bool AskYesNo(string title, string message) => false;

        public void Run(CancellationToken cancellationToken)
        {
            using var reg = cancellationToken.Register(() => _exit.Set());

            try
            {
                RegisterAsync().GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Tray Linux: D-Bus/StatusNotifier indisponível; rodando em modo sem bandeja.");
            }

            try { _exit.Wait(cancellationToken); }
            catch (OperationCanceledException) { }
            finally { Cleanup(); }
        }

        private async Task RegisterAsync()
        {
            var serviceName = $"org.kde.StatusNotifierItem-{Environment.ProcessId}-1";
            _connection = new Connection(Address.Session);
            await _connection.ConnectAsync().ConfigureAwait(false);

            _item = new StatusNotifierItemObject(
                id: "droiddeck",
                title: _tooltip,
                iconName: _iconName,
                iconThemePath: _iconDir,
                onActivate: () => Activated?.Invoke(),
                onContext: () => MenuOpening?.Invoke());

            await _connection.RegisterObjectAsync(_item).ConfigureAwait(false);
            await _connection.RegisterServiceAsync(serviceName).ConfigureAwait(false);

            var watcher = _connection.CreateProxy<IStatusNotifierWatcher>(WatcherService, WatcherPath);
            await watcher.RegisterStatusNotifierItemAsync(serviceName).ConfigureAwait(false);
            _logger.LogInformation("Tray Linux registrado no StatusNotifierWatcher ({Service})", serviceName);
        }

        private void Cleanup()
        {
            try { _connection?.Dispose(); } catch { }
            _connection = null;
            _item = null;
        }

        public void RequestExit() => _exit.Set();

        public void Dispose()
        {
            RequestExit();
            Cleanup();
            _exit.Dispose();
        }

        private sealed class StatusNotifierItemObject : IStatusNotifierItem
        {
            private readonly string _id;
            private readonly string _iconName;
            private readonly string _iconThemePath;
            private readonly Action _onActivate;
            private readonly Action _onContext;
            public string Title { get; set; }

            public ObjectPath ObjectPath => ItemPath;

            public StatusNotifierItemObject(
                string id, string title, string iconName, string iconThemePath,
                Action onActivate, Action onContext)
            {
                _id = id;
                Title = title;
                _iconName = iconName;
                _iconThemePath = iconThemePath;
                _onActivate = onActivate;
                _onContext = onContext;
            }

            public Task ActivateAsync(int x, int y) { _onActivate(); return Task.CompletedTask; }
            public Task SecondaryActivateAsync(int x, int y) { _onActivate(); return Task.CompletedTask; }
            public Task ContextMenuAsync(int x, int y) { _onContext(); return Task.CompletedTask; }
            public Task ScrollAsync(int delta, string orientation) => Task.CompletedTask;

            public Task<IDictionary<string, object>> GetAllAsync() =>
                Task.FromResult<IDictionary<string, object>>(new Dictionary<string, object>
                {
                    ["Category"] = "ApplicationStatus",
                    ["Id"] = _id,
                    ["Title"] = Title,
                    ["Status"] = "Active",
                    ["WindowId"] = 0u,
                    ["IconName"] = _iconName,
                    ["IconThemePath"] = _iconThemePath,
                    ["ItemIsMenu"] = false,
                    ["Menu"] = new ObjectPath("/NO_DBUSMENU"),
                });

            public async Task<object> GetAsync(string prop)
            {
                var all = await GetAllAsync().ConfigureAwait(false);
                return all.TryGetValue(prop, out var val) ? val : string.Empty;
            }

            public Task SetAsync(string prop, object val) => Task.CompletedTask;

            public Task<IDisposable> WatchPropertiesAsync(Action<PropertyChanges> handler) =>
                Task.FromResult<IDisposable>(new DummyDisposable());

            private sealed class DummyDisposable : IDisposable { public void Dispose() { } }
        }
    }
}
#endif
