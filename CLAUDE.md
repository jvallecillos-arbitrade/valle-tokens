# ValleTokens

App de Windows que se queda junto al reloj y enseña cuánto llevas gastado de los límites de uso de **Claude** (Claude Code / claude.ai) y de **Codex** (ChatGPT): ventana de 5 horas, semana y límites por modelo, con la hora a la que se reinicia cada uno. Además, los tokens de Claude Code gastados hoy y en 7 días en este equipo. Interfaz en español. Inspirada en la app de barra de menús de Mac de un compañero.

## Compilar

```
build.cmd
```

La letra (Inter, `letra/*.ttf`, OFL) se mete en el exe como recurso `ValleTokens.g.resources` con `tools\MakeLetra.cs`: WPF la lee de ahí (`Lista.Letra`). El nombre del recurso tiene que ser el del exe.

Usa el `csc.exe` de .NET Framework 4.x que trae Windows (`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319`), sin SDK. Genera `bin\ValleTokens.exe` (un único archivo) y, si falta, crea `app.ico` con `tools\MakeIcon.cs`.

**Solo C# 5:** nada de `$""`, `?.`, `nameof`, propiedades con `=>` ni inicializadores de propiedades automáticas.

`Program.cs` lleva `[assembly: TargetFramework(".NETFramework,Version=v4.8")]`: sin él, .NET usa el manejo antiguo de rutas y no lee las carpetas de más de 260 caracteres (los espacios de trabajo de la app de Claude en `.claude\projects`).

## Instalar / actualizar

`bin\ValleTokens.exe /install` (o abrir el exe y responder Sí). Instala para el usuario actual, sin administrador, en `%LOCALAPPDATA%\Programs\ValleTokens`: acceso directo en el menú Inicio, arranque con Windows (`HKCU\...\Run`, valor «ValleTokens») y entrada de desinstalación (`/uninstall`). Si hay uno abierto, se cierra antes (evento `Local\ValleTokens.Salir`) y se vuelve a abrir después.

**Desde Claude Code no se instala directamente:** la app de escritorio de Claude es MSIX y los procesos que lanza ven una copia aparte de `HKCU` y de `%APPDATA%`. Hay que instalar con una tarea programada de un solo uso (`schtasks /create /xml` con `LogonTrigger` del usuario e `InteractiveToken`, `schtasks /run`, y borrarla), igual que ValleView, y leer `registro.txt` de la misma forma.

## Versiones y actualizaciones

- Cada versión: subir `AssemblyVersion` y `AssemblyFileVersion` en `src/Program.cs` y añadir su entrada **arriba** de `Changelog.All` en `src/Changelog.cs`.
- Se publica en GitHub (`jvallecillos-arbitrade/valle-tokens`, público) con la etiqueta `vX.Y.Z` igual a la versión y **`ValleTokens.exe` como archivo adjunto**.
- `Updater` mira `releases/latest` cada 20 h (y desde el menú), descarga a `%TEMP%\ValleTokens actualización`, comprueba MZ + ProductName + FileVersion y que lleve las órdenes `/permiso` y `/terminada` (si no, Claude y Codex llamarían a un programa que no las entiende: no se instala y se apunta en `update.skip`) y lanza `/install /novedades`. El nuevo enseña un globo «Actualizado a la X».

## De dónde salen los datos

Ninguna de estas fuentes es oficial ni está documentada; pueden cambiar.

- **Claude** (`ClaudeSource`): la sesión de **Claude Code de terminal** en `%USERPROFILE%\.claude\.credentials.json` (`claudeAiOauth`: `accessToken`, `refreshToken`, `expiresAt` en ms, `scopes`, `subscriptionType`). `GET https://api.anthropic.com/api/oauth/usage` con `Authorization: Bearer` y `anthropic-beta: oauth-2025-04-20`. Respuesta: `five_hour`, `seven_day`, `seven_day_<modelo>` (`utilization` 0-100, `resets_at` ISO), `extra_usage`. Los límites de un modelo solo se enseñan si pasan de 0; `seven_day_oauth_apps` se ignora.
  - La app de escritorio de Claude **no** deja su sesión en ese archivo (la guarda ella). Si no hay sesión, la ventana ofrece «Iniciar sesión en Claude Code», que abre una consola con `claude auth login` usando la Claude Code más nueva del equipo (la que trae la app de escritorio en `%LOCALAPPDATA%\Claude-Data\*\claude-code\<versión>\…\claude.exe`, `~\.local\bin` o el PATH).
  - El acceso caduca en horas. Se renueva como lo hace Claude Code (`POST https://platform.claude.com/v1/oauth/token`, y si falla `console.anthropic.com`, con `grant_type=refresh_token`, `client_id` de Claude Code y `scope`) y **se escribe de vuelta** en el mismo archivo (el token de renovación solo vale una vez; si no se guarda, Claude Code pierde la sesión). Antes de renovar se relee el archivo por si Claude Code ya lo hizo, y al guardar, si otro ha renovado la misma sesión y su acceso dura más, queda el suyo.
  - Un 429 no dice nada de tu cuota: se espera 5, 10, 20… hasta 30 min (o lo que diga `Retry-After`) y se siguen enseñando los últimos datos.
  - Respaldo sin sesión: `%LOCALAPPDATA%\Claude-Data\*\plan-usage-history.json` de la app de escritorio (`samples[].t` en ms, `u.fh` = 5 h, `u.sd` = semana). Se actualiza poco y no trae la hora de reinicio: la 5 h solo si la muestra tiene menos de 5 h, la semana si tiene menos de 3 días.
- **Codex** (`CodexSource`): `%USERPROFILE%\.codex\auth.json` (o `CODEX_HOME`), `tokens.access_token` y `tokens.account_id`. `GET https://chatgpt.com/backend-api/wham/usage` con `Authorization: Bearer` y `ChatGPT-Account-Id`. Respuesta: `plan_type`, `rate_limit.primary_window` / `secondary_window` (`used_percent`, `limit_window_seconds` 18000 = 5 h, 604800 = semana, `reset_at` en s), `additional_rate_limits`. La sesión la renueva Codex al usarse; si caduca (401) se pide abrir Codex. Las sesiones de Codex ya no se guardan como `.jsonl` sino en sqlite, así que no se leen.
- **Tokens de Claude Code** (`ClaudeTokens`): suma `input_tokens + output_tokens + cache_creation_input_tokens + cache_read_input_tokens` de las líneas `"type":"assistant"` de `%USERPROFILE%\.claude\projects\**\*.jsonl` modificados en los últimos 7 días, sin repetir `message.id + requestId`. Los totales se toman del principio del bloque `usage` (después vienen `iterations` con objetos anidados). Cada archivo se cachea por tamaño y fecha, y si ha crecido **solo se lee lo añadido** desde la última línea acabada (`FileData.Pos`; los 512 bytes de antes, `Cola`, dicen si sigue siendo el mismo; si no, se lee entero). Una conversación activa puede ocupar varios GB: releerla entera cada 5 min costaba 19 s de disco y procesador, y así son décimas. Las líneas que no son respuestas se descartan en bytes, sin pasarlas a texto. Los límites se enseñan antes de contar los tokens (`TrayApp.RefreshNow`).

**Privacidad:** los errores se apuntan sin contenido: `J.Parse` cambia el mensaje de Windows, que lleva dentro el texto entero, y de las respuestas de los servicios solo va el código HTTP. Los tokens de sesión solo se leen en este equipo y solo se mandan al dominio oficial de cada servicio (y el de renovación, a Anthropic). Nunca se apuntan en el registro. A GitHub y a The Reset Index solo se les pide información pública, con User-Agent `ValleTokens/<versión>`.

## Diseño («Lista»)

- Elegido por Pascual entre varios bocetos. Todo sale de `src/Lista.cs`: una tarjeta de 300 de ancho con filas agrupadas (`Grupo`), separadores **de lado a lado**, un solo botón principal por ventana y botones siempre del ancho de la tarjeta. No poner medidas ni colores sueltos en las ventanas: van en `Tema` y `Lista`.
- Oscuro de serie; en claro si existe `<carpeta>\claro` («Modo oscuro» en «Más»). Va en la carpeta común porque las burbujas, lanzadas por Claude y Codex, no ven el AppData de verdad. Los iconos del reloj siguen la barra de tareas (`SystemUsesLightTheme`): si no, no se verían.
- «>» es solo para entrar en otra página; lo que sale fuera lleva «↗» (`Lista.Fuera`) y lo que se hace al momento, nada (`Lista.Hacer`).
- Teclado: al cambiar de página o repintar, el foco se queda donde estaba (`Popup.Enfocar`). Las filas de datos se leen de una vez (`Leida`).
- Sin explicaciones en pantalla: lo que no hace falta para entender o decidir va en el texto que sale al pasar el ratón (`ToolTip`) o no va.
- El color solo avisa: naranja (`Poco`) y rojo (`Mal`). Lo demás es tinta y grises; el único color de adorno es el bichito.
- Todas las ventanas son transparentes (`AllowsTransparency`) con su propia sombra: al colocarlas hay que descontar `Lista.Sombra`.

## Permisos en una burbuja

- Claude Code y Codex lanzan `ValleTokens.exe /permiso claude|codex` como hook `PermissionRequest`: la petición entra por la entrada estándar y la respuesta sale por la salida. Cada burbuja es su propio proceso (WPF).
- **Regla de seguridad:** nunca decide sola. Ante cualquier fallo sale con código 0 y sin escribir nada, y la aplicación pregunta en su ventana. No cambiar esto. Si se apaga «Permisos», las abiertas se cierran sin contestar.
- Se aparta sin contestar si está en pausa, si es una sesión de Claude sin nadie delante (`claude -p`, `CLAUDE_CODE_SESSION_ATTENDED=0`) o si Codex usa su revisor automático (`approvals_reviewer` del `turn_context` con el mismo `turn_id`; si en 2 s no aparece, tampoco sale: pregunta Codex y su aviso de Windows se recoge).
- En Claude, la burbuja y su ventana preguntan a la vez y vale lo primero. Claude no cierra el hook si se contesta en su ventana: lo descubre `PermisosSeguimiento.cs` mirando la conversación (`call-started` o el `tool_result` de esa llamada) y la burbuja se quita sin contestar. El hook no dice qué llamada es: valen las que tienen los mismos datos y, si hay varias, hasta que se cierran todas. Si algo no se puede leer, se queda. En Codex pregunta antes la burbuja; su ventana solo si se pulsa la fila de la sesión. A Codex no se le puede devolver `updatedInput` ni `updatedPermissions`: rechaza la respuesta.
- Con la × se quita sin contestar: en Claude la pregunta sigue en su ventana y Codex la hace en la suya.
- Una sola pregunta de Claude se contesta en la burbuja; varias a la vez son solo un aviso que lleva a la sesión.
- **Reparto** (`Reparto.Hacer` en `Flotante.cs`): cada burbuja publica en propiedades de su ventana (`BurbujaPermisos…`) su orden, lo que mide entera, lo justo para usarla y plegada; todas hacen la misma cuenta cada 120 ms y cada una se pone en su sitio. Van por orden de llegada, enteras las que quepan (primero la última que se ha abierto a mano), el resto plegadas con el nombre de su sesión, y si ni así caben, la última dice «+N». Ninguna puede tapar a otra. La ventana del uso se aparta a su izquierda (`Popup.AlLado`).
- **Nada escondido:** lo que no se ve entero lo dice `Sigue` («Faltan 34 líneas»), pegado a los botones; las rachas de líneas o espacios en blanco se cambian por su número (`SinHuecos`); lo de más de 60.000 caracteres no se puede permitir desde la burbuja; en una edición solo salen las líneas que cambian. Lo que dice Claude de su propio comando va entre comillas y con su nombre. Sin `tool_name` o sin un `tool_input` legible no sale burbuja. Si falta lo que dice qué se pide (`Hace`), la burbuja solo avisa y lleva a la aplicación. Cualquier dato que no esté en `Dicho` se enseña tal cual (`Resto`). Un dato conocido que venga con otra forma (`replace_all: "true"`) es no entenderla: solo avisa. Lo que explica quien pide, si es largo, va entero debajo, en la parte que se desplaza. Los planes se ven letra por letra, porque es lo que se devuelve al aprobar: las marcas de títulos y negritas, en gris (`Marcas`). Si con el plan viene otro dato largo, solo avisa.
- «No volver a preguntar» (`Recordar`) dice qué y dónde, **una línea por regla**, y devuelve **solo las reglas que se leen**, no las que venían. Solo sale para archivos y webs concretos (`Que`), con reglas de la misma herramienta que se pide (las de editar, también para escribir) y ninguna que pueda leerse como dos. **Nunca en comandos, búsquedas ni conectores:** hubo listas de órdenes seguras y siempre quedaba una opción que borraba (`npm run build -- --emptyOutDir`). En la ventana de Claude siempre se puede.
- **Lo de fuera no se confunde con lo de la burbuja:** los nombres de los datos, la ruta y los avisos propios van entre dos marcas (`Json.Rotulo`) y `Pintor` los pinta en gris; `Json.Limpio` quita esas marcas de lo que llega. Un texto de varias líneas va con sangría. Así, un mensaje que lleva escrito «Copia: …» no parece una copia. Lo que se añada a `Detalle` o `Nota` y no venga de la petición, con `Rotulo`.
- Los conectores se dicen en español con las tablas de `Palabras`; lo que no esté en ellas sale tal cual.
- «Más» pone y quita los hooks (`Conexion.Poner(que, si)`, cada cosa por separado) en `~\.claude\settings.json` y `~\.codex\hooks.json`, con copia `.antes-de-valletokens` (la primera, que no se pisa nunca; si se quita y se vuelve a poner, la de entonces va en `…-ultima`). Solo son suyos los que, campo por campo, son como los que pone (`EsMio`: ruta completa de un `ValleTokens.exe`, sus argumentos y su espera exactos, en un grupo sin condiciones); lo parecido no se toca, y si el archivo no se entiende, tiene claves repetidas o lo cambia otro a la vez, no se escribe encima. Al arrancar instalado pasa a su ruta los que apunten a otra copia (`PonerAlDia`). Codex exige confiar en cada hook desde sus ajustes, y otra vez si cambia la orden. Codex la pasa por PowerShell: con espacios en la ruta va como `& '…'`.
- Los ajustes y la sesión de Claude se escriben con `Archivo.Cambiar`: compara y escribe sin soltar el archivo, y si entretanto otro programa ha puesto el suyo en su sitio, deja el desplazado como estaba (puede ser su copia de seguridad). **No volver a `File.Replace`:** deja el nombre libre un instante y lo que otro programa escriba entonces se pierde sin aviso.
- Codex no pasa por el hook los permisos de carpeta o de red (`request_permissions`) ni los del navegador, y no hay forma de contestarlos desde otro programa: ni su aviso de Windows lleva botones. Por eso la burbuja solo dice «Solo se puede contestar en Codex».
- Lo que no pasa por un hook se recoge de los avisos de Windows (`wpndatabase.db`, solo lectura): en Claude, los que llevan `tag=permission-`; en Codex, los `scenario="reminder"`.
- Lo que comparten el icono y los hooks va en `%USERPROFILE%\.valletokens`, no en AppData: Claude y Codex son MSIX y sus procesos escriben ahí en una copia aparte.
- Pruebas: pasar siempre `/permiso…` o `/terminada…` literales. Con otra orden el exe ofrece instalarse, y Git Bash convierte `/terminadas` en una ruta si no se pone `MSYS_NO_PATHCONV=1`.
- `VALLETOKENS_PERMISOS=<carpeta>` cambia esa carpeta y lee los avisos de `<carpeta>\avisos.db`; con `CLAUDE_CONFIG_DIR` y `CODEX_HOME` no se tocan los ajustes reales. Con ella, además, `config.txt` y el registro van a `<carpeta>\datos` y lo que se abriría fuera (webs, sesiones) solo se apunta en `<carpeta>\abierto.txt`. «Arrancar con Windows» no está aislado: es la misma clave del registro para todas las pruebas.

## Aviso de sesión terminada

- Tres pasos, para no frenar a Claude ni a Codex: el hook `Stop` (y `StopFailure` en Claude) lanza `ValleTokens.exe /terminada claude|codex`, que deja `<carpeta>\terminadas\<app>-<sesión>.json` y sale sin escribir nada; el hilo de los avisos del icono (`Terminadas.Repasar`, cada segundo) abre `/terminadas`; esa ventana enseña una fila por archivo y se cierra cuando no queda ninguno. Sin el icono en marcha (mutex `ValleTokens.Instancia`) no se guarda ni sale nada, y al pulsar «Salir» se borran.
- No avisa: sesiones sin nadie delante, agentes, encargos internos de Codex (`source` distinto de texto o `exec`, `thread_source` distinto de `user`) ni cuando Claude para a esperar a sus agentes (`background_tasks` en marcha).
- **Los Claude que lanza una sesión** (`claude -p` en una orden suya) heredan sus variables, `CLAUDE_CODE_HOST_SESSION_ID` incluida, y las versiones anteriores de Claude Code (2.1.220, por ejemplo) no ponen `CLAUDE_CODE_SESSION_ATTENDED=0`: avisaban con el nombre de la principal y el aviso no se quitaba, porque miraba otra conversación. `Hook.Lanzada` sube por los procesos desde el hook: si el Claude Code que lo llama lleva `-p` o, en una sesión de escritorio, tiene otro Claude Code por encima, no hay nadie delante (vale también para los permisos). Si la cadena está cortada o algo no se puede leer, cuenta como principal. Se escapa uno lanzado sin `-p` a través de `timeout` de Git Bash.
- **Lo lanzado en una terminal** (`shell`, `monitor` y `MCP task` en `background_tasks`) también despierta a Claude al acabar, así que el aviso se guarda con `desde` y no se enseña hasta media hora después de ver esa tarea por primera vez (`Esperar`; los números de cada una, en `terminadas\<sesión>.fondo`). Si Claude sigue antes, se quita solo; si no, sale con «Sigue en marcha «…»» en vez de «Ha terminado». `EsServidor` reconoce por la orden los que no acaban nunca, que no cuentan: uno sin reconocer solo retrasa el aviso, nunca lo pierde. No espera si acaba en pregunta o si se ha parado por un error. En los 47 casos reales con los que se hizo, lo que acababa solo tardó 18 minutos como mucho.
- El aviso se quita solo al ver la sesión, al retomarla (líneas nuevas en su transcripción) o a las 12 h. «Verla» es, en Claude, que su ventana esté delante con el título de la sesión; en Codex, que esté delante, con esa conversación abierta (`desktop-last-route-v1`) y sin constar como no leída (`electron-thread-read-state-v1`), en la tabla `settings` de `.codex-global-state.sqlite`. El `.json` del mismo nombre es el de versiones anteriores y se queda parado: solo se usa si no hay `.sqlite`. Si no se puede leer, el aviso se queda.
- Si se le pide algo en los primeros segundos, se sabe por la hora de esa línea (`SigueTras`). El título sale de `custom-title` / `ai-title` en la transcripción de Claude y de `session_index.jsonl` en Codex; si no hay, el nombre de la carpeta.
- Para abrir la sesión: `claude://code/continue?session=local_<id>` y `codex://threads/<id>`. Ninguno está documentado.
- Se coloca siempre por debajo de los permisos. Enseña unas cuatro filas y el resto a un clic; cada una tiene su ×.

## Reinicios extra

- `src/Reinicios.cs` lee `https://theresetcompany.ai/api/v1/resets.json` (gratis y sin clave; condiciones en `/api`). Desactivado de serie (`resets` en `config.txt`).
- **Condiciones de uso, no quitarlas:** citar «Datos de The Reset Index» con enlace (va en la fila del reinicio de la ventana del uso, en «Más» y en los avisos), respetar `check_again_after`, mandar `If-None-Match`, no añadir `?` a la dirección y no presentar `estimate` como una promesa (ahora no se enseña).
- `last.type`: `automatic` se aplica solo; `banked` hay que activarlo y caduca, así que nunca decir que sigue disponible.
- Los avisos usan la ventana de `Terminadas` (`<app>-reinicio.json`). Lo ya avisado se apunta en `resets.<app>.last` y `resets.<app>.next`; de lo ya hecho al activarlo y de lo de hace más de un día no se avisa; de lo anunciado que está por llegar, sí. Si retiran un anuncio, su aviso se quita.
- Los enlaces vienen de fuera: solo se abren los `https` (`SoloWeb`).
- `VALLETOKENS_REINICIOS=<url>` cambia la dirección, para probar con un servidor falso.

## Probar sin intervención

`VALLETOKENS_TEST=<carpeta> ValleTokens.exe` consulta de verdad Claude y Codex, cuenta los tokens y guarda en la carpeta:
- `datos.txt` (lo leído, tiempos y la Claude Code encontrada; sin tokens ni correos). «Conversación que crece» tiene que decir «todas bien»: compara leer por partes con leer entero (`ClaudeTokens.Probar`),
- `ventana*.png`, `mas*.png` y `novedades*.png` (con los datos reales, en claro y oscuro; `ventana-150.png`, al 150 %),
- `ejemplo.png` (datos inventados con naranja, rojo y un reinicio anunciado) y `ejemplo-sin-sesion.png`,
- `iconos.png` (los dos iconos del reloj a 16, 20, 24 y 32 px sobre barra oscura y clara; la última pareja, esperando respuesta).

## Estructura

- `src/Program.cs`: arranque (una sola instancia con el mutex `Local\ValleTokens.Instancia`; si ya hay una, le pide que enseñe la ventana con `Local\ValleTokens.Mostrar`), `/install`, `/uninstall`, `/portable`, `/novedades`, `/bienvenida`, versión y `Tests`.
- `src/Usage.cs`: `Limit`, `ServiceState`, JSON (`J`, con `JavaScriptSerializer`), `Http`, `ClaudeSource`, `DesktopHistory`, `CodexSource` y `ClaudeTokens`.
- `src/TrayApp.cs`: un icono por programa (`Icono`, con `NotifyIcon` y un menú nativo de tres órdenes: Abrir, Más y Salir), consulta cada 5 min (`refresh.minutes`) en otro hilo, al abrir la ventana si los datos tienen más de 1 min y al volver de suspensión; si falla, se siguen viendo los últimos datos buenos. Claude se crea siempre primero: Windows recuerda si un icono está a la vista por su número de orden. Cada icono sale solo si existe la carpeta de su programa. Aviso con globo al 20, 10 y 5 % de lo que queda (`color.amarillo`, `color.naranja`, `color.rojo` en `config.txt`; una vez por paso, límite y ventana, `alerts.sent`).
  - `TrayIcon` dibuja sobre un cuadro de 16: la figura entera, la barra de lo que queda (tinta; naranja ≤ 20 %, roja ≤ 5 %) y un punto rojo si ese programa tiene una burbuja sin contestar (`Win.Esperando`, cada segundo). Se guarda como `.ico` porque `GetHicon` oscurece lo que es medio transparente.
  - `TrayPromote` pone los dos iconos a la vista en Windows 11 una sola vez si el usuario no ha decidido nada (`HKCU\Control Panel\NotifyIconSettings\*\IsPromoted`).
- `src/Popup.cs`: la ventana del uso (WPF, dentro del bucle de WinForms del icono), con tres páginas: Uso, Más y Novedades. Ocupa todo el alto de la pantalla en transparente, con la tarjeta pegada al reloj, para poder crecer sin moverse. Solo se repinta si cambia lo que enseña. Se cierra al perder el foco o con Esc; F5 actualiza.
- `src/Look.cs`: textos y niveles (`LevelOf`, horas, porcentajes). `src/Changelog.cs`: las novedades.
- `src/Lista.cs`: el diseño (ver «Diseño»). `src/Flotante.cs`: lo común de las burbujas (colocación, medio segundo sin aceptar clics al salir o moverse). `src/Figuras.cs`: el bichito de Claude (dibujado por puntos, igual que en Claude Code) y el icono de Codex (el de la app instalada; si es de un solo color se tiñe), con sus gestos. `src/Terminadas.cs`: el aviso de sesión terminada.
- `src/Permisos.cs` (hook y lectura de peticiones), `src/PermisosBurbuja.cs` (la ventana), `src/PermisosSeguimiento.cs` (si ya se ha contestado en Claude), `src/PermisosAvisos.cs` (avisos de Windows) y `src/PermisosConexion.cs` (hooks en los ajustes).
- `src/Archivo.cs`: cambiar un archivo que también escriben otros. `src/Installer.cs`, `src/Updater.cs`: instalación y actualizaciones.
- `src/Log.cs`: registro (`%APPDATA%\ValleTokens\registro.txt`) y `Settings` (`config.txt`: `refresh.minutes`, `alerts`, `autostart`, `update.auto`, `update.lastCheck`, `tray.promoted2`).

## Notas

- Para probar sin molestar a quien está delante, los programas se lanzan en un escritorio oculto de Windows (`CreateDesktop`) y se miran con `PrintWindow` y UI Automation. El programa de pruebas, sin consola (`/target:winexe`): si no, abre terminales en primer plano.

- El antivirus del equipo de trabajo borra los `.ps1` creados en el proyecto: la compilación usa `.cmd`.
- Otras apps parecidas que sirvieron de referencia: UsageTray (renovación con escritura de vuelta), limit-tray (esperas ante 429), majihanaya (historial de la app de escritorio de Claude).
