# TextFlow — Plan de complementos (H6 de V0.2)

- Fecha: 2026-12-15 · Es el hito H6 de [`v0.2-plan.md`](v0.2-plan.md), en lugar de los comandos por voz.
- Revisado el mismo día con el usuario: la primera versión construía mucha base antes de dar algo útil y usaba el corrector de Windows, que no entiende el contexto.

## 1. Qué se quiere

Funciones que el usuario **enciende y apaga** en una sección «Complementos». Apagar una, o que falle, nunca afecta a las expansiones.

| Orden | Complemento | Qué hace | Por defecto |
|---|---|---|---|
| 1 | **Dictado** | El actual, con su tarjeta | Conserva `VoiceEnabled` |
| 2 | **Pulido del dictado** | Espacios, mayúscula inicial, signos y «Mis reglas» | Encendido, sin reglas |
| 3 | **Corrector** | Subraya mientras escribes: contexto, estilo y reglas propias | Apagado; depende de la prueba H6.2 |
| 4 | **Variables extra** | `{{tf.saludo}}`, `{{tf.dia}}`, `{{tf.fecha:+3d}}` | Encendido |

### Decisiones del usuario (2026-12-15)

- Corrector al estilo LanguageTool, gratis y de bajo consumo, con **subrayado al escribir**.
- Cada regla propia es **«sugerir»** («orden» → «pedido») o **«cambiar siempre al dictar»** («one view» → «OneView»).
- Empezar por el pulido del dictado.

**Fuera de V0.2:** comandos y acciones por voz, herramientas sobre el texto seleccionado y corrector de Windows (descartados); acciones rápidas desde la paleta (a V0.4); redacción con LLM local (V0.3); plugins de terceros, SDK y tienda.

## 2. Reglas comunes

1. Módulos internos en C#, publicados con TextFlow. Sin DLL externas ni scripts.
2. Un complemento no toca el hook, el destino, el portapapeles ni la inserción: son del núcleo.
3. El corrector propone y el usuario decide.
4. Nada se ejecuta en el callback del hook ni en cada tecla.
5. Ningún texto sale del equipo ni llega a los logs (ADR-0006). La única red es la descarga del paquete del corrector.
6. Los motores pesados van en un proceso aparte, como la voz.

## 3. Motor del corrector: qué se sabe

- **LanguageTool** es código abierto (LGPL-2.1), funciona en local y trae ~1 640 reglas de español: tildes por contexto (`ESTA_TILDE`), `A_VER_HABER`, concordancia, redundancias y estilo. El corrector de Windows no cubre el contexto.
- Admite reglas propias: [`grammar_custom.xml`](https://dev.languagetool.org/tips-and-tricks) (desde 6.0) o `replace_custom.txt`, que existe en el módulo `es`.
- **Su extensión de navegador puede usar un servidor local** en `localhost:8081` ([ejemplo](https://github.com/RemiAsselin42/language-tool), [guía](https://davidebove.com/blog/using-languagetool-for-perfect-grammar/)). Eso daría el subrayado en Chrome y Firefox sin programarlo. Las fuentes no coinciden sobre si esa opción sigue siendo gratuita: **hay que comprobarlo**.
- **Consumo:** sin cifra oficial para español. Las guías hablan de ~700 MB–1 GB ([Railway](https://railway.com/deploy/languagetool-3)). Los n-gramas de español ocupan ~3 GB en disco ([AUR](https://aur.archlinux.org/packages/languagetool-ngrams-es)): no se usan.
- Necesita Java, que no está instalado: habría que incluir un runtime recortado. Una [guía](https://www.qwe.edu.pl/ai-tools/self-host-languagetool-open-source-grammarly/) dice que ya no publican ZIP tras la 6.6; el paquete lo construiríamos nosotros.
- **Descartados:** LLM local (no cabe junto a Whisper en 4 GB de VRAM y no encontré datos fiables en español), Harper (orientado a inglés) y nlprule (sin actividad desde 2023).

## 4. Pasos

Antes: revisar el log del turno y H5.1 (suspender y reanudar). Cada paso acaba con build Release sin avisos, tests en verde, prueba del usuario, commit y `graphify update .`. No adelantar pasos.

### H6.0 — Base mínima y página «Complementos»
- `AppSettings.Plugins` (claves de texto, ausente = valor por defecto), página con una tarjeta por complemento y aislamiento: si uno falla, se registra solo el tipo de error y el resto sigue.
- Tarjeta **Dictado** que delega en `DictationSetup`; `VoiceEnabled` sigue siendo la única fuente de verdad.
- **Sin** `ITextTransform`, `IVariableProvider` ni contador de 3 fallos: se añaden cuando algo los necesite.
- ADR-0010 con estas decisiones.

### H6.1 — Pulido del dictado y «Mis reglas»
- `WordRule(From, To, Mode)`, con `Mode` = `Suggest` | `AlwaysWhenDictating`, en `AppSettings`; editor en Complementos.
- `DictationPolish` (Core, puro): espacios, mayúscula inicial, signos y reglas `AlwaysWhenDictating`. Palabra completa, sin distinguir mayúsculas, la frase más larga primero, una pasada. No toca números, correos ni URL.
- Enganche en `DictationSession.ProcessAsync`, después de `DictationTextCheck` y antes de `WaitForKeyReleaseAsync`. Si falla, tarda más de 50 ms o queda vacío, se usa el texto original.
- Las reglas `Suggest` se guardan ya, con el aviso de que se usan cuando exista el corrector.

### H6.2 — Prueba del corrector (decide si se construye)
En `spikes/`, sin tocar la app. Medir:
1. LanguageTool local solo con español: RAM en reposo y en uso con `-Xmx` limitado, CPU, arranque, latencia por párrafo y tamaño del paquete.
2. Acierto con 30–40 frases de trabajo inventadas o anonimizadas: «esta/está», «haver/a ver», concordancia, y falsos avisos con Rider, OneView y Backoffice.
3. Regla propia «orden» → «pedido».
4. Extensión oficial en Chrome y Firefox contra el servidor local: gratis, sin cuenta y sin enviar texto fuera (comprobado en la pestaña de red).
5. El usuario confirma que el PC del trabajo permite instalar la extensión.

**Umbrales propuestos:** ≤ 800 MB de RAM, < 1 % de CPU en reposo, < 500 ms por párrafo y casi sin falsos avisos.

| Resultado | Qué se hace |
|---|---|
| Motor y extensión cumplen | H6.3 con la extensión |
| Motor cumple, extensión no | Parar y decidir: subrayado propio sobre UI Automation o ventana con atajo |
| Motor no cumple | Parar y replantear |

El subrayado propio **no** se aprueba aquí: exige leer el campo de otras apps, dibujar encima y seguir el scroll. Ya vimos páginas del trabajo que no respondían en 150 ms.

### H6.3 — Corrector (solo si H6.2 lo aprueba)
- TextFlow descarga (con `ResumableDownloader` y hash fijo), arranca, vigila y apaga el servidor. Paquete construido por GitHub Actions, como `voz-gpu-1`, con las licencias. Lleva español, inglés, catalán y portugués y arranca con `-Xmx512m` ([por qué](../spikes/corrector/README.md#paquete-recortado-recortepy-2026-12-16)).
- Proceso aparte atado a un Job Object, como el worker de voz; escucha solo en `localhost`. Apagado por defecto; si el puerto 8081 está ocupado, avisa.
- «Mis reglas» `Suggest` y las palabras de `DictationVocabulary` se convierten en reglas del servidor; al cambiarlas se reinicia.
- La tarjeta muestra estado, memoria y cómo configurar la extensión.
- Ningún texto en logs: revisar también la salida del servidor. Revisión de seguridad antes de publicar.

### H6.4 — Variables extra

- **Problema a evitar:** hoy `{{saludo}}` es un campo que rellena el usuario. Convertirlo en variable cambiaría snippets existentes sin avisar. Por eso las nuevas llevan el prefijo **`tf.`**
- El parser crea siempre `PluginVariableSegment` para `tf.*`, esté o no encendido el plugin. `IsValidFieldName` rechaza ese prefijo.
- Si el plugin está apagado o la variable no existe, **no se inserta** y se avisa. Nunca queda `{{tf.…}}` en el texto ni se abre el formulario de campos. La comprobación va antes de borrar la abreviatura.
- Variables iniciales: `tf.saludo` (buenos días, tardes o noches), `tf.dia`, `tf.mes` y `tf.fecha:+3d` (también `-1d`, `+2w`, `+1m`).
- Añadirlas a la leyenda del editor.

## 5. Riesgos

| Riesgo | Mitigación |
|---|---|
| El corrector consume demasiado | Umbrales medidos en H6.2; apagado por defecto |
| La extensión deja de admitir servidor local gratis | Se comprueba antes de construir; si no, parar y decidir |
| El PC del trabajo no permite extensiones | Lo confirma el usuario en H6.2 |
| Una regla cambia lo que no debe («en orden» → «en pedido») | Modo «sugerir» por regla; palabra completa |
| Romper el dictado al envolverlo | Adaptador sin lógica nueva; sus tests no se modifican |
| Romper snippets existentes | Prefijo reservado `tf.` |

## 6. Archivos clave

- `src/TextFlow.App/AppSettings.cs`, `MainWindow.xaml`, `App.xaml.cs` (789 líneas: lo nuevo va en `App/Plugins/`)
- `src/TextFlow.Core/Dictation/DictationSession.cs`; nuevo `DictationPolish.cs`
- Reutilizar: `DictationSetup`, `DictationVocabulary`, `ResumableDownloader`, `VoiceFilesInstaller` y el patrón de `VoiceWorkerSupervisor`

Claves de `AppSettings.Plugins` como texto, no enum: una clave desconocida de otra versión haría fallar la lectura de `settings.json` y, con ella, el arranque.

## 7. Verificación

- **H6.0–H6.1:** TDD con cobertura ≥ 80 % en lo nuevo, `dotnet build -c Release` sin avisos, tests en verde (incluido `DiagnosticPrivacyTests`) y un `settings.json` antiguo que carga igual. Manual: dictar «one view» escribe «OneView»; dictar «orden» no cambia; con el pulido apagado, el texto sale como hoy.
- **H6.2:** informe con las cifras frente a los umbrales, y decisión del usuario.
- **H6.4:** fin de mes, año bisiesto, complemento apagado y snippets existentes intactos.

## 8. Si se retoma la sustitución del texto seleccionado

Se descartó con las herramientas de texto. El primer diseño tenía tres fallos que habría que resolver:

- `UiaFocusedControlInspector.ReadSelection` corta a 100 000 caracteres sin avisar: al sustituir se perdería el resto.
- No distingue «nada seleccionado» de «esta app no deja leerlo».
- Pegar texto plano puede quitar el formato en Word y Outlook.
