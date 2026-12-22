## ADDED Requirements

### Requirement: Quitar o editar un túnel desde el editor mantiene coherente el reenvío activo

El sistema SHALL pedir una confirmación destructiva antes de quitar un túnel desde el editor de túneles, detener el reenvío si el túnel está activo antes de borrarlo, mostrar un mensaje fijo con el detalle sólo en el registro técnico si el borrado falla, y avisar al guardar un túnel activo que el cambio se aplica al volver a levantarlo; lo mismo SHALL valer abra el editor quien lo abra, incluido el menú del árbol, que ubica la sesión abierta de esa conexión (P-04).

#### Scenario: Quitar un túnel activo

- **WHEN** el usuario pulsa «Quitar» sobre un túnel que está activo y confirma
- **THEN** el reenvío se detiene, el puerto local queda libre y el túnel se borra de la base

#### Scenario: Cancelar la confirmación de quitar

- **WHEN** el usuario pulsa «Quitar» y cancela la confirmación
- **THEN** el túnel no se borra y, si estaba activo, sigue activo

#### Scenario: Editar un túnel activo

- **WHEN** el usuario guarda cambios de puerto o destino sobre un túnel que está activo
- **THEN** la ventana avisa que el cambio se aplica al volver a levantar el túnel y el reenvío en marcha no se toca

#### Scenario: Editor abierto desde el menú del árbol

- **WHEN** el editor se abre desde el menú del árbol y la conexión tiene una sesión abierta con el túnel activo
- **THEN** quitar el túnel lo detiene igual que desde el panel de túneles de esa sesión

#### Scenario: Falla al borrar

- **WHEN** el borrado del túnel falla
- **THEN** se muestra un mensaje fijo y amable, el detalle técnico queda sólo en el registro y la excepción no llega al manejador global

### Requirement: Las ventanas se cierran con Esc y Enter confirma la acción principal

El sistema SHALL permitir cerrar con Esc el editor de túneles, la clave maestra y la muestra de iconos, con un botón «Cerrar» o «Cancelar» neutro marcado como de cancelación y la acción de guardar como botón por defecto; el editor de túneles SHALL tener un tamaño mínimo, y en el modo de cambio de la clave maestra Esc NO SHALL quitar la clave, porque el botón de quitar no es el de cancelación y se agrega un «Cancelar» neutro (P-44).

#### Scenario: Esc en el editor de túneles

- **WHEN** el usuario pulsa Esc con el editor de túneles abierto
- **THEN** la ventana se cierra sin guardar

#### Scenario: Enter en un campo del editor de túneles

- **WHEN** el usuario pulsa Enter en un campo del editor con los datos válidos
- **THEN** se ejecuta «Agregar o actualizar»

#### Scenario: Esc en la clave maestra al crear o desbloquear

- **WHEN** el usuario pulsa Esc en la ventana de clave maestra en modo crear o desbloquear
- **THEN** se cierra con el mismo resultado que el botón neutro actual

#### Scenario: Esc en la clave maestra al cambiarla

- **WHEN** el usuario pulsa Esc en la ventana de clave maestra en modo cambiar
- **THEN** la ventana se cierra sin cambiar ni quitar la clave

#### Scenario: Esc en la muestra de iconos

- **WHEN** el usuario pulsa Esc con la muestra de iconos abierta
- **THEN** la ventana se cierra

### Requirement: Una clave maestra incorrecta se informa dentro de la ventana que la pide

El sistema SHALL mostrar el motivo de rechazo dentro de la ventana de clave maestra cuando se reabre tras una clave actual incorrecta, tanto al desbloquear el almacén como al cambiar o quitar la clave desde las preferencias, en lugar de mostrarlo recién después de cerrarla (P-44).

#### Scenario: Clave incorrecta al desbloquear

- **WHEN** el usuario ingresa una clave incorrecta al abrir el almacén y la ventana se vuelve a pedir
- **THEN** la nueva ventana indica que la clave fue incorrecta

#### Scenario: Clave actual incorrecta al cambiarla

- **WHEN** el usuario ingresa una clave actual incorrecta al cambiar la clave maestra desde las preferencias
- **THEN** el error se muestra en la ventana de clave maestra y no sólo en el estado de las preferencias

### Requirement: Los textos recortados muestran el texto completo en una ayuda emergente

El sistema SHALL mostrar el texto completo en una ayuda emergente que se arma al abrirse, y sólo si el texto está recortado, en los estados, rutas y nombres que hoy se truncan con puntos suspensivos o con ancho máximo (destino de archivos, host y modelo de procesador del estado, imagen y monitoreo del contenedor, directorio del stack, estado de túneles, destino de la paleta, nombre del conflicto), usando un único ayudante compartido con el nombre de archivo del inventario; los estados que traen errores remotos SHALL ajustar líneas con una altura máxima en lugar de truncar con puntos suspensivos (P-31).

#### Scenario: Texto recortado

- **WHEN** el usuario apoya el puntero sobre un texto que no entra en su ancho
- **THEN** una ayuda emergente muestra el texto completo

#### Scenario: Texto que entra

- **WHEN** el usuario apoya el puntero sobre un texto que entra completo
- **THEN** no aparece ninguna ayuda emergente

#### Scenario: Estado con un error remoto largo

- **WHEN** el estado de un contenedor, del visor de registro o de las preferencias recibe un error remoto de varias líneas
- **THEN** el texto se ajusta en varias líneas hasta una altura máxima, sin puntos suspensivos

### Requirement: Los editores de conexión y de carpeta mantienen los botones alcanzables

El sistema SHALL garantizar que los botones de los editores de conexión y de carpeta queden siempre alcanzables aunque la solapa activa sea más alta que el área útil de la pantalla, acotando la altura de la ventana al área de trabajo y desplazando verticalmente el contenido de cada solapa, sin afectar a las demás ventanas, que ya se pueden redimensionar (P-35).

#### Scenario: Solapa más alta que la pantalla

- **WHEN** la solapa activa de un editor necesita más alto que el área de trabajo
- **THEN** el contenido de la solapa se desplaza y los botones del editor quedan visibles

#### Scenario: Pantalla con escala alta

- **WHEN** el editor se abre con la pantalla al 125 % o al 150 %
- **THEN** la ventana no supera el área de trabajo y sus botones siguen visibles

#### Scenario: Solapa baja

- **WHEN** la solapa activa cabe en el área de trabajo
- **THEN** la ventana se ajusta al contenido sin barra de desplazamiento

### Requirement: Los mensajes largos se pueden leer completos y copiar

El sistema SHALL mostrar el mensaje de los diálogos de aviso y confirmación dentro de un área con desplazamiento vertical automático y altura máxima, con el texto seleccionable y copiable, sin quitar el botón por defecto, el foco inicial ni el cierre con Esc, y sin cambiar la firma de los llamadores (P-32).

#### Scenario: Mensaje de 40 líneas

- **WHEN** se muestra un aviso con un texto de 40 líneas
- **THEN** el diálogo muestra una barra de desplazamiento y se puede leer el texto completo

#### Scenario: Copiar el mensaje

- **WHEN** el usuario selecciona el texto del mensaje y lo copia
- **THEN** el portapapeles recibe el texto seleccionado

#### Scenario: Confirmación destructiva con texto largo

- **WHEN** se muestra una confirmación destructiva con un mensaje largo
- **THEN** el botón por defecto y el foco inicial siguen siendo Cancelar y Esc la cierra

### Requirement: En el diálogo de servidor desconocido el único botón por defecto es Cancelar

El sistema SHALL dejar Cancelar como único botón por defecto del diálogo de huella de host, tanto para un servidor nuevo como para una clave cambiada, de modo que un Enter reflejo nunca acepte una huella (P-30).

#### Scenario: Servidor nuevo

- **WHEN** se muestra el diálogo por un servidor nuevo y el usuario pulsa Enter
- **THEN** se cancela y no se acepta la huella

#### Scenario: Clave cambiada

- **WHEN** se muestra el diálogo por una clave de host que cambió y el usuario pulsa Enter
- **THEN** se cancela y no se acepta la huella

#### Scenario: Aceptar a propósito

- **WHEN** el usuario pulsa el botón Aceptar con el mouse o lo alcanza con el teclado y lo activa
- **THEN** la huella se acepta

### Requirement: La búsqueda del visor de texto no roba el foco del campo

El sistema SHALL conservar el foco en el campo de búsqueda del visor de texto mientras el usuario escribe, mostrando la coincidencia seleccionada y a la vista aunque el visor no tenga el foco, en los cuatro modos del visor: texto, salida, archivo y compose en vivo (P-46).

#### Scenario: Escribir una búsqueda con coincidencias

- **WHEN** el usuario escribe varias letras en el campo de búsqueda y hay coincidencia desde la primera
- **THEN** todas las letras entran en el campo y la coincidencia queda resaltada y a la vista

#### Scenario: Salida de compose en vivo

- **WHEN** el usuario busca durante la ejecución o después de terminada la salida en vivo de compose
- **THEN** el foco permanece en el campo de búsqueda

#### Scenario: Sin coincidencias

- **WHEN** el texto buscado no aparece
- **THEN** el campo conserva el foco y no se resalta nada

### Requirement: Las columnas de fecha, duración y tamaño ordenan por su valor real

El sistema SHALL ordenar las columnas de fecha, duración y tamaño del historial de conexión, de las bitácoras y de las preferencias por el valor crudo (instante, duración en tiempo, bytes) y no por el texto formateado, con las duraciones nulas agrupadas en un extremo fijo del orden (P-72).

#### Scenario: Ordenar por fecha

- **WHEN** el usuario ordena la columna de fecha con registros de dos meses distintos
- **THEN** el orden es cronológico y no alfabético por día y mes

#### Scenario: Ordenar por duración

- **WHEN** el usuario ordena la columna de duración con filas de 2 min y de 10 min
- **THEN** 2 min queda antes que 10 min al orden ascendente

#### Scenario: Ordenar por tamaño

- **WHEN** el usuario ordena la columna de tamaño con valores de distinta unidad
- **THEN** el orden sigue los bytes y no el texto

#### Scenario: Duración sin dato

- **WHEN** hay filas con duración nula
- **THEN** quedan siempre juntas al principio o al final del orden, nunca intercaladas

### Requirement: Quitar la clave maestra pide una confirmación destructiva

El sistema SHALL pedir con la confirmación destructiva de la aplicación, con Cancelar como botón por defecto y con foco, la confirmación para quitar la clave maestra, en lugar del cuadro nativo con Aceptar por defecto, y SHALL borrar de memoria la clave actual también cuando el usuario cancela esa confirmación (P-75).

#### Scenario: Enter en la confirmación

- **WHEN** aparece la confirmación de quitar la clave maestra y el usuario pulsa Enter
- **THEN** se cancela y la clave maestra no se quita

#### Scenario: Confirmar el quitado

- **WHEN** el usuario pulsa «Quitar la clave maestra» en la confirmación
- **THEN** la clave maestra se quita

#### Scenario: Cancelar la confirmación

- **WHEN** el usuario cancela la confirmación
- **THEN** la clave maestra se conserva y la clave actual que se había ingresado se borra de memoria

### Requirement: Los formularios de edición abren con el foco en su primer campo útil

El sistema SHALL poner el foco en el campo de entrada principal al abrir los formularios de edición: el nombre en el editor de conexión, la descripción en el de carpeta, el texto pegado en la ventana de pegar clave privada, el nombre en el editor de túneles (también al editar) y la búsqueda en el visor de registro; en edición, el texto del campo queda seleccionado, y el foco se asigna después de cargar los datos para que no lo pise el rellenado (P-113).

#### Scenario: Nueva conexión

- **WHEN** se abre el editor para crear una conexión
- **THEN** el foco está en el campo de nombre

#### Scenario: Editar una conexión

- **WHEN** se abre el editor para una conexión existente y termina de cargar
- **THEN** el foco está en el campo de nombre con su texto seleccionado

#### Scenario: Editar un túnel

- **WHEN** se abre el editor de túneles desde «Editar…», sin sugerencia previa
- **THEN** el foco está en el campo de nombre

#### Scenario: Pegar clave privada

- **WHEN** se abre la ventana de pegar clave privada
- **THEN** el foco está en el área donde se pega la clave

### Requirement: El panel de túneles conserva la selección y habilita las acciones según el estado

El sistema SHALL conservar la fila elegida del panel de túneles en cada refresco, volviendo a elegirla por el identificador del túnel, y SHALL habilitar «Levantar» sólo cuando el túnel elegido está detenido y «Bajar» sólo cuando está activo, recalculando ambos al terminar cada refresco; si el túnel elegido ya no existe, la selección queda vacía y las acciones se deshabilitan (P-73).

#### Scenario: Refresco con un túnel elegido

- **WHEN** el panel se refresca porque un túnel cambió de estado y había una fila elegida
- **THEN** la misma fila sigue elegida

#### Scenario: Túnel detenido elegido

- **WHEN** se elige un túnel detenido
- **THEN** «Levantar» está habilitado y «Bajar» deshabilitado

#### Scenario: Túnel activo elegido

- **WHEN** se elige un túnel activo
- **THEN** «Bajar» está habilitado y «Levantar» deshabilitado

#### Scenario: Túnel elegido que desaparece

- **WHEN** el túnel elegido se borra y el panel se refresca
- **THEN** no queda ninguna fila elegida y «Levantar», «Bajar» y «Quitar» están deshabilitados

### Requirement: Un guardado fallido de la clave privada pegada conserva el texto y muestra el error

El sistema SHALL conservar el texto pegado y mantener visible el error cuando falla el guardado de la clave privada, limpiando el campo sólo al guardar con éxito, y SHALL mostrar para los errores de escritura de archivo un mensaje legible y no el texto técnico crudo de la excepción (P-74).

#### Scenario: Nombre de archivo ya existente

- **WHEN** el usuario guarda una clave con un nombre que ya existe
- **THEN** el error que indica elegir otro nombre queda visible y el texto pegado sigue en el campo

#### Scenario: Carpeta sin permiso

- **WHEN** el guardado falla por falta de permiso de escritura
- **THEN** se muestra un mensaje legible fijo y el texto pegado se conserva

#### Scenario: Guardado exitoso

- **WHEN** la clave se guarda sin errores
- **THEN** el campo se limpia y la ventana se cierra con resultado afirmativo

### Requirement: Cancelar un conflicto de nombres cancela la subida entera

El sistema SHALL distinguir cancelar de omitir en el diálogo de conflicto de nombres: Cancelar, Esc y la X SHALL detener la subida completa sin subir más archivos ni carpetas, informando cuántos archivos ya se habían subido, mientras que «Omitir» sólo salta el archivo en conflicto; el nombre en conflicto SHALL tener su ayuda emergente (P-76).

#### Scenario: Cancelar con archivos pendientes

- **WHEN** en una subida de tres archivos el usuario cancela el conflicto del segundo
- **THEN** no se sube el tercero y el resumen indica que se subió uno

#### Scenario: Cancelar con una carpeta en la misma subida

- **WHEN** el usuario cancela un conflicto y la selección también incluía una carpeta
- **THEN** la carpeta no se sube y no se pisa ningún archivo remoto

#### Scenario: Omitir

- **WHEN** el usuario elige «Omitir» en el conflicto
- **THEN** sólo se salta ese archivo y la subida continúa con el resto

#### Scenario: Cerrar con Esc o con la X

- **WHEN** el usuario cierra el diálogo de conflicto con Esc o con la X
- **THEN** se comporta como Cancelar

### Requirement: Los editores no borran las contraseñas escritas tras un guardado fallido

El sistema SHALL limpiar las contraseñas de los editores de conexión y de carpeta sólo cuando el guardado tuvo éxito o al cerrar la ventana, conservándolas tras un guardado fallido; SHALL mostrar en ambos editores un texto fijo y amable con el detalle sólo en el registro técnico para los errores inesperados, y SHALL mostrar los mensajes de validación en español que ya redacta el sistema, sin sufijos técnicos en inglés (P-77).

#### Scenario: Conexión con un guardado rechazado

- **WHEN** el caso de uso rechaza el guardado de una conexión por un dato inválido
- **THEN** el error se muestra y la contraseña escrita sigue en su campo

#### Scenario: Carpeta con un error inesperado

- **WHEN** el guardado de la configuración de una carpeta falla por un error inesperado
- **THEN** se muestra el mismo mensaje fijo que en el editor de conexión, las contraseñas escritas se conservan y el detalle queda en el registro

#### Scenario: Valor fuera de rango en la carpeta

- **WHEN** el sistema rechaza un valor fuera de rango con su mensaje en español
- **THEN** la ventana muestra ese mensaje sin el sufijo técnico del parámetro

#### Scenario: Guardado exitoso

- **WHEN** el guardado termina bien
- **THEN** las contraseñas se limpian y la ventana se cierra con resultado afirmativo

### Requirement: Los nombres pedidos al usuario se validan antes de usarse

El sistema SHALL rechazar, antes de renombrar o de crear una carpeta remota, un nombre vacío, igual a «.» o «..», o que contenga una barra, mostrando el motivo al usuario y volviendo a pedirlo, mediante una función de validación pura y probable; un nombre con dos puntos internos como «a..b» SHALL ser válido; y el Aceptar con el campo vacío SHALL explicar el motivo o quedar deshabilitado; la combinación de rutas remotas con barras internas intencionales NO SHALL cambiar (P-110).

#### Scenario: Renombrar con una ruta hacia arriba

- **WHEN** el usuario renombra un archivo remoto con el nombre «../informe.txt»
- **THEN** no se ejecuta el renombrado y se muestra el motivo por el que el nombre no es válido

#### Scenario: Nombre vacío

- **WHEN** el usuario pulsa Aceptar con el campo de nombre vacío
- **THEN** el diálogo explica que falta el nombre o el botón estaba deshabilitado

#### Scenario: Nombre con puntos internos

- **WHEN** el usuario crea una carpeta llamada «a..b»
- **THEN** el nombre se acepta y la carpeta se crea

#### Scenario: Nombre con barra

- **WHEN** el usuario escribe un nombre con una barra
- **THEN** se rechaza con su motivo y se vuelve a pedir el nombre

### Requirement: El panel de procesos conserva la selección y el desplazamiento entre lecturas

El sistema SHALL conservar el proceso elegido, su marca visible, el foco de teclado y la posición de desplazamiento del árbol de procesos en cada lectura periódica y al cambiar el orden, volviendo a marcar el proceso por su PID cuando todavía existe, sin alterar los demás árboles de la aplicación (P-111).

#### Scenario: Lectura periódica con un proceso elegido

- **WHEN** el temporizador relee los procesos y el proceso elegido sigue existiendo
- **THEN** el mismo proceso queda marcado y el árbol no salta de posición

#### Scenario: Cambio de orden

- **WHEN** el usuario cambia el criterio de orden con un proceso elegido
- **THEN** el proceso sigue elegido en su nueva posición

#### Scenario: El proceso elegido termina

- **WHEN** el proceso elegido ya no aparece en la lectura
- **THEN** no queda ninguna selección y no falla la lectura

### Requirement: Las opciones largas de las plantillas de selección ajustan líneas

El sistema SHALL ajustar a varias líneas el texto de las opciones de RadioButton y de CheckBox cuando no entra en el ancho disponible, de modo que las opciones del instalador, con su peso, requisito y estado, se lean completas en una ventana de 460 px (P-112).

#### Scenario: Opción larga en el instalador

- **WHEN** el instalador muestra una opción cuyo texto supera el ancho disponible
- **THEN** el texto continúa en la línea siguiente y se lee completo

#### Scenario: Opción corta

- **WHEN** una opción cabe en una sola línea
- **THEN** se muestra en una línea, con el indicador alineado a su izquierda

#### Scenario: CheckBox largo

- **WHEN** una casilla de verificación tiene un texto más ancho que el disponible
- **THEN** el texto se ajusta en varias líneas en lugar de cortarse
