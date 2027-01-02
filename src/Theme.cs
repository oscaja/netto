// Modo claro u oscuro, según el ajuste de Windows. El diseño se escribe en claro y aquí se traduce.
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Netto
{
    public static class Theme
    {
        /// <summary>Color claro y su pareja oscura. Son los mismos que usa la aplicación de Android.</summary>
        static readonly Dictionary<string, string> Night = new Dictionary<string, string>
        {
            { "#F2F4F6", "#10171C" }, { "#FFFFFF", "#1A242B" }, { "#17212B", "#E8EDF0" }, { "#55626F", "#A5B3BD" },  // fondo, tarjeta, texto y texto suave
            { "#DDE3E8", "#2E3B44" }, { "#D5DBE1", "#2E3B44" }, { "#E3E7EB", "#28343C" }, { "#DCE2E7", "#2E3B44" },  // bordes, separadores y barras vacías
            { "#B9C2CB", "#4A5A65" }, { "#7B8894", "#8796A1" },                                                      // bordes de botones y casillas
            { "#0F5C73", "#6CC7D6" }, { "#23A0AE", "#23A0AE" },                                                      // color de Netto y realce
            { "#DCEBF0", "#173942" }, { "#E6F0F3", "#173942" }, { "#D3E3E9", "#173942" },                            // fondos de selección
            { "#F7FBFC", "#1F2C34" }, { "#E3E8EC", "#1F2C34" },                                                      // fondos al pasar el ratón
            { "#2A5DB0", "#9DBDF2" }, { "#E0E9F8", "#1D2E4A" }, { "#1D7A4F", "#86D4AE" }, { "#DDF1E7", "#173828" },  // azul y verde, con sus fondos
            { "#9A5B00", "#F0BE74" }, { "#FAECD6", "#40301A" }, { "#A33A00", "#FFB38A" },                            // ámbar y aviso
            { "#7A3E9D", "#CDA6EA" }, { "#8A5A44", "#D9B09B" }, { "#5B6B7A", "#9FB0C0" }, { "#D9A08A", "#C77F66" }   // solo en los gráficos
        };

        static readonly bool dark = ReadDark();
        public static bool Dark { get { return dark; } }

        static bool ReadDark()
        {
            string forced = Environment.GetEnvironmentVariable("NETTO_TEMA"); // para probar los dos sin cambiar Windows
            if (!string.IsNullOrEmpty(forced)) return forced == "oscuro";
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object light = key == null ? null : key.GetValue("AppsUseLightTheme");
                    return light is int && (int)light == 0;
                }
            }
            catch (Exception) { return false; }
        }

        public static bool Knows(string color) { return Night.ContainsKey(color); }

        public static string Color(string light) { return Color(light, Dark); }

        public static string Color(string light, bool dark)
        {
            string night;
            return dark && Night.TryGetValue(light, out night) ? night : light;
        }

        /// <summary>Traduce la ventana. "White" queda solo para lo que va encima del color de Netto.</summary>
        public static string Xaml(string xaml, bool dark)
        {
            return dark ? Regex.Replace(xaml, "#[0-9A-F]{6}", m => Color(m.Value, true)).Replace("\"White\"", "\"#06262F\"") : xaml;
        }
    }
}
