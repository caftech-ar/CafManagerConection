# Tareas

## 1. Terminal (`terminal`)

- [x] 1.1 P-05 · El pegado no filtra controles ni la marca de cierre del bracketed paste, y un portapapeles armado puede ejecutar comandos.
- [x] 1.2 P-09 · El búfer no marca las filas que continúan por ajuste automático, así que copiar, buscar y la bitácora parten las líneas largas.
- [x] 1.3 P-33 · La salida del servidor se encola sin tope con un BeginInvoke por trozo y el hilo de interfaz no cede, por lo que teclado, pintado y Ctrl+C reaccionan tarde.
- [x] 1.4 P-34 · Write ejecuta WriteCore en el hilo del lector SSH cuando el control no tiene handle (por ejemplo pestaña en segundo plano) y lanza si se destruye en medio.
- [x] 1.5 P-36 · Los caracteres fuera del plano básico tecleados (emoji, IME) llegan al servidor como dos U+FFFD por no juntar el par suplente.
- [x] 1.6 P-37 · BEL y los títulos OSC se interpretan en el emulador pero nadie los consume: sin aviso en el control ni en la pestaña.
- [x] 1.7 P-47 · El tamaño del historial no tiene tope y el búfer reserva el anillo entero de una vez, así que un valor grande rompe la apertura de sesiones.
- [x] 1.8 P-48 · Lo que se borra con clear, Ctrl+L o reset (ED 2 y RIS) nunca llega a la bitácora de sesión ni al historial.
- [x] 1.9 P-49 · Cualquier byte que llega devuelve la vista al final aunque el usuario esté leyendo el historial.
- [x] 1.10 P-50 · Con una región de desplazamiento que empieza en la fila 0 pero no llega al borde inferior, las líneas que salen no van al historial ni a la bitácora.
- [x] 1.11 P-78 · En pantalla alternativa la búsqueda cuenta coincidencias de la pantalla principal oculta y no resalta ni desplaza nada.
- [x] 1.12 P-79 · Los resaltados de búsqueda de la pantalla quedan clavados a la fila cuando llega salida nueva.
- [x] 1.13 P-80 · La barra de desplazamiento se dibuja encima de la última columna de texto porque las columnas no descuentan su ancho.
- [x] 1.14 P-81 · Una fuente no instalada cae en una proporcional y todas las columnas se desalinean.
- [x] 1.15 P-82 · Ctrl+RePág/AvPág y Ctrl+- quedan reservados por la aplicación y no llegan a los programas remotos.
- [x] 1.16 P-83 · Cada salto de línea al pie de la pantalla copia la pantalla entera, con costo proporcional al tamaño de la ventana.
- [x] 1.17 P-84 · El tamaño de la ventana que cambia antes de Connected no se reenvía nunca al servidor SSH.
- [x] 1.18 P-85 · Al agrandar el alto de la pantalla principal no se recupera historial y quedan filas en blanco bajo el cursor.

## 2. Sesiones y sistema (`sesiones-y-sistema`)

- [x] 2.1 P-06 · Bajar una carpeta por SFTP escribe fuera del destino elegido cuando el servidor devuelve nombres con barra invertida, unidad o raíz (path traversal).
- [x] 2.2 P-10 · La decisión de huella de host se cachea de por vida: tras rechazar, los reintentos fallan sin volver a preguntar (y la huella conocida que ve el diálogo puede estar vieja).
- [x] 2.3 P-11 · Clientes SSH, SFTP y reenvíos de puerto se sobrescriben sin liberarse; TunnelHost sin exclusión ni keep-alive.
- [x] 2.4 P-38 · SshCommandRunner lanza ObjectDisposedException u OperationCanceledException tras DisposeAsync o al cancelar, contra su contrato de no lanzar.
- [x] 2.5 P-39 · El historial de conexiones queda en Fallida y no registra el éxito ni la duración cuando el reintento posterior conecta.
- [x] 2.6 P-45 · El comando de supervisorctl se arma con texto de /proc sin validar y se ejecuta como root con comillas dobles (inyección de comandos).
- [x] 2.7 P-51 · Contraseña SSH mal escrita en un servidor sólo-password: se vuelve a pedir sin límite y sin avisar que era incorrecta.
- [x] 2.8 P-52 · Panel de archivos: si el SFTP se cae, la carpeta se muestra vacía sin error, y el cliente SFTP no tiene keep-alive ni reconexión.
- [x] 2.9 P-53 · Descarga del instalador sin tiempo límite ni cancelación: la barra de actualización queda colgada.
- [x] 2.10 P-54 · Subida de archivos: el resumen final pisa los mensajes de error y no cuenta los archivos fallidos.
- [x] 2.11 P-55 · Subida de archivos: Exists() de SFTP se ejecuta síncrono en el hilo de interfaz y trata un fallo de red como inexistente.
- [x] 2.12 P-56 · Expandir una carpeta remota: la excepción de ListDirectory sale por async void y se muestra como error inesperado de la aplicación.
- [x] 2.13 P-57 · Tras reconectar, los paneles de procesos, estado y puertos siguen usando el runner de comandos ya liberado.
- [x] 2.14 P-58 · Reintentar desde Disconnected o un error RDP no desarma la sesión anterior y apila recursos sin liberar.
- [x] 2.15 P-59 · La contraseña copiada queda en el historial del portapapeles (Win+V) y puede sincronizarse a la nube.
- [x] 2.16 P-60 · El instalador se verifica y se ejecuta con elevación desde una carpeta del usuario, sin retener el archivo y sin firma.
- [x] 2.17 P-61 · El desinstalador borra con RMDir /r todo el directorio de instalación, aunque sea una carpeta compartida elegida por el usuario.
- [x] 2.18 P-62 · El panel de Procesos queda detenido al volver a una pestaña de sesión; el de Estado sigue muestreando con la pestaña oculta.
- [x] 2.19 P-86 · RDP: Disconnect() lee Connected como int, nunca es distinto de 0 y no invoca el Disconnect del control antes de destruirlo.
- [x] 2.20 P-87 · Guardar la contraseña interactiva reescribe toda la conexión con el registro viejo de la sesión y pisa cambios hechos mientras tanto.
- [x] 2.21 P-88 · Base ilegible: sólo se aparta el .db y el -wal y el -shm quedan sin preservar junto a la base nueva.
- [x] 2.22 P-89 · PuTTY: el usuario va sin entrecomillar y la ruta de clave sin escapar comillas (inyección de argumentos).
- [x] 2.23 P-90 · Una descarga fallida borra el archivo local previo, y las cargas y descargas de carpetas pisan sin avisar.
- [x] 2.24 P-91 · Seis defectos menores de ciclo de vida y validación: franja huérfana, notificaciones en Dispose, cierre sin cancelar primero, comparación de versión, nombre de supervisor y canal del visor.

## 3. Docker (`docker`)

- [x] 3.1 P-07 · Las acciones de compose no escalan a sudo cuando el rechazo es el permiso del socket de Docker, porque el anuncio del paso sale antes que compose.
- [x] 3.2 P-08 · Las lecturas de etiquetas, de ficha del stack y de servicios terminan en 0 y devuelven vacío en vez de fallar, así que no escalan a sudo.
- [x] 3.3 P-12 · Detener y reiniciar un contenedor usan el límite de 10 s y dan error falso aunque la acción termine bien en el servidor.
- [x] 3.4 P-13 · El registro en vivo del contenedor y del stack no escala a sudo y muestra el permiso denegado con el canal cortado.
- [x] 3.5 P-14 · El registro en vivo de la ficha del contenedor crece sin tope, vuelca línea por línea al hilo de la interfaz y salta al final en una ventana modal.
- [x] 3.6 P-15 · Mejora: el registro del contenedor y del stack necesita más líneas, ventana de tiempo, marcas de hora, filtro y selección por servicio (y sin hueco entre lectura y seguimiento).
- [x] 3.7 P-16 · Mejora: la ficha del contenedor no dice por qué murió o está unhealthy (código de salida, OOMKilled, salida del healthcheck, límites).
- [x] 3.8 P-40 · La ficha del contenedor corre los campos (Id, digest, creado) cuando el comando trae «|» o saltos de línea.
- [x] 3.9 P-41 · Con un servidor sin el plugin docker compose (por ejemplo sólo docker-compose v1), el fallo de «compose ls» se descarta y las acciones del stack fallan sin explicar la causa.
- [x] 3.10 P-63 · Los contenedores one-off y los detenidos viejos del proyecto bloquean las acciones de compose y ensucian el estado del stack.
- [x] 3.11 P-64 · Una acción fallida sobre un contenedor vacía la tabla entera del panel en vez de avisar sin tocarla.
- [x] 3.12 P-65 · Mejora: no se puede actualizar un solo servicio de un stack; pull y up -d actúan siempre sobre el proyecto entero.
- [x] 3.13 P-92 · Mejora: mostrar el dominio y la ruta con que el proxy publica cada contenedor, leídos de sus etiquetas.
- [x] 3.14 P-93 · NivelDeLinea marca como error líneas normales de un proxy (/error.html, error_log, error_page, error=nil).
- [x] 3.15 P-94 · Mejora: acciones de limpieza sobre la solapa Recursos (imágenes sin uso, volúmenes huérfanos, caché).
- [x] 3.16 P-95 · Mejora: entrar a un shell dentro del contenedor (docker exec) desde el panel.
- [x] 3.17 P-96 · Reiniciar con el registro en vivo abierto corta el seguimiento y pisa la vista con las últimas 40 líneas.
- [x] 3.18 P-97 · Un clic en la cabecera CPU, Memoria o Tamaño reordena como texto las filas del árbol y rompe la jerarquía de stacks.
- [x] 3.19 P-98 · Mejora: con 20 stacks no hay forma de plegar todo ni de ver sólo los que tienen problemas.
- [x] 3.20 P-114 · Docker rootless: el panel se registra pero falla con «el servicio de Docker no está corriendo» por falta de DOCKER_HOST.

## 4. nginx y proxy reverso (`nginx-y-proxy-reverso`)

- [x] 4.1 P-02 · Resolver cada destino de proxy contra puertos en escucha y contenedores de Docker, y marcar las rutas rotas.
- [x] 4.2 P-17 · El panel no muestra a dónde va cada dominio: falta el mapa dominio, location y destino (proxy_pass, upstream, map).
- [x] 4.3 P-18 · Un nginx que corre en un contenedor o fuera del PATH no tiene panel, o el panel muestra la configuración equivocada del host.
- [x] 4.4 P-19 · Un comentario al final de línea o un prefijo común de directiva corrompe nombres, puertos y raíz.
- [x] 4.5 P-20 · El parser no respeta el nivel de bloque: root de una location que pisa el del server, server en una línea y servers de stream o mail como sitios web.
- [x] 4.6 P-21 · El listen pierde ssl, http2 y default_server y no asume el puerto 80, así que el tipo de sitio y el candado se deciden sólo por la raíz y el puerto 443.
- [x] 4.7 P-22 · El respaldo de lectura de archivos es parcial: agrega rutas fijas que nginx no carga, no sigue include anidados y no avisa que la lectura es aproximada.
- [x] 4.8 P-23 · Los errores de nginx -T y el estado «parado» se pierden: el mensaje habla de permisos y no hay aviso de configuración rota.
- [x] 4.9 P-24 · Leer ssl_certificate y mostrar el vencimiento del certificado por dominio.
- [x] 4.10 P-25 · Validar con nginx -t y recargar con confirmación sólo si la validación salió bien.
- [x] 4.11 P-42 · Abrir el access_log y el error_log de cada dominio desde el panel con el visor de registros existente.
- [x] 4.12 P-43 · El doble clic dice «configuración efectiva» pero abre sólo el archivo del sitio, sin expandir include ni ubicar el server elegido.
- [x] 4.13 P-99 · El resaltador de nginx corta una palabra en # y no entiende ${var}.
- [x] 4.14 P-100 · El parser no expande los include del volcado de nginx -T, así que un server cuyos listen o server_name vienen de un snippet queda sin datos o desaparece.
- [x] 4.15 P-101 · El panel de puertos pone el nombre de un contenedor en cualquier fila con el mismo número de puerto, aunque el proceso no sea el reenviador de Docker.

## 5. Ventana principal (`ventana-principal`)

- [x] 5.1 P-01 · Paleta de comandos: Enter ejecuta el primer resultado aunque haya otro elegido, y filtrar, elegir otro o cerrar descarta lo editado sin avisar.
- [x] 5.2 P-03 · Contraste insuficiente: texto de los botones primario y destructivo en el tema oscuro, sigla y chips de etiqueta, insignia de salud y otros pares texto/fondo.
- [x] 5.3 P-26 · Pestañas lineal y desplegable: la rueda no desplaza, la pestaña nueva o elegida no se trae a la vista y el relleno de la activa es tenue.
- [x] 5.4 P-27 · Colores armados en código no siguen el cambio de tema: gráfico del panel Estado, puntos de las pestañas y (probable) iconos de la barra de paneles.
- [x] 5.5 P-28 · El buscador del árbol no responde a Enter, flechas ni Escape: llegar a un resultado exige el mouse o cinco Tab.
- [x] 5.6 P-29 · En la barra flotante de la sesión, «Elevar» y «Volver a pedir la contraseña de sudo» son botones contiguos con el mismo icono, y la barra sólo se alcanza con el mouse.
- [x] 5.7 P-66 · Si la sesión SSH ya conectada se corta, el terminal se destruye y se pierde lo último que había en pantalla.
- [x] 5.8 P-67 · Al cambiar de pestaña, la barra de estado y el punto siguen mostrando el estado de la sesión anterior.
- [x] 5.9 P-68 · La franja de métricas usa colores de advertencia y crítico del tema sobre una superficie fija y queda entre 2,8 y 3,8:1.
- [x] 5.10 P-69 · Con el foco en el terminal no se puede cambiar de pestaña por teclado: Ctrl+Tab manda un tabulador al servidor y Ctrl+W, Ctrl+B, Ctrl+N y Ctrl+K sólo valen con el foco fuera.
- [x] 5.11 P-70 · Al vaciar el buscador o apagar un filtro rápido el árbol no recupera las carpetas que el usuario tenía abiertas, y los filtros no despliegan los resultados.
- [x] 5.12 P-71 · Cerrar una sesión no pide confirmación ni se puede deshacer, y «Reconectar» no está en el menú de la pestaña.
- [x] 5.13 P-102 · La barra de estado inferior superpone el mensaje largo con los indicadores de la derecha: el recorte no funciona.
- [x] 5.14 P-103 · El estado «Conectando…» no tiene indicador de progreso.
- [x] 5.15 P-104 · En el panel de estado, las filas con texto a izquierda y derecha en la misma celda se pisan, y lo recortado no tiene ToolTip.
- [x] 5.16 P-105 · El tema «acompañar a Windows» no sigue los cambios de Windows y el botón del tema no dice cuál está activo.
- [x] 5.17 P-106 · El árbol vacío o filtrado sin resultados sólo informa en el contador del pie, sin mensaje central ni acción.
- [x] 5.18 P-107 · Los botones sólo de icono no tienen nombre accesible: dependen del ToolTip y no hay ningún AutomationProperties.Name.
- [x] 5.19 P-108 · El filtro activo (píldora) ignora PrimarioTexto: el texto queda oscuro sobre azul en claro y los iconos se pierden sobre el relleno.
- [x] 5.20 P-109 · Marcar o quitar una conexión de favoritas exige abrir el editor completo; el menú contextual no tiene la opción.

## 6. Ventanas secundarias (`ventanas-secundarias`)

- [x] 6.1 P-04 · El editor de túneles borra o edita un túnel activo sin confirmar ni detenerlo: el reenvío queda vivo, invisible y con el puerto ocupado.
- [x] 6.2 P-30 · Diálogo de servidor desconocido: dos botones con IsDefault y Enter ambiguo.
- [x] 6.3 P-31 · Textos truncados con puntos suspensivos o MaxWidth sin ayuda emergente en estados, rutas y errores remotos.
- [x] 6.4 P-32 · MessageWindow corta los mensajes largos a 320 px sin desplazamiento ni copia, y no distingue severidad ni estilo destructivo.
- [x] 6.5 P-35 · Editores con altura por contenido, sin tope ni desplazamiento, pueden dejar los botones fuera de pantalla.
- [x] 6.6 P-44 · Ventanas sin Esc, Cancelar ni botón por defecto (editor de túneles, clave maestra, muestra de iconos) y error de clave maestra fuera de la ventana.
- [x] 6.7 P-46 · Visor de texto: la búsqueda roba el foco al campo tras la primera coincidencia.
- [x] 6.8 P-72 · Ordenar columnas de fecha, duración y tamaño ordena texto formateado, no valores.
- [x] 6.9 P-73 · El panel de túneles pierde la selección en cada refresco y deja Levantar y Bajar siempre habilitados.
- [x] 6.10 P-74 · Pegar clave privada: el error de guardado se oculta al instante y el texto pegado se pierde.
- [x] 6.11 P-75 · Quitar la clave maestra usa el MessageBox nativo con Aceptar por defecto en lugar de una confirmación destructiva.
- [x] 6.12 P-76 · Conflicto de nombres: Cancelar, Esc o la X sólo omiten el archivo y la subida continúa.
- [x] 6.13 P-77 · Los editores de conexión y de carpeta borran las contraseñas tras un guardado fallido y usan mensajes inconsistentes.
- [x] 6.14 P-110 · Pedir texto no valida: Renombrar acepta «../x» y el Aceptar vacío no explica nada.
- [x] 6.15 P-111 · Procesos: cada lectura reconstruye el árbol y pierde selección y posición de desplazamiento.
- [x] 6.16 P-112 · Instalador: las opciones de RadioButton se cortan porque la plantilla no ajusta líneas.
- [x] 6.17 P-113 · Formularios de edición sin foco inicial en el primer campo.

## 7. Versión y verificación

- [x] 7.1 `Directory.Build.props`, `README.md` y `CHANGELOG.md` en 0.3.1.
- [x] 7.2 La solución compila sin errores.
- [x] 7.3 La suite completa de pruebas pasa.
- [x] 7.4 Revisión independiente de lo implementado y corrección de lo que encuentre.
