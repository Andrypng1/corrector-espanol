using System;
using System.IO;
using Microsoft.Win32;

static class Instalacion {
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = "CorrectorEspanol";
    public static readonly string Datos = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Corrector Espanol");
    public static readonly string Programas = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Corrector Espanol");
    public static readonly string Ejecutable = Path.Combine(Programas, "CorrectorEspanol.exe");
    public const string Version = "1.6.2";

    public static string Citado(string path) { return "\"" + path + "\""; }

    public static bool EsAplicacionInstalada(string path) {
        return string.Equals(Ejecutable, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase) && File.Exists(Ejecutable);
    }

    public static bool IniciaConWindows() {
        using (var key = Registry.CurrentUser.OpenSubKey(RunKey)) {
            return key != null && string.Equals(key.GetValue(RunName) as string,
                Citado(Ejecutable) + " --inicio", StringComparison.OrdinalIgnoreCase);
        }
    }

    public static void ConfigurarInicio(bool activar) {
        using (var key = Registry.CurrentUser.CreateSubKey(RunKey)) {
            if (activar) key.SetValue(RunName, Citado(Ejecutable) + " --inicio", RegistryValueKind.String);
            else key.DeleteValue(RunName, false);
        }
    }
}


