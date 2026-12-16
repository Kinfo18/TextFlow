# H6.2 — Prueba de LanguageTool en local (2026-12-16)

**Estado: el motor cumple y la extensión funciona en Chrome y Firefox.** Umbrales: [plugins-plan.md](../../docs/plugins-plan.md).

LanguageTool 6.9-SNAPSHOT (`LanguageTool-20261216-snapshot.zip`, 262 MB, SHA-256
`b8896d2ae39dee626b000852c08d803233317c0c93db39a46aafbdafc8e810fa`) y Temurin JRE 21.0.13.1 (49 MB), sin instalar nada en
Windows. Equipo de casa; falta el del trabajo. Para publicar habrá que fijar una versión: los snapshots cambian a diario.

## Consumo (`bench.py`, `-Xmx` de 256, 384, 512 y 768 MB)
| Medida | Resultado | Umbral |
|---|---|---|
| Memoria en uso | 312–319 MB | ≤ 800 MB |
| CPU en reposo (45 s) | 0–0,24 % de un núcleo | < 1 % |
| Párrafo, mediana / p95 | 24–32 ms / 49–70 ms | < 500 ms |
| Frase, mediana / p95 | 26–28 ms / 40–48 ms | — |
| Arranque | 1,6 s, más 1,8–2 s en la primera revisión | — |
| Disco sin recortar | 405 MB + 146 MB de Java | — |

Estas cifras son solo con español. Con detección automática hacen falta 512 MB (ver «Paquete recortado»). Escucha solo en `127.0.0.1` y su registro no contiene el texto revisado
(sin `--verbose`).

## Paquete recortado (`recorte.py`, 2026-12-16)
| Idiomas | Disco | ZIP | Avisos distintos del completo | Texto en inglés con `language=auto` |
|---|---|---|---|---|
| Todos | 420 MB | 262 MB | — | Lo detecta: 0 avisos si está bien |
| es, ca, pt | 129 MB | 99 MB | 0/100 | Lo toma por catalán o español: 9 y 13 avisos |
| **es, en, ca, pt** | 157 MB | 115 MB | 0/100 | Lo detecta, igual que el completo |

- **Solo español no arranca:** el detector de idioma (`CommonWordsDetector`) exige también catalán y portugués.
- **Conviene dejar el inglés** (16 MB más de descarga): sin él, los textos en inglés salen llenos de avisos falsos.
- Recortar no cambió ningún aviso en las 100 frases: ni mejora ni empeora el acierto en español.
- **Con 256 MB no basta:** tras español e inglés, un texto en portugués agotó la memoria y la petición quedó sin respuesta, también
  en el paquete completo. Con 512 MB respondió siempre, con 542–654 MB en uso (umbral: 800 MB).
- Las peticiones `auto` imitan a la extensión; sus parámetros exactos no se capturaron.
- Java no se recortó: hace falta un JDK (`jlink`). Sin recortarlo, la descarga sería de unos 164 MB.

## Acierto (`ajuste.py`, `frases.tsv` y corpus del dictado)
| | De fábrica | Con vocabulario | Y sin `DIACRITICS_OTHERS` |
|---|---|---|---|
| Frases con error detectadas | 25/30 | 25/30 | 25/30 |
| Corrección entre las 5 primeras sugerencias | 22/30 | 22/30 | 22/30 |
| Frases correctas con aviso falso | 8/70 | 2/70 | 0/70 |

- `DIACRITICS_OTHERS` propone «Válida los datos». El 0/70 está ajustado con estas mismas frases: en uso real habrá alguno.
- Vocabulario: `resource/es/hunspell/spelling_custom.txt`. «Mis reglas»: `rules/es/grammar_custom.xml` (17/17 con
  «orden»). `replace_custom.txt` no sirve: no marcó «orden» en ninguna de las 17 frases.
- No detecta: «Esta es una ensayo», «se le fue cancelado la orden», «Dime que pasó», «Ahí tres pedidos», «Las órdenes quedó».

## Corregir el dictado sin preguntar
Aplicando solo avisos con una única sugerencia: arregla 12 de 30, cambia mal 3 que ya tenían error («Haver si» → «Haver sí») y,
sin la regla ruidosa, no estropea ninguna de las 70 correctas. **Las dos frases reales que lo motivaron no las arregla**, tampoco
en modo exigente (`level=picky`). Recomendación: no hacerlo automático; incluir el artículo en la regla («una prueba» → «un ensayo»).

## Extensión en Chrome (11.5.0, 2026-12-16, probada por el usuario)
- Con «servidor local» (`localhost:8081`, servidor con `--allow-origin`) subraya y corrige; respeta el vocabulario y la regla propia.
- Primera tanda: 18 revisiones, 19–104 ms. Detecta el idioma sola (`es[auto]`).
- Red: en la captura del service worker, las 4 peticiones van a `localhost:8081`, sin cookies; ninguna a otro dominio. El usuario
  también vio solo `localhost`. Es una captura corta: no descarta envíos en otros momentos (inicio, ajustes, actualización).

- Cuenta: la ofrece al instalarla, pero se puede omitir. Con el servidor local no pidió ni cuenta ni pago.
- El PC del trabajo permite instalar la extensión (confirmado por el usuario). Falta medir allí el servidor.

- Firefox (11.3.1): probada por el usuario; 10 revisiones llegaron al servidor local, 10–33 ms, de 2 avisos a 0. No se capturó su red.

- Texto dictado con TextFlow en el navegador: la extensión también lo revisa. Con la regla «prueba» → «test» marcó
  «Esta es una test» y propuso «un test» (probado por el usuario).

## Decisión del usuario (2026-12-16)
- El dictado se queda como está (pulido y reglas «Cambiar siempre»); LanguageTool no lo modifica.
- El corrector solo sugiere, y basta con que funcione en el navegador.

## Pendiente para H6.3
- Medir en el PC del trabajo, fijar versión, construir el paquete con es, en, ca y pt, recortar Java y arrancar con `-Xmx512m`.
