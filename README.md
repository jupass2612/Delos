# Delos

Isla dinámica para Windows 11 hecha en WPF / .NET 8.

En el mito griego, Delos era una isla que flotaba a la deriva hasta que la anclaron. Esta isla también se mueve: se quita del camino cuando estorba y aparece cuando la necesitas.

## Qué la hace distinta

- **No tapa lo que estás usando.** Cuando el cursor pasa por encima, la isla se vuelve semitransparente y deja pasar los clics, así puedes darle a una pestaña o a un botón que esté debajo. Solo se abre si dejas el cursor quieto encima un momento (350 ms).
- **No gasta nada en reposo.** No hay polling ni redibujado continuo; todo funciona por eventos. Los únicos timers corren mientras el cursor está encima o la isla está abierta.
- **API local de Live Activities.** Cualquier app, script o servicio puede mandar una actividad en vivo (progreso de un build, un deploy, una descarga) con un simple `POST` a `localhost`.
- **Se oculta en pantalla completa.** Juegos, presentaciones y videos a pantalla completa la esconden sola.
- **Diseño del ecosistema.** Usa la paleta oscura del design system (Fluent + Atlassian), sin negro puro.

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

## Uso

| Acción | Cómo |
|---|---|
| Abrir la isla | Deja el cursor quieto encima, o `Ctrl+Alt+Espacio` |
| Cerrar la isla | Quita el cursor, o `Ctrl+Alt+Espacio` |
| Ocultar / mostrar | `Ctrl+Alt+D` |
| Salir | Clic derecho en la isla abierta → *Salir de Delos* |

### Estados

- **Reposo**: píldora chica con un punto.
- **Actividad**: muestra la actividad más reciente o la canción que está sonando.
- **Expandida**: controles de música y lista de actividades (máximo 3 visibles).

## API de Live Activities

Escucha en `http://localhost:4510`. Solo acepta peticiones locales con `Content-Type: application/json` y rechaza las que vienen de un navegador (con header `Origin`).

| Método | Ruta | Qué hace |
|---|---|---|
| `GET` | `/health` | Revisa que la isla esté viva |
| `GET` | `/activities` | Lista las actividades |
| `POST` | `/activities` | Crea o actualiza una actividad |
| `DELETE` | `/activities/{id}` | Quita una actividad |
| `DELETE` | `/activities` | Quita todas |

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
    └── MediaService.cs      música del sistema (GSMTC)
```

## Siguientes pasos

- Icono en la bandeja y arranque con Windows
- Soporte multi-monitor (elegir pantalla)
- Archivo de configuración (`settings.json`)
- Modo claro
- Integraciones: Cronos, menciones de Teams, Pati, alertas de iMES
- Bandeja de archivos para arrastrar y soltar
