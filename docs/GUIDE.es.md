# Te damos la bienvenida a asukey

asukey es un gestor de contraseñas para Windows 11. Tus contraseñas se quedan **en tu ordenador**, en un archivo cifrado que solo tu contraseña puede leer. No tienes ninguna cuenta en línea. No hay ningún servidor de asukey.

Esta guía sigue un orden práctico: instalar, crear la caja fuerte, importar, conectar el navegador y, después, compartir o sincronizar.

## 1. Instalar

Hay dos formas de instalar asukey: Microsoft Store o GitHub.

### Lo más sencillo: Microsoft Store

1. Abre asukey en Microsoft Store: https://apps.microsoft.com/detail/9PNJ014KZP63
2. Haz clic en **Obtener**.
3. Cuando termine, abre asukey desde el menú Inicio.

Después, la Store mantiene asukey actualizado automáticamente.

### La otra forma: GitHub

1. Abre la página de versiones de asukey en GitHub: https://github.com/sierrda-dev/asukey/releases/latest
2. En **Assets**, descarga el archivo `asukey-…-setup.exe`. Es el instalador: un solo archivo en el que hacer doble clic.
3. Haz doble clic en ese archivo.
4. Windows pide aprobar al editor de asukey. Responde **Sí**. Solo se hace una vez por ordenador.
5. asukey se abre. Después lo encontrarás en el menú Inicio.

Si Windows muestra «Windows protegió su PC»: **Más información › Ejecutar de todas formas**. El instalador aún no está firmado por una autoridad reconocida por Windows.

A partir de ahí, el propio asukey te propone las nuevas versiones. También puedes actualizarlo a mano: descarga el nuevo instalador en la misma página de GitHub y haz doble clic en él. Tu caja fuerte y tus ajustes se conservan.

## 2. Crear tu caja fuerte

1. Elige una **contraseña maestra** larga y fácil de recordar. Es la única que tienes que recordar. Ejemplo de forma: cuatro palabras al azar, `tortuga-tormenta-cuchara-Lisboa`.
2. Guarda el **kit de emergencia** (PDF) e imprímelo. Contiene tu **clave de recuperación**, que sirve si olvidas la contraseña maestra. Sin la contraseña maestra ni el kit de emergencia, nadie puede volver a abrir la caja fuerte. Si te saltas este paso, el Centinela te lo recuerda. Hazlo en cuanto puedas: **Ajustes › Seguridad**.
3. Tu caja fuerte se guarda en `Documentos\asukey\asukey.vault` (o `Documentos\Coffre\Coffre.vault` si se creó antes del cambio de nombre). Cada día se hace automáticamente una copia de seguridad cifrada.

> Nadie puede recuperar tu contraseña maestra por ti, ni siquiera el autor de asukey. Guarda el kit de emergencia en un lugar seguro, fuera del ordenador si puedes.

## 3. Importar tus contraseñas

1. En tu navegador o en tu antiguo gestor, exporta tus contraseñas a un archivo.
2. En asukey: **Ajustes › Importar y exportar › Importar desde…**.
3. Elige la línea que corresponde al archivo que has obtenido (exportación de Chrome, Edge o Firefox, o archivo de otro gestor).
4. asukey añade los elementos a tu caja fuerte.
5. Después, elimina el archivo exportado. Suele contener tus contraseñas sin cifrar, es decir, legibles sin contraseña.

En Chrome o Edge, la exportación está en **Configuración › Contraseñas › Exportar**.

## 4. Añadir la extensión del navegador

La extensión rellena tus credenciales en Chrome, Edge, Brave y Firefox. También puede usar passkeys. Una **passkey** (clave de acceso) sirve para iniciar sesión sin escribir ninguna contraseña.

1. En asukey: **Ajustes › Navegador › Instalar…**.
2. Elige tu navegador y haz clic en **Abrir la tienda**.
3. Instala la extensión desde la tienda del navegador.
4. En la extensión, haz clic en **Conectar con asukey**. asukey pasa a primer plano y pregunta **¿Autorizar este navegador?**. Acepta.
5. Si no es posible conectar con un clic: en asukey, **Ajustes › Navegador**, copia el código y escríbelo en la extensión. El código es válido 5 minutos.

asukey debe estar abierto para que la extensión funcione. Si la caja fuerte está bloqueada, la extensión propone desbloquearla.

Opera, Vivaldi y los demás navegadores basados en Chrome usan la extensión de Chrome.

### Passkeys sin la extensión (Windows 11)

Con Windows 11 actualizado (actualización de seguridad de noviembre de 2025 o posterior), asukey puede ser el gestor de passkeys de Windows. Los sitios, en todos los navegadores, y las aplicaciones pueden entonces guardar y usar sus passkeys en asukey, con Windows Hello.

1. **Ajustes › Passkeys › Gestor de passkeys de Windows**: activa la opción.
2. Windows abre **Configuración › Cuentas › Claves de acceso › Opciones avanzadas**: activa **asukey**.
3. En un sitio, elige «Crear una clave de acceso». Windows propone asukey. Si la caja fuerte está bloqueada, asukey se abre y espera tu contraseña o Windows Hello.

Las passkeys guardadas por la extensión y por Windows son las mismas: una passkey creada en un lado funciona en el otro.

## 5. Compartir una caja fuerte

Una caja fuerte compartida es un archivo cifrado guardado en una **carpeta sincronizada** que ven todos los miembros (OneDrive, Google Drive, Dropbox, iCloud, pCloud o una carpeta de red). Cada miembro la abre con su propia clave. El servicio de almacenamiento no puede leer nada. Todo se hace en la página **Compartir** de la barra lateral.

### La persona que comparte

1. Página **Compartir** › **Nueva caja fuerte compartida**: elige un modelo (Familia, Pareja, Equipo…), un nombre y dónde guardarla.
2. Indica el nombre de la persona a la que invitas y lo que podrá hacer (**Añadir y modificar** o **Solo ver y copiar**).
3. asukey muestra un **código de seis palabras** y un mensaje listo para enviar. Haz clic en **Copiar el mensaje** y pégalo en un SMS, un chat o un correo.
4. Comparte la carpeta `asukey\Partagés` con esa persona en OneDrive o Google Drive (clic derecho › Compartir, con permiso de modificación). El botón **Abrir la carpeta** te lleva hasta ella.

Cuando la persona haya escrito el código, asukey le dará acceso la próxima vez que abras la caja fuerte, y te avisará.

Para compartir una caja fuerte que ya tienes: clic derecho en la caja fuerte › **Compartir esta caja fuerte…**. Para compartir un solo elemento: botón **Opciones** de la ficha › **Envío seguro…**. Crea una página cifrada para una persona, con un código que se transmite aparte.

### La persona invitada

1. Añade la carpeta compartida a tu OneDrive («Compartido conmigo» › **Añadir a mi OneDrive**) o a tu Google Drive.
2. Página **Compartir** › **He recibido una invitación**. asukey encuentra la invitación automáticamente. Escribe el código de seis palabras.
3. **Compara los seis emojis de identidad** con la persona que te invita, en persona o por teléfono. Si son idénticos, la invitación es realmente suya.

Ves la caja fuerte enseguida, en modo de solo lectura. Podrás modificarla, si tu rol lo permite, cuando el propietario haya abierto asukey.

Los cambios de cada persona se fusionan automáticamente, aunque dos personas modifiquen la caja fuerte a la vez. La página Compartir muestra quién ha cambiado qué. Quitar a un miembro cambia la clave de la caja fuerte: esa persona ya no ve los elementos nuevos. Una invitación sin usar caduca por sí sola. También puedes cancelarla desde la página Compartir.

## 6. Varios dispositivos y acceso de emergencia

- **Sincronizar con un servicio**: **Ajustes › Sincronización**. Puedes conectar OneDrive, Google Drive o Dropbox, indicar un servidor WebDAV o mover la caja fuerte a una carpeta ya sincronizada. En el otro ordenador, en el primer inicio: **Sí, en otro dispositivo**, y después el mismo servicio y la misma contraseña maestra (y la clave secreta, si tienes una). Los cambios hechos en un lado aparecen en el otro.
- **Sincronizar sin nube**: **Ajustes › Sincronización › Directamente entre tus dispositivos**. Tus dispositivos se envían la caja fuerte cifrada por la red local, sin nube ni servidor. Activa **Sincronizar por la red local**; después, **Añadir un dispositivo…** muestra un código. En el dispositivo nuevo: **Sí, en otro dispositivo › Por Wi-Fi, con un código**. Los dos deben estar en la misma red, con asukey abierto y desbloqueado.
- **Si la misma ficha se modifica en dos dispositivos** antes de sincronizarse, asukey conserva las dos versiones y te deja elegir.
- **Acceso de emergencia**: alguien cercano que usa asukey te da su código para compartir. **Ajustes › Acceso de emergencia › Añadir…** crea un archivo `.coffre-secours` que solo esa persona puede abrir. Entrégalo como un sobre cerrado. Llegado el día, elige **Ajustes › Acceso de emergencia › Abrir un acceso de emergencia recibido** y obtiene una copia de tu caja fuerte (sin los archivos adjuntos), protegida con su propia contraseña.

## 7. Conviene saber

- **Actualizaciones**: cuando sale una nueva versión, asukey te la propone con sus novedades. «Actualizar ahora» la instala y vuelve a abrir asukey. Tu caja fuerte y tus ajustes se conservan. La versión de Microsoft Store se actualiza desde la Store; la instalada desde GitHub, desde el propio asukey.
- **El inicio** reúne tus favoritos, los elementos recientes y los que abres a menudo. Para copiar un campo desde ahí con un clic, abre una ficha, pasa el ratón por el campo y haz clic en la chincheta. **Personalizar el inicio**, al final de la página, elige las secciones y su orden.
- **Ctrl+Mayús+Espacio** abre la búsqueda rápida desde cualquier aplicación. Pide una contraseña, un código 2FA, una contraseña nueva o una ficha por añadir: Intro copia y la ventana se cierra. **Ctrl+Mayús+Intro** escribe el usuario y la contraseña en la aplicación que estabas usando. El atajo se cambia en **Ajustes › Apariencia › Atajo de la búsqueda rápida**.
- **El icono junto al reloj** (a veces detrás de la flecha): un clic abre la búsqueda rápida; con el clic derecho puedes abrir, bloquear o salir de asukey. Mientras esté visible, cerrar la ventana deja asukey abierto. **Ajustes › Apariencia › Icono junto al reloj** lo quita.
- **Clic derecho** en un elemento de la lista: copiar, abrir el sitio, **mostrar en grande** (para copiar una contraseña en una tele o una consola).
- **Windows Hello** (rostro, huella, código PIN): **Ajustes › Seguridad**. Una llave de seguridad USB también puede desbloquear asukey, si la añades.
- El **Centinela** señala las contraseñas débiles, reutilizadas o aparecidas en filtraciones y te guía para cambiarlas una a una.
- Un **código 2FA** es un número que cambia cada 30 segundos. asukey puede guardarlo junto a la credencial y rellenarlo en el navegador. Para añadirlo: muestra el código QR del sitio, haz clic en **Editar**, añade el campo **Código 2FA** si no está y haz clic en su icono de código QR. asukey lo lee en la pantalla.
- **Con el teclado**, en una ficha abierta: **Ctrl+C** copia el usuario, **Ctrl+Mayús+C** la contraseña, **Ctrl+Alt+C** el código 2FA y **Ctrl+E** edita. **Mayús+F1** muestra todos los atajos.
- asukey se bloquea automáticamente tras un tiempo de inactividad y cuando bloqueas Windows.
- Para desinstalar: **Configuración de Windows › Aplicaciones › asukey › Desinstalar**. El archivo de tu caja fuerte en Documentos no se elimina.

## 8. Límites de esta versión

asukey aún no ha pasado una auditoría de seguridad independiente. Una auditoría es una revisión del código por especialistas externos. Conserva otra copia de tus contraseñas importantes (exportación de tu antiguo gestor, kit de emergencia impreso) hasta asegurarte de que todo funciona para ti.

Sin servidor, dos cosas siguen siendo imposibles: retirar a distancia un acceso de emergencia ya entregado e imponer un plazo de espera antes de su uso.
