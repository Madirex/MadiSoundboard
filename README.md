# Madi Soundboard

Tus sonidos locales en los auriculares y en Discord, junto con tu voz. Para Windows 10 y 11 de 64 bits.

## Instalar y usar

1. Descarga y abre **MadiSoundboard-Setup-x64.exe** desde [GitHub Releases](https://github.com/Madirex/MadiSoundboard/releases/latest). El instalador incluye el micrófono virtual y deja activado **Iniciar con Windows**. Acepta el permiso de Windows y reinicia si el instalador lo pide.
2. Abre **Madi Soundboard**, elige tu micro y tus auriculares y pulsa **Conectar audio**. Importa un WAV o MP3 y pulsa **Reproducir**. En **Editar sonido** puedes asignar un atajo global y ajustar su volumen.
3. En **Discord → Ajustes de usuario → Voz y vídeo**, elige **CABLE Output** como entrada y tus auriculares como salida. Habla y lanza un clip en la [prueba de micrófono de Discord](https://support.discord.com/hc/es/articles/360020641332-Mic-Testing).

La app aplica reducción de ruido **Alta**, **Suave** o **Desactivada** solo a tu voz. En Discord, desactiva Krisp, la cancelación de eco y el control automático de ganancia si aparecen, para evitar que vuelva a filtrar la mezcla. Usa **Actividad de voz** si quieres lanzar clips sin pulsar el botón de hablar. Si se recortan clips suaves, ajusta la [sensibilidad de entrada de Discord](https://support.discord.com/hc/es/articles/211376518-Voice-Input-Modes-101-Push-to-Talk-Voice-Activated).

## Versión portátil

Descomprime **MadiSoundboard-Portable-x64.zip** y abre **MadiSoundboard.exe**. Puedes usar los auriculares desde el primer momento. Discord estará disponible si Windows ya tiene activado el micrófono incluido en el instalador.

Los sonidos se copian a `%LOCALAPPDATA%\MadiSoundboard\Sonidos`. La reproducción, la mezcla y la reducción de ruido funcionan en el equipo, sin cuenta ni conexión. Para conservar tu biblioteca, guarda una copia de la carpeta `%LOCALAPPDATA%\MadiSoundboard`.

## Compilar

Ejecuta `powershell -ExecutionPolicy Bypass -File .\build.ps1` en Windows x64 con .NET Framework 4.8. La primera compilación descarga las dependencias verificadas por SHA-256. Los paquetes quedan en `dist`. Usa `-PortableOnly` para generar solo el ZIP.

Madi Soundboard usa [NAudio](https://www.nuget.org/packages/NAudio/1.10.0) y [RNNoise](https://gitlab.xiph.org/xiph/rnnoise). El instalador incluye [VB-CABLE de VB-Audio](https://vb-audio.com/Cable/) como micrófono virtual. VB-CABLE es donationware y acepta contribuciones. Windows gestiona ese dispositivo compartido de forma independiente, por lo que también puede seguir disponible para otros programas tras desinstalar Madi Soundboard.
