<img src="assets/logo.svg" width="96" alt="Logo de Netto">

# Netto

Navaja suiza para mantener Windows 10 y 11, de código abierto y portable: un solo `.exe`, sin instalador ni configuración.

**[Descargar la última versión](https://github.com/oscaja/netto/releases/latest)** · [Cómo abrirlo y dar permisos](#descargar-abrir-y-dar-permisos)

## Descargar, abrir y dar permisos

Netto es gratis y su código es público, pero no lleva firma digital de pago. Por eso Windows avisa la primera vez.

### 1. Descargar `Netto.exe`

1. Descárgalo solo desde la [página oficial](https://github.com/oscaja/netto/releases/latest). Está en **Assets**.
2. Si Edge dice que no se descarga habitualmente, pasa el ratón por el archivo, pulsa **⋯** y elige **Conservar**. Si vuelve a preguntar, abre **Mostrar más** y elige **Conservar de todas formas**.
3. Guárdalo donde quieras, por ejemplo en el Escritorio. No se instala.

### 2. Abrirlo por primera vez

1. Haz doble clic. Si sale **Windows protegió su PC**, pulsa **Más información**.
2. Pulsa **Ejecutar de todas formas**.

Si no aparece ese botón, puede que lo bloquee tu empresa o el [Control inteligente de aplicaciones](https://support.microsoft.com/es-ES/Windows/Security/Threat-Malware-Protection/smart-app-control-frequently-asked-questions) de Windows 11, que no admite excepciones para un solo programa. No te recomendamos apagar esa protección solo por Netto.

### 3. Permiso de administrador, solo cuando haga falta

Netto se abre sin permisos especiales. Windows preguntará si quieres permitir que haga cambios, y dirá **Editor desconocido** si quien lo pide es Netto. Pulsa **Sí** solo si acabas de pedir una de estas cosas:

| Para qué | Dónde |
| --- | --- |
| Limpiar los temporales y errores de Windows | Limpieza > **Reiniciar como administrador** |
| Borrar o restaurar entradas del sistema en el registro | Limpieza > **Reiniciar como administrador**, y luego Registro |
| Apagar funciones de todo el equipo, como los widgets | Publicidad y extras. Pregunta una vez por cada cambio |
| Cambiar servicios y programas de inicio de todos los usuarios | Limpieza > **Reiniciar como administrador**, y luego Inicio |
| Instalar actualizaciones y controladores | Windows y drivers > **Reiniciar como administrador** |
| Reparar Windows, comprobar discos o crear un punto de restauración | Herramientas. Pregunta al pulsar cada una |
| Instalar o actualizar programas | Pregunta el instalador de cada programa que lo necesita |

Sin este permiso, todo lo demás funciona igual.

### 4. Ubicación, solo para el analizador wifi

Windows 11 protege la lista de redes cercanas con el permiso de ubicación, porque con ella se puede saber dónde estás. Netto no guarda ni envía tu ubicación.

1. Abre **Analizador wifi**. Si falta el permiso, pulsa **Abrir ajustes de ubicación**. También puedes ir a **Configuración > Privacidad y seguridad > Ubicación**.
2. Activa **Servicios de ubicación**.
3. Activa el acceso de las aplicaciones a la ubicación.
4. Más abajo, activa el acceso de las **aplicaciones de escritorio**. Netto es una de ellas.
5. Vuelve a Netto. Las redes aparecen solas en unos segundos.

El wifi tiene que estar encendido, aunque uses el cable. Sin este permiso solo deja de funcionar el analizador, y puedes quitarlo cuando termines.

¿Buscas la de móvil? **[Netto para Android](android/README.md)**

## Qué hace

Al abrirse, Netto revisa el equipo sin cambiar nada y te dice qué hay que mirar. También puedes elegir tú qué hacer, y dentro de cada sección tienes el menú completo. Sigue el orden recomendado para un mantenimiento completo:

| Paso | Sección | Función |
| --- | --- | --- |
| 1. Revisar | Revisión | El detalle de esa revisión, apartado a apartado, y el acceso a lo que necesita atención |
|  | Seguridad | Antivirus, cortafuegos, cifrado, arranque seguro, TPM y fin de soporte de Windows |
|  | Fallos | Explica pantallazos, apagados inesperados y programas o discos con errores |
| 2. Actualizar | Windows y drivers | Instala actualizaciones y controladores desde Windows Update |
|  | Aplicaciones | Busca e instala versiones nuevas con winget |
| 3. Limpiar | Programas | Abre el desinstalador de cada programa y quita aplicaciones preinstaladas |
|  | Publicidad y extras | Apaga anuncios, sugerencias, widgets y otras funciones de Windows, y quita varias aplicaciones preinstaladas a la vez |
|  | Limpieza | Temporales, informes de errores, caché, historial y cookies de navegadores, papelera, descargas de Windows Update |
|  | Mapa del disco | Muestra qué carpetas ocupan más y permite recorrerlas |
|  | Archivos grandes | Localiza archivos de más de 100 MB |
|  | Duplicados | Encuentra archivos con contenido idéntico |
|  | Registro | Borra entradas que apuntan a archivos que ya no existen, con copia previa y restauración |
| 4. Optimizar y reparar | Inicio | Activa o desactiva programas, tareas y servicios de otros fabricantes que arrancan con Windows |
|  | Acelerar | Diagnostica qué frena el equipo y permite apagar animaciones, transparencias y otras funciones |
|  | Herramientas | Repara Windows, comprueba discos, restablece la red, crea puntos de restauración y más |
| Cuando lo necesites | Red | Averigua si falla el equipo, el router, internet o el DNS, y mide la velocidad. También en la pantalla principal. Mide la estabilidad durante 3 o 15 minutos y dice si falla tu red o tu operador |
|  | Dispositivos | Equipos conectados a tu red, con nombre, IP y fabricante, y aviso si aparece uno nuevo |
|  | Analizador wifi | Redes cercanas, canales ocupados, canal recomendado y evolución de la señal |
|  | Instalar | Instala aplicaciones con winget, desde una lista de más de 480 o buscando |
|  | Cambio de PC | Guarda la lista de aplicaciones y los controladores antes de formatear, y los recupera después |
|  | Equipo | Componentes, salud de los discos y batería |
|  | Historial | Lo que Netto ha cambiado, en `Documentos\Netto\historial.txt` |
|  | Actualizar Netto | Avisa de versiones nuevas y las instala si lo aceptas |

Al abrirse, Netto consulta en GitHub si hay una versión nueva, comprueba la red con 1.1.1.1 y la página de prueba de Microsoft, y pregunta a Windows Update y a winget si falta algo por actualizar. No instala nada. Por lo demás, solo usan Internet Revisión, Windows y drivers (Windows Update), Aplicaciones, Instalar y Cambio de PC (winget), y Red (1.1.1.1 y la página de prueba de Microsoft). La medida de estabilidad contacta cada segundo con 1.1.1.1 y 9.9.9.9 mientras está en marcha. El test de velocidad usa los servidores públicos de [LibreSpeed](https://librespeed.org), solo al pulsar el botón, y gasta hasta unos 600 MB. Reparar Windows, en Herramientas, también puede descargar archivos.

## Cómo evita borrar de más

- Analizar no modifica nada, y puedes ver la lista de archivos antes de limpiar.
- Solo se borra lo que salió en el análisis. Cada archivo se vuelve a comprobar justo antes.
- No sigue enlaces ni uniones NTFS, y omite lo que está en uso.
- Los temporales deben tener más de 7 días.
- La sección Limpieza borra **definitivamente**. Archivos grandes y Duplicados envían a la papelera.
- Duplicados conserva siempre una copia, no busca en `AppData`, Windows ni Archivos de programa, y omite bibliotecas como las `.dll`.

## Registro

Limpiar el registro libera muy poco espacio y no acelera el equipo, y Microsoft no da soporte a estas utilidades. Por eso Netto es conservador:

- Solo mira programas de inicio, desinstaladores, accesos a programas, archivos compartidos y nombres guardados.
- Una entrada sobra solo si Windows confirma que el archivo no existe en un disco fijo. Ante la duda, no la toca, y nunca propone rutas dentro de `C:\Windows`.
- Antes de borrar guarda un `.reg` en `Documentos\Netto\Copias del registro`. Si la copia falla, no borra nada.
- **Restaurar copia** devuelve las entradas borradas.

## Qué no hace

- **Limpiar la memoria RAM o desactivar servicios de Windows.** Windows ya gestiona la memoria, y vaciarla obliga a volver a leer del disco. Inicio solo muestra servicios de otros fabricantes, y los pasa a manual uno a uno.
- **Borrado seguro de discos y extensiones del navegador.** Sin implementar.
- El historial de Firefox no se ofrece porque comparte archivo con los marcadores.
- Inicio no muestra las tareas de Windows ni las aplicaciones de Microsoft Store.

## Cómo se actualiza Netto

- Consulta las [versiones publicadas](https://github.com/oscaja/netto/releases) en este repositorio y no envía datos tuyos. GitHub ve tu dirección IP, como en cualquier visita.
- Nunca instala nada sin preguntar. Antes de sustituir el `.exe` comprueba que coincide con el `SHA256SUMS.txt` publicado. Eso detecta descargas dañadas, pero no sustituye a una firma digital.
- Si algo falla, sigues con la versión que tenías.

## Publicidad y extras

- No se toca Defender, Windows Update, Microsoft Store ni ninguna pieza de la que dependan otras aplicaciones.
- Todo se puede volver a activar. Al hacerlo, Netto deja el valor que trae Windows.
- Usa ajustes del usuario y directivas de Microsoft. Con las directivas, Configuración o Edge dicen que las administra tu organización.
- Netto no ofrece lo que tu versión no admite. Recuerdos (Recall) y Noticias e intereses no salen en Windows Home, porque Microsoft no documenta ahí esas directivas.
- Una actualización grande de Windows puede volver a activar algo. Al abrir la sección se ve el estado real.
- Quitar una aplicación solo afecta a tu usuario y borra sus datos. Las que Microsoft ha retirado no se pueden volver a instalar.
- Las quitadas se anotan solo en este PC, en `%LOCALAPPDATA%\Netto\quitadas.txt`.

## Analizador wifi

- Solo consulta a Windows y no envía nada. Busca redes cada 10 segundos mientras la sección está abierta.
- Windows 11 pide el permiso de ubicación para ver las redes. Si falta, Netto lo explica y abre los ajustes.
- El canal recomendado es el que menos pisan las demás redes, contando su señal y su ancho. Tu red no se cuenta. Solo propone cambiar si el tuyo está al menos un 30 % más ocupado que el mejor.
- En 5 GHz no recomienda los canales del 52 al 144, porque comparten uso con radares.

## Dispositivos

- Solo busca cuando lo pides, y solo en la red local a la que está conectado el PC. No contacta con internet.
- Pregunta la dirección física de cada equipo (ARP) y su nombre (mDNS, SSDP y DNS). No prueba puertos ni contraseñas.
- La lista de equipos conocidos se guarda solo en este PC, en `%LOCALAPPDATA%\Netto\dispositivos.json`, y **Olvidar la lista** la borra.
- Un equipo en reposo puede no salir. Un móvil que cambia su dirección privada sale como nuevo.
- Los fabricantes salen del registro público del IEEE, a través de [oui-data](https://github.com/silverwind/oui-data) (BSD-2).

## Estabilidad de la conexión

Cada segundo mide el router e internet a la vez. Si internet falla mientras el router responde bien, el problema está en el operador. Si falla el router, está en casa.

| | Buena | Regular |
| --- | --- | --- |
| Sin respuesta | hasta 1 % | hasta 3 % |
| Latencia al router / a internet | hasta 20 / 60 ms | hasta 50 / 150 ms |
| Variación al router / a internet | hasta 15 / 20 ms | hasta 30 / 50 ms |

Tres segundos seguidos sin respuesta cuentan como un corte, y con uno basta para que sea mala.

## Compilar

No hay que instalar nada: usa el compilador de C# incluido en Windows.

```
.\build.cmd
.\build.cmd test
```

El programa queda en `dist\Netto.exe`. El código usa C# 5, la versión que admite ese compilador.

## Estructura

- `src/Catalog.cs`: qué se limpia. Aquí se añaden categorías.
- `src/Core.cs`: análisis, borrado y comprobaciones de seguridad.
- `src/Tools.cs`: archivos grandes, duplicados, inicio y programas.
- `src/Apps.cs`: aplicaciones propuestas en Instalar. Aquí se añaden más.
- `src/Updates.cs`: consulta, instalación y actualización con winget.
- `src/RegistryCleaner.cs`: limpieza del registro, copia y restauración.
- `src/WindowsUpdates.cs`: Windows Update y controladores.
- `src/SystemTools.cs`: diagnóstico, ajustes, herramientas y datos del equipo.
- `src/Health.cs`: revisión, seguridad y fallos.
- `src/Transfer.cs`: copia para cambiar de PC y mapa del disco.
- `src/Extras.cs`: historial, aplicaciones preinstaladas, tareas y servicios, y red.
- `src/NetworkSpeed.cs`: test de velocidad.
- `src/SelfUpdate.cs`: actualización del propio Netto.
- `src/Wifi.cs`: lectura de redes wifi y canal recomendado.
- `src/WindowsExtras.cs`: funciones de Windows que se pueden apagar. Aquí se añaden más.
- `src/Devices.cs`: equipos conectados a la red.
- `src/Stability.cs`: medida de estabilidad.
- `src/Theme.cs`: colores en claro y en oscuro. Con la variable `NETTO_TEMA=oscuro` o `claro` se prueba sin cambiar Windows.
- `assets/fabricantes.gz`: fabricantes por dirección física. Se genera con `assets/fabricantes.py`.
- `src/App.cs`, `src/HomePages.cs`, `src/HealthPages.cs`, `src/TransferPages.cs`, `src/HistoryPage.cs`, `src/SelfUpdatePage.cs`, `src/WifiPage.cs`, `src/ExtrasPage.cs`, `src/NetworkPages.cs`, `src/Pages.cs`, `src/InstallPage.cs`, `src/SystemPages.cs`, `src/ToolPages.cs`, `src/MainWindow.xaml`: interfaz.
- `tests/Tests.cs`: pruebas, dentro de una carpeta temporal y una clave de registro propias.

## Publicar una versión

1. Cambia el número en `src/AssemblyInfo.cs` y escribe las novedades en `NOVEDADES.md`: es lo que verá quien actualice. La página de descarga añade el apartado de permisos de este archivo.
2. Pasa los cambios a `main`. GitHub compila, prueba y, si ese número no está publicado, crea la etiqueta y publica el `.exe`.

## Notas

- Instalar y Actualizar necesitan winget, incluido en Windows 11 y en las versiones recientes de Windows 10. Al confirmar se aceptan las licencias de los programas elegidos.
- Las categorías de Sistema requieren reiniciar como administrador. Si usas otra cuenta para ello, la parte de "Tu usuario" será la de esa cuenta.

## Licencia

[MIT](LICENSE)
