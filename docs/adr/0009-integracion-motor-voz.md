# ADR-0009 — Integración del motor de voz: Whisper.net dentro de `TextFlow.VoiceWorker`

- Estado: Aceptado (2026-10-16)
- Resuelve: H0.3 de [`v0.2-plan.md`](../v0.2-plan.md)
- Relacionado: ADR-0007 (motor ASR: whisper.cpp large-v3-turbo q5_0 en CUDA)

## Contexto
ADR-0007 eligió el motor (whisper.cpp turbo en CUDA). Faltaba decidir cómo lo usa la app:
- **A. Whisper.net** (bindings .NET de whisper.cpp, runtimes nativos en NuGet) cargado dentro de un proceso propio
  `TextFlow.VoiceWorker`;
- **B. `whisper-server`** (binario de whisper.cpp) como proceso externo al que se envía el audio por HTTP.

## Spike (2026-10-16)
`spikes/TextFlow.VoiceSpike` (consola .NET 10, fuera de `TextFlow.sln`: copia ~1 GB de runtime a `bin/`) carga turbo con
Whisper.net 1.9.1 y transcribe las 55 grabaciones de H0.2 con las muestras ya en memoria, como lo hará el worker.
`spikes/asr/spike_h03.py` lo compara con `whisper-server` (mismo modelo y prompt) y puntúa con las funciones de `bench.py`.
Hardware de referencia (i5-12450H, RTX 2050 4 GB), GPU libre antes de medir (una primera medición con un juego abierto
dio 5–12 s por frase y se descartó; el script ahora se niega a medir con la GPU por encima del 20 %).

| | Whisper.net CUDA 12 (en proceso) | `whisper-server` CUDA |
|---|---|---|
| WER total / silencio / ruido | 4,3 % / 2,4 % / 7,8 % | 4,2 % / 2,4 % / 7,3 % |
| Caliente p50 / p95 | 0,42 s / 0,49 s (2.ª ronda 0,42 / 0,44) | 0,41 s / 0,44 s |
| Carga del modelo | 0,70–0,75 s | (al arrancar el servidor) |
| Primera frase (calentar CUDA) | 0,53–0,56 s | — |
| Listo desde que arranca el proceso | 1,3–1,4 s | — |
| VRAM pico (GPU entera, base ≈ 0,6 GiB) | 1 462 MiB | 1 414 MiB |
| RAM privada del proceso | ≈ 1,2 GB | — |
| Runtime GPU (sin comprimir / zip) | 1 087 MB / 624 MB | ≈ 1,1 GB (mismas DLL de CUDA) |

La diferencia de WER en ruido (7,8 frente a 7,3 %) son unas pocas palabras en 20 frases: mismo motor y mismo modelo.

Sin GPU (CUDA oculto con `CUDA_VISIBLE_DEVICES=-1`): Whisper.net no falla, carga solo su runtime de CPU y transcribe,
pero turbo en CPU tarda **23–27 s por frase** (4 frases). Inutilizable, como ya preveía ADR-0007.

## Hallazgos
1. **Flash attention es obligatoria.** `whisper-cli` y `whisper-server` la activan por defecto; Whisper.net no
   (`WhisperFactoryOptions.UseFlashAttention`). Sin ella, turbo llenó los 4 GB de VRAM y tardó 5–12 s por frase.
2. **Runtime CUDA 12, no CUDA 13.** `Whisper.net.Runtime.Cuda` (CUDA 13) importa `cublas64_13.dll`, que solo trae el
   CUDA Toolkit 13. `Whisper.net.Runtime.Cuda12.Windows` importa `cudart64_12.dll` y `cublas64_12.dll` (más
   `cublasLt64_12.dll`), las mismas que distribuye el zip de whisper.cpp: no hace falta instalar el Toolkit, basta el
   driver (aquí 617.42, CUDA 13.4, compatible hacia atrás).
3. **El tamaño no decide.** Las dos opciones necesitan la misma DLL de CUDA de whisper.cpp (~540 MB) y cuBLAS (~550 MB).
4. **El cargador de Whisper.net cae solo a CPU** si CUDA no está disponible; la app no se cae.

## Decisión
1. **Whisper.net 1.9.1** (`Whisper.net`, `Whisper.net.Runtime`, `Whisper.net.Runtime.Cuda12.Windows`) **dentro de
   `TextFlow.VoiceWorker`**, proceso aparte con named pipe hacia la app (H1.1). Se descarta `whisper-server`:
   - misma precisión y latencia;
   - sin puerto HTTP local (cortafuegos, puerto ocupado, otra app hablando con él) ni multipart por cada frase;
   - API tipada con cancelación; prompt y parámetros por dictado; VAD de whisper.cpp disponible (`WhisperVadFactory`, H4.1);
   - no hay que distribuir el `whisper-server.exe` ni la treintena de binarios que lo acompañan.
   El aislamiento que daba el servidor lo da el worker: un fallo nativo de CUDA no tira la app, los ~1,2 GB de RAM del
   modelo no van en `TextFlow.App`, y terminar el worker libera la VRAM con seguridad (H1.3; el V0.3 con LLM local la
   necesita).
2. **`UseFlashAttention = true`** siempre. Prompt de vocabulario igual que en H0.2 (editable en H2.4).
3. **Orden de runtimes** `[Cuda12, Cpu]` explícito en `RuntimeOptions.RuntimeLibraryOrder` (sin probar CUDA 13 ni
   Vulkan). El worker comunica a la app qué runtime cargó (`RuntimeOptions.LoadedLibrary`) para Diagnóstico.
4. **Sin GPU usable** (runtime cargado `Cpu`): no se usa turbo. El respaldo sigue siendo Parakeet en CPU (ADR-0007);
   su integración se decide en H4. Hasta entonces el dictado se desactiva con un aviso claro.
5. **Distribución** (concreta H0.5): el runtime de CPU (~1 MB zip) va en el instalador; el **paquete GPU** (DLL de
   CUDA de whisper.cpp + `cudart`/`cublas`/`cublasLt` 12: 624 MB zip) y el modelo (547 MB) **no**: se descargan la
   primera vez que se activa el dictado, solo en equipos con GPU NVIDIA, con reanudación y SHA-256 (H1.4).

## Consecuencias
- Descarga total la primera vez ≈ 1,2 GB (paquete GPU + modelo). Con la red de este PC, la reanudación no es opcional.
- Confirmar en H0.5 que la licencia de NVIDIA permite redistribuir `cudart`, `cublas` y `cublasLt` (figuran como
  redistribuibles en el EULA del CUDA Toolkit) y desde dónde se descargan. **Confirmado**, ver la sección H0.5.
- Primer dictado tras arrancar el worker: ≈ 1,3 s extra (carga + calentamiento). Opciones para H1.3: precargar al
  iniciar la app o al pulsar el atajo; la liberación por inactividad la vuelve a pagar.
- `TextFlow.VoiceWorker` es x64 y con .NET 10, como el spike; la app no referencia Whisper.net.
- Volver a medir con el paquete real de H1 (audio de WASAPI en vez de WAV) para confirmar la latencia de punta a punta.

## Distribución del modelo y del paquete GPU (V0.2 H0.5, 2026-10-17)

### Datos
| Pieza | Origen | Tamaño | Verificación | Licencia |
|---|---|---|---|---|
| Modelo `ggml-large-v3-turbo-q5_0.bin` | Hugging Face `ggerganov/whisper.cpp`, revisión fija `5359861c739e955e79d9a303bcbc70fb988958b1` | 574 041 195 B (547 MiB) | SHA-256 `394221709cd5ad1f40c46e6031ca61bce88931e6e088c188294c6d5a55ffa7e2` (= LFS oid de HF = copia local de `models/`) | MIT (pesos de OpenAI Whisper) |
| DLL de whisper.cpp con CUDA (`ggml-cuda-whisper.dll` 564 MB y 4 DLL pequeñas) | NuGet `Whisper.net.Runtime.Cuda12.Windows` 1.9.1 (nupkg 250 MB) | ≈ 566 MB | hash del nupkg en el catálogo de NuGet | MIT |
| `cudart64_12.dll` | NVIDIA, `cuda_cudart` 12.4.127 (redist oficial, zip 2,5 MB) | 0,55 MB | SHA-256 en `redistrib_12.4.1.json` | EULA del CUDA Toolkit |
| `cublas64_12.dll`, `cublasLt64_12.dll` | NVIDIA, `libcublas` 12.4.5.8 (redist oficial, zip 392 MB) | 574 MB | SHA-256 en `redistrib_12.4.1.json` | EULA del CUDA Toolkit |

- **Licencia de NVIDIA:** el Anexo A del EULA del CUDA Toolkit lista como redistribuibles en Windows `cudart.dll`
  (CUDA Runtime) y `cublas.dll`, `cublasLt.dll` (cuBLAS y cuBLASLt). Condiciones (§1.1.2): ir dentro de una
  aplicación con "funcionalidad adicional material" (TextFlow lo es), que solo la use esa aplicación, y términos de
  distribución coherentes con el EULA. **Se pueden redistribuir**; el paquete lleva el aviso de licencia de NVIDIA.
- **Hugging Face** responde con un 302 a su CDN con URL **firmada y con caducidad**; admite `Range`. Para reanudar hay
  que volver a pedir la URL de HF (no guardar la del CDN).
- `release.yml` solo se dispara con tags `v*.*.*`: un tag de otra forma no genera instalador.

### Decisión
1. **Nada de voz en el instalador** salvo el runtime de CPU de Whisper.net (~1 MB) y el código del worker. Quien no
   usa el dictado no descarga nada.
2. **Modelo:** se descarga de Hugging Face con la **revisión fija** (no `main`) y el SHA-256 de arriba escritos en el
   código, a `%LOCALAPPDATA%\TextFlow\models\ggml-large-v3-turbo-q5_0.bin`.
3. **Paquete GPU:** **un zip propio** (`textflow-voz-cuda12-1.zip`, ≈ 620 MB) con las DLL de whisper.cpp CUDA de
   Whisper.net 1.9.1 + `cudart64_12`, `cublas64_12`, `cublasLt64_12` (12.4) + los avisos de licencia (MIT de
   Whisper.net/whisper.cpp y EULA de NVIDIA). Se publica como asset de un release propio del repo con tag
   **`voz-gpu-1`** (prerelease, sin instalador), y lo construye **GitHub Actions** (workflow manual) bajando el nupkg
   de NuGet y los zips oficiales de NVIDIA y verificando sus hashes: la red de este PC corta las subidas grandes.
   Se instala en `%LOCALAPPDATA%\TextFlow\voz\cuda12-1\`, fuera de la carpeta de Velopack (cada actualización de la
   app la sustituye entera y obligaría a bajarlo otra vez). El worker la pasa como `RuntimeOptions.LibraryPath`.
   - Se descarta que la app baje las tres piezas de NuGet y NVIDIA directamente: tres orígenes, tres formatos, 650 MB
     de archivos de los que se tiran cabeceras y `.lib`, y dependencia de URLs ajenas en cada instalación.
   - El número `1` es la versión del paquete, independiente de la de la app: las actualizaciones de TextFlow no lo
     vuelven a bajar mientras no cambie Whisper.net o CUDA.
4. **Cuándo:** al activar el dictado por primera vez (Ajustes → Voz), no al arrancar. Solo se ofrece el paquete GPU si
   hay una GPU NVIDIA con driver compatible con CUDA 12 (consulta en H1.4); sin ella, el dictado queda desactivado
   hasta el respaldo en CPU de H4 (ADR-0007; Parakeet, ≈ 490 MB, se distribuiría igual que el modelo).
5. **Descarga (H1.4):** a un `.part` con reanudación por `Range` y reintentos, verificación SHA-256 al terminar
   (incorrecto → se borra y se avisa), y cambio de nombre atómico al final. Comprobar antes ≈ 2 GB libres (zip +
   extracción + modelo). El paquete se extrae a una carpeta temporal y se renombra cuando todas las DLL están.
6. **Desinstalar** no borra `%LOCALAPPDATA%\TextFlow` (ADR-0004), así que los ≈ 1,7 GB de voz se quedan:
   Diagnóstico muestra el espacio usado y ofrece "Borrar archivos de voz".

### Pendiente de verificar en H1
- Que Velopack (`GithubSource`) ignora el release `voz-gpu-1` al buscar actualizaciones (no tiene `releases.*.json`
  y es prerelease). Si no, mover el paquete a un repo aparte (`TextFlow-assets`). **Resuelto en H1.4:** se publica
  como prerelease, la app busca con `prerelease: false` y GitHub sigue dando `v0.1.1` como última versión.
- Que `ggml-cuda-whisper.dll` encuentra `cudart`/`cublas` en su propia carpeta: si no, el worker llama a
  `AddDllDirectory` con la carpeta del paquete antes de cargar el runtime. **Resuelto en H1.3:** `cublas` sí se
  encuentra; `cudart` no (ver la sección H1.3).

## Implementación del worker (V0.2 H1.1, 2026-10-17)

- **Proyectos:** mensajes y framing en `TextFlow.Contracts/Voice` (4 bytes de longitud + JSON UTF-8, tope 1 MB);
  `VoiceWorkerSupervisor` en `TextFlow.Core/Voice`; lanzador y Job Object en `TextFlow.Infrastructure/Voice`;
  `TextFlow.VoiceWorker.exe` (WinExe x64, solo referencia Contracts) junto a `TextFlow.exe`.
- **Protocolo v1:** `hello` → `ready{versión, pid}`, `ping`/`pong`, `shutdown`. Solo control y texto: el audio se
  captura dentro del worker (H1.2).
- **Pipe:** lo crea la app, nombre `TextFlow.Voice.<pid>.<guid>` nuevo por cada worker y `PipeOptions.CurrentUserOnly`
  en los dos lados. El worker se cierra si el pipe se cierra o si el proceso de TextFlow (`--parent`) desaparece.
- **Job Object** con `KILL_ON_JOB_CLOSE`: si TextFlow muere de golpe, Windows mata el worker (y libera la VRAM).
  Windows da código de salida 0 a los procesos que mata así.
- **Vigilancia:** ping cada 10 s, sin respuesta en 3 s → colgado, se mata. Reinicio tras 0,5 s, doblando con cada caída
  en 2 min hasta 30 s; 5 caídas en 2 min → `Faulted` hasta un nuevo `Start()`. Una petición en curso cuando el worker
  cae falla con `VoiceWorkerUnavailableException`, nunca se queda colgada.
- **Diagnóstico:** `VoiceWorkerStarted`, `VoiceWorkerExited` (motivo, código, tiempo arriba) y `VoiceWorkerFaulted`.
- **Medido** (`TextFlow.Spikes voice-worker 3`, PC de desarrollo): arranque hasta `ready` 93–146 ms, ping 1–3 ms,
  3 muertes → 3 reinicios.
- **Distribución:** la app referencia el proyecto (lo copia junto a `TextFlow.exe` en cada build);
  `publish-release.ps1` lo publica además self-contained en la misma carpeta, con el runtime del paquete
  (el PC de trabajo no tiene .NET instalado).
- **Apagado por defecto:** solo arranca con `"VoiceEnabled": true` en `settings.json` hasta que el dictado sirva (H2).

## Captura del micrófono (V0.2 H1.2, 2026-10-17)

- **NAudio.Wasapi 2.4.0** (MIT) en el worker: `WasapiCapture` en modo compartido pidiendo 16 kHz mono PCM16. Windows
  remuestrea y mezcla a mono por su cuenta (`AUTOCONVERTPCM`): no hay resampler propio. Se descartaron NAudio 3.x
  (reescritura de ago-2026; la 3.2.0 tenía 2 días) y WASAPI a mano por COM (≈ 400 líneas de interop propio).
- **Protocolo v2:** peticiones con `id` y respuesta con el mismo `id` (`ErrorReply` con un código si falla).
  `ListMicrophones`, `StartCapture{micId?}`, `StopCapture` → duración, nivel pico, recortado. Sin `micId` se usa el
  micrófono predeterminado de Windows en ese momento.
- **El audio no sale del worker** ni toca el disco: buffer en memoria de 60 s como máximo (≈ 1,9 MB). Se pone a cero al
  parar mientras nadie lo consuma; en H2 se transcribe primero (ADR-0006).
- **Errores:** sin micrófono, micrófono no encontrado, acceso denegado por la privacidad de Windows, no grabando.
  Cualquier otra excepción de NAudio o del driver responde `Unknown` a esa petición: nunca tumba el worker.
  Si el micrófono se pierde a mitad (desenchufado), `StopCapture` devuelve el audio hasta ese momento con
  `MicrophoneLost`. Un `StartCapture` con otra captura abierta (un arranque que la app dio por perdido) la cierra y
  descarta: el micrófono nunca queda abierto por una respuesta perdida. Las tramas se escriben siempre enteras (sin
  cancelar a mitad), para no desincronizar el pipe.
- **Medido** (PC de desarrollo, micrófono del portátil Intel Smart Sound, `TextFlow.Spikes voice-capture 5`):
  5 s → 5008 ms y 4998 ms capturados (la diferencia con el reloj, −26 a −41 ms, es el arranque del stream). Abrir el
  micrófono: **≈ 110 ms**; la **primera vez** en cada worker **400–570 ms** (Windows inicializa su motor de audio).
- **Para H2:** el micro se abre al empezar el dictado (Windows solo muestra el icono de micrófono mientras graba). Con
  el atajo empezando a 150 ms, el audio arranca unos 260 ms después de pulsar la tecla, y la primera vez casi 0,7 s.
  Opciones: abrir el micro al pulsar la tecla (antes de los 150 ms) y descartarlo si fue un toque, y calentar el motor
  de audio cuando arranca el worker sin abrir el micrófono. Medirlo con la tecla real.
- La elección de micrófono en la configuración llega con la pantalla de voz (H2); el protocolo ya la admite.

## Carga y liberación del modelo (V0.2 H1.3, 2026-10-18)

- **Protocolo v3:** `LoadModel{modelPath, gpuPackPath?}` → `ModelLoaded{runtime, loadMs, warmupMs, wasLoaded}`.
  Errores nuevos: `ModelNotFound`, `ModelLoadFailed`, `NoGpu` (solo cargó el runtime de CPU: turbo en CPU tarda
  23–27 s por frase, así que se rechaza). La carga incluye un **calentamiento** (1 s de silencio) para que el primer
  dictado no pague el arranque de los kernels de CUDA.
- **El worker sigue respondiendo mientras carga:** la carga va en el pool de hilos y responde al terminar; los pings
  y la captura siguen. Dos peticiones a la vez esperan la misma carga. Las tramas se escriben de una en una (lock).
- **Cuándo se carga:** al primer dictado (`VoiceWorkerSupervisor.EnsureModelAsync`), no al arrancar la app. H2 puede
  pedirla al pulsar la tecla, en paralelo con la apertura del micrófono.
- **Liberar = cambiar de worker.** Medido (RTX 2050, base 682 MiB): con el modelo cargado 1 303 MiB; liberando
  `WhisperFactory` dentro del proceso quedan **755 MiB** (el contexto de CUDA, ~70 MiB) y ~710 MB de RAM privada.
  No vuelve a la base, así que tras **30 min sin uso** (`ModelIdleTimeout`; 15 min hasta el 2026-12-18 y 1 h hasta el 2026-12-20) el supervisor cierra el worker con
  `shutdown` y arranca otro limpio al momento, sin modelo. No cuenta como caída (`VoiceWorkerExited` con motivo
  `ModelIdle`). El tiempo cuenta desde la última petición terminada y nunca corre con una petición en curso.
- **Recarga transparente:** una petición que llega mientras el worker se está cambiando (o justo tras `Start()`)
  espera al nuevo en lugar de fallar; el siguiente `EnsureModelAsync` vuelve a cargar.
- **Carga colgada:** sin respuesta en 60 s (`ModelLoadTimeout`) se mata el worker como colgado y se reinicia.
- **Diagnóstico:** `VoiceModelLoaded` (runtime, carga, calentamiento) y `VoiceModelLoadFailed` (código o timeout).
- **Cómo encuentra Whisper.net el paquete GPU** (pendiente de H0.5, probado): `RuntimeOptions.LibraryPath` se toma
  como un *archivo*: Whisper.net busca `runtimes\cuda12\win-x64\` en la carpeta de ese archivo. Y comprueba CUDA
  cargando `cudart64_12` **por nombre**, que Windows no busca en esa carpeta: sin más, cae a CPU en silencio. El worker
  carga antes `cudart64_12.dll` por ruta completa y pone `LibraryPath = <paquete>\whisper.dll`. `cublas64_12` y
  `cublasLt64_12` sí se encuentran junto a `ggml-cuda-whisper.dll`. Por tanto el **zip `voz-gpu-1` lleva todas las
  DLL en `runtimes\cuda12\win-x64\`** (las 5 de Whisper.net + `cudart`, `cublas`, `cublasLt`), más los avisos de
  licencia en la raíz.
- **El runtime se elige una vez por proceso** (la primera carga). Si se instala el paquete GPU con el worker ya
  arrancado (H1.4), hay que cambiar de worker antes de cargar.
- **Medido** (`TextFlow.Spikes voice-model 20`, PC de desarrollo, GPU libre): primera carga **2,6 s** desde el arranque
  del worker (carga 1,6 s con el disco frío + calentamiento 0,6 s); segunda petición 0 ms; liberación a los 21 s de
  inactividad con la VRAM **exactamente en la base** (690 → 1 310 → 690 MiB); recarga **1,2 s** (0,7 + 0,5).
- En el instalador solo va el runtime de CPU de Whisper.net (~2 MB por arquitectura en `runtimes\win-*`).

## Descarga del modelo y del paquete GPU (V0.2 H1.4, 2026-10-18)

- **Paquete `voz-gpu-1` publicado.** `.github/workflows/voz-gpu.yml` se lanza al empujar un tag `voz-gpu-N`. Baja el
  nupkg de NuGet (SHA-512 fijado) y los zips oficiales de NVIDIA (SHA-256 de `redistrib_12.4.1.json`, fijados), y
  monta `textflow-voz-cuda12-1.zip`: las 8 DLL en `runtimes\cuda12\win-x64\`, el EULA de NVIDIA en `licenses\` y
  `THIRD-PARTY-NOTICES.txt` (MIT de Whisper.net y whisper.cpp). Lo publica como prerelease con su `.sha256`.
  Resultado: **644 691 012 B**, SHA-256 `39bdab6453f63eda55ad7315200524815d32757e05d437253198e73db9130687`, fijado
  en `VoiceDownloads`. Un paquete nuevo es otro tag (`voz-gpu-2` → `textflow-voz-cuda12-2.zip`) y otra carpeta
  (`voz\cuda12-2`, `VoiceModelFiles.GpuPackFolder`), así que nunca se confunde con el anterior. El release de un tag
  no se rehace. Desde `voz-gpu-2` el zip es reproducible (fechas fijas, entradas ordenadas, `zip -X`); el de
  `voz-gpu-1` no lo es, por eso su hash fijado manda.
- **`ResumableDownloader`** (Infrastructure): descarga a `.part` junto al destino y reanuda con `Range` tras cada
  corte. Cada reintento pide otra vez la URL original, porque la de la CDN de Hugging Face caduca. Una conexión sin
  bytes en 30 s se da por muerta: aquí la red también se queda colgada, no solo corta.
  - Reintenta con espera creciente (1 s → 30 s) mientras avance; 8 intentos seguidos sin un byte nuevo → `NetworkGaveUp`,
    y lo descargado se conserva para la próxima vez.
  - Un servidor que ignora el `Range`, o un 416, empieza de cero; 404/403 → `Refused`; más bytes de los esperados →
    `SizeMismatch`.
  - Al final comprueba el SHA-256: si no coincide, **borra el archivo y avisa** (`HashMismatch`). Si coincide, lo
    renombra a su sitio. Un archivo que ya está en su sitio se vuelve a verificar (≈ 1 s) y, si es otro (versión
    vieja, copia dañada), se baja de nuevo. Un `.part` más largo que el archivo empieza de cero; un 206 con otro
    rango conserva el `.part` y vuelve a pedir.
  - Los fallos del disco (lleno, archivo bloqueado por el antivirus) salen como `Disk`, no como fallo de red.
- **`VoiceFilesInstaller`:** comprueba el espacio libre antes de empezar (descargas pendientes + paquete
  descomprimido + 200 MB), baja lo que falte, descomprime el zip en `cuda12-1.partial`, comprueba que están las 8 DLL,
  lo renombra a `cuda12-1` y borra el zip. Si algo falla, la siguiente llamada sigue donde se quedó. Una sola
  instalación a la vez (una segunda llamada se rechaza). Borrar y renombrar carpetas se reintenta unos segundos: tras
  descomprimir 1,1 GB, Defender o el indexador aún tienen archivos abiertos. `DeleteAsync()` borra todo lo de voz
  (para "Borrar archivos de voz" en Diagnóstico), empezando por el paquete; antes hay que parar el worker.
- **`NvidiaDriver.CudaVersion()`** pregunta a `nvcuda.dll` solo su versión (`cuDriverGetVersion`, sin `cuInit`, para
  no arrancar CUDA dentro de TextFlow). Con 12.0 o más se ofrece el paquete; si no hay GPU usable, lo dice la carga
  (`NoGpu`). Aquí: CUDA 13.4.
- **Después de instalar**, un worker que ya esté en marcha se cambia por otro (`StopAsync` + `Start`): Whisper.net
  elige el runtime una sola vez por proceso.
- **Medido** en este PC (`TextFlow.Spikes voice-download`): el modelo desde Hugging Face, **cortado a los 25 MB y
  relanzado**, reanudó en 25 MiB y terminó con el hash correcto (355 s, ~1,5 MB/s). Paquete GPU desde la release:
  212 s. Con los archivos descargados, `voice-model` carga en CUDA (1,1 s + calentamiento 0,5 s) y la VRAM vuelve a
  la base al liberar.
- La pantalla de voz (activar el dictado, progreso, aviso de errores) llega con H2/H4.4 y usa este instalador.

## Sesión de dictado (V0.2 H2.1, 2026-12-13)

- **Protocolo v4:** `StopCapture{keepAudio}` y `Transcribe{audioId, prompt?}` → `Transcription{text, audioMs, decodeMs}`.
  Errores nuevos: `NoAudio` (nada guardado con ese id) y `ModelNotLoaded` (sin `LoadModel` antes, o la carga falló).
- **El audio sigue sin salir del worker.** `stop` sin `keepAudio` (cancelar, toque corto) lo pone a cero al momento.
  Con `keepAudio` el worker lo guarda **con el id de ese `stop`** hasta el `Transcribe` que lo nombra, pase lo que
  pase entre medias (otra frase, un toque): las frases no se mezclan ni se pierden por llegar las peticiones en otro
  orden. Como mucho 4 guardadas (`MaxKeptPhrases`); una más borra la más vieja. Tras decodificar se ponen a cero los
  dos arrays (PCM16 y float). Menos de 0,1 s de audio → texto vacío sin pasar por whisper.
- **Toda frase guardada se transcribe**, aunque el usuario la cancele después: es lo que la borra del worker; el
  resultado se descarta.
- **La transcripción no bloquea el pipe:** va al pool como la carga; espera a una carga en curso; las decodificaciones
  van de una en una (whisper no es reentrante) y un cambio de modelo no libera el anterior a mitad de una. Un
  `WhisperProcessor` por proceso, que solo se rehace si cambia el prompt (crearlo reserva el estado en la GPU).
  `TranscribeTimeout` 75 s (cubre esperar una carga en frío); pasado, el worker se mata como colgado.
- **`DictationSession`** (Core, máquina de estados): `BeginAsync` (tecla abajo) captura y **bloquea el destino** (sin
  buscar el caret), pide cargar el modelo y abre el micrófono a la vez; `EndAsync` (soltar) cierra guardando la frase,
  manda `Transcribe` al momento, espera al modelo y a la frase anterior e inserta **solo en el destino capturado**
  con la misma tubería de v0.1 (`ITextInsertionService`, que vuelve a validar el destino).
  - Destino cambiado → `TargetLost` con el texto para ofrecerlo (H2.3); nunca se escribe en otro sitio.
  - **Micrófono:** abrir, parar y cerrar van en una cola, en el orden de las pulsaciones, y solo la frase que abrió el
    micro puede cerrarlo: el cierre tardío de una frase cancelada nunca corta la siguiente. Una frase cancelada antes
    de que llegue su turno no llega a abrirlo.
  - `CancelAsync` (otra tecla, Esc) suelta la frase que graba y las ya soltadas que aún no escriben; una que ya está
    escribiendo termina (medio texto sería peor). `DiscardAsync` (toque < 600 ms) solo la que graba.
  - **Frases solapadas:** se puede volver a pulsar mientras la anterior transcribe; las inserciones salen en el orden
    en que se dijeron. Una segunda pulsación mientras otra frase graba se rechaza.
  - **Silencio** (pico < 0,01, −40 dBFS) → `Empty` sin insertar, aunque whisper invente algo. **Micrófono perdido** a
    mitad de frase → no se escribe; se ofrece lo que se oyó.
  - Worker caído, colgado o que rechaza (sin micro, sin GPU) → `Failed` con el motivo, sin insertar. Si la carga del
    modelo falló, el motivo es el de la carga, no el «sin modelo» de la transcripción.
  - Diagnóstico: `DictationFinished` (proceso destino, estado, motivo, audio, decodificación, total), sin texto. Un
    sumidero de diagnóstico roto o un suscriptor que falla no paran el dictado; `StateChanged` llega en orden.
- Prompt por defecto: el de H0.2 (`DictationVoiceOptions.DefaultPrompt`); editable en H2.4.
- **Medido** con el código del worker (`TextFlow.Spikes voice-transcribe`, corpus de H0.2, misma puntuación que
  `bench.py`): **WER 2,4 % en silencio y 7,8 % con ruido**, decodificación **p50 396 ms / p95 425 ms**; carga 2,6 s +
  calentamiento 0,5 s. Igual que H0.2 (2,4 % / 7,3 %, 0,39 s).

## Inserción del dictado (V0.2 H2.3, 2026-12-14)
- **Misma tubería que las expansiones:** `InsertionCoordinator` (validación del destino, portapapeles con
  restauración, SendInput de respaldo). Envuelto en `SerialInsertionService`, compartido por `ExpansionEngine` y el
  dictado: **una inserción a la vez**, y la validación ocurre dentro del turno, así nunca se queda vieja mientras otra
  inserción pega.
- **Mismo campo, no solo misma ventana.** `ValidateTarget` compara ventana, proceso y HWND con foco, pero las pestañas
  de Chrome y los campos de una página comparten los tres. El dictado pide `InsertionRequest.CheckElement`: justo antes
  de pegar, el coordinador vuelve a leer el foco con UI Automation (`CaptureTargetPatiently`) y lo compara con
  `FieldMatch.MissOf` (la misma regla que los campos de plantilla de H5.2, ahora compartida). Cualquier diferencia,
  incluso que UIA no sepa nombrar el elemento ahora (`ElementUnknown`), cuenta como destino perdido: no confirmar es no
  insertar. Las expansiones no hacen esta consulta (se insertan mientras el usuario escribe).
  Si la captura rápida al pulsar no obtuvo el elemento (Chrome ocupado), la sesión repite una captura paciente
  mientras el usuario habla y, si es el mismo control, la usa. Si aun así no hay elemento y ahora UIA sí nombra uno,
  no se puede confirmar (`ElementUnknownAtCapture`) y el texto se ofrece. Apps Win32 sin elementos UIA: basta el HWND.
  La consulta UIA corre fuera del hilo que llama. Queda una ventana de milisegundos entre la comprobación y el Ctrl+V.
- **Turno acotado:** una frase espera como mucho 10 s a que termine otra inserción; si no, se cancela y se ofrece
  (nunca se escribe tarde).
- **Campos de plantilla abiertos:** escuchan el portapapeles, y los pegados de TextFlow (expansiones y dictado) lo
  escriben. Esas escrituras llevan `ExcludeClipboardContentFromMonitorProcessing` (ClipboardStore) y la ventana de
  campos ahora las ignora. Efecto secundario aceptado: un valor copiado de un gestor de contraseñas (que también lo
  marca) no rellena campos.
- **Texto no insertado → se ofrece** (spec §8, como H5.2): `TargetLost`, y los fallos sin teclas enviadas o con el
  micrófono perdido, ponen el texto en el portapapeles y muestran «No escribí lo que dictaste» junto al puntero, **sin
  quitar el foco** (el usuario puede estar escribiendo en otro sitio) y se oculta sola a los 12 s. Nunca sustituye a
  unos campos de plantilla abiertos o esperando: esa ventana escucha el portapapeles y el dictado caería en un campo;
  entonces no se ofrece (`DictationTextOffered` con `Shown=false`, sin contenido). Si el portapapeles está bloqueado
  por otra app tampoco (sin romper el hilo de UI).
- Limitación conocida: si el usuario ya mantiene la tecla para la frase siguiente mientras se pega la anterior, el
  pegado espera a que suelte los modificadores (≤ 1,5 s) y, si no, falla y se ofrece el texto.


## Indicador (ORB) y sonido «ya puedes hablar» (V0.2 H3.1–H3.2, 2026-12-14)
- **Cuándo aparece:** solo cuando el micrófono **ya está abierto** (`BeginAsync` devolvió true) y la tecla lleva
  250 ms desde el inicio de la grabación (~400 ms desde la pulsación, ADR-0003). Así un Ctrl der + C no hace ruido
  ni enseña nada, y el sonido significa de verdad «habla ya»: la primera apertura del micrófono en un worker tarda
  400–570 ms (H1.2) y lo dicho antes se perdería. Si el micrófono no se abre, no hay sonido; el final lo dice.
- **Sonido:** sintetizado propio (`ChimeSynth.CreateListeningCue`, Mi5 → Si5, 110 ms), más grave y suave que el de
  expansión para no confundirlos; mismo interruptor, volumen y lead-in de dispositivo dormido. El micrófono lo oye:
  riesgo a vigilar en el uso real (si Whisper lo transcribe, descartar el audio de esos 110 ms).
- **Dónde:** píldora **abajo en el centro del área de trabajo** del monitor de la ventana en primer plano, no junto
  al caret como decía el plan: sin consulta UIA en el momento crítico, nunca tapa el texto y no salta. No activable
  (ADR-0008) y **atraviesa los clics** (`WS_EX_LAYERED | WS_EX_TRANSPARENT`, opaca): el caret no se mueve.
- **Estados** (icono + texto, nunca solo color): Escuchando (micrófono, anillo pulsante, segundos) · Escribiendo
  (spinner) · Listo ✓ (0,7 s) · aviso ⓘ «No oí nada», «Está en el portapapeles», «Aquí no se dicta»… (2,5 s) ·
  error ⚠ con la causa («No encuentro el micrófono», «Falta una GPU NVIDIA»…). Un toque, otra tecla o Esc lo ocultan
  al momento. Solo se muestra la frase más reciente. Respeta tema claro/oscuro y «efectos de animación» de Windows.
- `TextFlow.exe --preview-orb[=light|dark]` enseña los estados para revisar el diseño.
- Nivel de micrófono en vivo (H3.2, 2026-12-18): mientras dice «escuchando», la app pide al worker cada 66 ms el pico
  desde la petición anterior (`CaptureLevelRequest`, protocolo 7; `CaptureLevelMeter`). Se pide en vez de emitirse: se
  detiene solo con la frase y reutiliza peticiones y respuestas. Solo cruza un número, y no se registra. Escala
  logarítmica: −40 dB (0,01, el umbral de silencio) deja el orbe casi quieto y −10 dB lo mueve al máximo. Si el nivel
  falla, el orbe respira como antes. Con los efectos de animación de Windows apagados no se ve.
- H3.3 (texto parcial): descartado por el usuario el 2026-12-18; el nivel en vivo ya dice que el micrófono oye.

### Rediseño: orbe + isla (V0.2 H3, 2026-12-14, a propuesta del usuario)
- **Orbe** sin texto, abajo en el centro: esfera de puntos con enlaces tipo neurona, borde luminoso y núcleo oscuro
  (legible en fondos claros y oscuros). El estado lo dice su movimiento y su tinte: escuchando respira (violeta),
  escribiendo gira rápido, listo destella y se encoge (verde); aviso ámbar, error rojo.
- **Isla** al lado del orbe solo para avisos y errores: icono por tipo, título y qué hacer
  («No se encontró un micrófono · Conecta un micrófono y vuelve a intentarlo»). Sin botón de cerrar (decisión del
  usuario): se oculta sola (aviso 4 s, error 6 s), así toda la ventana sigue dejando pasar los clics.
- **Prueba técnica** (`spikes/TextFlow.WinUiSpike orb|ulw`, CPU total de 12 hilos, i5-12450H):
  - WinUI + animaciones del compositor: transparente solo extendiendo el marco de DWM, pero cualquier animación
    redibuja a la frecuencia de la pantalla: ~2,2 % (≈25 % de un núcleo) aunque sea un punto.
  - WinUI con reloj propio a 30 fps: 0,5 %, pero con `WS_EX_LAYERED` (necesario para que los clics la atraviesen)
    la ventana no se pinta sin una animación continua.
  - **Elegido:** ventana Win32 por capas (`UpdateLayeredWindow`) pintada por `OrbRenderer` (aritmética sobre un
    búfer BGRA premultiplicado) a 30 fps y solo mientras se ve: 0,08 % (0,9 % de un núcleo), sin GPU. Transparencia
    por píxel, no se activa, los clics la atraviesan. La isla sigue siendo WinUI (acrílico, ya probado).
- Con los «Efectos de animación» de Windows desactivados, el orbe muestra un fotograma fijo por estado (0 % CPU) y la
  isla aparece sin deslizarse.
- Con la barra de tareas en «ocultar automáticamente» el área de trabajo es toda la pantalla: el orbe sube la altura
  de la barra para no quedar debajo cuando aparece.

## Activación desde Configuración (V0.2 H4.4, primera parte, 2026-12-14)
- Configuración › Dictado: interruptor, barra de progreso con «Cancelar» y estado. Al activarlo: comprueba el driver
  NVIDIA (CUDA 12, fuera del hilo de UI), descarga el modelo y el paquete GPU si faltan (reanudable, con hash) y
  arranca el worker y la tecla; al desactivarlo los para al momento, sin reiniciar. `settings.json VoiceEnabled`
  recuerda la elección; al iniciar, si estaba activado, lo arranca (o sigue la descarga).
- Una operación a la vez (`DictationSetup`): apagar cancela el intento en curso y espera a que termine antes de parar,
  así nada queda arrancado ni se muestra «Listo» tras apagar. `EngineHost` serializa inicio, parada y cierre del
  dictado. Probado con UI Automation: apagar quita el worker, encender lo vuelve a «Listo», 4 cambios seguidos
  terminan coherentes y sin fallos en el registro.
- Un fallo (sin espacio, descarga cortada, paquete dañado, no arranca) deja el interruptor apagado y guardado así;
  volver a activarlo reintenta y la descarga sigue donde quedó.

## Detección de voz y texto dudoso (V0.2 H4.1, 2026-12-15)
Origen: primer día de uso real (39 dictados insertados, 0 errores técnicos), con frases mal entendidas y alguna «en otro
idioma» al hablar rápido. El registro no permitía saber cuáles.

**Medido** (corpus H0.2, 55 grabaciones, mismo modelo y prompt):

| Audio | Silencio | Ruido |
|---|---|---|
| Velocidad normal | 2,4 % | 7,8 % |
| 1,5× | 4,0 % | 9,2 % |
| 1,9× | 11,6 % | 38,8 % |

- **Sin voz, Whisper siempre inventa:** 71 de 71 audios sin voz dieron texto («Sous-titrage…», «Gracias.», islandés) con
  confianza alta (~0,9); su `no_speech` vale siempre 0. Ni la confianza ni el nivel de audio lo detectan.
- **Silero VAD** (whisper.cpp, en CPU, ~10 ms): encuentra voz en las 55 grabaciones, también al 1,5 % de volumen, y solo
  se equivoca en 1 de 83 audios sin voz (ruido de TV).
- **Recortar silencios empeora** (2,4 → 3,8 % dejando 0,5 s de margen) y no es más rápido; 3 s de silencio sin recortar
  no añaden texto inventado. Descartado.
- **La confianza sí delata el habla mal entendida:** por debajo de 0,65, 9 frases de 220 y las 9 con ≥ 30 % de error.
- **Beam search** no mejora de forma clara (2,7 / 7,8 %) y **reutilizar el procesador** no arrastra texto de una frase a
  otra (salida idéntica a uno nuevo por frase). No se cambia nada.

**Decisión**
1. Sin voz detectada no se llama a Whisper: «No oí nada». Si el detector no carga, se dicta sin él (`SpeechMs` nulo).
2. `DictationTextCheck` marca como dudoso: frases inventadas conocidas, otro idioma, bucles y confianza < 0,65. Lo dudoso
   **no se escribe**: se ofrece en el portapapeles como «No te entendí bien» (`DictationStatus.Doubtful`).
3. `DictationFinished` registra `Doubt`, `PeakLevel`, `Words`, `Confidence` y `SpeechMs`. Nunca el texto.
4. El modelo del detector (0,9 MB, MIT) va en el instalador, en `speech\`. No entra en git: la compilación lo baja una
   vez de una revisión fija y comprueba su SHA-256. Protocolo v5.

Pendiente: la mayoría de las frases muy rápidas con errores pasan el umbral (a 1,9× solo se marcan 8 de 55).

## Vocabulario del usuario (V0.2 H2.4, 2026-12-15)
- Configuración › Dictado › «Tus palabras»: lista separada por comas (`DictationWords` en `settings.json`; nulo = las de
  fábrica). Se aplica al siguiente dictado sin reiniciar el worker. Tope de 500 caracteres: Whisper solo lee ~224 tokens.
- De fábrica se agregan **OneView** y **Backoffice** a la lista de H0.2. Con 10 frases de voz sintética, «Backoffice»
  pasa de salir «back office» en 3 de 5 a salir bien siempre. El corpus real no cambia (2,4 / 7,8 %).
- **El orden y las palabras base importan:** solo «Rider, OneView, Backoffice» sube el error a 5,4 / 9,2 %, y poner las
  nuevas delante a 3,2 / 8,3 %. Por eso la pantalla pide agregarlas al final.
- Si el texto no se pudo copiar al portapapeles (campos de plantilla abiertos, portapapeles bloqueado), el orbe lo dice
  en vez de asegurar que está ahí.

## Límite de 60 s con aviso (2026-12-15)
- El worker guarda 60 s por dictado; lo posterior se perdía sin decir nada. Ahora el orbe avisa a los 50 s («Te quedan
  10 segundos») y a los 60 s («Ya no estoy grabando»), y al soltar, si se cortó, «Escribí solo el primer minuto».
  `DictationFinished` registra `Truncated`.
- Si la tecla sigue pulsada a los 70 s (antes 65) el dictado termina solo, por si el hook perdió la tecla soltada. Con Ctrl
  pulsado no se puede pegar: en la prueba del usuario la inserción falló a los 3 s y el texto acabó en el portapapeles.
  Ahora el texto **espera a que se suelte la tecla** (30 s como máximo) y entonces se escribe.

## Recuperación tras suspender o perder la GPU (V0.2 H5.1, 2026-12-16)
- **Problema:** si la GPU se pierde, el worker sigue respondiendo a los pings y reutiliza el modelo roto. Cada dictado
  fallaba hasta la liberación por inactividad (entonces 15 min). Tras 5 caídas, la única salida era apagar y encender el dictado.
- **Al reanudar** (`ResumeNotifier`, `PowerRegisterSuspendResumeNotification` con callback, sin ventana): si el modelo estaba
  cargado se cambia el worker por uno nuevo (`Resumed`). Si hay un dictado en curso, se espera a que termine. El modelo
  no se precarga: el primer dictado paga la carga en frío.
- **Transcripción fallida** (`Unknown`, `ModelNotLoaded`): worker nuevo (`ModelFailed`), o al terminar la
  frase siguiente si ya se estaba dictando. La frase que falló se pierde. No cuenta como caída, porque solo ocurre cuando el usuario dicta.
- **Rendido (`Faulted`):** un dictado nuevo o una reanudación vuelve a intentarlo.
- **Registro:** `SystemResumed` y `VoiceWorkerExited` con `Resumed` o `ModelFailed`.

Prueba real (2026-12-16, S3, 2 h 44 min suspendido con el modelo cargado): worker nuevo listo 1,5 s después del aviso de
reanudación, modelo cargado en 2,6 s y el primer dictado insertado bien. La pérdida de GPU solo está probada con tests.

## Respaldo en CPU (V0.2 H4.2, 2026-12-17)
- **Motor:** Parakeet TDT 0.6b v3 int8 (NVIDIA, CC-BY-4.0, atribuido en Configuración › Acerca de), exportación de
  sherpa-onnx en la revisión `47ae16f`, con sherpa-onnx 1.13.8 dentro del worker (`ParakeetSpeechModels`). Las palabras
  del usuario van como hotwords (`modified_beam_search`, `bpe.vocab` oficial, peso 2,0). Se preparan al cargar: la
  petición de carga lleva el vocabulario (`LoadModelRequest.Prompt`). Si cambian, se crea otro reconocedor (~2 s, una
  vez). El detector de voz (Silero) también va delante. No da probabilidades: `Confidence` es null y no hay aviso
  `LowConfidence`.
- **Elección** (`SpeechEngines`): con paquete GPU, Whisper CUDA primero. Si falla cualquier cosa (sin NVIDIA, VRAM
  ocupada por un juego, driver roto) y la petición trae `CpuModelPath`, pasa a Parakeet. Sin paquete GPU, Parakeet
  directo. La siguiente carga, tras la liberación por inactividad, vuelve a probar la GPU.
- **Modos** (`VoiceModelFiles.For`, `DictationSetup`): sin NVIDIA, solo Parakeet (~671 MB; ya no hay estado
  «necesita NVIDIA»). Con NVIDIA, el selector «Motor de dictado» de Configuración (settings.json `DictationEngine`,
  decisión del usuario del 2026-12-17): «Tarjeta gráfica» (por defecto, Whisper y el paquete GPU), «Tarjeta gráfica, y
  procesador si falla» (además Parakeet) o «Procesador» (solo Parakeet, no ocupa VRAM). Cambiarlo con el dictado
  encendido lo reinicia y descarga lo que falte; los archivos del otro modo se quedan en disco. `VoiceFilesInstaller` descarga lo que nombran los archivos;
  cada archivo de Parakeet tiene su hash fijado y solo recibe su nombre final cuando el hash cuadra.
- **Tarjetas con poca memoria (2026-12-20, decisión del usuario):** mientras no se elija motor (`DictationEngine` null),
  con menos de ~3 GB se usa el procesador (`VoiceModelFiles.DefaultEngine`; la memoria la da `nvml.dll`). En un equipo
  con 2 GB, la primera carga pasó de 55 s y una frase de 3,2 s tardó 4,1 s, contra 0,7 s por el procesador. Si la memoria
  no se puede leer, se usa la tarjeta. Las versiones anteriores guardaban «Gpu» aunque nadie lo eligiera: ahí se respeta.
- **Nativos aislados:** los DLL de sherpa-onnx van en `sherpa\` junto al worker y se cargan por ruta (`SherpaNative`):
  el Windows App SDK trae otro `onnxruntime.dll` que acababa con el mismo nombre junto a TextFlow.exe.
- **Registro:** `DictationFinished.Runtime` y `VoiceModelLoaded.Runtime` valen `Cuda12` o `ParakeetCpu`;
  `VoiceModelLoaded.GpuFailure` dice por qué se dejó la GPU (código, sin contenido). Protocolo v6.
- **Revisión (csharp-reviewer):** el decode de Parakeet es síncrono y corría en el bucle del pipe con el modelo ya
  cargado: ahora va en `Task.Run`. Si `hotwords.txt` no se puede escribir, la frase se decodifica sin vocabulario en
  vez de perderse; una reconstrucción fallida no se reintenta en cada frase. Un fallo al comprobar NVIDIA cuenta como
  «sin NVIDIA». Cambiar el motor con el dictado en error ya no lo enciende.

Medido con el código del worker (`TextFlow.Spikes voice-transcribe … carpeta-parakeet -`, 55 grabaciones, i5-12450H):
WER 4,3 % en silencio y 12,6 % con ruido, igual que el banco de pruebas. Decodificación 0,96 s p50 y 1,18 s p95 por frase
(el banco daba 0,47 s de media sobre el lote). Carga 2,0 s y calentamiento 0,2 s, sin VRAM. Proceso real
(`voice-model … - carpeta-parakeet`): solo CPU y GPU que falla → CPU, ambos con carga, liberación y recarga correctas.
La GPU sigue igual (Cuda12, 621 MiB, vuelve a 0).

**Fallo en v0.1.5 y v0.1.6 (2026-12-18):** el dictado en CPU no funcionaba en ninguna instalación («No se pudo dictar»,
`VoiceModelLoadFailed` con `Unknown`). `dotnet publish` deja fuera de `deps.json` los paquetes con `PrivateAssets="all"`:
`sherpa-onnx.dll` estaba en la carpeta, pero .NET no la cargaba. El build local sí la registra, y por eso las pruebas
pasaban. Arreglo: `Publish="true"` en la referencia. `publish-release.ps1` ejecuta ahora `TextFlow.VoiceWorker.exe --check`
sobre lo publicado, que carga sherpa-onnx y el detector de voz, y se detiene si falla. Sin el runtime de Visual C++, que
whisper necesita y el paquete no trae, Parakeet carga igual, pero sin detector de voz.


## Velocidad del dictado sin cambiar el texto (2026-12-20)

- **Tarjeta despierta mientras se habla:** entre frases la GPU baja a su reloj de reposo (210 MHz) y la frase pagaba la
  subida. Ahora, entre `StartCapture` y `StopCapture`, el worker hace cada segundo una pasada de ~0,1 s sobre silencio
  (`KeepAwakeAsync`, contexto de audio 128, procesador propio creado en el calentamiento). La transcripción sigue siendo
  una sola, al soltar, con el contexto completo. Comparte `_decodeGate`: nunca corre a la vez que una frase.
- **Solo con el equipo enchufado** (`MainsPower`): con batería no se ha medido. Si la pasada falla, no se repite con ese
  modelo y el dictado sigue igual.
- **Cada segundo, por medición** (8 frases, 4 s de habla simulada): nada 735 ms y 53 J; un toque 547 ms y 79 J; cada 2 s
  583 ms y 83 J; **cada 1 s 439 ms y 83 J**; cada 0,5 s 433 ms y 88 J; continuo 396 ms y 156 J.
- **Hilos de Parakeet** (`CpuCores`): uno por núcleo rápido, máximo 6; si todos son iguales y hay 4 o más, uno menos. Los
  núcleos lentos frenan al resto. Medianas (búsqueda voraz): 4 rápidos + 4 lentos, 4 hilos 437 ms y 6 hilos 726; con 2
  rápidos + 4 lentos (simulado con afinidad), 2 hilos 568 ms y 6 hilos 1 257.
- **Descartado por perder precisión:** contexto de audio corto en la frase (WER 2,4 → 6–60 %) y búsqueda voraz en Parakeet
  (4,3 → 6,2 %; con ruido 12,6 → 15 %).

Worker anterior contra el nuevo, por el protocolo real, con las 55 grabaciones (i5-12450H, RTX 2050, enchufado). Tiempo de
soltar a tener el texto, mediana. **Ningún texto distinto**; el pico de VRAM no cambia (877 MiB):

| Caso | Antes | Ahora |
|---|---|---|
| GPU tras 7 s de reposo (14 frases) | 1 486 ms | 433 ms |
| GPU con frases seguidas (55) | 402 ms | 399 ms |
| Procesador (55) | 865 ms | 435 ms |

## Cola de grabación al soltar (2026-12-20)

Tras v0.1.10 el usuario notó peor precisión en frases cortas dichas rápido. Medido: mantener la GPU despierta **no cambia
nada** (55 grabaciones × 4 rondas alternas, textos y confianza idénticos letra por letra). La causa era otra, ya presente:
el micrófono se paraba en el instante de soltar la tecla, y la tecla suele subir con la última sílaba (además, el búfer de
captura aún guarda una fracción de segundo).

Las 55 grabaciones cortadas donde acaba la voz (Whisper GPU): −150 ms WER 6,8 %; −50 ms 5,9 %; justo al final 5,7 %;
**+300 ms 4,5 %** (grabación entera 4,3 %). Los fallos eran la última palabra ("salud" por "saludo", "esta ley" por
"stock"). Decisión: `DictationSession` sigue grabando 300 ms tras soltar (`DefaultReleaseTail`), cancelable con Esc u otra
tecla, que cierran el micrófono sin guardar nada. Coste: +0,3 s hasta el texto.
