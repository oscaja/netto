#!/bin/bash
# Uso: prueba-emulador.sh Netto.apk Shizuku.apk Netto-antigua.apk
# Abre Netto en un Android virtual y recorre sus secciones. Recibe el APK de Netto y el de Shizuku. Falla si se cierra o si falta algo esencial.
set -u
P=io.github.oscaja.netto
S=moe.shizuku.privileged.api # para leer las MAC
mkdir -p capturas
seen() { dump | grep -oP '(?:text|content-desc)="\K[^"]+' | head -25 | tr '\n' '|'; }
fail() { echo "::error::$1 Se ve: $(seen)"; shot fallo; adb shell dumpsys window | grep mCurrentFocus | sed 's/^/::error::/'; adb logcat -d -b crash | head -12 | sed 's/^/::error::/'; exit 1; }
# Si la pantalla cambia cada segundo, uiautomator no la puede leer: se borra la lectura anterior para no darla por buena.
dump() { adb shell 'rm -f /sdcard/v.xml; uiautomator dump /sdcard/v.xml > /dev/null 2>&1; cat /sdcard/v.xml 2> /dev/null'; }
sees() { for _ in $(seq 20); do dump | grep -qF "$1" && return 0; sleep 1; done; fail "No aparece «$1»."; }
tap() { # toca el primer elemento con ese texto exacto, bajando si hace falta
  for n in $(seq 14); do
    local b; b=$(dump | grep -oP "text=\"\Q$1\E\"[^>]*bounds=\"\K[^\"]+" | head -1)
    if [ -n "$b" ]; then IFS='[],' read -r _ x1 y1 _ x2 y2 _ <<< "$b"; at="$(((x1+x2)/2)) $(((y1+y2)/2))"; adb shell input tap $at; sleep 2; return 0; fi
    if [ "$n" -lt 8 ]; then adb shell input swipe 500 1500 500 700 300; else adb shell input swipe 500 700 500 1700 200; fi; sleep 1 # baja y, si no está, sube
  done
  fail "No se puede tocar «$1» (línea ${BASH_LINENO[0]})."
}
shot() { adb exec-out screencap -p > "capturas/$1.png"; }
wifi() { # el wifi del emulador a veces se cae: lo anota y lo recupera, porque sin wifi no hay nada que probar
  on() { adb shell cmd wifi status | grep -q 'Wifi is connected to' && adb shell ip -4 addr show wlan0 | grep -q inet; }
  on && return 0
  echo "::warning::El emulador se ha quedado sin wifi $1. $(adb shell cmd wifi status | head -4 | tr '\n' '|')"
  adb shell svc wifi disable; sleep 3; adb shell svc wifi enable
  for _ in $(seq 45); do on && { sleep 5; return 0; }; sleep 2; done
  fail "El emulador no recupera el wifi. $(adb shell cmd wifi status | tr '\n' '|')"
}
back() { adb shell input keyevent BACK; sleep 1; }

# Actualización desde la propia Netto: descarga de verdad la última publicada. La firma de esta prueba es otra, así que Android debe rechazarla.
adb install "$3" || fail "No se instala la antigua."
wifi "al empezar"
echo "::notice::Consultas a GitHub que quedan desde esta dirección: $(curl -s https://api.github.com/rate_limit | tr -d ' \n' | grep -oP '"core":\{[^}]*\}'). La lista de la web trae: $(curl -sL https://github.com/oscaja/netto/releases.atom | grep -oP 'href="[^"]*/releases/tag/[^"]*"' | tr '\n' ' ')"
adb shell am start -W -n $P/.MainActivity; sees "Hay una versión nueva de Netto"; shot aviso
tap "Toca para actualizar"; sees "Actualizar Netto"; tap "Actualizar Netto"; sees "Permite que Netto se actualice"; shot actualizar-permiso; tap "Cancelar"
adb shell appops set --uid $P REQUEST_INSTALL_PACKAGES allow; adb shell appops set $P REQUEST_INSTALL_PACKAGES allow
tap "Actualizar Netto"; for _ in $(seq 40); do dump | grep -qE 'otra firma|text="Update"|No se ha' && break; sleep 1; done; shot actualizar
echo "::notice::Actualizar: $(seen)"
if dump | grep -q 'text="Update"'; then tap "Update"; fi
sees "lleva otra firma"; shot actualizar-firma
adb shell am force-stop $P
adb install -r "$1" || fail "No se instala."
adb shell mkdir -p /sdcard/Download /sdcard/Documents
adb shell 'head -c 120000000 /dev/zero > /sdcard/Download/grande.bin; head -c 300000 /dev/urandom > /sdcard/Download/a.bin; cp /sdcard/Download/a.bin /sdcard/Documents/b.bin; echo x > /sdcard/Download/viejo.tmp; touch -d "2020-01-01 00:00:00" /sdcard/Download/viejo.tmp; mkdir -p /sdcard/Pictures /sdcard/Movies; screencap -p /sdcard/Pictures/captura.png; screenrecord --time-limit 3 /sdcard/Movies/pantalla.mp4; for f in Pictures/captura.png Movies/pantalla.mp4; do am broadcast -a android.intent.action.MEDIA_SCANNER_SCAN_FILE -d file:///sdcard/$f > /dev/null; done'
adb shell am start -W -n $P/.MainActivity
sees "¿Qué quieres hacer?"; sees "cosas que mirar"; sees "libres de"; sees "Bloqueo de pantalla"; shot inicio
tap "3. Limpiar"; tap "Limpieza"; sees "Netto necesita acceso a tus archivos"; shot permiso
adb shell appops set --uid $P MANAGE_EXTERNAL_STORAGE allow
adb shell appops set $P GET_USAGE_STATS allow
adb shell am force-stop $P; adb shell am start -W -n $P/.MainActivity; sees "¿Qué quieres hacer?"
tap "1. Revisar"; tap "Revisión"; sees "Espacio libre"; shot revision; back
tap "Seguridad"; sees "Parche de seguridad"; shot seguridad; back; back
tap "3. Limpiar"; tap "Limpieza"; sees "Seleccionado:"; shot limpieza
tap "Limpiar"; sees "¿Borrar 1 archivo?"; tap "Cancelar"
adb shell ls /sdcard/Download/viejo.tmp > /dev/null || fail "Cancelar ha borrado."
tap "Limpiar"; tap "Borrar"; sees "1 archivo borrado"
adb shell ls /sdcard/Download/viejo.tmp > /dev/null 2>&1 && fail "No se ha borrado el temporal."
back
tap "Archivos grandes"; sees "grande.bin"; shot grandes; back
tap "Duplicados"; sees "Grupo 1: 2 copias"; tap "Elegir las copias más nuevas"; tap "Mover a la papelera"; tap "Mover"; sees "en la papelera de Netto"; shot duplicados
[ "$(adb shell 'ls /sdcard/Download/a.bin /sdcard/Documents/b.bin 2>/dev/null' | wc -l)" = 1 ] || fail "No queda exactamente una copia."
back
tap "Almacenamiento"; sees "Android y lo que no detalla"; sleep 2; shot almacenamiento
echo "::notice::Reparto: $(seen)"
tap "Fotos"; sees "captura.png"; sleep 2; shot fotos; back
tap "Vídeos"; sees "pantalla.mp4"; sleep 2; shot videos; back
tap "Download"; sees "grande.bin"; back; back
tap "Aplicaciones"; sees "Toca una aplicación"; sleep 3; shot aplicaciones; back
tap "Papelera"; tap "Marcar todo"; tap "Recuperar"; sees "1 archivo recuperado."; shot papelera
[ "$(adb shell 'ls /sdcard/Download/a.bin /sdcard/Documents/b.bin 2>/dev/null' | wc -l)" = 2 ] || fail "La papelera no ha devuelto el archivo."
back; back
tap "4. Optimizar"; tap "Qué lo frena"; sees "Ahorro de batería"; sees "Apagado"; shot optimizar; back; tap "Batería"; sees "Temperatura"; shot bateria; back; tap "Equipo"; sees "Procesador"; back; back
tap "Permisos"; sees "Ubicación precisa"; sees "Sin conceder"; shot permisos; back; adb shell input swipe 500 700 500 1500 300
tap "Red y herramientas"; sees "Test de velocidad"; sleep 6; shot red
echo "::notice::Red: $(dump | grep -oP '(?<= text=")[^"]+' | tr '\n' '|')"
tap "Medir velocidad"; sleep 2
if dump | grep -qF "¿Medir con datos limitados?"; then tap "Medir"; fi
sleep 35; shot velocidad
echo "::notice::Velocidad: $(dump | grep -oP '(?<= text=")[^"]+' | head -12 | tr '\n' '|')"
wifi "antes de buscar dispositivos"; tap "Dispositivos conectados"; tap "Buscar dispositivos"; for _ in $(seq 60); do dump | grep -q "primera búsqueda" && break; sleep 1; done; sees "Este móvil"; sees "Router"; shot dispositivos
echo "::notice::Dispositivos: $(seen)"
tap "Buscar dispositivos"; sleep 3; for _ in $(seq 60); do dump | grep -q "conectados\." && break; sleep 1; done; sees "conectados."
dump | grep -q 'text="Nuevo"' && fail "Da por nuevo algo que ya estaba."
tap "Ver la MAC de los dispositivos"; sees "Falta instalar Shizuku"; shot mac-guia
adb install "$2" || fail "No se instala Shizuku."
adb shell monkey -p $S -c android.intent.category.LAUNCHER 1 > /dev/null; sleep 5; shot shizuku
adb shell am start -W -n $P/.MainActivity > /dev/null; sees "Shizuku está parado"
adb shell "$(adb shell pm path $S | sed 's/^package://; s/base.apk$//' | tr -d '\r')lib/x86_64/libshizuku.so"
sees "Falta autorizar a Netto"; shot mac-autorizar; tap "Autorizar a Netto"; shot mac-permiso
echo "::notice::Permiso de Shizuku: $(seen)"
tap "Allow all the time"; sees "La próxima búsqueda de dispositivos mostrará su MAC."; shot mac-activado; back
tap "Buscar dispositivos"; sleep 3; for _ in $(seq 60); do dump | grep -q "conectados\." && break; sleep 1; done; sees "conectados."; shot mac-dispositivos
echo "::notice::MAC: $(seen)"
dump | grep -qE 'MAC ([0-9A-F]{2}:){5}[0-9A-F]{2}' || fail "No aparece ninguna MAC. $(adb shell ip -4 neigh show | tr '\n' '|')"
dump | grep -q 'text="Nuevo"' && fail "Da por nuevo algo que ya estaba al leer las MAC."
adb shell ps -A | grep -q "$P:mac" && fail "El proceso que lee las MAC sigue abierto."
adb shell pkill -f shizuku_server; sleep 2
tap "Buscar dispositivos"; sleep 3; sees "No se han podido leer las MAC"; sees "Este móvil"
back
wifi "antes de medir la estabilidad"; tap "Estabilidad de la conexión"; tap "Medir estabilidad (3 minutos)"; sleep 40; shot estabilidad-midiendo
adb shell input tap $at # el mismo botón, que ahora dice «Detener»
sees "Medición detenida."; sees "Pérdida"; shot estabilidad
echo "::notice::Estabilidad: $(seen)"
back
wifi "antes de medir la cobertura"; tap "Cobertura por habitaciones"; tap "Sitio, por ejemplo Salón"; adb shell input text Cocina; sleep 1; tap "Medir aquí"; sleep 10; sees "Cocina"; sees "De momento, la señal llega bien."; shot cobertura
back; back
# Shizuku, ya instalada, hace de aplicación que trabaja sin límite. El ahorro de batería debe salir como aviso.
adb shell dumpsys deviceidle whitelist +$S > /dev/null; adb shell dumpsys battery unplug; adb shell settings put global low_power 1; sleep 2
tap "4. Optimizar"; tap "Qué lo frena"; sees "Alarga la batería a cambio de velocidad"; sees "1 aplicación"; shot optimizar-avisos
echo "::notice::Optimizar: $(seen)"
back; tap "Segundo plano"; sees "Batería sin límite"; shot segundo-plano; tap "Shizuku"; sees "Abrir sus ajustes"; shot segundo-plano-ajustes; tap "Cerrar"; back; back
adb shell settings put global low_power 0; adb shell dumpsys battery reset
tap "Analizador wifi"; sees "Netto necesita el permiso de ubicación"; shot wifi-permiso; back
adb shell pm grant $P android.permission.ACCESS_COARSE_LOCATION; adb shell pm grant $P android.permission.ACCESS_FINE_LOCATION
adb shell cmd location set-location-enabled false; sleep 4
if dump | grep -qF 'text="Close"'; then tap "Close"; fi # aviso de Google al apagar la ubicación
tap "Analizador wifi"; sees "Enciende la ubicación"; back
adb shell cmd location set-location-enabled true; sleep 1
wifi "antes del analizador"; tap "Analizador wifi"; sees "Tu conexión"; sees "dBm"; sleep 5; shot wifi
echo "::notice::Wifi: $(dump | grep -oP '(?:text|content-desc)="\K[^"]+' | tr '\n' '|')"
for _ in 1 2 3 4; do adb shell input swipe 500 1800 500 500 300; done; sleep 1; shot wifi-redes
echo "::notice::Redes: $(dump | grep -oP '(?<= text=")[^"]+' | tr '\n' '|')"
sleep 40; sees "dBm"; back
adb shell cmd uimode night yes; sleep 3; sees "¿Qué quieres hacer?"; shot oscuro
adb shell cmd uimode night no; adb shell am start -a android.settings.APPLICATION_DETAILS_SETTINGS -d package:$P > /dev/null; sleep 3; shot icono
[ -z "$(adb logcat -d -b crash | grep $P)" ] || fail "Netto se ha cerrado."
echo "::notice::Netto ha recorrido todas las secciones en Android $(adb shell getprop ro.build.version.release)."
