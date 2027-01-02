# Netto para Android

Versión de Netto para Android 8 y posteriores. Es una aplicación propia, no una copia de la de Windows: Android no tiene registro, drivers ni servicios que mantener, y no deja que una aplicación toque los datos de otra.

## Qué hace

| Paso | Sección | Función |
| --- | --- | --- |
| Inicio | Estado | Dice si todo está en orden o cuántas cosas conviene mirar, con los mismos criterios que Revisión |
| 1. Revisar | Revisión | Comprueba espacio, seguridad, batería, red y aplicaciones sin usar, y lleva a lo que necesita atención |
|  | Seguridad | Parche, bloqueo, cifrado, depuración USB, accesibilidad y administradores |
| 2. Actualizar | Actualizaciones | Lleva a la actualización de Android y a Google Play, y descarga e instala las versiones nuevas de Netto |
| 3. Limpiar | Limpieza | Temporales, miniaturas, instaladores APK, papelera de Android y el aviso de Android para vaciar la caché |
|  | Archivos grandes | Localiza archivos de más de 100 MB |
|  | Duplicados | Encuentra archivos con contenido idéntico y conserva siempre una copia |
|  | Almacenamiento | Reparto entre aplicaciones, fotos, vídeos, audio y lo demás, con sus archivos de mayor a menor, y las carpetas que más ocupan |
|  | Aplicaciones | Tamaño, caché y último uso, con acceso a desinstalar o a sus ajustes |
|  | Papelera | Recupera lo quitado desde Archivos grandes y Duplicados |
| 4. Optimizar | Qué lo frena | Busca lo que puede hacer que vaya lento: poco espacio, calor, ahorro de batería, demasiado tiempo sin reiniciar y aplicaciones en segundo plano |
|  | Segundo plano | Aplicaciones que trabajan sin estar abiertas, con acceso al ajuste que las limita |
|  | Batería, Equipo | Estado, temperatura, ciclos y componentes |
| Cuando lo necesites | Red | Averigua si falla el Wi-Fi, internet o el DNS, y mide la velocidad |
|  | Analizador wifi | Redes cercanas, ocupación de canales, canal recomendado, evolución de la señal y datos de tu conexión |
|  | Dispositivos conectados | Equipos de tu red con su nombre e IP, y aviso de los nuevos |
|  | Estabilidad de la conexión | Cortes, latencia y pérdidas del router y de internet, para saber cuál falla |
|  | Cobertura por habitaciones | La señal en cada sitio de la casa y dónde llega mal |
|  | Historial | Lo que Netto ha cambiado |

## Qué no hace

- **Acelerar el móvil, cerrar aplicaciones o liberar memoria.** Android ya la gestiona, y volver a abrir lo cerrado gasta más.
- **Vaciar la caché interna de otras aplicaciones.** Android no lo permite sin root. Netto abre el aviso de Android y los ajustes de cada aplicación.
- **Estimar la salud de la batería.** Android solo comunica un estado general y, desde Android 14, los ciclos.

## Analizador wifi

- Solo consulta: no cambia la conexión ni el router.
- Android deja buscar redes cuatro veces cada dos minutos. Netto busca cada medio minuto y dice siempre de cuándo son los datos.
- El canal recomendado es el que menos pisan las demás redes, contando más las que llegan con más fuerza. Solo aconseja cambiar si el tuyo está al menos un 30 % más cargado. No mide el tráfico de cada red, porque Android no lo comunica.
- En 5 GHz no recomienda los canales 52 a 144, que comparten uso con radares.

## Dispositivos conectados y estabilidad

- La búsqueda de equipos solo mira tu propia red, y solo cuando la pides. La lista se guarda en el móvil, separada por red.
- Android no deja ver la dirección física de los otros equipos. Netto los reconoce por el nombre o el identificador que anuncian; los que no anuncian nada salen como «Sin identificar» y nunca se dan por nuevos. Para ver la MAC hay una opción avanzada, explicada abajo.
- Sin el permiso de ubicación, Android no dice el nombre del wifi, y Netto distingue las redes por la dirección del router. Dos casas con la misma compartirían lista.
- La estabilidad se mide con un ping por segundo al router y a 1.1.1.1 y 9.9.9.9, durante 3 o 15 minutos.

## MAC de los dispositivos, con Shizuku

Opción avanzada y apagada de serie. En **Dispositivos conectados**, toca **Ver la MAC de los dispositivos**: Netto guía paso a paso y marca lo que ya está hecho.

- [Shizuku](https://shizuku.rikka.app/) es una aplicación gratuita y de código abierto, ajena a Netto. Da a las aplicaciones que autorices casi el mismo acceso que un ordenador conectado por USB, sin modificar el móvil.
- Netto lo usa solo para ejecutar `ip -4 neigh show`, que dice qué MAC tiene cada dirección de tu red, y solo al buscar dispositivos. El código está en [Mac.kt](app/src/main/java/io/github/oscaja/netto/Mac.kt).
- Con la MAC se ve el fabricante y se reconocen mejor los equipos nuevos. Muchos móviles usan una MAC inventada para cada wifi: salen como «Dirección privada».
- Desde Android 11 se activa sin ordenador. En versiones anteriores hace falta uno. Hay que iniciar Shizuku otra vez al reiniciar el móvil.
- Necesita las opciones de desarrollador, y algunas aplicaciones de bancos no funcionan con ellas.

## Instalar

1. Desde el móvil, descarga **Netto.apk**, de las [versiones publicadas](https://github.com/oscaja/netto/releases?q=android).
2. Abre el archivo descargado. Android dirá que el navegador no puede instalar aplicaciones: toca **Ajustes**, activa **Permitir de esta fuente** y vuelve atrás.
3. Toca **Instalar**. Si Google Play Protect avisa de que no conoce la aplicación, toca **Más detalles** y **Instalar de todas formas**. Avisa porque Netto no está en Google Play.
4. Al terminar puedes desactivar **Permitir de esta fuente**.

Si tenías una versión de prueba, desinstálala antes: llevaba otra firma.

## Permisos

Ninguno es obligatorio. Netto los pide al entrar en la sección que los necesita, y en el botón **Permisos** de la pantalla de inicio ves cómo están. Los nombres de los ajustes pueden cambiar un poco según el fabricante.

| Permiso | Para qué | Sin él no funciona |
| --- | --- | --- |
| Acceso a todos los archivos | Medir lo que ocupan y quitar los que elijas | Limpieza, Archivos grandes, Duplicados, Papelera y las carpetas de Almacenamiento |
| Acceso a datos de uso | Saber cuánto ocupa cada aplicación y cuándo la usaste | Aplicaciones, Segundo plano y el aviso de aplicaciones sin usar |
| Ubicación precisa | Android la exige para ver las redes wifi cercanas | Analizador wifi |
| Instalar aplicaciones de esta fuente | Instalar las versiones nuevas de Netto. Android pregunta siempre antes | El botón **Actualizar Netto**. Puedes seguir descargándolas de GitHub |

**Acceso a todos los archivos**

1. En Netto, entra en **3. Limpiar**, **Limpieza** y toca **Dar permiso**.
2. Activa **Permitir acceso para gestionar todos los archivos** y vuelve atrás. En Android 10 y anteriores basta con tocar **Permitir**.

**Acceso a datos de uso**

1. En Netto, entra en **3. Limpiar**, **Aplicaciones** y toca **Dar permiso**.
2. Busca **Netto** en la lista, tócalo, activa **Permitir acceso a datos de uso** y vuelve atrás.
3. Si Android dice que es un **ajuste restringido**, abre Ajustes, Aplicaciones, Netto, toca el menú de tres puntos, elige **Permitir ajustes restringidos** y repite el paso 2.

**Ubicación precisa**

1. En Netto, toca **Analizador wifi** y **Dar permiso**.
2. Elige **Precisa** y **Mientras se usa la aplicación**.
3. Enciende la ubicación del móvil. Puedes apagarla al terminar.

Netto no lee tu posición ni envía tus archivos, tus aplicaciones o las redes que ve. Para quitar un permiso, abre Ajustes, Aplicaciones, Netto, Permisos. El de datos de uso se quita en la misma lista donde se dio.

Netto también usa dos permisos que Android concede solo: ver las aplicaciones instaladas y pedir su desinstalación. Android siempre pregunta antes de quitar una.

Al abrirse, Netto consulta en GitHub si hay una versión nueva y comprueba la red con 1.1.1.1, 8.8.8.8 y una página de prueba de Google. El test de velocidad usa los servidores de [LibreSpeed](https://librespeed.org) solo al pulsar el botón. No envía datos tuyos.

Al actualizarse, Netto descarga el APK de este repositorio, comprueba su suma SHA-256 y se lo entrega a Android, que pregunta antes de instalar y rechaza cualquier archivo con otra firma.

## Componentes de otros autores

[Shizuku API](https://github.com/RikkaApps/Shizuku-API) (MIT) y la lista de fabricantes de [oui-data](https://github.com/silverwind/oui-data) (BSD-2), que sale del registro público del IEEE. Sus licencias van dentro de la aplicación, en [licencias.txt](app/src/main/assets/licencias.txt).

## Compilar

Hacen falta JDK 17 o posterior y el SDK de Android 36.

```
./gradlew testDebugUnitTest lintDebug assembleDebug
```

Sin más, `assembleRelease` firma con una clave provisional. Para usar otra se indican `NETTO_KEYSTORE` (ruta) y `NETTO_KEYSTORE_PASSWORD` como variables de entorno. La clave no debe subirse al repositorio.

## Publicar una versión

1. Cambia `versionCode` y `versionName` en `app/build.gradle.kts` y escribe las novedades al principio de `NOVEDADES.md`.
2. Pasa los cambios a `main`. GitHub compila, prueba en un Android virtual, firma con el secreto `NETTO_FIRMA` y, si ese número no está publicado, publica el APK. Si falta el secreto o la firma no es la de siempre, no publica nada.

La aplicación de Windows busca sus actualizaciones en la última versión publicada de este mismo repositorio. Por eso las de Android llevan la etiqueta `android-vX.Y.Z` y **nunca** se marcan como la última.
