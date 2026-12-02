using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

static class Corrector {
    static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Corrector Espanol");
    static readonly string RulesPath = Path.Combine(Folder, "reglas.txt");
    const string DefaultRules = @"# Una corrección por línea. Deja la derecha vacía para excluir una palabra.
tambien=también
tampien=también
grasias=gracias
gracais=gracias
haciendolo=haciéndolo
escribiendoos=escribiéndoos
escrivir=escribir
escrivirte=escribirte
despues=después
quiza=quizá
quizas=quizás
segun=según
ademas=además
jamas=jamás
ojala=ojalá
facil=fácil
dificil=difícil
rapido=rápido
informacion=información
conversacion=conversación
comunicacion=comunicación
correcion=corrección
ortografia=ortografía
telefono=teléfono
todavia=todavía
ningun=ningún
algun=algún
mension=mención
exepcion=excepción
excepcion=excepción
";
    static Dictionary<string,string> rules;
    static NotifyIcon tray;
    static System.Windows.Forms.Timer timer;
    static bool paused, blocked, demo;
#if PRUEBA_APPS
    static readonly bool IntegrationTest = true;
#else
    static readonly bool IntegrationTest = false;
#endif
    static Form panel;
    static Icon appIcon;
    static Form diagnosticPanel;
    static TextBox diagnosticInput;
    static Label diagnosticReport;
    static EntradaWindows rawInput;
    static int received, injectedReceived, eligibleKeys, rejectedScope, wordEnds, lookupStarts,
        lookupDiscarded, ruleHits, outputFailures, hookErrors;
    static string lastField = "Sin actividad", lastOutput = "Sin intentos";
    static Label status;
    static int corrections, keySequence;

    static Control dispatcher;
    static volatile string dictionaryStatus = "Cargando diccionario…";
    static string[] lastSuggestions = new string[0];
    static readonly AutoResetEvent dictionarySignal = new AutoResetEvent(false);
    static Lookup pendingLookup;

    sealed class Lookup {
        public string Word;
        public char Separator;
        public FocusSnapshot Scope;
        public int Sequence;
    }
#if PRUEBA
    static readonly bool DemoBuild = true;
#else
    static readonly bool DemoBuild = false;
#endif
    static string undoFrom, undoTo;
    static readonly StringBuilder token = new StringBuilder();
    static volatile FocusSnapshot focus;
    static volatile bool running = true;
    static volatile bool scanning = true;

    static IntPtr keyboard, mouse;
    static readonly Hook KeyboardCallback = OnKey;
    static readonly Hook MouseCallback = OnMouse;
    const uint KeyUp = 2, Unicode = 4;
    static readonly IntPtr OwnInput = new IntPtr(0x43534553);
    static int generation;
    static FocusSnapshot active, whatsAppComposer;

    sealed class FocusSnapshot {
        public IntPtr Window;
        public string Field;
        public bool Allowed, IsPassword, AcceptsInjected;
        public long Time;
        public int Generation;
    }

    [STAThread]
    static int Main(string[] args) {
        if (args.Length == 1 && args[0] == "--self-test") return SelfTest();
        demo = DemoBuild || args.Length == 1 && args[0] == "--prueba-local";
        bool firstInstance;
        using (var mutex = new Mutex(true, (demo || IntegrationTest ? @"Local\CorrectorEspanolPrueba" : @"Local\CorrectorEspanol"), out firstInstance)) {
            if (!firstInstance) { MessageBox.Show("Ya hay un corrector abierto. Ciérralo con Salir junto al reloj.", "Corrector español"); return 0; }
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try {
                if (demo || IntegrationTest) rules = ParseRules(DefaultRules.Split('\n'));
                else {
                    Directory.CreateDirectory(Folder);
                    if (!File.Exists(RulesPath)) File.WriteAllText(RulesPath, DefaultRules, new UTF8Encoding(true));
                    Reload();
                }
                appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                tray = new NotifyIcon { Icon = appIcon ?? SystemIcons.Information, Text = "Corrector español", Visible = true };
                dispatcher = new Control();
                var handle = dispatcher.Handle;
                var dictionaryThread = new Thread(CheckDictionary) { IsBackground = true, Name = "Diccionario español" };
                dictionaryThread.SetApartmentState(ApartmentState.MTA);
                dictionaryThread.Start();
                var menu = new ContextMenuStrip();
                var pause = menu.Items.Add("Pausar", null, delegate {
                    paused = !paused;
                    scanning = !paused;
                    if (paused) { CancelField(); lastSuggestions = new string[0]; }
                });
                menu.Opening += delegate { pause.Text = paused ? "Reanudar" : "Pausar"; };
                menu.Items.Add("Editar reglas y excepciones", null, delegate {
                    try { Process.Start("notepad.exe", "\"" + RulesPath + "\""); }
                    catch (Exception ex) { MessageBox.Show(ex.Message, "Corrector español"); }
                });
                menu.Items.Add("Recargar reglas", null, delegate {
                    try { Reload(); Balloon("Reglas recargadas"); }
                    catch (Exception ex) { MessageBox.Show(ex.Message, "Corrector español"); }
                });
                menu.Items.Add("Cómo usarlo", null, delegate {
                    MessageBox.Show("Escribe normalmente en WhatsApp Beta, Discord o en un campo de texto del navegador. Las correcciones claras se aplican al terminar la palabra. F9 revierte la última corrección. Las reglas y excepciones se editan desde el icono junto al reloj.", "Corrector español");
                });
                var suggestions = new ToolStripMenuItem("Últimas sugerencias");
                menu.Items.Add(suggestions);
                menu.Opening += delegate {
                    suggestions.DropDownItems.Clear();
                    if (lastSuggestions.Length == 0) suggestions.DropDownItems.Add("Sin sugerencias").Enabled = false;
                    foreach (string option in lastSuggestions) suggestions.DropDownItems.Add(option).Enabled = false;
                };
                menu.Items.Add("Diagnóstico de teclado", null, delegate { OpenDiagnostics(); });
                menu.Items.Add("Estado", null, delegate { panel.Show(); panel.Activate(); });
                menu.Items.Add("Salir", null, delegate { Application.Exit(); });
                tray.ContextMenuStrip = menu;
                keyboard = SetWindowsHookEx(13, KeyboardCallback, GetModuleHandle(null), 0);
                mouse = SetWindowsHookEx(14, MouseCallback, GetModuleHandle(null), 0);
                if (keyboard == IntPtr.Zero || mouse == IntPtr.Zero)
                    throw new InvalidOperationException("Windows no pudo activar los controles de entrada.");
                var worker = new Thread(ScanFocus) { IsBackground = true, Name = "Detección del campo activo" };
                worker.SetApartmentState(ApartmentState.MTA);
                worker.Start();
                timer = new System.Windows.Forms.Timer { Interval = 150 };
                timer.Tick += delegate {
                    var snapshot = whatsAppComposer ?? focus;
                    if (diagnosticReport != null) diagnosticReport.Text = DiagnosticSummary();
                    if (status == null) return;
                    status.Text = dictionaryStatus + "\r\n" + (paused ? "En pausa" :
                        (snapshot != null && snapshot.Allowed && snapshot.Window == GetForegroundWindow() ?
                            "Activo en el campo actual" : "En espera de un cuadro de mensaje") +
                        "  ·  Correcciones: " + corrections);
                };
                timer.Start();
                if (!demo) {
                    using (panel = new Form { Text = "Corrector Español " + Instalacion.Version, Icon = appIcon, Width = 560, Height = 270, StartPosition = FormStartPosition.CenterScreen }) {
                        status = new Label { Dock = DockStyle.Top, Height = 73, Padding = new Padding(12, 12, 0, 0) };
                        panel.Controls.Add(new Label { Dock = DockStyle.Fill, Padding = new Padding(12, 12, 12, 0),
                            Text = "Escribe normalmente en WhatsApp Beta, Discord o el navegador. Las correcciones claras se aplican al terminar la palabra." });
                        var startup = new CheckBox { Dock = DockStyle.Bottom, Height = 42, Padding = new Padding(12, 0, 0, 0),
                            Text = "Iniciar automáticamente al entrar en Windows", Checked = Instalacion.IniciaConWindows(),
                            Enabled = Instalacion.EsAplicacionInstalada(Application.ExecutablePath) };
                        startup.Click += delegate {
                            try { Instalacion.ConfigurarInicio(startup.Checked); }
                            catch (Exception error) {
                                startup.Checked = Instalacion.IniciaConWindows();
                                MessageBox.Show(error.Message, "Corrector español");
                            }
                        };
                        var diagnose = new Button { Dock = DockStyle.Bottom, Height = 36, Text = "Diagnóstico de teclado" };
                        diagnose.Click += delegate { OpenDiagnostics(); };
                        panel.Controls.Add(diagnose);
                        panel.Controls.Add(startup);
                        panel.Controls.Add(status);
                        panel.FormClosing += delegate(object sender, FormClosingEventArgs e) {
                            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; panel.Hide(); }
                        };
                        if (Array.IndexOf(args, "--inicio") < 0) panel.Show();
                        Application.Run();
                    }
                }
                else using (var form = new Form { Text = "Corrector español - prueba local", Width = 540, Height = 140 }) {
                    var edit = new TextBox { Dock = DockStyle.Top, AccessibleName = "Escribe un mensaje" };
                    form.Controls.Add(edit);
                    form.Controls.Add(new Label { Dock = DockStyle.Bottom, Height = 38, Text = "Escribe tambien y pulsa Espacio. Esta prueba es local." });
                    Application.Run(form);
                }
                return 0;
            } catch (Exception ex) {
                MessageBox.Show(ex.Message, "Corrector español");
                return 1;
            } finally {
                running = false;
                dictionarySignal.Set();
                if (dispatcher != null) dispatcher.Dispose();
                if (keyboard != IntPtr.Zero) UnhookWindowsHookEx(keyboard);
                if (mouse != IntPtr.Zero) UnhookWindowsHookEx(mouse);
                if (timer != null) timer.Dispose();
                if (tray != null) tray.Dispose();
                if (rawInput != null) rawInput.Dispose();
                if (appIcon != null) appIcon.Dispose();
            }
        }
    }


    static void OpenDiagnostics() {
        if (diagnosticPanel != null) { diagnosticPanel.Show(); diagnosticPanel.Activate(); return; }
        diagnosticPanel = new Form { Text = "Diagnóstico de teclado", Icon = appIcon,
            ClientSize = new Size(580, 298), StartPosition = FormStartPosition.CenterScreen };
        var directions = new Label { Left = 14, Top = 12, Width = 550, Height = 44,
            Text = "Pulsa Reiniciar medición. Escribe grasias y un espacio en el campo de abajo o en la aplicación que falla. Después vuelve a este panel y pulsa Copiar informe." };
        diagnosticInput = new TextBox { Left = 14, Top = 60, Width = 550, AccessibleName = "Prueba local de corrección" };
        diagnosticReport = new Label { Left = 14, Top = 100, Width = 550, Height = 145 };
        var reset = new Button { Left = 14, Top = 251, Width = 145, Height = 32, Text = "Reiniciar medición" };
        var copy = new Button { Left = 168, Top = 251, Width = 145, Height = 32, Text = "Copiar informe" };
        reset.Click += delegate {
            CancelField();
            received = injectedReceived = eligibleKeys = rejectedScope = wordEnds = lookupStarts =
                lookupDiscarded = ruleHits = outputFailures = hookErrors = 0;
            lastField = "Sin actividad";
            lastOutput = "Sin intentos";
            rawInput.Reset();
            diagnosticInput.Clear();
            diagnosticInput.Focus();
        };
        copy.Click += delegate {
            try { Clipboard.SetText(DiagnosticSummary()); copy.Text = "Informe copiado"; }
            catch (ExternalException) { MessageBox.Show("Windows tiene ocupado el portapapeles. Inténtalo de nuevo.", "Diagnóstico de teclado"); }
        };
        diagnosticPanel.Controls.AddRange(new Control[] { directions, diagnosticInput, diagnosticReport, reset, copy });
        diagnosticPanel.FormClosed += delegate {
            diagnosticPanel = null;
            diagnosticInput = null;
            diagnosticReport = null;
            rawInput.Dispose();
            rawInput = null;
            CancelField();
        };
        rawInput = new EntradaWindows();
        diagnosticPanel.Show();
        diagnosticInput.Focus();
    }

    static string DiagnosticSummary() {
        return "Corrector " + Instalacion.Version + " · " + (paused ? "En pausa" : "En marcha") + "\r\n" +
            dictionaryStatus + "\r\n" +
            "Entrada directa de Windows: " + (rawInput.Registered ? rawInput.Events.ToString() : "No disponible") +
            " · Teclas recibidas por el corrector: " + received + " · Simuladas: " + injectedReceived + "\r\n" +
            "Campo reconocido: " + lastField + " · Teclas en campo reconocido: " + eligibleKeys +
            " · Fuera de campo: " + rejectedScope + "\r\n" +
            "Palabras terminadas: " + wordEnds + " · Reglas aplicables: " + ruleHits +
            " · Consultas del diccionario: " + lookupStarts + " · Consultas canceladas: " + lookupDiscarded + "\r\n" +
            "Último reemplazo: " + lastOutput + " · Fallos de envío: " + outputFailures +
            " · Errores de captura: " + hookErrors;
    }

    static void Balloon(string message) { tray.ShowBalloonTip(2500, "Corrector español", message, ToolTipIcon.Info); }
    static void Reload() { rules = ParseRules(File.ReadAllLines(RulesPath)); Reset(); }
    static Dictionary<string,string> ParseRules(IEnumerable<string> lines) {
        var result = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in lines) {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#")) continue;
            int separator = line.IndexOf('=');
            if (separator < 0) throw new FormatException("Falta el signo igual en: " + line);
            string original = line.Substring(0, separator).Trim().Normalize();
            string replacement = line.Substring(separator + 1).Trim().Normalize();
            if (!Word(original) || (replacement.Length > 0 && !Word(replacement)))
                throw new FormatException("Usa una sola palabra por lado en: " + line);
            result[original] = replacement;
        }
        return result;
    }
    static bool Word(string value) {
        if (value.Length == 0) return false;
        foreach (char c in value) if (!char.IsLetter(c)) return false;
        return true;
    }
    static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es");
    static string Correction(string word, Dictionary<string,string> map) {
        string replacement;
        if (!Word(word) || !map.TryGetValue(word.Normalize(), out replacement) || replacement.Length == 0) return null;
        if (word == word.ToUpper(Spanish)) return replacement.ToUpper(Spanish);
        if (word == word.ToLower(Spanish)) return replacement;
        if (char.IsUpper(word[0]) && word.Substring(1) == word.Substring(1).ToLower(Spanish))
            return char.ToUpper(replacement[0], Spanish) + replacement.Substring(1);
        return null;
    }

    static bool InsideBrowserDocument(AutomationElement element) {
        var walker = TreeWalker.RawViewWalker;
        for (int depth = 0; element != null && depth < 22; depth++) {
            if (element.Current.ControlType == ControlType.Document) return true;
            if (element.Current.ControlType == ControlType.Window) return false;
            element = walker.GetParent(element);
        }
        return false;
    }

    static void ScanFocus() {
        IntPtr lastWindow = IntPtr.Zero;
        bool browser = false, supported = false;
        while (running) {
            var next = new FocusSnapshot { Window = GetForegroundWindow(), Generation = Volatile.Read(ref generation) };
            try {
                if (lastWindow != next.Window) {
                    lastWindow = next.Window;
                    browser = supported = false;
                    if (next.Window != IntPtr.Zero) {
                        browser = IsBrowserWindow(next.Window);
                        supported = browser || SupportedWindow(next.Window);
                    }
                }
                if (scanning && supported) {
                    var element = AutomationElement.FocusedElement;
                    if (element != null) {
                        var info = element.Current;
                        next.IsPassword = info.IsPassword;
                        if (info.IsEnabled && info.HasKeyboardFocus && !next.IsPassword &&
                            (info.ControlType == ControlType.Edit || info.ControlType == ControlType.Document)) {
                            object value;
                            bool hasValue = element.TryGetCurrentPattern(ValuePattern.Pattern, out value);
                            bool writable = !hasValue || !((ValuePattern)value).Current.IsReadOnly;
                            if (writable) {
                                bool editableWeb = browser && InsideBrowserDocument(element) &&
                                    (info.ControlType == ControlType.Edit || (info.IsKeyboardFocusable && hasValue));
                                bool knownEditor = !browser && (MessageField(info.Name) || MessageField(info.HelpText) || MessageField(info.ItemStatus));
                                if (editableWeb || knownEditor) {
                                    int[] id = element.GetRuntimeId();
                                    if (id != null && id.Length > 0) {
                                        next.Field = next.Window + ":" + string.Join(".", id);
                                        next.Allowed = true;
                                        next.AcceptsInjected = editableWeb;
                                    }
                                }
                            }
                        }
                    }
                }
            } catch (Exception) {
                next.Allowed = false;
            }
            if (demo && supported) { next.Allowed = true; next.Field = "demo"; }
            next.Time = Stopwatch.GetTimestamp();
            focus = next;
            Thread.Sleep(35);
        }
    }
    static bool SameScope(FocusSnapshot expected, FocusSnapshot current) {
        return expected != null && expected.Window == current.Window &&
            expected.Generation == current.Generation;
    }
    static bool MessageField(string label) {
        string name = (label ?? "").Trim().ToLowerInvariant();
        return name == "escribe un mensaje" || name == "escribe un mensaje aquí" ||
            name == "type a message" || name == "type a message here" || name == "escribir un mensaje" || name == "escribe tu mensaje" ||
            name == "message" || name == "mensaje" || name.StartsWith("message #") ||
            name.StartsWith("mensaje #") || name.StartsWith("send a message to ") ||
            name.StartsWith("enviar mensaje a ") || name.StartsWith("enviar un mensaje a ") || name == "ask anything" ||
            name == "pregunta lo que quieras" || name == "message codex" || name == "envía un mensaje a codex";
    }
    static string WindowTitle(IntPtr window) {
        var title = new StringBuilder(512);
        GetWindowText(window, title, title.Capacity);
        return title.ToString().Trim();
    }
    static bool WhatsAppTitle(string title) {
        return title.Equals("WhatsApp Beta", StringComparison.OrdinalIgnoreCase) ||
            title.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase);
    }
    static bool BrowserName(string name) {
        return name == "chrome" || name == "msedge" || name == "firefox" || name == "brave" ||
            name == "opera" || name == "vivaldi";
    }
    static bool IsBrowserWindow(IntPtr window) {
        uint pid;
        GetWindowThreadProcessId(window, out pid);
        using (var process = Process.GetProcessById((int)pid))
            return BrowserName(process.ProcessName.ToLowerInvariant());
    }
    static bool SupportedWindow(IntPtr window) {
        uint pid;
        GetWindowThreadProcessId(window, out pid);
        if (demo) return pid == Process.GetCurrentProcess().Id;
        string caption = WindowTitle(window);
        if (WhatsAppTitle(caption)) return true;
        using (var process = Process.GetProcessById((int)pid)) {
            string name = process.ProcessName.ToLowerInvariant();
            if (name == "whatsapp" || name == "whatsapp.root" || name == "whatsappbeta" || name == "whatsappbeta.root" || name == "discord" || name == "discordptb" ||
                name == "discordcanary" || name == "codex" || name == "chatgpt") return true;
            if ((name == "applicationframehost" || name == "msedgewebview2") && caption.StartsWith("WhatsApp", StringComparison.OrdinalIgnoreCase)) return true;
            if (!BrowserName(name)) return false;
            return caption.IndexOf("WhatsApp", StringComparison.OrdinalIgnoreCase) >= 0 ||
                caption.IndexOf("Discord", StringComparison.OrdinalIgnoreCase) >= 0 ||
                caption.IndexOf("ChatGPT", StringComparison.OrdinalIgnoreCase) >= 0 ||
                caption.IndexOf("Codex", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    static void Reset() { token.Clear(); blocked = false; undoFrom = undoTo = null; }
    static void CancelField() { Reset(); active = whatsAppComposer = null; Interlocked.Increment(ref generation); }
    static bool ComposerHit(Rect bounds, Point click, uint dpi) {
        double scale = dpi == 0 ? 1 : dpi / 96.0;
        int width = bounds.Right - bounds.Left;
        int x = click.X - bounds.Left;
        int fromBottom = bounds.Bottom - click.Y;
        return width >= 680 * scale && x >= Math.Max(420 * scale, width * 0.36) &&
            x <= width - 62 * scale && fromBottom >= 19 * scale && fromBottom <= 65 * scale;
    }

    static IntPtr OnMouse(int code, IntPtr w, IntPtr l) {
        int message = w.ToInt32();
        if (code >= 0 && (message == 0x201 || message == 0x204 || message == 0x207 || message == 0x20B))
            CancelField();
        if (code >= 0 && message == 0x202 && !paused) {
            var foreground = GetForegroundWindow();
            if (WhatsAppTitle(WindowTitle(foreground))) {
                var click = new Point(Marshal.ReadInt32(l), Marshal.ReadInt32(l, 4));
                Rect bounds;
                uint dpi = 96;
                try { dpi = GetDpiForWindow(foreground); } catch (EntryPointNotFoundException) { }
                if (GetAncestor(WindowFromPoint(click), 2) == foreground &&
                    GetWindowRect(foreground, out bounds) && ComposerHit(bounds, click, dpi)) {
                    whatsAppComposer = new FocusSnapshot { Window = foreground,
                        Generation = Volatile.Read(ref generation), Field = "WhatsApp:" + foreground,
                        Allowed = true, AcceptsInjected = true };
                }
            }
        }
        return CallNextHookEx(mouse, code, w, l);
    }
    static bool Down(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }
    static IntPtr OnKey(int code, IntPtr w, IntPtr l) {
        int message = w.ToInt32();
        if (code < 0 || paused || (message != 0x100 && message != 0x104))
            return CallNextHookEx(keyboard, code, w, l);
        var key = (KeyData)Marshal.PtrToStructure(l, typeof(KeyData));
        if (key.Extra == OwnInput) return CallNextHookEx(keyboard, code, w, l);
        if (rawInput != null) {
            received++;
            if ((key.Flags & 0x10) != 0) injectedReceived++;
        }
        try {
            if (HandleKey(key)) return new IntPtr(1);
        } catch (Exception) { if (rawInput != null) hookErrors++; CancelField(); }
        return CallNextHookEx(keyboard, code, w, l);
    }
    static bool HandleKey(KeyData key) {
        int vk = (int)key.Virtual;
        var foreground = GetForegroundWindow();
        var observed = focus;
        bool testing = diagnosticPanel != null && diagnosticPanel.Handle == foreground && diagnosticInput.Focused;
        bool selected = testing || (whatsAppComposer != null && whatsAppComposer.Window == foreground) ||
            (observed != null && observed.AcceptsInjected && observed.Window == foreground);
        if (!demo && !IntegrationTest && !selected && (key.Flags & 0x10) != 0) {
            if (rawInput != null) rejectedScope++;
            CancelField();
            return false;
        }
        if (vk == 16 || vk == 17 || vk == 18 || (vk >= 160 && vk <= 165)) return false;
        bool ctrl = Down(17), alt = Down(18), win = Down(91) || Down(92);
        keySequence++;
        var current = focus;
        if (whatsAppComposer != null && (whatsAppComposer.Window != foreground ||
            (current != null && current.Window == foreground && current.IsPassword))) {
            CancelField();
        }
        if (whatsAppComposer != null) current = whatsAppComposer;
        if (testing) current = new FocusSnapshot { Window = foreground, Field = "prueba",
            Allowed = true, Generation = Volatile.Read(ref generation), Time = Stopwatch.GetTimestamp() };
        if (current == null || !current.Allowed || current.Generation != Volatile.Read(ref generation) ||
            current.Window != foreground || (whatsAppComposer == null &&
            Stopwatch.GetTimestamp() - current.Time > Stopwatch.Frequency / 4)) {
            Reset();
            active = null;
            if (rawInput != null) rejectedScope++;
            return false;
        }
        if (rawInput != null) {
            eligibleKeys++;
            lastField = testing ? "Prueba local" : whatsAppComposer != null ? "WhatsApp" :
                current.AcceptsInjected ? "Navegador" : "Aplicación de escritorio";
        }
        if (active == null || active.Field != current.Field) { Reset(); active = current; }
        if (!ctrl && !alt && !win && !Down(16) && vk == 120 && undoTo != null) {
            string original = undoFrom, corrected = undoTo;
            Reset();
            
            return Replace(corrected.Length, original, current.Window);
        }
        undoFrom = undoTo = null;
        bool altGr = Down(165) && ctrl;
        if (whatsAppComposer != null && !alt && !win && ((!ctrl && vk == 13) ||
            (vk >= 35 && vk <= 40) || (ctrl && (vk == 65 || vk == 67 || vk == 86 || vk == 88)))) {
            Reset();
            return false;
        }
        if ((ctrl || alt) && !altGr || win || vk == 9 || vk == 13 ||
            vk == 27 || (vk >= 33 && vk <= 46) || (vk >= 112 && vk <= 135)) {
            CancelField();
            return false;
        }
        if (vk == 8) {
            if (token.Length > 0) token.Length--;
            return false;
        }
        string typed = vk == 32 ? " " : Translate(key, current.Window);
        if (typed.Length != 1) {
            if (typed.Length > 1 || vk == 231) blocked = true;
            return false;
        }
        char c = typed[0];
        if (c == ' ' || c == ',' || c == ';' || c == '!' || c == '?' ||
            c == ')' || c == ']' || c == '}' || c == '…') {
            string original = token.ToString();
            if (rawInput != null && original.Length != 0) wordEnds++;
            bool eligible = !blocked && !ctrl && !alt && original.Length >= 3 && Word(original);
            string replacement = blocked ? null : Correction(original, rules);
            Reset();
            if (replacement == null || replacement == original || ctrl || alt) {
                if (eligible && !rules.ContainsKey(original.Normalize())) {
                    if (rawInput != null) lookupStarts++;
                    var lookup = new Lookup { Word = original, Separator = c, Scope = current, Sequence = keySequence };
                    Interlocked.Exchange(ref pendingLookup, lookup);
                    dictionarySignal.Set();
                }
                return false;
            }
            if (rawInput != null) ruleHits++;
            if (!Replace(original.Length, replacement + c, current.Window)) return false;
            corrections++;
            undoFrom = original + c; undoTo = replacement + c;
            return true;
        }
        if (token.Length < 96) token.Append(c);
        else blocked = true;
        return false;
    }

    static void CheckDictionary() {
        try {
            using (var dictionary = new DiccionarioWindows()) {
                dictionaryStatus = dictionary.Language == null ? "Diccionario de Windows en español no disponible" :
                    "Diccionario de español activo (" + dictionary.Language + ")";
                while (running) {
                    dictionarySignal.WaitOne();
                    if (!running) break;
                    var lookup = Interlocked.Exchange(ref pendingLookup, null);
                    if (lookup == null || dictionary.Language == null) continue;
                    var options = dictionary.Suggestions(lookup.Word.ToLower(Spanish));
                    if (options.Length == 0 || !running) continue;
                    string replacement = ChooseCorrection(lookup.Word, options);
                    try {
                        dispatcher.BeginInvoke(new Action(delegate { ApplyLookup(lookup, options, replacement); }));
                    } catch (InvalidOperationException) { }
                }
            }
        } catch (Exception) {
            dictionaryStatus = "Diccionario de Windows en español no disponible";
        }
    }

    static string ChooseCorrection(string original, string[] options) {
        string exactAccent = null;
        string lower = original.ToLower(Spanish);
        foreach (string option in options) {
            if (!Word(option) || option.Equals(lower, StringComparison.OrdinalIgnoreCase) ||
                !DiccionarioWindows.WithoutAccents(option.ToLower(Spanish)).Equals(lower, StringComparison.Ordinal)) continue;
            if (exactAccent != null) return null;
            exactAccent = option;
        }
        string chosen = exactAccent ?? (options.Length == 1 && Word(options[0]) ? options[0] : null);
        if (chosen == null) return null;
        var single = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) { { original, chosen } };
        return Correction(original, single);
    }

    static void ApplyLookup(Lookup lookup, string[] options, string replacement) {
        if (paused || lookup.Sequence != keySequence || lookup.Scope.Generation != Volatile.Read(ref generation) ||
            GetForegroundWindow() != lookup.Scope.Window) { if (rawInput != null) lookupDiscarded++; return; }
        var current = whatsAppComposer ?? focus;
        if (lookup.Scope.Field == "prueba" && diagnosticInput != null && diagnosticInput.Focused)
            current = lookup.Scope;
        if (current == null || !current.Allowed || current.Field != lookup.Scope.Field ||
            !SameScope(lookup.Scope, current)) return;
        if (replacement == null || replacement == lookup.Word) {
            lastSuggestions = options;
            return;
        }
        if (Down(17) || Down(18) || Down(91) || Down(92)) return;
        string original = lookup.Word + lookup.Separator;
        string corrected = replacement + lookup.Separator;
        if (!Replace(original.Length, corrected, current.Window)) return;
        lastSuggestions = new string[0];
        corrections++;
        undoFrom = original;
        undoTo = corrected;
    }

    static string Translate(KeyData key, IntPtr window) {
        uint pid;
        uint thread = GetWindowThreadProcessId(window, out pid);
        var state = new byte[256];
        foreach (int vk in new[] { 16, 17, 18, 160, 161, 162, 163, 164, 165 })
            if (Down(vk)) state[vk] = 128;
        state[20] = (byte)(GetKeyState(20) & 1);
        state[144] = (byte)(GetKeyState(144) & 1);
        var chars = new StringBuilder(8);
        int count = ToUnicodeEx(key.Virtual, key.Scan, state, chars, chars.Capacity, 4, GetKeyboardLayout(thread));
        if (count < 0) { blocked = true; return ""; }
        return count == 0 ? "" : chars.ToString();
    }
    static bool Replace(int length, string text, IntPtr window) {
        if (GetForegroundWindow() != window) return false;
        var events = new List<Input>();
        for (int i = 0; i < length; i++) {
            events.Add(Event(8, 0, 0));
            events.Add(Event(8, 0, KeyUp));
        }
        foreach (char c in text) {
            events.Add(Event(0, c, Unicode));
            events.Add(Event(0, c, Unicode | KeyUp));
        }
        uint sent = SendInput((uint)events.Count, events.ToArray(), Marshal.SizeOf(typeof(Input)));
        if (rawInput != null) {
            if (sent == events.Count) lastOutput = "Windows aceptó el reemplazo";
            else {
                outputFailures++;
                lastOutput = "Windows aceptó " + sent + "/" + events.Count +
                    " eventos (código " + Marshal.GetLastWin32Error() + ")";
            }
        }
        return sent == events.Count;
    }
    static Input Event(ushort key, ushort scan, uint flags) {
        return new Input { Type = 1, Data = new InputUnion { Key = new KeyboardInput { Key = key, Scan = scan, Flags = flags, Extra = OwnInput } } };
    }

    static int SelfTest() {
        try {
            var map = ParseRules(DefaultRules.Split('\n'));
            if (!ComposerHit(new Rect { Right = 786, Bottom = 593 }, new Point(510, 553), 96) ||
                ComposerHit(new Rect { Right = 786, Bottom = 593 }, new Point(210, 553), 96) ||
                ComposerHit(new Rect { Right = 786, Bottom = 593 }, new Point(747, 553), 96) ||
                ChooseCorrection("matematicas", new[] {"matemáticas"}) != "matemáticas" ||
                ChooseCorrection("Perfeccion", new[] {"perfección", "perfecciona"}) != "Perfección" ||
                ChooseCorrection("necesida", new[] {"necesidad", "necesita"}) != null ||
                Correction("tambien", map) != "también" || Correction("GRASIAS", map) != "GRACIAS" ||
                Correction("Despues", map) != "Después" || Correction("si", map) != null ||
                Correction("@tambien", map) != null || Correction("x.tambien", map) != null ||
                Correction("gRaSias", map) != null || Correction("tambien", ParseRules(new[] {"tambien="})) != null ||
                Marshal.SizeOf(typeof(Input)) != (IntPtr.Size == 8 ? 40 : 28) ||
                !WhatsAppTitle("WhatsApp Beta") || WhatsAppTitle("Buscar") || !MessageField("Enviar mensaje a @usuario") || !MessageField("Message #general") || !MessageField("Escribir un mensaje") || MessageField("Buscar") ||
                !SameScope(new FocusSnapshot { Window = new IntPtr(1), Generation = 2 }, new FocusSnapshot { Window = new IntPtr(1), Generation = 2 }) ||
                SameScope(new FocusSnapshot { Window = new IntPtr(1), Generation = 2 }, new FocusSnapshot { Window = new IntPtr(1), Generation = 3 })) return 1;
            return 0;
        } catch { return 2; }
    }

    delegate IntPtr Hook(int code, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct KeyData { public uint Virtual, Scan, Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] struct Input { public uint Type; public InputUnion Data; }
    [StructLayout(LayoutKind.Explicit)] struct InputUnion {
        [FieldOffset(0)] public KeyboardInput Key;
        [FieldOffset(0)] public MouseInput Mouse;
    }
    [StructLayout(LayoutKind.Sequential)] struct KeyboardInput { public ushort Key, Scan; public uint Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] struct MouseInput { public int X, Y; public uint Data, Flags, Time; public IntPtr Extra; }
    [DllImport("user32", SetLastError=true)] static extern IntPtr SetWindowsHookEx(int id, Hook hook, IntPtr module, uint thread);
    [DllImport("user32")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
    [DllImport("kernel32", CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32")] static extern bool SetProcessDPIAware();
    [DllImport("user32")] static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int size);
    [DllImport("user32")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32")] static extern short GetKeyState(int vk);
    [DllImport("user32")] static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32", CharSet=CharSet.Unicode)] static extern int ToUnicodeEx(uint vk, uint scan, byte[] state, StringBuilder result, int size, uint flags, IntPtr layout);
    [DllImport("user32", SetLastError=true)] static extern uint SendInput(uint count, Input[] input, int size);
}















