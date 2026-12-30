using CommunityToolkit.Mvvm.ComponentModel;

namespace BasaltRunner.ViewModels;

/// <summary>Pozycja listy ustawień modelu w edytorze. Klucz mapuje na właściwość ModelEntry.</summary>
public partial class SettingRow : ObservableObject
{
    public string Key { get; init; } = "";
    public string Label { get; init; } = "";
    public string Description { get; init; } = "";
    public string Group { get; init; } = "";

    /// <summary>Typ: text | combo | slider | readonly</summary>
    public string Kind { get; init; } = "text";

    public bool IsEditable => Kind != "readonly";

    /// <summary>False gdy model nie obsługuje tej opcji (wiersz wygaszony).</summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>Notatka wyświetlana przy wygaszonej opcji (np. "model nie obsługuje tej opcji").</summary>
    public string? DisabledNote { get; set; }

    public string[] Options { get; init; } = [];

    /// <summary>Etykiety wyświetlane dla opcji (równolegle do Options); puste = pokaż wartość.</summary>
    public string[] OptionLabels { get; init; } = [];

    public double Min { get; init; }
    public double Max { get; init; }
    public double Step { get; init; } = 1;

    [ObservableProperty] private string _textValue = "";
    [ObservableProperty] private string _comboValue = "";
    [ObservableProperty] private double _sliderValue;

    /// <summary>Czy użytkownik faktycznie zmienił suwak (puste = wartość silnika, nie nadpisuj).</summary>
    [ObservableProperty] private bool _isDirty;

    /// <summary>True gdy suwak nie ma ustawionej wartości (pusta przy ładowaniu) — wartość silnika.</summary>
    [ObservableProperty] private bool _isUnset;

    /// <summary>Chroni przed oznaczaniem IsDirty podczas inicjalnego ustawiania wartości w Load().</summary>
    private bool _loading;

    partial void OnSliderValueChanged(double value)
    {
        if (!_loading) IsDirty = true;
    }

    /// <summary>Wyświetlana etykieta wybranej opcji combo (mapuje na ComboValue).</summary>
    [ObservableProperty] private string _comboLabel = "";

    partial void OnComboValueChanged(string value)
    {
        var idx = Array.IndexOf(Options, value);
        ComboLabel = idx >= 0 && idx < OptionLabels.Length ? OptionLabels[idx] : value;
    }

    /// <summary>Wywoływane z SelectionChanged w XAML — ustawia wartość z etykiety.</summary>
    public void SelectByLabel(string label)
    {
        var idx = Array.IndexOf(OptionLabels, label);
        if (idx >= 0 && idx < Options.Length) ComboValue = Options[idx];
    }

    /// <summary>
    /// Formatuje wartość suwaka z precyzją wynikającą z kroku (Step &lt; 1 → miejsca dziesiętne).
    /// Zawsze InvariantCulture i bez separatorów tysięcy — wartość trafia do parsowania
    /// w ModelSettings.Apply, które nie akceptuje separatorów grupowania.
    /// </summary>
    private string FormatSlider(double v) =>
        Step >= 1
            ? ((long)Math.Round(v, MidpointRounding.AwayFromZero)).ToString(System.Globalization.CultureInfo.InvariantCulture)
            : v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    public string ValueText => Kind switch
    {
        "combo" => ComboValue,
        "slider" => FormatSlider(SliderValue),
        _ => TextValue,
    };

    public void Load(string? value)
    {
        _loading = true;
        try
        {
            switch (Kind)
            {
                case "combo":
                    ComboValue = value ?? "";
                    break;
                case "slider":
                    if (double.TryParse(value, System.Globalization.NumberStyles.Any,
                        System.Globalization.CultureInfo.InvariantCulture, out var d))
                    {
                        SliderValue = Math.Clamp(d, Min, Max);
                        IsUnset = false;
                    }
                    else
                    {
                        SliderValue = Min;
                        IsUnset = true;
                    }
                    break;
                default:
                    TextValue = value ?? "";
                    break;
            }
        }
        finally
        {
            _loading = false;
        }
    }

    public string Current => Kind switch
    {
        "combo" => ComboValue,
        "slider" => FormatSlider(SliderValue),
        _ => TextValue,
    };
}



