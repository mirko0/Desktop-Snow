using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace DesktopSnow;

/// <summary>
/// Meni koji se spusti kad miš malo zastane na sredini gornje ivice ekrana.
/// Poseban mali prozor: samo on prima klikove, prozor sa snegom ostaje providan za miš.
/// </summary>
internal sealed class TopMenu : Window
{
    private static readonly Brush PanelBack = Freeze(new SolidColorBrush(Color.FromArgb(235, 16, 36, 62)));
    private static readonly Brush PanelEdge = Freeze(new SolidColorBrush(Color.FromArgb(255, 120, 170, 225)));
    private static readonly Brush ButtonBack = Freeze(new SolidColorBrush(Color.FromArgb(255, 38, 72, 112)));
    private static readonly Brush ButtonHover = Freeze(new SolidColorBrush(Color.FromArgb(255, 58, 102, 152)));
    private static readonly Brush ButtonOn = Freeze(new SolidColorBrush(Color.FromArgb(255, 46, 140, 90)));
    private static readonly Brush ExitBack = Freeze(new SolidColorBrush(Color.FromArgb(255, 150, 45, 50)));
    private static readonly Brush Muted = Freeze(new SolidColorBrush(Color.FromArgb(255, 170, 195, 225)));

    private readonly SnowController controller;
    private readonly ToggleButton enabledBtn, gameBtn, plowsBtn, statsBtn, fastBtn;
    private readonly ToggleButton slaboBtn, srednjeBtn, mecavaBtn;
    private IntPtr hwnd;
    private bool syncing;

    public TopMenu(SnowController controller)
    {
        this.controller = controller;

        Title = "Sneg na desktopu – meni";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -10000; Top = -10000;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;

        var panel = new StackPanel { Margin = new Thickness(12, 10, 12, 12) };

        panel.Children.Add(new TextBlock
        {
            Text = "❄  Sneg na desktopu",
            Foreground = Brushes.White,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 8),
        });

        enabledBtn = Toggle("Sneg (Ctrl+Alt+S)", () => controller.ToggleEnabled());
        gameBtn = Toggle("Igra (Ctrl+Alt+G)", () => controller.ToggleGameMode());
        panel.Children.Add(Row(enabledBtn, gameBtn));

        slaboBtn = Toggle("Slabo", () => controller.SetIntensity(Intensity.Slabo));
        srednjeBtn = Toggle("Srednje", () => controller.SetIntensity(Intensity.Srednje));
        mecavaBtn = Toggle("Mećava", () => controller.SetIntensity(Intensity.Mecava));
        panel.Children.Add(Label("Jačina snega"));
        panel.Children.Add(Row(slaboBtn, srednjeBtn, mecavaBtn));

        panel.Children.Add(Label("Čistači snega"));
        var pull = Action("🚚 Izvuci kamion", null);
        pull.ToolTip = "Pritisni i prevuci kamion gde hoćeš, pa pusti";
        // Na pritisak (ne na klik) kamion odmah "izađe" i prati miš dok držiš dugme.
        pull.PreviewMouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            controller.PullOutPlow();
        };
        plowsBtn = Toggle("Sami dolaze", () => controller.TogglePlows());
        panel.Children.Add(Row(pull, plowsBtn));
        panel.Children.Add(Row(
            Action("Pošalji čistače", () => controller.SendPlows()),
            Action("Ukloni kamione", () => controller.RemovePlows())));

        panel.Children.Add(Label("Ostalo"));
        panel.Children.Add(Row(
            Action("Otresi sneg", () => controller.ShakeOff()),
            statsBtn = Toggle("FPS i CPU", () => controller.ToggleStats())));
        fastBtn = Toggle("Brzo crtanje (probno)", () => controller.ToggleFastRender());
        var exit = Action("Izlaz", () => controller.Exit());
        exit.Background = ExitBack;
        panel.Children.Add(Row(fastBtn, exit));

        panel.Children.Add(new TextBlock
        {
            Text = "Kamion koji vozi možeš da uhvatiš mišem i prevučeš.",
            Foreground = Muted,
            FontSize = 11.5,
            Margin = new Thickness(0, 8, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
        });

        Content = new Border
        {
            Background = PanelBack,
            BorderBrush = PanelEdge,
            BorderThickness = new Thickness(1, 0, 1, 1),
            CornerRadius = new CornerRadius(0, 0, 12, 12),
            Child = panel,
            Width = 330,
        };

        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle;
            long ex = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE);
            // Klik u meni ne krade fokus od prozora u kom radiš i meni nije u Alt+Tab.
            Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
        };
    }

    /// <summary>Pravougaonik menija u fizičkim pikselima.</summary>
    public Native.RECT ScreenRect
    {
        get
        {
            if (hwnd == IntPtr.Zero || !IsVisible) return default;
            Native.GetWindowRect(hwnd, out var r);
            return r;
        }
    }

    public void ShowAt(Native.RECT monitor)
    {
        Refresh();
        if (!IsVisible) Show();
        UpdateLayout();
        Place(monitor);
        // Ako je monitor sa drugim DPI-jem, WPF promeni veličinu tek posle pomeranja; namesti ponovo.
        Dispatcher.BeginInvoke(() => Place(monitor));
    }

    private void Place(Native.RECT monitor)
    {
        if (hwnd == IntPtr.Zero) return;
        Native.GetWindowRect(hwnd, out var r);
        int x = monitor.Left + (monitor.Width - r.Width) / 2;
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, monitor.Top, 0, 0,
            Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
    }

    public void Raise()
    {
        if (hwnd == IntPtr.Zero || !IsVisible) return;
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
    }

    public void Refresh()
    {
        var s = controller.Settings;
        syncing = true;
        enabledBtn.IsChecked = s.Enabled;
        gameBtn.IsChecked = controller.GameMode;
        slaboBtn.IsChecked = s.Intensity == Intensity.Slabo;
        srednjeBtn.IsChecked = s.Intensity == Intensity.Srednje;
        mecavaBtn.IsChecked = s.Intensity == Intensity.Mecava;
        plowsBtn.IsChecked = s.Plows;
        statsBtn.IsChecked = s.ShowStats;
        fastBtn.IsChecked = s.FastRender;
        syncing = false;
    }

    // ---- Izgled dugmića ----------------------------------------------------------------

    private ToggleButton Toggle(string text, Action onClick)
    {
        var b = new ToggleButton();
        StyleButton(b, text);
        b.Click += (_, _) =>
        {
            if (syncing) return;
            onClick();
            Refresh(); // stanje dugmeta uvek prati stvarno podešavanje
        };
        return b;
    }

    private Button Action(string text, Action? onClick)
    {
        var b = new Button();
        StyleButton(b, text);
        if (onClick != null) b.Click += (_, _) => { onClick(); Refresh(); };
        return b;
    }

    private static void StyleButton(ButtonBase b, string text)
    {
        b.Content = text;
        b.Foreground = Brushes.White;
        b.Background = ButtonBack;
        b.BorderThickness = new Thickness(0);
        b.Padding = new Thickness(8, 6, 8, 6);
        b.Margin = new Thickness(3);
        b.Cursor = Cursors.Hand;
        b.Focusable = false;
        b.Template = ButtonTemplate(b is ToggleButton);
    }

    /// <summary>Jednostavan ravni izgled: zaobljen pravougaonik, svetliji pod mišem, zelen kad je uključen.</summary>
    private static ControlTemplate ButtonTemplate(bool toggle)
    {
        var border = new FrameworkElementFactory(typeof(Border), "bd");
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background")
        {
            RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent,
        });
        border.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding")
        {
            RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent,
        });
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(content);

        var t = new ControlTemplate(toggle ? typeof(ToggleButton) : typeof(Button)) { VisualTree = border };
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, ButtonHover, "bd"));
        t.Triggers.Add(hover);
        if (toggle)
        {
            var on = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
            on.Setters.Add(new Setter(Border.BackgroundProperty, ButtonOn, "bd"));
            t.Triggers.Add(on);
        }
        return t;
    }

    private static UniformGrid Row(params UIElement[] items)
    {
        var g = new UniformGrid { Rows = 1 };
        foreach (var i in items) g.Children.Add(i);
        return g;
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        Foreground = Muted,
        FontSize = 11.5,
        Margin = new Thickness(4, 8, 0, 1),
    };

    private static Brush Freeze(Brush b)
    {
        b.Freeze();
        return b;
    }
}
