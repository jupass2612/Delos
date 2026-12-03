using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Delos.Models;

// lo que manda una app por la API
public sealed class ActivityRequest
{
    public string? Id { get; set; }
    public string? Title { get; set; }
    public string? Subtitle { get; set; }
    public double? Progress { get; set; }
    public string? Glyph { get; set; }
    public string? Source { get; set; }
    public int? Ttl { get; set; }
}

public sealed record ActivityDto(string Id, string Title, string? Subtitle, double? Progress, string? Glyph, string? Source, DateTime UpdatedAt)
{
    public static ActivityDto From(LiveActivity a) => new(a.Id, a.Title, a.Subtitle, a.Progress, a.Glyph, a.Source, a.UpdatedAt);
}

public sealed class LiveActivity : INotifyPropertyChanged
{
    string _title = "";
    string? _subtitle;
    double? _progress;
    string? _glyph;

    public required string Id { get; init; }
    public string? Source { get; set; }
    public DateTime UpdatedAt { get; set; }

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

    public bool HasSubtitle => !string.IsNullOrWhiteSpace(Subtitle);
    public bool HasProgress => Progress.HasValue;
    public double ProgressValue => Progress ?? 0;
    public string PercentText => Progress.HasValue ? $"{Progress.Value * 100:0}%" : "";
    public string GlyphText => Glyphs.FromCode(Glyph) ?? Glyphs.Activity;

    public event PropertyChangedEventHandler? PropertyChanged;
    void On([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
