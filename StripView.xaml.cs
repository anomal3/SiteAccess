using System.Collections;
using System.Windows;
using System.Windows.Controls;

namespace SiteWidget;

public partial class StripView : UserControl
{
    private WrapPanel? _panel;
    private int _rows = 2;
    private double _itemHeight = 16;

    public StripView() => InitializeComponent();

    public IEnumerable? ItemsSource
    {
        get => Items.ItemsSource;
        set => Items.ItemsSource = value;
    }

    private void OnPanelInitialized(object? sender, EventArgs e)
    {
        _panel = (WrapPanel)sender!;
        ApplyPanel();
    }

    private void ApplyPanel()
    {
        if (_panel == null) return;
        _panel.ItemHeight = _itemHeight;
        _panel.Height = _itemHeight * _rows;
    }

    /// <summary>Раскладывает цели в 1–3 строки, подбирает шрифт под высоту панели задач и возвращает нужный размер.</summary>
    public Size Apply(int rows)
    {
        _rows = Math.Clamp(rows, 1, 3);

        // чем больше строк, тем мельче шрифт, чтобы 3 строки влезли в 48 px панели
        FontSize = _rows switch { 1 => 12, 2 => 11, _ => 10 };
        _itemHeight = Math.Ceiling(FontSize * 1.35);
        Root.Padding = new Thickness(8, 2, 8, 2);

        ApplyPanel();
        Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return DesiredSize;
    }
}
