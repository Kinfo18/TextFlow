# TextFlow v0.2.0

La versión del dictado: hablas y TextFlow escribe donde estabas, sin enviar tu voz a internet. Reúne lo publicado desde la v0.1.0 y añade mejoras de privacidad, accesibilidad y uso.

## Nuevo desde la v0.1.12

**Privacidad**

- **Si TextFlow falla, Windows ya no guarda una copia de su memoria**, que podía incluir texto tuyo. Las versiones anteriores sí podían dejarla en `%LOCALAPPDATA%\CrashDumps`: si ves ahí archivos que empiezan por `TextFlow`, puedes borrarlos.
- El registro técnico dice ahora en qué parte del programa ocurrió un error y cuánto tarda en escribirse un dictado. Sigue sin contener lo que escribes ni lo que dictas.

**Arreglos**

- **Formulario de campos:** pulsar `Enter` sobre «Cancelar» insertaba el texto. Ahora cancela.
- **Editor de snippets:** con la ventana estrecha, un error al guardar dejaba el editor en blanco. Ahora el mensaje sale encima de los botones, y la página cabe entera en la ventana más pequeña.
- **Colores:** con Windows en oscuro y TextFlow en claro, los verdes de Inicio y Diagnóstico casi no se leían.
- Apagar Windows con TextFlow abierto ya no aparece en el registro como un fallo del dictado.

**Accesibilidad**

- **Narrador:** la ventana principal, la paleta, el formulario de campos y el menú de abreviaturas envían a Narrador lo que cambia, como la opción elegida o un error al guardar.
- **Teclado:** se puede recorrer cada página con `Tab`, sin paradas vacías.
- **Contraste:** los textos grises y los números del menú se leen mejor. El menú y el formulario respetan el contraste alto de Windows.

## Qué trae la v0.2 respecto a la v0.1.0

- **Dictado por voz.** Mantén `Ctrl` derecho, habla y suelta. Funciona con tarjeta NVIDIA o solo con el procesador, pone números y horas en cifras y, si no te entendió bien, te avisa en vez de escribir algo inventado.
- **Corrector para Chrome y Firefox**, con la extensión LanguageTool conectada a un servidor en tu propio equipo. Si se queda corto, puedes darle más memoria.
- **Tus reglas:** palabras que se cambian siempre al dictar o que el corrector te sugiere.
- **Variables extra** en tus textos: saludo según la hora, día, mes y fechas como «dentro de 3 días».
- **Complementos:** enciende solo lo que uses. Si uno falla, tus abreviaturas siguen funcionando.
- **Duplicar, copiar y pegar comandos** en la biblioteca.

## Instalar o actualizar

- **Si ya tienes TextFlow,** se actualiza solo y te avisa en la bandeja. Tus textos y ajustes se conservan.
- **Si es la primera vez,** descarga `TextFlowApp-win-Setup.exe` y sigue la [guía para probadores](https://github.com/Kinfo18/TextFlow/blob/main/docs/guia-probadores.md). Necesitas Windows 11 24H2 o posterior.

## Limitaciones conocidas

- El instalador no está firmado: Windows puede pedir confirmación la primera vez.
- No escribe en programas abiertos como administrador ni en terminales.
- Cada dictado dura 60 segundos como máximo, y el primero tarda unos segundos más.
- El texto con formato de aText se importa sin formato.
- **Corrector:** la extensión de LanguageTool debe estar en «Servidor local». Si no, es ella la que envía el texto a internet.
