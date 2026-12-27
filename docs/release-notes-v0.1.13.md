# TextFlow v0.1.13

Novedades:

- **Más memoria para el corrector.** En Complementos › Corrector hay un interruptor nuevo, apagado por defecto. Actívalo
  si el corrector tarda en revisar o se detiene, sobre todo con textos largos o en varios idiomas. Usa unos 970 MB de
  memoria en vez de 700.

Privacidad:

- **Si TextFlow falla, Windows ya no guarda una copia de su memoria**, que podía incluir texto tuyo. Las versiones
  anteriores sí podían dejarla en `%LOCALAPPDATA%\CrashDumps`: si ves ahí archivos que empiezan por `TextFlow`, puedes
  borrarlos.
- El registro técnico dice ahora en qué parte del programa ocurrió un error, cuánto tarda en escribirse un dictado y con
  qué código se cerró el corrector. Sigue sin contener lo que escribes ni lo que dictas.

Arreglos:

- **Formulario de campos:** pulsar `Enter` sobre «Cancelar» insertaba el texto. Ahora cancela.
- **Editor de snippets:** con la ventana estrecha, un error al guardar dejaba el editor en blanco y algunos botones
  salían cortados.
- **Colores:** con Windows en oscuro y TextFlow en claro, los verdes de Inicio y Diagnóstico casi no se leían.
- Apagar Windows con TextFlow abierto ya no aparece en el registro como un fallo del dictado o del corrector.

Accesibilidad:

- **Narrador:** la ventana principal, la paleta, el formulario de campos y el menú de abreviaturas envían a Narrador lo
  que cambia, como la opción elegida o un error al guardar.
- **Teclado:** se puede recorrer cada página con `Tab`, sin paradas vacías.
- **Contraste:** los textos grises y los números del menú se leen mejor. El menú y el formulario respetan el contraste
  alto de Windows.
