using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows;
using CdsHelper.Game.Local.Helpers;
using CdsHelper.Support.Local.Settings;
using CdsHelper.Game.Local.Settings;
using CdsHelper.Game.UI.Testing;
using CdsHelper.Support.Local.Helpers;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 함대 창 설정. 배경음악과 효과음을 따로 켜고 끈다.
/// </summary>
/// <remarks>
/// 켜고 끈 것은 <see cref="GameSettings.BgmEnabled"/> 에 적혀 다음에 켤 때도 그대로다.
/// </remarks>
public sealed class SettingsDialog : GameWindow
{
    private readonly BgmPlayer _bgm;

    /// <summary>켜고 끄는 칸이 앉는 자리. 뒤집을 때마다 칸을 통째로 갈아 끼운다.</summary>
    private readonly Border _bgmRow = new() { Padding = new Thickness(8, 8, 8, 2) };
    private readonly Border _sfxRow = new() { Padding = new Thickness(8, 2, 8, 2) };
    private readonly Border _bgmVolRow = new() { Padding = new Thickness(8, 2, 8, 2) };
    private readonly Border _awayRow = new() { Padding = new Thickness(8, 2, 8, 2) };
    private readonly Border _sfxVolRow = new() { Padding = new Thickness(8, 2, 8, 2) };
    private readonly Border _landInfoRow = new() { Padding = new Thickness(8, 2, 8, 2) };
    private readonly Border _updateRow = new() { Padding = new Thickness(8, 2, 8, 2) };
    private readonly Border _gullRow = new() { Padding = new Thickness(8, 2, 8, 2) };
    private readonly Border _sizeRow = new() { Padding = new Thickness(8, 2, 8, 2) };
    private readonly Border _mapRow = new() { Padding = new Thickness(8, 2, 8, 2) };

    /// <summary>해상 지도 배율을 바꿨을 때 지도에 곧바로 먹이는 손. 없으면 다음에 켤 때 든다.</summary>
    private readonly Action<double>? _onMapScale;

    private SettingsDialog(BgmPlayer bgm, Action<double>? onMapScale)
    {
        _bgm = bgm;
        _onMapScale = onMapScale;

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = GameUi.Back;

        _bgmRow.Child = BgmToggle();
        _sfxRow.Child = SfxToggle();
        _bgmVolRow.Child = VolumeRow("배경음악", GameSettings.BgmVolume, StepBgm);
        _awayRow.Child = AwayToggle();
        _sfxVolRow.Child = VolumeRow("효과음  ", GameSettings.SfxVolume, StepSfx);
        _sizeRow.Child = SizeRow();
        _mapRow.Child = MapRow();
        _landInfoRow.Child = LandInfoToggle();
        _updateRow.Child = UpdateToggle();
        _gullRow.Child = GullToggle();

        var title = GameUi.TitleBar("설정", Close);
        GameUi.EnableDrag(this, title);

        // 「일반」 — 소리 · 화면 · 지도. 「네비게이션」 — 자동이동 모드 · 항로 표시 · 굵기 · 짙기(네비게이션 창에서 옮겨 왔다, 요청).
        var general = new StackPanel();
        general.Children.Add(_bgmRow);
        general.Children.Add(_bgmVolRow);
        general.Children.Add(_awayRow);
        general.Children.Add(_sfxRow);
        general.Children.Add(_sfxVolRow);
        general.Children.Add(_sizeRow);
        general.Children.Add(_mapRow);
        general.Children.Add(_landInfoRow);
        general.Children.Add(_gullRow);
        general.Children.Add(_updateRow);
        var navigation = NavigationPage();
        var quick = QuickMenuPage();

        // 탭을 더하려면 이 표에 (이름, 판)을 한 줄 넣으면 된다 — 판들은 한 칸에 겹쳐 두고, 가장 큰 판에 창 크기를 맞춰
        // 탭을 바꿔도 창이 출렁이지 않는다(모드 창과 같은 꼴, 요청).
        (string, FrameworkElement)[] tabs = [("일반", general), ("네비게이션", navigation), ("빠른 메뉴", quick)];
        var pages = new Grid();
        foreach (var (_, page) in tabs) pages.Children.Add(page);

        var stack = new StackPanel();
        stack.Children.Add(title);
        stack.Children.Add(Tabs(tabs));
        stack.Children.Add(pages);
        stack.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 10),
            // 닫기도 게임 띠 단추다 — 윈도 글꼴 상자를 쓰면 위 줄들(게임 띠)과 결이 다르다.
            Children = { new GameButton("닫기", Close, width: 110) },
        });

        Content = new Border
        {
            Background = GameUi.Back,
            BorderBrush = GameUi.Edge,
            BorderThickness = new Thickness(2),
            Margin = new Thickness(4),
            Child = stack,
        };

        KeyDown += (_, e) => { if (e.Key is Key.Escape or Key.Enter) Close(); };
        MouseRightButtonUp += (_, _) => Close();
    }

    // 저장·지도 글쇠 줄은 햄버거의 「단축키」 창(ShortcutDialog)으로 옮겨 여기서 걷었다.

    /// <summary>탭 머리 — 누른 쪽 판만 보이고 머리는 밝게 선다(모드 창 · 네비게이션 창과 같은 꼴). 판들은 한 칸에 겹쳐 둔다.</summary>
    private static FrameworkElement Tabs((string Text, FrameworkElement Page)[] tabs)
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 8, 8, 0) };
        var heads = new List<(Border Head, FrameworkElement Page)>();
        void Select(FrameworkElement page)
        {
            foreach (var (head, p) in heads)
            {
                bool on = ReferenceEquals(p, page);
                p.Visibility = on ? Visibility.Visible : Visibility.Hidden;   // Hidden — 자리를 지켜 창 크기가 그대로다
                head.Background = on ? new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF)) : Brushes.Transparent;
                ((TextBlock)head.Child).Opacity = on ? 1 : 0.6;
            }
        }
        foreach (var (text, page) in tabs)
        {
            var head = new Border
            {
                BorderBrush = GameUi.Edge,
                BorderThickness = new Thickness(1, 1, 1, 0),
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 0, 3, 0),
                Cursor = Cursors.Hand,
                Child = new TextBlock { Text = text, Foreground = GameUi.Text, FontWeight = FontWeights.Bold, FontSize = 14 },
            };
            head.MouseLeftButtonDown += (_, e) => { e.Handled = true; Select(page); };
            heads.Add((head, page));
            bar.Children.Add(head);
        }
        Select(tabs[0].Page);
        return bar;
    }

    /// <summary>
    /// 「네비게이션」 탭 — 자동이동 모드(속도 중시 · 최소 조타) · 항로 표시 · 항로 굵기 · 짙기. 예전에는 네비게이션 창 밑에 붙어 있었다.
    /// 지도가 매 프레임 이 설정을 읽어 곧바로 든다. 모드는 다음에 잡는 길부터 든다.
    /// </summary>
    private static FrameworkElement NavigationPage()
    {
        var page = new StackPanel { Margin = new Thickness(14, 10, 14, 6), MinWidth = 380 };
        TextBlock Head(string text) => new()
        {
            Text = text, Foreground = GameUi.Text, FontSize = 14, FontWeight = FontWeights.Bold,
            Width = 100, VerticalAlignment = VerticalAlignment.Center,
        };

        // 자동이동 모드 — 속도 중시(기본)는 선에 바짝 붙어 가느라 뱃머리를 자주 틀고, 최소 조타는 곧게 뻗는 토막으로 간다.
        RadioButton Mode(string text, bool steady)
        {
            var radio = new RadioButton
            {
                Content = text, GroupName = "AutoSailMode",
                IsChecked = GameSettings.SteadyHelm == steady,
                Foreground = GameUi.Text, FontSize = 14,
                Margin = new Thickness(0, 0, 16, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            radio.Checked += (_, _) => GameSettings.SteadyHelm = steady;
            return radio;
        }
        page.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4),
            Children = { Head("자동이동 모드"), Mode("속도 중시", false), Mode("최소 조타", true) },
        });

        // 항로 표시 — 모드 창 「오버레이」 탭의 「자동항해 경로 표시」와 같은 설정이다.
        var route = new CheckBox
        {
            Content = "자동항해 · 육지 자동이동을 할 때 갈 길을 지도에 그린다",
            IsChecked = GameSettings.ShowAutoRoute,
            Foreground = GameUi.Text, FontSize = 14,
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        route.Checked += (_, _) => GameSettings.ShowAutoRoute = true;
        route.Unchecked += (_, _) => GameSettings.ShowAutoRoute = false;
        page.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4),
            Children = { Head("항로 표시"), route },
        });

        // 항로 굵기 · 짙기 — 모드 창 「오버레이」 탭의 것과 같은 설정이다. 끌면서 곧바로 바뀐다.
        UIElement Slide(string label, int min, int max, int step, Func<int> get, Action<int> set)
        {
            var value = new TextBlock
            {
                Width = 52, Foreground = GameUi.Text, FontSize = 14, VerticalAlignment = VerticalAlignment.Center,
                Text = $"{get()}%", Margin = new Thickness(8, 0, 0, 0),
            };
            var slider = new Slider
            {
                Minimum = min, Maximum = max, TickFrequency = step, IsSnapToTickEnabled = true,
                Width = 180, Value = get(), VerticalAlignment = VerticalAlignment.Center,
            };
            slider.ValueChanged += (_, _) => { set((int)slider.Value); value.Text = $"{get()}%"; };
            return new StackPanel
            {
                Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4),
                Children = { Head(label), slider, value },
            };
        }
        page.Children.Add(Slide("항로 굵기", GameSettings.MinAutoRouteWidth, GameSettings.MaxAutoRouteWidth, GameSettings.AutoRouteWidthStep,
                                () => GameSettings.AutoRouteWidth, v => GameSettings.AutoRouteWidth = v));
        page.Children.Add(Slide("항로 짙기", GameSettings.MinAutoRouteOpacity, GameSettings.MaxAutoRouteOpacity, GameSettings.AutoRouteOpacityStep,
                                () => GameSettings.AutoRouteOpacity, v => GameSettings.AutoRouteOpacity = v));
        return page;
    }

    /// <summary>
    /// 「빠른 메뉴」 탭 — 항해 중 ☰ 단추(단축키)로 여는 빠른 메뉴에 무엇을 어떤 차례로 세울지 고친다(요청).
    /// 위는 지금 세운 줄(▲ ▼ 로 차례를 바꾸고 「빼기」로 걷는다), 아래는 더 넣을 수 있는 줄이다. 고치면 곧바로 적힌다.
    /// </summary>
    private static FrameworkElement QuickMenuPage()
    {
        var page = new StackPanel { Margin = new Thickness(14, 10, 14, 6), MinWidth = 380 };
        TextBlock Text(string text, double size = 14, bool bold = false, double opacity = 1) => new()
        {
            Text = text, Foreground = GameUi.Text, FontSize = size, Opacity = opacity,
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
        };

        var show = new CheckBox
        {
            Content = "항해 화면 오른쪽 위에 ☰ 단추를 띄운다",
            IsChecked = GameSettings.SeaQuickMenu,
            Foreground = GameUi.Text, FontSize = 14, VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 2, 0, 2),
        };
        show.Checked += (_, _) => GameSettings.SeaQuickMenu = true;
        show.Unchecked += (_, _) => GameSettings.SeaQuickMenu = false;
        page.Children.Add(show);
        page.Children.Add(Text(string.Format(Lang.T("단축키 {0} 로도 연다 — 단축키는 햄버거 「단축키」 창에서 바꾼다."), GameSettings.QuickKey.Replace("D1", "1")), 12, opacity: 0.75));

        var list = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        page.Children.Add(list);

        void Save(List<string> items) { GameSettings.QuickMenuItems = items; Fill(); }

        void Fill()
        {
            list.Children.Clear();
            var items = GameSettings.QuickMenuItems.ToList();
            list.Children.Add(Text("메뉴에 세운 줄", 14, bold: true));
            for (int i = 0; i < items.Count; i++)
            {
                int at = i;
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
                row.Children.Add(new TextBlock
                {
                    Text = $"{at + 1}. {Lang.T(items[at])}", Foreground = GameUi.Text, FontSize = 14,
                    Width = 160, VerticalAlignment = VerticalAlignment.Center,
                });
                row.Children.Add(new GameButton("▲", at == 0 ? null : () =>
                {
                    (items[at - 1], items[at]) = (items[at], items[at - 1]);
                    Save(items);
                }, BandStyle.Button, StepWidth));
                row.Children.Add(new GameButton("▼", at == items.Count - 1 ? null : () =>
                {
                    (items[at + 1], items[at]) = (items[at], items[at + 1]);
                    Save(items);
                }, BandStyle.Button, StepWidth));
                // 마지막 한 줄은 못 뺀다 — 비면 기본으로 돌아가 뺀 것이 되살아나 헷갈린다.
                row.Children.Add(new GameButton("빼기", items.Count <= 1 ? null : () =>
                {
                    items.RemoveAt(at);
                    Save(items);
                }, BandStyle.Button, 64));
                list.Children.Add(row);
            }

            var rest = GameSettings.QuickMenuChoices.Where(n => !items.Contains(n)).ToList();
            if (rest.Count == 0) return;
            list.Children.Add(new Border { Height = 8 });
            list.Children.Add(Text("더 넣을 수 있는 줄", 14, bold: true));
            var wrap = new WrapPanel { Margin = new Thickness(0, 2, 0, 0), MaxWidth = 420 };
            foreach (string name in rest)
                wrap.Children.Add(new GameButton($"+ {Lang.T(name)}", () => { items.Add(name); Save(items); },
                                                 BandStyle.Button, 130) { Margin = new Thickness(0, 2, 4, 2) });
            list.Children.Add(wrap);
            list.Children.Add(Text("「발견물 지도」는 모드 「발견물 지도」를 켰을 때만 메뉴에 선다.", 12, opacity: 0.75));
        }
        Fill();
        return page;
    }

    /// <summary>
    /// 줄 글자. 이름 · 켬끔을 <b>따로</b> 옮긴다 — 붙인 글(「효과음     켬」)은 번역 표에서 통째로 못 찾는다.
    /// </summary>
    private static string Label(string name, bool on) => $"{Lang.T(name.Trim())}   {Lang.T(on ? "켬" : "끔")}";

    private UIElement BgmToggle() =>
        new GameButton(Label("배경음악", GameSettings.BgmEnabled), FlipBgm);

    /// <summary>「백그라운드 음소거」 — 원본에 없는 것이다. 다른 창을 보거나 게임 창을 접으면 배경음악이 안 들린다(요청).</summary>
    private UIElement AwayToggle() =>
        new GameButton(Label("백그라운드 음소거", GameSettings.MuteBgmInBackground), () =>
        {
            GameSettings.MuteBgmInBackground = !GameSettings.MuteBgmInBackground;
            BgmPlayer.Refresh();
            _awayRow.Child = AwayToggle();
        });

    /// <summary>「육상전 전황정보 늘 보기」 — 원본에 없는 것이다. 육상전 내내 전황정보 창을 판 왼쪽 위에 띄워 둔다(버그 리포트 #62).</summary>
    private UIElement LandInfoToggle() =>
        new GameButton(Label("육상전 전황정보 늘 보기", GameSettings.LandBattleInfoAlways), () =>
        {
            GameSettings.LandBattleInfoAlways = !GameSettings.LandBattleInfoAlways;
            _landInfoRow.Child = LandInfoToggle();
        });

    /// <summary>
    /// 「자동 업데이트」 — 끄면 게임을 켤 때 새 버전을 받지 않고 아래 띠로 알리기만 한다(버그 리포트 #66 — 업데이트마다
    /// 고친 인물 · 후원자를 다시 손봐야 해 게임 흐름이 끊긴다는 요청). 다시 켜면 다음에 켤 때 받는다.
    /// </summary>
    private UIElement UpdateToggle() =>
        new GameButton(Label("자동 업데이트", GameSettings.AutoUpdate), () =>
        {
            GameSettings.AutoUpdate = !GameSettings.AutoUpdate;
            _updateRow.Child = UpdateToggle();
        });

    /// <summary>「갈매기 연출」 — 끄면 첫 출항과 항구 도시를 발견할 때 나는 갈매기를 건너뛴다(버그 리포트 #66 — 잦아 흐름이 끊긴다는 요청).</summary>
    private UIElement GullToggle() =>
        new GameButton(Label("갈매기 연출", GameSettings.Gulls), () =>
        {
            GameSettings.Gulls = !GameSettings.Gulls;
            _gullRow.Child = GullToggle();
        });

    private UIElement SfxToggle() =>
        new GameButton(Label("효과음  ", GameSettings.SfxEnabled), FlipSfx);

    /// <summary>켜고 끄기를 뒤집는다 — 곡은 그 자리에서 멈추거나 다시 돈다.</summary>
    /// <remarks>
    /// 글자만 갈아 끼우지 않고 칸을 <b>다시 짓는다</b>. 칸의 속 모양이 한 가지가 아니기
    /// 때문이다 — 원본 조각을 읽었으면 띠 그림 위에 비트맵 글씨를 얹은 <c>Grid</c> 가
    /// 들어 있고, 못 읽었을 때만 <c>TextBlock</c> 이다. 속을 아는 척하고 형변환하면
    /// 원본 조각이 있는 자리에서 반드시 깨진다.
    /// </remarks>
    private void FlipBgm()
    {
        GameSettings.BgmEnabled = !GameSettings.BgmEnabled;
        _bgm.Enabled = GameSettings.BgmEnabled;
        _bgmRow.Child = BgmToggle();
    }

    /// <summary>
    /// 효과음을 켜고 끈다. 배경음악과 따로 논다 — 곡은 두고 소리만 끄고 싶을 때가 있다.
    /// 실제로 가르는 자리는 <see cref="SoundBank.Play"/> 다.
    /// </summary>
    private void FlipSfx()
    {
        GameSettings.SfxEnabled = !GameSettings.SfxEnabled;
        _sfxRow.Child = SfxToggle();
    }

    /// <summary>소리 크기 한 줄 — <c>◀ 100 ▶</c> 로 열씩 오르내린다.</summary>
    private static UIElement VolumeRow(string name, int volume, Action<int> step)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new GameButton("◀", () => step(-GameSettings.VolumeStep),
                                        BandStyle.Button, StepWidth));
        row.Children.Add(Value($"{Lang.T(name.Trim())} {volume,3}"));
        row.Children.Add(new GameButton("▶", () => step(GameSettings.VolumeStep),
                                        BandStyle.Button, StepWidth));
        return row;
    }

    /// <summary>소리 크기 줄의 칸 폭.</summary>
    private const double StepWidth = 32, NumberWidth = 120;

    /// <summary>
    /// ◀ ▶ 사이에 값을 보여 주는 칸. <b>누르는 데는 아니지만 글씨는 검정</b>이다.
    /// </summary>
    /// <remarks>
    /// <see cref="GameButton"/> 은 할 일이 없는 줄을 흐린 회색(색인 21)으로 찍는다. 여기는
    /// 못 누르는 것이 아니라 <b>보여 주기만 하는</b> 칸이라 <see cref="GameButton.Lit"/> 를
    /// 세워 여느 단추와 같은 먹색으로 둔다.
    /// </remarks>
    private static GameButton Value(string text) =>
        new(text, null, BandStyle.Button, NumberWidth) { Lit = true };

    /// <summary>
    /// 게임 창 크기 한 줄 — <c>◀ 1200 x 800 ▶</c> 로 고른다.
    /// </summary>
    /// <remarks>
    /// 원본은 640x480 한 가지지만 우리 지도는 넓으면 넓은 만큼 더 보이는 창이라
    /// 몇 가지를 열어 두었다(<see cref="GameSettings.Resolutions"/>). 고르면
    /// <b>그 자리에서</b> 창이 바뀐다 — 다시 켜지 않아도 된다.
    /// </remarks>
    private UIElement SizeRow()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new GameButton("◀", () => StepSize(-1), BandStyle.Button, StepWidth));
        row.Children.Add(Value($"화면 {GameSettings.WindowSize.Name}"));
        row.Children.Add(new GameButton("▶", () => StepSize(+1), BandStyle.Button, StepWidth));
        return row;
    }

    /// <summary>
    /// 그 크기가 화면(작업 표시줄을 뺀 자리)에 들어가는지. 전체 화면은 늘 들어간다.
    /// </summary>
    /// <remarks>
    /// 화면보다 큰 창을 고르면 제목 줄과 햄버거가 화면 밖으로 밀려나 설정 창을 다시 열 수 없었다 — 그런 크기는 아예 못 고르게 한다.
    /// </remarks>
    public static bool Fits(int width, int height)
    {
        var area = SystemParameters.WorkArea;
        return width == 0 || (width <= area.Width && height <= area.Height);
    }

    /// <summary>화면에 들어가는 가장 큰 창 크기의 차례. 하나도 없으면 가장 작은 것.</summary>
    private static int LargestFitting()
    {
        int best = 0;
        for (int i = 0; i < GameSettings.Resolutions.Length; i++)
        {
            var (_, w, h) = GameSettings.Resolutions[i];
            if (w > 0 && Fits(w, h)) best = i;
        }
        return best;
    }

    /// <summary>크기를 한 칸 옮기고 그 자리에서 창에 먹인다. 끝에서 다시 처음으로 돌고, 화면에 안 들어가는 크기는 건너뛴다.</summary>
    private void StepSize(int by)
    {
        int count = GameSettings.Resolutions.Length, at = GameSettings.Resolution;
        for (int tried = 0; tried < count; tried++)
        {
            at = (at + by + count) % count;
            var (_, w, h) = GameSettings.Resolutions[at];
            if (Fits(w, h)) break;
        }
        GameSettings.Resolution = at;
        _sizeRow.Child = SizeRow();
        Apply(Owner);
    }

    /// <summary>
    /// 고른 크기를 창에 먹인다. 창을 처음 띄울 때도 이 손을 쓴다.
    /// </summary>
    /// <remarks>
    /// 폭이 0 이면 전체 화면이다 — 테 없는 최대화로 낸다. 창 크기로 돌아올 때는
    /// 최대화를 풀고 크기를 박은 뒤 화면 한가운데로 다시 앉힌다.
    /// </remarks>
    public static void Apply(Window? window)
    {
        if (window == null) return;

        // 저장된 크기가 화면보다 크면(예전 판에서 골랐거나 모니터를 바꿨으면) 들어가는 가장 큰 크기로 줄여 적는다.
        if (GameSettings.WindowSize is var (_, w0, h0) && !Fits(w0, h0)) GameSettings.Resolution = LargestFitting();

        var (_, width, height) = GameSettings.WindowSize;

        // 화면 밖 시험(CDS_OFFSCREEN)은 화면 밖(-8000)에 그대로 둔다 — 가운데로 앉히거나 최대화하면 사람 화면에 뜬다.
        // 최대화로 적힌 크기면 예전 기본(1200x800)으로 선다.
        if (OffscreenTest.Enabled)
        {
            window.WindowState = WindowState.Normal;
            window.Width = width == 0 ? 1200 : width;
            window.Height = width == 0 ? 800 : height;
            window.Left = OffscreenHarness.OffscreenLeft;
            window.Top = OffscreenHarness.OffscreenTop;
            return;
        }

        if (width == 0)
        {
            window.WindowState = WindowState.Maximized;
            return;
        }

        window.WindowState = WindowState.Normal;
        window.Width = width;
        window.Height = height;

        // 크기를 키우면 창이 화면 밖으로 밀려날 수 있다. 가운데로 다시 앉힌다.
        var area = SystemParameters.WorkArea;
        window.Left = area.Left + (area.Width - width) / 2;
        window.Top = area.Top + (area.Height - height) / 2;
    }

    private void StepBgm(int by)
    {
        GameSettings.BgmVolume += by;
        _bgm.Volume = GameSettings.BgmVolume / (double)GameSettings.MaxVolume;
        _bgmVolRow.Child = VolumeRow("배경음악", GameSettings.BgmVolume, StepBgm);
    }

    private void StepSfx(int by)
    {
        GameSettings.SfxVolume += by;
        _sfxVolRow.Child = VolumeRow("효과음  ", GameSettings.SfxVolume, StepSfx);
    }

    /// <summary>
    /// 해상 지도 배율 한 줄 — <c>◀ 지도 0.75 ▶</c> 로 0.25 씩 0.5~1.5 를 오간다. 끝에서 멈춘다.
    /// </summary>
    private UIElement MapRow()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new GameButton("◀", () => StepMap(-1), BandStyle.Button, StepWidth));
        row.Children.Add(Value($"지도 {GameSettings.MapScale:0.00}"));
        row.Children.Add(new GameButton("▶", () => StepMap(+1), BandStyle.Button, StepWidth));
        return row;
    }

    /// <summary>배율을 한 칸 옮기고 지도에 곧바로 먹인다.</summary>
    private void StepMap(int by)
    {
        double next = GameSettings.MapScale + by * GameSettings.MapScaleStep;
        GameSettings.MapScale = next;
        _mapRow.Child = MapRow();
        _onMapScale?.Invoke(GameSettings.MapScale);
    }

    /// <param name="onMapScale">해상 지도 배율을 바꿨을 때 지도에 먹이는 손.</param>
    public static void Show(Window owner, BgmPlayer bgm, Action<double>? onMapScale = null) =>
        new SettingsDialog(bgm, onMapScale) { Owner = owner }.ShowDialog();
}
