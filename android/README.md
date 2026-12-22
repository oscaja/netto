# Netto para Android

Versión de Netto para Android 8 y posteriores. Es una aplicación propia, no una copia de la de Windows: Android no tiene registro, drivers ni servicios que mantener, y no deja que una aplicación toque los datos de otra.

## Qué hace

| Paso | Sección | Función |
| --- | --- | --- |
| 1. Revisar | Revisión | Comprueba espacio, seguridad, batería, red y aplicaciones sin usar, y lleva a lo que necesita atención |
|  | Seguridad | Parche, bloqueo, cifrado, depuración USB, accesibilidad y administradores |
| 2. Actualizar | Actualizaciones | Lleva a la actualización de Android y a Google Play, y avisa de versiones nuevas de Netto |
| 3. Limpiar | Limpieza | Temporales, miniaturas, instaladores APK, papelera de Android y el aviso de Android para vaciar la caché |
|  | Archivos grandes | Localiza archivos de más de 100 MB |
|  | Duplicados | Encuentra archivos con contenido idéntico y conserva siempre una copia |
|  | Almacenamiento | Muestra qué carpetas ocupan más y permite recorrerlas |
|  | Aplicaciones | Tamaño, caché y último uso, con acceso a desinstalar o a sus ajustes |
|  | Papelera | Recupera lo quitado desde Archivos grandes y Duplicados |
| 4. Batería y equipo | Batería, Equipo | Estado, temperatura, ciclos y componentes |
| Cuando lo necesites | Red | Averigua si falla el Wi-Fi, internet o el DNS, y mide la velocidad |
|  | Historial | Lo que Netto ha cambiado |

## Qué no hace

- **Acelerar el móvil, cerrar aplicaciones o liberar memoria.** Android ya la gestiona, y volver a abrir lo cerrado gasta más.
- **Vaciar la caché interna de otras aplicaciones.** Android no lo permite sin root. Netto abre el aviso de Android y los ajustes de cada aplicación.
- **Estimar la salud de la batería.** Android solo comunica un estado general y, desde Android 14, los ciclos.

## Permisos

- **Acceso a todos los archivos**, para las secciones de archivos. Aun así, Android no deja ver `Android/data` ni `Android/obb`.
- **Acceso a datos de uso**, para el tamaño y el último uso de las aplicaciones.
- **Ver las aplicaciones instaladas** y **pedir su desinstalación**. Android siempre pregunta antes de quitar una.

Los dos primeros se piden al entrar en la sección que los necesita; el resto de Netto funciona sin ellos.

Al abrirse, Netto consulta en GitHub si hay una versión nueva y comprueba la red con 1.1.1.1, 8.8.8.8 y una página de prueba de Google. El test de velocidad usa los servidores de [LibreSpeed](https://librespeed.org) solo al pulsar el botón. No envía datos tuyos.

## Compilar

Hacen falta JDK 17 o posterior y el SDK de Android 36.

```
./gradlew testDebugUnitTest lintDebug assembleDebug
```

Para firmar la versión definitiva se indican `NETTO_KEYSTORE` (ruta) y `NETTO_KEYSTORE_PASSWORD` como variables de entorno, y se compila con `assembleRelease`. La clave no debe subirse al repositorio.

## Publicar una versión

La aplicación de Windows busca sus actualizaciones en la última versión publicada de este mismo repositorio. Por eso las de Android llevan la etiqueta `android-vX.Y.Z` y **nunca** se marcan como la última:

```
gh release create android-v0.1.0 Netto.apk --latest=false --title "Netto para Android 0.1.0"
```
