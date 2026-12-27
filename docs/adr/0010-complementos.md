# ADR-0010 — Complementos: funciones integradas que se encienden y apagan

- Estado: Aceptado (2026-12-16)
- Contexto: hito H6 de [V0.2](../v0.2-plan.md); detalle en [`plugins-plan.md`](../plugins-plan.md)

## Contexto
Las funciones nuevas (pulido del dictado, corrector, variables extra) no le sirven a todo el mundo y alguna puede pesar
mucho. El usuario quiere encenderlas y apagarlas por separado, sin que ninguna ponga en riesgo las expansiones.

## Decisión
1. **Integrados, no instalables.** Un complemento es código C# de TextFlow que implementa `IPlugin`. No se cargan DLL,
   scripts ni nada de terceros: sería ejecutar código ajeno en un proceso que ve el teclado.
2. **Fuera del núcleo.** Un complemento no toca el hook, el destino, el portapapeles ni la inserción.
3. **Fallos aislados.** La interfaz solo habla con los complementos a través de `PluginHost`. Si uno falla al cambiarlo o
   al leer su estado, se registra el tipo de error (`EngineFault`, sin contenido) y los demás siguen.
4. **Estado guardado por clave de texto** en `AppSettings.Plugins`. Si falta una clave, vale el valor por defecto del
   complemento. No es un enum: una clave escrita por otra versión haría fallar la lectura de `settings.json` y, con ella,
   el arranque. Las claves desconocidas se conservan.
5. **El dictado es la excepción.** `DictationPlugin` solo muestra y acciona `DictationSetup`, y su estado sigue en
   `VoiceEnabled`. Los textos salen de un único sitio (`DictationStatusText`).
6. **Lista y pantalla propia** (2026-12-20, pedido por el usuario). Complementos muestra una fila por complemento, con su
   estado; al entrar se ven su interruptor y sus ajustes. Los del dictado salieron de Configuración
   (`DictationSettingsView`). «Mis reglas» está en Pulido y en Corrector: es la misma lista, y cada uno usa una parte.
   Una fila solo enseña el mensaje si hay algo que atender (`PluginState.NeedsAttention`): descarga, fallo o paso pendiente.

## Consecuencias
- El aislamiento cubre excepciones, no bloqueos ni consumo: un motor pesado irá en su propio proceso, como la voz.
- No hay todavía interfaces para transformar texto ni para variables (las de H6.4 son una clase pura), ni apagado automático tras varios fallos. Se
  añadirán cuando un complemento los necesite.

## Pulido del dictado y «Mis reglas» (V0.2 H6.1, 2026-12-16)
- `DictationPolish` (Core, puro): espacios, signos, mayúscula inicial y reglas «cambiar siempre», en ese orden. Las reglas
  van al final para que mande la ortografía del usuario («iView»).
- **No añade ni quita el punto final** (decisión del usuario): se deja el que ponga Whisper, porque a veces se dicta una
  frase entera y otras una palabra dentro de un campo. Tampoco añade «¿» ni «¡»: no se sabe dónde empieza la pregunta.
- Reglas por palabra completa, sin distinguir mayúsculas, la más larga primero y en una sola pasada. Si el reemplazo va
  todo en minúsculas y abre frase, hereda la mayúscula: «Orden lista» → «Pedido lista».
- No se tocan correos, direcciones, nombres con puntos ni números con separadores (3.5, 10:30).
- Se aplica después de `DictationTextCheck`: lo dudoso se ofrece tal como se oyó. Si el pulido falla o deja el texto
  vacío, se escribe el original y se registra solo el tipo de error.
- El límite de 50 ms es por búsqueda (tiempo máximo de la expresión regular), no del conjunto: medir todo con reloj
  descartaría el primer dictado por el arranque en frío.
- **Números y horas en cifras** (2026-12-20, pedido por el usuario; `SpokenNumbers`, Core, puro): Parakeet siempre los
  escribe con palabras y Whisper, a veces. «veinte minutos» → «20 minutos», «las cuatro y media» → «las 4:30», «las
  cinco menos cuarto» → «las 4:45». También completa lo que Whisper deja a medias («las 3 y media»).
  - Se deja como se oyó lo que no es claramente un número: «un», «una», «cada uno», «mil gracias», «un millón». «Uno»
    solo cambia si está solo, junto a otro número o tras «opción», «paso»…
  - Sin separador de miles (pueden ser códigos). Los dígitos dictados uno a uno no se juntan: «3 0 5».
  - Las palabras que forman parte de una regla del usuario no se convierten antes: la regla sigue funcionando.
  - `DictationTextCheck` ya no toma por bucle los números repetidos con palabras («uno, dos, tres, uno, dos, tres…»).
- De las 55 frases de referencia del corpus (H0.2) solo cambian los números.
- `AppSettings.WordRules`: máximo 200 reglas de 80 caracteres por lado. Son contenido del usuario: nunca van al registro.

## Variables extra (V0.2 H6.4, 2026-12-18)
- `{{tf.saludo}}`, `{{tf.dia}}`, `{{tf.mes}}` y `{{tf.fecha}}`, con desplazamiento opcional: `+3d`, `-1d`, `+2w`, `+1m`
  (`ExtraVariables`, Core, puro). El prefijo `tf.` queda reservado: `{{saludo}}` sigue siendo un campo que se pregunta.
- Saludo: «Buenos días» hasta las 12:00, «Buenas tardes» hasta las 19:00 y «Buenas noches» después (horas aprobadas por
  el usuario). De madrugada dice «Buenos días».
- Siempre en español y con la fecha como «21 de diciembre de 2026» (elegido por el usuario), sea cual sea el idioma de Windows. Para otro formato de hoy está
  `{{date:formato}}`.
- **Apagadas, o mal escritas, no se inserta nada**: se comprueba antes de borrar la abreviatura y antes de pedir campos.
  Todo lo que empiece por `tf.` entre llaves cuenta como variable, también lo mal escrito. Se avisa sin quitar el foco, y
  el registro solo guarda el motivo (`VariableUnavailable`).
- Encendidas por defecto: no hacen nada hasta que un texto las usa.

## Corrector (V0.2 H6.3, 2026-12-16)
- LanguageTool 6.8 en un proceso Java aparte, atado a un Job Object. Apagado por defecto. Solo sugiere, y solo en el
  navegador, a través de la extensión oficial (decisión del usuario, [H6.2](../../spikes/corrector/README.md)).
- El supervisor es propio (`CheckerSupervisor`) y no el de la voz: aquel depende de su protocolo por tubería y este solo
  pregunta por HTTP si el servidor responde. Tras 5 fallos en 10 minutos se rinde; si el puerto 8081 está ocupado, lo
  reintenta cada 10 segundos.
- «Sugerir» se escribe en `grammar_custom.xml`; el vocabulario y lo que escriben las reglas, en `spelling_custom.txt`.
  El servidor solo los lee al arrancar: cambiarlos lo reinicia, 2 segundos después del último cambio.
- **Privacidad:** lo que imprime el servidor se lee y se descarta, porque un error podría llevar el texto revisado. Sin
  volcados de memoria. Si falta memoria, el proceso termina y arranca otro.
- **Memoria (2026-12-27, decisión del usuario):** 512 MB por defecto y 768 MB con «Más memoria para el corrector». Medido
  con los cuatro idiomas cargados y tres peticiones a la vez de 2.000 caracteres: 12,4 s por revisión (p50) con 512 MB y
  0,8 s con 768 MB. El proceso usa unos 700 MB y 970 MB, por encima del umbral de 800 MB de H6.2; por eso es opcional.
  El log guarda el código de salida: 3 es falta de memoria; `0x40010004` y `0xC000013A`, un cierre de Windows.
- **Sin `--allow-origin`:** así ninguna página web puede leer las respuestas, que revelarían palabras y reglas del usuario
  (comprobado: sin la opción, el servidor no envía la cabecera CORS).
- **Riesgos aceptados:** otro programa o cuenta de Windows del mismo equipo puede preguntar al servidor, y una página
  maliciosa con DNS rebinding también. Podrían deducir el vocabulario, no leer lo que se escribe.
- Si la extensión no está en «servidor local», envía el texto a internet. TextFlow no puede verlo: la tarjeta lo avisa.
- El paquete se compila desde la etiqueta oficial (`corrector.yml`), porque ya no se publican ZIP estables, y se prueba
  con las frases de H6.2 antes de publicarlo.
- **Puntuación propia** (`PunctuationRules.xml`, pedida por el usuario): saludos, «por favor», «no obstante», y coma o punto
  y coma antes de «pero», «sin embargo», «en cambio» y «así que». Arregla 14 de 14 frases de prueba y avisa en 3 de 2764
  ejemplos correctos de LanguageTool (`spikes/corrector/puntuacion.py`). Las reglas se ajustaron con esas 14 frases: en uso
  real fallará alguna. No cubre listas ni comas que exijan entender la frase, ni el punto final.
- **La tarjeta dice si el servidor ha recibido texto**: es la única forma de notar que la extensión no lo usa. Solo mira
  que llegó una petición, nunca el texto, y no distingue qué navegador la envió.
- **Gramática propia** (`GrammarRules.xml`) y dos exámenes (`spikes/corrector/examen.py`), con las reglas ya puestas:

  | Examen | Avisa en errores de lengua | Avisa en errores de sentido |
  |---|---|---|
  | `examen.tsv`, usado para escribir las reglas | 54 de 55 | 4 de 6 |
  | `examen2.tsv`, frases nuevas que no se usaron para ajustar | 37 de 45 (82 %) | 0 de 5 |

  La cifra que vale es la segunda. Un error de sentido es una palabra correcta en el lugar equivocado («test de
  dictadura», «un cordial salido»): las reglas solo lo ven si se escribe una para ese caso. Avisos propios en ejemplos
  correctos de LanguageTool: 4 de 2764. No ajustar reglas con `examen2.tsv`, o deja de medir.
- **halla/haya/aya y bienes/vienes** (`TF_HAYA`, `TF_HALLA`, `TF_BIENES`, pedidas por el usuario): con las reglas de
  puntuación arreglan 25 de 25 frases (`gramatica.tsv` + `puntuacion.tsv`) y avisan en 1 de 110 frases correctas
  («…dame un momento por favor.», `TF_POR_FAVOR_FINAL`). Se escribieron con esas frases: miden poco.
- **Preguntas sin signos** (`QuestionRules.xml`, pedida por el usuario, 2026-12-18): LanguageTool solo actúa si ya hay un
  «?». Cada regla ofrece la pregunta entera con «¿», «?» y tildes: «Hola, David como estas» → «¿cómo estás?». Con `prio`
  para ganar a las reglas de una sola palabra. Examen con frases nuevas (`examen4.tsv`): arregla 18 de 20 y avisa en 1 de
  20 correctas, escritas como trampa. No ajustar reglas con ese archivo. No cubre las preguntas que solo se distinguen por
  la entonación («Ya llegó el pedido»).
- **Inventario de reglas del español** (pedido por el usuario, 2026-12-18): cinco archivos más, por tema.
  `AgreementRules.xml` (concordancia), `VerbRules.xml` (participios, «-dujo», subjuntivo, perífrasis),
  `ConstructionRules.xml` (queísmo, régimen, redundancias), `ConfusionRules.xml` (has/haz, calló/cayó, tasa/taza,
  grabar/gravar, cocer/coser…) y `SymbolRules.xml` (horas, unidades, números); y más comas en `PunctuationRules.xml`.
  Solo se escribió lo que LanguageTool no veía. Medido con `spikes/corrector/inventario.py`:

  | Frases | Antes: corrige | Ahora: corrige | Avisos en frases correctas |
  |---|---|---|---|
  | `inventario.tsv`, usadas para escribir las reglas | 127 de 210 (antes de quitar 10 dudosas) | 199 de 200 | 2 de 285, los dos de LanguageTool |
  | `inventario_examen.tsv`, reservadas | 67 de 97 | 95 de 97 | 5 de 105, como antes |

  El examen se escribió antes que las reglas, pero lo hizo el mismo autor: en uso real acertará menos. No ajustar reglas
  con él. Otras comprobaciones: 6 avisos en 2749 ejemplos correctos de LanguageTool, ninguno de las reglas nuevas en
  23 000 palabras de la documentación del repositorio, y la misma latencia que antes.
  - **No se corrige a propósito**, porque la norma lo admite: «antes que», «después que», «deber de» con obligación en el
    habla, «talvez», voseo, leísmo de persona, «la mayoría llegaron». Tampoco «a.m.» sin espacio: es ruido.
  - **Fuera del alcance de las reglas**: coherencia, ambigüedad, estilo y palabras correctas en el lugar equivocado.
  - **Límite de LanguageTool**: no revisa la última palabra hasta que la sigue un espacio, un salto o un signo. «La niña
    juegan» sin nada detrás no avisa.
- **Modelo de lengua para errores de sentido: aplazado** (decisión del usuario, 2026-12-17). Ensayo con
  `spikes/corrector/modelo.py` y `sentido.tsv` (20 frases reservadas), umbral fijado para ≤ 1 aviso falso por 100:

  | Modelo | Avisa (exacto) | Avisos falsos | Frase p50 en CPU | Tamaño | Licencia |
  |---|---|---|---|---|---|
  | BSC-LT/MrBERT-es | 10–12 de 20 | 6 de 726 | 65 ms | 601 MB | Apache-2.0 |
  | MrBERT-es en int8 | 7 de 20 | 4 de 726 | 38 ms | ~150 MB | Apache-2.0 |
  | dccuchile BETO | 9 de 20 | 2 de 232 | 50 ms | 440 MB | sin licencia |
  | dccuchile ALBERT | 3–6 de 20 | 2 de 232 | 43 ms | 48 MB | sin licencia |
  | dccuchile DistilBERT | 0 de 20 | 2 de 232 | 278 ms | 269 MB | sin licencia |

  Solo MrBERT-es sirve y se puede distribuir. Integrarlo pide un intermediario delante de LanguageTool (ONNX Runtime en
  .NET), una descarga opcional de ~600 MB y ~700 MB más de RAM: queda como complemento opcional para más adelante.

### Paquete publicado (2026-12-17)
Etiqueta `corrector-1` (run 50155838978, 59 min): `textflow-corrector-lt-1.zip`, 159 387 117 B, SHA-256
`0807c4d2…63417b1044`, 216 MB y 1105 archivos al descomprimir. Fijado en `CheckerDownloads.Pack`. Prueba real en el PC
de desarrollo, quitando antes el paquete hecho a mano: descarga, descompresión y arranque en 150 s; el servidor local
marcó la coma tras «Hola» (`TF_HOLA`), «pruba» y la regla del usuario «orden» → «pedido» (`TEXTFLOW_1`). Las reglas
propias y las del usuario no viajan en el paquete: la app las escribe en él cada vez que arranca el servidor, así que
cambiarlas solo pide una versión nueva de la app (o, las del usuario, guardarlas). Otro paquete (`corrector-2`) solo
hace falta para otra versión de LanguageTool o de Java.

