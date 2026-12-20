# TextFlow v0.1.11

Novedades:

- **El dictado ya no pierde la última palabra.** El micrófono sigue grabando 0,3 s después de soltar la tecla, porque
  la tecla suele subir con la última sílaba. Medido con 55 grabaciones: los errores bajan del 5,7 % al 4,5 %, casi lo
  mismo que con la grabación entera. El texto tarda esos 0,3 s más en aparecer.
- Si pulsas Esc u otra tecla en ese momento, la frase se cancela sin guardar el audio.
