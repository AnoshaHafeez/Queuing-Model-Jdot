using System.Windows;

namespace JSimulator.App.Converters;

/// <summary>
/// Freezable proxy allowing non-visual elements (such as DataGridColumn)
/// and isolated DataTemplates to bind directly to the parent ViewModel.
/// </summary>
public class BindingProxy : Freezable
{
    public static readonly DependencyProperty DataProperty =
        DependencyProperty.Register(nameof(Data), typeof(object), typeof(BindingProxy), new UIPropertyMetadata(null));

    public object Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    protected override Freezable CreateInstanceCore() => new BindingProxy();
}
