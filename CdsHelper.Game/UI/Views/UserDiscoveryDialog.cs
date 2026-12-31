using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CdsHelper.Game.Local.Helpers;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 사람이 지어 넣는 발견물(<see cref="UserDiscoveries"/>)을 짓고 고치고, 파일 하나로 내보내고 불러오는 창 — 원본에 없는 것이다.
/// </summary>
/// <remarks>
/// 왼쪽은 지어 둔 것 목록, 오른쪽은 고를 때 채우는 칸이다. 자리는 「지도에서 고르기…」가 세계 지도를 띄워
/// 드래그로 잡는다(<see cref="DiscoveryAreaPicker"/>). 그림은 사진을 골라 발견물 그림처럼 바꿔(<see cref="DiscoveryStillFilter"/>) 넣는다.
/// 장면은 한 줄에 하나 — 「화자: 대사」, 「[그림]」, 「[발견]」(뒤에 글을 붙이면 그 글로 알린다).
///
/// 목록 맨 위의 「(예제) 돌묵상어」는 앱에 실린 돌묵상어를 칸 모양으로 옮긴 것이다 — 보기만 하고 적거나 내보내지 않는다.
/// 비밀번호를 걸고 적으면 잠긴다 — 불러온 사람도 그 비밀번호로 「잠금 풀기」를 해야 고칠 수 있다(<see cref="UserDiscoveries.LockOf"/>).
///
/// 「아이템」 탭은 사람이 지어 넣는 아이템(<see cref="UserItems"/>)을 짓고 고친다 — 발견물과 따로 저장하고, 장면의 「[아이템] 이름」 줄로 준다.
/// 그림은 끌고 굴려 120x120 자리를 고른다(<see cref="CropBox"/>, 초상화 넣기 창의 자르기). 발견물을 내보내면 장면이 주는 아이템이 파일에 함께 담긴다.
/// </remarks>
public sealed class UserDiscoveryDialog : GameWindow
{
    /// <summary>자리를 고를 세계 지도. 지도를 못 읽었으면 null.</summary>
    private readonly Func<DiscoveryAreaPicker.Map?>? _map;

    private readonly ListBox _list = new() { Width = 220, Margin = new Thickness(10, 6, 6, 10) };

    /// <summary>목록 차례 고르기(요청) — 고른 것은 설정에 남는다.</summary>
    private readonly ComboBox _sort = new() { Margin = new Thickness(10, 10, 6, 0) };

    /// <summary>차례만 바꾸는 중 — 고른 줄이 다시 잡혀도 칸을 다시 채우지 않는다(적던 글이 날아간다).</summary>
    private bool _sorting;
    private readonly StackPanel _form = new() { Margin = new Thickness(6, 10, 10, 4) };

    /// <summary>「힌트」 탭 — 힌트가 있는지와 힌트 · 힌트를 실을 책 · 술집 소문.</summary>
    private readonly StackPanel _hints = new() { Margin = new Thickness(6, 10, 10, 4) };

    /// <summary>힌트가 있는지 — 없으면 힌트 · 책 · 소문을 안 내고, 처음부터 열린 것을 확률로만 만난다(원본 크라켄처럼).</summary>
    private readonly CheckBox _hasHint = new() { Content = "힌트 있음", VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.Bold };

    /// <summary>힌트 탭에서 「힌트 있음」을 풀면 꺼지는 줄들.</summary>
    private readonly List<UIElement> _hintParts = [];

    /// <summary>「출처 · 공유」 탭 — 출처 · 만든 이 · 라이선스 · 비밀번호. 발견물 칸과 따로 둔다.</summary>
    private readonly StackPanel _share = new() { Margin = new Thickness(6, 10, 10, 4) };
    private readonly TextBlock _status = new() { Margin = new Thickness(10, 4, 10, 8), TextWrapping = TextWrapping.Wrap };
    private readonly Image _picture = new() { Width = 160, Height = 120, Stretch = Stretch.Uniform };

    private readonly TextBox _name = Box(), _reward = Box(), _x1 = Box(60), _y1 = Box(60), _x2 = Box(60), _y2 = Box(60), _chance = Box(60);
    private readonly ComboBox _category = new() { Width = 160 };
    private readonly CheckBox _land = new() { Content = "육지", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly CheckBox _open = new() { Content = "처음부터 열림(힌트 없이도 발견)", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly TextBox _hintName = Box(), _hintGrade = Box(60), _hintCategory = Box(60), _hintFunds = Box(), _hintDeadline = Box(60);
    private readonly TextBox _hintText = Area(60), _book = Box(), _description = Area(60);

    /// <summary>
    /// 술집 소문 벌들 — 벌마다 「소문 도시」 · 「소문 글」 두 줄이다. 원본 소문 표처럼 도시마다 다른 글을 둘 수 있게
    /// 「소문 더하기」로 늘리고 「소문 빼기」로 뺀다(<see cref="UserDiscoveries.Entry.Rumors"/>).
    /// </summary>
    private readonly StackPanel _rumorPanel = new();
    private readonly List<RumorRow> _rumorRows = [];

    /// <summary>소문 한 벌의 칸 — 도시는 이름으로 보이고 「도시 고르기…」로만 바꾼다. 번호는 <see cref="Ids"/> 가 든다.</summary>
    private sealed class RumorRow(TextBlock number, TextBox cities, TextBox text, Button[] buttons, UIElement panel)
    {
        public List<int> Ids { get; set; } = [];
        public TextBlock Number { get; } = number;
        public TextBox Cities { get; } = cities;
        public TextBox Text { get; } = text;
        public Button[] Buttons { get; } = buttons;
        public UIElement Panel { get; } = panel;
    }

    /// <summary>칸을 고칠 수 있는지 — 나중에 더한 소문 줄도 이것을 따른다.</summary>
    private bool _editable;

    /// <summary>자리 칸을 게임 위도 · 경도로 옮겨 보인다.</summary>
    private readonly TextBlock _where = new() { Margin = new Thickness(90, 0, 0, 6), Foreground = Brushes.DarkSlateBlue };
    private readonly TextBox _scene = Area(120), _credit = Area(40), _author = Box();
    private readonly ComboBox _license = new() { Width = 160, IsEditable = true };
    private readonly PasswordBox _password = new() { Width = 160, Margin = new Thickness(0, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock _lockState = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };

    /// <summary>「출처 · 공유」 탭 — 클라우드 공유 상태(내가 올린 것 · 몇 판 · 올린 뒤 고침 / 받은 남의 것).</summary>
    private readonly TextBlock _shareState = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 520 };

    /// <summary>책 표 · 도시 이름을 볼 게임. 없으면 책 고르기 창이 비어 뜬다.</summary>
    private readonly Engine.Game? _game;

    /// <summary>이 창을 연 동안 비밀번호로 푼 발견물.</summary>
    private readonly HashSet<string> _unlocked = [];

    /// <summary>예제를 보고 있는지 — 적기 · 지우기 · 내보내기를 막는다.</summary>
    private bool _example;

    /// <summary>「비밀번호 빼기」를 눌렀는지 — 다음 「저장」에서 잠금을 걷는다.</summary>
    private bool _dropLock;

    /// <summary>칸을 고치는 단추들 — 예제 · 잠긴 것을 볼 때 끈다.</summary>
    private readonly List<Button> _editors = [];
    private readonly Button _save, _remove, _export, _upload, _unlock, _unlockDrop;

    /// <summary>열 때 고를 발견물 — <see cref="Show"/> 가 넣는다.</summary>
    private string? _startPick;

    private UserDiscoveries.Entry? _editing;
    private (uint[] Bgra, int Width, int Height)? _newPicture;

    /// <summary>갈아 넣을 동영상 — null 이면 그대로, 빈 글이면 뺀다.</summary>
    private string? _newMovie;
    private readonly TextBlock _movie = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Width = 320 };

    // ── 맨 위 탭 ──
    private readonly TabControl _top = new() { Margin = new Thickness(6, 6, 6, 6) };
    private readonly TabItem _fleetTab = new() { Header = "함대" };
    private readonly TabItem _shipTab = new() { Header = "선박" };
    private FleetPanel? _fleets;
    private ShipPanel? _ships;

    // ── 「아이템」 탭 ──
    private readonly TabControl _tabs = new() { Margin = new Thickness(6, 10, 10, 4) };
    private readonly ListBox _itemList = new() { Width = 170, Margin = new Thickness(0, 0, 10, 0) };
    private readonly TextBox _itemName = Box(), _itemBuy = Box(90), _itemSell = Box(90), _itemEffect = Box(60), _itemAuthor = Box();
    private readonly TextBox _itemDescription = Area(60);
    private readonly ComboBox _itemCategory = new() { Width = 160 };

    /// <summary>아이템 그림의 배경 — 양피지(기본) · 없음. 고르면 그림 칸 바탕도 그것으로 보인다.</summary>
    private readonly ComboBox _itemBackdrop = new() { Width = 160 };

    /// <summary>아이템 그림 — 120x120 을 두 배로 보이며 끌고 굴려 자리를 고른다. 남는 자리는 투명이다.</summary>
    private readonly CropBox _itemPicture = new(UserItems.PictureWidth, UserItems.PictureHeight, 2, Brushes.Transparent);

    /// <summary>아이템 칸이 비었을 때(고른 아이템이 없을 때) 끄는 것들.</summary>
    private readonly List<UIElement> _itemParts = [];

    /// <summary>「장면에 넣기」 — 발견물 장면을 고치는 단추라 예제 · 잠긴 발견물을 볼 때 함께 꺼진다(<see cref="Edit"/>).</summary>
    private Button? _itemToScene;

    private UserItems.Entry? _itemEditing;

    /// <summary>「그림 빼기」를 눌렀는지 — 다음 「아이템 저장」에서 그림을 뺀다.</summary>
    private bool _itemDropPicture;

    public UserDiscoveryDialog(Func<DiscoveryAreaPicker.Map?>? map, Engine.Game? game = null)
    {
        _map = map;
        _game = game;
        Title = "커스텀 발견물";
        Width = 1120;
        Height = 860;
        Background = Brushes.White;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        foreach (string name in DiscoveryTable.CategoryNames) _category.Items.Add(name);
        foreach (string license in UserDiscoveries.Licenses) _license.Items.Add(license);

        _form.Children.Add(Line("이름", _name, Label("갈래"), _category, Label("보수"), _reward));
        _form.Children.Add(Line("자리 X1", _x1, Label("Y1"), _y1, Label("X2"), _x2, Label("Y2"), _y2, _land,
                                Edit("지도에서 고르기…", () => PickArea())));
        _form.Children.Add(_where);
        foreach (var box in new[] { _x1, _y1, _x2, _y2 }) box.TextChanged += (_, _) => ShowWhere();
        _form.Children.Add(Line("확률", _chance, Label("분의 1"), _open));
        _hints.Children.Add(Line("힌트", _hasHint));
        _hints.Children.Add(new TextBlock
        {
            Margin = new Thickness(90, 0, 0, 8), Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap,
            Text = "힌트가 없는 발견물도 있습니다(원본 크라켄). 체크를 풀면 힌트 · 책 · 소문을 게임에 내지 않고, 적어 둔 값은 그대로 둡니다."
                   + " 힌트가 없으면 「발견물」 탭의 「처음부터 열림」을 켜야 확률로 만날 수 있습니다.",
        });
        foreach (var part in new UIElement[]
                 {
                     Line("힌트 이름", _hintName, Label("등급(1~3)"), _hintGrade, Label("갈래"), _hintCategory,
                          Label("자금"), _hintFunds, Label("기한(년)"), _hintDeadline),
                     Line("힌트 글", _hintText),
                     Line("힌트를 실을 책", _bookNo, _book, Edit("책 고르기…", PickBook)),
                     _rumorPanel,
                     Line("", Edit("소문 더하기", AddRumor)),
                     new TextBlock
                     {
                         Margin = new Thickness(90, 0, 0, 8), Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, Width = 720,
                         HorizontalAlignment = HorizontalAlignment.Left,
                         Text = "도시마다 다른 소문을 들려주려면 「소문 더하기」로 소문을 늘리고, 소문마다 도시(넷까지)와 글을 고르세요."
                                + " 술집은 그 도시가 든 소문을 먼저 들려주고, 없으면 다른 소문의 도시를 「~에서 비슷한 소문을 들은 적이 있네」처럼 알려 줍니다.",
                     },
                 })
        {
            _hintParts.Add(part);
            _hints.Children.Add(part);
        }
        _hasHint.Checked += (_, _) => ShowHintParts();
        _hasHint.Unchecked += (_, _) => ShowHintParts();
        _form.Children.Add(Line("설명", _description));
        // 그림 · 동영상은 장면 위에 — 여기서 올린 것을 아래 장면의 「[그림]」 · 「[동영상]」 줄이 띄운다.
        var pick = Edit("그림 고르기…", PickPicture);
        pick.VerticalAlignment = VerticalAlignment.Top;
        _form.Children.Add(Line("그림", new Border { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Child = _picture }, pick));
        _form.Children.Add(Line("동영상", _movie, Edit("동영상 고르기…", PickMovie), Edit("동영상 빼기", DropMovie)));
        _form.Children.Add(Line("장면", _scene));
        _form.Children.Add(new TextBlock
        {
            Margin = new Thickness(90, 0, 0, 6), Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, Width = 720,
            HorizontalAlignment = HorizontalAlignment.Left,
            Text = "한 줄에 하나 — 「부관: 제독！ 저기를 보십시오．」 · 「아이누 촌장(남 123): 잘 오셨소．」(초상화를 붙인 화자 — 아래 「초상화 고르기…」로 보면서 고릅니다) · 「[그림]」 · 「[동영상]」 · 「[발견]」(뒤에 글을 붙이면 그 글로 알립니다, 비우면 「~을 발견했다！」)\n"
                   + "싸우려면 「[육상전] 인물 이름 상대 100~139 아군 70 그림 3」(아래 「육상전 넣기…」로 만듭니다)이나"
                   + " 「[해전] 터키 해군 제독 인물 이름 배 갤리온,다우x2」(아래 「해전 넣기…」로 만듭니다. 제독 · 배는 빼도 되고, 바다 괴물도 됩니다)이나 「[일기토] 인물 이름 무대 모래」(아래 「일기토 넣기…」로 만듭니다) — 그 아래 줄은 이겼을 때,"
                   + " 「[놓쳤을 때]」 아래 줄은 졌을 때입니다. 놓치면 다음에 또 만나고, 「[게임 오버]」를 두면 게임이 끝납니다."
                   + " 「[아이템] 이름」은 아이템을 줍니다(아래 「아이템 넣기…」로 고릅니다). 「[그림]」 · 「[동영상]」은 위에서 올린 것을 띄웁니다."
                   + " 「[효과음] 번호」는 효과음을 냅니다(아래 「효과음 넣기…」로 들어 보고 고릅니다)."
                   + " 「[날짜 경과] 5~9」는 미케네 발굴처럼 날짜를 넘깁니다(「5」면 5일, 「5~9」면 그 사이에서 굴립니다)."
                   + " 「[미니게임] 낚시 게임」은 미니게임을 한 판 합니다(아래 「미니게임 넣기…」로 고릅니다). 육상전처럼 그 아래 줄은 이겼을 때, 「[놓쳤을 때]」 아래 줄은 졌을 때입니다. 지면 그 자리를 벗어났다 다시 와서 또 할 수 있고, 「[게임 오버]」를 두면 게임이 끝납니다."
                   + " 「(예제) 파르테논 신전」을 보세요.",
        });
        // 장면에 줄을 넣는 단추들 — 장면 칸 옆에 두면 창 밖으로 잘려 아래 줄에 둔다.
        _form.Children.Add(new WrapPanel
        {
            Margin = new Thickness(90, 0, 0, 8), Width = 720, HorizontalAlignment = HorizontalAlignment.Left,
            Children =
            {
                // 화자 초상화 — 커서 줄의 대사에 얼굴을 붙인다(인물 표에 없는 화자도 그 얼굴 · 이름으로 선다, 요청).
                Edit("초상화 고르기…", () => { if (PortraitPickerDialog.ApplyToLine(this, _scene, _game?.Faces) is { } said) Tell(said); }),
                Edit("아이템 넣기…", InsertItem), Edit("육상전 넣기…", InsertLand), Edit("해전 넣기…", InsertSea), Edit("일기토 넣기…", InsertDuel), Edit("미니게임 넣기…", InsertMinigame), Edit("효과음 넣기…", InsertSound), Edit("날짜 경과 넣기", InsertDays),
            },
        });
        _share.Children.Add(Line("출처", _credit));
        _share.Children.Add(new TextBlock
        {
            Margin = new Thickness(90, 0, 0, 6), Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap,
            Text = "그림 · 글을 어디서 가져왔는지와 그 라이선스를 적어 주세요.",
        });
        _share.Children.Add(Line("만든 이", _author, Label("닉네임이나 이름")));
        _share.Children.Add(Line("라이선스", _license));
        if (DiscoveryShare.Available) _share.Children.Add(Line("클라우드", _shareState));
        _unlock = Push("잠금 풀기", Unlock);
        _unlockDrop = Push("비밀번호 빼기", DropLock);
        _share.Children.Add(Line("비밀번호", _password, _unlock, _unlockDrop, _lockState));
        _share.Children.Add(new TextBlock
        {
            Margin = new Thickness(90, 0, 0, 6), Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap,
            Text = "비밀번호를 적고 「저장」하면 잠깁니다. 잠긴 발견물은 내보내 다른 분이 불러와도 게임에는 나오지만, 비밀번호 없이는 고칠 수 없습니다."
                   + " 비밀번호는 파일에 남기지 않으니 잊지 마세요.",
        });

        var bar = new WrapPanel { Margin = new Thickness(10, 0, 10, 0) };
        _save = Push("저장", Save);
        _remove = Push("지우기", Remove);
        _export = Push("내보내기…", Export);
        bar.Children.Add(Push("새 발견물", Add));
        bar.Children.Add(Push("복제", Duplicate));
        bar.Children.Add(_save);
        bar.Children.Add(_remove);
        bar.Children.Add(_export);
        bar.Children.Add(Push("불러오기…", Import));
        // 클라우드 공유 — 받는 곳이 있는 판(릴리즈)만 단추를 낸다.
        _upload = Push("클라우드에 올리기…", Upload);
        if (DiscoveryShare.Available)
        {
            bar.Children.Add(_upload);
            bar.Children.Add(Push("공유 발견물…", OpenShared));
        }

        var body = new DockPanel();
        foreach (string order in new[] { "이름 오름차순", "이름 내림차순", "ID 오름차순", "ID 내림차순", "힌트 이름 오름차순", "힌트 이름 내림차순" }) _sort.Items.Add(Lang.T(order));
        _sort.SelectedIndex = Local.Settings.GameSettings.UserDiscoverySort;
        _sort.SelectionChanged += (_, _) => { Local.Settings.GameSettings.UserDiscoverySort = _sort.SelectedIndex; Resort(); };
        var side = new DockPanel();
        DockPanel.SetDock(_sort, Dock.Top);
        side.Children.Add(_sort);
        side.Children.Add(_list);
        DockPanel.SetDock(side, Dock.Left);
        body.Children.Add(side);
        var tabs = _tabs;
        tabs.Items.Add(new TabItem { Header = "발견물", Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _form } });
        tabs.Items.Add(new TabItem { Header = "힌트", Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _hints } });
        tabs.Items.Add(new TabItem { Header = "아이템", Content = ItemPage() });
        tabs.Items.Add(new TabItem { Header = "출처 · 공유", Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _share } });
        body.Children.Add(tabs);

        var page = new DockPanel();
        DockPanel.SetDock(_status, Dock.Bottom);
        DockPanel.SetDock(bar, Dock.Bottom);
        page.Children.Add(_status);
        page.Children.Add(bar);
        page.Children.Add(body);
        // 맨 위 탭 — 발견물 · 함대 · 선박을 만드는 화면(요청). 함대 · 선박 칸은 처음 펼칠 때 만든다.
        _top.Items.Add(new TabItem { Header = "발견물", Content = page });
        _top.Items.Add(_fleetTab);
        _top.Items.Add(_shipTab);
        _top.SelectionChanged += (_, e) => { if (e.OriginalSource != _top) return; if (_fleetTab.IsSelected) ShowFleets(); else if (_shipTab.IsSelected) ShowShips(); };
        Content = _top;
        Closing += (_, e) =>
        {
            if (_fleets is { Dirty: true })
            {
                _fleetTab.IsSelected = true;
                if (e.Cancel = !_fleets.MayLeave()) return;
            }
            if (_ships is not { Dirty: true }) return;
            _shipTab.IsSelected = true;
            e.Cancel = !_ships.MayLeave();
        };

        _list.SelectionChanged += (_, _) => { if (!_sorting && _list.SelectedItem is ListBoxItem { Tag: string uuid }) Show(uuid); };
        _book.TextChanged += (_, _) => ShowBookNo();
        _itemList.SelectionChanged += (_, _) => { if (_itemList.SelectedItem is ListBoxItem { Tag: string uuid }) ShowItem(uuid); };
        Loaded += (_, _) =>
        {
            Refresh(_startPick);
            RefreshItems(null);
            Tell(Local.Settings.GameSettings.ExtraDiscoveries ? "" : "모드 「추가 발견물」이 꺼져 있어 지은 발견물이 게임에 안 나옵니다.");
        };
    }

    private static TextBox Box(double width = 160) => new() { Width = width, Margin = new Thickness(0, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };

    private static TextBox Area(double height) => new()
    {
        Width = 720, Height = height, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    };

    private static TextBlock Label(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };

    private static Button Push(string text, Action act)
    {
        var button = new Button { Content = text, Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 4, 6, 4) };
        button.Click += (_, _) => act();
        return button;
    }

    /// <summary>칸을 고치는 단추 — 예제 · 잠긴 것을 볼 때 함께 꺼진다.</summary>
    private Button Edit(string text, Action act)
    {
        var button = Push(text, act);
        _editors.Add(button);
        return button;
    }

    private IEnumerable<TextBox> Boxes =>
    [
        _name, _reward, _x1, _y1, _x2, _y2, _chance, _hintName, _hintGrade, _hintCategory, _hintFunds, _hintDeadline,
        _hintText, _book, _description, _scene, _credit, _author, .. _rumorRows.Select(r => r.Text),
    ];

    /// <summary>칸을 고칠 수 있게 하거나 읽기만 하게 둔다 — 읽기만 해도 글은 골라 베낄 수 있다.</summary>
    private void SetEditable(bool on)
    {
        _editable = on;
        foreach (var box in Boxes) box.IsReadOnly = !on;
        foreach (var button in _rumorRows.SelectMany(r => r.Buttons)) button.IsEnabled = on;
        _category.IsEnabled = _land.IsEnabled = _open.IsEnabled = _license.IsEnabled = _hasHint.IsEnabled = on;
        foreach (var button in _editors) button.IsEnabled = on;
        _save.IsEnabled = on;
        _remove.IsEnabled = _export.IsEnabled = !_example;
        _upload.IsEnabled = !_example && !Others;
        ShowShareState();

        bool locked = _editing is { } e && UserDiscoveries.IsLocked(e);
        _password.IsEnabled = !_example;
        _unlock.IsEnabled = !_example && locked && !on;
        _unlockDrop.IsEnabled = on && locked;
        _lockState.Text = _example ? "예제는 고칠 수 없습니다"
            : Others ? "다른 분이 올린 발견물이라 고칠 수 없습니다"
            : !locked ? "잠기지 않음"
            : on ? "잠금 풀림 — 고칠 수 있습니다" : "잠김 — 비밀번호를 적고 「잠금 풀기」를 눌러 주세요";
    }

    /// <summary>고르고 있는 것이 「공유 발견물」에서 받은 남의 것인지 — 고칠 수 없고 「복제」해서 고친다.</summary>
    private bool Others => !_example && _editing is { } e && DiscoveryShare.IsOthers(e.Uuid);

    /// <summary>「클라우드」 줄 — 공유 상태를 적는다.</summary>
    private void ShowShareState()
    {
        if (_example || _editing is not { } e) { _shareState.Text = ""; return; }
        _shareState.Text = DiscoveryShare.StateOf(e.Uuid) switch
        {
            { Mine: false } st => $"다른 분이 올린 발견물(v{st.Rev})을 받은 것입니다 — 고칠 수 없습니다. 고쳐 쓰려면 「복제」로 내 발견물을 만들어 주세요."
                                  + " 새 버전은 「공유 발견물」 창에서 받습니다.",
            { Mine: true } st when DiscoveryShare.ChangedSinceUpload(e.Uuid) => $"내가 올린 발견물(v{st.Rev}) — 올린 뒤 고친 것이 있습니다. 「클라우드에 올리기…」로 새 버전을 올려 주세요.",
            { Mine: true } st => $"내가 올린 발견물(v{st.Rev}) — 올린 그대로입니다.",
            _ => "아직 올리지 않았습니다.",
        };
    }

    /// <summary>「힌트 있음」을 풀면 힌트 줄들을 흐리게 — 값은 그대로 둔다.</summary>
    private void ShowHintParts()
    {
        foreach (var part in _hintParts) part.Opacity = _hasHint.IsChecked == true ? 1 : 0.4;
    }

    private static StackPanel Line(string head, params UIElement[] parts)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3) };
        line.Children.Add(new TextBlock { Text = head, Width = 90, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 0, 0) });
        foreach (var part in parts) line.Children.Add(part);
        return line;
    }

    private void Tell(string text) => _status.Text = text;

    /// <summary>목록을 다시 채우고 그 UUID 를 고른다.</summary>
    private void Refresh(string? pick)
    {
        Fill();
        var items = _list.Items.OfType<ListBoxItem>().ToList();
        // 고를 것이 없으면 지어 둔 첫 것, 그것도 없으면 예제다.
        _list.SelectedItem = items.FirstOrDefault(i => (string)i.Tag == pick)
                             ?? items.Skip(UserDiscoveries.Examples.Count).FirstOrDefault() ?? items[0];
    }

    /// <summary>차례만 바꾼다 — 고른 줄은 그대로 두고 적던 칸도 안 건드린다.</summary>
    private void Resort()
    {
        string? pick = (_list.SelectedItem as ListBoxItem)?.Tag as string;
        _sorting = true;
        try
        {
            Fill();
            _list.SelectedItem = _list.Items.OfType<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == pick);
            if (_list.SelectedItem != null) _list.ScrollIntoView(_list.SelectedItem);
        }
        finally { _sorting = false; }
    }

    /// <summary>목록 줄을 고른 차례(<see cref="_sort"/>)로 짓는다. 예제는 늘 맨 위다.</summary>
    private void Fill()
    {
        _list.Items.Clear();
        // 맨 위는 예제 — 무엇을 어떻게 적는지 보라고 둔다.
        foreach (var (example, _, _) in UserDiscoveries.Examples)
            _list.Items.Add(new ListBoxItem { Content = $"(예제) {example.Name}", Tag = example.Uuid, FontStyle = FontStyles.Italic });
        // 힌트 이름 차례면 줄도 힌트 이름으로 보인다(요청) — 힌트가 없는 것은 맨 아래다.
        bool byHint = _sort.SelectedIndex >= 4;
        // 두 이름이 다 보이게 목록을 넓히고, 오른쪽 칸이 안 잘리게 창도 그만큼 넓힌다.
        double wide = byHint ? 340 : 220;
        if (WindowState == WindowState.Normal) Width = Math.Min(Width + wide - _list.Width, SystemParameters.WorkArea.Width);
        _list.Width = wide;
        var rows = _sort.SelectedIndex switch
        {
            4 => UserDiscoveries.All.OrderBy(l => HintOf(l.Entry).Length == 0).ThenBy(l => HintOf(l.Entry), StringComparer.Ordinal).ThenBy(l => l.Numbers.Id),
            5 => UserDiscoveries.All.OrderBy(l => HintOf(l.Entry).Length == 0).ThenByDescending(l => HintOf(l.Entry), StringComparer.Ordinal).ThenBy(l => l.Numbers.Id),
            1 => UserDiscoveries.All.OrderByDescending(l => l.Entry.Name, StringComparer.Ordinal).ThenBy(l => l.Numbers.Id),
            2 => UserDiscoveries.All.OrderBy(l => l.Numbers.Id),
            3 => UserDiscoveries.All.OrderByDescending(l => l.Numbers.Id),
            _ => UserDiscoveries.All.OrderBy(l => l.Entry.Name, StringComparer.Ordinal).ThenBy(l => l.Numbers.Id),
        };
        foreach (var l in rows)
            _list.Items.Add(new ListBoxItem
            {
                Content = $"{l.Numbers.Id}  {(byHint ? HintLine(l.Entry) : l.Entry.Name)}" + (UserDiscoveries.IsLocked(l.Entry) ? "  🔒" : "") + ShareMark(l.Entry.Uuid),
                Tag = l.Entry.Uuid,
            });
    }

    /// <summary>그 발견물의 힌트 이름. 힌트가 없으면 빈 글.</summary>
    private static string HintOf(UserDiscoveries.Entry e) => e.HasHint ? e.HintName.Trim() : "";

    /// <summary>힌트 이름으로 볼 때의 줄 — 「힌트 이름 (발견물 이름)」.</summary>
    private static string HintLine(UserDiscoveries.Entry e) =>
        HintOf(e) is { Length: > 0 } hint ? $"{hint} ({e.Name})" : $"({Lang.T("힌트 없음")}) {e.Name}";

    /// <summary>화면 밖 시험(<c>CDS_USERSORT=0~5</c>) — 이름 칸에 글을 적어 두고 차례를 바꿔, 줄 차례와 적던 글이 남는지 낸다.</summary>
    internal string SortForTest(int order)
    {
        _name.Text += "*";
        string typed = _name.Text, picked = (_list.SelectedItem as ListBoxItem)?.Content as string ?? "-";
        _sort.SelectedIndex = order;
        var rows = _list.Items.OfType<ListBoxItem>().Skip(UserDiscoveries.Examples.Count).Select(i => (string)i.Content).ToList();
        return $"{_sort.SelectedItem} — {rows.Count}줄 {string.Join(" | ", rows.Take(4))} … {rows.LastOrDefault()} · 고른 줄 {picked.Split(' ')[0] == ((_list.SelectedItem as ListBoxItem)?.Content as string)?.Split(' ')[0]} · 적던 글 {typed == _name.Text}";
    }

    /// <summary>목록 표시 — ☁ 내가 올린 것(* 는 올린 뒤 고침), ⬇ 받은 남의 것.</summary>
    private static string ShareMark(string uuid) => DiscoveryShare.StateOf(uuid) switch
    {
        { Mine: false } => "  ⬇",
        { Mine: true } when DiscoveryShare.ChangedSinceUpload(uuid) => "  ☁*",
        { Mine: true } => "  ☁",
        _ => "",
    };

    private void Show(string uuid)
    {
        _newPicture = null;
        _newMovie = null;
        _dropLock = false;
        _password.Clear();
        _form.IsEnabled = _share.IsEnabled = _hints.IsEnabled = true;

        if (UserDiscoveries.ExampleOf(uuid) is { } shown)
        {
            _example = true;
            Fill(shown.Entry);
            _movie.Text = ExampleMovie(shown.Movie) is { } original
                ? $"{System.IO.Path.GetFileName(original)}  (원본 동영상 {shown.Movie}번)"
                : shown.Movie >= 0 ? $"(원본 동영상 {shown.Movie}번 — 이 PC 에서 파일을 못 찾았습니다)" : "(없음)";
            _picture.Source = shown.Picture >= 0 && DiscoveryStillFiles.TryGetBgra(shown.Picture, out int w, out int h) is { } bgra
                ? BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, bgra, w * 4) : null;
            SetEditable(false);
            Tell($"예제입니다 — 게임에 들어 있는 {shown.Entry.Name}을(를) 이 칸들로 옮긴 것입니다. 「복제」를 누르면 베껴서 고쳐 쓸 수 있습니다.");
            return;
        }

        if (UserDiscoveries.All.FirstOrDefault(l => l.Entry.Uuid == uuid) is not { } l) return;
        _example = false;
        var e = l.Entry;
        Fill(e);
        _movie.Text = l.MoviePath is { } clip
            ? $"{System.IO.Path.GetFileName(clip)}  ({new System.IO.FileInfo(clip).Length / 1048576.0:0.0}MB)" : "(없음)";
        _picture.Source = l.PicturePath is { } path ? LoadPicture(path) : null;
        SetEditable(!Others && (!UserDiscoveries.IsLocked(e) || _unlocked.Contains(e.Uuid)));
        Tell(Others
            ? $"다른 분이 올린 발견물입니다 — 고칠 수 없습니다. 「복제」하면 내 발견물로 베껴 고칠 수 있습니다. (발견물 {l.Numbers.Id}번)"
            : $"발견물 {l.Numbers.Id}번 · 힌트 {l.Numbers.Hint}번 · 그림 {l.Numbers.Picture}번 — UUID {e.Uuid}");
    }

    /// <summary>칸들을 그 발견물로 채운다.</summary>
    private void Fill(UserDiscoveries.Entry e)
    {
        _editing = e;
        _name.Text = e.Name;
        _category.SelectedIndex = Math.Clamp(e.Category, 0, _category.Items.Count - 1);
        _reward.Text = $"{e.Reward}";
        (_x1.Text, _y1.Text, _x2.Text, _y2.Text) = ($"{e.X1}", $"{e.Y1}", $"{e.X2}", $"{e.Y2}");
        _land.IsChecked = e.OnLand;
        _open.IsChecked = e.OpenAtStart;
        _chance.Text = $"{e.Chance}";
        _hasHint.IsChecked = e.HasHint;
        ShowHintParts();
        _hintName.Text = e.HintName;
        _hintGrade.Text = $"{e.HintGrade}";
        _hintCategory.Text = $"{e.HintCategory}";
        _hintFunds.Text = $"{e.HintFunds}";
        _hintDeadline.Text = $"{e.HintDeadline}";
        _hintText.Text = e.HintText;
        ShowRumors(UserDiscoveries.RumorsOf(e));
        // 더한 책을 가리키면 그 책의 지금 제목을 보인다(책 이름을 고쳤어도).
        _bookId = e.BookId;
        _book.Text = BookEdits.ByUuid(e.BookId) is { } linkedBook ? linkedBook.Title : e.Book;
        _bookIdTitle = _book.Text;
        ShowBookNo();
        _description.Text = e.Description;
        _scene.Text = string.Join("\n", (e.Lines ?? []).Select(SceneText));
        _credit.Text = e.Credit;
        _author.Text = e.Author;
        _license.Text = e.License.Length > 0 ? e.License : UserDiscoveries.DefaultLicense;
    }

    internal static BitmapImage? LoadPicture(string path)
    {
        try
        {
            var art = new BitmapImage();
            art.BeginInit();
            art.CacheOption = BitmapCacheOption.OnLoad;
            art.UriSource = new Uri(path);
            art.EndInit();
            art.Freeze();
            return art;
        }
        catch (Exception ex) when (ex is System.IO.IOException or NotSupportedException) { return null; }
    }

    /// <summary>
    /// 장면 「[아이템]」 줄의 글(번호나 UUID)을 보일 이름으로. 사람이 지은 아이템은 이름이 다른 아이템과 겹치면 UUID 를 뒤에 붙인다 —
    /// 그래야 다시 읽을 때(<see cref="ParseScene"/>) 그 아이템으로 돌아온다. 모르면 null.
    /// </summary>
    private string? ItemName(string text)
    {
        string s = text.Trim();
        if (UserItems.IsReference(s))
            return UserItems.ByUuid(s) is { } mine ? (UniqueItemName(mine.Entry.Name, s) ? mine.Entry.Name : $"{mine.Entry.Name} {s}") : null;
        return int.TryParse(s, out int n) && _game?.Items?.Find(n) is { Name.Length: > 0 } item ? item.Name : null;
    }

    /// <summary>그 이름이 앱에 실린 아이템과도, (그 UUID 말고) 다른 지은 아이템과도 안 겹치는지.</summary>
    private bool UniqueItemName(string name, string? uuid) =>
        (_game?.Items?.Find(name) is not { } built || built.Id >= UserItems.NumberBase)
        && !UserItems.All.Any(l => l.Entry.Uuid != uuid && l.Entry.Name == name);

    /// <summary>장면 「[아이템]」 줄에 적어 둘 글 — 앱에 실린 아이템은 번호, 지은 아이템은 UUID(다른 PC 로 옮겨도 그 아이템을 찾게).</summary>
    private string ItemRef(string what)
    {
        var uuid = System.Text.RegularExpressions.Regex.Match(what, @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
        if (uuid.Success) return uuid.Value;
        if (int.TryParse(what, out int n)) return UserItems.ById(n) is { } numbered ? numbered.Entry.Uuid : what;
        if (_game?.Items?.Find(what) is { } built && built.Id < UserItems.NumberBase) return $"{built.Id}";
        return UserItems.All.FirstOrDefault(l => l.Entry.Name == what) is { } mine ? mine.Entry.Uuid : what;
    }

    private string SceneText(UserDiscoveries.SceneLine line) => line.Kind switch
    {
        "picture" => "[그림]",
        "movie" => "[동영상]",
        "found" => line.Text.Length > 0 ? $"[발견] {line.Text}" : "[발견]",
        "battle" => $"[해전] {line.Text}",
        "land" => $"[육상전] {line.Text}",
        "duel" => $"[일기토] {line.Text}",
        "minigame" => $"[미니게임] {line.Text}",
        // 아이템은 번호로 들고 이름으로 보인다 — 「[아이템] 4」로는 무엇인지 모른다.
        "item" => $"[아이템] {ItemName(line.Text) ?? line.Text}",
        "gameover" => "[게임 오버]",
        // 효과음은 번호로 들고 「[효과음] 2 총격」처럼 라벨을 붙여 보인다.
        "sound" => UserDiscoveries.SoundPart(line.Text) is int part ? SoundPickerDialog.SceneLine(part) : $"[효과음] {line.Text}",
        "lose" => "[놓쳤을 때]",
        "days" => $"[날짜 경과] {line.Text}",
        _ => UserDiscoveries.SpokenText(line),
    };

    private List<UserDiscoveries.SceneLine> ParseScene(string text)
    {
        var lines = new List<UserDiscoveries.SceneLine>();
        foreach (string raw in text.Split('\n'))
        {
            string s = raw.Trim();
            if (s.Length == 0) continue;
            if (s == "[그림]") lines.Add(new("picture"));
            else if (s == "[동영상]") lines.Add(new("movie"));
            else if (s.StartsWith("[발견]")) lines.Add(new("found", null, s[4..].Trim()));
            else if (s.StartsWith("[해전]")) lines.Add(new("battle", null, s[4..].Trim() is { Length: > 0 } monster ? monster : "크라켄"));
            else if (s == "[놓쳤을 때]") lines.Add(new("lose"));
            else if (s.StartsWith("[육상전]")) lines.Add(new("land", null, s[5..].Trim()));
            else if (s.StartsWith("[일기토]")) lines.Add(new("duel", null, s[5..].Trim()));
            else if (s.StartsWith("[미니게임]")) lines.Add(new("minigame", null, s[6..].Trim()));
            else if (s.StartsWith("[아이템]"))
            {
                // 이름으로 적었으면 번호(지은 아이템은 UUID)로 바꿔 든다. 못 찾으면 적은 그대로 두고 「저장」에서 알린다.
                lines.Add(new("item", null, ItemRef(s[5..].Trim())));
            }
            else if (s == "[게임 오버]") lines.Add(new("gameover"));
            else if (s.StartsWith("[날짜 경과]")) lines.Add(new("days", null, s[7..].Trim()));
            else if (s.StartsWith("[효과음]"))
            {
                // 라벨은 보이기만 하는 것 — 번호만 든다. 번호가 없으면 적은 그대로 두고 「저장」에서 알린다.
                string what = s[5..].Trim();
                lines.Add(new("sound", null, UserDiscoveries.SoundPart(what) is int part ? $"{part}" : what));
            }
            else lines.Add(UserDiscoveries.ParseSpoken("say", s));
        }
        return lines;
    }

    /// <summary>칸들을 거둔다. 어긋난 칸이 있으면 null 이고 까닭을 아래에 적는다.</summary>
    private UserDiscoveries.Entry? Collect()
    {
        if (_editing is not { } e) return null;
        int? N(TextBox box, string what)
        {
            if (int.TryParse(box.Text.Trim(), out int v)) return v;
            Tell($"{what}에 수를 적어 주세요.");
            return null;
        }
        if (string.IsNullOrWhiteSpace(_name.Text)) { Tell("이름이 비었습니다."); return null; }
        if (N(_reward, "보수") is not { } reward || N(_x1, "X1") is not { } x1 || N(_y1, "Y1") is not { } y1
            || N(_x2, "X2") is not { } x2 || N(_y2, "Y2") is not { } y2 || N(_chance, "확률") is not { } chance
            || N(_hintGrade, "힌트 등급") is not { } grade || N(_hintCategory, "힌트 갈래") is not { } hintCategory
            || N(_hintFunds, "힌트 자금") is not { } funds || N(_hintDeadline, "힌트 기한") is not { } deadline)
            return null;
        var rumors = new List<UserDiscoveries.RumorEntry>();
        for (int i = 0; i < _rumorRows.Count; i++)
        {
            var row = _rumorRows[i];
            string text = row.Text.Text.Trim();
            if (text.Length == 0 && row.Ids.Count == 0) continue;   // 빈 벌은 버린다
            if (row.Ids.Count > RumorTable.CitySlots) { Tell($"소문 {i + 1}: 도시는 넷까지입니다."); return null; }
            if (row.Ids.Count == 0) { Tell($"소문 {i + 1}: 들려줄 도시를 골라 주세요 — 「도시 고르기…」."); return null; }
            if (text.Length == 0) { Tell($"소문 {i + 1}: 소문 글이 비었습니다."); return null; }
            rumors.Add(new([.. row.Ids], text));
        }

        return UserDiscoveries.Normalized(e with
        {
            Name = _name.Text.Trim(), Category = Math.Max(0, _category.SelectedIndex), Reward = Math.Max(0, reward),
            OnLand = _land.IsChecked == true, OpenAtStart = _open.IsChecked == true,
            X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Chance = Math.Max(1, chance),
            HintName = _hintName.Text.Trim(), HintGrade = Math.Clamp(grade, 1, 3), HintCategory = Math.Max(0, hintCategory),
            HintFunds = Math.Max(0, funds), HintDeadline = Math.Max(1, deadline), HintText = _hintText.Text.Trim(),
            Rumors = rumors, Book = _book.Text.Trim(), BookId = _book.Text == _bookIdTitle ? _bookId : "",
            Description = _description.Text.Trim(), Lines = ParseScene(_scene.Text),
            Credit = _credit.Text.Trim(), Author = _author.Text.Trim(),
            License = _license.Text.Trim() is { Length: > 0 } license ? license : UserDiscoveries.DefaultLicense,
            HasHint = _hasHint.IsChecked == true,
        });
    }

    /// <summary>지난번에 적은 만든 이 — 같은 사람이 여럿 짓는 일이 많다.</summary>
    private static string LastAuthor() =>
        UserDiscoveries.All.Where(l => !DiscoveryShare.IsOthers(l.Entry.Uuid)).Select(l => l.Entry.Author).LastOrDefault(a => a.Length > 0) ?? "";

    /// <summary>
    /// 고른 발견물을 새 UUID 로 베낀다 — 그림 · 동영상도 함께. 예제(돌묵상어)를 베껴 고쳐 쓰라고 둔다.
    /// </summary>
    /// <remarks>
    /// 잠긴 것은 풀어야 베낀다 — 베낀 것은 잠금이 없어, 안 그러면 베껴서 고치는 길로 잠금을 비켜 간다.
    /// 자리는 그대로라 원본과 겹친다 — 「지도에서 고르기…」로 옮겨 달라고 알린다.
    /// </remarks>
    private void Duplicate()
    {
        if (_editing is not { } source) return;
        if (!_example && UserDiscoveries.IsLocked(source) && !_unlocked.Contains(source.Uuid))
        {
            Tell("잠긴 발견물은 비밀번호로 잠금을 푼 뒤에 복제할 수 있습니다.");
            return;
        }

        // 받은 남의 것을 베끼면 내 것이 된다 — 만든 이는 나로, 원작자는 출처에 남긴다(라이선스가 저작자 표시를 요구한다).
        bool others = Others;
        string credit = others
            ? string.Join("\r\n", new[] { source.Credit, $"원작: 「{source.Name}」 — {(source.Author.Length > 0 ? source.Author : "이름 없음")} (공유 발견물, {source.License})" }
                                          .Where(x => x.Length > 0))
            : source.Credit;
        var copy = source with
        {
            Uuid = Guid.NewGuid().ToString(),
            Name = $"{source.Name} 복사본",
            Lock = "",
            Author = _example || others ? LastAuthor() : source.Author,
            Credit = credit,
            Version = UserDiscoveries.FormatVersion,
        };

        (uint[] Bgra, int Width, int Height)? picture = null;
        string? movie = null;
        if (_example)
        {
            if (UserDiscoveries.ExampleOf(source.Uuid) is { } shown)
            {
                if (shown.Picture >= 0 && DiscoveryStillFiles.TryGetBgra(shown.Picture, out int w, out int h) is { } bgra) picture = (bgra, w, h);
                movie = ExampleMovie(shown.Movie);   // 원본 동영상을 베껴 둔다 — 내보내면 파일에 함께 담긴다
            }
        }
        else if (UserDiscoveries.All.FirstOrDefault(l => l.Entry.Uuid == source.Uuid) is { } loaded)
        {
            if (loaded.PicturePath is { } path && ReadBgra(path) is { } art) picture = art;
            movie = loaded.MoviePath;
        }

        if (UserDiscoveries.Save(copy, picture, movie) is { } why) { Tell($"복제하지 못했습니다 — {why}"); return; }
        Refresh(copy.Uuid);
        Tell($"「{source.Name}」 을 「{copy.Name}」 으로 복제했습니다 — 자리가 원본과 같으니 「지도에서 고르기…」로 옮기고, 이름 · 힌트를 고친 뒤 「저장」을 눌러 주세요.");
    }

    /// <summary>예제가 트는 원본 동영상 파일 — 게임 폴더나 받아 둔 동영상에서 찾는다. 없으면 null.</summary>
    private string? ExampleMovie(int movie) =>
        movie >= 0 && _game is { Directory.Length: > 0 } game ? DiscoveryDialog.MovieOf(game.Directory, movie) : null;

    /// <summary>png 한 장을 BGRA 로 푼다. 못 읽으면 null.</summary>
    private static (uint[] Bgra, int Width, int Height)? ReadBgra(string path)
    {
        try
        {
            var decoder = BitmapDecoder.Create(new Uri(path), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            BitmapSource frame = decoder.Frames[0];
            if (frame.Format != PixelFormats.Bgra32) frame = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            var bgra = new uint[frame.PixelWidth * frame.PixelHeight];
            frame.CopyPixels(bgra, frame.PixelWidth * 4, 0);
            return (bgra, frame.PixelWidth, frame.PixelHeight);
        }
        catch (Exception ex) when (ex is System.IO.IOException or NotSupportedException or System.IO.FileFormatException) { return null; }
    }

    private void Add()
    {
        var made = UserDiscoveries.Blank(LastAuthor());
        if (UserDiscoveries.Save(made) is { } why) { Tell($"짓지 못했습니다 — {why}"); return; }
        Refresh(made.Uuid);
        // 지도는 저절로 띄우지 않는다 — 만들자마자 지도부터 나와 어리둥절했다(요청). 자리는 「지도에서 고르기…」로 잡는다.
        _name.Focus();
        Tell("새 발견물을 지었습니다 — 「지도에서 고르기…」로 자리를 잡고 칸을 채운 뒤 「저장」을 눌러 주세요.");
    }

    private void Save()
    {
        if (_example) { Tell("예제는 적을 수 없습니다 — 「새 발견물」을 눌러 새로 만들어 주세요."); return; }
        if (Others) { Tell("다른 분이 올린 발견물은 고칠 수 없습니다 — 「복제」로 내 발견물을 만들어 고쳐 주세요."); return; }
        if (_editing is { } now && UserDiscoveries.IsLocked(now) && !_unlocked.Contains(now.Uuid))
        {
            Tell("잠긴 발견물입니다 — 비밀번호를 적고 「잠금 풀기」를 눌러 주세요.");
            return;
        }
        if (Collect() is not { } e) return;
        if (!e.HasHint && !e.OpenAtStart)
        {
            Tell("힌트가 없으면 「처음부터 열림」을 켜야 게임에서 만날 수 있습니다 — 「발견물」 탭에서 켜 주세요.");
            return;
        }
        if (e.Lines.Count(UserDiscoveries.IsContest) > 1) { Tell("「[해전]」 · 「[육상전]」 · 「[일기토]」 · 「[미니게임]」 줄은 모두 합쳐 하나만 둘 수 있습니다."); return; }
        foreach (var line in e.Lines)
        {
            if (line.Kind == "battle" && SeaTerms.Parse(line.Text, e.Fleets).Error is { } trouble)
            {
                Tell($"「[해전] {line.Text}」 — {trouble}. 「해전 넣기…」로 골라 주세요.");
                return;
            }
            if (line.Kind == "duel" && DuelTerms.Parse(line.Text).Error is { } wrong)
            {
                Tell($"「[일기토] {line.Text}」 — {wrong}. 「일기토 넣기…」로 골라 주세요.");
                return;
            }
            if (line.Kind == "land" && UserDiscoveries.LandTerms(line.Text).Person < 0)
            {
                Tell($"「[육상전] {line.Text}」 — 그런 인물이 없습니다. 인물 이름이나 번호를 적어 주세요.");
                return;
            }
            if (line.Kind == "minigame" && UserDiscoveries.MinigameOf(line.Text) == null)
            {
                Tell($"「[미니게임] {line.Text}」 — 그런 미니게임이 없습니다. 「미니게임 넣기…」로 골라 주세요.");
                return;
            }
            if (line.Kind == "item" && !int.TryParse(line.Text.Trim(), out _) && !UserItems.IsReference(line.Text))
            {
                Tell($"「[아이템] {line.Text}」 — 그런 아이템이 없습니다. 「아이템 넣기…」로 골라 주세요.");
                return;
            }
            if (line.Kind == "sound" && UserDiscoveries.SoundPart(line.Text) == null)
            {
                Tell($"「[효과음] {line.Text}」 — 효과음 번호는 0~{UserDiscoveries.SoundParts - 1} 입니다. 「효과음 넣기…」로 골라 주세요.");
                return;
            }
            if (line.Kind == "days" && UserDiscoveries.DaysRange(line.Text) == null)
            {
                Tell($"「[날짜 경과] {line.Text}」 — 날수는 「5」 나 「5~9」 처럼 1~{UserDiscoveries.MaxDays} 사이로 적어 주세요.");
                return;
            }
        }
        // 비밀번호를 적었으면 그것으로 잠그고, 「비밀번호 빼기」를 눌렀으면 걷는다. 둘 다 아니면 잠금은 그대로다.
        if (_password.Password.Length > 0) { e = e with { Lock = UserDiscoveries.LockOf(_password.Password) }; _unlocked.Add(e.Uuid); }
        else if (_dropLock) e = e with { Lock = "" };
        if (e.X1 < 0 || e.Y1 < 0) { Tell("자리가 없습니다 — 「지도에서 고르기…」로 자리를 잡아 주세요."); return; }
        if (UserDiscoveries.Save(e, _newPicture, _newMovie) is { } why) { Tell($"적지 못했습니다 — {why}"); return; }
        Refresh(e.Uuid);
        if (UserDiscoveries.All.FirstOrDefault(l => l.Entry.Uuid == e.Uuid) is { } l && UserDiscoveries.Compile(l, out string error) == null)
            Tell($"적었지만 장면을 굽지 못했습니다 — {error}");
        else if (UserDiscoveries.ItemRefs(e).Count(u => UserItems.ByUuid(u) == null) is var missing and > 0)
            Tell($"「{e.Name}」 을 적었습니다 — 장면이 주는 아이템 {missing}개가 이 PC 에 없어 그 줄은 건너뜁니다.");
        else Tell($"「{e.Name}」 을 적었습니다.");
    }

    private void Remove()
    {
        if (_example || _editing is not { } e) return;
        if (!ConfirmDialog.Ask(this, $"「{e.Name}」 을 지웁니다. 이 발견물을 찾은 세이브에서는 그 기록이 표에 없는 것으로 남습니다. 좋습니까?", "발견물 지우기"))
            return;
        UserDiscoveries.Delete(e.Uuid);
        Refresh(null);
        Tell($"「{e.Name}」 을 지웠습니다.");
    }

    /// <summary>세계 지도를 띄워 자리를 고른다. 골랐으면 true.</summary>
    private bool PickArea()
    {
        if (_editing is not { } e) return false;
        // 지도 창이 지도를 들고 있으면 그것을 쓰고, 아니면(도시 · 첫 화면) 게임 폴더의 WORLD.CDS 로 짓는다.
        if ((_map?.Invoke() ?? DiscoveryAreaPicker.FromGame(_game)) is not { } map)
        {
            Tell("세계 지도를 못 읽었습니다 — 게임 폴더에 WORLD.CDS 가 있는지 확인해 주세요.");
            return false;
        }
        DiscoveryAreaPicker.Area? start = int.TryParse(_x1.Text, out int x1) && int.TryParse(_y1.Text, out int y1)
                                          && int.TryParse(_x2.Text, out int x2) && int.TryParse(_y2.Text, out int y2) && x1 >= 0 && y1 >= 0
            ? new(x1, y1, x2, y2, _land.IsChecked == true) : null;
        // 고치는 발견물 자신은 다른 발견물 자리에서 뺀다.
        var others = map.Others.Where(o => !(start is { } s && o.X1 == s.X1 && o.Y1 == s.Y1 && o.X2 == s.X2 && o.Y2 == s.Y2 && o.Name == e.Name)).ToList();
        if (DiscoveryAreaPicker.Pick(this, map with { Others = others }, start) is not { } a) return false;
        (_x1.Text, _y1.Text, _x2.Text, _y2.Text) = ($"{a.X1}", $"{a.Y1}", $"{a.X2}", $"{a.Y2}");
        _land.IsChecked = a.Land;
        Tell($"자리를 ({a.X1}, {a.Y1}) ~ ({a.X2}, {a.Y2}) 로 잡았습니다 — {(a.Land ? "육지" : "바다")}. 「저장」을 눌러야 적힙니다.");
        return true;
    }

    private void PickPicture()
    {
        if (_editing == null) return;
        var pick = new Microsoft.Win32.OpenFileDialog { Title = "발견물 그림 고르기", Filter = DiscoveryStillFiles.OpenFilter };
        if (pick.ShowDialog(this) != true) return;
        if (DiscoveryStillFilter.Apply(pick.FileName, out int w, out int h) is not { } bgra) { Tell("그림을 읽지 못했습니다."); return; }
        _newPicture = (bgra, w, h);
        var art = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, bgra, w * 4);
        art.Freeze();
        _picture.Source = art;
        Tell("그림을 발견물 그림처럼 바꿨습니다 — 「저장」을 눌러야 적힙니다. 출처와 라이선스를 「출처」 칸에 적어 주세요.");
    }

    private void PickMovie()
    {
        if (_editing == null) return;
        var pick = new Microsoft.Win32.OpenFileDialog
        {
            Title = "발견물 동영상 고르기",
            Filter = "동영상|" + string.Join(";", MovieFiles.Extensions.Select(x => "*" + x)) + "|모든 파일|*.*",
        };
        if (pick.ShowDialog(this) != true) return;
        _newMovie = pick.FileName;
        _movie.Text = System.IO.Path.GetFileName(pick.FileName);
        Tell(AddMovieLine()
            ? "동영상을 골랐습니다 — 장면에 「[동영상]」 줄을 넣었습니다. 원하는 자리로 옮기고 「저장」을 눌러 주세요. 내보내면 파일에 함께 담깁니다."
            : "동영상을 골랐습니다 — 「저장」을 눌러야 적힙니다. 내보내면 파일에 함께 담깁니다.");
    }

    /// <summary>
    /// 장면에 「[동영상]」 줄이 없으면 넣는다 — 그림은 기본 장면에 「[그림]」 줄이 들어 있지만 동영상은 손으로 적어야 해서
    /// 빠뜨리기 쉬웠다(제보). 「[그림]」 앞, 없으면 「[발견]」 앞, 그것도 없으면 맨 끝. 넣었으면 true.
    /// </summary>
    private bool AddMovieLine()
    {
        var lines = _scene.Text.Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Any(l => l.Trim() == "[동영상]")) return false;
        int at = lines.FindIndex(l => l.Trim() == "[그림]");
        if (at < 0) at = lines.FindIndex(l => l.TrimStart().StartsWith("[발견]"));
        if (at < 0)
        {
            while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
            at = lines.Count;
        }
        lines.Insert(at, "[동영상]");
        _scene.Text = string.Join("\n", lines);
        return true;
    }

    private void DropMovie()
    {
        if (_editing == null) return;
        _newMovie = "";
        _movie.Text = "(없음)";
        // 고를 때 넣어 준 「[동영상]」 줄도 함께 뺀다 — 동영상 없이 남으면 아무것도 안 띄우는 줄이다.
        var lines = _scene.Text.Replace("\r\n", "\n").Split('\n').ToList();
        bool had = lines.RemoveAll(l => l.Trim() == "[동영상]") > 0;
        if (had) _scene.Text = string.Join("\n", lines);
        Tell(had ? "동영상을 빼고 장면의 「[동영상]」 줄도 지웠습니다 — 「저장」을 눌러야 적힙니다." : "동영상을 뺍니다 — 「저장」을 눌러야 적힙니다.");
    }

    private void Export()
    {
        if (_example || _editing is not { } e) return;
        var pick = new Microsoft.Win32.SaveFileDialog
        {
            Title = "발견물 내보내기", FileName = $"{e.Name}.cdsdiscovery",
            Filter = "발견물 (*.cdsdiscovery)|*.cdsdiscovery", DefaultExt = ".cdsdiscovery",
        };
        if (pick.ShowDialog(this) != true) return;
        Tell(UserDiscoveries.Export(e.Uuid, pick.FileName) is { } why ? $"내보내지 못했습니다 — {why}" : $"「{e.Name}」 을 내보냈습니다 — {pick.FileName}");
    }

    private void Import()
    {
        var pick = new Microsoft.Win32.OpenFileDialog
        {
            Title = "발견물 불러오기", Filter = "발견물 (*.cdsdiscovery)|*.cdsdiscovery|모든 파일 (*.*)|*.*",
        };
        if (pick.ShowDialog(this) != true) return;
        var (entry, message) = UserDiscoveries.Import(pick.FileName,
            (had, got) => ConfirmDialog.Ask(this, $"같은 발견물 「{had.Name}」 이 이미 있습니다. 불러온 「{got.Name}」 으로 덮어쓸까요?", "발견물 불러오기"),
            // 같은 UUID 의 아이템인데 알맹이가 다를 때만 묻는다 — 덮어도 안 덮어도 아이템 번호는 그대로다.
            (had, got) => ConfirmDialog.Ask(this, $"같은 아이템 「{had.Name}」 이 이미 있습니다. 불러온 「{got.Name}」 으로 덮어쓸까요?", "아이템 불러오기"),
            _game?.Books);
        Refresh(entry?.Uuid ?? _editing?.Uuid);
        RefreshItems(_itemEditing?.Uuid);
        Tell(message);
    }

    /// <summary>
    /// 고른 발견물을 클라우드에 올린다 — 저장해 둔 것을 내보내기 파일로 묶어 올린다. 잠긴 것은 비밀번호를 풀어야 올린다
    /// (남의 것을 불러와 제 것처럼 올리지 않게). 올리기 전 창이 정식 버전에 넣어도 좋은지 묻는다.
    /// </summary>
    private async void Upload()
    {
        if (_example || _editing is not { } e) return;
        if (UserDiscoveries.All.All(l => l.Entry.Uuid != e.Uuid)) { Tell("먼저 「저장」해 주세요."); return; }
        if (UserDiscoveries.IsLocked(e) && !_unlocked.Contains(e.Uuid)) { Tell("잠긴 발견물은 비밀번호로 잠금을 풀어야 올릴 수 있습니다."); return; }
        if (Others) { Tell("다른 분이 올린 발견물은 올릴 수 없습니다 — 「복제」로 내 발견물을 만들어 올려 주세요."); return; }
        if (DiscoveryShare.StateOf(e.Uuid) is { Mine: true, Hash.Length: > 0 } was && !DiscoveryShare.ChangedSinceUpload(e.Uuid))
        {
            Tell($"올린 v{was.Rev} 와 같습니다 — 고친 뒤 「저장」하고 올려 주세요.");
            return;
        }
        _upload.IsEnabled = false;
        try
        {
            Tell("공유 목록을 확인하는 중입니다…");
            var list = await DiscoveryShare.List();
            if (list == null) { Tell(Lang.T("공유 목록을 받지 못했습니다.") + " " + DiscoveryShare.ListFailure); return; }
            var there = list.FirstOrDefault(s => s.Uuid == e.Uuid);
            if (there is { Mine: false })
            {
                // 같은 UUID 를 남이 먼저 올렸다 — 받아서 들인 것을 예전 판 앱에서 고친 경우다. 받은 것으로 적어 두고 막는다.
                DiscoveryShare.SetState(e.Uuid, new DiscoveryShare.LocalState(false, there.Revision, ""));
                Refresh(e.Uuid);
                Tell("다른 분이 올린 발견물입니다 — 처음 올린 분만 고쳐 올릴 수 있습니다. 「복제」로 내 발견물을 만들어 올려 주세요.");
                return;
            }
            if (ShareUploadDialog.Ask(this, e.Name, e.License, there?.Revision ?? 0) is not var (official, note)) { Tell(""); return; }
            Tell("올리는 중입니다…");
            if (await DiscoveryShare.Upload(e.Uuid, official, note) is { } why) { Tell(why); return; }
            int rev = DiscoveryShare.StateOf(e.Uuid)?.Rev ?? 0;
            Refresh(e.Uuid);
            Tell($"「{e.Name}」 을 클라우드에 올렸습니다{(rev > 0 ? $"(v{rev})" : "")} — 저장해 둔 내용으로 올렸습니다.");
        }
        finally { _upload.IsEnabled = !_example && !Others; }
    }

    /// <summary>「공유 발견물」 창 — 받아서 들인 것이 있으면 목록을 다시 읽는다.</summary>
    private void OpenShared()
    {
        if (SharedDiscoveryDialog.Open(this, _game) is { } got)
        {
            Refresh(got);
            RefreshItems(_itemEditing?.Uuid);
        }
    }

    /// <summary>비밀번호로 잠금을 푼다 — 이 창을 연 동안만 풀려 있다.</summary>
    private void Unlock()
    {
        if (_example || _editing is not { } e) return;
        if (!UserDiscoveries.Unlocks(e, _password.Password)) { Tell("비밀번호가 맞지 않습니다."); return; }
        _unlocked.Add(e.Uuid);
        _password.Clear();
        SetEditable(true);
        Tell($"「{e.Name}」 의 잠금을 풀었습니다 — 고친 뒤 「저장」을 눌러 주세요. 잠금은 그대로 남습니다.");
    }

    /// <summary>다음 「저장」에서 비밀번호를 걷는다.</summary>
    private void DropLock()
    {
        _dropLock = true;
        _password.Clear();
        Tell("「저장」을 누르면 비밀번호가 빠집니다.");
    }

    /// <summary>아이템 고르기 창을 띄워, 고른 아이템을 「[아이템] 이름」 줄로 장면의 커서 자리 줄 뒤에 넣는다.</summary>
    private void InsertItem()
    {
        if (_game == null) { Tell("아이템 표를 읽지 못했습니다 — 게임 안에서 개발 창을 열어 주세요."); return; }
        if (ItemPickerDialog.Pick(this, _game) is not { } item) return;
        InsertItemLine(UserItems.ById(item.Id) is { } mine ? ItemName(mine.Entry.Uuid) ?? item.Name : item.Name);
    }

    /// <summary>「[아이템] 이름」 줄을 장면의 커서 자리 줄 뒤에 넣는다.</summary>
    private void InsertItemLine(string name)
    {
        string line = $"[아이템] {name}";
        InsertSceneLine(line);
        Tell($"장면에 「{line}」 을 넣었습니다 — 이긴 갈래 등 원하는 자리로 옮기고 「저장」을 눌러 주세요.");
    }

    /// <summary>「[날짜 경과] 5~9」 줄(미케네 발굴과 같은 날수)을 장면의 커서 자리 줄 뒤에 넣는다(요청).</summary>
    private void InsertDays()
    {
        const string line = "[날짜 경과] 5~9";
        InsertSceneLine(line);
        Tell($"장면에 「{line}」 을 넣었습니다 — 날수를 고치고(「5」면 5일, 「5~9」면 그 사이에서 굴립니다) 「저장」을 눌러 주세요.");
    }

    /// <summary>한 줄을 장면의 커서 자리 줄 뒤에 넣는다.</summary>
    private void InsertSceneLine(string line)
    {
        int at = _scene.CaretIndex, end = _scene.Text.IndexOf('\n', Math.Min(at, _scene.Text.Length));
        if (end < 0) _scene.Text = _scene.Text.TrimEnd('\n') + (_scene.Text.Length > 0 ? "\n" : "") + line;
        else _scene.Text = _scene.Text.Insert(end + 1, line + "\n");
    }

    /// <summary>
    /// 효과음 고르기 창을 띄워, 고른 효과음을 「[효과음] 번호」 줄로 장면의 커서 자리 줄 뒤에 넣는다. 커서 줄이 이미 효과음 줄이면
    /// 그 번호로 창을 열고, 고르면 그 줄을 바꾼다.
    /// </summary>
    private void InsertSound()
    {
        string text = _scene.Text.Replace("\r\n", "\n");
        var lines = text.Split('\n').ToList();
        int caret = Math.Min(_scene.CaretIndex, text.Length);
        // 커서가 든 줄 — 칸이 줄을 접어 보이므로 TextBox 의 줄 번호가 아니라 줄바꿈 수로 센다.
        int row = text.Length == 0 ? -1 : text.AsSpan(0, caret).Count('\n');
        bool onSound = row >= 0 && row < lines.Count && lines[row].TrimStart().StartsWith("[효과음]");
        int now = onSound ? UserDiscoveries.SoundPart(lines[row].Trim()[5..]) ?? -1 : -1;
        if (SoundPickerDialog.Pick(this, _game, now) is not int part) return;
        string line = SoundPickerDialog.SceneLine(part);
        if (onSound)
        {
            lines[row] = line;
            _scene.Text = string.Join("\n", lines);
            Tell($"효과음 줄을 「{line}」 로 바꿨습니다 — 「저장」을 눌러 주세요.");
            return;
        }
        int end = text.IndexOf('\n', caret);
        if (end < 0) _scene.Text = text.TrimEnd('\n') + (text.Length > 0 ? "\n" : "") + line;
        else _scene.Text = text.Insert(end + 1, line + "\n");
        Tell($"장면에 「{line}」 을 넣었습니다 — 소리를 낼 대사 앞으로 옮기고 「저장」을 눌러 주세요.");
    }

    /// <summary>
    /// 육상전 넣기 창을 띄워 「[육상전] …」 줄을 짓는다 — 장면에 싸움 줄이 이미 있으면 그 줄을 고치고, 없으면 커서 줄 뒤에 넣는다.
    /// 싸움 줄은 하나만 둘 수 있다.
    /// </summary>
    private void InsertLand() =>
        InsertFight("[육상전]", (game, now) => LandBattlePickerDialog.Pick(this, game, now));

    /// <summary>해전 넣기 창을 띄워 「[해전] …」 줄을 짓는다 — 자리는 육상전과 같다.</summary>
    private void InsertSea() =>
        InsertFight("[해전]", (game, now) => SeaBattlePickerDialog.Pick(this, game, now, _editing?.Fleets));

    /// <summary>일기토 넣기 창을 띄워 「[일기토] …」 줄을 짓는다 — 자리는 육상전과 같다.</summary>
    private void InsertDuel() =>
        InsertFight("[일기토]", (game, now) => DuelPickerDialog.Pick(this, game, now));

    private void InsertFight(string head, Func<Engine.Game, string, string?> pick)
    {
        if (_game == null) { Tell("인물 표를 읽지 못했습니다 — 게임 안에서 개발 창을 열어 주세요."); return; }
        var lines = _scene.Text.Split('\n').ToList();
        int had = ContestRow(lines);
        string now = had >= 0 && lines[had].TrimStart().StartsWith(head) ? lines[had].Trim()[head.Length..].Trim() : "";
        if (pick(_game, now) is not { } terms) return;
        string line = $"{head} {terms}";
        if (had >= 0)
        {
            lines[had] = line;
            _scene.Text = string.Join("\n", lines);
            Tell($"싸움 줄을 「{line}」 로 바꿨습니다 — 「저장」을 눌러 주세요.");
            return;
        }
        int at = _scene.CaretIndex, end = _scene.Text.IndexOf('\n', Math.Min(at, _scene.Text.Length));
        if (end < 0) _scene.Text = _scene.Text.TrimEnd('\n') + (_scene.Text.Length > 0 ? "\n" : "") + line;
        else _scene.Text = _scene.Text.Insert(end + 1, line + "\n");
        Tell($"장면에 「{line}」 을 넣었습니다 — 그 아래에 이겼을 때의 줄을, 「[놓쳤을 때]」 아래에 졌을 때의 줄을 적고 「저장」을 눌러 주세요.");
    }

    /// <summary>장면 글에서 이기고 지는 것이 갈리는 줄(해전 · 육상전 · 일기토 · 미니게임)의 자리. 없으면 -1.</summary>
    private static int ContestRow(List<string> lines) =>
        lines.FindIndex(l => l.TrimStart() is var s && (s.StartsWith("[육상전]") || s.StartsWith("[해전]") || s.StartsWith("[일기토]") || s.StartsWith("[미니게임]")));

    /// <summary>
    /// 미니게임을 골라 「[미니게임] 이름」 줄을 넣는다(버그 리포트 #150) — 육상전과 같이 이기고 지는 갈래를 만드는 줄이라 하나만 둘 수
    /// 있다. 싸움 · 미니게임 줄이 이미 있으면 그 줄을 바꾸고, 없으면 커서 줄 뒤에 넣는다.
    /// </summary>
    private void InsertMinigame()
    {
        var games = Enum.GetValues<DisevMinigame>().Select(DisevMinigameExtensions.Title).ToList();
        int at = ChoiceDialog.Ask(this, "미니게임", games);
        if (at < 0 || at >= games.Count) return;
        // 지면 어떻게 되는지 — 원본은 낚시 · 스핑크스만 그냥 끝나고 나머지는 게임 오버다. 원본 쪽을 맨 위에 둔다.
        bool gentle = (DisevMinigame)at is DisevMinigame.Fishing or DisevMinigame.Sphinx;
        string[] ends = gentle ? ["놓친다 (다시 도전)", "게임 오버"] : ["게임 오버", "놓친다 (다시 도전)"];
        int end = ChoiceDialog.Ask(this, "미니게임에 지면?", ends);
        if (end < 0 || end >= ends.Length) return;
        string line = $"[미니게임] {games[at]}";
        _scene.Text = WithMinigame(_scene.Text, _scene.CaretIndex, line, gameOver: gentle == (end == 1));
        Tell($"장면에 「{line}」 을 넣었습니다 — 그 아래에 이겼을 때의 줄을, 「[놓쳤을 때]」 아래에 졌을 때의 줄을 적고 「저장」을 눌러 주세요.");
    }

    /// <summary>
    /// 장면 글에 미니게임 줄과 졌을 때의 끝을 넣는다 — 싸움 · 미니게임 줄이 이미 있으면 바꾸고, 없으면 커서 줄 뒤에 넣는다.
    /// 「[놓쳤을 때]」가 없으면 맨 끝에 붙이고, 그 아래 「[게임 오버]」를 고른 대로 두거나 뺀다. 적어 둔 다른 줄은 안 건드린다.
    /// </summary>
    internal static string WithMinigame(string text, int caret, string line, bool gameOver)
    {
        text = text.Replace("\r\n", "\n");
        int row = text.AsSpan(0, Math.Clamp(caret, 0, text.Length)).Count('\n');
        var lines = text.Length == 0 ? [] : text.Split('\n').ToList();
        int at = ContestRow(lines);
        if (at >= 0) lines[at] = line;
        else
        {
            // 커서가 「[놓쳤을 때]」 아래에 있어도 그 앞에 넣는다 — 뒤에 넣으면 진 갈래가 이긴 갈래에 섞인다.
            int first = lines.FindIndex(l => l.Trim() == "[놓쳤을 때]");
            at = Math.Min(row + 1, first >= 0 ? first : lines.Count);
            lines.Insert(at, line);
        }
        int lose = lines.FindIndex(at + 1, l => l.Trim() == "[놓쳤을 때]");
        if (lose < 0)
        {
            while (lines.Count > at + 1 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
            lose = lines.Count;
            lines.Add("[놓쳤을 때]");
        }
        int over = lines.FindIndex(lose + 1, l => l.Trim() == "[게임 오버]");
        if (gameOver && over < 0) lines.Add("[게임 오버]");
        else if (!gameOver)
            for (int i = lines.Count - 1; i > lose; i--)
                if (lines[i].Trim() == "[게임 오버]") lines.RemoveAt(i);
        return string.Join("\n", lines);
    }

    /// <summary>문화권 탭으로 도시를 늘어놓는 창을 띄워 그 소문의 도시를 넷까지 고른다.</summary>
    private void PickCities(RumorRow row)
    {
        if (_game == null) { Tell("도시 표를 읽지 못했습니다 — 게임 안에서 개발 창을 열어 주세요."); return; }
        if (CityPickerDialog.Pick(this, _game, row.Ids) is not { } picked) return;
        ShowCities(row, picked);
        Tell($"소문 {_rumorRows.IndexOf(row) + 1} 도시: {row.Cities.Text} — 「저장」을 눌러야 적힙니다.");
    }

    /// <summary>소문 벌들로 칸을 다시 짓는다. 하나도 없으면 빈 벌 하나를 둔다 — 적을 자리가 보이게.</summary>
    private void ShowRumors(IReadOnlyList<UserDiscoveries.RumorEntry> rumors)
    {
        _rumorRows.Clear();
        _rumorPanel.Children.Clear();
        foreach (var rumor in rumors) AddRumorRow(rumor);
        if (_rumorRows.Count == 0) AddRumorRow(new([], ""));
        Renumber();
    }

    /// <summary>소문 한 벌의 칸을 끝에 붙인다.</summary>
    private RumorRow AddRumorRow(UserDiscoveries.RumorEntry rumor)
    {
        RumorRow? row = null;
        var number = new TextBlock
        {
            Width = 28, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.Bold, Foreground = Brushes.DarkSlateBlue,
        };
        var cities = new TextBox
        {
            Width = 292, Margin = new Thickness(0, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center,
            IsReadOnly = true, Background = Brushes.WhiteSmoke,
        };
        var text = Area(48);
        text.Text = rumor.Text;
        text.IsReadOnly = !_editable;
        var pick = Push("도시 고르기…", () => PickCities(row!));
        var remove = Push("소문 빼기", () => RemoveRumor(row!));
        pick.IsEnabled = remove.IsEnabled = _editable;
        var panel = new StackPanel
        {
            Margin = new Thickness(0, 4, 0, 4),
            Children = { Line("소문 도시", number, cities, pick, remove), Line("소문 글", text) },
        };
        row = new RumorRow(number, cities, text, [pick, remove], panel);
        ShowCities(row, [.. rumor.Cities]);
        _rumorRows.Add(row);
        _rumorPanel.Children.Add(panel);
        return row;
    }

    /// <summary>소문 벌 번호를 다시 매긴다.</summary>
    private void Renumber()
    {
        for (int i = 0; i < _rumorRows.Count; i++) _rumorRows[i].Number.Text = $"{i + 1}";
    }

    /// <summary>빈 소문 벌을 하나 더한다 — 도시마다 다른 글을 들려줄 때.</summary>
    private void AddRumor()
    {
        if (_editing == null) return;
        var row = AddRumorRow(new([], ""));
        Renumber();
        row.Text.Focus();
        Tell($"소문 {_rumorRows.Count}을(를) 더했습니다 — 「도시 고르기…」로 도시를 고르고 글을 적은 뒤 「저장」을 눌러 주세요.");
    }

    /// <summary>그 소문 벌을 뺀다.</summary>
    private void RemoveRumor(RumorRow row)
    {
        int at = _rumorRows.IndexOf(row);
        if (at < 0) return;
        _rumorRows.RemoveAt(at);
        _rumorPanel.Children.Remove(row.Panel);
        Renumber();
        Tell($"소문 {at + 1}을(를) 뺐습니다 — 「저장」을 눌러야 적힙니다.");
    }

    /// <summary>
    /// 자리 칸(세계 지도 칸)을 게임의 위도 · 경도로 — 함대정보 판의 함대좌표처럼 「북위 38도 서경 9도」 꼴이다.
    /// 칸 1250 이 위도 180도, 칸 2500 이 경도 360도다(<see cref="Rendering.WorldMapHost.DescribeRoute"/> 와 같은 셈).
    /// </summary>
    private void ShowWhere()
    {
        if (!int.TryParse(_x1.Text, out int x1) || !int.TryParse(_y1.Text, out int y1)
            || !int.TryParse(_x2.Text, out int x2) || !int.TryParse(_y2.Text, out int y2) || x1 < 0 || y1 < 0)
        {
            _where.Text = "게임 위치: (자리를 아직 안 골랐습니다)";
            return;
        }
        static int Lat(int y) => (int)Math.Round(90.0 - y * 180.0 / Support.Local.Helpers.WorldMapRenderer.CellH);
        static int Lon(int x)
        {
            int w = Support.Local.Helpers.WorldMapRenderer.UnfoldedW;
            return (int)Math.Round(((x % w) + w) % w * 360.0 / w - 180.0);
        }
        static string Span(int a, int b, string plus, string minus)
        {
            string One(int v) => $"{(v >= 0 ? plus : minus)} {Math.Abs(v)}도";
            return a == b ? One(a) : $"{One(a)} ~ {One(b)}";
        }
        int top = Lat(Math.Min(y1, y2)), bottom = Lat(Math.Max(y1, y2));
        int west = Lon(Math.Min(x1, x2)), east = Lon(Math.Max(x1, x2));
        _where.Text = $"게임 위치: {Span(top, bottom, "북위", "남위")}  ·  {Span(west, east, "동경", "서경")}";
    }

    /// <summary>소문 도시를 들고 이름으로 보인다. 도시 표가 없으면 번호로.</summary>
    private void ShowCities(RumorRow row, List<int> ids)
    {
        row.Ids = ids;
        row.Cities.Text = ids.Count == 0 ? "(없음)"
            : string.Join(", ", ids.Select(id => _game?.CityName(id) is { Length: > 0 } name ? name : $"도시 {id}"));
    }

    /// <summary>
    /// 고른 책의 고유 번호 — 더한 책이면 그 책의 Uuid, 원본 책이면 ""(제목으로 잇는다). 책 칸 글을 손으로 고치면
    /// (<see cref="_bookIdTitle"/> 과 달라지면) 버리고 제목으로 잇는다.
    /// </summary>
    private string _bookId = "", _bookIdTitle = "";

    /// <summary>책 칸 앞의 책 번호 — 칸의 제목과 같은 책들의 번호(언어만 다른 같은 제목이 여러 권이면 「12 · 140」). 없으면 「-」.</summary>
    private readonly TextBlock _bookNo = new()
    {
        MinWidth = 36, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0),
        Foreground = Brushes.DimGray, Text = "-",
    };

    /// <summary>책 칸 글로 책 번호를 다시 적는다. 더한 책은 고른 고유 번호(<see cref="_bookId"/>)로 먼저 찾는다.</summary>
    private void ShowBookNo()
    {
        string title = _book.Text.Trim();
        var books = _game?.Books?.Books ?? [];
        var hit = _bookId.Length > 0 && _book.Text == _bookIdTitle
            ? books.Where(b => b.Uuid == _bookId).ToList()
            : [];
        if (hit.Count == 0 && title.Length > 0) hit = books.Where(b => b.Title == title).ToList();
        _bookNo.Text = hit.Count == 0 ? "-" : string.Join(" · ", hit.Select(b => b.Index).Distinct().OrderBy(i => i));
    }

    /// <summary>책 고르기 창을 띄워 힌트를 실을 책을 고른다.</summary>
    private void PickBook()
    {
        if (BookPickerDialog.Pick(this, _game, _book.Text.Trim()) is ({ } title, { } bookId))
        {
            _bookId = bookId;
            _book.Text = _bookIdTitle = title;
            Tell($"힌트를 『{title}』 에 싣습니다 — 「저장」을 눌러야 적힙니다.");
        }
    }

    // ── 「아이템」 탭 ─────────────────────────────────────────────

    /// <summary>「아이템」 탭 — 왼쪽은 지어 둔 아이템, 오른쪽은 고른 아이템의 칸과 그림.</summary>
    private UIElement ItemPage()
    {
        foreach (string name in ItemTable.ShownCategories) _itemCategory.Items.Add(name);   // 교역품 · 미술품 · 지도 · 서적 · 유물을 나눠 보인다
        foreach (string name in UserItems.BackdropNames) _itemBackdrop.Items.Add(name);
        _itemBackdrop.SelectedIndex = UserItems.BackdropParchment;
        _itemBackdrop.SelectionChanged += (_, _) => ShowItemBackdrop();
        // 왼쪽에 아이템 목록이 하나 더 서서 발견물 탭보다 좁다 — 글 칸을 거기에 맞춘다.
        _itemDescription.Width = HintWidth;

        var form = new StackPanel();
        void Part(UIElement part)
        {
            _itemParts.Add(part);
            form.Children.Add(part);
        }
        Part(Line("이름", _itemName, Label("분류"), _itemCategory));
        Part(Line("값", Label("살 때"), _itemBuy, Label("팔 때"), _itemSell, Label("효과"), _itemEffect));
        Part(Hint("효과는 아이템 창 오른쪽 위에 뜨는 수입니다 — 무기 · 방어구면 결투 · 장비 셈에 들어갑니다."));
        Part(Line("설명", _itemDescription));
        var tools = new StackPanel
        {
            Margin = new Thickness(10, 0, 0, 0),
            Children =
            {
                Push("그림 고르기…", PickItemPicture),
                Push("가득 채우기", () => _itemPicture.Fit(PortraitImport.Fit.Cover)),
                Push("통째로 넣기", () => _itemPicture.Fit(PortraitImport.Fit.Contain)),
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Children = { Push("－", () => _itemPicture.Zoom(1 / CropBox.ZoomStep)), Push("＋", () => _itemPicture.Zoom(CropBox.ZoomStep)) },
                },
                Push("그림 빼기", DropItemPicture),
            },
        };
        Part(Line("그림", _itemPicture, tools));
        Part(Line("배경", _itemBackdrop));
        Part(Hint("그림의 비치는(투명한) 자리에 깔리는 바탕입니다. 「양피지」는 원본 아이템 그림의 양피지와 같은 바탕입니다(원본 그림 206장에서 칸마다 가장 흔한 색을 모았습니다)."));
        Part(Hint("그림을 고르면 120x120 아이템 그림 크기로 줄여 넣습니다. 그림 안을 끌어 자리를 옮기고, 휠(또는 ＋ · －)로 키우고 줄여 원하는 곳만 고를 수 있습니다."
                  + " 「가득 채우기」는 칸을 채우고 넘치는 곳을 자르고, 「통째로 넣기」는 그림 전체가 들어가게 줄입니다."));
        Part(Line("만든 이", _itemAuthor, Label("닉네임이나 이름")));
        _itemToScene = Edit("장면에 넣기", ItemToScene);
        var bar = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        bar.Children.Add(Push("새 아이템", AddItem));
        foreach (var button in new[] { Push("아이템 저장", SaveItem), Push("아이템 복제", DuplicateItem), Push("아이템 지우기", RemoveItem), _itemToScene })
        {
            _itemParts.Add(button);
            bar.Children.Add(button);
        }
        form.Children.Add(bar);
        form.Children.Add(Hint("지은 아이템은 발견물 장면의 「[아이템] 이름」 줄로 줍니다 — 「장면에 넣기」를 누르거나 「발견물」 탭의 「아이템 넣기…」로 고르세요."
                               + " 장면이 보여 준 아이템은 발견하면 소지품에 비치고, 발표할 때 손에 들어옵니다."
                               + " 발견물을 내보내면 장면이 주는 아이템이 그림과 함께 파일에 담기고, 불러온 PC 에서는 비어 있는 아이템 번호를 새로 받습니다."));

        var page = new DockPanel { Margin = new Thickness(6, 10, 10, 4) };
        DockPanel.SetDock(_itemList, Dock.Left);
        page.Children.Add(_itemList);
        page.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = form });
        return page;
    }

    /// <summary>「아이템」 탭 글 칸 · 안내 글의 폭.</summary>
    private const double HintWidth = 500;

    private static TextBlock Hint(string text) => new()
    {
        Margin = new Thickness(90, 0, 0, 6), Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, Width = HintWidth,
        HorizontalAlignment = HorizontalAlignment.Left, Text = text,
    };

    /// <summary>아이템 목록을 다시 채우고 그 UUID 를 고른다.</summary>
    private void RefreshItems(string? pick)
    {
        _itemList.Items.Clear();
        foreach (var l in UserItems.All.OrderBy(l => l.Entry.Name, StringComparer.Ordinal))
            _itemList.Items.Add(new ListBoxItem { Content = $"{l.Id}  {l.Entry.Name}", Tag = l.Entry.Uuid });
        var items = _itemList.Items.OfType<ListBoxItem>().ToList();
        _itemList.SelectedItem = items.FirstOrDefault(i => (string)i.Tag == pick) ?? items.FirstOrDefault();
        if (_itemList.SelectedItem == null) ShowItem(null);
    }

    /// <summary>칸들을 그 아이템으로 채운다. null 이면 비우고 끈다.</summary>
    private void ShowItem(string? uuid)
    {
        _itemDropPicture = false;
        var l = uuid == null ? null : UserItems.ByUuid(uuid);
        _itemEditing = l?.Entry;
        foreach (var part in _itemParts) part.IsEnabled = l != null;
        if (_itemToScene != null) _itemToScene.IsEnabled = l != null && _editable;
        if (l == null)
        {
            _itemName.Text = _itemBuy.Text = _itemSell.Text = _itemEffect.Text = _itemDescription.Text = _itemAuthor.Text = "";
            _itemCategory.SelectedIndex = -1;
            _itemPicture.ShowFixed(null);
            return;
        }
        var e = l.Entry;
        _itemName.Text = e.Name;
        _itemCategory.SelectedIndex = Math.Clamp(ItemTable.ShownIndex(e.Category, e.Sub), 0, _itemCategory.Items.Count - 1);
        _itemBackdrop.SelectedIndex = Math.Clamp(e.Backdrop, 0, _itemBackdrop.Items.Count - 1);
        _itemBuy.Text = $"{e.BuyList}";
        _itemSell.Text = $"{e.SellList}";
        _itemEffect.Text = $"{e.Effect}";
        _itemDescription.Text = e.Description;
        _itemAuthor.Text = e.Author;
        _itemPicture.ShowFixed(l.PicturePath is { } path ? UserItems.ReadPicture(path) : null);
        Tell($"아이템 {l.Id}번 — UUID {e.Uuid}");
    }

    /// <summary>그림 칸 바탕을 고른 배경으로 — 양피지면 그 그림을, 없음이면 비침을 보이는 바둑판(본디 바탕)을 깐다.</summary>
    private void ShowItemBackdrop()
    {
        _itemCheckerBack ??= _itemPicture.Background;
        if (_itemBackdrop.SelectedIndex == UserItems.BackdropParchment && UserItems.Parchment is { Length: UserItems.PictureWidth * UserItems.PictureHeight } back)
        {
            var bmp = BitmapSource.Create(UserItems.PictureWidth, UserItems.PictureHeight, 96, 96, PixelFormats.Bgra32, null, back, UserItems.PictureWidth * 4);
            bmp.Freeze();
            var brush = new ImageBrush(bmp) { Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.NearestNeighbor);
            _itemPicture.Background = brush;
        }
        else _itemPicture.Background = _itemCheckerBack;
    }

    private Brush? _itemCheckerBack;

    /// <summary>지난번에 적은 만든 이 — 아이템에 없으면 발견물 쪽.</summary>
    private static string LastItemAuthor() =>
        UserItems.All.Select(l => l.Entry.Author).LastOrDefault(a => a.Length > 0) is { Length: > 0 } author ? author : LastAuthor();

    private void AddItem()
    {
        var made = UserItems.Blank(LastItemAuthor());
        for (int n = 2; !UniqueItemName(made.Name, made.Uuid); n++) made = made with { Name = $"새 아이템 {n}" };
        if (UserItems.Save(made) is { } why) { Tell($"짓지 못했습니다 — {why}"); return; }
        RefreshItems(made.Uuid);
        _itemName.Focus();
        _itemName.SelectAll();
        Tell($"새 아이템을 지었습니다(아이템 {UserItems.ByUuid(made.Uuid)?.Id}번) — 칸을 채우고 그림을 고른 뒤 「아이템 저장」을 눌러 주세요.");
    }

    private void SaveItem()
    {
        if (_itemEditing is not { } e) return;
        int? N(TextBox box, string what)
        {
            if (int.TryParse(box.Text.Trim(), out int v)) return v;
            Tell($"{what}에 수를 적어 주세요.");
            return null;
        }
        string name = _itemName.Text.Trim();
        if (name.Length == 0) { Tell("아이템 이름이 비었습니다."); return; }
        if (!UniqueItemName(name, e.Uuid)) { Tell($"「{name}」 은 이미 있는 아이템 이름입니다 — 장면에서 이름으로 찾으니 다른 이름을 지어 주세요."); return; }
        if (N(_itemBuy, "살 때 값") is not { } buy || N(_itemSell, "팔 때 값") is not { } sell || N(_itemEffect, "효과") is not { } effect) return;
        var (category, sub) = ItemTable.FromShown(Math.Max(0, _itemCategory.SelectedIndex));
        var made = e with
        {
            Name = name, Category = category, Sub = sub, BuyList = Math.Max(0, buy), SellList = Math.Max(0, sell),
            Effect = effect, Description = _itemDescription.Text.Trim(), Author = _itemAuthor.Text.Trim(),
            Backdrop = Math.Max(0, _itemBackdrop.SelectedIndex),
        };
        if (UserItems.Save(made, _itemPicture.Shaped, _itemDropPicture) is { } why) { Tell($"적지 못했습니다 — {why}"); return; }
        RefreshItems(made.Uuid);
        // 읽기만 하는 발견물(예제 · 잠긴 것)은 장면 칸에 고친 글이 없으니 새 이름으로 다시 그린다.
        if (_editing is { } discovery && _scene.IsReadOnly) _scene.Text = string.Join("\n", (discovery.Lines ?? []).Select(SceneText));
        Tell($"아이템 「{made.Name}」 을 적었습니다(아이템 {UserItems.ByUuid(made.Uuid)?.Id}번).");
    }

    /// <summary>고른 아이템을 새 UUID 로 베낀다 — 그림도 함께.</summary>
    private void DuplicateItem()
    {
        if (_itemEditing is not { } source || UserItems.ByUuid(source.Uuid) is not { } l) return;
        string name = $"{source.Name} 복사본";
        for (int n = 2; !UniqueItemName(name, null); n++) name = $"{source.Name} 복사본 {n}";
        var copy = source with { Uuid = Guid.NewGuid().ToString(), Name = name };
        if (UserItems.Save(copy, l.PicturePath is { } path ? UserItems.ReadPicture(path) : null) is { } why) { Tell($"복제하지 못했습니다 — {why}"); return; }
        RefreshItems(copy.Uuid);
        Tell($"「{source.Name}」 을 「{copy.Name}」 으로 복제했습니다(아이템 {UserItems.ByUuid(copy.Uuid)?.Id}번).");
    }

    private void RemoveItem()
    {
        if (_itemEditing is not { } e) return;
        var users = UserDiscoveries.All.Where(d => UserDiscoveries.ItemRefs(d.Entry).Contains(e.Uuid, StringComparer.OrdinalIgnoreCase))
                                       .Select(d => d.Entry.Name).ToList();
        string used = users.Count > 0 ? $" 이 아이템을 주는 발견물({string.Join(" · ", users)})의 장면에서는 그 줄을 건너뜁니다." : "";
        if (!ConfirmDialog.Ask(this, $"아이템 「{e.Name}」 을 지웁니다.{used} 이 아이템을 가진 세이브에서는 소지품에서 보이지 않게 됩니다. 좋습니까?", "아이템 지우기"))
            return;
        UserItems.Delete(e.Uuid);
        RefreshItems(null);
        Tell($"아이템 「{e.Name}」 을 지웠습니다.");
    }

    private void PickItemPicture()
    {
        if (_itemEditing == null) return;
        var pick = new Microsoft.Win32.OpenFileDialog
        {
            Title = "아이템 그림 고르기",
            Filter = "그림 (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif|모든 파일 (*.*)|*.*",
        };
        if (pick.ShowDialog(this) != true) return;
        LoadItemPicture(pick.FileName);
    }

    /// <summary>그림 파일을 아이템 그림 칸에 올린다 — 처음에는 통째로 들어가게 줄인다.</summary>
    internal bool LoadItemPicture(string path)
    {
        if (PortraitImport.Load(path) is not { } source) { Tell($"그림을 읽지 못했습니다 — {PortraitImport.LastError}"); return false; }
        _itemDropPicture = false;
        _itemPicture.Load(source, PortraitImport.Fit.Contain);
        Tell($"그림을 120x120 에 맞춰 줄였습니다({source.PixelWidth}x{source.PixelHeight}) — 끌고 굴려 자리를 고른 뒤 「아이템 저장」을 눌러 주세요.");
        return true;
    }

    private void DropItemPicture()
    {
        if (_itemEditing == null) return;
        _itemDropPicture = true;
        _itemPicture.ShowFixed(null);
        Tell("그림을 뺍니다 — 「아이템 저장」을 눌러야 적힙니다.");
    }

    /// <summary>고른 아이템을 「[아이템] 이름」 줄로 지금 발견물의 장면에 넣는다.</summary>
    private void ItemToScene()
    {
        if (_itemEditing is not { } e || ItemName(e.Uuid) is not { } name) return;
        InsertItemLine(name);
        _tabs.SelectedIndex = 0;
    }

    /// <summary>화면 밖 시험이 「함대」 탭의 칸을 만진다.</summary>
    internal FleetPanel? FleetsForTest => _fleets;

    /// <summary>「함대」 탭을 채운다. 이미 있으면 목록만 다시 읽는다 — 해전 넣기 창에서 만든 함대가 보이게.</summary>
    private void ShowFleets()
    {
        if (_fleets != null) _fleets.Reload();
        else if (_game != null) _fleetTab.Content = _fleets = new FleetPanel(_game);
        else _fleetTab.Content = new TextBlock { Text = "함대 표를 읽지 못했습니다 — 게임 안에서 열어 주세요.", Margin = new Thickness(12) };
    }

    /// <summary>「선박」 탭을 채운다.</summary>
    private void ShowShips()
    {
        if (_ships != null) _ships.ShowUsers();
        else if (_game != null) _shipTab.Content = _ships = new ShipPanel(_game);
        else _shipTab.Content = new TextBlock { Text = "함대 표를 읽지 못했습니다 — 게임 안에서 열어 주세요.", Margin = new Thickness(12) };
    }

    /// <summary>화면 밖 시험이 「선박」 탭의 칸을 만진다.</summary>
    internal ShipPanel? ShipsForTest => _ships;

    /// <summary>창을 띄운다.</summary>
    /// <param name="tab">처음 보일 탭 이름(「아이템」 · 「함대」 따위). null 이면 「발견물」.</param>
    /// <param name="pick">처음 고를 발견물의 UUID. null 이면 지어 둔 첫 것.</param>
    public static void Show(Window? owner, Func<DiscoveryAreaPicker.Map?>? map, Engine.Game? game = null, string? tab = null,
                            string? pick = null)
    {
        var window = new UserDiscoveryDialog(map, game) { _startPick = pick };
        if (owner != null) window.Owner = owner;
        if (tab == "함대") window._fleetTab.IsSelected = true;
        else if (tab == "선박") window._shipTab.IsSelected = true;
        else if (tab != null)
            window._tabs.SelectedItem = window._tabs.Items.OfType<TabItem>().FirstOrDefault(t => (string)t.Header == tab) ?? window._tabs.Items[0];
        window.ShowDialog();
    }
}
