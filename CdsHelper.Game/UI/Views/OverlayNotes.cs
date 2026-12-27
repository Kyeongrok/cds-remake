namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 동영상이 도는 동안 <b>겹쳐 보기 쪽지</b>(함대 · 힌트 · 발견물 수 · 배 속도 · 기능·언어)를 걷어 둔다.
/// </summary>
/// <remarks>
/// 쪽지들은 도시 그림 창이나 함대 창에 딸린 제 창이라, 화면을 덮는 동영상 창(<see cref="MoviePlayer"/>)보다
/// 위에 뜰 수 있다 — 보고하며 동영상을 틀면 쪽지가 영상 위에 그대로 얹혀 보였다. 그래서 동영상을 트는 손이
/// <see cref="Hold"/> 로 잡아 두는 동안 쪽지들은 보여야 할 때도 감춰 두고, 놓으면 그때 보여야 할 것만 도로 낸다.
/// 잡아 둔 동안 글이 바뀌어도(<see cref="FleetLabelWindow.Set"/>) 보일지는 놓을 때 정해진다.
///
/// <b>다른 프로그램으로 넘어가 있는 동안에도 걷는다.</b> 쪽지는 초점을 안 받는 창이라, 알트탭으로 나가거나
/// 작업표시줄로 게임을 내리면 바탕화면에 쪽지만 남아 떠 있었고 돌아와서는 전체 화면 뒤에 묻혔다.
/// 게임 창이 다시 앞에 오면 도로 낸다 — 그때 다시 띄우므로 맨 위에 선다.
/// </remarks>
internal static class OverlayNotes
{
    private static int _held;

    /// <summary>이 앱의 창이 앞에 있는지 — 다른 프로그램으로 넘어가면 거짓이다.</summary>
    private static bool _front = true;

    static OverlayNotes()
    {
        if (System.Windows.Application.Current is not { } app) return;
        app.Activated += (_, _) => { _front = true; Changed?.Invoke(); };
        app.Deactivated += (_, _) => { _front = false; Changed?.Invoke(); };
    }

    /// <summary>게임 창이 작업표시줄로 접혀 있는지.</summary>
    private static bool _minimized;

    /// <summary>지금 걷어 두는 중인지 — 동영상이 돌거나 다른 프로그램이 앞에 있거나 게임 창이 접혀 있을 때다.</summary>
    /// <remarks>화면 밖 시험은 창이 앞에 올 일이 없으니 앞인지를 안 따진다.</remarks>
    public static bool Held => _held > 0 || (!_front && !CdsHelper.Support.Local.Helpers.OffscreenTest.Enabled) || _minimized;

    /// <summary>
    /// 게임 창이 접히고 펴지는 것을 따른다 — 접히면 쪽지를 걷고, 펴지면 보여야 할 것만 도로 낸다.
    /// </summary>
    /// <remarks>
    /// 작업표시줄 아이콘이나 제목 줄 _ 단추로 접으면 접힌 창이 그대로 활성 창으로 남아 앱의
    /// <c>Deactivated</c> 가 안 온다 — 쪽지가 바탕화면에 남아 있다가 어딘가를 눌러야 그제야 사라졌다.
    /// 쪽지는 도시 그림·함대 창에 딸린 창이라 게임 창이 접혀도 같이 접히지 않는다. 그래서 창 상태를 따로 본다.
    /// </remarks>
    public static void Follow(System.Windows.Window main)
    {
        void Sync()
        {
            bool minimized = main.WindowState == System.Windows.WindowState.Minimized;
            if (minimized == _minimized) return;
            _minimized = minimized;
            Changed?.Invoke();
        }
        main.StateChanged += (_, _) => Sync();
        main.Closed += (_, _) => { _minimized = false; };
        Sync();
    }

    /// <summary>
    /// 쪽지 자리를 화면 안으로 들인다 — 옮겨 둔 자리를 다음에 다시 쓰는데, 그새 창 크기나 모니터가 바뀌어
    /// 화면 밖으로 나가면 다시 끌어올 수가 없다.
    /// </summary>
    public static (double Left, double Top) OnScreen(double left, double top, double width, double height)
    {
        // 화면 밖 시험은 도시 창 곁에 그대로 둔다 — 들이면 사람 화면에 뜬다.
        if (CdsHelper.Support.Local.Helpers.OffscreenTest.Enabled) return (left, top);
        double minX = System.Windows.SystemParameters.VirtualScreenLeft, minY = System.Windows.SystemParameters.VirtualScreenTop;
        double maxX = minX + System.Windows.SystemParameters.VirtualScreenWidth - Math.Max(width, 40);
        double maxY = minY + System.Windows.SystemParameters.VirtualScreenHeight - Math.Max(height, 20);
        return (Math.Clamp(left, minX, Math.Max(minX, maxX)), Math.Clamp(top, minY, Math.Max(minY, maxY)));
    }

    /// <summary>
    /// 쪽지가 뒤의 클릭을 안 먹게 한다 — 맨 윗줄(제목)만 마우스를 받아 끌 수 있고, 나머지는 뒤 창이 받는다.
    /// 알림 · 물음 창이 떠 있는 동안에는 윗줄도 비킨다.
    /// </summary>
    /// <param name="head">위에서 잰 제목 줄 높이(WPF 단위).</param>
    public static void PassClicks(System.Windows.Window note, double head)
    {
        const int hitTest = 0x0084, transparent = -1;   // WM_NCHITTEST, HTTRANSPARENT — 같은 실의 아래 창으로 넘긴다
        note.SourceInitialized += (_, _) =>
        {
            var source = System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(note).Handle);
            source?.AddHook((IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (msg != hitTest) return IntPtr.Zero;
                int y = (short)((l.ToInt64() >> 16) & 0xFFFF);
                double scale = System.Windows.Media.VisualTreeHelper.GetDpi(note).DpiScaleY;
                if (!System.Windows.Interop.ComponentDispatcher.IsThreadModal && y - note.Top * scale <= head * scale) return IntPtr.Zero;
                handled = true;
                return new IntPtr(transparent);
            });
        };
    }

    /// <summary>잡거나 놓을 때 알린다 — 쪽지들이 제 보임을 다시 맞춘다.</summary>
    public static event Action? Changed;

    /// <summary>쪽지들을 걷는다. 돌려받은 것을 <c>Dispose</c> 하면 도로 낸다. 겹쳐 잡아도 된다.</summary>
    public static IDisposable Hold()
    {
        _held++;
        Changed?.Invoke();
        return new Release();
    }

    private sealed class Release : IDisposable
    {
        private bool _done;

        public void Dispose()
        {
            if (_done) return;
            _done = true;
            _held--;
            Changed?.Invoke();
        }
    }
}
