using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Delos.Services;

// idioma de Delos: los textos se escriben en español y aqui se pasan a ingles
// las ventanas y menus se traducen solos al abrirse; lo que cambia despues pasa por T()
public static class Loc
{
    public static bool En { get; private set; }

    // se decide al arrancar; cambiarlo pide reiniciar
    public static void Init()
    {
        var lang = SettingsService.Current.Language;
        En = lang == "en" || (string.IsNullOrEmpty(lang) && CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "es");
        if (!En) return;

        // ventanas y menus: se traducen al cargarse/abrirse
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => Apply((DependencyObject)s)));
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((s, _) => Apply((DependencyObject)s)));
        EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler((s, _) => Apply((DependencyObject)s)));
    }

    public static string T(string text) => En ? LocText.Translate(text) : text;

    public static string? Tn(string? text) => text is null ? null : T(text);

    // recorre la ventana o el menu y cambia lo que tenga traduccion
    public static void Apply(DependencyObject root)
    {
        if (!En) return;
        Walk(root, 0);
    }

    static void Walk(DependencyObject d, int depth)
    {
        if (depth > 60) return;
        switch (d)
        {
            // lo que viene de un binding (nombre de la cancion, titulo de una actividad) no se toca
            case TextBlock tb when System.Windows.Data.BindingOperations.IsDataBound(tb, TextBlock.TextProperty):
            case ContentControl cb when System.Windows.Data.BindingOperations.IsDataBound(cb, ContentControl.ContentProperty):
                break;
            case TextBlock tb when tb.Text.Length > 0:
                var t = T(tb.Text);
                if (!ReferenceEquals(t, tb.Text) && t != tb.Text) tb.Text = t;
                break;
            case HeaderedItemsControl h when h.Header is string hs:
                h.Header = T(hs);
                break;
            case ContentControl c when c.Content is string cs:
                c.Content = T(cs);
                break;
        }
        if (d is Window w) w.Title = T(w.Title);
        if (d is FrameworkElement fe)
        {
            if (fe.ToolTip is string tip) fe.ToolTip = T(tip);
            var auto = AutomationProperties.GetName(fe);
            if (!string.IsNullOrEmpty(auto)) AutomationProperties.SetName(fe, T(auto));
        }

        foreach (var child in LogicalTreeHelper.GetChildren(d))
            if (child is DependencyObject dc) Walk(dc, depth + 1);
        // lo que esta dentro de plantillas no sale en el arbol logico
        if (d is System.Windows.Media.Visual)
        {
            var n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(d);
            for (var i = 0; i < n; i++)
            {
                var vc = System.Windows.Media.VisualTreeHelper.GetChild(d, i);
                if (LogicalTreeHelper.GetParent(vc) == null) Walk(vc, depth + 1);
            }
        }
    }
}
