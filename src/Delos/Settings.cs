namespace Delos;

// valores fijos por ahora, luego se pasan a un json de config
internal static class Settings
{
    public const int ApiPort = 4510;

    // tiempo que el cursor debe quedarse encima para abrir la isla
    public const int DwellMs = 650;
    // margen para que no se cierre al mover el mouse en diagonal
    public const int CollapseDelayMs = 450;

    public const int MorphMs = 220;
    public const int FadeMs = 160;

    // si en Windows quitaste las animaciones (Accesibilidad → Efectos visuales) todo es instantaneo
    public static TimeSpan Anim(double ms) =>
        System.Windows.SystemParameters.ClientAreaAnimation ? TimeSpan.FromMilliseconds(ms) : TimeSpan.Zero;

    // opacidad mientras la isla se "esquiva"
    public const double DodgeOpacity = 0.3;

    public const int MaxActivities = 6;
    public const int VisibleActivities = 3;

    // si una actividad llega a 100% y no trae ttl, se quita sola
    public const int DoneTtlSeconds = 5;

    // cada cuanto se buscan actualizaciones
    public const int UpdateCheckHours = 6;
}
