using System.Collections;
using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Resources;
using System.Windows.Data;

namespace BasaltRunner.Localization;

/// <summary>
/// Warstwowa lokalizacja UI: język wybierany w ustawieniach (PL/EN),
/// zapisywany w settings.json i stosowany natychmiast (bez restartu).
/// Domyślnie: język systemu Windows, jeśli jest wspierany, w przeciwnym razie polski.
/// </summary>
public static class Loc
{
    public static readonly string[] Supported = ["pl", "en"];

    // Nazwa zbioru zasobów musi odpowiadać nazwie zasobu w zbiorze głównym (g.resources).
    // Neutralny Strings.resx jest osadzany jako "BasaltRunner.Localization.Strings.resources"
    // (RootNamespace + ścieżka), a satellite (pl/en) mają jawne LogicalName
    // "Bazil-basalt-runer.BasaltRunner.Localization.Strings.{pl,en}.resources".
    // ResourceManager najpierw szuka zbioru w zbiorze głównym, więc base name musi
    // odpowiadać nazwie neutralnego zasobu — inaczej Loc.T rzuca
    // MissingManifestResourceException przy pierwszym tłumaczeniu.
    private static readonly ResourceManager Res = new("BasaltRunner.Localization.Strings", typeof(Loc).Assembly);

    private static string _lang = DetectDefault();

    public static string Lang
    {
        get => _lang;
        private set
        {
            if (_lang == value) return;
            _lang = value;
            CultureInfo.CurrentUICulture = new CultureInfo(value);
            Changed?.Invoke();
        }
    }

    /// <summary>Wywoływane po zmianie języka — ViewModel/y odświeżają komunikaty.</summary>
    public static event Action? Changed;

    private static string DetectDefault()
    {
        var ui = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
        if (!Supported.Contains(ui)) ui = "pl";
        CultureInfo.CurrentUICulture = new CultureInfo(ui);
        return ui;
    }

    /// <summary>Ustawia język (np. z ustawień); nieznane wartości są ignorowane.</summary>
    public static void Set(string? lang)
    {
        if (string.IsNullOrWhiteSpace(lang)) return;
        lang = lang.ToLowerInvariant();
        if (Supported.Contains(lang)) Lang = lang;
    }

    public static string T(string key) => Res.GetString(key, CultureInfo.CurrentUICulture) ?? key;

    /// <summary>Formatowany komunikat z klucza (argumenty jak w string.Format).</summary>
    public static string F(string key, params object?[] args) => string.Format(T(key), args);

    /// <summary>
    /// Czy klucz istnieje w bieżącej lokalizacji (dla testów spójności kluczy resx).
    /// ResourceManager.GetString zwraca null dla nieistniejących kluczy.
    /// </summary>
    public static bool HasKey(string key) => Res.GetString(key, CultureInfo.CurrentUICulture) is not null;

    /// <summary>Wszystkie klucze zdefiniowane w zbiorze neutralnym (Strings.resx).</summary>
    public static IEnumerable<string> AllKeys => Res.GetResourceSet(CultureInfo.InvariantCulture, createIfNotExists: false, tryParents: false)!
        .Cast<DictionaryEntry>()
        .Select(e => (string)e.Key);
}

/// <summary>Binding do tłumaczenia w XAML: {x:Static loc:TrKeyConverter.Instance} + ConverterParameter = klucz.</summary>
public sealed class TrKeyConverter : IValueConverter
{
    public static readonly TrKeyConverter Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var key = value as string ?? parameter as string;
        return key is null ? Binding.DoNothing : Loc.T(key);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// Formatowany binding: value = argument, ConverterParameter = klucz (opcjonalnie "Klucz|arg1|arg2").
/// {Binding EngineVersion, Converter={x:Static loc:TrFormatConverter.Instance}, ConverterParameter=EngineVersionFormat}
/// </summary>
public sealed class TrFormatConverter : IValueConverter
{
    public static readonly TrFormatConverter Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var spec = parameter as string ?? value as string;
        if (string.IsNullOrEmpty(spec)) return Binding.DoNothing;
        var parts = spec.Split('|');
        var args = parts.Skip(1).Cast<object>().ToList();
        if (value is not null && !ReferenceEquals(value, parameter)) args.Insert(0, value);
        return args.Count > 0 ? Loc.F(parts[0], args.ToArray()) : Loc.T(parts[0]);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}