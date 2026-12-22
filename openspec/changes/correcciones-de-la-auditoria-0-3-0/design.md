## Context

La auditoría de la 0.3.0 dejó 114 problemas, cada uno con evidencia, propuesta y verificación en el
artifact de decisiones. Todos se aceptaron. Tocan casi todos los proyectos, y unos pocos archivos
concentran el trabajo: `SessionView.xaml.cs` (27 problemas), `PanelesPlataforma.cs` (25),
`MainWindow.xaml.cs` (22), `SessionView.Paneles.cs` (21), `ControlDeDocker.cs` (18).

## Goals / Non-Goals

**Goals:**

- Corregir los 114 problemas con la propuesta aceptada de cada uno y, donde hubo disenso, con la
  recomendación del verificador.
- Pruebas automáticas para cada corrección que se pueda probar sin el servidor ni la interfaz real.
- Publicar el resultado como 0.3.1.

**Non-Goals:**

- Cambios de esquema de la base, migraciones o escrituras sobre datos existentes.
- Las fases 2 a 4 del rediseño con WPF-UI: lo de interfaz se resuelve sobre los controles actuales.
- Reescrituras que no pida un problema.

## Decisions

- **Un carril por capacidad, tandas en serie dentro de cada carril.** Los seis carriles avanzan en
  paralelo porque sus archivos casi no se cruzan; dentro de un carril las tandas se suceden para no
  editar lo mismo a la vez. Donde dos carriles tocan el mismo archivo, cada uno edita sólo su tramo
  con reemplazos puntuales.
- **Pegado.** `NormalizarPegado` descarta ESC, DEL, los C0 salvo TAB y CR, y los C1, en los dos modos;
  sin ESC no puede viajar la marca de cierre del bracketed paste.
- **Atajos con el foco en el terminal.** Ctrl+Tab y Ctrl+Shift+Tab cambian de pestaña hacia los dos
  lados. Ctrl+RePág y Ctrl+AvPág se liberan hacia el servidor (el historial sigue con Shift+RePág y
  Ctrl+Shift+RePág/Inicio/Fin). Ctrl+- sigue siendo zoom. Ctrl+W, Ctrl+B, Ctrl+N y Ctrl+K no se
  reenvían a la aplicación: son de readline y tmux.
- **Tope del historial del terminal: 200 000 líneas**, en Preferencias, en la lectura de la base y en el
  setter del búfer. Un valor mayor ya guardado se acota al leerlo, sin reescribir la base.
- **Salida masiva.** Una cola propia y un único drenaje pendiente en el hilo de interfaz, con un
  presupuesto de tiempo por tanda, en lugar de un `BeginInvoke` por bloque; la escritura no depende del
  handle del control.
- **Contraste.** En el tema oscuro, `PrimarioTexto` pasa a casi negro y `BotonDestructivo` toma su texto
  de la paleta; las siglas, chips e insignias eligen blanco o casi negro según el mayor contraste con
  su fondo. Los rellenos del tema oscuro no cambian.
- **Paleta de comandos.** La recomendación híbrida del verificador: si hay un comando elegido, Enter lo
  ejecuta; si no, el primer Enter elige y muestra el primero y el segundo lo ejecuta; Shift+Enter lo
  escribe sin ejecutar. Lo editado no se pierde sin confirmar.
- **nginx.** Un resolvedor puro en `Platform` cruza los destinos parseados con los puertos en escucha y
  los contenedores ya leídos, para poder probarlo con listas fijas. Validar con `nginx -t` antes de
  recargar, y recargar sólo con confirmación.
- **Preferencias nuevas** usan el almacenamiento clave-valor existente (`application_settings`); no
  hace falta esquema nuevo.
- **Nombres y valores.** Donde la propuesta deja un nombre o un valor «a decidir», se toma la
  recomendación del verificador o, si no la hay, el más simple coherente con el código vecino. Todos los
  nombres nuevos y los valores elegidos quedan listados para que el usuario los revise.

## Risks / Trade-offs

- [Dos carriles editan el mismo archivo a la vez] → sólo reemplazos puntuales con anclas únicas, nunca
  reescribir el archivo entero; si un reemplazo falla porque el archivo cambió, se vuelve a leer.
- [Los carriles no compilan mientras trabajan] → al final una sola compilación de la solución corrige lo
  que no cierre, y después corre la suite completa una vez.
- [Cambios de concurrencia del terminal sin poder medir contra un servidor] → pruebas con hilos y reloj
  inyectable; la prueba manual queda para el usuario sobre la 0.3.1.
- [Acciones nuevas que escriben en el servidor (recargar nginx, limpiar Docker, entrar al contenedor)] →
  siempre con confirmación destructiva y mostrando el comando que se va a ejecutar.
