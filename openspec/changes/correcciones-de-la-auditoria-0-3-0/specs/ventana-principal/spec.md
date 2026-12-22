## ADDED Requirements

### Requirement: Enter en la paleta de comandos ejecuta lo que se ve

El sistema SHALL ejecutar con Enter en la paleta de comandos el comando que está elegido y visible en el editor; si no hay ninguno elegido, la primera pulsación de Enter sólo elige el primer resultado y lo muestra en el editor, y la segunda lo ejecuta. Arriba y Abajo con el foco en el filtro mueven la elección sin sacar el foco del filtro y traen la fila a la vista, y Shift+Enter escribe el comando en el prompt sin ejecutarlo (P-01).

#### Scenario: Hay un comando elegido

- **WHEN** el usuario eligió el segundo resultado, que se ve en el editor, vuelve a hacer clic en el filtro y aprieta Enter
- **THEN** se envía a la sesión el comando que se ve en el editor, no el primero de la lista, y la ventana se cierra

#### Scenario: No hay ninguno elegido

- **WHEN** el usuario tipea en el filtro, no hay ninguna fila resaltada y aprieta Enter una vez
- **THEN** el primer resultado queda resaltado y cargado en el editor, y no se envía nada a la sesión

#### Scenario: Segunda pulsación

- **WHEN** el primer resultado quedó elegido por una primera pulsación de Enter y el usuario aprieta Enter otra vez
- **THEN** el comando se envía a la sesión con el retorno de carro y la ventana se cierra

#### Scenario: Escribir sin ejecutar

- **WHEN** hay un comando elegido y el usuario aprieta Shift+Enter
- **THEN** el comando se escribe en el prompt de la sesión sin retorno de carro

#### Scenario: Flechas en el filtro

- **WHEN** el foco está en el filtro y el usuario aprieta Abajo o Arriba
- **THEN** la elección se mueve a la fila siguiente o anterior, la fila queda a la vista y el foco sigue en el filtro

#### Scenario: Sin sesión

- **WHEN** no hay sesión activa y el usuario aprieta Enter con un comando elegido
- **THEN** la ventana muestra el motivo por el que no se puede enviar y no consume la tecla en silencio

### Requirement: La paleta de comandos no pierde lo editado sin confirmar

El sistema SHALL conservar lo que se está editando en la paleta de comandos mientras haya cambios sin guardar: Escape, el botón de cierre y elegir otra fila piden confirmación para descartar, y filtrar la lista no vacía el editor. Cuando la lista no tiene filas, la ventana muestra un texto tenue que dice si todavía no hay comandos o si ninguno coincide con el filtro (P-01).

#### Scenario: Cerrar con cambios sin guardar

- **WHEN** el editor tiene cambios sin guardar y el usuario aprieta Escape o cierra la ventana con la X
- **THEN** el sistema pide confirmar el descarte con el diálogo de confirmación existente y, si el usuario decide seguir editando, la ventana permanece abierta con el editor intacto

#### Scenario: Elegir otra fila con cambios sin guardar

- **WHEN** el editor tiene cambios sin guardar y el usuario elige otra fila de la lista
- **THEN** el sistema pide confirmar el descarte antes de reemplazar el contenido del editor

#### Scenario: Filtrar un comando nuevo a medio escribir

- **WHEN** el usuario escribe un comando nuevo todavía sin guardar y cambia el texto del filtro
- **THEN** el nombre, el comando y la opción de sólo este servidor siguen como estaban

#### Scenario: Lista sin filas

- **WHEN** no hay comandos guardados, o el filtro no coincide con ninguno
- **THEN** la lista muestra «Todavía no hay comandos» o «Ningún comando coincide» según corresponda

### Requirement: Cerrar una sesión conectada pide confirmación

El sistema SHALL pedir confirmación, con el diálogo de confirmación existente, al cerrar una sola pestaña de sesión cuyo estado es Conectada, desde el botón de cierre de la pestaña, el ítem «Cerrar» del menú y Ctrl+W, sin repetir la pregunta en los cierres masivos ni en la eliminación de una conexión, que ya confirmaron por su cuenta (P-71).

#### Scenario: Cierre con el botón de la pestaña

- **WHEN** el usuario aprieta el botón de cierre de una pestaña de sesión conectada
- **THEN** el sistema pregunta si quiere cerrarla y sólo la cierra si confirma

#### Scenario: Cierre con Ctrl+W o con el menú

- **WHEN** el usuario cierra una sesión conectada con Ctrl+W o con el ítem «Cerrar» del menú de la pestaña
- **THEN** el sistema hace la misma pregunta que con el botón

#### Scenario: Sesión que no está conectada

- **WHEN** el usuario cierra una pestaña cuya sesión está en error o desconectada
- **THEN** la pestaña se cierra sin preguntar

#### Scenario: Pestañas de herramientas y cierres masivos

- **WHEN** el usuario cierra una pestaña de herramienta, o usa «Cerrar las demás» o «Cerrar todas», o elimina una conexión con sesión abierta
- **THEN** no aparece una segunda confirmación por la misma acción

### Requirement: Reconectar desde el menú de la pestaña

El sistema SHALL ofrecer «Reconectar» en el menú de la pestaña de una sesión, para SSH y para RDP, con la misma confirmación que la barra flotante del terminal y un texto que no hable del terminal cuando la sesión es RDP (P-71).

#### Scenario: Reconectar una sesión SSH

- **WHEN** el usuario elige «Reconectar» en el menú de la pestaña de una sesión SSH
- **THEN** el sistema avisa que lo que esté corriendo se corta y reconecta sólo si el usuario confirma

#### Scenario: Reconectar una sesión RDP

- **WHEN** el usuario elige «Reconectar» en el menú de la pestaña de una sesión RDP
- **THEN** el sistema pide confirmación con un texto adecuado a una sesión de escritorio remoto y reconecta sólo si confirma

#### Scenario: Pestaña de herramienta

- **WHEN** el usuario abre el menú de una pestaña de herramienta
- **THEN** el menú no ofrece «Reconectar»

### Requirement: La barra flotante distingue sus acciones y confirma las que escriben en el servidor

El sistema SHALL mostrar en la barra flotante de la sesión «Volver a pedir la contraseña de sudo» con un icono propio del catálogo distinto del de «Elevar», separar las acciones inocuas (copiar, guardar, borrar historial, restablecer) de las que cortan la sesión o escriben en el servidor (reconectar, elevar, volver a pedir la contraseña) con un separador visual, y pedir confirmación antes de «Elevar» mostrando el comando que se va a escribir (P-29).

#### Scenario: Iconos distintos

- **WHEN** la barra flotante está abierta
- **THEN** «Elevar» y «Volver a pedir la contraseña de sudo» no comparten icono

#### Scenario: Separación de grupos

- **WHEN** la barra flotante está abierta
- **THEN** un separador visual divide las acciones inocuas de las que cortan la sesión o escriben en el servidor

#### Scenario: Elevar pide confirmación

- **WHEN** el usuario aprieta «Elevar» con la sesión conectada
- **THEN** el sistema muestra el comando «sudo -i» en una confirmación y sólo lo escribe en la sesión si el usuario confirma

#### Scenario: Ayuda con demora uniforme

- **WHEN** el puntero queda sobre un botón de la barra
- **THEN** la ayuda aparece con la misma demora de 200 ms que usan los paneles

### Requirement: Los botones sólo de icono tienen nombre accesible

El sistema SHALL exponer como nombre de automatización de cada botón sólo de icono el mismo texto de su ayuda, tanto en los botones declarados en XAML como en los creados por código, y los botones de cierre de pestaña SHALL llamarse «Cerrar sesión» en lugar del glifo «✕» (P-107).

#### Scenario: Botón con ayuda y sin nombre explícito

- **WHEN** un botón sólo de icono tiene ayuda y no tiene un nombre de automatización explícito
- **THEN** su nombre de automatización es el texto de la ayuda

#### Scenario: Nombre explícito

- **WHEN** un botón ya tiene un nombre de automatización explícito
- **THEN** ese nombre se conserva y no se pisa con la ayuda

#### Scenario: Botón de cierre de pestaña

- **WHEN** una herramienta de automatización lee el botón de cierre de una pestaña
- **THEN** el nombre es «Cerrar sesión» para una sesión y no el glifo «✕»

### Requirement: Las pestañas lineal y desplegable se desplazan y muestran la activa

El sistema SHALL desplazar la tira de pestañas con la rueda del mouse en los modos lineal y desplegable, traer a la vista la pestaña recién abierta o elegida por cualquier camino (menú de desplegable, árbol, apertura de una sesión) y marcar la pestaña activa con una línea inferior de 2 px en el color primario (P-26).

#### Scenario: Rueda sobre la tira

- **WHEN** hay más pestañas que ancho disponible y el usuario gira la rueda sobre la tira en modo lineal o desplegable
- **THEN** la tira se desplaza horizontalmente

#### Scenario: Pestaña nueva fuera de vista

- **WHEN** el usuario abre una sesión nueva y su pestaña queda más allá del ancho visible
- **THEN** la pestaña se desplaza hasta quedar a la vista

#### Scenario: Elegir desde el menú desplegable

- **WHEN** el usuario elige una sesión desde el menú de pestañas del modo desplegable
- **THEN** la pestaña elegida queda activa y a la vista

#### Scenario: La rueda sobre el contenido no se roba

- **WHEN** el usuario gira la rueda sobre un panel de la sesión
- **THEN** el desplazamiento lo atiende el panel y no la tira de pestañas

### Requirement: El texto y los indicadores mantienen contraste legible

El sistema SHALL mantener al menos 4,5:1 entre el texto y su fondo, y 3:1 en los puntos y elementos gráficos, en los dos temas: en el tema oscuro el texto de los botones primario y destructivo es casi negro y el botón destructivo toma su texto de la paleta; las siglas de las etiquetas, los chips de la ventana de etiquetas y la insignia de salud del contenedor eligen blanco o casi negro según el mayor contraste con su fondo y lo recalculan al cambiar el tema; y en el tema claro MedidaNormal, EstadoConectando, EstadoInactivo y el pulgar de la barra de desplazamiento se oscurecen hasta cumplir. Los rellenos del tema oscuro no cambian (P-03).

#### Scenario: Botón primario y destructivo en el tema oscuro

- **WHEN** se muestra un botón primario o destructivo en el tema oscuro
- **THEN** su texto toma PrimarioTexto, casi negro, y el contraste contra el relleno es de al menos 4,5:1

#### Scenario: Sigla de etiqueta

- **WHEN** el árbol o la ventana de etiquetas muestra la sigla de una etiqueta de cualquiera de los diez colores, en cualquiera de los dos temas
- **THEN** la sigla se dibuja en blanco o en casi negro, el que dé mayor contraste con el color de la etiqueta, y alcanza 4,5:1

#### Scenario: Insignia de salud tras cambiar el tema

- **WHEN** el panel del contenedor está abierto y se cambia el tema
- **THEN** el texto de la insignia de salud se recalcula contra su fondo nuevo y mantiene el contraste

#### Scenario: Verificación en las dos paletas

- **WHEN** corre la prueba de contraste sobre la tabla de pares texto y fondo de las dos paletas
- **THEN** todos los pares de botón, de sigla y de medida cumplen su mínimo

### Requirement: La píldora de filtro activa usa PrimarioTexto

El sistema SHALL mostrar el rótulo y el icono de una píldora de filtro marcada con PrimarioTexto sobre el relleno primario, y el rótulo en el color tenue cuando no está marcada, de modo que el icono y el texto se distingan del relleno en los dos temas (P-108).

#### Scenario: Píldora marcada en el tema claro

- **WHEN** el usuario marca la píldora «RDP» en el tema claro
- **THEN** el rótulo y el icono se dibujan con PrimarioTexto y se distinguen del relleno azul

#### Scenario: Píldora sin marcar

- **WHEN** la píldora no está marcada
- **THEN** el icono conserva el color de su protocolo y el rótulo usa el color tenue

#### Scenario: Otras vistas con la píldora

- **WHEN** el selector de iconos muestra opciones con el mismo estilo de píldora
- **THEN** el texto de la opción marcada también usa PrimarioTexto

### Requirement: Los colores armados en código siguen el cambio de tema

El sistema SHALL actualizar al cambiar de tema, sin cerrar ni reabrir nada, el gráfico del panel Estado, el punto de estado de cada pestaña, los iconos de la barra de paneles, el logo y los iconos del árbol, tanto cuando el cambio viene del botón del lateral como cuando viene de Preferencias (P-27).

#### Scenario: Gráfico del panel Estado abierto

- **WHEN** el panel Estado está abierto y el usuario cambia el tema
- **THEN** los rótulos del eje y las series del gráfico toman los colores del tema nuevo

#### Scenario: Punto de la pestaña

- **WHEN** hay sesiones abiertas y el usuario cambia el tema
- **THEN** el punto de estado de cada pestaña toma el color del tema nuevo sin esperar a un cambio de estado

#### Scenario: Iconos de la barra de paneles

- **WHEN** el usuario cambia el tema con una sesión abierta
- **THEN** los iconos de la barra de paneles toman el color tenue del tema nuevo

#### Scenario: Cambio desde Preferencias

- **WHEN** el usuario cambia el tema desde Preferencias
- **THEN** se repintan también el árbol, el logo y el botón del tema, como con el botón del lateral

### Requirement: La franja de métricas se lee sobre la superficie de consola

El sistema SHALL dibujar los niveles crítico y de advertencia de la franja de métricas con ConsolaError y ConsolaAdvertencia, y SHALL usar para TextoConsolaTenue un valor con al menos 4,5:1 sobre la superficie de consola, el mismo en las dos paletas (P-68).

#### Scenario: Valor crítico en el tema claro

- **WHEN** la franja muestra un valor crítico en el tema claro
- **THEN** se dibuja con ConsolaError y su contraste sobre la superficie de consola es de al menos 4,5:1

#### Scenario: Valor de advertencia

- **WHEN** la franja muestra un valor de advertencia en cualquiera de los dos temas
- **THEN** se dibuja con ConsolaAdvertencia

#### Scenario: Texto tenue de la consola

- **WHEN** la franja o la barra de búsqueda muestran carga, actividad o «Sin coincidencias»
- **THEN** el texto usa TextoConsolaTenue, con el mismo valor en las dos paletas y contraste de al menos 4,5:1 sobre la superficie de consola

### Requirement: Conectar muestra un indicador de progreso

El sistema SHALL mostrar un indicador de progreso indeterminado de 160 de ancho debajo del texto «Conectando…» mientras la sesión está en estado Conectando, y ocultarlo en los demás estados y cuando el aviso se reutiliza para mostrar un error, tanto en SSH como en RDP (P-103).

#### Scenario: Host que no responde

- **WHEN** el usuario conecta a un host que no responde y la sesión está en estado Conectando
- **THEN** el aviso muestra «Conectando…» con el indicador de progreso en movimiento

#### Scenario: Conexión establecida

- **WHEN** la sesión pasa a Conectada
- **THEN** el indicador de progreso no se muestra

#### Scenario: Error o desconexión

- **WHEN** la sesión pasa a error o a desconectada y el aviso muestra el mensaje
- **THEN** el indicador de progreso no se muestra

### Requirement: El buscador del árbol se maneja con el teclado

El sistema SHALL permitir llegar a un resultado desde el buscador del árbol sin el mouse: Flecha abajo pasa el foco al primer nodo conectable visible y lo selecciona; Enter abre la conexión sólo cuando el filtro dejó exactamente una conectable y, si hay varias, hace lo mismo que Flecha abajo; Escape limpia el texto y, si ya estaba vacío, devuelve el foco al árbol. Además la pista del buscador SHALL seguir visible, atenuada, con foco y texto vacío, y el campo ofrece una «x» para borrar el texto cuando hay texto, sin afectar a las otras vistas que usan el mismo estilo de campo (P-28).

#### Scenario: Un solo resultado

- **WHEN** el usuario escribe un texto que deja una sola conexión y aprieta Enter
- **THEN** la conexión se abre

#### Scenario: Varios resultados

- **WHEN** el filtro deja varias conexiones y el usuario aprieta Enter o Flecha abajo
- **THEN** el foco pasa al primer nodo conectable visible, que queda seleccionado, y no se abre ninguna conexión

#### Scenario: Escape

- **WHEN** el usuario aprieta Escape con texto en el buscador, y después otra vez con el buscador vacío
- **THEN** la primera vez se limpia el texto y la segunda el foco vuelve al árbol

#### Scenario: Pista y borrado

- **WHEN** el buscador tiene el foco y el texto vacío, y después el usuario escribe
- **THEN** la pista se ve atenuada mientras no hay texto y aparece una «x» que borra el texto al apretarla

### Requirement: Cambiar de pestaña por teclado funciona con el foco en el terminal

El sistema SHALL cambiar de pestaña con Ctrl+Tab hacia adelante y con Ctrl+Shift+Tab hacia atrás, con vuelta al principio o al final, tanto con el foco en el terminal como fuera de él, sin enviar un tabulador al servidor; Ctrl+W, Ctrl+B, Ctrl+N y Ctrl+K con el foco en el terminal SHALL llegar al servidor y los tooltips que los mencionan SHALL aclarar que valen con el foco fuera de la sesión (P-69).

#### Scenario: Ctrl+Tab en el terminal

- **WHEN** hay tres sesiones abiertas, el foco está en el terminal de la tercera y el usuario aprieta Ctrl+Tab
- **THEN** se activa la primera pestaña y el servidor no recibe un tabulador

#### Scenario: Ctrl+Shift+Tab

- **WHEN** el usuario aprieta Ctrl+Shift+Tab, con el foco dentro o fuera del terminal
- **THEN** se activa la pestaña anterior, con vuelta a la última desde la primera

#### Scenario: Atajos de readline y tmux

- **WHEN** el foco está en el terminal y el usuario aprieta Ctrl+W, Ctrl+B, Ctrl+N o Ctrl+K
- **THEN** la combinación llega al servidor y la ventana no ejecuta su acción

#### Scenario: Tooltips

- **WHEN** el puntero queda sobre un botón cuyo tooltip menciona Ctrl+W o Ctrl+N
- **THEN** el texto aclara que el atajo vale con el foco fuera de la sesión

### Requirement: El árbol recupera las carpetas abiertas al salir del modo filtrado

El sistema SHALL guardar el conjunto de carpetas abiertas del árbol completo al pasar a modo filtrado (hay texto o un filtro rápido), mantenerlo sin recalcularlo con el árbol podado mientras dure el modo filtrado y restaurarlo al volver al árbol completo; SHALL devolver ese conjunto guardado como estado del árbol si la aplicación se cierra en modo filtrado; no SHALL usar «el árbol está vacío» como señal de primera carga; y SHALL expandir en modo filtrado los nodos que contienen resultados (P-70).

#### Scenario: Vaciar el buscador

- **WHEN** «Producción» y «Laboratorio» están abiertas y «Clientes» cerrada, el usuario busca un texto que sólo coincide dentro de «Clientes» y borra el texto
- **THEN** «Producción» y «Laboratorio» vuelven a estar abiertas y «Clientes» vuelve a estar cerrada

#### Scenario: Apagar un filtro rápido

- **WHEN** el usuario activa y luego apaga un filtro rápido
- **THEN** las carpetas que quedaron fuera del árbol podado recuperan el estado que tenían

#### Scenario: Búsqueda sin resultados

- **WHEN** el usuario busca algo sin resultados, de modo que el árbol queda vacío, y borra el texto
- **THEN** el árbol vuelve al estado anterior a la búsqueda y no al del arranque

#### Scenario: Cierre con filtro activo

- **WHEN** el usuario cierra la aplicación con una búsqueda o un filtro rápido activo
- **THEN** se persiste el estado de carpetas del árbol completo y no el del árbol podado

#### Scenario: Filtro rápido sin texto

- **WHEN** el usuario activa un filtro rápido con las carpetas cerradas
- **THEN** las carpetas que contienen resultados se expanden para mostrarlos

### Requirement: La barra de estado recorta el mensaje largo sin pisar los indicadores

El sistema SHALL repartir la barra de estado inferior en dos columnas, una para el punto y el mensaje y otra para los indicadores de la derecha, de modo que un mensaje largo se recorte con puntos suspensivos sin superponerse a ellos, y SHALL mostrar el texto completo del mensaje en una ayuda (P-102).

#### Scenario: Mensaje largo a 900 px

- **WHEN** la ventana mide 900 px y el mensaje de estado es más largo que el espacio disponible
- **THEN** el mensaje se recorta con puntos suspensivos y no se dibuja debajo de la transferencia, de las sesiones abiertas ni del botón de consola

#### Scenario: Ayuda con el texto completo

- **WHEN** el mensaje está recortado y el puntero queda sobre él
- **THEN** una ayuda muestra el texto completo

#### Scenario: Mensaje corto

- **WHEN** el mensaje cabe en el espacio disponible
- **THEN** se muestra completo y los indicadores conservan su lugar a la derecha

### Requirement: El árbol vacío informa y ofrece una acción

El sistema SHALL mostrar sobre el árbol, cuando no hay filas, un texto tenue centrado con el mismo contenido del contador del pie (incluyendo el filtro rápido cuando se combina con una búsqueda) y un botón «Nueva conexión» si no hay filtros o «Quitar filtros» si los hay; durante la carga muestra «Cargando…»; el panel derecho vacío no pide elegir un servidor cuando no hay ninguno (P-106).

#### Scenario: Primera ejecución sin conexiones

- **WHEN** no hay conexiones guardadas ni filtros
- **THEN** el árbol muestra un texto de lista vacía con el botón «Nueva conexión»

#### Scenario: Filtro o búsqueda sin resultados

- **WHEN** hay un filtro rápido o una búsqueda y el árbol queda sin filas
- **THEN** el árbol muestra el motivo, que nombra tanto la búsqueda como el filtro rápido cuando están activos los dos, y el botón «Quitar filtros»

#### Scenario: Quitar filtros

- **WHEN** el usuario aprieta «Quitar filtros»
- **THEN** se limpian el buscador y los tres filtros rápidos y el árbol se refresca una sola vez

#### Scenario: Carga y panel derecho

- **WHEN** el árbol está cargando, o no hay ninguna conexión y no hay pestaña abierta
- **THEN** el árbol muestra «Cargando…» durante la carga y el panel derecho no pide elegir un servidor del árbol

### Requirement: Una sesión SSH caída conserva el terminal a la vista

El sistema SHALL conservar a la vista, sin entrada de teclado, el terminal con su salida y su historial cuando una sesión SSH se corta después de haber conectado en el intento actual, mostrar el mensaje con «Reintentar» en una franja WPF del marco de la sesión y mantener alcanzables la barra con «Copiar toda la sesión» y «Guardar»; «Reintentar» SHALL disponer el terminal viejo antes de crear el nuevo; y si el error ocurre antes de conectar (autenticación, huella) se mantiene el comportamiento actual (P-66).

#### Scenario: El servidor cierra la sesión

- **WHEN** el usuario escribe exit o la red se corta con la sesión conectada
- **THEN** el terminal sigue a la vista con lo último que mostraba, sin aceptar entrada, y una franja muestra el motivo con «Reintentar»

#### Scenario: Copiar lo último

- **WHEN** la sesión cayó y el terminal sigue a la vista
- **THEN** el usuario puede seleccionar y copiar texto y usar «Copiar toda la sesión» y «Guardar» desde la barra

#### Scenario: Reintentar

- **WHEN** el usuario aprieta «Reintentar» en la franja
- **THEN** el terminal viejo se dispone antes de crear el nuevo y la sesión intenta conectar de nuevo

#### Scenario: Error antes de conectar

- **WHEN** el intento falla en la autenticación o por la huella del servidor sin haber llegado a Conectada
- **THEN** se muestra el aviso de error como hasta ahora y no queda un terminal vacío a la vista

#### Scenario: Reintento que falla tras una conexión buena

- **WHEN** una sesión que ya conectó antes cae, el usuario reintenta y el nuevo intento falla antes de conectar
- **THEN** no queda a la vista un terminal nuevo y vacío

### Requirement: La barra de estado sigue a la pestaña activa

El sistema SHALL actualizar el texto de estado y el punto de color de la barra inferior al elegir otra pestaña, con el estado, el motivo de error y el resumen de la conexión de la sesión que quedó activa; con una pestaña de herramienta oculta el punto y muestra «Listo»; y los avisos informativos de una pestaña que no es la activa no SHALL escribirse en esa barra (P-67).

#### Scenario: Cambiar a una sesión en error

- **WHEN** la sesión A está conectada, la B está en error y el usuario hace clic en la pestaña B
- **THEN** la barra muestra el error de B y el punto toma el color de error

#### Scenario: Volver a una sesión conectada

- **WHEN** el usuario vuelve a la pestaña A
- **THEN** la barra dice «Conectado · » con el destino de A y el punto verde

#### Scenario: Pestaña de herramienta

- **WHEN** el usuario elige una pestaña de herramienta
- **THEN** el punto se oculta y la barra dice «Listo»

#### Scenario: Aviso de una pestaña en segundo plano

- **WHEN** una sesión que no es la activa emite un aviso informativo
- **THEN** la barra de estado no cambia su texto

### Requirement: El tema acompaña a Windows y el botón dice cuál está activo

El sistema SHALL reaplicar el tema cuando Windows cambia su modo mientras la preferencia es «acompañar a Windows», devolviendo la ejecución al hilo de la interfaz y repitiendo lo que hace el cambio manual de tema (repintar iconos, logo y botón), y SHALL dejar de escuchar al cerrar la ventana principal; el tooltip del botón del tema SHALL decir cuál está activo y que un clic lo cambia (P-105).

#### Scenario: Windows pasa a oscuro

- **WHEN** la preferencia es «acompañar a Windows» y Windows cambia a modo oscuro
- **THEN** la aplicación pasa al tema oscuro sin reiniciarse y repinta el árbol, el logo y el botón

#### Scenario: Preferencia fija

- **WHEN** la preferencia es claro u oscuro y Windows cambia de modo
- **THEN** el tema de la aplicación no cambia

#### Scenario: Tooltip del botón

- **WHEN** el puntero queda sobre el botón del tema
- **THEN** el tooltip dice «Tema: » seguido del nombre del modo y que un clic lo cambia

#### Scenario: Cierre de la ventana principal

- **WHEN** se cierra la ventana principal
- **THEN** la aplicación deja de escuchar los cambios de modo de Windows

### Requirement: Marcar una conexión como favorita desde el menú contextual

El sistema SHALL ofrecer en el menú contextual de toda conexión (SSH, RDP y Web) un ítem «Marcar como favorita» o «Quitar de favoritas» según su estado actual, con el icono de favorito, que cambia sólo ese dato mediante una operación puntual del servicio y refresca el árbol sin abrir el editor (P-109).

#### Scenario: Marcar una conexión

- **WHEN** el usuario abre el menú de una conexión que no es favorita y elige «Marcar como favorita»
- **THEN** la conexión queda favorita, aparece la estrella en su fila y no se abre el editor

#### Scenario: Quitar de favoritas

- **WHEN** el usuario abre el menú de una conexión favorita y elige «Quitar de favoritas»
- **THEN** la conexión deja de ser favorita y, con el filtro «Favoritas» activo, desaparece de la vista al refrescar

#### Scenario: Conexión web

- **WHEN** el usuario abre el menú de una conexión Web
- **THEN** el menú ofrece el mismo ítem con el mismo comportamiento

#### Scenario: Fallo al guardar

- **WHEN** la operación falla
- **THEN** se avisa el error como en las demás acciones puntuales del menú y el estado de favorita no cambia

### Requirement: Las filas del panel de estado no se pisan y lo recortado tiene ayuda

El sistema SHALL repartir cada fila de Discos, Actividad de disco, Red, Rutas y Temperaturas del panel de estado en dos columnas, una que ocupa el espacio sobrante y recorta con puntos suspensivos el texto de la izquierda y otra con el ancho natural del texto de la derecha, y SHALL mostrar el valor completo en una ayuda en los textos recortados del panel y en el destino de la paleta de comandos (P-104).

#### Scenario: Punto de montaje largo

- **WHEN** el panel muestra un punto de montaje largo con el panel angosto
- **THEN** el nombre se recorta con puntos suspensivos y no se dibuja encima del detalle de uso

#### Scenario: Ayuda con el valor completo

- **WHEN** el puntero queda sobre un texto recortado del panel de estado
- **THEN** una ayuda muestra el valor completo

#### Scenario: Destino de la paleta de comandos

- **WHEN** el destino de la paleta de comandos está recortado y el puntero queda sobre él
- **THEN** una ayuda muestra el destino completo

#### Scenario: Panel en ventana propia

- **WHEN** el panel de estado se abre en su ventana propia y se estrecha
- **THEN** las filas se comportan igual que en la sesión
