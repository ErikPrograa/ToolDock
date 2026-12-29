using System.Numerics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using ToolDock.Interop;
using ToolDock.Models;

namespace ToolDock.Services;

/// <summary>
/// Blur or acrylic behind the dock frame. It is a separate window placed right below the dock:
/// the dock is a per-pixel transparent window, larger than its frame, and cannot host the effect.
/// </summary>
internal sealed class DockBackdrop : IDisposable
{
    private const int WindowStylePopup = unchecked((int)0x80000000);
    private static readonly HashSet<DockBackgroundEffect> Unsupported = [];

    private readonly HwndSource _window;
    private readonly BackdropVisual _visual;

    public DockBackgroundEffect Effect { get; }

    private DockBackdrop(DockBackgroundEffect effect)
    {
        Effect = effect;
        _window = new HwndSource(new HwndSourceParameters("ToolDockBackdrop")
        {
            Width = 1,
            Height = 1,
            WindowStyle = WindowStylePopup,
            ExtendedWindowStyle = User32.WS_EX_TOOLWINDOW | User32.WS_EX_NOACTIVATE | User32.WS_EX_NOREDIRECTIONBITMAP
        });
        _window.CompositionTarget!.BackgroundColor = Colors.Transparent;
        try
        {
            _visual = new BackdropVisual(_window.Handle, effect == DockBackgroundEffect.Acrylic);
        }
        catch
        {
            _window.Dispose();
            throw;
        }
    }

    /// <summary>Returns null when the effect is off or Windows cannot draw it; the dock then keeps its plain color.</summary>
    public static DockBackdrop? TryCreate(DockBackgroundEffect effect)
    {
        if (effect == DockBackgroundEffect.None || Unsupported.Contains(effect))
        {
            return null;
        }

        try
        {
            return new DockBackdrop(effect);
        }
        catch
        {
            Unsupported.Add(effect);
            return null;
        }
    }

    /// <summary>
    /// Follows the dock. <paramref name="frame"/> can be partly outside <paramref name="visibleArea"/>
    /// while autohide slides it; only the part inside is shown, so it never reaches another monitor.
    /// </summary>
    public void Update(IntPtr dock, Rect frame, Rect visibleArea, CornerRadius radius, double scale)
    {
        var area = Rect.Intersect(frame, visibleArea);
        if (area.IsEmpty || area.Width < 1 || area.Height < 1)
        {
            Hide();
            return;
        }

        _visual.Update(
            new Vector2((float)(frame.X - area.X), (float)(frame.Y - area.Y)),
            new Vector2((float)frame.Width, (float)frame.Height),
            (float)(radius.TopLeft * scale),
            (float)(radius.TopRight * scale),
            (float)(radius.BottomRight * scale),
            (float)(radius.BottomLeft * scale));

        // Joining or leaving the topmost band is a separate step: inserting after the dock keeps the current one.
        var dockIsTopmost = User32.IsTopmost(dock);
        if (User32.IsTopmost(_window.Handle) != dockIsTopmost)
        {
            User32.SetWindowPos(
                _window.Handle,
                dockIsTopmost ? User32.HWND_TOPMOST : User32.HWND_NOTOPMOST,
                0, 0, 0, 0,
                User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
        }

        User32.SetWindowPos(
            _window.Handle,
            dock,
            (int)Math.Round(area.X),
            (int)Math.Round(area.Y),
            (int)Math.Round(area.Width),
            (int)Math.Round(area.Height),
            User32.SWP_NOACTIVATE | User32.SWP_SHOWWINDOW);
    }

    public void Hide() => User32.ShowWindow(_window.Handle, User32.SW_HIDE);

    public void Dispose()
    {
        _visual.Dispose();
        _window.Dispose();
    }
}
