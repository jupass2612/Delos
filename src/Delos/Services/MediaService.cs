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

    // linea de tiempo de la cancion (no todas las apps la mandan)
    TimeSpan _position;
    DateTimeOffset _positionAt;
    public TimeSpan Duration { get; private set; }
    public bool CanSeek { get; private set; }

    // Windows manda la posicion de vez en cuando; entre avisos se calcula con el reloj
    public TimeSpan Position
    {
        get
        {
            var p = _position;
            if (IsPlaying && _positionAt != default) p += DateTimeOffset.Now - _positionAt;
            return p < TimeSpan.Zero ? TimeSpan.Zero : Duration > TimeSpan.Zero && p > Duration ? Duration : p;
        }
    }

    public bool HasTimeline => Duration > TimeSpan.FromSeconds(1);

    public async Task SeekAsync(TimeSpan to)
    {
        if (_session is not { } s || !CanSeek) return;
        try
        {
            if (await s.TryChangePlaybackPositionAsync(to.Ticks))
            {
                // se mueve de una vez para que la barra no regrese mientras llega el aviso
                _position = to;
                _positionAt = DateTimeOffset.Now;
            }
        }
        catch { }
    }

    void ReadTimeline(MediaSession s)
    {
        try
        {
            var t = s.GetTimelineProperties();
            Duration = t.EndTime - t.StartTime;
            _position = t.Position - t.StartTime;
            _positionAt = t.LastUpdatedTime;
            // apps que no mandan hora del aviso: se toma ahora
            if (_positionAt.Year < 2000) _positionAt = DateTimeOffset.Now;
            CanSeek = s.GetPlaybackInfo()?.Controls?.IsPlaybackPositionEnabled == true;
        }
        catch
        {
            Duration = TimeSpan.Zero;
            CanSeek = false;
        }
    }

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
            _session.TimelinePropertiesChanged -= OnTimelineChanged;
        }

        _session = session;

        if (_session is not null)
        {
            _session.MediaPropertiesChanged += OnSessionChanged;
            _session.PlaybackInfoChanged += OnSessionChanged;
            _session.TimelinePropertiesChanged += OnTimelineChanged;
        }

        _ = RefreshAsync();
    }

    void OnSessionChanged(MediaSession s, object _) => _ = RefreshAsync();

    void OnTimelineChanged(MediaSession s, object _)
    {
        ReadTimeline(s);
        TimelineChanged?.Invoke();
    }

    // ojo: fuera del hilo de UI
    public event Action? TimelineChanged;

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
            Duration = TimeSpan.Zero;
            CanSeek = false;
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
            ReadTimeline(s);
            Changed?.Invoke();
        }
        catch
        {
            // a veces la sesion muere a medio camino, se ignora
        }
    }

    // pixeles de la portada mas grande en pantalla; la isla lo ajusta con el DPI y el tamaño
    public static int ArtPixels { get; set; } = 96;

    static async Task<BitmapImage?> LoadArtAsync(Windows.Storage.Streams.IRandomAccessStreamReference thumb)
    {
        try
        {
            using var ras = await thumb.OpenReadAsync();
            using var src = ras.AsStreamForRead();
            var ms = new MemoryStream();
            await src.CopyToAsync(ms);
            ms.Position = 0;

            // se decodifica por el lado corto, que es el que llena el cuadro
            var frame = BitmapDecoder.Create(ms, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            var wide = frame.PixelWidth >= frame.PixelHeight;
            ms.Position = 0;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            if (wide) bmp.DecodePixelHeight = Math.Min(ArtPixels, frame.PixelHeight);
            else bmp.DecodePixelWidth = Math.Min(ArtPixels, frame.PixelWidth);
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
