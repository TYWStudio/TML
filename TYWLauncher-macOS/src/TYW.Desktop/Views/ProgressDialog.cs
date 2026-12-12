using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using TYW.Desktop.Controls;

namespace TYW.Desktop.Views;

/// <summary>整合包导入 / Mod 安装等耗时任务用的轻量进度窗口。</summary>
public class ProgressDialog : Window
{
    private readonly ProgressBar _bar = new() { Height = 14, Minimum = 0, Maximum = 100, Value = 0 };
    private readonly TextBlock _label = new()
    {
        Text = "准备中……",
        FontSize = 12,
        FontFamily = Pcl.FontFamily,
        Foreground = Pcl.Res("ColorBrushGray2") as Avalonia.Media.IBrush,
        TextWrapping = Avalonia.Media.TextWrapping.Wrap
    };

    public ProgressDialog(string title)
    {
        Title = title;
        Width = 420;
        Height = 150;
        MinWidth = 360;
        MinHeight = 140;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Pcl.Res("ColorBrushWhite") as Avalonia.Media.IBrush;

        var stack = new StackPanel { Margin = new Avalonia.Thickness(20, 22, 20, 16), Spacing = 14 };
        stack.Children.Add(_label);
        stack.Children.Add(_bar);
        Content = stack;
    }

    /// <summary>从后台线程安全更新进度（0~1）。</summary>
    public void Set(double progress, string text)
    {
        Dispatcher.UIThread.Post(() =>
        {
            _bar.Value = System.Math.Max(0, System.Math.Min(1, progress)) * 100;
            if (!string.IsNullOrEmpty(text)) _label.Text = text;
        });
    }
}
