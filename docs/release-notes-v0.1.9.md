# TextFlow v0.1.9

Novedades:

- **Variables extra en tus textos**, desde el menú Insertar del editor:
  - `{{tf.saludo}}`: «Buenos días», «Buenas tardes» (desde las 12:00) o «Buenas noches» (desde las 19:00).
  - `{{tf.dia}}` y `{{tf.mes}}`: el día de la semana y el mes.
  - `{{tf.fecha:+3d}}`: la fecha dentro de 3 días, como «21 de diciembre de 2026». También `-1d`, `+2w` (semanas) y
    `+1m` (meses).
- Si una variable extra está mal escrita, o las apagas en **Complementos**, TextFlow no inserta nada y te avisa.
- **El orbe del dictado se mueve con tu voz**: casi quieto en silencio y más agitado cuanto más fuerte hablas. Si no se
  mueve mientras hablas, el micrófono apenas te oye.

Tus textos no cambian, salvo que un campo tuyo empiece por `tf.`: ese prefijo queda reservado para estas variables.
