using System;
using System.Windows.Markup;

namespace Wel3aTweaker.Core
{
    /// <summary>
    /// Two-language strings. Every user-facing text is written as L.T("عربي", "English"),
    /// so the Arabic and English versions live side by side. Switching language restarts the window.
    /// </summary>
    public static class L
    {
        public static bool En { get; } = Settings.Get("lang") == "en";

        public static string T(string ar, string en) => En ? en : ar;

        public static void SetEnglish(bool en) => Settings.Set("lang", en ? "en" : "ar");

        /// <summary>
        /// Keeps a Latin name like "Google Updater (x64)" or "Henry++" in order inside the Arabic (RTL) layout,
        /// where trailing brackets/symbols would otherwise jump to the wrong side.
        /// </summary>
        public static string Ltr(string s)
        {
            if (En || string.IsNullOrEmpty(s)) return s;
            foreach (var ch in s) if (ch >= '؀' && ch <= 'ۿ') return s; // has Arabic: leave it
            return "‎" + s + "‎";
        }
    }
}

namespace Wel3aTweaker
{
    /// <summary>XAML: Text="{Binding Name, Converter={StaticResource Ltr}}"</summary>
    public class LtrConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
            value is string s ? Core.L.Ltr(s) : value;

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => value;
    }
}

namespace Wel3aTweaker
{
    /// <summary>XAML: Text="{l:Tr Ar='نظرة عامة', En='Overview'}"</summary>
    [MarkupExtensionReturnType(typeof(string))]
    public class TrExtension : MarkupExtension
    {
        public TrExtension() { }
        public TrExtension(string ar) { Ar = ar; }

        public string Ar { get; set; }
        public string En { get; set; }

        public override object ProvideValue(IServiceProvider serviceProvider) => Core.L.T(Ar, En ?? Ar);
    }
}
