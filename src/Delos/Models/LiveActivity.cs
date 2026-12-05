using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Delos.Models;

// tipo de actividad; define la prioridad en la isla
public static class ActivityKinds
{
    // juntas y lo que sale en rojo; el micro silenciado no (lo pediste tu con el atajo)
    public static bool IsUrgent(LiveActivity a) =>
        a.Kind is Meeting or Overdue && a.Source != "delos.micro";

    public const string Osd = "osd";
    public const string Meeting = "meeting";
    public const string Overdue = "overdue";
    public const string Privacy = "privacy";
    public const string Progress = "progress";
    public const string Info = "info";

    // mayor numero = mas importante
    public static int Priority(string? kind) => kind switch
    {
        // volumen y brillo: se ven al instante y duran 2 s
        Osd => 60,
        Meeting => 50,
        Overdue => 40,
        Privacy => 30,
        Progress => 20,
        _ => 10,
    };

    // las de este tipo se pintan con el color de peligro
    public static bool IsDanger(string? kind) => kind is Overdue or Privacy;
}

// boton de una actividad
public sealed class ActivityAction
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
}

// lo que manda una app por la API
public sealed class ActivityRequest
{
    public string? Id { get; set; }
    public string? Title { get; set; }
    public string? Subtitle { get; set; }
    public double? Progress { get; set; }
    public string? Glyph { get; set; }
    public string? Source { get; set; }
    public string? Kind { get; set; }
    public List<ActivityAction>? Actions { get; set; }
    public int? Ttl { get; set; }

    // que abre un clic en la actividad: URL, archivo, carpeta o ms-settings:
    public string? Open { get; set; }

    // miniatura; solo desde los conectores internos, nunca por la API
    [System.Text.Json.Serialization.JsonIgnore]
    public System.Windows.Media.ImageSource? Art { get; set; }
}

public sealed record ActivityDto(
    string Id, string Title, string? Subtitle, double? Progress, string? Glyph,
    string? Source, string Kind, IReadOnlyList<ActivityAction> Actions, DateTime UpdatedAt)
{
    public static ActivityDto From(LiveActivity a) =>
        new(a.Id, a.Title, a.Subtitle, a.Progress, a.Glyph, a.Source, a.Kind, a.Actions.ToList(), a.UpdatedAt);
}

// boton ya listo para la vista
public sealed class ActionView
{
    public required string ActivityId { get; init; }
    public required ActivityAction Action { get; init; }
    public bool IsPrimary { get; init; }
    public string Label => Action.Label;
}

public sealed class LiveActivity : INotifyPropertyChanged
{
    string _title = "";
    string? _subtitle;
    double? _progress;
    string? _glyph;
    string _kind = ActivityKinds.Info;
    IReadOnlyList<ActivityAction> _actions = Array.Empty<ActivityAction>();

    public required string Id { get; init; }
    public string? Source { get; set; }
    public DateTime UpdatedAt { get; set; }

    // clic en la actividad
    string? _open;
    public string? Open
    {
        get => _open;
        set { _open = value; On(); On(nameof(HasOpen)); }
    }
    public bool HasOpen => !string.IsNullOrWhiteSpace(_open);

    // miniatura (capturas); solo la ponen los conectores internos
    System.Windows.Media.ImageSource? _art;
    public System.Windows.Media.ImageSource? Art
    {
        get => _art;
        set { _art = value; On(); On(nameof(HasArt)); }
    }
    public bool HasArt => _art is not null;

    // sube con cada actualizacion (para saber si un boton la volvio a mandar)
    public int Revision { get; set; }

    // los conectores internos atienden sus botones aqui; si es null va por /events
    public Action<string>? LocalHandler { get; set; }

    public string Title
    {
        get => _title;
        set { _title = value; On(); }
    }

    public string? Subtitle
    {
        get => _subtitle;
        set { _subtitle = value; On(); On(nameof(HasSubtitle)); }
    }

    public double? Progress
    {
        get => _progress;
        set
        {
            _progress = value is null ? null : Math.Clamp(value.Value, 0, 1);
            On(); On(nameof(HasProgress)); On(nameof(ProgressValue)); On(nameof(PercentText));
        }
    }

    public string? Glyph
    {
        get => _glyph;
        set { _glyph = value; On(); On(nameof(GlyphText)); }
    }

    public string Kind
    {
        get => _kind;
        set { _kind = string.IsNullOrWhiteSpace(value) ? ActivityKinds.Info : value.Trim().ToLowerInvariant(); On(); On(nameof(IsDanger)); On(nameof(Priority)); }
    }

    public IReadOnlyList<ActivityAction> Actions
    {
        get => _actions;
        set { _actions = value; On(); On(nameof(ActionViews)); On(nameof(HasActions)); }
    }

    public int Priority => ActivityKinds.Priority(Kind);
    public bool IsDanger => ActivityKinds.IsDanger(Kind);
    public bool HasSubtitle => !string.IsNullOrWhiteSpace(Subtitle);
    public bool HasProgress => Progress.HasValue;
    public bool HasActions => _actions.Count > 0;
    public double ProgressValue => Progress ?? 0;
    public string PercentText => Progress.HasValue ? $"{Progress.Value * 100:0}%" : "";
    public string GlyphText => Glyphs.FromCode(Glyph) ?? Glyphs.Activity;

    // el primero va relleno, los demas con borde
    public IReadOnlyList<ActionView> ActionViews =>
        _actions.Select((a, i) => new ActionView { ActivityId = Id, Action = a, IsPrimary = i == 0 }).ToList();

    public event PropertyChangedEventHandler? PropertyChanged;
    void On([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
