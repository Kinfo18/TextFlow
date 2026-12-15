# TextFlow v0.1.2

## Novedades

- **Dictado por voz (primera versión).** Mantén **Ctrl derecho** y habla; al soltarlo, TextFlow escribe lo que dijiste en el campo donde estabas.
  - Se activa en **Configuración › Dictado**. La primera vez descarga el modelo de voz y el motor para tu GPU (unos 1,2 GB, una sola vez). Si la descarga se corta, sigue donde se quedó.
  - Necesita una tarjeta **NVIDIA** con el driver actualizado. Todo se procesa en tu equipo: el audio no sale de él y no se guarda.
  - Solo escribe en el campo donde empezaste a hablar. Si cambiaste de ventana o de campo, no escribe nada y te ofrece el texto.
  - Los atajos con Ctrl derecho (Ctrl+C, Ctrl+V…) siguen funcionando: el dictado solo empieza si mantienes la tecla.
  - Pulsa **Esc** mientras hablas para cancelar.
- **Orbe de dictado.** Al mantener la tecla suena un aviso corto y aparece un orbe abajo en el centro de la pantalla: respira mientras escucha, gira mientras escribe y destella en verde al terminar. Si algo falla o no se escribió nada, se abre a su lado un aviso con qué hacer. No te quita el foco ni tapa los clics.

## Actualizar

TextFlow se actualiza solo y avisa en la bandeja. También puedes buscar la actualización en Configuración → Acerca de TextFlow.
