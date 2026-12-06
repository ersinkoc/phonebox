// PhoneBox interface translations for Settings › Phone connection › Wi-Fi ADB (#1213). See docs/DEVELOPMENT.md for the locale checks.
// Loads after locale-zz-night.js and uses its deep merge (check-release.py parses the literal below).
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "en": {
    "strings": {
      "s.conn.wifiAdb": "Wi-Fi ADB",
      "s.conn.wifiAdbHint": "Android 11 or later, on the same network as this computer: open Developer options › Wireless debugging and tap “Pair device with pairing code”. Enter the IP address, port and code it shows, then connect with the IP address and port on the Wireless debugging screen itself (another port). A connected phone is an ADB device like one on USB: choose it under “Phone to use”, and Updates installs the app over Wi-Fi.",
      "s.conn.wifiPairAddress": "Pairing IP address and port",
      "s.conn.wifiPairCode": "Pairing code",
      "s.conn.wifiPair": "Pair",
      "s.conn.wifiAddress": "Connection IP address and port",
      "s.conn.wifiConnect": "Connect",
      "s.conn.wifiWorking": "Waiting for ADB…",
      "s.conn.wifiPaired": "Paired. If the phone does not appear under “Phone to use”, connect with the address on the main Wireless debugging screen.",
      "s.conn.wifiConnected": "Connected. Choose it under “Phone to use”: a phone on Wi-Fi is used only when it is chosen there by its exact name.",
      "s.conn.wifiErr.address": "Enter the IP address and port shown on the phone, such as 192.168.1.20:37000.",
      "s.conn.wifiErr.code": "Enter the six-digit pairing code shown on the phone.",
      "s.conn.wifiErr.adb": "ADB is unavailable. Check the path to adb above.",
      "s.conn.wifiErr.busy": "Another Wi-Fi ADB request is still running.",
      "s.conn.wifiErr.wrongCode": "Wrong code, or the pairing dialog was closed. Open a new code on the phone and try again.",
      "s.conn.wifiErr.unreachable": "The phone did not answer at that address. Check the IP address, the port and the network.",
      "s.conn.wifiErr.notPaired": "The phone refused the connection. Pair this computer first.",
      "s.conn.wifiErr.pairFailed": "Pairing failed. Open a new pairing code on the phone and check the pairing port.",
      "s.conn.wifiErr.connectFailed": "Connection failed. Check the address and port on the main Wireless debugging screen."
    }
  },
  "es": {
    "strings": {
      "s.conn.wifiAdb": "ADB por Wi-Fi",
      "s.conn.wifiAdbHint": "Android 11 o posterior, en la misma red que este ordenador: abre Opciones para desarrolladores › Depuración inalámbrica y toca «Emparejar dispositivo con código de sincronización». Introduce la dirección IP, el puerto y el código que muestra y, después, conéctate con la dirección IP y el puerto de la propia pantalla Depuración inalámbrica (otro puerto). Un teléfono conectado es un dispositivo ADB como uno por USB: elígelo en «Teléfono a usar» y Actualizaciones instalará la app por Wi-Fi.",
      "s.conn.wifiPairAddress": "Dirección IP y puerto de emparejamiento",
      "s.conn.wifiPairCode": "Código de emparejamiento",
      "s.conn.wifiPair": "Emparejar",
      "s.conn.wifiAddress": "Dirección IP y puerto de conexión",
      "s.conn.wifiConnect": "Conectar",
      "s.conn.wifiWorking": "Esperando a ADB…",
      "s.conn.wifiPaired": "Emparejado. Si el teléfono no aparece en «Teléfono a usar», conéctate con la dirección de la pantalla principal de Depuración inalámbrica.",
      "s.conn.wifiConnected": "Conectado. Elígelo en «Teléfono a usar»: un teléfono por Wi-Fi solo se usa si se elige ahí con su nombre exacto.",
      "s.conn.wifiErr.address": "Introduce la dirección IP y el puerto que muestra el teléfono, por ejemplo 192.168.1.20:37000.",
      "s.conn.wifiErr.code": "Introduce el código de emparejamiento de seis dígitos que muestra el teléfono.",
      "s.conn.wifiErr.adb": "ADB no está disponible. Revisa la ruta a adb más arriba.",
      "s.conn.wifiErr.busy": "Todavía hay otra solicitud de ADB por Wi-Fi en curso.",
      "s.conn.wifiErr.wrongCode": "Código incorrecto, o se cerró el diálogo de emparejamiento. Abre un código nuevo en el teléfono y vuelve a intentarlo.",
      "s.conn.wifiErr.unreachable": "El teléfono no respondió en esa dirección. Revisa la dirección IP, el puerto y la red.",
      "s.conn.wifiErr.notPaired": "El teléfono rechazó la conexión. Empareja primero este ordenador.",
      "s.conn.wifiErr.pairFailed": "El emparejamiento falló. Abre un código de emparejamiento nuevo en el teléfono y revisa el puerto de emparejamiento.",
      "s.conn.wifiErr.connectFailed": "La conexión falló. Revisa la dirección y el puerto en la pantalla principal de Depuración inalámbrica."
    }
  }
}));
