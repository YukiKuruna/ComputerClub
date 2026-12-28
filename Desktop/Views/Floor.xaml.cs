using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Desktop.Views;

public partial class Floor : UserControl
{
    Point origin;
    public Floor() => InitializeComponent();

    void Zoom(double factor, Point? at = null)
    {
        double old = Scale.ScaleX;
        double scale = Math.Clamp(old * factor, 1, 6);
        var center = new Point(Viewport.ActualWidth / 2, Viewport.ActualHeight / 2);
        var delta = at.GetValueOrDefault(center) - center;
        Scale.ScaleX = Scale.ScaleY = scale;
        Move(delta.X + (Offset.X - delta.X) * scale / old, delta.Y + (Offset.Y - delta.Y) * scale / old);
    }

    void Move(double x, double y)
    {
        double limit = (Scale.ScaleX - 1) / 2;
        Offset.X = Math.Clamp(x, -Viewport.ActualWidth * limit, Viewport.ActualWidth * limit);
        Offset.Y = Math.Clamp(y, -Viewport.ActualHeight * limit, Viewport.ActualHeight * limit);
    }

    void Wheel(object sender, MouseWheelEventArgs e)
    {
        double zoomFactor = 0.8;

        if (e.Delta > 0)
        {
            zoomFactor = 1.25;
        }

        Zoom(zoomFactor, e.GetPosition(Viewport));
        e.Handled = true;
    }

    void ZoomIn(object sender, RoutedEventArgs e) => Zoom(1.25);
    void ZoomOut(object sender, RoutedEventArgs e) => Zoom(.8);
    void Reset(object sender, RoutedEventArgs e) => Zoom(0);

    void BeginPan(object sender, MouseButtonEventArgs e)
    {
        if (Scale.ScaleX <= 1)
        {
            return;
        }

        origin = e.GetPosition(Viewport);
        Viewport.CaptureMouse();
    }

    void Pan(object sender, MouseEventArgs e)
    {
        if (!Viewport.IsMouseCaptured)
        {
            return;
        }

        var point = e.GetPosition(Viewport);
        Move(Offset.X + point.X - origin.X, Offset.Y + point.Y - origin.Y);
        origin = point;
    }

    void EndPan(object sender, MouseButtonEventArgs e) => Viewport.ReleaseMouseCapture();
}
