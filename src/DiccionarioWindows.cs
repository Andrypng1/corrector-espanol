using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

sealed class DiccionarioWindows : IDisposable {
    [ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Factory {
        IEnumString Languages();
        [return: MarshalAs(UnmanagedType.Bool)]
        bool Supports([MarshalAs(UnmanagedType.LPWStr)] string language);
        Checker Create([MarshalAs(UnmanagedType.LPWStr)] string language);
    }

    [ComImport, Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Checker {
        [return: MarshalAs(UnmanagedType.LPWStr)]
        string Language();
        Errors Check([MarshalAs(UnmanagedType.LPWStr)] string text);
        [PreserveSig]
        int Suggest([MarshalAs(UnmanagedType.LPWStr)] string word, out IEnumString suggestions);
    }

    [ComImport, Guid("803E3BD4-2828-4410-8290-418D1D73C762"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Errors {
        [PreserveSig]
        int Next([MarshalAs(UnmanagedType.Interface)] out object error);
    }

    Checker checker;
    public string Language { get; private set; }

    public DiccionarioWindows() {
        Factory factory = null;
        IEnumString languages = null;
        try {
            factory = (Factory)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC")));
            var preferred = new List<string>();
            string ui = CultureInfo.CurrentUICulture.Name;
            if (ui.StartsWith("es-", StringComparison.OrdinalIgnoreCase)) preferred.Add(ui);
            preferred.AddRange(new[] { "es-DO", "es-419", "es-MX", "es-ES", "es-US" });
            languages = factory.Languages();
            var buffer = new string[1];
            while (languages.Next(1, buffer, IntPtr.Zero) == 0)
                if (buffer[0].StartsWith("es-", StringComparison.OrdinalIgnoreCase)) preferred.Add(buffer[0]);
            foreach (string language in preferred) {
                if (!factory.Supports(language)) continue;
                checker = factory.Create(language);
                Language = language;
                break;
            }
        } catch (COMException) {
            Dispose();
        } finally {
            if (languages != null) Marshal.ReleaseComObject(languages);
            if (factory != null) Marshal.ReleaseComObject(factory);
        }
    }

    public string[] Suggestions(string word) {
        if (checker == null) return new string[0];
        IEnumString items = null;
        Errors errors = null;
        object error = null;
        try {
            errors = checker.Check(word);
            if (errors == null || errors.Next(out error) != 0 || error == null) return new string[0];
            int result = checker.Suggest(word, out items);
            if (result != 0 || items == null) return new string[0];
            var suggestions = new List<string>();
            var buffer = new string[1];
            while (suggestions.Count < 8 && items.Next(1, buffer, IntPtr.Zero) == 0) {
                string candidate = buffer[0];
                if (string.Equals(word, candidate, StringComparison.OrdinalIgnoreCase)) return new string[0];
                if (!suggestions.Contains(candidate)) suggestions.Add(candidate);
            }
            return suggestions.ToArray();
        } catch (COMException) {
            return new string[0];
        } finally {
            if (error != null) Marshal.ReleaseComObject(error);
            if (errors != null) Marshal.ReleaseComObject(errors);
            if (items != null) Marshal.ReleaseComObject(items);
        }
    }

    public static string WithoutAccents(string word) {
        var text = new StringBuilder();
        foreach (char c in word.Normalize(NormalizationForm.FormD)) {
            if (c != '\u0301' && c != '\u0308') text.Append(c);
        }
        return text.ToString().Normalize();
    }

    public void Dispose() {
        if (checker != null) Marshal.ReleaseComObject(checker);
        checker = null;
    }
}

