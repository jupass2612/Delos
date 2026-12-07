using System.Collections.ObjectModel;
using System.ComponentModel;
using Delos.Models;

namespace Delos.Services;

// avisos que ya se fueron, por si no estabas viendo; solo en memoria
public static class HistoryService
{
    const int Max = 40;

    // lo que no vale la pena guardar: volumen, brillo, el color, el micro con el atajo
    static readonly string[] Skip = { "delos.color", "delos.micro", "delos.audio", "delos.contrasena" };

    public static ObservableCollection<HistoryItem> Items { get; } = new();
    public static event Action? Changed;

    public static int Unseen => Items.Count(i => !i.Seen);

    public static void Attach(ActivityStore store) => store.Removed += Record;

    static void Record(LiveActivity a, bool attended)
    {
        if (a.Kind == ActivityKinds.Osd || Skip.Contains(a.Source) || string.IsNullOrWhiteSpace(a.Title)) return;
        Items.Insert(0, new HistoryItem
        {
            Title = a.Title,
            Subtitle = a.Subtitle ?? "",
            Glyph = a.GlyphText,
            Open = a.Open,
            IsDanger = a.IsDanger,
            Time = DateTime.Now,
            // si le diste a un boton ya lo viste
            Seen = attended,
        });
        while (Items.Count > Max) Items.RemoveAt(Items.Count - 1);
        Changed?.Invoke();
    }

    public static void MarkSeen()
    {
        foreach (var i in Items) i.Seen = true;
        Changed?.Invoke();
    }

    public static void Clear()
    {
        Items.Clear();
        Changed?.Invoke();
    }
}

public sealed class HistoryItem : INotifyPropertyChanged
{
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public required string Glyph { get; init; }
    public string? Open { get; init; }
    public bool IsDanger { get; init; }
    public DateTime Time { get; init; }
    public bool HasOpen => !string.IsNullOrWhiteSpace(Open);

    bool _seen;
    public bool Seen
    {
        get => _seen;
        set { _seen = value; PropertyChanged?.Invoke(this, new(nameof(Seen))); }
    }

    // "16:40" hoy, "ayer 16:40" o la fecha
    public string When => Time.Date == DateTime.Today ? Time.ToString("HH:mm")
        : Time.Date == DateTime.Today.AddDays(-1) ? Loc.T("ayer") + " " + Time.ToString("HH:mm")
        : Time.ToString("dd/MM HH:mm");

    public string Detail => string.IsNullOrEmpty(Subtitle) ? When : $"{Subtitle} · {When}";

    public event PropertyChangedEventHandler? PropertyChanged;
}
