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
- `AppSettings.Plugins` queda vacío hasta el primer complemento que no sea el dictado (H6.1).
