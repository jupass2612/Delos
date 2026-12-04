namespace Delos;

// valores fijos por ahora, luego se pasan a un json de config
internal static class Settings
{
    public const int ApiPort = 4510;

    // tiempo que el cursor debe quedarse encima para abrir la isla
    public const int DwellMs = 650;
    public const int CollapseDelayMs = 300;

    public const int MorphMs = 220;
    public const int FadeMs = 160;

    // opacidad mientras la isla se "esquiva"
    public const double DodgeOpacity = 0.3;

    public const int MaxActivities = 6;
    public const int VisibleActivities = 3;

    // si una actividad llega a 100% y no trae ttl, se quita sola
    public const int DoneTtlSeconds = 5;

    // cada cuanto se buscan actualizaciones
    public const int UpdateCheckHours = 6;
}
