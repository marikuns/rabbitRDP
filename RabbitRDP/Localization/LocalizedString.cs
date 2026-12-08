using System.ComponentModel;

namespace RabbitRDP.Localization;

/// <summary>
/// One localized text bound from XAML. Instances are weak-tracked so a language
/// change notifies every visible binding without touching window code.
/// </summary>
public sealed class LocalizedString : INotifyPropertyChanged
{
    private static readonly List<WeakReference<LocalizedString>> Instances = new();

    static LocalizedString()
    {
        Loc.LanguageChanged += RefreshAll;
    }

    private LocalizedString(string source) => Source = source;

    public string Source { get; }

    public string Value => Loc.T(Source);

    public event PropertyChangedEventHandler? PropertyChanged;

    public static LocalizedString For(string source)
    {
        var item = new LocalizedString(source);
        lock (Instances)
            Instances.Add(new WeakReference<LocalizedString>(item));
        return item;
    }

    private static void RefreshAll()
    {
        lock (Instances)
        {
            for (var i = Instances.Count - 1; i >= 0; i--)
            {
                if (!Instances[i].TryGetTarget(out var item))
                {
                    Instances.RemoveAt(i);
                    continue;
                }

                item.PropertyChanged?.Invoke(item, new PropertyChangedEventArgs(nameof(Value)));
            }
        }
    }
}
