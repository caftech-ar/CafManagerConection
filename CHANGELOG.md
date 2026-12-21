# Historial de versiones

## 0.3.0

### Novedades

- **Nueva base visual**: colores y controles de WPF-UI, con fondos sólidos y el azul de siempre como
  acento, en tema claro y oscuro.
- **Árbol más compacto**, con filas de 22 px, líneas guía que muestran a qué grupo pertenece cada
  conexión y la rama de la conexión elegida resaltada.
- **Barra de la sesión flotante**: en RDP y en el terminal aparece arriba al centro al pasar el mouse
  por el borde superior, y se va a los 2 segundos de alejarlo. La sesión ya no pierde esa franja.
- **Un solo marco**: la sesión llena la tarjeta y sigue sus esquinas redondeadas.
- **Salida de compose compacta**: en `docker compose pull` y `up -d` cada servicio, contenedor y capa
  ocupa una línea que se actualiza en su lugar, con el avance de la descarga, el estado en color y las
  capas que ya estaban sumadas en un contador. «Copiar todo» copia la salida completa, sin compactar.
- **Arrastre accidental descartado**: en el árbol, soltar antes de medio segundo de haber apretado no
  mueve nada y lo avisa en la barra de estado.
- **Aviso mientras conecta un RDP**: la sesión muestra «Conectando con …» hasta que aparece el
  escritorio.
- **Aviso mientras abre una herramienta externa**: al abrir en Escritorio remoto, PuTTY, WinSCP o
  FileZilla, la barra de estado avisa que tarda unos segundos, y confirma cuando aparece su ventana.
- **Actualizar es sólo un icono**, con su ayuda emergente, en el inventario y en la ficha del
  contenedor.

### Corregido

- El texto del botón «Levantar» se veía oscuro sobre el azul.
- Mientras conectaba un RDP se veían líneas negras sobre la sesión.

## 0.2.3

### Novedades

- **Novedades al actualizar**: la primera vez que se abre una versión nueva se muestra lo que cambió
  desde la última que se abrió, sacado de este historial, con un botón para ver el historial
  completo. También se abre desde Preferencias › Acerca de. Reemplaza al aviso de texto fijo, que
  sólo aparecía si cambiaba la base.
- **Docker: pull y up -d sobre cualquier proyecto compose**, desde el menú contextual del proyecto o
  de sus contenedores: *docker compose pull*, *docker compose up -d* y *Pull + up -d*. Usa los
  archivos —todos, aunque el stack se haya levantado con varios `-f`—, el directorio y los archivos
  de entorno con que se levantó; confirma antes del `up -d` diciendo qué servicios arranca, avisa si
  el compose ya no existe o si los contenedores no coinciden, muestra la salida mientras llega en una
  conexión propia, se puede cancelar y refresca el inventario.
- **Docker: el panel es un árbol de stacks**, con los servicios colgando de su proyecto, grupos
  plegables, CPU y memoria sumados por stack, buscador, puertos separados en expuestos, locales e
  internos, y la imagen al final con el nombre completo en la ayuda emergente. Los trabajos que
  terminaron con código 0 van en gris como «terminó bien».
- **Ficha del stack** con doble clic sobre la cabecera: cómo se levantó, dependencias, redes, origen
  de cada imagen, los archivos compose tal como están en el servidor y coloreados, el registro de
  todos los servicios en vivo, y las acciones del stack. Un clic sobre un servicio abre la ficha
  de su contenedor.
- **Docker: reiniciar, detener e iniciar un stack** (`docker compose restart`, `stop` y `start`)
  desde el menú del proyecto y desde la ficha, con confirmación. No se ofrece `down`.
- **Docker: solapa Recursos** con el disco de Docker, imágenes, contenedores, volúmenes, redes y
  caché de compilación: tamaño, quién usa cada uno, en verde lo que se usa y en rojo lo que se podría
  liberar. Sólo lectura.
- **El mouse llega a las aplicaciones del servidor**: mc, htop, vim con `mouse=a` y tmux reciben
  clics, arrastre y rueda. Shift+arrastre sigue seleccionando.
- **Modificadoras como xterm**: Ctrl+flechas salta de palabra, Shift/Ctrl/Alt viajan en flechas,
  Home/End, Insert/Delete, Re Pág/Av Pág y F1–F12. Alt funciona como Meta con cualquier tecla.
- **La rueda desplaza less, man y vim** cuando están en pantalla alternativa.
- **Forma del cursor** a pedido de la aplicación (bloque, subrayado, barra), y contorno cuando el
  terminal no tiene el foco.

### Corregido

- Un servicio compose con `container_name` propio aparecía dos veces: con su contenedor y como
  «sin levantar». Ahora se lo relaciona por las etiquetas del contenedor.
- Ya no se imprime basura con las secuencias DCS/APC (vim, tmux) ni con `CSI > …` que vim manda al
  arrancar y que se aplicaban como atributos.
- Llenar la línea exacta dejaba una línea en blanco de más; el retroceso en el borde borraba el
  carácter equivocado.
- Los recuadros de mc, htop y dialog salían cortados o torcidos: ahora se dibujan a mano y alineados
  a la grilla.
- Los fondos de mc y htop quedaban a medio pintar: el borrado toma el color de fondo actual.
- Los colores de 24 bits claros salían mal.
- CJK y emoji ocupan dos columnas y los acentos combinados no corren el cursor.
- Redimensionar dentro de vim o htop dejaba la pantalla corrida al salir.
- Ctrl+F llega al servidor (less, vim, readline); la búsqueda del terminal pasa a Ctrl+Shift+F.
- Alt+F4 cierra la ventana aunque el foco esté en el terminal, y Alt con el numérico vuelve a armar
  los códigos Alt+0233 de Windows.
- El subrayado y el tachado ya no se cortan en los espacios.
- Con vim abierto, cambiar el historial en Preferencias se lo daba a la pantalla alternativa.

## 0.2.2

### Novedades

- **Catálogo de 250 iconos**, de Tabler, Simple Icons y Devicon, agrupados en veinte temas. Reemplaza
  al juego de dieciséis que había: ahora una conexión o una carpeta puede llevar el icono de su
  producto —Docker, PostgreSQL, nginx, Ubuntu— y no sólo un concepto genérico.
- **Selector de iconos con buscador y filtros**, en lugar del panel de cuadrados. Busca por nombre,
  etiqueta y sinónimos, sin distinguir acentos ni mayúsculas, y acota por grupo y por familia.
  Reemplaza al panel de las ventanas de la conexión y de la carpeta.
- **Catálogo completo en Preferencias**, para ver los iconos en los seis tamaños y en cualquiera de
  los diez colores, en los dos temas.
- **Los paneles de procesos y de aplicaciones muestran el logo del producto** cuando se lo reconoce:
  nginx, PostgreSQL, Redis, Docker, Java o Python dejan de dibujarse con un icono genérico.
- **Iconos en los paneles de la sesión.** Docker y supervisord muestran qué es cada contenedor y cada
  proceso, además de cómo está; nginx marca si el sitio es seguro; túneles muestra si está levantado;
  y lo que no se reconoce lleva un icono genérico apagado en vez de un hueco que desarmaba la
  columna.
- **Iconos en las acciones.** Los filtros de SSH y RDP emparejan con el de Favoritas, el menú del
  árbol quedó completo, y los botones de barra y los destructivos llevan el suyo. Se fue el último
  emoji que hacía de icono.
- **Toda la iconografía pasó a trazo.** Los iconos del árbol, las barras, los menús y los paneles se
  dibujan desde el catálogo; no queda ninguna geometría escrita a mano en el repositorio.

## 0.2.1

### Novedades

- **Franja de métricas en las sesiones SSH.** Al pie del terminal, con uso de CPU, memoria y disco
  del servidor, su distribución, tráfico de red, carga y tiempo encendido. Se refresca cada cinco
  segundos, con un gráfico de las últimas muestras en CPU y memoria. Viene activa; se apaga en
  Preferencias → Sesiones o por conexión desde su editor.
- **Bitácora de las sesiones SSH.** Todo lo que pasa por el terminal se escribe a un archivo a medida
  que ocurre, sin depender del historial de desplazamiento. Un archivo por sesión, con el host
  adelante para que las del mismo equipo queden juntas. Purga por antigüedad al arrancar. Viene
  activa; se apaga en Preferencias → Sesiones o por conexión.
- **Visor de bitácoras**, en su propia pestaña: listado por fecha, filtro por conexión, lectura del
  contenido desde el final en tramos y búsqueda dentro del archivo.
- **Ping de un subárbol**, en su propia pestaña. Cada equipo se prueba con ICMP y con una conexión a
  su puerto, en paralelo y con concurrencia acotada; el resultado combinado distingue «vivo», «sin
  servicio» —responde el equipo pero el puerto no abre—, «sin respuesta» y «no resuelve el nombre».
  Cada fila se despliega para probar el resto de los puertos configurados de esa conexión: el de su
  dirección web y los extremos de sus túneles.
- **Abrir una conexión RDP en el cliente de Windows**, desde el menú del árbol y desde la barra de la
  sesión, igual que SSH en PuTTY. Cada herramienta externa declara qué protocolos atiende.
- **Elección del instalador al actualizar.** El aviso de versión nueva muestra los instaladores
  publicados con su tipo, su tamaño y qué precisa cada uno, y marca cuál está instalado.
- **Aviso de novedades** la primera vez que una instalación existente arranca con esta versión.
- **Volver a pedir la contraseña de sudo** desde la barra de la sesión, sin reconectar.

### Correcciones

- Las sesiones SSH se abrían pidiendo un pseudo-terminal de 80×24 —el tamaño con el que nace el
  control, leído antes de medirlo—, así que el servidor dimensionaba su bienvenida a 24 filas y el
  prompt quedaba a media pantalla.
- Al achicar el alto del terminal se conservaban las primeras filas y se descartaban las últimas, con
  el prompt entre ellas, sin mandarlas al historial.
- Al angostar el terminal se perdía lo que cada línea tenía más allá del borde derecho, y no volvía al
  ensanchar. El ancho de lo guardado ya no baja.
- La selección del terminal estaba atada a la fila de pantalla: al arrastrar más allá del borde, lo
  que salía de la vista no quedaba seleccionado y se copiaba incompleto. Ahora se ancla a la línea.
- Desplazar el historial con la rueda, el teclado o la barra suelta la selección activa.
- Enter no confirmaba los avisos y confirmaciones: el botón predeterminado era cancelar. Ahora Enter
  ejecuta lo que el diálogo propone, salvo en lo que destruye —eliminar, borrar, sobrescribir, aceptar
  una huella de host nueva—, donde el predeterminado es la opción que no rompe nada.
- El editor de conexiones no aplicaba la carpeta del padre al crear una conexión nueva, así que se
  guardaba en una carpeta distinta a la de su padre.
- Escribir a mano el puerto por omisión del protocolo se guardaba como «heredar», y no había forma de
  forzar el puerto estándar en una conexión cuya carpeta define otro.
- La preferencia «Abrir en ventana propia» de una conexión RDP se borraba sola cuando un traslado de
  ventana salía bien. Que el traslado corte la sesión pasó a ser un ajuste de la aplicación: es una
  propiedad del equipo, no de la conexión.
- La fecha de última conexión no se mostraba en el árbol.
- El visor de bitácoras mostraba el listado pero no el contenido: el campo heredaba el alto fijo del
  estilo de `TextBox` y el archivo entraba en 32 píxeles.

### Cambios de comportamiento

- `SessionFailureReason.CertificateUntrusted` se da de baja: nada lo escribía y ninguna fila del
  historial lo usaba.
- Los túneles automáticos se levantan con `TunnelHost.StartAutoAsync`: un túnel que falla ya no corta
  a los demás y se informan todos los errores.
- La purga de bitácoras sólo borra archivos con el nombre y el sello que genera la aplicación, y no
  corre con la bitácora apagada.
- La contraseña de sudo se sigue pidiendo una sola vez por sesión; habilitar otro intento es explícito.

### Interfaz

- **Modos de pestaña**: lineal con desplazamiento, lineal con desplegable de sobra, o envuelto en
  varias filas. Se cambia sin reabrir las sesiones.
- **Opciones de pantalla RDP**: rendimiento (`PerformanceFlags` y tipo de red), escala de escritorio y
  de dispositivo por el ámbito extendido, resolución dinámica separada del escalado de píxeles, y
  programa inicial con directorio de trabajo, opcionalmente como RemoteApp.
- **Secretos en edición**: se indica si hay contraseña guardada y un ícono la revela por el mismo
  camino que «Copiar contraseña».
- El método de autenticación SSH pasa a «Clave privada» al definir o pegar una clave.
- Las pestañas dejaron de ser sólo sesiones: las de herramienta no cuentan para el título ni para el
  aviso de cierre.

### Modelo de datos

- **Usuario y puerto de carpeta por protocolo** (`rdp_username`/`ssh_username`/`web_username` y
  `rdp_port`/`ssh_port`/`web_port`). La conexión hereda el de su protocolo; el propio sigue ganando.
- **Migración 004** (irreversible, como todas): backfill del usuario y el puerto compartidos a las
  columnas por protocolo y baja de los compartidos; `CHECK` de rango en los puertos, de JSON válido en
  `custom_fields`, de no vacío en `name`, `host` y `url`, y de coherencia entre `outcome` y
  `failure_reason`; `connections` suma `es_rapida` y pierde `documentation_url` y
  `last_connected_at`, y las notas que dejó el importador viejo —«Importado de Rdm como …»— se
  vacían; `rdp_settings` pierde `fit_to_tab` y `start_full_screen` pasa a
  `abre_en_ventana_propia`; `ssh_settings` pierde `encoding`; `ssh_tunnels` pierde `sort_order`.
- El motor de migraciones recrea tablas sin perder filas hijas, sólo aparta la base ante corrupción
  real (`SQLITE_CORRUPT` y `SQLITE_NOTDB`) y avisa antes de crear una nueva.

### Interno

- Colector de métricas liviano para la franja: cinco lecturas de `/proc` por vuelta, `df` una vez por
  minuto y `/etc/os-release` una sola vez al conectar. El panel de Estado conserva el suyo, de 26
  tramos.
- Se borran 13 símbolos que aparecían una sola vez en el repositorio, cuatro convertidores y un estilo
  sin usar, dos referencias de proyecto que no se usaban, y `ArbolDeProcesos` y `TopProcessesParser`,
  reemplazados por `IndiceDeProcesos` y `ColectorDeProcesos`.
- Guardianes nuevos sobre el código: toda confirmación con verbo de borrado lleva su marca, y todo
  campo de texto de varias líneas declara su alto.

## 0.2.0

Versión inicial.
