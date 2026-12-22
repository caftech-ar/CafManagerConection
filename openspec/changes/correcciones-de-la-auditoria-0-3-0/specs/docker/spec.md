## ADDED Requirements

### Requirement: Las acciones de compose escalan a sudo cuando el rechazo es el permiso del socket

El sistema SHALL reintentar con sudo una acción de compose cuando, quitadas las líneas de anuncio de los
pasos y las líneas vacías, lo único que quedó en la salida es la denegación de permiso sobre el socket de
Docker, y SHALL decidir por esa denegación y no por la frase exacta de una versión de Docker (P-07).

#### Scenario: Usuario con sudo fuera del grupo docker

- **WHEN** en un servidor 192.0.2.10 el usuario remoto tiene sudo pero no pertenece al grupo docker y
  confirma «Pull + up -d» sobre un stack
- **THEN** la acción se reintenta con sudo y termina con el resultado de compose, no con la denegación
  del socket

#### Scenario: Permiso denegado de otro origen

- **WHEN** compose falla con un permiso denegado que no es el del socket, o con salida adicional además
  de la denegación
- **THEN** la acción no se reintenta con sudo y se informa el error tal como salió

#### Scenario: Ningún paso llegó a empezar

- **WHEN** la salida contiene sólo la denegación del socket después del anuncio
- **THEN** el desenlace se interpreta como «no llegó a empezar» y no como un fallo de la acción

### Requirement: Las lecturas del destino, de la ficha del stack y de los servicios propagan el fallo de permiso

El sistema SHALL terminar con estado distinto de cero las lecturas de etiquetas del proyecto, de la ficha
del stack y de los servicios sin levantar cuando el comando de Docker que las alimenta fue rechazado, de
modo que el reintento con sudo se dispare y nunca se devuelva un resultado válido pero vacío (P-08).

#### Scenario: Doble clic en un stack sin permiso del socket

- **WHEN** el usuario abre la ficha de un stack en un servidor donde Docker exige sudo
- **THEN** la lectura se reintenta con sudo y la ficha muestra los servicios, o un error visible si
  también falla

#### Scenario: Destino de compose resuelto con permiso insuficiente

- **WHEN** se resuelve el destino de un stack y la consulta de contenedores es rechazada por permiso
- **THEN** no se obtiene un destino sin directorio de proyecto ni archivos de entorno: se escala o se
  informa el error antes de ejecutar ninguna acción

#### Scenario: Lista de servicios sin levantar

- **WHEN** la lectura de los servicios sin levantar falla por permiso
- **THEN** el fallo no se traga y la lista no queda vacía como si todos estuvieran levantados; un compose
  ausente en otro proyecto sigue sin descartar el resto

### Requirement: Detener, iniciar y reiniciar un contenedor esperan lo que Docker necesita

El sistema SHALL ejecutar las acciones iniciar, detener y reiniciar un contenedor con un límite de tiempo
propio y mayor que el de las lecturas del panel, de 60 segundos como mínimo, y SHALL decir en el mensaje
de tiempo agotado que la operación pudo haber terminado igual, refrescando el panel o recargando la ficha
también cuando la acción falla (P-12).

#### Scenario: Contenedor de cierre lento

- **WHEN** el usuario reinicia un contenedor que ignora SIGTERM y tarda más de 10 segundos en cerrar
- **THEN** la acción espera hasta terminar y se informa éxito, sin error de tiempo agotado

#### Scenario: El límite igual vence

- **WHEN** la acción supera el límite propio
- **THEN** el mensaje aclara que la operación pudo haber terminado en el servidor, y el panel o la ficha
  se actualizan con el estado real

### Requirement: Una acción fallida sobre un contenedor no vacía la tabla del panel

El sistema SHALL avisar con un diálogo sobre la ventana cuando falla una acción sobre un contenedor del
panel de Docker o del panel de supervisord, sin tocar la tabla, y SHALL refrescar la tabla igualmente
porque la acción pudo haber cambiado algo en el servidor; el error de la tabla queda sólo para las fallas
de lectura (P-64).

#### Scenario: Reinicio con permiso denegado

- **WHEN** el usuario confirma «Reiniciar contenedor» y la acción falla
- **THEN** aparece un aviso con el motivo, el árbol de stacks y contenedores sigue visible y se refresca

#### Scenario: Acción fallida en el panel de supervisord

- **WHEN** una acción sobre un proceso de supervisord falla
- **THEN** se avisa con un diálogo, la tabla no se vacía y se refresca

#### Scenario: Falla de lectura

- **WHEN** falla la lectura de contenedores al refrescar
- **THEN** se muestra el error en el pie del panel como hasta ahora

### Requirement: Se puede actualizar un solo servicio de un stack

El sistema SHALL ofrecer la acción «Actualizar este servicio (pull + up -d)» en el menú de un contenedor
que pertenece a un stack de compose y en la tarjeta del servicio de la ficha del stack, ejecutando sólo
`pull` y `up -d --no-deps` sobre ese servicio, con el nombre validado y entre comillas, con el servicio
presente en el anuncio y en el reconocimiento de los pasos, y con una confirmación que nombra el servicio
y aclara que el resto del stack no se toca (P-65).

#### Scenario: Actualizar sólo la web

- **WHEN** el usuario elige «Actualizar este servicio» sobre el servicio `web` de un stack con base y
  caché y confirma
- **THEN** se baja la imagen de `web` y se recrea sólo su contenedor, sin tocar los demás servicios

#### Scenario: Confirmación

- **WHEN** se abre la confirmación de la acción por servicio
- **THEN** nombra el servicio, dice que el resto del stack no se modifica y no repite el aviso de que
  arrancan los detenidos del stack entero

#### Scenario: Nombre de servicio inválido

- **WHEN** el nombre del servicio no cumple el patrón admitido
- **THEN** la acción se rechaza antes de ejecutar nada

#### Scenario: Acción ya en curso

- **WHEN** hay otra acción de compose en curso sobre el mismo proyecto
- **THEN** la acción por servicio espera su turno o se rechaza igual que las del proyecto entero

### Requirement: El registro en vivo del contenedor y del stack escala a sudo por permiso

El sistema SHALL armar el seguimiento en vivo del contenedor y del stack con una sonda de permiso
(`docker ps -q` sin privilegios y, si falla, `sudo -n` con el mismo comando), de modo que sólo escale por
permiso y no por cualquier salida distinta de cero, y SHALL mostrar «Docker necesita sudo en este
servidor» cuando el seguimiento no puede continuar por permiso, sin recomendar «Seguir en vivo» en la
ficha cuando el motivo de no leer el registro fue el permiso (P-13).

#### Scenario: Docker detrás de sudo sin contraseña

- **WHEN** el usuario toca «Seguir en vivo» en un servidor donde Docker exige sudo sin contraseña
- **THEN** el seguimiento arranca con sudo y muestra las líneas

#### Scenario: Docker detrás de sudo con contraseña

- **WHEN** sudo pide contraseña y el seguimiento no puede escalar
- **THEN** se muestra «Docker necesita sudo en este servidor» en lugar de «dejó de llegar el registro»

#### Scenario: Fallo que no es de permiso

- **WHEN** el contenedor no existe o el demonio se corta
- **THEN** no se reintenta con sudo ni se duplica la salida

#### Scenario: Consejo de la ficha

- **WHEN** el registro de la ficha no se pudo leer por permiso
- **THEN** la ficha no aconseja «Probá Seguir en vivo»

### Requirement: El registro se puede acotar por cantidad, ventana de tiempo, marcas de hora, texto y servicio

El sistema SHALL permitir, en el registro del contenedor y del stack, elegir cuántas líneas leer,
una ventana de tiempo («desde hace X»), mostrar marcas de hora y filtrar por texto del lado del servidor
sin distinguir mayúsculas y como texto literal, y SHALL permitir elegir un servicio del stack con el
nombre validado; el seguimiento del stack se abre con las últimas 200 líneas en un único canal, sin
hueco entre la lectura y el seguimiento, y la lectura separada queda sólo como respaldo cuando no hay
canal (P-15).

#### Scenario: Últimos 10 minutos con un texto

- **WHEN** el usuario pide los últimos 10 minutos de un contenedor de proxy filtrando « 502 »
- **THEN** se muestran sólo las líneas de esa ventana que contienen el texto, filtradas en el servidor

#### Scenario: Un servicio del stack

- **WHEN** el usuario elige el servicio `api` en el visor del registro del stack
- **THEN** sólo aparece el registro de ese servicio

#### Scenario: Ráfaga mientras se abre el visor

- **WHEN** el servicio escribe líneas mientras el visor del stack se abre
- **THEN** ninguna línea escrita entre la lectura y el seguimiento se pierde ni se repite

#### Scenario: Cierre del canal

- **WHEN** se cierra el visor con un filtro activo
- **THEN** no quedan procesos de lectura ni de filtro colgados en el servidor

#### Scenario: Texto con caracteres especiales

- **WHEN** el texto del filtro contiene comillas, espacios o símbolos del shell
- **THEN** se trata como texto literal y no se interpreta como comando

### Requirement: El seguimiento en vivo del contenedor se abre en el visor de registro

El sistema SHALL abrir «Seguir en vivo» de la ficha del contenedor en el visor de registro, con una
fuente de contenedor, no modal y con la ventana de la sesión como dueña, con tope de 5000 líneas, color
ANSI, búsqueda y copia, volcando las líneas por lote con un temporizador cercano a 200 ms y sin saltar
al final si el usuario subió a leer, y SHALL retirar de la ficha el seguimiento propio sin tope (P-14).

#### Scenario: Contenedor ruidoso

- **WHEN** el contenedor emite miles de líneas por minuto con el seguimiento abierto
- **THEN** el documento no supera el tope, las líneas más viejas se descartan y la interfaz sigue
  respondiendo

#### Scenario: Leer lo anterior mientras se sigue

- **WHEN** el usuario sube para leer líneas anteriores con el seguimiento activo
- **THEN** la vista no vuelve sola al final hasta que el usuario vuelva a bajar

#### Scenario: Usar otras pestañas

- **WHEN** el visor de registro está abierto
- **THEN** el usuario puede usar las demás pestañas de la sesión, y cerrar la ficha no cierra el visor

#### Scenario: Códigos de color

- **WHEN** una línea del registro trae códigos ANSI
- **THEN** se muestran como color y no como caracteres crudos

### Requirement: Reiniciar con el registro en vivo abierto conserva el seguimiento

El sistema SHALL recordar, antes de una acción sobre el contenedor, si el registro se estaba siguiendo y
marcar la acción como propia, de modo que el cierre del canal diga que el contenedor se detuvo o se
reinició en lugar de un texto de falla y no encienda el aviso de atención; si la acción fue Reiniciar y
salió bien, SHALL reabrir el seguimiento antes de recargar la ficha, y si fue Detener no lo reabre (P-96).

#### Scenario: Reinicio con el seguimiento abierto

- **WHEN** el usuario reinicia el contenedor desde la ficha con el seguimiento abierto
- **THEN** el seguimiento se reabre solo con las últimas 200 líneas y la vista no vuelve a las últimas 40

#### Scenario: Detener con el seguimiento abierto

- **WHEN** el usuario detiene el contenedor con el seguimiento abierto
- **THEN** se informa que el contenedor se detuvo, sin texto de falla ni aviso de atención, y no se reabre

#### Scenario: Reinicio sin seguimiento

- **WHEN** el usuario reinicia el contenedor sin el seguimiento abierto
- **THEN** el comportamiento no cambia

### Requirement: La ficha y el panel muestran el dominio y la ruta que el proxy publica

El sistema SHALL leer las etiquetas de regla de Traefik (`traefik.http.routers.*.rule`) de cada
contenedor y mostrarlas como dato «Dominio / ruta» en la ficha y como columna opcional en la tabla,
pidiendo las etiquetas de la ficha como JSON para no depender de separar por comas ni por signos igual
(P-92).

#### Scenario: Contenedor con regla de Traefik

- **WHEN** un contenedor tiene la etiqueta `traefik.http.routers.web.rule=Host(`app.example.com`) && PathPrefix(`/api`)`
- **THEN** la ficha muestra «Dominio / ruta» con esa regla completa, incluidas la coma y el signo igual
  que contenga

#### Scenario: Contenedor sin etiquetas de proxy

- **WHEN** un contenedor no tiene etiquetas de Traefik
- **THEN** no se muestra el dato en la ficha y la columna queda vacía

#### Scenario: Variables de entorno

- **WHEN** un contenedor configura su dominio con una variable de entorno
- **THEN** el sistema no lee el entorno del contenedor, para no exponer contraseñas

### Requirement: Los contenedores one-off no bloquean ni ensucian el stack

El sistema SHALL leer la etiqueta `com.docker.compose.oneoff` y excluir los contenedores creados con
`docker compose run` del destino de las acciones, de la lectura del stack y del conteo de servicios
esperados de las cabeceras; la discrepancia entre contenedores normales con directorios distintos sigue
bloqueando la acción, con un mensaje que dice cuál contenedor es el distinto y cómo quitarlo (P-63).

#### Scenario: One-off detenido con otro directorio

- **WHEN** existe un contenedor one-off detenido cuyo directorio de trabajo difiere del de los servicios
  y el usuario ejecuta «up -d» del stack
- **THEN** la acción se ejecuta sin bloquearse por ese contenedor

#### Scenario: One-off terminado con error

- **WHEN** un one-off terminó con código distinto de 0
- **THEN** el stack no queda en rojo ni cuenta ese contenedor como servicio esperado en falla

#### Scenario: Discrepancia entre servicios normales

- **WHEN** dos contenedores normales del mismo proyecto difieren en directorio de trabajo o en archivos
  de configuración
- **THEN** la acción se bloquea y el mensaje nombra el contenedor distinto y cómo quitarlo

### Requirement: La ficha del contenedor explica por qué murió o está unhealthy

El sistema SHALL leer en la ficha el código de salida, si fue terminado por falta de memoria, la hora de
fin, el error del estado, los límites de memoria y de CPU, la salida y el código del último chequeo de
salud y la racha de fallos, mostrando en el bloque «Estado» una frase como «terminó con código 137 (sin
memoria) hace 2 h», dejando el tiempo de actividad vacío cuando el contenedor no está corriendo y
acotando la salida del chequeo del lado del servidor, bajo la protección de un contenedor sin chequeo de
salud (P-16).

#### Scenario: Contenedor terminado por falta de memoria

- **WHEN** se abre la ficha de un contenedor terminado con código 137 y marcado como sin memoria
- **THEN** el estado dice que terminó con código 137 por falta de memoria y hace cuánto

#### Scenario: Contenedor detenido

- **WHEN** el contenedor no está corriendo
- **THEN** no se muestra «Arriba» con el tiempo desde el último arranque

#### Scenario: Contenedor unhealthy

- **WHEN** el contenedor tiene chequeo de salud y falló
- **THEN** la ficha muestra la salida y el código del último chequeo y la racha de fallos, recortada del
  lado del servidor

#### Scenario: Contenedor sin chequeo de salud

- **WHEN** el contenedor no declara chequeo de salud
- **THEN** la lectura no aborta y la ficha se muestra completa sin esos datos

#### Scenario: Límites de recursos

- **WHEN** el contenedor tiene límites de memoria o de CPU
- **THEN** se muestran junto a la métrica de consumo correspondiente

### Requirement: La ficha del contenedor no corre los campos cuando el comando trae tuberías o saltos de línea

El sistema SHALL leer el resumen del contenedor como un arreglo JSON de una línea, con cada campo y el
comando (ruta y argumentos por separado) como valores propios, de modo que un comando con `|` o con
saltos de línea no desplace el identificador, el digest ni la fecha de creación (P-40).

#### Scenario: Comando con tubería

- **WHEN** el comando del contenedor es `sh -c "a | b"`
- **THEN** el identificador, el digest y la fecha de creación muestran sus propios valores y el comando
  se ve completo

#### Scenario: Comando con varias líneas

- **WHEN** un argumento del comando contiene saltos de línea
- **THEN** no se pierden el identificador, el digest ni la fecha de creación

#### Scenario: Campos vacíos

- **WHEN** un campo viene vacío o como «<no value>»
- **THEN** se omite como hasta ahora

### Requirement: La solapa Recursos ofrece comandos y acciones de limpieza seguros

El sistema SHALL llevar el identificador real de cada imagen y volumen en la solapa Recursos y ofrecer en
el menú de cada fila «Copiar comando» con el borrado de ese recurso exacto; SHALL ofrecer además la
ejecución del borrado con una confirmación destructiva que muestre el comando y los elementos exactos,
con un límite de tiempo propio y largo y con el sudo que el panel ya resuelve, y una acción de limpieza de
caché sólo a nivel de cabecera (P-94).

#### Scenario: Copiar el comando de una imagen sin uso

- **WHEN** el usuario elige «Copiar comando» sobre una imagen sin uso
- **THEN** el portapapeles recibe el comando de borrado de esa imagen por su identificador real

#### Scenario: Borrar un volumen

- **WHEN** el usuario pide borrar un volumen
- **THEN** la confirmación destructiva lista el volumen exacto, advierte que es irreversible y, si trae
  etiqueta de compose, que «sin uso» puede significar sólo stack apagado

#### Scenario: Limpiar la caché

- **WHEN** el usuario elige limpiar la caché desde la cabecera de la clase
- **THEN** se pide confirmación destructiva con el comando, y las filas de caché no ofrecen borrado
  individual

#### Scenario: Nombre inválido

- **WHEN** el identificador de un recurso no cumple la validación propia del borrado
- **THEN** la acción se rechaza antes de ejecutar nada

### Requirement: Un servidor sin el plugin docker compose se explica en el panel

El sistema SHALL conservar el error de `compose ls` al refrescar el panel y mostrarlo en el resumen, y
cuando el error indica que compose no es un comando de docker SHALL deshabilitar las acciones de
proyecto con la explicación «este servidor no tiene el plugin docker compose», sin deshabilitarlas ante
otros errores como un tiempo agotado y sin soportar la sintaxis de docker-compose v1 (P-41).

#### Scenario: Servidor sin el plugin

- **WHEN** un servidor tiene sólo docker-compose v1 y el panel se refresca
- **THEN** el resumen muestra el motivo y el menú del proyecto deshabilita pull, up y demás con la
  explicación

#### Scenario: Tiempo agotado al listar proyectos

- **WHEN** `compose ls` vence por tiempo
- **THEN** el resumen muestra el error pero las acciones de proyecto siguen habilitadas

### Requirement: El mensaje de Docker rootless explica la causa posible

El sistema SHALL ampliar el mensaje de «Cannot connect to the Docker daemon» para decir que también
puede ser Docker rootless sin `DOCKER_HOST` o sin contexto activo, e indicar cómo comprobarlo desde el
terminal de la sesión; no detecta ni usa el socket rootless por su cuenta, porque eso exige reproducirlo
antes en un servidor rootless real (P-114).

#### Scenario: Demonio rootless sin DOCKER_HOST

- **WHEN** el cliente de la sesión apunta al socket por omisión y no puede conectar
- **THEN** el mensaje menciona la posibilidad de Docker rootless y cómo revisar `DOCKER_HOST` y el
  contexto activo

#### Scenario: Servicio detenido de verdad

- **WHEN** el demonio no corre
- **THEN** el mensaje sigue indicando que el servicio de Docker no está corriendo

### Requirement: Las líneas normales de un proxy no se clasifican como error

El sistema SHALL tratar el guion bajo como parte de la palabra en ambos bordes de `error`, y el punto, la
barra y el guion como parte de la palabra sólo cuando están pegados a una letra o dígito del otro lado,
mantener el signo igual como borde válido para `level=error` y exceptuar `error=` o `err=` seguido de
nil, null, none, false o 0 (P-93).

#### Scenario: Líneas normales

- **WHEN** el registro trae `GET /error.html`, `error_page 404 /404.html;`, `error_log /var/log/nginx/error.log;`
  o `error=nil`
- **THEN** se clasifican como normales: no salen en rojo, no suman al contador ni disparan el aviso

#### Scenario: Errores reales

- **WHEN** el registro trae `level=error msg=x`, `connection error.` o `[error] 1234#0`
- **THEN** se clasifican como error

### Requirement: La tabla de stacks y la de recursos no se reordenan por cabecera

El sistema SHALL deshabilitar el ordenamiento por cabecera de columna en el panel de contenedores y en la
solapa Recursos, para que un clic en CPU, Memoria o Tamaño no rompa la jerarquía de stacks y de clases,
sin tocar el estilo global ni los demás paneles (P-97).

#### Scenario: Clic en la cabecera CPU

- **WHEN** el usuario hace clic en la cabecera CPU o Memoria del panel de contenedores
- **THEN** las filas conservan el orden del árbol y cada servicio sigue bajo su stack

#### Scenario: Clic en la cabecera Tamaño

- **WHEN** el usuario hace clic en Tamaño en la solapa Recursos
- **THEN** las cabeceras de clase siguen junto a sus recursos

#### Scenario: Otros paneles

- **WHEN** el usuario hace clic en una cabecera de una lista plana de otro panel
- **THEN** ordena como hasta ahora

### Requirement: Con muchos stacks se puede plegar todo y ver sólo los que tienen problemas

El sistema SHALL ofrecer junto al buscador del panel de contenedores «Plegar todo / Desplegar todo» y un
conmutador «sólo con problemas», considerando con problemas al stack con menos servicios en marcha que
esperados (descontando los terminados con código 0 y los one-off) o con algún contenedor corriendo
unhealthy, con ese criterio como función pública que se prueba sin interfaz y compartida con la cabecera, y
sumando «N stack(s) con problemas» al resumen (P-98).

#### Scenario: Plegar todo

- **WHEN** el usuario elige «Plegar todo» con 20 stacks desplegados
- **THEN** quedan visibles sólo las 20 cabeceras, y «Desplegar todo» los muestra de nuevo

#### Scenario: Sólo con problemas

- **WHEN** el usuario activa «sólo con problemas»
- **THEN** se listan únicamente los stacks incompletos o con un contenedor unhealthy, y el resumen
  informa cuántos son

#### Scenario: Buscador activo

- **WHEN** hay texto en el buscador y «sólo con problemas» está activo
- **THEN** se aplican los dos filtros y el plegado se ignora mientras haya texto, como hasta ahora

#### Scenario: Contenedores sueltos

- **WHEN** hay contenedores sin stack con cabecera propia
- **THEN** «Plegar todo» también los pliega y el conmutador los evalúa con el mismo criterio

### Requirement: Se puede entrar a un shell dentro del contenedor desde el panel

El sistema SHALL ofrecer «Entrar al contenedor» en el menú del contenedor y en un botón de la ficha,
escribiendo en el prompt de la sesión, sin ejecutarlo, el comando
`docker exec -it NOMBRE sh -c 'command -v bash >/dev/null && exec bash || exec sh'` con el nombre
validado y entre comillas, y SHALL ofrecer también la variante con `sudo` porque el panel no sabe si
necesitó escalar (P-95).

#### Scenario: Entrar con las variantes

- **WHEN** el usuario elige «Entrar al contenedor» sobre un contenedor
- **THEN** el comando queda escrito en el prompt de la sesión, sin Enter, y el usuario lo ejecuta o lo
  edita

#### Scenario: Variante con sudo

- **WHEN** el usuario elige la variante con sudo
- **THEN** el comando escrito lleva `sudo ` al principio

#### Scenario: Nombre inválido

- **WHEN** el nombre del contenedor no es válido
- **THEN** no se escribe nada en el prompt y se avisa
