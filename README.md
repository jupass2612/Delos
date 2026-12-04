# Delos

Isla dinámica para Windows 11 hecha en WPF / .NET 8.

En el mito griego, Delos era una isla que flotaba a la deriva hasta que la anclaron. Esta isla también se mueve: se quita del camino cuando estorba y aparece cuando la necesitas.

## Qué la hace distinta

- **No tapa lo que estás usando.** Cuando el cursor pasa por encima, la isla se vuelve semitransparente y deja pasar los clics, así puedes darle a una pestaña o a un botón que esté debajo. Solo se abre si dejas el cursor quieto encima un momento (350 ms).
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

Delos se actualiza solo: busca versiones nuevas al abrir y cada 6 horas, las descarga en segundo plano y te avisa en la isla. La actualización se instala al reiniciar Delos, o al momento con clic derecho → *Actualizar y reiniciar*.

Si Delos truena, el detalle queda en `%APPDATA%\Delos\crash.log`.

> Las actualizaciones solo funcionan en la versión instalada. Con `dotnet run` la isla corre normal pero no busca updates.

## Uso

| Acción | Cómo |
|---|---|
| Abrir la isla | Deja el cursor quieto encima, o `Ctrl+Alt+Espacio` |
| Cerrar la isla | Quita el cursor, o `Ctrl+Alt+Espacio` |
| Ocultar / mostrar | `Ctrl+Alt+D` |
| Ajustes | `Ctrl+Alt+,` o clic derecho → *Ajustes* |
| Menú desde la bandeja | Clic en el icono de Delos junto al reloj |
| Buscar actualizaciones | Clic derecho en la isla abierta → *Buscar actualizaciones* |
| Salir | Clic derecho en la isla abierta → *Salir de Delos* |

### Estados

- **Reposo**: píldora chica con un punto.
- **Actividad**: muestra la actividad más reciente o la canción que está sonando.
- **Expandida**: controles de música y lista de actividades (máximo 3 visibles).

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

Si una actividad llega a `progress: 1` y no trae `ttl`, se quita sola a los 5 segundos.

### Ejemplos (cmd)

```cmd
curl -X POST http://localhost:4510/activities -H "Content-Type: application/json" -d "{\"id\":\"build\",\"title\":\"Compilando iMES\",\"subtitle\":\"Release\",\"progress\":0.4,\"glyph\":\"E7C1\"}"

curl -X DELETE http://localhost:4510/activities/build
```

Hay un demo en `samples\demo-progreso.cmd`.

### Desde C#

```csharp
using var http = new HttpClient();
await http.PostAsJsonAsync("http://localhost:4510/activities", new
{
    id = "deploy",
    title = "Deploy a QA",
    progress = 0.75,
    source = "Hermes"
});
```

## Publicar una versión nueva

Las versiones se publican con [Velopack](https://velopack.io) desde GitHub Actions (`.github/workflows/release.yml`). Solo hay que subir un tag:

```cmd
git tag v0.2.0
git push origin v0.2.0
```

El workflow compila, empaqueta con `vpk`, genera el delta contra la versión anterior y crea el release en GitHub. Las islas instaladas lo detectan solas.

Para empaquetar a mano en tu PC:

```cmd
dotnet tool install -g vpk --version 1.2.161
dotnet publish src\Delos -c Release -r win-x64 --self-contained false -o publish -p:Version=0.2.0
vpk pack -u Delos -v 0.2.0 -p publish -e Delos.exe --packTitle Delos --framework net8.0-x64-desktop --icon src\Delos\Assets\Delos.ico --splashImage src\Delos\Assets\splash.png
```

El instalador queda en la carpeta `Releases`.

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

- Soporte multi-monitor (elegir pantalla)
- Integraciones: Cronos, menciones de Teams, Pati, alertas de iMES
- Bandeja de archivos para arrastrar y soltar
