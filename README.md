# ADB Wireless Transfer

Suite ligera de escritorio para Windows (C# + WPF nativo, sin dependencias externas ni Visual Studio) diseñada para **compilar, transferir e instalar archivos `.apk` en Android por Wi-Fi** sin cables.

## Aplicaciones incluidas

### 1. ADB Wireless Transfer (`InstaladorAPKWiFi.cs`)
Interfaz visual minimalista para enviar e instalar archivos `.apk` directamente en tu dispositivo Android mediante depuración inalámbrica (ADB sobre Wi-Fi):
- **Descubrimiento automático por mDNS:** detecta y conecta tu teléfono en la red local sin escribir direcciones IP.
- **Asistente de emparejamiento inicial:** pestaña guiada para vincular el dispositivo una sola vez con el código de 6 dígitos de Android 11+.
- **Progreso real en dos fases:** transfiere el `.apk` midiendo los bytes reales enviados (`adb push`) y ejecuta la instalación silenciosa (`pm install -r`), cambiando la barra a verde al finalizar.
- **Arrastrar y soltar o selector seguro:** admite arrastrar uno o varios `.apk` sobre la ventana, abrirlos como argumentos desde el menú «Enviar a» o seleccionarlos con respaldo automático compatible.
- **Estética nativa Windows 11:** paleta carbón oscuro / modo claro intercambiable, barra de título oscura nativa (`DwmSetWindowAttribute`) y arranque limpio sin destello blanco (`DWMWA_CLOAK`).

### 2. Compilador APK (`CompiladorAPK/CompiladorAPK.cs`)
Herramienta complementaria para proyectos Android (Gradle) en Windows:
- **Sincronización opcional sin tildes ni espacios:** permite compilar directamente en el proyecto origen o sincronizar `app\src` con `robocopy /MIR` hacia una carpeta auxiliar limpia preservando las cachés incrementales de Gradle.
- **Progreso y tiempo estimado en vivo:** lee las tareas de Gradle en tiempo real, estima los segundos restantes y recuerda las últimas rutas en un archivo local `config.txt` (no versionado).
- **Integración directa:** al terminar, permite abrir la carpeta del `.apk`, copiar su ruta o enviarlo directamente a **ADB Wireless Transfer** en un clic.

---

## Requisitos previos

- **Windows 10 u 11** (con `.NET Framework 4.x`, incluido por defecto en el sistema).
- **Android Platform Tools (`adb`)** instalado en el `PATH` del sistema o en `%LOCALAPPDATA%\Android\Sdk\platform-tools`.
- Teléfono con **Android 11 o superior** conectado a la **misma red Wi-Fi** (misma banda) que el PC.

---

## Cómo compilar

No necesitas Visual Studio ni instalar SDKs adicionales; el script utiliza `csc.exe` integrado en Windows:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

Si además deseas crear automáticamente los accesos directos en el **Escritorio**, el **Menú Inicio** y el menú contextual **Enviar a**:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -InstalarAccesos
```

Esto generará:
- `InstaladorAPKWiFi.exe`
- `CompiladorAPK\CompiladorAPK.exe`

---

## Uso rápido

1. **Emparejamiento inicial (una sola vez):**
   - En Android ve a **Ajustes → Opciones de desarrollador → Depuración inalámbrica**.
   - Actívala y toca en **Vincular dispositivo con código de vinculación**.
   - Abre **ADB Wireless Transfer**, ve a la pestaña **Emparejar (primera vez)**, espera a que detecte la `IP:puerto` (o escríbela), introduce los 6 dígitos y pulsa **Enter**.
2. **Instalación diaria:**
   - Arrastra cualquier `.apk` a la ventana de **ADB Wireless Transfer** (o usa el botón **Seleccionar archivo APK...**).

> **Consejo:** si el radar automático (mDNS) no detecta tu teléfono, comprueba en Windows que tu perfil de red Wi-Fi esté en **Privado** y que ambos dispositivos estén en la misma banda (2,4 GHz o 5 GHz).

---

## Licencia

Distribuido bajo licencia [MIT](LICENSE).
