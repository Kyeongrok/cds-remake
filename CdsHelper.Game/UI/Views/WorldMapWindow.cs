using System.IO;
using System.Windows.Documents;
using System.Windows.Controls.Primitives;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using System.Windows;
using CdsHelper.Game.Engine;
using CdsHelper.Game.Local.Helpers;
using CdsHelper.Support.Local.Helpers;
using CdsHelper.Support.Local.Models;
using CdsHelper.Support.Local.Settings;
using Prism.Ioc;
using CdsHelper.Game.Engine.Discovery;
using CdsHelper.Game.Engine.Disev;
using CdsHelper.Game.Engine.Land;
using CdsHelper.Game.Engine.Market;
using CdsHelper.Game.Engine.Menu;
using CdsHelper.Game.Engine.Sea;
using CdsHelper.Game.Engine.Town;
using CdsHelper.Game.Local.Settings;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 게임 화면처럼 지도 위에 함대만 띄우는 창. Direct3D 로 그린다.
/// </summary>
/// <remarks>
/// 세계지도 탭과 별개다. 그쪽은 도시·발견물 마커와 라벨이 WPF 요소로 얹혀 있어 손대지 않았고,
/// 이 창은 마커가 없는 대신 자식 창에 스왑체인을 곧바로 걸어 짧은 길로 그린다.
/// airspace 규칙상 D3D 화면 위에는 WPF 를 얹을 수 없으므로, 조작 줄은 화면 위가 아니라
/// 위아래로 나눠 놓았다.
/// </remarks>
public sealed class WorldMapWindow : Window
{
    private readonly WorldMapHost _host = new();
    private readonly TextBlock _status = new()
    {
        Foreground = Brushes.Gainsboro,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(8, 0, 0, 0),
        FontFamily = new FontFamily("Consolas"),
    };
    private readonly DispatcherTimerLite _statusTimer;
    private readonly DispatcherTimerLite _weatherTimer;

    /// <summary>
    /// 지도 아래 띠에 적는 글. 원본은 이 자리에 짧은 알림을 낸다 —
    /// "명성치가 모자랍니다." 처럼 창을 띄울 것도 없는 한마디다.
    /// </summary>
    /// <remarks>
    /// 글은 <b>띠 위에 바로</b> 찍는다 — 베이지 단추를 깔고 그 위에 얹지 않는다.
    /// 원본 갈무리를 보면 위쪽 정보 띠와 달리 이 자리에는 칸이 없고 액자 바탕에 글자만
    /// 놓여 있다. 단추로 두면 짧은 한마디마다 띠 위에 밝은 조각이 서서 어색하다.
    ///
    /// 글자는 <b>검정</b>이다 — 밝은 베이지 띠 위라 흰 글씨는 읽히지 않는다.
    /// </remarks>
    private readonly GameUi.GameLabel _note = new(GameFont.BlackColor)
    {
        Margin = new Thickness(12, 0, 0, 0),
        HorizontalAlignment = HorizontalAlignment.Left,
    };

    /// <summary>현재 타이틀 화면용 알림 글자. 지도 하단 띠와 컨트롤을 공유하지 않는다.</summary>
    private GameUi.GameLabel? _titleNote;

    /// <summary>한 판 — 게임 폴더 · 주인공 · 표들 · 소리. 화면들이 이것을 받아 쓴다.</summary>
    private readonly Engine.Game _game = new();

    /// <summary>지도 쪽 화면. 타이틀에서 고르면 이것으로 갈아 끼운다.</summary>
    private FrameworkElement _mapRoot = null!;

    /// <summary>
    /// 타이틀과 지도를 갈아 끼우는 자리. 제목 줄을 우리가 그리게 되면서
    /// <see cref="ContentControl.Content"/> 는 제목 줄까지 담게 되었으므로,
    /// 화면만 바꿔 끼울 칸을 따로 두었다.
    /// </summary>
    private readonly ContentControl _screen = new()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch,
    };

    /// <summary>타이틀 쪽 화면. 키를 이 화면에서만 받으려고 들고 있는다.</summary>
    private FrameworkElement? _titleRoot;

    /// <summary>게임 상단 정보 띠. 플레이어 값을 한 번 채운 뒤에만 보인다.</summary>
    private FrameworkElement? _gameBar;

    /// <summary>상단 정보 띠의 첫 표시를 끝냈는지.</summary>
    private bool _barReady;

    /// <summary>지도를 한 번 띄웠는지. <see cref="WorldMapHost.Start"/> 는 한 번만 부른다.</summary>
    private bool _started;

    /// <summary>방금 물어본 도시. 떠났다 다시 와야 다시 묻는다.</summary>
    private int _askedCity = -1;

    /// <summary>
    /// 대 둔 배 곁에서 승선을 이미 물었는지. 배에 타 있는 동안은 참이라 상륙하자마자(배 곁에 내린다) 묻지 않고,
    /// 배에서 멀어지면 거짓이 되어 다시 다가올 때 한 번 묻는다(<see cref="CheckBoard"/>).
    /// </summary>
    private bool _askedBoard = true;

    /// <summary>다이얼로그가 떠 있는 동안 또 묻지 않게.</summary>
    private bool _asking;

    /// <summary>왼쪽 위 메뉴 · 도시락으로 연 창이 몇 겹 떠 있는지(<see cref="MenuItem"/>).</summary>
    private int _menuDepth;

    /// <summary>바깥 메뉴 창을 열기 직전의 지도 상태(<see cref="MapState"/>) — 버그 리포트가 싣는다.</summary>
    private string _beforeMenu = "";

    /// <summary>
    /// 말 · 배가 왜 서 있는지 가를 지도 상태 한 줄 — 「바깥에 나오면 멈춘다」(버그 리포트 #44)는 오류 기록이 없어
    /// 멈춤 · 묻는 중 · 커맨드 창 가운데 무엇이 남았는지 알 길이 없었다.
    /// </summary>
    private string MapState() =>
        $"paused={_host.Paused} asking={_asking} askedCity={_askedCity} towns=[{string.Join(",", _host.TownsAt())}] inCity={_host.SeaBlocked} onLand={_host.IsOnLand} " +
        $"command={CommandMenu.IsOpen} autoSail={_host.AutoSailing} cityView={_cityView != null}";

    /// <summary>첫 출항 갈매기(장면 16)를 이미 치렀는가 — 원본 항해 고리의 <c>[ebp-0x2C]</c>.</summary>
    private bool _gullsShown;

    /// <summary>초점 진단이 마지막으로 찍은 줄. 상태줄 뒤에 붙는다.</summary>
    private string _focusNote = "";

    /// <summary>지도 위에 겹쳐 둔 투명한 입력 판. 커서 자리를 이것 기준으로 잰다.</summary>
    private Border _input = null!;

    // 상단 띠의 칸들. 원본 것은 <b>베이지 버튼 띠</b>다 — MISC.CDS 파트 4 의 왼끝(16) ·
    // 가운데(8, 되풀이) · 오른끝(16) 을 이어 붙이고 그 위에 비트맵 글꼴을 짙은 갈색(색인 17)
    // 으로 찍는다(<see cref="GameButton"/>). 칸을 따로 그리던 것을 이것으로 바꿨다 —
    // 확대해 보면 칸 사이 이음매가 마구리 둘이 맞닿은 모양이라 버튼임이 드러난다.
    // 모드 쪽 ButtonMakerKR 이 같은 길로 짓는다(진홍=타이틀 · 베이지=버튼 · 회녹색=다른 상태).

    /// <summary>게임 상단 바의 날짜 칸. 조합에서 기술을 배우면 달이 넘어간다.</summary>
    private readonly GameButton _date = new("") { Lit = true, Margin = default };

    /// <summary>게임 상단 바의 소지금·함선 칸.</summary>
    private readonly GameButton _purse = new("") { Lit = true, Margin = default };

    /// <summary>게임 상단 바의 명성 칸. 후원자를 만날 수 있는지가 이 값으로 갈린다.</summary>
    private readonly GameButton _fame = new("") { Lit = true, Margin = default };

    /// <summary>선원들이 지친 만큼. 폭풍을 맞으면 오르고 자택 휴양이 푼다.</summary>
    private readonly GameButton _tired = new("") { Lit = true, Margin = default };
    private readonly GameButton _morale = new("") { Lit = true, Margin = default };

    /// <summary>태우고 있는 선원 수.</summary>
    private readonly GameButton _crew = new("") { Lit = true, Margin = default };

    /// <summary>바람과 배 속도. 게임 띠에는 없는 칸이라 꺼 둔 채로 낸다.</summary>
    private readonly GameButton _windText = new("") { Lit = true, Margin = default };
    private readonly GameButton _currentText = new("") { Lit = true, Margin = default };

    /// <summary>실어 둔 물과 식량(통).</summary>
    private readonly GameButton _stores = new("") { Lit = true, Margin = default };

    /// <summary>보급이 며칠 갈지. 게임 셈(<c>0x00494010</c>)을 그대로 낸다.</summary>
    private readonly GameButton _left = new("") { Lit = true, Margin = default };

    /// <summary>게임 상단 바의 위경도 칸.</summary>
    private readonly GameButton _coord = new("") { Lit = true, Margin = default };

    /// <summary>게임 상단 바의 도시명 칸. 바다에서는 빈 채로 둔다.</summary>
    private readonly GameButton _cityLabel = new("") { Lit = true, Margin = default };

    /// <summary>들어와 있는 도시의 말. 바다에서는 줄표만 나온다.</summary>
    private readonly GameButton _language = new("") { Lit = true, Margin = default };

    /// <summary>들어와 있는 도시의 시세(백분율). 바다에서는 줄표만 나온다.</summary>
    private readonly GameButton _rate = new("") { Lit = true, Margin = default };

    /// <summary>지도 위에 겹쳐 띄우는 좌표 상자의 글.</summary>
    private readonly TextBlock _overlayText = new()
    {
        Foreground = Brushes.White,
        FontFamily = new FontFamily("Consolas"),
        FontSize = 12,
        LineHeight = 16,
        LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
    };

    /// <summary>
    /// 좌표 상자. <see cref="Popup"/> 은 제 창(HWND)을 쓰므로 D3D 자식 창 위에 제대로 뜬다 —
    /// 커맨드 메뉴와 같은 수를 쓴 것이다. 보통 WPF 요소로는 airspace 에 막혀 얹을 수 없다.
    /// </summary>
    private Popup _overlay = null!;

    /// <summary>
    /// 만난 사람 상자 — 말을 걸어 본 여급(친밀도·궁합)과 만난 인물을 지도 위에 겹쳐 낸다.
    /// </summary>
    /// <remarks>
    /// 게임에는 없는 것이라 개발 창의 "정보" 로만 켠다(<see cref="GameSettings.ShowPeopleOverlay"/>).
    /// 좌표 상자와 같은 꼴이고, 자리만 지도 오른쪽 위다.
    /// </remarks>
    private Popup _people = null!;

    /// <summary>만난 사람 상자의 글.</summary>
    private readonly TextBlock _peopleText = new()
    {
        Foreground = Brushes.White,
        FontFamily = new FontFamily("Consolas"),
        FontSize = 12,
        LineHeight = 16,
        LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
    };

    /// <summary>배 속도 쪽지 — 모드 「배 속도」를 켜면 바다에 있는 동안 지도 위에 뜬다. 끌어 옮길 수 있다.</summary>
    private FleetLabelWindow? _speedNote;

    /// <summary>속도 쪽지를 띄우는 중인지 — 띄우는 동안 다시 불려 둘 뜨지 않게.</summary>
    private bool _makingSpeedNote;

    /// <summary>모드 「항해 일수」의 동그라미. 처음 띄울 때 만든다.</summary>
    private SeaDaysBadge? _daysBadge;

    /// <summary>모드 「빠른 메뉴」의 ☰ 단추(지도 오른쪽 위).</summary>
    private SeaQuickButton? _quickButton;

    /// <summary>「계약 (Q)」 단추 — 모드 「계약 진행 보기」를 켰을 때 지도 왼쪽 아래에 선다.</summary>
    private QuestButton? _questButton;

    /// <summary>만난 사람 상자를 켜 두었는지.</summary>
    private bool _peopleWanted = GameSettings.ShowPeopleOverlay;



    /// <summary>미니맵 — 지도 오른쪽 아래. 개발 창의 「미니맵」으로 켠다.</summary>
    private Popup _miniPopup = null!;

    /// <summary>바다의 비·눈 — 날마다 굴린다(<c>0x0044AFD0</c>). 그림은 <see cref="_weatherView"/> 가 그린다.</summary>
    private readonly SeaWeather _seaWeather = new();
    private readonly WeatherView _weatherView = new();
    /// <summary>비·눈을 그리는 층 — 팝업이 아니다(<see cref="MapLayer"/>, 버그 리포트 #175).</summary>
    private readonly MapLayer _weatherLayer;
    private bool _weatherLoaded;
    private WindTable? _weatherWind;

    /// <summary>빗소리 — 소리 0x3F(WAVE 파트 35).</summary>
    private const int RainSoundPart = 0x3F - WaveBank.FirstSoundId;
    private readonly MiniMapView _mini = new();
    private bool _miniWanted = GameSettings.ShowMiniMap;

    /// <summary>이벤트가 끝나고 이만큼 조용해야 미니맵이 다시 뜬다 — 연달아 뜨는 창 사이에 깜빡이지 않게.</summary>
    private static readonly TimeSpan MiniCalm = TimeSpan.FromSeconds(1);

    /// <summary>이벤트 없이 조용해진 때. 이벤트 중이면 null.</summary>
    private DateTime? _miniCalmSince;


    /// <summary>좌표 상자를 켜 두었는지. 실제로 뜨는지는 <see cref="SyncOverlay"/> 가 정한다.</summary>
    private bool _overlayWanted = GameSettings.ShowCoordOverlay;

    // 게임 화면 위쪽 띠에서 뽑은 색. 누런 양피지 바탕에 어두운 테두리다.
    private static readonly Brush BarFill = new SolidColorBrush(Color.FromRgb(0xC8, 0xBF, 0xA0));
    private static readonly Brush BarEdge = new SolidColorBrush(Color.FromRgb(0x4A, 0x40, 0x30));

    // 게임 커맨드 창에서 뽑은 색. 짙은 밤색 바탕에 밝은 테를 두르고, 항목만 양피지다.
    private static readonly Brush MenuBack = new SolidColorBrush(Color.FromRgb(0x4A, 0x2A, 0x22));
    // 창 테는 공용 것을 그대로 쓴다 — 같은 색을 두 군데 적어 두면 한쪽만 바뀐다.
    private static readonly Brush MenuEdge = GameUi.Edge;

    /// <summary>
    /// 메인메뉴 상자의 테. 여느 창의 검은 테(<see cref="GameUi.Edge"/>)가 아니라
    /// 바탕보다 조금 밝은 <c>C2AE95</c> 한 점이다 — 갈무리에서 집은 색이다.
    /// </summary>
    private static readonly Brush TitleBoxEdge = new SolidColorBrush(Color.FromRgb(0xC2, 0xAE, 0x95));
    private static readonly Brush MenuTitleFg = new SolidColorBrush(Color.FromRgb(0xEC, 0xDF, 0xC0));

    /// <summary>
    /// 도시정보 창에서 켜고 끄는 칸. 켠 상태를 따로 들고 있지 않고 칸의
    /// <see cref="UIElement.Visibility"/> 를 그대로 본다 — 둘로 나누면 어긋난다.
    /// </summary>
    private readonly Dictionary<string, FrameworkElement> _infoCells = [];

    /// <summary>도시정보 창의 줄 이름을 달아 띠에 놓는 칸.</summary>
    /// <summary>
    /// 상단 띠 칸마다의 서식 — 원본 것을 <b>자리 수까지</b> 그대로 옮겼다.
    /// </summary>
    /// <remarks>
    /// <code>
    ///   0x0056BE98  "%4d년%2d월%2d일"
    ///   0x0056BEA8  "%s%4d명"              %s 는 "선원"(0x56BEB8) 또는 "대원"(0x56BEB0)
    ///   0x0056BEC0  "물%4d통 식량%4d통"
    ///   0x0056BED8  "%s위 %3d  %s경 %3d  " 북·남 / 동·서 (0x56BEF0~)
    ///   0x0056BF18  "소지금%6d닢"
    ///   0x0056BF28  "피로도%4d"
    ///   0x0056BF38  "명성%6d"
    ///   0x0056BF90  "남은일수%4d"          계약이 없으면 0x0056BFA0 "남은일수----"
    ///   0x0056BF70  "시세%4d%"
    /// </code>
    /// 칸 너비는 글자 수를 따라가므로 <b>서식이 맞으면 너비도 맞는다</b> — 예전에는
    /// "1499년 5월8일" · "1770닢" 처럼 자리를 안 맞춰 칸마다 폭이 어긋났다.
    /// </remarks>
    private FrameworkElement InfoCell(string name, GameButton cell)
    {
        cell.Visibility = Visibility.Collapsed;   // 어느 칸이 설지는 자리가 정해질 때 고른다(SyncBarPlace)
        _infoCells[name] = cell;
        return cell;
    }

    /// <summary>
    /// 띠 갈래마다 처음 켜져 있는 칸 — 도시정보 줄 차례(<see cref="CityInfoMenu.Rows"/>)의 비트다
    /// (<c>0x0047E167</c>~<c>0x0047E17F</c>).
    /// </summary>
    /// <remarks>
    /// <code>
    ///   0 바다  0x000F  날짜 · 선원 · 물·식량 · 위도·경도
    ///   1 뭍    0x041B  날짜 · 대원 · 위도·경도 · 소지금 · 남은일수
    ///   2 도시  0x0691  날짜 · 소지금 · 도시명 · 시세 · 남은일수
    /// </code>
    /// 갈래는 배에 오르고 내릴 때(<c>0x0048B5E4</c> · <c>0x0048E7BE</c>)와 도시에 들 때(<c>0x00492461</c>, 2)
    /// <c>0x0047E3A0</c> 이 갈아 끼우고, 도시정보 창은 <b>지금 갈래의 마스크만</b> 뒤집는다(<c>0x0047DB69</c>).
    /// </remarks>
    private static readonly int[] BarDefaults = [0x000F, 0x041B, 0x0691];

    /// <summary>지금 띠 갈래 — 0 바다 · 1 뭍 · 2 도시. 아직 안 골랐으면 -1.</summary>
    private int _barPlace = -1;

    /// <summary>
    /// 자리가 바뀌었으면 그 자리의 칸들로 띠를 갈아 끼운다. 지난번에 켜고 끈 것이 있으면
    /// 그것이, 없으면 게임 기본값(<see cref="BarDefaults"/>)이 선다.
    /// </summary>
    private void SyncBarPlace()
    {
        int place = _host.InCity ? 2 : _host.IsOnLand ? 1 : 0;
        if (place == _barPlace) return;
        _barPlace = place;

        var saved = GameSettings.BarCellsAt(place);
        for (int i = 0; i < CityInfoMenu.Rows.Length; i++)
        {
            string name = CityInfoMenu.Rows[i];
            if (!_infoCells.TryGetValue(name, out var cell)) continue;
            bool on = saved?.Contains(name) ?? ((BarDefaults[place] >> i) & 1) != 0;
            cell.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>지금 띠에 켜져 있는 칸을 <b>지금 자리 몫으로</b> 적어 둔다. 다음에 그 자리에 오면 이대로 선다.</summary>
    private void SaveBarCells()
    {
        if (_barPlace < 0) return;
        GameSettings.SetBarCellsAt(_barPlace,
            _infoCells.Where(p => p.Value.Visibility == Visibility.Visible).Select(p => p.Key));
    }

    /// <summary>
    /// 실행 파일의 버전 — 릴리즈는 태그 판(<c>1.0.14</c>)이 들어온다(CI 가 <c>-p:Version=</c> 으로 넣는다).
    /// 빌드 해시(<c>+abc123</c>)는 뗀다. 못 읽으면 빈 글이다.
    /// </summary>
    private static string AppVersion
    {
        get
        {
            var assembly = System.Reflection.Assembly.GetEntryAssembly();
            string? text = assembly?.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion
                ?? assembly?.GetName().Version?.ToString(3);
            return text?.Split('+')[0] ?? "";
        }
    }

    /// <summary>
    /// 끌어다 놓은 파일 가운데 사용자 발견물(<c>.cdsdiscovery</c>)을 불러온다 — 개발 창 사용자 발견물 창의 「불러오기…」와 같다.
    /// 같은 발견물이 이미 있으면 덮어쓸지 묻고, 끝나면 무엇을 불러왔는지 알린다.
    /// </summary>
    private void ImportDropped(string[] files)
    {
        var picked = files.Where(f => string.Equals(Path.GetExtension(f), ".cdsdiscovery", StringComparison.OrdinalIgnoreCase)).ToList();
        if (picked.Count == 0)
        {
            NoticeDialog.Show(this, "사용자 발견물 파일(.cdsdiscovery)만 끌어다 놓아 불러올 수 있습니다.", "발견물 불러오기");
            return;
        }
        var lines = new List<string>();
        foreach (string file in picked)
        {
            var (entry, message) = UserDiscoveries.Import(file, (had, got) => ConfirmDialog.Ask(this,
                $"같은 발견물 「{had.Name}」 이 이미 있습니다. 불러온 「{got.Name}」 으로 덮어쓸까요?", "발견물 불러오기"),
                books: _game.Books);
            lines.Add(entry != null ? message : $"{Path.GetFileName(file)} — {message}");
        }
        if (!Local.Settings.GameSettings.ExtraDiscoveries)
            lines.Add("모드 「추가 발견물」을 켜야 불러온 발견물이 게임에 나옵니다.");
        HideCities();
        // 줄마다 번역한 뒤 잇는다 — 이은 글은 번역표에 없다.
        NoticeDialog.Show(this, string.Join("\n", lines.Select(Lang.T)), "발견물 불러오기");
    }

    public WorldMapWindow()
    {
        UiFont.Install();   // 모드 「리디바탕 글꼴」 — 뜨는 창마다 글꼴을 건다
        Lang.InstallWpfHook();   // 일본어면 보통 윈도 글자(TextBlock)도 번역표로 바꾼다
        Title = AppVersion is { Length: > 0 } version ? $"대항해시대3  v{version}" : "대항해시대3";
        // 크기는 설정에 적어 둔 것으로 선다(기본은 예전 그대로 1200x800).
        Width = 1200;
        Height = 800;
        Loaded += (_, _) => SettingsDialog.Apply(this);
        // 사용자 발견물 파일(.cdsdiscovery)을 게임 창에 끌어다 놓으면 불러온다 — 지도 위는 자식 창이 받고(WM_DROPFILES),
        // 그 밖의 자리(테두리 · 제목 줄)는 WPF 가 받는다.
        AllowDrop = true;
        Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] files) ImportDropped(files); };
        _host.FilesDropped += ImportDropped;
        Background = Brushes.Black;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        // 인물 세상을 새로 지을 때마다(불러오기 포함) 누적 캐릭터를 다시 앉힌다.
        _game.WorldBuilt = AttachCumulative;
        // 적기 바로 앞에 지도가 들고 있는 것을 주인공 쪽에 옮긴다.
        _game.BeforeSave = CaptureMap;

        // HwndHost 자체는 WPF 에 아무것도 그리지 않아 히트테스트에 안 걸린다.
        // 같은 자리에 투명 Border 를 겹쳐 두고 마우스는 그쪽에서 받는다.
        // (자식 창이 D3D 로 덮으므로 이 Border 는 보이지 않는다 — 입력만 받는다.)
        // 지도 위에서도 보통 화살표를 쓴다 — 십자는 조준하는 것처럼 보여 게임 화면과 안 맞는다.
        // 눌렀을 때 초점을 받게 둔다. 지도는 WPF 가 모르는 자식 창이라, 이것이 없으면
        // 지도를 눌러도 창 안에 초점 가진 것이 없는 상태가 된다.
        // 자식 창이 덮어 보이지 않으니 초점 테두리는 끈다.
        var input = new Border
        {
            Background = Brushes.Transparent,
            Cursor = Cursors.Arrow,
            Focusable = true,
            FocusVisualStyle = null,
        };
        _input = input;
        var surface = new Grid();
        surface.Children.Add(_host);
        surface.Children.Add(input);

        // 좌표 상자는 지도 왼쪽 위에 겹쳐 둔다. 히트테스트를 꺼서 그 밑으로 배를 몰 수 있게 한다.
        _overlay = new Popup
        {
            PlacementTarget = input,
            Placement = PlacementMode.Relative,
            HorizontalOffset = 10,
            VerticalOffset = 10,
            AllowsTransparency = true,
            StaysOpen = true,
            IsHitTestVisible = false,
            Child = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xB4, 0x10, 0x10, 0x10)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0xC8, 0x0B, 0x05, 0x05)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 6, 10, 6),
                IsHitTestVisible = false,
                Child = _overlayText,
            },
        };
        surface.Children.Add(_overlay);   // 자리만 잡아 둔다 — 실제로는 제 창에 뜬다

        // 만난 사람 상자는 지도 오른쪽 위에 겹쳐 둔다. 좌표 상자와 같은 꼴이되 자리만 반대다.
        _people = new Popup
        {
            PlacementTarget = input,
            Placement = PlacementMode.Right,
            AllowsTransparency = true,
            StaysOpen = true,
            IsHitTestVisible = false,
            Child = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xB4, 0x10, 0x10, 0x10)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0xC8, 0x0B, 0x05, 0x05)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 6, 10, 6),
                IsHitTestVisible = false,
                Child = _peopleText,
            },
        };
        surface.Children.Add(_people);



        // 비·눈은 지도 전체를 덮는 층이다 — 미니맵(늘 맨 위인 팝업) 아래에 깔린다.
        _weatherLayer = new MapLayer(_weatherView);

        // 미니맵은 지도 오른쪽 아래다. 자리는 띄울 때 지도 크기로 다시 잡는다(SyncOverlay).
        // 미니맵은 손을 받는다 — 마우스를 올리면 반투명해지고, 오른쪽 위 단추로 풍향·해류를 켠다.
        // 그래서 미니맵 위를 눌러도 아래 지도로는 안 간다.
        _miniPopup = new Popup
        {
            PlacementTarget = input,
            Placement = PlacementMode.Relative,
            AllowsTransparency = true,
            StaysOpen = true,
            IsHitTestVisible = true,
            Child = _mini,
        };
        _mini.HoverChanged += SyncMiniOpacity;
        surface.Children.Add(_miniPopup);

        // 게임 상단 띠. 어느 칸을 띄울지는 도시정보 창에서 켜고 끈다(띠를 오른쪽 단추로 누른다).
        // 이동 모드(정박·해상 이동) 칸은 뺐다 — 게임 띠에 없는 칸이다.
        // 칸은 도시정보 줄 차례 그대로 왼쪽부터 선다 — 원본은 열다섯 칸을 번호 차례로 훑어 켜진 것만
        // 이어 붙인다(0x0047E3E0~0x0047E436). 어느 칸이 켜지는지는 바다·뭍·도시마다 다르다(SyncBarPlace).
        var gameCells = new StackPanel { Orientation = Orientation.Horizontal };
        gameCells.Children.Add(InfoCell(CityInfoMenu.Date, _date));
        gameCells.Children.Add(InfoCell(CityInfoMenu.Crew, _crew));
        gameCells.Children.Add(InfoCell(CityInfoMenu.Stores, _stores));
        gameCells.Children.Add(InfoCell(CityInfoMenu.Coord, _coord));
        gameCells.Children.Add(InfoCell(CityInfoMenu.Gold, _purse));
        gameCells.Children.Add(InfoCell(CityInfoMenu.Fatigue, _tired));
        gameCells.Children.Add(InfoCell(CityInfoMenu.Fame, _fame));
        gameCells.Children.Add(InfoCell(CityInfoMenu.City, _cityLabel));
        gameCells.Children.Add(InfoCell(CityInfoMenu.Language, _language));
        gameCells.Children.Add(InfoCell(CityInfoMenu.Rate, _rate));
        gameCells.Children.Add(InfoCell(CityInfoMenu.DaysLeft, _left));
        gameCells.Children.Add(InfoCell(CityInfoMenu.Morale, _morale));
        gameCells.Children.Add(InfoCell(CityInfoMenu.Wind, _windText));
        gameCells.Children.Add(InfoCell(CityInfoMenu.Current, _currentText));

        // 원본처럼 액자를 깔고 그 위에 칸들을 얹는다(asset/ui/misc-00.png).
        // 그림이 없으면 예전처럼 민색 띠로 물러선다.
        FrameworkElement gameBar = (FrameworkElement?)GameUi.BarFrame(gameCells)
            ?? new Border
            {
                Background = BarFill,
                BorderBrush = BarEdge,
                BorderThickness = new Thickness(0, 0, 0, 2),
                Child = gameCells,
            };
        _gameBar = gameBar;
        gameBar.Visibility = Visibility.Collapsed;

        // 띠를 오른쪽 단추로 누르면 도시정보 창이 뜬다 — 원본처럼 도시 안에서만 낸다.
        gameBar.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            ShowCityInfoMenu(gameBar, e.GetPosition(gameBar));
        };

        // 왼쪽 단추로 누르면 커맨드 창이 뜬다 — 원본도 상단 띠를 누르면 이것이 나온다.
        // 지도에서는 오른쪽 단추가 같은 창을 내는데, 띠에서는 오른쪽이 도시정보 몫이라
        // 왼쪽을 준다. 창은 띠 <b>바로 밑</b>에 붙는다.
        gameBar.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            ShowCommandMenu(gameBar, new Point(e.GetPosition(gameBar).X, gameBar.ActualHeight));
        };

        var root = new DockPanel();
        DockPanel.SetDock(gameBar, Dock.Top);
        root.Children.Add(gameBar);
        // 원본은 지도 아래에도 같은 띠를 하나 둔다 — 짧은 알림이 이 자리에 뜬다.
        var footer = TitleBarStrip(null, _note);
        // 띠를 누르면 마지막 알림을 상자로 다시 편다(0x0040DE30).
        footer.Cursor = System.Windows.Input.Cursors.Hand;
        footer.MouseLeftButtonUp += (_, e) => { e.Handled = true; ReadNote(); };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(surface);
        _mapRoot = root;

        // 타이틀을 지도 위에 겹쳐 둘 수는 없다 — airspace 규칙상 D3D 자식 창이 WPF 를 덮는다.
        // 그래서 겹치지 않고 통째로 갈아 끼운다. 타이틀이 떠 있는 동안은 자식 창 자체가 없다.
        _titleRoot = BuildTitleScreen();
        _screen.Content = _titleRoot;

        // 윈도 제목 줄 대신 크롬처럼 우리가 그린 줄을 얹는다.
        // 왼쪽 위 햄버거에는 앱이 적어 둔 것을 들여다보는 줄을 단다.
        var shell = new DockPanel { LastChildFill = true };
        var titleBar = _titleBar = ChromeTitleBar.Attach(this, out var hamburger,
            // 원본에 없는 줄은 모드 창에서 켜야 뜬다.
            label => label switch
            {
                BarmaidBookRow => GameSettings.ShowBarmaidBookMenu,
                PersonMoveRow => GameSettings.ShowPersonMoveMenu,
                LiveMapRow => GameSettings.ShowLiveMapMenu,
                AddOnsRow => GameSettings.AddOns,
                UserDiscoveriesRow => GameSettings.ExtraDiscoveries,
                UserQuestsRow => UserQuests.On,   // 아직 감춰 둔다(UserQuests.Released)
                _ => true,
            },
            // 햄버거 왼쪽 도시락 — 모드로 켜는 보조 창(여급 수첩 · 인물 이동 · 애드온 · 추가 발견물)만 따로 둔다. 다 꺼 두면 단추째 숨는다.
            [
                // 낯을 튼 여급과 그 궁합. 궁합은 초상화 번호 하나로 갈리는데 화면에서는 볼 길이 없다.
                (BarmaidBookRow, MenuItem(() => BarmaidBookDialog.Show(this, _game))),
                // 누가 어느 도시로 가고 있는지는 지도에 배만 떠 있어 알 길이 없다.
                (PersonMoveRow, MenuItem(() => PersonMoveDialog.Show(this, _game))),
                // 게임 옆에 띄워 두는 세계지도 — 모달이 아니라 게임을 안 세운다(MenuItem 을 안 거친다). 버그 리포트 #30.
                (LiveMapRow, ShowLiveMap),
                // 애드온을 하나씩 켜고 끈다 — 모드 「애드온」을 켜야 줄이 선다.
                (AddOnsRow, MenuItem(() => AddOnListDialog.Show(this))),
                // 사람이 지어 넣는 발견물 — 짓기 · 고치기 · 내보내기 · 불러오기. 개발 창 「발견물」 탭에서 옮겼다(요청).
                // 지은 발견물은 모드 「추가 발견물」을 켜야 게임에 나오므로 그때만 줄이 선다. 닫은 뒤 지도의 발견물 그림을 다시 맞춘다.
                // 먼저 「공유 발견물」 목록을 보이고, 거기서 「발견물 추가」로 짓는 창에 간다(요청).
                (UserDiscoveriesRow, MenuItem(() => { SharedDiscoveryDialog.Open(this, _game, DiscoveryAreaMap); HideCities(); })),
                // 사람이 지어 넣는 퀘스트 — 짓기 · 고치기 · 내보내기 · 불러오기 · 클라우드 공유(요청). 모드 「추가 퀘스트」를 켜야 줄이 선다.
                (UserQuestsRow, MenuItem(() => UserQuestDialog.Open(this, _game))),
            ],
            out _refreshApps,
            // 햄버거 오른쪽 「네비게이션(R)」 — 목적지 도시를 골라 자동항해(도시 안이면 출항부터)를 건다.
            (() => $"네비게이션({GameSettings.NavKey})", NavByKey),
            out _refreshNav,
            // 설정은 게임 띠에 두었다가 햄버거로 옮겼다 — 게임 띠에 없는 칸이라
            // 섞여 있으면 원본과 달라 보인다(개발 창을 옮긴 것과 같은 까닭이다).
            // 지도 배율은 고르는 그 자리에서 지도에 먹인다.
            ("설정", MenuItem(() => SettingsDialog.Show(this, _game.Bgm, s => _host.ApplyMapScale(s)))),
            ("단축키", MenuItem(() => { ShortcutDialog.Show(this); _refreshNav(); })),
            // 업데이트한 뒤 한 번 뜨고 마는 글을 다시 본다 — 새 판 둘의 대목이다.
            ("릴리즈 노트", MenuItem(ShowReleaseNotes)),
            // 글을 써서 보내면 통계 대시보드의 「버그 리포트」 탭에 온다.
            ("버그 리포트", MenuItem(ShowBugReport)),
            // 원본에 없던 발견물(돌묵상어 · 여우원숭이)의 글과 그림이 어디서 왔는지.
            ("출처", MenuItem(() => NoticeDialog.Notes(this, ExtraCredits, "출처"))),
            // 「하드코어 랭킹」 줄은 아직 안 낸다(PlayStats.RankingOpen) — 열 때 여기에 ("하드코어 랭킹", OpenHardcoreRanking) 을 넣는다.
            // 걷은 줄 둘 — 「게임데이터」는 도구 앱 「개발」 차림표로 옮겼고,
            // 「제독 정보」는 자택 차림표에서 여는 길이 있어 창만 남겼다.
            // 「발견물 지도」는 커맨드 「정보」로 옮겼다 — 게임 화면 안에서 여는 편이 찾기 쉽다.
            // 「도구 앱」은 개발 창으로 옮겼다 — 표를 손보는 길이라 개발 쪽이 맞다.
            // 원본에 없는 편의 기능(컨디션·미니맵·바람 화살표·기능·언어·출입 일수)은 모드 창에 모아 두었다.
            ("모드", MenuItem(ShowModDialog)),
            ("개발", MenuItem(ShowDevDialog)));
        DockPanel.SetDock(titleBar, Dock.Top);
        shell.Children.Add(titleBar);
        shell.Children.Add(_screen);
        // 녹화용 거울 층 — 딸린 창(도시 화면)을 이 창 안에 비춰 그린다(모드 실험 「녹화용 창 합치기」). 손은 안 받는다.
        var mirrors = new Canvas { IsHitTestVisible = false };
        Content = new Grid { Children = { shell, mirrors } };
        _captureMirror = new CaptureMirror(this, mirrors);

        // 대화 상자가 떠 있는 동안은 <b>게임 화면만</b> 손을 안 받게 덮는다 —
        // 제목 줄의 최소화·최대화·닫기는 살아 있어야 오른쪽 위 단추로 원본을 끝낼 수
        // 있다(원본이 그렇다).
        // <b>시험하는 동안은 햄버거도 열어 둔다</b> — 미니게임·대사 창 위에서도 설정·개발 창을 연다.
        // 대본이 도는 중에 판을 바꾸면(개발·발견물 지도) 발견·보상이 엉뚱한 상태에 적힐 수 있고, 상자 위에
        // 상자를 열면 기다리는 고리가 겹친다. 내놓을 때는 다시 덮는다: [_screen, hamburger].
        GameWindow.Cover(this, [_screen]);

        PreviewKeyDown += OnTitleKey;   // 타이틀에서만 먹는다(그 안에서 화면을 본다)
        KeyDown += OnMapKey;            // 지도에서 V 저장
        PreviewKeyDown += OnSailKey;    // 항해 글쇠(방향키 따위) — 단추가 스페이스를 먹기 전에 받는다

        // V 글쇠가 어느 창에서든 이 창을 찾을 수 있게 해 둔다.
        Current = this;
        Closed += (_, _) => { if (ReferenceEquals(Current, this)) Current = null; };
        // 하드코어 판은 설정이 바뀔 때마다 켠 모드를 적어 둔다 — 한 번이라도 켰으면 랭킹에 남는다.
        HardcoreRules.Current = () => _game.Player;
        // 바다 인물 함대의 바닷길(모드 「향상된 NPC 이동」) — 지도 배열을 가진 이 창이 길을 찾아 준다.
        PersonWorld.SeaRouter = _host.SeaRouteBetween;
        Closed += (_, _) => PersonWorld.SeaRouter = null;
        Action noteHardcore = () => HardcoreRules.Note(_game.Player);
        GameSettings.Changed += noteHardcore;
        Closed += (_, _) => GameSettings.Changed -= noteHardcore;
        // 휠 확대는 모드 「휠 확대」를 켰을 때만이다 — 원본에 없는 조작이라 꺼 두고 시작한다.
        input.MouseWheel += (_, e) =>
        {
            if (GameSettings.WheelZoom) _host.Zoom(e.Delta > 0 ? 1 : -1, e.GetPosition(input));
        };
        // 오른쪽 단추는 커맨드 창만 낸다. 예전에는 끌면 지도가 밀렸는데, 원본에 없는
        // 조작인 데다 커맨드를 내려다 손이 조금만 흔들려도 지도가 밀려 걷어냈다.
        input.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            // 도시 안에서는 함대 커맨드 창을 안 낸다 — 도시 화면이 제 커맨드 창을 따로 낸다.
            // 물음창으로 멎어 있을 때도 안 낸다.
            if (_host.SeaBlocked || _host.Paused) return;
            // Shift 를 누른 채면 커맨드 창 대신 그 자리로 자동항해를 건다.
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && !_host.IsOnLand)
            {
                if (_host.MouseCell is { } at) Say(AutoSail(at.X, at.Y));
                return;
            }
            ShowCommandMenu(input, e.GetPosition(input));
        };
        input.MouseLeftButtonDown += (_, e) =>
        {
            // 도시 화면이 떠 있으면 지도는 남색 막 아래다 — 닻도 배 놓기도 받지 않는다.
            // 커맨드 창·물음창으로 멎어 있을 때도 마찬가지다. 원본이 서 있는데 손이
            // 먹으면 창 뒤에서 말이 서고 가고, 닻 소리까지 난다.
            if (_host.SeaBlocked || _host.Paused) return;
            // Ctrl 을 누른 채 찍으면 그 자리에 배를 놓는다. 시작 자리를 손으로 잡는 길인데,
            // 게임에는 없는 것이라 모드 창에서 끌 수 있다.
            if (GameSettings.PlaceShipByCtrlClick && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                // 켜 둔 것만으로는 안 적는다(기본으로 켜져 있다) — 실제로 배를 옮기면 하드코어 랭킹에 남는다.
                HardcoreRules.Mark("dev:ctrl-click", _game.Player);
                _host.PlaceShipAt(e.GetPosition(input));
                return;
            }
            // 그냥 찍으면 닻을 내리고 그 자리에 선다. 한 번 더 찍으면 올리고 다시 간다.
            // 뭍에서도 같은 스위치로 말이 서고 다시 간다.
            // 이 클릭이 커서 조타도 깨운다(0x0048B080 이 +0x104 에 1).
            // 자동항해 중이면 이 클릭이 자동항해를 끄고 그 자리에 세운다.
            StopNav();
            _host.SteerArmed = true;
            _host.ToggleAnchor();
            // 내릴 때도 올릴 때도 같은 소리가 난다.
            _game.Sfx?.Play(SoundBank.AnchorPart);
        };
        input.MouseMove += (_, e) => _host.SetMouse(e.GetPosition(input), true);
        // 지도를 벗어나도 "밖" 으로 두지 않는다 — 가장자리로 잘라 계속 그쪽으로 간다(SyncMouse).
        input.MouseLeave += (_, _) => SyncMouse();

        // 초점이 어디로 가는지 보려고 둔 진단(FocusWatch). 다 잡고 나면 지운다.
        FocusWatch.Sink = note => _focusNote = note;

        _statusTimer = new DispatcherTimerLite(TimeSpan.FromMilliseconds(100), () =>
        {
            SyncMouse();
            SyncBarPlace();
            // 배가 없으면 바다에 그릴 배가 없다. 뭍에서는 말이라 배가 없어도 그린다 — 안 그리면 보이지 않는 채로 돌아다닌다.
            _host.ShowShip = _game.Player.Ships.Count > 0 || _host.IsOnLand;
            _status.Text = _focusNote.Length > 0 ? $"{_host.Status}    {_focusNote}"
                                                 : _host.Status;
            // 한 틱의 차례는 원본 고리 그대로다(0x0048EF18~0x0048EF7D) —
            // 조우 → 극지 → 발견 → 도시 발견·입항 물음 → 이동·날 눈금.
            // <b>조우가 걸린 틱은 나머지를 통째로 건너뛴다</b>(0x0048EF1D).
            _folkEntered = MeetFolk();
            if (_folkEntered) return;

            // 극지방은 틱마다 본다(0x0048EF29) — 게임오버면 그 틱의 나머지는 건너뛴다.
            if (!CheckPolar()) return;
            CheckDiscovery();
            SpotCities();
            CheckPort();
            CheckBoard();
            PassTime();
            MarkSeen();
            // 세계지도 창의 지나온 뱃길 — 창을 닫아 둬도 이번 실행 동안은 적어 둔다(모드 「세계지도」를 켰을 때만).
            if (GameSettings.ShowLiveMapMenu && _host.ShipCell is { } trailAt) ShipTrail.Note(WrapCell(trailAt.X), trailAt.Y);
            FillBarTexts();
            if (!_barReady && _started)
            {
                _barReady = true;
                if (_gameBar != null) _gameBar.Visibility = Visibility.Visible;
            }
            if (_overlay.IsOpen) { var (lat, lon) = _host.ShipLatLon; FillOverlay(lat, lon); }
            if (_miniWanted) SyncMiniMap();
            SyncSpeedNote();
            SyncDaysBadge();
            SyncQuickButton();
            SyncQuestButton();
            SyncSeaMusic();
        });

        // 비·눈 층은 제 시계로 돈다 — 상태 시계는 발견물·입항 물음을 <b>그 안에서</b> 띄워 놓고 기다리므로,
        // 거기 얹어 두면 그 창이 떠 있는 동안 층을 거둘 차례가 안 와 창 위로 비가 계속 내렸다.
        _weatherTimer = new DispatcherTimerLite(TimeSpan.FromMilliseconds(100), SyncWeather);
        _weatherTimer.Start();
        Closed += (_, _) => { _weatherTimer.Stop(); _weatherLayer.Dispose(); };
        Loaded += OnLoaded;

        // 애드온(모드) — 지도 위에 Lua 패널을 띄운다. 지도가 보일 때만 뜨는 것은 SyncOverlay 가 알린다.
        UI.AddOns.AddOnHost.Attach(new UI.AddOns.AddOnStage(
            _input, () => _game, () => _started, Say,
            () => _host.ShipCell is null ? null : _host.ShipLatLon,
            () => _host.IsOnLand,
            name => name switch
            {
                "hints" => () => HintsByKey(this),
                "items" => () => ItemsByKey(this),
                "person" => () => PersonByKey(this),
                "patrons" => () => PatronsByKey(this),
                "cargo" => () => CargoByKey(this),
                _ => null,
            }));
        Closed += (_, _) => UI.AddOns.AddOnHost.Detach();
        LocationChanged += (_, _) => UI.AddOns.AddOnHost.Relayout();
        SizeChanged += (_, _) => UI.AddOns.AddOnHost.Relayout();

        // 창을 옮기면 그 위에 얹힌 도시 그림·커맨드 창도 같이 옮긴다 — 원본에서는 지도 안에
        // 그려진 것이라 따로 남을 수가 없다.
        // 안 선 도시도, 아직 모르는 도시도 다가가도 안 물어보고 지도에서도 지운다.
        _host.CityOpen = _game.CityVisible;

        // 지도에 남의 배를 낸다 — 누가 어디 있는지는 인물 세상이 안다.
        _host.FolkAt = FolkAfloat;

        // 자동항해가 도착하거나 막혀서 스스로 멎으면 아래 띠로 알린다.
        _host.AutoSailEnded += AutoSailEnded;
        Closed += (_, _) => _host.AutoSailEnded -= AutoSailEnded;

        GameUi.CarryOwnedWindows(this);
        MapD3DRenderer.WarmShaders();   // 첫 로드에서 창이 몇 초 멈추지 않게 타이틀 동안 마련한다
        if (Application.Current is { } app) GameUi.SpaceToolTips(app);

        // 창이 물러나거나 접히면 좌표 상자도 같이 감춘다 — 제 창이라 그냥 두면 남의 앱 위에 뜬다.
        Activated += (_, _) => SyncOverlay();
        Deactivated += (_, _) =>
        {
            SyncOverlay();
            // 비·눈 층도 곧바로 거둔다 — 제 창이라 그냥 두면 남의 앱이나 발견물·물음 창 위로 계속 내린다.
            // 상태 시계(SyncWeather)에만 맡기면, 그 시계 안에서 창을 띄워 기다리는 동안에는 닿지 않는다.
            _weatherLayer.Hide();
            FocusWatch.After("지도창 초점 잃음");
        };
        StateChanged += (_, _) => SyncOverlay();
        // 함대 · 힌트 같은 쪽지도 접힐 때 걷는다 — 작업표시줄이나 _ 단추로 접으면 Deactivated 가 안 와 바탕화면에 남았다.
        OverlayNotes.Follow(this);
        BgmPlayer.Follow(this);

        // 육상전·일기토가 열려도 비·눈이 그친다(0x0044AA31 · 0x004AA87F) — 발견 대본의 육상전이나
        // 바다 조우의 일기토는 이 창 밖에서 열리므로 판 쪽이 알린다.
        Action endWeather = () => Dispatcher.Invoke(EndWeather);
        LandBattleScene.Opening += endWeather;
        DuelDialog.Opening += endWeather;

        // 원본을 끝낼 때는 늘 마지막 그림(MISC.CDS 파트 9)을 띄우고 닫는다(0x00410F90 → 0x004068E0).
        // END GAME · CONTINUE? 아니오 · 창 닫기가 모두 이 창을 닫으므로 여기 한 자리에서 건다.
        // 원본도 그림 앞에서 소리를 끈다(0x00410FC4 · 0x00410FD8).
        bool farewell = false;
        ShuttingDown = false;   // 개발도구에서 다시 띄운 창이면 지난 판의 표시를 지운다
        Closing += (_, e) =>
        {
            // 화면 밖 시험은 마지막 그림 없이 곧바로 닫는다 — CDS_SHOT 이 찍고 끌 때 6초씩 기다리지 않게.
            if (farewell || e.Cancel || OffscreenTest.Enabled) return;
            farewell = true;
            e.Cancel = true;
            // 닫기 시작했다 — 떠 있던 창을 <b>가장 깊이 딸린 것부터</b> 차례로 닫는다. 한꺼번에 사라지면
            // 그 밑에서 기다리던 코드가 이미 닫힌 창을 주인으로 새 창을 띄우려다 「닫힌 창에는 Owner 속성을…」으로 죽었다.
            ShuttingDown = true;
            CloseOwnedDeepestFirst(this);
            Dispatcher.BeginInvoke(() =>
            {
                _overlay.IsOpen = false;
                _game.Bgm.Stop();
                // 그림이 도는 동안(6초쯤) 항해·날짜·조우가 뒤에서 돌지 않게 판을 세운다 — 원본은 판 고리를 빠져나와 부른다.
                _host.Paused = true;
                _statusTimer.Stop();
                ExitSplash.Show(this, _game.Directory);
                Close();
            });
        };
        Closed += (_, _) =>
        {
            _closed = true;
            LandBattleScene.Opening -= endWeather;
            DuelDialog.Opening -= endWeather;
            _overlay.IsOpen = false;
            _statusTimer.Stop();
            _game.Close();
            FocusWatch.Sink = null;   // 진단 — 다 잡고 나면 지운다
        };
    }

    /// <summary>
    /// 지도가 화면에서 차지한 자리(WPF 단위). 도시 화면이 이 자리를 통째로 덮는다 —
    /// 원본도 도시에 들어가면 지도 영역이 남색으로 덮인다.
    /// </summary>
    /// <summary>
    /// 발견물 지도를 연다 — 온 지도를 밝힌 양피지 위에 발견물 자리와 내 자리를 찍는다.
    /// </summary>
    /// <remarks>
    /// 바탕은 항해지도를 짓는 손을 그대로 쓰되 <b>다 밝힌 지도</b>로 부른다. 게임에는 없는
    /// 창이라 햄버거 차림표에 둔다 — 원본 항해지도는 표식을 하나도 안 찍는다.
    /// </remarks>
    /// <summary>커맨드 「정보」의 발견물 지도 줄 이름. 모드 창이 이 줄을 켜고 끈다.</summary>
    internal const string DiscoveryMapRow = "발견물 지도";

    /// <summary>도시락 단추를 보일지 다시 정한다 — 모드 창을 닫을 때 부른다.</summary>
    private Action _refreshApps = () => { };

    /// <summary>제목 줄 「네비게이션」 단추의 글자를 다시 적는다 — 단축키를 바꾼 뒤 부른다.</summary>
    private Action _refreshNav = () => { };

    private bool _navOpen;

    /// <summary>
    /// 네비게이션 — 목적지 도시를 고르는 창을 연다. 제목 줄 단추와 단축키(<see cref="GameSettings.NavKey"/>)가 부른다.
    /// </summary>
    internal void NavByKey()
    {
        if (!_started || _navOpen || !ReferenceEquals(_screen.Content, _mapRoot)) return;
        // 도시 안에서는 고르면 곧바로 출항한다(ShowAutoSailDialog). 육지에서는 배가 없어 세계지도를 띄운다(요청) —
        // 거기서 도시나 자리를 골라 걸어갈 수 있다(「뭍 자동이동」). 모드 「세계지도」를 꺼 두었어도 연다.
        // 함대가 없는 도시(걸어서 들어온 마을)도 배로 못 떠나니 같다.
        if (_host.IsOnLand && !_host.SeaBlocked || _cityView is { CanSailOut: false }) { ShowLiveMap(); return; }

        _navOpen = true;
        try { Hold(ShowAutoSailDialog); }
        finally { _navOpen = false; }
    }

    /// <summary>
    /// 모드 「도시 그림 업스케일링」 — 아직 안 키운 도시 그림을 뒤에서 차례로 키운다(<see cref="CityUpscale.Prefill"/>).
    /// 게임을 처음 열 때와 모드를 켤 때 부른다. 이미 돌고 있으면 그대로 둔다.
    /// </summary>
    internal void StartCityUpscale()
    {
        CityUpscale.Enabled = () => GameSettings.CityPicUpscale;
        CityUpscale.Say = text => Dispatcher.BeginInvoke(() => Say(text));
        if (!GameSettings.CityPicUpscale || !_started) return;
        if (_game.CityPics is not { } pictures) return;
        // 그림 풀기는 UI 실에서 한다 — 묶음 파일 읽기를 실 여럿이 나눠 쓰지 않게.
        CityUpscale.Prefill(pictures.Count,
                            id => Dispatcher.Invoke(() => pictures.TryGetBgra(id)),
                            CityPictures.Width, CityPictures.Height);
    }

    /// <summary>도시락의 여급 수첩 줄 이름. 모드 창이 이 줄을 켜고 끈다.</summary>
    internal const string BarmaidBookRow = "여급 수첩";

    /// <summary>도시락의 인물 이동 줄 이름. 모드 창이 이 줄을 켜고 끈다.</summary>
    internal const string PersonMoveRow = "인물 이동";

    /// <summary>도시락의 세계지도 줄 이름. 모드 창이 이 줄을 켜고 끈다.</summary>
    internal const string LiveMapRow = "세계지도";

    /// <summary>도시락의 애드온 줄 이름. 모드 「애드온」이 이 줄을 켜고 끈다.</summary>
    internal const string AddOnsRow = "애드온";

    /// <summary>도시락의 커스텀 발견물 줄 이름. 모드 「추가 발견물」이 이 줄을 켜고 끈다.</summary>
    internal const string UserDiscoveriesRow = "추가 발견물";

    /// <summary>도시락의 추가 퀘스트 줄 이름. 모드 「추가 퀘스트」가 이 줄을 켜고 끈다.</summary>
    internal const string UserQuestsRow = "추가 퀘스트";

    private void ShowDiscoveryMap()
    {
        var all = new ExploredMap();
        all.RevealAll();

        var chart = _host.Chart(all, out int w, out int h);
        if (chart == null) { NoticeDialog.Show(this, "지도를 아직 못 읽었습니다"); return; }

        var at = _host.ShipCell is { } cell ? ((double, double)?)(cell.CellX, cell.CellY) : null;
        var cities = KnownCityMarks();
        var inTown = TownDiscoveryCells();

        // 모드 「뭍 자동이동」 — 뭍에 있을 때 발견물 점을 오른쪽 단추로 누르면 그 자리까지 걸어간다.
        Func<double, double, (bool, string)>? walk = GameSettings.LandAutoWalk && _host.IsOnLand
            ? (x, y) => _host.StartAutoWalk(x, y)
            : null;
        // 도시 화면이 떠 있으면 그 창을 주인으로 삼는다 — 세계지도가 주인이면 도시 화면과 형제가 되어, 다른 창에
        // 갔다 오면 Windows 가 형제 차례를 되살리며 도시 화면 · 그 쪽지들이 발견물 지도 위로 올라왔다.
        Window owner = _cityView is { IsVisible: true } town ? town : this;
        DiscoveryMapDialog.Show(owner, chart, w, h, _game.Discoveries?.Table, _game.Player, at,
                                WindTable.Open(_game.Directory), GameSettings.DiscoveryMapWarp ? WarpTo : null,
                                AutoSail, cities, inTown, walk,
                                EventsDoneDiscoveries());
    }

    /// <summary>
    /// 지도에 찍을 도시 — 지금 아는 도시만(자동항해 고르기와 같다). 도서관이 있으면 동그라미에 「도」.
    /// 발견물 지도와 세계지도 창이 같이 쓴다.
    /// </summary>
    private List<(string Name, double X, double Y, bool Library)> KnownCityMarks()
    {
        // 도서관은 원본 건물표로 가린다(cities.json 은 손으로 적어 항주 · 베니스가 빠져 있었다).
        return Enumerable.Range(0, GameMapCoords.CityCount)
            .Where(id => _game.CityVisible(id))
            .Select(id => GameMapCoords.TryCityCell(id, out double cx, out double cy)
                ? ((string, double, double, bool)?)(_game.CityName(id), cx, cy,
                                                    _game.Buildings is { } bt
                                                        ? bt.Find(id, "도서관") != null
                                                        : _game.CityTable.Find(id)?.HasLibrary == true)
                : null)
            .OfType<(string Name, double X, double Y, bool Library)>()
            .ToList();
    }

    /// <summary>건물 속에서 찾는 발견물(진흙 모스크 따위)은 바다 · 뭍 자리가 없다 — 그 도시 자리로 찍는다. 발견물 번호 → 칸.</summary>
    private Dictionary<int, (double X, double Y)> TownDiscoveryCells()
    {
        var inTown = new Dictionary<int, (double X, double Y)>();
        foreach (var b in _game.Buildings?.Buildings ?? [])
            if (b.IsDiscovery && !inTown.ContainsKey(b.Discovery)
                && GameMapCoords.TryCityCell(b.City, out double bx, out double by))
                inTown[b.Discovery] = (bx, by);
        return inTown;
    }

    /// <summary>
    /// 세계지도 창을 띄운다 — 모달이 아니라 곧바로 돌아오고, 떠 있는 동안 게임은 그대로 흐른다(버그 리포트 #30).
    /// </summary>
    /// <remarks>
    /// 도구 앱의 「좌표 추적」 세계지도는 원본 CDS_95 만 따라가 리메이크와 안 맞아서, 그 쓰임(배 자리 · 지나온 뱃길 ·
    /// 마우스 칸 정보)만 게임 안으로 옮겼다. 발견물은 발견물 지도와 같은 셈(찾음 · 사건 마침 · 건물 속은 도시 자리)이다.
    /// 발견물 목록은 2초에 한 번만 다시 센다 — 창이 0.5초마다 묻는다.
    /// </remarks>
    private void ShowLiveMap()
    {
        if (!_started) return;
        LiveMapWindow.Toggle(this, LiveSource());
    }

    /// <summary>
    /// 매입 정보 「시세」 — 세계지도를 도시 고르기로 띄워, 도시를 누르면 그 도시에서 비싸게 팔리는 교역품을 띄운다(요청).
    /// 지도는 닫을 때까지 떠 있어 도시를 여럿 견줘 볼 수 있다.
    /// </summary>
    internal void ShowCityPrices(Window owner)
    {
        if (!_started) return;
        LiveMapWindow.ShowCityPick(owner, LiveSource() with
        {
            SailToCity = null,
            SailToSpot = null,
            CityPrices = null,
            CityLibrary = null,
            CityClick = (map, x, y) =>
            {
                int city = CityAtCell(x, y);
                if (city >= 0) CityPriceDialog.Show(map, _game, city);
            },
        });
    }

    /// <summary>술집 주인이 댄 도시 — 세계지도를 그 도시 가운데로 띄우고 마커를 깜빡인다(요청). 닫을 때까지 기다린다.</summary>
    internal void ShowCityOnMap(Window owner, int city)
    {
        if (!_started || !GameMapCoords.TryCityCell(city, out double x, out double y)) return;
        // 대사 창 위에 모달로 뜬다 — 여기서 자동이동을 고르면 떠나는 일을 쥐고 있다가, 지도와 대사 창을 다 닫은 뒤에 한다(요청).
        _holdLeave = true;
        _heldLeave = null;
        try { LiveMapWindow.ShowBlinking(owner, LiveSource(), x, y); }
        finally { _holdLeave = false; }
        if (_heldLeave is not { } leave) return;
        _heldLeave = null;
        owner.Close();
        Dispatcher.BeginInvoke(leave, System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    /// <summary>도시를 떠나는 일을 뒤로 미루고 있는지와 그 일(<see cref="ShowCityOnMap"/>).</summary>
    private bool _holdLeave;
    private Action? _heldLeave;

    /// <summary>자동이동을 걸고 도시를 떠나는 일 — 지도 창의 손이 끝난 뒤에 한다.</summary>
    private void LeaveLater(Action leave)
    {
        if (_holdLeave) _heldLeave = leave;
        else Dispatcher.BeginInvoke(leave);
    }

    /// <summary>세계지도 도시 표식 자리(칸)의 도시 번호. 없으면 -1.</summary>
    private int CityAtCell(double cellX, double cellY) =>
        Enumerable.Range(0, GameMapCoords.CityCount).FirstOrDefault(id => _game.CityVisible(id)
            && GameMapCoords.TryCityCell(id, out double cx, out double cy) && Math.Abs(cx - cellX) < 0.01 && Math.Abs(cy - cellY) < 0.01, -1);

    /// <summary>세계지도 창이 지도에서 읽어 오는 것들 — 늘 떠 있는 창과 시세 도시 고르기가 함께 쓴다.</summary>
    private LiveMapWindow.Source LiveSource()
    {
        Dictionary<int, (double X, double Y)>? inTown = null;
        List<(string Name, double X, double Y, bool Found)> spots = [];
        DateTime spotsAt = DateTime.MinValue;

        IReadOnlyList<(string Name, double X, double Y, bool Found)> Spots()
        {
            var now = DateTime.UtcNow;
            if (now - spotsAt < TimeSpan.FromSeconds(2)) return spots;
            spotsAt = now;
            inTown ??= TownDiscoveryCells();
            var done = EventsDoneDiscoveries();
            var list = new List<(string Name, double X, double Y, bool Found)>();
            foreach (var row in _game.Discoveries?.Table.Discoveries ?? [])
            {
                if (row.IsTreasure) continue;   // 비보는 발견물이 아니다 — 발견물 지도의 「비보」 켜에만 찍는다(요청)
                double x, y;
                if (row.HasPlace) { x = (row.X1 + row.X2) / 2.0; y = (row.Y1 + row.Y2) / 2.0; }
                else if (inTown.TryGetValue(row.Id, out var town)) (x, y) = town;
                else continue;
                list.Add((row.Name, x, y, _game.Player.HasFound(row.Id) || done.Contains(row.Id)));
            }
            return spots = list;
        }

        return new LiveMapWindow.Source(
            Ship: () => _host.ShipCell is { } c ? (WrapCell(c.X), c.Y) : null,
            MapVersion: () => _host.ShownMapVersion,
            Tiles: _host.GameTiles,
            Parchment: () =>
            {
                var all = new ExploredMap();
                all.RevealAll();
                return _host.Chart(all, out int w, out int h) is { } px ? (px, w, h) : null;
            },
            IsLand: _host.IsLandCell,
            Cities: KnownCityMarks,
            Spots: Spots,
            SailToCity: SailToCityAt,
            SailToSpot: SailToSpotAt,
            PlannedRoute: () => _host.AutoRoute is { } route ? (route, _host.AutoWaypointIndex) : null,
            CityPrices: (map, x, y) =>
            {
                int city = CityAtCell(x, y);
                if (city >= 0) CityPriceDialog.Show(map, _game, city);
            },
            CityLibrary: (map, x, y) =>
            {
                int city = CityAtCell(x, y);
                if (city >= 0) CityLibraryDialog.Show(map, _game, city);
            },
            CityPeople: CityPeopleAt,
            // 해가 바뀌면(후원자 교대 · 여급 등장 · 물러남) · 아내를 맞으면 「스」 · 「여」를 다시 찍는다.
            PeopleVersion: () => _game.Player.Date.Year * 1000 + _game.Player.SpouseId + 1);
    }

    /// <summary>
    /// 세계지도 창 도시 점 위 「스」 · 「여」 — 그 도시에 지금 앉아 있는 후원자, 지금 술집에 나와 있는 여급(요청).
    /// 여급은 술집과 같은 셈이다(15~40살 · 아내와 마을을 떠난 옛 아내는 빼고). 아직 말을 안 걸어 본 여급은 이름 대신 「?」.
    /// </summary>
    private (string[] Sponsors, string[] Barmaids, bool Market) CityPeopleAt(double x, double y)
    {
        int city = CityAtCell(x, y);
        if (city < 0) return ([], [], false);
        var player = _game.Player;
        int year = player.Date.Year;

        var sponsors = new List<string>();
        if (_game.Sponsors is { KnowsSeats: true } table)
            foreach (int building in table.Sponsors.Where(s => s.City == city).Select(s => s.Building).Distinct())
                if (table.SeatedAt(city, building, year) is { } seated && !sponsors.Contains(seated.Name))
                    sponsors.Add(seated.Name);

        var maids = (_game.Barmaids?.Working(city, year, id => id == player.SpouseId || player.HasLeftTown(id)) ?? [])
            .Select(b => player.HasMetBarmaid(b.Id) ? b.Name : "?").ToArray();
        // 「시」 — 시장(건물 7)이 선 도시(요청).
        bool market = _game.CityRows?.HasBuilding(city, MarketCode) ?? false;
        return ([.. sponsors], maids, market);
    }

    /// <summary>가로로 이어진 칸 자리를 0~2500 으로 접는다.</summary>
    private static double WrapCell(double x)
    {
        const double w = WorldMapRenderer.UnfoldedW;
        x %= w;
        return x < 0 ? x + w : x;
    }

    /// <summary>
    /// 대본이 발견을 안 적는 사건(코페르니쿠스의 망원경 · 돌고래 따위) 가운데 사건을 마친 것 — 발견물 지도와
    /// 미니맵이 찾은 것으로 찍는다.
    /// </summary>
    private HashSet<int> EventsDoneDiscoveries() => _game.Player.Settled
        .Where(id => !_game.Player.HasFound(id) && !Engine.Disev.DisevRunner.RecordsDiscovery(_game, id))
        .ToHashSet();

    /// <summary>
    /// 발견물 지도에서 오른쪽 단추로 짚은 칸으로 함대를 옮긴다. 옮긴 칸을 돌려준다.
    /// </summary>
    /// <remarks>
    /// 도시 안이거나 뭍에 올라 있으면 안 옮긴다 — 그 자리에서 배만 바다로 빼면 상륙·입항
    /// 상태가 어긋난다. 바다에서는 가까운 물칸에 <b>닻을 내린 채</b> 선다(PlaceAtSea).
    /// </remarks>
    private (double X, double Y)? WarpTo(double cellX, double cellY)
    {
        if (_host.SeaBlocked || _host.IsOnLand) return null;
        if (!_host.PlaceAtSea(cellX, cellY, waterOnly: true)) return null;
        return _host.ShipCell is { } cell ? (cell.X, cell.Y) : null;
    }

    /// <summary>
    /// 세계지도 창 빈 곳 오른쪽 단추 「여기로 자동이동」 — 그 칸까지 자동항해를 건다(요청). 걸렸으면 빈 글, 아니면 까닭.
    /// 도시 안이면 도시 자동이동처럼 걸어 두고 곧바로 출항한다 — 자동항해는 도시 창이 닫히면서 걸린다(요청).
    /// 도시 밖 육지에서는 못 건다.
    /// </summary>
    private string SailToSpotAt(double cellX, double cellY)
    {
        if (_cityView is { } town)
        {
            if (town is not { CanSailOut: true }) return WalkFromTown(town, cellX, cellY, WorldMapHost.SpotText(cellX, cellY) + "까지 걸어갑니다");
            var spot = (cellX, cellY);
            _sailTo = -1;
            _sailSpot = spot;
            LeaveLater(() =>
            {
                if (_cityView != town || _sailSpot != spot || town.SailNow()) return;
                Say($"출항하면 {WorldMapHost.SpotText(cellX, cellY)}까지 자동항해합니다");
            });
            return "";
        }
        if (_host.SeaBlocked) return Lang.T("바다에 있을 때만 자동이동할 수 있습니다");
        if (_host.IsOnLand)
        {
            // 육지면 모드 「뭍 자동이동」으로 걸어간다 — 발견물 지도에서만 되던 것을 세계지도 창에도(요청).
            if (!GameSettings.LandAutoWalk) return Lang.T("육지에서 걸어가려면 모드 창 「실험」 탭의 「뭍 자동이동」을 켜 주세요");
            var (walked, said) = _host.StartAutoWalk(cellX, cellY);
            if (!walked) return Lang.T(said);
            CloseCommandForAutoMove();
            Say($"{WorldMapHost.SpotText(cellX, cellY)}까지 걸어갑니다");
            return "";
        }
        var (ok, message) = _host.StartAutoSail(cellX, cellY);
        if (!ok) return message;
        CloseCommandForAutoMove();
        NavStarted("livemap");
        // 「그곳까지」 대신 짚은 자리의 위도 · 경도(요청).
        Say($"{WorldMapHost.SpotText(cellX, cellY)}까지 {message}");
        return "";
    }

    /// <summary>
    /// 함대가 없는 도시(걸어서 들어온 마을)에서 자동이동을 골랐다 — 성문으로 나서 걸어간다(모드 「뭍 자동이동」, 제보 — 함대가 없다고 막혔다).
    /// 걸었으면 빈 글, 아니면 까닭. 걷기는 도시 창이 닫히면서 걸린다.
    /// </summary>
    private string WalkFromTown(CityPicView town, double x, double y, string say, int city = -1)
    {
        if (!GameSettings.LandAutoWalk) return Lang.T("육지에서 걸어가려면 모드 창 「실험」 탭의 「뭍 자동이동」을 켜 주세요");
        if (!_host.CanWalkFrom(_game.Player.CityId, x, y)) return Lang.T("걸어서 갈 수 없는 곳이고, 이 도시에는 함대가 없어 배로도 떠날 수 없습니다");
        _sailTo = -1;
        _sailSpot = null;
        var walk = (x, y, say, city);
        _walkSpot = walk;
        LeaveLater(() =>
        {
            // 관문에서 막혔으면 걸어 둔 것도 지운다 — 까닭은 관문이 말했다.
            if (_walkSpot == walk && (_cityView != town || !town.WalkNow())) _walkSpot = null;
        });
        return "";
    }

    /// <summary>도시를 나서면 걸어갈 자리와 그때 띠에 적을 말(<see cref="WalkFromTown"/>). 없으면 null.</summary>
    private (double X, double Y, string Say, int City)? _walkSpot;

    /// <summary>
    /// 그 칸까지 자동항해를 건다 — 지도 클릭(주 지도 Shift+오른쪽 클릭 · 발견물지도
    /// Shift+오른쪽 클릭)과 도시 이름 고르기(<see cref="AutoSailDialog"/>)가 같이 쓴다.
    /// </summary>
    private string AutoSail(double cellX, double cellY)
    {
        var (ok, message) = _host.StartAutoSail(cellX, cellY);
        if (ok) NavStarted("map");
        return message;
    }

    /// <summary>
    /// 지금 주인공의 이름 · 나라 · 능력치 · 기함 선체 · 투자를 게임 통계에 적어 둔다(<see cref="PlayStats.Hero"/>) — 도시를 나설 때와 끌 때.
    /// </summary>
    public void NoteHero()
    {
        var player = _game.Player;
        PlayStats.Hero(player.GameId, player.Name, _game.Nations?.Find(player.Nation)?.Name ?? "", player.Date,
                       [.. player.Abilities.Select(Ability.Display)], player.FlagshipHull?.Hull.Name ?? "",
                       player.Investments.Select(p => KeyValuePair.Create(_game.CityName(p.Key), p.Value)));
    }

    /// <summary>
    /// 세계지도 창에서 도시 점 · 이름을 오른쪽 단추로 눌러 「자동이동」을 골랐다 — 네비게이션에서 그 도시를 고르고 첫 길(가장 빠른 길,
    /// 내륙 도시면 배 + 걷기가 가장 빠른 자리)로 떠난 것과 같다(요청). 도시 안이면 출항하면서 걸린다.
    /// </summary>
    /// <returns>알릴 말 — 지도 창 아래 줄에 뜬다. 걸었으면 아래 띠에도 알린다.</returns>
    private string SailToCityAt(double cellX, double cellY)
    {
        int city = CityAtCell(cellX, cellY);
        if (city < 0) return Lang.T("그 도시를 찾지 못했습니다");
        string name = _game.CityName(city);
        var town = _cityView;
        bool inCity = town != null;
        if (inCity && city == _game.Player.CityId) return Lang.T("지금 있는 도시입니다");
        if (town is { CanSailOut: false })
            return GameMapCoords.TryCityCell(city, out double townX, out double townY)
                ? WalkFromTown(town, townX, townY, $"[{name}]{GameUi.Josa(name, "으로", "로")} 걸어갑니다", city)
                : Lang.T("그 도시를 찾지 못했습니다");
        if (!inCity && _host.SeaBlocked) return Lang.T("바다에 있을 때만 자동이동할 수 있습니다");
        if (!inCity && _host.IsOnLand)
        {
            // 육지면 모드 「뭍 자동이동」으로 그 도시까지 걸어간다 — 자리를 찍을 때(SailToSpotAt)와 같다(제보 — 도시를 고르면 바다에서만 된다고 막혔다).
            if (!GameSettings.LandAutoWalk) return Lang.T("육지에서 걸어가려면 모드 창 「실험」 탭의 「뭍 자동이동」을 켜 주세요");
            if (!GameMapCoords.TryCityCell(city, out double walkX, out double walkY)) return Lang.T("그 도시를 찾지 못했습니다");
            var (walked, said) = _host.StartAutoWalk(walkX, walkY, city);
            if (!walked) return Lang.T(said);
            CloseCommandForAutoMove();
            Say($"[{name}]{GameUi.Josa(name, "으로", "로")} 걸어갑니다");
            return "";
        }
        if (SailGoals(city) is not [var goal, ..]) return Lang.T("바닷길을 찾지 못했습니다");

        _sailTo = city;
        _sailSpot = null;
        _sailGoal = goal;
        if (inCity)
        {
            // 네비게이션과 같다 — 걸어 두고 곧바로 출항한다. 자동항해는 도시 창이 닫히면서 걸린다.
            LeaveLater(() =>
            {
                if (_cityView != town || _sailTo != city || town!.SailNow()) return;
                Say($"출항하면 [{name}]{GameUi.Josa(name, "으로", "로")} 자동항해합니다");
            });
            return "";
        }
        var (ok, message) = _host.StartAutoSail(goal.X, goal.Y, goal.City, goal.Exact, goal.Kind);
        if (!ok) { _sailTo = -1; return message; }
        CloseCommandForAutoMove();
        NavStarted(goal.Tag + ":map");
        Say($"[{name}]까지 {message}");
        return "";
    }

    /// <summary>
    /// 세계지도 창에서 자동이동을 걸면 떠 있던 커맨드 창을 닫는다 — 커맨드 창이 떠 있는 동안 게임이 서 있어,
    /// 세계지도만 닫히고 커맨드 창을 손으로 닫아야 떠났다(요청).
    /// </summary>
    private void CloseCommandForAutoMove()
    {
        if (!CommandMenu.IsOpen) return;
        CommandMenu.Close();
        if (!_asking && !_host.SeaBlocked) _host.Paused = false;
    }

    /// <summary>자동항해를 걸었다 — 무엇을 골랐는지 적는다(<see cref="PlayStats.Nav"/>).</summary>
    /// <param name="pick">고른 길 — quick · short · land-fast · land-lesswalk · land-near · map(지도를 찍었다).</param>
    /// <remarks>
    /// 조타(helm:*) · 건 자리(from:*)는 이제 안 센다 — 답이 이미 나왔고(속도 중시 97%), 메시지마다 끼어 D1 쓰기 몫만 먹었다.
    /// </remarks>
    private void NavStarted(string pick) => PlayStats.Nav("pick:" + pick);

    /// <summary>
    /// 이름으로 고른 자동항해의 목적지 도시. 없으면 −1.
    /// </summary>
    /// <remarks>
    /// 원본에는 없는 것이다. <b>도시 안에서 고르면 그 자리에서 출항해</b> 그리로 자동항해가 걸리고,
    /// 그 도시의 항구에 닿으면 「들어가겠습니까」를 묻지 않고 들어간다 — 가는 길에 스치는 딴 항구도 묻지 않는다.
    /// 출항을 막는 것 · 걱정스러운 물음과 적대 도시 차림표는 그대로 사람이 답한다 — 거기서 물러서면 걸어 둔
    /// 채로 남아, 손으로 출항할 때 걸린다. 자동항해가 딴 까닭으로 꺼지면 같이 지운다.
    /// </remarks>
    private int _sailTo = -1;

    /// <summary>지금 떠 있는 도시 창. 바다 · 뭍에 있으면 null.</summary>
    private CityPicView? _cityView;

    /// <summary>도시 이름으로 자동항해 목적지를 고르는 창을 연다 — 지금 아는 도시만 나온다.</summary>
    private void ShowAutoSailDialog()
    {
        int here = _host.SeaBlocked ? _game.Player.CityId : -1;
        var cities = Enumerable.Range(0, GameMapCoords.CityCount)
            .Where(id => id != here && _game.CityVisible(id))
            .Select(id => (Id: id, Name: _game.CityName(id), Culture: _game.CultureOf(id),
                           Harbor: _game.CityRows?.HasBuilding(id, HarborCode) ?? true));

        bool inCity = _host.SeaBlocked;
        var town = _cityView;

        // 미리보기에 깔 세계 지도 — 발견물 지도와 같은 그림이다(점 하나가 칸 넷).
        System.Windows.Media.Imaging.BitmapSource? chart = null;
        var all = new ExploredMap();
        all.RevealAll();
        if (_host.Chart(all, out int chartW, out int chartH) is { } dots)
        {
            chart = System.Windows.Media.Imaging.BitmapSource.Create(
                chartW, chartH, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, dots, chartW * 4);
            chart.Freeze();
        }

        // 맨 앞 탭 — 자주 간 도시 20곳(간 횟수 차례, 같으면 도시 번호 차례). 지금 있는 도시는 빠진다.
        var frequent = _game.Player.CityVisits.Where(v => v.Key != here)
            .OrderByDescending(v => v.Value).ThenBy(v => v.Key).Take(FrequentCities).Select(v => v.Key).ToList();

        // 둘째 탭 — 최근에 들른 도시 20곳(요청). 행적의 입항(갈래 1)을 새것부터 훑어 겹치지 않게 모은다. 지금 있는 도시는 빠진다.
        var recent = _game.Player.Traces.Where(t => t.Kind == Player.TraceArrival && t.A >= 0 && t.A != here)
            .Reverse().Select(t => t.A).Distinct().Take(FrequentCities).ToList();

        // 먼저 골라 둘 도시 — 계약 뒤 처음 열면 그 발견물에서 가장 가까운 도시, 아니면 바다에서 열었을 때 마지막으로 간 도시.
        int preselect = -1;
        string? suggestion = null;
        if (_game.Player.Contract is { } deal && !ReferenceEquals(deal, _navSuggested))
        {
            _navSuggested = deal;
            if (ContractSpot() is { } spot && NearestCity(spot, cities.Select(c => c.Id)) is { } near and >= 0)
            {
                preselect = near;
                suggestion = $"{Lang.T("계약 발견물에서 가장 가까운 도시")}: {Lang.T(_game.CityName(near))}";
            }
        }
        if (preselect < 0 && !inCity) preselect = _game.Player.LastCity;

        // 창이 띄운 후보들 — 고른 차례로 여기서 되찾는다.
        var goals = new List<SailGoal>();
        // 도시 화면이 떠 있으면 그 창을 주인으로 삼는다(ShowDiscoveryMap 과 같다) — 지도 창이 주인이면 다른 앱에 갔다 올 때
        // 도시 화면이 이 창 위로 올라오고, 덮개도 지도 창에만 씌워져 창을 띄운 채 항구를 눌러 출항할 수 있었다(버그 리포트 #153).
        Window owner = town is { IsVisible: true } ? town : this;
        var (chosen, pick) = AutoSailDialog.Show(owner, cities, chart, id =>
        {
            if (!GameMapCoords.TryCityCell(id, out double cx, out double cy))
                return (false, "그 도시의 좌표를 모릅니다", []);
            if (inCity && town is not { CanSailOut: true })
                return (false, "이 도시에는 함대가 없어 배로 떠날 수 없습니다", []);

            goals.Clear();
            var plans = new List<AutoSailDialog.Plan>();
            foreach (var goal in SailGoals(id))
            {
                if (_host.PreviewRoute(goal.X, goal.Y, goal.Kind) is not { } found) continue;
                double walk = goal.Afoot ? _host.WalkTicks((goal.X, goal.Y), id) : 0;
                // 같은 길이 두 번 나오면(빠른 길이 곧 짧은 길일 때) 하나만 낸다.
                if (plans.Any(had => SameRoute(had.Route, found.Route))) continue;
                goals.Add(goal);
                plans.Add(new AutoSailDialog.Plan(goal.Label, DaysNote(found.Ticks, walk), found.Route,
                                                  goal.Afoot ? (cx, cy) : null, WorldMapHost.DescribeRoute(found.Route)));
            }
            if (plans.Count == 0) return (false, "바닷길을 찾지 못했습니다", []);

            string name = _game.CityName(id);
            return (true, goals[0].Afoot ? $"[{name}] 가는 길 (내륙 도시라 배를 대고 걸어갑니다)" : $"[{name}] 가는 길", plans);
        }, frequent, preselect, suggestion, recent);

        if (chosen < 0 || pick < 0 || pick >= goals.Count) return;
        _sailTo = chosen;
        _sailSpot = null;
        _sailGoal = goals[pick];

        // 도시 안이면 걸어 두고 곧바로 출항한다 — 자동항해는 도시 창이 닫히면서 걸린다.
        if (inCity)
        {
            if (town == null) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (_cityView != town || _sailTo != chosen || town.SailNow()) return;
                string name = _game.CityName(chosen);
                Say($"출항하면 [{name}]{GameUi.Josa(name, "으로", "로")} 자동항해합니다");
            });
            return;
        }

        var (ok, message) = _host.StartAutoSail(_sailGoal.X, _sailGoal.Y, _sailGoal.City, _sailGoal.Exact, _sailGoal.Kind);
        if (ok) { NavStarted(_sailGoal.Tag); Say($"[{_game.CityName(chosen)}]까지 {message}"); }
        else { _sailTo = -1; Say(message); }
    }

    /// <summary>네비게이션 맨 앞 「자주 간 도시」 탭에 놓는 도시 수.</summary>
    private const int FrequentCities = 20;

    /// <summary>
    /// 네비게이션이 가장 가까운 도시를 골라 준 계약 — 계약을 맺은 뒤 처음 열 때만 골라 준다. 세이브를 불러오면 다시 한 번 골라 준다.
    /// </summary>
    private Contract? _navSuggested;

    /// <summary>
    /// 지금 계약한 발견물의 자리(펼친 칸) — 아직 못 찾은 것 가운데 지도에 자리가 있으면 그 네모 한가운데,
    /// 도시 건물 속에서 찾는 것이면 그 도시 자리다. 계약이 없거나 자리를 모르면 null.
    /// </summary>
    private (double X, double Y)? ContractSpot()
    {
        var player = _game.Player;
        if (player.Contract is not { } deal || _game.Hints?.Find(deal.Hint) is not { } hint
            || _game.Discoveries?.Table is not { } table) return null;
        foreach (var row in table.Discoveries)
        {
            if (row.Hint != hint.Discovery || player.HasFound(row.Id)) continue;
            if (row.HasPlace) return ((row.X1 + row.X2) / 2.0, (row.Y1 + row.Y2) / 2.0);
            foreach (var b in _game.Buildings?.Buildings ?? [])
                if (b.IsDiscovery && b.Discovery == row.Id && GameMapCoords.TryCityCell(b.City, out double bx, out double by))
                    return (bx, by);
        }
        return null;
    }

    /// <summary>그 자리에서 가장 가까운 도시(곧은 거리, 날짜변경선 너머도 잰다). 없으면 null.</summary>
    private static int? NearestCity((double X, double Y) spot, IEnumerable<int> cities)
    {
        int? best = null;
        double bestDistance = double.MaxValue;
        foreach (int id in cities)
        {
            if (!GameMapCoords.TryCityCell(id, out double cx, out double cy)) continue;
            double dx = Math.Abs(cx - spot.X);
            dx = Math.Min(dx, WorldMapRenderer.UnfoldedW - dx);
            double distance = dx * dx + (cy - spot.Y) * (cy - spot.Y);
            if (distance < bestDistance) { bestDistance = distance; best = id; }
        }
        return best;
    }

    /// <summary>그 도시로 가는 자동항해 한 가지 — 향할 칸과 길을 고르는 법.</summary>
    /// <param name="City">어귀 도착을 볼 도시. 어귀로 가는 길이 아니면 −1.</param>
    /// <param name="Exact">그 칸까지 끝까지 갈지.</param>
    /// <param name="Afoot">배를 대고 걸어가야 하는지(항구 없는 내륙 도시).</param>
    /// <param name="Tag">게임 통계에 적는 이름 — quick · short · land-fast · land-lesswalk · land-near.</param>
    private readonly record struct SailGoal(string Label, double X, double Y, int City, bool Exact, bool Afoot,
                                            WorldMapHost.RouteKind Kind, string Tag);

    /// <summary>네비게이션에서 고른 길 — 도시 안에서 골랐으면 출항한 뒤 이것으로 건다.</summary>
    private SailGoal _sailGoal;

    /// <summary>도시 안에서 세계지도 「여기로 자동이동」으로 걸어 둔 칸 — 출항한 뒤 그리로 자동항해한다. 없으면 null.</summary>
    private (double X, double Y)? _sailSpot;

    /// <summary>
    /// 그 도시로 가는 길 후보. 앞의 것이 기본이다.
    /// </summary>
    /// <remarks>
    /// 항구가 있으면 그 어귀(입항 물음이 뜨는 자리)로 가는 「가장 빠른 길」(바람 · 해류)과 「가장 짧은 길」이다.
    /// 항구 없는 내륙 도시는 배를 댈 자리가 갈린다 — 배로 가는 시간과 걸어가는 시간을 더해 가장 빠른 자리,
    /// 덜 걷는 자리, 도시에 가장 가까운 해안.
    /// </remarks>
    private List<SailGoal> SailGoals(int id)
    {
        var got = new List<SailGoal>();
        GameMapCoords.TryCityCell(id, out double cx, out double cy);
        bool harbor = _game.CityRows?.HasBuilding(id, HarborCode) ?? true;

        if (harbor)
        {
            var (x, y, exact) = _host.PortCellOf(id) is { } port ? (port.X, port.Y, true) : (cx, cy, false);
            got.Add(new SailGoal("가장 빠른 길", x, y, id, exact, false, WorldMapHost.RouteKind.Quick, "quick"));
            got.Add(new SailGoal("가장 짧은 길", x, y, id, exact, false, WorldMapHost.RouteKind.Short, "short"));
            return got;
        }

        foreach (var (cell, label) in _host.LandingCellsOf(id))
            got.Add(new SailGoal(label, cell.X, cell.Y, -1, true, true, WorldMapHost.RouteKind.Auto, label switch
            {
                "가장 빠른 길" => "land-fast",
                "덜 걷는 길" => "land-lesswalk",
                _ => "land-near",
            }));
        if (got.Count == 0)
            got.Add(new SailGoal("가장 가까운 바다", cx, cy, -1, false, true, WorldMapHost.RouteKind.Auto, "land-near"));
        return got;
    }

    /// <summary>두 항로가 같은 길인지 — 마디 수와 자리가 같다.</summary>
    private static bool SameRoute(IReadOnlyList<(double X, double Y)> a, IReadOnlyList<(double X, double Y)> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (Math.Abs(a[i].X - b[i].X) > 0.01 || Math.Abs(a[i].Y - b[i].Y) > 0.01) return false;
        return true;
    }

    /// <summary>「약 12일」 · 「항해 12일 + 도보 5일」 — 틱 수를 날로. 모르면 빈 글.</summary>
    private static string DaysNote(double seaTicks, double walkTicks)
    {
        if (double.IsNaN(seaTicks) || double.IsNaN(walkTicks)) return "";
        static int Days(double ticks) => Math.Max(1, (int)Math.Ceiling(ticks / TerrainTable.TicksPerDay));
        return walkTicks > 0 ? $"항해 {Days(seaTicks)}일 + 도보 {Days(walkTicks)}일" : $"약 {Days(seaTicks)}일";
    }

    /// <summary>
    /// 손으로 몰기 시작했다 — 자동항해 중이면 끄고 걸어 둔 목적지도 지운다. 껐으면 참.
    /// </summary>
    /// <remarks>
    /// 지도 클릭 · 정지 글쇠(스페이스 · 숫자판 5)는 이어서 닻을 내려 그 자리에 서고, 방향 글쇠는 그 쪽으로
    /// 손으로 몰아 간다. 예전에는 끄는 길이 없어 방향 글쇠를 눌러도 곧바로 항로로 되돌아갔다.
    /// </remarks>
    private bool StopNav()
    {
        if (!_host.AutoSailing) return false;
        _host.StopAutoSail();
        _sailTo = -1;
        PlayStats.Nav("end:stopped");
        Say("자동항해를 멈췄습니다");
        return true;
    }

    /// <summary>자동항해가 스스로 멎었다 — 알리고, 목적지 도시 어귀에 닿아 멎은 것이면 들어간다.</summary>
    private void AutoSailEnded(string message)
    {
        bool arrived = message.StartsWith("도착", StringComparison.Ordinal);
        bool missed = message == WorldMapHost.MissedPortMessage;
        if (!_host.IsOnLand) PlayStats.Nav(arrived ? "end:arrived" : missed ? "end:missed" : "end:stuck");

        // 내륙 도시는 배를 댄 데서 내려 걸어가야 한다 — 어귀가 아니라 입항 물음이 안 뜬다.
        int to = _sailTo;
        bool afoot = to >= 0 && arrived && !(_game.CityRows?.HasBuilding(to, HarborCode) ?? true);
        string text = afoot ? $"[{_game.CityName(to)}] 쪽 해안에 닿았습니다. 상륙해서 걸어가십시오"
                    : missed && to >= 0 ? $"[{_game.CityName(to)}] 항구에 들어서지 못해 자동항해를 멈췄습니다. 손으로 몰아 들어가십시오"
                    : message;
        Say(text);

        // 목적지 어귀에 닿아 멎었으면 입항 물음은 CheckPort 가 낸다 — 손으로 다가갔을 때와 같은 길이다.
        _sailTo = -1;

        // 입항 물음이 안 뜨는 끝(못 들었다 · 막혔다 · 내륙 도시 해안)은 알림 창으로 세운다 — 띠 글만으로는 못 알아챈 채
        // 닻을 내린 배 위로 날이 흘렀다(버그 리포트 #30). 창이 떠 있는 동안은 멈춤이다(Hold).
        // 이 알림은 그리기 틱 안에서 오므로 한 박자 뒤에 띄운다.
        if (afoot || !arrived)
            Dispatcher.BeginInvoke(() =>
            {
                if (!IsVisible || _host.SeaBlocked || _host.AutoSailing) return;
                Hold(() => NoticeDialog.Show(this, text));
            });
    }

    /// <summary>
    /// 도구 앱(Editor.exe)을 띄운다. 이미 떠 있으면 그 창을 앞으로 부른다.
    /// </summary>
    /// <remarks>
    /// 원본은 그대로 돈다 — 딴 프로세스라 여기서 멎게 할 까닭이 없다. 다만 도구에서 표를
    /// 고쳐도 이미 읽어 둔 표는 그대로다. 원본을 껐다 켜야 새 값이 먹는다.
    /// </remarks>
    private void RunHelperApp()
    {
        if (!HelperApp.Run())
            NoticeDialog.Show(this, $"도구 앱을 띄우지 못했습니다.\n{HelperApp.LastError}");
    }

    /// <summary>
    /// 게임 끝 화면을 연다. 게임 화면만 덮고(제목 줄·위아래 띠는 남는다) 곡을 8번으로 바꾼다.
    /// </summary>
    private bool GameOver(int picture = GameOverDialog.MutinyLost) =>
        GameOverDialog.Show(this, _game.EventStills, picture, MapAreaOnScreen(), _game.Bgm);

    private Rect MapAreaOnScreen()
    {
        var source = PresentationSource.FromVisual(this);
        if (source == null) return default;

        // 지도를 막 갈아 끼운 참이면 아직 자리를 안 잡았을 수 있다. 그때 빈 자리를 내면
        // 도시 창이 제 크기를 못 잡는다 — 한 번 재워 두고 다시 본다.
        //
        // <b>크기만 봐서는 모자란다.</b> WPF 는 <c>Content</c> 를 갈아 끼워도 그 아래
        // 것들을 <b>다음 자리잡기 때</b> 트리에 붙인다. 앞서 한 번 떠 있었던 지도는
        // 크기가 남아 있어서 이 검사를 그냥 지나치는데, 그 참에 <c>PointToScreen</c> 을
        // 부르면 "이 Visual이 PresentationSource에 연결되지 않았습니다" 로 터진다 —
        // 타이틀로 돌아갔다가 NEW GAME 을 다시 고르면 늘 이 자리였다.
        if (!Ready(_input)) UpdateLayout();
        if (!Ready(_input)) return default;

        // PointToScreen 은 실픽셀을 내므로 WPF 단위로 되돌린다(고해상도 화면에서 어긋난다).
        var device = _input.PointToScreen(new Point(0, 0));
        var topLeft = source.CompositionTarget.TransformFromDevice.Transform(device);
        return new Rect(topLeft.X, topLeft.Y, _input.ActualWidth, _input.ActualHeight);
    }

    /// <summary>
    /// 지도 위에 사건 애니메이션 한 장면을 돌린다 — 원본의 <c>0x0048E820(장면)</c>.
    /// </summary>
    /// <remarks>
    /// 게임 한 점은 지도가 구름을 그리는 배율(<see cref="WorldMapHost.GamePixelScale"/>)대로 잡는다 —
    /// 그래야 덤불이 배 그림(48점) 곁에 제 크기로 선다. 너무 멀리 보거나 가까이 보면 장면이
    /// 티끌만 하거나 지도를 넘치므로, 지도 폭이 게임 점 320~1280 사이가 되게 묶는다(원본 640).
    /// </remarks>
    internal void PlayEventScene(int scene)
    {
        var area = MapAreaOnScreen();
        var (pixelW, _) = _host.SurfaceSize;
        if (area.Width <= 0 || pixelW <= 0) return;

        double perPixel = area.Width / pixelW;                  // 실픽셀 → WPF 단위
        double scale = Math.Clamp(_host.GamePixelScale * perPixel, area.Width / 1280, area.Width / 320);
        Point? ship = _host.ShipOnSurface is { } p ? new Point(p.X * perPixel, p.Y * perPixel) : null;
        // 폭풍 · 눈보라 장면 동안은 구름을 걷는다 — 대본이 트는 폭풍도 같다. 끝나면 앞의 상태로 되돌린다.
        bool stormy = scene is EventAnimation.Storm or EventAnimation.Blizzard;
        bool hidden = _host.CloudsHidden;
        if (stormy) _host.CloudsHidden = true;
        try { EventAnimationPopup.Play(this, _game, scene, area, scale, ship, _host.Heading); }
        finally { if (stormy) _host.CloudsHidden = hidden; }
    }

    /// <summary>트리에 붙었고 자리도 잡았는가 — <c>PointToScreen</c> 을 부르기 전에 본다.</summary>
    private static bool Ready(FrameworkElement element) =>
        PresentationSource.FromVisual(element) != null
        && element.ActualWidth > 0 && element.ActualHeight > 0;

    /// <summary>요소 안의 한 자리를 화면 좌표(WPF 단위)로 옮긴다.</summary>
    private Point ToScreen(FrameworkElement element, Point at)
    {
        var device = element.PointToScreen(at);
        var source = PresentationSource.FromVisual(this);
        return source == null
            ? device
            : source.CompositionTarget.TransformFromDevice.Transform(device);
    }

    /// <summary>
    /// 도시 화면을 여닫는다. 들어가 있는 동안은 바다 명령이 전부 막힌다 —
    /// 막는 일 자체는 <see cref="WorldMapHost.SeaBlocked"/> 가 하고, 여기서는 그 김에
    /// 조작 줄 단추도 흐려 둔다. 눌러도 안 먹는 단추가 멀쩡해 보이면 헷갈린다.
    /// </summary>
    private void SetInCity(bool on)
    {
        _host.InCity = on;
        // 도시에 들면 띠가 도시 갈래로 갈린다(0x00492461 이 0x0047E3A0(2) 을 부른다).
        SyncBarPlace();
    }

    /// <summary>
    /// 상단 띠의 <b>언어</b> 칸 — 들어와 있는 도시가 쓰는 말이다.
    /// </summary>
    /// <remarks>
    /// 게임 자리는 <c>0x0047DE39</c> 다. 도시 번호가 0~225 밖이면(바다에 있으면) 이름 대신
    /// 줄표(<c>0x0056BF58</c>)를 낸다. 말 번호는 도시가 딸린 나라의 것이고
    /// (<see cref="CityExeTable.NationOf"/>), 이름표는 <c>0x00560A48</c> 이다.
    /// </remarks>
    private string CityLanguage()
    {
        int city = _game.Player.CityId;
        if (city < 0 || _game.CityRows == null || _game.Nations == null) return NoValue;

        int nation = _game.CityRows.NationOf(city);
        var names = _game.Buildings?.LanguageNames;
        if (names == null || _game.Nations.Find(nation) is not { } row) return NoValue;

        return row.Language >= 0 && row.Language < names.Count ? names[row.Language] : NoValue;
    }

    /// <summary>
    /// 상단 띠의 <b>시세</b> 칸. 게임 서식은 <c>"시세%4d%"</c> 고, 도시 밖에서는
    /// <c>"시세 ---%"</c> 다(<c>0x0047DE94</c>).
    /// </summary>
    private string CityRate()
    {
        int city = _game.Player.CityId;
        return city < 0 ? "시세 ---%" : $"시세{_game.Rates.Of(city),4}%";
    }

    /// <summary>도시 밖일 때 언어 칸에 나오는 줄표(<c>0x0056BF58</c>, 열여덟 개).</summary>
    private const string NoValue = "------------------";

    /// <summary>도시 밖일 때 도시명 칸에 나오는 줄표(<c>0x0056BF40</c>, 열아홉 개).</summary>
    private const string NoCity = "-------------------";

    /// <summary>
    /// 상단 띠 좌표 칸에 드는 <b>육분의</b>(아이템 <c>0x22</c> = 34) · 자동 경로에 드는
    /// <b>나침반</b>(<c>0x21</c> = 33) · 도시 발견 반지름을 넓히는 아이템(<c>0x23</c> = 35).
    /// </summary>
    private const int CompassItem = 0x21, SextantItem = 0x22, SpyglassItem = 0x23;

    /// <summary>망원경을 지녔을 때 도시 발견 반지름에 얹는 칸 수(<c>0x0048D84A</c>).</summary>
    private const int SpotWithGlass = 2;

    /// <summary>도시정보 창. 상단 띠 밑에 붙여 띄운다.</summary>
    private GameMenuHost? _infoMenuHost;

    private GameMenuHost InfoMenu
    {
        get
        {
            if (_infoMenuHost != null) return _infoMenuHost;
            _infoMenuHost = new GameMenuHost(this);
            // 바다에서 여는 편집 창 때문에 멈춤을 잡아 둔다 — 도시·뭍에서는 이미 서 있어 뜻이 없다.
            _infoMenuHost.Closed += () =>
            {
                if (_asking || _host.SeaBlocked) return;
                _host.Paused = false;
            };
            return _infoMenuHost;
        }
    }

    /// <summary>
    /// 상단 띠를 오른쪽 단추로 눌렀을 때 — 띠에 <b>무엇을 띄울지</b> 켜고 끄는 창이다.
    /// </summary>
    /// <remarks>
    /// 원본도 바다·뭍·도시 어디서나 낸다(<c>0x0047DBC0</c>) — 제목만 「양상정보」·「탐험정보」·
    /// 「도시정보」로 다르다(<see cref="CityInfoMenu"/>). 바다에서는 창이 떠 있는 동안 배를 세운다.
    /// </remarks>
    private void ShowCityInfoMenu(FrameworkElement bar, Point at)
    {
        if (InfoMenu.IsOpen) { InfoMenu.Focus(); return; }

        InfoMenu.Open(BuildCityInfo, ToScreen(bar, new Point(at.X, bar.ActualHeight)));
        if (!_host.InCity && !_host.IsOnLand) _host.Paused = true;
    }

    /// <summary>
    /// 도시정보 창의 지금 모습. 줄을 하나 뒤집을 때마다 다시 지어 갈아 끼운다 —
    /// <c>:ON</c>·<c>:OFF</c> 글자는 게임 글꼴로 찍은 그림이라 고쳐 쓸 수가 없다.
    /// </summary>
    private GameMenu BuildCityInfo() => CityInfoMenu.Build(
        name => _infoCells.TryGetValue(name, out var cell)
            ? cell.Visibility == Visibility.Visible
            : null,
        name =>
        {
            var cell = _infoCells[name];
            cell.Visibility = cell.Visibility == Visibility.Visible
                ? Visibility.Collapsed
                : Visibility.Visible;
            SaveBarCells();
            InfoMenu.Refresh();
        },
        InfoMenu.Close,
        _host.InCity ? 2 : _host.IsOnLand ? 1 : 0);

    /// <summary>
    /// 커서가 지금 지도 위 어디에 있는지 다시 잰다.
    /// </summary>
    /// <remarks>
    /// 예전에는 <c>MouseMove</c> 로만 알려 줬다. 그러다 보니 창(입항 물음·도시 그림)이 떴다
    /// 닫히거나 커서가 잠깐 지도를 벗어나면 <c>MouseLeave</c> 가 "밖" 으로 표시해 놓고,
    /// 커서를 <b>움직이기 전까지</b> 그대로였다 — 배가 뱃머리를 못 잡고 그 자리에 서 있었다.
    /// 입항 직후에는 뱃머리가 0 이라 특히 티가 났다. 그래서 틱마다 직접 재 둔다.
    ///
    /// <b>커서가 창 밖이어도 그쪽으로 간다</b> — 원본이 그렇다. 원본은 마우스를 붙들지 않고
    /// 틱마다 <c>GetCursorPos</c> → <c>ScreenToClient</c> 로 읽어 창 가장자리로 자른다
    /// (<c>0x004BA427</c>, 항해 고리 <c>0x0048BA84</c>). 그래서 창 밖 커서는 가장 가까운 가장자리
    /// 점을 가리킨 셈이 된다. 우리도 화면 좌표를 읽어 지도 크기로 자른다. 다른 창이 앞에
    /// 있을 때만은 끈다 — 딴 프로그램을 쓰는 동안 배가 돌면 곤란하다.
    /// </remarks>
    private void SyncMouse()
    {
        if (!_started || !ReferenceEquals(_screen.Content, _mapRoot) || _input.ActualWidth <= 0) return;

        if (!IsActive || !GetCursorPos(out var screen))
        {
            _host.SetMouse(default, false);
            return;
        }

        var p = _input.PointFromScreen(new Point(screen.X, screen.Y));
        p = new Point(Math.Clamp(p.X, 0, _input.ActualWidth - 1),
                      Math.Clamp(p.Y, 0, _input.ActualHeight - 1));
        _host.SetMouse(p, true);
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    /// <summary>
    /// 해상에서 자리에 맞는 곡으로 갈아탄다. <b>지금 곡이 끝난 뒤에</b> 바뀐다 —
    /// 원본도 이 갈래에서만 그렇게 한다(<see cref="BgmPlayer.PlayWhenDone"/>).
    /// </summary>
    /// <remarks>
    /// 도시에 들어가 있거나 뭍에 올라 있으면 손대지 않는다 — 그때는 도시 곡·말 곡이 돈다.
    /// 멈춰 있을 때(커맨드 창)도 그대로 둔다.
    /// </remarks>
    private void SyncSeaMusic()
    {
        if (!_started || _host.SeaBlocked || _host.IsOnLand || _host.Paused) return;
        if (_host.ShipCell is not { } cell) return;

        _game.Bgm.PlayWhenDone(BgmPlayer.SeaTrackAt(cell.X, cell.Y));
    }

    /// <summary>
    /// 배가 선 해역의 곡. 도시를 나오거나 배에 오를 때 원본은 모든 소리를 끊고(<c>0x0048EB05</c>)
    /// 해역 곡 고르기(<c>0x0048D5C0</c>)를 부르므로, 멈춘 뒤라 기다림 없이 <b>그 해역 곡</b>이 곧바로 돈다.
    /// </summary>
    private int SeaTrackHere() =>
        _host.ShipCell is { } cell ? BgmPlayer.SeaTrackAt(cell.X, cell.Y) : BgmPlayer.SeaTrack;

    /// <summary>좌표 상자를 띄울 때인지 다시 따진다 — 켜 두었고, 지도가 떠 있고, 이 창이 앞일 때만.</summary>
    /// <remarks>
    /// <b>컨디션만은 도시에 들어가도 그대로 둔다.</b> 다른 상자는 지도를 읽는 것이라 지도가
    /// 안 보이면 뜻이 없지만, 컨디션은 도시에서 쉬거나 다치는 동안에도 봐야 하는 값이다.
    /// </remarks>
    private void SyncOverlay()
    {
        // 지도가 화면에 걸려 있는가. 도시 창은 딴 창이라 이 값은 그대로 참이다.
        bool up = _started && WindowState != WindowState.Minimized
                  && ReferenceEquals(_screen.Content, _mapRoot);
        bool room = up && IsActive;
        _overlay.IsOpen = _overlayWanted && room;

        bool people = _peopleWanted && room;
        if (people) FillPeople();
        _people.IsOpen = people;
        UI.AddOns.AddOnHost.SetVisible(room);

        SyncMiniMap();
        SyncSpeedNote();
        SyncDaysBadge();
        SyncQuickButton();
        SyncQuestButton();
    }

    /// <summary>
    /// 만난 사람 상자를 채운다 — 왼쪽에 여급(친밀도·궁합), 오른쪽에 만난 인물이다.
    /// </summary>
    /// <remarks>
    /// 궁합은 여급의 운명 얼굴 코드와 내 것을 견주어 가른다(<see cref="BarmaidTable.Destined"/>) —
    /// 같거나 하나 차이면 맞는 것이다. 친밀도는 말을 걸어야 생기므로, 여기 뜨는 여급은
    /// <b>한 번이라도 말을 걸어 본</b> 이들이다.
    /// </remarks>
    private void FillPeople()
    {
        var player = _game.Player;
        var left = new List<string> { "여급 (친밀도 · 궁합)" };

        int mine = Engine.Town.Barmaids.FortuneOf(player);
        var table = _game.Barmaids;
        foreach (var (id, liking) in player.Liking.OrderByDescending(p => p.Value))
        {
            string name = table?.Find(id)?.Name ?? $"{id}번";
            string fit = table?.Find(id) is { } her
                ? BarmaidTable.Destined(mine, her.Fortune) ? "궁합 ○" : "궁합 ×"
                : "";
            left.Add($"  {PadCells(name, 16)}{liking,4}  {fit}");
        }
        if (left.Count == 1) left.Add("  아직 말을 걸어 본 여급이 없다");

        var right = new List<string> { "만난 인물" };
        var sponsors = (_game.Sponsors?.Sponsors ?? []).Where(s => player.HasMetSponsor(s.Index)).Select(s => s.Name);
        foreach (string name in player.Met.Concat(sponsors).OrderBy(n => n, StringComparer.Ordinal))
            right.Add($"  {name}");
        if (right.Count == 1) right.Add("  아직 만난 인물이 없다");

        var lines = new List<string>();
        for (int i = 0; i < Math.Max(left.Count, right.Count); i++)
            lines.Add(PadCells(i < left.Count ? left[i] : "", PeopleColumn)
                      + (i < right.Count ? right[i] : ""));

        _peopleText.Text = string.Join(Environment.NewLine, lines);
    }

    /// <summary>
    /// 지금 자리의 기후대(0~12) — 바람 표 낱말의 비트 8~11(<c>0x00424FA0</c>)이다. 표를 못 읽으면 -1.
    /// </summary>
    /// <param name="latRaw">원본 위도 값(0~20000)을 함께 내준다.</param>
    private int ClimateZone(out int latRaw)
    {
        var (lat, lon) = _host.ShipLatLon;
        latRaw = (int)((90 - lat) / 180 * 20000);
        int lonRaw = (int)((lon + 180) / 360 * 40000);
        _weatherWind ??= WindTable.Open(_game.Directory);
        return _weatherWind?.ZoneAt(WindTable.CellOf(lonRaw, latRaw)) ?? -1;
    }

    /// <summary>바다에서 하루 — 비·눈을 굴린다(<see cref="SeaWeather"/>). 비가 오면 빗소리를 되풀이한다.</summary>
    private void RollWeather()
    {
        int zone = ClimateZone(out int latRaw);
        if (_seaWeather.Roll(zone, _game.Player.Date.Month, latRaw, _game.Random) is not { } now) return;

        if (now == SeaWeather.Kind.None)
        {
            _weatherView.Stop();
            _game.Sfx?.StopLoop();          // 0x00422A40(0x3F, 3)
            return;
        }
        _weatherView.Start(now);
        if (now == SeaWeather.Kind.Rain) _game.Sfx?.PlayLoop(RainSoundPart);
    }

    /// <summary>비·눈을 곧바로 거둔다 — 입항·해전처럼 판이 바뀌는 자리(<c>0x0048EACA</c> · <c>0x00443822</c>).</summary>
    private void EndWeather()
    {
        _seaWeather.Stop();
        _weatherView.Clear();
        _game.Sfx?.StopLoop();
    }

    /// <summary>
    /// 비·눈 층을 한 걸음 옮기고 띄울지 따진다 — 0.1초마다. 지도가 앞이고 오는 것이 있을 때만 뜬다.
    /// 사건 애니메이션이 도는 동안에는 원본도 안 그린다(<c>0x0048A9F0</c>) — 그 창이 앞이면 여기도 숨는다.
    /// </summary>
    /// <remarks>
    /// 원본의 비는 <b>지도 그림의 일부</b>라(<c>0x0048AA6E</c>) 발견물 그림이나 물음 상자가 뜨면 그 밑에 깔린다.
    /// 여기서는 지도 위에 얹는 딴 창이라 딸린 창보다도 위에 뜨므로, 딸린 창이 하나라도 보이면 층을 통째로 거둔다 —
    /// 날씨는 그대로라 창이 닫히면 다시 내린다. 쪽지 창(배 속도 따위)은 사건 창이 아니라 세지 않는다.
    /// </remarks>
    private void SyncWeather()
    {
        bool show = _weatherView.Busy && _started && IsActive
                    && !EventWindowOpen()
                    && WindowState != WindowState.Minimized
                    && ReferenceEquals(_screen.Content, _mapRoot)
                    && _input.ActualWidth > 0 && _input.ActualHeight > 0;
        if (show)
        {
            if (!_weatherLoaded) { _weatherView.Load(_game.EventAnims); _weatherLoaded = true; }
            var (pixelW, _) = _host.SurfaceSize;
            double w = _input.ActualWidth, h = _input.ActualHeight;
            double perPixel = pixelW > 0 ? w / pixelW : 1;
            double scale = Math.Clamp(_host.GamePixelScale * perPixel, w / 1280, w / 320);
            _weatherView.Resize(w, h, scale);
            _weatherView.Step();
        }
        if (show) _weatherLayer.Show(_input);
        else _weatherLayer.Hide();
    }

    /// <summary>
    /// 지도 창에 딸린 <b>사건 창</b>(발견물 그림 · 물음 상자 따위)이 떠 있는지 — 미니맵과 비·눈 층이 이것을 보고 숨는다.
    /// </summary>
    /// <remarks>
    /// 지도에 늘 붙어 있는 쪽지 창(배 속도 <see cref="FleetLabelWindow"/> · 항해 일수 · 기능 쪽지 ·
    /// 빠른 메뉴 ☰ 단추 <see cref="SeaQuickButton"/>)은 사건 창이 아니다. 세면 그것이 떠 있는 내내 숨는다 —
    /// 빠른 메뉴 단추가 빠져 있어 항해 중에만 미니맵 · 비 그림이 안 떴다(버그 리포트 #113 · #114 · #115).
    /// </remarks>
    private bool EventWindowOpen() =>
        OwnedWindows.Cast<Window>().Any(w => w.IsVisible
            && w is not (FleetLabelWindow or SeaDaysBadge or SkillOverlayWindow or SeaQuickButton or QuestButton));

    /// <summary>
    /// 미니맵을 띄울 때인지 따지고 배 자리로 옮긴다 — 켜 두었고, 지도가 앞이고, <b>도시 밖</b>(항해·뭍 이동)일 때만.
    /// </summary>
    /// <remarks>
    /// <b>이벤트 중에는 안 뜬다</b> — 발견물·바다 사건·도시 물음처럼 배를 세우거나(<c>Paused</c>) 물음을
    /// 걸었거나(<c>_asking</c>) 지도 창 위에 딴 창이 떠 있으면 숨긴다. 이벤트 창이 연달아 뜨면 그 사이에
    /// 지도 창이 잠깐 앞으로 와 켜졌다 꺼졌다 깜빡였으므로, 다시 띄우는 것은 <b>조용한 채로
    /// <see cref="MiniCalm"/> 가 지난 뒤</b>다. 숨기는 것은 곧바로 한다.
    /// </remarks>
    private void SyncMiniMap()
    {
        bool calm = !_asking && !_host.Paused && !EventWindowOpen();
        var now = DateTime.UtcNow;
        if (!calm) _miniCalmSince = null;
        else _miniCalmSince ??= now;
        // 모드 창이 떠 있는 동안은 미리보기로 띄운다 — 켜고 끈 표식을 그 자리에서 볼 수 있게.
        bool settled = _modOpen || (_miniCalmSince is { } since && now - since >= MiniCalm);

        // 팝업은 늘 맨 위 창이라, 딴 앱이 앞에 오면 거둬야 그 위에 안 그려진다 — 모드 창이 앞일 때만 미리보기다.
        bool front = IsActive || (_modOpen && OwnedWindows.Cast<Window>().Any(w => w.IsActive));
        bool room = _miniWanted && _started && front && settled
                    && WindowState != WindowState.Minimized
                    && ReferenceEquals(_screen.Content, _mapRoot)
                    && !_host.SeaBlocked
                    && _host.ShipCell is not null;
        if (room && !_mini.HasChart)
        {
            var all = new ExploredMap();
            all.RevealAll();
            if (_host.Chart(all, out int w, out int h) is { } chart) _mini.SetChart(chart, w, h);
            else room = false;
        }

        if (room && _host.ShipCell is { } cell)
        {
            _mini.Update(_game.Discoveries?.Table, _game.Player, cell.CellX, cell.CellY, EventsDoneDiscoveries);
            _mini.SyncMarks();
            // 도시 점 — 지금 아는 도시만(발견물 지도와 같다). 아는 도시는 드물게 늘므로 몇 초에 한 번만 다시 센다.
            if (GameSettings.MiniMapCities && (_miniCitiesAt is not { } last || now - last >= MiniCityEvery))
            {
                _miniCitiesAt = now;
                var known = new List<(double X, double Y)>();
                for (int id = 0; id < GameMapCoords.CityCount; id++)
                    if (_game.CityVisible(id) && GameMapCoords.TryCityCell(id, out double cx, out double cy))
                        known.Add((cx, cy));
                if (known.Count != _miniCityCount)
                {
                    _miniCityCount = known.Count;
                    _mini.SetCities(known);
                }
            }
            _miniPopup.HorizontalOffset = Math.Max(0, _input.ActualWidth - MiniMapView.ViewW - 10);
            _miniPopup.VerticalOffset = Math.Max(0, _input.ActualHeight - MiniMapView.ViewH - 10);
        }
        // 풍향·해류 화살표 — 바람표가 반년마다 갈리므로 반년이 바뀌면 다시 그린다.
        if (room) _mini.SetFlows(_miniWind ??= WindTable.Open(_game.Directory), _game.Player.Date.Month);
        SyncMiniOpacity();
        _miniPopup.IsOpen = room;
        // 팝업은 모니터가 둘이면 딴 모니터로 밀려날 수 있다 — 비·눈과 같은 까닭(버그 리포트 #175).
        if (room) MapLayer.Pin(_miniPopup, _input, _miniPopup.HorizontalOffset, _miniPopup.VerticalOffset);
    }

    /// <summary>미니맵 도시 점을 마지막으로 센 때와 그때의 도시 수.</summary>
    private DateTime? _miniCitiesAt;
    private int _miniCityCount = -1;
    private static readonly TimeSpan MiniCityEvery = TimeSpan.FromSeconds(3);

    /// <summary>미니맵 화살표에 쓰는 바람표 — 한 번 열어 둔다.</summary>
    private WindTable? _miniWind;

    /// <summary>
    /// 미니맵 불투명도 — 배가 미니맵 밑으로 들어가거나 <b>마우스를 올리면</b> 모드에서 정한 값으로 낮춰 밑이 보이게 한다.
    /// </summary>
    private void SyncMiniOpacity()
    {
        bool see = _mini.Hovered || (_miniPopup.IsOpen && ShipUnderMiniMap());
        _mini.SetOpacity(see ? Math.Min(GameSettings.MiniMapOpacity, GameSettings.MiniMapHoverOpacity)
                             : GameSettings.MiniMapOpacity);
    }

    /// <summary>배 그림 반 폭(48점 그림의 반) — 배 가장자리가 미니맵에 걸리기만 해도 겹친 것으로 친다.</summary>
    private const double ShipHalf = 24;

    /// <summary>배(뭍이면 말)가 미니맵 자리에 들어와 있는지 — 둘 다 지도 입력 판(<c>_input</c>) 좌표로 견준다.</summary>
    private bool ShipUnderMiniMap()
    {
        var (pixelW, _) = _host.SurfaceSize;
        if (pixelW <= 0 || _input.ActualWidth <= 0 || _host.ShipOnSurface is not { } p) return false;

        double perPixel = _input.ActualWidth / pixelW;          // 실픽셀 → WPF 단위
        double x = p.X * perPixel, y = p.Y * perPixel;
        double left = _miniPopup.HorizontalOffset, top = _miniPopup.VerticalOffset;
        return x + ShipHalf >= left && x - ShipHalf <= left + MiniMapView.ViewW
            && y + ShipHalf >= top && y - ShipHalf <= top + MiniMapView.ViewH;
    }



    /// <summary>
    /// 배 속도 쪽지를 맞춘다 — 모드를 켰고, 지도가 앞이고, <b>바다</b>(뭍·도시 아님)일 때만 「배 속도 N」을 띄운다.
    /// 값은 지도가 걸음마다 잰 함대 속도(<see cref="Rendering.WorldMapHost.LastSpeed"/>)다.
    /// </summary>
    private void SyncSpeedNote()
    {
        bool show = GameSettings.ShowShipSpeed && _started && WindowState != WindowState.Minimized
                    && ReferenceEquals(_screen.Content, _mapRoot) && !_host.IsOnLand && !_host.InCity;
        if (!show) { _speedNote?.Set(""); return; }
        if (ShuttingDown) return;
        if (_speedNote is { IsClosed: true }) _speedNote = null;
        if (_speedNote == null)
        {
            // 띄우는 동안(Show) 이 손이 다시 불려 쪽지가 둘 뜬 적이 있다(속도 칸이 두 개) — 다시 들어오면 그냥 돌아가고,
            // 남은 속도 쪽지가 있으면 걷고 새로 띄운다.
            if (_makingSpeedNote) return;
            _makingSpeedNote = true;
            try
            {
                foreach (var stray in OwnedWindows.OfType<FleetLabelWindow>()
                                                  .Where(w => w.Kind == FleetLabelWindow.Slot.Speed && !w.IsClosed).ToList())
                    stray.Close();
                _speedNote = FleetLabelWindow.Attach(this, SpeedFontSize, FleetLabelWindow.Slot.Speed);
            }
            finally { _makingSpeedNote = false; }
        }
        // 정보 등급 「상세」 — 밑에 셈식을 작은 글씨로 붙인다(배마다의 값 · 기함과 평균 · 작위 혜택 · 노트 바꾸기).
        string? detail = null;
        if (GameSettings.Shows(GameSettings.InfoDetailed))
        {
            var wind = _host.LastWind;
            detail = Sailing.Explain(_game.Player, _game.Sails, wind.Dir, wind.Speed, _host.Heading, onLand: false);
            int knot = Engine.Town.Nobility.Sum(_game.Player, Engine.Town.PassiveEffect.SeaSpeed);
            if (knot > 0) detail += $"\n작위 혜택 +{knot}노트 = +{SpeedPerKnot * knot}";
            detail += $"\n속도 {_host.LastSpeed} → {KnotsOf(_host.LastSpeed):0.00} kn";
        }
        _speedNote.Set($"{KnotsOf(_host.LastSpeed):0.00} kn", detail);
    }

    /// <summary>
    /// 항해 일수 동그라미를 맞춘다 — 모드를 켰고, 지도가 앞이고, <b>바다</b>(뭍·도시 아님)일 때만 지도 왼쪽 위에
    /// 출항한 지 며칠인지(<see cref="Player.DaysAtSea"/>) 띄운다.
    /// </summary>
    private void SyncDaysBadge()
    {
        // 창이 앞인지는 안 본다 — 입항 물음처럼 지도 창이 초점을 잃는 순간에 걷으면, 물음이 상태 시계 안에서
        // 기다리는 동안 다시 띄울 차례가 안 와 물음 내내 사라져 있었다. 딴 앱이 앞에 오면 딸린 창이라 함께 가려진다.
        bool show = GameSettings.ShowSeaDays && _started && WindowState != WindowState.Minimized
                    && ReferenceEquals(_screen.Content, _mapRoot) && !_host.IsOnLand && !_host.InCity
                    && _game.Player.Ships.Count > 0;
        if (!show) { _daysBadge?.Set(-1, default); return; }
        if (ShuttingDown || _input.ActualWidth <= 0) return;
        if (_daysBadge is { IsClosed: true }) _daysBadge = null;
        _daysBadge ??= new SeaDaysBadge(this);

        // 지도 판 왼쪽 위에서 조금 들인 자리 — 창 안 자리를 화면 자리(WPF 단위)로 옮긴다.
        var inside = _input.TranslatePoint(new Point(DaysInset, DaysInset), this);
        _daysBadge.Set(_game.Player.DaysAtSea, GameUi.ToScreen(this, inside));
    }

    /// <summary>항해 일수 동그라미를 지도 왼쪽 위에서 들이는 거리.</summary>
    private const double DaysInset = 10;

    /// <summary>「계약 (Q)」 단추와 아래 띠 사이 — 띠를 덮지 않는 데까지 바짝 내린다(요청).</summary>
    private const double QuestInset = 1;

    /// <summary>
    /// 모드 「빠른 메뉴」 — 항해 중 지도 오른쪽 위에 ☰ 단추를 띄우거나 걷는다(요청). 띄우는 때는 항해 일수 동그라미와 같다.
    /// </summary>
    private void SyncQuickButton()
    {
        bool show = GameSettings.SeaQuickMenu && _started && WindowState != WindowState.Minimized
                    && ReferenceEquals(_screen.Content, _mapRoot) && !_host.IsOnLand && !_host.InCity
                    && _game.Player.Ships.Count > 0;
        if (!show) { _quickButton?.Set(false, default); return; }
        if (ShuttingDown || _input.ActualWidth <= 0) return;
        if (_quickButton is { IsClosed: true }) _quickButton = null;
        _quickButton ??= new SeaQuickButton(this, OpenQuickMenu);

        var inside = _input.TranslatePoint(new Point(_input.ActualWidth - DaysInset - SeaQuickButton.Size, DaysInset), this);
        _quickButton.Set(true, GameUi.ToScreen(this, inside));
    }

    /// <summary>
    /// 「계약 (Q)」 단추를 지도 왼쪽 아래에 띄우거나 걷는다(요청) — 바다 · 육지 · 도시 어디서나 뜨고, 전투 · 발견물 그림 같은
    /// 사건 창이 지도를 덮는 동안에는 걷는다.
    /// </summary>
    private void SyncQuestButton()
    {
        bool show = GameSettings.ShowQuestHelper && _started && WindowState != WindowState.Minimized
                    && ReferenceEquals(_screen.Content, _mapRoot)
                    && (_cityView != null || _questWindow != null || !EventWindowOpen());
        if (!show) { _questButton?.Set(false, default); return; }
        if (ShuttingDown || _input.ActualWidth <= 0) return;
        if (_questButton is { IsClosed: true }) _questButton = null;
        _questButton ??= new QuestButton(this, QuestByButton);

        var inside = _input.TranslatePoint(new Point(DaysInset, _input.ActualHeight - QuestInset - QuestButton.Tall), this);
        _questButton.Set(true, GameUi.ToScreen(this, inside));
    }

    /// <summary>「계약 (Q)」 단추를 눌렀을 때 — 글쇠와 같다. 다른 상자가 떠 있으면 그것부터라 아무 일도 안 한다.</summary>
    private void QuestByButton()
    {
        Window at = (Window?)_cityView ?? this;
        if (_questWindow == null && GameWindow.Blocked(at)) return;
        at.Activate();
        if (_questWindow != null) QuestByKey(at);
        else Hold(() => QuestByKey(at));
    }

    /// <summary>
    /// 빠른 메뉴 — 함대정보 · 실린 짐 · 취소. 메뉴와 고른 판이 떠 있는 동안 항해를 멈춘다(커맨드 창과 같다).
    /// 이미 멈춰 있으면(커맨드 창 · 물음이 떠 있으면) 안 연다.
    /// </summary>
    /// <summary>빠른 메뉴 단축키 — ☰ 단추 바로 밑에 메뉴를 연다. 단추가 안 떠 있어도 같은 자리다.</summary>
    private void QuickMenuByKey()
    {
        if (!_started || _input.ActualWidth <= 0 || _game.Player.Ships.Count == 0) return;
        var inside = _input.TranslatePoint(new Point(_input.ActualWidth - DaysInset - SeaQuickButton.Size,
                                                     DaysInset + SeaQuickButton.Size + 2), this);
        OpenQuickMenu(GameUi.ToScreen(this, inside));
    }

    private void OpenQuickMenu(Point at)
    {
        if (_host.Paused || _asking || _host.IsOnLand || _host.InCity) return;
        _host.Paused = true;
        Action? next = null;
        var menu = new GameMenuHost(this);
        menu.Closed += () => Dispatcher.BeginInvoke(() =>
        {
            try { next?.Invoke(); }
            finally { if (!_asking && !_host.SeaBlocked) _host.Paused = false; }
        });
        // 줄은 설정 창 「빠른 메뉴」 탭에서 고른 것을 그 차례로 세운다(요청). 고르면 메뉴를 닫은 뒤에 연다.
        var rows = new List<(string, Action?)>();
        foreach (string name in GameSettings.QuickMenuItems)
            if (QuickAction(name) is { } open)
                rows.Add((name, () => { next = open; menu.Close(); }));
        rows.Add(("취소", menu.Close));
        menu.Open(() => new GameMenu("", null, [.. rows]), at);
    }

    /// <summary>빠른 메뉴 한 줄이 여는 판. 모르는 이름이거나 지금 못 여는 것(모드로 켜는 발견물 지도)이면 null.</summary>
    private Action? QuickAction(string name) => name switch
    {
        "함대정보" => () => FleetInfoDialog.Show(this, _game.Player, CoordLine(), _game.Items,
                                              c => GameInfo.CargoLabel(_game, c),
                                              (w, c) => GoodsInfoDialog.Show(w, _game, c.Kind, c.Shelf), _game),
        "실린 짐" => () => FleetInfoDialog.ShowCargo(this, _game.Player, c => GameInfo.CargoLabel(_game, c),
                                                  (w, c) => GoodsInfoDialog.Show(w, _game, c.Kind, c.Shelf), _game),
        "인물정보" => () => PersonInfoMenu.ShowByKey(this, _game),
        "소지품정보" => () => BelongingsDialog.Show(this, _game.Player, _game.Items, _game.ItemText, _game.ItemPictures,
                                                  GameInfo.DiscoveryNames(_game), _game),
        "힌트정보" => () => ShowHints(this),
        "계약정보" => ShowContract,
        "후원자정보" => () => ShowPatrons(this),
        "항해지도" => () => SeaChartDialog.ShowWorld(this, _host, _game.Player.Explored),
        "주변지도" => () => SeaChartDialog.ShowAround(this, _host, _game.Discoveries, _game.Player,
                                                    _game.CityVisible, SurveyLevel()),
        "항해일지" => ShowLogbook,
        "세계지도" => ShowLiveMap,
        "발견물 지도" => GameSettings.ShowDiscoveryMapMenu ? ShowDiscoveryMap : null,
        _ => null,
    };

    /// <summary>
    /// 함대 속도를 노트로 — 한 눈금에 나아갈 칸 수 × 하루 눈금(48) × 한 칸의 해리(8.64) ÷ 24 시간.
    /// </summary>
    /// <remarks>
    /// 한 칸은 위도 0.144도(세로 1250칸이 180도)라 8.64해리다. 바다 칸은 빠른 칸(그림 0x80)과 느린 칸이 반반 섞여
    /// 걸음마다 칸 수가 갈리므로(<see cref="Engine.Sea.Sailing"/>) 두 셈의 가운데를 쓴다 — 해류는 안 친다.
    /// </remarks>
    /// <summary>속도 값 몇이 1노트인지 — 작위 혜택 「항해 속도 +1노트」가 더하는 몫. 적어도 1.</summary>
    private static readonly int SpeedPerKnot =
        Math.Max(1, (int)Math.Round(10.0 / Math.Max(1e-6, KnotsOf(110) - KnotsOf(100))));

    private static double KnotsOf(int speed)
    {
        double cells = (Engine.Sea.Sailing.CellsPerTick(speed, true, false)
                        + Engine.Sea.Sailing.CellsPerTick(speed, false, false)) / 2;
        return cells * TerrainTable.TicksPerDay * NauticalMilesPerCell / 24;
    }

    /// <summary>지도 한 칸의 해리 — 위도 0.144도 x 60.</summary>
    private const double NauticalMilesPerCell = 180.0 / 1250 * 60;

    /// <summary>배 속도 쪽지의 글자 크기.</summary>
    private const double SpeedFontSize = 14;

    /// <summary>여급 칸의 너비(글자 칸). 한글 한 자를 두 칸으로 센다.</summary>
    private const int PeopleColumn = 34;

    /// <summary>한글을 두 칸으로 세어 그 칸 수만큼 빈칸을 채운다.</summary>
    private static string PadCells(string text, int cells)
    {
        int used = 0;
        foreach (char c in text) used += c < 0x80 ? 1 : 2;
        return used >= cells ? text : text + new string(' ', cells - used);
    }

    /// <summary>
    /// 좌표 상자를 채운다. 배가 선 칸을 WORLD.CDS 파일 안의 자리까지 풀어서 보여 주고,
    /// <b>타일 번호 뒤에는 그 타일 그림</b>을 한 장 끼워 넣는다 — 번호만 봐서는 어떤 칸인지
    /// 알 수가 없어서다.
    /// </summary>
    private void FillOverlay(double lat, double lon)
    {
        _overlayText.Inlines.Clear();

        var c = _host.ShipCell;
        if (c == null) { _overlayText.Inlines.Add(new Run("배가 아직 지도에 없습니다")); return; }

        var v = c.Value;
        _overlayText.Inlines.Add(new Run(
            $"칸        {v.X,7:F1}, {v.Y,6:F1}   (칸 {v.CellX}, {v.CellY})\n" +
            $"WORLD.CDS 행 {v.Row,4} · 열 {v.Col,4} · 0x{v.Offset:X5}\n" +
            $"칸 값     지형 {v.Terrain,3} · 속성 {v.Attr,3} · 타일 {v.Tile,5} "));

        if (TileImage(v.Tile) is { } tile)
            _overlayText.Inlines.Add(new InlineUIContainer(tile)
            {
                BaselineAlignment = BaselineAlignment.Center,
            });

        var lines = new List<string>
        {
            $" · 육지 {v.LandRatio * 100,3:F0}%",
            $"위경도    {(lat >= 0 ? "북위" : "남위")} {Math.Abs(lat):F2} · {(lon >= 0 ? "동경" : "서경")} {Math.Abs(lon):F2}",
        };

        lines.AddRange(SpeedLines());

        // 40칸까지만 본다. 더 넓히면 도시마다 항구 칸을 찾느라 100ms 틱이 무거워진다.
        var (city, cells) = _host.NearestDock(40);
        if (city >= 0) lines.Add($"가까운 항구 [{_game.CityName(city)}] {cells:F1}칸");

        var m = _host.MouseCell;
        if (m != null)
            lines.Add($"커서      {m.Value.X,7:F1}, {m.Value.Y,6:F1}   0x{m.Value.Offset:X5}");

        _overlayText.Inlines.Add(new Run(string.Join("\n", lines)));
    }

    /// <summary>
    /// 좌표 상자의 속도 줄 — 바람 · 돛 · 함대 속도 · 해류를 한 줄씩 낸다.
    /// </summary>
    /// <remarks>
    /// 원본과 속도가 어긋날 때 <b>어디서 어긋나는지</b>를 보려고 둔 것이다. 셈은
    /// <see cref="Sailing.SpeedOf"/> 가 하고(게임 <c>0x0048BCF0</c>), 여기서는 그 셈에
    /// 들어간 값들을 그대로 늘어놓는다.
    /// <code>
    ///   속도   = 추진력 x (풍속 + 1) x 돛효율 / 100      (배마다)
    ///   함대   = (기함 + 배들 평균) / 2
    ///   한 틱  = 빠른 칸이면 9 x 속도 / 10, 아니면 (3 x 속도 + 54) / 10, 둘 다 / 64
    /// </code>
    /// 상대각은 <b>0 이 정순풍, 8 이 정면 역풍</b>이다. 돛효율은 기함 것이다 — 배마다
    /// 다르지만 한 줄에 다 적을 수는 없다.
    /// </remarks>
    private IEnumerable<string> SpeedLines()
    {
        var (dir, speed, relative) = _host.LastWind;
        string where = WorldMapHost.Compass[(dir & 0xF) >> 1];

        var ships = _game.Player.Ships;
        var flag = ships.Count > 0
            ? ships[Math.Clamp(_game.Player.Flagship, 0, ships.Count - 1)] : null;
        int sail = flag != null && _game.Sails is { } table
            ? table.Efficiency(flag.Sails, relative) : 0;

        yield return $"바람      {where} {speed}  · 상대각 {relative,2} (0 순풍 · 8 역풍)"
                   + $" · 돛효율 {sail,3}%";

        string ground = _host.LastFast ? "빠른 칸" : "느린 칸";
        yield return $"속도      함대 {_host.LastSpeed,3} · 한 틱 {_host.LastStep:F3}칸 · {ground}"
                   + (flag != null ? $" · 기함 추진력 {flag.Speed}" : "");

        var flow = _host.LastFlow;
        yield return flow.Speed > 0
            ? $"해류      {WorldMapHost.Compass[(flow.Dir & 0xF) >> 1]} {flow.Speed}"
            : "해류      없음(느린 칸에서는 안 받는다)";
    }

    /// <summary>좌표 상자에 끼우는 타일 그림의 배율. 글줄 높이에 맞춰 두 배로 키운다.</summary>
    private const int OverlayTileScale = 2;

    private int _overlayTile = -1;
    private BitmapSource? _overlayTileBitmap;

    /// <summary>
    /// 타일 번호의 그림. <b>그림판만 담아 두고 <see cref="Image"/> 는 부를 때마다 새로 짓는다</b> —
    /// 한 번 만든 것을 계속 끼우면 앞서 끼운 <see cref="InlineUIContainer"/> 에 아직 매여 있어
    /// "이미 다른 요소의 논리 자식입니다" 로 터진다. 그림판은 얼려 두었으니 나눠 써도 된다.
    /// </summary>
    private Image? TileImage(int tile)
    {
        if (tile < 0 || tile >= OceanTiles.TileCount) return null;

        if (tile != _overlayTile)
        {
            var ocean = OceanTiles.LoadFromDirectory(_game.Directory);
            if (ocean == null) return null;

            int w = OceanTiles.TileW;
            var pixels = new uint[w * w];
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = 0xFF000000u
                            | (uint)ocean.PaletteRgb[ocean.TileData[tile * OceanTiles.TilePixels + i]];

            var made = BitmapSource.Create(w, w, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
            made.Freeze();
            _overlayTileBitmap = made;
            _overlayTile = tile;
        }
        if (_overlayTileBitmap == null) return null;

        int side = OceanTiles.TileW * OverlayTileScale;
        var image = new Image
        {
            Source = _overlayTileBitmap,
            Width = side,
            Height = side,
            Margin = new Thickness(1, 0, 1, 0),
            IsHitTestVisible = false,
        };
        RenderOptions.SetBitmapScalingMode(image, GameUi.SpriteScaling);
        RenderOptions.SetEdgeMode(image, EdgeMode.Aliased);
        return image;
    }

    /// <summary>
    /// 게임 첫 화면을 흉내낸 타이틀. 무늬를 깐 바탕 한가운데에 커맨드 창처럼 생긴 메뉴 상자를 둔다.
    /// </summary>
    private FrameworkElement BuildTitleScreen()
    {
        var items = new StackPanel();

        // 제목 상자는 원본 조각(MISC.CDS)으로 짓는다. 못 읽으면 민색 상자로 물러선다.
        // 한 번 넣어 두면 제목 줄이 있는 창들이 다 같이 쓴다(GameUi.TitleBar).
        LoadSprites();

        FrameworkElement? handle = GameUi.TitleFrame(GameUi.Sprites, "메인메뉴");
        handle ??= new Border
        {
            Background = MenuBack,
            BorderBrush = MenuEdge,
            BorderThickness = new Thickness(2),
            Padding = new Thickness(18, 2, 18, 2),
            Child = new TextBlock
            {
                Text = "메인메뉴",
                Foreground = MenuTitleFg,
                FontWeight = FontWeights.Bold,
                FontSize = 13,
                HorizontalAlignment = HorizontalAlignment.Center,
            },
        };
        // 게임 메인메뉴는 제목 띠와 첫 줄이 맞붙어 있다 — 사이를 띄우지 않는다.
        items.Children.Add(handle);
        _titleFocus = new GameUi.FocusGroup();
        _titleKeys.Clear();
        items.Children.Add(TitleMenuItem("NEW GAME", NewGame, Key.N));

        // 적어 둔 판이 있을 때만 고를 수 있다. 빈 새 설치에서는 원본처럼 흐리게 낸다.
        // 원본은 「마지막에 저장한 데이터를 로드합니다」(0x00571A88) 한 번 묻고 한 파일을 연다. 우리는 손으로 적은
        // 세이브를 열 칸까지 남기므로(GameSave.ManualSlots) CONTINUE 처럼 목록에서 고르게 한다.
        items.Children.Add(TitleMenuItem("LOAD GAME",
            Engine.GameSave.HasManualSave()
                ? () =>
                {
                    if (PickManualSave(this) is { } file) StartMap(fresh: false, path: file);
                }
                : null, Key.L));
        // CONTINUE — 원본에 없는 줄이다. 입항 자동저장(모드 창)이 적어 둔 칸들을 목록으로 보여 주고
        // 고른 칸을 연다. 적어 둔 것이 없으면 <b>줄이 흐리다</b>(눌러도 안 먹는다) — LOAD GAME 과 달리
        // 원본에 없는 줄이라 「없습니다」를 띄울 자리가 아니다.
        items.Children.Add(TitleMenuItem("CONTINUE",
            Engine.GameSave.HasAutoSave()
                ? () =>
                {
                    if (PickAutoSave() is { } file) StartMap(fresh: false, path: file);
                }
                : null, Key.C));
        items.Children.Add(TitleMenuItem("MINI GAME", MiniGames, Key.M));
        // 커스텀 팩 — 원본에 없는 줄이다. 개발도구로 만든 팩(%APPDATA%\CdsHelper\packs)이 있을 때만 낸다. 판을 시작하기 전,
        // 여기서만 바꾼다 — 게임 중에 바꾸면 이미 읽은 표와 섞인다.
        if (CustomPacks.Active != null || CustomPacks.Names().Count > 0)
            items.Children.Add(TitleMenuItem($"커스텀 팩: {CustomPacks.Active ?? "없음"}", PickPack));
        items.Children.Add(TitleMenuItem("END GAME", Close, Key.E));
        // 사운드테스트 줄은 <b>헬퍼의 「도구」로 옮겼다</b>(0x00571BE8 — 원본 타이틀에는 있다).
        // 게임을 시작하는 자리에 시험 줄이 섞여 있는 것이 거슬린다는 뜻이었다.

        var box = new Border
        {
            Background = MenuBack,
            BorderBrush = TitleBoxEdge,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = items,
        };
        _titleMenuBox = box;
        // 게임 메뉴처럼 제목 띠를 잡아 옮길 수 있게 한다. 가운데 놓는 것은 그대로 두고
        // 옮긴 만큼만 얹으므로, 창 크기가 바뀌어도 가운데가 기준이 된다.
        var move = new TranslateTransform(_titleMenuOffset.X, _titleMenuOffset.Y);
        box.RenderTransform = move;

        var middle = new Grid { Background = TitleBackground(), Children = { box } };

        // 게임 메인메뉴는 화면 한가운데보다 조금 위에 앉는다. 아래에 빈칸을 두면 가운데맞춤이
        // 그만큼 올라가는데, 올라가는 것은 빈칸의 <b>절반</b>이라 두 배로 잡는다.
        middle.SizeChanged += (_, e) =>
            box.Margin = new Thickness(0, 0, 0, e.NewSize.Height * TitleMenuRise * 2);

        EnableMenuDrag(handle, box, middle, move);

        // 게임 타이틀에도 위아래로 액자 띠가 있다. 위 띠는 <b>바다 갈래</b>의 칸들이다 — 원본은 켤 때 세 갈래
        // 칸 설정을 레지스트리에서 읽고(0x0047E188~) 곧바로 바다(0)로 띠를 세운다(0x0047E1FC → 0x0047E3A0(0)).
        // 그래서 바다에서 켜 둔 칸이 메인메뉴에도 그대로 나온다.
        var screen = new DockPanel();
        var top = SeaBarCells() is { } seaCells
            ? TitleBarStrip(null, seaCells)
            : TitleBarStrip($"{_game.Player.Date.Year}년 {_game.Player.Date.Month}월 {_game.Player.Date.Day}일");
        DockPanel.SetDock(top, Dock.Top);
        screen.Children.Add(top);

        // 다운로드·오류 같은 시작 알림도 타이틀 화면 아래 띠에 보인다.
        _titleNote = new GameUi.GameLabel(GameFont.BlackColor)
        {
            Margin = new Thickness(12, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            Text = _note.Text,
            Visibility = _note.Visibility,
        };
        var bottom = TitleBarStrip(null, _titleNote);
        bottom.Cursor = System.Windows.Input.Cursors.Hand;
        bottom.MouseLeftButtonUp += (_, e) => { e.Handled = true; ReadNote(); };
        DockPanel.SetDock(bottom, Dock.Bottom);
        screen.Children.Add(bottom);

        screen.Children.Add(middle);

        return screen;
    }

    /// <summary>
    /// 타이틀 「커스텀 팩」 — 팩을 고르면 표 캐시를 비우고 다시 읽는다. 고른 팩은 <c>game-settings.json</c> 에 남는다.
    /// </summary>
    private void PickPack()
    {
        var names = CustomPacks.Names();
        var rows = new List<string> { "없음" };
        rows.AddRange(names.Select(n => n == CustomPacks.Active ? $"{n} (사용 중)" : n));
        int at = ChoiceDialog.Ask(this, "커스텀 팩을 선택해 주십시오", rows);
        if (at < 0) return;
        string? pick = at == 0 ? null : names[at - 1];
        if (pick == CustomPacks.Active) return;

        var skipped = CustomPacks.Use(pick);
        GameSettings.CustomPack = pick ?? "";
        _game.ForgetTables();
        _titleRoot = BuildTitleScreen();
        _screen.Content = _titleRoot;

        string head = pick == null
            ? "커스텀 팩을 껐습니다."
            : $"커스텀 팩 「{pick}」{GameUi.Josa(pick, "을", "를")} 켰습니다.\n팩을 켜고 시작한 하드코어 게임은 랭킹에 오르지 않습니다.";
        NoticeDialog.Show(this, skipped.Count == 0 ? head
            : head + "\n\n형식이 맞지 않아 기본 값으로 쓰는 표가 있습니다.\n" + string.Join("\n", skipped));
    }

    /// <summary>
    /// 메인메뉴를 가운데에서 얼마나 옮겼는지. 타이틀 화면을 다시 지어도 그 자리에 남는다 —
    /// 게임 폴더를 알게 되면 화면을 새로 짓기 때문이다.
    /// </summary>
    private Point _titleMenuOffset;

    /// <summary>
    /// 제목 띠를 잡아 메뉴 상자를 옮길 수 있게 한다.
    /// </summary>
    /// <remarks>
    /// 창을 옮기는 <see cref="GameUi.EnableDrag"/> 와 달리 이것은 <b>화면 안에서</b> 상자만
    /// 옮긴다 — 타이틀 메뉴는 제 창이 아니라 타이틀 화면 위에 얹힌 칸이기 때문이다.
    ///
    /// 손잡이를 제목 띠로 좁힌 까닭은 상자 속이 죄다 누르는 줄이어서다. 아무 데나 잡게 두면
    /// NEW GAME 을 누르려다 조금만 흔들려도 끌기로 새어 눌리지 않는다.
    ///
    /// 상자가 화면 밖으로 아주 나가지 않게 가장자리에서 막는다. 제목 띠가 남아 있어야
    /// 다시 잡아 끌 수 있다.
    /// </remarks>
    private void EnableMenuDrag(FrameworkElement handle, FrameworkElement box,
                                FrameworkElement area, TranslateTransform move)
    {
        Point grabbed = default;
        Point start = default;
        // 커서는 그대로 둔다 — 원본은 끌 수 있는 자리라고 십자로 바꿔 알리지 않는다.

        handle.MouseLeftButtonDown += (_, e) =>
        {
            grabbed = e.GetPosition(area);
            start = new Point(move.X, move.Y);
            handle.CaptureMouse();
            e.Handled = true;
        };

        handle.MouseMove += (_, e) =>
        {
            if (!handle.IsMouseCaptured) return;
            var now = e.GetPosition(area);

            // 가운데 놓인 상자가 얼마나 갈 수 있는지 — 좌우·위아래로 각각 절반씩이다.
            double roomX = Math.Max(0, (area.ActualWidth - box.ActualWidth) / 2);
            double roomY = Math.Max(0, (area.ActualHeight - box.ActualHeight) / 2);

            move.X = Math.Clamp(start.X + (now.X - grabbed.X), -roomX, roomX);
            move.Y = Math.Clamp(start.Y + (now.Y - grabbed.Y), -roomY, roomY);
            _titleMenuOffset = new Point(move.X, move.Y);
        };

        handle.MouseLeftButtonUp += (_, e) =>
        {
            handle.ReleaseMouseCapture();
            e.Handled = true;
        };
    }

    /// <summary>
    /// 상단 띠 칸 글을 지금 값으로 채운다 — 날마다 도는 고리와 타이틀 화면 띠가 같이 쓴다.
    /// 칸마다의 서식은 원본 것을 자리 수까지 그대로 옮겼다.
    /// </summary>
    private void FillBarTexts()
    {
        var (lat, lon) = _host.ShipLatLon;
        // 칸마다의 서식은 원본 것을 자리 수까지 그대로 옮겼다(BarFormats 참고).
        // 좌표는 <b>육분의</b>를 지녀야 보인다 — 없으면 「위도 ---′ 경도 ---′」다
        // (0x0047DCE2 가 0x0047CE20(0x22) 를 보고 0x0056BF00 을 찍는다).
        _coord.Text = _game.Player.Items.Contains(SextantItem)
            ? $"{(lat >= 0 ? "북" : "남")}위 {Math.Abs(lat),3:F0}  " +
              $"{(lon >= 0 ? "동" : "서")}경 {Math.Abs(lon),3:F0}  "
            : "위도 ---′ 경도 ---′";
        _purse.Text = $"소지금{_game.Player.Gold,6}닢";
        _fame.Text = $"명성{_game.Player.Fame,7}";   // 명성 끝이 여섯 자리(999999)라 한 칸 더 띄운다
        _tired.Text = $"피로도{_game.Player.Fatigue,4}";
        // 게임 서식 그대로다 — 「규칙%4d」(0x0056BFB0) · 「풍향: %s/풍속:%d」(0x0056BFF8) ·
        // 「해류: %s/속도:%d」(0x0056C010) · 「HP:%4d」(0x005692AC).
        _morale.Text = $"규율{_game.Player.Morale,4}";
        _windText.Text = WindLine();
        _currentText.Text = CurrentLine();
        // 커서 쪽 길찾기 보정은 항해사(자리 1)와 나침반이 있을 때만 든다(0x0048ECEF).
        _host.PathAssist = _game.Player.MateAt(NavigatorSlot).Length > 0
                           && _game.Player.Items.Contains(CompassItem);
        // 원본은 뭍이면 「대원」, 바다면 「선원」이다(0x0056BEA8 의 %s).
        // 글을 통째로 둘로 나눠 둔다 — 낱말을 자리로 끼우면 번역표의 「선원{0}명」 틀에 안 맞아 한국어로 남았다.
        _crew.Text = _host.IsOnLand ? $"대원{_game.Player.Crew,4}명" : $"선원{_game.Player.Crew,4}명";
        _stores.Text = $"물{_game.Player.SupplyOf(SupplyKind.Water),4}통" +
                       $" 식량{_game.Player.SupplyOf(SupplyKind.Food),4}통";
        // 「남은일수」는 <b>계약 기한</b>이다 — 보급이 아니다(0x0047DEF8).
        // 계약이 없으면 원본처럼 줄을 긋는다.
        _left.Text = _game.Player.Contract is { } deal
            ? $"남은일수{deal.DaysLeftOn(_game.Player.Date),4}"
            : "남은일수----";
        // 가진 배 중 가장 큰 것이 기함이다 — 그 벌의 그림으로 그린다(원본이 안 떠 있을 때).
        // 그림은 기함 것으로 그린다 — 항구 함대편성에서 기함을 바꾸면 배 모양도 바뀐다.
        ShipSprites.Use(_game.Player.FlagshipHull?.Hull);
        _date.Text = $"{_game.Player.Date.Year,4}년{_game.Player.Date.Month,2}월{_game.Player.Date.Day,2}일";
        _cityLabel.Text = _game.Player.CityName.Length > 0 ? _game.Player.CityName : NoCity;
        _language.Text = CityLanguage();
        _rate.Text = CityRate();
    }

    /// <summary>
    /// 타이틀 위 띠에 얹을 바다 갈래 칸들 — 지난번 바다에서 켜 둔 것(없으면 게임 기본 0x000F)을 지금 값으로 찍는다.
    /// 칸을 아직 못 지었으면 null 이라 날짜 한 칸으로 물러선다.
    /// </summary>
    private FrameworkElement? SeaBarCells()
    {
        if (_infoCells.Count == 0) return null;
        try { FillBarTexts(); } catch { /* 지도가 아직 안 섰으면 지난 글 그대로 */ }

        var saved = GameSettings.BarCellsAt(0);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        for (int i = 0; i < CityInfoMenu.Rows.Length; i++)
        {
            string name = CityInfoMenu.Rows[i];
            bool on = saved?.Contains(name) ?? ((BarDefaults[0] >> i) & 1) != 0;
            if (on && _infoCells.TryGetValue(name, out var cell) && cell is GameButton { } shown)
                row.Children.Add(new GameButton(shown.Text) { Lit = true, Margin = default });
        }
        return row.Children.Count > 0 ? row : null;
    }

    /// <summary>
    /// 타이틀 화면 위아래에 두는 액자 띠. <paramref name="text"/> 를 주면 왼쪽에 칸 하나를 둔다.
    /// </summary>
    private static FrameworkElement TitleBarStrip(string? text, FrameworkElement? slot = null)
    {
        var inside = new StackPanel { Orientation = Orientation.Horizontal };
        if (slot != null)
        {
            inside.Children.Add(slot);
        }
        else if (text != null)
        {
            inside.Children.Add(new GameButton(text) { Lit = true, Margin = default });
        }
        else
        {
            // 빈 띠도 높이는 있어야 한다 — 글자 한 줄만큼 자리를 잡아 둔다.
            inside.Children.Add(new Border { Height = 24 });
        }

        FrameworkElement? framed = GameUi.BarFrame(inside);
        return framed ?? new Border
        {
            Background = BarFill,
            BorderBrush = BarEdge,
            BorderThickness = new Thickness(0, 0, 0, 2),
            Child = inside,
        };
    }

    /// <summary>
    /// 타이틀 바탕. <c>asset/title/title-tile.png</c> 가 있으면 바둑판처럼 깔고,
    /// 없으면 무늬 없이 양피지색만 채운다.
    /// </summary>
    /// <summary>
    /// 바탕 무늬를 얼마로 줄여 깔지. 1 이면 원본 크기다.
    /// </summary>
    /// <remarks>
    /// 원본 <c>140x112</c> 은 <b>1.75배로 늘어난 화면</b>에서 뜬 것이다 — 게임 무늬는
    /// <c>80x64</c> 다(갈무리에서 잰 마디 가로 114 · 세로 91 을 그 갈무리 배율 1.425 로
    /// 나누면 딱 떨어진다). 그 배로 도로 줄여야 창들과 결이 맞는다.
    /// </remarks>
    private const double TilePack = 1.0 / 1.75;

    /// <remarks>게임 끝 화면(<see cref="GameOverDialog"/>)도 같은 무늬를 깐다.</remarks>
    internal static Brush TitleBackground()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "asset", "title", "title-tile.png");
        if (!File.Exists(path)) return BarFill;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(path);
            bmp.CacheOption = BitmapCacheOption.OnLoad;   // 파일을 잡고 있지 않게 다 읽고 놓는다
            bmp.EndInit();
            bmp.Freeze();
            var wall = new ImageBrush(bmp)
            {
                TileMode = TileMode.Tile,
                ViewportUnits = BrushMappingMode.Absolute,
                // 무늬 원본은 1.75배 화면에서 찍은 것이라 그대로 깔면 성기다.
                Viewport = new Rect(0, 0, bmp.PixelWidth * TilePack, bmp.PixelHeight * TilePack),
                Stretch = Stretch.Fill,
            };
            RenderOptions.SetBitmapScalingMode(wall, GameUi.SpriteScaling);
            wall.Freeze();
            return wall;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WorldMap] 타이틀 무늬 로드 실패: {ex.Message}");
            return BarFill;
        }
    }

    /// <summary>타이틀 메뉴에서 초점이 오가는 줄 묶음. 화면을 다시 지을 때 새로 잡는다.</summary>
    private GameUi.FocusGroup _titleFocus = new();

    /// <summary>메인메뉴 줄의 글쇠 → 그 줄 차례(<see cref="_titleFocus"/>). 죽은 줄은 안 든다. 원본에 없는 것이다(요청).</summary>
    private readonly Dictionary<Key, int> _titleKeys = [];

    /// <summary>메인메뉴를 화면 높이의 몇 만큼 위로 올릴지.</summary>
    private const double TitleMenuRise = 0.05;

    /// <summary>타이틀 메뉴 줄의 최소 폭. 글자 좌우 여백까지 넣은 게임 비율이다.</summary>
    private const double TitleItemMinWidth = 124;

    /// <summary>
    /// 타이틀 메뉴 한 줄. <paramref name="run"/> 이 null 이면 흐리게 두고 못 고른다.
    /// </summary>
    /// <remarks>
    /// 예전에는 여기서 띠를 짓고 초점 테를 얹고 깜빡임까지 손수 굴렸다 — <see cref="GameUi"/>
    /// 에 같은 것이 이미 있는데도 <c>FocusLight</c>·<c>FocusDark</c>·<c>FocusBlink</c> 를
    /// 다시 선언해 두었다. 이제 <see cref="GameButton"/> 과 <see cref="GameUi.FocusGroup"/>
    /// 이 맡는다.
    ///
    /// 못 고르는 줄은 묶음에 안 넣는다 — 초점이 그 줄을 건너뛴다.
    /// </remarks>
    /// <summary>
    /// 미궁 64 퍼즐을 여는 자리. <b>그 게임은 CdsHelper.Maze 에 따로 있다</b> —
    /// 그쪽이 여기를 물고 있어서 반대로는 못 부른다. 띄우는 쪽(CdsHelper.Form)이
    /// 이 자리에 걸어 준다.
    /// </summary>
    /// <remarks>돌파했으면 true 를 낸다 — 발견 대본(<c>0E 04 02</c>)이 그 결과로 갈라진다.</remarks>
    public static Func<Window, Random, Player?, Local.Helpers.SoundBank?, bool>? MazeGame { get; set; }

    // 일기토를 밖에서 걸어 주던 자리(DuelGame)는 걷었다 — 이제 PlayDuel 이 반란·해전이
    // 쓰는 그 판을 곧장 부른다. CdsHelper.Duel 의 옛 판은 아무도 안 부른다.

    /// <summary>
    /// MINI GAME — 일곱 줄을 늘어놓는다(<c>0x0045F957</c> 벌).
    /// </summary>
    /// <remarks>
    /// 이름은 <c>0x00571E00</c> 부터 열여섯 바이트씩이고, 고르면 <c>0x0045FCCC</c> 의
    /// 뜀표로 갈린다.
    /// <code>
    ///   MG00 성배 퍼즐          0x004684D0
    ///   MG01 스핑크스 퀴즈      0x0047BFE0
    ///   MG02 미궁 64 퍼즐       0x0042C8A0
    ///   MG03 낚시 게임          0x0047BDD0
    ///   MG04 코인 게임          0x004531F0
    ///   MG05 발라몬의 탑 퍼즐   0x0045FB60
    ///   MG06 화살표 입방체 퍼즐 0x0045FBBD
    /// </code>
    /// 원본은 줄마다 레지스트리를 읽어 <b>풀어 놓은 것만</b> 켠다 —
    /// <c>Software\KOEI\CostaDelSol\1.0</c> 의 <c>MG00</c>~<c>MG06</c> 이 1 이어야 한다
    /// (<c>0x0045FA54</c> 벌). 우리는 설정의 <see cref="Local.Settings.GameSettings.IsMinigameUnlocked"/> 로 본다.
    ///
    /// <b>여덟째 「일기토」는 원본 차림표에 없다.</b> 원본에서는 해전에서 기함끼리
    /// 붙었을 때만 열리는데(<c>0x0043A347</c>) 아직 해전이 없어서 여기에 붙여 둔다.
    /// </remarks>
    private void MiniGames()
    {
        // 원본 차림표 그대로 일곱 줄이다 — 일기토·육상전 모의전·모의해전은 원본에 없는 줄이라 개발 창으로 옮겼다.
        string[] names =
        [
            "성배 퍼즐", "스핑크스 퀴즈", "미궁 64 퍼즐", "낚시 게임",
            "코인 게임", "발라몬의 탑 퍼즐", "화살표 입방체 퍼즐",
        ];

        // 발견 이벤트에서 그 게임을 이겨 풀린 것만 켜진다(0x0045FA54 벌).
        bool[] open = [.. names.Select((_, i) => Local.Settings.GameSettings.IsMinigameUnlocked(i))];
        int pick = MapPointDialog.Ask(this, names, "미니 게임", MapPointDialog.MenuWidth, open);
        if (pick < 0) return;

        switch (pick)
        {
            case 0: GrailPuzzleDialog.Play(this, _game.Player, _game.Random, _game.Sfx); break;
            case 1: SphinxQuizDialog.Play(this, _game.Random); break;
            case 2:
                if (MazeGame == null) NoticeDialog.Show(this, "아직 만들지 않았습니다");
                else MazeGame(this, _game.Random, null, _game.Sfx);   // 미니 원본은 상금 갈래가 아니다(0x0042C8A0(0))
                break;
            case 3: FishingGameDialog.Play(this, _game.Random); break;
            case 4: CoinPuzzleDialog.Play(this, _game.Random); break;
            case 5: TowerPuzzleDialog.Play(this, _game.Random); break;
            case 6: CubePuzzleDialog.Play(this, _game.Player, _game.Random, _game.Sfx); break;
            default: NoticeDialog.Show(this, "아직 만들지 않았습니다"); break;
        }
    }

    /// <summary>
    /// 모의해전 — 바다에서 무리를 만나 <b>「응전한다」를 누른 것과 똑같이</b> 흘린다.
    /// </summary>
    /// <remarks>
    /// <see cref="CheckEncounter"/> 의 응전 갈래를 그대로 밟는다 — 무리 굴림 → 들어설 때의 말 →
    /// 응전 말(부관, 없으면 뱃사람 얼굴) → 해전 판. 판의 바람은 함대 자리의 바다 바람이다
    /// (<c>0x00441F1C</c>). 배가 없으면 해전 창이 연습용 카라벨 한 척을 띄운다.
    /// </remarks>
    private void MockSeaBattle()
    {
        var rng = _game.Random;
        var foe = Encounter.Roll(rng, CaptainOf);
        var face = MateFace();

        ConfirmDialog.Tell(this, Encounter.GreetOf(foe, rng), Encounter.TitleOf(foe.Kind), face);
        ConfirmDialog.Tell(this, Encounter.FightOnWord(rng), "응전", face);
        int leaderId = foe.Leader?.Id ?? Encounter.PirateLeader;
        var foeFace = PersonFace(leaderId);
        EndWeather();   // 해전이 열리면 비가 그친다(0x00443822)

        SeaCombatDialog.Fight(this, _game.Player, foe, rng, face,
                              (_host.LastWind.Dir, _host.LastWind.Speed), _game.Sfx,
                              foeFace, SeaDuel(leaderId, foe.Name, foeFace), _game.Bgm, game: _game);
    }

    /// <summary>그 인물의 얼굴. 인물표를 못 읽었으면 null.</summary>
    private uint[]? PersonFace(int id) =>
        _game.World?.Table.Find(id) is { } row ? _game.PersonFace(row) : null;

    /// <summary>
    /// 해전 일기토(<c>0x0043A200</c> 6.4 → <c>0x004AA700(적장, 0, 0, −1)</c>) — 판 창 위에 결투 판을 연다.
    /// </summary>
    /// <remarks>
    /// 싸우는 값은 해전 값이 아니라 <b>인물 레코드</b>(체력·무력·검술·운)다. 갈래 0 이라 부관이 있으면
    /// 「　부관을 싸우게 하겠습니까?」를 묻는다(<c>0x004A8611</c>). 이기면 처형·놓아 준다·모두 뺏는다(<c>0x004A9E50</c>).
    /// 지면 용서받아도 기함이 가라앉은 것으로 쳐 GAME OVER 라 도망·용서 말은 안 낸다. 상대 무기·갑옷은 인물표에 없어도 판을 지을 때 굴린다(<c>0x004A89D4</c>).
    /// </remarks>
    private Func<Window, bool?> SeaDuel(int leaderId, string name, uint[]? foeFace) => board =>
    {
        var player = _game.Player;
        var row = _game.World?.Table.Find(leaderId);
        var builtin = Encounter.CaptainOf(leaderId);
        var foe = new Engine.Town.Duel.Fighter(
            row?.Name is { Length: > 0 } rowName ? rowName : name,
            Body: row?.Stats is { Length: > 0 } s0 ? s0[Ability.Body] : 50,
            Might: row?.Stats is { Length: > Ability.Might } s2 ? s2[Ability.Might] : builtin.Might,
            Sword: row?.Skills is { Length: > Skill.Sword } k ? k[Skill.Sword] : builtin.Sword,
            Luck: row?.Stats is { Length: > Ability.Luck } s4 ? s4[Ability.Luck] : builtin.Luck,
            Weapon: 0, Armor: 0);

        var dice = new GameRandom(Environment.TickCount);
        var mate = SeaSendMate(board, dice);
        var me = mate is { } m
            ? new Engine.Town.Duel.Fighter(m.Name, m.Body, m.Might, m.Sword, m.Luck,
                                           BestItem(Engine.Town.Duel.WeaponCategory),
                                           BestItem(Engine.Town.Duel.ArmorCategory))
            : MyFighter();
        int set = FoeDuelSet(leaderId);
        var duel = new Engine.Town.Duel(me, Engine.Town.Duel.Armed(foe, set, dice, _game.Items),
                                        player.Items.Contains(Engine.Town.Duel.EdithShieldId),
                                        Environment.TickCount);

        DuelDialog.Show(board, duel, dice, foeFace, _game.Fighters, foeSet: set,
                        myFace: _game.DuelFace(mate),
                        arena: DuelArt.Deck,
                        bgm: _game.Bgm);

        // 대신 나간 사람이 다친다(0x004AA5F8).
        if (mate is { } hurt) player.HurtMate(hurt, duel.BodyLost);
        else player.Hurt(duel.BodyLost);

        if (duel.Won != true) return false;
        SeaTriumph(board, leaderId, foeFace, dice);
        // 승리 차림표가 뜬 판이라 무력 성장 굴림이 붙는다(0x004AA592).
        TavernMenu.GrowMight(board, player, mate is { }, dice);
        return true;
    };

    /// <summary>
    /// 일기토 상대의 그림 벌 — 원본(<c>0x004A88EA</c>)은 그림 벌을 안 받으면(−1) 상대 인물의 나라(vt+0x14) →
    /// 나라 형편 표(<c>0x005859C0</c>)의 수도 → 그 도시의 문화권을 보고 고른다(<see cref="FighterSprites.SetForCulture"/>).
    /// 그래서 일본 장수는 일본 그림, 중국 장수는 중국 그림이다. 예전에는 1(유럽)로 박아 두어 누구든 유럽 사람으로 나왔다.
    /// 나라 · 수도를 모르면 1 이다.
    /// </summary>
    private int FoeDuelSet(int person) => _game.DuelSetOf(person);

    /// <summary>부관을 대신 내보낼지 묻는다(<c>0x004A8611</c>) — 술집 일기토와 같은 셈·말이다.</summary>
    private Player.MateInfo? SeaSendMate(Window owner, GameRandom dice)
    {
        var player = _game.Player;
        // 부관 <b>자리(첫 칸)</b>만 본다 — 원본 0x004A8666 이 0x0047CC60(0) 으로 첫 자리를 묻는다. 예전에는 빈칸 아닌
        // 첫 부하를 골라, 부관 자리가 비어도 측량사·통역이 있으면 「부관을 싸우게…」를 물었다.
        string first = player.MateAt(0);
        if (first.Length == 0 || _game.MateInfoAt(0) is not { } mate) return null;
        if (!ConfirmDialog.Ask(owner, "　부관을 싸우게 하겠습니까?", "일기토")) return null;

        int mine = (player.AbilityOf(Ability.Might) + 1) / TavernMenu.MateEdge
                 + player.LevelOf(Skill.Names[Skill.Sword]) * TavernMenu.MateSwordWeight;
        int theirs = (mate.Might + 1) / TavernMenu.MateEdge + mate.Sword * TavernMenu.MateSwordWeight;

        var face = _game.MateFace(mate);
        if (mine <= theirs)
        {
            TalkDialog.Say(owner, face, "", TavernMenu.MateEager[dice.Next(TavernMenu.MateEager.Length)]);
            return mate;
        }
        TalkDialog.Say(owner, face, "", TavernMenu.MateShy[dice.Next(TavernMenu.MateShy.Length)]);
        return ConfirmDialog.Ask(owner, "　부관을 싸우게 하겠습니까?", "일기토") ? mate : null;
    }

    /// <summary>해전 일기토에서 이긴 뒤 — 처형한다 · 놓아 준다 · 모두 뺏는다(<c>0x004AA2D2</c>~).</summary>
    private void SeaTriumph(Window owner, int leaderId, uint[]? face, GameRandom dice)
    {
        var player = _game.Player;
        // 해전 일기토는 <b>무대 0(갑판)</b> 이라 줄이 「처형한다」 하나뿐이다 — 「놓아 준다」와
        // 「모두 뺏는다」는 무대 4 이상(술집·모스크·사원)이고 종류가 6 이 아닐 때만 붙는다
        // (0x004A8470~0x004A84AC).
        switch (ChoiceDialog.Pick(owner, "", ["처형한다"]))
        {
            case 0:
                TalkDialog.Say(owner, face, "", TavernMenu.Executed[dice.Next(TavernMenu.Executed.Length)]);
                _game.Execute(leaderId);                                          // 0x00432180(0)
                break;

            case 2:
                TalkDialog.Say(owner, face, "", TavernMenu.Robbed[dice.Next(TavernMenu.Robbed.Length)]);
                player.Infamy += TavernMenu.RobInfamy;
                NoticeDialog.Show(owner, $"악명이 {TavernMenu.RobInfamy} 올라갔다", "일기토");
                int gold = dice.Next(TavernMenu.RobGoldRoll) + TavernMenu.RobGoldBase;
                player.Earn(gold);
                NoticeDialog.Show(owner, $"금화 {gold}닢을 손에 넣었다", "일기토");
                break;

            default:
                TalkDialog.Say(owner, face, "", TavernMenu.Beaten[dice.Next(TavernMenu.Beaten.Length)]);
                player.Fame += TavernMenu.SpareFame;
                NoticeDialog.Show(owner, $"명성이 {TavernMenu.SpareFame} 올라갔다", "일기토");
                break;
        }
    }

    /// <remarks>
    /// <paramref name="run"/> 이 null 이면 <b>죽은 줄</b>이다 — 띠는 그대로고 글씨만
    /// 회색(색인 21)으로 찍힌다. 원본도 그렇게 낸다.
    /// </remarks>
    private Border TitleMenuItem(string text, Action? run, Key hot = Key.None)
    {
        if (run != null && hot != Key.None) _titleKeys[hot] = _titleFocus.Count;
        var item = run != null
            ? _titleFocus.Add(text, run, 0)
            : new GameButton(text, null);

        // 원본은 글자 좌우로 넉넉히 비운다 — 글자에 딱 붙이면 띠가 쪼그라들어 보인다.
        // 가장 긴 "LOAD GAME"(72점)의 1.7배쯤이 게임 비율이다.
        item.MinWidth = TitleItemMinWidth;
        // 줄과 줄 사이는 붙인다 — 게임 메뉴는 띠가 맞닿아 있고 빈 자리가 없다.
        item.Margin = default;
        return item;
    }

    /// <summary>타이틀에서 위아래로 옮기고 엔터로 고른다. N · L · C · M · E 는 그 줄을 곧장 고른다(요청). 지도가 뜨면 아무것도 안 한다.</summary>
    private void OnTitleKey(object sender, KeyEventArgs e)
    {
        if (!ReferenceEquals(_screen.Content, _titleRoot)) return;
        // 한글 입력 상태면 글자 글쇠가 ImeProcessed 로 온다.
        var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        if (_titleKeys.ContainsKey(key) && (e.IsRepeat || Keyboard.Modifiers != ModifierKeys.None)) return;
        if (TitleKey(key)) e.Handled = true;
    }

    private bool TitleKey(Key key)
    {
        if (!_titleKeys.TryGetValue(key, out int row)) return _titleFocus.HandleKey(key);
        _titleFocus.Focus(row);
        return _titleFocus.HandleKey(Key.Enter);
    }

    /// <summary>
    /// 타이틀을 걷고 지도를 띄운다. <paramref name="fresh"/> 면 배를 리스본 앞바다에 새로 놓고,
    /// 아니면 적어 둔 기록(<see cref="GameSave"/>)을 되돌린다.
    /// </summary>
    /// <summary>
    /// NEW GAME — 초심자로 할지 새로 지을지 묻고, 새로 지으면 신상부터 받는다.
    /// </summary>
    /// <remarks>
    /// 원본의 <c>0x0045EBE0</c> 이다.
    /// <code>
    ///   0x00552728  표 두 줄
    ///     0x00571A18  초심자용 주인공으로 시작한다(EASY)
    ///     0x00571A40  새로운 주인공으로 시작한다(NORMAL)
    ///   45ec61  EASY   → 0x0045E670  "시작할 주인공을 선택해 주십시오"
    ///   45ec6e            [0x5A4D1A] |= 8      ; 이 비트 때문에 나중에 은퇴를 못 한다
    ///   45ec7e  NORMAL → 0x0045BF80 신상 → 0x0045D6C0 능력치 → 0x0045DE20 지식·언어 → 0x0045E260
    /// </code>
    /// EASY 는 미리 만든 주인공 둘(라몬·데·마르시아스, 에밀리오·알발레스)을 원본이 박는
    /// 값 그대로 앉히고(<see cref="Beginner"/>), 그 개인 이야기(STORY0/1.CDS)는
    /// <see cref="CdsHelper.Support.Local.Models.Player.ActiveStoryBook"/> 로 묶어
    /// <see cref="CityPicView"/> 가 건물을 드나들 때마다 <see cref="Engine.Discovery.StoryLog"/>
    /// 로 찾아 튼다.
    ///
    /// 자세한 것은 볼트 <c>39.분석-NEW GAME(주인공 만들기와 은퇴)</c>.
    /// </remarks>
    /// <summary>
    /// 누적 캐릭터를 이번 판에 내보낼지 묻는다(<c>0x0041AC60</c> 의 <c>mode 0</c>).
    /// </summary>
    /// <remarks>
    /// <code>
    ///   0x0055DFB0  「누적캐릭터를 등장시킨다」
    ///   0x0055DFC8  「누적캐릭터를 등장시키지 않는다」
    ///   0x0055DFE8  다섯이 다 찼을 때의 본문 — 「…등장시키면 지금부터 시작하는 캐릭터로는 은퇴할 수 없게 됩니다.」
    ///   0x0055E0B0  그 밖의 본문
    /// </code>
    /// 「않는다」를 고르면 깃발(<c>0x005A4D1A</c> 비트 0x10)만 서고, 그 판에서 <b>은퇴할 때</b>
    /// 올라 있던 다섯을 다 지운다(<c>0x0041AD55</c>) — 은퇴하지 않으면 다섯은 그대로 남는다.
    ///
    /// 「등장시킨다」를 고르면 인물 276~280 자리에 앉히고(<see cref="Engine.AccData.Place"/>)
    /// 옛 발자취를 날마다 되짚게 건다(<see cref="Engine.AccReplay"/>).
    /// </remarks>
    /// <returns>이어서 제독을 지어도 되면 true.</returns>
    private bool AskCumulative()
    {
        // 「등장 안 함」(모드 창 「누적 캐릭터…」)을 켠 사람은 늘어놓지도 앉히지도 않는다 — 다 꺼 두었으면 묻지 않는다.
        // 다섯이 다 찼는지(은퇴할 수 없게 되는지)는 꺼 둔 사람까지 센다 — 자리는 그대로 차 있다.
        var registered = Engine.AccData.Load();
        var all = registered.Where(c => !c.Hidden).ToList();
        if (all.Count == 0) return true;

        // 이름은 한 사람마다 「%s\n」(0x00537664)로 이어 붙여, 본문의 「%s\n」과 겹쳐 빈 줄이 하나 선다.
        // 다섯이 다 찼을 때의 글(0x0055DFE8)만 「%d 명의」로 띄어 쓴다.
        string names = string.Concat(all.Select(c => c.Name + "\n"));
        bool full = registered.Count >= Engine.AccData.Slots;
        string body = $"{names}\n{all.Count}{(full ? " 명의" : "명의")} 누적캐릭터가 등록되어 있습니다.\n"
                    + "이 캐릭터들을 게임 속에 등장시킬 수 있습니다만, 어떻게 하시겠습니까?"
                    + (full ? "\n또, 이 캐릭터들을 등장시키면 지금부터 시작하는 캐릭터로는 은퇴할 수 없게 됩니다." : "");

        // 본문은 단추 없는 창(종류 3)으로 띄워 둔 채 두 줄 차림표를 낸다(0x0041AEA0 → 0x0041AEB9 → 0x0049E510).
        // 줄은 둘뿐이고 「취소」가 없다 — 「등장시키지 않는다」가 끝 줄이라 나가기 띠로 서고, 물려도(ESC)
        // 0 이 아니므로 그 줄을 고른 것과 같다(0x0041AECA). 물러서 NEW GAME 차림표로 가는 길은 없다.
        var held = ConfirmDialog.Hold(this, body);
        int at;
        try
        {
            at = ChoiceDialog.Ask(this, "", ["누적캐릭터를 등장시킨다"], "누적캐릭터를 등장시키지 않는다",
                                  under: held);
        }
        finally { held.Close(); }

        // 「등장시키지 않는다」면 깃발만 세운다 — 비우는 것은 은퇴할 때다(0x0041AD55).
        if (at != 0) { _game.Player.SkipsCumulative = true; return true; }

        // 등장시키면 인물 276~280 자리에 앉고(0x0041AF00), 옛 발자취를 날마다 되짚는다. 앉힌 날을 적어 두면
        // 세상을 새로 지을 때마다(불러오기 포함) AttachCumulative 가 다시 앉힌다 — 여기서는 세상을 새로 짓게만 한다.
        _game.Player.SetAccOpened(_game.Player.Date);
        // 앉힌 사람을 표지로 기억한다 — 나중에 누군가 지워져도 다른 사람이 그 자리로 당겨 앉지 않는다.
        _game.Player.SetAccSeats(Engine.AccData.SeatsForNewGame());
        _game.ResetWorld();
        return true;
    }

    /// <summary>
    /// 인물 세상을 새로 지을 때마다 누적 캐릭터를 다시 앉히고 행적 되짚기를 건다(<see cref="Engine.Game.WorldBuilt"/>).
    /// </summary>
    /// <remarks>
    /// 원본은 NEW GAME 에서 한 번 앉히고(<c>0x0041AF00</c>) 인물 레코드째로 세이브에 적는다 — 지난 날수 <c>+0x110</c> ·
    /// 대본 위치 <c>+0x114</c> · 늦어짐(<c>0x00432290</c>) · 함대 선체 여덟 칸(<c>0x00432160</c>)이다(<c>0x00431E90</c>).
    /// 우리 인물 세상은 날짜로 다시 짓는 것이라 불러오면 276~280 이 표의 기본값으로 돌아가고 되짚기도 끊겼다.
    /// 그래서 앉힌 날(<see cref="Support.Local.Models.Player.AccOpened"/>)과 늦어짐을 세이브에 두고, 지을 때마다
    /// 다시 앉혀 그날부터 되짚는다. 지금 날짜까지의 줄은 <b>조용히</b> 튼다 — 그 사이의 공략·보고는 이미
    /// 세이브(도시 나라 · 남이 앞지른 발견물)에 들어 있다.
    /// </remarks>
    private void AttachCumulative(PersonWorld world)
    {
        var player = _game.Player;
        if (player.AccOpened is not { } opened || player.SkipsCumulative) return;

        // 이 칸 앞의 세이브는 앉힌 자리를 모른다 — 예전처럼 파일 차례로 채우고 적어 둔다(다음 세이브에 남는다).
        if (player.AccSeats == null) player.SetAccSeats(Engine.AccData.SeatsAsListed());
        var seats = player.AccSeats!;
        Engine.AccData.Place(world.People, seats);
        var replay = new Engine.AccReplay(opened);
        // 누적 캐릭터가 옛 공략을 되짚으면 그 도시가 그 나라로 넘어가고 알림이 뜬다(0x00409A7E).
        replay.Captured = (person, city, nation) =>
        {
            // 이미 그 나라 땅이면(역사 항해자가 먼저 넘겼다) 알리지 않는다 — 같은 공략 알림이 두 번 뜬다(제보 #97).
            if (_game.CityRows?.NationOf(city) == nation) return;
            Engine.Market.CityHistory.ChangeNation(_game.Player, _game.CityRows, _game.Nations, city, nation);
            string who = world.People.FirstOrDefault(r => r.Id == person)?.Name ?? "";
            string town = _game.CityName(city);
            if (who.Length > 0) _game.Player.NoteConquest(_game.Player.Date, who, city, nation);   // 향상된 연표
            if (who.Length > 0)
                NoticeDialog.Show(this, $"{who}{GameUi.Josa(who, "이", "가")} [{town}]{GameUi.Josa(town, "을", "를")} 공략했습니다");
        };
        // 옛 발견 보고를 되짚으면 그 발견물이 그 사람 이름으로 세상에 알려진다
        // (0x0040B916 — 아무도 발표하지 않은 것에만 이름이 올라간다).
        replay.Announced = (person, discovery) =>
        {
            string who = world.People.FirstOrDefault(r => r.Id == person)?.Name ?? "";
            if (!_game.Player.Scoop(discovery, who)) return;
            string what = _game.Discoveries?.Table.Find(discovery)?.Name ?? "";
            if (what.Length == 0) return;
            NoticeDialog.Show(this, $"{who}{GameUi.Josa(who, "이", "가")} [{what}]{GameUi.Josa(what, "을", "를")} 보고했습니다");
        };
        replay.Load(seats);
        foreach (var (person, days) in player.AccLate) replay.SetLate(person, days);
        // 지금 날짜까지는 이미 지난 일이다 — 알리지 않고 함대 목록·자리만 되살린다(막 앉힌 날이면 조용할 것이 없다).
        replay.QuietThrough = player.Date > opened ? player.Date : null;
        world.Replay = replay.Any ? replay : null;
    }

    /// <summary>누적 캐릭터 창(모드 창 「누적 캐릭터…」)이 지금 게임과 잇는 손잡이.</summary>
    internal AccCharacterDialog.Hooks CumulativeHooks() => new()
    {
        Faces = _game.Faces,
        Seated = id => CumulativeSeat(id) >= 0,
        Removed = DropCumulative,
    };

    /// <summary>그 누적 캐릭터가 지금 게임에서 앉은 자리(0~4). 등장시키지 않은 게임이거나 안 앉았으면 −1.</summary>
    private int CumulativeSeat(string id)
    {
        var player = _game.Player;
        if (!_started || player.AccOpened == null || player.SkipsCumulative || player.AccSeats is not { } seats) return -1;
        for (int i = 0; i < seats.Count && i < Engine.AccData.Slots; i++)
            if (seats[i] == id) return i;
        return -1;
    }

    /// <summary>
    /// 모드 창에서 지운 누적 캐릭터를 지금 게임에서도 내린다 — 그 자리(인물 276+자리)의 등장 칸을 끄고 행적 되짚기를 뗀다.
    /// </summary>
    /// <remarks>
    /// 원본에 없는 것이다. 앉힌 자리 표지(<see cref="Support.Local.Models.Player.AccSeats"/>)는 그대로 둔다 — 지운 사람의
    /// 표지가 남아 있어야 세상을 다시 지을 때(불러오기 포함) <see cref="Engine.AccData.Place"/> 가 그 자리를 비워 두고,
    /// 뒷사람이 당겨 앉아 그 자리의 늦어짐 · 튼 줄 수를 물려받지 않는다.
    /// </remarks>
    private void DropCumulative(string id)
    {
        int seat = CumulativeSeat(id);
        if (seat < 0) return;
        int person = Engine.AccData.FirstPerson + seat;
        if (_game.World is not { } world) return;
        if (world.People.FirstOrDefault(r => r.Id == person) is { } row) Engine.AccData.Unseat(row);
        world.Replay?.Drop(person);
    }

    /// <summary>
    /// 적기 바로 앞에 지도 창이 들고 있는 것을 주인공 쪽에 옮긴다(<see cref="Engine.Game.BeforeSave"/>).
    /// </summary>
    private void CaptureMap()
    {
        // 하루 안의 눈금 — 원본은 머리 +0x14(0x005A4D2C)에 들고 세이브에 적는다(0x0044AE60).
        _game.Player.SetDayTicks(_ticks);
        // 뱃머리 — 원본은 제독 +0x328(0x005B63C8)에 들고 세이브에 적는다(0x0047CA21).
        _game.Player.SetHeading(_host.Heading);
        // 쥐고 있던 바람 — 원본은 바람 물건 0x00586168 의 두 워드를 세이브에 적는다(0x00424E20).
        _game.Player.SetHeldWind(_host.HeldWindState);
        // 뭍에 올라 있으면 걷던 자리와 대 둔 배의 뱃머리 — 원본은 제독 +0x114 · +0x310~+0x31C 를 적는다(0x0047C90C~).
        _game.Player.SetAshore(_host.AshoreSpot, _host.MooredHeading);
        // 대 둔 배 자리도 적는다 — 도시 안에서 적을 때도 뭍에 올라 있으면 그 배 자리가 있어야 뭍에서 잇는다.
        _game.Player.SetSeaCell(_host.SeaSpot);
    }

    /// <summary>
    /// 게임 창을 닫는 중인지 — 앱의 오류 처리기가 이것을 보고, 닫는 사이 늦게 뜨려는 창 때문에 나는 오류를
    /// 오류 창 없이 넘긴다.
    /// </summary>
    public static bool ShuttingDown { get; private set; }

    /// <summary>딸린 창들을 가장 깊은 것(가장 위)부터 닫는다 — 부모가 자식보다 먼저 닫히지 않게.</summary>
    private static void CloseOwnedDeepestFirst(Window parent)
    {
        var children = parent.OwnedWindows.Cast<Window>().ToList();
        for (int i = children.Count - 1; i >= 0; i--)
        {
            var child = children[i];
            CloseOwnedDeepestFirst(child);
            try { child.Close(); }
            catch (InvalidOperationException) { /* 이미 닫히는 중인 창 */ }
        }
    }

    /// <summary>창이 닫혔는지 — 닫힌 뒤에 풀려난 모달 고리가 창을 다시 띄우지 않게 본다.</summary>
    private bool _closed;

    /// <summary>하드코어 랭킹 페이지를 웹 브라우저로 연다. 받는 곳이 없는 판(손으로 빌드한 것)이면 알리고 만다.</summary>
    private void OpenHardcoreRanking()
    {
        if (PlayStats.RankingUrl is not { Length: > 0 } url)
        {
            NoticeDialog.Show(this, "랭킹 주소가 없는 버전입니다.", "하드코어 랭킹");
            return;
        }
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            NoticeDialog.Show(this, $"웹 브라우저를 열지 못했습니다 — {url}", "하드코어 랭킹");
        }
    }

    private void NewGame()
    {
        // 원본도 여기부터는 메인메뉴를 걷는다 — 고르는 창이 그 자리에 뜬다.
        HideTitleMenu(true);

        // 적어 둔 판이 있으면 그것부터 어떻게 할지 묻는다.
        if (!BreakOff()) { HideTitleMenu(false); return; }

        // 앞 판이 묻어 오지 않게 주인공을 새로 앉힌다 — 새 게임은 1480년 1월 1일부터다.
        // 짓다 말고 물러나면 하던 판을 도로 앉혀야 한다.
        var before = _game.NewPlayer();
        bool made = false;
        // NEW GAME 차림표에서 「하드코어로 시작한다」를 골랐는지 — 주인공을 다 지은 뒤 판에 박는다.
        bool hard = false;
        try
        {
            // 주인공 고르기나 신상에서 물리면 <b>NEW GAME 차림표로</b> 되돌아간다 — 원본은 0x0045EC6C · 0x0045EC85 에서
            // 0x0045EBF5 로 뛰어 주인공을 다시 비우고(0x00478550) 차림표를 다시 낸다. 첫 화면으로는 차림표에서 물릴 때만 간다.
            while (!made)
            {
                // 신상·능력치 창을 띄운 채 게임 창을 닫으면 그 창이 물린 것으로 돌아와 여기로 되돌아온다 —
                // 닫힌 창을 주인으로 NEW GAME 차림표를 다시 띄우면 WPF 가 던지므로 그만둔다.
                if (_closed) return;
                // 모드 「시나리오 모드」를 켰고 지어 둔 시나리오가 있으면 셋째 줄이 붙는다 — 원본에 없는 것이다.
                var scenarios = Scenarios.Enabled ? Scenarios.All : [];
                const string easy = "초심자용 주인공으로 시작한다(EASY)", normal = "새로운 주인공으로 시작한다(NORMAL)",
                             scenario = "시나리오로 시작한다(BETA)", hardcore = "하드코어로 시작한다(HARD)";
                List<string> ways = [easy, normal];
                // 모드 「실험 · 하드코어 모드」를 켰으면 셋째에 하드코어 줄이, 그 뒤에 시나리오 줄이 붙는다 — 원본에 없는 것이다.
                if (GameSettings.HardcoreMode) ways.Add(hardcore);
                if (scenarios.Count > 0) ways.Add(scenario);
                int picked = ChoiceDialog.Ask(this, "NEW GAME", [.. ways]);
                if (picked < 0) return;
                string way = ways[picked];

                // 하드코어는 경고를 보이고, 초심자용 · 새 주인공 가운데 하나로 짓는다.
                hard = way == hardcore;
                if (hard)
                {
                    if (!ConfirmDialog.Ask(this,
                            "하드코어 모드로 시작하겠습니까?\n한 번 게임 오버가 되면 이 하드코어 주인공의 세이브가 모두 지워집니다.", "HARDCORE"))
                        continue;
                    int kind = ChoiceDialog.Ask(this, "하드코어로 시작할 주인공을 선택해 주십시오", [easy, normal]);
                    if (kind < 0) continue;
                    way = kind == 0 ? easy : normal;
                }
                int at = way == easy ? 0 : way == normal ? 1 : 2;

                if (at == 2)
                {
                    int which = ChoiceDialog.Ask(this, "시작할 시나리오를 선택해 주십시오",
                        [.. scenarios.Select(s => $"{s.Title} · {s.Given}({_game.Nations?.Find(s.Nation)?.Name ?? $"나라 {s.Nation}"})")]);
                    if (which < 0) { _game.NewPlayer(); continue; }
                    Beginner.Apply(_game.Player, scenarios[which].Hero, scenarios[which].Fame);
                    made = true;
                    continue;
                }

                if (at == 0)
                {
                    // 미리 만든 주인공 둘(0x0045E670). 표는 0x00571998 두 줄이다.
                    int who = ChoiceDialog.Ask(this, "시작할 주인공을 선택해 주십시오",
                                               ["라몬(포르투갈)", "에밀리오(에스파니아)"]);
                    if (who < 0) { _game.NewPlayer(); continue; }
                    Beginner.Apply(_game.Player, Beginner.All[who]);
                }
                else
                {
                    // 누적 캐릭터가 올라 있으면 <b>제독을 짓기 앞서</b> 내보낼지 묻는다(0x0041AF00).
                    if (!AskCumulative() || !MakeCharacter()) { _game.NewPlayer(); continue; }
                    // 새 주인공도 국적·직업에 따른 개인 이야기를 든다(0x0045ECA8).
                    if (Engine.Disev.DisevBook.PersonalStory(_game.Player.Nation, _game.Player.JobIndex) is { } story)
                        _game.Player.SetActiveStoryBook(story);
                }
                made = true;
            }
        }
        finally
        {
            if (!made) _game.UsePlayer(before);
            // 물러났으면 메뉴가 도로 나와야 한다. 게임으로 들어갔으면 타이틀째로 사라진다.
            HideTitleMenu(false);
        }

        // NEW GAME 차림표에서 「하드코어로 시작한다」를 골랐으면 하드코어 판이다 — 게임 오버가 되면 이 판의 세이브가 모두 지워진다.
        _game.Player.Hardcore = hard;
        // 이 판을 시작한 커스텀 팩과 지문 — 다른 팩으로 불러오면 묻는다.
        _game.Player.Pack = CustomPacks.Active ?? "";
        _game.Player.PackPrint = CustomPacks.Fingerprint(CustomPacks.Active);
        // 시작할 때 켜 둔 모드부터 적는다(직업 다시 굴림처럼 시작할 때만 먹는 것도 여기서 잡힌다).
        HardcoreRules.Note(_game.Player);
        SyncHardTitle();

        // 새 주인공은 배가 없다 — 조선소에서 첫 배를 사야 바다에 나간다.
        _game.Player.ClearShips();
        // 시나리오는 1480년이 아닌 날에 시작할 수 있다(원본에 없는 길) — 루터는 그가 태어난 1483년 11월 10일이다.
        if (Scenarios.Find(_game.Player.ActiveStoryBook) is { StartYear: >= 1480 } dated)
        {
            int month = Math.Clamp(dated.StartMonth, 1, 12);
            _game.Player.SetStartDate(new DateTime(dated.StartYear, month,
                                                   Math.Clamp(dated.StartDay, 1, DateTime.DaysInMonth(dated.StartYear, month))));
        }
        // 시나리오는 배와 선원을 들고 시작할 수 있다(원본에 없는 길) — 루터는 배 살 돈이 없어 성 밖으로도 못 나갔다.
        if (Scenarios.Find(_game.Player.ActiveStoryBook) is { Ship: >= 0 } given)
        {
            _game.Player.Buy(Hull.FromTable(given.Ship), price: 0);
            _game.Player.SetCrew(given.Crew);
        }

        StartMap(fresh: true);
        OpenHome();

        // 다 지으면 곧바로 적어 둔다(0x0045F76B → 0x00478E80) — 저장하지 않고 끝내도 다음 NEW GAME 이
        // 「모험 중단」을 묻고 LOAD GAME 으로 그 사람을 다시 부를 수 있다.
        // 모항에 못 앉혔으면(도시 표를 못 읽었으면) 적을 자리가 없어 건너뛴다.
        if (_game.Player.CityId < 0) return;
        string error = _game.Save();
        if (error.Length > 0) Say(error);
    }

    /// <summary>
    /// 주인공을 짓는 네 걸음. 어느 걸음에서 물러도 앞 걸음으로 되돌아간다.
    /// </summary>
    /// <remarks>
    /// 원본도 걸음마다 0 을 내면 한 걸음 되돌아간다(<c>0x0045EC7E</c> 벌).
    /// <code>
    ///   0x0045BF80  신상        → CharacterMakeDialog
    ///   0x0045D6C0  능력치·직업 → AbilityMakeDialog
    ///   0x0045DE20  기술·언어   → SkillMakeDialog
    ///   0x0045E260  마무리      → CharacterSheetDialog
    /// </code>
    /// </remarks>
    private bool MakeCharacter()
    {
        var rng = new Random();
        int step = 0;

        // 기술 화면에서 되돌아오면 능력치를 <b>그대로 잇는다</b>. −1 이면 새로 굴린다 —
        // 첫 걸음(이름·초상)으로 돌아갔다 오는 것은 사람을 새로 짓는 것이라 굴린다.
        int spare = -1;
        bool back = false;

        while (true)
            switch (step)
            {
                case 0:
                    if (!CharacterMakeDialog.Show(this, _game.Player, _game.Directory)) return false;
                    step = 1;
                    spare = -1;
                    break;

                case 1:
                    spare = AbilityMakeDialog.Show(this, _game.Player, rng, spare);
                    step = spare < 0 ? 0 : 2;
                    break;

                case 2:
                    // 보너스는 기술 화면이 제 손으로 센다 — 앞 걸음의 잔량이 아니다.
                    step = SkillMakeDialog.Show(this, _game.Player, AbilityMakeDialog.RolledMind, back) ? 3 : 1;
                    back = false;
                    break;

                default:
                    if (CharacterSheetDialog.Show(this, _game.Player)) return true;
                    step = 2;
                    back = true;   // 확인 화면에서 물러서면 기술 화면이 고르던 것을 잇는다
                    break;
            }
    }
    /// <summary>
    /// 새 게임은 <b>고른 국적의 자택</b>에서 시작한다 — 포르투갈이면 리스본,
    /// 에스파니아면 세비야다.
    /// </summary>
    /// <summary>새 판이 여는 도시 — 나라가 1 이면 세비야(7), 아니면 리스본(0). 이름이 아니라 번호로 찾는다. 없으면 번호 -1.</summary>
    private (int Id, string Name) StartCity()
    {
        // 시나리오의 주인공은 표에 적은 본거지에서, 본거지를 안 적었으면 제 나라 수도에서 연다(원본에 없는 길이다).
        int want = _game.Player.Nation == 1 ? CityNames.SevilleId : CityNames.LisbonId;
        // 파워업키트의 제노바 · 잉글랜드 국적은 제 나라 수도(제노바 · 런던)에서 연다 — 자택은 Scenarios.HomeSpot 이 올린다.
        if (_game.Player.Nation is not (0 or 1) && _game.Nations?.Find(_game.Player.Nation)?.Capital is int capital and >= 0)
            want = capital;
        if (Scenarios.Find(_game.Player.ActiveStoryBook) is { } scenario)
        {
            int home = scenario.HomeCity >= 0 ? scenario.HomeCity : _game.Nations?.Find(scenario.Nation)?.Capital ?? -1;
            if (home >= 0 && _game.CityTable.Find(home) != null) want = home;
        }
        return _game.CityTable.Find(want) is { } found ? (found.Id, found.Name) : (-1, "");
    }

    private void OpenHome()
    {
        var found = StartCity();
        if (found.Id < 0) return;

        // 새 판을 연 도시가 모항이다 — 발표는 여기서만 된다(0x0045E449).
        _game.Player.SetHomePort(found.Id);

        if (!_host.PlaceAtCity(found.Id)) return;
        _askedCity = found.Id;                    // 곧바로 다시 묻지 않게
        _host.EnterPort(found.Name);
        if (ShowCityPicture(found.Id, found.Name, enterHome: true)) _host.Paused = _host.InCity;   // 대사 중에 벌써 출항했으면 안 세운다(#161)
    }

    /// <summary>
    /// <b>모험 중단</b> — 적어 둔 판이 있을 때 NEW GAME 이 먼저 묻는 것.
    /// </summary>
    /// <remarks>
    /// 원본은 <c>0x0045F60E</c> 에서 지금 놀고 있는 캐릭터가 있는지 보고, 있으면
    /// 이 창을 낸다(<c>0x0045F65B</c>).
    /// <code>
    ///   0045F65B  "현재 게임중의 캐릭터인 %s%s 있습니다만 어떻게 하겠습니까?"  제목 "모험 중단"
    ///   0045F66C  은퇴시킨다 · 삭제한다 · 신규작성을 중지한다
    ///   0045F700  은퇴 줄은 [0x005A4D1A] &amp; 0x40 — <b>누적 캐릭터 자리가 비어야</b> 켜진다
    ///   0045F8CE  삭제한다 → "[%s]%s 삭제합니다. 좋습니까?"
    ///   0045F8F2  YES 면 C:SAVEDATA.CDS · C:SAVEDATA.TMP · C:ACCDATA.CDS 를 지우고 만들기로
    /// </code>
    ///
    /// <b>줄은 셋이다</b> — 「은퇴시킨다」 · 「남겨 둔다」(원본에 없는 줄, 세이브를 안 지운다) · 「삭제한다」(원본 그대로, 누적 캐릭터로
    /// 안 올리고 그 제독의 세이브를 지운다). 지우는 것은 우리 세이브만이다(<c>%APPDATA%\CdsHelper\SAVEDATA.CDS</c> 와 지난 칸·자동저장).
    /// 게임 폴더의 SAVEDATA.CDS 는 사람이 진짜로 놀던 것이라 우리는 읽기만 한다 —
    /// 그것을 지우면 되돌릴 길이 없다.
    ///
    /// 「은퇴시킨다」는 그 제독을 누적 캐릭터 다섯 자리에 올린다(<see cref="Engine.AccData"/>) —
    /// 초심자용 캐릭터만 물린다(<c>0x0045F886</c>).
    /// </remarks>
    /// <returns>새로 만들어도 되면 true, 물러났으면 false.</returns>
    private bool BreakOff()
    {
        // 원본처럼 중단저장부터 본다(0x004787E5 — SAVEDATA.TMP 가 없으면 SAVEDATA.CDS).
        var saved = GameSave.Load(GameSave.SuspendPath) ?? GameSave.Load();
        if (saved == null) return true;

        string name = !string.IsNullOrEmpty(saved.Name) ? saved.Name : "이름 없는 제독";

        while (true)
        {
            // 물음 글은 단추 없는 「모험 중단」 창(종류 3, 0x0045F667)으로 띄워 둔 채 세 줄을 고르게 하고,
            // 고르고 나서 걷는다(0x0045F734 → 0x0049E510) — 확인을 한 번 더 누르게 하지 않는다.
            var held = ConfirmDialog.Hold(this,
                $"현재 게임중의 캐릭터인 {name}{GameUi.Josa(name, "이", "가")} 있습니다만 " +
                "어떻게 하겠습니까?", "모험 중단");

            // 누적 캐릭터 자리가 다 찼으면 「은퇴시킨다」 줄이 <b>흐리게 남는다</b> — 목록에서 빠지지는 않는다
            // (0x0045F700 이 [0x005A4D1A] 의 0x40 비트로 그 줄의 켜짐 칸을 0 으로 둔다).
            bool room = Engine.AccData.Load().Count < Engine.AccData.Slots;
            int at;
            try
            {
                at = ChoiceDialog.Ask(this, "", ["은퇴시킨다", "남겨 둔다", "삭제한다"], "신규작성을 중지한다",
                                      dim: room ? -1 : 0, under: held);
            }
            finally { held.Close(); }

            if (at == 0)
            {
                // 초심자용 캐릭터는 못 올린다(0x0045F886). 자리가 다 찼어도 마찬가지고, 둘 다 알린 뒤
                // <b>타이틀로</b> 나간다(0x0045F89B · 0x0045F853 이 차림표를 부순다).
                if (Beginner.IsPremadeBook(saved.ActiveStoryBook))
                {
                    ConfirmDialog.Tell(this,
                        $"[{name}]{GameUi.Josa(name, "은", "는")} 초심자용 캐릭터입니다. 은퇴할 수 없습니다.",
                        "모험 중단");
                    return false;
                }

                if (!room)
                {
                    ConfirmDialog.Tell(this,
                        $"[{name}]에서는 {Engine.AccData.Slots}명의 캐릭터가 사용되고 있기 때문에 "
                        + "이 캐릭터를 은퇴시킬 수 없습니다.", "모험 중단");
                    return false;
                }

                // 「누적캐릭터를 등장시키지 않는다」로 시작한 판만 되묻는다(0x0045F77F 의 비트 0x10, 0x00571CC8).
                // 여느 판은 <b>묻지 않고</b> 그대로 올린다.
                if (saved.SkipsCumulative == true
                    && !ConfirmDialog.Ask(this,
                        $"[{name}]{GameUi.Josa(name, "은", "는")} 누적 캐릭터를 사용하고 있지 않습니다. "
                        + "이 캐릭터를 은퇴시키기 위해서는 현재 등록되어 있는 누적 캐릭터를 삭제할 필요가 있습니다."
                        + Environment.NewLine
                        + $"[{name}]{GameUi.Josa(name, "은", "는")} 은퇴시키겠습니까?"))   // 둘 다 갈래 1(0x0045F795 · 0x0045F7C3)
                    return false;

                // 원본에 없는 물음이다 — 은퇴시키면 세이브가 지워진다는 것을 한 번 일러 준다.
                // 우리는 지난 세이브 칸과 자동저장까지 같이 걷으므로 되돌릴 길이 없다.
                if (!ConfirmDialog.Ask(this,
                        $"[{name}]{GameUi.Josa(name, "을", "를")} 은퇴시키면 저장한 데이터와 자동저장이 모두 지워집니다. 좋습니까?",
                        "모험 중단"))
                    return false;

                // 그 깃발이 선 판은 올리기 앞서 다섯 자리를 비운다(0x0041AD55).
                if (saved.SkipsCumulative == true) Engine.AccData.Clear();

                // 적어 둔 것 그대로 누적 캐릭터로 올린다(0x0041AB90 → 0x0041A270).
                // <b>자리가 다 찼으면 못 올린다</b>(0x0045F83E) — 그때는 적어 둔 것을
                // 지우지 않고 되돌아간다. 예전에는 올리지 못한 채로 지워 버렸다.
                if (!Engine.AccData.Register(saved))
                {
                    ConfirmDialog.Tell(this,
                        $"[{name}]에서는 {Engine.AccData.Slots}명의 캐릭터가 사용되고 있기 때문에 "
                        + "이 캐릭터를 은퇴시킬 수 없습니다.", "모험 중단");
                    return false;
                }

                // 그 판의 자동저장 칸도 걷는다 — 남기면 CONTINUE 로 은퇴한 제독이 되살아난다.
                GameSave.DeleteAutoSavesOf(saved);
                if (GameSave.Delete()) return true;
                NoticeDialog.Show(this, "적어 둔 것을 지우지 못했습니다.");
                return false;
            }

            // 「삭제한다」(0x0045F8AA) — 누적 캐릭터로 안 올리고 그 제독의 세이브(지난 칸 · 자동저장까지)를 지운다.
            if (at == 2)
            {
                if (!ConfirmDialog.Ask(this,
                        $"[{name}]{GameUi.Josa(name, "을", "를")} 삭제합니다. 저장한 데이터와 자동저장이 모두 지워집니다. 좋습니까?",
                        "모험 중단"))
                    return false;
                GameSave.DeleteAutoSavesOf(saved);
                if (GameSave.Delete()) return true;
                NoticeDialog.Show(this, "적어 둔 것을 지우지 못했습니다.");
                return false;
            }

            if (at != 1) return false;      // 신규작성을 중지한다 · ESC

            // 원본은 여기서 세이브를 지운다(0x0045F8F2) — 한 파일뿐이라 새 캐릭터가 그 자리를 써야 했다.
            // 우리는 지난 칸을 남기므로 <b>지우지 않는다</b>: 누적 캐릭터로 안 올라가니 다음 판에 나올 일도 없고,
            // LOAD GAME · CONTINUE 목록에서 다시 불러 이어 할 수 있다. 새 캐릭터가 저장하면 「가장 새 것」 자리만 넘어간다.
            return ConfirmDialog.Ask(this,
                $"[{name}]{GameUi.Josa(name, "을", "를")} 남겨두고 새 캐릭터를 만듭니다. 좋습니까?");
        }
    }

    /// <summary>
    /// <b>사운드테스트</b>(<c>0x0045FBCD</c>) — 번호를 적으면 그 소리를 틀고, 중단하면 소리를 끄고 나간다.
    /// 원본은 타이틀 차림표에 두는데 우리는 <b>헬퍼의 「도구」</b>에서 부른다.
    /// </summary>
    /// <remarks>
    /// 원본은 수 적기 창(<c>0x00481FE0(지금값, 0, 0x4D, 1, 1)</c>)을 되풀이해 띄우고 고른 번호를
    /// <c>0x004225A0</c> 에 넘긴다. 번호 0~27 은 CD 트랙, 28~77 은 WAVE 파트다
    /// (<see cref="Support.Local.Helpers.WaveBank.FirstSoundId"/>).
    /// </remarks>
    public void SoundTest()
    {
        int at = _soundTestAt;
        while (CountDialog.Set(this, "사운드테스트", "번호", "", at, SoundTestMax) is { } pick)
        {
            at = _soundTestAt = pick;
            if (pick < Support.Local.Helpers.WaveBank.FirstSoundId) _game.Bgm.Play(pick);
            else _game.Sfx?.Play(pick - Support.Local.Helpers.WaveBank.FirstSoundId);
        }

        _game.Bgm.Stop();   // 나갈 때 소리를 끈다(0x0045FC24 의 0x00422A40(-1, 3))
    }

    /// <summary>사운드테스트가 마지막으로 튼 번호(<c>0x005527B8</c>).</summary>
    private int _soundTestAt;

    /// <summary>사운드테스트에서 고를 수 있는 가장 큰 번호(<c>0x0045FBDC</c> 의 <c>0x4D</c>).</summary>
    private const int SoundTestMax = 0x4D;

    /// <summary>
    /// 타이틀의 메인메뉴 상자를 걷거나 도로 낸다.
    /// </summary>
    /// <remarks>
    /// 원본은 NEW GAME 을 고르면 메인메뉴를 지우고 그 자리에 고르는 창을 낸다. 우리 타이틀은
    /// 무늬 바탕 위에 상자를 얹은 것이라 <b>상자만 감춘다</b> — 바탕은 그대로 남는다.
    /// </remarks>
    private void HideTitleMenu(bool hide)
    {
        if (_titleMenuBox != null)
            _titleMenuBox.Visibility = hide ? Visibility.Hidden : Visibility.Visible;
    }

    /// <summary>타이틀의 메인메뉴 상자. NEW GAME 으로 들어갈 때 잠깐 걷는다.</summary>
    private FrameworkElement? _titleMenuBox;

    /// <summary>
    /// 도시 커맨드의 「지도를 본다 → 항해지도」 — 바다와 <b>같은</b> 모달 창을 띄운다.
    /// </summary>
    /// <remarks>
    /// 원본의 <c>0x0049333E</c> 가 <c>0x00416A00</c> 을 부른다. 본 지도의 배율은 안 건드린다.
    /// </remarks>
    /// <param name="owner">창의 주인. 도시 그림이다.</param>
    /// <param name="menu">잠깐 감출 커맨드 창. 닫으면 도로 낸다.</param>
    internal void ShowSeaChart(Window owner, Window? menu) =>
        WithMenuHidden(menu, () => SeaChartDialog.ShowWorld(owner, _host, _game.Player.Explored), holdNotes: true);

    /// <summary>
    /// 커맨드 창을 감춘 채 지도 창을 띄우고, 닫히면 그 창을 도로 낸다 — 원본은 지도를 닫으면
    /// 「지도를 본다」 메뉴를 다시 띄운다(<c>0x0042617F</c>).
    /// </summary>
    /// <param name="holdNotes">
    /// 겹쳐 보기 쪽지도 걷어 둘지 — 지도 창(640 폭)이 도시 그림보다 넓어 왼쪽 쪽지를 덮고 한 글자 폭만 남겨,
    /// 쪽지가 짜부라진 듯 보였다.
    /// </param>
    private static void WithMenuHidden(Window? menu, Action show, bool holdNotes = false)
    {
        GameWindow.TrySetVisibility(menu, Visibility.Hidden);
        using var notes = holdNotes ? OverlayNotes.Hold() : null;
        try { show(); }
        finally
        {
            // 판을 보는 사이 명령 창이 닫혔거나 닫히는 중이면 펴지 않는다.
            if (GameWindow.TrySetVisibility(menu, Visibility.Visible)) menu!.Activate();
        }
    }

    /// <summary>
    /// 게임을 그만두고 첫 화면으로 돌아간다. 자택의 "게임 종료" 가 부른다.
    /// </summary>
    /// <remarks>
    /// 창을 닫지는 않는다 — 원본도 첫 화면으로 되돌아갈 뿐이다. 그래서 D3D 자식 창도
    /// 멈추지 않고 그대로 둔다(<c>Content</c> 에서 빠지면 안 보인다). 다시 시작할 때
    /// <see cref="StartMap"/> 이 <c>_started</c> 를 보고 켜는 일을 건너뛴다.
    ///
    /// 도시 그림·명령 창은 이 창이 거느린 것들이라 모두 닫는다. 닫는 동안 목록이 바뀌므로
    /// 먼저 베껴 놓고 돈다.
    /// </remarks>
    public void ReturnToTitle()
    {
        if (_titleRoot == null || ReferenceEquals(_screen.Content, _titleRoot)) return;

        foreach (var child in OwnedWindows.OfType<Window>().ToList()) child.Close();

        _overlay.IsOpen = false;
        _statusTimer.Stop();
        _askedCity = -1;                 // 다시 들어가면 도시를 새로 묻게

        // 놀다 온 사이에 자동저장이 생겼을 수 있다 — CONTINUE 줄이 살아나게 다시 짓는다.
        _titleRoot = BuildTitleScreen();
        _screen.Content = _titleRoot;
        _game.Bgm.Play(BgmPlayer.TitleTrack);
        _status.Text = "";
        SyncHardTitle(false);   // 첫 화면은 어느 판도 아니다
    }

    /// <summary>
    /// 적어 둔 판을 도로 불러온다 — 자택·여관의 <b>기능 · 로드</b> 가 부른다.
    /// </summary>
    /// <remarks>
    /// 원본도 그 자리에서 곧바로 불러온다(<c>0x004A2830</c>). 도시 창이며 명령 창이
    /// 떠 있으므로 먼저 걷는다 — 불러온 판은 세이브에 적힌 자리에서 다시 시작한다.
    /// </remarks>
    /// <summary>
    /// 지금 떠 있는 함대 창. <b>V 글쇠</b>가 어느 창에서 눌리든 이것을 찾아 저장한다.
    /// </summary>
    /// <remarks>
    /// 시설 창·상자들은 저마다 딴 창이라 글쇠가 지도까지 올라오지 않는다. 그래서 창 쪽에서
    /// 이 자리를 찾아 부른다. 헬퍼 앱에서는 게임이 안 도니 늘 <c>null</c> 이다.
    /// </remarks>
    internal static WorldMapWindow? Current { get; private set; }

    /// <summary>제목 줄 — 하드코어 판이면 붉게 칠하고 가운데에 「Hard」를 띄운다(<see cref="SyncHardTitle"/>).</summary>
    private FrameworkElement? _titleBar;

    /// <summary>제목 줄의 하드코어 표시를 지금 판에 맞춘다 — 판을 시작 · 불러올 때와 첫 화면으로 돌아갈 때.</summary>
    private void SyncHardTitle(bool? on = null) => ChromeTitleBar.SetHard(_titleBar, on ?? _game.Player.Hardcore);

    /// <summary>지금 판 — 게임 오버 창이 하드코어 판인지 보고 랭킹에 올린다.</summary>
    internal Engine.Game CurrentGame => _game;

    /// <summary>
    /// V 글쇠로 저장한다 — 자택 「기능 → 저장」과 같은 차례다.
    /// </summary>
    /// <param name="owner">물음창을 얹을 창. 지금 손이 가 있는 창이다.</param>
    /// <remarks>
    /// 타이틀 화면에서는 적을 판이 없으므로 아무것도 안 한다.
    /// </remarks>
    /// <summary>하드코어 주인공이 저장 단축키를 눌렀을 때.</summary>
    public const string HardcoreNoQuickSave = "하드코어 모드에서는 단축키로 저장할 수 없습니다. 여관에서 저장해 주세요.";

    internal void SaveByKey(Window owner)
    {
        if (!_started || !ReferenceEquals(_screen.Content, _mapRoot)) return;
        // 하드코어는 원본처럼 시설에서만 적는다 — 단축키 저장은 죽기 직전에 적어 두고 되돌리는 길이 된다.
        if (_game.Player.Hardcore)
        {
            NoticeDialog.Show(owner, HardcoreNoQuickSave);
            return;
        }
        _game.Player.SetSeaCell(_host.SeaSpot);
        GameSystemMenu.Save(owner, _game);
    }

    /// <summary>
    /// 지도 창 자체에서 누른 V — 이 창은 <see cref="GameWindow"/> 가 아니라 글쇠를 따로 받는다.
    /// 해상에서도 저장이 된다.
    /// </summary>
    /// <summary>
    /// 단축키로 <b>발견물 지도</b>를 연다 — 어느 창에서 눌러도 여기로 온다.
    /// </summary>
    /// <remarks>지도가 떠 있을 때만 연다. 이미 딴 창이 떠 있으면 그 위에 얹힌다.</remarks>
    internal void MapByKey()
    {
        if (!ReferenceEquals(_screen.Content, _mapRoot)) return;
        if (!GameSettings.ShowDiscoveryMapMenu) return;   // 모드에서 꺼 두면 글쇠도 안 먹는다
        ShowDiscoveryMap();
    }

    /// <summary>
    /// 단축키로 <b>세계지도</b> 창을 연다 — 어느 창에서 눌러도 여기로 온다. 모달이 아니라 게임을 안 세운다.
    /// 이미 떠 있으면 앞으로 내고, 세계지도 창 안에서 또 누르면 닫힌다(<see cref="LiveMapWindow"/>).
    /// </summary>
    internal void LiveMapByKey(Window owner)
    {
        if (!_started) return;
        if (!GameSettings.ShowLiveMapMenu)
        {
            NoticeDialog.Show(owner, "모드 「세계지도」를 켜면 쓸 수 있습니다.");
            return;
        }
        ShowLiveMap();
    }

    /// <summary>
    /// 단축키로 <b>모드</b> 창을 연다 — 어느 창에서 눌러도 여기로 온다. 이미 떠 있으면 또 열지 않는다.
    /// </summary>
    internal void ModByKey()
    {
        if (!_started || !ReferenceEquals(_screen.Content, _mapRoot)) return;
        ShowModDialog();
    }

    /// <summary>모드 「수에즈 운하」 · 「파나마 운하」를 켜고 끈 것을 지도에 곧바로 들인다.</summary>
    internal void RefreshCanals() => _host.RefreshCanals();

    /// <summary>녹화용 거울 — 켜 둔 동안 도시 화면을 이 창 안에 비춘다.</summary>
    private readonly CaptureMirror _captureMirror;

    /// <summary>모드 창이 떠 있는지 — 모드 창 안에서 M 을 또 눌러 겹쳐 뜨지 않게.</summary>
    private bool _modOpen;

    /// <summary>
    /// 단축키로 <b>소지품 정보</b>를 연다 — 바다·뭍·도시 어디서든, 지금 손이 가 있는 창 위에 뜬다.
    /// 이미 떠 있으면(그 창 안에서 또 누르면) 또 열지 않는다.
    /// </summary>
    internal void ItemsByKey(Window owner)
    {
        if (!_started || _itemsOpen) return;
        _itemsOpen = true;
        try
        {
            BelongingsDialog.Show(owner, _game.Player, _game.Items, _game.ItemText, _game.ItemPictures,
                                  GameInfo.DiscoveryNames(_game), _game);
        }
        finally { _itemsOpen = false; }
    }

    /// <summary>소지품 창이 떠 있는지 — 그 창 안에서 R 을 또 눌러 겹쳐 뜨지 않게.</summary>
    private bool _itemsOpen;

    /// <summary>
    /// 단축키로 <b>힌트 정보</b>(취득 힌트 일람)를 연다 — 커맨드 「힌트정보」와 같은 창이다. 어디서든 지금 창 위에 뜨고,
    /// 이미 떠 있으면 또 열지 않는다.
    /// </summary>
    internal void HintsByKey(Window owner)
    {
        if (!_started || _hintsOpen) return;
        _hintsOpen = true;
        try { ShowHints(owner); }
        finally { _hintsOpen = false; }
    }

    /// <summary>힌트 창이 떠 있는지 — 그 창 안에서 H 를 또 눌러 겹쳐 뜨지 않게.</summary>
    private bool _hintsOpen;

    /// <summary>
    /// 단축키로 <b>인물정보</b>를 연다 — 커맨드 「인물정보」와 같은 판이다. 어디서든 지금 창 위에 뜨고,
    /// 이미 떠 있으면 또 열지 않는다.
    /// </summary>
    internal void PersonByKey(Window owner)
    {
        if (!_started || _personOpen) return;
        _personOpen = true;
        try { PersonInfoMenu.ShowByKey(owner, _game); }
        finally { _personOpen = false; }
    }

    /// <summary>단축키로 <b>플레이어 정보</b> — 제독 본인의 인물정보 창을 고르기 없이 곧바로 연다(요청).</summary>
    internal void PlayerByKey(Window owner)
    {
        if (!_started || _personOpen) return;
        _personOpen = true;
        try { PersonInfoDialog.Show(owner, _game.Player, _game.Directory, _game); }
        finally { _personOpen = false; }
    }

    /// <summary>인물정보가 떠 있는지 — 그 창 안에서 X 를 또 눌러 겹쳐 뜨지 않게.</summary>
    private bool _personOpen;

    /// <summary>
    /// 단축키로 <b>후원자 정보</b>(스폰서 일람)를 연다 — 도시 커맨드 「후원자 정보」와 같은 창이다. 어디서든 지금 창 위에
    /// 뜨고, 이미 떠 있으면 또 열지 않는다.
    /// </summary>
    internal void PatronsByKey(Window owner)
    {
        if (!_started || _patronsOpen) return;
        _patronsOpen = true;
        try { ShowPatrons(owner); }
        finally { _patronsOpen = false; }
    }

    /// <summary>후원자 정보가 떠 있는지 — 그 창 안에서 P 를 또 눌러 겹쳐 뜨지 않게.</summary>
    private bool _patronsOpen;

    /// <summary>
    /// 단축키로 <b>매입 정보</b>를 연다 — 함대정보 「짐」 판에서 교역품을 누를 때의 그 창(모드 「적하 시세 순위」)이다.
    /// 첫 짐으로 열고, 여럿이면 창 위 교역품 단추로 바꿔 본다.
    /// </summary>
    internal void CargoByKey(Window owner)
    {
        if (!_started || _cargoOpen) return;
        if (!GameSettings.CargoPriceRank)
        {
            NoticeDialog.Show(owner, "모드 「적하 시세 순위」를 켜면 쓸 수 있습니다.");
            return;
        }
        _cargoOpen = true;
        try
        {
            if (_game.Player.CargoHold.Count == 0)
            {
                NoticeDialog.Show(owner, "실은 교역품이 없습니다.");
                return;
            }
            CargoRankDialog.Show(owner, _game, 0, c => GoodsInfoDialog.Show(owner, _game, c.Kind, c.Shelf), ShowCityPrices);
        }
        finally { _cargoOpen = false; }
    }

    /// <summary>
    /// 단축키로 <b>계약 진행</b> 창을 연다(모드 「계약 진행 보기」, 요청) — 바다 · 육지 · 도시 어디서든 지금 창 위에 뜬다.
    /// 떠 있을 때 또 누르면 닫는다.
    /// </summary>
    internal void QuestByKey(Window owner)
    {
        if (!_started) return;
        if (_questWindow is { } open) { GameWindow.TryClose(open); return; }
        if (!GameSettings.ShowQuestHelper)
        {
            NoticeDialog.Show(owner, "모드 「계약 진행 보기」를 켜면 쓸 수 있습니다.");
            return;
        }
        _questWindow = new QuestHelperDialog(_game) { Owner = owner };
        try { _questWindow.ShowDialog(); }
        finally { _questWindow = null; }
    }

    private QuestHelperDialog? _questWindow;

    /// <summary>매입 정보가 떠 있는지 — 그 창 안에서 T 를 또 눌러 겹쳐 뜨지 않게.</summary>
    private bool _cargoOpen;

    /// <summary>스폰서 일람 — 아는 후원자와 권력 · 친밀도. 도시 창이 없는 바다 · 뭍에서도 같은 창을 낸다.</summary>
    private void ShowPatrons(Window owner) =>
        new PatronMenu(owner, _game, "", CommandMenu, CommandMenu, 0, 0, -1).ShowPatrons(owner);

    /// <summary>지금 내 자리(지도 칸) — 도시 안이면 그 도시, 아니면 배나 일행이 선 칸. 모르면 null.</summary>
    internal (double X, double Y)? HereCell =>
        _cityView != null && GameMapCoords.TryCityCell(_game.Player.CityId, out double x, out double y) ? (x, y)
        : _host.ShipCell is { } at ? (at.X, at.Y) : null;

    /// <summary>화면 밖 시험(<c>CDS_DIALOG=hints:&lt;번호&gt;[,…]</c>) — 그 힌트들을 쥐고 취득 힌트 일람을 띄운다. 닫힐 때까지 돌아오지 않는다.</summary>
    internal void HintsForTest(IReadOnlyList<int> ids)
    {
        foreach (int id in ids) _game.Player.GainHint(id);
        foreach (int id in ids)
            if (_game.Hints?.Find(id) is { } hint)
                Testing.OffscreenHarness.Log($"힌트 {hint.Name} 등급 {hint.Grade} — 후원자 {string.Join(", ", Engine.Town.PatronFinder.For(_game, hint, HereCell).Select(s => $"{s.Name}({_game.CityName(s.City)})"))}");
        HintBrowserDialog.Show(this, _game, ids);
    }

    /// <summary>화면 밖 시험(<c>CDS_DIALOG=patroninfo:&lt;이름&gt;</c>) — 그 후원자의 정보 창. 닫힐 때까지 돌아오지 않는다.</summary>
    internal void PatronInfoForTest(string name) =>
        new PatronMenu(this, _game, "", CommandMenu, CommandMenu, 0, 0, -1).ShowInfoForTest(this, name);

    /// <summary>햄버거 「릴리즈 노트」 — 가장 새 두 판의 노트를 다시 띄운다.</summary>
    /// <summary>
    /// 더해 넣은 발견물의 출처 — 설명 · 힌트 · 대사는 위키백과 문서(CC BY-SA 4.0)를 바탕으로 썼고, 그림은
    /// 위키미디어 공용의 퍼블릭 도메인 그림을 발견물 그림처럼 바꾼 것이다(<c>asset/dstill/README.md</c>).
    /// </summary>
    private const string ExtraCredits =
        "원본에 없던 발견물의 글과 그림은 아래에서 가져왔습니다.\n" +
        "\n" +
        "■ 돌묵상어\n" +
        "  글: 위키백과 「돌묵상어」\n" +
        "      ko.wikipedia.org/wiki/돌묵상어 (CC BY-SA 4.0)\n" +
        "  그림: Greg Skomal / NOAA Fisheries Service\n" +
        "      위키미디어 공용, 퍼블릭 도메인\n" +
        "\n" +
        "■ 여우원숭이\n" +
        "  글: 위키백과 「호랑꼬리여우원숭이」\n" +
        "      ko.wikipedia.org/wiki/호랑꼬리여우원숭이 (CC BY-SA 4.0)\n" +
        "  그림: Charles d'Orbigny, Dictionnaire universel\n" +
        "      d'histoire naturelle (1849) 도판\n" +
        "      위키미디어 공용, 퍼블릭 도메인";

    private void ShowBugReport()
    {
        bool title = ReferenceEquals(_screen.Content, _titleRoot);
        bool inCity = !title && _host.SeaBlocked;
        var player = _game.Player;
        var context = BugReport.Context(
            title ? "타이틀" : inCity ? "도시" : _host.IsOnLand ? "육지" : "바다",
            inCity ? _game.CityName(player.CityId) : null,
            title ? null : player.Date.ToString("yyyy-MM-dd"),
            title ? null : _game.Nations?.Find(player.Nation)?.Name,
            title ? null : player.FlagshipHull?.Hull.Name);
        if (!title) context["mapState"] = _beforeMenu;
        // 육상전 부대배치 — 마지막에 지은 것과 지금 열면 지어질 것(버그 리포트 #110 · #129: 가끔 부관 기능이 빠진다)
        if (!title) context["land"] = new Dictionary<string, string>
        {
            ["last"] = Engine.Land.LandRoster.LastBuilt,
            ["now"] = Engine.Land.LandRoster.DescribeNow(player),
            ["recent"] = string.Join("\n", Engine.Land.LandRoster.Recent),   // 최근 몇 벌 — 안 된 판이 보이게(버그 리포트 #146)
        };
        context["keys"] = GameWindow.RecentKeys();   // 단축키가 안 먹는 까닭(버그 리포트 #78)
        if (BugReportDialog.Ask(this, BugReport.Summary(context), text => BugReport.Submit(text, context)) is not { } result) return;
        NoticeDialog.Show(this, result switch
        {
            BugReport.Result.Sent => "보냈습니다. 고맙습니다.",
            BugReport.Result.Later => "지금은 보내지 못했습니다. 다음에 게임을 켤 때 다시 보냅니다.",
            _ => "개발 빌드에서는 보내지 않습니다.",
        }, "버그 리포트");
    }

    // 역대 판 목록 · 판별 보기 · 낱말 찾기(버그 리포트 #7) — 예전에는 최근 두 판만 알림창으로 띄웠다.
    private void ShowReleaseNotes() => ReleaseNotesDialog.Show(this);

    private void OnMapKey(object sender, KeyEventArgs e)
    {
        // ESC — 떠 있는 커맨드·도시정보 창을 접는다. 창이 제 글쇠를 받는 것은 그 창에
        // <b>초점이 있을 때뿐</b>인데, 상자를 닫고 나면 초점이 지도 창으로 돌아와 있어
        // 그때부터 ESC 가 안 먹었다(피드백 fb-ui-15).
        if (e.Key == Key.Escape && !e.Handled)
        {
            if (CommandMenu.IsOpen) { CommandMenu.Close(); e.Handled = true; return; }
            if (InfoMenu.IsOpen) { InfoMenu.Close(); e.Handled = true; return; }
        }

        // 빠른 메뉴(모드) — 조합 글쇠라 아래 「조합 없음」 거름보다 먼저 본다. 기본 Ctrl+1(요청).
        if (!e.Handled && GameSettings.SeaQuickMenu && ReferenceEquals(_screen.Content, _mapRoot)
            && GameSettings.ComboMatches(GameSettings.QuickKey, e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers))
        {
            e.Handled = true;
            QuickMenuByKey();
            return;
        }

        if (e.Handled || Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.OriginalSource is System.Windows.Controls.Primitives.TextBoxBase) return;
        if (!ReferenceEquals(_screen.Content, _mapRoot)) return;

        // <b>이 창은 GameWindow 가 아니다</b> — 공용 글쇠 손(GameWindow 의 클래스 손)이
        // 여기까지 오지 않는다. 그래서 지도 창에서는 이 자리에서 같은 글쇠를 받는다.
        // 예전에는 지도 글쇠가 <b>창이 하나 떠 있을 때만</b> 먹어, 커맨드를 열고 눌러야 했다.
        // 숫자판 조타(0x0048B02C) — 1~9 가 뱃머리를 곧장 세우고, 5 는 멈춤을 토글하며
        // 0 은 커맨드 창을 연다. 뭍에서도 같은 글쇠다.
        if (NumpadWay(e.Key) is { } pad)
        {
            e.Handled = true;
            StopNav();
            if (pad < 0) _host.ToggleAnchor();          // 「5」
            else _host.SteerTo(pad);
            return;
        }
        if (e.Key is Key.D0 or Key.NumPad0)
        {
            e.Handled = true;
            ShowCommandMenu(this, new Point(ActualWidth / 2, ActualHeight / 2));
            return;
        }

        if (e.Key == KeyOf(GameSettings.MapKey, Key.D))
        {
            e.Handled = true;
            if (GameSettings.ShowDiscoveryMapMenu) Hold(ShowDiscoveryMap);
            return;
        }

        if (e.Key == KeyOf(GameSettings.LiveMapKey, Key.G))
        {
            e.Handled = true;
            LiveMapByKey(this);
            return;
        }

        if (e.Key == KeyOf(GameSettings.ModKey, Key.M))
        {
            e.Handled = true;
            if (_started && !_modOpen) Hold(ModByKey);
            return;
        }

        if (e.Key == KeyOf(GameSettings.NavKey, Key.R))
        {
            e.Handled = true;
            NavByKey();
            return;
        }

        if (e.Key == KeyOf(GameSettings.ItemsKey, Key.I))
        {
            e.Handled = true;
            if (_started && !_itemsOpen) Hold(() => ItemsByKey(this));
            return;
        }

        if (e.Key == KeyOf(GameSettings.HintsKey, Key.H))
        {
            e.Handled = true;
            if (_started && !_hintsOpen) Hold(() => HintsByKey(this));
            return;
        }

        if (e.Key == KeyOf(GameSettings.PersonKey, Key.X))
        {
            e.Handled = true;
            if (_started && !_personOpen) Hold(() => PersonByKey(this));
            return;
        }

        if (e.Key == KeyOf(GameSettings.PlayerKey, Key.C))
        {
            e.Handled = true;
            if (_started && !_personOpen) Hold(() => PlayerByKey(this));
            return;
        }

        if (e.Key == KeyOf(GameSettings.PatronKey, Key.P))
        {
            e.Handled = true;
            if (_started && !_patronsOpen) Hold(() => PatronsByKey(this));
            return;
        }

        if (e.Key == KeyOf(GameSettings.CargoKey, Key.T))
        {
            e.Handled = true;
            if (_started && !_cargoOpen) Hold(() => CargoByKey(this));
            return;
        }

        if (e.Key == KeyOf(GameSettings.QuestKey, Key.Q))
        {
            e.Handled = true;
            if (_questWindow != null) QuestByKey(this);
            else if (_started) Hold(() => QuestByKey(this));
            return;
        }

        if (e.Key != KeyOf(GameSettings.SaveKey, Key.V)) return;

        e.Handled = true;
        Hold(() => SaveByKey(this));
    }

    /// <summary>
    /// 항해 글쇠 — 단축키 창 「항해」 탭에서 고른 글쇠로 뱃머리를 세운다(<see cref="GameSettings.SailActions"/>).
    /// 원본에는 숫자판 조타뿐이라, 숫자판 없는 자판을 위해 얹은 것이다.
    /// </summary>
    /// <remarks>
    /// 동서남북 글쇠는 <b>둘을 함께 누르면 대각선</b>이다 — 누른 순간 넷 가운데 눌려 있는 것을 모아 방위를 낸다.
    /// </remarks>
    private void OnSailKey(object sender, KeyEventArgs e)
    {
        if (e.Handled || Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.OriginalSource is System.Windows.Controls.Primitives.TextBoxBase) return;
        if (!ReferenceEquals(_screen.Content, _mapRoot)) return;

        string name = e.Key.ToString();
        string? id = null;
        foreach (var (action, _, _) in GameSettings.SailActions)
            if (string.Equals(GameSettings.SailKey(action), name, StringComparison.OrdinalIgnoreCase)) { id = action; break; }
        if (id == null) return;

        e.Handled = true;
        switch (id)
        {
            case "Anchor":
                if (!e.IsRepeat) { StopNav(); _host.ToggleAnchor(); }
                return;
            case "Command":
                if (!e.IsRepeat) ShowCommandMenu(this, new Point(ActualWidth / 2, ActualHeight / 2));
                return;
        }

        bool Held(string action) =>
            action == id || (KeyOf(GameSettings.SailKey(action), Key.None) is var key && key != Key.None && Keyboard.IsKeyDown(key));

        int dx = 0, dy = 0;
        if (id is "Up" or "Down" or "Left" or "Right")
        {
            dx = (Held("Right") ? 1 : 0) - (Held("Left") ? 1 : 0);
            dy = (Held("Down") ? 1 : 0) - (Held("Up") ? 1 : 0);
        }
        // 맞선 둘이 함께 눌렸으면(또는 대각선 글쇠면) 방금 누른 것만 본다.
        if (dx == 0 && dy == 0)
        {
            dx = id.Contains("Right") ? 1 : id.Contains("Left") ? -1 : 0;
            dy = id.Contains("Down") ? 1 : id.Contains("Up") ? -1 : 0;
        }

        StopNav();
        // 16방위 — 북 0 에서 서쪽으로 돈다(숫자판 8 → 0, 4 → 4, 2 → 8, 6 → 12).
        _host.SteerTo((dx, dy) switch
        {
            (0, -1) => 0, (-1, -1) => 2, (-1, 0) => 4, (-1, 1) => 6,
            (0, 1) => 8, (1, 1) => 10, (1, 0) => 12, _ => 14,
        });
    }

    /// <summary>
    /// 숫자판 조타 표(<c>0x005696EC</c> 의 글쇠 <c>'1'</c>~<c>'9'</c> 칸) — 16방위 값이다.
    /// <c>'5'</c> 는 −1 로 내어 멈춤 토글을 뜻한다. 숫자 글쇠가 아니면 null.
    /// </summary>
    private static int? NumpadWay(Key key) => key switch
    {
        Key.D1 or Key.NumPad1 => 6,
        Key.D2 or Key.NumPad2 => 8,
        Key.D3 or Key.NumPad3 => 10,
        Key.D4 or Key.NumPad4 => 4,
        Key.D5 or Key.NumPad5 => -1,
        Key.D6 or Key.NumPad6 => 12,
        Key.D7 or Key.NumPad7 => 2,
        Key.D8 or Key.NumPad8 => 0,
        Key.D9 or Key.NumPad9 => 14,
        _ => null,
    };

    /// <summary>글쇠 이름을 글쇠로. 비었거나 모르는 이름이면 기본값이다.</summary>
    private static Key KeyOf(string name, Key fallback) =>
        !string.IsNullOrWhiteSpace(name) && Enum.TryParse(name, ignoreCase: true, out Key key)
            ? key
            : fallback;

    /// <summary>
    /// 커맨드 창 줄에서 띄운 창이 떠 있는 동안 배를 세운다. 커맨드 창의 닫힘 알림은 한 박자 늦게 와(창 안 돌림 사이)
    /// 멈춤을 풀어 버리므로 <see cref="_asking"/> 으로 막아 두고, 창이 닫히면 풀어 준다.
    /// </summary>
    private void HoldAfterCommand(Action show)
    {
        bool asking = _asking;
        _asking = true;
        _host.Paused = true;
        try { show(); }
        finally
        {
            _asking = asking;
            if (!_asking && !_host.SeaBlocked && !CommandMenu.IsOpen) _host.Paused = false;
        }
    }

    /// <summary>
    /// 왼쪽 위 메뉴(설정 · 릴리즈 노트 · 버그 리포트 · 모드 · 개발 따위)와 그 옆 도시락 단추가 띄운 창이 떠 있는 동안 배 · 말을 세운다.
    /// </summary>
    /// <remarks>
    /// 원본은 창이 뜨면 항해 고리째로 선다. 이 메뉴는 원본에 없는 것이라 그동안 아무것도 안 세워, 버그 리포트를 쓰는
    /// 사이에도 말이 걸어가 로제타석 자리를 밟았다(버그 리포트 #24 · #25). 대본은 그 창 위에서 돌았고 그림(00 0C — 아무
    /// 글쇠에 닫힌다)과 「로제타석을 손에 넣었다！」 상자는 치던 글자에 곧바로 닫혀, 발견만 조용히 적혔다.
    /// 멈춤을 걸어 두면 자리 판정 · 날 눈금 · 조우가 모두 쉰다(<see cref="CheckDiscovery"/> · <see cref="PassTime"/>).
    /// </remarks>
    private Action MenuItem(Action show) => () =>
    {
        // 도시 안(SeaBlocked)에서 열 수도 있어 멈춤은 연 때의 값으로 되돌린다 — 커맨드 창 것(HoldAfterCommand)처럼 풀어 버리지 않는다.
        bool asking = _asking, paused = _host.Paused, blocked = _host.SeaBlocked;
        // 버그 리포트에 실을 「메뉴를 열기 전」 상태 — 겹쳐 열면 바깥 것만 적는다(버그 리포트 창도 이 길로 열린다).
        if (_menuDepth++ == 0) _beforeMenu = MapState();
        _asking = true;
        _host.Paused = true;
        try { show(); }
        finally
        {
            _menuDepth--;
            // 여급 수첩 · 인물 이동 같은 창은 도시 화면을 막지 않아, 띄워 둔 채 출항할 수 있다. 그러면 출항이 멈춤을 풀었는데
            // 창을 닫을 때 도시에서 연 값(멈춤)으로 되돌려 바다에서 배가 영영 섰다(버그 리포트 #36). 그동안 누가 멈춤을 풀었거나
            // 도시 안팎이 바뀌었으면 지금 값을 그대로 둔다.
            //
            // 「묻는 중」도 같다 — 도시 안에서는 도시 창이 닫힐 때까지 참이라(CheckPort · EnterCity) 연 값이 참이다. 창을 띄운 채
            // 성문으로 나선 뒤 닫으면 그 참이 되살아나, 뭍에서 도시 · 배에 다가가도 묻지 않고 날도 안 가다가 커맨드 창을 한 번
            // 열면(닫힐 때 「묻는 중」이면 멈춤을 안 푼다) 말이 영영 섰다(버그 리포트 #44). 도시 안팎이 바뀌었으면 도시 창
            // 쪽이 정한 지금 값을 둔다.
            bool sameSide = _host.SeaBlocked == blocked;
            if (sameSide) _asking = asking;
            if (_host.Paused && sameSide) _host.Paused = paused;
        }
    };

    /// <summary>창이 떠 있는 동안 배를 세운다 — 묻는 사이에 흘러가지 않게.</summary>
    private void Hold(Action show)
    {
        bool paused = _host.Paused, blocked = _host.SeaBlocked;
        _host.Paused = true;
        try { show(); }
        finally
        {
            // 도시에서 연 창을 띄운 채 출항하면 출항이 멈춤을 풀었는데, 창이 닫히며 도시에서 연 값(멈춤)을 되살려
            // 바다에서 배가 영영 섰다(버그 리포트 #153 — MenuItem 의 #36 과 같은 까닭). 도시 안팎이 바뀌었으면 지금 값을 둔다.
            if (_host.SeaBlocked == blocked) _host.Paused = paused;
        }
    }

    /// <param name="path">열 세이브 칸. 안 주면 가장 새로 적은 것(<see cref="GameSave.Path"/>)이다.</param>
    public void LoadGame(string? path = null)
    {
        foreach (var child in OwnedWindows.OfType<Window>().ToList()) child.Close();
        _overlay.IsOpen = false;
        _askedCity = -1;
        StartMap(fresh: false, path: path);
    }

    /// <summary>
    /// 손으로 적은 세이브 칸을 새것부터 늘어놓고 하나를 고르게 한다 — 첫 화면의 <b>LOAD GAME</b> 과 게임 안의 「로드」다.
    /// </summary>
    /// <returns>고른 칸의 파일 자리. 그만두었으면 null.</returns>
    internal string? PickManualSave(Window owner) =>
        PickSave(owner, GameSave.ManualSaves(), "게임 로드", "저장한 데이터가 없습니다");

    /// <summary>
    /// 자동저장 칸을 새것부터 늘어놓고 하나를 고르게 한다 — 첫 화면의 <b>CONTINUE</b> 다.
    /// </summary>
    /// <remarks>
    /// 원본에 없는 창이다. 줄마다 캐릭터 이름 · 도시 · 저장한 시각 · 찾은 발견물 수를 적는다.
    /// 칸은 <see cref="GameSave.AutoSlots"/> 개까지 들고 있다.
    /// </remarks>
    /// <returns>고른 칸의 파일 자리. 그만두었으면 null.</returns>
    private string? PickAutoSave() =>
        PickSave(this, GameSave.AutoSaves(), "자동저장 불러오기", "자동저장한 데이터가 없습니다");

    /// <summary>세이브 칸 목록 — 줄마다 캐릭터 이름 · 도시 · 게임 날짜 · 저장한 시각 · 찾은 발견물 수.</summary>
    /// <remarks>게임 날짜는 그 세이브의 게임 안 연월일이다 — 어느 칸이 몇 년 몇 월인지 알아야 고를 수 있다(요청).</remarks>
    private static string? PickSave(Window owner, List<GameSave.AutoSlot> slots, string caption, string whenEmpty)
    {
        static string Row(string name, string city, string day, string at, string found) =>
            GameUi.Pad(name, 28) + GameUi.Pad(city, 12) + GameUi.Pad(day, 18) + GameUi.Pad(at, 18) + Lang.T(found);
        // 달 · 날이 한 자리면 앞을 한 칸 띄워 줄끼리 「월 · 일」 자리를 맞춘다(요청) — 「1506년  1월  9일」.
        static string Day(GameSave.Data d) => d.Date == default ? "-" : Lang.T($"{d.Date.Year}년 {d.Date.Month,2}월 {d.Date.Day,2}일");

        // 파일은 있는데 하나도 못 읽었으면 「없습니다」만 띄우지 않고 까닭을 함께 보인다 — 예전에는 못 읽은 칸이 말없이 빠져
        // 「로딩이 아예 안 된다」(버그 리포트 #26)를 가를 길이 없었다.
        if (slots.Count == 0)
        {
            var unreadable = GameSave.LoadErrorLines();
            GameSave.LastLoadOutcome = unreadable.Count > 0 ? $"{caption}: 목록 비었음 — 못 읽은 것 {unreadable.Count}개" : $"{caption}: 목록 비었음";
            if (unreadable.Count > 0)
            {
                NoticeDialog.Show(owner, $"{Lang.T(whenEmpty)}\n\n{Lang.T("세이브 파일을 읽지 못했습니다")} ({unreadable.Count})\n"
                                         + string.Join("\n", unreadable.Take(5)));
                return null;
            }
        }

        var rows = slots.Select(s =>
        {
            var d = s.Save;
            string name = !string.IsNullOrEmpty(d.Name) ? d.Name
                        : $"{d.Given} {d.Family}".Trim() is { Length: > 0 } full ? full : "이름 없는 제독";
            if (d.Hardcore == true) name += "(H)";   // 하드코어 주인공 — 게임 오버가 되면 이 세이브가 지워진다
            if (GameSave.IsSuspendFile(s.File)) name += Lang.T("(중단)");   // 게임 중단으로 적은 것 — 열면 지워진다
            if (GameSave.SlotOf(s.File) is > 0 and var no) name = $"[{no}] {name}";   // 고른 칸(모드 「세이브 칸 고르기」)
            string city = GameSave.PlaceOf(d);
            return Row(name, city, Day(d), $"{d.SavedAt:yyyy-MM-dd HH:mm}", $"{d.Discoveries?.Count ?? 0,3}개");
        }).ToList();

        // 모드 폰트 「게임 로드 창」 — 리디바탕 표로 칸을 나눠 그린다(고정폭 빈칸 맞추기가 아니라).
        if (GameSettings.RidiLoadList)
        {
            if (slots.Count == 0) { NoticeDialog.Show(owner, whenEmpty); return null; }
            var table = slots.Select(s =>
            {
                var d = s.Save;
                string who = !string.IsNullOrEmpty(d.Name) ? d.Name
                           : $"{d.Given} {d.Family}".Trim() is { Length: > 0 } whole ? whole : "이름 없는 제독";
                if (d.Hardcore == true) who += "(H)";
                if (GameSave.IsSuspendFile(s.File)) who += Lang.T("(중단)");
                if (GameSave.SlotOf(s.File) is > 0 and var no) who = $"[{no}] {who}";
                return new[]
                {
                    who, GameSave.PlaceOf(d), Day(d),
                    $"{d.SavedAt:yyyy-MM-dd HH:mm}", $"{d.Discoveries?.Count ?? 0}개",
                };
            }).ToList();
            int pick = SaveListDialog.Pick(owner, caption, ["캐릭터", "위치", "날짜", "저장한 시각", "발견물"], table);
            if (pick < 0 || pick >= slots.Count) GameSave.LastLoadOutcome = $"{caption}: 고르지 않고 닫음({slots.Count}칸)";
            return pick >= 0 && pick < slots.Count ? slots[pick].File : null;
        }

        int at = ListPickDialog.Pick(owner, rows, caption, whenEmpty,
                                     header: Row("캐릭터", "위치", "날짜", "저장한 시각", "발견물"),
                                     // 「바르톨로메우 · 벨라스케스」처럼 긴 이름에 도시·게임 날짜·시각·발견물까지 한 줄에 들게 넓힌다.
                                     listWidth: 740,
                                     // 맨 위(가장 새것)를 골라 둔다 — 결정만 누르면 곧바로 불러온다.
                                     preselect: 0);
        if (slots.Count > 0 && (at < 0 || at >= slots.Count)) GameSave.LastLoadOutcome = $"{caption}: 고르지 않고 닫음({slots.Count}칸)";
        return at >= 0 && at < slots.Count ? slots[at].File : null;
    }

    /// <summary>
    /// 세이브의 도시 이름 — 도시는 <b>번호</b>로 되살리므로 이름도 지금 표에서 다시 뽑는다.
    /// 표에 없으면(번호로 물러서면) 적어 둔 이름을 쓴다. 표의 이름을 EXE 에 맞춰 고친 18곳을
    /// 옛 세이브에서 열어도 옛 이름이 뜨지 않게 한다.
    /// </summary>
    private string SavedCityName(GameSave.Data saved)
    {
        if (saved.CityId < 0) return saved.CityName;
        string name = _game.CityName(saved.CityId);
        return name.Length == 0 || name == $"도시 {saved.CityId}" ? saved.CityName : name;
    }

    /// <param name="path">
    /// 열 세이브 파일. 안 주면 손으로 적은 세이브(<see cref="GameSave.Path"/>)다 — 첫 화면의
    /// <b>CONTINUE</b> 가 고른 자동저장 칸을 준다.
    /// </param>
    private void StartMap(bool fresh, string? path = null)
    {
        _barReady = false;
        if (_gameBar != null) _gameBar.Visibility = Visibility.Collapsed;

        // 불러올 것이 없으면 타이틀에 그대로 머문다 — 화면부터 갈아 끼우면 되돌리기 번거롭다.
        GameSave.Data? saved = null;
        if (!fresh)
        {
            saved = GameSave.Load(path);
            string file = System.IO.Path.GetFileName(string.IsNullOrEmpty(path) ? GameSave.Path : path);
            if (saved == null)
            {
                // 못 읽은 까닭이 있으면 함께 보인다 — 「기록이 없다」만으로는 파일이 없는지 깨졌는지 알 수 없다(버그 리포트 #26).
                string? why = GameSave.LoadError(path);
                GameSave.LastLoadOutcome = why == null ? $"기록 없음 {file}" : $"못 읽음 {file} — {why}";
                NoticeDialog.Show(this, why == null ? "적어 둔 기록이 없다." : $"{Lang.T("적어 둔 기록을 읽지 못했다.")}\n{file}\n{why}");
                return;
            }
            // 다른 커스텀 팩(또는 팩 없이)으로 시작한 세이브면 묻는다 — 표 값이 달라 그대로 이어지지 않을 수 있다.
            if (CustomPacks.MismatchQuestion(saved.Pack, saved.PackPrint) is { } question
                && !ConfirmDialog.Ask(this, question, "커스텀 팩"))
            {
                GameSave.LastLoadOutcome = $"팩 물음에서 아니오 {file} (세이브 팩 [{saved.Pack}] · 지금 팩 [{CustomPacks.Active}])";
                return;
            }
            GameSave.LastLoadOutcome = $"여는 중 {file}";
        }

        _screen.Content = _mapRoot;

        if (string.IsNullOrEmpty(_game.Directory))
        {
            _status.Text = "세이브 파일 경로가 없습니다 — 먼저 세이브를 열어 주세요";
            return;
        }

        // 타이틀을 지을 때 게임 폴더를 몰랐을 수 있다. 여기서 한 번 더 챙긴다.
        LoadSprites();

        if (!_started)
        {
            // 바람 표는 달에 따라 갈린다. 지도가 날짜를 들고 있지 않으니 물어보게 해 둔다.
            _host.MonthOf = () => _game.Player.Date.Month;
            // 배가 얼마나 빨리 가는지는 함대와 돛 효율표가 정한다 — 지도는 그 둘을 모른다.
            _host.FleetSpeed = (dir, speed, heading, onLand) =>
            {
                int s = Sailing.SpeedOf(_game.Player, _game.Sails, dir, speed, heading, onLand);
                // 작위 패시브 「육상 이동」 — 뭍에서 걷는 빠르기가 그 % 빨라진다.
                if (onLand) return s * (100 + Engine.Town.Nobility.Sum(_game.Player, Engine.Town.PassiveEffect.LandSpeed)) / 100;
                // 작위 패시브 「항해 속도」 — 바다에서 그 노트만큼 빨라진다. 속도 값을 노트로 바꾸는 셈(KnotsOf)의 거꾸로다.
                return s + SpeedPerKnot * Engine.Town.Nobility.Sum(_game.Player, Engine.Town.PassiveEffect.SeaSpeed);
            };
            // 뱃머리가 도는 빠르기도 기함 종류가 정한다(0x00569FC0) — 큰 배일수록 굼뜨다.
            _host.TurnRateOf = () => Sailing.TurnRateOf(_game.Player.FlagshipHull?.Hull);
            // 날짜변경선을 넘을 때마다 바퀴 수를 센다(0x0047D11B) — 세계일주 장면이 쓴다.
            _host.Lapped = laps => _game.Player.Laps += laps;
            // 지도와 고해상도 표를 짓는 데 몇 초가 걸린다 — 멈춘 듯 보이지 않게 깜빡이는 준비 쪽지를 띄운다.
            var loading = LoadingDialog.Open(this, "지도를 읽는 중...");
            try
            {
                bool up;
                try { up = _host.Start(_game.Directory); }
                catch (Exception ex)
                {
                    // 그래픽 장치를 못 열면 지도가 흰 화면으로 선다 — 까닭을 알리고 통계에 남긴다.
                    PlayStats.Error(ex);
                    loading.Close();
                    _status.Text = $"지도를 열지 못했습니다 — {ex.Message}";
                    MessageBox.Show(this, "지도 화면을 열지 못했습니다. 그래픽 드라이버를 최신으로 올린 뒤 다시 켜 보세요.\n\n"
                                          + ex.Message, "오류", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                if (!up) { _status.Text = _host.Status; GameSave.LastLoadOutcome = $"지도 못 엶 — {_host.Status}"; return; }
                _host.ShowFlowArrows = GameSettings.ShowFlowArrows;
                _host.SeaEffect = GameSettings.SeaEffect;
                _host.SeaBrightness = GameSettings.SeaBrightness;
                _host.SmoothClouds = GameSettings.SmoothClouds;
                _host.HiResSea = GameSettings.HiResSea;
                _host.SeaFlowAmount = GameSettings.SeaFlowAmount;
                _host.PixelFilter = GameSettings.PixelFilter;
                _host.ShipWake = GameSettings.ShipWake;
                _host.LandDetail = GameSettings.LandDetail;
                if (GameSettings.Dk4MapArt) _host.Dk4Art = true;
                // 도시 분리는 늘 켠다 — 도시 그림을 바탕 지형 위에 따로 얹어야 고해상도 바다·세부 질감·도트 필터가 그림을 안 건드린다.
                _host.CitySprites = true;
            }
            finally { loading.Close(); }
            _started = true;
            StartCityUpscale();
        }

        // 상태 시계는 <b>들어올 때마다</b> 켠다. 타이틀로 돌아가면(ReturnToTitle) 멈추는데, 첫 판에서만
        // 켜 두었더니 NEW GAME·불러오기로 다시 들어오면 위 띠가 앞 판 값(날짜·선원·물·식량)에 멈춰
        // 있었고, 입항·날짜 흐름·발견 판정도 함께 섰다. 이미 돌고 있으면 다시 켜도 그대로다.
        _statusTimer.Start();

        // 비·눈도 판을 열 때마다 그친다 — 원본은 비 물건(0x005B6840)을 세이브에 안 적고 남은 셈(머리 +0x2C)만
        // 적는다(0x0044AE60). 안 그치면 앞 판의 비가 불러온 판에서 그대로 내리고 빗소리가 이어졌다.
        EndWeather();

        // 하루 안의 눈금도 판마다 제 것으로 — 새 판은 0, 불러온 판은 적어 둔 값(머리 +0x14, 0x0044AE60).
        // 예전에는 적지도 되돌리지도 않아 앞 판 눈금이 새어 첫 날이 최대 하루 어긋났다.
        _ticks = saved?.DayTicks is { } dayTicks ? Math.Clamp(dayTicks, 0, TerrainTable.TicksPerDay - 1) : 0;
        // 부하의 신상(얼굴 · 능력)을 채워 둔다 — 대본으로 들어온 통역처럼 예전 판에서 신상 없이 앉은 사람이 있다.
        // 얼굴을 그리는 자리들은 이미 채워진 신상만 본다.
        foreach (string mate in _game.Player.Mates)
            if (mate.Length > 0) _game.MateInfo(mate);

        // 발견물 이름 덧씌우기는 판을 열 때마다 비운다 — 안 그러면 앞 판에서 지은 이름이 남는다.
        Local.Helpers.DiscoveryTable.ResetNames(null);

        if (fresh)
        {
            _host.ShowShip = false;
            _host.ResetToLisbon();
            _host.RestoreHeldWind(null);   // 새 판은 바람을 새로 흔든다 — 앞 판 것이 남지 않게
            _host.SetHeading(0);           // 뱃머리도 처음 값(북, 지도를 처음 켤 때와 같다)으로 — 앞 판 쪽을 보고 서지 않게
        }
        else if (saved != null)
        {
            _game.Player.Restore(saved.Gold, saved.Date, saved.CityId, SavedCityName(saved),
                            saved.Skills, saved.Hints, saved.Mates, saved.Met, saved.Items,
                            saved.Supplies, saved.Discoveries, saved.Crew, saved.Announced,
                            saved.Stored, saved.Savings,
                            // 판 16 앞에는 식량·물도 통으로 적혔다.
                            supplyInBarrels: saved.Version < GameSave.SupplyUnitsFrom);
            _game.Player.RestoreFleet(saved.Ships, saved.Flagship, saved.Docked,
                                 saved.ShipHp, saved.DockedHp,
                                 saved.ShipStats, saved.DockedStats,
                                 saved.ShipNames, saved.DockedNames,
                                 gunsInStats: saved.Version >= GameSave.GunsInStatsFrom,
                                 sailsInStats: saved.Version >= GameSave.SailsInStatsFrom,
                                 hullNames: saved.Version >= GameSave.HullNamesFrom);
            // 선원은 함대를 되살린 <b>뒤에</b> 세이브 값으로 다시 박는다 — Restore 는 함대보다 먼저 돌아 <b>그때 있던 함대</b>의
            // 정원으로 잘라 버린다. 앱을 껐다 켜면 그 함대가 처음 배 한 척(카라벨, 정원 75)이라, 불러올 때마다 선원이
            // 75 명으로 깎였다(카락 세 척 최저 84 명인데 75 명). 예전에는 그 깎인 값을 여기서 다시 박았다.
            // 빌린 배를 다 돌려주고 배 없이 선원만 남은 채 적힌 세이브(예전 버그)는 여기서 0 명으로 바로잡힌다.
            _game.Player.SetCrew(saved.Crew ?? _game.Player.MinCrew);
            _game.Player.RestoreMateBook(saved.MateBook);
            // 실은 교역품과 교역소 재고. 이 판 앞의 세이브에는 없어 빈 짐 · 처음 재고로 연다.
            _game.Player.RestoreCargo(saved.Cargo);
            _game.Player.RestoreTradeStock(saved.TradeStock);
            // 도시 시세·상태와 역사 대본 진행. 옛 세이브면 시세는 100, 상태는 1480년부터 되짚어 채운다.
            _game.Player.RestoreCityRates(saved.CityRates, saved.RatesMonth);
            _game.Player.RestoreCityStates(saved.CityStates, saved.PlagueSpread,
                                           CityHistory.MonthKey(_game.Player.Date.Year, _game.Player.Date.Month));
            _game.Player.RestoreCityScales(saved.CityScales);
            _game.Player.RestoreCityBuildings(saved.CityBuildings);
            _game.Player.SetLastSupply(saved.LastSupply);
            _game.Player.RestoreFleetCity(saved.FleetCity);
            _game.Player.SkipsCumulative = saved.SkipsCumulative ?? false;
            // 중단저장으로 적힌 판을 열었으면 「아직 저장 안 됨」이 선다(0x00478E2B).
            _game.Unsaved = saved.Suspended == true;
            // 중단저장(SAVEDATA.TMP)은 열고 나면 지운다(0x00478E26) — 한 번만 이어 한다. 일반 세이브는 그대로 남는다.
            if (GameSave.IsSuspendFile(path)) GameSave.DeleteSuspend();
            // 앞 판은 발견물 아이템을 발견할 때 소지품에 넣었다 — 아직 안 알린 것은 한 벌씩 걷어 낸다.
            if (saved.Version < GameSave.VirtualItemsFrom)
                foreach (int item in GameInfo.VirtualItems(_game)) _game.Player.Drop(item);
            _game.Player.RestoreScriptedCities(saved.ScriptedCities);
            _game.Player.RestoreNationStatus(saved.NationStatus);
            _game.Player.RestoreBarmaidFlags(saved.GiftedBarmaids, saved.RefusedBarmaids, saved.MetBarmaids,
                                              saved.GoneBarmaids);
            _game.Player.RestoreMetSponsors(saved.MetSponsors ?? _game.Sponsors?.MetFromNames(saved.Met ?? []) ?? []);
            _game.Player.Laps = saved.Laps ?? 0;
            _game.Player.RestorePurses(saved.Purses);
            _game.Player.RestoreHidden(saved.Hidden);
            _game.Player.RestoreKeptEvidence(saved.KeptEvidence);
            // 이 칸 앞의 세이브 — 감찰관 매수로 이미 받은 증거품은 적혀 있지 않다. 알리지 않은 발견물의 물건(시장에서 안 파는 것)이
            // 진짜 소지품 · 보관함에 이미 있으면 받은 것으로 친다(그것 말고는 그 물건이 들어올 길이 없다).
            if (saved.KeptEvidence == null && _game.Discoveries?.Table is { } keptTable)
            {
                var held = _game.Player.Items.Concat(_game.Player.Stored).ToHashSet();
                _game.Player.KeepEvidence(_game.Player.Discoveries
                    .Where(id => !_game.Player.HasAnnounced(id) && !_game.Player.IsHidden(id))
                    .Where(id => keptTable.Find(id) is { GivesItem: true, SoldIn: < 0 } row && held.Contains(row.ItemId)).ToList());
            }
            _game.Player.RestoreTraces(saved.Traces);
            _game.Player.RestoreConquests(saved.Conquests);
            // 대본으로 지어 준 발견물 이름을 표에 도로 덧씌운다 — 원본은 레코드에 직접 쓴다.
            _game.Player.RestoreNamedDiscoveries(saved.NamedDiscoveries);
            // 남이 먼저 발표한 발견물. 이 칸 앞의 세이브는 아무도 안 앞지른 판으로 연다.
            _game.Player.RestoreScooped(saved.Scooped, saved.ScoopedOn);
            _game.Player.Drinking = saved.Drinking ?? 0;
            Local.Helpers.DiscoveryTable.ResetNames(_game.Player.NamedDiscoveries);
            _game.Player.RestoreRumors(saved.Rumors, saved.PersonLines);
            _game.Player.RestoreHistory(saved.HistoryMonth, saved.HistoryNations, saved.HistoryDone);
            _game.Player.RestoreAnnouncedDates(saved.AnnouncedOn, saved.AnnouncedYears);
            _game.Player.SetNobleRank(saved.NobleRank ?? 0);
            _game.Player.SetStoreExpansions(saved.StoreExpansions ?? 0);
            // 의뢰가 생기기 전 세이브는 이미 넓힌 만큼 풀린 것으로 본다.
            _game.Player.SetStoreQuestCleared(saved.StoreQuestCleared ?? saved.StoreExpansions ?? 0);
            _game.Player.SetStoreQuestTaken(saved.StoreQuestTaken ?? false);
            _game.Player.RestoreInvestments(saved.Investments);
            _game.Player.RestoreGrowthFunds(saved.GrowthFunds);
            _game.Player.RestoreGoodsRates(saved.GoodsRates);
            _game.Player.RestoreGoodsSold(saved.GoodsSold);
            _game.Player.SetCityInfoTipMonth(saved.CityInfoTipMonth ?? 0);
            _host.RefreshGrownCities();
            _game.Player.RestoreFoundDates(saved.FoundOn);
            // 찾은 사람·보고한 사람 이름. 이 칸 앞의 세이브는 지금 제독 이름으로 본다.
            _game.Player.RestoreDiscoverers(saved.FoundBy, saved.AnnouncedBy);
            _game.Player.RestoreSettled(saved.Settled);
            _game.Player.RestoreUnresolved(saved.Unresolved);
            if (saved.Fatigue is { } tired) _game.Player.SetFatigue(tired);
            if (saved.DaysAtSea is { } atSea) _game.Player.SetDaysAtSea(atSea);
            // 컨디션. 이 판 앞의 세이브에는 없어 성한 채로 연다.
            if (saved.Condition is { } fit) _game.Player.SetCondition(fit);
            // 서 있던 해상재해. 판 27 앞의 세이브에는 없어 없는 채로 연다.
            if (saved.Ailments is { } ail) _game.Player.SetAilments(ail);
            // 대열과 배마다 승원(편성). 판 28 앞의 세이브에는 없어 대열 0 · 고르게 나눈 채로 연다.
            if (saved.Formation is { } formation) _game.Player.SetFormation(formation);
            _game.Player.SetCrewShares(saved.CrewShares);
            // 밝힌 바다. 판 21 앞의 세이브에는 없어 빈 채로 시작한다.
            _game.Player.Explored.Restore(saved.Explored);
            // 아내와 후손. 판 22 앞의 세이브에는 없어 홀로 시작한다.
            _game.Player.RestoreFamily(saved.Spouse, saved.Heirs,
                                       saved.SpouseId ?? -1, saved.Liking);

            // 능력치·직업·신상. 이 판 앞의 세이브에는 없어 기본값(여섯 다 50 · 탐험가 · 스물다섯)
            // 으로 열린다 — 적어 두기 전에는 새로 지은 주인공도 불러오면 죄다 50 이었다.
            if (saved.Abilities is { Count: > 0 } stats) _game.Player.SetAbilities(stats);
            if (saved.JobIndex is { } job) _game.Player.JobIndex = job;
            // 나이는 생년월일로 세는 값이라 생일을 먼저 넣고 나이로 태어난 해를 맞춘다.
            if (saved.BirthMonth is { } birthMonth) _game.Player.BirthMonth = birthMonth;
            if (saved.BirthDay is { } birthDay) _game.Player.BirthDay = birthDay;
            if (saved.Age is { } age) _game.Player.Age = age;
            if (saved.Blood is { } blood) _game.Player.Blood = blood;
            if (saved.Nation is { } nation) _game.Player.Nation = nation;

            // 모항. 판 29 앞의 세이브에는 없어 새 판이 여는 도시(리스본·세비야)로 둔다.
            // <b>국적을 넣은 뒤에</b> 고른다 — 앞에서 고르면 국적이 아직 밑값 0 이라 에스파니아도 리스본이 모항이 됐다.
            _game.Player.SetHomePort(saved.HomePort ?? StartCity().Id);

            // 이름은 판 24 부터 적힌다 — 그 앞 세이브에서는 빈 채로 둔다.
            if (!string.IsNullOrEmpty(saved.Name)) _game.Player.Name = saved.Name;
            if (saved.Family != null) _game.Player.Family = saved.Family;
            if (saved.Given != null) _game.Player.Given = saved.Given;
            _game.Player.RestoreTongues(saved.Tongues);

            // 나라 적대도와 열린 적대 도시. 판 26 앞의 세이브에는 없어 죄다 0 으로 시작한다 —
            // 원본도 켤 때는 0 이다(형편 판 0x005859C0 은 .bss 다).
            _game.Player.RestoreStandings(saved.Hostility, saved.OpenedGates, saved.TalksLost);

            // 항해하다 알게 된 도시들. 판 27 앞의 세이브에는 없어 유럽 101곳만 아는 채로
            // 시작한다 — 원본을 처음 켠 것과 같다.
            _game.Player.RestoreKnownCities(saved.KnownCities);
            // 들어가 본 도시 — 「도시좌표」가 고르는 것이다(도시 레코드 +0x04 의 0x80).
            _game.Player.RestoreVisitedCities(saved.VisitedCities);
            _game.Player.RestoreHeardCities(saved.HeardCities);
            _game.Player.RestoreCityVisits(saved.CityVisits, saved.LastCity);
            _game.Player.RestoreExecuted(saved.Executed);
            _game.Player.RestoreHireUnlocked(saved.HireUnlocked);
            _game.Player.RestoreMateIds(saved.MateIds);
            _game.FillMateIds();   // 옛 세이브 — 번호가 없는 자리는 이름으로 한 번 찾아 채운다
            // 누적 캐릭터를 앉힌 날과 늦어짐 — 세상을 새로 지을 때 AttachCumulative 가 다시 앉힌다.
            // 이 칸 앞의 세이브는 등장시키지 않은 판으로 연다.
            _game.Player.RestoreAcc(saved.AccOpened, saved.AccLate, saved.AccPlayed, saved.AccSeats);
            // 판 표지. 이 칸 앞의 세이브는 새로 뽑는다 — 앞 칸들은 은퇴·삭제 때 이름으로 가린다.
            _game.Player.GameId = !string.IsNullOrEmpty(saved.GameId) ? saved.GameId : Guid.NewGuid().ToString("N");
            _game.Player.Hardcore = saved.Hardcore == true;
            // 이 판을 시작한 커스텀 팩 — 다른 팩으로 불러와도 시작한 팩을 그대로 든다.
            _game.Player.Pack = saved.Pack ?? "";
            _game.Player.PackPrint = saved.PackPrint ?? "";
            // 하드코어 판이 켠 모드 — 봉인이 안 맞으면(세이브를 손으로 고쳤으면) 「변조」를 붙인다.
            _game.Player.HardcoreMarks.Clear();
            if (_game.Player.Hardcore)
            {
                var marks = saved.HardcoreMarks ?? [];
                _game.Player.HardcoreMarks.UnionWith(marks);
                if (!HardcoreRules.Verify(_game.Player.GameId, marks, saved.HardcoreSeal))
                    _game.Player.HardcoreMarks.Add(HardcoreRules.Tampered);
                HardcoreRules.Note(_game.Player);
            }
            SyncHardTitle();
            // 개발 기능으로 고친 기록 — 세이브 봉인이 안 맞으면(파일을 손으로 고쳤으면) 「변조」를 붙인다. 봉인 앞 판은 안 따진다.
            _game.Player.DevMarks.Clear();
            _game.Player.DevMarks.UnionWith(saved.DevMarks ?? []);
            if (saved.SealOk == false) _game.Player.DevMarks.Add(HardcoreRules.Tampered);
            // 해전 뒤 수도로 돌려보낸 사람들. 이 칸 앞의 세이브는 아무도 안 돌려보낸 것으로 연다.
            _game.Player.RestoreRecalls(saved.Recalls);
            _game.Player.RestorePatronDocks(saved.PatronDocks);

            // 후원자 친밀도. 판 26 앞의 세이브에는 없어 다들 0 에서 시작한다 — 원본도 그렇다.
            _game.Player.RestoreCloseness(saved.Closeness);

            // 얼굴과 운명 코드는 판 25 부터 적힌다. 운명 코드가 없으면 얼굴 번호로
            // 물러선다 — 그때까지는 새 게임이 앞의 열여섯만 고르게 해 둘이 같았다.
            if (saved.Face is { } face) _game.Player.Face = face;
            _game.Player.SetFortune(saved.Fortune ?? _game.Player.Face);
            if (saved.Morale is { } morale) _game.Player.SetMorale(morale);
            _game.Player.RestoreContract(GameSave.ContractOf(saved));
            // 계약 맺어 본 힌트. 이 칸이 없던 옛 세이브라도 지금 맺고 있는 계약만큼은
            // 열어 둔 채로 이어야 한다 — 안 그러면 불러오자마자 그 발견물이 다시 잠긴다.
            _game.Player.RestoreScriptDiscoveries(saved.ScriptOpened, saved.ScriptClosed);
            _game.Player.RestoreOpenedHints(
                saved.OpenedHints ?? (saved.Contract is { } deal ? [deal.Hint] : null));

            // 발견으로 판매가 켜진 교역품. 이 칸이 없던 세이브는 <b>발견한 발견물의 대본</b>에서 교역품 활성화
            // (01 15)를 찾아 켠다 — 상아(코끼리의 무덤)·후추 따위를 찾아 놓고도 교역소에 안 나오면 안 된다.
            // 대본 안의 갈래는 가리지 않고 그 파트에 적힌 것을 다 켠다.
            // 아이. 이 칸이 없던 세이브는 이름만 있어 RestoreFamily 가 빈 아이를 앉혀 두었다 — 아버지 값으로 채운다.
            if (saved.Children != null) _game.Player.RestoreChildren(saved.Children);
            else if (_game.Player.Children.Count > 0)
                _game.Player.RestoreChildren([.. _game.Player.Children.Select(c => Engine.Town.Home.Bless(_game.Player, _game.Random, c))]);
            _game.Player.RestoreBetrayals(saved.Betrayals);
            _game.Player.RestoreSulks(saved.Sulks);
            // 초심자 개인 퀘스트라인(이야기0/1). 이 칸이 없던 세이브는 새로운 주인공(NORMAL)이거나
            // 이 기능 앞에 지은 판이라 묶인 책이 없는 채로 연다.
            _game.Player.RestoreStory(saved.ActiveStoryBook, saved.StoryQuestDeadline,
                                      saved.StoryProgress, saved.ClosedStoryArcs);
            _game.Player.RestoreActiveGoods(saved.ActiveGoods ??
                _game.Player.Discoveries.SelectMany(id => Engine.Disev.DisevRunner.GoodsActivatedBy(_game, id)));
            if (saved.Fame is { } fame) _game.Player.Fame = fame;
            _game.Player.Infamy = saved.Infamy ?? 0;
            _game.Player.RestoreAging(saved.AgingYear, saved.AgingSteps);
            // 뭍으로 걸어 든 도시에서 적은 판이면 그 뭍 자리에 말을 세우고 배는 대 둔 자리에 둔다 —
            // 성문으로 나서면 그 도시 앞 뭍에 선다. 그 도시는 이미 들렀으니 곧바로 다시 묻지 않는다.
            if (saved.CityId >= 0 && saved.AshoreX is { } cx && saved.AshoreY is { } cy
                && saved.SeaX is { } csx && saved.SeaY is { } csy
                && _host.PlaceAshore(cx, cy, csx, csy, saved.MooredHeading ?? 0))
                _askedCity = saved.CityId;
            // 적어 둔 도시 앞바다에 배를 놓는다. 그 도시는 이미 들렀으니 곧바로 다시 묻지 않는다.
            else if (saved.CityId >= 0 && _host.PlaceAtCity(saved.CityId)) _askedCity = saved.CityId;
            // 바다에서 적은 판은 적어 둔 칸에 닻을 내린 채로 연다.
            else if (saved.CityId < 0 && saved.SeaX is { } sx && saved.SeaY is { } sy)
            {
                // 뭍에 오른 채 적은 판은 뭍에서 잇는다(제독 +0x114 · +0x310~+0x31C, 0x0047C90C~0x0047C9C5).
                // 예전에는 대 둔 배 위로 되돌아가 걷던 자리를 잃었다. 못 놓으면 배 위에서 연다.
                if (!(saved.AshoreX is { } ax && saved.AshoreY is { } ay
                      && _host.PlaceAshore(ax, ay, sx, sy, saved.MooredHeading ?? 0)))
                    _host.PlaceAtSea(sx, sy);
            }
            // 뭍에서 적은 판이 함대를 도시 항구에 둔 채였으면(성문으로 나섰다) 대 둔 배를 안 그린다.
            _host.MooredInPort = _host.IsOnLand && _game.Player.FleetCity >= 0;
            // 뱃머리도 적어 둔 쪽으로(제독 +0x328). 예전에는 앞 판이나 처음 값 그대로라 엉뚱한 쪽을 보고 섰다.
            if (saved.Heading is { } heading) _host.SetHeading(heading);
            // 쥐고 있던 바람도 적어 둔 그대로(0x00586168). 예전에는 열 때 방위를 새로 흔들어(rand(3) − 1,
            // 0x00424E50) 불러오기만 해도 바람이 한 칸 돌 수 있었다. 이 칸 앞의 세이브는 새로 흔든다.
            _host.RestoreHeldWind(saved.Wind);
            // 뭍에 오른 채로 연 판은 「뭍에서」 — 예전에는 뭍 자리를 제대로 되살려 놓고도 「바다에서」 라 적었다.
            _status.Text = saved.CityId >= 0
                ? $"[{SavedCityName(saved)}] 에서 이어 간다 — {saved.Date:yyyy년 M월 d일}"
                : _host.IsOnLand
                    ? $"뭍에서 이어 간다 — {saved.Date:yyyy년 M월 d일}"
                    : $"바다에서 이어 간다 — {saved.Date:yyyy년 M월 d일}";
        }

        if (saved != null)
            GameSave.LastLoadOutcome = $"불러옴 {System.IO.Path.GetFileName(string.IsNullOrEmpty(path) ? GameSave.Path : path)}";

        // 뭍에서 연 판은 걷는 곡이다 — 상륙할 때(Land)와 같다. 예전에는 늘 바다 곡이 났다.
        _game.Bgm.Play(_host.IsOnLand ? BgmPlayer.LandTrack : SeaTrackHere());
        SyncOverlay();

        // 날짜가 다 자리잡은 뒤라야 어느 도시가 섰는지 셀 수 있다. 처음 한 번은
        // 조용히 세고 지도만 갈아 끼운다 — 이어 가는 판에서 스무 줄이 쏟아지면 안 된다.
        _founded = null;
        _gullsShown = false;             // 판을 열 때마다 첫 출항 갈매기를 다시 기다린다(0x0048EA10)
        TellFounded();

        // 적어 둔 자리가 도시면 도시 화면부터 연다. 바다에서 적었으면(CityId 가 -1) 그대로 둔다 —
        // 어디에서 적었는지는 그 값 하나로 갈린다.
        //
        // 지도가 자리를 잡은 뒤에 열어야 도시 그림이 지도 한가운데에 놓인다
        // (MapAreaOnScreen 이 아직 0 이면 엉뚱한 데 뜬다).
        if (!fresh && saved is { CityId: >= 0 })
        {
            int city = saved.CityId;
            string name = SavedCityName(saved);
            // 도시 화면은 한 박자 뒤에 열린다 — <b>그 사이 바다 시계가 돌면 안 된다</b>. 예전에는 그 틈에 조우(MeetFolk) ·
            // 입항 물음 · 날 눈금이 한두 번 돌아, 도시에서 적은 판을 열자마자 해적을 만나거나 배가 막 입항하는 것처럼 보였다.
            // 원본은 도시에서 적은 판을 열면 곧바로 도시 화면이다. 멈춤과 남색 막을 지금 걸어 두고, 못 열었을 때만 푼다.
            _host.Paused = true;
            _asking = true;
            _askedCity = city;
            SetInCity(true);
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _asking = false;
                if (ShowCityPicture(city, name, resumed: true)) { _host.Paused = _host.InCity; return; }   // 대사 중에 벌써 출항했으면 안 세운다(#161)
                SetInCity(false);
                _host.Paused = false;
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    /// <summary>
    /// 모드 창 — 원본에 없는 <b>편의 기능</b>만 모아 켜고 끈다.
    /// </summary>
    /// <remarks>
    /// 개발 창에 섞여 있던 컨디션·미니맵·기능·언어·출입 일수를 여기로 옮겼다. 개발 창은
    /// 값을 밀어 넣어 시험하는 데고, 이쪽은 판을 그대로 두고 보기를 거드는 데다.
    /// </remarks>
    private void ShowModDialog()
    {
        if (_modOpen) return;
        _modOpen = true;
        try { ShowModDialogCore(); }
        finally { _modOpen = false; }
        _refreshApps();   // 여급 수첩 · 인물 이동 · 애드온을 켜고 껐으면 도시락 단추가 나타나거나 숨는다
        _host.RefreshGrownCities();   // 「도시 투자 성장」을 켜고 껐으면 자란 도시 그림을 바꾼다
    }

    /// <summary>화면 밖 시험(<c>CDS_DIALOG=mod[:찾는 말]</c>) — 모드 창을 띄우고 찾기 칸에 그 말을 넣는다.</summary>
    /// <summary>
    /// 화면 밖 시험(CDS_DIALOG=acc) — 이 게임에 누적 캐릭터를 등장시킨 것으로 두고(아직이면) 인물 276~280 과 행적 대본을 한 줄로 적는다.
    /// </summary>
    internal string CumulativeStateForTest(bool open)
    {
        var player = _game.Player;
        if (open && player.AccOpened == null)
        {
            player.SetAccOpened(player.Date);
            player.SetAccSeats(Engine.AccData.SeatsForNewGame());
            _game.ResetWorld();
        }
        var world = _game.World;
        var seats = player.AccSeats ?? [];
        var parts = new List<string>();
        for (int i = 0; i < Engine.AccData.Slots; i++)
        {
            int person = Engine.AccData.FirstPerson + i;
            var row = world?.People.FirstOrDefault(r => r.Id == person);
            string seat = i < seats.Count ? seats[i] ?? "-" : "-";
            parts.Add($"{person}[{seat}] {row?.Name ?? "?"} 등장={row?.Appear} 도시={row?.City} 대본={(world?.Replay?.Runs(person) == true ? "O" : "X")}");
        }
        return string.Join(" | ", parts);
    }

    /// <summary>화면 밖 시험 — 모드 창을 거치지 않고 누적 캐릭터 창을 띄운다.</summary>
    internal void OpenCumulativeForTest(Action<AccCharacterDialog>? opened) =>
        AccCharacterDialog.Show(this, CumulativeHooks(), opened);

    /// <summary>화면 밖 시험 — 세상을 새로 지은 것처럼(불러오기와 같은 길) 누적 캐릭터를 다시 앉힌다.</summary>
    internal void RebuildWorldForTest() => _game.ResetWorld();

    internal void OpenModForTest(string? query)
    {
        _modQuery = query;
        try { ShowModDialog(); }
        finally { _modQuery = null; }
    }

    private string? _modQuery;

    private void ShowModDialogCore() => ModDialog.Show(this, new ModDialog.Options
    {
        StartQuery = _modQuery,
        Cumulative = CumulativeHooks(),
        // 발견물 수는 도시 창 쪽지다 — 켜고 끄면 떠 있는 도시 창이 설정 알림을 받아 곧바로 고친다.
        DiscoveryCountOn = () => GameSettings.ShowDiscoveryCount,
        SetDiscoveryCount = on => GameSettings.ShowDiscoveryCount = on,
        MiniMapOn = () => _miniWanted,
        SetMiniMap = on =>
        {
            _miniWanted = on;
            GameSettings.ShowMiniMap = on;   // 다음에 켤 때도 그대로
            SyncOverlay();
        },
        MiniMapOpacity = () => GameSettings.MiniMapOpacity,
        SetMiniMapOpacity = opacity =>
        {
            GameSettings.MiniMapOpacity = opacity;
            _mini.SetOpacity(opacity);
        },
        ArrowsOn = () => _host.ShowFlowArrows,
        SetArrows = on =>
        {
            _host.ShowFlowArrows = on;
            GameSettings.ShowFlowArrows = on;   // 다음에 켤 때도 그대로
        },
        SeaOn = () => _host.SeaEffect,
        SetSea = on =>
        {
            _host.SeaEffect = on;
            GameSettings.SeaEffect = on;
        },
        SeaBrightness = () => GameSettings.SeaBrightness,
        SetSeaBrightness = v =>
        {
            GameSettings.SeaBrightness = v;
            _host.SeaBrightness = GameSettings.SeaBrightness;
        },
        SeaFlowAmount = () => GameSettings.SeaFlowAmount,
        SetSeaFlowAmount = v =>
        {
            GameSettings.SeaFlowAmount = v;
            _host.SeaFlowAmount = GameSettings.SeaFlowAmount;
        },
        HiResSeaOn = () => _host.HiResSea,
        SetHiResSea = on =>
        {
            _host.HiResSea = on;
            GameSettings.HiResSea = on;
        },
        Dk4MapArtOn = () => GameSettings.Dk4MapArt,
        SetDk4MapArt = on =>
        {
            GameSettings.Dk4MapArt = on;
            _host.Dk4Art = on;
            if (on && _started && !_host.Dk4Art) _status.Text = _host.Status;
        },
        LandDetailOn = () => _host.LandDetail,
        SetLandDetail = on =>
        {
            _host.LandDetail = on;
            GameSettings.LandDetail = on;
        },
        ShipWakeOn = () => _host.ShipWake,
        SetShipWake = on =>
        {
            _host.ShipWake = on;
            GameSettings.ShipWake = on;
        },
        PixelFilterOn = () => _host.PixelFilter,
        SetPixelFilter = on =>
        {
            _host.PixelFilter = on;
            GameSettings.PixelFilter = on;
        },
        SmoothCloudsOn = () => _host.SmoothClouds,
        SetSmoothClouds = on =>
        {
            _host.SmoothClouds = on;
            GameSettings.SmoothClouds = on;
        },
    });

    /// <summary>
    /// 개발 창 — 소지금과 명성을 손으로 넣고, 게임에 없는 것들을 켜고 끈다.
    /// </summary>
    /// <remarks>
    /// 게임 상단 띠에 칸으로 두었던 것을 제목 줄 햄버거로 옮겼다. 게임에는 없는 자리라
    /// 게임 띠에 섞여 있으면 원본과 달라 보인다 — 앱이 얹은 것은 앱 쪽 차림표에 둔다.
    /// </remarks>
    /// <summary>
    /// 개발 창 「아이템 넣기」 — 세이브 파일을 고르고, 아이템을 골라 그 주인공 소지품에 넣는다. 그만둘 때까지 이어 넣는다.
    /// </summary>
    /// <remarks>파일만 고친다 — 지금 떠 있는 판에는 안 들고, 그 세이브를 불러와야 보인다.</remarks>
    private void GiveItemToSave()
    {
        if (_game.Items is not { } table) { NoticeDialog.Show(this, "아이템 표를 읽지 못했습니다."); return; }

        var slots = GameSave.ManualSaves().Select(s => (Slot: s, Auto: false))
            .Concat(GameSave.AutoSaves().Select(s => (Slot: s, Auto: true))).ToList();
        if (slots.Count == 0) { NoticeDialog.Show(this, "저장한 데이터가 없습니다"); return; }

        var rows = slots.Select(s =>
        {
            var d = s.Slot.Save;
            string who = !string.IsNullOrEmpty(d.Name) ? d.Name
                       : $"{d.Given} {d.Family}".Trim() is { Length: > 0 } whole ? whole : "이름 없는 제독";
            return new[]
            {
                s.Auto ? who + " (자동)" : who, GameSave.PlaceOf(d),
                $"{d.SavedAt:yyyy-MM-dd HH:mm}", $"{d.Items?.Count ?? 0}개",
            };
        }).ToList();
        int pick = SaveListDialog.Pick(this, "아이템 넣기 - 세이브 고르기", ["캐릭터", "도시", "저장한 시각", "소지품"], rows);
        if (pick < 0) return;
        string file = slots[pick].Slot.File;

        var items = table.Items.Where(i => !string.IsNullOrWhiteSpace(i.Name)).ToList();
        var lines = items.Select(i => GameUi.Pad(i.Name, 24) + i.CategoryName).ToList();
        int last = -1;
        while (true)
        {
            int at = ListPickDialog.Pick(this, lines, "아이템 넣기 - 아이템 고르기", "아이템이 없습니다", preselect: last);
            if (at < 0) return;
            last = at;
            string failed = GameSave.AddItem(file, items[at].Id);
            if (failed.Length > 0) { NoticeDialog.Show(this, failed); return; }
            Say($"{rows[pick][0]}의 세이브에 {items[at].Name}{GameUi.Josa(items[at].Name, "을", "를")} 넣었습니다. 불러오면 보입니다.");
        }
    }

    /// <summary>화면 밖 시험(CDS_DIALOG=dev:&lt;탭&gt;) — 개발 창을 그 탭으로 띄운다.</summary>
    internal void OpenDevForTest(string tab) => ShowDevDialog(tab);

    /// <summary>화면 밖 시험(CDS_DIALOG=userdiscovery[:&lt;탭&gt;]) — 도시락 「추가 발견물」처럼 커스텀 발견물 창을 그 탭으로 띄운다.</summary>
    internal void OpenUserDiscoveriesForTest(string? tab) => UserDiscoveryDialog.Show(this, DiscoveryAreaMap, _game, tab);

    /// <summary>화면 밖 시험(CDS_DIALOG=shareddiscovery) — 도시락 「추가 발견물」처럼 공유 발견물 창을 띄운다.</summary>
    internal void OpenSharedDiscoveriesForTest() => SharedDiscoveryDialog.Open(this, _game, DiscoveryAreaMap);

    /// <summary>화면 밖 시험(CDS_DIALOG=fleet · seapick) — 줄이 null 이면 함대 창, 아니면 그 줄로 해전 넣기 창.</summary>
    internal string? OpenFleetForTest(string? line, string? fleet = null) =>
        line == null ? (fleet?.StartsWith("만들기") == true ? FleetDialog.Create(this, _game, fleet[3..].Trim()) : FleetDialog.Show(this, _game, fleet)) : SeaBattlePickerDialog.Pick(this, _game, line);

    /// <summary>화면 밖 시험(CDS_DIALOG=seascene:&lt;해전 줄&gt;) — 그 줄을 대본 명령으로 굽고, 되돌린 적 배들로 해전 판을 연다.</summary>
    internal string SeaSceneForTest(string line, Action<string> log)
    {
        var ships = new List<FleetShip>();
        int nation = -1, person = -1;
        foreach (var op in SeaTerms.Bake(line, null))
        {
            var args = op["Args"]!;
            if ((string?)op["Call"] == "SetSeaFleet") nation = (int)args["Nation"]!;
            else if ((string?)op["Call"] == "SeaBattle") person = (int)args["Person"]!;
            else if (SeaTerms.ShipOf(k => (int)args[k]!) is { } ship) ships.Add(ship);
        }
        log($"구운 해전 — 인물 {person} · 나라 {nation} · 배 " + string.Join(", ", ships.Select(s => $"{s.HullName} 내구 {s.Hp} 대포 {s.Gun}x{s.Guns} 승원 {s.Crew}")));
        return $"{SeaFight(person, ships, nation)}";
    }

    /// <summary>화면 밖 시험(CDS_DIALOG=duelpick) — 그 줄로 일기토 넣기 창을 띄운다.</summary>
    internal string? OpenDuelPickerForTest(string line) => DuelPickerDialog.Pick(this, _game, line);

    private void ShowDevDialog() => ShowDevDialog(null);

    /// <summary>
    /// 개발 창의 주인 — 도시 창이 떠 있으면 도시 창이다. 둘 다 이 창을 주인으로 두면 형제 창이라 앞뒤가 정해지지 않아,
    /// 다른 앱에 갔다 오면 도시 창이 개발 창을 덮었다(제보). 주인 창 위에는 늘 제 창이 온다.
    /// </summary>
    private Window DevOwner => _cityView is { IsVisible: true } town ? town : this;

    /// <summary>
    /// 개발 창 「힌트」 탭 — 힌트마다 가리키는 발견물 이름. 처음 물을 때 한 번만 묶는다: 표의 줄 목록은 부를 때마다 고친 것을 얹어
    /// 새로 지어, 힌트마다 훑었더니 탭이 5초씩 걸렸다(제보).
    /// </summary>
    private Func<int, string> HintTargetNames()
    {
        var names = new Lazy<Dictionary<int, string>>(() => (_game.Discoveries?.Table?.Discoveries ?? [])
            .Where(r => r.Name.Length > 0).GroupBy(r => (int)r.Hint)
            .ToDictionary(g => g.Key, g => string.Join(" · ", g.Select(r => r.Name).Distinct())));
        return id => _game.Hints?.Find(id) is { Discovery: >= 0 } h ? names.Value.GetValueOrDefault(h.Discovery, "") : "";
    }

    private void ShowDevDialog(string? startTab) => DevDialog.Show(DevOwner, _game.Player, new DevDialog.Options
    {
        StartTab = startTab,
        GiveItem = GiveItemToSave,
        // 「특수템추가」 탭 — 지금 게임 주인공 소지품에 넣으므로 타이틀에서는 단추를 끈다.
        Items = _game.Items,
        GameLoaded = () => _started && !ReferenceEquals(_screen.Content, _titleRoot),
        CoordsOn = () => _overlayWanted,
        SetCoords = on =>
        {
            _overlayWanted = on;
            GameSettings.ShowCoordOverlay = on;   // 다음에 켤 때도 그대로
            SyncOverlay();
        },
        // 싸움 셈을 도시 없이 돌려 보는 세 가지 — 미니 게임 차림표에 붙여 두었던 것을 옮겼다.
        HelperApp = RunHelperApp,
        // 묘책 확률 표(0x00549B80) — 보고 고치면 게임에도 바로 든다.
        RuseTable = () => RuseEditDialog.Show(this),
        // 시나리오(미리 만든 주인공 + 이야기 책) 짓기 — 모드 「시나리오 모드」를 켜면 NEW GAME 에 나온다.
        Scenarios = () => ScenarioEditDialog.Show(this, _game),
        Duel = PlayDuel,
        LandSpar = () => LandSparDialog.Play(this, _game),
        SeaSpar = MockSeaBattle,
        // 해를 되돌렸으면 인물 세상을 다시 연다 — 세상은 앞으로만 간다.
        YearChanged = back => { if (back) _game.ResetWorld(); },
        Quest = () => QuestDialog.Show(this, _game),
        // 「발견물」 탭 — 체크로 찾은 것을 바꿨으면 지도의 발견물·유적 그림을 다시 맞춘다.
        Discoveries = _game.Discoveries?.Table,
        DiscoveriesChanged = () => HideCities(),
        // 인물 · 비보는 대본이 발견을 안 적는다 — 발견물 지도처럼 사건을 마쳤으면 찾은 것으로 본다.
        EventDone = id => _game.Player.IsSettled(id) && !Engine.Disev.DisevRunner.RecordsDiscovery(_game, id),
        // 「힌트」 탭 — 주인공이 가진 힌트를 넣고 뺀다.
        Hints = _game.Hints,
        HintDone = id => _game.Discoveries?.IsHintDone(_game.Player, id) == true,
        HintTargets = HintTargetNames(),
        // 「역사이벤트」 탭 — 등록된 역사 대본 칸과 지금 날짜로 본 상태.
        HistoryEvents = () => _game.HistoryCatalog(),
        // 「여급」 탭 — 여급 127명의 서는 해 · 도시 · 언어 · 취향.
        Barmaids = _game.Barmaids,
        CityName = _game.CityName,
        Faces = _game.Faces,
        // 「여급」 탭에서 그림을 새로 넣으면 초상화 벌을 다시 읽는다 — 들고 있던 벌에는 새 얼굴이 없다.
        ReloadFaces = () => { _game.ReloadFaces(); return _game.Faces; },
        Guests = _game.Guests,
        CultureOf = _game.CultureOf,
        // 「함대」 탭 — 함대마다 제독과 배를 보고 내 함대를 짓는다.
        FleetInfo = fleet => FleetView.Describe(_game, fleet.Admiral, fleet.Nation, fleet.Ships),
        FleetEditor = (owner, name) => FleetDialog.Create(owner, _game, name),
    });

    /// <summary>
    /// 발견물 자리를 고를 세계 지도 — 도시락 「세계지도」와 같은 게임 지도 타일(<see cref="WorldMapHost.GameTiles"/>)을 바탕으로,
    /// 양피지로는 네비게이션과 같은 항해지도 그림(다 밝힌 것)을 쓰고 다른 발견물 자리를 얹는다.
    /// </summary>
    private DiscoveryAreaPicker.Map? DiscoveryAreaMap()
    {
        var all = new ExploredMap();
        all.RevealAll();
        if (_host.Chart(all, out int w, out int h) is not { } dots) return null;
        var chart = System.Windows.Media.Imaging.BitmapSource.Create(
            w, h, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, dots, w * 4);
        chart.Freeze();
        var others = (_game.Discoveries?.Table?.Discoveries ?? [])
            .Where(r => r.HasPlace).Select(r => (r.X1, r.Y1, r.X2, r.Y2, r.Name)).ToList();
        return new DiscoveryAreaPicker.Map(chart, (x, y) => _host.IsLandCell(x, y), others)
        {
            Tiles = _host.GameTiles,
            Cities = KnownCityMarks,
            Ship = () => _started && _host.ShipCell is { } c ? (WrapCell(c.X), c.Y) : null,
            MapVersion = () => _host.ShownMapVersion,
        };
    }

    /// <summary>
    /// 게임 커맨드 창을 흉내낸 우클릭 메뉴. 떠 있는 동안 <b>원본이 멈춘다</b> —
    /// 배도 시간도 그 자리에 선다. 여는 김에 <b>닻도 내린다</b> — 원본이 창을 지으며 닻을 놓고
    /// 되돌리지 않아(<c>0x0048B1C2</c>) 닫은 뒤에도 배가 선 채로 있다.
    /// </summary>
    /// <remarks>
    /// 제 창(HWND)으로 띄운다 — D3D 자식 창 위에 제대로 뜨고(airspace 를 안 탄다),
    /// 제목 줄을 잡아 <b>끌어 옮길 수 있다</b>. 도시정보 창과 같은
    /// <see cref="MenuWindow"/> 를 쓴다.
    ///
    /// 예전에는 <c>Popup</c> 이었는데 두 가지가 걸렸다. 옮길 수가 없었고, 닫힐 때 초점이
    /// 갈 데를 잃어 다른 앱으로 넘어갔다(팝업이 활성창을 가져가는데 지도는 WPF 가 모르는
    /// 자식 창이라 돌려줄 데가 없다). 주인을 둔 창은 닫히면 주인이 되살아나므로 둘 다 없다.
    /// </remarks>
    private void ShowCommandMenu(FrameworkElement anchor, Point at)
    {
        if (_host.SeaBlocked) return;
        if (CommandMenu.IsOpen) { CommandMenu.Focus(); return; }

        CommandMenu.Open(CommandMenuBox, ToScreen(anchor, at));
        _host.Paused = true;
        // 커맨드 창을 열면 닻이 내려진다 — 닫아도 선 채로 남는다(0x0048B1C2).
        _host.HoldForCommand();
    }

    /// <summary>
    /// 해상 커맨드 창의 줄들. <b>지을 때마다 새로 본다</b> — 바다냐 뭍이냐에 따라 줄이 갈리므로,
    /// 상륙한 자리에서 <see cref="GameMenuHost.Refresh"/> 하면 그대로 승선 줄이 된다.
    /// </summary>
    /// <summary>도시에 드는 문 — 바다에서는 항구(건물 0), 뭍에서는 성문(건물 10).</summary>
    private const int HarborCode = 0, GateCode = 10, MarketCode = 7;

    private GameMenu CommandMenuBox()
    {
        void Close() => CommandMenu.Close();

        // 바다에 있으면 상륙, 뭍에 있으면 출항. <b>갈 데가 없으면 줄 자체를 안 낸다</b> —
        // 흐린 줄로 남겨 두면 창 높이만 잡아먹고 원본에도 없는 모습이다.
        // 게임 커맨드 창에는 없는 줄이지만 이 창에서는 이것으로 뭍을 오간다.
        var items = new List<(string Text, Action? Run)>();

        // 도시에 닿아 있으면 <b>맨 위</b>가 그 도시로 들어가는 줄이다 — 바다든 뭍이든, 창 안에 드는 도시마다
        // 한 줄씩이다(0x0048B1E2). 아는 도시(+4 비트 0)이고 선 도시여야 하며, 바다면 항구(건물 0), 뭍이면
        // 성문(건물 10)이 있어야 한다(0x0048B2B7 ~ 0x0048B2DB). 다가갈 때 한 번 물어보는 창(CheckPort)에서
        // 아니오를 눌렀어도 이 줄로 다시 들어간다. 줄 글은 0x0056F990 "[%s]에 들어간다" 다.
        int door = _host.IsOnLand ? GateCode : HarborCode;
        foreach (int town in _host.TownsAt())
        {
            if (!_game.CityKnown(town) || !(_game.CityRows?.HasBuilding(town, door) ?? true)) continue;
            items.Add(($"[{_game.CityName(town)}]에 들어간다", () => { Close(); AskEnterCity(town); }));
        }

        if (_host.IsOnLand)
        {
            // 뭍에 올라 있는 동안은 보급·수리 줄이 <b>없다</b> — 그 둘은 배에 탄 채로 여는
            // 「상륙」 차림표에 있다(0x0048B1E2~0x0048B4C2 에는 도시·승선·정보·도시좌표·
            //  항해일지·기능뿐이다).
            // 대 둔 배 곁 — 원본은 가로세로 <b>두 칸</b>(1/16 눈금 0x20) 안이어야 선다(0x0048B3C6~0x0048B3D8).
            // 우리는 그림이 맞붙어 보이면 서도록 네 칸으로 넓혔다(IsNearMoor).
            // 아무 물가에서나 타지는 못한다. 내린 자리는 배 둘레 3x3 이라 내리자마자 타는 데는 걸리지 않는다.
            if (_host.IsNearMoor())
                // 뭍에서 배로 옮겨 타는 줄은 「승선」이다(0x0056F9A8, 0x0048B3ED) — 「출항」은 항구 것이다.
                items.Add(("승선", () => { if (_host.Embark()) _game.Bgm.Play(SeaTrackHere()); Close(); }));
        }
        else if (_host.IsNearLand())
        {
            // 「상륙」은 곧바로 뭍에 올리지 않는다 — 네 줄짜리 차림표가 한 겹 더 있다
            // (0x0048E5E0). 「탐색」만 뭍에 올리고, 보급·수리는 <b>배에 탄 채로</b> 한다.
            // 재해는 <b>차림표를 열 때</b> 풀린다 — 원본은 네 줄을 짓기 전에 부관 말을 내고
            // 항해일수·재해 비트를 0 으로 둔다(0x0048E618~0x0048E6AD). 탐색까지 안 가도 된다.
            items.Add(("상륙", () => { EndVoyage(); CommandMenu.Push(AshoreMenuBox); }));
        }

        items.Add(("정보", () => CommandMenu.Push(InfoMenuBox)));
        // 편성·대열은 바다에서만 있다(0x0048B3xx) — 뭍에 올라 있으면 줄이 없다.
        // 대열은 배가 두 척 이상이어야 켜진다.
        if (!_host.IsOnLand)
        {
            // 편성 · 대열 창이 떠 있는 동안은 배를 세운다 — 예전에는 커맨드 창이 닫히며 시계가 다시 돌아, 급할 때
            // 선원을 나누는 사이에도 날이 흘렀다(건의).
            items.Add(("편성", () => { Close(); HoldAfterCommand(() => CrewShareDialog.Show(this, _game.Player)); }));

            // 「대열」은 <b>배가 둘 이상일 때만 줄이 선다</b> — 원본은 흐린 줄로 두지도 않고
            // 아예 안 넣는다(0x0048B442: 0x00473E00() 이 1 이하면 줄을 건너뛴다).
            // 호위함을 어떻게 세울지 고르는 창이라 한 척뿐이면 고를 것이 없다.
            if (_game.Player.Ships.Count > 1)
                items.Add(("대열", () => { Close(); HoldAfterCommand(() => FormationDialog.Show(this, _game.Player)); }));
        }
        // 「도시좌표」는 측량을 아는 사람이 있어야 뜬다(0x0048B469) — 제독이거나 측량사 자리 부하다.
        if (SurveyLevel() >= 1)
            items.Add(("도시좌표", () => { Close(); ShowCityCoordinates(); }));

        items.Add(("항해일지를 본다", () => { Close(); ShowLogbook(); }));
        items.Add(("기능", () => CommandMenu.Push(SeaSystemMenuBox)));
        // 줄 표는 「기능」에서 끝나지만(0x0048B4B5) 창을 짓는 0x004878A0(인자 2)이 끝에 「취소」를 붙인다 —
        // 원본 갈무리에서 바다·뭍 모두 「기능」 아래에 「취소」(회녹색 띠)가 있다.
        items.Add(("취소", Close));

        // 넓히는 것은 GameUi 가 창을 지으며 한다 — 커맨드 창만이 아니라 도시 창·시설 창도
        // 같이 넓어야 모양이 맞는다.
        return new GameMenu("커맨드", null, [.. items]);
    }

    /// <summary>
    /// 커맨드의 "정보" 아래 일곱 줄. 게임 <c>0x00425E40</c> 것 그대로다.
    /// </summary>
    /// <remarks>
    /// <code>
    ///   0x005331A8  함대정보 → 0x0046F340      0x005331D8  힌트정보
    ///   0x005331B8  인물정보 → 0x0046DF70      0x005331E8  계약정보
    ///   0x005331C8  소지품정보 → 0x0044CB20    0x005331F8  지도를 본다
    ///   0x00533210  돌아간다
    /// </code>
    /// 소지품·힌트·계약은 도시 커맨드에서 쓰던 창을 그대로 쓴다 — 원본도 한 창이다.
    /// "지도를 본다" 는 창이 한 겹 더 뜬다(<see cref="MapMenuBox"/>).
    /// </remarks>
    /// <summary>
    /// 바다 커맨드의 "기능" 에서 뻗는 창 — 게임 중단 · 게임 종료 · 취소.
    /// </summary>
    /// <remarks>
    /// <b>도시 안의 기능 창과 다르다.</b> 도시에서는 저장·로드·게임 종료·게임 재개가
    /// 나오는데(<see cref="GameSystemMenu"/>), 바다에서는 이 셋뿐이다 — 바다에서는
    /// 그냥 저장할 수 없고 <b>중단</b>으로만 적는다.
    /// <code>
    ///   0048b703  "게임 중단"                       0x0056FA38
    ///   0048b715  "게임 종료"                       0x0056FA48
    ///   0048b724  "취소"                            0x0056FA58
    ///   0048b731  창 제목 "기능"                     0x0056FA60
    ///   0048b75c  "지금 플레이하고 있는 원본을 중단하겠습니까?"   0x0056FA68
    ///   0048b779  "원본을 종료합니까?"                0x0056FA98
    /// </code>
    /// 예전에는 "기능" 이 곧바로 적고 마는 줄이었다.
    /// </remarks>
    private GameMenu SeaSystemMenuBox() => new("기능", null,
    [
        ("게임 중단", Suspend),
        ("게임 종료", () =>
        {
            if (!ConfirmDialog.Ask(CommandMenu.Window ?? this, "게임을 종료합니까?")) return;
            CommandMenu.Close();
            ReturnToTitle();
        }),
        ("취소", CommandMenu.Close),
    ]);

    /// <summary>
    /// "게임 중단" — 이 자리를 적고 첫 화면으로 돌아간다.
    /// </summary>
    /// <remarks>
    /// 원본도 중단은 <b>적고 나가는</b> 한 몸이다("이 시점에서 데이터를 저장하고 원본을
    /// 중단하겠습니다." <c>0x00568C80</c>). 적지 못했으면 나가지 않는다 — 나가 버리면
    /// 그 판이 그대로 사라진다.
    ///
    /// 적는 자리는 일반 세이브가 아니라 중단저장(<see cref="GameSave.SuspendPath"/>, 원본 <c>SAVEDATA.TMP</c>)이다 —
    /// 바다에서는 정식 저장이 안 된다. 도시에 들어가 있지 않으므로
    /// <see cref="Player.CityId"/> 가 -1 로 남는데, 그 값이 곧 "바다에서 적었다" 는 표시다.
    /// </remarks>
    private void Suspend()
    {
        var owner = CommandMenu.Window ?? this;
        // 바다에서는 <b>한 번만</b> 묻는다(0x0048B75B) — 「이 시점에서 데이터를 저장하고…」(0x00568C80)는
        // 도시 기능 창의 「중단」 줄(0x004A27D0) 말이다.
        if (!ConfirmDialog.Ask(owner, "지금 플레이하고 있는 게임을 중단하겠습니까?")) return;

        _game.Player.SetSeaCell(_host.SeaSpot);
        string error = _game.Save(suspended: true);   // 중단저장(0x004791D0)
        if (error.Length > 0)
        {
            NoticeDialog.Show(owner, $"기록하지 못했다 — {error}");
            return;
        }

        CommandMenu.Close();
        ReturnToTitle();
    }

    /// <summary>
    /// 「상륙」 차림표(<c>0x0048E5E0</c>) — 탐색(<c>0x00570D30</c>) · 보급(<c>0x00570D38</c>) ·
    /// 수리(<c>0x00570D40</c>) · 승선한다(<c>0x00570D48</c>) 넉 줄이고 제목은 「상륙」
    /// (<c>0x00570D58</c>)이다.
    /// </summary>
    /// <remarks>
    /// <b>「탐색」만 뭍에 올린다</b>(<c>0x0048E734</c>). 보급(<c>0x0048DC60</c>)과
    /// 수리(<c>0x0048E140</c>)는 배에 탄 채로 하고 차림표로 되돌아오며, 「승선한다」는 닫는다.
    /// </remarks>
    private GameMenu AshoreMenuBox()
    {
        // <b>창을 닫는 것은 차림표다</b> — 이름만 Close 라고 쓰면 게임 창이 닫혀 게임이 끝난다.
        void Shut() => CommandMenu.Close();

        return new GameMenu("상륙", null,
        [
            ("탐색", () =>
            {
                if (!_host.Land()) { Shut(); return; }
                _game.Bgm.Play(BgmPlayer.LandTrack);
                // 재해는 「상륙」 차림표를 열 때 이미 풀렸다 — 뭍에 오르면 곧바로 닫아 움직이게 둔다.
                Shut();
            }),
            ("보급", () => { Forage(); CommandMenu.Refresh(); }),
            ("수리", () => { RepairAshore(); CommandMenu.Refresh(); }),
            ("승선한다", Shut),
        ]);
    }

    private GameMenu InfoMenuBox() => new("정보", null,
    [
        // 함대좌표 칸에 지금 자리를 적는다 — 도시 안에서도 같다(CoordLine).
        ("함대정보", () => Info(() => FleetInfoDialog.Show(this, _game.Player, CoordLine(), _game.Items,
                                                        c => GameInfo.CargoLabel(_game, c),
                                                        (w, c) => GoodsInfoDialog.Show(w, _game, c.Kind, c.Shelf), _game))),
        // 부하가 있으면 원본처럼 누구를 볼지 먼저 묻는다 — 도시 창과 한 벌이다.
        ("인물정보", PersonInfo),
        // 설명문과 그림을 <b>같이 넘긴다</b> — null 로 두어 바다에서 연 소지품 창만
        // 그림도 설명도 없이 떴다(도시 창은 넘기고 있었다).
        ("소지품정보", () => Info(() => BelongingsDialog.Show(
            this, _game.Player, _game.Items, _game.ItemText, _game.ItemPictures,
            GameInfo.DiscoveryNames(_game), _game))),
        // 도시 커맨드(CityPicView.ShowHints)와 같은 창이다 — 보고까지 마친 힌트만 빼고, 고르면 설명을 편다.
        // 예전에는 발견만 한 힌트까지 빼는 딴 목록(GameInfo.HintNames)을 써서 바다에서는 비어 보였다(fb-ui-20).
        ("힌트정보", () => Info(() => ShowHints(this))),
        ("계약정보", () => Info(ShowContract)),
        // 원본 바다 「정보」에는 없는 두 줄 — 도시 커맨드의 「후원자 정보」 · 「작위 정보」와 같은 창이다.
        // 작위는 도시와 같이 모드 「작위」를 켰을 때만 선다.
        ("후원자정보", () => Info(() => ShowPatrons(this))),
        .. Engine.Town.Nobility.Enabled
            ? new (string, Action?)[] { ("작위정보", () => Info(() => PersonInfoDialog.ShowNobility(this, _game))) }
            : [],
        ("지도를 본다", () => CommandMenu.Push(MapMenuBox)),
        // 원본에 없는 줄 — 어디에 무엇이 있는지 한눈에 보는 발견물 지도(게임 항해지도는 표식을 안 찍는다).
        // 예전에는 햄버거에 있었다. 모드 「발견물 지도」를 켜야 선다.
        .. GameSettings.ShowDiscoveryMapMenu
            ? new (string, Action?)[] { (DiscoveryMapRow, () => Info(ShowDiscoveryMap)) }
            : [],
        // 「돌아간다」는 커맨드로 되짚지 않고 <b>커맨드 창을 통째로 닫는다</b> — 0x00425E40 이 돌아가면
        // 0x0048B636 → 0x0048B798 로 창이 끝난다.
        ("돌아간다", CommandMenu.Close),
    ]);

    /// <summary>
    /// 「지도를 본다」에서 뻗는 창 — 항해지도 · 주변지도 · 돌아간다.
    /// </summary>
    /// <remarks>
    /// 원본의 <c>0x0042602E</c> 자리다(<c>0x00533240</c> · <c>0x00533250</c> ·
    /// <c>0x00533260</c>, 창 제목 <c>0x00533270</c>).
    ///
    /// 둘은 아주 다른 그림이다. <b>항해지도</b>(<c>0x00416A00</c>)는 밝힌 자리만
    /// 드러나는 양피지 지도고, <b>주변지도</b>(<c>0x00416B60</c>)는 배 둘레를
    /// <c>(측량 + 2) / 16</c> 칸 걸음으로 크게 보며 알고 서 있는 도시와 이미 찾았거나 발표된
    /// 발견물의 그림 칸을 밝힌다. 둘 다 <see cref="SeaChartDialog"/> 가 낸다.
    ///
    /// 지도 창을 닫으면 <b>이 메뉴로 되돌아온다</b>(<c>0x0042617F</c>) — 창이 떠 있는 동안
    /// 커맨드 창은 감춰 둘 뿐 닫지 않는다. 멈춤은 커맨드 창이 떠 있는 동안 그대로 걸려 있다.
    /// </remarks>
    private GameMenu MapMenuBox() => new("지도를 본다", null,
    [
        ("항해지도", () => WithMenuHidden(CommandMenu.Window, () =>
            SeaChartDialog.ShowWorld(this, _host, _game.Player.Explored), holdNotes: true)),
        ("주변지도", () => WithMenuHidden(CommandMenu.Window, () =>
            SeaChartDialog.ShowAround(this, _host, _game.Discoveries, _game.Player,
                                      _game.CityVisible, SurveyLevel()), holdNotes: true)),
        ("돌아간다", CommandMenu.Pop),
    ]);

    /// <summary>
    /// 지도에 쓰는 측량술 — <c>0x0047CCA0(제독, 기능 7, 2, -1, -1, -1)</c> 의 <c>+0x5C</c>.
    /// </summary>
    /// <remarks>
    /// 원본은 제독과 <b>측량사 자리 부하</b>(부하 자리 2, <c>0x0047CCA0(7, 2, …)</c>) 가운데 높은 쪽을 쓴다.
    /// 부하 기능은 인물 표(<see cref="PersonTable"/>)에서 본다 — 부하 자료 쪽에는 기능이 없다.
    /// </remarks>
    private int SurveyLevel()
    {
        int best = _game.Player.LevelOf(Skill.Names[CityCoordinates.SurveySkill]);
        string mate = _game.Player.MateAt(CityCoordinates.SurveyorSlot);
        if (mate.Length > 0 && _game.World?.People.FirstOrDefault(r => r.Name == mate) is { } row
            && CityCoordinates.SurveySkill < row.Skills.Length)
            best = Math.Max(best, row.Skills[CityCoordinates.SurveySkill]);
        return best;
    }

    /// <summary>함대정보 판의 함대좌표 줄. 게임 말투 그대로 "북위 38도 서경 9도" 다.</summary>
    /// <remarks>
    /// 좌표는 <b>육분의</b>(아이템 <c>0x22</c>)를 지녀야 적힌다 — <c>0x0046F0F3</c> 이 <c>0x0047CE20(0x22)</c> 로 보고,
    /// 없으면 「함대좌표  위도 ---도  경도 ---도」(<c>0x00571320</c>)다. 빈 글을 넘기면 판이 그 줄을 세운다.
    /// 원본은 육분의만 보고 도시 안인지는 안 따진다(<c>0x0046F0E0</c>~<c>0x0046F1C9</c>) — 도시에서 늘 「---」던 것은 우리 잘못이었다(제보).
    /// </remarks>
    internal string CoordLine()
    {
        if (!_game.Player.Items.Contains(SextantItem)) return "";
        var (lat, lon) = _host.FleetLatLon;   // 뭍에서도 대 둔 함대 자리(버그 리포트 #90)
        // 도시 안인데 배 자리를 모르면 그 도시 자리로 적는다.
        if (_host.SeaBlocked && _host.SeaSpot == null && HereCell is var (x, y))
            (lat, lon) = (90.0 - y * 180.0 / WorldMapRenderer.CellH, x * 360.0 / WorldMapRenderer.UnfoldedW - 180.0);
        return $"{(lat >= 0 ? "북위" : "남위")} {Math.Abs(lat),3:F0}도" +
               $"  {(lon >= 0 ? "동경" : "서경")} {Math.Abs(lon),3:F0}도";
    }

    /// <summary>
    /// 계약 정보 판. 계약이 없으면 원본처럼 한 줄로 물린다.
    /// </summary>
    /// <remarks>판에 채울 것은 도시 창과 한 벌이다 — <see cref="GameInfo.ContractSheetOf"/>.</remarks>
    private void ShowContract()
    {
        var sheet = GameInfo.ContractSheetOf(_game);
        if (sheet.Contract == null)
        {
            NoticeDialog.Show(this, "계약을 맺지 않았습니다");
            return;
        }
        ContractDialog.Show(this, sheet.Contract, _game.Player.Date,
                            sheet.HintName, sheet.Found, sheet.Evidence,
                            _game.Sponsors?.FindByName(sheet.Contract?.Sponsor ?? "")?.Name);
    }

    /// <summary>
    /// 지도 아래 띠에 한마디 적는다. 원본이 창을 띄우지 않고 알리는 자리다.
    /// </summary>
    /// <remarks>도시 창처럼 이 창이 거느린 쪽에서도 부른다.</remarks>
    /// <summary>
    /// 하단 띠에 한 줄 적는다 — 원본처럼 <b>네 번 깜빡이고</b> 한참 뒤에 지워진다.
    /// </summary>
    /// <remarks>
    /// 띠 알림 객체(<c>0x00580C48</c>)의 한 틱이 <c>0x0040DE80</c> 이다.
    /// <code>
    ///   c = [+0xC0]
    ///   if (c &lt; 0x28)            ; 마흔 틱 동안
    ///       c++ ; if (c % 10 == 0) 다시 그린다      ; 열 틱마다 — 이것이 깜빡임이다
    ///   else
    ///       n = [+0xBC]           ; 적을 때 넘긴 값 x 20 (0x0040E15A, 5 를 넘기므로 100)
    ///       if (n) { n-- ; if (n == 0) 다시 그린다 } ; 다 세면 지운다
    /// </code>
    /// 곧 <b>마흔 틱 동안 열 틱마다 깜빡이고, 그 뒤 백 틱을 버티다 사라진다.</b>
    /// 적는 손(<c>0x0040E0A0</c>)은 적은 뒤 늘 소리 <c>0x1D</c> 를 낸다.
    ///
    /// 빈 글을 주면 그 자리에서 지운다.
    /// </remarks>
    public void Say(string text)
    {
        // 원본은 글을 넣기 앞서 통을 비운다(0x0040E0D7) — 그래서 통에는 <b>마지막 하나</b>만 남는다.
        if (text.Length > 0) _lastNote = text;
        SetNoteText(text);
        _note.Visibility = Visibility.Visible;
        if (_titleNote != null) _titleNote.Visibility = Visibility.Visible;
        _noteTick = 0;

        _noteTimer ??= new DispatcherTimerLite(TimeSpan.FromMilliseconds(100), NoteTick);
        if (text.Length == 0) _noteTimer.Stop();
        else _noteTimer.Start();
    }

    /// <summary>띠 알림이 깜빡이는 동안의 틱 수(<c>0x28</c>)와 한 번 깜빡이는 사이(10틱).</summary>
    private const int NoteBlinkTicks = 0x28, NoteBlinkEvery = 10;

    /// <summary>깜빡임이 끝난 뒤 버티는 틱 수 — 원본이 넘기는 5 에 20 을 곱한 값이다.</summary>
    private const int NoteHoldTicks = 100;

    private DispatcherTimerLite? _noteTimer;
    private int _noteTick;

    /// <summary>띠에 마지막으로 적은 글 — 띠를 눌러 다시 펴 볼 때 쓴다.</summary>
    /// <remarks>
    /// 원본은 글통(<c>+0xC4</c>)에 <b>마지막 하나만</b> 담는다 — <c>0x0040E0C0</c> 이 새 글을
    /// 넣기 앞서 통을 비우기 때문이다(<c>0x0040E0D7</c>). 띠가 흐려진 뒤에도 통은 그대로라
    /// 눌러 보면 나온다. 비우는 것은 띠를 감출 때뿐이다(<c>0x0040E060</c>).
    /// </remarks>
    private string _lastNote = "";

    private void SetNoteText(string text)
    {
        _note.Text = text;
        if (_titleNote != null) _titleNote.Text = text;
    }

    /// <summary>
    /// 띠를 눌러 마지막 알림을 다시 편다(<c>0x0040DE30</c>).
    /// </summary>
    /// <remarks>
    /// <code>
    ///   0040de38  누름이면
    ///   0040de3d  글통에 글이 있으면(+0xB8 비트 0)
    ///   0040de64  0x0049E3E0(0, "Information"(0x00535C84), "%s"(0x0052F858), 글)
    /// </code>
    /// 제목이 한글이 아니라 <b>Information</b> 이다 — 원본 그대로 둔다.
    /// </remarks>
    private void ReadNote()
    {
        if (_lastNote.Length == 0) return;
        NoticeDialog.Show(this, _lastNote, "Information");
    }

    private void NoteTick()
    {
        _noteTick++;

        if (_noteTick <= NoteBlinkTicks)
        {
            // 열 틱마다 한 틱을 비운다 — 원본이 그 자리에서 띠를 다시 그리며 깜빡이는 것이다.
            var visibility = _noteTick % NoteBlinkEvery == 0
                ? Visibility.Hidden
                : Visibility.Visible;
            _note.Visibility = visibility;
            if (_titleNote != null) _titleNote.Visibility = visibility;
            return;
        }

        _note.Visibility = Visibility.Visible;
        if (_titleNote != null) _titleNote.Visibility = Visibility.Visible;
        if (_noteTick < NoteBlinkTicks + NoteHoldTicks) return;

        SetNoteText("");
        _noteTimer?.Stop();
    }

    /// <summary>정보 판 하나를 띄운다 — 커맨드 창은 접고, 배는 세워 둔 채다.</summary>
    /// <summary>얻은 힌트를 늘어놓고, 한 줄을 고르면 그 이야기를 편다 — 도시 쪽과 한 벌이다.</summary>
    private void ShowHints(Window owner)
    {
        var player = _game.Player;
        var ids = _game.Discoveries?.LiveHints(player) ?? [.. player.Hints.Order()];

        // 계약 진행 창에서 열면(책 단추 · H) 그 창이 보이던 계약 힌트를 골라 둔다(요청).
        int start = owner is QuestHelperDialog && player.Contract is { } deal ? ids.ToList().IndexOf(deal.Hint) : -1;

        // 모드 「향상된 힌트 보기」 — 목록과 설명을 한 창에 나란히.
        if (HintBrowserDialog.IsOn(_game.Player)) { HintBrowserDialog.Show(owner, _game, ids, Math.Max(0, start)); return; }

        while (true)
        {
            // 정보 제공 등급 「상세」면 이름 아래에 그 힌트가 가리키는 발견물을 단다.
            int at = ListPickDialog.Pick(owner, [.. ids.Select(id => _game.HintName(id))],
                                         subtitles: [.. ids.Select(_game.HintDiscoveryNames)],
                                         rightTexts: [.. ids.Select(id => _game.Hints?.Find(id) is { } hint
                                             ? _game.Hints.CategoryOf(hint.Category) : "")],
                                         preselect: start);
            if (at < 0 || at >= ids.Count) return;
            if (_game.Hints?.Find(ids[at]) is not { } hint) return;
            start = at;

            HintDetailDialog.Show(owner, hint, _game.Hints.CategoryOf(hint.Category),
                                  player.Fame, _game.MateSpeaks, player.Contract?.Hint == hint.Id);
        }
    }

    /// <summary>
    /// 정보 판 하나를 띄운다. 판을 닫으면 <b>정보 목록으로 되돌아온다</b> — 원본 0x00425E40 은 「돌아간다」(6)를
    /// 고를 때까지 목록을 되풀이한다(0x004261E6). 판이 떠 있는 동안 커맨드 창은 감춰 둘 뿐이라 멈춤도 그대로다.
    /// </summary>
    private void Info(Action show) => WithMenuHidden(CommandMenu.Window, show);

    /// <summary>
    /// 인물정보 — 부하가 있으면 <b>이 창 위에 한 겹</b>을 쌓아 누구를 볼지 묻는다.
    /// </summary>
    /// <remarks>
    /// <b>먼저 닫으면 안 된다.</b> 커맨드 창은 점으로 오므라든 뒤에 닫히는데
    /// (<c>MenuWindow.CloseZoomed</c>), 그 사이에 겹을 쌓으면 쌓은 겹이 닫히는 창에 실려
    /// <b>그대로 같이 닫힌다</b> — 「인물정보를 눌러도 아무것도 안 열리던」 것이 이것이다.
    /// 부하가 없을 때는 물을 것이 없으니 예전처럼 곧장 판을 낸다.
    /// </remarks>
    private void PersonInfo() =>
        // 판이 떠 있는 동안 커맨드 창은 감춰 둘 뿐이라 멈춤도 그대로 걸려 있다.
        PersonInfoMenu.Show(this, _game, CommandMenu);

    /// <summary>해상 커맨드 창. 하나만 띄운다.</summary>
    private GameMenuHost? _commandMenuHost;

    private GameMenuHost CommandMenu
    {
        get
        {
            if (_commandMenuHost != null) return _commandMenuHost;
            _commandMenuHost = new GameMenuHost(this);
            // 메뉴가 떠 있는 동안은 원본을 멈춘다. 닫히면 다시 흐른다 — 다만
            // <b>남의 멈춤을 밟지 않는다</b>.
            //
            // 커맨드 창은 점으로 오므라든 뒤에 닫히므로(GameMenuHost.Close 의
            // CloseZoomed) 이 알림이 <b>한 박자 늦게</b> 온다. 그 사이에
            // 「…에 들어간다」가 이미 EnterCity 로 들어가 멈춤을 새로 잡았는데
            // 여기서 무턱대고 풀어 버리면, 성문 창이 떠 있는 채로 말이 계속 달려
            // 대륙 끝까지 가 있었다.
            _commandMenuHost.Closed += () =>
            {
                if (_asking || _host.SeaBlocked) return;
                _host.Paused = false;
            };
            return _commandMenuHost;
        }
    }

    /// <summary>도시에 다가가면 한 번 물어본다. 떠났다 다시 와야 또 묻는다.</summary>
    private void CheckPort()
    {
        // 멈춰 있으면(커맨드 창) 아무것도 묻지 않는다 — 멈춘 동안 창이 겹쳐 뜨면 안 된다.
        if (_asking || _host.Paused) return;

        // 배는 항구 칸으로, 말은 도시 칸으로 잰다. 원본도 그렇게 갈라 본다.
        bool byLand = _host.IsOnLand;
        // 바다면 항구(건물 0), 뭍이면 성문(건물 10)이 있어야 묻는다(0x0048DA19 가 [0x005B61B4] 로 갈라 본다) —
        // 안 가리면 로마 같은 항구 없는 도시 곁을 배로 지나도 「항구로 들어가겠습니까」가 떴다.
        int door = byLand ? GateCode : HarborCode;
        int city = _host.TownsAt().FirstOrDefault(t => _game.CityRows?.HasBuilding(t, door) ?? true, -1);
        // 목적지 도시를 걸어 둔 자동항해 — 손으로 몰거나 막혀서 꺼졌으면 걸어 둔 것도 지운다.
        if (_sailTo >= 0 && !_host.AutoSailing) _sailTo = -1;
        if (city < 0) { _askedCity = -1; return; }      // 도시를 벗어났다
        if (city == _askedCity) return;                 // 이미 물어본 도시다
        // 가는 길에 스치는 딴 항구는 묻지 않는다 — 물음창이 뜰 때마다 배가 서면 자동이 아니다.
        bool bound = _sailTo >= 0 && !byLand;
        if (bound && city != _sailTo) return;
        // 도시가 아니라 자리로 건 자동이동(세계지도 「여기로 자동이동」 · 발견물 지도 Shift+오른쪽 · 뭍 자동이동)도 스치는 도시는
        // 묻지 않는다 — 세비야에서 지중해로 가다 세우타에 걸려 입항 물음이 떴다(버그 리포트 #74). 멎은 뒤 그 자리가 도시면 그때 묻는다.
        if (_sailTo < 0 && _host.AutoSailing) return;
        _askedCity = city;

        var name = _game.CityName(city);
        // 물음창이 떠 있는 동안 배가 계속 가면 대답할 새가 없다.
        _asking = true;
        _host.Paused = true;
        bool inCity = false;
        try
        {
            // 원본도 그냥 물음창이다 — 짙은 밤색 판에 흰 글씨, 아래에 YES/NO 둘.
            // 배면 "항구로", 말이면 "도시로" 로 갈아 낸다(문구는 하나다).
            //
            // 묻는 것이 먼저다. 원본도 이 자리(0x004687EC)에서 대원 대사까지 낸 다음에야
            // 출입여부를 본다(0x004687FD) — 들어가겠다고 해야 적대 차림표가 뜬다.
            // (「제독, 도시가 보입니다!」는 여기가 아니라 <b>도시를 처음 알아볼 때</b> 나온다 —
            //  SpotCities 로 옮겼다.)
            string where = byLand ? "도시" : "항구";

            // 걸어 둔 목적지에 닿았다 — 자동항해를 끄고 닻을 내린 뒤, 손으로 다가갔을 때처럼 묻는다.
            if (bound) { _sailTo = -1; _host.StopAutoSail(); _host.DropAnchor(); }
            // <b>피로도가 60 이상이면 말이 다르다</b>(0x0048DBCA) — 물음인 것은 같다.
            if (!ConfirmDialog.Ask(this, _game.Player.Fatigue >= TiredToRest
                    ? $"[{name}]의 {where}입니다. 모두 지쳐 있으니 {where}로 들어갑시다."
                    : $"[{name}]의 {where}로 들어가겠습니까?")) return;

            // 막힌 도시면 여기서 공격·잠입·교섭·떠난다가 뜬다(0x00468804).
            if (!PassGate(city, name, byLand)) return;

            // 다가가서 들어가는 길도 커맨드로 들어가는 길(EnterCity)과 같이 도착을 치른다 — 예전에는 이 길이
            // 재해를 안 풀어 쥐가 남아 있다가 다음 상륙 때에야 「없어졌다」고 떴다.
            Arrive(city);
            _host.EnterPort(name);
            inCity = ShowCityPicture(city, name);
        }
        finally
        {
            // 도시 창이 열렸으면 그 창이 닫힐 때 푼다(그동안 배는 서 있는다).
            if (!inCity)
            {
                _host.Paused = false;
                _asking = false;
            }
        }
    }

    /// <summary>
    /// 걸어서 대 둔 배 곁에 닿으면 한 번 승선을 묻는다 — 원본에 없는 물음이다. 원본은 커맨드 창의 「승선」 줄로만
    /// 오르는데(<c>0x0048B3ED</c>), 글쇠로 걷는 분은 배에 닿아도 아무 것도 안 떠 오를 길을 못 찾았다.
    /// 도시에 다가갈 때 묻는 것(<see cref="CheckPort"/>)과 같은 꼴로, 아니오면 떠났다 다시 와야 또 묻는다.
    /// </summary>
    private void CheckBoard()
    {
        if (!_host.IsOnLand) { _askedBoard = true; return; }
        if (!_host.IsNearMoor(2)) { _askedBoard = false; return; }
        if (_askedBoard || _asking || _host.Paused) return;
        _askedBoard = true;

        _asking = true;
        _host.Paused = true;
        try
        {
            if (ConfirmDialog.Ask(this, "배에 승선하겠습니까?") && _host.Embark())
                _game.Bgm.Play(SeaTrackHere());
        }
        finally
        {
            _host.Paused = false;
            _asking = false;
        }
    }

    /// <summary>
    /// 커맨드로 고른 도시에 들어갈지 한 번 묻는다(<c>0x0048B4F8</c>).
    /// </summary>
    /// <remarks>
    /// 다가갈 때 뜨는 물음(<see cref="CheckPort"/>)과는 <b>글이 다르다</b> —
    /// 이쪽은 <c>0x0056FA20</c> 「[%s]에 들어갑니다」다.
    /// </remarks>
    private void AskEnterCity(int city)
    {
        _asking = true;
        _host.Paused = true;
        bool ok;
        try { ok = ConfirmDialog.Ask(this, $"[{_game.CityName(city)}]에 들어갑니다"); }
        finally { _host.Paused = false; _asking = false; }

        if (ok) EnterCity(city);
    }

    /// <summary>
    /// 묻지 않고 그 도시로 들어간다 — 커맨드의 "…에 들어간다" 가 부른다.
    /// </summary>
    /// <remarks>
    /// 다가갈 때 한 번 묻는 <see cref="CheckPort"/> 와 들어가는 대목은 같다. 다만 이쪽은
    /// 이미 고른 뒤라 다시 묻지 않고, 그 도시를 물어본 것으로 적어 둔다 — 안 그러면 도시
    /// 창을 닫자마자 물음창이 또 뜬다.
    /// </remarks>
    private void EnterCity(int city)
    {
        Arrive(city);
        if (_asking) return;

        _askedCity = city;
        var name = _game.CityName(city);
        _asking = true;
        _host.Paused = true;
        bool inCity = false;
        try
        {
            // 커맨드로 곧장 들어가도 문은 같다 — 적대 도시면 차림표부터다.
            if (!PassGate(city, name, byLand: _host.IsOnLand)) return;

            _host.EnterPort(name);
            inCity = ShowCityPicture(city, name);
        }
        finally
        {
            if (!inCity)
            {
                _host.Paused = false;
                _asking = false;
            }
        }
    }

    /// <summary>
    /// 도시에 들어선 그 자리에서 <b>자동저장</b> 한다 — 모드 창에서 켰을 때만이다.
    /// </summary>
    /// <remarks>
    /// 원본에 없는 것이다. 배로 입항하든 뭍으로 성문을 지나든 이 자리를 거치므로 <b>항구가
    /// 없는 내륙 마을</b>에서도 적힌다. 적는 자리는 <see cref="Engine.GameSave.AutoDirectory"/> 의 칸들이라
    /// 손으로 적어 둔 <c>SAVEDATA.CDS</c> 는 안 건드린다. 적다 넘어져도 게임은 그대로
    /// 굴러가야 하므로 띠에 한 줄만 남기고 지나간다.
    /// </remarks>
    private void AutoSaveHere()
    {
        if (!GameSettings.AutoSaveOnPort) return;
        // 하드코어는 자동저장도 안 한다 — 원본처럼 시설에서 손으로 적은 것만 남는다.
        if (_game.Player.Hardcore) return;

        string error = _game.AutoSave();
        Say(error.Length == 0 ? "자동저장했습니다" : $"자동저장하지 못했습니다 — {error}");
    }

    /// <summary>
    /// 함대의 전염병이 마을에 옮는다 — 상태가 통상일 때만 전염병이 된다(<c>0x00477124</c>).
    /// </summary>
    /// <remarks>
    /// 원본은 입항의 열흘을 흘린 뒤, 병을 풀기(<c>0x00476F50</c>) 전에 이것을 본다. 말은 얼굴 없는 창이다.
    /// 원본은 옮은 병이 영영 안 풀린다 — 상태를 바꾸는 곳이 시작 표(0x00429AB6) · 세이브(0x00429BD4) ·
    /// 역사 대본(0x00409BBF) · 여기 넷뿐이다. 수십 년이 지나도 그대로라 이 리메이크는
    /// <see cref="Game.PlagueMonths"/> 달 뒤 가라앉힌다(<see cref="Game.CatchUpMonths"/>).
    /// </remarks>
    private void SpreadPlague(int city)
    {
        if (_game.Rates.StateOf(city) != CityState.Normal) return;
        _game.Player.SpreadPlague(city, CityHistory.MonthKey(_game.Player.Date.Year, _game.Player.Date.Month));
        NoticeDialog.Show(this, CityState.SpreadWord);
    }

    /// <summary>
    /// 후원자의 나라가 망했다는 소문을 입항한 항구에서 듣고 계약이 깨진다(<c>0x00476F50</c>).
    /// </summary>
    /// <remarks>
    /// <code>
    ///   계약 중 · 항구 사람과 말이 3 으로 통함(0x00468F70, 제독·부관 자리 0·3) · 이 도시 나라 출입여부가 2 가 아님
    ///   · 후원자 나라 형편(0x005859C0+나라*16 +4) 이 2(멸망, HIST_EV 22 00)
    ///   → 항구 사람 · 감찰관 · 항구 사람 · 부관 네 마디, 계약 파기(0x00477050), 「%s와의 계약은 파기되었습니다!」
    /// </code>
    /// 원본 한국어판은 이 다섯 줄이 일본어(Shift-JIS) 그대로라 깨져 나온다. 뜻을 옮겨 한국어로 넣었다.
    ///
    /// <b>후원자가 앉는 건물이 역사 대본으로 사라졌을 때</b>도 같은 길로 깬다 — 원본에 없는 것이다(버그 리포트 #6).
    /// 1507년 5월 HIST_EV 파트 31 이 제노바(28)를 프랑스(3)에 넘기면서 건물 비트 2(자노·프레고소의 총독부)를 끄는데,
    /// 제노바 공화국(6)은 멸망(<c>22 00</c>)으로 적히지 않아 위 조건이 안 걸린다. 그러면 1523년 11월 파트 52 가 되돌릴 때까지
    /// 보고할 곳도 없고, 딴 후원자를 설득하면 감찰관이 「보고하라」며 막아(<c>0x0044FC80</c>) 판이 묶였다.
    /// 원본도 그렇게 묶이지만 막다른 길이라 소문 첫 마디만 「넘어갔다」로 바꿔 계약을 푼다.
    /// </remarks>
    private void CheckSponsorFallen(int city)
    {
        var player = _game.Player;
        if (player.Contract is not { } deal) return;
        if (_game.Sponsors?.FindByName(deal.Sponsor) is not { Nation: >= 0 } sponsor) return;
        _game.CatchUpMonths();
        bool fell = player.IsNationFallen(sponsor.Nation);
        bool seatGone = !fell && sponsor.City >= 0
                        && !(_game.CityRows?.HasBuilding(sponsor.City, Local.Helpers.SponsorTable.SeatOf(sponsor)) ?? true);
        if (!fell && !seatGone) return;

        int nation = _game.CityRows?.NationOf(city) ?? -1;
        if (Standoff.EntryOf(player, _game.Nations, nation) == 2) return;

        // 항구 사람 말(그 나라 말)을 제독·부관 가운데 누군가 막힘없이(3) 해야 소문을 알아듣는다.
        int language = _game.Nations?.Find(nation)?.Language ?? -1;
        if (language is >= 0 and < 14)
        {
            int best = player.TongueOf(Skill.Languages[language]);
            foreach (int slot in Engine.Town.KeeperTongue.RelaySlots)
            {
                string mate = player.MateAt(slot);
                if (mate.Length > 0 && _game.World?.People.FirstOrDefault(r => r.Name == mate) is { } row)
                    best = Math.Max(best, row.Languages[language]);
            }
            if (best < 3) return;
        }

        int culture = _game.CityRows?.CultureOf(city) ?? 0;
        var port = _game.SpeakerFace(0, culture);
        var inspector = _game.Faces?.TryGetBgra(Inspector.Face, female: false);
        string fallen = _game.Nations?.Find(sponsor.Nation)?.Name ?? "";

        _asking = true;
        _host.Paused = true;
        if (fell)
            TalkDialog.Say(this, port, "", $"어이, 자네 들었나? {fallen}{GameUi.Josa(fallen, "이", "가")} 멸망했다는 소문이야.");
        else
        {
            string seat = CityNames.Of(sponsor.City);
            string taker = _game.Nations?.Find(_game.CityRows?.NationOf(sponsor.City) ?? -1)?.Name ?? "";
            TalkDialog.Say(this, port, "", taker.Length > 0 && taker != fallen
                ? $"어이, 자네 들었나? {seat}{GameUi.Josa(seat, "이", "가")} {taker} 손에 넘어갔다는 소문이야."
                : $"어이, 자네 들었나? {seat}의 {deal.Sponsor}{GameUi.Josa(deal.Sponsor, "이", "가")} 자리에서 쫓겨났다는 소문이야.");
        }
        TalkDialog.Say(this, inspector, "", "그, 그럴 수가, 말도 안 돼! 네놈 그 이야기를 누구한테서 들었나!?");
        TalkDialog.Say(this, port, "", "자네들과 같은 뱃사람이지. 거짓말이라고 생각하면 직접 확인해 보게!");
        TalkDialog.Say(this, MateFace(), "", "이럴 수가. 이래서는 계약은 없던 일이 되겠군요.");
        player.EndContract();
        NoticeDialog.Show(this, $"{deal.Sponsor}{GameUi.Josa(deal.Sponsor, "과", "와")}의 계약은 파기되었습니다!");
        _host.Paused = false;
        _asking = false;
    }

    /// <summary>
    /// 그 도시의 문을 지난다 — 적대 도시면 차림표를 내고, 들어가도 되면 참.
    /// </summary>
    /// <remarks>
    /// 원본은 입항을 시도할 때 문을 <b>두 번</b> 본다(<c>0x00468790</c>).
    /// <code>
    ///   468804  그 나라 적대도 &gt; 0        →  적대 차림표 0x004A56F0
    ///   46882C  트루데시야스 조약에 막힘   →  같은 차림표 0x0046ABB0
    /// </code>
    /// 교섭·잠입으로 뚫어도 <b>그때 한 번</b>이다 — 성공 갈래(<c>0x004A5669</c> · <c>0x004A53DC</c>)는 남는 것을
    /// 아무것도 적지 않아 다음에 오면 차림표가 또 뜬다. 공략에 이기면 도시가 제 나라로 넘어와 그 뒤로는 안 막힌다.
    ///
    /// <b>적대도는 오를 일이 없다</b> — 원본에서도 켤 때는 죄다 0 이고(<c>0x005859C0</c> 은 <c>.bss</c> 다),
    /// 나라 레코드 <c>+0x0C</c> 에 <b>쓰는 코드가 EXE 어디에도 없다</b>(레코드 포인터를 내는 <c>0x00429D40</c> 과
    /// <c>0x005859C0</c> 을 더하는 자리 열일곱 곳 뒤를 다 훑어도 읽기뿐이다). 읽는 것은 <c>0x00429D90</c> 하나다.
    /// 그래서 이 문이 실제로 닫히는 것은 <b>조약</b> 쪽뿐이다 — 적대 갈래는 세이브에 값이 실려 올 때만 산다.
    /// </remarks>
    private bool PassGate(int city, string name, bool byLand)
    {
        int nation = _game.CityRows?.NationOf(city) ?? -1;
        int entry = Standoff.GateEntryOf(_game.Player, _game.Nations, nation, _game.FlagNation);   // 후원자 나라는 연다(#141)
        bool angry = nation >= 0 && Standoff.Barred(entry, byLand);
        bool treaty = Standoff.TreatyBars(_game.Player.Date.Year, _game.FlagNation, nation);   // 계약 중이면 후원자 나라(0x005B394C)
        if (!angry && !treaty) return true;

        // 조약 쪽은 무엇에 막혔는지를 먼저 이른다(0x0046A6C0) — <b>문지기가 얼굴을 걸고</b>
        // 말하고, 마을(0x00552208)과 항구(0x00552240)의 글이 다르다. 원본은 도시 그림이 펴진 뒤에(0x0046ABB0 이 도시 화면 위에서)
        // 말하므로 HostileCityMenu 가 그림을 편 다음 부른다 — 예전에는 그림보다 먼저 지도 위에 떴다(버그 리포트 #19).
        Action<Window>? treatyLine = null;
        if (treaty && !angry)
        {
            string theirs = _game.Nations?.Find(nation)?.Name ?? "";
            string mine = _game.FlagNationName;   // 0x0046A6C0 — 계약 중이면 후원자 나라 이름
            int culture = _game.CityRows?.CultureOf(city) ?? 0;
            var gate = _game.SpeakerFace(Standoff.GateSpeaker(byLand), culture);
            // 문지기 말이다 — 대사 창이 말 수준만큼 뭉개고 부관 · 통역이 옮긴다(HostileCityMenu.Run 이 GateListener 를 걸어 둔 채 부른다).
            treatyLine = owner => TalkDialog.Say(owner, gate, "", byLand
                ? string.Format(Standoff.TreatyWord, Standoff.TreatyName, mine)
                : string.Format(Standoff.TreatyPortWord, theirs, Standoff.TreatyName, mine));
        }

        // 도시 그림이 펴지는 동안은 이미 도시에 닿은 것이다 — 지도에 남색 막을 씌운다.
        // 그림을 못 여는 판이면 차림표만 뜨므로 막도 씌우지 않는다.
        bool veiled = _game.CityPics != null;
        if (veiled) SetInCity(true);
        // 도시에 닿았으니 비·눈도 그친다(0x0048EACA) — 들어가는 길(ShowCityPicture)만 거두고 있어서,
        // 성문에서 잡히면 성문 창 위로 빗줄기가 계속 내렸다.
        EndWeather();

        var end = HostileCityMenu.Run(this, _game, city, name, byLand, MapAreaOnScreen(),
                                      byTreaty: treaty && !angry, opening: treatyLine);

        // 성문 앞에서는 막이 씌워지고 그 도시 곡이 돌았다. 못 들어가고 물러서면 되돌린다 —
        // 들어갔으면 ShowCityPicture 가 막도 곡도 제 것으로 다시 건다.
        if (!end.Entered)
        {
            if (veiled) SetInCity(false);
            _game.Bgm.Play(_host.IsOnLand ? BgmPlayer.LandTrack : SeaTrackHere());
        }

        if (end.GameOver)
        {
            GameOver(end.Picture);
            Dispatcher.BeginInvoke(ReturnToTitle);
            return false;
        }

        return end.Entered;
    }

    /// <summary>
    /// 바다에서 날이 가게 한다. 하루가 넘으면 사건을 굴린다.
    /// </summary>
    /// <remarks>
    /// 원본은 <b>고리를 한 바퀴 돌 때마다</b> 발밑 칸의 눈금을 하나 붙이고, 마흔여덟
    /// 눈금이 하루다(<c>0x0048EF7D</c> → <c>0x0044AF90</c> 의 <c>cmp eax, 0x30</c>).
    /// 붙이는 자리가 고리 안이라 조건이 없다 — <b>칸을 넘든 안 넘든</b> 한 바퀴에 하나다.
    ///
    /// <b>칸마다 붙이던 것이 틀렸다.</b> 한 걸음은 한 칸이 아니다. 뭍은
    /// <see cref="Sailing.LandSpeed"/> 가 2 라 걸음이 <c>(3x2+54)/10/16 = 0.375</c>칸이고,
    /// 그래서 한 칸에 걸음이 <b>2.67</b> 번 든다. 육지(눈금 2)라면 칸마다 5.3눈금이라
    /// 하루에 아홉 칸 남짓인데, 칸마다 2눈금만 붙이면 스물넉 칸이 되어 <b>날이 세 배 가까이
    /// 빨리 갔다</b> — 세비야에서 톨레도(스물한 칸)까지가 사흘이 아니라 하루였던 것이
    /// 이것이다.
    ///
    /// 바다도 같이 바로잡힌다. 걸음이 배의 이동값에 딸리므로 <b>느린 배는 같은 거리에
    /// 날이 더 든다</b> — 칸마다 세던 동안에는 배가 아무리 느려도 하루에 마흔여덟 칸이었다.
    ///
    /// 마을에 들어가 있거나 멈춰 있는 동안에는 날이 안 간다 — 그때는 걸음도 안 는다.
    /// </remarks>
    private void PassTime()
    {
        // 도시 안에서도 고리는 돈다(<see cref="WorldMapHost.Ticks"/>). 그 바퀴를 여기서 버리지 않으면 도시를
        // 나서는 첫 틱에 밀린 바퀴가 한꺼번에 날로 넘어간다 — 성문을 나서자마자 이틀이 가 규율이 8 깎였다.
        if (_asking || _host.Paused || _host.SeaBlocked) { _steps = _host.Ticks; return; }

        // <b>닻을 내려도 날은 간다</b> — 원본은 자리만 안 옮기고(0x0048D14F) 칸 눈금은
        // 조건 없이 쌓는다(0x0048EF64 → 0x0044AF90). 그래서 서 있어도 식량·물·피로가 흐른다.
        // 지난번에 세고 나서 고리를 몇 바퀴 돌았는지. 게임 고리 한 바퀴가 한 눈금이다.
        long walked = _host.Ticks;
        int since = (int)Math.Min(walked - _steps, MaxCatchUp);
        if (since <= 0) { _steps = walked; return; }
        _steps = walked;

        // 무리가 붙는 주사위는 날이 아니라 걸음마다 굴린다 — 원본도 고리 한 바퀴에 한 번이다.
        // 이번 틱에 보이는 배가 새로 붙었으면 굴리지 않는다(0x0048C126).
        if (!_host.IsOnLand && !_folkEntered) CheckEncounter(since);
        // 육지의 무리도 걸음마다다(0x0048EF18 → 0x0048BE80) — 평지면 하루가 스물네 걸음이다. 게임이 끝났으면 날을 안 센다.
        else if (_host.IsOnLand && !_folkEntered && CheckLandParty(since)) return;

        _ticks += since * TerrainTable.TicksOfClass(_host.TerrainClass);
        if (_ticks < TerrainTable.TicksPerDay) return;

        // 한 번에 여러 날이 넘어갈 수 있다 — 사막처럼 눈금이 굵은 데를 지날 때다.
        int days = _ticks / TerrainTable.TicksPerDay;
        _ticks -= days * TerrainTable.TicksPerDay;

        // 날을 다 보낸 뒤 이레째 날이거나 이레 넘게 흘렀으면 바람을 다시 흔든다(0x0044B25F → 0x00424E50).
        // 앞에서 걸어 두면 이 고리가 끝나고 처음 읽을 때 새로 굴린다.
        int serialAfter = Engine.Town.Vitality.DaySerial(_game.Player.Date.AddDays(days));
        if (days >= 7 || serialAfter % 7 == 0) _host.ShiftWind();

        for (int i = 0; i < days; i++)
        {
            // 새 도시가 섰으면 알린다 — 날이 간 뒤라야 그 달로 넘어간 것이 보인다.
            TellFounded();

            // 뭍은 따로 센다 — 보급도 항해일도 없고 여행비와 규율만 움직인다.
            if (_host.IsOnLand)
            {
                PassLandDay();
                PassVitalityDay();
                // 선원 0 검사는 뭍의 하루 뒤에도 돈다(0x00475A2C 는 뭍 갈래 뒤에 있다).
                if (CrewGone()) return;
                continue;
            }

            // 차례는 원본 하루(0x0044B18A ~ 0x0044B23E) 그대로다 — 제독 컨디션(0x0047CE80)이 먼저,
            // 그 다음 0x00475470 안에서 보급 · 피로 · 규율 · 바다 사건 · 재해 피해 · 선원 0 검사, 하루 사건(0x00426E80)이 끝이다.
            _game.Player.PassDayAtSea();
            RollWeather();

            // 제독 HP 도 닳는다 — 이레마다·병마다(0x0047CEE0).
            PassVitalityDay();

            var (lat, _) = _host.ShipLatLon;
            Tell(SeaEvents.PassDay(_game.Player, lat, _game.Random, FleetLevel(Skill.Sailing)));
            PassSeaMorale();
            CheckSeaEvent();

            // 서 있는 재해가 날마다 해를 끼친다 — 쥐는 식량을, 병은 선원을(0x00474DA0).
            // 보급 문턱(사흘치 · 바닥) 말은 하루치를 먹은 PassDay 에서만 셌다 — 쥐가 갉아 먹어 문턱을 넘으면
            // 아무 말도 없었다. 쥐가 먹은 뒤에도 같은 잣대로 한 번 더 본다.
            int foodBefore = _game.Player.SupplyUnitsOf(SupplyKind.Food);
            SeaEvents.Ail(_game.Player, _game.Random, MateSheetAt);
            TellRatFood(foodBefore);
            TellCrewShort();

            if (CrewGone()) return;
            CheckSeaDailyEvent();
        }
    }

    /// <summary>
    /// 쥐가 식량을 갉아 먹어 문턱을 넘었으면 보급 말을 낸다 — 「식량이 얼마 남지 않았습니다」(사흘치 밑) ·
    /// 「바닥을 드러내고 있습니다」(0). 하루치 셈(<see cref="SeaEvents.PassDay"/>)과 같은 잣대다.
    /// </summary>
    private void TellRatFood(int before)
    {
        int after = _game.Player.SupplyUnitsOf(SupplyKind.Food);
        if (after >= before) return;
        int warn = Supply.DailyUse(_game.Player.Crew) * Supply.LowDays;
        bool low = before >= warn && after < warn && after > 0;
        bool empty = before > 0 && after <= 0;
        if (low || empty) Tell(new SeaEvents.Day(false, low, false, empty, 0, 0, 0));
    }

    /// <summary>
    /// 선원이 다 죽었으면 게임이 끝난다 — 하루 셈 끝에 도시 밖이고 선원 합이 0 이면
    /// <c>0x0044AF40(0x5A4D18, 1)</c> 로 GAME OVER 다(<c>0x00475A2C</c>). 바다든 뭍이든 본다.
    /// </summary>
    private bool CrewGone()
    {
        if (_game.Player.Ships.Count == 0 || _game.Player.Crew > 0) return false;
        _host.Paused = true;
        _asking = true;                      // 창이 떠 있는 동안 하루 셈이 다시 안 돌게
        GameOver(GameOverDialog.FleetLost);   // 까닭 1
        _asking = false;
        Dispatcher.BeginInvoke(ReturnToTitle);
        return true;
    }

    /// <summary>
    /// 항해가 끝났다 — 상륙하거나 마을에 들었다. 서 있던 재해가 풀리고 항해일수가 0 이 된다.
    /// </summary>
    /// <remarks>
    /// 원본은 항해일수(<c>0x005A4D40</c>)와 재해 비트(<c>0x005B39FC</c>)를 늘 함께 0 으로 둔다.
    /// 그중 <c>0x0048E5E0</c> 은 풀기 전에 서 있던 재해마다 부관이 한 줄씩 말한다.
    /// 세 자리 가운데 어느 것이 상륙·입항인지는 아직 이름표를 안 붙여, 둘 다 말하게 둔다.
    /// </remarks>
    /// <returns>부관이 한 마데이라도 했으면 참 — 서 있던 재해가 있었다는 뜻이다.</returns>
    /// <summary>
    /// 마을에 닿았다 — 입항·성문 어느 길로 들든 한 번 치른다. 전염병을 옮기고, 멸망한 후원자 소식을 듣고,
    /// 항해가 끝나 쥐·병이 <b>말 없이</b> 풀린다.
    /// </summary>
    private void Arrive(int city)
    {
        // 전염병 걸린 함대가 통상인 마을에 들면 마을에 옮는다(0x00477124) — 병이 풀리기 전에 본다.
        if (_game.Player.Has(SeaAilment.Plague)) SpreadPlague(city);
        // 그 다음, 후원자의 나라가 멸망했으면 이 항구에서 소문을 듣고 계약이 깨진다(0x00476F50).
        CheckSponsorFallen(city);
        // 잃은 모국의 수도에 들면 부관이 망명할 곳을 일러 준다 — 망명할 때까지 들 때마다.
        TellHomelandLost(city);
        // 마을에 닿으면 항해가 끝난다 — 쥐·병이 풀린다. 입항에서는 부관이 말하지 않는다.
        EndVoyage(speak: false);
    }

    /// <summary>
    /// 역사 대본이 모국의 수도를 넘겼으면(1507년 5월 제노바 → 프랑스) 그 도시에 들 때마다 부관이 형편을 알리고
    /// 새 주인 나라의 수도로 가 망명하라고 일러 준다(<see cref="Engine.Town.Exile.Refuge"/>). 원본에 없는 말이다(요청).
    /// </summary>
    private void TellHomelandLost(int city)
    {
        var player = _game.Player;
        _game.CatchUpMonths();
        if (Engine.Town.Exile.Refuge(player, _game.CityRows, _game.Nations) is not { } refuge
            || refuge.LostCapital != city) return;

        string home = _game.Nations?.Find(player.Nation)?.Name ?? "";
        string taker = _game.Nations?.Find(refuge.Nation)?.Name ?? "";
        string here = CityNames.Of(city), capital = CityNames.Of(refuge.Capital);
        var face = MateFace();
        _host.Paused = true;
        TalkDialog.Say(this, face, "", $"제독, {here}{GameUi.Josa(here, "은", "는")} 이제 {taker}의 땅입니다. "
                                        + $"{home}{GameUi.Josa(home, "은", "는")} 사라졌고 왕궁도 헐려, 이곳에서는 더 이상 작위를 받을 수 없습니다.");
        TalkDialog.Say(this, face, "", $"{capital} 왕궁으로 가서 {taker}에 망명하시는 것이 어떻겠습니까?");
        _host.Paused = false;
    }

    private bool EndVoyage(bool speak = true)
    {
        var player = _game.Player;
        var was = player.CureAilments();
        player.SetDaysAtSea(0);

        // 입항이면 말 없이 풀린다 — 부관이 알리는 것은 상륙 차림표(0x0048E5E0)뿐이다.
        if (!speak) return false;

        bool said = false;
        foreach (string line in SeaEvents.CureWords(was))
        {
            ConfirmDialog.Tell(this, line, face: MateFace());
            said = true;
        }
        return said;
    }

    /// <summary>
    /// 새로 선 도시를 지도에 올린다 — 신대륙 식민 도시가 해마다 하나씩 늘어난다.
    /// </summary>
    /// <remarks>
    /// 언제 무엇이 서는지는 <see cref="CityFounding"/> 에 있다. 원본은 파나마가 1531년에야 서서
    /// 레온·코로·트루히요가 그때 <b>한꺼번에</b> 섰는데, 파나마를 역사대로 1519년으로 당겨 이제 제 해에 하나씩 선다.
    /// </remarks>
    /// <summary>모드 「모든 도시 등장」을 켜고 껐다 — 셈을 다시 하고 지도의 도시를 그 자리에서 다시 가린다.</summary>
    internal void RefreshFoundedCities()
    {
        CityFounding.Changed();
        if (!_started) return;
        _founded = null;
        TellFounded();
    }

    private void TellFounded()
    {
        var now = CityFounding.FoundedBy(_game.Player.Date);

        // 처음 셀 때는 알리지 않는다 — 이어 가는 판이면 이미 다 선 뒤다.
        // 발견 대본이 도시를 세우고 없앤 것은 알리지 않고 지도만 다시 짓는다(0x0040A038 은 말이 없다).
        int scripted = _game.Player.ScriptedCities.Count;
        if (_founded == null) { _founded = now; _scriptedSeen = scripted; HideCities(now); return; }
        if (now.Count == _founded.Count)
        {
            if (scripted != _scriptedSeen) { _scriptedSeen = scripted; HideCities(now); }
            return;
        }
        _scriptedSeen = scripted;

        // 창으로 알리지는 않는다 — 원본은 역사 대본이 그 도시 소문 가게에 「…항이 생겼다는군」 같은 글을
        // 적어 둘 뿐이고(HIST_EV 20 0A), 그것은 술집·여관 무명 손님이 말한다(CityHistory.Run).
        _founded = now;
        HideCities(now);
    }

    /// <summary>
    /// 지도에서 지울 도시들 — <b>아직 안 섰거나, 아직 모르는</b> 도시다.
    /// </summary>
    private void HideCities(IReadOnlySet<int>? founded = null)
    {
        var up = founded ?? CityFounding.FoundedBy(_game.Player.Date);
        var gone = new List<int>();

        for (int city = 0; city < CityExeTable.Count; city++)
        {
            // 더한 도시(나소 따위)는 모드로 선다(CityFounding.AddedOn).
            bool standing = city >= CityExeTable.ExeCount ? CityFounding.Standing(city, _game.Player.Date)
                            : _game.Player.ScriptedCities.TryGetValue(city, out bool set) ? set
                            : !CityFounding.Hidden.Contains(city) || up.Contains(city);
            if (!standing || !_game.CityKnown(city)) gone.Add(city);
        }
        _host.HideCities(gone, HiddenPlaces(), UserLandmarks());
    }

    /// <summary>
    /// 아직 못 찾은 발견물의 자리와 그 바탕 타일 — 지도에서 지울 것들이다.
    /// </summary>
    /// <remarks>
    /// 원본도 도시와 똑같은 손으로 가린다(<c>0x00425720</c> → <c>0x004AADD0</c> →
    /// <c>0x004AAE90</c>). 사각형이 없는 발견물(유적 속 물건 따위)은 지도에 자리가 없어
    /// 건너뛴다.
    ///
    /// <c>0x004AADD0</c> 이 안 덮는 것은 셋이다 — 내가 찾은 것(사람 칸 0), 역사 항해자가
    /// 먼저 찾은 것(칸 1 — 거듭 찾는 것이어도 드러난다), 그리고 <b>계약 목표</b>다. 계약 힌트가 가리키는 일련번호와
    /// 발견물 <c>+0x08</c> 을 맞대므로, 계약을 맺으면 아직 못 찾은 유적 그림이 지도에 드러난다.
    /// 같은 번호를 쓰는 것(기제의 피라미드·스핑크스)은 함께 드러난다.
    /// </remarks>
    private IEnumerable<(int X, int Y, ushort[] Block)> HiddenPlaces()
    {
        if (_game.Discoveries is not { } log) yield break;

        var player = _game.Player;
        int target = player.Contract is { } contract && _game.Hints?.Find(contract.Hint) is { } hint
                   ? hint.Discovery : -1;

        foreach (var row in log.Table.Discoveries)
        {
            if (!row.HasPlace || row.Erase is not { Length: > 0 } block) continue;
            if (log.Named(player, row.Id, player.Date)) continue;   // 0x004AAD80 — 한 번짜리가 아니어도
            if (target >= 0 && row.Hint == target) continue;

            yield return (row.X1, row.Y1, block);
        }
    }

    /// <summary>
    /// 지도에 그림을 얹을 사람 발견물(<see cref="UserDiscoveries"/>) — 원본에 없는 것이다.
    /// </summary>
    /// <remarks>
    /// 사람 발견물은 WORLD.CDS 에 그림이 박혀 있지 않아 찾아도 지도에 아무것도 안 섰다. 원본 발견물 그림이 드러나는 셈
    /// (<see cref="HiddenPlaces"/> 가 안 덮는 셋 — 내가 찾음 · 역사 항해자가 찾음 · 계약 목표)을 그대로 따라, 드러난 것에
    /// 원본 발견물 그림 하나를 빌려 얹는다(<see cref="WorldMapHost.HideCities"/>). 원본에 지도 그림이 하나도 없는 갈래
    /// (생물 · 교역품 · 보물)와 바다 발견물은 얹지 않는다(<see cref="WorldMapHost.LandmarkCategory"/>).
    /// </remarks>
    private IEnumerable<WorldMapHost.Landmark> UserLandmarks()
    {
        if (_game.Discoveries is not { } log) yield break;

        var player = _game.Player;
        int target = player.Contract is { } contract && _game.Hints?.Find(contract.Hint) is { } hint
                   ? hint.Discovery : -1;

        foreach (var row in log.Table.Discoveries)
        {
            if (row.Id < UserDiscoveries.NumberBase || !row.HasPlace || !row.OnLand) continue;
            if (!WorldMapHost.LandmarkCategory(row.Category)) continue;
            if (!log.Named(player, row.Id, player.Date) && !(target >= 0 && row.Hint == target)) continue;

            yield return new(row.X1, row.Y1, row.X2, row.Y2, row.Category,
                             player.HasFound(row.Id) || player.HasAnnounced(row.Id));
        }
    }

    /// <summary>
    /// 가까이 지나가면 도시를 알아본다(<c>0x0048D983</c>).
    /// </summary>
    /// <remarks>
    /// 원본은 배를 가운데 두고 <b>반지름 안의 원</b>(<c>dx² + dy² &lt;= r²</c>)을 훑는다.
    /// 반지름은 <b>측량술 + 2</b> 이고(<c>0x0048D82F</c> 이 부하 표에서 기능 7 을 떠 온다),
    /// 망원경을 지녔으면 두 칸 더 본다(<c>0x0048D84A</c>).
    ///
    /// <b>이미 선 도시만 걸린다</b> — <c>0x0048D94A</c> 의 <c>test al, 5</c> 가 비트 0(안다)과
    /// 비트 2(아직 안 세워짐)를 함께 보아 <b>둘 다 없어야</b> 발견으로 친다.
    /// </remarks>
    private void SpotCities()
    {
        if (_asking || _host.SeaBlocked) return;
        if (_game.CityRows is not { } rows) return;
        if (_host.ShipCell is not { } here) return;

        var spotted = new List<int>();
        // 측량술은 <b>제독과 측량사 부하 가운데 큰 쪽</b>이고(0x0048D82F), 망원경을 지녔으면
        // 두 칸 더 본다(0x0048D84A).
        int reach = SurveyLevel() + SpotBase
                    + (_game.Player.Items.Contains(SpyglassItem) ? SpotWithGlass : 0);
        int far = reach * reach;
        int sx = (int)here.X, sy = (int)here.Y;

        for (int city = 0; city < CityExeTable.Count; city++)
        {
            if (_game.CityKnown(city)) continue;
            if (!_game.CityStanding(city)) continue;         // 아직 안 선 도시는 못 본다
            if (!rows.TryCell(city, out int cx, out int cy, out int size)) continue;

            // 도시가 <b>차지하는 칸 어느 하나</b>라도 원 안에 들면 본다 — 원본은 원 안의 칸마다 왼쪽·위로 세 칸까지
            // 되짚어 그 칸을 덮는 도시를 찾는다(0x0048D8F2 ~ 0x0048D958, 차지하는 칸 수 0x0042A010).
            // 예전에는 도시의 왼쪽 위 칸만 재서, 도시 오른쪽·아래에서 다가가면 한두 칸 늦게 보였다.
            // 가로는 이어져 있다(0x0048D8E2 의 % 2500).
            int wide = Math.Max(1, size) - 1;
            int dx = sx - cx;
            if (dx > WorldMapRenderer.UnfoldedW / 2) dx -= WorldMapRenderer.UnfoldedW;
            if (dx < -WorldMapRenderer.UnfoldedW / 2) dx += WorldMapRenderer.UnfoldedW;
            dx -= Math.Clamp(dx, 0, wide);
            int dy = sy - cy;
            dy -= Math.Clamp(dy, 0, wide);
            if (dx * dx + dy * dy > far) continue;

            // 원본은 한 틱에 <b>첫 도시 하나만</b> 알아보고 고리를 빠져나간다(0x0048D9D5 → 0x0048DA19).
            if (_game.Player.Know(city)) { spotted.Add(city); break; }
        }
        if (spotted.Count == 0) return;

        // 지도는 한 번만 다시 짓는다 — 한 틱에 둘을 봐도 한 장이면 된다.
        HideCities();

        // 도시 이름은 <b>안 나온다</b> — 부관이 있으면 부관이 말하고(0x0048D9E6 의 0x00478280),
        // 없으면 얼굴 없는 알림이다(0x0048DA0A 의 0x0049E3E0). 알아본 도시가 여럿이어도
        // 원본은 한 번만 낸다.
        _asking = true;
        _host.Paused = true;
        try
        {
            // 항구가 있는 도시(건물 낱말 비트 0)면 넷에 한 번 갈매기가 먼저 난다(0x0048D9B2 ~ 0x0048D9D0).
            // 설정 「갈매기 연출」을 끄면 안 난다. 주사위는 그대로 굴려 다른 운수가 바뀌지 않게 한다.
            if (_game.Random.Next(4) == 0 && rows.HasBuilding(spotted[0], 0) && GameSettings.Gulls)
                PlayEventScene(EventAnimation.GullsAtCity);
            if (_game.Player.MateAt(0).Length > 0)
                ConfirmDialog.Tell(this, "제독, 도시가 보입니다!", face: MateFace());
            else
                NoticeDialog.Show(this, "도시를 발견했습니다!");
        }
        finally
        {
            _host.Paused = false;
            _asking = false;
        }
    }

    /// <summary>발견 반지름의 밑값 — 원본도 측량술에 둘을 더한다(<c>0x0048D834</c>).</summary>
    private const int SpotBase = 2;

    // ── 바다에서 사람을 만난다 ─────────────────────────────────────────────────

    /// <summary>
    /// 지금 바다에 떠 있는 사람들 — 지도가 이 목록을 받아 그린다.
    /// </summary>
    /// <remarks>
    /// 원본도 지도를 그릴 때마다 인물 배열을 통째로 훑는다(<c>0x00426790</c>).
    ///
    /// 다만 이쪽은 <b>화면 새로 고침마다</b> 불린다(<c>CompositionTarget.Rendering</c>).
    /// 사람 자리는 <b>눈금이 하나 넘을 때</b>만 바뀌므로 날짜·눈금·세상 판이 그대로면 지난
    /// 목록을 그대로 낸다 — 안 그러면 초당 예순 번 이백여든 줄을 훑고 목록을 새로 짓는다.
    ///
    /// 하루 안의 눈금(<see cref="_ticks"/>)을 함께 넘긴다. 예전에는 날짜만 넘겨 배가 하루에
    /// 스물네 칸씩 <b>순간이동</b>하듯 뛰었다 — 원본은 눈금마다 조금씩 옮긴다.
    /// </remarks>
    /// <summary>
    /// 역사 항해자가 막 한 일을 알린다 — 「%s%s [%s]%s 보고했습니다」(<c>0x00538CF0</c>, <c>0x0040AFFF</c>),
    /// 「… 발견했습니다」(<c>0x00538490</c>, <c>0x004088B4</c>), 「… 공략했습니다」(<c>0x005387C0</c>, <c>0x00409B9F</c>).
    /// </summary>
    /// <remarks>그리는 길에서 불리므로 창은 한 박자 뒤에 띄운다. 달 셈은 여기서 한 번 밀어 준다.</remarks>
    private void TellVoyagerReports()
    {
        _game.CatchUpMonths();
        if (_game.VoyagerReports.Count == 0 || _tellingReports) return;

        _tellingReports = true;
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                while (_game.VoyagerReports.TryDequeue(out var told))
                {
                    string what = told.What;
                    if (what.Length == 0 || told.Who.Length == 0) continue;
                    NoticeDialog.Show(this, $"{told.Who}{GameUi.Josa(told.Who, "이", "가")} "
                                            + $"[{what}]{GameUi.Josa(what, "을", "를")} {told.Did}");
                }
            }
            finally { _tellingReports = false; }
        });
    }

    private bool _tellingReports;

    private IReadOnlyList<(double X, double Y, int Heading, int Person, int Skin)> FolkAfloat()
    {
        if (_game.World is not { } world) return [];

        world.Advance(_game.Player.Date);
        TellVoyagerReports();

        // 부하를 들이거나 내보내면 바다에 뜬 배도 다시 짠다 — 그래서 부하 수도 도장에 넣는다.
        var now = (_game.Player.Date, world.Revision * 8 + _game.Player.MateCount, _ticks);
        if (_folkStamp == now) return _folkList;
        _folkStamp = now;

        double dayPart = (double)_ticks / TerrainTable.TicksPerDay;
        _folkList.Clear();
        foreach (var (who, x, y, heading) in world.Afloat(dayPart))
        {
            // 제 부하는 내 배에 타 있다 — 표의 줄은 원본대로 계속 떠돌지만(0x00453430 은 소재 도시를 안 건드린다)
            // 따로 배를 띄우지 않는다(버그 리포트 #42).
            if (_game.Player.HasMate(who.Name)) continue;
            _folkList.Add((x, y, heading, who.Id, FolkSkin(world, who.Id)));
        }
        ChasePirates(world);
        return _folkList;
    }

    // ── 해적 추격(모드) ─────────────────────────────────────────────────────

    /// <summary>쫓고 있는 해적 — 지금 자리와 뱃머리. 세상(PersonWorld)과 따로 들고, 쫓기를 그만두면 걷는다.</summary>
    private readonly Dictionary<int, (double X, double Y, int Heading)> _chasers = [];

    /// <summary>쫓기를 쉬는 해적과 그 끝 날 — 만나고 나서 · 따돌리고 나서 곧바로 또 붙지 않게.</summary>
    private readonly Dictionary<int, DateTime> _chaseRest = [];

    /// <summary>쫓기 시작하는 거리(칸) · 따돌리는 거리 · 한 번에 쫓는 수 · 하루에 가는 칸.</summary>
    private const double ChaseFrom = 250, ChaseLost = 400, ChaseSpeedPerDay = 30;
    private const int MaxChasers = 2, ChaseRestDays = 30;

    private (int Ticks, DateTime Date) _chaseStep;

    /// <summary>쫓는 해적인지.</summary>
    private bool Chasing(int person) => _chasers.ContainsKey(person);

    /// <summary>
    /// 모드 「해적 추격」 — 명성이 넘은 주인공이 바다에 있으면 가까운 해적 함대(직업 해적, 같은 나라 · 포르투갈 · 에스파니아 밖)가
    /// 목적지 대신 주인공 함대 쪽으로 다가온다. 육지 칸은 비켜 가고, 너무 멀어지면 쫓기를 그만두고 제 길로 돌아간다.
    /// 원본에 없다 — 대항해시대2 의 하이레딘이 따라붙던 것을 흉내낸다.
    /// </summary>
    private void ChasePirates(PersonWorld world)
    {
        bool on = GameSettings.PirateHunt && _game.Player.Fame >= GameSettings.PirateHuntFame
                  && !_host.IsOnLand && !_host.SeaBlocked && _host.ShipCell is not null;
        if (!on)
        {
            _chasers.Clear();
            return;
        }
        var ship = _host.ShipCell!.Value;
        var today = _game.Player.Date;

        // 새로 쫓을 해적 — 지금 바다에 떠 있고 가까운 이들.
        if (_chasers.Count < MaxChasers)
            foreach (var f in _folkList)
            {
                if (_chasers.Count >= MaxChasers) break;
                if (Chasing(f.Person) || (_chaseRest.TryGetValue(f.Person, out var rest) && today < rest)) continue;
                if (_game.PersonTemplates?.Find(f.Person) is not { Job: PersonTemplate.PirateJob } template) continue;
                if (SideOf(template.Nation, template.Job) != FolkSide.Pirate) continue;
                if (Distance(f.X, f.Y, ship.X, ship.Y) > ChaseFrom) continue;
                _chasers[f.Person] = (f.X, f.Y, f.Heading);
            }

        // 한 눈금에 한 번 다가간다 — 하루 ChaseSpeedPerDay 칸.
        bool step = _chaseStep != (_ticks, today);
        _chaseStep = (_ticks, today);
        foreach (int id in _chasers.Keys.ToList())
        {
            var (x, y, heading) = _chasers[id];
            double far = Distance(x, y, ship.X, ship.Y);
            if (far > ChaseLost || world.People.FirstOrDefault(r => r.Id == id) is not { Appear: not 0 } chaser
                || _game.Player.HasMate(chaser.Name))
            {
                _chasers.Remove(id);
                _chaseRest[id] = today.AddDays(ChaseRestDays);   // 따돌렸다
                continue;
            }
            if (step && far > 1) (x, y, heading) = ChaseStep(x, y, heading, ship.X, ship.Y);
            _chasers[id] = (x, y, heading);
        }

        // 그리는 자리를 쫓는 자리로 갈아 끼운다 — 길 위에 없던 해적(도시에 닿은 이)은 새로 세운다.
        for (int i = 0; i < _folkList.Count; i++)
            if (_chasers.TryGetValue(_folkList[i].Person, out var at))
                _folkList[i] = (at.X, at.Y, at.Heading, _folkList[i].Person, _folkList[i].Skin);
        foreach (var (id, at) in _chasers)
            if (!_folkList.Any(f => f.Person == id))
                _folkList.Add((at.X, at.Y, at.Heading, id, FolkSkin(world, id)));
    }

    /// <summary>주인공 쪽으로 한 눈금 — 곧장 가는 쪽이 육지면 45도씩 틀어 본다. 다 막혔으면 그 자리다.</summary>
    private (double X, double Y, int Heading) ChaseStep(double x, double y, int heading, double toX, double toY)
    {
        double dx = toX - x, dy = toY - y;
        if (Math.Abs(dx) > PersonWorld.WorldWidth / 2.0) dx += dx > 0 ? -PersonWorld.WorldWidth : PersonWorld.WorldWidth;
        double angle = Math.Atan2(dy, dx), stride = ChaseSpeedPerDay / TerrainTable.TicksPerDay;
        foreach (double turn in (double[])[0, 0.785, -0.785, 1.571, -1.571])
        {
            double nx = x + Math.Cos(angle + turn) * stride, ny = y + Math.Sin(angle + turn) * stride;
            int cx = (((int)nx % PersonWorld.WorldWidth) + PersonWorld.WorldWidth) % PersonWorld.WorldWidth;
            if (_host.IsLandCell(cx, (int)ny) != false) continue;
            int way = PersonWorld.HeadingToward(Math.Cos(angle + turn), Math.Sin(angle + turn));
            return (nx < 0 ? nx + PersonWorld.WorldWidth : nx >= PersonWorld.WorldWidth ? nx - PersonWorld.WorldWidth : nx, ny, way);
        }
        return (x, y, heading);
    }

    private static double Distance(double ax, double ay, double bx, double by)
    {
        double dx = Math.Abs(ax - bx);
        if (dx > PersonWorld.WorldWidth / 2.0) dx = PersonWorld.WorldWidth - dx;
        return Math.Sqrt(dx * dx + (ay - by) * (ay - by));
    }

    private readonly List<(double X, double Y, int Heading, int Person, int Skin)> _folkList = [];

    /// <summary>
    /// 그 사람 기함의 배 그림 벌 — 누적 캐릭터면 적어 둔 함대의 첫 척, 아니면 나라·해로 고르는 기함 선체
    /// (<see cref="EnemyFleet.HullOf"/>, 슬롯 0)의 벌(선체→그림 표 <c>0x005695D8</c>)이다. 원본은 남의 배도 내 기함 벌로
    /// 그리지만(<c>0x00569FE4</c>) 우리는 그 사람 배로 그린다.
    /// </summary>
    private int FolkSkin(PersonWorld world, int person)
    {
        int hull = world.Replay?.FleetOf(person) is [var first, ..]
            ? first
            : EnemyFleet.HullOf(_game.PersonTemplates?.Find(person)?.Nation ?? 0, _game.Player.Date.Year, 0);
        return Hull.FromTable(hull).Skin;
    }
    private (DateTime Day, int Revision, int Tick) _folkStamp = (default, -1, -1);

    /// <summary>
    /// 화면에 뜬 사람의 배에 <b>두 칸 안</b>으로 붙으면 「배가 보입니다」 — 우호 · 습격 · 떠난다.
    /// </summary>
    /// <remarks>
    /// 원본의 <c>0x0048C049</c> ~ <c>0x0048CA90</c> 이다(볼트 <c>59.분석-해적 조우</c> 5·6절).
    /// <code>
    ///   거리² ≤ 0x400  (1/16 칸이라 두 칸)   칸마다 걸쇠 +4 — 들어올 때 한 번, 벗어나면 풀린다
    ///   하나면 묻고, 여럿이면 고르게 한다(0x0056FBA8)
    ///   상대 갈래  0 같은 나라 · 1 포르투갈·에스파니아 · 2 이교도(나라 갈래 3)
    ///              3 해적(직업 4) · 4 그 밖                              (0x0048C265)
    /// </code>
    /// 새로 붙은 배가 하나라도 있으면 그 틱에는 바다 주사위(<see cref="CheckEncounter"/>)를
    /// 굴리지 않는다 — 원본도 <c>0x0048C126</c> 에서 목록이 비었을 때만 주사위로 간다.
    ///
    /// 그 뒤의 흐름·해전·값 치르기는 볼트 <c>전투/93.분석-보이는 함대 습격</c> 그대로다
    /// (<see cref="FleetRaid"/>). 해전에서 내 기함이 가라앉으면 게임이 끝난다.
    /// </remarks>
    /// <returns>이번에 새로 두 칸 안에 든 배가 있었는지.</returns>
    private bool MeetFolk()
    {
        if (_asking || _host.SeaBlocked || _host.IsOnLand) return false;
        if (_game.World is not { } world) return false;

        // 걸쇠 — 두 칸 밖으로 벗어난 사람은 풀어 주고, 새로 든 사람만 고른다.
        var inside = _host.FolkWithin(MeetCells);
        _near.IntersectWith(inside);

        var fresh = new List<PersonTable.Row>();
        foreach (int id in inside)
        {
            if (!_near.Add(id)) continue;
            if (world.People.FirstOrDefault(r => r.Id == id) is { } row) fresh.Add(row);
        }
        if (fresh.Count == 0) return false;

        // 모드 「다른 배 지나치기」 — 걸쇠만 걸고 묻지 않는다(벗어났다 다시 붙어도 안 묻는다). 쫓아온 해적은 그대로 덮친다.
        // 붙은 배가 없던 틱처럼 바다 주사위는 그대로 굴린다.
        if (GameSettings.PassShips && !fresh.Exists(r => Chasing(r.Id))) return false;

        _asking = true;
        _host.Paused = true;
        bool over = false;
        try
        {
            // 쫓아온 해적은 묻지 않고 덮친다(모드 「해적 추격」).
            if (fresh.FirstOrDefault(r => Chasing(r.Id)) is { } hunter) over = Hunted(world, hunter);
            else if (PickFolk(fresh) is { } who) over = Approach(world, who);
        }
        finally
        {
            _host.Paused = false;
            _asking = false;
        }

        // 창을 되돌리는 것은 try 밖에서 한다 — 안에서 하면 닫히는 창에 잠금을 풀게 된다.
        if (over) ReturnToTitle();
        return true;
    }

    /// <summary>
    /// 쫓아온 해적이 덮친다 — 고르기 없이 해적 말(우호로 다가갔을 때와 같은 두 줄) 뒤 곧장 해전이다. 끝나면 쫓기를 쉰다.
    /// </summary>
    /// <returns>해전에서 내 기함이 가라앉아 게임이 끝났는지.</returns>
    private bool Hunted(PersonWorld world, PersonTable.Row who)
    {
        _chasers.Remove(who.Id);
        _chaseRest[who.Id] = _game.Player.Date.AddDays(ChaseRestDays);
        var template = _game.PersonTemplates?.Find(who.Id);
        var face = _game.PersonFace(who);
        ConfirmDialog.Tell(this, "제독, 뭔가 분위기가 이상한데요···해, 해적입니다!", face: _game.AideFace);
        ConfirmDialog.Tell(this, "하하하! 좋은 봉이 걸려 들었군! 놈들을 남김없이 해치워라!", face: face);
        return FightFolk(world, who, template?.Nation ?? -1, face);
    }

    /// <summary>다가갈 배를 정한다. 안 다가가면 null.</summary>
    private PersonTable.Row? PickFolk(List<PersonTable.Row> rows)
    {
        const string Seen = "제독! 배가 보입니다. 가까이 가 보겠습니까?";     // 0x0056FB28

        if (rows.Count == 1)
            return ConfirmDialog.Ask(this, Seen, face: _game.AideFace) ? rows[0] : null;

        // 여럿이면 물음은 건네기만 하고 목록에서 고르게 한다(0x0056FB58 · 0x0056FBA8).
        ConfirmDialog.Tell(this, Seen, face: _game.AideFace);
        int pick = ChoiceDialog.Ask(this, "접근할 함대를 선택해 주십시오",
                                    [.. rows.Select(r => $"{r.Name}에 접근한다")]);
        return pick >= 0 && pick < rows.Count ? rows[pick] : null;
    }

    /// <summary>붙은 배의 갈래(<c>0x0048C265</c>).</summary>
    private enum FolkSide { Own, Crown, Heathen, Pirate, Other }

    private FolkSide SideOf(int nation, int job)
    {
        if (nation == _game.Player.Nation) return FolkSide.Own;
        // 조약 배(포르투갈 · 에스파니아)는 내가 그 둘 가운데 하나일 때만 따로 논다 — 제노바 · 잉글랜드 제독(파워업키트)에게는 여느 배다.
        if (nation is 0 or 1 && _game.Player.Nation is 0 or 1) return FolkSide.Crown;
        if (_game.Nations?.Find(nation) is { Sect: 3 }) return FolkSide.Heathen;
        if (job == PersonTemplate.PirateJob) return FolkSide.Pirate;
        return FolkSide.Other;
    }

    /// <summary>다가간 뒤 — 우호적으로 접근한다 · 습격한다 · 떠난다(<c>0x0056FBE0</c> 벌).</summary>
    /// <remarks>
    /// 세 줄 모두 켜져 있다(<c>0x00487820</c> 의 켜짐 깃발 1). 「떠난다」는 아무 값도 안 바꾼다 —
    /// 걸쇠만 남아 두 칸 밖으로 벗어났다 다시 들어오면 또 묻는다.
    /// </remarks>
    /// <returns>해전에서 내 기함이 가라앉아 게임이 끝났는지.</returns>
    private bool Approach(PersonWorld world, PersonTable.Row who)
    {
        var template = _game.PersonTemplates?.Find(who.Id);
        int nation = template?.Nation ?? -1;
        var side = SideOf(nation, template?.Job ?? 0);
        string nationName = _game.Nations?.Find(nation)?.Name ?? "";
        var face = _game.PersonFace(who);
        var aide = _game.AideFace;
        // 운세 칸(0x00477FE0) — 별자리·혈액형이 밑표(얼굴·혈액형·나라)에서 나온다.
        var fortune = FleetRaid.FortuneOf(template?.Face ?? 0, template?.Blood ?? 0, nation);

        // 모드 「접근 함대 정보」 — 고르기 창 위에 상대의 신상 쪽지를 띄워 두고, 고르면 걷는다.
        FleetCardDialog? card = GameSettings.FleetCard
            ? FleetCardDialog.Open(this, who.Name, face, FleetCardLines(who, template, nationName))
            : null;
        int pick;
        try { pick = ChoiceDialog.Ask(this, who.Name, ["우호적으로 접근한다", "습격한다"], cancel: "떠난다", under: card); }
        finally { card?.Close(); }
        if (pick < 0) return false;

        bool fight = pick == 0
            ? Befriend(who, side, nationName, fortune, face, aide)
            : Raid(side, nationName, face, aide, _game.Random);

        return fight && FightFolk(world, who, nation, face);
    }

    /// <summary>접근 함대 정보 쪽지의 줄 — 국적 · 직업 · 함대 규모 · 무력. 함대 규모는 해전이 지을 척수(Encounter.OfPerson) 그대로다.</summary>
    private List<(string, string)> FleetCardLines(PersonTable.Row who, PersonTemplate.Template? template, string nationName)
    {
        var leader = CaptainOf(who.Id) ?? Encounter.CaptainOf(who.Id);
        var foe = Encounter.OfPerson(leader, who.Name);
        return
        [
            ("국적", nationName.Length > 0 ? nationName : "---"),
            ("직업", template?.JobName is { Length: > 0 } job ? job : "---"),
            ("함대", $"{foe.Ships}척"),
            ("무력", $"{leader.Might}"),
        ];
    }

    /// <summary>우호적으로 접근했을 때(<c>0x0048C3B4</c>). 싸움이 붙으면 true.</summary>
    /// <remarks>여기서 이어진 해전도 플래그 0 이다 — 해적이 덮쳐 와도 이기면 악명이 오른다.</remarks>
    private bool Befriend(PersonTable.Row who, FolkSide side, string nationName, int[] fortune,
                          uint[]? face, uint[]? aide)
    {
        switch (side)
        {
            // 포르투갈·에스파니아 배는 1492년까지는 여느 배다(0x0048C530 의 cmp 해, 0x5D4).
            case FolkSide.Crown when _game.Player.Date.Year > 1492:
                return Treaty(nationName, fortune, face, aide);

            case FolkSide.Heathen:
                return MeetHeathen(face);

            // 해적은 우호로 가도 덮친다(0x0056FEA0 · 0x0056FED8).
            case FolkSide.Pirate:
                ConfirmDialog.Tell(this, "제독, 뭔가 분위기가 이상한데요···해, 해적입니다!", face: aide);
                ConfirmDialog.Tell(this, "하하하! 좋은 봉이 걸려 들었군! 놈들을 남김없이 해치워라!", face: face);
                return true;

            default:
                Trade(who, nationName, fortune, face, aide);
                return false;
        }
    }

    /// <summary>
    /// 같은 나라·그 밖의 배와의 거래(<c>0x0048CCF0</c>) — 「보급물자를 산다」와 「헤어진다」 두 줄뿐이다.
    /// </summary>
    /// <remarks>
    /// <code>
    ///   k = 운세[4]==0 ? 2 : 1 ;  물 (rand(3)+k)*10 · 식량 (rand(3)+k)*15   한 통
    ///   성사 = rand(100) ≤ 매력+1  (하트 0x004A6360)
    ///   실패 && 운세[4] != 2 → 「미안하지만 나누어 줄 만큼…」 끝
    ///   고리 — 처음이고 운세[4]==0 이면 비싼 값 말 + 부관 「바가지」, 아니면 여느 값 말
    ///          「물을 산다」/「식량을 산다」/「교섭을 안한다」
    ///          최대 = min(소지금/값, 100, 빈 적재, 남는 무게/단중량)
    /// </code>
    /// 「정보를 산다」(<c>0x005702A0</c>)와 그 대답 두 줄은 EXE 에 글만 있고 <b>아무도 안 읽는다</b>.
    /// 인사말의 셋째 %s 는 조사 갈래 16(<c>0x0048CD6B</c> 의 <c>0x004281B0(이름, 0x10)</c>) — 받침이 있으면
    /// 「이」, 없으면 빈 글이다(「길동이」의 그 이). 첫째 %s 는 나라표(<c>0x004CA370</c>, 24바이트)의 이름이다.
    /// </remarks>
    private void Trade(PersonTable.Row who, string nationName, int[] fortune, uint[]? face, uint[]? aide)
    {
        var player = _game.Player;
        var rng = _game.Random;
        var (waterPrice, foodPrice) = FleetRaid.PricesOf(fortune, rng);

        ConfirmDialog.Tell(this, $"여어, 자네! 나는 {nationName}의 {who.Name}{GameUi.Josa(who.Name, "이", "")}네. " +
                                 "항해는 순조롭나?", face: face);                               // 0x00570270
        if (ChoiceDialog.Ask(this, who.Name, ["보급물자를 산다"], cancel: "헤어진다") != 0) return;

        bool shares = FleetRaid.Shares(player.AbilityOf(Ability.Charm), rng);
        EffectPopup.Play(this, _game, EffectAnim.Heart, shares, MapAreaOnScreen());
        if (!shares && fortune[4] != 2)
        {
            ConfirmDialog.Tell(this, "미안하지만 나누어 줄 만큼 여유가 없네. 미안하네, 주님의 가호가 있기를!",
                               face: face);                                                    // 0x00570330
            return;
        }

        for (bool first = true; ; first = false)
        {
            if (first && fortune[4] == 0)
            {
                ConfirmDialog.Tell(this, $"물은 금화 {waterPrice}닢, 식량은 금화 {foodPrice}닢 지불한다면 " +
                                         "팔 수도 있네.", face: face);                          // 0x005703E8
                ConfirmDialog.Tell(this, "제독. 이놈, 우리가 난처한 입장에 있는걸 알고 바가지 씌울 생각인 것 " +
                                         "같습니다.", face: aide);                              // 0x00570428
            }
            else
            {
                ConfirmDialog.Tell(this, $"물은 금화 {waterPrice}닢으로, 식량은 금화 {foodPrice}닢 지불한다면 " +
                                         "팔 수도 있지.", face: face);                          // 0x005704B8
            }

            int pick = ChoiceDialog.Ask(this, who.Name, ["물을 산다", "식량을 산다"], cancel: "교섭을 안한다");
            if (pick < 0) return;

            var kind = pick == 0 ? SupplyKind.Water : SupplyKind.Food;
            int price = pick == 0 ? waterPrice : foodPrice;
            int room = Math.Max(0, player.Capacity - player.LoadedBarrels);                   // 0x00474490
            int weight = player.FreeWeight
                         / Supply.Of(kind).UnitWeight;                                        // 0x004743D0
            int most = Math.Min(Math.Min(player.Gold / price, FleetRaid.MaxBarrels), Math.Min(room, weight));
            if (most <= 0) continue;

            if (NumberPadDialog.Ask(this, most, 0, most,
                    $"몇 통 사겠습니까?\n(1통=금화 {price}닢/ 최대 {most}통)") is not { } barrels   // 0x005704F8
                || barrels <= 0)
                continue;

            if (player.Pay(barrels * price)) player.AddSupply(kind, barrels);                 // 0x004740C0 · 0x00474160
        }
    }

    /// <summary>
    /// 이교도 함대에 우호로 다가갔을 때(<c>0x0048C3DB</c>). 싸움이 붙으면 true.
    /// </summary>
    /// <remarks>
    /// 아랍어(<c>vtbl+0x20(5)</c>)가 3 이면 교섭 줄이 뜬다 — 교섭하면 그 말로 끝난다. 아랍어를 못
    /// 하거나 「전투를 한다」를 골라도 <b>신앙심 + 1 ≥ 75</b> 일 때만 저쪽이 덤빈다. 아니면 그냥 지나간다.
    /// </remarks>
    private bool MeetHeathen(uint[]? face)
    {
        var player = _game.Player;
        if (player.TongueOf("아랍어") == 3)
        {
            int pick = ChoiceDialog.Ask(this, "교섭", ["교섭하여 전투를 피한다", "전투를 한다"]);
            if (pick == 0)
                ConfirmDialog.Tell(this, "좋지. 자비를 청하는 자를 죽이진 않겠다. " +
                                         "그러나, 우리 선원들을 다치게 하면 용서치 않겠다.", face: face);
            if (pick != 1) return false;
        }

        if (player.AbilityOf(Ability.Faith) + 1 < 75) return false;

        ConfirmDialog.Tell(this, "이교도들, 우리들이 상대해 주겠다!", face: face);
        return true;
    }

    /// <summary>
    /// 1493년부터 포르투갈·에스파니아 배와 만나면 토르데시야스선을 따진다(<c>0x0048C551</c>).
    /// 싸움이 붙으면 true.
    /// </summary>
    /// <remarks>
    /// 선은 x = 15000(1/16 칸, 서경 45°)이고 1493년만 16223(서경 34°)이다. <b>포르투갈은 동쪽,
    /// 에스파니아는 서쪽이 제 바다</b>다.
    /// <list type="bullet">
    ///   <item>제 바다면 이쪽이 경고한다(<c>0x0056FC10</c>). 저쪽 운세 칸(<c>vtbl+0x24</c> = <c>0x00477FE0</c>)
    ///         넷째(<c>[3]</c>)가 2 면 「조약따윈 모른다!」(<c>0x0056FC70</c>) + 부관 「당치도 않는 소리를!」
    ///         (<c>0x0056FCA0</c>)로 해전, 아니면 저쪽이 물러간다(<c>0x0056FCD8</c>).</item>
    ///   <item>남의 바다면 저쪽이 경고하고(<c>0x0056FD18</c>) 따를지 칠지 고른다.</item>
    /// </list>
    /// </remarks>
    private bool Treaty(string theirNation, int[] fortune, uint[]? face, uint[]? aide)
    {
        var player = _game.Player;
        var (_, lon) = _host.ShipLatLon;
        int x = (int)((lon + 180) / 360 * 40000);
        int line = FleetRaid.TreatyLine(player.Date.Year);
        bool west = x <= line;

        if ((player.Nation == 0) != west)
        {
            string mine = _game.Nations?.Find(player.Nation)?.Name ?? player.NationName;
            ConfirmDialog.Tell(this, $"경고한다. 여기는 {mine}의 영해다. " +
                                     "타국의 배는 기항도 항해도 허용되지 않는다. 신속히 떠나도록.", face: aide);
            // 여기서 보는 성미는 <b>제독 제 것</b>이다 — 0x0048C5E5 가 ecx 에 0x005B60A0
            // (제독 함대)을 넣고 vtbl+0x24 를 부른다. 상대 것을 쓰려던 흠으로 보이지만
            // 원본 그대로 옮긴다.
            if (FleetRaid.AdmiralFortuneOf(player)[3] == 2)
            {
                ConfirmDialog.Tell(this, "조약따윈 모른다! 물고기 밥이 되게 해 주마!", face: face);
                ConfirmDialog.Tell(this, "당치도 않는 소리를! 제독, 할 수 없습니다. 싸웁시다.", face: aide);
                return true;
            }
            ConfirmDialog.Tell(this, "알았다. 우리는 조약을 위반할 뜻은 없다. 이 해역에서 떠나겠다.", face: face);
            return false;
        }

        ConfirmDialog.Tell(this, $"경고한다. 여기는 {theirNation}의 영해다. " +
                                 "타국의 배는 기항도 항해도 허용하지 않는다. 신속히 떠나도록.", face: face);
        if (ChoiceDialog.Ask(this, "경고", ["경고를 따라 떠난다", "경고를 무시하고 공격한다"]) == 1)
            return true;

        ConfirmDialog.Tell(this, "알았다. 우리는 조약을 위반할 뜻은 없다. 이 해역을 곧 떠나겠다.", face: aide);
        return false;
    }

    /// <summary>습격한다를 골랐을 때(<c>0x0048C76D</c>). 싸움이 붙으면 true.</summary>
    private bool Raid(FolkSide side, string nationName, uint[]? face, uint[]? aide, Random rng)
    {
        switch (side)
        {
            case FolkSide.Heathen:
                ConfirmDialog.Tell(this, "제독, 전방의 함대는 이교도의 것입니다!", face: aide);
                ConfirmDialog.Tell(this, rng.Next(2) == 0 ? "적의 습격이다! 서둘러 응전하라!"
                                                          : "전원 전투 준비! 반격하라!", face: face);
                return true;

            case FolkSide.Pirate:
                ConfirmDialog.Tell(this, "제독, 전방의 함대는 해적입니다! 해치워 버립시다!", face: aide);
                ConfirmDialog.Tell(this, rng.Next(2) == 0
                    ? "적의 습격이다! 서둘러 응전하라!"
                    : "흐흐, 우리 해적들을 우습게 보지 마라! 모두 물고기 밥이 되게 해 주마!", face: face);
                return true;
        }

        // 같은 나라(0x0056FF18)와 그 밖(0x0056FF98)은 한 번 더 묻는다.
        ConfirmDialog.Tell(this, side == FolkSide.Own
            ? $"제독, 잠깐! 저것은 {nationName}의 함대입니다!"
            : $"제독, 저것은 {nationName}의 함대입니다. 괜찮습니까?", face: aide);
        if (ChoiceDialog.Ask(this, "습격", ["무시하고 공격한다", "공격을 중지한다"]) != 0) return false;

        ConfirmDialog.Tell(this, "···공격하실 겁니까!?", face: aide);
        ConfirmDialog.Tell(this, side == FolkSide.Own ? "도대체 어쩔 셈인냐!?"
                                                      : "갑자기 공격하다니, 비겁한 놈들! 응전하라!", face: face);
        return true;
    }

    /// <summary>
    /// 보이는 함대와 해전(<c>0x0048CC20(인물, 0)</c>) — 교섭·도망·응전 창 없이 곧장 판이다.
    /// </summary>
    /// <remarks>
    /// <code>
    ///   0x004435B0(id, 목록, 플래그 0)   ; 플래그 0 이라 0x004555B0 을 건너뛴다
    ///   0x00441A00                        ; 바람은 함대 자리 바다 바람, 대열은 함대 +0xDC, 선공 덤 없음
    ///   0x004350F0                        ; 끝 — 값 치르기는 <see cref="SettleRaid"/>
    ///   0x00432400                        ; 결과와 상관없이 제 나라 수도로 · -60일
    /// </code>
    /// 적 배는 그 사람을 적장으로 짓는다(<see cref="EnemyFleet"/>). 대본 함대 276~280 의 선체 목록
    /// (<c>0x00589C70</c>)은 아직 없어 그들도 적장 능력으로 짓는다.
    /// </remarks>
    /// <returns>내 기함이 가라앉아 게임이 끝났는지.</returns>
    private bool FightFolk(PersonWorld world, PersonTable.Row who, int nation, uint[]? foeFace)
    {
        var player = _game.Player;
        var rng = _game.Random;
        var leader = CaptainOf(who.Id) ?? Encounter.CaptainOf(who.Id);
        var foe = Encounter.OfPerson(leader, who.Name);
        int capital = _game.Nations?.Find(nation)?.Capital ?? -1;
        bool pirate = _game.PersonTemplates?.Find(who.Id)?.Job == PersonTemplate.PirateJob;

        EndWeather();   // 해전이 열리면 비가 그친다(0x00443822)

        var report = SeaCombatDialog.Engage(this, player, foe, rng, MateFace(),
                                            (_host.LastWind.Dir, _host.LastWind.Speed), _game.Sfx, foeFace,
                                            (board, end) => SettleRaid(board, end, nation, capital, rng, raid: true, pirate: pirate),
                                            SeaDuel(who.Id, who.Name, foeFace), _game.Bgm, game: _game,
                                            // 누적 캐릭터면 제 옛 함대의 선체로 싸운다(0x0048CC3D).
                                            hulls: world.Replay?.FleetOf(who.Id));

        // 판이 어떻게 끝났든 상대는 제 나라 수도로 돌아가 예순 날 쉰다 — 곧바로 다시 못 만난다.
        world.SendHome(who, capital);
        // 세이브에도 남긴다 — 원본은 인물 레코드째로 적는다(0x00431E90). 세상을 새로 지으면 그날 다시 돌려보낸다.
        player.AddRecall(who.Id, capital, player.Date);

        if (report.Outcome != SeaCombatDialog.Outcome.Defeated) return false;

        // 패배 — 0x0044AF40(0x5A4D18, 2) → 그림 0x0C.
        GameOver(GameOverDialog.FleetLost);
        return true;
    }

    /// <summary>
    /// 해전이 끝난 뒤의 값 치르기(<c>0x004350F0</c>) — 판 창 위에 알린다.
    /// </summary>
    /// <remarks>
    /// <code>
    ///   밑값        적장 나라 == 내 나라 ? 악명 100 : 명성 100
    ///   적 기함 격침 플래그 0(보이는 함대)이면 명성 +120 · 악명 +180, 아니면(바다 주사위 조우) 명성 +200 만
    ///                (0x004355F7) · 전리품 (100(규모+1)+rand100) x 꺾음 · 무력 오름 1/20
    ///   적 기함 퇴각 명성·악명 같음 · 전리품 없음 · 무력 오름 1/20        (알림 끝에 느낌표 없음)
    ///   내 기함 퇴각 악명 +200 만
    ///   내 기함 격침 없음(GAME OVER)
    /// </code>
    /// 곧 명성 220/120 · 악명 180/280(남의 나라/같은 나라), 도망 악명 200/300(바다 주사위 조우는 0/100)이다. 항복은 원본에 없는
    /// 앱 차림표라 도망처럼 친다. 나포선 들임(<c>0x00434D30</c>)과 되찾은 배 알림은 나포가 없어 안 낸다.
    /// </remarks>
    /// <param name="raid">보이는 함대를 친 판인지(플래그 0). 바다에서 마주친 판은 거짓이다.</param>
    /// <param name="monster">
    /// 괴물 판(<c>+0x8FC</c> &gt; 0)이면 이 사람의 번호. 괴물 판은 명성·악명·전리품을 <b>통째로 건너뛴다</b> —
    /// 이기면 퇴치 삯(능력치) 한 줄만 내고(<c>0x0043550C</c> → <c>0x004356D1</c>), 적이 물러나도
    /// (<c>0x00436012</c>) 도망쳐도(<c>0x00435C62</c>) 명성·악명이 안 움직인다. 무력 오름(<c>0x00455CA0</c>)은
    /// 그대로 돈다.
    /// </param>
    /// <param name="pirate">
    /// 상대가 해적(직업 <see cref="PersonTemplate.PirateJob"/>)인지. 원본은 보이는 함대면 해적을 이겨도 악명 +180 을 붙이지만,
    /// 해적을 물리치고 악명이 오르는 것은 이상하다는 건의로 해적을 이기거나 물리치면 악명을 안 올린다 — 명성은 남의 나라 배처럼 받는다.
    /// </param>
    private void SettleRaid(Window board, SeaCombatDialog.Report end, int nation, int capital, Random rng,
                            bool raid, int? monster = null, bool pirate = false)
    {
        const string Title = "해전";
        var player = _game.Player;
        var (fame, infamy) = FleetRaid.BaseOf(!pirate && nation == player.Nation);

        if (monster is { } beast)
        {
            if (end.Outcome == SeaCombatDialog.Outcome.Won) RewardMonster(board, beast);
            if (end.Outcome is SeaCombatDialog.Outcome.Won or SeaCombatDialog.Outcome.EnemyRetreated)
                RaiseMight(board, rng);
            return;
        }

        switch (end.Outcome)
        {
            case SeaCombatDialog.Outcome.Won:
            case SeaCombatDialog.Outcome.EnemyRetreated:
            {
                bool won = end.Outcome == SeaCombatDialog.Outcome.Won;
                string bang = won ? "!" : "";                      // 0x0056A7E8 · 0x0056ADF8
                if (raid) { fame += FleetRaid.WinFame; infamy += FleetRaid.WinInfamy; }
                else fame += FleetRaid.MetFame;
                if (pirate) infamy = 0;   // 해적을 물리쳤다 — 악명은 안 오른다(건의)

                // 알림은 값이 0 보다 클 때만 낸다(0x00435614 · 0x0043563C · 0x00436038 · 0x00436060) —
                // 예전에는 남의 나라 배와 싸우고 「악명이 0 올라갔다!」가 떴다.
                if (fame > 0)
                {
                    player.Fame = Math.Min(FleetRaid.MaxFame, player.Fame + fame);
                    ConfirmDialog.Tell(board, $"명성이 {fame} 올라갔다{bang}", Title);
                }
                if (infamy > 0)
                {
                    player.Infamy = Math.Min(FleetRaid.MaxRenown, player.Infamy + infamy);
                    ConfirmDialog.Tell(board, $"악명이 {infamy} 올라갔다{bang}", Title);
                }

                if (won && end.EnemyDowned + end.EnemyCaptured > 0)
                {
                    // 규모는 지금 도시 규모다 — ScaleOf 가 역사 대본이 바꾼 값(Player.CityScales)을 먼저 본다.
                    int scale = _game.CityRows?.ScaleOf(capital) ?? 0;
                    int gold = FleetRaid.Loot(scale, end.EnemyDowned + end.EnemyCaptured, rng);
                    ConfirmDialog.Tell(board, $"전리품으로서 금화 {gold} 닢을 손에 넣었다!", Title);   // 0x0056A828
                    player.Earn(gold);
                }

                RaiseMight(board, rng);
                break;
            }

            case SeaCombatDialog.Outcome.Escaped:
            case SeaCombatDialog.Outcome.Surrendered:
                // 도망 +200 은 보이는 함대 판(플래그 +0x11C == 0)에만 붙는다(0x00435C6A) — 바다 주사위
                // 조우에서 달아나면 밑값(같은 나라 100)뿐이고, 0 이면 알리지도 않는다(0x00435C7E).
                if (raid) infamy += FleetRaid.FleeInfamy;
                if (infamy <= 0) break;
                player.Infamy = Math.Min(FleetRaid.MaxRenown, player.Infamy + infamy);
                ConfirmDialog.Tell(board, $"악명이 {infamy} 올라갔다", Title);                      // 0x0056AD28
                break;
        }
    }

    /// <summary>해전 뒤 무력 오름(<c>0x00455CA0(0)</c>) — 스물에 하나, 제독·부관이 1~2 오른다.</summary>
    private void RaiseMight(Window board, Random rng)
    {
        var player = _game.Player;
        string mateName = player.MateAt(0);
        var mate = mateName.Length > 0 ? _game.MateInfo(mateName) : null;
        var (admiral, raiseMate, amount) = FleetRaid.MightUp(player.AbilityOf(Ability.Might), mate?.Might, rng);
        if (amount == 0) return;

        if (admiral)
            player.Abilities[Ability.Might] = Math.Min(FleetRaid.MaxMight, player.Abilities[Ability.Might] + amount);
        if (raiseMate && mate is { } m)
            player.RememberMate(m with { Might = Math.Min(FleetRaid.MaxMight, m.Might + amount) });

        string text = (admiral, raiseMate) switch
        {
            (true, true) => $"{player.CallName}, 부관의 무력이 {amount} 상승했다!",   // 0x005602A8
            (true, false) => $"{player.CallName}의 무력이 {amount} 상승했다!",        // 0x00560258
            _ => $"부관의 무력이 {amount} 상승했다!",                              // 0x00560280
        };
        ConfirmDialog.Tell(board, text, "성장");
    }

    /// <summary>두 칸. 원본은 1/16 칸 거리² 가 <c>0x400</c> 이하일 때 붙인다(<c>0x0048C0E5</c>).</summary>
    private const double MeetCells = 2;

    /// <summary>두 칸 안에 들어와 이미 한 번 물은 사람들 — 원본의 걸쇠(<c>칸+4</c>)다.</summary>
    private readonly HashSet<int> _near = [];

    /// <summary>이번 틱에 새 배가 붙었는지. 그러면 바다 주사위를 건너뛴다.</summary>
    private bool _folkEntered;

    /// <summary>지난번에 세어 둔, 선 도시들.</summary>
    private HashSet<int>? _founded;

    /// <summary>지도를 지을 때 본 「발견 대본이 세우고 없앤 도시」 수.</summary>
    private int _scriptedSeen;

    /// <summary>
    /// 한 번에 몰아 셀 걸음의 윗값. 창이 오래 멎었다 살아나도 날이 왕창 넘어가지 않게 한다.
    /// </summary>
    private const int MaxCatchUp = TerrainTable.TicksPerDay * 2;

    /// <summary>지난번에 날을 셀 때까지 걸은 걸음 수.</summary>
    private long _steps;

    /// <summary>
    /// 뭍에서 하루가 간다 — 여행비가 나가고 규율이 깎인다.
    /// </summary>
    /// <remarks>
    /// 원본의 <c>0x00475470</c> 이다.
    /// <code>
    ///   4754BE  eax = 5 - 운용술
    ///   4754CA  eax *= 대원수                    ; [0x005AA2C4]
    ///   4754D2  eax = -(eax / 2)
    ///   4754DA  0x0047CBC0(제독, eax)            ; 소지금에 더한다(음수라 빠진다)
    ///   4754DF  소지금 &gt; 0 ? edi -= 4 : edi -= 10   ; edi 는 운용술
    ///   4754F6  새 규율 = 0x00474060(여행물건, edi)
    /// </code>
    /// 곧 <b>하루 여행비 = (5 − 운용술) × 대원수 ÷ 2</b> 이고
    /// <b>하루 규율 = 운용술 − (소지금 &gt; 0 ? 4 : 10)</b> 이다. 운용술 최대가 3이라
    /// 규율은 늘 깎이고, 가장 느릴 때가 −1(운용술 3 · 돈 있음), 가장 빠를 때가 −10 이다.
    /// <b>돈을 내고 난 뒤</b>의 소지금을 보므로 여행비를 못 대면 그날부터 두 배 넘게 빠진다.
    ///
    /// 소지금은 못 대도 물리지 않고 <b>0 까지만</b> 깎인다(<see cref="Player.Spend"/>).
    /// </remarks>
    private void PassLandDay()
    {
        var player = _game.Player;
        int handling = FleetLevel(Skill.Handling);

        player.PassDayAtSea();                       // 날짜는 뭍에서도 간다
        player.Spend((5 - handling) * player.Crew / 2);

        int before = player.Morale;
        player.Cheer(handling - (player.Gold > 0 ? 4 : 10));

        // 빈 글로 덮어쓰면 어제 적힌 한 줄이 하루 만에 지워진다. 할 말이 있을 때만 적는다.
        // 띠에 적는 손(0x0040E0A0)은 적은 뒤 늘 소리 0x1D(WAVE 파트 1)를 낸다.
        if (MoraleLine(before, player.Morale) is { Length: > 0 } line)
        {
            Say(line);
            _game.Sfx?.Play(SoundBank.BandNoticePart);
        }

        // 뭍에서는 짐승과 독충을 마주친다.
        CheckLandEvent();

        // 규율이 바닥나면 반란이다 — 뭍에서는 <b>이전 규율 &gt; 0 이고 새 값이 0</b> 일 때만
        // 0x004751E0 을 부른다(0x00475569). 바다는 새 값만 본다(PassSeaMorale).
        // 대표와의 일기토까지는 이미 옮겨 두었다(바다 사건 쪽 Mutiny).
        if (before > 0 && player.Morale == 0) Mutiny();
    }

    /// <summary>
    /// 바다에서 하루가 가면 규율이 깎인다 — <b>항해술 − 6</b>.
    /// </summary>
    /// <remarks>
    /// 원본의 <c>0x00475810</c> 부터다. 뭍과 달리 여행비는 안 나가고 규율만 움직인다.
    /// <code>
    ///   47574a  edi = 그 기능을 제일 잘 아는 사람의 <b>항해술</b>  ; 뭍은 운용술이다
    ///   475810  test [0x005A4D18], 8       ; 항해 루프가 도는 날에만
    ///   475822  eax = 0x00426740()         ; 지금 칸의 부류
    ///   475827  dec eax
    ///   47582b  cmp eax, 1 ; mov eax, 2 ; adc eax, -1
    ///             부류 1 이면 (0 &lt; 1, 부호 없이) → eax = 2
    ///             그 밖(부류 0 은 −1 이 부호 없이 커서) → eax = 1
    ///   475838  eax *= 3                   ; 부류 1 은 6, 그 밖은 3
    ///   47583b  edi -= eax
    ///   47583d  edi -= [esp+0x14]          ; 추위(0~3) — 피로 셈과 같은 값이다
    /// </code>
    /// 바다 칸은 부류 0·1 이 번갈아 깔려 있어 하루 −3 과 −6 이 섞인다.
    /// </remarks>
    private void PassSeaMorale()
    {
        var player = _game.Player;
        int sailing = FleetLevel(Skill.Sailing);
        int drain = SeaMoraleStep * (_host.TerrainClass == 1 ? 2 : 1)
                    + SeaEvents.ColdAt(_host.ShipLatLon.Lat);

        int before = player.Morale;
        player.Cheer(sailing - drain);

        // 바다 쪽 문구는 따로 있다(0x005356B8 · 0x005356E0 · 0x00535708) — 「선원」이고, 둘째에는 느낌표가
        // 없고 셋째는 「달하고 있습니다!」다. 예전에는 뭍 문구의 「대원」만 갈아 끼웠다.
        if (SeaMoraleLine(before, player.Morale, player.Fatigue) is { Length: > 0 } line)
        {
            Say(line);
            _game.Sfx?.Play(SoundBank.BandNoticePart);   // 띠 알림 소리(0x0040E0B6)
        }

        // 바다에서는 새 규율이 0 이면 <b>늘</b> 반란이다 — 전날 이미 0 이었어도 그렇다(0x004758AC).
        // 이전 값을 보는 것은 뭍 쪽(0x00475569)뿐이다.
        if (player.Morale == 0) Mutiny();
    }

    /// <summary>
    /// 바다에서 규율이 문턱을 넘어 내려갔을 때의 한 줄(<c>0x00475847</c>~). 아니면 빈 글이다.
    /// </summary>
    /// <remarks>
    /// <code>
    ///   50 넘던 것이 50 이하로, <b>피로도</b> &gt; 30   「선원들이 불만을 품기 시작했습니다!」           0x005356B8
    ///   30 넘던 것이 11~30 으로                  「선원들의 불만이 심해지고 있습니다」             0x005356E0
    ///   10 넘던 것이  1~10 으로                  「선원들의 불만이 한계에 달하고 있습니다! …」     0x00535708
    /// </code>
    /// 첫 줄의 셋째 조건은 원본이 <c>cmp ebp,0x1E</c> 로 <b>피로도 새 값</b>을 본다(<c>0x00475851</c>) — 뭍 쪽은
    /// 규율 새 값이다. 원본 버릇 그대로 둔다.
    /// </remarks>
    private static string SeaMoraleLine(int before, int after, int fatigue) =>
        before > 50 && after <= 50 && fatigue > 30 ? "선원들이 불만을 품기 시작했습니다!"
      : before > 30 && after is > 10 and <= 30 ? "선원들의 불만이 심해지고 있습니다"
      : before > 10 && after is > 0 and <= 10
            ? "선원들의 불만이 한계에 달하고 있습니다! 일단 아무 마을로나 철수합시다."
      : "";

    /// <summary>바다에서 하루에 빠지는 규율의 밑값(<c>0x00475838</c> 의 3, 부류 1 이면 두 배).</summary>
    private const int SeaMoraleStep = 3;

    /// <summary>
    /// 그 기능의 수준 — <b>제독과 부하 자리 1</b> 가운데 높은 값.
    /// </summary>
    /// <remarks>
    /// 원본의 <c>0x0047CCA0(기능, 1, -1, -1, -1)</c> 이다. 뭍의 하루(<c>0x004754B6</c>, 운용술)와
    /// 바다의 하루(<c>0x0047574A</c>, 항해술) 둘 다 이것을 쓴다. 예전에는 <b>제독 것만</b> 봐서
    /// 운용술 좋은 부하를 태워도 여행비가 줄지 않았다 — 여행비가 <c>(5 − 운용술) × 대원수 ÷ 2</c>
    /// 라 운용술 0 이면 대원 백 명에 하루 250닢이 나가 돈이 금방 바닥나고, 그러면 규율이 −10 으로 뛴다.
    ///
    /// 부하 자료(<see cref="Player.MateInfo"/>)에는 운용술·항해술 칸이 없어 인물 표에서 이름으로 찾는다.
    /// </remarks>
    private int FleetLevel(int skill)
    {
        // 견주는 것은 <b>부하 자리 1</b> 하나뿐이다 — 0x0047CCA0(기능, 1, −1, −1, −1) 이 넘긴 자리만 제독과 대 본다.
        var player = _game.Player;
        int best = player.LevelOf(Skill.Names[skill]);

        string mate = player.MateAt(NavigatorSlot);
        if (mate.Length == 0 || _game.World?.People is not { } people) return best;
        if (people.FirstOrDefault(r => r.Name == mate) is { } row && skill < row.Skills.Length)
            best = Math.Max(best, row.Skills[skill]);
        return best;
    }

    /// <summary>항해·운용을 대 보는 부하 자리(<c>0x004754B4</c> · <c>0x0047574A</c> 의 인자 1).</summary>
    private const int NavigatorSlot = 1;

    /// <summary>
    /// 상륙 차림표의 「수리」(<c>0x0048E140</c>) — 자재로 배를 고친다.
    /// </summary>
    /// <remarks>
    /// 규칙은 <see cref="ShoreRepair"/> 에 있다. 되돌이라 자재가 남는 한 배 고르기부터
    /// 되풀이한다. 추진력은 우리 배 모델에 「지금 추진력」 칸이 없어 안 고친다.
    /// </remarks>
    private void RepairAshore()
    {
        var player = _game.Player;
        var mate = MateFace();

        _asking = true;
        _host.Paused = true;
        try
        {
            if (player.SupplyOf(SupplyKind.Material) <= 0)
            {
                TalkDialog.Say(this, mate, "", "수리하는데 필요한 자재가 없습니다!");
                return;
            }

            // 조선기술은 제독과 부관(자리 0) 가운데 높은 쪽이다(0x0047CCA0).
            int mine = player.LevelOf(ShoreRepair.Skill);
            string aide = player.MateAt(0);
            int his = aide.Length > 0 && _game.World?.People.FirstOrDefault(r => r.Name == aide) is { } row
                      && row.Skills.Length > Skill.Shipwright ? row.Skills[Skill.Shipwright] : 0;
            int skill = Math.Max(mine, his);

            if (skill <= 0)
            {
                TalkDialog.Say(this, mate, "", "조선기술을 가진 사람이 없습니다!");
                return;
            }

            while (true)
            {
                if (player.SupplyOf(SupplyKind.Material) <= 0)
                {
                    TalkDialog.Say(this, mate, "", "수리하는데 필요한 자재가 없습니다!");
                    return;
                }

                // 상한 기함이 맨 앞이고 나머지는 함대 차례다(0x0048E284 · 0x0048E2E0) — 줄은 배 이름뿐이다.
                var flag = player.FlagshipHull;
                var hurt = player.Ships.Where(ShoreRepair.Damaged)
                                 .OrderBy(sh => ReferenceEquals(sh, flag) ? 0 : 1)
                                 .Take(ShoreRepair.MaxListed).ToList();
                if (hurt.Count == 0)
                {
                    TalkDialog.Say(this, mate, "", "어느 배도 다 완전합니다. 수리할 필요는 없습니다.");
                    return;
                }

                TalkDialog.Say(this, mate, "", "어느 배를 수리하겠습니까?");
                int at = ChoiceDialog.Pick(this, "선박 일람",
                    [.. hurt.Select(sh => sh.Name)]);
                if (at < 0 || at >= hurt.Count) return;

                var ship = hurt[at];
                // 묻는 것도 부관(아니면 뱃사람)이다 — YES/NO 말 창(0x0048E3E3 → 0x00478280).
                if (!ConfirmDialog.Ask(this, $"{ship.Name}호로 좋습니까?", face: mate)) continue;

                // 부관이 더 잘하면 부관이 나선다 — 배를 정할 때마다 한다(0x0048E3F4 · 0x0048E408, 되돌이 안).
                if (his > mine) TalkDialog.Say(this, mate, "", "제가 수리하겠습니다.");

                TalkDialog.Say(this, mate, "", "자재를 몇 통 쓰겠습니까?");
                int have = player.SupplyOf(SupplyKind.Material);
                // 통 수는 계산기 판으로 받는다(0x0048E4C5 → 0x00481FE0, 1~실은 자재). 처음 값은 그 배를 다 고치는
                // 데 드는 통 수이고 실은 자재에서 잘린다(0x0048E484). 예전에는 늘 1 에서 시작했다.
                int start = Math.Clamp(ShoreRepair.BarrelsFor(ship, skill), 1, Math.Max(1, have));
                if (have <= 0 || NumberPadDialog.Ask(this, start, 1, have) is not { } barrels || barrels <= 0) continue;

                player.AddSupply(SupplyKind.Material, -barrels);
                int was = ship.Hp;
                int wasSpeed = ship.Speed;
                int gain = ShoreRepair.PerBarrel(skill) * barrels;
                // 자재 수리는 <b>추진력과 내구를 같은 만큼</b> 올린다(0x0048E4FE · 0x0048E537).
                ship.SpeedUp(gain);
                ship.SetHp(ship.Hp + gain);

                // 결과 말도 부관(아니면 뱃사람)이 한다(0x0048E59D · 0x0048E1D8 · 0x0048E1FF · 0x0048E226 · 0x0048E248).
                TalkDialog.Say(this, mate, "", ShoreRepair.RepairWord(ship.Hp - was, ship.Speed - wasSpeed));
            }
        }
        finally
        {
            _host.Paused = false;
            _asking = false;
        }
    }

    /// <summary>
    /// 상륙 차림표의 「보급」(<c>0x0048DC60</c>) — 둘레를 뒤져 물과 먹을 것을 찾는다.
    /// </summary>
    /// <remarks>
    /// 맨 먼저 <b>백에 하나</b> 동굴이 나오고(<see cref="Cave"/>), 그러고 나면 <b>언제나</b>
    /// 물과 식량을 찾는다(<see cref="Gather"/>). 동굴에서 보물을 얻었어도 찾기는 그대로 돈다.
    /// </remarks>
    private void Forage()
    {
        var dice = new GameRandom(Environment.TickCount);
        var player = _game.Player;
        _asking = true;
        _host.Paused = true;
        try
        {
            Cave(dice);
            Gather(dice);
        }
        finally
        {
            _host.Paused = false;
            _asking = false;
        }
    }

    /// <summary>
    /// 보급 앞머리의 동굴(<c>0x0048DC8A</c>) — 백에 하나다.
    /// </summary>
    private void Cave(GameRandom dice)
    {
        var player = _game.Player;
        if (dice.Next(LandEvents.CaveOdds) != 0) return;

        var mate = MateFace();
        TalkDialog.Say(this, mate, "", "제독, 동굴을 발견했습니다!");
        if (!ConfirmDialog.Ask(this, "제독, 동굴속을 탐색하겠습니까?", face: mate)) return;

        if (LandEvents.CaveTreasure(player.AbilityOf(Ability.Faith),
                                    player.AbilityOf(Ability.Luck), dice))
        {
            TalkDialog.Say(this, mate, "", "제독, 원주민의 보물을 발견했습니다!");
            int gold = LandEvents.CaveGold(player.AbilityOf(Ability.Luck), dice);
            player.Earn(gold);
            // 「금화 %ld 닢」 — 닢 앞에 빈칸이 있고, 부관(아니면 뱃사람)이 말한다(0x00570938 → 0x0048DEAB).
            TalkDialog.Say(this, mate, "", $"제독, 금화 {gold} 닢에 해당하는 보물을 발견했습니다!");
            return;
        }

        TalkDialog.Say(this, mate, "", "아뿔싸! 짐승의 소굴이다!");

        // 뭍 사건과 같은 완화 식을 탄다(0x0048DDA8 · 0x00426DA0) — 당한 수를 이르고 돌아온 수를 뺀다.
        int hurt = Math.Min(LandEvents.DenLoss(dice), player.Crew);
        if (hurt <= 0) return;
        int back = LandEvents.Returned(MateMedicine(), hurt, dice);
        player.SetCrew(player.Crew - (hurt - back));

        // 두 말 다 부관(아니면 뱃사람) 얼굴이다(0x0048DE8C · 0x0048DEB8 → 0x00478280).
        TalkDialog.Say(this, mate, "", $"{hurt}명이 당했습니다!");
        if (back > 0) TalkDialog.Say(this, mate, "", $"{back}명의 선원이 되돌아왔습니다");
    }

    /// <summary>제독과 부관 가운데 높은 의학(<c>0x0047CCA0(5,0,-1,-1,-1)</c>).</summary>
    private int MateMedicine()
    {
        var player = _game.Player;
        string mate = player.MateAt(0);
        int his = mate.Length > 0 && _game.World?.People.FirstOrDefault(r => r.Name == mate) is { } row
                  && row.Skills.Length > Skill.Medicine ? row.Skills[Skill.Medicine] : 0;
        return Math.Max(player.LevelOf(Skill.Names[Skill.Medicine]), his);
    }

    /// <summary>
    /// 물과 식량을 찾는다(<c>0x0048DEC6</c>) — 동굴이 나오든 말든 보급은 여기까지 간다.
    /// </summary>
    /// <remarks>
    /// 찾은 만큼 다 싣지는 못한다. 남은 짐 칸과 적재 중량이 허락하는 데까지만 담고,
    /// 담을 때는 <b>지금 적은 쪽</b>을 먼저 채워 물과 식량을 맞춘다. 규칙은
    /// <see cref="Foraging"/> 에 있다.
    /// </remarks>
    private void Gather(GameRandom dice)
    {
        var player = _game.Player;
        // 등급 표는 <b>기후대</b>로 찾는다 — 발밑 지형 부류가 아니다(0x0048DF01 → 0x00425000 → 0x00424FA0).
        // 표가 열세 칸인 것도 기후대가 0~12 이기 때문이다.
        int ground = ClimateZone(out _);
        int bonus = Foraging.CrewBonus(player.Crew);

        int waterLevel = Foraging.LevelOf(Foraging.WaterLevels, ground);
        int foodLevel = Foraging.LevelOf(Foraging.FoodLevels, ground);

        int water = Foraging.Found(waterLevel, bonus, dice) ? Foraging.Amount(waterLevel, dice) : 0;
        int food = Foraging.Found(foodLevel, bonus, dice) ? Foraging.Amount(foodLevel, dice) : 0;

        var (gotWater, gotFood) = Foraging.Stow(
            water, food,
            player.SupplyOf(SupplyKind.Water), player.SupplyOf(SupplyKind.Food),
            Math.Max(0, player.Capacity - player.LoadedBarrels),        // 0x00474490
            player.FreeWeight);                                         // 0x004743D0 (「중량 없음」이면 무한)

        player.AddSupply(SupplyKind.Food, gotFood);                     // 0x00474160
        player.AddSupply(SupplyKind.Water, gotWater);                   // 0x004740C0

        // 식량 줄과 물 줄을 한 말로 잇는다(0x0048E018 · 0x0048E054).
        string said = (gotFood > 0 ? $"식량을 {gotFood}통 발견했습니다!" : "식량을 발견할 수 없었습니다!")
                      + "\n"
                      + (gotWater > 0 ? $"물을 {gotWater}통 발견했습니다!" : "물을 발견할 수 없었습니다!");

        bool empty = gotFood == 0 && gotWater == 0;
        player.Tire(empty ? Foraging.EmptyFatigue : Foraging.TiredFatigue);
        player.Cheer(empty ? -Foraging.EmptyMorale : -Foraging.TiredMorale);

        string after = empty ? "선원들이 불평을 하고 있습니다!" : "다들 조금씩 지친 것 같습니다!";
        // 부관이 있으면 부관이 말하고, 없으면 얼굴 없는 알림이다 — 뱃사람이 대신 서지 않는다
        // (0x0048E0CE 의 0x0047CC50(0) == −1 이면 0x0049E3E0).
        if (_game.Player.MateAt(0).Length > 0)
        {
            var mate = MateFace();
            TalkDialog.Say(this, mate, "", said);
            TalkDialog.Say(this, mate, "", after);
        }
        else
        {
            NoticeDialog.Show(this, said);
            NoticeDialog.Show(this, after);
        }
    }

    /// <summary>
    /// 뭍을 걷다가 무리와 마주친다(<c>0x0048BE80</c>) — <c>rand(500) == 0</c> 이고 그 자리가
    /// 구역 여덟 가운데 하나에 들 때다.
    /// </summary>
    /// <remarks>
    /// 무리는 그 구역의 둘 가운데 <c>rand(2)</c>, 병력은 그 무리의 <c>밑 + rand(폭)</c> 이다.
    /// 판은 <b>들싸움</b>이라 버티기만 해도 이긴 것으로 친다(<see cref="LandBattle.Field"/>).
    /// 지면 게임이 끝난다 — 마을 공략과 같다.
    ///
    /// 주사위는 <b>날이 아니라 걸음마다</b> 굴린다. 예전에는 하루에 한 번만 굴려 평지에서 스물네 배 드물었다.
    /// </remarks>
    /// <param name="steps">지난번 뒤로 걸은 걸음 수.</param>
    /// <returns>싸움에 져서 게임이 끝났으면 true.</returns>
    private bool CheckLandParty(int steps)
    {
        var dice = _game.Random;
        bool met = false;
        for (int i = 0; i < steps; i++) met |= dice.Next(LandFieldFoes.Roll) == 0;
        if (!met) return false;

        var (lat, lon) = _host.ShipLatLon;
        int zone = LandFieldFoes.ZoneAt(lat, lon);
        if (zone < 0) return false;

        int at = LandFieldFoes.PartyAt(zone, new GameRandom(Environment.TickCount));
        var party = LandFieldFoes.All[at];
        int foeMen = LandFieldFoes.MenOf(at, new GameRandom(Environment.TickCount));

        _asking = true;
        _host.Paused = true;
        try
        {
            // 0x0048BFD6 — 제목이 <b>"Encounter!"</b>(0x0056FB00) 다. 원본 글 그대로 둔다.
            ConfirmDialog.Tell(this,
                $"{party.Name}{GameUi.Josa(party.Name, "과", "와")} 부딪쳤습니다!", "Encounter!");

            var player = _game.Player;
            var aide = player.MateAt(0) is { Length: > 0 } name ? player.MateInfoOf(name) : null;

            // 싸우기 전에 교섭·도망·응전을 고른다(0x0044AA30 → 0x0044A830 → 0x004555B0, 갈래 0) —
            // 교섭이 되거나 달아나면 판을 안 연다. 요구액 셈에는 무리 인원이 든다.
            int bandLeader = LandFieldFoes.FirstLeader + at;
            var band = Encounter.OfPerson(CaptainOf(bandLeader) ?? Encounter.CaptainOf(bandLeader), party.Name)
                       with { Kind = EnemyKind.Raider };
            var talkFace = MateFace();
            // 고르기 창은 제목 없이 세 줄뿐이다(0x0045582D → 0x004878A0(목록, 0, 0, 0, 0)).
            // 모드 「자동 도망」이면 고르기 창 없이 도망(1)이다 — 굴림은 그대로라 실패하면 싸운다.
            switch (GameSettings.AutoFlee ? 1 : ChoiceDialog.Pick(this, "", Encounter.Choices))
            {
                case 0 when Talked(band, dice, talkFace, weight: foeMen): return false;
                case 1:
                    bool fled = Encounter.Escapes(player, band, dice,
                                                  MateRow(0) is { } who && who.Stats.Length > Ability.Luck
                                                      ? who.Stats[Ability.Luck] : 0);
                    EffectPopup.PlayCoin(this, _game, fled, MapAreaOnScreen());
                    if (fled)
                    {
                        ConfirmDialog.Tell(this, Encounter.FledWord(dice), "도망성공", talkFace);
                        return false;
                    }
                    ConfirmDialog.Tell(this, Encounter.CaughtWord(dice), "도망실패", talkFace);
                    break;
                case 2:
                    ConfirmDialog.Tell(this, Encounter.FightOnWord(dice), "응전", talkFace);
                    break;
            }

            if (LandDeployDialog.Show(this, _game, "", -1) is not { } line) return false;

            var roll = new GameRandom(Environment.TickCount);
            var (foe, foeSkills, culture) = LeaderOf(at, party.Culture);
            // 규모는 적 대장 나라의 수도에서 온다(0x004494B3).
            int bandNation = _game.PersonTemplates?.Find(bandLeader)?.Nation ?? -1;
            int bandScale = _game.CityRows?.ScaleOf(_game.Nations?.Find(bandNation)?.Capital ?? -1) ?? 0;
            // 아군 총원은 선원 + 1(제독 자신)이다(0x0044A7CB). 예전에는 0 을 넘겨 부대가 한 명씩으로 서고,
            // 끝나면 그 수가 선원 수로 박혀 한 대만 맞아도 선원이 다 사라졌다.
            var field = new LandBattle(line, player.Crew + 1, foeMen, player, aide, culture,
                                       LandBattle.FieldFor(_host.TerrainClass),
                                       foe, roll, foeSkills, sort: LandBattle.Field,
                                       scale: bandScale, nation: bandNation)
            {
                MyCulture = _game.MyCulture,
                FoeFace = _game.PersonFace(bandLeader),
                // 일기토에 나서는 것도 그 무리의 대장이다(0x004478B1 — [+0x9C] 의 인물). 안 넘기면 얼굴 없이 「적장」으로 선다.
                FoePerson = bandLeader,
            };
            if (LandBattleScene.Run(this, _game, field, roll)) return false;
            if (!field.Wiped) return false;

            GameOver(GameOverDialog.LandLost);   // 육상전 전멸은 까닭 3(0x00449920)
            Dispatcher.BeginInvoke(ReturnToTitle);
            return true;
        }
        finally { _host.Paused = false; _asking = false; }
    }

    /// <summary>
    /// 들에서 마주친 무리의 <b>대장</b>을 인물 표에서 집는다(<c>0x00447070</c>).
    /// </summary>
    /// <remarks>
    /// 대장은 인물 246 부터 차례대로다(<see cref="LandFieldFoes.FirstLeader"/>). 능력 여섯과
    /// 기능 자리를 그대로 쓰고, 문화권은 <b>그 나라 수도</b>의 것이다 — 표를 못 읽으면
    /// 예전처럼 굴림 값과 구역에 맞춰 박아 둔 문화권으로 물러선다.
    /// </remarks>
    private ((int Might, int Mind, int Luck, int Body) Foe,
             (int Sword, int Gunnery, int Shooting)? Skills, int Culture)
        LeaderOf(int at, int fallbackCulture)
    {
        var roll = new GameRandom(Environment.TickCount);
        var foe = (Might: roll.Next(10) + 74, Mind: roll.Next(10) + 69,
                   Luck: roll.Next(10) + 64, Body: roll.Next(10) + 84);
        (int Sword, int Gunnery, int Shooting)? skills = null;
        int culture = fallbackCulture;

        int person = LandFieldFoes.FirstLeader + at;
        try
        {
            if (PersonTable.Open().Find(person) is { } row && row.Stats.Length >= 5)
            {
                foe = (row.Stats[2], row.Stats[1], row.Stats[4], row.Stats[0]);
                if (row.Skills.Length > Skill.Shooting)
                    skills = (row.Skills[Skill.Sword], row.Skills[Skill.Gunnery],
                              row.Skills[Skill.Shooting]);
            }
        }
        catch (Exception)
        {
            // 인물 표를 못 읽으면 굴림 값 그대로 간다.
        }

        if (_game.PersonTemplates?.Find(person) is { } who
            && _game.Nations?.Find(who.Nation) is { } nation
            && _game.CityRows?.CultureOf(nation.Capital) is { } seat and >= 0)
            culture = seat;

        return (foe, skills, culture);
    }

    private void CheckLandEvent()
    {
        var dice = new GameRandom(Environment.TickCount);
        int ground = _host.TerrainClass;      // 짐승·회오리는 2, 독충은 6 에서만 난다

        var (lat, lon) = _host.ShipLatLon;

        // 차례가 있다(0x00427311~) — 하루에 하나만 터진다.
        if (LandEvents.Heat(dice, ground))
        {
            PlayStats.Event("land:Heat");
            Refresh(dice, EventAnimation.Oasis,
                    ["제독, 더, 덥다... 더 이상 못참겠다.", "아이구.", "제독! 아니!"],
                    ["물이다-.", "맛있다! 최곱니다!"]);
            return;
        }
        if (LandEvents.Cold(dice, ground, lat, lon))
        {
            PlayStats.Event("land:Cold");
            Refresh(dice, EventAnimation.Oasis,
                    ["추, 추워..., 몸이 얼 것 같습니다!", "비, 빛입니다! 가 봅시다.", "제독, 저 집에 들어갑시다."],
                    ["으샤-, 기분좋다!"]);
            return;
        }
        if (LandEvents.HotSpring(dice, ground, lat))
        {
            PlayStats.Event("land:HotSpring");
            Refresh(dice, EventAnimation.Oasis,
                    ["제독, 웬지 무더워졌군요.", "앗, 온천이다. 갑시다."],
                    ["기분좋군요, 제독.", "이 후에 술이라도 마실까요?"]);
            return;
        }
        if (LandEvents.Rockfall(dice, ground)) { PlayStats.Event("land:Rockfall"); Mishap(dice, EventAnimation.Landslide, "앗! 제독, 위에!"); return; }
        if (LandEvents.Swamp(dice, ground)) { PlayStats.Event("land:Swamp"); Mishap(dice, EventAnimation.Swamp, "제독, 큰일입니다. 늪입니다!"); return; }
        if (LandEvents.Quicksand(dice, ground)) { PlayStats.Event("land:Quicksand"); Mishap(dice, EventAnimation.Quicksand, "제독, 큰일입니다. 유사입니다!"); return; }

        if (LandEvents.Meet(dice, ground, lat, lon) is { } met) { PlayStats.Event("land:Beast"); MeetBeast(dice, met); return; }

        // 마지막이 공통 꼬리다 — 유성, 그리고 삼 년에 두 해는 회오리다(0x00427D05 · 0x00427DA3).
        if (LandEvents.Meteor(dice, _game.Player.Date.Month)) { PlayStats.Event("land:Meteor"); Meteor(); return; }
        if (LandEvents.Tornado(dice, ground, _game.Player.Date.Year)) { PlayStats.Event("land:Tornado"); Tornado(dice); }
    }

    /// <summary>
    /// 쉬어 가는 뭍 사건(더위 · 추위 · 온천) — 그림 한 번에 말 몇 마디, 그리고 <b>피로가 풀린다</b>.
    /// </summary>
    /// <remarks>피로도 <c>-(rand(10)+10)</c> · 규율 <c>+10</c>(<c>0x004273B0</c>).</remarks>
    private void Refresh(GameRandom dice, int scene, string[] before, string[] after)
    {
        _asking = true;
        _host.Paused = true;
        try
        {
            var face = MateFace();
            foreach (string word in before) ConfirmDialog.Tell(this, word, face: face);
            PlayEventScene(scene);
            foreach (string word in after) ConfirmDialog.Tell(this, word, face: face);

            _game.Player.Tire(-LandEvents.RestGain(dice));
            _game.Player.Cheer(LandEvents.RestMorale);
            NoticeDialog.Show(this, "피로가 회복됐다");
        }
        finally { _host.Paused = false; _asking = false; }
    }

    /// <summary>
    /// 다치는 뭍 사건(낙석 · 늪 · 유사) — 그림 한 번에 대원을 잃는다(<c>0x00426DA0</c>).
    /// </summary>
    private void Mishap(GameRandom dice, int scene, string first)
    {
        _asking = true;
        _host.Paused = true;
        try
        {
            var face = MateFace();
            ConfirmDialog.Tell(this, first, face: face);
            PlayEventScene(scene);
            ConfirmDialog.Tell(this, "제독, 다친데는 없습니까?", face: face);
            Casualties(dice, LandEvents.HurtCount(dice));
        }
        finally { _host.Paused = false; _asking = false; }
    }

    /// <summary>
    /// 다친 사람을 셈해 알린다(<c>0x00426DA0</c>) — <b>의학</b>이 높으면 더러 돌아온다.
    /// </summary>
    private void Casualties(GameRandom dice, int hurt)
    {
        var player = _game.Player;
        hurt = Math.Min(hurt, player.Crew);
        if (hurt <= 0) return;

        int back = LandEvents.Returned(MateMedicine(), hurt, dice);
        player.SetCrew(player.Crew - (hurt - back));

        // 두 말 다 부관(없으면 뱃사람) 얼굴로 한다(0x00426E45 · 0x00426E6A → 0x00478280).
        var face = MateFace();
        ConfirmDialog.Tell(this, $"대원 {hurt}명이 사망했습니다.", face: face);
        if (back > 0) ConfirmDialog.Tell(this, $"{back}명의 대원이 돌아왔습니다.", face: face);
    }

    /// <summary>
    /// 뭍을 걷다 짐승이나 독충을 마주친다 — 「싸운다 · 도망친다」.
    /// </summary>
    /// <remarks>
    /// 셈은 <see cref="LandEvents"/> 가 다 하고 여기서는 말만 낸다. 문구는 게임
    /// <c>0x005338E0</c> 덩이에서 그대로 옮겼다 — 짐승은 조사가 하나 더 붙는 서식이라
    /// (「큰일이다! %s%s다!」) 이름 뒤에 갈래 16 조사(없음/이)를 넣는다.
    ///
    /// 말보다 먼저 덤불 장면(<c>0x0048E820(8)</c>)이 함대 자리에서 돈다 — 독충
    /// (<c>0x00427866</c>)과 짐승(<c>0x00427B4C</c>)이 같은 8 이다.
    /// </remarks>
    private void MeetBeast(GameRandom dice, LandEvents.Meeting met)
    {

        _asking = true;
        _host.Paused = true;
        try
        {
            var face = MateFace();     // 말을 거는 것은 부관이다
            PlayEventScene(EventAnimation.Bush);   // 원본도 말보다 먼저 튼다
            string what = met.Venomous
                ? $"큰일이다! {met.Name}다!"
                // 조사는 갈래 16(받침이 있으면 「이」, 없으면 없음)이다(0x00427B57 push 0x10) — 「늑대다!」.
                // 예전에는 이/가를 붙여 「늑대가다!」가 되었다.
                : $"큰일이다! {met.Name}{NameToken.Of(met.Name, 16)}다!";

            ConfirmDialog.Tell(this, what, face: face);
            ConfirmDialog.Tell(this, "제독, 어떻게 하시겠습니까?", face: face);

            bool fight = ChoiceDialog.Pick(this, "", ["싸운다", "도망친다"]) == 0;
            var end = fight ? LandEvents.Fight(_game.Player, met, dice)
                            : LandEvents.Flee(_game.Player, met, dice);

            // 끝말도 부관(아니면 뱃사람) 얼굴로 한다(0x00478280). 독충(0x00533958~)과 짐승(0x00533A98~)은
            // 글이 조금씩 다르다 — 짐승 쪽은 「후우, 」·「큰일입니다! 」·끝 마침표다.
            bool venom = met.Venomous;
            if (end.Won)
            {
                ConfirmDialog.Tell(this, fight ? "제독, 퇴치했습니다."
                                   : venom ? "후우..., 간신히 도망쳐 나왔습니다." : "후우, 간신히 도망쳐 나왔습니다.",
                                   face: face);
                return;
            }

            ConfirmDialog.Tell(this, end.Cornered
                ? venom ? "위험하다! 제독, 도망칠 수 없습니다!" : "큰일입니다! 제독, 도망칠 수 없습니다!"
                : venom ? "우와앗, 안되겠다, 제독" : "우와앗, 안되겠다, 제독.", face: face);
            // 다친 사람도 의학으로 더러 돌아온다(0x00426DA0).
            Casualties(dice, end.Dead);
        }
        finally
        {
            _host.Paused = false;
            _asking = false;
        }
    }

    /// <summary>
    /// 유성이 흐른다(<c>0x00427D05</c>) — 부관이 하늘을 가리키고, 그림이 한 번 돈 뒤 두 마디를 더 한다.
    /// 잃는 것도 얻는 것도 없다.
    /// </summary>
    private void Meteor()
    {
        _asking = true;
        _host.Paused = true;
        try
        {
            var face = MateFace();
            var lines = LandEvents.MeteorLines;
            ConfirmDialog.Tell(this, lines[0], face: face);
            PlayEventScene(EventAnimation.Meteor);     // 0x00427D59 — EVANIME 파트 19
            ConfirmDialog.Tell(this, lines[1], face: face);
            ConfirmDialog.Tell(this, lines[2], face: face);
        }
        finally
        {
            _host.Paused = false;
            _asking = false;
        }
    }

    /// <summary>
    /// 회오리에 휩쓸린다 — 말 다섯이 잇달아 나고 대원이 서른 넘게 죽는다.
    /// </summary>
    /// <remarks>
    /// 원본의 <c>0x00427DB8</c> 이다. 짐승과 달리 <b>가릴 것도 고를 것도 없다</b> —
    /// 말 셋이 나고, 그림이 한 번 돌고(<c>0x0048E820(13)</c>), 말 둘이 더 난 뒤에
    /// 죽은 수를 알린다. 그림은 EVANIME 파트 17 — 회오리 둘이 좌우에서 굽이치며 지나간다
    /// (<see cref="EventAnimationPopup"/>).
    /// </remarks>
    private void Tornado(GameRandom dice)
    {
        _asking = true;
        _host.Paused = true;
        try
        {
            var face = MateFace();
            var lines = LandEvents.TornadoLines;

            for (int i = 0; i < 3; i++) ConfirmDialog.Tell(this, lines[i], face: face);
            PlayEventScene(EventAnimation.Tornado);          // 0x00427E4A — 말 셋 뒤, 말 둘 앞

            for (int i = 3; i < lines.Length; i++) ConfirmDialog.Tell(this, lines[i], face: face);

            // 죽는 수도 다른 뭍 사건과 같은 셈을 탄다 — rand(30)+30 을 0x00426DA0 에 넘겨(0x00427EA4)
            // 의학으로 더러 돌아온다. 예전에는 그 수를 그대로 빼고 「돌아왔습니다」도 없었다.
            Casualties(dice, LandEvents.StrikeCount(dice));
        }
        finally
        {
            _host.Paused = false;
            _asking = false;
        }
    }

    /// <summary>
    /// 규율이 문턱을 넘어 내려갔을 때만 한 줄 낸다. 아니면 빈 글이다.
    /// </summary>
    /// <remarks>
    /// 원본은 <b>넘어갈 때 한 번</b>만 알린다(<c>0x004754FB</c> 아래) — 그 아래에
    /// 머무는 동안은 잠잠하다.
    /// <code>
    ///   50 넘던 것이 30~50 으로  "대원들이 불만을 품기 시작했습니다!"        0x005354B8
    ///   30 넘던 것이 10~30 으로  "대원들의 불만이 심해지고 있습니다!"         0x005354E0
    ///   10 넘던 것이  1~10 으로  "대원들의 불만이 한계에 달했습니다! …"       0x00535508
    ///   0 이 되면                반란(0x004751E0)
    /// </code>
    /// 바다 쪽은 같은 손의 <c>0x00475840</c> 갈래고 문구가 따로 있다(<see cref="SeaMoraleLine"/>).
    /// 어느 갈래로 가는지는 <c>0x005B61B4</c>(뭍이냐 바다냐)가 가른다.
    /// </remarks>
    private static string MoraleLine(int before, int after) =>
        before > 50 && after is > 30 and <= 50 ? "대원들이 불만을 품기 시작했습니다!"
      : before > 30 && after is > 10 and <= 30 ? "대원들의 불만이 심해지고 있습니다!"
      : before > 10 && after is > 0 and <= 10
            ? "대원들의 불만이 한계에 달했습니다! 일단 아무 마을로나 철수합시다."
      : "";

    /// <summary>
    /// 오늘 바다에서 있었던 일을 알린다 — 보급이 줄어든 것과 지친 것.
    /// </summary>
    /// <remarks>
    /// 문구는 원본 것 그대로다.
    /// <code>
    ///   0x00535550  "제독, %s%s얼마 남지 않았습니다!"   (물이/물도 · 식량이/식량도)
    ///   0x00535590  "제독, 물도 식량도 바닥을 드러내고 있습니다. 빨리 상륙하지 않으면 전멸입니다!"
    ///   0x005355E0  "제독, %s%s 바닥을 드러내고 있습니다, 빨리 상륙합시다!"
    ///   0x00535628  "선원들이 지쳐있습니다"                        (피로 50)
    ///   0x00535640  "선원들이 지쳐있습니다. 이제 상륙합시다!"        (피로 70)
    ///   0x00535668  "선원들의 피로가 한계에 달하고 있습니다. …"      (피로 90)
    /// </code>
    /// 바닥 두 줄만 대원이 말한다 — <c>0x004756FF</c>·<c>0x0047573C</c> 가 <c>0x0047CC60(0, 1)</c> 로
    /// 화자를 집어 말 창 <c>0x00478280</c> 에 넘기므로 <b>부관 아니면 뱃사람 얼굴</b>이 선다.
    /// 나머지(얼마 안 남음·피로)는 <c>0x0040E0A0</c> 알림으로 얼굴이 없다.
    /// </remarks>
    private void Tell(SeaEvents.Day day)
    {
        var lines = new List<(string Text, Where To)>();

        if (day.WaterLow || day.FoodLow)
        {
            // 둘 다 모자라면 "도", 하나뿐이면 "이" 다. 원본도 그렇게 갈라 넣는다.
            bool both = day.WaterLow && day.FoodLow;
            string water = day.WaterLow ? (both ? "물도 " : "물이 ") : "";
            string food = day.FoodLow ? (both ? "식량도 " : "식량이 ") : "";
            lines.Add(($"제독, {water}{food}얼마 남지 않았습니다!", Where.Strip));
        }

        // 오늘 하나라도 바닥났고 <b>지금 둘 다 0</b> 이면 둘 다의 말이다(0x004756E1) — 같은 날 함께 떨어질 필요는 없다.
        bool bothEmpty = _game.Player.SupplyUnitsOf(SupplyKind.Water) <= 0
                         && _game.Player.SupplyUnitsOf(SupplyKind.Food) <= 0;
        if ((day.WaterOut || day.FoodOut) && bothEmpty)
            lines.Add(("제독, 물도 식량도 바닥을 드러내고 있습니다. 빨리 상륙하지 않으면 전멸입니다!",
                       Where.Mate));
        else if (day.WaterOut || day.FoodOut)
        {
            string what = day.WaterOut ? "물" : "식량";
            lines.Add(($"제독, {what}{GameUi.Josa(what, "이", "가")} 바닥을 드러내고 있습니다, " +
                       "빨리 상륙합시다!", Where.Mate));
        }

        if (day.Weary > 0)
            lines.Add((day.Weary switch
            {
                50 => "선원들이 지쳐있습니다",
                70 => "선원들이 지쳐있습니다. 이제 상륙합시다!",
                _ => "선원들의 피로가 한계에 달하고 있습니다. 이대로라면 죽는 사람이 나오고 맙니다!",
            }, Where.Strip));

        // 지쳐 죽어 승원이 모자라졌으면 부관이 한 줄 한다(0x004759A5) — 부관이 없으면 알림 상자다
        // (0x004759D0). 죽은 수는 따로 안 알린다 — 원본도 선원 칸이 줄어드는 것으로만 보인다.
        if (day.Short.Length > 0)
            lines.Add((day.Short, _game.Player.MateAt(0).Length > 0 ? Where.Mate : Where.Notice));

        if (lines.Count == 0) return;

        // 띠에 적는 줄은 창을 안 띄우므로 멈출 것도 없다 — 창이 있을 때만 멈춘다.
        bool boxes = lines.Any(one => one.To != Where.Strip);
        if (boxes) { _asking = true; _host.Paused = true; }
        try
        {
            foreach (var (text, to) in lines)
                switch (to)
                {
                    // 문턱 알림은 <b>하단 띠</b>다 — 원본의 0x0040E0A0 이고, 적은 뒤 늘
                    // 소리 0x1D 를 낸다. 창으로 내면 확인을 눌러야 해 항해가 뚝뚝 끊긴다.
                    case Where.Strip:
                        Say(text);
                        _game.Sfx?.Play(SoundBank.BandNoticePart);
                        break;
                    case Where.Mate:
                        ConfirmDialog.Tell(this, text, face: MateFace());
                        break;
                    default:
                        NoticeDialog.Show(this, text);
                        break;
                }
        }
        finally
        {
            if (boxes) { _host.Paused = false; _asking = false; }
        }
    }

    /// <summary>오늘 있었던 일을 <b>어디에</b> 적는지.</summary>
    /// <remarks>
    /// 원본이 두 손을 나눠 쓴다 — 문턱 알림은 띠(<c>0x0040E0A0</c>)에 적고, 바닥났다는 말은
    /// 화자를 세워 말 창(<c>0x00478280</c>)에 낸다.
    /// </remarks>
    private enum Where
    {
        /// <summary>하단 띠에 한 줄.</summary>
        Strip,

        /// <summary>얼굴 없는 알림 창.</summary>
        Notice,

        /// <summary>부관(아니면 뱃사람) 얼굴을 세운 말 창.</summary>
        Mate,
    }

    /// <summary>한 걸음(<c>0.1초</c>) 몇 번을 하루로 세는지.</summary>
    /// <summary>하루가 차기까지 쌓인 눈금. 마흔여덟이면 날이 넘어간다.</summary>
    private int _ticks;

    /// <summary>지난번에 세어 둔 칸. 같은 칸에 머무는 동안은 날이 안 간다.</summary>

    /// <summary>
    /// 오늘 바다에서 무슨 일이 있었는지 보고, 있으면 겪게 한다.
    /// </summary>
    /// <remarks>
    /// 판정은 <see cref="SeaEvents"/> 가 하고 여기서는 <b>보여 주는 것</b>만 맡는다.
    /// 문구는 원본 것 그대로다 — <c>0x00535178</c> "제, 제독, 큰일입니다! %s%s 오고
    /// 있습니다!!" · <c>0x005351B8</c> "빨리 돛을 접어라!…" · <c>0x005351F0</c> "제독 %s%s
    /// 눈에 띄지 않습니다…" · <c>0x00535260</c> "간신히 빠져 나왔습니다만…".
    ///
    /// 「빨리 돛을 접어라」 뒤에 폭풍 장면(<c>0x0048E820(2)</c>, 눈보라는 3)을 돌린다 — 원본도
    /// 피로·사기를 깎은 다음 그 자리에서 튼다(<c>0x00474D4D</c>).
    /// </remarks>
    /// <summary>
    /// 남의 함대와 붙는다 — 교섭 · 도망 · 응전.
    /// </summary>
    /// <remarks>
    /// 원본에는 길이 둘이다(<c>0x0048BE80</c>, 볼트 <c>59.분석-해적 조우</c>).
    /// <list type="number">
    ///   <item>화면에 보이는 인물 함대와 <b>두 칸 안</b>으로 가까워지면 「배가 보입니다」 —
    ///         우호 · 습격 · 떠난다. <see cref="MeetFolk"/> 가 맡는다.</item>
    ///   <item>그런 함대가 없으면 <b>구역 주사위</b> — 유럽 바다 1/700 해적, 동지중해~아라비아해
    ///         1/400 이슬람 함대. 걸음마다 굴리고 구역 밖에서는 안 붙는다. 여기가 이것이다
    ///         (<see cref="Encounter.AtSea"/>).</item>
    /// </list>
    /// 붙고 난 뒤의 교섭 · 도망 · 응전 차례와 셈은 원본 것 그대로다(<see cref="Encounter"/>).
    ///
    /// </remarks>
    /// <param name="steps">지난번 뒤로 걸은 걸음 수.</param>
    private void CheckEncounter(int steps)
    {
        // 무엇이 떠 있거나 멈춰 있으면 안 붙인다 — 입항 물음과 겹치면 둘 다 어그러진다.
        if (_asking || _host.Paused) return;
        if (_game.Player.Ships.Count == 0) return;          // 배가 없으면 붙을 일이 없다

        // 근해(지형 부류 0)에서만 굴린다(0x0048CAA0 call 0x00426740 · test eax,eax · je).
        // 지형 표를 못 읽어 −1 이면 막지 않는다.
        if (_host.TerrainClass > 0) return;

        var (lat, lon) = _host.ShipLatLon;
        if (Encounter.AtSea(lat, lon, steps, _game.Random, CaptainOf,
                            chased: _game.Player.Pursuers.Any(),
                            // 작위 패시브 「해적 조우 감소」 — 마주칠 확률이 그 % 준다.
                            rate: Math.Max(0, 100 - Engine.Town.Nobility.Sum(_game.Player, Engine.Town.PassiveEffect.EncounterRate)) / 100.0)
            is not { } foe) return;
        var rng = _game.Random;

        bool over = false;
        string? chaseBoss = null;
        _asking = true;
        _host.Paused = true;
        try
        {
            // 추격대면 적장이 먼저 이름을 댄다(0x00455690) — 뒤쫓는 후원자 하나를 골라 그 명령이라 한다.
            if (foe.Kind == EnemyKind.Chaser && _game.Player.Pursuers.ToList() is { Count: > 0 } chasers)
            {
                // 현역인 후원자 가운데서 먼저 고르고, 없을 때만 물러난 이까지 넣는다(0x0044FD60 이 0x0044FE10 을
                // 「현역만」으로 한 번, 비었으면 「물러난 이도」로 한 번 더 부른다).
                int year = _game.Player.Date.Year;
                var seated = chasers.Where(c => _game.Sponsors?.FindByName(c.Sponsor) is { } s
                                                && _game.Sponsors.IsSeated(s, year)).ToList();
                if (seated.Count > 0) chasers = seated;
                var who = chasers[rng.Next(chasers.Count)];
                chaseBoss = who.Sponsor;
                var boss = _game.Sponsors?.FindByName(who.Sponsor);
                // 서식 0x0055F6A8 「네가 %s%s군. 찾고 있었다! %s%s 너를 토벌하라는 명령이다. 각오해라.」 —
                // 제독 이름 조사는 갈래 10(로/으로, 0x004556CD), 후원자 이름 조사는 갈래 13(로부터/으로부터,
                // 0x004556AD)이고, 후원자 자리는 그 인물 객체의 이름(가상 함수 0)이다. 창 제목은 「해적」(0x0055F6A0).
                // 예전에는 「…이군」 · 「{이름} {경칭}께서」 · 제목 「해전」이었다.
                string me = _game.Player.CallName, lord = boss?.Name ?? who.Sponsor;
                ConfirmDialog.Tell(this,
                    $"네가 {me}{NameToken.Of(me, 10)}군. 찾고 있었다! {lord}{NameToken.Of(lord, 13)} " +
                    "너를 토벌하라는 명령이다. 각오해라.",
                    "해적", PersonFace(Encounter.ChaserLeader));
            }

            // 조우의 말은 모두 한 사람이 한다 — 부관, 없으면 뱃사람(0x004555BC 가 처음에 집는다).
            var face = MateFace();
            ConfirmDialog.Tell(this, Encounter.GreetOf(foe, rng), Encounter.TitleOf(foe.Kind), face);

            // 고르기 창은 제목도 「취소」 줄도 없이 세 줄뿐이다(0x0045582D → 0x004878A0(목록, 0, 0, 0, 0)).
            // 모드 「자동 도망」이면 고르기 창 없이 도망(1)이다.
            int pick = GameSettings.AutoFlee ? 1 : ChoiceDialog.Pick(this, "", Encounter.Choices);
            switch (pick)
            {
                case 0 when Talked(foe, rng, face): return;  // 교섭이 되면 그대로 끝난다
                case 1:
                    // 원본도 굴리고 나서 동전을 돌린다(0x00455B8D → 0x00455B98) — 멎은 쪽이 곧 결과다.
                    bool fled = Encounter.Escapes(_game.Player, foe, rng,
                                                  MateRow(0) is { } who && who.Stats.Length > Ability.Luck
                                                      ? who.Stats[Ability.Luck] : 0);
                    EffectPopup.PlayCoin(this, _game, fled, MapAreaOnScreen());
                    if (fled)
                    {
                        ConfirmDialog.Tell(this, Encounter.FledWord(rng), "도망성공", face);
                        return;
                    }
                    ConfirmDialog.Tell(this, Encounter.CaughtWord(rng), "도망실패", face);
                    break;
                case 2:
                    ConfirmDialog.Tell(this, Encounter.FightOnWord(rng), "응전", face);
                    break;
            }

            // 여기까지 오면 해전이다 — 조우 함수가 0 을 돌려주면 부른 쪽이 판을 연다(볼트 47).
            // 판의 풍향·세기는 함대 자리의 바다 바람에서 온다(0x00441F1C).
            int leaderId = foe.Leader?.Id ?? Encounter.PirateLeader;
            var foeFace = PersonFace(leaderId);
            EndWeather();   // 해전이 열리면 비가 그친다(0x00443822)

            // 바다에서 마주친 판도 값을 치른다(0x004350F0 은 플래그와 상관없이 돈다) — 플래그가 0 이 아니라
            // 명성이 200 붙고 악명 밑값만 간다.
            int foeNation = _game.PersonTemplates?.Find(leaderId)?.Nation ?? -1;
            int foeCapital = _game.Nations?.Find(foeNation)?.Capital ?? -1;
            var outcome = SeaCombatDialog.Engage(this, _game.Player, foe, rng, face,
                                                (_host.LastWind.Dir, _host.LastWind.Speed), _game.Sfx,
                                                foeFace,
                                                (board, end) => SettleRaid(board, end, foeNation, foeCapital, rng,
                                                                           raid: false),
                                                SeaDuel(leaderId, foe.Name, foeFace), _game.Bgm, game: _game).Outcome;

            // 기함을 잃으면(격침·나포·일기토 패배) 게임이 끝난다 — 보이는 함대 해전(FightFolk)과 같다.
            if (outcome == SeaCombatDialog.Outcome.Defeated)
            {
                GameOver(GameOverDialog.FleetLost);   // 해전 패배는 까닭 2(0x0044386D)
                over = true;
            }
            else if (chaseBoss != null && outcome is SeaCombatDialog.Outcome.Won or SeaCombatDialog.Outcome.EnemyRetreated)
                ChaseFunds(chaseBoss, face);
        }
        finally
        {
            _asking = false;
            _host.Paused = false;
        }

        // 창을 되돌리는 것은 try 밖에서 한다 — 안에서 하면 닫히는 창에 잠금을 풀게 된다.
        if (over) ReturnToTitle();
    }

    /// <summary>추격대 하나를 꾸리는 데 후원자가 쓰는 돈(닢) — 재력 17만~100만 닢이면 2~10번 물리치면 손을 뗀다.</summary>
    private const int ChaseCost = 100_000;

    /// <summary>
    /// 추격대를 물리쳤다 — 보낸 후원자의 돈이 그만큼 줄고, 재력을 다 쓰면 추격을 그만둔다(요청 — 후원자 자금도 끝이 있다).
    /// 원본은 결판을 내기 전까지 끝없이 보낸다.
    /// </summary>
    private void ChaseFunds(string sponsor, uint[]? face)
    {
        int spent = _game.Player.SpendOnChase(sponsor, ChaseCost);
        int wealth = _game.Sponsors?.FindByName(sponsor)?.Wealth ?? 0;
        if (spent < wealth) return;
        _game.Player.SettleBetrayal(sponsor);
        string lord = _game.Sponsors?.FindByName(sponsor)?.Name ?? sponsor;
        ConfirmDialog.Tell(this, $"제독, {lord}{GameUi.Josa(lord, "은", "는")} 추격대를 꾸릴 돈이 바닥난 모양입니다. 이제 더는 쫓아오지 않을 겁니다.",
                           "", face);
    }

    /// <summary>
    /// 적장 — 인물표(능력·기능 날값)와 인물 밑표(나라·직업)에서 짓는다. 못 읽은 칸은 붙박이 값이다.
    /// </summary>
    /// <summary>
    /// 발견 대본이 거는 해전(<c>0D 0D [인물]</c>) — 바다 괴물 넷이 이것으로 덤빈다.
    /// </summary>
    /// <remarks>
    /// 조우 해전과 같은 길이다 — 적장을 인물 표에서 떠 오고, 판의 바람은 함대 자리의
    /// 바다 바람이다(<c>0x00441F1C</c>). 기함을 잃으면 게임이 끝난다.
    /// </remarks>
    /// <param name="ships">대본이 정한 적 배들(<c>7D 06</c>). 없으면 적장 능력으로 짓는다.</param>
    /// <param name="nation">적 배를 짓는 나라(<c>7D 00</c>). −1 이면 적장의 나라다.</param>
    /// <returns>이겼는지와, 져서 게임이 끝났는지.</returns>
    internal (bool Won, bool Over) SeaFight(int person, IReadOnlyList<FleetShip>? ships = null, int nation = -1)
    {
        var rng = _game.Random;
        var leader = CaptainOf(person) ?? Encounter.CaptainOf(person);
        string name = _game.World?.Table.Find(person)?.Name ?? "괴물";
        var foe = Encounter.OfPerson(leader, name);
        var foeFace = PersonFace(person);

        EndWeather();   // 해전이 열리면 비가 그친다(0x00443822)

        // <b>괴물 판은 인물 번호가 271~274 일 때뿐이다</b>(0x004435B0 이 0x10F~0x112 로 가른다). 예전에는 대본 해전을 늘
        // 괴물 판으로 열어, 정복자 퀘스트의 알제 해적(인물 235) 같은 사람과의 판에서도 「괴물이 잠수해 버려…」가 떴다.
        // 사람이면 바다에서 만난 해적과 같은 여느 해전이다 — 그 사람이 이끄는 함대가 선다.
        bool monster = person is >= EnemyFleet.FirstMonster and <= EnemyFleet.LastMonster;

        // 괴물 판은 명성·악명·전리품이 없다 — 이기면 퇴치 삯 한 줄과 무력 오름뿐이다(0x0043550C).
        var outcome = SeaCombatDialog.Engage(this, _game.Player, foe, rng, MateFace(),
                                            (_host.LastWind.Dir, _host.LastWind.Speed), _game.Sfx,
                                            foeFace,
                                            monster
                                                ? (board, end) => SettleRaid(board, end, -1, -1, rng, raid: false,
                                                                             monster: person)
                                                : null,
                                            SeaDuel(person, name, foeFace), _game.Bgm,
                                            monster: monster, game: _game, fleetShips: ships, fleetNation: nation).Outcome;

        if (outcome != SeaCombatDialog.Outcome.Defeated)
            return (outcome == SeaCombatDialog.Outcome.Won, false);

        // 「괴물이 먹어 버렸습니다」는 판 위에서 이미 떴다(SeaCombatDialog.Finish, 0x004351F9).
        GameOver(GameOverDialog.FleetLost);
        return (false, true);
    }

    /// <summary>괴물을 퇴치한 삯 — 능력치를 올리고 그 말을 판 위에 낸다(<c>0x0043553C</c>, 제목 「해전」).</summary>
    private void RewardMonster(Window board, int person)
    {
        var (words, gains) = EnemyFleet.MonsterPrize(person);
        if (words.Length == 0) return;

        // 0x00435545 · 0x0043556C … 가 0x00432C50 으로 올린다 — 보이는 값 1~100 으로 자른다.
        foreach (var (ability, by) in gains) _game.Player.AdjustAbility(ability, by);
        NoticeDialog.Show(board, words, "해전");
    }

    private Captain? CaptainOf(int id)
    {
        var row = _game.World?.Table.Find(id);
        var template = _game.PersonTemplates?.Find(id);
        return Encounter.CaptainOf(id, row?.Stats, row?.Skills, template?.Nation, template?.Job,
                                   template?.Face, template?.Blood);
    }

    /// <summary>그 자리에 앉은 부하의 인물 표 줄. 비었으면 null.</summary>
    private PersonTable.Row? MateRow(int slot)
    {
        string mate = _game.Player.MateAt(slot);
        return mate.Length == 0 ? null : _game.World?.People.FirstOrDefault(p => p.Name == mate);
    }

    /// <summary>
    /// 적장과 말이 통하는지(<c>0x004558B1</c>) — 그 나라 말을 제독 · 말하는 이(부하 자리 0) · 부하 자리 3
    /// 가운데 하나라도 알면 통한다.
    /// </summary>
    private bool SpeaksWithFoe(in Enemy foe)
    {
        int nation = foe.Leader?.Nation ?? -1;
        int tongue = _game.Nations?.Find(nation)?.Language ?? -1;
        if (tongue < 0 || tongue >= Skill.Languages.Length) return true;   // 나라를 모르면 막지 않는다

        if (_game.Player.TongueOf(Skill.Languages[tongue]) > 0) return true;
        foreach (int slot in Engine.Town.KeeperTongue.RelaySlots)
            if (MateRow(slot) is { } row && tongue < row.Languages.Length && row.Languages[tongue] > 0)
                return true;
        return false;
    }

    /// <summary>교섭 한 판. 돈을 물어 물러가면 true.</summary>
    /// <param name="weight">요구액 셈의 덩치 — 바다는 안 준다(척수 x 30), 뭍 무리는 그 인원이다.</param>
    private bool Talked(in Enemy foe, Random rng, uint[]? face, int? weight = null)
    {
        // 추격대·토벌대는 말이 안 통한다(0x0045585C) — 굴림 없이 진 동전이 돈다(0x00455860).
        // 통하는 적이면 굴리고 나서 동전을 돌린다(0x004559C2 → 0x004559CD).
        // 말은 부관이 대신한다 — 부관 웅변과 내 웅변 가운데 높은 쪽이 먹힌다(0x0045597D).
        var speaker = MateRow(0);
        int mateRhetoric = speaker is { } who && who.Skills.Length > Skill.Rhetoric ? who.Skills[Skill.Rhetoric] : 0;
        int mateLuck = speaker is { } row && row.Stats.Length > Ability.Luck ? row.Stats[Ability.Luck] : 0;

        // <b>말이 통해야 굴린다</b>(0x004558B1) — 적장 나라 말을 제독 · 말하는 이 · 부하 자리 3 가운데
        // 아무도 모르면 굴림 없이 「말이 통하지 않습니다…」다. 추격대는 그 앞에서 막힌다(0x0045585C).
        if (!Encounter.CanTalk(foe.Kind) || !SpeaksWithFoe(foe))
        {
            // 진 동전은 말이 안 통하는 적(추격대)일 때만이다(0x00455860). 말을 몰라 막힐 때는 동전 없이
            // 곧장 말이 나온다(0x004558B1 ~ 0x00455978).
            if (!Encounter.CanTalk(foe.Kind)) EffectPopup.PlayCoin(this, _game, false, MapAreaOnScreen());
            ConfirmDialog.Tell(this,
                Encounter.CanTalk(foe.Kind) ? Encounter.NoWordsWord(rng) : Encounter.TalkFailedWord(rng),
                "교섭", face: face);
            return false;
        }

        bool heard = Encounter.Roll(Encounter.TalkOdds(_game.Player, foe.Kind, mateRhetoric, rng, mateLuck), rng);
        EffectPopup.PlayCoin(this, _game, heard, MapAreaOnScreen());
        if (!heard)
        {
            // 굴림에 지면 「교섭이 되지 않는…」 벌이다(0x00455868) — 말이 안 통할 때의 말과 다르다.
            ConfirmDialog.Tell(this, Encounter.TalkFailedWord(rng), "교섭", face: face);
            return false;
        }

        int want = Encounter.Demand(foe, weight);
        // 액수는 부관이 이르고(0x00455A7B), 낼지는 얼굴 없는 상자가 따로 묻는다(0x00455A8F).
        ConfirmDialog.Tell(this, Encounter.DemandWord(want, rng), "교섭", face: face);
        if (!ConfirmDialog.Ask(this, Encounter.PayDemandAsk, "교섭"))
        {
            ConfirmDialog.Tell(this, Encounter.TalkFailedWord(rng), "교섭", face: face);
            return false;
        }

        if (_game.Player.Gold < want)
        {
            // 돈이 모자라면 한 줄을 더 듣는다 — 0x00455AA0 뒤에 0x00455868 로 떨어진다.
            ConfirmDialog.Tell(this, Encounter.TooPoorWord(rng), "교섭", face: face);
            ConfirmDialog.Tell(this, Encounter.TalkFailedWord(rng), "교섭", face: face);
            return false;
        }

        _game.Player.Pay(want);
        ConfirmDialog.Tell(this, Encounter.PaidWord(rng), "교섭", face: face);
        return true;
    }

    /// <summary>
    /// 바다에서 하루가 갈 때 도는 일상 사건(<c>0x00426E80</c> 의 바다 갈래).
    /// </summary>
    /// <remarks>
    /// 세이렌 → 크리스마스 → 생일 → 빙산 차례로 굴려 <b>하루에 하나만</b> 터진다.
    /// 마지막으로 유성이 흐르는데 그 가지는 뭍과 함께 쓴다(<c>0x00427D05</c>).
    /// </remarks>
    private void CheckSeaDailyEvent()
    {
        var player = _game.Player;
        var rng = _game.Random;
        var (lat, _) = _host.ShipLatLon;

        if (SeaEvents.Siren(rng, lat)) { PlayStats.Event("sea:Siren"); Siren(rng); return; }
        if (SeaEvents.Christmas(player.Date)) { Feast(rng, "메리크리스마스, 제독.", "오늘밤은 마음껏 마시자, 건배!", gift: false); return; }
        if (SeaEvents.Birthday(player)) { Feast(rng, "제독의 생일에 건배다.", "제독, 오늘밤은 마셔도 괜찮겠지요?", gift: true); return; }

        if (SeaEvents.Iceberg(rng, player.Date, lat))
        {
            PlayStats.Event("sea:Iceberg");
            _asking = true;
            _host.Paused = true;
            try
            {
                ConfirmDialog.Tell(this, "큰일입니다! 빙산이 흘러오고 있습니다!", face: MateFace());
                PlayEventScene(EventAnimation.Iceberg);      // 잃는 것은 없다
            }
            finally { _host.Paused = false; _asking = false; }
            return;
        }

        if (LandEvents.Meteor(new GameRandom(Environment.TickCount), player.Date.Month)) Meteor();
    }

    /// <summary>
    /// 인어의 노래에 홀린다(<c>0x00426ECA</c>) — 자는 사이에 며칠이 흐르고 몸이 상한다.
    /// </summary>
    private void Siren(Random rng)
    {
        var player = _game.Player;
        _asking = true;
        _host.Paused = true;
        try
        {
            var face = MateFace();
            ConfirmDialog.Tell(this, "제독, 뭔가 기분 좋은 노래 소리가 들리는군요.", face: face);
            ConfirmDialog.Tell(this, "갑자기 졸음이...", face: face);

            // 자는 동안은 <b>항해 날</b>이 그대로 흐른다 — 0x00426FB1 이 깃발 4 를 세우고 0x0044AFD0 을 rand(5)+3 번
            // 돌려 보급·피로·규율·컨디션·항해일수가 날마다 움직이되 사건만 안 난다. 도시의 쉬는 날(AdvanceDays)이 아니다.
            int sleep = SeaEvents.SirenDays(rng);
            var (lat, _) = _host.ShipLatLon;
            for (int d = 0; d < sleep; d++)
            {
                player.PassDayAtSea();
                Engine.Town.Vitality.PassDay(player);
                SeaEvents.PassDay(player, lat, _game.Random, FleetLevel(Skill.Sailing));
                player.Cheer(FleetLevel(Skill.Sailing)
                             - (SeaMoraleStep * (_host.TerrainClass == 1 ? 2 : 1) + SeaEvents.ColdAt(lat)));
            }

            ConfirmDialog.Tell(this, "으, 으...머리가 아프다... 자고 있었나...", face: face);
            // 제독이 혼잣말한다 — 0x00478280(제독)이라 뱃사람 얼굴 #299 가 선다.
            ConfirmDialog.Tell(this, "하아하아, 기분이 안좋다...", face: _game.Faces?.TryGetBgra(SailorFace, female: false));
            ConfirmDialog.Tell(this, "선원들이 불안해 하고 있습니다.", face: face);

            // 0 이 되면 1 로, 100 이 되면 99 로 되돌린다 — 반란과 전멸을 여기서는 안 낸다.
            player.Cheer(-SeaEvents.SirenMoraleDrop(rng));
            if (player.Morale <= 0) player.Cheer(1 - player.Morale);
            player.Tire(SeaEvents.SirenFatigue(rng));
            if (player.Fatigue >= Player.MaxFatigue) player.SetFatigue(Player.MaxFatigue - 1);

            NoticeDialog.Show(this, "피로도가 상승했다");
        }
        finally { _host.Paused = false; _asking = false; }
    }

    /// <summary>크리스마스와 생일(<c>0x0042709D</c> · <c>0x00427115</c>) — 마시고 쉰다.</summary>
    private void Feast(Random rng, string first, string second, bool gift)
    {
        var player = _game.Player;
        _asking = true;
        _host.Paused = true;
        try
        {
            var face = MateFace();
            ConfirmDialog.Tell(this, first, face: face);
            ConfirmDialog.Tell(this, second, face: face);

            player.Tire(-SeaEvents.FeastRest);
            player.Cheer(SeaEvents.FeastMorale);
            if (!gift || player.IsBagFull) return;

            if (!SeaEvents.BirthdayGift(player.AbilityOf(Ability.Charm), player.Morale, player.Fatigue)) return;

            ConfirmDialog.Tell(this, "저희들이 드리는 선물입니다. 받아 주십시오.", face: face);
            int item = SeaEvents.BirthdayItem(rng);
            if (!player.Take(item)) return;

            string got = _game.Items?.Find(item)?.Name ?? $"아이템 {item}";
            NoticeDialog.Show(this, $"[{got}]{GameUi.Josa(got, "을", "를")} 받았다");
        }
        finally { _host.Paused = false; _asking = false; }
    }

    /// <summary>이 피로도부터는 입항 물음이 「모두 지쳐 있으니…」로 바뀐다(<c>0x0048DBCA</c>).</summary>
    private const int TiredToRest = 60;

    /// <summary>바로 앞서 잰 |위도| — 원본의 <c>[함대+0x128]</c> 자리다.</summary>
    private double _polarWas;

    /// <summary>
    /// 극지방 경고와 전멸(<c>0x0048D690</c>). 게임이 이어지면 true.
    /// </summary>
    private bool CheckPolar()
    {
        var (lat, _) = _host.ShipLatLon;
        var step = SeaEvents.PolarAt(lat, _polarWas);
        _polarWas = Math.Abs(lat);
        if (step == SeaEvents.PolarStep.None) return true;

        _asking = true;
        _host.Paused = true;
        try
        {
            if (step == SeaEvents.PolarStep.Warn)
            {
                string way = SeaEvents.PolarWay(lat);
                ConfirmDialog.Tell(this,
                    $"제독, 너무 춥습니다! 더 이상 {way}{GameUi.Josa(way, "으로", "로")} 가는 것은 위험합니다!",
                    face: MateFace());
                return true;
            }

            if (step == SeaEvents.PolarStep.Alarm)
            {
                ConfirmDialog.Tell(this, SeaEvents.PolarAlarmWord(_host.IsOnLand), face: MateFace());
                return true;
            }

            ConfirmDialog.Tell(this, SeaEvents.PolarDoomWord(_host.IsOnLand, _game.Random),
                               face: MateFace());
        }
        finally { _host.Paused = false; _asking = false; }

        GameOver(GameOverDialog.FleetLost);   // 극지방 전멸은 까닭 1(0x0048D7FD)
        Dispatcher.BeginInvoke(ReturnToTitle);
        return false;
    }

    private void CheckSeaEvent()
    {
        var (lat, _) = _host.ShipLatLon;
        if (SeaEvents.Roll(_game.Player, lat, _game.Random, MateSheetAt) is not { } kind) return;
        PlayStats.Event($"sea:{kind}");

        if (kind == SeaEventKind.Mutiny) { Mutiny(); return; }
        if (Plagued(kind)) return;

        var storm = SeaEvents.Resolve(_game.Player, kind, _game.Random);

        _asking = true;
        _host.Paused = true;
        // 폭풍 · 눈보라가 오는 동안은 구름을 걷는다 — 맑은 날 구름이 그대로 떠 있으면 어색하다.
        _host.CloudsHidden = true;
        try
        {
            // 폭풍 말은 모두 부관(없으면 뱃사람 #299) 얼굴이다 — 0x00478280(0x0047CC60(0, 1)).
            string word = storm.Word;
            var face = MateFace();
            ConfirmDialog.Tell(this,
                $"제, 제독, 큰일입니다! {word}{GameUi.Josa(word, "이", "가")} 오고 있습니다!!", face: face);
            ConfirmDialog.Tell(this, "빨리 돛을 접어라! 어떻게 해서든지 버텨라!!", face: face);
            PlayEventScene(kind == SeaEventKind.Storm ? EventAnimation.Storm : EventAnimation.Blizzard);

            if (storm.Lost.Count > 0)
            {
                // 배 이름은 「,  %s호」(0x005351E8, 쉼표 뒤 두 칸)로 잇는다.
                string names = string.Join(",  ", storm.Lost.Select(n => $"{n}호"));
                ConfirmDialog.Tell(this,
                    $"제독 {names}{GameUi.Josa(names, "이", "가")} 눈에 띄지 않습니다. " +
                    $"{word}에서 놓친 것 같습니다.", face: face);
                if (storm.Cargo is { Any: true } gone)
                    ConfirmDialog.Tell(this, $"그 배에 실려 있던 짐도 함께 잃었습니다. ({gone.Text(_game.Goods)})", face: face);
            }
            else if (_game.Player.CrewShares.Any(c => c <= 0))
            {
                // 배를 놓치지는 않았어도 <b>승원이 0 인 배</b>가 생겼으면 「간신히…」 대신
                // 인원 부족 말이다(0x004750C5 — 0x00474FD1 이 승원 0 인 배를 보고 세운 깃발).
                string names = string.Concat(_game.Player.Ships.Select(s => $", {s.Name}호"));
                ConfirmDialog.Tell(this,
                    $"제독{names}{GameUi.Josa(names, "이", "가")} 인원 부족입니다!", face: face);
            }
            else
            {
                ConfirmDialog.Tell(this, kind == SeaEventKind.Storm
                    ? "간신히 빠져 나왔습니다만, 선원들이 지쳐 있습니다. 어디서 휴양하는 것이 좋겠습니다."
                    : "간신히 빠져 나왔습니다만, 선원들이 얼어있습니다. 어딘가 상륙해서 몸을 녹이는 것이 좋을 것 같습니다.",
                    face: face);
            }
        }
        finally
        {
            _host.CloudsHidden = false;
            _host.Paused = false;
            _asking = false;
        }
    }

    /// <summary>
    /// 반란 — 선원 대표가 나서서 승부를 걸어 온다.
    /// </summary>
    /// <remarks>
    /// 문구는 원본 것 그대로다 — <c>0x00535330</c> "제독, 큰일입니다. %s%s 반란을
    /// 일으켰습니다!…" · <c>0x00535390</c> "제독, 이대로 %s%s 계속할 작정이라면…" ·
    /// <c>0x00535400</c> "그러니, 모두가 보는 앞에서 나와 승부하자!…" ·
    /// <c>0x005354A0</c> "반란을 진압했습니다".
    ///
    /// 배를 탔으면 "선원"(<c>0x00535320</c>)과 "항해"(<c>0x005353F0</c>)와
    /// "물고기"(<c>0x00535478</c>), 뭍이면 "대원"·"탐험"·"새" 로 갈린다.
    /// </remarks>
    /// <summary>
    /// 쥐 · 괴혈병 · 전염병과 그 귀띔. 맡았으면 true.
    /// </summary>
    /// <remarks>
    /// 문구는 원본 것 그대로다. 말하는 이는 부관이라 <b>부관 얼굴</b>이 함께 선다 —
    /// 원본도 <c>0x0047CC60(0, 0)</c> 으로 부하 첫 자리를 집어 넘긴다.
    /// <code>
    ///   0x00534D88  쥐        제독 큰일입니다! 쥐가 대량으로 발생했습니다…
    ///   0x00534F68  괴혈병    제독 큰일입니다! 선원들이 픽픽 쓰러지기 시작했습니다…
    ///   0x005350C8  전염병    제독, 큰일입니다! 유행병이 퍼지고 있습니다…
    ///   0x00534DE0  귀띔      제독! 모두 약해져 있습니다. 슬슬 상륙하는 것이 좋겠습니다.
    ///   0x00534FC8  귀띔      제독! 이상한 병이 돌고 있습니다. 상륙하는 것이 좋겠습니다.
    ///   0x00534E20  보리      제독, 선원들이 약해져 있습니다. 제독의 지시대로 보리를 먹이겠습니다.
    ///   0x00534E68  보리      제독, 선원들이 약해져 있으니 보리를 먹이겠습니다.
    ///   0x00534D60  퇴치      제독, 쥐들이 늘었으므로 퇴치하겠습니다.
    /// </code>
    /// 원본은 병이 돌면 선원을 하나씩 골라 이름을 부르며 죽이는데(<c>0x00534F30</c>
    /// "%s%s 괴혈병에 걸려…") 우리는 함대가 선원을 통째로 태우므로 머릿수만 던다.
    /// </remarks>
    /// <summary>쥐가 들끓을 때 깎이는 규율(<c>0x00474804</c>).</summary>
    private const int RatsMoraleLoss = 10;

    private bool Plagued(SeaEventKind kind)
    {
        string word = kind switch
        {
            SeaEventKind.Rats =>
                "제독 큰일입니다! 쥐가 대량으로 발생했습니다. 어디 상륙해서 퇴치하는 것이 좋겠습니다!",
            SeaEventKind.Scurvy =>
                "제독 큰일입니다! 선원들이 픽픽 쓰러지기 시작했습니다. 어디 상륙해서 휴양하는 것이 좋겠습니다!",
            SeaEventKind.Plague =>
                "제독, 큰일입니다! 유행병이 퍼지고 있습니다. 어딘가 상륙하지 않으면 전멸입니다!",
            SeaEventKind.Weakening =>
                "제독! 모두 약해져 있습니다. 슬슬 상륙하는 것이 좋겠습니다.",
            SeaEventKind.StrangeIllness =>
                "제독! 이상한 병이 돌고 있습니다. 상륙하는 것이 좋겠습니다.",
            SeaEventKind.BarleyByMe =>
                "제독, 선원들이 약해져 있습니다. 제독의 지시대로 보리를 먹이겠습니다.",
            SeaEventKind.BarleyByMate =>
                "제독, 선원들이 약해져 있으니 보리를 먹이겠습니다.",
            SeaEventKind.RatsKilled =>
                "제독, 쥐들이 늘었으므로 퇴치하겠습니다.",
            _ => "",
        };
        if (word.Length == 0) return false;

        // 쥐는 실은 식량이 있어야 인다(0x004746F9 — (식량+9)/10 &gt; 0). 없으면 그날은 아무 일도 없다.
        if (kind == SeaEventKind.Rats && _game.Player.SupplyOf(SupplyKind.Food) <= 0) return true;

        // 병이 터지는 자리에서 HP 가 0 이면 거기서 끝난다(0x004748F6 · 0x00474AA2).
        if (kind is SeaEventKind.Scurvy or SeaEventKind.Plague && DiedOfDisease()) return true;

        // 터진 재해는 함대에 남는다 — 항해가 끝날 때까지 날마다 해를 끼친다(0x004747FF 벌).
        // 터지는 그 자리에서 죽는 사람은 없다 — 사람이 죽고 식량이 주는 것은 날마다의 0x00474DA0 뿐이다.
        _game.Player.Afflict(SeaEvents.AilmentOf(kind));

        // 쥐가 들끓으면 규율이 10 준다(0x00474804 → 0x00474060(-10)).
        if (kind == SeaEventKind.Rats) _game.Player.Cheer(-RatsMoraleLoss);

        // 터진 재해만 사건 스틸을 먼저 세운다(0x004747C4 쥐 #2 · 0x004748EA/0x00474A96 병 #1).
        // 귀띔(약해짐·이상한 병)에는 그림이 없다.
        int picture = kind switch
        {
            SeaEventKind.Rats => EventStillPopup.Rats,
            SeaEventKind.Scurvy or SeaEventKind.Plague => EventStillPopup.Sickness,
            _ => -1,
        };

        _asking = true;
        _host.Paused = true;
        var still = picture >= 0 ? EventStillPopup.Open(this, _game, picture, MapAreaOnScreen()) : null;
        try
        {
            // 반란과 같은 꼴이다 — 대사 창은 스틸 아래에 겹치지 않게 선다.
            ConfirmDialog.Tell(this, word, face: MateFace(), under: still);
        }
        finally
        {
            still?.Close();                          // 대사 창이 닫히면 스틸도 걷는다(0x00473160)
            _host.Paused = false;
            _asking = false;
        }
        return true;
    }

    /// <summary>
    /// 대원이 말하는 얼굴 — <b>부관이 있으면 부관, 없으면 뱃사람(MALE #299)</b>이다.
    /// </summary>
    /// <remarks>
    /// 원본의 말 창 <c>0x00478280</c> 은 얼굴 <c>0x12B</c>(299)에서 시작해, 넘겨받은 사람이 제독 객체
    /// (<c>0x005B60A0</c>)가 아니면 그 사람 얼굴로 바꾼다. 부르는 쪽은 <c>0x0047CC60(0, 1)</c> 로
    /// 부관을 집고 없으면 제독 객체를 넘기므로, 부관이 없을 때 뱃사람 얼굴이 선다(볼트 81).
    /// </remarks>
    /// <summary>그 후원자의 얼굴. 표나 그림을 못 읽으면 null 이고, 그러면 대사만 나온다.</summary>
    private uint[]? SponsorFaceOf(string? name)
    {
        if (name == null || _game.Sponsors?.FindByName(name) is not { } sponsor) return null;
        return _game.Faces?.TryGetBgra(sponsor.Face, sponsor.IsFemale);
    }

    /// <summary>
    /// 그 자리의 부하 신상. 빈 자리면 null 이다.
    /// </summary>
    /// <remarks>
    /// 바다 사건이 기능마다 <b>제독과 어느 한 자리</b>를 견주는 데 쓴다(<c>0x0047CCA0</c>).
    /// </remarks>
    private Player.MateInfo? MateSheetAt(int slot)
    {
        string name = _game.Player.MateAt(slot);
        return name.Length > 0 ? _game.MateInfo(name) : null;
    }

    /// <summary>
    /// 선원이 한 명도 없는 배가 있으면 날마다 한마디 한다 — 「제독, …호, …호가 인원 부족입니다!」.
    /// </summary>
    /// <remarks>
    /// 원본의 바다 하루 뒷정리(<c>0x00474DA0</c>) 끝이다. 배 여덟 칸 가운데 승원(<c>0x0044C7C0</c>)이 0 인
    /// 배가 있으면(<c>0x00474FB4</c>) <b>함대 배 이름을 모두</b> 「, %s호」(<c>0x00535238</c>)로 잇고
    /// 「제독%s%s 인원 부족입니다!」(<c>0x00535240</c>, 조사 이/가)를 부관 아니면 뱃사람이 말한다
    /// (<c>0x00478280</c>). 편성으로 선원을 나눠 태울 때까지 날마다 되풀이된다.
    /// </remarks>
    private void TellCrewShort()
    {
        var player = _game.Player;
        var shares = player.CrewShares;
        if (player.Ships.Count == 0 || !shares.Any(c => c <= 0)) return;

        string names = string.Concat(player.Ships.Select(s => $", {s.Name}호"));
        _asking = true;
        _host.Paused = true;
        try
        {
            ConfirmDialog.Tell(this, $"제독{names}{GameUi.Josa(names, "이", "가")} 인원 부족입니다!", face: MateFace());
        }
        finally
        {
            _host.Paused = false;
            _asking = false;
        }
    }

    private uint[]? MateFace()
    {
        string mate = _game.Player.MateAt(0);
        if (mate.Length > 0 && _game.MateInfo(mate) is { } who && _game.MateFace(who) is { } face)
            return face;
        return _game.Faces?.TryGetBgra(SailorFace, female: false);
    }

    /// <summary>부관이 없을 때 말하는 뱃사람 얼굴 번호(<c>0x00478280</c> 의 <c>0x12B</c>).</summary>
    private const int SailorFace = 299;

    private void Mutiny()
    {
        bool land = _host.IsOnLand;
        string who = land ? "대원" : "선원";
        string what = land ? "탐험" : "항해";
        string beast = land ? "새" : "물고기";

        _asking = true;
        _host.Paused = true;
        try
        {
            // 첫 마디는 <b>부관</b>이(0x0047534A — 0x0047CC60 으로 부하 첫 자리), 둘째·셋째는
            // <b>반란 대표</b>(#212)가 얼굴을 걸고 한다(0x00475383 · 0x004753AA 가 대표 객체를 넘긴다).
            // 원본은 이 동안 사건 스틸 #0 을 뒤에 깔아 둔다(0x00475317 → 0x00472FA0(0)).
            var leaderFace = _game.Faces?.TryGetBgra(MutinyFace, female: false);
            var still = EventStillPopup.Open(this, _game, EventStillPopup.Mutiny, MapAreaOnScreen());
            try
            {
                // 대사 창은 스틸 <b>아래</b>에 겹치지 않게 선다 — 게임 화면이 그렇다.
                ConfirmDialog.Tell(this,
                    $"제독, 큰일입니다. {who}{GameUi.Josa(who, "이", "가")} 반란을 일으켰습니다!  " +
                    $"{who}의 대표가 제독께 할 이야기가 있다고 합니다!", face: MateFace(), under: still);
                ConfirmDialog.Tell(this,
                    $"제독, 이대로 {what}{GameUi.Josa(what, "을", "를")} 계속할 작정이라면 우리들은 " +
                    "전멸이다. 우리들은 당신과 함께 죽을 마음이 없다.", face: leaderFace, under: still);
                ConfirmDialog.Tell(this,
                    "그러니, 모두가 보는 앞에서 나와 승부하자! 당신이 이기면 얌전히 따르겠다. " +
                    $"그러나, 내가 이기면 {beast}의 먹이가 될 줄 알아라.", face: leaderFace, under: still);
            }
            finally
            {
                still?.Close();                      // 일기토 판이 뜨기 전에 걷는다
            }

            // 굴림 하나로 갈음하던 것을 <b>진짜 일기토 판</b>으로 바꿨다. 술집이 쓰는
            // 그 판(DuelDialog)이고, 상대만 그 자리에서 지어 세운다.
            var dice = new GameRandom(Environment.TickCount);
            // 반란은 판 종류 7 이라 <b>부관을 대신 내보낼지 묻는다</b>(0x004A8680 의
            // 종류 <= 2 또는 >= 7).
            var stand = SeaSendMate(this, dice);
            var duel = new Engine.Town.Duel(
                stand is { } fighter
                    ? new Engine.Town.Duel.Fighter(fighter.Name, fighter.Body, fighter.Might,
                                                   fighter.Sword, fighter.Luck,
                                                   BestItem(Engine.Town.Duel.WeaponCategory),
                                                   BestItem(Engine.Town.Duel.ArmorCategory))
                    : MyFighter(),
                Engine.Town.Duel.Armed(MutinyLeader(dice), 1, dice, _game.Items),
                _game.Player.Items.Contains(Engine.Town.Duel.EdithShieldId),
                Environment.TickCount);
            // 배경은 뭍이면 초원, 바다면 배 갑판이다.
            // 대표 얼굴은 #212 다 — 원본이 [대표+8] 에 0xD4 를 박는다(0x00475279).
            DuelDialog.Show(this, duel, dice,
                            _game.Faces?.TryGetBgra(MutinyFace, female: false),
                            _game.Fighters, foeSet: 1,
                            myFace: _game.DuelFace(stand),
                            arena: land ? DuelArt.Field : DuelArt.Deck,
                            // 반란도 일기토 판이라 트랙 11 이 돈다(0x004AA8A0).
                            bgm: _game.Bgm);

            // 대신 나간 사람이 다친다(0x004AA5CA).
            if (stand is { } hurtStand) _game.Player.HurtMate(hurtStand, duel.BodyLost);
            else _game.Player.Hurt(duel.BodyLost);

            if (duel.Won == true)
            {
                _game.Player.Cheer(SeaEvents.MutinyCheer);
                // 반란 판(종류 7)은 처형·놓아 준다·모두 뺏는다가 없다(0x004AA2C9). 원본은 둘 중
                // <b>하나만</b> 낸다(0x004753F8): 부하 첫 자리가 있으면 그 사람이 「이것으로 불만
                // 없겠지!」, 없으면 알림 「반란을 진압했습니다」. 예전에는 둘을 잇달아 냈다.
                if (_game.Player.MateAt(0).Length > 0)
                    ConfirmDialog.Tell(this, "이것으로 불만 없겠지!", face: MateFace());
                else
                    NoticeDialog.Show(this, "반란을 진압했습니다");
                // 규율이 도로 올랐으니 띠에 남아 있던 불만 글도 걷는다.
                Say("");
                return;
            }

            // 지면 대표가 마지막 한마디를 한다 — 반란 판(종류 7)만의 두 마디다
            // (0x004AA0BF 의 rand(2), 0x005344E8 · 0x00534500).
            ConfirmDialog.Tell(this, dice.Next(2) == 0
                ? "자 제독, 죽어라!"
                : $"자네, 제독감이 아니로군. {beast}의 먹이가 더 어울리는군.",
                face: _game.Faces?.TryGetBgra(MutinyFace, female: false));

            // 그리고 <b>게임이 끝난다</b> — 게임도 여기서 끝낸다(0x0044AF40 상태 4).
            NoticeDialog.Show(this,
                $"제독은 {beast}의 먹이가 되었다. 항해는 여기서 끝났다.");

            // 그러고 나서 사건 스틸 한 장과 CONTINUE? 물음이다(0x00410CC2).
            GameOver();
        }
        finally
        {
            _host.Paused = false;
            _asking = false;
        }

        // 창을 되돌리는 것은 try 밖에서 한다 — 안에서 하면 닫히는 창에 잠금을 풀게 된다.
        ReturnToTitle();
    }

    /// <summary>반란 대표의 얼굴 번호 — MALE.CDS #212(<c>0x00475279</c> 의 <c>[대표+8] = 0xD4</c>).</summary>
    /// <remarks>
    /// 인물 <c>+0x08</c> 이 얼굴 칸이다. 예전에 얼굴로 본 <c>0x004752E3</c> 의 <c>0x31</c> 은
    /// <c>+0x34</c> — 능력 여섯의 끝인 <b>신앙심</b>이었다. 게임 화면의 대표(희끗한 머리에
    /// 수염 난 사람)와 #212 가 같다.
    /// </remarks>
    private const int MutinyFace = 0xD4;


    /// <summary>일기토에 선 내 몫. 술집 것과 같다.</summary>
    /// <summary>
    /// 미니 원본의 일기토 — <b>인물표에서 상대를 골라</b> 붙는다.
    /// </summary>
    /// <remarks>
    /// 예전에는 <c>CdsHelper.Duel</c> 의 옛 판을 걸어 두고 손으로 지은 넷 가운데 골랐다.
    /// 그쪽은 몸짓 그림을 아직 안 옮긴 판이라 <b>화면이 딴판</b>이었다 — 배경도 384x136 로
    /// 좁고 사람이 안 움직인다. 여기서는 반란·해전이 쓰는 그 판(<see cref="DuelDialog"/>)을
    /// 그대로 쓴다.
    ///
    /// 상대의 무기·갑옷은 <b>0</b> 이다. 인물표에 지닌 것이 안 적혀 있어 지어낼 수가 없다 —
    /// 대원 대표(<see cref="MutinyLeader"/>)와 같은 결로 둔다. 값은 그 사람의 체력·무력·
    /// 검술·운이 그대로 판을 가른다.
    /// </remarks>
    private void PlayDuel()
    {
        if (DuelFoeDialog.Ask(this, _game.Faces) is not var (who, arena))
        {
            if (Local.Helpers.PersonTable.Open() == null)
                NoticeDialog.Show(this, "인물 표를 읽지 못했습니다", "일기토");
            return;
        }

        var dice = new GameRandom(Environment.TickCount);
        var foe = new Engine.Town.Duel.Fighter(
            who.Name,
            Body: who.Stats.Length > 0 ? who.Stats[0] : 50,
            Might: who.Stats.Length > 2 ? who.Stats[2] : 50,
            Sword: who.Skills.Length > Skill.Sword ? who.Skills[Skill.Sword] : 0,
            Luck: who.Stats.Length > 4 ? who.Stats[4] : 50,
            Weapon: 0, Armor: 0);

        var duel = new Engine.Town.Duel(MyFighter(), foe,
                                        _game.Player.Items.Contains(Engine.Town.Duel.EdithShieldId),
                                        Environment.TickCount);

        DuelDialog.Show(this, duel, dice,
                        _game.PersonFace(who),
                        _game.Fighters, foeSet: FoeDuelSet(who.Id),
                        myFace: _game.Faces?.TryGetBgra(
                            PortraitAges.At(_game.Player.Face, _game.Player.Age,
                                            false, _game.Faces),
                            female: false),
                        arena: arena,
                        bgm: _game.Bgm);
    }

    private Engine.Town.Duel.Fighter MyFighter()
    {
        var me = _game.Player;
        return new(me.CallName.Length > 0 ? me.CallName : "제독",
                   me.AbilityOf(Ability.Body), me.AbilityOf(Ability.Might),
                   me.LevelOf(Skill.Names[Skill.Sword]), me.AbilityOf(Ability.Luck),
                   BestItem(Engine.Town.Duel.WeaponCategory),
                   BestItem(Engine.Town.Duel.ArmorCategory));
    }

    /// <summary>지닌 것 가운데 그 갈래에서 가장 센 효과. 표를 못 읽었으면 0.</summary>
    private int BestItem(int category)
    {
        if (_game.Items is not { } table) return 0;

        int best = 0;
        foreach (int id in _game.Player.Items)
            if (table.Find(id) is { } item && item.Category == category && item.Effect > best)
                best = item.Effect;
        return best;
    }

    /// <summary>
    /// 반란 대표를 그 자리에서 지어 세운다.
    /// </summary>
    /// <remarks>
    /// 인물 표에 없는 사람이라 원본도 <c>0x00475240</c> 어름에서 <c>0x004B7C0F</c>(난수)로
    /// 능력을 굴려 채운다. 굴림을 그대로 옮겼다.
    /// <code>
    ///   4752B0  +0x28 무력  = rand(15) + 0x3B   ; 59 ~ 73
    ///   475280  +0x20 체력  = rand(16) + 0x45   ; 69 ~ 84
    ///   475290  +0x24 지력  = rand(16) + 0x27   ; 39 ~ 54
    ///   4752C0  +0x2C 매력  = rand(16) + 0x27   ; 39 ~ 54
    ///   4752D0  +0x30 운    = rand(16) + 0x27   ; 39 ~ 54
    ///   4752E3  +0x34 신앙심 = 0x31              ; 49 못박음
    ///   4752F5  +0x48 검술  = 1                 ; 기능은 +0x40 부터 넷씩이다
    /// </code>
    /// <b>무력이 세다.</b> 59~73 이라 여느 술집 손님보다 한참 위다 — 검술이 1 뿐인 것이
    /// 그나마 숨통이다. 이름은 원본이 이름표에서 굴리는데 그 표를 안 짚어 「대원 대표」로
    /// 갈음한다.
    /// </remarks>
    private static Engine.Town.Duel.Fighter MutinyLeader(GameRandom dice) =>
        new("대원 대표",
            Body: dice.Next(16) + 0x45,
            Might: dice.Next(15) + 0x3B,
            Sword: 1,
            Luck: dice.Next(16) + 0x27,
            Weapon: 0, Armor: 0);

    /// <summary>
    /// 바람 칸의 글 — 풍향·풍속과 상대각, 그리고 그 바람이 내는 함대 속도.
    /// </summary>
    /// <remarks>
    /// 게임 띠에는 없는 칸이다. 돛 효율표가 상대각으로 갈리는 것이 눈에 보여야 삼각돛·
    /// 사각돛을 고르는 뜻이 생겨서 뒀다 — <b>0 이 정순풍, 8 이 정면 역풍</b>이다.
    /// </remarks>
    private string WindLine()
    {
        var (dir, speed, _) = _host.LastWind;
        string where = WorldMapHost.Compass[(dir & 0xF) >> 1];
        return $"풍향: {where}/풍속:{speed}";
    }

    /// <summary>상단 띠의 해류 칸 — 「해류: %s/속도:%d」(<c>0x0056C010</c>, <c>0x0047DF8F</c>).</summary>
    private string CurrentLine()
    {
        var (dir, speed) = _host.LastFlow;
        string where = WorldMapHost.Compass[(dir & 0xF) >> 1];
        return $"해류: {where}/속도:{speed}";
    }

    /// <summary>
    /// 배가 선 자리 둘레를 항해지도에 밝힌다. 원본의 <c>0x00468D90</c> 자리다 —
    /// 지금 칸을 가운데로 반지름 <c>측량 * 8 + 56</c> 칸의 원을 칠한다.
    /// </summary>
    /// <remarks>
    /// 원본은 함대 칸이 <b>바뀌었을 때만</b> 부른다(<c>0x0047D3FE</c>·<c>0x0047D41E</c> 비교 뒤
    /// <c>0x0047D438</c>). 같은 칸에서 되풀이하면 결과는 같고 셈만 는다.
    /// </remarks>
    private void MarkSeen()
    {
        if (_host.ShipCell is not { } cell) return;
        if (_lastMarked == (cell.CellX, cell.CellY)) return;
        _lastMarked = (cell.CellX, cell.CellY);
        _game.Player.Explored.Mark(cell.CellX, cell.CellY, ExploredMap.RadiusFor(SurveyLevel()));
    }

    /// <summary>마지막으로 밝힌 칸. 칸이 바뀔 때만 다시 칠한다.</summary>
    private (int X, int Y)? _lastMarked;

    /// <summary>발견을 마지막으로 재 본 칸. 그 사이를 지나온 칸도 함께 훑는다.</summary>
    private (int X, int Y)? _lastChecked;

    /// <summary>
    /// 한 번에 훑는 칸 수의 위쪽 끝. 이보다 멀리 뛰었으면 지금 칸만 본다 —
    /// 입항·출항처럼 자리가 통째로 옮겨간 것이지 지나온 것이 아니다.
    /// </summary>
    private const int MaxTrail = 64;

    /// <summary>지난번 잰 칸에서 지금 칸까지, 지나온 칸을 차례로 낸다.</summary>
    /// <remarks>
    /// <b>이것이 없으면 좁은 발견물을 밟고도 지나친다.</b> 발견 판정은 100ms 짜리 상태
    /// 시계에 걸려 있는데, 걸음은 화면 프레임마다 나아간다. 뭍의 한 프레임은
    /// <c>(3 x 이동값 + 54) / 10 / 16</c> 칸이라(<see cref="Engine.Sea.Sailing.CellsPerTick"/>)
    /// 이동값이 10 이면 0.5칸, 60프레임이면 초당 서른 칸이다 — 100ms 사이에 서너 칸을
    /// 건너뛴다. 카르낙 거석군의 자리가 <b>X 1226~1227 · Y 291~292 두 칸</b>이라
    /// 지금 칸만 보면 열에 아홉은 못 잡는다.
    /// </remarks>
    private static IEnumerable<(int X, int Y)> Trail((int X, int Y) from, (int X, int Y) to)
    {
        int dx = to.X - from.X, dy = to.Y - from.Y;
        int steps = Math.Max(Math.Abs(dx), Math.Abs(dy));

        if (steps == 0 || steps > MaxTrail) { yield return to; yield break; }

        // 지난번에 이미 본 칸(from)은 건너뛰고 그 다음 칸부터 낸다.
        for (int i = 1; i <= steps; i++)
            yield return (from.X + dx * i / steps, from.Y + dy * i / steps);
    }

    /// <summary>
    /// 사건이 도는 동안 지도를 파랗게 덮거나 걷는다.
    /// </summary>
    /// <remarks>
    /// 덮는 일은 <b>그리는 쪽</b>이 한다(<see cref="Rendering.WorldMapHost.Shaded"/>).
    /// 지도 칸은 <c>HwndHost</c> 라 그 위에 WPF 사각형을 얹어 봐야 밑에 깔린다 —
    /// 처음에 그렇게 넣었다가 화면에서 아무 일도 안 일어나 옮겼다.
    /// </remarks>
    private void Tint(bool on) => _host.Shaded = on;

    /// <summary>
    /// 초심자(EASY) 캐릭터의 개인 퀘스트라인(이야기0·이야기1) 한 장면을 체크한다 — 건물
    /// 조건이 없는(도시·연도·명성만 보는) 장면용이다. 건물 안에서 여는 것은
    /// <see cref="CityPicView.CheckStory"/> 가 따로 본다(같은 <see cref="StoryLog"/> 를 쓴다).
    /// </summary>
    private void CheckStory(int building) =>
        CheckStory(building >= 0
            ? DisevEvent.EnterBuilding(_game.Player.CityId, building)
            : DisevEvent.EnterCity(_game.Player.CityId));

    /// <summary>이야기 대본을 그 사건(<see cref="DisevEvent"/>)으로 한 장면 돌린다.</summary>
    private void CheckStory(DisevEvent ev)
    {
        if (_game.Player.ActiveStoryBook is { } own) CheckBook(ev, own);
        // 전역 대본(모드 「작위」 따위) — 직업과 상관없이 돈다.
        foreach (string global in StoryLog.GlobalBooks()) CheckBook(ev, global);
    }

    /// <summary>그 책을 그 사건으로 한 장면 돌린다.</summary>
    private void CheckBook(DisevEvent ev, string book)
    {
        if (StoryLog.NextPart(_game.Player, _game, ev, book) is not { } part) return;

        DisevRunner.Run(this, _game, book, part, ev);
        StoryLog.Advance(_game.Player, _game, book, part);

        if (DisevRunner.LastEndedInGameOver)
        {
            GameOver(DisevRunner.LastGameOverPicture);
            ReturnToTitle();
        }
    }

    /// <summary>조건이 안 맞아 넘긴 발견물 — 그 자리를 벗어나기 전에는 다시 안 본다.</summary>
    private int _heldDiscovery = -1;

    /// <summary>이 주인공에게 이미 일러 준, 남이 보고를 끝낸 자리.</summary>
    private readonly HashSet<(Player, int)> _toldScooped = [];

    /// <summary>
    /// 남이 보고를 끝낸 자리에 닿으면 까닭을 일러 준다(원본에 없는 알림) — 원본은 아무 일도 없어 왜 안 찾아지는지 알 길이 없었다.
    /// </summary>
    private void TellScoopedPlace(DiscoveryLog log, (int X, int Y) cell)
    {
        var player = _game.Player;
        if (log.ScoopedAt(player, cell.X, cell.Y, _host.IsOnLand) is not { } row) return;
        if (!_toldScooped.Add((player, row.Id)) || player.ScoopedBy(row.Id) is not { } who) return;

        _asking = true;
        _host.Paused = true;
        try { NoticeDialog.Show(this, $"이곳은 이미 {who}{GameUi.Josa(who, "이", "가")} 발견해 보고했습니다"); }
        finally { _host.Paused = false; _asking = false; }
    }

    private void CheckDiscovery()
    {
        if (_asking || _host.Paused || _host.SeaBlocked) return;
        if (_game.Discoveries is not { } log) return;
        if (_host.ShipCell is not { } cell) return;

        var now = (cell.CellX, cell.CellY);
        var from = _lastChecked ?? now;
        _lastChecked = now;

        int id = -1;
        foreach (var (x, y) in Trail(from, now))
        {
            id = log.At(_game.Player, x, y, _host.IsOnLand);
            if (id >= 0) break;
        }

        if (id < 0) { _heldDiscovery = -1; TellScoopedPlace(log, now); return; }
        if (log.Table.Find(id) is not { } row) return;

        // 대본이 있는데 조건이 안 맞으면(힌트가 없으면) <b>아무 일도 없다</b> — 원본은 대본만 틀고 대본이 고를 몸통이
        // 없으니 발견도 안 된다. 같은 자리에 있는 동안은 다시 안 본다(0x0048D495 가 [+0x124] 에 그 번호를 적어 둔다).
        // 예전에는 이것을 「대본 없음」으로 보고 그냥 발견 처리해, 힌트 없이도 존왕의 술잔이 손에 들어왔다.
        if (id == _heldDiscovery) return;
        if (DisevRunner.Probe(this, _game, id) == DisevRunner.ScriptState.Held) { _heldDiscovery = id; return; }
        _heldDiscovery = -1;

        // 알리는 동안 배가 계속 가면 다음 칸에서 또 뜬다.
        _asking = true;
        _host.Paused = true;
        bool over = false;
        try
        {
            // 사건이 도는 동안 지도가 파래진다.
            Tint(true);

            // DISEV.CDS 에 대본이 있으면 <b>그것이 다 한다</b> — 부하 대사 · 동영상 · 음원 ·
            // 아이템 · 발견까지. 카르낙 거석군(19번)은 열세 줄짜리다.
            bool scripted = DisevRunner.Run(this, _game, id);
            if (!scripted) PlainNotice(row);

            // 대본이 게임 오버(명령 4A)로 끝났으면 — 피라미드에서 성배 퍼즐에 지면 그렇다 —
            // 발견을 적지 않고 게임을 끝낸다. 반란에 졌을 때와 같은 차례다.
            if (DisevRunner.LastEndedInGameOver)
            {
                over = true;
                GameOver(DisevRunner.LastGameOverPicture);
            }

            // 대본이 돌았으면 발견은 <b>대본의 01 0B 만</b> 적는다 — 원본의 발견 판정(0x0048D3F0)은
            // 대본 뒤에 결과 코드만 볼 뿐 발견을 따로 안 적는다. 예전에는 여기서 늘 적어서 존왕의
            // 술잔(104)을 낚시에 지고도(대본은 4E 로 끝남) 손에 넣었다. 대본이 없을 때만 여기서 적는다.
            // 발견물 아이템은 여기서 안 든다 — 발표할 때 들어온다(GameInfo.VirtualItems).
            if (!over && !scripted) log.Discover(_game.Player, id);

            // 대본 결과가 0 이나 1 이면 그 발견물 줄의 +0x17 에 비트 0(깃발 0x0100)을 세운다(0x0048D569) —
            // 발견 판정 0x004AAD20 이 첫 줄에서 그것을 보고 막으므로 그 자리 사건은 다시 안 뜬다.
            if (!over) DiscoveryLog.Settle(_game.Player, id, scripted);
            // 괴물을 놓쳐 매듭을 안 지었으면(모드 「괴물 다시 만나기」) 그 자리를 벗어날 때까지는 다시 안 띄운다 —
            // 안 그러면 다음 걸음에 곧바로 또 만난다. 예전에 매듭진 괴물을 모드로 다시 만난 것(DiscoveryLog.Rematch)은
            // 이미 매듭이 서 있으므로 매듭 여부로 거르지 않는다 — 모드가 꺼져 매듭지었으면 어차피 다시 안 뜬다.
            if (!over && DisevRunner.LastMissedMonster) _heldDiscovery = id;
            // 사람이 지은 발견물의 미니게임에 졌을 때도 같다(결과 2 — 매듭이 안 선다). 그 자리를 벗어났다 오면 다시 한다.
            else if (!over && DisevRunner.LastResult == 2 && UserDiscoveries.Record(id) != null) _heldDiscovery = id;
        }
        finally
        {
            // 찾았으면 지도에 돋는다 — 못 찾은 동안 바탕 타일로 덮여 있었다.
            HideCities();

            Tint(false);
            _host.Paused = false;
            _asking = false;
        }

        // 창을 되돌리는 것은 try 밖에서 한다 — 안에서 하면 닫히는 창에 잠금을 풀게 된다.
        if (over) ReturnToTitle();
    }

    /// <summary>
    /// 대본이 없을 때의 발견 알림 — 동영상 한 편과 한 줄이다.
    /// </summary>
    /// <remarks>
    /// 자리에서 발견했을 때 원본이 쓰는 것은 <b>짧은 꼴</b>이다 —
    /// <c>0x00544720</c> "%s%s 발견했다!"(<c>0x004B3801</c> 이 쓴다). 긴 꼴
    /// "%s%s [%s]%s 발견했습니다"(<c>0x00538490</c>) 는 항구에서 <b>보고</b>할 때다.
    /// </remarks>
    private void PlainNotice(in DiscoveryTable.Record row)
    {
        MoviePlayer.Play(this, DiscoveryDialog.MovieOf(_game.Directory, row.Movie), _game.Bgm);

        string found = $"{row.Name}{GameUi.Josa(row.Name, "을", "를")} 발견했다!";

        // 동영상을 튼 뒤에는 그림을 또 세우지 않는다. 그림만 있는 것이면 그림을 낸다.
        if (row.Movie >= 0) NoticeDialog.Show(this, found);
        else DiscoveryDialog.Show(this, _game.Stills, row.Picture, found);
    }

    /// <summary>
    /// 커맨드의 「항해일지를 본다」 — 연표와 같은 창을 쪽 갈래만 달리해 띄운다(<c>0x004246C0</c>).
    /// </summary>
    private void ShowLogbook() =>
        ChronicleDialog.ShowLogbook(this, _game.Player, _game.Discoveries?.Table);

    /// <summary>
    /// 「도시좌표」(<c>0x004269F0</c>) — 가 본 도시를 골라 위도·경도를 듣는다.
    /// </summary>
    /// <remarks>
    /// 가 본 곳(도시 레코드 <c>+0x04</c> 의 <c>0x80</c>, <see cref="Support.Local.Models.Player.Visited"/>)이
    /// 열여섯 곳 이상이면 문화권부터 고르고(맨 끝에 「전도시 일람」), 그 밑이면 바로 도시 목록이다.
    /// 측량사 자리에 사람이 있으면 <b>그 사람이 말하고</b>, 없으면 얼굴 없는 알림이다(<c>0x00426C6E</c>).
    ///
    /// 한 번 듣고 끝나지 않는다 — 좌표를 말한 뒤 <b>고르던 목록으로 돌아가</b> 취소할 때까지 돈다
    /// (<c>0x00426D50</c> 이 <c>0x00426AC3</c> 으로 되돌린다).
    /// <list type="bullet">
    /// <item>도시 목록만 낼 때 — 목록을 다시 낸다. 취소하면 끝난다.</item>
    /// <item>문화권의 도시 목록 — 문화권 창으로 돌아간다. 도시 목록을 취소해도 그렇다(<c>0x00426B78</c>).</item>
    /// <item>「전도시 일람」 — 그 뒤로는 <b>전도시 목록에 머문다</b>(<c>[esp+0x1C]</c> = 1, <c>0x00426B8A</c>).
    ///   거기서 취소하면 문화권 창으로 안 돌아가고 끝난다.</item>
    /// </list>
    /// 안내 글(<c>0x005333E0</c>)은 들어설 때 한 번만 낸다(<c>0x00426AB4</c>).
    /// </remarks>
    private void ShowCityCoordinates()
    {
        var player = _game.Player;
        var rows = _game.CityRows;
        var seen = new List<int>();
        for (int city = 0; city < CityExeTable.Count; city++)
            if (player.Visited(city) && CityCoordinates.Of(rows, city) != null) seen.Add(city);

        // 고를 도시가 없으면 말없이 물린다 — 원본(0x004269F0)에는 빈 목록을 알리는 말이 없다.
        if (seen.Count == 0) return;

        _asking = true;
        _host.Paused = true;
        try
        {
            bool byRegion = seen.Count >= CityCoordinates.AskRegionFrom;
            if (byRegion) NoticeDialog.Show(this, CityCoordinates.Guide);

            while (true)
            {
                var list = seen;
                if (byRegion)
                {
                    // 한양은 원본과 달리 「동아시아」 문화권이다(CityCultureEdits.NativeOf) — 중국 바로 뒤에 둔다.
                    int Region(int c) => rows?.CultureOf(c) ?? -1;
                    var regions = seen.Select(Region)
                                      .Where(r => r >= 0 && r < CityCoordinates.Regions.Length)
                                      .Distinct().OrderBy(CityCoordinates.RegionRank).ToList();
                    var names = regions.Select(CityCoordinates.RegionName).ToList();
                    names.Add(CityCoordinates.AllCities);

                    int at = ChoiceDialog.Ask(this, "", names);
                    if (at < 0) return;
                    if (at >= regions.Count)
                    {
                        byRegion = false;           // 전도시 일람 — 이제부터는 전도시 목록에 머문다
                        continue;
                    }
                    list = [.. seen.Where(c => Region(c) == regions[at])];
                }

                int pick = ChoiceDialog.Ask(this, CityCoordinates.CityListTitle,
                                            [.. list.Select(_game.CityName)]);
                if (pick < 0)
                {
                    if (byRegion) continue;         // 문화권 창으로 돌아간다
                    return;
                }

                int city = list[pick];
                if (CityCoordinates.Of(rows, city) is not { } spot) continue;

                string name = _game.CityName(city);
                string mate = player.MateAt(CityCoordinates.SurveyorSlot);
                if (mate.Length > 0 && player.MateInfoOf(mate) is { } who)
                    TalkDialog.Say(this, _game.MateFace(who), "",
                                   $"{name}{NameToken.Of(name, 9)} {spot.Words}");
                else NoticeDialog.Show(this, $"{name}  {spot.Words}");
            }
        }
        finally
        {
            _host.Paused = false;
            _asking = false;
        }
    }

    /// <summary>
    /// 도시 밖에서 하루 — 제독 HP 를 닳리고, 문턱을 막 넘었으면 부관이 말한다(<see cref="Vitality.PassDay"/>).
    /// </summary>
    /// <remarks>
    /// <b>여기서는 안 죽는다.</b> 원본이 HP 0 을 보는 자리는 둘뿐이다 — 도시에 들어설 때(<c>0x00492717</c>)와
    /// 병이 새로 터질 때(<c>0x004748F6</c> · <c>0x00474AA2</c>)다. 바다에서는 0 인 채로 계속 떠 있는다.
    /// </remarks>
    private void PassVitalityDay()
    {
        var player = _game.Player;
        if (Vitality.PassDay(player) is { } warn)
        {
            _host.Paused = true;
            _asking = true;
            TalkDialog.Say(this, MateFace(), "", warn);
            _asking = false;
            _host.Paused = false;
        }
    }

    /// <summary>
    /// 병이 새로 터지는 자리에서 HP 가 0 이면 그대로 끝난다(<c>0x004748F6</c> · <c>0x00474AA2</c> →
    /// <c>0x0044AF40(0)</c>). 끝났으면 true.
    /// </summary>
    private bool DiedOfDisease()
    {
        if (Vitality.DiseaseDeath(_game.Player) is not { } death) return false;

        _host.Paused = true;
        _asking = true;
        TalkDialog.Say(this, MateFace(), "", "제독, 정신차리십시오! 제독, 제독!");   // 0x00534ED0
        NoticeDialog.Show(this, death);                                              // 0x00534F30 · 0x00535090
        GameOver();
        _asking = false;
        Dispatcher.BeginInvoke(ReturnToTitle);
        return true;
    }

    /// <summary>
    /// 입항한 도시의 그림을 지도 한가운데에 띄운다. CITYCG.CDS 가 없거나 그림을 못 풀면
    /// 조용히 넘어간다 — 그림은 덤이고, 입항은 이미 끝났다.
    /// </summary>
    /// <remarks>
    /// 도시에 들어가 있는 동안에는 곡이 바뀌고 지도에 남색 막이 씌워진다. 창은 모달이 아니다 —
    /// 모달이면 함대 창 제목 줄이 죽는다. 그래서 창이 닫힐 때 곡·막·멈춤을 함께 푼다.
    /// </remarks>
    /// <returns>도시 창을 띄웠으면 true.</returns>
    private bool ShowCityPicture(int city, string name, bool enterHome = false, bool resumed = false)
    {
        // 그림도 건물 표도 Game 이 처음 쓸 때 연다. 둘 중 하나라도 없으면 도시 화면을 안 연다.
        if (_game.CityPics == null || _game.Buildings == null) return false;

        // 행적에 적는다(원본 갈래 0, 0x0049270F — 도시 화면을 펼 때) — 은퇴하면 이 줄들이 누적 캐릭터의 발자취가 되고,
        // 네비게이션 「최근 방문 도시」 탭도 이것을 본다. 예전에는 커맨드로 들어가는 길(EnterCity)에서만 적어, 다가가서
        // 들어가는 보통 길로는 한 줄도 안 남아 탭이 안 떴다. 세이브를 불러 도시에서 재개할 때는 새 입항이 아니라 안 적는다.
        if (!resumed) _game.Player.Note(Player.TraceArrival, city, _game.Player.Nation);

        // 새 판의 모항·도시에서 재개하는 길은 EnterCity 를 거치지 않는다.
        // 이때도 항해가 끝난 것이므로 해상재해를 푼다 — 입항이라 말은 없다.
        if (enterHome || resumed) EndVoyage(speak: false);

        // 도는 곡은 문화권마다 다르다 — 세우타 같은 중근동 도시는 딴 곡이다.
        // 문화권은 건물에 들어갈 때 뜨는 타원 사진을 고르는 데도 쓴다(BuildingPhoto).
        string culture = _game.CultureOf(city);
        int track = BgmPlayer.CityTrackFor(culture, _game.CityRows?.CultureOf(city) ?? -1);

        // 도시에 들어서면 비·눈이 그친다(0x0048EACA — 빗소리도 끊는다, 0x0048EA69).
        EndWeather();

        // 바다로 들어서면 함대가 이 도시에 닻을 내린다(0x0048B54E). 말로 걸어 들어오면 안 바뀐다.
        bool bySea = !_host.IsOnLand;
        if (enterHome || bySea) _game.Player.MoorAt(city);
        // 함대가 기다리는 도시로 <b>걸어 돌아왔으면 배에 다시 오른다</b> — 성문 건물이 들어설 때
        // 뭍 표시를 끄고 대 둔 바다 자리를 되돌린다(0x0046871F → 0x004745B0).
        else if (_game.Player.FleetCity == city) _host.Embark();

        var dialog = CityPicView.Open(this, _game, city, name, MapAreaOnScreen(), track, culture);
        if (dialog == null) return false;
        _cityView = dialog;
        dialog.Closed += (_, _) =>
        {
            if (_cityView == dialog) _cityView = null;
            _host.RefreshGrownCities();   // 교역소 투자로 규모가 올랐으면 도시 그림을 큰 그림으로(모드 「도시 투자 성장」)
        };

        _game.Bgm.Play(track);
        SetInCity(true);          // 지도에 남색 막을 씌운다(그림 창과는 따로 논다)
        _game.Player.EnterCity(city, name);
        // 네비게이션의 「자주 간 도시」 · 마지막 도시 — 세이브를 불러와 여는 것과 새 판 자택은 안 센다.
        if (!resumed && !enterHome) _game.Player.CountVisit(city);
        // 건물 조건 없이 도시·연도·명성만으로 여는 이야기 장면(장의 첫머리)은 여기서 잡는다 —
        // 건물 안에서 여는 것은 CityPicView.CheckStory 가 따로 본다.
        bool entryDays = !enterHome && !resumed;   // 들어가는 열흘을 아직 안 보냈는지
        CheckStory(-1);
        if (LeftEarly()) return true;

        // 도시에 들어서면 HP 를 본다(0x00492717) — 0 이면 쓰러져 끝나고, 모자라면 부관이 쉬라고 한다.
        if (_game.Player.Condition <= 0)
        {
            var words = Vitality.CollapseWords(_game.Player);
            for (int i = 0; i < words.Length; i++)
            {
                if (i % 2 == 0) TalkDialog.Say(dialog, MateFace(), "", words[i]);
                else NoticeDialog.Show(dialog, words[i]);
            }
            GameOver();
            Dispatcher.BeginInvoke(ReturnToTitle);
            return true;
        }
        if (Vitality.EntryWarning(_game.Player) is { } warn)
            TalkDialog.Say(dialog, MateFace(), "", warn);
        if (LeftEarly()) return true;

        // 자동저장은 <b>실제로 들어섰을 때만</b> — 도시 상태를 반영한 뒤라야 CONTINUE 가 그 도시에서 시작한다.
        // 불러온 판을 여는 길(resumed)과 새 판 자택(enterHome)은 건너뛴다. 예전에는 CONTINUE 로 열 때마다 같은 판이
        // 새 칸에 또 적혀 옛 칸을 밀어냈고, 쓰러질 판(체력 0)도 적어 두어 그 칸을 열면 또 쓰러지며 칸이 늘었다.
        if (!resumed && !enterHome) AutoSaveHere();

        // 그 다음이 도시에 들어서면 발견되는 것 넷이다(0x004928BB) — 인도·향료제도·중국·지팡그 따위.
        if (dialog.DiscoverOnEntry()) return true;
        if (LeftEarly()) return true;

        // 지구를 돌고 계약을 맺은 도시로 돌아왔으면 그 자리에서 세계일주 장면이 돈다
        // (0x00492040) — 항구 명령 창보다 먼저다.
        // 부관이 없으면 뱃사람(299)이 부관 몫 대사를 한다 — 0x0047CC60(0,1) 은 제독을 돌려주지만 말 창 0x00478280 이
        // 제독 객체면 뱃사람 얼굴을 세운다. 예전에는 제독 얼굴로 「제독···이상한데요」라고 했다(버그 리포트 #158).
        if (WorldRouteScene.Due(_game, city))
            WorldRouteScene.Play(dialog, _game, _game.Faces?.TryGetBgra(Inspector.Face, female: false),
                                 MateFace());
        if (LeftEarly()) return true;
        // 들어가는 데 열흘 — 다만 새 판은 이미 자택 안에서 시작하므로 날을 안 보낸다.
        // 원본도 새 판은 1월 1일에 자택 명령 창이 떠 있다. 여기서 열흘을 보내 1월 11일이 되었었다.
        // 세이브를 열어 이어 가는 도시도 이미 들어와 있던 것이라 날을 안 보낸다 — 예전에는 불러올
        // 때마다 열흘씩 흘렀다.
        if (entryDays) PassPortDays();
        entryDays = false;
        // 새 판은 자택 안에서 시작한다 — 원본도 판을 열면 자택 명령 창이 이미 떠 있다.
        if (enterHome) dialog.EnterHome();
        // 닿았으면 바다는 항구 차림표부터, 뭍은 성문을 지나며 부관이 인사한다(0x004A2530).
        // 세이브를 열어 이어 가는 도시는 이미 들어와 있던 것이라 이 대목이 없다.
        else if (!resumed) dialog.Arrive(bySea);
        if (!LeftEarly()) dialog.Closed += (_, _) => Left();
        return true;

        // 들어서며 도는 대사(부관 인사 · 이야기 · 체력 경고)가 떠 있는 채로 네비게이션을 골라 출항하면 도시 창이 여기까지 오기 전에
        // 닫힌다. 예전에는 닫힌 뒤에야 나서는 일(Left)을 걸어 한 번도 안 돌았고, 남색 막과 멈춤이 남아 바다에서 아무것도 안
        // 눌렸다(버그 리포트 #160 · #161). 그럴 때는 남은 입항 일을 건너뛰고 여기서 치른다.
        // 로드 · 첫 화면이 도시 창을 걷은 것이면 이미 딴 게임이 떠 있을 수 있어 아무것도 안 건드린다.
        bool LeftEarly()
        {
            if (!dialog.Gone) return false;
            if (!dialog.Sailed && !dialog.Explored) return true;
            if (entryDays) PassPortDays();
            entryDays = false;
            Left();
            return true;
        }

        // 도시를 나섰다 — 곡 · 막 · 멈춤을 풀고, 걸어 둔 자동항해를 건다.
        void Left()
        {
            // 도시 안에서 걸어 둔 자동항해 목적지 — 출항했을 때만 쓴다. 아래 대사 · 장면이 도는 사이
            // CheckPort 가 지우지 않게 여기서 빼 둔다.
            int sailTo = dialog.Sailed ? _sailTo : -1;
            _sailTo = -1;
            var sailSpot = dialog.Sailed ? _sailSpot : null;
            _sailSpot = null;
            var walkSpot = dialog.Explored ? _walkSpot : null;
            _walkSpot = null;

            SetInCity(false);

            // 항구에서 출항했는데 아직 뭍이면(뭍으로 걸어 들어온 마을이다) 그 마을 앞바다에 배를
            // 띄운다. 예전에는 출항을 따로 안 받아, 말을 탄 채 뭍에 그대로 남았다.
            if (dialog.Sailed && _host.IsOnLand) _host.PlaceAtCity(city);
            // 출항하면 닻을 걷는다(0x0048EB84). 성문으로 나섰으면 함대는 이 도시에 그대로 있다.
            if (dialog.Sailed) _game.Player.MoorAt(-1);
            // 「자동 보급」 · 「자동 모집」 띠는 출항 물음 동안만 보인다 — 바다로 나오면 걷는다. 그냥 두면 띠가 제 참(14초)을
            // 다 채울 때까지 항해 화면 아래에 남는다. 딴 알림은 건드리지 않는다.
            if (dialog.Sailed && HarborMenu.IsAutoNote(_lastNote)) Say("");

            // 성문으로 나섰으면 뭍에 올라 말로 걷는다 — 곡도 뭍 것으로 바뀐다.
            // 이미 뭍에 서 있으면(말로 걸어 들어온 마을이면) Land() 는 거짓을 낸다 — 그때도 걷는
            // 것이다. 예전에는 그 거짓을 그대로 받아 성문으로 나섰는데 출항 곡이 돌았다.
            bool walking = dialog.Explored && (_host.IsOnLand || _host.Land(city));   // 그 도시 쪽 땅에 내린다(#140)
            // 입항한 도시의 성문으로 나섰으면 함대는 항구에 있다 — 바다에 배를 안 그리고 물가 승선도 막는다.
            if (walking) _host.MooredInPort = _game.Player.FleetCity >= 0;
            _game.Bgm.Play(walking ? BgmPlayer.LandTrack : SeaTrackHere());
            // 나오면 닻을 내린 채 선다(0x0048EB32) — 클릭으로 닻을 올려야 간다. 뭍에 오른 뒤에 해야
            // Land() 가 지운 것을 도로 세운다.
            _host.HoldAfterCity();
            _host.Paused = false;
            _asking = false;
            _game.Player.EnterCity(-1);
            // 나오는 데도 열흘 — 다만 닿자마자 뜬 항구 차림표에서 곧장 출항하면 없다(0x00477319).
            if (!dialog.SailedOnArrival) PassPortDays();
            InfoMenu.Close();        // 도시를 나오면 도시정보 창도 같이 걷는다

            // 도시에서 계약을 맺거나 깨거나 보고했으면 목표 유적 그림이 드러나거나 다시 덮인다.
            HideCities();

            // 아래 둘은 <b>정말로 나섰을 때</b>(출항 · 성문)만이다 — 로드 · 게임 종료 · 게임오버가 도시 창을
            // 걷을 때(LoadGame · ReturnToTitle 이 거느린 창을 다 닫는다)도 이 처리기가 돌기 때문이다.
            // 예전에는 그때도 버려질 판으로 이야기 대본이 돌고 갈매기가 날았다.
            if (!dialog.Sailed && !dialog.Explored) return;

            // 주인공 기록만 고쳐 둔다 — 셈은 끌 때 한 번에 보낸다(PlayStats.Close).
            NoteHero();

            // 나선 자리에서 하루를 새로 센다 — 들어오기 전에 쌓인 눈금이 남아 있으면 나서자마자 날이 넘어가
            // 규율이 깎였다. 원본에 있는 것이 아니라 우리가 넣은 것이다.
            _ticks = 0;

            // 대본 대사와 갈매기가 떠 있는 동안은 지도를 세운다 — 상자는 모달이 아니라(GameWindow) 상태 타이머가
            // 그 밑에서 계속 돈다. 안 세우면 대사를 읽는 사이 날이 가고(PassTime) 조우(MeetFolk)가 겹쳐 떴다.
            _asking = true;
            _host.Paused = true;
            try
            {
                // 도시를 나선 사건(갈래 2, 0x0048EBA8 → 0x004AB560(나선 도시))을 이야기 대본에 올린다 —
                // 조건 5F(바다)·60(뭍)이 이것을 본다. 출항하자마자 붙는 해적·이슬람 함대가 이 자리다.
                CheckStory(DisevEvent.LeaveCity(city, _host.IsOnLand));

                // 판을 열거나 불러온 뒤 <b>처음 도시를 나설 때</b>만 — 배로 나섰으면 갈매기가 난다(0x0048EBC2 ·
                // 0x0048EBE5, 뭍이면 [0x005B61B4] 라 없다). 깃발은 어느 쪽으로 나서든 한 번에 내린다.
                if (!_gullsShown)
                {
                    _gullsShown = true;
                    if (!walking && GameSettings.Gulls) PlayEventScene(EventAnimation.Gulls);
                }
            }
            finally
            {
                _host.Paused = false;
                _asking = false;
            }

            // 걸어가기로 한 자리가 있으면 그리로 걷는다. 대본이 딴 데로 끌고 갔으면 걸지 않는다.
            if (walkSpot is { } foot && !_host.SeaBlocked && _host.IsOnLand)
            {
                var (walked, said) = _host.StartAutoWalk(foot.X, foot.Y, foot.City);
                Say(walked ? foot.Say : said);
                return;
            }

            // 세계지도에서 짚어 둔 칸이 있으면 그리로 간다(도시가 아니라 바다 한 자리).
            if (sailSpot is { } at && !_host.SeaBlocked && !_host.IsOnLand)
            {
                var (spotOk, spotMessage) = _host.StartAutoSail(at.X, at.Y);
                if (spotOk) NavStarted("livemap");
                Say(spotOk ? $"{WorldMapHost.SpotText(at.X, at.Y)}까지 {spotMessage}" : spotMessage);
                return;
            }

            // 걸어 둔 목적지가 있으면 닻을 올리고 그리로 간다. 대본이 싸움 · 딴 도시로 끌고 갔으면 걸지 않는다.
            if (sailTo < 0 || _host.SeaBlocked || _host.IsOnLand) return;
            var goal = _sailGoal;
            var (ok, message) = _host.StartAutoSail(goal.X, goal.Y, goal.City, goal.Exact, goal.Kind);
            if (ok) NavStarted(goal.Tag);
            if (ok) _sailTo = sailTo;
            Say(ok ? $"[{_game.CityName(sailTo)}]까지 {message}" : message);
        }
    }

    /// <summary>마을에 들고 나는 데 드는 날수.</summary>
    /// <remarks>
    /// 원본은 마을에 들 때와 날 때 <b>열흘씩</b> 보낸다 — <c>0x004A2AD0(10, 2)</c> 을
    /// 부르는 자리가 도시 쪽 <c>0x0046875A</c>·<c>0x00468786</c> 과 항구 쪽
    /// <c>0x00477326</c> 에 나란히 있다.
    ///
    /// <b>이 스무 날이 빠져 있어 우리 게임이 훨씬 빨랐다.</b> 세비야에서 카르낙 거석군을
    /// 왕복하면 원본이 스무아흐레인데, 그 가운데 스무 날이 들고 나는 값이고 실제로 걷는
    /// 것은 아흐레쯤이다. 우리는 걷는 날만 세고 있었으니 절반이 될 수밖에 없었다.
    /// </remarks>
    /// <remarks>기본은 원본대로 열흘이고, 개발 창 「출입 일수」로 1~10 사이에서 줄일 수 있다.</remarks>
    private static int PortDays => Local.Settings.GameSettings.PortDays;

    /// <summary>마을에 들거나 날 때 설정한 날수(기본 열흘)를 보낸다.</summary>
    private void PassPortDays() => _game.Player.AdvanceDays(PortDays);

    /// <summary>
    /// 원본 화면 조각과 비트맵 글꼴을 한 번만 읽어 <see cref="GameUi"/> 에 넣는다.
    /// 게임 폴더를 아직 모르면 그냥 넘어간다 — 세이브를 열면 다시 부른다.
    /// </summary>
    private void LoadSprites()
    {
        // 게임 폴더를 몰라도 연다 — 조각과 글꼴은 asset 을 먼저 보므로 폴더 없이도 원본 그대로 선다.
        // 예전에는 폴더가 비면 여기서 돌아가 버려 세이브를 안 연 첫 실행에서 메인메뉴가 민색 상자였다.
        // 폴더를 나중에 알게 되면 한 번 더 연다(asset 에 빠진 조각을 CDS 에서 마저 찾는다).
        var dir = _game.Directory;
        if (_spritesTriedFor == dir) return;
        _spritesTriedFor = dir;

        GameUi.Sprites = UiSprites.Open(dir);
        if (GameUi.Sprites == null)
            System.Diagnostics.Debug.WriteLine($"[WorldMap] 화면 조각 없음: {UiSprites.LastError}");

        GameUi.Font = GameFont.Open(dir);
        if (GameUi.Font == null)
            System.Diagnostics.Debug.WriteLine($"[WorldMap] 게임 글꼴 없음: {GameFont.LastError}");
    }

    /// <summary>조각·글꼴을 마지막으로 연 게임 폴더(모르면 빈 문자열). 아직 안 열었으면 null.</summary>
    private string? _spritesTriedFor;

    /// <summary>
    /// 게임 폴더를 잡고 타이틀 곡을 튼다. 지도는 아직 띄우지 않는다 —
    /// 메뉴에서 NEW/LOAD 를 골라야 <see cref="StartMap"/> 로 넘어간다.
    /// </summary>
    // ── 화면 밖 시험(UI/Testing/OffscreenHarness) ─────────────────────────────

    /// <summary>지도 칸 — 화면 밖 시험의 스냅샷이 백버퍼를 읽는다.</summary>
    internal WorldMapHost MapHost => _host;

    /// <summary>
    /// 화면 밖 시험의 바로 시작(<c>CDS_START=sea:&lt;도시&gt;:&lt;선체&gt;</c>) — 타이틀 · NEW GAME 차림을 건너뛰고, 초심자 주인공(라몬)이
    /// 그 선체 한 척을 탄 채 그 도시 앞바다에서 항해 지도로 든다. 이야기 대본은 묶지 않는다(시험 중에 장면이 끼지 않게).
    /// </summary>
    /// <param name="heading">뱃머리(16방위, 0 북 · 반시계).</param>
    /// <param name="sail">참이면 닻을 올리고 그 쪽으로 나아간다.</param>
    /// <returns>잘 들었으면 빈 글, 아니면 까닭.</returns>
    internal string StartAtSeaForTest(int city, string hullKey, int heading, bool sail)
    {
        if (Hull.Find(hullKey) is not { } hull) return $"선체 [{hullKey}] 를 찾지 못했다";

        _game.NewPlayer();
        Beginner.Apply(_game.Player, Beginner.All[0]);
        _game.Player.SetActiveStoryBook("");
        _game.Player.ClearShips();
        _game.Player.Buy(hull, price: 0);
        _game.Player.SetCrew(_game.Player.MaxCrew);
        _game.Player.SetSupply(SupplyKind.Water, 20);
        _game.Player.SetSupply(SupplyKind.Food, 20);
        _game.Player.SetHomePort(city);

        StartMap(fresh: true);
        if (!_started) return $"지도를 열지 못했다 — {_status.Text}";
        if (!_host.PlaceAtCity(city)) return $"도시 {city} 앞바다에 배를 놓지 못했다";
        _askedCity = city;                 // 곧바로 입항을 묻지 않게
        _gullsShown = true;                // 첫 출항 갈매기도 건너뛴다
        _game.Player.EnterCity(-1);
        _host.SetHeading(heading);
        _host.ShowShip = true;
        if (sail) _host.SteerTo(heading);
        _game.Bgm.Play(SeaTrackHere());
        return "";
    }

    /// <summary>
    /// 화면 밖 시험의 육지 시작(<c>CDS_START=land:&lt;도시&gt;:&lt;선체&gt;:&lt;x&gt;:&lt;y&gt;</c>) — 바로 시작과 같이 바다로 든 뒤,
    /// 배는 그 도시 앞바다에 대 두고 말은 그 칸(가까운 육지)에 세운다. 발견물 자리 사건을 화면 밖에서 밟아 볼 때 쓴다.
    /// </summary>
    /// <param name="walk">참이면 그 뱃머리 쪽으로 걸어간다.</param>
    internal string StartAshoreForTest(int city, string hullKey, double x, double y, int heading, bool walk)
    {
        string error = StartAtSeaForTest(city, hullKey, heading, false);
        if (error.Length > 0) return error;
        var (mooredX, mooredY) = _host.ShipCell is { } at ? (at.CellX + 0.5, at.CellY + 0.5) : (x, y);
        if (!_host.PlaceAshore(x, y, mooredX, mooredY, heading)) return $"({x}, {y}) 언저리에 육지가 없다";
        _lastChecked = null;
        _host.SetHeading(heading);
        if (walk) _host.SteerTo(heading);
        return "";
    }

    /// <summary>
    /// 화면 밖 시험(<c>CDS_NAV=&lt;도시&gt;</c>) — 네비게이션에서 그 도시의 첫 길(가장 빠른 길)을 고른 것처럼 자동항해를 건다.
    /// </summary>
    /// <returns>걸었으면 빈 글, 아니면 까닭.</returns>
    internal string NavForTest(int city)
    {
        if (SailGoals(city) is not [var goal, ..]) return $"도시 {city} 로 가는 길 후보가 없다";
        _sailTo = city;
        _sailSpot = null;
        _sailGoal = goal;
        var (ok, message) = _host.StartAutoSail(goal.X, goal.Y, goal.City, goal.Exact, goal.Kind);
        if (!ok) { _sailTo = -1; return message; }
        return "";
    }

    /// <summary>
    /// 화면 밖 시험(<c>CDS_DIALOG=personmove-gate:&lt;도시&gt;</c>, 버그 리포트 #44) — 그 도시에 들어가 도시락 「인물 이동」을 띄운 채
    /// 성문으로 나선 뒤 창을 닫고, 걸음마다 지도 상태를 적는다. 끝에 커맨드 창을 열었다 닫아 말이 다시 서는지도 본다.
    /// </summary>
    internal void PersonMoveGateForTest(int city, Action<string> log)
    {
        EnterCity(city);
        log($"도시에 들었다 — {MapState()}");
        Dispatcher.BeginInvoke(() =>
        {
            log($"인물 이동 창이 떠 있다 — {MapState()} · 창 {string.Join(",", OwnedWindows.OfType<Window>().Select(w => w.GetType().Name))}");
            _cityView?.ExploreForTest();
            log($"성문으로 나섰다 — {MapState()}");
            foreach (var w in OwnedWindows.OfType<PersonMoveDialog>().ToList()) w.Close();
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        MenuItem(() => PersonMoveDialog.Show(this, _game))();
        log($"인물 이동 창을 닫았다 — {MapState()}");
        var anchor = (FrameworkElement)_screen;
        ShowCommandMenu(anchor, new Point(100, 100));
        CommandMenu.Close();
        Dispatcher.BeginInvoke(() => log($"커맨드 창을 열었다 닫았다 — {MapState()}"),
                               System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    /// <summary>
    /// 화면 밖 시험(<c>CDS_DIALOG=townwalk:&lt;도시&gt;:&lt;목적지&gt;</c>) — 함대가 없는 도시에 든 채 세계지도에서 그 도시로 자동이동을 고른 것처럼 하고,
    /// 2초마다 자리를 적는다.
    /// </summary>
    internal void TownWalkForTest(int city, int goal, Action<string> log)
    {
        // 그 도시 앞에 내려 걸어 들어간다 — 배는 딴 도시(시작한 제노바)에 둔 것으로 친다.
        _host.PlaceAtCity(city);
        _host.Land(city);
        // 내리자마자 「도시가 보입니다」 · 입항 물음이 뜬다 — 시험 장치가 Enter 로 넘겨 도시에 든 뒤에 고른다.
        var wait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        wait.Tick += (_, _) =>
        {
            if (_cityView == null) { if (!_asking) Dispatcher.BeginInvoke(() => EnterCity(city)); return; }
            wait.Stop();
            _game.Player.MoorAt(28);
            PickTownWalkForTest(goal, log);
        };
        wait.Start();
    }

    private void PickTownWalkForTest(int goal, Action<string> log)
    {
        log($"도시에 들었다 — 함대 {_cityView?.CanSailOut} · {MapState()}");
        GameMapCoords.TryCityCell(goal, out double gx, out double gy);
        log($"{_game.CityName(goal)}({gx:0},{gy:0}) → 돌아온 말 [{SailToCityAt(gx, gy)}]");
        int ticks = 0;
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) =>
        {
            log($"{++ticks * 2}초 — 자리 {_host.ShipCell} · 육지 {_host.IsOnLand} · 자동 {_host.AutoSailing} · {MapState()} · 띠 [{_lastNote}] · 창 {string.Join(",", OwnedWindows.OfType<Window>().Where(w => w.IsVisible).Select(w => w.GetType().Name))}");
            if (ticks >= 7) timer.Stop();
        };
        timer.Start();
    }

    /// <summary>
    /// 화면 밖 시험(<c>CDS_DIALOG=navgreet:&lt;도시&gt;:&lt;목적지&gt;[:sea|calm]</c>, 버그 리포트 #160 · #161) — 걸어서(sea · calm 이면 배로) 그 도시에 들어
    /// 부관 대사가 떠 있는 채로 네비게이션을 고른 것처럼 출항하고, 걸음마다 지도 상태를 적는다.
    /// calm 은 부관이 없어 대사 없이 항구 차림표가 뜬 보통 때다(견줄 것).
    /// </summary>
    internal void NavDuringGreetForTest(int city, int goal, string by, Action<string> log)
    {
        string Windows() => string.Join(",", OwnedWindows.OfType<Window>().Select(w => w.GetType().Name));
        // 바로 시작하자마자 뜨는 알림(「도시가 보입니다」 따위)이 있으면 닫고 다시 한다 — 떠 있으면 도시에 못 든다.
        if (_asking || _host.Paused)
        {
            foreach (var box in OwnedWindows.OfType<ConfirmDialog>().ToList()) box.Close();
            var again = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(0.5) };
            again.Tick += (_, _) => { again.Stop(); NavDuringGreetForTest(city, goal, by, log); };
            again.Start();
            return;
        }
        // 출항 물음(선원 · 보급 모자람)이 안 뜨게 채워 둔다.
        _game.Player.SetCrew(_game.Player.MinCrew);
        _game.Player.SetSupply(SupplyKind.Water, 60);
        _game.Player.SetSupply(SupplyKind.Food, 60);
        bool sea = by is "sea" or "calm";
        if (by == "sea") _game.Player.SetMate(0, "롯꼬·아렘켈");   // 항구 귀띔(「마을정보」)은 부관이 있어야 한다
        if (SailGoals(goal) is not [var route, ..]) { log($"도시 {goal} 로 가는 길 후보가 없다"); return; }
        if (!sea)
        {
            _game.Player.MoorAt(city);
            if (!_host.Land(city)) { log($"도시 {city} 쪽 육지에 내리지 못했다"); return; }
        }
        // 대사 창의 고리 안에서 돈다 — 대사가 뜰 틈을 두고 출항한다.
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            log($"대사가 떠 있다 — {MapState()} · 창 {Windows()} · 도시 창 {string.Join(",", _cityView?.OwnedWindows.OfType<Window>().Select(w => w.GetType().Name) ?? [])}");
            _sailTo = goal;
            _sailSpot = null;
            _sailGoal = route;
            log($"출항 {_cityView?.SailNow()} — {MapState()}");
        };
        timer.Start();
        var date = _game.Player.Date;
        EnterCity(city);
        log($"도시에 드는 일이 끝났다 — {MapState()}");
        var after = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        after.Tick += (_, _) =>
        {
            after.Stop();
            log($"3초 뒤 — {MapState()} · 창 {Windows()} · 날 {(_game.Player.Date - date).Days}");
        };
        after.Start();
    }

    /// <summary>
    /// 화면 밖 시험(<c>CDS_DIALOG=patrons</c>, 버그 리포트 #48) — 지금 해에 자리에 있는 후원자 앞쪽 <paramref name="meet"/> 명을 만난 것으로
    /// 두고 스폰서 일람을 띄운다. <paramref name="city"/> 가 0 이상이면 그 도시에 들어가 도시 커맨드처럼(주인 = 도시 그림 창),
    /// 아니면 바다 「정보」처럼(주인 = 이 창) 연다. 닫힐 때까지 돌아오지 않는다.
    /// <paramref name="story"/> 명은 그 뒤에서 더 골라 이야기 대본(38 12)처럼 <b>게임 표 이름</b>(가운뎃점)으로 만나 두고,
    /// <paramref name="year"/> 가 0 보다 크면 날짜를 그 해 7월 4일로 옮긴다.
    /// </summary>
    internal string OpenPatronsForTest(int meet, int city, int story = 0, int year = 0)
    {
        if (year > 0) _game.Player.SetDate(new DateTime(year, 7, 4));
        year = _game.Player.Date.Year;
        var seated = new PatronService().LoadPatrons(Path.Combine(AppContext.BaseDirectory, "patrons.json"))
                                        .Where(p => _game.Sponsors?.FindByName(p.Name) is { } row
                                                    ? _game.Sponsors.IsSeated(row, year) : p.IsActive(year)).ToList();
        foreach (var p in seated.Take(meet)) _game.MeetPatron(p.Name);
        var byTable = seated.Skip(meet).Take(story).Select(p => _game.Sponsors?.FindByName(p.Name)?.Name ?? p.Name).ToList();
        foreach (var name in byTable) _game.MeetPatron(name);
        string note = $"{year}년 자리에 있는 후원자 {seated.Count}명 중 {Math.Min(meet, seated.Count)}명을 만난 것으로 뒀다"
                      + (byTable.Count > 0 ? $" · 표 이름으로 {string.Join(", ", byTable)}" : "");
        if (city < 0)
        {
            Info(() => ShowPatrons(this));
            return note + " · 바다에서 열었다";
        }
        EnterCity(city);
        if (_cityView is not { } town) return note + $" · 도시 {city} 에 못 들었다";
        town.ShowPatronsForTest();
        return note + $" · 도시 {city} 에서 열었다";
    }

    /// <summary>
    /// 화면 밖 시험(<c>CDS_DIALOG=overlays:&lt;도시&gt;</c>) — 부하 셋을 앉히고 힌트 여덟을 쥐고 하나를 계약한 채 그 도시에 든다. 오버레이 쪽지 그림을 찍을 때.
    /// </summary>
    internal string OverlaysForTest(int city)
    {
        int slot = 0;
        foreach (var row in (_game.World?.People ?? []).Where(r => !r.Female && r.Name.Length > 0).Skip(5).Take(3))
            _game.Player.SetMate(slot++, row.Name, row.Id);
        int[] hints = [13, 20, 21, 23, 24, 46, 47, 79];
        foreach (int id in hints) _game.Player.GainHint(id);
        _game.Player.Sign(new Contract(hints[^2], "루도비코 스포르차", _game.CityName(city), 1000, _game.Player.Date, 3));
        _game.Player.Contract?.Note(new(16, "시험", "확실히 파리에서 비슷한 소문을 들은 적이 있네.", _game.Player.Date));
        if (city >= 0) EnterCity(city);
        // 들은 이야기가 세이브를 오가도 남는지 — 시험 세이브 폴더에 적었다 읽는다.
        string file = System.IO.Path.Combine(Environment.GetEnvironmentVariable("CDS_SAVEDIR") ?? System.IO.Path.GetTempPath(), "clue-test.json");
        string error = GameSave.Save(_game.Player, path: file);
        if (error.Length > 0) return error;
        return GameSave.Load(file) is { } saved && GameSave.ContractOf(saved) is { } deal ? string.Join(" / ", deal.Clues.Select(c => $"{c.Tavern}:{c.Text}")) : "못 읽었다";
    }

    /// <summary>화면 밖 시험(<c>CDS_DIALOG=bookmark:&lt;도시&gt;[:read|:off]</c>) — 말 · 기능을 다 익힌 채(도시가 -1 이면 시험 세이브 그대로) 도시에 든다.</summary>
    internal void BookMarkForTest(int city, string more)
    {
        if (city < 0)
        {
            StartMap(false);
            // 이어서 하면 도시 창은 한 박자 뒤에 뜬다.
            var wait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            wait.Tick += (_, _) => { wait.Stop(); Testing.OffscreenHarness.Log(_cityView?.BookMarkForTest(false) ?? "도시 창이 없다"); };
            wait.Start();
            return;
        }
        else
        {
            foreach (string tongue in Skill.Languages) _game.Player.SetSkill(tongue, Skill.MaxLevel);
            foreach (string skill in Skill.Names) _game.Player.SetSkill(skill, Skill.MaxLevel);
            EnterCity(city);
        }
        Testing.OffscreenHarness.Log(_cityView?.BookMarkForTest(false) ?? "도시 창이 없다");
        if (more == "read") { _cityView?.BookMarkForTest(true); Testing.OffscreenHarness.Log("다 읽은 뒤 " + _cityView?.BookMarkForTest(false)); }
        if (more == "off") { GameSettings.ShowBookMark = false; Testing.OffscreenHarness.Log("끈 뒤 " + _cityView?.BookMarkForTest(false)); }
    }

    /// <summary>화면 밖 시험(<c>CDS_DIALOG=tavern:&lt;도시&gt;:&lt;힌트&gt;</c>) — 그 힌트로 계약하고 그 도시 술집 주인에게 정보를 듣는다.</summary>
    internal void HearInfoForTest(int city, int hint)
    {
        _game.Player.GainHint(hint);
        _game.Player.Sign(new Contract(hint, "시험", _game.CityName(city), 1000, _game.Player.Date, 3));
        foreach (string tongue in Skill.Languages) _game.Player.SetSkill(tongue, Skill.MaxLevel);   // 말이 안 뭉개지게
        EnterCity(city);
        int gold = _game.Player.Gold;
        _cityView?.HearInfoForTest();
        Testing.OffscreenHarness.Log($"소지금 {gold} → {_game.Player.Gold}");
        int ticks = 0;
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) =>
        {
            Testing.OffscreenHarness.Log($"{++ticks * 2}초 뒤 — 도시 안 {_cityView != null} · 자동 {_host.AutoSailing} · 멈춤 {_host.Paused} · 띠 [{_lastNote}] · 창 {string.Join(",", OwnedWindows.OfType<Window>().Where(w => w.IsVisible).Select(w => w.GetType().Name))}");
            if (ticks >= 4) timer.Stop();
        };
        timer.Start();
    }

    /// <summary>화면 밖 시험 — 시험 폴더의 세이브를 잇는다(없으면 하던 대로).</summary>
    internal void LoadSaveForTest()
    {
        if (System.IO.File.Exists(GameSave.Path)) StartMap(false);
    }

    /// <summary>화면 밖 시험(<c>CDS_DIALOG=loadlist</c>) — 시험 폴더의 세이브로 게임 로드 목록을 띄운다.</summary>
    internal void LoadListForTest()
    {
        Dispatcher.BeginInvoke(() => { foreach (Window w in OwnedWindows) if (w is SaveListDialog or ListPickDialog) (w.Left, w.Top) = (Left + 100, Top + 100); },
                               System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        PickSave(this, GameSave.ManualSaves(), "게임 로드", "적어 둔 기록이 없다.");
    }

    /// <summary>화면 밖 시험(<c>CDS_DIALOG=fleetsave</c>) — 시험 폴더의 세이브를 이어서 함대정보를 띄운다(도시 안이면 도시 쪽 길로).</summary>
    internal void FleetFromSaveForTest()
    {
        StartMap(false);
        Dispatcher.BeginInvoke(() =>
        {
            Testing.OffscreenHarness.Log($"함대좌표 [{CoordLine()}] · 도시 창 {_cityView != null} · 배 자리 {_host.SeaSpot}");
            Dispatcher.BeginInvoke(() => { foreach (var w in Application.Current.Windows.OfType<FleetInfoDialog>()) (w.Left, w.Top) = (Left + 360, Top + 150); },
                                   System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            if (_cityView is { } city) city.ShowFleetForTest();
            else FleetInfoDialog.Show(this, _game.Player, CoordLine(), _game.Items);
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    /// <summary>
    /// 화면 밖 시험(<c>CDS_DIALOG=cityinfo</c>) — 시험 세이브의 도시에서 항구 「마을정보」를 열어 둘째 · 넷째 마을을 듣고,
    /// 적었다 읽어 들은 도시가 남는지 본다. 목록은 뜬 채로 둔다.
    /// </summary>
    internal void CityInfoForTest()
    {
        StartMap(false);
        int heard = 0;
        var hand = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(0.4) };
        hand.Tick += (_, _) =>
        {
            var windows = Application.Current.Windows.OfType<Window>().Where(w => w.IsVisible).ToList();
            if (windows.OfType<ConfirmDialog>().FirstOrDefault() is { } told) { told.Close(); return; }
            if (windows.OfType<MapPointDialog>().FirstOrDefault() is not { } list) return;
            if (heard < 2) { list.PressForTest(heard++ * 2 + 1); return; }
            hand.Stop();
            (list.Left, list.Top) = (Left + 300, Top + 150);
            string file = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(GameSave.Path)!, "heard-test.CDS");
            string error = GameSave.Save(_game.Player, path: file);
            Testing.OffscreenHarness.Log($"들은 도시 [{string.Join(",", _game.Player.HeardCities)}] · 적었다 읽기 {error}[{System.Text.RegularExpressions.Regex.Match(System.IO.File.ReadAllText(file), "\"HeardCities\":[^\\]]*\\]").Value}] · 소지금 {_game.Player.Gold}");
        };
        hand.Start();
        Dispatcher.BeginInvoke(() => (_cityView as ITownScreen)?.ShowPortCityInfo(), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    /// <summary>화면 밖 시험(<c>CDS_DIALOG=questsave</c>) — 시험 폴더의 세이브를 이어서 계약 진행 창을 띄운다.</summary>
    internal void QuestFromSaveForTest()
    {
        StartMap(false);
        if (_game.Player.Contract is { } deal)
            Testing.OffscreenHarness.Log($"계약 힌트 {deal.Hint} · 이름 [{_game.HintName(deal.Hint)}] · 줄 [{Engine.GameInfo.HintLabel(_game, deal.Hint)}]");
        Dispatcher.BeginInvoke(() => QuestByKey(this), System.Windows.Threading.DispatcherPriority.Input);
        if (Environment.GetEnvironmentVariable("CDS_DIALOG") == "questhint")
        {
            int ticks = 0;
            var press = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            press.Tick += (_, _) =>
            {
                if (++ticks == 1) { if (_questWindow?.PressHintsForTest() == false) Testing.OffscreenHarness.Log("누름이 창 끌기로 샌다"); return; }
                press.Stop();
            };
            press.Start();
            // 힌트 일람은 닫힐 때까지 안 돌아오므로 세는 시계를 따로 둔다 — 위 시계는 그동안 멈춘다.
            var count = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            count.Tick += (_, _) =>
            {
                count.Stop();
                foreach (var w in Application.Current.Windows.OfType<Window>().Where(w => w is HintBrowserDialog or ListPickDialog)) (w.Left, w.Top) = (Left + 560, Top + 330);
                Testing.OffscreenHarness.Log($"힌트 일람 {Application.Current.Windows.OfType<HintBrowserDialog>().Count()} · {Application.Current.Windows.OfType<HintBrowserDialog>().FirstOrDefault()?.PickedForTest()} · 옛 목록 {Application.Current.Windows.OfType<ListPickDialog>().Count()}");
            };
            count.Start();
        }
        // 화면 밖이면 가운데 놓기가 빗나간다 — 게임 창 안에 놓는다.
        Dispatcher.BeginInvoke(() => { if (_questWindow is { } w) (w.Left, w.Top) = (Left + 360, Top + 200); }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    /// <summary>화면 밖 시험(<c>CDS_DIALOG=storm</c>, 버그 리포트 #45) — 바다에서 폭풍 장면만 돌린다(대사 창 없이).</summary>
    internal void StormSceneForTest()
    {
        _host.Paused = true;   // 폭풍 자리(CheckSeaEvent)처럼 멈춘 채 — 그래야 해상 곡 맞추기가 끊은 곡을 곧장 되틀지 않는다
        try { PlayEventScene(EventAnimation.Storm); }
        finally { _host.Paused = false; }
    }

    /// <summary>화면 밖 시험(<c>CDS_DIALOG=bugreport</c>) — 왼쪽 위 메뉴로 연 것처럼 버그 리포트 창을 띄운다.</summary>
    internal void OpenBugReportForTest() => MenuItem(ShowBugReport)();

    /// <summary>시험 장치(<c>CDS_DIALOG=livemap</c>)가 도시락 「세계지도」를 누른 것처럼 연다.</summary>
    internal void OpenLiveMapForTest() => ShowLiveMap();

    /// <summary>화면 밖 시험(<c>CDS_DIALOG=cityprice:&lt;도시&gt;</c>) — 매입 정보 「시세」에서 그 도시를 누른 창. 닫힐 때까지 돌아오지 않는다.</summary>
    internal void CityPriceForTest(int city, bool sold = false, int sourcesOf = -1, int buyersOf = -1) => CityPriceDialog.Show(this, _game, city, sold, sourcesOf, buyersOf);

    /// <summary>화면 밖 시험(<c>CDS_DIALOG=citypick</c>) — 매입 정보 「시세」의 도시 고르기 지도. 닫힐 때까지 돌아오지 않는다.</summary>
    internal void CityPickForTest() => ShowCityPrices(this);

    /// <summary>화면 밖 시험(<c>CDS_DIALOG=cargo</c>) — 교역품 둘을 싣고 매입 정보(T) 창을 띄운다. 닫힐 때까지 돌아오지 않는다.</summary>
    internal void CargoForTest()
    {
        GameSettings.CargoPriceRank = true;
        foreach (int kind in (int[])[0, 5])
            _game.Player.LoadCargo(kind, 20, _game.Player.CityId, _game.Goods?.Find(kind)?.Weight ?? 1);
        CargoByKey(this);
    }

    /// <summary>화면 밖 시험(<c>CDS_DIALOG=areapick</c>) — 발견물 자리 고르기 창을 띄운다. 닫힐 때까지 돌아오지 않는다.</summary>
    internal DiscoveryAreaPicker.Area? PickAreaForTest(DiscoveryAreaPicker.Area? start) =>
        (DiscoveryAreaMap() ?? DiscoveryAreaPicker.FromGame(_game)) is { } map ? DiscoveryAreaPicker.Pick(this, map, start) : null;

    /// <summary>
    /// 화면 밖 시험(<c>CDS_NOBLE=&lt;국적&gt;:&lt;작위&gt;:&lt;도시&gt;</c>) — 그 국적 · 작위(단계도 같게)에 공적 1만(투자)을 주고,
    /// 그 도시 술집(4) · 왕궁(2)에 들 때 작위 대본이 열리는지와 조건 줄 값을 적는다.
    /// </summary>
    internal string NobleProbeForTest(int nation, int rank, int city)
    {
        var p = _game.Player;
        p.Nation = nation;
        p.SetNobleRank(rank);
        p.SetStoryStep(Engine.Town.Nobility.BookName, rank);
        p.RestoreInvestments(new Dictionary<int, long> { [city] = 10_000_000 });
        EnterCity(city);
        var lines = new List<string> { $"켜짐 {Engine.Town.Nobility.Enabled} · 도시 {p.CityId} · 공적 {Engine.Town.Nobility.MeritOf(_game)} · 본국 수도 {Engine.Town.Nobility.InHomeCapital(_game)} · 도시 안 {_cityView != null}" };
        foreach (int b in new[] { 4, 2 })
        {
            var ev = Engine.Disev.DisevEvent.EnterBuilding(city, b);
            lines.Add($"건물 {b}: 열리는 파트 {StoryLog.NextPart(p, _game, ev, Engine.Town.Nobility.BookName)?.ToString() ?? "없음"}");
            if (Engine.Disev.DisevRunner.Inspect(_game, Engine.Town.Nobility.BookName, rank, b) is { } slots)
                foreach (var s in slots) lines.Add("  " + s.Passes + " : " + string.Join(" / ", s.Checks.Select(c => $"{c.Text}={c.Value}")));
        }
        return string.Join("\n", lines);
    }

    /// <summary>화면 밖 시험(<c>CDS_HOSTILE=all</c>) — 항구를 가진 모든 나라를 적대로 둔다.</summary>
    internal string HostileAllForTest()
    {
        var all = Engine.Town.Piracy.PortNations(_game.CityRows);
        foreach (int n in all) _game.Player.SetHostility(n, 2);
        return $"적대로 둔 나라 {all.Count}곳";
    }

    /// <summary>화면 밖 시험(<c>CDS_PIRATE=1</c>) — 묻지 않고 해적 공화국에 가담한다.</summary>
    internal string JoinPiratesForTest()
    {
        int wanted = Engine.Town.Piracy.Join(_game.Player, _game.Sponsors, _game.CityRows);
        int open = Engine.Town.Piracy.PortNations(_game.CityRows).Count(n => Standoff.EntryOf(_game.Player, _game.Nations, n) <= 0);
        return $"해적 가담 — 국적 {_game.Player.Nation}({_game.Player.NationName}) · 모항 {_game.Player.HomePort} · 수배 {wanted}명 · 추격 {_game.Player.Pursuers.Count()}명 · 드나들 수 있는 나라 {open}곳";
    }

    /// <summary>화면 밖 시험(<c>CDS_FOUND</c>) — 그 이름의 발견물들을 찾은 것으로 적고 지도를 다시 짓는다. 찾은 이름들을 돌려준다.</summary>
    internal List<string> DiscoverForTest(IEnumerable<string> names)
    {
        var want = names.Select(n => n.Trim()).Where(n => n.Length > 0).ToHashSet();
        var got = new List<string>();
        foreach (var row in _game.Discoveries?.Table.Discoveries ?? [])
            if (want.Contains(row.Name) && _game.Player.Discover(row.Id)) got.Add($"{row.Name}({row.Id})");
        HideCities();
        return got;
    }

    /// <summary>화면 밖 시험(<c>CDS_TITLE</c>) — 타이틀에서 글쇠 하나를 누른 것처럼 한다(위아래 · 엔터). 타이틀이 아니면 false.</summary>
    internal bool TitleKeyForTest(Key key) =>
        ReferenceEquals(_screen.Content, _titleRoot) && TitleKey(key);

    /// <summary>화면 밖 시험 — 지금 화면이 타이틀인지 지도인지와 제독 · 도시 · 날짜를 한 줄로.</summary>
    internal string ScreenStateForTest() =>
        (ReferenceEquals(_screen.Content, _titleRoot) ? "타이틀" : ReferenceEquals(_screen.Content, _mapRoot) ? "지도" : "그 밖")
        + $" · 제독 {_game.Player.Name} · 도시 {_game.Player.CityId} · {_game.Player.Date:yyyy-MM-dd} · 멈춤 {_host.Paused} · 묻는 중 {_asking}";

    /// <summary>
    /// 화면 밖 시험(<c>CDS_DIALOG=trade</c>) — 그 도시 교역소 매매 창을 짐 몇 가지를 실은 채 띄운다(도시 화면은 안 거친다).
    /// </summary>
    /// <returns>띄웠으면 빈 글, 아니면 까닭. 창은 닫힐 때까지 돌아오지 않는다.</returns>
    internal string OpenTradeForTest(int city)
    {
        if (_game.Trade is not { } trade || _game.Goods is not { } goods) return "교역소 표 · 교역품 표를 못 읽었다";
        var post = new Engine.Market.TradePost(trade, goods, _game.Rates, _game.CityRows, _game.Nations, _game.Discoveries?.Table);
        string name = _game.CityTable.Find(city)?.Name ?? $"도시 {city}";
        _game.Player.EnterCity(city, name);
        _game.Player.SetGold(100_000);
        // 멀리서 실어 온 짐 — 원산지 이름이 길어 셋째 줄이 넘치는 것을 본다.
        // 산 값 — 첫째는 한 번, 둘째는 두 번 사서 가중 평균(40개 100닢 + 20개 130닢 → 110닢), 셋째는 모름(옛 세이브 꼴).
        foreach (var (kind, origin, n, cost) in new[] { (0, 30, 40, 123), (5, 70, 40, 100), (5, 70, 20, 130), (12, 100, 40, Player.UnknownCost) })
            if (goods.Find(kind) is { } g) _game.Player.LoadCargo(kind, n, origin, g.Weight, post.FreshShelfOf(kind), cost);
        TradePostDialog.Show(this, _game, post, city, name, _game.CityRows?.CultureOf(city) ?? 0);
        return "";
    }

    /// <summary>
    /// 화면 밖 시험(<c>CDS_DIALOG=minigame</c>, 버그 리포트 #49) — 미니 게임(<c>fish</c> 낚시 · <c>cube</c> 화살표 입방체)을 띄운다.
    /// <paramref name="city"/> 가 0 이상이면 그 도시에 들어가 도시 그림 창을 주인으로 연다. 닫힐 때까지 돌아오지 않는다.
    /// </summary>
    internal string PlayMinigameForTest(string which, int city)
    {
        if (city >= 0) EnterCity(city);
        Window owner = _cityView is { IsVisible: true } town ? town : this;
        return which switch
        {
            "fish" => $"낚시 — 대어 {FishingGameDialog.Play(owner, _game.Random)}",
            "cube" => $"입방체 — 나감 {CubePuzzleDialog.Play(owner, _game.Player, _game.Random, _game.Sfx)}",
            _ => $"[{which}] 은 모르는 미니 게임이다",
        };
    }

    /// <summary>화면 밖 시험 — 그 도시 도서관 서가(열람)를 띄운다. 닫힐 때까지 돌아오지 않는다.</summary>
    internal string OpenLibraryForTest(int city)
    {
        if (_game.Buildings is not { } buildings || _game.Books == null) return "건물 표 · 책 표를 못 읽었다";
        string name = _game.CityTable.Find(city)?.Name ?? $"도시 {city}";
        _game.Player.EnterCity(city, name);
        new LibraryMenu(this, _game, city, name, _game.CityRows?.CultureOf(city) ?? 0, buildings).Read(this, Say);
        return "";
    }

    private async void OnLoaded(object? sender, RoutedEventArgs e)
    {
        // <b>작업표시줄 단추를 하나로 둔다.</b> 개발도구에서 띄운 것이면 이 창까지
        // 단추를 갖는데, 대화 창을 여닫을 때마다 활성 창이 두 단추 사이를 오가는 것이
        // 눈에 보인다 — WPF 의 ShowDialog 가 앱의 창을 다 잠갔다 푸는 통에 활성 창이
        // 잠깐 주인 쪽으로 넘어가기 때문이다. 주인이 없으면(게임 전용 exe) 제 단추를
        // 갖는다.
        // 화면 밖 시험(CDS_OFFSCREEN)은 작업 표시줄 단추도 안 낸다.
        ShowInTaskbar = Owner == null && !OffscreenTest.Enabled;

        // 시험 판은 CDS_GAMEDIR(없으면 사용자 설정을 읽기만 해서) 게임 폴더를 찾는다 — CDS_SAVEDIR 의 빈 설정에는 자리가 없다.
        var dir = OffscreenTest.GameDir ?? Path.GetDirectoryName(AppSettings.LastSaveFilePath);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            dir = AppContext.BaseDirectory;

        _game.SetDirectory(dir);

        // 타이틀 화면은 생성자에서 지었는데, 그때는 게임 폴더를 몰라 원본 조각도 글꼴도
        // 없었다(민색 상자로 물러선 채였다). 이제 알았으니 다시 짓는다.
        LoadSprites();
        if (_titleRoot != null && ReferenceEquals(_screen.Content, _titleRoot))
        {
            // 묶음은 BuildTitleScreen 이 새로 잡는다 — 새 줄에 초점이 다시 간다.
            _titleRoot = BuildTitleScreen();
            _screen.Content = _titleRoot;
        }

        // 켜면 로고와 오프닝 동영상을 튼 뒤 메인메뉴로 간다(0x00410AE3 · 0x00410B22). 누르면 건너뛴다.
        // 모드 창에서 끄면 둘 다 건너뛰고 곧장 메인메뉴다.
        if (GameSettings.PlayOpeningMovie && !OffscreenTest.Isolated)
        {
            MoviePlayer.Play(this, MovieFiles.Resolve(dir, MovieFiles.LogoStem));
            MoviePlayer.Play(this, MovieFiles.Resolve(dir, MovieFiles.OpeningStem));
        }

        // 시험 판은 묻지도 받지도 않는다 — 사람을 기다리고 바깥으로 나가는 것이다.
        if (!OffscreenTest.Isolated && !BgmPlayer.IsAvailable(dir))
        {
            var result = MessageBox.Show(
                "배경음악 파일이 없습니다.\n릴리즈에서 BGM을 다운로드할까요?",
                "BGM 다운로드",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (result == MessageBoxResult.Yes)
            {
                _status.Text = "BGM 다운로드 중...";
                Say("BGM 다운로드 중...");
                var download = await BgmAssetDownloader.DownloadAsync();
                if (!download.Success)
                {
                    Say($"BGM 다운로드 실패: {download.Error}");
                    // 배경음악만 안 나올 뿐 게임은 그대로 된다 — 겁주는 오류 창 대신 그렇게 알린다.
                    MessageBox.Show("배경음악을 받지 못했습니다. 배경음악 없이 게임은 그대로 할 수 있습니다.\n"
                                    + "(인터넷 연결이나 보안 프로그램이 GitHub 접속을 막고 있을 수 있습니다.)\n\n" + download.Error,
                                    "BGM 다운로드", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                else
                {
                    Say("BGM 다운로드 완료");
                }
            }
        }

        // 빠진 원본 동영상(MP4)을 릴리즈에서 뒤에서 하나씩 받는다 — 갈아 끼운 것은 건너뛴다.
        if (!OffscreenTest.Isolated) MovieAssetDownloader.StartBackground();

        _game.Bgm.Enabled = GameSettings.BgmEnabled;   // 설정 창에서 꺼 뒀으면 조용히 시작한다
        _game.Bgm.Play(BgmPlayer.TitleTrack);   // 메뉴 화면에서는 bgm/Track23.mp3
        if (_game.Bgm.LastError.Length > 0)
        {
            _status.Text = _game.Bgm.LastError;
            System.Diagnostics.Debug.WriteLine($"[WorldMap] BGM — {_game.Bgm.LastError}");
        }
    }
}

/// <summary>상태 줄만 이따금 갱신하려고 쓰는 간단한 타이머.</summary>
internal sealed class DispatcherTimerLite
{
    private readonly System.Windows.Threading.DispatcherTimer _t;

    public DispatcherTimerLite(TimeSpan interval, Action tick)
    {
        _t = new System.Windows.Threading.DispatcherTimer { Interval = interval };
        _t.Tick += (_, _) => tick();
    }

    public void Start() => _t.Start();
    public void Stop() => _t.Stop();
}
