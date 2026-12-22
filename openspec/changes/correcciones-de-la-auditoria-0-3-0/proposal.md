## Why

La auditoría de la 0.3.0 encontró 114 problemas verificados contra el código: defectos del terminal y
del resto del sistema (algunos de seguridad), huecos en las herramientas de Docker y de nginx como
proxy reverso, y fricciones de la interfaz. Se aceptaron todos, y este cambio los corrige juntos para
publicar la 0.3.1.

## What Changes

- Terminal: pegado sin controles ni marca de cierre del bracketed paste, historial con tope, entrada
  de caracteres fuera del plano básico, salida masiva sin bloquear la interfaz, escritura desde otros
  hilos, búsqueda en pantalla alternativa, archivado de regiones de desplazamiento, líneas
  continuadas, BEL y títulos OSC, y atajos que hoy no llegan al servidor.
- Sesiones y sistema: descargas SFTP que no escriben fuera del destino, huellas de host, ciclo de vida
  de clientes, túneles, paneles y sesiones RDP, comandos remotos sin inyección, portapapeles,
  instalador y desinstalador, base ilegible y errores que hoy se pierden.
- Docker: escalada a sudo en acciones, lecturas y registro en vivo, tiempos de espera, registro con
  filtro y ventana de tiempo, motivo de caída de un contenedor, acciones por servicio, limpieza,
  shell en el contenedor y una vista de 20 stacks manejable.
- nginx como proxy reverso: parseo correcto de bloques, comentarios, listen e include; nginx dentro de
  un contenedor; mapa dominio → location → destino; rutas rotas; vencimiento de certificados;
  validar antes de recargar y registros por dominio.
- Ventana principal: paleta de comandos, contraste de las paletas, colores que siguen el tema,
  pestañas, buscador del árbol por teclado, barra de estado, favoritas y accesibilidad.
- Ventanas secundarias: diálogos con Enter y Escape coherentes, confirmaciones destructivas, mensajes
  largos, textos truncados, validación y foco inicial.
- Versión 0.3.1 con su historial y README.

## Capabilities

### New Capabilities

- `terminal`: comportamiento del emulador xterm, del pegado, de la entrada de teclado y de la salida.
- `sesiones-y-sistema`: sesiones SSH, SFTP, túneles, RDP, actualizaciones, instalador y comandos remotos.
- `docker`: lectura, acciones y registro de contenedores y stacks compose.
- `nginx-y-proxy-reverso`: descubrimiento y parseo de nginx, mapa de dominios y destinos, y operación.
- `ventana-principal`: árbol, pestañas, sesiones, paleta de comandos, temas y barra de estado.
- `ventanas-secundarias`: diálogos, editores, visores y paneles fuera de la ventana principal.

### Modified Capabilities

Ninguna: `openspec/specs/` está vacío.

## Impact

- Proyectos: `Terminal`, `Ssh`, `Rdp`, `Platform`, `Infrastructure`, `UseCases`, `Domain` y `App`, con
  sus pruebas. El instalador (`installer/CafManagerConection.nsi`).
- Sin cambios de esquema de la base ni migraciones; las preferencias nuevas usan el almacenamiento de
  preferencias existente.
- `Directory.Build.props`, `README.md` y `CHANGELOG.md` pasan a la 0.3.1.
