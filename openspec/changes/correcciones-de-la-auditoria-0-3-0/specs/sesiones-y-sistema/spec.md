## ADDED Requirements

### Requirement: La bajada de carpetas por SFTP no escribe fuera del destino elegido

El sistema SHALL validar cada nombre remoto antes de combinarlo con la carpeta local de destino, omitiendo
los nombres vacíos, los que son "." o "..", los que contienen separadores, unidad o caracteres inválidos
para un nombre de archivo de Windows, y SHALL comprobar además que la ruta completa resultante quede dentro
de la carpeta raíz de la bajada antes de crear carpetas o archivos; las entradas omitidas se cuentan y se
informan en el resultado de la transferencia, sin renombrarlas, y cuando la carpeta remota bajada es la raíz
"/" su contenido se baja directamente dentro de la carpeta local elegida (P-06).

#### Scenario: Nombre con separadores o unidad

- **WHEN** se baja una carpeta de 192.0.2.10 que contiene un archivo llamado `..\..\x.bat` y otro llamado `C:\x\y.txt`
- **THEN** ninguno de los dos se escribe, el resto de la carpeta se baja dentro del destino elegido y el resultado informa 2 entradas omitidas

#### Scenario: Nombre válido en Linux e inválido en Windows

- **WHEN** la carpeta remota contiene una entrada llamada `a:b` o `x*`
- **THEN** la entrada se omite y se cuenta, y la bajada del resto no se aborta

#### Scenario: Carpeta raíz de un SFTP enjaulado

- **WHEN** se baja el nodo raíz "/" a una carpeta local cualquiera
- **THEN** los archivos y subcarpetas quedan dentro de esa carpeta local y nada se escribe en la raíz de la unidad

#### Scenario: No se crean carpetas fuera del destino

- **WHEN** una subcarpeta remota tiene un nombre que resolvería fuera de la carpeta raíz de la bajada
- **THEN** esa subcarpeta no se crea localmente y la bajada cancelada a mitad de camino no deja carpetas fuera del destino

### Requirement: El panel de archivos distingue la conexión perdida de una carpeta vacía

El sistema SHALL informar que se perdió la conexión SFTP cuando se pide el listado de una carpeta sin
conexión, en lugar de devolver un listado vacío, SHALL mostrar en el resumen del panel el aviso de conexión
perdida con la posibilidad de reconectar sin recrear el panel, y SHALL fijar en el cliente SFTP el mismo
intervalo de keep-alive que usa la conexión de la consola (P-52).

#### Scenario: Listado sin conexión

- **WHEN** el servidor de 192.0.2.30 cierra la conexión SFTP y se expande una carpeta
- **THEN** el resumen del panel dice que se perdió la conexión y no muestra "0 carpeta(s), 0 archivo(s)"

#### Scenario: Reconectar desde el panel

- **WHEN** el panel muestra el aviso de conexión perdida y el usuario pide reconectar con el servidor ya disponible
- **THEN** se abre una conexión SFTP nueva, la carpeta se vuelve a listar y el aviso desaparece

#### Scenario: Keep-alive del cliente SFTP

- **WHEN** se crea el cliente SFTP de una sesión cuya conexión tiene un intervalo de keep-alive configurado
- **THEN** el cliente SFTP usa ese mismo intervalo

### Requirement: Un cliente nuevo de TunnelHost no deja huérfano al anterior

El sistema SHALL serializar el arranque, la detención y la liberación de los túneles de modo que dos
arranques concurrentes compartan un único cliente SSH, SHALL asignar el cliente al anfitrión sólo cuando
conectó bien y liberarlo si la conexión falla, SHALL quitar y liberar el puerto agregado cuando su arranque
falla, y SHALL proteger con exclusión el registro de túneles activos que se toca desde el hilo de interfaz y
desde el pool (P-11).

#### Scenario: Doble arranque simultáneo

- **WHEN** se piden dos arranques del mismo túnel a 192.0.2.20:3306 antes de que termine la conexión
- **THEN** existe un solo cliente SSH conectado y un solo reenvío activo para ese túnel

#### Scenario: La conexión falla

- **WHEN** la conexión del cliente de túneles falla al arrancar un túnel
- **THEN** el cliente no conectado se libera y no queda asignado al anfitrión

#### Scenario: El puerto no arranca

- **WHEN** el reenvío se agrega al cliente pero su arranque lanza una excepción
- **THEN** el puerto se quita del cliente y se libera

### Requirement: Los túneles mantienen la conexión y avisan sus fallos

El sistema SHALL fijar en el cliente de túneles el intervalo de keep-alive que ya trae el pedido de la
conexión, sin parámetros nuevos, y SHALL avisar a la interfaz mediante el evento de cambio de estado cuando
un reenvío informa una excepción, mostrando el fallo antes que el estado activo (P-11).

#### Scenario: Túnel detrás de un firewall que corta ociosos

- **WHEN** un túnel activo permanece sin tráfico
- **THEN** el cliente envía keep-alive con el intervalo de la conexión

#### Scenario: Fallo de un reenvío

- **WHEN** el reenvío de un túnel activo informa una excepción
- **THEN** el panel de túneles se actualiza y muestra el mensaje de fallo en lugar de "activo"

### Requirement: Los clientes de comandos y de archivos liberan el anterior al reconectar

El sistema SHALL liberar el cliente previo, caído o fallido, antes de asignar uno nuevo en la conexión del
ejecutor de comandos remotos y de la sesión de archivos, SHALL liberar el cliente y el comando cuando el
seguimiento en vivo falla tras conectar y antes de arrancar, y SHALL liberar la sesión de archivos ya
conectada cuando el panel Archivos se descarta porque el usuario cambió de panel mientras se armaba (P-11).

#### Scenario: Reconexión del ejecutor

- **WHEN** el ejecutor de comandos se reconecta teniendo un cliente caído
- **THEN** el cliente caído se libera antes de crear el nuevo

#### Scenario: Falla al preparar el seguimiento

- **WHEN** el seguimiento en vivo conecta pero falla al crear o iniciar el comando remoto
- **THEN** el comando y el cliente propio del seguimiento se liberan

#### Scenario: Cambio de panel mientras carga Archivos

- **WHEN** el usuario cambia de panel antes de que termine de cargar el panel Archivos
- **THEN** la sesión de archivos ya conectada se libera y no queda referenciada

### Requirement: La franja de métricas no arranca tras detenerse

El sistema SHALL revalidar, tras esperar la lectura de identidad, que la franja de métricas no fue
detenida antes de suscribir el reloj y arrancarlo, usando el ejecutor y el token con que empezó la
preparación y no los campos de la vista (P-91).

#### Scenario: La pestaña se cierra durante la lectura de identidad

- **WHEN** se cierra la pestaña o se pulsa Reconectar mientras la franja espera la identidad del servidor
- **THEN** el reloj de la franja no se arranca y la vista no queda retenida por él

### Requirement: Cerrar una pestaña no reenvía cambios de estado de una vista dispuesta

El sistema SHALL ignorar los cambios de estado emitidos por una sesión RDP o SSH que ya no es la vigente de
la vista, anulando las referencias antes de disponerlas, de modo que cerrar una pestaña no reenvíe un estado
Desconectado a la ventana principal ni al administrador de sesiones, y SHALL detener el panel de procesos al
disponer la vista (P-91).

#### Scenario: Cierre de una pestaña RDP conectada

- **WHEN** se cierra una pestaña RDP conectada
- **THEN** la vista no actualiza su interfaz ni reenvía un cambio de estado durante el cierre

#### Scenario: Cierre de una pestaña SSH conectada

- **WHEN** se cierra una pestaña SSH conectada
- **THEN** el Desconectado emitido por la liberación de la sesión no llega a la ventana principal

### Requirement: El cierre de la ventana principal pide confirmación aunque la consulta ceda

El sistema SHALL cancelar el cierre de la ventana principal de forma síncrona al comenzar el manejo del
evento, antes de cualquier espera, y completar el cierre real sólo cuando el usuario lo confirma, de modo que
una consulta de túneles activos asíncrona nunca deje cerrar la ventana sin preguntar (P-91).

#### Scenario: La consulta de túneles tarda

- **WHEN** el usuario cierra la ventana y la consulta de túneles activos cede el control antes de terminar
- **THEN** la ventana no se cierra hasta que se responde la confirmación

#### Scenario: Cierre ya confirmado

- **WHEN** el cierre ya fue confirmado y se vuelve a invocar el cierre
- **THEN** la ventana se cierra sin volver a preguntar

### Requirement: La comparación de versiones ordena los prerelease por identificadores

El sistema SHALL comparar el sufijo de prerelease de una versión por identificadores separados por punto,
tratando los numéricos como números, y SHALL descartar el sufijo de compilación que sigue a "+" antes de
analizar la versión (P-91).

#### Scenario: Prerelease numérico

- **WHEN** se comparan 0.4.0-rc10 y 0.4.0-rc9
- **THEN** 0.4.0-rc10 se considera posterior a 0.4.0-rc9

#### Scenario: Etiqueta con sufijo de compilación

- **WHEN** se analiza una versión con sufijo "+" seguido de una compilación
- **THEN** el sufijo se descarta y la versión se analiza correctamente

### Requirement: El nombre de un proceso de supervisor no puede empezar con guion

El sistema SHALL aceptar como nombre de proceso de supervisor sólo los que empiezan con un carácter
alfanumérico, conservando "_", ".", ":", "-" y el asterisco de los grupos `grupo:*` en el resto del nombre
y limitando la longitud a 128 caracteres, de modo que un nombre no pueda interpretarse como opción de
supervisorctl (P-91).

#### Scenario: Nombre que empieza con guion

- **WHEN** se pide reiniciar o ver el registro de un proceso llamado `-f`
- **THEN** el nombre se rechaza y no se ejecuta ningún comando

#### Scenario: Grupo con asterisco

- **WHEN** se pide reiniciar `grupo:*`
- **THEN** el nombre se acepta y el comando se arma con él

### Requirement: Cuando el servidor cierra el canal de seguimiento se libera su conexión

El sistema SHALL liberar el canal y la conexión SSH propia del seguimiento del visor de registro cuando el
servidor cierra el canal, reutilizando el mismo cierre ordenado que se usa al detener el seguimiento (P-91).

#### Scenario: El contenedor seguido se detiene

- **WHEN** el visor sigue en vivo el registro de un contenedor y ese contenedor se detiene
- **THEN** se muestra que el servidor cerró el canal y la conexión SSH del seguimiento se desconecta y se libera

#### Scenario: Seguir de nuevo

- **WHEN** el usuario vuelve a pulsar Seguir después del cierre del canal
- **THEN** se abre una única conexión nueva y no quedan conexiones anteriores abiertas

### Requirement: La decisión de rechazo de una huella de host no se recuerda

El sistema SHALL recordar durante la vida de la vista sólo las decisiones de aceptar una huella de host, no
las de rechazar, de modo que cada intento de conexión iniciado por el usuario o por una conexión auxiliar
vuelva a mostrar el diálogo de huella, y SHALL presentar en el diálogo la huella conocida vigente de la
conexión y no la copiada al armar el pedido (P-10).

#### Scenario: Reintentar tras rechazar

- **WHEN** el usuario cierra con Cancelar el diálogo de huella de un host nuevo 192.0.2.10 y pulsa Reintentar
- **THEN** el diálogo de huella se muestra de nuevo

#### Scenario: Huella aprendida en la misma sesión

- **WHEN** la primera conexión guardó la huella A y una conexión auxiliar ve después una huella B
- **THEN** el diálogo se presenta como cambio de identidad, mostrando la huella A como conocida

#### Scenario: Aceptación recordada

- **WHEN** el usuario aceptó una huella y se abre una conexión auxiliar que ve la misma huella
- **THEN** no se vuelve a preguntar

### Requirement: La contraseña SSH incorrecta se avisa y tiene tope de intentos

El sistema SHALL llevar la cuenta de intentos del reintento por contraseña, pedir cada vuelta con su número
de intento y el aviso "Contraseña incorrecta." cuando la anterior falló, y terminar con el error de
contraseñas agotadas al alcanzar el mismo máximo de intentos que usa el camino interactivo de teclado, sin
lanzar excepciones para un fallo previsto (P-51).

#### Scenario: Segunda vuelta con contraseña equivocada

- **WHEN** en un servidor 192.0.2.10 que sólo ofrece contraseña se escribe una contraseña equivocada
- **THEN** el nuevo pedido indica el intento siguiente y el mensaje "Contraseña incorrecta."

#### Scenario: Se alcanza el tope

- **WHEN** se escriben contraseñas equivocadas hasta alcanzar el máximo de intentos
- **THEN** la conexión termina en error de contraseñas agotadas y no vuelve a preguntar

#### Scenario: Contraseña correcta

- **WHEN** la contraseña es correcta en cualquier intento
- **THEN** la conexión se establece y el contador no afecta a conexiones posteriores

### Requirement: Reconectar reconstruye los paneles de procesos, estado y puertos

El sistema SHALL, al desarmar una sesión para reconectar, descartar el monitor de procesos, el inventario
privilegiado, el resultado cacheado de la escalada de sudo, el motivo de fallo y la marca de puertos con
privilegios, y detener y anular el panel de procesos, de modo que tras reconectar esos paneles se
construyan sobre el ejecutor de comandos nuevo (P-57).

#### Scenario: Abrir Procesos tras Reconectar

- **WHEN** el enlace a 192.0.2.10 cae, el usuario reconecta y abre el panel de Procesos
- **THEN** la tabla muestra datos del servidor y no el texto de una excepción de objeto liberado

#### Scenario: Puertos con privilegios tras Reconectar

- **WHEN** se reconecta una sesión que tenía la lectura de puertos con privilegios activa
- **THEN** la marca vuelve a su valor inicial y la lectura usa el ejecutor nuevo

#### Scenario: Panel de procesos anterior

- **WHEN** se reconecta con el panel de procesos abierto
- **THEN** el reloj del panel anterior se detiene y no queda ningún reloj huérfano

### Requirement: El muestreo de los paneles sigue la visibilidad de la pestaña de sesión

El sistema SHALL muestrear los paneles de Procesos y de Estado sólo mientras la pestaña de sesión está
visible, reanudando el panel abierto al volver a la pestaña y deteniendo ambos al ocultarla, sin arrancar
nada cuando el panel lateral está cerrado ni dejar un reloj vivo tras reconectar (P-62).

#### Scenario: Volver a una pestaña con Procesos abierto

- **WHEN** el panel Procesos está abierto en la sesión de 192.0.2.10, el usuario pasa a otra pestaña y vuelve
- **THEN** la tabla vuelve a actualizarse

#### Scenario: Pestaña oculta con Estado abierto

- **WHEN** el panel Estado está abierto y su pestaña queda oculta
- **THEN** el panel deja de consultar por SSH hasta que la pestaña vuelve a verse

#### Scenario: Panel lateral cerrado

- **WHEN** la pestaña vuelve a verse y no hay panel lateral abierto
- **THEN** no se arranca ningún muestreo

### Requirement: El ejecutor de comandos remotos cumple su contrato de no lanzar

El sistema SHALL devolver siempre un resultado desde el ejecutor de comandos remotos, tomando el semáforo
fuera del bloque que lo libera, de modo que una llamada tras cerrar el ejecutor devuelva un fallo de sesión
cerrada, una llamada cancelada devuelva un resultado "Cancelado." distinto del de tiempo agotado, y el
cierre no libere el semáforo sino que marque un indicador que se comprueba al obtenerlo; la liberación sólo
corre si el semáforo fue obtenido (P-38).

#### Scenario: Ejecutar tras cerrar

- **WHEN** se ejecuta un comando en un ejecutor ya liberado
- **THEN** se devuelve un resultado de sesión cerrada y no se lanza ninguna excepción

#### Scenario: Token ya cancelado

- **WHEN** se ejecuta un comando con un token ya cancelado
- **THEN** se devuelve un resultado "Cancelado." y no un mensaje de tiempo agotado

#### Scenario: Tiempo agotado

- **WHEN** el comando excede su límite de tiempo sin cancelación del llamador
- **THEN** el resultado indica que se excedió el tiempo

### Requirement: El historial de conexiones registra el éxito de un reintento

El sistema SHALL anotar el éxito y la duración de una sesión que conecta después de un fallo ya anotado,
conservando ambas entradas, bajando la marca de anotado al pasar a Conectado y midiendo la duración desde esa
conexión y no desde la apertura de la sesión (P-39).

#### Scenario: Falla, reintenta y conecta

- **WHEN** una conexión SSH a 192.0.2.10 falla al abrir, el usuario pulsa Reintentar, conecta y cierra la pestaña
- **THEN** el historial tiene una entrada de fallo y una de éxito con la duración medida desde la conexión lograda

#### Scenario: Una sesión que nunca conectó

- **WHEN** una sesión falla y se cierra sin haber conectado nunca
- **THEN** se anota una sola entrada de fallo

### Requirement: Guardar la contraseña interactiva no reescribe la conexión

El sistema SHALL, al aceptar guardar la contraseña, escribir sólo el secreto en el almacén de credenciales y
marcar en memoria que la conexión tiene secreto, sin actualizar la conexión ni su configuración SSH en la
base, de modo que no se reviertan cambios hechos mientras la sesión estaba abierta (P-87).

#### Scenario: Conexión editada durante la sesión

- **WHEN** se abre una sesión SSH a 192.0.2.10 sin contraseña guardada, se renombra la conexión desde el árbol, se conecta y se acepta guardar la contraseña
- **THEN** la conexión conserva el nombre nuevo, su carpeta y su configuración SSH

#### Scenario: Reconexión con el secreto guardado

- **WHEN** se reconecta la sesión tras guardar la contraseña
- **THEN** la contraseña se lee del almacén de credenciales

### Requirement: La descarga del instalador se corta por inactividad

El sistema SHALL cortar la descarga del instalador cuando pasan 30 segundos sin recibir bytes, reiniciando
el plazo en cada lectura del cuerpo, y SHALL aplicar un límite fijo a la lectura del hash, convirtiendo el
corte en un resultado de fallo que rehabilita los botones del aviso de actualización (P-53).

#### Scenario: La red deja de entregar bytes

- **WHEN** la conexión con el servidor de releases se acepta y después no entrega datos
- **THEN** a los 30 segundos sin bytes la descarga devuelve un fallo y los botones del aviso se rehabilitan

#### Scenario: Descarga lenta pero continua

- **WHEN** la descarga recibe datos de forma continua aunque lenta
- **THEN** no se corta por inactividad

#### Scenario: Lectura del hash detenida

- **WHEN** la lectura del archivo de hash no responde dentro del límite fijo
- **THEN** la descarga devuelve un fallo

### Requirement: El instalador verificado queda retenido hasta su ejecución

El sistema SHALL abrir el archivo del instalador una sola vez con acceso de lectura que impide escribirlo o
borrarlo, calcular el hash sobre ese mismo flujo y mantenerlo retenido hasta que el proceso del instalador
arranca, y SHALL quitar los separadores de ruta del nombre del archivo que llega de la release antes de
construir la ruta de descarga (P-60).

#### Scenario: Reemplazo tras la verificación

- **WHEN** otro proceso intenta escribir o borrar el instalador verificado antes de que se lance
- **THEN** la operación falla porque el archivo está retenido

#### Scenario: Nombre con separadores

- **WHEN** el nombre del archivo de la release contiene separadores de ruta
- **THEN** el archivo se guarda en la carpeta de actualizaciones con sólo el último segmento del nombre

#### Scenario: Después de lanzar el instalador

- **WHEN** el proceso del instalador ya arrancó
- **THEN** la retención se libera

### Requirement: Una base ilegible se aparta con su WAL y su SHM

El sistema SHALL mover junto con el archivo de base ilegible sus archivos auxiliares de registro de
escritura y de memoria compartida, con el mismo nombre de la copia apartada más su sufijo, de modo que la
copia pueda abrirse con su WAL; si el movimiento de alguno de esos dos archivos falla, SHALL registrar el
fallo y continuar con el arranque (P-88).

#### Scenario: Base ilegible con WAL y SHM

- **WHEN** el arranque detecta una base ilegible con sus archivos auxiliares presentes
- **THEN** la copia apartada y sus archivos auxiliares quedan juntos con el mismo nombre base y la base nueva se crea sin ellos

#### Scenario: Falla el movimiento del auxiliar

- **WHEN** no se puede mover el archivo de registro de escritura
- **THEN** el fallo se registra y el arranque continúa con una base nueva

### Requirement: El comando de supervisorctl no se arma con texto no validado

El sistema SHALL recibir del guion de detección el binario de supervisorctl y la configuración como dos
marcas separadas, validar cada una como ruta absoluta sin comillas, signo de dólar, acento grave, barra
invertida ni caracteres de control, descartar la marca que no cumpla y usar entonces supervisorctl a secas,
y armar el comando citando cada pieza con el citado POSIX, sin que el guion arme texto entre comillas dobles
(P-45).

#### Scenario: Configuración con sustitución de comandos

- **WHEN** un proceso local llamado supervisord declara la configuración `/tmp/x$(id>/tmp/pwn)` en el servidor 192.0.2.10
- **THEN** la marca se descarta, se usa supervisorctl a secas y ninguna expansión llega al comando ejecutado con sudo

#### Scenario: Ruta con espacios

- **WHEN** la ruta válida del binario o de la configuración contiene espacios
- **THEN** cada pieza se cita y el comando se ejecuta sobre esa ruta exacta

#### Scenario: Marca ausente

- **WHEN** el guion no emite ninguna marca de supervisorctl
- **THEN** se usa supervisorctl a secas

### Requirement: El resumen de subida informa los archivos fallidos y sus motivos

El sistema SHALL acumular el nombre y el motivo de cada archivo que falla al subir, sumar los fallidos de
cada carpeta transferida, y mostrar al final el resumen con la cantidad de subidos, la de con error y el
primer motivo, con el detalle completo en el texto de ayuda, escribiéndolo después de que termine la recarga
del listado para que no lo pise (P-54).

#### Scenario: Subida parcial

- **WHEN** se sube una carpeta de 10 archivos a 192.0.2.10 y 3 no tienen permiso de escritura
- **THEN** el resumen indica 7 subidos y 3 con error, con el primer motivo y el detalle completo en el texto de ayuda

#### Scenario: Fallan todos

- **WHEN** fallan todos los archivos de la subida
- **THEN** el resumen indica 0 subidos y el motivo del fallo

#### Scenario: Destino expandido

- **WHEN** la carpeta de destino está expandida y se recarga tras la subida
- **THEN** el resumen de la subida sigue visible después de la recarga

### Requirement: Un error al listar una carpeta remota se muestra en el panel

El sistema SHALL capturar los errores de listado de carpetas al expandir, recargar o abrir el panel por
primera vez, traducir el motivo y mostrarlo en el resumen del panel, y dejar la carpeta en un estado
reintentable sin el marcador "Cargando…", sin que el error llegue como un error inesperado de la aplicación
(P-56).

#### Scenario: Carpeta sin permiso de lectura

- **WHEN** se expande en la sesión de 192.0.2.30 una carpeta sin permiso de lectura
- **THEN** el resumen del panel muestra el motivo traducido y no aparece el diálogo de error inesperado

#### Scenario: Estado reintentable

- **WHEN** falla el listado de una carpeta y el usuario vuelve a expandirla
- **THEN** el listado se pide otra vez y el marcador "Cargando…" no permanece

#### Scenario: Apertura inicial

- **WHEN** falla el listado de la raíz al abrir el panel por primera vez
- **THEN** el motivo se muestra en el resumen del panel

### Requirement: La subida consulta la existencia sin bloquear la interfaz

El sistema SHALL consultar la existencia de un archivo remoto sin bloquear el hilo de interfaz, distinguiendo
tres estados (existe, no existe y no se pudo saber), contando el tercero como fallo de ese archivo con el
mensaje traducido y sin subirlo, y SHALL usar la misma consulta al asegurar un directorio remoto para no
convertir un fallo de consulta en un error de creación engañoso (P-55).

#### Scenario: Muchos archivos con latencia alta

- **WHEN** se arrastran 200 archivos al panel con 150 ms de latencia hacia 192.0.2.10
- **THEN** la interfaz sigue respondiendo durante las consultas

#### Scenario: No se pudo saber

- **WHEN** la consulta de existencia falla por un error de red
- **THEN** el archivo no se sube, se cuenta como fallido con el mensaje traducido y no se pisa nada

#### Scenario: Directorio remoto con consulta fallida

- **WHEN** la consulta de existencia de un directorio remoto falla
- **THEN** no se intenta crearlo y se informa el fallo de la consulta

### Requirement: Una descarga fallida conserva el archivo local previo

El sistema SHALL descargar cada archivo a uno temporal junto al destino y reemplazar el destino sólo cuando
la descarga termina bien, borrando en caso de error o cancelación únicamente el temporal, SHALL atrapar
también los errores de permisos al borrar para devolver siempre un resultado, y SHALL avisar antes de
reemplazar archivos existentes en las transferencias de carpetas, en bajada y en subida, ofreciendo omitir,
conservar ambos o reemplazar con la opción de aplicar a todos (P-90).

#### Scenario: El archivo remoto desapareció

- **WHEN** se baja config.json de 192.0.2.10 sobre una copia local existente y el archivo remoto fue borrado antes de empezar
- **THEN** la descarga falla y la copia local existente queda intacta

#### Scenario: Destino de sólo lectura

- **WHEN** el destino es un archivo de sólo lectura
- **THEN** la descarga devuelve un resultado de error en lugar de lanzar una excepción

#### Scenario: Carpeta con archivos ya existentes

- **WHEN** se baja o se sube una carpeta cuyos archivos ya existen en el destino
- **THEN** antes de reemplazar se pregunta por cada conflicto con las opciones de omitir, conservar ambos y reemplazar, y se puede aplicar la elección a todos

### Requirement: Reintentar desarma la sesión anterior

El sistema SHALL ejecutar el reintento de una sesión en estado Desconectado o en error mediante el mismo
camino de reconexión que desarma la sesión previa, con la guarda contra el doble clic y el aviso de cierre
de la conexión, de modo que no queden sin liberar el terminal, la sesión, la bitácora, el control RDP ni sus
contenedores, ni se dupliquen los suscriptores del reloj y del cambio de tamaño (P-58).

#### Scenario: Error de autenticación RDP

- **WHEN** una conexión RDP a 192.0.2.20 termina en error y el usuario pulsa Reintentar tres veces
- **THEN** cada intento libera el control y el contenedor del anterior y sólo queda uno vigente

#### Scenario: SSH cerrada con exit

- **WHEN** una sesión SSH a 192.0.2.10 termina por exit y el usuario pulsa Reintentar
- **THEN** el terminal y la bitácora anteriores se liberan, la bitácora conserva su último volcado y se abre una sola nueva

#### Scenario: Doble clic en Reintentar

- **WHEN** el usuario pulsa Reintentar dos veces seguidas
- **THEN** se ejecuta un único reintento

### Requirement: La contraseña copiada no entra al historial ni a la nube del portapapeles

El sistema SHALL publicar la contraseña copiada excluyéndola del historial del portapapeles de Windows, de
la sincronización a la nube y del procesamiento de monitores del portapapeles, SHALL conservar el borrado
del portapapeles activo tras el tiempo configurado, y SHALL atrapar todos los errores de acceso al
portapapeles al limpiar de modo que el temporizador nunca propague una excepción; el texto no secreto se
copia como hasta ahora (P-59).

#### Scenario: Copiar contraseña con historial activo

- **WHEN** el usuario copia la contraseña de 192.0.2.10 con el historial del portapapeles y la nube activados
- **THEN** la contraseña no aparece en el historial ni se sincroniza

#### Scenario: Limpieza automática

- **WHEN** pasa el tiempo configurado desde la copia y el portapapeles aún contiene la contraseña
- **THEN** el portapapeles se limpia

#### Scenario: El portapapeles está ocupado al limpiar

- **WHEN** otro proceso tiene abierto el portapapeles cuando corresponde limpiarlo
- **THEN** el temporizador no propaga ninguna excepción

#### Scenario: Copiar texto no secreto

- **WHEN** el usuario copia un texto que no es secreto
- **THEN** se copia como texto normal

### Requirement: Los argumentos de las herramientas externas no admiten inyección

El sistema SHALL validar el nombre de usuario de una conexión, al editarla, al importarla y en la conexión
rápida, rechazando espacios, comillas, guion inicial y longitudes excesivas, y rechazar rutas de clave
privada con comillas; SHALL pasar los argumentos al lanzar herramientas externas como lista y no como
cadena, entrecomillar siempre el usuario de PuTTY y dejar el destino al final tras el usuario; y SHALL
poner entre corchetes los hosts IPv6 al armar el destino de mstsc (P-89).

#### Scenario: Usuario con opciones embebidas

- **WHEN** se importa o se escribe en la conexión rápida el usuario `x -m C:\datos\notas.txt -l y` hacia 192.0.2.10
- **THEN** el usuario se rechaza y no se lanza ninguna herramienta con él

#### Scenario: Ruta de clave con comillas

- **WHEN** la ruta de clave privada contiene una comilla doble
- **THEN** la ruta se rechaza al validar la conexión

#### Scenario: Host IPv6 en mstsc

- **WHEN** se abre con mstsc una conexión con host IPv6 sin corchetes
- **THEN** el destino se arma con el host entre corchetes y el puerto

#### Scenario: Usuario válido en PuTTY

- **WHEN** se abre con PuTTY una conexión con usuario válido
- **THEN** el usuario viaja entrecomillado y el destino queda al final de la lista de argumentos

### Requirement: El desinstalador no borra carpetas que no son del producto

El sistema SHALL instalar en un subdirectorio con el nombre del producto cuando la carpeta elegida no
termina en ese nombre, SHALL hacer el borrado recursivo del directorio de instalación sólo cuando éste
termina en el nombre del producto y en otro caso borrar los archivos y subcarpetas conocidos del producto
sin recursión sobre el resto, y SHALL aplicar la misma comprobación antes de ejecutar el desinstalador de
una instalación anterior durante una actualización, limpiando por lista cuando la carpeta no es dedicada
(P-61).

#### Scenario: Carpeta compartida elegida

- **WHEN** el usuario elige D:\Herramientas como carpeta de instalación
- **THEN** el producto se instala en D:\Herramientas\ con el nombre del producto y el resto de la carpeta no se toca

#### Scenario: Desinstalar en una carpeta no dedicada

- **WHEN** se desinstala un producto instalado en una carpeta cuyo nombre no es el del producto
- **THEN** sólo se borran los archivos y subcarpetas conocidos del producto y los demás archivos permanecen

#### Scenario: Actualizar desde una instalación en carpeta compartida

- **WHEN** una actualización encuentra una instalación anterior en una carpeta no dedicada
- **THEN** no se ejecuta el desinstalador anterior y se limpia por lista de archivos conocidos

### Requirement: Disconnect de RDP lee el estado de conexión con su tipo real

El sistema SHALL leer la propiedad de estado conectado del control RDP como valor corto al desconectar, igual
que en el resto de la sesión, de modo que se pida el cierre ordenado del control cuando está conectado
antes de destruirlo (P-86).

#### Scenario: Cerrar una pestaña RDP conectada

- **WHEN** se cierra una pestaña RDP conectada a 192.0.2.20
- **THEN** se invoca el Disconnect del control antes de destruirlo

#### Scenario: Control ya desconectado

- **WHEN** se libera una sesión RDP cuyo control no está conectado
- **THEN** no se invoca el Disconnect del control y la liberación no lanza excepciones
