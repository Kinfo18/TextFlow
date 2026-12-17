# TextFlow v0.1.5

## Novedades

- **Dictado sin tarjeta NVIDIA.** En un equipo sin tarjeta NVIDIA, el dictado ya funciona con el procesador. Al activarlo se descarga una sola vez el modelo de voz (unos 671 MB). Es algo más lento (cerca de 1 segundo por frase) y algo menos preciso que con la tarjeta.
- **Elige el motor de dictado.** Si el equipo tiene tarjeta NVIDIA, en **Configuración › Dictado** puedes elegir:
  - **Tarjeta gráfica** (como hasta ahora): lo más rápido y preciso.
  - **Tarjeta gráfica, y procesador si falla**: si la tarjeta está ocupada (por ejemplo, con un juego) o falla, dicta con el procesador en vez de fallar.
  - **Procesador**: no ocupa la tarjeta.

  Las dos últimas opciones descargan unos 671 MB más una sola vez. Cambiar de opción con el dictado encendido lo reinicia solo.
- **Complementos.** Una página nueva reúne las funciones que puedes encender o apagar una a una, empezando por el dictado.
- **Pulido del dictado.** Arregla espacios, signos y la mayúscula inicial del texto dictado. Viene encendido y puedes apagarlo en Complementos.
- **Mis reglas.** En Complementos puedes decir qué palabra cambiar por otra al dictar, por ejemplo «one view» por «OneView».

## Correcciones

- Después de suspender el equipo, o si la tarjeta deja de responder, el dictado vuelve a funcionar desde el siguiente intento. Antes podía fallar hasta 15 minutos.

## Diagnóstico

- El registro dice qué motor oyó cada dictado (tarjeta o procesador) y, si se pasó al procesador, por qué. Nunca guarda lo que dictaste.

## Créditos

- El dictado por procesador usa el modelo Parakeet TDT 0.6B v3 de NVIDIA (licencia CC BY 4.0), en la versión para sherpa-onnx.

## Actualizar

TextFlow se actualiza solo y avisa en la bandeja. También puedes buscar la actualización en Configuración → Acerca de TextFlow. Si ya usabas el dictado con la tarjeta, no hace falta volver a descargar nada.
