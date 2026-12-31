# ValleTokens

Lo que te queda de **Claude** y de **Codex**, junto al reloj de Windows. Y sus permisos y sus avisos de que han terminado, en una burbuja que no se va hasta que la atiendes.

Hay un icono por programa: el bichito es Claude y el otro es Codex. La barra de debajo es lo que te queda del límite más apurado. Se pone naranja cuando queda el 20 % o menos y roja con el 5 %. Un punto rojo dice que ese programa espera tu respuesta.

Pulsa cualquiera de los dos y verás lo que te queda de la sesión de 5 horas, de la semana y de los límites de cada modelo, con la hora a la que se reinicia cada uno. En **Más** están los avisos, los tokens de Claude Code gastados hoy y en 7 días en ese equipo, y las novedades. Todo sale en oscuro; con «Modo oscuro» lo pones en claro.

Cuando a un límite le queda poco (20, 10 y 5 %) te avisa con un globo. Los umbrales se pueden cambiar en `%APPDATA%\ValleTokens\config.txt` (`color.amarillo`, `color.naranja`, `color.rojo`, en % que queda).

## Permisos y avisos en una burbuja fija

Cuando Claude Code o Codex necesitan tu permiso, sale una burbuja a la derecha con la orden completa y se queda hasta que eliges **Permitir** o **Denegar**. La fila «Sesión» te lleva a la conversación. También sirve para contestar las preguntas de Claude y aprobar sus planes; si hace varias a la vez, la burbuja solo avisa y te lleva a la sesión. Nunca decide sola: si algo falla, la aplicación pregunta en su ventana, como siempre.

Con la **×** quitas la burbuja sin contestar: la pregunta sigue en Claude o en Codex. Si contestas en la ventana de Claude, la burbuja se quita sola.

Si hay varias, se ven todas: las que no caben abiertas quedan plegadas en una línea con el nombre de su sesión, y se abren al pulsarlas. Cuando un comando, un plan o un correo no se ve entero, la burbuja dice cuántas líneas faltan. «No volver a preguntar» dice qué deja de preguntar y dónde, y solo se ofrece para archivos y webs concretos: nunca para comandos, para enviar o publicar, ni para permisos sin límite. Si la burbuja no entiende una petición entera, no deja permitirla: te lleva a Claude o a Codex.

Cuando una sesión termina, o se para por un error, sale un aviso con su título y cómo acaba su respuesta. Se queda hasta que entras en la sesión, le escribes algo o lo quitas. Avisa solo la sesión principal, no sus agentes ni los otros Claude que lance. Si Claude tiene agentes trabajando, espera a que acaben. Con lo que lanza en segundo plano desde una terminal (otro Claude o unas pruebas, por ejemplo) espera media hora como mucho; si sigue, el aviso dice qué es. Los servidores no cuentan, porque no acaban nunca.

Cada burbuja lleva el bichito de Claude o el icono de Codex, animado, para saber de un vistazo quién te llama.

Las dos cosas vienen desactivadas. Actívalas en **Más**: «Permisos» y «Sesiones terminadas». Se pueden apagar cuando quieras: las burbujas abiertas se quitan sin contestar. Con «Probar los avisos» ves cómo son. Codex pide además confiar en ellas una vez: en sus ajustes, abre **Hooks** y pulsa **Confiar** en cada una.

- Si te salen también los avisos propios de Claude o de Codex, apágalos en sus ajustes: las burbujas no dependen de ellos. La excepción son esos permisos de Codex que solo se contestan allí: llegan por sus avisos.
- Si en Codex usas la revisión automática, la burbuja no sale: decide su revisor.
- Algunos permisos de Codex (los de acceso a una carpeta o a la red y los del navegador) solo se pueden contestar en Codex. Para esos sale una burbuja fija que lo dice, con el botón «Decidir en Codex».

## Reinicios extra

De vez en cuando OpenAI o Anthropic reinician los límites a todo el mundo, fuera de tu hora normal. Con «Reinicios extra», en **Más**, sale un aviso fijo cuando lo anuncian y cuando lo hacen, y la ventana del uso enseña el que está por llegar. Algunos no se aplican solos: hay que activarlos en los ajustes de uso antes de que caduquen, y el aviso lo dice.

Datos de [The Reset Index](https://theresetcompany.ai), que los recoge de lo que publican los equipos de cada empresa. Pueden equivocarse, y no saben nada de tu cuenta: tu plan puede no estar incluido. Viene desactivado.

## Instalar

Descarga `ValleTokens.exe` de la [última versión](https://github.com/jvallecillos-arbitrade/valle-tokens/releases/latest), ábrelo y responde **Sí**. Se instala solo para tu usuario, sin permisos de administrador, arranca con Windows y se actualiza sola.

Windows puede avisar de que el programa no está firmado: «Más información» › «Ejecutar de todas formas».

## Qué necesita

- **Codex:** haber iniciado sesión en Codex (app o terminal) con tu cuenta de ChatGPT.
- **Claude:** haber iniciado sesión una vez en **Claude Code de terminal** con tu cuenta de Claude. La app de escritorio de Claude guarda su sesión aparte y no se puede usar. Si falta, ValleTokens te ofrece un botón que abre el inicio de sesión.

## Privacidad

Las sesiones se leen solo en tu equipo y solo se envían a Anthropic y a OpenAI para pedir tu uso. A GitHub solo se le pregunta cuál es la última versión. Si activas los reinicios extra, se descarga cada 15 minutos o así la lista pública de The Reset Index, sin enviar ningún dato tuyo. De los permisos se apunta en tu equipo la hora, la aplicación y la respuesta, nunca la orden. De las sesiones terminadas se guarda el título, una frase de la respuesta y el nombre de lo que siga en marcha mientras el aviso espera o está a la vista; con ValleTokens cerrado no se guarda nada. Nada de eso se envía. Los datos de uso salen de puntos de consulta no documentados que usan las propias Claude Code y Codex, y pueden cambiar.

## Letra

La letra es [Inter](https://rsms.me/inter/), de The Inter Project Authors, con licencia SIL Open Font License 1.1 (`letra/OFL.txt`). Va dentro del programa.
