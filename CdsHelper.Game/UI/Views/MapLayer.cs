using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 지도를 통째로 덮는 투명한 층(비 · 눈) — 지도 창에 딸린 창 하나를 지도의 <b>실픽셀 자리</b>에 그대로 맞춘다.
/// </summary>
/// <remarks>
/// WPF <see cref="Popup"/> 으로 두면 안 된다. 팝업은 제가 고른 모니터 안으로 자리와 크기를 밀어 넣는데, 모니터가 둘이면
/// 지도가 없는 모니터를 고를 수 있어 비가 딴 모니터에 내렸다(버그 리포트 #175 — 노트북에 모니터를 물린 PC).
/// <see cref="Window"/> 로도 두지 않는다 — <c>OwnedWindows</c> 에 끼면 사건 창으로 세어진다.
/// 클릭은 그대로 지도로 지나간다.
/// </remarks>
internal sealed class MapLayer(Visual content) : IDisposable
{
    private const int WsPopup = unchecked((int)0x80000000);
    private const int WsExTransparent = 0x20, WsExToolWindow = 0x80, WsExNoActivate = 0x08000000;
    private const uint SwpNoSize = 0x1, SwpNoZOrder = 0x4, SwpNoActivate = 0x10, SwpShowWindow = 0x40, SwpHideWindow = 0x80, SwpNoMove = 0x2;

    private HwndSource? _source;
    private bool _shown;

    /// <summary>층을 <paramref name="target"/> 자리에 띄우거나 옮긴다. 이미 그 자리면 아무것도 안 한다.</summary>
    public void Show(FrameworkElement target)
    {
        if (PresentationSource.FromVisual(target) is not HwndSource owner) { Hide(); return; }
        var a = target.PointToScreen(new Point(0, 0));
        var b = target.PointToScreen(new Point(target.ActualWidth, target.ActualHeight));
        int x = (int)Math.Round(a.X), y = (int)Math.Round(a.Y);
        int w = Math.Max(1, (int)Math.Round(b.X - a.X)), h = Math.Max(1, (int)Math.Round(b.Y - a.Y));

        if (_source == null)
        {
            _source = new HwndSource(new HwndSourceParameters("MapLayer")
            {
                ParentWindow = owner.Handle,
                WindowStyle = WsPopup,
                ExtendedWindowStyle = WsExTransparent | WsExToolWindow | WsExNoActivate,
                UsesPerPixelOpacity = true,
                PositionX = x, PositionY = y, Width = w, Height = h,
            });
            _source.CompositionTarget!.BackgroundColor = Colors.Transparent;
            _source.RootVisual = content;
        }

        if (_shown && GetWindowRect(_source.Handle, out var r)
            && r.Left == x && r.Top == y && r.Right - r.Left == w && r.Bottom - r.Top == h) return;
        SetWindowPos(_source.Handle, IntPtr.Zero, x, y, w, h, SwpNoZOrder | SwpNoActivate | SwpShowWindow);
        _shown = true;
    }

    public void Hide()
    {
        if (!_shown || _source == null) return;
        _shown = false;
        SetWindowPos(_source.Handle, IntPtr.Zero, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpHideWindow);
    }

    public void Dispose()
    {
        _source?.Dispose();
        _source = null;
        _shown = false;
    }

    /// <summary>
    /// 떠 있는 팝업이 <paramref name="target"/> 의 그 자리(WPF 단위)에 없으면 옮긴다 — 팝업이 딴 모니터로 밀려났을 때.
    /// </summary>
    public static void Pin(Popup popup, FrameworkElement target, double dx, double dy)
    {
        if (!popup.IsOpen || popup.Child == null || PresentationSource.FromVisual(target) == null
            || PresentationSource.FromVisual(popup.Child) is not HwndSource source) return;
        var at = target.PointToScreen(new Point(dx, dy));
        int x = (int)Math.Round(at.X), y = (int)Math.Round(at.Y);
        if (!GetWindowRect(source.Handle, out var r) || (Math.Abs(r.Left - x) <= 1 && Math.Abs(r.Top - y) <= 1)) return;
        SetWindowPos(source.Handle, IntPtr.Zero, x, y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect32 { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect32 rect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
