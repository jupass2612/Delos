using System.IO;
using System.Windows.Media.Imaging;
using Windows.Media.Control;
using MediaSession = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using MediaManager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;

namespace Delos.Services;

// lee lo que suena en Windows (Spotify, navegadores, etc.)
// todo por eventos, nada de polling
public sealed class MediaService
{
    MediaManager? _manager;
    MediaSession? _session;
    int _refreshVersion;

    public string? Title { get; private set; }
    public string? Artist { get; private set; }
    public bool IsPlaying { get; private set; }
    public BitmapImage? Art { get; private set; }
    public bool HasSession => _session is not null;

    // la app que reproduce (Spotify.exe, Chrome, SpotifyAB.SpotifyMusic_...!Spotify)
    public string? SourceApp
    {
        get
        {
            try { return _session?.SourceAppUserModelId; }
            catch { return null; }
        }
    }

    // trae al frente el reproductor; si no tiene ventana lo abre
    public void OpenPlayer()
    {
        var id = SourceApp;
        if (string.IsNullOrWhiteSpace(id)) return;
        try
        {
            // apps normales: se busca su ventana por el nombre del proceso
            var name = System.IO.Path.GetFileNameWithoutExtension(id);
            foreach (var p in System.Diagnostics.Process.GetProcessesByName(name))
            {
                var h = p.MainWindowHandle;
                p.Dispose();
                if (h == IntPtr.Zero) continue;
                if (IsIconic(h)) ShowWindow(h, 9); // SW_RESTORE
                SetForegroundWindow(h);
                return;
            }

            // Spotify minimizado a la bandeja no tiene ventana; su enlace lo abre
            if (name.Equals("Spotify", StringComparison.OrdinalIgnoreCase))
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("spotify:") { UseShellExecute = true });
                return;
            }

            // apps de la tienda
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{id}") { UseShellExecute = true });
        }
        catch { }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);

    // ojo: puede dispararse fuera del hilo de UI
    public event Action? Changed;

    public async Task InitAsync()
    {
        _manager = await MediaManager.RequestAsync();
        _manager.CurrentSessionChanged += (m, _) => Attach(m.GetCurrentSession());
        Attach(_manager.GetCurrentSession());
    }

    void Attach(MediaSession? session)
    {
        if (_session is not null)
        {
            _session.MediaPropertiesChanged -= OnSessionChanged;
            _session.PlaybackInfoChanged -= OnSessionChanged;
        }

        _session = session;

        if (_session is not null)
        {
            _session.MediaPropertiesChanged += OnSessionChanged;
            _session.PlaybackInfoChanged += OnSessionChanged;
        }

        _ = RefreshAsync();
    }

    void OnSessionChanged(MediaSession s, object _) => _ = RefreshAsync();

    async Task RefreshAsync()
    {
        // si llegan varios eventos juntos solo cuenta el ultimo
        var version = Interlocked.Increment(ref _refreshVersion);
        var s = _session;

        if (s is null)
        {
            Title = Artist = null;
            IsPlaying = false;
            Art = null;
            Changed?.Invoke();
            return;
        }

        try
        {
            var props = await s.TryGetMediaPropertiesAsync();
            var playback = s.GetPlaybackInfo();
            var art = props?.Thumbnail is null ? null : await LoadArtAsync(props.Thumbnail);

            if (version != _refreshVersion) return;

            Title = string.IsNullOrWhiteSpace(props?.Title) ? null : props.Title;
            Artist = string.IsNullOrWhiteSpace(props?.Artist) ? null : props.Artist;
            IsPlaying = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            Art = art;
            Changed?.Invoke();
        }
        catch
        {
            // a veces la sesion muere a medio camino, se ignora
        }
    }

    static async Task<BitmapImage?> LoadArtAsync(Windows.Storage.Streams.IRandomAccessStreamReference thumb)
    {
        try
        {
            using var ras = await thumb.OpenReadAsync();
            using var src = ras.AsStreamForRead();
            var ms = new MemoryStream();
            await src.CopyToAsync(ms);
            ms.Position = 0;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 128;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze(); // para poder usarla desde el hilo de UI
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public async Task PlayPauseAsync() { if (_session is { } s) await s.TryTogglePlayPauseAsync(); }
    public async Task NextAsync() { if (_session is { } s) await s.TrySkipNextAsync(); }
    public async Task PreviousAsync() { if (_session is { } s) await s.TrySkipPreviousAsync(); }
}
