using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CdsHelper.Game.Local.Helpers;
using CdsHelper.Game.UI.Views;

namespace CdsHelper.Game.Engine.Menu;

/// <summary>메뉴 줄 하나.</summary>
/// <param name="Text">줄에 적히는 글.</param>
/// <param name="Run">누르면 할 일. null 이면 흐리고 안 눌린다 — 아직 손이 안 달린 줄이 그렇다.</param>
/// <param name="Style">
/// 띠 무늬. 안 주면 자리가 정한다 — <b>마지막 줄만</b> 회녹색이고 나머지는 베이지다.
/// </param>
/// <param name="Dim">
/// 참이면 <b>죽은 줄</b>로 낸다 — 띠는 그대로고 글씨만 회색으로 찍히며 손을 안 받는다.
/// 아직 안 옮긴 자리를 목록에서 빼지 않고 그대로 두되 못 고르게 할 때 쓴다.
/// </param>
/// <param name="Grey">참이면 글씨만 회색이고 <b>눌리기는 한다</b> — 조건이 안 된 줄을 흐리게 보이되 누르면 까닭을 듣게 할 때 쓴다.</param>
/// <param name="Picture">줄 왼쪽에 세울 그림 — 선물 고르기의 아이템 그림이 이것이다(요청). null 이면 글만 선다.</param>
internal sealed record GameMenuRow(string Text, Action? Run = null, BandStyle? Style = null,
                                   bool Dim = false, bool Grey = false, System.Windows.Media.ImageSource? Picture = null);

/// <summary>
/// 차림표 줄 뒤로 글쇠 초점이 이어지는 것들 — 시설 화면의 <b>사진 속 사람들</b>이 이것이다.
/// </summary>
/// <remarks>
/// 원본 시설 화면은 차림표 줄과 사람이 <b>고리 하나</b>로 이어진다(<c>0x00469CF0</c> · <c>0x004A2320</c>).
/// 마지막 줄에서 「다음」이면 첫 사람으로, 마지막 사람에서 「다음」이면 첫 줄로 간다. 초점은 늘 하나다.
/// </remarks>
internal interface IMenuRing
{
    /// <summary>지금 이쪽이 초점을 쥐고 있는가.</summary>
    bool Active { get; }

    /// <summary>차림표에서 넘어온다 — 「다음」(+1)이면 첫 것, 「앞」(−1)이면 마지막 것. 설 것이 없으면 false.</summary>
    bool Enter(int way);

    /// <summary>옆으로 옮긴다. 끝을 넘어 차림표로 돌아가야 하면 false.</summary>
    bool Move(int way);

    /// <summary>초점 간 것을 누른다(Enter · Space).</summary>
    void Run();

    /// <summary>초점을 내려놓는다.</summary>
    void Clear();
}

/// <summary>
/// 게임 명령 창 하나 — 제목 줄과 단추들을 세로로 쌓고 상자로 두른다.
/// </summary>
/// <remarks>
/// 창은 <b>단추 목록</b>이다(<see cref="GameButton"/>). 제목 줄도 무늬가 다른 단추일 뿐이라
/// 특별한 물건이 아니다 — 다만 닫기(X)를 다는 갈래만 <see cref="GameUi.TitleBar"/> 를 쓴다.
/// <code>
///   ┌ 커맨드 ──────┐   Title  진홍
///   │ 출항         │   Button 베이지
///   │ 보급         │
///   │ 취소         │   Alt    회녹색 — 마지막 줄
///   └─────────────┘
/// </code>
///
/// <b>목록(<see cref="GameList"/>)과는 다른 물건이다.</b> 메뉴는 띠 그림으로 짓고 누르면
/// 곧바로 일이 일어난다. 목록은 양피지에 글자만 얹고 고르기만 하며, 하는 일은 창 아래
/// "결정" 이 맡는다.
///
/// 창을 띄우고 겹치고 되돌아가는 것은 <see cref="GameMenuHost"/> 가 맡는다.
/// </remarks>
internal sealed class GameMenu : Border
{
    /// <summary>창을 두르는 테. 원본은 밝은 선 <b>한 점</b>에 짙은 여백 여섯 점이다.</summary>
    private const double BoxEdge = 1, BoxPad = 6;

    /// <summary>창을 자연 폭보다 이만큼 넓게 잡는다.</summary>
    private const double BoxWiden = 1.1;

    /// <param name="title">제목 줄에 적을 글. 비우면 제목 줄 자체가 없다(기능 창이 그렇다).</param>
    /// <param name="rows">줄들.</param>
    /// <param name="onClose">제목 줄 오른쪽에 닫기(X)를 단다. null 이면 안 단다.</param>
    /// <param name="scrollRows">
    /// 0 보다 크고 줄이 이보다 많으면 <b>이만큼만 보이고 굴린다</b> — 제목 줄은 굴리지 않는다.
    /// 원본 차림표(<c>0x00486940</c>)는 줄이 열둘을 넘으면 높이를 <c>0x130</c>(열두 줄 + 16)에 묶고
    /// 폭 16 의 굴림대를 단다(<c>0x00486A0F</c> · <c>0x00486A77</c>). 지금은 도서관 「서적 선택」만 쓴다.
    /// </param>
    public GameMenu(string title, IReadOnlyList<GameMenuRow> rows, Action? onClose = null, int scrollRows = 0)
    {
        var stack = new StackPanel();

        if (title.Length > 0) stack.Children.Add(TitleRow(title, onClose));

        // 굴리는 창이면 줄은 따로 쌓아 굴림 칸에 넣는다.
        var outer = stack;
        bool scroll = scrollRows > 0 && rows.Count > scrollRows;
        if (scroll) stack = new StackPanel();

        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            // 원본은 창의 마지막 줄(나가기·취소)만 회녹색으로 낸다 — 도서관의 "도서관을
            // 나온다", 도시정보의 "취소" 가 그것이다.
            var style = row.Style
                        ?? (i == rows.Count - 1 ? BandStyle.Alt : BandStyle.Button);
            // 메뉴는 줄을 붙여 쌓으므로 단추끼리 벌리는 여백을 덮는다.
            // 죽은 줄은 <b>손만 떼면</b> 된다 — 손이 없는 띠는 GameButton 이 글씨를
            // 회색(색인 21)으로 찍는다. 원본도 띠는 그대로 두고 글씨만 흐리게 낸다.
            Action? run = row.Dim ? null : row.Run;
            var button = new GameButton(row.Text, run, style) { Margin = default, Greyed = row.Grey };

            // 창이 뜨면 <b>첫 줄에 초점</b>이 가 있다 — 원본도 그 줄의 안쪽 테가 깜빡인다.
            if (row.Run != null && !row.Dim)
            {
                int at = _picks.Count;
                _picks.Add(button);
                if (_at < 0) Focus(0);
                // 커서가 실제로 움직였을 때만 — 창이 커서 밑에 뜨기만 해도 초점이 넘어가면 스페이스가 첫 줄을 못 고른다.
                GameUi.FocusOnHover(button, () => Focus(at));
            }

            stack.Children.Add(row.Picture is { } picture ? Pictured(button, picture, run) : button);
        }

        if (scroll)
        {
            stack.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double rowHeight = stack.DesiredSize.Height / rows.Count;
            outer.Children.Add(GameUi.Scroller(stack, Math.Ceiling(rowHeight * scrollRows)));
            stack = outer;
        }

        Background = GameUi.MenuBack;
        BorderBrush = GameUi.MenuEdge;
        BorderThickness = new Thickness(BoxEdge);
        Padding = new Thickness(BoxPad);
        Child = stack;

        // 자연 폭보다 한 뼘 넓게 잡는다. 딱 맞게 두면 긴 줄("마을로 돌아간다")의 끝 글자가
        // 띠를 넘어 잘린다 — 게임 글꼴이 한 글자 16점이라 조금만 길어도 자리가 모자란다.
        Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        MinWidth = Math.Ceiling(DesiredSize.Width * BoxWiden);

        // 키는 창에 붙는다 — 이 상자가 어느 창에 얹히든 저절로 따라가게 스스로 건다.
        Loaded += (_, _) => Listen();
        Unloaded += (_, _) => Deafen();
    }

    /// <summary>그림 한 변(글자 크기 100% 일 때).</summary>
    private const double PictureSide = 48;

    /// <summary>그림을 왼쪽에 세우고 단추를 그 오른쪽 가운데에 놓는다. 그림을 눌러도 그 줄이 골라진다.</summary>
    private static DockPanel Pictured(GameButton button, System.Windows.Media.ImageSource picture, Action? run)
    {
        double side = PictureSide * GameUi.TextZoom;
        var image = new Image { Source = picture, Width = side, Height = side, Margin = new Thickness(0, 2, 6, 2) };
        System.Windows.Media.RenderOptions.SetBitmapScalingMode(image, System.Windows.Media.BitmapScalingMode.HighQuality);
        if (run != null)
        {
            image.Cursor = Cursors.Hand;
            // 누름도 삼킨다 — 창 끌기가 먼저 걸리면 뗌이 안 온다(GameButton 과 같다).
            image.MouseLeftButtonDown += (_, e) => e.Handled = true;
            image.MouseLeftButtonUp += (_, e) => { e.Handled = true; run(); };
        }
        button.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(image, Dock.Left);
        return new DockPanel { Children = { image, button } };
    }

    // ── 키로 고르기 ────────────────────────────────────────────────────────────

    /// <summary>고를 수 있는 줄들. 흐린 줄은 안 들어간다.</summary>
    private readonly List<GameButton> _picks = [];

    /// <summary>지금 초점이 간 줄. 아직 없으면 −1.</summary>
    private int _at = -1;

    private Window? _keys;

    /// <summary>그 줄로 초점을 옮긴다 — 깜빡이는 안쪽 테가 곧 이것이다.</summary>
    private void Focus(int index)
    {
        if (index >= 0 && index < _picks.Count) Ring?.Invoke()?.Clear();   // 초점은 하나다
        if (index < 0 || index >= _picks.Count || index == _at) return;
        if (_at >= 0 && _at < _picks.Count) _picks[_at].Focused = false;
        _at = index;
        _picks[index].Focused = true;
        _picks[index].BringIntoView();      // 굴리는 창이면 초점 간 줄이 보이게 굴린다
    }

    private void Listen()
    {
        if (_keys != null) return;
        _keys = Window.GetWindow(this);
        if (_keys == null) return;
        _keys.PreviewKeyDown += OnKey;
        _keys.Activated += OnActivated;
        ClaimKeys();
    }

    private void Deafen()
    {
        if (_keys == null) return;
        _keys.PreviewKeyDown -= OnKey;
        _keys.Activated -= OnActivated;
        _keys = null;
    }

    /// <summary>
    /// 창이 다시 앞에 나서면 글쇠가 이 창에 들게 한다 — 윈도가 초점을 되돌리는 일이 끝난 뒤에 본다.
    /// </summary>
    private void OnActivated(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(ClaimKeys, System.Windows.Threading.DispatcherPriority.Input);

    /// <summary>
    /// 창 안에 글쇠 초점을 쥔 것이 없으면 <b>창이 쥔다</b> — 그래야 방향키가 곧바로 줄을 옮긴다.
    /// </summary>
    /// <remarks>
    /// 줄을 누르면(또는 쥐가 지나가면) 그 줄 단추가 WPF 초점을 쥔다. 그런데 보고처럼 일을 하는 동안 창을
    /// 숨기고(<c>PatronMenu.Alone</c>) 그 사이 줄을 다시 지으면(<see cref="GameMenuHost.Refresh"/>), 창이 다시
    /// 떴을 때 WPF 가 되돌려 줄 초점 자리가 <b>떨어져 나간 옛 단추</b>라 아무것도 초점을 못 쥐었다. 그러면
    /// 글쇠가 창에 안 들어와 방향키 · 엔터가 다 안 먹고, Tab 만 HWND 쪽 초점 옮기기로 들어가 초점을 되살렸다
    /// (버그 리포트 #39 — 보고 뒤 설득 차림표가 Tab 을 눌러야 방향키를 받았다).
    /// 글자 칸 따위 창 안의 것이 이미 쥐고 있으면 손대지 않는다.
    /// </remarks>
    private void ClaimKeys()
    {
        if (_keys is not { IsActive: true } window) return;
        if (Keyboard.FocusedElement is DependencyObject held && Inside(held, window)) return;
        if (FocusManager.GetFocusedElement(window) is DependencyObject stale && !Inside(stale, window))
            FocusManager.SetFocusedElement(window, null);
        window.Focus();

        static bool Inside(DependencyObject what, Window window) =>
            what == window || (what is System.Windows.Media.Visual visual && visual.IsDescendantOf(window));
    }

    /// <summary>
    /// 줄 뒤로 이어지는 고리를 찾는 길 — 시설 차림표만 단다. 사진 창이 다시 서기도 하므로 그때그때 묻는다.
    /// </summary>
    public Func<IMenuRing?>? Ring { get; set; }

    /// <summary>줄의 초점을 내려놓는다 — 고리 쪽으로 넘어갈 때다(<c>0x004A22B0</c>).</summary>
    private void Blur()
    {
        if (_at >= 0 && _at < _picks.Count) _picks[_at].Focused = false;
        _at = -1;
    }

    /// <summary>
    /// 「다음」(+1) · 「앞」(−1) 한 걸음. 끝을 넘으면 고리로 넘어가고, 고리가 비었으면 감긴다.
    /// </summary>
    private void Step(int way)
    {
        var ring = Ring?.Invoke();
        if (ring is { Active: true })
        {
            if (ring.Move(way)) return;
            ring.Clear();
            Focus(way > 0 ? 0 : _picks.Count - 1);
            return;
        }

        int next = _at + way;
        if ((next < 0 || next >= _picks.Count) && _at >= 0 && ring?.Enter(way) == true)
        {
            Blur();
            return;
        }
        Focus((next + _picks.Count) % _picks.Count);
    }

    /// <summary>
    /// 방향키 · Tab 으로 옮기고 <b>엔터·스페이스로 고른다</b>.
    /// </summary>
    /// <remarks>
    /// Tab 은 「다음」, Shift+Tab 은 「앞」이다 — 원본 차림표는 줄이 단추라 공통 창의 초점 돌리기가 그대로
    /// 듣는다(<c>0x00459990</c> → <c>0x00459420</c> · <c>0x004594A0</c>). 시설 차림표는 여기에 더해 Tab · ↓ · → 가
    /// 같은 「다음」, Shift+Tab · ↑ · ← 가 같은 「앞」이 되어(<c>0x00469C80</c>) 줄과 사람을 한 고리로 돈다.
    ///
    /// 물음창 쪽은 <see cref="GameUi.FocusGroup"/> 이 진작 이렇게 했는데 차림표 쪽에는
    /// 손이 아예 없어, 초점 테는 깜빡이면서도 엔터가 안 먹었다. 같은 결로 맞춘다.
    ///
    /// 글자를 치는 칸에 초점이 가 있으면 <b>비켜 준다</b> — 개발 창처럼 차림표와 입력 칸이
    /// 한 창에 같이 있는 데서 스페이스를 가로채면 글을 못 친다.
    /// </remarks>
    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || _picks.Count == 0) return;
        if (Keyboard.FocusedElement is TextBox or PasswordBox or ComboBox) return;

        switch (GameUi.Arrow(e.Key))
        {
            case Key.Up or Key.Left:
                Step(-1);
                break;
            case Key.Down or Key.Right:
                Step(+1);
                break;
            case Key.Tab:
                Step((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : +1);
                break;
            case Key.Enter or Key.Space:
                // 사람에게 초점이 가 있으면 그 사람을 누른다(0x0042CD40 → 0x004A5100). 말을 마치고 차림표가
                // 다시 서면 초점은 첫 줄이다.
                if (Ring?.Invoke() is { Active: true } ring)
                {
                    e.Handled = true;
                    ring.Run();
                    Ring?.Invoke()?.Clear();
                    Focus(0);
                    return;
                }
                if (_at < 0 || _at >= _picks.Count) return;
                // 누르면 창이 닫히면서 이 상자가 걷힌다 — 손을 먼저 떼어 두 번 안 먹게 한다.
                var run = _picks[_at].Run;
                e.Handled = true;
                run?.Invoke();
                return;
            default:
                return;
        }
        e.Handled = true;
    }

    /// <summary>글자와 손을 짝지어 주는 짧은 길. 줄이 많은 창을 적을 때 쓴다.</summary>
    public GameMenu(string title, Action? onClose, params (string Text, Action? Run)[] rows)
        : this(title, [.. rows.Select(r => new GameMenuRow(r.Text, r.Run))], onClose) { }

    /// <summary>제목 없이 줄만 쌓은 창. 기능 창처럼 제목이 없는 것에 쓴다.</summary>
    public GameMenu(params (string Text, Action? Run)[] rows) : this("", null, rows) { }

    /// <summary>
    /// 제목 줄. 닫기(X)를 달 때만 <see cref="GameUi.TitleBar"/> 를 쓰고, 아니면 띠 하나다.
    /// </summary>
    /// <remarks>
    /// 제목도 <see cref="BandStyle.Title"/> 무늬의 단추다. 다만 원본 조각을 못 읽었을 때
    /// 물러서는 모습이 단추와 다르다 — 단추는 베이지 상자로, 제목은 <b>어두운 상자에 밝은
    /// 글씨</b>로 물러선다. 그래서 그 갈래만 손으로 짓는다.
    /// </remarks>
    private static UIElement TitleRow(string title, Action? onClose)
    {
        if (onClose != null) return GameUi.TitleBar(title, onClose);

        return GameUi.TitleFrame(GameUi.Sprites, title) ?? new Border
        {
            Background = GameUi.MenuBack,
            BorderBrush = GameUi.MenuEdge,
            BorderThickness = new Thickness(2),
            Padding = new Thickness(18, 2, 18, 2),
            Child = new TextBlock
            {
                Text = title,
                Foreground = GameUi.Text,
                FontWeight = FontWeights.Bold,
                FontSize = 15,
                HorizontalAlignment = HorizontalAlignment.Center,
            },
        };
    }
}
