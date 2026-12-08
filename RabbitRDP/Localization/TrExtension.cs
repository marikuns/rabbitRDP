using Avalonia.Data;
using Avalonia.Markup.Xaml;

namespace RabbitRDP.Localization;

/// <summary>
/// XAML helper: <c>Text="{loc:Tr 'Сохранить'}"</c>. Returns a binding so the text
/// follows language changes while the window stays open.
/// </summary>
public sealed class TrExtension : MarkupExtension
{
    public TrExtension()
    {
    }

    public TrExtension(string text) => Text = text;

    public string Text { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new Binding(nameof(LocalizedString.Value))
        {
            Source = LocalizedString.For(Text),
            Mode = BindingMode.OneWay,
        };
}
