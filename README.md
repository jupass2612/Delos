# Delos

Isla dinámica para Windows 11 hecha en WPF / .NET 8.

En el mito griego, Delos era una isla que flotaba a la deriva hasta que la anclaron. Esta isla también se mueve: se quita del camino cuando estorba y aparece cuando la necesitas.

## Qué la hace distinta

- **No tapa lo que estás usando.** Cuando el cursor pasa por encima, la isla se vuelve semitransparente y deja pasar los clics, así puedes darle a una pestaña o a un botón que esté debajo. Solo se abre si dejas el cursor quieto encima un momento (650 ms; en *Ajustes → Apariencia* puedes elegir 400 ms o 1 s).
- **No gasta nada en reposo.** No hay polling ni redibujado continuo; todo funciona por eventos. Los únicos timers corren mientras el cursor está encima o la isla está abierta.
- **API local de Live Activities.** Cualquier app, script o servicio puede mandar una actividad en vivo (progreso de un build, un deploy, una descarga) con un simple `POST` a `localhost`.
- **Se oculta en pantalla completa.** Juegos, presentaciones y videos a pantalla completa la esconden sola.
- **Cuatro temas.** Carbón, Eléctrico, Bosque y Vivo; se cambian en caliente desde el menú o la API.

## Requisitos

- Windows 10 2004 (19041) o Windows 11
- .NET 8 SDK (para compilar)

## Compilar y ejecutar (cmd)

```cmd
git clone https://github.com/jupass2612/Delos.git
cd Delos
dotnet build -c Release
dotnet run --project src\Delos -c Release
```

O abre `Delos.sln` en Visual Studio 2022 y dale F5.

## Instalar

Descarga `Delos-win-Setup.exe` del [último release](https://github.com/jupass2612/Delos/releases/latest) y ejecútalo. Si no tienes el runtime de .NET 8 Desktop, el instalador lo baja.

Delos se actualiza solo: busca versiones nuevas al abrir y cada 6 horas, las descarga en segundo plano y te avisa en la isla. La actualización se instala sola al cerrar Delos, o de madrugada si llevas un rato sin usar la PC; también al momento con clic derecho → *Actualizar y reiniciar*. Después de actualizar, la isla te enseña lo nuevo de la versión con un botón *Ver más*.

Si Delos truena, el detalle queda en `%APPDATA%\Delos\crash.log`.

> Las actualizaciones solo funcionan en la versión instalada. Con `dotnet run` la isla corre normal pero no busca updates.

## Uso

| Acción | Cómo |
|---|---|
| Abrir la isla | Deja el cursor quieto encima, o `Ctrl+Alt+Espacio` |
| Cerrar la isla | Quita el cursor, o `Ctrl+Alt+Espacio` |
| Ocultar / mostrar | `Ctrl+Alt+D` |
| Ajustes | `Ctrl+Alt+,` o clic derecho → *Ajustes* |
| Temporizador | Clic derecho → *Temporizador* → 5 a 45 min u *Otro tiempo…* |
| Elegir pantalla | *Ajustes → General → Pantalla*: principal, donde trabajas o una específica |
| Menú desde la bandeja | Clic en el icono de Delos junto al reloj |
| Buscar actualizaciones | Clic derecho en la isla abierta → *Buscar actualizaciones* |
| Salir | Clic derecho en la isla abierta → *Salir de Delos* |

### Estados

- **Reposo**: píldora chica con un punto.
- **Actividad**: muestra la actividad más reciente o la canción que está sonando.
- **Expandida**: controles de música y lista de actividades (máximo 3 visibles).

## Conectores de Windows

Delos lee algunas cosas de Windows por su cuenta, sin que tengas que tocar ninguna app. Cada uno se prende o apaga en *Ajustes → Conectores*.

| Conector | Qué muestra | De dónde lo saca |
|---|---|---|
| Descargas | Progreso y "Descarga lista" con *Abrir* / *Mostrar* | Archivos `.crdownload` / `.part` en Descargas y en la carpeta que tenga configurada cada navegador (Brave, Chrome, Edge, Vivaldi, Opera, Firefox) |
| Bluetooth | Dispositivo conectado o desconectado, con la batería de los audífonos si la reportan | Dispositivos Bluetooth emparejados |
| Micrófono y cámara | Qué app los está usando | El mismo registro que usa el indicador de privacidad de Windows |
| Juntas | Juntas en los próximos 15 min, con *Unirme* si es de Teams | El enlace `.ics` publicado de tu calendario (sirve con el Outlook nuevo) o el Outlook clásico abierto |
| Volumen y brillo | La isla crece con una barra que puedes arrastrar, hacer clic o mover con la rueda; el icono silencia; se queda abierta mientras el cursor esté encima | Core Audio del dispositivo de salida y el evento de brillo de la pantalla de la laptop |
| Batería | *Cargando* / *Sin cargador* con el %, y *Batería baja* al 20 % y al 10 % | El estado de energía de Windows (en PC de escritorio no hace nada) |
| Red y VPN | *Wi-Fi conectado*, *Sin internet* y VPN que entra o sale | El perfil de red de Windows y los adaptadores VPN (AnyConnect, GlobalProtect, Forti, WireGuard…) |
| Capturas | Miniatura de la captura con *Guardar* (en Imágenes\Screenshots) y *Abrir* | El portapapeles, solo cuando la imagen viene de la herramienta Recortes (`Win+Shift+S`) |
| Portapapeles | Los últimos 15 que copiaste (texto, enlaces, imágenes, archivos); clic para pegar | El portapapeles; respeta lo que marcan los gestores de contraseñas y no se guarda al cerrar |
| Bloq Mayús | Aviso al cambiarlo y una marca ⇪ en la isla mientras está prendido | Un hook de teclado de Windows |
| Rendimiento | CPU, RAM y temperatura arriba a la derecha de la isla abierta; aviso con la app culpable si algo pasa 30 s al 95 % | Windows (la temperatura sale de las zonas térmicas; no todas las PC la reportan) |
| Clima | Temperatura en la isla y *Va a llover* si viene lluvia en las próximas 2 horas | Open-Meteo, con la ciudad de Ajustes o la ubicación de Windows |
| Micrófono | `Ctrl+Alt+M` silencia todos los micrófonos (punto rojo mientras está apagado); en juntas, barritas con tu voz | Core Audio de Windows; se entera si lo silencias desde Teams |
| Windows Update | *Windows necesita reiniciar* con *En 4 horas* y *Elegir hora* | El registro de Windows Update |
| Servidores | *X no responde* tras dos fallas seguidas y *X volvió* | Ping cada 30 s, o `host:puerto` para probar un puerto |
| GitHub Actions | Builds y releases corriendo (con pasos si hay token), *Terminó bien* o *Falló* con *Ver en GitHub* | API de GitHub con ETag; el token se guarda cifrado con tu cuenta de Windows |

Para el enlace `.ics`: Outlook → Configuración → Calendario → Calendarios compartidos → *Publicar un calendario*, copia el enlace ICS y pégalo en *Ajustes → Conectores*. Si Cronos manda la misma junta, la isla la junta en una sola.

## Varias pantallas

- La isla principal va en la pantalla que elijas en *Ajustes → General* (principal, una fija o donde trabajas).
- En las demás pantallas hay una **mini isla**: la actividad principal (con su anillo de progreso), la portada de la música con barritas y las marcas de micrófono silenciado y Bloq Mayús. Si dejas el cursor encima, la isla completa se abre ahí y al cerrarse regresa a su pantalla.
- Los **avisos urgentes** (juntas, lo que sale en rojo: servidores caídos, builds que fallan, batería baja, temporizador) aparecen 6 s en todas las pantallas.
- La pantalla completa se revisa por monitor: un video en una pantalla no esconde la isla de las otras.

## Comportamiento de la isla

- **Clic en una actividad** (con la isla abierta) abre su app: la descarga abre la carpeta, la junta entra a Teams, Bluetooth/batería/red abren su página de Configuración y la música trae al frente el reproductor.
- **Vistazo automático**: juntas y avisos en rojo abren la isla 3 s y se cierra sola.
- **Segunda actividad aparte**: un circulito junto a la isla con la música (o la siguiente actividad, con anillo de progreso).
- **Modo oculto** (apagado de fábrica): sin nada que mostrar la isla se esconde y sale al llevar el cursor al borde de arriba, con un atajo o cuando llega algo.

Se configuran en *Ajustes → Apariencia*.

## Más cosas de la isla

- **Barra de la canción**: en la tarjeta de música, tiempo transcurrido y total; arrastra o haz clic para adelantar o regresar (si la app lo permite, como Spotify).
- **Volumen por app**: al pasar el cursor por la barra de volumen salen las apps que tienen sonido, cada una con su barra; clic en el icono la silencia.
- **Fijar en el portapapeles**: el alfiler deja un elemento arriba, *Borrar* no lo quita y sigue al reiniciar (se guarda cifrado con tu cuenta de Windows).
- **Tamaño**: chica, normal o grande en *Ajustes → Apariencia*.
- **Idioma**: español o inglés en *Ajustes → General* (se aplica al reiniciar).
- **Pasar la configuración a otra PC**: *Ajustes → General → Exportar / Importar* (sin el token de GitHub).
- **Consumo**: *Ajustes → Acerca de* muestra el CPU y la memoria de Delos; el resumen de cada día queda en `%APPDATA%\Delos\uso.json`.

## Más atajos

La lista completa de atajos y gestos está en *Ajustes → Acerca de*. Todos los atajos se pueden cambiar en *Ajustes → Atajos*: *Cambiar* y presiona la combinación (debe llevar Ctrl, Alt o Win; Supr lo quita, ↺ lo regresa al de fábrica). Si otra app ya tiene uno de fábrica, Delos usa una alternativa y te avisa.

- `Ctrl+Alt+M`: silenciar o activar el micrófono.
- `Ctrl+Alt+P`: genera una contraseña segura (generador criptográfico de Windows, 20 caracteres de fábrica), la copia sin que quede en el historial de Windows ni en el de Delos y la borra del portapapeles al minuto. Largo, símbolos y caracteres parecidos en *Ajustes → General*.
- `Ctrl+Alt+C`: tomar un color de cualquier parte de la pantalla. Junto al cursor sale una lupa con los píxeles ampliados; clic lo copia en tu formato (HEX, RGB, HSL, WPF o ARGB; el último que elijas se queda) y los últimos 10 quedan en la pestaña Portapapeles. Esc cancela.

## Pestañas de la isla abierta

- **Inicio**: calculadora, música y actividades. La calculadora entiende `125*1.16`, `16% de 125`, `100 - 15%`, `3 h 20 min en minutos`, `5 km en millas`, `30 c en f`; Enter copia el resultado.
- El botón de bocina junto a las pestañas cambia la salida de audio (bocinas, audífonos, monitor).
- **Bandeja**: arrastra archivos a la isla y se quedan ahí (Delos guarda la ruta, no copia el archivo). Luego los arrastras a una carpeta, un correo o un chat; clic abre el archivo. *Arrastrar los N* se lleva todos de una vez.
- **Portapapeles**: historial; clic pega en la app donde estabas, el botón de copiar solo lo copia.

## Temas

Clic derecho en la isla abierta → *Tema*, o desde *Ajustes → Apariencia*. El tema y los demás ajustes se guardan en `%APPDATA%\Delos\settings.json`.

| Tema | Fondo | Acento | Estilo |
|---|---|---|---|
| **Carbón** (default) | `#2D3436` | Oro `#D4AF37` | Sobrio, el oro solo marca lo importante |
| **Eléctrico** | `#1E272E` | Azul `#0984E3` + cian `#00CEC9` | Técnico, de herramienta de dev |
| **Bosque** | Arena `#F5E6CC` | Terracota `#E27D60` + verde `#2D4F1E` | Claro y cálido, con sombra suave |
| **Vivo** | `#2F3640` | Coral `#FF7675`, morado `#6C5CE7`, menta `#55E6C1` | Cada actividad con su color |

También se puede cambiar por la API:

```cmd
curl -X POST http://localhost:4510/theme -H "Content-Type: application/json" -d "{\"theme\":\"electrico\"}"
```

Para agregar otro tema basta con una entrada más en `Services/ThemeService.cs`.

## API de Live Activities

Escucha en `http://localhost:4510`. Solo acepta peticiones locales con `Content-Type: application/json` y rechaza las que vienen de un navegador (con header `Origin`).

| Método | Ruta | Qué hace |
|---|---|---|
| `GET` | `/health` | Revisa que la isla esté viva |
| `GET` | `/activities` | Lista las actividades |
| `POST` | `/activities` | Crea o actualiza una actividad |
| `DELETE` | `/activities/{id}` | Quita una actividad |
| `DELETE` | `/activities` | Quita todas |
| `GET` | `/events` | Stream (server-sent events) con los botones que se tocan en la isla |
| `GET` | `/theme` | Tema actual y los disponibles |
| `POST` | `/theme` | Cambia el tema: `{"theme":"vivo"}` |

### Campos del POST

| Campo | Tipo | Notas |
|---|---|---|
| `id` | string | Opcional. Si mandas el mismo id, se actualiza en lugar de crear otra |
| `title` | string | Obligatorio al crear |
| `subtitle` | string | Opcional |
| `progress` | número 0–1 | Opcional. Muestra barra y porcentaje |
| `glyph` | string | Código de Segoe Fluent Icons, ej. `"E7C1"` |
| `source` | string | Quién la manda, ej. `"Cronos"` |
| `ttl` | segundos | Se quita sola después de ese tiempo |
| `open` | texto | Lo que abre un clic en la actividad. Por la API solo enlaces: `https:`, `mailto:`, `msteams:`, `ms-settings:`, `ms-outlook:` |
| `kind` | string | `meeting`, `overdue`, `privacy`, `progress` o `info`. Define la prioridad y el color |
| `actions` | lista | Hasta 3 botones: `[{"id":"done","label":"Completar"}]`. El primero va relleno |

Si una actividad llega a `progress: 1` y no trae `ttl`, se quita sola a los 5 segundos.

### Ejemplos (cmd)

```cmd
curl -X POST http://localhost:4510/activities -H "Content-Type: application/json" -d "{\"id\":\"build\",\"title\":\"Compilando iMES\",\"subtitle\":\"Release\",\"progress\":0.4,\"glyph\":\"E7C1\"}"

curl -X DELETE http://localhost:4510/activities/build
```

Hay un demo en `samples\demo-progreso.cmd`.

### Prioridad

Si hay varias actividades, la isla muestra primero la de más prioridad: `osd` (volumen/brillo, solo interno) > `meeting` > `overdue` > `privacy` > `progress` > `info`, y entre iguales la más reciente.

### Botones y eventos

Cuando tocas un botón en la isla, Delos manda un evento por `GET /events` a quien esté escuchando:

```
event: action
data: {"activityId":"tarea-12","actionId":"done","label":"Completar","source":"cronos"}
```

### Desde C# con Delos.Client

`src/Delos.Client` es una librería .NET 8 para tus apps. Si Delos no está abierto, no truena: `PushAsync` solo regresa `false`.

```csharp
using Delos.Client;

var delos = new DelosClient("cronos");

await delos.PushAsync(new DelosActivity
{
    Id = $"tarea-{t.Id}",
    Title = t.Titulo,
    Subtitle = "en 15 min",
    Glyph = "E73E",
    Actions = [new("done", "Completar"), new("snooze", "Posponer 15 min")],
});

// llega en un hilo de fondo; en WPF pasa por el Dispatcher
delos.ActionInvoked += (_, e) => Dispatcher.Invoke(() => Atender(e.ActivityId, e.ActionId));
delos.StartListening();
```

Para usarla en otra solución: agrega una referencia al proyecto, o genera el paquete con `dotnet pack src\Delos.Client -c Release` y agrégalo desde esa carpeta como fuente local de NuGet.

## Estructura

```
src/Delos
├── App.xaml                 paleta, estilos y arranque (una sola instancia)
├── IslandWindow.xaml        la isla: estados, morph, esquivar, atajos
├── Settings.cs              tiempos, tamaños y puerto
├── Interop/NativeMethods.cs Win32 (estilos de ventana, hotkeys, pantalla completa)
├── Models/LiveActivity.cs
└── Services
    ├── ActivityServer.cs    API HTTP local
    ├── ActivityStore.cs     guarda las actividades y sus ttl
    ├── MediaService.cs      música del sistema (GSMTC)
    ├── ThemeService.cs      temas y config guardada
    └── UpdateService.cs     actualizaciones con Velopack
```

## Siguientes pasos

- Conectar Cronos con Delos.Client
- Notificaciones de cualquier app (requiere identidad de paquete)
- Bandeja de archivos para arrastrar y soltar
