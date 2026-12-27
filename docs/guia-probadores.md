# Guía para probadores de TextFlow

Gracias por probar TextFlow. Esta guía te lleva de la instalación al primer uso en unos 15 minutos, y explica qué mirar durante la semana y cómo contarnos los fallos.

> **Usa la v0.2.0 o posterior.** Las versiones anteriores no están pensadas para esta prueba. La tuya aparece arriba, junto al nombre de la ventana.

## Antes de empezar

- Necesitas **Windows 11 24H2 o posterior**. No hace falta ser administrador.
- Si el equipo es de tu empresa, pregunta antes si puedes instalar programas.
- **No trabajes solo con TextFlow los primeros días:** ten a mano tus textos importantes en otro sitio.

## 1. Instalar

1. Descarga `TextFlowApp-win-Setup.exe` de la [última versión](https://github.com/Kinfo18/TextFlow/releases/latest). No lo descargues de otro sitio.
2. Ábrelo. Si Windows muestra «Windows protegió su PC», es porque el instalador todavía no está firmado: pulsa **Más información** y luego **Ejecutar de todas formas**.
3. TextFlow se queda en la bandeja, junto al reloj. Cerrar la ventana no lo apaga; para eso, clic derecho en su icono y **Salir**.

TextFlow arranca con Windows. Si no lo quieres, apágalo en **Configuración › Iniciar con Windows**.

## 2. Tu primera abreviatura

1. En **Snippets**, elige **Biblioteca** en el árbol de la izquierda y pulsa **Nuevo**.
2. En **Abreviaturas**, escribe `;hola`. En **Texto que se inserta**, escribe `Hola, gracias por escribirnos.`
3. Pulsa **Guardar**.
4. Abre el Bloc de notas y escribe `;hola`. Debe aparecer el texto completo.

Empieza tus abreviaturas con un signo, como `;`, para que no salten al escribir palabras normales.

Si vienes de aText, usa **Inicio › Más › Importar desde aText…**.

## 3. Prueba esto

No hace falta probarlo todo. Lo más útil es que lo uses en **tus** programas de cada día.

| Prueba | Cómo | Debe pasar |
|---|---|---|
| Expandir | Escribe una abreviatura en el navegador, el correo y un chat | Sale el texto completo, en el sitio correcto |
| Paleta | `Ctrl` + `Shift` + `Alt` + `Espacio`, busca un comando y pulsa `Enter` | Se inserta donde estabas |
| Campos | Pon `{{cliente}}` dentro de un texto y expándelo | Pide el dato y lo coloca |
| Portapapeles | Copia algo, expande una abreviatura y pega | Se pega lo que habías copiado |
| Pausar | `Ctrl` + `Shift` + `Alt` + `P` | Las abreviaturas dejan de expandirse hasta que lo repitas |

### Dictado por voz (opcional)

1. Actívalo en **Complementos › Dictado por voz**. La descarga es de unos 671 MB con procesador, o 1,2 GB con tarjeta NVIDIA.
2. Haz clic donde quieras escribir, **mantén `Ctrl` derecho**, habla y suelta. `Esc` cancela.
3. Cada dictado dura 60 segundos como máximo.

El primer dictado tarda unos segundos más, porque carga el modelo. Si tu teclado no tiene `Ctrl` derecho, elige otra tecla en esa misma pantalla.

### Corrector (opcional)

1. Actívalo en **Complementos › Corrector** (unos 160 MB).
2. Instala la extensión [LanguageTool](https://languagetool.org/) en Chrome o Firefox.
3. En los ajustes de la extensión, elige **«Servidor local»**. **Sin este paso, la extensión envía lo que escribes a internet.**
4. Si tarda en revisar o se detiene, activa **Más memoria para el corrector** en esa misma pantalla (usa unos 970 MB en vez de 700).

## 4. Tu privacidad

- Lo que escribes y dictas se procesa en tu equipo. El audio no se guarda.
- TextFlow usa internet solo para buscar actualizaciones y descargar los modelos. **No envía nada sobre tu uso.**
- Guarda un registro técnico en tu equipo, que se borra a los 7 días. Contiene **horas, tiempos, cantidades, errores y nombres de programas** (por ejemplo, `chrome.exe`). No contiene tus textos, tus abreviaturas ni lo que dictas.
- El registro sale de tu equipo solo si tú lo envías. Es texto: puedes abrirlo y leerlo antes.
- No escribe en campos de contraseña. Tampoco actúa en los gestores de contraseñas más conocidos; añade otros programas en **Configuración › Exclusiones por aplicación**.

## 5. Cómo contar un fallo

Anótalo en el momento, porque la hora ayuda a encontrarlo. Copia esto y rellénalo:

```text
Versión de TextFlow:
Día y hora aproximada:
Programa donde pasó:
Qué hacía:
Qué esperaba:
Qué pasó:
¿Se repite? (siempre / a veces / una vez):
```

Para adjuntar el registro:

1. Abre **Diagnóstico › Abrir carpeta de registros**.
2. Busca el archivo del día del fallo: `textflow-20270115.jsonl` es el del 15 de enero de 2027.
3. Envíalo **en privado** a la persona que te invitó a probar TextFlow.

**No lo subas a GitHub:** el proyecto es público y cualquiera vería a qué horas usas cada programa. En las capturas de pantalla, tapa los datos de clientes.

Avisa cuanto antes, sin esperar al final de la semana, si TextFlow:

- escribe en una ventana o una conversación equivocada;
- pierde o cambia tus textos;
- escribe en un campo de contraseña;
- no te deja usar el teclado con normalidad.

Si algo así ocurre, usa **Salir** en el icono de la bandeja.

## 6. Al terminar la semana

Responde en pocas palabras:

1. ¿Qué has usado más?
2. ¿Qué has dejado de usar, y por qué?
3. ¿En qué programas falló?
4. Si dictaste, ¿qué palabras entendía mal?
5. ¿Qué parte de esta guía o de la app no se entendía?
6. ¿Seguirías usándolo?

Añade también si tu equipo tiene tarjeta NVIDIA y cuánta memoria RAM.

## Lo que ya sabemos

- No escribe en programas abiertos como administrador.
- No actúa en las terminales (PowerShell, Símbolo del sistema, Windows Terminal), por seguridad.
- El texto con formato de aText se importa sin formato.
- Si una abreviatura es el principio de otra (`dir1` y `dir12`), la corta espera 0,6 segundos.

## Copia de seguridad y desinstalación

- **Guardar una copia de tus textos:** Inicio › Más › **Exportar biblioteca…**
- **Desinstalar:** Configuración de Windows › Aplicaciones › TextFlow. Tus textos se conservan por si vuelves.
- **Borrarlo todo:** después de desinstalar, pega `%LOCALAPPDATA%` en la barra de direcciones del Explorador y borra la carpeta `TextFlow`. **No se puede deshacer:** exporta antes la biblioteca si la quieres conservar.
