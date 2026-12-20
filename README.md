# Madi Soundboard

Tus sonidos locales en los auriculares y en cualquier aplicación que acepte un micrófono, junto con tu voz. Para Windows 10 y 11 de 64 bits.

## Instalar y usar

1. Descarga y abre **MadiSoundboard-Setup-x64.exe** desde [GitHub Releases](https://github.com/Madirex/MadiSoundboard/releases/latest). El instalador incluye el micrófono virtual y permite activar **Iniciar con Windows**. Acepta el permiso de Windows y reinicia si el instalador lo pide.
2. Abre **Madi Soundboard**. La app conecta el audio automáticamente y recuerda tus dispositivos. Importa un WAV o MP3 y pulsa su portada para reproducirlo.
3. En tu aplicación de voz, grabación o streaming, elige **MadiCable (VB-Audio Virtual Cable)** como entrada y tus auriculares como salida.

El instalador permite usar el nombre **MadiCable** y desactivar la salida adicional de 16 canales. Windows muestra una salida de reproducción para enviar la mezcla y un micrófono para recibirla. Si desmarcas la opción en una instalación nueva, el micrófono se llama **CABLE Output**. Para recuperar la salida multicanal, abre `mmsys.cpl`, entra en **Reproducción**, muestra los dispositivos deshabilitados y habilita **CABLE In 16ch**.

## Audio y bandeja del sistema

Abre **Audio** para cambiar los ajustes. Si quieres elegir otros dispositivos, pulsa **Desconectar audio**, selecciónalos y pulsa **Conectar audio**. Si falta un dispositivo guardado, el panel se abre para que puedas elegir otro.

Activa **Escuchar mi micrófono** para oír tu voz con la reducción de ruido aplicada. La escucha local está desactivada inicialmente y se guarda en tu perfil.

En **Audio**, ajusta **Sonidos (yo) %** para tus auriculares y **Sonidos (otros) %** para el micrófono virtual, de forma independiente, entre 0 y 250. El volumen individual de cada sonido (también de 0 a 250 %) se combina con cada uno de estos ajustes. Los perfiles anteriores comienzan con el mismo volumen de sonidos en ambas salidas.

En **Audio**, ajusta **Voz %** entre 0 y 250. **Reducir ruido de fondo** está activado inicialmente. Activa **Puerta de ruido** para silenciar el micrófono por debajo del umbral; el deslizador va de -60 a 0 dB y empieza en -57 dB. Con la puerta desactivada, el deslizador queda inactivo.

La **X** oculta la ventana. El micrófono, la mezcla y los atajos siguen activos. Haz clic en el icono junto al reloj para volver a abrir la app. Para cerrarla por completo, haz clic derecho en el icono y elige **Salir**. Con **Iniciar con Windows**, la app arranca en la bandeja.

## Tu biblioteca

Arrastra archivos a la ventana o pulsa **Añadir sonido**. Haz clic en una portada para reproducirla. Abre **•••** para cambiar la imagen, el nombre, el volumen o el atajo. Escribe parte del título en **Buscar** para encontrar un clip.

## Atajos globales

Pulsa el campo de atajo, mantén pulsadas todas las teclas de la combinación y después suéltalas. Puedes combinar varias teclas normales, teclas de función y modificadores (Ctrl, Alt, Mayús y Windows). Por ejemplo, Ctrl + Mayús + A + B. Esc cancela la edición. Los atajos anteriores se migran automáticamente.

Los atajos funcionan con Madi en la bandeja y permiten que los juegos reciban las teclas también. Si dos atajos comparten teclas, la combinación más larga tiene prioridad cuando se completa dentro de 140 ms. En el modo Pulsa para bucle, al soltar una de las teclas se detiene el sonido.

## Grabar audio del PC

Para grabar audio del PC, pulsa **Grabar** en la barra superior. La grabadora aparece a la derecha y muestra el tiempo y la forma de onda en directo. Pulsa **● Grabar** para una toma sin límite o **● Grabar últimos 30 segundos** para empezar una captura que descarta en tiempo real todo el audio anterior a esos 30 segundos. El contador de este modo llega hasta 00:30. No se guarda en disco mientras está activa. Pulsa **■ Detener** cuando quieras; entonces podrás reproducir o pausar, volver al inicio, recortar, elegir un nombre y una miniatura y pulsar **Guardar sonido**.

Las miniaturas nuevas se guardan como PNG y conservan la transparencia. Puedes elegir imágenes PNG, JPG, BMP, GIF y WebP. Si eliges una imagen animada, se usa su primer fotograma. Las portadas JPG de versiones anteriores siguen siendo compatibles; para recuperar una transparencia perdida, vuelve a elegir el archivo original.

## Stream Deck

1. Instala Madi Soundboard 0.16.4 o posterior y ábrelo.
2. Descarga y abre `com.madirex.madisoundboard.streamDeckPlugin` desde la misma publicación. Requiere Stream Deck 7.1 o posterior.
3. En Stream Deck, arrastra **Madi Soundboard → Reproducir sonido** a una tecla y elige el sonido.
4. Si tienes diales, arrastra **Madi Soundboard → Avanzar y retroceder** a uno de ellos. Gira a la derecha para avanzar o a la izquierda para retroceder. Cada paso mueve 5 segundos, o 1 segundo si mantienes pulsado el dial. La pantalla muestra el tiempo transcurrido y el progreso de la última pista activa. Si está en pausa, seguirá pausada.

La acción de dial requiere Madi Soundboard 0.16.4 y el plugin 1.7.0 o versiones posteriores. Las teclas quedan transparentes mientras se carga la portada.

En reposo, el texto de las teclas usa las opciones normales de Stream Deck. Los nombres largos de los sonidos se reparten automáticamente en varias líneas. Durante la reproducción, el plugin usa un estado con el título nativo oculto para dibujar el texto debajo del indicador de audio. Si arrastras una carpeta de WAV y MP3 a Madi, se crea una carpeta con ese nombre. Una imagen llamada `folder.png`, `cover.png`, `icon.png` o sus variantes JPG se usa como icono de la carpeta; las imágenes con el mismo nombre que un audio se usan como portada.

Al lanzar un sonido desde Stream Deck, la tecla muestra el tiempo restante en **m:ss** y unas barras que siguen el nivel del audio. La miniatura mantiene la proporción y el encuadre durante toda la reproducción. Cuando acaba o se detiene, vuelve a su miniatura y nombre. Requiere el plugin 1.6.0 y Madi Soundboard 0.15.0 o posteriores.

Las carpetas de Madi se pueden abrir y anidar. Sus tarjetas tienen un pequeño icono de carpeta en la esquina inferior derecha. Arrastra un sonido sobre una carpeta para moverlo dentro, o sobre **Volver** para sacarlo al nivel anterior. Arrastra una carpeta con subcarpetas para copiar toda su estructura. Con clic derecho sobre una carpeta puedes cambiar su nombre, su icono o eliminarla. Al eliminarla, sus sonidos y subcarpetas se mueven a **Backups** para que puedas recuperarlos.

Para cortar toda la reproducción, asigna la acción **Detener sonidos**.

El plugin utiliza una conexión local de Windows y respeta los modos de reproducción configurados en Madi. Los sonidos siguen en tu biblioteca local. Para construir el paquete del plugin desde el código fuente, ejecuta `./streamdeck/build-plugin.ps1`.

## Reproducción

El panel derecho permanece visible aunque no haya ningún audio en edición. Al lanzar un clip, o al abrirlo con **•••**, puedes editar allí su miniatura, nombre, volumen y atajo. Los cambios se guardan por sonido.

| Modo | Qué hace al volver a pulsar |
| --- | --- |
| Reproducir y detener (predeterminado) | Detiene el clip. El siguiente clic empieza desde el principio. |
| Reproducir y superponer | Añade otra reproducción del mismo clip. |
| Reproducir y pausar | Alterna entre pausa y continuación desde el mismo punto. |
| Reproducir y reiniciar | Vuelve al principio inmediatamente. |
| Pulsa para bucle | Mantén pulsada la portada o la tecla del atajo. Al soltarla se detiene. |

**Detener otros sonidos** está activo inicialmente. Desmárcalo para combinar clips distintos. **Silenciar otros sonidos** los deja avanzar en silencio mientras suena el seleccionado. Estas dos opciones se excluyen entre sí. **Silenciar voz** suspende la voz durante el clip y respeta el silencio general del micro. **Bucle** repite el clip sin mantener pulsado el botón.

Pulsa **Esc** en la ventana o **Detener** para cortar todos los clips. El mezclador limita los picos antes de enviarlos a los auriculares.

En **Audio** puedes ajustar la reducción de ruido de tu voz. Si la aplicación que recibe la mezcla vuelve a procesarla, desactiva allí la supresión de ruido y la ganancia automática.

## Versión portátil

Descomprime **MadiSoundboard-Portable-x64.zip** y abre **MadiSoundboard.exe**. Puedes usar los auriculares desde el primer momento. La mezcla de voz y sonidos estará disponible si Windows ya tiene activado el micrófono incluido en el instalador.

Pulsa **Ver perfil** para abrir `%LOCALAPPDATA%\MadiSoundboard\Profiles\Default`. La carpeta contiene `profile.json` con los títulos, grupos, atajos y ajustes. Los sonidos sin grupo están en la raíz; las carpetas anidadas mantienen la misma estructura en disco. Por ejemplo, `Memes/Rajoy/Aplausos.mp3` y `Memes/Rajoy/Aplausos.png`, junto a `Memes/Rajoy/__group_icon.png` si tiene icono. Los PNG importados se conservan sin convertirlos a JPEG. Al cambiar el título desde la app se actualizan ambos nombres. Los duplicados llevan un sufijo como `(2)`.

Para hacer una copia de seguridad, cierra la aplicación y copia la carpeta **Default** completa a otra ubicación. Para restaurarla, guarda primero una copia del perfil actual y coloca la carpeta recuperada en esa misma ruta con la app cerrada. La primera actualización desde el formato anterior conserva los originales en `%LOCALAPPDATA%\MadiSoundboard\Backups\Legacy`.

## Compilar

Ejecuta `powershell -ExecutionPolicy Bypass -File .\build.ps1` en Windows x64 con .NET Framework 4.8. La primera compilación descarga las dependencias verificadas por SHA-256. Los paquetes quedan en `dist`. Usa `-PortableOnly` para generar solo el ZIP.

Madi Soundboard usa [NAudio](https://www.nuget.org/packages/NAudio/1.10.0), [RNNoise](https://gitlab.xiph.org/xiph/rnnoise) y [libwebp](https://github.com/webmproject/libwebp). El instalador incluye [VB-CABLE de VB-Audio](https://vb-audio.com/Cable/) como micrófono virtual. VB-CABLE es donationware y acepta contribuciones. Windows gestiona ese dispositivo compartido de forma independiente, por lo que también puede seguir disponible para otros programas tras desinstalar Madi Soundboard.
