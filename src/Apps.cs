// Aplicaciones que propone la sección Instalar. Para añadir una, basta con una línea en Create():
// el identificador es el que muestra "winget search".
using System.Collections.Generic;

namespace Netto
{
    public class AppEntry
    {
        public string Group;
        public string Name;
        public string Id;
        public string Detail;
    }

    public static class AppCatalog
    {
        public static List<AppEntry> Create()
        {
            var list = new List<AppEntry>();
            string group = "Navegadores";
            Add(list, group, "Firefox", "Mozilla.Firefox", "Navegador de Mozilla");
            Add(list, group, "Chrome", "Google.Chrome", "Navegador de Google");
            Add(list, group, "Brave", "Brave.Brave", "Navegador con bloqueo de anuncios");
            Add(list, group, "Vivaldi", "Vivaldi.Vivaldi", "Navegador muy personalizable");

            group = "Utilidades";
            Add(list, group, "7-Zip", "7zip.7zip", "Comprime y descomprime archivos");
            Add(list, group, "Everything", "voidtools.Everything", "Busca archivos al instante");
            Add(list, group, "PowerToys", "Microsoft.PowerToys", "Herramientas extra para Windows");
            Add(list, group, "ShareX", "ShareX.ShareX", "Capturas y grabación de pantalla");
            Add(list, group, "Bitwarden", "Bitwarden.Bitwarden", "Gestor de contraseñas en la nube");
            Add(list, group, "KeePassXC", "KeePassXCTeam.KeePassXC", "Gestor de contraseñas local");
            Add(list, group, "qBittorrent", "qBittorrent.qBittorrent", "Cliente BitTorrent");

            group = "Multimedia y diseño";
            Add(list, group, "VLC", "VideoLAN.VLC", "Reproductor de vídeo y audio");
            Add(list, group, "Spotify", "Spotify.Spotify", "Música en streaming");
            Add(list, group, "Audacity", "Audacity.Audacity", "Editor de audio");
            Add(list, group, "OBS Studio", "OBSProject.OBSStudio", "Graba y emite la pantalla");
            Add(list, group, "HandBrake", "HandBrake.HandBrake", "Convierte vídeos");
            Add(list, group, "GIMP", "GIMP.GIMP", "Editor de imágenes");
            Add(list, group, "paint.net", "dotPDN.PaintDotNet", "Editor de imágenes sencillo");
            Add(list, group, "Krita", "KDE.Krita", "Dibujo y pintura digital");
            Add(list, group, "Inkscape", "Inkscape.Inkscape", "Dibujo vectorial");
            Add(list, group, "Blender", "BlenderFoundation.Blender", "Modelado y animación 3D");

            group = "Oficina y notas";
            Add(list, group, "LibreOffice", "TheDocumentFoundation.LibreOffice", "Suite de oficina");
            Add(list, group, "ONLYOFFICE", "ONLYOFFICE.DesktopEditors", "Suite de oficina");
            Add(list, group, "Thunderbird", "Mozilla.Thunderbird", "Correo electrónico");
            Add(list, group, "Obsidian", "Obsidian.Obsidian", "Notas en Markdown");
            Add(list, group, "Notion", "Notion.Notion", "Notas y proyectos en la nube");
            Add(list, group, "Sumatra PDF", "SumatraPDF.SumatraPDF", "Lector de PDF ligero");

            group = "Comunicación";
            Add(list, group, "Telegram", "Telegram.TelegramDesktop", "Mensajería");
            Add(list, group, "Signal", "OpenWhisperSystems.Signal", "Mensajería cifrada");
            Add(list, group, "Discord", "Discord.Discord", "Chat y voz");
            Add(list, group, "Zoom", "Zoom.Zoom", "Videollamadas");

            group = "Desarrollo";
            Add(list, group, "Visual Studio Code", "Microsoft.VisualStudioCode", "Editor de código");
            Add(list, group, "Git", "Git.Git", "Control de versiones");
            Add(list, group, "Notepad++", "Notepad++.Notepad++", "Editor de texto");
            Add(list, group, "Node.js LTS", "OpenJS.NodeJS.LTS", "Entorno de JavaScript");
            Add(list, group, "Python 3.14", "Python.Python.3.14", "Lenguaje de programación");

            group = "Juegos";
            Add(list, group, "Steam", "Valve.Steam", "Tienda de juegos");
            Add(list, group, "Epic Games Launcher", "EpicGames.EpicGamesLauncher", "Tienda de juegos");

            group = "Diagnóstico y discos";
            Add(list, group, "WinDirStat", "WinDirStat.WinDirStat", "Muestra qué ocupa el disco");
            Add(list, group, "CrystalDiskInfo", "CrystalDewWorld.CrystalDiskInfo", "Estado de salud de los discos");
            Add(list, group, "CPU-Z", "CPUID.CPU-Z", "Información del equipo");
            Add(list, group, "Rufus", "Rufus.Rufus", "Crea memorias USB de arranque");
            return list;
        }

        static void Add(List<AppEntry> list, string group, string name, string id, string detail)
        {
            list.Add(new AppEntry { Group = group, Name = name, Id = id, Detail = detail });
        }
    }
}
