using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Nexonic.App;

/// <summary>
/// The logo in About: it pops in, floats, breathes a soft glow, catches a light sweep every few seconds, leans towards
/// the pointer and spins with a ripple when clicked.
/// </summary>
sealed class AnimatedLogo : Grid
{
    readonly ScaleTransform scale = new(0.6, 0.6), spinScale = new(1, 1), glowScale = new(1, 1), rippleScale = new(0.9, 0.9);
    readonly SkewTransform skew = new();
    readonly TranslateTransform move = new(), sweepMove = new();
    readonly Grid holder;
    readonly Ellipse ripple;
    readonly DropShadowEffect shadow = new() { Color = Color.FromRgb(0x80, 0x40, 0xC0), Opacity = 0.25, BlurRadius = 12, OffsetX = 0, OffsetY = 4 };
    readonly DispatcherTimer timer;
    readonly double logo;
    readonly DateTime start = DateTime.UtcNow;
    DateTime last = DateTime.UtcNow;
    double tiltX, tiltY, targetX, targetY, hover, hoverTarget, appear, spin, spinTarget, press, pressTarget, rippleT = 1;

    public AnimatedLogo(Bitmap icon, double size = 132, double logo = 96)
    {
        this.logo = logo;
        Width = size; Height = size;
        Background = Brushes.Transparent;
        Cursor = new Cursor(StandardCursorType.Hand);
        Margin = new Thickness(0, 0, 0, 6);
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center;
        AutomationProperties.SetName(this, "Nexonic Download Manager");

        var glow = new Ellipse
        {
            Width = size, Height = size, IsHitTestVisible = false,
            Fill = new RadialGradientBrush
            {
                GradientStops = new GradientStops
                {
                    new GradientStop(Color.FromArgb(115, 89, 115, 255), 0),
                    new GradientStop(Color.FromArgb(38, 191, 77, 255), 0.6),
                    new GradientStop(Colors.Transparent, 1),
                },
            },
            RenderTransformOrigin = RelativePoint.Center, RenderTransform = glowScale,
            Effect = new BlurEffect { Radius = 6 },
        };
        ripple = new Ellipse
        {
            Width = logo, Height = logo, StrokeThickness = 3, Opacity = 0, IsHitTestVisible = false,
            Stroke = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
                GradientStops = new GradientStops { new GradientStop(Color.FromRgb(0x3B, 0x82, 0xF6), 0), new GradientStop(Color.FromRgb(0xA8, 0x55, 0xF7), 1) },
            },
            RenderTransformOrigin = RelativePoint.Center, RenderTransform = rippleScale,
        };
        var image = new Image { Source = icon, Width = logo, Height = logo };
        RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
        // The light sweep, masked by the icon so it only shines on the logo itself.
        var sweep = new Rectangle
        {
            Width = logo, Height = logo, IsHitTestVisible = false,
            Fill = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0.35, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0.65, RelativeUnit.Relative),
                Transform = sweepMove,
                GradientStops = new GradientStops
                {
                    new GradientStop(Colors.Transparent, 0.38),
                    new GradientStop(Color.FromArgb(95, 255, 255, 255), 0.5),
                    new GradientStop(Colors.Transparent, 0.62),
                },
            },
            OpacityMask = new ImageBrush { Source = icon, Stretch = Stretch.Fill },
        };
        var transforms = new TransformGroup();
        transforms.Children.Add(skew);
        transforms.Children.Add(spinScale);
        transforms.Children.Add(scale);
        transforms.Children.Add(move);
        holder = new Grid
        {
            Width = logo, Height = logo, RenderTransformOrigin = RelativePoint.Center, Effect = shadow, Opacity = 0,
            RenderTransform = transforms,
        };
        holder.Children.Add(image);
        holder.Children.Add(sweep);
        Children.Add(glow);
        Children.Add(ripple);
        Children.Add(holder);

        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => Tick());
        AttachedToVisualTree += (_, _) => { last = DateTime.UtcNow; timer.Start(); };
        DetachedFromVisualTree += (_, _) => timer.Stop();
        PointerMoved += (_, e) =>
        {
            var p = e.GetPosition(this);
            targetX = Math.Clamp(p.X / Width - 0.5, -0.5, 0.5);
            targetY = Math.Clamp(p.Y / Height - 0.5, -0.5, 0.5);
            hoverTarget = 1;
        };
        PointerExited += (_, _) => { targetX = targetY = 0; hoverTarget = 0; pressTarget = 0; };
        PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            pressTarget = 1;
            e.Handled = true;
        };
        PointerReleased += (_, e) =>
        {
            if (pressTarget == 0) return;
            pressTarget = 0;
            spinTarget += 360;
            rippleT = 0;
            e.Handled = true;
        };
    }

    static double Approach(double value, double target, double rate, double dt) => value + (target - value) * (1 - Math.Exp(-rate * dt));

    // Ease-out with a little overshoot, so the logo pops in.
    static double Pop(double a) { var x = a - 1; return 1 + 2.7 * x * x * x + 1.7 * x * x; }

    void Tick()
    {
        var now = DateTime.UtcNow;
        var dt = Math.Min((now - last).TotalSeconds, 0.1);
        last = now;
        var t = (now - start).TotalSeconds;

        appear = Approach(appear, 1, 5, dt);
        tiltX = Approach(tiltX, targetX, 12, dt);
        tiltY = Approach(tiltY, targetY, 12, dt);
        hover = Approach(hover, hoverTarget, 10, dt);
        press = Approach(press, pressTarget, 25, dt);
        spin = Approach(spin, spinTarget, 4.5, dt);
        rippleT = Approach(rippleT, 1, 3.5, dt);

        var s = (0.6 + 0.4 * Pop(appear)) * (1 - 0.08 * press) * (1 + 0.05 * hover);
        scale.ScaleX = scale.ScaleY = s;
        holder.Opacity = Math.Min(1, appear * 1.4);
        // A turn around the vertical axis, drawn as a horizontal squeeze; the lean towards the pointer as a slight skew.
        spinScale.ScaleX = Math.Cos(spin * Math.PI / 180) * (1 - Math.Abs(tiltX) * 0.12);
        spinScale.ScaleY = 1 - Math.Abs(tiltY) * 0.12;
        skew.AngleY = tiltX * 10;
        skew.AngleX = -tiltY * 10;
        move.Y = Math.Sin(t * 1.6) * 4;
        glowScale.ScaleX = glowScale.ScaleY = 1 + 0.06 * Math.Sin(t * 1.1) + 0.08 * hover;
        sweepMove.X = (t % 4.5 / 4.5 * 2.4 - 1.2) * logo;
        shadow.Opacity = 0.25 + 0.2 * hover;
        shadow.BlurRadius = 12 + 8 * hover;
        rippleScale.ScaleX = rippleScale.ScaleY = 0.9 + 0.55 * rippleT;
        ripple.Opacity = 0.9 * (1 - rippleT);
    }
}
