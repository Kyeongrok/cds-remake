using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows;
using CdsHelper.Game.Local.Helpers;
using CdsHelper.Support.Local.Helpers;
using CdsHelper.Game.Engine.Discovery;
using CdsHelper.Support.Local.Models;
using Vortice.DXGI;
using Vortice.Direct3D11;

namespace CdsHelper.Game.UI.Views;

/// <summary>
/// 자식 창 하나를 만들어 그 위에 DXGI 스왑체인을 걸고 지도와 함대를 그린다.
/// </summary>
/// <remarks>
/// 세계지도 탭은 <c>D3DImage</c> 를 쓸 수 없는 것이 아니라 안 쓴다 — 그쪽은 마커·라벨이
/// WPF 요소로 지도 위에 얹혀 있어 비주얼 트리 안에 남아야 하기 때문이다. 이 창은 마커가
/// 없으므로 자식 창에 스왑체인을 곧바로 걸었다. 공유 표면을 거치지 않아 그만큼 짧다.
///
/// 대신 airspace 규칙대로 이 자식 창은 WPF 콘텐츠보다 늘 위에 그려진다. 이 창 안에서
/// D3D 화면 위에 WPF 로 무언가를 얹으려 해도 가려진다.
/// </remarks>
public sealed class WorldMapHost : HwndHost
{
    // 창 클래스를 새로 등록하지 않고 미리 있는 STATIC 을 쓴다. 스왑체인을 걸 HWND 하나가
    // 필요할 뿐이고, 정적 컨트롤은 기본적으로 WM_NCHITTEST 에 HTTRANSPARENT 를 돌려주므로
    // 마우스가 이 자식 창에 먹히지 않고 WPF 쪽으로 그대로 넘어간다 — 끌기·휠이 살아 있다.
    private const string WndClass = "STATIC";
    private const int WsChild = 0x40000000;
    private const int WsVisible = 0x10000000;

    // CharSet 을 적어야 한다. 빠뜨리면 W 함수에 ANSI 문자열이 넘어가 클래스 이름을 못 찾는다
    // (Win32 1407). 이것 때문에 창이 안 만들어져 HwndHost 가 통째로 터졌었다.
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(int exStyle, string cls, string? name, int style,
                                                 int x, int y, int w, int h,
                                                 IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("shell32.dll")]
    private static extern void DragAcceptFiles(IntPtr hwnd, bool accept);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFileW(IntPtr drop, uint index, System.Text.StringBuilder? file, uint size);

    [DllImport("shell32.dll")]
    private static extern void DragFinish(IntPtr drop);

    /// <summary>
    /// 지도 위에 파일을 끌어다 놓았을 때 — 지도는 WPF 가 아닌 자식 창이라 WPF 의 끌어 놓기(AllowDrop)가 닿지 않는다.
    /// 그래서 자식 창이 <c>WM_DROPFILES</c> 를 받아 놓은 파일 경로들을 알린다(사용자 발견물 불러오기).
    /// </summary>
    public event Action<string[]>? FilesDropped;

    private readonly MapD3DRenderer _renderer = new();
    private readonly GameShipReader _ship = new();

    /// <summary>WORLD.CDS 원본. 배가 육지에 걸리는지 보려고 들고 있는다.</summary>
    private byte[]? _world;

    private IDXGISwapChain1? _swapChain;
    private ID3D11RenderTargetView? _backBufferView;
    private IntPtr _hwnd;
    private int _pixelW, _pixelH;
    private bool _ready;

    /// <summary>
    /// 화면 한 점이 나아가는 칸 수. 작을수록 확대다. 뒤집으면 "칸당 화면 픽셀"이 된다 —
    /// 1/16 이면 칸당 16점으로 타일이 원본 크기, 1/32 면 그 두 배로 커진다.
    /// 게임 화면과 나란히 놓고 다시 맞춘 값이 <b>1/24</b> 다. 예전 1/32 은 원본보다 1.35배쯤 컸다 —
    /// 같은 갈무리에서 도시 표시(3x3 칸)가 원본 45점 · 우리 62점이었다(0.73배).
    /// </summary>
    private double _cellsPerPixel = CellsPerPixelFor(Local.Settings.GameSettings.MapScale);

    /// <summary>배율 1 일 때 한 점에 드는 칸 — 예전 크기다. 설정 배율이 이것을 나눈다.</summary>
    private const double BaseCellsPerPixel = 1.0 / 32;

    /// <summary>설정 배율(0.5~1.5)을 한 점당 칸으로 바꾼다. 0.75 가 1/24 다.</summary>
    private static double CellsPerPixelFor(double scale) => BaseCellsPerPixel / scale;

    /// <summary>설정 창에서 배율을 바꿨을 때 곧바로 든다. 배를 가운데 두고 본다.</summary>
    public void ApplyMapScale(double scale) => LookAt(CellsPerPixelFor(scale));

    /// <summary>화면 한가운데가 가리키는 칸 좌표.</summary>
    private double _centerX = 1185, _centerY = 357;

    /// <summary>리스본. 게임 도시 표의 0번이다.</summary>
    private const int LisbonCityId = 0;

    /// <summary>
    /// 시작 칸 — 리스본 앞바다. 열(칸 X) 1184 이고 행(칸 Y)은 357 이다.
    /// </summary>
    /// <remarks>
    /// 도시 칸(1185.5, 357.5)에서 가장 가까운 물칸을 고르면 1186 이 나오는데, 그 자리는
    /// 도시 바로 옆 강어귀라 사방이 뭍에 가깝다. 한 칸 서쪽 1184 는 강 건너 앞바다다 —
    /// 1184 는 357 행에서만 물이므로(356 행은 뭍) 행까지 같이 박아 둔다.
    /// 칸 가운데를 가리키려고 0.5 를 더한다.
    /// </remarks>
    private const double StartCellX = 1184.5, StartCellY = 357.5;

    /// <summary>
    /// 배가 화면 가장자리에서 이 점 수 안에 들어와야 화면을 다음 자리로 넘긴다(화면 실픽셀).
    /// </summary>
    /// <remarks>
    /// 예전에는 프레임마다 배를 화면 한가운데에 다시 놓았다. 배가 한 걸음 옮길 때마다
    /// 지도 전체를 새 원점으로 다시 그려야 해서, 배가 조금만 움직여도 화면이 통째로 갈렸다.
    /// 지금은 배가 가운데 여백 안을 다니는 동안 지도가 멈춰 있고 배만 그 위를 지난다 —
    /// 원점이 그대로면 <see cref="OnFrame"/> 이 아예 다시 그리지 않는다.
    /// </remarks>
    private const double EdgeMarginPixels = 200;

    private bool _follow = true;
    private bool _dragging;
    private Point _dragStart;
    private double _dragCx, _dragCy;

    private double _shipX, _shipY;      // 지금 배가 있는 자리(칸)
    private double _targetX, _targetY;  // 배가 향하는 자리(칸)
    private bool _shipKnown;

    /// <summary>실제 함대가 있을 때만 주인공 배 그림을 그린다.</summary>
    public bool ShowShip { get; set; } = true;

    /// <summary>한 틱의 길이. 원본처럼 틱마다 한 걸음씩 나아간다.</summary>
    private const double TickSeconds = 0.1;

    /// <summary>
    /// 바람이 없거나 함대를 모를 때 한 틱에 나아가는 칸 수.
    /// </summary>
    /// <remarks>
    /// 여기 오는 일은 거의 없다 — <see cref="FleetSpeed"/> 가 붙어 있으면 원본 셈으로
    /// 잰다(<see cref="Engine.Sea.Sailing"/>). 바람표를 못 읽었을 때의 물러설 자리다.
    /// </remarks>
    private const double CellsPerTick = 1.0;

    /// <summary>
    /// 함대 속도를 물어보는 이 — (풍향, 풍속, 뱃머리, 뭍인지) 를 받아 게임 속도를 낸다.
    /// </summary>
    /// <remarks>
    /// 지도는 함대도 돛 효율표도 모른다. 그래서 붙이는 쪽(<see cref="WorldMapWindow"/>)이
    /// 손을 하나 걸어 준다 — <see cref="MonthOf"/> 와 같은 얼개다.
    /// </remarks>
    public Func<int, int, int, bool, int>? FleetSpeed { get; set; }

    /// <summary>
    /// 기함이 한 틱에 도는 눈금 수를 물어보는 이. 안 걸어 두면
    /// <see cref="Engine.Sea.Sailing.DefaultTurnRate"/> 로 돈다.
    /// </summary>
    /// <remarks>
    /// 원본은 기함 종류로 표(<c>0x00569FC0</c>)를 찾는데 지도는 함대를 모른다 —
    /// <see cref="FleetSpeed"/> 와 같이 붙이는 쪽이 걸어 준다.
    /// </remarks>
    public Func<int>? TurnRateOf { get; set; }

    /// <summary>지난 걸음에 잰 함대 속도. 상태줄에 적으려고 남긴다.</summary>
    public int LastSpeed { get; private set; }

    /// <summary>지난 걸음의 바람(방위·세기)과 상대각.</summary>
    public (int Dir, int Speed, int Relative) LastWind { get; private set; }

    /// <summary>지난 걸음의 해류(방위·세기). 느린 부류의 칸에서는 안 받으므로 세기가 0 이다.</summary>
    public (int Dir, int Speed) LastFlow { get; private set; }

    /// <summary>지난 걸음에 발밑이 빠른 부류(그림 번호 <c>0x80</c>)였는지.</summary>
    public bool LastFast { get; private set; }

    /// <summary>지난 걸음에 실제로 나아간 칸 수(해류로 밀린 것은 뺀 것).</summary>
    public double LastStep { get; private set; }

    /// <summary>커서가 이 칸 수 안에 있으면 뱃머리를 그대로 둔다 — 배 위에서 빙빙 돌지 않게.</summary>
    private const double TurnDeadZoneCells = 1.0;

    private double _tickAccum;

    /// <summary>바람·해류 표. 못 열면 물결도 화살표도 안 나온다(지도는 그대로 돈다).</summary>
    private WindTable? _wind;

    /// <summary>
    /// 지금 쥐고 있는 바람 — 표 값에 방위를 <c>rand(3) − 1</c> 만큼 흔든 것(<c>0x00424E50</c>). 원본은 이 값을 바람 물건
    /// <c>0x00586168</c> 에 박아 두고, 다시 읽을 때까지 그대로 쓴다.
    /// </summary>
    private (int Cell, int Month, WindTable.Flow Wind)? _heldWind;

    /// <summary>
    /// 그 칸의 바람. 칸이나 달이 바뀌었거나 <see cref="ShiftWind"/> 로 흔들라고 했으면 새로 읽는다 — 원본은 지도가 넘어갈
    /// 때(<c>0x0047D1B0</c> 벌), 이레마다(<c>0x0044B27D</c>), 배에 오를 때(<c>0x0048EB94</c>) 다시 읽는다.
    /// </summary>
    private WindTable.Flow HeldWind(int cell, int month)
    {
        if (_heldWind is { } held && held.Cell == cell && held.Month == month) return held.Wind;
        var raw = _wind!.WindAt(cell, month);
        var wind = raw with { Dir = (raw.Dir + Random.Shared.Next(3) - 1) & 0xF };
        _heldWind = (cell, month, wind);
        return wind;
    }

    /// <summary>바람을 다시 흔든다 — 이레째 날이 넘어갔을 때와 배에 오를 때 부른다(<c>0x0044B27D</c> · <c>0x0048EB94</c>).</summary>
    public void ShiftWind() => _heldWind = null;

    /// <summary>
    /// 쥐고 있는 바람 — <c>[칸, 달, 방위, 세기, 기후대]</c>. 없으면 null. 원본은 바람 물건 <c>0x00586168</c> 의
    /// 두 워드를 세이브에 적는다(<c>0x00424E20</c>).
    /// </summary>
    public int[]? HeldWindState =>
        _heldWind is { } h ? [h.Cell, h.Month, h.Wind.Dir, h.Wind.Speed, h.Wind.Zone] : null;

    /// <summary>
    /// 쥐고 있던 바람을 되돌린다 — 적어 둔 판을 열 때 쓴다. 칸이나 달이 다르면 어차피 새로 읽는다(<see cref="HeldWind"/>).
    /// 모자라면(옛 세이브) 버리고 새로 흔든다.
    /// </summary>
    public void RestoreHeldWind(IReadOnlyList<int>? state) =>
        _heldWind = state is { Count: >= 5 }
            ? (state[0], state[1], new WindTable.Flow(state[2] & 0xF, state[3], state[4]))
            : null;

    /// <summary>물결이 흐른 틱 수. 원본의 <c>0x00569554</c> 자리다.</summary>
    private int _rippleTick;
    private double _rippleAccum;

    /// <summary>화살표 격자를 구운 달. 달이 바뀌면 바람 표가 갈리므로 다시 굽는다.</summary>
    private int _flowMonth = -1;

    /// <summary>지금 달을 알려 주는 이. 안 주면 4월로 본다(게임 시작 달).</summary>
    public Func<int>? MonthOf { get; set; }

    /// <summary>
    /// 바람·해류 화살표를 지도에 얹을지. 원본에는 없는 것이라 커맨드 창에서 끄고 켠다.
    /// 물결은 이것과 상관없이 늘 흐른다 — 그쪽이 원본 모습이다.
    /// </summary>
    public bool ShowFlowArrows
    {
        get => _renderer.ShowArrows;
        set
        {
            if (_renderer.ShowArrows == value) return;
            _renderer.ShowArrows = value;
            _dirty = true;
        }
    }

    /// <summary>
    /// 바다 입체 효과를 켤지. 켜면 깊이 표를 한 번 짓고, 켜 둔 동안은 물결이 흐르도록 프레임마다 다시 그린다.
    /// </summary>
    public bool SeaEffect
    {
        get => _renderer.SeaEffect;
        set
        {
            if (_renderer.SeaEffect == value) return;
            if (value && !_renderer.SeaDepthReady && BuildSeaDepth() is { } depth) _renderer.SetSeaDepth(depth);
            _renderer.SeaEffect = value;
            _dirty = true;
        }
    }

    /// <summary>올려 둔 OCEAN.CDS 타일 그림.</summary>
    private OceanTiles? _ocean;

    /// <summary>바다 입체 효과의 밝기 배수.</summary>
    public double SeaBrightness
    {
        get => _renderer.SeaBrightness;
        set { _renderer.SeaBrightness = (float)value; _dirty = true; }
    }

    /// <summary>고해상도 바다에서 해류 결·띠의 짙기(0~1).</summary>
    public double SeaFlowAmount
    {
        get => _renderer.FlowAmount;
        set { _renderer.FlowAmount = (float)value; _dirty = true; }
    }

    /// <summary>고해상도 바다를 그릴지. 켜 둔 동안은 잔물결이 흐르도록 프레임마다 다시 그린다.</summary>
    public bool HiResSea
    {
        get => _renderer.HiResSea;
        set
        {
            // 물 칸 표(깊이 표)와 물 색 표를 같이 쓴다 — 바다 입체 효과를 안 켰어도 여기서 짓는다.
            if (value && !_renderer.SeaDepthReady && BuildSeaDepth() is { } depth) _renderer.SetSeaDepth(depth);
            if (value && !_renderer.WaterPaletteReady && BuildWaterPalette() is { } water) _renderer.SetWaterPalette(water);
            _renderer.HiResSea = value;
            _dirty = true;
        }
    }

    /// <summary>
    /// 팔레트 색마다 물인지 — 지도 전체에서 그 색이 <b>물 칸(부류 0·1)·강 칸(5) 타일에 쓰인 수</b>가 뭍 칸의 네 배를 넘고,
    /// 흙빛(빨강이 파랑보다 뚜렷이 큰 색)이 아니면 물이다. 강 물빛(#5A6967 · #94A199)과 해안 물결의 짙은 점도
    /// 여기 든다 — 파란 기만으로 가르면 그것들이 원본 도트로 남아 고해상도 바다와 어긋났다.
    /// </summary>
    private byte[]? BuildWaterPalette() =>
        _terrain == null || _world == null || _ocean == null ? null : MapShaderData.WaterPalette(_world, _terrain, _ocean);

    /// <summary>도시 분리 — 바탕 지도 위에 뽑아 둔 도시 그림을 따로 얹는다. 켜면 도시 그림 판을 한 번 짓는다.</summary>
    public bool CitySprites
    {
        get => _renderer.CitySprites;
        set
        {
            if (value && !_renderer.CityArtReady) BuildCityArt();
            _renderer.SetCitySprites(value);
            _dirty = true;
        }
    }

    /// <summary>마지막으로 받은 「안 선 도시」와 「못 찾은 발견물 자리」 — 그림 판을 나중에 지어도 다시 건다.</summary>
    private List<int> _lastHiddenCities = [];
    private List<(int X, int Y, ushort[] Block)> _lastHiddenPlaces = [];

    /// <summary>
    /// 못 찾은 발견물 자리에 덮어 그린 칸 값 — 지날 수 있는지도 이것으로 본다(<see cref="CellValue"/>).
    /// 무제국(발견물 92)은 WORLD.CDS 에 섬(뭍)으로 적혀 있고 찾기 전에는 바다 칸으로 덮어 그리는데, 지날 수 있는지는
    /// 덮기 전 값으로 봐서 배가 보이지 않는 벽에 막혀 그 바다 발견물에 닿지 못했다.
    /// </summary>
    private Dictionary<(int X, int Y), ushort> _placeCells = [];

    /// <summary>발견물 그림 블록의 자리 → 블록 번호(도시 226 뒤).</summary>
    private readonly Dictionary<(int X, int Y), int> _placeSprite = [];

    private void ApplyHiddenSprites()
    {
        var ids = new List<int>(_lastHiddenCities);
        foreach (var (x, y, _) in _lastHiddenPlaces)
            if (_placeSprite.TryGetValue((x, y), out int id)) ids.Add(id);
        _renderer.SetHiddenCities(ids);
    }

    private string _gameDir = "";

    /// <summary>
    /// 도시 그림과 발견물 마커를 뽑아 한 판으로 건다 — 그 칸 타일과 바탕 타일(도시 표 <c>+0x74</c> 3x3 ·
    /// 발견물 표 <c>+0x54</c> 2x2)을 점마다 견주어 색 번호가 다른 점만 남긴다(개발도구 「도시 그림 뽑기」와 같은 셈).
    /// 48x48 칸을 16장씩 줄지어 놓고, 앞 226 이 도시 · 그 뒤가 발견물이다.
    /// </summary>
    /// <summary>
    /// 규모가 자라 큰 도시 그림을 빌려 쓰는 도시 → 그림을 빌려 올 도시(모드 「도시 투자 성장」).
    /// </summary>
    private Dictionary<int, int> _grownArt = [];

    /// <summary>
    /// 규모가 <see cref="Engine.Town.CityGrowth.BigArtScale"/> 이상인데 그림이 작은(2x2칸) 도시마다, 같은 문화권에서 큰 그림(3x3칸)을 쓰는
    /// 가장 큰 도시를 고른다. 늘어날 칸이 하나라도 바다면 바다 위에 마을이 서므로 안 바꾼다.
    /// </summary>
    /// <remarks>
    /// 원본 도시 그림은 지도에 박혀 있고 규모와 상관없다 — 큰 도시(규모 4 이상 대부분)는 3x3칸, 작은 도시는 2x2칸 그림이다.
    /// 그래서 「커진다」는 것은 그 칸을 3x3 으로 넓혀 큰 도시의 그림을 얹는 것이다.
    /// </remarks>
    private Dictionary<int, int> GrownCities()
    {
        var grown = new Dictionary<int, int>();
        if (_cities is not { } cities || !Engine.Town.CityGrowth.Enabled || _world == null || _terrain == null) return grown;
        const int w = CityExeTable.EraseWidth;
        static bool Full(ushort[] e) => e.Length == w * w && e.All(v => v != CityExeTable.Keep);
        for (int id = 0; id < GameMapCoords.CityCount; id++)
        {
            if (cities.ScaleOf(id) < Engine.Town.CityGrowth.BigArtScale) continue;
            var erase = cities.EraseOf(id);
            if (erase.Length != w * w || Full(erase) || !cities.TryCell(id, out int cx, out int cy, out _)) continue;
            bool land = true;
            for (int k = 0; k < w * w && land; k++)
                if (erase[k] == CityExeTable.Keep && IsSeaClass(CellValue(cx + k % w + 0.5, cy + k / w + 0.5))) land = false;
            if (!land) continue;
            int culture = cities.CultureOf(id), best = -1, bestScale = -1;
            for (int j = 0; j < GameMapCoords.CityCount; j++)
            {
                if (j == id || cities.CultureOf(j) != culture || !Full(cities.EraseOf(j))) continue;
                if (cities.ScaleOf(j) > bestScale) { best = j; bestScale = cities.ScaleOf(j); }
            }
            if (best >= 0) grown[id] = best;
        }
        return grown;
    }

    /// <summary>자란 도시가 달라졌으면 도시 그림 판을 다시 짓는다 — 투자로 규모가 오른 뒤 · 세이브를 연 뒤 · 모드를 바꾼 뒤.</summary>
    public void RefreshGrownCities()
    {
        if (!_renderer.CityArtReady) return;
        var now = GrownCities();
        if (now.Count == _grownArt.Count && now.All(p => _grownArt.TryGetValue(p.Key, out int v) && v == p.Value)) return;
        BuildCityArt();
        _dirty = true;
    }

    private void BuildCityArt()
    {
        if (_cities == null || _world == null || _ocean == null) return;
        const int side = MapD3DRenderer.CitySpriteSide, perRow = MapD3DRenderer.CitySpritesPerRow;

        // 자란 도시는 그림을 큰 도시에서 빌려 온다 — 판 자리는 제 번호 그대로, 그림만 그 도시 칸에서 뜬다.
        _grownArt = GrownCities();
        var list = new List<(int X, int Y, ushort[] Block, int Width)>();
        // 더한 도시(나소 따위)는 지도에 그림이 안 박혀 있다 — 빌려 올 도시 칸에서 그림을 뜬다(AddedCities.ArtOf).
        for (int id = 0; id < GameMapCoords.CityCount; id++)
            list.Add(_grownArt.TryGetValue(id, out int from) && _cities.TryCell(from, out int fx, out int fy, out _)
                ? (fx, fy, _cities.EraseOf(from), CityExeTable.EraseWidth)
                : AddedCities.ArtOf(id) is >= 0 and var art && _cities.TryCell(art, out int ax, out int ay, out _)
                    ? (ax, ay, _cities.EraseOf(art), CityExeTable.EraseWidth)
                : _cities.TryCell(id, out int cx, out int cy, out _)
                    ? (cx, cy, _cities.EraseOf(id), CityExeTable.EraseWidth) : (0, 0, [], 0));
        _placeSprite.Clear();
        if (DiscoveryTable.Open(_gameDir) is { } finds)
            foreach (var row in finds.Discoveries)
            {
                if (!row.HasPlace || row.Erase is not { Length: DiscoveryTable.EraseWidth * DiscoveryTable.EraseWidth } erase) continue;
                _placeSprite[(row.X1, row.Y1)] = list.Count;
                list.Add((row.X1, row.Y1, erase, DiscoveryTable.EraseWidth));
            }

        int count = list.Count;
        int atlasW = side * perRow, atlasH = side * ((count + perRow - 1) / perRow);
        var atlas = new uint[atlasW * atlasH];
        var blocks = list.ToArray();
        var tiles = _ocean.TileData;
        var pal = _ocean.PaletteRgb;
        for (int id = 0; id < count; id++)
        {
            var (cx, cy, block, width) = blocks[id];
            if (width <= 0 || block.Length != width * width) continue;
            int ox = id % perRow * side, oy = id / perRow * side;
            for (int k = 0; k < block.Length; k++)
            {
                if (block[k] == CityExeTable.Keep) continue;
                int dx = k % width, dy = k / width;
                int tile = CellValue(cx + dx + 0.5, cy + dy + 0.5) & OceanTiles.TileMask;
                int under = block[k] & OceanTiles.TileMask;
                for (int p = 0; p < OceanTiles.TilePixels; p++)
                {
                    byte a = tiles[tile * OceanTiles.TilePixels + p], b = tiles[under * OceanTiles.TilePixels + p];
                    if (a == b) continue;
                    int px = ox + dx * OceanTiles.TileW + p % OceanTiles.TileW;
                    int py = oy + dy * OceanTiles.TileW + p / OceanTiles.TileW;
                    atlas[py * atlasW + px] = 0xFF000000u | (uint)pal[a];
                }
            }
        }
        // 지도에 까는 블록은 제 자리다 — 자란 도시는 3x3 을 다 쓰되, 원래 도시가 아니던 칸은 그 칸의 지형을 그대로 바탕으로 둔다.
        var shown = blocks.ToArray();
        for (int id = CityExeTable.ExeCount; id < GameMapCoords.CityCount; id++)
            if (_cities.TryCell(id, out int nx, out int ny, out _))
                shown[id] = (nx, ny, _cities.EraseOf(id), CityExeTable.EraseWidth);
        foreach (var (id, _) in _grownArt)
        {
            if (!_cities.TryCell(id, out int cx, out int cy, out _)) continue;
            const int w = CityExeTable.EraseWidth;
            var own = _cities.EraseOf(id);
            var merged = new ushort[w * w];
            for (int k = 0; k < merged.Length; k++)
                merged[k] = own[k] != CityExeTable.Keep ? own[k] : (ushort)CellValue(cx + k % w + 0.5, cy + k / w + 0.5);
            shown[id] = (cx, cy, merged, w);
        }
        _renderer.SetCityArt(atlas, atlasW, atlasH, shown);
        BuildCityHiRes(count);
        ApplyHiddenSprites();
    }

    /// <summary>
    /// 고해상도 도시 그림 — 디자인(<see cref="CityDesigns"/>)마다 <c>asset/citysprite/design_N.png</c> 가 있으면 그것을 판에 늘어놓고,
    /// 그 디자인을 쓰는 도시 블록마다 판 자리·배율·블록 안 자리를 적는다. 그림이 없는 디자인의 도시는 원본 그림 그대로다.
    /// </summary>
    private void BuildCityHiRes(int spriteCount)
    {
        if (_cities == null || _ocean == null) return;
        var designs = CityDesigns.Find((x, y) => CellValue(x + 0.5, y + 0.5), _ocean, _cities);
        var info = new float[spriteCount * 8];
        var images = new List<(CityDesigns.Design D, uint[] Px, int Scale)>();
        foreach (var d in designs)
            if (CityDesigns.LoadHiRes(d, out int scale) is { } px) images.Add((d, px, scale));

        // 판은 한 줄로 늘어놓는다 — 디자인이 아홉뿐이라 넉넉하다.
        int atlasW = images.Sum(i => i.D.Width * i.Scale), atlasH = images.Count == 0 ? 1 : images.Max(i => i.D.Height * i.Scale);
        var atlas = new uint[Math.Max(1, atlasW) * atlasH];
        int x0 = 0;
        foreach (var (d, px, scale) in images)
        {
            int w = d.Width * scale, h = d.Height * scale;
            for (int y = 0; y < h; y++) Array.Copy(px, y * w, atlas, y * atlasW + x0, w);
            foreach (var (city, offX, offY) in d.Members)
            {
                if (city >= spriteCount) continue;
                int at = city * 8;
                info[at] = x0; info[at + 1] = 0; info[at + 2] = scale; info[at + 3] = 1;
                info[at + 4] = offX; info[at + 5] = offY; info[at + 6] = d.Width; info[at + 7] = d.Height;
            }
            x0 += w;
        }
        // 자란 도시는 빌려 온 큰 도시의 고해상도 그림을 쓴다.
        foreach (var (id, from) in _grownArt)
            if (id < spriteCount && from < spriteCount) Array.Copy(info, from * 8, info, id * 8, 8);
        _renderer.SetCityHiRes(atlas, Math.Max(1, atlasW), atlasH, info, spriteCount);
    }

    /// <summary>
    /// 대항해시대4 지도 그림으로 그릴지(모드 창). 처음 켤 때 릴리즈 자산을 받아(<see cref="Dk4MapArt"/>) 그림 판과 칸 표를 건다 —
    /// 못 받으면 꺼진 채로 두고 까닭을 <see cref="Status"/> 에 남긴다. 통행 · 항해 규칙은 WORLD.CDS 그대로다.
    /// </summary>
    public bool Dk4Art
    {
        get => _renderer.Dk4Art;
        set
        {
            if (!_ready) return;   // 지도를 아직 안 열었다 — 열 때 설정을 보고 켠다(WorldMapWindow)
            if (value && !_renderer.Dk4ArtReady)
            {
                if (Dk4MapArt.Open() is not { } art || _world == null)
                {
                    Status = $"대항해시대4 지도 그림을 열지 못했습니다 — {Dk4MapArt.LastError}";
                    value = false;
                }
                else
                {
                    // 원본 해안선을 따르는 칸이 점마다 물인지 가르는 데 물 색 표를 쓴다.
                    if (!_renderer.WaterPaletteReady && BuildWaterPalette() is { } water) _renderer.SetWaterPalette(water);
                    // 투명한 먼바다 타일 밑에 까는 바다가 수심(뭍까지 몇 칸)으로 빛을 정한다.
                    if (!_renderer.SeaDepthReady && BuildSeaDepth() is { } depth) _renderer.SetSeaDepth(depth);
                    var (cells, sea, land) = art.Plan(_world, _terrain);
                    _renderer.SetDk4Cells(cells, sea, land);
                    _renderer.SetDk4Atlas(art.Mips);
                }
            }
            _renderer.Dk4Art = value;
            _dirty = true;
        }
    }

    /// <summary>뭍 세부 질감을 얹을지. 켜면 타일 부류 표를 한 번 짓는다.</summary>
    public bool LandDetail
    {
        get => _renderer.LandDetail;
        set
        {
            if (value && !_renderer.TileKindsReady && BuildTileKinds() is { } kinds) _renderer.SetTileKinds(kinds);
            _renderer.LandDetail = value;
            _dirty = true;
        }
    }

    /// <summary>
    /// 타일마다 지형 부류(지형표 값). 지도에서 그림 비트(0x8000)가 선 칸에 쓰인 타일은 7(도시·발견물 그림)로 둔다 —
    /// 세부 질감이 그림을 흐리지 않게.
    /// </summary>
    private byte[]? BuildTileKinds() =>
        _terrain == null || _world == null ? null : MapShaderData.TileKinds(_world, _terrain);

    /// <summary>
    /// 배가 바다에 닿는 효과(항적·그림자·출렁임)를 낼지. 원본에 없는 덧그림이라 모드 창에서 켠다.
    /// 바다에 떠 있을 때만 든다 — 뭍의 말에는 안 든다.
    /// </summary>
    public bool ShipWake
    {
        get => _shipWake;
        set { _shipWake = value; _wakeTrail.Clear(); _dirty = true; }
    }

    private bool _shipWake;

    /// <summary>지나온 자리 — 칸 좌표와, 그 자리를 지난 때(<see cref="_wakeClock"/>). 새 것이 뒤다.</summary>
    private readonly List<(double X, double Y, double At)> _wakeTrail = [];

    /// <summary>항적이 흐른 시각(초). 창이 떠서 멈춘 동안에는 안 흐른다.</summary>
    private double _wakeClock;

    private readonly (float X, float Y, float Age)[] _wakeDraw = new (float, float, float)[MapD3DRenderer.MaxWake];

    /// <summary>항적이 스러지기까지(초)와 그 길이의 끝(칸). 둘 가운데 먼저 닿는 쪽에서 사라진다.</summary>
    private const double WakeLife = 2.2, WakeReach = 9.0;

    /// <summary>
    /// 항적 마디를 이번 프레임 것으로 맞추고 렌더러에 건다. 돌려주는 값은 효과가 지금 켜져 있는지다.
    /// </summary>
    /// <remarks>
    /// 뱃머리 반대쪽으로 곧게 긋지 않고 <b>지나온 자리</b>를 잇는다 — 배가 돌면 항적도 휘어 남는다.
    /// 마디는 때를 고르게 띄워 남기므로 빠를수록 길고, 서면 스러져 없어진다.
    /// </remarks>
    private bool SyncWake(double dt, (double X, double Y) origin, double seconds)
    {
        bool on = _shipWake && ShowShip && _shipKnown && _spriteReady && !_onLand && !_inCity;
        _renderer.ShipFx = on;
        if (!on)
        {
            _wakeTrail.Clear();
            return false;
        }

        if (!Paused) _wakeClock += dt;
        double mapW = WorldMapRenderer.UnfoldedW;
        double Wrap(double d) => d - Math.Floor(d / mapW + 0.5) * mapW;

        if (_wakeTrail.Count > 0)
        {
            var last = _wakeTrail[^1];
            double jx = Wrap(_shipX - last.X), jy = _shipY - last.Y;
            double jump = Math.Sqrt(jx * jx + jy * jy);
            if (jump > 6) _wakeTrail.Clear();   // 항구에서 나왔거나 자리를 옮겨 놓았다 — 잇지 않는다
            else if (jump > 0.05 && _wakeClock - last.At >= WakeLife / (MapD3DRenderer.MaxWake - 2))
                _wakeTrail.Add((_shipX, _shipY, _wakeClock));
        }
        else _wakeTrail.Add((_shipX, _shipY, _wakeClock));

        _wakeTrail.RemoveAll(p => _wakeClock - p.At > WakeLife);
        while (_wakeTrail.Count > MapD3DRenderer.MaxWake - 1) _wakeTrail.RemoveAt(0);

        // 「배 중심」이면 배 그림이 걸음 사이를 메운 자리(한가운데)에 있으니 물보라 머리도 거기서 뺀다.
        var (headX, headY) = CenteredFollow ? (_centerX, _centerY) : (Fold(_shipX, _centerX), _shipY);   // 날짜변경선 — SpriteRectAt 과 같이 접는다
        float shipPx = (float)((headX - origin.X) / _cellsPerPixel), shipPy = (float)((headY - origin.Y) / _cellsPerPixel);
        int n = 0;
        _wakeDraw[n++] = (shipPx, shipPy, 0);
        double px = headX, py = headY, reach = 0;
        for (int i = _wakeTrail.Count - 1; i >= 0 && n < _wakeDraw.Length; i--)
        {
            var p = _wakeTrail[i];
            double dx = Wrap(p.X - px), dy = p.Y - py;
            reach += Math.Sqrt(dx * dx + dy * dy);
            if (reach > WakeReach) break;
            double age = Math.Max((_wakeClock - p.At) / WakeLife, reach / WakeReach);
            _wakeDraw[n++] = ((float)(shipPx + Wrap(p.X - headX) / _cellsPerPixel),
                              (float)(shipPy + (p.Y - headY) / _cellsPerPixel), (float)Math.Clamp(age, 0, 1));
            (px, py) = (p.X, p.Y);
        }
        _renderer.SetWake(_wakeDraw.AsSpan(0, n));
        _renderer.ShipBob = (float)(Math.Sin(seconds * 1.9) * 0.011);
        return true;
    }

    /// <summary>도트 확대 필터를 쓸지.</summary>
    public bool PixelFilter
    {
        get => _renderer.PixelFilter;
        set { _renderer.PixelFilter = value; _dirty = true; }
    }

    /// <summary>
    /// 구름을 걷어 둘지 — 폭풍 · 눈보라가 오는 동안 켠다. 걷어도 구름 자리는 그대로 두었다가 끄면 그 자리에서 다시 흐른다.
    /// </summary>
    public bool CloudsHidden
    {
        get => _cloudsHidden;
        set { _cloudsHidden = value; _dirty = true; }
    }
    private bool _cloudsHidden;

    /// <summary>구름을 부드럽게 그릴지.</summary>
    public bool SmoothClouds
    {
        get => _renderer.SmoothClouds;
        set { _renderer.SmoothClouds = value; _dirty = true; }
    }

    /// <summary>
    /// 칸마다 뭍까지의 걸음 수(0 뭍 · 1~15 물, 15 에서 멈춘다). 지형표 부류 0·1 이 물이다(<see cref="TerrainTable.WaterMax"/>).
    /// 뭍 칸 전부를 한꺼번에 띄워 너비 우선으로 번진다 — 가로는 경도 -180/180 을 잇는다.
    /// </summary>
    private byte[]? BuildSeaDepth() =>
        _world == null || _terrain == null ? null : MapShaderData.SeaDepth(_world, _terrain);

    // 마지막 프레임의 화면 원점. 클릭한 자리를 칸으로 되돌릴 때 쓴다.
    private (double X, double Y) _lastOrigin;
    private double _lastDpiX = 1, _lastDpiY = 1;

    /// <summary>
    /// 해안 칸은 바다와 육지가 섞여 있어서, 지날 수 있는 기준이 모드마다 다르다.
    /// </summary>
    /// <remarks>
    /// 하나로 두면 물가에서 말이 갇힌다 — 상륙한 자리 둘레가 죄다 모래톱(육지 비율이
    /// 반 미만)이라 "바다" 로 판정돼 갈 데가 없어진다. 그래서 둘로 나눴다.
    /// 배는 육지가 반을 넘으면 못 가고, 말은 육지가 조금이라도 있으면 갈 수 있다.
    /// </remarks>
    private const double SailMaxLandRatio = 0.5;
    private const double WalkMinLandRatio = 0.2;

    /// <summary>육지에 막혀 있는지. 상태 줄에 알리려고 둔다.</summary>
    private bool _blocked;

    /// <summary>상륙해 뭍에 있는지. 배 대신 말이 나오고 지날 수 있는 칸이 뒤집힌다.</summary>
    private bool _onLand;

    /// <summary>닻을 내렸는지. 내리면 그 자리에 서고, 올려야 다시 나아간다.</summary>
    private bool _anchored;

    /// <summary>지금 뭍에 있는지.</summary>
    public bool IsOnLand => _onLand;

    /// <summary>지금 정박 중인지.</summary>
    public bool IsAnchored => _anchored;

    /// <summary>
    /// 방향 번호를 통째로 돌리는 값. 뱃머리가 일정하게 어긋날 때만 손대면 된다.
    /// 게임 방향은 0 = 북, 4 = 서, 8 = 남, 12 = 동으로 <b>반시계</b>로 돈다.
    /// </summary>
    private const int HeadingZeroOffset = 0;

    /// <summary>
    /// 8방위 이름. 게임 이름표(<c>0x569790</c>)와 같은 차례로 <b>반시계</b>로 돈다.
    /// </summary>
    /// <summary>8방위 이름. 16방위 번호를 하나 걸러 읽는다.</summary>
    public static IReadOnlyList<string> Compass => CompassNames;

    private static readonly string[] CompassNames =
        ["북", "북서", "서", "남서", "남", "남동", "동", "북동"];

    /// <summary>
    /// 지금 뱃머리를 8방위 이름으로. 속으로는 16방위 그대로 두고 보여줄 때만 절반으로 깎는다 —
    /// 원본도 <c>0x48ABA2</c> 에서 방위를 2로 나눠 8방위 이름표를 찾는다. 그래서 화면에 "서" 로
    /// 보여도 속은 4일 수도 5일 수도 있다.
    /// </summary>
    public string HeadingName => CompassNames[(_heading & 0xF) >> 1];

    /// <summary>지금 뱃머리(16방위, 0 이 북) — 원본의 <c>[0x005B63C8]</c>. 사건 연출이 자리를 고를 때 본다.</summary>
    public int Heading => _heading & 0xF;

    /// <summary>
    /// 뱃머리를 박는다 — 적어 둔 판을 열 때 쓴다. 원본은 제독 <c>+0x328</c>(<c>0x005B63C8</c>)을 세이브에 적는다
    /// (<c>0x0047CA21</c>). 바라는 쪽도 같이 두어 열자마자 돌지 않게 한다.
    /// </summary>
    public void SetHeading(int heading)
    {
        _heading = _desired = heading & 0xF;
        _dirty = true;
    }

    private int _heading;                  // 지금 뱃머리(반시계, 16방위). 그림도 이동도 이것이다
    private int _desired;                  // 커서가 바라는 쪽(8방위라 늘 짝수)
    private bool _making;                  // 나아가는 중인지. 입항·자리 옮김에서 세워 둔다
    private Point _mouse;                  // 마지막 커서 자리(WPF 단위, 이 요소 기준)
    private bool _mouseInside;

    /// <summary>이번 프레임에 뱃머리가 바라볼 자리가 있는지 — 커서가 지도 안에 있거나 자동항해 중이다.</summary>
    private bool _hasHeadingTarget;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private TimeSpan _lastFrame;
    private bool _spriteReady;

    /// <summary>배 그림을 올릴 때 쓰는 임시 자리(BGRA). 프레임마다 새로 잡지 않으려고 둔다.</summary>
    private readonly uint[] _spriteBuf = new uint[GameShipReader.SpriteSize];

    /// <summary>지난번에 올린 색인 그림. 같은 그림이면 다시 올리지도, 다시 그리지도 않는다.</summary>
    private byte[]? _lastIndices;

    /// <summary>텍스처에 올라가 있는 그림이 무엇인지. 같으면 게임 메모리를 읽지도 않는다.</summary>
    /// <summary>
    /// 지금 올려 둔 그림이 무엇인지. 같은 열쇠면 다시 올리지 않는다.
    /// </summary>
    /// <remarks>
    /// <see cref="ShipSprites.Generation"/> 이 열쇠에 든다 — 배를 사거나 기함을 바꾸면
    /// 뱃머리는 그대로인 채 그림 벌만 갈리는데, 그 낌새가 없으면 옛 배가 그대로 떠 있는다.
    /// </remarks>
    private (int Heading, bool OnLand, bool FromGame, int WalkPhase, int Skin)? _spriteKey;

    // 지난번에 실제로 그려 낸 값. 그대로면 이번 프레임은 건너뛴다.
    private (double X, double Y) _drawnOrigin;
    private (float X, float Y, float W, float H) _drawnShip, _drawnAnchor;

    /// <summary>지난 프레임에 그린 물결 무늬 자리. 이것이 그대로면 다시 그릴 것이 없다.</summary>
    private int _drawnFlow = -1;

    /// <summary>다음 프레임은 값이 같아도 반드시 그려야 하는지. 창 크기·그림이 바뀌면 선다.</summary>
    private bool _dirty = true;

    /// <summary>
    /// 화면이 가려졌는지(모니터를 끄거나 화면을 잠갔을 때). 이때 Present 는 내보내지도, vsync 를 기다리지도 않고
    /// 곧장 돌아온다. 그래도 계속 그리면 소비되지 않은 프레임의 Map(WriteDiscard) 버퍼를 드라이버가 끝없이 새로 잡아
    /// 밤새 수십 GB 를 먹었다(제보: 켜 두고 잔 사이 38GB). 가려진 동안은 그리지 않고 시험 Present 로 돌아오기만 기다린다.
    /// </summary>
    private bool _occluded;

    /// <summary>장치를 잃어(DXGI_ERROR_DEVICE_REMOVED 등) Present 가 실패했는지. 그 뒤로는 그리지 않는다.</summary>
    private bool _presentFailed;

    private const int DxgiStatusOccluded = 0x087A0001;

    /// <summary>
    /// 참이면 배가 서 있는다. 물음창이 떠 있는 동안 계속 나아가지 않게 하려고 둔다 —
    /// 모달 창을 띄워도 CompositionTarget.Rendering 은 그대로 돈다.
    /// </summary>
    public bool Paused { get; set; }

    /// <summary>
    /// 배(말)를 옮긴 <b>걸음 수</b>. 원본의 항해 고리 한 바퀴에 맞먹는다.
    /// </summary>
    /// <remarks>
    /// 원본은 고리를 한 바퀴 돌 때마다 발밑 칸의 눈금을 하나 붙이고
    /// (<c>0x0048EF7D</c>) 마흔여덟 눈금이 하루다. 그 고리 한 바퀴가 여기서는
    /// <see cref="TickSeconds"/> 짜리 걸음 하나라, 날을 세는 쪽이 이 수를 본다.
    /// 멎어 있거나 닻을 내렸으면 안 오른다 — 원본도 그때는 고리가 안 돈다.
    /// </remarks>
    public long Steps { get; private set; }

    /// <summary>
    /// 고리를 돈 횟수 — <b>닻을 내렸든 안 움직였든</b> 틱마다 는다. 날이 가는 눈금은
    /// 여기에 매인다(<c>0x0048EF64</c> 의 <c>0x0044AF90</c> 이 조건 없이 돈다).
    /// </summary>
    public long Ticks { get; private set; }

    /// <summary>커서를 따라 배를 몬다. 끄면 게임 함대 자리를 그대로 따라간다.</summary>
    public bool SteerWithMouse { get; set; } = true;

    /// <summary>
    /// 커서 조타가 <b>깨어 있는지</b>(<c>this+0x104</c>). 왼쪽 클릭에서만 켜지고
    /// (<c>0x0048B080</c>), 승선하면 꺼진다(<c>0x0048B5F6</c>). 꺼져 있으면 커서 쪽으로
    /// 뱃머리를 안 돌린다(<c>0x0048ECC2</c> 의 <c>je</c>).
    /// </summary>
    public bool SteerArmed { get; set; }

    /// <summary>
    /// <b>커서 쪽 길찾기 보정</b>이 드는지 — 항해사(부하 자리 1)가 있고 나침반(아이템 <c>0x21</c>)을
    /// 지녔을 때만이다(<c>0x0048ECEF</c>~<c>0x0048ED13</c>). 켜져 있으면 커서 칸으로 곧장 뱃머리를
    /// 돌리지 않고, 바닷길을 찾아 <b>첫 길목</b> 쪽으로 돌린다(<c>0x0048EE2E</c>).
    /// </summary>
    public bool PathAssist { get => TestPathAssist ?? _pathAssist; set => _pathAssist = value; }

    private bool _pathAssist;

    /// <summary>화면 밖 시험(<c>CDS_DIALOG=steer</c>)이 길찾기 보정을 켜거나 끈 채로 둔다. null 이면 창이 정한 대로다.</summary>
    public bool? TestPathAssist { get; set; }

    /// <summary>
    /// 화면 밖 시험(<c>CDS_DIALOG=steer</c>, 버그 리포트 #50) — 커서 대신 이 칸을 가리킨다. 화면 밖 창은 활성이 안 돼
    /// 커서가 배를 못 몰므로, 커서가 그 칸 위에 있고 조타가 깨어 있는 것처럼 친다. null 이면 커서 그대로다.
    /// </summary>
    public (double X, double Y)? TestCursorCell { get; set; }

    /// <summary>화면 밖 시험(<c>CDS_DIALOG=steer</c>)이 걸음에 곱하는 값 — 바람이 약한 1월에도 빠른 배를 흉내 낸다. 여느 때는 1.</summary>
    public double TestStepScale { get; set; } = 1;

    /// <summary>화면 밖 시험이 적는 배 상태 — 자리(소수) · 뱃머리 · 바라는 쪽 · 막힘 · 닻 · 바라보는 자리 · 걸음 · 도는 원.</summary>
    public string SteerStateForTest =>
        $"배 {_shipX:0.00},{_shipY:0.00} · 뱃머리 {_heading} → {_desired} · 막힘 {_blocked} · 닻 {_anchored}"
        + $" · 목표 {_targetX:0.00},{_targetY:0.00} · 걸음 {LastStep:0.00} · 원 {TurnRadiusCells:0.00}";

    /// <summary>길찾기 보정이 마지막으로 셈한 배 칸 · 커서 칸과 그 첫 길목.</summary>
    private (int X, int Y, int ToX, int ToY) _assistFrom = (int.MinValue, int.MinValue, int.MinValue, int.MinValue);
    private (double X, double Y)? _assistStep;

    /// <summary>
    /// 뱃머리를 그 쪽(16방위)으로 <b>곧장</b> 세우고 다시 나아간다 — 숫자판 조타다
    /// (<c>0x0048B04E</c>: 표 <c>0x005696EC[글쇠]</c> 를 <c>0x005B63CC</c> 에 박고
    /// 닻 <c>0x005B3A00</c> 을 0 으로, 커서 조타 <c>+0x104</c> 를 0 으로 둔다).
    /// </summary>
    public void SteerTo(int heading)
    {
        _desired = heading & 0xF;
        _making = true;
        _anchored = false;
        SteerArmed = false;
    }

    /// <summary>
    /// 도시에 들어가 있는지. 참이면 지도 위에 남색 막을 씌운다 — 색을 칠하는 것이 아니라
    /// 지도가 그 밑으로 비쳐 보인다(원본도 그렇다).
    /// </summary>
    public bool InCity
    {
        get => _inCity;
        set
        {
            if (_inCity == value) return;
            _inCity = value;
            ApplyCover();
        }
    }

    private bool _inCity;

    /// <summary>
    /// 사건이 도는 동안 지도를 <b>같은 남색으로 덮는다</b>.
    /// </summary>
    /// <remarks>
    /// 발견 대본이 도는 내내 게임 화면이 파래진다 — 뭍의 모래빛까지 통째로 남빛이 된다.
    /// 원본은 팔레트를 갈아 끼우는 것이고, 우리는 도시에 들어갈 때 쓰는 그 덮개를 그대로
    /// 쓴다.
    ///
    /// <b>WPF 로는 못 덮는다.</b> 이 칸은 <see cref="System.Windows.Interop.HwndHost"/> 라
    /// 자식 창(D3D 스왑체인)이 WPF 그림 위에 뜬다 — 그 위에 사각형을 얹어 봐야 밑에
    /// 깔릴 뿐이다(좌표 상자도 그래서 제 창에 띄운다). 그리는 쪽에서 섞어야 한다.
    /// </remarks>
    public bool Shaded
    {
        get => _shaded;
        set
        {
            if (_shaded == value) return;
            _shaded = value;
            ApplyCover();
        }
    }

    private bool _shaded;

    /// <summary>덮개를 지금 상태에 맞춘다. 도시에 들어갔거나 사건이 도는 동안 덮는다.</summary>
    private void ApplyCover()
    {
        // 게임 화면에서 뽑은 남색. 짙기는 지도가 비쳐 보이는 만큼만 준다.
        _renderer.Cover = _inCity || _shaded
            ? (0x24 / 255f, 0x37 / 255f, 0x5B / 255f, 0.72f)
            : default;
        _dirty = true;
    }

    /// <summary>
    /// 참이면 바다 명령(닻·상륙·출항·배 놓기·조종)을 받지 않는다. 도시 화면이 떠 있는
    /// 동안이 그렇다 — 원본도 도시에 들어가면 함대 명령 대신 도시 커맨드만 낸다.
    /// 막는 곳을 창이 아니라 여기에 둔 것은, 지도를 만지는 길이 여럿이라
    /// (마우스·커맨드 창·조작 줄) 부르는 쪽마다 검사를 흩어 놓으면 하나씩 새기 때문이다.
    /// </summary>
    public bool SeaBlocked => _inCity;

    public string Status { get; private set; } = "";

    /// <summary>다음 프레임을 그린 뒤 넘겨받을 곳(<see cref="GrabNextFrame"/>). 없으면 null.</summary>
    private Action<byte[], int, int>? _grab;

    /// <summary>
    /// 다음 프레임을 <b>반드시</b> 그리고, Present 앞에서 백버퍼를 내려받아 넘긴다(BGRA, 스왑체인 실픽셀 · 줄 틈 없음).
    /// 화면 밖 시험의 스냅샷(<c>OffscreenHarness</c>)이 쓴다. 못 읽으면 빈 배열과 0 · 0 이다.
    /// 지도가 안 돌고 있으면(타이틀 화면) 끝내 안 불린다 — 부르는 쪽이 기다림을 끊는다.
    /// </summary>
    public void GrabNextFrame(Action<byte[], int, int> done)
    {
        _grab = done;
        _dirty = true;
    }

    /// <summary>Present 까지 마친 프레임 수. 진짜 그려지고 있는지 밖에서 볼 때 쓴다.</summary>
    public long FrameCount { get; private set; }

    /// <summary>스왑체인을 걸다 난 문제. 없으면 빈 문자열.</summary>
    public string SwapChainError { get; private set; } = "";

    /// <summary>
    /// 지금 배가 있는 위도·경도. 칸 좌표를 도로 바꾼 것이다 —
    /// 가로 2500칸이 경도 -180~180, 세로 1250칸이 위도 90~-90 에 그대로 대응한다.
    /// </summary>
    public (double Lat, double Lon) ShipLatLon => (
        90.0 - _shipY * 180.0 / WorldMapRenderer.CellH,
        _shipX * 360.0 / WorldMapRenderer.UnfoldedW - 180.0);

    /// <summary>
    /// <b>함대</b>의 위도 · 경도 — 바다면 배 자리, 뭍에 올라 있으면 대 둔 배 자리다(<see cref="SeaSpot"/>). 대 둔 배를 모르면 지금 자리.
    /// 함대정보의 「함대좌표」가 쓴다 — 예전에는 뭍에서 탐험대 자리가 떴다(버그 리포트 #90).
    /// </summary>
    public (double Lat, double Lon) FleetLatLon => SeaSpot is var (x, y)
        ? (90.0 - y * 180.0 / WorldMapRenderer.CellH, x * 360.0 / WorldMapRenderer.UnfoldedW - 180.0)
        : ShipLatLon;

    /// <summary>지금 스왑체인 크기(화면 실픽셀).</summary>
    public (int W, int H) SurfaceSize => (_pixelW, _pixelH);

    /// <summary>
    /// 게임 한 점이 화면 실픽셀 몇 개인지 — 구름을 그리는 셈(<see cref="UpdateClouds"/>)과 같이
    /// 칸 하나를 16점으로 친다.
    /// </summary>
    public double GamePixelScale => 1.0 / (_cellsPerPixel * GamePixelsPerCell);

    /// <summary>
    /// 배(뭍이면 말) 그림 한가운데가 스왑체인 어디에 있는지(실픽셀). 배 자리를 모르면 null.
    /// </summary>
    /// <remarks>그리는 자리(<see cref="SpriteRectAt"/>)와 같은 셈이다.</remarks>
    public Point? ShipOnSurface => _shipKnown && _pixelW > 0 && _pixelH > 0
        ? new Point(_pixelW / 2.0 + WrapDx(_shipX - _centerX) / _cellsPerPixel,
                    _pixelH / 2.0 + (_shipY - _centerY) / _cellsPerPixel)
        : null;

    /// <summary>배가 화면 밖으로 나가지 않게 따라다닐지.</summary>
    public bool Follow
    {
        get => _follow;
        set => _follow = value;
    }

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        _hwnd = CreateWindowExW(0, WndClass, null, WsChild | WsVisible | 0x04000000 /* WS_CLIPSIBLINGS */, 0, 0, 1, 1,
                                hwndParent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
            throw new InvalidOperationException(
                $"함대 창의 자식 창을 만들지 못했습니다 (Win32 {Marshal.GetLastWin32Error()})");
        DragAcceptFiles(_hwnd, true);
        return new HandleRef(this, _hwnd);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        CompositionTarget.Rendering -= OnFrame;
        _backBufferView?.Dispose();
        _swapChain?.Dispose();
        _renderer.Dispose();
        _ship.Dispose();
        if (_hwnd != IntPtr.Zero) { DestroyWindow(_hwnd); _hwnd = IntPtr.Zero; }
    }

    /// <summary>운하 자리들의 원래 지도 낱말 — 모드를 끌 때 되돌린다.</summary>
    private int[]? _canalOriginal;

    /// <summary>
    /// 모드 「수에즈 운하」 · 「파나마 운하」를 켜고 끈 것을 곧바로 지도에 들인다 — 운하 칸을 되돌리고 다시 뚫은 뒤, 지도와 그 지도에서 지은
    /// 표(수심 · 타일 부류 · 물 색)를 다시 건다. 판을 다시 열지 않아도 된다.
    /// </summary>
    public void RefreshCanals()
    {
        if (_world == null || _canalOriginal == null) return;
        Engine.Sea.Canals.Restore(_world, _canalOriginal);
        Engine.Sea.Canals.Apply(_world, _terrain);
        Engine.Sea.SeaPathfinder.Forget(_world);
        _routes.Open(_world);   // 지도가 바뀌었다 — 적어 둔 바닷길은 그 지도의 것만 쓴다
        _renderer.UpdateWorld(_world);
        if (_renderer.SeaDepthReady && BuildSeaDepth() is { } depth) _renderer.SetSeaDepth(depth);
        if (_renderer.TileKindsReady && BuildTileKinds() is { } kinds) _renderer.SetTileKinds(kinds);
        if (_renderer.WaterPaletteReady && BuildWaterPalette() is { } water) _renderer.SetWaterPalette(water);
        // 운하 자리는 대항해시대4 그림에선 육지라 원본 그림으로 돌린다 — 칸 표를 다시 짓는다.
        if (_renderer.Dk4ArtReady && Dk4MapArt.Open() is { } art)
        {
            var (cells, sea, land) = art.Plan(_world, _terrain);
            _renderer.SetDk4Cells(cells, sea, land);
        }
        _dirty = true;
    }

    /// <summary>WORLD.CDS / OCEAN.CDS 를 올리고 스왑체인을 건다. 실패하면 까닭을 남기고 false.</summary>
    public bool Start(string gameDir)
    {
        _gameDir = gameDir;
        // 편집기에서 고친 지도(asset/cds/WORLD.CDS)가 있으면 그것을 먼저 쓴다.
        var world = WorldMapRenderer.LoadWorldData(CdsAssetPath.Resolve(gameDir, "WORLD.CDS"));
        if (world == null) { Status = "WORLD.CDS 를 읽지 못했습니다"; return false; }
        _world = world;

        // 도시 어귀를 가리려면 도시가 앉은 칸과 차지하는 칸 수가 있어야 한다.
        _cities = CityExeTable.Open(gameDir);

        // 칸을 지날 수 있는지는 게임 표가 가른다. 못 읽으면 옛 어림으로 물러선다.
        _terrain = TerrainTable.Open(gameDir);
        // 모드 「수에즈 운하」 · 「파나마 운하」 — 지협에 바닷길을 뚫는다. 그림 · 통행 · 길찾기가 다 이 지도 낱말을 본다.
        // 원래 칸을 들고 있다가 모드를 끄면 되돌린다(RefreshCanals).
        _canalOriginal = Engine.Sea.Canals.Capture(_world);
        Engine.Sea.Canals.Apply(_world, _terrain);
        _routes.Open(_world);
        if (_terrain == null)
            System.Diagnostics.Debug.WriteLine($"[WorldMap] 지형표 없음: {TerrainTable.LastError}");

        var ocean = OceanTiles.LoadFromDirectory(gameDir);
        if (ocean == null) { Status = $"OCEAN.CDS 를 읽지 못했습니다 ({OceanTiles.LastError})"; return false; }
        _ocean = ocean;   // 고해상도 바다의 물 색 표를 지을 때 다시 본다

        _renderer.Initialize(world, ocean);

        // 닻. 배 그림과 같은 48x48 이라 배가 놓일 자리에 그대로 겹치면 된다.
        var anchorSprite = AnchorSprite.LoadFromDirectory(gameDir);
        if (anchorSprite == null)
            System.Diagnostics.Debug.WriteLine($"[WorldMap] 닻 없음: {AnchorSprite.LastError}");
        else
        {
            _anchorPixels = [.. anchorSprite.Pixels];    // 덧그림을 나눠 쓰므로 들고 있는다
            _renderer.SetOverlay(_anchorPixels);
        }

        // 바람·해류. 못 열어도 지도는 그대로 돈다 — 물결이 안 일고 화살표가 안 나올 뿐이다.
        _wind = WindTable.Open(gameDir);
        if (_wind == null)
            System.Diagnostics.Debug.WriteLine($"[WorldMap] 바람표 없음: {WindTable.LastError}");
        else
            _renderer.SetRippleTiles(_wind.BuildRippleTiles(_terrain));

        // 구름. 없으면 안 뜰 뿐 나머지는 그대로 돈다.
        var clouds = CloudSprites.LoadFromDirectory(gameDir);
        if (clouds == null)
            System.Diagnostics.Debug.WriteLine($"[WorldMap] 구름 없음: {CloudSprites.LastError}");
        else
            _renderer.SetCloudSprites(clouds.Bgra);

        // 배는 리스본 앞바다에서 시작한다.
        var (sx, sy) = LisbonStart();
        _shipX = _targetX = sx;
        _shipY = _targetY = sy;
        _centerX = sx;
        _centerY = sy;
        _shipKnown = true;

        _ready = true;
        CompositionTarget.Rendering += OnFrame;
        return true;
    }

    private void EnsureSwapChain(int w, int h)
    {
        if (_hwnd == IntPtr.Zero || w <= 0 || h <= 0) return;
        if (_swapChain != null && _pixelW == w && _pixelH == h) return;
        try
        {
            EnsureSwapChainCore(w, h);
            SwapChainError = "";
        }
        catch (Exception ex)
        {
            // 화면을 못 걸면 지도가 빈 채로 선다 — 까닭을 상태 줄에 적고, 한 번은 통계에도 남긴다.
            if (SwapChainError.Length == 0) PlayStats.Error(ex);
            SwapChainError = ex.Message;
            Status = $"그래픽 화면을 열지 못했습니다 — {ex.Message}";
        }
    }

    private void EnsureSwapChainCore(int w, int h)
    {

        _backBufferView?.Dispose();
        _backBufferView = null;

        if (_swapChain == null)
        {
            using var dxgiDevice = _renderer.Device.QueryInterface<IDXGIDevice>();
            using var adapter = dxgiDevice.GetAdapter();
            using var factory = adapter.GetParent<IDXGIFactory2>();
            // 새 방식(Flip)부터 걸어 보고, 장치나 드라이버가 못 받으면 옛 방식으로 물러선다 — 못 걸면 지도가 빈 채로 선다.
            (SwapEffect Effect, Scaling Scaling, uint Buffers)[] ways =
            [
                (SwapEffect.FlipDiscard, Scaling.None, 2),
                (SwapEffect.FlipSequential, Scaling.Stretch, 2),
                (SwapEffect.Discard, Scaling.Stretch, 1),
            ];
            for (int i = 0; i < ways.Length && _swapChain == null; i++)
            {
                var desc = new SwapChainDescription1
                {
                    Width = (uint)w,
                    Height = (uint)h,
                    Format = Format.B8G8R8A8_UNorm,
                    BufferCount = ways[i].Buffers,
                    BufferUsage = Usage.RenderTargetOutput,
                    SampleDescription = new SampleDescription(1, 0),
                    SwapEffect = ways[i].Effect,
                    Scaling = ways[i].Scaling,
                };
                try { _swapChain = factory.CreateSwapChainForHwnd(_renderer.Device, _hwnd, desc); }
                catch when (i < ways.Length - 1) { }
            }
        }
        else
        {
            // 버퍼 수 0 은 「지금 그대로」다 — 물러선 방식은 한 장이다.
            _swapChain.ResizeBuffers(0, (uint)w, (uint)h, Format.B8G8R8A8_UNorm, SwapChainFlags.None);
        }

        using var back = _swapChain.GetBuffer<ID3D11Texture2D>(0);
        _backBufferView = _renderer.Device.CreateRenderTargetView(back);
        _pixelW = w;
        _pixelH = h;
        _dirty = true;   // 새 백버퍼는 비어 있다 — 값이 같아도 한 번은 그려야 한다
    }

    /// <summary>
    /// 자식 창이 지워졌으면(가려졌다 드러나거나 창을 옮겼을 때) 한 번은 다시 그린다.
    /// 값이 그대로라고 건너뛰면 지워진 자리가 그대로 남는다.
    /// </summary>
    protected override IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmPaint = 0x000F, WmDropFiles = 0x0233;
        if (msg == WmPaint) _dirty = true;
        if (msg == WmDropFiles)
        {
            var files = new List<string>();
            uint count = DragQueryFileW(wParam, 0xFFFFFFFF, null, 0);
            for (uint i = 0; i < count; i++)
            {
                var path = new System.Text.StringBuilder((int)DragQueryFileW(wParam, i, null, 0) + 1);
                DragQueryFileW(wParam, i, path, (uint)path.Capacity);
                files.Add(path.ToString());
            }
            DragFinish(wParam);
            handled = true;
            // 고리 밖에서 알린다 — 받는 쪽이 확인 창을 띄워도 WndProc 안에서 막히지 않게.
            if (files.Count > 0) Dispatcher.BeginInvoke(() => FilesDropped?.Invoke([.. files]));
            return IntPtr.Zero;
        }
        return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        if (!_ready || _hwnd == IntPtr.Zero) return;

        var dpi = VisualTreeHelper.GetDpi(this);
        int w = (int)Math.Round(ActualWidth * dpi.DpiScaleX);
        int h = (int)Math.Round(ActualHeight * dpi.DpiScaleY);
        EnsureSwapChain(w, h);
        if (_backBufferView == null) return;

        var now = _clock.Elapsed;
        double dt = Math.Min((now - _lastFrame).TotalSeconds, 0.1);   // 창이 멈췄다 살아나도 튀지 않게
        _lastFrame = now;

        int flowKey = UpdateFlow(dt);

        // 커서를 칸 좌표로 옮기려면 이번 프레임의 원점이 필요하다. 배를 옮기기 전 값으로 잡는다.
        var origin = (_centerX - w / 2.0 * _cellsPerPixel, _centerY - h / 2.0 * _cellsPerPixel);
        _lastOrigin = origin;
        _lastDpiX = dpi.DpiScaleX;
        _lastDpiY = dpi.DpiScaleY;
        UpdateShip(dt, origin, dpi.DpiScaleX, dpi.DpiScaleY);

        // 배를 따라간다 — 가장자리에 다가왔을 때만 화면을 넘긴다.
        if (_follow && _shipKnown) FollowShip(w, h);
        origin = (_centerX - w / 2.0 * _cellsPerPixel, _centerY - h / 2.0 * _cellsPerPixel);

        var rect = ShowShip && _shipKnown && _spriteReady
                       ? CenteredFollow ? SpriteRectAt(_centerX, _centerY, origin) : SpriteRectAt(_shipX, _shipY, origin)
                                             : (0f, 0f, 0f, 0f);

        // 덧그림 한 장을 두 가지로 나눠 쓴다. 둘이 같이 뜰 일은 없다 — 상륙하면 닻이 풀린다.
        //   정박 중  닻. 그림이 배와 같은 48x48 이고 그 안에서 왼쪽 아래에만 찍혀 있으므로
        //           배와 같은 자리에 겹치면 원본처럼 배 왼쪽 아래에 걸린다.
        //   뭍에 있을 때  대 둔 배. 어디로 상륙했는지 그 자리에 남는다.
        var overlay = (0f, 0f, 0f, 0f);
        if (ShowShip && _anchored && !_onLand && _shipKnown && _spriteReady) overlay = rect;
        else if (ShowShip && _onLand && _moored && !HidesPortShip) overlay = SpriteRectAt(_mooredX, _mooredY, origin);
        SyncOverlaySprite();

        // 남의 배가 옮겨 앉았으면 다시 그려야 한다. 자리가 그대로면 아무 일도 없다 —
        // 사람은 하루에 한 걸음이라 예순 프레임 가운데 쉰아홉은 같은 그림이다.
        if (SyncFolk(origin, w, h)) _dirty = true;

        // 자동항해 항로. 마디 자리는 고정된 칸이라 원점이 그대로면 화면 자리도 그대로다.
        SyncRoute(origin);

        // 항적은 배 뒤로 벌어지며 스러지고 배는 출렁이므로, 켜 둔 동안에는 바다 효과처럼 프레임마다 다시 그린다.
        bool wake = SyncWake(dt, origin, now.TotalSeconds);

        // 바다 입체 효과를 켜 두면 물결이 흐르므로 프레임마다 다시 그린다. 대항해시대4 그림의 바다도 잔물결이 흐른다.
        if (_renderer.SeaEffect || _renderer.HiResSea || _renderer.Dk4Art || wake)
        {
            _renderer.SeaTime = (float)now.TotalSeconds;
            _dirty = true;
        }

        // 지난 프레임과 똑같으면 그리지 않는다. 배는 0.1초에 한 걸음씩 옮기고 지도는
        // 가장자리에 닿아야 넘어가므로, 60fps 로 도는 동안 거의 다 같은 그림이다.
        if (!_dirty && origin == _drawnOrigin && rect == _drawnShip && overlay == _drawnAnchor
            && flowKey == _drawnFlow) return;

        if (_presentFailed) return;
        if (_occluded)
        {
            // 시험 Present 는 그림을 내보내지 않고 지금 보이는지만 알려 준다.
            if (_swapChain!.Present(0, PresentFlags.Test).Code == DxgiStatusOccluded) return;
            _occluded = false;
        }

        _renderer.RenderTo(_backBufferView, w, h, origin, (_cellsPerPixel, _cellsPerPixel), rect, overlay);
        // 화면 밖 시험의 스냅샷 — Present 앞에서 백버퍼를 내려받는다(Flip 방식은 Present 뒤 백버퍼 값이 정해져 있지 않다).
        if (_grab is { } grab)
        {
            _grab = null;
            byte[] pixels = [];
            try
            {
                using var back = _swapChain!.GetBuffer<ID3D11Texture2D>(0);
                pixels = _renderer.ReadBack(back, w, h);
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[WorldMap] 스냅샷 실패: {ex.Message}"); }
            grab(pixels, pixels.Length > 0 ? w : 0, pixels.Length > 0 ? h : 0);
        }
        var presented = _swapChain!.Present(1, PresentFlags.None);
        if (presented.Code == DxgiStatusOccluded)
        {
            // 그린 것이 안 나갔다 — 다시 보이면 한 번은 그려야 한다.
            _occluded = true;
            _dirty = true;
            return;
        }
        if (presented.Failure)
        {
            _presentFailed = true;
            var ex = new InvalidOperationException($"Present 실패 0x{presented.Code:X8}");
            PlayStats.Error(ex);
            Status = $"그래픽 장치를 잃었습니다 — 다시 켜 주세요 (0x{presented.Code:X8})";
            return;
        }
        _drawnOrigin = origin;
        _drawnShip = rect;
        _drawnAnchor = overlay;
        _drawnFlow = flowKey;
        _dirty = false;
        FrameCount++;
    }

    // ── 남의 배 ─────────────────────────────────────────────────────────────

    /// <summary>
    /// 지도에 함께 낼 사람들 — 세계 칸 자리와 뱃머리(16방위), 그리고 인물 번호다.
    /// </summary>
    /// <remarks>
    /// 누가 어디 있는지는 <c>PersonWorld</c> 가 안다. 여기서는 <b>받아서 그리기만</b> 한다 —
    /// 지도는 인물 표를 모르는 편이 낫다. 원본도 지도 객체가 인물 배열을 훑어 가까운
    /// 열여섯을 채운다(<c>0x00426790</c>).
    /// </remarks>
    /// <remarks>Skin 은 그 사람 기함의 배 그림 벌(0 코구 · 1 카라벨 · 2 카락 · 3 갤리온)이다.</remarks>
    public Func<IReadOnlyList<(double X, double Y, int Heading, int Person, int Skin)>>? FolkAt { get; set; }

    /// <summary>이번 프레임에 실제로 그린 사람들 — 가까운 차례다.</summary>
    private readonly List<(double X, double Y, int Heading, int Person, int Skin)> _folk = [];

    private readonly MapD3DRenderer.FolkDraw[] _folkDraw =
        new MapD3DRenderer.FolkDraw[MapD3DRenderer.MaxFolk];

    private bool _folkArtReady;

    /// <summary>
    /// 남의 그림을 한 번 올린다 — 배는 벌마다 여덟 장(북 · 북서 · 서 … 북동), 말은 넉 장(북 · 서 · 남 · 동)이다.
    /// </summary>
    /// <remarks>
    /// 내 배·말과 같은 <c>asset/ship</c> 벌을 쓴다. 원본도 남의 배를 따로 그리지 않고 내 것과 같은
    /// 그림 벌(바다 <c>0x00569FE4</c> · 뭍 <c>0x00569FE8</c>)을 쓴다.
    /// </remarks>
    private void UploadFolkSprites()
    {
        if (_folkArtReady) return;

        int one = MapD3DRenderer.FolkSize * MapD3DRenderer.FolkSize;
        var atlas = new uint[one * MapD3DRenderer.FolkFrames];

        // 앞 서른두 장이 배 벌 넷(벌마다 16방위의 짝수 여덟 쪽)이고, 그 뒤가 말이다 — 북(0) · 서(4) · 남(8) · 동(12)
        // 마다 걸음 여덟 장씩 서른두 장(걷는 그림이 없으면 선 그림 한 장이 여덟 번 든다).
        for (int i = 0; i < MapD3DRenderer.FolkFrames; i++)
        {
            int step = i - MapD3DRenderer.FolkLandFrame;
            bool land = step >= 0;
            int heading = land ? step / MapD3DRenderer.FolkLandPhases * 4 : i % MapD3DRenderer.FolkWays * 2;
            var frame = land ? ShipSprites.Frame(heading, onLand: true, step % MapD3DRenderer.FolkLandPhases)
                             : ShipSprites.SkinFrame(i / MapD3DRenderer.FolkWays, heading) ?? ShipSprites.Frame(heading);
            if (frame.Length != one) return;                 // 그림 벌이 아직 안 열렸다
            frame.CopyTo(atlas.AsSpan(i * one));
        }

        _renderer.SetFolkSprites(atlas);
        _folkArtReady = true;
    }

    /// <summary>
    /// 가까운 사람 열여섯을 골라 화면 자리로 옮긴다.
    /// </summary>
    /// <remarks>
    /// 원본은 인물 번호 차례로 앞에서 열여섯을 채우는데, 우리는 <b>가까운 차례</b>로 고른다 —
    /// 화면에 든 사람이 번호가 커서 밀리면 눈에 안 보여 이상하다.
    /// </remarks>
    /// <returns>지난 프레임과 <b>달라졌으면</b> 참 — 그때만 다시 그린다.</returns>
    private bool SyncFolk((double X, double Y) origin, int w, int h)
    {
        int was = _folkShown;
        _folk.Clear();
        _folkShown = 0;

        if (FolkAt == null) { _renderer.SetFolk([]); return was > 0; }

        UploadFolkSprites();
        if (!_folkArtReady) { _renderer.SetFolk([]); return was > 0; }

        // 화면에 든 것만 본다. 가장자리 한 칸은 그림이 걸쳐 보이도록 넉넉히 둔다.
        double left = origin.X - FolkMargin, top = origin.Y - FolkMargin;
        double right = origin.X + w * _cellsPerPixel + FolkMargin;
        double bottom = origin.Y + h * _cellsPerPixel + FolkMargin;

        foreach (var one in FolkAt())
        {
            double x = Fold(one.X, origin.X);
            if (x < left || x > right || one.Y < top || one.Y > bottom) continue;
            _folk.Add((x, one.Y, one.Heading, one.Person, one.Skin));
        }

        if (_folk.Count > MapD3DRenderer.MaxFolk)
        {
            _folk.Sort((a, b) => Near(a).CompareTo(Near(b)));
            _folk.RemoveRange(MapD3DRenderer.MaxFolk, _folk.Count - MapD3DRenderer.MaxFolk);
        }

        float size = (float)(3.0 / _cellsPerPixel);
        float scale = size / MapD3DRenderer.FolkSize;
        bool moved = was != _folk.Count;

        for (int i = 0; i < _folk.Count; i++)
        {
            var one = _folk[i];
            // 16방위 → 바다면 그 사람 기함 벌의 여덟 장에서 고른다. 뭍 칸에 서 있으면 말 넉 장으로
            // 내린다(0x0048A799) — 대각은 내 말처럼 가까운 쪽으로 돌린다.
            int frame = FolkOnLand(one.X, one.Y)
                ? MapD3DRenderer.FolkLandFrame + (((one.Heading + 1) & 0xF) >> 2) * MapD3DRenderer.FolkLandPhases + FolkStep(one)
                : Math.Clamp(one.Skin, 0, MapD3DRenderer.FolkSkins - 1) * MapD3DRenderer.FolkWays + ((one.Heading & 0xF) >> 1);

            var draw = new MapD3DRenderer.FolkDraw(
                (float)((one.X - origin.X) / _cellsPerPixel - size / 2),
                (float)((one.Y - origin.Y) / _cellsPerPixel - size / 2),
                frame,
                scale);

            if (!draw.Equals(_folkDraw[i])) moved = true;
            _folkDraw[i] = draw;
        }
        _folkShown = _folk.Count;

        if (moved) _renderer.SetFolk(_folkDraw.AsSpan(0, _folkShown));
        return moved;
    }

    /// <summary>지난 프레임에 그린 남의 배 수.</summary>
    private int _folkShown;

    /// <summary>사람마다 지난번 자리와 걸음 번호 — 자리가 옮겨질 때마다 한 걸음 는다.</summary>
    private readonly Dictionary<int, (double X, double Y, int Phase)> _folkSteps = [];

    /// <summary>
    /// 그 사람의 걸음 번호. 내 말(<see cref="_walkPhase"/>)처럼 <b>움직일 때만</b> 늘어, 선 말은 다리도 선다.
    /// </summary>
    private int FolkStep((double X, double Y, int Heading, int Person, int Skin) one)
    {
        // 접힌 자리(Fold)는 화면을 따라 세계 폭만큼 뛰므로 접기 전 값으로 견준다.
        double wide = WorldMapRenderer.UnfoldedW;
        double x = ((one.X % wide) + wide) % wide;
        if (!_folkSteps.TryGetValue(one.Person, out var was)) was = (x, one.Y, 0);
        else if (was.X != x || was.Y != one.Y) was = (x, one.Y, (was.Phase + 1) % MapD3DRenderer.FolkLandPhases);
        _folkSteps[one.Person] = was;
        return was.Phase;
    }

    /// <summary>
    /// 그 사람이 뭍 칸에 서 있는지 — 원본은 부류가 2 이상이면 배 대신 말을 그린다.
    /// </summary>
    /// <remarks>
    /// 원본의 <c>0x0048A794</c> 가 자리를 열여섯으로 나눠 칸을 잡고 <c>0x00426710</c> 으로 부류를
    /// 본 뒤 <c>cmp eax, 2 / jge</c> 로 가른다. 부류표를 못 열었으면 뱃길 판정으로 물러선다.
    /// </remarks>
    private bool FolkOnLand(double cellX, double cellY)
    {
        if (_terrain != null && _world != null)
            return _terrain.ClassOfCell(CellValue(cellX, cellY)) >= 2;
        return IsLand(cellX, cellY);
    }

    /// <summary>화면 밖 몇 칸까지 그릴지 — 그림이 세 칸이라 그 반이면 넉넉하다.</summary>
    private const double FolkMargin = 3;

    /// <summary>내 배에서 그 사람까지 칸 거리의 제곱.</summary>
    private double Near((double X, double Y, int Heading, int Person, int Skin) one)
    {
        double dx = one.X - _shipX, dy = one.Y - _shipY;
        return dx * dx + dy * dy;
    }

    /// <summary>세계가 감기므로 화면 쪽으로 당겨 놓는다 — 동경 180도를 넘어도 이어 보인다.</summary>
    private static double Fold(double x, double originX)
    {
        double w = WorldMapRenderer.UnfoldedW;
        while (x - originX < -w / 2) x += w;
        while (x - originX > w / 2) x -= w;
        return x;
    }

    /// <summary>
    /// 내 배에서 <paramref name="radiusCells"/> 칸 안(경계 포함)에 든 사람들의 번호.
    /// </summary>
    /// <remarks>
    /// 지금 그리고 있는 사람들 가운데서 고른다 — 원본도 화면 열여섯 칸에 든 사람만 잰다
    /// (<c>0x0048C049</c>).
    /// </remarks>
    public List<int> FolkWithin(double radiusCells)
    {
        var got = new List<int>();
        double limit = radiusCells * radiusCells;
        foreach (var one in _folk)
            if (Near(one) <= limit) got.Add(one.Person);
        return got;
    }

    /// <summary>
    /// 칸 좌표에 48x48 그림 한 장이 놓일 화면 사각형. 원본에서 한 칸이 16점이니 세 칸이다.
    /// </summary>
    private (float X, float Y, float W, float H) SpriteRectAt(
        double cellX, double cellY, (double X, double Y) origin)
    {
        float size = (float)(3.0 / _cellsPerPixel);
        // 가로는 화면 한가운데 쪽으로 접는다 — 날짜변경선(x 0 ↔ 2499)을 넘으면 따라가기(FollowShip)는 WrapDx 로 재
        // 「아직 화면 안」이라 화면을 안 넘기는데, 접지 않은 x 로 재면 그림이 세계 폭만큼 떨어진 화면 밖에 찍혀
        // 말 · 배가 사라졌다(버그 리포트 #57, 북위 66 서경 179 에서 남서로 걷기).
        cellX = Fold(cellX, _centerX);
        return ((float)((cellX - origin.X) / _cellsPerPixel - size / 2),
                (float)((cellY - origin.Y) / _cellsPerPixel - size / 2),
                size, size);
    }

    // ── 자동항해 ────────────────────────────────────────────────────────────

    /// <summary>
    /// 지금 짜 둔 바닷길. 시작 칸부터 도착 칸까지, 뭍을 피해 갈 수 있는 마디(칸 좌표)들이다.
    /// null 이면 자동항해 중이 아니다.
    /// </summary>
    private List<(double X, double Y)>? _autoRoute;

    /// <summary>지금 향하고 있는 마디의 <see cref="_autoRoute"/> 안 차례.</summary>
    private int _autoIndex;

    /// <summary>자동항해 중인지.</summary>
    public bool AutoSailing => _autoRoute != null;

    /// <summary>지금 항로의 마디 수. 자동항해 중이 아니면 0.</summary>
    public int AutoRouteCount => _autoRoute?.Count ?? 0;

    /// <summary>지금 향하는 마디 차례(0부터). 자동항해 중이 아니면 0.</summary>
    public int AutoWaypointIndex => _autoIndex;

    /// <summary>
    /// 자동항해가 끝났을 때 알린다 — 도착했다, 또는 길이 막혀 멈췄다.
    /// </summary>
    public event Action<string>? AutoSailEnded;

    /// <summary>도착으로 칠 만큼 마디에 다가섰는지(칸).</summary>
    private const double AutoWaypointRadius = 2.0;

    /// <summary>이만큼(칸) 움직이지 않고 이 틱 수를 넘기면 막힌 것으로 보고 멈춘다.</summary>
    private const double StuckMoveThreshold = 1.0;
    private const int StuckTickLimit = 150;   // 0.1초 x 150 = 15초

    private double _stuckX, _stuckY;
    private int _stuckTicks;

    /// <summary>그은 선 위에서 이만큼(칸) 앞을 바라보고 몬다.</summary>
    private const double AutoLookahead = 2.0;

    /// <summary>선에서 이만큼(칸) 넘게 벗어나면 선으로 곧장 돌아가고, 이만큼 안으로 들면 다시 앞을 본다.</summary>
    private const double AutoStrayLimit = 1.2, AutoBackOnLine = 0.3;

    /// <summary>마디까지 선을 따라 이만큼(칸) 남으면 다음 토막으로 넘어간다.</summary>
    private const double AutoTurnEarly = 0.5;

    /// <summary>선으로 돌아갈 때 바라보는 거리(칸) — 뱃머리가 도는 죽은 구역(<see cref="TurnDeadZoneCells"/>)보다 멀어야 한다.</summary>
    private const double AutoRecoverReach = 3.0;

    private bool _autoRecover;

    /// <summary>
    /// 지금 빠르기로 뱃머리를 끝까지 꺾을 때 그리는 원의 반지름(칸) — 한 틱 걸음 / 한 틱에 도는 각.
    /// </summary>
    /// <remarks>
    /// 대형카락·중카락은 한 틱에 22.5도만 돌아(<see cref="Engine.Sea.Sailing.TurnRates"/>) 30노트를 넘기면
    /// 반지름이 네 칸을 넘는다. 바라보는 자리가 이 원 안에 들면 영영 못 닿고 그 둘레를 맴돈다 —
    /// 모퉁이에서 서너 바퀴 빙빙 돌던 것이 그것이다(제보). 자동항해의 거리들은 이 값 밑으로 내려가지 않는다.
    /// </remarks>
    private double TurnRadiusCells
    {
        get
        {
            int rate = Math.Max(1, TurnRateOf?.Invoke() ?? Engine.Sea.Sailing.DefaultTurnRate);
            double step = LastStep * Engine.Sea.Sailing.LonScale(ShipLatLon.Lat);
            return step / (rate * Math.PI / 8);
        }
    }

    /// <summary>이 틱 수만큼 내리 막혀 있으면 길을 다시 짠다(0.1초 x 30 = 3초).</summary>
    private const int ReplanTicks = 30;

    private int _blockedTicks;

    /// <summary>자동항해가 가는 자리(칸) — 길을 다시 짤 때 쓴다.</summary>
    private (double X, double Y) _autoDest;

    /// <summary>자동항해가 가는 도시. 도시가 아닌 자리로 가면 −1.</summary>
    private int _autoCity = -1;

    /// <summary>마지막 마디까지 끝까지 가는지 — 도시 어귀나 배 댈 자리로 갈 때다.</summary>
    private bool _autoExact;

    /// <summary>지금 자동항해가 길을 고른 법 — 다시 짤 때 같은 법을 쓴다.</summary>
    private RouteKind _autoKind;

    /// <summary>
    /// 항구 없는 내륙 도시로 갈 때 배를 댈 자리 — <b>배로 가는 시간과 내려서 걸어가는 시간을 더한 것</b>이 가장
    /// 짧은 해안이다(<see cref="Engine.Sea.SeaPathfinder.LandingByTime"/>). 없으면 null.
    /// </summary>
    /// <remarks>함대 속도를 모르면 시간을 못 재므로, 걸어갈 길이 트인 가장 가까운 해안으로 물러선다.</remarks>
    public (double X, double Y)? LandingCellOf(int city) => LandingCellsOf(city) is [var first, ..] ? first.Cell : null;

    /// <summary>
    /// 내륙 도시로 갈 때 배를 댈 만한 자리 <b>몇 군데</b> — 가장 빠른 자리, 덜 걷는 자리, 가장 가까운 해안.
    /// 서로 가까운 것은 하나로 친다. 앞의 것이 기본이다.
    /// </summary>
    public List<((double X, double Y) Cell, string Label)> LandingCellsOf(int city)
    {
        var got = new List<((double X, double Y) Cell, string Label)>();
        if (_world == null || _terrain == null || _cities == null) return got;
        if (!_cities.TryCell(city, out int cx, out int cy, out int reach)) return got;

        void Add((double X, double Y)? cell, string label)
        {
            if (cell is not { } c) return;
            foreach (var (had, _) in got)
                if (Math.Abs(WrapDx(had.X - c.X)) <= SameLanding && Math.Abs(had.Y - c.Y) <= SameLanding) return;
            got.Add((c, label));
        }

        if (FleetSpeed is { } fleet && _wind != null)
        {
            var pace = new Engine.Sea.SailCost(_wind, MonthOf?.Invoke() ?? DefaultMonth,
                                               (dir, speed, heading) => fleet(dir, speed, heading, false));
            double afoot = Engine.Sea.Sailing.CellsPerTick(fleet(0, 0, 0, true), false, onLand: true);
            Add(Engine.Sea.SeaPathfinder.LandingByTime(_world, _terrain, (_shipX, _shipY), (cx, cy), reach, pace, afoot),
                "가장 빠른 길");
            Add(Engine.Sea.SeaPathfinder.LandingByTime(_world, _terrain, (_shipX, _shipY), (cx, cy), reach, pace, afoot,
                                                       walkWeight: LessWalkWeight), "덜 걷는 길");
        }
        Add(Engine.Sea.SeaPathfinder.Landing(_world, _terrain, (_shipX, _shipY), (cx, cy), reach), "가장 가까운 해안");
        return got;
    }

    /// <summary>배 댈 자리 둘이 이만큼(칸) 안이면 같은 자리로 친다.</summary>
    private const double SameLanding = 12;

    /// <summary>「덜 걷는 길」은 걷는 시간을 이만큼 곱해 견준다.</summary>
    private const double LessWalkWeight = 3;

    /// <summary>자동항해가 길을 고르는 법.</summary>
    public enum RouteKind
    {
        /// <summary>짧은 길로 가되, 뚜렷이 빠르면 바람 · 해류를 본 길로.</summary>
        Auto,
        /// <summary>가장 짧은 길.</summary>
        Short,
        /// <summary>바람 · 해류를 보아 가장 빠른 길.</summary>
        Quick,
    }

    /// <summary>
    /// 지금 자리에서 그 칸까지의 항로를 <b>잡아만 본다</b> — 떠나기 전에 여럿을 견주어 보여 줄 때 쓴다.
    /// 틱 수는 바람 · 해류를 넣은 어림이고, 함대 속도를 모르면 NaN 이다.
    /// </summary>
    public (IReadOnlyList<(double X, double Y)> Route, double Ticks)? PreviewRoute(double destX, double destY, RouteKind kind)
    {
        if (!_ready || !_shipKnown) return null;
        var (route, _, ticks) = PlanSeaRoute(destX, destY, kind);
        return route is { Count: >= 2 } ? (route, ticks) : null;
    }

    /// <summary>그 칸에서 그 도시까지 곧게 걸어가는 틱 수(어림). 함대 속도를 모르면 NaN.</summary>
    public double WalkTicks((double X, double Y) from, int city)
    {
        if (FleetSpeed is not { } fleet || _cities == null || !_cities.TryCell(city, out int cx, out int cy, out int reach))
            return double.NaN;
        double step = Engine.Sea.Sailing.CellsPerTick(fleet(0, 0, 0, true), false, onLand: true);
        if (step <= 0) return double.NaN;
        double midY = cy + reach / 2.0;
        double lon = Engine.Sea.Sailing.LonScale(90.0 - (from.Y + midY) / 2 * 180.0 / WorldMapRenderer.CellH);
        double dx = WrapDx(cx + reach / 2.0 - from.X) / lon, dy = midY - from.Y;
        return Math.Sqrt(dx * dx + dy * dy) * 1.05 / step;
    }

    /// <summary>지금 가고 있는 항로. 자동항해 중이 아니면 null.</summary>
    public IReadOnlyList<(double X, double Y)>? AutoRoute => _autoRoute;

    private static readonly string[] Compass16 =
    [
        "북", "북북동", "북동", "동북동", "동", "동남동", "남동", "남남동",
        "남", "남남서", "남서", "서남서", "서", "서북서", "북서", "북북서",
    ];

    /// <summary>
    /// 항로를 <b>어디서 어느 쪽으로 뱃머리를 트는지</b>의 줄들로 — 「1  북위38.7 서경9.1  남서로」.
    /// 같은 쪽으로 이어지는 토막은 한 줄로 묶는다. 띠 · 목록 글꼴에 없는 글자(화살표 · 도 기호)는 안 쓴다.
    /// </summary>
    /// <summary>칸 자리를 「북위38.7 서경9.1」 꼴로 — 띠 글꼴에 있는 글자만 쓴다(도 기호 없음).</summary>
    public static string SpotText(double cellX, double cellY)
    {
        double lat = 90.0 - cellY * 180.0 / WorldMapRenderer.CellH;
        double x = cellX % WorldMapRenderer.UnfoldedW;
        if (x < 0) x += WorldMapRenderer.UnfoldedW;
        double lon = x * 360.0 / WorldMapRenderer.UnfoldedW - 180.0;
        return $"{(lat >= 0 ? "북" : "남")}위{Math.Abs(lat):0.0} {(lon >= 0 ? "동" : "서")}경{Math.Abs(lon):0.0}";
    }

    public static List<string> DescribeRoute(IReadOnlyList<(double X, double Y)> route)
    {
        static string Spot((double X, double Y) p) => SpotText(p.X, p.Y);

        var lines = new List<string>();
        string was = "";
        for (int i = 0; i + 1 < route.Count; i++)
        {
            double dx = route[i + 1].X - route[i].X, dy = route[i + 1].Y - route[i].Y;
            if (dx == 0 && dy == 0) continue;
            // 북에서 시계로 잰 각을 16방위로.
            double turn = Math.Atan2(dx, -dy) / (Math.PI * 2);
            string way = Compass16[(int)Math.Round((turn < 0 ? turn + 1 : turn) * 16) % 16];
            if (way == was) continue;
            was = way;
            lines.Add($"{lines.Count + 1}  {Spot(route[i])}  {way}{(way.EndsWith('동') ? "으로" : "로")}");
        }
        if (route.Count > 0) lines.Add($"도착  {Spot(route[^1])}");
        return lines;
    }

    /// <summary>
    /// 그 도시의 어귀 가운데 배가 설 물칸 — 자동항해가 이 칸으로 간다. 어귀에 물이 없으면 null.
    /// </summary>
    /// <remarks>
    /// 어귀는 <see cref="TownsAt"/> 이 재는 네모다. 그 안의 물칸 가운데 <b>둘레에 물이 많은 칸</b>을 고르고
    /// (뭍에 낀 칸은 배가 들어서기 어렵다), 같으면 네모 한가운데에 가까운 칸을 고른다.
    /// </remarks>
    public (double X, double Y)? PortCellOf(int city)
    {
        if (_cities == null || !_cities.TryCell(city, out int cx, out int cy, out int reach)) return null;

        double midX = cx + (reach - TownSlack) / 2.0, midY = cy + (reach - TownSlack) / 2.0;
        (double X, double Y)? best = null;
        int bestOpen = -1;
        double bestFar = double.MaxValue;
        int slack = TouchSlack + MouthSlack(city);
        for (int y = cy - TownSlack - slack; y <= cy + reach + slack; y++)
            for (int x = cx - TownSlack - slack; x <= cx + reach + slack; x++)
            {
                if (IsLand(x + 0.5, y + 0.5)) continue;
                int open = 0;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                        if (!IsLand(x + dx + 0.5, y + dy + 0.5)) open++;
                double far = (x - midX) * (x - midX) + (y - midY) * (y - midY);
                if (open < bestOpen || (open == bestOpen && far >= bestFar)) continue;
                bestOpen = open;
                bestFar = far;
                best = (x + 0.5, y + 0.5);
            }
        return best;
    }

    /// <summary>닻을 내려 그 자리에 세운다.</summary>
    public void DropAnchor()
    {
        _anchored = true;
        _tickAccum = 0;
    }

    /// <summary>
    /// 그 칸까지 바닷길을 찾아 자동항해를 시작한다. 뭍이나 도시 안에서는, 지도를 아직 못
    /// 읽었으면, 바닷길을 못 찾았으면 시작하지 않는다.
    /// </summary>
    /// <param name="city">
    /// 가려는 도시. 주면 그 도시의 <b>어귀</b>(「항구로 들어가겠습니까」가 뜨는 칸)에 들어서야 도착이다 —
    /// 안 주면 찍은 자리 두 칸 안에서 멎는데, 그러면 도시 코앞에 서고 물음은 안 뜬다.
    /// </param>
    /// <param name="exact">참이면 도시가 아니어도 찍은 칸까지 끝까지 간다 — 내륙 도시로 가려고 배를 댈 자리다.</param>
    /// <param name="kind">길을 고르는 법 — 길이 막혀 다시 짤 때도 같은 법으로 짠다.</param>
    public (bool Ok, string Message) StartAutoSail(double destX, double destY, int city = -1, bool exact = false,
                                                   RouteKind kind = RouteKind.Auto)
    {
        if (!_ready || _world == null || _terrain == null) return (false, "지도를 아직 읽지 못했습니다");
        if (SeaBlocked) return (false, "도시 안에서는 자동항해를 쓸 수 없습니다");
        if (!_shipKnown || _onLand) return (false, "바다에 있을 때만 자동항해를 쓸 수 있습니다");

        var (route, gain, ticks) = PlanSeaRoute(destX, destY, kind);
        if (route == null) return (false, "바닷길을 찾지 못했습니다");
        if (route.Count < 2) return (false, "이미 그 자리 가까이 있습니다");

        _autoRoute = route;
        _autoDest = (destX, destY);
        _autoCity = city;
        _autoKind = kind;
        _autoExact = exact || city >= 0;
        _autoIndex = 0;
        _approachFrom = -1;
        _autoRecover = false;
        _anchored = false;
        _tickAccum = 0;
        _stuckX = _shipX;
        _stuckY = _shipY;
        _stuckTicks = 0;
        _blockedTicks = 0;
        _dirty = true;
        _routes.Save();   // 떠날 때 한 번 적어 둔다 — 다음에 같은 데로 갈 때 찾지 않는다
        // 띠에는 걸리는 날수를 낸다 — 바람 · 해류로 셈한 어림이다(네비게이션 후보의 날수와 같은 셈). 못 셈했으면 날수 없이.
        // 「가장 짧은 길보다 몇 % 빠릅니다」는 뺐다(요청).
        // 띠 글꼴에 없는 글자(긴 줄표 따위)는 물음표로 찍힌다 — 쉼표와 마침표만 쓴다.
        string days = double.IsNaN(ticks) ? ""
            : $" 약 {Math.Max(1, (int)Math.Ceiling(ticks / TerrainTable.TicksPerDay))}일 걸립니다.";
        return (true, $"항로를 잡았습니다.{days}");
    }

    /// <summary>지금 자리에서 그 칸까지의 바닷길 — 가장 짧은 길, 또는 뚜렷이 빠르면 바람 · 해류를 본 길.</summary>
    private (List<(double X, double Y)>? Route, string Gain, double Ticks) PlanSeaRoute(
        double destX, double destY, RouteKind kind = RouteKind.Auto)
    {
        if (_world is not { } world || _terrain is not { } terrain) return (null, "", double.NaN);
        var route = RouteTo(world, terrain, destX, destY, null);
        if (route == null || route.Count < 2) return (route, "", double.NaN);

        // 바람 · 해류를 넣어 가장 빠른 길도 찾아 본다 — 어림으로 견줘 뚜렷이 빠를 때만 그 길로 간다.
        string gain = "";
        double ticks = double.NaN;
        if (FleetSpeed is { } fleet && _wind != null)
        {
            var pace = new Engine.Sea.SailCost(_wind, MonthOf?.Invoke() ?? DefaultMonth,
                                               (dir, speed, heading) => fleet(dir, speed, heading, false));
            double plain = ticks = Engine.Sea.SeaPathfinder.RouteTicks(world, terrain, route, pace);
            var quick = kind == RouteKind.Short ? null : RouteTo(world, terrain, destX, destY, pace);
            if (quick is { Count: >= 2 })
            {
                double timed = Engine.Sea.SeaPathfinder.RouteTicks(world, terrain, quick, pace);
                if (kind == RouteKind.Quick ? timed < plain : timed < plain * QuickRouteWorth)
                {
                    ticks = timed;
                    route = quick;
                    gain = $"{(1 - timed / plain) * 100:0}";   // 가장 짧은 길보다 빠른 %
                }
            }
        }
        // 최소 조타 — 토막을 8방위로 곧게 뻗게 꺾어, 토막마다 뱃머리를 한 번만 세운다.
        if (Local.Settings.GameSettings.SteadyHelm)
            route = Engine.Sea.SeaPathfinder.Dogleg(world, terrain, route);
        return (route, gain, ticks);
    }

    /// <summary>한 번 찾은 바닷길 — 같은 길은 다시 찾지 않고, 가까이 지나는 길에는 올라탄다.</summary>
    private readonly Engine.Sea.RouteCache _routes = new();

    /// <summary>적어 둔 길이 배에서 이만큼(칸) 안을 지나면 그 길에 올라탄다.</summary>
    private const double JoinReach = 30;

    /// <summary>올라타러 가는 길이 곧은 거리의 이 곱절(더하기 덤)보다 길면 안 쓴다 — 곶 너머의 길이다.</summary>
    private const double JoinDetour = 2.5, JoinSlack = 12;

    /// <summary>
    /// 지금 자리에서 그 칸까지의 바닷길. 적어 둔 것이 있으면 그것을, 같은 데로 가는 길이 가까이 지나면 거기
    /// 올라타는 데까지만 새로 찾아 이어 붙인 것을, 없으면 처음부터 찾은 것을 준다.
    /// </summary>
    /// <param name="pace">걸음 값. 주면 가장 빠른 길, 안 주면 가장 짧은 길이다.</param>
    private List<(double X, double Y)>? RouteTo(byte[] world, TerrainTable terrain, double destX, double destY,
                                               Engine.Sea.SailCost? pace)
    {
        int sx = (int)Math.Floor(_shipX), sy = (int)Math.Floor(_shipY);
        int gx = (int)Math.Floor(destX), gy = (int)Math.Floor(destY);
        long sig = pace?.Signature ?? 0;

        if (_routes.Find(sx, sy, gx, gy, sig) is { } same) return same;

        if (_routes.Near(_shipX, _shipY, gx, gy, sig, JoinReach) is var (old, join) && join < old.Count)
        {
            var onto = old[join];
            var link = Engine.Sea.SeaPathfinder.FindRoute(world, terrain, (_shipX, _shipY), onto, pace: pace);
            if (link is { Count: >= 2 })
            {
                double went = 0;
                for (int i = 1; i < link.Count; i++)
                    went += Math.Sqrt((link[i].X - link[i - 1].X) * (link[i].X - link[i - 1].X)
                                      + (link[i].Y - link[i - 1].Y) * (link[i].Y - link[i - 1].Y));
                double straight = Math.Sqrt(WrapDx(onto.X - _shipX) * WrapDx(onto.X - _shipX)
                                            + (onto.Y - _shipY) * (onto.Y - _shipY));
                if (went <= straight * JoinDetour + JoinSlack)
                {
                    // 올라탄 마디는 이은 길의 끝과 같은 자리다 — 한 번만 싣는다. 가로 바퀴는 적어 둔 길에 맞춘다.
                    double lap = Math.Round((link[^1].X - onto.X) / WorldMapRenderer.UnfoldedW) * WorldMapRenderer.UnfoldedW;
                    for (int i = join + 1; i < old.Count; i++) link.Add((old[i].X + lap, old[i].Y));
                    _routes.Add(sx, sy, gx, gy, sig, whole: false, link);
                    return link;
                }
            }
        }

        var found = Engine.Sea.SeaPathfinder.FindRoute(world, terrain, (_shipX, _shipY), (destX, destY), pace: pace);
        if (found is { Count: >= 2 }) _routes.Add(sx, sy, gx, gy, sig, whole: true, found);
        return found;
    }

    /// <summary>빠른 길이 짧은 길의 이 몫보다 덜 걸려야 그 길로 간다 — 어림끼리의 견줌이라 비슷하면 짧은 길이 낫다.</summary>
    private const double QuickRouteWorth = 0.97;

    /// <summary>
    /// 그 칸까지 <b>뭍길</b>을 찾아 걸어간다(모드 「뭍 자동이동」) — 자동항해와 같은 마디 따라가기다.
    /// 뭍에 있을 때만, 길을 찾았을 때만 시작한다. 도착하면 멈춰 선다.
    /// </summary>
    /// <param name="city">도시로 걸어가면 그 번호 — 두 칸 앞에서 안 멎고 입장 물음이 뜨는 데까지 다가선다. 아니면 −1.</param>
    public (bool Ok, string Message) StartAutoWalk(double destX, double destY, int city = -1)
    {
        if (!_ready || _world == null || _terrain == null) return (false, "지도를 아직 읽지 못했습니다");
        if (SeaBlocked) return (false, "도시 안에서는 자동이동을 쓸 수 없습니다");
        if (!_shipKnown || !_onLand) return (false, "뭍에 있을 때만 자동이동을 쓸 수 있습니다");

        var route = Engine.Sea.SeaPathfinder.FindRoute(_world, _terrain, (_shipX, _shipY), (destX, destY), land: true);
        if (route == null) return (false, "뭍길을 찾지 못했습니다");
        if (route.Count < 2) return (false, "이미 그 자리 가까이 있습니다");

        _autoRoute = route;
        _autoDest = (destX, destY);
        _autoCity = city;
        _autoExact = city >= 0;
        _autoIndex = 0;
        _approachFrom = -1;
        _autoRecover = false;
        _anchored = false;
        _tickAccum = 0;
        _stuckX = _shipX;
        _stuckY = _shipY;
        _stuckTicks = 0;
        _blockedTicks = 0;
        _dirty = true;
        return (true, "그 자리로 걸어갑니다");
    }

    /// <summary>
    /// 그 도시에서 그 칸까지 걸어서 닿는지 — 성문을 나서기 전에 미리 본다. 바다 건너면 길 찾기가 가장 가까운 해안을 내므로,
    /// 길 끝이 목적지에서 <see cref="WalkReach"/> 칸보다 멀면 못 닿는 것으로 친다.
    /// </summary>
    public bool CanWalkFrom(int city, double destX, double destY)
    {
        if (!_ready || _world == null || _terrain == null || !GameMapCoords.TryCityCell(city, out double x, out double y)) return false;
        var route = Engine.Sea.SeaPathfinder.FindRoute(_world, _terrain, (x, y), (destX, destY), land: true);
        return route is { Count: > 0 } && Math.Abs(WrapDx(route[^1].X - destX)) <= WalkReach && Math.Abs(route[^1].Y - destY) <= WalkReach;
    }

    private const double WalkReach = 3;

    /// <summary>자동항해를 끈다. 그 자리에 세우지 않는다 — 손으로 이어서 몰 수 있게 둔다.</summary>
    public void StopAutoSail()
    {
        if (_autoRoute == null) return;
        _autoRoute = null;
        _autoIndex = 0;
        _dirty = true;
    }

    /// <summary>
    /// 다음 마디 쪽으로 목표 자리를 잡는다. 이미 다가선 마디는 건너뛴다.
    /// 마지막 마디까지 다다랐으면 도착으로 치고 닻을 내린다.
    /// </summary>
    /// <remarks>
    /// 마디를 곧장 바라보지 않고 <b>그은 선 위에서 조금 앞</b>(<see cref="AutoLookahead"/>)을 바라본다.
    /// 뱃머리가 8방위뿐이라 먼 마디를 바라보면 선에서 한참 벗어났다가 돌아오고(동쪽으로 죽 가다가
    /// 나중에야 대각으로 꺾는다), 해류에도 밀린다 — 그 사이에 해안에 걸린다.
    /// </remarks>
    private void UpdateAutoTarget()
    {
        if (_autoRoute is not { } route) return;
        // 도시로 가는 길이면 그 어귀에 들어선 것이 도착이다 — 거기서 입항 물음이 뜬다.
        if (_autoCity >= 0 && TownsAt().Contains(_autoCity))
        {
            CompleteAutoSail(_onLand ? "도착했습니다" : "도착했습니다. 닻을 내렸습니다");
            return;
        }
        // 빠르고 굼뜬 배는 도는 원이 커서, 바라보는 거리들을 그 원에 맞춰 늘린다 — 여느 배는 그대로다.
        double radius = _onLand ? 0 : TurnRadiusCells;
        double lookahead = Math.Max(AutoLookahead, radius * 1.2);
        double strayLimit = Math.Max(AutoStrayLimit, radius);
        double recoverReach = Math.Max(AutoRecoverReach, radius * 1.5);
        double turnEarly = Math.Max(AutoTurnEarly, radius * 0.7);
        double arrive = Math.Max(AutoWaypointRadius, radius);
        while (_autoIndex < route.Count)
        {
            // 첫 마디는 떠난 자리다.
            if (_autoIndex == 0) { _autoIndex++; continue; }

            var (wx, wy) = route[_autoIndex];
            var (px, py) = route[_autoIndex - 1];
            double dx = WrapDx(wx - _shipX), dy = wy - _shipY;
            double sx = wx - px, sy = wy - py, len = Math.Sqrt(sx * sx + sy * sy);
            if (len == 0) { _autoIndex++; continue; }
            double ux = sx / len, uy = sy / len;

            // 이 마디까지 선을 따라 남은 칸 수. 마지막 마디는 둘레 안에 들 때까지 다가서고, 그 밖의
            // 마디는 선을 따라 다 왔을 때 넘긴다 — 멀리서 미리 넘기면 모퉁이를 질러가다 뭍에 걸린다.
            double left = dx * ux + dy * uy;
            bool last = _autoIndex == route.Count - 1;
            // 도시로 가는 길은 마지막 마디도 끝까지 간다 — 두 칸 앞에서 멎으면 어귀에 못 들어선다.
            // 도는 원만큼 미리 넘기는 것은 다음 마디가 곧게 보일 때만이다 — 도버 해협은 한두 칸 폭으로 비스듬히
            // 꺾인 물길이라, 짧은 토막들을 미리 넘기면 뭍 너머를 바라보고 해협 서쪽의 막다른 데에 처박혔다(제보).
            bool passed = last && !_autoExact
                ? dx * dx + dy * dy <= arrive * arrive
                : left <= AutoTurnEarly || (left <= turnEarly && (last || SeaClear(route[_autoIndex + 1])));
            if (passed)
            {
                // 도시로 가는 길인데 마지막 마디(어귀 물칸)를 선을 따라 다 와도 어귀 네모에 아직 안 들었다 — 여기서 멎으면
                // 입항 물음이 안 뜬 채 닻만 내려 날이 흘렀다(버그 리포트 #30). 마디는 선을 따라 남은 거리로만 넘기므로
                // 어귀 칸이 네모 가장자리면 반 칸 · 도는 원만큼 앞에서, 옆으로 비껴 있으면 더 멀리서 넘겼다.
                // 어귀 칸으로 곧장 몇 칸 더 다가서고, 그래도 못 들면 멈추고 알린다.
                if (last && _autoCity >= 0 && !_onLand)
                {
                    ApproachPort(wx, wy);
                    return;
                }
                _autoIndex++;
                continue;
            }

            // 선에서 벗어난 만큼 — 배에서 선 위 가장 가까운 자리까지.
            double back = Math.Clamp(left, 0, len);
            double ox = dx - back * ux, oy = dy - back * uy, off = Math.Sqrt(ox * ox + oy * oy);
            // 걸음이 크면 선을 사이에 두고 왔다 갔다 한다 — 한 걸음에 넘어설 만큼 가까우면 돌아온 것으로 친다.
            if (off <= Math.Max(AutoBackOnLine, LastStep * 0.6)) _autoRecover = false;
            if (_blocked || off > strayLimit) _autoRecover = true;

            if (_autoRecover && off > 0.05)
            {
                // 뭍에 닿았거나 많이 벗어났다 — 앞을 보지 않고 선으로 곧장 돌아간다. 좁은 물길에서
                // 한 줄 어긋난 채 앞만 보면 뭍에 대고 서 버린다.
                // 도는 원이 크면 선을 비스듬히 잡는다 — 곧추 다가가면 선에 닿아 꺾는 사이에 다시 반지름만큼 넘어선다.
                double along = lookahead - AutoLookahead;
                dx = ox / off * recoverReach + ux * along;
                dy = oy / off * recoverReach + uy * along;
            }
            else if (Local.Settings.GameSettings.SteadyHelm && !_onLand)
            {
                // 최소 조타 — 선에서 조금 벗어난 것은 두고 토막의 쪽만 본다. 많이 벗어나면 위에서 돌아온다.
                // 선 쪽으로 조금씩 고치려 들면 방위가 갈리는 금에서 뱃머리가 이쪽저쪽으로 떤다.
                if (!last || back > lookahead) { dx = ux * lookahead; dy = uy * lookahead; }
            }
            else if (!last || back > lookahead)
            {
                // 선 위 가장 가까운 자리에서 조금 앞 — 마디를 지나서도 선의 쪽을 그대로 본다.
                dx = ox + ux * lookahead;
                dy = oy + uy * lookahead;
            }
            // 도는 원으로 넓힌 거리로 본 자리가 뭍 너머면 여느 배의 거리로 되돌린다 — 좁은 물길에서 그 자리를
            // 바라보면 뭍에 대고 서서, 선으로 돌아가려 해도 뱃머리가 뭍 쪽 그대로라 15초 뒤 「길이 막혀」로 멈췄다(제보).
            if (radius > 0 && !SeaClear((_shipX + dx, _shipY + dy)))
            {
                if (_autoRecover && off > 0.05) { dx = ox / off * AutoRecoverReach; dy = oy / off * AutoRecoverReach; }
                else if (!last || back > AutoLookahead) { dx = ox + ux * AutoLookahead; dy = oy + uy * AutoLookahead; }
            }
            _targetX = _shipX + dx;
            _targetY = _shipY + dy;
            return;
        }
        CompleteAutoSail(_onLand ? "도착했습니다" : "도착했습니다. 닻을 내렸습니다");
    }

    /// <summary>
    /// 마지막 마디를 지나고도 어귀에 못 든 배를 어귀 칸으로 곧장 몬다. <see cref="PortApproachTicks"/> 틱 안에 못 들면
    /// 닻을 내리고 <see cref="MissedPortMessage"/> 로 끝낸다 — 도는 원이 큰 배가 어귀 칸 둘레를 맴도는 것도 여기서 멎는다.
    /// </summary>
    private void ApproachPort(double wx, double wy)
    {
        if (_approachFrom < 0) _approachFrom = Ticks;
        else if (Ticks - _approachFrom > PortApproachTicks)
        {
            CompleteAutoSail(MissedPortMessage);
            return;
        }
        _targetX = _shipX + WrapDx(wx - _shipX);
        _targetY = wy;
    }

    /// <summary>어귀 칸으로 곧장 다가서는 데 주는 틱 수(0.1초 x 100 = 10초, 게임 날로 이틀 남짓).</summary>
    private const int PortApproachTicks = 100;

    /// <summary>어귀에 다가서기 시작한 틱(<see cref="Ticks"/>). 아직이면 −1.</summary>
    private long _approachFrom = -1;

    /// <summary>도시로 가는 자동항해가 어귀에 못 들고 멎었을 때 <see cref="AutoSailEnded"/> 가 넘기는 말.</summary>
    public const string MissedPortMessage = "항구에 들어서지 못해 자동항해를 멈췄습니다. 닻을 내렸습니다";

    /// <summary>오래 못 나아가 자동항해를 끊었을 때 <see cref="AutoSailEnded"/> 가 넘기는 말.</summary>
    public const string StuckMessage = "길이 막혀 자동항해를 멈췄습니다";

    /// <summary>배에서 그 자리까지 곧게 물이 이어지는지 — 반 칸마다 짚어 본다.</summary>
    private bool SeaClear((double X, double Y) to)
    {
        double dx = WrapDx(to.X - _shipX), dy = to.Y - _shipY;
        int n = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(dx * dx + dy * dy) / 0.5));
        for (int i = 1; i <= n; i++)
            if (!CanGo(_shipX + dx * i / n, _shipY + dy * i / n)) return false;
        return true;
    }

    private void CompleteAutoSail(string message)
    {
        _autoRoute = null;
        _autoIndex = 0;
        _anchored = true;
        _tickAccum = 0;
        _dirty = true;
        AutoSailEnded?.Invoke(message);
    }

    /// <summary>
    /// 자동항해 중에 오래 못 나아가면 멈춘다 — 길찾기가 어긋나 뭍 가까이서 맴도는 것을
    /// 막는 마지막 안전판이다. <see cref="Sail"/> 이 걸음마다 부른다.
    /// </summary>
    private void UpdateStuckGuard()
    {
        // 뭍에 닿은 채로 이어지면 지금 자리에서 길을 다시 짠다 — 선에서 벗어나 만에 갇힌 것을 푼다.
        if (!_blocked) _blockedTicks = 0;
        else if (++_blockedTicks >= ReplanTicks)
        {
            _blockedTicks = 0;
            if (_world != null && _terrain != null)
            {
                var again = _onLand
                    ? Engine.Sea.SeaPathfinder.FindRoute(_world, _terrain, (_shipX, _shipY), _autoDest, land: true)
                    : PlanSeaRoute(_autoDest.X, _autoDest.Y, _autoKind).Route;
                if (again is { Count: >= 2 }) { _autoRoute = again; _autoIndex = 0; _dirty = true; }
            }
        }

        double dx = _shipX - _stuckX, dy = _shipY - _stuckY;
        if (dx * dx + dy * dy >= StuckMoveThreshold * StuckMoveThreshold)
        {
            _stuckX = _shipX;
            _stuckY = _shipY;
            _stuckTicks = 0;
            return;
        }
        if (++_stuckTicks < StuckTickLimit) return;

        _autoRoute = null;
        _autoIndex = 0;
        _stuckTicks = 0;
        // 막힌 쪽으로 계속 밀지 않게 세운다 — 알림 창을 닫은 뒤 손으로 몰면(클릭) 다시 간다.
        _anchored = true;
        _tickAccum = 0;
        _dirty = true;
        AutoSailEnded?.Invoke(StuckMessage);
    }

    /// <summary>지난 프레임에 그린 항로 마디 수.</summary>
    private int _routeShown;

    private readonly MapD3DRenderer.RouteDraw[] _routeDraw =
        new MapD3DRenderer.RouteDraw[MapD3DRenderer.MaxRoutePoints];

    /// <summary>
    /// 항로 마디를 화면 자리로 옮겨 렌더러에 건넨다. 다 못 실으면 지금 가는 토막부터 실을 수 있는 만큼만
    /// 싣는다 — 길찾기 자체는 그대로 다 쓴다(<see cref="UpdateAutoTarget"/>).
    /// </summary>
    private void SyncRoute((double X, double Y) origin)
    {
        if (_autoRoute is not { Count: > 0 } route || !Local.Settings.GameSettings.ShowAutoRoute)
        {
            if (_routeShown > 0) { _renderer.SetRoute([]); _routeShown = 0; }
            return;
        }

        // 지금 가는 토막부터 차례로 싣는다. 고르게 골라 줄이면 건너뛴 마디 사이가 곧은 선으로 이어져
        // 육지를 가로지르고, 배가 가는 길과도 어긋나 보인다 — 다 못 실은 먼 뒤쪽은 다가가면 보인다.
        int from = Math.Clamp(_autoIndex - 1, 0, route.Count - 1);
        int shown = Math.Min(route.Count - from, MapD3DRenderer.MaxRoutePoints);
        for (int i = 0; i < shown; i++)
        {
            var (wx, wy) = route[from + i];
            double x = Fold(wx, origin.X);
            _routeDraw[i] = new MapD3DRenderer.RouteDraw(
                (float)((x - origin.X) / _cellsPerPixel),
                (float)((wy - origin.Y) / _cellsPerPixel), true);
        }
        _renderer.SetRoute(_routeDraw.AsSpan(0, shown),
                           Local.Settings.GameSettings.AutoRouteWidth / 100f,
                           Local.Settings.GameSettings.AutoRouteOpacity / 100f);
        _routeShown = shown;
    }

    // ── 대 둔 배 ────────────────────────────────────────────────────────────

    /// <summary>상륙하며 배를 대 둔 자리와 그때의 뱃머리.</summary>
    private double _mooredX, _mooredY;
    private int _mooredHeading;
    private bool _moored;

    /// <summary>
    /// 함대가 도시 항구에 들어가 있는 채로 뭍에 섰는지 — 입항한 도시의 성문으로 나서면 참이다. 그동안은 대 둔 배를
    /// 안 그리고 물가에서 승선도 못 한다. 원본도 성문으로 나서면 바다에 배가 안 보이고, 그 도시로 돌아가야 배에 오른다
    /// (버그 리포트 #11). 대 둔 자리는 그대로 들고 있다 — 도시에 다시 들 때 그 자리로 배를 되돌린다.
    /// </summary>
    public bool MooredInPort
    {
        get => _mooredInPort;
        set { if (_mooredInPort == value) return; _mooredInPort = value; _dirty = true; }
    }

    private bool _mooredInPort;

    /// <summary>
    /// 대 둔 배를 숨기고 물가 승선을 막을지 — 함대가 항구에 있는 채로 섰고, 모드 「성문으로 나서도 배 보이기」가 꺼져 있으면.
    /// 모드를 켜면 예전처럼 도시 앞바다에 배가 보이고 그 곁에서 오른다.
    /// </summary>
    private bool HidesPortShip => _mooredInPort && !Local.Settings.GameSettings.PortShipAshore;

    /// <summary>덧그림 자리에 지금 무엇이 올라가 있는지.</summary>
    private enum OverlayArt { None, Anchor, MooredShip }

    private OverlayArt _overlayArt = OverlayArt.None;

    /// <summary>덧그림에 올라가 있는 대 둔 배가 어느 그림인지 - 기함 그림(폴더 · 벌)과 뱃머리.</summary>
    private (string? Folder, int Skin, int Heading) _mooredArt;
    private uint[]? _anchorPixels;

    /// <summary>
    /// 덧그림을 지금 쓸 것으로 갈아 끼운다. 닻과 대 둔 배가 같은 자리를 나눠 쓰므로,
    /// 무엇이 올라가야 하는지 바뀔 때만 텍스처를 올린다.
    /// </summary>
    private void SyncOverlaySprite()
    {
        // 뭍에서 선 것은 닻이 아니다 — 그 자리에는 대 둔 배가 그대로 남아 있어야 한다.
        var want = _anchored && !_onLand ? OverlayArt.Anchor
                 : _onLand && _moored && !HidesPortShip ? OverlayArt.MooredShip
                 : OverlayArt.None;
        // 대 둔 배는 <b>기함 그림이 바뀌면</b> 다시 올린다 - 불러올 때는 배를 뭍에 놓는 것이 기함 그림을 정하는 것보다
        // 먼저라, 안 그러면 앞 판(또는 처음 값)의 배 모양이 그대로 남았다(다우가 카라벨로 보이던 것).
        var art = (ShipSprites.Folder, ShipSprites.Skin, _mooredHeading);
        bool stale = want == OverlayArt.MooredShip && art != _mooredArt;
        if ((want == _overlayArt && !stale) || want == OverlayArt.None) { _overlayArt = want; return; }

        if (want == OverlayArt.Anchor)
        {
            if (_anchorPixels != null) _renderer.SetOverlay(_anchorPixels);
        }
        else
        {
            // 대 둔 배는 상륙할 때의 뱃머리 그대로 둔다. 게임 그림이 아니라 asset 것을 쓴다 —
            // 살아 있는 게임 함대를 읽는 길(GameShipReader)은 지금 뱃머리만 내주므로
            // 대 둔 배의 방향을 물을 수가 없다.
            var frame = ShipSprites.Frame(_mooredHeading, onLand: false);
            if (!frame.IsEmpty) { _renderer.SetOverlay(frame); _mooredArt = art; }
        }
        _overlayArt = want;
        _dirty = true;
    }

    /// <summary>표를 못 열었을 때 볼 달. 게임이 시작하는 달이다.</summary>
    private const int DefaultMonth = 4;

    /// <summary>
    /// 물결과 화살표 자료를 이번 프레임 것으로 맞춘다. 돌려주는 값은 <b>물결 무늬가 선 자리</b>라,
    /// 이것이 지난 프레임과 같으면 다시 그릴 것이 없다.
    /// </summary>
    /// <remarks>
    /// 원본은 항해 루프를 한 번 돌 때마다 틱을 하나 올린다(<c>0x0048EF82</c>). 여기서도 한
    /// 걸음(<see cref="TickSeconds"/>)과 같은 길이로 올린다 — 60fps 로 올리면 물결이 원본보다
    /// 여섯 배 빨리 흐르고, 프레임마다 지도를 다시 그리게 된다.
    ///
    /// 무늬는 <c>세기 x 틱 x 16 / 64</c> 만큼 흐르므로 세기가 1 이면 네 틱에 한 칸이다.
    /// 그 몫이 바뀔 때만 다시 그린다.
    /// </remarks>
    private int UpdateFlow(double dt)
    {
        if (_wind == null) return 0;

        // 창이 떠 있는 동안에는 물결도 구름도 선다 — 도시 창이 지도를 남색 막으로 덮은
        // 때(<see cref="_inCity"/>)만이 아니라 커맨드 창·물음창으로 멈춘 때
        // (<see cref="Paused"/>)도 그렇다. 원본은 창이 뜨면 항해 루프째로 서서
        // 날짜도 구름도 그 자리에 멎는다 — 하늘만 살아 있으면 멈춘 것으로 안 보인다.
        int ticks = 0;
        if (!_inCity && !Paused)
        {
            _rippleAccum += dt;
            while (_rippleAccum >= TickSeconds) { _rippleAccum -= TickSeconds; _rippleTick++; ticks++; }
        }

        int month = MonthOf?.Invoke() ?? DefaultMonth;
        if (month != _flowMonth) { _flowMonth = month; RefreshFlowGrid(month); }

        // 원본은 함대가 선 칸의 바람·해류 하나로 화면 전체를 흘린다. 여기서도 그대로 한다.
        int cell = WindTable.CellOf((int)(_shipX * OceanTiles.TileW), (int)(_shipY * OceanTiles.TileW));
        var flow = cell < 0 ? default : _wind.CurrentAt(cell);
        var (dx, dy) = _wind.Vector(flow.Dir);
        _renderer.Ripple = (dx, dy, flow.Speed, _rippleTick);
        DriftSea(dx, dy, flow.Speed, !_inCity && !Paused ? dt : 0);

        var wind = cell < 0 ? default : HeldWind(cell, month);
        UpdateClouds(wind.Dir, wind.Speed, ticks);

        // 구름이 떠 있으면 틱마다 자리가 달라지므로 틱 자체가 곧 그림이다.
        if (_cloudCount > 0) return _rippleTick;
        return (flow.Dir << 26) | (flow.Speed << 22) | ((flow.Speed * _rippleTick / 4) & 0x3FFFFF);
    }

    /// <summary>고해상도 바다의 물 무늬가 해류를 타고 흘러간 만큼(칸)과, 부드럽게 따라가는 방향·또렷함.</summary>
    private double _driftX, _driftY, _driftDirX, _driftDirY, _driftStrength;

    /// <summary>무늬가 흘러간 만큼을 이 칸 수에서 되감는다 — 값이 커지면 셰이더의 소수 자리가 거칠어진다.</summary>
    private const double DriftWrap = 4096;

    /// <summary>
    /// 고해상도 바다의 해류 무늬를 한 프레임만큼 흘린다(<see cref="MapD3DRenderer.FlowDrift"/>).
    /// </summary>
    /// <remarks>
    /// 방향과 또렷함은 지금 칸의 해류를 <b>서서히</b> 따라간다 — 함대가 해류 칸을 넘나들 때 결이 툭 바뀌지 않게.
    /// 빠르기는 세기 1 에 초당 0.45칸, 7 에 1.65칸이다. 원본 띠(세기 1 에 초당 2.5칸)대로 밀면 잔무늬가
    /// 프레임마다 한 눈금씩 건너뛰어 지글거린다. 창이 떠서 멈춘 동안에는 흐르지 않는다.
    /// </remarks>
    private void DriftSea(float dx, float dy, int speed, double dt)
    {
        double len = Math.Sqrt(dx * dx + dy * dy);
        double tx = len > 0 ? dx / len : 0, ty = len > 0 ? dy / len : 0;
        double want = speed > 0 && len > 0 ? 0.4 + 0.6 * Math.Min(speed, 7) / 7.0 : 0;

        double k = 1 - Math.Exp(-dt * 2.5);
        _driftStrength += (want - _driftStrength) * k;
        if (want > 0)
        {
            // 흐름이 없던 자리에서 들어서면 방향은 곧바로 잡는다 — 돌려 맞출 옛 방향이 없다.
            if (_driftStrength < 0.05 || (_driftDirX == 0 && _driftDirY == 0)) (_driftDirX, _driftDirY) = (tx, ty);
            else
            {
                _driftDirX += (tx - _driftDirX) * k;
                _driftDirY += (ty - _driftDirY) * k;
                double n = Math.Sqrt(_driftDirX * _driftDirX + _driftDirY * _driftDirY);
                if (n > 1e-6) { _driftDirX /= n; _driftDirY /= n; }
                else (_driftDirX, _driftDirY) = (tx, ty);
            }
        }

        double rate = _driftStrength > 0.01 ? 0.25 + 0.2 * Math.Max(speed, 1) : 0;
        _driftX = (_driftX + _driftDirX * rate * _driftStrength * dt) % DriftWrap;
        _driftY = (_driftY + _driftDirY * rate * _driftStrength * dt) % DriftWrap;

        _renderer.FlowDrift = ((float)_driftX, (float)_driftY, (float)_driftDirX, (float)_driftDirY,
                               (float)_driftStrength, (float)(_rippleTick + _rippleAccum / TickSeconds));
    }

    /// <summary>
    /// 화살표가 읽을 50x25 격자를 굽는다. 달이 바뀔 때만 부른다.
    /// </summary>
    /// <remarks>
    /// 표에는 뭍 칸에도 값이 들어 있다 — 격자 한 칸이 지도 50x50 칸(경위도 7.2도)이라
    /// 대륙 한가운데도 제 방위를 갖는다. 그대로 그리면 아메리카 복판에 바람 화살표가 뜬다.
    /// 배가 갈 데가 아니니 <b>물이 넉넉한 칸만</b> 남긴다.
    /// </remarks>
    private void RefreshFlowGrid(int month)
    {
        if (_wind == null) return;
        var grid = new uint[WindTable.Count];
        for (int i = 0; i < WindTable.Count; i++)
        {
            if (!WorthDrawing(i)) continue;   // 0 이면 세기가 0 이라 셰이더가 안 그린다
            grid[i] = Pack(_wind.WindAt(i, month)) | (Pack(_wind.CurrentAt(i)) << 16);
        }
        _renderer.SetFlowGrid(grid);
        _dirty = true;
    }

    /// <summary>격자 한 칸에서 물이 이만큼은 돼야 화살표를 그린다.</summary>
    private const double ArrowMinWaterRatio = 0.25;

    /// <summary>격자 한 칸을 몇 칸 걸러 재는지. 50x50 을 다 보지 않아도 비율은 나온다.</summary>
    private const int ArrowProbeStep = 5;

    private bool WorthDrawing(int flowCell)
    {
        if (_world == null || _terrain == null) return true;   // 못 재면 다 그린다

        int cellsPerSide = WindTable.CellRaw / OceanTiles.TileW;    // 800 / 16 = 50
        int x0 = flowCell % WindTable.Cols * cellsPerSide;
        int y0 = flowCell / WindTable.Cols * cellsPerSide;

        int water = 0, total = 0;
        for (int y = 0; y < cellsPerSide; y += ArrowProbeStep)
            for (int x = 0; x < cellsPerSide; x += ArrowProbeStep)
            {
                total++;
                if (_terrain.CanSail(CellValue(x0 + x, y0 + y))) water++;
            }
        return water >= total * ArrowMinWaterRatio;
    }

    /// <summary>화살표가 읽는 낱말. 방위와 세기를 게임 표와 같은 자리에 넣는다.</summary>
    private static uint Pack(WindTable.Flow f) => (uint)(f.Dir | (f.Speed << 4));

    // ── 구름 ─────────────────────────────────────────────────────────────────

    /// <summary>구름 한 장의 지금 상태. 자리는 <b>게임 점</b>(칸당 16점) 기준이다.</summary>
    private struct Cloud { public int X, Y, AccX, AccY, Shape; }

    private readonly Cloud[] _cloudState = new Cloud[MapD3DRenderer.MaxClouds];
    private readonly MapD3DRenderer.CloudDraw[] _cloudDraw =
        new MapD3DRenderer.CloudDraw[MapD3DRenderer.MaxClouds];
    private bool _cloudsPlaced;
    private int _cloudCount;
    private readonly Random _cloudRng = new();

    /// <summary>구름 여섯의 밑그림 번호(<c>0x00519C70</c>). 작은 것 셋, 큰 것 셋이다.</summary>
    private static readonly int[] CloudBase = [3, 3, 3, 0, 0, 0];

    /// <summary>구름 여섯의 속도 배수(<c>0x00519C88</c>). 큰 것이 조금 빠르다.</summary>
    private static readonly int[] CloudSpeed = [3, 3, 3, 4, 4, 4];

    /// <summary>그림 넘김표(<c>0x00519CA0</c>). 색인은 틱마다 (색인+1) % 3 으로 돈다.</summary>
    private static readonly int[] CloudShape = [0, 1, 2, 1];

    /// <summary>게임 화면 크기. 구름 몇 장이 어울리는지 이것으로 견준다.</summary>
    private const double CloudRefW = 640, CloudRefH = 480;

    /// <summary>이보다 작아지면 안 그린다. 멀리서 보면 점 여섯 개라 티끌만 남는다.</summary>
    private const double CloudMinPixels = 48;

    /// <summary>게임 한 점이 덮는 칸 수. 원본은 칸 하나를 16점으로 그린다.</summary>
    private const double GamePixelsPerCell = OceanTiles.TileW;

    /// <summary>
    /// 구름을 한 틱 흘리고 이번 프레임에 그릴 자리를 renderer 에 건넨다.
    /// </summary>
    /// <remarks>
    /// 게임(<c>0x004893D0</c>)은 구름을 <b>화면 좌표</b>로 들고 640x480 을 돌린다. 여기서는
    /// 지도를 키우고 줄일 수 있으니 <b>게임 점</b>(칸당 16점)으로 들고 있다가 그릴 때만
    /// 배율을 곱한다 — 그래야 구름 한 장이 늘 지도 10칸 x 7.5칸을 덮어, 원본에서 보던
    /// 크기 그대로다. 장 수도 보이는 넓이에 맞춰 줄인다(640x480 에 여섯 장 꼴).
    /// </remarks>
    private void UpdateClouds(int windDir, int windSpeed, int ticks)
    {
        double scale = 1.0 / (_cellsPerPixel * GamePixelsPerCell);   // 실픽셀 / 게임점
        // 「부드러운 구름」을 끄면 구름이 원본 그대로 바둑판 점무늬라, 한 점이 온 실픽셀 몇 개가 아니면
        // (기본 배율 0.75 면 1.5) 점이 2·1·2·1 픽셀로 번갈아 찍혀 줄무늬가 지고 군데군데 꽉 차거나 비어 보였다.
        // 그때는 정수 배로 맞춘다 — 구름이 조금 커지거나 작아질 뿐 무늬는 깨지지 않는다.
        if (!_renderer.SmoothClouds && scale > 0) scale = Math.Max(1, Math.Round(scale));
        if (_cloudsHidden || scale <= 0 || _pixelW <= 0 || _pixelH <= 0
            || CloudSprites.Width * scale < CloudMinPixels)
        {
            _cloudCount = 0;
            _renderer.SetClouds(default);
            return;
        }

        int gw = Math.Max(1, (int)(_pixelW / scale));
        int gh = Math.Max(1, (int)(_pixelH / scale));
        _cloudCount = Math.Clamp(
            (int)Math.Round(MapD3DRenderer.MaxClouds * (gw * (double)gh) / (CloudRefW * CloudRefH)),
            1, MapD3DRenderer.MaxClouds);

        if (!_cloudsPlaced) PlaceClouds(gw, gh);
        _cloudGw = gw;
        _cloudGh = gh;
        _cloudScale = scale;

        var (vx, vy) = _wind!.Vector(windDir);
        for (int t = 0; t < ticks; t++)
            for (int i = 0; i < _cloudCount; i++)
                DriftCloud(ref _cloudState[i], vx * windSpeed * CloudSpeed[i],
                           vy * windSpeed * CloudSpeed[i], gw, gh);

        SubmitClouds();
    }

    /// <summary>구름 자리를 renderer 에 건넨다 — 지도가 흐르다 남긴 소수 자리(<see cref="_cloudSubX"/>)까지 더해서.</summary>
    private void SubmitClouds()
    {
        double scale = _cloudScale;
        for (int i = 0; i < _cloudCount; i++)
            _cloudDraw[i] = new MapD3DRenderer.CloudDraw(
                (float)((_cloudState[i].X + _cloudSubX) * scale), (float)((_cloudState[i].Y + _cloudSubY) * scale),
                CloudBase[i] + CloudShape[_cloudState[i].Shape], (float)scale);
        _renderer.SetClouds(_cloudDraw.AsSpan(0, _cloudCount));
    }

    /// <summary>마지막으로 구름을 굴린 화면 크기(게임 점)와 배율.</summary>
    private int _cloudGw = 1, _cloudGh = 1;
    private double _cloudScale;

    /// <summary>「배 중심」에서 지도가 흐르며 구름에 아직 못 옮긴 몫(게임 점, -2~2). 구름 무늬 짝을 지키려고 두 점씩 옮긴다.</summary>
    private double _cloudSubX, _cloudSubY;

    /// <summary>
    /// 지도가 (<paramref name="dx"/>, <paramref name="dy"/>) 게임 점만큼 흘렀으니 구름을 거꾸로 민다 — 구름이 바다에 실려
    /// 같이 흘러가 보이게. 정수 자리는 두 점씩만 옮겨(<see cref="FixParity"/> 짝 유지) 남는 몫은 그릴 때 더한다.
    /// </summary>
    private void ScrollClouds(double dx, double dy)
    {
        if (_cloudCount == 0 || (dx == 0 && dy == 0)) return;
        _cloudSubX -= dx;
        _cloudSubY -= dy;
        int stepX = 2 * (int)Math.Truncate(_cloudSubX / 2), stepY = 2 * (int)Math.Truncate(_cloudSubY / 2);
        _cloudSubX -= stepX;
        _cloudSubY -= stepY;
        if (stepX != 0 || stepY != 0)
            for (int i = 0; i < _cloudCount; i++)
            {
                _cloudState[i].X += stepX;
                _cloudState[i].Y += stepY;
                WrapCloud(ref _cloudState[i], _cloudGw, _cloudGh);
            }
        SubmitClouds();
    }

    /// <summary>원본과 같이 3열로 벌려 놓는다(<c>0x0048906B</c>).</summary>
    private void PlaceClouds(int gw, int gh)
    {
        for (int i = 0; i < _cloudState.Length; i++)
        {
            _cloudState[i] = new Cloud { X = i % 3 * 128 % gw, Y = i / 3 * 128 % gh };
            FixParity(ref _cloudState[i]);
        }
        _cloudsPlaced = true;
    }

    private void DriftCloud(ref Cloud c, int stepX, int stepY, int gw, int gh)
    {
        c.AccX += stepX;
        c.AccY += stepY;
        while (c.AccX >= WindTable.VectorLength) { c.AccX -= WindTable.VectorLength; c.X++; }
        while (c.AccX <= -WindTable.VectorLength) { c.AccX += WindTable.VectorLength; c.X--; }
        while (c.AccY >= WindTable.VectorLength) { c.AccY -= WindTable.VectorLength; c.Y++; }
        while (c.AccY <= -WindTable.VectorLength) { c.AccY += WindTable.VectorLength; c.Y--; }

        WrapCloud(ref c, gw, gh);
        c.Shape = (c.Shape + 1) % 3;
    }

    /// <summary>화면 밖으로 나가면 반대쪽 끝에서 아무 자리로 다시 들어온다(0x00489456~).</summary>
    private void WrapCloud(ref Cloud c, int gw, int gh)
    {
        int w = CloudSprites.Width, h = CloudSprites.Height;
        if (c.X <= -w) { c.X = gw - 1; c.Y = _cloudRng.Next(gh) - (h - 1); }
        else if (c.X >= gw) { c.X = -(w - 1); c.Y = _cloudRng.Next(gh) - (h - 1); }
        if (c.Y <= -h) { c.Y = gh - 1; c.X = _cloudRng.Next(gw) - (w - 1); }
        else if (c.Y >= gh) { c.Y = -(h - 1); c.X = _cloudRng.Next(gw) - (w - 1); }

        FixParity(ref c);
    }

    /// <summary>
    /// <c>x + y</c> 를 짝수로 맞춘다(<c>0x004890CF</c>). 구름은 바둑판으로 반만 찍힌
    /// 반투명 그림이라, 격자 짝이 어긋나면 무늬가 뭉개진다.
    /// </summary>
    private static void FixParity(ref Cloud c)
    {
        if (((c.X + c.Y) & 1) != 0) c.X++;
    }

    /// <summary>
    /// 배가 화면 가장자리 <see cref="EdgeMarginPixels"/> 점 안에 들어왔으면 화면을 다음
    /// 자리로 넘긴다. 여백 안에 있는 동안에는 화면을 그대로 둔다.
    /// </summary>
    private void FollowShip(int w, int h)
    {
        // 모드 「배 중심」 — 넘기지 않고 매 프레임 배를 한가운데에 둔다(실시간으로 흐른다).
        if (Local.Settings.GameSettings.ShipCentered)
        {
            // 배는 틱(0.1초)마다 한 걸음씩 뛴다 — 그대로 따라가면 화면이 초당 열 번 툭툭 끊긴다.
            // 지난 틱 자리와 지금 자리 사이를 틱이 지난 만큼 메운 자리를 따라간다.
            var (sx0, sy0) = SmoothShip();
            // 한가운데는 <b>온 실픽셀</b>에 맞춘다. 반 픽셀씩 밀리면 점그림 지도가 칸마다 들쑥날쑥 번져 어지럽다.
            double nx = Math.Round(sx0 / _cellsPerPixel) * _cellsPerPixel;
            double ny = Math.Round(sy0 / _cellsPerPixel) * _cellsPerPixel;
            double moveX = WrapDx(nx - _centerX), moveY = ny - _centerY;
            _centerX = nx;
            _centerY = ny;
            // 구름은 화면 자리로 들고 있어 그냥 두면 바다가 흘러도 화면에 붙어 선다 — 지도가 흐른 만큼 같이 민다.
            // 구름 배율을 정수로 맞췄으면 게임 점과 구름 점이 어긋난다 — 화면 픽셀로 바꿔 구름 점으로 민다.
            if (_cloudScale > 0)
                ScrollClouds(moveX / _cellsPerPixel / _cloudScale, moveY / _cellsPerPixel / _cloudScale);
            return;
        }

        // 창이 여백 두 겹보다 좁으면 여백이 화면을 다 먹는다 — 반보다는 작게 잡는다.
        double mx = Math.Min(EdgeMarginPixels, w / 2.0 - 1);
        double my = Math.Min(EdgeMarginPixels, h / 2.0 - 1);

        double sx = w / 2.0 + WrapDx(_shipX - _centerX) / _cellsPerPixel;
        double sy = h / 2.0 + (_shipY - _centerY) / _cellsPerPixel;
        if (sx >= mx && sx <= w - mx && sy >= my && sy <= h - my) return;

        // 넘길 때는 배를 화면 한가운데에 놓는다. 어느 쪽으로 가든 다시 여백에 닿을 때까지
        // 반 화면이 남으므로, 가장자리를 스치듯 지나도 화면이 들썩이지 않는다.
        _centerX = _shipX;
        _centerY = _shipY;
    }

    /// <summary>지난 틱이 시작될 때 배 자리 — 「배 중심」이 걸음 사이를 메우는 데 쓴다.</summary>
    private double _prevShipX, _prevShipY;

    /// <summary>이보다 멀리 뛰면(입항·상륙·불러오기 같은 순간이동) 메우지 않고 곧장 지금 자리로 간다.</summary>
    private const double SmoothJumpCells = 4;

    /// <summary>
    /// 그릴 배 자리 — 지난 틱 자리에서 지금 자리로, 다음 틱까지 지난 몫만큼 나아간 자리. 한 틱 늦게 따라가는 대신 매끈하다.
    /// </summary>
    private (double X, double Y) SmoothShip()
    {
        double dx = WrapDx(_shipX - _prevShipX), dy = _shipY - _prevShipY;
        if (dx * dx + dy * dy > SmoothJumpCells * SmoothJumpCells) return (_shipX, _shipY);
        double t = Math.Clamp(_tickAccum / TickSeconds, 0, 1);
        return (_shipX - dx * (1 - t), _shipY - dy * (1 - t));
    }

    /// <summary>「배 중심」으로 배를 한가운데에 두고 따라가는 중인지.</summary>
    private bool CenteredFollow => _follow && Local.Settings.GameSettings.ShipCentered;

    /// <summary>가로로 이어진 지도에서 가장 가까운 쪽으로 잰 가로 차이.</summary>
    private static double WrapDx(double dx) =>
        dx - Math.Floor(dx / WorldMapRenderer.UnfoldedW + 0.5) * WorldMapRenderer.UnfoldedW;

    private void UpdateShip(double dt, (double X, double Y) origin, double dpiX, double dpiY)
    {
        // 그림은 원본 것을 쓴다 — 원본이 떠 있어야 배 모양이 나온다.
        if (!_ship.IsAttached) _ship.TryAttach();

        if (SteerWithMouse)
        {
            if (AutoSailing)
            {
                UpdateAutoTarget();
            }
            else if ((_mouseInside && SteerArmed) || TestCursorCell != null)
            {
                // 커서가 가리키는 칸으로 뱃머리를 돌린다.
                _targetX = TestCursorCell?.X ?? origin.X + _mouse.X * dpiX * _cellsPerPixel;
                _targetY = TestCursorCell?.Y ?? origin.Y + _mouse.Y * dpiY * _cellsPerPixel;

                // 커서가 항구 도시 위(그림이 선 뭍이든, 어귀 네모 안의 물이든)면 그 도시의 어귀 물칸을 향한다 — 뭍 칸을 그대로
                // 주면 길찾기가 커서에서 가장 가까운 물칸(북쪽부터 훑는다)으로 밀어, 항구 코앞에서 어귀 아닌 데로 돌아
                // 들어갔다(버그 리포트 #30). 보정이 없어도 겨눈다 — 어귀에 다가서면 Sail 이 곧장 들인다(버그 리포트 #50).
                _portAim = _onLand ? null : PortAimAt(_targetX, _targetY);
                if (_portAim is { } mouth)
                    (_targetX, _targetY) = mouth;
                // 항해사와 나침반이 있으면 곧장 돌지 않고 바닷길의 첫 길목으로 돈다(0x0048EE2E).
                // 커서가 항구 아닌 육지 위면 보정 없이 커서 쪽으로 곧장 간다(요청) — 길찾기는 커서에서 가장 가까운 물칸을 닿을 자리로
                // 삼아, 그 물이 육지 반대편이면 해안을 돌아 엉뚱한 쪽으로 갔다. 원본과 다르다.
                _assistAim = false;
                if (PathAssist && !_onLand && (_portAim != null || !IsLand(_targetX, _targetY)) && NextWaypoint(_targetX, _targetY) is { } step)
                {
                    _targetX = step.X;
                    _targetY = step.Y;
                    _assistAim = true;
                }
            }
            if (AutoSailing || (!(_mouseInside && SteerArmed) && TestCursorCell == null))
            {
                _portAim = null;
                _assistAim = false;
            }
            _hasHeadingTarget = AutoSailing || (_mouseInside && SteerArmed) || TestCursorCell != null;
            Sail(dt);
            // <b>멈춤과 커서 놓침을 먼저 적는다.</b> 이 둘은 뱃머리가 안 도는 까닭인데,
            // 예전 줄은 그래도 "커서 쪽으로 항해 중" 이라 적어 서 있는 배와 구별이 안 됐다.
            Status = AutoSailing
                ? $"{(_onLand ? "자동이동" : "자동항해")} 중 {_shipX:F1}, {_shipY:F1} 칸 · 방향 {HeadingName} · " +
                  (Paused ? "멈춤(창이 떠 있다)" : $"마디 {_autoIndex + 1}/{AutoRouteCount} 쪽으로")
                : $"{(_onLand ? "말" : "배")} {_shipX:F1}, {_shipY:F1} 칸 · 방향 {HeadingName} · " +
                     (Paused ? "멈춤(창이 떠 있다)"
                             : _anchored ? (_onLand ? "멈춰 서 있다" : "닻을 내리고 정박 중")
                             : _blocked ? (_onLand ? "바다에 막혔습니다" : "육지에 막혔습니다")
                             : !_mouseInside ? "가던 쪽으로(커서 놓침)"
                             : _onLand ? "커서 쪽으로 이동 중" : "커서 쪽으로 항해 중") +
                     (_ship.IsAttached ? "" : " · 그림은 구워 둔 것");
        }
        else
        {
            // 게임 함대를 따라가는 예전 방식.
            var cell = _ship.TryReadCell();
            if (cell != null)
            {
                _targetX = cell.Value.CellX;
                _targetY = cell.Value.CellY;
                if (!_shipKnown) { _shipX = _targetX; _shipY = _targetY; _shipKnown = true; }
                Status = $"게임 함대 {_targetX:F1}, {_targetY:F1} 칸";
            }
            else
            {
                Status = _ship.IsAttached ? "게임이 아직 항해 중이 아닙니다" : "게임(cds_95)이 떠 있지 않습니다";
            }
            // 표본이 띄엄띄엄 와도 이어져 보이도록 조금씩 따라붙는다.
            _shipX += (_targetX - _shipX) * 0.15;
            _shipY += (_targetY - _shipY) * 0.15;
            var spr0 = _ship.TryReadSprite();
            if (spr0 != null) UploadGameSprite(spr0);
            _renderer.SetShipHi(null, 0);
            _spriteKey = null;   // 이쪽에서 올린 그림은 우리 뱃머리와 무관하다 — 돌아가면 다시 올린다
            return;
        }

        // 원본이 떠 있으면 그 그림을(함선 종류에 맞는 4벌 중 하나), 아니면 asset/ship 의 것을 쓴다.
        // 같은 그림이면 게임 메모리를 읽지도, 텍스처를 올리지도 않는다 — 뱃머리가 그대로면
        // 프레임마다 할 일이 없다.
        var key = (_heading, _onLand, _ship.IsAttached, _onLand ? _walkPhase : 0,
                   ShipSprites.Generation);
        if (_spriteKey == key) return;

        var indices = _ship.IsAttached
            ? _ship.TryReadSprite(_heading, _onLand, _onLand ? _walkPhase : -1)
            : null;
        // 고해상도 그림은 우리 그림(asset)으로 바다에 떠 있을 때만 건다 — 원본에서 읽은 그림과 말에는 짝이 없다.
        var hi = indices == null && !_onLand ? ShipSprites.HiFrame(_heading) : null;
        _renderer.SetShipHi(hi?.Pixels, hi?.Side ?? 0);

        if (indices != null) UploadGameSprite(indices);
        else
        {
            var frame = ShipSprites.Frame(_heading, _onLand, _onLand ? _walkPhase : -1);
            if (!frame.IsEmpty)
            {
                _renderer.SetSprite(frame);
                _spriteReady = true;
                _lastIndices = null;
                _dirty = true;
            }
        }
        _spriteKey = key;
    }

    /// <summary>원본에서 읽은 팔레트 색인 그림을 색으로 풀어 올린다. 색인 0 은 비침이다.</summary>
    private void UploadGameSprite(byte[] indices)
    {
        // 같은 그림이면 아무것도 하지 않는다. 게임 함대를 따라가는 쪽은 방향을 우리가 모르므로
        // 그림 자체를 견줘야 안다(2304바이트뿐이라 프레임마다 견줘도 싸다).
        if (_lastIndices != null && _lastIndices.AsSpan().SequenceEqual(indices)) return;
        _lastIndices = [.. indices];
        _dirty = true;

        for (int i = 0; i < _spriteBuf.Length; i++)
        {
            int ix = indices[i];
            _spriteBuf[i] = ix == 0
                ? 0u
                : 0xFF000000u | (uint)((OceanPalette.Rgb[ix * 3] << 16)
                                     | (OceanPalette.Rgb[ix * 3 + 1] << 8)
                                     | OceanPalette.Rgb[ix * 3 + 2]);
        }
        _renderer.SetSprite(_spriteBuf);
        _spriteReady = true;
    }

    /// <summary>
    /// 커서 쪽으로 뱃머리를 돌리고, 틱마다 그 <b>뱃머리로</b> 한 걸음 나아간다.
    /// 커서는 바라는 쪽만 정한다 — 커서 자리에 도착해서 멈추는 것도, 창 밖으로 나갔다고
    /// 서는 것도 아니다. 한 번 뱃머리를 잡으면 막힐 때까지 그 쪽으로 간다.
    /// </summary>
    /// <remarks>
    /// 원본의 조타 그대로다(볼트 <c>86.분석-바다 조타(커서 방향·뱃머리·이동 벡터)</c>).
    /// <code>
    ///   커서 → 바라는 쪽   0x0048ECC2   기울기 1/2·2 로 가르는 8방위(늘 짝수)
    ///   한 틱 돌기·가기    0x0048D0A0   뱃머리를 1~3 눈금 돌리고 그 벡터로 나아간다
    ///   누산 += 벡터[h] * 이동값        (x 는 * 경도보정 / 100)   0x0048D23A
    /// </code>
    /// <b>이동 벡터를 따로 두면 안 된다.</b> 예전에는 커서 각을 16방위로 꺾어 그대로 이동
    /// 벡터로 삼았는데, 배 그림은 뱃머리를 둘로 접은 여덟 장뿐이라(<c>h &gt;&gt; 1</c>) 홀수
    /// 방위로 갈 때마다 선체가 <b>22.5도 틀어진 채</b> 갔다 — 배가 옆으로 미끄러져 보이던
    /// 것이 그것이다. 바라는 쪽을 짝수로만 내고 이동을 뱃머리 벡터로 되돌리면, 서 있을 때는
    /// 늘 그림과 맞고 도는 동안만 원본처럼 잠깐 어긋난다.
    ///
    /// 죽은 구역(<see cref="TurnDeadZoneCells"/>)은 우리 것이다 — 원본은 커서가 배 한가운데에
    /// 와도 동쪽으로 돌린다.
    /// </remarks>
    private void Sail(double dt)
    {
        if (Paused) { _tickAccum = 0; (_prevShipX, _prevShipY) = (_shipX, _shipY); return; }

        // 커서가 창 밖으로 나가도 배는 가던 쪽으로 계속 간다. 커서는 바라는 쪽을 바꿀 때만 쓴다.
        // 자동항해 중에는 커서 대신 다음 마디가 같은 몫을 한다(_hasHeadingTarget).
        double dx = _targetX - _shipX, dy = _targetY - _shipY;
        if (_hasHeadingTarget && dx * dx + dy * dy > TurnDeadZoneCells * TurnDeadZoneCells)
        {
            int want = (Sector8(dx, dy) + HeadingZeroOffset) & 0xF;
            _desired = want;
            _making = true;
        }

        _tickAccum += dt;
        while (_tickAccum >= TickSeconds)
        {
            _tickAccum -= TickSeconds;
            (_prevShipX, _prevShipY) = (_shipX, _shipY);
            Ticks++;                       // 날 눈금은 서 있어도 쌓인다(0x0044AF90)
            Turn();

            // 닻을 내렸으면 뱃머리만 돌고 그 자리에 선다 — 원본도 돌기가 닻 검사보다 앞이라,
            // 서서 뱃머리를 맞춰 두었다가 닻을 올리면 곧바로 그 쪽으로 나아간다.
            if (_anchored || !_making) continue;

            var (step, driftX, driftY) = Push();
            var (vx, vy) = HeadingVector();

            // 가로는 경도 보정만큼 늘린다(0x0048D23A) — 위도가 높을수록 경도 한 칸이 짧아서,
            // 같은 걸음이라도 지도 위에서는 더 많은 칸을 지난다. 해류도 같은 값을 받는다.
            double lon = Engine.Sea.Sailing.LonScale(ShipLatLon.Lat);
            if (AimStep(step) is { } aim)
            {
                Step(aim.X, aim.Y);
                Steps++;
                continue;
            }
            Step(vx * step * lon + driftX, vy * step + driftY);
            Steps++;
            if (AutoSailing) UpdateStuckGuard();
        }
    }

    /// <summary>커서가 가리키는 항구의 어귀 물칸(<see cref="PortAimAt"/>). 커서 조타 중이 아니거나 항구가 아니면 null.</summary>
    private (double X, double Y)? _portAim;

    /// <summary>지금 목표(<see cref="_targetX"/>)가 길찾기 보정이 준 길목인지 — 커서 쪽이 아니라 닿아야 할 자리다.</summary>
    private bool _assistAim;

    /// <summary>어귀 물칸이 이 칸 수(도는 원이 크면 그 지름 + 1, <see cref="AimSlideReach"/> 까지) 안이고 곧게 물로 이어지면 뱃머리 대신 곧장 들어선다.</summary>
    private const double PortDockReach = 3.0;

    /// <summary>막혔을 때 이 칸 수 안의 길목 · 어귀로 곧게 물이 이어지면 그 쪽으로 비켜 나간다.</summary>
    private const double AimSlideReach = 8.0;

    /// <summary>곧장 들어설 때의 가장 작은 걸음(칸) — 맞바람에 걸음이 0 이어도 어귀 코앞에서 서 버리지 않게.</summary>
    private const double PortDockMinStep = 0.2;

    /// <summary>
    /// 이번 틱에 뱃머리 벡터 대신 <b>목표로 곧장</b> 갈 걸음(칸). 그럴 때가 아니면 null.
    /// </summary>
    /// <remarks>
    /// 커서 조타는 원본 그대로 바라는 쪽을 8방위로만 내고 뱃머리를 한 틱에 1~3 눈금씩 돌린다. 그래서 커서를 항구에 대면
    /// 어귀가 도는 원 안에 들거나 8방위 사이에 끼어, 배가 코앞에서 어귀를 지나쳐 뱅글뱅글 돌거나 해안에 대고 서 버렸다
    /// (버그 리포트 #50 — 원본도 같다, <c>0x0048ECC2</c> 에 멈추는 조건이 없다). 이제 두 경우만 곧장 간다.
    /// <code>
    ///   어귀가 가깝다   커서가 항구 위이고 어귀 물칸이 PortDockReach(도는 원이 크면 그 지름 + 1, 8칸까지) 안, 곧게 물이면 → 어귀로
    ///   막혔다         길목 · 어귀가 AimSlideReach 안이면 → 곧게 물이면 그 쪽으로, 아니면 22.5도씩 벌려 나아갈 수 있는 쪽으로
    ///                  (8방위 뱃머리가 물길 옆 뭍 · 곶 모서리를 들이받은 것)
    /// </code>
    /// 해류는 안 받는다 — 어귀 코앞에서 밀려나면 또 돈다. 뱃머리는 여전히 목표 쪽으로 돌아 그림이 따라온다.
    /// </remarks>
    private (double X, double Y)? AimStep(double step)
    {
        if (_onLand || AutoSailing) return null;
        // 1. 어귀가 가깝고 곧게 물이면 들어선다.
        if (_portAim is { } mouth
            && AimToward(mouth, _blocked ? AimSlideReach : Math.Clamp(TurnRadiusCells * 2 + 1, PortDockReach, AimSlideReach),
                         Math.Max(step, PortDockMinStep), slide: false) is { } dock)
            return dock;
        if (!_blocked) return null;
        // 2. 막혔으면 길목(보정이 있으면) 쪽으로, 없으면 어귀 쪽으로 비킨다 — 굽은 물길에서는 어귀보다 길목이 옳은 쪽이다.
        if (_assistAim) return AimToward((_targetX, _targetY), AimSlideReach, step, slide: true);
        if (_portAim is { } port) return AimToward(port, AimSlideReach, Math.Max(step, PortDockMinStep), slide: true);
        return null;
    }

    /// <summary>
    /// 그 자리로 곧장 갈 한 걸음 — <paramref name="reach"/> 칸 밖이거나 걸음이 없으면 null. 곧게 물이 아니면 <paramref name="slide"/> 일 때만
    /// 목표 쪽에서 22.5도씩 벌려 나아갈 수 있는 쪽으로 비킨다(직각까지).
    /// </summary>
    private (double X, double Y)? AimToward((double X, double Y) aim, double reach, double step, bool slide)
    {
        double dx = WrapDx(aim.X - _shipX), dy = aim.Y - _shipY, far = Math.Sqrt(dx * dx + dy * dy);
        if (far > reach || step <= 0) return null;
        if (far < 1e-3) return (0, 0);   // 어귀 한가운데다 — 입항 물음을 이미 지나쳤으면(아니오) 여기 선다
        double go = Math.Min(step, far), ux = dx / far, uy = dy / far;
        if (SeaClear(aim)) return (ux * go, uy * go);
        if (!slide) return null;
        // 막혔는데 목표까지 곧게 물이 아니다 — 곶 모서리 · 물길 옆 뭍에 걸린 것이다. 다 막혔으면 뱃머리대로 둔다.
        foreach (int turn in AimSlideTurns)
        {
            double a = turn * Math.PI / 8, c = Math.Cos(a), sn = Math.Sin(a);
            double vx = (ux * c - uy * sn) * go, vy = (ux * sn + uy * c) * go;
            if (CanGo(_shipX + vx, _shipY + vy)) return (vx, vy);
        }
        return null;
    }

    /// <summary>막혔을 때 목표 쪽에서 벌려 보는 각(22.5도 눈금) — 가까운 쪽부터, 직각까지.</summary>
    private static readonly int[] AimSlideTurns = [1, -1, 2, -2, 3, -3, 4, -4];

    /// <summary>
    /// 커서 자리가 가리키는 항구의 어귀 물칸 — 항구 그림이 선 뭍(<see cref="PortUnder"/>)이거나, 어귀 네모(<see cref="TownsAt"/> 이 재는
    /// 바다 쪽 네모) 안의 물이면 그 도시의 <see cref="PortCellOf"/>. 아니면 null.
    /// </summary>
    /// <remarks>세비야 · 런던 · 암스테르담처럼 도시 칸이 물칸인 항구는 예전에 뭍만 보느라 어귀를 못 겨눴다.</remarks>
    private (double X, double Y)? PortAimAt(double x, double y)
    {
        if (PortUnder(x, y) is { } mouth) return mouth;
        if (_cities == null || IsLand(x, y)) return null;
        int fx = (int)Math.Floor(x), fy = (int)Math.Floor(y);
        for (int id = 0; id < CityExeTable.Count; id++)
        {
            if (CityOpen is { } open && !open(id)) continue;
            if (!_cities.TryCell(id, out int cx, out int cy, out int reach)) continue;
            int slack = TouchSlack + MouthSlack(id);
            if (fy < cy - TownSlack - slack || fy > cy + reach + slack) continue;
            int dx = fx - cx;
            if (dx > WorldMapRenderer.UnfoldedW / 2) dx -= WorldMapRenderer.UnfoldedW;
            if (dx < -WorldMapRenderer.UnfoldedW / 2) dx += WorldMapRenderer.UnfoldedW;
            if (dx < -TownSlack - slack || dx > reach + slack) continue;
            if (PortCellOf(id) is { } cell) return (_shipX + WrapDx(cell.X - _shipX), cell.Y);
        }
        return null;
    }

    /// <summary>
    /// 커서 쪽을 <b>8방위</b> 하나로. 값은 늘 짝수다.
    /// </summary>
    /// <remarks>
    /// 게임(<c>0x0048ECC2</c>)은 atan 표 없이 <c>dx-2dy · 2dx-dy · 2dx+dy · dx+2dy</c> 의
    /// 부호만 보고 가른다. 경계가 기울기 <c>1/2</c> 와 <c>2</c> 인 직선이라 칸 너비가 고르지
    /// 않다 — <b>동서남북 칸이 53도, 대각 칸이 37도</b>다. 여기서는 같은 경계를 크기 비교로
    /// 낸다.
    /// </remarks>
    /// <param name="dx">동쪽이 +.</param>
    /// <param name="dy">남쪽(화면 아래)이 +.</param>
    private static int Sector8(double dx, double dy)
    {
        double ax = Math.Abs(dx), ay = Math.Abs(dy);
        if (ay * 2 <= ax) return dx >= 0 ? 12 : 4;             // 동 · 서 (가운데면 원본처럼 동)
        if (ax * 2 <= ay) return dy > 0 ? 8 : 0;               // 남 · 북
        return dx > 0 ? (dy > 0 ? 10 : 14) : (dy > 0 ? 6 : 2); // 남동 · 북동 · 남서 · 북서
    }

    /// <summary>
    /// 한 틱 만큼 뱃머리를 바라는 쪽으로 돌린다. 게임 <c>0x0048D0A0</c> 의 앞머리다.
    /// </summary>
    /// <remarks>
    /// 배는 종류마다 한 틱에 <b>1~3 눈금</b>씩만 돈다(<c>0x00569FC0</c>, <see cref="TurnRateOf"/>).
    /// 말은 곧장 돈다. 게임 방위는 반시계가 +라, 가까운 쪽으로 돌되 정반대(여덟 눈금)면
    /// 시계로 돈다.
    /// </remarks>
    private void Turn()
    {
        if (_heading == _desired) return;
        if (_onLand) { _heading = _desired; return; }

        int rate = TurnRateOf?.Invoke() ?? Engine.Sea.Sailing.DefaultTurnRate;
        for (int i = 0; i < rate && _heading != _desired; i++)
        {
            int d = (_desired - _heading) & 0xF;
            _heading = (_heading + (d < 8 ? 1 : -1)) & 0xF;
        }
    }

    /// <summary>
    /// 지금 뱃머리의 단위 벡터. 배가 나아가는 쪽이 <b>이것뿐</b>이다.
    /// </summary>
    /// <remarks>
    /// 게임 방위 벡터표(<c>0x00569558</c>, 크기 64)를 그대로 쓴다 — 해류가 쓰는 표와 같은
    /// 것이라 둘이 어긋날 일이 없다. 바람표를 못 읽었으면 각으로 대신 짓는다.
    /// </remarks>
    private (double X, double Y) HeadingVector()
    {
        if (_wind != null)
        {
            var (vx, vy) = _wind.Vector(_heading);
            return (vx / (double)WindTable.VectorLength, vy / (double)WindTable.VectorLength);
        }

        // 게임 방위는 반시계다 — 번호를 시계 각으로 되돌려 쓴다.
        double a = ((16 - _heading) & 0xF) * (Math.PI * 2 / 16);
        return (Math.Sin(a), -Math.Cos(a));
    }

    /// <summary>
    /// 이 걸음에 나아갈 칸 수와, 해류가 옆으로 미는 만큼.
    /// </summary>
    /// <remarks>
    /// 원본 셈 그대로다(볼트 <c>30.분석-항해 속도(돛·바람·해류)</c>).
    /// <code>
    ///   속도  = 0x0048BCF0()                         ; 추진력 x (풍속+1) x 돛효율 / 100
    ///   부류 1 : 이동 = 9 * 속도 / 10        + 해류
    ///   그 밖  : 이동 = (3 * 속도 + 54) / 10 , 해류 없음
    /// </code>
    /// <b>부류는 칸 그림 번호가 가른다.</b> 게임 부류표(<c>0x004CD048</c>)에서 부류 1 인
    /// 그림은 <c>0x80</c> 하나뿐이고, 바다 칸은 <c>...00</c> 과 <c>...80</c> 이 지도에
    /// 반반 섞여 있다 — 그래서 한 칸 걸러 두 식을 오간다.
    /// </remarks>
    private (double Step, double DriftX, double DriftY) Push()
    {
        if (FleetSpeed == null || _wind == null)
            return (CellsPerTick, 0, 0);

        int cell = WindTable.CellOf((int)(_shipX * OceanTiles.TileW), (int)(_shipY * OceanTiles.TileW));
        if (cell < 0) return (CellsPerTick, 0, 0);

        int month = MonthOf?.Invoke() ?? DefaultMonth;
        var wind = HeldWind(cell, month);
        int speed = FleetSpeed(wind.Dir, wind.Speed, _heading, _onLand);

        LastSpeed = speed;
        LastWind = (wind.Dir, wind.Speed, (wind.Dir - _heading) & 0xF);

        bool fast = FastTile();
        double step = Engine.Sea.Sailing.CellsPerTick(speed, fast, _onLand) * TestStepScale;
        LastFast = fast;
        LastStep = step;
        LastFlow = (0, 0);
        if (!fast || _onLand) return (step, 0, 0);

        var flow = _wind.CurrentAt(cell);
        LastFlow = (flow.Dir, flow.Speed);
        if (flow.Speed <= 0) return (step, 0, 0);

        var (dx, dy) = _wind.Vector(flow.Dir);
        var (driftX, driftY) = Engine.Sea.Sailing.Drift(
            (dx, dy), flow.Speed, Engine.Sea.Sailing.LonScale(ShipLatLon.Lat));
        return (step, driftX, driftY);
    }

    /// <summary>항해지도의 색 — 안 밝힌 곳 · 바다 · 뭍(게임 색표 색인).</summary>
    /// <remarks>
    /// <c>0x00416AED</c> 가 <c>0x2E</c>(바다) · <c>0x18</c>(뭍) 을, <c>0x00416AFB</c> 가
    /// 안 밝힌 곳에 <c>0x1A</c> 를 넣는다. <c>0x1A</c> 는 크림빛(196,180,148)이라
    /// 펼쳐 놓은 양피지처럼 보인다.
    /// </remarks>
    private const byte ChartSea = 0x2E, ChartLand = 0x18, ChartUnknown = 0x1A;

    /// <summary>
    /// 항해지도 한 장을 BGRA 로 짓는다. 지도를 못 읽었으면 null.
    /// </summary>
    /// <remarks>
    /// 원본의 <c>0x00416A00</c> 그대로다. 점 하나가 칸 <b>4x4</b> 고, 그 열여섯 칸 가운데
    /// 뭍이 바다보다 많으면 뭍색이다(같으면 바다). <b>안 밝힌 점은 아예 안 본다</b> — 그 자리는
    /// 양피지로 남는다. 배·도시·발견물 같은 <b>표식은 하나도 안 찍는다</b>.
    /// </remarks>
    public uint[]? Chart(ExploredMap seen, out int width, out int height)
    {
        width = ExploredMap.Width;
        height = ExploredMap.Height;
        if (_world == null || _terrain == null) return null;

        int step = ExploredMap.CellsPerBlock;
        var argb = new uint[width * height];

        for (int by = 0; by < height; by++)
            for (int bx = 0; bx < width; bx++)
            {
                byte color = ChartUnknown;
                if (seen.Seen(bx, by))
                {
                    int water = 0, land = 0;
                    for (int y = 0; y < step; y++)
                        for (int x = 0; x < step; x++)
                        {
                            int off = RawAt(bx * step + x, by * step + y).Offset;
                            if (IsSeaClass(CellAt(off))) water++;
                            else land++;
                        }
                    color = land > water ? ChartLand : ChartSea;
                }

                argb[by * width + bx] = PaletteBgra(color);
            }

        return argb;
    }

    /// <summary>
    /// 두 칸 사이 바닷길 — 인물 함대가 쓴다(<see cref="Local.Helpers.PersonWorld.SeaRouter"/>). 지도를 못 읽었거나 못 찾으면 null.
    /// </summary>
    /// <remarks>뒤 일꾼에서 부르므로 지금 지도 배열을 붙들어 둔 채 찾는다.</remarks>
    public List<(double X, double Y)>? SeaRouteBetween((double X, double Y) from, (double X, double Y) to)
    {
        var (world, terrain) = (_world, _terrain);
        return world == null || terrain == null ? null : Engine.Sea.SeaPathfinder.FindRoute(world, terrain, from, to);
    }

    /// <summary>그 칸이 육지인지 — 지도 그림(<see cref="Chart"/>)과 같은 셈이다. 지도를 못 읽었으면 null.</summary>
    public bool? IsLandCell(int cellX, int cellY) =>
        _world == null || _terrain == null ? null : !IsSeaClass(CellValue(cellX, cellY));

    /// <summary>
    /// 지도 그림에서 바다로 치는 칸인지 — 부류(<c>0x00426710</c> = <c>0x004CD048[타일]</c>)가
    /// <b>0·1</b> 일 때만이다. 음수를 포함한 그 밖은 뭍이다.
    /// </summary>
    private bool IsSeaClass(int cell) => _terrain!.ClassOfCell(cell) is 0 or 1;

    /// <summary>게임 색표 색인 하나를 BGRA 한 점으로.</summary>
    private static uint PaletteBgra(byte index)
    {
        int k = index * 3;
        return 0xFF000000u
             | ((uint)GamePalette.Rgb[k] << 16)
             | ((uint)GamePalette.Rgb[k + 1] << 8)
             | GamePalette.Rgb[k + 2];
    }

    /// <summary>주변지도의 색 — 배 · 도시 · 발견물 · 뭍 · 바다 · 극지 밖(게임 색표 색인).</summary>
    /// <remarks>
    /// <c>0x00416CB4</c> 배 · <c>0x00416DE2</c> 도시 · <c>0x00416DE7</c> 발견물 ·
    /// <c>0x00416DDD</c> 뭍 · <c>0x00416DEC</c> 바다. 칸y 가 1250 밖인 줄은 <c>0x49</c>
    /// (24,20,12 거의 검정)로 채운다.
    /// </remarks>
    private const byte NearShip = 0x0A, NearCity = 0x24, NearFind = 0x38,
                       NearLand = 0x18, NearSea = 0x2E, NearPole = 0x49;

    /// <summary>주변지도가 한 점에 나아가는 거리 밑값(1/16 칸). 원본은 <c>측량 + 2</c> 다.</summary>
    public const int LocalStepBase = 2;

    /// <summary>WORLD.CDS 칸 낱말에서 <b>그림이 박힌 칸</b>(도시·발견물 그림 조각)을 뜻하는 비트.</summary>
    private const int PictureBit = 0x8000;

    /// <summary>발견물 칸 깃발 — 내가 찾았다 · 발표됐다.</summary>
    private const byte FindFound = 1, FindAnnounced = 2;

    /// <summary>
    /// 주변지도 한 장을 BGRA 로 짓는다. 지도를 못 읽었거나 배가 없으면 null.
    /// </summary>
    /// <remarks>
    /// 원본의 <c>0x00416B60(칸x, 칸y, 측량 + 2)</c> 다. 항해지도와 크기는 같은데
    /// (<b>625 x 313</b>) <b>배 둘레를 크게 본 것</b>이고, 밝힘과 상관없이 다 보인다.
    /// <code>
    ///   416ba6  왼쪽 끝 = 배칸x * 16 - 625 * r / 2       (자리는 1/16 칸)
    ///   416bcf  위  끝 = 배칸y * 16 - 313 * r / 2
    ///   416df4  한 점에 r 만큼 나아간다
    ///   줄마다  칸y = 위 &gt;&gt; 4 — -1 이면 윗줄을 옮겨 적고(0x4B7E47), 1250 밖이면 0x49
    ///   점마다  칸x = ((x &gt;&gt; 4) + 2500) % 2500, 앞 점과 칸이 같으면 앞 점 색 그대로
    /// </code>
    /// <c>r</c> 이 <c>측량 + 2</c> 라 측량 0 이면 한 점이 <b>1/8 칸</b>이다 — 칸 하나가 8x8
    /// 점으로 커지고, 화면에는 78 x 39 칸쯤이 담긴다. 측량이 오르면 한 점이 넓어져
    /// <b>더 멀리</b> 보인다.
    ///
    /// 도시·발견물은 <b>그림이 박힌 칸</b>(<see cref="PictureBit"/>)에서만 색이 바뀐다 —
    /// 둘레를 네모로 칠하는 것이 아니라 그림 조각 모양 그대로 밝아진다(<see cref="NearPaint"/>).
    /// </remarks>
    /// <param name="log">발견물. 없으면 발견물 점이 안 선다.</param>
    /// <param name="player">주인공. 찾은 것·발표한 것을 본다.</param>
    /// <param name="cityShown">지도에 뜨는 도시인지 — 알고(<c>+0x04 &amp; 1</c>) 서 있는
    /// (<c>!(+0x04 &amp; 4)</c>) 도시만 참이다. null 이면 모두 뜬다.</param>
    /// <param name="survey">측량술. <c>r = 측량 + 2</c> 가 된다.</param>
    public uint[]? LocalChart(DiscoveryLog? log, Player player, Func<int, bool>? cityShown,
                              int survey, out int width, out int height)
    {
        width = ExploredMap.Width;
        height = ExploredMap.Height;
        if (_world == null || _terrain == null || !_shipKnown) return null;

        int r = Math.Max(0, survey) + LocalStepBase;
        int shipX = Wrap((int)Math.Floor(_shipX)), shipY = (int)Math.Floor(_shipY);
        int left = shipX * 16 - width * r / 2;
        int top = shipY * 16 - height * r / 2;

        var cities = CityCells(cityShown);
        var finds = FindCells(log, player);
        uint pole = PaletteBgra(NearPole);

        var argb = new uint[width * height];
        for (int py = 0; py < height; py++)
        {
            int row = py * width;
            int cy = (top + py * r) >> 4;

            // 가장자리 한 줄은 윗줄을 그대로 옮겨 적는다(0x4B7E47).
            if (cy == -1 && py > 0)
            {
                Array.Copy(argb, row - width, argb, row, width);
                continue;
            }
            if (cy < 0 || cy >= WorldMapRenderer.CellH)
            {
                Array.Fill(argb, pole, row, width);
                continue;
            }

            int lastX = int.MinValue;
            uint last = 0;
            for (int px = 0; px < width; px++)
            {
                int cx = Wrap((left + px * r) >> 4);
                if (cx != lastX)
                {
                    lastX = cx;
                    last = PaletteBgra(NearPaint(cx, cy, shipX, shipY, cities, finds));
                }
                argb[row + px] = last;
            }
        }
        return argb;
    }

    /// <summary>
    /// 주변지도에서 그 칸이 무슨 색인지 — <c>0x00416C6E</c>.
    /// </summary>
    /// <remarks>
    /// <code>
    ///   칸 == 배칸                                → 0x0A (깜박이지 않는다)
    ///   w &amp; 0x8000 이면 dy·dx 0..2 로 (칸x-dx, 칸y-dy) 를 본다
    ///     그 칸이 도시 칸(0x4255A0)이고 반지름(+0x0C) &gt; dx, &gt; dy, 알고 서 있으면 → 0x24
    ///     그 칸이 발견물 칸(0x425640)이고 지도 그림이 있고(0x4AAE90 != FFFF)
    ///       (dx&lt;2 &amp;&amp; dy&lt;2 &amp;&amp; 내가 찾음) 또는 발표(+0x16 &amp; 0x80) 이면     → 0x38
    ///   부류 0·1 → 0x2E 바다, 그 밖 → 0x18 뭍
    /// </code>
    /// 힌트로 열린 못 찾은 발견물은 <b>안 선다</b> — 힌트 깃발 <c>0x08</c> 은 안 본다.
    /// </remarks>
    private byte NearPaint(int cx, int cy, int shipX, int shipY,
                           Dictionary<(int X, int Y), int> cities,
                           Dictionary<(int X, int Y), byte> finds)
    {
        if (cx == shipX && cy == shipY) return NearShip;
        // 사람 발견물에 빌려 얹은 그림 칸 — 원본 발견물처럼 찾았거나 발표된 것만 담겨 있다(HideCities).
        if (_landmarkChart.Count > 0 && _landmarkChart.Contains((cx, cy))) return NearFind;

        int w = CellAt(RawAt(cx, cy).Offset);
        if ((w & PictureBit) != 0)
        {
            for (int dy = 0; dy < 3; dy++)
            {
                int y = cy - dy;
                if (y < 0) continue;
                for (int dx = 0; dx < 3; dx++)
                {
                    var at = (Wrap(cx - dx), y);
                    if (cities.TryGetValue(at, out int reach) && reach > dx && reach > dy)
                        return NearCity;
                    if (finds.TryGetValue(at, out byte f)
                        && ((dx < 2 && dy < 2 && (f & FindFound) != 0) || (f & FindAnnounced) != 0))
                        return NearFind;
                }
            }
        }
        return IsSeaClass(w) ? NearSea : NearLand;
    }

    /// <summary>지도에 뜨는 도시가 앉은 칸과 그 반지름(<c>+0x0C</c>).</summary>
    private Dictionary<(int X, int Y), int> CityCells(Func<int, bool>? cityShown)
    {
        var cells = new Dictionary<(int X, int Y), int>();
        if (_cities is not { } table) return cells;

        for (int id = 0; id < CityExeTable.Count; id++)
        {
            if (cityShown != null && !cityShown(id)) continue;
            if (!table.TryCell(id, out int x, out int y, out int reach)) continue;
            cells[(Wrap(x), y)] = reach;
        }
        return cells;
    }

    /// <summary>
    /// 주변지도에 설 수 있는 발견물 — 지도 그림이 있고(<c>+0x54</c> 첫 칸이 FFFF 가 아님)
    /// 내가 찾았거나 발표된 것. 사각형 왼쪽 위 칸에 깃발을 단다.
    /// </summary>
    private static Dictionary<(int X, int Y), byte> FindCells(DiscoveryLog? log, Player player)
    {
        var cells = new Dictionary<(int X, int Y), byte>();
        if (log == null) return cells;

        foreach (var row in log.Table.Discoveries)
        {
            if (!row.HasPlace || row.Erase is not { Length: > 0 } block) continue;
            if (block[0] == DiscoveryTable.Keep) continue;

            byte flag = 0;
            if (player.HasFound(row.Id)) flag |= FindFound;
            if (player.HasAnnounced(row.Id)) flag |= FindAnnounced;
            if (flag == 0) continue;

            var at = (Wrap(row.X1), row.Y1);
            cells[at] = (byte)(cells.GetValueOrDefault(at) | flag);
        }
        return cells;
    }

    /// <summary>가로로 이어진 지도를 접는다.</summary>
    private static int Wrap(int cellX)
    {
        int w = WorldMapRenderer.UnfoldedW;
        cellX %= w;
        return cellX < 0 ? cellX + w : cellX;
    }

    /// <summary>발밑이 빠른 부류(부류 1 - 난바다)인지.</summary>
    /// <remarks>
    /// 원본은 <b>부류표</b>(<c>0x004CD048</c>)에 칸 값을 그대로 넣어 본다(<c>0x00426710</c>). 예전에는 칸 값의
    /// <c>0x80</c> 비트로 갈랐는데, 난바다 칸은 <c>0x800 · 0x880 · 0x900 · 0x980 ...</c> 이 물결 무늬로 섞여 있고
    /// 표에서는 <b>모두 부류 1</b> 이다 - 비트로 가르면 한 칸 걸러 느린 식(해류 없음)으로 떨어져, 역풍에 역류면
    /// 배가 칸마다 섰다 갔다 했다. 표를 못 읽었을 때만 옛 어림을 쓴다.
    /// </remarks>
    private bool FastTile()
    {
        if (_world == null) return false;
        var (_, _, _, _, off) = RawAt(_shipX, _shipY);
        if (_terrain != null) return _terrain.ClassOfCell(SailCellValue(_shipX, _shipY)) == 1;
        return (WorldMapRenderer.CellToTile(_world, off) & 0x80) != 0;
    }

    /// <summary>
    /// 한 걸음 옮긴다. 육지에 걸리면 가로·세로를 따로 밀어 본다 — 해안을 따라 미끄러지듯
    /// 나아가게 하려는 것이다. 둘 다 막히면 그 자리에 선다.
    /// </summary>
    private void Step(double dx, double dy)
    {
        if (CanGo(_shipX + dx, _shipY + dy)) { Move(dx, dy); _blocked = false; return; }
        // 자동항해는 걸음을 줄여서라도 다가선다 — 한 걸음이 한 칸을 넘는 빠른 배는 좁은 물길의 막다른
        // 모퉁이에서 온 걸음을 못 떼어 그대로 서 버린다.
        if (AutoSailing)
            for (double part = 0.5; part >= 0.25; part /= 2)
                if (CanGo(_shipX + dx * part, _shipY + dy * part)) { Move(dx * part, dy * part); _blocked = false; return; }
        if (dx != 0 && CanGo(_shipX + dx, _shipY)) { Move(dx, 0); _blocked = true; return; }
        if (dy != 0 && CanGo(_shipX, _shipY + dy)) { Move(0, dy); _blocked = true; return; }
        _blocked = true;
    }

    /// <summary>
    /// 말의 걸음 번호(0~7). 한 걸음 뗄 때마다 늘어 다리가 움직인다.
    /// </summary>
    /// <remarks>
    /// 원본도 이렇게 한다 — 지도 한 틱마다 <c>0x00569550</c> 이 늘고, 그림 번호가
    /// <c>(방향 &gt;&gt; 2) * 8 + 걸음</c> 이다. 우리 틱은 0.1초라 여덟 걸음이 0.8초에 돈다.
    /// 멈춰 있으면 늘지 않으므로 선 말은 다리도 선다.
    /// </remarks>
    private int _walkPhase;

    private void Move(double dx, double dy)
    {
        if (_onLand && (dx != 0 || dy != 0))
            _walkPhase = (_walkPhase + 1) % ShipSprites.WalkPhases;

        _shipX += dx;
        _shipY += dy;
        // 지도 밖으로는 못 나간다. 가로는 이어져 있으므로 나머지로 접는다.
        // 접힌 바퀴 수를 세어 알린다 — 세계일주 장면이 이 값으로 「며칠 어긋났다」를 센다
        // (0x0047D11B: 경도가 0 밑이면 +40000 하며 −1, 40000 을 넘으면 −40000 하며 +1).
        double laps = Math.Floor(_shipX / WorldMapRenderer.UnfoldedW);
        _shipX -= laps * WorldMapRenderer.UnfoldedW;
        if (laps != 0) Lapped?.Invoke((int)laps);
        _shipY = Math.Clamp(_shipY, 0, WorldMapRenderer.CellH - 1);
    }

    /// <summary>
    /// 게임 지형표. 칸을 지날 수 있는지는 이것이 가른다.
    /// </summary>
    private TerrainTable? _terrain;

    /// <summary>지금 모드에서 지날 수 있는 칸인지. 배는 물을, 말은 뭍을 간다.</summary>
    /// <remarks>
    /// 원본이 쓰는 표를 그대로 본다(<see cref="TerrainTable"/>) — 칸의 <b>첫 바이트</b>로
    /// 부류를 찾고, 0·1 이면 물, 2 이상이면 뭍이다.
    ///
    /// 예전에는 그림을 그리려고 재어 둔 육지 비율이 반을 넘으면 막았다. 그것은 색을 섞는
    /// 비율이지 통행 규칙이 아니어서, 런던 앞 하구처럼 육지가 50~55% 인 칸이 막혀
    /// 원본에서는 들어가지는 데를 못 들어갔다. 표를 못 읽을 때만 그 어림으로 물러선다.
    /// </remarks>
    private bool CanGo(double cellX, double cellY)
    {
        if (_terrain != null && _world != null)
        {
            return _onLand ? _terrain.CanWalk(CellValue(cellX, cellY)) : _terrain.CanSail(SailCellValue(cellX, cellY));
        }

        double land = LandRatioAt(cellX, cellY);
        return _onLand ? land >= WalkMinLandRatio : land < SailMaxLandRatio;
    }

    /// <summary>
    /// 그 자리에서 가장 가까운 물칸. 한 칸씩 넓혀 가며 테두리만 훑는다.
    /// 못 찾으면(있을 수 없지만) 준 자리를 그대로 돌려준다.
    /// </summary>
    private (double X, double Y) NearestWater(double cellX, double cellY)
    {
        if (!IsLand(cellX, cellY)) return (cellX, cellY);
        for (int r = 1; r <= 64; r++)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Abs(dx) != r && Math.Abs(dy) != r) continue;   // 테두리만
                    double x = cellX + dx, y = cellY + dy;
                    if (!IsLand(x, y)) return (x, y);
                }
            }
        }
        return (cellX, cellY);
    }

    /// <summary>
    /// 그 칸이 배가 못 가는 땅인지. WORLD.CDS 의 지형값을 그대로 본다 —
    /// 0 이 바다, 1 이 육지, 그 밖은 바다와 육지가 섞인 해안 칸이다.
    /// </summary>
    private bool IsLand(double cellX, double cellY)
    {
        if (_terrain != null && _world != null)
            return !_terrain.CanSail(CellValue(cellX, cellY));
        return LandRatioAt(cellX, cellY) >= SailMaxLandRatio;
    }

    /// <summary>그 칸의 육지 비율(0 이면 온통 바다, 1 이면 온통 육지). 지도 밖은 육지로 본다.</summary>
    private double LandRatioAt(double cellX, double cellY)
    {
        if (_world == null) return 0;
        if (cellY < 0 || cellY >= WorldMapRenderer.CellH) return 1;

        int off = RawAt(cellX, cellY).Offset;
        byte terrain = (byte)(_world[off] & 0x7F);
        if (terrain == 0) return 0;   // 바다
        if (terrain == 1) return 1;   // 육지
        return WorldMapRenderer.GetCoastLandRatio(terrain);   // 해안 칸
    }

    /// <summary>
    /// 칸 좌표가 WORLD.CDS 파일 안에서 놓인 자리. 파일은 2500바이트 행이 2500줄이고,
    /// 짝수 행이 지도의 왼쪽 절반, 홀수 행이 오른쪽 절반이다(한 칸 2바이트).
    /// </summary>
    /// <summary>
    /// 그 칸의 값 — <b>두 바이트</b>다(아래가 지형, 위가 속성).
    /// </summary>
    /// <remarks>
    /// 지형 표는 이 값 열네 비트로 찾는다(<see cref="Engine.Table.TerrainTable"/>). 아래
    /// 한 바이트만으로 찾으면 같은 지형이라도 속성이 다른 칸을 못 지나는 것으로 본다.
    /// </remarks>
    private int CellValue(double cellX, double cellY) => CellAt(RawAt(cellX, cellY).Offset);

    /// <summary>
    /// 배가 지날 수 있는지 볼 칸 값 — 못 찾은 발견물 자리는 덮어 그린 값(<see cref="_placeCells"/>)이다.
    /// <b>배에만</b> 쓴다. 뭍 걷기 · 그림에까지 쓰면 덮개 칸의 부류가 어긋나 상륙한 말이 발견물 둘레에 끼었다.
    /// </summary>
    private int SailCellValue(double cellX, double cellY)
    {
        var at = RawAt(cellX, cellY);
        return _placeCells.TryGetValue((at.CellX, at.CellY), out ushort shown) ? shown : CellAt(at.Offset);
    }

    /// <summary>WORLD.CDS 의 그 자리에 적힌 칸 값.</summary>
    private int CellAt(int offset) =>
        _world == null || offset + 1 >= _world.Length
            ? 0
            : _world[offset] | (_world[offset + 1] << 8);

    private static (int CellX, int CellY, int Row, int Col, int Offset) RawAt(double cellX, double cellY)
    {
        int cx = (int)Math.Floor(cellX);
        int cy = (int)Math.Floor(cellY);
        cx -= (int)Math.Floor(cx / (double)WorldMapRenderer.UnfoldedW) * WorldMapRenderer.UnfoldedW;
        cy = Math.Clamp(cy, 0, WorldMapRenderer.CellH - 1);

        bool right = cx >= WorldMapRenderer.CellW;
        int col = right ? cx - WorldMapRenderer.CellW : cx;
        int row = cy * 2 + (right ? 1 : 0);
        return (cx, cy, row, col, row * WorldMapRenderer.RawStride + col * 2);
    }

    /// <summary>한 칸이 WORLD.CDS 안에서 어디에 어떻게 적혀 있는지. 좌표 겹쳐 보기에 쓴다.</summary>
    public readonly record struct CellInfo(
        double X, double Y, int CellX, int CellY,
        int Row, int Col, int Offset, byte Terrain, byte Attr, int Tile, double LandRatio);

    /// <summary>지금 배가 선 칸.</summary>
    /// <summary>
    /// 날짜변경선을 넘을 때 부른다 — 동으로 넘으면 +1, 서로 넘으면 −1 이다(<c>0x0047D11B</c>).
    /// </summary>
    public Action<int>? Lapped;

    public CellInfo? ShipCell => _shipKnown ? Describe(_shipX, _shipY) : null;

    /// <summary>
    /// 지금 선 칸의 <b>지형 부류</b>(0~6). 모르면 -1.
    /// </summary>
    /// <remarks>
    /// 원본도 뭍 사건을 이 값으로 가른다 — <c>0x00426740</c> 이 자리를 열여섯으로 나눠
    /// 칸을 잡고, 그 칸의 그림 번호(하위 열넉 비트)로 부류표(<c>0x004CD048</c>)를 찾는다.
    /// 짐승과 회오리는 <b>2</b>, 독충은 <b>6</b> 에서만 난다.
    /// </remarks>
    public int TerrainClass =>
        _terrain != null && ShipCell is { } cell
            ? _terrain.ClassOfCell(CellValue(cell.CellX, cell.CellY))
            : -1;

    /// <summary>커서가 가리키는 칸. 커서가 창 밖이면 null.</summary>
    public CellInfo? MouseCell => _mouseInside && _ready
        ? Describe(_lastOrigin.X + _mouse.X * _lastDpiX * _cellsPerPixel,
                   _lastOrigin.Y + _mouse.Y * _lastDpiY * _cellsPerPixel)
        : null;

    /// <summary>그 자리의 칸 정보를 모아 준다. 지도를 아직 안 읽었으면 값이 0 이다.</summary>
    private CellInfo? Describe(double cellX, double cellY)
    {
        if (_world == null) return null;
        var (cx, cy, row, col, off) = RawAt(cellX, cellY);
        byte terrain = (byte)(_world[off] & 0x7F);
        return new CellInfo(cellX, cellY, cx, cy, row, col, off,
                            terrain, _world[off + 1],
                            WorldMapRenderer.CellToTile(_world, off),
                            LandRatioAt(cellX, cellY));
    }

    /// <summary>
    /// 닻을 내리거나 올린다. 내리면 배가 그 자리에서 즉시 서고, 다시 올리면 가던 쪽으로 간다.
    /// 도시에 들어가 있는 동안은 받지 않는다(<see cref="SeaBlocked"/>).
    /// </summary>
    /// <remarks>
    /// <b>뭍에서도 받는다.</b> 말에게 내릴 닻은 없지만 서고 가는 것은 같아야 해서,
    /// 같은 스위치를 쓰고 그림과 문구만 갈라 낸다 — 뭍에서는 닻 그림을 얹지 않고
    /// (그 자리에는 대 둔 배가 있다) 상태 줄도 "멈춰 서 있다" 로 나온다.
    /// </remarks>
    /// <returns>이제 서 있으면 true.</returns>
    public bool ToggleAnchor()
    {
        if (SeaBlocked) return false;
        _anchored = !_anchored;
        _tickAccum = 0;
        return _anchored;
    }

    /// <summary>
    /// 커서 자리를 알려 준다. 배는 이 쪽으로 나아간다. 도시에 들어가 있는 동안은
    /// 커서가 지도 위에 있어도 없는 셈 친다 — 도시 화면 옆을 스쳐도 뱃머리가 돌지 않게.
    /// </summary>
    public void SetMouse(Point p, bool inside)
    {
        _mouse = p;
        _mouseInside = inside && !SeaBlocked;
    }

    /// <summary>그 배율로 배를 가운데 두고 본다.</summary>
    private void LookAt(double cellsPerPixel)
    {
        _cellsPerPixel = cellsPerPixel;
        if (!_shipKnown) return;
        _centerX = _shipX;
        _centerY = _shipY;
    }

    /// <summary>휠 확대. 커서 밑 지점이 제자리에 남도록 한다.</summary>
    public void Zoom(int dir, Point cursor)
    {
        double f = dir > 0 ? 1 / 1.25 : 1.25;
        double next = Math.Clamp(_cellsPerPixel * f, 1.0 / 64, 4.0);
        if (Math.Abs(next - _cellsPerPixel) < 1e-9) return;

        // 커서가 가리키던 칸을 구해 두고, 배율을 바꾼 뒤 그 칸이 같은 자리에 오도록 가운데를 민다.
        double dx = cursor.X - ActualWidth / 2, dy = cursor.Y - ActualHeight / 2;
        double atX = _centerX + dx * _cellsPerPixel, atY = _centerY + dy * _cellsPerPixel;
        _cellsPerPixel = next;
        _centerX = atX - dx * _cellsPerPixel;
        _centerY = atY - dy * _cellsPerPixel;
    }

    public void BeginDrag(Point p) { _dragging = true; _dragStart = p; _dragCx = _centerX; _dragCy = _centerY; }
    public void EndDrag() => _dragging = false;

    public void Drag(Point p)
    {
        if (!_dragging) return;
        _follow = false;   // 손으로 끌면 따라다니기를 놓는다
        _centerX = _dragCx - (p.X - _dragStart.X) * _cellsPerPixel;
        _centerY = _dragCy - (p.Y - _dragStart.Y) * _cellsPerPixel;
    }

    /// <summary>
    /// 배를 그 화면 자리로 옮긴다. 뭍이면 가장 가까운 물칸으로 밀어 넣는다.
    /// 시작 자리를 손으로 잡을 때 쓴다.
    /// </summary>
    public void PlaceShipAt(Point p)
    {
        if (!_ready || SeaBlocked) return;
        StopAutoSail();   // 다른 자리로 옮기면 짜 둔 항로가 더는 안 맞는다
        double cx = _lastOrigin.X + p.X * _lastDpiX * _cellsPerPixel;
        double cy = _lastOrigin.Y + p.Y * _lastDpiY * _cellsPerPixel;
        cy = Math.Clamp(cy, 0, WorldMapRenderer.CellH - 1);
        (cx, cy) = NearestWater(cx, cy);

        _shipX = _targetX = cx;
        _shipY = _targetY = cy;
        _shipKnown = true;
        _blocked = false;
        _anchored = false;
        _tickAccum = 0;
        if (_follow) { _centerX = cx; _centerY = cy; }
    }

    /// <summary>시작 칸. 혹시 뭍이면(WORLD.CDS 가 다르면) 가장 가까운 물칸으로 밀어 낸다.</summary>
    private (double X, double Y) LisbonStart() => NearestWater(StartCellX, StartCellY);

    /// <summary>
    /// 배를 그 도시 앞바다에 갖다 놓는다(불러오기에 쓴다). 도시 번호가 표에 없으면 false.
    /// </summary>
    public bool PlaceAtCity(int cityId)
    {
        if (!_ready) return false;
        if (!GameMapCoords.TryCityCell(cityId, out double cx, out double cy)) return false;

        StopAutoSail();   // 다른 자리로 옮기면 짜 둔 항로가 더는 안 맞는다
        (cx, cy) = NearestWater(cx, cy);   // 도시 칸은 뭍이라 앞바다로 밀어 낸다
        _shipX = _targetX = cx;
        _shipY = _targetY = cy;
        _shipKnown = true;
        _blocked = false;
        _anchored = false;
        _onLand = false;
        _tickAccum = 0;
        _making = false;                   // 세워 둔다 — 커서가 다시 쪽을 줄 때까지
        _desired = _heading;
        _centerX = cx;
        _centerY = cy;
        _follow = true;
        _dirty = true;
        return true;
    }

    /// <summary>
    /// 바다에서 적을 배 자리. 뭍에 올라 있으면 대 둔 배 자리다. 자리를 모르면 null.
    /// </summary>
    public (double X, double Y)? SeaSpot =>
        !_shipKnown ? null : _onLand ? (_moored ? (_mooredX, _mooredY) : null) : (_shipX, _shipY);

    /// <summary>
    /// 배를 그 칸에 갖다 놓는다(바다에서 적은 판을 불러올 때). 뭍이면 가까운 물칸으로 민다.
    /// </summary>
    /// <param name="waterOnly">참이면 둘레에 물이 없을 때 안 옮긴다(발견물 지도 순간이동). 거짓이면 예전처럼 그 칸에 둔다(세이브 열기).</param>
    public bool PlaceAtSea(double x, double y, bool waterOnly = false)
    {
        if (!_ready) return false;
        // 내륙 깊이 짚어 둘레 64 칸에 물이 없으면 NearestWater 가 그 뭍 칸을 그대로 돌려준다 — 순간이동으로 배가 뭍
        // 한가운데 서 버렸다. 그때는 안 옮긴다.
        (x, y) = NearestWater(x, Math.Clamp(y, 0, WorldMapRenderer.CellH - 1));
        if (waterOnly && IsLand(x, y)) return false;
        StopAutoSail();   // 다른 자리로 옮기면 짜 둔 항로가 더는 안 맞는다
        _shipX = _targetX = x;
        _shipY = _targetY = y;
        _shipKnown = true;
        _blocked = false;
        _anchored = true;                  // 닻을 내린 채로 연다 — 곧바로 흘러가지 않게
        SteerArmed = false;                // 커서 조타도 잠든다(0x0048EB32 언저리)
        _onLand = false;
        _moored = false;
        _tickAccum = 0;
        _making = false;
        _desired = _heading;
        _centerX = x;
        _centerY = y;
        _follow = true;
        _dirty = true;
        return true;
    }

    /// <summary>배를 리스본 앞바다로 되돌린다.</summary>
    public void ResetToLisbon()
    {
        StopAutoSail();   // 다른 자리로 옮기면 짜 둔 항로가 더는 안 맞는다
        var (lx, ly) = LisbonStart();
        _shipX = _targetX = lx;
        _shipY = _targetY = ly;
        _shipKnown = true;
        _blocked = false;
        _anchored = false;
        _tickAccum = 0;
        _centerX = lx;
        _centerY = ly;
        _follow = true;
    }

    /// <summary>
    /// 배 둘레 <paramref name="radiusCells"/> 칸 안에 뭍이 있는지. 상륙할 수 있는 자리인지 볼 때 쓴다.
    /// </summary>
    /// <summary>
    /// 상륙할 수 있는 자리인지 — 배 칸 둘레 <b>3x3</b> 에 <b>부류 2(육지)</b> 칸이 있어야 한다
    /// (<c>0x0048B248</c>~<c>0x0048B25F</c> 의 <c>dx·dy −1..1</c> 과 <c>cmp eax, 2</c>).
    /// 산(3)·사막(4)·숲(6)에는 못 내린다.
    /// </summary>
    public bool IsNearLand()
    {
        if (!_shipKnown || _terrain == null) return false;
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if (_terrain.ClassOfCell(CellValue(_shipX + dx, _shipY + dy)) == PlainLandClass)
                    return true;
        return false;
    }

    /// <summary>내릴 수 있는 뭍의 지형 부류(<c>0x0048B25C</c> 의 <c>cmp eax, 2</c>).</summary>
    private const int PlainLandClass = 2;

    /// <summary>
    /// 커서 칸으로 가는 바닷길의 <b>첫 길목</b>. 길을 못 찾거나 이미 그 자리면 null 이다.
    /// 배 칸과 커서 칸이 그대로면 셈하지 않고 마지막 결과를 쓴다.
    /// </summary>
    /// <remarks>
    /// 예전에는 커서 칸만 보고 결과를 쥐고 있어서, 커서를 가만두면 배가 첫 길목을 지나친 뒤에도 그 길목으로
    /// 되돌아가려 해 해안선 · 좁은 물길에서 뱅글뱅글 돌았다. 배가 한 칸 옮길 때마다 다시 셈한다.
    /// </remarks>
    private (double X, double Y)? NextWaypoint(double toX, double toY)
    {
        if (_world == null || _terrain == null) return null;

        var want = ((int)Math.Floor(_shipX), (int)Math.Floor(_shipY), (int)Math.Floor(toX), (int)Math.Floor(toY));
        if (want == _assistFrom) return _assistStep;

        _assistFrom = want;
        _assistStep = null;

        // 해안 덤 없이 찾는다 — 덤을 매기면 해안에서 두세 칸 띄워 돌다가 커서 가까이 와서야 붙어, 해안을 훑으며
        // 도시를 찾기 어려웠다(버그 리포트 #20). 원본 길잡이는 고른 값이라 해안 바로 옆으로 간다.
        var route = Engine.Sea.SeaPathfinder.FindRoute(_world, _terrain, (_shipX, _shipY), (toX, toY), offShore: false);
        // 도는 원이 큰 배(빠른 카락)는 원 안에 든 길목을 못 밟고 그 둘레를 맴돈다 — 그런 길목은 지난 것으로 친다.
        // 길목은 이미 칸 한가운데다(SeaPathfinder.Simplify 의 Center). 예전에는 여기서 0.5 를 또 더해 길목마다 남동쪽
        // 모서리를 바라봐, 가까운 길목일수록 뱃머리가 비뚤어지고 뭍 모서리 너머를 바라보기도 했다(버그 리포트 #30).
        if (route is { Count: > 1 })
        {
            double radius = TurnRadiusCells;
            int at = 1;
            // 건너뛰는 것은 그 다음 길목이 곧게 물로 보일 때만이다 — 굽은 물길(템스 강)에서 원 안의 길목을 건너뛰고 뭍 너머의
            // 어귀를 바라보면, 그 쪽 뭍에 대고 서서 배 칸이 안 바뀌니 다시 셈하지도 않아 영영 섰다(버그 리포트 #50).
            while (at < route.Count - 1)
            {
                double gx = WrapDx(route[at].X - _shipX), gy = route[at].Y - _shipY;
                if (gx * gx + gy * gy > radius * radius || !SeaClear(route[at + 1])) break;
                at++;
            }
            _assistStep = route[at];
        }
        return _assistStep;
    }

    /// <summary>
    /// 그 자리가 뭍이고 어느 항구 도시의 어귀 네모(둘레 한 칸까지) 안이면 그 도시의 어귀 물칸(<see cref="PortCellOf"/>). 아니면 null.
    /// </summary>
    private (double X, double Y)? PortUnder(double x, double y)
    {
        if (_cities == null || !IsLand(x, y)) return null;
        int fx = (int)Math.Floor(x), fy = (int)Math.Floor(y);
        for (int id = 0; id < CityExeTable.Count; id++)
        {
            if (CityOpen is { } open && !open(id)) continue;
            if (!_cities.TryCell(id, out int cx, out int cy, out int reach)) continue;
            if (fy < cy - TownSlack - 1 || fy > cy + reach + 1) continue;
            int dx = fx - cx;
            if (dx > WorldMapRenderer.UnfoldedW / 2) dx -= WorldMapRenderer.UnfoldedW;
            if (dx < -WorldMapRenderer.UnfoldedW / 2) dx += WorldMapRenderer.UnfoldedW;
            if (dx < -TownSlack - 1 || dx > reach + 1) continue;
            if (PortCellOf(id) is { } mouth) return (_shipX + WrapDx(mouth.X - _shipX), mouth.Y);
        }
        return null;
    }

    /// <summary>
    /// 둘레 3x3 에서 가장 가까운 부류 2 칸. 없으면 null.
    /// </summary>
    /// <remarks>
    /// <b>몇 칸짜리 외딴 땅 조각은 뒤로 미룬다</b> — 원본은 칸을 플레이어가 고르지만 우리는 저절로 잡는다.
    /// 뤼베크 앞바다 동쪽에 본토와 끊긴 세 칸짜리 섬이 있어, 동쪽에서 들어와 성문으로 나서면 그 섬에 올라
    /// 걸어 나갈 데도, (성문으로 나섰으니) 배에 오를 수도 없었다(버그 리포트 #139). 큰 땅에 이어진 칸이
    /// 둘레 3x3 에 작은 조각뿐이면 7x7 까지 넓혀 큰 땅의 평지를 찾고, 그래도 없을 때만 작은 조각을 고른다
    /// (섬 바로 위 · 동쪽 물칸에서는 3x3 안에 본토 평지가 없다).
    /// </remarks>
    private (double X, double Y)? NearestPlainLand(int city = -1)
    {
        if (_terrain == null) return null;
        if (city >= 0 && PlainLandAtTown(city) is { } atTown) return atTown;
        (double X, double Y)? small = null;
        double nearSmall = double.MaxValue;
        for (int r = 1; r <= 3; r++)
        {
            (double X, double Y)? best = null;
            double near = double.MaxValue;
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    double x = Math.Floor(_shipX) + dx + 0.5, y = Math.Floor(_shipY) + dy + 0.5;
                    if (_terrain.ClassOfCell(CellValue(x, y)) != PlainLandClass) continue;
                    double far = (x - _shipX) * (x - _shipX) + (y - _shipY) * (y - _shipY);
                    if (far >= near) continue;
                    if (IsTinyLand(x, y))
                    {
                        if (r == 1 && far < nearSmall) { nearSmall = far; small = (x, y); }   // 3x3 의 작은 조각 — 마지막 물러설 자리
                        continue;
                    }
                    near = far;
                    best = (x, y);
                }
            if (best != null) return best;
            if (small == null) return null;   // 3x3 에 평지가 아예 없으면 예전처럼 부른 쪽이 가까운 뭍을 찾는다
        }
        return small;
    }

    /// <summary>
    /// 성문으로 나설 때 — 그 도시 <b>어귀 네모</b>(<see cref="CityAt"/> 이 재는 것) 안의 큰 땅 평지 가운데 배에 가장 가까운 칸. 없으면 null.
    /// </summary>
    /// <remarks>
    /// 배 둘레만 보면 물길 건너 맞은편 땅이 더 가까울 때가 있다. 이스탄불은 어귀 남쪽 한 줄이 마르마라 물길이고
    /// 그 너머가 아나톨리아라, 물길에 선 배에서 3x3 을 보면 아시아 쪽에 내렸다(버그 리포트 #140). 도시가 선 땅은
    /// 어귀 네모 안에 있으니 그 안에서 먼저 고른다 — 뤼베크 앞바다 섬도 네모 밖이다.
    /// </remarks>
    private (double X, double Y)? PlainLandAtTown(int city)
    {
        if (_terrain == null || _cities == null || !_cities.TryCell(city, out int cx, out int cy, out int reach)) return null;
        (double X, double Y)? best = null;
        double near = double.MaxValue;
        for (int y = cy - TownSlack - TouchSlack; y <= cy + reach + TouchSlack; y++)
            for (int x = cx - TownSlack - TouchSlack; x <= cx + reach + TouchSlack; x++)
            {
                // 배 쪽 자리로 옮겨 잰다 — 날짜변경선 너머 도시도 배와 같은 바퀴에 놓인다.
                double px = _shipX + WrapDx(x + 0.5 - _shipX), py = y + 0.5;
                if (_terrain.ClassOfCell(CellValue(px, py)) != PlainLandClass) continue;
                double far = (px - _shipX) * (px - _shipX) + (py - _shipY) * (py - _shipY);
                if (far >= near || IsTinyLand(px, py)) continue;
                near = far;
                best = (px, py);
            }
        return best;
    }

    /// <summary>그 칸에서 여덟 방향으로 이어진 땅이 <paramref name="limit"/> 칸이 안 되는지.</summary>
    private bool IsTinyLand(double x, double y, int limit = 24)
    {
        int w = WorldMapRenderer.UnfoldedW;   // 경도는 펼친 폭으로 돈다
        int sx = ((int)Math.Floor(x) % w + w) % w, sy = (int)Math.Floor(y);
        var seen = new HashSet<(int, int)> { (sx, sy) };
        var todo = new Queue<(int X, int Y)>();
        todo.Enqueue((sx, sy));
        int land = 1;   // seen 에는 물칸도 들어가니 땅은 따로 센다
        while (todo.Count > 0)
        {
            var (cx, cy) = todo.Dequeue();
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = ((cx + dx) % w + w) % w, ny = cy + dy;
                    if (ny < 0 || ny >= WorldMapRenderer.CellH) continue;
                    if (!seen.Add((nx, ny))) continue;
                    if (!IsLand(nx + 0.5, ny + 0.5)) continue;
                    if (++land >= limit) return false;
                    todo.Enqueue((nx, ny));
                }
        }
        return true;
    }

    /// <summary>배 둘레에 물이 있는지. 뭍에서 출항할 수 있는 자리인지 볼 때 쓴다.</summary>
    public bool IsNearWater(int radiusCells = 2) => IsNear(false, radiusCells);

    private bool IsNear(bool land, int radiusCells)
    {
        if (!_shipKnown) return false;
        for (int dy = -radiusCells; dy <= radiusCells; dy++)
            for (int dx = -radiusCells; dx <= radiusCells; dx++)
                if (IsLand(_shipX + dx, _shipY + dy) == land) return true;
        return false;
    }

    /// <summary>
    /// 대 둔 배 곁인지 — 해상 커맨드의 「승선」은 상륙한 자리(<c>0x005B63B8</c>·<c>0x005B63BC</c>)에서
    /// 가로세로 두 칸(1/16 눈금 0x20) 안일 때만 선다(<c>0x0048B397</c>). 경도는 한 바퀴 돌아 잰다.
    /// </summary>
    /// <remarks>
    /// <b>원본보다 넓게 네 칸으로 잡는다.</b> 배 · 말 그림이 세 칸 폭이라 두 칸으로는 화면에서 둘이 맞붙어 보여도
    /// 줄이 안 섰다 — 물가가 꺾인 자리에서는 더 다가갈 뭍도 없어 배에 못 오르는 것처럼 보였다.
    /// </remarks>
    public bool IsNearMoor(int radiusCells = 4)
    {
        if (!_onLand || !_moored || HidesPortShip) return false;
        double dx = _shipX - _mooredX, w = WorldMapRenderer.CellW;
        if (dx < -w / 2) dx += w;
        else if (dx > w / 2) dx -= w;
        return Math.Abs(dx) <= radiusCells && Math.Abs(_shipY - _mooredY) <= radiusCells;
    }

    /// <summary>
    /// 뭍에 올라 걷는 자리. 배에 타 있으면 null — 적을 때 쓴다(제독 <c>+0x114</c> 뭍 깃발 · <c>+0x310</c>/<c>+0x314</c> 지금 자리).
    /// </summary>
    public (double X, double Y)? AshoreSpot => _shipKnown && _onLand ? (_shipX, _shipY) : null;

    /// <summary>대 둔 배의 뱃머리. 적을 때 쓴다.</summary>
    public int MooredHeading => _mooredHeading & 0xF;

    /// <summary>
    /// 뭍에 오른 채로 판을 연다 — 배는 <paramref name="mooredX"/>·<paramref name="mooredY"/> 에 대 두고 사람은 걷던 칸에 선다.
    /// </summary>
    /// <remarks>
    /// 원본은 제독 <c>+0x114</c>(뭍 깃발 <c>0x005B61B4</c>) · <c>+0x310</c>/<c>+0x314</c>(지금 자리) ·
    /// <c>+0x318</c>/<c>+0x31C</c>(대 둔 배 자리)를 세이브에 적어(<c>0x0047C90C</c>~<c>0x0047C9C5</c>) 뭍에서 중단한
    /// 판을 뭍에서 잇는다. 대 둔 자리가 물이 아니면 가까운 물칸으로, 걷던 칸이 뭍이 아니면 가까운 뭍칸으로 민다.
    /// </remarks>
    public bool PlaceAshore(double x, double y, double mooredX, double mooredY, int mooredHeading)
    {
        if (!_ready) return false;
        StopAutoSail();
        (mooredX, mooredY) = NearestWater(mooredX, Math.Clamp(mooredY, 0, WorldMapRenderer.CellH - 1));
        y = Math.Clamp(y, 0, WorldMapRenderer.CellH - 1);
        var spot = NearestCell(x, y, wantLand: true, maxRing: 3);
        if (spot == null) return false;

        _mooredX = mooredX;
        _mooredY = mooredY;
        _mooredHeading = mooredHeading & 0xF;
        _moored = true;
        (_shipX, _shipY) = spot.Value;
        _targetX = _shipX;
        _targetY = _shipY;
        _shipKnown = true;
        _onLand = true;
        _blocked = false;
        _anchored = false;
        SteerArmed = false;
        _tickAccum = 0;
        _making = false;
        _desired = _heading;
        _centerX = _shipX;
        _centerY = _shipY;
        _follow = true;
        _dirty = true;
        return true;
    }

    /// <summary>
    /// 상륙. 가장 가까운 뭍으로 한 칸 올라서고 말로 바뀐다. 지날 수 있는 칸도 뒤집힌다.
    /// </summary>
    /// <param name="city">성문으로 나서는 도시. 주면 그 도시 어귀 안의 땅에 먼저 내린다(<see cref="PlainLandAtTown"/>).</param>
    public bool Land(int city = -1)
    {
        if (SeaBlocked || _onLand) return false;
        // 내리는 자리는 <b>둘레 3x3 의 부류 2 칸</b>이다 — 원본은 비트 0x4000 이 선 칸들을
        // 밝혀 주고 숫자판 1~9 로 고르게 하는데(0x0048B840 · 0x0048B95F), 우리는 고르개 없이
        // 가장 가까운 것을 잡는다. 그런 칸이 없으면 예전처럼 가까운 뭍을 찾는다.
        var spot = NearestPlainLand(city) ?? NearestCell(_shipX, _shipY, wantLand: true, maxRing: 3);
        if (spot == null) return false;

        StopAutoSail();   // 뭍에 오르면 자동항해는 뜻이 없다

        // 배는 지금 자리에 대 둔다 — 뭍에 있는 동안 그 자리에 남아 어디로 상륙했는지 보인다.
        // 성문으로 나선 것이면 부른 쪽이 곧바로 MooredInPort 를 세운다.
        _mooredInPort = false;
        // 원본도 자리를 적어 두었다가 출항할 때 그대로 되돌린다(0x004936DE).
        _mooredX = _shipX;
        _mooredY = _shipY;
        _mooredHeading = _heading;
        _moored = true;

        (_shipX, _shipY) = spot.Value;
        _targetX = _shipX;
        _targetY = _shipY;
        _onLand = true;
        _blocked = false;
        _anchored = false;
        _tickAccum = 0;
        if (_follow) { _centerX = _shipX; _centerY = _shipY; }
        return true;
    }

    /// <summary>출항. 가장 가까운 물칸으로 내려가 배로 돌아간다.</summary>
    public bool Embark()
    {
        if (SeaBlocked || !_onLand) return false;
        ShiftWind();   // 배에 오르면 바람을 다시 읽는다(0x0048EB94)

        // 대 둔 자리로 돌아간다 — 원본도 상륙할 때 적어 둔 자리를 그대로 되돌린다
        // (0x004936DE). 그 자리가 물이 아니게 됐으면(있을 수 없지만) 가까운 물칸으로 간다.
        var spot = _moored && !IsLand(_mooredX, _mooredY)
            ? (_mooredX, _mooredY)
            : NearestCell(_shipX, _shipY, wantLand: false, maxRing: 3);
        if (spot == null) return false;

        _moored = false;
        _mooredInPort = false;
        (_shipX, _shipY) = spot.Value;
        _targetX = _shipX;
        _targetY = _shipY;
        _onLand = false;
        _blocked = false;
        // 배에 오르면 <b>닻을 내린 채</b>고 커서 조타도 잠든다 — 왼쪽 클릭으로 출발한다
        // (0x0048B601 이 0x005B3A00 에 1, 0x0048B5F6 이 +0x104 에 0).
        _anchored = true;
        SteerArmed = false;
        _tickAccum = 0;
        if (_follow) { _centerX = _shipX; _centerY = _shipY; }
        return true;
    }

    /// <summary>둘레를 한 칸씩 넓혀 가며 원하는 쪽(뭍/물) 칸을 찾는다. 없으면 null.</summary>
    private (double X, double Y)? NearestCell(double cx, double cy, bool wantLand, int maxRing)
    {
        if (IsLand(cx, cy) == wantLand) return (cx, cy);
        for (int r = 1; r <= maxRing; r++)
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Abs(dx) != r && Math.Abs(dy) != r) continue;
                    double x = cx + dx, y = cy + dy;
                    if (y < 0 || y >= WorldMapRenderer.CellH) continue;
                    if (IsLand(x, y) == wantLand) return (x, y);
                }
        return null;
    }

    /// <summary>도시 중심이 이보다 멀면 항구 칸을 구해 볼 것도 없다. 거르는 데만 쓴다.</summary>
    private const double HarborSearchCells = 8;

    /// <summary>도시 ID -> 항구 칸(도시에서 가장 가까운 물칸). 한 번 구하면 들고 있는다.</summary>
    private readonly Dictionary<int, (double X, double Y)> _harbors = [];

    /// <summary>
    /// 배가 닿은 도시 ID. 없으면 -1.
    /// </summary>
    /// <remarks>
    /// <b>뭍과 같은 규칙이다.</b> 원본도 바다와 뭍을 <see cref="CityAt"/> 한 자리에서 가리고
    /// (<c>0x0048DA19</c>), <c>[0x005B61B4]</c> 로는 어느 표시를 볼지만 가른다 — 바다면
    /// 항구가 있는가(<c>+0x1C &amp; 1</c>), 뭍이면 성문이 있는가(<c>+0x1D &amp; 4</c>).
    /// 그 두 표시는 아직 안 든다.
    ///
    /// 예전에는 도시 앞 물칸을 따로 구해 거기서 두 칸 안에 들어야 물었다. 그 물칸은
    /// 도시 <b>중심</b>에서 가장 가까운 물을 찾은 것이라 도시 그림과 어긋나기 일쑤였고,
    /// 그래서 그림에 배를 바짝 붙여도 안 묻는 자리가 있었다.
    /// </remarks>
    public int NearestCity() => CityAt();

    /// <summary>도시 표. 도시가 앉은 칸과 차지하는 칸 수를 여기서 얻는다.</summary>
    private CityExeTable? _cities;

    /// <summary>
    /// 도시 칸에서 <b>왼쪽·위로</b> 이만큼 더 나가도 닿은 것으로 친다(<c>0x0048DA29</c> 의
    /// <c>dx &lt;= 1</c>).
    /// </summary>
    private const int TownSlack = 1;

    /// <summary>
    /// 배·말 그림이 제 칸에서 사방으로 뻗는 칸 수. 그림이 세 칸 폭이고 <b>칸 가운데에</b>
    /// 놓이므로 한 칸이다(<see cref="SpriteRectAt"/> 의 <c>size / 2</c>).
    /// </summary>
    /// <remarks>
    /// 원본은 함대 자리를 그림 왼쪽 위께로 잡아 훑는 칸이 <c>-3 .. +1</c> 로 한쪽에
    /// 쏠려 있다. 우리는 가운데에 놓으므로 그만큼을 양쪽으로 갈라 얹는다 — 그래야
    /// <b>그림끼리 닿는 순간</b> 물어본다. 안 얹으면 도시 그림 한복판까지 밀고
    /// 들어가야 물었다.
    /// </remarks>
    private const int SpriteHalfCells = 1;

    /// <summary>
    /// 도시에 <b>닿았다</b>고 칠 때 얹는 여유 칸.
    /// </summary>
    /// <remarks>
    /// 예전에는 <see cref="SpriteHalfCells"/>(1) 을 얹었다 — 그림끼리 스치기만 해도
    /// 물어보라는 뜻이었는데, 화면에서 보면 <b>아직 한참 떨어져 있는데</b> 창이 떴다.
    /// 게임 셈(<c>0x0048DA29</c> 의 <c>dx &lt;= 1</c>)에는 그런 여유가 없으므로 0 으로 둔다 —
    /// 말이 도시 칸에 실제로 들어서야 묻는다.
    /// </remarks>
    private const int TouchSlack = 0;

    /// <summary>도시 ID -> 어귀에 물이 없어 배 쪽으로만 더 얹는 여유 칸(<see cref="MouthSlack"/>).</summary>
    private readonly Dictionary<int, int> _mouthSlack = [];

    /// <summary>
    /// 배로 다가갈 때 그 도시에만 더 얹는 여유 칸 — 어귀 네모 안에 <b>물칸이 하나도 없는</b> 항구면 1, 아니면 0 이다.
    /// </summary>
    /// <remarks>
    /// 항구가 있는 135곳 가운데 캘커타(157) 하나가 그렇다 — 네모(<c>1863..1866</c>, <c>472..475</c>)가 온통 뭍이고
    /// 물은 바로 아랫줄(<c>476</c>)부터라, 우리 셈으로는 배가 영영 못 닿았다. 원본의 훑는 셈(<c>0x0048DA29</c>)은
    /// 같으므로 원본과 다른 것은 배 자리를 잡는 쪽일 텐데 거기까지는 못 밝혔다 — 그 한 곳만 한 칸 넓혀 닿게 한다.
    /// </remarks>
    private int MouthSlack(int city)
    {
        if (_mouthSlack.TryGetValue(city, out int known)) return known;
        if (_cities == null || _world == null || _terrain == null
            || !_cities.TryCell(city, out int cx, out int cy, out int reach)) return 0;

        int slack = 1;
        for (int y = cy - TownSlack - TouchSlack; y <= cy + reach + TouchSlack && slack > 0; y++)
            for (int x = cx - TownSlack - TouchSlack; x <= cx + reach + TouchSlack; x++)
                if (!IsLand(x + 0.5, y + 0.5)) { slack = 0; break; }
        return _mouthSlack[city] = slack;
    }

    /// <summary>
    /// 말이 닿은 도시 ID. 없으면 -1.
    /// </summary>
    /// <remarks>
    /// 원본 그대로다(<c>0x0048DA19</c>). 거리를 재는 것이 아니라 <b>둘레 칸을 훑는다</b>.
    /// <code>
    ///   0048DA21  dy = -3 .. +1
    ///   0048DA34  칸y = [0x5B63B4] &gt;&gt; 4          ; 원본값 열여섯이 한 칸
    ///   0048DA5A  dx = -3 .. +1
    ///   0048DA7E  그 칸(칸x+dx, 칸y+dy)에 도시가 있나
    ///   0048DA9C  dx &lt; 0 이면 도시가 차지하는 칸 수 &gt;= -dx 여야 한다
    ///   0048DAAF  dy 도 같다
    /// </code>
    /// 곧 <b>도시 칸에서 오른쪽·아래로 차지하는 칸 수만큼, 왼쪽·위로 한 칸</b>이 그 도시의
    /// 어귀다. 차지하는 칸 수는 표의 <c>+0x0C</c> 로 2 아니면 3 이다(<see cref="CityExeTable.TryCell"/>).
    ///
    /// 예전에는 도시 <b>가운데</b>에서 두 칸 안으로 들어야 물었다. 도시 그림이 서너 칸을
    /// 차지하는데 가운데만 재니, 그림 어귀에 닿아도 안 물어보고 그림 한복판까지 밀고
    /// 들어가야 했다.
    /// </remarks>
    public int NearestTown() => CityAt();

    /// <summary>
    /// 지금 선 자리가 어느 도시의 어귀인지. 없으면 -1. 바다와 뭍이 같이 쓴다.
    /// </summary>
    /// <summary>
    /// 그 도시가 지금 지도에 있는지 물어보는 손. 안 걸면 다 있는 것으로 본다.
    /// </summary>
    /// <remarks>
    /// 신대륙 식민 도시 스물셋은 해가 가야 하나씩 선다(<c>CityFounding</c>). 아직 안 선
    /// 도시는 <b>다가가도 안 물어본다</b> — 지도 타일에는 그림이 박혀 있지만 들어갈 데가
    /// 아니다.
    /// </remarks>
    public Func<int, bool>? CityOpen { get; set; }

    /// <summary>
    /// 아직 안 선 도시를 지도에서 <b>지운다</b>.
    /// </summary>
    /// <remarks>
    /// 지도 자료에는 도시 그림이 박혀 있어 그냥 두면 안 선 도시도 보인다. 원본은 그릴
    /// 때마다 도시 표 <c>+0x74</c> 의 3×3 바탕 타일로 덮는데(<c>0x0048A1E0</c>), 우리는
    /// 칸 지도를 한 장으로 올려 두므로 그 자리를 미리 갈아 끼워 둔다.
    ///
    /// <paramref name="hidden"/> 이 바뀔 때만 한 장을 새로 짓는다 — 도시가 서는 것은
    /// 예순 해에 스무 번뿐이라 값이 싸다.
    /// </remarks>
    public void HideCities(IEnumerable<int> hidden,
                           IEnumerable<(int X, int Y, ushort[] Block)>? places = null,
                           IEnumerable<Landmark>? landmarks = null)
    {
        if (_cities is not { } cities) return;

        var patch = new Dictionary<(int X, int Y), ushort>();

        void Lay(int x0, int y0, ushort[] block, int width, ushort keep)
        {
            for (int i = 0; i < block.Length; i++)
            {
                if (block[i] == keep) continue;
                patch[(x0 + i % width, y0 + i / width)] = block[i];
            }
        }

        var hiddenList = hidden.ToList();
        var placeList = (places ?? []).ToList();
        _lastHiddenCities = hiddenList;
        _lastHiddenPlaces = placeList;
        ApplyHiddenSprites();   // 도시 분리일 때 그림을 얹지 않을 도시 · 발견물
        foreach (int city in hiddenList)
        {
            if (!cities.TryCell(city, out int cx, out int cy, out _)) continue;
            Lay(cx, cy, cities.EraseOf(city), CityExeTable.EraseWidth, CityExeTable.Keep);
        }

        // 아직 못 찾은 발견물도 같은 손으로 가린다 — 그쪽은 2×2 다.
        var placeCells = new Dictionary<(int X, int Y), ushort>();
        foreach (var (x, y, block) in placeList)
        {
            Lay(x, y, block, DiscoveryTable.EraseWidth, DiscoveryTable.Keep);
            for (int i = 0; i < block.Length; i++)
                if (block[i] != DiscoveryTable.Keep)
                    placeCells[(x + i % DiscoveryTable.EraseWidth, y + i / DiscoveryTable.EraseWidth)] = block[i];
        }
        _placeCells = placeCells;

        // 드러난 사람 발견물에는 원본 발견물 그림을 빌려 얹는다 — 그림만이다(지날 수 있는지는 원래 칸 그대로, _placeCells 에 안 넣는다).
        var chartCells = new HashSet<(int X, int Y)>();
        foreach (var mark in landmarks ?? [])
        {
            if (PlaceLandmark(mark, patch) is not { } laid) continue;
            foreach (var (at, tile) in laid)
            {
                patch[at] = tile;
                if (mark.Chart) chartCells.Add(at);
            }
        }
        _landmarkChart = chartCells;

        if (!SamePatch(_shownPatch, patch)) { _shownPatch = patch; ShownMapVersion++; }
        _renderer.Erase(patch);
    }

    /// <summary>
    /// 사람이 지어 넣은 발견물(<see cref="UserDiscoveries"/>) 가운데 지도에 그림을 얹을 것 — 범위와 갈래,
    /// 그리고 주변지도에도 설지(<paramref name="Chart"/>, 원본 발견물처럼 내가 찾았거나 발표된 것).
    /// </summary>
    public readonly record struct Landmark(int X1, int Y1, int X2, int Y2, int Category, bool Chart);

    /// <summary>
    /// 그림을 얹는 갈래 — 원본 발견물 가운데 지도 그림(발견물 표 <c>+0x54</c>)이 있는 44개의 갈래다.
    /// <code>
    ///   역사 26 · 지리 7 · 종교 7 · 민족 3 · 미신 1(무제국)        → 얹는다
    ///   생물 0/43 · 교역품 0/13 · 보물 0/11                         → 원본에 그림이 하나도 없어 안 얹는다
    /// </code>
    /// </summary>
    public static bool LandmarkCategory(int category) => category is 0 or 1 or 3 or 5 or 7;

    /// <summary>주변지도에 발견물 색으로 칠할 사람 발견물 그림 칸.</summary>
    private HashSet<(int X, int Y)> _landmarkChart = [];

    /// <summary>그림을 빌려 올 원본 발견물 — 육지에 있고 지도 그림이 있는 것(자리 · 바탕 타일 2x2 · 갈래).</summary>
    private List<(int X, int Y, ushort[] Erase, int Category)>? _landmarkDonors;

    private List<(int X, int Y, ushort[] Erase, int Category)> LandmarkDonors()
    {
        if (_landmarkDonors is { Count: > 0 } had) return had;
        var list = new List<(int X, int Y, ushort[] Erase, int Category)>();
        if (_gameDir.Length > 0 && DiscoveryTable.Open(_gameDir) is { } table)
            foreach (var row in table.Discoveries)
            {
                if (row.Id >= UserDiscoveries.NumberBase || !row.HasPlace || !row.OnLand) continue;
                if (row.Erase is not { Length: DiscoveryTable.EraseWidth * DiscoveryTable.EraseWidth } erase
                    || erase.All(v => v == DiscoveryTable.Keep)) continue;
                list.Add((row.X1, row.Y1, erase, row.Category));
            }
        return _landmarkDonors = list;
    }

    /// <summary>
    /// 사람 발견물 그림을 놓을 칸과 타일 — 범위 가운데 가까이에서 2x2 칸이 모두 육지이고 다른 그림(도시 · 발견물)이 없는 자리를 찾아,
    /// 원본 발견물 그림 가운데 <b>바탕 타일이 그 자리 칸과 가장 많이 같은 것</b>(같으면 같은 갈래를 먼저)을 빌린다.
    /// 그래야 풀밭에 사막 네모가 생기지 않는다. 놓을 데가 없으면 null.
    /// </summary>
    private List<((int X, int Y) At, ushort Tile)>? PlaceLandmark(Landmark mark, Dictionary<(int X, int Y), ushort> taken)
    {
        if (_world == null || _terrain == null) return null;
        var donors = LandmarkDonors();
        if (donors.Count == 0) return null;
        const int w = DiscoveryTable.EraseWidth;

        int xHi = Math.Max(mark.X1, mark.X2 - (w - 1)), yHi = Math.Max(mark.Y1, mark.Y2 - (w - 1));
        double cx = (mark.X1 + mark.X2 + 1) / 2.0 - w / 2.0, cy = (mark.Y1 + mark.Y2 + 1) / 2.0 - w / 2.0;
        const int Reach = 8;   // 넓은 범위도 가운데 둘레만 본다
        var spots = new List<(int X, int Y, double D)>();
        for (int y = Math.Max(mark.Y1, (int)cy - Reach); y <= Math.Min(yHi, (int)cy + Reach); y++)
            for (int x = Math.Max(mark.X1, (int)cx - Reach); x <= Math.Min(xHi, (int)cx + Reach); x++)
                spots.Add((x, y, (x - cx) * (x - cx) + (y - cy) * (y - cy)));

        (int X, int Y, int Donor, double Score)? best = null;
        var under = new int[w * w];
        foreach (var (x, y, d) in spots.OrderBy(s => s.D))
        {
            bool fits = true;
            for (int k = 0; k < under.Length && fits; k++)
            {
                int px = x + k % w, py = y + k / w;
                if (py < 0 || py >= WorldMapRenderer.CellH || taken.ContainsKey((px, py))) { fits = false; break; }
                under[k] = CellValue(px + 0.5, py + 0.5);
                if ((under[k] & PictureBit) != 0 || IsSeaClass(under[k])) fits = false;
            }
            if (!fits) continue;

            for (int i = 0; i < donors.Count; i++)
            {
                var erase = donors[i].Erase;
                int picture = 0, same = 0;
                for (int k = 0; k < erase.Length; k++)
                {
                    if (erase[k] == DiscoveryTable.Keep) continue;
                    picture++;
                    if ((erase[k] & OceanTiles.TileMask) == (under[k] & OceanTiles.TileMask)) same++;
                }
                if (picture == 0) continue;
                // 바탕이 맞는 것이 먼저, 그다음 같은 갈래, 그다음 가운데에 가까운 자리.
                double score = same * 100.0 / picture + (donors[i].Category == mark.Category ? 10 : 0) - Math.Sqrt(d) * 2;
                if (best is not { } b || score > b.Score) best = (x, y, i, score);
            }
        }
        if (best is not { } pick) return null;

        var (dx, dy, from, _) = donors[pick.Donor];
        var laid = new List<((int X, int Y) At, ushort Tile)>();
        for (int k = 0; k < from.Length; k++)
        {
            if (from[k] == DiscoveryTable.Keep) continue;
            int tile = CellValue(dx + k % w + 0.5, dy + k / w + 0.5) & OceanTiles.TileMask;
            laid.Add(((pick.X + k % w, pick.Y + k / w), (ushort)tile));
        }
        return laid;
    }

    /// <summary>지도에 덮어 그린 칸(안 선 도시 · 못 찾은 발견물) — 세계지도 창(<see cref="GameTiles"/>)이 같은 그림을 그리려고 쓴다.</summary>
    private IReadOnlyDictionary<(int X, int Y), ushort> _shownPatch = new Dictionary<(int X, int Y), ushort>();

    /// <summary>덮어 그린 칸이 바뀔 때마다 오른다 — 세계지도 창이 바탕을 다시 지을 때를 안다.</summary>
    public int ShownMapVersion { get; private set; }

    private static bool SamePatch(IReadOnlyDictionary<(int X, int Y), ushort> a, IReadOnlyDictionary<(int X, int Y), ushort> b)
    {
        if (a.Count != b.Count) return false;
        foreach (var (at, tile) in a)
            if (!b.TryGetValue(at, out ushort had) || had != tile) return false;
        return true;
    }

    /// <summary>
    /// 게임 지도 그림 한 조각을 BGRA 로 짓는다 — 칸 하나가 <paramref name="scale"/> x <paramref name="scale"/> 점이다(타일 16x16 을 줄인 평균색).
    /// 지도를 못 읽었으면 null.
    /// </summary>
    /// <remarks>
    /// 세계지도 창의 「게임 지도」 바탕이다. 화면 지도와 같은 타일(OCEAN.CDS)에 같은 덮개(<see cref="HideCities"/>)를 씌우므로
    /// 안 선 도시 · 못 찾은 발견물은 여기서도 안 보인다. 가로는 이어져 있어 접고, 세로로 지도 밖인 줄은 비워 둔다(투명).
    /// 고해상도 바다 · 도시 그림(셰이더)은 안 따른다 — 원본 타일 그대로다.
    /// </remarks>
    public uint[]? GameTiles(int x0, int y0, int cols, int rows, int scale)
    {
        var (world, ocean) = (_world, _ocean);
        if (world == null || ocean == null || cols <= 0 || rows <= 0) return null;
        scale = Math.Clamp(scale, 1, OceanTiles.TileW);
        var avg = ocean.GetAverages(scale);
        int per = scale * scale, w = cols * scale;
        var px = new uint[w * rows * scale];

        void Put(int c, int r, int tile)
        {
            int src = (tile & OceanTiles.TileMask) * per;
            for (int qy = 0; qy < scale; qy++)
            {
                int row = (r * scale + qy) * w + c * scale;
                for (int qx = 0; qx < scale; qx++)
                    px[row + qx] = 0xFF000000u | (uint)avg[src + qy * scale + qx];
            }
        }

        for (int r = 0; r < rows; r++)
        {
            int cy = y0 + r;
            if (cy < 0 || cy >= WorldMapRenderer.CellH) continue;
            for (int c = 0; c < cols; c++)
                Put(c, r, CellAt(RawAt(x0 + c, cy).Offset));
        }

        // 덮개는 따로 덧칠한다 — 칸마다 사전을 뒤지면 온 지도(삼백만 칸)가 느리다.
        foreach (var ((x, y), tile) in _shownPatch)
        {
            int r = y - y0;
            if (r < 0 || r >= rows) continue;
            int c = Wrap(x - x0);
            if (c < cols) Put(c, r, tile);
        }
        return px;
    }

    /// <summary>
    /// 지금 선 자리가 어귀인 도시 <b>모두</b> — 게임 커맨드 창은 창 안에 드는 도시마다 「…에 들어간다」 줄을
    /// 하나씩 단다(<c>0x0048B1E2</c> 가 둘레 칸을 훑는다). 차례는 도시 번호 차례다.
    /// </summary>
    public List<int> TownsAt()
    {
        var got = new List<int>();
        if (!_shipKnown || _cities == null) return got;

        int fx = (int)Math.Floor(_shipX);
        int fy = (int)Math.Floor(_shipY);
        for (int id = 0; id < CityExeTable.Count; id++)
        {
            if (CityOpen is { } open && !open(id)) continue;
            if (!_cities.TryCell(id, out int cx, out int cy, out int reach)) continue;
            int slack = TouchSlack + (_onLand ? 0 : MouthSlack(id));
            if (fy < cy - TownSlack - slack || fy > cy + reach + slack) continue;
            int dx = fx - cx;
            if (dx > WorldMapRenderer.UnfoldedW / 2) dx -= WorldMapRenderer.UnfoldedW;
            if (dx < -WorldMapRenderer.UnfoldedW / 2) dx += WorldMapRenderer.UnfoldedW;
            if (dx < -TownSlack - slack || dx > reach + slack) continue;
            got.Add(id);
        }
        return got;
    }

    private int CityAt()
    {
        if (!_shipKnown || _cities == null) return -1;

        int fx = (int)Math.Floor(_shipX);
        int fy = (int)Math.Floor(_shipY);
        for (int id = 0; id < CityExeTable.Count; id++)
        {
            if (CityOpen is { } open && !open(id)) continue;   // 아직 안 선 도시
            if (!_cities.TryCell(id, out int cx, out int cy, out int reach)) continue;
            int slack = TouchSlack + (_onLand ? 0 : MouthSlack(id));
            if (fy < cy - TownSlack - slack || fy > cy + reach + slack) continue;

            // 가로는 이어져 있다 — 날짜변경선을 넘어도 같은 도시다.
            int dx = fx - cx;
            if (dx > WorldMapRenderer.UnfoldedW / 2) dx -= WorldMapRenderer.UnfoldedW;
            if (dx < -WorldMapRenderer.UnfoldedW / 2) dx += WorldMapRenderer.UnfoldedW;
            if (dx < -TownSlack - slack || dx > reach + slack) continue;

            return id;
        }
        return -1;
    }

    /// <summary>
    /// 배에 가장 가까운 항구와 그 거리(칸). <paramref name="radiusCells"/> 밖이면 ID 가 -1 이다.
    /// 반지름은 꼭 적는다 — 넓을수록 도시마다 항구 칸을 찾아야 해서 무거워진다.
    /// </summary>
    public (int Id, double Cells) NearestDock(double radiusCells)
    {
        if (!_shipKnown) return (-1, double.NaN);
        int best = -1;
        double bestD = radiusCells * radiusCells;
        double coarse = radiusCells + HarborSearchCells;
        double coarseSq = coarse * coarse;

        for (int id = 0; id < GameMapCoords.CityCount; id++)
        {
            if (!GameMapCoords.TryCityCell(id, out double cx, out double cy)) continue;
            // 먼 도시는 항구 칸을 찾을 것도 없이 도시 중심만으로 거른다 — 항구 찾기가 무겁다.
            if (DistanceSq(cx, cy) > coarseSq) continue;

            var harbor = Harbor(id, cx, cy);
            double d = DistanceSq(harbor.X, harbor.Y);
            if (d < bestD) { bestD = d; best = id; }
        }
        return (best, best < 0 ? double.NaN : Math.Sqrt(bestD));
    }

    /// <summary>배가 닿을 수 있는 도시 앞 물칸. 도시 중심이 뭍이므로 한 칸씩 넓혀 가며 찾는다.</summary>
    private (double X, double Y) Harbor(int id, double cityX, double cityY)
    {
        if (_harbors.TryGetValue(id, out var cached)) return cached;
        var spot = NearestWater(cityX, cityY);
        _harbors[id] = spot;
        return spot;
    }

    /// <summary>배에서 그 칸까지 거리의 제곱. 가로가 이어져 있는 것을 셈에 넣는다.</summary>
    private double DistanceSq(double cellX, double cellY)
    {
        double dx = cellX - _shipX;
        if (dx > WorldMapRenderer.UnfoldedW / 2.0) dx -= WorldMapRenderer.UnfoldedW;
        if (dx < -WorldMapRenderer.UnfoldedW / 2.0) dx += WorldMapRenderer.UnfoldedW;
        double dy = cellY - _shipY;
        return dx * dx + dy * dy;
    }

    /// <summary>입항. 배를 세우고 알린다.</summary>
    public void EnterPort(string cityName)
    {
        _tickAccum = 0;
        _making = false;            // 세워 둔다 — 커서가 다시 쪽을 줄 때까지
        _desired = _heading;
        Status = $"[{cityName}] 입항 — {_shipX:F1}, {_shipY:F1} 칸";
    }

    /// <summary>
    /// 도시에서 나오면 <b>닻을 내린 채</b> 선다 — 왼쪽 클릭으로 닻을 올려야 나아간다.
    /// </summary>
    /// <remarks>
    /// 원본은 도시 화면(<c>0x00492430</c>)에서 돌아오자마자 <c>0x005B3A00</c> 에 1 을 놓는다
    /// (<c>0x0048EB32</c>) — 바다든 뭍이든 가리지 않는다. 입항할 때 <see cref="EnterPort"/> 가
    /// 나아가기를 세워 두므로, 닻이 없으면 닻도 안 보이고 움직이지도 않는 어정쩡한 채로 남았다.
    /// </remarks>
    public void HoldAfterCity()
    {
        if (!_ready) return;
        _anchored = true;
        _tickAccum = 0;
        _dirty = true;
    }

    /// <summary>
    /// 커맨드 창을 열면 <b>닻을 내린다</b> — 창을 닫아도 선 채로 남아 왼쪽 클릭으로 올려야 나아간다.
    /// </summary>
    /// <remarks>
    /// 커맨드 창을 짓는 <c>0x0048B190</c> 이 맨 앞(<c>0x0048B1C2</c>)에서 <c>0x005B3A00</c> 에 1 을 놓고
    /// 아무 데서도 되돌리지 않는다. 알림 글은 안 낸다 — 닻 알림(<c>0x0056F970</c> 벌)은 클릭으로 뒤집을
    /// 때(<c>0x0048B0C8</c>)만 뜬다. 바다든 뭍이든 가리지 않는다.
    /// </remarks>
    public void HoldForCommand() => HoldAfterCity();

    /// <summary>배가 있는 자리로 되돌아가 다시 따라다닌다.</summary>
    public void RecenterOnShip()
    {
        if (!_shipKnown) return;
        _centerX = _shipX;
        _centerY = _shipY;
        _follow = true;
    }
}
