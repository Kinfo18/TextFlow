# ADR-0006 — Contenido fuera del historial del portapapeles, logs y volcados

- Estado: Aceptado (2026-10-01)
- Refuerza: spec V2 §3.3, §15, §28

## Decisión
- Todo texto que TextFlow pone en el portapapeles (y la restauración del contenido original) lleva `ExcludeClipboardContentFromMonitorProcessing`, `CanIncludeInClipboardHistory=0` y `CanUploadToCloudClipboard=0`: no aparece en Win+V ni en el portapapeles en la nube.
- Snapshots del portapapeles se borran (`Array.Clear`) tras usarse.
- El buffer de triggers está acotado (64 caracteres), se vacía al cambiar foco/clic/navegación y **no se llena** en apps excluidas (fail closed hasta evaluar la política).
- El test de privacidad (`DiagnosticPrivacyTests`) solo admite en el registro números, enums, tiempos y nombres técnicos.

## Volcados de memoria (2026-12-25)
- **Problema:** `LocalDumps` se activa para todo el sistema con que exista la clave en HKLM, y los controladores de NVIDIA la crean. Cada cierre de TextFlow dejaba un volcado de ~34 MB en `%LOCALAPPDATA%\CrashDumps`. No llevaba el montón, pero sí las pilas, que pueden contener texto.
- **Decisión:** `CrashDumps.KeepDisabled()` es lo primero que hacen TextFlow y el proceso de voz: `SetErrorMode` con `SEM_NOGPFAULTERRORBOX`. Windows no llega a abrir el informe de errores, así que no hay volcado. No necesita permisos de administrador. El corrector (Java) ya desactivaba los suyos.
- **Se repite cada 2 s:** el modo es de todo el proceso y las librerías nativas lo cambian al cargarse. En 1 de 5 arranques, a los ~290 ms, quedaba en `0x8001` y los volcados volvían a estar activos. Queda sin cubrir una ventana de unos 2 s (más si el proceso está saturado).
- **Medido** con un programa de prueba y un texto inventado, en cinco tipos de cierre (excepción sin capturar, `FailFast`, excepción de WinUI `0xC000027B`, acceso inválido a memoria y `abort()` nativo, este último sin probar con `NOHEAP`). El desbordamiento de pila no dejó volcado ni sin el ajuste:

| Ajuste | Volcado | Texto dentro |
|---|---|---|
| Ninguno | Sí | Pila, y el mensaje de la excepción sin capturar |
| `WerSetFlags(NOHEAP)` | Sí | Igual que sin nada |
| `SetErrorMode(SEM_NOGPFAULTERRORBOX)` | No | — |

- **Descartado:** `LocalDumps\TextFlow.exe` con `DumpType=1`. Escribe en HKLM (pide administrador) y el volcado pequeño también lleva las pilas.
- **Coste:** sin volcado, un cierre nativo deja menos pistas. Lo compensa en parte el detalle de `EngineFault`.
- **Queda fuera:** si una excepción sin capturar cierra TextFlow o el proceso de voz, .NET escribe su mensaje, y el de las internas, en el Visor de eventos de Windows de ese equipo. Tampoco evita los volcados que alguien pida a mano (Administrador de tareas, `DOTNET_DbgEnableMiniDump`).

## Detalle de los errores (2026-12-25)
`EngineFault` guarda el tipo, el `HResult`, el método que lo capturó (`Site`), los métodos por los que pasó (`Stack`, máximo 8) y los tipos de las excepciones internas (`InnerTypes`). Todo son nombres del código. El mensaje, los datos y los nombres de archivo de la excepción no se guardan nunca, porque pueden citar contenido (`EngineFaultTests`). En la aplicación también se registran las excepciones sin capturar de otros hilos antes de que se cierre; en el proceso de voz, no.
