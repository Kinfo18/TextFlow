<div align="center">

<img src="docs/img/logo.png" alt="Logo de TextFlow" width="128">

# TextFlow

**Escribe menos en Windows 11: abreviaturas que se expanden, dictado por voz y corrector en español, todo en tu equipo.**

[![Última versión](https://img.shields.io/github/v/release/Kinfo18/TextFlow?label=versi%C3%B3n&color=5b6cff)](https://github.com/Kinfo18/TextFlow/releases/latest)
![Windows 11](https://img.shields.io/badge/Windows-11%2024H2%2B-0078d4)
![.NET 10](https://img.shields.io/badge/.NET-10-512bd4)

[**Descargar**](https://github.com/Kinfo18/TextFlow/releases/latest) · [Qué hace](#qué-hace) · [Privacidad](#privacidad) · [Desarrollo](#desarrollo) · [Documentación](docs/README.md)

</div>

---

## Qué hace

| | |
|---|---|
| **Expansión de texto** | Escribe una abreviatura y aparece el texto completo. Con menús por grupo, plantillas con campos (`{{cliente}}`, `{{date:…}}`, `{{cursor}}`…), saludo y fechas automáticas e importación desde aText. |
| **Paleta de comandos** | Un buscador de todos tus textos encima de la app en la que escribes. |
| **Dictado por voz** | Mantén una tecla, habla y suelta: el texto se escribe donde estabas, con los números y las horas en cifras («a las 4:30»). Si no te entendió bien, te avisa en vez de escribir algo inventado. |
| **Corrector** | Ortografía, gramática y puntuación en Chrome y Firefox con la extensión LanguageTool, conectada a un servidor en tu propio equipo. Incluye reglas propias para el español y las tuyas. |
| **Inserción segura** | Comprueba el destino antes de escribir, nunca escribe en campos de contraseña, restaura el portapapeles y permite excluir apps. |

### Atajos

| Acción | Por defecto |
|---|---|
| Dictar | Mantener `Ctrl` derecho (`Esc` cancela) |
| Abrir la paleta | `Ctrl` + `Shift` + `Alt` + `Espacio` |
| Pausar o reanudar | `Ctrl` + `Shift` + `Alt` + `P` |

## Instalación

1. Descarga `TextFlowApp-win-Setup.exe` de la [última versión](https://github.com/Kinfo18/TextFlow/releases/latest) y ábrelo. No pide permisos de administrador ni necesita .NET.
2. El instalador no está firmado: la primera vez, Windows SmartScreen puede pedir confirmación.
3. Las actualizaciones se buscan solas y se avisan en la bandeja.

El dictado y el corrector son opcionales y se descargan una sola vez, al activarlos:

| Función | Dónde se activa | Descarga | Necesita |
|---|---|---|---|
| Dictado con tarjeta gráfica | Complementos › Dictado por voz | ~1,2 GB | NVIDIA con 3 GB de memoria o más y el driver actualizado |
| Dictado con procesador | Complementos › Dictado por voz | ~671 MB | Nada más; tarda cerca de 1 s por frase |
| Corrector | Complementos › Corrector | ~160 MB | La extensión [LanguageTool](https://languagetool.org/) en modo **«Servidor local»** |

En la versión 0.1.9, el dictado se activa en Configuración › Dictado, y los números y horas en cifras aún no están: llegan en la siguiente.

## Privacidad

- **El audio, los textos y las correcciones se procesan en tu equipo.** TextFlow solo usa internet para buscar actualizaciones y descargar los modelos.
- **El audio no se guarda**, y los registros de diagnóstico no incluyen lo que escribes ni lo que dictas.
- Tus datos están en `%LOCALAPPDATA%\TextFlow`, separados del programa.
- **Atención con el corrector:** si la extensión de LanguageTool no está en «Servidor local», es ella la que envía el texto a internet.

## Limitaciones conocidas

- No escribe en apps que se ejecutan como administrador.
- El texto enriquecido de aText se importa como texto plano.
- Cada dictado dura 60 segundos como máximo.

## Desarrollo

Requisitos: Windows 11 24H2 o posterior y el SDK de .NET 10.

```powershell
dotnet build TextFlow.sln -c Release
dotnet test -c Release --filter "Category!=Desktop"
```

Las pruebas `Category=Desktop` abren ventanas y simulan el teclado: no toques el equipo mientras corren.

```powershell
pwsh build/publish-release.ps1 -Version 0.1.9   # instalador en dist\releases, sin publicarlo
```

Al subir una etiqueta `v*.*.*`, GitHub Actions prueba, empaqueta y publica la versión.

### Arquitectura

```mermaid
flowchart LR
    App["TextFlow.App<br/>interfaz WinUI 3"] --> Infra["TextFlow.Infrastructure<br/>Win32, SQLite, descargas"]
    App --> Core["TextFlow.Core<br/>lógica y reglas"]
    Infra --> Core
    Core --> Contracts["TextFlow.Contracts<br/>tipos comunes"]
    Infra -. "named pipe" .-> Worker["TextFlow.VoiceWorker<br/>Whisper y Parakeet"]
    Infra -. "proceso local" .-> LT["LanguageTool<br/>servidor en 127.0.0.1"]
```

El motor de voz y el corrector son procesos aparte: si uno falla, la expansión de texto sigue funcionando.

| Carpeta | Contenido |
|---|---|
| `src/` | La aplicación |
| `tests/` | Pruebas con xUnit |
| `build/` | Publicación, paquete de GPU y paquete del corrector |
| `spikes/` | Ensayos y mediciones de voz y corrector |
| `docs/` | [Especificación, planes y decisiones](docs/README.md) |

## Créditos

TextFlow se apoya en [Whisper](https://github.com/openai/whisper), [whisper.cpp](https://github.com/ggml-org/whisper.cpp), [Whisper.net](https://github.com/sandrohanea/whisper.net), [Parakeet TDT 0.6B v3](https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3) de NVIDIA (CC BY 4.0), [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx), [Silero VAD](https://github.com/snakers4/silero-vad), [LanguageTool](https://github.com/languagetool-org/languagetool) y [Velopack](https://github.com/velopack/velopack).
