using System.Text.RegularExpressions;

namespace Delos.Services;

// diccionario español -> ingles y el motor que entiende textos con datos ("Batería baja · 15 %")
// sin nada de WPF para poder probarlo en las pruebas automaticas
public static class LocText
{
    static readonly Dictionary<string, string> Exact = new();
    static readonly List<(Regex Re, string En)> Patterns = new();
    static bool _loaded;

    static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        foreach (var (es, en) in Pairs)
        {
            if (es.Contains("{0}"))
            {
                // "Batería baja · {0} %" -> ^Batería baja · (.+?) %$
                var pattern = "^" + Regex.Replace(Regex.Escape(es), @"\\\{(\d)\}", "(?<p$1>.+?)") + "$";
                Patterns.Add((new Regex(pattern, RegexOptions.Singleline), en));
            }
            else Exact[es] = en;
        }
    }

    // siempre traduce (Loc decide si el idioma es ingles)
    public static string Translate(string text)
    {
        Load();
        if (string.IsNullOrEmpty(text)) return text;
        if (Exact.TryGetValue(text, out var hit)) return hit;
        foreach (var (re, en) in Patterns)
        {
            var m = re.Match(text);
            if (!m.Success) continue;
            // las partes de adentro tambien pueden ser texto ("CPU al 98 %" / "Memoria al 98 %")
            return Regex.Replace(en, @"\{(\d)\}", g => Translate(m.Groups["p" + g.Groups[1].Value].Value));
        }
        return text;
    }

    // para las pruebas: si el texto tiene traduccion exacta
    public static bool Has(string text)
    {
        Load();
        return Exact.ContainsKey(text);
    }

    // ---------- diccionario ----------

    static readonly (string Es, string En)[] Pairs =
    {
        // menu de la isla y bandeja
        ("Tema", "Theme"), ("Temporizador", "Timer"), ("Ajustes", "Settings"), ("Ocultar", "Hide"),
        ("Actualizar", "Update"), ("Buscar actualizaciones", "Check for updates"), ("Salir de Delos", "Quit Delos"),
        ("Silenciar micrófono", "Mute microphone"), ("Activar micrófono", "Unmute microphone"), ("Tomar un color", "Pick a color"),
        ("5 minutos", "5 minutes"), ("10 minutos", "10 minutes"), ("15 minutos", "15 minutes"), ("25 minutos", "25 minutes"), ("45 minutos", "45 minutes"),
        ("Otro tiempo…", "Custom time…"), ("Detener", "Stop"), ("Actualizar a v{0}", "Update to v{0}"),
        ("Cortar", "Cut"), ("Copiar", "Copy"), ("Pegar", "Paste"), ("Seleccionar todo", "Select all"),
        ("Carbón", "Charcoal"), ("Eléctrico", "Electric"), ("Bosque", "Forest"), ("Vivo", "Vivid"),

        // isla
        ("Inicio", "Home"), ("Bandeja de archivos", "File tray"), ("Portapapeles", "Clipboard"),
        ("Procesador, memoria y temperatura", "Processor, memory and temperature"), ("Salida de audio", "Audio output"),
        ("Anterior", "Previous"), ("Siguiente", "Next"), ("Reproducir", "Play"), ("Pausar", "Pause"),
        ("Reproduciendo", "Playing"), ("Sin título", "Untitled"),
        ("Sin actividades por ahora", "Nothing going on right now"),
        ("Sin actividades por ahora\n{0} abre y cierra la isla", "Nothing going on right now\n{0} opens and closes the island"),
        ("Calcula: 125*1.16 · 3 h 20 min en minutos", "Calculate: 125*1.16 · 3 h 20 min in minutes"),
        ("Copiado ✓", "Copied ✓"),
        ("Suelta aquí tus archivos", "Drop your files here"), ("Suelta para agregarlos", "Drop to add them"),
        ("Se quedan aquí hasta que los arrastres a otro lado", "They stay here until you drag them somewhere else"),
        ("Arrastrar", "Drag"), ("Arrastrar los {0}", "Drag all {0}"), ("Vaciar", "Clear"),
        ("Todavía no copias nada\nLo que copies aparece aquí", "Nothing copied yet\nWhat you copy shows up here"),
        ("El historial está apagado\nPréndelo en Ajustes → Conectores", "History is off\nTurn it on in Settings → Connectors"),
        ("Clic para pegar · el alfiler la deja fija", "Click to paste · the pin keeps it"),
        ("Borrar", "Clear"), ("Fijar", "Pin"), ("Quitar de fijados", "Unpin"), ("Solo copiar", "Copy only"),
        ("CPU {0}% · RAM {1}%{2}", "CPU {0}% · RAM {1}%{2}"),
        ("Volumen", "Volume"), ("Brillo", "Brightness"), ("Silencio", "Muted"), ("Volumen · silenciado", "Volume · muted"),
        ("Silenciar", "Mute"), ("Quitar silencio", "Unmute"),
        ("Sin salidas de audio", "No audio outputs"), ("Sonido en", "Sound on"), ("Sonidos del sistema", "System sounds"), ("Proceso {0}", "Process {0}"),
        ("Hola, soy Delos", "Hi, I'm Delos"), ("Deja el cursor quieto encima para abrirme", "Rest the cursor on me to open"),
        ("Ver Ajustes", "Open Settings"), ("Entendido", "Got it"), ("Otra app ya usa un atajo", "Another app already uses a shortcut"),
        ("Cambiar atajos", "Change shortcuts"),

        // avisos de los conectores
        ("Cargando", "Charging"), ("Sin cargador", "Unplugged"), ("Batería baja", "Low battery"),
        ("{0}% · conecta el cargador", "{0}% · plug in the charger"),
        ("Conectado", "Connected"), ("Se desconectó", "Disconnected"), ("Conectado · {0} %", "Connected · {0} %"), ("Batería baja · {0} %", "Low battery · {0} %"),
        ("Mayúsculas activadas", "Caps Lock on"), ("Mayúsculas desactivadas", "Caps Lock off"),
        ("Micrófono silenciado", "Microphone muted"), ("Micrófono activo", "Microphone on"),
        ("Micrófono en uso", "Microphone in use"), ("Cámara en uso", "Camera in use"),
        ("Sin internet", "No internet"), ("Revisa el Wi-Fi o el cable", "Check your Wi-Fi or cable"),
        ("Wi-Fi conectado", "Wi-Fi connected"), ("Red conectada", "Network connected"), ("VPN conectada", "VPN connected"), ("VPN desconectada", "VPN disconnected"),
        ("Captura copiada", "Screenshot copied"), ("{0}×{1} · lista para pegar", "{0}×{1} · ready to paste"), ("Guardar", "Save"), ("Abrir", "Open"), ("Mostrar", "Show"),
        ("Descargando…", "Downloading…"), ("Descarga nueva", "New download"), ("Descarga lista", "Download complete"), ("{0} MB descargados", "{0} MB downloaded"),
        ("Unirme", "Join"), ("en {0} min", "in {0} min"), ("Ahora", "Now"),
        ("{0} al {1} %", "{0} at {1} %"), ("Memoria", "Memory"), ("Lleva más de 30 s así", "It's been like this for over 30 s"),
        ("{0} es la que más usa", "{0} is using the most"), ("Ver procesos", "See processes"), ("Ignorar", "Ignore"),
        ("Va a llover", "Rain is coming"), ("{0} · {1} %", "{0} · {1} %"), ("en la próxima hora", "within the hour"), ("hacia las {0}", "around {0}"),
        ("Listo", "Done"), ("Tu ubicación", "Your location"),
        ("Escribe tu ciudad en Ajustes → Conectores", "Type your city in Settings → Connectors"), ("No se pudo leer el clima", "Couldn't read the weather"),
        ("Windows necesita reiniciar", "Windows needs to restart"), ("Para terminar de instalar actualizaciones", "To finish installing updates"),
        ("En 4 horas", "In 4 hours"), ("Elegir hora", "Pick a time"),
        ("{0} no responde", "{0} is not responding"), ("{0} volvió", "{0} is back"), ("Desde las {0}", "Since {0}"),
        ("Estuvo caído menos de un minuto", "Was down for less than a minute"), ("Estuvo caído {0} min", "Was down for {0} min"), ("Enterado", "OK"),
        ("En cola", "Queued"), ("Paso {0} de {1} · {2} min", "Step {0} of {1} · {2} min"), ("Corriendo · {0} min", "Running · {0} min"),
        ("Terminó bien", "Succeeded"), ("Se canceló", "Cancelled"), ("Falló", "Failed"), ("Ver en GitHub", "View on GitHub"),
        ("No encontré {0} (si es privado necesita token)", "Couldn't find {0} (private repos need a token)"), ("GitHub respondió {0}", "GitHub returned {0}"),
        ("Clic para tomarlo · Esc cancela", "Click to pick · Esc cancels"),
        ("Colores", "Colors"), ("Tomar otro color", "Pick another color"),
        // acerca de: atajos y gestos
        ("ATAJOS Y GESTOS", "SHORTCUTS & GESTURES"), ("Cursor quieto encima", "Rest the cursor on it"), ("Abre la isla", "Opens the island"),
        ("Clic derecho", "Right-click"), ("Menú: tema, temporizador, contraseña, Ajustes", "Menu: theme, timer, password, Settings"),
        ("Arrastrar archivos a la isla", "Drag files onto the island"), ("Los guarda en la bandeja", "Keeps them in the tray"),
        ("Rueda sobre el volumen", "Wheel over the volume bar"), ("Sube o baja de 2 en 2; encima de una app, solo esa", "Up or down by 2; over an app, just that one"),
        ("Captura con miniatura, Guardar y Abrir", "Screenshot with thumbnail, Save and Open"),
        ("Borde de arriba", "Top edge"), ("Saca la isla en modo oculto", "Brings the island out in hidden mode"),
        // pistas de las pestañas
        ("Escribe una cuenta arriba · clic en una actividad abre su app", "Type a calculation above · click an activity to open its app"),
        ("Arrastra archivos a la isla y luego llévalos a otra carpeta, un correo o un chat", "Drag files onto the island, then take them to another folder, an email or a chat"),
        ("Tu historial de copiado: clic pega en tu app · el alfiler lo deja fijo", "Your copy history: click pastes into your app · the pin keeps it"),
        ("Aquí quedan los avisos que ya se fueron, por si no estabas viendo", "Alerts that already left stay here, in case you weren't looking"),

        // actualizaciones y novedades
        ("Se instala sola al cerrar Delos o esta noche", "Installs itself when Delos closes or tonight"),
        ("Novedades de Delos v{0}", "What's new in Delos v{0}"), ("Mejoras y correcciones", "Improvements and fixes"),
        ("{0} y {1} más", "{0} and {1} more"), ("Ver más", "See more"),
        // contraseñas
        ("Generar contraseña", "Generate password"), ("Generar una contraseña", "Generate a password"),
        ("CONTRASEÑAS", "PASSWORDS"), ("OTROS", "OTHER"), ("Largo", "Length"), ("Símbolos", "Symbols"),
        ("Agrega !@#$%^&* y similares (algunos sistemas viejos no los aceptan)", "Adds !@#$%^&* and similar (some old systems don't accept them)"),
        ("Evitar caracteres parecidos", "Avoid look-alike characters"), ("Sin 0/O, 1/l/I ni |, para poder leerla o dictarla", "No 0/O, 1/l/I or |, so you can read or dictate it"),
        ("Contraseña copiada", "Password copied"), ("Otra", "Another"), ("Ver", "Show"), ("Ocultar", "Hide"),
        ("{0} caracteres · {1} ({2} bits) · se borra en {3} s", "{0} characters · {1} ({2} bits) · cleared in {3} s"),
        ("extrema", "extreme"), ("muy segura", "very strong"), ("segura", "strong"), ("débil", "weak"),
        ("{0} ({1} bits)", "{0} ({1} bits)"), (" · {0} la genera y la copia", " · {0} generates and copies it"), ("Copiado · {0}", "Copied · {0}"), ("Copiar HEX", "Copy HEX"), ("Copiar RGB", "Copy RGB"),
        ("Terminó el temporizador de {0} min", "Your {0} min timer is done"), ("¡Tiempo!", "Time's up!"),
        ("Delos está al día", "Delos is up to date"), ("Descargando v{0}", "Downloading v{0}"), ("Actualización de Delos", "Delos update"),
        ("Delos v{0} lista", "Delos v{0} is ready"), ("Se instala al reiniciar · clic derecho → Actualizar", "Installs on restart · right-click → Update"),
        ("No se pudo actualizar", "Couldn't update"), ("Actualizaciones", "Updates"), ("Solo funcionan en la versión instalada", "Only available in the installed version"),
        ("Texto · {0}", "Text · {0}"), ("Enlace · {0}", "Link · {0}"), ("Imagen", "Image"), ("{0}×{1} · {2}", "{0}×{1} · {2}"),
        ("{0} archivos", "{0} files"), ("Clave o token oculto · {0}", "Hidden key or token · {0}"),
        ("Sonido", "Sound"),

        // llamada y avisos que se fueron
        ("En llamada · {0}", "On a call · {0}"), ("{0} · micrófono silenciado", "{0} · microphone muted"), ("Activar micro", "Unmute"),
        ("Avisos que ya se fueron", "Past alerts"), ("No te perdiste nada\nAquí quedan los avisos que ya se fueron", "You didn't miss anything\nPast alerts stay here"),
        ("Los últimos 40 · se borran al cerrar Delos", "Last 40 · cleared when Delos closes"), ("ayer", "yesterday"),

        // dialogos
        ("Delos se cierra unos segundos y vuelve a abrir con la versión nueva.", "Delos closes for a few seconds and reopens with the new version."),
        ("Ver novedades", "What's new"), ("Actualizar ahora", "Update now"), ("Delos tuvo un problema", "Delos ran into a problem"),
        ("La isla se cerró por un error inesperado. El detalle quedó guardado.", "The island closed after an unexpected error. The details were saved."),
        ("Ver registro", "View log"), ("Reiniciar Delos", "Restart Delos"), ("¿Cuántos minutos? (de 1 a 600)", "How many minutes? (1 to 600)"),
        ("Acerca de", "About"), ("Cerrar", "Close"), ("Minutos", "Minutes"), ("Isla dinámica para Windows", "Dynamic island for Windows"),
        ("Cancelar", "Cancel"), ("Aceptar", "OK"), ("Iniciar", "Start"),

        // Ajustes: navegacion y paginas
        ("Ajustes de Delos", "Delos settings"), ("Minimizar", "Minimize"), ("General", "General"), ("Apariencia", "Appearance"), ("Atajos", "Shortcuts"),
        ("Live Activities y API", "Live Activities & API"), ("Conectores", "Connectors"),
        ("Pantalla", "Screen"), ("Dónde aparece la isla", "Where the island appears"), ("Principal", "Primary"), ("Donde trabajas", "Where you work"), ("Pantalla {0}", "Screen {0}"),
        ("Mini isla en las otras pantallas", "Mini island on other screens"),
        ("Un punto con las marcas; deja el cursor encima y se abre la isla completa ahí", "A dot with indicators; rest the cursor on it to open the full island there"),
        ("Avisos urgentes en todas las pantallas", "Urgent alerts on every screen"),
        ("Juntas, servidores caídos, builds que fallan y batería baja", "Meetings, servers down, failed builds and low battery"),
        ("Carpeta de datos", "Data folder"), ("Reiniciar", "Restart"), ("Cierra la isla y la vuelve a abrir", "Closes the island and opens it again"),
        ("Pasar la configuración a otra PC", "Move your settings to another PC"),
        ("Atajos, tema, conectores y servidores en un archivo (sin el token de GitHub)", "Shortcuts, theme, connectors and servers in one file (without the GitHub token)"),
        ("Exportar…", "Export…"), ("Importar…", "Import…"), ("Guardada en {0}", "Saved to {0}"), ("No se pudo guardar: {0}", "Couldn't save: {0}"),
        ("Listo: se cargó la configuración", "Done: settings loaded"), ("El archivo está vacío.", "The file is empty."),
        ("No es un archivo de configuración de Delos.", "This isn't a Delos settings file."), ("Configuración de Delos (*.json)|*.json", "Delos settings (*.json)|*.json"),
        ("Restablecer ajustes", "Reset settings"), ("Regresa el tema y el comportamiento a como venían", "Restores the theme and behavior to their defaults"), ("Restablecer", "Reset"),
        ("Idioma", "Language"), ("Se aplica al reiniciar Delos", "Applies after restarting Delos"),
        ("TEMA", "THEME"), ("COMPORTAMIENTO", "BEHAVIOR"), ("Abrir con Windows", "Start with Windows"), ("La isla aparece al iniciar sesión", "The island appears when you sign in"),
        ("Ocultar en pantalla completa", "Hide in full screen"), ("Juegos, videos y presentaciones", "Games, videos and presentations"),
        ("Barritas con la música", "Music bars"), ("Se mueven con lo que suena mientras escuchas algo", "They move with whatever is playing"),
        ("Vistazo automático", "Auto peek"), ("Juntas y avisos en rojo abren la isla 3 segundos y se cierra sola", "Meetings and red alerts open the island for 3 seconds"),
        ("Segunda actividad aparte", "Second activity bubble"), ("Un circulito junto a la isla con la música o la siguiente actividad", "A small circle next to the island with music or the next activity"),
        ("Modo oculto", "Hidden mode"), ("Sin nada que mostrar la isla se esconde; sale al llevar el cursor al borde de arriba", "With nothing to show the island hides; move the cursor to the top edge to bring it back"),
        ("Tamaño de la isla", "Island size"), ("Chica para laptops, grande para pantallas 4K", "Small for laptops, large for 4K screens"),
        ("Chica", "Small"), ("Normal", "Normal"), ("Grande", "Large"),
        ("Tiempo para abrir", "Open delay"), ("Cuánto debe quedarse el cursor encima: 0.4, 0.65 o 1 segundo", "How long the cursor must rest on it: 0.4, 0.65 or 1 second"),
        ("Rápido", "Fast"), ("Lento", "Slow"),

        // Ajustes: atajos
        ("Haz clic en Cambiar y presiona la combinación nueva. Debe llevar Ctrl, Alt o Win.", "Click Change and press the new combination. It must include Ctrl, Alt or Win."),
        ("Abrir y cerrar la isla", "Open and close the island"), ("Ocultar o mostrar", "Hide or show"), ("Silenciar el micrófono", "Mute the microphone"),
        ("Tomar un color de la pantalla", "Pick a color from the screen"), ("Abrir Ajustes", "Open Settings"),
        ("Cambiar", "Change"), ("Regresar al de fábrica", "Back to default"), ("Personalizado", "Custom"), ("Sin atajo", "No shortcut"),
        ("Otra app ya lo usa: elige otro", "Another app uses it: pick another"), ("{0} lo usa otra app; se usa este", "{0} is used by another app; using this one"),
        ("Presiona la combinación · Esc cancela · Supr lo quita. Si no pasa nada, otra app ya la tiene", "Press the combination · Esc cancels · Delete removes it. If nothing happens, another app has it"),
        ("Debe llevar Ctrl, Alt o Win", "It must include Ctrl, Alt or Win"), ("Esa tecla no se puede usar", "That key can't be used"), ("Ya lo usa \"{0}\"", "Already used by \"{0}\""),
        ("Ocupado por otra app", "Taken by another app"),
        ("{0} ya lo usa otra app (por ejemplo Cronos), por eso Delos usa otro. Puedes elegir el que quieras con Cambiar.", "{0} is used by another app (Cronos, for example), so Delos uses a different one. You can pick any you like with Change."),

        // Ajustes: API
        ("Estado", "Status"), ("Escuchando en localhost:{0}", "Listening on localhost:{0}"), ("EJEMPLO (CMD)", "EXAMPLE (CMD)"), ("Enviar prueba", "Send test"),
        ("Prueba de Delos", "Delos test"), ("Toca un botón para cerrarla", "Tap a button to close it"), ("Después", "Later"),
        ("La API no está disponible (¿puerto ocupado?)", "The API isn't available (port in use?)"),

        // Ajustes: conectores
        ("SISTEMA", "SYSTEM"), ("ARCHIVOS Y APPS", "FILES & APPS"), ("TRABAJO", "WORK"), ("CLIMA", "WEATHER"),
        ("Volumen y brillo", "Volume and brightness"), ("La isla crece con una barra que puedes mover con el mouse", "The island grows into a bar you can move with the mouse"),
        ("Batería", "Battery"), ("Cargador conectado o desconectado y aviso con 20 % y 10 %", "Charger plugged in or out, and alerts at 20 % and 10 %"),
        ("Red y VPN", "Network and VPN"), ("Wi-Fi conectado, sin internet y VPN que entra o sale", "Wi-Fi connected, no internet, and VPN on or off"),
        ("Bloq Mayús", "Caps Lock"), ("Aviso al prenderlo y una marca en la isla mientras está activo", "An alert when it turns on and a mark on the island while it's on"),
        ("Micrófono", "Microphone"), ("Ctrl+Alt+M lo silencia en todo Windows; en juntas, barritas con tu voz", "Ctrl+Alt+M mutes it across Windows; in meetings, bars move with your voice"),
        ("Rendimiento", "Performance"), ("CPU, RAM y temperatura en la isla; aviso si algo se queda al 100 %", "CPU, RAM and temperature on the island; alert if something stays at 100 %"),
        ("Windows Update", "Windows Update"), ("Aviso cuando hay que reiniciar, con opción de posponer", "Alert when a restart is needed, with a snooze option"),
        ("Descargas", "Downloads"), ("Mientras tu navegador descarga (Brave, Chrome, Edge, Firefox…) y cuando termina", "While your browser downloads (Brave, Chrome, Edge, Firefox…) and when it finishes"),
        ("Capturas", "Screenshots"), ("Después de Win+Shift+S muestra la miniatura con Guardar y Abrir", "After Win+Shift+S shows the thumbnail with Save and Open"),
        ("Lo último que copiaste, en la isla; no se guarda al cerrar Delos", "What you copied recently, on the island; not kept when Delos closes"),
        ("Bluetooth", "Bluetooth"), ("Audífonos y otros dispositivos que se conectan o desconectan", "Headphones and other devices connecting or disconnecting"),
        ("Micrófono y cámara", "Microphone and camera"), ("Muestra qué app los está usando", "Shows which app is using them"),
        ("Juntas", "Meetings"), ("Del enlace .ics de tu calendario (sirve con el Outlook nuevo) o del Outlook clásico abierto", "From your calendar's .ics link (works with new Outlook) or from classic Outlook"),
        ("Enlace del calendario (.ics)", "Calendar link (.ics)"), ("Enlace del calendario", "Calendar link"),
        ("Outlook → Configuración → Calendario → Calendarios compartidos → Publicar un calendario", "Outlook → Settings → Calendar → Shared calendars → Publish a calendar"),
        ("Sin enlace: solo se usa Outlook clásico.", "No link: only classic Outlook is used."), ("Revisando el calendario…", "Checking the calendar…"),
        ("No se pudo leer: {0}", "Couldn't read it: {0}"), ("Listo. Se revisa cada 10 minutos.", "Done. Checked every 10 minutes."),
        ("Servidores", "Servers"), ("Avisa si alguno deja de responder y cuando vuelve", "Alerts when one stops responding and when it's back"),
        ("Servidores a revisar", "Servers to check"),
        ("Separados por coma. Con :puerto prueba ese puerto, para los que no responden ping (SQROMX-IMESBE02:22)", "Comma separated. Add :port to test that port for hosts that don't answer ping (server:22)"),
        ("Sin servidores.", "No servers."), ("Revisando {0} cada 30 s. Avisa tras dos fallas seguidas.", "Checking {0} every 30 s. Alerts after two failures in a row."),
        ("GitHub Actions", "GitHub Actions"), ("Progreso de builds y releases y aviso si fallan", "Build and release progress, and an alert if they fail"),
        ("Repositorios", "Repositories"), ("owner/repo separados por coma (jupass2612/Delos, jupass2612/cronos)", "owner/repo, comma separated (owner/repo, owner/other)"),
        ("Sin repositorios.", "No repositories."), ("Guardado. Se revisa cada 45 s…", "Saved. Checked every 45 s…"), ("Siguiendo {0} repositorio(s).", "Following {0} repository(ies)."),
        ("Token de GitHub (opcional)", "GitHub token (optional)"), ("Token de GitHub", "GitHub token"),
        ("Para repos privados y ver los pasos del build. Solo lectura de Actions; se guarda cifrado", "For private repos and build steps. Read-only Actions access; stored encrypted"),
        ("Sin token: solo repos públicos.", "No token: public repos only."), ("Token guardado. Para quitarlo, guarda la caja vacía.", "Token saved. To remove it, save an empty box."),
        ("Token quitado: solo repos públicos.", "Token removed: public repos only."), ("Token guardado (cifrado con tu cuenta de Windows).", "Token saved (encrypted with your Windows account)."),
        ("Clima", "Weather"), ("Temperatura en la isla y aviso si va a llover en las próximas 2 horas", "Temperature on the island and an alert if rain is coming in the next 2 hours"),
        ("Ciudad del clima", "Weather city"), ("Vacía usa la ubicación de Windows (si está permitida)", "Empty uses your Windows location (if allowed)"),
        ("Guardada. Prende el clima para verlo en la isla.", "Saved. Turn on weather to see it on the island."), ("Buscando el clima…", "Getting the weather…"),
        ("No se encontró la ciudad; prueba con otro nombre.", "City not found; try another name."),

        // Ajustes: actualizaciones y acerca de
        ("Versión instalada", "Installed version"), ("Automáticas", "Automatic"),
        ("Delos busca versiones nuevas al abrir y cada 6 horas; se instalan al reiniciar", "Delos checks for new versions on start and every 6 hours; they install on restart"),
        ("Tema {0}", "Theme {0}"), ("{0} · tema {1}", "{0} · theme {1}"), ("Consumo de Delos: {0}", "Delos usage: {0}"),
        ("Midiendo… (el primer dato sale a los 30 s)", "Measuring… (first reading in 30 s)"),
        ("Arranque: la isla apareció en {0} s", "Startup: island showed up in {0} s"),
        ("Arranque: la isla apareció en {0} s · todo listo en {1} s", "Startup: island showed up in {0} s · everything ready in {1} s"),
        ("CPU {0} % en promedio (máx {1} %) · memoria {2} MB (máx {3} MB) · {4} h encendida", "CPU {0} % on average (max {1} %) · memory {2} MB (max {3} MB) · on for {4} h"),
    };
}
