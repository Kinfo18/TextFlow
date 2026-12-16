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
   `VoiceEnabled`. Así Configuración y Complementos no pueden contradecirse, y los textos salen de un único sitio
   (`DictationStatusText`).

## Consecuencias
- El aislamiento cubre excepciones, no bloqueos ni consumo: un motor pesado irá en su propio proceso, como la voz.
- No hay todavía interfaces para transformar texto ni para variables, ni apagado automático tras varios fallos. Se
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
- Las 55 frases de referencia del corpus (H0.2) salen idénticas.
- `AppSettings.WordRules`: máximo 200 reglas de 80 caracteres por lado. Son contenido del usuario: nunca van al registro.
