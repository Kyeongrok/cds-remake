using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CdsHelper.Game.Local.Helpers;
using CdsHelper.Game.Local.Settings;
using CdsHelper.Support.Local.Models;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 지나온 뱃길 — 이번 게임 실행 동안 내 배가 지난 자리(칸). 세계지도 창이 선으로 긋는다.
/// </summary>
/// <remarks>
/// 창을 닫아도 남도록 지도 창의 상태 시계(<see cref="WorldMapWindow"/>)가 적는다. 크게 뛴 자리(배 놓기 · 로드 · 날짜변경선)에서는
/// 선을 끊어 새 토막을 연다 — 이어 그으면 지도를 가로지르는 줄이 생긴다.
/// </remarks>
internal static class ShipTrail
{
    /// <summary>한 칸 넘게 옮겨야 새 점을 적는다.</summary>
    private const double MinStep = 1;

    /// <summary>이보다 멀리 뛰면 선을 끊는다(칸). 배는 한 번에 한두 칸밖에 못 간다.</summary>
    private const double JumpCells = 30;

    /// <summary>토막이 너무 길어지면 앞을 걷어 낸다 — 몇 시간을 돌려도 가볍게.</summary>
    private const int MaxPoints = 200_000;

    private static readonly List<List<Point>> _segments = [];
    private static int _count;

    /// <summary>바뀔 때마다 오른다 — 창이 선을 다시 그을 때를 안다.</summary>
    public static int Version { get; private set; }

    public static IReadOnlyList<List<Point>> Segments => _segments;

    public static void Note(double x, double y)
    {
        var at = new Point(x, y);
        if (_segments.Count > 0 && _segments[^1] is { Count: > 0 } last)
        {
            var prev = last[^1];
            double dx = at.X - prev.X, dy = at.Y - prev.Y;
            double d = Math.Sqrt(dx * dx + dy * dy);
            if (d < MinStep) return;
            if (d > JumpCells) _segments.Add([at]);
            else last.Add(at);
        }
        else _segments.Add([at]);

        if (++_count > MaxPoints && _segments.Count > 0)
        {
            _count -= _segments[0].Count;
            _segments.RemoveAt(0);
        }
        Version++;
    }

    public static void Clear()
    {
        _segments.Clear();
        _count = 0;
        Version++;
    }
}

/// <summary>
/// 세계지도 — 게임 옆에 띄워 두는 <b>모달이 아닌</b> 보조 지도. 내 배를 실시간으로 따라가고, 지나온 뱃길과 마우스를 올린 칸을 보인다.
/// </summary>
/// <remarks>
/// <b>원본에는 없는 창이다.</b> 도구 앱의 세계지도(「좌표 추적」)는 원본 CDS_95 만 따라가 리메이크와 맞지 않아(버그 리포트 #30)
/// 그 기능만 게임 안 도시락으로 옮겼다. 바탕은 둘 가운데 고른다.
/// <code>
///   게임 지도  화면 지도와 같은 타일 그림(<see cref="Rendering.WorldMapHost.GameTiles"/>) — 키우면 타일을 더 곱게 다시 짓는다
///   양피지     발견물 지도와 같은 그림(<see cref="Rendering.WorldMapHost.Chart"/>, 다 밝힌 것)
/// </code>
/// 자리는 모두 <b>칸</b>(가로 2500 · 세로 1250)이다. 떠 있는 동안 게임은 안 멈춘다 — <see cref="Tick"/> 이 0.5초마다 배 자리를 읽는다.
/// 발견물은 양피지에서는 발견물 지도 설정을, 게임 지도에서는 이 창의 「발견물」 단추(기본 끔)를 따른다.
///
/// <b>고르기 모드</b>(<see cref="PickArea"/>)로도 띄운다 — 사람이 지어 넣는 발견물(<see cref="UserDiscoveryDialog"/>)의 자리를
/// 같은 지도에서 왼쪽 단추로 끌어 잡는다. 그때는 모달이고, 옮기기는 오른쪽 단추로 끌기 · 화살표 글쇠이며, 다른 발견물 자리를
/// 파란 네모로 깔고, 따라가기 · 뱃길은 쓰지 않는다.
/// </remarks>
public sealed class LiveMapWindow : Window
{
    /// <summary>고르기 모드에서 받는 것 — 처음 범위와 깔아 둘 다른 발견물 자리.</summary>
    internal sealed record PickSetup(DiscoveryAreaPicker.Area? Start,
                                     IReadOnlyList<(int X1, int Y1, int X2, int Y2, string Name)> Others);

    /// <summary>창이 지도에서 읽어 오는 것들 — 지도 창이 채운다.</summary>
    internal sealed record Source(
        Func<(double X, double Y)?> Ship,
        Func<int> MapVersion,
        Func<int, int, int, int, int, uint[]?> Tiles,
        Func<(uint[] Pixels, int Width, int Height)?> Parchment,
        Func<int, int, bool?> IsLand,
        Func<IReadOnlyList<(string Name, double X, double Y, bool Library)>> Cities,
        Func<IReadOnlyList<(string Name, double X, double Y, bool Found)>> Spots,
        Func<double, double, string>? SailToCity = null,
        Action<Window, double, double>? CityClick = null,
        Action<Window, double, double>? CityPrices = null,
        Func<double, double, string>? SailToSpot = null,
        Func<(IReadOnlyList<(double X, double Y)> Route, int Index)?>? PlannedRoute = null,
        Action<Window, double, double>? CityLibrary = null,
        Func<double, double, (string[] Sponsors, string[] Barmaids, bool Market)>? CityPeople = null,
        Func<int>? PeopleVersion = null);

    // CityLibrary — 도서관이 있는 도시 오른쪽 단추 메뉴의 「도서관」(요청, 모드 「도서관 책 보기」를 켰을 때만 보인다).
    // 그 도시 도서관의 책과 실린 힌트를 늘어놓는 창을 띄운다.

    // PlannedRoute — 자동항해 중이면 가고 있는 항로와 다음 꺾는 점 번호(요청). 남은 길을 지나온 뱃길과 다른 색으로 긋는다.

    // SailToSpot — 지도 빈 곳을 오른쪽 단추로 눌러 「여기로 자동이동」을 고르면 그 칸으로 자동항해를 건다(요청).
    // 받는 것은 칸 자리, 돌려주는 것은 못 걸었을 때의 까닭(걸렸으면 빈 글).

    // CityPrices — 도시 오른쪽 단추 메뉴의 「시세」(요청). 그 도시의 시세 · 판매 물품 창을 띄운다.

    // CityClick — 도시 고르기로 띄운 창(ShowCityPick)에서 도시 점 · 이름을 왼쪽 단추로 누르면 부른다(지도 창, 도시 칸 자리).
    // 매입 정보의 「시세」가 그 도시에서 비싸게 팔리는 교역품을 띄우는 데 쓴다.

    // SailToCity — 도시 점 · 이름을 오른쪽 단추로 눌러 「자동이동」을 고르면 그 자리 도시로 네비게이션처럼 자동이동을 건다(요청).
    // 받는 것은 도시 칸 자리, 돌려주는 것은 알릴 말(빈 글이면 말 없음). 고르기 모드 · 지도 창 밖에서 연 것은 null 이다.

    /// <summary>휠로 오갈 배율 — 칸 하나가 화면 몇 점인지.</summary>
    private static readonly double[] Zooms = [0.25, 0.35, 0.5, 0.75, 1, 1.5, 2, 3, 4, 6, 8, 12, 16];

    private const int ZoomStart = 6;

    /// <summary>이 배율부터 화면에 보이는 자리만 타일을 곱게 다시 짓는다(게임 지도).</summary>
    private const double DetailFrom = 1.5;

    /// <summary>이 배율부터 이름표를 단다.</summary>
    private const double LabelFrom = 2;

    private const int WorldW = 2500, WorldH = 1250;

    private static readonly Brush Found = Frozen(Color.FromRgb(0xE0, 0x30, 0x20));
    private static readonly Brush Yet = Frozen(Color.FromRgb(0x60, 0x60, 0x60));
    /// <summary>못 찾은 발견물의 이름 글자 — 점 색(<see cref="Yet"/>)은 검은 그늘 위에서 안 읽혀 밝게 쓴다.</summary>
    private static readonly Brush YetText = Frozen(Color.FromRgb(0xD0, 0xD0, 0xD0));
    private static readonly Brush Mine = Frozen(Color.FromRgb(0x20, 0x60, 0xFF));
    private static readonly Brush CityInk = Frozen(Color.FromRgb(0xF0, 0x90, 0x10));
    private static readonly Brush TrailInk = Frozen(Color.FromArgb(0xE0, 0xFF, 0xE0, 0x40));
    /// <summary>자동항해로 갈 길 — 지나온 뱃길(노랑)과 갈리게 하늘색 점선.</summary>
    private static readonly Brush PlanInk = Frozen(Color.FromArgb(0xE8, 0x40, 0xE0, 0xFF));
    private static readonly Brush Shade = Frozen(Color.FromArgb(0xA0, 0, 0, 0));
    private static readonly Brush AreaInk = Frozen(Color.FromRgb(0x60, 0x90, 0xFF));
    private static readonly Brush AreaFill = Frozen(Color.FromArgb(0x38, 0x20, 0x50, 0xFF));
    private static readonly Brush PickInk = Frozen(Color.FromRgb(0xFF, 0x30, 0x30));
    private static readonly Brush PickFill = Frozen(Color.FromArgb(0x50, 0xFF, 0x30, 0x30));

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>떠 있는 창 — 하나만 띄운다.</summary>
    private static LiveMapWindow? _open;

    private readonly Source _src;
    private readonly Canvas _world = new() { Width = WorldW, Height = WorldH };
    private readonly Image _base = new() { Width = WorldW, Height = WorldH };
    private readonly Image _detail = new() { Visibility = Visibility.Collapsed };
    private readonly System.Windows.Shapes.Path _trail = new() { Stroke = TrailInk, IsHitTestVisible = false };
    private readonly System.Windows.Shapes.Path _plan = new() { Stroke = PlanInk, IsHitTestVisible = false };
    private string _planKey = "";
    private readonly Canvas _cityLayer = new();
    private readonly Canvas _spotLayer = new();
    private readonly Canvas _yetLayer = new();
    private readonly System.Windows.Shapes.Ellipse _ship = new()
    {
        Fill = Mine, Stroke = Brushes.White, IsHitTestVisible = false, Visibility = Visibility.Collapsed,
    };
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly TranslateTransform _shift = new(0, 0);
    private readonly Border _viewport;
    private readonly TextBlock _hover, _status;
    private readonly TextBlock _hint = new()
    {
        Foreground = GameUi.Text, FontSize = 12, Margin = new Thickness(6, 1, 6, 4),
        TextTrimming = TextTrimming.CharacterEllipsis,
    };
    private readonly DispatcherTimer _timer;

    /// <summary>표식 — 화면에서 늘 같은 크기로 보이게 배율마다 다시 놓는다.</summary>
    /// <remarks>Badge: 점 위에 얹는 글자 — 도서관이 있는 도시는 「도」(요청). 없으면 null.</remarks>
    private readonly List<(System.Windows.Shapes.Ellipse Dot, TextBlock? Tag, double X, double Y, double Size, TextBlock? Badge)> _pins = [];

    /// <summary>
    /// 도시 점 위의 작은 원 — 「스」(지금 앉아 있는 후원자) · 「여」(지금 술집에 나와 있는 여급) · 「시」(시장)(요청).
    /// 있는 것만 왼쪽부터 나란히 세우고 줄 가운데를 도시 점에 맞춘다 — Slot 은 몇째, Count 는 그 도시에 선 원 수다.
    /// CitySize 는 아래 도시 점의 크기(화면 점)다.
    /// </summary>
    private readonly List<(System.Windows.Shapes.Ellipse Dot, TextBlock Text, double X, double Y, int Slot, int Count, double CitySize)> _people = [];

    private Border _baseButton = null!;
    private CheckBox _spotsButton = null!, _yetButton = null!, _cityButton = null!, _followButton = null!;

    /// <summary>「칸 정보 켜기 · 끄기」 — 고르기 모드에는 없다(그때는 칸 정보 줄을 늘 띄운다).</summary>
    private CheckBox? _hoverButton;

    private int _zoom = ZoomStart;
    private double _vx, _vy;               // 보이는 자리의 왼쪽 위(칸)
    private bool _dragging;
    private Point _grab;
    private double _grabVx, _grabVy;
    private (double X, double Y)? _shipAt;
    private int _trailVersion = -1, _mapVersion = -1;
    private string _marksKey = "";
    private bool _parchmentShown;
    private (int X0, int Y0, int Cols, int Rows, int Scale)? _detailFor;
    private bool _detailQueued;

    /// <summary>바탕을 지금 양피지로 그렸는지 — 게임 지도를 못 지으면(타일이 없으면) 양피지로 갈음한다.</summary>
    private bool _parchmentActual;

    // ── 고르기 모드 ──
    private readonly PickSetup? _pick;
    private readonly Canvas _areaLayer = new();
    private readonly System.Windows.Shapes.Rectangle _pickBox = new()
    {
        Stroke = PickInk, Fill = PickFill, IsHitTestVisible = false, Visibility = Visibility.Collapsed,
    };
    private readonly List<(System.Windows.Shapes.Rectangle Box, TextBlock Tag, int X1, int Y1)> _areas = [];
    private (int X, int Y)? _pickFrom;
    private DiscoveryAreaPicker.Area? _picked;
    private bool _pickLand;
    private Border? _landButton;
    private CheckBox? _areasButton;

    private bool Picking => _pick != null;

    /// <summary>도시 고르기로 띄웠는지(<see cref="ShowCityPick"/>) — 도시를 늘 보이고, 누르면 <see cref="Source.CityClick"/>.</summary>
    private bool CityPicking => _src.CityClick != null;

    /// <summary>마커를 깜빡일 도시 자리(<see cref="ShowBlinking"/>). 없으면 null.</summary>
    private (double X, double Y)? _blink;
    private bool _blinkOn = true;

    /// <summary>따라가기 — 고르기 모드 · 도시를 깜빡여 보일 때는 늘 끈다.</summary>
    private bool Follow => !Picking && _blink == null && GameSettings.LiveMapFollow;

    private double Z => Zooms[_zoom];
    private double ViewW => Math.Max(1, _viewport.ActualWidth - 2);
    private double ViewH => Math.Max(1, _viewport.ActualHeight - 2);

    private LiveMapWindow(Source src, PickSetup? pick = null)
    {
        _src = src;
        _pick = pick;
        Title = Lang.T(pick != null ? "발견물 자리 고르기" : src.CityClick != null ? "시세 — 도시 고르기" : "세계지도");
        Width = pick != null ? 1200 : 900;
        Height = pick != null ? 800 : 620;
        MinWidth = 420;
        MinHeight = 300;
        ResizeMode = ResizeMode.CanResize;
        // 윈도 제목 줄 대신 모드 창과 같은 게임 제목 줄을 단다 — 윈도 띠는 게임 창들 사이에서 혼자 튀었다.
        // 크기는 그대로 바꿀 수 있게 테두리만 WindowChrome 으로 살린다.
        WindowStyle = WindowStyle.None;
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false,
        });
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = GameUi.Back;

        RenderOptions.SetBitmapScalingMode(_detail, BitmapScalingMode.NearestNeighbor);
        _world.Children.Add(_base);
        _world.Children.Add(_detail);
        _world.Children.Add(_trail);
        _world.Children.Add(_plan);
        _world.Children.Add(_areaLayer);
        _world.Children.Add(_cityLayer);
        _world.Children.Add(_spotLayer);
        _spotLayer.Children.Add(_yetLayer);
        _world.Children.Add(_pickBox);
        _world.Children.Add(_ship);

        var moves = new TransformGroup();
        moves.Children.Add(_shift);
        moves.Children.Add(_scale);
        _world.RenderTransform = moves;

        _viewport = new Border
        {
            BorderBrush = GameUi.Edge,
            BorderThickness = new Thickness(1),
            Background = Brushes.Black,
            ClipToBounds = true,
            Child = new Canvas { Children = { _world } },
            Cursor = Cursors.SizeAll,
            Focusable = true,
            FocusVisualStyle = null,
        };
        _viewport.SizeChanged += (_, _) => Apply();
        _viewport.MouseWheel += (_, e) => ZoomAt(e.Delta > 0 ? 1 : -1, e.GetPosition(_viewport));
        // 끌어서 옮기기 — 보통은 왼쪽 단추, 고르기 모드에서는 왼쪽이 범위 잡기라 오른쪽 단추다.
        void BeginPan(MouseButtonEventArgs e)
        {
            Keyboard.Focus(_viewport);
            _dragging = true;
            _grab = e.GetPosition(_viewport);
            _grabVx = _vx;
            _grabVy = _vy;
            _viewport.CaptureMouse();
            e.Handled = true;
        }
        void EndPan()
        {
            if (!_dragging) return;
            _dragging = false;
            _viewport.ReleaseMouseCapture();
        }
        _viewport.MouseLeftButtonDown += (_, e) =>
        {
            if (!Picking) { BeginPan(e); return; }
            Keyboard.Focus(_viewport);
            _pickFrom = CellUnder(e.GetPosition(_viewport));
            _viewport.CaptureMouse();
            DrawPick(_pickFrom.Value, _pickFrom.Value);
            e.Handled = true;
        };
        _viewport.MouseRightButtonDown += (_, e) => { if (Picking) BeginPan(e); };
        _viewport.MouseMove += (_, e) =>
        {
            var now = e.GetPosition(_viewport);
            if (_dragging)
            {
                // 손으로 옮기면 따라가기를 끈다 — 다음 0.5초에 배 쪽으로 도로 끌려가면 둘러볼 수가 없다.
                if (Follow && (Math.Abs(now.X - _grab.X) > 3 || Math.Abs(now.Y - _grab.Y) > 3))
                    SetFollow(false);
                _vx = _grabVx - (now.X - _grab.X) / Z;
                _vy = _grabVy - (now.Y - _grab.Y) / Z;
                Apply();
            }
            else if (_pickFrom is { } from && e.LeftButton == MouseButtonState.Pressed)
                DrawPick(from, CellUnder(now));
            ShowHover(_vx + now.X / Z, _vy + now.Y / Z);
        };
        _viewport.MouseLeave += (_, _) => _hover.Text = Lang.T("지도 위에 마우스를 올리면 그 칸을 알려 줍니다");
        _viewport.MouseLeftButtonUp += (_, e) =>
        {
            if (!Picking) { EndPan(); return; }
            if (_pickFrom is not { } from) return;
            _pickFrom = null;
            _viewport.ReleaseMouseCapture();
            DrawPick(from, CellUnder(e.GetPosition(_viewport)));
            // 육지인지는 고른 칸 가운데 육지가 바다보다 많은지로 먼저 정한다 — 단추로 바꿀 수 있다.
            if (_picked is { } a) SetPickLand(MostlyLand(a));
            e.Handled = true;
        };
        _viewport.MouseRightButtonUp += (_, e) =>
        {
            if (Picking) { EndPan(); e.Handled = true; return; }
            // 빈 곳 오른쪽 단추 — 「여기로 자동이동」(요청). 도시 점 · 이름표는 제 메뉴가 있어 거기서 뜬다.
            if (_src.SailToSpot is not { } spot || e.Handled) return;
            // 도시 점 · 이름표 위면 그 메뉴(자동이동 · 시세)에 맡긴다 — 여기서 삼키면 그 메뉴가 안 뜬다.
            if (e.OriginalSource is FrameworkElement { Parent: var parent } && ReferenceEquals(parent, _cityLayer)) return;
            var (cx, cy) = CellUnder(e.GetPosition(_viewport));
            // 도시 메뉴와 같은 원본 스타일 단추 창으로 낸다(요청).
            e.Handled = true;
            GameUi.ContextMenuAt(this, e.GetPosition(this),
            [
                (Lang.T("여기로 자동이동"), () =>
                {
                    string said = spot(cx + 0.5, cy + 0.5);
                    if (said.Length > 0) NoticeDialog.Show(this, said);
                    else { var owner = Owner; Close(); owner?.Activate(); }
                }),
                (Lang.T("취소"), () => { }),
            ]);
        };

        // 위 단추 줄 — 바탕 · 표식 켜고 끄기 · 따라가기 · 내 위치로 · 경로 지우기.
        var bar = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
        _baseButton = Button("", () =>
        {
            GameSettings.LiveMapParchment = !GameSettings.LiveMapParchment;
            _mapVersion = -1;
            _marksKey = "";
            Tick();
        }, 150);
        bar.Children.Add(_baseButton);
        _spotsButton = Check("발견물", on =>
        {
            if (GameSettings.LiveMapParchment) GameSettings.DiscoveryMapSpots = on;
            else GameSettings.LiveMapSpots = on;
            Refresh();
        });
        bar.Children.Add(_spotsButton);
        _yetButton = Check("못 찾은 것", on => { GameSettings.DiscoveryMapYet = on; Refresh(); });
        bar.Children.Add(_yetButton);
        _cityButton = Check("도시", on => { GameSettings.DiscoveryMapCities = on; Refresh(); });
        // 도시 고르기에서는 도시를 늘 보이니 켜고 끄는 단추가 없다.
        if (src.CityClick == null) bar.Children.Add(_cityButton);
        _followButton = Check("따라가기", SetFollow);
        if (pick == null)
        {
            bar.Children.Add(_followButton);
            _hoverButton = Check("칸 정보", on => { GameSettings.LiveMapHover = on; RefreshButtons(); });
            bar.Children.Add(_hoverButton);
            bar.Children.Add(IconButton(LocateGlyph, "내 위치로", ToShip));
            bar.Children.Add(IconButton(EraseGlyph, "경로 지우기", () => { ShipTrail.Clear(); Tick(); }));
        }
        else
        {
            // 고르기 모드 — 표식 단추 대신 다른 발견물 자리 · 육지/바다 · 고르기/그만두기.
            _spotsButton.Visibility = _yetButton.Visibility = Visibility.Collapsed;
            _areasButton = Check("다른 발견물", on => { _areaLayer.Visibility = on ? Visibility.Visible : Visibility.Collapsed; RefreshButtons(); });
            bar.Children.Add(_areasButton);
            if (src.Ship() != null) bar.Children.Add(IconButton(LocateGlyph, "내 위치로", ToShip));
            _landButton = Button("", () => SetPickLand(!_pickLand), 110);
            bar.Children.Add(_landButton);
            bar.Children.Add(Button("이 자리로", ConfirmPick, 100));
            bar.Children.Add(Button("그만두기", () => DialogResult = false, 100));
        }

        _hover = new TextBlock
        {
            Foreground = GameUi.Text, FontSize = 14, Margin = new Thickness(6, 3, 6, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Text = Lang.T("지도 위에 마우스를 올리면 그 칸을 알려 줍니다"),
        };
        _status = new TextBlock
        {
            Foreground = GameUi.Text, FontSize = 12, Margin = new Thickness(6, 1, 6, 4),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        var root = new DockPanel { LastChildFill = true, Margin = new Thickness(2) };
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        // 해역 탭 — 누르면 그 바다가 화면에 꽉 차게 옮기고 키운다(요청).
        var regions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) };
        foreach (var (name, x1, y1, x2, y2) in Regions)
            regions.Children.Add(Button(name, () => ShowRegion(x1, y1, x2, y2), 96));
        DockPanel.SetDock(regions, Dock.Top);
        root.Children.Add(regions);
        var foot = new StackPanel();
        foot.Children.Add(_hover);
        foot.Children.Add(_status);
        if (pick != null) foot.Children.Add(_hint);
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(foot);
        root.Children.Add(_viewport);

        var title = GameUi.TitleBar(Title, () => { if (Picking) DialogResult = false; else Close(); });
        title.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            else if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        };
        var frame = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(title, Dock.Top);
        frame.Children.Add(title);
        frame.Children.Add(root);
        Content = new Border
        {
            Background = GameUi.Back,
            BorderBrush = GameUi.Edge,
            BorderThickness = new Thickness(2),
            Child = frame,
        };

        KeyDown += OnKey;

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
        _timer.Tick += (_, _) => Tick();
        Loaded += (_, _) =>
        {
            Tick();
            if (pick?.Start is { X1: >= 0, Y1: >= 0 } s)
            {
                // 고른 자리가 보이게 크게 해서 가운데로.
                _zoom = Array.IndexOf(Zooms, 6.0);
                CenterOn((s.X1 + s.X2 + 1) / 2.0, (s.Y1 + s.Y2 + 1) / 2.0);
            }
            else if (_blink is { } b) CenterOn(b.X, b.Y);
            else if (_shipAt is { } at) CenterOn(at.X, at.Y);
            else
            {
                if (pick != null) _zoom = Array.IndexOf(Zooms, 0.5);   // 온 세계가 보이게
                CenterOn(WorldW / 2.0, WorldH / 2.0);
            }
            // 고르기 모드는 모달이라 그동안 배가 안 움직인다 — 바탕 · 표식을 0.5초마다 다시 볼 일이 없다.
            if (pick == null) _timer.Start();
            Keyboard.Focus(_viewport);
        };
        if (pick != null)
        {
            foreach (var (x1, y1, x2, y2, name) in pick.Others)
            {
                var box = new System.Windows.Shapes.Rectangle
                {
                    Width = Math.Max(1, x2 - x1 + 1), Height = Math.Max(1, y2 - y1 + 1),
                    Stroke = AreaInk, Fill = AreaFill, ToolTip = Lang.T(name),
                };
                Canvas.SetLeft(box, x1);
                Canvas.SetTop(box, y1);
                var tag = new TextBlock
                {
                    Text = Lang.T(name), Foreground = AreaInk, FontWeight = FontWeights.Bold, IsHitTestVisible = false,
                    Background = Shade, Visibility = Visibility.Collapsed,
                };
                Canvas.SetLeft(tag, x1);
                _areaLayer.Children.Add(box);
                _areaLayer.Children.Add(tag);
                _areas.Add((box, tag, x1, y1));
            }
            if (pick.Start is { X1: >= 0, Y1: >= 0 } start)
            {
                DrawPick((start.X1, start.Y1), (start.X2, start.Y2));
                SetPickLand(start.Land);
            }
            _status.Text = PickNote();
        }
        Closed += (_, _) =>
        {
            _timer.Stop();
            if (ReferenceEquals(_open, this)) _open = null;
        };
        RefreshButtons();
    }

    /// <summary>창을 띄운다. 이미 떠 있으면 앞으로 낸다. <b>기다리지 않고 곧바로 돌아온다.</b></summary>
    internal static void Toggle(Window owner, Source src)
    {
        if (_open is { } shown)
        {
            if (shown.WindowState == WindowState.Minimized) shown.WindowState = WindowState.Normal;
            shown.Activate();
            return;
        }
        var win = new LiveMapWindow(src);
        if (GameWindow.Alive(owner) is { } alive) win.Owner = alive;
        _open = win;
        win.Show();
    }

    /// <summary>
    /// 도시 고르기로 띄운다 — 도시를 누를 때마다 <see cref="Source.CityClick"/> 를 부르고, 닫을 때까지 기다린다.
    /// 늘 떠 있는 세계지도 창(<see cref="Toggle"/>)과는 따로 연다.
    /// </summary>
    internal static void ShowCityPick(Window owner, Source src)
    {
        var win = new LiveMapWindow(src);
        if (GameWindow.Alive(owner) is { } alive) win.Owner = alive;
        win.Loaded += (_, _) => win._status.Text = Lang.T("시세를 볼 도시를 누르세요 — 휠로 키우고 줄이며, 끌어서 옮깁니다.");
        win.ShowDialog();
    }

    /// <summary>그 도시를 가운데 두고 띄워 마커를 깜빡인다 — 닫을 때까지 기다린다. 늘 떠 있는 창(<see cref="Toggle"/>)과는 따로 연다.</summary>
    internal static void ShowBlinking(Window owner, Source src, double x, double y)
    {
        var win = new LiveMapWindow(src) { _blink = (x, y) };
        if (GameWindow.Alive(owner) is { } alive) win.Owner = alive;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        timer.Tick += (_, _) => { win._blinkOn = !win._blinkOn; win.PlaceBlink(); };
        win.Loaded += (_, _) => timer.Start();
        win.Closed += (_, _) => timer.Stop();
        win.ShowDialog();
    }

    /// <summary>깜빡이는 도시 마커의 가장 작은 크기(화면 점) — 도서관 없는 도시 점(7)은 깜빡여도 눈에 안 띈다.</summary>
    private const double BlinkSize = 14;

    /// <summary>그 도시 마커(점 · 「도」)를 깜빡인다. 이름표는 다른 도시와 같은 모양으로 배율과 상관없이 늘 단다.</summary>
    private void PlaceBlink()
    {
        if (_blink is not { } at) return;
        foreach (var (dot, tag, x, y, size, badge) in _pins)
        {
            if (tag == null || dot.Parent != _cityLayer || Math.Abs(x - at.X) > 0.01 || Math.Abs(y - at.Y) > 0.01) continue;
            double s = Math.Max(size, BlinkSize) / Z;
            dot.Width = dot.Height = s;
            Canvas.SetLeft(dot, x - s / 2);
            Canvas.SetTop(dot, y - s / 2);
            dot.Visibility = _blinkOn ? Visibility.Visible : Visibility.Hidden;
            if (badge != null) badge.Visibility = dot.Visibility;
            tag.Visibility = Visibility.Visible;
            tag.FontSize = 12 / Z;
            Canvas.SetLeft(tag, x + s / 2 + 2 / Z);
            Canvas.SetTop(tag, y - 8 / Z);
            // 이웃 도시 이름에 안 가리게 위로 올린다.
            Panel.SetZIndex(dot, 10);
            Panel.SetZIndex(tag, 10);
            if (badge != null) Panel.SetZIndex(badge, 11);
            return;
        }
    }

    /// <summary>떠 있으면 닫는다 — 게임을 새로 불러올 때 따위.</summary>
    internal static void CloseOpen() => _open?.Close();

    /// <summary>이벤트가 몇 겹 돌고 있는지 — 대본 안에서 대본이 또 돌아도(마을대사 알림) 맨 바깥이 끝날 때만 되살린다.</summary>
    private static int _eventDepth;

    /// <summary>이벤트 때문에 숨긴 창. 숨긴 것이 없으면 null.</summary>
    private static LiveMapWindow? _hiddenForEvent;

    /// <summary>
    /// 이벤트(발견 · 이야기 대본)가 도는 동안 떠 있는 세계지도 창을 숨기고, 끝나면 도로 띄운다(요청 — 지도가 대사 창을 가렸다).
    /// </summary>
    /// <param name="owner">이벤트 창을 얹을 자리. 이 창이 세계지도 창이거나 그 창에 딸렸으면 숨기지 않는다 — 함께 숨어 버린다.</param>
    internal static IDisposable HideDuringEvent(Window? owner)
    {
        if (_eventDepth++ == 0 && _open is { IsVisible: true } map && !OwnedBy(owner, map))
        {
            _hiddenForEvent = map;
            map.Hide();
        }
        return new EventScope();
    }

    private static bool OwnedBy(Window? w, Window map)
    {
        for (; w != null; w = w.Owner)
            if (ReferenceEquals(w, map)) return true;
        return false;
    }

    private sealed class EventScope : IDisposable
    {
        private bool _done;

        public void Dispose()
        {
            if (_done) return;
            _done = true;
            if (--_eventDepth > 0 || _hiddenForEvent is not { } map) return;
            _hiddenForEvent = null;
            if (!ReferenceEquals(_open, map)) return;   // 그사이 닫혔다(게임 불러오기 따위)
            // 다시 띄우며 앞을 뺏지 않는다 — 이벤트 뒤 지도 창이 하던 조작을 그대로 잇는다.
            // 다만 최대화한 창은 WPF 가 ShowActivated = false 로 못 띄운다(InvalidOperationException) — 그때는 그냥 띄운다.
            // 전에는 그 예외가 발견 판정(CheckDiscovery)까지 올라가 발견이 안 적히고, 같은 자리에서 또 떠 오류가 거듭났다(버그 리포트 #142 · #144 · #145).
            if (map.WindowState == WindowState.Maximized) { map.Show(); return; }
            bool activated = map.ShowActivated;
            map.ShowActivated = false;
            try { map.Show(); }
            finally { map.ShowActivated = activated; }
        }
    }

    /// <summary>
    /// 고르기 모드로 띄워 범위를 고르게 한다 — 닫힐 때까지 기다린다. 그만두면 null.
    /// </summary>
    internal static DiscoveryAreaPicker.Area? PickArea(Window owner, Source src, PickSetup setup)
    {
        var win = new LiveMapWindow(src, setup) { Owner = owner };
        return win.ShowDialog() == true ? win._picked : null;
    }

    /// <summary>화면 점 밑의 칸 — 지도 안으로 자른다.</summary>
    private (int X, int Y) CellUnder(Point at) =>
        (Math.Clamp((int)Math.Floor(_vx + at.X / Z), 0, WorldW - 1),
         Math.Clamp((int)Math.Floor(_vy + at.Y / Z), 0, WorldH - 1));

    /// <summary>두 칸을 모서리로 하는 범위를 빨간 네모로 그리고 고른 것으로 둔다.</summary>
    private void DrawPick((int X, int Y) a, (int X, int Y) b)
    {
        int x1 = Math.Min(a.X, b.X), y1 = Math.Min(a.Y, b.Y), x2 = Math.Max(a.X, b.X), y2 = Math.Max(a.Y, b.Y);
        Canvas.SetLeft(_pickBox, x1);
        Canvas.SetTop(_pickBox, y1);
        _pickBox.Width = x2 - x1 + 1;
        _pickBox.Height = y2 - y1 + 1;
        _pickBox.Visibility = Visibility.Visible;
        _pickBox.StrokeThickness = 2 / Z;
        _picked = new DiscoveryAreaPicker.Area(x1, y1, x2, y2, _pickLand);
        _status.Text = PickNote();
    }

    private void SetPickLand(bool land)
    {
        _pickLand = land;
        if (_picked is { } a) _picked = a with { Land = land };
        RefreshButtons();
        if (Picking) _status.Text = PickNote();
    }

    /// <summary>고른 범위를 글로 — 아직 없으면 쓰는 법.</summary>
    private string PickNote() => _picked is { } a
        ? string.Format(Lang.T("고른 범위 ({0}, {1}) ~ ({2}, {3}) — {4}x{5}칸, {6}"),
                        a.X1, a.Y1, a.X2, a.Y2, a.X2 - a.X1 + 1, a.Y2 - a.Y1 + 1, Lang.T(a.Land ? "육지" : "바다"))
        : Lang.T("왼쪽 단추로 끌어 범위를 잡아 주세요");

    private void ConfirmPick()
    {
        if (_picked == null) { _status.Text = Lang.T("먼저 지도 위를 끌어 범위를 잡아 주세요."); return; }
        DialogResult = true;
    }

    /// <summary>범위 칸 가운데 육지가 바다보다 많은지 — 넓으면 듬성듬성 센다.</summary>
    private bool MostlyLand(DiscoveryAreaPicker.Area a)
    {
        int step = Math.Max(1, Math.Max(a.X2 - a.X1, a.Y2 - a.Y1) / 32);
        int land = 0, sea = 0;
        for (int y = a.Y1; y <= a.Y2; y += step)
            for (int x = a.X1; x <= a.X2; x += step)
                if (_src.IsLand(x, y) is { } l) { if (l) land++; else sea++; }
        return land > sea;
    }

    private static Border Button(string text, Action run, double width)
    {
        var b = GameUi.PushButton(Lang.T(text), run, width);
        b.Margin = new Thickness(3, 2, 3, 2);
        return b;
    }

    /// <summary>켜고 끄는 줄 — 모드 창처럼 체크박스다(요청). 사람이 눌렀을 때만 <paramref name="set"/> 을 부른다.</summary>
    private static CheckBox Check(string label, Action<bool> set)
    {
        var box = new CheckBox
        {
            Content = Lang.T(label),
            Foreground = GameUi.Text,
            FontWeight = FontWeights.Bold,
            FontSize = 14,
            Margin = new Thickness(8, 2, 8, 2),
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        box.Click += (_, _) => set(box.IsChecked == true);
        return box;
    }

    /// <summary>Segoe MDL2 Assets 의 「위치」 · 「지우개」 글리프.</summary>
    private static readonly string LocateGlyph = char.ConvertFromUtf32(0xE81D), EraseGlyph = char.ConvertFromUtf32(0xE75C);

    /// <summary>글 대신 아이콘을 얹은 단추 — 무엇인지는 마우스를 올리면 뜬다(요청).</summary>
    private static Border IconButton(string glyph, string tip, Action run)
    {
        var b = Button("", run, 40);
        if (b.Child is TextBlock t)
        {
            t.Text = glyph;
            t.FontFamily = new FontFamily("Segoe MDL2 Assets");
            t.FontWeight = FontWeights.Normal;
            t.FontSize = 16;
            t.Margin = new Thickness(0, 1, 0, 1);
        }
        b.ToolTip = Lang.T(tip);
        return b;
    }

    private static void SetText(Border button, string text)
    {
        if (button.Child is TextBlock t) t.Text = text;
    }

    private void RefreshButtons()
    {
        bool parchment = GameSettings.LiveMapParchment;
        SetText(_baseButton, Lang.T("바탕") + ": " + Lang.T(parchment ? "양피지" : "게임 지도"));
        bool spots = parchment ? GameSettings.DiscoveryMapSpots : GameSettings.LiveMapSpots;
        _spotsButton.IsChecked = spots;
        _yetButton.IsChecked = GameSettings.DiscoveryMapYet;
        _cityButton.IsChecked = GameSettings.DiscoveryMapCities;
        _followButton.IsChecked = GameSettings.LiveMapFollow;
        if (_hoverButton != null)
        {
            _hoverButton.IsChecked = GameSettings.LiveMapHover;
            _hover.Visibility = GameSettings.LiveMapHover ? Visibility.Visible : Visibility.Collapsed;
        }
        if (_areasButton != null)
            _areasButton.IsChecked = _areaLayer.Visibility == Visibility.Visible;
        if (_landButton != null) SetText(_landButton, Lang.T("자리") + ": " + Lang.T(_pickLand ? "육지" : "바다"));
    }

    private void SetFollow(bool on)
    {
        if (Picking) return;
        GameSettings.LiveMapFollow = on;
        RefreshButtons();
        if (on) ToShip();
    }

    private void ToShip()
    {
        if (_shipAt is { } at) CenterOn(at.X, at.Y);
    }

    /// <summary>켜고 끈 것을 켜에 먹이고 단추 글을 고친다.</summary>
    private void Refresh()
    {
        bool spots = GameSettings.LiveMapParchment ? GameSettings.DiscoveryMapSpots : GameSettings.LiveMapSpots;
        _spotLayer.Visibility = spots ? Visibility.Visible : Visibility.Collapsed;
        _yetLayer.Visibility = GameSettings.DiscoveryMapYet ? Visibility.Visible : Visibility.Collapsed;
        _cityLayer.Visibility = GameSettings.DiscoveryMapCities || CityPicking || _blink != null ? Visibility.Visible : Visibility.Collapsed;
        RefreshButtons();
        Apply();
    }

    /// <summary>0.5초마다 — 배 자리 · 뱃길 · 바탕 · 표식을 지도에 맞춘다.</summary>
    private void Tick()
    {
        if (!IsLoaded && !IsVisible && _mapVersion >= 0) return;

        // 바탕 — 고른 것이 바뀌었거나 지도의 덮개(안 선 도시 · 못 찾은 발견물)가 바뀌었을 때만 새로 짓는다.
        bool parchment = GameSettings.LiveMapParchment;
        int version = _src.MapVersion();
        if (version != _mapVersion || parchment != _parchmentShown)
        {
            _mapVersion = version;
            _parchmentShown = parchment;
            BuildBase(parchment);
        }

        _shipAt = _src.Ship();
        if (_shipAt is { } at)
        {
            _ship.Visibility = Visibility.Visible;
            if (Follow && !_dragging && IsLoaded) CenterOn(at.X, at.Y, apply: false);
        }
        else _ship.Visibility = Visibility.Collapsed;

        if (!Picking && ShipTrail.Version != _trailVersion)
        {
            _trailVersion = ShipTrail.Version;
            DrawTrail();
        }
        if (!Picking) DrawPlan();

        // 표식 — 찾은 것이 바뀌거나 도시가 서면 다시 찍는다.
        var cities = _src.Cities();
        var spots = _src.Spots();
        string key = $"{cities.Count}|{spots.Count}|{spots.Count(s => s.Found)}|{parchment}|{_src.PeopleVersion?.Invoke()}";
        if (key != _marksKey)
        {
            _marksKey = key;
            BuildMarks(cities, spots);
        }

        Refresh();
    }

    private void BuildBase(bool parchment)
    {
        _detailFor = null;
        _detail.Visibility = Visibility.Collapsed;
        // 게임 지도를 못 지으면(지도 창이 아직 지도를 안 읽은 첫 화면 따위) 양피지로 갈음하고 바탕 단추를 감춘다.
        var px = parchment ? null : _src.Tiles(0, 0, WorldW, WorldH, 1);
        if (!parchment && px == null) _baseButton.Visibility = Visibility.Collapsed;
        _parchmentActual = px == null;
        if (px == null && _src.Parchment() is { } chart)
        {
            var bmp = BitmapSource.Create(chart.Width, chart.Height, 96, 96, PixelFormats.Bgra32, null,
                                          chart.Pixels, chart.Width * 4);
            bmp.Freeze();
            _base.Source = bmp;
            // 양피지 한 점이 칸 4x4 다.
            _base.Width = chart.Width * ExploredMap.CellsPerBlock;
            _base.Height = chart.Height * ExploredMap.CellsPerBlock;
            RenderOptions.SetBitmapScalingMode(_base, BitmapScalingMode.NearestNeighbor);
            return;
        }

        if (px == null) { _base.Source = null; return; }
        var tiles = BitmapSource.Create(WorldW, WorldH, 96, 96, PixelFormats.Bgra32, null, px, WorldW * 4);
        tiles.Freeze();
        _base.Source = tiles;
        _base.Width = WorldW;
        _base.Height = WorldH;
        RenderOptions.SetBitmapScalingMode(_base, BitmapScalingMode.Linear);
    }

    /// <summary>
    /// 게임 지도 바탕을 키웠을 때 — 보이는 자리(둘레를 조금 더)만 타일을 곱게 다시 짓는다. 온 지도를 칸당 16점으로 지으면 너무 크다.
    /// </summary>
    private void QueueDetail()
    {
        if (_detailQueued) return;
        _detailQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => { _detailQueued = false; BuildDetail(); }));
    }

    private void BuildDetail()
    {
        if (_parchmentActual || Z < DetailFrom)
        {
            _detail.Visibility = Visibility.Collapsed;
            return;
        }

        int scale = 1;
        while (scale < Z && scale < 16) scale *= 2;
        double seeW = ViewW / Z, seeH = ViewH / Z;
        // 지금 그림이 보이는 자리를 다 덮고 곱기가 같으면 그대로 둔다.
        if (_detailFor is { } d && d.Scale == scale
            && _vx >= d.X0 && _vx + seeW <= d.X0 + d.Cols
            && (_vy >= d.Y0 || d.Y0 <= 0) && (_vy + seeH <= d.Y0 + d.Rows || d.Y0 + d.Rows >= WorldH))
        {
            _detail.Visibility = Visibility.Visible;
            return;
        }

        int x0 = (int)Math.Floor(_vx - seeW / 4), y0 = Math.Max(0, (int)Math.Floor(_vy - seeH / 4));
        int cols = Math.Min(WorldW, (int)Math.Ceiling(seeW * 1.5) + 2);
        int rows = Math.Min(WorldH - y0, (int)Math.Ceiling(seeH * 1.5) + 2);
        if (rows <= 0 || cols <= 0) return;
        var px = _src.Tiles(x0, y0, cols, rows, scale);
        if (px == null) return;
        var bmp = BitmapSource.Create(cols * scale, rows * scale, 96, 96, PixelFormats.Bgra32, null, px, cols * scale * 4);
        bmp.Freeze();
        _detail.Source = bmp;
        _detail.Width = cols;
        _detail.Height = rows;
        Canvas.SetLeft(_detail, x0);
        Canvas.SetTop(_detail, y0);
        _detail.Visibility = Visibility.Visible;
        _detailFor = (x0, y0, cols, rows, scale);
    }

    /// <summary>
    /// 자동항해로 갈 길 — 배 자리에서 다음 꺾는 점부터 끝까지(요청). 지도는 가로로 이어져 있어 칸을 0~2500 으로 접고,
    /// 접힌 자리(반 바퀴 넘게 뛰는 곳)에서 선을 끊는다. 배 자리 · 꺾는 점이 그대로면 다시 긋지 않는다.
    /// </summary>
    private void DrawPlan()
    {
        var plan = _src.PlannedRoute?.Invoke();
        string key = plan is { } p && _shipAt is { } s ? $"{p.Route.GetHashCode()}|{p.Index}|{s.X:0.0}|{s.Y:0.0}" : "";
        if (key == _planKey) return;
        _planKey = key;
        if (key.Length == 0) { _plan.Data = null; return; }

        static double Fold(double x) { x %= WorldW; return x < 0 ? x + WorldW : x; }
        var (route, index) = plan!.Value;
        var points = new List<Point> { new(_shipAt!.Value.X, _shipAt.Value.Y) };
        for (int i = Math.Max(0, index); i < route.Count; i++) points.Add(new Point(Fold(route[i].X), route[i].Y));

        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            var run = new List<Point>();
            void Flush()
            {
                if (run.Count >= 2) { g.BeginFigure(run[0], false, false); g.PolyLineTo(run.Skip(1).ToList(), true, true); }
                run.Clear();
            }
            foreach (var pt in points)
            {
                if (run.Count > 0 && Math.Abs(pt.X - run[^1].X) > WorldW / 2) Flush();
                run.Add(pt);
            }
            Flush();
        }
        geo.Freeze();
        _plan.Data = geo;
    }

    private void DrawTrail()
    {
        var geo = new StreamGeometry();
        using (var g = geo.Open())
            foreach (var seg in ShipTrail.Segments)
            {
                if (seg.Count < 2) continue;
                g.BeginFigure(seg[0], false, false);
                g.PolyLineTo(seg.Skip(1).ToList(), true, true);
            }
        geo.Freeze();
        _trail.Data = geo;
    }

    private void BuildMarks(IReadOnlyList<(string Name, double X, double Y, bool Library)> cities,
                            IReadOnlyList<(string Name, double X, double Y, bool Found)> spots)
    {
        _pins.Clear();
        _people.Clear();
        _cityLayer.Children.Clear();
        _yetLayer.Children.Clear();
        _spotLayer.Children.Clear();
        _spotLayer.Children.Add(_yetLayer);

        foreach (var c in cities)
        {
            // 도서관이 있는 도시는 점을 키우고 그 위에 「도」를 얹는다(요청).
            Mark(_cityLayer, c.X, c.Y, c.Library ? 14 : 7, CityInk, c.Library ? $"{Lang.T(c.Name)} ({Lang.T("도서관")})" : Lang.T(c.Name), Lang.T(c.Name),
                 badge: c.Library ? Lang.T("도") : null);
            if ((_src.SailToCity != null || _src.CityPrices != null || (_src.CityLibrary != null && c.Library)) && !Picking)
                AttachCityMenu(_pins[^1].Dot, _pins[^1].Tag, c.X, c.Y, c.Library, Lang.T(c.Name));
            if (_src.CityClick is { } click && !Picking) AttachCityClick(_pins[^1].Dot, _pins[^1].Tag, c.X, c.Y, click);
            if (_src.CityPeople?.Invoke(c.X, c.Y) is var (sponsors, maids, market))
            {
                var marks = new List<(string Letter, string Tip)>();
                if (sponsors.Length > 0) marks.Add(("스", $"{Lang.T("후원자")}: {string.Join(", ", sponsors)}"));
                if (maids.Length > 0) marks.Add(("여", $"{Lang.T("여급")}: {string.Join(", ", maids)}"));
                if (market) marks.Add(("시", Lang.T("시장")));
                for (int i = 0; i < marks.Count; i++)
                    People(c.X, c.Y, i, marks.Count, c.Library ? 14 : 7, marks[i].Letter, marks[i].Tip);
            }
        }
        foreach (var s in spots)
            Mark(s.Found ? _spotLayer : _yetLayer, s.X, s.Y, 7, s.Found ? Found : Yet, Lang.T(s.Name), Lang.T(s.Name),
                 s.Found ? null : YetText);
    }

    /// <summary>화면 밖 시험 — 깜빡이는 도시의 오른쪽 단추 메뉴에서 「자동이동」을 고른 것처럼 한다. 돌아온 까닭을 낸다.</summary>
    internal string SailToBlinkForTest()
    {
        if (_blink is not { } at || _src.SailToCity is not { } sail) return "자동이동 줄이 없다";
        string said = sail(at.X, at.Y);
        if (said.Length == 0) Close();
        return said;
    }

    /// <summary>
    /// 도시 점 · 이름표에 오른쪽 단추 메뉴 「자동이동」을 단다 — 고르면 네비게이션에서 그 도시를 고른 것처럼(가장 빠른 길) 자동이동이 걸린다.
    /// 못 걸었으면(도시 안에 함대가 없다 · 바닷길이 없다 따위) 그 까닭을 안내 창으로 띄운다 — 칸 정보 줄은 꺼 두고 시작해 안 보일 수 있다.
    /// </summary>
    /// <remarks>
    /// 메뉴는 원본 스타일 단추 창(<see cref="GameUi.ContextMenuAt"/> — 시설 명령 창과 같은 띠 단추)으로 낸다(요청).
    /// 마지막 줄은 원본처럼 「취소」(회녹색)다. Esc · 오른쪽 단추로도 닫힌다.
    /// </remarks>
    private void AttachCityMenu(FrameworkElement dot, TextBlock tag, double x, double y, bool library, string name)
    {
        void Open(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            var rows = new List<(string Text, Action? Run)>();
            if (_src.SailToCity is { } sail)
                rows.Add((Lang.T("자동이동"), () =>
                {
                    string said = sail(x, y);
                    if (said.Length > 0) NoticeDialog.Show(this, said);
                    // 걸렸으면 지도를 닫는다 — 떠 있으면 지도에 가려 곧바로 떠나는 것이 안 보인다(요청).
                    else { var owner = Owner; Close(); owner?.Activate(); }
                }));
            // 「시세」 — 그 도시에서 비싸게 팔리는 교역품 · 판매 물품 창(지도는 그대로 둔다).
            if (_src.CityPrices is { } prices) rows.Add((Lang.T("시세"), () => prices(this, x, y)));
            // 「도서관」 — 그 도시 도서관의 책과 힌트(모드 「도서관 책 보기」). 모드는 지도를 띄워 둔 채 켜고 끌 수 있어 열 때마다 본다.
            if (library && GameSettings.LiveMapLibrary && _src.CityLibrary is { } books) rows.Add((Lang.T("도서관"), () => books(this, x, y)));
            if (rows.Count == 0) return;
            rows.Add((Lang.T("취소"), () => { }));
            // 머리에 그 도시 이름을 얹는다 — 시설 명령 창처럼(요청).
            GameUi.ContextMenuAt(this, e.GetPosition(this), rows, name);
        }
        dot.MouseRightButtonUp += Open;
        tag.MouseRightButtonUp += Open;
        tag.IsHitTestVisible = true;   // 이름표를 눌러도 메뉴가 뜨게(도시만 — 발견물 이름표는 그대로 손을 안 받는다)
        tag.Cursor = Cursors.Hand;
        dot.Cursor = Cursors.Hand;
    }

    /// <summary>
    /// 도시 고르기 — 도시 점 · 이름표를 왼쪽 단추로 누르면 그 도시를 넘긴다. 누름을 여기서 받아 지도 끌기로 새지 않게 하고,
    /// 넘기는 것은 누름이 끝난 뒤에 한다(그 손이 창을 띄워도 마우스 잡기가 꼬이지 않게).
    /// </summary>
    private void AttachCityClick(FrameworkElement dot, TextBlock tag, double x, double y, Action<Window, double, double> click)
    {
        void Down(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            Dispatcher.BeginInvoke(() => click(this, x, y));
        }
        dot.MouseLeftButtonDown += Down;
        tag.MouseLeftButtonDown += Down;
        tag.IsHitTestVisible = true;
        tag.Cursor = Cursors.Hand;
        dot.Cursor = Cursors.Hand;
    }

    /// <summary>도시 점 위에 「스」 · 「여」 작은 원을 얹는다 — 마우스를 올리면 누구인지 뜬다. 한 글자는 번역표를 안 거친다(「스」가 딴 뜻으로 올라 있다) — 일본어면 「ス」 · 「娘」.</summary>
    private void People(double x, double y, int slot, int count, double citySize, string letter, string tip)
    {
        var dot = new System.Windows.Shapes.Ellipse { Fill = PeopleInk, Stroke = Brushes.Black, ToolTip = tip };
        _cityLayer.Children.Add(dot);
        var text = new TextBlock
        {
            Text = Lang.Current.Code == "ja" ? letter switch { "스" => "ス", "여" => "娘", _ => "市" } : letter, Foreground = Brushes.White, FontWeight = FontWeights.Bold, IsHitTestVisible = false,
            TextAlignment = TextAlignment.Center,
        };
        _cityLayer.Children.Add(text);
        _people.Add((dot, text, x, y, slot, count, citySize));
    }

    /// <summary>「스」 · 「여」 원의 색 — 도시 점(주황)과 갈리게 파랑.</summary>
    private static readonly Brush PeopleInk = Frozen(Color.FromRgb(0x44, 0x72, 0xC4));

    /// <summary>「스」 · 「여」 원의 크기(화면 점).</summary>
    private const double PeopleSize = 11;

    private void Mark(Canvas layer, double x, double y, double size, Brush fill, string tip, string name, Brush? ink = null, string? badge = null)
    {
        var dot = new System.Windows.Shapes.Ellipse { Fill = fill, Stroke = Brushes.Black, ToolTip = tip };
        layer.Children.Add(dot);
        var tag = new TextBlock
        {
            Text = name, Foreground = ink ?? fill, FontWeight = FontWeights.Bold, IsHitTestVisible = false,
            Background = Shade, Visibility = Visibility.Collapsed,
        };
        layer.Children.Add(tag);
        // 점 위 글자는 손을 안 받는다 — 누름 · 오른쪽 단추는 아래 점이 받는다.
        TextBlock? mark = badge == null ? null : new TextBlock
        {
            Text = badge, Foreground = Brushes.Black, FontWeight = FontWeights.Bold, IsHitTestVisible = false,
            TextAlignment = TextAlignment.Center,
        };
        if (mark != null) layer.Children.Add(mark);
        _pins.Add((dot, tag, x, y, size, mark));
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        const double Step = 60;
        switch (e.Key)
        {
            case Key.Escape when Picking: DialogResult = false; return;
            case Key.Enter when Picking: ConfirmPick(); e.Handled = true; return;
            case Key.Escape: Close(); return;
            // 여는 단축키를 이 창에서 또 누르면 닫는다 — 이 창은 GameWindow 가 아니라 공용 글쇠 손이 안 온다.
            case var k when !Picking && Keyboard.Modifiers == ModifierKeys.None
                            && Enum.TryParse(GameSettings.LiveMapKey, true, out Key mine) && k == mine:
                Close(); e.Handled = true; return;
            case Key.Left: _vx -= Step / Z; SetFollow(false); break;
            case Key.Right: _vx += Step / Z; SetFollow(false); break;
            case Key.Up: _vy -= Step / Z; SetFollow(false); break;
            case Key.Down: _vy += Step / Z; SetFollow(false); break;
            case Key.OemPlus or Key.Add: ZoomAt(1, new Point(ViewW / 2, ViewH / 2)); e.Handled = true; return;
            case Key.OemMinus or Key.Subtract: ZoomAt(-1, new Point(ViewW / 2, ViewH / 2)); e.Handled = true; return;
            default: return;
        }
        e.Handled = true;
        Apply();
    }

    /// <summary>
    /// 해역 탭 — 이름과 그 바다를 덮는 칸 범위(지도 2500x1250). 범위는 도시 자리로 잡았다 —
    /// 북유럽(런던 · 베르겐 · 스톡홀름), 지중해(리스본~이스탄불 · 알렉산드리아), 중앙아시아(사마르칸트 · 시빌 · 카라코룸 · 라사), 동남아시아(말라카 · 암보이나),
    /// 동아시아(북경 · 한양 · 나가사키), 아메리카(베라크루스 · 아바나 · 리마 · 부에노스아이레스),
    /// 아프리카(세우타~루안다 · 소팔라), 인도양(모잠비크 · 아덴 · 호르무즈 · 캘리컷 · 말라카).
    /// </summary>
    private static readonly (string Name, double X1, double Y1, double X2, double Y2)[] Regions =
    [
        ("북유럽", 1150, 150, 1520, 310),
        ("지중해", 1160, 300, 1500, 430),
        ("중앙아시아", 1600, 210, 2000, 430),
        ("동남아시아", 1890, 500, 2250, 720),
        ("동아시아", 1950, 290, 2260, 530),
        ("아메리카", 500, 380, 1060, 900),
        ("아프리카", 1150, 370, 1600, 900),
        ("인도양", 1480, 400, 1990, 790),
    ];

    /// <summary>그 범위가 화면에 다 들어가는 가장 큰 배율로 키우고 가운데에 둔다. 따라가기는 끈다(배로 되돌아가지 않게).</summary>
    private void ShowRegion(double x1, double y1, double x2, double y2)
    {
        if (Follow) SetFollow(false);
        int fit = 0;
        for (int i = 0; i < Zooms.Length; i++)
            if ((x2 - x1) * Zooms[i] <= ViewW && (y2 - y1) * Zooms[i] <= ViewH) fit = i;
        _zoom = fit;
        CenterOn((x1 + x2) / 2, (y1 + y2) / 2);
    }

    /// <summary>화면 밖 시험(<c>CDS_MAPREGION=&lt;번호&gt;</c>) — 그 해역 탭을 누른 것처럼.</summary>
    internal void ShowRegionForTest(int index)
    {
        if (index >= 0 && index < Regions.Length) ShowRegion(Regions[index].X1, Regions[index].Y1, Regions[index].X2, Regions[index].Y2);
    }

    private void CenterOn(double x, double y, bool apply = true)
    {
        _vx = x - ViewW / Z / 2;
        _vy = y - ViewH / Z / 2;
        if (apply) Apply();
    }

    /// <summary>커서 밑의 자리가 제자리에 남도록 배율만 바꾼다. 따라가기 중이면 배를 가운데 둔 채 키운다.</summary>
    private void ZoomAt(int by, Point at)
    {
        int want = Math.Clamp(_zoom + by, 0, Zooms.Length - 1);
        if (want == _zoom) return;
        if (Follow && _shipAt is { } ship)
        {
            _zoom = want;
            CenterOn(ship.X, ship.Y);
            return;
        }
        double x = _vx + at.X / Z, y = _vy + at.Y / Z;
        _zoom = want;
        _vx = x - at.X / Z;
        _vy = y - at.Y / Z;
        Apply();
    }

    /// <summary>보이는 자리를 지도 안으로 자르고 화면에 먹인다. 표식은 화면에서 늘 같은 크기다.</summary>
    private void Apply()
    {
        if (!IsLoaded) return;
        double seeW = ViewW / Z, seeH = ViewH / Z;
        _vx = seeW >= WorldW ? (WorldW - seeW) / 2 : Math.Clamp(_vx, 0, WorldW - seeW);
        _vy = seeH >= WorldH ? (WorldH - seeH) / 2 : Math.Clamp(_vy, 0, WorldH - seeH);
        _scale.ScaleX = _scale.ScaleY = Z;
        _shift.X = -_vx;
        _shift.Y = -_vy;

        bool labels = Z >= LabelFrom;
        foreach (var (dot, tag, x, y, size, badge) in _pins)
        {
            double s = size / Z;
            dot.Width = dot.Height = s;
            dot.StrokeThickness = 1 / Z;
            Canvas.SetLeft(dot, x - s / 2);
            Canvas.SetTop(dot, y - s / 2);
            if (badge != null)
            {
                badge.FontSize = 10 / Z;
                badge.Width = s;
                badge.LineHeight = s;
                badge.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                Canvas.SetLeft(badge, x - s / 2);
                Canvas.SetTop(badge, y - s / 2);
            }
            if (tag == null) continue;
            tag.Visibility = labels ? Visibility.Visible : Visibility.Collapsed;
            if (!labels) continue;
            tag.FontSize = 12 / Z;
            Canvas.SetLeft(tag, x + s / 2 + 2 / Z);
            Canvas.SetTop(tag, y - 8 / Z);
        }
        if (labels) DropSpotTags();
        PlaceBlink();
        // 「스」 · 「여」 — 도시 점 위 왼쪽 · 오른쪽에 붙인다(그림처럼 아래 점에 살짝 걸치게).
        foreach (var (dot, text, x, y, slot, count, citySize) in _people)
        {
            double s = PeopleSize / Z, under = citySize / Z;
            double cx = x + (slot - (count - 1) / 2.0) * s * 1.1, cy = y - under / 2 - s * 0.4;
            dot.Width = dot.Height = s;
            dot.StrokeThickness = 1 / Z;
            Canvas.SetLeft(dot, cx - s / 2);
            Canvas.SetTop(dot, cy - s / 2);
            text.FontSize = 8 / Z;
            text.Width = s;
            text.LineHeight = s;
            text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            Canvas.SetLeft(text, cx - s / 2);
            Canvas.SetTop(text, cy - s / 2);
        }

        _pickBox.StrokeThickness = 2 / Z;
        foreach (var (box, tag, _, y1) in _areas)
        {
            box.StrokeThickness = 1 / Z;
            tag.Visibility = labels ? Visibility.Visible : Visibility.Collapsed;
            if (!labels) continue;
            tag.FontSize = 11 / Z;
            Canvas.SetTop(tag, y1 - 14 / Z);
        }

        if (_shipAt is { } at)
        {
            double s = 12 / Z;
            _ship.Width = _ship.Height = s;
            _ship.StrokeThickness = 2 / Z;
            Canvas.SetLeft(_ship, at.X - s / 2);
            Canvas.SetTop(_ship, at.Y - s / 2);
        }
        _trail.StrokeThickness = 2.5 / Z;
        _plan.StrokeThickness = 2.5 / Z;
        _plan.StrokeDashArray = [3, 2];

        if (_parchmentActual || Z < DetailFrom) _detail.Visibility = Visibility.Collapsed;
        else QueueDetail();

        if (Picking)
        {
            _hint.Text = $"{Lang.T("배율")} x{Z:0.##}   ·   " + Lang.T("휠 키우기·줄이기 · 왼쪽 단추로 끌어 범위 잡기 · 오른쪽 단추로 끌어 옮기기 · 파란 네모 다른 발견물");
            return;
        }
        string where = _shipAt is { } me ? $"   ·   {Lang.T("내 위치")} {LatLon(me.X, me.Y)}" : "";
        // 휠 · 끌기 · 선 색깔 풀이는 보면 아는 것이라 적지 않는다(요청). 도시 고르기만 누르면 무엇이 나오는지 알린다.
        _status.Text = $"{Lang.T("배율")} x{Z:0.##}{where}"
                       + (CityPicking ? "   ·   " + Lang.T("도시를 누르면 그 도시에서 비싸게 팔리는 교역품") : "");
    }

    /// <summary>겹치는지 볼 이웃 도시까지의 거리(화면 점 — 이름표가 이보다 길지 않다).</summary>
    private const double TagReach = 220;

    /// <summary>이름표 줄 사이 빈틈(화면 점). 처음에는 4점쯤이었는데 너무 떠 보여 그 20% 로 줄였다(요청).</summary>
    private const double TagGap = 0.8;

    /// <summary>이름표 한 줄 — 글자 상자의 키(글꼴이 정한다)에 빈틈을 더한 것.</summary>
    private double TagLine => 12 * FontFamily.LineSpacing + TagGap;

    /// <summary>
    /// 이름표를 내리는 줄 수의 끝. 더 밀려나면 딴 곳의 것으로 보여 그 배율에서는 감춘다 — 키우면 자리가 나 도로 나온다.
    /// </summary>
    private const int MaxDrops = 4;

    /// <summary>
    /// 발견물 이름표가 도시 이름표와 겹치면 <b>그 아랫줄</b>로 내린다(요청) — 델리의 쿠투브 미나르처럼 도시와 같은 자리의 발견물은
    /// 이름이 포개져 도시 이름이 안 보였다. 같은 도시에 발견물이 여럿이면 한 줄씩 더 내린다. 도시와 안 겹치는 것은 그대로 점 옆이다.
    /// </summary>
    private void DropSpotTags()
    {
        if (_cityLayer.Visibility != Visibility.Visible || _spotLayer.Visibility != Visibility.Visible) return;
        // 자리는 모두 화면 점으로 잰다(배율과 상관없이 이름표 크기가 같다).
        static double Wide(TextBlock tag) => tag.Text.Sum(c => c < 0x80 ? 7.0 : 12.5);
        var cities = new List<Rect>();
        var spots = new List<(TextBlock Tag, Rect At)>();
        foreach (var (dot, tag, x, y, size, _) in _pins)
        {
            if (tag == null) continue;
            var at = new Rect(x * Z + size / 2 + 2, y * Z - 8, Wide(tag), TagLine - TagGap);
            if (dot.Parent == _cityLayer) cities.Add(at);
            else if (dot.Parent == _spotLayer || _yetLayer.Visibility == Visibility.Visible) spots.Add((tag, at));
        }

        var dropped = new List<Rect>();
        foreach (var (tag, first) in spots)
        {
            var at = first;
            // 내린 자리가 이웃 도시나 먼저 내린 이름을 또 덮으면 더 내린다 — 이탈리아처럼 빽빽한 곳.
            for (int step = 0; step < MaxDrops * 2; step++)
            {
                var under = cities.Find(c => Math.Abs(c.Y - at.Y) < TagLine && Math.Abs(c.X - at.X) <= TagReach && c.IntersectsWith(at));
                if (under.Width > 0)
                {
                    at.Y = under.Y + TagLine;
                    // 같은 자리면 도시 이름과 왼쪽 끝을 맞춘다.
                    if (Math.Abs(under.X - at.X) < 8) at.X = under.X;
                    continue;
                }
                if (at == first) break;
                var other = dropped.Find(d => d.IntersectsWith(at));
                if (other.Width <= 0) break;
                at.Y = other.Y + TagLine;
            }
            if (at == first) continue;
            if (at.Y - first.Y > TagLine * MaxDrops + 1) { tag.Visibility = Visibility.Collapsed; continue; }
            dropped.Add(at);
            Canvas.SetLeft(tag, at.X / Z);
            Canvas.SetTop(tag, at.Y / Z);
        }
    }

    /// <summary>시험에서 볼 둘레(칸) — <c>CDS_MAPREACH</c>, 기본 70.</summary>
    private static double TestReach => double.TryParse(Environment.GetEnvironmentVariable("CDS_MAPREACH"), out double r) ? r : 70;

    /// <summary>화면 밖 시험(<c>CDS_MAPCITY</c>) — 그 칸 둘레를 키워 보인다.</summary>
    internal void ShowCellForTest(double x, double y) => ShowRegion(x - TestReach, y - TestReach * 0.6, x + TestReach, y + TestReach * 0.6);

    /// <summary>마우스를 올린 칸 — 좌표 · 바다/육지 · 가까운 도시.</summary>
    private void ShowHover(double x, double y)
    {
        if (x < 0 || y < 0 || x >= WorldW || y >= WorldH) { _hover.Text = ""; return; }
        int cx = (int)x, cy = (int)y;
        string kind = _src.IsLand(cx, cy) switch { true => Lang.T("육지"), false => Lang.T("바다"), _ => "" };
        string near = "";
        double best = double.MaxValue;
        foreach (var c in _src.Cities())
        {
            double dx = Math.Abs(c.X - x);
            dx = Math.Min(dx, WorldW - dx);   // 가로는 이어져 있다
            double d = Math.Sqrt(dx * dx + (c.Y - y) * (c.Y - y));
            if (d < best) { best = d; near = c.Name; }
        }
        string city = near.Length > 0 ? "   ·   " + Lang.T($"가까운 도시 {near} ({best:0}칸)") : "";
        _hover.Text = $"{LatLon(x, y)}   ·   ({cx}, {cy})   ·   {kind}{city}";
        if (Picking)
            foreach (var (x1, y1, x2, y2, name) in _pick!.Others)
                if (cx >= x1 && cx <= x2 && cy >= y1 && cy <= y2) { _hover.Text += "   ·   " + Lang.T(name); break; }
    }

    /// <summary>칸 자리를 위도 · 경도 글로 — 가로 2500칸이 경도 -180~180, 세로 1250칸이 위도 90~-90 이다.</summary>
    private static string LatLon(double x, double y)
    {
        double lat = 90.0 - y * 180.0 / WorldH, lon = x * 360.0 / WorldW - 180.0;
        string ns = lat >= 0 ? "N" : "S", ew = lon >= 0 ? "E" : "W";
        return $"{Math.Abs(lat):0.0}°{ns} {Math.Abs(lon):0.0}°{ew}";
    }
}
