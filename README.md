# Netto

Limpiador para Windows 10 y 11, de código abierto y portable: un solo `.exe`, sin instalador y sin archivos de configuración.

## Qué hace

| Sección | Función |
| --- | --- |
| Limpieza | Temporales, informes de errores, caché, historial y cookies de navegadores, papelera, descargas de Windows Update |
| Archivos grandes | Localiza archivos de más de 100 MB |
| Duplicados | Encuentra archivos con contenido idéntico |
| Inicio | Activa o desactiva programas que arrancan con Windows |
| Programas | Abre el desinstalador de cada programa |
| Actualizar | Busca e instala versiones nuevas con winget. Es la única sección que usa Internet |

## Cómo evita borrar de más

- Analizar no modifica nada, y puedes ver la lista de archivos antes de limpiar.
- Solo se borra lo que salió en el análisis. Cada archivo se vuelve a comprobar justo antes.
- No sigue enlaces ni uniones NTFS, y omite lo que está en uso.
- Los temporales deben tener más de 7 días.
- La sección Limpieza borra **definitivamente**. Archivos grandes y Duplicados envían a la papelera.
- Duplicados conserva siempre una copia, no busca en `AppData`, Windows ni Archivos de programa, y omite bibliotecas como las `.dll`.

## Qué no hace

- **Limpiar el registro.** Apenas libera espacio y puede estropear programas. Microsoft no da soporte a estas utilidades.
- **Actualizar controladores.** Es más seguro hacerlo con Windows Update o la web del fabricante.
- **Borrado seguro de discos y extensiones del navegador.** Sin implementar.
- El historial de Firefox no se ofrece porque comparte archivo con los marcadores.
- Inicio no muestra tareas programadas ni aplicaciones de Microsoft Store.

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
- `src/Updates.cs`: actualización de programas con winget.
- `src/App.cs`, `src/Pages.cs`, `src/MainWindow.xaml`: interfaz.
- `tests/Tests.cs`: pruebas, dentro de una carpeta temporal propia.

## Notas

- Actualizar necesita winget, incluido en Windows 11 y en las versiones recientes de Windows 10. Al confirmar se aceptan las licencias de los programas elegidos.
- El `.exe` no está firmado, así que SmartScreen puede avisar al abrirlo.
- Las categorías de Sistema requieren reiniciar como administrador. Si usas otra cuenta para ello, la parte de "Tu usuario" será la de esa cuenta.

## Licencia

[MIT](LICENSE)
