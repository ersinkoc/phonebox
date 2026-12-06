<p align="center"><img src="../agent/PhoneBox.Agent/phonebox.ico" width="72" alt="Icono de PhoneBox"></p>

<h1 align="center">PhoneBox</h1>

<p align="center">
  <a href="../README.md">English</a> ·
  <b>Español</b>
</p>

<p align="center"><b>Convierte un teléfono Android antiguo en un panel de escritorio para tu Mac.</b><br>
Estadísticas del Mac, sesiones de programación con IA, música y controles táctiles por USB o Wi-Fi.<br>
Sin root, sin cuenta de PhoneBox ni servicio en la nube.</p>

> **Sobre este fork.** Es un fork personal, centrado en macOS, de [ersinkoc/phonebox](https://github.com/ersinkoc/phonebox),
> recortado a lo que uso. El agente de escritorio funciona solo en macOS; se eliminaron las compilaciones e instaladores
> de Windows y Linux y varias integraciones (consulta el [registro de cambios](../CHANGELOG.md)). El producto y el código
> conservan el nombre PhoneBox.

<p align="center">
  <a href="#inicio-rápido"><b>Inicio rápido</b></a> ·
  <a href="https://github.com/juandf/PhoneDeck"><b>Este fork</b></a> ·
  <a href="https://github.com/ersinkoc/phonebox"><b>Proyecto original</b></a>
</p>

<p align="center"><img src="hero-0.6.png" width="900" alt="PhoneBox en tres teléfonos"><br>
<sub>Diseños de ejemplo con datos de demostración.</sub></p>

PhoneBox combina una **aplicación Android** a pantalla completa con un ligero **agente de escritorio** para macOS. Diseña tu panel en un editor visual web: **119 widgets**, **29 plantillas**, varias páginas y vista previa en vivo.

## Qué puedes hacer

| Uso | Qué aparece en el teléfono |
|---|---|
| **Monitorización del Mac** | CPU, GPU, RAM, discos, red y ping; gráficos, información del sistema y control de procesos (incluido terminarlos) |
| **Música** | Reproducción actual con teclas multimedia, Spotify, letras, radio por internet y soundboard |
| **Programación con IA** | Cuotas de IA y tiempos de reinicio, sesiones y alertas de agentes de IA locales, revisiones de GitHub y estado CI |
| **Controles táctiles** | Panel de acciones rápidas: atajos de apps y URL, combinaciones de teclas y macros, mediante [Control Deck](CONTROL-DECK.md) |
| **Uso diario** | Relojes, calendario, clima, finanzas, temporizadores, agenda, menciones de Slack, notas y listas; trabajo profundo y foco; widgets de DevOps |

El volumen y el silencio por aplicación funcionan en macOS 14.2 y posteriores con los process taps de Core Audio, sin driver de audio virtual; el primer cambio pide el permiso de grabación de audio del sistema. Algunas funciones nunca han funcionado en macOS, tampoco en el proyecto original: el enrutado de salida por aplicación, el visualizador de espectro, "Escuchar el audio del PC" y el brillo del monitor.

Los pads MIDI, los pads OSC y los widgets de reuniones (y sus tipos de control) están ocultos en el catálogo de widgets y en los ajustes; su motor sigue en el código. La interfaz está disponible en inglés y español.

## Inicio rápido

Necesitas un **teléfono Android 5+** (se recomienda Android 6 o posterior) y un Mac. USB usa un cable de datos y la depuración USB; el emparejamiento por Wi-Fi no necesita ninguno de los dos.

### 1. Instalar el agente de escritorio

Ejecútalo en el Mac con tu propio usuario:

```sh
curl -fsSL https://raw.githubusercontent.com/ersinkoc/phonebox/main/setup.sh | bash
```

La configuración se abre en <http://127.0.0.1:8765>. Lee el script antes de ejecutarlo: [setup.sh](../setup.sh). Consulta la [guía de instalación](SETUP.md).

### 2. Conectar el teléfono

| USB | Solo Wi-Fi |
|---|---|
| Activa **Opciones de desarrollador → Depuración USB** y conecta el cable. | Instala el APK de la [última versión](https://github.com/juandf/PhoneDeck/releases/latest), activa **Wi-Fi & Tailscale** y escanea el código QR. |

Existe un compañero iOS experimental (SwiftUI, se compila desde el código con Xcode), documentado en [ios/PhoneBox](../ios/PhoneBox/README.md).

### 3. Personalizar

Abre <http://127.0.0.1:8765>, elige una plantilla en **Páginas**, organiza tus widgets en la cuadrícula 12×6 y pulsa **Guardar**.

## Plataformas

El agente de escritorio es solo para **macOS** (Apple silicon e Intel) y muestra un icono en la barra de menús (PhoneBox.app) más los ajustes en el navegador. La aplicación del teléfono funciona en Android 5 y posteriores.

## Documentación

Algunas guías se escribieron para el proyecto original y pueden mencionar plataformas o integraciones eliminadas.

| Guía | Contenido |
|---|---|
| [Instalación y conexiones](SETUP.md) | Opciones, USB, Wi-Fi, Tailscale, actualizaciones y solución de problemas |
| [Guía de usuario](GUIDE.md) | Plantillas, widgets, integraciones IA, editor, webhooks y reglas |
| [Apariencia](APPEARANCE.md) | Fuentes, superficies, preajustes y vista previa |
| [Control Deck](CONTROL-DECK.md) | Multimedia, atajos y tareas |
| [Slack](SLACK.md) | Conectar Slack y qué muestra el widget |
| [Desarrollo](DEVELOPMENT.md) | Arquitectura, demo local, compilación y pruebas |
| [Privacidad](../PRIVACY.md) | Conexiones salientes y seguridad |

## Licencia

[MIT](../LICENSE)
