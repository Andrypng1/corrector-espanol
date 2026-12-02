using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

static class Setup {
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\CorrectorEspanol";
    static readonly string[] VersionesPortatiles = {
        "20B020091B12DF09733AD454955F1F0248963B55635BCDBD3DAA49393F01790B",
        "7D68B850DE6948EEDEAC62E308FEFC153857DC66C1C9EDAB689725C37CDEC02D",
        "505F0B8CBD8914BF3D8CB956CE2BA04EDF1089B751740E74D879199F54BCCBA5",
        "E2D8A34293B581C9DCFBF479A1A4159692F986DA97230DC7DC9ACE7C1C031CD8",
        "92B28B520EEC440375C22B0DF64D340A5CC33A20728110BEE2C2790778EBD30E",
        "31D898A9CFEB183C98D7CADDA0BB70E9686EEF76E3E8B59FDCC8B3819A57B782",
        "9816BDE968681D3F83CA005B10823206A3678A406F165E33DBDBC67CBBD23C20",
    };
    static readonly string Uninstaller = Path.Combine(Instalacion.Datos, "DesinstalarCorrector.exe");
    static readonly string Shortcut = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Corrector Español.lnk");

    [DllImport("user32")] static extern bool PostThreadMessage(uint thread, uint message, IntPtr w, IntPtr l);

    [STAThread]
    static int Main(string[] args) {
        if (args.Length == 1 && args[0] == "--self-test") return Test();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        try {
            if (args.Length == 1 && args[0] == "--desinstalar") {
                if (MessageBox.Show("¿Quieres desinstalar el Corrector Español?", "Corrector Español",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) {
                    CloseCorrector(false);
                    Instalacion.ConfigurarInicio(false);
                    File.Delete(Shortcut);
                    File.Delete(Instalacion.Ejecutable);
                    if (Directory.Exists(Instalacion.Programas) && Directory.GetFileSystemEntries(Instalacion.Programas).Length == 0)
                        Directory.Delete(Instalacion.Programas);
                    Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
                    MessageBox.Show("Corrector Español desinstalado.", "Corrector Español");
                }
                return 0;
            }
            using (var icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
            using (var dialog = new Form { Text = "Instalar Corrector Español " + Instalacion.Version,
                Icon = icon, ClientSize = new Size(510, 240), StartPosition = FormStartPosition.CenterScreen,
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                AutoScaleMode = AutoScaleMode.Font }) {
                var header = new Label { Left = 22, Top = 21, Width = 465, Height = 30,
                    Text = "Corrector Español para Windows", Font = new Font(SystemFonts.MessageBoxFont.FontFamily, 15, FontStyle.Bold) };
                var details = new Label { Left = 23, Top = 59, Width = 465, Height = 50,
                    Text = "Se instalará solo para tu cuenta. Si una versión anterior está abierta, se cerrará para actualizarla." };
                var start = new CheckBox { Left = 23, Top = 113, Width = 465, Height = 28,
                    Text = "Iniciar automáticamente al entrar en Windows", Checked = Instalacion.IniciaConWindows() };
                var open = new CheckBox { Left = 23, Top = 144, Width = 465, Height = 28,
                    Text = "Abrir el corrector al terminar", Checked = true };
                var install = new Button { Left = 291, Top = 190, Width = 90, Height = 29, Text = "Instalar" };
                var cancel = new Button { Left = 390, Top = 190, Width = 93, Height = 29,
                    Text = "Cancelar", DialogResult = DialogResult.Cancel };
                dialog.Controls.AddRange(new Control[] { header, details, start, open, install, cancel });
                dialog.AcceptButton = install;
                dialog.CancelButton = cancel;
                install.Click += delegate {
                    try {
                        dialog.UseWaitCursor = true;
                        Install(start.Checked);
                        if (open.Checked) Process.Start(new ProcessStartInfo(Instalacion.Ejecutable) { UseShellExecute = true });
                        dialog.DialogResult = DialogResult.OK;
                    } catch (Exception ex) {
                        MessageBox.Show(dialog, ex.Message, "No se pudo instalar", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    } finally { dialog.UseWaitCursor = false; }
                };
                dialog.ShowDialog();
            }
            return 0;
        } catch (Exception ex) {
            MessageBox.Show(ex.Message, "Corrector Español", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    static void CloseCorrector(bool includePortable) {
        using (var current = Process.GetCurrentProcess()) {
            foreach (var process in Process.GetProcesses()) {
                using (process) {
                    try {
                        if (!process.ProcessName.StartsWith("CorrectorEspanol", StringComparison.OrdinalIgnoreCase) ||
                            process.SessionId != current.SessionId) continue;
                        string path = process.MainModule.FileName;
                        if (!string.Equals(Instalacion.Ejecutable, path, StringComparison.OrdinalIgnoreCase) &&
                            (!includePortable || !EsVersionPortatil(path))) continue;
                        foreach (ProcessThread thread in process.Threads)
                            PostThreadMessage((uint)thread.Id, 0x0012, IntPtr.Zero, IntPtr.Zero);
                        if (!process.WaitForExit(3500))
                            throw new IOException("Cierra el corrector desde el icono junto al reloj y vuelve a pulsar Instalar.");
                    } catch (InvalidOperationException) { }
                }
            }
        }
    }

    static bool EsVersionPortatil(string path) {
        try {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
                string hash = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
                return Array.IndexOf(VersionesPortatiles, hash) >= 0;
            }
        } catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    static void Install(bool startup) {
        CloseCorrector(true);
        Directory.CreateDirectory(Instalacion.Programas);
        Directory.CreateDirectory(Instalacion.Datos);
        CopyPayload(Instalacion.Ejecutable);
        File.Copy(Application.ExecutablePath, Uninstaller, true);
        CreateShortcut();
        using (var key = Registry.CurrentUser.CreateSubKey(UninstallKey)) {
            key.SetValue("DisplayName", "Corrector Español");
            key.SetValue("DisplayVersion", Instalacion.Version);
            key.SetValue("InstallLocation", Instalacion.Programas);
            key.SetValue("DisplayIcon", Instalacion.Ejecutable);
            key.SetValue("UninstallString", Instalacion.Citado(Uninstaller) + " --desinstalar");
            key.SetValue("NoModify", 1);
            key.SetValue("NoRepair", 1);
        }
        Instalacion.ConfigurarInicio(startup);
    }

    static void CopyPayload(string dest) {
        string stage = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            using (var payload = typeof(Setup).Assembly.GetManifestResourceStream("CorrectorEspanol.exe"))
            using (var file = File.Create(stage)) {
                if (payload == null) throw new IOException("Falta la aplicación dentro del instalador.");
                payload.CopyTo(file);
            }
            if (File.Exists(dest)) File.Replace(stage, dest, null);
            else File.Move(stage, dest);
        } finally {
            if (File.Exists(stage)) File.Delete(stage);
        }
    }

    static void CreateShortcut() {
        object shell = null, shortcut = null;
        try {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            shortcut = ((dynamic)shell).CreateShortcut(Shortcut);
            ((dynamic)shortcut).TargetPath = Instalacion.Ejecutable;
            ((dynamic)shortcut).WorkingDirectory = Instalacion.Programas;
            ((dynamic)shortcut).IconLocation = Instalacion.Ejecutable + ",0";
            ((dynamic)shortcut).Description = "Corrector automático de español";
            ((dynamic)shortcut).Save();
        } finally {
            if (shortcut != null) Marshal.ReleaseComObject(shortcut);
            if (shell != null) Marshal.ReleaseComObject(shell);
        }
    }

    static int Test() {
        string path = Path.Combine(Path.GetTempPath(), "Corrector-" + Guid.NewGuid().ToString("N") + ".exe");
        try {
            CopyPayload(path);
            CopyPayload(path);
            using (var test = Process.Start(new ProcessStartInfo(path, "--self-test") { UseShellExecute = false, CreateNoWindow = true })) {
                if (!test.WaitForExit(15000)) { test.Kill(); return 2; }
                return test.ExitCode;
            }
        } finally { if (File.Exists(path)) File.Delete(path); }
    }
}


