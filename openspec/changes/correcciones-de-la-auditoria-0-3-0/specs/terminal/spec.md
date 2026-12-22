## ADDED Requirements

### Requirement: El pegado descarta los caracteres de control

El sistema SHALL descartar del texto pegado el ESC, el DEL, los caracteres de control C0 salvo TAB y CR, y los caracteres de control C1, tanto con el modo de pegado entre marcas (bracketed paste) activo como sin él, de modo que el texto del portapapeles nunca pueda llevar la marca de cierre del pegado ni enviar controles al servidor (P-05).

#### Scenario: Marca de cierre dentro del texto pegado

- **WHEN** el portapapeles trae un ESC seguido de `[201~` y una línea con un comando, y se pega con el modo de pegado entre marcas activo
- **THEN** al servidor llega una sola marca de apertura y una sola de cierre, ambas propias del terminal, y ningún ESC proveniente del texto

#### Scenario: Controles sueltos

- **WHEN** se pega un texto que contiene Ctrl+C (0x03) y DEL (0x7f)
- **THEN** esos dos caracteres no se envían y el resto del texto llega completo

#### Scenario: TAB y saltos de línea

- **WHEN** se pega un texto con TAB y saltos de línea CRLF o LF
- **THEN** el TAB se conserva y cada salto llega como un único CR

#### Scenario: Confirmación de varias líneas

- **WHEN** se pega un texto de varias líneas sin el modo de pegado entre marcas
- **THEN** la confirmación de varias líneas cuenta las líneas del texto ya limpio

### Requirement: La salida masiva no bloquea la interfaz

El sistema SHALL encolar la salida que llega del servidor en una cola única del control y procesarla con un único drenaje pendiente en el hilo de interfaz, con un presupuesto de tiempo por tanda de unos 8 ms y reprogramado con una prioridad menor que la de la entrada, de modo que el teclado, el pintado y Ctrl+C se intercalen con la salida voluminosa y el primer trozo con poca carga se procese de inmediato (P-33).

#### Scenario: Salida voluminosa y Ctrl+C

- **WHEN** el servidor envía decenas de megabytes de salida y el usuario aprieta Ctrl+C
- **THEN** la tecla se atiende entre dos tandas de procesamiento sin esperar a que se vacíe lo acumulado

#### Scenario: Tanda que agota su presupuesto

- **WHEN** una tanda de procesamiento agota su presupuesto de tiempo con datos todavía en la cola
- **THEN** el drenaje cede el hilo y se reprograma para continuar con lo que queda, en el mismo orden de llegada

#### Scenario: Poca carga

- **WHEN** llega un trozo pequeño y no hay un drenaje pendiente
- **THEN** el trozo se procesa de inmediato, sin sumar latencia al eco de lo tecleado

#### Scenario: Escrituras desde la interfaz

- **WHEN** la propia interfaz escribe en el terminal mientras hay salida del servidor en cola
- **THEN** su texto queda detrás de lo ya encolado y no se adelanta

### Requirement: La escritura en el terminal no depende del handle ni del hilo que escribe

El sistema SHALL procesar siempre la salida en el hilo de interfaz que creó el control, sin depender de que el control tenga handle, procesando directo después de vaciar lo pendiente cuando la escritura ya viene de ese hilo y encolando con un único drenaje cuando viene de otro, y SHALL ignorar las excepciones por control destruido o liberado al publicar el drenaje, para que un cierre en medio no cuente como falla de la sesión (P-34).

#### Scenario: Pestaña sin handle

- **WHEN** una pestaña en segundo plano, cuyo control no tiene handle, recibe salida del servidor desde el hilo del lector
- **THEN** la salida se procesa en el hilo de interfaz y nunca en el hilo del lector

#### Scenario: Escritura en el hilo creador

- **WHEN** se escribe en el control desde el hilo que lo creó y hay datos encolados
- **THEN** primero se procesa lo encolado y después lo nuevo, y el efecto es visible al retornar la llamada

#### Scenario: Control destruido en medio

- **WHEN** el control se destruye mientras el hilo del lector publica el drenaje
- **THEN** no se propaga ninguna excepción al lector y la sesión no pasa a estado de error por ese motivo

### Requirement: La campana y el título remoto tienen efecto visible

El sistema SHALL mostrar un destello breve del control cuando el servidor envía BEL, y SHALL mostrar en la ayuda emergente de la pestaña el título que fija el servidor con OSC 0 o 2, sin sumarlo al nombre de la conexión que la pestaña muestra, tras quitarle los caracteres de control y acotarle el largo; además SHALL reiniciar el parpadeo del cursor para dejarlo encendido al teclear y al llegar salida (P-37).

#### Scenario: Campana

- **WHEN** el servidor envía BEL, por ejemplo un Tab sin coincidencias en el shell
- **THEN** el control muestra un destello breve y vuelve a su aspecto normal

#### Scenario: Título fijado por el servidor

- **WHEN** el servidor fija un título con OSC 0 o 2
- **THEN** la pestaña sigue mostrando sólo el nombre de la conexión y su ayuda emergente muestra el título, sin controles y con el largo acotado

#### Scenario: Título vacío

- **WHEN** el servidor fija un título vacío
- **THEN** la ayuda emergente de la pestaña deja de mostrar el título

#### Scenario: Cursor al teclear

- **WHEN** se teclea o llega salida mientras el cursor está en la fase apagada del parpadeo
- **THEN** el cursor queda encendido y el ciclo de parpadeo se reinicia

### Requirement: Los caracteres fuera del plano básico se envían completos

El sistema SHALL juntar las dos mitades de un carácter fuera del plano básico que llegan por separado desde el teclado o un IME y enviarlas al servidor como un único carácter UTF-8, y SHALL descartar toda mitad suelta (P-36).

#### Scenario: Emoji tecleado

- **WHEN** se inserta un emoji con el selector de Windows y el control recibe la mitad alta y después la baja
- **THEN** el servidor recibe los cuatro bytes UTF-8 del carácter y nada más

#### Scenario: Mitad baja sin alta

- **WHEN** llega una mitad baja sin una alta pendiente
- **THEN** no se envía nada

#### Scenario: Mitad alta seguida de otro carácter

- **WHEN** llega una mitad alta y a continuación un carácter común
- **THEN** la mitad alta se descarta y el carácter común se envía normalmente

### Requirement: Las filas continuadas por ajuste automático se tratan como una sola línea

El sistema SHALL marcar en el búfer la fila que continúa en la siguiente por el avance automático de línea, conservar la marca al mover la fila y al archivarla en el historial, y usarla para copiar sin salto de línea entre las filas unidas, para que el doble y el triple clic abarquen la línea completa, para que la bitácora, el historial y guardar sesión registren una sola línea lógica, y para que la búsqueda encuentre el texto cortado por el borde (P-09).

#### Scenario: Copiar una línea ajustada

- **WHEN** se selecciona y copia una línea de 150 caracteres que ocupa dos filas por el ajuste automático
- **THEN** el texto copiado es una sola línea, sin salto de línea entre las dos filas

#### Scenario: Doble y triple clic

- **WHEN** se hace doble clic sobre una palabra cortada por el borde o triple clic sobre una de las filas de una línea ajustada
- **THEN** la selección cruza el borde y abarca la palabra o la línea completa

#### Scenario: Línea a caballo entre historial y pantalla

- **WHEN** una línea ajustada queda con su primera fila en el historial y la siguiente en pantalla y se cierra la sesión con la bitácora activa
- **THEN** el archivo de bitácora la registra como una sola línea

#### Scenario: Búsqueda a través del borde

- **WHEN** se busca un texto que cruza el borde entre dos filas unidas por el ajuste automático
- **THEN** la búsqueda lo encuentra y resalta las dos partes

#### Scenario: Salto explícito

- **WHEN** dos filas están separadas por un salto de línea explícito del servidor
- **THEN** no se unen al copiar ni al buscar

### Requirement: El tamaño del historial tiene un tope de 200 000 líneas

El sistema SHALL acotar el tamaño del historial del terminal a 200 000 líneas en la validación de Preferencias, en la lectura de la base y en el búfer, de modo que un valor mayor ya guardado se acota al leerlo sin reescribir la base y no impide abrir sesiones (P-47).

#### Scenario: Valor mayor al tope en Preferencias

- **WHEN** el usuario escribe en Preferencias un historial mayor a 200 000
- **THEN** el valor no se acepta tal cual y queda en el tope

#### Scenario: Valor absurdo ya guardado

- **WHEN** la base trae un historial de 2 000 000 000 guardado por una versión anterior y se abre una sesión
- **THEN** la sesión abre con 200 000 líneas de historial y el valor guardado no se modifica

#### Scenario: Asignación al búfer

- **WHEN** se asigna al búfer un límite de historial mayor al tope
- **THEN** el límite efectivo es el tope

### Requirement: Lo que borran clear y reset se archiva antes de borrarse

El sistema SHALL archivar en el historial y la bitácora las filas de la pantalla principal, hasta la última con contenido, antes de ejecutar ED 2 (borrar pantalla) o RIS (reset), con el mismo recorte que las filas que salen por arriba, y SHALL omitir el archivado cuando la pantalla es idéntica a la última archivada; en la pantalla alternativa no archiva nada (P-48).

#### Scenario: Clear tras una salida corta

- **WHEN** con la bitácora activa se ejecuta `docker ps`, cuya salida cabe en una pantalla, y después `clear` o Ctrl+L
- **THEN** la salida de `docker ps` queda en el historial y en el archivo de bitácora

#### Scenario: Reset

- **WHEN** se ejecuta `reset` o se elige Restablecer terminal del menú
- **THEN** el contenido de la pantalla principal se archiva antes de limpiarse

#### Scenario: Pantalla repetida

- **WHEN** un bucle repinta la misma pantalla con ED 2 en cada vuelta
- **THEN** la pantalla idéntica a la última archivada no se vuelve a archivar

#### Scenario: Pantalla alternativa

- **WHEN** una aplicación en pantalla alternativa, como vim o less, borra la pantalla con ED 2
- **THEN** no se archiva nada

### Requirement: La búsqueda en pantalla alternativa opera sobre lo visible

El sistema SHALL buscar, cuando la pantalla alternativa está activa, sólo sobre las filas de esa pantalla, resaltar las coincidencias y contarlas, y SHALL rehacer la búsqueda y avisar para refrescar el contador cuando se entra o se sale de la pantalla alternativa, sin contar coincidencias de la pantalla principal oculta (P-78).

#### Scenario: Búsqueda dentro de less

- **WHEN** con less en pantalla alternativa se busca un texto que sólo existe en la salida previa del shell
- **THEN** el contador indica cero coincidencias y no se resalta nada

#### Scenario: Coincidencia visible

- **WHEN** con vim en pantalla alternativa se busca un texto presente en las filas visibles
- **THEN** las coincidencias se resaltan y el contador cuenta sólo esas

#### Scenario: Cambio de pantalla con la búsqueda abierta

- **WHEN** con la barra de búsqueda abierta la aplicación entra o sale de la pantalla alternativa
- **THEN** la búsqueda se rehace sobre la pantalla que quedó activa y el contador se refresca

### Requirement: Las regiones de desplazamiento que empiezan en la primera fila archivan lo que sale

El sistema SHALL archivar en el historial y la bitácora las filas que salen por arriba cuando la región de desplazamiento empieza en la fila 0, aunque no llegue al borde inferior de la pantalla principal, y SHALL conservar el comportamiento actual cuando el tope de la región es mayor que 0 y en la pantalla alternativa (P-50).

#### Scenario: Región con la última fila reservada

- **WHEN** un programa fija la región de la fila 0 a la penúltima y emite muchos saltos de línea en su borde inferior
- **THEN** cada fila que sale por arriba entra al historial y se avisa a la bitácora

#### Scenario: Región con tope mayor que 0

- **WHEN** la región empieza en una fila mayor que 0 y se desplaza
- **THEN** no se archiva ninguna fila

#### Scenario: Pantalla alternativa

- **WHEN** se desplaza una región que empieza en la fila 0 en la pantalla alternativa
- **THEN** no se archiva ni se avisa nada

### Requirement: La vista no vuelve al final mientras se lee el historial

El sistema SHALL mantener la posición de lectura del usuario cuando llega salida con el historial desplazado, sumando al desplazamiento las líneas archivadas durante el trozo y acotándolo al historial disponible, de modo que el contenido leído no se corra, y SHALL volver al final al teclear, al llegar a él con la rueda o con la barra, con el atajo de ir al final del historial, y al cambiar de pantalla, al restablecer o al borrar el historial (P-49).

#### Scenario: Leer mientras el servidor escribe

- **WHEN** el usuario sube 20 líneas con la rueda y el servidor sigue escribiendo
- **THEN** las líneas que se leen permanecen en el mismo lugar de la vista

#### Scenario: Volver al final

- **WHEN** el usuario teclea, llega al fondo con la rueda o la barra, o usa el atajo de ir al final del historial
- **THEN** la vista vuelve al final y vuelve a seguir la salida nueva

#### Scenario: Cambio de pantalla o reset

- **WHEN** la aplicación pasa a la pantalla alternativa, se restablece el terminal o se borra el historial
- **THEN** el desplazamiento vuelve a 0 y el reporte de mouse a las aplicaciones vuelve a funcionar

#### Scenario: Historial lleno

- **WHEN** el historial está lleno y se descartan las líneas más antiguas mientras se lee
- **THEN** el desplazamiento se acota al historial disponible y no queda fuera de rango

### Requirement: Los resaltados de búsqueda siguen al texto cuando llega salida

El sistema SHALL rehacer la búsqueda de la pantalla con una demora corta que junte los trozos cuando llega salida y hay un texto buscado, recalculando sólo las filas de pantalla y las líneas archivadas desde la búsqueda anterior, y SHALL refrescar el contador y la coincidencia actual para que ningún resaltado quede sobre texto que ya no coincide (P-79).

#### Scenario: Salida continua con la búsqueda abierta

- **WHEN** con un texto buscado corre `tail -f` y la pantalla se desplaza
- **THEN** los resaltados se mueven con el texto y ninguna fila queda marcada sin coincidir

#### Scenario: Fila reescrita

- **WHEN** una barra de progreso reescribe una fila marcada y el texto ya no coincide
- **THEN** el resaltado de esa fila desaparece y el contador se actualiza

#### Scenario: Ráfaga de trozos

- **WHEN** llegan muchos trozos seguidos dentro de la demora
- **THEN** la búsqueda se rehace una sola vez al terminar la demora

### Requirement: La última columna de texto no queda bajo la barra de desplazamiento

El sistema SHALL reservar siempre el ancho de la barra de desplazamiento al calcular las columnas de la grilla, haya o no historial, y SHALL pintar el margen con el color de fondo cuando no se dibuja la barra, de modo que la barra no tape texto y un clic en la última columna seleccione o se reporte a la aplicación (P-80).

#### Scenario: Línea que llena el ancho

- **WHEN** se muestra una línea que ocupa todas las columnas y hay historial
- **THEN** su último carácter se ve completo, fuera del canal y del pulgar de la barra

#### Scenario: Clic en la última columna

- **WHEN** se hace clic sobre la última columna de texto
- **THEN** el clic selecciona o se reporta a la aplicación y no arrastra la barra

#### Scenario: Aparece el primer historial

- **WHEN** la primera línea pasa al historial en plena sesión
- **THEN** el número de columnas no cambia y no se envía un cambio de tamaño al servidor

#### Scenario: Sin barra

- **WHEN** no hay historial y no se dibuja la barra
- **THEN** el margen se ve con el color de fondo, sin una franja distinta

### Requirement: Una fuente ausente o proporcional se reemplaza por una de ancho fijo

El sistema SHALL elegir la fuente del terminal con una única función pura que descarta la pedida si no está instalada, si el sistema le sustituyó otra o si su ancho no es fijo, y SHALL usar entonces Consolas y, si tampoco está, Courier New, tanto en el terminal como al hacer zoom y en el visor de registros (P-81).

#### Scenario: Fuente no instalada

- **WHEN** la preferencia guardada pide una fuente que no está instalada
- **THEN** el terminal usa Consolas y las columnas quedan alineadas

#### Scenario: Fuente proporcional

- **WHEN** la fuente pedida es proporcional, de modo que el ancho de una fila de `i` difiere del de una fila de `M`
- **THEN** se descarta y se usa una de ancho fijo

#### Scenario: Consolas ausente

- **WHEN** ni la fuente pedida ni Consolas están disponibles
- **THEN** se usa Courier New

#### Scenario: Fuente válida

- **WHEN** la fuente pedida está instalada y es de ancho fijo
- **THEN** se usa tal cual, también al hacer zoom

### Requirement: Ctrl+RePág y Ctrl+AvPág llegan al servidor

El sistema SHALL enviar al servidor Ctrl+RePág y Ctrl+AvPág como las secuencias que el teclado ya sabe generar, dejando el desplazamiento del historial en Shift+RePág y Ctrl+Shift+RePág, Inicio y Fin, y SHALL mantener Ctrl+-, Ctrl++ y Ctrl+0 como acciones de zoom sin enviarlas al servidor (P-82).

#### Scenario: Cambio de ventana en tmux

- **WHEN** con el foco en el terminal se aprieta Ctrl+RePág o Ctrl+AvPág
- **THEN** el servidor recibe la secuencia correspondiente y el historial local no se desplaza

#### Scenario: Historial con Shift

- **WHEN** se aprieta Shift+RePág o Ctrl+Shift+RePág, Inicio o Fin
- **THEN** el historial se desplaza como hasta ahora

#### Scenario: Zoom

- **WHEN** se aprieta Ctrl+-, Ctrl++ o Ctrl+0
- **THEN** cambia el zoom y no se envía nada al servidor

### Requirement: Desplazar la pantalla no copia todas las celdas

El sistema SHALL desplazar la pantalla una línea con un costo proporcional al número de filas y no al número de celdas, guardando la pantalla como un arreglo de filas que se rotan por referencia, y SHALL pasar al historial la fila que sale sin copiarla, sin que el ancho máximo alcanzado alguna vez encarezca el desplazamiento (P-83).

#### Scenario: Salida masiva en ventana grande

- **WHEN** se escribe un par de cientos de miles de líneas en una pantalla de 230 por 55
- **THEN** el tiempo total queda dentro del que se mide en la prueba de rendimiento, sin depender del área de la ventana

#### Scenario: Comportamiento visible sin cambios

- **WHEN** se desplazan, insertan o borran líneas con las secuencias de control habituales
- **THEN** la pantalla y el historial quedan igual que antes del cambio

#### Scenario: Ventana achicada tras maximizar

- **WHEN** se achica la ventana después de haberla maximizado
- **THEN** el costo por línea no se mantiene en el máximo anterior

### Requirement: Agrandar el alto de la pantalla principal recupera historial

El sistema SHALL traer del final del historial, al aumentar las filas de la pantalla principal, hasta la diferencia de filas, colocándolas arriba de la pantalla con celdas vacías hasta el ancho guardado, bajando el cursor y el cursor guardado esa cantidad, SHALL bajar el contador de líneas archivadas para conservar la numeración absoluta, y SHALL no volver a registrar en la bitácora una línea ya registrada; la pantalla alternativa no cambia (P-85).

#### Scenario: Achicar y agrandar

- **WHEN** con un shell lleno de salida se achica el alto de la ventana y se vuelve a agrandar
- **THEN** el prompt vuelve al pie de la ventana y el contenido anterior reaparece arriba, sin franja vacía debajo

#### Scenario: Selección anclada

- **WHEN** hay una selección anclada a líneas del historial y se agranda la pantalla
- **THEN** la selección sigue sobre el mismo texto

#### Scenario: Bitácora sin duplicados

- **WHEN** una fila ya registrada en la bitácora vuelve del historial y luego se archiva de nuevo al achicar
- **THEN** el archivo de bitácora no contiene esa línea dos veces

#### Scenario: Historial insuficiente

- **WHEN** el historial tiene menos líneas que la diferencia de filas
- **THEN** se traen las que hay y el resto de la pantalla se rellena con filas vacías

### Requirement: El tamaño de la ventana anterior a Connected llega al servidor

El sistema SHALL recordar el último tamaño pedido a la sesión SSH aunque todavía no esté conectada y, justo después de abrir el canal y antes de pasar a Connected, reenviarle al servidor ese tamaño si difiere del de la petición, de modo que el pseudo-terminal y el control local tengan las mismas dimensiones (P-84).

#### Scenario: Cambio de tamaño con el pedido de contraseña en pantalla

- **WHEN** con el pedido de contraseña en la consola se maximiza la ventana antes de apretar Enter
- **THEN** el pseudo-terminal queda con el tamaño actual del control cuando la sesión pasa a Connected

#### Scenario: Tamaño sin cambios

- **WHEN** el tamaño no cambió entre la petición y la apertura del canal
- **THEN** no se envía ningún cambio de tamaño adicional

#### Scenario: Reintento con contraseña

- **WHEN** la conexión se reintenta con otra contraseña tras un cambio de tamaño
- **THEN** el reintento usa el último tamaño recordado y no el de la petición original
