# ValleTokens

Lo que te queda de **Claude** y de **Codex**, junto al reloj de Windows. Y sus permisos y sus avisos de que han terminado, en una burbuja que no se va hasta que la atiendes.

Pulsa el icono y verás cuánto llevas gastado de la sesión de 5 horas, de la semana y de los límites de cada modelo, con la hora a la que se reinicia cada uno. También los tokens de Claude Code que has gastado hoy y en los últimos 7 días en ese equipo. El icono enseña lo gastado del límite más alto (o, si lo eliges con el clic derecho, lo que te queda) con un código de color según lo que queda:

| Color | Te queda |
|---|---|
| Verde (blanco en las barras) | más del 20 % |
| Amarillo | 20 % o menos |
| Naranja | 10 % o menos |
| Rojo | 5 % o menos |

Cada vez que un límite cambia de color te avisa con un globo. Los umbrales se pueden cambiar en `%APPDATA%\ValleTokens\config.txt` (`color.amarillo`, `color.naranja`, `color.rojo`, en % que queda).

## Permisos y avisos en una burbuja fija

Cuando Claude Code o Codex necesitan tu permiso, sale una burbuja a la derecha con la orden completa y se queda hasta que eliges **Permitir**, **Denegar** o abrir la aplicación. También sirve para contestar las preguntas de Claude y aprobar sus planes. Nunca decide sola: si algo falla, la aplicación pregunta en su ventana, como siempre.

Cuando una sesión termina, o se para por un error, sale un aviso con su título y cómo acaba su respuesta. Se queda hasta que entras en la sesión, le escribes algo o lo quitas con la X. Si Claude tiene agentes trabajando, espera a que acaben.

Cada burbuja lleva el bichito de Claude o el icono de Codex, animado, para saber de un vistazo quién te llama.

Las dos cosas vienen desactivadas. Actívalas con el clic derecho en el icono: «Pedirme los permisos en una burbuja» y «Avisarme cuando termine una sesión». Con «Probar las burbujas» ves cómo son. Codex pide además confiar en ellas una vez: en sus ajustes, abre **Hooks** y pulsa **Confiar** en cada una.

- Si en Codex usas la revisión automática, la burbuja no sale: decide su revisor.
- Algunos permisos de Codex (los del navegador, por ejemplo) no se pueden contestar desde fuera. Para esos sale una burbuja fija con el botón «Abrir Codex».

## Reinicios extra

De vez en cuando OpenAI o Anthropic reinician los límites a todo el mundo, fuera de tu hora normal. Con «Avisarme de los reinicios extra» (clic derecho en el icono) sale un aviso fijo cuando lo anuncian y cuando lo hacen, y la ventana del uso enseña el último. Algunos no se aplican solos: hay que activarlos en los ajustes de uso antes de que caduquen, y el aviso lo dice.

Datos de [The Reset Index](https://theresetcompany.ai), que los recoge de lo que publican los equipos de cada empresa. Pueden equivocarse, y no saben nada de tu cuenta: tu plan puede no estar incluido. Viene desactivado.

## Instalar

Descarga `ValleTokens.exe` de la [última versión](https://github.com/jvallecillos-arbitrade/valle-tokens/releases/latest), ábrelo y responde **Sí**. Se instala solo para tu usuario, sin permisos de administrador, arranca con Windows y se actualiza sola.

Windows puede avisar de que el programa no está firmado: «Más información» › «Ejecutar de todas formas».

## Qué necesita

- **Codex:** haber iniciado sesión en Codex (app o terminal) con tu cuenta de ChatGPT.
- **Claude:** haber iniciado sesión una vez en **Claude Code de terminal** con tu cuenta de Claude. La app de escritorio de Claude guarda su sesión aparte y no se puede usar. Si falta, ValleTokens te ofrece un botón que abre el inicio de sesión.

## Privacidad

Las sesiones se leen solo en tu equipo y solo se envían a Anthropic y a OpenAI para pedir tu uso. A GitHub solo se le pregunta cuál es la última versión. Si activas los reinicios extra, se descarga cada 15 minutos o así la lista pública de The Reset Index, sin enviar ningún dato tuyo. De los permisos se apunta en tu equipo la hora, la aplicación y la respuesta, nunca la orden. De las sesiones terminadas se guarda el título y una frase de la respuesta mientras el aviso está a la vista. Nada de eso se envía. Los datos de uso salen de puntos de consulta no documentados que usan las propias Claude Code y Codex, y pueden cambiar.
