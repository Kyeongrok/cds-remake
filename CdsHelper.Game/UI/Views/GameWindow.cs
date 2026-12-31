using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 게임 창의 뿌리 — <b>모달을 걷은</b> 대화 상자다.
/// </summary>
/// <remarks>
/// <b>왜 모달을 걷었나.</b> 원본은 창이 하나라 대화 상자가 떠 있어도 오른쪽 위 닫기
/// 단추로 원본을 끝낼 수 있다. 우리는 상자마다 창을 띄우고 <c>ShowDialog()</c> 로
/// 모달을 걸었는데, 그러면 WPF 가 <b>주인 창의 입력을 통째로</b> 막아 그 창에 우리가
/// 그린 닫기 단추(<see cref="ChromeTitleBar"/>)까지 같이 죽는다.
///
/// 그래서 <c>ShowDialog()</c> 를 <c>new</c> 로 가리고 <b>속 고리를 하나 돌린다</b> —
/// 창은 <see cref="Window.Show"/> 로 그냥 띄우고, 닫힐 때까지 이 자리에서 기다린다.
/// 부르는 쪽에서 보면 예전과 똑같이 <b>닫힐 때까지 안 돌아온다</b>. 대신 주인 창은
/// 살아 있으므로, 손이 뒤로 새지 않게 <b>알맹이만 손을 안 받게</b> 덮는다
/// (<see cref="Shield"/>) — 제목 줄은 그대로 살아 닫기 단추가 눌린다.
///
/// <b>지도 위에 그리지 않는 까닭.</b> 지도는 WPF 가 아니라 D3D 자식 창이라
/// (<see cref="WorldMapHost"/>) airspace 규칙상 WPF 그림이 늘 그 밑에 깔린다. 상자를
/// 지도 창 <i>안에</i> 그리면 지도에 가려 안 보인다. 그래서 창은 창대로 두고 모달만
/// 걷었다.
///
/// <b>DialogResult 도 가린다.</b> WPF 는 <c>ShowDialog()</c> 로 띄운 창에만
/// <c>DialogResult</c> 를 쓰게 하고 아니면 터진다. 뜻은 같으니 여기서 받아 두었다가
/// <see cref="ShowDialog"/> 가 돌려준다 — 부르는 쪽도 상자 쪽도 적던 대로 적으면 된다.
/// </remarks>
public class GameWindow : Window
{
    /// <summary>
    /// 게임 창 <b>어디서나</b> V 를 들어 저장한다.
    /// </summary>
    /// <remarks>
    /// 상자마다 제 창이라 글쇠가 지도까지 안 올라온다. 그래서 창 갈래 하나에 걸어 두고
    /// 함대 창(<see cref="WorldMapWindow.Current"/>)을 찾아 부른다.
    ///
    /// <b>글자 칸에서는 안 먹는다</b> — 이름을 적다가 v 를 치면 저장을 물어 오면 곤란하다.
    /// 고침 글쇠(Ctrl·Alt)를 짚은 것도 넘긴다.
    /// </remarks>
    static GameWindow()
    {
        EventManager.RegisterClassHandler(typeof(GameWindow), Keyboard.KeyDownEvent,
                                          new KeyEventHandler(OnAnyKey));
        // 쪽지 창(함대 · 기능 쪽지, ☰ 단추 따위)도 초점을 쥘 수 있다 — 그때 단축키가 안 먹었다(버그 리포트 #75~#77).
        EventManager.RegisterClassHandler(typeof(Window), Keyboard.KeyDownEvent,
                                          new KeyEventHandler(OnOtherWindowKey));

        // 상자 밑에 깔린 창은 손도 글쇠도 안 받는다. 지도 창은 GameWindow 가 아니라서 Window 에 건다.
        EventManager.RegisterClassHandler(typeof(Window), Keyboard.PreviewKeyDownEvent,
                                          new KeyEventHandler(OnKeyUnderBox));
        EventManager.RegisterClassHandler(typeof(Window), Mouse.PreviewMouseDownEvent,
                                          new MouseButtonEventHandler(OnMouseUnderBox));
        // 단축키가 안 먹는 까닭을 잡으려고 글쇠마다 받은 창 · 초점을 적어 둔다(버그 리포트 #78) — 다른 처리기가 삼킨 것도 본다.
        EventManager.RegisterClassHandler(typeof(Window), Keyboard.PreviewKeyDownEvent,
                                          new KeyEventHandler(NoteKey), handledEventsToo: true);
        EventManager.RegisterClassHandler(typeof(Window), Mouse.PreviewMouseUpEvent,
                                          new MouseButtonEventHandler(OnMouseUnderBox));
    }

    /// <summary>주인 창 → 그 위에 떠 있는 상자. <see cref="ShowDialog"/> 가 넣고 뺀다.</summary>
    private static readonly Dictionary<Window, GameWindow> Boxes = [];

    /// <summary>그 창 위에 떠 있는 <b>맨 위</b> 상자. 없거나 안 보이면 null.</summary>
    private static GameWindow? BoxOver(Window window)
    {
        if (!Boxes.TryGetValue(window, out var box)) return null;
        while (Boxes.TryGetValue(box, out var next)) box = next;
        return box.IsVisible ? box : null;
    }

    /// <summary>
    /// 그 창을 막고 있는 상자 — 제 위에 뜬 것이거나, <b>주인 창 위에 뜬 것</b>(명령 창 · 건물 사진 창일 때).
    /// </summary>
    /// <remarks>
    /// 명령 창과 사진 창은 도시 창 곁에 따로 뜬 창이라 도시 창의 덮개가 못 덮는다. 그래서 대사 상자가 떠 있어도
    /// 사진 앞 손님을 또 눌러 같은 사람을 두 번 들이거나, 명령 창의 「구입」을 또 눌러 창이 겹쳐 떴다.
    /// 원본은 창이 하나라 상자가 떠 있으면 그 밑의 것은 아무것도 안 눌린다.
    /// </remarks>
    private static GameWindow? BoxBlocking(Window window)
    {
        if (BoxOver(window) is { } over) return over;
        if (window is not (MenuWindow or BuildingPhotoWindow) || window.Owner is not { } owner) return null;
        return BoxOver(owner) is { } beside && beside != window ? beside : null;
    }

    /// <summary>그 창 위에 상자가 떠 있어 손을 안 받는지.</summary>
    internal static bool Blocked(Window window) => BoxBlocking(window) != null;

    /// <summary>
    /// 상자 밑에 깔린 창에 온 글쇠는 <b>상자에게 넘긴다</b>.
    /// </summary>
    /// <remarks>
    /// 모달이 아니라서 초점이 주인 창(명령 창 따위)에 남거나 돌아가 있을 수 있다. 그러면 스페이스가
    /// 대사 창의 「확인」이 아니라 밑에 깔린 명령 창의 줄을 다시 눌렀다 — 대사는 안 넘어가고 같은 명령만
    /// 또 돌았다. 원본은 창이 하나라 글쇠가 늘 맨 위 창으로 간다.
    /// </remarks>
    private static void OnKeyUnderBox(object sender, KeyEventArgs e)
    {
        if (sender is not Window window || BoxBlocking(window) is not { } box) return;
        if (e.Key == Key.System) return;   // Alt+F4 따위는 그 창 몫이다 — 상자가 떠 있어도 원본은 닫힌다
        e.Handled = true;
        ForwardKey(box, e);
    }

    /// <summary>
    /// 받은 글쇠를 다른 창에 그대로 넘긴다 — 그 창을 앞으로 내고 PreviewKeyDown · KeyDown 을 차례로 올린다.
    /// 넘긴 쪽이 받았으면 참.
    /// </summary>
    internal static bool ForwardKey(Window target, KeyEventArgs e)
    {
        if (!target.IsActive) target.Activate();
        if (PresentationSource.FromVisual(target) is not { } source) return false;

        var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        var preview = new KeyEventArgs(e.KeyboardDevice, source, e.Timestamp, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        };
        target.RaiseEvent(preview);
        if (preview.Handled) return true;
        var down = new KeyEventArgs(e.KeyboardDevice, source, e.Timestamp, key)
        {
            RoutedEvent = Keyboard.KeyDownEvent,
        };
        target.RaiseEvent(down);
        return down.Handled;
    }

    /// <summary>
    /// 상자 밑에 깔린 창은 마우스 단추도 안 받는다 — 덮지 않은 데(지도 창의 제목 줄)만 산다.
    /// </summary>
    /// <remarks>
    /// 덮개(<see cref="Shield"/>)는 알맹이만 손을 안 받게 하는데, 그러면 누름이 <b>창 바탕</b>에 떨어져
    /// 창에 건 손(오른쪽 단추 따위)은 그대로 돌았다 — 해전 판을 오른쪽으로 거듭 누르면 정보 창이 누른 만큼 겹쳐 떴다.
    /// </remarks>
    private static void OnMouseUnderBox(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Window window || BoxBlocking(window) is not { } box) return;
        // 덮개가 덮은 창은 덮지 않은 데(제목 줄)만 산다. 곁에 뜬 창은 덮개가 없으니 통째로 막는다.
        if (BoxOver(window) != null && window.Content is Visual body && e.OriginalSource is Visual hit
            && hit != body && hit.IsDescendantOf(body)) return;

        e.Handled = true;
        if (e.RoutedEvent == Mouse.PreviewMouseDownEvent && !box.IsActive) box.Activate();
    }

    /// <summary>
    /// GameWindow 가 아닌 <b>쪽지 창</b>에 온 글쇠 — 그 주인 창에서 누른 것처럼 공용 단축키를 돈다. 개발 도구 창 같은 딴 창에서
    /// D · R 이 게임을 움직이면 안 되니 쪽지 갈래만 받는다.
    /// </summary>
    private static void OnOtherWindowKey(object sender, KeyEventArgs e)
    {
        if (sender is not (FleetLabelWindow or SkillOverlayWindow or SeaQuickButton or QuestButton or SeaDaysBadge)) return;
        var window = (Window)sender;
        OnAnyKey(Alive(window.Owner) ?? window, e);
    }

    /// <summary>최근 글쇠 기록 — 버그 리포트 「keys」 칸에 싣는다(<see cref="RecentKeys"/>).</summary>
    private static readonly Queue<string> KeyLog = new();

    /// <summary>최근 글쇠 기록, 오래된 것부터 — 「시각 글쇠 받은 창 / 초점 → 결과」.</summary>
    internal static string[] RecentKeys() { lock (KeyLog) return [.. KeyLog]; }

    private static void Log(string line)
    {
        lock (KeyLog)
        {
            KeyLog.Enqueue($"{DateTime.Now:HH:mm:ss} {line}");
            while (KeyLog.Count > 16) KeyLog.Dequeue();
        }
    }

    private static void NoteKey(object sender, KeyEventArgs e)
    {
        // 창마다 미리 보기가 한 번씩 올라오니 맨 처음 받은 창(원래 초점 창)에서만 적는다.
        if (e.Key is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt) return;
        if (!ReferenceEquals(sender, Window.GetWindow(e.OriginalSource as DependencyObject ?? (DependencyObject)sender))) return;
        var focus = Keyboard.FocusedElement;
        var active = Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive);
        Log($"{e.Key} 창 {sender.GetType().Name} · 초점 {focus?.GetType().Name ?? "없음"} · 활성 {active?.GetType().Name ?? "없음"}"
            + (Keyboard.Modifiers != ModifierKeys.None ? $" · 고침 {Keyboard.Modifiers}" : "") + (e.Handled ? " · 이미 받음" : ""));
    }

    private static void OnAnyKey(object sender, KeyEventArgs e)
    {
        if (e.Handled) { Log($"  {e.Key} 단축키 건너뜀 — 앞에서 받음({sender.GetType().Name})"); return; }
        if (Keyboard.Modifiers != ModifierKeys.None) { Log($"  {e.Key} 단축키 건너뜀 — 고침 {Keyboard.Modifiers}"); return; }
        if (e.OriginalSource is TextBoxBase or PasswordBox) return;
        if (sender is not Window window) return;

        if (e.Key == KeyOf(Local.Settings.GameSettings.SaveKey, Key.V))
        {
            WorldMapWindow.Current?.SaveByKey(window);
            e.Handled = true;
            return;
        }

        if (e.Key == KeyOf(Local.Settings.GameSettings.MapKey, Key.D))
        {
            WorldMapWindow.Current?.MapByKey();
            e.Handled = true;
            return;
        }

        if (e.Key == KeyOf(Local.Settings.GameSettings.LiveMapKey, Key.G))
        {
            WorldMapWindow.Current?.LiveMapByKey(window);
            e.Handled = true;
            return;
        }

        if (e.Key == KeyOf(Local.Settings.GameSettings.ModKey, Key.M))
        {
            WorldMapWindow.Current?.ModByKey();
            e.Handled = true;
            return;
        }

        if (e.Key == KeyOf(Local.Settings.GameSettings.NavKey, Key.R))
        {
            WorldMapWindow.Current?.NavByKey();
            e.Handled = true;
            return;
        }

        if (e.Key == KeyOf(Local.Settings.GameSettings.ItemsKey, Key.I))
        {
            WorldMapWindow.Current?.ItemsByKey(window);
            e.Handled = true;
            return;
        }

        if (e.Key == KeyOf(Local.Settings.GameSettings.HintsKey, Key.H))
        {
            WorldMapWindow.Current?.HintsByKey(window);
            e.Handled = true;
            return;
        }

        if (e.Key == KeyOf(Local.Settings.GameSettings.PersonKey, Key.X))
        {
            WorldMapWindow.Current?.PersonByKey(window);
            e.Handled = true;
            return;
        }

        if (e.Key == KeyOf(Local.Settings.GameSettings.PlayerKey, Key.C))
        {
            WorldMapWindow.Current?.PlayerByKey(window);
            e.Handled = true;
            return;
        }

        if (e.Key == KeyOf(Local.Settings.GameSettings.PatronKey, Key.P))
        {
            WorldMapWindow.Current?.PatronsByKey(window);
            e.Handled = true;
            return;
        }

        if (e.Key == KeyOf(Local.Settings.GameSettings.CargoKey, Key.T))
        {
            WorldMapWindow.Current?.CargoByKey(window);
            e.Handled = true;
            return;
        }

        if (e.Key == KeyOf(Local.Settings.GameSettings.QuestKey, Key.Q))
        {
            WorldMapWindow.Current?.QuestByKey(window);
            e.Handled = true;
        }
    }

    /// <summary>적어 둔 글쇠 이름을 글쇠로. 비었거나 모르는 이름이면 기본값이다.</summary>
    private static Key KeyOf(string name, Key fallback) =>
        !string.IsNullOrWhiteSpace(name) && Enum.TryParse(name, ignoreCase: true, out Key key)
            ? key
            : fallback;

    private bool? _result;

    /// <summary>
    /// 주인 창. <b>닫혔거나 아직 안 뜬 창</b>을 넣으면 터지는 대신 살아 있는 윗창으로 물러선다.
    /// </summary>
    /// <remarks>
    /// WPF 는 그런 창을 주인으로 삼으면 <c>InvalidOperationException</c> 을 던진다(<c>Window.set_Owner</c>) — 오류 통계의
    /// 맨 윗줄이었다. 모달을 걷은 탓에 주인이 먼저 닫히면 <see cref="ShowDialog"/> 가 그대로 돌아오고, 부르던 쪽은
    /// 이어서 다음 상자를 <b>닫힌 그 창</b>을 주인 삼아 띄운다(딴 데를 누르면 닫히는 고르기 창이 그렇다).
    /// 그럴 때는 그 창의 주인을 거슬러 올라가 살아 있는 첫 창을, 없으면 지도 창을 쓴다. 그것도 없으면 주인 없이 뜬다.
    /// </remarks>
    public new Window? Owner
    {
        get => base.Owner;
        set => base.Owner = Alive(value, this);
    }

    /// <summary>주인 삼을 수 있는 창 — <paramref name="wanted"/> 가 죽었으면 그 윗창, 없으면 지도 창, 그것도 없으면 null.</summary>
    /// <remarks>이 갈래가 아닌 창(효과 창 · 쪽지 창)도 주인을 걸 때 이것을 거친다.</remarks>
    internal static Window? Alive(Window? wanted, Window? self = null)
    {
        for (var w = wanted; w != null; w = w.Owner)
            if (!ReferenceEquals(w, self) && Shown(w)) return w;
        return wanted != null && WorldMapWindow.Current is Window map && !ReferenceEquals(map, self) && Shown(map) ? map : null;
    }

    /// <summary>창 손잡이가 살아 있는지 — 한 번도 안 떴거나 닫힌 창은 0 이다.</summary>
    private static bool Shown(Window w) => new System.Windows.Interop.WindowInteropHelper(w).Handle != IntPtr.Zero;

    /// <summary>
    /// 감추거나 다시 편다. 닫혔거나 <b>닫히는 중</b>인 창이면 아무것도 안 한다.
    /// </summary>
    /// <remarks>
    /// 정보 판을 띄우는 동안 명령 창을 감췄다 펴는데, 그 사이 명령 창이 닫히기 시작하면(맵 포인트 · 게임 종료 ·
    /// 오므라들며 닫히는 차림표) WPF 가 <c>InvalidOperationException</c> 을 던졌다(<c>Window.CoerceVisibility</c> ·
    /// <c>Window.VerifyCanShow</c>). 닫히는 중인지는 물어볼 길이 없어 받아 넘긴다.
    /// </remarks>
    /// <returns>바꿨으면 true.</returns>
    internal static bool TrySetVisibility(Window? window, Visibility visibility)
    {
        if (window == null || !Shown(window)) return false;
        try { window.Visibility = visibility; return true; }
        catch (InvalidOperationException) { return false; }
    }

    /// <summary>닫는다. 이미 닫히는 중이면(<c>Window.InternalClose</c> 가 던진다) 그대로 둔다.</summary>
    internal static void TryClose(Window window)
    {
        try { window.Close(); }
        catch (InvalidOperationException) { /* 이미 닫히는 중이다 */ }
    }

    /// <summary>
    /// 닫힐 때까지 기다린다. <b>모달은 안 건다.</b>
    /// </summary>
    public new bool? ShowDialog()
    {
        _result = null;

        var frame = new DispatcherFrame();
        void Stop(object? sender, EventArgs e) => frame.Continue = false;

        var owner = Owner;
        var shield = Shield.Raise(owner);
        Closed += Stop;
        if (owner != null) owner.Closed += Stop;   // 주인이 먼저 닫히면 같이 나온다
        // 딴 앱에 갔다 돌아오면 주인 창만 앞에 서고 상자는 그 뒤에 묻힐 수 있다 — 도로 올린다(버그 리포트 #167).
        void Front(object? sender, EventArgs e) => RaiseOver(owner!);
        if (owner != null) owner.Activated += Front;

        // 주인 창에 온 손·글쇠를 이 상자가 막고 받는다(OnKeyUnderBox · OnMouseUnderBox).
        GameWindow? under = null;
        if (owner != null)
        {
            Boxes.TryGetValue(owner, out under);
            Boxes[owner] = this;
        }

        try
        {
            WaitRestored(owner);
            if (!frame.Continue) return _result;   // 기다리는 동안 주인이 닫혔다
            Show();
            Activate();
            Dispatcher.PushFrame(frame);
        }
        finally
        {
            Closed -= Stop;
            if (owner != null) { owner.Closed -= Stop; owner.Activated -= Front; }
            if (owner != null)
            {
                if (under != null) Boxes[owner] = under; else Boxes.Remove(owner);
            }
            shield?.Dispose();

            // 초점을 <b>주인 창에 돌려준다</b>. 모달이 아니므로 상자가 닫혀도 윈도가
            // 알아서 주인을 잡아 주지 않는다 — 그냥 두면 Z 차례상 다음 창, 곧 딴 앱
            // 창으로 초점이 넘어간다.
            if (owner is { IsVisible: true }) owner.Activate();
            if (_wasFront && Behind(this, owner) is { } back) Local.Helpers.FocusWatch.HoldInApp(back);
        }
        return _result;
    }

    /// <summary>
    /// 게임 창이 최소화돼 있으면 도로 펼 때까지 기다린다 — 자동항해를 걸고 최소화한 채 딴 앱을 보면 입항 물음만 그 앱 위에 뜨고,
    /// 이어지는 도시 그림 · 명령 창은 화면 밖(-32000)에 있는 게임 창에 맞추느라 왼쪽 위 모서리에 붙었다(버그 리포트 #168).
    /// </summary>
    private static void WaitRestored(Window? owner)
    {
        if (owner == null || GameUi.RootOf(owner) is not { WindowState: WindowState.Minimized } root) return;
        var wait = new DispatcherFrame();
        void Changed(object? sender, EventArgs e) { if (root.WindowState != WindowState.Minimized) wait.Continue = false; }
        void Gone(object? sender, EventArgs e) => wait.Continue = false;
        root.StateChanged += Changed;
        root.Closed += Gone;
        owner.Closed += Gone;
        try { Dispatcher.PushFrame(wait); }
        finally { root.StateChanged -= Changed; root.Closed -= Gone; owner.Closed -= Gone; }
    }

    /// <summary>닫히는 중인지 — 닫히며 주인 창을 앞에 세울 때 이 상자를 도로 올리지 않게 한다.</summary>
    private bool _leaving;

    /// <summary>닫히기 직전에 우리 앱이 앞에 있었는지. 사람이 딴 앱으로 간 뒤면 거짓이라 빼앗아 오지 않는다.</summary>
    private bool _wasFront;

    /// <summary>
    /// 창을 부수기 <b>전에</b> 주인 창을 앞에 세운다.
    /// </summary>
    /// <remarks>
    /// 앞에 선 창을 그냥 부수면 다음에 설 창을 Windows 가 고르는데, 그것이 뒤에 있던 <b>남의 앱</b>일 때가 있다 —
    /// 전리품 · 명성 알림을 빠르게 넘기면 크롬이나 메모장이 앞으로 나왔다(버그 리포트 #166). 그 뒤에는 우리 앱이 앞이 아니라
    /// <see cref="ShowDialog"/> 끝의 <c>Activate</c> 도 막힌다. 아직 앞에 있을 때 미리 넘기면 그럴 틈이 없다.
    /// 명령 창(<see cref="MenuWindow"/>) · 도시 그림 창은 진작 이렇게 했다.
    /// </remarks>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
        _leaving = true;
        _wasFront = Local.Helpers.FocusWatch.ForegroundIsOurs();
        if (_wasFront && IsActive) Behind(this, Owner)?.Activate();
    }

    /// <summary>상자가 닫힌 뒤 앞에 설 창 — 주인이 감춰져 있으면 그 윗창으로 거슬러 간다.</summary>
    private static Window? Behind(Window self, Window? owner)
    {
        for (var w = owner; w != null; w = w.Owner)
            if (!ReferenceEquals(w, self) && w.IsVisible && Shown(w)) return w;
        return WorldMapWindow.Current is Window map && !ReferenceEquals(map, self) && map.IsVisible && Shown(map) ? map : null;
    }

    /// <summary>주인 창이 앞에 섰다 — 그 위에 떠 있던 상자들을 차례로 도로 올리고 맨 위 상자에 글쇠를 준다.</summary>
    /// <returns>올린 상자 수(시험용).</returns>
    internal static int RaiseOver(Window owner)
    {
        int raised = 0;
        GameWindow? top = null;
        for (var w = owner; Boxes.TryGetValue(w, out var box); w = box)
        {
            if (box._leaving || !box.IsVisible) break;
            SetWindowPos(new System.Windows.Interop.WindowInteropHelper(box).Handle, IntPtr.Zero, 0, 0, 0, 0,
                         0x0001 | 0x0002 | 0x0010);   // NOSIZE · NOMOVE · NOACTIVATE, HWND_TOP
            top = box;
            raised++;
        }
        // 제목 줄(닫기 · 끌기)을 누르는 중이면 초점은 안 옮긴다 — 글쇠는 OnKeyUnderBox 가 넘겨준다.
        if (top != null && Mouse.LeftButton == MouseButtonState.Released)
            top.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (!top._leaving && top.IsVisible && owner.IsActive) top.Activate();
            });
        return raised;
    }

    /// <summary>
    /// 떠 있는 창을 <b>앞에 선 것부터</b> 자리와 함께 적는다 — 물음창이 지도 뒤에 묻혔는지 버그 리포트에서 가리려고 싣는다(#167).
    /// </summary>
    internal static string OrderNote()
    {
        var ours = new Dictionary<IntPtr, Window>();
        foreach (Window w in Application.Current?.Windows ?? new WindowCollection())
            if (w.IsVisible && Shown(w)) ours[new System.Windows.Interop.WindowInteropHelper(w).Handle] = w;
        var parts = new List<string>();
        // 바탕화면의 맨 앞 창부터 훑는다. 훑는 사이 창이 바뀌어도 끝없이 돌지 않게 수를 묶는다.
        IntPtr at = GetTopWindow(IntPtr.Zero);
        for (int i = 0; at != IntPtr.Zero && i < 4000 && parts.Count < Math.Min(ours.Count, 16); i++, at = GetWindow(at, 2))
            if (ours.TryGetValue(at, out var w))
                parts.Add($"{w.GetType().Name}({w.Left:0},{w.Top:0} {w.ActualWidth:0}x{w.ActualHeight:0}{(w.IsActive ? " 활성" : "")}{(w.WindowState != WindowState.Normal ? $" {w.WindowState}" : "")})");
        return string.Join(" > ", parts);
    }

    /// <summary>화면 밖 시험 — 이 상자를 주인 창 바로 뒤로 보낸다(딴 앱에 갔다 온 뒤처럼).</summary>
    internal void BuryForTest()
    {
        if (Owner is { } owner)
            SetWindowPos(new System.Windows.Interop.WindowInteropHelper(this).Handle, new System.Windows.Interop.WindowInteropHelper(owner).Handle,
                         0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0200);   // NOOWNERZORDER
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetTopWindow(IntPtr hwnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint command);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    /// <summary>
    /// 이 상자가 내놓을 답. 넣으면 창이 닫힌다 — WPF 것과 뜻이 같다.
    /// </summary>
    public new bool? DialogResult
    {
        get => _result;
        set { _result = value; Close(); }
    }

    /// <summary>
    /// 상자가 떠 있는 동안 주인 창의 <b>알맹이만</b> 손을 안 받게 덮는 것.
    /// </summary>
    /// <remarks>
    /// <c>IsEnabled</c> 로 끄면 단추가 회색으로 죽어 화면이 달라 보인다. 손만 안 받게
    /// (<c>IsHitTestVisible</c>) 두면 보이는 것은 그대로다. 글쇠는 따로 막을 것이 없다 —
    /// 상자가 딴 창이라 초점이 그리로 가 있다.
    ///
    /// 덮을 데는 창마다 다르다. 지도 창은 <b>제목 줄을 빼고</b> 게임 화면만 덮어야
    /// 닫기 단추가 산다(<see cref="Cover"/> 로 적어 둔다). 안 적어 둔 창은 알맹이를
    /// 통째로 덮는다 — 예전 모달과 같은 꼴이다.
    ///
    /// 상자 위에 상자가 또 뜰 때는 이미 덮여 있으므로 <b>아무것도 안 한다</b> — 안쪽
    /// 상자가 닫히면서 남의 덮개를 걷어 버리면 안 되기 때문이다.
    /// </remarks>
    private sealed class Shield(UIElement[] body) : IDisposable
    {
        public static IDisposable? Raise(Window? owner)
        {
            if (owner == null) return null;

            UIElement[] parts = Covers.TryGetValue(owner, out var told) ? told
                              : owner.Content is UIElement body ? [body] : [];

            // 이미 딴 상자가 덮어 둔 것은 건드리지 않는다 — 안쪽 상자가 닫히면서 남의
            // 덮개를 걷어 버리면 안 된다.
            var mine = parts.Where(part => part.IsHitTestVisible).ToArray();
            if (mine.Length == 0) return null;

            foreach (var part in mine) part.IsHitTestVisible = false;
            return new Shield(mine);
        }

        public void Dispose()
        {
            foreach (var part in body) part.IsHitTestVisible = true;
        }
    }

    /// <summary>창마다 「여기만 덮어라」 하고 적어 둔 데.</summary>
    private static readonly ConditionalWeakTable<Window, UIElement[]> Covers = [];

    /// <summary>
    /// 상자가 떴을 때 <b>이 창에서 덮을 데</b>를 적어 둔다.
    /// </summary>
    /// <remarks>
    /// 지도 창이 제목 줄 밑의 게임 화면을 적어 둔다 — 그래야 상자가 떠 있어도 오른쪽
    /// 위 닫기 단추가 눌린다.
    /// </remarks>
    public static void Cover(Window window, params UIElement[] body) =>
        Covers.AddOrUpdate(window, body);
}
