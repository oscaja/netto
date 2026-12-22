// Actualizaciones de Windows y controladores mediante el servicio oficial de Windows Update.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Netto
{
    public class WindowsUpdateItem
    {
        public string Title;
        public string Detail;
        public bool IsDriver;
        public bool Optional;
        /// <summary>Objeto IUpdate de Windows, necesario para instalar.</summary>
        public object Handle;
    }

    public class WindowsUpdateResult
    {
        public bool Ok;
        public bool Reboot;
        public string Message;
    }

    public static class WindowsUpdates
    {
        static dynamic Create(string name)
        {
            var type = Type.GetTypeFromProgID(name);
            if (type == null) throw new InvalidOperationException("Windows Update no está disponible en este equipo.");
            return Activator.CreateInstance(type);
        }

        public static List<WindowsUpdateItem> Search()
        {
            dynamic session = Create("Microsoft.Update.Session");
            session.ClientApplicationID = "Netto";
            dynamic searcher = session.CreateUpdateSearcher();
            dynamic found = searcher.Search("(IsInstalled=0 and IsHidden=0 and Type='Software') or (IsInstalled=0 and IsHidden=0 and Type='Driver')");
            var items = new List<WindowsUpdateItem>();
            for (int i = 0; i < found.Updates.Count; i++)
            {
                dynamic update = found.Updates.Item(i);
                bool driver = (int)update.Type == 2;
                items.Add(new WindowsUpdateItem { Title = (string)update.Title, IsDriver = driver, Optional = IsOptional(update), Detail = Describe(update, driver), Handle = update });
            }
            return items;
        }

        static bool IsOptional(dynamic update)
        {
            try { return (bool)update.BrowseOnly; }
            catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { return false; }
            catch (COMException) { return false; }
        }

        static string Describe(dynamic update, bool driver)
        {
            string text = "";
            try
            {
                if (driver) text = (string)update.DriverModel + ", " + ((DateTime)update.DriverVerDate).ToShortDateString();
                if (IsOptional(update)) text += (text.Length > 0 ? ". " : "") + "Opcional";
            }
            catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
            catch (COMException) { }
            return text;
        }

        public static bool RestartPending()
        {
            dynamic info = Create("Microsoft.Update.SystemInfo");
            return (bool)info.RebootRequired;
        }

        /// <summary>Descarga e instala una actualización. Nunca reinicia el equipo. Requiere administrador.</summary>
        public static WindowsUpdateResult Install(WindowsUpdateItem item)
        {
            try
            {
                dynamic update = item.Handle;
                if ((bool)update.InstallationBehavior.CanRequestUserInput)
                    return new WindowsUpdateResult { Message = "Necesita tu intervención: instálala desde Configuración" };
                if (!(bool)update.EulaAccepted) update.AcceptEula();
                dynamic list = Create("Microsoft.Update.UpdateColl");
                list.Add(update);
                dynamic session = Create("Microsoft.Update.Session");
                session.ClientApplicationID = "Netto";
                if (!(bool)update.IsDownloaded)
                {
                    dynamic downloader = session.CreateUpdateDownloader();
                    downloader.Updates = list;
                    dynamic downloaded = downloader.Download();
                    if ((int)downloaded.ResultCode != 2) return Fail("No se ha podido descargar", (int)downloaded.GetUpdateResult(0).HResult);
                }
                dynamic installer = session.CreateUpdateInstaller();
                installer.Updates = list;
                dynamic done = installer.Install();
                if ((int)done.ResultCode != 2) return Fail("No se ha podido instalar", (int)done.GetUpdateResult(0).HResult);
                bool reboot = (bool)done.RebootRequired;
                return new WindowsUpdateResult { Ok = true, Reboot = reboot, Message = reboot ? "Instalada. Falta reiniciar" : "Instalada" };
            }
            catch (COMException ex) { return Fail("No se ha podido instalar", ex.ErrorCode); }
            catch (UnauthorizedAccessException) { return new WindowsUpdateResult { Message = "Requiere administrador" }; }
        }

        static WindowsUpdateResult Fail(string what, int code) { return new WindowsUpdateResult { Message = what + ": " + Explain(code) }; }

        public static string Explain(int code)
        {
            switch (unchecked((uint)code))
            {
                case 0x80240016: return "hay otra instalación en marcha o falta reiniciar";
                case 0x80240044: case 0x80070005: return "requiere administrador";
                case 0x80070422: return "el servicio Windows Update está desactivado";
                case 0x8024402C: case 0x80072EE7: case 0x80072EFD: case 0x80072EE2: return "no hay conexión con Windows Update";
                case 0x80070070: return "no hay espacio en el disco";
                default: return "error 0x" + code.ToString("X8");
            }
        }
    }
}
