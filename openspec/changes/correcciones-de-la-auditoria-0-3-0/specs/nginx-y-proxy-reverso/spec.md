## ADDED Requirements

### Requirement: Los comentarios al final de línea no entran en los valores de las directivas

El sistema SHALL ignorar, al leer la configuración de nginx, todo comentario que empiece con `#` al inicio de un token y fuera de comillas, tanto en la línea completa como al final de una sentencia, y SHALL tomar cada sentencia hasta el primer `;` fuera de comillas, de modo que los nombres, los puertos y la raíz no incluyan puntos y coma, almohadillas ni palabras del comentario, y que una llave dentro de un comentario no altere la profundidad de los bloques (P-19).

#### Scenario: Puerto seguido de un comentario

- **WHEN** el server declara `listen 80; # http`
- **THEN** el sitio muestra el puerto 80 y no queda con los puertos vacíos

#### Scenario: Nombres seguidos de un comentario

- **WHEN** el server declara `server_name app.example.com www.example.com; # prod`
- **THEN** los nombres son únicamente `app.example.com` y `www.example.com`, sin `;`, sin `#` y sin `prod`

#### Scenario: Raíz seguida de un comentario

- **WHEN** el server declara `root /var/www/app; # web`
- **THEN** la raíz del sitio es `/var/www/app`, sin el punto y coma

#### Scenario: Llave dentro de un comentario

- **WHEN** una línea termina con un comentario que contiene `{` o `}` y hay otros server a continuación
- **THEN** cada server siguiente se lee por separado y ninguno se funde con el anterior

### Requirement: Las directivas se reconocen por la palabra completa

El sistema SHALL reconocer `server_name`, `listen` y `root` sólo cuando la primera palabra de la sentencia coincide exactamente con la directiva, y SHALL quitar las comillas de los valores leídos (P-19).

#### Scenario: Directiva con prefijo común

- **WHEN** el server declara `server_name_in_redirect off;`
- **THEN** no se agrega ningún nombre al sitio por esa línea

#### Scenario: Valor entre comillas

- **WHEN** el server declara `root "/var/www/mi sitio";`
- **THEN** la raíz del sitio es `/var/www/mi sitio`, sin las comillas

### Requirement: Las directivas del server se leen sólo en su nivel

El sistema SHALL leer `server_name`, `listen` y `root` únicamente como hijos directos del bloque `server`, de modo que el `root` de un `location` o de un `if` no reemplace el del server (P-20).

#### Scenario: Root dentro de un location

- **WHEN** un server de proxy sin `root` propio tiene un `location /.well-known/acme-challenge/` con `root /var/www/letsencrypt;` en una línea aparte
- **THEN** el sitio no tiene raíz y no se muestra como sitio estático con esa ruta

#### Scenario: Root del server y del location

- **WHEN** un server declara `root /var/www/app;` y más abajo un `location` declara su propio `root`
- **THEN** la raíz del sitio es `/var/www/app`

### Requirement: Un server escrito en una línea se lee completo

El sistema SHALL procesar las sentencias que siguen a la primera `{` del server, separadas por `;`, aunque el bloque abra y cierre en la misma línea, y SHALL acumular `server_name` en todas las líneas hasta el `;` que cierra la sentencia (P-20).

#### Scenario: Server en una sola línea

- **WHEN** la configuración trae `server { listen 80 default_server; server_name a.example.com; return 444; }` en una línea
- **THEN** el sitio figura con el nombre `a.example.com` y el puerto 80

#### Scenario: server_name en varias líneas

- **WHEN** `server_name example.com` está en una línea, `www.example.com` en la siguiente y `api.example.com;` en otra
- **THEN** el sitio muestra los tres nombres

### Requirement: Los server de stream y mail no figuran como sitios web

El sistema SHALL llevar el bloque padre de cada server y SHALL excluir de la lista de sitios web los server que viven dentro de `stream` o de `mail` (P-20).

#### Scenario: Server dentro de stream

- **WHEN** la configuración trae `stream { server { listen 5432; proxy_pass 192.0.2.20:5432; } }` además de sitios HTTP
- **THEN** el panel lista sólo los sitios HTTP y no aparece una fila con el puerto 5432

#### Scenario: Server dentro de mail

- **WHEN** la configuración trae un server dentro de `mail`
- **THEN** ese server no aparece en la lista de sitios web

### Requirement: Cada listen conserva TLS, dirección y server por omisión

El sistema SHALL guardar por cada `listen` su dirección, su puerto, si lleva `ssl` o `quic` y si es `default_server`, SHALL mantener la lista de puertos sin modificadores, SHALL tomar el puerto 80 cuando el `listen` no trae número y cuando el server no tiene `listen`, y SHALL mostrar el server sin nombre ni puerto propios en lugar de descartarlo (P-21).

#### Scenario: Listen con ssl y http2

- **WHEN** el server declara `listen 8443 ssl http2;`
- **THEN** el sitio registra el puerto 8443 como escucha TLS y la lista de puertos contiene 8443 y ningún modificador

#### Scenario: Listen sin número

- **WHEN** el server declara `listen 127.0.0.1;`
- **THEN** el sitio registra la dirección `127.0.0.1` con el puerto 80

#### Scenario: Server sin listen

- **WHEN** el server declara sólo `server_name x.example.com;`
- **THEN** el sitio figura con el puerto 80

#### Scenario: Server por omisión

- **WHEN** el server declara `listen 80 default_server;`
- **THEN** la fila del sitio lo marca como server por omisión

### Requirement: El candado sale del TLS declarado y no del puerto 443

El sistema SHALL marcar un sitio como seguro cuando alguno de sus `listen` lleva `ssl` o `quic`, o cuando el server declara `ssl_certificate`, y SHALL NOT deducirlo del puerto 443 ni de que el sitio tenga raíz (P-21).

#### Scenario: TLS en un puerto distinto de 443

- **WHEN** el server declara `listen 8443 ssl http2;` con `root /var/www/panel;`
- **THEN** el sitio se muestra con candado

#### Scenario: Puerto 443 sin ssl

- **WHEN** el server declara `listen 443;` sin `ssl` ni `ssl_certificate`
- **THEN** el sitio se muestra sin candado

### Requirement: Los include del volcado se expanden dentro del server

El sistema SHALL guardar el texto de cada sección del volcado de `nginx -T` por ruta de archivo, y SHALL sustituir cada `include` que cuelga directamente de un server por el contenido de las secciones cuya ruta coincida, aceptando comodines `*` y `?`, resolviendo las rutas relativas contra la carpeta del archivo principal, con un tope de 8 niveles para cortar ciclos, sin expandir los `include` de un `location`, y SHALL mostrar el server cuyos datos no se pudieron leer en lugar de descartarlo (P-100).

#### Scenario: Listen en un snippet

- **WHEN** `server { include snippets/listen-ssl.conf; server_name app.example.com; }` y la sección `snippets/listen-ssl.conf` declara `listen 443 ssl;`
- **THEN** el sitio `app.example.com` muestra el puerto 443 con TLS

#### Scenario: Snippet que aparece después del server

- **WHEN** la sección del snippet viene en el volcado después de la del server que lo incluye
- **THEN** el include se expande igual

#### Scenario: Server hecho sólo de include y location

- **WHEN** el server es `server { include snippets/app.conf; location / { proxy_pass http://192.0.2.10:3000; } }` y el snippet declara el nombre y el puerto
- **THEN** el server figura con esos datos

#### Scenario: Include sin coincidencia o con ciclo

- **WHEN** un `include` no coincide con ninguna sección, o dos snippets se incluyen entre sí
- **THEN** el server figura con lo que sí se pudo leer, sin quedar en un bucle y sin desaparecer

### Requirement: El resaltador de nginx respeta la almohadilla dentro de una palabra

El sistema SHALL pintar como comentario un `#` sólo cuando abre un token, y SHALL NOT cortar la palabra que lo contiene en el visor de la configuración (P-99).

#### Scenario: Almohadilla dentro de una URL

- **WHEN** el visor muestra `proxy_pass http://192.0.2.10:3000/a#b;`
- **THEN** la palabra `http://192.0.2.10:3000/a#b` se pinta completa y el resto de la línea no se pinta como comentario

#### Scenario: Comentario tras un espacio

- **WHEN** una línea trae `# comentario` al inicio o después de un espacio
- **THEN** se pinta como comentario, como hasta ahora

### Requirement: El resaltador de nginx entiende las variables con llaves

El sistema SHALL pintar `${nombre}` completo como una sola variable, sin tratar sus llaves como llaves de bloque y sin pasar la palabra siguiente a directiva; si falta la llave de cierre antes del fin de la línea, SHALL conservar el comportamiento anterior, y el texto reconstruido a partir de los tramos SHALL ser igual al original (P-99).

#### Scenario: Variable con llaves

- **WHEN** el visor muestra `proxy_set_header X-Real ${remote_addr};`
- **THEN** `${remote_addr}` se pinta como variable y `remote_addr` no se pinta como directiva

#### Scenario: Variable en medio de una palabra

- **WHEN** el visor muestra `return 301 https://${host}$request_uri;`
- **THEN** la palabra no se parte en la llave y `host` no se pinta como directiva

#### Scenario: Regex entre comillas

- **WHEN** el visor muestra `location ~ "^/img/.{3}$" {`
- **THEN** el regex sigue pintándose como cadena

### Requirement: El panel muestra el mapa de cada dominio a sus locations y destinos

El sistema SHALL leer por cada server sus `location` con su modificador, su ruta y su acción (`proxy_pass`, `fastcgi_pass`, `grpc_pass`, `return`, `root` o `alias`) con el destino tal como está escrito, SHALL leer a nivel de archivo los `upstream` con sus servidores y sus marcas `weight`, `backup` y `down` y los `map`, y SHALL mostrar el panel como un árbol de dominio, server y ruta: un dominio junta los server que comparten algún `server_name`, cada server se rotula con sus puertos y cuelga de él una fila por location con su destino (P-17).

#### Scenario: Proxy a un upstream

- **WHEN** `app.example.com` tiene `location / { proxy_pass http://app_backend; }` y existe `upstream app_backend { server 192.0.2.10:8080 weight=3; server 192.0.2.11:8080 backup; }`
- **THEN** la fila de la ruta `/` muestra el destino `app_backend` resuelto a `192.0.2.10:8080` y `192.0.2.11:8080` con sus marcas

#### Scenario: Destino con variable

- **WHEN** un location declara `proxy_pass http://$destino;`
- **THEN** el destino se muestra como `dinámico: $destino` y no se intenta resolver más

#### Scenario: Server de redirección

- **WHEN** el server del puerto 80 sólo redirige a HTTPS
- **THEN** queda bajo su dominio como una fila sin rutas rotulada `80 → https`, con la redirección como destino

#### Scenario: Plegar el árbol

- **WHEN** el usuario pulsa «Plegar todo» o el triángulo de un dominio o de un server
- **THEN** se ocultan las filas que cuelgan de él, el árbol arranca desplegado y lo plegado se conserva al refrescar

#### Scenario: Ficha del dominio

- **WHEN** el usuario hace doble clic en un server o en una ruta
- **THEN** se abre la ficha de su dominio con ese server resaltado: escuchas, certificados, raíz, registros, upstreams y una tarjeta por server con sus rutas, y desde ella se abre el archivo de cada server en la línea donde empieza

#### Scenario: Sin abrir el archivo

- **WHEN** el usuario mira la tabla de un dominio que actúa como proxy
- **THEN** ve la ruta y el destino sin abrir el archivo en el visor

### Requirement: Los destinos del proxy se comprueban contra puertos y contenedores

El sistema SHALL resolver cada destino con una pieza pura que reciba los destinos ya leídos, los puertos en escucha y los contenedores ya leídos, y SHALL asignarle uno de los estados escucha (con proceso, pid y usuario), sin escucha, contenedor parado o con falla, upstream sin definir o remoto sin comprobar, respetando la dirección de escucha, coincidiendo por nombre o servicio de compose sólo cuando nginx corre en un contenedor, tratando el destino con variable y el socket unix como no comprobables, mostrando el resumen «N rutas, M rotas» sobre la tabla y marcando en ámbar el destino `127.0.0.1` cuyo puerto está publicado en todas las interfaces (P-02).

#### Scenario: Destino sin nadie escuchando

- **WHEN** un location declara `proxy_pass http://127.0.0.1:3000;` y ningún proceso escucha en ese puerto
- **THEN** la fila queda en estado sin escucha y se cuenta como ruta rota

#### Scenario: Servicio atado a otra dirección

- **WHEN** un servicio escucha en `192.0.2.5:3000` y el destino es `127.0.0.1:3000`
- **THEN** el destino no se considera atendido

#### Scenario: Contenedor parado

- **WHEN** el destino corresponde a un contenedor detenido
- **THEN** la fila queda en estado contenedor parado

#### Scenario: Upstream sin definir

- **WHEN** `proxy_pass http://no_existe;` y no hay ningún `upstream` con ese nombre
- **THEN** la fila queda en estado upstream sin definir

#### Scenario: Puerto publicado en todas las interfaces

- **WHEN** el destino es `127.0.0.1:8093` y el contenedor lo publica en `0.0.0.0`
- **THEN** el destino se marca en ámbar

### Requirement: Un destino de contenedor sólo se aplica al reenviador de Docker

El sistema SHALL etiquetar con el nombre de un contenedor únicamente la fila de puertos cuyo proceso es el reenviador de Docker, de modo que un proceso del host que escucha en el mismo número conserve su aplicación reconocida (P-101).

#### Scenario: Proceso del host con el mismo número de puerto

- **WHEN** un contenedor publica `127.0.0.1:8080->80/tcp` y un proceso del host escucha en `192.0.2.5:8080`
- **THEN** la fila del proceso del host no muestra el icono de Docker ni el nombre del contenedor

#### Scenario: Fila del reenviador

- **WHEN** la fila pertenece a `docker-proxy` y el puerto está publicado por un contenedor
- **THEN** la fila muestra el icono de Docker y el nombre del contenedor

#### Scenario: Proceso sin nombre

- **WHEN** la fila no tiene nombre de proceso o dice que no hay permiso para verlo
- **THEN** la fila no recibe la etiqueta de ningún contenedor

### Requirement: La lectura por archivos avisa que es aproximada y sigue los include

El sistema SHALL leer los archivos de configuración cuando `nginx -T` no rinde sitios resolviendo los `include` de forma recursiva con un tope de profundidad, tolerando comillas y un `include` que no está al inicio de la línea, SHALL partir del archivo de configuración que usa nginx y no de una ruta fija, SHALL ampliar el PATH del comando `nginx -T` igual que la detección, y SHALL informar la fuente de los datos y mostrar sobre la tabla «lectura aproximada: nginx -T no se pudo ejecutar» cuando el resultado salió de los archivos (P-22).

#### Scenario: Include de segundo nivel

- **WHEN** `nginx.conf` incluye `sites.d/*.conf` y esos archivos incluyen `vhosts/*.conf`
- **THEN** los sitios de `vhosts` aparecen en el panel

#### Scenario: Archivo que nginx no carga

- **WHEN** existe un archivo suelto en `sites-enabled` que ninguna configuración incluye
- **THEN** ese archivo no aparece como sitio publicado

#### Scenario: Include entre comillas

- **WHEN** `nginx.conf` declara `include "/etc/nginx/conf.d/*.conf";`
- **THEN** los archivos que coinciden se leen

#### Scenario: Resultado del respaldo

- **WHEN** los sitios salieron de la lectura de archivos
- **THEN** el panel muestra la marca de lectura aproximada y la cantidad de archivos leídos

### Requirement: Los diagnósticos de nginx -T llegan al panel

El sistema SHALL extraer de la salida de `nginx -T` las líneas `nginx: [emerg]`, `[alert]` y `[warn]` y la de `test failed`, con su archivo y línea, SHALL entregarlas junto con los sitios, SHALL reservar el mensaje de permisos para cuando la salida diga «permission denied» y en los demás fallos SHALL mostrar la salida recortada, y SHALL mostrar un único aviso sobre la tabla que reúna «nginx parado» y «la configuración no pasa nginx -t» (P-23).

#### Scenario: Configuración con error de sintaxis

- **WHEN** `nginx -T` termina con `nginx: [emerg] ... in /etc/nginx/sites-enabled/app.conf:12`
- **THEN** el panel muestra ese diagnóstico con el archivo y la línea sobre la tabla, aunque el respaldo por archivos haya rendido sitios

#### Scenario: Falla sin permiso

- **WHEN** `nginx -T` falla y la salida no dice «permission denied»
- **THEN** el mensaje muestra la salida recortada y no dice que se necesita root

#### Scenario: Falla por permiso

- **WHEN** la salida de `nginx -T` dice «permission denied»
- **THEN** el mensaje explica que hacen falta permisos

#### Scenario: nginx parado

- **WHEN** la detección informa que nginx está parado
- **THEN** el panel muestra la explicación del estado sobre la tabla y no presenta los dominios como publicados sin aviso

### Requirement: Un nginx fuera del PATH o dentro de un contenedor tiene su panel

El sistema SHALL resolver el binario y el archivo de configuración de nginx a partir del proceso vivo, descartando los procesos que pertenecen a un contenedor, SHALL tomar de la lista de contenedores los que corren una imagen reconocida como nginx y leer su configuración con `docker exec <contenedor> nginx -T` con el nombre del contenedor validado y escalando a sudo, SHALL NOT elegir contenedores por el puerto publicado, SHALL rotular en el panel de qué nginx salen los datos (el host o el contenedor) y SHALL mostrar un aviso claro cuando la lectura dentro del contenedor falla (P-18).

#### Scenario: nginx compilado fuera del PATH

- **WHEN** nginx corre desde `/usr/local/nginx/sbin` y `command -v nginx` no lo encuentra
- **THEN** el panel de nginx aparece y lee la configuración que usa ese proceso

#### Scenario: Proxy en un contenedor sin nginx en el host

- **WHEN** un contenedor de imagen nginx publica 80 y 443 y el host no tiene el binario
- **THEN** el panel de nginx aparece con los dominios de ese contenedor y rotula su origen con el nombre del contenedor

#### Scenario: Paquete instalado y proxy en Docker

- **WHEN** el host tiene el paquete instalado pero el proxy que atiende el tráfico corre en un contenedor
- **THEN** el panel rotula la fuente de cada lectura y no presenta la configuración por omisión del host como si fuera la del proxy

#### Scenario: Lectura en el contenedor que falla

- **WHEN** `docker exec` no puede ejecutar `nginx -T` en el contenedor
- **THEN** el panel muestra un aviso claro con el motivo

### Requirement: El doble clic abre el archivo del sitio ubicado en su server

El sistema SHALL rotular la ventana como «Archivo: <ruta>» y el resumen del panel como «ver el archivo de configuración», SHALL guardar la línea de inicio de cada server dentro de su archivo, contada desde su cabecera `# configuration file`, y SHALL abrir el visor posicionado en esa línea, y la comprobación de que hay un sitio elegido SHALL hacerse contra la ruta real guardada en la fila y no contra el texto mostrado (P-43).

#### Scenario: Título y resumen

- **WHEN** el usuario abre la configuración de un sitio
- **THEN** la ventana se titula «Archivo: <ruta>» y no dice «configuración efectiva»

#### Scenario: Archivo con varios server

- **WHEN** el usuario hace doble clic sobre un server de un `conf.d` que contiene diez server de `example.com`
- **THEN** el visor se abre posicionado en la línea donde empieza el server elegido

#### Scenario: Fila sin ruta

- **WHEN** la fila elegida no tiene archivo asociado
- **THEN** el panel avisa que hay que elegir un sitio y no ejecuta ninguna lectura

### Requirement: El panel muestra el vencimiento del certificado de cada dominio

El sistema SHALL leer `ssl_certificate` por server, incluido el heredado de `http` y varios por server, resolviendo las rutas relativas contra la carpeta de nginx y marcando como «dinámico» las rutas con variable, SHALL consultar con una sola consulta de sólo lectura el vencimiento y el sujeto de cada ruta única con `openssl x509`, con la ruta citada y escalando a sudo cuando no se pueda leer un certificado, SHALL mostrar una columna «Vence» con los días restantes en ámbar desde 30 días y en rojo desde 14 días o si ya venció, SHALL avisar cuando el dominio no figura en el SAN y SHALL NOT leer nunca `ssl_certificate_key` (P-24).

#### Scenario: Certificado por vencer

- **WHEN** `app.example.com` usa un certificado que vence en 5 días
- **THEN** la columna «Vence» muestra 5 días en rojo

#### Scenario: Certificado vencido

- **WHEN** el certificado ya venció
- **THEN** la columna lo muestra como vencido en rojo

#### Scenario: Dominio fuera del SAN

- **WHEN** el nombre del server no figura entre los nombres del certificado
- **THEN** la fila muestra un aviso de que el dominio no figura en el certificado

#### Scenario: Ruta con variable o ilegible

- **WHEN** `ssl_certificate` lleva una variable, o el certificado no se puede leer ni con sudo
- **THEN** la columna muestra «dinámico» o «no se pudo leer» y no un vencimiento inventado

#### Scenario: Clave privada

- **WHEN** el server declara `ssl_certificate_key`
- **THEN** el sistema no lee ese archivo

### Requirement: nginx se valida y se recarga desde el panel con confirmación

El sistema SHALL ofrecer un botón «Validar» que ejecuta `nginx -t 2>&1` con escalada a sudo y muestra la salida completa, y un botón «Recargar» que, previa confirmación destructiva que muestra el comando, ejecuta `nginx -t && nginx -s reload` como un único comando de modo que la recarga sólo ocurra si la validación de ese mismo momento salió bien, SHALL registrar sólo el verbo de la acción, SHALL NOT ofrecer reinicio, SHALL ejecutar con `docker exec <contenedor>` y el nombre validado cuando el nginx está en un contenedor y SHALL cambiar el texto del resumen que decía «sólo lectura» (P-25).

#### Scenario: Validar

- **WHEN** el usuario pulsa «Validar»
- **THEN** se muestra la salida de `nginx -t` sin modificar nada en el servidor

#### Scenario: Recargar con confirmación

- **WHEN** el usuario pulsa «Recargar»
- **THEN** aparece una confirmación destructiva con el comando exacto y no se ejecuta nada hasta que se acepte

#### Scenario: Recarga con configuración inválida

- **WHEN** el usuario confirma y `nginx -t` falla
- **THEN** nginx no se recarga y se muestra la salida del error

#### Scenario: Recarga cancelada

- **WHEN** el usuario cancela la confirmación
- **THEN** no se ejecuta ningún comando

### Requirement: Cada dominio abre su registro de accesos y de errores

El sistema SHALL leer `access_log` y `error_log` por server con el valor heredado de `http`, ignorando `off`, `syslog:` y las opciones de formato, SHALL ofrecer en el menú contextual de la fila «Registro de errores» y «Registro de accesos» sobre el visor de registros existente, con lectura inicial escalada a sudo y con el seguimiento en vivo escalado de forma explícita o, si no hay permiso, con el motivo por el que no sigue, SHALL filtrar con `grep -F` por el dominio sólo cuando el `log_format` incluye `$host` o `$server_name` y avisar que se muestra sin filtrar cuando no, y SHALL seguir con `docker logs -f` del contenedor cuando la ruta es `/dev/stdout` o `/dev/stderr` (P-42).

#### Scenario: Registro de errores de un dominio

- **WHEN** el usuario abre el menú de `app.example.com` y elige «Registro de errores»
- **THEN** se abre el visor de registros sobre el `error_log` del server, o sobre el heredado de `http` si el server no declara uno

#### Scenario: Registro compartido sin dominio en el formato

- **WHEN** el archivo es compartido y su `log_format` no incluye `$host` ni `$server_name`
- **THEN** el visor muestra el archivo sin filtrar y avisa que no está filtrado por dominio

#### Scenario: Registro a la salida estándar

- **WHEN** el `access_log` apunta a `/dev/stdout` y nginx corre en un contenedor
- **THEN** el visor sigue `docker logs -f` de ese contenedor

#### Scenario: Registro desactivado

- **WHEN** el server declara `access_log off;`
- **THEN** la opción de registro de accesos no se ofrece para ese dominio

#### Scenario: Seguimiento sin permiso

- **WHEN** el archivo de registro no es legible para el usuario y no se puede escalar
- **THEN** el visor explica por qué no puede seguirlo en vivo
