using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Delos.Models;

namespace Delos.Services;

// Ctrl+Alt+P: genera una contraseña, la copia sin dejar rastro y la borra del portapapeles al minuto
public sealed class PasswordTool
{
    const string Id = "delos-contrasena";
    const int ClearSeconds = 60;

    readonly ActivityStore _store;
    readonly DispatcherTimer _clearTimer = new() { Interval = TimeSpan.FromSeconds(ClearSeconds) };
    // huellas (no las contraseñas) de las de esta sesion, para que nunca salga una repetida
    readonly HashSet<string> _seen = new();
    string? _last;

    public PasswordTool(ActivityStore store)
    {
        _store = store;
        _clearTimer.Tick += (_, _) => ClearClipboard();
    }

    static PasswordGenerator.Options CurrentOptions() => new(
        SettingsService.Current.PasswordLength,
        SettingsService.Current.PasswordSymbols,
        SettingsService.Current.PasswordAvoidAmbiguous);

    public void Generate(bool show = false)
    {
        var options = CurrentOptions();
        string password;
        do password = PasswordGenerator.Generate(options);
        while (!_seen.Add(Fingerprint(password)));

        _last = password;
        CopyPrivately(password);
        _clearTimer.Stop();
        _clearTimer.Start();
        Show(options, show);
    }

    void Show(PasswordGenerator.Options options, bool reveal)
    {
        var bits = PasswordGenerator.Bits(options);
        _store.UpsertLocal(new ActivityRequest
        {
            Id = Id,
            Title = reveal && _last != null ? _last : "Contraseña copiada",
            Subtitle = $"{options.Length} caracteres · {PasswordGenerator.Strength(bits)} ({bits} bits) · se borra en {ClearSeconds} s",
            Glyph = "E72E",
            Source = "delos.contrasena",
            Kind = ActivityKinds.Info,
            Actions = new()
            {
                new() { Id = "new", Label = "Otra" },
                new() { Id = reveal ? "hide" : "show", Label = reveal ? "Ocultar" : "Ver" },
            },
            Ttl = 15,
        }, action =>
        {
            if (action == "new") Generate();
            else Show(options, action == "show");
        });
    }

    // con las marcas que respetan Windows (Win+V), la nube y los gestores: no se guarda en ningun historial
    static void CopyPrivately(string text)
    {
        var data = new DataObject();
        data.SetText(text, TextDataFormat.UnicodeText);
        data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[] { 1, 0, 0, 0 }));
        data.SetData("CanIncludeInClipboardHistory", new MemoryStream(new byte[] { 0, 0, 0, 0 }));
        data.SetData("CanUploadToCloudClipboard", new MemoryStream(new byte[] { 0, 0, 0, 0 }));
        for (var i = 0; i < 3; i++)
        {
            try
            {
                Clipboard.SetDataObject(data, true);
                return;
            }
            catch { Thread.Sleep(60); }
        }
    }

    // solo si sigue siendo la misma (si ya copiaste otra cosa no se toca)
    void ClearClipboard()
    {
        _clearTimer.Stop();
        try
        {
            if (_last != null && Clipboard.ContainsText() && Clipboard.GetText() == _last) Clipboard.Clear();
        }
        catch { }
        _last = null;
    }

    static string Fingerprint(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
}
